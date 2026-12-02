/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using OpenHardwareMonitor.Hardware.Gpu;

namespace OpenHardwareMonitor.Hardware.ATI {
  internal sealed class ATIGPU : Hardware, FanSafety.IFanRestorable {

    private readonly int adapterIndex;
    private readonly int busNumber;
    private readonly int deviceNumber;
    private readonly Sensor temperatureCore;
    private readonly Sensor temperatureMemory;
    private readonly Sensor temperatureVrmCore;
    private readonly Sensor temperatureVrmMemory;
    private readonly Sensor temperatureVrmMemory0;
    private readonly Sensor temperatureVrmMemory1;
    private readonly Sensor temperatureLiquid;
    private readonly Sensor temperaturePlx;
    private readonly Sensor temperatureHotSpot;
    private readonly Sensor temperatureVrmSoc;
    private readonly Sensor powerCore;
    private readonly Sensor powerPpt;
    private readonly Sensor powerSocket;
    private readonly Sensor powerTotal;
    private readonly Sensor powerSoc;
    private readonly Sensor fan;
    private readonly Sensor coreClock;
    private readonly Sensor memoryClock;
    private readonly Sensor socClock;
    private readonly Sensor coreVoltage;
    private readonly Sensor memoryVoltage;
    private readonly Sensor socVoltage;
    private readonly Sensor coreLoad;
    private readonly Sensor memoryLoad;
    private readonly Sensor controlSensor;
    private readonly Sensor temperatureSoc;
    private readonly Sensor memoryUsed;
    private readonly Sensor memoryFree;
    private readonly Sensor memoryTotal;
    private readonly Control fanControl;
    private bool wroteManualFanLevel;

    private IntPtr context;
    private readonly int overdriveVersion;
    private readonly bool overdriveSupported;
    private readonly int familyId;

    // PMLog device logging (Vega and later): the driver writes the readings
    // into shared memory at pmLogAddress; supportedLogSensors lists them.
    private uint pmLogDevice;
    private IntPtr pmLogAddress;
    private readonly bool[] supportedLogSensors = new bool[ADL2.PMLogMaxSensors];
    // Reused buffer for ADL2_New_QueryPMLogData_Get (Overdrive 8).
    private IntPtr od8Buffer;
    private bool od8Valid;
    private bool pmLogFresh;
    private readonly bool hasVramUsage;

    private readonly D3DGpuEngines d3dEngines;

