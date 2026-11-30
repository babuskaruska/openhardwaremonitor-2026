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
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>One part's cooling efficiency score in the PC health report.</summary>
  public sealed class CoolingEfficiencyEntry {
    public string Name { get; set; } = "";
    /// <summary>CPU, GPU, SSD or VRM.</summary>
    public string Kind { get; set; } = "";
    /// <summary>0–100, or null while learning.</summary>
    public int? Score { get; set; }
    /// <summary>Excellent, Good, Fair, Weak, or Learning.</summary>
    public string Rating { get; set; } = "";
    public HealthConfidence Confidence { get; set; }
    public string Headline { get; set; } = "";
    public string Basis { get; set; } = "";
    public List<string> Evidence { get; set; } = new List<string>();
    public List<string> Improvements { get; set; } = new List<string>();
    /// <summary>Learning progress, 0–100, while there is no score.</summary>
    public double? ProgressPercent { get; set; }
  }

  /// <summary>
  /// The report's "Cooling efficiency" section: how well each part is cooled
  /// for its class, from <see cref="CoolingEfficiency"/>. Kept apart from the
  /// rest of the report so older reports (without it) keep their bytes.
  /// </summary>
  public static class CoolingEfficiencySection {

    /// <summary>The entries for a report, or null when cooling health is off or has no scored part.</summary>
    public static List<CoolingEfficiencyEntry>? Build(CoolingReport? cooling) {
      if (cooling == null || !cooling.Enabled)
        return null;
      List<CoolingEfficiencyEntry> list = new List<CoolingEfficiencyEntry>();
      foreach (CoolingEfficiencyScore s in CoolingEfficiency.Evaluate(cooling)) {
        CoolingEfficiencyEntry e = new CoolingEfficiencyEntry {
          Name = s.ComponentName,
          Kind = KindCode(s.Kind),
          Score = s.Ready ? s.Score : null,
          Rating = s.Ready ? s.Word : Tr("Learning"),
          Confidence = !s.Ready ? HealthConfidence.None
            : s.Confidence == EfficiencyConfidence.High ? HealthConfidence.High
            : s.Confidence == EfficiencyConfidence.Medium ? HealthConfidence.Medium
            : HealthConfidence.Low,
          Headline = s.Ready ? s.Headline : s.ProgressText,
          Basis = s.Basis,
          ProgressPercent = s.Ready ? null : Math.Round(s.Progress * 100)
        };
        e.Evidence.AddRange(s.Evidence);
        if (s.Ready && s.ConfidenceReason.Length > 0)
          e.Evidence.Add(s.ConfidenceReason);
        e.Improvements.AddRange(s.Improvements);
        list.Add(e);
      }
      return list.Count > 0 ? list : null;
    }

    internal static string KindCode(CoolingComponentKind kind) {
      switch (kind) {
        case CoolingComponentKind.Cpu: return "CPU";
        case CoolingComponentKind.Gpu: return "GPU";
        case CoolingComponentKind.Drive: return "SSD";
        case CoolingComponentKind.Vrm: return "VRM";
        case CoolingComponentKind.Chipset: return "PCH";
        default: return "RAM";
      }
    }

    private static string RatingClass(CoolingEfficiencyEntry e) {
      if (e.Score == null)
        return "none";
      return e.Score >= 65 ? "good" : e.Score >= 45 ? "watch" : "bad";
    }

    /// <summary>Appends the HTML section; nothing when there are no entries.</summary>
    public static void AppendHtml(StringBuilder sb, List<CoolingEfficiencyEntry>? entries) {
      if (entries == null || entries.Count == 0)
        return;
      CultureInfo c = CultureInfo.InvariantCulture;
      string E(string? s) => ReportHtml.E(s);
      string T(string s) => ReportHtml.T(s);
      sb.Append("<section class=\"card\"><h2>").Append(T(Tr("Cooling efficiency"))).Append("</h2><p class=\"caption\" style=\"margin:0 0 8px\">")
        .Append(T(Tr("How well each part is cooled for its class: how far it runs above room temperature per watt under " +
          "load, against rough typical ranges from cooler and graphics card reviews. A guide, not a lab measurement."))).Append("</p>");
      foreach (CoolingEfficiencyEntry e in entries) {
        sb.Append("<div class=\"").Append(RatingClass(e)).Append("\" style=\"padding:10px 0;border-top:1px solid var(--border)\">");
        sb.Append("<div><span class=\"lamp\"></span><span class=\"chip\">").Append(E(e.Kind)).Append("</span> <strong>")
          .Append(E(e.Name)).Append("</strong> ");
        if (e.Score.HasValue)
          sb.Append("<strong>").Append(e.Score.Value.ToString(c)).Append("</strong> · ").Append(E(e.Rating))
            .Append(" <span class=\"chip\">").Append(E(HealthReport.ConfidenceText(e.Confidence))).Append("</span>");
        else
          sb.Append("<span class=\"chip\">")
            .Append(e.ProgressPercent.HasValue ? ReportHtml.F(Tr("Learning {0} %"), e.ProgressPercent.Value.ToString("0", c)) : T(Tr("Learning")))
            .Append("</span>");
        sb.Append("</div><p style=\"margin:4px 0 0\">").Append(E(e.Headline)).Append("</p>");
        if (e.Evidence.Count > 0) {
          sb.Append("<ul class=\"small\">");
          foreach (string line in e.Evidence)
            sb.Append("<li>").Append(E(line)).Append("</li>");
          sb.Append("</ul>");
        }
        if (e.Improvements.Count > 0 && e.Score.HasValue)
          sb.Append("<p class=\"small\" style=\"margin:4px 0 0\">").Append(ReportHtml.F(Tr("To improve: {0}"), string.Join(" ", e.Improvements))).Append("</p>");
        if (e.Basis.Length > 0)
          sb.Append("<p class=\"caption\" style=\"margin:4px 0 0\">").Append(ReportHtml.F(Tr("Basis: {0}"), e.Basis)).Append("</p>");
        sb.Append("</div>");
      }
      sb.Append("</section>\n");
    }
  }
}
