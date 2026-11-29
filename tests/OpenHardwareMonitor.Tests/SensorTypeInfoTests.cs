/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Globalization;
using OpenHardwareMonitor.Hardware;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class SensorTypeInfoTests {

    [Fact]
    public void EveryTypeHasATitleAndAUsableFormat() {
      foreach (SensorType type in Enum.GetValues<SensorType>()) {
        Assert.False(string.IsNullOrWhiteSpace(SensorTypeInfo.Title(type, true)));
        Assert.False(string.IsNullOrWhiteSpace(SensorTypeInfo.Title(type, false)));
        string text = string.Format(CultureInfo.InvariantCulture, SensorTypeInfo.Format(type), 1.25f);
        Assert.StartsWith("1", text);
      }
    }

    [Theory]
    [InlineData(SensorType.Current, 12.345f, "12.35 A")]
    [InlineData(SensorType.Energy, 51234f, "51234 mWh")]
    [InlineData(SensorType.Noise, 31.26f, "31.3 dBA")]
    [InlineData(SensorType.Humidity, 45f, "45.0 %")]
    public void FormatsNewTypesWithTheirUnit(SensorType type, float value, string expected) {
      Assert.Equal(expected,
        string.Format(CultureInfo.InvariantCulture, SensorTypeInfo.Format(type), value));
    }

    [Theory]
    [InlineData(45f, "45 s")]
    [InlineData(720f, "12 min")]
    [InlineData(7500f, "2 h 05 min")]
    [InlineData(3600f * 1234, "1,234 h")]
    [InlineData(-1f, "–")]
    public void DurationsReadLikeClocks(float seconds, string expected) {
      CultureInfo previous = CultureInfo.CurrentCulture;
      CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
      try {
        Assert.Equal(expected, SensorTypeInfo.FormatDuration(seconds));
      } finally {
        CultureInfo.CurrentCulture = previous;
      }
    }
  }
}
