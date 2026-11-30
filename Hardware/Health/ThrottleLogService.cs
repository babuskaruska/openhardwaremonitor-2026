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
using OpenHardwareMonitor.Hardware.CPU;

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>
  /// The throttling log: notices when the processor or graphics card is held
  /// back (by heat, a power or current limit, or a signal from the board),
  /// and records each episode with its length, the reason, the peak
  /// temperature and power, and the program in the foreground when it
  /// started. It reads the limit flags the processor and graphics drivers
  /// already report (the "Limits" sensors); where the processor has no
  /// thermal flag, reaching its temperature limit counts as thermal.
  ///
  /// <para>Threading: <see cref="Sample()"/> runs on the sensor thread after
  /// every update; it reads a few sensor values under a private lock and
  /// allocates nothing in steady state (an episode allocates when it starts
  /// and ends). Everything else may run anywhere.</para>
  /// </summary>
  public sealed class ThrottleLogService {

    public const string FileName = "throttle-log.json";
    public const string EnabledSetting = "throttleLog.enabled";
    /// <summary>Whether the foreground program's name is noted with each episode ("true" by default).</summary>
    public const string RecordAppsSetting = "throttleLog.recordApps";

    /// <summary>A limit off for less than this continues the same episode, s.</summary>
    internal const double MergeGapSeconds = 10;
    /// <summary>Episodes shorter than this (limit on in total) are not kept, s.</summary>
    internal const double MinimumSeconds = 3;
    /// <summary>A longer gap between samples (sleep, a hang) ends every episode, s.</summary>
    internal const double MaxSampleGapSeconds = 15;
    internal const int MaxEpisodes = 5000;
    internal const int RetentionDays = 90;
    /// <summary>How often the hardware is checked for new limit sensors.</summary>
    internal static readonly TimeSpan RebindInterval = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan SaveInterval = TimeSpan.FromMinutes(10);

    private readonly object sync = new object();
    private readonly object fileSync = new object();
    private readonly IComputer computer;
    private readonly ISettings settings;
    private readonly Func<DateTime> clock;
    private readonly TimeZoneInfo zone;
    private readonly Func<string?> foreground;
    private readonly SensorIndex index;
    private readonly List<LimitBinding> bindings = new List<LimitBinding>();
    private ThrottleLogData log;
    private int indexVersion = -1;
    private DateTime nextRebindUtc = DateTime.MinValue;
    private DateTime lastSampleUtc;
    private bool hasLast;
    private volatile bool enabled;
    private volatile bool recordApps;
    private volatile bool loading;
    private volatile ThrottleReport? latest;
    private volatile string? loadProblem;
    private bool dirty;
    private DateTime lastSaveUtc;

    public ThrottleLogService(IComputer computer, ISettings settings, string dataDirectory)
      : this(computer, settings, dataDirectory, null, null, null) {
    }

    internal ThrottleLogService(IComputer computer, ISettings settings, string dataDirectory,
      Func<DateTime>? utcClock, TimeZoneInfo? timeZone, Func<string?>? foregroundApp) {
      this.computer = computer ?? throw new ArgumentNullException(nameof(computer));
      this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
      if (string.IsNullOrWhiteSpace(dataDirectory))
        throw new ArgumentException("A data folder is required.", nameof(dataDirectory));
      FilePath = Path.Combine(dataDirectory, FileName);
      clock = utcClock ?? (() => DateTime.UtcNow);
      zone = timeZone ?? TimeZoneInfo.Local;
      if (foregroundApp == null) {
        ForegroundApp app = new ForegroundApp();
        foregroundApp = app.Name;
      }
      foreground = foregroundApp;
      index = new SensorIndex(computer);
      log = new ThrottleLogData { CreatedUtc = clock() };
      enabled = settings.GetValue(EnabledSetting, "true") != "false";
      recordApps = settings.GetValue(RecordAppsSetting, "true") != "false";
      lastSaveUtc = clock();
    }

    public string FilePath { get; }

    public bool Enabled {
      get { return enabled; }
      set {
        if (enabled == value)
          return;
        lock (sync) {
          if (!value)
            CloseAll();
          enabled = value;
          hasLast = false;
        }
        settings.SetValue(EnabledSetting, value ? "true" : "false");
        Evaluate();
        RaiseChanged();
      }
    }

    /// <summary>Whether each episode notes the program in the foreground. Stays on this PC.</summary>
    public bool RecordApps {
      get { return recordApps; }
      set {
        recordApps = value;
        settings.SetValue(RecordAppsSetting, value ? "true" : "false");
      }
    }

    public ThrottleReport? LatestReport {
      get { return latest; }
    }

    public string? LoadProblem {
      get { return loadProblem; }
    }

    public event EventHandler? Changed;

    // ---- detection --------------------------------------------------------------

    /// <summary>One limit flag (or the derived temperature limit) and its episode in progress.</summary>
    private sealed class LimitBinding {
      public ISensor Sensor = null!;
      /// <summary>Active at or above this value: 0.5 for a flag, the temperature limit for a derived one.</summary>
      public double Threshold;
      public ThrottleDevice Device;
      public string HardwareName = "";
      public ThrottleReason Reason;
      public string? Detail;
      public ISensor? Temperature, Power, Pl1, Pl2;

      // The episode in progress.
      public bool Active;
      public DateTime StartUtc, LastActiveUtc;
      public double Seconds, PeakTemperature, PeakPower, Pl1Seconds, Pl2Seconds;
      public string? App;
    }

    /// <summary>Supplies the processor's temperature limit (TjMax minus the TCC offset) for the derived thermal limit.</summary>
    internal Func<IHardware, float?> TemperatureLimit = DefaultTemperatureLimit;

    private static float? DefaultTemperatureLimit(IHardware hardware) {
      CpuPowerLimits? limits = (hardware as GenericCPU)?.PowerLimits;
      if (limits?.TjMax == null)
        return null;
      return limits.TjMax.Value - (limits.TccOffset ?? 0);
    }

    internal static ThrottleDevice? DeviceOf(HardwareType type) {
      switch (type) {
        case HardwareType.CPU:
          return ThrottleDevice.Cpu;
        case HardwareType.GpuNvidia:
        case HardwareType.GpuAti:
        case HardwareType.GpuIntel:
          return ThrottleDevice.Gpu;
        default:
          return null;
      }
    }

    /// <summary>The reason and detail a limit sensor stands for, by its name.</summary>
    internal static (ThrottleReason Reason, string? Detail) Classify(string name) {
      string n = name.ToLowerInvariant();
      if (n.Contains("prochot"))
        return (ThrottleReason.Prochot, null);
      if (n.Contains("thermal"))
        return (ThrottleReason.Thermal, null);
      if (n.Contains("hardware slowdown"))
        return (ThrottleReason.Hardware, null);
      if (n.Contains("tdc"))
        return (ThrottleReason.Current, "TDC");
      if (n.Contains("edc"))
        return (ThrottleReason.Current, "EDC");
      if (n.Contains("current"))
        return (ThrottleReason.Current, null);
      if (n.Contains("ppt"))
        return (ThrottleReason.Power, "PPT");
      if (n.Contains("power"))
        return (ThrottleReason.Power, null);
      return (ThrottleReason.Other, name);
    }

    private void Rebuild() {
      indexVersion = index.Version;
      // Episodes in progress continue on the same sensors.
      List<LimitBinding> old = new List<LimitBinding>(bindings);
      bindings.Clear();
      foreach (IHardware hardware in computer.Hardware)
        BindHardware(hardware, old);
    }

    private void BindHardware(IHardware hardware, List<LimitBinding> old) {
      ThrottleDevice? device = DeviceOf(hardware.HardwareType);
      if (device == null)
        return;
      List<ISensor> limits = new List<ISensor>();
      ISensor? temperature = null, power = null, pl1 = null, pl2 = null;
      void Collect(IHardware h) {
        foreach (ISensor s in h.Sensors) {
          switch (s.SensorType) {
            case SensorType.Limit:
              limits.Add(s);
              break;
            case SensorType.Temperature:
              if (temperature == null || Rank(s.DefaultName) > Rank(temperature.DefaultName))
                temperature = s;
              break;
            case SensorType.Power:
              if (s.DefaultName == "CPU Power Limit PL1") pl1 = s;
              else if (s.DefaultName == "CPU Power Limit PL2") pl2 = s;
              else if (s.DefaultName.IndexOf("Limit", StringComparison.OrdinalIgnoreCase) < 0 &&
                s.DefaultName.IndexOf("TDP", StringComparison.Ordinal) < 0 &&
                (power == null || s.DefaultName == "CPU Package" || s.DefaultName == "GPU Power" || s.DefaultName == "Package"))
                power = s;
              break;
          }
        }
        foreach (IHardware sub in h.SubHardware)
          Collect(sub);
      }
      Collect(hardware);

      bool thermalFlag = false;
      foreach (ISensor limit in limits) {
        (ThrottleReason reason, string? detail) = Classify(limit.Name);
        thermalFlag |= reason == ThrottleReason.Thermal;
        Add(old, limit, 0.5, device.Value, hardware.Name, reason, detail, temperature, power, pl1, pl2);
      }
      // No thermal flag (or no flags at all): the processor at its
      // temperature limit is throttling by definition.
      if (!thermalFlag && device == ThrottleDevice.Cpu && temperature != null) {
        float? limit = TemperatureLimit(hardware);
        if (limit.HasValue && limit.Value > 50)
          Add(old, temperature, limit.Value - 1, device.Value, hardware.Name, ThrottleReason.Thermal, null,
            temperature, power, pl1, pl2);
      }
    }

    /// <summary>Which temperature stands for the chip: package or hot spot first.</summary>
    private static int Rank(string name) {
      switch (name) {
        case "CPU Package": return 5;
        case "Core (Tctl/Tdie)": return 4;
        case "CPU Core Max": return 3;
        case "GPU Core": return 5;
        case "GPU Hot Spot": return 4;
        default: return 0;
      }
    }

    private void Add(List<LimitBinding> old, ISensor sensor, double threshold, ThrottleDevice device, string name,
      ThrottleReason reason, string? detail, ISensor? temperature, ISensor? power, ISensor? pl1, ISensor? pl2) {
      LimitBinding? b = old.Find(x => ReferenceEquals(x.Sensor, sensor) && x.Reason == reason);
      if (b == null)
        b = new LimitBinding { Sensor = sensor };
      b.Threshold = threshold;
      b.Device = device;
      b.HardwareName = name;
      b.Reason = reason;
      b.Detail = detail;
      b.Temperature = temperature;
      b.Power = power;
      b.Pl1 = pl1;
      b.Pl2 = pl2;
      bindings.Add(b);
    }

    // ---- sampling ---------------------------------------------------------------

    /// <summary>Call on the sensor thread after every update.</summary>
    public void Sample() {
      if (!enabled)
        return;
      Sample(clock());
    }

    internal void Sample(DateTime utc) {
      if (!enabled || loading)
        return;
      lock (sync) {
        if (utc >= nextRebindUtc || nextRebindUtc - utc > RebindInterval) {
          nextRebindUtc = utc + RebindInterval;
          if (index.Refresh() || index.Version != indexVersion)
            Rebuild();
        }
        double dt = hasLast ? (utc - lastSampleUtc).TotalSeconds : 1;
        if (hasLast && dt <= 0 && dt > -1)
          return;   // the same moment again
        if (dt < 0 || dt > MaxSampleGapSeconds) {
          CloseAll();   // sleep or a clock change
          dt = 1;
        }
        hasLast = true;
        lastSampleUtc = utc;
        for (int i = 0; i < bindings.Count; i++)
          Step(bindings[i], utc, dt);
      }
    }

    private void Step(LimitBinding b, DateTime utc, double dt) {
      float? value = b.Sensor.Value;
      bool on = value.HasValue && !float.IsNaN(value.Value) && value.Value >= b.Threshold;
      if (on) {
        if (!b.Active) {
          b.Active = true;
          b.StartUtc = utc;
          b.Seconds = 0;
          b.PeakTemperature = double.NaN;
          b.PeakPower = double.NaN;
          b.Pl1Seconds = 0;
          b.Pl2Seconds = 0;
          b.App = recordApps ? SafeForeground() : null;
        }
        b.LastActiveUtc = utc;
        b.Seconds += dt;
        Peak(ref b.PeakTemperature, b.Temperature, -40, 150);
        double power = Read(b.Power, 0, 2000);
        if (!double.IsNaN(power) && (double.IsNaN(b.PeakPower) || power > b.PeakPower))
          b.PeakPower = power;
        if (b.Reason == ThrottleReason.Power && !double.IsNaN(power)) {
          // Intel: which of the two package limits is holding it.
          double pl1 = Read(b.Pl1, 1, 4000), pl2 = Read(b.Pl2, 1, 4000);
          if (!double.IsNaN(pl2) && pl2 > pl1 * 1.02 && power >= pl2 * 0.95)
            b.Pl2Seconds += dt;
          else if (!double.IsNaN(pl1) && power >= pl1 * 0.9)
            b.Pl1Seconds += dt;
        }
      } else if (b.Active && (utc - b.LastActiveUtc).TotalSeconds >= MergeGapSeconds) {
        Close(b);
      }
    }

    private string? SafeForeground() {
      try {
        return foreground();
      } catch (Exception) {
        return null;   // a name is a nicety; never worth an error on the sensor thread
      }
    }

    private static void Peak(ref double peak, ISensor? sensor, double min, double max) {
      double v = Read(sensor, min, max);
      if (!double.IsNaN(v) && (double.IsNaN(peak) || v > peak))
        peak = v;
    }

    private static double Read(ISensor? sensor, double min, double max) {
      if (sensor == null)
        return double.NaN;
      float? value = sensor.Value;
      if (!value.HasValue || float.IsNaN(value.Value) || value.Value < min || value.Value > max)
        return double.NaN;
      return value.Value;
    }

    /// <summary>Ends an episode in progress and keeps it when long enough. Under the lock.</summary>
    private void Close(LimitBinding b) {
      if (!b.Active)
        return;
      b.Active = false;
      ThrottleEpisode? e = ToEpisode(b);
      if (e == null)
        return;
      log.Episodes.Add(e);
      if (log.Episodes.Count > MaxEpisodes)
        log.Episodes.RemoveRange(0, log.Episodes.Count - MaxEpisodes);
      dirty = true;
    }

    private static ThrottleEpisode? ToEpisode(LimitBinding b) {
      if (b.Seconds < MinimumSeconds)
        return null;
      string? detail = b.Detail;
      if (b.Reason == ThrottleReason.Power && detail == null && b.Pl1Seconds + b.Pl2Seconds >= b.Seconds * 0.5)
        detail = b.Pl2Seconds > b.Pl1Seconds ? "PL2" : "PL1";
      return new ThrottleEpisode {
        StartUtc = b.StartUtc,
        Seconds = b.Seconds,
        Device = b.Device,
        HardwareName = b.HardwareName,
        Reason = b.Reason,
        Detail = detail,
        PeakTemperature = b.PeakTemperature,
        PeakPower = b.PeakPower,
        App = b.App
      };
    }

    private void CloseAll() {
      foreach (LimitBinding b in bindings)
        Close(b);
      hasLast = false;
    }

    // ---- evaluation -------------------------------------------------------------

    /// <summary>Today, the last 7 and 30 days, and the latest episodes. Milliseconds; not for the sensor thread.</summary>
    public ThrottleReport Evaluate() {
      ThrottleLogData copy;
      List<string> watched = new List<string>();
      DateTime now;
      lock (sync) {
        now = clock();
        copy = log.Copy();
        // Episodes in progress count as they stand.
        foreach (LimitBinding b in bindings) {
          if (b.Active) {
            ThrottleEpisode? e = ToEpisode(b);
            if (e != null)
              copy.Episodes.Add(e);
          }
          // "CPU: heat, power limit, PROCHOT": one entry per device.
          string device = b.Device == ThrottleDevice.Cpu ? "CPU" : "GPU";
          string what = ThrottleText.Noun(b.Reason) +
            (b.Detail != null && b.Reason != ThrottleReason.Other ? " (" + b.Detail + ")" : "") +
            (b.Threshold > 1 ? " " + Tr("(from its temperature limit)") : "");
          int at = watched.FindIndex(w => w.StartsWith(device + ": ", StringComparison.Ordinal));
          if (at < 0)
            watched.Add(device + ": " + what);
          else if (!(", " + watched[at].Substring(device.Length + 2) + ",").Contains(", " + what + ",", StringComparison.Ordinal))
            watched[at] += ", " + what;
        }
      }
      ThrottleReport report = ThrottleEvaluator.Build(copy, watched, HealthFile.LocalDate(now, zone), now, zone,
        enabled, loadProblem);
      latest = report;
      return report;
    }

    /// <summary>Episodes (stored or in progress) that started between the two moments; for Game lab sessions.</summary>
    public int EpisodesBetween(DateTime startUtc, DateTime endUtc) {
      int count = 0;
      lock (sync) {
        foreach (ThrottleEpisode e in log.Episodes)
          if (e.StartUtc >= startUtc && e.StartUtc <= endUtc)
            count++;
        foreach (LimitBinding b in bindings)
          if (b.Active && b.StartUtc >= startUtc && b.StartUtc <= endUtc && b.Seconds >= MinimumSeconds)
            count++;
      }
      return count;
    }

    /// <summary>The periodic job: prunes, evaluates, saves when due, raises <see cref="Changed"/>.</summary>
    public ThrottleReport Maintain() {
      DateTime now = clock();
      lock (sync) {
        DateTime cutoff = now.AddDays(-RetentionDays);
        if (log.Episodes.RemoveAll(e => e.StartUtc < cutoff) > 0)
          dirty = true;
      }
      ThrottleReport report = Evaluate();
      if (dirty && now - lastSaveUtc >= SaveInterval)
        Save();
      RaiseChanged();
      return report;
    }

    // ---- persistence ------------------------------------------------------------

    /// <summary>Writes the log atomically. Episodes in progress are written as they stand.</summary>
    public bool Save() {
      if (loading)
        return false;
      ThrottleLogData copy;
      DateTime now;
      lock (sync) {
        now = clock();
        copy = log.Copy();
        foreach (LimitBinding b in bindings)
          if (b.Active) {
            ThrottleEpisode? e = ToEpisode(b);
            if (e != null)
              copy.Episodes.Add(e);
          }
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

    /// <summary>Ends the episodes in progress and saves; at exit, after the sensor thread stopped.</summary>
    public bool Close() {
      lock (sync)
        CloseAll();
      return Save();
    }

    public void Load() {
      loading = true;
      try {
        ThrottleLogData? loaded;
        string? problem;
        lock (fileSync)
          loaded = HealthFile.Read(FilePath, "throttling log", ThrottleLogData.Deserialize, out problem);
        lock (sync) {
          log = loaded ?? new ThrottleLogData { CreatedUtc = clock() };
          loadProblem = problem;
          dirty = problem != null;
        }
      } finally {
        loading = false;
      }
      RaiseChanged();
    }

    /// <summary>Deletes every recorded episode.</summary>
    public void ResetData() {
      lock (sync) {
        log = new ThrottleLogData { CreatedUtc = clock() };
        foreach (LimitBinding b in bindings)
          b.Active = false;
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
