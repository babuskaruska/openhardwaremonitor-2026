/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware.Integrations;

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>The live sensors of one component, found by <see cref="CoolingDetector"/>.</summary>
  internal sealed class ComponentBinding {

    public ComponentBinding(string id, CoolingComponentKind kind, ISensor temperature) {
      Id = id;
      Kind = kind;
      Temperature = temperature;
    }

    public readonly string Id;
    public readonly CoolingComponentKind Kind;
    public readonly ISensor Temperature;
    public string Name = "";
    public string HardwareName = "";
    public ISensor? Secondary;

    /// <summary>The load signal; with <see cref="ExtraLoad"/>, the higher of the two counts.</summary>
    public ISensor? Load;
    public ISensor? ExtraLoad;
    public ISensor? Power;
    public ISensor? Fan;
    public ISensor? Duty;
  }

  /// <summary>A motherboard temperature that may stand in for the room.</summary>
  internal sealed class AmbientCandidate {

    public AmbientCandidate(ISensor sensor, int priority) {
      Sensor = sensor;
      Priority = priority;
    }

    public readonly ISensor Sensor;

    /// <summary>Higher is a better name: 4 ambient or room, 3 system or case, 2 board, 1 other.</summary>
    public readonly int Priority;
  }

  /// <summary>
  /// Finds the components worth learning, and the room temperature
  /// candidates, from the live sensor tree. Sensor names follow what the
  /// hardware code creates (Intel "CPU Package", AMD "CPU Package" or
  /// "Core (Tctl/Tdie)", NVIDIA "GPU Core", NVMe "Temperature", ITE boards
  /// "System 1", "PCH", "VRM MOS"), with fallbacks for other vendors.
  /// </summary>
  internal static class CoolingDetector {

    private static readonly string[] CpuTemperatures = {
      "CPU Package", "Core (Tctl/Tdie)", "CPU Tctl", "Core (Tctl)", "Tctl", "CPU Core Max",
      "Core Max", "CPU Cores", "CPU CCD Max" };
    private static readonly string[] GpuTemperatures = {
      "GPU Core", "GPU", "GPU Package", "GPU Temperature", "GPU Edge" };
    private static readonly string[] GpuHotSpots = {
      "GPU Hot Spot", "GPU Hotspot", "GPU Junction", "Hot Spot" };
    private static readonly string[] GpuLoads = { "GPU Core", "D3D 3D", "GPU" };
    private static readonly string[] GpuPowers = {
      "GPU Power", "GPU Package", "GPU PPT", "GPU Total", "GPU Core" };
    private static readonly string[] DriveTemperatures = {
      "Temperature", "Drive Temperature", "Composite Temperature", "Airflow Temperature" };

    private static readonly string[] AmbientExcluded = {
      "cpu", "core", "package", "vrm", "mos", "vcore", "soc", "pch", "chipset", "pci", "gpu",
      "vga", "m.2", "m2", "nvme", "ssd", "hdd", "dimm", "memory", "ram", "tctl", "tdie", "ccd",
      "pump", "water", "coolant", "liquid", "psu", "vr ", "cpu_", "peci", "agpu", "tsi" };

    public static bool IsGpu(HardwareType type) {
      return IntegrationDefaults.IsGpu(type);
    }

    private static bool IsBoard(HardwareType type) {
      return type == HardwareType.SuperIO || type == HardwareType.Mainboard ||
        type == HardwareType.EmbeddedController;
    }

    public static void Detect(IComputer computer, List<ComponentBinding> components,
      List<AmbientCandidate> ambient) {
      components.Clear();
      ambient.Clear();

      List<IHardware> all = new List<IHardware>();
      foreach (IHardware hardware in computer.Hardware)
        Flatten(hardware, all);

      ISensor? cpuLoad = null;
      ISensor? cpuPower = null;
      ISensor? gpuLoad = null;
      ISensor? cpuFan = FindCpuFan(all, out ISensor? cpuDuty);

      int gpuCount = 0;
      foreach (IHardware hardware in all)
        if (IsGpu(hardware.HardwareType) && Pick(hardware, SensorType.Temperature, GpuTemperatures) != null)
          gpuCount++;

      bool firstCpu = true;
      foreach (IHardware hardware in all) {
        if (hardware.HardwareType != HardwareType.CPU)
          continue;
        ISensor? load = Pick(hardware, SensorType.Load, "CPU Total");
        ISensor? power = PickPower(hardware, "CPU Package", "Package", "CPU PPT");
        if (cpuLoad == null) {
          cpuLoad = load;
          cpuPower = power;
        }
        ISensor? temperature = Pick(hardware, SensorType.Temperature, CpuTemperatures);
        if (temperature == null)
          continue;
        ComponentBinding cpu = new ComponentBinding("cpu:" + temperature.Identifier, CoolingComponentKind.Cpu,
          temperature) {
          Name = Tr("Processor"),
          HardwareName = hardware.Name,
          Load = load,
          Power = power
        };
        if (firstCpu) {
          cpu.Fan = cpuFan;
          cpu.Duty = cpuDuty;
          firstCpu = false;
        }
        components.Add(cpu);
      }

      foreach (IHardware hardware in all) {
        if (!IsGpu(hardware.HardwareType))
          continue;
        ISensor? load = Pick(hardware, SensorType.Load, GpuLoads);
        // A discrete card's load counts for the system before integrated graphics.
        if (load != null && (gpuLoad == null || (gpuLoad.Hardware?.HardwareType == HardwareType.GpuIntel &&
          hardware.HardwareType != HardwareType.GpuIntel)))
          gpuLoad = load;
        ISensor? temperature = Pick(hardware, SensorType.Temperature, GpuTemperatures);
        if (temperature == null)
          continue;
        ISensor? fan = First(hardware, SensorType.Fan);
        ComponentBinding gpu = new ComponentBinding("gpu:" + temperature.Identifier, CoolingComponentKind.Gpu,
          temperature) {
          Name = gpuCount > 1 ? hardware.Name : Tr("Graphics card"),
          HardwareName = hardware.Name,
          Secondary = Pick(hardware, SensorType.Temperature, GpuHotSpots),
          Load = load,
          Power = PickPower(hardware, GpuPowers),
          Fan = fan,
          Duty = First(hardware, SensorType.Control)
        };
        components.Add(gpu);
      }

      foreach (IHardware hardware in all) {
        if (!IsBoard(hardware.HardwareType))
          continue;
        foreach (ISensor sensor in hardware.Sensors) {
          if (sensor.SensorType != SensorType.Temperature)
            continue;
          string n = sensor.Name.ToLowerInvariant();
          if (n.Contains("vrm") || (n.Contains("mos") && !n.Contains("soc"))) {
            if (!Contains(components, CoolingComponentKind.Vrm))
              components.Add(new ComponentBinding("vrm:" + sensor.Identifier, CoolingComponentKind.Vrm, sensor) {
                Name = Tr("Power stage (VRM)"),
                HardwareName = hardware.Name,
                Load = cpuLoad,
                Power = cpuPower
              });
            continue;
          }
          if (n.Contains("pch") || n.Contains("chipset")) {
            if (!Contains(components, CoolingComponentKind.Chipset))
              components.Add(new ComponentBinding("chipset:" + sensor.Identifier, CoolingComponentKind.Chipset,
                sensor) {
                Name = Tr("Chipset"),
                HardwareName = hardware.Name,
                Load = cpuLoad,
                ExtraLoad = gpuLoad
              });
            continue;
          }
          int priority = AmbientPriority(sensor.Name);
          if (priority > 0)
            ambient.Add(new AmbientCandidate(sensor, priority));
        }
      }

      foreach (IHardware hardware in all) {
        if (hardware.HardwareType != HardwareType.HDD)
          continue;
        ISensor? temperature = Pick(hardware, SensorType.Temperature, DriveTemperatures) ??
          First(hardware, SensorType.Temperature);
        if (temperature == null)
          continue;
        components.Add(new ComponentBinding("drive:" + temperature.Identifier, CoolingComponentKind.Drive,
          temperature) {
          Name = hardware.Name,
          HardwareName = hardware.Name,
          Load = cpuLoad,
          ExtraLoad = gpuLoad
        });
      }

      foreach (IHardware hardware in all) {
        if (hardware.HardwareType != HardwareType.RAM)
          continue;
        foreach (ISensor sensor in hardware.Sensors) {
          if (sensor.SensorType != SensorType.Temperature)
            continue;
          components.Add(new ComponentBinding("memory:" + sensor.Identifier, CoolingComponentKind.Memory,
            sensor) {
            Name = TrF("Memory {0}", sensor.Name),
            HardwareName = hardware.Name,
            Load = cpuLoad,
            ExtraLoad = gpuLoad
          });
        }
      }

      // The chipset sits under the graphics card and follows its heat as
      // much as the processor's; drives and memory follow both.
      foreach (ComponentBinding component in components) {
        if (component.Kind == CoolingComponentKind.Chipset || component.Kind == CoolingComponentKind.Drive ||
          component.Kind == CoolingComponentKind.Memory) {
          component.Load = cpuLoad ?? gpuLoad;
          component.ExtraLoad = cpuLoad != null ? gpuLoad : null;
        }
      }
    }

    /// <summary>
    /// The name-based part of the ambient choice: 0 for sensors that follow
    /// a heat source (processor, power stage, chipset, slots, drives).
    /// </summary>
    internal static int AmbientPriority(string name) {
      string n = name.ToLowerInvariant();
      foreach (string excluded in AmbientExcluded)
        if (n.Contains(excluded))
          return 0;
      if (n.Contains("ambient") || n.Contains("room") || n.Contains("intake"))
        return 4;
      if (n.Contains("system") || n.StartsWith("sys", StringComparison.Ordinal) || n.Contains("case") ||
        n.Contains("chassis"))
        return 3;
      if (n.Contains("motherboard") || n.Contains("mainboard") || n.Contains("board") || n == "mb" ||
        n.StartsWith("mb ", StringComparison.Ordinal))
        return 2;
      return 1;
    }

    private static bool Contains(List<ComponentBinding> components, CoolingComponentKind kind) {
      foreach (ComponentBinding component in components)
        if (component.Kind == kind)
          return true;
      return false;
    }

    private static ISensor? FindCpuFan(List<IHardware> all, out ISensor? duty) {
      duty = null;
      ISensor? best = null;
      int bestScore = 0;
      IHardware? owner = null;
      foreach (IHardware hardware in all) {
        if (!IsBoard(hardware.HardwareType))
          continue;
        foreach (ISensor sensor in hardware.Sensors) {
          if (sensor.SensorType != SensorType.Fan)
            continue;
          string n = sensor.Name.ToLowerInvariant();
          int score = n == "cpu fan" ? 4 : n.Contains("cpu") && !n.Contains("opt") ? 3 :
            n.Contains("pump") || n.Contains("aio") ? 2 : 0;
          if (score > bestScore) {
            best = sensor;
            bestScore = score;
            owner = hardware;
          }
        }
      }
      if (best != null && owner != null)
        foreach (ISensor sensor in owner.Sensors)
          if (sensor.SensorType == SensorType.Control &&
            string.Equals(sensor.DefaultName, best.DefaultName, StringComparison.OrdinalIgnoreCase)) {
            duty = sensor;
            break;
          }
      return best;
    }

    private static void Flatten(IHardware hardware, List<IHardware> all) {
      all.Add(hardware);
      foreach (IHardware sub in hardware.SubHardware)
        Flatten(sub, all);
    }

    private static ISensor? Pick(IHardware hardware, SensorType type, params string[] names) {
      foreach (string name in names)
        foreach (ISensor sensor in hardware.Sensors)
          if (sensor.SensorType == type && string.Equals(sensor.DefaultName, name, StringComparison.OrdinalIgnoreCase))
            return sensor;
      return null;
    }

    private static ISensor? PickPower(IHardware hardware, params string[] names) {
      foreach (string name in names)
        foreach (ISensor sensor in hardware.Sensors)
          if (sensor.SensorType == SensorType.Power &&
            string.Equals(sensor.DefaultName, name, StringComparison.OrdinalIgnoreCase) &&
            sensor.DefaultName.IndexOf("Limit", StringComparison.OrdinalIgnoreCase) < 0)
            return sensor;
      return null;
    }

    private static ISensor? First(IHardware hardware, SensorType type) {
      foreach (ISensor sensor in hardware.Sensors)
        if (sensor.SensorType == type)
          return sensor;
      return null;
    }
  }
}
