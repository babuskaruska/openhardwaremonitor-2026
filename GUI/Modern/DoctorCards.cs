/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Doctor;
using OpenHardwareMonitor.Hardware.Reports;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>What the PC doctor's modules share: the lamp for a verdict and a finding drawn as sentence, chip and evidence.</summary>
  internal abstract class DoctorBlock : HealthBlock {

    protected static readonly CultureInfo Ui = CultureInfo.CurrentCulture;

    protected (string Lamp, Color Tint, bool Neutral) LampFor(HealthVerdict verdict, string good) {
      switch (verdict) {
        case HealthVerdict.Problem: return (Tr("Problem"), T.Hot, false);
        case HealthVerdict.Watch: return (Tr("Watch"), T.Warm, false);
        case HealthVerdict.Good: return (good, T.Signal, false);
        default: return (Tr("No verdict"), T.TextTertiary, true);
      }
    }

    protected Color LampColor(HealthVerdict verdict) {
      return verdict == HealthVerdict.Problem ? T.Hot : verdict == HealthVerdict.Watch ? T.Warm
        : verdict == HealthVerdict.Good ? T.Signal : T.TextTertiary;
    }

    protected static string ConfidenceText(HealthConfidence c) {
      switch (c) {
        case HealthConfidence.High: return Tr("high confidence");
        case HealthConfidence.Medium: return Tr("medium confidence");
        case HealthConfidence.Low: return Tr("low confidence");
        default: return "";
      }
    }

    /// <summary>A finding: lamp and headline, then a caption with its confidence; returns the height.</summary>
    protected int Finding(Graphics? g, HealthItem item, int x, int y, int width) {
      int top = y;
      y += Lamped(g, item.Headline, LampColor(item.Verdict), x, y, width,
        item.Verdict >= HealthVerdict.Watch ? T.Text : T.TextSecondary);
      string confidence = ConfidenceText(item.Confidence);
      // A headline that names its confidence ("… (medium confidence).") needs no caption repeating it.
      if (confidence.Length > 0 && item.Headline.IndexOf(confidence + ")", StringComparison.Ordinal) < 0) {
        y += S(3);
        if (g != null)
          Write(g, Theme.Caption(confidence), CaptionFont!, new Rectangle(x + S(16), y, width - S(16), CaptionFont!.Height),
            T.TextTertiary);
        y += CaptionFont!.Height;
      }
      return y - top;
    }

    /// <summary>The limits sentence at the foot of a module.</summary>
    protected int Limits(Graphics? g, string text, int x, int y, int width) {
      if (text.Length == 0)
        return 0;
      return Paragraph(g, text, BodyFont!, x, y, width, T.TextTertiary);
    }

    /// <summary>A caption over a section of a module.</summary>
    protected int Section(Graphics? g, string caption, int x, int y, int width) {
      if (g != null)
        Write(g, Theme.Caption(caption), CaptionFont!, new Rectangle(x, y, width, CaptionFont!.Height), T.TextTertiary);
      return CaptionFont!.Height + S(6);
    }

    protected static string Signature(IEnumerable<HealthItem> items) {
      StringBuilder b = new StringBuilder();
      foreach (HealthItem i in items)
        b.Append(i.Verdict).Append('|').Append(i.Headline).Append('|').Append(i.Confidence).Append('|').Append(i.Evidence.Count).Append(';');
      return b.ToString();
    }
  }

  /// <summary>"Crashes and restarts": the count, what they share, and the list with what the PC was doing before each.</summary>
  internal sealed class CrashCard : DoctorBlock {

    private CrashAnalysis? analysis;
    private string? signature;
    private const int MaxRows = 8;

    public void Bind(CrashAnalysis value) {
      analysis = value;
      AccessibleName = Tr("Crashes and restarts");
      AccessibleDescription = value.Headline;
      StringBuilder b = new StringBuilder(Signature(value.Findings));
      foreach (CrashIncident i in value.Incidents)
        b.Append(i.TimeUtc.Ticks).Append(i.Title).Append(i.Context.Summary);
      string next = b.ToString();
      if (next == signature)
        return;
      signature = next;
      Changed();
    }

    protected override int Render(Graphics? g, int width) {
      EnsureFonts();
      CrashAnalysis? a = analysis;
      if (a == null)
        return S(60);
      if (g != null)
        Frame(g);
      int pad = S(Theme.ModulePadding);
      int inner = Math.Max(S(200), width - 2 * pad);
      (string lamp, Color tint, bool neutral) = LampFor(a.Verdict, Tr("None"));
      int y = Header(g, width, "CRS", Tr("Crashes and restarts"),
        TrN(a.Days, "Last {0} days, from the Windows logs", "Last {0} days, from the Windows logs"), lamp, tint, neutral) + S(16);

      bool twoColumns = inner >= S(760);
      int left = twoColumns ? Math.Max(S(300), Math.Min(S(420), (int)(inner * 0.38))) : inner;
      int gap = S(32);
      int top = y;
      int leftBottom = y;
      leftBottom += Hero(g, pad, leftBottom, left, a.Restarts.ToString(Ui), "", TrN(a.Restarts, "unexpected restart", "unexpected restarts"),
        a.Restarts > 0 ? T.Text : T.TextSecondary) + S(10);
      List<string> counts = new List<string>();
      if (a.StopErrors > 0) counts.Add(TrN(a.StopErrors, "{0} blue screen", "{0} blue screens"));
      if (a.DisplayResets > 0) counts.Add(TrN(a.DisplayResets, "{0} display driver reset", "{0} display driver resets"));
      if (a.DiskErrors > 0) counts.Add(TrN(a.DiskErrors, "{0} disk error", "{0} disk errors"));
      if (counts.Count > 0)
        leftBottom += Paragraph(g, string.Join(" · ", counts), BodyFont!, pad, leftBottom, left, T.TextSecondary) + S(12);
      foreach (HealthItem item in a.Findings) {
        if (item.Verdict == HealthVerdict.Good && a.Findings.Count > 1 && item != a.Findings[0])
          continue;
        leftBottom += Finding(g, item, pad, leftBottom, left) + S(10);
      }

      int listX = twoColumns ? pad + left + gap : pad;
      int listWidth = twoColumns ? inner - left - gap : inner;
      int listY = twoColumns ? top : leftBottom + S(8);
      listY += Section(g, a.Incidents.Count > 0 ? Tr("Events, newest first") : Tr("Events"), listX, listY, listWidth);
      if (a.Incidents.Count == 0) {
        listY += Paragraph(g, a.Problem ?? Tr("Nothing in the Windows logs for this period."), BodyFont!, listX, listY, listWidth,
          T.TextSecondary) + S(6);
      }
      for (int i = 0; i < a.Incidents.Count && i < MaxRows; i++)
        listY += Row(g, a.Incidents[i], listX, listY, listWidth);
      if (a.Incidents.Count > MaxRows) {
        listY += S(6);
        listY += Paragraph(g, TrN(a.Incidents.Count - MaxRows, "and {0} older", "and {0} older"), BodyFont!, listX, listY, listWidth,
          T.TextTertiary);
      }
      y = Math.Max(leftBottom, listY) + S(12);
      string limits = a.Findings.Count > 0 ? a.Findings[0].Limits : "";
      y += Limits(g, limits, pad, y, inner);
      return y + pad;
    }

    private int Row(Graphics? g, CrashIncident incident, int x, int y, int width) {
      int top = y;
      int timeWidth = Measure("00 Mmm 00:00", ValueFont!).Width + S(16);
      y += S(7);
      string when = incident.TimeUtc.ToLocalTime().ToString("d MMM HH:mm", Ui);
      bool restart = incident.Kind == CrashEventKind.StopError || incident.Kind == CrashEventKind.UnexpectedRestart;
      if (g != null) {
        Rule(g, top, x, x + width);
        Write(g, when, ValueFont!, new Rectangle(x, y, timeWidth, ValueFont!.Height), T.TextSecondary);
        Color dot = restart && !incident.PowerButton ? T.Warm : T.TextTertiary;
        g.FillRectangle(PaintCache.Brush(dot), x + timeWidth, y + (RowFont!.Height - S(6)) / 2 + S(1), S(6), S(6));
        Write(g, incident.Title, RowFont, new Rectangle(x + timeWidth + S(14), y, width - timeWidth - S(14), RowFont.Height), T.Text);
      }
      y += RowFont!.Height + S(2);
      string detail = incident.Context.Summary;
      if (incident.Context.App != null)
        detail += " · " + TrF("{0} in front", incident.Context.App);
      y += Paragraph(g, detail, BodyFont!, x + timeWidth + S(14), y, width - timeWidth - S(14), T.TextTertiary);
      return y - top + S(7);
    }
  }

  /// <summary>"Power supply": the supply's own telemetry, or the motherboard's rails as approximate readings.</summary>
  internal sealed class PowerSupplyCard : DoctorBlock {

    private PsuAnalysis? analysis;
    private string? signature;

    public void Bind(PsuAnalysis value) {
      analysis = value;
      AccessibleName = Tr("Power supply");
      AccessibleDescription = value.Finding.Headline;
      StringBuilder b = new StringBuilder(Signature(value.Findings));
      PsuTelemetry? t = value.Telemetry;
      if (t != null)
        b.Append(Math.Round(t.OutputWatts ?? -1)).Append(Math.Round(t.Efficiency ?? -1)).Append(Math.Round(t.Temperature ?? -1));
      foreach (PsuRail r in value.Rails)
        b.Append(r.Name).Append(Math.Round(r.Volts ?? -1, 2));
      string next = b.ToString();
      if (next == signature)
        return;
      signature = next;
      Changed();
    }

    protected override int Render(Graphics? g, int width) {
      EnsureFonts();
      PsuAnalysis? a = analysis;
      if (a == null)
        return S(60);
      if (g != null)
        Frame(g);
      int pad = S(Theme.ModulePadding);
      int inner = Math.Max(S(200), width - 2 * pad);
      HealthItem finding = a.Finding;
      PsuTelemetry? t = a.Telemetry;
      (string lamp, Color tint, bool neutral) = t == null && finding.Verdict == HealthVerdict.NotEnoughData
        ? (a.Rails.Count > 0 ? Tr("Approximate") : Tr("No telemetry"), T.TextTertiary, true) : LampFor(finding.Verdict, Tr("Normal"));
      string subtitle = t != null ? (t.RatedWatts.HasValue ? TrF("{0}, rated {1} W", t.Name, t.RatedWatts.Value.ToString("0", Ui)) : t.Name)
        : a.Rails.Count > 0 ? Tr("No telemetry: motherboard rails, approximate") : Tr("No telemetry");
      int y = Header(g, width, "PSU", Tr("Power supply"), subtitle, lamp, tint, neutral) + S(16);

      bool twoColumns = inner >= S(700);
      int left = twoColumns ? Math.Max(S(280), Math.Min(S(400), (int)(inner * 0.4))) : inner;
      int gap = S(32);
      int top = y;
      int leftBottom = y;
      if (t != null && t.OutputWatts.HasValue) {
        string caption = Tr("output") + (t.LoadPercent.HasValue ? " · " + TrF("{0} % of rating", t.LoadPercent.Value.ToString("0", Ui)) : "");
        leftBottom += Hero(g, pad, leftBottom, left, t.OutputWatts.Value.ToString("0", Ui), "W", caption, T.Text) + S(12);
      } else if (a.Rails.Count > 0 && a.Rails[0].Volts.HasValue) {
        PsuRail r = a.Rails.Find(x => x.Name == "+12V") ?? a.Rails[0];
        leftBottom += Hero(g, pad, leftBottom, left, r.Volts!.Value.ToString("0.00", Ui), "V",
          TrF("{0} rail", r.Name) + (r.Approximate ? " · " + Tr("approximate") : ""), r.WithinTolerance ? T.Text : T.Warm) + S(12);
      }
      leftBottom += Finding(g, finding, pad, leftBottom, left) + S(10);

      int fx = twoColumns ? pad + left + gap : pad;
      int fw = twoColumns ? inner - left - gap : inner;
      int fy = twoColumns ? top : leftBottom + S(6);
      if (t != null) {
        fy += Section(g, Tr("Telemetry"), fx, fy, fw);
        if (t.InputWatts.HasValue)
          fy += Fact(g, fx, fy, fw, Tr("Input"), t.InputWatts.Value.ToString("0", Ui) + " W", T.Text, rule: false);
        if (t.Efficiency.HasValue)
          fy += Fact(g, fx, fy, fw, Tr("Efficiency") + (t.EfficiencyReported ? "" : " " + Tr("(output ÷ input)")),
            t.Efficiency.Value.ToString("0.0", Ui) + " %", T.Text, (t.Efficiency.Value - 50) / 50, T.Signal);
        if (t.LoadPercent.HasValue)
          fy += Fact(g, fx, fy, fw, Tr("Load of rating"), t.LoadPercent.Value.ToString("0", Ui) + " %", T.Text, t.LoadPercent.Value / 100,
            t.LoadPercent.Value >= PsuThresholds.HighLoadPercent ? T.Warm : T.Signal);
        if (t.Temperature.HasValue)
          fy += Fact(g, fx, fy, fw, Tr("Temperature") + (t.TemperatureName != null ? " (" + t.TemperatureName + ")" : ""),
            t.Temperature.Value.ToString("0", Ui) + " °C", T.Text);
        if (t.FanRpm.HasValue)
          fy += Fact(g, fx, fy, fw, Tr("Fan"), t.FanRpm.Value < 1 ? Tr("stopped") : t.FanRpm.Value.ToString("#,0", Ui) + " rpm", T.Text);
        fy += S(10);
      }
      if (a.Rails.Count > 0) {
        fy += Section(g, t != null && a.Rails == t.Rails ? Tr("Rails, reported by the power supply")
          : TrF("Rails from {0}, approximate", a.Rails[0].Source), fx, fy, fw);
        bool first = true;
        foreach (PsuRail r in a.Rails) {
          if (!r.Volts.HasValue)
            continue;
          string value = r.Volts.Value.ToString("0.00", Ui) + " V";
          string label = r.Name + "  " + Signed(r.DeviationPercent) + " %" + (r.Watts.HasValue ? " · " + r.Watts.Value.ToString("0", Ui) + " W" : "");
          // The meter shows the deviation against the ATX ±5 % range: full is the edge.
          fy += Fact(g, fx, fy, fw, label, value, r.WithinTolerance ? T.Text : T.Warm,
            Math.Min(1, Math.Abs(r.DeviationPercent) / PsuMath.AtxTolerancePercent), r.WithinTolerance ? T.TextTertiary : T.Warm, rule: !first);
          first = false;
        }
        fy += S(10);
      }
      foreach (PsuAnomaly an in a.Anomalies)
        if (finding.Headline != an.Sentence)
          fy += Lamped(g, an.Sentence, T.Warm, fx, fy, fw, T.TextSecondary) + S(6);
      y = Math.Max(leftBottom, fy) + S(8);
      y += Limits(g, finding.Limits, pad, y, inner);
      return y + pad;
    }

    private static string Signed(double v) => double.IsNaN(v) ? "" : (v >= 0 ? "+" : "−") + Math.Abs(v).ToString("0.0", Ui);
  }

  /// <summary>"BIOS and drivers": each recent change with temperatures, power and scores before and after.</summary>
  internal sealed class VersionChangeCard : DoctorBlock {

    private IReadOnlyList<BeforeAfterResult> results = Array.Empty<BeforeAfterResult>();
    private string? signature;

    public void Bind(IReadOnlyList<BeforeAfterResult> value) {
      results = value;
      AccessibleName = Tr("BIOS and drivers");
      AccessibleDescription = value.Count > 0 ? value[0].Headline : Tr("No change seen yet.");
      List<HealthItem> items = new List<HealthItem>();
      foreach (BeforeAfterResult r in value)
        items.Add(r.Item);
      string next = Signature(items);
      if (next == signature)
        return;
      signature = next;
      Changed();
    }

    protected override int Render(Graphics? g, int width) {
      EnsureFonts();
      if (g != null)
        Frame(g);
      int pad = S(Theme.ModulePadding);
      int inner = Math.Max(S(200), width - 2 * pad);
      HealthVerdict worst = HealthVerdict.NotEnoughData;
      foreach (BeforeAfterResult r in results)
        if (r.Item.Verdict > worst)
          worst = r.Item.Verdict;
      (string lamp, Color tint, bool neutral) = results.Count == 0 ? (Tr("No change"), T.TextTertiary, true) : LampFor(worst, Tr("No regression"));
      int y = Header(g, width, "UPD", Tr("BIOS and drivers"), Tr("Before and after an update, at the same load"), lamp, tint, neutral) + S(16);
      if (results.Count == 0) {
        y += Paragraph(g, Tr("No BIOS or graphics driver change seen yet. OHM Bench notes the versions at every start; after an update, " +
          "it compares temperatures and power at the same load, and benchmark scores, with before."), BodyFont!, pad, y, inner, T.TextSecondary);
        return y + pad;
      }
      for (int i = 0; i < results.Count; i++) {
        BeforeAfterResult r = results[i];
        if (i > 0) {
          y += S(10);
          if (g != null)
            Rule(g, y, pad, pad + inner);
          y += S(14);
        }
        string title = r.Change.Kind == VersionKind.Bios ? TrF("BIOS {0} → {1}", r.Change.From, r.Change.To)
          : TrF("{0} driver {1} → {2}", r.Change.Component, r.Change.From, r.Change.To);
        if (g != null)
          Write(g, title, TitleFont!, new Rectangle(pad, y, inner, TitleFont!.Height), T.Text);
        y += TitleFont!.Height + S(6);
        y += Finding(g, r.Item, pad, y, inner) + S(8);
        bool firstRow = true;
        foreach (BeforeAfterMetric m in r.Metrics) {
          string format = m.Unit == "ns" || m.Unit == "GB/s" ? "0.0" : m.Relative ? "#,0" : "0.0";
          string unit = m.Unit.Length > 0 ? " " + m.Unit : "";
          string change = m.Relative ? Signed(m.DeltaPercent) + " %" : Signed(m.Delta) + unit;
          string value = m.Before.ToString(format, Ui) + " → " + m.After.ToString(format, Ui) + unit + "   " + change;
          Color color = !m.Significant ? T.TextTertiary : m.Worse ? T.Warm : T.Signal;
          y += Fact(g, pad, y, inner, m.Name + (m.Significant ? "" : " " + Tr("(within the noise)")), value, color, rule: !firstRow);
          firstRow = false;
        }
        y += S(4);
      }
      y += S(8);
      y += Limits(g, results[0].Item.Limits, pad, y, inner);
      return y + pad;
    }

    private static string Signed(double v) => double.IsNaN(v) ? "" : (v >= 0 ? "+" : "−") + Math.Abs(v).ToString("0.0", Ui);
  }
}