    public ATIGPU(string name, int adapterIndex, int busNumber,
      int deviceNumber, IntPtr context, ISettings settings,
      IReadOnlyList<D3DAdapter> d3dAdapters = null)
      : base(name, new Identifier("atigpu",
        adapterIndex.ToString(CultureInfo.InvariantCulture)), settings)
    {
      this.adapterIndex = adapterIndex;
      this.busNumber = busNumber;
      this.deviceNumber = deviceNumber;

      this.context = context;

      overdriveVersion = DetectOverdrive(out overdriveSupported);

      if (context != IntPtr.Zero && ADL2.Exists("ADL2_GcnAsicInfo_Get") &&
        ADL2.ADL2_GcnAsicInfo_Get(context, adapterIndex, out ADLGcnInfo gcn) ==
        ADLStatus.OK)
        familyId = gcn.ASICFamilyId;

      this.temperatureCore =
        new Sensor("GPU Core", 0, SensorType.Temperature, this, settings);
      this.temperatureMemory =
        new Sensor("GPU Memory", 1, SensorType.Temperature, this, settings);
      this.temperatureVrmCore =
        new Sensor("GPU VRM Core", 2, SensorType.Temperature, this, settings);
      this.temperatureVrmMemory =
        new Sensor("GPU VRM Memory", 3, SensorType.Temperature, this, settings);
      this.temperatureVrmMemory0 =
        new Sensor("GPU VRM Memory #1", 4, SensorType.Temperature, this, settings);
      this.temperatureVrmMemory1 =
        new Sensor("GPU VRM Memory #2", 5, SensorType.Temperature, this, settings);
      this.temperatureVrmSoc =
        new Sensor("GPU VRM SOC", 6, SensorType.Temperature, this, settings);
      this.temperatureLiquid =
        new Sensor("GPU Liquid", 7, SensorType.Temperature, this, settings);
      this.temperaturePlx =
        new Sensor("GPU PLX", 8, SensorType.Temperature, this, settings);
      this.temperatureHotSpot =
        new Sensor("GPU Hot Spot", 9, SensorType.Temperature, this, settings);

      this.powerTotal = new Sensor("GPU Total", 0, SensorType.Power, this, settings);
      this.powerCore = new Sensor("GPU Core", 1, SensorType.Power, this, settings);
      this.powerPpt = new Sensor("GPU PPT", 2, SensorType.Power, this, settings);
      this.powerSocket = new Sensor("GPU Socket", 3, SensorType.Power, this, settings);
      this.powerSoc = new Sensor("GPU SOC", 4, SensorType.Power, this, settings);

      this.fan = new Sensor("GPU Fan", 0, SensorType.Fan, this, settings);

      this.coreClock = new Sensor("GPU Core", 0, SensorType.Clock, this, settings);
      this.memoryClock = new Sensor("GPU Memory", 1, SensorType.Clock, this, settings);
      this.socClock = new Sensor("GPU SOC", 2, SensorType.Clock, this, settings);

      this.coreVoltage = new Sensor("GPU Core", 0, SensorType.Voltage, this, settings);
      this.memoryVoltage = new Sensor("GPU Memory", 1, SensorType.Voltage, this, settings);
      this.socVoltage = new Sensor("GPU SOC", 2, SensorType.Voltage, this, settings);

      this.coreLoad = new Sensor("GPU Core", 0, SensorType.Load, this, settings);
      this.memoryLoad = new Sensor("GPU Memory", 1, SensorType.Load, this, settings);

      this.controlSensor = new Sensor("GPU Fan", 0, SensorType.Control, this, settings);

      this.temperatureSoc =
        new Sensor("GPU SOC", 10, SensorType.Temperature, this, settings);
      this.memoryFree = new Sensor("GPU Memory Free", 1, SensorType.SmallData, this, settings);
      this.memoryUsed = new Sensor("GPU Memory Used", 2, SensorType.SmallData, this, settings);
      this.memoryTotal = new Sensor("GPU Memory Total", 3, SensorType.SmallData, this, settings);

      if (context != IntPtr.Zero) {
        if (ADL2.Exists("ADL2_Adapter_MemoryInfoX4_Get")) {
          IntPtr info = Marshal.AllocHGlobal(ADL2.MemoryInfoX4Size);
          try {
            if (ADL2.ADL2_Adapter_MemoryInfoX4_Get(context, adapterIndex, info) ==
              ADLStatus.OK)
            {
              long bytes = Marshal.ReadInt64(info);
              if (bytes > 0) {
                memoryTotal.Value = bytes / (1024f * 1024f);
                ActivateSensor(memoryTotal);
              }
            }
          } finally {
            Marshal.FreeHGlobal(info);
          }
        }
        hasVramUsage = ADL2.Exists("ADL2_Adapter_DedicatedVRAMUsage_Get");
        if (ADL2.Exists("ADL2_New_QueryPMLogData_Get"))
          od8Buffer = Marshal.AllocHGlobal(ADL2.PMLogDataOutputSize);
        if (AmdSensorData.UsePmLogForFamily(familyId))
          StartPmLog();
      }

      if (d3dAdapters != null) {
        D3DAdapter adapter = D3DDisplayDevice.Find(d3dAdapters, ADL.ATI_VENDOR_ID, busNumber);
        if (adapter != null)
          d3dEngines = new D3DGpuEngines(this, adapter, settings, ActivateSensor,
            10, 10, false, false);
      }

      ADLFanSpeedInfo afsi = new ADLFanSpeedInfo();
      if (ADL.ADL_Overdrive5_FanSpeedInfo_Get(adapterIndex, 0, ref afsi)
        != ADLStatus.OK)
      {
        afsi.MaxPercent = 100;
        afsi.MinPercent = 0;
      }

      this.fanControl = new Control(controlSensor, settings, afsi.MinPercent,
        afsi.MaxPercent, verified: false);
      this.fanControl.ControlModeChanged += ControlModeChanged;
      this.fanControl.SoftwareControlValueChanged +=
        SoftwareControlValueChanged;
      // Only re-apply a manual level chosen in an earlier session. Default
      // means hands off: forcing the driver's automatic mode at every start
      // would fight any other utility that manages the fan.
      if (fanControl.ControlMode == ControlMode.Software)
        ControlModeChanged(fanControl);
      this.controlSensor.Control = fanControl;
      Update();
    }

    /// <summary>
    /// The Overdrive version: from ADL(2)_Overdrive_Caps, else 6 when the
    /// Overdrive 6 capabilities answer, else 5 when activity reporting
    /// works; -1 when none does.
    /// </summary>
    private int DetectOverdrive(out bool supported) {
      supported = false;
      if (ADL.ADL_Overdrive_Caps(adapterIndex, out int isSupported, out _,
        out int version) == ADLStatus.OK)
      {
        supported = isSupported != 0;
        return version;
      }
      if (context == IntPtr.Zero)
        return -1;
      if (ADL2.Exists("ADL2_Overdrive_Caps") && ADL2.ADL2_Overdrive_Caps(context,
        adapterIndex, out isSupported, out _, out version) == ADLStatus.OK)
      {
        supported = isSupported != 0;
        return version;
      }
      if (ADL2.Exists("ADL2_Overdrive6_Capabilities_Get")) {
        // ADLOD6Capabilities: iCapabilities first, 44 bytes in all.
        IntPtr caps = Marshal.AllocHGlobal(64);
        try {
          Marshal.WriteInt32(caps, 0, 0);
          if (ADL2.ADL2_Overdrive6_Capabilities_Get(context, adapterIndex, caps) ==
            ADLStatus.OK && Marshal.ReadInt32(caps) > 0)
          {
            supported = true;
            return 6;
          }
        } finally {
          Marshal.FreeHGlobal(caps);
        }
      }
      try {
        if (ADL.ADL_Overdrive5_ODParameters_Get(adapterIndex,
          out ADLODParameters parameters) == ADLStatus.OK &&
          parameters.ActivityReportingSupported > 0)
        {
          supported = true;
          return 5;
        }
      } catch (EntryPointNotFoundException) {
      } catch (DllNotFoundException) {
      }
      return -1;
    }

