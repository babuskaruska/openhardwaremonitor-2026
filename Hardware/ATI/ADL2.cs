/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  The newer ADL2 entry points LibreHardwareMonitor uses for Radeon GPUs
  (PMLog device logging, GCN family, memory), declared with raw buffers so
  a reading copies no managed arrays.

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace OpenHardwareMonitor.Hardware.ATI {

  internal enum ADLPMLogSensor {
    MaxTypes = 0,
    ClockGfx = 1,
    ClockMemory = 2,
    ClockSoc = 3,
    TemperatureEdge = 8,
    TemperatureMemory = 9,
    TemperatureVrVddc = 10,
    TemperatureVrMvdd = 11,
    TemperatureLiquid = 12,
    TemperaturePlx = 13,
    FanRpm = 14,
    FanPercentage = 15,
    SocVoltage = 16,
    SocPower = 17,
    SocCurrent = 18,
    ActivityGfx = 19,
    ActivityMemory = 20,
    GfxVoltage = 21,
    MemoryVoltage = 22,
    AsicPower = 23,
    TemperatureVrSoc = 24,
    TemperatureVrMvdd0 = 25,
    TemperatureVrMvdd1 = 26,
    TemperatureHotSpot = 27,
    TemperatureGfx = 28,
    TemperatureSoc = 29,
    GfxPower = 30,
    GfxCurrent = 31,
    ThrottlerStatus = 35,
    BusSpeed = 40,
    BusLanes = 41,
    TemperatureHotSpotGcd = 50,
    TemperatureHotSpotMcd = 51,
    BoardPower = 73,
  }

  /// <summary>ASIC families of ADLGcnInfo.ASICFamilyId.</summary>
  internal static class GcnFamily {
    public const int Vega = 141;      // FAMILY_AI: Vega 10, 20
    public const int Raven = 142;
    public const int Navi = 143;      // Navi 1x, 2x
    public const int VanGogh = 144;
    public const int Navi3 = 145;     // RDNA 3
  }

  internal static class ADL2 {

    private const string DllName = "atiadlxx.dll";

    public const int PMLogMaxSensors = 256;
    // ADLPMLogSupportInfo: ushort usSensors[256], int iReserved[16].
    public const int PMLogSupportInfoSize = PMLogMaxSensors * 2 + 16 * 4;
    // ADLPMLogStartInput: ushort usSensors[256], uint ulSampleRate, int iReserved[15].
    public const int PMLogStartInputSize = PMLogMaxSensors * 2 + 4 + 15 * 4;

    /// <summary>
    /// ADLPMLogStartOutput: the logging address (a pointer in a union with
    /// an unsigned 64-bit integer) followed by int ulReserved[14].
    /// </summary>
    public const int PMLogStartOutputSize = 8 + 14 * 4;
    // ADLPMLogData: uint ulVersion, uint ulActiveSampleRate, ulong ulLastUpdated,
    // uint ulValues[256][2], uint ulReserved[256].
    public const int PMLogDataVersion = 0;
    public const int PMLogDataSampleRate = 4;
    public const int PMLogDataLastUpdated = 8;
    public const int PMLogDataValues = 16;
    // ADLPMLogDataOutput: int size, ADLSingleSensorData sensors[256] (int supported, int value).
    public const int PMLogDataOutputSize = 4 + PMLogMaxSensors * 8;

    private static readonly Dictionary<string, bool> exports =
      new Dictionary<string, bool>(StringComparer.Ordinal);
    private static IntPtr library;
    private static bool loaded;

    /// <summary>True when the installed driver exports the function.</summary>
    public static bool Exists(string name) {
      lock (exports) {
        if (!loaded) {
          loaded = true;
          if (!NativeLibrary.TryLoad(DllName, typeof(ADL2).Assembly,
            DllImportSearchPath.System32, out library))
            library = IntPtr.Zero;
        }
        if (library == IntPtr.Zero)
          return false;
        if (!exports.TryGetValue(name, out bool exists))
          exports[name] = exists = NativeLibrary.TryGetExport(library, name, out _);
        return exists;
      }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern ADLStatus ADL2_Overdrive_Caps(IntPtr context, int adapterIndex,
      out int supported, out int enabled, out int version);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern ADLStatus ADL2_Overdrive6_Capabilities_Get(IntPtr context,
      int adapterIndex, IntPtr capabilities);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern ADLStatus ADL2_New_QueryPMLogData_Get(IntPtr context,
      int adapterIndex, IntPtr dataOutput);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern ADLStatus ADL2_Adapter_PMLog_Support_Get(IntPtr context,
      int adapterIndex, IntPtr supportInfo);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern ADLStatus ADL2_Adapter_PMLog_Start(IntPtr context,
      int adapterIndex, IntPtr startInput, IntPtr startOutput, uint device);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern ADLStatus ADL2_Adapter_PMLog_Stop(IntPtr context,
      int adapterIndex, uint device);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern ADLStatus ADL2_Device_PMLog_Device_Create(IntPtr context,
      int adapterIndex, ref uint device);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern ADLStatus ADL2_Device_PMLog_Device_Destroy(IntPtr context,
      uint device);

    // ADLGcnInfo: CuCount, TexCount, RopCount, ASICFamilyId, ASICRevisionId.
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern ADLStatus ADL2_GcnAsicInfo_Get(IntPtr context,
      int adapterIndex, out ADLGcnInfo gcnInfo);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern ADLStatus ADL2_Adapter_DedicatedVRAMUsage_Get(IntPtr context,
      int adapterIndex, out int usageMB);

    // ADLMemoryInfoX4 begins with long iMemorySize (bytes); the rest is not needed.
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern ADLStatus ADL2_Adapter_MemoryInfoX4_Get(IntPtr context,
      int adapterIndex, IntPtr memoryInfo);

    /// <summary>sizeof(ADLMemoryInfoX4): long, char[256], seven longs.</summary>
    public const int MemoryInfoX4Size = 8 + 256 + 7 * 8;
  }

  [StructLayout(LayoutKind.Sequential)]
  internal struct ADLGcnInfo {
    public int CuCount;
    public int TexCount;
    public int RopCount;
    public int ASICFamilyId;
    public int ASICRevisionId;
  }

  /// <summary>Decoding of Radeon sensor data; pure functions so they can be tested.</summary>
  internal static class AmdSensorData {

    /// <summary>
    /// The newer PMLog device logging exists from Vega on; older GPUs use
    /// the Overdrive 5/6/N functions.
    /// </summary>
    public static bool UsePmLogForFamily(int familyId) {
      return familyId >= GcnFamily.Vega;
    }

    /// <summary>
    /// Looks a sensor up in the (sensor, value) pairs of ADLPMLogData,
    /// which end at a pair whose sensor is ADL_SENSOR_MAXTYPES.
    /// </summary>
    public static bool TryGetLogValue(ReadOnlySpan<uint> pairs, int sensor, out uint value) {
      for (int k = 0; k + 1 < pairs.Length; k += 2) {
        if (pairs[k] == (uint)ADLPMLogSensor.MaxTypes)
          break;
        if (pairs[k] == (uint)sensor) {
          value = pairs[k + 1];
          return true;
        }
      }
      value = 0;
      return false;
    }

    /// <summary>
    /// The same lookup straight from the driver's logging memory, without
    /// copying it.
    /// </summary>
    public static bool TryGetLogValue(IntPtr logData, int sensor, out uint value) {
      for (int k = 0; k < ADL2.PMLogMaxSensors; k++) {
        int offset = ADL2.PMLogDataValues + k * 8;
        uint id = (uint)Marshal.ReadInt32(logData, offset);
        if (id == (uint)ADLPMLogSensor.MaxTypes)
          break;
        if (id == (uint)sensor) {
          value = (uint)Marshal.ReadInt32(logData, offset + 4);
          return true;
        }
      }
      value = 0;
      return false;
    }

    /// <summary>
    /// True when the log header looks live: a sane sample rate and a last
    /// update (a FILETIME in local time) within two days of now. A stopped
    /// or garbage log fails this.
    /// </summary>
    public static bool IsLogFresh(ulong lastUpdated, uint sampleRateMs, DateTime localNow) {
      if (lastUpdated == 0 || sampleRateMs > 86_400_000)
        return false;
      long now = DateTime.SpecifyKind(localNow, DateTimeKind.Utc).ToFileTimeUtc();
      long margin = TimeSpan.FromHours(48).Ticks;
      long updated = unchecked((long)lastUpdated);
      return updated <= now + margin && updated >= now - margin;
    }

    /// <summary>
    /// An OverdriveN temperature: the edge temperature comes in
    /// millidegrees, the others in degrees. Cards report absurd values such
    /// as 54000 °C for sensors they lack; anything outside ±256 °C is null.
    /// </summary>
    public static float? OverdriveNTemperature(ADLODNTemperatureType type, int raw) {
      double scale = type == ADLODNTemperatureType.CORE ? 0.001 : 1;
      double celsius = raw * scale;
      if (celsius < -256 || celsius > 256)
        return null;
      return (float)celsius;
    }

    /// <summary>An Overdrive 6 power reading, fixed point with 8 fraction bits, in W.</summary>
    public static float Overdrive6Power(int raw) {
      return raw / 256f;
    }

    /// <summary>
    /// Which PMLog sensor gives the total board power: RDNA 3 and later
    /// report the board power, older GPUs the ASIC power.
    /// </summary>
    public static ADLPMLogSensor TotalPowerSensor(int familyId) {
      return familyId >= GcnFamily.Navi3 ? ADLPMLogSensor.BoardPower :
        ADLPMLogSensor.AsicPower;
    }
  }
}
