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
using System.Net.NetworkInformation;

namespace OpenHardwareMonitor.Hardware.Network {

  /// <summary>
  /// The network adapters present when the hardware is opened. Ported from
  /// LibreHardwareMonitor's NetworkGroup, with filter drivers, tunnels and
  /// idle virtual adapters left out.
  /// </summary>
  internal sealed class NetworkGroup : IGroup {

    private readonly List<Network> hardware = new List<Network>();

    public NetworkGroup(ISettings settings) {
      HashSet<Guid> withIp = GetInterfacesWithIp();
      List<NetworkInterfaceRow.Info> wanted = new List<NetworkInterfaceRow.Info>();
      HashSet<Guid> seen = new HashSet<Guid>();
      foreach (NetworkInterfaceRow.Info info in NetworkInterfaceRow.GetInterfaces()) {
        if (!NetworkInterfaceRow.IsWanted(info.Type, info.Flags, info.OperStatus,
          withIp.Contains(info.Guid)))
          continue;
        if (seen.Add(info.Guid))
          wanted.Add(info);
      }
      wanted.Sort((a, b) => string.Compare(a.Alias, b.Alias, StringComparison.OrdinalIgnoreCase));
      foreach (NetworkInterfaceRow.Info info in wanted)
        hardware.Add(new Network(info, settings));
    }

    /// <summary>The interfaces that have IPv4 or IPv6 bound.</summary>
    private static HashSet<Guid> GetInterfacesWithIp() {
      HashSet<Guid> set = new HashSet<Guid>();
      NetworkInterface[] interfaces;
      try {
        interfaces = NetworkInterface.GetAllNetworkInterfaces();
      } catch (NetworkInformationException) {
        return set;
      }
      foreach (NetworkInterface nic in interfaces) {
        try {
          if (!Guid.TryParse(nic.Id, out Guid guid))
            continue;
          IPInterfaceProperties properties = nic.GetIPProperties();
          bool ip = false;
          try {
            ip = properties.GetIPv4Properties() != null;
          } catch (NetworkInformationException) {
          }
          if (!ip) {
            try {
              ip = properties.GetIPv6Properties() != null;
            } catch (NetworkInformationException) {
            }
          }
          if (ip)
            set.Add(guid);
        } catch (NetworkInformationException) {
        }
      }
      return set;
    }

    /// <summary>
    /// The network adapters present now (not their state), as one text:
    /// when it changes, an adapter was added or removed and they are looked
    /// for again (Computer.RescanDevices).
    /// </summary>
    internal static string Signature() {
      List<string> ids = new List<string>();
      try {
        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
          if (nic.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
            nic.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
            ids.Add(nic.Id);
      } catch (NetworkInformationException) {
      }
      ids.Sort(StringComparer.Ordinal);
      return string.Join(";", ids);
    }

    public IHardware[] Hardware {
      get { return hardware.ToArray(); }
    }

    public string GetReport() {
      return "";
    }

    public void Close() {
      foreach (Network network in hardware)
        network.Close();
    }
  }
}
