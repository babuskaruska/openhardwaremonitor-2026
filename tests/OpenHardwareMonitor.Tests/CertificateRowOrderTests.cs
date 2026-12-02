/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using OpenHardwareMonitor.Hardware.Stress;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The certificate card shows only the first results. A 30-minute power
  /// test in 2026-12 showed the processor at 63 °C on the card while the
  /// graphics card ran at 86 °C and was held back by heat 91 % of the time:
  /// the graphics card's rows came after all the processor's.
  /// </summary>
  public class CertificateRowOrderTests {

    private static (double, double) Every(string id) => (80, 70);

    private static List<string> Keys(bool graphicsCard) =>
      StressService.MeasurementRows(Every, graphicsCard, "GFLOPS").Select(r => r.Key).ToList();

    [Fact]
    public void BothTemperaturesComeFirst() {
      List<string> keys = Keys(graphicsCard: true);
      Assert.Equal("Processor temperature max", keys[0]);
      Assert.Equal("Graphics card temperature max", keys[1]);
      Assert.Equal("Graphics card hot spot max", keys[2]);
      Assert.Equal("Processor power max", keys[3]);
      Assert.Equal("Graphics card power max", keys[4]);
    }

    [Fact]
    public void AveragesComeAfterEveryMaximum() {
      List<string> keys = Keys(graphicsCard: true);
      int firstAverage = keys.FindIndex(k => k.EndsWith("average", StringComparison.Ordinal) &&
        k != "Verified work average");
      int lastMaximum = keys.FindLastIndex(k => k.EndsWith("max", StringComparison.Ordinal));
      Assert.True(firstAverage > lastMaximum, string.Join(", ", keys));
      Assert.Equal(15, keys.Count);
    }

    [Fact]
    public void AProcessorTestHasNoGraphicsCardRows() {
      List<string> keys = Keys(graphicsCard: false);
      Assert.DoesNotContain(keys, k => k.StartsWith("Graphics card", StringComparison.Ordinal));
      Assert.Equal(new[] { "Processor temperature max", "Processor power max", "Whole PC power max" }, keys.Take(3));
    }

    [Fact]
    public void MissingReadingsLeaveNoRow() {
      var rows = StressService.MeasurementRows(id => id == "cpu-temp" ? (60, 55) : (double.NaN, double.NaN), true, "GFLOPS");
      Assert.Equal(new[] { "Processor temperature max", "Processor temperature average" }, rows.Select(r => r.Key));
      Assert.Equal("60 °C", rows[0].Value);
    }
  }
}
