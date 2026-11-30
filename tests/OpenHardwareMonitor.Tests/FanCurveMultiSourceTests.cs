/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using OpenHardwareMonitor.Hardware;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class FanCurveMultiSourceTests {

    private const string Cpu = "/intelcpu/0/temperature/0";
    private const string Gpu = "/nvidiagpu/0/temperature/0";
    private const string Vrm = "/lpc/nct6798d/0/temperature/2";

    private static FanCurveSource Source(string id, float offset = 0, float weight = 1,
      params (float t, float d)[] points) {
      return new FanCurveSource(id, Array.ConvertAll(points, p => new FanCurvePoint(p.t, p.d)), offset, weight);
    }

    private static FanCurve CpuGpu(FanCurveCombine combine = FanCurveCombine.Max, float dutyOffset = 0,
      float cpuWeight = 1, float gpuWeight = 1, float rampUp = 0, float rampDown = 0) {
      return new FanCurve(new[] {
        Source(Cpu, 0, cpuWeight, (40, 20), (80, 100)),
        Source(Gpu, 0, gpuWeight, (50, 30), (70, 90))
      }, 0, combine, dutyOffset, rampUp, rampDown);
    }

    // ---- combined math -----------------------------------------------------------------

    [Fact]
    public void MaxTakesTheHighestPerSourceDuty() {
      FanCurve curve = CpuGpu();
      // CPU 60 °C -> 60 %, GPU 65 °C -> 75 %.
      Assert.Equal(75f, curve.EvaluateCombined(new float?[] { 60, 65 }), 3);
      // CPU 80 °C -> 100 %, GPU 40 °C -> 30 %.
      Assert.Equal(100f, curve.EvaluateCombined(new float?[] { 80, 40 }), 3);
    }

    [Fact]
    public void AverageAndWeightedCombine() {
      Assert.Equal(67.5f, CpuGpu(FanCurveCombine.Average).EvaluateCombined(new float?[] { 60, 65 }), 3);
      // (60 * 3 + 75 * 1) / 4
      Assert.Equal(63.75f, CpuGpu(FanCurveCombine.Weighted, 0, 3, 1).EvaluateCombined(new float?[] { 60, 65 }), 3);
    }

    [Fact]
    public void OffsetsShiftTheReadingAndTheDuty() {
      FanCurve curve = new FanCurve(new[] { Source(Cpu, 10, 1, (40, 20), (80, 100)) }, 0, FanCurveCombine.Max, 5);
      // 50 °C reads as 60 °C -> 60 %, plus 5 %.
      Assert.Equal(65f, curve.EvaluateCombined(new float?[] { 50 }), 3);
      // Never above 100 %.
      Assert.Equal(100f, curve.EvaluateCombined(new float?[] { 75 }), 3);
      Assert.Equal(60f, curve.Evaluate(50), 3);
    }

    [Fact]
    public void ASourceWithoutAReadingIsLeftOutAndNoneFailsTowardsCooling() {
      FanCurve curve = CpuGpu(FanCurveCombine.Average);
      Assert.Equal(60f, curve.EvaluateCombined(new float?[] { 60, null }), 3);
      Assert.Equal(60f, curve.EvaluateCombined(new float?[] { 60, float.NaN }), 3);
      Assert.Equal(100f, curve.EvaluateCombined(new float?[] { null, null }), 3);
      Assert.Null(curve.CombineDuties(new float?[] { null, null }));
    }

    [Fact]
    public void RejectsDuplicateTooManyOrNoSources() {
      Assert.Throws<ArgumentException>(() => new FanCurve(new[] {
        Source(Cpu, 0, 1, (40, 20), (80, 100)), Source(Cpu, 0, 1, (40, 20), (80, 100)) }));
      Assert.Throws<ArgumentException>(() => new FanCurve(Array.Empty<FanCurveSource>()));
      List<FanCurveSource> nine = new List<FanCurveSource>();
      for (int i = 0; i < 9; i++)
        nine.Add(Source("/sim/temperature/" + i, 0, 1, (40, 20), (80, 100)));
      Assert.Throws<ArgumentException>(() => new FanCurve(nine));
      Assert.Throws<ArgumentOutOfRangeException>(() => Source(Cpu, 0, -1, (40, 20), (80, 100)));
    }

    [Fact]
    public void ClampsOptionsToSafeRanges() {
      FanCurve curve = new FanCurve(new[] { Source(Cpu, 99, 50, (40, 20), (80, 100)) }, 0,
        FanCurveCombine.Max, -80, 600, 9999);
      Assert.Equal(FanCurveSource.MaxOffset, curve.Sources[0].Offset);
      Assert.Equal(FanCurveSource.MaxWeight, curve.Sources[0].Weight);
      Assert.Equal(-FanCurve.MaxDutyOffset, curve.DutyOffset);
      Assert.Equal(FanCurve.MaxRampUpSeconds, curve.RampUpSeconds);
      Assert.Equal(FanCurve.MaxRampDownSeconds, curve.RampDownSeconds);
    }

    // ---- ramp rates --------------------------------------------------------------------

    [Fact]
    public void RampLimitsRiseAndFallSeparately() {
      // 0 -> 100 % takes 10 s up, 50 s down.
      FanCurve curve = CpuGpu(rampUp: 10, rampDown: 50);
      Assert.Equal(40f, curve.Ramp(30, 90, 1), 3);    // +10 %/s
      Assert.Equal(90f, curve.Ramp(30, 90, 10), 3);
      Assert.Equal(88f, curve.Ramp(90, 30, 1), 3);    // −2 %/s
      Assert.Equal(30f, curve.Ramp(30, 30, 1), 3);
      // No ramp: immediate.
      Assert.Equal(90f, CpuGpu().Ramp(30, 90, 0.5), 3);
    }

    [Fact]
    public void RuntimeRampsOverTime() {
      FanCurve curve = new FanCurve(new[] { Source(Cpu, 0, 1, (40, 20), (80, 100)) }, 0,
        FanCurveCombine.Max, 0, 20, 40);
      FanCurveRuntime runtime = new FanCurveRuntime();
      Assert.Equal(20f, runtime.Next(curve, new float?[] { 30 }, null, 0)!.Value, 3);   // first: at once
      Assert.Equal(25f, runtime.Next(curve, new float?[] { 80 }, null, 1)!.Value, 3);   // +5 %/s
      Assert.Equal(35f, runtime.Next(curve, new float?[] { 80 }, null, 3)!.Value, 3);
      Assert.Equal(100f, runtime.Next(curve, new float?[] { 80 }, null, 60)!.Value, 3);
      Assert.Equal(97.5f, runtime.Next(curve, new float?[] { 30 }, null, 61)!.Value, 3); // −2.5 %/s
      runtime.Reset();
      Assert.Equal(20f, runtime.Next(curve, new float?[] { 30 }, null, 62)!.Value, 3);  // reset: at once
    }

    [Fact]
    public void RuntimeKeepsHysteresisPerSource() {
      FanCurve curve = new FanCurve(new[] {
        Source(Cpu, 0, 1, (40, 20), (80, 100)), Source(Gpu, 0, 1, (40, 20), (80, 100)) }, 3);
      FanCurveRuntime runtime = new FanCurveRuntime();
      Assert.Equal(60f, runtime.Next(curve, new float?[] { 60, 50 }, null, 0)!.Value, 3);
      // CPU falls 2 °C: inside the hysteresis, still 60 %.
      Assert.Equal(60f, runtime.Next(curve, new float?[] { 58, 50 }, null, 1)!.Value, 3);
      // CPU falls 4 °C: 56 °C -> 52 %; the GPU's 50 °C -> 40 %.
      Assert.Equal(52f, runtime.Next(curve, new float?[] { 56, 50 }, null, 2)!.Value, 3);
    }

    [Fact]
    public void RuntimeKeepsAMissingSourcesLastDutyAsAFloorAndGivesNullWithNone() {
      FanCurve curve = CpuGpu();
      FanCurveRuntime runtime = new FanCurveRuntime();
      Assert.Equal(75f, runtime.Next(curve, new float?[] { 60, 65 }, null, 0)!.Value, 3);
      // The GPU (the hot one) misses a reading: its last duty holds.
      Assert.Equal(75f, runtime.Next(curve, new float?[] { 60, null }, new[] { false, false }, 1)!.Value, 3);
      // Dropped: still a floor, the fan is never lowered by a lost source.
      Assert.Equal(75f, runtime.Next(curve, new float?[] { 60, null }, new[] { false, true }, 2)!.Value, 3);
      // A floor, not a cap: the fan still rises with the sources that report.
      Assert.Equal(90f, runtime.Next(curve, new float?[] { 75, null }, new[] { false, true }, 3)!.Value, 3);
      Assert.Null(runtime.Next(curve, new float?[] { null, null }, new[] { true, true }, 4));
    }

    [Fact]
    public void TheFloorAlsoHoldsForAveragedCurvesAndAheadOfTheRampUp() {
      // Average of CPU 60 % and GPU 75 % is 67.5 %; the GPU lost leaves the CPU's 60 %, floored at 75 %.
      FanCurveRuntime average = new FanCurveRuntime();
      FanCurve averaged = CpuGpu(FanCurveCombine.Average);
      Assert.Equal(67.5f, average.Next(averaged, new float?[] { 60, 65 }, null, 0)!.Value, 3);
      Assert.Equal(75f, average.Next(averaged, new float?[] { 60, null }, new[] { false, true }, 1)!.Value, 3);
      // A slow ramp-up does not delay the floor.
      FanCurveRuntime ramped = new FanCurveRuntime();
      FanCurve slow = CpuGpu(FanCurveCombine.Average, rampUp: 30);
      Assert.Equal(67.5f, ramped.Next(slow, new float?[] { 60, 65 }, null, 0)!.Value, 3);
      Assert.Equal(75f, ramped.Next(slow, new float?[] { 60, null }, new[] { false, false }, 1)!.Value, 3);
    }

    // ---- settings text and backward compatibility -------------------------------------

    [Fact]
    public void ASimpleCurveSerializesExactlyAsBefore() {
      FanCurve curve = new FanCurve(Cpu, new[] { new FanCurvePoint(30, 30), new FanCurvePoint(70, 80) }, 3);
      Assert.Equal("source=" + Cpu + ";hysteresis=3;points=30:30,70:80", curve.Serialize());
      Assert.True(curve.IsSimple);
      Assert.False(curve.IsMultiSource);
    }

    [Theory]
    [InlineData("source=/intelcpu/0/temperature/22;hysteresis=2;points=30:20,60:45,80:80,90:100")]
    [InlineData("source=/intelcpu/0/temperature/22;hysteresis=3;points=30:25,65:50,85:100")]
    [InlineData("source=/amdcpu/0/temperature/0;hysteresis=2.5;points=35.5:22,72:65.25")]
    public void OldSingleSourceCurvesLoadUnchangedAndRoundTrip(string old) {
      Assert.True(FanCurve.TryParse(old, out FanCurve? curve));
      Assert.True(curve!.IsSimple);
      Assert.Single(curve.Sources);
      Assert.Equal(FanCurveCombine.Max, curve.Combine);
      Assert.Equal(0f, curve.RampUpSeconds);
      Assert.Equal(old, curve.Serialize());
    }

    [Theory]
    [InlineData("v0.12.0")]
    [InlineData("v0.17.0")]
    public void EveryCurveAndProfileInOldSettingsFilesLoadsUnchanged(string version) {
      string path = UpgradeTests.Fixture(version, "OpenHardwareMonitor.config");
      System.Xml.XmlDocument doc = new System.Xml.XmlDocument();
      doc.Load(path);
      int curves = 0;
      foreach (System.Xml.XmlElement add in doc.GetElementsByTagName("add")) {
        string key = add.GetAttribute("key"), value = add.GetAttribute("value");
        if (key.EndsWith("/curve", StringComparison.Ordinal)) {
          Assert.True(FanCurve.TryParse(value, out FanCurve? curve), key);
          Assert.True(curve!.IsSimple);
          Assert.Equal(value, curve.Serialize());
          curves++;
        } else if (key.Contains("/fanprofile/", StringComparison.Ordinal)) {
          Assert.True(FanProfileEntry.TryParse(value, out FanProfileEntry? entry), key);
          if (entry!.Curve != null)
            Assert.True(entry.Curve.IsSimple);
        }
      }
      Assert.True(curves > 0, "the fixture has curves");
    }

    [Fact]
    public void OldCurveWithoutHysteresisStillGetsTheDefault() {
      Assert.True(FanCurve.TryParse("source=" + Cpu + ";points=30:30,70:80", out FanCurve? curve));
      Assert.Equal(FanCurve.DefaultHysteresis, curve!.Hysteresis);
    }

    [Fact]
    public void MultiSourceCurveRoundTripsInAnyCulture() {
      CultureInfo previous = Thread.CurrentThread.CurrentCulture;
      try {
        Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
        FanCurve original = new FanCurve(new[] {
          Source(Cpu, -2.5f, 2, (40, 20), (80, 100)),
          Source(Gpu, 0, 1, (50, 30), (70, 90)),
          Source(Vrm, 5, 0.5f, (60, 25), (95, 100))
        }, 2.5f, FanCurveCombine.Weighted, 4, 3, 15);
        string text = original.Serialize();
        Assert.StartsWith("source=" + Cpu + ";hysteresis=2.5;points=40:20,80:100", text);
        Assert.DoesNotContain(",5", text.Replace("points", ""));
        Assert.True(FanCurve.TryParse(text, out FanCurve? parsed));
        Assert.Equal(text, parsed!.Serialize());
        Assert.Equal(3, parsed.Sources.Count);
        Assert.Equal(Vrm, parsed.Sources[2].Identifier);
        Assert.Equal(5f, parsed.Sources[2].Offset);
        Assert.Equal(0.5f, parsed.Sources[2].Weight);
        Assert.Equal(-2.5f, parsed.Sources[0].Offset);
        Assert.Equal(FanCurveCombine.Weighted, parsed.Combine);
        Assert.Equal(4f, parsed.DutyOffset);
        Assert.Equal(3f, parsed.RampUpSeconds);
        Assert.Equal(15f, parsed.RampDownSeconds);
      } finally {
        Thread.CurrentThread.CurrentCulture = previous;
      }
    }

    [Fact]
    public void AnOlderParserWouldFollowThePrimarySource() {
      // The keys of earlier versions come first and keep their meaning; the
      // new ones are keys earlier versions ignore.
      string text = CpuGpu(FanCurveCombine.Average, 5, rampUp: 4).Serialize();
      string[] parts = text.Split(';');
      Assert.StartsWith("source=" + Cpu, parts[0]);
      Assert.StartsWith("hysteresis=", parts[1]);
      Assert.StartsWith("points=40:20,80:100", parts[2]);
      foreach (string part in parts) {
        string key = part.Substring(0, part.IndexOf('='));
        Assert.True(key == "source" || key == "hysteresis" || key == "points" || key == "combine" ||
          key == "dutyOffset" || key == "rampUp" || key == "source2" || key == "points2", key);
      }
    }

    [Theory]
    [InlineData("source=/a/b/c;points=30:30,70:80;combine=loudest")]
    [InlineData("source=/a/b/c;points=30:30,70:80;rampUp=-1")]
    [InlineData("source=/a/b/c;points=30:30,70:80;offset=abc")]
    [InlineData("source=/a/b/c;points=30:30,70:80;source2=/a/b/c;points2=30:30,70:80")]
    [InlineData("source=/a/b/c;points=30:30,70:80;source2=/a/b/d;points2=30:30")]
    public void RejectsMalformedMultiSourceText(string text) {
      Assert.False(FanCurve.TryParse(text, out _));
    }

    [Fact]
    public void IgnoresUnknownKeysAndIncompleteExtraSources() {
      Assert.True(FanCurve.TryParse("source=/a/b/c;points=30:30,70:80;future=1;source3=/a/b/d", out FanCurve? curve));
      Assert.Single(curve!.Sources);
    }

    [Fact]
    public void ProfilesCarryMultiSourceCurves() {
      FanCurve curve = CpuGpu(FanCurveCombine.Max, 0, rampDown: 20);
      string text = new FanProfileEntry(FanMode.Curve, 40, curve).Serialize();
      Assert.True(FanProfileEntry.TryParse(text, out FanProfileEntry? entry));
      Assert.Equal(curve.Serialize(), entry!.Curve!.Serialize());
      Assert.Equal(40f, entry.FixedDuty);
    }
  }

  // ---- the controller with several sources ----------------------------------------------

  public class FanCurveMultiSourceControllerTests {

    private DateTime now = new DateTime(2026, 11, 30, 20, 0, 0, DateTimeKind.Utc);

    private sealed class Rig {
      public FanCurveController Controller = null!;
      public SimulatedFan Fan = null!;
      public SafetySensor Board = null!;
      public SafetySensor Drive = null!;
      public SafetySensor Control = null!;
      public List<FanSourceLostEventArgs> Lost = new List<FanSourceLostEventArgs>();
      public List<FanSourceLostEventArgs> Ignored = new List<FanSourceLostEventArgs>();
      public List<FanRunawayEventArgs> Hot = new List<FanRunawayEventArgs>();
    }

    private Rig Make(FanCurve? curve = null) {
      Rig rig = new Rig();
      rig.Fan = new SimulatedFan("a", 22, 38);
      FanTestComputer computer = new FanTestComputer();
      rig.Board = new SafetySensor("/sim/t/0", SensorType.Temperature, null) { Value = 50, Name = "Board" };
      rig.Drive = new SafetySensor("/sim/t/1", SensorType.Temperature, null) { Value = 40, Name = "Drive" };
      rig.Control = new SafetySensor("/sim/c/a", SensorType.Control,
        new FakeRestorableHardware(HardwareType.SuperIO), rig.Fan) { Name = "Case fan" };
      computer.Sensors.Add(rig.Board);
      computer.Sensors.Add(rig.Drive);
      computer.Sensors.Add(rig.Control);
      rig.Controller = new FanCurveController(computer, new FanTestSettings()) { Clock = () => now };
      rig.Controller.SetCurve(rig.Control, curve ?? new FanCurve(new[] {
        new FanCurveSource("/sim/t/0", new[] { new FanCurvePoint(30, 25), new FanCurvePoint(80, 75) }),
        new FanCurveSource("/sim/t/1", new[] { new FanCurvePoint(30, 25), new FanCurvePoint(60, 85) })
      }, 0));
      rig.Controller.SourceLost += (s, e) => rig.Lost.Add(e);
      rig.Controller.SourceIgnored += (s, e) => rig.Ignored.Add(e);
      rig.Controller.Overheated += (s, e) => rig.Hot.Add(e);
      return rig;
    }

    private void Tick(FanCurveController controller, int seconds) {
      for (int i = 0; i < seconds; i++) {
        controller.Update();
        now = now.AddSeconds(1);
      }
    }

    [Fact]
    public void TheFanFollowsTheHottestSource() {
      Rig rig = Make();
      Tick(rig.Controller, 2);
      // Board 50 °C -> 45 %, drive 40 °C -> 45 %.
      Assert.Equal(45f, rig.Fan.SoftwareValue, 0);
      rig.Drive.Value = 55;   // -> 75 %
      Tick(rig.Controller, 1);
      Assert.Equal(75f, rig.Fan.SoftwareValue, 0);
    }

    [Fact]
    public void ALostSourceIsLeftOutButItsLastDutyStaysAFloor() {
      Rig rig = Make();
      rig.Drive.Value = 45;   // -> 55 %
      Tick(rig.Controller, 2);
      Assert.Equal(55f, rig.Fan.SoftwareValue, 0);

      rig.Drive.Value = null;
      Tick(rig.Controller, 4);
      // Not dropped yet: the drive's last duty holds, the fan is not lowered by a gap.
      Assert.Equal(55f, rig.Fan.SoftwareValue, 0);
      Tick(rig.Controller, 2);
      // Dropped and announced, no fail-safe; the board alone asks 45 %, the floor keeps 55 %.
      FanSourceLostEventArgs notice = Assert.Single(rig.Ignored);
      Assert.Equal("Drive", notice.SourceName);
      Assert.False(notice.FullSpeed);
      Assert.Empty(rig.Lost);
      Assert.Equal(55f, rig.Fan.SoftwareValue, 0);

      Tick(rig.Controller, 60);
      Assert.Single(rig.Ignored);   // told once
      Assert.Equal(55f, rig.Fan.SoftwareValue, 0);   // a drive is not the processor: no full speed

      // The fan still rises with the board.
      rig.Board.Value = 70;   // -> 65 %
      Tick(rig.Controller, 1);
      Assert.Equal(65f, rig.Fan.SoftwareValue, 0);

      rig.Board.Value = 50;
      rig.Drive.Value = 35;   // back: 35 %; the board asks 45 %
      Tick(rig.Controller, 1);
      Assert.Equal(45f, rig.Fan.SoftwareValue, 0);
    }

    [Fact]
    public void AProcessorSourceMissingThirtySecondsSendsTheFanToFullSpeed() {
      Rig rig = new Rig();
      rig.Fan = new SimulatedFan("a", 22, 38);
      FanTestComputer computer = new FanTestComputer();
      SafetySensor cpu = new SafetySensor("/intelcpu/0/temperature/0", SensorType.Temperature, null) {
        Value = 50, Name = "CPU Package"
      };
      rig.Board = new SafetySensor("/lpc/t/0", SensorType.Temperature, null) { Value = 40, Name = "Board" };
      SafetySensor control = new SafetySensor("/sim/c/a", SensorType.Control,
        new FakeRestorableHardware(HardwareType.SuperIO), rig.Fan) { Name = "CPU fan" };
      computer.Sensors.Add(cpu);
      computer.Sensors.Add(rig.Board);
      computer.Sensors.Add(control);
      FanCurveController controller = new FanCurveController(computer, new FanTestSettings()) { Clock = () => now };
      controller.SetCurve(control, new FanCurve(new[] {
        new FanCurveSource("/lpc/t/0", new[] { new FanCurvePoint(30, 25), new FanCurvePoint(80, 75) }),
        new FanCurveSource("/intelcpu/0/temperature/0", new[] { new FanCurvePoint(30, 25), new FanCurvePoint(90, 85) })
      }, 0));
      List<FanSourceLostEventArgs> lost = new List<FanSourceLostEventArgs>();
      List<FanSourceLostEventArgs> back = new List<FanSourceLostEventArgs>();
      controller.SourceLost += (s, e) => lost.Add(e);
      controller.SourceRecovered += (s, e) => back.Add(e);

      Tick(controller, 2);
      Assert.Equal(45f, rig.Fan.SoftwareValue, 0);   // CPU 50 °C -> 45 %, board 40 °C -> 35 %
      cpu.Value = null;
      Tick(controller, 29);
      // Left out after 5 s, its 45 % kept as a floor; the board alone would ask 35 %.
      Assert.Equal(45f, rig.Fan.SoftwareValue, 0);
      Assert.Empty(lost);
      Tick(controller, 2);
      Assert.Equal(100f, rig.Fan.SoftwareValue);
      FanSourceLostEventArgs notice = Assert.Single(lost);
      Assert.True(notice.FullSpeed);
      Assert.Equal("/intelcpu/0/temperature/0", notice.SourceIdentifier);
      Tick(controller, 10);
      Assert.Equal(100f, rig.Fan.SoftwareValue);
      Assert.Single(lost);   // told once

      cpu.Value = 50;
      Tick(controller, 1);
      Assert.Equal(45f, rig.Fan.SoftwareValue, 0);
      Assert.Single(back);
    }

    [Fact]
    public void AllSourcesLostGoesToTheExistingFailSafe() {
      Rig rig = Make();
      Tick(rig.Controller, 2);
      rig.Drive.Value = null;
      Tick(rig.Controller, 7);
      Assert.Single(rig.Ignored);
      rig.Board.Value = null;
      Tick(rig.Controller, 5);
      Assert.True(rig.Fan.SoftwareValue < 100);
      Tick(rig.Controller, 1);
      Assert.Equal(100f, rig.Fan.SoftwareValue);
      FanSourceLostEventArgs lost = Assert.Single(rig.Lost);
      Assert.True(lost.FullSpeed);
      Assert.Equal("Board and Drive", lost.SourceName);

      rig.Board.Value = 50;
      Tick(rig.Controller, 1);
      Assert.Equal(45f, rig.Fan.SoftwareValue, 0);
    }

    [Fact]
    public void BothLostAtOnceFailsSafeAfterFiveSeconds() {
      Rig rig = Make();
      Tick(rig.Controller, 2);
      rig.Board.Value = null;
      rig.Drive.Value = float.NaN;
      Tick(rig.Controller, 5);
      Assert.True(rig.Fan.SoftwareValue < 100);
      Tick(rig.Controller, 1);
      Assert.Equal(100f, rig.Fan.SoftwareValue);
      Assert.Single(rig.Lost);
      Assert.Empty(rig.Ignored);
    }

    [Fact]
    public void RampLimitsHowFastTheControllerChangesTheFan() {
      Rig rig = Make(new FanCurve(new[] {
        new FanCurveSource("/sim/t/0", new[] { new FanCurvePoint(30, 25), new FanCurvePoint(80, 75) }),
        new FanCurveSource("/sim/t/1", new[] { new FanCurvePoint(30, 25), new FanCurvePoint(60, 85) })
      }, 0, FanCurveCombine.Max, 0, 20, 50));
      Tick(rig.Controller, 2);
      Assert.Equal(45f, rig.Fan.SoftwareValue, 0);
      rig.Drive.Value = 60;   // -> 85 %
      Tick(rig.Controller, 1);
      Assert.Equal(50f, rig.Fan.SoftwareValue, 0);   // +5 %/s
      Tick(rig.Controller, 3);
      Assert.Equal(65f, rig.Fan.SoftwareValue, 0);
      Tick(rig.Controller, 10);
      Assert.Equal(85f, rig.Fan.SoftwareValue, 0);
      rig.Drive.Value = 30;   // back to the board's 45 %
      Tick(rig.Controller, 1);
      Assert.Equal(83f, rig.Fan.SoftwareValue, 0);   // −2 %/s
    }

    [Fact]
    public void AnySourceRunningAwaySendsTheFanToFullSpeed() {
      Rig rig = new Rig();
      rig.Fan = new SimulatedFan("a", 22, 38);
      FanTestComputer computer = new FanTestComputer();
      SafetySensor board = new SafetySensor("/lpc/t/0", SensorType.Temperature, null) { Value = 40, Name = "Board" };
      SafetySensor gpu = new SafetySensor("/nvidiagpu/0/temperature/0", SensorType.Temperature, null) {
        Value = 60, Name = "GPU Core"
      };
      SafetySensor control = new SafetySensor("/sim/c/a", SensorType.Control,
        new FakeRestorableHardware(HardwareType.SuperIO), rig.Fan);
      computer.Sensors.Add(board);
      computer.Sensors.Add(gpu);
      computer.Sensors.Add(control);
      FanCurveController controller = new FanCurveController(computer, new FanTestSettings()) { Clock = () => now };
      controller.SetCurve(control, new FanCurve(new[] {
        new FanCurveSource("/lpc/t/0", new[] { new FanCurvePoint(30, 25), new FanCurvePoint(80, 75) }),
        new FanCurveSource("/nvidiagpu/0/temperature/0", new[] { new FanCurvePoint(40, 25), new FanCurvePoint(100, 70) })
      }, 0));
      List<FanRunawayEventArgs> hot = new List<FanRunawayEventArgs>();
      controller.Overheated += (s, e) => hot.Add(e);

      Tick(controller, 2);
      Assert.True(rig.Fan.SoftwareValue < 50);
      gpu.Value = FanCurveController.GpuRunawayCelsius + 1;
      Tick(controller, 11);
      Assert.Equal(100f, rig.Fan.SoftwareValue);
      Assert.Equal("GPU Core", Assert.Single(hot).SensorName);
      gpu.Value = 75;
      Tick(controller, 1);
      Assert.True(rig.Fan.SoftwareValue < 100);
    }
  }
}
