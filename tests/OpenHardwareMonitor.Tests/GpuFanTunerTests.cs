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
using OpenHardwareMonitor.Hardware.Stress;
using Xunit;
using Xunit.Abstractions;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The fan curve tuner on an NVIDIA graphics card's fan, over the
  /// simulated thermal model: the core temperature as the target, the card's
  /// minimum (zero-RPM) as the floor, the hot spot as a safety stop.
  /// </summary>
  public class GpuFanTunerTests {

    private readonly ITestOutputHelper output;

    public GpuFanTunerTests(ITestOutputHelper output) {
      this.output = output;
    }

    /// <summary>
    /// A graphics card: 220 W under the moderate load, a card cooler whose
    /// resistance falls with airflow, and a fan that stops under 25 %
    /// (zero-RPM) while the card reports a minimum of 0.
    /// </summary>
    private static SimulatedThermalPc Card(double hotSpotAbove = 12, int seed = 3, double loadWatts = 220) {
      SimulatedFan fan = new SimulatedFan("gpu", 25, 30, 3000, 1.5, 0.02f, seed, minimum: 0, maximum: 100) {
        AutomaticDuty = 55
      };
      return new SimulatedThermalPc(0.12, 0.06, 400, loadWatts, seed, 0.4, 0.01, fan) {
        IdleWatts = 25,
        HotSpotAbove = hotSpotAbove,
        CpuReading = 48
      };
    }

    private static FanCurveTuner Tuner(SimulatedThermalPc pc, IFanTunerLoad? load, FanTunerOptions? options = null) {
      FanCalibration calibration = GpuFanTuning.CalibrationFor(pc.Fan.MinSoftwareValue, pc.Fan.MaxSoftwareValue, null);
      options ??= new FanTunerOptions();
      options.TargetTemperature = GpuFanTuning.DefaultTarget;
      options.GpuLimit = StressService.DefaultGpuTemperatureLimit;
      options.GpuHotSpotLimit = StressService.DefaultGpuHotSpotLimit;
      return new FanCurveTuner(pc, "/gpu-nvidia/0/control/0", "GPU Fan", pc.Fan, "/gpu-nvidia/0/temperature/0",
        calibration, null, load, options);
    }

    private static List<float> Run(SimulatedThermalPc pc, FanCurveTuner tuner, Action<double>? during = null) {
      if (!pc.LoadOn)
        pc.Advance(300);
      List<float> written = new List<float>();
      double start = pc.Now;
      while (tuner.IsRunning && pc.Now - start < 4000) {
        pc.Advance(1);
        int before = pc.Fan.Writes.Count;
        tuner.Tick();
        if (tuner.IsRunning)
          written.AddRange(pc.Fan.Writes.Skip(before));
        during?.Invoke(pc.Now - start);
      }
      Assert.False(tuner.IsRunning, "the run ends by itself");
      return written;
    }

    private void Report(FanTunerResult result) {
      output.WriteLine(result.Outcome + ": " + result.Message + " (" + result.Seconds.ToString("0") + " s)");
      foreach (ThermalObservation o in result.Observations)
        output.WriteLine("  " + (o.IsBaseline ? "baseline" : "step") + " duty " + o.Duty.ToString("0") +
          " steady " + o.SteadyTemperature.ToString("0.0"));
      if (result.Plan != null)
        foreach (FanCurvePoint p in result.Plan.Curve.Points)
          output.WriteLine("  point " + p.Temperature.ToString("0.0") + " °C -> " + p.Duty.ToString("0") + " %");
    }

    [Fact]
    public void ConvergesOnTheCoreTemperatureAndKeepsTheZeroRpmFloor() {
      SimulatedThermalPc pc = Card();
      FakeTunerLoad load = new FakeTunerLoad(pc);
      FanCurveTuner tuner = Tuner(pc, load);
      // The card reports 0 as its minimum; the tuner's floor is the zero-RPM start duty.
      Assert.Equal(GpuFanTuning.ZeroRpmStartDuty, tuner.FloorDuty);
      List<float> written = Run(pc, tuner);
      FanTunerResult result = tuner.Result!;
      Report(result);
      Assert.Equal(FanTunerOutcome.Completed, result.Outcome);
      FanCurvePlan plan = result.Plan!;
      Assert.True(plan.TargetReachable);

      // The curve truly holds 75 °C on the simulated card, without running needlessly fast.
      FanCurveSource tuned = plan.Curve.Sources[0];
      double equilibrium = pc.TrueEquilibrium(t => tuned.Evaluate(t));
      Assert.True(equilibrium <= GpuFanTuning.DefaultTarget + 0.5, "settles at " + equilibrium.ToString("0.0") + " °C");
      float quietest = pc.TrueRequiredDuty(GpuFanTuning.DefaultTarget - plan.Margin, tuner.FloorDuty);
      Assert.InRange(plan.RequiredDuty, quietest - 4, quietest + 8);

      // Never under the zero-RPM floor: the fan never stopped while the tuner drove it.
      Assert.All(written, d => Assert.True(d >= GpuFanTuning.ZeroRpmStartDuty - 0.01f, "wrote " + d));
      Assert.All(tuned.Points, p => Assert.True(p.Duty >= GpuFanTuning.ZeroRpmStartDuty - 0.01f));
      Assert.Equal(0, pc.Fan.LongestSoftwareStallSeconds);
      // The card is back on its driver's automatic control, and the load stopped.
      Assert.Equal(ControlMode.Default, pc.Fan.ControlMode);
      Assert.False(pc.LoadOn);
      Assert.Equal(1, load.Stops);
    }

    [Fact]
    public void TheUsersOwnGameAsTheLoadAlsoConverges() {
      SimulatedThermalPc pc = Card(seed: 11);
      // The user starts the game; the tuner starts no load of its own.
      pc.LoadOn = true;
      pc.Advance(240);
      FanCurveTuner tuner = Tuner(pc, null);
      Run(pc, tuner);
      Report(tuner.Result!);
      Assert.Equal(FanTunerOutcome.Completed, tuner.Result!.Outcome);
      Assert.True(pc.LoadOn, "the user's own load is left alone");
      Assert.Equal(ControlMode.Default, pc.Fan.ControlMode);
    }

    [Fact]
    public void TheHotSpotStopsTheRun() {
      // A card whose hot spot runs 30 °C over its core: at a 75 °C core it is near 105 °C.
      SimulatedThermalPc pc = Card(hotSpotAbove: 30);
      FakeTunerLoad load = new FakeTunerLoad(pc);
      FanCurveTuner tuner = Tuner(pc, load);
      double hottestHotSpot = 0;
      Run(pc, tuner, _ => hottestHotSpot = Math.Max(hottestHotSpot, pc.Temperature + 30));
      FanTunerResult result = tuner.Result!;
      Report(result);
      Assert.Equal(FanTunerOutcome.SafetyStop, result.Outcome);
      Assert.Contains("hot spot", result.Message);
      Assert.Null(result.Plan);
      Assert.False(pc.LoadOn);
      Assert.Equal(ControlMode.Default, pc.Fan.ControlMode);
      Assert.True(hottestHotSpot < StressService.DefaultGpuHotSpotLimit, "hot spot " + hottestHotSpot.ToString("0.0"));
    }

    [Fact]
    public void TheCoreLimitStopsTheRunBeforeTheCardOverheats() {
      // Far too much heat for this cooler: the core nears its 90 °C limit.
      SimulatedThermalPc pc = Card(hotSpotAbove: 8, loadWatts: 330);
      FakeTunerLoad load = new FakeTunerLoad(pc);
      FanCurveTuner tuner = Tuner(pc, load, new FanTunerOptions { StopAboveTarget = 30, AbortAboveTarget = 40 });
      Run(pc, tuner);
      Report(tuner.Result!);
      Assert.Equal(FanTunerOutcome.SafetyStop, tuner.Result!.Outcome);
      Assert.Contains("graphics card reached", tuner.Result.Message);
      Assert.True(pc.HottestSeen < StressService.DefaultGpuTemperatureLimit, "hottest " + pc.HottestSeen.ToString("0.0"));
      Assert.Equal(ControlMode.Default, pc.Fan.ControlMode);
    }

    [Theory]
    [InlineData(0f, null, 30f)]      // a card that reports no minimum: the zero-RPM start duty
    [InlineData(20f, null, 30f)]
    [InlineData(40f, null, 40f)]     // the card's own minimum when it is higher
    [InlineData(0f, 36f, 36f)]       // a measured start duty when there is one
    public void TheFloorIsTheCardsMinimumAndNeverUnderTheZeroRpmStart(float minimum, float? measured, float floor) {
      FanCalibration? calibration = measured.HasValue ? new FanCalibration(measured.Value, measured.Value, true) : null;
      FanCalibration c = GpuFanTuning.CalibrationFor(minimum, 100, calibration);
      Assert.Equal(floor, c.StartDuty);
      Assert.Equal(floor, c.MinRunningDuty);
      Assert.True(c.Stops);
      // Never above what the card allows.
      Assert.Equal(25f, GpuFanTuning.CalibrationFor(0, 25, null).StartDuty);
    }

    [Fact]
    public void OnlyNvidiaFansAreTunable() {
      Assert.True(GpuFanTuning.IsTunable(HardwareType.GpuNvidia));
      Assert.False(GpuFanTuning.IsTunable(HardwareType.GpuAti));
      Assert.False(GpuFanTuning.IsTunable(HardwareType.Mainboard));
      Assert.False(GpuFanTuning.IsTunable(null));
    }

    [Fact]
    public void TheTestLoadRunsOnTheSameCard() {
      (string, long)[] adapters = {
        ("Intel(R) UHD Graphics 770", 128L << 20),
        ("NVIDIA GeForce RTX 3070", 8L << 30),
        ("NVIDIA GeForce RTX 3060", 12L << 30)
      };
      Assert.Equal(1, GpuFanTuning.ChooseAdapter(adapters, "NVIDIA GeForce RTX 3070"));
      Assert.Equal(2, GpuFanTuning.ChooseAdapter(adapters, "nvidia geforce rtx 3060"));
      // Unknown name: the card with the most video memory.
      Assert.Equal(2, GpuFanTuning.ChooseAdapter(adapters, "Some card"));
      Assert.Equal(2, GpuFanTuning.ChooseAdapter(adapters, null));
      Assert.Equal(-1, GpuFanTuning.ChooseAdapter(Array.Empty<(string, long)>(), "NVIDIA GeForce RTX 3070"));
    }

    [Theory]
    [InlineData(40, 1.0, 0)]
    [InlineData(40, 0.7, 17)]
    [InlineData(40, 0.5, 40)]
    [InlineData(90, 0.2, 360)]
    [InlineData(400, 0.2, 500)]     // capped
    [InlineData(0, 0.7, 0)]
    public void TheModerateGpuLoadPausesBetweenDispatches(double dispatch, double share, int pause) {
      Assert.Equal(pause, GpuStressEngine.PauseMilliseconds(dispatch, share));
    }

    [Fact]
    public void TheLoadShareIsKeptInRange() {
      using GpuStressEngine engine = new GpuStressEngine();
      Assert.Equal(1, engine.LoadShare);
      engine.LoadShare = 0.05;
      Assert.Equal(0.2, engine.LoadShare);
      engine.LoadShare = double.NaN;
      Assert.Equal(1, engine.LoadShare);
      engine.LoadShare = 0.7;
      Assert.Equal(0.7, engine.LoadShare, 6);
    }
  }
}
