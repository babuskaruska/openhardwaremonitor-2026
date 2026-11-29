/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Health;
using Xunit;
using Xunit.Abstractions;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Months of simulated use (10 s steps, 15 hours a day) fed through the
  /// engine with an injected clock. Healthy cases must never raise Watch: no
  /// false alarms from seasons, weather, workload changes, fan curves, sleep
  /// or clock changes. Degradations must be found, and in time.
  /// </summary>
  public class CoolingHealthSimulationTests {

    private readonly ITestOutputHelper output;

    public CoolingHealthSimulationTests(ITestOutputHelper output) {
      this.output = output;
    }

    private static readonly DateTime Winter = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Spring = new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Summer = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    private const string Cpu = "cpu:";
    private const string Gpu = "gpu:";

    /// <summary>A degradation ramp: 0 until <paramref name="from"/>, then linear to <paramref name="amount"/>.</summary>
    private static Func<int, double> Ramp(int from, int to, double amount, double start = 1) {
      return day => start + amount * Math.Max(0, Math.Min(1, (day - from) / (double)(to - from)));
    }

    private void Dump(CoolingSimulation sim) {
      foreach (string alarm in sim.Alarms().Take(12))
        output.WriteLine(alarm);
      foreach (ComponentHealth c in sim.Last.Components) {
        output.WriteLine(c.Id + " " + c.Verdict + " present=" + c.IsPresent + " " + c.Summary + " (" + c.Learning.Text + ")");
        foreach (CoolingBandHealth b in c.Bands)
          output.WriteLine("  " + b.Band + " " + b.Verdict + " ref " + b.Reference + " base " + b.BaselineDays +
            " recent " + b.RecentDays + " rise " + b.BaselineRise.ToString("0.0") + " -> " + b.RecentRise.ToString("0.0") +
            " R " + b.BaselineResistance.ToString("0.000") + " -> " + b.RecentResistance.ToString("0.000") +
            " fan " + b.BaselineFanRpm.ToString("0") + " -> " + b.RecentFanRpm.ToString("0"));
        foreach (CoolingFinding f in c.Findings)
          output.WriteLine("  * " + f.Kind + ": " + f.Message);
      }
    }

    private static ComponentHealth Component(CoolingReport report, string prefix) {
      return report.Components.First(c => c.Id.StartsWith(prefix, StringComparison.Ordinal));
    }

    // ---- healthy machines -------------------------------------------------------

    [Fact]
    public void HealthyPcThroughTheSeasonsNeverAlarms() {
      SimPc pc = new SimPc(1);
      pc.AddHotSpot();
      using (CoolingSimulation sim = new CoolingSimulation(pc, Winter)) {
        sim.Run(365);
        Dump(sim);
        Assert.Empty(sim.Alarms());
        Assert.Equal("System 1", sim.Last.AmbientSensorName);
        ComponentHealth cpu = Component(sim.Last, Cpu);
        Assert.Equal(CoolingVerdict.Good, cpu.Verdict);
        Assert.Equal(CoolingReference.Ambient, cpu.Band(LoadBand.Idle).Reference);
        Assert.True(cpu.Learning.Ready);
        Assert.Equal("CPU Fan", cpu.FanName);
        Assert.Equal("GPU Hot Spot", Component(sim.Last, Gpu).SecondaryName);
        // Weekly trends cover the year; summer's room is warmer, the rise is not.
        CoolingTrend idle = cpu.Trends[(int)LoadBand.Idle];
        Assert.InRange(idle.Weeks.Count, 50, 54);
        CoolingTrendPoint january = idle.Weeks[1], july = idle.Weeks[27];
        Assert.True(july.MeanAmbient - january.MeanAmbient > 6);
        Assert.InRange(july.MeanRise - january.MeanRise, -2, 2);
        Assert.Equal(5, sim.Last.Components.Count);

        // A year of history: file size and the cost of an evaluation.
        Assert.True(sim.Service.Save());
        long bytes = new System.IO.FileInfo(sim.Service.FilePath).Length;
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 5; i++)
          sim.Service.Evaluate();
        output.WriteLine("history file after a year: " + (bytes / 1024) + " KB; evaluation " +
          (watch.Elapsed.TotalMilliseconds / 5).ToString("0.0") + " ms");
        Assert.InRange(bytes, 100_000, 5_000_000);
      }
    }

    [Theory]
    [InlineData(21)]
    [InlineData(22)]
    [InlineData(23)]
    public void HealthyPcsInHarsherWeatherNeverAlarm(int seed) {
      // Bigger weather swings, a room sensor that reads up to ±3 °C off from
      // day to day, a hotter summer (16 to 32 °C), and shorter days at the PC.
      SimPc pc = new SimPc(seed) {
        WeatherSigma = 2.5,
        AmbientNoise = 1.5,
        SeasonMean = 24,
        SeasonAmplitude = 8,
        DayCycle = 3
      };
      using (CoolingSimulation sim = new CoolingSimulation(pc, Winter.AddDays(seed))) {
        Random random = new Random(seed);
        sim.Session = day => random.NextDouble() < 0.15 ? null : (17 + random.Next(0, 3), 23);
        sim.Run(365);
        Dump(sim);
        Assert.Empty(sim.Alarms());
      }
    }

    [Fact]
    public void WorkloadMixChangesDoNotAlarm() {
      SimPc pc = new SimPc(2) {
        // After two months: heavier instructions in renders, a CPU-hungry
        // game, and far more light work and rendering than before.
        RenderPower = day => day < 60 ? 1 : 1.25,
        GamingCpuLoad = day => day < 60 ? 38 : 58,
        Mix = day => day < 60 ? new[] { 0.35, 0.35, 0.15, 0.15 } : new[] { 0.15, 0.45, 0.1, 0.3 }
      };
      using (CoolingSimulation sim = new CoolingSimulation(pc, Spring)) {
        sim.Run(200);
        Dump(sim);
        Assert.Empty(sim.Alarms());
      }
    }

    [Fact]
    public void MissingAmbientSensorFallsBackWithoutFalseAlarms() {
      SimPc pc = new SimPc(3, ambientSensors: false);
      using (CoolingSimulation sim = new CoolingSimulation(pc, Winter)) {
        sim.Run(365);
        Dump(sim);
        Assert.Empty(sim.Alarms());
        Assert.False(sim.Last.AmbientKnown);
        ComponentHealth cpu = Component(sim.Last, Cpu);
        Assert.Equal(CoolingVerdict.Good, cpu.Verdict);
        Assert.Equal(CoolingReference.OtherComponents, cpu.Band(LoadBand.Idle).Reference);
      }
    }

    // ---- degradations -----------------------------------------------------------

    [Fact]
    public void GradualDustIsFoundBeforeItGetsBad() {
      // From day 30, the CPU and GPU coolers lose 25 % over four months.
      SimPc pc = new SimPc(4) {
        CpuResistance = Ramp(30, 150, 0.25),
        GpuResistance = Ramp(30, 150, 0.25)
      };
      using (CoolingSimulation sim = new CoolingSimulation(pc, Spring)) {
        sim.Run(90);
        sim.Restart();   // the history survives an application restart
        sim.Run(90);
        Dump(sim);
        int watch = sim.FirstDay(Cpu, CoolingVerdict.Watch);
        int worse = sim.FirstDay(Cpu, CoolingVerdict.Worse);
        output.WriteLine("CPU watch day " + watch + ", worse day " + worse +
          "; GPU watch " + sim.FirstDay(Gpu, CoolingVerdict.Watch) + ", worse " + sim.FirstDay(Gpu, CoolingVerdict.Worse));
        Assert.InRange(watch, 60, 120);
        Assert.InRange(worse, watch, 170);
        Assert.InRange(sim.FirstDay(Gpu, CoolingVerdict.Watch), 60, 130);
        CoolingFinding finding = Component(sim.Last, Cpu).Findings.First(f => f.Kind == CoolingFindingKind.Worse);
        Assert.Equal(CoolingMetric.ThermalResistance, finding.Metric);
        Assert.Contains("hotter per watt", finding.Message);
        // Nothing else on the machine changed.
        Assert.DoesNotContain(sim.Alarms(), a => a.Contains("drive:") || a.Contains("chipset:"));
      }
    }

    [Fact]
    public void SuddenPasteFailureIsWorseWithinDays() {
      SimPc pc = new SimPc(5) {
        CpuContact = day => day < 60 ? 0 : 9,
        CpuResistance = day => day < 60 ? 1 : 1.3
      };
      using (CoolingSimulation sim = new CoolingSimulation(pc, Spring)) {
        sim.Run(75);
        Dump(sim);
        Assert.DoesNotContain(sim.Reports, r => r.Day < 60 && r.Report.Verdict >= CoolingVerdict.Watch);
        int worse = sim.FirstDay(Cpu, CoolingVerdict.Worse);
        Assert.InRange(worse, 60, 63);
        ComponentHealth cpu = Component(sim.Last, Cpu);
        CoolingFinding idle = cpu.Findings.First(f => f.Metric == CoolingMetric.TemperatureRise);
        Assert.Equal(CoolingVerdict.Worse, idle.Verdict);
        Assert.Matches(@"^Processor idles \d+ °C warmer above room temperature than in your first week " +
          @"\(baseline \d+ °C over room, now \d+ °C\)\.", idle.Message);
        Assert.InRange(idle.Change, 8, 13);
      }
    }

    [Fact]
    public void CloggedCoolerWithASteepFanCurveIsFound() {
      // A steep fan curve hides part of the loss in fan speed; °C per watt
      // still shows it.
      SimPc pc = new SimPc(6) {
        CpuCurveSlope = 6,
        CpuAirflow = Ramp(40, 130, -0.4)
      };
      using (CoolingSimulation sim = new CoolingSimulation(pc, Spring)) {
        sim.Run(150);
        Dump(sim);
        Assert.DoesNotContain(sim.Reports, r => r.Day < 50 && r.Report.Verdict >= CoolingVerdict.Watch);
        Assert.InRange(sim.FirstDay(Cpu, CoolingVerdict.Watch), 50, 130);
        Assert.Contains(Component(sim.Last, Cpu).Findings, f => f.Metric == CoolingMetric.ThermalResistance);
      }
    }

    [Fact]
    public void FanWorkingHarderAtTheSameTemperatureIsWatched() {
      // Fan software holds 84 °C under load: as the cooler clogs, the
      // temperature stays and the fan speeds up.
      SimPc pc = new SimPc(13) {
        CpuFanTarget = 84,
        SeasonAmplitude = 2,
        CpuAirflow = Ramp(35, 95, -0.25)
      };
      using (CoolingSimulation sim = new CoolingSimulation(pc, Winter)) {
        sim.Run(110);
        Dump(sim);
        Assert.DoesNotContain(sim.Reports, r => r.Day < 45 && r.Report.Verdict >= CoolingVerdict.Watch);
        Assert.Contains(sim.Reports, r => Component(r.Report, Cpu).Findings.Any(
          f => f.Metric == CoolingMetric.FanSpeedAtTemperature));
      }
    }

    [Fact]
    public void WornFanBearingIsWatched() {
      // The fan turns slower at the same setting.
      SimPc pc = new SimPc(7) {
        CpuFanHealth = Ramp(40, 100, -0.3)
      };
      using (CoolingSimulation sim = new CoolingSimulation(pc, Spring)) {
        sim.Run(120);
        Dump(sim);
        Assert.Contains(Component(sim.Last, Cpu).Findings, f => f.Metric == CoolingMetric.FanSpeedAtDuty);
        Assert.DoesNotContain(sim.Reports, r => r.Day < 50 && r.Report.Verdict >= CoolingVerdict.Watch);
      }
    }

    [Fact]
    public void GpuPasteDryingWidensTheHotSpotGap() {
      SimPc pc = new SimPc(8) {
        GpuHotSpotFactor = Ramp(40, 100, 1.2)
      };
      pc.AddHotSpot();
      using (CoolingSimulation sim = new CoolingSimulation(pc, Spring)) {
        sim.Run(110);
        Dump(sim);
        Assert.Contains(Component(sim.Last, Gpu).Findings, f => f.Metric == CoolingMetric.HotSpotGap);
        Assert.Equal(CoolingVerdict.Worse, Component(sim.Last, Gpu).Verdict);
      }
    }

    [Fact]
    public void DustWithoutAmbientSensorIsStillFound() {
      SimPc pc = new SimPc(9, ambientSensors: false) {
        CpuResistance = Ramp(30, 150, 0.25)
      };
      using (CoolingSimulation sim = new CoolingSimulation(pc, Summer)) {
        sim.Run(170);
        Dump(sim);
        int watch = sim.FirstDay(Cpu, CoolingVerdict.Watch);
        Assert.InRange(watch, 60, 140);
        Assert.Contains(Component(sim.Last, Cpu).Findings, f => f.Metric == CoolingMetric.ThermalResistance &&
          f.Reference == CoolingReference.SameDayIdle);
      }
    }

    // ---- baseline reset ---------------------------------------------------------

    [Fact]
    public void RepasteAndBaselineResetShowTheImprovement() {
      bool repasted = false;
      SimPc pc = new SimPc(10) {
        CpuContact = day => day >= 40 && !repasted ? 9 : 0,
        CpuResistance = day => day >= 40 && !repasted ? 1.3 : 1
      };
      using (CoolingSimulation sim = new CoolingSimulation(pc, Spring)) {
        sim.Run(60);
        Assert.Equal(CoolingVerdict.Worse, Component(sim.Last, Cpu).Verdict);
        repasted = true;
        sim.Service.SetBaseline(null, "New thermal paste");
        Assert.Equal(CoolingVerdict.Learning, Component(sim.Service.Evaluate(), Cpu).Verdict);
        sim.Run(20);
        Dump(sim);
        // While the new baseline is learned there is nothing to alarm about.
        Assert.DoesNotContain(sim.Reports.Where(r => r.Day >= 60), r => Component(r.Report, Cpu).Verdict >= CoolingVerdict.Watch);
        ComponentHealth cpu = Component(sim.Last, Cpu);
        Assert.True(cpu.Learning.FromUser);
        CoolingFinding after = cpu.Findings.First(f => f.Kind == CoolingFindingKind.AfterBaselineReset);
        Assert.InRange(after.Change, -13, -6);
        Assert.Contains("(New thermal paste)", after.Message);
        Assert.Contains("cooler above room temperature", after.Message);
        Assert.Contains(sim.Last.Events, e => e.Kind == CoolingEventKind.BaselineReset && e.Note == "New thermal paste");
        Assert.Equal(CoolingVerdict.Good, Component(sim.Last, Cpu).Verdict);
      }
    }

    // ---- hardware and clock changes ---------------------------------------------

    [Fact]
    public void SensorsAppearingAndDisappearingKeepTheirHistory() {
      SimPc pc = new SimPc(11);
      // Base tier first: no processor temperatures, no motherboard sensors.
      pc.Computer.Remove(pc.Board);
      ISensor coreMax = pc.Cpu.Sensors.First(s => s.Name == "CPU Core Max");
      pc.Cpu.Remove(pc.CpuTemp);
      pc.Cpu.Remove(coreMax);
      using (CoolingSimulation sim = new CoolingSimulation(pc, Spring)) {
        sim.BeforeDay = day => {
          if (day == 10) {
            pc.Computer.Add(pc.Board);
            pc.CpuTemp = pc.Cpu.Add("CPU Package", SensorType.Temperature);
            pc.Cpu.Add("CPU Core Max", SensorType.Temperature);
          }
          if (day == 45)
            pc.Computer.Remove(pc.Drive);
        };
        // A driver reset now and then: the graphics card vanishes for an hour.
        sim.Running = now => {
          bool gone = now.Hour == 14 && sim.Day % 3 == 0;
          if (gone)
            pc.Computer.Remove(pc.Gpu);
          else
            pc.Computer.Add(pc.Gpu);
          return true;
        };
        sim.Run(60);
        Dump(sim);
        Assert.Empty(sim.Alarms());
        CoolingReport last = sim.Last;
        ComponentHealth cpu = Component(last, Cpu);
        Assert.Equal(Spring.AddDays(10).Date, cpu.FirstSeen);
        Assert.True(cpu.Learning.Ready);
        Assert.True(Component(last, Gpu).Learning.Ready);
        ComponentHealth drive = Component(last, "drive:");
        Assert.False(drive.IsPresent);
        Assert.Equal(45, drive.DaysRecorded);
        Assert.True(last.AmbientKnown);
        Assert.Equal(last.Components.Count, last.Components.Select(c => c.Id).Distinct().Count());
      }
    }

    [Fact]
    public void SleepDaylightSavingAndClockJumpsAreHarmless() {
      TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");
      SimPc pc = new SimPc(12);
      using (CoolingSimulation sim = new CoolingSimulation(pc, new DateTime(2026, 3, 9, 0, 0, 0, DateTimeKind.Utc), zone)) {
        // Sleep: the app does not run 13:00 to 15:00 on even days.
        sim.Running = now => !(sim.Day % 2 == 0 && now.Hour >= 13 && now.Hour < 15);
        // The clock is set back an hour for an afternoon, then corrected;
        // later it runs a day ahead for an evening.
        sim.ClockOffset = now => sim.Day == 20 && now.Hour >= 12 && now.Hour < 18 ? TimeSpan.FromHours(-1)
          : sim.Day == 30 && now.Hour >= 19 ? TimeSpan.FromDays(1) : TimeSpan.Zero;
        sim.Run(250);   // through both daylight saving changes
        Dump(sim);
        Assert.Empty(sim.Alarms());
        ComponentHealth cpu = Component(sim.Last, Cpu);
        Assert.True(cpu.Learning.Ready);
        Assert.Equal(CoolingVerdict.Good, cpu.Verdict);
        // One record per date, in order, and no day lost or invented.
        Assert.InRange(cpu.DaysRecorded, 249, 251);
      }
    }
  }
}
