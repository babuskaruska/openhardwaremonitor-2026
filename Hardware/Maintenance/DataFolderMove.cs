/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using System;
using System.IO;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>What <see cref="DataFolderMove.Run"/> did.</summary>
  public enum DataFolderMoveResult {
    /// <summary>There is no old folder (a new installation, or it was moved before).</summary>
    NothingToMove,
    Moved,
    /// <summary>Both folders exist: the new one is used, the old one is left as it is.</summary>
    BothExist,
    /// <summary>The old folder could not be moved this time (a file in use, a link); it stays in use.</summary>
    Failed
  }

  /// <summary>
  /// Moves %LOCALAPPDATA%\OpenHardwareMonitor to %LOCALAPPDATA%\OHMBench,
  /// once, as one rename on the same disk: every setting, history file and
  /// log arrives together or none does. Called at start-up after the
  /// single-instance lock, so no other copy is using the folder, and before
  /// anything but the application log has opened a file in it.
  /// </summary>
  public static class DataFolderMove {

    /// <summary>For this Windows user; refreshes <see cref="AppDataPaths.Root"/> after a move.</summary>
    public static DataFolderMoveResult RunForThisUser(out string? problem) {
      problem = null;
      if (AppDataPaths.Mode != DataFolderMode.Standard)
        return DataFolderMoveResult.NothingToMove;
      string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
      if (string.IsNullOrEmpty(localAppData))
        return DataFolderMoveResult.NothingToMove;
      DataFolderMoveResult result = Run(localAppData, out problem);
      if (result == DataFolderMoveResult.Moved)
        AppDataPaths.Refresh();
      return result;
    }

    /// <summary>The move under <paramref name="localAppData"/>; internal for tests.</summary>
    internal static DataFolderMoveResult Run(string localAppData, out string? problem) {
      problem = null;
      string legacy = Path.Combine(localAppData, AppDataPaths.LegacyFolderName);
      string current = Path.Combine(localAppData, AppDataPaths.FolderName);
      if (!Directory.Exists(legacy))
        return DataFolderMoveResult.NothingToMove;
      if (Directory.Exists(current) || File.Exists(current))
        return DataFolderMoveResult.BothExist;
      try {
        // As administrator, an old folder that is a link to another place
        // is not moved (DataPathGuard).
        DataPathGuard.Check(legacy);
        DataPathGuard.Check(current);
        Directory.Move(legacy, current);
        return DataFolderMoveResult.Moved;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        problem = ex.Message;
        return DataFolderMoveResult.Failed;
      }
    }
  }
}
