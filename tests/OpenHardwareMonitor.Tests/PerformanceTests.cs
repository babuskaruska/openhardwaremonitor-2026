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
  /// Guards against garbage creeping back into code that runs after every
  /// sensor update.
  /// </summary>
  public class PerformanceTests {

    [Fact]
    public void SensorIndexRebuildsOnlyWhenSensorsChange() {
      FanTestComputer computer = new FanTestComputer();
      FanTestSensor a = new FanTestSensor("/cpu/0/temperature/0", SensorType.Temperature);
      FanTestSensor b = new FanTestSensor("/cpu/0/load/0", SensorType.Load);
      computer.Sensors.Add(a);
      computer.Sensors.Add(b);

      SensorIndex index = new SensorIndex(computer);
      Assert.True(index.Refresh());
      Assert.False(index.Refresh());
      Assert.Equal(1, index.Version);
      Assert.True(index.TryGet("/cpu/0/load/0", out ISensor? found));
      Assert.Same(b, found);
      Assert.False(index.TryGet("/gpu/0/load/0", out _));
      Assert.False(index.TryGet(null, out _));

      FanTestSensor c = new FanTestSensor("/gpu/0/load/0", SensorType.Load);
      computer.Sensors.Add(c);
      Assert.True(index.Refresh());
      Assert.Equal(3, index.Sensors.Count);
      Assert.True(index.TryGet("/gpu/0/load/0", out _));

      // Same count, different sensor.
      computer.Sensors.Remove(a);
      computer.Sensors.Add(new FanTestSensor("/hdd/0/temperature/0", SensorType.Temperature));
      Assert.True(index.Refresh());
      Assert.False(index.TryGet("/cpu/0/temperature/0", out _));

      computer.Sensors.Clear();
      Assert.True(index.Refresh());
      Assert.Empty(index.Sensors);
    }

    [Fact]
    public void UnchangedSensorIndexRefreshAllocatesNothing() {
      FanTestComputer computer = new FanTestComputer();
      for (int i = 0; i < 200; i++)
        computer.Sensors.Add(new FanTestSensor("/cpu/0/load/" + i, SensorType.Load));
      SensorIndex index = new SensorIndex(computer);
      index.Refresh();
      index.Refresh();

      long before = GC.GetAllocatedBytesForCurrentThread();
      for (int i = 0; i < 100; i++)
        index.Refresh();
      Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void FanCurveUpdateWithoutCurvesAllocatesNothing() {
      FanTestComputer computer = new FanTestComputer();
      for (int i = 0; i < 100; i++)
        computer.Sensors.Add(new FanTestSensor("/cpu/0/temperature/" + i, SensorType.Temperature));
      FanCurveController curves = new FanCurveController(computer, new TestSettings());
      curves.Update();
      curves.Update();

      long before = GC.GetAllocatedBytesForCurrentThread();
      for (int i = 0; i < 50; i++)
        curves.Update();
      Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    /// <summary>
    /// The NVIDIA update reads through native buffers rather than marshalled
    /// structures (which allocate their arrays on every call), takes the
    /// clocks from NVML and samples PCIe traffic without a task per update.
    /// Runs only on a machine with an NVIDIA GPU.
    /// </summary>
    [Fact]
    public void NvidiaGpuUpdateAllocatesNothing() {
      Hardware.Nvidia.NvidiaGroup group = new Hardware.Nvidia.NvidiaGroup(new TestSettings());
      try {
        foreach (IHardware gpu in group.Hardware) {
          // Long enough apart for the PCIe sample on the thread pool to
          // finish, so its sensors are activated before measuring; then
          // until every sensor has stored its first history sample (every
          // four readings), which allocates its history once.
          for (int i = 0; i < 6; i++) {
            gpu.Update();
            System.Threading.Thread.Sleep(40);
          }
          for (int i = 0; i < 6; i++)
            gpu.Update();
          long before = GC.GetAllocatedBytesForCurrentThread();
          for (int i = 0; i < 8; i++)
            gpu.Update();
          Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        }
      } finally {
        group.Close();
      }
    }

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

    [Fact]
    public void PackedHistoryKeepsTimesToAQuarterSecond() {
      DateTime time = new DateTime(2026, 11, 29, 0, 30, 15, 123, DateTimeKind.Utc);
      DateTime unpacked = SensorValueHistory.UnpackTime(SensorValueHistory.PackTime(time));
      Assert.True(unpacked >= time);
      Assert.True(unpacked - time < TimeSpan.FromMilliseconds(250));
      Assert.Equal(DateTimeKind.Utc, unpacked.Kind);
      DateTime whole = new DateTime(2026, 11, 29, 0, 30, 15, DateTimeKind.Utc);
      Assert.Equal(whole, SensorValueHistory.UnpackTime(SensorValueHistory.PackTime(whole)));
      Assert.Equal(0u, SensorValueHistory.PackTime(new DateTime(2019, 1, 1)));
      Assert.Equal(new DateTime(2054, 1, 1), SensorValueHistory.UnpackTime(
        SensorValueHistory.PackTime(new DateTime(2054, 1, 1))));
    }

    [Fact]
    public void PackedHistoryBehavesLikeAList() {
      SensorValueHistory history = new SensorValueHistory();
      DateTime start = new DateTime(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc);
      for (int i = 0; i < 100; i++)
        history.Append(i, start.AddSeconds(4 * i));
      history.RemoveFirst();
      Assert.Equal(99, history.Count);
      Assert.Equal(1f, history.First.Value);
      Assert.Equal(start.AddSeconds(4), history[0].Time);
      Assert.Equal(99f, history.Last.Value);
      history.Last = new SensorValue(42, start.AddSeconds(1000));
      Assert.Equal(42f, history.ValueAt(98));
      SensorValue[] copy = new SensorValue[99];
      history.CopyTo(copy, 0);
      Assert.Equal(start.AddSeconds(1000), copy[98].Time);
      int n = 0;
      foreach (SensorValue value in history)
        n++;
      Assert.Equal(99, n);
      Assert.IsAssignableFrom<System.Collections.Generic.IReadOnlyList<SensorValue>>(history);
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
}
