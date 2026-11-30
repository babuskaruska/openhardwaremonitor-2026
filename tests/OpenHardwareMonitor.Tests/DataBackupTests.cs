/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using OpenHardwareMonitor.Hardware.Maintenance;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>Backup and restore of settings and learned data, in temporary folders only.</summary>
  public sealed class DataBackupTests : IDisposable {

    private readonly string root;
    private readonly string data;
    private readonly string other;

    public DataBackupTests() {
      root = Path.Combine(Path.GetTempPath(), "ohm-backup-tests-" + Guid.NewGuid().ToString("N"));
      data = Path.Combine(root, "data");
      other = Path.Combine(root, "other");
      Directory.CreateDirectory(data);
      Directory.CreateDirectory(other);
    }

    public void Dispose() {
      try {
        Directory.Delete(root, true);
      } catch (IOException) {
      }
    }

    private void Write(string folder, string name, string text) {
      string path = Path.Combine(folder, name);
      Directory.CreateDirectory(Path.GetDirectoryName(path)!);
      File.WriteAllText(path, text);
    }

    private void FillDataFolder() {
      Write(data, "OpenHardwareMonitor.config", "<configuration>settings</configuration>");
      Write(data, "cooling-history.json", "{\"cooling\":1}");
      Write(data, "energy-history.json", "{\"energy\":1}");
      Write(data, "energy-prices.json", "{\"prices\":1}");
      Write(data, "drive-wear.json", "{\"wear\":1}");
      Write(data, "network-usage.json", "{\"net\":1}");
      Write(data, "throttle-log.json", "{\"throttle\":1}");
      Write(data, "Certificates/cpu-60min.html", "<html>certificate</html>");
      // Left out: logs, crashes, reports, PawnIO modules, previous saves,
      // files moved aside and update markers.
      Write(data, "cooling-history.json.bak", "old");
      Write(data, "cooling-history.corrupt-20261101.json", "bad");
      Write(data, "OpenHardwareMonitor.exe.staged.json", "{}");
      Write(data, "Logs/app.log", "log");
      Write(data, "Crashes/crash.txt", "crash");
      Write(data, "Reports/report.txt", "report");
      Write(data, "PawnIOModules/IntelMSR.bin", "module");
      Write(data, "Backups/before-restore-1/OpenHardwareMonitor.config", "older");
    }

    [Fact]
    public void CollectsSettingsAndLearnedDataOnly() {
      FillDataFolder();
      Assert.Equal(new[] {
        "Certificates/cpu-60min.html", "cooling-history.json", "drive-wear.json", "energy-history.json",
        "energy-prices.json", "network-usage.json", "OpenHardwareMonitor.config", "throttle-log.json"
      }, DataBackup.CollectFiles(data));
    }

    [Theory]
    [InlineData("OpenHardwareMonitor.config", true)]
    [InlineData("benchmarks.json", true)]
    [InlineData("Certificates/gpu run (1).png", true)]
    [InlineData("manifest.json", false)]
    [InlineData("cooling-history.json.bak", false)]
    [InlineData("cooling-history.v3.json", false)]
    [InlineData("../evil.json", false)]
    [InlineData("..\\evil.json", false)]
    [InlineData("Logs/app.log", false)]
    [InlineData("Certificates/../OpenHardwareMonitor.config", false)]
    [InlineData("Certificates/sub/x.html", false)]
    [InlineData("C:/Windows/x.json", false)]
    [InlineData("PawnIOModules/IntelMSR.bin", false)]
    [InlineData("fans-under-control.txt", false)]
    [InlineData("panels/Desk panel.json", true)]
    [InlineData("panels/images/logo-1a2b3c4d.png", true)]
    [InlineData("panels/deleted/Old-20261101.json", false)]
    [InlineData("panels/images/../../OpenHardwareMonitor.config", false)]
    [InlineData("panels/../evil.json", false)]
    [InlineData("panels/images/x.svg", false)]
    [InlineData("panels/CON.json", false)]
    [InlineData("panels/sub/x.json", false)]
    public void IncludesOnlySafeNames(string name, bool included) {
      Assert.Equal(included, DataBackup.IsIncluded(name));
    }

    [Fact]
    public void RoundTripRestoresEveryFileAndKeepsASafetyCopy() {
      FillDataFolder();
      string zip = Path.Combine(other, "backup.zip");
      DateTimeOffset now = new DateTimeOffset(2026, 11, 29, 21, 0, 0, TimeSpan.Zero);
      DataBackupManifest created = DataBackup.Create(data, zip, "1.0.0", now);
      Assert.Equal(8, created.Files.Count);

      DataBackupManifest read = DataBackup.Read(zip);
      Assert.Equal("1.0.0", read.AppVersion);
      Assert.Equal(now, read.Created);
      Assert.Equal(created.Files.Select(f => f.Name), read.Files.Select(f => f.Name));
      Assert.True(read.TotalSize > 0);

      // Things change after the backup.
      Write(data, "OpenHardwareMonitor.config", "<configuration>changed</configuration>");
      Write(data, "cooling-history.json", "{\"cooling\":2}");
      Write(data, "benchmarks.json", "{\"new\":1}");
      Assert.Contains("OpenHardwareMonitor.config", DataBackup.WouldReplace(read, data));

      DataBackup.Stage(zip, data);
      Assert.True(DataBackup.HasPending(data));
      // Nothing is replaced until the next start.
      Assert.Equal("{\"cooling\":2}", File.ReadAllText(Path.Combine(data, "cooling-history.json")));

      DataRestoreResult? result = DataBackup.ApplyPending(data, new DateTime(2026, 11, 30, 9, 15, 0));
      Assert.NotNull(result);
      Assert.Equal(8, result!.Restored);
      Assert.False(DataBackup.HasPending(data));
      Assert.False(Directory.Exists(Path.Combine(data, DataBackup.PendingFolder)));

      Assert.Equal("<configuration>settings</configuration>",
        File.ReadAllText(Path.Combine(data, "OpenHardwareMonitor.config")));
      Assert.Equal("{\"cooling\":1}", File.ReadAllText(Path.Combine(data, "cooling-history.json")));
      Assert.Equal("<html>certificate</html>", File.ReadAllText(Path.Combine(data, "Certificates", "cpu-60min.html")));
      // A file the backup does not have stays.
      Assert.Equal("{\"new\":1}", File.ReadAllText(Path.Combine(data, "benchmarks.json")));
      // The stale previous save would otherwise be a fallback to the old data.
      Assert.False(File.Exists(Path.Combine(data, "cooling-history.json.bak")));

      string safety = result.SafetyFolder!;
      Assert.Equal(Path.Combine(data, "Backups", "before-restore-20261130-091500"), safety);
      Assert.Equal("<configuration>changed</configuration>",
        File.ReadAllText(Path.Combine(safety, "OpenHardwareMonitor.config")));
      Assert.Equal("{\"cooling\":2}", File.ReadAllText(Path.Combine(safety, "cooling-history.json")));
      Assert.Equal("old", File.ReadAllText(Path.Combine(safety, "cooling-history.json.bak")));
      // Logs and modules are untouched.
      Assert.Equal("log", File.ReadAllText(Path.Combine(data, "Logs", "app.log")));
      Assert.Equal("module", File.ReadAllText(Path.Combine(data, "PawnIOModules", "IntelMSR.bin")));
    }

    [Fact]
    public void ThePanelsTheUserDesignedAreBackedUpAndRestored() {
      Write(data, "OpenHardwareMonitor.config", "<configuration/>");
      Write(data, "panels/Desk.json", "{\"panel\":1}");
      Write(data, "panels/images/logo-1a2b3c4d.png", "png");
      Write(data, "panels/deleted/Old-20261101.json", "{\"old\":1}");
      Assert.Equal(new[] { "OpenHardwareMonitor.config", "panels/Desk.json", "panels/images/logo-1a2b3c4d.png" },
        DataBackup.CollectFiles(data));

      string zip = Path.Combine(other, "backup.zip");
      DataBackup.Create(data, zip, "1.0.0", DateTimeOffset.Now);
      Directory.Delete(Path.Combine(data, "panels"), true);
      DataBackup.Stage(zip, data);
      DataRestoreResult? result = DataBackup.ApplyPending(data, DateTime.Now);
      Assert.Equal(3, result!.Restored);
      Assert.Equal("{\"panel\":1}", File.ReadAllText(Path.Combine(data, "panels", "Desk.json")));
      Assert.Equal("png", File.ReadAllText(Path.Combine(data, "panels", "images", "logo-1a2b3c4d.png")));
    }

    [Fact]
    public void BackupLeavesOutLogsAndModules() {
      FillDataFolder();
      string zip = Path.Combine(other, "backup.zip");
      DataBackup.Create(data, zip, "1.0.0", DateTimeOffset.UtcNow);
      using (ZipArchive archive = ZipFile.OpenRead(zip)) {
        string[] names = archive.Entries.Select(e => e.FullName).ToArray();
        Assert.Contains(DataBackup.ManifestName, names);
        Assert.DoesNotContain(names, n => n.Contains("Logs") || n.Contains("Crashes") ||
          n.Contains("PawnIO") || n.Contains("Reports") || n.Contains("Backups") || n.EndsWith(".bak"));
      }
      Assert.False(File.Exists(zip + ".tmp"));
    }

    [Fact]
    public void NothingToBackUpIsAClearError() {
      DataBackupException ex = Assert.Throws<DataBackupException>(() =>
        DataBackup.Create(data, Path.Combine(other, "b.zip"), "1.0.0", DateTimeOffset.UtcNow));
      Assert.Contains("nothing to back up", ex.Message);
    }

    [Fact]
    public void ApplyWithoutPendingDoesNothing() {
      FillDataFolder();
      Assert.Null(DataBackup.ApplyPending(data, DateTime.Now));
      // A half-staged folder without the ready marker is dropped, not applied.
      Write(data, DataBackup.PendingFolder + "/OpenHardwareMonitor.config", "half");
      Assert.Null(DataBackup.ApplyPending(data, DateTime.Now));
      Assert.Equal("<configuration>settings</configuration>",
        File.ReadAllText(Path.Combine(data, "OpenHardwareMonitor.config")));
      Assert.False(Directory.Exists(Path.Combine(data, DataBackup.PendingFolder)));
    }

    // ---- validation ---------------------------------------------------------------

    private string MakeZip(params (string Name, string Text)[] entries) {
      string zip = Path.Combine(other, Guid.NewGuid().ToString("N") + ".zip");
      using (ZipArchive archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        foreach ((string name, string text) in entries) {
          ZipArchiveEntry entry = archive.CreateEntry(name);
          using (Stream stream = entry.Open()) {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
          }
        }
      return zip;
    }

    private static string Manifest(string files, string format = "ohm-backup", int version = 1) {
      return "{\"format\":\"" + format + "\",\"version\":" + version + ",\"app\":\"1.0.0\"," +
        "\"created\":\"2026-11-29T21:00:00Z\",\"files\":[" + files + "]}";
    }

    private static string Entry(string name, string text) {
      byte[] bytes = Encoding.UTF8.GetBytes(text);
      string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
      return "{\"name\":\"" + name + "\",\"size\":" + bytes.Length + ",\"sha256\":\"" + hash + "\"}";
    }

    [Fact]
    public void HandMadeValidBackupIsAccepted() {
      string zip = MakeZip((DataBackup.ManifestName, Manifest(Entry("drive-wear.json", "{}"))), ("drive-wear.json", "{}"));
      Assert.Single(DataBackup.Read(zip).Files);
    }

    [Fact]
    public void RejectsAnythingThatIsNotABackup() {
      string notZip = Path.Combine(other, "x.zip");
      File.WriteAllText(notZip, "plain text");
      Assert.Throws<DataBackupException>(() => DataBackup.Read(notZip));
      Assert.Throws<DataBackupException>(() => DataBackup.Read(MakeZip(("drive-wear.json", "{}"))));
      Assert.Throws<DataBackupException>(() => DataBackup.Read(MakeZip(
        (DataBackup.ManifestName, Manifest(Entry("drive-wear.json", "{}"), "other-app")), ("drive-wear.json", "{}"))));
      Assert.Throws<DataBackupException>(() => DataBackup.Read(MakeZip((DataBackup.ManifestName, "{not json"))));
      Assert.Throws<DataBackupException>(() => DataBackup.Read(MakeZip((DataBackup.ManifestName, Manifest("")))));
    }

    [Fact]
    public void RejectsNewerFormat() {
      string zip = MakeZip((DataBackup.ManifestName, Manifest(Entry("drive-wear.json", "{}"),
        version: DataBackup.FormatVersion + 1)), ("drive-wear.json", "{}"));
      Assert.Contains("newer version", Assert.Throws<DataBackupException>(() => DataBackup.Read(zip)).Message);
    }

    private static int ManifestVersion(string zip) {
      using ZipArchive archive = ZipFile.OpenRead(zip);
      using Stream stream = archive.GetEntry(DataBackup.ManifestName)!.Open();
      using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(stream);
      return doc.RootElement.GetProperty("version").GetInt32();
    }

    [Fact]
    public void OnlyBackupsWithHistoryOrPanelsAreWrittenAsVersion2() {
      // 1.0.1 reads version 1 and says "made by a newer version" for 2, which
      // is what it should say for files it does not know.
      Write(data, "OpenHardwareMonitor.config", "<configuration/>");
      Write(data, "drive-wear.json", "{}");
      string plain = Path.Combine(other, "plain.zip");
      DataBackup.Create(data, plain, "1.0.0", DateTimeOffset.Now);
      Assert.Equal(1, ManifestVersion(plain));

      Write(data, "panels/Desk.json", "{}");
      string withPanels = Path.Combine(other, "panels.zip");
      DataBackup.Create(data, withPanels, "1.0.0", DateTimeOffset.Now);
      Assert.Equal(2, ManifestVersion(withPanels));
      Assert.Equal(3, DataBackup.Read(withPanels).Files.Count);   // and this version reads it

      Assert.Equal(2, DataBackup.VersionFor(new[] { "OpenHardwareMonitor.config", "history/series.json" }));
      Assert.Equal(1, DataBackup.VersionFor(new[] { "OpenHardwareMonitor.config", "Certificates/a.html" }));
    }

    [Fact]
    public void Version1BackupsAreStillRead() {
      string zip = MakeZip((DataBackup.ManifestName, Manifest(Entry("drive-wear.json", "{}"), version: 1)),
        ("drive-wear.json", "{}"));
      Assert.Single(DataBackup.Read(zip).Files);
    }

    [Fact]
    public void RejectsTamperedOrIncompleteFiles() {
      Assert.Contains("checksum", Assert.Throws<DataBackupException>(() => DataBackup.Read(MakeZip(
        (DataBackup.ManifestName, Manifest(Entry("drive-wear.json", "{}"))), ("drive-wear.json", "[]")))).Message);
      Assert.Contains("wrong size", Assert.Throws<DataBackupException>(() => DataBackup.Read(MakeZip(
        (DataBackup.ManifestName, Manifest(Entry("drive-wear.json", "{}"))), ("drive-wear.json", "{ }")))).Message);
      Assert.Contains("missing", Assert.Throws<DataBackupException>(() => DataBackup.Read(MakeZip(
        (DataBackup.ManifestName, Manifest(Entry("drive-wear.json", "{}")))))).Message);
      Assert.Contains("does not list", Assert.Throws<DataBackupException>(() => DataBackup.Read(MakeZip(
        (DataBackup.ManifestName, Manifest(Entry("drive-wear.json", "{}"))), ("drive-wear.json", "{}"),
        ("extra.json", "{}")))).Message);
    }

    [Fact]
    public void RejectsPathsOutsideTheDataFolder() {
      foreach (string name in new[] { "../evil.json", "Logs/app.log", "Certificates/../x.json", "a/b.json" }) {
        string zip = MakeZip((DataBackup.ManifestName, Manifest(Entry(name, "{}"))), (name, "{}"));
        Assert.Throws<DataBackupException>(() => DataBackup.Stage(zip, data));
        Assert.False(Directory.Exists(Path.Combine(data, DataBackup.PendingFolder)));
      }
      Assert.False(File.Exists(Path.Combine(root, "evil.json")));
    }

    [Fact]
    public void FailedStageLeavesNothingPending() {
      FillDataFolder();
      string zip = MakeZip((DataBackup.ManifestName, Manifest(Entry("drive-wear.json", "{}") + "," +
        Entry("energy-history.json", "{}"))), ("drive-wear.json", "{}"), ("energy-history.json", "tampered"));
      Assert.Throws<DataBackupException>(() => DataBackup.Stage(zip, data));
      Assert.False(DataBackup.HasPending(data));
      Assert.Null(DataBackup.ApplyPending(data, DateTime.Now));
      Assert.Equal("{\"wear\":1}", File.ReadAllText(Path.Combine(data, "drive-wear.json")));
    }

    [Fact]
    public void CancelDropsAStagedRestore() {
      FillDataFolder();
      string zip = Path.Combine(other, "b.zip");
      DataBackup.Create(data, zip, "1.0.0", DateTimeOffset.UtcNow);
      DataBackup.Stage(zip, data);
      DataBackup.CancelPending(data);
      Assert.False(DataBackup.HasPending(data));
    }

    [Fact]
    public void SuggestedNameHasTheDate() {
      Assert.Equal("OpenHardwareMonitor-backup-2026-11-29.zip",
        DataBackup.SuggestedFileName(new DateTime(2026, 11, 29)));
    }
  }
}
