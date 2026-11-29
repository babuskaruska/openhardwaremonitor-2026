/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Network;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>Drive wear, network usage and the throttling log in diagnostics, Export for AI and alerts.</summary>
  public class ExtrasIntegrationTests {

    private static readonly DateTime Now = new DateTime(2026, 11, 29, 20, 0, 0, DateTimeKind.Utc);

    private static (SimComputer Computer, ThrottleReport Throttling, DriveWearReport Drives, NetworkUsageReport Usage) Build() {
      SimComputer computer = new SimComputer();
      SimHardware gpu = new SimHardware("Example GeForce GPU", HardwareType.GpuNvidia, "gpu-nvidia", "0");
      SimSensor thermal = gpu.Add("GPU Thermal Slowdown", SensorType.Limit);
      SimSensor temperature = gpu.Add("GPU Core", SensorType.Temperature);
      SimHardware drive = new SimHardware("Example NVMe SSD 1TB", HardwareType.HDD, "nvme", "0");
      SimSensor written = drive.Add("Total Bytes Written", SensorType.Data);
      SimSensor life = drive.Add("Remaining Life", SensorType.Level);
      SimHardware nic = new SimHardware("Ethernet", HardwareType.Network, "nic", "00000000-0000-0000-0000-000000000002");
      SimSensor down = nic.Add("Data Downloaded", SensorType.Data);
      SimSensor up = nic.Add("Data Uploaded", SensorType.Data);
      computer.Add(gpu);
      computer.Add(drive);
      computer.Add(nic);

      string directory = Path.Combine(Path.GetTempPath(), "ohm-extras-tests", Guid.NewGuid().ToString("N"));
      FanTestSettings settings = new FanTestSettings();
      DateTime now = Now.AddDays(-3);
      ThrottleLogService throttling = new ThrottleLogService(computer, settings, directory, () => now,
        TimeZoneInfo.Utc, () => "render.exe");
      DriveWearService drives = new DriveWearService(computer, settings, directory, () => now, TimeZoneInfo.Utc);
      NetworkUsageService usage = new NetworkUsageService(computer, settings, directory, () => now,
        () => Now.AddDays(-3).AddHours(-1), TimeZoneInfo.Utc);
      double gb = 20000, net = 0;
      for (int day = 0; day < 4; day++) {
        now = Now.Date.AddDays(day - 3).AddHours(17);
        for (int s = 0; s < 3600; s++) {
          thermal.Value = day == 3 && s < 300 ? 1 : 0;
          temperature.Value = 86;
          gb += 0.01;
          net += 0.001;
          written.Value = (float)gb;
          life.Value = 97;
          down.Value = (float)net;
          up.Value = (float)(net / 10);
          throttling.Sample();
          drives.Sample();
          usage.Sample();
          now = now.AddSeconds(1);
        }
      }
      try {
        return (computer, throttling.Evaluate(), drives.Evaluate(), usage.Evaluate());
      } finally {
        try {
          Directory.Delete(directory, true);
        } catch (IOException) {
        }
      }
    }

    private static DiagnosticSnapshot Capture(IComputer computer, ThrottleReport? throttling,
      DriveWearReport? drives, NetworkUsageReport? usage) {
      return DiagnosticSnapshot.Capture(computer, new DiagnosticCaptureOptions {
        Now = new DateTimeOffset(Now),
        ApplicationInfo = new DiagnosticApplicationInfo { Name = "Test", Version = "1.0" },
        SystemInfo = new DiagnosticSystemInfo { OsProductName = "Windows 11" },
        AccessInfo = new DiagnosticAccessInfo { Tier = AccessTier.Deep, BackendName = "PawnIO" },
        IncludeReport = false,
        Throttling = throttling,
        DriveWear = drives,
        NetworkUsage = usage
      });
    }

    [Fact]
    public void ExportForAiIncludesTheNewSections() {
      (SimComputer computer, ThrottleReport throttling, DriveWearReport drives, NetworkUsageReport usage) = Build();
      DiagnosticSnapshot snapshot = Capture(computer, throttling, drives, usage);
      string markdown = DiagnosticMarkdownWriter.ToMarkdown(snapshot);
      Assert.Contains("## Throttling log", markdown);
      Assert.Contains("GPU slowed by heat 5 min during 'render.exe'", markdown);
      Assert.Contains("## Drive wear (learned over time)", markdown);
      Assert.Contains("At your pace of", markdown);
      Assert.Contains("## Network data usage", markdown);

      using (JsonDocument json = JsonDocument.Parse(DiagnosticJsonWriter.ToUtf8Bytes(snapshot))) {
        JsonElement root = json.RootElement;
        Assert.Equal("thermal", root.GetProperty("throttling").GetProperty("today")[0].GetProperty("reason").GetString());
        Assert.Equal("good", root.GetProperty("driveWear").GetProperty("drives")[0].GetProperty("verdict").GetString());
        Assert.True(root.GetProperty("networkUsage").GetProperty("todayTotals").GetProperty("downloadedBytes").GetDouble() > 0);
      }

      DiagnosticSnapshot plain = Capture(computer, null, null, null);
      string text = DiagnosticMarkdownWriter.ToMarkdown(plain);
      Assert.DoesNotContain("Throttling log", text);
      Assert.DoesNotContain("Drive wear", text);
    }

    [Fact]
    public void HeatThrottlingBecomesANote() {
      (SimComputer computer, ThrottleReport throttling, _, _) = Build();
      DiagnosticSnapshot snapshot = Capture(computer, throttling, null, null);
      DiagnosticFinding finding = Assert.Single(snapshot.Findings, f => f.RuleId == DiagnosticRules.ThermalThrottling);
      Assert.Equal(DiagnosticSeverity.Info, finding.Severity);
      Assert.Contains("slowed by heat", finding.Explanation);
      Assert.Equal(86, finding.Evidence[0].Value);
    }

    [Fact]
    public void TheDataCapRuleCanBeSwitchedOff() {
      FanTestSettings settings = new FanTestSettings();
      AlertEngine engine = new AlertEngine(new FanTestComputer(), settings);
      Assert.Contains(AlertEngine.BuiltInRules, r => r.Id == DiagnosticRules.DataCap);
      Assert.NotNull(engine.Report(DiagnosticRules.DataCap, DiagnosticSeverity.Warning, "80 % of the data cap used",
        "400 GB of 500 GB."));
      engine.SetRuleEnabled(DiagnosticRules.DataCap, false);
      Assert.Null(engine.Report(DiagnosticRules.DataCap, DiagnosticSeverity.Warning, "x", "y"));
    }

    [Fact]
    public void NetworkUsageJsonIsTheApiShape() {
      (_, _, _, NetworkUsageReport usage) = Build();
      string json = Encoding.UTF8.GetString(NetworkUsageFormat.ToUtf8Bytes(usage));
      using (JsonDocument doc = JsonDocument.Parse(json)) {
        JsonElement root = doc.RootElement;
        foreach (string key in new[] { "todayTotals", "cycleTotals", "last30Days", "cap", "adapters", "daily", "cycle" })
          Assert.True(root.TryGetProperty(key, out _), key);
        Assert.Equal("Ethernet", root.GetProperty("adapters")[0].GetProperty("name").GetString());
      }
    }
  }
}
