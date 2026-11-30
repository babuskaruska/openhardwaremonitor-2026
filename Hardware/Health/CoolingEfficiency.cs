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

namespace OpenHardwareMonitor.Hardware.Health {

  public enum EfficiencyRating {
    Weak,
    Fair,
    Good,
    Excellent
  }

  public enum EfficiencyConfidence {
    Low,
    Medium,
    High
  }

  /// <summary>
  /// How well a part is cooled for its class: a 0–100 score with a word,
  /// the numbers it rests on, how sure it is and what would improve it. Before
  /// enough steady load is recorded there is no score, only the progress.
  /// </summary>
  public sealed class CoolingEfficiencyScore {

    internal CoolingEfficiencyScore() { }

    public string ComponentId { get; internal set; } = "";
    public string ComponentName { get; internal set; } = "";
    public CoolingComponentKind Kind { get; internal set; }

    /// <summary>False while learning: <see cref="Score"/> is then 0 and <see cref="Progress"/> tells how far it got.</summary>
    public bool Ready { get; internal set; }

    /// <summary>0 to 1: steady load recorded against what a score needs.</summary>
    public double Progress { get; internal set; }

    /// <summary>"Needs about 1 h of heavy load (a game or a benchmark); 24 min so far."</summary>
    public string ProgressText { get; internal set; } = "";

    public int Score { get; internal set; }
    public EfficiencyRating Rating { get; internal set; }
    public EfficiencyConfidence Confidence { get; internal set; }

    /// <summary>Why the confidence is what it is.</summary>
    public string ConfidenceReason { get; internal set; } = "";

    /// <summary>"Cools well for a desktop processor, up to 150 W."</summary>
    public string Headline { get; internal set; } = "";

    /// <summary>How the value was measured, in a sentence.</summary>
    public string Basis { get; internal set; } = "";

    /// <summary>The numbers behind the score, one sentence each, the measured value first.</summary>
    public IReadOnlyList<string> Evidence { get; internal set; } = Array.Empty<string>();

    /// <summary>What would raise the score (or its confidence); at least one line.</summary>
    public IReadOnlyList<string> Improvements { get; internal set; } = Array.Empty<string>();

    /// <summary>The class compared with, or null when the kind has none.</summary>
    public CoolingReferenceClass? Reference { get; internal set; }

    /// <summary>The cooler whose usual range is closest to the value.</summary>
    public CoolingReferenceRow? ClosestMatch { get; internal set; }

    /// <summary>The measured value in <see cref="Unit"/>.</summary>
    public double Value { get; internal set; } = double.NaN;
    public string Unit { get; internal set; } = "";
    public LoadBand Band { get; internal set; }
    public double Hours { get; internal set; }
    public int Days { get; internal set; }

    /// <summary>"Excellent", "Good", "Fair" or "Weak".</summary>
    public string Word {
      get { return CoolingEfficiency.Word(Rating); }
    }
  }

  /// <summary>
  /// Computes <see cref="CoolingEfficiencyScore"/> from what cooling health has
  /// learned and <see cref="CoolingReferenceTable"/>. Pure: no clock, no I/O.
  /// </summary>
  public static class CoolingEfficiency {

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    /// <summary>Steady hours a band needs before it is scored.</summary>
    public const double MinHours = 1.0;

    /// <summary>Days the steady hours must come from, so one odd session is not the whole story.</summary>
    public const int MinDays = 2;

    /// <summary>Medium load stands in for heavy only from this power (processors), since the idle share inflates °C/W.</summary>
    public const double MinMediumCpuPower = 50;

    /// <summary>Room temperature assumed when the board has no room sensor and nothing better is known.</summary>
    public const double AssumedRoom = 24;

    /// <summary>A fan setting at or above this under heavy load counts as "near full speed".</summary>
    public const double FanNearFull = 90;

    /// <summary>A GPU hot spot this far above the core is still normal.</summary>
    public const double HotSpotNormal = 20;

