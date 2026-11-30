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
using System.Globalization;
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// A block of the Health page below the cooling modules: a section
  /// heading or a module. Each block measures and draws in one pass
  /// (<see cref="Render"/> with or without a Graphics), so its height and
  /// its drawing can never disagree; blocks change only when they are bound
  /// to a new report (minutes apart), so measuring while painting is cheap.
  /// </summary>
  internal abstract class HealthBlock : Control {

    protected const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine;
    protected const TextFormatFlags WrapFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.WordBreak;

    private Theme theme = Theme.Current;
    private int fontDpi;
    private int measuredWidth = -1, measuredHeight;
    protected Font? BadgeFont, TitleFont, CaptionFont, HeroFont, UnitFont, RowFont, ValueFont, BodyFont, LampFont,
      AxisFont, HeadingFont;

    protected HealthBlock() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      AccessibleRole = AccessibleRole.Grouping;
    }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        Invalidate();
      }
    }

    protected Theme T {
      get { return theme; }
    }

    /// <summary>The height at <paramref name="width"/>.</summary>
    public int MeasureHeight(int width) {
      if (width != measuredWidth) {
        EnsureFonts();
        measuredHeight = Render(null, width);
        measuredWidth = width;
      }
      return measuredHeight;
    }

    /// <summary>Call after the content changed: measures again and repaints.</summary>
    protected void Changed() {
      measuredWidth = -1;
      Invalidate();
    }

    /// <summary>Measures (g null) or draws at <paramref name="width"/>; returns the height.</summary>
    protected abstract int Render(Graphics? g, int width);

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      EnsureFonts();
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      Render(g, Width);
    }

    protected int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    protected void EnsureFonts() {
      if (fontDpi == DeviceDpi && BadgeFont != null)
        return;
      DisposeFonts();
      int dpi = DeviceDpi;
      fontDpi = dpi;
      BadgeFont = Theme.CaptionFont(dpi, 7.5f);
      TitleFont = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, dpi);
      CaptionFont = Theme.CaptionFont(dpi, 7.5f);
      HeroFont = Theme.CreateFont(Theme.DisplayFamily, 34f, FontStyle.Regular, dpi);
      UnitFont = Theme.CreateFont(Theme.FigureLightFamily, 15f, FontStyle.Regular, dpi);
      RowFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, dpi);
      ValueFont = Theme.FigureFont(dpi, 10.5f);
      BodyFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, dpi);
      LampFont = Theme.CaptionFont(dpi, 8f);
      AxisFont = Theme.CaptionFont(dpi, 7f);
      HeadingFont = Theme.CreateFont(Theme.HeadingFamily, 13f, FontStyle.Regular, dpi);
      measuredWidth = -1;
    }

    private void DisposeFonts() {
      foreach (Font? font in new[] { BadgeFont, TitleFont, CaptionFont, HeroFont, UnitFont, RowFont, ValueFont,
        BodyFont, LampFont, AxisFont, HeadingFont })
        font?.Dispose();
      BadgeFont = null;
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      fontDpi = 0;
      measuredWidth = -1;
      Invalidate();
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        DisposeFonts();
      base.Dispose(disposing);
    }

    // ---- text -------------------------------------------------------------------------

    protected static Size Measure(string text, Font font) {
      return TextRenderer.MeasureText(text, font, Size.Empty, Flags);
    }

    protected static int WrapHeight(string text, Font font, int width) {
      return TextRenderer.MeasureText(text, font, new Size(Math.Max(1, width), int.MaxValue), WrapFlags).Height;
    }

    protected static void Write(Graphics g, string text, Font font, Rectangle bounds, Color color) {
      TextRenderer.DrawText(g, text, font, bounds, color, Flags | TextFormatFlags.EndEllipsis);
    }

    protected static void TextRight(Graphics g, string text, Font font, int right, int y, Color color) {
      Size size = Measure(text, font);
      TextRenderer.DrawText(g, text, font, new Point(right - size.Width, y), color, Flags);
    }

    /// <summary>Wrapped text; returns its height.</summary>
    protected static int Paragraph(Graphics? g, string text, Font font, int x, int y, int width, Color color) {
      int height = WrapHeight(text, font, width);
      if (g != null)
        TextRenderer.DrawText(g, text, font, new Rectangle(x, y, width, height), color, WrapFlags);
      return height;
    }

    /// <summary>A sentence after a small square lamp; returns its height.</summary>
    protected int Lamped(Graphics? g, string text, Color lamp, int x, int y, int width, Color color) {
      int dot = S(6), indent = S(16);
      int height = WrapHeight(text, BodyFont!, width - indent);
      if (g != null) {
        g.FillRectangle(PaintCache.Brush(lamp), x, y + (BodyFont!.Height - dot) / 2 + S(1), dot, dot);
        TextRenderer.DrawText(g, text, BodyFont, new Rectangle(x + indent, y, width - indent, height), color, WrapFlags);
      }
      return height;
    }

    // ---- shapes -----------------------------------------------------------------------

    protected void Frame(Graphics g, bool highlighted = false) {
      RectangleF surface = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      using (GraphicsPath path = Theme.RoundedRect(surface, S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(theme.Surface), path);
        Color frame = highlighted ? Theme.Blend(theme.Surface, theme.Text, 0.55f) : theme.Border;
        g.DrawPath(PaintCache.Pen(frame, Math.Max(1f, highlighted ? S(1.5f) : S(1))), path);
      }
    }

    protected void Rule(Graphics g, int y, int left, int right) {
      float ry = y + 0.5f;
      g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), left, ry, right, ry);
    }

    protected void Meter(Graphics g, Rectangle bounds, double fraction, int segments, Color lit) {
      if (bounds.Width <= 0)
        return;
      float gap = Math.Max(1f, S(2));
      float width = (bounds.Width - gap * (segments - 1)) / segments;
      if (width < 1)
        return;
      int on = (int)Math.Round(Math.Max(0, Math.Min(1, fraction)) * segments);
      if (on == 0 && fraction > 0)
        on = 1;
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.None;
      for (int i = 0; i < segments; i++) {
        float x = bounds.Left + i * (width + gap);
        g.FillRectangle(PaintCache.Brush(i < on ? lit : theme.SurfaceSunken), x, bounds.Top, width, bounds.Height);
      }
      g.SmoothingMode = mode;
    }

    /// <summary>The module header: code box, title and subtitle on the left, a state lamp on the right.</summary>
    protected int Header(Graphics? g, int width, string badge, string title, string subtitle, string lamp,
      Color tint, bool neutral) {
      int pad = S(Theme.ModulePadding);
      int x = pad, y = pad;
      if (g != null) {
        string word = Theme.Caption(lamp);
        Size wordSize = Measure(word, LampFont!);
        int dot = S(6);
        Rectangle box = new Rectangle(width - pad - (S(8) + dot + S(7) + wordSize.Width + S(9)), y,
          S(8) + dot + S(7) + wordSize.Width + S(9), LampFont!.Height + S(8));
        using (GraphicsPath path = Theme.RoundedRect(box, S(Theme.RadiusSmall))) {
          g.FillPath(PaintCache.Brush(Theme.Blend(theme.Surface, tint, theme.IsDark ? 0.10f : 0.07f)), path);
          g.DrawPath(PaintCache.Pen(Theme.Blend(theme.Surface, tint, 0.55f), Math.Max(1f, S(1))), path);
        }
        g.FillRectangle(PaintCache.Brush(tint), box.Left + S(8), box.Top + (box.Height - dot) / 2, dot, dot);
        TextRenderer.DrawText(g, word, LampFont, new Point(box.Left + S(8) + dot + S(7),
          box.Top + (box.Height - wordSize.Height) / 2),
          neutral ? theme.TextSecondary : Theme.Blend(tint, theme.Text, theme.IsDark ? 0.25f : 0.35f), Flags);

        Size badgeText = Measure(badge, BadgeFont!);
        int badgeWidth = Math.Max(S(30), badgeText.Width + S(10));
        Rectangle code = new Rectangle(x, y + S(1), badgeWidth, S(18));
        using (GraphicsPath path = Theme.RoundedRect(code, S(Theme.RadiusSmall)))
          g.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, S(1))), path);
        TextRenderer.DrawText(g, badge, BadgeFont, code, theme.TextSecondary,
          Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        int titleX = x + badgeWidth + S(10);
        int titleWidth = Math.Max(S(40), box.Left - S(12) - titleX);
        Write(g, title, TitleFont!, new Rectangle(titleX, y - S(2), titleWidth, TitleFont!.Height), theme.Text);
        Write(g, Theme.Caption(subtitle), CaptionFont!,
          new Rectangle(titleX, y - S(2) + TitleFont.Height + S(2), titleWidth, CaptionFont!.Height), theme.TextTertiary);
      }
      return pad + TitleFont!.Height + S(2) + CaptionFont!.Height;
    }

    /// <summary>A big figure with its unit and a caption under it; returns the height.</summary>
    protected int Hero(Graphics? g, int x, int y, int width, string number, string unit, string caption, Color color) {
      if (g != null) {
        Size size = Measure(number, HeroFont!);
        TextRenderer.DrawText(g, number, HeroFont, new Point(x - S(1), y), color, Flags);
        if (unit.Length > 0) {
          float baseline = y + Theme.Ascent(HeroFont!);
          TextRenderer.DrawText(g, unit, UnitFont, new Point(x + size.Width + S(4),
            (int)Math.Round(baseline - Theme.Ascent(UnitFont!))), theme.TextTertiary, Flags);
        }
        Write(g, Theme.Caption(caption), CaptionFont!,
          new Rectangle(x, y + HeroFont!.Height - S(2), width, CaptionFont!.Height), theme.TextTertiary);
      }
      return HeroFont!.Height + CaptionFont!.Height;
    }

    protected int RowHeight {
      get { return S(28); }
    }

    /// <summary>A label and a value with an optional meter, as in the cooling band table; returns the row height.</summary>
    protected int Fact(Graphics? g, int x, int y, int width, string label, string value, Color valueColor,
      double fraction = double.NaN, Color meter = default, bool rule = true) {
      int row = RowHeight;
      if (g != null) {
        if (rule)
          Rule(g, y, x, x + width);
        int meterWidth = double.IsNaN(fraction) ? 0 : Math.Min(S(72), width / 5);
        int valueRight = x + width - (meterWidth > 0 ? meterWidth + S(14) : 0);
        Write(g, label, RowFont!, new Rectangle(x, y + (row - RowFont!.Height) / 2,
          Math.Max(S(40), valueRight - x - Measure(value, ValueFont!).Width - S(12)), RowFont.Height), T.TextSecondary);
        TextRight(g, value, ValueFont!, valueRight, y + (row - ValueFont!.Height) / 2, valueColor);
        if (meterWidth > 0)
          Meter(g, new Rectangle(x + width - meterWidth, y + (row - S(10)) / 2, meterWidth, S(10)), fraction, 8, meter);
      }
      return row;
    }

    /// <summary>
    /// Daily bars with a caption above and a few date labels below; each
    /// bar may have a highlighted part drawn on top (heat, uploads).
    /// </summary>
    protected void Bars(Graphics g, Rectangle area, string caption, IReadOnlyList<(DateTime Date, double Total,
      double Part)> days, Color bar, Color part, Func<double, string> label, double average = double.NaN) {
      Write(g, Theme.Caption(caption), CaptionFont!, new Rectangle(area.Left, area.Top, area.Width,
        CaptionFont!.Height), T.TextTertiary);
      int axisWidth = Measure("000 GB", AxisFont!).Width + S(6);
      Rectangle plot = Rectangle.FromLTRB(area.Left + axisWidth, area.Top + CaptionFont.Height + S(12),
        area.Right, area.Bottom - AxisFont!.Height - S(6));
      if (plot.Width < S(40) || plot.Height < S(30) || days.Count == 0)
        return;
      double max = 0;
      foreach ((DateTime _, double total, double _) in days)
        if (!double.IsNaN(total))
          max = Math.Max(max, total);
      double top = NiceCeiling(max);
      // Grid: the top and the middle.
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.None;
      foreach (double v in new[] { top, top / 2, 0 }) {
        int y = plot.Bottom - (int)Math.Round(v / top * plot.Height);
        g.DrawLine(PaintCache.Pen(v == 0 ? T.BorderStrong : T.Border, 1), plot.Left, y, plot.Right, y);
        if (v > 0)
          TextRight(g, label(v), AxisFont, plot.Left - S(6), y - AxisFont.Height / 2, T.TextTertiary);
      }
      float slot = plot.Width / (float)days.Count;
      float barWidth = Math.Max(1, Math.Min(S(14), slot * 0.62f));
      for (int i = 0; i < days.Count; i++) {
        (DateTime _, double total, double share) = days[i];
        if (double.IsNaN(total) || total <= 0)
          continue;
        float x = plot.Left + i * slot + (slot - barWidth) / 2;
        float h = (float)(total / top * plot.Height);
        g.FillRectangle(PaintCache.Brush(bar), x, plot.Bottom - h, barWidth, Math.Max(1, h));
        if (share > 0) {
          // The highlighted share sits on top of the bar.
          float hp = Math.Max(1, (float)(Math.Min(share, total) / top * plot.Height));
          g.FillRectangle(PaintCache.Brush(part), x, plot.Bottom - h, barWidth, Math.Min(hp, Math.Max(1, h)));
        }
      }
      if (!double.IsNaN(average) && average > 0 && average <= top) {
        int y = plot.Bottom - (int)Math.Round(average / top * plot.Height);
        using (Pen dashed = new Pen(T.TextSecondary, Math.Max(1f, S(1))) { DashPattern = new[] { 3f, 3f } })
          g.DrawLine(dashed, plot.Left, y, plot.Right, y);
      }
      g.SmoothingMode = mode;
      // Dates: the first, the middle and the last day.
      CultureInfo c = CultureInfo.CurrentCulture;
      int labelY = plot.Bottom + S(5);
      foreach (int i in new[] { 0, days.Count / 2, days.Count - 1 }) {
        string text = days[i].Date.ToString(Tr("d MMM"), c);
        int w = Measure(text, AxisFont).Width;
        int cx = plot.Left + (int)(i * slot + slot / 2);
        int left = Math.Max(plot.Left, Math.Min(plot.Right - w, cx - w / 2));
        TextRenderer.DrawText(g, text, AxisFont, new Point(left, labelY), T.TextTertiary, Flags);
      }
    }

    private static double NiceCeiling(double value) {
      if (value <= 0 || double.IsNaN(value))
        return 1;
      double power = Math.Pow(10, Math.Floor(Math.Log10(value)));
      foreach (double m in new[] { 1, 2, 2.5, 5, 10 })
        if (value <= m * power)
          return m * power;
      return 10 * power;
    }
  }

  /// <summary>A section title on the Health page, with one line under it.</summary>
  internal sealed class HealthSectionHeading : HealthBlock {

    private string title = "", subtitle = "";

    public void Set(string newTitle, string newSubtitle) {
      if (title == newTitle && subtitle == newSubtitle)
        return;
      title = newTitle;
      subtitle = newSubtitle;
      AccessibleName = newTitle;
      Changed();
    }

    protected override int Render(Graphics? g, int width) {
      EnsureFonts();
      int y = S(14);
      if (g != null)
        TextRenderer.DrawText(g, title, HeadingFont, new Point(0, y), T.Text, Flags);
      y += HeadingFont!.Height + S(4);
      y += Paragraph(g, subtitle, BodyFont!, 0, y, Math.Min(width, S(860)), T.TextSecondary);
      return y + S(4);
    }
  }
}
