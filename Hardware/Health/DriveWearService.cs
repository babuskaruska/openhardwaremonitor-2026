/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using OpenHardwareMonitor.Hardware.HDD;

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>
  /// Drive wear forecast: keeps one row a day per solid state drive with its
  /// lifetime writes and health counters, learns how much is written a day,
  /// and forecasts when the drive's rated endurance is used up.
  ///
  /// <para>Usage like <see cref="CoolingHealthService"/>: <see cref="Load"/>
  /// once; <see cref="Sample()"/> on the sensor thread after every update
  /// (it does its work once a minute and returns at once otherwise);
  /// <see cref="Maintain"/> every few minutes; <see cref="Save"/> at exit.</para>
  ///
  /// <para>Threading: <see cref="Sample()"/> takes a private lock for a few
  /// microseconds once a minute and allocates nothing in steady state (a
  /// row per drive and day). Everything else copies under the lock and works
  /// outside it.</para>
  /// </summary>
  public sealed class DriveWearService {

    public const string FileName = "drive-wear.json";

    /// <summary>The settings key of <see cref="Enabled"/>.</summary>
    public const string EnabledSetting = "driveWear.enabled";

    /// <summary>How often the drives are read; their counters change slowly.</summary>
    internal static readonly TimeSpan SampleInterval = TimeSpan.FromMinutes(1);

    public static readonly TimeSpan SaveInterval = TimeSpan.FromMinutes(30);

    /// <summary>Daily rows are kept this long.</summary>
    internal const int RetentionDays = 800;

    private readonly object sync = new object();
    private readonly object fileSync = new object();
    private readonly IComputer computer;
    private readonly ISettings settings;
    private readonly Func<DateTime> clock;
    private readonly TimeZoneInfo zone;
    private readonly SensorIndex index;
    private readonly List<DriveBinding> bindings = new List<DriveBinding>();
    private DriveWearHistory history;
    private int indexVersion = -1;
    private DateTime nextSampleUtc = DateTime.MinValue;
    private volatile bool enabled;
    private volatile bool loading;
    private volatile DriveWearReport? latest;
    private volatile string? loadProblem;
    private bool dirty;
    private DateTime lastSaveUtc;

    public DriveWearService(IComputer computer, ISettings settings, string dataDirectory)
      : this(computer, settings, dataDirectory, null, null) {
    }

    internal DriveWearService(IComputer computer, ISettings settings, string dataDirectory,
      Func<DateTime>? utcClock, TimeZoneInfo? timeZone) {
      this.computer = computer ?? throw new ArgumentNullException(nameof(computer));
      this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
      if (string.IsNullOrWhiteSpace(dataDirectory))
        throw new ArgumentException("A data folder is required.", nameof(dataDirectory));
      FilePath = Path.Combine(dataDirectory, FileName);
      clock = utcClock ?? (() => DateTime.UtcNow);
      zone = timeZone ?? TimeZoneInfo.Local;
      index = new SensorIndex(computer);
      history = new DriveWearHistory { CreatedUtc = clock() };
      enabled = settings.GetValue(EnabledSetting, "true") != "false";
      lastSaveUtc = clock();
    }

    public string FilePath { get; }

    /// <summary>Whether drives are recorded. Off keeps what was recorded.</summary>
    public bool Enabled {
      get { return enabled; }
      set {
        if (enabled == value)
          return;
        enabled = value;
        settings.SetValue(EnabledSetting, value ? "true" : "false");
        Evaluate();
        RaiseChanged();
      }
    }

    public DriveWearReport? LatestReport {
      get { return latest; }
    }

    public string? LoadProblem {
      get { return loadProblem; }
    }

    /// <summary>Raised after loading, an evaluation by <see cref="Maintain"/>, or switching on or off.</summary>
    public event EventHandler? Changed;

    // ---- sampling ---------------------------------------------------------------

    /// <summary>Call on the sensor thread after every update; reads the drives once a minute.</summary>
    public void Sample() {
      if (!enabled)
        return;
      Sample(clock());
    }

    internal void Sample(DateTime utc) {
      if (!enabled || loading)
        return;
      // Unlocked check first: 59 of 60 calls end here.
      if (utc < nextSampleUtc && nextSampleUtc - utc <= SampleInterval)
        return;
      lock (sync) {
        nextSampleUtc = utc + SampleInterval;
        if (index.Refresh() || index.Version != indexVersion)
          Rebuild(utc);
        DateTime today = HealthFile.LocalDate(utc, zone);
        foreach (DriveBinding b in bindings)
          Read(b, today, utc);
      }
    }

    private void Read(DriveBinding b, DateTime today, DateTime utc) {
      DriveRecord r = b.Record;
      double written = Value(b.Written, 0, 1e9);
      double life = Value(b.Life, 0, 100);
      if (double.IsNaN(written) && double.IsNaN(life))
        return;   // nothing read yet (the drive polls its health log every 30 s)
      r.LastSeenUtc = utc;
      List<DriveDay> days = r.Days;
      // Rows more than a day ahead come from a clock set far forward and
      // corrected; kept, they would stop all recording until that date.
      while (days.Count > 0 && days[days.Count - 1].Date > today.AddDays(1)) {
        days.RemoveAt(days.Count - 1);
        dirty = true;
      }
      if (days.Count == 0 || days[days.Count - 1].Date < today) {
        days.Add(DriveDay.Empty(today));
        dirty = true;
      } else if (days[days.Count - 1].Date > today) {
        return;   // the clock went back across midnight: keep the newer row
      }

      // A step of the wear indicator seen as it happened (within a minute):
      // what had been written at that moment. A step that happened while
      // the application was not running is not counted, since its moment
      // is unknown. Two steps give the writes per 1 % of this very drive.
      if (!double.IsNaN(life) && !double.IsNaN(written)) {
        if (!double.IsNaN(b.SessionLife) && life < b.SessionLife)
          r.Steps.Add(new WearStep(today, written, life));
        b.SessionLife = life;
      }

      int last = days.Count - 1;
      DriveDay day = days[last];
      if (!double.IsNaN(written))
        day.Written = written;
      if (!double.IsNaN(life))
        day.Life = life;
      Set(ref day.Spare, Value(b.Spare, 0, 255));
      Set(ref day.SpareThreshold, Value(b.SpareThreshold, 0, 255));
      Set(ref day.MediaErrors, Value(b.MediaErrors, 0, 1e12));
      Set(ref day.UnsafeShutdowns, Value(b.UnsafeShutdowns, 0, 1e12));
      Set(ref day.ThrottleEvents, Value(b.ThrottleEvents, 0, 1e12));
      Set(ref day.PowerOnHours, Value(b.PowerOnHours, 0, 1e9));
      double temperature = Value(b.Temperature, -20, 150);
      if (!double.IsNaN(temperature) && (double.IsNaN(day.MaxTemperature) || temperature > day.MaxTemperature))
        day.MaxTemperature = temperature;
      days[last] = day;
    }

    private static void Set(ref double field, double value) {
      if (!double.IsNaN(value))
        field = value;
    }

    private static double Value(ISensor? sensor, double min, double max) {
      if (sensor == null)
        return double.NaN;
      float? value = sensor.Value;
      if (!value.HasValue || float.IsNaN(value.Value) || value.Value < min || value.Value > max)
        return double.NaN;
      return value.Value;
    }

    // ---- drives -----------------------------------------------------------------

    /// <summary>The sensors of one drive. Under the lock.</summary>
    private sealed class DriveBinding {
      public DriveRecord Record = null!;
      /// <summary>The remaining life last read in this session, NaN before the first reading.</summary>
      public double SessionLife = double.NaN;
      public ISensor? Written, Life, Spare, SpareThreshold, MediaErrors, UnsafeShutdowns, ThrottleEvents,
        PowerOnHours, Temperature;
    }

    private static readonly string[] WrittenNames = {
      "Total Bytes Written", "Host Writes", "Host Writes To Controller"
    };

    private void Rebuild(DateTime utc) {
      indexVersion = index.Version;
      bindings.Clear();
      DateTime today = HealthFile.LocalDate(utc, zone);
      HashSet<DriveRecord> bound = new HashSet<DriveRecord>();
      foreach (IHardware hardware in computer.Hardware) {
        if (hardware.HardwareType != HardwareType.HDD)
          continue;
        DriveBinding? b = Bind(hardware);
        if (b == null)
          continue;
        string id = hardware.Identifier.ToString();
        // The same drive in another slot keeps its history: match by name when the id is new.
        DriveRecord? record = history.Find(id);
        if (record != null && (record.Name != hardware.Name || bound.Contains(record)))
          record = null;
        if (record == null) {
          DriveRecord? byName = null;
          int matches = 0;
          foreach (DriveRecord r in history.Drives)
            if (r.Name == hardware.Name && !bound.Contains(r)) {
              byName = r;
              matches++;
            }
          if (matches == 1)
            record = byName;
        }
        // Another drive held this id before: its record moves out of the way.
        DriveRecord? holder = history.Find(id);
        if (holder != null && holder != record && !bound.Contains(holder))
          holder.Id = id + "#" + holder.Name;
        if (record == null) {
          record = new DriveRecord(id, hardware.Name) { FirstSeen = today };
          history.Drives.Add(record);
        }
        record.Id = id;
        record.Name = hardware.Name;
        record.LastSeenUtc = utc;
        if (hardware is IDriveCapacity capacity && capacity.CapacityGigabytes.HasValue)
          record.CapacityGigabytes = capacity.CapacityGigabytes.Value;
        else if (TestCapacity != null && TestCapacity(hardware).HasValue)
          record.CapacityGigabytes = TestCapacity(hardware)!.Value;
        b.Record = record;
        bound.Add(record);
        bindings.Add(b);
      }
      dirty = true;
    }

    /// <summary>A capacity for simulated drives (tests).</summary>
    internal Func<IHardware, double?>? TestCapacity;

    private static DriveBinding? Bind(IHardware hardware) {
      DriveBinding b = new DriveBinding();
      foreach (ISensor s in hardware.Sensors) {
        switch (s.SensorType) {
          case SensorType.Data:
            int rank = Array.IndexOf(WrittenNames, s.DefaultName);
            if (rank >= 0 && (b.Written == null || rank < Array.IndexOf(WrittenNames, b.Written.DefaultName)))
              b.Written = s;
            break;
          case SensorType.Level:
            if (s.DefaultName == "Remaining Life") b.Life = s;
            else if (s.DefaultName == "Available Spare") b.Spare = s;
            else if (s.DefaultName == "Available Spare Threshold") b.SpareThreshold = s;
            break;
          case SensorType.Factor:
            if (s.DefaultName == "Media Errors") b.MediaErrors = s;
            else if (s.DefaultName == "Unsafe Shutdowns") b.UnsafeShutdowns = s;
            else if (s.DefaultName == "Thermal Throttle Events") b.ThrottleEvents = s;
            else if (s.DefaultName == "Power On Hours") b.PowerOnHours = s;
            break;
          case SensorType.Temperature:
            if (b.Temperature == null || s.DefaultName == "Temperature")
              b.Temperature = s;
            break;
        }
      }
      // Hard disks report neither: they do not wear by writing.
      return b.Written != null || b.Life != null ? b : null;
    }

    // ---- evaluation -------------------------------------------------------------

    /// <summary>Rates, forecasts and verdicts for every drive. Milliseconds; not for the sensor thread.</summary>
    public DriveWearReport Evaluate() {
      DriveWearHistory copy;
      HashSet<string> present = new HashSet<string>();
      DateTime now;
      lock (sync) {
        now = clock();
        copy = history.Copy();
        foreach (DriveBinding b in bindings)
          present.Add(b.Record.Id);
      }
      DriveWearReport report = DriveWearEvaluator.Evaluate(copy, present, HealthFile.LocalDate(now, zone), now,
        enabled, loadProblem);
      latest = report;
      return report;
    }

    /// <summary>The periodic job: prunes, evaluates, saves when due and raises <see cref="Changed"/>.</summary>
    public DriveWearReport Maintain() {
      DateTime now = clock();
      lock (sync)
        Prune(HealthFile.LocalDate(now, zone));
      DriveWearReport report = Evaluate();
      if (dirty && now - lastSaveUtc >= SaveInterval)
        Save();
      RaiseChanged();
      return report;
    }

    private void Prune(DateTime today) {
      DateTime cutoff = today.AddDays(-RetentionDays);
      for (int i = history.Drives.Count - 1; i >= 0; i--) {
        DriveRecord r = history.Drives[i];
        bool live = false;
        foreach (DriveBinding b in bindings)
          live |= b.Record == r;
        if (!live && r.LastSeenUtc.Date < today.AddDays(-365)) {
          history.Drives.RemoveAt(i);
          dirty = true;
          continue;
        }
        int removed = r.Days.RemoveAll(d => d.Date < cutoff);
        if (removed > 0)
          dirty = true;
      }
    }

    // ---- persistence ------------------------------------------------------------

    /// <summary>Writes the file atomically. False when it could not be written.</summary>
    public bool Save() {
      if (loading)
        return false;
      DriveWearHistory copy;
      DateTime now;
      lock (sync) {
        now = clock();
        copy = history.Copy();
        dirty = false;
        lastSaveUtc = now;
      }
      try {
        byte[] data = copy.Serialize(now);
        lock (fileSync)
          HealthFile.Write(FilePath, data);
        return true;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        lock (sync)
          dirty = true;
        return false;
      }
    }

    /// <summary>Reads the file; a damaged one is moved aside and the backup tried.</summary>
    public void Load() {
      loading = true;
      try {
        DriveWearHistory? loaded;
        string? problem;
        lock (fileSync)
          loaded = HealthFile.Read(FilePath, "drive wear history", DriveWearHistory.Deserialize, out problem);
        lock (sync) {
          history = loaded ?? new DriveWearHistory { CreatedUtc = clock() };
          bindings.Clear();
          indexVersion = -1;
          nextSampleUtc = DateTime.MinValue;
          loadProblem = problem;
          dirty = problem != null;
        }
      } finally {
        loading = false;
      }
      RaiseChanged();
    }

    /// <summary>Deletes everything recorded and starts over.</summary>
    public void ResetData() {
      lock (sync) {
        history = new DriveWearHistory { CreatedUtc = clock() };
        bindings.Clear();
        indexVersion = -1;
        nextSampleUtc = DateTime.MinValue;
        loadProblem = null;
        dirty = true;
      }
      Save();
      Evaluate();
      RaiseChanged();
    }

    private void RaiseChanged() {
      Changed?.Invoke(this, EventArgs.Empty);
    }
  }
}