    /// <summary>A GPU hot spot this far above the core often means paste or mounting.</summary>
    public const double HotSpotHigh = 28;

    public static string Word(EfficiencyRating rating) {
      switch (rating) {
        case EfficiencyRating.Excellent: return "Excellent";
        case EfficiencyRating.Good: return "Good";
        case EfficiencyRating.Fair: return "Fair";
        default: return "Weak";
      }
    }

    public static string ConfidenceWord(EfficiencyConfidence confidence) {
      switch (confidence) {
        case EfficiencyConfidence.High: return "High confidence";
        case EfficiencyConfidence.Medium: return "Medium confidence";
        default: return "Low confidence";
      }
    }

    public static EfficiencyRating RatingFor(int score) {
      return score >= 85 ? EfficiencyRating.Excellent
        : score >= 65 ? EfficiencyRating.Good
        : score >= 45 ? EfficiencyRating.Fair
        : EfficiencyRating.Weak;
    }

    /// <summary>Whether a kind is scored at all (chipset and memory have no references).</summary>
    public static bool IsScored(CoolingComponentKind kind) {
      return kind == CoolingComponentKind.Cpu || kind == CoolingComponentKind.Gpu ||
        kind == CoolingComponentKind.Drive || kind == CoolingComponentKind.Vrm;
    }

    /// <summary>Scores every present component that can be scored.</summary>
    public static List<CoolingEfficiencyScore> Evaluate(CoolingReport report) {
      List<CoolingEfficiencyScore> list = new List<CoolingEfficiencyScore>();
      if (report == null || !report.Enabled)
        return list;
      foreach (ComponentHealth c in report.Components) {
        if (!c.IsPresent)
          continue;
        CoolingEfficiencyScore? score = Evaluate(c, report.AmbientKnown);
        if (score != null)
          list.Add(score);
      }
      return list;
    }

