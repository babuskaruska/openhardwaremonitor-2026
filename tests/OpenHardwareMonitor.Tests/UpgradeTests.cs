/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Energy;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Lighting;
using OpenHardwareMonitor.Hardware.Network;
using OpenHardwareMonitor.Hardware.Stress;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Every data file and the settings file as older versions wrote them
  /// (Fixtures/Upgrade/&lt;version&gt;, crafted from the serializers at those
  /// tags) must load in this version, keep their content through a save, and
  /// survive unknown fields, missing fields and a file from a newer version.
  /// When a format changes, add a fixture for the new version and keep the
  /// old ones: they are the promise that nothing is lost on an update.
  /// </summary>
  public class UpgradeTests {

    private static readonly DateTime Saved = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    internal static string Fixture(string version, string name) {
      string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Upgrade", version, name);
      Assert.True(File.Exists(path), "missing fixture " + path);
      return path;
    }

    /// <summary>Parses a file the way its store does and writes it again.</summary>
    private static byte[] RoundTrip(string name, byte[] data) {
      switch (name) {
        case "cooling-history.json":
          return CoolingStore.Serialize(CoolingStore.Deserialize(data), null, Saved);
        case "energy-history.json":
          return EnergyStore.Serialize(EnergyStore.Deserialize(data), Saved);
        case "energy-prices.json":
          return SpotPriceParser.SerializeCache(SpotPriceParser.DeserializeCache(data)!);
        case "drive-wear.json":
          return DriveWearHistory.Deserialize(data).Serialize(Saved);
        case "network-usage.json":
          return NetworkUsageHistory.Deserialize(data).Serialize(Saved);
        case "throttle-log.json":
          return ThrottleLogData.Deserialize(data).Serialize(Saved);
        case "stress-history.json":
          return StressHistoryStore.Serialize(StressHistoryStore.Parse(data));
        case "benchmarks.json":
          BenchmarkStore.Data b = BenchmarkStore.Parse(data);
          return BenchmarkStore.Serialize(b.Benchmarks, b.Drives);
      }
      throw new ArgumentException(name);
    }

    public static IEnumerable<object[]> DataFiles() {
      yield return new object[] { "v0.16.0", "cooling-history.json" };
      yield return new object[] { "v0.17.0", "cooling-history.json" };
      yield return new object[] { "v0.17.0", "energy-history.json" };
      yield return new object[] { "v0.17.0", "energy-prices.json" };
      yield return new object[] { "v0.17.0", "drive-wear.json" };
      yield return new object[] { "v0.17.0", "network-usage.json" };
      yield return new object[] { "v0.17.0", "throttle-log.json" };
      yield return new object[] { "v1.0.0-dev", "stress-history.json" };
      yield return new object[] { "v1.0.0-dev", "benchmarks.json" };
    }

    [Theory]
    [MemberData(nameof(DataFiles))]
    public void OldFilesSurviveRepeatedSaves(string version, string name) {
      byte[] original = File.ReadAllBytes(Fixture(version, name));
      byte[] first = RoundTrip(name, original);
      byte[] second = RoundTrip(name, first);
      byte[] third = RoundTrip(name, second);
      // Once saved by this version, saving again changes nothing: no field
      // is dropped a little more on every save.
      Assert.Equal(Encoding.UTF8.GetString(first), Encoding.UTF8.GetString(second));
      Assert.Equal(Encoding.UTF8.GetString(second), Encoding.UTF8.GetString(third));
      // And what the old file held is still there.
      AssertSameValues(JsonNode.Parse(original)!, JsonNode.Parse(first)!, "");
    }

    /// <summary>
    /// Every value of the old file is in the saved file, with the same value
    /// (numbers to 4 significant decimals, nulls may be left out), except the
    /// time of the save itself.
    /// </summary>
    private static void AssertSameValues(JsonNode old, JsonNode saved, string path) {
      switch (old) {
        case JsonObject o:
          JsonObject s = Assert.IsType<JsonObject>(saved);
          foreach (KeyValuePair<string, JsonNode?> pair in o) {
            if (path.Length == 0 && pair.Key == "saved")
              continue;
            if (pair.Value == null) {
              Assert.True(!s.ContainsKey(pair.Key) || s[pair.Key] == null, path + "/" + pair.Key + " should stay null");
              continue;
            }
            // An empty list may be left out.
            if (pair.Value is JsonArray empty && empty.Count == 0 && !s.ContainsKey(pair.Key))
              continue;
            Assert.True(s.ContainsKey(pair.Key), "lost " + path + "/" + pair.Key);
            AssertSameValues(pair.Value, s[pair.Key]!, path + "/" + pair.Key);
          }
          break;
        case JsonArray a:
          JsonArray sa = Assert.IsType<JsonArray>(saved);
          Assert.True(a.Count == sa.Count, "length of " + path + ": " + a.Count + " became " + sa.Count);
          for (int i = 0; i < a.Count; i++) {
            if (a[i] == null) {
              Assert.True(sa[i] == null, path + "[" + i + "] should stay null");
              continue;
            }
            AssertSameValues(a[i]!, sa[i]!, path + "[" + i + "]");
          }
          break;
        default:
          JsonValue v = old.AsValue();
          if (v.GetValueKind() == JsonValueKind.Number) {
            double expected = v.GetValue<double>();
            double actual = saved.AsValue().GetValue<double>();
            Assert.True(Math.Abs(expected - actual) <= Math.Max(1e-4, Math.Abs(expected) * 1e-6),
              path + ": " + expected + " became " + actual);
          } else {
            Assert.Equal(old.ToJsonString(), saved.ToJsonString());
          }
          break;
      }
    }

    // Adds an unknown field to every object, as a newer version might.
    private static void AddUnknownFields(JsonNode node) {
      if (node is JsonObject o) {
        foreach (JsonNode? child in o.Select(p => p.Value).ToList())
          if (child != null)
            AddUnknownFields(child);
        o["zzFromANewerVersion"] = new JsonObject { ["note"] = "ignored", ["values"] = new JsonArray(1, 2, 3) };
      } else if (node is JsonArray a) {
        foreach (JsonNode? child in a)
          if (child != null)
            AddUnknownFields(child);
      }
    }

    [Theory]
    [MemberData(nameof(DataFiles))]
    public void UnknownFieldsAreIgnored(string version, string name) {
      byte[] original = File.ReadAllBytes(Fixture(version, name));
      JsonNode node = JsonNode.Parse(original)!;
      AddUnknownFields(node);
      byte[] withExtras = Encoding.UTF8.GetBytes(node.ToJsonString());
      Assert.Equal(Encoding.UTF8.GetString(RoundTrip(name, original)),
        Encoding.UTF8.GetString(RoundTrip(name, withExtras)));
    }

    [Theory]
    [MemberData(nameof(DataFiles))]
    public void MissingTopLevelDatesStillLoad(string version, string name) {
      JsonObject node = (JsonObject)JsonNode.Parse(File.ReadAllBytes(Fixture(version, name)))!;
      node.Remove("saved");
      node.Remove("created");
      node.Remove("updated");
      byte[] saved = RoundTrip(name, Encoding.UTF8.GetBytes(node.ToJsonString()));
      Assert.NotEmpty(saved);
    }

    [Theory]
    [MemberData(nameof(DataFiles))]
    public void AFileFromANewerVersionIsRecognised(string version, string name) {
      JsonObject node = (JsonObject)JsonNode.Parse(File.ReadAllBytes(Fixture(version, name)))!;
      node["version"] = 99;
      byte[] newer = Encoding.UTF8.GetBytes(node.ToJsonString());
      if (name == "energy-prices.json") {
        // Only a cache of downloaded prices: not read, downloaded again.
        Assert.Null(SpotPriceParser.DeserializeCache(newer));
        return;
      }
      Exception ex = Assert.ThrowsAny<Exception>(() => RoundTrip(name, newer));
      Assert.Contains("NewerVersion", ex.GetType().Name);
    }

    // ---- content of each old file -----------------------------------------------------

    [Fact]
    public void CoolingHistoryFrom016KeepsComponentsDaysAndEvents() {
      CoolingHistory h = CoolingStore.Deserialize(File.ReadAllBytes(Fixture("v0.16.0", "cooling-history.json")));
      Assert.Equal(2, h.Components.Count);
      ComponentRecord cpu = h.Components[0];
      Assert.Equal("CPU Package", cpu.SensorName);
      Assert.Equal(2, cpu.Days.Count);
      Assert.Equal(CoolingVerdict.Good, cpu.LastVerdict);
      Assert.True(h.Components[1].BaselineFromUser);
      EventRecord e = Assert.Single(h.Events);
      Assert.Equal("Cleaned the dust filter", e.Note);
      Assert.True(double.IsNaN(e.Before["gpu:/nvidiagpu/0"].Rise[1]));
    }

    [Fact]
    public void EnergyHistoryFrom017KeepsHoursDaysAndCurrency() {
      EnergyHistory h = EnergyStore.Deserialize(File.ReadAllBytes(Fixture("v0.17.0", "energy-history.json")));
      Assert.Equal("EUR", h.Currency);
      Assert.Equal(2, h.Hours.Count);
      Assert.Equal(2, h.Days.Count);
      Assert.Equal(1450.7, h.Days[0].Wh, 3);
    }

    [Fact]
    public void DriveWearFrom017KeepsDaysWithGaps() {
      DriveWearHistory h = DriveWearHistory.Deserialize(File.ReadAllBytes(Fixture("v0.17.0", "drive-wear.json")));
      Assert.Equal(2, h.Drives.Count);
      Assert.Equal(3, h.Drives[0].Days.Count);
      Assert.True(double.IsNaN(h.Drives[0].Days[2].MaxTemperature));
      Assert.True(double.IsNaN(h.Drives[1].CapacityGigabytes));
    }

    [Fact]
    public void NetworkUsageFrom017KeepsAdaptersAndNotifications() {
      NetworkUsageHistory h = NetworkUsageHistory.Deserialize(File.ReadAllBytes(Fixture("v0.17.0", "network-usage.json")));
      Assert.Equal(2, h.Adapters.Count);
      Assert.Equal(new DateTime(2026, 11, 1), h.Notified80);
      Assert.Null(h.Notified100);
      Assert.Equal(5368709120d, h.Adapters[0].Days[0].Down);
    }

    [Fact]
    public void ThrottleLogFrom017KeepsEpisodes() {
      ThrottleLogData log = ThrottleLogData.Deserialize(File.ReadAllBytes(Fixture("v0.17.0", "throttle-log.json")));
      Assert.Equal(2, log.Episodes.Count);
      Assert.Equal("PL1", log.Episodes[0].Detail);
      Assert.Equal("game.exe", log.Episodes[0].App);
      Assert.True(double.IsNaN(log.Episodes[1].PeakPower));
    }

    [Fact]
    public void StressHistoryAndBenchmarksKeepEveryRun() {
      List<StressRunRecord> runs = StressHistoryStore.Parse(File.ReadAllBytes(Fixture("v1.0.0-dev", "stress-history.json")));
      Assert.Equal(2, runs.Count);
      Assert.Equal(StressOutcome.Failed, runs[1].Outcome);
      Assert.Equal("OHM-20261128-1800-ABCD", runs[0].CertificateId);
      BenchmarkStore.Data b = BenchmarkStore.Parse(File.ReadAllBytes(Fixture("v1.0.0-dev", "benchmarks.json")));
      Assert.Equal(2, b.Benchmarks.Count);
      Assert.True(double.IsNaN(b.Benchmarks[1].CpuMultiThreadScore));
      Assert.Single(b.Drives);
    }

    // ---- the settings file ---------------------------------------------------------------

    private static Dictionary<string, string> ReadXml(string path) {
      XmlDocument doc = new XmlDocument();
      doc.Load(path);
      Dictionary<string, string> values = new Dictionary<string, string>();
      foreach (XmlElement add in doc.GetElementsByTagName("add"))
        values[add.GetAttribute("key")] = add.GetAttribute("value");
      return values;
    }

    private static string TempDir() {
      string dir = Path.Combine(Path.GetTempPath(), "ohm-upgrade-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);
      return dir;
    }

    [Theory]
    [InlineData("v0.12.0")]
    [InlineData("v0.17.0")]
    public void EverySettingSurvivesLoadAndSave(string version) {
      string dir = TempDir();
      try {
        string path = Path.Combine(dir, "OpenHardwareMonitor.config");
        File.Copy(Fixture(version, "OpenHardwareMonitor.config"), path);
        Dictionary<string, string> before = ReadXml(path);

        PersistentSettings settings = new PersistentSettings();
        settings.Load(path);
        Assert.Null(settings.LoadProblem);
        settings.Save(path);
        settings.Save(path);

        Dictionary<string, string> after = ReadXml(path);
        // Settings of removed features (the 0.12 plot window) and of newer
        // versions are kept too, so going back and forth loses nothing.
        Assert.Equal(before.OrderBy(p => p.Key), after.OrderBy(p => p.Key));
        Assert.True(File.Exists(path + ".bak"), "the previous save is kept");
      } finally {
        Directory.Delete(dir, true);
      }
    }

    [Fact]
    public void FanCurvesProfilesCalibrationAndAlertsFrom012StillParse() {
      Dictionary<string, string> v = ReadXml(Fixture("v0.12.0", "OpenHardwareMonitor.config"));
      Assert.True(FanCurve.TryParse(v["/lpc/it8689e/0/control/1/curve"], out FanCurve? curve));
      Assert.Equal("/intelcpu/0/temperature/22", curve!.SourceSensorIdentifier);
      Assert.True(FanProfileEntry.TryParse(v["/lpc/it8689e/0/control/1/fanprofile/quiet"], out FanProfileEntry? profile));
      Assert.Equal(FanMode.Curve, profile!.Mode);
      Assert.True(FanCalibration.TryParse(v["/lpc/it8689e/0/control/1/fancalibration"], out FanCalibration? calibration));
      Assert.Equal(22f, calibration!.MinRunningDuty);
      Assert.True(FanPairing.TryParse(v["/lpc/it8689e/0/control/1/fanpairing"], out FanPairing? pairing));
      Assert.Equal("/lpc/it8689e/0/fan/1", pairing!.SpeedSensorIdentifier);
      Assert.True(CustomAlertRule.TryParse(v["alerts.custom.0"], out CustomAlertRule? rule));
      Assert.Equal(90f, rule!.Threshold);
    }

    [Fact]
    public void LightingProfilesAndAlertsFrom017StillParse() {
      string dir = TempDir();
      try {
        string path = Path.Combine(dir, "OpenHardwareMonitor.config");
        File.Copy(Fixture("v0.17.0", "OpenHardwareMonitor.config"), path);
        PersistentSettings settings = new PersistentSettings();
        settings.Load(path);
        LightingSettings lighting = new LightingSettings(settings);
        LightingProfile evening = Assert.Single(lighting.Profiles);
        Assert.Equal("Evening", evening.Name);
        Assert.Equal(LightingEffectKind.Breathing, evening.AllDevices.Kind);
        Assert.Equal(LightingReleaseMode.Restore, lighting.ReleaseMode);
        Assert.Equal(LightingEffectKind.Static, lighting.AllDevicesEffect.Kind);
        Assert.True(FanProfileEntry.TryParse(settings.GetValue("/nvidiagpu/0/control/0/fanprofile/balanced", ""),
          out FanProfileEntry? fixedSpeed));
        Assert.Equal(55f, fixedSpeed!.FixedDuty);
        for (int i = 0; i < 2; i++)
          Assert.True(CustomAlertRule.TryParse(settings.GetValue("alerts.custom." + i, ""), out _));
      } finally {
        Directory.Delete(dir, true);
      }
    }

    [Fact]
    public void AHalfWrittenSettingsFileFallsBackToTheOldBackupAndIsKept() {
      string dir = TempDir();
      try {
        string path = Path.Combine(dir, "OpenHardwareMonitor.config");
        // Versions before 1.0 moved the file to ".backup" and then wrote a new
        // one; a crash in between left a cut-off file next to the backup.
        File.Copy(Fixture("v0.17.0", "OpenHardwareMonitor.config"), path + ".backup");
        File.WriteAllText(path, "<?xml version=\"1.0\" encoding=\"utf-8\"?><configuration><appSet");

        PersistentSettings settings = new PersistentSettings();
        settings.Load(path);
        Assert.Equal("Evening", settings.GetValue("lighting.activeProfile", ""));
        Assert.Contains("previous save", settings.LoadProblem);
        // The damaged file was moved aside, not deleted; the backup is still there.
        Assert.Single(Directory.GetFiles(dir, "OpenHardwareMonitor.corrupt-*.config"));
        Assert.True(File.Exists(path + ".backup"));
      } finally {
        Directory.Delete(dir, true);
      }
    }

    [Fact]
    public void ASettingsFileThatCannotBeReadIsNeverReplacedWithDefaults() {
      string dir = TempDir();
      try {
        string path = Path.Combine(dir, "OpenHardwareMonitor.config");
        File.Copy(Fixture("v0.17.0", "OpenHardwareMonitor.config"), path);
        byte[] original = File.ReadAllBytes(path);
        PersistentSettings settings = new PersistentSettings();
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
          // Another program holds the file: the old code deleted it here.
          settings.Load(path);
          Assert.NotNull(settings.LoadProblem);
          Assert.False(settings.Contains("lighting.activeProfile"));
          // Nor may a save replace it while it cannot even be copied.
          Assert.ThrowsAny<IOException>(() => settings.Save(path));
        }
        Assert.Equal(original, File.ReadAllBytes(path));
        // Once it can be read, the save first sets a copy aside.
        settings.SetValue("theme", "1");
        settings.Save(path);
        string kept = Assert.Single(Directory.GetFiles(dir, "OpenHardwareMonitor.unread-*.config"));
        Assert.Equal(original, File.ReadAllBytes(kept));
      } finally {
        Directory.Delete(dir, true);
      }
    }
  }
}
