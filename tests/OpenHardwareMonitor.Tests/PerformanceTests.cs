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
