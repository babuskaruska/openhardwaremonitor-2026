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
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// What every module of the Energy page shares: the Bench surface (flat,
  /// hairline, radius 6), DPI-exact fonts, a measured layout that is redone
  /// only when the width or the content changes, and text helpers.
  /// Modules repaint only when what they show changed: each derives a
  /// signature string from its content and calls <see cref="Changed"/>.
  /// </summary>
  internal abstract class EnergyModule : Control {

    protected const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine;
    protected const TextFormatFlags WrapFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.WordBreak;

    private Theme theme = Theme.Current;
    private int fontDpi;
    private string? signature;
    protected int layoutWidth = -1;
    protected int layoutHeight;

    protected Font TitleFont = null!, CaptionFont = null!, BodyFont = null!, SmallFont = null!,
      ValueFont = null!, AxisFont = null!, TileFont = null!, TileUnitFont = null!;

    protected EnergyModule() {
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
        foreach (Control child in Controls)
          if (child is ModernControl control) {
            control.Theme = theme;
            control.SurfaceColor = theme.Surface;
            control.BackColor = theme.Surface;
          }
        OnThemeChanged();
        Invalidate(true);
      }
    }

    protected virtual void OnThemeChanged() {
    }

    private int fillHeight;

    /// <summary>
    /// The height the page would like the module to reach, to line up with
    /// a taller module beside it; 0 for its natural height. Charts grow
    /// their plot to fill it.
    /// </summary>
    public int FillHeight {
      get { return fillHeight; }
      set {
        if (fillHeight == value)
          return;
        fillHeight = value;
        layoutWidth = -1;
        Invalidate();
      }
    }

    /// <summary>The module needs another height (content or width changed).</summary>
    public event EventHandler? HeightChanged;

    protected void RaiseHeightChanged() {
      HeightChanged?.Invoke(this, EventArgs.Empty);
    }

    protected int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    protected float SF(float logical) {
      return logical * DeviceDpi / 96f;
    }

    protected void EnsureFonts() {
      if (fontDpi == DeviceDpi && TitleFont != null)
        return;
      DisposeFonts();
      int dpi = DeviceDpi;
      fontDpi = dpi;
      TitleFont = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, dpi);
      CaptionFont = Theme.CaptionFont(dpi, 7.5f);
      BodyFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, dpi);
      SmallFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, dpi);
      ValueFont = Theme.FigureFont(dpi, 10.5f);
      AxisFont = Theme.CaptionFont(dpi, 7f);
      TileFont = Theme.CreateFont(Theme.FigureLightFamily, 21f, FontStyle.Regular, dpi);
      TileUnitFont = Theme.CreateFont(Theme.FigureLightFamily, 11.5f, FontStyle.Regular, dpi);
      CreateFonts(dpi);
      layoutWidth = -1;
    }

    /// <summary>Extra fonts of a module, made with the shared ones.</summary>
    protected virtual void CreateFonts(int dpi) {
    }

    protected virtual void DisposeFonts() {
      foreach (Font? font in new Font?[] { TitleFont, CaptionFont, BodyFont, SmallFont, ValueFont, AxisFont,
        TileFont, TileUnitFont })
        font?.Dispose();
      TitleFont = null!;
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      fontDpi = 0;
      layoutWidth = -1;
      Invalidate();
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        DisposeFonts();
      base.Dispose(disposing);
    }

    /// <summary>
    /// Call with the content as text after binding new data: true (and a
    /// repaint, and a new layout) only when it differs from the last time.
    /// </summary>
    protected bool Changed(string next) {
      if (next == signature)
        return false;
      signature = next;
      int before = layoutHeight;
      layoutWidth = -1;
      Invalidate();
      if (Width > 0 && MeasureHeight(Width) != before)
        RaiseHeightChanged();
      return true;
    }

    /// <summary>Height at <paramref name="width"/>; also places the parts and child controls.</summary>
    public int MeasureHeight(int width) {
      if (width == layoutWidth)
        return layoutHeight;
      EnsureFonts();
      layoutHeight = Arrange(width);
      layoutWidth = width;
      return layoutHeight;
    }

    protected abstract int Arrange(int width);

    protected abstract void PaintContent(Graphics g, Rectangle clip);

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      EnsureFonts();
      if (layoutWidth != Width)
        MeasureHeight(Width);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      RectangleF surface = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      using (GraphicsPath path = Theme.RoundedRect(surface, SF(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(theme.Surface), path);
        g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, SF(1))), path);
      }
      PaintContent(g, e.ClipRectangle);
    }

    // ---- text ---------------------------------------------------------------------

    protected static Size Measure(string text, Font font) {
      return TextRenderer.MeasureText(text, font, Size.Empty, Flags);
    }

    protected static int WrapHeight(string text, Font font, int width) {
      return TextRenderer.MeasureText(text, font, new Size(Math.Max(1, width), int.MaxValue), WrapFlags).Height;
    }

    protected static void Write(Graphics g, string text, Font font, Rectangle bounds, Color color,
      TextFormatFlags extra = TextFormatFlags.Default) {
      TextRenderer.DrawText(g, text, font, bounds, color, Flags | TextFormatFlags.EndEllipsis | extra);
    }

    protected static void Write(Graphics g, string text, Font font, Point at, Color color) {
      TextRenderer.DrawText(g, text, font, at, color, Flags);
    }

    protected static void TextRight(Graphics g, string text, Font font, int right, int y, Color color) {
      Size size = Measure(text, font);
      TextRenderer.DrawText(g, text, font, new Point(right - size.Width, y), color, Flags);
    }

    protected static void Wrap(Graphics g, string text, Font font, Rectangle bounds, Color color) {
      TextRenderer.DrawText(g, text, font, bounds, color, WrapFlags);
    }

    protected void Rule(Graphics g, int y, int left, int right) {
      float ry = y + 0.5f;
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.None;
      g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, SF(1))), left, ry, right, ry);
      g.SmoothingMode = mode;
    }

    protected void VerticalRule(Graphics g, int x, int top, int bottom) {
      float rx = x + 0.5f;
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.None;
      g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, SF(1))), rx, top, rx, bottom);
      g.SmoothingMode = mode;
    }

    /// <summary>A title and, under it, a caption line: the head of a module.</summary>
    protected void DrawHead(Graphics g, string title, string? caption, int x, int y, int width) {
      Write(g, title, TitleFont, new Rectangle(x, y - S(2), width, TitleFont.Height), theme.Text);
      if (!string.IsNullOrEmpty(caption))
        Write(g, EnergyText.Caption(caption!), CaptionFont,
          new Rectangle(x, y - S(2) + TitleFont.Height + S(2), width, CaptionFont.Height), theme.TextTertiary);
    }

    protected int HeadHeight {
      get { return TitleFont.Height + S(2) + CaptionFont.Height; }
    }

    /// <summary>A small square lamp before a sentence, as on the Health page.</summary>
    protected void Lamp(Graphics g, int x, int textTop, Font font, Color color) {
      int dot = S(6);
      g.FillRectangle(PaintCache.Brush(color), x, textTop + (font.Height - dot) / 2 + S(1), dot, dot);
    }

    /// <summary>A money or energy figure with its symbol and unit set smaller: "€" "4.90", "1.24" "kWh".</summary>
    protected int DrawFigure(Graphics g, MoneyParts parts, Font number, Font unit, int x, int y, Color color) {
      float baseline = y + Theme.Ascent(number);
      int unitY = (int)Math.Round(baseline - Theme.Ascent(unit));
      if (parts.Prefix.Length > 0) {
        Size prefix = Measure(parts.Prefix, unit);
        Write(g, parts.Prefix, unit, new Point(x, unitY), theme.TextTertiary);
        x += prefix.Width + S(2);
      }
      Size size = Measure(parts.Number, number);
      Write(g, parts.Number, number, new Point(x, y), color);
      x += size.Width;
      if (parts.Suffix.Length > 0) {
        x += S(4);
        Size suffix = Measure(parts.Suffix, unit);
        Write(g, parts.Suffix, unit, new Point(x, unitY), theme.TextTertiary);
        x += suffix.Width;
      }
      return x;
    }

    protected int FigureWidth(MoneyParts parts, Font number, Font unit) {
      int width = Measure(parts.Number, number).Width;
      if (parts.Prefix.Length > 0)
        width += Measure(parts.Prefix, unit).Width + S(2);
      if (parts.Suffix.Length > 0)
        width += S(4) + Measure(parts.Suffix, unit).Width;
      return width;
    }
  }

  /// <summary>Colours and fills for the parts of the PC, shared by the bar, the chart and the legends.</summary>
  internal static class EnergyPaint {

    /// <summary>
    /// The neutral-to-signal ramp: the processor in the signal colour, the
    /// graphics card a deeper tone of it, the rest of the PC and the monitor
    /// in greys, the power supply's losses in the faintest grey. Never rainbow.
    /// </summary>
    public static Color Group(Theme t, string group, int shade = 0) {
      switch (group) {
        case "cpu":
          return t.Signal;
        case "gpu":
          return shade == 0
            ? Theme.Blend(t.Surface, t.Signal, t.IsDark ? 0.50f : 0.52f)
            : Theme.Blend(t.Surface, t.Signal, t.IsDark ? 0.30f : 0.28f);
        case "monitor":
          return t.IsDark ? Theme.Blend(t.Surface, t.TextSecondary, 0.95f) : Theme.Blend(t.Surface, t.TextTertiary, 0.55f);
        case "psu-loss":
          return t.IsDark ? Theme.Blend(t.Surface, t.TextTertiary, 0.45f) : Theme.Blend(t.Surface, t.TextTertiary, 0.32f);
        default:
          return t.IsDark ? Theme.Blend(t.Surface, t.TextTertiary, 0.80f) : t.TextTertiary;
      }
    }

    /// <summary>
    /// Fills a part: solid when measured, hatched when it is a rule-of-thumb
    /// estimate, so a guess never reads as a measurement.
    /// </summary>
    public static void Fill(Graphics g, RectangleF r, Color color, bool estimated, Color surface, float scale) {
      if (r.Width <= 0 || r.Height <= 0)
        return;
      if (!estimated) {
        g.FillRectangle(PaintCache.Brush(color), r);
        return;
      }
      g.FillRectangle(PaintCache.Brush(Theme.Blend(surface, color, 0.30f)), r);
      GraphicsState state = g.Save();
      g.SetClip(r, CombineMode.Intersect);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      Pen pen = PaintCache.Pen(color, Math.Max(1f, 1.25f * scale));
      float step = 4.5f * scale;
      for (float x = r.Left - r.Height; x < r.Right + step; x += step)
        g.DrawLine(pen, x, r.Bottom + 1, x + r.Height + 2, r.Top - 1);
      g.Restore(state);
    }
  }
}