    private void StartPmLog() {
      if (!ADL2.Exists("ADL2_Adapter_PMLog_Support_Get") ||
        !ADL2.Exists("ADL2_Device_PMLog_Device_Create") ||
        !ADL2.Exists("ADL2_Adapter_PMLog_Start"))
        return;
      IntPtr support = Marshal.AllocHGlobal(ADL2.PMLogSupportInfoSize);
      IntPtr start = Marshal.AllocHGlobal(ADL2.PMLogStartInputSize);
      // The output is a 64-byte ADLPMLogStartOutput, not just the pointer:
      // passing an 8-byte local let the driver write 56 bytes past it.
      IntPtr output = Marshal.AllocHGlobal(ADL2.PMLogStartOutputSize);
      try {
        for (int i = 0; i < ADL2.PMLogSupportInfoSize; i += 4)
          Marshal.WriteInt32(support, i, 0);
        for (int i = 0; i < ADL2.PMLogStartInputSize; i += 4)
          Marshal.WriteInt32(start, i, 0);
        for (int i = 0; i < ADL2.PMLogStartOutputSize; i += 4)
          Marshal.WriteInt32(output, i, 0);
        uint device = 0;
        if (ADL2.ADL2_Device_PMLog_Device_Create(context, adapterIndex, ref device) !=
          ADLStatus.OK || device == 0)
          return;
        pmLogDevice = device;
        if (ADL2.ADL2_Adapter_PMLog_Support_Get(context, adapterIndex, support) !=
          ADLStatus.OK)
          return;
        // Ask for every sensor the GPU supports, once a second.
        int count = 0;
        for (; count < ADL2.PMLogMaxSensors - 1; count++) {
          ushort id = (ushort)Marshal.ReadInt16(support, count * 2);
          if (id == (ushort)ADLPMLogSensor.MaxTypes)
            break;
          Marshal.WriteInt16(start, count * 2, (short)id);
          if (id < supportedLogSensors.Length)
            supportedLogSensors[id] = true;
        }
        Marshal.WriteInt16(start, count * 2, (short)ADLPMLogSensor.MaxTypes);
        Marshal.WriteInt32(start, ADL2.PMLogMaxSensors * 2, 1000);
        IntPtr address = IntPtr.Zero;
        if (ADL2.ADL2_Adapter_PMLog_Start(context, adapterIndex, start, output,
          pmLogDevice) == ADLStatus.OK)
          address = Marshal.ReadIntPtr(output);
        if (address != IntPtr.Zero)
          pmLogAddress = address;
        else
          Array.Clear(supportedLogSensors);
      } finally {
        Marshal.FreeHGlobal(output);
        Marshal.FreeHGlobal(start);
        Marshal.FreeHGlobal(support);
      }
    }

    private void SoftwareControlValueChanged(IControl control) {
      if (control.ControlMode == ControlMode.Software) {
        wroteManualFanLevel = true;
        ADLFanSpeedValue adlf = new ADLFanSpeedValue();
        adlf.SpeedType = ADL.ADL_DL_FANCTRL_SPEED_TYPE_PERCENT;
        adlf.Flags = ADL.ADL_DL_FANCTRL_FLAG_USER_DEFINED_SPEED;
        adlf.FanSpeed = (int)control.SoftwareValue;
        ADL.ADL_Overdrive5_FanSpeed_Set(adapterIndex, 0, ref adlf);
      }
    }

    private void ControlModeChanged(IControl control) {
      switch (control.ControlMode) {
        case ControlMode.Undefined:
          return;
        case ControlMode.Default:
          SetDefaultFanSpeed();
          break;
        case ControlMode.Software:
          SoftwareControlValueChanged(control);
          break;
        default:
          return;
      }
    }


    // ---- IFanRestorable: the fan watchdog and the start after a crash -------
    // The driver keeps a manual level after the process that set it is gone,
    // so a crash used to leave the fan there until the next reboot.

    FanSafety.FanRestoreRecord FanSafety.IFanRestorable.CaptureRestore(ISensor controlSensor) {
      return new FanSafety.FanRestoreRecord(controlSensor.Identifier.ToString(),
        FanSafety.FanRestoreKind.Amd, "", null);
    }

