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
using System.Drawing.Text;
using OpenHardwareMonitor.GUI.Modern;

namespace OpenHardwareMonitor.GUI.Widgets {

  /// <summary>
  /// Draws a widget card in the Bench look: a graphite or paper module with a
  /// hairline frame, a caption code in a hairline box, one headline reading
  /// in thin DIN figures, a sparkline with a "now" dot, and caption-and-value
  /// rows with segmented meters.
  ///
  /// Everything that does not change between updates (the card, captions,
  /// meter tracks) is drawn once into a cached layer; an update copies that
  /// layer and draws only the readings, from strings the feed cached. A steady
  /// update allocates nothing.
  /// </summary>
  internal sealed class WidgetRenderer : IDisposable {

    private const int MeterSegments = 10;
    private const float MeterShare = 0.27f;

    private static readonly StringFormat LeftFormat = MakeFormat(StringAlignment.Near, false);
    private static readonly StringFormat RightFormat = MakeFormat(StringAlignment.Far, false);
    private static readonly StringFormat TrimFormat = MakeFormat(StringAlignment.Near, true);
    private static readonly StringFormat WrapFormat = MakeWrapFormat();

    private Bitmap? chrome;
    private int chromeVersion = -1, chromeDpi;
    private Theme? chromeTheme;
    private bool chromeTransparent;
    private WidgetSize chromeSize;
    private Size chromeBitmapSize;

    private Fonts? fonts;

    // Reused per paint, so a sparkline costs no allocation in the steady state.
    private PointF[] points = Array.Empty<PointF>();

    private static StringFormat MakeFormat(StringAlignment alignment, bool trim) {
      StringFormat format = (StringFormat)StringFormat.GenericTypographic.Clone();
      format.Alignment = alignment;
      format.LineAlignment = StringAlignment.Near;
      format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
      format.Trimming = trim ? StringTrimming.EllipsisCharacter : StringTrimming.None;
      return format;
    }

    private static StringFormat MakeWrapFormat() {
      StringFormat format = (StringFormat)StringFormat.GenericTypographic.Clone();
      format.Trimming = StringTrimming.EllipsisWord;
      return format;
    }

    /// <summary>Fonts for one DPI and card size.</summary>
    private sealed class Fonts : IDisposable {
      public Fonts(int dpi, WidgetSize size) {
        Dpi = dpi;
        Size = size;
        Caption = Theme.CreateFont(Theme.CaptionFamily, WidgetLayout.CaptionPoints(size), FontStyle.Regular, dpi);
        Hero = Theme.CreateFont(Theme.DisplayFamily, WidgetLayout.HeroPoints(size), FontStyle.Regular, dpi);
        HeroUnit = Theme.CreateFont(Theme.FigureFamily, WidgetLayout.HeroPoints(size) * 0.42f, FontStyle.Regular, dpi);
        Value = Theme.CreateFont(Theme.FigureFamily, WidgetLayout.RowPoints(size), FontStyle.Regular, dpi);
        Body = Theme.CreateFont(Theme.TextFamily, WidgetLayout.RowPoints(size) - 0.5f, FontStyle.Regular, dpi);
        HeroAscent = Theme.Ascent(Hero);
        UnitAscent = Theme.Ascent(HeroUnit);
        CaptionAscent = Theme.Ascent(Caption);
        ValueAscent = Theme.Ascent(Value);
        // Font.Height makes a screen Graphics on every read; ask once.
        CaptionHeight = Caption.Height;
        ValueHeight = Value.Height;
      }

      public int Dpi { get; }
      public WidgetSize Size { get; }
      public Font Caption { get; }
      public Font Hero { get; }
      public Font HeroUnit { get; }
      public Font Value { get; }
      public Font Body { get; }
      public float HeroAscent { get; }
      public float UnitAscent { get; }
      public float CaptionAscent { get; }
      public float ValueAscent { get; }
      public int CaptionHeight { get; }
      public int ValueHeight { get; }

