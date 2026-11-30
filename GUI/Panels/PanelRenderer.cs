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
using System.Drawing.Text;
using System.IO;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Panels;

namespace OpenHardwareMonitor.GUI.Panels {

  /// <summary>
  /// Draws a panel document. <see cref="Sample"/> reads every sensor once
  /// per tick and marks only the elements whose picture changed (a reading
  /// that rounds to the same text, a meter that lights the same segments,
  /// stays clean); <see cref="Draw"/> paints the elements that touch a
  /// region. Nothing is allocated per tick: readings are written into
  /// character buffers and drawn glyph by glyph in fixed digit cells (so a
  /// number never shifts sideways), and fonts, colours, paths and scaled
  /// images are made once when the panel is loaded.
  /// </summary>
  internal sealed class PanelRenderer : IDisposable {

    private readonly PanelDocument document;
    private readonly PanelStore? store;
    private readonly State[] states;
    private readonly Color background;
    private ScaledImage? backgroundImage;
    private readonly StringFormat glyphFormat;
    private readonly StringFormat labelFormat;
    private bool fahrenheit;

    /// <param name="sampleMilliseconds">The time between samples, which sizes graph histories.</param>
    public PanelRenderer(PanelDocument document, PanelStore? store, int sampleMilliseconds) {
      this.document = document;
      this.store = store;
      SampleMilliseconds = Math.Max(250, sampleMilliseconds);
      background = Resolve(document.Background, Color.Black);
      glyphFormat = (StringFormat)StringFormat.GenericTypographic.Clone();
      glyphFormat.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoClip |
        StringFormatFlags.NoWrap;
      labelFormat = (StringFormat)StringFormat.GenericTypographic.Clone();
      labelFormat.FormatFlags |= StringFormatFlags.NoClip;
      labelFormat.Trimming = StringTrimming.None;
      if (!string.IsNullOrEmpty(document.BackgroundImage))
        backgroundImage = ScaledImage.From(LoadImage(document.BackgroundImage!));
      states = new State[document.Elements.Count];
      for (int i = 0; i < states.Length; i++)
        states[i] = new State(this, document.Elements[i]);
    }

    public PanelDocument Document {
      get { return document; }
    }

    public int SampleMilliseconds { get; }

    /// <summary>Temperatures in °F (the app setting).</summary>
    public bool Fahrenheit {
      get { return fahrenheit; }
      set {
        if (fahrenheit == value)
          return;
        fahrenheit = value;
        foreach (State s in states)
          s.Dirty = true;
      }
    }

    /// <summary>
    /// Values instead of sensors (off-screen renders and tests). Called once
    /// per sensor element per <see cref="Sample"/>.
    /// </summary>
    public Func<PanelElement, float?>? FakeValues { get; set; }

    /// <summary>The clock time (fixed in renders).</summary>
    public Func<DateTime> Clock { get; set; } = () => DateTime.Now;

    public Color Background {
      get { return background; }
    }

    public int Count {
      get { return states.Length; }
    }

    internal Color Resolve(string? spec, Color fallback) {
      return PanelColor.TryResolve(spec, document.IsDark, out int argb) ? Color.FromArgb(argb) : fallback;
    }

