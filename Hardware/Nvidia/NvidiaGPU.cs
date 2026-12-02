/*
 
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.
 
  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
	Copyright (C) 2011 Christian Vallières
 
*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using OpenHardwareMonitor.Hardware.Gpu;

namespace OpenHardwareMonitor.Hardware.Nvidia {
  internal class NvidiaGPU : Hardware, IThreadPoolWorkItem, FanSafety.IFanRestorable {

    private readonly int adapterIndex;
    private readonly NvPhysicalGpuHandle handle;
    private readonly NvDisplayHandle? displayHandle;
    private readonly NVML.NvmlDevice? device;

    private readonly Sensor[] temperatures;
    private readonly Sensor fan;
    private readonly Sensor[] clocks;
    private readonly Sensor[] loads;
    private readonly Sensor control;
    private readonly Sensor memoryLoad;
    private readonly Sensor memoryUsed;
    private readonly Sensor memoryFree;
    private readonly Sensor memoryAvail;
    private readonly Sensor power;
    private readonly Sensor pcieThroughputRx;
    private readonly Sensor pcieThroughputTx;
    private readonly Sensor powerLimit;
    private readonly Sensor[] limits;
    private bool limitsUnsupported;
    private static readonly (string Name, ulong Bits)[] limitKinds = {
      ("GPU Power Limit Reached", NVML.ReasonSoftwarePowerCap),
      ("GPU Thermal Slowdown", NVML.ReasonSoftwareThermalSlowdown |
        NVML.ReasonHardwareThermalSlowdown),
      ("GPU Hardware Slowdown", NVML.ReasonHardwareSlowdown |
        NVML.ReasonHardwarePowerBrakeSlowdown)
    };
    private readonly Control fanControl;
    private readonly bool useClientFanCoolers;
    // The legacy cooler interface answered at start (pre-Turing GPUs).
    private readonly bool hasLegacyCoolers;
    // Engine loads and video memory from the Windows graphics kernel.
    private readonly D3DGpuEngines d3dEngines;

    // NVML samples PCIe throughput over a 20 ms window and blocks while it
    // does, per counter. On the sensor thread that stalled every update that
    // sampled it by about 60 ms, so it is sampled on a worker instead and each
    // update shows the latest finished sample.
    // Set while no PCIe sample runs on the thread pool.
    private readonly ManualResetEventSlim pcieIdle = new ManualResetEventSlim(true);
    private volatile float pcieRx = float.NaN;
    private volatile float pcieTx = float.NaN;
    private volatile bool closing;
    // True while this session has commanded a manual fan level, so that exit
    // only restores automatic control when this program changed it.
    private bool wroteManualFanLevel;

    // The readings taken every second go through one native buffer (see
    // NVAPI's raw delegates), so an update allocates nothing.
    private static readonly int ThermalSize = Marshal.SizeOf(typeof(NvGPUThermalSettings));
    private static readonly int ThermalSensors =
      (int)Marshal.OffsetOf(typeof(NvGPUThermalSettings), nameof(NvGPUThermalSettings.Sensor));
    private static readonly int SensorSize = Marshal.SizeOf(typeof(NvSensor));
    private static readonly int SensorCurrentTemp =
      (int)Marshal.OffsetOf(typeof(NvSensor), nameof(NvSensor.CurrentTemp));
    private static readonly int PstatesSize = Marshal.SizeOf(typeof(NvDynamicPstatesInfoEx));
    private static readonly int PstatesDomains = (int)Marshal.OffsetOf(
      typeof(NvDynamicPstatesInfoEx), nameof(NvDynamicPstatesInfoEx.UtilizationDomains));
    private static readonly int DomainSize = Marshal.SizeOf(typeof(NvUtilizationDomainEx));
    private static readonly int DomainPresent =
      (int)Marshal.OffsetOf(typeof(NvUtilizationDomainEx), nameof(NvUtilizationDomainEx.Present));
    private static readonly int DomainPercentage =
      (int)Marshal.OffsetOf(typeof(NvUtilizationDomainEx), nameof(NvUtilizationDomainEx.Percentage));
    private static readonly int CoolersSize = Marshal.SizeOf(typeof(NvFanCoolersStatus));
    private static readonly int CoolersCount =
      (int)Marshal.OffsetOf(typeof(NvFanCoolersStatus), nameof(NvFanCoolersStatus.Count));
    private static readonly int CoolersItems =
      (int)Marshal.OffsetOf(typeof(NvFanCoolersStatus), nameof(NvFanCoolersStatus.Items));
    private static readonly int ItemRpm =
      (int)Marshal.OffsetOf(typeof(NvFanCoolersStatusItem), nameof(NvFanCoolersStatusItem.CurrentRpm));
    private static readonly int ItemLevel =
      (int)Marshal.OffsetOf(typeof(NvFanCoolersStatusItem), nameof(NvFanCoolersStatusItem.CurrentLevel));
    private static readonly int MemorySize = Marshal.SizeOf(typeof(NvDisplayDriverMemoryInfo));
    private static readonly int MemoryValues = (int)Marshal.OffsetOf(
      typeof(NvDisplayDriverMemoryInfo), nameof(NvDisplayDriverMemoryInfo.Values));
    private static readonly int QueryBufferSize =
      Math.Max(Math.Max(ThermalSize, PstatesSize), Math.Max(CoolersSize, MemorySize));
    private static readonly byte[] Zeroes = new byte[QueryBufferSize];

    // Both names of the NVML clocks event reasons query, newest first.
    private static readonly NVML.nvmlDeviceGetClocksEventReasonsDelegate[] limitQueries = {
      NVML.NvmlDeviceGetClocksEventReasons, NVML.NvmlDeviceGetClocksThrottleReasons };

    private IntPtr queryBuffer;
    // NVML reports the clocks from values the driver keeps (microseconds);
    // NvAPI_GPU_GetAllClockFrequencies takes about 2 ms. False after NVML
    // failed once, and the NVAPI path is used from then on.
    private bool nvmlClocks = true;

    public NvidiaGPU(int adapterIndex, NvPhysicalGpuHandle handle,
      NvDisplayHandle? displayHandle, ISettings settings,
      IReadOnlyList<D3DAdapter> d3dAdapters = null)
      : base(GetName(handle), new Identifier("nvidiagpu",
          adapterIndex.ToString(CultureInfo.InvariantCulture)), settings) 
    {
      this.adapterIndex = adapterIndex;
      this.handle = handle;
      this.displayHandle = displayHandle;
      queryBuffer = Marshal.AllocHGlobal(QueryBufferSize);

      NvGPUThermalSettings thermalSettings = GetThermalSettings();
      temperatures = new Sensor[thermalSettings.Count];
      for (int i = 0; i < temperatures.Length; i++) {
        NvSensor sensor = thermalSettings.Sensor[i];
        string name;
        switch (sensor.Target) {
          case NvThermalTarget.BOARD: name = "GPU Board"; break;
          case NvThermalTarget.GPU: name = "GPU Core"; break;
          case NvThermalTarget.MEMORY: name = "GPU Memory"; break;
          case NvThermalTarget.POWER_SUPPLY: name = "GPU Power Supply"; break;
          case NvThermalTarget.UNKNOWN: name = "GPU Unknown"; break;
          default: name = "GPU"; break;
        }
        temperatures[i] = new Sensor(name, i, SensorType.Temperature, this,
          new ParameterDescription[0], settings);
        ActivateSensor(temperatures[i]);
      }

      fan = new Sensor("GPU", 0, SensorType.Fan, this, settings);

      clocks = new Sensor[3];
      clocks[0] = new Sensor("GPU Core", 0, SensorType.Clock, this, settings);
      clocks[1] = new Sensor("GPU Memory", 1, SensorType.Clock, this, settings);
      clocks[2] = new Sensor("GPU Video Engine", 2, SensorType.Clock, this, settings);
      // The video engine clock is activated once a reading proves it exists.
      ActivateSensor(clocks[0]);
      ActivateSensor(clocks[1]);

      loads = new Sensor[4];
      loads[0] = new Sensor("GPU Core", 0, SensorType.Load, this, settings);
      loads[1] = new Sensor("GPU Frame Buffer", 1, SensorType.Load, this, settings);
      loads[2] = new Sensor("GPU Video Engine", 2, SensorType.Load, this, settings);
      loads[3] = new Sensor("GPU Bus Interface", 3, SensorType.Load, this, settings);
      memoryLoad = new Sensor("GPU Memory", 4, SensorType.Load, this, settings);
      memoryFree = new Sensor("GPU Memory Free", 1, SensorType.SmallData, this, settings);
      memoryUsed = new Sensor("GPU Memory Used", 2, SensorType.SmallData, this, settings);
      memoryAvail = new Sensor("GPU Memory Total", 3, SensorType.SmallData, this, settings);
      control = new Sensor("GPU Fan", 0, SensorType.Control, this, settings);

      // Fan control. GetCoolerSettings/SetCoolerLevels is the pre-Turing
      // interface and returns NOT_SUPPORTED on current GPUs, so fan control
      // silently disappeared on them; the client fan cooler interface is the
      // replacement.
      NvGPUCoolerSettings coolerSettings = GetCoolerSettings();
      NvFanCoolersStatus coolersStatus = GetFanCoolersStatus();
      hasLegacyCoolers = coolerSettings.Count > 0;
      if (coolerSettings.Count > 0) {
        fanControl = new Control(control, settings,
          coolerSettings.Cooler[0].DefaultMin,
          coolerSettings.Cooler[0].DefaultMax, verified: true);
      } else if (coolersStatus.Count > 0 &&
        NVAPI.NvAPI_GPU_ClientFanCoolersGetControl != null &&
        NVAPI.NvAPI_GPU_ClientFanCoolersSetControl != null) {
        useClientFanCoolers = true;
        fanControl = new Control(control, settings,
          coolersStatus.Items[0].CurrentMinLevel,
          coolersStatus.Items[0].CurrentMaxLevel, verified: true);
      }
      if (fanControl != null) {
        fanControl.ControlModeChanged += ControlModeChanged;
        fanControl.SoftwareControlValueChanged += SoftwareControlValueChanged;
        // Only re-apply a manual level chosen in an earlier session. Default
        // means hands off: forcing automatic mode at every start would fight
        // any other utility that manages the fans.
        if (fanControl.ControlMode == ControlMode.Software)
          ControlModeChanged(fanControl);
        control.Control = fanControl;
      }

      if (NVML.IsInitialized) {
        if (NVAPI.NvAPI_GPU_GetBusId != null && 
            NVAPI.NvAPI_GPU_GetBusId(handle, out uint busId) == NvStatus.OK) {
          if (NVML.NvmlDeviceGetHandleByPciBusId != null && 
            NVML.NvmlDeviceGetHandleByPciBusId(
            "0000:" + busId.ToString("X2") + ":00.0", out var result)
            == NVML.NvmlReturn.Success) 
          {
            device = result;
            power = new Sensor("GPU Power", 0, SensorType.Power, this, settings);
            pcieThroughputRx = new Sensor("GPU PCIE Rx", 0, 
              SensorType.Throughput, this, settings);
            pcieThroughputTx = new Sensor("GPU PCIE Tx", 1, 
              SensorType.Throughput, this, settings);
            powerLimit = new Sensor("GPU Power Limit", 1, SensorType.Power, this,
              settings);
            limits = new Sensor[limitKinds.Length];
            for (int i = 0; i < limits.Length; i++)
              limits[i] = new Sensor(limitKinds[i].Name, i, SensorType.Limit, this,
                settings);
          }
        }
      }

      if (d3dAdapters != null && NVAPI.NvAPI_GPU_GetBusId != null &&
        NVAPI.NvAPI_GPU_GetBusId(handle, out uint d3dBusId) == NvStatus.OK)
      {
        D3DAdapter adapter = D3DDisplayDevice.Find(d3dAdapters, 0x10DE, (int)d3dBusId);
        if (adapter != null)
          d3dEngines = new D3DGpuEngines(this, adapter, settings, ActivateSensor,
            10, 10, false, false);
      }

      Update();
    }

    private static string GetName(NvPhysicalGpuHandle handle) {
      string gpuName;
      if (NVAPI.NvAPI_GPU_GetFullName(handle, out gpuName) == NvStatus.OK) {
        string name = gpuName.Trim();
        return name.StartsWith("NVIDIA", StringComparison.OrdinalIgnoreCase)
          ? name : "NVIDIA " + name;
      } else {
        return "NVIDIA";
      }
    }

    public override HardwareType HardwareType {
      get { return HardwareType.GpuNvidia; }
    }

    private NvGPUThermalSettings GetThermalSettings() {
      NvGPUThermalSettings settings = new NvGPUThermalSettings();
      settings.Version = NVAPI.GPU_THERMAL_SETTINGS_VER;
      settings.Count = NVAPI.MAX_THERMAL_SENSORS_PER_GPU;
      settings.Sensor = new NvSensor[NVAPI.MAX_THERMAL_SENSORS_PER_GPU];
      if (!(NVAPI.NvAPI_GPU_GetThermalSettings != null &&
        NVAPI.NvAPI_GPU_GetThermalSettings(handle, (int)NvThermalTarget.ALL,
          ref settings) == NvStatus.OK)) 
      {
        settings.Count = 0;
      }       
      return settings;    
    }

    private NvGPUCoolerSettings GetCoolerSettings() {
      NvGPUCoolerSettings settings = new NvGPUCoolerSettings();
      settings.Version = NVAPI.GPU_COOLER_SETTINGS_VER;
      settings.Cooler = new NvCooler[NVAPI.MAX_COOLER_PER_GPU];
      if (!(NVAPI.NvAPI_GPU_GetCoolerSettings != null &&
        NVAPI.NvAPI_GPU_GetCoolerSettings(handle, 0, 
          ref settings) == NvStatus.OK)) 
      {
        settings.Count = 0;
      }
      return settings;  
    }

    private NvFanCoolersStatus GetFanCoolersStatus() {
      var coolers = new NvFanCoolersStatus();
      coolers.Version = NVAPI.GPU_FAN_COOLERS_STATUS_VER;
      coolers.Items =
        new NvFanCoolersStatusItem[NVAPI.MAX_FAN_COOLERS_STATUS_ITEMS];

      if (!(NVAPI.NvAPI_GPU_ClientFanCoolersGetStatus != null &&
         NVAPI.NvAPI_GPU_ClientFanCoolersGetStatus(handle, ref coolers) 
         == NvStatus.OK)) 
      {
        coolers.Count = 0;
      }
      return coolers;
    }

    /// <summary>
    /// Current GPU clocks. Prefers the documented GetAllClockFrequencies; the
    /// undocumented GetAllClocks remains only as a fallback for old drivers.
    /// Its third reading, labelled "GPU Shader", came from undocumented array
    /// offsets and reads 0 on current GPUs, so the third sensor now reports the
    /// video engine clock instead.
    /// </summary>
    private void UpdateClocks() {
      if (nvmlClocks && device.HasValue && NVML.NvmlDeviceGetClockInfo != null) {
        try {
          if (NVML.NvmlDeviceGetClockInfo(device.Value, NVML.NvmlClockType.Graphics,
              out uint core) == NVML.NvmlReturn.Success &&
            NVML.NvmlDeviceGetClockInfo(device.Value, NVML.NvmlClockType.Memory,
              out uint memory) == NVML.NvmlReturn.Success) {
            clocks[0].Value = core;
            clocks[1].Value = memory;
            if (NVML.NvmlDeviceGetClockInfo(device.Value, NVML.NvmlClockType.Video,
              out uint video) == NVML.NvmlReturn.Success) {
              clocks[2].Value = video;
              ActivateSensor(clocks[2]);
            } else {
              clocks[2].Value = null;
            }
            return;
          }
        } catch (Exception) {
          // A driver without the export.
        }
        nvmlClocks = false;
      }

      if (TryGetClockFrequencies(out NvClockFrequencies frequencies)) {
        SetClock(clocks[0], frequencies, NvPublicClock.Graphics);
        SetClock(clocks[1], frequencies, NvPublicClock.Memory);
        if (SetClock(clocks[2], frequencies, NvPublicClock.Video))
          ActivateSensor(clocks[2]);
        return;
      }

      uint[] values = GetClocks();
      if (values != null) {
        clocks[1].Value = 0.001f * values[8];
        clocks[0].Value = values[30] != 0
          ? 0.0005f * values[30] : 0.001f * values[0];
      }
    }

    private static bool SetClock(Sensor sensor, NvClockFrequencies frequencies,
      NvPublicClock clock) {
      NvClockFrequencyEntry entry = frequencies.Entries[(int)clock];
      if (!entry.IsPresent) {
        sensor.Value = null;
        return false;
      }
      sensor.Value = 0.001f * entry.Frequency;   // kHz to MHz
      return true;
    }

    private bool TryGetClockFrequencies(out NvClockFrequencies frequencies) {
      frequencies = new NvClockFrequencies();
      if (NVAPI.NvAPI_GPU_GetAllClockFrequencies == null)
        return false;
      foreach (uint version in new[] { NVAPI.GPU_CLOCK_FREQUENCIES_VER3,
        NVAPI.GPU_CLOCK_FREQUENCIES_VER2 }) {
        frequencies.Version = version;
        frequencies.ClockType = (uint)NvClockType.Current;
        frequencies.Entries = new NvClockFrequencyEntry[NVAPI.MAX_PUBLIC_CLOCKS];
        if (NVAPI.NvAPI_GPU_GetAllClockFrequencies(handle, ref frequencies)
          == NvStatus.OK)
          return true;
      }
      return false;
    }
    private uint[] GetClocks() {
      NvClocks allClocks = new NvClocks();
      allClocks.Version = NVAPI.GPU_CLOCKS_VER;
      allClocks.Clock = new uint[NVAPI.MAX_CLOCKS_PER_GPU];
      if (NVAPI.NvAPI_GPU_GetAllClocks != null &&
        NVAPI.NvAPI_GPU_GetAllClocks(handle, ref allClocks) == NvStatus.OK) {
        return allClocks.Clock;
      }
      return null;
    }

    /// <summary>Zeroes the query buffer and writes the version (and count) a query expects.</summary>
    private IntPtr PrepareQuery(int size, uint version, int count = -1, int countOffset = 4) {
      Marshal.Copy(Zeroes, 0, queryBuffer, size);
      Marshal.WriteInt32(queryBuffer, 0, (int)version);
      if (count >= 0)
        Marshal.WriteInt32(queryBuffer, countOffset, count);
      return queryBuffer;
    }

    private void UpdateTemperatures() {
      if (NVAPI.NvAPI_GPU_GetThermalSettingsRaw == null) {
        NvGPUThermalSettings settings = GetThermalSettings();
        foreach (Sensor sensor in temperatures)
          sensor.Value = sensor.Index < settings.Count
            ? settings.Sensor[sensor.Index].CurrentTemp : (float?)null;
        return;
      }
      IntPtr data = PrepareQuery(ThermalSize, NVAPI.GPU_THERMAL_SETTINGS_VER,
        NVAPI.MAX_THERMAL_SENSORS_PER_GPU);
      // A failed query (the driver restarting or being updated) is no
      // reading. It used to read as 0 °C, which a fan curve following this
      // sensor took for a cold card and answered with its lowest speed; with
      // no reading the curve's fail-safe hands the fan back to the card.
      if (NVAPI.NvAPI_GPU_GetThermalSettingsRaw(handle, (int)NvThermalTarget.ALL, data)
        != NvStatus.OK) {
        foreach (Sensor sensor in temperatures)
          sensor.Value = null;
        return;
      }
      foreach (Sensor sensor in temperatures)
        sensor.Value = (uint)Marshal.ReadInt32(queryBuffer,
          ThermalSensors + sensor.Index * SensorSize + SensorCurrentTemp);
    }

    private bool UpdateLoadsRaw() {
      if (NVAPI.NvAPI_GPU_GetDynamicPstatesInfoExRaw == null)
        return false;
      IntPtr data = PrepareQuery(PstatesSize, NVAPI.GPU_DYNAMIC_PSTATES_INFO_EX_VER);
      if (NVAPI.NvAPI_GPU_GetDynamicPstatesInfoExRaw(handle, data) != NvStatus.OK)
        return false;
      for (int i = 0; i < loads.Length; i++) {
        int domain = PstatesDomains + i * DomainSize;
        if (Marshal.ReadInt32(data, domain + DomainPresent) != 0) {
          loads[i].Value = Marshal.ReadInt32(data, domain + DomainPercentage);
          ActivateSensor(loads[i]);
        }
      }
      return true;
    }

    /// <summary>Count, and level and speed of the first cooler, or a count of 0.</summary>
    private int ReadFanCoolers(out uint level, out uint rpm) {
      level = rpm = 0;
      if (NVAPI.NvAPI_GPU_ClientFanCoolersGetStatusRaw == null) {
        NvFanCoolersStatus status = GetFanCoolersStatus();
        if (status.Count > 0) {
          level = status.Items[0].CurrentLevel;
          rpm = status.Items[0].CurrentRpm;
        }
        return (int)status.Count;
      }
      IntPtr data = PrepareQuery(CoolersSize, NVAPI.GPU_FAN_COOLERS_STATUS_VER);
      if (NVAPI.NvAPI_GPU_ClientFanCoolersGetStatusRaw(handle, data) != NvStatus.OK)
        return 0;
      int count = Marshal.ReadInt32(data, CoolersCount);
      if (count > 0) {
        level = (uint)Marshal.ReadInt32(data, CoolersItems + ItemLevel);
        rpm = (uint)Marshal.ReadInt32(data, CoolersItems + ItemRpm);
      }
      return count;
    }

    public override void Update() {
      UpdateTemperatures();

      bool tachReadingOk = false;
      if (NVAPI.NvAPI_GPU_GetTachReading != null && 
        NVAPI.NvAPI_GPU_GetTachReading(handle, out int fanValue) == NvStatus.OK)
      {
        fan.Value = fanValue;
        ActivateSensor(fan);
        tachReadingOk = true;
      }

      UpdateClocks();

      if (UpdateLoadsRaw()) {
        // Read through the native buffer.
      } else {
        var info = new NvDynamicPstatesInfo();
        info.Version = NVAPI.GPU_DYNAMIC_PSTATES_INFO_VER;
        info.UtilizationDomains = 
          new NvUtilizationDomain[NVAPI.NVAPI_MAX_GPU_UTILIZATIONS];
        if (NVAPI.NvAPI_GPU_GetDynamicPstatesInfo != null &&
          NVAPI.NvAPI_GPU_GetDynamicPstatesInfo(handle, ref info) == NvStatus.OK) {
          for (int i = 0; i < loads.Length; i++) {
            if (info.UtilizationDomains[i].Present) {
              loads[i].Value = info.UtilizationDomains[i].Percentage;
              ActivateSensor(loads[i]);
            }
          }
        }
      }

      var coolerSettingsOk = false;
      // The legacy cooler interface is asked every second only when it
      // answered at start: elsewhere (current GPUs, laptops, fanless cards)
      // it never does, and each call allocated its marshalling arrays.
      if (hasLegacyCoolers) {
        var coolerSettings = GetCoolerSettings();
        if (coolerSettings.Count > 0) {
          control.Value = coolerSettings.Cooler[0].CurrentLevel;
          ActivateSensor(control);
          coolerSettingsOk = true;
        }
      }

      if (!tachReadingOk || !coolerSettingsOk) {
        if (ReadFanCoolers(out uint coolerLevel, out uint coolerRpm) > 0) {
          if (!coolerSettingsOk) {
            control.Value = coolerLevel;
            ActivateSensor(control);
            coolerSettingsOk = true;
          }
          if (!tachReadingOk) {
            fan.Value = coolerRpm;
            ActivateSensor(fan);
            tachReadingOk = true;
          }
        }
      }

      if (NVAPI.NvAPI_GetDisplayDriverMemoryInfoRaw != null && displayHandle.HasValue &&
        NVAPI.NvAPI_GetDisplayDriverMemoryInfoRaw(displayHandle.Value,
          PrepareQuery(MemorySize, NVAPI.DISPLAY_DRIVER_MEMORY_INFO_VER)) == NvStatus.OK) {
        uint totalMemory = (uint)Marshal.ReadInt32(queryBuffer, MemoryValues);
        uint freeMemory = (uint)Marshal.ReadInt32(queryBuffer, MemoryValues + 4 * 4);
        // (Unsigned: free above total would wrap around to four million MB.)
        float usedMemory = freeMemory < totalMemory ? totalMemory - freeMemory : 0;
        memoryFree.Value = (float)freeMemory/ 1024;
        memoryAvail.Value = (float)totalMemory/ 1024;
        memoryUsed.Value = usedMemory/ 1024;
        memoryLoad.Value = totalMemory > 0 ? 100f * usedMemory / totalMemory : (float?)null;
        ActivateSensor(memoryAvail);
        ActivateSensor(memoryUsed);
        ActivateSensor(memoryFree);
        ActivateSensor(memoryLoad);
      }

      if (power != null) {
        if (NVML.NvmlDeviceGetPowerUsage(device.Value, out int powerValue) 
          == NVML.NvmlReturn.Success) 
        {
          power.Value = powerValue * 0.001f;
          ActivateSensor(power);
        } else {
          // No reading rather than the last one: the energy totals add up
          // whatever this sensor shows.
          power.Value = null;
        }
      }

      UpdatePowerLimit();
      UpdateLimits();

      UpdatePcieThroughput();

      d3dEngines?.Update();
    }

    private void UpdatePcieThroughput() {
      if (pcieThroughputRx == null)
        return;
      float rx = pcieRx, tx = pcieTx;
      if (!float.IsNaN(rx)) {
        pcieThroughputRx.Value = rx;
        ActivateSensor(pcieThroughputRx);
      }
      if (!float.IsNaN(tx)) {
        pcieThroughputTx.Value = tx;
        ActivateSensor(pcieThroughputTx);
      }
      // NVML samples PCIe traffic for about 20 ms, so it runs on the thread
      // pool; queuing this object instead of a delegate allocates nothing.
      if (!closing && pcieIdle.IsSet) {
        pcieIdle.Reset();
        ThreadPool.UnsafeQueueUserWorkItem(this, false);
      }
    }

    void IThreadPoolWorkItem.Execute() {
      try {
        SamplePcieThroughput();
      } finally {
        pcieIdle.Set();
      }
    }

    private void SamplePcieThroughput() {
      try {
        if (!closing && NVML.NvmlDeviceGetPcieThroughput(device.Value,
          NVML.NvmlPcieUtilCounter.RxBytes, out uint rx) == NVML.NvmlReturn.Success)
          pcieRx = rx * (1.0f / 0x400);
        if (!closing && NVML.NvmlDeviceGetPcieThroughput(device.Value,
          NVML.NvmlPcieUtilCounter.TxBytes, out uint tx) == NVML.NvmlReturn.Success)
          pcieTx = tx * (1.0f / 0x400);
      } catch (Exception) {
        // A driver without the call; the sensors just stay empty.
      }
    }

    public override string GetReport() {
      StringBuilder r = new StringBuilder();

      r.AppendLine("Nvidia GPU");
      r.AppendLine();

      r.AppendFormat("Name: {0}{1}", name, Environment.NewLine);
      r.AppendFormat("Index: {0}{1}", adapterIndex, Environment.NewLine);

      if (displayHandle.HasValue && NVAPI.NvAPI_GetDisplayDriverVersion != null) {
        NvDisplayDriverVersion driverVersion = new NvDisplayDriverVersion();
        driverVersion.Version = NVAPI.DISPLAY_DRIVER_VERSION_VER;
        if (NVAPI.NvAPI_GetDisplayDriverVersion(displayHandle.Value,
          ref driverVersion) == NvStatus.OK) {
          r.Append("Driver Version: ");
          r.Append(driverVersion.DriverVersion / 100);
          r.Append(".");
          r.Append((driverVersion.DriverVersion % 100).ToString("00",
            CultureInfo.InvariantCulture));
          r.AppendLine();
          r.Append("Driver Branch: ");
          r.AppendLine(driverVersion.BuildBranch);
        }
      }
      r.AppendLine();

      if (NVAPI.NvAPI_GPU_GetPCIIdentifiers != null) {
        uint deviceId, subSystemId, revisionId, extDeviceId;

        NvStatus status = NVAPI.NvAPI_GPU_GetPCIIdentifiers(handle, 
          out deviceId, out subSystemId, out revisionId, out extDeviceId);

        if (status == NvStatus.OK) {
          r.Append("DeviceID: 0x");
          r.AppendLine(deviceId.ToString("X", CultureInfo.InvariantCulture));
          r.Append("SubSystemID: 0x");
          r.AppendLine(subSystemId.ToString("X", CultureInfo.InvariantCulture));
          r.Append("RevisionID: 0x");
          r.AppendLine(revisionId.ToString("X", CultureInfo.InvariantCulture));
          r.Append("ExtDeviceID: 0x");
          r.AppendLine(extDeviceId.ToString("X", CultureInfo.InvariantCulture));
          r.AppendLine();
        }
      }

      if (NVAPI.NvAPI_GPU_GetThermalSettings != null) {
        NvGPUThermalSettings settings = new NvGPUThermalSettings();
        settings.Version = NVAPI.GPU_THERMAL_SETTINGS_VER;
        settings.Count = NVAPI.MAX_THERMAL_SENSORS_PER_GPU;
        settings.Sensor = new NvSensor[NVAPI.MAX_THERMAL_SENSORS_PER_GPU];

        NvStatus status = NVAPI.NvAPI_GPU_GetThermalSettings(handle,
          (int)NvThermalTarget.ALL, ref settings);

        r.AppendLine("Thermal Settings");
        r.AppendLine();
        if (status == NvStatus.OK) {
          for (int i = 0; i < settings.Count; i++) {
            r.AppendFormat(" Sensor[{0}].Controller: {1}{2}", i,
              settings.Sensor[i].Controller, Environment.NewLine);
            r.AppendFormat(" Sensor[{0}].DefaultMinTemp: {1}{2}", i,
              settings.Sensor[i].DefaultMinTemp, Environment.NewLine);
            r.AppendFormat(" Sensor[{0}].DefaultMaxTemp: {1}{2}", i,
              settings.Sensor[i].DefaultMaxTemp, Environment.NewLine);
            r.AppendFormat(" Sensor[{0}].CurrentTemp: {1}{2}", i,
              settings.Sensor[i].CurrentTemp, Environment.NewLine);
            r.AppendFormat(" Sensor[{0}].Target: {1}{2}", i,
              settings.Sensor[i].Target, Environment.NewLine);
          }
        } else {
          r.Append(" Status: ");
          r.AppendLine(status.ToString());
        }
        r.AppendLine();
      }

      if (NVAPI.NvAPI_GPU_GetAllClocks != null) {
        NvClocks allClocks = new NvClocks();
        allClocks.Version = NVAPI.GPU_CLOCKS_VER;
        allClocks.Clock = new uint[NVAPI.MAX_CLOCKS_PER_GPU];
        NvStatus status = NVAPI.NvAPI_GPU_GetAllClocks(handle, ref allClocks);

        r.AppendLine("Clocks");
        r.AppendLine();
        if (status == NvStatus.OK) {
          for (int i = 0; i < allClocks.Clock.Length; i++)
            if (allClocks.Clock[i] > 0) {
              r.AppendFormat(" Clock[{0}]: {1}{2}", i, allClocks.Clock[i],
                Environment.NewLine);
            }
        } else {
          r.Append(" Status: ");
          r.AppendLine(status.ToString());
        }
        r.AppendLine();
      }

      if (NVAPI.NvAPI_GPU_GetTachReading != null) {
        int tachValue;
        NvStatus status = NVAPI.NvAPI_GPU_GetTachReading(handle, out tachValue);

        r.AppendLine("Tachometer");
        r.AppendLine();
        if (status == NvStatus.OK) {
          r.AppendFormat(" Value: {0}{1}", tachValue, Environment.NewLine);
        } else {
          r.Append(" Status: ");
          r.AppendLine(status.ToString());
        }
        r.AppendLine();
      }

      if (NVAPI.NvAPI_GPU_GetDynamicPstatesInfoEx != null) {
        var info = new NvDynamicPstatesInfoEx();
        info.Version = NVAPI.GPU_DYNAMIC_PSTATES_INFO_EX_VER;
        info.UtilizationDomains = 
          new NvUtilizationDomainEx[NVAPI.NVAPI_MAX_GPU_UTILIZATIONS];
        var status = NVAPI.NvAPI_GPU_GetDynamicPstatesInfoEx(handle, ref info);

        r.AppendLine("Utilization Domains Ex");
        r.AppendLine();
        if (status == NvStatus.OK) {
          for (int i = 0; i < info.UtilizationDomains.Length; i++)
            if (info.UtilizationDomains[i].Present)
              r.AppendFormat(" Percentage[{0}]: {1}{2}", i,
                info.UtilizationDomains[i].Percentage, Environment.NewLine);
        } else {
          r.Append(" Status: ");
          r.AppendLine(status.ToString());
        }
        r.AppendLine();
      }

      if (NVAPI.NvAPI_GPU_GetDynamicPstatesInfo != null) {
        var info = new NvDynamicPstatesInfo();
        info.Version = NVAPI.GPU_DYNAMIC_PSTATES_INFO_VER;
        info.UtilizationDomains = 
          new NvUtilizationDomain[NVAPI.NVAPI_MAX_GPU_UTILIZATIONS];
        var status = NVAPI.NvAPI_GPU_GetDynamicPstatesInfo(handle, ref info);

        r.AppendLine("Utilization Domains");
        r.AppendLine();
        if (status == NvStatus.OK) {
          for (int i = 0; i < info.UtilizationDomains.Length; i++)
            if (info.UtilizationDomains[i].Present)
              r.AppendFormat(" Percentage[{0}]: {1}{2}", i,
                info.UtilizationDomains[i].Percentage, Environment.NewLine);
        } else {
          r.Append(" Status: ");
          r.AppendLine(status.ToString());
        }
        r.AppendLine();
      }

      if (NVAPI.NvAPI_GPU_GetCoolerSettings != null) {
        NvGPUCoolerSettings settings = new NvGPUCoolerSettings();
        settings.Version = NVAPI.GPU_COOLER_SETTINGS_VER;
        settings.Cooler = new NvCooler[NVAPI.MAX_COOLER_PER_GPU];
        NvStatus status =
          NVAPI.NvAPI_GPU_GetCoolerSettings(handle, 0, ref settings);

        r.AppendLine("Cooler Settings");
        r.AppendLine();
        if (status == NvStatus.OK) {
          for (int i = 0; i < settings.Count; i++) {
            r.AppendFormat(" Cooler[{0}].Type: {1}{2}", i,
              settings.Cooler[i].Type, Environment.NewLine);
            r.AppendFormat(" Cooler[{0}].Controller: {1}{2}", i,
              settings.Cooler[i].Controller, Environment.NewLine);
            r.AppendFormat(" Cooler[{0}].DefaultMin: {1}{2}", i,
              settings.Cooler[i].DefaultMin, Environment.NewLine);
            r.AppendFormat(" Cooler[{0}].DefaultMax: {1}{2}", i,
              settings.Cooler[i].DefaultMax, Environment.NewLine);
            r.AppendFormat(" Cooler[{0}].CurrentMin: {1}{2}", i,
              settings.Cooler[i].CurrentMin, Environment.NewLine);
            r.AppendFormat(" Cooler[{0}].CurrentMax: {1}{2}", i,
              settings.Cooler[i].CurrentMax, Environment.NewLine);
            r.AppendFormat(" Cooler[{0}].CurrentLevel: {1}{2}", i,
              settings.Cooler[i].CurrentLevel, Environment.NewLine);
            r.AppendFormat(" Cooler[{0}].DefaultPolicy: {1}{2}", i,
              settings.Cooler[i].DefaultPolicy, Environment.NewLine);
            r.AppendFormat(" Cooler[{0}].CurrentPolicy: {1}{2}", i,
              settings.Cooler[i].CurrentPolicy, Environment.NewLine);
            r.AppendFormat(" Cooler[{0}].Target: {1}{2}", i,
              settings.Cooler[i].Target, Environment.NewLine);
            r.AppendFormat(" Cooler[{0}].ControlType: {1}{2}", i,
              settings.Cooler[i].ControlType, Environment.NewLine);
            r.AppendFormat(" Cooler[{0}].Active: {1}{2}", i,
              settings.Cooler[i].Active, Environment.NewLine);
          }
        } else {
          r.Append(" Status: ");
          r.AppendLine(status.ToString());
        }
        r.AppendLine();
      }

      if (NVAPI.NvAPI_GetDisplayDriverMemoryInfo != null && 
        displayHandle.HasValue) 
      {
        NvDisplayDriverMemoryInfo memoryInfo = new NvDisplayDriverMemoryInfo();
        memoryInfo.Version = NVAPI.DISPLAY_DRIVER_MEMORY_INFO_VER;
        memoryInfo.Values = new uint[NVAPI.MAX_MEMORY_VALUES_PER_GPU];
        NvStatus status = NVAPI.NvAPI_GetDisplayDriverMemoryInfo(
          displayHandle.Value, ref memoryInfo);

        r.AppendLine("Memory Info");
        r.AppendLine();
        if (status == NvStatus.OK) {
          for (int i = 0; i < memoryInfo.Values.Length; i++)
            r.AppendFormat(" Value[{0}]: {1}{2}", i,
                memoryInfo.Values[i], Environment.NewLine);
        } else {
          r.Append(" Status: ");
          r.AppendLine(status.ToString());
        }
        r.AppendLine();
      }

      if (NVAPI.NvAPI_GPU_ClientFanCoolersGetStatus != null) {
        var coolers = new NvFanCoolersStatus();
        coolers.Version = NVAPI.GPU_FAN_COOLERS_STATUS_VER;
        coolers.Items =
          new NvFanCoolersStatusItem[NVAPI.MAX_FAN_COOLERS_STATUS_ITEMS];

        var status = NVAPI.NvAPI_GPU_ClientFanCoolersGetStatus(handle, ref coolers);

        r.AppendLine("Fan Coolers Status");
        r.AppendLine();
        if (status == NvStatus.OK) {
          for (int i = 0; i < coolers.Count; i++) {
            r.AppendFormat(" Items[{0}].Type: {1}{2}", i,
              coolers.Items[i].Type, Environment.NewLine);
            r.AppendFormat(" Items[{0}].CurrentRpm: {1}{2}", i,
              coolers.Items[i].CurrentRpm, Environment.NewLine);
            r.AppendFormat(" Items[{0}].CurrentMinLevel: {1}{2}", i,
              coolers.Items[i].CurrentMinLevel, Environment.NewLine);
            r.AppendFormat(" Items[{0}].CurrentMaxLevel: {1}{2}", i,
              coolers.Items[i].CurrentMaxLevel, Environment.NewLine);
            r.AppendFormat(" Items[{0}].CurrentLevel: {1}{2}", i,
              coolers.Items[i].CurrentLevel, Environment.NewLine);
          }
        } else {
          r.Append(" Status: ");
          r.AppendLine(status.ToString());
        }
        r.AppendLine();
      }

      return r.ToString();
    }

    private void UpdatePowerLimit() {
      if (powerLimit == null)
        return;
      try {
        if (NVML.NvmlDeviceGetEnforcedPowerLimit(device.Value, out uint milliwatts)
          == NVML.NvmlReturn.Success && milliwatts > 0) {
          powerLimit.Value = milliwatts * 0.001f;
          ActivateSensor(powerLimit);
        }
      } catch (Exception) {
        // Older drivers do not export it.
      }
    }

    /// <summary>What is holding the clocks back right now, from NVML.</summary>
    private void UpdateLimits() {
      if (limits == null || limitsUnsupported)
        return;
      ulong reasons = 0;
      bool read = false;
      foreach (NVML.nvmlDeviceGetClocksEventReasonsDelegate query in limitQueries) {
        if (query == null)
          continue;
        try {
          if (query(device.Value, out reasons) == NVML.NvmlReturn.Success) {
            read = true;
            break;
          }
        } catch (Exception) {
          // Not exported by this driver; try the older name.
        }
      }
      if (!read) {
        limitsUnsupported = true;
        return;
      }
      for (int i = 0; i < limits.Length; i++) {
        limits[i].Value = (reasons & limitKinds[i].Bits) != 0 ? 1 : 0;
        ActivateSensor(limits[i]);
      }
    }

    private void SoftwareControlValueChanged(IControl control) {
      if (control.ControlMode != ControlMode.Software)
        return;

      // Never command a level outside what the hardware reports as valid,
      // in particular never below the minimum, which could stop the fans.
      float level = Math.Max(control.MinSoftwareValue,
        Math.Min(control.MaxSoftwareValue, control.SoftwareValue));

      if (useClientFanCoolers) {
        if (!SetClientFanCoolers((uint)Math.Round(level),
          NvFanCoolersControlMode.Manual))
          return;
      } else if (NVAPI.NvAPI_GPU_SetCoolerLevels != null) {
        NvGPUCoolerLevels coolerLevels = new NvGPUCoolerLevels();
        coolerLevels.Version = NVAPI.GPU_COOLER_LEVELS_VER;
        coolerLevels.Levels = new NvLevel[NVAPI.MAX_COOLER_PER_GPU];
        coolerLevels.Levels[0].Level = (int)Math.Round(level);
        coolerLevels.Levels[0].Policy = 1;
        if (NVAPI.NvAPI_GPU_SetCoolerLevels(handle, 0, ref coolerLevels)
          != NvStatus.OK)
          return;
      } else {
        return;
      }
      wroteManualFanLevel = true;
    }

    private void ControlModeChanged(IControl control) {
      switch (control.ControlMode) {
        case ControlMode.Default:
          SetDefaultFanSpeed();
          break;
        case ControlMode.Software:
          SoftwareControlValueChanged(control);
          break;
      }
    }

    // ---- IFanRestorable: the fan watchdog and the start after a crash -------
    // The driver keeps a manual level after the process that set it is gone,
    // so a crash used to leave the fan there until the next reboot.

    FanSafety.FanRestoreRecord FanSafety.IFanRestorable.CaptureRestore(ISensor controlSensor) {
      return new FanSafety.FanRestoreRecord(controlSensor.Identifier.ToString(),
        FanSafety.FanRestoreKind.Nvidia, "", null);
    }

    FanSafety.FanRestoreResult FanSafety.IFanRestorable.Restore(ISensor controlSensor,
      FanSafety.FanRestoreRecord record, bool handBack)
    {
      if (record.Kind != FanSafety.FanRestoreKind.Nvidia)
        return FanSafety.FanRestoreResult.Mismatch;
      if (fanControl == null)
        return FanSafety.FanRestoreResult.Unsupported;
      if (!handBack)
        return FanSafety.FanRestoreResult.StateLoaded;
      SetDefaultFanSpeed();
      return FanSafety.FanRestoreResult.Restored;
    }

    /// <summary>Hands the fans back to automatic driver control.</summary>
    private void SetDefaultFanSpeed() {
      if (useClientFanCoolers) {
        SetClientFanCoolers(0, NvFanCoolersControlMode.Auto);
      } else if (NVAPI.NvAPI_GPU_SetCoolerLevels != null) {
        NvGPUCoolerLevels coolerLevels = new NvGPUCoolerLevels();
        coolerLevels.Version = NVAPI.GPU_COOLER_LEVELS_VER;
        coolerLevels.Levels = new NvLevel[NVAPI.MAX_COOLER_PER_GPU];
        coolerLevels.Levels[0].Policy = 0x20;
        NVAPI.NvAPI_GPU_SetCoolerLevels(handle, 0, ref coolerLevels);
      }
      wroteManualFanLevel = false;
    }

    /// <summary>
    /// Sets every cooler to one level and mode. The current state is read first
    /// so cooler ids and count come from the driver rather than being assumed.
    /// </summary>
    private bool SetClientFanCoolers(uint level, NvFanCoolersControlMode mode) {
      if (NVAPI.NvAPI_GPU_ClientFanCoolersGetControl == null ||
        NVAPI.NvAPI_GPU_ClientFanCoolersSetControl == null)
        return false;

      NvFanCoolersControl state = NVAPI.CreateFanCoolersControl();
      if (NVAPI.NvAPI_GPU_ClientFanCoolersGetControl(handle, ref state)
        != NvStatus.OK)
        return false;

      int count = (int)Math.Min(state.Count, (uint)state.Items.Length);
      for (int i = 0; i < count; i++) {
        state.Items[i].Level = level;
        state.Items[i].ControlMode = mode;
      }
      return NVAPI.NvAPI_GPU_ClientFanCoolersSetControl(handle, ref state)
        == NvStatus.OK;
    }

    public override void Close() {
      // NVML shuts down after this; let a sample in progress finish first.
      closing = true;
      pcieIdle.Wait(500);
      d3dEngines?.Close();
      IntPtr buffer = queryBuffer;
      queryBuffer = IntPtr.Zero;
      if (buffer != IntPtr.Zero)
        Marshal.FreeHGlobal(buffer);
      if (this.fanControl != null) {
        this.fanControl.ControlModeChanged -= ControlModeChanged;
        this.fanControl.SoftwareControlValueChanged -=
          SoftwareControlValueChanged;

        // Restore automatic control only if this session commanded a manual
        // level. The previous test (mode is not Undefined) also forced
        // automatic mode on exit for anyone who had merely picked Default,
        // overriding whatever other utility was managing the fans.
        if (wroteManualFanLevel)
          SetDefaultFanSpeed();
      }
      base.Close();
    }
  }
}
