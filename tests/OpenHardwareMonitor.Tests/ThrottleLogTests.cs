/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Health;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class ThrottleLogTests {

    private static readonly DateTime Start = new DateTime(2026, 11, 29, 18, 0, 0, DateTimeKind.Utc);

    /// <summary>An Intel-like processor and an NVIDIA-like card with their limit flags.</summary>
    private sealed class Rig : IDisposable {
      public readonly SimComputer Computer = new SimComputer();
      public readonly SimHardware Cpu = new SimHardware("Example Core CPU", HardwareType.CPU, "intelcpu", "0");
      public readonly SimHardware Gpu = new SimHardware("Example GeForce GPU", HardwareType.GpuNvidia, "gpu-nvidia", "0");
      public readonly SimSensor CpuThermal, CpuPower, CpuProchot, Package, PackagePower, Pl1, Pl2;
      public readonly SimSensor GpuPowerLimit, GpuThermal, GpuTemperature, GpuPower;
      public readonly string Directory = Path.Combine(Path.GetTempPath(), "ohm-throttle-tests", Guid.NewGuid().ToString("N"));
      public readonly FanTestSettings Settings = new FanTestSettings();
      public ThrottleLogService Service;
      public DateTime Now = Start;
      public string? App = "game.exe";

      public Rig() {
        CpuThermal = Cpu.Add("Thermal Throttling", SensorType.Limit);
        CpuPower = Cpu.Add("Power Limit (PL1/PL2)", SensorType.Limit);
        CpuProchot = Cpu.Add("PROCHOT", SensorType.Limit);
        Package = Cpu.Add("CPU Package", SensorType.Temperature);
        Cpu.Add("CPU Core #1", SensorType.Temperature).Value = 50;
        PackagePower = Cpu.Add("CPU Package", SensorType.Power);
        Pl1 = Cpu.Add("CPU Power Limit PL1", SensorType.Power);
        Pl2 = Cpu.Add("CPU Power Limit PL2", SensorType.Power);
        GpuPowerLimit = Gpu.Add("GPU Power Limit Reached", SensorType.Limit);
        GpuThermal = Gpu.Add("GPU Thermal Slowdown", SensorType.Limit);
        GpuTemperature = Gpu.Add("GPU Core", SensorType.Temperature);
        GpuPower = Gpu.Add("GPU Power", SensorType.Power);
        Gpu.Add("GPU Power Limit", SensorType.Power).Value = 220;
        foreach (SimSensor s in new[] { CpuThermal, CpuPower, CpuProchot, GpuPowerLimit, GpuThermal })
          s.Value = 0;
        Package.Value = 45;
        PackagePower.Value = 20;
        Pl1.Value = 125;
        Pl2.Value = 253;
        GpuTemperature.Value = 40;
        GpuPower.Value = 30;
        Computer.Add(Cpu);
        Computer.Add(Gpu);
        Service = Create();
      }

      public ThrottleLogService Create() {
        return new ThrottleLogService(Computer, Settings, Directory, () => Now, TimeZoneInfo.Utc, () => App);
      }

      /// <summary>Seconds at one sample a second, with something set before each.</summary>
      public void Run(int seconds, Action<int>? each = null) {
        for (int i = 0; i < seconds; i++) {
          each?.Invoke(i);
          Service.Sample();
          Now = Now.AddSeconds(1);
        }
      }

      public void Dispose() {
        try {
          if (System.IO.Directory.Exists(Directory))
            System.IO.Directory.Delete(Directory, true);
        } catch (IOException) {
        }
      }
    }

    [Theory]
    [InlineData("Thermal Throttling", ThrottleReason.Thermal, null)]
    [InlineData("Power Limit (PL1/PL2)", ThrottleReason.Power, null)]
    [InlineData("PROCHOT", ThrottleReason.Prochot, null)]
    [InlineData("Power Limit (PPT)", ThrottleReason.Power, "PPT")]
    [InlineData("Current Limit (TDC)", ThrottleReason.Current, "TDC")]
    [InlineData("Current Limit (EDC)", ThrottleReason.Current, "EDC")]
    [InlineData("Thermal Limit", ThrottleReason.Thermal, null)]
    [InlineData("GPU Power Limit Reached", ThrottleReason.Power, null)]
    [InlineData("GPU Thermal Slowdown", ThrottleReason.Thermal, null)]
    [InlineData("GPU Hardware Slowdown", ThrottleReason.Hardware, null)]
    [InlineData("Reliability Voltage", ThrottleReason.Other, "Reliability Voltage")]
    public void LimitFlagsAreClassifiedByName(string name, ThrottleReason reason, string? detail) {
      (ThrottleReason r, string? d) = ThrottleLogService.Classify(name);
      Assert.Equal(reason, r);
      Assert.Equal(detail, d);
    }

    [Fact]
    public void APowerLimitedStretchIsLoggedWithPl1AndTheApp() {
      using (new CultureScope("en-US"))
      using (Rig rig = new Rig()) {
        rig.Run(30);
        rig.Run(240, i => {
          rig.CpuPower.Value = 1;
          rig.PackagePower.Value = 124 + i % 3;
          rig.Package.Value = 80 + i % 10;
        });
        rig.CpuPower.Value = 0;
        rig.PackagePower.Value = 20;
        rig.Run(30);
        ThrottleReport report = rig.Service.Evaluate();
        ThrottleSummary s = Assert.Single(report.TodaySummary);
        Assert.Equal(ThrottleDevice.Cpu, s.Device);
        Assert.Equal(ThrottleReason.Power, s.Reason);
        Assert.Equal("PL1", s.Detail);
        Assert.Equal(240, s.Seconds, 0);
        Assert.Equal(89, s.PeakTemperature);
        Assert.Equal(126, s.PeakPower);
        Assert.Equal("CPU power-limited 4 min (PL1) during 'game.exe'", s.Sentence);
        Assert.False(s.IsConcern);
        Assert.Equal(1, report.EpisodeCount);
      }
    }

    [Fact]
    public void BoostAtPl2IsToldApart() {
      using (Rig rig = new Rig()) {
        rig.Run(40, _ => {
          rig.CpuPower.Value = 1;
          rig.PackagePower.Value = 250;
        });
        rig.CpuPower.Value = 0;
        rig.Run(20);
        Assert.Equal("PL2", rig.Service.Evaluate().TodaySummary.Single().Detail);
      }
    }

    [Fact]
    public void ShortGapsMergeAndBlipsAreDropped() {
      using (Rig rig = new Rig()) {
        // On 20 s, off 5 s, on 20 s: one episode of 40 s.
        rig.Run(45, i => rig.GpuPowerLimit.Value = i < 20 || i >= 25 ? 1 : 0);
        rig.GpuPowerLimit.Value = 0;
        rig.Run(20);
        // A two-second blip is not an episode.
        rig.Run(2, _ => rig.GpuPowerLimit.Value = 1);
        rig.GpuPowerLimit.Value = 0;
        rig.Run(20);
        ThrottleReport report = rig.Service.Evaluate();
        Assert.Equal(1, report.EpisodeCount);
        ThrottleSummary s = report.TodaySummary.Single();
        Assert.Equal(ThrottleDevice.Gpu, s.Device);
        Assert.Equal(40, s.Seconds, 0);
        Assert.Equal("GPU power-limited 40 s during 'game.exe'", s.Sentence);
      }
    }

    [Fact]
    public void HeatComesFirstAndCountsAsAConcern() {
      using (Rig rig = new Rig()) {
        rig.Run(600, i => {
          rig.GpuPowerLimit.Value = 1;
          rig.GpuThermal.Value = i >= 300 ? 1 : 0;
          rig.GpuTemperature.Value = 70 + i / 20f;
        });
        rig.GpuPowerLimit.Value = 0;
        rig.GpuThermal.Value = 0;
        rig.Run(20);
        ThrottleReport report = rig.Service.Evaluate();
        Assert.Equal(2, report.TodaySummary.Count);
        Assert.Equal(ThrottleReason.Thermal, report.TodaySummary[0].Reason);
        Assert.True(report.TodaySummary[0].IsConcern);
        Assert.Equal(300, report.ConcernSeconds7Days, 0);
        Assert.Equal(300, report.Daily[report.Daily.Count - 1].ConcernSeconds, 0);
        Assert.Equal(900, report.Daily[report.Daily.Count - 1].GpuSeconds, 0);
      }
    }

    [Fact]
    public void WithoutAThermalFlagTheTemperatureLimitCounts() {
      using (Rig rig = new Rig()) {
        rig.Cpu.Remove(rig.CpuThermal);
        rig.Service = rig.Create();
        rig.Service.TemperatureLimit = _ => 100;
        rig.Run(60, i => rig.Package.Value = i >= 10 && i < 50 ? 99.5f : 85);
        rig.Run(20);
        ThrottleReport report = rig.Service.Evaluate();
        ThrottleSummary s = report.TodaySummary.Single();
        Assert.Equal(ThrottleReason.Thermal, s.Reason);
        Assert.Equal(40, s.Seconds, 0);
        Assert.Contains(report.Watched, w => w.Contains("from its temperature limit"));
      }
    }

    [Fact]
    public void ALongGapEndsTheEpisode() {
      using (Rig rig = new Rig()) {
        rig.Run(30, _ => rig.CpuProchot.Value = 1);
        rig.Now = rig.Now.AddMinutes(30);   // sleep with the flag still set
        rig.Run(30);
        rig.CpuProchot.Value = 0;
        rig.Run(20);
        ThrottleReport report = rig.Service.Evaluate();
        Assert.Equal(2, report.EpisodeCount);
        Assert.All(report.Recent, e => Assert.Equal(ThrottleReason.Prochot, e.Reason));
        Assert.Equal("CPU slowed by the board (PROCHOT) 1 min during 'game.exe'", report.TodaySummary.Single().Sentence);
      }
    }

    [Fact]
    public void TheAppIsLeftOutWhenNotWanted() {
      using (Rig rig = new Rig()) {
        rig.Service.RecordApps = false;
        rig.Run(20, _ => rig.CpuPower.Value = 1);
        rig.CpuPower.Value = 0;
        rig.Run(20);
        Assert.Null(rig.Service.Evaluate().Recent.Single().App);
        Assert.Equal("false", rig.Settings.GetValue(ThrottleLogService.RecordAppsSetting, ""));
      }
    }

    [Fact]
    public void AnEpisodeInProgressIsReportedAndSavedAtClose() {
      using (Rig rig = new Rig()) {
        rig.Run(90, _ => rig.CpuPower.Value = 1);
        Assert.Equal(90, rig.Service.Evaluate().TodaySummary.Single().Seconds, 0);
        Assert.True(rig.Service.Close());
        rig.Service = rig.Create();
        rig.Service.Load();
        Assert.Null(rig.Service.LoadProblem);
        ThrottleReport report = rig.Service.Evaluate();
        Assert.Equal(1, report.EpisodeCount);
        ThrottleEvent e = report.Recent.Single();
        Assert.Equal(90, e.Seconds, 0);
        Assert.Equal("game.exe", e.App);
        Assert.Equal("Example Core CPU", e.HardwareName);
      }
    }

    [Fact]
    public void OldEpisodesArePrunedAndTheLogIsCapped() {
      using (Rig rig = new Rig()) {
        rig.Now = Start.AddDays(-100);
        rig.Run(10, _ => rig.CpuPower.Value = 1);
        rig.CpuPower.Value = 0;
        rig.Run(20);
        rig.Now = Start;
        // Episodes of 4 s every 15 s: more than the cap.
        for (int i = 0; i < ThrottleLogService.MaxEpisodes + 20; i++) {
          rig.Run(4, _ => rig.GpuPowerLimit.Value = 1);
          rig.GpuPowerLimit.Value = 0;
          rig.Run(11);
        }
        ThrottleReport report = rig.Service.Maintain();
        Assert.Equal(ThrottleLogService.MaxEpisodes, report.EpisodeCount);
        Assert.All(report.Recent, e => Assert.Equal(ThrottleDevice.Gpu, e.Device));
      }
    }

    [Fact]
    public void SamplingIsAllocationFreeBetweenEpisodeEdges() {
      using (Rig rig = new Rig()) {
        rig.Run(5);
        rig.CpuPower.Value = 1;
        rig.Run(5);
        Action<int> vary = i => rig.PackagePower.Value = 120 + i % 7;
        long before = GC.GetAllocatedBytesForCurrentThread();
        rig.Run(600, vary);   // in an episode
        rig.CpuPower.Value = 0;
        rig.Run(5);
        long inEpisode = GC.GetAllocatedBytesForCurrentThread() - before;
        rig.Run(20);   // the episode closes here (allocates once)
        rig.Run(600);   // warm the quiet path up
        var hits = new System.Collections.Generic.List<string>();
        for (int i = 0; i < 600; i++) {
          before = GC.GetAllocatedBytesForCurrentThread();
          rig.Service.Sample();
          rig.Now = rig.Now.AddSeconds(1);
          long d = GC.GetAllocatedBytesForCurrentThread() - before;
          if (d != 0) hits.Add(i + ":" + d);
        }
        Assert.Equal("", string.Join(",", hits));
        Assert.Equal(0, inEpisode);
      }
    }

    [Fact]
    public void TheReportFormatsAsJsonAndMarkdown() {
      using (Rig rig = new Rig()) {
        rig.Run(120, _ => rig.GpuThermal.Value = 1);
        rig.GpuThermal.Value = 0;
        rig.Run(20);
        ThrottleReport report = rig.Service.Evaluate();
        using (JsonDocument doc = JsonDocument.Parse(ThrottleFormat.ToUtf8Bytes(report))) {
          JsonElement today = doc.RootElement.GetProperty("today")[0];
          Assert.Equal("gpu", today.GetProperty("device").GetString());
          Assert.Equal("thermal", today.GetProperty("reason").GetString());
          Assert.Equal("game.exe", today.GetProperty("app").GetString());
          Assert.True(doc.RootElement.GetProperty("watched").GetArrayLength() >= 5);
        }
        string md = ThrottleFormat.ToMarkdown(report);
        Assert.Contains("## Throttling log", md);
        Assert.Contains("GPU slowed by heat 2 min during 'game.exe'", md);
      }
    }

    [Theory]
    [InlineData(44.6, "45 s")]
    [InlineData(240, "4 min")]
    [InlineData(4800, "1 h 20 min")]
    [InlineData(7200, "2 h")]
    public void DurationsAreShort(double seconds, string text) {
      using (new CultureScope("en-US"))
        Assert.Equal(text, ThrottleText.Duration(seconds));
    }
  }
}
