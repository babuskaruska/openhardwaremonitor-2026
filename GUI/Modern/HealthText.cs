/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.Text.RegularExpressions;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>The headline reading of a health module: a signed number, its unit and a caption.</summary>
  internal readonly struct HealthHero {

    public HealthHero(string number, string unit, string caption, CoolingVerdict verdict, bool improved) {
      Number = number;
      Unit = unit;
      Caption = caption;
      Verdict = verdict;
      Improved = improved;
    }

    public string Number { get; }
    public string Unit { get; }
    public string Caption { get; }

    /// <summary>The state the number shows: Worse is hot, Watch warm.</summary>
    public CoolingVerdict Verdict { get; }

    /// <summary>A clear improvement, shown in the nominal colour.</summary>
    public bool Improved { get; }
  }

  /// <summary>
  /// Words and numbers for the Health page. The engine measures in °C; this
  /// turns its values into the user's unit and its findings into the short
  /// labels a module needs. Everything here is plain language: "above room
  /// temperature", never "thermal resistance" (°C/W appears in Details only).
  /// </summary>
  internal static class HealthText {

    private static readonly CultureInfo Culture = CultureInfo.CurrentCulture;
    private const string Minus = "−";

    private static string[]? bandNames;

    /// <summary>The load band names, translated once (the language does not change while running).</summary>
    public static string[] BandNames => bandNames ??= new[] { TrC("load", "Idle"), TrC("load", "Light"), TrC("load", "Medium"), TrC("load", "Heavy") };

    public static string Band(LoadBand band) {
      return BandNames[(int)band];
    }

    /// <summary>The caption code of the hardware box, like the overview modules.</summary>
    public static string Badge(CoolingComponentKind kind) {
      switch (kind) {
        case CoolingComponentKind.Cpu: return "CPU";
        case CoolingComponentKind.Gpu: return "GPU";
        case CoolingComponentKind.Drive: return "SSD";
        case CoolingComponentKind.Vrm: return "VRM";
        case CoolingComponentKind.Chipset: return "PCH";
        default: return "RAM";
      }
    }

    public static string Verdict(CoolingVerdict verdict) {
      switch (verdict) {
        case CoolingVerdict.Good: return Tr("Good");
        case CoolingVerdict.Watch: return Tr("Watch");
        case CoolingVerdict.Worse: return Tr("Worse");
        default: return Tr("Learning");
      }
    }

    public static Severity SeverityOf(CoolingVerdict verdict) {
      return verdict == CoolingVerdict.Worse ? Severity.Hot
        : verdict == CoolingVerdict.Watch ? Severity.Warm : Severity.Normal;
    }

    // ---- numbers ------------------------------------------------------------------

    /// <summary>A temperature difference, rounded, in the user's unit, with its unit.</summary>
    public static string Delta(double celsius, bool fahrenheit) {
      if (double.IsNaN(celsius))
        return "—";
      return Whole(fahrenheit ? celsius * 1.8 : celsius) + (fahrenheit ? " °F" : " °C");
    }

    /// <summary>An absolute temperature in the user's unit.</summary>
    public static string Temperature(double celsius, bool fahrenheit) {
      if (double.IsNaN(celsius))
        return "—";
      return Whole(fahrenheit ? celsius * 1.8 + 32 : celsius) + (fahrenheit ? " °F" : " °C");
    }

    /// <summary>A value measured against <paramref name="reference"/>: absolute or a difference.</summary>
    public static string Level(double celsius, CoolingReference reference, bool fahrenheit) {
      return reference == CoolingReference.Absolute ? Temperature(celsius, fahrenheit) : Delta(celsius, fahrenheit);
    }

    /// <summary>A signed change: "+6", "−3" or "±0".</summary>
    public static string Signed(double value) {
      double rounded = Math.Round(value, MidpointRounding.AwayFromZero);
      if (rounded == 0)
        return "±0";
      return (rounded > 0 ? "+" : Minus) + Math.Abs(rounded).ToString("0", Culture);
    }

    public static string SignedDelta(double celsius, bool fahrenheit) {
      if (double.IsNaN(celsius))
        return "—";
      return Signed(fahrenheit ? celsius * 1.8 : celsius) + (fahrenheit ? " °F" : " °C");
    }

    public static string SignedPercent(double fraction) {
      if (double.IsNaN(fraction))
        return "—";
      return Signed(fraction * 100) + " %";
    }

    public static string Whole(double value) {
      // + 0.0 turns a rounded -0 into 0, so a reading never shows as "-0".
      return (Math.Round(value, MidpointRounding.AwayFromZero) + 0.0).ToString("0", Culture);
    }

    public static string Count(int n, string one, string many) {
      return n.ToString(Culture) + " " + (n == 1 ? one : many);
    }

    public static string Hours(double hours) {
      if (double.IsNaN(hours) || hours <= 0)
        return "0 min";
      if (hours < 1)
        return Math.Max(1, Math.Round(hours * 60)).ToString("0", Culture) + " min";
      return hours < 10 ? hours.ToString("0.0", Culture) + " h" : hours.ToString("0", Culture) + " h";
    }

    public static string Date(DateTime date) {
      return date.ToString(Tr("d MMM yyyy"), EnergyText.DateCulture);
    }

    public static string ShortDate(DateTime date) {
      return date.ToString(Tr("d MMM"), EnergyText.DateCulture);
    }

    // ---- what each comparison is measured against -------------------------------------

    /// <summary>"above room", "above the other parts" or nothing (absolute temperatures).</summary>
    public static string Over(CoolingReference reference) {
      switch (reference) {
        case CoolingReference.Ambient: return Tr("above room");
        case CoolingReference.OtherComponents: return Tr("above the other parts");
        case CoolingReference.SameDayIdle: return Tr("above idle");
        default: return "";
      }
    }

    /// <summary>What a baseline is: the first week or the user's new start.</summary>
    public static string Versus(ComponentHealth c) {
      return c.Learning.FromUser ? Tr("vs new baseline") : Tr("vs first week");
    }

    // ---- the headline ------------------------------------------------------------------

    /// <summary>
    /// The one reading a module leads with: the change of its most important
    /// finding, or the idle temperature above room against the baseline.
    /// </summary>
    public static HealthHero Hero(ComponentHealth c, bool fahrenheit) {
      if (!c.Learning.Ready)
        return new HealthHero(c.Learning.BaselineDays.ToString(Culture),
          TrN(c.Learning.RequiredDays, "of {0} day", "of {0} days"),
          Tr("Learning your normal"), CoolingVerdict.Learning, false);

      CoolingFinding? lead = null;
      foreach (CoolingFinding f in c.Findings)
        if (f.Kind == CoolingFindingKind.Worse || f.Kind == CoolingFindingKind.Watch) {
          lead = f;
          break;
        }
      if (lead == null)
        foreach (CoolingFinding f in c.Findings)
          if (f.Kind == CoolingFindingKind.AfterBaselineReset || f.Kind == CoolingFindingKind.Better) {
            lead = f;
            break;
          }
      if (lead != null && !double.IsNaN(lead.Change))
        return FromFinding(c, lead, fahrenheit);

      // No finding: the idle temperature against the baseline, or the first
      // band that can be compared.
      CoolingBandHealth? shown = null;
      foreach (CoolingBandHealth band in c.Bands)
        if (!double.IsNaN(band.RiseChange)) {
          shown = band;
          break;
        }
      if (shown == null)
        return new HealthHero("—", "", Tr("Waiting for recent days"), c.Verdict, false);
      string over = Over(shown.Reference);
      string caption = Band(shown.Band) + (over.Length > 0 ? ", " + over : "") + ", " + Versus(c);
      return new HealthHero(Signed(ShownChange(shown, fahrenheit)), fahrenheit ? "°F" : "°C", caption, c.Verdict, false);
    }

    /// <summary>
    /// A band's change as the difference of the rounded values the table
    /// shows, so the numbers on screen always add up.
    /// </summary>
    public static double ShownChange(CoolingBandHealth band, bool fahrenheit) {
      double scale = fahrenheit ? 1.8 : 1;
      return Math.Round(band.RecentRise * scale, MidpointRounding.AwayFromZero) -
        Math.Round(band.BaselineRise * scale, MidpointRounding.AwayFromZero);
    }

    private static HealthHero FromFinding(ComponentHealth c, CoolingFinding f, bool fahrenheit) {
      bool improved = f.Kind == CoolingFindingKind.Better ||
        (f.Kind == CoolingFindingKind.AfterBaselineReset && f.Change < 0);
      CoolingVerdict verdict = f.Kind == CoolingFindingKind.Worse || f.Kind == CoolingFindingKind.Watch
        ? f.Verdict : c.Verdict;
      string band = Band(f.Band);
      string versus = Versus(c);
      string unit = fahrenheit ? "°F" : "°C";
      double degrees = fahrenheit ? f.Change * 1.8 : f.Change;
      switch (f.Metric) {
        case CoolingMetric.ThermalResistance:
          return new HealthHero(Signed(f.Change * 100), "%",
            TrF("Hotter per watt, {0} load, {1}", band.ToLowerInvariant(), versus), verdict, improved);
        case CoolingMetric.HotSpotGap:
          return new HealthHero(Signed(degrees), unit,
            TrF("Hot spot above core, {0}, {1}", band.ToLowerInvariant(), versus), verdict, improved);
        case CoolingMetric.FanSpeedAtTemperature:
          return new HealthHero(Signed(f.Change * 100), "%",
            TrF("Fan speed at the same temperature, {0}", versus), verdict, improved);
        case CoolingMetric.FanSpeedAtDuty:
          return new HealthHero(Signed(f.Change * 100), "%",
            TrF("Fan speed at the same setting, {0}", versus), verdict, improved);
        default:
          string over = Over(f.Reference);
          if (f.Kind == CoolingFindingKind.AfterBaselineReset)
            return new HealthHero(Signed(degrees), unit,
              band + (over.Length > 0 ? ", " + over : "") + ", " +
              (f.Since.HasValue ? TrF("since {0}", ShortDate(f.Since.Value)) : Tr("since the new baseline")), verdict, improved);
          return new HealthHero(Signed(degrees), unit,
            band + (over.Length > 0 ? ", " + over : "") + ", " + versus, verdict, improved);
      }
    }

    // ---- sentences --------------------------------------------------------------------

    // "(0.210 °C/W → 0.245 °C/W over idle, at about 150 W)": numbers for Details.
    private static readonly Regex PerWattNumbers = new Regex(@"\s*\([^()]*°C/W[^()]*\)",
      RegexOptions.CultureInvariant);

    /// <summary>A finding's sentence for the module, without the °C per W figures.</summary>
    public static string Sentence(CoolingFinding f) {
      return PerWattNumbers.Replace(f.Message, "");
    }

    /// <summary>The overview's short status: "Cooling: CPU worse", or null when all is well.</summary>
    public static (string? Text, Severity Severity, string? ComponentId) OverviewStatus(CoolingReport? report) {
      if (report == null || !report.Enabled)
        return (null, Severity.Normal, null);
      ComponentHealth? worst = null;
      int count = 0;
      foreach (ComponentHealth c in report.Components) {
        if (!c.IsPresent || c.Verdict < CoolingVerdict.Watch)
          continue;
        if (worst == null || c.Verdict > worst.Verdict) {
          worst = c;
          count = 1;
        } else if (c.Verdict == worst.Verdict) {
          count++;
        }
      }
      if (worst == null)
        return (null, Severity.Normal, null);
      bool worse = worst.Verdict == CoolingVerdict.Worse;
      string text = count == 1
        ? (worse ? TrF("Cooling: {0} worse", Badge(worst.Kind)) : TrF("Cooling: {0} to watch", Badge(worst.Kind)))
        : worse ? TrN(count, "Cooling: {0} part worse", "Cooling: {0} parts worse")
        : TrN(count, "Cooling: {0} part to watch", "Cooling: {0} parts to watch");
      return (text, SeverityOf(worst.Verdict), worst.Id);
    }
  }
}
