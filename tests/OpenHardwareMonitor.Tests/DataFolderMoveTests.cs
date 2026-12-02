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
using OpenHardwareMonitor.Hardware.Maintenance;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// 1.1.3 renames the data folder from %LOCALAPPDATA%\OpenHardwareMonitor
  /// to %LOCALAPPDATA%\OHMBench. Until the move has happened the old folder
  /// stays in use; the move happens once, whole, and never over a folder
  /// that is already there.
  /// </summary>
  public sealed class DataFolderMoveTests : IDisposable {

    private readonly string local;
    private readonly string legacy;
    private readonly string current;

    public DataFolderMoveTests() {
      local = Path.Combine(Path.GetTempPath(), "ohm-move-tests-" + Guid.NewGuid().ToString("N"));
      legacy = Path.Combine(local, AppDataPaths.LegacyFolderName);
      current = Path.Combine(local, AppDataPaths.FolderName);
      Directory.CreateDirectory(local);
    }

    public void Dispose() {
      try {
        foreach (string folder in Directory.GetDirectories(local))
          if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
            Directory.Delete(folder);
        Directory.Delete(local, true);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
    }

    private void FillLegacy() {
      Directory.CreateDirectory(Path.Combine(legacy, "Logs"));
      File.WriteAllText(Path.Combine(legacy, "OpenHardwareMonitor.config"), "<configuration />");
      File.WriteAllText(Path.Combine(legacy, "Logs", "app.log"), "old log");
    }

    private (string Path, DataFolderMode Mode) Resolve() {
      return AppDataPaths.Resolve(null, Path.Combine(local, "exe"), local, File.Exists, Directory.Exists);
    }

    [Fact]
    public void TheNewNameIsOHMBench() {
      Assert.Equal("OHMBench", AppDataPaths.FolderName);
      Assert.Equal("OpenHardwareMonitor", AppDataPaths.LegacyFolderName);
    }

    [Fact]
    public void TheOldFolderStaysInUseUntilItIsMoved() {
      Assert.Equal(current, Resolve().Path);
      FillLegacy();
      Assert.Equal((legacy, DataFolderMode.Standard), Resolve());
      Directory.CreateDirectory(current);
      Assert.Equal(current, Resolve().Path);
    }

    [Fact]
    public void TheOldFolderIsMovedOnceAndWhole() {
      FillLegacy();

      Assert.Equal(DataFolderMoveResult.Moved, DataFolderMove.Run(local, out string? problem));
      Assert.Null(problem);
      Assert.False(Directory.Exists(legacy));
      Assert.Equal("<configuration />", File.ReadAllText(Path.Combine(current, "OpenHardwareMonitor.config")));
      Assert.Equal("old log", File.ReadAllText(Path.Combine(current, "Logs", "app.log")));
      Assert.Equal(current, Resolve().Path);

      Assert.Equal(DataFolderMoveResult.NothingToMove, DataFolderMove.Run(local, out _));
    }

    [Fact]
    public void NothingIsMovedOverAFolderThatIsAlreadyThere() {
      FillLegacy();
      Directory.CreateDirectory(current);
      File.WriteAllText(Path.Combine(current, "OpenHardwareMonitor.config"), "<new />");

      Assert.Equal(DataFolderMoveResult.BothExist, DataFolderMove.Run(local, out _));
      Assert.Equal("<configuration />", File.ReadAllText(Path.Combine(legacy, "OpenHardwareMonitor.config")));
      Assert.Equal("<new />", File.ReadAllText(Path.Combine(current, "OpenHardwareMonitor.config")));
    }

    [Fact]
    public void AFileInUseKeepsTheOldFolderForNow() {
      FillLegacy();
      using (new FileStream(Path.Combine(legacy, "Logs", "app.log"), FileMode.Open, FileAccess.Read, FileShare.None)) {
        Assert.Equal(DataFolderMoveResult.Failed, DataFolderMove.Run(local, out string? problem));
        Assert.NotNull(problem);
      }
      Assert.True(File.Exists(Path.Combine(legacy, "OpenHardwareMonitor.config")));
      Assert.False(Directory.Exists(current));
      Assert.Equal(legacy, Resolve().Path);

      // The next start tries again.
      Assert.Equal(DataFolderMoveResult.Moved, DataFolderMove.Run(local, out _));
    }

    [Fact]
    public void AsAdministratorALinkedOldFolderIsNotMoved() {
      string elsewhere = Path.Combine(local, "elsewhere");
      Directory.CreateDirectory(elsewhere);
      File.WriteAllText(Path.Combine(elsewhere, "keep.txt"), "keep");
      ProcessStartInfo info = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true };
      foreach (string argument in new[] { "/d", "/c", "mklink", "/J", legacy, elsewhere })
        info.ArgumentList.Add(argument);
      using (Process process = Process.Start(info)!) {
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
      }

      using (DataPathGuard.ActAsAdministrator(legacy, current))
        Assert.Equal(DataFolderMoveResult.Failed, DataFolderMove.Run(local, out _));

      Assert.False(Directory.Exists(current));
      Assert.Equal("keep", File.ReadAllText(Path.Combine(elsewhere, "keep.txt")));
    }
  }
}
