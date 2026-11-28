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

  /// <summary>
  /// Where the application keeps its settings, logs, crash reports and
  /// problem reports: %LOCALAPPDATA%\OpenHardwareMonitor.
  ///
  /// The environment variable <see cref="OverrideVariable"/> moves all of them
  /// to another folder. Performance and update tests start a second copy with
  /// it, so they never read or write the settings of the copy the user runs;
  /// such a copy is also a separate instance (see <see cref="InstanceSuffix"/>).
  /// </summary>
  public static class AppDataPaths {

    public const string OverrideVariable = "OHM_DATA_DIR";

    private static readonly Lazy<string> root = new Lazy<string>(ResolveRoot);

    /// <summary>The data folder. It may not exist yet.</summary>
    public static string Root {
      get { return root.Value; }
    }

    /// <summary>True when <see cref="OverrideVariable"/> chose the folder.</summary>
    public static bool IsOverridden {
      get { return !string.IsNullOrWhiteSpace(ReadOverride()); }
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

    private static string ResolveRoot() {
      string? custom = ReadOverride();
      if (!string.IsNullOrWhiteSpace(custom)) {
        try {
          return Path.GetFullPath(custom.Trim());
        } catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException ||
          ex is PathTooLongException) {
          // An unusable value falls back to the normal folder.
        }
      }
      return Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "OpenHardwareMonitor");
    }
  }
}