    /// <summary>One component's score, or null when its kind is not scored.</summary>
    public static CoolingEfficiencyScore? Evaluate(ComponentHealth c, bool ambientKnown) {
      if (c == null || !IsScored(c.Kind) || c.Bands.Count < 4)
        return null;
      CoolingEfficiencyScore s = new CoolingEfficiencyScore {
        ComponentId = c.Id, ComponentName = c.Name, Kind = c.Kind
      };

      // Pick the data: recent days first (cooling as it is now), else the
      // baseline; heavy load first, medium as a stand-in.
      Pick? pick = Choose(c, LoadBand.Heavy);
      if (pick == null && (c.Kind != CoolingComponentKind.Vrm))
        pick = Choose(c, LoadBand.Medium);
      if (pick == null) {
        Learning(c, s);
        return s;
      }
      Pick p = pick.Value;
      CoolingBandSummary sum = p.Summary;
      CoolingBandHealth band = c.Band(p.Band);
      double power = sum.MeanPower;
      CoolingReferenceClass? reference = CoolingReferenceTable.Lookup(c.Kind, c.HardwareName.Length > 0 ? c.HardwareName : c.Name,
        p.Band == LoadBand.Heavy ? power : double.NaN);
      if (reference == null)
        return null;
      s.Reference = reference;
      s.Band = p.Band;
      s.Hours = sum.Hours;
      s.Days = sum.Days;
      s.Unit = reference.Unit;

      // The value, and what it is measured against.
      bool perWatt = reference.Unit == "°C/W";
      double value = double.NaN;
      int basisQuality; // 2 room sensor, 1 same-day idle, 0 assumed room
      string basis;
      double minPower = c.Kind == CoolingComponentKind.Gpu ? CoolingThresholds.MinGpuPower : CoolingThresholds.MinCpuPower;
      if (perWatt) {
        if (double.IsNaN(power) || power < minPower) {
          // Without enough power the ratio says nothing useful.
          Learning(c, s, noPower: true);
          return s;
        }
        if (!double.IsNaN(sum.Resistance)) {
          value = sum.Resistance;
          basisQuality = 2;
          basis = "Temperature above room per watt, room temperature from the board's sensor.";
        } else {
          double incremental = p.FromRecent ? band.RecentResistance : band.BaselineResistance;
          if (!double.IsNaN(incremental) && incremental > 0) {
            value = incremental;
            basisQuality = 1;
            basis = "No room sensor: the rise over the same day's idle temperature per extra watt, which is " +
              "close to, and usually a little below, the rise above room per watt.";
          } else {
            value = (sum.MeanTemperature - AssumedRoom) / power;
            basisQuality = 0;
            basis = "No room sensor: room temperature assumed to be " + AssumedRoom.ToString("0", C) +
              " °C, so a warm or cold room moves this value.";
          }
        }
      } else {
        if (!double.IsNaN(sum.MeanRise)) {
          value = sum.MeanRise;
          basisQuality = 2;
          basis = "Temperature above room, room temperature from the board's sensor. Drives report no power, so " +
            "this is not per watt.";
        } else {
          value = sum.MeanTemperature - AssumedRoom;
          basisQuality = 0;
          basis = "No room sensor: room temperature assumed to be " + AssumedRoom.ToString("0", C) +
            " °C. Drives report no power, so this is not per watt.";
        }
      }
      if (double.IsNaN(value) || value <= 0) {
        Learning(c, s);
        return s;
      }
      s.Value = value;
      s.Basis = basis;

      // The score from the reference, then what else was measured.
      double score = reference.Score(value);
      List<string> evidence = new List<string>();
      List<string> improve = new List<string>();
      string bandName = BandWord(p.Band);
      string valueText = CoolingReferenceTable.Number(value, reference.Unit) + " " + reference.Unit;
      evidence.Add(Cap(bandName) + " load: " + valueText + " above room over " + Hours(sum.Hours) + " (" +
        Days(sum.Days) + (perWatt ? ", " + power.ToString("0", C) + " W on average" : "") +
        (c.Kind == CoolingComponentKind.Vrm ? " processor power" : "") + ").");
      CoolingReferenceRow? closest = reference.Closest(value);
      s.ClosestMatch = closest;
      evidence.Add("Typical for a " + reference.Name + ": " + reference.RangesText() + " " + reference.Unit + "." +
        (closest != null ? " This is " + (closest.Contains(value) ? "in the range of" : "nearest to") + " a " +
          closest.Cooler + "." : ""));
      if (p.Band == LoadBand.Medium)
        evidence.Add("Medium load stands in for heavy load, which is not recorded yet; at medium load the value " +
          "reads a little high, because the idle warmth is a larger share.");

      bool fanNearFull = false, fanHeadroom = false;
      if (!double.IsNaN(sum.MeanFanRpm) && sum.MeanFanRpm >= CoolingThresholds.MinFanRpm) {
        string fan = (c.FanName ?? "Fan") + ": " + sum.MeanFanRpm.ToString("#,0", C) + " RPM at " + bandName + " load";
        if (!double.IsNaN(sum.MeanDuty)) {
          fan += " (" + sum.MeanDuty.ToString("0", C) + " %)";
          fanNearFull = sum.MeanDuty >= FanNearFull;
          fanHeadroom = sum.MeanDuty < 60;
          fan += fanNearFull ? ", near full speed." : fanHeadroom ? ", with headroom." : ".";
        } else {
          fan += ".";
        }
        evidence.Add(fan);
        if (fanNearFull)
          score -= 5;
      }

      double gap = sum.HotSpotGap;
      bool gapHigh = false, gapRaised = false;
      if (c.Kind == CoolingComponentKind.Gpu && !double.IsNaN(gap)) {
        gapHigh = gap > HotSpotHigh;
        gapRaised = !gapHigh && gap > HotSpotNormal;
        evidence.Add("Hot spot " + gap.ToString("0", C) + " °C above the core: " +
          (gapHigh ? "high (up to " + HotSpotNormal.ToString("0", C) + " °C is usual)."
            : gapRaised ? "a little high (up to " + HotSpotNormal.ToString("0", C) + " °C is usual)."
            : "normal (up to " + HotSpotNormal.ToString("0", C) + " °C is usual)."));
        score -= gapHigh ? 14 : gapRaised ? 6 : 0;
      }

      int final = (int)Math.Round(Math.Max(0, Math.Min(100, score)), MidpointRounding.AwayFromZero);
      s.Ready = true;
      s.Progress = 1;
      s.Score = final;
      s.Rating = RatingFor(final);

      // Confidence: how much data, and what it is measured against.
      EfficiencyConfidence confidence = sum.Hours >= 6 && sum.Days >= 4 ? EfficiencyConfidence.High
        : sum.Hours >= 2 && sum.Days >= MinDays ? EfficiencyConfidence.Medium
        : EfficiencyConfidence.Low;
      List<string> reasons = new List<string> { Hours(sum.Hours) + " of steady " + bandName + " load over " + Days(sum.Days) };
      if (basisQuality == 1 && confidence == EfficiencyConfidence.High) {
        confidence = EfficiencyConfidence.Medium;
      } else if (basisQuality == 0) {
        confidence = EfficiencyConfidence.Low;
      }
      if (p.Band == LoadBand.Medium && confidence == EfficiencyConfidence.High)
        confidence = EfficiencyConfidence.Medium;
      reasons.Add(basisQuality == 2 ? "room temperature measured" : basisQuality == 1 ? "no room sensor (compared with idle)"
        : "room temperature assumed");
      reasons.Add("reference ranges are rough");
      s.Confidence = confidence;
      s.ConfidenceReason = Cap(string.Join("; ", reasons)) + ".";

      s.Headline = Headline(s.Rating, reference);

      // What would help.
      Improve(c.Kind, s.Rating, fanNearFull, fanHeadroom, gapHigh, gapRaised, improve);
      if (basisQuality < 2)
        improve.Add("A room temperature reading would make the score more exact; this board has no sensor for it.");
      if (confidence != EfficiencyConfidence.High && basisQuality == 2)
        improve.Add("More " + (p.Band == LoadBand.Medium ? "heavy" : bandName) + " load over more days raises the confidence.");
      s.Evidence = evidence;
      s.Improvements = improve;
      return s;
    }

