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
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Energy;
using OpenHardwareMonitor.Hardware.Integrations;
using OpenHardwareMonitor.Hardware.Integrations.Mqtt;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>A PC of fake hardware, an Estonian time zone, a clock and a price service for the energy engine.</summary>
  internal sealed class EnergyRig : IDisposable {

    /// <summary>Eastern European time with the EU switches (last Sunday of March and October, 01:00 UTC).</summary>
    public static readonly TimeZoneInfo Tallinn = TimeZoneInfo.CreateCustomTimeZone("Test/Tallinn",
      TimeSpan.FromHours(2), "Tallinn", "EET", "EEST", new[] {
        TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date,
          TimeSpan.FromHours(1),
          TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 3, 5, DayOfWeek.Sunday),
          TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 4, 0, 0), 10, 5, DayOfWeek.Sunday))
      });

    public readonly SimComputer Computer = new SimComputer();
    public readonly MemorySettings Settings = new MemorySettings();
    public readonly string Directory;
    public DateTime Now;
    public readonly List<Uri> Requests = new List<Uri>();
    public Func<Uri, string>? Answer;
    private EnergyService? service;

    public EnergyRig(DateTime startUtc) {
      Now = DateTime.SpecifyKind(startUtc, DateTimeKind.Utc);
      Directory = Path.Combine(Path.GetTempPath(), "ohm-energy-" + Guid.NewGuid().ToString("N"));
      System.IO.Directory.CreateDirectory(Directory);
    }

    public EnergyService Service {
      get { return service ??= Create(); }
    }

    public EnergyService Create() {
      EnergyService s = new EnergyService(Computer, Settings, Directory, () => Now, Tallinn, Fetch) {
        AutoSave = false
      };
      return s;
    }

    public void Recreate() {
      service = Create();
    }

    private Task<string> Fetch(Uri uri, CancellationToken cancellation) {
      Requests.Add(uri);
      if (Answer == null)
        throw new InvalidOperationException("No network in tests.");
      return Task.FromResult(Answer(uri));
    }

    /// <summary>A power supply that measures its input: the wall power is exactly this.</summary>
    public SimSensor AddMeteredPsu(float inputWatts) {
      SimHardware psu = new SimHardware("Corsair HX850i", HardwareType.Psu, "corsairpsu", "0");
      SimSensor input = psu.Add("Input", SensorType.Power);
      SimSensor output = psu.Add("Output", SensorType.Power);
      input.Value = inputWatts;
      output.Value = inputWatts * 0.9f;
      Computer.Add(psu);
      return input;
    }

    /// <summary>Samples every <paramref name="step"/> seconds until <paramref name="untilUtc"/> (inclusive).</summary>
    public void Run(DateTime untilUtc, double step = 1, Action? each = null) {
      while (Now <= untilUtc) {
        each?.Invoke();
        Service.Sample(Now);
        Now = Now.AddSeconds(step);
      }
      Now = Now.AddSeconds(-step);
    }

    public static DateTime Local(int y, int m, int d, int h = 0, int min = 0) {
      return TimeZoneInfo.ConvertTimeToUtc(new DateTime(y, m, d, h, min, 0, DateTimeKind.Unspecified), Tallinn);
    }

    public void Dispose() {
      try {
        System.IO.Directory.Delete(Directory, true);
      } catch (IOException) {
      } catch (UnauthorizedAccessException) {
      }
    }
  }

  public class EnergyEstimatorTests {

    private static EnergyRig Desktop(out SimSensor cpuPower, out SimSensor cpuLoad, out SimSensor gpuPower) {
      EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 2, 10));
      SimHardware cpu = new SimHardware("Intel Core i7-14700KF", HardwareType.CPU, "intelcpu", "0");
      cpuLoad = cpu.Add("CPU Total", SensorType.Load);
      cpuPower = cpu.Add("CPU Package", SensorType.Power);
      cpu.Add("CPU Graphics", SensorType.Power).Value = 30;   // inside the package: never added
      SimHardware gpu = new SimHardware("NVIDIA GeForce RTX 3070", HardwareType.GpuNvidia, "nvidiagpu", "0");
      gpuPower = gpu.Add("GPU Power", SensorType.Power);
      gpu.Add("GPU Core", SensorType.Load).Value = 50;
      SimHardware igpu = new SimHardware("Intel UHD Graphics 770", HardwareType.GpuIntel, "intelgpu", "0");
      igpu.Add("D3D 3D", SensorType.Load).Value = 10;
      SimHardware board = new SimHardware("ITE IT8689E", HardwareType.SuperIO, "lpc", "it8689e", "0");
      board.Add("CPU Fan", SensorType.Fan).Value = 1000;
      board.Add("System Fan #1", SensorType.Fan).Value = 800;
      board.Add("System Fan #2", SensorType.Fan).Value = 0;      // stopped
      board.Add("Pump", SensorType.Fan).Value = 2400;
      SimHardware drive = new SimHardware("Samsung SSD 990 PRO 2TB", HardwareType.HDD, "nvme", "0");
      drive.Add("Available Spare", SensorType.Level).Value = 100;
      SimHardware ram = new SimHardware("Generic Memory", HardwareType.RAM, "ram");
      ram.Add("Used Memory", SensorType.Data).Value = 10;
      ram.Add("Available Memory", SensorType.Data).Value = 22;
      foreach (SimHardware h in new[] { cpu, gpu, igpu, board, drive, ram })
        rig.Computer.Add(h);
      cpuLoad.Value = 20;
      cpuPower.Value = 50;
      gpuPower.Value = 100;
      return rig;
    }

    [Fact]
    public void PartsAddUpToTheWallPower() {
      using EnergyRig rig = Desktop(out _, out _, out _);
      rig.Service.Sample(rig.Now);
      PowerReading? now = rig.Service.Current;
      Assert.NotNull(now);
      Assert.Equal(PowerSource.Estimated, now!.Source);
      Assert.Equal(now.WallWatts, now.Parts.Sum(p => p.Watts), 6);
      Assert.Equal(50, now.Parts.Single(p => p.Id == "cpu").Watts, 6);
      Assert.False(now.Parts.Single(p => p.Id == "cpu").Estimated);
      PowerPart gpu = now.Parts.Single(p => p.Id == "gpu/0");
      Assert.Equal(100, gpu.Watts, 6);
      Assert.Equal("NVIDIA GeForce RTX 3070", gpu.Label);
      Assert.DoesNotContain(now.Parts, p => p.Label.Contains("UHD"));
      // Board 15 W plus 10 % of the processor for its regulators; two modules;
      // one NVMe drive; two fans and a pump spinning.
      Assert.Equal(20, now.Parts.Single(p => p.Id == "board").Watts, 6);
      Assert.Equal(2 * PowerRules.DimmWatts, now.Parts.Single(p => p.Id == "memory").Watts, 6);
      Assert.Equal(PowerRules.NvmeWatts, now.Parts.Single(p => p.Id == "drives").Watts, 6);
      Assert.Equal(2 * PowerRules.FanWatts + PowerRules.PumpWatts, now.Parts.Single(p => p.Id == "fans").Watts, 6);
      double dc = 50 + 100 + 20 + 6 + 3.5 + 7;
      double efficiency = PowerRules.PsuEfficiency(88, dc, PowerRules.DefaultPsuCapacity);
      Assert.Equal(dc / efficiency, now.WallWatts, 6);
      Assert.Equal(dc / efficiency - dc, now.Parts.Single(p => p.Id == "psu-loss").Watts, 6);
      // Largest first.
      for (int i = 1; i < now.Parts.Count; i++)
        Assert.True(now.Parts[i - 1].Watts >= now.Parts[i].Watts);
    }

    [Fact]
    public void EfficiencyIsLowerAtLightLoad() {
      Assert.True(PowerRules.PsuEfficiency(88, 30, 650) < PowerRules.PsuEfficiency(88, 200, 650));
      Assert.Equal(0.89, PowerRules.PsuEfficiency(88, 325, 650), 6);
      Assert.InRange(PowerRules.PsuEfficiency(88, 5000, 650), 0.5, 0.99);
    }

    [Fact]
    public void ProcessorPowerIsEstimatedFromLoadWithoutASensor() {
      using EnergyRig rig = Desktop(out SimSensor cpuPower, out SimSensor cpuLoad, out _);
      rig.Computer.Hardware[0].Sensors.ToList();   // keep the tree
      ((SimHardware)rig.Computer.Hardware[0]).Remove(cpuPower);
      cpuLoad.Value = 50;
      rig.Service.Sample(rig.Now);
      (double idle, double full) = PowerRules.CpuFromName("Intel Core i7-14700KF", false);
      Assert.Equal(10, idle, 6);
      Assert.Equal(200, full, 6);
      PowerPart cpu = rig.Service.Current!.Parts.Single(p => p.Id == "cpu");
      Assert.True(cpu.Estimated);
      Assert.Equal(idle + (full - idle) * 0.5, cpu.Watts, 6);
      Assert.True(rig.Service.Report().CpuPowerEstimated);
    }

    [Fact]
    public void AMissingReadingHoldsBrieflyThenFallsBackToTheEstimate() {
      using EnergyRig rig = Desktop(out SimSensor cpuPower, out SimSensor cpuLoad, out _);
      cpuLoad.Value = 0;
      rig.Service.Sample(rig.Now);
      cpuPower.Value = null;
      rig.Now = rig.Now.AddSeconds(5);
      rig.Service.Sample(rig.Now);
      Assert.Equal(50, rig.Service.Current!.Parts.Single(p => p.Id == "cpu").Watts, 1);
      cpuPower.Value = float.NaN;
      rig.Now = rig.Now.AddSeconds(8);
      rig.Run(rig.Now.AddSeconds(30));   // the shown figure eases to the new one
      PowerPart cpu = rig.Service.Current!.Parts.Single(p => p.Id == "cpu");
      Assert.True(cpu.Estimated);
      Assert.Equal(10, cpu.Watts, 1);
    }

    [Fact]
    public void HardwareThatDisappearsLeavesTheSum() {
      using EnergyRig rig = Desktop(out _, out _, out _);
      rig.Service.Sample(rig.Now);
      IHardware gpu = rig.Computer.Hardware.First(h => h.HardwareType == HardwareType.GpuNvidia);
      rig.Computer.Remove(gpu);
      rig.Now = rig.Now.AddSeconds(1);
      rig.Service.Sample(rig.Now);
      PowerReading now = rig.Service.Current!;
      Assert.DoesNotContain(now.Parts, p => p.Id.StartsWith("gpu"));
      Assert.Equal(now.WallWatts, now.Parts.Sum(p => p.Watts), 6);
    }

    [Fact]
    public void NoHardwareMeansNoReading() {
      using EnergyRig rig = new EnergyRig(new DateTime(2026, 1, 5, 10, 0, 0));
      rig.Service.Sample(rig.Now);
      Assert.Null(rig.Service.Current);
      Assert.Null(rig.Service.Report().Now);
    }

    [Theory]
    [InlineData(HardwareType.GpuIntel, "Intel UHD Graphics 770", true)]
    [InlineData(HardwareType.GpuIntel, "Intel Iris Xe Graphics", true)]
    [InlineData(HardwareType.GpuIntel, "Intel Arc Graphics", true)]
    [InlineData(HardwareType.GpuIntel, "Intel Arc A770 Graphics", false)]
    [InlineData(HardwareType.GpuIntel, "Intel Arc B580 Graphics", false)]
    [InlineData(HardwareType.GpuAti, "AMD Radeon(TM) Graphics", true)]
    [InlineData(HardwareType.GpuAti, "AMD Radeon 780M Graphics", true)]
    [InlineData(HardwareType.GpuAti, "AMD Radeon RX 7800 XT", false)]
    [InlineData(HardwareType.GpuAti, "Radeon RX Vega 64", false)]
    [InlineData(HardwareType.GpuNvidia, "NVIDIA GeForce RTX 4090", false)]
    public void IntegratedGraphicsAreRecognised(HardwareType type, string name, bool integrated) {
      Assert.Equal(integrated, PowerRules.IsIntegratedGpuName(type, name));
    }

    [Theory]
    [InlineData("Intel Core i7-14700KF", 125 * 1.6)]
    [InlineData("Intel Core i5-12400", 65 * 1.4)]
    [InlineData("13th Gen Intel Core i7-1355U", 15 * 1.6)]
    [InlineData("Intel Core Ultra 9 285K", 125 * 1.6)]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor", 120 * 1.35)]
    [InlineData("AMD Ryzen 9 7950X 16-Core Processor", 105 * 1.35)]
    [InlineData("AMD Ryzen 5 5600G with Radeon Graphics", 65 * 1.35)]
    [InlineData("AMD Ryzen 7 7840HS w/ Radeon 780M Graphics", 35 * 1.4)]
    public void ProcessorFullLoadFromName(string name, double full) {
      Assert.Equal(full, PowerRules.CpuFromName(name, false).Full, 6);
    }

    [Fact]
    public void PowerSupplyCapacityFromName() {
      Assert.Equal(850, PowerRules.CapacityFromName("Corsair HX850i"));
      Assert.Equal(1000, PowerRules.CapacityFromName("Corsair RM1000i"));
      Assert.Null(PowerRules.CapacityFromName("Corsair PSU"));
    }

    [Fact]
    public void APowerSupplyWithTelemetryReplacesTheEstimate() {
      using EnergyRig rig = Desktop(out _, out _, out _);
      SimSensor input = rig.AddMeteredPsu(250);
      rig.Settings.SetValue(EnergyService.MonitorWattsSetting, "20");
      rig.Service.ReloadSettings();
      rig.Service.Sample(rig.Now);
      PowerReading now = rig.Service.Current!;
      Assert.Equal(PowerSource.MeasuredPsu, now.Source);
      Assert.Equal(270, now.WallWatts, 6);
      Assert.Equal(25, now.Parts.Single(p => p.Id == "psu-loss").Watts, 3);
      Assert.Equal(20, now.Parts.Single(p => p.Id == "monitor").Watts, 6);
      Assert.Equal(now.WallWatts, now.Parts.Sum(p => p.Watts), 6);
      Assert.True(rig.Service.HasPowerSupplyTelemetry);
      // Calibration has no effect while the supply measures.
      rig.Service.Calibrate(400);
      Assert.Equal(1, rig.Service.Report().CalibrationFactor, 6);
      _ = input;
    }

    [Fact]
    public void ASupplyReportingOnlyItsOutputAddsItsLosses() {
      using EnergyRig rig = new EnergyRig(new DateTime(2026, 1, 5, 10, 0, 0));
      SimHardware psu = new SimHardware("MSI MEG Ai1300P", HardwareType.Psu, "msipsu", "0");
      psu.Add("Output", SensorType.Power).Value = 300;
      rig.Computer.Add(psu);
      rig.Service.Sample(rig.Now);
      PowerReading now = rig.Service.Current!;
      Assert.Equal(PowerSource.MeasuredPsu, now.Source);
      Assert.Equal(300 / PowerRules.PsuEfficiency(88, 300, 1300), now.WallWatts, 6);
    }

    [Fact]
    public void ASupplyWhoseInputEqualsItsOutputIsTreatedAsOutput() {
      using EnergyRig rig = new EnergyRig(new DateTime(2026, 1, 5, 10, 0, 0));
      SimHardware psu = new SimHardware("Corsair RM750i", HardwareType.Psu, "corsairpsu", "0");
      psu.Add("Input", SensorType.Power).Value = 200;
      psu.Add("Output", SensorType.Power).Value = 200;
      rig.Computer.Add(psu);
      rig.Service.Sample(rig.Now);
      Assert.True(rig.Service.Current!.WallWatts > 200);
    }

    [Fact]
    public void CalibrationMatchesTheWallMeter() {
      using EnergyRig rig = Desktop(out _, out _, out _);
      rig.Settings.SetValue(EnergyService.MonitorWattsSetting, "25");
      rig.Service.ReloadSettings();
      rig.Run(rig.Now.AddSeconds(20));
      rig.Service.Calibrate(260);
      rig.Now = rig.Now.AddSeconds(1);
      rig.Service.Sample(rig.Now);
      PowerReading now = rig.Service.Current!;
      Assert.Equal(PowerSource.Calibrated, now.Source);
      Assert.Equal(260, now.WallWatts, 3);
      Assert.Equal(now.WallWatts, now.Parts.Sum(p => p.Watts), 6);
      Assert.NotEqual(1, rig.Service.Report().CalibrationFactor);
      rig.Service.ClearCalibration();
      rig.Now = rig.Now.AddSeconds(1);
      rig.Service.Sample(rig.Now);
      Assert.Equal(PowerSource.Estimated, rig.Service.Current!.Source);
    }

    [Fact]
    public void FixedRestWattsReplaceTheRulesOfThumb() {
      using EnergyRig rig = Desktop(out _, out _, out _);
      rig.Settings.SetValue(EnergyService.RestWattsSetting, "40");
      rig.Service.ReloadSettings();
      rig.Service.Sample(rig.Now);
      PowerReading now = rig.Service.Current!;
      Assert.Equal(40, now.Parts.Single(p => p.Id == "other").Watts, 6);
      Assert.DoesNotContain(now.Parts, p => p.Id == "board" || p.Id == "fans");
    }

    [Fact]
    public void ThisPcSensorsCarryTheResultAndAreNotCountedTwice() {
      using EnergyRig rig = Desktop(out _, out _, out _);
      MemorySettings sensorSettings = new MemorySettings();
      IGroup group = rig.Service.CreateSensorGroup(sensorSettings);
      IHardware pc = group.Hardware[0];
      rig.Computer.Add(pc);
      Assert.Equal(HardwareType.PowerMonitor, pc.HardwareType);
      rig.Run(rig.Now.AddSeconds(60));
      PowerReading now = rig.Service.Current!;
      ISensor wall = pc.Sensors.Single(s => s.Name == "PC power (wall)");
      Assert.Equal(now.WallWatts, wall.Value!.Value, 2);
      ISensor today = pc.Sensors.Single(s => s.SensorType == SensorType.Energy && s.Name == "Today");
      ISensor total = pc.Sensors.Single(s => s.SensorType == SensorType.Energy && s.Name == "Total");
      Assert.Equal(now.WallWatts * 60 / 3600 * 1000, today.Value!.Value, 0);   // mWh
      Assert.Equal(today.Value.Value, total.Value!.Value, 3);
      Assert.Equal("/pc/power/0", wall.Identifier.ToString());
      group.Close();
    }
  }

  public class EnergyAccumulationTests {

    [Fact]
    public void AnHourAt200WattsIs0Point2KilowattHours() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.AddMeteredPsu(200);
      DateTime start = rig.Now;
      rig.Run(start.AddHours(1));
      EnergyReport r = rig.Service.Report();
      Assert.Equal(0.2, r.Today!.KWh, 9);
      Assert.Equal(1, r.Today.CoveredHours, 9);
      Assert.Equal(200, r.Today.AverageWatts, 6);
      Assert.Equal(200, r.Today.PeakWatts, 6);
      Assert.Equal(0.2, rig.Service.TotalKWh, 9);
      Assert.Equal(0.2, rig.Service.TodayKWh, 9);
      Assert.Equal(0.2, r.Today.KWhByPart.Values.Sum(), 6);
      // The 10:00 hour and the single second of 11:00.
      Assert.Equal(0.2, r.Hours[46].KWh + r.Hours[47].KWh, 9);
      Assert.Equal(0.2 * 3599.0 / 3600 + 0.2 / 3600, r.Hours[46].KWh + r.Hours[47].KWh, 9);
      Assert.Null(r.Today.Cost);
    }

    [Fact]
    public void IrregularIntervalsIntegrateExactly() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.AddMeteredPsu(200);
      Random random = new Random(7);
      DateTime end = rig.Now.AddHours(1);
      DateTime start = rig.Now;
      while (rig.Now < end) {
        rig.Service.Sample(rig.Now);
        rig.Now = rig.Now.AddMilliseconds(random.Next(300, 5000));
        if (rig.Now > end)
          rig.Now = end;
      }
      rig.Service.Sample(end);
      Assert.Equal(0.2, rig.Service.Report().Today!.KWh, 9);
      _ = start;
    }

    [Fact]
    public void GapsCountNoEnergy() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.AddMeteredPsu(200);
      rig.Run(rig.Now.AddMinutes(30));
      rig.Now = rig.Now.AddHours(2);            // asleep
      rig.Run(rig.Now.AddMinutes(30));
      rig.Now = rig.Now.AddSeconds(-1200);      // the clock went back
      rig.Service.Sample(rig.Now);
      rig.Now = rig.Now.AddSeconds(16);         // just over the limit
      rig.Service.Sample(rig.Now);
      EnergyReport r = rig.Service.Report();
      Assert.Equal(0.2, r.Today!.KWh, 9);
      Assert.Equal(1, r.Today.CoveredHours, 9);
    }

    [Fact]
    public void ADaylightSavingSpringDayHas23Hours() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 3, 29, 0));
      rig.AddMeteredPsu(200);
      DateTime next = EnergyRig.Local(2026, 3, 30, 0);
      Assert.Equal(23, (next - rig.Now).TotalHours);
      rig.Run(next.AddSeconds(-10), 10);
      rig.Service.Sample(next);
      rig.Now = next.AddHours(1);
      EnergyReport r = rig.Service.Report();
      Assert.Equal(4.6, r.Yesterday!.KWh, 6);
      Assert.Equal(23, r.Yesterday.CoveredHours, 6);
      Assert.Equal(23, (r.Yesterday.EndUtc - r.Yesterday.StartUtc).TotalHours);
      // Every listed hour lasts one hour, even across the switch.
      foreach (EnergyPeriod hour in r.Hours)
        Assert.Equal(1, (hour.EndUtc - hour.StartUtc).TotalHours);
      for (int i = 1; i < r.Hours.Count; i++)
        Assert.Equal(r.Hours[i - 1].EndUtc, r.Hours[i].StartUtc);
    }

    [Fact]
    public void ADaylightSavingAutumnDayHas25Hours() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 10, 25, 0));
      rig.AddMeteredPsu(200);
      DateTime next = EnergyRig.Local(2026, 10, 26, 0);
      Assert.Equal(25, (next - rig.Now).TotalHours);
      rig.Run(next.AddSeconds(-10), 10);
      rig.Service.Sample(next);
      rig.Now = next.AddHours(5);
      EnergyReport r = rig.Service.Report();
      Assert.Equal(5.0, r.Yesterday!.KWh, 6);
      Assert.Equal(25, (r.Yesterday.EndUtc - r.Yesterday.StartUtc).TotalHours);
      // The repeated 03:00 hour is two buckets.
      int covered = r.Hours.Count(h => h.CoveredHours > 0.99 && h.StartUtc < next);
      Assert.True(covered >= 24);
    }

    [Fact]
    public void MonthsSplitAtLocalMidnight() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 30, 22));
      rig.AddMeteredPsu(200);
      rig.Run(EnergyRig.Local(2026, 12, 1, 2), 5);
      EnergyReport r = rig.Service.Report();
      Assert.Equal(0.4, r.LastMonth!.KWh, 6);
      Assert.Equal(0.4, r.ThisMonth!.KWh, 6);
      Assert.Equal(0.8, r.ThisYear!.KWh, 6);   // both months are in 2026
      Assert.Equal(0.8, r.AllTime!.KWh, 6);
      Assert.Equal(2, r.Months.Count);
      Assert.Equal(EnergyRig.Local(2026, 12, 1), r.ThisMonth.StartUtc);
      Assert.Equal(EnergyRig.Local(2027, 1, 1), r.ThisMonth.EndUtc);
      Assert.Null(r.MonthProjectionKWh);   // the first days of a month have no projection
      Assert.Equal(0.8, r.Last7Days!.KWh, 6);
    }

    [Fact]
    public void TheYearStartsAtLocalNewYear() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 12, 31, 23));
      rig.AddMeteredPsu(200);
      rig.Run(EnergyRig.Local(2027, 1, 1, 1), 5);
      EnergyReport r = rig.Service.Report();
      Assert.Equal(0.2, r.ThisYear!.KWh, 6);
      Assert.Equal(0.4, r.AllTime!.KWh, 6);
    }

    [Fact]
    public void TheMonthIsProjectedAtTheCurrentPace() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 10));
      rig.AddMeteredPsu(100);
      rig.Settings.SetValue(EnergyService.PriceModeSetting, "Fixed");
      rig.Settings.SetValue(EnergyService.FixedPriceSetting, "0.2");
      rig.Service.ReloadSettings();
      rig.Run(EnergyRig.Local(2026, 11, 10, 1), 5);
      EnergyReport r = rig.Service.Report();
      double elapsed = (rig.Now - EnergyRig.Local(2026, 11, 1)).TotalHours;
      Assert.Equal(0.1 * 30 * 24 / elapsed, r.MonthProjectionKWh!.Value, 6);
      Assert.Equal(r.MonthProjectionKWh.Value * 0.2, r.MonthProjectionCost!.Value, 6);
    }

    [Fact]
    public void TypicalIdleAndHeavyWattsAreMediansOfTheirHours() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 10, 8));
      SimSensor input = rig.AddMeteredPsu(80);
      SimHardware cpu = new SimHardware("AMD Ryzen 7 7800X3D", HardwareType.CPU, "amdcpu", "0");
      SimSensor load = cpu.Add("CPU Total", SensorType.Load);
      rig.Computer.Add(cpu);
      load.Value = 1;
      rig.Run(EnergyRig.Local(2026, 11, 10, 12), 5);
      load.Value = 100;
      input.Value = 400;
      rig.Run(EnergyRig.Local(2026, 11, 10, 15), 5);
      rig.Now = EnergyRig.Local(2026, 11, 10, 16);
      EnergyReport r = rig.Service.Report();
      Assert.Equal(80, r.TypicalIdleWatts!.Value, 3);
      Assert.Equal(400, r.TypicalHeavyWatts!.Value, 3);
      Assert.Null(r.IdleAllMonthCost);   // no price
    }

    [Fact]
    public void SampleAllocatesNothing() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.AddMeteredPsu(200);
      SimHardware cpu = new SimHardware("Intel Core i7-14700KF", HardwareType.CPU, "intelcpu", "0");
      cpu.Add("CPU Total", SensorType.Load).Value = 10;
      cpu.Add("CPU Package", SensorType.Power).Value = 40;
      rig.Computer.Add(cpu);
      rig.Settings.SetValue(EnergyService.PriceModeSetting, "DayNight");
      rig.Settings.SetValue(EnergyService.DayPriceSetting, "0.2");
      rig.Settings.SetValue(EnergyService.NightPriceSetting, "0.1");
      rig.Service.ReloadSettings();
      EnergyService service = rig.Service;
      for (int i = 0; i < 50; i++) {
        rig.Now = rig.Now.AddSeconds(1);
        service.Sample();
      }
      long before = GC.GetAllocatedBytesForCurrentThread();
      for (int i = 0; i < 1000; i++) {
        rig.Now = rig.Now.AddSeconds(1);
        service.Sample();
      }
      Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void ReportIsCheapAndReusesClosedPeriods() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.AddMeteredPsu(200);
      rig.Run(rig.Now.AddHours(3), 10);
      EnergyReport a = rig.Service.Report();
      rig.Now = rig.Now.AddSeconds(1);
      rig.Service.Sample(rig.Now);
      EnergyReport b = rig.Service.Report();
      Assert.Same(a.Hours[0], b.Hours[0]);
      Assert.NotSame(a.Hours[47], b.Hours[47]);
      Assert.True(b.Today!.KWh > a.Today!.KWh);
    }

    [Fact]
    public void DisabledRecordsNothing() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.AddMeteredPsu(200);
      rig.Service.Enabled = false;
      rig.Run(rig.Now.AddMinutes(10));
      Assert.Null(rig.Service.Current);
      Assert.Equal(0, rig.Service.TotalKWh);
      Assert.Equal("false", rig.Settings.GetValue(EnergyService.EnabledSetting, "true"));
    }
  }

  public class EnergyPriceTests {

    [Fact]
    public void SpotPriceAddsExtrasThenVat() {
      MemorySettings s = new MemorySettings();
      s.SetValue(EnergyService.PriceModeSetting, "Spot");
      s.SetValue(EnergyService.SpotAreaSetting, "ee");
      s.SetValue(EnergyService.SpotExtraSetting, "0.05");
      s.SetValue(EnergyService.VatSetting, "24");
      EnergySettings cfg = EnergySettings.Read(s);
      Assert.Equal("EE", cfg.SpotArea);
      Assert.Equal((0.1 + 0.05) * 1.24, cfg.SpotFinal(100), 9);
      Assert.Equal((-0.01 + 0.05) * 1.24, cfg.SpotFinal(-10), 9);
      Assert.Equal("EUR", cfg.EffectiveCurrencyCode);
    }

    [Fact]
    public void VatDefaultsToTheZoneAndAcceptsADecimalComma() {
      MemorySettings s = new MemorySettings();
      s.SetValue(EnergyService.SpotAreaSetting, "FI");
      EnergySettings cfg = EnergySettings.Read(s);
      Assert.Equal(25.5, cfg.VatPercent);
      Assert.True(cfg.VatIsDefault);
      s.SetValue(EnergyService.FixedPriceSetting, "0,25");
      Assert.Equal(0.25, EnergySettings.Read(s).FixedPrice);
      s.SetValue(EnergyService.VatSetting, "0");
      Assert.Equal(0, EnergySettings.Read(s).VatPercent);
    }

    [Fact]
    public void NightHoursAndWeekends() {
      MemorySettings s = new MemorySettings();
      s.SetValue(EnergyService.NightStartSetting, "22");
      s.SetValue(EnergyService.NightEndSetting, "7");
      EnergySettings cfg = EnergySettings.Read(s);
      DateTime monday = new DateTime(2026, 11, 2);
      Assert.True(cfg.IsNight(monday.AddHours(23)));
      Assert.True(cfg.IsNight(monday.AddHours(6)));
      Assert.False(cfg.IsNight(monday.AddHours(7)));
      Assert.False(cfg.IsNight(monday.AddHours(21)));
      Assert.False(cfg.IsNight(new DateTime(2026, 11, 7, 12, 0, 0)));   // Saturday
      s.SetValue(EnergyService.WeekendNightSetting, "true");
      cfg = EnergySettings.Read(s);
      Assert.True(cfg.IsNight(new DateTime(2026, 11, 7, 12, 0, 0)));
      Assert.True(cfg.IsNight(new DateTime(2026, 11, 8, 12, 0, 0)));
      Assert.False(cfg.IsNight(monday.AddHours(12)));
      s.SetValue(EnergyService.NightStartSetting, "1");
      s.SetValue(EnergyService.NightEndSetting, "6");
      cfg = EnergySettings.Read(s);
      Assert.True(cfg.IsNight(monday.AddHours(3)));
      Assert.False(cfg.IsNight(monday.AddHours(23)));
    }

    [Fact]
    public void DayNightCostsFollowTheLocalHour() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 21));   // a Tuesday
      rig.AddMeteredPsu(1000);
      rig.Settings.SetValue(EnergyService.PriceModeSetting, "DayNight");
      rig.Settings.SetValue(EnergyService.DayPriceSetting, "0.30");
      rig.Settings.SetValue(EnergyService.NightPriceSetting, "0.10");
      rig.Service.ReloadSettings();
      rig.Run(EnergyRig.Local(2026, 11, 3, 23), 5);
      EnergyReport r = rig.Service.Report();
      Assert.Equal(2, r.Today!.KWh, 6);
      Assert.Equal(0.30 + 0.10, r.Today.Cost!.Value, 4);
      Assert.Null(r.CheapestToday);   // only an hour of today is left
      Assert.Equal(EnergyRig.Local(2026, 11, 4), r.CheapestTomorrow!.StartUtc);
      Assert.Equal(0.10, r.CheapestTomorrow.AveragePricePerKWh, 9);
      Assert.Equal(48, r.Prices.Count);
      Assert.Equal(0.10, r.Now!.PricePerKWh!.Value, 9);   // 23:00 is night
      Assert.Equal(0.10, r.Now.CostPerHour!.Value, 6);    // 1 kW for an hour
    }

    [Fact]
    public async Task QuarterHourSpotPricesAreUsedPerQuarter() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.AddMeteredPsu(1000);
      rig.Settings.SetValue(EnergyService.PriceModeSetting, "Spot");
      rig.Settings.SetValue(EnergyService.SpotAreaSetting, "EE");
      rig.Settings.SetValue(EnergyService.VatSetting, "0");
      DateTime today = EnergyRig.Local(2026, 11, 3);
      rig.Answer = uri => Elering(today, today.AddDays(2), 900, i => i % 4 * 100.0);
      rig.Service.ReloadSettings();
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      rig.Run(EnergyRig.Local(2026, 11, 3, 11), 1);
      EnergyReport r = rig.Service.Report();
      // 0.25 kWh in each quarter at 0, 0.1, 0.2 and 0.3 per kWh.
      Assert.Equal(0.25 * (0 + 0.1 + 0.2 + 0.3), r.Today!.Cost!.Value, 3);
      Assert.Equal(TimeSpan.FromMinutes(15), r.Prices[0].Length);
      Assert.Equal(2 * 96, r.Prices.Count);
      Assert.Equal(today, r.Prices[0].StartUtc);
      Assert.Equal("EE", r.SpotArea);
      Assert.Null(r.PriceProblem);
      Assert.NotNull(r.PricesUpdatedUtc);
      Assert.Single(rig.Requests);
      Assert.Contains("dashboard.elering.ee", rig.Requests[0].Host);
      Assert.Null(rig.Requests[0].UserInfo.Length > 0 ? "user info" : null);
    }

    [Fact]
    public async Task HourlySpotPricesWork() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.AddMeteredPsu(500);
      rig.Settings.SetValue(EnergyService.PriceModeSetting, "Spot");
      rig.Settings.SetValue(EnergyService.SpotAreaSetting, "DE-LU");
      rig.Settings.SetValue(EnergyService.VatSetting, "19");
      rig.Settings.SetValue(EnergyService.SpotExtraSetting, "0.1");
      DateTime today = EnergyRig.Local(2026, 11, 3);
      rig.Answer = uri => EnergyCharts(today.AddDays(-1), today.AddDays(2), 3600, i => 50);
      rig.Service.ReloadSettings();
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      rig.Run(EnergyRig.Local(2026, 11, 3, 12), 5);
      EnergyReport r = rig.Service.Report();
      Assert.Equal(1, r.Today!.KWh, 6);
      Assert.Equal(1 * (0.05 + 0.1) * 1.19, r.Today.Cost!.Value, 4);
      Assert.Contains("api.energy-charts.info", rig.Requests[0].Host);
      Assert.Contains("bzn=DE-LU", rig.Requests[0].Query);
      Assert.Equal(TimeSpan.FromHours(1), r.Prices[0].Length);
    }

    [Fact]
    public async Task NoNetworkUnlessSpotPricesAreChosen() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 15));
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      rig.Settings.SetValue(EnergyService.PriceModeSetting, "Fixed");
      rig.Service.ReloadSettings();
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      Assert.Empty(rig.Requests);
    }

    [Fact]
    public async Task TomorrowIsAskedForOnlyAfterTwoInTheAfternoonCentralEuropeanTime() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.Settings.SetValue(EnergyService.PriceModeSetting, "Spot");
      DateTime today = EnergyRig.Local(2026, 11, 3);
      rig.Answer = uri => Elering(today, CetDayEnd(today), 900, i => 80);
      rig.Service.ReloadSettings();
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      Assert.Single(rig.Requests);
      // Today known, before 14:00 CET: nothing to ask.
      rig.Now = EnergyRig.Local(2026, 11, 3, 14, 30);   // 13:30 CET
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      Assert.Single(rig.Requests);
      // After 14:00 CET tomorrow is due; it is still missing, so ask, then wait 15 minutes.
      rig.Now = EnergyRig.Local(2026, 11, 3, 15, 30);
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      Assert.Equal(2, rig.Requests.Count);
      rig.Now = rig.Now.AddMinutes(5);
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      Assert.Equal(2, rig.Requests.Count);
      rig.Answer = uri => Elering(today, today.AddDays(2), 900, i => 80);
      rig.Now = rig.Now.AddMinutes(11);
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      Assert.Equal(3, rig.Requests.Count);
      Assert.NotNull(rig.Service.Report().CheapestTomorrow);
      rig.Now = rig.Now.AddMinutes(30);
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      Assert.Equal(3, rig.Requests.Count);
    }

    [Fact]
    public void TomorrowCountsAsPublishedFromTwoInTheAfternoonCentralEuropeanTime() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      // 13:59 CET on 3 November is 12:59 UTC; the exchange day ends at 23:00 UTC.
      Assert.Equal(new DateTime(2026, 11, 3, 23, 0, 0), rig.Service.PublishedUntil(new DateTime(2026, 11, 3, 12, 59, 0)));
      Assert.Equal(new DateTime(2026, 11, 4, 23, 0, 0), rig.Service.PublishedUntil(new DateTime(2026, 11, 3, 13, 0, 0)));
    }

    [Fact]
    public async Task FailuresBackOffAndAreExplained() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.Settings.SetValue(EnergyService.PriceModeSetting, "Spot");
      rig.Settings.SetValue(EnergyService.SpotAreaSetting, "SE3");
      rig.Answer = uri => throw new HttpRequestException("offline");
      rig.Service.ReloadSettings();
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      Assert.Single(rig.Requests);
      Assert.Equal("No connection to the price service.", rig.Service.Report().PriceProblem);
      rig.Now = rig.Now.AddSeconds(30);
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      Assert.Single(rig.Requests);   // waits a minute after the first failure
      rig.Now = rig.Now.AddSeconds(31);
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      Assert.Equal(2, rig.Requests.Count);
      rig.Now = rig.Now.AddSeconds(90);
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      Assert.Equal(2, rig.Requests.Count);   // two minutes after the second
    }

    [Fact]
    public async Task EleringFailureFallsBackToEnergyCharts() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.Settings.SetValue(EnergyService.PriceModeSetting, "Spot");
      rig.Settings.SetValue(EnergyService.SpotAreaSetting, "LV");
      DateTime today = EnergyRig.Local(2026, 11, 3);
      rig.Answer = uri => uri.Host.Contains("elering") ? throw new HttpRequestException("down")
        : EnergyCharts(today, today.AddDays(2), 900, i => 70);
      rig.Service.ReloadSettings();
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      Assert.Equal(2, rig.Requests.Count);
      Assert.Equal(192, rig.Service.Report().Prices.Count);
    }

    [Fact]
    public async Task PricesAreCachedAcrossRestarts() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.Settings.SetValue(EnergyService.PriceModeSetting, "Spot");
      DateTime today = EnergyRig.Local(2026, 11, 3);
      rig.Answer = uri => Elering(today, CetDayEnd(today), 900, i => 80);
      rig.Service.ReloadSettings();
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      Assert.True(File.Exists(rig.Service.PricesFilePath));
      rig.Recreate();
      rig.Service.Load();
      await rig.Service.RefreshPricesAsync(CancellationToken.None);
      Assert.Single(rig.Requests);
      Assert.Equal(100, rig.Service.Report().Prices.Count);   // today and the first hour of tomorrow
    }

    [Fact]
    public void EnergyWithoutAPriceIsPricedWhenOneIsChosenAndPastCostsStay() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.AddMeteredPsu(1000);
      rig.Run(EnergyRig.Local(2026, 11, 3, 11), 5);
      Assert.Null(rig.Service.Report().Today!.Cost);
      rig.Settings.SetValue(EnergyService.PriceModeSetting, "Fixed");
      rig.Settings.SetValue(EnergyService.FixedPriceSetting, "0.20");
      rig.Service.ReloadSettings();
      Assert.Equal(0.20, rig.Service.Report().Today!.Cost!.Value, 6);
      rig.Settings.SetValue(EnergyService.FixedPriceSetting, "0.50");
      rig.Service.ReloadSettings();
      rig.Now = rig.Now.AddSeconds(5);
      rig.Run(EnergyRig.Local(2026, 11, 3, 12), 5);
      // The first hour keeps 0.20; the second costs 0.50.
      Assert.Equal(0.20 + 0.50, rig.Service.Report().Today!.Cost!.Value, 3);
    }

    [Fact]
    public void TheCheapestThreeHoursStillAheadToday() {
      DateTime start = new DateTime(2026, 11, 2, 22, 0, 0, DateTimeKind.Utc);
      List<PricePoint> prices = new List<PricePoint>();
      double[] hourly = { 9, 8, 7, 1, 1, 1, 5, 6, 7, 8, 2, 2, 2, 2, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9 };
      for (int h = 0; h < 24; h++)
        for (int q = 0; q < 4; q++)
          prices.Add(new PricePoint(start.AddHours(h).AddMinutes(15 * q), TimeSpan.FromMinutes(15), hourly[h]));
      DateTime end = start.AddDays(1);
      CheapWindow? all = EnergyReportBuilder.Cheapest(prices, start, end, true);
      Assert.Equal(start.AddHours(3), all!.StartUtc);
      Assert.Equal(1, all.AveragePricePerKWh, 9);
      // At 05:20 the 03:00 run is gone; 10:00 to 13:00 is next.
      CheapWindow? later = EnergyReportBuilder.Cheapest(prices, start.AddHours(5).AddMinutes(20), end, true);
      Assert.Equal(start.AddHours(10), later!.StartUtc);
      Assert.Equal(TimeSpan.FromHours(3), later.Length);
      // Less than three hours left: none.
      Assert.Null(EnergyReportBuilder.Cheapest(prices, start.AddHours(22), end, true));
      // A gap in the data breaks a run.
      prices.RemoveAt(4 * 11);
      CheapWindow? gap = EnergyReportBuilder.Cheapest(prices, start.AddHours(5).AddMinutes(20), end, true);
      Assert.NotEqual(start.AddHours(10), gap!.StartUtc);
    }

    // ---- payloads -------------------------------------------------------------------

    /// <summary>Captured from Elering's API on 2026-11-29 (first periods of the day, EE and FI).</summary>
    internal const string EleringSample = "{\"success\":true,\"data\":{\"ee\":[" +
      "{\"timestamp\":1795903200,\"price\":116.0000},{\"timestamp\":1795904100,\"price\":110.9000}," +
      "{\"timestamp\":1795905000,\"price\":59.4100},{\"timestamp\":1795905900,\"price\":53.0000}," +
      "{\"timestamp\":1795906800,\"price\":111.6000}]," +
      "\"fi\":[{\"timestamp\":1795903200,\"price\":87.4800},{\"timestamp\":1795904100,\"price\":68.9400}]," +
      "\"lv\":[],\"lt\":[]}}";

    /// <summary>Captured from Energy-Charts on 2026-11-29 (EE, from 00:00 UTC).</summary>
    internal const string EnergyChartsSample = "{\"license_info\":\"CC BY 4.0 (creativecommons.org/licenses/by/4.0) " +
      "from Bundesnetzagentur | SMARD.de\",\"unix_seconds\":[1795910400,1795911300,1795912200,1795913100]," +
      "\"price\":[109.1,108.44,null,106.16],\"unit\":\"EUR / MWh\",\"deprecated\":false}";

    [Fact]
    public void ParsesElering() {
      SpotPriceTable t = SpotPriceParser.ParseElering(EleringSample, "EE", DateTime.UtcNow);
      Assert.Equal(5, t.Count);
      Assert.Equal(new DateTime(2026, 11, 28, 22, 0, 0, DateTimeKind.Utc), t.StartUtc(0));
      Assert.Equal(900, t.LengthSeconds(0));
      Assert.Equal(900, t.LengthSeconds(4));   // the last one as long as the others
      Assert.Equal(116.0, t.Price(0));
      Assert.Equal(53.0, t.Price(3));
      Assert.Equal(2, SpotPriceParser.ParseElering(EleringSample, "FI", DateTime.UtcNow).Count);
      Assert.Equal(0, SpotPriceParser.ParseElering(EleringSample, "LV", DateTime.UtcNow).Count);
      Assert.Throws<FormatException>(() => SpotPriceParser.ParseElering("{\"success\":false}", "EE", DateTime.UtcNow));
      Assert.Throws<FormatException>(() => SpotPriceParser.ParseElering("<html>", "EE", DateTime.UtcNow));
    }

    [Fact]
    public void ParsesEnergyCharts() {
      SpotPriceTable t = SpotPriceParser.ParseEnergyCharts(EnergyChartsSample, "EE", DateTime.UtcNow);
      Assert.Equal(3, t.Count);   // the null price is skipped
      Assert.Equal(new DateTime(2026, 11, 29, 0, 0, 0, DateTimeKind.Utc), t.StartUtc(0));
      Assert.Equal(108.44, t.Price(1));
      Assert.Equal(900, t.LengthSeconds(1));   // a missing period is not filled with its neighbour
      Assert.Equal(106.16, t.Price(2));
      Assert.Equal(-1, t.IndexOf(new DateTime(2026, 11, 29, 0, 35, 0, DateTimeKind.Utc)));
      Assert.Equal(0, t.IndexOf(new DateTime(2026, 11, 29, 0, 14, 59, DateTimeKind.Utc)));
      Assert.Throws<FormatException>(() => SpotPriceParser.ParseEnergyCharts(
        "{\"unix_seconds\":[1],\"price\":[1],\"unit\":\"EUR / kWh\"}", "EE", DateTime.UtcNow));
    }

    [Fact]
    public void PriceCacheRoundTrips() {
      SpotPriceTable t = SpotPriceParser.ParseElering(EleringSample, "EE", new DateTime(2026, 11, 29, 12, 0, 0,
        DateTimeKind.Utc));
      SpotPriceTable? back = SpotPriceParser.DeserializeCache(SpotPriceParser.SerializeCache(t));
      Assert.NotNull(back);
      Assert.Equal(t.Count, back!.Count);
      Assert.Equal("EE", back.Area);
      Assert.Equal(t.Price(2), back.Price(2));
      Assert.Equal(t.UpdatedUtc, back.UpdatedUtc);
      Assert.Null(SpotPriceParser.DeserializeCache(Encoding.UTF8.GetBytes("{broken")));
    }

    [Fact]
    public void RequestsCarryOnlyZoneAndDates() {
      DateTime from = new DateTime(2026, 11, 28, 22, 0, 0, DateTimeKind.Utc);
      Uri e = SpotPriceClient.EleringUri("EE", from, from.AddDays(2));
      Assert.Equal("https://dashboard.elering.ee/api/nps/price?start=2026-11-28T22:00:00.000Z&end=2026-11-30T21:59:59.999Z",
        e.ToString());
      Uri c = SpotPriceClient.EnergyChartsUri("SE3", from, from.AddDays(1));
      Assert.Equal("https://api.energy-charts.info/price?bzn=SE3&start=2026-11-28T22:00Z&end=2026-11-29T21:45Z",
        c.ToString());
    }

    [Fact]
    public void SpotAreasHaveNames() {
      (string Code, string Name)[] areas = EnergyService.SpotAreas;
      Assert.Contains(areas, a => a.Code == "EE" && a.Name == "Estonia");
      Assert.Contains(areas, a => a.Code == "SE3");
      Assert.Contains(areas, a => a.Code == "DE-LU");
      Assert.Equal(areas.Length, areas.Select(a => a.Code).Distinct().Count());
      Assert.Equal(24, EnergyService.DefaultVatPercent("EE"));
    }

    /// <summary>The end of the exchange day (Central European time) that contains a Tallinn midnight: an hour later.</summary>
    private static DateTime CetDayEnd(DateTime tallinnMidnightUtc) {
      return tallinnMidnightUtc.AddDays(1).AddHours(1);
    }

    internal static string Elering(DateTime fromUtc, DateTime toUtc, int step, Func<int, double> price) {
      StringBuilder b = new StringBuilder("{\"success\":true,\"data\":{\"ee\":[");
      int i = 0;
      for (DateTime t = fromUtc; t < toUtc; t = t.AddSeconds(step), i++) {
        if (i > 0)
          b.Append(',');
        b.Append("{\"timestamp\":").Append(SpotPriceTable.ToUnix(t)).Append(",\"price\":")
          .Append(price(i).ToString("0.0###", CultureInfo.InvariantCulture)).Append('}');
      }
      string list = b.ToString().Substring(b.ToString().IndexOf('[') + 1);
      return "{\"success\":true,\"data\":{\"ee\":[" + list + "],\"lv\":[" + list + "],\"lt\":[],\"fi\":[]}}";
    }

    internal static string EnergyCharts(DateTime fromUtc, DateTime toUtc, int step, Func<int, double> price) {
      List<string> times = new List<string>(), prices = new List<string>();
      int i = 0;
      for (DateTime t = fromUtc; t < toUtc; t = t.AddSeconds(step), i++) {
        times.Add(SpotPriceTable.ToUnix(t).ToString(CultureInfo.InvariantCulture));
        prices.Add(price(i).ToString("0.0###", CultureInfo.InvariantCulture));
      }
      return "{\"license_info\":\"test\",\"unix_seconds\":[" + string.Join(",", times) + "],\"price\":[" +
        string.Join(",", prices) + "],\"unit\":\"EUR / MWh\",\"deprecated\":false}";
    }
  }

  public class EnergyStorageTests {

    [Fact]
    public void HistoryRoundTrips() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.AddMeteredPsu(300);
      rig.Settings.SetValue(EnergyService.PriceModeSetting, "Fixed");
      rig.Settings.SetValue(EnergyService.FixedPriceSetting, "0.2");
      rig.Service.ReloadSettings();
      rig.Run(EnergyRig.Local(2026, 11, 3, 12, 30), 5);
      EnergyReport before = rig.Service.Report();
      Assert.True(rig.Service.Save());
      rig.Recreate();
      rig.Service.Load();
      Assert.Null(rig.Service.LoadProblem);
      EnergyReport after = rig.Service.Report();
      Assert.Equal(before.Today!.KWh, after.Today!.KWh, 6);
      Assert.Equal(before.Today.Cost!.Value, after.Today.Cost!.Value, 5);
      Assert.Equal(before.Today.CoveredHours, after.Today.CoveredHours, 3);
      Assert.Equal(before.Today.KWhByPart["psu-loss"], after.Today.KWhByPart["psu-loss"], 4);
      Assert.Equal(before.TrackingSinceUtc, after.TrackingSinceUtc);
      // Continuing within the same hour adds to it.
      rig.Now = rig.Now.AddSeconds(1);
      rig.Run(rig.Now.AddMinutes(10), 5);
      Assert.Equal(before.Today.KWh + 0.3 * (10 * 60 + 0) / 3600, rig.Service.Report().Today!.KWh, 3);
    }

    [Fact]
    public void AnHourWithTheClockSetBackSurvivesSavingAndLoading() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.AddMeteredPsu(360);
      rig.Run(EnergyRig.Local(2026, 11, 3, 10, 58), 5);
      rig.Now = rig.Now.AddMinutes(-5);   // the clock is corrected back within the hour
      rig.Run(EnergyRig.Local(2026, 11, 3, 10, 59).AddSeconds(55), 5);
      double before = rig.Service.Report().Today!.KWh;
      Assert.True(before > 0.36 * 3700 / 3600);   // more real seconds than the clock hour holds
      Assert.True(rig.Service.Save());
      rig.Recreate();
      rig.Service.Load();
      Assert.Null(rig.Service.LoadProblem);
      Assert.Equal(before, rig.Service.Report().Today!.KWh, 6);
    }

    [Fact]
    public void EnergySampledBeforeLoadingIsKept() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.AddMeteredPsu(360);
      rig.Run(EnergyRig.Local(2026, 11, 3, 11), 5);
      rig.Service.Save();
      rig.Recreate();
      rig.Now = rig.Now.AddSeconds(5);
      rig.Run(EnergyRig.Local(2026, 11, 3, 11, 10), 5);   // the new instance samples before Load
      rig.Service.Load();
      rig.Now = rig.Now.AddSeconds(5);
      rig.Run(EnergyRig.Local(2026, 11, 3, 11, 20), 5);
      // An hour, then 595 s (the new instance's first sample only starts timing), then 600 s.
      Assert.Equal(0.36 * (3600 + 595 + 600) / 3600, rig.Service.Report().Today!.KWh, 6);
    }

    [Fact]
    public void ACorruptFileIsMovedAsideAndTheBackupRestored() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.AddMeteredPsu(200);
      rig.Run(EnergyRig.Local(2026, 11, 3, 11), 5);
      rig.Service.Save();
      rig.Run(EnergyRig.Local(2026, 11, 3, 11, 30), 5);
      rig.Service.Save();   // the first save becomes .bak
      File.WriteAllText(rig.Service.FilePath, "{\"format\":\"ohm-energy-history\",\"version\":1,\"hours\":[[1,2");
      rig.Recreate();
      rig.Service.Load();
      Assert.NotNull(rig.Service.LoadProblem);
      Assert.Contains("restored", rig.Service.LoadProblem);
      Assert.Single(Directory.GetFiles(rig.Directory, "energy-history.corrupt-*.json"));
      Assert.Equal(0.2, rig.Service.Report().Today!.KWh, 3);
    }

    [Fact]
    public void ACorruptFileWithoutBackupStartsOver() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      File.WriteAllText(Path.Combine(rig.Directory, EnergyService.FileName), "not json");
      rig.Service.Load();
      Assert.NotNull(rig.Service.LoadProblem);
      Assert.Single(Directory.GetFiles(rig.Directory, "energy-history.corrupt-*.json"));
      Assert.False(File.Exists(Path.Combine(rig.Directory, EnergyService.FileName)));
    }

    [Fact]
    public void AFileFromANewerVersionIsKept() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      File.WriteAllText(Path.Combine(rig.Directory, EnergyService.FileName),
        "{\"format\":\"ohm-energy-history\",\"version\":99}");
      rig.Service.Load();
      Assert.Contains("newer", rig.Service.LoadProblem);
      Assert.True(File.Exists(Path.Combine(rig.Directory, "energy-history.v99.json")));
    }

    [Fact]
    public void OldHoursBecomeDaysAndAYearStaysSmall() {
      EnergyHistory history = new EnergyHistory { CreatedUtc = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc) };
      DateTime start = EnergyRig.Local(2025, 1, 1);
      for (DateTime t = start; t < start.AddDays(500); t = EnergyTime.NextHourStartUtc(t, EnergyRig.Tallinn))
        history.Hours.Add(new EnergyBucket {
          StartUtc = t, Seconds = 3600, Wh = 123.456, CpuWh = 40.12, GpuWh = 50.34, RestWh = 20.5, LossWh = 12.49,
          PeakW = 250.3, Cost = 0.02469, PricedWh = 123.456, IdleSeconds = 1800, IdleWh = 40.1, HeavySeconds = 600,
          HeavyWh = 50.2
        });
      double total = history.Hours.Sum(h => h.Wh);
      DateTime today = EnergyTime.LocalDate(start.AddDays(500), EnergyRig.Tallinn);
      Assert.True(history.Compact(EnergyTime.DayStartUtc(today.AddDays(-EnergyHistory.HourRetentionDays),
        EnergyRig.Tallinn), EnergyRig.Tallinn, null));
      Assert.Equal(100, history.Days.Count);
      Assert.Equal(total, history.Hours.Sum(h => h.Wh) + history.Days.Sum(d => d.Wh), 6);
      Assert.Equal(24 * 123.456, history.Days[1].Wh, 6);
      // A 23-hour day keeps its length.
      Assert.Contains(history.Days, d => Math.Abs(d.LengthHours - 23) < 1e-9);
      byte[] data = EnergyStore.Serialize(history, DateTime.UtcNow);
      // A year of hours (every hour of every day) in about a megabyte or less.
      Assert.True(data.Length < 1_100_000 * 400 / 365, data.Length.ToString(CultureInfo.InvariantCulture));
      EnergyHistory back = EnergyStore.Deserialize(data);
      Assert.Equal(history.Hours.Count, back.Hours.Count);
      Assert.Equal(history.Days.Count, back.Days.Count);
      Assert.Equal(total, back.Hours.Sum(h => h.Wh) + back.Days.Sum(d => d.Wh), 1);
      Assert.Equal(history.Days[5].Day, back.Days[5].Day);
    }

    [Fact]
    public void ResetDeletesTheRecords() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.AddMeteredPsu(200);
      rig.Run(EnergyRig.Local(2026, 11, 3, 11), 5);
      rig.Service.ResetData();
      Assert.Equal(0, rig.Service.TotalKWh);
      Assert.Equal(0, rig.Service.Report().Today!.KWh);
      rig.Recreate();
      rig.Service.Load();
      Assert.Equal(0, rig.Service.TotalKWh);
    }
  }

  public class EnergyIntegrationTests {

    [Fact]
    public void ReportJsonIsValidAndComplete() {
      using EnergyRig rig = new EnergyRig(EnergyRig.Local(2026, 11, 3, 10));
      rig.AddMeteredPsu(200);
      rig.Run(EnergyRig.Local(2026, 11, 3, 10, 30), 5);
      byte[] json = EnergyFormat.ToUtf8Bytes(rig.Service.Report());
      using JsonDocument doc = JsonDocument.Parse(json);
      JsonElement root = doc.RootElement;
      Assert.Equal(200, root.GetProperty("now").GetProperty("wallWatts").GetDouble(), 1);
      Assert.Equal("measuredPsu", root.GetProperty("now").GetProperty("source").GetString());
      Assert.Equal(0.1, root.GetProperty("periods").GetProperty("today").GetProperty("kWh").GetDouble(), 3);
      Assert.Equal(48, root.GetProperty("hours").GetArrayLength());
      Assert.Equal("none", root.GetProperty("priceMode").GetString());
      string md = EnergyFormat.ToMarkdown(rig.Service.Report());
      Assert.Contains("## Energy", md);
      Assert.Contains("measured by the power supply", md);
    }

    [Fact]
    public void PrometheusEnergyMetrics() {
      string text = PrometheusExporter.WriteEnergy(215.456, 12.3456789);
      Assert.Contains("# TYPE ohm_pc_power_watts gauge\nohm_pc_power_watts 215.46\n", text);
      Assert.Contains("# TYPE ohm_energy_kwh_total counter\nohm_energy_kwh_total 12.345679\n", text);
      Assert.DoesNotContain("ohm_pc_power_watts", PrometheusExporter.WriteEnergy(null, 1));
    }

    [Fact]
    public void HomeAssistantSeesAnEnergyMeter() {
      SensorSample total = new SensorSample("/pc", "This PC", HardwareType.PowerMonitor, "/pc/energy/1", "Total",
        SensorType.Energy, 1234567f);
      using JsonDocument doc = JsonDocument.Parse(HomeAssistantDiscovery.Config(total, "pc", "ohm", "0.17.0", 0));
      Assert.Equal("energy", doc.RootElement.GetProperty("device_class").GetString());
      Assert.Equal("kWh", doc.RootElement.GetProperty("unit_of_measurement").GetString());
      Assert.Equal("total_increasing", doc.RootElement.GetProperty("state_class").GetString());
      Assert.Equal("1.235", HomeAssistantDiscovery.FormatState(total, 1234567f));
      SensorSample battery = new SensorSample("/battery/0", "Battery", HardwareType.Battery, "/battery/0/energy/2",
        "Remaining Capacity", SensorType.Energy, 52500f);
      using JsonDocument b = JsonDocument.Parse(HomeAssistantDiscovery.Config(battery, "pc", "ohm", "0.17.0", 0));
      Assert.Equal("measurement", b.RootElement.GetProperty("state_class").GetString());
      Assert.Equal("52.5", HomeAssistantDiscovery.FormatState(battery, 52500f));
      SensorSample power = new SensorSample("/pc", "This PC", HardwareType.PowerMonitor, "/pc/power/0",
        "PC power (wall)", SensorType.Power, 210f);
      using JsonDocument p = JsonDocument.Parse(HomeAssistantDiscovery.Config(power, "pc", "ohm", "0.17.0", 0));
      Assert.Equal("power", p.RootElement.GetProperty("device_class").GetString());
    }

    [Fact]
    public void TheComputerAddsThisPcAfterEverythingElse() {
      MemorySettings settings = new MemorySettings();
      Computer computer = new Computer(settings);
      EnergyService service = new EnergyService(computer, settings, Path.GetTempPath());
      service.AttachSensors(computer);
      computer.Open();
      try {
        IHardware last = computer.Hardware[computer.Hardware.Length - 1];
        Assert.Equal(HardwareType.PowerMonitor, last.HardwareType);
        Assert.Equal("This PC", last.Name);
        Assert.Equal(1, computer.Hardware.Count(h => h.HardwareType == HardwareType.PowerMonitor));
      } finally {
        computer.Close();
      }
    }
  }
}
