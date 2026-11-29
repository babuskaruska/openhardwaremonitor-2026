/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Plain words about a sensor's source, quality and corrections, shared by
  /// the Sensors page, the customise dialog and the calibration wizard.
  /// </summary>
  internal static class SensorText {

    /// <summary>The short mark shown before a reading; null for a plain measured one.</summary>
    public static string? Mark(ISensor sensor, out bool warning) {
      warning = false;
      SensorQuality quality = sensor.Quality;
      if (quality != SensorQuality.Good) {
        warning = true;
        if ((quality & SensorQuality.OutOfRange) != 0) return "RANGE";
        if ((quality & SensorQuality.Stuck) != 0) return "STUCK";
        if ((quality & SensorQuality.Unstable) != 0) return "JUMPS";
        return "GAPS";
      }
      switch (sensor.Source) {
        case SensorSource.Estimated: return "EST";
        case SensorSource.Calibrated: return "CAL";
        default: return null;
      }
    }

    public static string SourceName(SensorSource source) {
      switch (source) {
        case SensorSource.Computed: return "Computed";
        case SensorSource.Estimated: return "Estimated";
        case SensorSource.Calibrated: return "Calibrated";
        case SensorSource.NoReading: return "No reading";
        default: return "Measured";
      }
    }

    /// <summary>One sentence about where the reading comes from.</summary>
    public static string SourceSentence(ISensor sensor, UnitManager? units) {
      SensorSource source = sensor.Source;
      if (source == SensorSource.Calibrated) {
        SensorCorrection c = sensor.Correction;
        if (!c.IsNone) {
          string text = "Calibrated: your correction " + Correction(c, sensor.SensorType, units) + " is applied";
          if (c.CalibratedUtc.HasValue)
            text += ", found on " + Date(c.CalibratedUtc.Value) +
              (c.Method != null ? " with a " + c.Method.ToLowerInvariant() : "");
          return text + ".";
        }
        // The energy estimate scaled to a wall meter: the engine's own words.
      }
      string? detail = sensor.SourceDetail;
      if (detail != null)
        return detail;
      return source == SensorSource.Measured ? "Measured: read directly from the hardware sensor." :
        SourceName(source) + ".";
    }

    /// <summary>
    /// The tooltip: original name, source, quality and the reading before a
    /// correction. Null for a plain measured, healthy, unrenamed sensor.
    /// </summary>
    public static string? Explain(ISensor sensor, UnitManager? units, Func<float?, string> format) {
      List<string> lines = new List<string>(4);
      string original = sensor.DefaultName;
      if (original != null && original != sensor.Name)
        lines.Add("Hardware name: " + original);
      SensorSource source = sensor.Source;
      if (source != SensorSource.Measured && source != SensorSource.NoReading)
        lines.Add(SourceSentence(sensor, units));
      string? reason = sensor.QualityReason;
      if (reason != null)
        lines.Add(reason);
      if (source == SensorSource.Calibrated && !sensor.Correction.IsNone && sensor.RawValue.HasValue)
        lines.Add("Before your correction: " + format(sensor.RawValue));
      return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    /// <summary>"× 1.020 + 1.5 °C" in the display unit; temperature offsets follow °F.</summary>
    public static string Correction(SensorCorrection c, SensorType type, UnitManager? units) {
      CultureInfo culture = CultureInfo.CurrentCulture;
      bool fahrenheit = type == SensorType.Temperature && units?.TemperatureUnit == TemperatureUnit.Fahrenheit;
      string unit = type == SensorType.Temperature ? (fahrenheit ? "°F" : "°C") : SensorTypeInfo.Unit(type);
      float offset = fahrenheit ? c.Offset * 1.8f : c.Offset;
      string text = "";
      if (c.Multiplier != 1)
        text = "× " + c.Multiplier.ToString("0.000", culture);
      if (offset != 0)
        text += (text.Length > 0 ? " " : "") + (offset < 0 ? "− " : "+ ") +
          Math.Abs(offset).ToString("0.##", culture) + (unit.Length > 0 ? " " + unit : "");
      return text.Length > 0 ? text : "none";
    }

    public static string Date(DateTime utc) {
      return utc.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    }
  }
}
