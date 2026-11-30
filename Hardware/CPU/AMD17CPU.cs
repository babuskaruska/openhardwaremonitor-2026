/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using OpenHardwareMonitor.Hardware.LowLevel;

namespace OpenHardwareMonitor.Hardware.CPU {

  /// <summary>
  /// AMD Zen processors: families 17h (Zen, Zen+, Zen 2), 19h (Zen 3, Zen 4)
  /// and 1Ah (Zen 5).
  ///
  /// Everything privileged goes through two PawnIO modules. AMDFamily17
  /// (loaded by the backend as this processor's MSR module) provides the
  /// RAPL energy counters, the P-state and APERF/MPERF MSRs and SMN reads
  /// for Tctl, the CCD temperatures and SVI2 telemetry. RyzenSMU, opened
  /// here, provides the SMU power table with PPT/TDC/EDC values and limits
  /// and the fabric and memory clocks. The logic follows LibreHardwareMonitor's
  /// Amd17Cpu; sensor names and indices keep those Open Hardware Monitor
  /// used before, so existing settings and recordings still match.
  ///
  /// The original implementation read SMN through raw PCI configuration
  /// writes, which no PawnIO module allows, so on a current system it showed
  /// no temperatures at all.
  /// </summary>
  internal sealed class AMD17CPU : AMDCPU {

    // Sensor index bases, per sensor type. Values below 1000 are fixed
    // sensors; the power table's sensors follow from 1000 in table order.
    private const int SmuIndexBase = 1000;
    private const int CcdIndexBase = 4;
    private const int MaxCcds = 16;
    private const int CoreTemperatureIndexBase = 100;
    private const int AverageClockIndex = 500;
    private const int AverageEffectiveClockIndex = 501;
    private const int EffectiveClockIndexBase = 600;
    private const int CoreVidIndexBase = 3;

    private readonly AmdFamily17Module? zen;
    private readonly RyzenSmu smu;
    private readonly float tctlOffset;
    private readonly (uint Base, int Count) ccdLayout;
    private readonly ZenSviLayout? sviLayout;
    private readonly bool svi2Vid;
    private readonly double energyUnit;
    private readonly double timeStampCounterMultiplier;

    private readonly Sensor packageTemperature;
    private readonly Sensor? tctlTemperature;
    private readonly Sensor ccdMaxTemperature;
    private readonly Sensor ccdAverageTemperature;
    private readonly Sensor?[] ccdTemperatures = new Sensor?[MaxCcds];
    private readonly Sensor packagePower;
    private readonly Sensor coresPower;
    private readonly Sensor coreVoltage;
    private readonly Sensor socVoltage;
    private readonly Sensor highestVid;
    private readonly Sensor busClock;
    private readonly Sensor averageClock;
    private readonly Sensor averageEffectiveClock;

    private readonly Sensor[] corePowers;
    private readonly Sensor[] coreClocks;
    private readonly Sensor[] effectiveClocks;
    private readonly Sensor[] multipliers;
    private readonly Sensor[] coreVids;
    private readonly Sensor[] coreTemperatures;

    private readonly List<(SmuSensorDefinition Definition, Sensor Sensor)> smuSensors =
      new List<(SmuSensorDefinition, Sensor)>();
    private readonly Sensor[] limitSensors;
    private readonly CpuPowerLimits? powerLimits;

    private uint lastPackageEnergy;
    private DateTime lastPackageTime;
    private readonly uint[] lastCoreEnergy;
    private readonly DateTime[] lastCoreTime;
    private readonly ulong[][] lastAperf;
    private readonly ulong[][] lastMperf;
    private readonly DateTime[][] lastCounterTime;

    // Filled during the per-thread pass of one update.
    private readonly uint[] coreEnergy;
    private readonly DateTime[] coreEnergyTime;
    private readonly bool[] coreEnergyValid;
    private readonly uint[] corePstate;
    private readonly bool[] corePstateValid;
    private readonly ulong[][] aperf;
    private readonly ulong[][] mperf;
    private readonly bool[][] countersValid;
    private readonly DateTime[][] counterTime;

