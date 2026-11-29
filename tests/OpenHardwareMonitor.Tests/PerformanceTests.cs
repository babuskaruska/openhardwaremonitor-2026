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
    /// Cooling health samples on the sensor thread after every update: once
    /// warmed up (components found, room sensor chosen, steady and counting)
    /// it must allocate nothing and take microseconds.
    /// </summary>
    [Fact]
    public void CoolingHealthSampleAllocatesNothing() {
      SimPc pc = new SimPc(1) { Mix = _ => new[] { 1.0, 0, 0, 0 } };
      DateTime now = new DateTime(2026, 3, 2, 8, 0, 0, DateTimeKind.Utc);
      string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ohm-cooling-tests",
        Guid.NewGuid().ToString("N"));
      Hardware.Health.CoolingHealthService service = new Hardware.Health.CoolingHealthService(
        pc.Computer, new TestSettings(), dir, () => now, TimeZoneInfo.Utc);
      pc.PowerOn(now, 0);
      // Warm up: ten minutes of idle, so the room sensor is chosen and every
      // component counts steady samples.
      for (int i = 0; i < 600; i++) {
        pc.Step(now, 0, 1, i);
        service.Sample();
        now = now.AddSeconds(1);
      }
      Assert.True(service.Evaluate().AmbientKnown);

      long allocated = 0;
      long ticks = 0;
      const int samples = 2000;
      for (int i = 0; i < samples; i++) {
        pc.Step(now, 0, 1, 600 + i);
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        service.Sample();
        ticks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
        allocated += GC.GetAllocatedBytesForCurrentThread() - before;
        now = now.AddSeconds(1);
      }
      Assert.Equal(0, allocated);
      double microseconds = ticks * 1e6 / System.Diagnostics.Stopwatch.Frequency / samples;
      Assert.True(microseconds < 200, microseconds.ToString("0.0") + " µs per sample");
      // Steady samples were counted during the measurement.
      Hardware.Health.CoolingReport report = service.Evaluate();
      Assert.Contains(report.Components, c => c.Trends[0].Weeks.Count > 0 && c.Trends[0].Weeks[0].Hours > 0.5);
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
