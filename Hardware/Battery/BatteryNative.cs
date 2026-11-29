/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace OpenHardwareMonitor.Hardware.Battery {

  internal enum BatteryChemistry {
    Unknown,
    LeadAcid,
    NickelCadmium,
    NickelMetalHydride,
    LithiumIon,
    LithiumPolymer,
    NickelZinc,
    AlkalineManganese
  }

  /// <summary>
  /// The battery class driver interface (IOCTL_BATTERY_*), declared by hand
  /// with byte offsets so the readings go through a reused native buffer.
  /// </summary>
  internal static class BatteryNative {

    public static readonly Guid GUID_DEVICE_BATTERY =
      new Guid("72631E54-78A4-11D0-BCF7-00AA00B7B32A");

    // CTL_CODE(FILE_DEVICE_BATTERY, function, METHOD_BUFFERED, FILE_READ_ACCESS)
    public const uint IOCTL_BATTERY_QUERY_TAG = 0x294040;
    public const uint IOCTL_BATTERY_QUERY_INFORMATION = 0x294044;
    public const uint IOCTL_BATTERY_QUERY_STATUS = 0x29404C;

    // BATTERY_QUERY_INFORMATION_LEVEL
    public const int BatteryInformation = 0;
    public const int BatteryTemperature = 2;
    public const int BatteryEstimatedTime = 3;
    public const int BatteryDeviceName = 4;
    public const int BatteryManufactureName = 6;

    public const uint BATTERY_SYSTEM_BATTERY = 0x80000000;
    public const uint BATTERY_CAPACITY_RELATIVE = 0x40000000;
    public const uint BATTERY_UNKNOWN_CAPACITY = 0xFFFFFFFF;
    public const uint BATTERY_UNKNOWN_VOLTAGE = 0xFFFFFFFF;
    public const uint BATTERY_UNKNOWN_TIME = 0xFFFFFFFF;
    public const int BATTERY_UNKNOWN_RATE = unchecked((int)0x80000000);

    // BATTERY_STATUS.PowerState
    public const uint BATTERY_POWER_ON_LINE = 1;
    public const uint BATTERY_DISCHARGING = 2;
    public const uint BATTERY_CHARGING = 4;

    // BATTERY_QUERY_INFORMATION: BatteryTag, InformationLevel, AtRate.
    public const int QueryInformationSize = 12;
    // BATTERY_INFORMATION: Capabilities, Technology, Reserved[3], Chemistry[4],
    // DesignedCapacity (12), FullChargedCapacity (16), DefaultAlert1,
    // DefaultAlert2, CriticalBias, CycleCount (32).
    public const int InformationSize = 36;
    // BATTERY_WAIT_STATUS: BatteryTag, Timeout, PowerState, LowCapacity, HighCapacity.
    public const int WaitStatusSize = 20;
    // BATTERY_STATUS: PowerState, Capacity, Voltage (mV), Rate (mW).
    public const int StatusSize = 16;

    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 1;
    private const uint FILE_SHARE_WRITE = 2;
    private const uint OPEN_EXISTING = 3;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true,
      ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint access,
      uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeviceIoControl(SafeFileHandle device, uint code,
      IntPtr input, int inputSize, IntPtr output, int outputSize,
      out int bytesReturned, IntPtr overlapped);

    public static SafeFileHandle Open(string path) {
      return CreateFileW(path, GENERIC_READ | GENERIC_WRITE,
        FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0,
        IntPtr.Zero);
    }

    /// <summary>The current battery tag, or 0 when there is no battery.</summary>
    public static uint QueryTag(SafeFileHandle handle, IntPtr buffer) {
      Marshal.WriteInt32(buffer, 0, 0); // do not wait
      if (!DeviceIoControl(handle, IOCTL_BATTERY_QUERY_TAG, buffer, 4,
        buffer + 4, 4, out _, IntPtr.Zero))
        return 0;
      return (uint)Marshal.ReadInt32(buffer, 4);
    }

    /// <summary>
    /// Runs IOCTL_BATTERY_QUERY_INFORMATION; the query goes at the start of
    /// <paramref name="buffer"/> and the answer follows it at offset 16.
    /// </summary>
    public static bool QueryInformation(SafeFileHandle handle, IntPtr buffer,
      uint tag, int level, int outputSize)
    {
      Marshal.WriteInt32(buffer, 0, (int)tag);
      Marshal.WriteInt32(buffer, 4, level);
      Marshal.WriteInt32(buffer, 8, 0);
      return DeviceIoControl(handle, IOCTL_BATTERY_QUERY_INFORMATION, buffer,
        QueryInformationSize, buffer + 16, outputSize, out _, IntPtr.Zero);
    }

    public static string? QueryString(SafeFileHandle handle, IntPtr buffer,
      uint tag, int level)
    {
      const int chars = 100;
      for (int i = 16; i < 16 + chars * 2; i += 8)
        Marshal.WriteInt64(buffer, i, 0);
      if (!QueryInformation(handle, buffer, tag, level, chars * 2))
        return null;
      string s = Marshal.PtrToStringUni(buffer + 16, chars);
      int end = s.IndexOf('\0');
      s = (end >= 0 ? s.Substring(0, end) : s).Trim();
      return s.Length > 0 ? s : null;
    }

    /// <summary>Decodes the four Chemistry bytes of BATTERY_INFORMATION.</summary>
    public static BatteryChemistry ParseChemistry(ReadOnlySpan<byte> chemistry) {
      string text = Encoding.ASCII.GetString(chemistry).TrimEnd('\0', ' ');
      switch (text.ToUpperInvariant()) {
        case "PBAC": return BatteryChemistry.LeadAcid;
        case "LION":
        case "LI-I":
        case "LI I": return BatteryChemistry.LithiumIon;
        case "LIP":
        case "LI-P":
        case "LIPO": return BatteryChemistry.LithiumPolymer;
        case "NICD": return BatteryChemistry.NickelCadmium;
        case "NIMH": return BatteryChemistry.NickelMetalHydride;
        case "NIZN": return BatteryChemistry.NickelZinc;
        case "RAM": return BatteryChemistry.AlkalineManganese;
        default: return BatteryChemistry.Unknown;
      }
    }

    public static string ChemistryName(BatteryChemistry chemistry) {
      switch (chemistry) {
        case BatteryChemistry.LeadAcid: return "Lead Acid";
        case BatteryChemistry.NickelCadmium: return "Nickel-Cadmium";
        case BatteryChemistry.NickelMetalHydride: return "Nickel-Metal Hydride";
        case BatteryChemistry.LithiumIon: return "Lithium Ion";
        case BatteryChemistry.LithiumPolymer: return "Lithium Polymer";
        case BatteryChemistry.NickelZinc: return "Nickel-Zinc";
        case BatteryChemistry.AlkalineManganese: return "Rechargeable Alkaline-Manganese";
        default: return "Unknown";
      }
    }

    /// <summary>
    /// Wear in percent: how much of the design capacity the battery has
    /// lost. Null when either capacity is unknown.
    /// </summary>
    public static float? WearLevel(uint designed, uint fullCharged) {
      if (designed == 0 || designed == BATTERY_UNKNOWN_CAPACITY ||
        fullCharged == BATTERY_UNKNOWN_CAPACITY)
        return null;
      return Math.Clamp(100f - fullCharged * 100f / designed, 0f, 100f);
    }

    /// <summary>The charge level in percent, or null when unknown.</summary>
    public static float? ChargeLevel(uint remaining, uint fullCharged) {
      if (remaining == BATTERY_UNKNOWN_CAPACITY || fullCharged == 0 ||
        fullCharged == BATTERY_UNKNOWN_CAPACITY)
        return null;
      return Math.Clamp(remaining * 100f / fullCharged, 0f, 100f);
    }

    /// <summary>
    /// The current in amperes for a rate in milliwatts at a voltage in
    /// millivolts; null when either is unknown.
    /// </summary>
    public static float? Current(int rateMilliwatts, uint voltageMillivolts) {
      if (rateMilliwatts == BATTERY_UNKNOWN_RATE || voltageMillivolts == 0 ||
        voltageMillivolts == BATTERY_UNKNOWN_VOLTAGE)
        return null;
      return Math.Abs(rateMilliwatts) / (float)voltageMillivolts;
    }

    /// <summary>A temperature in tenths of a kelvin, as the driver reports it, in °C.</summary>
    public static float? Temperature(uint tenthsKelvin) {
      if (tenthsKelvin == 0 || tenthsKelvin == uint.MaxValue)
        return null;
      return tenthsKelvin / 10f - 273.15f;
    }
  }
}