    private static readonly string[] limitNames = {
      "Power Limit (PPT)", "Current Limit (TDC)", "Current Limit (EDC)", "Thermal Limit"
    };

    public AMD17CPU(int processorIndex, CPUID[][] cpuid, ISettings settings)
      : this(processorIndex, cpuid, settings, Ring0.CpuModule, OpenSmu()) {
    }

    internal AMD17CPU(int processorIndex, CPUID[][] cpuid, ISettings settings,
      IPawnIoModule? familyModule, RyzenSmu smu)
      : base(processorIndex, cpuid, settings) {
      zen = familyModule != null ? new AmdFamily17Module(familyModule) : null;
      this.smu = smu;

      tctlOffset = ZenDecoding.GetTctlOffset(cpuid[0][0].BrandString);
      ccdLayout = ZenDecoding.GetCcdLayout(family, model);
      sviLayout = ZenDecoding.GetSviLayout(family, model);
      svi2Vid = ZenDecoding.UsesSvi2Vid(family, model);

      ParameterDescription[] Offset() => new[] {
        new ParameterDescription("Offset [°C]", "Temperature offset.", 0)
      };

      packageTemperature = new Sensor("CPU Package", 0, SensorType.Temperature,
        this, Offset(), settings);
      if (tctlOffset != 0)
        tctlTemperature = new Sensor("CPU Tctl", 1, true, SensorType.Temperature,
          this, Offset(), settings);
      ccdMaxTemperature = new Sensor("CPU CCD Max", 2, SensorType.Temperature, this, settings);
      ccdAverageTemperature = new Sensor("CPU CCD Average", 3, SensorType.Temperature,
        this, settings);

      packagePower = new Sensor("CPU Package", 0, SensorType.Power, this, settings);
      coresPower = new Sensor("CPU Cores", 1, SensorType.Power, this, settings);
      coreVoltage = new Sensor("CPU Core (SVI2 TFN)", 0, SensorType.Voltage, this, settings);
      socVoltage = new Sensor("CPU SoC (SVI2 TFN)", 1, SensorType.Voltage, this, settings);
      highestVid = new Sensor("CPU Core VID (highest)", 2, SensorType.Voltage, this, settings);
      busClock = new Sensor("Bus Speed", 0, SensorType.Clock, this, settings);
      averageClock = new Sensor("CPU Cores (Average)", AverageClockIndex, SensorType.Clock,
        this, settings);
      averageEffectiveClock = new Sensor("CPU Cores (Average Effective)",
        AverageEffectiveClockIndex, SensorType.Clock, this, settings);
      ccdMaxTemperature.SetSource(SensorSource.Computed, "Computed: the highest of the CCD temperatures.");
      ccdAverageTemperature.SetSource(SensorSource.Computed, "Computed: the average of the CCD temperatures.");
      averageClock.SetSource(SensorSource.Computed, "Computed: the average of the core clocks.");
      averageEffectiveClock.SetSource(SensorSource.Computed, "Computed: the average of the effective core clocks.");

      int cores = cpuid.Length;
      corePowers = new Sensor[cores];
      coreClocks = new Sensor[cores];
      effectiveClocks = new Sensor[cores];
      multipliers = new Sensor[cores];
      coreVids = new Sensor[cores];
      coreTemperatures = new Sensor[cores];
      for (int i = 0; i < cores; i++) {
        string core = CoreString(i);
        corePowers[i] = new Sensor(core, i + 2, SensorType.Power, this, settings);
        coreClocks[i] = new Sensor(core, i + 1, SensorType.Clock, this, settings);
        effectiveClocks[i] = new Sensor(core + " (Effective)", EffectiveClockIndexBase + i,
          SensorType.Clock, this, settings);
        multipliers[i] = new Sensor(core, i, SensorType.Factor, this, settings);
        coreVids[i] = new Sensor(core + " VID", CoreVidIndexBase + i, SensorType.Voltage,
          this, settings);
        coreTemperatures[i] = new Sensor(core, CoreTemperatureIndexBase + i,
          SensorType.Temperature, this, settings);
      }

      lastCoreEnergy = new uint[cores];
      lastCoreTime = new DateTime[cores];
      coreEnergy = new uint[cores];
      coreEnergyTime = new DateTime[cores];
      coreEnergyValid = new bool[cores];
      corePstate = new uint[cores];
      corePstateValid = new bool[cores];
      lastAperf = new ulong[cores][];
      lastMperf = new ulong[cores][];
      lastCounterTime = new DateTime[cores][];
      aperf = new ulong[cores][];
      mperf = new ulong[cores][];
      countersValid = new bool[cores][];
      counterTime = new DateTime[cores][];
      for (int i = 0; i < cores; i++) {
        int threads = cpuid[i].Length;
        lastAperf[i] = new ulong[threads];
        lastMperf[i] = new ulong[threads];
        lastCounterTime[i] = new DateTime[threads];
        aperf[i] = new ulong[threads];
        mperf[i] = new ulong[threads];
        countersValid[i] = new bool[threads];
        counterTime[i] = new DateTime[threads];
      }

      if (zen != null) {
        if (zen.TryReadMsr(ZenDecoding.MsrPwrUnit, out ulong unit))
          energyUnit = ZenDecoding.GetEnergyUnit((uint)unit);
        if (zen.TryReadMsr(ZenDecoding.MsrPstate0, out ulong pstate0))
          timeStampCounterMultiplier = ZenDecoding.GetPstateMultiplier(family, (uint)pstate0);
        if (timeStampCounterMultiplier > 0 && TimeStampCounterFrequency > 0) {
          busClock.Value = (float)(TimeStampCounterFrequency / timeStampCounterMultiplier);
          ActivateSensor(busClock);
        }
        if (energyUnit > 0 && zen.TryReadMsr(ZenDecoding.MsrPkgEnergyStat, out ulong energy)) {
          lastPackageEnergy = (uint)energy;
          lastPackageTime = MonotonicTime.Now;
          ActivateSensor(packagePower);
        }
      }

      // The power table's sensors, in table order.
      IReadOnlyList<SmuSensorDefinition> definitions = smu.Sensors;
      for (int k = 0; k < definitions.Count; k++) {
        SmuSensorDefinition d = definitions[k];
        smuSensors.Add((d, new Sensor(d.Name, SmuIndexBase + k, d.Type, this, settings)));
      }

      limitSensors = new Sensor[limitNames.Length];
      for (int i = 0; i < limitNames.Length; i++)
        limitSensors[i] = new Sensor(limitNames[i], i, SensorType.Limit, this, settings);

      if (HasRole(SmuRole.PptLimit) || HasRole(SmuRole.TdcLimit) ||
        HasRole(SmuRole.EdcLimit) || HasRole(SmuRole.ThermalLimit))
        powerLimits = new CpuPowerLimits();

      Update();
    }

