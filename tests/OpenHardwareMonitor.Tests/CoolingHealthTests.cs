/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Health;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>The cooling-health engine's parts: bands, steady state, detection, persistence, notifications.</summary>
  public class CoolingHealthTests {

    private static readonly DateTime Start = new DateTime(2026, 3, 2, 8, 0, 0, DateTimeKind.Utc);

    // ---- bands ------------------------------------------------------------------

    [Theory]
    [InlineData(0, 0)]
    [InlineData(4.9, 0)]
    [InlineData(5, 1)]
    [InlineData(29.9, 1)]
    [InlineData(30, 2)]
    [InlineData(70, 3)]
    [InlineData(100, 3)]
    public void RawBandsFollowTheEdges(double load, int band) {
      Assert.Equal(band, ComponentRuntime.RawBand(load));
    }

    [Theory]
    [InlineData(0, 6, 0)]     // idle stays idle until 6.5 %
    [InlineData(0, 6.6, 1)]
    [InlineData(1, 3.6, 1)]   // light stays light down to 3.5 %
    [InlineData(1, 3.4, 0)]
    [InlineData(1, 32, 1)]    // ...and up to 33 %
    [InlineData(1, 33.1, 2)]
    [InlineData(3, 68, 3)]    // heavy stays heavy down to 67 %
    [InlineData(3, 66, 2)]
    [InlineData(0, 85, 3)]    // a jump crosses several bands at once
    [InlineData(3, 1, 0)]
    public void BandsHaveHysteresis(int current, double load, int expected) {
      Assert.Equal(expected, ComponentRuntime.Hysteresis(current, load));
    }

    // ---- steady state -----------------------------------------------------------

    private sealed class Rig {
      public readonly SimHardware Cpu = new SimHardware("CPU", HardwareType.CPU, "intelcpu", "0");
      public readonly SimSensor Temperature, Load, Power;
      public readonly ComponentRuntime Runtime;
      public DateTime Now = Start;

      public Rig() {
        Temperature = Cpu.Add("CPU Package", SensorType.Temperature);
        Load = Cpu.Add("CPU Total", SensorType.Load);
        Power = Cpu.Add("CPU Package", SensorType.Power);
        ComponentBinding binding = new ComponentBinding("cpu:x", CoolingComponentKind.Cpu, Temperature) {
          Load = Load, Power = Power
        };
        Runtime = new ComponentRuntime(binding, new ComponentRecord("cpu:x", CoolingComponentKind.Cpu));
      }

      /// <summary>Steps once a second; returns the seconds counted per band.</summary>
      public void Run(int seconds, Func<int, double> temperature, Func<int, double> load) {
        for (int i = 0; i < seconds; i++) {
          Temperature.Value = (float)temperature(i);
          Load.Value = (float)load(i);
          Power.Value = 10;
          Now = Now.AddSeconds(1);
          Runtime.Step(Now, 1, 25, true);
        }
      }

      public double Counted(LoadBand band) {
        return Runtime.Accumulators[(int)band].Seconds;
      }
    }

    [Fact]
    public void IdleSamplesCountOnlyAfterTheDwellAndWhenFlat() {
      Rig rig = new Rig();
      rig.Run(80, _ => 35, _ => 2);
      Assert.Equal(0, rig.Counted(LoadBand.Idle));   // less than 90 s in the band
      rig.Run(120, _ => 35, _ => 2);
      Assert.InRange(rig.Counted(LoadBand.Idle), 100, 120);
      Assert.Equal(35, rig.Runtime.Accumulators[0].Temperature.Mean, 3);
      Assert.Equal(10, rig.Runtime.Accumulators[0].Rise.Mean, 3);   // above the 25 °C ambient
    }

    [Fact]
    public void ACoolingDownComponentIsNotSteady() {
      Rig rig = new Rig();
      // After a load: idle, but still cooling 2 °C per 30 s.
      rig.Run(300, i => 70 - i * 2.0 / 30, _ => 2);
      Assert.Equal(0, rig.Counted(LoadBand.Idle));
      // Once flat, it counts.
      rig.Run(200, _ => 50, _ => 2);
      Assert.True(rig.Counted(LoadBand.Idle) > 0);
    }

    [Fact]
    public void ShortLoadSpikesDoNotLeaveIdle() {
      Rig rig = new Rig();
      // Background work: one second at 40 % every 20 s.
      rig.Run(600, _ => 35, i => i % 20 == 0 ? 40 : 1.5);
      Assert.True(rig.Counted(LoadBand.Idle) > 400);
      Assert.Equal(0, rig.Counted(LoadBand.Light));
    }

    [Fact]
    public void ALoadChangeStartsTheWaitOver() {
      Rig rig = new Rig();
      rig.Run(200, _ => 35, _ => 2);
      double idle = rig.Counted(LoadBand.Idle);
      rig.Run(60, _ => 80, _ => 100);
      Assert.Equal(0, rig.Counted(LoadBand.Heavy));   // still settling
      Assert.Equal(idle, rig.Counted(LoadBand.Idle), 0);
      rig.Run(200, _ => 80, _ => 100);
      Assert.True(rig.Counted(LoadBand.Heavy) > 100);
    }

    [Fact]
    public void ImplausibleReadingsAreIgnored() {
      Rig rig = new Rig();
      rig.Run(300, i => i % 10 == 0 ? 0 : 35, _ => 2);
      Assert.Equal(35, rig.Runtime.Accumulators[0].Temperature.Mean, 3);
    }

    // ---- service: gaps, switch ------------------------------------------------

    [Fact]
    public void GapsInSamplingStartTheWaitOver() {
      SimPc pc = new SimPc(1) { Mix = _ => new[] { 1.0, 0, 0, 0 } };
      DateTime now = Start;
      string dir = TempDir();
      try {
        CoolingHealthService service = new CoolingHealthService(pc.Computer, new FanTestSettings(), dir,
          () => now, TimeZoneInfo.Utc);
        pc.PowerOn(now, 0);
        for (int i = 0; i < 1200; i++) {
          pc.Step(now, 0, 1, i);
          service.Sample();
          // Every 60 s the computer sleeps for 20 s: never 90 s of idle in a row.
          now = now.AddSeconds(i % 60 == 59 ? 20 : 1);
        }
        CoolingReport report = service.Evaluate();
        ComponentHealth cpu = report.Components.First(c => c.Kind == CoolingComponentKind.Cpu);
        Assert.Equal(0, cpu.DaysRecorded);
      } finally {
        Directory.Delete(dir, true);
      }
    }

    [Fact]
    public void SwitchedOffLearnsNothingAndIsRemembered() {
      SimPc pc = new SimPc(1) { Mix = _ => new[] { 1.0, 0, 0, 0 } };
      using (CoolingSimulation sim = new CoolingSimulation(pc, Start.Date)) {
        sim.Service.Enabled = false;
        Assert.Equal("false", sim.Settings.GetValue(CoolingHealthService.EnabledSetting, ""));
        sim.Run(2);
        Assert.Equal(0, sim.Last.DaysRecorded);
        Assert.False(sim.Last.Enabled);
        sim.Service.Enabled = true;
        sim.Run(1);
        Assert.Equal(1, sim.Last.DaysRecorded);
      }
    }

    // ---- detection ----------------------------------------------------------------

    [Theory]
    [InlineData("System 1", 3)]
    [InlineData("SYSTIN", 3)]
    [InlineData("Ambient", 4)]
    [InlineData("Motherboard", 2)]
    [InlineData("Temperature #6", 1)]
    [InlineData("AUXTIN0", 1)]
    [InlineData("CPU", 0)]
    [InlineData("CPUTIN", 0)]
    [InlineData("PCH", 0)]
    [InlineData("PCIEX16", 0)]
    [InlineData("VRM MOS", 0)]
    [InlineData("VSoC MOS", 0)]
    [InlineData("Chipset", 0)]
    [InlineData("M.2_1", 0)]
    [InlineData("Water In", 0)]
    public void AmbientCandidatesAreChosenByName(string name, int priority) {
      Assert.Equal(priority, CoolingDetector.AmbientPriority(name));
    }

    [Fact]
    public void DetectsTheOwnersComponents() {
      SimPc pc = new SimPc(1);
      List<ComponentBinding> components = new List<ComponentBinding>();
      List<AmbientCandidate> ambient = new List<AmbientCandidate>();
      CoolingDetector.Detect(pc.Computer, components, ambient);
      ComponentBinding cpu = components.Single(c => c.Kind == CoolingComponentKind.Cpu);
      Assert.Equal("CPU Package", cpu.Temperature.Name);
      Assert.Equal(SensorType.Temperature, cpu.Temperature.SensorType);
      Assert.Equal("CPU Total", cpu.Load!.Name);
      Assert.Equal(SensorType.Power, cpu.Power!.SensorType);
      Assert.Equal("CPU Fan", cpu.Fan!.Name);
      Assert.Equal(SensorType.Control, cpu.Duty!.SensorType);
      ComponentBinding gpu = components.Single(c => c.Kind == CoolingComponentKind.Gpu);
      Assert.Equal("GPU Core", gpu.Temperature.Name);
      Assert.Equal("GPU Power", gpu.Power!.Name);
      Assert.Equal("GPU", gpu.Fan!.Name);
      Assert.Equal("Graphics card", gpu.Name);
      Assert.Equal("VRM MOS", components.Single(c => c.Kind == CoolingComponentKind.Vrm).Temperature.Name);
      Assert.Equal("PCH", components.Single(c => c.Kind == CoolingComponentKind.Chipset).Temperature.Name);
      ComponentBinding drive = components.Single(c => c.Kind == CoolingComponentKind.Drive);
      Assert.Equal("Samsung SSD 990 PRO 2TB", drive.Name);
      Assert.Same(pc.CpuLoad, drive.Load);
      Assert.Same(pc.GpuLoad, drive.ExtraLoad);
      Assert.Equal(new[] { "System 1", "System 2" }, ambient.Select(a => a.Sensor.Name).ToArray());
      Assert.Equal("cpu:/intelcpu/0/temperature/0", cpu.Id);
    }

    [Fact]
    public void DetectsAmdAndMemoryNames() {
      SimComputer computer = new SimComputer();
      SimHardware cpu = new SimHardware("AMD Ryzen 7 7800X3D", HardwareType.CPU, "amdcpu", "0");
      cpu.Add("Core (Tctl/Tdie)", SensorType.Temperature);
      cpu.Add("CPU CCD #1", SensorType.Temperature);
      cpu.Add("CPU Total", SensorType.Load);
      cpu.Add("CPU Package", SensorType.Power);
      SimHardware ram = new SimHardware("DDR5", HardwareType.RAM, "ram", "dimm", "0");
      ram.Add("DIMM #1", SensorType.Temperature);
      SimHardware gpu = new SimHardware("Radeon RX 7900 XT", HardwareType.GpuAti, "atigpu", "0");
      gpu.Add("GPU Core", SensorType.Temperature);
      gpu.Add("GPU Hot Spot", SensorType.Temperature);
      gpu.Add("GPU Core", SensorType.Load);
      gpu.Add("GPU Fan", SensorType.Fan);
      gpu.Add("GPU Package", SensorType.Power);
      computer.Add(cpu);
      computer.Add(ram);
      computer.Add(gpu);
      List<ComponentBinding> components = new List<ComponentBinding>();
      CoolingDetector.Detect(computer, components, new List<AmbientCandidate>());
      Assert.Equal("Core (Tctl/Tdie)", components.Single(c => c.Kind == CoolingComponentKind.Cpu).Temperature.Name);
      ComponentBinding memory = components.Single(c => c.Kind == CoolingComponentKind.Memory);
      Assert.Equal("Memory DIMM #1", memory.Name);
      ComponentBinding radeon = components.Single(c => c.Kind == CoolingComponentKind.Gpu);
      Assert.Equal("GPU Hot Spot", radeon.Secondary!.Name);
      Assert.Equal("GPU Package", radeon.Power!.Name);
      Assert.Equal("GPU Fan", radeon.Fan!.Name);
    }

    [Fact]
    public void TheCoolestSystemSensorBecomesTheRoomTemperature() {
      SimPc pc = new SimPc(1) { Mix = _ => new[] { 1.0, 0, 0, 0 } };
      using (CoolingSimulation sim = new CoolingSimulation(pc, Start.Date)) {
        sim.Run(1);
        // System 2 reads 2.5 °C above System 1 in the simulation.
        Assert.Equal("System 1", sim.Last.AmbientSensorName);
        Assert.Equal(pc.System1!.Identifier.ToString(), sim.Last.AmbientSensorId);
      }
    }

    // ---- persistence ------------------------------------------------------------

    private static string TempDir() {
      string dir = Path.Combine(Path.GetTempPath(), "ohm-cooling-tests", Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);
      return dir;
    }

    [Fact]
    public void HistoryRoundTripsThroughTheFile() {
      SimPc pc = new SimPc(30);
      using (CoolingSimulation sim = new CoolingSimulation(pc, Start.Date)) {
        sim.Run(10);
        CoolingReport before = sim.Service.Evaluate();
        Assert.True(sim.Service.Save());
        Assert.True(File.Exists(sim.Service.FilePath));

        CoolingHealthService loaded = new CoolingHealthService(pc.Computer, new FanTestSettings(), sim.Directory,
          () => sim.Now, TimeZoneInfo.Utc);
        loaded.Load();
        Assert.Null(loaded.LoadProblem);
        CoolingReport after = loaded.Evaluate();
        Assert.Equal(before.DaysRecorded, after.DaysRecorded);
        // Evaluated before the first sensor reading, as the application does
        // right after a start or an update: the parts are still shown.
        foreach (ComponentHealth c in before.Components)
          Assert.Equal(c.IsPresent, after.Find(c.Id)!.IsPresent);
        Assert.Equal("System 1", before.AmbientSensorName);
        foreach (ComponentHealth c in before.Components) {
          ComponentHealth d = after.Find(c.Id)!;
          Assert.Equal(c.DaysRecorded, d.DaysRecorded);
          Assert.Equal(c.Learning.BaselineDays, d.Learning.BaselineDays);
          for (int b = 0; b < 4; b++) {
            CoolingBandSummary? x = c.Bands[b].Baseline, y = d.Bands[b].Baseline;
            Assert.Equal(x == null, y == null);
            if (x == null || y == null)
              continue;
            Near(x.MeanTemperature, y.MeanTemperature, 0.01);
            Near(x.MeanRise, y.MeanRise, 0.01);
            Near(x.P95Rise, y.P95Rise, 0.01);
            Near(x.Hours, y.Hours, 0.01);
            Near(x.MeanFanRpm, y.MeanFanRpm, 0.1);
          }
        }
        // Saving again gives the same file (apart from the time stamp).
        string first = File.ReadAllText(sim.Service.FilePath);
        Assert.True(loaded.Save());
        string second = File.ReadAllText(sim.Service.FilePath);
        Assert.Equal(Strip(first), Strip(second));
        Assert.True(File.Exists(sim.Service.FilePath + ".bak"));
        Assert.False(File.Exists(sim.Service.FilePath + ".tmp"));
      }
    }

    private static void Near(double expected, double actual, double tolerance) {
      if (double.IsNaN(expected)) {
        Assert.True(double.IsNaN(actual));
        return;
      }
      Assert.InRange(actual, expected - tolerance, expected + tolerance);
    }

    private static string Strip(string json) {
      return System.Text.RegularExpressions.Regex.Replace(json, "\"saved\":\"[^\"]*\"", "");
    }

    [Fact]
    public void ARestartMidDayDoesNotCountTheDayTwice() {
      SimPc pc = new SimPc(31);
      using (CoolingSimulation sim = new CoolingSimulation(pc, Start.Date)) {
        sim.Session = day => (8, 23);
        sim.Run(3);
        int days = sim.Last.DaysRecorded;
        // Run half a day, restart, run the rest.
        double before = 0;
        sim.Session = day => (8, 14);
        sim.Run(1);
        before = sim.Last.Components.First(c => c.Kind == CoolingComponentKind.Cpu).Trends[0].Weeks.Sum(w => w.Hours);
        Assert.Equal(days + 1, sim.Last.DaysRecorded);
        sim.Restart();
        Assert.Equal(days + 1, sim.Service.Evaluate().DaysRecorded);
        Assert.Equal(before, sim.Service.Evaluate().Components.First(c => c.Kind == CoolingComponentKind.Cpu)
          .Trends[0].Weeks.Sum(w => w.Hours), 3);
      }
    }

    [Fact]
    public void ADamagedFileIsKeptAsideAndTheBackupRestored() {
      SimPc pc = new SimPc(32);
      using (CoolingSimulation sim = new CoolingSimulation(pc, Start.Date)) {
        sim.Run(3);
        Assert.True(sim.Service.Save());
        sim.Run(1);   // the end-of-day maintenance saves four days
        Assert.True(sim.Service.Save());   // and that file becomes the backup
        File.WriteAllText(sim.Service.FilePath, "{\"format\":\"ohm-cooling-history\",\"version\":1,\"components\":[{\"id\":");

        CoolingHealthService loaded = new CoolingHealthService(pc.Computer, new FanTestSettings(), sim.Directory,
          () => sim.Now, TimeZoneInfo.Utc);
        loaded.Load();
        Assert.NotNull(loaded.LoadProblem);
        Assert.Contains("damaged", loaded.LoadProblem);
        Assert.Contains("previous save was restored", loaded.LoadProblem);
        Assert.Single(Directory.GetFiles(sim.Directory, "cooling-history.corrupt-*.json"));
        // The backup is the save before the damaged one (four days).
        Assert.Equal(4, loaded.Evaluate().DaysRecorded);
        Assert.NotNull(loaded.Evaluate().LoadProblem);
      }
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json at all")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"format\":\"something else\"}")]
    [InlineData("{\"format\":\"ohm-cooling-history\",\"version\":0}")]
    [InlineData("{\"format\":\"ohm-cooling-history\",\"version\":1,\"components\":[{\"id\":\"cpu:x\",\"kind\":\"cpu\",\"days\":[{\"d\":\"2026-03-01\",\"idle\":{\"t\":[1,2]}}]}]}")]
    public void UnreadableFilesStartOver(string content) {
      string dir = TempDir();
      try {
        string path = Path.Combine(dir, CoolingHealthService.FileName);
        File.WriteAllText(path, content);
        CoolingHealthService service = new CoolingHealthService(new SimComputer(), new FanTestSettings(), dir,
          () => Start, TimeZoneInfo.Utc);
        service.Load();
        CoolingReport report = service.Evaluate();
        Assert.Equal(0, report.DaysRecorded);
      } finally {
        Directory.Delete(dir, true);
      }
    }

    [Fact]
    public void OldFieldsMissingStillLoad() {
      string dir = TempDir();
      try {
        // A minimal file: no ambient, no events, a component without names.
        File.WriteAllText(Path.Combine(dir, CoolingHealthService.FileName),
          "{\"format\":\"ohm-cooling-history\",\"version\":1,\"components\":[{\"id\":\"drive:/nvme/0/temperature/0\"," +
          "\"kind\":\"drive\",\"days\":[{\"d\":\"2026-03-01\",\"idle\":{\"s\":3600,\"t\":[360,40.5,90,44]}}," +
          "{\"d\":\"bad date\"},{\"d\":\"2026-03-02\",\"heavy\":{\"s\":1200,\"t\":[120,50,10,52],\"rh\":[30,5,31,7]}}]}," +
          "{\"id\":\"x\",\"kind\":\"toaster\"}]}");
        CoolingHealthService service = new CoolingHealthService(new SimComputer(), new FanTestSettings(), dir,
          () => Start.AddDays(5), TimeZoneInfo.Utc);
        service.Load();
        Assert.Null(service.LoadProblem);
        // Once the sensors were read, a part that is not there is not present.
        service.Sample();
        CoolingReport report = service.Evaluate();
        ComponentHealth drive = Assert.Single(report.Components);
        Assert.Equal(2, drive.DaysRecorded);
        Assert.False(drive.IsPresent);
        Assert.Equal(40.5, drive.Band(LoadBand.Idle).Baseline!.MeanTemperature, 3);
      } finally {
        Directory.Delete(dir, true);
      }
    }

    [Fact]
    public void AFileFromANewerVersionIsNeverOverwritten() {
      string dir = TempDir();
      try {
        string path = Path.Combine(dir, CoolingHealthService.FileName);
        File.WriteAllText(path, "{\"format\":\"ohm-cooling-history\",\"version\":99}");
        CoolingHealthService service = new CoolingHealthService(new SimComputer(), new FanTestSettings(), dir,
          () => Start, TimeZoneInfo.Utc);
        service.Load();
        Assert.Contains("newer version", service.LoadProblem);
        Assert.True(File.Exists(Path.Combine(dir, "cooling-history.v99.json")));
        Assert.True(service.Save());
        Assert.Equal("{\"format\":\"ohm-cooling-history\",\"version\":99}",
          File.ReadAllText(Path.Combine(dir, "cooling-history.v99.json")));
      } finally {
        Directory.Delete(dir, true);
      }
    }

    [Fact]
    public void StatisticsMergeLikeOneStream() {
      Random random = new Random(5);
      RunningStats all = default, a = default, b = default;
      for (int i = 0; i < 1000; i++) {
        double x = 40 + random.NextDouble() * 20;
        all.Add(x);
        if (i < 300)
          a.Add(x);
        else
          b.Add(x);
      }
      a.Merge(b);
      Assert.Equal(all.Count, a.Count);
      Assert.Equal(all.Mean, a.Mean, 9);
      Assert.Equal(all.Variance, a.Variance, 6);
      Assert.Equal(all.Max, a.Max);
      int[] bins = new int[HistogramBins.Bins];
      for (int i = 0; i < 100; i++)
        bins[HistogramBins.Bin(i * 0.1 + 30)]++;   // 30.0 .. 39.9
      Assert.InRange(HistogramBins.Percentile(bins, 0.95), 39.3, 39.7);
      Assert.Equal(0, HistogramBins.Bin(-50));
      Assert.Equal(HistogramBins.Bins - 1, HistogramBins.Bin(500));
    }

    // ---- notifications and baselines ------------------------------------------

    [Fact]
    public void AComponentThatBecomesWorseNotifiesOncePerWeek() {
      SimPc pc = new SimPc(5) {
        CpuContact = day => day < 20 ? 0 : 9,
        CpuResistance = day => day < 20 ? 1 : 1.3
      };
      using (CoolingSimulation sim = new CoolingSimulation(pc, Start.Date)) {
        List<CoolingNotification> notifications = new List<CoolingNotification>();
        sim.Service.ComponentWorse += (s, n) => notifications.Add(n);
        int changed = 0;
        sim.Service.Changed += delegate { changed++; };
        sim.Run(40);
        CoolingNotification notification = Assert.Single(notifications);
        Assert.Equal(CoolingComponentKind.Cpu, notification.Component.Kind);
        Assert.Equal(CoolingFindingKind.Worse, notification.Finding.Kind);
        Assert.Contains("Processor", notification.Finding.Message);
        Assert.True(changed >= 40);
        // Remembered across a restart: no second notification.
        sim.Restart();
        sim.Service.ComponentWorse += (s, n) => notifications.Add(n);
        sim.Run(3);
        Assert.Single(notifications);
      }
    }

    [Fact]
    public void BaselineForOneComponentLeavesTheOthers() {
      SimPc pc = new SimPc(33);
      using (CoolingSimulation sim = new CoolingSimulation(pc, Start.Date)) {
        sim.Run(9);
        CoolingReport report = sim.Service.Evaluate();
        string gpu = report.Components.First(c => c.Kind == CoolingComponentKind.Gpu).Id;
        sim.Service.SetBaseline(gpu, "Cleaned the graphics card");
        report = sim.Service.Evaluate();
        Assert.True(report.Find(gpu)!.Learning.FromUser);
        Assert.Equal(0, report.Find(gpu)!.Learning.BaselineDays);
        Assert.True(report.Components.First(c => c.Kind == CoolingComponentKind.Cpu).Learning.Ready);
        CoolingEvent e = report.Events.Last();
        Assert.Equal(CoolingEventKind.BaselineReset, e.Kind);
        Assert.Equal(gpu, e.ComponentId);
        Assert.Throws<ArgumentException>(() => sim.Service.SetBaseline("nope"));
      }
    }

    [Fact]
    public void ResetDataForgetsEverything() {
      SimPc pc = new SimPc(34);
      using (CoolingSimulation sim = new CoolingSimulation(pc, Start.Date)) {
        sim.Run(3);
        Assert.Equal(3, sim.Last.DaysRecorded);
        sim.Service.ResetData();
        CoolingReport report = sim.Service.Evaluate();
        Assert.Equal(0, report.DaysRecorded);
        Assert.Equal(CoolingEventKind.DataReset, Assert.Single(report.Events).Kind);
        string json = File.ReadAllText(sim.Service.FilePath);
        Assert.DoesNotContain("\"days\":[{", json);
        sim.Run(1);
        Assert.Equal(1, sim.Last.DaysRecorded);
      }
    }

    [Fact]
    public void LearningProgressCountsDays() {
      SimPc pc = new SimPc(35);
      using (CoolingSimulation sim = new CoolingSimulation(pc, Start.Date)) {
        sim.Run(4);
        ComponentHealth cpu = sim.Last.Components.First(c => c.Kind == CoolingComponentKind.Cpu);
        Assert.Equal(CoolingVerdict.Learning, cpu.Verdict);
        Assert.Equal("4 of 7 days", cpu.Learning.Text);
        Assert.StartsWith("Learning how warm it runs: 4 of 7 days", cpu.Summary);
        Assert.Equal(CoolingVerdict.Learning, sim.Last.Verdict);
      }
    }

    [Fact]
    public void FindingTextsFollowTheTemperatureUnit() {
      SimPc pc = new SimPc(5) {
        CpuContact = day => day < 12 ? 0 : 9
      };
      using (CoolingSimulation sim = new CoolingSimulation(pc, Start.Date)) {
        sim.Service.Fahrenheit = true;
        sim.Run(18);
        CoolingFinding finding = sim.Last.Findings.First(f => f.Metric == CoolingMetric.TemperatureRise);
        Assert.Contains("°F", finding.Message);
        Assert.DoesNotContain("°C ", finding.Message);
        Assert.Equal("°C", finding.Unit);   // numbers stay Celsius
      }
    }
  }
}
