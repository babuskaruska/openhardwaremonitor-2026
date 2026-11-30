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
using OpenHardwareMonitor.Hardware.Energy;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Stress;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>A battery's capacity, from its own fuel gauge.</summary>
  public sealed class BatteryFacts {
    public string Name { get; init; } = "";
    public double? DesignedWh { get; init; }
    public double? FullChargeWh { get; init; }
    public double? WearPercent { get; init; }

    /// <summary>Every battery in the sensor tree. Call on the thread that owns it.</summary>
    public static List<BatteryFacts> Read(IComputer computer) {
      List<BatteryFacts> list = new List<BatteryFacts>();
      IHardware[] roots;
      try {
        roots = computer.Hardware ?? Array.Empty<IHardware>();
      } catch (Exception) {
        return list;
      }
      foreach (IHardware h in roots) {
        if (h.HardwareType != HardwareType.Battery)
          continue;
        double? designed = null, full = null, wear = null;
        foreach (ISensor s in InventoryBuilder.Sensors(h)) {
          if (!s.Value.HasValue || !float.IsFinite(s.Value.Value))
            continue;
          if (s.SensorType == SensorType.Energy && s.DefaultName == "Designed Capacity")
            designed = s.Value.Value / 1000.0;
          else if (s.SensorType == SensorType.Energy && s.DefaultName == "Fully-Charged Capacity")
            full = s.Value.Value / 1000.0;
          else if (s.SensorType == SensorType.Level && s.DefaultName == "Wear Level")
            wear = s.Value.Value;
        }
        list.Add(new BatteryFacts { Name = h.Name, DesignedWh = designed, FullChargeWh = full, WearPercent = wear });
      }
      return list;
    }
  }

  /// <summary>Everything a health report is made from. All parts are optional: a missing part is reported as missing.</summary>
  public sealed class HealthReportInput {
    public DateTime NowUtc { get; set; } = DateTime.UtcNow;
    public string AppVersion { get; set; } = "";
    public InventoryReport? Inventory { get; set; }
    public List<CoverageRow>? Coverage { get; set; }
    public CoolingReport? Cooling { get; set; }
    public DriveWearReport? DriveWear { get; set; }
    public ThrottleReport? Throttling { get; set; }
    public EnergyReport? Energy { get; set; }
    public IReadOnlyList<BatteryFacts>? Batteries { get; set; }
    public IReadOnlyList<StressRunRecord>? Runs { get; set; }
    public IReadOnlyList<StressCertificate>? Certificates { get; set; }
    public IReadOnlyList<BenchmarkResult>? Benchmarks { get; set; }
    /// <summary>The System log records of the last <see cref="WindowsErrorDays"/> days; null when not read.</summary>
    public IReadOnlyList<WindowsErrorRecord>? WindowsErrors { get; set; }
    public string? WindowsErrorsProblem { get; set; }
    public int WindowsErrorDays { get; set; } = 30;
    /// <summary>The PC doctor's findings (crashes, power supply, BIOS and driver changes); null when not available.</summary>
    public IReadOnlyList<HealthItem>? DoctorItems { get; set; }
    /// <summary>
    /// More checks, merged one per issue with the rest (see <see cref="CheckSources"/>):
    /// the long history's findings, fan wear. Null leaves them out.
    /// </summary>
    public IReadOnlyList<HealthItem>? ExtraItems { get; set; }
    /// <summary>When the long sensor history starts, for the days the reliability score rests on; null without one.</summary>
    public DateTime? HistorySinceUtc { get; set; }
    /// <summary>Test seam for the report id.</summary>
    internal string? Id { get; set; }
  }

  /// <summary>
  /// Turns what the application has learned into verdicts, following the
  /// roadmap's rule: every conclusion lists its evidence, confidence and
  /// limits, and nothing is called a problem on too little data (a problem
  /// with low confidence is shown as one to keep an eye on).
  /// </summary>
  public static class HealthReportBuilder {

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    /// <summary>The PC is called good overall only with at least this many good checks, and half of all checks.</summary>
    public const int MinimumGoodChecks = 3;

    public static HealthReport Build(HealthReportInput input) {
      DateTime now = new DateTime(input.NowUtc.Ticks - input.NowUtc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
      HealthReport report = new HealthReport {
        Id = input.Id ?? NewId(now),
        CreatedUtc = now,
        AppVersion = input.AppVersion,
        Language = Translations.Current.IsSource ? null : Translations.Current.Id
      };
      AddSystem(report, input.Inventory);
      AddCooling(report, input.Cooling);
      report.CoolingEfficiency = CoolingEfficiencySection.Build(input.Cooling);
      AddDrives(report, input.DriveWear, input.Inventory);
      AddBatteries(report, input.Batteries);
      AddThrottling(report, input.Throttling, now);
      AddStability(report, input.Runs, input.Certificates, now);
      AddWindowsErrors(report, input.WindowsErrors, input.WindowsErrorsProblem, input.WindowsErrorDays);
      AddBenchmarks(report, input.Benchmarks);
      AddEnergy(report, input.Energy);
      if (input.DoctorItems != null)
        report.Items.AddRange(input.DoctorItems);
      CheckSources.Merge(report.Items, input.ExtraItems);
      if (input.Coverage != null)
        report.Coverage = input.Coverage;

      foreach (HealthItem item in report.Items)
        Settle(item);
      Summarize(report);
      report.Reliability = ReliabilityScore.Compute(report.Items, report.CoolingEfficiency, DataDays(input, now));

      report.Limits.Add(Tr("Verdicts compare this PC with its own earlier readings and with the limits of its parts, not with other PCs."));
      report.Limits.Add(Tr("A clean report does not prove a part will not fail; it shows nothing measurable pointed that way."));
      bool unsupported = report.Coverage.Exists(r => r.Unsupported.Count > 0);
      if (unsupported)
        report.Limits.Add(Tr("Some readings are not available on this PC (see Sensor coverage), so problems there cannot be seen."));
      if (report.Coverage.Exists(r => r.EstimatedCount > 0))
        report.Limits.Add(Tr("Estimated readings are worked out from other sensors and are less precise than measured ones."));
      return report;
    }

    /// <summary>The running application's version, as reports and certificates show it.</summary>
    public static string CurrentVersion() => StressService.AppVersion();

    /// <summary>A new id like "HR-2026-ABCD-1234".</summary>
    public static string NewId(DateTime utc) {
      return "HR-" + StressCertificates.NewId(utc).Substring("OHM-".Length);
    }

    /// <summary>A problem resting on little data becomes one to watch; a verdict without data says so.</summary>
    internal static void Settle(HealthItem item) {
      if (item.Verdict == HealthVerdict.Problem && item.Confidence <= HealthConfidence.Low) {
        item.Verdict = HealthVerdict.Watch;
        item.Evidence.Add(Tr("Shown as one to keep an eye on rather than a problem: there is too little data to be sure."));
      }
      if (item.Verdict == HealthVerdict.NotEnoughData)
        item.Confidence = HealthConfidence.None;
    }

    private static void Summarize(HealthReport report) {
      int problems = 0, watch = 0, good = 0;
      foreach (HealthItem item in report.Items) {
        if (item.Verdict == HealthVerdict.Problem) problems++;
        else if (item.Verdict == HealthVerdict.Watch) watch++;
        else if (item.Verdict == HealthVerdict.Good) good++;
      }
      if (problems > 0) {
        report.Overall = HealthVerdict.Problem;
        string found = TrN(problems, "{0} problem found", "{0} problems found");
        report.OverallText = watch > 0
          ? TrF("{0}, and {1} to keep an eye on.", found, TrN(watch, "{0} thing", "{0} things"))
          : TrF("{0}.", found);
      } else if (watch > 0) {
        report.Overall = HealthVerdict.Watch;
        report.OverallText = TrF("No problems found, but {0} to keep an eye on.", TrN(watch, "{0} thing", "{0} things"));
      } else if (good >= MinimumGoodChecks && good * 2 >= report.Items.Count) {
        report.Overall = HealthVerdict.Good;
        int open = report.Items.Count - good;
        string checks = TrN(good, "{0} check", "{0} checks");
        report.OverallText = open > 0
          ? TrF("No problems found in what could be measured: {0} good, {1} without enough data yet.", checks, open.ToString(C))
          : TrF("No problems found in what could be measured: {0} good.", checks);
      } else if (good > 0) {
        // A few good checks are not enough to call the whole PC good.
        report.Overall = HealthVerdict.NotEnoughData;
        report.OverallText = TrF("Too little data yet for an overall verdict: {0} good, {1} without enough data. " +
          "Keep OHM Bench running for a few days, or run a stability test.",
          TrN(good, "{0} check", "{0} checks"), (report.Items.Count - good).ToString(C));
      } else {
        report.Overall = HealthVerdict.NotEnoughData;
        report.OverallText = Tr("Too little data yet for a verdict. Keep OHM Bench running for a few days, or run a stability test.");
      }
    }

    /// <summary>
    /// The days of readings the checks rest on: the longest of cooling
    /// health, the throttling log, drive wear and the long history.
    /// </summary>
    internal static int DataDays(HealthReportInput input, DateTime nowUtc) {
      double days = 0;
      if (input.Cooling != null && input.Cooling.Enabled)
        foreach (ComponentHealth c in input.Cooling.Components)
          days = Math.Max(days, c.DaysRecorded);
      if (input.DriveWear != null)
        foreach (DriveWear d in input.DriveWear.Drives)
          days = Math.Max(days, d.DaysRecorded);
      if (input.Throttling?.FirstDate is DateTime first)
        days = Math.Max(days, (nowUtc.Date - first.Date).TotalDays + 1);
      if (input.HistorySinceUtc is DateTime since)
        days = Math.Max(days, (nowUtc - since).TotalDays);
      return (int)Math.Max(0, Math.Floor(days));
    }
    // ---- system ----------------------------------------------------------------------------

    private static void AddSystem(HealthReport report, InventoryReport? inventory) {
      if (inventory == null)
        return;
      void Fact(string label, string? value) {
        if (!string.IsNullOrWhiteSpace(value))
          report.System.Add(new ReportFact(label, value!));
      }
      InventorySection? sys = inventory.Find("system");
      if (sys != null && sys.Devices.Count > 0) {
        InventoryDevice os = sys.Devices[0];
        string windows = string.Join(" ", new[] { os.Find("Windows"), os.Find("Version") }).Trim();
        Fact("Windows", os.Find("Build") is string b ? TrF("{0}, build {1}", windows, b) : windows);
      }
      foreach (InventoryDevice d in inventory.Find("cpu")?.Devices ?? new List<InventoryDevice>()) {
        Fact(Tr("Processor"), d.Name);
        report.Hardware.Add(new HardwarePart("CPU", d.Name));
      }
      foreach (InventoryDevice d in inventory.Find("board")?.Devices ?? new List<InventoryDevice>()) {
        Fact(Tr("Motherboard"), d.Name);
        report.Hardware.Add(new HardwarePart("MB", d.Name));
        string? bios = d.Find("BIOS version");
        if (bios != null) {
          report.Bios = bios + (d.Find("BIOS date") is string date ? " (" + date + ")" : "");
          Fact("BIOS", report.Bios);
        }
      }
      InventorySection? memory = inventory.Find("memory");
      if (memory != null && memory.Devices.Count > 0) {
        InventoryDevice m = memory.Devices[0];
        string summary = string.Join(", ", NotEmpty(m.Find("Installed"), m.Find("Speed")));
        Fact(Tr("Memory"), summary);
        if (summary.Length > 0)
          report.Hardware.Add(new HardwarePart("RAM", summary));
        for (int i = 1; i < memory.Devices.Count; i++)
          report.Hardware.Add(new HardwarePart("RAM", memory.Devices[i].Name));
      }
      foreach (InventoryDevice d in inventory.Find("gpu")?.Devices ?? new List<InventoryDevice>()) {
        Fact(Tr("Graphics"), d.Name + (d.Find("Video memory") is string v ? ", " + v : ""));
        report.Hardware.Add(new HardwarePart("GPU", d.Name));
      }
      foreach (InventoryDevice d in inventory.Find("storage")?.Devices ?? new List<InventoryDevice>()) {
        Fact(Tr("Drive"), d.Name + (d.Find("Capacity") is string cap ? ", " + cap : ""));
        report.Hardware.Add(new HardwarePart("SSD", d.Name));
      }
      foreach (InventoryDevice d in inventory.Find("battery")?.Devices ?? new List<InventoryDevice>())
        report.Hardware.Add(new HardwarePart("BAT", d.Name));
      foreach (InventoryDevice d in inventory.Find("devices")?.Devices ?? new List<InventoryDevice>())
        report.Hardware.Add(new HardwarePart("USB", d.Name));
      InventorySection? access = inventory.Find("access");
      if (access != null && access.Devices.Count > 0)
        Fact(Tr("Sensor access"), access.Devices[0].Find("Access") is string a && a.IndexOf(" (", StringComparison.Ordinal) > 0
          ? a.Substring(0, a.IndexOf(" (", StringComparison.Ordinal)) : access.Devices[0].Find("Access"));
    }

    private static IEnumerable<string> NotEmpty(params string?[] values) {
      foreach (string? v in values)
        if (!string.IsNullOrWhiteSpace(v))
          yield return v!;
    }

    // ---- cooling ---------------------------------------------------------------------------

    private static string BandName(LoadBand band) {
      switch (band) {
        case LoadBand.Idle: return "Idle";
        case LoadBand.Light: return "Light";
        case LoadBand.Medium: return "Medium";
        default: return "Heavy";
      }
    }

    internal static string KindName(CoolingComponentKind kind) {
      switch (kind) {
        case CoolingComponentKind.Cpu: return Tr("Processor cooling");
        case CoolingComponentKind.Gpu: return Tr("Graphics card cooling");
        case CoolingComponentKind.Drive: return Tr("Drive temperature");
        case CoolingComponentKind.Vrm: return Tr("Power stage (VRM) cooling");
        case CoolingComponentKind.Chipset: return Tr("Chipset cooling");
        default: return Tr("Memory temperature");
      }
    }

    private static void AddCooling(HealthReport report, CoolingReport? cooling) {
      if (cooling == null || !cooling.Enabled) {
        report.Items.Add(new HealthItem {
          Area = "Cooling", Verdict = HealthVerdict.NotEnoughData,
          Headline = cooling == null ? Tr("Cooling health was not available for this report.") : Tr("Cooling health is turned off."),
          Limits = Tr("Without it, a slow loss of cooling (dust, dried thermal paste, a weak fan) cannot be seen. " +
            "Turn it on in Settings › Health; it learns this PC's normal temperatures over about two weeks.")
        }.Named(() => Tr("Cooling health")));
        return;
      }
      foreach (ComponentHealth component in cooling.Components) {
        if (!component.IsPresent)
          continue;
        HealthItem item = new HealthItem {
          Area = "Cooling",
          Headline = component.Summary.Length > 0 ? component.Summary : TrF("Cooling of {0}.", component.Name),
          Verdict = component.Verdict switch {
            CoolingVerdict.Good => HealthVerdict.Good,
            CoolingVerdict.Watch => HealthVerdict.Watch,
            CoolingVerdict.Worse => HealthVerdict.Problem,
            _ => HealthVerdict.NotEnoughData
          }
        }.Named(() => component.Kind == CoolingComponentKind.Drive || component.Kind == CoolingComponentKind.Memory
          ? TrF("{0} ({1})", KindName(component.Kind), component.Name) : KindName(component.Kind));
        int readyBands = 0;
        foreach (CoolingBandHealth band in component.Bands) {
          if (band.Recent != null && !double.IsNaN(band.Recent.MeanTemperature) && band.Recent.Hours > 0) {
            report.Temperatures.Add(new LoadTemperature {
              Component = component.Name,
              Band = BandName(band.Band),
              MeanCelsius = Math.Round(band.Recent.MeanTemperature, 1),
              MaxCelsius = Math.Round(double.IsNaN(band.Recent.MaxTemperature) ? band.Recent.MeanTemperature : band.Recent.MaxTemperature, 1),
              Hours = Math.Round(band.Recent.Hours, 1)
            });
          }
          if (band.Verdict == CoolingVerdict.Learning)
            continue;
          readyBands++;
          if (band.Baseline != null && band.Recent != null && !double.IsNaN(band.Baseline.MeanTemperature) &&
            !double.IsNaN(band.Recent.MeanTemperature)) {
            string bandText = HealthReport.BandText(BandName(band.Band));
            string recentMean = band.Recent.MeanTemperature.ToString("0", C), baselineMean = band.Baseline.MeanTemperature.ToString("0", C);
            string recentDays = TrN(band.RecentDays, "{0} days", "{0} days");
            string baselineDays = TrN(band.BaselineDays, "{0} baseline days", "{0} baseline days");
            item.Evidence.Add(!double.IsNaN(band.RiseChange)
              ? TrF("{0} load: {1} °C on average over the last {2}, {3} °C over the {4} ({5} °C above the reference).",
                bandText, recentMean, recentDays, baselineMean, baselineDays, Signed(band.RiseChange))
              : TrF("{0} load: {1} °C on average over the last {2}, {3} °C over the {4}.",
                bandText, recentMean, recentDays, baselineMean, baselineDays));
          }
        }
        foreach (CoolingFinding f in component.Findings)
          if (f.Kind == CoolingFindingKind.Worse || f.Kind == CoolingFindingKind.Watch || f.Kind == CoolingFindingKind.Better)
            item.Evidence.Add(f.Message.Length > 0 ? f.Message : f.Title);
        item.Confidence = item.Verdict == HealthVerdict.NotEnoughData ? HealthConfidence.None
          : component.DaysRecorded >= 30 && readyBands >= 2 ? HealthConfidence.High
          : component.DaysRecorded >= 14 && readyBands >= 1 ? HealthConfidence.Medium
          : HealthConfidence.Low;
        if (item.Verdict == HealthVerdict.NotEnoughData) {
          item.Headline = component.Learning.Text.Length > 0 ? component.Learning.Text
            : TrN(component.DaysRecorded, "Still learning this part's normal temperatures ({0} days so far).",
              "Still learning this part's normal temperatures ({0} days so far).");
        }
        item.Limits = cooling.AmbientKnown
          ? TrF("Compared with this PC's own baseline days, not with other PCs. Room temperature from {0}.", cooling.AmbientSensorName)
          : Tr("Compared with this PC's own baseline days, not with other PCs. " +
            "No room temperature sensor: a warm day is evened out with the other parts' idle temperatures, so small changes are not shown.");
        report.Items.Add(item);
      }
      if (report.Items.FindIndex(i => i.Area == "Cooling") < 0) {
        report.Items.Add(new HealthItem {
          Area = "Cooling", Verdict = HealthVerdict.NotEnoughData,
          Headline = Tr("No part with a temperature sensor has been learned yet."),
          Limits = Tr("Processor temperatures need the PawnIO driver and administrator rights.")
        }.Named(() => Tr("Cooling health")));
      }
    }

    private static string Signed(double value) => (value >= 0 ? "+" : "−") + Math.Abs(value).ToString("0.#", C);

    // ---- drives ----------------------------------------------------------------------------

    private static void AddDrives(HealthReport report, DriveWearReport? wear, InventoryReport? inventory) {
      if (wear == null || !wear.Enabled || wear.Drives.Count == 0) {
        int drives = inventory?.Find("storage")?.Devices.Count ?? 0;
        if (drives > 0)
          report.Items.Add(new HealthItem {
            Area = "Drives", Verdict = HealthVerdict.NotEnoughData,
            Headline = wear == null || !wear.Enabled ? Tr("The drive wear forecast is turned off.") : Tr("No drive reported its health (SMART)."),
            Limits = Tr("Hard disks and some USB drives do not report wear. SATA drives need administrator rights for SMART.")
          }.Named(() => Tr("Drive health")));
        return;
      }
      foreach (DriveWear d in wear.Drives) {
        if (!d.IsPresent)
          continue;
        bool counters = false;
        // What to say first: for a drive that needs attention, why it does.
        // The forecast used to lead, so a drive flagged for media errors read
        // "Learning how much you write" under "keep an eye on it".
        string? reason = null;
        foreach (DriveFindingKind wanted in new[] { DriveFindingKind.Worse, DriveFindingKind.Watch }) {
          foreach (DriveWearFinding f in d.Findings)
            if (f.Kind == wanted) {
              reason = f.Message;
              break;
            }
          if (reason != null)
            break;
        }
        HealthItem item = new HealthItem {
          Area = "Drives",
          Name = d.Name,
          Verdict = d.Verdict switch {
            DriveWearVerdict.Good => HealthVerdict.Good,
            DriveWearVerdict.Watch => HealthVerdict.Watch,
            DriveWearVerdict.Worse => HealthVerdict.Problem,
            _ => HealthVerdict.NotEnoughData
          },
          Headline = reason ?? (d.Forecast.Length > 0 ? d.Forecast : TrF("Health counters of {0}.", d.Name))
        };
        if (reason != null && d.Forecast.Length > 0)
          item.Evidence.Add(d.Forecast);
        if (!double.IsNaN(d.LifeRemaining))
          item.Evidence.Add(TrF("The drive's own wear indicator: {0} % of its rated life left.", d.LifeRemaining.ToString("0", C)));
        if (!double.IsNaN(d.WrittenGigabytes))
          // The drive sensors count in GiB; dividing by 1000 gave 7 % too
          // few TB, and another figure than the forecast above it.
          item.Evidence.Add(TrF("{0} TB written in total.",
            (d.WrittenGigabytes / DriveWearEvaluator.GigabytesPerTerabyte).ToString("0.0", C)));
        if (!double.IsNaN(d.MediaErrors)) {
          counters = true;
          item.Evidence.Add(!double.IsNaN(d.MediaErrorsRecent) && d.MediaErrorsRecent > 0
            ? TrF("{0} media errors, {1} of them recently.", d.MediaErrors.ToString("0", C), d.MediaErrorsRecent.ToString("0", C))
            : TrF("{0} media errors.", d.MediaErrors.ToString("0", C)));
        }
        if (!double.IsNaN(d.Spare) && !double.IsNaN(d.SpareThreshold))
          item.Evidence.Add(TrF("Spare blocks: {0} % (the drive warns below {1} %).", d.Spare.ToString("0", C), d.SpareThreshold.ToString("0", C)));
        foreach (DriveWearFinding f in d.Findings)
          if ((f.Kind == DriveFindingKind.Watch || f.Kind == DriveFindingKind.Worse) && f.Message != reason)
            item.Evidence.Add(f.Message);
        // Errors and spare blocks are the drive's own counters; the life forecast needs days of writing pace.
        bool worseFromCounters = item.Verdict == HealthVerdict.Problem && counters && d.MediaErrors > 0;
        item.Confidence = item.Verdict == HealthVerdict.NotEnoughData ? HealthConfidence.None
          : worseFromCounters ? HealthConfidence.High
          : d.HasPace && !d.PaceIsEarly ? HealthConfidence.High
          : d.HasPace ? HealthConfidence.Medium
          : !double.IsNaN(d.LifeRemaining) ? HealthConfidence.Medium : HealthConfidence.Low;
        item.Limits = (d.Basis.Length > 0 ? d.Basis + " " : "") +
          Tr("SMART shows wear and logged errors; a drive can still fail suddenly without warning.");
        report.Items.Add(item);
        report.Drives.Add(new DriveHealthFacts {
          Name = d.Name,
          Verdict = item.Verdict,
          LifeRemainingPercent = double.IsNaN(d.LifeRemaining) ? null : Math.Round(d.LifeRemaining, 1),
          WrittenTerabytes = double.IsNaN(d.WrittenGigabytes) ? null
            : Math.Round(d.WrittenGigabytes / DriveWearEvaluator.GigabytesPerTerabyte, 2),
          PowerOnHours = double.IsNaN(d.PowerOnHours) ? null : Math.Round(d.PowerOnHours),
          MediaErrors = double.IsNaN(d.MediaErrors) ? null : d.MediaErrors
        });
      }
    }

    // ---- batteries -------------------------------------------------------------------------

    private static void AddBatteries(HealthReport report, IReadOnlyList<BatteryFacts>? batteries) {
      if (batteries == null)
        return;
      foreach (BatteryFacts b in batteries) {
        HealthItem item = b.Name.Length > 0 ? new HealthItem { Area = "Battery", Name = b.Name }
          : new HealthItem { Area = "Battery" }.Named(() => Tr("Battery"));
        if (!b.WearPercent.HasValue) {
          item.Verdict = HealthVerdict.NotEnoughData;
          item.Headline = Tr("The battery does not report its designed and full charge capacity.");
        } else {
          double wear = b.WearPercent.Value;
          item.Verdict = wear < 20 ? HealthVerdict.Good : wear < 50 ? HealthVerdict.Watch : HealthVerdict.Problem;
          item.Headline = wear < 20 ? Tr("The battery holds most of its designed charge.")
            : wear < 50 ? Tr("The battery has lost a noticeable part of its capacity; it runs shorter than when new.")
            : Tr("The battery holds less than half of its designed charge.");
          item.Evidence.Add(TrF("Wear: {0} % of the designed capacity lost.", wear.ToString("0", C)));
          if (b.DesignedWh.HasValue && b.FullChargeWh.HasValue)
            item.Evidence.Add(TrF("Full charge {0} Wh of {1} Wh designed.", b.FullChargeWh.Value.ToString("0.#", C), b.DesignedWh.Value.ToString("0.#", C)));
          item.Confidence = HealthConfidence.Medium;
        }
        item.Limits = Tr("From the battery's own fuel gauge, which drifts; a full charge and discharge makes it more accurate.");
        report.Items.Add(item);
      }
    }

    // ---- throttling ------------------------------------------------------------------------

    private static void AddThrottling(HealthReport report, ThrottleReport? throttling, DateTime now) {
      if (throttling == null || !throttling.Enabled) {
        report.Items.Add(new HealthItem {
          Area = "Throttling", Verdict = HealthVerdict.NotEnoughData,
          Headline = throttling == null ? Tr("The throttling log was not available for this report.") : Tr("The throttling log is turned off."),
          Limits = Tr("Turn it on in Settings › Health to see when heat held the processor or graphics card back.")
        }.Named(() => Tr("Throttling")));
        return;
      }
      double days = throttling.FirstDate.HasValue ? Math.Max(0, (now.Date - throttling.FirstDate.Value.Date).TotalDays) + 1 : 0;
      double concern7 = 0, concern30 = 0, all30 = 0;
      foreach (ThrottleDay d in throttling.Daily) {
        double age = (now.Date - d.Date.Date).TotalDays;
        if (age < 0 || age >= 30)
          continue;
        concern30 += d.ConcernSeconds;
        all30 += d.CpuSeconds + d.GpuSeconds;
        if (age < 7)
          concern7 += d.ConcernSeconds;
      }
      HealthItem item = new HealthItem { Area = "Throttling" }.Named(() => Tr("Throttling"));
      if (days < 2) {
        item.Verdict = HealthVerdict.NotEnoughData;
        item.Headline = Tr("The throttling log has watched for less than two days.");
      } else {
        item.Verdict = concern7 >= 3600 ? HealthVerdict.Problem : concern7 >= 300 ? HealthVerdict.Watch : HealthVerdict.Good;
        item.Headline = item.Verdict == HealthVerdict.Good
          ? Tr("Heat did not hold the processor or graphics card back for long.")
          : TrF("Heat held the processor or graphics card back for {0} in the last 7 days.", Minutes(concern7));
        item.Evidence.Add(TrF("Heat and hardware slowdowns: {0} in the last 7 days, {1} in the last 30.", Minutes(concern7), Minutes(concern30)));
        item.Evidence.Add(TrF("All throttling, power limits included: {0} in the last 30 days.", Minutes(all30)));
        foreach (ThrottleSummary s in throttling.TodaySummary)
          if (s.IsConcern && s.Sentence.Length > 0)
            item.Evidence.Add(TrF("Today: {0}.", s.Sentence));
        item.Confidence = days >= 14 ? HealthConfidence.High : days >= 5 ? HealthConfidence.Medium : HealthConfidence.Low;
      }
      item.Limits = TrF("Power-limit throttling is by design (laptops, small cases) and not counted as a problem. " +
        "Watched for {0} days, only while OHM Bench ran.", days.ToString("0", C));
      report.Items.Add(item);
    }

    private static string Minutes(double seconds) {
      if (seconds < 60)
        return seconds.ToString("0", C) + " s";
      if (seconds < 3600)
        return TrF("{0} min", (seconds / 60).ToString("0", C));
      return (seconds / 3600).ToString("0.#", C) + " h";
    }

    // ---- stability -------------------------------------------------------------------------

    private static string Outcome(StressOutcome outcome) {
      switch (outcome) {
        case StressOutcome.Passed: return Tr("Passed");
        case StressOutcome.Failed: return Tr("Errors found");
        case StressOutcome.StoppedForSafety: return Tr("Stopped at a safety limit");
        case StressOutcome.Cancelled: return Tr("Stopped by you");
        case StressOutcome.CouldNotRun: return Tr("Could not run");
        default: return Tr("Running");
      }
    }

    private static void AddStability(HealthReport report, IReadOnlyList<StressRunRecord>? runs,
      IReadOnlyList<StressCertificate>? certificates, DateTime now) {
      if (certificates != null)
        foreach (StressCertificate c in certificates)
          report.Certificates.Add(new CertificateEntry {
            Id = c.Id, IssuedUtc = c.IssuedUtc, Test = StressText.KindName(c.Kind),
            Minutes = Math.Round(c.Duration.TotalMinutes), ChecksumValid = StressCertificates.Verify(c)
          });
      List<StressRunRecord> list = runs == null ? new List<StressRunRecord>() : new List<StressRunRecord>(runs);
      list.Sort((a, b) => b.StartedUtc.CompareTo(a.StartedUtc));
      for (int i = 0; i < list.Count && i < 20; i++) {
        StressRunRecord r = list[i];
        report.Tests.Add(new TestEntry {
          StartedUtc = r.StartedUtc, Test = StressText.KindName(r.Kind), Result = Outcome(r.Outcome),
          Minutes = Math.Round(r.ActualDuration.TotalMinutes, 1), Errors = r.Errors, WheaErrors = r.WheaErrors,
          CertificateId = r.CertificateId
        });
      }

      HealthItem item = new HealthItem { Area = "Stability" }.Named(() => Tr("Stability tests"));
      List<StressRunRecord> recent = list.FindAll(r => (now - r.StartedUtc).TotalDays <= 90 &&
        (r.Outcome == StressOutcome.Passed || r.Outcome == StressOutcome.Failed));
      if (recent.Count == 0) {
        item.Verdict = HealthVerdict.NotEnoughData;
        item.Headline = list.Count == 0 ? Tr("No stability test has been run.") : Tr("No completed stability test in the last 90 days.");
        item.Limits = Tr("Run a test on the Test page: 30 or 60 minutes without errors earns a certificate.");
        report.Items.Add(item);
        return;
      }
      double passedMinutes = 0;
      int failed = 0;
      StressRunRecord? lastFailure = null;
      foreach (StressRunRecord r in recent) {
        if (r.Outcome == StressOutcome.Passed && r.Errors == 0 && r.WheaErrors == 0)
          passedMinutes += r.ActualDuration.TotalMinutes;
        else {
          failed++;
          lastFailure ??= r;
        }
      }
      StressRunRecord latest = recent[0];
      bool latestFailed = latest.Outcome == StressOutcome.Failed || latest.Errors > 0 || latest.WheaErrors > 0;
      if (latestFailed) {
        item.Verdict = HealthVerdict.Problem;
        item.Headline = TrF("The latest {0} test found errors: the PC is not stable under that load.",
          StressText.KindName(latest.Kind).ToLowerInvariant());
        item.Evidence.Add(TrF("{0}: {1} wrong results, {2} Windows hardware errors after {3}.", latest.StartedUtc.ToString("yyyy-MM-dd", C),
          latest.Errors.ToString(C), latest.WheaErrors.ToString(C), Minutes(latest.ActualDuration.TotalSeconds)));
        foreach (string core in latest.FailedCores)
          item.Evidence.Add(TrF("Failed on {0}.", core));
        if (!string.IsNullOrEmpty(latest.FirstMemoryError))
          item.Evidence.Add(TrF("First memory error: {0}", latest.FirstMemoryError));
        // A wrong result is direct evidence, even from one run.
        item.Confidence = HealthConfidence.High;
      } else if (failed > 0) {
        item.Verdict = HealthVerdict.Watch;
        item.Headline = Tr("The latest test passed, but an earlier one in the last 90 days found errors.");
        item.Evidence.Add(TrF("{0} with errors; the last on {1}.", TrN(failed, "{0} run", "{0} runs"),
          lastFailure!.StartedUtc.ToString("yyyy-MM-dd", C)));
        item.Confidence = HealthConfidence.Medium;
      } else {
        item.Verdict = HealthVerdict.Good;
        item.Headline = Tr("Every completed stability test in the last 90 days passed without errors.");
        item.Confidence = passedMinutes >= 30 ? HealthConfidence.High : passedMinutes >= 10 ? HealthConfidence.Medium : HealthConfidence.Low;
      }
      item.Evidence.Add(TrF("{0} of error-free testing in {1}.", Minutes(passedMinutes * 60),
        TrN(recent.Count, "{0} completed run", "{0} completed runs")));
      if (report.Certificates.Count > 0)
        item.Evidence.Add(TrF("{0} for passed 30- or 60-minute runs.", TrN(report.Certificates.Count, "{0} certificate", "{0} certificates")));
      item.Limits = Tr("A test covers the load it ran (processor, memory, graphics card or power) for its length; " +
        "rare errors can need hours to appear. Results are from this PC's settings at the time of each run.");
      report.Items.Add(item);
    }

    // ---- Windows errors --------------------------------------------------------------------

    private static void AddWindowsErrors(HealthReport report, IReadOnlyList<WindowsErrorRecord>? records, string? problem, int days) {
      HealthItem item = new HealthItem { Area = "Windows errors" }.Named(() => Tr("Windows hardware errors"));
      if (records == null) {
        item.Verdict = HealthVerdict.NotEnoughData;
        item.Headline = problem ?? Tr("The Windows System log was not read for this report.");
        report.Items.Add(item);
        return;
      }
      int fatal = 0, corrected = 0, other = 0, restarts = 0, stops = 0;
      foreach (WindowsErrorRecord r in records) {
        switch (r.Kind) {
          case WindowsErrorKind.HardwareError:
            if (r.Level == 1) fatal++;
            else if (r.Level == 3) corrected++;
            else other++;
            break;
          case WindowsErrorKind.UnexpectedRestart: restarts++; break;
          default: stops++; break;
        }
      }
      string span = days.ToString(C);
      item.Evidence.Add(TrF("Hardware error records (WHEA): {0} errors and {1} corrected in the last {2} days.",
        (fatal + other).ToString(C), corrected.ToString(C), span));
      item.Evidence.Add(TrF("Unexpected restarts (Kernel-Power 41): {0}; stop errors (blue screens): {1}.", restarts.ToString(C), stops.ToString(C)));
      foreach (WindowsErrorRecord r in records) {
        if (r.Kind == WindowsErrorKind.StopError && r.Message.Length > 0) {
          item.Evidence.Add(TrF("Latest stop error, {0}: {1}", r.TimeUtc.ToString("yyyy-MM-dd", C), r.Message));
          break;
        }
      }
      if (fatal + other > 0) {
        item.Verdict = HealthVerdict.Problem;
        item.Headline = TrF("Windows logged hardware errors it could not correct in the last {0} days.", span);
        item.Confidence = fatal + other >= 2 ? HealthConfidence.High : HealthConfidence.Medium;
      } else if (corrected >= 3 || stops > 0) {
        item.Verdict = HealthVerdict.Watch;
        item.Headline = stops > 0 ? TrF("Windows stopped with an error in the last {0} days; drivers cause most of these.", span)
          : TrF("The hardware corrected errors itself in the last {0} days; often a sign of an unstable overclock or undervolt.", span);
        item.Confidence = HealthConfidence.Medium;
      } else if (restarts >= 3) {
        item.Verdict = HealthVerdict.Watch;
        item.Headline = TrF("Windows restarted without shutting down {0} times in the last {1} days.", restarts.ToString(C), span);
        item.Confidence = HealthConfidence.Low;
      } else {
        item.Verdict = HealthVerdict.Good;
        item.Headline = corrected > 0
          ? TrF("No hardware errors in the last {0} days beyond {1}.", span, TrN(corrected, "{0} corrected one", "{0} corrected ones"))
          : TrF("No hardware errors in the last {0} days.", span);
        item.Confidence = HealthConfidence.Medium;
      }
      item.Limits = Tr("Only what Windows logged. An unexpected restart can also be a power cut or a held power button; " +
        "most stop errors come from drivers, not hardware.");
      report.Items.Add(item);
    }

    // ---- benchmarks ------------------------------------------------------------------------

    private static void AddBenchmarks(HealthReport report, IReadOnlyList<BenchmarkResult>? benchmarks) {
      if (benchmarks == null || benchmarks.Count == 0) {
        report.Items.Add(new HealthItem {
          Area = "Performance", Verdict = HealthVerdict.NotEnoughData,
          Headline = Tr("No benchmark has been run."),
          Limits = Tr("Quick benchmarks on the Test page take about a minute; with a few runs over time, a loss of performance is noticed.")
        }.Named(() => Tr("Performance")));
        return;
      }
      List<BenchmarkResult> list = new List<BenchmarkResult>(benchmarks);
      list.Sort((a, b) => b.TimeUtc.CompareTo(a.TimeUtc));
      BenchmarkResult latest = list[0];
      List<BenchmarkResult> earlier = list.FindAll(b => b != latest && b.CpuName == latest.CpuName);
      if (earlier.Count > 5)
        earlier.RemoveRange(5, earlier.Count - 5);
      report.BenchmarkUtc = latest.TimeUtc;
      void Figure(string name, string unit, Func<BenchmarkResult, double?> get, bool higherIsBetter = true) {
        double? value = get(latest);
        if (!value.HasValue || value.Value <= 0 || double.IsNaN(value.Value))
          return;
        List<double> previous = new List<double>();
        foreach (BenchmarkResult b in earlier)
          if (get(b) is double v && v > 0 && !double.IsNaN(v))
            previous.Add(v);
        report.Benchmarks.Add(new BenchmarkFigure {
          Name = name, Unit = unit, Latest = Math.Round(value.Value, 1),
          Earlier = previous.Count == 0 ? null : Math.Round(Median(previous), 1), HigherIsBetter = higherIsBetter
        });
      }
      Figure("Processor, one core", Tr("points"), b => b.CpuSingleThreadScore);
      Figure("Processor, all cores", Tr("points"), b => b.CpuMultiThreadScore);
      Figure("Memory read", "GB/s", b => b.MemoryReadGBps);
      Figure("Memory write", "GB/s", b => b.MemoryWriteGBps);
      Figure("Memory copy", "GB/s", b => b.MemoryCopyGBps);
      Figure("Memory latency", "ns", b => b.MemoryLatencyNanoseconds, false);
      Figure("Graphics card", "GFLOPS", b => b.GpuGflops);

      HealthItem item = new HealthItem { Area = "Performance" }.Named(() => Tr("Performance"));
      List<string> slower = new List<string>();
      foreach (BenchmarkFigure f in report.Benchmarks) {
        if (!f.Earlier.HasValue || f.Earlier.Value <= 0)
          continue;
        double change = (f.Latest - f.Earlier.Value) / f.Earlier.Value * 100;
        if (!f.HigherIsBetter)
          change = -change;
        if (change <= -10)
          slower.Add(TrF("{0} {1} % slower", HealthReport.FigureText(f.Name), Math.Abs(change).ToString("0", C)));
      }
      if (earlier.Count == 0) {
        item.Verdict = HealthVerdict.NotEnoughData;
        item.Headline = Tr("One benchmark run so far; a change in performance shows once there are more.");
        item.Evidence.Add(TrF("Latest run {0}.", latest.TimeUtc.ToString("yyyy-MM-dd", C)));
      } else if (slower.Count > 0) {
        item.Verdict = HealthVerdict.Watch;
        item.Headline = Tr("The latest benchmark was slower than earlier runs on this PC.");
        item.Evidence.AddRange(slower);
        item.Confidence = earlier.Count >= 3 ? HealthConfidence.Medium : HealthConfidence.Low;
      } else {
        item.Verdict = HealthVerdict.Good;
        item.Headline = Tr("The latest benchmark is in line with earlier runs on this PC.");
        item.Evidence.Add(TrF("Compared with the median of {0}.", TrN(earlier.Count, "{0} earlier run", "{0} earlier runs")));
        item.Confidence = earlier.Count >= 3 ? HealthConfidence.Medium : HealthConfidence.Low;
      }
      item.Limits = Tr("Programs running in the background, power plans and room temperature change scores by a few per cent. " +
        "A slower result alone is never called a fault.");
      report.Items.Add(item);
    }

    private static double Median(List<double> values) {
      values.Sort();
      int n = values.Count;
      return n % 2 == 1 ? values[n / 2] : (values[n / 2 - 1] + values[n / 2]) / 2;
    }

    // ---- energy ----------------------------------------------------------------------------

    private static void AddEnergy(HealthReport report, EnergyReport? energy) {
      if (energy == null)
        return;
      string source = energy.Now?.Source == PowerSource.MeasuredPsu ? Tr("measured by the power supply")
        : energy.Now?.Source == PowerSource.Calibrated ? Tr("estimated, corrected against a wall meter") : Tr("estimated from the parts' sensors");
      if (energy.TypicalIdleWatts.HasValue)
        report.Energy.Add(new ReportFact(Tr("Typical at idle"), TrF("{0} W ({1})", energy.TypicalIdleWatts.Value.ToString("0", C), source)));
      if (energy.TypicalHeavyWatts.HasValue)
        report.Energy.Add(new ReportFact(Tr("Typical under heavy load"), TrF("{0} W ({1})", energy.TypicalHeavyWatts.Value.ToString("0", C), source)));
      if (energy.CpuPowerEstimated)
        report.Energy.Add(new ReportFact(Tr("Processor power"), Tr("Estimated from load and limits (no power sensor with the current access)")));
      if (energy.TrackingSinceUtc.HasValue)
        report.Energy.Add(new ReportFact(Tr("Tracked since"), energy.TrackingSinceUtc.Value.ToString("yyyy-MM-dd", C)));
    }
  }
}
