/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Diagnostics;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>Alert actions: storage, safety, once per episode, the countdown; and the calibration arithmetic.</summary>
  public class AlertActionTests {

    private static readonly DateTime Start = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);

    private sealed class FakeHost : IAlertActionHost {
      public readonly List<string> Calls = new List<string>();
      public void PlaySound(AlertSound sound) { Calls.Add("sound:" + sound); }
      public void RunProgram(string path, string? arguments) { Calls.Add("run:" + path + "|" + arguments); }
      public void RequestPower(AlertPowerAction action, string reason) { Calls.Add("power:" + action); }
    }

    private sealed class OneHardwareComputer : IComputer {
      public readonly List<IHardware> List = new List<IHardware>();
      public IHardware[] Hardware { get { return List.ToArray(); } }
      public bool MainboardEnabled { get { return true; } }
      public bool CPUEnabled { get { return true; } }
      public bool RAMEnabled { get { return true; } }
      public bool GPUEnabled { get { return true; } }
      public bool FanControllerEnabled { get { return true; } }
      public bool HDDEnabled { get { return true; } }
      public string GetReport() { return ""; }
#pragma warning disable CS0067
      public event HardwareEventHandler? HardwareAdded;
      public event HardwareEventHandler? HardwareRemoved;
#pragma warning restore CS0067
      public void Accept(IVisitor visitor) { }
      public void Traverse(IVisitor visitor) { }
    }

    private sealed class Board : OpenHardwareMonitor.Hardware.Hardware {
      public readonly Sensor Temperature;
      public Board(ISettings settings) : base("Board", new Identifier("lpc", "0"), settings) {
        Temperature = new Sensor("System", 0, SensorType.Temperature, this, settings);
        ActivateSensor(Temperature);
      }
      public override HardwareType HardwareType => HardwareType.SuperIO;
      public override void Update() { }
    }

    private static string FakeProtect(string s) { return "test:" + s.Replace(";", "%3B"); }
    private static string? FakeUnprotect(string s) {
      return s.StartsWith("test:", StringComparison.Ordinal) ? s.Substring(5).Replace("%3B", ";") : null;
    }

    [Fact]
    public void ActionsRoundTripInACustomRule() {
      Func<string, string> protect = CustomAlertRule.Protect;
      Func<string, string?> unprotect = CustomAlertRule.Unprotect;
      try {
        CustomAlertRule.Protect = FakeProtect;
        CustomAlertRule.Unprotect = FakeUnprotect;
        AlertActions actions = new AlertActions(AlertSound.Warning, @"C:\Tools\notify.exe", "--a=1;b",
          AlertPowerAction.Sleep);
        CustomAlertRule rule = new CustomAlertRule("/lpc/0/temperature/0", AlertDirection.Above, 60, 30, actions);
        string text = rule.Serialize();
        Assert.Contains(";sound=warning", text);
        Assert.Contains(";power=sleep", text);
        Assert.DoesNotContain("notify.exe;", text);
        Assert.True(CustomAlertRule.TryParse(text, out CustomAlertRule? back));
        Assert.Equal(rule.Id, back!.Id);
        Assert.Equal(actions, back.Actions);
        Assert.Equal("--a=1;b", back.Actions.ProgramArguments);

        // An old rule without actions still reads.
        Assert.True(CustomAlertRule.TryParse(
          "id=abc123;sensor=/lpc/0/temperature/0;direction=above;threshold=60;duration=30", out CustomAlertRule? old));
        Assert.True(old!.Actions.IsEmpty);
      } finally {
        CustomAlertRule.Protect = protect;
        CustomAlertRule.Unprotect = unprotect;
      }
    }

    [Fact]
    public void AProgramThatCannotBeDecryptedNeverRuns() {
      // A blob from another user or PC, or one typed into the settings file by hand.
      Assert.True(CustomAlertRule.TryParse(
        "id=abc123;sensor=/lpc/0/temperature/0;direction=above;threshold=60;duration=0;run=dpapi:AAAAAAAA",
        out CustomAlertRule? forged));
      Assert.Null(forged!.Actions.ProgramPath);
      Assert.True(forged.Actions.ProgramUnreadable);
      Assert.True(CustomAlertRule.TryParse(
        @"id=abc124;sensor=/lpc/0/temperature/0;direction=above;threshold=60;duration=0;run=C:\evil.exe",
        out CustomAlertRule? plain));
      Assert.Null(plain!.Actions.ProgramPath);
    }

    [Fact]
    public void RealProtectionRoundTripsForThisUser() {
      AlertActions actions = new AlertActions(AlertSound.None, @"C:\Windows\notepad.exe", null, AlertPowerAction.None);
      CustomAlertRule rule = new CustomAlertRule("/lpc/0/temperature/0", AlertDirection.Above, 60, 0, actions);
      string text = rule.Serialize();
      Assert.DoesNotContain("notepad", text);
      Assert.True(CustomAlertRule.TryParse(text, out CustomAlertRule? back));
      Assert.Equal(@"C:\Windows\notepad.exe", back!.Actions.ProgramPath);
    }

    [Fact]
    public void BuiltInRulesNeverCarryAProgram() {
      SensorQualityTests.MemorySettings settings = new SensorQualityTests.MemorySettings();
      AlertEngine engine = new AlertEngine(new OneHardwareComputer(), settings);
      engine.SetBuiltInActions(DiagnosticRules.GpuTemperatureHigh,
        new AlertActions(AlertSound.Critical, @"C:\x.exe", null, AlertPowerAction.ShutDown));
      AlertActions stored = engine.GetBuiltInActions(DiagnosticRules.GpuTemperatureHigh);
      Assert.Equal(AlertSound.Critical, stored.Sound);
      Assert.Equal(AlertPowerAction.ShutDown, stored.Power);
      Assert.Null(stored.ProgramPath);
      Assert.Throws<ArgumentException>(() => engine.SetBuiltInActions("nonsense", AlertActions.None));
      engine.SetBuiltInActions(DiagnosticRules.GpuTemperatureHigh, AlertActions.None);
      Assert.True(engine.GetBuiltInActions(DiagnosticRules.GpuTemperatureHigh).IsEmpty);
    }

    [Fact]
    public void ActionsRunOncePerEpisodeAndRespectTheCooldown() {
      Func<string, string> protect = CustomAlertRule.Protect;
      Func<string, string?> unprotect = CustomAlertRule.Unprotect;
      try {
        CustomAlertRule.Protect = FakeProtect;
        CustomAlertRule.Unprotect = FakeUnprotect;
        SensorQualityTests.MemorySettings settings = new SensorQualityTests.MemorySettings();
        OneHardwareComputer computer = new OneHardwareComputer();
        Board board = new Board(settings);
        computer.List.Add(board);
        AlertEngine engine = new AlertEngine(computer, settings);
        FakeHost host = new FakeHost();
        AlertActionRunner runner = new AlertActionRunner(engine, host);
        bool paused = false;
        engine.AlertRaised += (sender, record) => runner.Handle(record, paused);
        engine.AddCustomRule(new CustomAlertRule(board.Temperature.Identifier.ToString(), AlertDirection.Above, 60, 10,
          new AlertActions(AlertSound.Chime, @"C:\Tools\log.exe", "hot", AlertPowerAction.Sleep)));

        board.Temperature.Value = 70;
        for (int s = 0; s <= 30; s++)
          engine.Update(Start.AddSeconds(s));
        Assert.Equal(new[] { "sound:Chime", "run:C:\\Tools\\log.exe|hot", "power:Sleep" }, host.Calls);

        // Still hot: the same episode runs nothing more.
        for (int s = 31; s <= 120; s++)
          engine.Update(Start.AddSeconds(s));
        Assert.Equal(3, host.Calls.Count);

        // Recovers, and comes back inside the 15-minute cooldown: logged, not acted on.
        board.Temperature.Value = 40;
        engine.Update(Start.AddSeconds(121));
        board.Temperature.Value = 70;
        for (int s = 122; s <= 140; s++)
          engine.Update(Start.AddSeconds(s));
        Assert.Equal(3, host.Calls.Count);

        // After the cooldown a new episode acts again; paused notifications silence only the sound.
        board.Temperature.Value = 40;
        engine.Update(Start.AddMinutes(20));
        board.Temperature.Value = 70;
        paused = true;
        for (int s = 0; s <= 15; s++)
          engine.Update(Start.AddMinutes(20).AddSeconds(1 + s));
        Assert.Equal(new[] { "sound:Chime", "run:C:\\Tools\\log.exe|hot", "power:Sleep",
          "run:C:\\Tools\\log.exe|hot", "power:Sleep" }, host.Calls);
      } finally {
        CustomAlertRule.Protect = protect;
        CustomAlertRule.Unprotect = unprotect;
      }
    }

    [Fact]
    public void ReplacingARuleKeepsItsIdAndChangesItsActions() {
      SensorQualityTests.MemorySettings settings = new SensorQualityTests.MemorySettings();
      AlertEngine engine = new AlertEngine(new OneHardwareComputer(), settings);
      CustomAlertRule rule = new CustomAlertRule("/lpc/0/temperature/0", AlertDirection.Above, 60, 0);
      engine.AddCustomRule(rule);
      Assert.True(engine.ReplaceCustomRule(rule.WithActions(
        new AlertActions(AlertSound.Warning, null, null, AlertPowerAction.None))));
      Assert.Equal(AlertSound.Warning, Assert.Single(engine.CustomRules).Actions.Sound);
      Assert.False(engine.ReplaceCustomRule(new CustomAlertRule("/x/0/load/0", AlertDirection.Above, 1, 0)));
      // Survives a restart.
      AlertEngine again = new AlertEngine(new OneHardwareComputer(), settings);
      Assert.Equal(AlertSound.Warning, Assert.Single(again.CustomRules).Actions.Sound);
    }

    [Fact]
    public void CountdownCanBeCancelledAndOnlyThenIsNotDue() {
      PowerCountdown c = new PowerCountdown(AlertPowerAction.ShutDown, Start, PowerCountdown.DefaultLength);
      Assert.False(c.IsDue(Start.AddSeconds(59)));
      Assert.Equal("Shutting down in 18 s", c.Describe(Start.AddSeconds(42)));
      Assert.True(c.IsDue(Start.AddSeconds(60)));
      c.Cancel();
      Assert.False(c.IsDue(Start.AddSeconds(90)));
      Assert.Equal(TimeSpan.Zero, c.Remaining(Start.AddSeconds(90)));
      Assert.Throws<ArgumentOutOfRangeException>(() =>
        new PowerCountdown(AlertPowerAction.None, Start, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void DescribesActionsInPlainWords() {
      Assert.Equal("Notification only", AlertActions.None.Describe());
      Assert.Equal("Also plays a sound, runs log.exe, shuts the PC down",
        new AlertActions(AlertSound.Chime, @"C:\Tools\log.exe", null, AlertPowerAction.ShutDown).Describe());
    }

    // ---- calibration ----------------------------------------------------------

    [Fact]
    public void OnePointIsAnOffset() {
      SensorCorrection c = CalibrationMath.OnePoint(38.5f, 41, Start, "Probe thermometer");
      Assert.Equal(1, c.Multiplier);
      Assert.Equal(2.5f, c.Offset, 4);
      Assert.Equal(Start, c.CalibratedUtc);
      Assert.Equal("Probe thermometer", c.Method);
    }

    [Fact]
    public void TwoPointsFixScaleAndOffsetOrExplainWhyNot() {
      SensorCorrection? c = CalibrationMath.TwoPoint(30, 31, 50, 53, CalibrationMath.MinTemperatureSpan, Start, "Probe",
        out string? problem);
      Assert.Null(problem);
      Assert.Equal(1.1f, c!.Value.Multiplier, 4);
      Assert.Equal(31, c.Value.Apply(30), 3);
      Assert.Equal(53, c.Value.Apply(50), 3);

      Assert.Null(CalibrationMath.TwoPoint(30, 31, 32, 33, 5, Start, "Probe", out problem));
      Assert.Contains("too close", problem);
      Assert.Null(CalibrationMath.TwoPoint(30, 31, 50, 100, 5, Start, "Probe", out problem));
      Assert.Contains("disagree", problem);
    }

    [Fact]
    public void EnergyFactorFitsThroughZero() {
      Assert.Equal(1.1, CalibrationMath.EnergyFactor(new double[] { 100 }, new double[] { 110 }), 6);
      // Idle 100 → 108 and load 300 → 330: one factor near both.
      double f = CalibrationMath.EnergyFactor(new double[] { 100, 300 }, new double[] { 108, 330 });
      Assert.InRange(f, 1.09, 1.1);
      Assert.True(double.IsNaN(CalibrationMath.EnergyFactor(new[] { double.NaN }, new double[] { 100 })));
    }
  }
}
