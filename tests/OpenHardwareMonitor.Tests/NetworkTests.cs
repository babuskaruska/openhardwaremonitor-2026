/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Network;
using Xunit;
using Row = OpenHardwareMonitor.Hardware.Network.NetworkInterfaceRow;

namespace OpenHardwareMonitor.Tests {

  public class NetworkTests {

    private const byte Hardware = Row.FlagHardwareInterface;
    private const byte Filter = Row.FlagFilterInterface;
    private const int Down = 2;

    [Theory]
    // Connected adapters.
    [InlineData(Row.IfTypeEthernet, Hardware, Row.OperUp, true, true)]
    [InlineData(Row.IfTypeWireless, Hardware, Row.OperUp, true, true)]
    // A VPN: virtual, up and with an address.
    [InlineData(Row.IfTypeEthernet, 0, Row.OperUp, true, true)]
    [InlineData(Row.IfTypePpp, 0, Row.OperUp, true, true)]
    // An unused miniport: up but without IP.
    [InlineData(Row.IfTypeEthernet, 0, Row.OperUp, false, false)]
    // An unplugged wired adapter stays listed.
    [InlineData(Row.IfTypeEthernet, Hardware, Down, true, true)]
    // A Wi-Fi Direct companion adapter that is down does not.
    [InlineData(Row.IfTypeWireless, Hardware, Down, true, false)]
    // Filters, loopback, tunnels and absent adapters never.
    [InlineData(Row.IfTypeEthernet, Hardware | Filter, Row.OperUp, true, false)]
    [InlineData(Row.IfTypeLoopback, 0, Row.OperUp, true, false)]
    [InlineData(Row.IfTypeTunnel, 0, Row.OperUp, true, false)]
    [InlineData(Row.IfTypeEthernet, Hardware, Row.OperNotPresent, false, false)]
    public void InterfaceSelection(int type, byte flags, int status, bool ip, bool wanted) {
      Assert.Equal(wanted, Row.IsWanted(type, flags, status, ip));
    }

    [Fact]
    public void UtilizationCountsBothDirectionsAgainstTheLinkSpeed() {
      // 12.5 MB in one second on a 1 Gbit/s link is 10 %.
      Assert.Equal(10f, Row.Utilization(12_500_000, 1.0, 1_000_000_000), 3);
      Assert.Equal(100f, Row.Utilization(1_000_000_000, 1.0, 1_000_000_000));
      Assert.Equal(0f, Row.Utilization(1000, 1.0, 0));
      Assert.Equal(0f, Row.Utilization(1000, 0, 1_000_000_000));
    }

    [Fact]
    public void AdapterUpdateAllocatesNothing() {
      Row.Info? up = null;
      foreach (Row.Info info in Row.GetInterfaces())
        if (info.OperStatus == Row.OperUp && info.Type != Row.IfTypeLoopback &&
          (info.Flags & Row.FlagFilterInterface) == 0) {
          up = info;
          break;
        }
      if (up == null)
        return;
      Network network = new Network(up, new TestSettings());
      try {
        for (int i = 0; i < 8; i++)
          network.Update();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4; i++)
          network.Update();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(5, network.Sensors.Length);
      } finally {
        network.Close();
      }
    }

    private sealed class TestSettings : ISettings {
      private readonly Dictionary<string, string> values = new Dictionary<string, string>();
      public bool Contains(string name) { return values.ContainsKey(name); }
      public void SetValue(string name, string value) { values[name] = value; }
      public string GetValue(string name, string value) {
        return values.TryGetValue(name, out string? found) ? found : value;
      }
      public void Remove(string name) { values.Remove(name); }
    }
  }
}
