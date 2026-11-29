/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Runtime.InteropServices;

namespace OpenHardwareMonitor.Hardware {

  /// <summary>Lists the present device interfaces of a class (Configuration Manager).</summary>
  internal static class DeviceInterfaces {

    private const int CR_SUCCESS = 0;
    private const int CR_BUFFER_SMALL = 0x1A;
    private const uint CM_GET_DEVICE_INTERFACE_LIST_PRESENT = 0;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_Interface_List_SizeW(out uint length,
      ref Guid interfaceClass, string? deviceId, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_Interface_ListW(ref Guid interfaceClass,
      string? deviceId, [Out] char[] buffer, uint length, uint flags);

    /// <summary>The device paths, or none when the list cannot be read.</summary>
    public static string[] GetPaths(Guid interfaceClass) {
      try {
        // The list can grow between the two calls; retry a few times.
        for (int attempt = 0; attempt < 3; attempt++) {
          if (CM_Get_Device_Interface_List_SizeW(out uint length, ref interfaceClass,
            null, CM_GET_DEVICE_INTERFACE_LIST_PRESENT) != CR_SUCCESS || length <= 1)
            return Array.Empty<string>();
          char[] buffer = new char[length];
          int result = CM_Get_Device_Interface_ListW(ref interfaceClass, null, buffer,
            length, CM_GET_DEVICE_INTERFACE_LIST_PRESENT);
          if (result == CR_SUCCESS)
            return SplitMultiString(buffer);
          if (result != CR_BUFFER_SMALL)
            break;
        }
      } catch (Exception e) when (e is DllNotFoundException ||
        e is EntryPointNotFoundException) {
      }
      return Array.Empty<string>();
    }

    /// <summary>Splits a list of null-terminated strings ending in an empty one.</summary>
    internal static string[] SplitMultiString(char[] buffer) {
      return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }
  }
}