    private static RyzenSmu OpenSmu() {
      IPawnIoModule? module = Ring0.CpuModule != null
        ? Ring0.TryOpenModule(PawnIoModuleMap.RyzenSmu, out _) : null;
      return new RyzenSmu(module != null ? new RyzenSmuModule(module) : null);
    }

    private bool HasRole(SmuRole role) {
      foreach ((SmuSensorDefinition d, Sensor _) in smuSensors)
        if (d.Role == role)
          return true;
      return false;
    }

    protected override string MicroarchitectureName {
      get { return ZenDecoding.GetMicroarchitecture(family, model)!; }
    }

    internal override void AppendSpecs(SpecList specs) {
      CultureInfo c = CultureInfo.InvariantCulture;
      specs.Group("Identification")
        .Add("Code name", smu.CodeNameText)
        .Add("SMU firmware", smu.SmuVersion != 0
          ? ((smu.SmuVersion >> 16) & 0xFF).ToString(c) + "." +
            ((smu.SmuVersion >> 8) & 0xFF).ToString(c) + "." +
            (smu.SmuVersion & 0xFF).ToString(c) : null)
        .Add("Power table", smu.PmTableVersion != 0
          ? "0x" + smu.PmTableVersion.ToString("X8", c) +
            (smu.Sensors.Count > 0 ? "" : " (layout unknown)") : null);
    }

