/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Stress;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The processor's configured limits on a certificate. In 2026-12 the
  /// owner's i7-14700KF ran a 30-minute Extreme test at about 84 W and
  /// 61 °C, nowhere near what it can do, and the certificate gave no hint
  /// why.
  /// </summary>
  public class CertificateLimitTests {

    private static CpuPowerLimits Intel(float? pl1, float? pl2, float? iccMax = null, bool pl1On = true, bool pl2On = true) =>
      new CpuPowerLimits { Pl1Watts = pl1, Pl2Watts = pl2, CurrentLimitAmps = iccMax, Pl1Enabled = pl1On, Pl2Enabled = pl2On };

    [Fact]
    public void IntelLimitsAreListed() {
      Assert.Equal("PL1 125 W · PL2 253 W · IccMax 307 A", StressService.LimitsText(Intel(125, 253, 307)));
      Assert.Equal("PL1 253 W · PL2 253 W", StressService.LimitsText(Intel(253, 253)));
    }

    [Fact]
    public void ADisabledLimitSaysSo() {
      Assert.Equal("PL1 off · PL2 253 W", StressService.LimitsText(Intel(4095, 253, pl1On: false)));
    }

    [Fact]
    public void AmdLimitsAreListed() {
      var amd = new CpuPowerLimits { PptWatts = 142, TdcAmps = 110, EdcAmps = 170 };
      Assert.Equal("PPT 142 W · TDC 110 A · EDC 170 A", StressService.LimitsText(amd));
    }

    [Fact]
    public void NoLimitsNoRow() {
      Assert.Null(StressService.LimitsText(null));
      Assert.Null(StressService.LimitsText(new CpuPowerLimits()));
    }

    [Fact]
    public void FarBelowEveryLimitSaysSomethingElseHeldItBack() {
      // The owner's run: 84 W average with PL1 150 W and PL2 225 W, no time at the thermal limit.
      string? note = StressService.LimitsNote(Intel(150, 225), 84, 0, 1800);
      Assert.NotNull(note);
      Assert.Contains("84 W", note);
      Assert.Contains("PL1 150 W · PL2 225 W", note);
      Assert.Contains("current limit", note);
    }

    [Fact]
    public void AtItsPowerLimitSaysWhichOne() {
      string? note = StressService.LimitsNote(Intel(125, 253), 123, 0, 1800);
      Assert.NotNull(note);
      Assert.Contains("PL1 125 W", note);
      Assert.DoesNotContain("current limit", note);
    }

    [Fact]
    public void AtItsThermalLimitTheThermalNoteIsEnough() {
      Assert.Null(StressService.LimitsNote(Intel(253, 253), 150, 600, 1800));
    }

    [Fact]
    public void InBetweenSaysNothing() {
      // 85 % of the lowest limit: neither at it nor clearly held back by something else.
      Assert.Null(StressService.LimitsNote(Intel(200, 253), 170, 0, 1800));
    }

    [Fact]
    public void WithoutLimitsOrPowerSaysNothing() {
      Assert.Null(StressService.LimitsNote(null, 84, 0, 1800));
      Assert.Null(StressService.LimitsNote(Intel(253, 253), double.NaN, 0, 1800));
      Assert.Null(StressService.LimitsNote(Intel(null, null, 307), 84, 0, 1800));
      Assert.Null(StressService.LimitsNote(new CpuPowerLimits { PptWatts = 142 }, 60, 0, 1800));
    }
  }
}
