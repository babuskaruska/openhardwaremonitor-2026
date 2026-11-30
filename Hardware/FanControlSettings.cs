/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

namespace OpenHardwareMonitor.Hardware {

  /// <summary>
  /// The master switch for fan control. While it is off, no fan speed is
  /// ever written: saved fixed speeds are not re-applied when hardware opens,
  /// <see cref="IControl.SetSoftware"/> does nothing, and curves, profiles and
  /// detection stand still. Every fan is left to the motherboard and the
  /// graphics driver.
  /// </summary>
  public static class FanControlSettings {

    public const string EnabledKey = "fanControl.enabled";

    public static bool IsEnabled(ISettings settings) {
      // Safe mode writes no fan speed this session; the saved choice is kept.
      if (Maintenance.SafeMode.IsActive)
        return false;
      // Paused after a crash or a hang (FanSafety.FanSafetyHold); the same.
      if (FanSafety.FanSafetyHold.IsActive)
        return false;
      return settings.GetValue(EnabledKey, "true") != "false";
    }

    internal static void SetEnabled(ISettings settings, bool enabled) {
      settings.SetValue(EnabledKey, enabled ? "true" : "false");
    }
  }
}
