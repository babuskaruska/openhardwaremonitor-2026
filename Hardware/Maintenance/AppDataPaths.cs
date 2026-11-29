/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.IO;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>How <see cref="AppDataPaths.Root"/> was chosen.</summary>
  public enum DataFolderMode {
    /// <summary>%LOCALAPPDATA%\OpenHardwareMonitor.</summary>
    Standard,
    /// <summary>A Data folder next to the executable (portable mode).</summary>
    Portable,
    /// <summary>The OHM_DATA_DIR environment variable (tests, a second copy).</summary>
    Overridden
  }

  /// <summary>
  /// Where the application keeps its settings, logs, crash reports and
  /// problem reports: %LOCALAPPDATA%\OpenHardwareMonitor.
  ///
  /// Portable mode: when a file <see cref="PortableMarkerName"/> sits next to
  /// OpenHardwareMonitor.exe, or a <see cref="PortableFolderName"/> folder
  /// there already holds the settings file, everything is kept in that Data
  /// folder instead, so the application can live on a USB stick. A bare
  /// folder called Data (common in a download folder) is not enough.
  ///
  /// The environment variable <see cref="OverrideVariable"/> moves all of them
  /// to another folder. Performance and update tests start a second copy with
  /// it, so they never read or write the settings of the copy the user runs;
  /// such a copy is also a separate instance (see <see cref="InstanceSuffix"/>).
  /// </summary>
  public static class AppDataPaths {

    public const string OverrideVariable = "OHM_DATA_DIR";

    /// <summary>Next to the executable, this file turns portable mode on.</summary>
    public const string PortableMarkerName = "portable.ini";

    /// <summary>The data folder next to the executable in portable mode.</summary>
    public const string PortableFolderName = "Data";

    private const string SettingsFileName = "OpenHardwareMonitor.config";

    private static readonly Lazy<(string Path, DataFolderMode Mode)> root =
      new Lazy<(string, DataFolderMode)>(() => Resolve(ReadOverride(), ExecutableDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), File.Exists, Directory.Exists));

    /// <summary>The data folder. It may not exist yet.</summary>
    public static string Root {
      get { return Current.Path; }
    }

    /// <summary>How <see cref="Root"/> was chosen.</summary>
    public static DataFolderMode Mode {
      get { return Current.Mode; }
    }

    // Off-screen renders of the settings show each mode without touching a
    // real data folder (set through reflection).
    private static (string Path, DataFolderMode Mode)? renderOverride;

    private static (string Path, DataFolderMode Mode) Current {
      get { return renderOverride ?? root.Value; }
    }

    internal static void SetForRendering(string path, DataFolderMode mode) {
      renderOverride = (path, mode);
    }

    /// <summary>True in portable mode (see the class summary).</summary>
    public static bool IsPortable {
      get { return Mode == DataFolderMode.Portable; }
    }

    /// <summary>True when <see cref="OverrideVariable"/> chose the folder.</summary>
    public static bool IsOverridden {
      get { return !string.IsNullOrWhiteSpace(ReadOverride()); }
    }

    /// <summary>The folder of the executable (for a single-file build, where the .exe is).</summary>
    public static string ExecutableDirectory {
      get {
        try {
          string? process = Environment.ProcessPath;
          // A development run through the dotnet host: the build folder.
          if (!string.IsNullOrEmpty(process) && !string.Equals(Path.GetFileNameWithoutExtension(process), "dotnet",
            StringComparison.OrdinalIgnoreCase))
            return Path.GetDirectoryName(process) ?? AppContext.BaseDirectory;
        } catch (Exception ex) when (ex is ArgumentException || ex is PathTooLongException) {
        }
        return AppContext.BaseDirectory;
      }
    }

    /// <summary>The portable data folder for <paramref name="executableDirectory"/>.</summary>
    public static string PortableRoot(string executableDirectory) {
      return Path.Combine(executableDirectory, PortableFolderName);
    }

    /// <summary>
    /// Chooses the data folder: <paramref name="overrideValue"/> first, then
    /// portable mode, then the standard folder under
    /// <paramref name="localAppData"/>.
    /// </summary>
    internal static (string Path, DataFolderMode Mode) Resolve(string? overrideValue, string executableDirectory,
      string localAppData, Func<string, bool> fileExists, Func<string, bool> directoryExists) {
      if (!string.IsNullOrWhiteSpace(overrideValue)) {
        try {
          return (Path.GetFullPath(overrideValue.Trim()), DataFolderMode.Overridden);
        } catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException ||
          ex is PathTooLongException) {
          // An unusable value falls back to the normal folder.
        }
      }
      if (!string.IsNullOrEmpty(executableDirectory)) {
        try {
          string portable = PortableRoot(executableDirectory);
          if (fileExists(Path.Combine(executableDirectory, PortableMarkerName)) ||
            (directoryExists(portable) && fileExists(Path.Combine(portable, SettingsFileName))))
            return (Path.GetFullPath(portable), DataFolderMode.Portable);
        } catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException ||
          ex is PathTooLongException || ex is IOException || ex is UnauthorizedAccessException) {
        }
      }
      return (Path.Combine(localAppData, "OpenHardwareMonitor"), DataFolderMode.Standard);
    }

    /// <summary>A sub-folder of <see cref="Root"/>.</summary>
    public static string Combine(string folder) {
      return Path.Combine(Root, folder);
    }

    /// <summary>
    /// Empty normally; otherwise a short stable suffix for names that must be
    /// unique per data folder, such as the single-instance mutex. Without it a
    /// test copy would exit at once while the user's copy runs.
    /// </summary>
    public static string InstanceSuffix {
      get {
        if (!IsOverridden)
          return "";
        // A stable hash: string.GetHashCode is randomised per process.
        uint hash = 2166136261;
        foreach (char c in Root.ToUpperInvariant()) {
          hash ^= c;
          hash *= 16777619;
        }
        return "." + hash.ToString("x8", System.Globalization.CultureInfo.InvariantCulture);
      }
    }

    private static string? ReadOverride() {
      try {
        return Environment.GetEnvironmentVariable(OverrideVariable);
      } catch (System.Security.SecurityException) {
        return null;
      }
    }
  }
}
