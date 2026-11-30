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
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Reports;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The long-term reliability score: the number (or "Not enough data yet"
  /// with progress), what it rests on, each part with its weight, score and
  /// reason, and what was not measured. On the Health page above the
  /// modules and in the Check my PC result.
  /// </summary>
  internal sealed class ReliabilityBlock : DoctorBlock {

    private ReliabilitySection? section;
    private string? signature;
    private bool waiting = true;

    /// <summary>Shows "Working it out…" until the first score arrives.</summary>
    public void Bind(ReliabilitySection? value) {
      section = value;
      waiting = value == null;
      AccessibleName = Tr("Reliability score");
      AccessibleDescription = value == null ? Tr("Working it out") : value.ShortText + ". " + value.Summary;
      StringBuilder b = new StringBuilder();
      if (value != null) {
        b.Append(value.Score).Append('|').Append(value.Label).Append('|').Append(value.Summary).Append('|').Append(value.ProgressPercent);
        foreach (ReliabilityPart p in value.Parts)
          b.Append(p.Key).Append(p.Score).Append(p.Explanation);
      }
      string next = b.ToString();
      if (next == signature)
        return;
      signature = next;
      Changed();
    }

    private Color ScoreColor(int score) => score >= 75 ? T.Signal : score >= 55 ? T.Warm : T.Hot;

    protected override int Render(Graphics? g, int width) {
      EnsureFonts();
      if (g != null)
        Frame(g);
      int pad = S(Theme.ModulePadding);
      int inner = Math.Max(S(200), width - 2 * pad);
      ReliabilitySection? s = section;
      (string lamp, Color tint, bool neutral) = s == null || !s.Score.HasValue
        ? (s == null ? Tr("Working") : Tr("Learning"), T.TextTertiary, true)
        : (s.Label, ScoreColor(s.Score.Value), false);
      string subtitle = s != null && s.DataDays > 0
        ? TrN(s.DataDays, "Long term · {0} day of readings", "Long term · {0} days of readings")
        : Tr("Long term · from what this PC measured");
      int y = Header(g, width, "PC", Tr("Reliability score"), subtitle, lamp, tint, neutral) + S(16);
      if (s == null) {
        y += Paragraph(g, waiting ? Tr("Working out the score from cooling, drives, stability, power and throttling…") : "",
          BodyFont!, pad, y, inner, T.TextSecondary);
        return y + pad;
      }

      bool twoColumns = inner >= S(640);
      int left = twoColumns ? Math.Max(S(220), Math.Min(S(300), (int)(inner * 0.34))) : inner;
      int gap = S(32);
      int top = y;
      int ly = y;
      if (s.Score.HasValue) {
        ly += Hero(g, pad, ly, left, s.Score.Value.ToString(Ui), "/ 100",
          s.Label + (ConfidenceText(s.Confidence).Length > 0 ? " · " + ConfidenceText(s.Confidence) : ""), T.Text) + S(10);
        if (g != null)
          Meter(g, new Rectangle(pad, ly, Math.Min(left, S(220)), S(10)), s.Score.Value / 100.0, 20, ScoreColor(s.Score.Value));
        ly += S(10) + S(12);
      } else {
        ly += Hero(g, pad, ly, left, "—", "", Tr("Not enough data yet"), T.TextTertiary) + S(10);
        double progress = (s.ProgressPercent ?? 0) / 100.0;
        if (g != null)
          Meter(g, new Rectangle(pad, ly, Math.Min(left, S(220)), S(10)), progress, 20, T.Accent);
        ly += S(10) + S(6);
        if (g != null)
          Write(g, Theme.Caption(TrF("{0} % of the way", (s.ProgressPercent ?? 0).ToString(Ui))), CaptionFont!,
            new Rectangle(pad, ly, left, CaptionFont!.Height), T.TextTertiary);
        ly += CaptionFont!.Height + S(10);
      }
      ly += Paragraph(g, s.Summary, BodyFont!, pad, ly, left, T.TextSecondary) + S(8);

      int fx = twoColumns ? pad + left + gap : pad;
      int fw = twoColumns ? inner - left - gap : inner;
      int fy = twoColumns ? top : ly + S(6);
      fy += Section(g, Tr("Parts · weight · score"), fx, fy, fw);
      bool first = true;
      foreach (ReliabilityPart p in s.Parts) {
        string label = p.Name + "  ·  " + p.Weight.ToString(Ui);
        string value = p.Score.HasValue ? p.Score.Value.ToString(Ui) : "—";
        fy += Fact(g, fx, fy, fw, label, value, p.Score.HasValue ? T.Text : T.TextTertiary,
          p.Score.HasValue ? p.Score.Value / 100.0 : 0, p.Score.HasValue ? ScoreColor(p.Score.Value) : T.TextTertiary, rule: !first);
        first = false;
        int indent = S(0);
        fy += Paragraph(g, p.Explanation, BodyFont!, fx + indent, fy - S(4), fw - indent,
          p.Score.HasValue ? T.TextSecondary : T.TextTertiary) + S(4);
      }
      y = Math.Max(ly, fy) + S(8);
      if (s.Limits.Count > 0)
        y += Limits(g, s.Limits[0], pad, y, inner);
      return y + pad;
    }
  }

  /// <summary>
  /// Fan wear on the Health page: per fan, the speed at the same setting
  /// weeks ago against now, and stops while the setting asked it to turn;
  /// fans still learning are one line with progress.
  /// </summary>
  internal sealed class FanWearCard : DoctorBlock {

    private FanWearReport? report;
    private string? signature;

    public void Bind(FanWearReport value) {
      report = value;
      AccessibleName = Tr("Fan wear");
      List<HealthItem> items = value.Items();
      AccessibleDescription = items.Count > 0 ? items[0].Headline : Tr("No fans recorded.");
      string next = Signature(items);
      if (next == signature)
        return;
      signature = next;
      Changed();
    }

    protected override int Render(Graphics? g, int width) {
      EnsureFonts();
      FanWearReport? r = report;
      if (r == null)
        return S(60);
      if (g != null)
        Frame(g);
      int pad = S(Theme.ModulePadding);
      int inner = Math.Max(S(200), width - 2 * pad);
      List<HealthItem> items = r.Items();
      int concerns = items.FindAll(i => i.Verdict >= HealthVerdict.Watch).Count;
      int judged = items.FindAll(i => i.Verdict != HealthVerdict.NotEnoughData).Count;
      (string lamp, Color tint, bool neutral) = concerns > 0 ? (TrN(concerns, "{0} to watch", "{0} to watch"), T.Warm, false)
        : judged > 0 ? (Tr("Steady"), T.Signal, false) : (Tr("Learning"), T.TextTertiary, true);
      int fans = r.Fans.Count;
      string subtitle = fans == 0 ? Tr("No fan speeds recorded")
        : TrN(fans, "Speed at the same setting, over weeks · {0} fan", "Speed at the same setting, over weeks · {0} fans");
      int y = Header(g, width, "FAN", Tr("Fan wear"), subtitle, lamp, tint, neutral) + S(16);
      if (items.Count == 0) {
        string text = r.Limits.Count > 0 ? r.Limits[0] : Tr("No fan speeds are recorded in the long sensor history.");
        y += Paragraph(g, text, BodyFont!, pad, y, inner, T.TextSecondary);
        return y + pad;
      }
      bool firstItem = true;
      foreach (HealthItem item in items) {
        if (!firstItem && g != null)
          Rule(g, y - S(6), pad, pad + inner);
        firstItem = false;
        y += Finding(g, item, pad, y, inner) + S(4);
        // The numbers behind it: at most two lines, in the tertiary colour.
        for (int i = 0; i < item.Evidence.Count && i < 2; i++)
          y += Paragraph(g, item.Evidence[i], BodyFont!, pad + S(16), y, inner - S(16), T.TextTertiary) + S(2);
        if (item.Verdict == HealthVerdict.NotEnoughData) {
          FanWearFinding? best = null;
          foreach (FanWearFinding f in r.Fans)
            if (f.Kind == FanWearKind.NotEnoughData && (best == null || f.DaysSoFar > best.DaysSoFar))
              best = f;
          if (best != null && best.DaysSoFar > 0) {
            y += S(6);
            if (g != null)
              Meter(g, new Rectangle(pad + S(16), y, Math.Min(S(220), inner - S(16)), S(8)),
                Math.Min(1, best.DaysSoFar / best.DaysNeeded), 21, T.Accent);
            y += S(8);
          }
        }
        y += S(14);
      }
      string limits = "";
      foreach (HealthItem item in items)
        if (item.Verdict >= HealthVerdict.Watch && item.Limits.Length > 0) {
          limits = item.Limits;
          break;
        }
      if (limits.Length == 0)
        limits = Tr("Only the speed is measured, not noise or vibration. Dust on the blades or a clogged filter also lowers the speed.");
      y += Limits(g, limits, pad, y, inner);
      return y + pad;
    }
  }
}
