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
using OpenHardwareMonitor.Hardware.Lighting;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The effect editor: one-click presets, then only the settings the chosen
  /// effect has (colour, brightness, speed, sensor and range). Every change
  /// applies at once; there is no Apply button.
  /// </summary>
  internal sealed class LightingEditorCard : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private static (LightingEffectKind Kind, string Label)[] Presets => new[] {
      (LightingEffectKind.Off, Tr("Off")),
      (LightingEffectKind.Static, Tr("Static")),
      (LightingEffectKind.Breathing, Tr("Breathing")),
      (LightingEffectKind.ColorCycle, Tr("Colour cycle")),
      (LightingEffectKind.RainbowWave, Tr("Rainbow")),
      (LightingEffectKind.Temperature, Tr("Temperature")),
      (LightingEffectKind.Load, Tr("Load"))
    };

    private static string[] GradientNames => new[] { Tr("Ice to fire"), Tr("Traffic light"), Tr("Aurora") };

    private readonly List<EffectTile> tiles = new List<EffectTile>();
    private readonly HueSaturationPad pad = new HueSaturationPad();
    private readonly ColorSwatches swatches = new ColorSwatches();
    private readonly ModernSlider brightness = new ModernSlider { Minimum = 0, Maximum = 100, AccessibleName = Tr("Brightness") };
    private readonly ModernSlider speed = new ModernSlider { Minimum = 0, Maximum = 100, AccessibleName = Tr("Speed") };
    private readonly ModernButton sensor = new ModernButton { Kind = ButtonKind.Secondary, AccessibleName = Tr("Sensor") };
    private readonly ModernSlider low = new ModernSlider { Minimum = 20, Maximum = 100, AccessibleName = Tr("Cool at") };
    private readonly ModernSlider high = new ModernSlider { Minimum = 30, Maximum = 110, AccessibleName = Tr("Hot at") };
    private readonly SegmentedControl gradient = new SegmentedControl { Items = GradientNames, AccessibleName = Tr("Colours") };
    private readonly ModernButton followAll = new ModernButton { Text = Tr("Follow all devices"), Kind = ButtonKind.Subtle };
    private readonly ModernButton applyAll = new ModernButton { Text = Tr("Use for all devices"), Kind = ButtonKind.Secondary };
    private readonly List<(string Text, int Y)> labels = new List<(string, int)>();
    private Theme theme = Theme.Current;
    private LightingEffect effect = LightingEffect.Off;
    private string title = Tr("All devices");
    private string subtitle = "";
    private bool isDevice, hasOwnEffect;
    private bool syncing;
    private int fontDpi;
    private Font? titleFont, labelFont, smallFont;
    private int lastHeight;

    public LightingEditorCard() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      foreach ((LightingEffectKind kind, string label) in Presets) {
        EffectTile tile = new EffectTile(kind, label);
        tile.Click += delegate { Edit(effect.Kind == kind ? effect : effect.WithKind(kind)); };
        tiles.Add(tile);
        Controls.Add(tile);
      }
      pad.ColorChanged += delegate {
        if (!syncing)
          Edit(effect.WithColor(pad.Color));
      };
      swatches.ColorPicked += (sender, color) => Edit(effect.WithColor(color));
      brightness.ValueChanged += delegate {
        if (!syncing)
          Edit(effect.WithBrightness(brightness.Value / 100f));
      };
      speed.ValueChanged += delegate {
        if (!syncing)
          Edit(effect.WithSpeed(speed.Value / 100f));
      };
      low.ValueChanged += delegate {
        if (!syncing)
          Edit(effect.WithRange(low.Value, Math.Max(low.Value + 5, effect.High)));
      };
      high.ValueChanged += delegate {
        if (!syncing)
          Edit(effect.WithRange(Math.Min(effect.Low, high.Value - 5), high.Value));
      };
      gradient.SelectedIndexChanged += delegate {
        if (!syncing && gradient.SelectedIndex >= 0)
          Edit(effect.WithGradient((LightingGradient)gradient.SelectedIndex));
      };
      sensor.Click += delegate {
        SensorMenuRequested?.Invoke(this, sensor.PointToScreen(new Point(0, sensor.Height + 4)));
      };
      followAll.Click += delegate { FollowAllRequested?.Invoke(this, EventArgs.Empty); };
      applyAll.Click += delegate { ApplyToAllRequested?.Invoke(this, EventArgs.Empty); };
      foreach (Control control in new Control[] { pad, swatches, brightness, speed, sensor, low, high, gradient, followAll, applyAll })
        Controls.Add(control);
    }

    /// <summary>The user changed the effect; raised continuously while dragging.</summary>
    public event EventHandler<LightingEffect>? EffectEdited;
    public event EventHandler? FollowAllRequested;
    public event EventHandler? ApplyToAllRequested;
    /// <summary>Raised with the screen point where the sensor menu should open.</summary>
    public event EventHandler<Point>? SensorMenuRequested;
    internal event EventHandler? HeightChanged;

    /// <summary>Formats a temperature for the range labels (°C or °F).</summary>
    public Func<float, string> FormatTemperature { get; set; } =
      value => value.ToString("0", CultureInfo.CurrentCulture) + " °C";

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        foreach (Control child in Controls) {
          if (child is ModernControl modern) {
            modern.Theme = value;
            modern.SurfaceColor = theme.Surface;
          }
        }
        Invalidate(true);
      }
    }

    public LightingEffect Effect => effect;

    /// <summary>Shows an effect and who it is for, without raising <see cref="EffectEdited"/>.</summary>
    public void Bind(string targetTitle, string targetSubtitle, LightingEffect current, bool forDevice,
      bool deviceHasOwnEffect, string sensorText) {
      title = targetTitle;
      subtitle = targetSubtitle;
      isDevice = forDevice;
      hasOwnEffect = deviceHasOwnEffect;
      sensor.Text = sensorText + "  ▾";
      Show(current);
    }

    /// <summary>Re-renders the preset previews.</summary>
    public void Tick(double time) {
      foreach (EffectTile tile in tiles)
        tile.Tick(time);
    }

    /// <summary>Applies a change made outside the card (the sensor menu) as if the user made it here.</summary>
    public void Apply(LightingEffect edited) {
      Edit(edited);
    }

    private void Edit(LightingEffect edited) {
      if (edited.Equals(effect))
        return;
      Show(edited);
      EffectEdited?.Invoke(this, edited);
    }

    private void Show(LightingEffect current) {
      effect = current;
      syncing = true;
      try {
        foreach (EffectTile tile in tiles) {
          tile.Selected = tile.Kind == current.Kind;
          tile.Effect = current;
        }
        pad.Color = current.Color;
        swatches.Current = current.Color;
        swatches.Invalidate();
        brightness.Value = current.Brightness * 100;
        speed.Value = current.Speed * 100;
        low.Value = current.Low;
        high.Value = current.High;
        gradient.SelectedIndex = (int)current.Gradient;
      } finally {
        syncing = false;
      }
      // Labels carry values (brightness, range), so lay out on every change;
      // unchanged bounds cost nothing.
      PerformLayout();
      Invalidate();
      RaiseHeightIfChanged();
    }

    private void RaiseHeightIfChanged() {
      int height = MeasureHeight(Width);
      if (height != lastHeight) {
        lastHeight = height;
        HeightChanged?.Invoke(this, EventArgs.Empty);
      }
    }

    // ---- layout -----------------------------------------------------------------------

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      foreach (Font? font in new[] { titleFont, labelFont, smallFont })
        font?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 12f, FontStyle.Regular, DeviceDpi);
      labelFont = Theme.CreateFont(Theme.SemiboldFamily, 9f, FontStyle.Regular, DeviceDpi);
      smallFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, DeviceDpi);
    }

    public int MeasureHeight(int width) {
      return Arrange(width, false);
    }

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      Arrange(Width, true);
    }

    /// <summary>Places every control for <paramref name="width"/> and returns the height.</summary>
    private int Arrange(int width, bool apply) {
      EnsureFonts();
      float pad = S(22);
      float inner = Math.Max(S(200), width - 2 * pad);
      float y = pad + titleFont!.Height + S(4) + smallFont!.Height + S(16);
      if (apply)
        labels.Clear();

      // Presets wrap to as many columns as fit.
      Size tileSize = tiles[0].GetPreferredSize(Size.Empty);
      float gap = S(8);
      int columns = Math.Max(1, (int)((inner + gap) / (tileSize.Width + gap)));
      float tileWidth = (inner - (columns - 1) * gap) / columns;
      tileWidth = Math.Min(tileWidth, S(132));
      for (int i = 0; i < tiles.Count; i++) {
        int col = i % columns, row = i / columns;
        if (apply)
          tiles[i].Bounds = Rectangle.Round(new RectangleF(pad + col * (tileWidth + gap),
            y + row * (tileSize.Height + gap), tileWidth, tileSize.Height));
      }
      y += ((tiles.Count + columns - 1) / columns) * (tileSize.Height + gap) + S(10);

      LightingEffectKind kind = effect.Kind;
      bool showColor = effect.UsesColor;
      bool showBrightness = kind != LightingEffectKind.Off;
      bool showSpeed = effect.UsesSpeed;
      bool showSensor = effect.UsesSensor;
      bool showRange = kind == LightingEffectKind.Temperature;
      float labelHeight = labelFont!.Height + S(6);
      float sliderHeight = S(28);

      void Label(string text) {
        if (apply)
          labels.Add((text, (int)y));
        y += labelHeight;
      }

      SetVisible(this.pad, showColor, apply);
      SetVisible(swatches, showColor, apply);
      if (showColor) {
        Label(Tr("Colour"));
        float padHeight = S(120);
        if (apply)
          this.pad.Bounds = Rectangle.Round(new RectangleF(pad, y, inner, padHeight));
        y += padHeight + S(10);
        if (apply)
          swatches.Bounds = Rectangle.Round(new RectangleF(pad - S(4), y, inner + S(8), S(30)));
        y += S(30) + S(12);
      }

      SetVisible(sensor, showSensor, apply);
      SetVisible(gradient, showSensor, apply);
      if (showSensor) {
        Label(kind == LightingEffectKind.Load ? Tr("Follows the load of") : Tr("Follows the temperature of"));
        Size size = sensor.GetPreferredSize(Size.Empty);
        if (apply)
          sensor.Bounds = Rectangle.Round(new RectangleF(pad, y, Math.Min(inner, size.Width), size.Height));
        y += size.Height + S(14);
        Label(Tr("Colours"));
        Size g = gradient.GetPreferredSize(Size.Empty);
        if (apply)
          gradient.Bounds = Rectangle.Round(new RectangleF(pad, y, Math.Min(inner, g.Width), g.Height));
        y += g.Height + S(14);
      }

      SetVisible(low, showRange, apply);
      SetVisible(high, showRange, apply);
      if (showRange) {
        Label(TrF("Cool at {0}", FormatTemperature(effect.Low)));
        if (apply)
          low.Bounds = Rectangle.Round(new RectangleF(pad - S(10), y, inner + S(20), sliderHeight));
        y += sliderHeight + S(8);
        Label(TrF("Hot at {0}  ·  above this the colour pulses", FormatTemperature(effect.High)));
        if (apply)
          high.Bounds = Rectangle.Round(new RectangleF(pad - S(10), y, inner + S(20), sliderHeight));
        y += sliderHeight + S(8);
      }

      SetVisible(brightness, showBrightness, apply);
      if (showBrightness) {
        Label(TrF("Brightness  {0} %", (effect.Brightness * 100).ToString("0", CultureInfo.CurrentCulture)));
        if (apply)
          brightness.Bounds = Rectangle.Round(new RectangleF(pad - S(10), y, inner + S(20), sliderHeight));
        y += sliderHeight + S(8);
      }

      SetVisible(speed, showSpeed, apply);
      if (showSpeed) {
        Label(Tr("Speed"));
        if (apply)
          speed.Bounds = Rectangle.Round(new RectangleF(pad - S(10), y, inner + S(20), sliderHeight));
        y += sliderHeight + S(8);
      }

      SetVisible(followAll, isDevice && hasOwnEffect, apply);
      SetVisible(applyAll, isDevice, apply);
      if (isDevice) {
        y += S(6);
        Size a = applyAll.GetPreferredSize(Size.Empty);
        Size f = followAll.GetPreferredSize(Size.Empty);
        if (apply) {
          applyAll.Bounds = new Rectangle((int)pad, (int)y, a.Width, a.Height);
          followAll.Bounds = new Rectangle((int)(pad + a.Width + S(8)), (int)y, f.Width, f.Height);
        }
        y += a.Height + S(4);
      }
      return (int)Math.Ceiling(y + pad - S(6));
    }

    private static void SetVisible(Control control, bool visible, bool apply) {
      if (apply && control.Visible != visible)
        control.Visible = visible;
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      RectangleF card = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      using (GraphicsPath path = Theme.RoundedRect(card, S(Theme.RadiusModule)))
      using (SolidBrush surface = new SolidBrush(theme.Surface))
      using (Pen border = new Pen(theme.Border, Math.Max(1f, S(1)))) {
        g.FillPath(surface, path);
        g.DrawPath(border, path);
      }
      float pad = S(22);
      TextRenderer.DrawText(g, title, titleFont!, new Point((int)pad, (int)pad), theme.Text,
        Flags | TextFormatFlags.SingleLine);
      TextRenderer.DrawText(g, subtitle, smallFont!,
        new Rectangle((int)pad, (int)(pad + titleFont!.Height + S(4)), (int)(Width - 2 * pad), smallFont!.Height),
        theme.TextSecondary, Flags | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
      foreach ((string text, int y) in labels)
        TextRenderer.DrawText(g, text, labelFont!, new Point((int)pad, y), theme.TextSecondary,
          Flags | TextFormatFlags.SingleLine);
    }

    protected override void OnSizeChanged(EventArgs e) {
      base.OnSizeChanged(e);
      RaiseHeightIfChanged();
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        foreach (Font? font in new[] { titleFont, labelFont, smallFont })
          font?.Dispose();
      base.Dispose(disposing);
    }
  }
}
