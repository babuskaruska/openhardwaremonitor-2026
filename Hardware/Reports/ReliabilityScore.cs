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
using System.Text;

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>One part of the reliability score: its weight, its score and why.</summary>
  public sealed class ReliabilityPart {
    /// <summary>cooling, storage, stability, power, throttling, changes.</summary>
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Share of the score when every part is measured, in points of 100.</summary>
    public int Weight { get; set; }
    /// <summary>0–100, or null when nothing in this part was measured.</summary>
    public int? Score { get; set; }
    /// <summary>"3 checks fine; cooling efficiency 82 (Good)." or why it is not measured.</summary>
    public string Explanation { get; set; } = "";
    /// <summary>The checks it rests on: "Processor cooling: Good".</summary>
    public List<string> Basis { get; set; } = new List<string>();
  }

  /// <summary>
  /// The long-term reliability score of the PC: one number from 0 to 100,
  /// always with the parts it rests on and what was not measured; or, on
  /// thin data, no number and how far the data has come.
  /// </summary>
  public sealed class ReliabilitySection {
    /// <summary>0–100, or null with too little data.</summary>
    public int? Score { get; set; }
    /// <summary>"In good shape", "Mostly good", …, or "Not enough data yet". Never a word like "faulty".</summary>
    public string Label { get; set; } = "";
    public HealthConfidence Confidence { get; set; }
    /// <summary>One sentence: what the number rests on.</summary>
    public string Summary { get; set; } = "";
    /// <summary>Days of readings behind it.</summary>
    public int DataDays { get; set; }
    /// <summary>While there is no score: how far the data has come, 0–99 %.</summary>
    public int? ProgressPercent { get; set; }
    public List<ReliabilityPart> Parts { get; set; } = new List<ReliabilityPart>();
    /// <summary>The parts without data, in plain words.</summary>
    public List<string> NotMeasured { get; set; } = new List<string>();
    public List<string> Limits { get; set; } = new List<string>();

    /// <summary>"86 / 100 · Mostly good" or "Not enough data yet · 40 %".</summary>
    public string ShortText {
      get {
        if (Score.HasValue)
          return Score.Value.ToString(CultureInfo.InvariantCulture) + " / 100 · " + Label;
        return Label + (ProgressPercent.HasValue ? " · " + ProgressPercent.Value.ToString(CultureInfo.InvariantCulture) + " %" : "");
      }
    }

    /// <summary>The section of the HTML report.</summary>
    internal void AppendHtml(StringBuilder sb) {
      CultureInfo c = CultureInfo.InvariantCulture;
      string E(string? s) => ReportHtml.E(s);
      string T(string s) => ReportHtml.T(s);
      string cls = !Score.HasValue ? "none" : Score >= 75 ? "good" : Score >= 55 ? "watch" : "bad";
      sb.Append("<section class=\"card ").Append(cls).Append("\" style=\"margin-top:12px\"><h2>").Append(T(Tr("Reliability score"))).Append("</h2>");
      sb.Append("<div class=\"verdict\"><span class=\"lamp\"></span>");
      if (Score.HasValue)
        sb.Append(Score.Value.ToString(c)).Append(" / 100 · ").Append(E(Label)).Append(" <span class=\"chip\">")
          .Append(E(HealthReport.ConfidenceText(Confidence))).Append("</span>");
      else
        sb.Append(E(Label)).Append(ProgressPercent.HasValue ? " <span class=\"chip\">" + ProgressPercent.Value.ToString(c) + " %</span>" : "");
      sb.Append("</div><p class=\"muted\" style=\"margin:6px 0 0\">").Append(E(Summary)).Append("</p>");
      sb.Append("<table style=\"margin-top:8px\"><tr><th>").Append(T(Tr("Part"))).Append("</th><th class=\"n\">").Append(T(Tr("Weight")))
        .Append("</th><th class=\"n\">").Append(T(Tr("Score"))).Append("</th><th>").Append(T(Tr("Why"))).Append("</th></tr>");
      foreach (ReliabilityPart p in Parts)
        sb.Append("<tr><td>").Append(E(p.Name)).Append("</td><td class=\"n\">").Append(p.Weight.ToString(c)).Append("</td><td class=\"n\">")
          .Append(p.Score.HasValue ? p.Score.Value.ToString(c) : "–").Append("</td><td class=\"small\">").Append(E(p.Explanation))
          .Append("</td></tr>");
      sb.Append("</table>");
      if (NotMeasured.Count > 0)
        sb.Append("<p class=\"small\" style=\"margin:8px 0 0\">").Append(ReportHtml.F(Tr("Not measured: {0}"), string.Join(" ", NotMeasured)))
          .Append("</p>");
      foreach (string limit in Limits)
        sb.Append("<p class=\"caption\" style=\"margin:4px 0 0\">").Append(E(limit)).Append("</p>");
      sb.Append("</section>\n");
    }
  }

  /// <summary>
  /// The reliability score, from the health checks (in the health report's
  /// model, one item per issue): cooling (verdicts, fan wear and cooling
  /// efficiency), storage (drive health and wear, disk errors), stability
  /// (stability tests, hardware errors, crashes and restarts), power (the
  /// power supply, the battery), throttling, and changes over time (after
  /// updates, unusual temperatures, benchmarks).
  ///
  /// <para>Each check scores 100 when fine, about 70 to keep an eye on and
  /// about 40 for a problem (less certain, closer to 100). A part's score
  /// leans on its weakest check: 40 % the average, 60 % the lowest. The
  /// PC's score is the weighted average of the measured parts; parts
  /// without data count neither up nor down, and are named.</para>
  ///
  /// <para>No score on thin data: fewer than <see cref="MinDays"/> days of
  /// readings, fewer than <see cref="MinParts"/> measured parts, or measured
  /// parts worth less than <see cref="MinMeasuredWeight"/> of the weight.
  /// Then the section says "Not enough data yet" with the progress.</para>
  /// </summary>
  public static class ReliabilityScore {

    public const int MinDays = 7;
    public const int MinParts = 3;
    public const int MinMeasuredWeight = 50;

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    /// <summary>The parts, their names, weights and what is said when one has no data.</summary>
    public static (string Key, string Name, int Weight, string Missing)[] PartList => new[] {
      ("cooling", Tr("Cooling"), 25, Tr("Cooling health has not learned enough yet.")),
      ("stability", Tr("Stability"), 25, Tr("No stability test, and the Windows log was not read.")),
      ("storage", Tr("Storage"), 20, Tr("No drive reports its health here.")),
      ("power", Tr("Power"), 10, Tr("No power supply or battery readings on this PC.")),
      ("throttling", Tr("Throttling"), 10, Tr("The throttling log has not watched long enough.")),
      ("changes", Tr("Changes over time"), 10, Tr("The long sensor history is off or too young."))
    };

    /// <summary>The part an item counts in, or null when it does not count (live readings, the app's own crashes).</summary>
    public static string? PartOf(HealthItem item) {
      switch (item.Area) {
        case "Cooling":
          return item.Id.StartsWith(CheckSources.UnusualPrefix, StringComparison.Ordinal) ? "changes" : "cooling";
        case "Fans":
          return "cooling";
        case "Drives":
          return "storage";
        case "Crashes":
          return item.Id.StartsWith("Disk errors", StringComparison.Ordinal) ? "storage" : "stability";
        case "Stability":
        case "Windows errors":
          return "stability";
        case "Power supply":
        case "Battery":
          return "power";
        case "Throttling":
          return "throttling";
        case "Updates":
        case "Performance":
        case CheckSources.HistoryArea:
          return "changes";
        default:
          return null;
      }
    }

    /// <summary>A check's points: 100 fine; to keep an eye on 80/70/60 and a problem 60/40/25 by low/medium/high confidence.</summary>
    public static int ItemPoints(HealthItem item) {
      switch (item.Verdict) {
        case HealthVerdict.Good:
          return 100;
        case HealthVerdict.Watch:
          return item.Confidence >= HealthConfidence.High ? 60 : item.Confidence == HealthConfidence.Medium ? 70 : 80;
        case HealthVerdict.Problem:
          return item.Confidence >= HealthConfidence.High ? 25 : item.Confidence == HealthConfidence.Medium ? 40 : 60;
        default:
          return -1;
      }
    }

    /// <summary>A part from its checks' points: 40 % the average, 60 % the lowest (all fine is 100).</summary>
    public static double PartScore(IReadOnlyList<int> points) {
      if (points.Count == 0)
        return double.NaN;
      double sum = 0;
      int min = 100;
      foreach (int p in points) {
        sum += p;
        min = Math.Min(min, p);
      }
      double mean = sum / points.Count;
      return min == 100 ? 100 : 0.4 * mean + 0.6 * min;
    }

    /// <summary>"In good shape" (90+), "Mostly good" (75+), "A few things to look at" (60+), else "Several things need attention".</summary>
    public static string LabelFor(int score) {
      if (score >= 90) return Tr("In good shape");
      if (score >= 75) return Tr("Mostly good");
      if (score >= 60) return Tr("A few things to look at");
      return Tr("Several things need attention");
    }

    private static string VerdictWord(HealthVerdict v) {
      switch (v) {
        case HealthVerdict.Good: return Tr("fine");
        case HealthVerdict.Watch: return Tr("to keep an eye on");
        case HealthVerdict.Problem: return Tr("a problem");
        default: return Tr("not enough data");
      }
    }

    /// <summary>
    /// The score from the checks (already one per issue), the cooling
    /// efficiency entries, and the days of readings the checks rest on.
    /// </summary>
    public static ReliabilitySection Compute(IReadOnlyList<HealthItem> items, IReadOnlyList<CoolingEfficiencyEntry>? efficiency,
      int dataDays) {
      ReliabilitySection section = new ReliabilitySection { DataDays = Math.Max(0, dataDays) };
      int measuredWeight = 0, measuredParts = 0;
      double weighted = 0;
      foreach ((string key, string name, int weight, string missing) in PartList) {
        List<int> points = new List<int>();
        List<HealthItem> counted = new List<HealthItem>();
        string? firstMissing = null;
        foreach (HealthItem item in items) {
          if (PartOf(item) != key)
            continue;
          int p = ItemPoints(item);
          if (p < 0) {
            firstMissing ??= item.Headline;
            continue;
          }
          points.Add(p);
          counted.Add(item);
        }
        ReliabilityPart part = new ReliabilityPart { Key = key, Name = name, Weight = weight };
        foreach (HealthItem item in counted)
          part.Basis.Add(item.Name + ": " + VerdictWord(item.Verdict));
        double score = PartScore(points);
        if (double.IsNaN(score)) {
          part.Explanation = TrF("Not measured: {0}", firstMissing ?? missing);
          section.NotMeasured.Add(name + ": " + LowerFirst(firstMissing ?? missing));
          section.Parts.Add(part);
          continue;
        }
        string explanation = Explain(counted);
        if (key == "cooling" && efficiency != null) {
          double sum = 0;
          int n = 0;
          List<string> names = new List<string>();
          foreach (CoolingEfficiencyEntry e in efficiency) {
            if (!e.Score.HasValue || e.Confidence == HealthConfidence.None)
              continue;
            sum += e.Score.Value;
            n++;
            names.Add(e.Kind + " " + e.Score.Value.ToString(C) + " (" + e.Rating + ")");
          }
          if (n > 0) {
            score = 0.75 * score + 0.25 * (sum / n);
            explanation += " " + TrF("Cooling efficiency {0} counts for a quarter.", string.Join(", ", names));
          }
        }
        part.Score = (int)Math.Round(score);
        part.Explanation = explanation;
        section.Parts.Add(part);
        measuredWeight += weight;
        measuredParts++;
        weighted += weight * score;
      }

      section.Limits.Add(Tr("The score sums up what was measured on this PC over time; it does not predict when a part will fail, " +
        "and never calls a part faulty."));
      section.Limits.Add(Tr("Parts without data count neither up nor down. Weights: cooling 25, stability 25, storage 20, power 10, " +
        "throttling 10, changes over time 10."));

      if (section.DataDays < MinDays || measuredParts < MinParts || measuredWeight < MinMeasuredWeight) {
        section.Score = null;
        section.Label = Tr("Not enough data yet");
        section.Confidence = HealthConfidence.None;
        double progress = 0.5 * Math.Min(1.0, section.DataDays / (double)MinDays) +
          0.5 * Math.Min(1.0, Math.Min(measuredParts / (double)MinParts, measuredWeight / (double)MinMeasuredWeight));
        section.ProgressPercent = Math.Min(99, (int)Math.Floor(progress * 100));
        List<string> needs = new List<string>();
        if (section.DataDays < MinDays)
          needs.Add(TrF("{0} of {1} days of readings", section.DataDays.ToString(C), MinDays.ToString(C)));
        if (measuredParts < MinParts || measuredWeight < MinMeasuredWeight)
          needs.Add(TrF("{0} of {1} measured", TrN(measuredParts, "{0} part", "{0} parts"), MinParts.ToString(C)));
        section.Summary = TrF("A score needs a week of readings and at least three measured parts: {0} so far. " +
          "Keep OHM Bench running; a stability test adds the stability part.", string.Join(", ", needs));
        return section;
      }
      int final = (int)Math.Round(weighted / measuredWeight);
      section.Score = final;
      section.Label = LabelFor(final);
      section.Confidence = section.DataDays >= 30 && measuredWeight >= 80 ? HealthConfidence.High
        : section.DataDays >= 14 && measuredWeight >= 60 ? HealthConfidence.Medium : HealthConfidence.Low;
      List<string> measured = new List<string>(), open = new List<string>();
      foreach (ReliabilityPart p in section.Parts)
        (p.Score.HasValue ? measured : open).Add(p.Name.ToLowerInvariant());
      section.Summary = open.Count > 0
        ? TrF("From {0} days of readings of {1}; {2} not measured.", section.DataDays.ToString(C), JoinAnd(measured), JoinAnd(open))
        : TrF("From {0} days of readings of {1}. Every part was measured.", section.DataDays.ToString(C), JoinAnd(measured));
      return section;
    }

    private static string Explain(List<HealthItem> counted) {
      int good = 0, watch = 0, problem = 0;
      List<string> concerns = new List<string>();
      foreach (HealthItem i in counted) {
        if (i.Verdict == HealthVerdict.Good) good++;
        else if (i.Verdict == HealthVerdict.Watch) { watch++; concerns.Add(i.Name); }
        else if (i.Verdict == HealthVerdict.Problem) { problem++; concerns.Add(i.Name); }
      }
      if (watch == 0 && problem == 0)
        return TrN(good, "1 check fine.", "All {0} checks fine.");
      List<string> parts = new List<string>();
      if (good > 0)
        parts.Add(TrF("{0} fine", good.ToString(C)));
      if (watch > 0)
        parts.Add(TrF("{0} to keep an eye on", watch.ToString(C)));
      if (problem > 0)
        parts.Add(TrN(problem, "{0} problem", "{0} problems"));
      return TrF("{0} ({1}).", string.Join(", ", parts), string.Join(", ", concerns));
    }

    private static string JoinAnd(List<string> words) {
      if (words.Count <= 1)
        return string.Join("", words);
      return string.Join(", ", words.GetRange(0, words.Count - 1)) + Tr(" and ") + words[words.Count - 1];
    }

    private static string LowerFirst(string text) {
      if (text.Length < 2 || !char.IsUpper(text[0]) || char.IsUpper(text[1]))
        return text;
      return char.ToLowerInvariant(text[0]) + text.Substring(1);
    }
  }
}
