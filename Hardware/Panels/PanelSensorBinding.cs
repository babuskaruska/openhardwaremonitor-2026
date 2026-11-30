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
  /// Finds the sensor a panel element refers to. The identifier comes first
  /// (a rename changes only the display name, never the identifier); then the
  /// default name with the same sensor type on the same kind of hardware, so
  /// a panel survives another PC, a changed hardware order and a ready-made
  /// panel that knows names but not identifiers; then the alternatives.
  /// </summary>
  public static class PanelSensorBinding {

    /// <summary>A reference to <paramref name="sensor"/> with everything the fallbacks need.</summary>
    public static PanelSensorRef RefFor(ISensor sensor) {
      return new PanelSensorRef {
        Id = sensor.Identifier.ToString(),
        Name = sensor.DefaultName,
        Type = sensor.SensorType,
        Hardware = sensor.Hardware?.HardwareType
      };
    }

    /// <summary>Every sensor of every hardware and sub-hardware.</summary>
    public static List<ISensor> AllSensors(IEnumerable<IHardware> hardware) {
      List<ISensor> list = new List<ISensor>();
      foreach (IHardware h in hardware)
        Collect(h, list, 0);
      return list;
    }

    private static void Collect(IHardware hardware, List<ISensor> list, int depth) {
      if (depth > 8)
        return;
      list.AddRange(hardware.Sensors);
      foreach (IHardware sub in hardware.SubHardware)
        Collect(sub, list, depth + 1);
    }

    /// <summary>The sensor for <paramref name="reference"/>, or null when nothing fits.</summary>
    public static ISensor? Resolve(PanelSensorRef? reference, IReadOnlyList<ISensor> sensors) {
      if (reference == null)
        return null;
      if (!string.IsNullOrEmpty(reference.Id)) {
        foreach (ISensor s in sensors)
          if (string.Equals(s.Identifier.ToString(), reference.Id, StringComparison.Ordinal) &&
            (!reference.Type.HasValue || s.SensorType == reference.Type.Value))
            return s;
      }
      ISensor? match = ByName(reference, reference.Name, sensors);
      if (match != null)
        return match;
      foreach (string alternative in reference.Alternatives) {
        match = ByName(reference, alternative, sensors);
        if (match != null)
          return match;
      }
      return null;
    }

    private static ISensor? ByName(PanelSensorRef reference, string? name, IReadOnlyList<ISensor> sensors) {
      if (string.IsNullOrEmpty(name))
        return null;
      ISensor? sameFamily = null;
      foreach (ISensor s in sensors) {
        if (reference.Type.HasValue && s.SensorType != reference.Type.Value)
          continue;
        if (!string.Equals(s.DefaultName, name, StringComparison.OrdinalIgnoreCase))
          continue;
        HardwareType? type = s.Hardware?.HardwareType;
        if (!reference.Hardware.HasValue || type == reference.Hardware.Value)
          return s;
        if (sameFamily == null && type.HasValue && Family(type.Value) == Family(reference.Hardware.Value))
          sameFamily = s;
      }
      return sameFamily;
    }

    /// <summary>Graphics cards of any maker count as one kind, and so do board and Super I/O.</summary>
    public static int Family(HardwareType type) {
      switch (type) {
        case HardwareType.GpuNvidia:
        case HardwareType.GpuAti:
        case HardwareType.GpuIntel:
          return 1;
        case HardwareType.Mainboard:
        case HardwareType.SuperIO:
        case HardwareType.EmbeddedController:
          return 2;
        default:
          return 100 + (int)type;
      }
    }
  }
}
