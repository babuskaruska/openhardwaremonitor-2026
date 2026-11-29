/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Energy {

  /// <summary>A processor's sensors and fallback model.</summary>
  internal sealed class CpuBinding {
    public CpuBinding(IHardware hardware) { Hardware = hardware; }
    public readonly IHardware Hardware;
    public ISensor? Power;
    public ISensor? Load;
    public ISensor? Pl1;
    public double IdleWatts;
    public double FullWatts;
    public double LastPower = double.NaN;
    public DateTime LastPowerUtc;
  }

  /// <summary>A discrete graphics card's sensors and fallback model.</summary>
  internal sealed class GpuBinding {
    public GpuBinding(IHardware hardware, string id) { Hardware = hardware; Id = id; }
    public readonly IHardware Hardware;
    public readonly string Id;
    public ISensor? Power;
    public ISensor? ExtraPower;   // AMD: the larger of PPT and Total counts
    public ISensor? Load;
    public double IdleWatts;
    public double FullWatts;
    public double LastPower = double.NaN;
    public DateTime LastPowerUtc;
  }

  /// <summary>
  /// The estimator's result for one moment, reused between samples so that
  /// sampling allocates nothing. Every figure is in watts; the parts add up
  /// to <see cref="Wall"/>.
  /// </summary>
  internal sealed class PowerState {
    public bool Valid;
    public PowerSource Source;
    public double Wall;
    public double Cpu;
    public bool CpuEstimated;
    public double[] Gpu = Array.Empty<double>();
    public bool[] GpuEstimated = Array.Empty<bool>();
    public string[] GpuIds = Array.Empty<string>();
    public string[] GpuLabels = Array.Empty<string>();
    public double Board;
    public double Memory;
    public double Drives;
    public double Fans;
    /// <summary>The user's fixed figure for the rest, or battery charging.</summary>
    public double Other;
    public string OtherLabel = "Rest of the PC";
    public bool OtherEstimated = true;
    public double Loss;
    public double Monitor;
    /// <summary>Highest processor load and highest discrete card load, %, or NaN.</summary>
    public double CpuLoad;
    public double GpuLoad;
    /// <summary>The estimate without the calibration factor and without the monitor, W.</summary>
    public double Uncalibrated;

    public double GpuTotal {
      get {
        double sum = 0;
        for (int i = 0; i < Gpu.Length; i++)
          sum += Gpu[i];
        return sum;
      }
    }

    /// <summary>Board, memory, drives, fans and other.</summary>
    public double Rest {
      get { return Board + Memory + Drives + Fans + Other; }
    }

    public void CopyTo(PowerState target) {
      target.Valid = Valid;
      target.Source = Source;
      target.Wall = Wall;
      target.Cpu = Cpu;
      target.CpuEstimated = CpuEstimated;
      if (target.Gpu.Length != Gpu.Length) {
        target.Gpu = new double[Gpu.Length];
        target.GpuEstimated = new bool[Gpu.Length];
      }
      Array.Copy(Gpu, target.Gpu, Gpu.Length);
      Array.Copy(GpuEstimated, target.GpuEstimated, Gpu.Length);
      target.GpuIds = GpuIds;
      target.GpuLabels = GpuLabels;
      target.Board = Board;
      target.Memory = Memory;
      target.Drives = Drives;
      target.Fans = Fans;
      target.Other = Other;
      target.OtherLabel = OtherLabel;
      target.OtherEstimated = OtherEstimated;
      target.Loss = Loss;
      target.Monitor = Monitor;
      target.CpuLoad = CpuLoad;
      target.GpuLoad = GpuLoad;
      target.Uncalibrated = Uncalibrated;
    }

    /// <summary>Multiplies every part except the monitor.</summary>
    public void Scale(double factor) {
      Cpu *= factor;
      for (int i = 0; i < Gpu.Length; i++)
        Gpu[i] *= factor;
      Board *= factor;
      Memory *= factor;
      Drives *= factor;
      Fans *= factor;
      Other *= factor;
      Loss *= factor;
    }

    public double Sum() {
      return Cpu + GpuTotal + Rest + Loss + Monitor;
    }
  }

  /// <summary>
  /// Finds the power-relevant sensors in the live tree and turns them into
  /// the PC's wall power: processor package power (or an estimate from its
  /// load), each discrete graphics card's board power, rules of thumb for
  /// the motherboard, memory, drives and fans, power supply losses from a
  /// load-dependent efficiency curve, and the monitor. A power supply with
  /// telemetry replaces the estimate with its own input power.
  ///
  /// Not thread-safe; the service calls it under its lock. Allocation-free
  /// while the sensor tree does not change.
  /// </summary>
  internal sealed class PowerEstimator {

    /// <summary>A power sensor that stops reading keeps its last value this long, s.</summary>
    internal const double HoldSeconds = 10;

    private static readonly string[] CpuPowers = { "CPU PPT", "CPU Package", "Package", "Package Power" };
    private static readonly string[] CpuLoads = { "CPU Total", "Total" };
    private static readonly string[] GpuPowers = { "GPU Power", "GPU Package", "GPU Board Power", "GPU PPT",
      "GPU Total", "GPU Core" };
    private static readonly string[] GpuLoads = { "GPU Core", "D3D 3D", "GPU" };
    private static readonly string[] PsuInputs = { "Input", "Input Power", "Power In", "Total Input", "AC Input" };
    private static readonly string[] PsuOutputs = { "Output", "Output Power", "Power Out", "Total Output", "Total" };

    private readonly IComputer computer;
    private readonly SensorIndex index;
    private readonly List<CpuBinding> cpus = new List<CpuBinding>();
    private readonly List<GpuBinding> gpus = new List<GpuBinding>();
    private readonly List<ISensor> fans = new List<ISensor>();
    private readonly List<bool> pumps = new List<bool>();
    private int indexVersion = -1;
    private ISensor? psuInput;
    private ISensor? psuOutput;
    private double psuCapacity = PowerRules.DefaultPsuCapacity;
    private ISensor? batteryCharge;
    private bool laptop;
    private double memoryWatts;
    private double driveWatts;
    private int driveCount;
    private double dimmCount;

    public PowerEstimator(IComputer computer) {
      this.computer = computer;
      index = new SensorIndex(computer);
    }

    /// <summary>Hardware to leave out: the service's own "This PC" item.</summary>
    public IHardware? Ignore;

    public IReadOnlyList<CpuBinding> Cpus { get { return cpus; } }
    public IReadOnlyList<GpuBinding> Gpus { get { return gpus; } }
    public bool HasPsuTelemetry { get { return psuInput != null || psuOutput != null; } }
    public bool Laptop { get { return laptop; } }
    public int DriveCount { get { return driveCount; } }
    public double DimmCount { get { return dimmCount; } }

    /// <summary>Forces a fresh look at the sensor tree on the next update.</summary>
    public void Invalidate() {
      indexVersion = -1;
    }

    /// <summary>Reads the sensors and fills <paramref name="state"/>.</summary>
    public void Update(DateTime utc, EnergySettings settings, PowerState state) {
      if (index.Refresh() || index.Version != indexVersion)
        Rebuild(state);

      state.Valid = cpus.Count > 0 || gpus.Count > 0 || psuInput != null || psuOutput != null;
      state.Monitor = settings.MonitorWatts;
      if (!state.Valid) {
        state.Wall = state.Monitor;
        return;
      }

      // Processors.
      double cpu = 0;
      bool cpuEstimated = false;
      double cpuLoad = double.NaN;
      for (int i = 0; i < cpus.Count; i++) {
        CpuBinding b = cpus[i];
        double load = Read(b.Load, 0, 100.5);
        if (!double.IsNaN(load))
          cpuLoad = double.IsNaN(cpuLoad) ? load : Math.Max(cpuLoad, load);
        double power = Read(b.Power, 0, 1500);
        if (!double.IsNaN(power)) {
          b.LastPower = power;
          b.LastPowerUtc = utc;
        } else if (!double.IsNaN(b.LastPower) && (utc - b.LastPowerUtc).TotalSeconds <= HoldSeconds) {
          power = b.LastPower;
        }
        if (double.IsNaN(power)) {
          double full = b.FullWatts;
          double pl1 = Read(b.Pl1, 5, 1000);
          if (!double.IsNaN(pl1))
            full = Math.Max(b.IdleWatts + 1, pl1);
          power = b.IdleWatts + (full - b.IdleWatts) * (double.IsNaN(load) ? 0.05 : load / 100.0);
          cpuEstimated = true;
        }
        cpu += power;
      }
      state.Cpu = cpu;
      state.CpuEstimated = cpuEstimated;
      state.CpuLoad = cpuLoad;

      // Discrete graphics cards.
      double gpuLoad = double.NaN;
      for (int i = 0; i < gpus.Count; i++) {
        GpuBinding b = gpus[i];
        double load = Read(b.Load, 0, 100.5);
        if (!double.IsNaN(load))
          gpuLoad = double.IsNaN(gpuLoad) ? load : Math.Max(gpuLoad, load);
        double power = Read(b.Power, 0, 2000);
        double extra = Read(b.ExtraPower, 0, 2000);
        if (!double.IsNaN(extra))
          power = double.IsNaN(power) ? extra : Math.Max(power, extra);
        if (!double.IsNaN(power)) {
          b.LastPower = power;
          b.LastPowerUtc = utc;
        } else if (!double.IsNaN(b.LastPower) && (utc - b.LastPowerUtc).TotalSeconds <= HoldSeconds) {
          power = b.LastPower;
        }
        bool estimated = false;
        if (double.IsNaN(power)) {
          power = b.IdleWatts + (b.FullWatts - b.IdleWatts) * (double.IsNaN(load) ? 0 : load / 100.0);
          estimated = true;
        }
        state.Gpu[i] = power;
        state.GpuEstimated[i] = estimated;
      }
      state.GpuLoad = gpuLoad;

      // The rest.
      double charge = Read(batteryCharge, 0, 500);
      if (settings.RestWatts.HasValue) {
        state.Board = 0;
        state.Memory = 0;
        state.Drives = 0;
        state.Fans = 0;
        state.Other = settings.RestWatts.Value;
        state.OtherLabel = "Rest of the PC";
        state.OtherEstimated = false;
      } else {
        state.Board = (laptop ? PowerRules.LaptopBoardWatts : PowerRules.DesktopBoardWatts) +
          cpu * (laptop ? PowerRules.LaptopVrmLoss : PowerRules.DesktopVrmLoss);
        state.Memory = memoryWatts;
        state.Drives = driveWatts;
        double fanWatts = 0;
        for (int i = 0; i < fans.Count; i++) {
          double rpm = Read(fans[i], 0, 30000);
          if (!double.IsNaN(rpm) && rpm >= PowerRules.FanMinRpm)
            fanWatts += pumps[i] ? PowerRules.PumpWatts : PowerRules.FanWatts;
        }
        state.Fans = fanWatts;
        state.Other = 0;
        state.OtherLabel = "Battery charging";
        state.OtherEstimated = false;
      }
      if (!double.IsNaN(charge) && charge > 0) {
        state.Other += charge;
        if (!settings.RestWatts.HasValue)
          state.OtherLabel = "Battery charging";
      }

      double dc = state.Cpu + state.GpuTotal + state.Rest;
      double input = Read(psuInput, 1, 3000);
      double output = Read(psuOutput, 1, 3000);
      if (!double.IsNaN(input) && !double.IsNaN(output) && input <= output * 1.01) {
        // Some units name their output sum "input"; without a gap it is not the input.
        output = Math.Max(output, input);
        input = double.NaN;
      }
      if (!double.IsNaN(input) || !double.IsNaN(output)) {
        double measuredDc = !double.IsNaN(output) ? output
          : input * PowerRules.PsuEfficiency(settings.PsuEfficiency, input * 0.88, psuCapacity);
        double measuredInput = !double.IsNaN(input) ? input
          : output / PowerRules.PsuEfficiency(settings.PsuEfficiency, output, psuCapacity);
        FitTo(state, dc, measuredDc);
        state.Loss = Math.Max(0, measuredInput - measuredDc);
        state.Source = PowerSource.MeasuredPsu;
        state.Uncalibrated = measuredDc + state.Loss;
      } else {
        double efficiency = PowerRules.PsuEfficiency(settings.PsuEfficiency, dc, psuCapacity);
        state.Loss = dc / efficiency - dc;
        state.Uncalibrated = dc + state.Loss;
        state.Source = PowerSource.Estimated;
        if (Math.Abs(settings.Calibration - 1) > 1e-6) {
          state.Scale(settings.Calibration);
          state.Source = PowerSource.Calibrated;
        }
      }
      state.Wall = state.Sum();
    }

    /// <summary>
    /// Makes the parts add up to a measured DC total: the rest absorbs the
    /// difference (its rule-of-thumb parts scaled), and when the measured
    /// processor and cards alone exceed it (their sensors lag), they shrink.
    /// </summary>
    private static void FitTo(PowerState state, double estimatedDc, double measuredDc) {
      double sensors = state.Cpu + state.GpuTotal;
      double rest = state.Rest;
      double remainder = measuredDc - sensors;
      if (remainder >= 0) {
        if (rest > 0) {
          double f = remainder / rest;
          state.Board *= f;
          state.Memory *= f;
          state.Drives *= f;
          state.Fans *= f;
          state.Other *= f;
        } else {
          state.Other = remainder;
          state.OtherLabel = "Rest of the PC";
        }
      } else {
        double f = sensors > 0 ? measuredDc / sensors : 0;
        state.Cpu *= f;
        for (int i = 0; i < state.Gpu.Length; i++)
          state.Gpu[i] *= f;
        state.Board = state.Memory = state.Drives = state.Fans = state.Other = 0;
      }
    }

    internal static double Read(ISensor? sensor, double min, double max) {
      if (sensor == null)
        return double.NaN;
      float? value = sensor.Value;
      if (!value.HasValue)
        return double.NaN;
      float v = value.Value;
      return float.IsNaN(v) || v < min || v > max ? double.NaN : v;
    }

    // ---- detection --------------------------------------------------------------

    private void Rebuild(PowerState state) {
      indexVersion = index.Version;
      cpus.Clear();
      gpus.Clear();
      fans.Clear();
      pumps.Clear();
      psuInput = null;
      psuOutput = null;
      psuCapacity = PowerRules.DefaultPsuCapacity;
      batteryCharge = null;
      laptop = false;

      List<IHardware> all = new List<IHardware>();
      foreach (IHardware hardware in computer.Hardware)
        Flatten(hardware, all);

      foreach (IHardware h in all)
        if (h.HardwareType == HardwareType.Battery) {
          laptop = true;
          batteryCharge ??= Pick(h, SensorType.Power, "Charge Rate");
        }

      foreach (IHardware h in all) {
        switch (h.HardwareType) {
          case HardwareType.CPU: {
            CpuBinding b = new CpuBinding(h) {
              Power = Pick(h, SensorType.Power, CpuPowers),
              Load = Pick(h, SensorType.Load, CpuLoads),
              Pl1 = Pick(h, SensorType.Power, "CPU Power Limit PL1")
            };
            (b.IdleWatts, b.FullWatts) = PowerRules.CpuFromName(h.Name, laptop);
            cpus.Add(b);
            break;
          }
          case HardwareType.GpuNvidia:
          case HardwareType.GpuAti:
          case HardwareType.GpuIntel: {
            if (IsIntegrated(h))
              break;   // inside the processor package
            GpuBinding b = new GpuBinding(h, "gpu/" + gpus.Count) {
              Power = Pick(h, SensorType.Power, GpuPowers),
              Load = Pick(h, SensorType.Load, GpuLoads)
            };
            if (h.HardwareType == HardwareType.GpuAti) {
              b.Power = Pick(h, SensorType.Power, "GPU PPT");
              b.ExtraPower = Pick(h, SensorType.Power, "GPU Total");
              if (b.Power == null && b.ExtraPower == null)
                b.Power = Pick(h, SensorType.Power, GpuPowers);
            }
            (b.IdleWatts, b.FullWatts) = PowerRules.GpuFromName(h.Name);
            gpus.Add(b);
            break;
          }
          case HardwareType.Psu:
            if (psuInput == null && psuOutput == null) {
              psuInput = Pick(h, SensorType.Power, PsuInputs);
              psuOutput = Pick(h, SensorType.Power, PsuOutputs);
              if (psuInput != null || psuOutput != null)
                psuCapacity = PowerRules.CapacityFromName(h.Name) ?? PowerRules.DefaultPsuCapacity;
            }
            break;
          case HardwareType.SuperIO:
          case HardwareType.Mainboard:
          case HardwareType.EmbeddedController:
          case HardwareType.Cooler:
          case HardwareType.TBalancer:
          case HardwareType.Heatmaster:
            foreach (ISensor s in h.Sensors)
              if (s.SensorType == SensorType.Fan) {
                fans.Add(s);
                pumps.Add(s.DefaultName.IndexOf("pump", StringComparison.OrdinalIgnoreCase) >= 0);
              }
            break;
        }
      }

      DetectMemory(all);
      DetectDrives(all);

      int n = gpus.Count;
      state.Gpu = new double[n];
      state.GpuEstimated = new bool[n];
      state.GpuIds = new string[n];
      state.GpuLabels = new string[n];
      for (int i = 0; i < n; i++) {
        state.GpuIds[i] = gpus[i].Id;
        state.GpuLabels[i] = n == 1 && string.IsNullOrWhiteSpace(gpus[i].Hardware.Name)
          ? "Graphics card" : gpus[i].Hardware.Name;
      }
    }

    private void DetectMemory(List<IHardware> all) {
      int modules = 0;
      double totalGb = double.NaN;
      foreach (IHardware h in all) {
        if (h.HardwareType != HardwareType.RAM)
          continue;
        if (h.Identifier.ToString().StartsWith("/ram/dimm", StringComparison.Ordinal))
          modules++;
        else {
          double used = Read(Pick(h, SensorType.Data, "Used Memory"), 0, 1e6);
          double available = Read(Pick(h, SensorType.Data, "Available Memory"), 0, 1e6);
          if (!double.IsNaN(used) && !double.IsNaN(available))
            totalGb = used + available;
        }
      }
      if (modules > 0)
        dimmCount = modules;
      else if (!double.IsNaN(totalGb))
        dimmCount = totalGb <= 9 ? 1 : totalGb <= 72 ? 2 : 4;
      else
        dimmCount = 2;
      memoryWatts = dimmCount * (laptop ? PowerRules.LaptopDimmWatts : PowerRules.DimmWatts);
    }

    private void DetectDrives(List<IHardware> all) {
      double watts = 0;
      int count = 0;
      foreach (IHardware h in all) {
        if (h.HardwareType != HardwareType.HDD)
          continue;
        count++;
        watts += DriveWatts(h);
      }
      driveWatts = watts;
      driveCount = count;
    }

    /// <summary>NVMe drives report an available spare, SSDs a remaining life; hard disks neither.</summary>
    internal static double DriveWatts(IHardware drive) {
      bool spare = false, life = false;
      foreach (ISensor s in drive.Sensors) {
        if (s.DefaultName == "Available Spare")
          spare = true;
        else if (s.DefaultName == "Remaining Life")
          life = true;
      }
      string n = drive.Name.ToUpperInvariant();
      if (spare || n.Contains("NVME"))
        return PowerRules.NvmeWatts;
      if (life || n.Contains("SSD"))
        return PowerRules.SataSsdWatts;
      if (n.StartsWith("ST") || n.StartsWith("WDC WD") || n.StartsWith("WD ") || n.Contains("HGST") ||
        n.StartsWith("TOSHIBA HD") || n.StartsWith("TOSHIBA MG") || n.StartsWith("HITACHI") || n.Contains("HDD"))
        return PowerRules.HardDiskWatts;
      return PowerRules.UnknownDriveWatts;
    }

    /// <summary>Integrated graphics share the processor package, whose power is already counted.</summary>
    internal static bool IsIntegrated(IHardware gpu) {
      if (gpu is Gpu.IntelGpu intel)
        return intel.IsIntegrated;
      return PowerRules.IsIntegratedGpuName(gpu.HardwareType, gpu.Name);
    }

    private void Flatten(IHardware hardware, List<IHardware> all) {
      if (ReferenceEquals(hardware, Ignore))
        return;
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
  }
}
