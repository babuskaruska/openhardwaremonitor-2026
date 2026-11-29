/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using OpenHardwareMonitor.Hardware;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Tests that open a whole Computer. Opening touches the static Ring0
  /// facade, so they share a collection with the tests that swap its
  /// backend and never run at the same time as those.
  /// </summary>
  [Collection(Ring0FacadeCollection.Name)]
  public class HardwareDetectionTests {

    /// <summary>
    /// Graphics cards, drives, network, batteries and USB devices are
    /// detected on worker threads, but hardware is still added, and
    /// HardwareAdded raised on the opening thread, in the usual order.
    /// </summary>
    [Fact]
    public void ParallelDetectionKeepsTheOrderOfHardware() {
      Computer computer = new Computer(new TestSettings()) {
        MainboardEnabled = true, CPUEnabled = true, RAMEnabled = true,
        GPUEnabled = true, FanControllerEnabled = true, HDDEnabled = true,
        NetworkEnabled = true, BatteryEnabled = true, ControllerEnabled = true
      };
      HardwareType[] order = {
        HardwareType.Mainboard, HardwareType.CPU, HardwareType.RAM,
        HardwareType.GpuAti, HardwareType.GpuNvidia, HardwareType.GpuIntel,
        HardwareType.TBalancer, HardwareType.Heatmaster, HardwareType.HDD,
        HardwareType.Network, HardwareType.Battery, HardwareType.Cooler
      };
      System.Collections.Generic.List<int> seen = new System.Collections.Generic.List<int>();
      int thread = Environment.CurrentManagedThreadId;
      bool otherThread = false;
      computer.HardwareAdded += hardware => {
        if (Environment.CurrentManagedThreadId != thread)
          otherThread = true;
        int position = Array.IndexOf(order, hardware.HardwareType);
        // USB coolers, power supplies and power monitors come from one
        // group, in any order.
        if (position < 0 || hardware.HardwareType == HardwareType.Psu)
          position = Array.IndexOf(order, HardwareType.Cooler);
        seen.Add(position);
      };
      try {
        computer.Open();
        Assert.False(otherThread);
        for (int i = 1; i < seen.Count; i++)
          Assert.True(seen[i] >= seen[i - 1], "hardware added out of order");
        Assert.Contains("Processor", computer.OpenTimings);
        Assert.Contains("Graphics", computer.OpenTimings);
      } finally {
        computer.Close();
      }
    }

    private sealed class TestSettings : ISettings {
      private readonly System.Collections.Generic.Dictionary<string, string> values =
        new System.Collections.Generic.Dictionary<string, string>();
      public bool Contains(string name) { return values.ContainsKey(name); }
      public void SetValue(string name, string value) { values[name] = value; }
      public string GetValue(string name, string value) {
        return values.TryGetValue(name, out string? found) ? found : value;
      }
      public void Remove(string name) { values.Remove(name); }
    }
  }

  /// <summary>Tests that use the static Ring0 facade run one at a time.</summary>
  [CollectionDefinition(Name)]
  public sealed class Ring0FacadeCollection {
    public const string Name = "Ring0 facade";
  }
}
