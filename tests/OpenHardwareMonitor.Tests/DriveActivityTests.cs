/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using OpenHardwareMonitor.Hardware.HDD;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>Drive activity, read rate and write rate from IOCTL_DISK_PERFORMANCE counters.</summary>
  public class DriveActivityTests {

    private const long Second = 10_000_000; // 100 ns ticks
    private const long MB = 1024 * 1024;

    [Fact]
    public void RatesAreBytesPerSecondInMegabytesAndBusyTime() {
      DriveCounters a = new DriveCounters(1000 * MB, 50 * MB, 10 * Second, 100 * Second);
      DriveCounters b = new DriveCounters(1000 * MB + 300 * MB, 50 * MB + 20 * MB, 10 * Second + Second / 2, 102 * Second);
      Assert.True(DriveActivityMath.TryRates(a, b, out DriveRates r));
      Assert.Equal(150f, r.ReadRate, 3);
      Assert.Equal(10f, r.WriteRate, 3);
      // Idle half a second of two: busy 75 %.
      Assert.Equal(75f, r.Activity, 3);
    }

    [Fact]
    public void AnIdleDriveReadsZeroAndAFullyBusyOneHundred() {
      DriveCounters a = new DriveCounters(0, 0, 0, Second);
      Assert.True(DriveActivityMath.TryRates(a, new DriveCounters(0, 0, Second, 2 * Second), out DriveRates idle));
      Assert.Equal(0f, idle.Activity);
      Assert.Equal(0f, idle.ReadRate);
      Assert.True(DriveActivityMath.TryRates(a, new DriveCounters(4 * MB, 0, 0, 2 * Second), out DriveRates busy));
      Assert.Equal(100f, busy.Activity);
      Assert.Equal(4f, busy.ReadRate, 3);
    }

    [Fact]
    public void IdleTimeAheadOfTheClockIsClampedNotNegative() {
      // The idle and query clocks drift a little: idle can exceed elapsed.
      DriveCounters a = new DriveCounters(0, 0, 0, 0);
      Assert.True(DriveActivityMath.TryRates(a, new DriveCounters(0, 0, Second + Second / 100, Second), out DriveRates r));
      Assert.Equal(0f, r.Activity);
    }

    [Fact]
    public void ACounterResetOrWrapGivesNoReadingInsteadOfANegativeOrHugeOne() {
      DriveCounters before = new DriveCounters(long.MaxValue - 10, 5000 * MB, 50 * Second, 100 * Second);
      // Bytes read went down: the counters restarted (or the 64-bit counter wrapped).
      Assert.False(DriveActivityMath.TryRates(before, new DriveCounters(123, 5001 * MB, 51 * Second, 101 * Second), out _));
      // Bytes written went down.
      Assert.False(DriveActivityMath.TryRates(before, new DriveCounters(long.MaxValue, 1, 51 * Second, 101 * Second), out _));
      // Idle time went down.
      Assert.False(DriveActivityMath.TryRates(before, new DriveCounters(long.MaxValue, 5000 * MB, Second, 101 * Second), out _));
    }

    [Fact]
    public void NoTimePassedOrTheClockWentBackGivesNoReading() {
      DriveCounters a = new DriveCounters(MB, MB, Second, 100 * Second);
      Assert.False(DriveActivityMath.TryRates(a, a, out _));
      Assert.False(DriveActivityMath.TryRates(a, new DriveCounters(2 * MB, 2 * MB, Second, 99 * Second), out _));
    }

    [Fact]
    public void ShortAndLongIntervalsGiveTheSameRate() {
      // A late update (the PC was busy) averages over the longer interval.
      DriveCounters a = new DriveCounters(0, 0, 0, 0);
      Assert.True(DriveActivityMath.TryRates(a, new DriveCounters(100 * MB, 0, Second / 2, Second), out DriveRates one));
      Assert.True(DriveActivityMath.TryRates(a, new DriveCounters(500 * MB, 0, 5 * Second / 2, 5 * Second), out DriveRates five));
      Assert.Equal(one.ReadRate, five.ReadRate, 3);
      Assert.Equal(one.Activity, five.Activity, 3);
      Assert.Equal(50f, five.Activity, 3);
    }
  }
}
