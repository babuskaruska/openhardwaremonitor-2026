/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using OpenHardwareMonitor.Hardware.LowLevel;

namespace OpenHardwareMonitor.Hardware.CPU {

  /// <summary>
  /// AMD families 10h to 16h (Phenom, Athlon II, Llano, Bobcat, Bulldozer to
  /// Excavator, Jaguar/Puma), through the AMDFamily10 PawnIO module, after
  /// LibreHardwareMonitor's Amd10Cpu.
  ///
  /// The original code reached the northbridge through raw PCI configuration
  /// space and measured the bus clock by writing HWCR and a performance
  /// counter itself. PawnIO offers neither; the module reads the temperature
  /// registers and performs the measurement (restoring the MSRs) on its own.
  /// </summary>
  internal sealed class AMD10CPU : AMDCPU {

    private readonly AmdFamily10Module? k10;
    private readonly bool hasSmuTemperature;
    private readonly bool svi2;
    private readonly double timeStampCounterMultiplier;

    private readonly Sensor coreTemperature;
    private readonly Sensor[] coreClocks;
    private readonly Sensor busClock;
    private readonly Sensor coreVoltage;
    private readonly Sensor northbridgeVoltage;
    private readonly Sensor[]? cStateResidency;

    public AMD10CPU(int processorIndex, CPUID[][] cpuid, ISettings settings)
      : this(processorIndex, cpuid, settings, Ring0.CpuModule) {
    }

    internal AMD10CPU(int processorIndex, CPUID[][] cpuid, ISettings settings,
      IPawnIoModule? familyModule)
      : base(processorIndex, cpuid, settings) {
      k10 = familyModule != null ? new AmdFamily10Module(familyModule) : null;
      hasSmuTemperature = K10Decoding.HasSmuTemperature(family, model);
      svi2 = K10Decoding.IsSvi2(family, model);

      // AMD family 1Xh processors support only one temperature sensor.
      coreTemperature = new Sensor(
        "Core" + (coreCount > 1 ? " #1 - #" + coreCount : ""), 0,
        SensorType.Temperature, this, new[] {
            new ParameterDescription("Offset [°C]", "Temperature offset.", 0)
          }, settings);
      coreVoltage = new Sensor("CPU Cores", 0, SensorType.Voltage, this, settings);
      northbridgeVoltage = new Sensor("Northbridge", 1, SensorType.Voltage, this, settings);

      busClock = new Sensor("Bus Speed", 0, SensorType.Clock, this, settings);
      coreClocks = new Sensor[coreCount];
      for (int i = 0; i < coreClocks.Length; i++)
        coreClocks[i] = new Sensor(CoreString(i), i + 1, SensorType.Clock, this, settings);

      if (k10 != null) {
        GroupAffinity previous = ThreadAffinity.Set(cpuid[0][0].Affinity);
        try {
          if (k10.TryMeasureTscMultiplier(out ulong countsPerTick, out uint cofVid))
            timeStampCounterMultiplier = K10Decoding.GetTimeStampCounterMultiplier(
              countsPerTick, GetCoreMultiplier(cofVid), TimeStampCounterFrequency,
              Stopwatch.Frequency);
        } finally {
          ThreadAffinity.Set(previous);
        }

        if (k10.TryReadCstateResidency(out _, out _)) {
          cStateResidency = new[] {
            new Sensor("CPU Package C2", 0, SensorType.Level, this, settings),
            new Sensor("CPU Package C3", 1, SensorType.Level, this, settings)
          };
          foreach (Sensor sensor in cStateResidency)
            ActivateSensor(sensor);
        }
      }

      Update();
    }

    private double GetCoreMultiplier(uint cofVid) {
      uint clockPowerTiming = 0;
      if (family == 0x14)
        k10?.TryReadMiscCtl(processorIndex, K10Decoding.ClockPowerTimingControl0,
          out clockPowerTiming);
      return K10Decoding.GetCoreMultiplier(family, cofVid, clockPowerTiming);
    }

    protected override uint[] GetMSRs() {
      return new[] { K10Decoding.CofVidStatus };
    }

    public override string GetReport() {
      StringBuilder r = new StringBuilder();
      r.Append(base.GetReport());
      r.AppendLine("Family module: " + (k10 != null ? "loaded" : "not loaded"));
      r.Append("Time Stamp Counter Multiplier: ");
      r.AppendLine(timeStampCounterMultiplier.ToString(CultureInfo.InvariantCulture));
      if (family == 0x14 && k10 != null &&
        k10.TryReadMiscCtl(processorIndex, K10Decoding.ClockPowerTimingControl0, out uint value)) {
        r.Append("PCI Register D18F3xD4: ");
        r.AppendLine(value.ToString("X8", CultureInfo.InvariantCulture));
      }
      r.AppendLine();
      return r.ToString();
    }

    private bool ReadTemperatureRegister(out uint value) {
      value = 0;
      if (k10 == null || !Ring0.WaitPciBusMutex(10))
        return false;
      try {
        return hasSmuTemperature
          ? k10.TryReadSmu(K10Decoding.SmuReportedTemperatureControl, out value)
          : k10.TryReadMiscCtl(processorIndex, K10Decoding.ReportedTemperatureControl,
            out value);
      } finally {
        Ring0.ReleasePciBusMutex();
      }
    }

    public override void Update() {
      base.Update();

      if (ReadTemperatureRegister(out uint temperature)) {
        coreTemperature.Value = K10Decoding.DecodeTemperature(family, model, temperature) +
          coreTemperature.Parameters[0].Value;
        ActivateSensor(coreTemperature);
      } else {
        DeactivateSensor(coreTemperature);
      }

      if (k10 == null || !HasTimeStampCounter || timeStampCounterMultiplier <= 0) {
        if (TryUpdateClocksFromOperatingSystem(coreClocks))
          foreach (Sensor sensor in coreClocks)
            if (sensor.Value.HasValue)
              ActivateSensor(sensor);
      } else {
        double bus = TimeStampCounterFrequency / timeStampCounterMultiplier;
        float maxCore = 0, maxNorthbridge = 0;
        uint[] cofVids = new uint[coreClocks.Length];
        bool[] valid = new bool[coreClocks.Length];
        ForEachCore(i => {
          if (i < cofVids.Length)
            valid[i] = Ring0.Rdmsr(K10Decoding.CofVidStatus, out cofVids[i], out _);
        });
        for (int i = 0; i < coreClocks.Length; i++) {
          if (!valid[i]) {
            coreClocks[i].Value = (float)TimeStampCounterFrequency;
            ActivateSensor(coreClocks[i]);
            continue;
          }
          coreClocks[i].Value = (float)(GetCoreMultiplier(cofVids[i]) * bus);
          ActivateSensor(coreClocks[i]);
          (float core, float northbridge) = K10Decoding.DecodeVoltages(svi2, cofVids[i]);
          maxCore = Math.Max(maxCore, core);
          maxNorthbridge = Math.Max(maxNorthbridge, northbridge);
        }
        busClock.Value = (float)bus;
        ActivateSensor(busClock);
        if (maxCore > 0) {
          coreVoltage.Value = maxCore;
          ActivateSensor(coreVoltage);
        }
        if (maxNorthbridge > 0) {
          northbridgeVoltage.Value = maxNorthbridge;
          ActivateSensor(northbridgeVoltage);
        }
      }

      if (cStateResidency != null && k10 != null &&
        k10.TryReadCstateResidency(out byte c2, out byte c3)) {
        cStateResidency[0].Value = c2 / 256f * 100;
        cStateResidency[1].Value = c3 / 256f * 100;
      }
    }
  }
}
