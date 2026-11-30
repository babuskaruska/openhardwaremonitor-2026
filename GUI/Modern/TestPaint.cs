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
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Drawing shared by the Test page's modules and the certificate: state
  /// colours, the caption-code badge, lamps, segmented meters, sparklines,
  /// the progress ring, the core grid and the run charts. Everything takes
  /// a scale (device pixels per logical pixel) so the certificate can be
  /// drawn at any size.
  /// </summary>
  internal static class TestPaint {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine;

    public static Color Tone(Theme t, TestTone tone) {
      switch (tone) {
        case TestTone.Good:
        case TestTone.Running: return t.Signal;
        case TestTone.Warm: return t.Warm;
        case TestTone.Hot: return t.Hot;
        default: return t.TextTertiary;
      }
    }

    /// <summary>Text in a state colour, a little toward ink so captions stay readable.</summary>
    public static Color ToneText(Theme t, TestTone tone) {
      if (tone == TestTone.Neutral)
        return t.TextSecondary;
      return Theme.Blend(Tone(t, tone), t.Text, t.IsDark ? 0.2f : 0.3f);
    }

    /// <summary>The caption code in a hairline box ("CPU", "GPU"); returns its width.</summary>
    public static int Badge(Graphics g, Theme t, string text, Font font, int x, int y, float scale,
      Color? border = null) {
      Size size = TextRenderer.MeasureText(text, font, Size.Empty, Flags);
      int width = Math.Max((int)Math.Round(30 * scale), size.Width + (int)Math.Round(10 * scale));
      Rectangle box = new Rectangle(x, y, width, (int)Math.Round(18 * scale));
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using (GraphicsPath path = Theme.RoundedRect(box, Theme.RadiusSmall * scale))
        g.DrawPath(PaintCache.Pen(border ?? t.BorderStrong, Math.Max(1f, scale)), path);
      g.SmoothingMode = mode;
      TextRenderer.DrawText(g, text, font, box, t.TextSecondary,
        Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
      return width;
    }

    public static int BadgeWidth(string text, Font font, float scale) {
      Size size = TextRenderer.MeasureText(text, font, Size.Empty, Flags);
      return Math.Max((int)Math.Round(30 * scale), size.Width + (int)Math.Round(10 * scale));
    }

    /// <summary>The size of a lamp chip: a tinted hairline box, a square dot and a caption.</summary>
    public static Size LampSize(string text, Font font, float scale) {
      Size size = TextRenderer.MeasureText(Theme.Caption(text), font, Size.Empty, Flags);
      return new Size((int)Math.Ceiling(8 * scale + 6 * scale + 7 * scale + size.Width + 9 * scale),
        (int)Math.Ceiling(font.Height + 8 * scale));
    }

    public static void LampChip(Graphics g, Theme t, Rectangle chip, string text, Font font, TestTone tone,
      Color behind, float scale) {
      Color tint = Tone(t, tone);
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using (GraphicsPath path = Theme.RoundedRect(chip, Theme.RadiusSmall * scale)) {
        g.FillPath(PaintCache.Brush(Theme.Blend(behind, tint, t.IsDark ? 0.10f : 0.07f)), path);
        g.DrawPath(PaintCache.Pen(Theme.Blend(behind, tint, 0.55f), Math.Max(1f, scale)), path);
      }
      g.SmoothingMode = mode;
      float dot = 6 * scale;
      g.FillRectangle(PaintCache.Brush(tint), chip.Left + 8 * scale, chip.Top + (chip.Height - dot) / 2, dot, dot);
      string caption = Theme.Caption(text);
      Size size = TextRenderer.MeasureText(caption, font, Size.Empty, Flags);
      TextRenderer.DrawText(g, caption, font, new Point((int)(chip.Left + 8 * scale + dot + 7 * scale),
        chip.Top + (chip.Height - size.Height) / 2), tone == TestTone.Neutral ? t.TextSecondary : ToneText(t, tone), Flags);
    }

    /// <summary>A small square lamp before a line of text.</summary>
    public static void Dot(Graphics g, Color color, int x, int textTop, Font font, float scale) {
      int dot = (int)Math.Round(6 * scale);
      g.FillRectangle(PaintCache.Brush(color), x, textTop + (font.Height - dot) / 2 + (int)Math.Round(scale), dot, dot);
    }

    /// <summary>A segmented meter: lit segments in the state colour, the rest sunken.</summary>
    public static void Meter(Graphics g, Theme t, Rectangle bounds, double fraction, int segments, Color lit,
      float scale) {
      if (bounds.Width <= 0 || segments <= 0)
        return;
      float gap = Math.Max(1f, 2 * scale);
      float width = (bounds.Width - gap * (segments - 1)) / segments;
      if (width < 1)
        return;
      int on = (int)Math.Round(Math.Max(0, Math.Min(1, double.IsNaN(fraction) ? 0 : fraction)) * segments);
      if (on == 0 && fraction > 0)
        on = 1;
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.None;
      for (int i = 0; i < segments; i++) {
        float x = bounds.Left + i * (width + gap);
        g.FillRectangle(PaintCache.Brush(i < on ? lit : t.SurfaceSunken), x, bounds.Top, width, bounds.Height);
      }
      g.SmoothingMode = mode;
    }

    /// <summary>
    /// A sparkline of a history, oldest left: a 1.25 px line in
    /// <paramref name="color"/> and a "now" dot. A single point draws only
    /// the dot. The range never shrinks below <paramref name="floorFraction"/>
    /// of the values, so run-to-run noise is not drawn as drama.
    /// </summary>
    public static void Sparkline(Graphics g, Theme t, RectangleF r, IReadOnlyList<float> values, Color color,
      float scale, float floorFraction = 0.10f) {
      List<PointF> points = new List<PointF>();
      double min = double.MaxValue, max = double.MinValue;
      int n = values.Count;
      for (int i = 0; i < n; i++) {
        if (float.IsNaN(values[i]))
          continue;
        min = Math.Min(min, values[i]);
        max = Math.Max(max, values[i]);
      }
      if (min > max)
        return;
      double floor = Math.Max(Math.Abs(max) * floorFraction, 1e-6);
      if (max - min < floor) {
        double mid = (max + min) / 2;
        min = mid - floor / 2;
        max = mid + floor / 2;
      }
      for (int i = 0; i < n; i++) {
        if (float.IsNaN(values[i]))
          continue;
        float x = n == 1 ? r.Right : r.Left + r.Width * i / (n - 1);
        float y = r.Bottom - (float)((values[i] - min) / (max - min)) * r.Height;
        points.Add(new PointF(x, y));
      }
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      if (points.Count >= 2)
        using (Pen pen = new Pen(color, Math.Max(1f, 1.25f * scale)) { LineJoin = LineJoin.Round })
          g.DrawLines(pen, points.ToArray());
      PointF now = points[points.Count - 1];
      float dot = 3 * scale;
      g.FillEllipse(PaintCache.Brush(color), now.X - dot, now.Y - dot, 2 * dot, 2 * dot);
      g.SmoothingMode = mode;
    }

    /// <summary>
    /// The progress of a run as a ring of tick marks, like the bezel of a
    /// stopwatch: one tick per minute up to an hour (one per two minutes
    /// beyond), lit in the state colour up to the progress.
    /// </summary>
    public static void Ring(Graphics g, Theme t, RectangleF r, double progress, int ticks, Color lit, Color behind,
      float scale) {
      ticks = Math.Max(12, Math.Min(120, ticks));
      float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
      float outer = Math.Min(r.Width, r.Height) / 2;
      float inner = outer - 12 * scale;
      int on = (int)Math.Floor(Math.Max(0, Math.Min(1, progress)) * ticks + 1e-6);
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      float width = Math.Max(1.5f, Math.Min(4f * scale, (float)(2 * Math.PI * outer / ticks) * 0.42f));
      using (Pen off = new Pen(t.SurfaceSunken, width) { StartCap = LineCap.Flat, EndCap = LineCap.Flat })
      using (Pen onPen = new Pen(lit, width) { StartCap = LineCap.Flat, EndCap = LineCap.Flat }) {
        for (int i = 0; i < ticks; i++) {
          double a = -Math.PI / 2 + 2 * Math.PI * (i + 0.5) / ticks;
          float cos = (float)Math.Cos(a), sin = (float)Math.Sin(a);
          bool major = ticks >= 24 && i % (ticks / 12 == 0 ? 1 : ticks / 12) == 0;
          float start = major ? inner - 3 * scale : inner;
          g.DrawLine(i < on ? onPen : off, cx + cos * start, cy + sin * start, cx + cos * outer, cy + sin * outer);
        }
      }
      g.SmoothingMode = mode;
    }

    /// <summary>
    /// The cores of a core-by-core run as a grid of cells: waiting (sunken),
    /// done (signal), under test (ink frame) and failed (red). Returns the
    /// height used.
    /// </summary>
    public static int CoreGrid(Graphics? g, Theme t, Rectangle area, int[] states, IReadOnlyList<string>? kinds,
      Font numberFont, Font kindFont, float scale) {
      int n = states.Length;
      if (n == 0)
        return 0;
      int cell = (int)Math.Round(40 * scale), gap = (int)Math.Round(6 * scale);
      int columns = Math.Max(1, Math.Min(n, (area.Width + gap) / (cell + gap)));
      // Keep P- and E-cores apart when they would share a row anyway.
      int rows = (n + columns - 1) / columns;
      int height = rows * cell + (rows - 1) * gap;
      if (g == null)
        return height;
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      for (int i = 0; i < n; i++) {
        int col = i % columns, row = i / columns;
        Rectangle box = new Rectangle(area.Left + col * (cell + gap), area.Top + row * (cell + gap), cell, cell);
        RectangleF shape = new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1);
        Color fill, text, frame = Color.Empty;
        switch (states[i]) {
          case 1:
            fill = Theme.Blend(t.Surface, t.Signal, t.IsDark ? 0.22f : 0.16f);
            text = ToneText(t, TestTone.Good);
            break;
          case 2:
            fill = t.Surface;
            text = t.Text;
            frame = t.Accent;
            break;
          case 3:
            fill = t.Hot;
            text = t.OnAccent;
            break;
          default:
            fill = t.SurfaceSunken;
            text = t.TextTertiary;
            break;
        }
        using (GraphicsPath path = Theme.RoundedRect(shape, Theme.RadiusSmall * scale)) {
          g.FillPath(PaintCache.Brush(fill), path);
          if (!frame.IsEmpty)
            g.DrawPath(PaintCache.Pen(frame, Math.Max(1.5f, 1.5f * scale)), path);
        }
        string number = TestText.CoreNumber(i, kinds).ToString(CultureInfo.CurrentCulture);
        string kind = kinds != null && i < kinds.Count ? kinds[i] : "";
        int numberTop = box.Top + (cell - numberFont.Height - (kind.Length > 0 ? kindFont.Height : 0)) / 2;
        TextRenderer.DrawText(g, number, numberFont, new Rectangle(box.Left, numberTop, cell, numberFont.Height), text,
          Flags | TextFormatFlags.HorizontalCenter);
        if (kind.Length > 0)
          TextRenderer.DrawText(g, TrF("{0}-CORE", kind), kindFont,
            new Rectangle(box.Left, numberTop + numberFont.Height - (int)Math.Round(scale), cell, kindFont.Height),
            states[i] == 3 ? t.OnAccent : states[i] == 0 ? t.TextTertiary : Theme.Blend(text, fill, 0.25f),
            Flags | TextFormatFlags.HorizontalCenter);
      }
      g.SmoothingMode = mode;
      return height;
    }

    /// <summary>One core cell without a number, for the legend.</summary>
    public static void CoreSwatch(Graphics g, Theme t, Rectangle box, int state, float scale) {
      Color fill = state == 1 ? Theme.Blend(t.Surface, t.Signal, t.IsDark ? 0.22f : 0.16f)
        : state == 2 ? t.Surface : state == 3 ? t.Hot : t.SurfaceSunken;
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using (GraphicsPath path = Theme.RoundedRect(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1),
        Theme.RadiusSmall * scale)) {
        g.FillPath(PaintCache.Brush(fill), path);
        if (state == 2)
          g.DrawPath(PaintCache.Pen(t.Accent, Math.Max(1.5f, 1.5f * scale)), path);
        if (state == 1)
          g.DrawPath(PaintCache.Pen(Theme.Blend(t.Surface, t.Signal, 0.5f), Math.Max(1f, scale)), path);
      }
      g.SmoothingMode = mode;
    }

    /// <summary>The colours of several lines in one chart: signal first, then quieter tones, never rainbow.</summary>
    public static Color SeriesColor(Theme t, int index) {
      switch (index) {
        case 0: return t.Signal;
        case 1: return t.IsDark ? Theme.Blend(t.Surface, t.Text, 0.78f) : Theme.Blend(t.Surface, t.Text, 0.72f);
        case 2: return Theme.Blend(t.Surface, t.Signal, 0.48f);
        default: return t.TextTertiary;
      }
    }

    /// <summary>
    /// One chart of a run: the series of one group (temperatures, power,
    /// clocks) over time, a hairline grid, round value steps, minute marks,
    /// an optional limit drawn as a red hairline with the zone past it
    /// tinted, and a legend with the current values.
    /// </summary>
    public static void RunChart(Graphics g, Theme t, Rectangle area, string title, IReadOnlyList<StressSeries> series,
      double? limit, double totalSeconds, bool fahrenheit, Font titleFont, Font axisFont, Font legendFont,
      float scale, bool showNow = true) {
      int pad = (int)Math.Round(12 * scale);
      // Head: title, then one legend entry per series with its value now.
      TextRenderer.DrawText(g, Theme.Caption(title), titleFont, new Point(area.Left, area.Top), t.TextTertiary, Flags);
      int legendY = area.Top + titleFont.Height + (int)Math.Round(4 * scale);
      int lx = area.Left;
      for (int i = 0; i < series.Count; i++) {
        SeriesStats stats = TestText.Stats(series[i].Values);
        string label = TestText.SeriesLabel(series[i]) + " " + TestText.Reading(showNow ? stats.Last : stats.Max, series[i].Unit, fahrenheit);
        Size size = TextRenderer.MeasureText(label, legendFont, Size.Empty, Flags);
        int sw = (int)Math.Round(10 * scale);
        if (lx + sw + 6 * scale + size.Width > area.Right && lx > area.Left)
          break;
        int ly = legendY + legendFont.Height / 2;
        g.FillRectangle(PaintCache.Brush(SeriesColor(t, i)), lx, ly - (int)Math.Round(scale), sw,
          Math.Max(2, (int)Math.Round(2 * scale)));
        TextRenderer.DrawText(g, label, legendFont, new Point(lx + sw + (int)Math.Round(6 * scale), legendY),
          t.TextSecondary, Flags);
        lx += sw + (int)Math.Round(6 * scale) + size.Width + (int)Math.Round(14 * scale);
      }

      int axisWidth = TextRenderer.MeasureText("8888", axisFont, Size.Empty, Flags).Width + (int)Math.Round(6 * scale);
      Rectangle plot = Rectangle.FromLTRB(area.Left + axisWidth, legendY + legendFont.Height + pad,
        area.Right - (int)Math.Round(4 * scale), area.Bottom - axisFont.Height - (int)Math.Round(6 * scale));
      if (plot.Width < 20 || plot.Height < 20)
        return;

      // Values: around the data (and the limit when near), never narrower
      // than the noise floor of the group.
      double min = double.MaxValue, max = double.MinValue;
      int longest = 0;
      foreach (StressSeries s in series) {
        SeriesStats stats = TestText.Stats(s.Values);
        if (stats.Count == 0)
          continue;
        min = Math.Min(min, stats.Min);
        max = Math.Max(max, stats.Max);
        longest = Math.Max(longest, s.Values.Count);
      }
      bool temp = series.Count > 0 && series[0].Unit == "°C";
      Func<double, double> show = v => temp ? TestText.ToDisplayTemperature(v, fahrenheit) : v;
      SmoothingMode mode = g.SmoothingMode;
      Color guide = Theme.Blend(t.Surface, t.Border, t.IsDark ? 0.9f : 0.8f);
      if (min > max) {
        TextRenderer.DrawText(g, Tr("Waiting for readings"), legendFont, plot, t.TextTertiary,
          Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        return;
      }
      if (limit is double l && l < max + (max - min + 10) * 0.6 && l > min)
        max = Math.Max(max, l);
      double lo = show(min), hi = show(max);
      // The noise floor of each kind of reading, so jitter is not drawn as drama.
      string unit = series.Count > 0 ? series[0].Unit : "";
      double floor = temp ? (fahrenheit ? 14.4 : 8)
        : unit == "MHz" ? Math.Max(hi * 0.06, 200)
        : unit == "W" ? Math.Max(hi * 0.25, 20)
        : unit == "RPM" ? Math.Max(hi * 0.2, 300)
        : Math.Max(hi * 0.2, 1);
      if (hi - lo < floor) {
        double mid = (hi + lo) / 2;
        lo = mid - floor / 2;
        hi = mid + floor / 2;
      }
      double step = EnergyText.NiceStep((hi - lo) / 3);
      double low = Math.Floor(lo / step) * step, high = Math.Ceiling(hi / step) * step;
      if (!temp && low < 0)
        low = 0;
      if (high - low < step * 2)
        high = low + step * 2;
      float Y(double v) {
        return plot.Bottom - (float)((show(v) - low) / (high - low)) * plot.Height;
      }

      double seconds = Math.Max(Math.Max(totalSeconds, longest), 60);
      float X(double second) {
        return plot.Left + (float)(second / seconds) * plot.Width;
      }

      g.SmoothingMode = SmoothingMode.None;
      Pen guidePen = PaintCache.Pen(guide, Math.Max(1f, scale));
      for (double v = low; v <= high + step / 2; v += step) {
        int y = (int)Math.Round(plot.Bottom - (v - low) / (high - low) * plot.Height);
        g.DrawLine(guidePen, plot.Left, y, plot.Right, y);
        string label = v.ToString(Math.Abs(step) < 1 ? "0.0" : "N0", CultureInfo.CurrentCulture);
        Size size = TextRenderer.MeasureText(label, axisFont, Size.Empty, Flags);
        TextRenderer.DrawText(g, label, axisFont, new Point(plot.Left - (int)Math.Round(6 * scale) - size.Width,
          y - size.Height / 2), t.TextTertiary, Flags);
      }
      // Minute marks along the bottom: a round step that leaves room for the labels.
      double minutes = seconds / 60;
      double[] steps = { 1, 2, 5, 10, 15, 30, 60, 120 };
      double mstep = steps[steps.Length - 1];
      int room = TextRenderer.MeasureText("60 min", axisFont, Size.Empty, Flags).Width + (int)Math.Round(16 * scale);
      foreach (double candidate in steps)
        if (plot.Width * candidate / minutes >= room) {
          mstep = candidate;
          break;
        }
      for (double m = 0; m <= minutes + 1e-6; m += mstep) {
        int x = (int)Math.Round(X(m * 60));
        g.DrawLine(guidePen, x, plot.Bottom, x, plot.Bottom + (int)Math.Round(3 * scale));
        string label = m == 0 ? "0" : m.ToString("0", CultureInfo.CurrentCulture) + TestText.Space + "min";
        Size size = TextRenderer.MeasureText(label, axisFont, Size.Empty, Flags);
        int lx2 = Math.Min(plot.Right - size.Width, Math.Max(plot.Left, x - size.Width / 2));
        TextRenderer.DrawText(g, label, axisFont, new Point(lx2, plot.Bottom + (int)Math.Round(5 * scale)),
          t.TextTertiary, Flags);
      }

      // The limit: the zone past it tinted, the line in red.
      if (limit is double lim && show(lim) <= high && show(lim) >= low) {
        float ly2 = Y(lim);
        g.FillRectangle(PaintCache.Brush(Theme.Blend(t.Surface, t.Hot, t.IsDark ? 0.10f : 0.06f)),
          plot.Left, plot.Top, plot.Width, ly2 - plot.Top);
        using (Pen pen = new Pen(Theme.Blend(t.Surface, t.Hot, 0.75f), Math.Max(1f, scale)) {
          DashStyle = DashStyle.Dash
        })
          g.DrawLine(pen, plot.Left, ly2, plot.Right, ly2);
        string text = TrF("LIMIT {0}", TestText.Reading(lim, "°C", fahrenheit));
        Size size = TextRenderer.MeasureText(text, axisFont, Size.Empty, Flags);
        TextRenderer.DrawText(g, text, axisFont, new Point(plot.Right - size.Width - (int)Math.Round(2 * scale),
          (int)ly2 - size.Height - (int)Math.Round(2 * scale)), ToneText(t, TestTone.Hot), Flags);
      }

      g.SmoothingMode = SmoothingMode.AntiAlias;
      for (int i = series.Count - 1; i >= 0; i--) {
        IReadOnlyList<float> values = series[i].Values;
        Color color = SeriesColor(t, i);
        using (Pen pen = new Pen(color, Math.Max(1f, 1.4f * scale)) { LineJoin = LineJoin.Round }) {
          List<PointF> run = new List<PointF>();
          // Thin a long run to about one point per pixel.
          int stride = Math.Max(1, values.Count / Math.Max(1, plot.Width));
          PointF last = PointF.Empty;
          bool any = false;
          for (int s = 0; s < values.Count; s += stride) {
            float v = values[s];
            if (float.IsNaN(v) || float.IsInfinity(v)) {
              if (run.Count >= 2)
                g.DrawLines(pen, run.ToArray());
              run.Clear();
              continue;
            }
            PointF p = new PointF(X(s), Math.Max(plot.Top, Math.Min(plot.Bottom, Y(v))));
            run.Add(p);
            last = p;
            any = true;
          }
          if (run.Count >= 2)
            g.DrawLines(pen, run.ToArray());
          if (any && showNow) {
            float dot = 3 * scale;
            g.FillEllipse(PaintCache.Brush(color), last.X - dot, last.Y - dot, 2 * dot, 2 * dot);
          }
        }
      }
      g.SmoothingMode = mode;
    }

    /// <summary>The series of a run grouped for charts, temperature first; each group at most three lines.</summary>
    public static List<(string Group, List<StressSeries> Series)> ChartGroups(IReadOnlyList<StressSeries> series) {
      List<(string Group, List<StressSeries> Series)> groups = new List<(string, List<StressSeries>)>();
      foreach (StressSeries s in series) {
        // Readings this PC does not have (no sensor, no graphics card in the test) get no chart.
        if (s.Id == "memory-used" || TestText.Stats(s.Values).Count == 0)
          continue;
        string group = TestText.SeriesGroup(s);
        int index = groups.FindIndex(x => x.Group == group);
        if (index < 0) {
          groups.Add((group, new List<StressSeries>()));
          index = groups.Count - 1;
        }
        if (groups[index].Series.Count < 3)
          groups[index].Series.Add(s);
      }
      groups.Sort((a, b) => TestText.GroupOrder(a.Group).CompareTo(TestText.GroupOrder(b.Group)));
      return groups;
    }

    /// <summary>
    /// A row of figures, each a caption over a number with its unit; the
    /// number can take a state colour. Returns the height.
    /// </summary>
    public static void Figure(Graphics g, Theme t, Rectangle cell, string caption, string number, string unit,
      Color color, Font captionFont, Font numberFont, Font unitFont, float scale, string? detail = null,
      Font? detailFont = null, Color? detailColor = null) {
      TextRenderer.DrawText(g, Theme.Caption(caption), captionFont,
        new Rectangle(cell.Left, cell.Top, cell.Width, captionFont.Height), t.TextTertiary,
        Flags | TextFormatFlags.EndEllipsis);
      int y = cell.Top + captionFont.Height + (int)Math.Round(4 * scale);
      Size size = TextRenderer.MeasureText(number, numberFont, Size.Empty, Flags);
      TextRenderer.DrawText(g, number, numberFont, new Point(cell.Left, y), color, Flags);
      if (unit.Length > 0) {
        float baseline = y + Theme.Ascent(numberFont);
        TextRenderer.DrawText(g, unit, unitFont, new Point(cell.Left + size.Width + (int)Math.Round(4 * scale),
          (int)Math.Round(baseline - Theme.Ascent(unitFont))), t.TextTertiary, Flags);
      }
      if (detail != null && detailFont != null)
        TextRenderer.DrawText(g, detail, detailFont,
          new Rectangle(cell.Left, y + numberFont.Height + (int)Math.Round(2 * scale), cell.Width, detailFont.Height),
          detailColor ?? t.TextTertiary, Flags | TextFormatFlags.EndEllipsis);
    }
  }
}
