/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using OpenHardwareMonitor.Hardware.CPU;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>One second of readings during a run (NaN where unknown).</summary>
  internal sealed class StressReading {
    public float CpuTemperature = float.NaN, CpuPower = float.NaN, CpuClock = float.NaN;
    public float GpuTemperature = float.NaN, GpuHotSpot = float.NaN, GpuPower = float.NaN, GpuClock = float.NaN;
    public float FanMax = float.NaN, WallPower = float.NaN, MemoryUsed = float.NaN;
    public List<FanReading> SafetyFans = new List<FanReading>();
    /// <summary>Limit flags that are on now: (device, sensor name).</summary>
    public List<(ThrottleDevice Device, string Name)> Limits = new List<(ThrottleDevice, string)>();
  }

  /// <summary>
  /// Finds the sensors a run watches (processor package temperature, power
  /// and clock, the graphics card's temperatures, power and clock, fans,
  /// whole-PC power, memory in use, limit flags) and reads them. It only
  /// reads values the application's sensor thread already updates; it never
  /// updates or writes hardware.
  /// </summary>
  internal sealed class StressSensors {

    private readonly IComputer computer;
    private readonly string? gpuName;

    private ISensor? cpuTemperature, cpuPower, cpuAverageClock, gpuTemperature, gpuHotSpot, gpuPower, gpuClock, wall, memoryUsed;
    private readonly List<ISensor> cpuClocks = new List<ISensor>();
    private readonly List<ISensor> fans = new List<ISensor>();
    private readonly List<(ISensor Sensor, bool IsGpu)> safetyFans = new List<(ISensor, bool)>();
    private readonly List<(ISensor Sensor, ThrottleDevice Device)> limits = new List<(ISensor, ThrottleDevice)>();

    public StressSensors(IComputer computer, string? gpuName) {
      this.computer = computer;
      this.gpuName = gpuName;
      Resolve();
    }

    /// <summary>The processor's temperature limit (TjMax minus the TCC offset), when known.</summary>
    public double? CpuTjMax { get; private set; }
    /// <summary>The processor's configured power and current limits, when it reports them.</summary>
    public CpuPowerLimits? CpuLimits { get; private set; }
    public string CpuName { get; private set; } = "";
    public string GpuName { get; private set; } = "";
    public bool HasCpuTemperature => cpuTemperature != null;
    public bool HasGpuTemperature => gpuTemperature != null;

    /// <summary>Finds the sensors again (hardware can appear after the start).</summary>
    public void Resolve() {
      cpuTemperature = cpuPower = cpuAverageClock = gpuTemperature = gpuHotSpot = gpuPower = gpuClock = wall = memoryUsed = null;
      cpuClocks.Clear();
      fans.Clear();
      safetyFans.Clear();
      limits.Clear();
      IHardware? cpu = null, gpu = null;
      IHardware[] all;
      try {
        all = computer.Hardware;
      } catch (Exception) {
        return;
      }
      foreach (IHardware h in all) {
        switch (h.HardwareType) {
          case HardwareType.CPU:
            cpu ??= h;
            break;
          case HardwareType.GpuNvidia:
          case HardwareType.GpuAti:
          case HardwareType.GpuIntel:
            if (gpu == null || Matches(h.Name, gpuName) && !Matches(gpu.Name, gpuName))
              gpu = h;
            break;
        }
      }
      if (cpu != null) {
        CpuName = cpu.Name;
        ResolveCpu(cpu);
      }
      if (gpu != null) {
        GpuName = gpu.Name;
        ResolveGpu(gpu);
      }
      foreach (IHardware h in all)
        Walk(h, h, gpu);
    }

    private static bool Matches(string name, string? wanted) {
      if (string.IsNullOrEmpty(wanted))
        return false;
      return name.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0 ||
        wanted.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static IEnumerable<ISensor> SensorsOf(IHardware h) {
      foreach (ISensor s in h.Sensors)
        yield return s;
      foreach (IHardware sub in h.SubHardware)
        foreach (ISensor s in SensorsOf(sub))
          yield return s;
    }

    private static int CpuTemperatureRank(string name) {
      switch (name) {
        case "CPU Package": return 5;
        case "Core (Tctl/Tdie)": return 4;
        case "CPU Tctl": return 4;
        case "CPU Core Max": return 3;
        case "CPU CCD Max": return 3;
        default: return 1;
      }
    }

    private static bool IsLimitLike(string name) {
      return name.IndexOf("Limit", StringComparison.OrdinalIgnoreCase) >= 0 ||
        name.IndexOf("TDP", StringComparison.Ordinal) >= 0;
    }

    private void ResolveCpu(IHardware cpu) {
      CpuPowerLimits? powerLimits = (cpu as GenericCPU)?.PowerLimits;
      CpuLimits = powerLimits?.Clone();
      if (powerLimits?.TjMax != null)
        CpuTjMax = powerLimits.TjMax.Value - (powerLimits.TccOffset ?? 0);
      foreach (ISensor s in SensorsOf(cpu)) {
        switch (s.SensorType) {
          case SensorType.Temperature:
            if (cpuTemperature == null || CpuTemperatureRank(s.DefaultName) > CpuTemperatureRank(cpuTemperature.DefaultName))
              cpuTemperature = s;
            break;
          case SensorType.Power:
            if (IsLimitLike(s.DefaultName))
              break;
            if (cpuPower == null || s.DefaultName == "CPU Package")
              cpuPower = s;
            break;
          case SensorType.Clock:
            if (s.DefaultName == "Bus Speed")
              break;
            if (s.DefaultName.IndexOf("Average Effective", StringComparison.OrdinalIgnoreCase) >= 0)
              cpuAverageClock = s;
            else if (s.DefaultName.IndexOf("Effective", StringComparison.OrdinalIgnoreCase) < 0 &&
              s.DefaultName.IndexOf("Average", StringComparison.OrdinalIgnoreCase) < 0)
              cpuClocks.Add(s);
            break;
          case SensorType.Limit:
            limits.Add((s, ThrottleDevice.Cpu));
            break;
        }
      }
    }

    private void ResolveGpu(IHardware gpu) {
      foreach (ISensor s in SensorsOf(gpu)) {
        switch (s.SensorType) {
          case SensorType.Temperature:
            if (s.DefaultName == "GPU Hot Spot" || s.DefaultName.IndexOf("Hot Spot", StringComparison.OrdinalIgnoreCase) >= 0)
              gpuHotSpot = s;
            else if (s.DefaultName == "GPU Core" || gpuTemperature == null && s.DefaultName.IndexOf("Memory", StringComparison.OrdinalIgnoreCase) < 0)
              gpuTemperature = s;
            break;
          case SensorType.Power:
            if (IsLimitLike(s.DefaultName))
              break;
            if (gpuPower == null || s.DefaultName == "GPU Power" || s.DefaultName == "GPU Package")
              gpuPower = s;
            break;
          case SensorType.Clock:
            if (s.DefaultName == "GPU Core")
              gpuClock = s;
            break;
          case SensorType.Limit:
            limits.Add((s, ThrottleDevice.Gpu));
            break;
        }
      }
    }

    private void Walk(IHardware root, IHardware h, IHardware? gpu) {
      foreach (ISensor s in h.Sensors) {
        if (s.SensorType == SensorType.Fan) {
          fans.Add(s);
          bool isGpu = root.HardwareType == HardwareType.GpuNvidia || root.HardwareType == HardwareType.GpuAti ||
            root.HardwareType == HardwareType.GpuIntel;
          if (isGpu) {
            if (ReferenceEquals(root, gpu))
              safetyFans.Add((s, true));
          } else if (root.HardwareType == HardwareType.Cooler || IsCpuCoolingFan(s.DefaultName)) {
            safetyFans.Add((s, false));
          }
        } else if (s.SensorType == SensorType.Power && root.HardwareType == HardwareType.PowerMonitor &&
          s.DefaultName.IndexOf("wall", StringComparison.OrdinalIgnoreCase) >= 0) {
          wall = s;
        } else if (s.SensorType == SensorType.Data && root.HardwareType == HardwareType.RAM && s.DefaultName == "Used Memory") {
          memoryUsed = s;
        }
      }
      foreach (IHardware sub in h.SubHardware)
        Walk(root, sub, gpu);
    }

    /// <summary>A board fan header that cools the processor: "CPU Fan", "CPU OPT", "Pump", "AIO Pump".</summary>
    internal static bool IsCpuCoolingFan(string name) {
      return name.IndexOf("CPU", StringComparison.OrdinalIgnoreCase) >= 0 ||
        name.IndexOf("Pump", StringComparison.OrdinalIgnoreCase) >= 0 ||
        name.IndexOf("AIO", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static float Read(ISensor? s) {
      if (s == null)
        return float.NaN;
      float? v = s.Value;
      return v.HasValue ? v.Value : float.NaN;
    }

    public StressReading Read() {
      var r = new StressReading {
        CpuTemperature = Read(cpuTemperature),
        CpuPower = Read(cpuPower),
        GpuTemperature = Read(gpuTemperature),
        GpuHotSpot = Read(gpuHotSpot),
        GpuPower = Read(gpuPower),
        GpuClock = Read(gpuClock),
        WallPower = Read(wall),
        MemoryUsed = Read(memoryUsed)
      };
      if (cpuAverageClock != null) {
        r.CpuClock = Read(cpuAverageClock);
      } else if (cpuClocks.Count > 0) {
        double sum = 0;
        int n = 0;
        foreach (ISensor s in cpuClocks) {
          float v = Read(s);
          if (!float.IsNaN(v) && v > 0) {
            sum += v;
            n++;
          }
        }
        r.CpuClock = n > 0 ? (float)(sum / n) : float.NaN;
      }
      float max = float.NaN;
      foreach (ISensor s in fans) {
        float v = Read(s);
        if (!float.IsNaN(v) && (float.IsNaN(max) || v > max))
          max = v;
      }
      r.FanMax = max;
      foreach ((ISensor s, bool isGpu) in safetyFans) {
        float? v = s.Value;
        r.SafetyFans.Add(new FanReading(s.Identifier.ToString(), s.Name, v, isGpu));
      }
      foreach ((ISensor s, ThrottleDevice device) in limits) {
        float? v = s.Value;
        if (v.HasValue && !float.IsNaN(v.Value) && v.Value >= 0.5f)
          r.Limits.Add((device, s.Name));
      }
      return r;
    }
  }

  /// <summary>
  /// Counts how long each limit held the processor or graphics card back
  /// during a run, for the events and the certificate's notes. Where the
  /// processor has no thermal flag, running at its temperature limit counts
  /// as thermal throttling (the throttling log's rule).
  /// </summary>
  internal sealed class ThrottleTracker {

    private readonly Dictionary<(ThrottleDevice, string), double> seconds = new Dictionary<(ThrottleDevice, string), double>();
    private readonly HashSet<(ThrottleDevice, string)> active = new HashSet<(ThrottleDevice, string)>();
    private readonly double? cpuThermalLimit;

    /// <param name="cpuThermalLimit">TjMax − 1 when known: at or above it the processor is throttling for heat.</param>
    public ThrottleTracker(double? cpuThermalLimit) {
      this.cpuThermalLimit = cpuThermalLimit;
    }

    /// <summary>Adds one sample of <paramref name="dt"/> seconds; returns the limits that just came on.</summary>
    public List<(ThrottleDevice Device, string Name)> Add(StressReading r, double dt) {
      var now = new HashSet<(ThrottleDevice, string)>();
      foreach (var l in r.Limits)
        now.Add(l);
      bool cpuThermalFlag = false;
      foreach (var l in now)
        cpuThermalFlag |= l.Item1 == ThrottleDevice.Cpu && ThrottleLogService.Classify(l.Item2).Reason == ThrottleReason.Thermal;
      if (!cpuThermalFlag && cpuThermalLimit.HasValue && !float.IsNaN(r.CpuTemperature) && r.CpuTemperature >= cpuThermalLimit.Value)
        now.Add((ThrottleDevice.Cpu, "Thermal (temperature limit)"));
      foreach (var l in now) {
        if (l.Item1 == ThrottleDevice.Cpu && ThrottleLogService.Classify(l.Item2).Reason == ThrottleReason.Thermal) {
          CpuThermalSeconds += dt;
          break;
        }
      }
      var started = new List<(ThrottleDevice, string)>();
      foreach (var l in now) {
        seconds.TryGetValue(l, out double s);
        seconds[l] = s + dt;
        if (!active.Contains(l))
          started.Add(l);
      }
      active.Clear();
      foreach (var l in now)
        active.Add(l);
      return started;
    }

    /// <summary>
    /// Seconds the processor spent at its thermal limit: at or above
    /// TjMax − 1, or with its thermal throttling flag on (counted once
    /// however many flags were on).
    /// </summary>
    public double CpuThermalSeconds { get; private set; }

    /// <summary>
    /// The plain account of the time at the thermal limit, or null when the
    /// processor never reached it: "The processor ran at its thermal limit
    /// (100 °C) for 38 % of the test and slowed itself to stay there; the
    /// cooling is at its limit."
    /// </summary>
    public static string? ThermalSentence(double seconds, double runSeconds, double? tjMax) {
      if (seconds < 1 || runSeconds <= 0)
        return null;
      CultureInfo c = CultureInfo.InvariantCulture;
      double share = Math.Min(1, seconds / runSeconds);
      string? limit = tjMax.HasValue ? tjMax.Value.ToString("0", c) : null;
      if (share >= 0.1) {
        string percent = Math.Round(100 * share).ToString("0", c);
        return limit != null
          ? TrF("The processor ran at its thermal limit ({0} °C) for {1} % of the test and slowed itself to stay there; " +
            "the cooling is at its limit.", limit, percent)
          : TrF("The processor ran at its thermal limit for {0} % of the test and slowed itself to stay there; the " +
            "cooling is at its limit.", percent);
      }
      return limit != null
        ? TrF("The processor reached its thermal limit ({0} °C) for {1} and slowed itself briefly to stay there.", limit,
          StressText.Duration(seconds))
        : TrF("The processor reached its thermal limit for {0} and slowed itself briefly to stay there.",
          StressText.Duration(seconds));
    }

    /// <summary>"12 min 30 s (21 % of the test)", for the results.</summary>
    public static string ThermalShare(double seconds, double runSeconds) {
      if (runSeconds <= 0)
        return StressText.Duration(seconds);
      return TrF("{0} ({1} % of the test)", StressText.Duration(seconds),
        Math.Round(100 * Math.Min(1, seconds / runSeconds)).ToString("0", CultureInfo.InvariantCulture));
    }

    /// <summary>Seconds held back by each limit, longest first.</summary>
    public List<(ThrottleDevice Device, string Name, double Seconds)> Totals() {
      var list = new List<(ThrottleDevice, string, double)>();
      foreach (var kv in seconds)
        list.Add((kv.Key.Item1, kv.Key.Item2, kv.Value));
      list.Sort((a, b) => b.Item3.CompareTo(a.Item3));
      return list;
    }

    /// <summary>"The processor was held back by its power limit (Power Limit PL1) for 12 min 30 s (21 % of the run)."</summary>
    public static string Describe(ThrottleDevice device, string name, double seconds, double runSeconds) {
      CultureInfo c = CultureInfo.InvariantCulture;
      string reason;
      switch (ThrottleLogService.Classify(name).Reason) {
        case ThrottleReason.Thermal: reason = Tr("heat"); break;
        case ThrottleReason.Power: reason = Tr("its power limit"); break;
        case ThrottleReason.Current: reason = Tr("its current limit"); break;
        case ThrottleReason.Prochot: reason = Tr("a PROCHOT signal from the board"); break;
        case ThrottleReason.Hardware: reason = Tr("a hardware slowdown"); break;
        default: reason = Tr("a limit"); break;
      }
      string time = runSeconds > 0
        ? TrF("{0} ({1} % of the run)", StressText.Duration(seconds), Math.Round(100 * seconds / runSeconds).ToString("0", c))
        : StressText.Duration(seconds);
      return device == ThrottleDevice.Cpu
        ? TrF("The processor was held back by {0} ({1}) for {2}.", reason, name, time)
        : TrF("The graphics card was held back by {0} ({1}) for {2}.", reason, name, time);
    }
  }

  /// <summary>Plain-words formatting shared by the engine's messages and the certificate.</summary>
  internal static class StressText {
    public static string Duration(double seconds) {
      CultureInfo c = CultureInfo.InvariantCulture;
      if (seconds < 60)
        return Math.Round(seconds).ToString("0", c) + " s";
      long total = (long)Math.Round(seconds);
      long h = total / 3600, m = total % 3600 / 60, s = total % 60;
      if (h > 0)
        return h.ToString(c) + " h " + m.ToString(c) + " min";
      return s == 0 ? m.ToString(c) + " min" : m.ToString(c) + " min " + s.ToString(c) + " s";
    }

    public static string KindName(StressKind kind) {
      switch (kind) {
        case StressKind.Cpu: return Tr("Processor");
        case StressKind.CpuCoreCycle: return Tr("Processor, core by core");
        case StressKind.Memory: return Tr("Memory");
        case StressKind.Gpu: return Tr("Graphics card");
        default: return Tr("Power (processor and graphics card)");
      }
    }

    public static string IntensityName(StressIntensity intensity) {
      switch (intensity) {
        case StressIntensity.Small: return Tr("Small");
        case StressIntensity.Medium: return Tr("Medium");
        default: return Tr("Extreme");
      }
    }
  }
}
