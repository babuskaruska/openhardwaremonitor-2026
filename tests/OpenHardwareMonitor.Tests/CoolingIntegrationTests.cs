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
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Recording;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>Cooling health in diagnostics, Export for AI, the web API format, alerts and recordings.</summary>
  public class CoolingIntegrationTests {

    private static readonly DateTime Start = new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>A PC whose processor paste failed on day 20, evaluated on day 30.</summary>
    private static CoolingReport WorseReport(out SimPc pc) {
      pc = new SimPc(5) {
        CpuContact = day => day < 20 ? 0 : 9,
        CpuResistance = day => day < 20 ? 1 : 1.3
      };
      pc.AddHotSpot();
      using (CoolingSimulation sim = new CoolingSimulation(pc, Start)) {
        sim.Run(30);
        return sim.Last;
      }
    }

    private static DiagnosticSnapshot Capture(SimPc pc, CoolingReport? cooling) {
      return DiagnosticSnapshot.Capture(pc.Computer, new DiagnosticCaptureOptions {
        Now = new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero),
        ApplicationInfo = new DiagnosticApplicationInfo { Name = "Test", Version = "1.0" },
        SystemInfo = new DiagnosticSystemInfo { OsProductName = "Windows 11" },
        AccessInfo = new DiagnosticAccessInfo { Tier = AccessTier.Deep, BackendName = "PawnIO" },
        IncludeReport = false,
        Cooling = cooling
      });
    }

    [Fact]
    public void DiagnosticsIncludeCoolingFindingsAndSections() {
      CoolingReport report = WorseReport(out SimPc pc);
      Assert.Equal(CoolingVerdict.Worse, report.Verdict);
      DiagnosticSnapshot snapshot = Capture(pc, report);
      DiagnosticFinding finding = Assert.Single(snapshot.Findings, f => f.RuleId == DiagnosticRules.CoolingWorse);
      Assert.Equal(DiagnosticSeverity.Warning, finding.Severity);
      Assert.Equal("Processor cooling has got worse", finding.Title);
      Assert.NotEmpty(finding.Evidence);
      Assert.Contains("warmer above room temperature", finding.Evidence[0].Note);

      string markdown = DiagnosticMarkdownWriter.ToMarkdown(snapshot);
      Assert.Contains("## Cooling health (learned over time)", markdown);
      Assert.Contains("| Processor (Intel Core i7-14700KF) | Worse |", markdown);
      Assert.Contains("Room temperature sensor: System 1", markdown);

      using (JsonDocument json = JsonDocument.Parse(DiagnosticJsonWriter.ToUtf8Bytes(snapshot))) {
        JsonElement cooling = json.RootElement.GetProperty("cooling");
        Assert.Equal("worse", cooling.GetProperty("verdict").GetString());
        Assert.False(cooling.GetProperty("components")[0].TryGetProperty("weekly", out _));
      }

      // Without a cooling report nothing changes.
      DiagnosticSnapshot plain = Capture(pc, null);
      Assert.DoesNotContain(plain.Findings, f => f.RuleId.StartsWith("cooling", StringComparison.Ordinal));
      Assert.DoesNotContain("Cooling health", DiagnosticMarkdownWriter.ToMarkdown(plain));
      using (JsonDocument json = JsonDocument.Parse(DiagnosticJsonWriter.ToUtf8Bytes(plain)))
        Assert.False(json.RootElement.TryGetProperty("cooling", out _));
    }

    [Fact]
    public void WebApiDocumentHasTheReport() {
      CoolingReport report = WorseReport(out _);
      using (JsonDocument json = JsonDocument.Parse(CoolingFormat.ToUtf8Bytes(report))) {
        JsonElement root = json.RootElement;
        Assert.Equal(CoolingFormat.SchemaVersion, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("worse", root.GetProperty("verdict").GetString());
        Assert.Equal("System 1", root.GetProperty("ambientSensor").GetProperty("name").GetString());
        JsonElement cpu = root.GetProperty("components").EnumerateArray()
          .First(c => c.GetProperty("kind").GetString() == "cpu");
        Assert.Equal("worse", cpu.GetProperty("verdict").GetString());
        Assert.Equal(4, cpu.GetProperty("bands").GetArrayLength());
        JsonElement idle = cpu.GetProperty("bands")[0];
        Assert.Equal("idle", idle.GetProperty("band").GetString());
        Assert.Equal("ambient", idle.GetProperty("reference").GetString());
        Assert.True(idle.GetProperty("recentRise").GetDouble() > idle.GetProperty("baselineRise").GetDouble() + 6);
        Assert.Equal(JsonValueKind.Number, idle.GetProperty("baseline").GetProperty("p95Rise").ValueKind);
        Assert.True(cpu.GetProperty("weekly").GetProperty("idle").GetArrayLength() >= 4);
        JsonElement finding = root.GetProperty("findings")[0];
        Assert.Equal("worse", finding.GetProperty("kind").GetString());
        Assert.Equal("°C", finding.GetProperty("unit").GetString());
        Assert.True(cpu.GetProperty("learning").GetProperty("ready").GetBoolean());
        JsonElement gpu = root.GetProperty("components").EnumerateArray()
          .First(c => c.GetProperty("kind").GetString() == "gpu");
        Assert.Equal("GPU Hot Spot", gpu.GetProperty("secondarySensor").GetString());
      }
    }

    [Fact]
    public void EmptyReportIsValidJson() {
      CoolingReport empty = CoolingReport.Empty(Start, false);
      using (JsonDocument json = JsonDocument.Parse(CoolingFormat.ToUtf8Bytes(empty))) {
        Assert.False(json.RootElement.GetProperty("enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("ambientSensor").ValueKind);
        Assert.Equal(0, json.RootElement.GetProperty("components").GetArrayLength());
      }
      Assert.Contains("No components", CoolingFormat.ToMarkdown(empty));
    }

    [Fact]
    public void CoolingAlertsFollowTheRuleSwitch() {
      FanTestSettings settings = new FanTestSettings();
      AlertEngine engine = new AlertEngine(new FanTestComputer(), settings);
      List<AlertRecord> raised = new List<AlertRecord>();
      engine.AlertRaised += (s, r) => raised.Add(r);
      Assert.Contains(AlertEngine.BuiltInRules, r => r.Id == DiagnosticRules.CoolingWorse);

      AlertRecord? record = engine.Report(DiagnosticRules.CoolingWorse, DiagnosticSeverity.Warning,
        "Processor: cooling has got worse", "Processor idles 9 °C warmer.", "CPU");
      Assert.NotNull(record);
      Assert.True(record!.Notify);
      Assert.Same(record, Assert.Single(raised));
      Assert.Same(record, engine.LatestAlert);
      Assert.Same(record, Assert.Single(engine.GetRecentAlerts()));

      engine.SetRuleEnabled(DiagnosticRules.CoolingWorse, false);
      Assert.Null(engine.Report(DiagnosticRules.CoolingWorse, DiagnosticSeverity.Warning, "x", "y"));
      Assert.Equal("false", settings.GetValue("alerts.cooling-worse.enabled", ""));
      engine.SetRuleEnabled(DiagnosticRules.CoolingWorse, true);
      engine.Enabled = false;
      Assert.Null(engine.Report(DiagnosticRules.CoolingWorse, DiagnosticSeverity.Warning, "x", "y"));
      Assert.Single(raised);
    }

    [Fact]
    public void RecordingReportComparesWithTheBaseline() {
      SimPc pc = new SimPc(40);
      CoolingReport report;
      using (CoolingSimulation sim = new CoolingSimulation(pc, Start)) {
        sim.Run(10);
        report = sim.Last;
      }
      ComponentHealth cpu = report.Components.First(c => c.Kind == CoolingComponentKind.Cpu);
      CoolingBandSummary baseline = cpu.Band(LoadBand.Heavy).Baseline!;
      Assert.False(double.IsNaN(baseline.Resistance));

      // A 15-minute render that runs 20 % hotter per watt than normal.
      int n = 900;
      double resistance = baseline.Resistance * 1.2;
      RecordedSensor Add(List<RecordedSensor> list, SimSensor sensor, Func<int, float> value) {
        RecordedSensor recorded = new RecordedSensor(sensor.Identifier.ToString(), sensor.Name,
          sensor.Hardware.Name, sensor.Hardware.HardwareType, sensor.SensorType);
        for (int i = 0; i < n; i++)
          recorded.values.Add(value(i));
        list.Add(recorded);
        return recorded;
      }
      List<RecordedSensor> sensors = new List<RecordedSensor>();
      Add(sensors, pc.CpuLoad, i => 100);
      Add(sensors, pc.CpuPower, i => 200);
      Add(sensors, pc.System1!, i => 24);
      Add(sensors, pc.CpuTemp, i => (float)(24 + resistance * 200));
      List<DateTime> times = Enumerable.Range(0, n).Select(i => Start.AddSeconds(i)).ToList();
      SensorRecording recording = new SensorRecording(times[0], times[n - 1], times, sensors, false, null, null);

      RecordingReport.Analysis analysis = RecordingReport.Analyze(recording, report);
      string line = Assert.Single(analysis.Observations, o => o.Contains("learned baseline"));
      Assert.Contains("processor ran 20 % hotter per watt than normal under heavy load", line);
      Assert.Contains("check for dust", line);
      Assert.DoesNotContain(RecordingReport.Analyze(recording).Observations, o => o.Contains("learned baseline"));
    }
  }
}
