/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;

namespace OpenHardwareMonitor.Hardware.Lighting {

  /// <summary>
  /// An 8-bit-per-channel LED colour. A struct of its own rather than
  /// System.Drawing.Color: it is three bytes, compares with one integer
  /// comparison (the engine compares every LED every frame to decide whether
  /// anything needs sending) and keeps the library free of drawing types.
  /// </summary>
  public readonly struct RgbColor : IEquatable<RgbColor> {

    public RgbColor(byte r, byte g, byte b) {
      R = r;
      G = g;
      B = b;
    }

    public byte R { get; }
    public byte G { get; }
    public byte B { get; }

    public static RgbColor Black => default;
    public static RgbColor White => new RgbColor(255, 255, 255);

    /// <summary>0x00RRGGBB, the usual web/HTML order.</summary>
    public int ToRgb() {
      return (R << 16) | (G << 8) | B;
    }

    public static RgbColor FromRgb(int rgb) {
      return new RgbColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    /// <summary>From channels in 0..1, clamped and rounded.</summary>
    public static RgbColor FromFloat(float r, float g, float b) {
      return new RgbColor(ToByte(r), ToByte(g), ToByte(b));
    }

    private static byte ToByte(float value) {
      if (!(value > 0))
        return 0;
      if (value >= 1)
        return 255;
      return (byte)(value * 255f + 0.5f);
    }

    /// <summary>Hue in degrees (any value, wraps), saturation and value in 0..1.</summary>
    public static RgbColor FromHsv(float hue, float saturation, float value) {
      hue %= 360f;
      if (hue < 0)
        hue += 360f;
      saturation = Math.Clamp(saturation, 0f, 1f);
      value = Math.Clamp(value, 0f, 1f);
      float c = value * saturation;
      float h = hue / 60f;
      float x = c * (1 - Math.Abs(h % 2 - 1));
      float r, g, b;
      switch ((int)h) {
        case 0: r = c; g = x; b = 0; break;
        case 1: r = x; g = c; b = 0; break;
        case 2: r = 0; g = c; b = x; break;
        case 3: r = 0; g = x; b = c; break;
        case 4: r = x; g = 0; b = c; break;
        default: r = c; g = 0; b = x; break;
      }
      float m = value - c;
      return FromFloat(r + m, g + m, b + m);
    }

    /// <summary>Hue (0..360), saturation and value (0..1) of this colour.</summary>
    public void ToHsv(out float hue, out float saturation, out float value) {
      float r = R / 255f, g = G / 255f, b = B / 255f;
      float max = Math.Max(r, Math.Max(g, b));
      float min = Math.Min(r, Math.Min(g, b));
      float delta = max - min;
      value = max;
      saturation = max > 0 ? delta / max : 0;
      if (delta <= 0) {
        hue = 0;
        return;
      }
      if (max == r)
        hue = 60f * (((g - b) / delta) % 6f);
      else if (max == g)
        hue = 60f * ((b - r) / delta + 2f);
      else
        hue = 60f * ((r - g) / delta + 4f);
      if (hue < 0)
        hue += 360f;
    }

    public static RgbColor Lerp(RgbColor a, RgbColor b, float t) {
      t = Math.Clamp(t, 0f, 1f);
      return new RgbColor(
        (byte)(a.R + (b.R - a.R) * t + 0.5f),
        (byte)(a.G + (b.G - a.G) * t + 0.5f),
        (byte)(a.B + (b.B - a.B) * t + 0.5f));
    }

    /// <summary>Multiplies every channel by <paramref name="factor"/> (0..1).</summary>
    public RgbColor Scale(float factor) {
      if (factor >= 1)
        return this;
      if (!(factor > 0))
        return Black;
      return new RgbColor((byte)(R * factor + 0.5f), (byte)(G * factor + 0.5f),
        (byte)(B * factor + 0.5f));
    }

    /// <summary>"#RRGGBB".</summary>
    public override string ToString() {
      return "#" + ToRgb().ToString("X6", CultureInfo.InvariantCulture);
    }

    /// <summary>Accepts "#RRGGBB" or "RRGGBB".</summary>
    public static bool TryParse(string? text, out RgbColor color) {
      color = default;
      if (string.IsNullOrWhiteSpace(text))
        return false;
      string s = text.Trim();
      if (s.StartsWith("#", StringComparison.Ordinal))
        s = s.Substring(1);
      if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber,
        CultureInfo.InvariantCulture, out int value))
        return false;
      color = FromRgb(value);
      return true;
    }

    public bool Equals(RgbColor other) {
      return R == other.R && G == other.G && B == other.B;
    }

    public override bool Equals(object? obj) {
      return obj is RgbColor other && Equals(other);
    }

    public override int GetHashCode() {
      return ToRgb();
    }

    public static bool operator ==(RgbColor a, RgbColor b) {
      return a.Equals(b);
    }

    public static bool operator !=(RgbColor a, RgbColor b) {
      return !a.Equals(b);
    }
  }
}
