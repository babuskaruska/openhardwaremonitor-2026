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
        AppVersion = input.AppVersion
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

      report.Limits.Add("Verdicts compare this PC with its own earlier readings and with the limits of its parts, not with other PCs.");
      report.Limits.Add("A clean report does not prove a part will not fail; it shows nothing measurable pointed that way.");
      bool unsupported = report.Coverage.Exists(r => r.Unsupported.Count > 0);
      if (unsupported)
        report.Limits.Add("Some readings are not available on this PC (see Sensor coverage), so problems there cannot be seen.");
      if (report.Coverage.Exists(r => r.EstimatedCount > 0))
        report.Limits.Add("Estimated readings are worked out from other sensors and are less precise than measured ones.");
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
        item.Evidence.Add("Shown as one to keep an eye on rather than a problem: there is too little data to be sure.");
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
        report.OverallText = Count(problems, "problem", "problems") + " found" +
          (watch > 0 ? ", and " + Count(watch, "thing", "things") + " to keep an eye on." : ".");
      } else if (watch > 0) {
        report.Overall = HealthVerdict.Watch;
        report.OverallText = "No problems found, but " + Count(watch, "thing", "things") + " to keep an eye on.";
      } else if (good >= MinimumGoodChecks && good * 2 >= report.Items.Count) {
        report.Overall = HealthVerdict.Good;
        int open = report.Items.Count - good;
        report.OverallText = "No problems found in what could be measured: " + Count(good, "check", "checks") + " good" +
          (open > 0 ? ", " + open.ToString(C) + " without enough data yet." : ".");
      } else if (good > 0) {
        // A few good checks are not enough to call the whole PC good.
        report.Overall = HealthVerdict.NotEnoughData;
        report.OverallText = "Too little data yet for an overall verdict: " + Count(good, "check", "checks") + " good, " +
          (report.Items.Count - good).ToString(C) + " without enough data. Keep OHM Bench running for a few days, or run a stability test.";
      } else {
        report.Overall = HealthVerdict.NotEnoughData;
        report.OverallText = "Too little data yet for a verdict. Keep OHM Bench running for a few days, or run a stability test.";
      }
    }

    private static string Count(int n, string one, string many) => n.ToString(C) + " " + (n == 1 ? one : many);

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
        Fact("Windows", string.Join(" ", new[] { os.Find("Windows"), os.Find("Version") }).Trim() +
          (os.Find("Build") is string b ? ", build " + b : ""));
      }
      foreach (InventoryDevice d in inventory.Find("cpu")?.Devices ?? new List<InventoryDevice>()) {
        Fact("Processor", d.Name);
        report.Hardware.Add(new HardwarePart("CPU", d.Name));
      }
      foreach (InventoryDevice d in inventory.Find("board")?.Devices ?? new List<InventoryDevice>()) {
        Fact("Motherboard", d.Name);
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
        Fact("Memory", summary);
        if (summary.Length > 0)
          report.Hardware.Add(new HardwarePart("RAM", summary));
        for (int i = 1; i < memory.Devices.Count; i++)
          report.Hardware.Add(new HardwarePart("RAM", memory.Devices[i].Name));
      }
      foreach (InventoryDevice d in inventory.Find("gpu")?.Devices ?? new List<InventoryDevice>()) {
        Fact("Graphics", d.Name + (d.Find("Video memory") is string v ? ", " + v : ""));
        report.Hardware.Add(new HardwarePart("GPU", d.Name));
      }
      foreach (InventoryDevice d in inventory.Find("storage")?.Devices ?? new List<InventoryDevice>()) {
        Fact("Drive", d.Name + (d.Find("Capacity") is string cap ? ", " + cap : ""));
        report.Hardware.Add(new HardwarePart("SSD", d.Name));
      }
      foreach (InventoryDevice d in inventory.Find("battery")?.Devices ?? new List<InventoryDevice>())
        report.Hardware.Add(new HardwarePart("BAT", d.Name));
      foreach (InventoryDevice d in inventory.Find("devices")?.Devices ?? new List<InventoryDevice>())
        report.Hardware.Add(new HardwarePart("USB", d.Name));
      InventorySection? access = inventory.Find("access");
      if (access != null && access.Devices.Count > 0)
        Fact("Sensor access", access.Devices[0].Find("Access") is string a && a.IndexOf(" (", StringComparison.Ordinal) > 0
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
        case CoolingComponentKind.Cpu: return "Processor cooling";
        case CoolingComponentKind.Gpu: return "Graphics card cooling";
        case CoolingComponentKind.Drive: return "Drive temperature";
        case CoolingComponentKind.Vrm: return "Power stage (VRM) cooling";
        case CoolingComponentKind.Chipset: return "Chipset cooling";
        default: return "Memory temperature";
      }
    }

    private static void AddCooling(HealthReport report, CoolingReport? cooling) {
      if (cooling == null || !cooling.Enabled) {
        report.Items.Add(new HealthItem {
          Area = "Cooling", Name = "Cooling health", Verdict = HealthVerdict.NotEnoughData,
          Headline = cooling == null ? "Cooling health was not available for this report." : "Cooling health is turned off.",
          Limits = "Without it, a slow loss of cooling (dust, dried thermal paste, a weak fan) cannot be seen. " +
            "Turn it on in Settings › Health; it learns this PC's normal temperatures over about two weeks."
        });
        return;
      }
      foreach (ComponentHealth component in cooling.Components) {
        if (!component.IsPresent)
          continue;
        HealthItem item = new HealthItem {
          Area = "Cooling",
          Name = KindName(component.Kind) + (component.Kind == CoolingComponentKind.Drive || component.Kind == CoolingComponentKind.Memory
            ? " (" + component.Name + ")" : ""),
          Headline = component.Summary.Length > 0 ? component.Summary : "Cooling of " + component.Name + ".",
          Verdict = component.Verdict switch {
            CoolingVerdict.Good => HealthVerdict.Good,
            CoolingVerdict.Watch => HealthVerdict.Watch,
            CoolingVerdict.Worse => HealthVerdict.Problem,
            _ => HealthVerdict.NotEnoughData
          }
        };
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
            string rise = !double.IsNaN(band.RiseChange)
              ? " (" + Signed(band.RiseChange) + " °C above the reference)" : "";
            item.Evidence.Add(BandName(band.Band) + " load: " + band.Recent.MeanTemperature.ToString("0", C) + " °C on average over the last " +
              band.RecentDays.ToString(C) + " days, " + band.Baseline.MeanTemperature.ToString("0", C) + " °C over the " +
              band.BaselineDays.ToString(C) + " baseline days" + rise + ".");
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
            : "Still learning this part's normal temperatures (" + component.DaysRecorded.ToString(C) + " days so far).";
        }
        item.Limits = "Compared with this PC's own baseline days, not with other PCs. " + (cooling.AmbientKnown
          ? "Room temperature from " + cooling.AmbientSensorName + "."
          : "No room temperature sensor: a warm day is evened out with the other parts' idle temperatures, so small changes are not shown.");
        report.Items.Add(item);
      }
      if (report.Items.FindIndex(i => i.Area == "Cooling") < 0) {
        report.Items.Add(new HealthItem {
          Area = "Cooling", Name = "Cooling health", Verdict = HealthVerdict.NotEnoughData,
          Headline = "No part with a temperature sensor has been learned yet.",
          Limits = "Processor temperatures need the PawnIO driver and administrator rights."
        });
      }
    }

    private static string Signed(double value) => (value >= 0 ? "+" : "−") + Math.Abs(value).ToString("0.#", C);

    // ---- drives ----------------------------------------------------------------------------

    private static void AddDrives(HealthReport report, DriveWearReport? wear, InventoryReport? inventory) {
      if (wear == null || !wear.Enabled || wear.Drives.Count == 0) {
        int drives = inventory?.Find("storage")?.Devices.Count ?? 0;
        if (drives > 0)
          report.Items.Add(new HealthItem {
            Area = "Drives", Name = "Drive health", Verdict = HealthVerdict.NotEnoughData,
            Headline = wear == null || !wear.Enabled ? "The drive wear forecast is turned off." : "No drive reported its health (SMART).",
            Limits = "Hard disks and some USB drives do not report wear. SATA drives need administrator rights for SMART."
          });
        return;
      }
      foreach (DriveWear d in wear.Drives) {
        if (!d.IsPresent)
          continue;
        bool counters = false;
        HealthItem item = new HealthItem {
          Area = "Drives",
          Name = d.Name,
          Verdict = d.Verdict switch {
            DriveWearVerdict.Good => HealthVerdict.Good,
            DriveWearVerdict.Watch => HealthVerdict.Watch,
            DriveWearVerdict.Worse => HealthVerdict.Problem,
            _ => HealthVerdict.NotEnoughData
          },
          Headline = d.Forecast.Length > 0 ? d.Forecast : "Health counters of " + d.Name + "."
        };
        if (!double.IsNaN(d.LifeRemaining))
          item.Evidence.Add("The drive's own wear indicator: " + d.LifeRemaining.ToString("0", C) + " % of its rated life left.");
        if (!double.IsNaN(d.WrittenGigabytes))
          item.Evidence.Add((d.WrittenGigabytes / 1000).ToString("0.0", C) + " TB written in total.");
        if (!double.IsNaN(d.MediaErrors)) {
          counters = true;
          item.Evidence.Add(d.MediaErrors.ToString("0", C) + " media errors" +
            (!double.IsNaN(d.MediaErrorsRecent) && d.MediaErrorsRecent > 0 ? ", " + d.MediaErrorsRecent.ToString("0", C) + " of them recently" : "") + ".");
        }
        if (!double.IsNaN(d.Spare) && !double.IsNaN(d.SpareThreshold))
          item.Evidence.Add("Spare blocks: " + d.Spare.ToString("0", C) + " % (the drive warns below " + d.SpareThreshold.ToString("0", C) + " %).");
        foreach (DriveWearFinding f in d.Findings)
          if (f.Kind == DriveFindingKind.Watch || f.Kind == DriveFindingKind.Worse)
            item.Evidence.Add(f.Message);
        // Errors and spare blocks are the drive's own counters; the life forecast needs days of writing pace.
        bool worseFromCounters = item.Verdict == HealthVerdict.Problem && counters && d.MediaErrors > 0;
        item.Confidence = item.Verdict == HealthVerdict.NotEnoughData ? HealthConfidence.None
          : worseFromCounters ? HealthConfidence.High
          : d.HasPace && !d.PaceIsEarly ? HealthConfidence.High
          : d.HasPace ? HealthConfidence.Medium
          : !double.IsNaN(d.LifeRemaining) ? HealthConfidence.Medium : HealthConfidence.Low;
        item.Limits = (d.Basis.Length > 0 ? d.Basis + " " : "") +
          "SMART shows wear and logged errors; a drive can still fail suddenly without warning.";
        report.Items.Add(item);
        report.Drives.Add(new DriveHealthFacts {
          Name = d.Name,
          Verdict = item.Verdict,
          LifeRemainingPercent = double.IsNaN(d.LifeRemaining) ? null : Math.Round(d.LifeRemaining, 1),
          WrittenTerabytes = double.IsNaN(d.WrittenGigabytes) ? null : Math.Round(d.WrittenGigabytes / 1000, 2),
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
        HealthItem item = new HealthItem { Area = "Battery", Name = b.Name.Length > 0 ? b.Name : "Battery" };
        if (!b.WearPercent.HasValue) {
          item.Verdict = HealthVerdict.NotEnoughData;
          item.Headline = "The battery does not report its designed and full charge capacity.";
        } else {
          double wear = b.WearPercent.Value;
          item.Verdict = wear < 20 ? HealthVerdict.Good : wear < 50 ? HealthVerdict.Watch : HealthVerdict.Problem;
          item.Headline = wear < 20 ? "The battery holds most of its designed charge."
            : wear < 50 ? "The battery has lost a noticeable part of its capacity; it runs shorter than when new."
            : "The battery holds less than half of its designed charge.";
          item.Evidence.Add("Wear: " + wear.ToString("0", C) + " % of the designed capacity lost.");
          if (b.DesignedWh.HasValue && b.FullChargeWh.HasValue)
            item.Evidence.Add("Full charge " + b.FullChargeWh.Value.ToString("0.#", C) + " Wh of " + b.DesignedWh.Value.ToString("0.#", C) + " Wh designed.");
          item.Confidence = HealthConfidence.Medium;
        }
        item.Limits = "From the battery's own fuel gauge, which drifts; a full charge and discharge makes it more accurate.";
        report.Items.Add(item);
      }
    }

    // ---- throttling ------------------------------------------------------------------------

    private static void AddThrottling(HealthReport report, ThrottleReport? throttling, DateTime now) {
      if (throttling == null || !throttling.Enabled) {
        report.Items.Add(new HealthItem {
          Area = "Throttling", Name = "Throttling", Verdict = HealthVerdict.NotEnoughData,
          Headline = throttling == null ? "The throttling log was not available for this report." : "The throttling log is turned off.",
          Limits = "Turn it on in Settings › Health to see when heat held the processor or graphics card back."
        });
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
      HealthItem item = new HealthItem { Area = "Throttling", Name = "Throttling" };
      if (days < 2) {
        item.Verdict = HealthVerdict.NotEnoughData;
        item.Headline = "The throttling log has watched for less than two days.";
      } else {
        item.Verdict = concern7 >= 3600 ? HealthVerdict.Problem : concern7 >= 300 ? HealthVerdict.Watch : HealthVerdict.Good;
        item.Headline = item.Verdict == HealthVerdict.Good
          ? "Heat did not hold the processor or graphics card back for long."
          : "Heat held the processor or graphics card back for " + Minutes(concern7) + " in the last 7 days.";
        item.Evidence.Add("Heat and hardware slowdowns: " + Minutes(concern7) + " in the last 7 days, " + Minutes(concern30) + " in the last 30.");
        item.Evidence.Add("All throttling, power limits included: " + Minutes(all30) + " in the last 30 days.");
        foreach (ThrottleSummary s in throttling.TodaySummary)
          if (s.IsConcern && s.Sentence.Length > 0)
            item.Evidence.Add("Today: " + s.Sentence + ".");
        item.Confidence = days >= 14 ? HealthConfidence.High : days >= 5 ? HealthConfidence.Medium : HealthConfidence.Low;
      }
      item.Limits = "Power-limit throttling is by design (laptops, small cases) and not counted as a problem. Watched for " +
        days.ToString("0", C) + " days, only while OHM Bench ran.";
      report.Items.Add(item);
    }

    private static string Minutes(double seconds) {
      if (seconds < 60)
        return seconds.ToString("0", C) + " s";
      if (seconds < 3600)
        return (seconds / 60).ToString("0", C) + " min";
      return (seconds / 3600).ToString("0.#", C) + " h";
    }

    // ---- stability -------------------------------------------------------------------------

    private static string Outcome(StressOutcome outcome) {
      switch (outcome) {
        case StressOutcome.Passed: return "Passed";
        case StressOutcome.Failed: return "Errors found";
        case StressOutcome.StoppedForSafety: return "Stopped at a safety limit";
        case StressOutcome.Cancelled: return "Stopped by you";
        case StressOutcome.CouldNotRun: return "Could not run";
        default: return "Running";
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

      HealthItem item = new HealthItem { Area = "Stability", Name = "Stability tests" };
      List<StressRunRecord> recent = list.FindAll(r => (now - r.StartedUtc).TotalDays <= 90 &&
        (r.Outcome == StressOutcome.Passed || r.Outcome == StressOutcome.Failed));
      if (recent.Count == 0) {
        item.Verdict = HealthVerdict.NotEnoughData;
        item.Headline = list.Count == 0 ? "No stability test has been run." : "No completed stability test in the last 90 days.";
        item.Limits = "Run a test on the Test page: 30 or 60 minutes without errors earns a certificate.";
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
        item.Headline = "The latest " + StressText.KindName(latest.Kind).ToLowerInvariant() + " test found errors: the PC is not stable under that load.";
        item.Evidence.Add(latest.StartedUtc.ToString("yyyy-MM-dd", C) + ": " + latest.Errors.ToString(C) + " wrong results, " +
          latest.WheaErrors.ToString(C) + " Windows hardware errors after " + Minutes(latest.ActualDuration.TotalSeconds) + ".");
        foreach (string core in latest.FailedCores)
          item.Evidence.Add("Failed on " + core + ".");
        if (!string.IsNullOrEmpty(latest.FirstMemoryError))
          item.Evidence.Add("First memory error: " + latest.FirstMemoryError);
        // A wrong result is direct evidence, even from one run.
        item.Confidence = HealthConfidence.High;
      } else if (failed > 0) {
        item.Verdict = HealthVerdict.Watch;
        item.Headline = "The latest test passed, but an earlier one in the last 90 days found errors.";
        item.Evidence.Add(Count(failed, "run", "runs") + " with errors; the last on " + lastFailure!.StartedUtc.ToString("yyyy-MM-dd", C) + ".");
        item.Confidence = HealthConfidence.Medium;
      } else {
        item.Verdict = HealthVerdict.Good;
        item.Headline = "Every completed stability test in the last 90 days passed without errors.";
        item.Confidence = passedMinutes >= 30 ? HealthConfidence.High : passedMinutes >= 10 ? HealthConfidence.Medium : HealthConfidence.Low;
      }
      item.Evidence.Add(Minutes(passedMinutes * 60) + " of error-free testing in " + Count(recent.Count, "completed run", "completed runs") + ".");
      if (report.Certificates.Count > 0)
        item.Evidence.Add(Count(report.Certificates.Count, "certificate", "certificates") + " for passed 30- or 60-minute runs.");
      item.Limits = "A test covers the load it ran (processor, memory, graphics card or power) for its length; " +
        "rare errors can need hours to appear. Results are from this PC's settings at the time of each run.";
      report.Items.Add(item);
    }

    // ---- Windows errors --------------------------------------------------------------------

    private static void AddWindowsErrors(HealthReport report, IReadOnlyList<WindowsErrorRecord>? records, string? problem, int days) {
      HealthItem item = new HealthItem { Area = "Windows errors", Name = "Windows hardware errors" };
      if (records == null) {
        item.Verdict = HealthVerdict.NotEnoughData;
        item.Headline = problem ?? "The Windows System log was not read for this report.";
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
      string span = "in the last " + days.ToString(C) + " days";
      item.Evidence.Add("Hardware error records (WHEA): " + (fatal + other).ToString(C) + " errors and " + corrected.ToString(C) + " corrected " + span + ".");
      item.Evidence.Add("Unexpected restarts (Kernel-Power 41): " + restarts.ToString(C) + "; stop errors (blue screens): " + stops.ToString(C) + ".");
      foreach (WindowsErrorRecord r in records) {
        if (r.Kind == WindowsErrorKind.StopError && r.Message.Length > 0) {
          item.Evidence.Add("Latest stop error, " + r.TimeUtc.ToString("yyyy-MM-dd", C) + ": " + r.Message);
          break;
        }
      }
      if (fatal + other > 0) {
        item.Verdict = HealthVerdict.Problem;
        item.Headline = "Windows logged hardware errors it could not correct " + span + ".";
        item.Confidence = fatal + other >= 2 ? HealthConfidence.High : HealthConfidence.Medium;
      } else if (corrected >= 3 || stops > 0) {
        item.Verdict = HealthVerdict.Watch;
        item.Headline = stops > 0 ? "Windows stopped with an error " + span + "; drivers cause most of these."
          : "The hardware corrected errors itself " + span + "; often a sign of an unstable overclock or undervolt.";
        item.Confidence = HealthConfidence.Medium;
      } else if (restarts >= 3) {
        item.Verdict = HealthVerdict.Watch;
        item.Headline = "Windows restarted without shutting down " + restarts.ToString(C) + " times " + span + ".";
        item.Confidence = HealthConfidence.Low;
      } else {
        item.Verdict = HealthVerdict.Good;
        item.Headline = "No hardware errors " + span + (corrected > 0 ? " beyond " + Count(corrected, "corrected one", "corrected ones") : "") + ".";
        item.Confidence = HealthConfidence.Medium;
      }
      item.Limits = "Only what Windows logged. An unexpected restart can also be a power cut or a held power button; " +
        "most stop errors come from drivers, not hardware.";
      report.Items.Add(item);
    }

    // ---- benchmarks ------------------------------------------------------------------------

    private static void AddBenchmarks(HealthReport report, IReadOnlyList<BenchmarkResult>? benchmarks) {
      if (benchmarks == null || benchmarks.Count == 0) {
        report.Items.Add(new HealthItem {
          Area = "Performance", Name = "Performance", Verdict = HealthVerdict.NotEnoughData,
          Headline = "No benchmark has been run.",
          Limits = "Quick benchmarks on the Test page take about a minute; with a few runs over time, a loss of performance is noticed."
        });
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
      Figure("Processor, one core", "points", b => b.CpuSingleThreadScore);
      Figure("Processor, all cores", "points", b => b.CpuMultiThreadScore);
      Figure("Memory read", "GB/s", b => b.MemoryReadGBps);
      Figure("Memory write", "GB/s", b => b.MemoryWriteGBps);
      Figure("Memory copy", "GB/s", b => b.MemoryCopyGBps);
      Figure("Memory latency", "ns", b => b.MemoryLatencyNanoseconds, false);
      Figure("Graphics card", "GFLOPS", b => b.GpuGflops);

      HealthItem item = new HealthItem { Area = "Performance", Name = "Performance" };
      List<string> slower = new List<string>();
      foreach (BenchmarkFigure f in report.Benchmarks) {
        if (!f.Earlier.HasValue || f.Earlier.Value <= 0)
          continue;
        double change = (f.Latest - f.Earlier.Value) / f.Earlier.Value * 100;
        if (!f.HigherIsBetter)
          change = -change;
        if (change <= -10)
          slower.Add(f.Name + " " + Math.Abs(change).ToString("0", C) + " % slower");
      }
      if (earlier.Count == 0) {
        item.Verdict = HealthVerdict.NotEnoughData;
        item.Headline = "One benchmark run so far; a change in performance shows once there are more.";
        item.Evidence.Add("Latest run " + latest.TimeUtc.ToString("yyyy-MM-dd", C) + ".");
      } else if (slower.Count > 0) {
        item.Verdict = HealthVerdict.Watch;
        item.Headline = "The latest benchmark was slower than earlier runs on this PC.";
        item.Evidence.AddRange(slower);
        item.Confidence = earlier.Count >= 3 ? HealthConfidence.Medium : HealthConfidence.Low;
      } else {
        item.Verdict = HealthVerdict.Good;
        item.Headline = "The latest benchmark is in line with earlier runs on this PC.";
        item.Evidence.Add("Compared with the median of " + Count(earlier.Count, "earlier run", "earlier runs") + ".");
        item.Confidence = earlier.Count >= 3 ? HealthConfidence.Medium : HealthConfidence.Low;
      }
      item.Limits = "Programs running in the background, power plans and room temperature change scores by a few per cent. " +
        "A slower result alone is never called a fault.";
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
      string source = energy.Now?.Source == PowerSource.MeasuredPsu ? "measured by the power supply"
        : energy.Now?.Source == PowerSource.Calibrated ? "estimated, corrected against a wall meter" : "estimated from the parts' sensors";
      if (energy.TypicalIdleWatts.HasValue)
        report.Energy.Add(new ReportFact("Typical at idle", energy.TypicalIdleWatts.Value.ToString("0", C) + " W (" + source + ")"));
      if (energy.TypicalHeavyWatts.HasValue)
        report.Energy.Add(new ReportFact("Typical under heavy load", energy.TypicalHeavyWatts.Value.ToString("0", C) + " W (" + source + ")"));
      if (energy.CpuPowerEstimated)
        report.Energy.Add(new ReportFact("Processor power", "Estimated from load and limits (no power sensor with the current access)"));
      if (energy.TrackingSinceUtc.HasValue)
        report.Energy.Add(new ReportFact("Tracked since", energy.TrackingSinceUtc.Value.ToString("yyyy-MM-dd", C)));
    }
  }
}
