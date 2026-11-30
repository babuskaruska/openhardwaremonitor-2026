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
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>Where a Check my PC item sits on the result sheet.</summary>
  public enum PcCheckGroup {
    Fine,
    NeedsAttention,
    NotMeasured
  }

  /// <summary>The page with the details behind an item.</summary>
  public enum PcCheckLink {
    None,
    Health,
    HealthDrives,
    Test,
    Energy,
    Access
  }

  /// <summary>One line of the result: a plain sentence, how sure it is, what it rests on and where the details are.</summary>
  public sealed class PcCheckItem {
    public PcCheckGroup Group { get; init; }
    /// <summary>Processor cooling, Samsung SSD 990 PRO, Hardware errors since start-up…</summary>
    public string Title { get; init; } = "";
    /// <summary>One plain sentence.</summary>
    public string Text { get; init; } = "";
    public HealthConfidence Confidence { get; init; }
    /// <summary>"Based on 14 days of readings."</summary>
    public string Evidence { get; init; } = "";
    /// <summary>What the item cannot tell, or empty.</summary>
    public string Limits { get; init; } = "";
    /// <summary>A clear problem, backed by enough data (drawn hot); otherwise attention items are drawn warm.</summary>
    public bool Serious { get; init; }
    /// <summary>An early sign on little data: worth a look, never a verdict.</summary>
    public bool Tentative { get; init; }
    public PcCheckLink Link { get; init; }
    /// <summary>A component id or similar for the link (the Health page opens on it), or null.</summary>
    public string? LinkTarget { get; init; }

    public static string ConfidenceWord(HealthConfidence confidence) {
      switch (confidence) {
        case HealthConfidence.High: return "High confidence";
        case HealthConfidence.Medium: return "Medium confidence";
        case HealthConfidence.Low: return "Low confidence";
        default: return "No verdict";
      }
    }

    public static string LinkText(PcCheckLink link) {
      switch (link) {
        case PcCheckLink.Health:
        case PcCheckLink.HealthDrives: return "Health page";
        case PcCheckLink.Test: return "Test page";
        case PcCheckLink.Energy: return "Energy page";
        case PcCheckLink.Access: return "Hardware access";
        default: return "";
      }
    }
  }

  /// <summary>A temperature right now with the limit it is judged against.</summary>
  public sealed class LiveTemperature {
    /// <summary>CPU, GPU, SSD.</summary>
    public string Kind { get; init; } = "";
    public string Part { get; init; } = "";
    public string Sensor { get; init; } = "";
    public double Celsius { get; init; }
    public double Limit { get; init; }
    /// <summary>True when the limit comes from the part itself (TjMax), false for a typical value.</summary>
    public bool LimitFromPart { get; init; }
    /// <summary>The part's load now in %, or NaN.</summary>
    public double Load { get; init; } = double.NaN;
  }

  /// <summary>A throttle flag that is set right now.</summary>
  public sealed class LiveLimit {
    public string Part { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Heat or a hardware slowdown, not a power limit (which is by design).</summary>
    public bool IsConcern { get; init; }
  }

  /// <summary>The quick live readings of Check my PC. <see cref="Capture"/> on the thread that owns the sensor tree.</summary>
  public sealed class PcLiveSnapshot {

    public const double DefaultCpuLimit = 100;
    public const double DefaultGpuLimit = 90;
    public const double DefaultGpuHotSpotLimit = 105;
    public const double DefaultDriveLimit = 70;

    public List<LiveTemperature> Temperatures { get; } = new List<LiveTemperature>();
    public List<LiveLimit> ActiveLimits { get; } = new List<LiveLimit>();
    /// <summary>Whether any part reports throttle flags at all.</summary>
    public bool HasLimitSensors { get; set; }
    public bool HasCpu { get; set; }
    public bool HasCpuTemperature { get; set; }

    public static PcLiveSnapshot Capture(IComputer computer) {
      PcLiveSnapshot snap = new PcLiveSnapshot();
      IHardware[] roots;
      try {
        roots = computer.Hardware ?? Array.Empty<IHardware>();
      } catch (Exception) {
        return snap;
      }
      foreach (IHardware h in roots) {
        List<ISensor> all = new List<ISensor>();
        Collect(h, all);
        foreach (ISensor s in all)
          if (s.SensorType == SensorType.Limit) {
            snap.HasLimitSensors = true;
            if (s.Value.HasValue && s.Value.Value >= 0.5f) {
              string name = Name(s);
              snap.ActiveLimits.Add(new LiveLimit {
                Part = h.Name, Name = name,
                IsConcern = name.IndexOf("Thermal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                  name.IndexOf("PROCHOT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                  name.IndexOf("Hardware Slowdown", StringComparison.OrdinalIgnoreCase) >= 0
              });
            }
          }
        switch (h.HardwareType) {
          case HardwareType.CPU: {
            snap.HasCpu = true;
            ISensor? t = Hottest(all, "CPU Package", "Core Max", "Core (Tctl/Tdie)", "CPU Cores", "Core (Tctl)", "Core (Tdie)");
            if (t == null)
              break;
            snap.HasCpuTemperature = true;
            double? tj = TjMax(h);
            snap.Temperatures.Add(new LiveTemperature {
              Kind = "CPU", Part = h.Name, Sensor = Name(t), Celsius = t.Value!.Value,
              Limit = tj ?? DefaultCpuLimit, LimitFromPart = tj.HasValue, Load = Load(all, "CPU Total")
            });
            break;
          }
          case HardwareType.GpuNvidia:
          case HardwareType.GpuAti:
          case HardwareType.GpuIntel: {
            double load = Load(all, "GPU Core");
            ISensor? core = Hottest(all, "GPU Core");
            if (core != null)
              snap.Temperatures.Add(new LiveTemperature {
                Kind = "GPU", Part = h.Name, Sensor = Name(core), Celsius = core.Value!.Value, Limit = DefaultGpuLimit, Load = load
              });
            ISensor? spot = Hottest(all, "GPU Hot Spot", "GPU Hotspot");
            if (spot != null)
              snap.Temperatures.Add(new LiveTemperature {
                Kind = "GPU", Part = h.Name, Sensor = Name(spot), Celsius = spot.Value!.Value, Limit = DefaultGpuHotSpotLimit, Load = load
              });
            break;
          }
          case HardwareType.HDD: {
            ISensor? t = null;
            foreach (ISensor s in all)
              if (s.SensorType == SensorType.Temperature && Valid(s) && (t == null || s.Value!.Value > t.Value!.Value))
                t = s;
            if (t != null)
              snap.Temperatures.Add(new LiveTemperature {
                Kind = "SSD", Part = h.Name, Sensor = Name(t), Celsius = t.Value!.Value, Limit = DefaultDriveLimit
              });
            break;
          }
        }
      }
      return snap;
    }

    private static void Collect(IHardware h, List<ISensor> list) {
      list.AddRange(InventoryBuilder.Sensors(h));
      IHardware[] subs;
      try {
        subs = h.SubHardware ?? Array.Empty<IHardware>();
      } catch (Exception) {
        return;
      }
      foreach (IHardware sub in subs)
        Collect(sub, list);
    }

    private static string Name(ISensor s) {
      string name = s.DefaultName;
      return string.IsNullOrEmpty(name) ? s.Name : name;
    }

    private static bool Valid(ISensor s) {
      return s.Value.HasValue && float.IsFinite(s.Value.Value) && s.Value.Value > 0 && s.Value.Value < 150;
    }

    private static ISensor? Hottest(List<ISensor> sensors, params string[] names) {
      ISensor? best = null;
      foreach (string n in names)
        foreach (ISensor s in sensors)
          if (s.SensorType == SensorType.Temperature && Name(s) == n && Valid(s) && (best == null || s.Value!.Value > best.Value!.Value))
            best = s;
      return best;
    }

    private static double Load(List<ISensor> sensors, string name) {
      foreach (ISensor s in sensors)
        if (s.SensorType == SensorType.Load && Name(s) == name && s.Value.HasValue && float.IsFinite(s.Value.Value))
          return s.Value.Value;
      return double.NaN;
    }

    private static double? TjMax(IHardware h) {
      if (!(h is IHardwareSpecs specs))
        return null;
      try {
        foreach (HardwareSpec spec in specs.GetSpecs()) {
          if (spec.Label.IndexOf("TjMax", StringComparison.OrdinalIgnoreCase) < 0 &&
            spec.Label.IndexOf("Temperature limit", StringComparison.OrdinalIgnoreCase) < 0)
            continue;
          string digits = "";
          foreach (char c in spec.Value) {
            if (char.IsDigit(c) || (c == '.' && digits.Length > 0))
              digits += c;
            else if (digits.Length > 0)
              break;
          }
          if (double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v >= 60 && v <= 125)
            return v;
        }
      } catch (Exception) {
      }
      return null;
    }
  }

  /// <summary>Everything Check my PC looks at. The live part is optional, as is each report.</summary>
  public sealed class PcCheckInput {
    public DateTime NowUtc { get; init; } = DateTime.UtcNow;
    public HealthReport? Report { get; init; }
    public CoolingReport? Cooling { get; init; }
    public ThrottleReport? Throttling { get; init; }
    public DriveWearReport? DriveWear { get; init; }
    public PcLiveSnapshot? Live { get; init; }
    /// <summary>The Windows records of the last 30 days (null when the log could not be read).</summary>
    public IReadOnlyList<WindowsErrorRecord>? WindowsErrors { get; init; }
    public string? WindowsErrorsProblem { get; init; }
    public DateTime? BootUtc { get; init; }
    public AccessTier Tier { get; init; }
    public bool PawnIoInstalled { get; init; }
    public string? PawnIoVersion { get; init; }
    public bool Elevated { get; init; }
  }

  /// <summary>The result sheet: three groups and one headline.</summary>
  public sealed class PcCheckResult {
    public DateTime CreatedUtc { get; init; }
    public List<PcCheckItem> Items { get; } = new List<PcCheckItem>();
    public string Headline { get; internal set; } = "";
    public string Subline { get; internal set; } = "";
    /// <summary>The long-term reliability score from the health report, or null without one.</summary>
    public ReliabilitySection? Reliability { get; internal set; }
    /// <summary>How long the check took, for the log and the sheet's footer.</summary>
    public double Milliseconds { get; set; }

    public List<PcCheckItem> Group(PcCheckGroup group) => Items.FindAll(i => i.Group == group);
    public int Count(PcCheckGroup group) => Items.FindAll(i => i.Group == group).Count;
    public bool AnySerious => Items.Exists(i => i.Group == PcCheckGroup.NeedsAttention && i.Serious);
  }

  /// <summary>
  /// Check my PC: the PC health report's verdicts plus a few live checks
  /// (temperatures against their limits, throttling now, hardware errors
  /// since start-up, sensor access), sorted into Fine, Needs attention and
  /// Not measured. No new rules about the parts' health: the verdicts are
  /// the health report's; this decides where each goes and words it.
  ///
  /// <para>Rules: a verdict without enough data is "Not measured", never
  /// "Fine"; a problem on little data is an early sign worth a look
  /// (<see cref="PcCheckItem.Tentative"/>), never a fault; a single live
  /// reading is at most medium confidence; every item says what it rests
  /// on.</para>
  /// </summary>
  public static class PcCheck {

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    /// <summary>Within this many °C of its limit, a part is at its limit.</summary>
    public const double AtLimitMargin = 3;
    /// <summary>This close to its limit at a light load (below <see cref="LightLoad"/> %) is unusually warm.</summary>
    public const double WarmMargin = 15;
    public const double LightLoad = 25;

    public static PcCheckResult Run(PcCheckInput input) {
      if (input == null)
        throw new ArgumentNullException(nameof(input));
      PcCheckResult result = new PcCheckResult { CreatedUtc = input.NowUtc };
      if (input.Report != null)
        foreach (HealthItem item in input.Report.Items)
          result.Items.Add(FromHealth(item, input));
      else
        result.Items.Add(new PcCheckItem {
          Group = PcCheckGroup.NotMeasured, Title = "PC health report",
          Text = "The health report could not be made, so the parts' history was not checked.",
          Confidence = HealthConfidence.None, Evidence = "Only the live checks below."
        });
      AddEfficiency(result, input);
      result.Reliability = input.Report?.Reliability;
      AddTemperatures(result, input);
      AddThrottlingNow(result, input);
      AddErrorsSinceBoot(result, input);
      AddAccess(result, input);
      Order(result);
      Summarize(result);
      return result;
    }

    // ---- the health report's verdicts ------------------------------------------------

    private static PcCheckItem FromHealth(HealthItem item, PcCheckInput input) {
      (string basis, PcCheckLink link, string? target) = Basis(item, input);
      string evidence = basis;
      if (item.Evidence.Count > 0)
        evidence = (basis.Length > 0 ? basis + " " : "") + item.Evidence[0];
      switch (item.Verdict) {
        case HealthVerdict.NotEnoughData:
          return new PcCheckItem {
            Group = PcCheckGroup.NotMeasured, Title = item.Name, Text = item.Headline, Confidence = HealthConfidence.None,
            Evidence = basis.Length > 0 ? basis : "Not enough data yet.", Limits = item.Limits, Link = link, LinkTarget = target
          };
        case HealthVerdict.Good:
          return new PcCheckItem {
            Group = PcCheckGroup.Fine, Title = item.Name, Text = item.Headline, Confidence = item.Confidence,
            Evidence = evidence, Limits = item.Limits, Link = link, LinkTarget = target
          };
        default:
          // The builder already turns a problem on little data into "watch";
          // here little data also never reads as a fault.
          bool tentative = item.Confidence <= HealthConfidence.Low;
          bool serious = item.Verdict == HealthVerdict.Problem && item.Confidence >= HealthConfidence.Medium;
          string text = item.Headline;
          if (tentative)
            text = "An early sign, on little data: " + LowerFirst(text) + " Worth a look, not a fault.";
          return new PcCheckItem {
            Group = PcCheckGroup.NeedsAttention, Title = item.Name, Text = text, Confidence = item.Confidence,
            Evidence = evidence, Limits = item.Limits, Serious = serious, Tentative = tentative, Link = link, LinkTarget = target
          };
      }
    }

    private static string LowerFirst(string text) {
      if (text.Length < 2 || !char.IsUpper(text[0]) || char.IsUpper(text[1]))
        return text;
      return char.ToLowerInvariant(text[0]) + text.Substring(1);
    }

    private static string Days(int days, string what) {
      return "Based on " + days.ToString(C) + (days == 1 ? " day of " : " days of ") + what + ".";
    }

    /// <summary>What a verdict rests on, in a few words, and where its details are.</summary>
    internal static (string Basis, PcCheckLink Link, string? Target) Basis(HealthItem item, PcCheckInput input) {
      switch (item.Area) {
        case "Cooling": {
          if (input.Cooling != null)
            foreach (ComponentHealth c in input.Cooling.Components) {
              if (!c.IsPresent)
                continue;
              string name = HealthReportBuilder.KindName(c.Kind) +
                (c.Kind == CoolingComponentKind.Drive || c.Kind == CoolingComponentKind.Memory ? " (" + c.Name + ")" : "");
              if (name == item.Name)
                return (c.DaysRecorded > 0 ? Days(c.DaysRecorded, "readings") : "", PcCheckLink.Health, c.Id);
            }
          return ("", PcCheckLink.Health, null);
        }
        case "Drives": {
          if (input.DriveWear != null)
            foreach (DriveWear d in input.DriveWear.Drives)
              if (d.Name == item.Name)
                return (d.DaysRecorded > 1 ? Days(d.DaysRecorded, "the drive's own counters (SMART)")
                  : "From the drive's own counters (SMART).", PcCheckLink.HealthDrives, null);
          return ("", PcCheckLink.HealthDrives, null);
        }
        case "Throttling": {
          DateTime? first = input.Throttling?.FirstDate;
          int days = first.HasValue ? (int)Math.Max(0, (input.NowUtc.Date - first.Value.Date).TotalDays) + 1 : 0;
          return (days > 0 ? Days(days, "watching") : "", PcCheckLink.Health, null);
        }
        case "Stability": {
          int runs = input.Report?.Tests.Count ?? 0;
          return (runs > 0 ? "Based on " + runs.ToString(C) + (runs == 1 ? " test run." : " test runs.") : "", PcCheckLink.Test, null);
        }
        case "Performance": {
          int runs = input.Report?.Benchmarks.Count > 0 ? 1 : 0;
          return (runs > 0 ? "Based on the latest benchmark against earlier runs." : "", PcCheckLink.Test, null);
        }
        case "Windows errors":
          return ("Based on the Windows System log of the last 30 days.", PcCheckLink.None, null);
        case "Fans":
        case "Crashes":
        case "Power supply":
        case "Updates":
        case CheckSources.HistoryArea:
          return ("", PcCheckLink.Health, null);
        case "Battery":
          return ("From the battery's own fuel gauge.", PcCheckLink.Energy, null);
        default:
          return ("", PcCheckLink.None, null);
      }
    }

    // ---- cooling efficiency ------------------------------------------------------------

    /// <summary>
    /// Cooling efficiency per part from the health report: how well it is
    /// cooled for its class. A weak rating is an early sign worth a look
    /// (a guide against rough ranges, never a fault); learning is not measured.
    /// </summary>
    private static void AddEfficiency(PcCheckResult result, PcCheckInput input) {
      List<CoolingEfficiencyEntry>? entries = input.Report?.CoolingEfficiency;
      if (entries == null)
        return;
      foreach (CoolingEfficiencyEntry e in entries) {
        string title = "Cooling efficiency: " + e.Name;
        string evidence = e.Basis.Length > 0 ? e.Basis : e.Evidence.Count > 0 ? e.Evidence[0] : "";
        const string limits = "Compared with rough typical ranges for its class, not a lab measurement; the room and the case matter too.";
        if (!e.Score.HasValue || e.Confidence == HealthConfidence.None) {
          result.Items.Add(new PcCheckItem {
            Group = PcCheckGroup.NotMeasured, Title = title, Text = e.Headline, Confidence = HealthConfidence.None,
            Evidence = evidence.Length > 0 ? evidence : "Needs an hour of heavy load over two days.", Limits = limits,
            Link = PcCheckLink.Health
          });
        } else if (e.Score.Value < 45) {
          result.Items.Add(new PcCheckItem {
            Group = PcCheckGroup.NeedsAttention, Title = title,
            Text = "An early sign: " + e.Score.Value.ToString(C) + " (" + e.Rating + "). " + e.Headline + " Worth a look, not a fault.",
            Confidence = e.Confidence > HealthConfidence.Medium ? HealthConfidence.Medium : e.Confidence, Tentative = true,
            Evidence = evidence, Limits = limits, Link = PcCheckLink.Health
          });
        } else {
          result.Items.Add(new PcCheckItem {
            Group = PcCheckGroup.Fine, Title = title, Text = e.Score.Value.ToString(C) + " (" + e.Rating + "). " + e.Headline,
            Confidence = e.Confidence, Evidence = evidence, Limits = limits, Link = PcCheckLink.Health
          });
        }
      }
    }

    // ---- live checks -------------------------------------------------------------------

    private static string KindTitle(string kind) {
      switch (kind) {
        case "CPU": return "Processor temperature now";
        case "GPU": return "Graphics card temperature now";
        default: return "Drive temperatures now";
      }
    }

    private static string Deg(double celsius) => celsius.ToString("0", C) + " °C";

    private static void AddTemperatures(PcCheckResult result, PcCheckInput input) {
      PcLiveSnapshot? live = input.Live;
      if (live == null)
        return;
      foreach (string kind in new[] { "CPU", "GPU", "SSD" }) {
        List<LiveTemperature> list = live.Temperatures.FindAll(t => t.Kind == kind);
        if (list.Count == 0) {
          if (kind == "CPU" && live.HasCpu)
            result.Items.Add(new PcCheckItem {
              Group = PcCheckGroup.NotMeasured, Title = KindTitle(kind),
              Text = "The processor's temperature cannot be read with the current access.",
              Confidence = HealthConfidence.None, Evidence = "No processor temperature sensor answered.",
              Limits = "Windows only lets the application read it through the PawnIO driver, as administrator.",
              Link = PcCheckLink.Access
            });
          continue;
        }
        // The one closest to its limit speaks for the kind.
        LiveTemperature worst = list[0];
        foreach (LiveTemperature t in list)
          if (t.Limit - t.Celsius < worst.Limit - worst.Celsius)
            worst = t;
        double margin = worst.Limit - worst.Celsius;
        string limit = worst.LimitFromPart ? "its limit of " + Deg(worst.Limit) : "a typical limit of " + Deg(worst.Limit);
        string load = double.IsNaN(worst.Load) ? "" : " at " + worst.Load.ToString("0", C) + " % load";
        string evidence = "One reading now" + load + ": " + worst.Sensor + " " + Deg(worst.Celsius) + " (" + worst.Part + ").";
        string limits = "A single moment. Under a heavy game or test, running near the limit is normal for many parts; " +
          "cooling health compares the same loads over weeks.";
        if (margin <= AtLimitMargin) {
          result.Items.Add(new PcCheckItem {
            Group = PcCheckGroup.NeedsAttention, Title = KindTitle(kind),
            Text = (kind == "SSD" ? worst.Part + " is at " : "It is at ") + Deg(worst.Celsius) + ", at " + limit +
              ". Parts slow themselves down there to stay safe.",
            Confidence = worst.LimitFromPart ? HealthConfidence.Medium : HealthConfidence.Low,
            Tentative = !worst.LimitFromPart, Evidence = evidence, Limits = limits, Link = PcCheckLink.Health
          });
        } else if (margin <= WarmMargin && !double.IsNaN(worst.Load) && worst.Load < LightLoad) {
          result.Items.Add(new PcCheckItem {
            Group = PcCheckGroup.NeedsAttention, Title = KindTitle(kind),
            Text = "An early sign: " + Deg(worst.Celsius) + " is warm for such a light load, " + Deg(margin) +
              " below " + limit + ". Worth a look, not a fault.",
            Confidence = HealthConfidence.Low, Tentative = true, Evidence = evidence, Limits = limits, Link = PcCheckLink.Health
          });
        } else {
          result.Items.Add(new PcCheckItem {
            Group = PcCheckGroup.Fine, Title = KindTitle(kind),
            Text = (list.Count > 1 && kind == "SSD" ? "The warmest drive is at " : "At ") + Deg(worst.Celsius) + ", " +
              Deg(margin) + " below " + limit + ".",
            Confidence = worst.LimitFromPart ? HealthConfidence.High : HealthConfidence.Medium,
            Evidence = evidence, Limits = "A single moment; the history is under cooling health.", Link = PcCheckLink.Health
          });
        }
      }
    }

    private static void AddThrottlingNow(PcCheckResult result, PcCheckInput input) {
      PcLiveSnapshot? live = input.Live;
      if (live == null)
        return;
      if (!live.HasLimitSensors) {
        result.Items.Add(new PcCheckItem {
          Group = PcCheckGroup.NotMeasured, Title = "Throttling now",
          Text = "No part here reports whether it is being held back.",
          Confidence = HealthConfidence.None, Evidence = "No throttle flags found.",
          Limits = input.Tier == AccessTier.Deep ? "" : "The processor's flags need the PawnIO driver, as administrator.",
          Link = input.Tier == AccessTier.Deep ? PcCheckLink.None : PcCheckLink.Access
        });
        return;
      }
      List<LiveLimit> concern = live.ActiveLimits.FindAll(l => l.IsConcern);
      if (concern.Count > 0) {
        List<string> names = new List<string>();
        foreach (LiveLimit l in concern)
          names.Add(l.Name + " (" + l.Part + ")");
        result.Items.Add(new PcCheckItem {
          Group = PcCheckGroup.NeedsAttention, Title = "Throttling now",
          Text = "Heat is holding " + (concern.Count == 1 ? "a part" : "parts") + " back right now.",
          Confidence = HealthConfidence.Medium, Evidence = "The hardware's own flag, read now: " + string.Join(", ", names) + ".",
          Limits = "A single moment. The throttling log on the Health page shows how often it happens.", Link = PcCheckLink.Health
        });
        return;
      }
      int power = live.ActiveLimits.Count;
      result.Items.Add(new PcCheckItem {
        Group = PcCheckGroup.Fine, Title = "Throttling now",
        Text = power > 0 ? "Not held back by heat. A power limit is active, which is by design."
          : "Nothing is held back by heat or a limit right now.",
        Confidence = HealthConfidence.High, Evidence = "The hardware's own throttle flags, read now.",
        Limits = "A single moment; the throttling log keeps the history.", Link = PcCheckLink.Health
      });
    }

    private static void AddErrorsSinceBoot(PcCheckResult result, PcCheckInput input) {
      if (!input.BootUtc.HasValue)
        return;
      DateTime boot = input.BootUtc.Value;
      string since = "since Windows started" + (input.NowUtc - boot < TimeSpan.FromDays(1) ? "" :
        " " + Math.Floor((input.NowUtc - boot).TotalDays).ToString("0", C) + " days ago");
      if (input.WindowsErrors == null) {
        result.Items.Add(new PcCheckItem {
          Group = PcCheckGroup.NotMeasured, Title = "Hardware errors since start-up",
          Text = "The Windows System log could not be read.", Confidence = HealthConfidence.None,
          Evidence = input.WindowsErrorsProblem ?? "The log did not answer."
        });
        return;
      }
      int fatal = 0, corrected = 0, other = 0;
      foreach (WindowsErrorRecord r in input.WindowsErrors) {
        if (r.Kind != WindowsErrorKind.HardwareError || r.TimeUtc < boot)
          continue;
        if (r.Level == 1) fatal++;
        else if (r.Level == 3) corrected++;
        else other++;
      }
      string evidence = "Based on the Windows System log " + since + " (WHEA records).";
      if (fatal + other > 0) {
        result.Items.Add(new PcCheckItem {
          Group = PcCheckGroup.NeedsAttention, Title = "Hardware errors since start-up",
          Text = "Windows logged " + (fatal + other).ToString(C) + " hardware " + (fatal + other == 1 ? "error" : "errors") +
            " it could not correct " + since + ".",
          Confidence = fatal + other >= 2 ? HealthConfidence.High : HealthConfidence.Medium, Serious = fatal + other >= 2,
          Evidence = evidence, Limits = "The record names the part (processor, memory, PCIe); a stability test helps find the cause.",
          Link = PcCheckLink.Test
        });
      } else if (corrected > 0) {
        result.Items.Add(new PcCheckItem {
          Group = PcCheckGroup.NeedsAttention, Title = "Hardware errors since start-up",
          Text = "The hardware corrected " + corrected.ToString(C) + (corrected == 1 ? " error" : " errors") + " itself " + since +
            (corrected < 3 ? ". One or two can be harmless; worth a look, not a fault." : "; often a sign of an unstable overclock or undervolt."),
          Confidence = corrected >= 3 ? HealthConfidence.Medium : HealthConfidence.Low, Tentative = corrected < 3,
          Evidence = evidence, Limits = "Corrected errors did no harm by themselves.", Link = PcCheckLink.Test
        });
      } else {
        result.Items.Add(new PcCheckItem {
          Group = PcCheckGroup.Fine, Title = "Hardware errors since start-up",
          Text = "None " + since + ".", Confidence = HealthConfidence.High, Evidence = evidence,
          Limits = "Only what Windows logged."
        });
      }
    }

    private static void AddAccess(PcCheckResult result, PcCheckInput input) {
      if (input.Tier == AccessTier.Deep) {
        result.Items.Add(new PcCheckItem {
          Group = PcCheckGroup.Fine, Title = "Sensor access",
          Text = "Full: processor and motherboard sensors are read.", Confidence = HealthConfidence.High,
          Evidence = "PawnIO " + (input.PawnIoVersion ?? "") + (input.Elevated ? ", as administrator." : "."), Link = PcCheckLink.Access
        });
        return;
      }
      result.Items.Add(new PcCheckItem {
        Group = PcCheckGroup.NotMeasured, Title = "Processor and motherboard sensors",
        Text = "Processor temperatures, motherboard fans and voltages need full sensor access.",
        Confidence = HealthConfidence.None,
        Evidence = input.PawnIoInstalled
          ? "PawnIO " + (input.PawnIoVersion ?? "") + " is installed" + (input.Elevated ? ", but its modules are not loaded." : ", but the application does not run as administrator.")
          : "PawnIO is not installed.",
        Limits = "Graphics cards, drives and memory use are read without it.", Link = PcCheckLink.Access
      });
    }

    // ---- order and words -------------------------------------------------------------

    private static int Rank(PcCheckItem i) {
      // Serious first, then by confidence, early signs last.
      return (i.Serious ? 0 : 10) + (i.Tentative ? 5 : 0) + (3 - (int)i.Confidence);
    }

    private static void Order(PcCheckResult result) {
      List<PcCheckItem> attention = result.Group(PcCheckGroup.NeedsAttention);
      List<PcCheckItem> fine = result.Group(PcCheckGroup.Fine);
      List<PcCheckItem> none = result.Group(PcCheckGroup.NotMeasured);
      StableSort(attention, (a, b) => Rank(a).CompareTo(Rank(b)));
      StableSort(fine, (a, b) => ((int)b.Confidence).CompareTo((int)a.Confidence));
      result.Items.Clear();
      result.Items.AddRange(attention);
      result.Items.AddRange(fine);
      result.Items.AddRange(none);
    }

    private static void StableSort(List<PcCheckItem> list, Comparison<PcCheckItem> compare) {
      List<(PcCheckItem Item, int Index)> indexed = new List<(PcCheckItem, int)>();
      for (int i = 0; i < list.Count; i++)
        indexed.Add((list[i], i));
      indexed.Sort((a, b) => {
        int c = compare(a.Item, b.Item);
        return c != 0 ? c : a.Index.CompareTo(b.Index);
      });
      for (int i = 0; i < list.Count; i++)
        list[i] = indexed[i].Item;
    }

    private static string Count(int n, string one, string many) => n.ToString(C) + " " + (n == 1 ? one : many);

    private static void Summarize(PcCheckResult result) {
      int attention = result.Count(PcCheckGroup.NeedsAttention), fine = result.Count(PcCheckGroup.Fine),
        none = result.Count(PcCheckGroup.NotMeasured);
      bool serious = result.AnySerious;
      bool early = attention > 0 && result.Group(PcCheckGroup.NeedsAttention).TrueForAll(i => i.Tentative);
      if (attention > 0)
        result.Headline = early ? Count(attention, "early sign", "early signs") + " worth a look"
          : Count(attention, "thing needs", "things need") + " attention";
      else if (fine > 0 && none > fine)
        result.Headline = "Nothing wrong found so far";
      else if (fine > 0)
        result.Headline = "Everything measured looks fine";
      else
        result.Headline = "Not enough data yet";
      List<string> parts = new List<string>();
      if (fine > 0)
        parts.Add(Count(fine, "check is", "checks are") + " fine");
      if (none > 0)
        parts.Add(Count(none, "thing", "things") + " could not be measured yet");
      result.Subline = (parts.Count > 0 ? string.Join(", ", parts) + ". " : "") +
        (serious ? "Each item says what it rests on and how sure it is."
          : attention > 0 ? "Nothing here is called a fault on little data; each item says how sure it is."
          : "Each item says what it rests on and how sure it is.");
    }
  }
}