    public override CpuPowerLimits PowerLimits {
      get { return powerLimits?.Clone()!; }
    }

    protected override uint[] GetMSRs() {
      return new[] {
        ZenDecoding.MsrPstate0, ZenDecoding.MsrHardwarePstateStatus,
        ZenDecoding.MsrPwrUnit, ZenDecoding.MsrCoreEnergyStat, ZenDecoding.MsrPkgEnergyStat
      };
    }

    public override string GetReport() {
      StringBuilder r = new StringBuilder();
      r.Append(base.GetReport());
      CultureInfo c = CultureInfo.InvariantCulture;
      r.AppendLine("Family module: " + (zen != null ? "loaded" : "not loaded"));
      r.AppendLine("Microarchitecture: " + (MicroarchitectureName ?? "unknown"));
      r.AppendLine("Time Stamp Counter Multiplier: " +
        timeStampCounterMultiplier.ToString(c));
      r.AppendLine("Tctl offset: " + tctlOffset.ToString(c));
      r.AppendLine("CCD layout: " + (ccdLayout.Count > 0
        ? ccdLayout.Count.ToString(c) + " at 0x" + ccdLayout.Base.ToString("X8", c) : "none"));
      r.AppendLine();

      if (zen != null && Ring0.WaitPciBusMutex(100)) {
        try {
          r.AppendLine("SMN Registers");
          r.AppendLine();
          r.AppendLine(" Register  Value");
          List<uint> registers = new List<uint> { ZenDecoding.ThmTconCurTmp, ZenDecoding.SviTfn };
          if (sviLayout.HasValue) {
            registers.Add(sviLayout.Value.CorePlane);
            registers.Add(sviLayout.Value.SocPlane);
          }
          for (int i = 0; i < ccdLayout.Count; i++)
            registers.Add(ccdLayout.Base + (uint)i * 4);
          foreach (uint register in registers)
            if (zen.TryReadSmn(register, out uint value))
              r.AppendLine(" " + register.ToString("X8", c) + "  " + value.ToString("X8", c));
          r.AppendLine();
        } finally {
          Ring0.ReleasePciBusMutex();
        }
      }

      r.Append(smu.GetReport());
      return r.ToString();
    }

    public override void Close() {
      smu.Dispose();
      base.Close();
    }

    public override void Update() {
      base.Update();

      if (zen == null) {
        // Without PawnIO there are no MSRs, but Windows still knows the clocks.
        if (TryUpdateClocksFromOperatingSystem(coreClocks))
          foreach (Sensor sensor in coreClocks)
            if (sensor.Value.HasValue)
              ActivateSensor(sensor);
      } else {
        UpdateSmnSensors();
        UpdatePackagePower();
        UpdateCores();
      }

      UpdateSmuSensors();
    }

