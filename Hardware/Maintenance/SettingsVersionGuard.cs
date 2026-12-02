/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.IO;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>
  /// Remembers which version last used the settings file. When an older
  /// version starts on settings a newer one wrote (after a roll-back or a
  /// manual downgrade), a copy of the file is kept in Backups first: unknown
  /// settings are kept anyway, but a setting whose meaning changed could be
  /// rewritten by the older version.
  /// </summary>
  public static class SettingsVersionGuard {

    // Its own key. It used to share "app.lastVersion" with Introduction and
    // is checked first, so Introduction always found the running version
    // already recorded: a fresh installation never got its welcome, and an
    // update installed by hand never said what was new.
    public const string LastVersionKey = "app.settingsVersion";

    /// <summary>
    /// Call right after loading the settings. Returns the copy that was
    /// kept, or null when none was needed. Never throws.
    /// </summary>
    public static string? Check(ISettings settings, string configurationPath, string runningVersion,
      string dataDirectory, DateTime now) {
      try {
        string stored = settings.GetValue(LastVersionKey, "");
        string? kept = null;
        if (SemanticVersion.TryParse(stored, out SemanticVersion? last) &&
          SemanticVersion.TryParse(runningVersion, out SemanticVersion? running) &&
          last!.CompareTo(running) > 0 && File.Exists(configurationPath)) {
          string folder = Path.Combine(dataDirectory, DataBackup.SafetyRoot);
          Directory.CreateDirectory(folder);
          string target = Path.Combine(folder, "settings-from-" + Safe(last.ToString()) + "-" +
            now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".config");
          DataPathGuard.Check(target);
          File.Copy(configurationPath, target, false);
          kept = target;
          ApplicationLog.Warning("These settings were last used by the newer version " + last + "; a copy was " +
            "kept as " + target + " before version " + running + " uses them.");
        }
        if (SemanticVersion.TryParse(runningVersion, out SemanticVersion? current))
          settings.SetValue(LastVersionKey, current!.ToString());
        return kept;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
        ex is ArgumentException || ex is NotSupportedException) {
        return null;
      }
    }

    private static string Safe(string text) {
      char[] chars = text.ToCharArray();
      for (int i = 0; i < chars.Length; i++)
        if (!char.IsLetterOrDigit(chars[i]) && chars[i] != '.' && chars[i] != '-')
          chars[i] = '_';
      return new string(chars);
    }
  }
}