    internal Bitmap? LoadImage(string name) {
      if (store == null)
        return null;
      byte[]? data = store.ReadImage(name);
      if (data == null || PanelImage.Check(data, out _, out _) != null)
        return null;
      try {
        using MemoryStream stream = new MemoryStream(data);
        using Image decoded = Image.FromStream(stream, false, true);
        // A copy that no longer needs the stream, in a fast pixel format.
        Bitmap copy = new Bitmap(decoded.Width, decoded.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (Graphics g = Graphics.FromImage(copy))
          g.DrawImage(decoded, 0, 0, decoded.Width, decoded.Height);
        return copy;
      } catch (Exception ex) when (ex is ArgumentException || ex is OutOfMemoryException ||
        ex is System.Runtime.InteropServices.ExternalException) {
        return null;
      }
    }

    // ---- Binding ----

    /// <summary>Finds the sensors of every element (identifier first, then the default name).</summary>
    public void Bind(IReadOnlyList<ISensor> sensors) {
      foreach (State s in states) {
        s.Sensor = s.Element.UsesSensor ? PanelSensorBinding.Resolve(s.Element.Sensor, sensors) : null;
        s.Dirty = true;
      }
    }

    /// <summary>True when some element has a sensor reference that found no sensor.</summary>
    public bool HasUnbound {
      get {
        foreach (State s in states)
          if (s.Element.UsesSensor && s.Element.Sensor != null && s.Sensor == null)
            return true;
        return false;
      }
    }

    public ISensor? SensorOf(int index) {
      return index >= 0 && index < states.Length ? states[index].Sensor : null;
    }

    // ---- Sampling ----

    /// <summary>Reads every element's value once; returns how many elements need a redraw.</summary>
    public int Sample() {
      DateTime now = Clock();
      int dirty = 0;
      foreach (State s in states) {
        if (s.Element.Hidden)
          continue;
        if (s.Sample(now))
          s.Dirty = true;
        if (s.Dirty)
          dirty++;
      }
      return dirty;
    }

    public bool IsDirty(int index) {
      return states[index].Dirty;
    }

    /// <summary>The area an element paints, in canvas pixels.</summary>
    public RectangleF Bounds(int index) {
      return states[index].Paint;
    }

    public void MarkAllDirty() {
      foreach (State s in states)
        s.Dirty = true;
    }

    public void ClearDirty() {
      foreach (State s in states)
        s.Dirty = false;
    }

    // ---- Drawing ----

    /// <summary>Sets up quality for panel drawing on <paramref name="g"/>.</summary>
    public static void Prepare(Graphics g) {
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.HighQuality;
      g.TextRenderingHint = TextRenderingHint.AntiAlias;
      g.InterpolationMode = InterpolationMode.HighQualityBilinear;
    }

    /// <summary>
    /// Paints the canvas region <paramref name="region"/> (canvas pixels):
    /// the background and every visible element that touches it, in order.
    /// <paramref name="g"/> maps canvas pixels to its device (scale and
    /// offset); <paramref name="scale"/> is that factor, for hairlines.
    /// </summary>
    public void Draw(Graphics g, RectangleF region, float scale) {
      g.FillRectangle(PaintCache.Brush(background), region.X, region.Y, region.Width, region.Height);
      if (backgroundImage != null) {
        RectangleF canvas = new RectangleF(0, 0, document.Width, document.Height);
        backgroundImage.Draw(g, canvas, scale);
      }
      for (int i = 0; i < states.Length; i++) {
        State s = states[i];
        if (s.Element.Hidden || !s.Paint.IntersectsWith(region))
          continue;
        s.Draw(g, scale);
      }
    }

    /// <summary>Paints the whole canvas.</summary>
    public void DrawAll(Graphics g, float scale) {
      Draw(g, new RectangleF(0, 0, document.Width, document.Height), scale);
    }

    public void Dispose() {
      foreach (State s in states)
        s.Dispose();
      backgroundImage?.Dispose();
      glyphFormat.Dispose();
      labelFormat.Dispose();
    }

    // ---- One element ----

    private sealed class State : IDisposable {

      private const int BufferLength = 48;
      private readonly PanelRenderer owner;
      public readonly PanelElement Element;
      public ISensor? Sensor;
      public bool Dirty = true;
      /// <summary>The element rectangle and the area it paints (canvas pixels).</summary>
      public readonly RectangleF Box, Paint;

      private readonly Color baseColor, fill, border, caption, sunken, ink, rule;
      private readonly Color[] thresholdColors;
      private readonly bool hasFill, hasBorder;
      private readonly GlyphFont? font, unitFont, captionFont;
      private readonly GraphicsPath? frame;
      private readonly ScaledImage? image;

      // What is shown now and what was shown at the last change.
      private readonly char[] text = new char[BufferLength];
      private int textLength;
      private string unit = "";
      private int colorIndex = -1;
      private int level = -1;
      private float fraction;
      private float? reading;

      // Graph history: a ring of samples, NaN for no reading.
      private readonly float[]? history;
      private readonly PointF[]? points;
      private int historyCount, historyHead;

      public State(PanelRenderer owner, PanelElement element) {
        this.owner = owner;
        Element = element;
        Box = new RectangleF(element.X, element.Y, Math.Max(1, element.W), Math.Max(1, element.H));
        Paint = RectangleF.Inflate(Box, 2, 2);
        baseColor = owner.Resolve(element.Color, Color.Gray);
        hasFill = element.Fill != null && PanelColor.IsValid(element.Fill);
        hasBorder = element.Border != null && PanelColor.IsValid(element.Border);
        fill = owner.Resolve(element.Fill, Color.Transparent);
        border = owner.Resolve(element.Border, Color.Transparent);
        caption = owner.Resolve("@caption", Color.Gray);
        sunken = owner.Resolve("@sunken", Color.DimGray);
        ink = owner.Resolve("@text", Color.White);
        rule = owner.Resolve("@border", Color.Gray);
        thresholdColors = new Color[element.Thresholds.Count];
        for (int i = 0; i < thresholdColors.Length; i++)
          thresholdColors[i] = owner.Resolve(element.Thresholds[i].Color, baseColor);

        float size = Math.Max(4, element.FontSize);
        FontStyle style = element.Bold ? FontStyle.Bold : FontStyle.Regular;
        switch (element.Type) {
          case PanelElementType.Text:
          case PanelElementType.Clock:
          case PanelElementType.Group:
            font = new GlyphFont(FamilyFor(element.Font), size, style, owner.glyphFormat);
            break;
          case PanelElementType.Value:
            font = new GlyphFont(FamilyFor(element.Font), size, style, owner.glyphFormat);
            unitFont = new GlyphFont(Theme.FigureFamily, Math.Max(4, size * 0.42f), FontStyle.Regular, owner.glyphFormat);
            break;
          case PanelElementType.Gauge:
            font = new GlyphFont(FamilyFor(element.Font), size, style, owner.glyphFormat);
            unitFont = new GlyphFont(Theme.FigureFamily, Math.Max(4, size * 0.42f), FontStyle.Regular, owner.glyphFormat);
            if (!string.IsNullOrEmpty(element.Text))
              captionFont = new GlyphFont(Theme.CaptionFamily, Math.Max(8, Box.Width * 0.045f), FontStyle.Regular,
                owner.glyphFormat);
            break;
          case PanelElementType.Graph:
            if (!string.IsNullOrEmpty(element.Text))
              captionFont = new GlyphFont(FamilyFor(element.Font), size, style, owner.glyphFormat);
            int capacity = Math.Clamp((int)Math.Ceiling(element.Seconds * 1000.0 / owner.SampleMilliseconds) + 1, 2,
              PanelDocument.MaxSeconds * 4 + 1);
            history = new float[capacity];
            points = new PointF[capacity];
            break;
          case PanelElementType.Image:
            if (!string.IsNullOrEmpty(element.Image))
              image = ScaledImage.From(owner.LoadImage(element.Image!));
            break;
        }
        if (element.Type == PanelElementType.Group || element.Type == PanelElementType.Text ||
          element.Type == PanelElementType.Value || element.Type == PanelElementType.Clock ||
          element.Type == PanelElementType.Graph) {
          float radius = Math.Min(element.Type == PanelElementType.Group ? Theme.RadiusModule : Theme.RadiusSmall,
            Math.Min(Box.Width, Box.Height) / 2);
          if ((hasFill || hasBorder) && radius > 0.5f)
            frame = Theme.RoundedRect(Box, radius);
        }
      }

      private static string FamilyFor(string role) {
        switch (role) {
          case "display": return Theme.DisplayFamily;
          case "figure": return Theme.FigureFamily;
          case "caption": return Theme.CaptionFamily;
          case "text": return Theme.TextFamily;
          case "mono": return Theme.MonoFamily;
          case "heading": return Theme.HeadingFamily;
          default: return role;
        }
      }

      private Color Current {
        get { return colorIndex >= 0 && colorIndex < thresholdColors.Length ? thresholdColors[colorIndex] : baseColor; }
      }

      private float? Read() {
        Func<PanelElement, float?>? fake = owner.FakeValues;
        if (fake != null)
          return fake(Element);
        float? v = Sensor?.Value;
        return v.HasValue && float.IsFinite(v.Value) ? v : null;
      }

      private SensorType? Type {
        get { return Sensor?.SensorType ?? Element.Sensor?.Type; }
      }

      /// <summary>Updates the shown state; true when the picture changed.</summary>
      public bool Sample(DateTime now) {
        switch (Element.Type) {
          case PanelElementType.Value:
          case PanelElementType.Gauge:
          case PanelElementType.Bar: {
            float? v = Read();
            reading = v;
            int newColor = PanelColor.ThresholdIndex(Element.Thresholds, v);
            bool changed = newColor != colorIndex;
            colorIndex = newColor;
            if (Element.Type != PanelElementType.Value) {
              float range = Element.Max - Element.Min;
              float f = v.HasValue && range > 0 ? Math.Clamp((v.Value - Element.Min) / range, 0, 1) : 0;
              fraction = f;
              int steps = Element.Type == PanelElementType.Bar
                ? (Element.Segments > 0 ? Element.Segments : 400) : 480;
              int newLevel = v.HasValue ? (int)Math.Round(f * steps) : -1;
              changed |= newLevel != level;
              level = newLevel;
            }
            if (Element.Type != PanelElementType.Bar)
              changed |= FormatReading(v);
            return changed;
          }
          case PanelElementType.Clock: {
            Span<char> buffer = stackalloc char[BufferLength];
            int n = PanelFormat.FormatClock(buffer, now, Element.Text ?? "HH:mm");
            return Store(buffer.Slice(0, n), "");
          }
          case PanelElementType.Graph: {
            float? v = Read();
            reading = v;
            history![historyHead] = v ?? float.NaN;
            historyHead = (historyHead + 1) % history.Length;
            if (historyCount < history.Length)
              historyCount++;
            colorIndex = PanelColor.ThresholdIndex(Element.Thresholds, v);
            return true;
          }
          default:
            return false;
        }
      }

      private bool FormatReading(float? v) {
        Span<char> buffer = stackalloc char[BufferLength];
        int n;
        string newUnit;
        if (v.HasValue) {
          n = PanelFormat.FormatValue(buffer, v.Value, Type, Element.Decimals, owner.fahrenheit, Element.Unit,
            out newUnit);
        } else {
          buffer[0] = '–';
          n = 1;
          newUnit = "";
        }
        return Store(buffer.Slice(0, n), newUnit);
      }

      private bool Store(ReadOnlySpan<char> value, string newUnit) {
        if (value.Length == textLength && string.Equals(newUnit, unit, StringComparison.Ordinal) &&
          value.SequenceEqual(new ReadOnlySpan<char>(text, 0, textLength)))
          return false;
        value.CopyTo(text);
        textLength = value.Length;
        unit = newUnit;
        return true;
      }

      // ---- Painting ----

      public void Draw(Graphics g, float scale) {
        float hairline = 1f / Math.Max(0.01f, scale);
        switch (Element.Type) {
          case PanelElementType.Group: DrawGroup(g, hairline); break;
          case PanelElementType.Text: DrawFrame(g, hairline); DrawLabel(g); break;
          case PanelElementType.Value: DrawFrame(g, hairline); DrawReading(g, Box, Current, true); break;
          case PanelElementType.Clock: DrawFrame(g, hairline); DrawGlyphs(g, font!, baseColor, Box, Element.Align); break;
          case PanelElementType.Bar: DrawBar(g, hairline); break;
          case PanelElementType.Gauge: DrawGauge(g); break;
          case PanelElementType.Graph: DrawGraph(g, hairline); break;
          case PanelElementType.Image: DrawImage(g, hairline, scale); break;
        }
      }

      private void DrawFrame(Graphics g, float hairline) {
        if (frame != null) {
          if (hasFill)
            g.FillPath(PaintCache.Brush(fill), frame);
          if (hasBorder)
            g.DrawPath(PaintCache.Pen(border, hairline), frame);
        } else {
          if (hasFill)
            g.FillRectangle(PaintCache.Brush(fill), Box.X, Box.Y, Box.Width, Box.Height);
          if (hasBorder)
            g.DrawRectangle(PaintCache.Pen(border, hairline), Box.X, Box.Y, Box.Width, Box.Height);
        }
      }

      private void DrawGroup(Graphics g, float hairline) {
        DrawFrame(g, hairline);
        if (!string.IsNullOrEmpty(Element.Text) && font != null && Box.Height > font.Height) {
          float pad = Math.Min(20, Box.Width * 0.05f);
          g.DrawString(Element.Text, font.Font, PaintCache.Brush(baseColor), Box.X + pad, Box.Y + pad * 0.8f,
            owner.glyphFormat);
        }
      }

      private void DrawLabel(Graphics g) {
        if (string.IsNullOrEmpty(Element.Text) || font == null)
          return;
        StringFormat format = owner.labelFormat;
        format.Alignment = Element.Align == "center" ? StringAlignment.Center
          : Element.Align == "right" ? StringAlignment.Far : StringAlignment.Near;
        format.LineAlignment = StringAlignment.Near;
        g.DrawString(Element.Text, font.Font, PaintCache.Brush(baseColor), Box, format);
      }

      /// <summary>The number in fixed digit cells and the unit after it, smaller and quieter.</summary>
      private void DrawReading(Graphics g, RectangleF box, Color color, bool alignToElement) {
        if (font == null || unitFont == null)
          return;
        bool hasUnit = unit.Length > 0;
        float numberWidth = font.Measure(text, textLength);
        float gap = hasUnit ? font.Size * 0.08f : 0;
        float unitWidth = hasUnit ? unitFont.MeasureString(unit) : 0;
        float total = numberWidth + gap + unitWidth;
        string align = alignToElement ? Element.Align : "center";
        float x = align == "center" ? box.X + (box.Width - total) / 2
          : align == "right" ? box.Right - total : box.X;
        float lineTop = box.Y + (box.Height - font.LineHeight) / 2;
        Color shown = reading.HasValue ? color : caption;
        font.Draw(g, text, textLength, x, lineTop, PaintCache.Brush(shown));
        if (hasUnit) {
          // Baselines meet.
          float unitTop = lineTop + font.Ascent - unitFont.Ascent;
          g.DrawString(unit, unitFont.Font, PaintCache.Brush(caption), x + numberWidth + gap, unitTop,
            owner.glyphFormat);
        }
      }

      private void DrawGlyphs(Graphics g, GlyphFont glyphs, Color color, RectangleF box, string align) {
        float width = glyphs.Measure(text, textLength);
        float x = align == "center" ? box.X + (box.Width - width) / 2 : align == "right" ? box.Right - width : box.X;
        float top = box.Y + (box.Height - glyphs.LineHeight) / 2;
        glyphs.Draw(g, text, textLength, x, top, PaintCache.Brush(color));
      }

      private void DrawBar(Graphics g, float hairline) {
        Color track = hasFill ? fill : sunken;
        Color lit = Current;
        int segments = Element.Segments;
        bool vertical = Element.Vertical;
        float length = vertical ? Box.Height : Box.Width;
        if (segments <= 0) {
          g.FillRectangle(PaintCache.Brush(track), Box.X, Box.Y, Box.Width, Box.Height);
          if (level > 0) {
            float l = length * fraction;
            if (vertical)
              g.FillRectangle(PaintCache.Brush(lit), Box.X, Box.Bottom - l, Box.Width, l);
            else
              g.FillRectangle(PaintCache.Brush(lit), Box.X, Box.Y, l, Box.Height);
          }
        } else {
          float gapSize = Math.Max(hairline, Math.Min(4, length / segments * 0.25f));
          float cell = (length - gapSize * (segments - 1)) / segments;
          int litCount = Math.Max(0, level);
          for (int i = 0; i < segments; i++) {
            float start = i * (cell + gapSize);
            Brush brush = PaintCache.Brush(i < litCount ? lit : track);
            if (vertical)
              g.FillRectangle(brush, Box.X, Box.Bottom - start - cell, Box.Width, cell);
            else
              g.FillRectangle(brush, Box.X + start, Box.Y, cell, Box.Height);
          }
        }
        if (hasBorder)
          g.DrawRectangle(PaintCache.Pen(border, hairline), Box.X, Box.Y, Box.Width, Box.Height);
      }

      private const float GaugeStart = 150, GaugeSweep = 240;

      private void DrawGauge(Graphics g) {
        float size = Math.Min(Box.Width, Box.Height);
        float thickness = Element.Thickness > 0 ? Element.Thickness : size * 0.06f;
        float inset = thickness / 2 + 1;
        RectangleF ring = new RectangleF(Box.X + (Box.Width - size) / 2 + inset, Box.Y + (Box.Height - size) / 2 + inset,
          size - 2 * inset, size - 2 * inset);
        if (ring.Width <= 1)
          return;
        Color track = hasFill ? fill : sunken;
        g.DrawArc(PaintCache.Pen(track, thickness), ring, GaugeStart, GaugeSweep);
        if (level > 0)
          g.DrawArc(PaintCache.Pen(Current, thickness), ring, GaugeStart, GaugeSweep * level / 480f);
        // Limit ticks at the ends of the scale.
        RectangleF centre = new RectangleF(ring.X, ring.Y + ring.Height * 0.32f, ring.Width, ring.Height * 0.36f);
        DrawReading(g, centre, reading.HasValue ? ink : caption, false);
        if (captionFont != null && !string.IsNullOrEmpty(Element.Text)) {
          float w = captionFont.MeasureString(Element.Text!);
          g.DrawString(Element.Text, captionFont.Font, PaintCache.Brush(caption), ring.X + (ring.Width - w) / 2,
            ring.Y + ring.Height * 0.68f, owner.glyphFormat);
        }
      }

      private void DrawGraph(Graphics g, float hairline) {
        DrawFrame(g, hairline);
        float pad = Math.Min(8, Math.Min(Box.Width, Box.Height) * 0.08f);
        RectangleF plot = RectangleF.Inflate(Box, -pad, -pad);
        if (captionFont != null && !string.IsNullOrEmpty(Element.Text)) {
          g.DrawString(Element.Text, captionFont.Font, PaintCache.Brush(caption), plot.X, plot.Y, owner.glyphFormat);
          float top = captionFont.LineHeight + pad * 0.5f;
          plot = new RectangleF(plot.X, plot.Y + top, plot.Width, Math.Max(1, plot.Height - top));
        }
        if (history == null || points == null || historyCount == 0 || plot.Width < 2)
          return;
        // The range: fixed, or the readings with a floor for noise.
        float lo = Element.Min, hi = Element.Max;
        if (hi <= lo) {
          lo = float.MaxValue;
          hi = float.MinValue;
          for (int i = 0; i < historyCount; i++) {
            float v = history[i];
            if (float.IsNaN(v))
              continue;
            if (v < lo) lo = v;
            if (v > hi) hi = v;
          }
          if (lo > hi)
            return;
          float lowest = lo;
          float floor = NoiseFloor(Type, hi);
          if (hi - lo < floor) {
            float mid = (hi + lo) / 2;
            lo = mid - floor / 2;
            hi = mid + floor / 2;
          }
          // Readings that are never negative keep zero as the floor.
          if (lo < 0 && lowest >= 0) {
            hi -= lo;
            lo = 0;
          }
        }
        float span = hi - lo;
        if (span <= 0)
          return;
        // A hairline baseline.
        g.DrawLine(PaintCache.Pen(rule, hairline), plot.X, plot.Bottom, plot.Right, plot.Bottom);
        int capacity = history.Length;
        float step = plot.Width / (capacity - 1);
        Pen pen = PaintCache.Pen(Current, Element.Thickness > 0 ? Element.Thickness : 1.5f);
        int run = 0;
        PointF last = PointF.Empty;
        bool haveLast = false;
        // Oldest first; the newest sample sits at the right edge.
        int oldest = (historyHead - historyCount + capacity) % capacity;
        for (int k = 0; k < historyCount; k++) {
          float v = history[(oldest + k) % capacity];
          if (float.IsNaN(v)) {
            Flush(g, pen, run);
            run = 0;
            continue;
          }
          float x = plot.Right - (historyCount - 1 - k) * step;
          float y = plot.Bottom - Math.Clamp((v - lo) / span, 0, 1) * plot.Height;
          points[run++] = new PointF(x, y);
          last = new PointF(x, y);
          haveLast = true;
        }
        Flush(g, pen, run);
        if (haveLast && float.IsFinite(history[(historyHead - 1 + capacity) % capacity])) {
          float r = Math.Max(1.5f, (Element.Thickness > 0 ? Element.Thickness : 1.5f) * 1.5f);
          g.FillEllipse(PaintCache.Brush(Current), last.X - r, last.Y - r, 2 * r, 2 * r);
        }
      }

      private void Flush(Graphics g, Pen pen, int run) {
        if (run >= 2)
          g.DrawLines(pen, new ReadOnlySpan<PointF>(points, 0, run));
      }

      private static float NoiseFloor(SensorType? type, float hi) {
        switch (type) {
          case SensorType.Temperature: return 8;
          case SensorType.Load:
          case SensorType.Control:
          case SensorType.Level:
          case SensorType.Humidity: return 20;
          case SensorType.Throughput: return Math.Max(0.1f, Math.Abs(hi) * 0.2f);
          default: return Math.Max(1, Math.Abs(hi) * 0.1f);
        }
      }

      private void DrawImage(Graphics g, float hairline, float scale) {
        if (image != null) {
          image.Draw(g, Box, scale);
        } else {
          g.DrawRectangle(PaintCache.Pen(caption, hairline), Box.X, Box.Y, Box.Width, Box.Height);
          g.DrawLine(PaintCache.Pen(caption, hairline), Box.X, Box.Y, Box.Right, Box.Bottom);
          g.DrawLine(PaintCache.Pen(caption, hairline), Box.Right, Box.Y, Box.X, Box.Bottom);
        }
      }

      public void Dispose() {
        font?.Dispose();
        unitFont?.Dispose();
        captionFont?.Dispose();
        frame?.Dispose();
        image?.Dispose();
      }
    }
  }