    FanSafety.FanRestoreResult FanSafety.IFanRestorable.Restore(ISensor controlSensor,
      FanSafety.FanRestoreRecord record, bool handBack)
    {
      if (record.Kind != FanSafety.FanRestoreKind.Amd)
        return FanSafety.FanRestoreResult.Mismatch;
      if (fanControl == null)
        return FanSafety.FanRestoreResult.Unsupported;
      if (!handBack)
        return FanSafety.FanRestoreResult.StateLoaded;
      SetDefaultFanSpeed();
      return FanSafety.FanRestoreResult.Restored;
    }

    private void SetDefaultFanSpeed() {
      ADL.ADL_Overdrive5_FanSpeedToDefault_Set(adapterIndex, 0);
    }

    public int BusNumber { get { return busNumber; } }

    public int DeviceNumber { get { return deviceNumber; } }


    public override HardwareType HardwareType {
      get { return HardwareType.GpuAti; }
    }

    private void GetODNTemperature(ADLODNTemperatureType type,
      Sensor sensor)
    {
      float? value = null;
      if (ADL.ADL2_OverdriveN_Temperature_Get(context, adapterIndex,
        type, out int temperature) == ADLStatus.OK)
        value = AmdSensorData.OverdriveNTemperature(type, temperature);
      sensor.Value = value;
      if (value.HasValue)
        ActivateSensor(sensor);
    }

    private void GetOD6Power(ADLODNCurrentPowerType type, Sensor sensor)
    {
      if (ADL.ADL2_Overdrive6_CurrentPower_Get(context, adapterIndex, type,
        out int power) == ADLStatus.OK)
      {
        sensor.Value = AmdSensorData.Overdrive6Power(power);
        ActivateSensor(sensor);
      } else {
        sensor.Value = null;
      }

    }

