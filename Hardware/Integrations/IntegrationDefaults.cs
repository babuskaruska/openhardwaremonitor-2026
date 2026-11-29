/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Integrations {

  /// <summary>
  /// Which sensors MQTT and the in-game overlay use when the user has not
  /// chosen any: the readings people put on a dashboard, not every core.
  /// </summary>
  public static class IntegrationDefaults {

    public static bool IsGpu(HardwareType type) {
      return type == HardwareType.GpuNvidia || type == HardwareType.GpuAti ||
        type == HardwareType.GpuIntel;
    }

    /// <summary>
    /// The default MQTT set: processor and graphics temperatures, total
    /// load and power; every fan; memory load and use; drive temperatures and
    /// used space. Per-core and per-CCD readings (names with "#") and
    /// sensors hidden by default are left out.
    /// </summary>
    public static bool IsMqttDefault(HardwareType hardware, SensorType type, string name,
      bool defaultHidden) {
      if (defaultHidden)
        return false;
      if (type == SensorType.Fan)
        return true;
      bool perUnit = name.IndexOf('#') >= 0;
      switch (hardware) {
        case HardwareType.CPU:
          if (perUnit)
            return false;
          switch (type) {
            case SensorType.Temperature:
              return name.IndexOf("Distance", StringComparison.OrdinalIgnoreCase) < 0;
            case SensorType.Load:
              return Is(name, "CPU Total");
            case SensorType.Power:
              return name.IndexOf("Package", StringComparison.OrdinalIgnoreCase) >= 0;
          }
          return false;
        case HardwareType.GpuNvidia:
        case HardwareType.GpuAti:
        case HardwareType.GpuIntel:
          if (perUnit)
            return false;
          switch (type) {
            case SensorType.Temperature:
              return true;
            case SensorType.Load:
              return Is(name, "GPU Core") || Is(name, "D3D 3D");
            case SensorType.Power:
              return name.IndexOf("Limit", StringComparison.OrdinalIgnoreCase) < 0;
            case SensorType.SmallData:
              return Is(name, "GPU Memory Used");
          }
          return false;
        case HardwareType.RAM:
          return (type == SensorType.Load && Is(name, "Memory")) ||
            (type == SensorType.Data && (Is(name, "Used Memory") || Is(name, "Available Memory")));
        case HardwareType.HDD:
          return (type == SensorType.Temperature && !perUnit) ||
            (type == SensorType.Load && Is(name, "Used Space"));
      }
      return false;
    }

    public static bool IsMqttDefault(ISensor sensor) {
      return IsMqttDefault(sensor.Hardware.HardwareType, sensor.SensorType, sensor.DefaultName,
        sensor.IsDefaultHidden);
    }

    /// <summary>
    /// The default overlay: temperature, load and power of the processor and
    /// of the first graphics card (a discrete one before integrated
    /// graphics). Returns the chosen sensors in display order.
    /// </summary>
    public static List<ISensor> OverlayDefaults(IEnumerable<IHardware> hardware) {
      List<IHardware> all = new List<IHardware>();
      foreach (IHardware item in hardware)
        Flatten(item, all);

      List<ISensor> chosen = new List<ISensor>();
      IHardware? cpu = all.Find(h => h.HardwareType == HardwareType.CPU);
      if (cpu != null) {
        Add(chosen, Pick(cpu, SensorType.Temperature,
          "CPU Package", "CPU Tctl", "Core (Tctl/Tdie)", "CPU Core Max", "CPU Cores"));
        Add(chosen, Pick(cpu, SensorType.Load, "CPU Total"));
        Add(chosen, Pick(cpu, SensorType.Power, "CPU Package", "Package"));
      }
      IHardware? gpu = all.Find(h => h.HardwareType == HardwareType.GpuNvidia ||
        h.HardwareType == HardwareType.GpuAti) ?? all.Find(h => h.HardwareType == HardwareType.GpuIntel);
      if (gpu != null) {
        Add(chosen, Pick(gpu, SensorType.Temperature, "GPU Core", "GPU Hot Spot"));
        Add(chosen, Pick(gpu, SensorType.Load, "GPU Core", "D3D 3D"));
        Add(chosen, Pick(gpu, SensorType.Power, "GPU Power", "GPU Package", "GPU PPT", "GPU Total"));
      }
      return chosen;
    }

    private static void Flatten(IHardware hardware, List<IHardware> all) {
      all.Add(hardware);
      foreach (IHardware sub in hardware.SubHardware)
        Flatten(sub, all);
    }

    private static void Add(List<ISensor> list, ISensor? sensor) {
      if (sensor != null)
        list.Add(sensor);
    }

    /// <summary>The first sensor of the type matching a name in order of preference.</summary>
    private static ISensor? Pick(IHardware hardware, SensorType type, params string[] names) {
      foreach (string name in names) {
        foreach (ISensor sensor in hardware.Sensors) {
          if (sensor.SensorType == type && Is(sensor.DefaultName, name))
            return sensor;
        }
      }
      return null;
    }

    private static bool Is(string name, string expected) {
      return string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Parses a stored list of sensor identifiers (one per line or separated
    /// by commas or semicolons). Duplicates and blanks are dropped; order is kept.
    /// </summary>
    public static List<string> ParseIdentifiers(string? stored) {
      List<string> ids = new List<string>();
      if (string.IsNullOrWhiteSpace(stored))
        return ids;
      HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
      foreach (string part in stored.Split(new[] { ',', ';', '\n', '\r' },
        StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
        if (part.StartsWith("/", StringComparison.Ordinal) && seen.Add(part))
          ids.Add(part);
      }
      return ids;
    }

    public static string FormatIdentifiers(IEnumerable<string> ids) {
      return string.Join(",", ids);
    }
  }
}