      public void Dispose() {
        Caption.Dispose();
        Hero.Dispose();
        HeroUnit.Dispose();
        Value.Dispose();
        Body.Dispose();
      }
    }

    public static WidgetLayout Measure(WidgetFeed feed, int dpi) {
      // Nothing to show: room for the sentence that says why, under the header.
      if (feed.EmptyText != null)
        return WidgetLayout.Compute(WidgetKind.Custom, feed.Config.Size, dpi, 0, 0, false);
      int rows = feed.VisibleRowCount(out int headings);
      return WidgetLayout.Compute(feed.Config.Kind, feed.Config.Size, dpi, rows, headings, feed.Spark != null);
    }

    /// <summary>The colours for a widget's theme setting.</summary>
    public static Theme Resolve(WidgetTheme theme) {
      return theme == WidgetTheme.Dark ? Theme.Dark : theme == WidgetTheme.Light ? Theme.Light : Theme.Current;
    }

    /// <summary>
    /// Draws the whole card into <paramref name="g"/>, whose surface is
    /// <paramref name="layout"/>'s size and premultiplied ARGB.
    /// </summary>
    public void Render(Graphics g, WidgetFeed feed, WidgetLayout layout, Theme theme, int dpi) {
      WidgetConfig config = feed.Config;
      if (fonts == null || fonts.Dpi != dpi || fonts.Size != config.Size) {
        fonts?.Dispose();
        fonts = new Fonts(dpi, config.Size);
        chromeVersion = -1;
      }

      if (chrome == null || chromeVersion != feed.LayoutVersion || chromeTheme != theme ||
        chromeTransparent != config.Transparent || chromeBitmapSize != layout.Size || chromeDpi != dpi ||
        chromeSize != config.Size) {
        chrome?.Dispose();
        chrome = new Bitmap(Math.Max(1, layout.Size.Width), Math.Max(1, layout.Size.Height), PixelFormat.Format32bppPArgb);
        using (Graphics cg = Graphics.FromImage(chrome))
          DrawChrome(cg, feed, layout, theme);
        chromeVersion = feed.LayoutVersion;
        chromeTheme = theme;
        chromeTransparent = config.Transparent;
        chromeBitmapSize = layout.Size;
        chromeDpi = dpi;
        chromeSize = config.Size;
      }

      g.CompositingMode = CompositingMode.SourceCopy;
      g.DrawImageUnscaled(chrome, 0, 0);
      g.CompositingMode = CompositingMode.SourceOver;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.TextRenderingHint = TextRenderingHint.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      DrawReadings(g, feed, layout, theme);
    }

    // ---- static layer ---------------------------------------------------------------