  /// <summary>
  /// A font with measured glyph advances. Digits share the widest digit's
  /// cell, so readings keep their place while they change; every glyph is
  /// drawn from a cached one-character string, so nothing is allocated.
  /// </summary>
  internal sealed class GlyphFont : IDisposable {

    private static readonly string[] Ascii = CreateAscii();
    private static readonly Dictionary<char, string> Others = new Dictionary<char, string>();

    private readonly StringFormat format;
    private readonly float[] advance = new float[128];
    private readonly Dictionary<char, float> otherAdvance = new Dictionary<char, float>();
    private readonly float digitCell;
    // One measuring surface for every font (UI thread only).
    private static Bitmap? measureBitmap;
    private static Graphics? measureGraphics;

    private static Graphics Measuring {
      get {
        if (measureGraphics == null) {
          measureBitmap = new Bitmap(1, 1);
          measureGraphics = Graphics.FromImage(measureBitmap);
          measureGraphics.TextRenderingHint = TextRenderingHint.AntiAlias;
        }
        return measureGraphics;
      }
    }

    public GlyphFont(string family, float pixels, FontStyle style, StringFormat format) {
      this.format = format;
      Font = new Font(family, pixels, style, GraphicsUnit.Pixel);
      Size = pixels;
      FontFamily f = Font.FontFamily;
      float em = f.GetEmHeight(Font.Style);
      Ascent = pixels * f.GetCellAscent(Font.Style) / em;
      LineHeight = pixels * (f.GetCellAscent(Font.Style) + f.GetCellDescent(Font.Style)) / em;
      Height = LineHeight;
      for (int i = 0; i < advance.Length; i++)
        advance[i] = -1;
      float widest = 0;
      for (char c = '0'; c <= '9'; c++)
        widest = Math.Max(widest, Advance(c));
      digitCell = widest;
    }

