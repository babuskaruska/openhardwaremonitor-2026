/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Lighting.OpenRgb {

  /// <summary>Mode flags as defined by OpenRGB's RGBController.h.</summary>
  [Flags]
  internal enum OpenRgbModeFlags : uint {
    None = 0,
    HasSpeed = 1 << 0,
    HasDirectionLeftRight = 1 << 1,
    HasDirectionUpDown = 1 << 2,
    HasDirectionHorizontalVertical = 1 << 3,
    HasBrightness = 1 << 4,
    HasPerLedColor = 1 << 5,
    HasModeSpecificColor = 1 << 6,
    HasRandomColor = 1 << 7,
    ManualSave = 1 << 8,
    AutomaticSave = 1 << 9
  }

  /// <summary>One lighting mode of a controller, as the server describes it.</summary>
  internal sealed class OpenRgbMode {
    public string Name { get; set; } = "";
    /// <summary>Device-internal value; must be echoed back in UPDATEMODE.</summary>
    public int Value { get; set; }
    public OpenRgbModeFlags Flags { get; set; }
    public uint SpeedMin { get; set; }
    public uint SpeedMax { get; set; }
    /// <summary>Protocol 3 and later.</summary>
    public uint BrightnessMin { get; set; }
    /// <summary>Protocol 3 and later.</summary>
    public uint BrightnessMax { get; set; }
    public uint ColorsMin { get; set; }
    public uint ColorsMax { get; set; }
    public uint Speed { get; set; }
    /// <summary>Protocol 3 and later.</summary>
    public uint Brightness { get; set; }
    public uint Direction { get; set; }
    /// <summary>0 none, 1 per LED, 2 mode specific, 3 random.</summary>
    public uint ColorMode { get; set; }
    public RgbColor[] Colors { get; set; } = Array.Empty<RgbColor>();

    public override string ToString() {
      return Name;
    }
  }

  /// <summary>A run of LEDs inside a zone (protocol 4 and later).</summary>
  internal sealed class OpenRgbSegment {
    public string Name { get; set; } = "";
    public int Type { get; set; }
    public uint StartIndex { get; set; }
    public uint LedCount { get; set; }
  }

  internal sealed class OpenRgbZone {
    public string Name { get; set; } = "";
    /// <summary>0 single, 1 linear, 2 matrix.</summary>
    public int Type { get; set; }
    public uint LedsMin { get; set; }
    public uint LedsMax { get; set; }
    public uint LedCount { get; set; }
    public uint MatrixHeight { get; set; }
    public uint MatrixWidth { get; set; }
    /// <summary>Row-major LED indices within the zone; 0xFFFFFFFF marks an empty cell.</summary>
    public uint[]? MatrixMap { get; set; }
    public List<OpenRgbSegment> Segments { get; } = new List<OpenRgbSegment>();
    /// <summary>Protocol 5 and later.</summary>
    public uint Flags { get; set; }

    public override string ToString() {
      return Name;
    }
  }

  internal sealed class OpenRgbLed {
    public string Name { get; set; } = "";
    public uint Value { get; set; }
  }

  /// <summary>Everything REQUEST_CONTROLLER_DATA returns about one device.</summary>
  internal sealed class OpenRgbController {
    /// <summary>The device index on the server at the time it was read.</summary>
    public int Index { get; set; }
    /// <summary>OpenRGB's device_type.</summary>
    public int Type { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Protocol 1 and later.</summary>
    public string Vendor { get; set; } = "";
    public string Description { get; set; } = "";
    public string Version { get; set; } = "";
    public string Serial { get; set; } = "";
    public string Location { get; set; } = "";
    public int ActiveMode { get; set; }
    public List<OpenRgbMode> Modes { get; } = new List<OpenRgbMode>();
    public List<OpenRgbZone> Zones { get; } = new List<OpenRgbZone>();
    public List<OpenRgbLed> Leds { get; } = new List<OpenRgbLed>();
    public RgbColor[] Colors { get; set; } = Array.Empty<RgbColor>();
    /// <summary>Protocol 5 and later.</summary>
    public List<string> LedDisplayNames { get; } = new List<string>();
    /// <summary>Protocol 5 and later.</summary>
    public uint Flags { get; set; }

    /// <summary>The mode OpenRGB uses for software control, or -1.</summary>
    public int FindDirectMode() {
      for (int i = 0; i < Modes.Count; i++)
        if (string.Equals(Modes[i].Name, "Direct", StringComparison.OrdinalIgnoreCase))
          return i;
      return -1;
    }

    public override string ToString() {
      return Name;
    }
  }
}
