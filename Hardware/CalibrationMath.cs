/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;

namespace OpenHardwareMonitor.Hardware {

  /// <summary>
  /// The arithmetic of the calibration wizard: a reading compared with a
  /// trusted instrument at one or two points.
  /// </summary>
  public static class CalibrationMath {

    /// <summary>Two temperature points closer than this cannot fix a factor reliably, °C.</summary>
    public const float MinTemperatureSpan = 5;

    /// <summary>A factor outside this range means a mistake, not a sensor that is off.</summary>
    public const float MinMultiplier = 0.5f;
    public const float MaxMultiplier = 2f;

    /// <summary>
    /// One point: an offset so that the sensor shows what the instrument
    /// shows. <paramref name="raw"/> is the reading before any correction.
    /// </summary>
    public static SensorCorrection OnePoint(float raw, float reference, DateTime nowUtc, string method) {
      return new SensorCorrection(1, reference - raw, nowUtc, method);
    }

    /// <summary>
    /// Two points: a factor and an offset through both. Null with a reason
    /// when the points are too close together or give an implausible factor.
    /// </summary>
    public static SensorCorrection? TwoPoint(float raw1, float reference1, float raw2, float reference2,
      float minSpan, DateTime nowUtc, string method, out string? problem) {
      problem = null;
      if (!float.IsFinite(raw1) || !float.IsFinite(raw2) || !float.IsFinite(reference1) ||
        !float.IsFinite(reference2)) {
        problem = "A reading is missing.";
        return null;
      }
      if (Math.Abs(raw2 - raw1) < minSpan || Math.Abs(reference2 - reference1) < minSpan) {
        problem = "The two points are too close together. Take the second one when the reading is at least " +
          minSpan.ToString("0", System.Globalization.CultureInfo.CurrentCulture) + " apart from the first.";
        return null;
      }
      float m = (reference2 - reference1) / (raw2 - raw1);
      if (m < MinMultiplier || m > MaxMultiplier) {
        problem = "The two points disagree too much for a sensor that is merely off. Check both readings.";
        return null;
      }
      float o = reference1 - m * raw1;
      return new SensorCorrection(m, o, nowUtc, method);
    }

    /// <summary>
    /// The energy estimate's factor from one or more wall meter points:
    /// least squares through zero, meter ≈ factor × estimate (the monitor's
    /// fixed watts already taken off the meter readings).
    /// </summary>
    public static double EnergyFactor(ReadOnlySpan<double> estimates, ReadOnlySpan<double> meters) {
      double xy = 0, xx = 0;
      int n = Math.Min(estimates.Length, meters.Length);
      for (int i = 0; i < n; i++) {
        if (!double.IsFinite(estimates[i]) || !double.IsFinite(meters[i]) || estimates[i] <= 1)
          continue;
        xy += estimates[i] * meters[i];
        xx += estimates[i] * estimates[i];
      }
      return xx > 0 ? xy / xx : double.NaN;
    }
  }
}