    private struct Pick {
      public LoadBand Band;
      public CoolingBandSummary Summary;
      public bool FromRecent;
    }

    private static Pick? Choose(ComponentHealth c, LoadBand band) {
      CoolingBandHealth h = c.Band(band);
      if (band == LoadBand.Medium && c.Kind == CoolingComponentKind.Cpu) {
        CoolingBandSummary? any = h.Recent ?? h.Baseline;
        if (any == null || double.IsNaN(any.MeanPower) || any.MeanPower < MinMediumCpuPower)
          return null;
      }
      if (Enough(h.Recent))
        return new Pick { Band = band, Summary = h.Recent!, FromRecent = true };
      if (Enough(h.Baseline))
        return new Pick { Band = band, Summary = h.Baseline!, FromRecent = false };
      return null;
    }

    internal static bool Enough(CoolingBandSummary? s) {
      return s != null && s.Hours >= MinHours && s.Days >= MinDays && !double.IsNaN(s.MeanTemperature);
    }

    private static void Learning(ComponentHealth c, CoolingEfficiencyScore s, bool noPower = false) {
      s.Ready = false;
      s.Band = LoadBand.Heavy;
      CoolingBandHealth heavy = c.Band(LoadBand.Heavy);
      double hours = Math.Max(heavy.Recent?.Hours ?? 0, heavy.Baseline?.Hours ?? 0);
      int days = Math.Max(heavy.Recent?.Days ?? 0, heavy.Baseline?.Days ?? 0);
      double progress = Math.Min(1, Math.Min(hours / MinHours, days / (double)MinDays));
      s.Progress = Math.Max(0, Math.Min(0.99, progress));
      s.Hours = hours;
      s.Days = days;
      string what = c.Kind == CoolingComponentKind.Drive ? "heavy use (large copies or installs)"
        : c.Kind == CoolingComponentKind.Vrm ? "heavy processor load (a render or a benchmark)"
        : "heavy load (a game or a benchmark)";
      s.ProgressText = noPower
        ? "Needs " + what + " with a power reading; the power under load is too low to score so far."
        : "Needs about " + Hours(MinHours) + " of " + what + " over " + MinDays.ToString(C) + " days; " +
          (hours > 0 ? Hours(hours) + " over " + Days(days) + " so far." : "none so far.");
      s.Headline = "Learning";
    }

