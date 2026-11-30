/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Linq;
using OpenHardwareMonitor.Hardware;
using Xunit;
using Xunit.Abstractions;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// A simulated PC for the curve tuner: a first-order thermal model
  /// (C·dT/dt = P − (T − T_ambient) / R) whose cooler resistance falls with
  /// airflow (R = R0 + k / airflow), a fan with spin-up lag, a load whose
  /// power wanders, and noisy sensors.
  /// </summary>
  internal sealed class SimulatedThermalPc : IFanTunerRig {

    private readonly Random random;
    private double powerDrift = 1;

    public SimulatedThermalPc(double r0, double k, double capacity, double loadWatts, int seed = 7,
      double temperatureNoise = 0.5, double powerWander = 0.01, SimulatedFan? fan = null) {
      R0 = r0;
      K = k;
      Capacity = capacity;
      LoadWatts = loadWatts;
      TemperatureNoise = temperatureNoise;
      PowerWander = powerWander;
      random = new Random(seed);
      Fan = fan ?? new SimulatedFan("tuned", 22, 28, 1800, 1.0, 0.02f, seed) { AutomaticDuty = 60 };
      Temperature = Ambient + IdleWatts * Resistance(Airflow(Fan.EffectiveDuty));
    }

    public double Ambient { get; set; } = 25;
    public double R0 { get; }
    public double K { get; }
    public double Capacity { get; }
    public double IdleWatts { get; set; } = 15;
    public double LoadWatts { get; set; }
    public double TemperatureNoise { get; }
    public double PowerWander { get; }
    public bool LoadOn { get; set; }
    public bool SourceMissing { get; set; }
    /// <summary>The processor safety reading stops while the tuned temperature still reports.</summary>
    public bool CpuMissing { get; set; }
    /// <summary>The graphics card safety reading (null: none).</summary>
    public float? GpuReading { get; set; }
    /// <summary>
    /// A graphics card fan: the tuned temperature is the card's core, which
    /// is also its safety reading, and the hot spot runs this much hotter.
    /// </summary>
    public double? HotSpotAbove { get; set; }
    /// <summary>The processor safety reading while a graphics card is tuned (null: none).</summary>
    public float? CpuReading { get; set; }
    public SimulatedFan Fan { get; }
    public double Temperature { get; private set; }
    public double Now { get; private set; } = 5000;
    public double Power { get; private set; }
    public double HottestSeen { get; private set; }

    public double NowSeconds {
      get { return Now; }
    }

    /// <summary>The simulated fan's airflow as a share of full duty's (its speed curve).</summary>
    public static double Airflow(double duty) {
      return 0.25 + 0.75 * Math.Clamp(duty, 0, 100) / 100;
    }

    private double Resistance(double airflow) {
      return R0 + K / Math.Max(0.05, airflow);
    }

    /// <summary>The true settled temperature at a duty under the load.</summary>
    public double TrueSteady(double duty) {
      return Ambient + LoadWatts * Resistance(Airflow(duty));
    }

    /// <summary>The lowest whole duty whose true settled temperature is at or below <paramref name="temperature"/>.</summary>
    public float TrueRequiredDuty(double temperature, float floor) {
      for (float d = floor; d <= 100; d += 0.5f)
        if (TrueSteady(d) <= temperature)
          return d;
      return 100;
    }

    /// <summary>Where a curve truly settles under the load.</summary>
    public double TrueEquilibrium(Func<float, float> curve) {
      for (double t = 20; t < 150; t += 0.05) {
        if (TrueSteady(curve((float)t)) <= t)
          return t;
      }
      return double.PositiveInfinity;
    }

    public void Advance(double seconds) {
      const double dt = 0.25;
      for (double done = 0; done < seconds - 1e-9; done += dt) {
        powerDrift += (1 - powerDrift) * 0.01 + PowerWander * 0.3 * (random.NextDouble() * 2 - 1);
        powerDrift = Math.Clamp(powerDrift, 1 - 3 * PowerWander, 1 + 3 * PowerWander);
        Power = LoadOn ? LoadWatts * powerDrift : IdleWatts;
        double airflow = Fan.Rpm / Fan.MaxRpm;
        double r = Resistance(airflow);
        Temperature += dt * (Power - (Temperature - Ambient) / r) / Capacity;
        Fan.Advance(dt);
        HottestSeen = Math.Max(HottestSeen, Temperature);
      }
      Now += seconds;
    }

    public FanTunerSample Read() {
      Fan.ClearReading();
      float? t = SourceMissing ? null : (float)(Temperature + TemperatureNoise * (random.NextDouble() * 2 - 1));
      if (HotSpotAbove.HasValue)
        return new FanTunerSample(t, CpuReading, t, t + (float)HotSpotAbove.Value, Fan.Reading(),
          (float)(Power * (1 + 0.01 * (random.NextDouble() - 0.5))), Fan.EffectiveDuty);
      return new FanTunerSample(t, CpuMissing ? null : t, GpuReading, null, Fan.Reading(), (float)(Power * (1 + 0.01 * (random.NextDouble() - 0.5))),
        Fan.EffectiveDuty);
    }
  }

  internal sealed class FakeTunerLoad : IFanTunerLoad {
    private readonly SimulatedThermalPc pc;

    public FakeTunerLoad(SimulatedThermalPc pc) {
      this.pc = pc;
    }

    public bool FailToStart { get; set; }
    public int Starts { get; private set; }
    public int Stops { get; private set; }
    public string Description { get { return "Simulated load"; } }
    public bool IsRunning { get { return pc.LoadOn; } }
    public string? StopReason { get; set; }

    public bool Start(out string? problem) {
      problem = FailToStart ? "busy" : null;
      if (FailToStart)
        return false;
      Starts++;
      pc.LoadOn = true;
      return true;
    }

    public void Stop() {
      Stops++;
      pc.LoadOn = false;
    }

    /// <summary>The load ends by itself (its own safety stop).</summary>
    public void Die(string reason) {
      StopReason = reason;
      pc.LoadOn = false;
    }
  }

  public class FanCurveTunerTests {

    private readonly ITestOutputHelper output;

    public FanCurveTunerTests(ITestOutputHelper output) {
      this.output = output;
    }

    private static readonly FanCalibration Calibration = new FanCalibration(22, 30, true);

    private static FanCurveTuner Tuner(SimulatedThermalPc pc, FakeTunerLoad? load, FanTunerOptions? options = null,
      FanCurve? current = null, FanCalibration? calibration = null) {
      return new FanCurveTuner(pc, "/sim/control/tuned", "Processor fan", pc.Fan, "/sim/temperature/0",
        calibration ?? Calibration, current, load, options ?? new FanTunerOptions());
    }

    /// <summary>Runs until the tuner ends; returns every duty it wrote while running.</summary>
    private static List<float> Run(SimulatedThermalPc pc, FanCurveTuner tuner, Action<double>? during = null,
      double limit = 4000) {
      // The PC idles first, as before a real run.
      if (!pc.LoadOn)
        pc.Advance(300);
      int writes = pc.Fan.Writes.Count;
      List<float> written = new List<float>();
      double start = pc.Now;
      while (tuner.IsRunning && pc.Now - start < limit) {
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
          " rpm " + o.Rpm?.ToString("0") + " steady " + o.SteadyTemperature.ToString("0.0") +
          (o.Settled ? " settled" : " fitted") + " after " + o.Seconds.ToString("0") + " s");
      if (result.Plan != null)
        foreach (FanCurvePoint p in result.Plan.Curve.Points)
          output.WriteLine("  point " + p.Temperature.ToString("0.0") + " °C -> " + p.Duty.ToString("0") + " %");
    }

    /// <summary>The checks every converged run must pass on the true plant.</summary>
    private void AssertConverged(SimulatedThermalPc pc, FanCurveTuner tuner, List<float> written, float target,
      double slack = 6, float maxMargin = 4, double lowerSlack = 4) {
      FanTunerResult result = tuner.Result!;
      Report(result);
      Assert.Equal(FanTunerOutcome.Completed, result.Outcome);
      FanCurvePlan plan = result.Plan!;
      Assert.True(plan.TargetReachable);
      Assert.InRange(result.Seconds, 8 * 60, 21 * 60);   // a 10–20 minute run (with the idle start)

      // The proposed curve truly holds the target on the real plant ...
      FanCurveSource tuned = plan.Curve.Sources[0];
      double equilibrium = pc.TrueEquilibrium(t => tuned.Evaluate(t));
      Assert.True(equilibrium <= target + 0.5, "settles at " + equilibrium.ToString("0.0") + " °C");
      // ... and is close to the quietest that does with the margin it kept,
      // and that margin stays small.
      float floor = tuner.FloorDuty;
      float quietest = pc.TrueRequiredDuty(target - plan.Margin, floor);
      output.WriteLine("required " + plan.RequiredDuty.ToString("0") + " %, true quietest at " +
        (target - plan.Margin).ToString("0") + " °C " + quietest.ToString("0.0") + " % (at the target " +
        pc.TrueRequiredDuty(target, floor).ToString("0.0") + " %), margin " + plan.Margin.ToString("0") +
        ", equilibrium " + equilibrium.ToString("0.0") + " °C, predicted " + plan.After.Temperature.ToString("0.0") +
        ", model " + result.Model!.Name + ", rms " + result.Model.RmsError.ToString("0.00"));
      Assert.InRange(plan.Margin, 2, maxMargin);
      Assert.InRange(plan.RequiredDuty, Math.Max(pc.TrueRequiredDuty(target, floor) - 1, quietest - lowerSlack),
        quietest + slack);

      // Never below the measured start duty.
      Assert.All(written, d => Assert.True(d >= floor - 0.01f, "wrote " + d));
      Assert.All(plan.Curve.Sources[0].Points, p => Assert.True(p.Duty >= floor - 0.01f));
      // The fan is back on its previous (automatic) setting.
      Assert.Equal(ControlMode.Default, pc.Fan.ControlMode);
    }

    [Fact]
    public void ConvergesOnASmallStockCooler() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      FakeTunerLoad load = new FakeTunerLoad(pc);
      FanCurveTuner tuner = Tuner(pc, load);
      List<float> written = Run(pc, tuner);
      AssertConverged(pc, tuner, written, 80);
      Assert.Equal(1, load.Starts);
      Assert.False(pc.LoadOn, "the load is stopped");
      Assert.NotNull(tuner.Result!.Before);
      Assert.True(tuner.Result.Before!.Measured);
    }

    [Fact]
    public void ABigTowerCoolerGetsTheFloorDuty() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.15, 0.10, 300, 100);
      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc));
      List<float> written = Run(pc, tuner);
      AssertConverged(pc, tuner, written, 80);
      Assert.Equal(tuner.FloorDuty, tuner.Result!.Plan!.RequiredDuty, 0);
    }

    [Fact]
    public void ASlowLiquidCoolerConvergesFromUnsettledSteps() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.12, 0.12, 900, 150);
      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc), new FanTunerOptions { TargetTemperature = 70 });
      List<float> written = Run(pc, tuner);
      AssertConverged(pc, tuner, written, 70, 8);
      Assert.Contains(tuner.Result!.Observations, o => !o.Settled);
    }

    [Fact]
    public void ConvergesUnderTheUsersNoisyLoad() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100, seed: 11,
        temperatureNoise: 1.2, powerWander: 0.08) { LoadOn = true };
      pc.Advance(400);   // the user's game has been running for a while
      FanCurveTuner tuner = Tuner(pc, null);
      List<float> written = Run(pc, tuner);
      AssertConverged(pc, tuner, written, 80, 8, 8, 15);
      Assert.Equal("Your own load", tuner.Result!.LoadDescription);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ConvergesForDifferentNoiseSeeds(int seed) {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.22, 0.16, 200, 120, seed: seed, temperatureNoise: 0.8);
      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc), new FanTunerOptions { TargetTemperature = 78 });
      AssertConverged(pc, tuner, Run(pc, tuner), 78);
    }

    [Fact]
    public void AnUnreachableTargetIsSaidAndGetsFullSpeedEarly() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);   // 70 °C at full speed
      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc), new FanTunerOptions { TargetTemperature = 60 });
      Run(pc, tuner);
      FanTunerResult result = tuner.Result!;
      Report(result);
      Assert.Equal(FanTunerOutcome.Completed, result.Outcome);
      Assert.False(result.Plan!.TargetReachable);
      Assert.Equal(2, result.Observations.Count(o => !o.IsBaseline));   // stopped descending
      Assert.Equal(100f, result.Plan.Curve.Evaluate(55));
      Assert.Contains(result.Plan.Notes, n => n.Contains("full speed"));
    }

    [Fact]
    public void KeepsTheOtherSourcesOfTheCurrentCurveAndPredictsIt() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      FanCurve current = new FanCurve(new[] {
        new FanCurveSource("/sim/temperature/0", new[] { new FanCurvePoint(40, 40), new FanCurvePoint(80, 100) }),
        new FanCurveSource("/sim/gpu/temperature/0", new[] { new FanCurvePoint(50, 30), new FanCurvePoint(85, 100) })
      }, 2, FanCurveCombine.Max, 0, 0, 12);
      pc.Fan.SetSoftware(70);
      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc), null, current);
      // Without a controller the "curve" is the fixed 70 % the fan had; enough to see the result's shape.
      Run(pc, tuner);
      FanTunerResult result = tuner.Result!;
      Assert.Equal(FanTunerOutcome.Completed, result.Outcome);
      FanCurve proposed = result.Plan!.Curve;
      Assert.Equal(2, proposed.Sources.Count);
      Assert.Equal("/sim/gpu/temperature/0", proposed.Sources[1].Identifier);
      Assert.Equal(12f, proposed.RampDownSeconds);
      Assert.Equal(2f, proposed.Hysteresis);
      Assert.Equal("Your curve", result.Before!.Label);
      Assert.NotNull(result.BeforePredicted);
      Assert.Equal(70f, pc.Fan.SoftwareValue);   // back as it was
    }

    // ---- safety ------------------------------------------------------------------------

    [Fact]
    public void RequiresTheFansCalibration() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      Assert.Throws<ArgumentNullException>(() => new FanCurveTuner(pc, "/sim/control/tuned", "Fan", pc.Fan,
        "/sim/temperature/0", null!, null, null));
    }

    [Fact]
    public void StepsNeverGoBelowTheMeasuredStartDuty() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.15, 0.10, 300, 100);
      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc), new FanTunerOptions {
        StepDuties = new float[] { 100, 50, 25, 10, 0 }
      }, null, new FanCalibration(30, 41, true));
      Assert.Equal(41f, tuner.FloorDuty);
      Assert.Equal(new float[] { 100, 50, 41 }, tuner.StepDuties);
      List<float> written = Run(pc, tuner);
      Assert.All(written, d => Assert.True(d >= 41, "wrote " + d));
      Assert.True(pc.Fan.LongestSoftwareStallSeconds == 0);
    }

    [Fact]
    public void StopsWhenATemperatureLimitNears() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      FakeTunerLoad load = new FakeTunerLoad(pc);
      // Limit 88 °C: the run must stop by 83 °C, before the 42 % step settles at 85 °C.
      FanCurveTuner tuner = Tuner(pc, load, new FanTunerOptions { CpuLimit = 88, StopAboveTarget = 20, AbortAboveTarget = 30 });
      List<float> written = Run(pc, tuner);
      FanTunerResult result = tuner.Result!;
      Report(result);
      Assert.Equal(FanTunerOutcome.SafetyStop, result.Outcome);
      Assert.Contains("near its 88 °C limit", result.Message);
      Assert.Null(result.Plan);
      Assert.False(pc.LoadOn);
      Assert.Equal(1, load.Stops);
      Assert.Equal(ControlMode.Default, pc.Fan.ControlMode);   // automatic again
      Assert.True(pc.HottestSeen < 85, "hottest " + pc.HottestSeen.ToString("0.0"));
      Assert.All(written, d => Assert.True(d >= tuner.FloorDuty));
    }

    [Fact]
    public void StopsInTheBaselineWhenTheUsersSettingRunsHot() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 250);   // 250 W: far too much
      FakeTunerLoad load = new FakeTunerLoad(pc);
      FanCurveTuner tuner = Tuner(pc, load);
      Run(pc, tuner);
      Assert.Equal(FanTunerOutcome.SafetyStop, tuner.Result!.Outcome);
      Assert.Empty(pc.Fan.Writes);    // the fan was never touched
      Assert.False(pc.LoadOn);
      Assert.True(pc.HottestSeen < 95);
    }

    [Fact]
    public void DoesNotStartWhenAlreadyHot() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100) { IdleWatts = 140 };
      FakeTunerLoad load = new FakeTunerLoad(pc);
      FanCurveTuner tuner = Tuner(pc, load);
      Run(pc, tuner);
      Assert.Equal(FanTunerOutcome.SafetyStop, tuner.Result!.Outcome);
      Assert.StartsWith("Not started", tuner.Result.Message);
      Assert.Equal(0, load.Starts);
      Assert.Empty(pc.Fan.Writes);
    }

    [Fact]
    public void StopsWhenTheTemperatureCannotBeRead() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc));
      Run(pc, tuner, t => pc.SourceMissing = t > 200);
      Assert.Equal(FanTunerOutcome.SafetyStop, tuner.Result!.Outcome);
      Assert.Contains("could no longer be read", tuner.Result.Message);
      Assert.False(pc.LoadOn);
      Assert.Equal(ControlMode.Default, pc.Fan.ControlMode);
    }

    [Fact]
    public void StopsWhenAGraphicsCardSafetyTemperatureStopsReporting() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100) { GpuReading = 55 };
      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc));
      double stoppedAt = double.NaN;
      Run(pc, tuner, t => {
        if (t > 200)
          pc.GpuReading = null;
        if (!tuner.IsRunning && double.IsNaN(stoppedAt))
          stoppedAt = t;
      });
      Assert.Equal(FanTunerOutcome.SafetyStop, tuner.Result!.Outcome);
      Assert.Contains("graphics card temperature could no longer be read", tuner.Result.Message);
      Assert.InRange(stoppedAt, 205, 208);   // missing for 5 s
      Assert.False(pc.LoadOn);
      Assert.Equal(ControlMode.Default, pc.Fan.ControlMode);
    }

    [Fact]
    public void StopsWhenTheProcessorSafetyTemperatureStopsReporting() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc));
      Run(pc, tuner, t => pc.CpuMissing = t > 200);
      Assert.Equal(FanTunerOutcome.SafetyStop, tuner.Result!.Outcome);
      Assert.Contains("processor temperature could no longer be read", tuner.Result.Message);
      Assert.Equal(ControlMode.Default, pc.Fan.ControlMode);
    }

    [Fact]
    public void ASafetyTemperatureThatNeverReportedDoesNotStopTheRun() {
      // No graphics card reading at all (GpuReading null throughout): a gap only counts after a reading.
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc));
      Run(pc, tuner);
      Assert.Equal(FanTunerOutcome.Completed, tuner.Result!.Outcome);
    }

    [Fact]
    public void StopsWhenTheFanStops() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc));
      Run(pc, tuner, _ => {
        if (tuner.Progress.Phase == FanTunerPhase.Stepping && tuner.Progress.StepIndex == 1)
          pc.Fan.Seized = true;
      });
      Assert.Equal(FanTunerOutcome.SafetyStop, tuner.Result!.Outcome);
      Assert.Contains("fan stopped", tuner.Result.Message);
      Assert.False(pc.LoadOn);
    }

    [Fact]
    public void StopsWhenTheLoadEndsByItself() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      FakeTunerLoad load = new FakeTunerLoad(pc);
      FanCurveTuner tuner = Tuner(pc, load);
      Run(pc, tuner, t => {
        if (t > 300 && pc.LoadOn)
          load.Die("the processor reached 101 °C");
      });
      Assert.Equal(FanTunerOutcome.SafetyStop, tuner.Result!.Outcome);
      Assert.Contains("101 °C", tuner.Result.Message);
      Assert.Equal(ControlMode.Default, pc.Fan.ControlMode);
    }

    [Fact]
    public void ALoadThatCannotStartChangesNothing() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      FakeTunerLoad load = new FakeTunerLoad(pc) { FailToStart = true };
      FanCurveTuner tuner = Tuner(pc, load);
      Run(pc, tuner);
      Assert.Equal(FanTunerOutcome.Failed, tuner.Result!.Outcome);
      Assert.Empty(pc.Fan.Writes);
    }

    [Fact]
    public void CancelGivesTheFanItsFixedSpeedBack() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      pc.Fan.SetSoftware(45);
      FakeTunerLoad load = new FakeTunerLoad(pc);
      FanCurveTuner tuner = Tuner(pc, load);
      Run(pc, tuner, _ => {
        if (tuner.Progress.Phase == FanTunerPhase.Stepping && tuner.Progress.StepIndex == 2)
          tuner.Cancel();
      });
      Assert.Equal(FanTunerOutcome.Cancelled, tuner.Result!.Outcome);
      Assert.Equal(ControlMode.Software, pc.Fan.ControlMode);
      Assert.Equal(45f, pc.Fan.SoftwareValue);
      Assert.False(pc.LoadOn);
      Assert.Equal(1, load.Stops);
    }

    [Fact]
    public void SomethingElseChangingTheFanStopsTheRunAndIsLeftAlone() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc));
      bool changed = false;
      Run(pc, tuner, _ => {
        if (!changed && tuner.Progress.Phase == FanTunerPhase.Stepping) {
          changed = true;
          pc.Fan.SetSoftware(77);
        }
      });
      Assert.Equal(FanTunerOutcome.Interrupted, tuner.Result!.Outcome);
      Assert.Equal(77f, pc.Fan.SoftwareValue);
      Assert.False(pc.LoadOn);
    }

    [Fact]
    public void TheTimeBudgetEndsARun() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc), new FanTunerOptions { MaxSeconds = 200 });
      Run(pc, tuner);
      Assert.Equal(FanTunerOutcome.TimedOut, tuner.Result!.Outcome);
      Assert.False(pc.LoadOn);
      Assert.Equal(ControlMode.Default, pc.Fan.ControlMode);
    }

    [Fact]
    public void ReleaseStopsAndHandsBack() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc));
      Run(pc, tuner, _ => {
        if (tuner.Progress.Phase == FanTunerPhase.Stepping)
          tuner.Release();
      });
      Assert.Equal(FanTunerOutcome.ApplicationExit, tuner.Result!.Outcome);
      Assert.Equal(ControlMode.Default, pc.Fan.ControlMode);
      Assert.False(pc.LoadOn);
    }

    [Fact]
    public void ProgressIsASnapshotWithTheChart() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc));
      FanTunerProgress? mid = null;
      Run(pc, tuner, t => {
        if (mid == null && tuner.Progress.Phase == FanTunerPhase.Stepping && tuner.Progress.StepIndex == 1)
          mid = tuner.Progress;
      });
      Assert.NotNull(mid);
      Assert.True(mid!.IsRunning);
      Assert.Equal(78f, mid.Duty);
      Assert.True(mid.SeriesCount > 100);
      Assert.Equal(2, mid.Observations.Count);   // baseline and the full-speed step
      int count = mid.SeriesCount;
      Assert.True(tuner.Progress.SeriesCount > count, "later snapshots grow; this one does not");
      Assert.Equal(count, mid.SeriesCount);
      Assert.False(tuner.Progress.IsRunning);
      Assert.NotNull(tuner.Progress.Result);
    }

    // ---- the model and planner on their own ---------------------------------------------

    [Fact]
    public void FirstOrderFitFindsWhereAStepIsHeading() {
      List<double> t = new List<double>();
      List<double> y = new List<double>();
      Random random = new Random(3);
      for (int i = 0; i < 90; i++) {
        t.Add(1000 + i);
        y.Add(80 + (60 - 80) * Math.Exp(-i / 70.0) + 0.4 * (random.NextDouble() * 2 - 1));
      }
      FirstOrderFit.Result fit = FirstOrderFit.Fit(t, y)!.Value;
      Assert.InRange(fit.Steady, 77.5, 82.5);
      Assert.InRange(fit.Tau, 45, 110);
      Assert.Null(FirstOrderFit.Fit(new double[] { 1, 2 }, new double[] { 3, 4 }));
    }

    [Fact]
    public void ResistanceModelRecoversThePlant() {
      // T = 50 + 20 / airflow
      List<ThermalObservation> data = new List<ThermalObservation>();
      foreach (float d in new float[] { 100, 80, 60, 40 }) {
        double a = SimulatedThermalPc.Airflow(d);
        data.Add(new ThermalObservation(d, (float)(1800 * a), (float)(50 + 20 / a), 100, true, 90, 0));
      }
      FanAirflowMap map = new FanAirflowMap(data.Select(o => (o.Duty, o.Rpm)));
      Assert.True(map.HasSpeed);
      ResistanceThermalModel model = new ResistanceThermalModel();
      Assert.True(model.Fit(data, o => map.AirflowForRpm(o.Rpm!.Value), out string? problem));
      Assert.Null(problem);
      Assert.InRange(model.RmsError, 0, 0.01);
      Assert.Equal(70, model.PredictSteady(1, null), 1);
      Assert.Equal(0.2, model.FanResistance(1)!.Value, 3);
      // Twice the power doubles the fan-dependent part.
      Assert.Equal(90, model.PredictSteady(1, 200), 1);
    }

    [Fact]
    public void ModelRefusesTooLittleOrFlatData() {
      ResistanceThermalModel model = new ResistanceThermalModel();
      ThermalObservation one = new ThermalObservation(100, 1800, 70, null, true, 90, 70);
      Assert.False(model.Fit(new[] { one }, _ => 1, out string? problem));
      Assert.NotNull(problem);
      Assert.False(model.Fit(new[] { one, one }, _ => 1, out problem));
      // Hotter with more air: flat, said so.
      ThermalObservation odd = new ThermalObservation(50, 900, 65, null, true, 90, 65);
      Assert.True(model.Fit(new[] { one, odd }, o => o.Duty / 100.0, out problem));
      Assert.NotNull(problem);
      Assert.Equal(67.5, model.PredictSteady(0.3, null), 3);
    }

    [Fact]
    public void AirflowMapWithoutSpeedUsesTheDuty() {
      FanAirflowMap map = new FanAirflowMap(new (float, float?)[] { (100, null), (50, null) });
      Assert.False(map.HasSpeed);
      Assert.Equal(0.5, map.AirflowAt(50), 3);
      Assert.Null(map.RpmAt(50));
      Assert.Equal(FanAirflowMap.MinimumAirflow, map.AirflowAt(0), 3);
    }

    [Fact]
    public void PlannerKeepsTheMarginAndTheFloor() {
      List<ThermalObservation> data = new List<ThermalObservation>();
      foreach (float d in new float[] { 100, 70, 40 }) {
        double a = SimulatedThermalPc.Airflow(d);
        data.Add(new ThermalObservation(d, (float)(1800 * a), (float)(50 + 20 / a), null, true, 90, 0));
      }
      FanAirflowMap map = new FanAirflowMap(data.Select(o => (o.Duty, o.Rpm)));
      ResistanceThermalModel model = new ResistanceThermalModel();
      Assert.True(model.Fit(data, o => map.AirflowForRpm(o.Rpm!.Value), out _));
      FanCurvePlan plan = FanCurvePlanner.Plan(model, map, "/sim/t", 80, 2, 30, 100, 35, null, null);
      // 50 + 20 / a <= 78  =>  a >= 0.714  =>  duty >= 61.9
      Assert.Equal(62f, plan.RequiredDuty, 0);
      Assert.Equal(2f, plan.Margin);
      Assert.True(plan.After.Temperature <= 78.05f);
      Assert.Equal(30f, plan.Curve.Points[0].Duty);
      Assert.Equal(40f, plan.Curve.Points[0].Temperature);   // idle + 5
      Assert.Equal(100f, plan.Curve.Points[plan.Curve.Points.Count - 1].Duty);
      Assert.True(plan.Curve.IsSimple);
    }

    // ---- with the controller -------------------------------------------------------------

    [Fact]
    public void TheControllerHoldsCurvesOffTheTunedFanAndResumesThem() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      FanTestComputer computer = new FanTestComputer();
      SafetySensor temperature = new SafetySensor("/sim/temperature/0", SensorType.Temperature, null) { Value = 40 };
      SafetySensor control = new SafetySensor("/sim/control/tuned", SensorType.Control,
        new FakeRestorableHardware(HardwareType.SuperIO), pc.Fan);
      computer.Sensors.Add(temperature);
      computer.Sensors.Add(control);
      FanCurveController controller = new FanCurveController(computer, new FanTestSettings());
      FanCurve curve = new FanCurve("/sim/temperature/0", new[] { new FanCurvePoint(30, 35), new FanCurvePoint(90, 100) }, 0);
      controller.SetCurve(control, curve);
      controller.Update();
      float curveDuty = pc.Fan.SoftwareValue;

      FanCurveTuner tuner = Tuner(pc, new FakeTunerLoad(pc), null, curve);
      controller.StartCurveTuner(tuner);
      Assert.Throws<InvalidOperationException>(() => controller.StartCurveTuner(Tuner(pc, null)));
      Assert.Throws<InvalidOperationException>(() => controller.StartTuning(
        new FanTuningSession(new SimulatedRig(), Array.Empty<FanTuningTarget>())));

      bool sawStep = false;
      for (int i = 0; i < 3000 && tuner.IsRunning; i++) {
        pc.Advance(1);
        temperature.Value = (float)pc.Temperature;
        controller.Update();
        if (tuner.Progress.Phase == FanTunerPhase.Stepping && tuner.IsRunning) {
          sawStep = true;
          Assert.Equal(tuner.Progress.Duty!.Value, pc.Fan.SoftwareValue);   // the curve keeps off
        }
      }
      Assert.True(sawStep);
      Assert.Equal(FanTunerOutcome.Completed, tuner.Result!.Outcome);
      temperature.Value = 40;
      controller.Update();
      Assert.Equal(curveDuty, pc.Fan.SoftwareValue, 0);   // the curve drives it again
      Assert.Same(tuner, controller.CurveTuner);
    }

    [Fact]
    public void ReleasingTheControllerStopsTheTuner() {
      SimulatedThermalPc pc = new SimulatedThermalPc(0.25, 0.20, 150, 100);
      FanTestComputer computer = new FanTestComputer();
      FanCurveController controller = new FanCurveController(computer, new FanTestSettings());
      FakeTunerLoad load = new FakeTunerLoad(pc);
      FanCurveTuner tuner = Tuner(pc, load);
      controller.StartCurveTuner(tuner);
      for (int i = 0; i < 400; i++) {
        pc.Advance(1);
        controller.Update();
      }
      Assert.True(tuner.IsRunning);
      controller.Release();
      Assert.False(tuner.IsRunning);
      Assert.Equal(FanTunerOutcome.ApplicationExit, tuner.Result!.Outcome);
      Assert.False(pc.LoadOn);
      Assert.Equal(ControlMode.Default, pc.Fan.ControlMode);
    }

    // ---- apply and revert ----------------------------------------------------------------

    private static (FanCurveController, SafetySensor, SimulatedFan, FanTestSettings) Store() {
      SimulatedFan fan = new SimulatedFan("s", 22, 38);
      FanTestComputer computer = new FanTestComputer();
      SafetySensor control = new SafetySensor("/sim/control/s", SensorType.Control,
        new FakeRestorableHardware(HardwareType.SuperIO), fan);
      computer.Sensors.Add(control);
      FanTestSettings settings = new FanTestSettings();
      return (new FanCurveController(computer, settings), control, fan, settings);
    }

    private static readonly FanCurve Tuned = new FanCurve("/sim/t/0",
      new[] { new FanCurvePoint(40, 30), new FanCurvePoint(78, 62), new FanCurvePoint(90, 100) });

    [Fact]
    public void ApplyThenRevertRestoresThePreviousCurve() {
      var (curves, control, _, settings) = Store();
      FanCurve old = new FanCurve("/sim/t/0", new[] { new FanCurvePoint(30, 50), new FanCurvePoint(80, 100) });
      curves.SetCurve(control, old);
      FanTunerStore store = new FanTunerStore(settings);
      Assert.False(store.CanRevert("/sim/control/s"));
      store.Apply(curves, control, Tuned);
      Assert.Equal(Tuned.Serialize(), curves.GetCurve(control)!.Serialize());
      Assert.True(store.CanRevert("/sim/control/s"));
      // Applying again keeps the original.
      store.Apply(curves, control, Tuned);
      Assert.True(store.Revert(curves, control));
      Assert.Equal(old.Serialize(), curves.GetCurve(control)!.Serialize());
      Assert.False(store.CanRevert("/sim/control/s"));
      Assert.False(store.Revert(curves, control));
    }

    [Fact]
    public void RevertRestoresAFixedSpeedOrAutomatic() {
      var (curves, control, fan, settings) = Store();
      FanTunerStore store = new FanTunerStore(settings);
      fan.SetSoftware(55);
      store.Apply(curves, control, Tuned);
      Assert.True(store.Revert(curves, control));
      Assert.Null(curves.GetCurve(control));
      Assert.Equal(55f, fan.SoftwareValue);

      fan.SetDefault();
      store.Apply(curves, control, Tuned);
      Assert.True(store.Revert(curves, control));
      Assert.Equal(ControlMode.Default, fan.ControlMode);
    }
  }
}