    public Font Font { get; }
    public float Size { get; }
    public float Ascent { get; }
    public float LineHeight { get; }
    public float Height { get; }

    private static string[] CreateAscii() {
      string[] a = new string[128];
      for (int i = 0; i < a.Length; i++)
        a[i] = ((char)i).ToString();
      return a;
    }

    private static string Glyph(char c) {
      if (c < 128)
        return Ascii[c];
      if (!Others.TryGetValue(c, out string? s)) {
        s = c.ToString();
        Others[c] = s;
      }
      return s;
    }

    private float Advance(char c) {
      if (c < 128) {
        float a = advance[c];
        if (a < 0) {
          a = c == ' ' ? MeasureSpace() : Measuring.MeasureString(Glyph(c), Font, PointF.Empty, format).Width;
          advance[c] = a;
        }
        return a;
      }
      if (!otherAdvance.TryGetValue(c, out float w)) {
        w = Measuring.MeasureString(Glyph(c), Font, PointF.Empty, format).Width;
        otherAdvance[c] = w;
      }
      return w;
    }

    private float MeasureSpace() {
      float two = Measuring.MeasureString("0 0", Font, PointF.Empty, format).Width;
      float none = Measuring.MeasureString("00", Font, PointF.Empty, format).Width;
      return Math.Max(Size * 0.2f, two - none);
    }

