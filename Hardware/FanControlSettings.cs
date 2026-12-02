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

    /// <summary>
    /// The user's consent to fan control on hardware it has not been checked
    /// on yet (see <see cref="IsExperimental"/>). Off until the user turns it on.
    /// </summary>
    public const string ExperimentalKey = "fanControl.experimental";

    public static bool ExperimentalAllowed(ISettings settings) {
      return settings.GetValue(ExperimentalKey, "false") == "true";
    }

    /// <summary>
    /// A fan whose control has not been checked on real hardware: every chip
    /// but the ITE IT8689E, and every graphics card but NVIDIA's. A wrong
    /// register could stop such a fan or leave it stuck, so it is driven only
    /// with the user's consent.
    /// </summary>
    public static bool IsExperimental(IControl? control) {
      return control is Control real && real.Experimental;
    }

    /// <summary>Whether a fan speed may be written to <paramref name="control"/> now.</summary>
    public static bool MayWrite(ISettings settings, IControl? control) {
      return control != null && IsEnabled(settings) &&
        (!IsExperimental(control) || ExperimentalAllowed(settings));
    }

    internal static bool MayWrite(ISettings settings, bool verified) {
      return IsEnabled(settings) && (verified || ExperimentalAllowed(settings));
    }

    /// <summary>
    /// Gives or takes back the consent. Taking it back hands every
    /// experimental fan this application drives back to automatic control at
    /// once; giving it applies the fixed speeds that waited for it. Call under
    /// the hardware lock.
    /// </summary>
    public static void SetExperimentalAllowed(ISettings settings, bool allowed, System.Collections.Generic.IEnumerable<IElement> roots) {
      settings.SetValue(ExperimentalKey, allowed ? "true" : "false");
      IVisitor visitor = new SensorVisitor(sensor => {
        if (!(sensor.Control is Control control) || !control.Experimental)
          return;
        if (allowed)
          control.ResumeHeld();
        else if (control.ControlMode == ControlMode.Software)
          control.SetDefault();
      });
      foreach (IElement root in roots)
        root.Accept(visitor);
    }
  }
}
