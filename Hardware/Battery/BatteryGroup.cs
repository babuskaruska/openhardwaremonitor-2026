/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using N = OpenHardwareMonitor.Hardware.Battery.BatteryNative;

namespace OpenHardwareMonitor.Hardware.Battery {

  /// <summary>
  /// The system batteries (laptops, tablets). A desktop has none and the
  /// group stays empty. Ported from LibreHardwareMonitor's BatteryGroup.
  /// </summary>
  internal sealed class BatteryGroup : IGroup {

    private readonly List<Battery> hardware = new List<Battery>();

    public BatteryGroup(ISettings settings) {
      string[] paths = DeviceInterfaces.GetPaths(N.GUID_DEVICE_BATTERY);
      if (paths.Length == 0)
        return;
      IntPtr buffer = Marshal.AllocHGlobal(512);
      try {
        foreach (string path in paths) {
          SafeFileHandle handle;
          try {
            handle = N.Open(path);
          } catch (Exception e) when (e is DllNotFoundException ||
            e is EntryPointNotFoundException) {
            return;
          }
          bool keep = false;
          try {
            if (handle.IsInvalid)
              continue;
            uint tag = N.QueryTag(handle, buffer);
            if (tag == 0)
              continue;
            if (!N.QueryInformation(handle, buffer, tag, N.BatteryInformation,
              N.InformationSize))
              continue;
            // Only system batteries; a UPS reports itself without this flag.
            uint capabilities = (uint)Marshal.ReadInt32(buffer, 16);
            if ((capabilities & N.BATTERY_SYSTEM_BATTERY) == 0)
              continue;
            IntPtr information = Marshal.AllocHGlobal(N.InformationSize);
            try {
              CopyBytes(buffer + 16, information, N.InformationSize);
              string? deviceName = N.QueryString(handle, buffer, tag, N.BatteryDeviceName);
              string? manufacturer = N.QueryString(handle, buffer, tag,
                N.BatteryManufactureName);
              string name = deviceName ?? "Battery";
              hardware.Add(new Battery(name, manufacturer ?? "", path, handle, tag,
                information, hardware.Count, settings));
              keep = true;
            } finally {
              Marshal.FreeHGlobal(information);
            }
          } finally {
            if (!keep)
              handle.Dispose();
          }
        }
      } finally {
        Marshal.FreeHGlobal(buffer);
      }
    }

    private static void CopyBytes(IntPtr from, IntPtr to, int length) {
      byte[] bytes = new byte[length];
      Marshal.Copy(from, bytes, 0, length);
      Marshal.Copy(bytes, 0, to, length);
    }

    public IHardware[] Hardware {
      get { return hardware.ToArray(); }
    }

    public string GetReport() {
      return "";
    }

    public void Close() {
      foreach (Battery battery in hardware)
        battery.Close();
    }
  }
}
