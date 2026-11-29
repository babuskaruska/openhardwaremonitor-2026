/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// A fan curve whose temperature runs away sends the fan to full speed
  /// (FanCurveController). Simulated fans only; nothing is written to hardware.
  /// </summary>
  public class FanRecoveryTests {

    private DateTime now = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

    private (FanCurveController, SimulatedFan, FanTestSensor, List<FanRunawayEventArgs>) Rig(string source,
      string name = "Temperature") {
      SimulatedFan fan = new SimulatedFan("a", 22, 38);
      FanTestComputer computer = new FanTestComputer();
      FanTestSensor temperature = new FanTestSensor(source, SensorType.Temperature) { Value = 50, Name = name };
      FanTestSensor control = new FanTestSensor("/sim/c/a", SensorType.Control, fan);
      computer.Sensors.Add(temperature);
      computer.Sensors.Add(control);
      FanCurveController controller = new FanCurveController(computer, new FanTestSettings()) { Clock = () => now };
      // A quiet curve that never reaches full speed by itself.
      controller.SetCurve(control, new FanCurve(source,
        new[] { new FanCurvePoint(30, 20), new FanCurvePoint(110, 45) }, 0));
      List<FanRunawayEventArgs> notices = new List<FanRunawayEventArgs>();
      controller.Overheated += (sender, e) => notices.Add(e);
      return (controller, fan, temperature, notices);
    }

    private void Tick(FanCurveController controller, int seconds) {
      for (int i = 0; i < seconds; i++) {
        controller.Update();
        now = now.AddSeconds(1);
      }
    }

    [Fact]
    public void AProcessorNearTjMaxForTenSecondsSendsTheFanToFullSpeed() {
      (FanCurveController controller, SimulatedFan fan, FanTestSensor temperature,
        List<FanRunawayEventArgs> notices) = Rig("/intelcpu/0/temperature/0", "CPU Package");
      Tick(controller, 3);
      Assert.True(fan.SoftwareValue < 45);

      temperature.Value = 98;   // TjMax 100 - 3 = 97
      Tick(controller, 10);
      Assert.True(fan.SoftwareValue < 100, "not before 10 s");
      Tick(controller, 1);
      Assert.Equal(100f, fan.SoftwareValue);
      FanRunawayEventArgs notice = Assert.Single(notices);
      Assert.Equal(97f, notice.Limit);

      // It stays at full speed until well below the limit.
      temperature.Value = 90;
      Tick(controller, 5);
      Assert.Equal(100f, fan.SoftwareValue);
      temperature.Value = 86;
      Tick(controller, 1);
      Assert.True(fan.SoftwareValue < 100, "the curve takes over again");
      Assert.Single(notices);
    }

    [Fact]
    public void AShortSpikeDoesNothing() {
      (FanCurveController controller, SimulatedFan fan, FanTestSensor temperature,
        List<FanRunawayEventArgs> notices) = Rig("/amdcpu/0/temperature/2");
      for (int round = 0; round < 3; round++) {
        temperature.Value = 99;
        Tick(controller, 8);
        temperature.Value = 70;
        Tick(controller, 2);
      }
      Assert.Empty(notices);
      Assert.True(fan.SoftwareValue < 100);
    }

    [Fact]
    public void GraphicsCardLimitsAre90ForTheCoreAnd105ForTheHotSpot() {
      (FanCurveController core, SimulatedFan coreFan, FanTestSensor coreTemperature, _) =
        Rig("/nvidiagpu/0/temperature/0", "GPU Core");
      coreTemperature.Value = 91;
      Tick(core, 11);
      Assert.Equal(100f, coreFan.SoftwareValue);

      (FanCurveController hot, SimulatedFan hotFan, FanTestSensor hotTemperature, _) =
        Rig("/nvidiagpu/0/temperature/1", "GPU Hot Spot");
      hotTemperature.Value = 100;
      Tick(hot, 20);
      Assert.True(hotFan.SoftwareValue < 100);
      hotTemperature.Value = 106;
      Tick(hot, 11);
      Assert.Equal(100f, hotFan.SoftwareValue);
    }

    [Fact]
    public void OtherTemperaturesAreLeftToTheirCurve() {
      (FanCurveController controller, SimulatedFan fan, FanTestSensor temperature,
        List<FanRunawayEventArgs> notices) = Rig("/lpc/it8689e/0/temperature/0", "System");
      temperature.Value = 99;
      Tick(controller, 30);
      Assert.Empty(notices);
      Assert.True(fan.SoftwareValue < 100);
    }

    [Fact]
    public void AFanAlreadyAtFullSpeedIsLeftAlone() {
      (FanCurveController controller, SimulatedFan fan, FanTestSensor temperature,
        List<FanRunawayEventArgs> notices) = Rig("/intelcpu/0/temperature/0");
      controller.SetCurve(new FanTestSensor("/sim/c/a", SensorType.Control, fan), new FanCurve(
        "/intelcpu/0/temperature/0", new[] { new FanCurvePoint(30, 100), new FanCurvePoint(110, 100) }, 0));
      temperature.Value = 99;
      Tick(controller, 30);
      Assert.Empty(notices);
    }

    [Fact]
    public void RunawayLimitsFollowTjMax() {
      Assert.Equal(97f, FanCurveController.RunawayLimit(
        new FanTestSensor("/intelcpu/0/temperature/0", SensorType.Temperature)));
      Assert.Null(FanCurveController.RunawayLimit(
        new FanTestSensor("/intelcpu/0/load/0", SensorType.Load)));
      Assert.Null(FanCurveController.RunawayLimit(
        new FanTestSensor("/nvme/0/temperature/0", SensorType.Temperature)));
    }
  }
}
