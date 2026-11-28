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
using OpenHardwareMonitor.Hardware.Lighting;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Colours of the Lighting page derived from the theme, in one place so a
  /// restyle touches only this class. LEDs glow best on a dark stage, so the
  /// preview stage is dark in both themes.
  /// </summary>
  internal static class LightingStyle {

    public static Color Stage(Theme theme) {
      return theme.IsDark ? Theme.Blend(theme.Background, Color.Black, 0.45f)
        : Theme.Blend(theme.Text, theme.Background, 0.04f);
    }

    public static Color StageBorder(Theme theme) {
      return theme.IsDark ? theme.Border : Theme.Blend(theme.Text, theme.Background, 0.18f);
    }

    /// <summary>How an unlit LED looks on the stage.</summary>
    public static Color LedOff(Theme theme) {
      return Theme.Blend(Stage(theme), Color.White, 0.10f);
    }

    public static Color ToColor(RgbColor color) {
      return Color.FromArgb(color.R, color.G, color.B);
    }

    public static RgbColor ToRgb(Color color) {
      return new RgbColor(color.R, color.G, color.B);
    }
  }

  /// <summary>Draws a device's LEDs from its layout and current colours.</summary>
  internal static class LedPreview {

    /// <summary>
    /// Draws the stage and every LED: matrix zones as rounded keys, rows as
    /// round LEDs, each with a soft glow in its own colour.
    /// </summary>
    public static void Draw(Graphics g, RectangleF bounds, LightingDevice device,
      ReadOnlySpan<RgbColor> colors, Theme theme, float scale, bool drawStage = true) {
      SmoothingMode smoothing = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      if (drawStage) {
        using (GraphicsPath path = Theme.RoundedRect(bounds, Theme.RadiusModule * scale))
        using (SolidBrush brush = new SolidBrush(LightingStyle.Stage(theme)))
          g.FillPath(brush, path);
      }
      if (device.LedCount == 0) {
        g.SmoothingMode = smoothing;
        return;
      }

      RectangleF inner = RectangleF.Inflate(bounds, -12 * scale, -10 * scale);
      int columns = Math.Max(1, device.GridColumns);
      int rows = Math.Max(1, device.GridRows);
      float cell = Math.Min(inner.Width / columns, inner.Height / rows);
      cell = Math.Min(cell, 26 * scale);
      float gridWidth = cell * columns, gridHeight = cell * rows;
      float left = inner.X + (inner.Width - gridWidth) / 2;
      float top = inner.Y + (inner.Height - gridHeight) / 2;
      bool matrix = false;
      foreach (LightingZone zone in device.Zones)
        matrix |= zone.Shape == LightingZoneShape.Matrix;

      Color off = LightingStyle.LedOff(theme);
      float body = Math.Max(2f, cell * (matrix ? 0.80f : 0.62f));
      float glow = cell * 1.25f;
      bool drawGlow = cell >= 5 * scale;
      using (SolidBrush brush = new SolidBrush(off)) {
        // Glow first, so neighbouring bodies stay crisp on top.
        if (drawGlow) {
          for (int i = 0; i < device.LedCount && i < colors.Length; i++) {
            RgbColor c = colors[i];
            int level = Math.Max(c.R, Math.Max(c.G, c.B));
            if (level < 24)
              continue;
            LightingLed led = device.Leds[i];
            float cx = left + (led.Column + 0.5f) * cell, cy = top + (led.Row + 0.5f) * cell;
            brush.Color = Color.FromArgb(Math.Min(90, level / 3), c.R, c.G, c.B);
            g.FillEllipse(brush, cx - glow / 2, cy - glow / 2, glow, glow);
          }
        }
        for (int i = 0; i < device.LedCount; i++) {
          LightingLed led = device.Leds[i];
          RgbColor c = i < colors.Length ? colors[i] : RgbColor.Black;
          float cx = left + (led.Column + 0.5f) * cell, cy = top + (led.Row + 0.5f) * cell;
          int level = Math.Max(c.R, Math.Max(c.G, c.B));
          // Dim LEDs blend toward the "off" look instead of vanishing.
          brush.Color = level < 8 ? off
            : Theme.Blend(off, LightingStyle.ToColor(c), Math.Min(1f, 0.35f + level / 255f));
          RectangleF r = new RectangleF(cx - body / 2, cy - body / 2, body, body);
          if (matrix && body >= 6) {
            using (GraphicsPath key = Theme.RoundedRect(r, body * 0.22f))
              g.FillPath(brush, key);
          } else {
            g.FillEllipse(brush, r);
          }
        }
      }
      g.SmoothingMode = smoothing;
    }
  }
}
