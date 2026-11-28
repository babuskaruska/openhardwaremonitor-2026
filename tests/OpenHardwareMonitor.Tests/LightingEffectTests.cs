/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Lighting;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class LightingEffectTests {

    private sealed class MemorySettings : ISettings {
      public readonly Dictionary<string, string> Values = new Dictionary<string, string>();
      public bool Contains(string name) => Values.ContainsKey(name);
      public void SetValue(string name, string value) => Values[name] = value;
      public string GetValue(string name, string value) => Values.TryGetValue(name, out string? v) ? v : value;
      public void Remove(string name) => Values.Remove(name);
    }

    private static RgbColor[] Render(LightingEffect effect, LightingDevice device, double time,
      LightingSensorSnapshot? sensors = null, EffectState? state = null) {
      RgbColor[] colors = new RgbColor[device.LedCount];
      EffectRenderer.Render(effect, device, time, sensors ?? LightingSensorSnapshot.Empty,
        state ?? new EffectState(), colors);
      return colors;
    }

    [Fact]
    public void ColourConversions() {
      Assert.Equal(new RgbColor(255, 0, 0), RgbColor.FromHsv(0, 1, 1));
      Assert.Equal(new RgbColor(0, 255, 0), RgbColor.FromHsv(120, 1, 1));
      Assert.Equal(new RgbColor(0, 0, 255), RgbColor.FromHsv(-120, 1, 1));
      new RgbColor(255, 128, 0).ToHsv(out float h, out float s, out float v);
      Assert.InRange(h, 29.5f, 30.5f);
      Assert.Equal(1f, s);
      Assert.Equal(1f, v);
      Assert.True(RgbColor.TryParse("#3d8bff", out RgbColor parsed));
      Assert.Equal("#3D8BFF", parsed.ToString());
      Assert.False(RgbColor.TryParse("blue", out _));
      Assert.Equal(new RgbColor(50, 0, 100), new RgbColor(100, 0, 200).Scale(0.5f));
    }

    [Fact]
    public void OffAndStatic() {
      LightingDevice strip = LightingEngineTests.Strip("s", 5);
      Assert.All(Render(LightingEffect.Off, strip, 3), c => Assert.Equal(RgbColor.Black, c));
      LightingEffect red = new LightingEffect(LightingEffectKind.Static, new RgbColor(200, 10, 0), brightness: 0.5f);
      Assert.All(Render(red, strip, 3), c => Assert.Equal(new RgbColor(100, 5, 0), c));
    }

    [Fact]
    public void BreathingRisesAndFallsWithinItsPeriod() {
      LightingDevice strip = LightingEngineTests.Strip("s", 1);
      LightingEffect effect = new LightingEffect(LightingEffectKind.Breathing, RgbColor.White, speed: 0);
      double period = EffectRenderer.Period(0, 7, 1.2);
      Assert.Equal(7, period, 3);
      byte dark = Render(effect, strip, 0)[0].R;
      byte bright = Render(effect, strip, period / 2)[0].R;
      Assert.InRange(dark, 1, 20);
      Assert.Equal(255, bright);
      Assert.Equal(dark, Render(effect, strip, period)[0].R);
    }

    [Fact]
    public void RainbowWaveSpreadsHuesAcrossTheDevice() {
      LightingDevice strip = LightingEngineTests.Strip("s", 12);
      RgbColor[] colors = Render(new LightingEffect(LightingEffectKind.RainbowWave), strip, 0);
      Assert.True(colors.Distinct().Count() >= 10);
      RgbColor[] later = Render(new LightingEffect(LightingEffectKind.RainbowWave), strip, 0.5);
      Assert.NotEqual(colors[0], later[0]);
      // Colour cycle paints every LED the same.
      Assert.Single(Render(new LightingEffect(LightingEffectKind.ColorCycle), strip, 1.3).Distinct());
    }

    [Fact]
    public void TemperatureMapsLowToCoolAndHighToHotWithAnAlertPulse() {
      LightingDevice strip = LightingEngineTests.Strip("s", 3);
      LightingEffect effect = new LightingEffect(LightingEffectKind.Temperature, low: 40, high: 80);
      Func<float, LightingSensorSnapshot> at = value => new LightingSensorSnapshot(
        new Dictionary<string, float> { ["cpu"] = value }, "cpu", null);

      Assert.Equal(EffectRenderer.Sample(LightingGradient.IceToFire, 0), Render(effect, strip, 0, at(20))[0]);
      RgbColor middle = Render(effect, strip, 0, at(60))[0];
      Assert.True(middle.R > 200 && middle.G > 200 && middle.B > 200, middle.ToString());
      Assert.Equal(EffectRenderer.Sample(LightingGradient.IceToFire, 1), Render(effect, strip, 0, at(80))[0]);

      // Above the hot end it pulses.
      EffectState state = new EffectState();
      RgbColor[] a = Render(effect, strip, 0, at(95), state);
      RgbColor[] b = Render(effect, strip, 0.4, at(95), state);
      Assert.NotEqual(a[0], b[0]);

      // No reading yet: the cool end, not black and not an exception.
      Assert.Equal(EffectRenderer.Sample(LightingGradient.IceToFire, 0), Render(effect, strip, 0)[0]);
    }

    [Fact]
    public void SmoothingFollowsTheSensorGradually() {
      LightingDevice strip = LightingEngineTests.Strip("s", 1);
      LightingEffect effect = new LightingEffect(LightingEffectKind.Temperature, sensorId: "t", low: 0, high: 100);
      EffectState state = new EffectState();
      Func<float, LightingSensorSnapshot> at = value => new LightingSensorSnapshot(
        new Dictionary<string, float> { ["t"] = value }, null, null);
      RgbColor[] colors = new RgbColor[1];
      EffectRenderer.Render(effect, strip, 0, at(0), state, colors);
      Assert.Equal(0, state.SmoothedValue);
      // (90, below the hot end: at or above it the colour pulses on purpose.)
      Assert.True(EffectRenderer.Render(effect, strip, 1.0, at(90), state, colors));
      // Two thirds of the 1.5 s time constant: 1 - e^(-2/3), about 49 % of the way.
      Assert.InRange(state.SmoothedValue, 41, 47);
      for (double t = 1.1; t < 20; t += 0.1)
        EffectRenderer.Render(effect, strip, t, at(90), state, colors);
      Assert.Equal(90, state.SmoothedValue);
      Assert.False(EffectRenderer.Render(effect, strip, 20.1, at(90), state, colors));
    }

    [Fact]
    public void LoadFillsAMeterOnRowsAndColoursSmallDevices() {
      LightingDevice strip = LightingEngineTests.Strip("s", 10);
      LightingEffect effect = new LightingEffect(LightingEffectKind.Load);
      Assert.Equal(0, effect.Low);
      Assert.Equal(100, effect.High);
      LightingSensorSnapshot half = new LightingSensorSnapshot(
        new Dictionary<string, float> { ["load"] = 50 }, null, "load");
      RgbColor[] colors = Render(effect, strip, 0, half);
      int lit = colors.Count(c => Math.Max(c.R, Math.Max(c.G, c.B)) > 60);
      Assert.Equal(5, lit);

      LightingDevice single = new LightingDevice("x", "x", "", LightingDeviceKind.Light,
        new[] { new LightingZone("Logo", LightingZoneShape.Single, 1) });
      Assert.Equal(EffectRenderer.Sample(effect.Gradient, 0.5f), Render(effect, single, 0, half)[0]);
    }

    [Fact]
    public void EffectsSerialiseAndParse() {
      LightingEffect effect = new LightingEffect(LightingEffectKind.Temperature, new RgbColor(1, 2, 3),
        0.25f, 0.75f, "/nvidiagpu/0/temperature;0", 33, 77, LightingGradient.Aurora);
      Assert.True(LightingEffect.TryParse(effect.Serialize(), out LightingEffect parsed));
      Assert.Equal(effect, parsed);
      Assert.Equal("/nvidiagpu/0/temperature;0", parsed.SensorId);

      Assert.False(LightingEffect.TryParse("kind=Disco", out _));
      Assert.False(LightingEffect.TryParse("", out _));
      Assert.True(LightingEffect.TryParse("kind=static;speed=9;brightness=-1", out LightingEffect clamped));
      Assert.Equal(1f, clamped.Speed);
      Assert.Equal(0f, clamped.Brightness);
      Assert.Equal(LightingEffect.DefaultColor, clamped.Color);

      LightingEffect load = new LightingEffect(LightingEffectKind.Temperature).WithKind(LightingEffectKind.Load);
      Assert.Equal(LightingGradient.Traffic, load.Gradient);
      Assert.Equal(100, load.High);
    }

    [Fact]
    public void LayoutPlacesMatrixAndLinearZones() {
      int[] map = { 0, 1, 2, -1, 3, 4 }; // 3x2 with a gap
      LightingDevice device = new LightingDevice("d", "d", "", LightingDeviceKind.Keyboard, new[] {
        new LightingZone("Keys", LightingZoneShape.Matrix, 5, 3, 2, map),
        new LightingZone("Bar", LightingZoneShape.Linear, 2)
      });
      Assert.Equal(3, device.GridColumns);
      Assert.Equal(3, device.GridRows);
      Assert.Equal(0f, device.Leds[0].X);
      Assert.Equal(1f, device.Leds[2].X);
      Assert.Equal(0.5f, device.Leds[3].X); // second row, middle
      Assert.Equal(0.5f, device.Leds[3].Y);
      Assert.Equal(1f, device.Leds[6].Y);   // the bar's second LED, bottom right
      Assert.Equal(1f, device.Leds[6].X);

      // A matrix without a map falls back to a row.
      LightingZone broken = new LightingZone("K", LightingZoneShape.Matrix, 4, 2, 2, new[] { 0 });
      Assert.Equal(LightingZoneShape.Linear, broken.Shape);
    }

    [Fact]
    public void FansAreLaidOutAsRingsSideBySide() {
      LightingDevice hub = new LightingDevice("h", "Hub", "", LightingDeviceKind.Cooler, new[] {
        new LightingZone("Fan 1", LightingZoneShape.Linear, 16),
        new LightingZone("Fan 2", LightingZoneShape.Linear, 16),
        new LightingZone("Strip", LightingZoneShape.Linear, 10)
      });
      Assert.True(hub.Zones[0].IsRing);
      Assert.False(hub.Zones[2].IsRing);
      Assert.Equal(16, hub.Zones[1].StartIndex);
      Assert.Equal(32, hub.Zones[2].StartIndex);
      // Two rings of diameter 6 with a gap, then the strip row.
      Assert.Equal(13, hub.GridColumns);
      Assert.Equal(7, hub.GridRows);
      LightingLed top = hub.Leds[0], bottom = hub.Leds[8];
      Assert.Equal(2.5f, top.Column, 3);
      Assert.Equal(0f, top.Row, 3);
      Assert.Equal(5f, bottom.Row, 3);
      Assert.True(hub.Leds[16].Column > 6);   // the second fan sits to the right
      Assert.Equal(6f, hub.Leds[40].Row, 3);   // the strip below
      Assert.All(hub.Leds, led => Assert.InRange(led.X, 0f, 1f));
      Assert.All(hub.Leds, led => Assert.InRange(led.Y, 0f, 1f));
      Assert.Equal(0.5f, hub.Leds[24].RingPosition, 3);
      Assert.Equal(-1f, hub.Leds[40].RingPosition);

      // Load fills each ring clockwise: at 50 % the first half of each fan is lit.
      LightingSensorSnapshot half = new LightingSensorSnapshot(
        new Dictionary<string, float> { ["load"] = 50 }, null, "load");
      RgbColor[] colors = Render(new LightingEffect(LightingEffectKind.Load), hub, 0, half);
      Func<RgbColor, bool> isLit = c => Math.Max(c.R, Math.Max(c.G, c.B)) > 60;
      Assert.Equal(8, colors.Take(16).Count(isLit));
      Assert.True(isLit(colors[0]) && !isLit(colors[15]));
    }

    [Fact]
    public void SettingsRoundTripAndDefaultToOff() {
      MemorySettings store = new MemorySettings();
      LightingSettings settings = new LightingSettings(store);
      Assert.False(settings.ControlEnabled);
      Assert.Equal("127.0.0.1", settings.OpenRgbHost);
      Assert.Equal(6742, settings.OpenRgbPort);
      Assert.Equal(LightingReleaseMode.LeaveAsIs, settings.ReleaseMode);

      settings.ControlEnabled = true;
      settings.OpenRgbPort = 7000;
      settings.ReleaseMode = LightingReleaseMode.Restore;
      settings.AllDevicesEffect = new LightingEffect(LightingEffectKind.Static, RgbColor.White);
      settings.DeviceEffects = new Dictionary<string, LightingEffect> {
        ["openrgb:A"] = LightingEffect.Off,
        ["openrgb:B|x=1;y"] = new LightingEffect(LightingEffectKind.Load)
      };
      settings.Profiles = new List<LightingProfile> {
        new LightingProfile("Night", LightingEffect.Off),
        new LightingProfile("Gaming", new LightingEffect(LightingEffectKind.RainbowWave),
          new Dictionary<string, LightingEffect> { ["openrgb:A"] = new LightingEffect(LightingEffectKind.Temperature) })
      };

      LightingSettings reread = new LightingSettings(store);
      Assert.True(reread.ControlEnabled);
      Assert.Equal(7000, reread.OpenRgbPort);
      Assert.Equal(LightingReleaseMode.Restore, reread.ReleaseMode);
      Assert.Equal(LightingEffectKind.Static, reread.AllDevicesEffect.Kind);
      Assert.Equal(2, reread.DeviceEffects.Count);
      Assert.Equal(LightingEffectKind.Load, reread.DeviceEffects["openrgb:B|x=1;y"].Kind);
      List<LightingProfile> profiles = reread.Profiles;
      Assert.Equal(new[] { "Night", "Gaming" }, profiles.Select(p => p.Name));
      Assert.Equal(LightingEffectKind.Temperature, profiles[1].PerDevice["openrgb:A"].Kind);

      // Shrinking lists leaves no stale keys behind.
      reread.Profiles = new List<LightingProfile> { profiles[0] };
      reread.DeviceEffects = new Dictionary<string, LightingEffect>();
      Assert.DoesNotContain(store.Values.Keys, k => k.StartsWith("lighting.profile.1.", StringComparison.Ordinal));
      Assert.DoesNotContain(store.Values.Keys, k => k.StartsWith("lighting.device.", StringComparison.Ordinal));
      Assert.Single(new LightingSettings(store).Profiles);
    }
  }
}