    private void UpdateSmnSensors() {
      AmdFamily17Module module = zen!;
      if (!Ring0.WaitPciBusMutex(10)) {
        TemperatureReadFailed();
        return;
      }
      uint tctlRaw = 0, tfn = 0, corePlane = 0, socPlane = 0;
      bool tctlValid, tfnValid = false, coreValid = false, socValid = false;
      if (ccdRaw.Length != ccdLayout.Count) {
        ccdRaw = new uint[ccdLayout.Count];
        ccdValid = new bool[ccdLayout.Count];
      }
      try {
        tctlValid = module.TryReadSmn(ZenDecoding.ThmTconCurTmp, out tctlRaw);
        if (sviLayout.HasValue) {
          tfnValid = module.TryReadSmn(ZenDecoding.SviTfn, out tfn);
          coreValid = module.TryReadSmn(sviLayout.Value.CorePlane, out corePlane);
          socValid = module.TryReadSmn(sviLayout.Value.SocPlane, out socPlane);
        }
        for (int i = 0; i < ccdRaw.Length; i++)
          ccdValid[i] = module.TryReadSmn(ccdLayout.Base + (uint)i * 4, out ccdRaw[i]);
      } finally {
        Ring0.ReleasePciBusMutex();
      }

      if (!tctlValid)
        TemperatureReadFailed();
      else
        temperatureFailingSince = null;
      if (tctlValid) {
        float tctl = ZenDecoding.DecodeTctl(tctlRaw);
        if (tctlTemperature != null) {
          tctlTemperature.Value = tctl + tctlTemperature.Parameters[0].Value;
          ActivateSensor(tctlTemperature);
        }
        packageTemperature.Value = tctl - tctlOffset + packageTemperature.Parameters[0].Value;
        ActivateSensor(packageTemperature);
      }

      float max = float.MinValue, sum = 0;
      int count = 0;
      for (int i = 0; i < ccdRaw.Length && i < MaxCcds; i++) {
        float? temperature = ccdValid[i] ? ZenDecoding.DecodeCcdTemperature(ccdRaw[i]) : null;
        if (!temperature.HasValue)
          continue;
        Sensor? sensor = ccdTemperatures[i];
        if (sensor == null) {
          sensor = new Sensor("CPU CCD #" + (i + 1), CcdIndexBase + i, SensorType.Temperature,
            this, new[] { new ParameterDescription("Offset [°C]", "Temperature offset.", 0) },
            settings);
          ccdTemperatures[i] = sensor;
        }
        float value = temperature.Value + sensor.Parameters[0].Value;
        sensor.Value = value;
        ActivateSensor(sensor);
        max = Math.Max(max, value);
        sum += value;
        count++;
      }
      if (count > 1) {
        ccdMaxTemperature.Value = max;
        ccdAverageTemperature.Value = sum / count;
        ActivateSensor(ccdMaxTemperature);
        ActivateSensor(ccdAverageTemperature);
      }

      if (sviLayout.HasValue && tfnValid) {
        // A set TFN bit means the plane's telemetry is not available.
        if (coreValid && (tfn & 0x01) == 0) {
          coreVoltage.Value = ZenDecoding.DecodeSvi2Telemetry(corePlane);
          ActivateSensor(coreVoltage);
        }
        if (socValid && (sviLayout.Value.SocAlwaysValid || (tfn & 0x02) == 0)) {
          socVoltage.Value = ZenDecoding.DecodeSvi2Telemetry(socPlane);
          ActivateSensor(socVoltage);
        }
      }
    }

    // A failed read (the bus lock held by another monitoring program, or
    // the register not answering) used to leave the temperatures at their
    // last value for good, and a fan curve following the processor went on
    // trusting it. A short miss keeps the value; after this long they are
    // no reading, which the curves answer with their fail-safe.
    internal const double StaleTemperatureSeconds = 10;
    private DateTime? temperatureFailingSince;

    private void TemperatureReadFailed() {
      DateTime now = MonotonicTime.Now;
      temperatureFailingSince ??= now;
      if ((now - temperatureFailingSince.Value).TotalSeconds < StaleTemperatureSeconds)
        return;
      packageTemperature.Value = null;
      if (tctlTemperature != null)
        tctlTemperature.Value = null;
      ccdMaxTemperature.Value = null;
      ccdAverageTemperature.Value = null;
      foreach (Sensor? sensor in ccdTemperatures)
        if (sensor != null)
          sensor.Value = null;
    }

    private void UpdatePackagePower() {
      if (energyUnit <= 0 || !zen!.TryReadMsr(ZenDecoding.MsrPkgEnergyStat, out ulong raw))
        return;
      DateTime now = MonotonicTime.Now;
      double seconds = (now - lastPackageTime).TotalSeconds;
      if (seconds < 0.01)
        return;
      uint energy = (uint)raw;
      packagePower.Value = (float)(energyUnit *
        ZenDecoding.GetEnergyDelta(lastPackageEnergy, energy) / seconds);
      lastPackageEnergy = energy;
      lastPackageTime = now;
    }

    // Kept between updates so the readings neither allocate nor build a new
    // closure every second.
    private uint[] ccdRaw = Array.Empty<uint>();
    private bool[] ccdValid = Array.Empty<bool>();
    private Action<int, int>? readCoreCounters;

    private void UpdateCores() {
      ForEachThread(readCoreCounters ??= ReadCoreCounters);
      UpdateCoreSensors();
    }

