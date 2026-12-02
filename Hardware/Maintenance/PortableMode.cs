/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>Thrown when portable mode cannot be set up; the message is a sentence for the user.</summary>
  public sealed class PortableModeException : Exception {
    public PortableModeException(string message) : base(message) { }
    public PortableModeException(string message, Exception inner) : base(message, inner) { }
  }

  /// <summary>
  /// Settings › Data and backup › "Make portable…": copies the data folder
  /// next to the executable (see <see cref="AppDataPaths"/>) and writes the
  /// marker that turns portable mode on at the next start. The original
  /// folder is left as it is, so nothing is lost if the copy goes wrong.
  /// </summary>
  public static class PortableMode {

    // Not copied: machine-specific downloads, work in progress and files
    // that are only useful where they were written.
    private static readonly HashSet<string> SkippedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
      "PawnIOModules", DataBackup.PendingFolder
    };

    /// <summary>
    /// True when the application may create files in <paramref name="directory"/>.
    /// Program Files is not writable without administrator rights, and even
    /// with them a portable copy there would be a bad idea.
    /// </summary>
    public static bool CanWrite(string directory) {
      string probe = Path.Combine(directory, ".ohm-write-test-" + Guid.NewGuid().ToString("N"));
      try {
        using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1,
          FileOptions.DeleteOnClose)) {
        }
        return true;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
        ex is System.Security.SecurityException) {
        return false;
      }
    }

    /// <summary>True when <paramref name="directory"/> lies under a Program Files folder.</summary>
    public static bool IsUnderProgramFiles(string directory) {
      foreach (Environment.SpecialFolder folder in new[] {
        Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }) {
        string root = Environment.GetFolderPath(folder);
        if (root.Length > 0 && IsInside(directory, root))
          return true;
      }
      return false;
    }

    private static bool IsInside(string path, string folder) {
      string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
      string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
      return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Why portable mode cannot be set up next to <paramref name="executableDirectory"/>,
    /// in a sentence, or null when it can.
    /// </summary>
    public static string? Problem(string executableDirectory, string currentRoot) {
      if (string.IsNullOrEmpty(executableDirectory) || !Directory.Exists(executableDirectory))
        return "The folder of OHM Bench could not be found.";
      if (IsUnderProgramFiles(executableDirectory))
        return "OHM Bench is in Program Files, where it may not keep its own files. " +
          "Copy OpenHardwareMonitor.exe to a folder of your own (or a USB stick) first.";
      if (!CanWrite(executableDirectory))
        return "OHM Bench may not write to its own folder (" + executableDirectory + "). " +
          "Copy OpenHardwareMonitor.exe to a folder of your own (or a USB stick) first.";
      string target = AppDataPaths.PortableRoot(executableDirectory);
      if (string.Equals(Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar),
        Path.GetFullPath(currentRoot).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        return "OHM Bench is already portable.";
      return null;
    }

    /// <summary>
    /// Copies everything in <paramref name="sourceRoot"/> to the Data folder
    /// next to the executable, then writes portable.ini. Files already in the
    /// Data folder are kept (moved into Data\Backups\before-portable-&lt;time&gt;)
    /// rather than overwritten. Returns the number of files copied.
    /// </summary>
    public static int MakePortable(string sourceRoot, string executableDirectory, DateTime now) {
      string? problem = Problem(executableDirectory, sourceRoot);
      if (problem != null)
        throw new PortableModeException(problem);
      string target = AppDataPaths.PortableRoot(executableDirectory);
      string safety = Path.Combine(target, DataBackup.SafetyRoot,
        "before-portable-" + now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture));
      int copied = 0;
      try {
        Directory.CreateDirectory(target);
        if (Directory.Exists(sourceRoot))
          copied = CopyFolder(sourceRoot, target, target, safety);
        // Written last: an interrupted copy never switches the application
        // to a half-filled folder.
        File.WriteAllText(Path.Combine(executableDirectory, AppDataPaths.PortableMarkerName),
          "; OHM Bench keeps its settings and data in the Data folder next to this file.\r\n" +
          "; Delete this file (and move the Data folder away) to use %LOCALAPPDATA%\\OpenHardwareMonitor again.\r\n" +
          "[Portable]\r\nEnabled=1\r\n");
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        throw new PortableModeException("The data could not be copied: " + ex.Message +
          " Nothing was changed; OHM Bench keeps using " + sourceRoot + ".", ex);
      }
      return copied;
    }

    private static int CopyFolder(string source, string target, string targetRoot, string safety) {
      int copied = 0;
      Directory.CreateDirectory(target);
      foreach (string file in Directory.GetFiles(source)) {
        string name = Path.GetFileName(file);
        if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
          continue;
        string destination = Path.Combine(target, name);
        DataPathGuard.Check(destination);
        if (File.Exists(destination)) {
          string kept = Path.Combine(safety, Path.GetRelativePath(targetRoot, destination));
          DataPathGuard.Check(kept);
          Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
          File.Move(destination, kept, true);
        }
        byte[] data = SafeFile.ReadAllBytes(file);
        File.WriteAllBytes(destination, data);
        File.SetLastWriteTimeUtc(destination, File.GetLastWriteTimeUtc(file));
        copied++;
      }
      foreach (string folder in Directory.GetDirectories(source)) {
        string name = Path.GetFileName(folder);
        if (SkippedFolders.Contains(name))
          continue;
        string destination = Path.Combine(target, name);
        // Never copy the target into itself (a data folder that contains the executable).
        if (IsInside(destination, folder) || IsInside(folder, targetRoot))
          continue;
        copied += CopyFolder(folder, destination, targetRoot, safety);
      }
      return copied;
    }
  }
}
