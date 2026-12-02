/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.History {

  /// <summary>The points of one series over a time range, from one tier.</summary>
  public sealed class HistorySeries {

    internal HistorySeries(HistorySeriesInfo? info, HistoryTier tier, DateTime fromUtc, DateTime toUtc,
      IReadOnlyList<HistoryPoint> points, TimeSpan interval) {
      Info = info;
      Tier = tier;
      FromUtc = fromUtc;
      ToUtc = toUtc;
      Points = points;
      Interval = interval;
    }

    /// <summary>The series, or null when the sensor was never recorded.</summary>
    public HistorySeriesInfo? Info { get; }
    public HistoryTier Tier { get; }
    public DateTime FromUtc { get; }
    public DateTime ToUtc { get; }

    /// <summary>In time order; pieces of a slice merged.</summary>
    public IReadOnlyList<HistoryPoint> Points { get; }

    /// <summary>The usual spacing of the points.</summary>
    public TimeSpan Interval { get; }

    /// <summary>
    /// Splits [<paramref name="start"/>, <paramref name="end"/>) into
    /// <paramref name="bucketCount"/> slices for a chart, one per pixel
    /// column: the lowest, highest and average of the points in each. Points
    /// more than a few intervals apart are a gap (the PC was off).
    /// </summary>
    public HistoryStatistics Downsample(DateTime start, DateTime end, HistoryBucket[] buckets, int bucketCount) {
      if (buckets == null)
        throw new ArgumentNullException(nameof(buckets));
      if (bucketCount < 1 || bucketCount > buckets.Length)
        throw new ArgumentOutOfRangeException(nameof(bucketCount));
      if (end <= start)
        throw new ArgumentException("The range must not be empty.", nameof(end));
      Array.Clear(buckets, 0, bucketCount);
      HistoryStatistics statistics = default;
      long startTicks = start.Ticks, span = end.Ticks - start.Ticks;
      long gap = Math.Max(TimeSpan.TicksPerMinute * 2, Interval.Ticks * 3);
      double weighted = 0, weight = 0;
      DateTime previous = DateTime.MinValue;
      foreach (HistoryPoint p in Points) {
        if (p.TimeUtc < start || p.TimeUtc >= end || !float.IsFinite(p.Average))
          continue;
        int index = (int)Math.Max(0, Math.Min(bucketCount - 1, (p.TimeUtc.Ticks - startTicks) * bucketCount / span));
        ref HistoryBucket bucket = ref buckets[index];
        bool continues = previous != DateTime.MinValue && p.TimeUtc.Ticks - previous.Ticks <= gap;
        if (bucket.count == 0) {
          bucket.minimum = p.Minimum;
          bucket.maximum = p.Maximum;
          bucket.continues = continues;
        } else {
          bucket.minimum = Math.Min(bucket.minimum, p.Minimum);
          bucket.maximum = Math.Max(bucket.maximum, p.Maximum);
        }
        bucket.sum += p.Average;
        bucket.count++;
        previous = p.TimeUtc;

        if (!statistics.HasData || p.Minimum < statistics.Minimum) {
          statistics.Minimum = p.Minimum;
          statistics.MinimumTime = p.TimeUtc;
        }
        if (!statistics.HasData || p.Maximum > statistics.Maximum) {
          statistics.Maximum = p.Maximum;
          statistics.MaximumTime = p.TimeUtc;
        }
        statistics.HasData = true;
        statistics.Last = p.Average;
        statistics.LastTime = p.TimeUtc;
        double w = Math.Max(1, p.Count);
        weighted += p.Average * w;
        weight += w;
      }
      if (statistics.HasData)
        statistics.Average = (float)(weighted / weight);
      return statistics;
    }
  }

  /// <summary>Disk use of the long history.</summary>
  public sealed class HistoryUsage {
    public long Bytes { get; internal set; }
    public int Series { get; internal set; }
    public DateTime? OldestUtc { get; internal set; }
    public long LimitBytes { get; internal set; }
    public long DroppedSamples { get; internal set; }
    public int DamagedFiles { get; internal set; }
  }

  /// <summary>
  /// The long sensor history: records chosen sensors for up to a year in
  /// history\ in the data folder, and answers questions about them.
  ///
  /// <para>Recording: <see cref="Sample"/> runs on the sensor thread after
  /// every update and allocates nothing (<see cref="LongHistoryRecorder"/>);
  /// a background timer writes once a minute and prunes once an hour. The
  /// defaults are the processor's package temperature, power and load, the
  /// graphics card's temperature, hot spot, power and load, drive
  /// temperatures, fan speeds and the PC's power at the wall.</para>
  ///
  /// <para>Questions: <see cref="Query"/> (points over a range, from the
  /// right tier), <see cref="StatisticsAtLoad"/>, <see cref="CompareWithPast"/>
  /// and <see cref="FindAnomalies"/>. Every answer comes from the files, so
  /// they take milliseconds to a few tens; call them off the UI thread.</para>
  /// </summary>
  public sealed class LongHistoryService : IDisposable {

    public const string FolderName = "history";

    public const string EnabledSetting = "history.enabled";
    public const string RetentionSetting = "history.retentionDays";
    public const string IntervalSetting = "history.intervalSeconds";
    public const string LimitSetting = "history.limitMb";
    public const string AddedSetting = "history.sensors.add";
    public const string RemovedSetting = "history.sensors.remove";

    public static readonly int[] RetentionChoices = { 7, 30, 90, 365 };
    public static readonly int[] IntervalChoices = { 1, 5, 30, 60, 300 };
    public static readonly int[] LimitChoices = { 50, 100, 200, 500, 1000 };

    public const int DefaultRetentionDays = 365;
    public const int DefaultIntervalSeconds = 5;
    public const int DefaultLimitMb = 200;

    /// <summary>At most this many series are recorded at once.</summary>
    public const int MaxSeries = 96;

    public static readonly TimeSpan FlushInterval = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan PruneInterval = TimeSpan.FromHours(1);

    private readonly IComputer computer;
    private readonly ISettings settings;
    private readonly Func<DateTime> clock;
    private readonly LongHistoryStore store;
    private readonly LongHistoryRecorder recorder = new LongHistoryRecorder();
    private readonly QuarterAggregator quarters = new QuarterAggregator();
    private readonly LongHistoryBlockWriter writer;
    private readonly object catalogLock = new object();
    private readonly object flushLock = new object();
    private LongHistoryCatalog catalog = new LongHistoryCatalog();
    private Timer? timer;
    private volatile bool loaded;
    private volatile bool enabled;
    private volatile bool rebind = true;
    private volatile string? loadProblem;
    private DateTime lastPruneUtc;
    private DateTime lastCatalogSaveUtc;

    public LongHistoryService(IComputer computer, ISettings settings, string dataDirectory)
      : this(computer, settings, dataDirectory, null) {
    }

    /// <summary>With a clock, for tests and simulations.</summary>
    internal LongHistoryService(IComputer computer, ISettings settings, string dataDirectory,
      Func<DateTime>? utcClock) {
      this.computer = computer ?? throw new ArgumentNullException(nameof(computer));
      this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
      if (string.IsNullOrWhiteSpace(dataDirectory))
        throw new ArgumentException("A data folder is required.", nameof(dataDirectory));
      Directory = Path.Combine(dataDirectory, FolderName);
      clock = utcClock ?? (() => DateTime.UtcNow);
      store = new LongHistoryStore(Directory);
      writer = new LongHistoryBlockWriter(store);
      enabled = settings.GetValue(EnabledSetting, "true") != "false";
      computer.HardwareAdded += OnHardwareChanged;
      computer.HardwareRemoved += OnHardwareChanged;
    }

    /// <summary>The history folder (history\ in the data folder).</summary>
    public string Directory { get; }

    public LongHistoryStore Store { get { return store; } }

    /// <summary>Why the series list could not be read at <see cref="Load"/>, or null.</summary>
    public string? LoadProblem { get { return loadProblem; } }

    public bool IsLoaded { get { return loaded; } }

    /// <summary>Raised (on a background thread) after a flush that wrote data, a change of settings or a delete.</summary>
    public event EventHandler? Changed;

    private void OnHardwareChanged(IHardware hardware) {
      rebind = true;
    }

    // ---- settings -------------------------------------------------------------------

    /// <summary>Whether sensors are recorded. Off keeps what was recorded.</summary>
    public bool Enabled {
      get { return enabled; }
      set {
        if (enabled == value)
          return;
        enabled = value;
        settings.SetValue(EnabledSetting, value ? "true" : "false");
        if (!value)
          FlushSafely(true);
        rebind = true;
        RaiseChanged();
      }
    }

    private int ReadChoice(string name, int[] choices, int fallback) {
      if (int.TryParse(settings.GetValue(name, ""), NumberStyles.Integer, CultureInfo.InvariantCulture,
        out int value) && Array.IndexOf(choices, value) >= 0)
        return value;
      return fallback;
    }

    /// <summary>Days kept: 7, 30, 90 or 365.</summary>
    public int RetentionDays {
      get { return ReadChoice(RetentionSetting, RetentionChoices, DefaultRetentionDays); }
      set {
        settings.SetValue(RetentionSetting, Snap(value, RetentionChoices).ToString(CultureInfo.InvariantCulture));
        lastPruneUtc = DateTime.MinValue;
        RaiseChanged();
      }
    }

    /// <summary>Seconds between samples: 1, 5, 30, 60 or 300.</summary>
    public int IntervalSeconds {
      get { return ReadChoice(IntervalSetting, IntervalChoices, DefaultIntervalSeconds); }
      set {
        settings.SetValue(IntervalSetting, Snap(value, IntervalChoices).ToString(CultureInfo.InvariantCulture));
        rebind = true;
        RaiseChanged();
      }
    }

    /// <summary>The most the folder may hold, MB.</summary>
    public int LimitMegabytes {
      get { return ReadChoice(LimitSetting, LimitChoices, DefaultLimitMb); }
      set {
        settings.SetValue(LimitSetting, Snap(value, LimitChoices).ToString(CultureInfo.InvariantCulture));
        lastPruneUtc = DateTime.MinValue;
        RaiseChanged();
      }
    }

    private static int Snap(int value, int[] choices) {
      int best = choices[0];
      foreach (int c in choices)
        if (Math.Abs(c - value) < Math.Abs(best - value))
          best = c;
      return best;
    }

    private HashSet<string> ReadList(string name) {
      HashSet<string> set = new HashSet<string>(StringComparer.Ordinal);
      foreach (string part in settings.GetValue(name, "").Split('|'))
        if (part.Length > 0)
          set.Add(part);
      return set;
    }

    private void WriteList(string name, HashSet<string> set) {
      List<string> list = new List<string>(set);
      list.Sort(StringComparer.Ordinal);
      if (list.Count == 0)
        settings.Remove(name);
      else
        settings.SetValue(name, string.Join("|", list));
    }

    /// <summary>Whether a sensor is being recorded now.</summary>
    public bool IsRecorded(string sensor) {
      foreach (RecorderSlot slot in recorder.Slots)
        if (slot.Sensor.Identifier.ToString() == sensor)
          return true;
      return false;
    }

    /// <summary>Adds a sensor to the recorded ones, or takes it out (what was recorded stays).</summary>
    public void SetRecorded(string sensor, bool record) {
      HashSet<string> added = ReadList(AddedSetting), removed = ReadList(RemovedSetting);
      if (record) {
        removed.Remove(sensor);
        added.Add(sensor);
      } else {
        added.Remove(sensor);
        removed.Add(sensor);
      }
      WriteList(AddedSetting, added);
      WriteList(RemovedSetting, removed);
      rebind = true;
      RaiseChanged();
    }

    /// <summary>Back to the default sensors.</summary>
    public void ResetSensors() {
      settings.Remove(AddedSetting);
      settings.Remove(RemovedSetting);
      rebind = true;
      RaiseChanged();
    }

    /// <summary>Whether the sensor choice differs from the defaults.</summary>
    public bool HasCustomSensors {
      get { return settings.GetValue(AddedSetting, "").Length > 0 || settings.GetValue(RemovedSetting, "").Length > 0; }
    }

    // ---- loading and closing --------------------------------------------------------

    /// <summary>
    /// Reads the series list and rebuilds the open quarter hours from the
    /// minute slices a crash may have left unsummarised; then starts the
    /// minute timer. Call off the UI thread; samples are ignored until it is
    /// done.
    /// </summary>
    public void Load() {
      Load(true);
    }

    internal void Load(bool startTimer) {
      string path = Path.Combine(Directory, LongHistoryCatalog.FileName);
      LongHistoryCatalog? read = HealthFile.Read(path, "sensor history list", LongHistoryCatalog.Parse,
        out string? problem);
      loadProblem = problem;
      if (read == null && problem != null && store.ListFiles().Count > 0) {
        // The data files without their list cannot be told apart: set them aside and start over.
        string aside = Path.Combine(Directory, "unreadable-" + Maintenance.SafeFile.Stamp(clock()));
        try {
          System.IO.Directory.CreateDirectory(aside);
          foreach (LongHistoryStore.DataFile file in store.ListFiles()) {
            string target = Path.Combine(aside, Path.GetFileName(file.Path));
            Maintenance.DataPathGuard.Check(file.Path);
            Maintenance.DataPathGuard.Check(target);
            File.Move(file.Path, target);
          }
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
          store.DeleteAll();
        }
      }
      lock (catalogLock)
        catalog = read ?? new LongHistoryCatalog();
      lock (flushLock)
        RecoverQuarters(clock());
      loaded = true;
      rebind = true;
      if (startTimer && timer == null)
        timer = new Timer(_ => FlushFromTimer(), null, FlushInterval, FlushInterval);
    }

    /// <summary>
    /// Feeds the minute slices written after the last quarter hour of each
    /// series back into the quarter aggregator, so a crash loses no quarter.
    /// </summary>
    private void RecoverQuarters(DateTime nowUtc) {
      quarters.Clear();
      DateTime from = nowUtc.AddHours(-26);
      Dictionary<int, DateTime> lastQuarter = new Dictionary<int, DateTime>();
      store.Scan(HistoryTier.Quarter, from.AddMinutes(-15), nowUtc.AddMinutes(1), null, (series, p) => {
        DateTime end = p.TimeUtc.AddMinutes(15);
        if (!lastQuarter.TryGetValue(series, out DateTime known) || end > known)
          lastQuarter[series] = end;
      });
      List<SliceSample> minutes = new List<SliceSample>();
      store.Scan(HistoryTier.Minute, from, nowUtc.AddMinutes(1), null, (series, p) => {
        if (lastQuarter.TryGetValue(series, out DateTime after) && p.TimeUtc < after)
          return;
        minutes.Add(new SliceSample {
          Series = series, Second = LongHistoryFormat.ToUnix(p.TimeUtc), Minimum = p.Minimum,
          Average = p.Average, Maximum = p.Maximum, Count = p.Count
        });
      });
      minutes.Sort((a, b) => a.Series != b.Series ? a.Series.CompareTo(b.Series) : a.Second.CompareTo(b.Second));
      List<SliceSample> finished = new List<SliceSample>();
      foreach (SliceSample m in minutes)
        quarters.Add(m, finished);
      quarters.EmitFinished(LongHistoryFormat.ToUnix(nowUtc), finished);
      if (finished.Count > 0)
        writer.WriteSlices(HistoryTier.Quarter, finished, DecimalsSnapshot());
    }

    /// <summary>Writes everything still in memory (open minutes and quarter hours as pieces) and stops the timer.</summary>
    public void Close() {
      timer?.Dispose();
      timer = null;
      if (loaded)
        FlushSafely(true);
    }

    public void Dispose() {
      Close();
      computer.HardwareAdded -= OnHardwareChanged;
      computer.HardwareRemoved -= OnHardwareChanged;
    }

    // ---- sampling -------------------------------------------------------------------

    /// <summary>
    /// Call on the sensor thread after every update, under the hardware lock.
    /// Allocation-free in steady state; binding sensors after a hardware or
    /// settings change allocates once.
    /// </summary>
    public void Sample() {
      Sample(clock());
    }

    internal void Sample(DateTime utc) {
      if (!loaded)
        return;
      if (rebind)
        Rebind(utc);
      if (enabled)
        recorder.Sample(utc);
    }

    /// <summary>Chooses the sensors and binds them to their series. Sensor thread, under the hardware lock.</summary>
    private void Rebind(DateTime utc) {
      rebind = false;
      List<RecorderSlot> slots = new List<RecorderSlot>();
      if (enabled) {
        List<HistoryChoice> chosen = HistoryDefaults.Choose(computer, ReadList(AddedSetting), ReadList(RemovedSetting));
        lock (catalogLock) {
          foreach (HistoryChoice choice in chosen) {
            if (slots.Count >= MaxSeries)
              break;
            ISensor sensor = choice.Sensor;
            HistorySeriesInfo info = catalog.GetOrAdd(sensor.Identifier.ToString(), utc);
            string hardware = sensor.Hardware?.Name ?? "";
            int decimals = SensorHistory.StoredDecimals(sensor.SensorType);
            if (info.Name != sensor.Name || info.HardwareName != hardware || info.SensorType != sensor.SensorType ||
              info.Decimals != decimals || info.Load != choice.Load || info.ExtraLoad != choice.ExtraLoad ||
              info.Part != choice.Part) {
              info.Name = sensor.Name;
              info.HardwareName = hardware;
              info.SensorType = sensor.SensorType;
              info.Decimals = decimals;
              info.Load = choice.Load;
              info.ExtraLoad = choice.ExtraLoad;
              info.Part = choice.Part;
              catalog.Dirty = true;
            }
            slots.Add(new RecorderSlot(sensor, info.Id, decimals));
          }
        }
      }
      recorder.Configure(slots.ToArray(), TimeSpan.FromSeconds(IntervalSeconds), utc);
    }

    // ---- flushing -------------------------------------------------------------------

    /// <summary>Writes what was collected since the last flush. Called by the timer; safe to call any time.</summary>
    public void Flush() {
      FlushSafely(false);
    }

    /// <summary>
    /// The timer's flush. An exception escaping a timer callback ends the
    /// whole process (and with it fan control), so anything unexpected is
    /// logged here and the next minute tries again.
    /// </summary>
    private void FlushFromTimer() {
      try {
        FlushSafely(false);
      } catch (Exception ex) {
        try {
          Maintenance.ApplicationLog.Warning("Sensor history: a flush failed: " + ex.GetType().Name + ": " + ex.Message);
        } catch (Exception) {
        }
      }
    }

    private void FlushSafely(bool closing) {
      try {
        FlushCore(closing);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        // A full disk or a locked file: the next minute tries again with what is new then.
      }
    }

    private void FlushCore(bool closing) {
      if (!loaded)
        return;
      bool wrote = false;
      lock (flushLock) {
        DateTime now = clock();
        if (closing)
          recorder.CloseAllMinutes();
        recorder.Drain(out RawSample[] raw, out int rawCount, out SliceSample[] minutes, out int minuteCount);
        Dictionary<int, int> decimals = DecimalsSnapshot();
        if (rawCount > 0) {
          writer.WriteRaw(raw, rawCount, decimals);
          wrote = true;
        }
        if (minuteCount > 0) {
          List<SliceSample> minuteList = new List<SliceSample>(minuteCount);
          List<SliceSample> finished = new List<SliceSample>();
          for (int i = 0; i < minuteCount; i++) {
            minuteList.Add(minutes[i]);
            quarters.Add(minutes[i], finished);
          }
          writer.WriteSlices(HistoryTier.Minute, minuteList, decimals);
          quarters.EmitFinished(LongHistoryFormat.ToUnix(now), finished);
          if (closing)
            quarters.EmitAll(finished);
          if (finished.Count > 0)
            writer.WriteSlices(HistoryTier.Quarter, finished, decimals);
          wrote = true;
        } else if (closing) {
          List<SliceSample> finished = new List<SliceSample>();
          quarters.EmitAll(finished);
          if (finished.Count > 0)
            writer.WriteSlices(HistoryTier.Quarter, finished, decimals);
        }
        UpdateCatalog(now, closing);
        if (now - lastPruneUtc >= PruneInterval || now < lastPruneUtc) {
          lastPruneUtc = now;
          store.Prune(now, RetentionDays, (long)LimitMegabytes * 1024 * 1024);
        }
      }
      if (wrote)
        RaiseChanged();
    }

    private Dictionary<int, int> DecimalsSnapshot() {
      Dictionary<int, int> map = new Dictionary<int, int>();
      lock (catalogLock)
        foreach (HistorySeriesInfo info in catalog.All)
          map[info.Id] = info.Decimals;
      return map;
    }

    /// <summary>Names follow renames; "last seen" moves on. Saved when something new appeared, else hourly.</summary>
    private void UpdateCatalog(DateTime now, bool closing) {
      RecorderSlot[] slots = recorder.Slots;
      byte[]? data = null;
      lock (catalogLock) {
        foreach (RecorderSlot slot in slots) {
          HistorySeriesInfo? info = catalog.Find(slot.Series);
          if (info == null)
            continue;
          info.LastUtc = now;
          string name = slot.Sensor.Name;
          if (name != info.Name) {
            info.Name = name;
            catalog.Dirty = true;
          }
        }
        if (catalog.Dirty || closing || now - lastCatalogSaveUtc >= PruneInterval) {
          data = catalog.ToBytes();
          catalog.Dirty = false;
          lastCatalogSaveUtc = now;
        }
      }
      if (data != null)
        Maintenance.SafeFile.WriteAtomic(Path.Combine(Directory, LongHistoryCatalog.FileName), data);
    }

    private void RaiseChanged() {
      try {
        Changed?.Invoke(this, EventArgs.Empty);
      } catch (Exception) {
        // A subscriber's failure is not the history's.
      }
    }

    /// <summary>
    /// Writes points for a sensor directly into one tier, creating its series
    /// with the given description: for importing readings from elsewhere,
    /// tests and demonstrations. Points must be in time order; slices use
    /// their minimum, average and maximum, raw samples their average.
    /// </summary>
    public void AppendPoints(string sensor, string name, string hardwareName, SensorType type, string part,
      string? load, string? extraLoad, HistoryTier tier, IEnumerable<HistoryPoint> points) {
      int id, decimals;
      byte[]? catalogBytes;
      DateTime now = clock();
      lock (catalogLock) {
        HistorySeriesInfo info = catalog.GetOrAdd(sensor, now);
        info.Name = name;
        info.HardwareName = hardwareName;
        info.SensorType = type;
        info.Decimals = SensorHistory.StoredDecimals(type);
        info.Part = part;
        info.Load = load;
        info.ExtraLoad = extraLoad;
        id = info.Id;
        decimals = info.Decimals;
        catalogBytes = catalog.ToBytes();
        catalog.Dirty = false;
      }
      Dictionary<int, int> map = new Dictionary<int, int> { [id] = decimals };
      DateTime first = DateTime.MaxValue, last = DateTime.MinValue;
      lock (flushLock) {
        if (tier == HistoryTier.Raw) {
          List<RawSample> raw = new List<RawSample>();
          foreach (HistoryPoint p in points) {
            raw.Add(new RawSample { Series = id, Second = LongHistoryFormat.ToUnix(p.TimeUtc), Value = p.Average });
            if (p.TimeUtc < first) first = p.TimeUtc;
            if (p.TimeUtc > last) last = p.TimeUtc;
          }
          if (raw.Count > 0)
            writer.WriteRaw(raw.ToArray(), raw.Count, map);
        } else {
          List<SliceSample> slices = new List<SliceSample>();
          foreach (HistoryPoint p in points) {
            slices.Add(new SliceSample {
              Series = id, Second = LongHistoryFormat.ToUnix(p.TimeUtc), Minimum = p.Minimum, Average = p.Average,
              Maximum = p.Maximum, Count = p.Count
            });
            if (p.TimeUtc < first) first = p.TimeUtc;
            if (p.TimeUtc > last) last = p.TimeUtc;
          }
          if (slices.Count > 0)
            writer.WriteSlices(tier, slices, map);
        }
      }
      lock (catalogLock) {
        HistorySeriesInfo? info = catalog.Find(id);
        if (info != null && first != DateTime.MaxValue) {
          if (first < info.FirstUtc)
            info.FirstUtc = first;
          if (last > info.LastUtc)
            info.LastUtc = last;
        }
        catalogBytes = catalog.ToBytes();
      }
      System.IO.Directory.CreateDirectory(Directory);
      Maintenance.SafeFile.WriteAtomic(Path.Combine(Directory, LongHistoryCatalog.FileName), catalogBytes);
    }

    /// <summary>Deletes everything recorded; recording carries on from now.</summary>
    public void DeleteAll() {
      lock (flushLock) {
        recorder.Drain(out _, out _, out _, out _);
        quarters.Clear();
        store.DeleteAll();
        byte[] data;
        lock (catalogLock) {
          catalog.Clear();
          data = catalog.ToBytes();
        }
        System.IO.Directory.CreateDirectory(Directory);
        Maintenance.SafeFile.WriteAtomic(Path.Combine(Directory, LongHistoryCatalog.FileName), data);
      }
      rebind = true;
      RaiseChanged();
    }

    // ---- questions ------------------------------------------------------------------

    /// <summary>Every series ever recorded (copies).</summary>
    public IReadOnlyList<HistorySeriesInfo> Series {
      get {
        List<HistorySeriesInfo> list = new List<HistorySeriesInfo>();
        lock (catalogLock)
          foreach (HistorySeriesInfo info in catalog.All)
            list.Add(info.Copy());
        list.Sort((a, b) => a.Id.CompareTo(b.Id));
        return list;
      }
    }

    public HistorySeriesInfo? FindSeries(string sensor) {
      lock (catalogLock)
        return catalog.Find(sensor)?.Copy();
    }

    /// <summary>
    /// The tier a chart of <paramref name="span"/> reads: raw samples up to six
    /// hours, minute slices up to eight days, quarter hours beyond.
    /// </summary>
    public static HistoryTier ChooseTier(TimeSpan span) {
      if (span <= TimeSpan.FromHours(6))
        return HistoryTier.Raw;
      if (span <= TimeSpan.FromDays(8))
        return HistoryTier.Minute;
      return HistoryTier.Quarter;
    }

    /// <summary>The finest tier that still holds data from <paramref name="fromUtc"/>.</summary>
    private HistoryTier TierFor(DateTime fromUtc, DateTime nowUtc) {
      int retention = RetentionDays;
      if (fromUtc >= LongHistoryStore.TierCutoff(HistoryTier.Minute, nowUtc, retention))
        return HistoryTier.Minute;
      return HistoryTier.Quarter;
    }

    /// <summary>
    /// The points of a sensor over [<paramref name="fromUtc"/>, <paramref name="toUtc"/>),
    /// from <paramref name="tier"/> or the one <see cref="ChooseTier"/> picks.
    /// Data up to the last flush (at most a minute old).
    /// </summary>
    public HistorySeries Query(string sensor, DateTime fromUtc, DateTime toUtc, HistoryTier? tier = null) {
      HistorySeriesInfo? info = FindSeries(sensor);
      DateTime now = clock();
      HistoryTier chosen = tier ?? ChooseTier(toUtc - fromUtc);
      if (chosen == HistoryTier.Raw && fromUtc < LongHistoryStore.TierCutoff(HistoryTier.Raw, now, RetentionDays) &&
        tier == null)
        chosen = HistoryTier.Minute;
      DateTime from = fromUtc;
      DateTime cutoff = LongHistoryStore.TierCutoff(HistoryTier.Quarter, now, RetentionDays);
      if (from < cutoff)
        from = cutoff;
      IReadOnlyList<HistoryPoint> points = info == null || from >= toUtc ? Array.Empty<HistoryPoint>()
        : store.Read(info.Id, chosen, from, toUtc);
      TimeSpan interval = chosen == HistoryTier.Raw ? TimeSpan.FromSeconds(IntervalSeconds)
        : TimeSpan.FromSeconds(LongHistoryFormat.SliceSeconds(chosen));
      return new HistorySeries(info, chosen, fromUtc, toUtc, points, interval);
    }

    /// <summary>Whether any data exists from before <paramref name="olderThanUtc"/> (for offering longer ranges).</summary>
    public bool HasDataBefore(DateTime olderThanUtc) {
      DateTime? oldest = store.OldestFile();
      return oldest.HasValue && oldest.Value < olderThanUtc;
    }

    /// <summary>Reads a series with its loads and pairs them into steady banded readings.</summary>
    internal List<HistoryAnalysis.Banded>? ReadBanded(HistorySeriesInfo info, DateTime fromUtc, DateTime toUtc,
      HistoryTier tier) {
      HistorySeriesInfo? load = info.Load != null ? FindSeries(info.Load) : null;
      HistorySeriesInfo? extra = info.ExtraLoad != null ? FindSeries(info.ExtraLoad) : null;
      if (info.Load != null && load == null && extra == null)
        return null;
      Dictionary<int, List<HistoryPoint>> lists = new Dictionary<int, List<HistoryPoint>> {
        [info.Id] = new List<HistoryPoint>()
      };
      if (load != null)
        lists[load.Id] = new List<HistoryPoint>();
      if (extra != null)
        lists[extra.Id] = new List<HistoryPoint>();
      store.Scan(tier, fromUtc, toUtc, lists.ContainsKey, (series, p) => lists[series].Add(p));
      foreach (List<HistoryPoint> list in lists.Values)
        LongHistoryFormat.SortAndMerge(list);
      return HistoryAnalysis.Pair(lists[info.Id], load != null ? lists[load.Id] : null,
        extra != null ? lists[extra.Id] : null, tier);
    }

    /// <summary>
    /// The readings of a sensor at one load band over a range (steady minutes;
    /// quarter hours for data older than the minute tier keeps). Null when the
    /// sensor was not recorded, its load is unknown, or nothing matches.
    /// </summary>
    public LoadBandStatistics? StatisticsAtLoad(string sensor, LoadBand band, DateTime fromUtc, DateTime toUtc) {
      HistorySeriesInfo? info = FindSeries(sensor);
      if (info == null)
        return null;
      HistoryTier tier = TierFor(fromUtc, clock());
      List<HistoryAnalysis.Banded>? banded = ReadBanded(info, fromUtc, toUtc, tier);
      return banded == null ? null : HistoryAnalysis.Statistics(banded, band, fromUtc, toUtc, tier);
    }

    /// <summary>"Now" is the last two days.</summary>
    public static readonly TimeSpan NowWindow = TimeSpan.FromHours(48);

    /// <summary>A past window is two days around the same time <c>n</c> days ago.</summary>
    public static readonly TimeSpan PastWindow = TimeSpan.FromHours(48);

    public static readonly int[] CompareDays = { 7, 30, 365 };

    /// <summary>
    /// A sensor's last two days against two days around the same time
    /// <paramref name="daysAgo"/> days ago, band by band (load matched the
    /// same way as cooling health).
    /// </summary>
    public PastComparison CompareWithPast(string sensor, int daysAgo) {
      return CompareWithPast(sensor, daysAgo, clock());
    }

    internal PastComparison CompareWithPast(string sensor, int daysAgo, DateTime nowUtc) {
      HistorySeriesInfo? info = FindSeries(sensor);
      DateTime nowFrom = nowUtc - NowWindow;
      DateTime center = nowUtc.AddDays(-daysAgo);
      DateTime pastFrom = center - TimeSpan.FromTicks(PastWindow.Ticks / 2);
      DateTime pastTo = center + TimeSpan.FromTicks(PastWindow.Ticks / 2);
      PastComparison result = new PastComparison {
        Sensor = sensor,
        Name = info?.Name ?? "",
        SensorType = info?.SensorType ?? SensorType.Temperature,
        DaysAgo = daysAgo,
        NowFromUtc = nowFrom,
        PastFromUtc = pastFrom,
        PastToUtc = pastTo
      };
      List<string> limits = new List<string>();
      if (info == null) {
        limits.Add(Tr("This sensor is not recorded in the long history."));
        result.Limits = limits;
        return result;
      }
      HistoryTier pastTier = TierFor(pastFrom, nowUtc);
      List<HistoryAnalysis.Banded>? now = ReadBanded(info, nowFrom, nowUtc, HistoryTier.Minute);
      List<HistoryAnalysis.Banded>? past = ReadBanded(info, pastFrom, pastTo, pastTier);
      if (now == null || past == null) {
        limits.Add(Tr("The load this sensor depends on was not recorded, so readings cannot be matched by load."));
        result.Limits = limits;
        return result;
      }
      result.Bands = HistoryAnalysis.Compare(now, nowFrom, nowUtc, HistoryTier.Minute, past, pastFrom, pastTo, pastTier);
      if (info.Load == null)
        limits.Add(Tr("No load is known for this sensor, so every reading counts as one band."));
      if (pastTier == HistoryTier.Quarter)
        limits.Add(Tr("Readings from then are kept as 15-minute averages, so short loads blur into the band around them."));
      if (info.SensorType == SensorType.Temperature)
        limits.Add(RoomLimit);
      result.Limits = limits;
      return result;
    }

    /// <summary>The limit of a temperature comparison that the room is not counted, as shown.</summary>
    public static string RoomLimit => Tr("Room temperature is not taken into account: a warmer or colder room moves every reading.");

    /// <summary>The comparison with a week, a month and a year ago.</summary>
    public IReadOnlyList<PastComparison> CompareWithPast(string sensor) {
      DateTime now = clock();
      List<PastComparison> list = new List<PastComparison>();
      foreach (int days in CompareDays)
        list.Add(CompareWithPast(sensor, days, now));
      return list;
    }

    /// <summary>The window of "lately" for anomalies.</summary>
    public static readonly TimeSpan RecentWindow = TimeSpan.FromHours(24);

    /// <summary>The baseline anomalies compare against.</summary>
    public static readonly TimeSpan UsualWindow = TimeSpan.FromDays(30);

    /// <summary>
    /// Temperatures that ran unusually warm for their load in the last day,
    /// against the 30 days before (median and median absolute deviation per
    /// load band). Notes, not alarms: nothing here notifies.
    /// </summary>
    public IReadOnlyList<TemperatureAnomaly> FindAnomalies() {
      return FindAnomalies(clock());
    }

    internal IReadOnlyList<TemperatureAnomaly> FindAnomalies(DateTime nowUtc) {
      List<TemperatureAnomaly> result = new List<TemperatureAnomaly>();
      DateTime recentFrom = nowUtc - RecentWindow;
      DateTime usualFrom = nowUtc - UsualWindow;
      foreach (HistorySeriesInfo info in Series) {
        if (info.SensorType != SensorType.Temperature || info.Load == null || info.LastUtc < recentFrom)
          continue;
        List<HistoryAnalysis.Banded>? banded = ReadBanded(info, usualFrom, nowUtc, HistoryTier.Minute);
        if (banded == null)
          continue;
        TemperatureAnomaly? anomaly = HistoryAnalysis.FindAnomaly(banded, recentFrom, nowUtc, usualFrom, recentFrom);
        if (anomaly == null)
          continue;
        anomaly.Sensor = info.Sensor;
        anomaly.Name = info.Name;
        anomaly.HardwareName = info.HardwareName;
        anomaly.Part = info.Part;
        result.Add(anomaly);
      }
      result.Sort((a, b) => b.Score.CompareTo(a.Score));
      return result;
    }

    public HistoryUsage Usage() {
      int count;
      lock (catalogLock)
        count = catalog.Count;
      return new HistoryUsage {
        Bytes = store.TotalBytes(),
        Series = count,
        OldestUtc = store.OldestFile(),
        LimitBytes = (long)LimitMegabytes * 1024 * 1024,
        DroppedSamples = recorder.Dropped,
        DamagedFiles = store.DamagedFiles
      };
    }

    /// <summary>Sensors being recorded right now, by identifier.</summary>
    public IReadOnlyList<string> RecordedSensors {
      get {
        List<string> list = new List<string>();
        foreach (RecorderSlot slot in recorder.Slots)
          list.Add(slot.Sensor.Identifier.ToString());
        return list;
      }
    }
  }

  /// <summary>Encodes drained samples into blocks and appends them, one block per file period.</summary>
  internal sealed class LongHistoryBlockWriter {

    private readonly LongHistoryStore store;
    private readonly LongHistoryFormat.BlockBuilder builder = new LongHistoryFormat.BlockBuilder();

    public LongHistoryBlockWriter(LongHistoryStore store) {
      this.store = store;
    }

    private static long PeriodKey(HistoryTier tier, long second) {
      if (tier != HistoryTier.Quarter)
        return Math.DivRem(second, 86400, out long rest) - (rest < 0 ? 1 : 0);
      DateTime t = LongHistoryFormat.FromUnix(second);
      return t.Year * 12L + t.Month;
    }

    public void WriteRaw(RawSample[] samples, int count, Dictionary<int, int> decimals) {
      RawSample[] sorted = new RawSample[count];
      Array.Copy(samples, sorted, count);
      Array.Sort(sorted, (a, b) => {
        long pa = PeriodKey(HistoryTier.Raw, a.Second), pb = PeriodKey(HistoryTier.Raw, b.Second);
        if (pa != pb)
          return pa.CompareTo(pb);
        if (a.Series != b.Series)
          return a.Series.CompareTo(b.Series);
        return a.Second.CompareTo(b.Second);
      });
      int i = 0;
      while (i < count) {
        long period = PeriodKey(HistoryTier.Raw, sorted[i].Second);
        long baseSecond = sorted[i].Second;
        int end = i;
        while (end < count && PeriodKey(HistoryTier.Raw, sorted[end].Second) == period) {
          baseSecond = Math.Min(baseSecond, sorted[end].Second);
          end++;
        }
        builder.Begin(baseSecond);
        int series = -1;
        for (int k = i; k < end; k++) {
          if (sorted[k].Series != series) {
            series = sorted[k].Series;
            builder.BeginGroup(series, decimals.TryGetValue(series, out int d) ? d : 1);
          }
          builder.AddRaw(sorted[k].Second, sorted[k].Value);
        }
        builder.Finish();
        store.Append(HistoryTier.Raw, LongHistoryFormat.FromUnix(baseSecond), builder.Buffer, builder.Length);
        i = end;
      }
    }

    public void WriteSlices(HistoryTier tier, List<SliceSample> slices, Dictionary<int, int> decimals) {
      slices.Sort((a, b) => {
        long pa = PeriodKey(tier, a.Second), pb = PeriodKey(tier, b.Second);
        if (pa != pb)
          return pa.CompareTo(pb);
        if (a.Series != b.Series)
          return a.Series.CompareTo(b.Series);
        return a.Second.CompareTo(b.Second);
      });
      int i = 0;
      while (i < slices.Count) {
        long period = PeriodKey(tier, slices[i].Second);
        long baseSecond = slices[i].Second;
        int end = i;
        while (end < slices.Count && PeriodKey(tier, slices[end].Second) == period) {
          baseSecond = Math.Min(baseSecond, slices[end].Second);
          end++;
        }
        builder.Begin(baseSecond);
        int series = -1;
        for (int k = i; k < end; k++) {
          SliceSample s = slices[k];
          if (s.Series != series) {
            series = s.Series;
            builder.BeginGroup(series, decimals.TryGetValue(series, out int d) ? d : 1);
          }
          builder.AddSlice(s.Second, s.Minimum, s.Average, s.Maximum, s.Count);
        }
        builder.Finish();
        store.Append(tier, LongHistoryFormat.FromUnix(baseSecond), builder.Buffer, builder.Length);
        i = end;
      }
    }
  }
}