    public override string GetReport() {
      var r = new StringBuilder();

      r.AppendLine("AMD GPU");
      r.AppendLine();

      r.Append("AdapterIndex: ");
      r.AppendLine(adapterIndex.ToString(CultureInfo.InvariantCulture));
      r.AppendLine();

      r.AppendLine("Overdrive Caps");
      r.AppendLine();
      try {
        var status = ADL.ADL_Overdrive_Caps(adapterIndex,
          out int supported, out int enabled, out int version);
        r.Append(" Status: ");
        r.AppendLine(status.ToString());
        r.Append(" Supported: ");
        r.AppendLine(supported.ToString(CultureInfo.InvariantCulture));
        r.Append(" Enabled: ");
        r.AppendLine(enabled.ToString(CultureInfo.InvariantCulture));
        r.Append(" Version: ");
        r.AppendLine(version.ToString(CultureInfo.InvariantCulture));
      } catch (Exception e) {
        r.AppendLine(" Status: " + e.Message);
      }
      r.AppendLine();

      r.AppendLine("Overdrive5 Parameters");
      r.AppendLine();
      try {
        var status = ADL.ADL_Overdrive5_ODParameters_Get(
          adapterIndex, out var p);
        r.Append(" Status: ");
        r.AppendLine(status.ToString());
        r.AppendFormat(" NumberOfPerformanceLevels: {0}{1}",
          p.NumberOfPerformanceLevels, Environment.NewLine);
        r.AppendFormat(" ActivityReportingSupported: {0}{1}",
          p.ActivityReportingSupported, Environment.NewLine);
        r.AppendFormat(" DiscretePerformanceLevels: {0}{1}",
          p.DiscretePerformanceLevels, Environment.NewLine);
        r.AppendFormat(" EngineClock.Min: {0}{1}",
          p.EngineClock.Min, Environment.NewLine);
        r.AppendFormat(" EngineClock.Max: {0}{1}",
          p.EngineClock.Max, Environment.NewLine);
        r.AppendFormat(" EngineClock.Step: {0}{1}",
          p.EngineClock.Step, Environment.NewLine);
        r.AppendFormat(" MemoryClock.Min: {0}{1}",
          p.MemoryClock.Min, Environment.NewLine);
        r.AppendFormat(" MemoryClock.Max: {0}{1}",
          p.MemoryClock.Max, Environment.NewLine);
        r.AppendFormat(" MemoryClock.Step: {0}{1}",
          p.MemoryClock.Step, Environment.NewLine);
        r.AppendFormat(" Vddc.Min: {0}{1}",
          p.Vddc.Min, Environment.NewLine);
        r.AppendFormat(" Vddc.Max: {0}{1}",
          p.Vddc.Max, Environment.NewLine);
        r.AppendFormat(" Vddc.Step: {0}{1}",
          p.Vddc.Step, Environment.NewLine);
      } catch (Exception e) {
        r.AppendLine(" Status: " + e.Message);
      }
      r.AppendLine();

      r.AppendLine("Overdrive5 Temperature");
      r.AppendLine();
      try {
        var adlt = new ADLTemperature();
        var status = ADL.ADL_Overdrive5_Temperature_Get(adapterIndex, 0,
          ref adlt);
        r.Append(" Status: ");
        r.AppendLine(status.ToString());
        r.AppendFormat(" Value: {0}{1}",
          0.001f * adlt.Temperature, Environment.NewLine);
      } catch (Exception e) {
        r.AppendLine(" Status: " + e.Message);
      }
      r.AppendLine();

      r.AppendLine("Overdrive5 FanSpeed");
      r.AppendLine();
      try {
        var adlf = new ADLFanSpeedValue();
        adlf.SpeedType = ADL.ADL_DL_FANCTRL_SPEED_TYPE_RPM;
        var status = ADL.ADL_Overdrive5_FanSpeed_Get(adapterIndex, 0, ref adlf);
        r.Append(" Status RPM: ");
        r.AppendLine(status.ToString());
        r.AppendFormat(" Value RPM: {0}{1}",
          adlf.FanSpeed, Environment.NewLine);
        adlf.SpeedType = ADL.ADL_DL_FANCTRL_SPEED_TYPE_PERCENT;
        status = ADL.ADL_Overdrive5_FanSpeed_Get(adapterIndex, 0, ref adlf);
        r.Append(" Status Percent: ");
        r.AppendLine(status.ToString());
        r.AppendFormat(" Value Percent: {0}{1}",
          adlf.FanSpeed, Environment.NewLine);
      } catch (Exception e) {
        r.AppendLine(" Status: " + e.Message);
      }
      r.AppendLine();

      r.AppendLine("Overdrive5 CurrentActivity");
      r.AppendLine();
      try {
        var adlp = new ADLPMActivity();
        var status = ADL.ADL_Overdrive5_CurrentActivity_Get(adapterIndex,
          ref adlp);
        r.Append(" Status: ");
        r.AppendLine(status.ToString());
        r.AppendFormat(" EngineClock: {0}{1}",
          0.01f * adlp.EngineClock, Environment.NewLine);
        r.AppendFormat(" MemoryClock: {0}{1}",
          0.01f * adlp.MemoryClock, Environment.NewLine);
        r.AppendFormat(" Vddc: {0}{1}",
          0.001f * adlp.Vddc, Environment.NewLine);
        r.AppendFormat(" ActivityPercent: {0}{1}",
          adlp.ActivityPercent, Environment.NewLine);
        r.AppendFormat(" CurrentPerformanceLevel: {0}{1}",
          adlp.CurrentPerformanceLevel, Environment.NewLine);
        r.AppendFormat(" CurrentBusSpeed: {0}{1}",
          adlp.CurrentBusSpeed, Environment.NewLine);
        r.AppendFormat(" CurrentBusLanes: {0}{1}",
          adlp.CurrentBusLanes, Environment.NewLine);
        r.AppendFormat(" MaximumBusLanes: {0}{1}",
          adlp.MaximumBusLanes, Environment.NewLine);
      } catch (Exception e) {
        r.AppendLine(" Status: " + e.Message);
      }
      r.AppendLine();

      if (context != IntPtr.Zero) {
        r.AppendLine("Overdrive6 CurrentPower");
        r.AppendLine();
        try {
          for (int i = 0; i < 4; i++) {
            var pt = ((ADLODNCurrentPowerType)i).ToString();
            var status = ADL.ADL2_Overdrive6_CurrentPower_Get(
              context, adapterIndex, (ADLODNCurrentPowerType)i,
              out int power);
            if (status == ADLStatus.OK) {
              r.AppendFormat(" Power[{0}].Value: {1}{2}", pt,
                power * (1.0f / 0xFF), Environment.NewLine);
            } else {
              r.AppendFormat(" Power[{0}].Status: {1}{2}", pt,
                status.ToString(), Environment.NewLine);
            }
          }
        } catch (EntryPointNotFoundException) {
          r.AppendLine(" Status: Entry point not found");
        } catch (Exception e) {
          r.AppendLine(" Status: " + e.Message);
        }
        r.AppendLine();
      }

      if (context != IntPtr.Zero) {
        r.AppendLine("OverdriveN Temperature");
        r.AppendLine();
        try {
          for (int i = 1; i < 8; i++) {
            var tt = ((ADLODNTemperatureType)i).ToString();
            var status = ADL.ADL2_OverdriveN_Temperature_Get(
              context, adapterIndex, (ADLODNTemperatureType)i,
              out int temperature);
            if (status == ADLStatus.OK) {
              r.AppendFormat(" Temperature[{0}].Value: {1}{2}", tt,
                0.001f * temperature, Environment.NewLine);
            } else {
              r.AppendFormat(" Temperature[{0}].Status: {1}{2}", tt,
                status.ToString(), Environment.NewLine);
            }
          }
        } catch (EntryPointNotFoundException) {
          r.AppendLine(" Status: Entry point not found");
        } catch (Exception e) {
          r.AppendLine(" Status: " + e.Message);
        }
        r.AppendLine();
      }

      if (context != IntPtr.Zero) {
        r.AppendLine("OverdriveN Performance Status");
        r.AppendLine();
        try {
          var status = ADL.ADL2_OverdriveN_PerformanceStatus_Get(context,
            adapterIndex, out var ps);
          r.Append(" Status: ");
          r.AppendLine(status.ToString());
          r.AppendFormat(" CoreClock: {0}{1}",
            ps.CoreClock, Environment.NewLine);
          r.AppendFormat(" MemoryClock: {0}{1}",
            ps.MemoryClock, Environment.NewLine);
          r.AppendFormat(" DCEFClock: {0}{1}",
            ps.DCEFClock, Environment.NewLine);
          r.AppendFormat(" GFXClock: {0}{1}",
            ps.GFXClock, Environment.NewLine);
          r.AppendFormat(" UVDClock: {0}{1}",
            ps.UVDClock, Environment.NewLine);
          r.AppendFormat(" VCEClock: {0}{1}",
            ps.VCEClock, Environment.NewLine);
          r.AppendFormat(" GPUActivityPercent: {0}{1}",
            ps.GPUActivityPercent, Environment.NewLine);
          r.AppendFormat(" CurrentCorePerformanceLevel: {0}{1}",
            ps.CurrentCorePerformanceLevel, Environment.NewLine);
          r.AppendFormat(" CurrentMemoryPerformanceLevel: {0}{1}",
            ps.CurrentMemoryPerformanceLevel, Environment.NewLine);
          r.AppendFormat(" CurrentDCEFPerformanceLevel: {0}{1}",
            ps.CurrentDCEFPerformanceLevel, Environment.NewLine);
          r.AppendFormat(" CurrentGFXPerformanceLevel: {0}{1}",
            ps.CurrentGFXPerformanceLevel, Environment.NewLine);
          r.AppendFormat(" UVDPerformanceLevel: {0}{1}",
            ps.UVDPerformanceLevel, Environment.NewLine);
          r.AppendFormat(" VCEPerformanceLevel: {0}{1}",
            ps.VCEPerformanceLevel, Environment.NewLine);
          r.AppendFormat(" CurrentBusSpeed: {0}{1}",
            ps.CurrentBusSpeed, Environment.NewLine);
          r.AppendFormat(" CurrentBusLanes: {0}{1}",
            ps.CurrentBusLanes, Environment.NewLine);
          r.AppendFormat(" MaximumBusLanes: {0}{1}",
            ps.MaximumBusLanes, Environment.NewLine);
          r.AppendFormat(" VDDC: {0}{1}",
            ps.VDDC, Environment.NewLine);
          r.AppendFormat(" VDDCI: {0}{1}",
            ps.VDDCI, Environment.NewLine);
        } catch (EntryPointNotFoundException) {
          r.AppendLine(" Status: Entry point not found");
        } catch (Exception e) {
          r.AppendLine(" Status: " + e.Message);
        }
        r.AppendLine();
      }

      if (context != IntPtr.Zero) {
        r.AppendLine("Performance Metrics");
        r.AppendLine();
        try {
          var status = ADL.ADL2_New_QueryPMLogData_Get(context, adapterIndex,
            out var data);
          if (status == ADLStatus.OK) {
            for (int i = 0; i < data.Sensors.Length; i++) {
              if (data.Sensors[i].Supported) {
                var st = ((ADLSensorType)i).ToString();
                r.AppendFormat(" Sensor[{0}].Value: {1}{2}", st,
                  data.Sensors[i].Value, Environment.NewLine);
              }
            }
          } else {
            r.Append(" Status: ");
            r.AppendLine(status.ToString());
          }
        } catch (EntryPointNotFoundException) {
          r.AppendLine(" Status: Entry point not found");
        } catch (Exception e) {
          r.AppendLine(" Status: " + e.Message);
        }

        r.AppendLine();
      }

      return r.ToString();
    }

