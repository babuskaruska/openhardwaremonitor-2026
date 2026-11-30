/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The cooling efficiency score on a Health module: a small badge in the
  /// header ("EFFICIENCY 82 · GOOD", or the learning progress), and in
  /// Details the score with its evidence, confidence, basis and what would
  /// improve it. Clicking the badge opens Details.
  /// </summary>
  internal sealed partial class HealthCard {

    private const int EfficiencySegments = 5;

    private CoolingEfficiencyScore? efficiency;
    private Rectangle badgeBounds;

    /// <summary>The score shown, for tests and renders.</summary>
    internal CoolingEfficiencyScore? Efficiency {
      get { return efficiency; }
    }

    private void BindEfficiency(ComponentHealth c, CoolingReport owner) {
      efficiency = owner.Enabled ? CoolingEfficiency.Evaluate(c, owner.AmbientKnown) : null;
    }

    private void AppendEfficiencySignature(System.Text.StringBuilder b) {
      if (efficiency == null)
        return;
      b.Append("|eff:").Append(efficiency.Ready).Append(efficiency.Score).Append(':')
        .Append(Math.Round(efficiency.Progress * 100)).Append(':').Append(efficiency.Confidence).Append(':')
        .Append(efficiency.Evidence.Count > 0 ? efficiency.Evidence[0] : "");
    }

    private string BadgeText() {
      CoolingEfficiencyScore e = efficiency!;
      return e.Ready
        ? Tr("EFFICIENCY") + "  " + e.Score.ToString(CultureInfo.CurrentCulture) + "  ·  " + Theme.Caption(e.Word)
        : Tr("EFFICIENCY") + "  ·  " + TrF("LEARNING {0} %", Math.Round(e.Progress * 100).ToString(CultureInfo.CurrentCulture));
    }

    /// <summary>Draws the badge with its right edge at <paramref name="right"/>; returns its left edge (right when not drawn).</summary>
    private int DrawEfficiencyBadge(Graphics g, int right, int top, int height, int minLeft) {
      badgeBounds = Rectangle.Empty;
      if (efficiency == null)
        return right;
      string text = BadgeText();
      Size size = Measure(text, lampFont!);
      int meter = S(5) * EfficiencySegments + S(2) * (EfficiencySegments - 1);
      int width = S(9) + meter + S(8) + size.Width + S(9);
      int left = right - width;
      if (left < minLeft)
        return right;
      Rectangle chip = new Rectangle(left, top, width, height);
      using (GraphicsPath path = Theme.RoundedRect(chip, S(Theme.RadiusSmall)))
        g.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, S(1))), path);
      // A five-segment meter in ink: a reading, not a state, so no state colour
      // beside the verdict lamp.
      int lit = efficiency.Ready ? (int)Math.Ceiling(efficiency.Score / (100.0 / EfficiencySegments))
        : (int)Math.Floor(efficiency.Progress * EfficiencySegments);
      int segmentHeight = S(8);
      int x = chip.Left + S(9), y = chip.Top + (chip.Height - segmentHeight) / 2;
      for (int i = 0; i < EfficiencySegments; i++) {
        Color color = i < lit ? (efficiency.Ready ? theme.TextSecondary : theme.TextTertiary) : theme.SurfaceSunken;
        g.FillRectangle(PaintCache.Brush(color), x, y, S(5), segmentHeight);
        x += S(5) + S(2);
      }
      TextRenderer.DrawText(g, text, lampFont, new Point(chip.Left + S(9) + meter + S(8),
        chip.Top + (chip.Height - size.Height) / 2), efficiency.Ready ? theme.TextSecondary : theme.TextTertiary, Flags);
      badgeBounds = chip;
      return left;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      Cursor want = !badgeBounds.IsEmpty && badgeBounds.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
      if (Cursor != want)
        Cursor = want;
    }

    protected override void OnMouseClick(MouseEventArgs e) {
      base.OnMouseClick(e);
      if (e.Button == MouseButtons.Left && !badgeBounds.IsEmpty && badgeBounds.Contains(e.Location))
        Expanded = !Expanded;
    }

    /// <summary>The efficiency part of Details: measures (g null) or draws from <paramref name="top"/>; returns its height.</summary>
    private int RenderEfficiency(Graphics? g, int left, int top, int width) {
      if (efficiency == null)
        return 0;
      CoolingEfficiencyScore e = efficiency;
      int y = top;
      if (g != null)
        Rule(g, y, left, left + width);
      y += S(14);
      if (g != null)
        Write(g, Tr("COOLING EFFICIENCY"), captionFont!, new Rectangle(left, y, width, captionFont!.Height), theme.TextSecondary);
      y += captionFont!.Height + S(8);

      string head = e.Ready
        ? e.Score.ToString(CultureInfo.CurrentCulture) + "  " + e.Word + "  ·  " + CoolingEfficiency.ConfidenceWord(e.Confidence)
        : Tr("Learning") + "  ·  " + Math.Round(e.Progress * 100).ToString(CultureInfo.CurrentCulture) + " %";
      if (g != null)
        Write(g, head, valueFont!, new Rectangle(left, y, width, valueFont!.Height), theme.Text);
      y += valueFont!.Height + S(6);

      void Paragraph(string text, Color color, int indent = 0, bool bullet = false) {
        int textWidth = width - indent;
        int h = WrapHeight(text, bodyFont!, textWidth);
        if (g != null) {
          if (bullet) {
            int dot = S(4);
            g.FillRectangle(PaintCache.Brush(theme.TextTertiary), left + S(2), y + (bodyFont!.Height - dot) / 2, dot, dot);
          }
          TextRenderer.DrawText(g, text, bodyFont, new Rectangle(left + indent, y, textWidth, h), color, WrapFlags);
        }
        y += h + S(4);
      }

      if (!e.Ready) {
        Paragraph(e.ProgressText, theme.TextSecondary);
        Paragraph(Tr("The score compares how warm this part runs above room temperature per watt with typical " +
          "values for its class, once enough steady load is recorded."), theme.TextTertiary);
        return y - top;
      }
      Paragraph(e.Headline, theme.TextSecondary);
      foreach (string line in e.Evidence)
        Paragraph(line, theme.TextSecondary, S(14), true);
      Paragraph(e.ConfidenceReason, theme.TextTertiary);
      y += S(4);
      foreach (string line in e.Improvements)
        Paragraph(e.Rating < EfficiencyRating.Good ? TrF("To improve: {0}", line) : line, theme.TextSecondary);
      Paragraph(TrF("Basis: {0}", e.Basis) + " " + Tr("The reference ranges are rough, rounded from cooler and graphics card " +
        "reviews."), theme.TextTertiary);
      return y - top;
    }
  }
}
