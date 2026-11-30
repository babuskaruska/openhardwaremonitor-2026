/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Panels;

namespace OpenHardwareMonitor.GUI.Panels {

  /// <summary>
  /// Plausible readings for designing without the sensor (and for the
  /// screenshots): steady per sensor type, with a slow drift for graphs.
  /// Clearly a preview: the designer labels the mode.
  /// </summary>
  internal static class PanelSampleValues {

    public static float? For(PanelElement element, double seconds) {
      SensorType? type = element.Sensor?.Type;
      string name = element.Sensor?.Name ?? "";
      int hash = 0;
      foreach (char c in name)
        hash = unchecked(hash * 31 + c);
      float phase = (hash & 0x7FFF) % 100 / 100f * 6.28f + (int)(type ?? 0);
      float wave = (float)(Math.Sin(seconds / 9.0 + phase) * 0.6 + Math.Sin(seconds / 2.3 + phase * 2) * 0.4);
      switch (type) {
        case SensorType.Temperature:
          if (element.Sensor?.Hardware == HardwareType.HDD)
            return 41 + wave;
          return (name.StartsWith("GPU", StringComparison.Ordinal) ? 63 : 71) + 4 * wave;
        case SensorType.Load:
          if (element.Sensor?.Hardware == HardwareType.RAM)
            return 47 + wave;
          if (element.Sensor?.Hardware == HardwareType.HDD)
            return name == "Total Activity" ? 14 + 10 * wave : 62;
          return (name.StartsWith("GPU", StringComparison.Ordinal) ? 88 : 41) + 9 * wave;
        case SensorType.Power:
          return (name.StartsWith("GPU", StringComparison.Ordinal) ? 186 : 96) + 12 * wave;
        case SensorType.Clock:
          return (name.StartsWith("GPU", StringComparison.Ordinal) ? 1905 : 4870) + 40 * wave;
        case SensorType.Fan:
          return 1240 + 60 * wave;
        case SensorType.Control:
          return 46 + 4 * wave;
        case SensorType.Data:
          return 17.6f + 0.2f * wave;
        case SensorType.SmallData:
          return 6342 + 50 * wave;
        case SensorType.Throughput:
          return name.StartsWith("Upload", StringComparison.Ordinal) ? 0.42f + 0.3f * wave : 3.1f + 2.4f * wave;
        case SensorType.Voltage:
          return 1.21f + 0.01f * wave;
        default:
          return element.Min + (element.Max - element.Min) * (0.55f + 0.1f * wave);
      }
    }
  }
}
