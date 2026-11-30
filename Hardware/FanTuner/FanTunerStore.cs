/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;

namespace OpenHardwareMonitor.Hardware {

  /// <summary>
  /// Applies a tuned curve only when the user confirms, and keeps what the
  /// fan had before so one click puts it back. The previous setting is saved
  /// in the settings file, so the revert also works after a restart.
  /// </summary>
  public sealed class FanTunerStore {

    private readonly ISettings settings;

    public FanTunerStore(ISettings settings) {
      this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    private static string Key(string controlIdentifier) {
      return controlIdentifier + "/curve.beforeTuner";
    }

    /// <summary>True when a tuned curve was applied and can be reverted.</summary>
    public bool CanRevert(string controlIdentifier) {
      return settings.Contains(Key(controlIdentifier));
    }

    /// <summary>
    /// Saves the fan's current setting and makes <paramref name="curve"/> its
    /// curve. Call under the hardware lock.
    /// </summary>
    public void Apply(FanCurveController curves, ISensor controlSensor, FanCurve curve) {
      if (curves == null || controlSensor == null || curve == null)
        throw new ArgumentNullException(curves == null ? nameof(curves) : controlSensor == null ? nameof(controlSensor) : nameof(curve));
      string id = controlSensor.Identifier.ToString();
      // A second apply keeps the setting from before the first.
      if (!CanRevert(id)) {
        FanCurve? existing = curves.GetCurve(controlSensor);
        IControl? control = controlSensor.Control;
        string before = existing != null ? "curve:" + existing.Serialize()
          : control != null && control.ControlMode == ControlMode.Software
            ? "fixed:" + control.SoftwareValue.ToString("R", CultureInfo.InvariantCulture)
            : "auto";
        settings.SetValue(Key(id), before);
      }
      curves.SetCurve(controlSensor, curve);
    }

    /// <summary>
    /// Puts back what the fan had before the tuned curve. False when there is
    /// nothing to revert. Call under the hardware lock.
    /// </summary>
    public bool Revert(FanCurveController curves, ISensor controlSensor) {
      if (curves == null || controlSensor == null)
        throw new ArgumentNullException(curves == null ? nameof(curves) : nameof(controlSensor));
      string id = controlSensor.Identifier.ToString();
      if (!CanRevert(id))
        return false;
      string before = settings.GetValue(Key(id), "auto");
      settings.Remove(Key(id));
      IControl? control = controlSensor.Control;
      if (before.StartsWith("curve:", StringComparison.Ordinal) &&
        FanCurve.TryParse(before.Substring(6), out FanCurve? curve) && curve != null) {
        curves.SetCurve(controlSensor, curve);
        return true;
      }
      curves.RemoveCurve(controlSensor);
      if (control == null)
        return true;
      if (before.StartsWith("fixed:", StringComparison.Ordinal) &&
        float.TryParse(before.Substring(6), NumberStyles.Float, CultureInfo.InvariantCulture, out float duty) &&
        float.IsFinite(duty)) {
        control.SetSoftware(curves.LimitDuty(controlSensor, duty, false));
      } else {
        control.SetDefault();
      }
      return true;
    }

    /// <summary>Forgets the saved setting (the user kept the tuned curve and changed it since).</summary>
    public void Forget(string controlIdentifier) {
      settings.Remove(Key(controlIdentifier));
    }
  }
}
