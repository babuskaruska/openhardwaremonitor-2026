/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.GameLab {

  /// <summary>
  /// The sensors a game session reads once a second: the processor's
  /// temperature, power, total and per-core load; the graphics card's
  /// temperature, power, load and dedicated memory; and the limit flags of
  /// both. Bound by name from what the hardware offers; a missing sensor
  /// reads NaN. Reading allocates nothing.
  /// </summary>
  internal sealed class GameSensors {

    private ISensor? cpuTemperature, cpuPower, cpuLoad, gpuTemperature, gpuPower, gpuLoad, vramUsed, vramTotal;
    private readonly List<ISensor> cores = new List<ISensor>();
    private readonly List<(ISensor Sensor, ThrottleFlags Flag)> limits = new List<(ISensor, ThrottleFlags)>();

    public void Bind(IComputer computer) {
      cpuTemperature = cpuPower = cpuLoad = gpuTemperature = gpuPower = gpuLoad = vramUsed = vramTotal = null;
      cores.Clear();
      limits.Clear();
      IHardware? cpu = null, gpu = null;
      foreach (IHardware h in computer.Hardware) {
        if (h.HardwareType == HardwareType.CPU && cpu == null)
          cpu = h;
        // A dedicated card before integrated graphics.
        if ((h.HardwareType == HardwareType.GpuNvidia || h.HardwareType == HardwareType.GpuAti) &&
          (gpu == null || gpu.HardwareType == HardwareType.GpuIntel))
          gpu = h;
        if (h.HardwareType == HardwareType.GpuIntel && gpu == null)
          gpu = h;
      }
      // By the names the hardware gives (DefaultName): a sensor the user
      // renamed must still be found.
      if (cpu != null)
        foreach (ISensor s in All(cpu)) {
          switch (s.SensorType) {
            case SensorType.Temperature:
              if (CpuTemperatureRank(s.DefaultName) > CpuTemperatureRank(cpuTemperature?.DefaultName))
                cpuTemperature = s;
              break;
            case SensorType.Power:
              if (s.DefaultName == "CPU Package" || s.DefaultName == "Package" || (cpuPower == null && s.DefaultName.StartsWith("CPU", StringComparison.Ordinal) &&
                s.DefaultName.IndexOf("Limit", StringComparison.OrdinalIgnoreCase) < 0))
                cpuPower = s;
              break;
            case SensorType.Load:
              if (s.DefaultName == "CPU Total")
                cpuLoad = s;
              else if (s.DefaultName.IndexOf("Total", StringComparison.OrdinalIgnoreCase) < 0)
                // Every core: "CPU Core #1", and "P-Core #1" or "E-Core #1" on
                // a hybrid processor. Asking for "CPU Core" alone found none
                // there, so a game held back by the processor was never
                // recognised on those.
                cores.Add(s);
              break;
            case SensorType.Limit:
              limits.Add((s, Flag(ThrottleDevice.Cpu, s.DefaultName)));
              break;
          }
        }
      if (gpu != null)
        foreach (ISensor s in All(gpu)) {
          switch (s.SensorType) {
            case SensorType.Temperature:
              if (s.DefaultName == "GPU Core" || gpuTemperature == null)
                gpuTemperature = s;
              break;
            case SensorType.Power:
              if (s.DefaultName.IndexOf("Limit", StringComparison.OrdinalIgnoreCase) >= 0)
                break;
              if (s.DefaultName == "GPU Power" || s.DefaultName == "GPU Package" || gpuPower == null)
                gpuPower = s;
              break;
            case SensorType.Load:
              if (s.DefaultName == "GPU Core" || (gpuLoad == null && s.DefaultName == "D3D 3D"))
                gpuLoad = s;
              break;
            case SensorType.SmallData:
              if (s.DefaultName == "GPU Memory Used" || (vramUsed == null && s.DefaultName == "D3D Dedicated Memory Used"))
                vramUsed = s;
              if (s.DefaultName == "GPU Memory Total" || (vramTotal == null && s.DefaultName == "D3D Dedicated Memory Total"))
                vramTotal = s;
              break;
            case SensorType.Limit:
              limits.Add((s, Flag(ThrottleDevice.Gpu, s.DefaultName)));
              break;
          }
        }
    }

    private static IEnumerable<ISensor> All(IHardware hardware) {
      foreach (ISensor s in hardware.Sensors)
        yield return s;
      foreach (IHardware sub in hardware.SubHardware)
        foreach (ISensor s in All(sub))
          yield return s;
    }

    private static int CpuTemperatureRank(string? name) {
      switch (name) {
        case null: return -1;
        case "CPU Package": return 5;
        case "Core (Tctl/Tdie)": return 4;
        case "CPU Core Max": return 3;
        default: return 0;
      }
    }

    internal static ThrottleFlags Flag(ThrottleDevice device, string name) {
      (ThrottleReason reason, string? _) = ThrottleLogService.Classify(name);
      switch (reason) {
        case ThrottleReason.Thermal: return device == ThrottleDevice.Cpu ? ThrottleFlags.CpuThermal : ThrottleFlags.GpuThermal;
        case ThrottleReason.Power: return device == ThrottleDevice.Cpu ? ThrottleFlags.CpuPower : ThrottleFlags.GpuPower;
        case ThrottleReason.Current: return device == ThrottleDevice.Cpu ? ThrottleFlags.CpuCurrent : ThrottleFlags.GpuPower;
        case ThrottleReason.Prochot: return ThrottleFlags.Prochot;
        case ThrottleReason.Hardware: return ThrottleFlags.GpuHardware;
        default: return ThrottleFlags.Other;
      }
    }

    private static double Read(ISensor? sensor, double min, double max) {
      float? v = sensor?.Value;
      if (!v.HasValue || float.IsNaN(v.Value) || v.Value < min || v.Value > max)
        return double.NaN;
      return v.Value;
    }

    /// <summary>Fills the sensor part of a sample.</summary>
    public void Read(ref GameSecond s) {
      s.CpuTemperature = Read(cpuTemperature, -40, 150);
      s.GpuTemperature = Read(gpuTemperature, -40, 150);
      s.CpuPower = Read(cpuPower, 0, 2000);
      s.GpuPower = Read(gpuPower, 0, 2000);
      s.CpuLoad = Read(cpuLoad, 0, 100);
      s.GpuLoad = Read(gpuLoad, 0, 100);
      double max = double.NaN;
      for (int i = 0; i < cores.Count; i++) {
        double v = Read(cores[i], 0, 100);
        if (!double.IsNaN(v) && (double.IsNaN(max) || v > max))
          max = v;
      }
      s.MaxCoreLoad = max;
      double used = Read(vramUsed, 0, 1e7), total = Read(vramTotal, 1, 1e7);
      s.VramPercent = double.IsNaN(used) || double.IsNaN(total) ? double.NaN : Math.Min(100, 100 * used / total);
      ThrottleFlags flags = ThrottleFlags.None;
      for (int i = 0; i < limits.Count; i++) {
        float? v = limits[i].Sensor.Value;
        if (v.HasValue && v.Value >= 0.5f)
          flags |= limits[i].Flag;
      }
      s.Throttle = flags;
    }
  }
}