    private void ReadCoreCounters(int core, int thread) {
      AmdFamily17Module module = zen!;
      {
        if (thread == 0) {
          ulong energy = 0;
          coreEnergyValid[core] = energyUnit > 0 &&
            module.TryReadMsr(ZenDecoding.MsrCoreEnergyStat, out energy);
          coreEnergyTime[core] = MonotonicTime.Now;
          coreEnergy[core] = (uint)energy;
          corePstateValid[core] = module.TryReadMsr(ZenDecoding.MsrHardwarePstateStatus,
            out ulong pstate);
          corePstate[core] = (uint)pstate;
        }
        counterTime[core][thread] = MonotonicTime.Now;
        countersValid[core][thread] =
          module.TryReadMsr(ZenDecoding.MsrMperfReadOnly, out mperf[core][thread]) &
          module.TryReadMsr(ZenDecoding.MsrAperfReadOnly, out aperf[core][thread]);
      }
    }

    private void UpdateCoreSensors() {
      double bus = busClock.Value.HasValue && busClock.Value.Value > 0
        ? busClock.Value.Value : 100.0;
      float totalPower = 0;
      bool anyPower = false;
      float maxVid = 0;
      double clockSum = 0, effectiveSum = 0;
      int clockCount = 0, effectiveCount = 0;

      for (int i = 0; i < cpuid.Length; i++) {
        // Core power from the per-core RAPL counter.
        if (coreEnergyValid[i]) {
          double seconds = (coreEnergyTime[i] - lastCoreTime[i]).TotalSeconds;
          if (lastCoreTime[i] != default && seconds >= 0.01) {
            float power = (float)(energyUnit *
              ZenDecoding.GetEnergyDelta(lastCoreEnergy[i], coreEnergy[i]) / seconds);
            corePowers[i].Value = power;
            ActivateSensor(corePowers[i]);
            totalPower += power;
            anyPower = true;
          }
          if (lastCoreTime[i] == default || seconds >= 0.01) {
            lastCoreEnergy[i] = coreEnergy[i];
            lastCoreTime[i] = coreEnergyTime[i];
          }
        }

        // APERF/MPERF deltas per thread.
        ulong aperfDelta0 = 0, mperfDelta0 = 0;
        double effectiveCore = 0;
        int effectiveThreads = 0;
        for (int t = 0; t < cpuid[i].Length; t++) {
          if (!countersValid[i][t])
            continue;
          ulong a = aperf[i][t], m = mperf[i][t];
          DateTime time = counterTime[i][t];
          bool havePrevious = lastCounterTime[i][t] != default &&
            a >= lastAperf[i][t] && m >= lastMperf[i][t];
          if (havePrevious) {
            ulong aDelta = a - lastAperf[i][t];
            ulong mDelta = m - lastMperf[i][t];
            double seconds = (time - lastCounterTime[i][t]).TotalSeconds;
            // Deltas beyond 20 GHz worth of cycles mean a counter jumped.
            if (aDelta > 0 && mDelta > 0 && aDelta < 20000e6 && mDelta < 20000e6 &&
              seconds > 0) {
              effectiveCore += ZenDecoding.GetEffectiveClock(aDelta, seconds);
              effectiveThreads++;
              if (t == 0) {
                aperfDelta0 = aDelta;
                mperfDelta0 = mDelta;
              }
            }
          }
          lastAperf[i][t] = a;
          lastMperf[i][t] = m;
          lastCounterTime[i][t] = time;
        }

        if (effectiveThreads > 0) {
          float effective = (float)Math.Round(effectiveCore / effectiveThreads);
          effectiveClocks[i].Value = effective;
          ActivateSensor(effectiveClocks[i]);
          effectiveSum += effective;
          effectiveCount++;
        }

        if (corePstateValid[i] && mperfDelta0 > 0) {
          double clock = ZenDecoding.GetCoreClock(family, corePstate[i], bus,
            aperfDelta0, mperfDelta0, out double multiplier);
          coreClocks[i].Value = (float)Math.Round(clock);
          ActivateSensor(coreClocks[i]);
          multipliers[i].Value = (float)multiplier;
          ActivateSensor(multipliers[i]);
          clockSum += clock;
          clockCount++;
        }

        if (corePstateValid[i] && svi2Vid) {
          float vid = ZenDecoding.DecodeSvi2Vid(ZenDecoding.GetCurrentVid(corePstate[i]));
          if (vid > 0.2f && vid < 2.0f) {
            coreVids[i].Value = vid;
            ActivateSensor(coreVids[i]);
            maxVid = Math.Max(maxVid, vid);
          }
        }
      }

      if (anyPower) {
        coresPower.Value = totalPower;
        ActivateSensor(coresPower);
      }
      // Only once every core has a clock, so a partial first sample never
      // lands in the minimum and maximum.
      if (clockCount == cpuid.Length && clockCount > 0) {
        averageClock.Value = (float)Math.Round(clockSum / clockCount);
        ActivateSensor(averageClock);
      }
      if (effectiveCount == cpuid.Length && effectiveCount > 0) {
        averageEffectiveClock.Value = (float)Math.Round(effectiveSum / effectiveCount);
        ActivateSensor(averageEffectiveClock);
      }
      if (maxVid > 0) {
        highestVid.Value = maxVid;
        ActivateSensor(highestVid);
      }
    }

