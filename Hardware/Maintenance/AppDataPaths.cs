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
    /// <summary>%LOCALAPPDATA%\OHMBench (or the old OpenHardwareMonitor until it is moved).</summary>
    Standard,
    /// <summary>A Data folder next to the executable (portable mode).</summary>
    Portable,
    /// <summary>The OHM_DATA_DIR environment variable (tests, a second copy).</summary>
    Overridden
  }

  /// <summary>
  /// Where the application keeps its settings, logs, crash reports and
  /// problem reports: %LOCALAPPDATA%\OHMBench. Up to 1.1.2 that was
  /// %LOCALAPPDATA%\OpenHardwareMonitor; it stays in use until
  /// <see cref="DataFolderMove"/> has moved it, once, at the first start.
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

    /// <summary>The data folder's name under %LOCALAPPDATA% from 1.1.3.</summary>
    public const string FolderName = "OHMBench";

    /// <summary>Its name up to 1.1.2.</summary>
    public const string LegacyFolderName = "OpenHardwareMonitor";

    private const string SettingsFileName = "OpenHardwareMonitor.config";

    private static readonly object gate = new object();
    private static (string Path, DataFolderMode Mode)? root;

    private static (string Path, DataFolderMode Mode) ResolveNow() {
      return Resolve(ReadOverride(), ExecutableDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), File.Exists, Directory.Exists);
    }

    /// <summary>Chooses the folder again, after <see cref="DataFolderMove"/> moved it.</summary>
    internal static void Refresh() {
      lock (gate)
        root = ResolveNow();
    }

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
      get {
        if (renderOverride.HasValue)
          return renderOverride.Value;
        lock (gate)
          return root ??= ResolveNow();
      }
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
      // The old folder until it has been moved (DataFolderMove).
      string current = Path.Combine(localAppData, FolderName);
      string legacy = Path.Combine(localAppData, LegacyFolderName);
      if (!directoryExists(current) && directoryExists(legacy))
        return (legacy, DataFolderMode.Standard);
      return (current, DataFolderMode.Standard);
    }

    /// <summary>
    /// The standard folder under %LOCALAPPDATA%, whatever <see cref="Root"/>
    /// is (portable mode, an override): the new name, or the old one while
    /// it has not been moved.
    /// </summary>
    public static string StandardRoot {
      get {
        return Resolve(null, "", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
          File.Exists, Directory.Exists).Path;
      }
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
