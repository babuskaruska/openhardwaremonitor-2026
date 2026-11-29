/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Runtime.InteropServices;
using OpenHardwareMonitor.Hardware.ATI;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Radeon sensor decoding, checked without a Radeon: the PMLog pairs, the
  /// log freshness test, OverdriveN temperature scaling and power formats.
  /// </summary>
  public class AmdGpuTests {

    [Fact]
    public void LogPairsAreSearchedUpToTheTerminator() {
      uint[] pairs = {
        (uint)ADLPMLogSensor.ClockGfx, 2450,
        (uint)ADLPMLogSensor.TemperatureHotSpot, 81,
        (uint)ADLPMLogSensor.MaxTypes, 0,
        (uint)ADLPMLogSensor.BoardPower, 300, // after the end: ignored
      };
      Assert.True(AmdSensorData.TryGetLogValue(pairs, (int)ADLPMLogSensor.ClockGfx, out uint clock));
      Assert.Equal(2450u, clock);
      Assert.True(AmdSensorData.TryGetLogValue(pairs, (int)ADLPMLogSensor.TemperatureHotSpot, out uint hot));
      Assert.Equal(81u, hot);
      Assert.False(AmdSensorData.TryGetLogValue(pairs, (int)ADLPMLogSensor.BoardPower, out _));
      Assert.False(AmdSensorData.TryGetLogValue(pairs, (int)ADLPMLogSensor.FanRpm, out _));
    }

    [Fact]
    public void LogMemoryIsReadInPlace() {
      // ADLPMLogData: version, sample rate, last updated, then the pairs.
      IntPtr data = Marshal.AllocHGlobal(ADL2.PMLogDataValues + ADL2.PMLogMaxSensors * 8);
      try {
        Marshal.WriteInt32(data, ADL2.PMLogDataValues, (int)ADLPMLogSensor.FanRpm);
        Marshal.WriteInt32(data, ADL2.PMLogDataValues + 4, 1350);
        Marshal.WriteInt32(data, ADL2.PMLogDataValues + 8, (int)ADLPMLogSensor.GfxVoltage);
        Marshal.WriteInt32(data, ADL2.PMLogDataValues + 12, 1081);
        Marshal.WriteInt32(data, ADL2.PMLogDataValues + 16, 0);
        Assert.True(AmdSensorData.TryGetLogValue(data, (int)ADLPMLogSensor.GfxVoltage, out uint mv));
        Assert.Equal(1081u, mv);
        Assert.False(AmdSensorData.TryGetLogValue(data, (int)ADLPMLogSensor.SocPower, out _));
      } finally {
        Marshal.FreeHGlobal(data);
      }
    }

    [Fact]
    public void StaleOrGarbageLogsAreRejected() {
      DateTime now = new DateTime(2026, 11, 29, 12, 0, 0);
      ulong current = (ulong)DateTime.SpecifyKind(now, DateTimeKind.Utc).ToFileTimeUtc();
      Assert.True(AmdSensorData.IsLogFresh(current, 1000, now));
      // A few hours of time zone difference do not matter.
      Assert.True(AmdSensorData.IsLogFresh(current - (ulong)TimeSpan.FromHours(9).Ticks, 1000, now));
      Assert.False(AmdSensorData.IsLogFresh(0, 1000, now));
      Assert.False(AmdSensorData.IsLogFresh(current - (ulong)TimeSpan.FromDays(3).Ticks, 1000, now));
      Assert.False(AmdSensorData.IsLogFresh(current, 100_000_000, now));
    }

    [Fact]
    public void OverdriveNEdgeIsInMillidegreesTheOthersInDegrees() {
      Assert.Equal(54.5f, AmdSensorData.OverdriveNTemperature(ADLODNTemperatureType.CORE, 54500)!.Value, 3);
      Assert.Equal(78f, AmdSensorData.OverdriveNTemperature(ADLODNTemperatureType.HOTSPOT, 78));
      // A sensor the card lacks reads 54000 "degrees".
      Assert.Null(AmdSensorData.OverdriveNTemperature(ADLODNTemperatureType.LIQUID, 54000));
      Assert.Null(AmdSensorData.OverdriveNTemperature(ADLODNTemperatureType.CORE, 300000));
    }

    [Fact]
    public void Overdrive6PowerIsFixedPoint() {
      Assert.Equal(150.5f, AmdSensorData.Overdrive6Power(150 * 256 + 128));
    }

    [Theory]
    [InlineData(130, false)] // Volcanic Islands (Fiji)
    [InlineData(GcnFamily.Vega, true)]
    [InlineData(GcnFamily.Navi, true)]
    [InlineData(GcnFamily.Navi3, true)]
    public void DeviceLoggingFromVegaOn(int family, bool expected) {
      Assert.Equal(expected, AmdSensorData.UsePmLogForFamily(family));
    }

    [Fact]
    public void Rdna3ReportsBoardPower() {
      Assert.Equal(ADLPMLogSensor.BoardPower, AmdSensorData.TotalPowerSensor(GcnFamily.Navi3));
      Assert.Equal(ADLPMLogSensor.AsicPower, AmdSensorData.TotalPowerSensor(GcnFamily.Navi));
    }

    [Fact]
    public void StructureSizesMatchTheAdlHeaders() {
      Assert.Equal(576, ADL2.PMLogSupportInfoSize);
      Assert.Equal(576, ADL2.PMLogStartInputSize);
      Assert.Equal(64, ADL2.PMLogStartOutputSize);
      Assert.Equal(2052, ADL2.PMLogDataOutputSize);
      Assert.Equal(320, ADL2.MemoryInfoX4Size);
      Assert.Equal(20, Marshal.SizeOf<ADLGcnInfo>());
    }
  }
}
