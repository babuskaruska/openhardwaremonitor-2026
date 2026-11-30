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
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The thermal map: a schematic side view of the PC with every detected
  /// part coloured by its live temperature against its own limits (cool,
  /// warm, hot in the theme's state colours; warm and hot also hatched, and
  /// every part carries its number, so colour is never the only cue). Parts
  /// without a reading are grey. Hover shows the readings; a click pins
  /// them, with links to the temperature history and the cooling module.
  ///
  /// <para>Geometry is computed once per size. <see cref="UpdateValues"/>
  /// reads the bound sensors and repaints only the parts whose reading
  /// changed (by a degree, a state or 50 RPM); a steady PC repaints nothing
  /// and allocates nothing per tick.</para>
  /// </summary>
  internal sealed class ThermalMapView : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine;
    private const TextFormatFlags WrapFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.WordBreak;
    private const float FanFull = 2000; // RPM for the longest arrow
    private static string TitleText => Tr("Thermal map");
    private static string NoteText => Tr("Live temperatures, now. Each part is coloured against its own limits. A schematic: positions " +
      "are typical, not your exact board, and fan directions are assumed (front in, rear and top out).");

    private Theme theme = Theme.Current;
    private ThermalMapLayout? layout;
    private ThermalReading[] readings = Array.Empty<ThermalReading>();
    private int[] fanRpm = Array.Empty<int>();
    private string[] labels = Array.Empty<string>();
    private Rectangle[] partRects = Array.Empty<Rectangle>();
    private int hover = -1, pinned = -1;
    private Rectangle popover, historyLink, moduleLink;
    private bool fahrenheit;

    // Geometry of the last measure.
    private int layoutWidth = -1, layoutHeight;
    private float scale = 1;
    private PointF origin;
    private Rectangle mapBounds, noteBounds, legendBounds, listBounds;
    private int fontDpi;
    private Font? titleFont, captionFont, smallFont, figureFont, bodyFont, linkFont;
    private Brush? warmHatch, hotHatch, legendWarm, legendHot;
    private Pen? dashPen;
    private Theme? brushTheme;

    public ThermalMapView() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      AccessibleRole = AccessibleRole.Diagram;
      AccessibleName = TitleText;
    }

    /// <summary>"Temperature history" in the readout of a part.</summary>
    public event EventHandler<ISensor>? HistoryRequested;

    /// <summary>A new layout was set; the height may change.</summary>
    public event EventHandler? LayoutChanged;

    /// <summary>"Cooling module" in the readout: a cooling health component id.</summary>
    public event EventHandler<string>? ModuleRequested;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        DisposeBrushes();
        Invalidate();
      }
    }

    /// <summary>Shows temperatures in °F when true.</summary>
    public Func<bool> Fahrenheit { get; set; } = () => false;

    public ThermalMapLayout? MapLayout {
      get { return layout; }
    }

    /// <summary>Places the parts. Readings start unknown until <see cref="UpdateValues"/>.</summary>
    public void SetLayout(ThermalMapLayout? value) {
      layout = value;
      int n = value?.Parts.Count ?? 0;
      readings = new ThermalReading[n];
      fanRpm = new int[n];
      labels = new string[n];
      for (int i = 0; i < n; i++) {
        readings[i] = new ThermalReading(HeatState.Unknown, 0, double.NaN);
        fanRpm[i] = -1;
        labels[i] = "—";
      }
      partRects = new Rectangle[n];
      hover = pinned = -1;
      layoutWidth = -1;
      UpdateValues();
      Invalidate();
      LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Reads every part's sensors; repaints the parts that changed. UI thread, after a poll.</summary>
    public void UpdateValues() {
      if (layout == null)
        return;
      bool f = Fahrenheit();
      bool all = f != fahrenheit;
      fahrenheit = f;
      bool popoverDirty = false, anyChanged = false;
      for (int i = 0; i < layout.Parts.Count; i++) {
        ThermalMapPart part = layout.Parts[i];
        bool changed;
        if (part.Kind == ThermalPartKind.CaseFan) {
          float? rpm = part.Source?.Fan?.Value;
          int q = rpm.HasValue && !float.IsNaN(rpm.Value) ? (int)(Math.Round(rpm.Value / 50) * 50) : -1;
          changed = q != fanRpm[i];
          if (changed || all) {
            fanRpm[i] = q;
            labels[i] = q < 0 ? "—" : q.ToString("#,0", CultureInfo.CurrentCulture);
          }
        } else {
          ThermalReading r = part.Read();
          changed = !r.Equals(readings[i]);
          if (changed || all) {
            readings[i] = r;
            labels[i] = Degrees(r.Temperature);
          }
        }
        if ((changed || all) && layoutWidth > 0) {
          anyChanged = true;
          Invalidate(Rectangle.Inflate(PartArea(i), S(4), S(4)));
          if (i == hover || i == pinned)
            popoverDirty = true;
        }
      }
      if (anyChanged && !listBounds.IsEmpty)
        Invalidate(listBounds);
      if (popoverDirty && !popover.IsEmpty)
        Invalidate(Rectangle.Inflate(popover, S(8), S(8)));
    }

    // ---- sizes ------------------------------------------------------------------------

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      foreach (Font? font in new[] { titleFont, captionFont, smallFont, figureFont, bodyFont, linkFont })
        font?.Dispose();
      int dpi = DeviceDpi;
      fontDpi = dpi;
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, dpi);
      captionFont = Theme.CaptionFont(dpi, 7.5f);
      smallFont = Theme.CaptionFont(dpi, 7f);
      figureFont = Theme.FigureFont(dpi, 10f);
      bodyFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, dpi);
      linkFont = Theme.CreateFont(Theme.SemiboldFamily, 9f, FontStyle.Regular, dpi);
      layoutWidth = -1;
    }

    private void EnsureBrushes() {
      if (brushTheme == theme && warmHatch != null)
        return;
      DisposeBrushes();
      brushTheme = theme;
      warmHatch = new HatchBrush(HatchStyle.WideUpwardDiagonal, Theme.Blend(theme.Surface, theme.Warm, 0.75f),
        Color.Transparent);
      hotHatch = new HatchBrush(HatchStyle.DiagonalCross, Theme.Blend(theme.Surface, theme.Hot, 0.95f),
        Color.Transparent);
      legendWarm = warmHatch;
      legendHot = hotHatch;
      dashPen = new Pen(theme.BorderStrong, Math.Max(1f, S(1))) { DashStyle = DashStyle.Dash };
    }

    private void DisposeBrushes() {
      warmHatch?.Dispose();
      hotHatch?.Dispose();
      dashPen?.Dispose();
      warmHatch = hotHatch = legendWarm = legendHot = null;
      dashPen = null;
      brushTheme = null;
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      fontDpi = 0;
      DisposeBrushes();
      layoutWidth = -1;
      Invalidate();
    }

    /// <summary>The height at a width; also computes the geometry.</summary>
    public int MeasureHeight(int width) {
      if (width == layoutWidth)
        return layoutHeight;
      EnsureFonts();
      int pad = S(Theme.ModulePadding);
      int inner = Math.Max(S(240), width - 2 * pad);
      int y = pad + titleFont!.Height + S(4);
      int noteHeight = TextRenderer.MeasureText(NoteText, bodyFont!, new Size(Math.Min(inner, S(820)), int.MaxValue),
        WrapFlags).Height;
      noteBounds = new Rectangle(pad, y, Math.Min(inner, S(820)), noteHeight);
      y += noteHeight + S(14);

      // The map at most about 1000 px wide (at 100 %); a list of the parts
      // beside it when there is room.
      bool side = inner >= S(1000);
      int listWidth = side ? Math.Max(S(280), Math.Min(S(380), inner - S(1000) - S(24))) : 0;
      int mapWidth = side ? Math.Min(S(1000), inner - listWidth - S(24)) : inner;
      int mapHeight = (int)Math.Round(mapWidth * ThermalMapLayout.Height / ThermalMapLayout.Width);
      mapBounds = new Rectangle(pad, y, mapWidth, mapHeight);
      scale = mapWidth / ThermalMapLayout.Width;
      origin = new PointF(mapBounds.Left, mapBounds.Top);
      listBounds = side ? new Rectangle(mapBounds.Right + S(24), y, listWidth, mapHeight) : Rectangle.Empty;
      y += mapHeight + S(12);
      legendBounds = new Rectangle(pad, y, inner, captionFont!.Height + S(4));
      y += legendBounds.Height + pad;

      if (layout != null)
        for (int i = 0; i < layout.Parts.Count; i++)
          partRects[i] = ToScreen(layout.Parts[i].Outline);
      layoutWidth = width;
      layoutHeight = y;
      popover = Rectangle.Empty;
      return y;
    }

    private Rectangle ToScreen(RectangleF r) {
      return Rectangle.FromLTRB(
        (int)Math.Floor(origin.X + r.Left * scale), (int)Math.Floor(origin.Y + r.Top * scale),
        (int)Math.Ceiling(origin.X + r.Right * scale), (int)Math.Ceiling(origin.Y + r.Bottom * scale));
    }

    private RectangleF ToScreenF(RectangleF r) {
      return new RectangleF(origin.X + r.Left * scale, origin.Y + r.Top * scale, r.Width * scale, r.Height * scale);
    }

    /// <summary>The part and everything drawn for it (labels, arrows), for invalidation.</summary>
    private Rectangle PartArea(int i) {
      ThermalMapPart part = layout!.Parts[i];
      Rectangle r = partRects[i];
      if (part.Kind == ThermalPartKind.CaseFan) {
        int reach = (int)Math.Ceiling(110 * scale) + S(4);
        r = Rectangle.Union(r, new Rectangle(r.X - reach, r.Y - reach, r.Width + 2 * reach, r.Height + 2 * reach));
      } else if (part.Kind == ThermalPartKind.Memory) {
        // The memory label sits above the modules.
        r = Rectangle.Union(r, new Rectangle(r.X - S(60), r.Y - S(22), r.Width + S(120), S(22)));
      }
      return r;
    }

    // ---- painting ---------------------------------------------------------------------

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      EnsureFonts();
      EnsureBrushes();
      if (layoutWidth != Width)
        MeasureHeight(Width);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.Half;

      RectangleF surface = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      using (GraphicsPath path = Theme.RoundedRect(surface, S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(theme.Surface), path);
        g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), path);
      }
      int pad = S(Theme.ModulePadding);
      TextRenderer.DrawText(g, TitleText, titleFont, new Point(pad, pad - S(2)), theme.Text, Flags);
      if (e.ClipRectangle.IntersectsWith(noteBounds))
        TextRenderer.DrawText(g, NoteText, bodyFont, noteBounds, theme.TextSecondary, WrapFlags);

      if (layout == null) {
        TextRenderer.DrawText(g, Tr("Reading the sensors…"), bodyFont, mapBounds, theme.TextTertiary,
          Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        return;
      }
      DrawCase(g);
      foreach (ThermalMapSlot slot in layout.Slots)
        DrawSlot(g, slot);
      for (int i = 0; i < layout.Parts.Count; i++)
        if (e.ClipRectangle.IntersectsWith(Rectangle.Inflate(PartArea(i), S(4), S(4))))
          DrawPart(g, i);
      DrawMemoryLabel(g);
      if (layout.IntegratedGraphics)
        DrawNote(g, new RectangleF(150, 368, 330, 24), Tr("No graphics card: graphics on the processor"));
      if (e.ClipRectangle.IntersectsWith(legendBounds))
        DrawLegend(g);
      if (!listBounds.IsEmpty && e.ClipRectangle.IntersectsWith(listBounds))
        DrawList(g);
      int shown = pinned >= 0 ? pinned : hover;
      if (shown >= 0)
        DrawPopover(g, shown);
      else
        popover = Rectangle.Empty;
    }

    private void DrawCase(Graphics g) {
      float w = Math.Max(1f, S(1));
      using (GraphicsPath path = Theme.RoundedRect(ToScreenF(ThermalMapLayout.Case), S(Theme.RadiusModule)))
        g.DrawPath(PaintCache.Pen(theme.BorderStrong, w), path);
      // The board, a quiet sunken plate with mounting holes.
      RectangleF board = ToScreenF(ThermalMapLayout.Board);
      using (GraphicsPath path = Theme.RoundedRect(board, S(Theme.RadiusSmall)))
        g.FillPath(PaintCache.Brush(Theme.Blend(theme.Surface, theme.SurfaceSunken, 0.55f)), path);
      float hole = Math.Max(3, 9 * scale);
      foreach (PointF p in new[] { new PointF(124, 78), new PointF(616, 78), new PointF(124, 506), new PointF(616, 506) })
        g.DrawEllipse(PaintCache.Pen(theme.BorderStrong, w), origin.X + p.X * scale - hole / 2, origin.Y + p.Y * scale - hole / 2,
          hole, hole);
      // The rear I/O panel and the shroud over the power supply.
      RectangleF io = ToScreenF(new RectangleF(110, 64, 34, 150));
      g.DrawRectangle(PaintCache.Pen(theme.Border, w), io.X, io.Y, io.Width, io.Height);
      float shroud = origin.Y + ThermalMapLayout.ShroudY * scale;
      g.DrawLine(PaintCache.Pen(theme.Border, w), origin.X + 20 * scale, shroud, origin.X + 980 * scale, shroud);
    }

    private void DrawSlot(Graphics g, ThermalMapSlot slot) {
      RectangleF r = ToScreenF(slot.Bounds);
      using (GraphicsPath path = Theme.RoundedRect(r, Math.Min(S(Theme.RadiusSmall), r.Width / 3)))
        g.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, S(1))), path);
    }

    private void DrawNote(Graphics g, RectangleF design, string text) {
      Rectangle r = ToScreen(design);
      TextRenderer.DrawText(g, Theme.Caption(text), smallFont, r, theme.TextTertiary,
        Flags | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
    }

    private Color FillOf(int i) {
      ThermalMapPart part = layout!.Parts[i];
      if (!part.Detected || part.Source!.Temperature == null)
        return theme.SurfaceSunken;
      return ThermalHeat.Fill(readings[i], theme.Surface, theme.SurfaceSunken, theme.Signal, theme.Warm, theme.Hot);
    }

    private void DrawPart(Graphics g, int i) {
      ThermalMapPart part = layout!.Parts[i];
      if (part.Kind == ThermalPartKind.CaseFan) {
        DrawFan(g, i);
        return;
      }
      ThermalReading reading = readings[i];
      bool known = reading.State != HeatState.Unknown;
      Color fill = FillOf(i);
      Color stroke = known ? Theme.Blend(theme.Surface, ThermalHeat.Stroke(reading.State, theme.BorderStrong,
        theme.Signal, theme.Warm, theme.Hot), 0.85f) : theme.BorderStrong;
      bool emphasis = i == hover || i == pinned;
      float w = Math.Max(1f, emphasis ? S(2) : S(1));
      DrawShape(g, part.Bounds, fill, stroke, w, reading.State, known);
      foreach (RectangleF extra in part.Extra)
        DrawShape(g, extra, fill, stroke, w, reading.State, known);

      if (part.Kind == ThermalPartKind.Memory)
        return; // labelled as a group above the modules
      Rectangle r = ToScreen(part.Bounds);
      if (part.Kind == ThermalPartKind.Gpu)
        DrawGpuDetail(g, part);
      if (part.Kind == ThermalPartKind.Cpu)
        DrawCpuDetail(g, part);
      string code = Theme.Caption(part.Code);
      string value = known ? labels[i] : "—";
      Color ink = known ? theme.Text : theme.TextTertiary;
      Size codeSize = TextRenderer.MeasureText(code, captionFont, Size.Empty, Flags);
      Size valueSize = TextRenderer.MeasureText(value, figureFont, Size.Empty, Flags);
      bool stacked = r.Height >= codeSize.Height + valueSize.Height + S(4) && part.Kind != ThermalPartKind.Gpu;
      if (part.Kind == ThermalPartKind.Vrm) {
        // In the top strip of the L.
        r = ToScreen(part.Extra[0]);
        stacked = false;
      }
      bool hatched = reading.State == HeatState.Warm || reading.State == HeatState.Hot;
      if (stacked) {
        int top = r.Top + (r.Height - codeSize.Height - valueSize.Height - S(2)) / 2;
        if (hatched)
          Plate(g, new Rectangle(r.Left + (r.Width - Math.Max(codeSize.Width, valueSize.Width)) / 2, top,
            Math.Max(codeSize.Width, valueSize.Width), codeSize.Height + S(2) + valueSize.Height), fill);
        TextRenderer.DrawText(g, code, captionFont, new Point(r.Left + (r.Width - codeSize.Width) / 2, top),
          known ? theme.TextSecondary : theme.TextTertiary, Flags);
        TextRenderer.DrawText(g, value, figureFont, new Point(r.Left + (r.Width - valueSize.Width) / 2,
          top + codeSize.Height + S(2)), ink, Flags);
      } else {
        int total = codeSize.Width + S(6) + valueSize.Width;
        int left = part.Kind == ThermalPartKind.Gpu ? r.Left + S(10) : r.Left + Math.Max(S(4), (r.Width - total) / 2);
        if (total > r.Width - S(6)) {
          // Too small for both: the number only.
          if (hatched) {
            Size small = TextRenderer.MeasureText(value, captionFont, Size.Empty, Flags);
            Plate(g, new Rectangle(r.Left + (r.Width - small.Width) / 2, r.Top + (r.Height - small.Height) / 2,
              small.Width, small.Height), fill);
          }
          TextRenderer.DrawText(g, value, captionFont, r, ink, Flags | TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter);
          return;
        }
        int midY = r.Top + r.Height / 2;
        if (part.Kind == ThermalPartKind.Gpu)
          midY = r.Top + Math.Max(S(12), (int)(22 * scale));
        if (hatched)
          Plate(g, new Rectangle(left, midY - valueSize.Height / 2, total, valueSize.Height), fill);
        TextRenderer.DrawText(g, code, captionFont, new Point(left, midY - codeSize.Height / 2),
          known ? theme.TextSecondary : theme.TextTertiary, Flags);
        TextRenderer.DrawText(g, value, figureFont, new Point(left + codeSize.Width + S(6), midY - valueSize.Height / 2),
          ink, Flags);
      }
    }

    /// <summary>A solid plate behind a label on a hatched part, so the pattern never crosses the text.</summary>
    private void Plate(Graphics g, Rectangle text, Color fill) {
      Rectangle plate = Rectangle.Inflate(text, S(4), S(1));
      using (GraphicsPath path = Theme.RoundedRect(plate, S(Theme.RadiusSmall)))
        g.FillPath(PaintCache.Brush(Theme.Blend(fill, theme.Surface, 0.6f)), path);
    }

    private void DrawShape(Graphics g, RectangleF design, Color fill, Color stroke, float width, HeatState state,
      bool known) {
      RectangleF r = ToScreenF(design);
      float radius = Math.Min(S(Theme.RadiusSmall + 1), Math.Min(r.Width, r.Height) / 3);
      using (GraphicsPath path = Theme.RoundedRect(r, radius)) {
        g.FillPath(PaintCache.Brush(fill), path);
        if (state == HeatState.Warm)
          g.FillPath(warmHatch!, path);
        else if (state == HeatState.Hot)
          g.FillPath(hotHatch!, path);
        if (known)
          g.DrawPath(PaintCache.Pen(stroke, width), path);
        else
          g.DrawPath(dashPen!, path);
      }
    }

    private void DrawCpuDetail(Graphics g, ThermalMapPart part) {
      // The heat spreader: an inner square.
      RectangleF r = part.Bounds;
      RectangleF inner = ToScreenF(new RectangleF(r.X + 14, r.Y + 14, r.Width - 28, r.Height - 28));
      g.DrawRectangle(PaintCache.Pen(Theme.Blend(theme.Surface, theme.Text, 0.18f), Math.Max(1f, S(1))),
        inner.X, inner.Y, inner.Width, inner.Height);
    }

    private void DrawGpuDetail(Graphics g, ThermalMapPart part) {
      // Two fan rings on the cooler, drawn faintly.
      RectangleF r = part.Bounds;
      float d = r.Height - 22;
      Pen pen = PaintCache.Pen(Theme.Blend(theme.Surface, theme.Text, 0.16f), Math.Max(1f, S(1)));
      for (int k = 0; k < 2; k++) {
        RectangleF ring = ToScreenF(new RectangleF(r.Right - 30 - (k + 1) * (d + 24), r.Y + 12, d, d));
        g.DrawEllipse(pen, ring);
      }
    }

    private void DrawMemoryLabel(Graphics g) {
      // One label above the modules: the warmest module.
      RectangleF group = RectangleF.Empty;
      double warmest = double.NaN;
      HeatState state = HeatState.Unknown;
      for (int i = 0; i < layout!.Parts.Count; i++) {
        ThermalMapPart part = layout.Parts[i];
        if (part.Kind != ThermalPartKind.Memory)
          continue;
        group = group.IsEmpty ? part.Bounds : RectangleF.Union(group, part.Bounds);
        if (readings[i].State != HeatState.Unknown && (double.IsNaN(warmest) || readings[i].Temperature > warmest)) {
          warmest = readings[i].Temperature;
          state = readings[i].State;
        }
      }
      foreach (ThermalMapSlot slot in layout.Slots)
        if (slot.Kind == ThermalPartKind.Memory)
          group = group.IsEmpty ? slot.Bounds : RectangleF.Union(group, slot.Bounds);
      if (group.IsEmpty)
        return;
      Rectangle r = ToScreen(group);
      string code = Theme.Caption("RAM");
      string value = double.IsNaN(warmest) ? "—" : Degrees(warmest);
      Size codeSize = TextRenderer.MeasureText(code, captionFont, Size.Empty, Flags);
      Size valueSize = TextRenderer.MeasureText(value, captionFont, Size.Empty, Flags);
      int total = codeSize.Width + S(4) + valueSize.Width;
      int x = r.Left + (r.Width - total) / 2, y = r.Top - codeSize.Height - S(4);
      TextRenderer.DrawText(g, code, captionFont, new Point(x, y), theme.TextSecondary, Flags);
      TextRenderer.DrawText(g, value, captionFont, new Point(x + codeSize.Width + S(4), y),
        state == HeatState.Unknown ? theme.TextTertiary : theme.Text, Flags);
    }

    private void DrawFan(Graphics g, int i) {
      ThermalMapPart part = layout!.Parts[i];
      RectangleF r = ToScreenF(part.Bounds);
      int rpm = fanRpm[i];
      bool known = rpm >= 0;
      float w = Math.Max(1f, S(1));
      Color ink = known ? theme.TextSecondary : theme.TextTertiary;
      using (GraphicsPath path = Theme.RoundedRect(r, S(Theme.RadiusSmall))) {
        g.FillPath(PaintCache.Brush(known ? theme.Surface : theme.SurfaceSunken), path);
        if (known)
          g.DrawPath(PaintCache.Pen(i == hover || i == pinned ? theme.Text : theme.BorderStrong,
            i == hover || i == pinned ? S(2) : w), path);
        else
          g.DrawPath(dashPen!, path);
      }
      // The fan seen edge-on: its frame split by the hub.
      bool vertical = r.Height > r.Width;
      Pen hub = PaintCache.Pen(ink, w);
      if (vertical)
        g.DrawLine(hub, r.Left + r.Width / 2, r.Top + S(3), r.Left + r.Width / 2, r.Bottom - S(3));
      else
        g.DrawLine(hub, r.Left + S(3), r.Top + r.Height / 2, r.Right - S(3), r.Top + r.Height / 2);

      // Airflow: chevrons along the direction, longer and more of them the faster it spins.
      if (rpm > 0) {
        float strength = Math.Min(1f, rpm / FanFull);
        float length = (40 + 70 * strength) * scale;
        PointF d = part.FlowDirection;
        PointF start, end;
        PointF c = new PointF(r.Left + r.Width / 2, r.Top + r.Height / 2);
        if (part.Airflow == Airflow.Intake) {
          start = new PointF(c.X + d.X * (r.Width / 2 + S(4)), c.Y + d.Y * (r.Height / 2 + S(4)));
          end = new PointF(start.X + d.X * length, start.Y + d.Y * length);
        } else {
          end = new PointF(c.X - d.X * (r.Width / 2 + S(4)), c.Y - d.Y * (r.Height / 2 + S(4)));
          start = new PointF(end.X - d.X * length, end.Y - d.Y * length);
        }
        Color arrow = Theme.Blend(theme.Surface, theme.TextSecondary, 0.45f + 0.45f * strength);
        Pen pen = PaintCache.Pen(arrow, Math.Max(1f, S(1.5f)));
        int chevrons = 1 + (int)Math.Round(2 * strength);
        float size = Math.Max(S(4), 9 * scale);
        for (int k = 0; k < chevrons; k++) {
          float t = (k + 1f) / (chevrons + 0.5f);
          PointF p = new PointF(start.X + (end.X - start.X) * t, start.Y + (end.Y - start.Y) * t);
          // Two strokes behind the tip, at right angles to the flow.
          PointF back = new PointF(p.X - d.X * size, p.Y - d.Y * size);
          PointF side = new PointF(-d.Y * size, d.X * size);
          g.DrawLine(pen, back.X + side.X, back.Y + side.Y, p.X, p.Y);
          g.DrawLine(pen, back.X - side.X, back.Y - side.Y, p.X, p.Y);
        }
        g.DrawLine(PaintCache.Pen(Theme.Blend(theme.Surface, arrow, 0.6f), w), start, end);
      }

      // The RPM beside the fan.
      string text = known ? labels[i] + " RPM" : "—";
      Size size2 = TextRenderer.MeasureText(text, smallFont, Size.Empty, Flags);
      Point at = vertical
        ? new Point(part.Airflow == Airflow.Intake ? (int)r.Left - size2.Width - S(4) : (int)r.Right + S(4),
            (int)(r.Bottom + S(2)))
        : new Point((int)(r.Left + (r.Width - size2.Width) / 2), (int)r.Bottom + S(2));
      if (vertical && part.Airflow == Airflow.Intake)
        at = new Point((int)r.Right - size2.Width, (int)r.Bottom + S(2));
      if (vertical && part.Airflow == Airflow.Exhaust)
        at = new Point((int)r.Left, (int)r.Bottom + S(2));
      TextRenderer.DrawText(g, text, smallFont, at, known ? theme.TextSecondary : theme.TextTertiary, Flags);
    }

    private void DrawLegend(Graphics g) {
      int x = legendBounds.Left, y = legendBounds.Top;
      int box = S(12);
      (string Text, HeatState State)[] items = {
        (Tr("Cool"), HeatState.Cool), (Tr("Warm: near its limit"), HeatState.Warm), (Tr("Hot: at its limit"), HeatState.Hot),
        (Tr("No reading"), HeatState.Unknown)
      };
      foreach ((string text, HeatState state) in items) {
        Rectangle swatch = new Rectangle(x, y + (legendBounds.Height - box) / 2, box, box);
        ThermalReading sample = new ThermalReading(state, 0.6, 50);
        Color fill = ThermalHeat.Fill(sample, theme.Surface, theme.SurfaceSunken, theme.Signal, theme.Warm, theme.Hot);
        g.FillRectangle(PaintCache.Brush(fill), swatch);
        if (state == HeatState.Warm)
          g.FillRectangle(legendWarm!, swatch);
        else if (state == HeatState.Hot)
          g.FillRectangle(legendHot!, swatch);
        if (state == HeatState.Unknown)
          g.DrawRectangle(dashPen!, swatch);
        else
          g.DrawRectangle(PaintCache.Pen(ThermalHeat.Stroke(state, theme.BorderStrong, theme.Signal, theme.Warm, theme.Hot),
            Math.Max(1f, S(1))), swatch);
        string caption = Theme.Caption(text);
        Size size = TextRenderer.MeasureText(caption, captionFont, Size.Empty, Flags);
        TextRenderer.DrawText(g, caption, captionFont, new Point(swatch.Right + S(6),
          y + (legendBounds.Height - size.Height) / 2), theme.TextSecondary, Flags);
        x = swatch.Right + S(6) + size.Width + S(18);
        if (x > legendBounds.Right - S(60))
          break;
      }
    }

    /// <summary>On wide windows: every part with its reading, the warmest first by state.</summary>
    private void DrawList(Graphics g) {
      Rectangle b = listBounds;
      int y = b.Top;
      TextRenderer.DrawText(g, Theme.Caption(Tr("Parts")), captionFont, new Point(b.Left, y), theme.TextTertiary, Flags);
      y += captionFont!.Height + S(8);
      int row = Math.Max(S(24), figureFont!.Height + S(6));
      for (int pass = 3; pass >= 0; pass--) {
        for (int i = 0; i < layout!.Parts.Count; i++) {
          ThermalMapPart part = layout.Parts[i];
          if (part.Kind == ThermalPartKind.CaseFan || !part.Detected || (int)readings[i].State != pass)
            continue;
          if (y + row > b.Bottom)
            return;
          g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), b.Left, y, b.Right, y);
          int dot = S(7);
          Color lamp = ThermalHeat.Stroke(readings[i].State, theme.TextTertiary, theme.Signal, theme.Warm, theme.Hot);
          g.FillRectangle(PaintCache.Brush(lamp), b.Left, y + (row - dot) / 2, dot, dot);
          string value = readings[i].State == HeatState.Unknown ? "—" : labels[i];
          Size valueSize = TextRenderer.MeasureText(value, figureFont, Size.Empty, Flags);
          string word = Theme.Caption(ThermalHeat.Word(readings[i].State));
          Size wordSize = TextRenderer.MeasureText(word, smallFont, Size.Empty, Flags);
          int right = b.Right;
          TextRenderer.DrawText(g, word, smallFont, new Point(right - wordSize.Width, y + (row - wordSize.Height) / 2),
            theme.TextTertiary, Flags);
          right -= S(64);
          TextRenderer.DrawText(g, value, figureFont, new Point(right - valueSize.Width, y + (row - valueSize.Height) / 2),
            readings[i].State == HeatState.Unknown ? theme.TextTertiary : theme.Text, Flags);
          TextRenderer.DrawText(g, part.Name, bodyFont, new Rectangle(b.Left + dot + S(8), y, right - valueSize.Width -
            S(12) - b.Left - dot - S(8), row), theme.TextSecondary, Flags | TextFormatFlags.EndEllipsis |
            TextFormatFlags.VerticalCenter);
          y += row;
        }
      }
    }

    // ---- the readout ------------------------------------------------------------------

    private void DrawPopover(Graphics g, int i) {
      ThermalMapPart part = layout!.Parts[i];
      List<(string Label, string Value)> rows = Rows(i);
      int pad = S(12);
      int width = S(260);
      int lineHeight = bodyFont!.Height + S(4);
      bool history = HistorySensor(part) != null;
      bool module = part.Source?.ComponentId != null;
      int height = pad + titleFont!.Height + S(2) + captionFont!.Height + S(8) + rows.Count * lineHeight +
        (history || module ? S(6) + linkFont!.Height + S(2) : 0) + pad;
      Rectangle anchor = partRects[i];
      int x = anchor.Right + S(10);
      if (x + width > mapBounds.Right)
        x = anchor.Left - S(10) - width;
      if (x < mapBounds.Left)
        x = Math.Max(mapBounds.Left, Math.Min(mapBounds.Right - width, anchor.Left + (anchor.Width - width) / 2));
      int y = Math.Max(mapBounds.Top, Math.Min(anchor.Top, mapBounds.Bottom - height));
      if (x == anchor.Left + (anchor.Width - width) / 2 || (x < anchor.Right && x + width > anchor.Left)) {
        // Overlaps the part: below it, or above.
        y = anchor.Bottom + S(8) + height <= Height - S(8) ? anchor.Bottom + S(8) : Math.Max(S(4), anchor.Top - S(8) - height);
      }
      popover = new Rectangle(x, y, width, height);

      using (GraphicsPath path = Theme.RoundedRect(new RectangleF(x + 0.5f, y + 0.5f, width - 1, height - 1), S(Theme.RadiusModule))) {
        using (GraphicsPath shadow = Theme.RoundedRect(new RectangleF(x + S(1), y + S(3), width, height), S(Theme.RadiusModule)))
          g.FillPath(PaintCache.Brush(Color.FromArgb(theme.IsDark ? 90 : 28, 0, 0, 0)), shadow);
        g.FillPath(PaintCache.Brush(theme.Surface), path);
        g.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, S(1))), path);
      }
      int ty = y + pad;
      TextRenderer.DrawText(g, part.Name, titleFont, new Rectangle(x + pad, ty - S(2), width - 2 * pad, titleFont.Height),
        theme.Text, Flags | TextFormatFlags.EndEllipsis);
      ty += titleFont.Height + S(2);
      ThermalReading r = readings[i];
      string state = part.Kind == ThermalPartKind.CaseFan
        ? (fanRpm[i] < 0 ? Tr("No reading") : part.Airflow == Airflow.Intake ? Tr("Intake (assumed)") : Tr("Exhaust (assumed)"))
        : ThermalHeat.Word(r.State) + (r.HotSpot ? " " + Tr("(hot spot)") : "");
      TextRenderer.DrawText(g, Theme.Caption(state), captionFont, new Point(x + pad, ty),
        part.Kind == ThermalPartKind.CaseFan ? theme.TextTertiary
          : ThermalHeat.Stroke(r.State, theme.TextTertiary, Theme.Blend(theme.Signal, theme.Text, 0.25f),
            Theme.Blend(theme.Warm, theme.Text, 0.25f), Theme.Blend(theme.Hot, theme.Text, 0.2f)), Flags);
      ty += captionFont.Height + S(8);
      foreach ((string label, string value) in rows) {
        TextRenderer.DrawText(g, label, bodyFont, new Point(x + pad, ty), theme.TextTertiary, Flags);
        Size size = TextRenderer.MeasureText(value, bodyFont, Size.Empty, Flags);
        TextRenderer.DrawText(g, value, bodyFont, new Point(x + width - pad - size.Width, ty), theme.Text, Flags);
        ty += lineHeight;
      }
      historyLink = moduleLink = Rectangle.Empty;
      if (history || module) {
        ty += S(6);
        int lx = x + pad;
        if (history) {
          string text = Tr("Temperature history ›");
          Size size = TextRenderer.MeasureText(text, linkFont, Size.Empty, Flags);
          historyLink = new Rectangle(lx, ty, size.Width, size.Height);
          TextRenderer.DrawText(g, text, linkFont, historyLink.Location, theme.Text, Flags);
          lx += size.Width + S(16);
        }
        if (module) {
          string text = Tr("Cooling module ›");
          Size size = TextRenderer.MeasureText(text, linkFont, Size.Empty, Flags);
          moduleLink = new Rectangle(lx, ty, size.Width, size.Height);
          TextRenderer.DrawText(g, text, linkFont, moduleLink.Location, theme.Text, Flags);
        }
      }
    }

    private static ISensor? HistorySensor(ThermalMapPart part) {
      return part.Kind == ThermalPartKind.CaseFan ? part.Source?.Fan : part.Source?.Temperature;
    }

    private List<(string, string)> Rows(int i) {
      ThermalMapPart part = layout!.Parts[i];
      List<(string, string)> rows = new List<(string, string)>();
      ThermalSource? s = part.Source;
      if (part.Kind == ThermalPartKind.CaseFan) {
        rows.Add((Tr("Speed"), fanRpm[i] < 0 ? Tr("No reading") : labels[i] + " RPM"));
        return rows;
      }
      if (s == null || s.Temperature == null) {
        rows.Add((Tr("Temperature"), Tr("No sensor")));
        if (s == null)
          rows.Add((Tr("Detected"), Tr("No")));
        return rows;
      }
      rows.Add((Tr("Temperature"), readings[i].State == HeatState.Unknown ? Tr("No reading") : labels[i]));
      rows.Add((Tr("Warm from"), Degrees(part.WarmAt)));
      rows.Add((Tr("Hot from"), Degrees(part.HotAt)));
      Add(rows, Tr("Hot spot"), s.Secondary, v => Degrees(v));
      Add(rows, Tr("Load"), s.Load, v => v.ToString("0", CultureInfo.CurrentCulture) + " %");
      Add(rows, Tr("Power"), s.Power, v => v.ToString("0", CultureInfo.CurrentCulture) + " W");
      Add(rows, Tr("Fan"), s.Fan, v => v.ToString("#,0", CultureInfo.CurrentCulture) + " RPM");
      return rows;
    }

    private static void Add(List<(string, string)> rows, string label, ISensor? sensor, Func<float, string> format) {
      float? v = sensor?.Value;
      if (v.HasValue && !float.IsNaN(v.Value))
        rows.Add((label, format(v.Value)));
    }

    private string Degrees(double celsius) {
      if (double.IsNaN(celsius))
        return "—";
      return fahrenheit
        ? (celsius * 1.8 + 32).ToString("0", CultureInfo.CurrentCulture) + " °F"
        : celsius.ToString("0", CultureInfo.CurrentCulture) + " °C";
    }

    // ---- mouse ------------------------------------------------------------------------

    private int HitTest(Point p) {
      if (layout == null || !mapBounds.Contains(p) || scale <= 0)
        return -1;
      ThermalMapPart? part = layout.HitTest((p.X - origin.X) / scale, (p.Y - origin.Y) / scale);
      if (part == null)
        return -1;
      for (int i = 0; i < layout.Parts.Count; i++)
        if (ReferenceEquals(layout.Parts[i], part))
          return i;
      return -1;
    }

    private void InvalidateReadout(int i) {
      if (i >= 0 && i < partRects.Length)
        Invalidate(Rectangle.Inflate(PartArea(i), S(4), S(4)));
      if (!popover.IsEmpty)
        Invalidate(Rectangle.Inflate(popover, S(8), S(8)));
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      if (!popover.IsEmpty && popover.Contains(e.Location)) {
        Cursor = historyLink.Contains(e.Location) || moduleLink.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        return;
      }
      int hit = HitTest(e.Location);
      Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
      if (hit == hover)
        return;
      int old = hover;
      hover = hit;
      InvalidateReadout(old);
      InvalidateReadout(hit);
      if (hit >= 0)
        AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      if (hover < 0)
        return;
      int old = hover;
      hover = -1;
      InvalidateReadout(old);
    }

    protected override void OnMouseClick(MouseEventArgs e) {
      base.OnMouseClick(e);
      if (e.Button != MouseButtons.Left || layout == null)
        return;
      int shown = pinned >= 0 ? pinned : hover;
      if (shown >= 0 && !popover.IsEmpty && popover.Contains(e.Location)) {
        ThermalMapPart part = layout.Parts[shown];
        if (historyLink.Contains(e.Location) && HistorySensor(part) is ISensor sensor)
          HistoryRequested?.Invoke(this, sensor);
        else if (moduleLink.Contains(e.Location) && part.Source?.ComponentId is string id)
          ModuleRequested?.Invoke(this, id);
        return;
      }
      int hit = HitTest(e.Location);
      int old = pinned;
      pinned = hit == pinned ? -1 : hit;
      InvalidateReadout(old);
      InvalidateReadout(pinned);
      if (hit < 0)
        Invalidate();
    }

    /// <summary>The pinned or hovered part, for tests and renders.</summary>
    internal void Pin(int index) {
      pinned = index;
      Invalidate();
    }

    protected override AccessibleObject CreateAccessibilityInstance() {
      return new MapAccessible(this);
    }

    /// <summary>Reads the parts and their states to screen readers.</summary>
    private sealed class MapAccessible : ControlAccessibleObject {
      private readonly ThermalMapView owner;

      public MapAccessible(ThermalMapView owner) : base(owner) {
        this.owner = owner;
      }

      public override string? Description {
        get {
          if (owner.layout == null)
            return null;
          List<string> parts = new List<string>();
          for (int i = 0; i < owner.layout.Parts.Count; i++) {
            ThermalMapPart p = owner.layout.Parts[i];
            if (p.Kind == ThermalPartKind.CaseFan || !p.Detected)
              continue;
            parts.Add(p.Name + " " + (owner.readings[i].State == HeatState.Unknown ? Tr("no reading")
              : owner.labels[i] + " " + ThermalHeat.Word(owner.readings[i].State).ToLowerInvariant()));
          }
          return string.Join(", ", parts);
        }
      }
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        foreach (Font? font in new[] { titleFont, captionFont, smallFont, figureFont, bodyFont, linkFont })
          font?.Dispose();
        DisposeBrushes();
      }
      base.Dispose(disposing);
    }
  }
}