    private void UpdateSmuSensors() {
      if (!smu.CanReadTable || (smuSensors.Count == 0 && smu.PerCoreLayout == null))
        return;
      float[]? table = smu.ReadTable();
      if (table == null)
        return;

      float? ppt = null, pptLimit = null, tdc = null, tdcLimit = null;
      float? edc = null, edcLimit = null, temperature = null, thermalLimit = null;
      foreach ((SmuSensorDefinition d, Sensor sensor) in smuSensors) {
        float? value = ZenDecoding.ReadSlot(table, d.Index);
        if (value.HasValue && !ZenDecoding.IsPlausibleLimit(d.Role, value.Value))
          value = null;
        if (!value.HasValue)
          continue;
        sensor.Value = value;
        ActivateSensor(sensor);
        switch (d.Role) {
          case SmuRole.Ppt: ppt = value; break;
          case SmuRole.PptLimit: pptLimit = value; break;
          case SmuRole.Tdc: tdc = value; break;
          case SmuRole.TdcLimit: tdcLimit = value; break;
          case SmuRole.Edc: edc = value; break;
          case SmuRole.EdcLimit: edcLimit = value; break;
          case SmuRole.Temperature: temperature = value; break;
          case SmuRole.ThermalLimit: thermalLimit = value; break;
        }
      }
      temperature ??= packageTemperature.Value;

      UpdateLimit(0, ppt, pptLimit, false);
      UpdateLimit(1, tdc, tdcLimit, false);
      UpdateLimit(2, edc, edcLimit, false);
      UpdateLimit(3, temperature, thermalLimit, true);

      if (powerLimits != null) {
        powerLimits.PptWatts = pptLimit;
        powerLimits.TdcAmps = tdcLimit;
        powerLimits.EdcAmps = edcLimit;
        powerLimits.TjMax = thermalLimit;
      }

      SmuPerCoreLayout? perCore = smu.PerCoreLayout;
      if (perCore != null) {
        for (int i = 0; i < cpuid.Length; i++) {
          float? t = ZenDecoding.ReadSlot(table, perCore.Temperature + i);
          if (t.HasValue && t.Value > 0 && t.Value < 125) {
            coreTemperatures[i].Value = t;
            ActivateSensor(coreTemperatures[i]);
          }
          // The power table's voltage replaces the requested VID, which Zen 5
          // does not encode as SVI2.
          float? v = ZenDecoding.ReadSlot(table, perCore.Voltage + i);
          if (v.HasValue && v.Value > 0.1f && v.Value < 3.0f) {
            coreVids[i].Value = v;
            ActivateSensor(coreVids[i]);
          }
        }
      }
    }

    private void UpdateLimit(int index, float? value, float? limit, bool thermal) {
      if (!limit.HasValue || !value.HasValue)
        return;
      limitSensors[index].Value = ZenDecoding.IsAtLimit(value, limit, thermal) ? 1 : 0;
      ActivateSensor(limitSensors[index]);
    }
  }
}
