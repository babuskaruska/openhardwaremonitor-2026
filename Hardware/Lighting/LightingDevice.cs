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

  /// <summary>What a lighting device is, for icons and sensible defaults.</summary>
  public enum LightingDeviceKind {
    Unknown,
    Motherboard,
    Memory,
    GraphicsCard,
    Cooler,
    LedStrip,
    Keyboard,
    Mouse,
    Mousepad,
    Headset,
    HeadsetStand,
    Gamepad,
    Light,
    Speaker,
    Virtual,
    Storage,
    Case,
    Microphone,
    Accessory,
    Keypad
  }

  public enum LightingZoneShape {
    /// <summary>One colour for the whole zone (a logo, a single-colour fan).</summary>
    Single,
    /// <summary>A row of LEDs: strips, RAM sticks, fan rings.</summary>
    Linear,
    /// <summary>A 2-D grid such as a keyboard.</summary>
    Matrix
  }

  /// <summary>One LED and where it sits in its device's layout.</summary>
  public sealed class LightingLed {

    public LightingLed(int index, string name, float x, float y) {
      Index = index;
      Name = name;
      X = x;
      Y = y;
    }

    /// <summary>Position in the device's colour buffer.</summary>
    public int Index { get; }

    public string Name { get; }

    /// <summary>Horizontal position, 0 (left) to 1 (right).</summary>
    public float X { get; }

    /// <summary>Vertical position, 0 (top) to 1 (bottom).</summary>
    public float Y { get; }

    /// <summary>Layout column, for drawing a grid preview.</summary>
    public float Column { get; internal set; }

    /// <summary>Layout row, for drawing a grid preview; fractional on rings.</summary>
    public float Row { get; internal set; }

    /// <summary>
    /// Position around a ring, 0 (top) going clockwise to just under 1, or -1
    /// when the LED is not on a ring. Lets effects run around fans.
    /// </summary>
    public float RingPosition { get; internal set; } = -1;

    /// <summary>Number of LEDs on this LED's ring, or 0.</summary>
    public int RingCount { get; internal set; }
  }

  /// <summary>A named group of consecutive LEDs.</summary>
  public sealed class LightingZone {

    public LightingZone(string name, LightingZoneShape shape, int ledCount,
      int matrixWidth = 0, int matrixHeight = 0, int[]? matrixMap = null) {
      if (ledCount < 0)
        throw new ArgumentOutOfRangeException(nameof(ledCount));
      Name = name;
      Shape = shape;
      LedCount = ledCount;
      if (shape == LightingZoneShape.Matrix && matrixMap != null && matrixWidth > 0 &&
        matrixHeight > 0 && matrixMap.Length == matrixWidth * matrixHeight) {
        MatrixWidth = matrixWidth;
        MatrixHeight = matrixHeight;
        MatrixMap = matrixMap;
      } else if (shape == LightingZoneShape.Matrix) {
        // A matrix without a usable map is drawn as a row.
        Shape = LightingZoneShape.Linear;
      }
      // Fans and pump heads carry their LEDs in a circle. Backends describe
      // them as plain rows, so the name is the only hint; a wrong guess
      // only changes how the preview is drawn.
      IsRing = Shape == LightingZoneShape.Linear && ledCount >= 6 && ledCount <= 64 &&
        (Contains(name, "fan") || Contains(name, "ring") || Contains(name, "pump"));
      RingDiameter = IsRing ? Math.Max(3, (int)Math.Ceiling(ledCount * 0.8 / Math.PI) + 1) : 0;
    }

    private static bool Contains(string text, string word) {
      return text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>The LEDs form a circle (a fan or pump head), laid out as one.</summary>
    public bool IsRing { get; }

    /// <summary>Diameter of a ring in layout cells, so neighbouring LEDs do not overlap.</summary>
    internal int RingDiameter { get; }

    public string Name { get; }

    public LightingZoneShape Shape { get; }

    public int LedCount { get; }

    /// <summary>Index of the zone's first LED in the device buffer.</summary>
    public int StartIndex { get; internal set; }

    public int MatrixWidth { get; }

    public int MatrixHeight { get; }

    /// <summary>Row-major; each cell holds an LED index within the zone, or -1.</summary>
    public int[]? MatrixMap { get; }
  }

  /// <summary>
  /// A backend-neutral lighting device: zones of LEDs with a layout. The
  /// layout puts every zone on its own band of rows, matrix zones as their
  /// grid and linear zones as one row spread across the full width, so
  /// spatial effects (a rainbow wave) and the preview agree on where each LED
  /// is.
  /// </summary>
  public sealed class LightingDevice {

    private readonly LightingLed[] leds;

    public LightingDevice(string id, string name, string vendor, LightingDeviceKind kind,
      IReadOnlyList<LightingZone> zones, IReadOnlyList<string>? ledNames = null) {
      Id = id;
      Name = name;
      Vendor = vendor;
      Kind = kind;
      Zones = zones;

      // Consecutive rings (the fans on one controller) share a band side
      // by side, with one empty cell between them.
      int count = 0;
      int columns = 1;
      int rows = 0;
      for (int z = 0; z < zones.Count; z++) {
        LightingZone zone = zones[z];
        zone.StartIndex = count;
        count += zone.LedCount;
        if (zone.LedCount == 0)
          continue;
        if (zone.Shape == LightingZoneShape.Matrix) {
          columns = Math.Max(columns, zone.MatrixWidth);
          rows += zone.MatrixHeight;
        } else if (zone.IsRing) {
          int width = zone.RingDiameter, height = zone.RingDiameter;
          while (z + 1 < zones.Count && zones[z + 1].IsRing) {
            z++;
            zones[z].StartIndex = count;
            count += zones[z].LedCount;
            width += 1 + zones[z].RingDiameter;
            height = Math.Max(height, zones[z].RingDiameter);
          }
          columns = Math.Max(columns, width);
          rows += height;
        } else {
          columns = Math.Max(columns, zone.LedCount);
          rows += 1;
        }
      }
      GridColumns = columns;
      GridRows = Math.Max(1, rows);

      leds = new LightingLed[count];
      int row = 0;
      for (int z = 0; z < zones.Count; z++) {
        LightingZone zone = zones[z];
        if (zone.LedCount == 0)
          continue;
        if (zone.Shape == LightingZoneShape.Matrix) {
          LayoutMatrix(zone, row, ledNames);
          row += zone.MatrixHeight;
        } else if (zone.IsRing) {
          int height = 0;
          float left = 0;
          for (; z < zones.Count && zones[z].IsRing; z++) {
            LayoutRing(zones[z], left, row, ledNames);
            left += zones[z].RingDiameter + 1;
            height = Math.Max(height, zones[z].RingDiameter);
          }
          z--;
          row += height;
        } else {
          for (int i = 0; i < zone.LedCount; i++) {
            float column = zone.LedCount == 1 ? (columns - 1) / 2f
              : i * (columns - 1) / (float)(zone.LedCount - 1);
            Place(zone.StartIndex + i, column, row, ledNames);
          }
          row += 1;
        }
      }
    }

    /// <summary>LEDs around a circle, the first at the top, going clockwise.</summary>
    private void LayoutRing(LightingZone zone, float left, int top, IReadOnlyList<string>? ledNames) {
      float radius = (zone.RingDiameter - 1) / 2f;
      for (int i = 0; i < zone.LedCount; i++) {
        double angle = -Math.PI / 2 + 2 * Math.PI * i / zone.LedCount;
        Place(zone.StartIndex + i, left + radius + radius * (float)Math.Cos(angle),
          top + radius + radius * (float)Math.Sin(angle), ledNames);
        leds[zone.StartIndex + i].RingPosition = i / (float)zone.LedCount;
        leds[zone.StartIndex + i].RingCount = zone.LedCount;
      }
    }

    private void LayoutMatrix(LightingZone zone, int firstRow, IReadOnlyList<string>? ledNames) {
      int width = zone.MatrixWidth, height = zone.MatrixHeight;
      int[] map = zone.MatrixMap!;
      for (int y = 0; y < height; y++) {
        for (int x = 0; x < width; x++) {
          int led = map[y * width + x];
          if (led >= 0 && led < zone.LedCount && leds[zone.StartIndex + led] == null)
            Place(zone.StartIndex + led, x, firstRow + y, ledNames);
        }
      }
      // LEDs the map leaves out still need a place: the bottom row, in order.
      int spare = 0;
      for (int i = 0; i < zone.LedCount; i++)
        if (leds[zone.StartIndex + i] == null)
          Place(zone.StartIndex + i, Math.Min(width - 1, spare++), firstRow + height - 1, ledNames);
    }

    private void Place(int index, float column, float row, IReadOnlyList<string>? ledNames) {
      float x = GridColumns > 1 ? column / (GridColumns - 1) : 0.5f;
      float y = GridRows > 1 ? row / (GridRows - 1) : 0.5f;
      string name = ledNames != null && index < ledNames.Count ? ledNames[index] : "LED " + (index + 1);
      leds[index] = new LightingLed(index, name, x, y) { Column = column, Row = row };
    }

    /// <summary>Stable across restarts, used to remember per-device settings.</summary>
    public string Id { get; }

    public string Name { get; }

    public string Vendor { get; }

    public LightingDeviceKind Kind { get; }

    public IReadOnlyList<LightingZone> Zones { get; }

    public IReadOnlyList<LightingLed> Leds => leds;

    public int LedCount => leds.Length;

    /// <summary>Width of the layout grid, in LED cells.</summary>
    public int GridColumns { get; }

    /// <summary>Height of the layout grid, in LED cells.</summary>
    public int GridRows { get; }

    /// <summary>For the owning backend only, for example an OpenRGB controller index.</summary>
    public object? Tag { get; set; }

    public override string ToString() {
      return Name;
    }
  }
}