    /// <summary>
    /// A PMLog reading: from the device log when the sensor is in it and the
    /// log is live, else from the Overdrive 8 query. Unsupported sensors
    /// keep no value.
    /// </summary>
    private bool GetPMLog(ADLPMLogSensor type, Sensor sensor, float factor = 1.0f) {
      int i = (int)type;
      if (pmLogFresh && supportedLogSensors[i] &&
        AmdSensorData.TryGetLogValue(pmLogAddress, i, out uint logged))
      {
        sensor.Value = logged * factor;
        ActivateSensor(sensor);
        return true;
      }
      if (od8Valid && i < ADL2.PMLogMaxSensors &&
        Marshal.ReadInt32(od8Buffer, 4 + i * 8) != 0)
      {
        sensor.Value = Marshal.ReadInt32(od8Buffer, 8 + i * 8) * factor;
        ActivateSensor(sensor);
        return true;
      }
      sensor.Value = null;
      return false;
    }

    private const long PmLogStaleMilliseconds = 10000;
    private ulong pmLogStamp;
    private long pmLogStampTicks;

    private bool ReadPMLog() {
      pmLogFresh = false;
      od8Valid = false;
      if (pmLogAddress != IntPtr.Zero) {
        ulong updated = (ulong)Marshal.ReadInt64(pmLogAddress, ADL2.PMLogDataLastUpdated);
        uint rate = (uint)Marshal.ReadInt32(pmLogAddress, ADL2.PMLogDataSampleRate);
        pmLogFresh = AmdSensorData.IsLogFresh(updated, rate, DateTime.Now);
        // The stamp only has to be plausible to pass that check (within two
        // days: its clock is the driver's). A log the driver stopped writing
        // kept passing it, and its last temperatures with it. So the stamp
        // must also keep moving: unchanged for this long, the log is stale
        // and the direct query below (or no reading) takes over.
        long now = Environment.TickCount64;
        if (updated != pmLogStamp) {
          pmLogStamp = updated;
          pmLogStampTicks = now;
        } else if (now - pmLogStampTicks > Math.Max(PmLogStaleMilliseconds, 5L * rate)) {
          pmLogFresh = false;
        }
      }
      if (od8Buffer != IntPtr.Zero) {
        Marshal.WriteInt32(od8Buffer, 0, ADL2.PMLogDataOutputSize);
        od8Valid = ADL2.ADL2_New_QueryPMLogData_Get(context, adapterIndex, od8Buffer) ==
          ADLStatus.OK;
      }
      return pmLogFresh || od8Valid;
    }

