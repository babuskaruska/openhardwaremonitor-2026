/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Lighting {

  /// <summary>
  /// Sensor values handed from the sensor thread to the effects. Immutable;
  /// the sensor thread builds a new one after each update and swaps it in,
  /// so effects never touch hardware or sensor objects.
  /// </summary>
  public sealed class LightingSensorSnapshot {

    private readonly IReadOnlyDictionary<string, float> values;

    public static LightingSensorSnapshot Empty { get; } =
      new LightingSensorSnapshot(new Dictionary<string, float>(), null, null);

    public LightingSensorSnapshot(IReadOnlyDictionary<string, float> values,
      string? defaultTemperatureSensor, string? defaultLoadSensor) {
      this.values = values;
      DefaultTemperatureSensor = defaultTemperatureSensor;
      DefaultLoadSensor = defaultLoadSensor;
    }

    /// <summary>Used by Temperature effects without a chosen sensor, usually CPU Package.</summary>
    public string? DefaultTemperatureSensor { get; }

    /// <summary>Used by Load effects without a chosen sensor, usually CPU Total.</summary>
    public string? DefaultLoadSensor { get; }

    public int Count => values.Count;

    public bool TryGetValue(string? sensorId, out float value) {
      value = float.NaN;
      return sensorId != null && values.TryGetValue(sensorId, out value) && float.IsFinite(value);
    }
  }

  /// <summary>Per-device memory of an effect: the smoothed sensor value.</summary>
  public sealed class EffectState {
    internal float Smoothed = float.NaN;
    internal double LastTime = double.NaN;
    internal string? SensorId;
    internal LightingEffectKind Kind;

    /// <summary>The smoothed sensor value, NaN before the first reading.</summary>
    public float SmoothedValue => Smoothed;

    public void Reset() {
      Smoothed = float.NaN;
      LastTime = double.NaN;
      SensorId = null;
    }
  }

  /// <summary>
  /// Pure colour computation for every effect. The engine worker uses it to
  /// drive devices and the Lighting page uses the same code for its live
  /// previews, so what you see is what the LEDs show.
  /// </summary>
  public static class EffectRenderer {

    // Smoothing time constants: temperatures drift, so a slow, calm colour
    // change; load jumps, so the meter follows faster but never flickers.
    private const float TemperatureSmoothingSeconds = 1.5f;
    private const float LoadSmoothingSeconds = 0.5f;

    private static readonly (float At, RgbColor Color)[] IceToFire = {
      (0f, new RgbColor(20, 110, 255)),
      (0.5f, new RgbColor(235, 240, 255)),
      (1f, new RgbColor(255, 40, 10))
    };

    private static readonly (float At, RgbColor Color)[] Traffic = {
      (0f, new RgbColor(30, 220, 90)),
      (0.5f, new RgbColor(255, 200, 0)),
      (1f, new RgbColor(255, 30, 20))
    };

    private static readonly (float At, RgbColor Color)[] Aurora = {
      (0f, new RgbColor(0, 220, 200)),
      (0.33f, new RgbColor(40, 110, 255)),
      (0.66f, new RgbColor(150, 60, 255)),
      (1f, new RgbColor(255, 60, 170))
    };

    /// <summary>A colour from a gradient, <paramref name="t"/> in 0..1.</summary>
    public static RgbColor Sample(LightingGradient gradient, float t) {
      (float At, RgbColor Color)[] stops = gradient switch {
        LightingGradient.Traffic => Traffic,
        LightingGradient.Aurora => Aurora,
        _ => IceToFire
      };
      if (!(t > 0))
        return stops[0].Color;
      if (t >= 1)
        return stops[stops.Length - 1].Color;
      for (int i = 1; i < stops.Length; i++) {
        if (t <= stops[i].At) {
          float span = stops[i].At - stops[i - 1].At;
          return RgbColor.Lerp(stops[i - 1].Color, stops[i].Color, (t - stops[i - 1].At) / span);
        }
      }
      return stops[stops.Length - 1].Color;
    }

    /// <summary>Seconds per cycle for a speed of 0 (slow) to 1 (fast), on a log scale.</summary>
    public static double Period(float speed, double slowest, double fastest) {
      return slowest * Math.Pow(fastest / slowest, Math.Clamp(speed, 0f, 1f));
    }

    /// <summary>
    /// Fills <paramref name="output"/> (one colour per LED of the device) for
    /// time <paramref name="time"/> in seconds.
    /// </summary>
    /// <returns>True when the colours keep changing without new input, so
    /// another frame is needed; false when they are settled.</returns>
    public static bool Render(LightingEffect effect, LightingDevice device, double time,
      LightingSensorSnapshot sensors, EffectState state, Span<RgbColor> output) {
      int count = Math.Min(output.Length, device.LedCount);
      float brightness = effect.Brightness;
      switch (effect.Kind) {
        case LightingEffectKind.Static:
          output.Slice(0, count).Fill(effect.Color.Scale(brightness));
          return false;

        case LightingEffectKind.Breathing: {
          double phase = time / Period(effect.Speed, 7, 1.2);
          float wave = (float)((1 - Math.Cos(2 * Math.PI * phase)) / 2);
          // A slightly sharpened curve dwells in the dark, like a sleep light.
          float intensity = 0.04f + 0.96f * wave * wave * (3 - 2 * wave);
          output.Slice(0, count).Fill(effect.Color.Scale(brightness * intensity));
          return true;
        }

        case LightingEffectKind.ColorCycle: {
          float hue = (float)(360 * (time / Period(effect.Speed, 40, 3)) % 360);
          output.Slice(0, count).Fill(RgbColor.FromHsv(hue, 1, brightness));
          return true;
        }

        case LightingEffectKind.RainbowWave: {
          double shift = time / Period(effect.Speed, 12, 1.2);
          IReadOnlyList<LightingLed> leds = device.Leds;
          for (int i = 0; i < count; i++) {
            LightingLed led = leds[i];
            // Across the device, or around a fan ring so the fan seems to spin.
            double place = led.RingPosition >= 0 ? led.RingPosition : led.X * 0.8 + led.Y * 0.2;
            double phase = place - shift;
            output[i] = RgbColor.FromHsv((float)(360 * (phase - Math.Floor(phase))), 1, brightness);
          }
          return true;
        }

        case LightingEffectKind.Temperature:
        case LightingEffectKind.Load:
          return RenderSensor(effect, device, time, sensors, state, output.Slice(0, count));

        default:
          output.Slice(0, count).Clear();
          return false;
      }
    }

    private static bool RenderSensor(LightingEffect effect, LightingDevice device, double time,
      LightingSensorSnapshot sensors, EffectState state, Span<RgbColor> output) {
      bool load = effect.Kind == LightingEffectKind.Load;
      string? sensorId = effect.SensorId ??
        (load ? sensors.DefaultLoadSensor : sensors.DefaultTemperatureSensor);
      if (state.SensorId != sensorId || state.Kind != effect.Kind) {
        state.Reset();
        state.SensorId = sensorId;
        state.Kind = effect.Kind;
      }

      bool settling = false;
      if (sensors.TryGetValue(sensorId, out float target)) {
        if (float.IsNaN(state.Smoothed) || double.IsNaN(state.LastTime)) {
          state.Smoothed = target;
        } else {
          double dt = Math.Clamp(time - state.LastTime, 0, 1);
          float tau = load ? LoadSmoothingSeconds : TemperatureSmoothingSeconds;
          state.Smoothed += (target - state.Smoothed) * (float)(1 - Math.Exp(-dt / tau));
          // Keep going until the colour has fully arrived.
          settling = Math.Abs(target - state.Smoothed) > (effect.High - effect.Low) * 0.002f;
          if (!settling)
            state.Smoothed = target;
        }
        state.LastTime = time;
      }

      float value = state.Smoothed;
      float fraction = float.IsNaN(value) ? 0 : (value - effect.Low) / (effect.High - effect.Low);
      float brightness = effect.Brightness;

      if (!load) {
        // Above the hot end the colour pulses gently, so a glance tells
        // "hot" from "too hot".
        bool alert = fraction >= 1 && !float.IsNaN(value);
        float pulse = alert ? 0.55f + 0.45f * (float)((1 + Math.Cos(2 * Math.PI * time * 1.2)) / 2) : 1f;
        output.Fill(Sample(effect.Gradient, fraction).Scale(brightness * pulse));
        return settling || alert;
      }

      fraction = Math.Clamp(fraction, 0f, 1f);
      if (device.GridColumns < 4) {
        // Too few LEDs in a row for a meter: the whole device takes the colour.
        output.Fill(Sample(effect.Gradient, fraction).Scale(brightness));
        return settling;
      }
      IReadOnlyList<LightingLed> leds = device.Leds;
      float filled = fraction * device.GridColumns;
      for (int i = 0; i < output.Length; i++) {
        LightingLed led = leds[i];
        // Rings fill clockwise from the top, everything else left to right.
        float lit, place;
        if (led.RingPosition >= 0) {
          place = led.RingPosition;
          lit = Math.Clamp(fraction * led.RingCount - led.RingPosition * led.RingCount, 0f, 1f);
        } else {
          place = led.X;
          lit = Math.Clamp(filled - led.Column, 0f, 1f);
        }
        output[i] = Sample(effect.Gradient, place).Scale(brightness * (0.07f + 0.93f * lit));
      }
      return settling;
    }
  }
}
