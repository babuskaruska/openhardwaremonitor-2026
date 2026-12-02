/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using OpenHardwareMonitor.Hardware.Maintenance;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Tests that make real junctions and hard links and start processes for
  /// it. Run beside the rest, they made the allocation tests
  /// (GC.GetAllocatedBytesForCurrentThread == 0) fail now and then, a
  /// different one each time: in 2026-12 most full runs failed with them in
  /// parallel and none of six without them. Run on their own, one run in
  /// four still failed, so this only makes it rarer; the cause is not known
  /// yet (private/HANDOFF.md).
  /// </summary>
  [CollectionDefinition(Name, DisableParallelization = true)]
  public sealed class LinkTestsCollection {
    public const string Name = "Real links on disk";
  }

  /// <summary>
  /// While running as administrator, the application must not be steered
  /// through a junction or a hard link in its (user-writable) data folder
  /// into writing, replacing or deleting a file elsewhere. Real junctions
  /// and hard links in a temporary folder; "elsewhere" is a second folder
  /// that must stay as it was.
  /// </summary>
  [Collection(LinkTestsCollection.Name)]
  public sealed class DataPathGuardTests : IDisposable {

    private readonly string root;
    private readonly string data;
    private readonly string elsewhere;

    public DataPathGuardTests() {
      root = Path.Combine(Path.GetTempPath(), "ohm-guard-tests-" + Guid.NewGuid().ToString("N"));
      data = Path.Combine(root, "data");
      elsewhere = Path.Combine(root, "elsewhere");
      Directory.CreateDirectory(data);
      Directory.CreateDirectory(elsewhere);
    }

    public void Dispose() {
      try {
        // Junctions first, so the recursive delete never walks into "elsewhere".
        foreach (string folder in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
          if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
            Directory.Delete(folder);
        Directory.Delete(root, true);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
    }

    private static void Mklink(string kind, string link, string target) {
      ProcessStartInfo info = new ProcessStartInfo("cmd.exe") {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true
      };
      foreach (string argument in new[] { "/d", "/c", "mklink", kind, link, target })
        info.ArgumentList.Add(argument);
      using (Process process = Process.Start(info)!) {
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, "mklink " + kind + " failed");
      }
    }

    /// <summary>data\linked is a junction to the "elsewhere" folder.</summary>
    private string Junction() {
      string link = Path.Combine(data, "linked");
      Mklink("/J", link, elsewhere);
      return link;
    }

    private void AssertElsewhereHas(params string[] names) {
      string[] found = Directory.GetFiles(elsewhere);
      Array.Sort(found, StringComparer.OrdinalIgnoreCase);
      string[] expected = Array.ConvertAll(names, n => Path.Combine(elsewhere, n));
      Array.Sort(expected, StringComparer.OrdinalIgnoreCase);
      Assert.Equal(expected, found);
    }

    [Fact]
    public void SeesJunctionsAndHardLinksOnDisk() {
      string link = Junction();
      string file = Path.Combine(data, "file.txt");
      File.WriteAllText(file, "x");
      string second = Path.Combine(data, "second.txt");
      Mklink("/H", second, file);

      Assert.True(DataPathGuard.Inspect(link).IsLink);
      Assert.False(DataPathGuard.Inspect(data).IsLink);
      Assert.Equal(2, DataPathGuard.Inspect(file).HardLinks);
      Assert.False(DataPathGuard.Inspect(file).IsLink);
      Assert.False(DataPathGuard.Inspect(Path.Combine(data, "missing.txt")).Exists);
      Assert.False(DataPathGuard.Inspect(Path.Combine(data, "missing", "x.txt")).Exists);
      File.Delete(second);
      Assert.Equal(1, DataPathGuard.Inspect(file).HardLinks);
    }

    [Fact]
    public void RefusesPathsThroughOrToALink() {
      string link = Junction();
      using (DataPathGuard.ActAsAdministrator(data)) {
        Assert.Throws<RedirectedPathException>(() => DataPathGuard.Check(Path.Combine(link, "settings.json")));
        Assert.Throws<RedirectedPathException>(() => DataPathGuard.Check(Path.Combine(link, "a", "b.json")));
        Assert.Throws<RedirectedPathException>(() => DataPathGuard.Check(link));
      }
    }

    [Fact]
    public void RefusesTheDataFolderItselfWhenItIsALink() {
      string link = Junction();
      using (DataPathGuard.ActAsAdministrator(link))
        Assert.Throws<RedirectedPathException>(() => DataPathGuard.Check(Path.Combine(link, "settings.json")));
    }

    [Fact]
    public void RefusesAFileWithAnotherName() {
      string outside = Path.Combine(elsewhere, "system.ini");
      File.WriteAllText(outside, "original");
      string file = Path.Combine(data, "settings.json");
      Mklink("/H", file, outside);
      using (DataPathGuard.ActAsAdministrator(data))
        Assert.Throws<RedirectedPathException>(() => DataPathGuard.Check(file));
    }

    [Fact]
    public void AllowsOrdinaryAndNewPaths() {
      File.WriteAllText(Path.Combine(data, "settings.json"), "{}");
      Directory.CreateDirectory(Path.Combine(data, "Logs"));
      using (DataPathGuard.ActAsAdministrator(data)) {
        DataPathGuard.Check(data);
        DataPathGuard.Check(Path.Combine(data, "settings.json"));
        DataPathGuard.Check(Path.Combine(data, "Logs", "app.log"));
        DataPathGuard.Check(Path.Combine(data, "new", "deeper", "file.json"));
      }
    }

    [Fact]
    public void LeavesPathsOutsideTheDataFolderAlone() {
      string link = Junction();
      using (DataPathGuard.ActAsAdministrator(Path.Combine(data, "other"))) {
        DataPathGuard.Check(Path.Combine(link, "settings.json"));
        DataPathGuard.Check(Path.Combine(data + "-sibling", "x.json"));
      }
    }

    [Fact]
    public void DoesNothingWithTheUsersOwnRights() {
      // Tests run without administrator rights, and no test roots are set
      // here: a link cannot reach more than the user can reach directly.
      if (Environment.IsPrivilegedProcess)
        return;
      string link = Junction();
      DataPathGuard.Check(Path.Combine(link, "settings.json"));
    }

    [Fact]
    public void AnAtomicWriteDoesNotFollowAJunction() {
      string link = Junction();
      File.WriteAllText(Path.Combine(elsewhere, "settings.json"), "original");
      using (DataPathGuard.ActAsAdministrator(data))
        Assert.Throws<RedirectedPathException>(() =>
          SafeFile.WriteAtomic(Path.Combine(link, "settings.json"), Encoding.UTF8.GetBytes("changed")));
      Assert.Equal("original", File.ReadAllText(Path.Combine(elsewhere, "settings.json")));
      AssertElsewhereHas("settings.json");
    }

    [Fact]
    public void AnAtomicWriteDoesNotChangeAHardLinkedFile() {
      string outside = Path.Combine(elsewhere, "system.ini");
      File.WriteAllText(outside, "original");
      string file = Path.Combine(data, "settings.json");
      Mklink("/H", file, outside);
      using (DataPathGuard.ActAsAdministrator(data))
        Assert.Throws<RedirectedPathException>(() => SafeFile.WriteAtomic(file, Encoding.UTF8.GetBytes("changed")));
      Assert.Equal("original", File.ReadAllText(outside));
    }

    [Fact]
    public void MovingAsideDoesNotFollowAJunction() {
      string link = Junction();
      File.WriteAllText(Path.Combine(elsewhere, "history.json"), "original");
      using (DataPathGuard.ActAsAdministrator(data)) {
        Assert.Null(SafeFile.MoveAside(Path.Combine(link, "history.json"), ".damaged"));
        Assert.Null(SafeFile.CopyAside(Path.Combine(link, "history.json"), ".copy"));
      }
      AssertElsewhereHas("history.json");
    }

    [Fact]
    public void TheLogDoesNotAppendToAHardLinkedFile() {
      string outside = Path.Combine(elsewhere, "system.ini");
      File.WriteAllText(outside, "original");
      Directory.CreateDirectory(Path.Combine(data, "Logs"));
      string log = Path.Combine(data, "Logs", "app.log");
      Mklink("/H", log, outside);
      using (DataPathGuard.ActAsAdministrator(data))
      using (RollingLogFile file = new RollingLogFile(log)) {
        file.Write(LogLevel.Warning, "appended");
        file.Flush();
        Assert.Equal(1, file.WriteFailures);
      }
      Assert.Equal("original", File.ReadAllText(outside));
    }

    [Fact]
    public void PruningBackupsDoesNotDeleteThroughAJunction() {
      File.WriteAllText(Path.Combine(data, DataBackup.ConfigurationName), "<configuration />");
      string[] old = new string[DataBackup.SafetyBackupsKept + 2];
      for (int i = 0; i < old.Length; i++) {
        old[i] = DataBackup.SafetyBackupPrefix + "2020010" + i + "-000000.zip";
        File.WriteAllText(Path.Combine(elsewhere, old[i]), "keep me");
      }
      Mklink("/J", Path.Combine(data, DataBackup.SafetyRoot), elsewhere);

      using (DataPathGuard.ActAsAdministrator(data))
        Assert.Null(DataBackup.CreateSafetyBackup(data, "1.1.3", DateTimeOffset.UtcNow));

      AssertElsewhereHas(old);
    }
  }
}
