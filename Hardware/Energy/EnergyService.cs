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
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.Energy {

  /// <summary>
  /// Power and running cost of the whole PC: what it draws from the wall
  /// now, the energy it used per hour, day and month, and what that cost.
  ///
  /// <para>Usage: create one with the computer, the settings and the data
  /// folder; optionally <see cref="AttachSensors"/> before the computer
  /// opens; call <see cref="Load"/> once (off the UI thread); call
  /// <see cref="Sample"/> on the sensor thread after every update; call
  /// <see cref="RefreshPricesAsync"/> from a timer (every few minutes; it
  /// does nothing unless spot prices are chosen and due); call
  /// <see cref="ReloadSettings"/> after the user changed a setting and
  /// <see cref="Save"/> at exit. The history saves itself every ten minutes
  /// on the thread pool while something changed.</para>
  ///
  /// <para>Threading follows <see cref="CoolingHealthService"/>:
  /// <see cref="Sample"/> takes a private lock for microseconds and
  /// allocates nothing in steady state; everything else may be called from
  /// any thread. <see cref="Changed"/> is raised on the thread that caused
  /// it (the sensor thread for a new hour), never under the lock.</para>
  ///
  /// <para>Costs are recorded at the price of each moment and kept: changing
  /// a price later does not change past costs. Energy recorded without a
  /// price (no price chosen yet, or spot prices not yet known) is priced
  /// when a price becomes available: at the fixed or day/night price of its
  /// hour, or at the exchange price of its hour while that is still in the
  /// local price cache (about two weeks).</para>
  /// </summary>
  public sealed class EnergyService {

    public const string FileName = "energy-history.json";

    /// <summary>The local cache of exchange prices, next to <see cref="FileName"/>.</summary>
    public const string PricesFileName = "energy-prices.json";

    // Settings keys (values are invariant-culture strings).
    public const string EnabledSetting = "energy.enabled";             // "true" (default) / "false"
    public const string PriceModeSetting = "energy.priceMode";         // PriceMode name, default None
    public const string FixedPriceSetting = "energy.price";            // per kWh, e.g. "0.18"
    public const string DayPriceSetting = "energy.dayPrice";
    public const string NightPriceSetting = "energy.nightPrice";
    public const string NightStartSetting = "energy.nightStart";       // hour 0-23, default 22
    public const string NightEndSetting = "energy.nightEnd";           // hour 0-23, default 7
    public const string WeekendNightSetting = "energy.weekendIsNight"; // "true" / "false"
    public const string SpotAreaSetting = "energy.spotArea";           // bidding zone, e.g. "EE"
    public const string SpotExtraSetting = "energy.spotExtra";         // per kWh added to the exchange price (margin, network fee, excise)
    public const string VatSetting = "energy.vatPercent";              // applied to spot price + extra, e.g. "24"
    public const string CurrencySetting = "energy.currency";           // ISO code, default from the region
    public const string PsuEfficiencySetting = "energy.psuEfficiency"; // percent, default 88
    public const string RestWattsSetting = "energy.restWatts";         // "auto" or watts for board, memory, drives, fans
    public const string MonitorWattsSetting = "energy.monitorWatts";   // watts to add for a monitor, default 0
    public const string CalibrationSetting = "energy.calibration";     // factor from a wall meter, default 1
    public const string CalibratedAtSetting = "energy.calibratedAt";   // UTC ticks of the last calibration

    /// <summary>How often the history is saved while something changed.</summary>
    public static readonly TimeSpan SaveInterval = TimeSpan.FromMinutes(10);

    /// <summary>A gap between samples longer than this (sleep, hibernation, a clock change) counts no energy, s.</summary>
    public const double MaxGapSeconds = 15;

    /// <summary>The range <see cref="Calibrate"/> accepts for its factor.</summary>
    public const double MinCalibration = 0.5;
    public const double MaxCalibration = 2.0;

    /// <summary>Exchange prices are kept this long for pricing energy recorded before they arrived.</summary>
    internal static readonly TimeSpan PriceRetention = TimeSpan.FromDays(15);

    private readonly object sync = new object();
    private readonly object fileSync = new object();
    private readonly object reportSync = new object();
    private readonly IComputer computer;
    private readonly ISettings settings;
    private readonly Func<DateTime> clock;
    private readonly TimeZoneInfo zone;
    private readonly TimeZoneInfo exchangeZone;
    private readonly Func<Uri, CancellationToken, Task<string>> fetch;
    private readonly PowerEstimator estimator;
    private readonly PowerState raw = new PowerState();
    private readonly EnergyReportBuilder builder = new EnergyReportBuilder();
    private readonly SemaphoreSlim fetchGate = new SemaphoreSlim(1, 1);
    private readonly WaitCallback saveCallback;

    private volatile EnergySettings config;
    private volatile bool enabled;
    private volatile SpotPriceTable prices = SpotPriceTable.Empty;
    private volatile string? priceProblem;
    private volatile string? loadProblem;
    private volatile bool loading;
    private int saving;

    // Under sync.
    private EnergyHistory history;
    private EnergyBucket? current;
    private DateTime currentEnd;
    private DateTime currentDate;
    private int version;
    private int pricesVersion;
    private int settingsVersion;
    private bool hasLast;
    private DateTime lastUtc;
    private double smoothedWall = double.NaN;
    private double smoothedUncalibrated = double.NaN;
    private double cpuLoad = double.NaN;
    private double gpuLoad = double.NaN;
    private int cpuBand = -1;
    private int gpuBand = -1;
    private double price = double.NaN;
    private DateTime priceFrom;
    private DateTime priceTo;
    private int readingVersion;
    private PowerReading? reading;
    private int readingBuiltVersion = -1;
    private bool dirty;
    private DateTime lastSaveUtc;
    private double closedTotalWh;
    private double closedTodayWh;
    private DateTime lastCompactDate;
    private PcPowerHardware? sensors;

    // Price downloads.
    private DateTime nextAttemptUtc = DateTime.MinValue;
    private int failures;
    private string? fetchedArea;

    /// <param name="dataDirectory">The folder for <see cref="FileName"/>, normally
    /// <see cref="Maintenance.AppDataPaths.Root"/>.</param>
    public EnergyService(IComputer computer, ISettings settings, string dataDirectory)
      : this(computer, settings, dataDirectory, null, null, null) {
    }

    /// <summary>With a clock, a time zone and a downloader for tests.</summary>
    internal EnergyService(IComputer computer, ISettings settings, string dataDirectory,
      Func<DateTime>? utcClock, TimeZoneInfo? timeZone, Func<Uri, CancellationToken, Task<string>>? fetcher) {
      this.computer = computer ?? throw new ArgumentNullException(nameof(computer));
      this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
      if (string.IsNullOrWhiteSpace(dataDirectory))
        throw new ArgumentException("A data folder is required.", nameof(dataDirectory));
      FilePath = Path.Combine(dataDirectory, FileName);
      PricesFilePath = Path.Combine(dataDirectory, PricesFileName);
      clock = utcClock ?? (() => DateTime.UtcNow);
      zone = timeZone ?? TimeZoneInfo.Local;
      exchangeZone = FindExchangeZone();
      fetch = fetcher ?? SpotPriceClient.GetStringAsync;
      estimator = new PowerEstimator(computer);
      config = EnergySettings.Read(settings);
      enabled = config.Enabled;
      history = new EnergyHistory { CreatedUtc = clock() };
      lastSaveUtc = clock();
      saveCallback = delegate {
        try {
          Save();
        } catch (Exception) {
          // Saving is retried at the next interval and at exit.
        } finally {
          Interlocked.Exchange(ref saving, 0);
        }
      };
    }

    public string FilePath { get; }

    /// <summary>The exchange price cache.</summary>
    public string PricesFilePath { get; }

    /// <summary>
    /// Whether power is sampled and energy recorded. Off keeps what was
    /// recorded. Stored in the settings under <see cref="EnabledSetting"/>.
    /// </summary>
    public bool Enabled {
      get { return enabled; }
      set {
        if (enabled == value)
          return;
        lock (sync) {
          enabled = value;
          hasLast = false;
          readingVersion++;
          sensors?.Clear();
        }
        settings.SetValue(EnabledSetting, value ? "true" : "false");
        config = EnergySettings.Read(settings);
        RaiseChanged();
      }
    }

    /// <summary>Why the history file could not be read at the last <see cref="Load"/>, or null.</summary>
    public string? LoadProblem {
      get { return loadProblem; }
    }

    /// <summary>Energy recorded since tracking began (or the last <see cref="ResetData"/>), kWh. Only grows otherwise.</summary>
    public double TotalKWh {
      get {
        lock (sync)
          return (closedTotalWh + (current?.Wh ?? 0)) / 1000;
      }
    }

    /// <summary>Energy recorded since local midnight, kWh.</summary>
    public double TodayKWh {
      get {
        lock (sync) {
          bool today = current != null && currentDate == EnergyTime.LocalDate(clock(), zone);
          return (closedTodayWh + (today ? current!.Wh : 0)) / 1000;
        }
      }
    }

    /// <summary>Whether the newest reading comes from a power supply that measures its input.</summary>
    public bool HasPowerSupplyTelemetry {
      get {
        lock (sync)
          return raw.Valid && raw.Source == PowerSource.MeasuredPsu;
      }
    }

    /// <summary>The latest reading; null before the first sample, while disabled, or with no power data at all.</summary>
    public PowerReading? Current {
      get {
        lock (sync) {
          if (!enabled || !hasLast || !raw.Valid)
            return null;
          if (readingBuiltVersion != readingVersion) {
            reading = BuildReading();
            readingBuiltVersion = readingVersion;
          }
          return reading;
        }
      }
    }

    /// <summary>Raised (on the thread that caused it) when the report changed in a way worth a repaint: a new hour, new prices, changed settings.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// The bidding zones <see cref="PriceMode.Spot"/> supports, code and
    /// name. EE, LV, LT and FI come from Elering (with Energy-Charts as a
    /// fallback); the others from Energy-Charts.
    /// </summary>
    public static (string Code, string Name)[] SpotAreas {
      get {
        SpotArea[] all = Energy.SpotAreas.All;
        (string, string)[] list = new (string, string)[all.Length];
        for (int i = 0; i < all.Length; i++)
          list[i] = (all[i].Code, all[i].Name);
        return list;
      }
    }

    /// <summary>The usual VAT on household electricity in a zone, percent, or null when not known; used when <see cref="VatSetting"/> is empty.</summary>
    public static double? DefaultVatPercent(string area) {
      return Energy.SpotAreas.DefaultVatPercent(area);
    }

    /// <summary>The zone used when <see cref="SpotAreaSetting"/> is empty: the one of the Windows region, else EE.</summary>
    public static string DefaultSpotArea {
      get {
        try {
          return Energy.SpotAreas.DefaultArea(RegionInfo.CurrentRegion.TwoLetterISORegionName);
        } catch (ArgumentException) {
          return "EE";
        }
      }
    }

    /// <summary>The currency used when <see cref="CurrencySetting"/> is empty, from the Windows region.</summary>
    public static string DefaultCurrency {
      get { return EnergySettings.DefaultCurrency(); }
    }

    // ---- virtual sensors ---------------------------------------------------------

    /// <summary>
    /// Adds "This PC" to the computer: wall power, CPU, GPU, rest and power
    /// supply losses in W, and energy today and in total in mWh, as ordinary
    /// sensors (tray, gadget, logging, overlay, Prometheus, MQTT). Call it
    /// before the computer opens, or under the hardware lock after. Its
    /// values are written by <see cref="Sample"/>.
    /// </summary>
    public void AttachSensors(Computer computer) {
      if (computer == null)
        throw new ArgumentNullException(nameof(computer));
      computer.AddDerivedGroup(CreateSensorGroup);
    }

    internal IGroup CreateSensorGroup(ISettings sensorSettings) {
      PcPowerHardware hardware = new PcPowerHardware(sensorSettings);
      hardware.Closing += delegate {
        lock (sync) {
          if (ReferenceEquals(sensors, hardware)) {
            sensors = null;
            estimator.Ignore = null;
            estimator.Invalidate();
          }
        }
      };
      lock (sync) {
        sensors = hardware;
        estimator.Ignore = hardware;
        estimator.Invalidate();
      }
      return new PcPowerGroup(hardware);
    }

    // ---- sampling ----------------------------------------------------------------

    /// <summary>Called on the sensor thread after every sensor update. Allocation-free in steady state.</summary>
    public void Sample() {
      if (!enabled)
        return;
      Sample(clock());
    }

    internal void Sample(DateTime utc) {
      if (!enabled)
        return;
      utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
      bool newHour = false;
      bool saveDue = false;
      lock (sync) {
        EnergySettings cfg = config;
        estimator.Update(utc, cfg, raw);
        if (!raw.Valid) {
          hasLast = false;
          readingVersion++;
          sensors?.Clear();
          return;
        }

        double dt = hasLast ? (utc - lastUtc).TotalSeconds : 0;
        if (hasLast && dt <= 0 && dt > -1)
          return;   // the same moment again
        bool integrate = hasLast && dt > 0 && dt <= MaxGapSeconds;
        DateTime previousUtc = lastUtc;
        hasLast = true;
        lastUtc = utc;

        double remaining = integrate ? dt : 0;
        if (current == null || utc >= currentEnd || utc < current.StartUtc) {
          // An interval across the end of the hour is split between the two.
          if (integrate && current != null && utc >= currentEnd && previousUtc < currentEnd &&
            previousUtc >= current.StartUtc) {
            double before = (currentEnd - previousUtc).TotalSeconds;
            Accumulate(current, before, previousUtc, cfg);
            remaining -= before;
          }
          newHour = Roll(utc);
        }

        // The shown power follows quickly but not jumpily; energy uses the raw figure.
        if (!integrate || double.IsNaN(smoothedWall)) {
          smoothedWall = raw.Wall;
          smoothedUncalibrated = raw.Uncalibrated;
        } else {
          double tau = Math.Abs(raw.Wall - smoothedWall) > 0.3 * Math.Max(20, smoothedWall) ? 0.7 : 2.5;
          double k = dt / (tau + dt);
          smoothedWall += (raw.Wall - smoothedWall) * k;
          smoothedUncalibrated += (raw.Uncalibrated - smoothedUncalibrated) * dt / (5 + dt);
        }

        UpdateBands(integrate ? dt : 0);

        if (remaining > 0)
          Accumulate(current!, remaining, utc, cfg);

        readingVersion++;
        WriteSensors();
        if (dirty && AutoSave && utc - lastSaveUtc >= SaveInterval && !loading &&
          Interlocked.CompareExchange(ref saving, 1, 0) == 0)
          saveDue = true;
      }
      if (saveDue)
        ThreadPool.UnsafeQueueUserWorkItem(saveCallback, null);
      if (newHour)
        RaiseChanged();
    }

    /// <summary>Adds <paramref name="seconds"/> at the current raw power to a bucket. Under the lock.</summary>
    private void Accumulate(EnergyBucket b, double seconds, DateTime priceUtc, EnergySettings cfg) {
      double h = seconds / 3600;
      double wh = raw.Wall * h;
      b.Seconds += seconds;
      b.Wh += wh;
      b.CpuWh += raw.Cpu * h;
      b.GpuWh += raw.GpuTotal * h;
      b.RestWh += raw.Rest * h;
      b.LossWh += raw.Loss * h;
      b.MonitorWh += raw.Monitor * h;
      double peak = double.IsNaN(smoothedWall) ? raw.Wall : smoothedWall;
      if (peak > b.PeakW)
        b.PeakW = peak;
      double p = PriceAt(priceUtc, cfg);
      if (!double.IsNaN(p)) {
        b.Cost += wh * p / 1000;
        b.PricedWh += wh;
      }
      if (cpuBand == 0 && gpuBand <= 0) {
        b.IdleSeconds += seconds;
        b.IdleWh += wh;
      } else if (cpuBand == 3 || gpuBand == 3) {
        b.HeavySeconds += seconds;
        b.HeavyWh += wh;
      }
      dirty = true;
    }

    /// <summary>False in tests: no background saving.</summary>
    internal bool AutoSave { get; set; } = true;

    /// <summary>Load bands like cooling health's: idle below 5 %, heavy from 70 %, with hysteresis.</summary>
    private void UpdateBands(double dt) {
      Step(raw.CpuLoad, ref cpuLoad, ref cpuBand, dt);
      Step(raw.GpuLoad, ref gpuLoad, ref gpuBand, dt);
    }

    private static void Step(double load, ref double smoothed, ref int band, double dt) {
      if (double.IsNaN(load)) {
        smoothed = double.NaN;
        band = -1;
        return;
      }
      if (double.IsNaN(smoothed) || dt <= 0)
        smoothed = double.IsNaN(smoothed) ? load : smoothed;
      else
        smoothed += (load - smoothed) * (dt / (CoolingThresholds.LoadSmoothingSeconds + dt));
      band = band < 0 ? ComponentRuntime.RawBand(smoothed) : ComponentRuntime.Hysteresis(band, smoothed);
    }

    /// <summary>Starts filling the bucket of the local hour containing the moment. Under the lock.</summary>
    private bool Roll(DateTime utc) {
      DateTime start = EnergyTime.HourStartUtc(utc, zone);
      int i = history.FindHour(start);
      EnergyBucket bucket;
      if (i >= 0) {
        // Continue an hour that was saved (a restart within the hour): replace
        // the stored row with a copy, since stored rows are never changed.
        bucket = history.Hours[i].Clone();
        history.Hours[i] = bucket;
      } else {
        bucket = new EnergyBucket { StartUtc = start };
        history.Hours.Insert(~i, bucket);
      }
      current = bucket;
      currentEnd = EnergyTime.NextHourStartUtc(start, zone);
      DateTime date = EnergyTime.LocalDate(start, zone);
      bool newDay = date != currentDate;
      currentDate = date;
      if (newDay && date != lastCompactDate) {
        lastCompactDate = date;
        history.Compact(EnergyTime.DayStartUtc(date.AddDays(-EnergyHistory.HourRetentionDays), zone), zone,
          current);
      }
      version++;
      RecomputeTotals();
      return true;
    }

    /// <summary>Sums of every bucket but the current one, for the energy sensors. Under the lock.</summary>
    private void RecomputeTotals() {
      double total = 0;
      foreach (EnergyBucket b in history.Days)
        total += b.Wh;
      foreach (EnergyBucket b in history.Hours)
        if (!ReferenceEquals(b, current))
          total += b.Wh;
      closedTotalWh = total;
      DateTime date = current != null ? currentDate : EnergyTime.LocalDate(clock(), zone);
      DateTime start = EnergyTime.DayStartUtc(date, zone);
      DateTime end = EnergyTime.DayStartUtc(date.AddDays(1), zone);
      double today = 0;
      for (int i = history.Hours.Count - 1; i >= 0; i--) {
        EnergyBucket b = history.Hours[i];
        if (b.StartUtc < start)
          break;
        if (b.StartUtc < end && !ReferenceEquals(b, current))
          today += b.Wh;
      }
      closedTodayWh = today;
    }

    private void WriteSensors() {
      PcPowerHardware? s = sensors;
      if (s == null)
        return;
      double scale = raw.Wall > 0 ? smoothedWall / raw.Wall : 1;
      MarkSources(s);
      s.Wall.Value = (float)smoothedWall;
      s.Cpu.Value = (float)(raw.Cpu * scale);
      s.Gpu.Value = raw.Gpu.Length > 0 ? (float)(raw.GpuTotal * scale) : (float?)null;
      s.Rest.Value = (float)(raw.Rest * scale);
      s.Loss.Value = (float)(raw.Loss * scale);
      double currentWh = current?.Wh ?? 0;
      s.Today.Value = (float)((closedTodayWh + currentWh) * 1000);
      s.Total.Value = (float)((closedTotalWh + currentWh) * 1000);
    }

    // Constant strings, so marking the sources on every sample allocates nothing.
    internal const string WallEstimated = "Estimated: the sum of the processor's and graphics card's power, a model of the rest of the PC and the power supply's losses.";
    internal const string WallCalibrated = "Estimated, then scaled to match the wall meter reading you entered.";
    internal const string WallMeasured = "Measured by the power supply at its input.";
    internal const string PartEstimated = "Estimated from the load and the part's power limits: no power sensor is readable at this access level.";
    internal const string PartMeasured = "From the part's own power sensor, smoothed like the whole-PC figure.";
    internal const string RestEstimated = "Estimated: typical figures for the board, memory, drives and fans, or the figure you set.";
    internal const string LossEstimated = "Estimated from the power supply efficiency in the settings.";
    internal const string LossMeasured = "Measured: the power supply's input minus its output.";
    internal const string EnergyEstimated = "Computed by adding up the whole-PC power over time, so it is as accurate as that estimate.";
    internal const string EnergyMeasured = "Computed by adding up the power supply's measured input over time.";

    private void MarkSources(PcPowerHardware s) {
      bool psu = raw.Source == PowerSource.MeasuredPsu;
      if (psu)
        s.Wall.SetSource(SensorSource.Measured, WallMeasured);
      else if (raw.Source == PowerSource.Calibrated)
        s.Wall.SetSource(SensorSource.Calibrated, WallCalibrated);
      else
        s.Wall.SetSource(SensorSource.Estimated, WallEstimated);
      if (raw.CpuEstimated)
        s.Cpu.SetSource(SensorSource.Estimated, PartEstimated);
      else
        s.Cpu.SetSource(SensorSource.Measured, PartMeasured);
      bool gpuEstimated = false;
      for (int i = 0; i < raw.GpuEstimated.Length; i++)
        gpuEstimated |= raw.GpuEstimated[i];
      if (gpuEstimated)
        s.Gpu.SetSource(SensorSource.Estimated, PartEstimated);
      else
        s.Gpu.SetSource(SensorSource.Measured, PartMeasured);
      s.Rest.SetSource(SensorSource.Estimated, RestEstimated);
      if (psu)
        s.Loss.SetSource(SensorSource.Measured, LossMeasured);
      else
        s.Loss.SetSource(SensorSource.Estimated, LossEstimated);
      SensorSource energy = psu ? SensorSource.Computed : SensorSource.Estimated;
      string energyDetail = psu ? EnergyMeasured : EnergyEstimated;
      s.Today.SetSource(energy, energyDetail);
      s.Total.SetSource(energy, energyDetail);
    }

    /// <summary>The final price per kWh at a moment, or NaN. Cached per period. Under the lock.</summary>
    private double PriceAt(DateTime utc, EnergySettings cfg) {
      if (utc >= priceFrom && utc < priceTo)
        return price;
      long quarter = TimeSpan.TicksPerMinute * 15;
      DateTime from = new DateTime(utc.Ticks - utc.Ticks % quarter, DateTimeKind.Utc);
      DateTime to = from.AddTicks(quarter);
      double p = double.NaN;
      switch (cfg.Mode) {
        case PriceMode.Fixed:
          p = cfg.FixedPrice;
          break;
        case PriceMode.DayNight:
          p = cfg.IsNight(EnergyTime.ToLocal(utc, zone)) ? cfg.NightPrice : cfg.DayPrice;
          break;
        case PriceMode.Spot: {
          SpotPriceTable table = prices;
          int i = table.Area == cfg.SpotArea ? table.IndexOf(utc) : -1;
          if (i >= 0) {
            p = cfg.SpotFinal(table.Price(i));
            from = table.StartUtc(i);
            to = from.AddSeconds(table.LengthSeconds(i));
          } else {
            to = utc.AddSeconds(60);
          }
          break;
        }
      }
      price = p;
      priceFrom = from;
      priceTo = to;
      return p;
    }

    private void InvalidatePrice() {
      priceFrom = DateTime.MaxValue;
      priceTo = DateTime.MinValue;
    }

    /// <summary>The reading now, smoothed, with its parts. Under the lock.</summary>
    private PowerReading BuildReading() {
      double scale = raw.Wall > 0 ? smoothedWall / raw.Wall : 1;
      List<PowerPart> parts = new List<PowerPart>(8);
      void Add(string id, string label, double watts, bool estimated) {
        if (watts > 0.05)
          parts.Add(new PowerPart(id, label, watts * scale, estimated));
      }
      Add("cpu", "Processor", raw.Cpu, raw.CpuEstimated);
      for (int i = 0; i < raw.Gpu.Length; i++)
        Add(raw.GpuIds[i], raw.GpuLabels[i], raw.Gpu[i], raw.GpuEstimated[i]);
      Add("board", "Motherboard and chipset", raw.Board, true);
      Add("memory", "Memory", raw.Memory, true);
      Add("drives", "Drives", raw.Drives, true);
      Add("fans", "Fans", raw.Fans, true);
      Add("other", raw.OtherLabel, raw.Other, raw.OtherEstimated);
      Add("psu-loss", "Power supply losses", raw.Loss, true);
      Add("monitor", "Monitor", raw.Monitor, false);
      parts.Sort((a, b) => b.Watts.CompareTo(a.Watts));
      double p = PriceAt(lastUtc, config);
      double? perKWh = double.IsNaN(p) ? (double?)null : p;
      return new PowerReading(lastUtc, smoothedWall, raw.Source, parts.ToArray(), perKWh,
        perKWh.HasValue ? smoothedWall / 1000 * perKWh.Value : (double?)null);
    }

    // ---- the report --------------------------------------------------------------

    /// <summary>A fresh snapshot; cheap enough to call once a second.</summary>
    public EnergyReport Report() {
      ReportInput input = new ReportInput();
      PowerReading? now = Current;
      bool cpuEstimated;
      lock (sync) {
        DateTime utc = clock();
        input.NowUtc = utc;
        input.Zone = zone;
        input.Settings = config;
        input.Prices = prices;
        input.PricesVersion = pricesVersion;
        input.SettingsVersion = settingsVersion;
        input.CreatedUtc = history.CreatedUtc;
        input.Days = history.Days.ToArray();
        bool live = current != null && utc < currentEnd && utc >= current.StartUtc;
        if (cachedClosedVersion != version || cachedClosedLive != live || cachedClosed == null) {
          List<EnergyBucket> closed = new List<EnergyBucket>(history.Hours.Count);
          foreach (EnergyBucket b in history.Hours)
            if (!(live && ReferenceEquals(b, current)))
              closed.Add(ReferenceEquals(b, current) ? b.Clone() : b);
          cachedClosed = closed.ToArray();
          cachedClosedVersion = version;
          cachedClosedLive = live;
        }
        input.ClosedHours = cachedClosed;
        // A stale current hour (no sample since it ended) is in the closed list.
        input.Version = live ? version * 2 : version * 2 + 1;
        input.Current = live ? current!.Clone() : null;
        cpuEstimated = raw.Valid && raw.CpuEstimated;
      }
      lock (reportSync)
        return builder.Build(input, now, cpuEstimated, priceProblem, null);
    }

    private EnergyBucket[]? cachedClosed;
    private int cachedClosedVersion = -1;
    private bool cachedClosedLive;

    // ---- settings ----------------------------------------------------------------

    /// <summary>Re-reads the settings keys above after the user changed them.</summary>
    public void ReloadSettings() {
      EnergySettings cfg = EnergySettings.Read(settings);
      lock (sync) {
        if (cfg.Mode != PriceMode.Spot || cfg.SpotArea != fetchedArea)
          nextAttemptUtc = DateTime.MinValue;
        config = cfg;
        if (enabled != cfg.Enabled) {
          enabled = cfg.Enabled;
          hasLast = false;
          if (!enabled)
            sensors?.Clear();
        }
        settingsVersion++;
        readingVersion++;
        InvalidatePrice();
        PriceUnpriced(cfg);
      }
      RaiseChanged();
    }

    /// <summary>
    /// Scales the estimate so that the current reading equals what a wall
    /// meter shows. Without effect while a power supply measures its own
    /// input. A monitor added in the settings is not scaled: include it
    /// there when the meter also powers the monitor.
    /// </summary>
    public void Calibrate(double wallMeterWatts) {
      if (!double.IsFinite(wallMeterWatts) || wallMeterWatts <= 0)
        throw new ArgumentOutOfRangeException(nameof(wallMeterWatts));
      double factor;
      lock (sync) {
        if (!raw.Valid || raw.Source == PowerSource.MeasuredPsu || double.IsNaN(smoothedUncalibrated) ||
          smoothedUncalibrated <= 1)
          return;
        factor = (wallMeterWatts - config.MonitorWatts) / smoothedUncalibrated;
      }
      SetCalibrationFactor(factor);
    }

    /// <summary>
    /// The estimate now, before the calibration factor and without the
    /// monitor, W; NaN when there is none or a power supply measures its
    /// input. The calibration wizard keeps it with each wall meter reading.
    /// </summary>
    public double UncalibratedWatts {
      get {
        lock (sync) {
          if (!raw.Valid || raw.Source == PowerSource.MeasuredPsu || smoothedUncalibrated <= 1)
            return double.NaN;
          return smoothedUncalibrated;
        }
      }
    }

    /// <summary>The monitor's fixed watts from the settings, which a calibration leaves unscaled.</summary>
    public double MonitorWatts {
      get { return config.MonitorWatts; }
    }

    /// <summary>
    /// Stores a calibration factor found from one or more wall meter points
    /// (see <see cref="CalibrationMath.EnergyFactor"/>), limited to
    /// <see cref="MinCalibration"/> .. <see cref="MaxCalibration"/>, and the
    /// date. Returns the factor stored.
    /// </summary>
    public double SetCalibrationFactor(double factor) {
      if (!double.IsFinite(factor) || factor <= 0)
        throw new ArgumentOutOfRangeException(nameof(factor));
      factor = Math.Min(MaxCalibration, Math.Max(MinCalibration, factor));
      settings.SetValue(CalibrationSetting, factor.ToString("R", CultureInfo.InvariantCulture));
      settings.SetValue(CalibratedAtSetting, clock().Ticks.ToString(CultureInfo.InvariantCulture));
      ApplyCalibrationChange();
      return factor;
    }

    /// <summary>When the estimate was last calibrated, or null.</summary>
    public DateTime? CalibratedAtUtc {
      get {
        string? text = settings.GetValue(CalibratedAtSetting, null);
        return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks) &&
          ticks > 0 && ticks <= DateTime.MaxValue.Ticks ? new DateTime(ticks, DateTimeKind.Utc) : (DateTime?)null;
      }
    }

    /// <summary>Forgets the calibration.</summary>
    public void ClearCalibration() {
      settings.SetValue(CalibrationSetting, "1");
      settings.Remove(CalibratedAtSetting);
      ApplyCalibrationChange();
    }

    private void ApplyCalibrationChange() {
      EnergySettings cfg = EnergySettings.Read(settings);
      lock (sync) {
        config = cfg;
        settingsVersion++;
        // The next sample shows the new figure at once instead of easing towards it.
        smoothedWall = double.NaN;
        readingVersion++;
      }
      RaiseChanged();
    }

    /// <summary>
    /// Prices energy that was recorded without a price, now that one is
    /// known (see the class remarks). Replaces the rows it changes. Under the lock.
    /// </summary>
    private void PriceUnpriced(EnergySettings cfg) {
      if (cfg.Mode == PriceMode.None)
        return;
      bool changed = false;
      SpotPriceTable table = prices;
      for (int i = 0; i < history.Hours.Count; i++) {
        EnergyBucket b = history.Hours[i];
        double unpriced = b.UnpricedWh;
        if (unpriced < 1e-6)
          continue;
        double? p = BucketPrice(b, cfg, table);
        if (!p.HasValue)
          continue;
        EnergyBucket copy = ReferenceEquals(b, current) ? b : b.Clone();
        copy.Cost += unpriced * p.Value / 1000;
        copy.PricedWh = copy.Wh;
        history.Hours[i] = copy;
        if (ReferenceEquals(b, current))
          current = copy;
        changed = true;
      }
      if (cfg.Mode == PriceMode.Fixed)
        for (int i = 0; i < history.Days.Count; i++) {
          EnergyBucket b = history.Days[i];
          double unpriced = b.UnpricedWh;
          if (unpriced < 1e-6)
            continue;
          EnergyBucket copy = b.Clone();
          copy.Cost += unpriced * cfg.FixedPrice / 1000;
          copy.PricedWh = copy.Wh;
          history.Days[i] = copy;
          changed = true;
        }
      if (changed) {
        version++;
        dirty = true;
      }
    }

    private double? BucketPrice(EnergyBucket b, EnergySettings cfg, SpotPriceTable table) {
      switch (cfg.Mode) {
        case PriceMode.Fixed:
          return cfg.FixedPrice;
        case PriceMode.DayNight:
          return cfg.IsNight(EnergyTime.ToLocal(b.StartUtc, zone)) ? cfg.NightPrice : cfg.DayPrice;
        case PriceMode.Spot:
          if (table.Area != cfg.SpotArea)
            return null;
          double? mean = table.Mean(b.StartUtc, b.EndUtc);
          return mean.HasValue ? cfg.SpotFinal(mean.Value) : (double?)null;
        default:
          return null;
      }
    }

    // ---- prices ------------------------------------------------------------------

    /// <summary>
    /// Downloads today's and tomorrow's exchange prices when
    /// <see cref="PriceMode.Spot"/> is chosen and they are missing or stale.
    /// Does nothing otherwise: no network use unless spot prices are chosen.
    /// Safe to call often (every minute); it waits between attempts, longer
    /// after failures, and asks for tomorrow's prices only from 14:00
    /// Central European time, when the exchange has published them.
    /// </summary>
    public async Task RefreshPricesAsync(CancellationToken cancellation) {
      EnergySettings cfg = config;
      if (cfg.Mode != PriceMode.Spot || !enabled)
        return;
      DateTime now = clock();
      SpotPriceTable table = prices;
      DateTime today = EnergyTime.LocalDate(now, zone);
      DateTime todayStart = EnergyTime.DayStartUtc(today, zone);
      DateTime tomorrowStart = EnergyTime.DayStartUtc(today.AddDays(1), zone);
      DateTime dayAfterStart = EnergyTime.DayStartUtc(today.AddDays(2), zone);
      bool sameArea = table.Area == cfg.SpotArea;
      // What the exchange has published: today's prices, and from 14:00
      // Central European time tomorrow's. West of that zone the local
      // tomorrow ends after the exchange day, so only the published part counts.
      DateTime published = PublishedUntil(now);
      bool todayKnown = sameArea && KnownUntil(table, todayStart, tomorrowStart, published);
      bool tomorrowKnown = sameArea && KnownUntil(table, tomorrowStart, dayAfterStart, published);
      if (todayKnown && tomorrowKnown) {
        priceProblem = null;
        return;
      }
      lock (sync) {
        if (now < nextAttemptUtc && cfg.SpotArea == fetchedArea)
          return;
      }
      if (!await fetchGate.WaitAsync(0, cancellation).ConfigureAwait(false))
        return;
      try {
        SpotArea area = Energy.SpotAreas.Find(cfg.SpotArea) ?? Energy.SpotAreas.All[0];
        DateTime from = EnergyTime.DayStartUtc(today.AddDays(-1), zone);
        SpotPriceTable fetched = await FetchAsync(area, from, dayAfterStart, now, cancellation).ConfigureAwait(false);
        SpotPriceTable merged = sameArea ? table.Merge(fetched, now - PriceRetention)
          : fetched.Prune(now - PriceRetention);
        bool gotToday = KnownUntil(merged, todayStart, tomorrowStart, published);
        bool gotTomorrow = KnownUntil(merged, tomorrowStart, dayAfterStart, published);
        lock (sync) {
          prices = merged;
          pricesVersion++;
          readingVersion++;
          fetchedArea = area.Code;
          failures = 0;
          // Not published yet: ask again in a quarter of an hour, not at every call.
          nextAttemptUtc = now + (gotToday && gotTomorrow ? TimeSpan.FromHours(1)
            : TimeSpan.FromMinutes(15));
          InvalidatePrice();
          PriceUnpriced(config);
        }
        priceProblem = gotToday ? null : "The price service has no prices for " + area.Code + " for today yet.";
        SavePriceCache(merged);
      } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
        throw;
      } catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException ||
        ex is FormatException || ex is IOException) {
        lock (sync) {
          failures++;
          fetchedArea = cfg.SpotArea;
          double minutes = Math.Min(60, Math.Pow(2, Math.Min(failures - 1, 6)));
          nextAttemptUtc = now + TimeSpan.FromMinutes(minutes);
        }
        priceProblem = Describe(ex);
      } finally {
        fetchGate.Release();
      }
      RaiseChanged();
    }

    private static bool Covered(SpotPriceTable table, DateTime from, DateTime to) {
      return table.CoveredSeconds(from, to) >= (to - from).TotalSeconds - 1;
    }

    /// <summary>Whether [from, to) has prices as far as the exchange has published them.</summary>
    private static bool KnownUntil(SpotPriceTable table, DateTime from, DateTime to, DateTime published) {
      if (to > published)
        to = published;
      return to <= from || Covered(table, from, to);
    }

    /// <summary>
    /// The end of the last exchange day with published prices: the end of
    /// today (Central European time), or of tomorrow from 14:00, when the
    /// day-ahead auction's results are out (about 13:00) and have reached the services.
    /// </summary>
    internal DateTime PublishedUntil(DateTime utc) {
      DateTime cet = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), exchangeZone);
      DateTime endDate = cet.Date.AddDays(cet.Hour >= 14 ? 2 : 1);
      return EnergyTime.DayStartUtc(endDate, exchangeZone);
    }

    private static TimeZoneInfo FindExchangeZone() {
      foreach (string id in new[] { "Central European Standard Time", "Europe/Berlin" }) {
        try {
          return TimeZoneInfo.FindSystemTimeZoneById(id);
        } catch (Exception ex) when (ex is TimeZoneNotFoundException || ex is InvalidTimeZoneException) {
        }
      }
      return TimeZoneInfo.CreateCustomTimeZone("CET", TimeSpan.FromHours(1), "CET", "CET");
    }

    private async Task<SpotPriceTable> FetchAsync(SpotArea area, DateTime fromUtc, DateTime toUtc, DateTime now,
      CancellationToken cancellation) {
      Exception? first = null;
      if (area.Elering) {
        try {
          string json = await fetch(SpotPriceClient.EleringUri(area.Code, fromUtc, toUtc), cancellation)
            .ConfigureAwait(false);
          SpotPriceTable table = SpotPriceParser.ParseElering(json, area.Code, now);
          if (table.Count > 0)
            return table;
        } catch (Exception ex) when (ex is HttpRequestException || ex is FormatException ||
          (ex is OperationCanceledException && !cancellation.IsCancellationRequested)) {
          first = ex;
        }
      }
      try {
        string json = await fetch(SpotPriceClient.EnergyChartsUri(area.EnergyChartsCode, fromUtc, toUtc), cancellation)
          .ConfigureAwait(false);
        SpotPriceTable table = SpotPriceParser.ParseEnergyCharts(json, area.Code, now);
        return table;
      } catch (Exception ex) when (first != null && (ex is HttpRequestException || ex is FormatException ||
        (ex is OperationCanceledException && !cancellation.IsCancellationRequested))) {
        throw first;
      }
    }

    private static string Describe(Exception ex) {
      if (ex is HttpRequestException http) {
        if (http.StatusCode == HttpStatusCode.TooManyRequests)
          return "The price service is busy; trying again later.";
        if (http.StatusCode.HasValue && http.StatusCode.Value == HttpStatusCode.NotFound)
          return "The price service has no prices for this zone and day.";
        if (http.StatusCode.HasValue)
          return "The price service answered with an error (" + ((int)http.StatusCode.Value)
            .ToString(CultureInfo.InvariantCulture) + ").";
        return "No connection to the price service.";
      }
      if (ex is OperationCanceledException)
        return "The price service did not answer in time.";
      if (ex is FormatException)
        return "The price service sent something unexpected.";
      return "The prices could not be saved: " + ex.Message;
    }

    private void SavePriceCache(SpotPriceTable table) {
      try {
        byte[] data = SpotPriceParser.SerializeCache(table);
        lock (fileSync)
          EnergyStore.WriteFile(PricesFilePath, data);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        // Only a cache: the next start downloads again.
      }
    }

    private void LoadPriceCache() {
      SpotPriceTable? table = null;
      try {
        if (File.Exists(PricesFilePath))
          table = SpotPriceParser.DeserializeCache(File.ReadAllBytes(PricesFilePath));
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
      if (table == null)
        return;
      lock (sync) {
        prices = table.Prune(clock() - PriceRetention);
        pricesVersion++;
        InvalidatePrice();
      }
    }

    // ---- persistence -------------------------------------------------------------

    /// <summary>
    /// Reads the history file and the price cache. A missing file starts
    /// empty. A damaged file is moved aside (energy-history.corrupt-*.json)
    /// and the backup from the previous save is tried; a file from a newer
    /// version is moved aside too, never overwritten. Energy sampled before
    /// loading is kept and merged in. <see cref="LoadProblem"/> says what happened.
    /// </summary>
    public void Load() {
      loading = true;
      try {
        LoadFile();
        LoadPriceCache();
        lock (sync) {
          PriceUnpriced(config);
          version++;
        }
      } finally {
        loading = false;
      }
      RaiseChanged();
    }

    private void LoadFile() {
      EnergyHistory? loaded = null;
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
        if (loaded != null) {
          // Keep what was sampled before loading finished.
          foreach (EnergyBucket b in history.Hours)
            if (b.Seconds > 0 || b.Wh > 0)
              loaded.MergeHour(ReferenceEquals(b, current) ? b.Clone() : b);
          foreach (EnergyBucket b in history.Days)
            loaded.MergeDay(b);
          if (history.CreatedUtc < loaded.CreatedUtc && history.Hours.Count == 0)
            loaded.CreatedUtc = history.CreatedUtc;
          history = loaded;
          current = null;
          currentEnd = DateTime.MinValue;
        }
        DateTime today = EnergyTime.LocalDate(now, zone);
        history.Compact(EnergyTime.DayStartUtc(today.AddDays(-EnergyHistory.HourRetentionDays), zone), zone, current);
        lastCompactDate = today;
        loadProblem = problem;
        dirty = dirty || problem != null;
        version++;
        RecomputeTotals();
      }
    }

    private static EnergyHistory? TryRead(string path, out string? problem) {
      problem = null;
      byte[] data;
      try {
        data = File.ReadAllBytes(path);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        problem = "The energy history could not be read: " + ex.Message;
        return null;
      }
      try {
        return EnergyStore.Deserialize(data);
      } catch (EnergyStore.NewerVersionException ex) {
        problem = ex.Message + " It was kept as " + MoveAside(path, ".v" +
          ex.Version.ToString(CultureInfo.InvariantCulture)) + "; recording starts over.";
      } catch (EnergyStore.CorruptHistoryException ex) {
        problem = ex.Message + " It was kept as " + MoveAside(path, ".corrupt-" +
          DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)) + "; recording starts over.";
      }
      return null;
    }

    private static string MoveAside(string path, string suffix) {
      string directory = Path.GetDirectoryName(path) ?? "";
      string target = Path.Combine(directory, Path.GetFileNameWithoutExtension(FileName) + suffix + ".json");
      try {
        File.Move(path, target, true);
        return Path.GetFileName(target);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return Path.GetFileName(path);
      }
    }

    /// <summary>
    /// Writes the history file atomically (the current hour included).
    /// Returns false when it could not be written; the data stays in memory.
    /// </summary>
    public bool Save() {
      if (loading)
        return false;
      EnergyHistory copy;
      DateTime now;
      lock (sync) {
        now = clock();
        copy = new EnergyHistory { CreatedUtc = history.CreatedUtc, Currency = config.EffectiveCurrencyCode };
        foreach (EnergyBucket b in history.Hours)
          copy.Hours.Add(ReferenceEquals(b, current) ? b.Clone() : b);
        copy.Days.AddRange(history.Days);
        dirty = false;
        lastSaveUtc = now;
      }
      try {
        byte[] data = EnergyStore.Serialize(copy, now);
        lock (fileSync)
          EnergyStore.WriteFile(FilePath, data);
        return true;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        lock (sync)
          dirty = true;
        return false;
      }
    }

    /// <summary>Deletes everything recorded (the file is rewritten). Settings and the price cache stay.</summary>
    public void ResetData() {
      lock (sync) {
        history = new EnergyHistory { CreatedUtc = clock() };
        current = null;
        currentEnd = DateTime.MinValue;
        hasLast = false;
        loadProblem = null;
        version++;
        readingVersion++;
        RecomputeTotals();
        dirty = true;
      }
      Save();
      RaiseChanged();
    }

    private void RaiseChanged() {
      Changed?.Invoke(this, EventArgs.Empty);
    }
  }
}
