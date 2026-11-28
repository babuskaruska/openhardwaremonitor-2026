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
using System.Text.Json;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Recording;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The recording report's interpretation, modelled on a real 15-minute run
  /// of an i7-14700KF and an RTX 3070: a CPU at 100 % that drew less than
  /// half its PL1, and a GPU that sat at its temperature target.
  /// </summary>
  public class RecordingReportTests {

    private const string Cpu = "Intel Core i7-14700KF";
    private const string Gpu = "NVIDIA GeForce RTX 3070";
    private const string Drive = "Samsung SSD 990 PRO 2TB";

    private sealed class Builder {
      private readonly List<RecordedSensor> sensors = new List<RecordedSensor>();
      private readonly int samples;

      public Builder(int samples) {
        this.samples = samples;
      }

      public RecordedSensor Add(string hardware, HardwareType hardwareType, string name,
        SensorType type, Func<int, float> value) {
        RecordedSensor sensor = new RecordedSensor("/" + hardware.Replace(' ', '-').ToLowerInvariant() +
          "/" + type.ToString().ToLowerInvariant() + "/" + sensors.Count, name, hardware, hardwareType, type);
        for (int i = 0; i < samples; i++)
          sensor.values.Add(value(i));
        sensors.Add(sensor);
        return sensor;
      }

      public SensorRecording Build(CpuPowerLimits? limits) {
        DateTime start = new DateTime(2026, 11, 28, 20, 40, 54, DateTimeKind.Utc);
        List<DateTime> times = Enumerable.Range(0, samples).Select(i => start.AddSeconds(i)).ToList();
        return new SensorRecording(start, times[samples - 1], times, sensors, false, limits, 0x12F);
      }
    }

    private static CpuPowerLimits Limits() {
      return new CpuPowerLimits {
        Pl1Watts = 150, Pl1Enabled = true, Pl2Watts = 225, Pl2Enabled = true, TdpWatts = 125, TjMax = 100
      };
    }

    // Small deterministic wobble so nothing looks artificially flat.
    private static float Wobble(int i, float amplitude) {
      return (float)Math.Sin(i * 0.7) * amplitude;
    }

    private static Builder RealisticRun(int n, Func<int, float> packagePower) {
      Builder b = new Builder(n);
      b.Add(Cpu, HardwareType.CPU, "CPU Total", SensorType.Load, i => i < 5 ? 3 : 100);
      b.Add(Cpu, HardwareType.CPU, "CPU Package", SensorType.Temperature, i => 52 + Wobble(i, 2));
      b.Add(Cpu, HardwareType.CPU, "CPU Package", SensorType.Power, packagePower);
      b.Add(Cpu, HardwareType.CPU, "P-Core #1", SensorType.Clock, i => i < 5 ? 5600 : 3840 + Wobble(i, 20));
      b.Add(Cpu, HardwareType.CPU, "CPU Core VID (highest)", SensorType.Voltage, i => 1.01f);
      b.Add(Cpu, HardwareType.CPU, "Thermal Throttling", SensorType.Limit, i => 0);
      b.Add(Gpu, HardwareType.GpuNvidia, "GPU Core", SensorType.Load, i => 60 + Wobble(i, 8));
      b.Add(Gpu, HardwareType.GpuNvidia, "GPU Power", SensorType.Power, i => 240 + Wobble(i, 20));
      b.Add(Gpu, HardwareType.GpuNvidia, "GPU Power Limit", SensorType.Power, i => 270);
      b.Add(Gpu, HardwareType.GpuNvidia, "GPU Core", SensorType.Temperature, i => i < 60 ? 70 + i / 4f : 84 + Wobble(i, 2));
      b.Add(Gpu, HardwareType.GpuNvidia, "GPU Fan", SensorType.Control, i => i < 60 ? 60 : 88 + Wobble(i, 3));
      b.Add(Gpu, HardwareType.GpuNvidia, "GPU Thermal Slowdown", SensorType.Limit, i => i >= 60 ? 1 : 0);
      b.Add(Gpu, HardwareType.GpuNvidia, "GPU Power Limit Reached", SensorType.Limit, i => i % 5 == 0 ? 1 : 0);
      b.Add(Drive, HardwareType.HDD, "Temperature", SensorType.Temperature, i => 48 + i / 50f);
      b.Add(Drive, HardwareType.HDD, "Temperature Sensor 1", SensorType.Temperature, i => 48 + i / 50f);
      b.Add(Drive, HardwareType.HDD, "Temperature Sensor 2", SensorType.Temperature, i => 53 + i / 40f);
      b.Add(Drive, HardwareType.HDD, "Available Spare", SensorType.Level, i => 100);
      b.Add(Drive, HardwareType.HDD, "Remaining Life", SensorType.Level, i => 100);
      return b;
    }

    [Fact]
    public void FlagsAFullyLoadedCpuFarBelowPl1() {
      SensorRecording recording = RealisticRun(300, i => 68 + Wobble(i, 5)).Build(Limits());
      RecordingReport.Analysis a = RecordingReport.Analyze(recording);

      Assert.True(a.CpuUnderpowered);
      string observation = Assert.Single(a.Observations, o => o.StartsWith("The CPU was fully loaded"));
      Assert.Contains("of its 150.0 W PL1", observation);
      Assert.Contains("Maximum processor state", observation);
      Assert.Contains("Efficiency mode", observation);
      Assert.Contains("would show as a flat power line", observation);
      Assert.Contains(a.Summary, s => s.StartsWith("CPU: fully loaded but drew only"));
    }

    [Fact]
    public void FlatLowPowerPointsAtAFirmwareLimit() {
      SensorRecording recording = RealisticRun(300, i => 65f).Build(Limits());
      RecordingReport.Analysis a = RecordingReport.Analyze(recording);
      Assert.Contains(a.Observations, o => o.Contains("stayed nearly constant at 65.0 W"));
    }

    [Fact]
    public void ACpuNearPl1IsNotFlagged() {
      SensorRecording recording = RealisticRun(300, i => 145 + Wobble(i, 5)).Build(Limits());
      RecordingReport.Analysis a = RecordingReport.Analyze(recording);
      Assert.False(a.CpuUnderpowered);
      Assert.DoesNotContain(a.Observations, o => o.StartsWith("The CPU was fully loaded"));
    }

    [Fact]
    public void WithoutKnownPl1NothingIsClaimed() {
      SensorRecording recording = RealisticRun(300, i => 68).Build(null);
      Assert.False(RecordingReport.Analyze(recording).CpuUnderpowered);
    }

    [Fact]
    public void ExplainsAGpuSittingAtItsTemperatureTarget() {
      SensorRecording recording = RealisticRun(300, i => 68).Build(Limits());
      RecordingReport.Analysis a = RecordingReport.Analyze(recording);

      // Busy by power, although its load stays near 60 %.
      Assert.True(a.GpuLoad.Count(x => x) > 290);
      string gpu = Assert.Single(a.Summary, s => s.StartsWith("Graphics card"));
      Assert.Contains("sat at its temperature target (82–86 °C)", gpu);
      string thermal = Assert.Single(a.Observations, o => o.Contains("\"GPU Thermal Slowdown\""));
      Assert.Contains("sat at its temperature target", thermal);
      Assert.Contains("with the fan at", thermal);
      string power = Assert.Single(a.Observations, o => o.Contains("\"GPU Power Limit Reached\""));
      Assert.Contains("short bursts", power);
    }

    [Fact]
    public void MergesSensorsThatRepeatEachOther() {
      SensorRecording recording = RealisticRun(300, i => 68).Build(Limits());
      RecordingReport.Analysis a = RecordingReport.Analyze(recording);
      RecordedSensor first = recording.Sensors.Single(s => s.HardwareName == Drive && s.Name == "Temperature");
      RecordedSensor copy = recording.Sensors.Single(s => s.Name == "Temperature Sensor 1");
      Assert.Same(first, a.Duplicates[copy]);
      Assert.Single(a.Duplicates);  // constant spare and life readings stay apart

      string markdown = RecordingReport.ToMarkdown(a, "1.0", "Windows 11", "Deep");
      Assert.Contains("Temperature (temperature), same as Temperature Sensor 1", markdown);
      Assert.DoesNotContain("| Temperature Sensor 1 (temperature)", markdown);
      Assert.Contains("| Available Spare (level)", markdown);
      Assert.Contains("| Remaining Life (level)", markdown);
    }

    [Fact]
    public void MarkdownStartsWithTheSummary() {
      SensorRecording recording = RealisticRun(300, i => 68).Build(Limits());
      string markdown = RecordingReport.ToMarkdown(RecordingReport.Analyze(recording), "1.0", "Windows 11", "Deep");
      int summary = markdown.IndexOf("## Summary", StringComparison.Ordinal);
      Assert.True(summary > 0);
      Assert.True(summary < markdown.IndexOf("## Recording", StringComparison.Ordinal));
      Assert.Contains("- Recorded 4:59: the CPU was under load for", markdown);
    }

    [Fact]
    public void JsonCarriesTheAnalysis() {
      SensorRecording recording = RealisticRun(300, i => 68).Build(Limits());
      RecordingReport.Analysis a = RecordingReport.Analyze(recording);
      string json = RecordingReport.ToJson(a, "1.0", "Windows 11", "Deep (PawnIO)");

      using JsonDocument document = JsonDocument.Parse(json);
      JsonElement root = document.RootElement;
      Assert.Equal("ohm-recording", root.GetProperty("format").GetString());
      Assert.Equal(300, root.GetProperty("recording").GetProperty("samples").GetInt32());
      Assert.Equal(150, root.GetProperty("cpuPowerLimits").GetProperty("pl1Watts").GetDouble());
      Assert.True(root.GetProperty("cpuUnderpowered").GetBoolean());
      Assert.Equal(a.Summary.Count, root.GetProperty("summary").GetArrayLength());
      JsonElement[] sensors = root.GetProperty("sensors").EnumerateArray().ToArray();
      Assert.Equal(recording.Sensors.Count, sensors.Length);
      JsonElement copy = sensors.Single(s => s.GetProperty("name").GetString() == "Temperature Sensor 1");
      Assert.StartsWith("/samsung", copy.GetProperty("sameAs").GetString());
      JsonElement thermal = sensors.Single(s => s.GetProperty("name").GetString() == "GPU Thermal Slowdown");
      Assert.Equal("active", thermal.GetProperty("unit").GetString());
      Assert.True(thermal.GetProperty("activeShare").GetDouble() > 0.7);
      Assert.Equal(60, thermal.GetProperty("firstActiveAtSeconds").GetDouble());
      Assert.Contains("°C", json);  // not escaped as °
    }

    [Fact]
    public void ReportsDriveMediaErrors() {
      Builder b = RealisticRun(120, i => 68);
      b.Add("SANZANG", HardwareType.HDD, "Media Errors", SensorType.Factor, i => 15);
      RecordingReport.Analysis a = RecordingReport.Analyze(b.Build(Limits()));
      Assert.Contains(a.Observations, o => o.StartsWith("SANZANG reports 15 media errors (none new"));
      Assert.Contains(a.Summary, s => s.Contains("SANZANG reports 15 media errors"));
    }
  }
}
