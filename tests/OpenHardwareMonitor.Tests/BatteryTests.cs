/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System.Collections.Generic;
using System.Text;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Battery;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class BatteryTests {

    [Theory]
    [InlineData("LION", (int)BatteryChemistry.LithiumIon)]
    [InlineData("Li-I", (int)BatteryChemistry.LithiumIon)]
    [InlineData("LiP\0", (int)BatteryChemistry.LithiumPolymer)]
    [InlineData("PbAc", (int)BatteryChemistry.LeadAcid)]
    [InlineData("NiMH", (int)BatteryChemistry.NickelMetalHydride)]
    [InlineData("NiCd", (int)BatteryChemistry.NickelCadmium)]
    [InlineData("NiZn", (int)BatteryChemistry.NickelZinc)]
    [InlineData("RAM\0", (int)BatteryChemistry.AlkalineManganese)]
    [InlineData("\0\0\0\0", (int)BatteryChemistry.Unknown)]
    [InlineData("XYZW", (int)BatteryChemistry.Unknown)]
    public void ChemistryCodes(string code, int expected) {
      Assert.Equal((BatteryChemistry)expected, BatteryNative.ParseChemistry(Encoding.ASCII.GetBytes(code)));
    }

    [Fact]
    public void WearIsTheLostShareOfTheDesignCapacity() {
      Assert.Equal(20f, BatteryNative.WearLevel(50000, 40000)!.Value, 3);
      Assert.Equal(0f, BatteryNative.WearLevel(50000, 52000));
      Assert.Null(BatteryNative.WearLevel(0, 40000));
      Assert.Null(BatteryNative.WearLevel(50000, BatteryNative.BATTERY_UNKNOWN_CAPACITY));
    }

    [Fact]
    public void ChargeLevelIsRelativeToTheFullChargeCapacity() {
      Assert.Equal(50f, BatteryNative.ChargeLevel(20000, 40000)!.Value, 3);
      Assert.Equal(100f, BatteryNative.ChargeLevel(41000, 40000));
      Assert.Null(BatteryNative.ChargeLevel(BatteryNative.BATTERY_UNKNOWN_CAPACITY, 40000));
      Assert.Null(BatteryNative.ChargeLevel(20000, 0));
    }

    [Fact]
    public void CurrentFromRateAndVoltage() {
      // 15 W discharging at 12 V is 1.25 A.
      Assert.Equal(1.25f, BatteryNative.Current(-15000, 12000)!.Value, 4);
      Assert.Equal(1.25f, BatteryNative.Current(15000, 12000)!.Value, 4);
      Assert.Null(BatteryNative.Current(BatteryNative.BATTERY_UNKNOWN_RATE, 12000));
      Assert.Null(BatteryNative.Current(15000, BatteryNative.BATTERY_UNKNOWN_VOLTAGE));
    }

    [Fact]
    public void TemperatureFromTenthsOfAKelvin() {
      Assert.Equal(30f, BatteryNative.Temperature(3031)!.Value, 1);
      Assert.Null(BatteryNative.Temperature(0));
    }

    [Fact]
    public void IoctlCodes() {
      // CTL_CODE(FILE_DEVICE_BATTERY 0x29, function, METHOD_BUFFERED, FILE_READ_ACCESS)
      static uint Code(uint function) => (0x29u << 16) | (1u << 14) | (function << 2);
      Assert.Equal(BatteryNative.IOCTL_BATTERY_QUERY_TAG, Code(0x10));
      Assert.Equal(BatteryNative.IOCTL_BATTERY_QUERY_INFORMATION, Code(0x11));
      Assert.Equal(BatteryNative.IOCTL_BATTERY_QUERY_STATUS, Code(0x13));
    }

    /// <summary>On a desktop the group is simply empty; on a laptop it lists batteries.</summary>
    [Fact]
    public void GroupOpensWithoutError() {
      BatteryGroup group = new BatteryGroup(new TestSettings());
      try {
        foreach (IHardware battery in group.Hardware) {
          Assert.Equal(HardwareType.Battery, battery.HardwareType);
          battery.Update();
        }
      } finally {
        group.Close();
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
