/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Panels {

  /// <summary>
  /// The ready-made panels, sized for common small displays. They refer to
  /// sensors by default name and hardware kind (with the names other makers
  /// use as alternatives), so they work on any PC; colours are Bench roles,
  /// so each looks right on its palette.
  /// </summary>
  public static class PanelPresets {

    public sealed class Preset {
      public Preset(string id, string name, int width, int height, string description, Func<PanelDocument> create) {
        Id = id;
        Name = name;
        Width = width;
        Height = height;
        Description = description;
        Create = create;
      }

      public string Id { get; }
      public string Name { get; }
      public int Width { get; }
      public int Height { get; }
      public string Description { get; }
      public Func<PanelDocument> Create { get; }
    }

    public static readonly Preset[] All = {
      new Preset("minimal", "Minimal", 1024, 600, "The time and two large temperatures with their loads. For a 7\" 1024 × 600 screen.", Minimal),
      new Preset("gaming", "Gaming", 1280, 800, "Two temperature gauges, clocks, power and a GPU load graph. For a 1280 × 800 screen.", Gaming),
      new Preset("technical", "Technical", 1280, 800, "Every main reading in ruled rows with graphs, on paper. For a 1280 × 800 screen.", Technical),
      new Preset("wide", "Wide", 1920, 480, "A strip of modules for a 1920 × 480 bar display.", Wide),
    };

    public static Preset? Find(string id) {
      foreach (Preset p in All)
        if (string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase))
          return p;
      return null;
    }

    public static PanelDocument? Create(string id) {
      Preset? preset = Find(id);
      if (preset == null)
        return null;
      PanelDocument d = preset.Create();
      d.EnsureIds();
      return d;
    }

    // ---- Sensors by role ----

    private static PanelSensorRef S(string name, SensorType type, HardwareType hardware, params string[] alternatives) {
      return new PanelSensorRef { Name = name, Type = type, Hardware = hardware, Alternatives = new List<string>(alternatives) };
    }

    private static PanelSensorRef CpuTemp() => S("CPU Package", SensorType.Temperature, HardwareType.CPU, "CPU Tctl", "CPU Core Max", "CPU Core");
    private static PanelSensorRef CpuLoad() => S("CPU Total", SensorType.Load, HardwareType.CPU);
    private static PanelSensorRef CpuPower() => S("CPU Package", SensorType.Power, HardwareType.CPU, "CPU Cores");
    private static PanelSensorRef CpuClock() => S("CPU Cores (Average)", SensorType.Clock, HardwareType.CPU, "P-Core #1", "CPU Core #1", "CPU Core");
    private static PanelSensorRef GpuTemp() => S("GPU Core", SensorType.Temperature, HardwareType.GpuNvidia);
    private static PanelSensorRef GpuHotSpot() => S("GPU Hot Spot", SensorType.Temperature, HardwareType.GpuNvidia, "GPU Core");
    private static PanelSensorRef GpuLoad() => S("GPU Core", SensorType.Load, HardwareType.GpuNvidia);
    private static PanelSensorRef GpuPower() => S("GPU Power", SensorType.Power, HardwareType.GpuNvidia, "GPU Core", "GPU PPT");
    private static PanelSensorRef GpuClock() => S("GPU Core", SensorType.Clock, HardwareType.GpuNvidia);
    private static PanelSensorRef GpuFan() => S("GPU", SensorType.Fan, HardwareType.GpuNvidia, "GPU Fan");
    private static PanelSensorRef GpuMemory() => S("GPU Memory Used", SensorType.SmallData, HardwareType.GpuNvidia, "D3D Dedicated Memory Used");
    private static PanelSensorRef RamLoad() => S("Memory", SensorType.Load, HardwareType.RAM);
    private static PanelSensorRef RamUsed() => S("Used Memory", SensorType.Data, HardwareType.RAM);
    private static PanelSensorRef DriveTemp() => S("Temperature", SensorType.Temperature, HardwareType.HDD);
    private static PanelSensorRef DriveUsed() => S("Used Space", SensorType.Load, HardwareType.HDD);
    private static PanelSensorRef NetDown() => S("Download Speed", SensorType.Throughput, HardwareType.Network);
    private static PanelSensorRef NetUp() => S("Upload Speed", SensorType.Throughput, HardwareType.Network);

    // Temperatures turn warm and hot; loads only hot when pinned.
    private static List<PanelThreshold> Temp(float warm, float hot) {
      return new List<PanelThreshold> {
        new PanelThreshold { At = warm, Color = "@warm" }, new PanelThreshold { At = hot, Color = "@hot" }
      };
    }

    // A GPU at full load is normal in a game, so its load has no warning colours.
    private static List<PanelThreshold> None() {
      return new List<PanelThreshold>();
    }

    private static List<PanelThreshold> Load() {
      return new List<PanelThreshold> {
        new PanelThreshold { At = 90, Color = "@warm" }, new PanelThreshold { At = 98, Color = "@hot" }
      };
    }

    // ---- Element helpers ----

    private sealed class Builder {
      public readonly PanelDocument D;

      public Builder(string name, int w, int h, string palette) {
        D = new PanelDocument { Name = name, Width = w, Height = h, Palette = palette, Grid = 8 };
      }

      private PanelElement Add(PanelElement e) {
        D.Elements.Add(e);
        return e;
      }

      public PanelElement Group(float x, float y, float w, float h, string? title, string? fill = "@surface") {
        return Add(new PanelElement {
          Type = PanelElementType.Group, X = x, Y = y, W = w, H = h, Text = title, Font = "caption", FontSize = 13,
          Color = "@caption", Fill = fill, Border = "@border"
        });
      }

      public PanelElement Caption(float x, float y, float w, string text, float size = 13, string align = "left") {
        return Add(new PanelElement {
          Type = PanelElementType.Text, X = x, Y = y, W = w, H = size * 1.6f, Text = text, Font = "caption",
          FontSize = size, Color = "@caption", Align = align
        });
      }

      public PanelElement Label(float x, float y, float w, string text, float size, string color = "@secondary",
        string align = "left") {
        return Add(new PanelElement {
          Type = PanelElementType.Text, X = x, Y = y, W = w, H = size * 1.5f, Text = text, Font = "text",
          FontSize = size, Color = color, Align = align
        });
      }

      public PanelElement Value(float x, float y, float w, float size, PanelSensorRef sensor,
        List<PanelThreshold>? thresholds = null, string align = "left", string font = "display", int decimals = 0) {
        return Add(new PanelElement {
          Type = PanelElementType.Value, X = x, Y = y, W = w, H = size * 1.3f, Sensor = sensor, Font = font,
          FontSize = size, Align = align, Decimals = decimals, Color = "@text",
          Thresholds = thresholds ?? new List<PanelThreshold>()
        });
      }

      public PanelElement Bar(float x, float y, float w, float h, PanelSensorRef sensor, float max = 100,
        List<PanelThreshold>? thresholds = null, int segments = 32) {
        return Add(new PanelElement {
          Type = PanelElementType.Bar, X = x, Y = y, W = w, H = h, Sensor = sensor, Min = 0, Max = max,
          Segments = segments, Color = "@signal", Fill = "@sunken", Thresholds = thresholds ?? Load()
        });
      }

      public PanelElement Gauge(float x, float y, float size, PanelSensorRef sensor, string caption, float max,
        List<PanelThreshold> thresholds) {
        return Add(new PanelElement {
          Type = PanelElementType.Gauge, X = x, Y = y, W = size, H = size, Sensor = sensor, Text = caption,
          Min = 0, Max = max, Font = "display", FontSize = size * 0.2f, Decimals = 0, Color = "@signal",
          Fill = "@sunken", Thickness = size * 0.055f, Thresholds = thresholds, Align = "center"
        });
      }

      public PanelElement Graph(float x, float y, float w, float h, PanelSensorRef sensor, string? caption,
        float min, float max, int seconds, List<PanelThreshold>? thresholds = null) {
        return Add(new PanelElement {
          Type = PanelElementType.Graph, X = x, Y = y, W = w, H = h, Sensor = sensor, Text = caption, Font = "caption",
          FontSize = 12, Min = min, Max = max, Seconds = seconds, Color = "@signal", Border = "@border",
          Thickness = 1.5f, Thresholds = thresholds ?? new List<PanelThreshold>()
        });
      }

      public PanelElement Clock(float x, float y, float w, float size, string format, string font = "display",
        string color = "@text", string align = "left") {
        return Add(new PanelElement {
          Type = PanelElementType.Clock, X = x, Y = y, W = w, H = size * 1.3f, Text = format, Font = font,
          FontSize = size, Color = color, Align = align
        });
      }

      public void Rule(float x, float y, float w) {
        Add(new PanelElement { Type = PanelElementType.Group, X = x, Y = y, W = w, H = 1, Fill = "@border", Color = "@border" });
      }
    }

    // ---- Minimal: 1024 × 600 ----

    private static PanelDocument Minimal() {
      Builder b = new Builder("Minimal", 1024, 600, "dark");
      b.Clock(40, 28, 400, 84, "HH:mm");
      b.Clock(44, 140, 520, 15, "dddd d MMMM", "caption", "@caption");
      b.Caption(600, 52, 384, "OHM BENCH", 13, "right");

      Module(b, 40, 196, "CPU", CpuTemp(), Temp(80, 92), CpuLoad(), Load());
      Module(b, 528, 196, "GPU", GpuTemp(), Temp(75, 85), GpuLoad(), None());
      return b.D;
    }

    private static void Module(Builder b, float x, float y, string title, PanelSensorRef temp,
      List<PanelThreshold> thresholds, PanelSensorRef load, List<PanelThreshold> loadThresholds) {
      const float w = 456, h = 364;
      b.Group(x, y, w, h, title);
      b.Caption(x + 28, y + 56, 200, "TEMPERATURE", 12);
      b.Value(x + 24, y + 76, w - 48, 120, temp, thresholds);
      b.Caption(x + 28, y + 252, 200, "LOAD", 12);
      b.Value(x + w - 228, y + 240, 200, 28, load, loadThresholds, "right", "figure");
      b.Bar(x + 28, y + 290, w - 56, 36, load, 100, loadThresholds, 28);
    }

    // ---- Gaming: 1280 × 800 ----

    private static PanelDocument Gaming() {
      Builder b = new Builder("Gaming", 1280, 800, "dark");
      b.Caption(48, 36, 300, "SYSTEM", 14);
      b.Clock(1232 - 400, 24, 400, 40, "HH:mm:ss", "figure", "@text", "right");

      b.Group(48, 96, 576, 456, "CPU");
      b.Gauge(48 + 128, 96 + 48, 320, CpuTemp(), "TEMPERATURE", 100, Temp(80, 92));
      Stat(b, 48 + 32, 96 + 368, "LOAD", CpuLoad(), Load());
      Stat(b, 48 + 208, 96 + 368, "CLOCK", CpuClock(), null);
      Stat(b, 48 + 384, 96 + 368, "POWER", CpuPower(), null);

      b.Group(656, 96, 576, 456, "GPU");
      b.Gauge(656 + 128, 96 + 48, 320, GpuTemp(), "TEMPERATURE", 100, Temp(75, 85));
      Stat(b, 656 + 32, 96 + 368, "LOAD", GpuLoad(), None());
      Stat(b, 656 + 208, 96 + 368, "CLOCK", GpuClock(), null);
      Stat(b, 656 + 384, 96 + 368, "POWER", GpuPower(), null);

      b.Group(48, 584, 1184, 176, null);
      b.Graph(72, 600, 1136, 144, GpuLoad(), "GPU LOAD · 2 MIN", 0, 100, 120, None()).Border = null;
      return b.D;
    }

    private static void Stat(Builder b, float x, float y, string caption, PanelSensorRef sensor,
      List<PanelThreshold>? thresholds) {
      b.Caption(x, y, 160, caption, 12);
      b.Value(x, y + 22, 160, 34, sensor, thresholds, "left", "figure");
    }

    // ---- Technical: 1280 × 800, paper ----

    private static PanelDocument Technical() {
      Builder b = new Builder("Technical", 1280, 800, "light");
      b.Label(40, 26, 600, "Sensor panel", 22, "@text");
      b.Clock(840, 30, 400, 20, "yyyy-MM-dd  HH:mm:ss", "mono", "@secondary", "right");
      b.Rule(40, 76, 1200);

      float colW = 584;
      float left = 40, right = 40 + colW + 32;
      float y = 100;
      b.Group(left, y, colW, 330, "PROCESSOR");
      Row(b, left, y + 44, colW, "Package temperature", CpuTemp(), Temp(80, 92), 1, 30, 105);
      Row(b, left, y + 114, colW, "Total load", CpuLoad(), Load(), 1, 0, 100);
      Row(b, left, y + 184, colW, "Package power", CpuPower(), null, 1, 0, 0);
      Row(b, left, y + 254, colW, "Average clock", CpuClock(), null, 0, 0, 0);

      b.Group(right, y, colW, 330, "GRAPHICS");
      Row(b, right, y + 44, colW, "Core temperature", GpuTemp(), Temp(75, 85), 1, 30, 100);
      Row(b, right, y + 114, colW, "Core load", GpuLoad(), None(), 1, 0, 100);
      Row(b, right, y + 184, colW, "Board power", GpuPower(), null, 1, 0, 0);
      Row(b, right, y + 254, colW, "Fan", GpuFan(), null, 0, 0, 0);

      y = 454;
      b.Group(left, y, colW, 260, "MEMORY AND STORAGE");
      Row(b, left, y + 44, colW, "Memory load", RamLoad(), Load(), 1, 0, 100);
      Row(b, left, y + 114, colW, "Memory used", RamUsed(), null, 1, 0, 0);
      Row(b, left, y + 184, colW, "Drive temperature", DriveTemp(), Temp(60, 70), 0, 20, 80);

      b.Group(right, y, colW, 260, "NETWORK");
      Row(b, right, y + 44, colW, "Download", NetDown(), null, 1, 0, 0);
      Row(b, right, y + 114, colW, "Upload", NetUp(), null, 1, 0, 0);
      Row(b, right, y + 184, colW, "Video memory used", GpuMemory(), null, 0, 0, 0);

      b.Rule(40, 738, 1200);
      b.Caption(40, 750, 800, "READINGS FROM OHM BENCH · GRAPHS SHOW THE LAST 60 SECONDS", 11);
      return b.D;
    }

    private static void Row(Builder b, float x, float y, float w, string label, PanelSensorRef sensor,
      List<PanelThreshold>? thresholds, int decimals, float min, float max) {
      b.Label(x + 24, y + 12, 220, label, 15);
      b.Graph(x + 250, y + 2, 150, 44, sensor, null, min, max, 60, thresholds).Border = null;
      PanelElement v = b.Value(x + 410, y + 4, w - 434, 30, sensor, thresholds, "right", "figure", decimals);
      v.Color = "@text";
      b.Rule(x + 24, y + 58, w - 48);
    }

    // ---- Wide: 1920 × 480 ----

    private static PanelDocument Wide() {
      Builder b = new Builder("Wide", 1920, 480, "dark");
      b.Clock(48, 40, 360, 96, "HH:mm");
      b.Clock(52, 176, 360, 16, "dddd", "caption", "@caption");
      b.Clock(52, 204, 360, 16, "d MMMM yyyy", "caption", "@caption");
      b.Caption(52, 400, 300, "OHM BENCH", 12);

      float x = 400, w = 360, gap = 24;
      Strip(b, x, w, "CPU", CpuTemp(), Temp(80, 92), CpuLoad(), Load());
      x += w + gap;
      Strip(b, x, w, "GPU", GpuTemp(), Temp(75, 85), GpuLoad(), None());
      x += w + gap;
      b.Group(x, 40, w, 400, "MEMORY");
      b.Caption(x + 24, 92, 200, "LOAD", 12);
      b.Value(x + 20, 110, w - 40, 88, RamLoad(), Load());
      b.Bar(x + 24, 236, w - 48, 28, RamLoad(), 100, Load(), 24);
      b.Caption(x + 24, 292, 200, "USED", 12);
      b.Value(x + 20, 312, w - 40, 40, RamUsed(), null, "left", "figure", 1);
      x += w + gap;
      w = 1920 - 48 - x;
      b.Group(x, 40, w, 400, "NETWORK");
      b.Caption(x + 24, 92, 200, "DOWN", 12);
      b.Value(x + 20, 110, w - 40, 44, NetDown(), null, "left", "figure", 1);
      b.Graph(x + 24, 176, w - 48, 80, NetDown(), null, 0, 0, 120).Border = null;
      b.Caption(x + 24, 280, 200, "UP", 12);
      b.Value(x + 20, 298, w - 40, 44, NetUp(), null, "left", "figure", 1);
      b.Graph(x + 24, 360, w - 48, 60, NetUp(), null, 0, 0, 120).Border = null;
      return b.D;
    }

    private static void Strip(Builder b, float x, float w, string title, PanelSensorRef temp,
      List<PanelThreshold> thresholds, PanelSensorRef load, List<PanelThreshold> loadThresholds) {
      b.Group(x, 40, w, 400, title);
      b.Caption(x + 24, 92, 200, "TEMPERATURE", 12);
      b.Value(x + 20, 110, w - 40, 88, temp, thresholds);
      b.Caption(x + 24, 236, 200, "LOAD", 12);
      b.Value(x + w - 184, 226, 160, 26, load, loadThresholds, "right", "figure");
      b.Bar(x + 24, 268, w - 48, 20, load, 100, loadThresholds, 24);
      b.Graph(x + 24, 312, w - 48, 104, temp, "60 S", 30, 100, 60, thresholds).Border = null;
    }
  }
}
