/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using OpenHardwareMonitor.Hardware.Energy;
using OpenHardwareMonitor.Hardware.Reports;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class Co2Tests {

    private static string Fixture(string name) {
      return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Co2", name));
    }

    // ---- Energy-Charts /co2eq parsing ----------------------------------------------

    [Fact]
    public void EnergyChartsQuarterHoursBecomeHourlyMeans() {
      // Captured from api.energy-charts.info/co2eq?country=ee&start=2026-11-28T00:00Z&end=2026-11-29T00:00Z.
      string json = Fixture("energy-charts-co2eq-ee-2026-11-28.json");
      Co2IntensityTable table = Co2IntensityParser.ParseEnergyCharts(json, "EE", new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc));
      Assert.Equal("ee", table.Country);
      // 97 quarter hours: 24 whole hours and the first quarter of the 25th.
      Assert.Equal(25, table.Count);
      DateTime first = new DateTime(2026, 11, 28, 0, 0, 0, DateTimeKind.Utc);
      Assert.Equal((long)(first - DateTime.UnixEpoch).TotalSeconds, table.HourUnix(0));
      using (JsonDocument doc = JsonDocument.Parse(json)) {
        double[] values = doc.RootElement.GetProperty("co2eq").EnumerateArray().Select(v => v.GetDouble()).ToArray();
        Assert.Equal(values.Take(4).Average(), table.Grams(0), 1);
        Assert.Equal(values.Skip(4).Take(4).Average(), table.At(first.AddHours(1).AddMinutes(37)), 1);
      }
      Assert.True(double.IsNaN(table.At(first.AddHours(-1))));
      for (int i = 1; i < table.Count; i++)
        Assert.Equal(3600, table.HourUnix(i) - table.HourUnix(i - 1));
    }

    [Fact]
    public void MissingValuesAreSkippedAndTheForecastIsNotUsed() {
      // Today's answer: measured values for the first hours, nulls after, a forecast at the end.
      string json = Fixture("energy-charts-co2eq-ee-partial.json");
      Co2IntensityTable table = Co2IntensityParser.ParseEnergyCharts(json, "ee", DateTime.UtcNow);
      using (JsonDocument doc = JsonDocument.Parse(json)) {
        JsonElement times = doc.RootElement.GetProperty("unix_seconds");
        JsonElement measured = doc.RootElement.GetProperty("co2eq");
        int known = measured.EnumerateArray().Count(v => v.ValueKind == JsonValueKind.Number);
        Assert.True(known > 0 && known < measured.GetArrayLength());
        int last = measured.EnumerateArray().Select((v, i) => (v, i)).Last(p => p.v.ValueKind == JsonValueKind.Number).i;
        long lastHour = times[last].GetInt64() / 3600 * 3600;
        Assert.Equal(lastHour, table.HourUnix(table.Count - 1));
      }
      Assert.All(Enumerable.Range(0, table.Count), i => Assert.InRange(table.Grams(i), 0, 2000));
    }

    [Fact]
    public void GermanySampleParses() {
      Co2IntensityTable table = Co2IntensityParser.ParseEnergyCharts(Fixture("energy-charts-co2eq-de.json"), "de", DateTime.UtcNow);
      Assert.True(table.Count >= 1);
      Assert.InRange(table.Grams(0), 50, 1200);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"unix_seconds\":[1,2]}")]
    [InlineData("{\"detail\":\"Not Found\"}")]
    public void UnexpectedAnswersAreRefused(string json) {
      Assert.Throws<FormatException>(() => Co2IntensityParser.ParseEnergyCharts(json, "ee", DateTime.UtcNow));
    }

    [Fact]
    public void ImplausibleValuesAreDropped() {
      string json = "{\"unix_seconds\":[3600,4500,7200],\"co2eq\":[100,-5,99999]}";
      Co2IntensityTable table = Co2IntensityParser.ParseEnergyCharts(json, "ee", DateTime.UtcNow);
      Assert.Equal(1, table.Count);
      Assert.Equal(100, table.Grams(0));
    }

    [Fact]
    public void TheCacheRoundTripsAndMergesNewerValues() {
      DateTime now = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
      Co2IntensityTable a = new Co2IntensityTable("ee", now, new long[] { 3600, 7200 }, new double[] { 100, 200 });
      Co2IntensityTable b = new Co2IntensityTable("ee", now.AddHours(1), new long[] { 7200, 10800 }, new double[] { 250, 300 });
      Co2IntensityTable merged = a.Merge(b, DateTime.UnixEpoch);
      Assert.Equal(new long[] { 3600, 7200, 10800 }, Enumerable.Range(0, merged.Count).Select(merged.HourUnix));
      Assert.Equal(250, merged.Grams(1));
      Co2IntensityTable? back = Co2IntensityParser.DeserializeCache(Co2IntensityParser.SerializeCache(merged));
      Assert.NotNull(back);
      Assert.Equal(3, back!.Count);
      Assert.Equal(300, back.Grams(2));
      Assert.Equal("ee", back.Country);
      Assert.Null(Co2IntensityParser.DeserializeCache(Encoding.UTF8.GetBytes("{\"version\":2}")));
      Assert.Null(Co2IntensityParser.DeserializeCache(Encoding.UTF8.GetBytes("garbage")));
      // Another country's values are not kept.
      Co2IntensityTable other = a.Merge(new Co2IntensityTable("de", now, new long[] { 14400 }, new double[] { 400 }), DateTime.UnixEpoch);
      Assert.Equal(1, other.Count);
      Assert.Equal("de", other.Country);
    }

    // ---- the yearly table ------------------------------------------------------------

    [Fact]
    public void TheYearlyTableMatchesTheSourceData() {
      // The rows of Ember's data (via Our World in Data) the table was built from.
      Dictionary<string, string> alpha3 = new Dictionary<string, string> {
        ["AUT"] = "AT", ["BIH"] = "BA", ["BEL"] = "BE", ["BGR"] = "BG", ["CHE"] = "CH", ["CYP"] = "CY", ["CZE"] = "CZ",
        ["DEU"] = "DE", ["DNK"] = "DK", ["EST"] = "EE", ["ESP"] = "ES", ["FIN"] = "FI", ["FRA"] = "FR", ["GBR"] = "GB",
        ["GEO"] = "GE", ["GRC"] = "GR", ["HRV"] = "HR", ["HUN"] = "HU", ["IRL"] = "IE", ["ISL"] = "IS", ["ITA"] = "IT",
        ["LTU"] = "LT", ["LUX"] = "LU", ["LVA"] = "LV", ["MDA"] = "MD", ["MNE"] = "ME", ["MKD"] = "MK", ["MLT"] = "MT",
        ["NLD"] = "NL", ["NOR"] = "NO", ["POL"] = "PL", ["PRT"] = "PT", ["ROU"] = "RO", ["SRB"] = "RS", ["SWE"] = "SE",
        ["SVN"] = "SI", ["SVK"] = "SK", ["TUR"] = "TR", ["UKR"] = "UA", ["USA"] = "US", ["CAN"] = "CA", ["MEX"] = "MX",
        ["BRA"] = "BR", ["ARG"] = "AR", ["CHL"] = "CL", ["AUS"] = "AU", ["NZL"] = "NZ", ["JPN"] = "JP", ["KOR"] = "KR",
        ["TWN"] = "TW", ["CHN"] = "CN", ["IND"] = "IN", ["SGP"] = "SG", ["ZAF"] = "ZA", ["OWID_WRL"] = "WORLD", [""] = "EU"
      };
      int checkedRows = 0;
      foreach (string line in Fixture("owid-carbon-intensity-electricity-latest.csv").Split('\n')) {
        if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal) || line.StartsWith("entity,", StringComparison.Ordinal))
          continue;
        string[] f = line.Split(',');
        string code = alpha3[f[1]];
        int year = int.Parse(f[2], CultureInfo.InvariantCulture);
        double grams = double.Parse(f[3], CultureInfo.InvariantCulture);
        Co2Factor factor = code == "WORLD" ? Co2Factors.World : Co2Factors.Find(code)!;
        Assert.True(factor != null, code);
        Assert.Equal(year, factor.Year);
        Assert.InRange(factor.GramsPerKWh, grams - 0.5, grams + 0.5);
        checkedRows++;
      }
      Assert.Equal(Co2Factors.All.Count + 1, checkedRows);
    }

    [Fact]
    public void CountriesResolveFromTheSettingTheAreaOrTheRegion() {
      Assert.Equal("DE", Co2Factors.CountryOfArea("DE-LU"));
      Assert.Equal("SE", Co2Factors.CountryOfArea("SE3"));
      Assert.Equal("IT", Co2Factors.CountryOfArea("IT-North"));
      Assert.Equal("FR", Co2Factors.ResolveCountry("fr", PriceMode.Spot, "EE", "US"));
      Assert.Equal("GB", Co2Factors.ResolveCountry("UK", PriceMode.None, null, "US"));
      Assert.Equal("EE", Co2Factors.ResolveCountry("", PriceMode.Spot, "EE", "US"));
      Assert.Equal("US", Co2Factors.ResolveCountry("", PriceMode.Fixed, "EE", "US"));
      Assert.Equal("US", Co2Factors.ResolveCountry("XX", PriceMode.Fixed, null, "us"));
      Assert.Same(Co2Factors.World, Co2Factors.For("ZZ"));
      Assert.Equal(319, Co2Factors.For("ee").GramsPerKWh);
      Assert.Equal("uk", Co2Service.EnergyChartsCountry("GB"));
      Assert.True(Co2Service.HasHourly("EE"));
      Assert.True(Co2Service.HasHourly("GB"));
      Assert.False(Co2Service.HasHourly("US"));
    }

    // ---- formatting ------------------------------------------------------------------

    [Fact]
    public void MassesKilometresAndTheBasisReadPlainly() {
      Assert.Equal("850 g", Co2Format.Mass(849.6));
      Assert.Equal("4.2 kg", Co2Format.Mass(4210));
      Assert.Equal("42 kg", Co2Format.Mass(42100));
      Assert.Equal("1.3 t", Co2Format.Mass(1300000));
      Assert.Equal("under 1 km", Co2Format.Kilometres(0.4));
      Assert.Equal("17 km", Co2Format.Kilometres(16.9));
      // 400 g per mile.
      Assert.Equal(248.5, Co2Format.CarGramsPerKm, 1);
      Assert.Equal(16.9, Co2Report.CarKilometres(4200), 1);
      Co2Report r = new Co2Report { Mode = Co2Mode.Average, Country = "EE", CountryName = "Estonia", AverageGramsPerKWh = 319, AverageYear = 2025 };
      Assert.Equal("Estonia's grid, 319 g/kWh on average in 2025 (Ember)", Co2Format.Basis(r));
      Co2Report w = new Co2Report { Mode = Co2Mode.Average, Country = "WORLD", CountryName = "the world", AverageGramsPerKWh = 458, AverageYear = 2025 };
      Assert.StartsWith("The world average, 458", Co2Format.Basis(w));
      Co2Report h = new Co2Report { Mode = Co2Mode.Hourly, Country = "DE", CountryName = "Germany", AverageGramsPerKWh = 330, AverageYear = 2025 };
      Assert.Contains("hour by hour from Energy-Charts", Co2Format.Basis(h));
    }

    // ---- the estimate in the energy engine --------------------------------------------

    private static EnergyRig Metered(string mode, out DateTime start) {
      start = EnergyRig.Local(2026, 11, 20, 10);
      EnergyRig rig = new EnergyRig(start);
      rig.AddMeteredPsu(100);
      rig.Settings.SetValue(Co2Service.ModeSetting, mode);
      rig.Settings.SetValue(Co2Service.CountrySetting, "EE");
      return rig;
    }

    [Fact]
    public void YearlyAverageModeMultipliesEnergyByTheCountryFactor() {
      using (EnergyRig rig = Metered("average", out DateTime start)) {
        rig.Run(start.AddHours(2));
        EnergyReport report = rig.Service.Report();
        Assert.NotNull(report.Co2);
        Co2Report co2 = report.Co2!;
        double kWh = report.Today!.KWh;
        Assert.Equal(0.2, kWh, 2);
        Assert.Equal(kWh * 319, co2.Today, 3);
        Assert.Equal(co2.Today, co2.ThisMonth, 6);
        Assert.Equal(co2.Today, co2.AllTime, 6);
        Assert.Equal(0, co2.Yesterday);
        Assert.Equal("EE", co2.Country);
        Assert.Equal(Co2Mode.Average, co2.Mode);
        Assert.Equal(0, co2.HourlyShareThisMonth);
        Assert.Equal(31.9, co2.GramsPerHourNow!.Value, 1);   // 100 W for an hour at 319 g/kWh
        Assert.Equal(31.9, co2.GramsPerHourOfUse!.Value, 0);
        Assert.Single(co2.Months);
        Assert.Equal("2026-11", co2.Months[0].Key);
        Assert.Empty(rig.Requests);   // no network in average mode
      }
    }

    [Fact]
    public void OffModeLeavesTheEstimateOut() {
      using (EnergyRig rig = Metered("off", out DateTime start)) {
        rig.Run(start.AddMinutes(10));
        EnergyReport report = rig.Service.Report();
        Assert.Null(report.Co2);
        string json = Encoding.UTF8.GetString(EnergyFormat.ToUtf8Bytes(report));
        Assert.Contains("\"co2\": null", json);
        Assert.DoesNotContain("CO₂", EnergyFormat.ToMarkdown(report));
      }
    }

    [Fact]
    public async System.Threading.Tasks.Task HourlyModeUsesEachHoursIntensityAndFallsBackToTheAverage() {
      using (EnergyRig rig = Metered("hourly", out DateTime start)) {
        long h0 = (long)(start - DateTime.UnixEpoch).TotalSeconds;
        // Two known hours (quarter hours averaged), the third unknown.
        rig.Answer = uri => "{\"unix_seconds\":[" + h0 + "," + (h0 + 900) + "," + (h0 + 3600) + "],\"co2eq\":[90,110,300]," +
          "\"co2eq_forecast\":[null,null,null],\"deprecated\":false}";
        rig.Run(start.AddHours(3));
        await rig.Service.Co2.RefreshAsync(CancellationToken.None);
        Assert.Single(rig.Requests);
        string query = rig.Requests[0].Query;
        Assert.StartsWith("https://api.energy-charts.info/co2eq?country=ee&start=", rig.Requests[0].AbsoluteUri);
        // Only the country and the time range are sent.
        Assert.Equal(3, query.TrimStart('?').Split('&').Length);
        EnergyReport report = rig.Service.Report();
        Co2Report co2 = report.Co2!;
        // 0.1 kWh at 100 g, 0.1 kWh at 300 g, 0.1 kWh at the 319 g average (and a sliver of the fourth hour).
        double sliver = (report.Today!.KWh - 0.3) * 319;
        Assert.Equal(10 + 30 + 31.9 + sliver, co2.Today, 1);
        Assert.InRange(co2.HourlyShareThisMonth, 0.6, 0.7);
        Assert.Equal(Co2Format.HourlySourceName, co2.HourlySource);
        Assert.False(co2.CurrentIsHourly);
        Assert.Null(co2.Problem);
        // Asked again within the hour: no second download.
        await rig.Service.Co2.RefreshAsync(CancellationToken.None);
        Assert.Single(rig.Requests);
        Assert.True(File.Exists(rig.Service.Co2.CacheFilePath));
      }
    }

    [Fact]
    public async System.Threading.Tasks.Task HourlyFailuresKeepTheAverageAndSayWhy() {
      using (EnergyRig rig = Metered("hourly", out DateTime start)) {
        rig.Answer = uri => throw new System.Net.Http.HttpRequestException("offline");
        rig.Run(start.AddMinutes(30));
        await rig.Service.Co2.RefreshAsync(CancellationToken.None);
        Co2Report co2 = rig.Service.Report().Co2!;
        Assert.Contains("yearly average", co2.Problem);
        Assert.Equal(rig.Service.Report().Today!.KWh * 319, co2.Today, 3);
      }
    }

    [Fact]
    public void TheApiAndExportCarryTheEstimateWithItsBasis() {
      using (EnergyRig rig = Metered("average", out DateTime start)) {
        rig.Run(start.AddHours(1));
        EnergyReport report = rig.Service.Report();
        using (JsonDocument doc = JsonDocument.Parse(EnergyFormat.ToUtf8Bytes(report))) {
          JsonElement co2 = doc.RootElement.GetProperty("co2");
          Assert.True(co2.GetProperty("estimate").GetBoolean());
          Assert.Equal("average", co2.GetProperty("mode").GetString());
          Assert.Equal("EE", co2.GetProperty("country").GetString());
          Assert.Equal(319, co2.GetProperty("averageGramsPerKWh").GetDouble());
          Assert.Equal(2025, co2.GetProperty("averageYear").GetInt32());
          Assert.Contains("Ember", co2.GetProperty("averageSource").GetString());
          Assert.True(co2.GetProperty("periods").GetProperty("today").GetDouble() > 30);
          Assert.True(co2.GetProperty("carKmThisMonth").GetDouble() > 0);
          Assert.Equal(1, co2.GetProperty("months").GetArrayLength());
        }
        string md = EnergyFormat.ToMarkdown(report);
        Assert.Contains("CO₂ (estimate)", md);
        Assert.Contains("319 g/kWh", md);
      }
    }

    [Fact]
    public void TheTrustPageListsTheHourlyDownload() {
      List<TrustLine> lines = TrustCenter.Network(new TrustState { Co2HourlyOn = true, Co2Country = "EE" });
      TrustLine line = lines.Single(l => l.Title == "Grid CO₂ intensity");
      Assert.True(line.Active);
      Assert.Contains("api.energy-charts.info", line.Detail);
      Assert.False(TrustCenter.Network(new TrustState()).Single(l => l.Title == "Grid CO₂ intensity").Active);
      Assert.Equal("Nothing else", lines.Last().Title);
    }
  }
}
