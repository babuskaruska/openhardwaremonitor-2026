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
        return TrF("{0} min", minutes.ToString("F0", c));
      double hours = System.Math.Floor(minutes / 60);
      if (hours >= 100)
        return TrF("{0} h", hours.ToString("N0", c));
      return TrF("{0}h {1}m", hours.ToString("F0", c), (minutes - hours * 60).ToString("00", c));
    }

    /// <summary>The name of a group of sensors of this type, for headings.</summary>
    public static string Title(SensorType type, bool plural) {
      switch (type) {
        case SensorType.Voltage: return plural ? Tr("Voltages") : Tr("Voltage");
        case SensorType.Current: return plural ? Tr("Currents") : Tr("Current");
        case SensorType.Clock: return plural ? Tr("Clock speeds") : Tr("Clock speed");
        case SensorType.Frequency: return plural ? Tr("Frequencies") : Tr("Frequency");
        case SensorType.Temperature: return plural ? Tr("Temperatures") : Tr("Temperature");
        case SensorType.Load: return plural ? Tr("Loads") : Tr("Load");
        case SensorType.Fan: return plural ? Tr("Fan speeds") : Tr("Fan speed");
        case SensorType.Flow: return plural ? Tr("Flow rates") : Tr("Flow rate");
        case SensorType.Control: return plural ? Tr("Fan outputs") : Tr("Fan output");
        case SensorType.Level: return plural ? Tr("Levels") : Tr("Level");
        case SensorType.Factor: return plural ? Tr("Factors") : Tr("Factor");
        case SensorType.Power: return Tr("Power");
        case SensorType.Energy: return Tr("Energy");
        case SensorType.Data: return Tr("Data");
        case SensorType.SmallData: return Tr("Memory");
        case SensorType.Throughput: return Tr("Throughput");
        case SensorType.TimeSpan: return plural ? Tr("Times") : Tr("Time");
        case SensorType.Timing: return plural ? Tr("Timings") : Tr("Timing");
        case SensorType.Noise: return Tr("Noise");
        case SensorType.Conductivity: return Tr("Conductivity");
        case SensorType.Humidity: return Tr("Humidity");
        case SensorType.Limit: return plural ? Tr("Limits") : Tr("Limit");
        default: return type.ToString();
      }
    }
  }
}
