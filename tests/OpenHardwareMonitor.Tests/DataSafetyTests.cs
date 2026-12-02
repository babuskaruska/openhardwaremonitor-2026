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
using System.Security.Cryptography;
using System.Threading;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Stress;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Nothing may be lost: atomic writes with a backup, files set aside
  /// rather than overwritten or deleted, portable mode, safety backups
  /// before an update, and update roll-back leaving the data alone. Temp
  /// folders only.
  /// </summary>
  public sealed class DataSafetyTests : IDisposable {

    private readonly string root;

    public DataSafetyTests() {
      root = Path.Combine(Path.GetTempPath(), "ohm-datasafety-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(root);
    }

    public void Dispose() {
      try {
        Directory.Delete(root, true);
      } catch (IOException) {
      } catch (UnauthorizedAccessException) {
      }
    }

    private string Write(string relative, string text) {
      string path = Path.Combine(root, relative);
      Directory.CreateDirectory(Path.GetDirectoryName(path)!);
      File.WriteAllText(path, text);
      return path;
    }

    private static string NewerStressFile(string marker) {
      return "{\"format\":\"ohm-stress-history\",\"version\":7,\"runs\":[],\"note\":\"" + marker + "\"}";
    }

    private static StressRunRecord Run() {
      return new StressRunRecord {
        StartedUtc = new DateTime(2026, 11, 29, 10, 0, 0, DateTimeKind.Utc), Kind = StressKind.Cpu,
        Outcome = StressOutcome.Passed, AppVersion = "1.0.0", CpuName = "Test CPU",
        PlannedDuration = TimeSpan.FromMinutes(10), ActualDuration = TimeSpan.FromMinutes(10)
      };
    }

    // ---- atomic writes and files set aside ---------------------------------------------

    [Fact]
    public void AnAtomicWriteKeepsThePreviousFileAsBak() {
      string path = Path.Combine(root, "x.json");
      SafeFile.WriteAtomic(path, new byte[] { 1 });
      SafeFile.WriteAtomic(path, new byte[] { 2 });
      Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(path));
      Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(path + ".bak"));
      Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void FilesSetAsideNeverReplaceEarlierOnes() {
      string path = Write("cooling-history.json", "first");
      Assert.Equal("cooling-history.v2.json", SafeFile.MoveAside(path, ".v2"));
      Write("cooling-history.json", "second");
      Assert.Equal("cooling-history.v2-2.json", SafeFile.MoveAside(path, ".v2"));
      Assert.Equal("first", File.ReadAllText(Path.Combine(root, "cooling-history.v2.json")));
      Assert.Equal("second", File.ReadAllText(Path.Combine(root, "cooling-history.v2-2.json")));
    }

    [Fact]
    public void ANewerFileAndItsNewerBackupAreBothKept() {
      // A roll-back to an older version: the newer version had saved twice,
      // so the file and its .bak are both in the newer format.
      string path = Write(StressHistoryStore.FileName, NewerStressFile("latest"));
      Write(StressHistoryStore.FileName + ".bak", NewerStressFile("previous"));
      StressHistoryStore store = new StressHistoryStore(path);
      Assert.Contains("newer version", store.LoadProblem);
      store.Add(Run());

      string[] kept = Directory.GetFiles(root, "stress-history.v7*.json").Select(File.ReadAllText).ToArray();
      Assert.Equal(2, kept.Length);
      Assert.Contains(kept, t => t.Contains("latest"));
      Assert.Contains(kept, t => t.Contains("previous"));
    }

    [Fact]
    public void GoingBackTwiceKeepsBothNewerFiles() {
      string path = Write(StressHistoryStore.FileName, NewerStressFile("first time"));
      new StressHistoryStore(path).Add(Run());
      // Updated again, then rolled back again.
      File.WriteAllText(path, NewerStressFile("second time"));
      new StressHistoryStore(path).Add(Run());

      string[] kept = Directory.GetFiles(root, "stress-history.v7*.json").Select(File.ReadAllText).ToArray();
      Assert.Contains(kept, t => t.Contains("first time"));
      Assert.Contains(kept, t => t.Contains("second time"));
    }

    [Fact]
    public void ADamagedFileIsSetAsideNotDeleted() {
      string path = Write(StressHistoryStore.FileName, "{ not json");
      StressHistoryStore store = new StressHistoryStore(path);
      Assert.Contains("damaged", store.LoadProblem);
      string kept = Assert.Single(Directory.GetFiles(root, "stress-history.corrupt-*.json"));
      Assert.Equal("{ not json", File.ReadAllText(kept));
    }

    [Fact]
    public void AFileThatCouldNotBeReadIsNotOverwrittenBlindly() {
      string path = Path.Combine(root, StressHistoryStore.FileName);
      File.WriteAllBytes(path, StressHistoryStore.Serialize(new[] { Run(), Run() }));
      byte[] original = File.ReadAllBytes(path);
      using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
        StressHistoryStore store = new StressHistoryStore(path);
        Assert.Contains("could not be read", store.LoadProblem);
        Assert.Empty(store.Runs);
        // The save fails quietly; the run stays in memory.
        store.Add(Run());
      }
      Assert.Equal(original, File.ReadAllBytes(path));

      StressHistoryStore again = new StressHistoryStore(path);
      Assert.Equal(2, again.Runs.Count);
    }

    [Fact]
    public void AfterAFailedReadTheFirstSaveSetsACopyAside() {
      string path = Path.Combine(root, "benchmarks.json");
      File.WriteAllText(path, "{\"format\":\"ohm-benchmarks\",\"version\":1,\"benchmarks\":[],\"drives\":[]}");
      byte[] original = File.ReadAllBytes(path);
      SafeFile.MarkUnread(path);
      SafeFile.WriteAtomic(path, new byte[] { 42 });
      string kept = Assert.Single(Directory.GetFiles(root, "benchmarks.unread-*.json"));
      Assert.Equal(original, File.ReadAllBytes(kept));
      Assert.False(SafeFile.IsMarkedUnread(path));
      // Only once: the next save is an ordinary one.
      SafeFile.WriteAtomic(path, new byte[] { 43 });
      Assert.Single(Directory.GetFiles(root, "benchmarks.unread-*.json"));
    }

    [Fact]
    public void CoolingHistoryFromANewerVersionAndItsBackupAreBothKept() {
      string path = Write(CoolingHealthService.FileName, "{\"format\":\"ohm-cooling-history\",\"version\":5,\"n\":1}");
      Write(CoolingHealthService.FileName + ".bak", "{\"format\":\"ohm-cooling-history\",\"version\":5,\"n\":0}");
      CoolingHealthService service = new CoolingHealthService(new SimComputer(), new FanTestSettings(), root,
        () => new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc), TimeZoneInfo.Utc);
      service.Load();
      Assert.True(service.Save());
      string[] kept = Directory.GetFiles(root, "cooling-history.v5*.json").Select(File.ReadAllText).ToArray();
      Assert.Contains(kept, t => t.Contains("\"n\":1"));
      Assert.Contains(kept, t => t.Contains("\"n\":0"));
    }

    [Fact]
    public void SettingsFromANewerVersionAreCopiedBeforeAnOlderOneUsesThem() {
      string config = Write("OpenHardwareMonitor.config", "<configuration><appSettings /></configuration>");
      FanTestSettings settings = new FanTestSettings();
      settings.SetValue(SettingsVersionGuard.LastVersionKey, "1.1.0");
      DateTime now = new DateTime(2026, 11, 29, 12, 0, 0);
      string? kept = SettingsVersionGuard.Check(settings, config, "1.0.0", root, now);
      Assert.NotNull(kept);
      Assert.Equal(File.ReadAllText(config), File.ReadAllText(kept!));
      Assert.StartsWith("settings-from-1.1.0-", Path.GetFileName(kept));
      Assert.Equal("1.0.0", settings.GetValue(SettingsVersionGuard.LastVersionKey, ""));
      // The same or an older version: nothing to keep.
      Assert.Null(SettingsVersionGuard.Check(settings, config, "1.0.0", root, now));
      Assert.Null(SettingsVersionGuard.Check(settings, config, "1.2.0", root, now));
      Assert.Equal("1.2.0", settings.GetValue(SettingsVersionGuard.LastVersionKey, ""));
    }

    // ---- update and roll-back leave the data alone ------------------------------------

    private static Dictionary<string, string> Hashes(string folder) {
      Dictionary<string, string> hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
        hashes[Path.GetRelativePath(folder, file)] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
      return hashes;
    }

    [Fact]
    public void UpdateAndRollBackNeverTouchTheDataFolders() {
      string program = Path.Combine(root, "program");
      string data = Path.Combine(program, AppDataPaths.PortableFolderName);
      string installed = Path.Combine(root, "localappdata", "OpenHardwareMonitor");
      foreach (string folder in new[] { data, installed }) {
        Directory.CreateDirectory(Path.Combine(folder, "Certificates"));
        File.WriteAllText(Path.Combine(folder, "OpenHardwareMonitor.config"), "<configuration />");
        File.WriteAllText(Path.Combine(folder, "cooling-history.json"), "{}");
        File.WriteAllText(Path.Combine(folder, "cooling-history.json.bak"), "{}");
        File.WriteAllText(Path.Combine(folder, "stress-history.json"), "{}");
        File.WriteAllText(Path.Combine(folder, "Certificates", "OHM-1.json"), "{}");
      }
      File.WriteAllText(Path.Combine(program, AppDataPaths.PortableMarkerName), "[Portable]");
      string exe = Path.Combine(program, UpdateInstaller.ExecutableName);
      File.WriteAllText(exe, "old");
      Dictionary<string, string> dataBefore = Hashes(data), installedBefore = Hashes(installed);

      // Install, three failed starts, roll-back, clean-up.
      File.WriteAllText(exe + ".download", "new");
      UpdateInstaller.Replace(exe + ".download", exe);
      for (int i = 0; i < UpdateInstaller.MaxUnconfirmedStarts; i++)
        Assert.NotEqual(PendingUpdateState.RolledBack, UpdateInstaller.CheckPendingUpdate(exe));
      Assert.Equal(PendingUpdateState.RolledBack, UpdateInstaller.CheckPendingUpdate(exe));
      UpdateInstaller.CleanUp(exe);
      Assert.Equal("old", File.ReadAllText(exe));

      // And an update that works.
      File.WriteAllText(exe + ".download", "newer");
      UpdateInstaller.Replace(exe + ".download", exe);
      UpdateInstaller.CheckPendingUpdate(exe);
      UpdateInstaller.ConfirmUpdate(exe);
      UpdateInstaller.CleanUp(exe);

      Assert.Equal(dataBefore, Hashes(data));
      Assert.Equal(installedBefore, Hashes(installed));
      Assert.True(File.Exists(Path.Combine(program, AppDataPaths.PortableMarkerName)));
    }

    // ---- safety backups before an update --------------------------------------------

    private string FillData(string folder) {
      Directory.CreateDirectory(Path.Combine(folder, "Certificates"));
      File.WriteAllText(Path.Combine(folder, "OpenHardwareMonitor.config"), "<configuration />");
      File.WriteAllText(Path.Combine(folder, "stress-history.json"), "{\"runs\":1}");
      File.WriteAllText(Path.Combine(folder, "benchmarks.json"), "{\"b\":1}");
      File.WriteAllText(Path.Combine(folder, "Certificates", "OHM-20261129-ABCD.json"), "{}");
      File.WriteAllText(Path.Combine(folder, "Certificates", "OHM-20261129-ABCD.png"), "png");
      return folder;
    }

    [Fact]
    public void BackupsTakeStressHistoryBenchmarksAndCertificates() {
      string data = FillData(Path.Combine(root, "Data"));
      List<string> names = DataBackup.CollectFiles(data);
      Assert.Contains("stress-history.json", names);
      Assert.Contains("benchmarks.json", names);
      Assert.Contains("Certificates/OHM-20261129-ABCD.json", names);
      Assert.Contains("Certificates/OHM-20261129-ABCD.png", names);
    }

    [Fact]
    public void ASafetyBackupIsTakenBeforeAnUpdateAndOnlyTheLastThreeAreKept() {
      string data = FillData(Path.Combine(root, "Data"));
      DateTimeOffset start = new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);
      string? first = null;
      for (int i = 0; i < 5; i++) {
        string? made = DataBackup.CreateSafetyBackup(data, "1.0.0", start.AddMinutes(i));
        Assert.NotNull(made);
        first ??= made;
      }
      List<string> kept = DataBackup.SafetyBackups(Path.Combine(data, DataBackup.SafetyRoot));
      Assert.Equal(DataBackup.SafetyBackupsKept, kept.Count);
      Assert.EndsWith("before-update-20261129-100400.zip", kept[0]);
      Assert.False(File.Exists(first));
      DataBackupManifest manifest = DataBackup.Read(kept[0]);
      Assert.Contains(manifest.Files, f => f.Name == "stress-history.json");
      Assert.Contains(manifest.Files, f => f.Name == "Certificates/OHM-20261129-ABCD.png");
      // The backups themselves are not backed up again.
      Assert.DoesNotContain(DataBackup.CollectFiles(data), n => n.StartsWith("Backups", StringComparison.Ordinal));
    }

    [Fact]
    public void NoSafetyBackupOfAnEmptyFolder() {
      Assert.Null(DataBackup.CreateSafetyBackup(Path.Combine(root, "empty"), "1.0.0", DateTimeOffset.Now));
    }

    // ---- portable mode ------------------------------------------------------------------

    [Fact]
    public void TheDataFolderIsChosenInOrder() {
      string exe = Path.Combine(root, "usb");
      string local = Path.Combine(root, "local");
      Directory.CreateDirectory(exe);
      (string path, DataFolderMode mode) = AppDataPaths.Resolve(null, exe, local, File.Exists, Directory.Exists);
      Assert.Equal(DataFolderMode.Standard, mode);
      Assert.Equal(Path.Combine(local, "OpenHardwareMonitor"), path);

      // A bare Data folder (common in a download folder) is not enough.
      Directory.CreateDirectory(Path.Combine(exe, "Data"));
      Assert.Equal(DataFolderMode.Standard, AppDataPaths.Resolve(null, exe, local, File.Exists, Directory.Exists).Mode);
      // A Data folder that holds the settings is.
      File.WriteAllText(Path.Combine(exe, "Data", "OpenHardwareMonitor.config"), "<configuration />");
      (path, mode) = AppDataPaths.Resolve(null, exe, local, File.Exists, Directory.Exists);
      Assert.Equal(DataFolderMode.Portable, mode);
      Assert.Equal(Path.Combine(exe, "Data"), path);
      // So is portable.ini alone.
      File.Delete(Path.Combine(exe, "Data", "OpenHardwareMonitor.config"));
      File.WriteAllText(Path.Combine(exe, "portable.ini"), "");
      Assert.Equal(DataFolderMode.Portable, AppDataPaths.Resolve(null, exe, local, File.Exists, Directory.Exists).Mode);
      // The override still wins.
      string custom = Path.Combine(root, "custom");
      (path, mode) = AppDataPaths.Resolve(custom, exe, local, File.Exists, Directory.Exists);
      Assert.Equal(DataFolderMode.Overridden, mode);
      Assert.Equal(custom, path);
    }

    [Fact]
    public void MakingPortableCopiesTheDataAndLeavesTheOriginal() {
      string source = FillData(Path.Combine(root, "local", "OpenHardwareMonitor"));
      File.WriteAllText(Path.Combine(source, "cooling-history.json"), "{\"c\":1}");
      Directory.CreateDirectory(Path.Combine(source, "Logs"));
      File.WriteAllText(Path.Combine(source, "Logs", "app.log"), "log");
      Directory.CreateDirectory(Path.Combine(source, "PawnIOModules"));
      File.WriteAllText(Path.Combine(source, "PawnIOModules", "x.bin"), "module");
      File.WriteAllText(Path.Combine(source, "energy-history.json.tmp"), "half");
      string exe = Path.Combine(root, "usb");
      Directory.CreateDirectory(Path.Combine(exe, "Data"));
      // Something already in the Data folder is kept, not overwritten.
      File.WriteAllText(Path.Combine(exe, "Data", "cooling-history.json"), "{\"c\":0}");
      Dictionary<string, string> before = Hashes(source);

      int copied = PortableMode.MakePortable(source, exe, new DateTime(2026, 11, 29, 12, 0, 0));
      Assert.True(copied >= 7);
      string data = Path.Combine(exe, "Data");
      Assert.Equal("{\"c\":1}", File.ReadAllText(Path.Combine(data, "cooling-history.json")));
      Assert.Equal("{\"c\":0}", File.ReadAllText(Path.Combine(data, "Backups", "before-portable-20261129-120000",
        "cooling-history.json")));
      Assert.True(File.Exists(Path.Combine(data, "Certificates", "OHM-20261129-ABCD.png")));
      Assert.True(File.Exists(Path.Combine(data, "Logs", "app.log")));
      Assert.False(Directory.Exists(Path.Combine(data, "PawnIOModules")));
      Assert.False(File.Exists(Path.Combine(data, "energy-history.json.tmp")));
      Assert.True(File.Exists(Path.Combine(exe, AppDataPaths.PortableMarkerName)));
      Assert.Equal(before, Hashes(source));
      Assert.Equal(DataFolderMode.Portable,
        AppDataPaths.Resolve(null, exe, Path.Combine(root, "local"), File.Exists, Directory.Exists).Mode);
      // A backup in portable mode takes the same files.
      Assert.Contains("stress-history.json", DataBackup.CollectFiles(data));

      Assert.Equal("OHM Bench is already portable.", PortableMode.Problem(exe, data));
    }

    [Fact]
    public void PortableModeNeedsAWritableFolder() {
      string missing = Path.Combine(root, "missing");
      Assert.NotNull(PortableMode.Problem(missing, Path.Combine(root, "local")));
      Assert.False(PortableMode.CanWrite(missing));
      Assert.True(PortableMode.CanWrite(root));
      Assert.Throws<PortableModeException>(() =>
        PortableMode.MakePortable(Path.Combine(root, "local"), missing, DateTime.Now));
      Assert.False(File.Exists(Path.Combine(missing, AppDataPaths.PortableMarkerName)));
      string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
      if (programFiles.Length > 0)
        Assert.True(PortableMode.IsUnderProgramFiles(Path.Combine(programFiles, "Open Hardware Monitor")));
      Assert.False(PortableMode.IsUnderProgramFiles(root));
    }
  }

  // ---- safe mode: global state, so these never run beside other tests ----------------------

  [CollectionDefinition(Name, DisableParallelization = true)]
  public sealed class SafeModeCollection {
    public const string Name = "Safe mode (global state)";
  }

  [Collection(SafeModeCollection.Name)]
  public sealed class SafeModeTests : IDisposable {

    private readonly string root;
    private DateTime now = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

    public SafeModeTests() {
      root = Path.Combine(Path.GetTempPath(), "ohm-safemode-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(root);
      SafeMode.Deactivate();
    }

    public void Dispose() {
      SafeMode.Deactivate();
      SafeMode.GroupOpening = null;
      try {
        Directory.Delete(root, true);
      } catch (IOException) {
      }
    }

    private SessionMarker Marker() {
      return new SessionMarker(root, () => now);
    }

    [Fact]
    public void CleanExitsNeverLeadToSafeMode() {
      for (int i = 0; i < 5; i++) {
        SessionCheck check = Marker().Begin();
        Assert.False(check.PreviousUnclean);
        Assert.False(check.ShouldStartSafe);
        Marker().EndClean();
        now = now.AddMinutes(1);
      }
    }

    [Fact]
    public void RepeatedUncleanStartsInAShortTimeLeadToSafeMode() {
      Marker().Begin();                      // crashes
      now = now.AddMinutes(1);
      SessionCheck second = Marker().Begin(); // crashes too
      Assert.True(second.PreviousUnclean);
      Assert.Equal(1, second.RecentUncleanStarts);
      Assert.False(second.ShouldStartSafe);
      now = now.AddMinutes(1);
      SessionCheck third = Marker().Begin();
      Assert.Equal(2, third.RecentUncleanStarts);
      Assert.True(third.ShouldStartSafe);

      // A clean exit forgets it all.
      Marker().EndClean();
      now = now.AddMinutes(1);
      Assert.False(Marker().Begin().ShouldStartSafe);
    }

    [Fact]
    public void UncleanStartsFarApartDoNotCount() {
      // Windows ending the process at shutdown, once a day.
      for (int i = 0; i < 4; i++) {
        SessionCheck check = Marker().Begin();
        Assert.False(check.ShouldStartSafe);
        now = now.AddHours(20);
      }
    }

    [Fact]
    public void StartNormallyForgetsEarlierProblems() {
      Marker().Begin();
      now = now.AddMinutes(1);
      Marker().Begin();
      SessionMarker.ForgetProblems(root);
      now = now.AddMinutes(1);
      SessionCheck check = Marker().Begin();
      Assert.True(check.PreviousUnclean);
      Assert.False(check.ShouldStartSafe);
    }

    [Fact]
    public void AHardwareGroupThatWasOpeningAtACrashIsNamed() {
      SessionMarker first = Marker();
      first.Begin();
      first.GroupOpening("Processor", true);
      first.GroupOpening("Processor", false);
      first.GroupOpening("Motherboard", true);   // the process dies here
      now = now.AddMinutes(1);
      Marker().Begin();
      now = now.AddMinutes(1);
      SessionCheck check = Marker().Begin();
      Assert.True(check.ShouldStartSafe);
      Assert.Equal(new[] { "Motherboard" }, check.GroupsOpenAtCrash);

      SafeMode.Activate(SafeModeReason.RepeatedProblems, check.RecentUncleanStarts, check.GroupsOpenAtCrash);
      Assert.True(SafeMode.IsGroupSkipped("motherboard"));
      Assert.False(SafeMode.IsGroupSkipped("Processor"));
      Assert.Contains("reading the motherboard", SafeMode.DescribeOff());
    }

    [Fact]
    public void SafeModeWritesNoFanSpeedAndKeepsTheSavedOnes() {
      FanTestSettings settings = new FanTestSettings();
      FanTestSensor fan = new FanTestSensor("/lpc/test/0/control/0", SensorType.Control);
      string modeKey = "/lpc/test/0/control/0/control/mode";
      settings.SetValue(modeKey, ((int)ControlMode.Software).ToString());
      settings.SetValue("/lpc/test/0/control/0/control/value", "35");

      SafeMode.Activate(SafeModeReason.CommandLine, 0, null);
      Assert.False(FanControlSettings.IsEnabled(settings));
      Control control = new Control(fan, settings, 0, 100, verified: true);
      Assert.Equal(ControlMode.Undefined, control.ControlMode);
      control.SetSoftware(80);
      Assert.Equal(ControlMode.Undefined, control.ControlMode);
      // The saved fixed speed is still there for the next normal start.
      Assert.Equal(((int)ControlMode.Software).ToString(), settings.GetValue(modeKey, ""));
      Assert.Equal("35", settings.GetValue("/lpc/test/0/control/0/control/value", ""));

      SafeMode.Deactivate();
      Assert.True(FanControlSettings.IsEnabled(settings));
      Assert.Equal(ControlMode.Software, new Control(fan, settings, 0, 100, verified: true).ControlMode);
    }

    [Fact]
    public void SafeModeStopsCurvesFromDrivingFans() {
      SimulatedFan fan = new SimulatedFan("a", 22, 38);
      FanTestComputer computer = new FanTestComputer();
      FanTestSensor temperature = new FanTestSensor("/sim/temperature/0", SensorType.Temperature) { Value = 60 };
      FanTestSensor control = new FanTestSensor("/sim/c/a", SensorType.Control, fan);
      computer.Sensors.Add(temperature);
      computer.Sensors.Add(control);
      FanCurveController controller = new FanCurveController(computer, new FanTestSettings());
      controller.SetCurve(control, new FanCurve("/sim/temperature/0",
        new[] { new FanCurvePoint(30, 20), new FanCurvePoint(80, 100) }, 0));
      SafeMode.Activate(SafeModeReason.ShiftKey, 0, null);
      controller.Update();
      Assert.Empty(fan.Writes);
    }

    [Fact]
    public void SafeModeRefusesStressTestsAndBenchmarks() {
      SafeMode.Activate(SafeModeReason.CommandLine, 0, null);
      StressService service = new StressService(new FanTestComputer(), new FanTestSettings(), root);
      InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() =>
        service.Start(new StressOptions { Kind = StressKind.Cpu, Duration = TimeSpan.FromSeconds(5) }));
      Assert.Equal(SafeMode.StressBlocked, ex.Message);
      Assert.ThrowsAny<InvalidOperationException>(() =>
        service.RunBenchmarkAsync(null, CancellationToken.None).GetAwaiter().GetResult());
    }

    [Fact]
    public void TheBannerSaysWhyAndWhatIsOff() {
      SafeMode.Activate(SafeModeReason.RepeatedProblems, 2, null);
      Assert.Equal("Started in safe mode after repeated problems", SafeMode.DescribeReason());
      string off = SafeMode.DescribeOff();
      Assert.Contains("fan control", off);
      Assert.Contains("lighting", off);
      Assert.Contains("web server", off);
      Assert.Contains("stress tests", off);
    }
  }
}
