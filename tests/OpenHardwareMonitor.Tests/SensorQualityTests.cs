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
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>Sensor sources, quality tracking, averages and corrections.</summary>
  public class SensorQualityTests {

    private static readonly DateTime T0 = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void SteadyHealthyReadingsAreGood() {
      SensorQualityTracker t = default;
      for (int i = 0; i < 600; i++)
        t.Observe(40 + (i % 7) * 0.5f, SensorType.Temperature, T0.AddSeconds(i), i, i);
      Assert.Equal(SensorQuality.Good, t.Evaluate(T0.AddSeconds(600)));
      Assert.Null(t.Describe(SensorType.Temperature, T0.AddSeconds(600)));
    }

    [Fact]
    public void ReadingsThatDropOutRepeatedlyAreGaps() {
      SensorQualityTracker t = default;
      DateTime now = T0;
      for (int episode = 0; episode < 3; episode++) {
        for (int i = 0; i < 10; i++) { t.Observe(50, SensorType.Power, now, 0, 0); now = now.AddSeconds(1); }
        t.Observe(null, SensorType.Power, now, 0, 0); now = now.AddSeconds(1);
        t.Observe(float.NaN, SensorType.Power, now, 0, 0); now = now.AddSeconds(1);
      }
      t.Observe(50, SensorType.Power, now, 0, 0);
      Assert.Equal(SensorQuality.Gaps, t.Evaluate(now));
      Assert.Contains("dropped out 3 times", t.Describe(SensorType.Power, now));
      // Gone after the windows pass.
      Assert.Equal(SensorQuality.Good, t.Evaluate(now.AddMinutes(25)));
    }

    [Fact]
    public void ASensorWithoutAnyReadingHasNoGaps() {
      SensorQualityTracker t = default;
      for (int i = 0; i < 100; i++)
        t.Observe(null, SensorType.Power, T0.AddSeconds(i), 0, 0);
      Assert.Equal(SensorQuality.Good, t.Evaluate(T0.AddSeconds(100)));
    }

    [Fact]
    public void TemperatureUnchangedWhileItsLoadMovesIsStuck() {
      SensorQualityTracker t = default;
      int load = 0;
      for (int s = 0; s <= 11 * 60; s++) {
        if (s % 120 == 0) load++;
        t.Observe(45, SensorType.Temperature, T0.AddSeconds(s), load, 0);
      }
      DateTime now = T0.AddMinutes(11);
      Assert.Equal(SensorQuality.Stuck, t.Evaluate(now));
      Assert.StartsWith("Stuck: has not changed for 11 min", t.Describe(SensorType.Temperature, now));
    }

    [Fact]
    public void TemperatureUnchangedAtSteadyLoadIsNotStuck() {
      SensorQualityTracker t = default;
      for (int s = 0; s <= 90 * 60; s += 1)
        t.Observe(45, SensorType.Temperature, T0.AddSeconds(s), 0, 0);
      Assert.Equal(SensorQuality.Good, t.Evaluate(T0.AddMinutes(90)));
    }

    [Fact]
    public void BoardTemperatureNeedsHoursOfSystemLoadChangesToBeStuck() {
      SensorQualityTracker t = default;
      int system = 0;
      for (int s = 0; s <= 3 * 3600; s += 5) {
        if (s % 300 == 0) system++;
        t.Observe(31, SensorType.Temperature, T0.AddSeconds(s), 0, system);
        if (s == 3600)
          Assert.Equal(SensorQuality.Good, t.Evaluate(T0.AddSeconds(s)));
      }
      Assert.Equal(SensorQuality.Stuck, t.Evaluate(T0.AddHours(3)));
      Assert.Contains("3 h", t.Describe(SensorType.Temperature, T0.AddHours(3)));
    }

    [Fact]
    public void SmallChangesResetStuckButStoppedFansNeverCount() {
      SensorQualityTracker t = default;
      int load = 0;
      for (int s = 0; s <= 20 * 60; s++) {
        if (s % 60 == 0) load++;
        float v = 45 + (s / 300) * 0.1f; // creeps by 0.1 every 5 min
        t.Observe(v, SensorType.Temperature, T0.AddSeconds(s), load, 0);
      }
      Assert.Equal(SensorQuality.Good, t.Evaluate(T0.AddMinutes(20)));

      SensorQualityTracker fan = default;
      for (int s = 0; s <= 3 * 3600; s += 5)
        fan.Observe(0, SensorType.Fan, T0.AddSeconds(s), s, s);
      Assert.Equal(SensorQuality.Good, fan.Evaluate(T0.AddHours(3)));
    }

    [Fact]
    public void JumpsThatGoStraightBackAreUnstable() {
      SensorQualityTracker t = default;
      DateTime now = T0;
      for (int k = 0; k < 3; k++) {
        t.Observe(1200, SensorType.Fan, now, 0, 0); now = now.AddSeconds(1);
        t.Observe(1210, SensorType.Fan, now, 0, 0); now = now.AddSeconds(1);
        t.Observe(9800, SensorType.Fan, now, 0, 0); now = now.AddSeconds(1);
        t.Observe(1205, SensorType.Fan, now, 0, 0); now = now.AddSeconds(1);
      }
      Assert.Equal(SensorQuality.Unstable, t.Evaluate(now));
      Assert.StartsWith("Unstable: 3 sudden jumps", t.Describe(SensorType.Fan, now));
    }

    [Fact]
    public void RealFastTemperatureRiseIsNotUnstable() {
      SensorQualityTracker t = default;
      DateTime now = T0;
      // A core going from idle to full load and back, repeatedly.
      for (int k = 0; k < 10; k++) {
        foreach (float v in new float[] { 38, 39, 78, 84, 86, 52, 41 }) {
          t.Observe(v, SensorType.Temperature, now, 0, 0);
          now = now.AddSeconds(1);
        }
      }
      Assert.Equal(SensorQuality.Good, t.Evaluate(now));
    }

    [Fact]
    public void ImpossibleValuesAreOutOfRange() {
      SensorQualityTracker t = default;
      t.Observe(40, SensorType.Temperature, T0, 0, 0);
      t.Observe(255, SensorType.Temperature, T0.AddSeconds(1), 0, 0);
      t.Observe(40, SensorType.Temperature, T0.AddSeconds(2), 0, 0);
      Assert.True((t.Evaluate(T0.AddSeconds(2)) & SensorQuality.OutOfRange) != 0);
      Assert.Contains("255", t.Describe(SensorType.Temperature, T0.AddSeconds(2)));
      Assert.True(SensorQualityTracker.IsOutOfRange(SensorType.Load, 120));
      Assert.False(SensorQualityTracker.IsOutOfRange(SensorType.Load, 100));
      Assert.False(SensorQualityTracker.IsOutOfRange(SensorType.Voltage, 230));
    }

    [Fact]
    public void CorrectionRoundTripsAndApplies() {
      DateTime when = new DateTime(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc);
      SensorCorrection c = new SensorCorrection(1.05f, -2.5f, when, "Probe thermometer");
      SensorCorrection back = SensorCorrection.Parse(c.Serialize());
      Assert.Equal(c, back);
      Assert.Equal(40 * 1.05f - 2.5f, c.Apply(40), 4);
      Assert.Equal(40, c.Unapply(c.Apply(40)), 4);
      Assert.Equal("", SensorCorrection.None.Serialize());
      Assert.True(SensorCorrection.Parse("garbage").IsNone);
      Assert.True(SensorCorrection.Parse(null).IsNone);
      Assert.True(default(SensorCorrection).IsNone);
      Assert.Equal(5f, default(SensorCorrection).Apply(5f));
      Assert.True(SensorCorrection.Supports(SensorType.Temperature));
      Assert.False(SensorCorrection.Supports(SensorType.Load));
    }

    [Fact]
    public void SensorAppliesCorrectionOnceAndMarksItCalibrated() {
      MemorySettings settings = new MemorySettings();
      TestHardware hw = new TestHardware(settings);
      Sensor s = new Sensor("Chipset", 0, SensorType.Temperature, hw, settings);
      s.Value = 40;
      Assert.Equal(SensorSource.Measured, s.Source);
      Assert.Null(s.SourceDetail);

      s.Correction = new SensorCorrection(1, 2, null, null);
      Assert.Equal(42, s.Value);       // applied to the current value at once
      Assert.Null(s.Max);              // extremes reset with the new scale
      s.Value = 41;
      Assert.Equal(43, s.Value);
      Assert.Equal(41, s.RawValue);
      Assert.Equal(43, s.Max);
      Assert.Equal(SensorSource.Calibrated, s.Source);
      Assert.Contains("+ 2 °C", s.SourceDetail);
      Assert.Equal("1;2;;", settings.GetValue("/test/0/temperature/0/correction", null));

      // A new sensor object (next start) reads it back.
      Sensor again = new Sensor("Chipset", 0, SensorType.Temperature, hw, settings);
      again.Value = 41;
      Assert.Equal(43, again.Value);

      s.Correction = SensorCorrection.None;
      Assert.False(settings.Contains("/test/0/temperature/0/correction"));
      s.Value = 41;
      Assert.Equal(41, s.Value);
      Assert.Equal(SensorSource.Measured, s.Source);
    }

    [Fact]
    public void SourceIsNoReadingWithoutValueAndKeepsTheMarkedSource() {
      MemorySettings settings = new MemorySettings();
      Sensor s = new Sensor("Rest", 0, SensorType.Power, new TestHardware(settings), settings);
      Assert.Equal(SensorSource.NoReading, s.Source);
      Assert.StartsWith("No reading", s.SourceDetail);
      s.SetSource(SensorSource.Estimated, "Estimated: a model.");
      s.Value = 12;
      Assert.Equal(SensorSource.Estimated, s.Source);
      Assert.Equal("Estimated: a model.", s.SourceDetail);
      s.Value = null;
      Assert.Equal(SensorSource.NoReading, s.Source);
    }

    [Fact]
    public void AverageRunsSinceResetAndIgnoresMissingReadings() {
      MemorySettings settings = new MemorySettings();
      Sensor s = new Sensor("Load", 0, SensorType.Load, new TestHardware(settings), settings);
      Assert.Null(s.Average);
      s.Value = 10;
      s.Value = null;
      s.Value = 30;
      s.Value = float.NaN;
      Assert.Equal(20, s.Average);
      s.ResetAverage();
      Assert.Null(s.Average);
      s.Value = 5;
      Assert.Equal(5, s.Average);
    }

    [Fact]
    public void DefaultNameSurvivesRename() {
      MemorySettings settings = new MemorySettings();
      Sensor s = new Sensor("Temperature #2", 1, SensorType.Temperature, new TestHardware(settings), settings);
      s.Name = "VRM";
      Assert.Equal("VRM", s.Name);
      Assert.Equal("Temperature #2", s.DefaultName);
      ISensor plain = new PlainSensor();
      Assert.Equal("plain", plain.DefaultName);
      Assert.Equal(SensorSource.NoReading, plain.Source);
      Assert.Null(plain.Average);
      Assert.True(plain.Correction.IsNone);
    }

    [Fact]
    public void LoadChangesOnTheDeviceFeedTheStuckCheck() {
      MemorySettings settings = new MemorySettings();
      TestHardware hw = new TestHardware(settings);
      Sensor load = new Sensor("Total", 0, SensorType.Load, hw, settings);
      load.Value = 5;
      load.Value = 10;   // below the step
      load.Value = 60;   // one change
      load.Value = 62;
      load.Value = 20;   // two
      Assert.Equal(2, hw.loadChanges);
    }

    [Fact]
    public void SensorUpdateWithQualityAverageAndCorrectionAllocatesNothing() {
      MemorySettings settings = new MemorySettings();
      TestHardware hw = new TestHardware(settings);
      Sensor temp = new Sensor("Chipset", 0, SensorType.Temperature, hw, settings);
      Sensor load = new Sensor("Total", 0, SensorType.Load, hw, settings);
      temp.Correction = new SensorCorrection(1.01f, 0.5f);
      // Groups of four readings with the same average, so the packed history
      // folds them into one sample and does not grow during the test.
      for (int i = 0; i < 64; i++) {
        temp.Value = 40 + (i % 4);
        load.Value = i % 2 == 0 ? 5 : 80;
      }
      long before = GC.GetAllocatedBytesForCurrentThread();
      for (int i = 0; i < 2000; i++) {
        temp.Value = i % 100 < 4 ? (float?)null : 40 + (i % 4);
        load.Value = i % 2 == 0 ? 5 : 80;
        _ = temp.Quality;
        _ = temp.Source;
        _ = temp.Average;
      }
      Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private sealed class PlainSensor : ISensor {
      public IHardware Hardware => null!;
      public SensorType SensorType => SensorType.Temperature;
      public Identifier Identifier => new Identifier("plain");
      public string Name { get; set; } = "plain";
      public int Index => 0;
      public bool IsDefaultHidden => false;
      public OpenHardwareMonitor.Collections.IReadOnlyArray<IParameter> Parameters =>
        new OpenHardwareMonitor.Collections.ReadOnlyArray<IParameter>(Array.Empty<IParameter>());
      public float? Value => null;
      public float? Min => null;
      public float? Max => null;
      public void ResetMin() { }
      public void ResetMax() { }
      public IEnumerable<SensorValue> Values => Array.Empty<SensorValue>();
      public IControl Control => null!;
      public void Accept(IVisitor visitor) { }
      public void Traverse(IVisitor visitor) { }
    }

    internal sealed class TestHardware : OpenHardwareMonitor.Hardware.Hardware {
      public TestHardware(ISettings settings) : base("Test", new Identifier("test", "0"), settings) { }
      public override HardwareType HardwareType => HardwareType.Mainboard;
      public override void Update() { }
    }

    internal sealed class MemorySettings : ISettings {
      private readonly Dictionary<string, string> values = new Dictionary<string, string>();
      public bool Contains(string name) { return values.ContainsKey(name); }
      public void SetValue(string name, string value) { values[name] = value; }
      public string GetValue(string name, string value) {
        return values.TryGetValue(name, out string? v) ? v : value;
      }
      public void Remove(string name) { values.Remove(name); }
    }
  }
}
