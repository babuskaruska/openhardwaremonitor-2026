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

    /// <summary>Layout row, for drawing a grid preview.</summary>
    public int Row { get; internal set; }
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
    }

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

      int count = 0;
      int columns = 1;
      int rows = 0;
      foreach (LightingZone zone in zones) {
        zone.StartIndex = count;
        count += zone.LedCount;
        if (zone.LedCount == 0)
          continue;
        if (zone.Shape == LightingZoneShape.Matrix) {
          columns = Math.Max(columns, zone.MatrixWidth);
          rows += zone.MatrixHeight;
        } else {
          columns = Math.Max(columns, zone.LedCount);
          rows += 1;
        }
      }
      GridColumns = columns;
      GridRows = Math.Max(1, rows);

      leds = new LightingLed[count];
      int row = 0;
      foreach (LightingZone zone in zones) {
        if (zone.LedCount == 0)
          continue;
        if (zone.Shape == LightingZoneShape.Matrix) {
          LayoutMatrix(zone, row, ledNames);
          row += zone.MatrixHeight;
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

    private void Place(int index, float column, int row, IReadOnlyList<string>? ledNames) {
      float x = GridColumns > 1 ? column / (GridColumns - 1) : 0.5f;
      float y = GridRows > 1 ? row / (float)(GridRows - 1) : 0.5f;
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