    private float CellOf(char c) {
      return c >= '0' && c <= '9' ? digitCell : Advance(c);
    }

    public float Measure(char[] text, int length) {
      float w = 0;
      for (int i = 0; i < length; i++)
        w += CellOf(text[i]);
      return w;
    }

    public float MeasureString(string s) {
      float w = 0;
      foreach (char c in s)
        w += Advance(c);
      return w;
    }

    public void Draw(Graphics g, char[] text, int length, float x, float y, Brush brush) {
      for (int i = 0; i < length; i++) {
        char c = text[i];
        float cell = CellOf(c);
        if (c != ' ') {
          // A digit is centred in its cell.
          float offset = c >= '0' && c <= '9' ? (cell - Advance(c)) / 2 : 0;
          g.DrawString(Glyph(c), Font, brush, x + offset, y, format);
        }
        x += cell;
      }
    }

    public void Dispose() {
      Font.Dispose();
    }
  }
}

namespace OpenHardwareMonitor.GUI.Panels {

  /// <summary>
  /// A user image with a copy scaled to the size it is shown at, made once
  /// per scale, so a tick that redraws something over it copies pixels
  /// instead of resampling the whole image.
  /// </summary>
  internal sealed class ScaledImage : IDisposable {

    private readonly Bitmap source;
    private Bitmap? scaled;
    private SizeF scaledFor;

    private ScaledImage(Bitmap source) {
      this.source = source;
    }

    public static ScaledImage? From(Bitmap? source) {
      return source == null ? null : new ScaledImage(source);
    }

    public void Draw(Graphics g, RectangleF box, float scale) {
      SizeF pixels = new SizeF(box.Width * scale, box.Height * scale);
      int w = (int)Math.Round(pixels.Width), h = (int)Math.Round(pixels.Height);
      if (w < 1 || h < 1)
        return;
      if (scaled == null || scaledFor != pixels) {
        scaled?.Dispose();
        scaled = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (Graphics sg = Graphics.FromImage(scaled)) {
          sg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
          sg.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
          using (System.Drawing.Imaging.ImageAttributes clamp = new System.Drawing.Imaging.ImageAttributes()) {
            clamp.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);
            sg.DrawImage(source, new Rectangle(0, 0, w, h), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, clamp);
          }
        }
        scaledFor = pixels;
      }
      System.Drawing.Drawing2D.InterpolationMode mode = g.InterpolationMode;
      g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
      g.DrawImage(scaled, box);
      g.InterpolationMode = mode;
    }

    public void Dispose() {
      scaled?.Dispose();
      source.Dispose();
    }
  }
}