    public override void Update() {
      d3dEngines?.Update();
      UpdateMemory();

      if (context != IntPtr.Zero && (overdriveVersion >= 8 || !overdriveSupported) &&
        ReadPMLog())
      {
        if (!GetPMLog(ADLPMLogSensor.TemperatureEdge, temperatureCore))
          GetPMLog(ADLPMLogSensor.TemperatureGfx, temperatureCore);
        GetPMLog(ADLPMLogSensor.TemperatureMemory, temperatureMemory);
        GetPMLog(ADLPMLogSensor.TemperatureVrVddc, temperatureVrmCore);
        GetPMLog(ADLPMLogSensor.TemperatureVrMvdd, temperatureVrmMemory);
        GetPMLog(ADLPMLogSensor.TemperatureVrMvdd0, temperatureVrmMemory0);
        GetPMLog(ADLPMLogSensor.TemperatureVrMvdd1, temperatureVrmMemory1);
        GetPMLog(ADLPMLogSensor.TemperatureVrSoc, temperatureVrmSoc);
        GetPMLog(ADLPMLogSensor.TemperatureLiquid, temperatureLiquid);
        GetPMLog(ADLPMLogSensor.TemperaturePlx, temperaturePlx);
        GetPMLog(ADLPMLogSensor.TemperatureHotSpot, temperatureHotSpot);
        GetPMLog(ADLPMLogSensor.TemperatureSoc, temperatureSoc);
        GetPMLog(ADLPMLogSensor.GfxPower, powerCore);
        ADLPMLogSensor total = AmdSensorData.TotalPowerSensor(familyId);
        if (!GetPMLog(total, powerTotal))
          GetPMLog(total == ADLPMLogSensor.BoardPower ? ADLPMLogSensor.AsicPower :
            ADLPMLogSensor.BoardPower, powerTotal);
        GetPMLog(ADLPMLogSensor.SocPower, powerSoc);
        GetPMLog(ADLPMLogSensor.FanRpm, fan);
        GetPMLog(ADLPMLogSensor.ClockGfx, coreClock);
        GetPMLog(ADLPMLogSensor.ClockMemory, memoryClock);
        GetPMLog(ADLPMLogSensor.ClockSoc, socClock);
        GetPMLog(ADLPMLogSensor.GfxVoltage, coreVoltage, 0.001f);
        GetPMLog(ADLPMLogSensor.MemoryVoltage, memoryVoltage, 0.001f);
        GetPMLog(ADLPMLogSensor.SocVoltage, socVoltage, 0.001f);
        GetPMLog(ADLPMLogSensor.ActivityGfx, coreLoad);
        GetPMLog(ADLPMLogSensor.ActivityMemory, memoryLoad);
        GetPMLog(ADLPMLogSensor.FanPercentage, controlSensor);
      } else {
        if (context != IntPtr.Zero && overdriveVersion >= 7) {
          GetODNTemperature(ADLODNTemperatureType.CORE, temperatureCore);
          GetODNTemperature(ADLODNTemperatureType.MEMORY, temperatureMemory);
          GetODNTemperature(ADLODNTemperatureType.VRM_CORE, temperatureVrmCore);
          GetODNTemperature(ADLODNTemperatureType.VRM_MEMORY, temperatureVrmMemory);
          GetODNTemperature(ADLODNTemperatureType.LIQUID, temperatureLiquid);
          GetODNTemperature(ADLODNTemperatureType.PLX, temperaturePlx);
          GetODNTemperature(ADLODNTemperatureType.HOTSPOT, temperatureHotSpot);
        } else {
          ADLTemperature adlt = new ADLTemperature();
          if (ADL.ADL_Overdrive5_Temperature_Get(adapterIndex, 0, ref adlt)
            == ADLStatus.OK)
          {
            temperatureCore.Value = 0.001f * adlt.Temperature;
            ActivateSensor(temperatureCore);
          } else {
            temperatureCore.Value = null;
          }
        }

        if (context != IntPtr.Zero && overdriveVersion >= 6) {
          GetOD6Power(ADLODNCurrentPowerType.TOTAL_POWER, powerTotal);
          GetOD6Power(ADLODNCurrentPowerType.CHIP_POWER, powerCore);
          GetOD6Power(ADLODNCurrentPowerType.PPT_POWER, powerPpt);
          GetOD6Power(ADLODNCurrentPowerType.SOCKET_POWER, powerSocket);
        }

        ADLFanSpeedValue adlf = new ADLFanSpeedValue();
        adlf.SpeedType = ADL.ADL_DL_FANCTRL_SPEED_TYPE_RPM;
        if (ADL.ADL_Overdrive5_FanSpeed_Get(adapterIndex, 0, ref adlf)
          == ADLStatus.OK)
        {
          fan.Value = adlf.FanSpeed;
          ActivateSensor(fan);
        } else {
          fan.Value = null;
        }

        adlf = new ADLFanSpeedValue();
        adlf.SpeedType = ADL.ADL_DL_FANCTRL_SPEED_TYPE_PERCENT;
        if (ADL.ADL_Overdrive5_FanSpeed_Get(adapterIndex, 0, ref adlf)
          == ADLStatus.OK)
        {
          controlSensor.Value = adlf.FanSpeed;
          ActivateSensor(controlSensor);
        } else {
          controlSensor.Value = null;
        }

        ADLPMActivity adlp = new ADLPMActivity();
        if (ADL.ADL_Overdrive5_CurrentActivity_Get(adapterIndex, ref adlp)
          == ADLStatus.OK)
        {
          if (adlp.EngineClock > 0) {
            coreClock.Value = 0.01f * adlp.EngineClock;
            ActivateSensor(coreClock);
          } else {
            coreClock.Value = null;
          }

          if (adlp.MemoryClock > 0) {
            memoryClock.Value = 0.01f * adlp.MemoryClock;
            ActivateSensor(memoryClock);
          } else {
            memoryClock.Value = null;
          }

          if (adlp.Vddc > 0) {
            coreVoltage.Value = 0.001f * adlp.Vddc;
            ActivateSensor(coreVoltage);
          } else {
            coreVoltage.Value = null;
          }

          if (adlp.ActivityPercent >= 0 && adlp.ActivityPercent <= 100) {
            coreLoad.Value = adlp.ActivityPercent;
            ActivateSensor(coreLoad);
          } else {
            coreLoad.Value = null;
          }
        } else {
          coreClock.Value = null;
          memoryClock.Value = null;
          coreVoltage.Value = null;
          coreLoad.Value = null;
        }
      }
    }

