/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

namespace OpenHardwareMonitor.Hardware {

  /// <summary>
  /// Units, precision and names of the sensor types, in one place. The
  /// interface and the exports keep their own switches for the long-standing
  /// types (some format them specially); everything they do not handle falls
  /// back to this, so a new sensor type shows up correctly everywhere.
  /// </summary>
  public static class SensorTypeInfo {

    /// <summary>The unit symbol, without temperature conversion (°C).</summary>
    public static string Unit(SensorType type) {
      switch (type) {
        case SensorType.Voltage: return "V";
        case SensorType.Current: return "A";
        case SensorType.Clock: return "MHz";
        case SensorType.Frequency: return "Hz";
        case SensorType.Temperature: return "°C";
        case SensorType.Load:
        case SensorType.Control:
        case SensorType.Level:
        case SensorType.Humidity: return "%";
        case SensorType.Fan: return "RPM";
        case SensorType.Flow: return "L/h";
        case SensorType.Power: return "W";
        case SensorType.Energy: return "mWh";
        case SensorType.Data: return "GB";
        case SensorType.SmallData: return "MB";
        case SensorType.Throughput: return "MB/s";
        case SensorType.TimeSpan: return "s";
        case SensorType.Timing: return "ns";
        case SensorType.Noise: return "dBA";
        case SensorType.Conductivity: return "µS/cm";
        default: return "";
      }
    }

    /// <summary>Decimal places a reading is shown with.</summary>
    public static int Decimals(SensorType type) {
      switch (type) {
        case SensorType.Voltage:
        case SensorType.Factor:
          return 3;
        case SensorType.Current:
        case SensorType.Throughput:
        case SensorType.Data:
        case SensorType.Timing:
          return 2;
        case SensorType.Clock:
        case SensorType.Frequency:
        case SensorType.Fan:
        case SensorType.Flow:
        case SensorType.Energy:
        case SensorType.TimeSpan:
        case SensorType.SmallData:
        case SensorType.Limit:
          return 0;
        default:
          return 1;
      }
    }

    /// <summary>A composite format such as "{0:F2} A".</summary>
    public static string Format(SensorType type) {
      string unit = Unit(type);
      return "{0:F" + Decimals(type) + "}" + (unit.Length > 0 ? " " + unit : "");
    }

    /// <summary>
    /// A duration in seconds for people: "45 s", "12 min", "2h 05m", or
    /// whole hours from 100 h on (power supply uptimes run to thousands).
    /// </summary>
    public static string FormatDuration(float seconds) {
      System.Globalization.CultureInfo c = System.Globalization.CultureInfo.CurrentCulture;
      if (float.IsNaN(seconds) || seconds < 0)
        return "–";
      if (seconds < 60)
        return seconds.ToString("F0", c) + " s";
      double minutes = System.Math.Floor(seconds / 60.0);
      if (minutes < 60)
        return minutes.ToString("F0", c) + " min";
      double hours = System.Math.Floor(minutes / 60);
      if (hours >= 100)
        return hours.ToString("N0", c) + " h";
      return hours.ToString("F0", c) + "h " +
        (minutes - hours * 60).ToString("00", c) + "m";
    }

    /// <summary>The name of a group of sensors of this type, for headings.</summary>
    public static string Title(SensorType type, bool plural) {
      switch (type) {
        case SensorType.Voltage: return plural ? "Voltages" : "Voltage";
        case SensorType.Current: return plural ? "Currents" : "Current";
        case SensorType.Clock: return plural ? "Clock speeds" : "Clock speed";
        case SensorType.Frequency: return plural ? "Frequencies" : "Frequency";
        case SensorType.Temperature: return plural ? "Temperatures" : "Temperature";
        case SensorType.Load: return plural ? "Loads" : "Load";
        case SensorType.Fan: return plural ? "Fan speeds" : "Fan speed";
        case SensorType.Flow: return plural ? "Flow rates" : "Flow rate";
        case SensorType.Control: return plural ? "Fan outputs" : "Fan output";
        case SensorType.Level: return plural ? "Levels" : "Level";
        case SensorType.Factor: return plural ? "Factors" : "Factor";
        case SensorType.Power: return "Power";
        case SensorType.Energy: return "Energy";
        case SensorType.Data: return "Data";
        case SensorType.SmallData: return "Memory";
        case SensorType.Throughput: return "Throughput";
        case SensorType.TimeSpan: return plural ? "Times" : "Time";
        case SensorType.Timing: return plural ? "Timings" : "Timing";
        case SensorType.Noise: return "Noise";
        case SensorType.Conductivity: return "Conductivity";
        case SensorType.Humidity: return "Humidity";
        case SensorType.Limit: return plural ? "Limits" : "Limit";
        default: return type.ToString();
      }
    }
  }
}
