/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using System.Collections.Generic;
using System.Linq;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.LPC;
using Xunit;
using Manufacturer = OpenHardwareMonitor.Hardware.Mainboard.Manufacturer;
using Model = OpenHardwareMonitor.Hardware.Mainboard.Model;
using SuperIOHardware = OpenHardwareMonitor.Hardware.Mainboard.SuperIOHardware;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Fan control has been checked on real hardware only for the ITE IT8689E
  /// and NVIDIA graphics cards. Every other fan chip gets no speed written -
  /// no fixed speed, curve, profile or detection - until the user has agreed
  /// to experimental fan control.
  /// </summary>
  public class ExperimentalFanControlTests {

    private static Control Create(ISettings settings, bool verified, List<float> applied) {
      Control control = new Control(new FanTestSensor("/test/control/0", SensorType.Control),
        settings, 0, 100, verified);
      control.ControlModeChanged += c => {
        if (c.ControlMode == ControlMode.Software)
          applied.Add(c.SoftwareValue);
      };
      control.SoftwareControlValueChanged += c => {
        if (c.ControlMode == ControlMode.Software)
          applied.Add(c.SoftwareValue);
      };
      return control;
    }

    private static SuperIOHardware Board(Chip chip, ISettings settings, out FakeSuperIO superIO) {
      superIO = new FakeSuperIO(chip, 10, 6, 6, 6);
      return new SuperIOHardware(null!, superIO, Manufacturer.Unknown, Model.Unknown, settings);
    }

    private static List<ISensor> Controls(IHardware hardware) {
      return hardware.Sensors.Where(s => s.SensorType == SensorType.Control && s.Control != null)
        .Cast<ISensor>().ToList();
    }

    [Fact]
    public void ConsentIsOffUntilTheUserGivesIt() {
      FanTestSettings settings = new FanTestSettings();
      Assert.False(FanControlSettings.ExperimentalAllowed(settings));
      settings.SetValue(FanControlSettings.ExperimentalKey, "true");
      Assert.True(FanControlSettings.ExperimentalAllowed(settings));
    }

    [Fact]
    public void AnUnverifiedFanGetsNoSpeedWithoutConsent() {
      List<float> applied = new List<float>();
      Control control = Create(new FanTestSettings(), false, applied);

      control.SetSoftware(60);

      Assert.Empty(applied);
      Assert.NotEqual(ControlMode.Software, control.ControlMode);
      Assert.True(control.Experimental);
      Assert.False(FanControlSettings.MayWrite(new FanTestSettings(), control));
    }

    [Fact]
    public void WithConsentAnUnverifiedFanIsDriven() {
      FanTestSettings settings = new FanTestSettings();
      settings.SetValue(FanControlSettings.ExperimentalKey, "true");
      List<float> applied = new List<float>();
      Control control = Create(settings, false, applied);

      control.SetSoftware(60);

      Assert.Equal(new[] { 60f }, applied);
      Assert.True(FanControlSettings.MayWrite(settings, control));
    }

    [Fact]
    public void AVerifiedFanNeedsNoConsent() {
      List<float> applied = new List<float>();
      Control control = Create(new FanTestSettings(), true, applied);

      control.SetSoftware(60);

      Assert.Equal(new[] { 60f }, applied);
      Assert.False(control.Experimental);
    }

    [Fact]
    public void TheMasterSwitchStillWinsOverConsent() {
      FanTestSettings settings = new FanTestSettings();
      settings.SetValue(FanControlSettings.ExperimentalKey, "true");
      settings.SetValue(FanControlSettings.EnabledKey, "false");
      List<float> applied = new List<float>();
      Control control = Create(settings, false, applied);

      control.SetSoftware(60);

      Assert.Empty(applied);
    }

    [Fact]
    public void ASavedFixedSpeedOnAnUnverifiedFanWaitsForConsent() {
      FanTestSettings settings = new FanTestSettings();
      settings.SetValue("/test/control/0/control/mode", ((int)ControlMode.Software).ToString());
      settings.SetValue("/test/control/0/control/value", "55");
      List<float> applied = new List<float>();
      Control control = Create(settings, false, applied);

      Assert.NotEqual(ControlMode.Software, control.ControlMode);
      Assert.True(control.HeldSoftware);
      control.Reassert();
      control.ResumeHeld();
      Assert.Empty(applied);

      settings.SetValue(FanControlSettings.ExperimentalKey, "true");
      control.ResumeHeld();
      Assert.Equal(new[] { 55f }, applied);
    }

    [Fact]
    public void OnlyTheIT8689EIsAVerifiedMotherboardChip() {
      Assert.All(Controls(Board(Chip.IT8689E, new FanTestSettings(), out _)),
        s => Assert.False(FanControlSettings.IsExperimental(s.Control)));
      foreach (Chip chip in new[] { Chip.IT8686E, Chip.IT8688E, Chip.NCT6798D, Chip.NCT6799D, Chip.F71882 }) {
        List<ISensor> controls = Controls(Board(chip, new FanTestSettings(), out _));
        Assert.NotEmpty(controls);
        Assert.All(controls, s => Assert.True(FanControlSettings.IsExperimental(s.Control)));
      }
    }

    [Fact]
    public void AnUnverifiedMotherboardChipIsNotWrittenWithoutConsent() {
      FanTestSettings settings = new FanTestSettings();
      SuperIOHardware board = Board(Chip.NCT6798D, settings, out FakeSuperIO superIO);

      foreach (ISensor sensor in Controls(board))
        sensor.Control.SetSoftware(40);

      Assert.DoesNotContain(superIO.SetControls, write => write.Value.HasValue);
    }

    [Fact]
    public void TakingConsentBackHandsTheFansBack() {
      FanTestSettings settings = new FanTestSettings();
      FanControlSettings.SetExperimentalAllowed(settings, true, new IElement[0]);
      SuperIOHardware board = Board(Chip.NCT6798D, settings, out FakeSuperIO superIO);
      List<ISensor> controls = Controls(board);
      foreach (ISensor sensor in controls)
        sensor.Control.SetSoftware(40);
      Assert.Contains(superIO.SetControls, write => write.Value == (byte)(40 * 2.55));
      superIO.SetControls.Clear();

      FanControlSettings.SetExperimentalAllowed(settings, false, new IElement[] { board });

      Assert.False(FanControlSettings.ExperimentalAllowed(settings));
      Assert.All(controls, s => Assert.Equal(ControlMode.Default, s.Control.ControlMode));
      Assert.Equal(controls.Count, superIO.SetControls.Count(write => write.Value == null));
      Assert.DoesNotContain(superIO.SetControls, write => write.Value.HasValue);
    }

    [Fact]
    public void TakingConsentBackLeavesVerifiedFansAlone() {
      FanTestSettings settings = new FanTestSettings();
      FanControlSettings.SetExperimentalAllowed(settings, true, new IElement[0]);
      SuperIOHardware board = Board(Chip.IT8689E, settings, out FakeSuperIO superIO);
      List<ISensor> controls = Controls(board);
      foreach (ISensor sensor in controls)
        sensor.Control.SetSoftware(40);
      superIO.SetControls.Clear();

      FanControlSettings.SetExperimentalAllowed(settings, false, new IElement[] { board });

      Assert.All(controls, s => Assert.Equal(ControlMode.Software, s.Control.ControlMode));
      Assert.Empty(superIO.SetControls);
    }

    [Fact]
    public void GivingConsentAppliesTheFixedSpeedsThatWaited() {
      FanTestSettings settings = new FanTestSettings();
      SuperIOHardware board = Board(Chip.NCT6798D, settings, out FakeSuperIO superIO);
      ISensor first = Controls(board)[0];
      settings.SetValue(first.Control.Identifier + "/mode", ((int)ControlMode.Software).ToString());
      settings.SetValue(first.Control.Identifier + "/value", "50");
      board = Board(Chip.NCT6798D, settings, out superIO);
      Assert.Empty(superIO.SetControls);

      FanControlSettings.SetExperimentalAllowed(settings, true, new IElement[] { board });

      Assert.Equal(new[] { (0, (byte?)(byte)(50 * 2.55)) }, superIO.SetControls);
    }

    [Fact]
    public void ACurveDoesNotDriveAnUnverifiedFanWithoutConsent() {
      FanTestSettings settings = new FanTestSettings();
      List<float> applied = new List<float>();
      Control control = Create(settings, false, applied);
      FanTestSensor temperature = new FanTestSensor("/lpc/t/0", SensorType.Temperature) { Value = 95 };
      FanTestComputer computer = new FanTestComputer();
      computer.Sensors.Add(temperature);
      computer.Sensors.Add(new FanTestSensor("/test/control/0", SensorType.Control, control));
      System.DateTime now = new System.DateTime(2026, 12, 2, 12, 0, 0, System.DateTimeKind.Utc);
      FanCurveController curves = new FanCurveController(computer, settings) { Clock = () => now };
      List<FanRunawayEventArgs> hot = new List<FanRunawayEventArgs>();
      List<FanSourceLostEventArgs> lost = new List<FanSourceLostEventArgs>();
      curves.Overheated += (s, e) => hot.Add(e);
      curves.SourceLost += (s, e) => lost.Add(e);
      curves.SetCurve(computer.Sensors[1], new FanCurve(new[] {
        new FanCurveSource("/lpc/t/0", new[] { new FanCurvePoint(30, 25), new FanCurvePoint(80, 75) })
      }, 0));

      for (int i = 0; i < 5; i++) {
        curves.Update();
        now = now.AddSeconds(1);
      }
      // The temperature stops reporting: the full-speed fail-safe has nothing to write either.
      temperature.Value = null;
      for (int i = 0; i < 60; i++) {
        curves.Update();
        now = now.AddSeconds(1);
      }
      Assert.Empty(applied);
      Assert.Empty(hot);
      Assert.Empty(lost);
      temperature.Value = 95;

      // The same curve drives the fan once the user agrees.
      settings.SetValue(FanControlSettings.ExperimentalKey, "true");
      curves.Update();
      Assert.NotEmpty(applied);
    }
  }
}
