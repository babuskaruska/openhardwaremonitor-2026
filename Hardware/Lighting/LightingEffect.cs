/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;

namespace OpenHardwareMonitor.Hardware.Lighting {

  public enum LightingEffectKind {
    Off,
    Static,
    Breathing,
    ColorCycle,
    RainbowWave,
    /// <summary>A sensor value (usually a temperature) picks a colour from a gradient.</summary>
    Temperature,
    /// <summary>A load sensor fills the LEDs like a meter.</summary>
    Load
  }

  /// <summary>Colour ramps for the sensor-driven effects.</summary>
  public enum LightingGradient {
    /// <summary>Cool blue, white, hot red.</summary>
    IceToFire,
    /// <summary>Green, yellow, red.</summary>
    Traffic,
    /// <summary>Teal, blue, violet, pink.</summary>
    Aurora
  }

  /// <summary>
  /// One effect with its parameters. Immutable: changing anything makes a
  /// new instance, so the effect worker can read the current effect without
  /// locks while the interface replaces it.
  /// </summary>
  public sealed class LightingEffect : IEquatable<LightingEffect> {

    public static readonly RgbColor DefaultColor = new RgbColor(0x3D, 0x8B, 0xFF);

    public LightingEffect(LightingEffectKind kind, RgbColor? color = null, float speed = 0.5f,
      float brightness = 1f, string? sensorId = null, float low = float.NaN, float high = float.NaN,
      LightingGradient? gradient = null) {
      Kind = kind;
      Color = color ?? DefaultColor;
      Speed = float.IsFinite(speed) ? Math.Clamp(speed, 0f, 1f) : 0.5f;
      Brightness = float.IsFinite(brightness) ? Math.Clamp(brightness, 0f, 1f) : 1f;
      SensorId = string.IsNullOrWhiteSpace(sensorId) ? null : sensorId;
      float defaultLow = kind == LightingEffectKind.Load ? 0 : 35;
      float defaultHigh = kind == LightingEffectKind.Load ? 100 : 85;
      Low = float.IsFinite(low) ? low : defaultLow;
      High = float.IsFinite(high) ? high : defaultHigh;
      if (High <= Low)
        High = Low + 1;
      Gradient = gradient ??
        (kind == LightingEffectKind.Load ? LightingGradient.Traffic : LightingGradient.IceToFire);
    }

    public static LightingEffect Off { get; } = new LightingEffect(LightingEffectKind.Off);

    public LightingEffectKind Kind { get; }

    /// <summary>The colour of Static and Breathing.</summary>
    public RgbColor Color { get; }

    /// <summary>0 slow to 1 fast.</summary>
    public float Speed { get; }

    /// <summary>0..1, applied to every effect.</summary>
    public float Brightness { get; }

    /// <summary>The sensor of Temperature and Load, by identifier; null picks a default.</summary>
    public string? SensorId { get; }

    /// <summary>The sensor value at the cool end of the gradient.</summary>
    public float Low { get; }

    /// <summary>The sensor value at the hot end of the gradient.</summary>
    public float High { get; }

    public LightingGradient Gradient { get; }

    public bool UsesSensor {
      get { return Kind == LightingEffectKind.Temperature || Kind == LightingEffectKind.Load; }
    }

    public bool UsesColor {
      get { return Kind == LightingEffectKind.Static || Kind == LightingEffectKind.Breathing; }
    }

    public bool UsesSpeed {
      get {
        return Kind == LightingEffectKind.Breathing || Kind == LightingEffectKind.ColorCycle ||
          Kind == LightingEffectKind.RainbowWave;
      }
    }

    public LightingEffect WithKind(LightingEffectKind kind) {
      // Switching between sensor kinds resets the range to the new kind's default.
      bool keepRange = kind == Kind;
      return new LightingEffect(kind, Color, Speed, Brightness, kind == Kind ? SensorId : null,
        keepRange ? Low : float.NaN, keepRange ? High : float.NaN, keepRange ? Gradient : null);
    }