    private void UpdateMemory() {
      if (!hasVramUsage)
        return;
      if (ADL2.ADL2_Adapter_DedicatedVRAMUsage_Get(context, adapterIndex,
        out int usedMB) == ADLStatus.OK && usedMB >= 0)
      {
        memoryUsed.Value = usedMB;
        ActivateSensor(memoryUsed);
        if (memoryTotal.Value > 0) {
          memoryFree.Value = Math.Max(0, memoryTotal.Value.Value - usedMB);
          ActivateSensor(memoryFree);
        }
      } else {
        memoryUsed.Value = null;
        memoryFree.Value = null;
      }
    }

    public override void Close() {
      this.fanControl.ControlModeChanged -= ControlModeChanged;
      this.fanControl.SoftwareControlValueChanged -=
        SoftwareControlValueChanged;

      // Hand the fan back only when this session set a manual level.
      if (wroteManualFanLevel)
        SetDefaultFanSpeed();

      d3dEngines?.Close();
      try {
        if (pmLogAddress != IntPtr.Zero && pmLogDevice != 0)
          ADL2.ADL2_Adapter_PMLog_Stop(context, adapterIndex, pmLogDevice);
        if (pmLogDevice != 0)
          ADL2.ADL2_Device_PMLog_Device_Destroy(context, pmLogDevice);
      } catch (EntryPointNotFoundException) {
      } catch (DllNotFoundException) {
      }
      pmLogAddress = IntPtr.Zero;
      pmLogDevice = 0;
      if (od8Buffer != IntPtr.Zero) {
        Marshal.FreeHGlobal(od8Buffer);
        od8Buffer = IntPtr.Zero;
      }
      base.Close();
    }
  }
}
