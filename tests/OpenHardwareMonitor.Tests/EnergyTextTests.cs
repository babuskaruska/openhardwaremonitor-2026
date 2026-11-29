/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Globalization;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Energy;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>The Energy page's numbers and words (GUI/Modern/EnergyText.cs, linked into this project).</summary>
  public class EnergyTextTests {

    private static readonly CultureInfo En = CultureInfo.InvariantCulture;
    private static readonly CultureInfo Et = CultureInfo.GetCultureInfo("et-EE");

    /// <summary>Units follow numbers with a no-break space; compare with plain spaces.</summary>
    private static string N(string text) {
      return text.Replace('\u00A0', ' ');
    }

    [Theory]
    [InlineData(243.4, "243")]
    [InlineData(7.46, "7.5")]
    [InlineData(9.96, "10")]
    [InlineData(1250, "1,250")]
    [InlineData(-3, "0.0")]
    public void WattsAreWholeAboveTen(double watts, string expected) {
      Assert.Equal(expected, EnergyText.WattsNumber(watts, En));
    }

    [Fact]
    public void WattsFollowTheCulture() {
      Assert.Equal("7,5 W", N(EnergyText.Watts(7.5, Et)));
      Assert.Equal("–", EnergyText.WattsNumber(double.NaN, En));
    }

    [Theory]
    [InlineData(0.24, "240 Wh")]
    [InlineData(0.0042, "4.2 Wh")]
    [InlineData(0.9996, "1.00 kWh")]
    [InlineData(1.244, "1.24 kWh")]
    [InlineData(12.34, "12.3 kWh")]
    [InlineData(1234.4, "1,234 kWh")]
    [InlineData(0, "0 Wh")]
    public void EnergyUsesWhBelowOneKWh(double kWh, string expected) {
      Assert.Equal(expected, N(EnergyText.Energy(kWh, En)));
    }

    [Theory]
    [InlineData(0.044, "4.4 c")]
    [InlineData(0.42, "42 c")]
    [InlineData(0.996, "€1.00")]
    [InlineData(4.9, "€4.90")]
    [InlineData(142.37, "€142")]
    [InlineData(0, "0 c")]
    [InlineData(-0.5, "−50 c")]
    public void EuroAmountsUseCentsBelowOneEuro(double amount, string expected) {
      Assert.Equal(expected, N(EnergyText.Money(amount, "€", "EUR", En)));
    }

    [Fact]
    public void LetterSymbolsGoAfterTheNumber() {
      Assert.Equal("12.40 kr", N(EnergyText.Money(12.4, "kr", "SEK", En)));
      Assert.Equal("40 öre", N(EnergyText.Money(0.4, "kr", "SEK", En)));
      Assert.Equal("$0.40", N(EnergyText.Money(0.4, "$", "XYZ", En)));
      Assert.Equal("4,4 c", N(EnergyText.Money(0.044, "€", "EUR", Et)));
    }

    [Fact]
    public void MoneyPartsSplitForDrawing() {
      MoneyParts euro = EnergyText.MoneyParts(4.9, "€", "EUR", En);
      Assert.Equal("€", euro.Prefix);
      Assert.Equal("4.90", euro.Number);
      Assert.Equal("", euro.Suffix);
      MoneyParts cents = EnergyText.MoneyParts(0.044, "€", "EUR", En);
      Assert.Equal("", cents.Prefix);
      Assert.Equal("4.4", cents.Number);
      Assert.Equal("c", cents.Suffix);
    }

    [Theory]
    [InlineData(0.181, "18.1 c/kWh")]
    [InlineData(0.031, "3.1 c/kWh")]
    [InlineData(-0.004, "−0.4 c/kWh")]
    [InlineData(1.5, "150 c/kWh")]
    public void PricesAreInCentsPerKWh(double price, string expected) {
      Assert.Equal(expected, N(EnergyText.Price(price, "€", "EUR", En)));
    }

    [Fact]
    public void PricesWithoutAMinorUnitUseTheSymbol() {
      Assert.Equal("¥1.234/kWh", N(EnergyText.Price(1.234, "¥", "JPY", En)));
      Assert.Equal("c/kWh", EnergyText.PriceUnit("€", "EUR"));
      Assert.Equal(18.1, EnergyText.PriceInAxisUnit(0.181, "EUR"), 6);
    }

    [Theory]
    [InlineData("0,18", 0.18)]
    [InlineData("0.18", 0.18)]
    [InlineData(" 18 ", 18)]
    [InlineData("1 234,5", 1234.5)]
    [InlineData("1,234.5", 1234.5)]
    [InlineData("1.234,5", 1234.5)]
    [InlineData("-0,5", -0.5)]
    public void DecimalsParseWithCommaOrPoint(string text, double expected) {
      Assert.True(EnergyText.TryParseDecimal(text, out double value));
      Assert.Equal(expected, value, 9);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1,2,3")]
    [InlineData("NaN")]
    [InlineData(null)]
    public void NonsenseDoesNotParse(string? text) {
      Assert.False(EnergyText.TryParseDecimal(text, out _));
    }

    [Fact]
    public void SettingsAreStoredInvariant() {
      Assert.Equal("0.18", EnergyText.Invariant(0.18));
      Assert.Equal("24", EnergyText.Invariant(24));
      Assert.Equal("0,18", EnergyText.ForField("0.18", Et));
      Assert.Equal("", EnergyText.ForField("auto", Et));
    }

    [Fact]
    public void CaptionsKeepUnitsInTheirCase() {
      Assert.Equal("LAST 48 HOURS  ·  3.71 kWh  ·  98 c", N(EnergyText.Caption("Last 48 hours  ·  3.71 kWh  ·  98 c", En)));
      Assert.Equal("EXCHANGE PRICE, c/kWh", N(EnergyText.Caption("Exchange price, c/kWh", En)));
      Assert.Equal("TODAY 1.24 kWh  ·  €0.21", N(EnergyText.Caption("Today 1.24 kWh  ·  €0.21", En)));
    }

    [Fact]
    public void TimesAreLocalOnA24HourClock() {
      TimeZoneInfo tallinn = TimeZoneInfo.CreateCustomTimeZone("EET-test", TimeSpan.FromHours(2), "EET", "EET");
      DateTime start = new DateTime(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc);
      Assert.Equal("02:00", EnergyText.Time(start, tallinn));
      Assert.Equal("02:00–05:00", EnergyText.Span(start, TimeSpan.FromHours(3), tallinn));
      Assert.Equal("21:00–24:00", EnergyText.Span(start.AddHours(19), TimeSpan.FromHours(3), tallinn));
    }

    [Fact]
    public void DaysAreNamedNearToday() {
      DateTime today = new DateTime(2026, 11, 29);
      Assert.Equal("Today", EnergyText.Day(today, today));
      Assert.Equal("Tomorrow", EnergyText.Day(today.AddDays(1), today));
      Assert.Equal("Yesterday", EnergyText.Day(today.AddDays(-1), today));
      Assert.Equal("Fri 27 Nov", EnergyText.Day(today.AddDays(-2), today));
    }

    [Fact]
    public void PartsGroupIntoFiveColours() {
      Assert.Equal("cpu", EnergyText.Group("cpu"));
      Assert.Equal("gpu", EnergyText.Group("gpu/1"));
      Assert.Equal("rest", EnergyText.Group("drives"));
      Assert.Equal("rest", EnergyText.Group(null));
      Assert.Equal("psu-loss", EnergyText.Group("psu-loss"));
    }

    [Fact]
    public void BreakdownMergesTheRestAndKeepsEachGraphicsCard() {
      List<PowerPart> parts = new List<PowerPart> {
        new PowerPart("gpu/0", "RTX 3070", 120, false),
        new PowerPart("cpu", "Processor", 65, false),
        new PowerPart("psu-loss", "Power supply losses", 30, true),
        new PowerPart("board", "Motherboard", 20, true),
        new PowerPart("drives", "Drives", 6, false),
        new PowerPart("gpu/1", "RX 6600", 40, false),
        new PowerPart("monitor", "Monitor", 25, false),
        new PowerPart("fans", "Fans", 0.01, true)
      };
      List<BreakdownSegment> segments = EnergyText.Breakdown(parts);
      Assert.Equal(new[] { "cpu", "gpu", "gpu", "rest", "monitor", "psu-loss" },
        segments.ConvertAll(s => s.Group).ToArray());
      Assert.Equal(26, segments[3].Watts, 6);
      Assert.True(segments[3].Estimated);
      Assert.Equal(1, segments[2].Shade);
      Assert.Equal("RX 6600", segments[2].Label);
    }

    [Fact]
    public void PeriodsSplitIntoGroupsAndTheGapIsTheRest() {
      EnergyPeriod period = new EnergyPeriod(DateTime.UtcNow, DateTime.UtcNow, 1.0, null, 1, 1000, 1000,
        new Dictionary<string, double> { ["cpu"] = 0.3, ["gpu/0"] = 0.4, ["psu-loss"] = 0.1 });
      double[] groups = new double[EnergyText.Groups.Length];
      EnergyText.ByGroup(period, groups);
      Assert.Equal(0.3, groups[0], 9);
      Assert.Equal(0.4, groups[1], 9);
      Assert.Equal(0.2, groups[2], 9);
      Assert.Equal(0.1, groups[4], 9);
    }

    [Fact]
    public void SleepSavingsComeFromIdlePowerAndTheAveragePrice() {
      // 68 W idle around the clock at 0.15 €/kWh: 7.344 € a month.
      EnergyReport report = new EnergyReport { TypicalIdleWatts = 68, IdleAllMonthCost = 68 * 24 * 30 / 1000.0 * 0.15 };
      Assert.Equal(0.15, EnergyText.AveragePrice(report)!.Value, 9);
      // (68 − 2) W × 8 h × 30 days = 15.84 kWh, at 0.15 €.
      Assert.Equal(2.376, EnergyText.SleepSavingsPerMonth(report)!.Value, 6);
      Assert.Null(EnergyText.SleepSavingsPerMonth(new EnergyReport { TypicalIdleWatts = 68 }));
    }

    [Fact]
    public void TheEnginesAveragePriceWins() {
      EnergyReport report = new EnergyReport { TypicalIdleWatts = 68, IdleAllMonthCost = 9, AveragePricePerKWh = 0.2 };
      Assert.Equal(0.2, EnergyText.AveragePrice(report)!.Value, 9);
      // (68 − 2) W × 8 h × 30 days = 15.84 kWh at 0.20 €.
      Assert.Equal(3.168, EnergyText.SleepSavingsPerMonth(report)!.Value, 6);
    }

    [Fact]
    public void MonthChangeNeedsADayOfDataInBoth() {
      Dictionary<string, double> none = new Dictionary<string, double>();
      EnergyReport report = new EnergyReport {
        ThisMonth = new EnergyPeriod(DateTime.UtcNow, DateTime.UtcNow, 10, null, 50, 180, 400, none),
        LastMonth = new EnergyPeriod(DateTime.UtcNow, DateTime.UtcNow, 40, null, 200, 200, 400, none)
      };
      Assert.Equal(-10, EnergyText.MonthChangePercent(report)!.Value, 6);
      Assert.Null(EnergyText.MonthChangePercent(new EnergyReport { ThisMonth = report.ThisMonth }));
    }

    [Fact]
    public void PriceAtFindsThePeriod() {
      DateTime start = new DateTime(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc);
      List<PricePoint> prices = new List<PricePoint>();
      for (int i = 0; i < 8; i++)
        prices.Add(new PricePoint(start.AddMinutes(15 * i), TimeSpan.FromMinutes(15), i / 100.0));
      Assert.Equal(0.05, EnergyText.PriceAt(prices, start.AddMinutes(80))!.PricePerKWh, 9);
      Assert.Null(EnergyText.PriceAt(prices, start.AddHours(3)));
    }

    [Theory]
    [InlineData(0.34, 0.4, 0.1)]
    [InlineData(3.1, 4, 1)]
    [InlineData(17, 20, 5)]
    [InlineData(0, 1, 0.25)]
    public void AxesEndOnRoundSteps(double max, double top, double step) {
      (double t, double s) = EnergyText.Axis(max);
      Assert.Equal(top, t, 9);
      Assert.Equal(step, s, 9);
    }
  }
}