    public LightingEffect WithColor(RgbColor color) {
      return new LightingEffect(Kind, color, Speed, Brightness, SensorId, Low, High, Gradient);
    }

    public LightingEffect WithSpeed(float speed) {
      return new LightingEffect(Kind, Color, speed, Brightness, SensorId, Low, High, Gradient);
    }

    public LightingEffect WithBrightness(float brightness) {
      return new LightingEffect(Kind, Color, Speed, brightness, SensorId, Low, High, Gradient);
    }

    public LightingEffect WithSensor(string? sensorId) {
      return new LightingEffect(Kind, Color, Speed, Brightness, sensorId, Low, High, Gradient);
    }

    public LightingEffect WithRange(float low, float high) {
      return new LightingEffect(Kind, Color, Speed, Brightness, SensorId, low, high, Gradient);
    }

    public LightingEffect WithGradient(LightingGradient gradient) {
      return new LightingEffect(Kind, Color, Speed, Brightness, SensorId, Low, High, gradient);
    }

    /// <summary>"kind=Static;color=#3D8BFF;speed=0.5;brightness=1;..." - invariant culture.</summary>
    public string Serialize() {
      List<string> parts = new List<string> {
        "kind=" + Kind,
        "color=" + Color,
        "speed=" + Speed.ToString("R", CultureInfo.InvariantCulture),
        "brightness=" + Brightness.ToString("R", CultureInfo.InvariantCulture)
      };
      if (UsesSensor) {
        if (SensorId != null)
          parts.Add("sensor=" + Uri.EscapeDataString(SensorId));
        parts.Add("low=" + Low.ToString("R", CultureInfo.InvariantCulture));
        parts.Add("high=" + High.ToString("R", CultureInfo.InvariantCulture));
        parts.Add("gradient=" + Gradient);
      }
      return string.Join(";", parts);
    }

    public static bool TryParse(string? text, out LightingEffect effect) {
      effect = Off;
      if (string.IsNullOrWhiteSpace(text))
        return false;
      Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      foreach (string part in text.Split(';')) {
        int eq = part.IndexOf('=');
        if (eq > 0)
          values[part.Substring(0, eq).Trim()] = part.Substring(eq + 1).Trim();
      }
      if (!values.TryGetValue("kind", out string? kindText) ||
        !Enum.TryParse(kindText, true, out LightingEffectKind kind) ||
        !Enum.IsDefined(typeof(LightingEffectKind), kind))
        return false;
      RgbColor? color = values.TryGetValue("color", out string? c) && RgbColor.TryParse(c, out RgbColor parsed)
        ? parsed : null;
      float speed = Number(values, "speed", 0.5f);
      float brightness = Number(values, "brightness", 1f);
      string? sensor = values.TryGetValue("sensor", out string? s) ? Uri.UnescapeDataString(s) : null;
      float low = Number(values, "low", float.NaN);
      float high = Number(values, "high", float.NaN);
      LightingGradient? gradient = values.TryGetValue("gradient", out string? g) &&
        Enum.TryParse(g, true, out LightingGradient pg) && Enum.IsDefined(typeof(LightingGradient), pg)
        ? pg : null;
      effect = new LightingEffect(kind, color, speed, brightness, sensor, low, high, gradient);
      return true;
    }

    private static float Number(Dictionary<string, string> values, string key, float fallback) {
      return values.TryGetValue(key, out string? text) && float.TryParse(text, NumberStyles.Float,
        CultureInfo.InvariantCulture, out float value) ? value : fallback;
    }

    public bool Equals(LightingEffect? other) {
      return other != null && Kind == other.Kind && Color == other.Color && Speed == other.Speed &&
        Brightness == other.Brightness && SensorId == other.SensorId && Low == other.Low &&
        High == other.High && Gradient == other.Gradient;
    }

    public override bool Equals(object? obj) {
      return Equals(obj as LightingEffect);
    }

    public override int GetHashCode() {
      return HashCode.Combine(Kind, Color, Speed, Brightness, SensorId, Low, High, Gradient);
    }

    public override string ToString() {
      return Serialize();
    }
  }
}
