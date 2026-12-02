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
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Reports;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The PC health report as one image, for a sales listing or a message:
  /// the same sheet as the stability certificate (double hairline frame,
  /// registration marks, the mark and the number), with the overall
  /// verdict, the PC as a spec sheet, every check with its lamp and
  /// confidence, what is measured or estimated, and the checksum. Drawn on
  /// a 960-wide canvas whose height follows the content.
  /// </summary>
  public static class HealthReportImage {

    public const float CanvasWidth = 960;

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    private const int MaxSystemRows = 9;
    private const int MaxProblems = 4;

    private static Font F(string family, float points, float scale, FontStyle style = FontStyle.Regular) {
      return new Font(family, points * 96f / 72f * scale, style, GraphicsUnit.Pixel);
    }

    private static int SystemRows(HealthReport r) => Math.Min(MaxSystemRows, r.System.Count);

    /// <summary>Canvas height for this report, in logical pixels.</summary>
    public static float CanvasHeight(HealthReport r) {
      float columns = 16 + 18 + Math.Max(SystemRows(r), r.Items.Count) * 25f;
      int problems = Math.Min(MaxProblems, r.Problems.Count);
      float problemBlock = problems == 0 ? 0 : 30 + problems * 50f;
      float coverage = r.Coverage.Count == 0 ? 0 : 30 + ((r.Coverage.Count + 1) / 2) * 26f;
      return 244 + columns + 18 + problemBlock + coverage + 96;
    }

    /// <summary>The report as an image, light ("Paper") unless another theme is given.</summary>
    public static Bitmap Render(HealthReport report, Theme? theme = null, float scale = 2f) {
      float height = CanvasHeight(report);
      Bitmap bitmap = new Bitmap((int)Math.Round(CanvasWidth * scale), (int)Math.Round(height * scale), PixelFormat.Format32bppArgb);
      using (Graphics g = Graphics.FromImage(bitmap)) {
        Theme t = theme ?? Theme.Light;
        g.Clear(t.Background);
        Draw(g, new RectangleF(0, 0, bitmap.Width, bitmap.Height), report, t);
      }
      return bitmap;
    }

    /// <summary>Saves the PNG beside the report's other files; false when it could not be drawn.</summary>
    public static bool Save(HealthReport report, string path) {
      Hardware.Maintenance.DataPathGuard.Check(path);
      using (Bitmap bitmap = Render(report))
        bitmap.Save(path, ImageFormat.Png);
      return true;
    }

    private static Color Lamp(Theme t, HealthVerdict v) {
      switch (v) {
        case HealthVerdict.Good: return t.Signal;
        case HealthVerdict.Watch: return t.Warm;
        case HealthVerdict.Problem: return t.Hot;
        default: return t.TextTertiary;
      }
    }

    private static TestTone Tone(HealthVerdict v) {
      switch (v) {
        case HealthVerdict.Good: return TestTone.Good;
        case HealthVerdict.Watch: return TestTone.Warm;
        case HealthVerdict.Problem: return TestTone.Hot;
        default: return TestTone.Neutral;
      }
    }

    public static void Draw(Graphics g, RectangleF bounds, HealthReport r, Theme t) {
      float s = bounds.Width / CanvasWidth;
      float canvasHeight = bounds.Height / s;
      GraphicsState state = g.Save();
      g.TranslateTransform(bounds.X, bounds.Y);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      float P(float logical) => logical * s;
      int I(float logical) => (int)Math.Round(logical * s);
      Font caption = F(Theme.CaptionFamily, 7.5f, s), title = F(Theme.HeadingFamily, 25f, s),
        sentence = F(Theme.TextFamily, 10.5f, s), key = F(Theme.TextFamily, 9f, s), value = F(Theme.FigureFamily, 9.5f, s),
        mono = F(Theme.MonoFamily, 8f, s), brand = F(Theme.SemiboldFamily, 10.5f, s), itemTitle = F(Theme.SemiboldFamily, 9.5f, s),
        chip = F(Theme.CaptionFamily, 7f, s);
      try {
        RectangleF sheet = new RectangleF(P(0.5f), P(0.5f), P(CanvasWidth) - P(1), P(canvasHeight) - P(1));
        using (GraphicsPath path = Theme.RoundedRect(sheet, P(Theme.RadiusModule))) {
          g.FillPath(PaintCache.Brush(t.Surface), path);
          g.DrawPath(PaintCache.Pen(t.Border, Math.Max(1f, P(1))), path);
        }
        RectangleF frame = RectangleF.Inflate(sheet, -P(14), -P(14));
        g.DrawRectangle(PaintCache.Pen(t.Border, Math.Max(1f, P(1))), frame.X, frame.Y, frame.Width, frame.Height);
        using (Pen mark = new Pen(t.TextSecondary, Math.Max(1f, P(1.5f)))) {
          float m = P(14);
          foreach ((float x, float y, float dx, float dy) in new[] {
            (frame.Left, frame.Top, 1f, 1f), (frame.Right, frame.Top, -1f, 1f),
            (frame.Left, frame.Bottom, 1f, -1f), (frame.Right, frame.Bottom, -1f, -1f) }) {
            g.DrawLine(mark, x, y, x + dx * m, y);
            g.DrawLine(mark, x, y, x, y + dy * m);
          }
        }

        float left = P(44), right = P(CanvasWidth - 44);
        Mark.Draw(g, new RectangleF(left, P(42), P(30), P(30)));
        TextRenderer.DrawText(g, "OHM Bench", brand, new Point(I(84), I(41)), t.Text, Flags);
        TextRenderer.DrawText(g, Tr("PC HEALTH REPORT"), caption, new Point(I(84), I(41) + brand.Height + I(1)), t.TextTertiary, Flags);
        string number = TrF("No. {0}", r.Id);
        Size numberSize = TextRenderer.MeasureText(number, mono, Size.Empty, Flags);
        TextRenderer.DrawText(g, number, mono, new Point((int)right - numberSize.Width, I(43)), t.TextSecondary, Flags);
        string made = TrF("MADE {0}", r.CreatedUtc.ToLocalTime().ToString(Tr("d MMM yyyy, HH:mm"), EnergyText.DateCulture)).ToUpper(EnergyText.DateCulture);
        Size madeSize = TextRenderer.MeasureText(made, caption, Size.Empty, Flags);
        TextRenderer.DrawText(g, made, caption, new Point((int)right - madeSize.Width, I(43) + mono.Height + I(3)), t.TextTertiary, Flags);

        // The verdict: a large lamp, the word, and the sentence.
        float vy = P(108);
        float lamp = P(16);
        g.FillEllipse(PaintCache.Brush(Lamp(t, r.Overall)), left, vy + (title.Height - lamp) / 2, lamp, lamp);
        TextRenderer.DrawText(g, HealthReport.VerdictText(r.Overall), title, new Point((int)(left + lamp + P(14)), (int)vy), t.Text, Flags);
        Rectangle lineBounds = new Rectangle((int)left, (int)(vy + title.Height + P(6)), (int)(right - left), sentence.Height * 2);
        TextRenderer.DrawText(g, r.OverallText, sentence, lineBounds, t.TextSecondary, (Flags & ~TextFormatFlags.SingleLine) |
          TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
        string basis = Tr("EVERY CHECK BELOW SHOWS HOW SURE IT IS. MEASURED READINGS ARE KEPT APART FROM ESTIMATES.");
        TextRenderer.DrawText(g, basis, caption, new Point((int)left, (int)(vy + title.Height + P(6) + sentence.Height * 2 + P(6))),
          t.TextTertiary, Flags);

        // Two columns: the PC as a spec sheet, every check with its lamp.
        float top = P(244);
        g.DrawLine(PaintCache.Pen(t.Border, Math.Max(1f, P(1))), left, top, right, top);
        float gap = P(40);
        float columnWidth = (right - left - gap) / 2;
        float rowHeight = P(25);
        float headY = top + P(16);
        TextRenderer.DrawText(g, Tr("THIS PC"), caption, new Point((int)left, (int)headY), t.TextTertiary, Flags);
        float rightColumn = left + columnWidth + gap;
        TextRenderer.DrawText(g, Tr("CHECKS"), caption, new Point((int)rightColumn, (int)headY), t.TextTertiary, Flags);
        float y0 = headY + caption.Height + P(8);
        Pen hair = PaintCache.Pen(Theme.Blend(t.Surface, t.Border, 0.8f), Math.Max(1f, P(1)));
        for (int i = 0; i < SystemRows(r); i++) {
          float y = y0 + i * rowHeight;
          if (i > 0)
            g.DrawLine(hair, left, y - P(5), left + columnWidth, y - P(5));
          int keyWidth = (int)(columnWidth * 0.3f);
          TextRenderer.DrawText(g, r.System[i].Label, key, new Rectangle((int)left, (int)y, keyWidth - I(8), key.Height), t.TextTertiary,
            Flags | TextFormatFlags.EndEllipsis);
          TextRenderer.DrawText(g, r.System[i].Value, value, new Rectangle((int)left + keyWidth, (int)y, (int)columnWidth - keyWidth, value.Height),
            t.Text, Flags | TextFormatFlags.EndEllipsis);
        }
        for (int i = 0; i < r.Items.Count; i++) {
          HealthItem item = r.Items[i];
          float y = y0 + i * rowHeight;
          if (i > 0)
            g.DrawLine(hair, rightColumn, y - P(5), right, y - P(5));
          float dot = P(8);
          g.FillEllipse(PaintCache.Brush(Lamp(t, item.Verdict)), rightColumn, y + (key.Height - dot) / 2, dot, dot);
          string verdict = HealthReport.VerdictText(item.Verdict);
          Size vs = TextRenderer.MeasureText(verdict, value, Size.Empty, Flags);
          TextRenderer.DrawText(g, verdict, value, new Point((int)right - vs.Width, (int)y),
            item.Verdict == HealthVerdict.NotEnoughData ? t.TextTertiary : TestPaint.ToneText(t, Tone(item.Verdict)), Flags);
          TextRenderer.DrawText(g, item.Name, key, new Rectangle((int)(rightColumn + dot + P(10)), (int)y,
            (int)(right - rightColumn - dot - P(10) - vs.Width - P(12)), key.Height), t.Text, Flags | TextFormatFlags.EndEllipsis);
        }
        float cursor = y0 + Math.Max(SystemRows(r), r.Items.Count) * rowHeight + P(10);

        // Problems with their confidence.
        List<HealthItem> problems = r.Problems;
        if (problems.Count > 0) {
          g.DrawLine(PaintCache.Pen(t.Border, Math.Max(1f, P(1))), left, cursor, right, cursor);
          cursor += P(14);
          TextRenderer.DrawText(g, Tr("PROBLEMS FOUND"), caption, new Point((int)left, (int)cursor), t.TextTertiary, Flags);
          cursor += caption.Height + P(8);
          for (int i = 0; i < problems.Count && i < MaxProblems; i++) {
            HealthItem p = problems[i];
            float dot = P(8);
            g.FillEllipse(PaintCache.Brush(Lamp(t, p.Verdict)), left, cursor + (itemTitle.Height - dot) / 2, dot, dot);
            string confidence = HealthReport.ConfidenceText(p.Confidence).ToUpperInvariant();
            Size cs = TextRenderer.MeasureText(confidence, chip, Size.Empty, Flags);
            RectangleF chipBox = new RectangleF(right - cs.Width - P(10), cursor + P(1), cs.Width + P(10), chip.Height + P(4));
            using (GraphicsPath cp = Theme.RoundedRect(chipBox, P(Theme.RadiusSmall)))
              g.FillPath(PaintCache.Brush(t.SurfaceSunken), cp);
            TextRenderer.DrawText(g, confidence, chip, new Point((int)(chipBox.X + P(5)), (int)(chipBox.Y + P(2))), t.TextSecondary, Flags);
            TextRenderer.DrawText(g, p.Name, itemTitle, new Rectangle((int)(left + dot + P(10)), (int)cursor,
              (int)(chipBox.X - left - dot - P(20)), itemTitle.Height), t.Text, Flags | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, p.Headline, key, new Rectangle((int)(left + dot + P(10)), (int)(cursor + itemTitle.Height + P(3)),
              (int)(right - left - dot - P(10)), key.Height), t.TextSecondary, Flags | TextFormatFlags.EndEllipsis);
            cursor += P(50);
          }
        }

        // Coverage: per part, what is measured, estimated or missing.
        if (r.Coverage.Count > 0) {
          g.DrawLine(PaintCache.Pen(t.Border, Math.Max(1f, P(1))), left, cursor, right, cursor);
          cursor += P(14);
          TextRenderer.DrawText(g, Tr("SENSOR COVERAGE"), caption, new Point((int)left, (int)cursor), t.TextTertiary, Flags);
          cursor += caption.Height + P(8);
          for (int i = 0; i < r.Coverage.Count; i++) {
            CoverageRow row = r.Coverage[i];
            float x = i % 2 == 0 ? left : rightColumn;
            float y = cursor + (i / 2) * P(26);
            Size code = TextRenderer.MeasureText(row.Kind, chip, Size.Empty, Flags);
            RectangleF box = new RectangleF(x, y + P(1), Math.Max(code.Width + P(10), P(34)), chip.Height + P(4));
            using (GraphicsPath bp = Theme.RoundedRect(box, P(Theme.RadiusSmall)))
              g.DrawPath(PaintCache.Pen(t.BorderStrong, Math.Max(1f, P(1))), bp);
            TextRenderer.DrawText(g, row.Kind, chip, new Point((int)(box.X + (box.Width - code.Width) / 2), (int)(box.Y + P(2))), t.TextSecondary, Flags);
            string text = SensorCoverage.Count(row) + (row.Unsupported.Count > 0 ? " · " + TrF("{0} unsupported", row.Unsupported.Count.ToString(CultureInfo.InvariantCulture)) : "");
            TextRenderer.DrawText(g, text, key, new Rectangle((int)(box.Right + P(10)), (int)y, (int)(columnWidth - box.Width - P(10)), key.Height),
              row.EstimatedCount > 0 ? TestPaint.ToneText(t, TestTone.Warm) : t.TextSecondary, Flags | TextFormatFlags.EndEllipsis);
          }
        }

        float footerTop = P(canvasHeight - 62);
        g.DrawLine(PaintCache.Pen(t.Border, Math.Max(1f, P(1))), left, footerTop, right, footerTop);
        TextRenderer.DrawText(g, ("OHM Bench " + r.AppVersion).Trim(), key, new Point((int)left, (int)(footerTop + P(12))), t.TextTertiary, Flags);
        TextRenderer.DrawText(g, Tr("NO USER NAME, COMPUTER NAME OR SERIAL NUMBERS"), caption,
          new Point((int)left, (int)(footerTop + P(12)) + key.Height + I(2)), t.TextTertiary, Flags);
        string check = "SHA-256 " + (r.Checksum.Length >= 16 ? r.Checksum.Substring(0, 8) + "…" + r.Checksum.Substring(r.Checksum.Length - 8) : r.Checksum);
        Size checkSize = TextRenderer.MeasureText(check, mono, Size.Empty, Flags);
        TextRenderer.DrawText(g, check, mono, new Point((int)right - checkSize.Width, (int)(footerTop + P(12))), t.TextSecondary, Flags);
        string why = Tr("FULL REPORT AND CHECK: THE HTML AND JSON FILES");
        Size whySize = TextRenderer.MeasureText(why, caption, Size.Empty, Flags);
        TextRenderer.DrawText(g, why, caption, new Point((int)right - whySize.Width, (int)(footerTop + P(12)) + mono.Height + I(2)), t.TextTertiary, Flags);
      } finally {
        foreach (Font f in new[] { caption, title, sentence, key, value, mono, brand, itemTitle, chip })
          f.Dispose();
        g.Restore(state);
      }
    }
  }
}
