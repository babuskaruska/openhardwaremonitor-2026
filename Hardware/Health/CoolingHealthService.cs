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

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>
  /// Cooling health: learns, over weeks and months, how warm each component
  /// runs at each load level, and tells when its cooling got worse (dust,
  /// dried paste, a weakening fan or pump, a blocked filter).
  ///
  /// <para>Usage: create one with the computer, the settings and the data
  /// folder; call <see cref="Load"/> once; call <see cref="Sample()"/> on the
  /// sensor thread after every update; call <see cref="Maintain"/> every few
  /// minutes from a timer (it evaluates, raises <see cref="ComponentWorse"/>
  /// and saves when due); call <see cref="Save"/> at exit. Readers use
  /// <see cref="Evaluate"/> or the cached <see cref="LatestReport"/>.</para>
  ///
  /// <para>Threading: <see cref="Sample()"/> takes a private lock for a few
  /// microseconds and allocates nothing in steady state. Every other member
  /// may be called from any thread; evaluation and saving copy what they need
  /// under the lock and do their work outside it. Events are raised on the
  /// thread that called the method raising them, never under the lock.</para>
  /// </summary>
  public sealed class CoolingHealthService {

    public const string FileName = "cooling-history.json";

    /// <summary>The settings key of <see cref="Enabled"/> ("true" or "false").</summary>
    public const string EnabledSetting = "coolingHealth.enabled";

    /// <summary>How often <see cref="Maintain"/> saves while something changed.</summary>
    public static readonly TimeSpan SaveInterval = TimeSpan.FromMinutes(10);

    private const int MaxEvents = 200;

    /// <summary>Before the first sensor reading, parts seen this recently count as present.</summary>
    private const double RecentlySeenDays = 7;

    private readonly object sync = new object();
    private readonly object fileSync = new object();
    private readonly ISettings settings;
    private readonly Func<DateTime> clock;
    private readonly TimeZoneInfo zone;
    private readonly CoolingSampler sampler;
    private CoolingHistory history;
    private volatile bool enabled;
    private volatile bool fahrenheit;
    private volatile CoolingReport? latest;
    private volatile string? loadProblem;
    private volatile bool loading;
    private bool dirty;
    private DateTime lastSaveUtc;

    /// <param name="computer">The computer whose sensors are learned.</param>
    /// <param name="settings">Where <see cref="Enabled"/> is kept.</param>
    /// <param name="dataDirectory">The folder for <see cref="FileName"/>, normally
    /// <see cref="Maintenance.AppDataPaths.Root"/>.</param>
    public CoolingHealthService(IComputer computer, ISettings settings, string dataDirectory)
      : this(computer, settings, dataDirectory, null, null) {
    }

    /// <summary>With a clock and time zone for simulations.</summary>
    internal CoolingHealthService(IComputer computer, ISettings settings, string dataDirectory,
      Func<DateTime>? utcClock, TimeZoneInfo? timeZone) {
      if (computer == null)
        throw new ArgumentNullException(nameof(computer));
      this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
      if (string.IsNullOrWhiteSpace(dataDirectory))
        throw new ArgumentException("A data folder is required.", nameof(dataDirectory));
      FilePath = Path.Combine(dataDirectory, FileName);
      clock = utcClock ?? (() => DateTime.UtcNow);
      zone = timeZone ?? TimeZoneInfo.Local;
      history = new CoolingHistory { CreatedUtc = clock() };
      sampler = new CoolingSampler(computer, history, zone);
      sampler.HistoryChanged = () => dirty = true;
      enabled = settings.GetValue(EnabledSetting, "true") != "false";
      lastSaveUtc = clock();
    }

    /// <summary>The history file.</summary>
    public string FilePath { get; }

    /// <summary>
    /// Whether samples are learned. Off keeps what was learned; on again
    /// continues. Stored in the settings under <see cref="EnabledSetting"/>.
    /// </summary>
    public bool Enabled {
      get { return enabled; }
      set {
        if (enabled == value)
          return;
        lock (sync) {
          enabled = value;
          sampler.Pause();
        }
        settings.SetValue(EnabledSetting, value ? "true" : "false");
        RaiseChanged();
      }
    }

    /// <summary>Whether finding texts use °F. Numbers in reports stay in °C.</summary>
    public bool Fahrenheit {
      get { return fahrenheit; }
      set { fahrenheit = value; }
    }

    /// <summary>The report of the last <see cref="Evaluate"/> or <see cref="Maintain"/>, or null.</summary>
    public CoolingReport? LatestReport {
      get { return latest; }
    }

    /// <summary>Why the history file could not be read at the last <see cref="Load"/>, or null.</summary>
    public string? LoadProblem {
      get { return loadProblem; }
    }

    /// <summary>
    /// Raised after an evaluation by <see cref="Maintain"/>, a baseline or
    /// data reset, loading, or switching learning on or off.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised by <see cref="Maintain"/> when a component's verdict becomes
    /// Worse, at most once per component every
    /// <see cref="CoolingThresholds.NotificationIntervalDays"/> days.
    /// </summary>
    public event EventHandler<CoolingNotification>? ComponentWorse;

    // ---- sampling ---------------------------------------------------------------

    /// <summary>Call on the sensor thread after every update. Allocation-free in steady state.</summary>
    public void Sample() {
      if (!enabled)
        return;
      Sample(clock());
    }

    internal void Sample(DateTime utc) {
      if (!enabled)
        return;
      lock (sync)
        sampler.Sample(utc);
    }

    // ---- evaluation -------------------------------------------------------------

    /// <summary>Compares every component with its baseline. Takes milliseconds; not for the sensor thread.</summary>
    public CoolingReport Evaluate() {
      EvaluationInput input;
      lock (sync)
        input = BuildInput(clock());
      CoolingReport report = CoolingEvaluator.Evaluate(input);
      latest = report;
      return report;
    }

    private DateTime Today(DateTime utc) {
      if (sampler.HasDay)
        return sampler.CurrentDate;
      return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).Date;
    }

    /// <summary>Copies what evaluation needs. Under the lock.</summary>
    private EvaluationInput BuildInput(DateTime utc) {
      Dictionary<ComponentRecord, DayRecord> today = sampler.SnapshotToday();
      HashSet<ComponentRecord> present = new HashSet<ComponentRecord>();
      foreach (ComponentRuntime runtime in sampler.Runtimes)
        present.Add(runtime.Record);
      EvaluationInput input = new EvaluationInput {
        NowUtc = utc,
        Today = Today(utc),
        Enabled = enabled,
        Fahrenheit = fahrenheit,
        AmbientId = sampler.Ambient != null ? history.AmbientId : null,
        AmbientName = sampler.Ambient != null ? history.AmbientName : null,
        LoadProblem = loadProblem
      };
      // Until the sensors have been read once (right after start, before the
      // hardware is open), nothing is known to be missing: a part seen in the
      // last week counts as present. Otherwise the page showed "Nothing
      // learned yet" for the first minutes after every start and update.
      bool detected = sampler.HasDay;
      foreach (ComponentRecord record in history.Components) {
        today.TryGetValue(record, out DayRecord? partial);
        bool isPresent = detected ? present.Contains(record)
          : (utc - record.LastSeenUtc).TotalDays <= RecentlySeenDays;
        input.Components.Add(ComponentSnapshot.From(record, partial, isPresent));
      }
      input.Events.AddRange(history.Events);
      return input;
    }

    /// <summary>
    /// The periodic job: evaluates, raises <see cref="ComponentWorse"/> for
    /// components that just became Worse, saves when something changed and
    /// <see cref="SaveInterval"/> has passed, and raises <see cref="Changed"/>.
    /// Call every few minutes from a timer or the thread pool.
    /// </summary>
    public CoolingReport Maintain() {
      DateTime now = clock();
      lock (sync)
        Prune(Today(now));
      CoolingReport report = Evaluate();
      List<CoolingNotification> notifications = new List<CoolingNotification>();
      lock (sync) {
        foreach (ComponentHealth component in report.Components) {
          ComponentRecord? record = history.Find(component.Id);
          if (record == null)
            continue;
          if (component.IsPresent && component.Verdict == CoolingVerdict.Worse &&
            record.LastVerdict != CoolingVerdict.Worse &&
            (!record.LastNotifiedUtc.HasValue ||
             (now - record.LastNotifiedUtc.Value).TotalDays >= CoolingThresholds.NotificationIntervalDays)) {
            record.LastNotifiedUtc = now;
            CoolingFinding? worst = null;
            foreach (CoolingFinding finding in component.Findings)
              if (finding.Kind == CoolingFindingKind.Worse) {
                worst = finding;
                break;
              }
            if (worst != null)
              notifications.Add(new CoolingNotification(component, worst));
          }
          if (record.LastVerdict != component.Verdict) {
            record.LastVerdict = component.Verdict;
            dirty = true;
          }
        }
      }
      if (dirty && now - lastSaveUtc >= SaveInterval)
        Save();
      EventHandler<CoolingNotification>? handler = ComponentWorse;
      if (handler != null)
        foreach (CoolingNotification notification in notifications)
          handler(this, notification);
      RaiseChanged();
      return report;
    }

    // ---- baselines --------------------------------------------------------------

    /// <summary>
    /// Starts a new baseline from tomorrow, for example after cleaning or new
    /// thermal paste. The old history stays; the event and the readings
    /// before it are kept, so the report can show the improvement once the
    /// new baseline has a few days.
    /// </summary>
    /// <param name="componentId">One component's <see cref="ComponentHealth.Id"/>, or null for all.</param>
    /// <param name="note">Optional, such as "Cleaned the dust filters".</param>
    public void SetBaseline(string? componentId, string? note = null) {
      lock (sync) {
        DateTime now = clock();
        DateTime today = Today(now);
        sampler.FlushDay();
        List<ComponentSnapshot> snapshots = new List<ComponentSnapshot>();
        foreach (ComponentRecord record in history.Components)
          snapshots.Add(ComponentSnapshot.From(record, null, false));
        Dictionary<DateTime, List<(string Id, double Temperature)>> idle = CoolingEvaluator.BuildIdleIndex(snapshots);

        EventRecord e = new EventRecord(now, CoolingEventKind.BaselineReset, componentId,
          string.IsNullOrWhiteSpace(note) ? null : note!.Trim()) { LocalDate = today };
        bool found = false;
        for (int i = 0; i < history.Components.Count; i++) {
          ComponentRecord record = history.Components[i];
          if (componentId != null && record.Id != componentId)
            continue;
          found = true;
          e.Before[record.Id] = CoolingEvaluator.CurrentLevel(snapshots[i], today, history.AmbientEpoch, idle);
          record.BaselineStart = today.AddDays(1);
          record.BaselineFromUser = true;
        }
        if (componentId != null && !found)
          throw new ArgumentException("No component with this id.", nameof(componentId));
        history.Events.Add(e);
        TrimEvents();
        dirty = true;
      }
      Evaluate();
      RaiseChanged();
    }

    /// <summary>Deletes everything learned and starts over (the file is rewritten).</summary>
    public void ResetData() {
      lock (sync) {
        DateTime now = clock();
        CoolingHistory fresh = new CoolingHistory { CreatedUtc = now };
        fresh.Events.Add(new EventRecord(now, CoolingEventKind.DataReset, null, null) { LocalDate = Today(now) });
        history = fresh;
        sampler.Attach(fresh);
        loadProblem = null;
        dirty = true;
      }
      Save();
      Evaluate();
      RaiseChanged();
    }

    // ---- persistence ------------------------------------------------------------

    /// <summary>
    /// Writes the history file atomically (today's partial day included).
    /// Returns false when it could not be written; the data stays in memory.
    /// </summary>
    public bool Save() {
      // Saving while the file is being read would replace it with the empty
      // history that exists until loading finishes.
      if (loading)
        return false;
      CoolingHistory copy;
      Dictionary<ComponentRecord, DayRecord> partial = new Dictionary<ComponentRecord, DayRecord>();
      DateTime now;
      lock (sync) {
        now = clock();
        copy = ShallowCopy(history);
        Dictionary<ComponentRecord, DayRecord> today = sampler.SnapshotToday();
        for (int i = 0; i < history.Components.Count; i++)
          if (today.TryGetValue(history.Components[i], out DayRecord? day))
            partial[copy.Components[i]] = day;
        dirty = false;
        lastSaveUtc = now;
      }
      try {
        // Serialization reads only the copies and immutable day records.
        byte[] data = CoolingStore.Serialize(copy, partial, now);
        lock (fileSync)
          CoolingStore.WriteFile(FilePath, data);
        return true;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        lock (sync)
          dirty = true;
        return false;
      }
    }

    private static CoolingHistory ShallowCopy(CoolingHistory source) {
      CoolingHistory copy = new CoolingHistory {
        AmbientId = source.AmbientId,
        AmbientName = source.AmbientName,
        AmbientEpoch = source.AmbientEpoch,
        CreatedUtc = source.CreatedUtc
      };
      foreach (ComponentRecord r in source.Components) {
        ComponentRecord c = new ComponentRecord(r.Id, r.Kind) {
          Name = r.Name, HardwareName = r.HardwareName, SensorName = r.SensorName,
          SecondaryName = r.SecondaryName, FanName = r.FanName, HasPower = r.HasPower,
          FirstSeen = r.FirstSeen, LastSeenUtc = r.LastSeenUtc, BaselineStart = r.BaselineStart,
          BaselineFromUser = r.BaselineFromUser, LastNotifiedUtc = r.LastNotifiedUtc, LastVerdict = r.LastVerdict
        };
        c.Days.AddRange(r.Days);
        copy.Components.Add(c);
      }
      copy.Events.AddRange(source.Events);
      return copy;
    }

    /// <summary>
    /// Reads the history file. A missing file starts empty. A damaged file
    /// is moved aside (cooling-history.corrupt-*.json) and the backup from
    /// the previous save is tried; a file from a newer version is moved
    /// aside too, never overwritten. <see cref="LoadProblem"/> says what happened.
    /// </summary>
    public void Load() {
      loading = true;
      try {
        LoadFile();
      } finally {
        loading = false;
      }
      RaiseChanged();
    }

    private void LoadFile() {
      CoolingHistory? loaded = null;
      string? problem = null;
      lock (fileSync) {
        if (File.Exists(FilePath)) {
          loaded = TryRead(FilePath, out problem);
          if (loaded == null && File.Exists(FilePath + ".bak")) {
            loaded = TryRead(FilePath + ".bak", out string? backupProblem);
            if (loaded != null)
              problem += " The previous save was restored.";
            else if (backupProblem != null)
              problem += " The backup could not be read either.";
          }
        }
      }
      lock (sync) {
        DateTime now = clock();
        history = loaded ?? new CoolingHistory { CreatedUtc = now };
        sampler.Attach(history);
        loadProblem = problem;
        Prune(Today(now));
        dirty = problem != null;
      }
    }

    private static CoolingHistory? TryRead(string path, out string? problem) {
      problem = null;
      byte[] data;
      try {
        data = Maintenance.SafeFile.ReadAllBytes(path);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        // Never overwrite a file that exists but could not be read (see SafeFile).
        if (!path.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
          Maintenance.SafeFile.MarkUnread(path);
        problem = "The cooling history could not be read: " + ex.Message;
        return null;
      }
      try {
        return CoolingStore.Deserialize(data);
      } catch (CoolingStore.NewerVersionException ex) {
        problem = ex.Message + " It was kept as " + MoveAside(path, ".v" +
          ex.Version.ToString(CultureInfo.InvariantCulture)) + "; learning starts over.";
      } catch (CoolingStore.CorruptHistoryException ex) {
        problem = ex.Message + " It was kept as " + MoveAside(path, ".corrupt-" +
          DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)) + "; learning starts over.";
      }
      return null;
    }

    // A free name: an earlier copy set aside (from a newer version, or the
    // previous save's backup) is never replaced.
    private static string MoveAside(string path, string suffix) {
      return Maintenance.SafeFile.MoveAside(path, suffix) ?? Path.GetFileName(path);
    }

    // ---- housekeeping -----------------------------------------------------------

    /// <summary>
    /// Drops days older than <see cref="CoolingThresholds.RetentionDays"/>
    /// (keeping the current baseline's days) and components not seen for as
    /// long. Under the lock.
    /// </summary>
    private void Prune(DateTime today) {
      DateTime cutoff = today.AddDays(-CoolingThresholds.RetentionDays);
      for (int i = history.Components.Count - 1; i >= 0; i--) {
        ComponentRecord record = history.Components[i];
        if (record.Days.Count == 0 ? record.FirstSeen < cutoff
          : record.Days[record.Days.Count - 1].Date < cutoff && record.LastSeenUtc.Date < cutoff) {
          bool live = false;
          foreach (ComponentRuntime runtime in sampler.Runtimes)
            if (runtime.Record == record)
              live = true;
          if (!live) {
            history.Components.RemoveAt(i);
            dirty = true;
            continue;
          }
        }
        if (record.Days.Count == 0 || record.Days[0].Date >= cutoff)
          continue;
        HashSet<DateTime> keep = BaselineDates(record);
        int before = record.Days.Count;
        record.Days.RemoveAll(day => day.Date < cutoff && !keep.Contains(day.Date));
        if (record.Days.Count != before)
          dirty = true;
      }
      TrimEvents();
    }

    private static HashSet<DateTime> BaselineDates(ComponentRecord record) {
      HashSet<DateTime> dates = new HashSet<DateTime>();
      foreach (LoadBand band in CoolingBands.All) {
        int n = 0;
        foreach (DayRecord day in record.Days) {
          BandDay? d = day[band];
          if (day.Date < record.BaselineStart || d == null ||
            d.Seconds < CoolingThresholds.MinutesPerDay(band) * 60)
            continue;
          dates.Add(day.Date);
          if (++n == CoolingThresholds.BaselineDays)
            break;
        }
      }
      return dates;
    }

    private void TrimEvents() {
      if (history.Events.Count > MaxEvents) {
        history.Events.RemoveRange(0, history.Events.Count - MaxEvents);
        dirty = true;
      }
    }

    private void RaiseChanged() {
      Changed?.Invoke(this, EventArgs.Empty);
    }
  }
}
