/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Runtime.InteropServices;

namespace OpenHardwareMonitor.Hardware.Network {

  /// <summary>
  /// Reads MIB_IF_ROW2 records of the IP Helper API. The .NET network classes
  /// allocate several objects per read and list every filter driver as its
  /// own interface; this reads the counters of one interface into a reused
  /// native buffer and tells hardware interfaces from filters.
  /// </summary>
  internal static class NetworkInterfaceRow {

    internal const int RowSize = 1352;

    // MIB_IF_ROW2 offsets (same on 32 and 64 bit: the struct has no pointers).
    internal const int InterfaceLuid = 0;
    internal const int InterfaceIndex = 8;
    internal const int InterfaceGuid = 12;
    internal const int Alias = 28;
    internal const int Description = 542;
    internal const int StringChars = 257;
    internal const int Type = 1128;
    internal const int Flags = 1152;
    internal const int OperStatus = 1156;
    internal const int TransmitLinkSpeed = 1192;
    internal const int ReceiveLinkSpeed = 1200;
    internal const int InOctets = 1208;
    internal const int OutOctets = 1280;

    // InterfaceAndOperStatusFlags bits.
    internal const byte FlagHardwareInterface = 1 << 0;
    internal const byte FlagFilterInterface = 1 << 1;

    // IFTYPE values.
    internal const int IfTypeEthernet = 6;
    internal const int IfTypePpp = 23;
    internal const int IfTypeLoopback = 24;
    internal const int IfTypeWireless = 71;
    internal const int IfTypeTunnel = 131;
    internal const int IfTypeMobileBroadband = 243;

    // IF_OPER_STATUS values.
    internal const int OperUp = 1;
    internal const int OperNotPresent = 6;

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    internal static extern int GetIfEntry2(IntPtr row);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int GetIfTable2(out IntPtr table);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern void FreeMibTable(IntPtr memory);

    /// <summary>One interface as listed at start-up.</summary>
    internal sealed class Info {
      public ulong Luid;
      public Guid Guid;
      public string Alias = "";
      public string Description = "";
      public int Type;
      public byte Flags;
      public int OperStatus;
      public ulong LinkSpeed;
    }

    /// <summary>Every interface of the IP Helper table, or none on failure.</summary>
    public static Info[] GetInterfaces() {
      try {
        if (GetIfTable2(out IntPtr table) != 0 || table == IntPtr.Zero)
          return Array.Empty<Info>();
        try {
          // MIB_IF_TABLE2: ULONG NumEntries, then the rows aligned to 8.
          int count = Marshal.ReadInt32(table);
          if (count < 0 || count > 4096)
            return Array.Empty<Info>();
          Info[] list = new Info[count];
          for (int i = 0; i < count; i++)
            list[i] = Read(table + 8 + i * RowSize);
          return list;
        } finally {
          FreeMibTable(table);
        }
      } catch (Exception e) when (e is DllNotFoundException ||
        e is EntryPointNotFoundException) {
        return Array.Empty<Info>();
      }
    }

    internal static Info Read(IntPtr row) {
      byte[] guid = new byte[16];
      Marshal.Copy(row + InterfaceGuid, guid, 0, 16);
      return new Info {
        Luid = (ulong)Marshal.ReadInt64(row, InterfaceLuid),
        Guid = new Guid(guid),
        Alias = ReadString(row + Alias),
        Description = ReadString(row + Description),
        Type = Marshal.ReadInt32(row, Type),
        Flags = Marshal.ReadByte(row, Flags),
        OperStatus = Marshal.ReadInt32(row, OperStatus),
        LinkSpeed = Math.Max((ulong)Marshal.ReadInt64(row, TransmitLinkSpeed),
          (ulong)Marshal.ReadInt64(row, ReceiveLinkSpeed))
      };
    }

    private static string ReadString(IntPtr p) {
      string s = Marshal.PtrToStringUni(p, StringChars);
      int end = s.IndexOf('\0');
      return end >= 0 ? s.Substring(0, end) : s;
    }

    /// <summary>
    /// True for the interfaces worth showing: network adapters and active
    /// connections such as VPNs, without the filter drivers, the loopback
    /// interface, system tunnels, absent adapters and idle virtual adapters
    /// (Wi-Fi Direct, unused miniports).
    /// </summary>
    /// <param name="hasAddress">The interface has an IP address bound.</param>
    internal static bool IsWanted(int type, byte flags, int operStatus,
      bool hasAddress)
    {
      if ((flags & FlagFilterInterface) != 0)
        return false;
      if (type == IfTypeLoopback || type == IfTypeTunnel)
        return false;
      if (operStatus == OperNotPresent)
        return false;
      bool hardware = (flags & FlagHardwareInterface) != 0;
      if (operStatus == OperUp)
        return hardware || hasAddress;
      // A wired adapter whose cable is unplugged is still worth listing; a
      // Wi-Fi adapter that is down is usually a Wi-Fi Direct companion.
      return hardware && type == IfTypeEthernet && hasAddress;
    }

    /// <summary>
    /// Link utilization in percent from the bytes moved in both directions,
    /// clamped to 0-100. Zero when the link speed is unknown.
    /// </summary>
    internal static float Utilization(ulong bytes, double seconds, ulong linkSpeed) {
      if (seconds <= 0 || linkSpeed == 0 || linkSpeed == ulong.MaxValue)
        return 0;
      double load = 100.0 * bytes * 8 / seconds / linkSpeed;
      return (float)Math.Clamp(load, 0, 100);
    }
  }
}
