/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Linq;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Reports;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class CoolingEfficiencyTests {

    /// <summary>A component with only its heavy band filled in (recent days).</summary>
    internal static ComponentHealth Component(CoolingComponentKind kind, string hardware, double hours, int days,
      double meanTemperature, double meanRise, double power, double fanRpm = double.NaN, double duty = double.NaN,
      double hotSpotGap = double.NaN, double incremental = double.NaN, LoadBand band = LoadBand.Heavy) {
      CoolingBandHealth[] bands = new CoolingBandHealth[4];
      for (int i = 0; i < 4; i++)
        bands[i] = new CoolingBandHealth((LoadBand)i);
      CoolingBandSummary s = new CoolingBandSummary {
        Hours = hours, Days = days, MeanTemperature = meanTemperature, MeanRise = meanRise, MeanPower = power,
        MeanFanRpm = fanRpm, MeanDuty = duty, HotSpotGap = hotSpotGap
      };
      if (!double.IsNaN(meanRise) && !double.IsNaN(power) && power > 0)
        s.Resistance = meanRise / power;
      bands[(int)band].Recent = s;
      bands[(int)band].RecentResistance = incremental;
      return new ComponentHealth {
        Id = kind.ToString().ToLowerInvariant() + ":test", Kind = kind, Name = kind.ToString(), HardwareName = hardware,
        IsPresent = true, Bands = bands, FanName = double.IsNaN(fanRpm) ? null : "CPU Fan"
      };
    }

    // ---- reference table ----------------------------------------------------------------

    [Theory]
    [InlineData("Intel Core i7-14700K", 120, "cpu-desktop")]
    [InlineData("Intel Core i9-14900K", 250, "cpu-high")]
    [InlineData("AMD Ryzen 7 7800X3D", 85, "cpu-dense")]
    [InlineData("AMD Ryzen 5 5600X", 76, "cpu-dense")]
    [InlineData("AMD Ryzen 5 5600G", 70, "cpu-desktop")]
    [InlineData("AMD Ryzen 9 7950X", 230, "cpu-high")]
    [InlineData("Intel Core i7-1260P", 28, "cpu-laptop")]
    [InlineData("AMD Ryzen 7 7840HS", 60, "cpu-laptop")]
    [InlineData("Intel Core Ultra 7 155H", 45, "cpu-laptop")]
    [InlineData("Some processor", 30, "cpu-laptop")]
    [InlineData("Some processor", double.NaN, "cpu-desktop")]
    public void ProcessorClassComesFromNameAndPower(string name, double power, string expected) {
      Assert.Equal(expected, CoolingReferenceTable.Lookup(CoolingComponentKind.Cpu, name, power)!.Id);
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4060", 115, "gpu-low")]
    [InlineData("NVIDIA GeForce RTX 4070 Ti", 270, "gpu-mid")]
    [InlineData("NVIDIA GeForce RTX 4090", 420, "gpu-high")]
    [InlineData("NVIDIA GeForce RTX 4070 Laptop GPU", 110, "gpu-laptop")]
    public void GraphicsClassComesFromNameAndPower(string name, double power, string expected) {
      Assert.Equal(expected, CoolingReferenceTable.Lookup(CoolingComponentKind.Gpu, name, power)!.Id);
    }

    [Fact]
    public void ChipsetAndMemoryHaveNoReference() {
      Assert.Null(CoolingReferenceTable.Lookup(CoolingComponentKind.Chipset, "x", 10));
      Assert.Null(CoolingReferenceTable.Lookup(CoolingComponentKind.Memory, "x", 10));
      Assert.Equal("drive", CoolingReferenceTable.Lookup(CoolingComponentKind.Drive, "x", double.NaN)!.Id);
      Assert.Equal("vrm", CoolingReferenceTable.Lookup(CoolingComponentKind.Vrm, "x", 150)!.Id);
    }

    [Fact]
    public void ScoreFollowsTheAnchors() {
      foreach (CoolingReferenceClass c in CoolingReferenceTable.All) {
        Assert.True(c.Best < c.Excellent && c.Excellent < c.Good && c.Good < c.Fair && c.Fair < c.Zero, c.Id);
        Assert.Equal(100, c.Score(c.Best * 0.5));
        Assert.Equal(85, c.Score(c.Excellent), 6);
        Assert.Equal(65, c.Score(c.Good), 6);
        Assert.Equal(45, c.Score(c.Fair), 6);
        Assert.Equal(0, c.Score(c.Zero * 2));
        // Monotonic: warmer never scores higher.
        double last = 101;
        for (double v = c.Best; v <= c.Zero; v += (c.Zero - c.Best) / 50) {
          double s = c.Score(v);
          Assert.True(s <= last + 1e-9, c.Id);
          last = s;
        }
        foreach (CoolingReferenceRow row in c.Rows)
          Assert.True(row.Low < row.High, c.Id + " " + row.Cooler);
      }
    }

    [Fact]
    public void ClosestCoolerPrefersTheBetterOnOverlap() {
      CoolingReferenceClass c = CoolingReferenceTable.CpuDesktop;
      Assert.Equal("240 mm AIO", c.Closest(0.35)!.Cooler); // in tower 0.32–0.48 and 240 0.26–0.38
      Assert.Equal("360 mm AIO", c.Closest(0.10)!.Cooler);  // below every range: the nearest
      Assert.Equal("stock cooler", c.Closest(1.5)!.Cooler);
      Assert.Equal("tower air cooler", c.Closest(0.45)!.Cooler);
    }

    // ---- the score ---------------------------------------------------------------------

    [Fact]
    public void NoScoreUntilEnoughSteadyLoad() {
      ComponentHealth few = Component(CoolingComponentKind.Cpu, "Intel Core i7-14700K", 0.4, 1, 70, 45, 140);
      CoolingEfficiencyScore s = CoolingEfficiency.Evaluate(few, true)!;
      Assert.False(s.Ready);
      Assert.InRange(s.Progress, 0.39, 0.41);
      Assert.Contains("heavy load", s.ProgressText);
      Assert.Contains("24 min", s.ProgressText);

      // Enough hours but one day only: still learning.
      ComponentHealth oneDay = Component(CoolingComponentKind.Cpu, "Intel Core i7-14700K", 5, 1, 70, 45, 140);
      Assert.False(CoolingEfficiency.Evaluate(oneDay, true)!.Ready);
      Assert.Equal(0.5, CoolingEfficiency.Evaluate(oneDay, true)!.Progress, 6);

      ComponentHealth enough = Component(CoolingComponentKind.Cpu, "Intel Core i7-14700K", CoolingEfficiency.MinHours,
        CoolingEfficiency.MinDays, 70, 45, 140);
      Assert.True(CoolingEfficiency.Evaluate(enough, true)!.Ready);
    }

    [Fact]
    public void ScoreCarriesEvidenceConfidenceAndAdvice() {
      // 0.35 °C/W at 140 W: inside the 240 mm AIO range for a desktop processor (and the tower range, which is worse).
      ComponentHealth c = Component(CoolingComponentKind.Cpu, "Intel Core i7-14700K", 12, 7, 73, 49, 140, 1450, 62);
      CoolingEfficiencyScore s = CoolingEfficiency.Evaluate(c, true)!;
      Assert.True(s.Ready);
      Assert.Equal(EfficiencyRating.Good, s.Rating);
      Assert.InRange(s.Score, 65, 84);
      Assert.Equal(EfficiencyConfidence.High, s.Confidence);
      Assert.Equal(0.35, s.Value, 3);
      Assert.Equal("cpu-desktop", s.Reference!.Id);
      Assert.Equal("240 mm AIO", s.ClosestMatch!.Cooler);
      Assert.StartsWith("Heavy load: 0.35 °C/W above room over 12 h", s.Evidence[0]);
      Assert.Contains("240 mm AIO 0.26–0.38", s.Evidence[1]);
      Assert.Contains("in the range of a 240 mm AIO", s.Evidence[1]);
      Assert.Contains(s.Evidence, e => e.Contains("1,450 RPM"));
      Assert.NotEmpty(s.Improvements);
      Assert.Contains("room temperature from the board", s.Basis);
    }

    [Fact]
    public void ConfidenceDropsWithLessDataOrNoRoomSensor() {
      ComponentHealth medium = Component(CoolingComponentKind.Cpu, "Intel Core i7-14700K", 3, 2, 66, 42, 140);
      Assert.Equal(EfficiencyConfidence.Medium, CoolingEfficiency.Evaluate(medium, true)!.Confidence);
      ComponentHealth low = Component(CoolingComponentKind.Cpu, "Intel Core i7-14700K", 1.2, 2, 66, 42, 140);
      Assert.Equal(EfficiencyConfidence.Low, CoolingEfficiency.Evaluate(low, true)!.Confidence);

      // No room sensor, but the rise over the same day's idle: at most medium.
      ComponentHealth incremental = Component(CoolingComponentKind.Cpu, "Intel Core i7-14700K", 12, 7, 66, double.NaN, 140,
        incremental: 0.28);
      CoolingEfficiencyScore s = CoolingEfficiency.Evaluate(incremental, false)!;
      Assert.Equal(EfficiencyConfidence.Medium, s.Confidence);
      Assert.Equal(0.28, s.Value, 3);
      Assert.Contains("same day's idle", s.Basis);

      // Nothing at all to compare with: the room is assumed, low confidence.
      ComponentHealth assumed = Component(CoolingComponentKind.Cpu, "Intel Core i7-14700K", 12, 7, 66, double.NaN, 140);
      s = CoolingEfficiency.Evaluate(assumed, false)!;
      Assert.Equal(EfficiencyConfidence.Low, s.Confidence);
      Assert.Equal((66 - CoolingEfficiency.AssumedRoom) / 140, s.Value, 6);
      Assert.Contains("assumed", s.Basis);
      Assert.Contains(s.Improvements, i => i.Contains("room temperature"));
    }

    [Fact]
    public void WeakCoolingSaysWhatWouldHelp() {
      // 0.70 °C/W at 100 W: stock-cooler territory.
      ComponentHealth c = Component(CoolingComponentKind.Cpu, "Intel Core i5-13400", 10, 6, 94, 70, 100, 2200, 98);
      CoolingEfficiencyScore s = CoolingEfficiency.Evaluate(c, true)!;
      Assert.Equal(EfficiencyRating.Weak, s.Rating);
      Assert.Equal("stock cooler", s.ClosestMatch!.Cooler);
      Assert.Contains(s.Evidence, e => e.Contains("near full speed"));
      Assert.Contains(s.Improvements, i => i.Contains("larger cooler"));
    }

    [Fact]
    public void HighHotSpotLowersTheGraphicsScore() {
      ComponentHealth normal = Component(CoolingComponentKind.Gpu, "NVIDIA GeForce RTX 4070", 10, 6, 70, 46, 200,
        hotSpotGap: 14);
      ComponentHealth high = Component(CoolingComponentKind.Gpu, "NVIDIA GeForce RTX 4070", 10, 6, 70, 46, 200,
        hotSpotGap: 32);
      CoolingEfficiencyScore a = CoolingEfficiency.Evaluate(normal, true)!, b = CoolingEfficiency.Evaluate(high, true)!;
      Assert.Equal(14, a.Score - b.Score);
      Assert.Contains(b.Evidence, e => e.StartsWith("Hot spot 32 °C above the core: high"));
      Assert.Contains(b.Improvements, i => i.Contains("repaste"));
    }

    [Fact]
    public void DrivesAreScoredInDegreesAboveRoom() {
      ComponentHealth d = Component(CoolingComponentKind.Drive, "Generic NVMe", 8, 5, 52, 27, double.NaN);
      CoolingEfficiencyScore s = CoolingEfficiency.Evaluate(d, true)!;
      Assert.True(s.Ready);
      Assert.Equal("°C", s.Unit);
      Assert.Equal(EfficiencyRating.Fair, s.Rating);
      Assert.Equal("drive without heatsink or airflow", s.ClosestMatch!.Cooler);
      Assert.Contains(s.Improvements, i => i.Contains("heatsink"));
    }

    [Fact]
    public void ProcessorWithoutPowerIsNotScored() {
      ComponentHealth c = Component(CoolingComponentKind.Cpu, "Intel Core i7-14700K", 12, 7, 66, 42, double.NaN);
      CoolingEfficiencyScore s = CoolingEfficiency.Evaluate(c, true)!;
      Assert.False(s.Ready);
      Assert.Contains("power reading", s.ProgressText);
    }

    [Fact]
    public void MediumLoadStandsInWithLowerConfidence() {
      ComponentHealth c = Component(CoolingComponentKind.Cpu, "Intel Core i7-14700K", 20, 10, 60, 36, 90, band: LoadBand.Medium);
      CoolingEfficiencyScore s = CoolingEfficiency.Evaluate(c, true)!;
      Assert.True(s.Ready);
      Assert.Equal(LoadBand.Medium, s.Band);
      Assert.Equal(EfficiencyConfidence.Medium, s.Confidence);
      Assert.Contains(s.Evidence, e => e.StartsWith("Medium load stands in"));

      // Too little power at medium load: not used.
      ComponentHealth light = Component(CoolingComponentKind.Cpu, "Intel Core i7-14700K", 20, 10, 50, 26, 35, band: LoadBand.Medium);
      Assert.False(CoolingEfficiency.Evaluate(light, true)!.Ready);
    }

    [Fact]
    public void ChipsetIsNotScored() {
      ComponentHealth c = Component(CoolingComponentKind.Chipset, "Board", 12, 7, 55, 30, double.NaN);
      Assert.Null(CoolingEfficiency.Evaluate(c, true));
    }

    [Theory]
    [InlineData(100, EfficiencyRating.Excellent)]
    [InlineData(85, EfficiencyRating.Excellent)]
    [InlineData(84, EfficiencyRating.Good)]
    [InlineData(65, EfficiencyRating.Good)]
    [InlineData(64, EfficiencyRating.Fair)]
    [InlineData(45, EfficiencyRating.Fair)]
    [InlineData(44, EfficiencyRating.Weak)]
    [InlineData(0, EfficiencyRating.Weak)]
    public void RatingThresholds(int score, EfficiencyRating rating) {
      Assert.Equal(rating, CoolingEfficiency.RatingFor(score));
    }

    // ---- the health report section ---------------------------------------------------------

    [Fact]
    public void ReportSectionListsScoresAndKeepsOldReportsValid() {
      CoolingReport cooling = new CoolingReport {
        Enabled = true,
        Components = new[] {
          Component(CoolingComponentKind.Cpu, "Intel Core i7-14700K", 12, 7, 66, 42, 140),
          Component(CoolingComponentKind.Gpu, "NVIDIA GeForce RTX 4070", 0.2, 1, 60, 36, 180),
          Component(CoolingComponentKind.Chipset, "Board", 12, 7, 55, 30, double.NaN)
        }
      };
      List<CoolingEfficiencyEntry> entries = CoolingEfficiencySection.Build(cooling)!;
      Assert.Equal(2, entries.Count);
      Assert.NotNull(entries[0].Score);
      Assert.Equal("Learning", entries[1].Rating);
      Assert.Null(entries[1].Score);
      Assert.Equal(HealthConfidence.None, entries[1].Confidence);

      HealthReport report = HealthReportBuilder.Build(new HealthReportInput {
        NowUtc = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc), Cooling = cooling, Id = "HR-TEST"
      });
      report.Seal();
      string html = report.ToHtml();
      Assert.Contains("<h2>Cooling efficiency</h2>", html);
      Assert.Contains("240 mm AIO", html);
      HealthReport parsed = HealthReport.Parse(report.ToJson());
      Assert.True(parsed.VerifyChecksum());
      Assert.Equal(2, parsed.CoolingEfficiency!.Count);

      // A report without the section (as older versions wrote it) keeps its checksum and page.
      HealthReport old = HealthReportBuilder.Build(new HealthReportInput {
        NowUtc = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc), Id = "HR-OLD"
      });
      Assert.Null(old.CoolingEfficiency);
      old.Seal();
      Assert.DoesNotContain("coolingEfficiency", System.Text.Encoding.UTF8.GetString(old.ToJson()));
      Assert.DoesNotContain("Cooling efficiency", old.ToHtml());
      Assert.True(HealthReport.Parse(old.ToJson()).VerifyChecksum());
    }
  }
}