    private void DrawChrome(Graphics g, WidgetFeed feed, WidgetLayout layout, Theme theme) {
      Fonts f = fonts!;
      WidgetConfig config = feed.Config;
      float s = layout.Scale;
      g.Clear(Color.Transparent);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      g.TextRenderingHint = TextRenderingHint.AntiAlias;

      RectangleF card = new RectangleF(0.5f, 0.5f, layout.Size.Width - 1, layout.Size.Height - 1);
      using (GraphicsPath path = Theme.RoundedRect(card, Theme.RadiusModule * s)) {
        if (config.Transparent) {
          // Invisible but still there, so the card can be grabbed anywhere,
          // not only on its text (a layered window ignores clicks on fully
          // transparent pixels).
          using (SolidBrush ghost = new SolidBrush(Color.FromArgb(1, 0, 0, 0)))
            g.FillPath(ghost, path);
        } else {
          g.FillPath(PaintCache.Brush(theme.Surface), path);
          g.DrawPath(PaintCache.Pen(theme.IsDark ? theme.BorderStrong : theme.Border, Math.Max(1f, s)), path);
        }
      }

      // Header: the caption code in a hairline box, then the device.
      Rectangle header = layout.Header;
      string badge = feed.Badge;
      SizeF badgeText = g.MeasureString(badge, f.Caption, PointF.Empty, LeftFormat);
      float boxPad = 4 * s;
      RectangleF box = new RectangleF(header.X, header.Y + (header.Height - f.CaptionHeight - 2 * s) / 2,
        badgeText.Width + 2 * boxPad, f.CaptionHeight + 2 * s);
      using (GraphicsPath boxPath = Theme.RoundedRect(box, Theme.RadiusSmall * s))
        g.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, s)), boxPath);
      DrawText(g, badge, f.Caption, theme.TextSecondary, new RectangleF(box.X + boxPad, box.Y + s, badgeText.Width + 2, box.Height),
        LeftFormat, theme, config.Transparent);

      bool compact = config.Size == WidgetSize.Compact;
      string title = compact && feed.HasHero && feed.EmptyText == null ? feed.HeroLabel : feed.Title;
      float titleX = box.Right + 6 * s;
      DrawText(g, Theme.Caption(title), f.Caption, theme.TextTertiary,
        new RectangleF(titleX, box.Y + s, header.Right - titleX, box.Height), TrimFormat, theme, config.Transparent);

      if (feed.EmptyText != null) {
        RectangleF area = new RectangleF(layout.Padding, layout.RowsTop, layout.Size.Width - 2 * layout.Padding,
          layout.Size.Height - layout.RowsTop - layout.Padding);
        DrawText(g, feed.EmptyText, f.Body, theme.TextSecondary, area, WrapFormat, theme, config.Transparent);
        return;
      }

      // The headline's caption, top right of its line (in the header on a compact card).
      if (feed.HasHero && !compact && feed.HeroLabel.Length > 0) {
        Rectangle hero = layout.Hero;
        DrawText(g, Theme.Caption(feed.HeroLabel), f.Caption, theme.TextTertiary,
          new RectangleF(hero.X, hero.Y + 2 * s, hero.Width, f.CaptionHeight + 2), RightFormat, theme, config.Transparent);
      }

      // Row captions and device headings.
      int limit = config.Kind == WidgetKind.Custom ? int.MaxValue : WidgetLayout.MaxRows(config.Size);
      float y = layout.RowsTop;
      int count = 0;
      float contentWidth = layout.Size.Width - 2 * layout.Padding;
      foreach (WidgetRow row in feed.Rows) {
        if (!row.Shown)
          continue;
        if (row.Heading) {
          float hy = y + layout.HeadingHeight - f.CaptionHeight - 3 * s;
          DrawText(g, Theme.Caption(row.Label), f.Caption, theme.TextSecondary,
            new RectangleF(layout.Padding, hy, contentWidth, f.CaptionHeight + 2), TrimFormat, theme, config.Transparent);
          if (!config.Transparent)
            g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, s)), layout.Padding, y + layout.HeadingHeight - s,
              layout.Size.Width - layout.Padding, y + layout.HeadingHeight - s);
          y += layout.HeadingHeight;
          continue;
        }
        if (count >= limit)
          break;
        count++;
        RectangleF labelArea = new RectangleF(layout.Padding, RowTextTop(y, layout, f.Caption, f),
          LabelWidth(row, layout, contentWidth), f.CaptionHeight + 2);
        DrawText(g, Theme.Caption(row.Label), f.Caption, theme.TextTertiary, labelArea, TrimFormat, theme, config.Transparent);
        y += layout.RowHeight;
      }
    }

    private static float LabelWidth(WidgetRow row, WidgetLayout layout, float contentWidth) {
      // Leave the value column, and the meter when there is one.
      float valueColumn = contentWidth * (layout.Size.Width < 200 * layout.Scale ? 0.42f : 0.36f);
      float meter = MeterVisible(row, layout) ? contentWidth * MeterShare + 8 * layout.Scale : 0;
      return Math.Max(10, contentWidth - valueColumn - meter - 4 * layout.Scale);
    }

    private static bool MeterVisible(WidgetRow row, WidgetLayout layout) {
      return row.HasMeter && layout.Size.Width >= 200 * layout.Scale;
    }

    private static RectangleF MeterRect(WidgetLayout layout, float y) {
      float contentWidth = layout.Size.Width - 2 * layout.Padding;
      float valueColumn = contentWidth * 0.36f;
      float width = contentWidth * MeterShare;
      float right = layout.Size.Width - layout.Padding - valueColumn - 4 * layout.Scale;
      float height = Math.Max(3, 5 * layout.Scale);
      return new RectangleF(right - width, y + (layout.RowHeight - height) / 2, width, height);
    }

    /// <summary>The top of a text line so its baseline sits on the row's value baseline.</summary>
    private static float RowTextTop(float rowTop, WidgetLayout layout, Font font, Fonts f) {
      float baseline = rowTop + (layout.RowHeight + f.ValueAscent * 0.78f) / 2;
      return baseline - Theme.Ascent(font);
    }

    // ---- readings ---------------------------------------------------------------------

    private void DrawReadings(Graphics g, WidgetFeed feed, WidgetLayout layout, Theme theme) {
      if (feed.EmptyText != null)
        return;
      Fonts f = fonts!;
      WidgetConfig config = feed.Config;
      bool transparent = config.Transparent;
      float s = layout.Scale;

      if (feed.HasHero) {
        Rectangle hero = layout.Hero;
        CachedReading reading = feed.Hero;
        if (reading.MeasuredVersion != reading.Version || !ReferenceEquals(reading.MeasuredFont, f.Hero)) {
          reading.MeasuredWidth = g.MeasureString(reading.Number, f.Hero, PointF.Empty, LeftFormat).Width;
          reading.MeasuredFont = f.Hero;
          reading.MeasuredVersion = reading.Version;
        }
        Color ink = feed.HeroTone == WidgetTone.Hot ? theme.Hot : feed.HeroTone == WidgetTone.Warm ? theme.Warm : theme.Text;
        float baseline = hero.Y + f.HeroAscent;
        DrawText(g, reading.Number, f.Hero, ink, new PointF(hero.X - s, hero.Y), theme, transparent);
        if (reading.Unit.Length > 0)
          DrawText(g, reading.Unit, f.HeroUnit, theme.TextTertiary,
            new PointF(hero.X + reading.MeasuredWidth + 3 * s, baseline - f.UnitAscent), theme, transparent);
      }

      if (feed.Spark != null && !layout.Spark.IsEmpty) {
        Color line = feed.HeroTone == WidgetTone.Hot ? theme.Hot : feed.HeroTone == WidgetTone.Warm ? theme.Warm : theme.Signal;
        if (feed.Spark2 != null)
          DrawSpark(g, feed.Spark2, layout.Spark, theme.TextTertiary, s, false, feed.Spark);
        DrawSpark(g, feed.Spark, layout.Spark, line, s, true, feed.Spark2);
      }

      int limit = config.Kind == WidgetKind.Custom ? int.MaxValue : WidgetLayout.MaxRows(config.Size);
      float y = layout.RowsTop;
      int count = 0;
      float right = layout.Size.Width - layout.Padding;
      float contentWidth = layout.Size.Width - 2 * layout.Padding;
      IReadOnlyList<WidgetRow> rows = feed.Rows;
      for (int i = 0; i < rows.Count; i++) {
        WidgetRow row = rows[i];
        if (!row.Shown)
          continue;
        if (row.Heading) {
          y += layout.HeadingHeight;
          continue;
        }
        if (count >= limit)
          break;
        count++;
        Color ink = row.Tone == WidgetTone.Hot ? theme.Hot : row.Tone == WidgetTone.Warm ? theme.Warm : theme.Text;
        float top = RowTextTop(y, layout, f.Value, f);
        DrawText(g, row.Value.Text, f.Value, ink,
          new RectangleF(right - contentWidth * 0.5f, top, contentWidth * 0.5f + 2 * s, f.ValueHeight + 2), RightFormat,
          theme, transparent);
        if (MeterVisible(row, layout))
          DrawMeter(g, MeterRect(layout, y), row.Fraction, theme, s, row.Tone);
        y += layout.RowHeight;
      }
    }

    private static void DrawMeter(Graphics g, RectangleF area, float? fraction, Theme theme, float s, WidgetTone tone) {
      float gap = Math.Max(1f, 2 * s);
      float segment = (area.Width - gap * (MeterSegments - 1)) / MeterSegments;
      float lit = (fraction ?? 0) * MeterSegments;
      Color on = tone == WidgetTone.Hot ? theme.Hot : tone == WidgetTone.Warm ? theme.Warm : theme.Signal;
      SolidBrush off = PaintCache.Brush(theme.SurfaceSunken);
      SmoothingMode smoothing = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.None;
      for (int i = 0; i < MeterSegments; i++) {
        RectangleF cell = new RectangleF(area.X + i * (segment + gap), area.Y, segment, area.Height);
        float amount = Math.Max(0, Math.Min(1, lit - i));
        if (amount <= 0)
          g.FillRectangle(off, cell);
        else if (amount >= 1)
          g.FillRectangle(PaintCache.Brush(on), cell);
        else
          g.FillRectangle(PaintCache.Brush(ColorMath.Lerp(theme.SurfaceSunken, on, amount)), cell);
      }
      g.SmoothingMode = smoothing;
    }

    private void DrawSpark(Graphics g, SparkSeries series, Rectangle area, Color color, float s, bool primary,
      SparkSeries? shared) {
      int count = series.Count;
      if (count < 2)
        return;
      series.Range(out float min, out float max);
      if (shared != null && shared.Count > 1) {
        // Both lines of the network card on one scale.
        shared.Range(out float min2, out float max2);
        min = Math.Min(min, min2);
        max = Math.Max(max, max2);
        min = 0;
      }
      if (points.Length != count)
        points = new PointF[count];
      float dot = 1.5f * s;
      float left = area.X, width = area.Width - dot * 2, top = area.Y + dot, height = area.Height - dot * 2;
      float step = width / (SparkSeries.Capacity - 1);
      float start = left + (SparkSeries.Capacity - count) * step;
      for (int i = 0; i < count; i++) {
        float v = series[i];
        float t = max > min ? (v - min) / (max - min) : 0.5f;
        points[i] = new PointF(start + i * step, top + height * (1 - Math.Max(0, Math.Min(1, t))));
      }
      Pen pen = PaintCache.Pen(color, Math.Max(1f, 1.25f * s));
      g.DrawLines(pen, points);
      if (primary) {
        PointF end = points[count - 1];
        g.FillEllipse(PaintCache.Brush(color), end.X - dot, end.Y - dot, dot * 2, dot * 2);
      }
    }

    // ---- text -----------------------------------------------------------------------

    /// <summary>
    /// Text in a box. Without a card behind it, a soft halo in the opposite
    /// tone keeps it readable on any wallpaper.
    /// </summary>
    private static void DrawText(Graphics g, string text, Font font, Color color, RectangleF box, StringFormat format,
      Theme theme, bool halo) {
      if (halo) {
        SolidBrush shadow = PaintCache.Brush(theme.IsDark ? Color.FromArgb(150, 0, 0, 0) : Color.FromArgb(170, 255, 255, 255));
        RectangleF offset = box;
        offset.Offset(1, 1);
        g.DrawString(text, font, shadow, offset, format);
      }
      g.DrawString(text, font, PaintCache.Brush(color), box, format);
    }

    private static void DrawText(Graphics g, string text, Font font, Color color, PointF at, Theme theme, bool halo) {
      if (halo) {
        SolidBrush shadow = PaintCache.Brush(theme.IsDark ? Color.FromArgb(150, 0, 0, 0) : Color.FromArgb(170, 255, 255, 255));
        g.DrawString(text, font, shadow, new PointF(at.X + 1, at.Y + 1), LeftFormat);
      }
      g.DrawString(text, font, PaintCache.Brush(color), at, LeftFormat);
    }

    public void Dispose() {
      chrome?.Dispose();
      chrome = null;
      fonts?.Dispose();
      fonts = null;
    }
  }
}
