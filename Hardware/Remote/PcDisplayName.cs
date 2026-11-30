/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;

namespace OpenHardwareMonitor.Hardware.Remote {

  /// <summary>
  /// The name this PC shows to other devices (Settings › Integrations ›
  /// Other PCs). The LAN announcement goes to every device on the network,
  /// so it never carries the Windows computer name: the name the user chose,
  /// or "OHM Bench PC" with four characters of the random instance id. The
  /// summary needs the pairing code, like data.json, so it falls back to the
  /// computer name.
  /// </summary>
  public static class PcDisplayName {

    public const string Setting = "multiPc.displayName";
    public const string GenericName = "OHM Bench PC";

    /// <summary>The chosen name, cleaned like a name from another PC; empty when none.</summary>
    public static string Clean(string? alias) {
      return RemoteText.Clean(alias, RemoteLimits.MachineLength);
    }

    /// <summary>"OHM Bench PC 3F2A": stable for this installation, says nothing about the computer.</summary>
    public static string Generic(string instanceId) {
      string suffix = DiscoveryPacket.IsValidId(instanceId) ? instanceId.Substring(0, 4).ToUpperInvariant() : "";
      return suffix.Length > 0 ? GenericName + " " + suffix : GenericName;
    }

    /// <summary>The name in the LAN announcement: the chosen name, else <see cref="Generic"/>. Never the computer name.</summary>
    public static string ForAnnouncement(string? alias, string instanceId) {
      string chosen = Clean(alias);
      return chosen.Length > 0 ? chosen : Generic(instanceId);
    }

    /// <summary>The name in /api/v1/summary (token-gated): the chosen name, else the computer name.</summary>
    public static string ForSummary(string? alias, string machineName) {
      string chosen = Clean(alias);
      return chosen.Length > 0 ? chosen : machineName ?? "";
    }
  }
}
