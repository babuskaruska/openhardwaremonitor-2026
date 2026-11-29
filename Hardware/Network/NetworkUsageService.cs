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
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.Network {

  /// <summary>Raised when the billing cycle passes 80 % or 100 % of the data cap.</summary>
  public sealed class DataCapNotification : EventArgs {

    internal DataCapNotification(int percent, NetworkUsageReport report) {
      Percent = percent;
      Report = report;
    }

    /// <summary>80 or 100.</summary>
    public int Percent { get; }

    public NetworkUsageReport Report { get; }
  }

  /// <summary>
  /// Network data usage: adds up what each adapter downloads and uploads per
  /// local day, from the interface counters the network sensors already
  /// read, and keeps it across restarts and reboots. Reports today, the
  /// billing cycle and the last 30 days, and tells when a monthly data cap
  /// is nearly or fully used.
  ///
  /// <para>The counters run from zero at every boot (and when an adapter is
  /// reset). The last counter and the boot time are saved with the days, so
  /// after a restart of the application within the same boot the traffic in
  /// between is counted, and after a reboot the traffic since the boot is.</para>
  ///
  /// <para>Threading: <see cref="Sample()"/> runs on the sensor thread, does
  /// its work every five seconds, takes a private lock for microseconds and
  /// allocates nothing in steady state. Everything else may run anywhere.</para>
  /// </summary>
  public sealed class NetworkUsageService {

    public const string FileName = "network-usage.json";

    public const string EnabledSetting = "networkUsage.enabled";
    /// <summary>The monthly cap in decimal GB; 0 or missing for none.</summary>
    public const string CapSetting = "networkUsage.capGB";
    /// <summary>The day of the month the billing cycle starts, 1 to 28.</summary>
    public const string CycleDaySetting = "networkUsage.cycleDay";
    /// <summary>Whether uploads count against the cap ("true" by default; most providers count both).</summary>
    public const string CountUploadSetting = "networkUsage.capCountsUpload";

    /// <summary>The share of the cap that earns the first notification.</summary>
    public const double NearCap = 0.8;

    internal static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan SaveInterval = TimeSpan.FromMinutes(10);
    internal const int RetentionDays = 400;

    private const double BytesPerCounterUnit = 1024.0 * 1024 * 1024;   // the sensors report GB of 2^30 bytes
    private const double MaxPlausibleStep = 1e13;   // 10 TB in one step is a counter glitch

    /// <summary>Two boot times this close are the same boot (the tick count drifts against the clock).</summary>
    private static readonly TimeSpan SameBoot = TimeSpan.FromMinutes(5);

    private readonly object sync = new object();
    private readonly object fileSync = new object();
    private readonly IComputer computer;
    private readonly ISettings settings;
    private readonly Func<DateTime> clock;
    private readonly Func<DateTime> bootClock;
    private readonly TimeZoneInfo zone;
    private readonly SensorIndex index;
    private readonly List<AdapterBinding> bindings = new List<AdapterBinding>();
    private NetworkUsageHistory history;
    private int indexVersion = -1;
    private DateTime nextSampleUtc = DateTime.MinValue;
    private volatile bool enabled;
    private volatile bool loading;
    private volatile NetworkUsageReport? latest;
    private volatile string? loadProblem;
    private bool dirty;
    private DateTime lastSaveUtc;

    public NetworkUsageService(IComputer computer, ISettings settings, string dataDirectory)
      : this(computer, settings, dataDirectory, null, null, null) {
      BootId = ReadBootId;
    }

    /// <summary>
    /// Windows' boot counter, which tells a restart of the application from a
    /// reboot without the clock: the wall clock can be stepped within one
    /// boot (time sync, a dual-boot clock in UTC), which moves a boot time
    /// worked out from it. Null when it is unknown; then the boot time is
    /// compared. Simulations leave it null or set their own.
    /// </summary>
    internal Func<long?> BootId { get; set; } = () => null;

    private const string BootIdKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters";

    /// <summary>HKLM\...\PrefetchParameters\BootId (a DWORD readable without administrator rights), or null.</summary>
    internal static long? ReadBootId() {
      if (!System.OperatingSystem.IsWindows())
        return null;
      try {
        using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(BootIdKey);
        object? value = key?.GetValue("BootId");
        return value is int i ? (long)(uint)i : (long?)null;
      } catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException ||
        ex is IOException) {
        return null;
      }
    }

    /// <param name="bootTimeUtc">When the computer started; for simulations.</param>
    internal NetworkUsageService(IComputer computer, ISettings settings, string dataDirectory,
      Func<DateTime>? utcClock, Func<DateTime>? bootTimeUtc, TimeZoneInfo? timeZone) {
      this.computer = computer ?? throw new ArgumentNullException(nameof(computer));
      this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
      if (string.IsNullOrWhiteSpace(dataDirectory))
        throw new ArgumentException("A data folder is required.", nameof(dataDirectory));
      FilePath = Path.Combine(dataDirectory, FileName);
      clock = utcClock ?? (() => DateTime.UtcNow);
      bootClock = bootTimeUtc ?? (() => DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64));
      zone = timeZone ?? TimeZoneInfo.Local;
      index = new SensorIndex(computer);
      history = new NetworkUsageHistory { CreatedUtc = clock() };
      enabled = settings.GetValue(EnabledSetting, "true") != "false";
      lastSaveUtc = clock();
    }

    public string FilePath { get; }

    public bool Enabled {
      get { return enabled; }
      set {
        if (enabled == value)
          return;
        lock (sync) {
          enabled = value;
          // Off and on again: what moved in between is not counted.
          foreach (AdapterBinding b in bindings) {
            b.Primed = false;
            b.SkipFirst = true;
          }
          foreach (AdapterRecord a in history.Adapters) {
            a.CounterDown = double.NaN;
            a.CounterUp = double.NaN;
          }
        }
        settings.SetValue(EnabledSetting, value ? "true" : "false");
        Evaluate();
        RaiseChanged();
      }
    }

    /// <summary>The monthly data cap in decimal GB, 0 for none.</summary>
    public double CapGigabytes {
      get {
        return double.TryParse(settings.GetValue(CapSetting, "0"), NumberStyles.Float, CultureInfo.InvariantCulture,
          out double value) && value > 0 && value < 1e9 ? value : 0;
      }
      set {
        double v = double.IsNaN(value) || value < 0 ? 0 : value;
        settings.SetValue(CapSetting, v.ToString("0.###", CultureInfo.InvariantCulture));
      }
    }

    /// <summary>The day of the month the billing cycle starts, 1 to 28.</summary>
    public int CycleDay {
      get {
        return int.TryParse(settings.GetValue(CycleDaySetting, "1"), NumberStyles.Integer,
          CultureInfo.InvariantCulture, out int day) ? Math.Max(1, Math.Min(28, day)) : 1;
      }
      set { settings.SetValue(CycleDaySetting, Math.Max(1, Math.Min(28, value)).ToString(CultureInfo.InvariantCulture)); }
    }

    public bool CapCountsUpload {
      get { return settings.GetValue(CountUploadSetting, "true") != "false"; }
      set { settings.SetValue(CountUploadSetting, value ? "true" : "false"); }
    }

    public NetworkUsageReport? LatestReport {
      get { return latest; }
    }

    public string? LoadProblem {
      get { return loadProblem; }
    }

    public event EventHandler? Changed;

    /// <summary>Raised by <see cref="Maintain"/> once per billing cycle at 80 % and at 100 % of the cap.</summary>
    public event EventHandler<DataCapNotification>? CapReached;

    // ---- sampling ---------------------------------------------------------------

    private sealed class AdapterBinding {
      public AdapterRecord Record = null!;
      public ISensor Down = null!, Up = null!;
      public bool Primed;
      /// <summary>The next first reading only primes (after switching back on).</summary>
      public bool SkipFirst;
      public double LastDown, LastUp;
    }

    /// <summary>Call on the sensor thread after every update.</summary>
    public void Sample() {
      if (!enabled)
        return;
      Sample(clock());
    }

    internal void Sample(DateTime utc) {
      if (!enabled || loading)
        return;
      if (utc < nextSampleUtc && nextSampleUtc - utc <= SampleInterval)
        return;
      lock (sync) {
        nextSampleUtc = utc + SampleInterval;
        if (index.Refresh() || index.Version != indexVersion)
          Rebuild(utc);
        if (bindings.Count == 0)
          return;
        DateTime today = HealthFile.LocalDate(utc, zone);
        DateTime boot = DateTime.MinValue;
        long? bootId = null;
        foreach (AdapterBinding b in bindings) {
          float? d = b.Down.Value, u = b.Up.Value;
          if (!d.HasValue || !u.HasValue || float.IsNaN(d.Value) || float.IsNaN(u.Value) || d.Value < 0 || u.Value < 0)
            continue;   // removed or disabled: the next reading starts over
          double down = d.Value, up = u.Value;
          AdapterRecord r = b.Record;
          double addDown, addUp;
          if (b.Primed) {
            addDown = down >= b.LastDown ? down - b.LastDown : down;   // a reset counts from zero
            addUp = up >= b.LastUp ? up - b.LastUp : up;
          } else {
            if (boot == DateTime.MinValue) {
              boot = bootClock();
              bootId = BootId();
            }
            (addDown, addUp) = b.SkipFirst ? (0, 0) : FirstReading(r, down, up, boot, bootId, today);
            b.SkipFirst = false;
            r.CounterBootUtc = boot;
            r.CounterBootId = bootId;
            b.Primed = true;
          }
          b.LastDown = down;
          b.LastUp = up;
          r.CounterDown = down;
          r.CounterUp = up;
          r.LastSeenUtc = utc;
          addDown *= BytesPerCounterUnit;
          addUp *= BytesPerCounterUnit;
          if (addDown + addUp <= 0 || addDown > MaxPlausibleStep || addUp > MaxPlausibleStep)
            continue;
          Add(r, today, addDown, addUp);
        }
      }
    }

    /// <summary>What to count at the first reading of a session, in counter units.</summary>
    private (double Down, double Up) FirstReading(AdapterRecord r, double down, double up, DateTime boot,
      long? bootId, DateTime today) {
      bool known = !double.IsNaN(r.CounterDown) && !double.IsNaN(r.CounterUp);
      // Windows' boot counter decides when both readings have it; the boot
      // time worked out from the clock only when one does not.
      bool sameBoot = known && (bootId.HasValue && r.CounterBootId.HasValue
        ? bootId.Value == r.CounterBootId.Value
        : (boot - r.CounterBootUtc).Duration() <= SameBoot);
      if (sameBoot)
        // The application restarted: count what moved while it was closed.
        return (down >= r.CounterDown ? down - r.CounterDown : down, up >= r.CounterUp ? up - r.CounterUp : up);
      // A reboot since the last reading (or the first ever): the counters
      // hold what moved since the boot. Counted for a reboot today, or when
      // this adapter was followed before; skipped for a computer that has
      // run for days before the first start, which would land on today.
      bool bootToday = HealthFile.LocalDate(boot, zone) >= today;
      if (known || bootToday)
        return (down, up);
      return (0, 0);
    }

    private void Add(AdapterRecord r, DateTime today, double down, double up) {
      List<UsageDay> days = r.Days;
      // Rows more than a day ahead come from a clock that was set far
      // forward and corrected: hidden from every report (which stop at
      // today), they would swallow all traffic until that date. Their bytes
      // are folded into today.
      while (days.Count > 0 && days[days.Count - 1].Date > today.AddDays(1)) {
        down += days[days.Count - 1].Down;
        up += days[days.Count - 1].Up;
        days.RemoveAt(days.Count - 1);
        dirty = true;
      }
      int last = days.Count - 1;
      if (last < 0 || days[last].Date < today) {
        days.Add(new UsageDay(today, down, up));
        dirty = true;
        return;
      }
      if (days[last].Date > today) {
        // The clock went back across midnight: add to the newest day.
        UsageDay newest = days[last];
        newest.Down += down;
        newest.Up += up;
        days[last] = newest;
        return;
      }
      UsageDay day = days[last];
      day.Down += down;
      day.Up += up;
      days[last] = day;
      dirty = true;
    }

    private void Rebuild(DateTime utc) {
      indexVersion = index.Version;
      // Keep the live state of adapters still present.
      List<AdapterBinding> old = new List<AdapterBinding>(bindings);
      bindings.Clear();
      DateTime today = HealthFile.LocalDate(utc, zone);
      foreach (IHardware hardware in computer.Hardware) {
        if (hardware.HardwareType != HardwareType.Network)
          continue;
        ISensor? down = null, up = null;
        foreach (ISensor s in hardware.Sensors)
          if (s.SensorType == SensorType.Data) {
            if (s.DefaultName == "Data Downloaded") down = s;
            else if (s.DefaultName == "Data Uploaded") up = s;
          }
        if (down == null || up == null)
          continue;
        string id = hardware.Identifier.ToString();
        AdapterBinding? kept = old.Find(b => b.Record.Id == id);
        AdapterRecord? record = kept?.Record ?? history.Find(id);
        if (record == null) {
          record = new AdapterRecord(id, hardware.Name) { FirstSeen = today, LastSeenUtc = utc };
          history.Adapters.Add(record);
          dirty = true;
        }
        record.Name = hardware.Name;
        AdapterBinding binding = kept ?? new AdapterBinding { Record = record };
        binding.Down = down;
        binding.Up = up;
        bindings.Add(binding);
      }
    }

    // ---- evaluation -------------------------------------------------------------

    public NetworkUsageReport Evaluate() {
      NetworkUsageHistory copy;
      HashSet<string> present = new HashSet<string>();
      DateTime now;
      lock (sync) {
        now = clock();
        copy = history.Copy();
        foreach (AdapterBinding b in bindings)
          present.Add(b.Record.Id);
      }
      NetworkUsageReport report = NetworkUsageFormat.Build(copy, present, HealthFile.LocalDate(now, zone), now,
        enabled, CycleDay, CapGigabytes * 1e9, CapCountsUpload);
      latest = report;
      return report;
    }

    /// <summary>
    /// The periodic job: prunes, evaluates, raises <see cref="CapReached"/>
    /// once per cycle and level, saves when due, raises <see cref="Changed"/>.
    /// </summary>
    public NetworkUsageReport Maintain() {
      DateTime now = clock();
      lock (sync)
        Prune(HealthFile.LocalDate(now, zone));
      NetworkUsageReport report = Evaluate();
      int notify = 0;
      lock (sync) {
        if (report.CapBytes > 0 && enabled) {
          double used = report.CapUsed;
          if (used >= 1 && history.Notified100 != report.CycleStart) {
            history.Notified100 = report.CycleStart;
            history.Notified80 = report.CycleStart;   // one notification when both are crossed at once
            notify = 100;
            dirty = true;
          } else if (used >= NearCap && used < 1 && history.Notified80 != report.CycleStart) {
            history.Notified80 = report.CycleStart;
            notify = 80;
            dirty = true;
          }
        }
      }
      if (dirty && now - lastSaveUtc >= SaveInterval)
        Save();
      if (notify > 0)
        CapReached?.Invoke(this, new DataCapNotification(notify, report));
      RaiseChanged();
      return report;
    }

    private void Prune(DateTime today) {
      DateTime cutoff = today.AddDays(-RetentionDays);
      foreach (AdapterRecord a in history.Adapters)
        if (a.Days.RemoveAll(d => d.Date < cutoff) > 0)
          dirty = true;
      int removed = history.Adapters.RemoveAll(a => a.Days.Count == 0 && a.LastSeenUtc.Date < cutoff &&
        !bindings.Exists(b => b.Record == a));
      if (removed > 0)
        dirty = true;
    }

    // ---- persistence ------------------------------------------------------------

    public bool Save() {
      if (loading)
        return false;
      NetworkUsageHistory copy;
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

    public void Load() {
      loading = true;
      try {
        NetworkUsageHistory? loaded;
        string? problem;
        lock (fileSync)
          loaded = HealthFile.Read(FilePath, "network usage history", NetworkUsageHistory.Deserialize, out problem);
        lock (sync) {
          history = loaded ?? new NetworkUsageHistory { CreatedUtc = clock() };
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

    /// <summary>Deletes every recorded day and starts over from now.</summary>
    public void ResetData() {
      lock (sync) {
        foreach (AdapterRecord a in history.Adapters)
          a.Days.Clear();
        history.Notified80 = null;
        history.Notified100 = null;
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
