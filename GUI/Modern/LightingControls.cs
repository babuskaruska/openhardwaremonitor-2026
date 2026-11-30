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
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Lighting;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// A one-click effect preset: a small live strip showing the effect and its
  /// name. Temperature and Load tiles play a demonstration sensor so the
  /// tile shows what the effect does.
  /// </summary>
  internal sealed class EffectTile : ModernControl {

    private static readonly LightingDevice DemoStrip = new LightingDevice("demo", "demo", "",
      LightingDeviceKind.LedStrip, new[] { new LightingZone("Strip", LightingZoneShape.Linear, 12) });

    private readonly RgbColor[] colors = new RgbColor[12];
    private readonly EffectState state = new EffectState();
    private readonly AnimatedValue selection;
    private LightingEffect effect = LightingEffect.Off;
    private bool selected;

    public EffectTile(LightingEffectKind kind, string label) {
      Kind = kind;
      Text = label;
      AccessibleName = label;
      AccessibleRole = AccessibleRole.RadioButton;
      selection = new AnimatedValue(this, 0.22f);
      selection.Set(0);
      Cursor = Cursors.Hand;
    }

    public LightingEffectKind Kind { get; }

    public bool Selected {
      get { return selected; }
      set {
        if (selected == value)
          return;
        selected = value;
        selection.Set(value ? 1 : 0);
        AccessibleDescription = value ? Tr("Selected") : null;
        Invalidate();
      }
    }

    /// <summary>The effect being edited; the tile shows it with its own kind.</summary>
    public LightingEffect Effect {
      get { return effect; }
      set {
        effect = value.Kind == Kind ? value : value.WithKind(Kind).WithBrightness(Math.Max(0.6f, value.Brightness));
        state.Reset();
        Invalidate();
      }
    }

    private RectangleF StripBounds {
      get { return new RectangleF(S(10), S(10), Width - S(20), S(26)); }
    }

    /// <summary>Re-renders for time <paramref name="time"/>; repaints only when a colour changed.</summary>
    public void Tick(double time) {
      LightingSensorSnapshot demo = Demo(time);
      Span<RgbColor> next = stackalloc RgbColor[colors.Length];
      EffectRenderer.Render(effect, DemoStrip, time, demo, state, next);
      if (next.SequenceEqual(colors))
        return;
      next.CopyTo(colors);
      Invalidate(Rectangle.Ceiling(StripBounds));
    }

    private LightingSensorSnapshot Demo(double time) {
      float wave = (float)(0.5 + 0.5 * Math.Sin(time * 0.7));
      float value = effect.Low + (effect.High - effect.Low) * (0.05f + 0.9f * wave);
      return new LightingSensorSnapshot(new Dictionary<string, float> { ["demo"] = value }, "demo", "demo");
    }

    public override Size GetPreferredSize(Size proposedSize) {
      return new Size((int)Math.Round(S(104)), (int)Math.Round(S(70)));
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      PaintBackground(g);
      float sel = selection.Value, h = Hover.Value;
      RectangleF bounds = new RectangleF(S(1), S(1), Width - S(2), Height - S(2));
      bounds.Inflate(-S(1.5f) * Press.Value, -S(1.5f) * Press.Value);
      Color fill = ColorMath.Lerp(Theme.Blend(Behind, Theme.SurfaceSunken, 0.6f), Theme.SurfaceSunken, h);
      fill = ColorMath.Lerp(fill, Theme.Blend(Behind, Theme.Accent, Theme.IsDark ? 0.16f : 0.08f), sel);
      using (GraphicsPath path = Theme.RoundedRect(bounds, S(Theme.RadiusControl)))
      using (SolidBrush brush = new SolidBrush(fill)) {
        g.FillPath(brush, path);
        if (sel > 0.01f)
          using (Pen pen = new Pen(ColorMath.WithAlpha(Theme.Accent, sel), S(2)))
            g.DrawPath(pen, path);
      }
      RectangleF strip = StripBounds;
      using (GraphicsPath path = Theme.RoundedRect(strip, S(Theme.RadiusSmall)))
      using (SolidBrush brush = new SolidBrush(LightingStyle.Stage(Theme)))
        g.FillPath(brush, path);
      LedPreview.Draw(g, RectangleF.Inflate(strip, S(2), S(4)), DemoStrip, colors, Theme, DeviceDpi / 96f, false);
      TextRenderer.DrawText(g, Text, selected ? SemiboldFont : RegularFont,
        new Rectangle(0, (int)(strip.Bottom + S(6)), Width, (int)(Height - strip.Bottom - S(10))),
        selected ? Theme.Text : Theme.TextSecondary,
        TextFlags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
      DrawFocusRing(g, bounds, S(10));
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      bool click = e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location);
      base.OnMouseUp(e);
      if (click)
        OnClick(EventArgs.Empty);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) {
        e.Handled = true;
        OnClick(EventArgs.Empty);
      }
    }

    protected override void OnClick(EventArgs e) {
      if (e is MouseEventArgs)
        return;
      base.OnClick(e);
    }
  }

  /// <summary>
  /// Picks hue (left to right) and saturation (top: vivid, bottom: white)
  /// with one click or drag. Brightness is a separate slider, so a 2-D pad
  /// is all an LED colour needs - simpler than a full colour dialog.
  /// </summary>
  internal sealed class HueSaturationPad : ModernControl, IUiCacheOwner {

    private Bitmap? cache;
    private float hue, saturation = 1;
    private bool dragging;

    public HueSaturationPad() {
      Cursor = Cursors.Cross;
      AccessibleName = Tr("Colour");
      AccessibleRole = AccessibleRole.Graphic;
    }

    public event EventHandler? ColorChanged;
    public event EventHandler? ColorCommitted;

    public RgbColor Color {
      get { return RgbColor.FromHsv(hue, saturation, 1); }
      set {
        value.ToHsv(out float h, out float s, out float v);
        // Black has no hue; keep the marker where it was.
        if (v > 0.02f) {
          if (s > 0.02f)
            hue = h;
          saturation = s;
        }
        Invalidate();
      }
    }

    private RectangleF Pad {
      get { return new RectangleF(S(2), S(2), Width - S(4), Height - S(4)); }
    }

    // The marker moves within this inner area so it is never cut off at an
    // edge; the gradient is drawn to match it.
    private float Inset => S(9);

    protected override void OnSizeChanged(EventArgs e) {
      base.OnSizeChanged(e);
      cache?.Dispose();
      cache = null;
    }

    void IUiCacheOwner.ReleaseCaches() {
      cache?.Dispose();
      cache = null;
    }

    private Bitmap Render(Size size, float inset) {
      Bitmap bitmap = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height), PixelFormat.Format32bppArgb);
      BitmapData data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.WriteOnly,
        PixelFormat.Format32bppArgb);
      int[] row = new int[bitmap.Width];
      float width = Math.Max(1, bitmap.Width - 2 * inset), height = Math.Max(1, bitmap.Height - 2 * inset);
      for (int y = 0; y < bitmap.Height; y++) {
        float s = 1 - Math.Clamp((y - inset) / height, 0, 1);
        for (int x = 0; x < bitmap.Width; x++) {
          RgbColor c = RgbColor.FromHsv(Math.Min(359.9f, 360f * Math.Clamp((x - inset) / width, 0, 1)), s, 1);
          row[x] = unchecked((int)0xFF000000) | c.ToRgb();
        }
        System.Runtime.InteropServices.Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
      }
      bitmap.UnlockBits(data);
      return bitmap;
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      PaintBackground(g);
      RectangleF pad = Pad;
      cache ??= Render(Size.Ceiling(pad.Size), Inset);
      using (GraphicsPath path = Theme.RoundedRect(pad, S(Theme.RadiusControl))) {
        Region clip = g.Clip;
        g.SetClip(path);
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.DrawImage(cache, pad);
        g.Clip = clip;
        using (Pen border = new Pen(Theme.Border, Math.Max(1f, S(1))))
          g.DrawPath(border, path);
      }
      RectangleF track = RectangleF.Inflate(pad, -Inset, -Inset);
      float x = track.X + track.Width * hue / 360f;
      float y = track.Y + track.Height * (1 - saturation);
      float r = S(8) + S(2) * Hover.Value;
      using (SolidBrush fill = new SolidBrush(LightingStyle.ToColor(Color)))
        g.FillEllipse(fill, x - r, y - r, 2 * r, 2 * r);
      using (Pen outer = new Pen(System.Drawing.Color.FromArgb(90, 0, 0, 0), S(3.5f)))
        g.DrawEllipse(outer, x - r, y - r, 2 * r, 2 * r);
      using (Pen ring = new Pen(System.Drawing.Color.White, S(2)))
        g.DrawEllipse(ring, x - r, y - r, 2 * r, 2 * r);
      DrawFocusRing(g, pad, S(10));
    }

    private void SetFromPointer(Point location) {
      RectangleF track = RectangleF.Inflate(Pad, -Inset, -Inset);
      hue = Math.Clamp((location.X - track.X) / track.Width, 0, 1) * 360f;
      if (hue >= 360f)
        hue = 359.9f;
      saturation = 1 - Math.Clamp((location.Y - track.Y) / track.Height, 0, 1);
      Invalidate();
      ColorChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseDown(MouseEventArgs e) {
      base.OnMouseDown(e);
      if (e.Button != MouseButtons.Left)
        return;
      dragging = true;
      Capture = true;
      SetFromPointer(e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      if (dragging)
        SetFromPointer(e.Location);
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (!dragging)
        return;
      dragging = false;
      Capture = false;
      ColorCommitted?.Invoke(this, EventArgs.Empty);
    }

    protected override bool IsInputKey(Keys keyData) {
      return keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      switch (e.KeyCode) {
        case Keys.Left: hue = (hue + 355) % 360; break;
        case Keys.Right: hue = (hue + 5) % 360; break;
        case Keys.Up: saturation = Math.Min(1, saturation + 0.05f); break;
        case Keys.Down: saturation = Math.Max(0, saturation - 0.05f); break;
        default: return;
      }
      e.Handled = true;
      Invalidate();
      ColorChanged?.Invoke(this, EventArgs.Empty);
      ColorCommitted?.Invoke(this, EventArgs.Empty);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        cache?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>A row of favourite LED colours.</summary>
  internal sealed class ColorSwatches : ModernControl {

    public static readonly RgbColor[] Presets = {
      new RgbColor(255, 30, 30), new RgbColor(255, 110, 0), new RgbColor(255, 190, 0),
      new RgbColor(60, 230, 60), new RgbColor(0, 220, 170), new RgbColor(0, 190, 255),
      new RgbColor(40, 100, 255), new RgbColor(130, 60, 255), new RgbColor(230, 50, 230),
      new RgbColor(255, 60, 140), new RgbColor(255, 255, 255)
    };

    private int hover = -1;

    public ColorSwatches() {
      AccessibleName = Tr("Colour presets");
      Cursor = Cursors.Hand;
    }

    public event EventHandler<RgbColor>? ColorPicked;

    public RgbColor Current { get; set; }

    private float Diameter => S(22);

    private float Gap => Math.Max(S(6), (Width - Presets.Length * Diameter) / Math.Max(1, Presets.Length - 1));

    public override Size GetPreferredSize(Size proposedSize) {
      return new Size((int)(Presets.Length * S(30)), (int)Math.Round(S(30)));
    }

    private RectangleF Swatch(int index) {
      float step = Diameter + Math.Min(Gap, S(12));
      return new RectangleF(S(4) + index * step, (Height - Diameter) / 2, Diameter, Diameter);
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      PaintBackground(g);
      for (int i = 0; i < Presets.Length; i++) {
        RectangleF r = Swatch(i);
        if (i == hover)
          r.Inflate(S(2), S(2));
        using (SolidBrush brush = new SolidBrush(LightingStyle.ToColor(Presets[i])))
          g.FillEllipse(brush, r);
        using (Pen pen = new Pen(Theme.Border, Math.Max(1f, S(1))))
          g.DrawEllipse(pen, r);
        if (Presets[i] == Current) {
          RectangleF ring = RectangleF.Inflate(r, S(3.5f), S(3.5f));
          using (Pen pen = new Pen(Theme.Accent, S(2)))
            g.DrawEllipse(pen, ring);
        }
      }
    }

    private int HitTest(Point p) {
      for (int i = 0; i < Presets.Length; i++)
        if (RectangleF.Inflate(Swatch(i), S(3), S(3)).Contains(p))
          return i;
      return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      int index = HitTest(e.Location);
      if (index != hover) {
        hover = index;
        Invalidate();
      }
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      hover = -1;
      Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      int index = e.Button == MouseButtons.Left ? HitTest(e.Location) : -1;
      if (index >= 0) {
        Current = Presets[index];
        Invalidate();
        ColorPicked?.Invoke(this, Presets[index]);
      }
    }
  }
}