    private static string Headline(EfficiencyRating rating, CoolingReferenceClass reference) {
      switch (rating) {
        case EfficiencyRating.Excellent: return "Cools very well for a " + reference.Name + ".";
        case EfficiencyRating.Good: return "Cools well for a " + reference.Name + ".";
        case EfficiencyRating.Fair: return "Runs warmer than most for a " + reference.Name + ".";
        default: return "Runs much warmer than usual for a " + reference.Name + ".";
      }
    }

    private static void Improve(CoolingComponentKind kind, EfficiencyRating rating, bool fanNearFull, bool fanHeadroom,
      bool gapHigh, bool gapRaised, List<string> improve) {
      if (gapHigh)
        improve.Add("A hot spot this far above the core often means dried thermal paste or uneven mounting " +
          "pressure; a repaste (or a warranty service) usually brings it down.");
      else if (gapRaised)
        improve.Add("The hot spot is a little high; keep an eye on it in the module's trend.");
      if (rating >= EfficiencyRating.Good) {
        if (improve.Count == 0)
          improve.Add("Nothing needed. Keep dust filters and heatsinks clean to stay here.");
        return;
      }
      if (fanNearFull)
        improve.Add("The fans already run near full speed under load, so a steeper fan curve will not help " +
          "much: more case airflow or a larger cooler will.");
      else if (fanHeadroom)
        improve.Add("The fans still have headroom under load: a steeper fan curve lowers the temperature, " +
          "at the cost of some noise.");
      switch (kind) {
        case CoolingComponentKind.Cpu:
          improve.Add("Clean the cooler and the dust filters, check the cooler sits flat with fresh paste, or " +
            "fit a larger cooler (a tower air cooler or a 240 mm AIO).");
          break;
        case CoolingComponentKind.Gpu:
          improve.Add("Clean the card's heatsink, give it more front intake air, or try a mild undervolt or " +
            "power limit, which costs little performance.");
          break;
        case CoolingComponentKind.Drive:
          improve.Add("An M.2 heatsink, or moving the drive into the case airflow, usually lowers it by 10 °C or more.");
          break;
        case CoolingComponentKind.Vrm:
          improve.Add("Airflow over the area around the processor socket helps: a rear or top exhaust fan, or a " +
            "tower cooler that also blows over the board.");
          break;
      }
    }

    internal static string BandWord(LoadBand band) {
      switch (band) {
        case LoadBand.Idle: return "idle";
        case LoadBand.Light: return "light";
        case LoadBand.Medium: return "medium";
        default: return "heavy";
      }
    }

    internal static string Hours(double hours) {
      if (hours < 1)
        return Math.Max(0, Math.Round(hours * 60)).ToString("0", C) + " min";
      return hours < 10 ? hours.ToString("0.#", C) + " h" : hours.ToString("0", C) + " h";
    }

    private static string Days(int days) {
      return days.ToString(C) + (days == 1 ? " day" : " days");
    }

    private static string Cap(string text) {
      return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);
    }
  }
}
