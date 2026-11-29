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
using System.Text;

namespace OpenHardwareMonitor.Hardware.Integrations {

  /// <summary>
  /// Writes sensor readings in the Prometheus text exposition format
  /// (version 0.0.4), for GET /metrics on the web server.
  ///
  /// One gauge family per sensor type, named after the base unit Prometheus
  /// conventions ask for: temperatures in Celsius, clocks in hertz, data in
  /// bytes, timings in seconds. Loads, fan outputs, levels and humidity are
  /// ratios from 0 to 1 (Prometheus' "_ratio" convention), not percent.
  /// Every sample carries the labels hardware, hardware_type, sensor and id;
  /// the identifier is stable, the names follow what the user renamed them
  /// to. Where a reading comes from (measured, computed, estimated or
  /// calibrated) is in a separate ohm_sensor_info{id, source} 1 series: as a
  /// label on the readings it would start a new series, and break graphs and
  /// alerts, whenever a sensor is calibrated or its correction removed.
  /// Sensors without a reading are left out instead of being exported as NaN.
  /// </summary>
  public static class PrometheusExporter {

    public const string ContentType = "text/plain; version=0.0.4; charset=utf-8";

    /// <summary>The family a sensor type is exported as.</summary>
    public readonly struct Family {
      public Family(string name, string help, double scale) {
        Name = name;
        Help = help;
        Scale = scale;
      }

      /// <summary>The metric name, e.g. ohm_temperature_celsius.</summary>
      public string Name { get; }
      public string Help { get; }
      /// <summary>What a reading in the sensor's own unit is multiplied by.</summary>
      public double Scale { get; }
    }

    /// <summary>
    /// The metric family of a sensor type. Data (GiB) and small data (MiB)
    /// share ohm_data_bytes, since both are byte counts once converted.
    /// </summary>
    public static Family FamilyOf(SensorType type) {
      switch (type) {
        case SensorType.Temperature:
          return new Family("ohm_temperature_celsius", "Temperature in degrees Celsius.", 1);
        case SensorType.Voltage:
          return new Family("ohm_voltage_volts", "Voltage in volts.", 1);
        case SensorType.Current:
          return new Family("ohm_current_amperes", "Current in amperes.", 1);
        case SensorType.Power:
          return new Family("ohm_power_watts", "Power in watts.", 1);
        case SensorType.Clock:
          return new Family("ohm_clock_hertz", "Clock speed in hertz.", 1e6);
        case SensorType.Frequency:
          return new Family("ohm_frequency_hertz", "Frequency in hertz.", 1);
        case SensorType.Load:
          return new Family("ohm_load_ratio", "Load from 0 to 1.", 0.01);
        case SensorType.Control:
          return new Family("ohm_control_ratio", "Fan or pump output from 0 to 1.", 0.01);
        case SensorType.Level:
          return new Family("ohm_level_ratio", "Level (wear, charge, fill) from 0 to 1.", 0.01);
        case SensorType.Humidity:
          return new Family("ohm_humidity_ratio", "Relative humidity from 0 to 1.", 0.01);
        case SensorType.Fan:
          return new Family("ohm_fan_rpm", "Fan or pump speed in revolutions per minute.", 1);
        case SensorType.Flow:
          return new Family("ohm_flow_liters_per_hour", "Coolant flow in liters per hour.", 1);
        case SensorType.Factor:
          return new Family("ohm_factor", "Dimensionless factor or count.", 1);
        case SensorType.Data:
          return new Family("ohm_data_bytes", "Amount of data in bytes.", 1024.0 * 1024 * 1024);
        case SensorType.SmallData:
          return new Family("ohm_data_bytes", "Amount of data in bytes.", 1024.0 * 1024);
        case SensorType.Throughput:
          return new Family("ohm_throughput_bytes_per_second", "Data rate in bytes per second.", 1024.0 * 1024);
        case SensorType.Limit:
          return new Family("ohm_limit_active", "1 while a limit holds the hardware back, else 0.", 1);
        case SensorType.Energy:
          return new Family("ohm_energy_joules", "Energy in joules.", 3.6);
        case SensorType.TimeSpan:
          return new Family("ohm_time_seconds", "Duration in seconds.", 1);
        case SensorType.Timing:
          return new Family("ohm_timing_seconds", "Timing in seconds.", 1e-9);
        case SensorType.Noise:
          return new Family("ohm_noise_dba", "Noise level in A-weighted decibels.", 1);
        case SensorType.Conductivity:
          return new Family("ohm_conductivity_microsiemens_per_centimeter",
            "Coolant conductivity in microsiemens per centimeter.", 1);
        default:
          return new Family("ohm_" + SnakeCase(type.ToString()),
            "Sensor reading of type " + type + ".", 1);
      }
    }

    /// <summary>Writes the whole exposition, families in sensor type order.</summary>
    public static string Write(IEnumerable<SensorSample> samples, string? version = null) {
      // Group by family name. A family must appear as one block, and ordering
      // the blocks by sensor type keeps the output stable between scrapes.
      SortedDictionary<int, List<SensorSample>> byType = new SortedDictionary<int, List<SensorSample>>();
      foreach (SensorSample sample in samples) {
        if (!sample.Value.HasValue || !float.IsFinite(sample.Value.Value))
          continue;
        int key = (int)sample.SensorType;
        if (!byType.TryGetValue(key, out List<SensorSample>? list))
          byType.Add(key, list = new List<SensorSample>());
        list.Add(sample);
      }

      StringBuilder text = new StringBuilder(4096);
      if (version != null) {
        text.Append("# HELP ohm_build_info Open Hardware Monitor version.\n");
        text.Append("# TYPE ohm_build_info gauge\n");
        text.Append("ohm_build_info{version=\"");
        AppendLabelValue(text, version);
        text.Append("\"} 1\n");
      }

      HashSet<string> written = new HashSet<string>(StringComparer.Ordinal);
      foreach (KeyValuePair<int, List<SensorSample>> group in byType) {
        Family family = FamilyOf((SensorType)group.Key);
        if (!written.Add(family.Name))
          continue;   // already written together with a type sharing it
        text.Append("# HELP ").Append(family.Name).Append(' ');
        AppendHelp(text, family.Help);
        text.Append('\n');
        text.Append("# TYPE ").Append(family.Name).Append(" gauge\n");
        foreach (KeyValuePair<int, List<SensorSample>> other in byType) {
          Family otherFamily = FamilyOf((SensorType)other.Key);
          if (otherFamily.Name != family.Name)
            continue;
          foreach (SensorSample sample in other.Value)
            AppendSample(text, family.Name, otherFamily.Scale, sample);
        }
      }

      if (byType.Count > 0) {
        text.Append("# HELP ohm_sensor_info Where each reading comes from: measured, computed, estimated or calibrated. ")
          .Append("Join it to a reading on the id label.\n");
        text.Append("# TYPE ohm_sensor_info gauge\n");
        HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (List<SensorSample> list in byType.Values)
          foreach (SensorSample sample in list) {
            if (!ids.Add(sample.SensorId))
              continue;
            text.Append("ohm_sensor_info{id=\"");
            AppendLabelValue(text, sample.SensorId);
            text.Append("\",source=\"");
            text.Append(SensorSample.SourceLabel(sample.Source));
            text.Append("\"} 1\n");
          }
      }
      return text.ToString();
    }

    /// <summary>
    /// The energy engine's figures as two dedicated metrics, appended after
    /// <see cref="Write"/>: ohm_pc_power_watts (gauge, the whole PC from the
    /// wall) and ohm_energy_kwh_total (counter, energy since tracking began;
    /// it drops only when the recorded data is reset). Both are also exported
    /// as the "This PC" sensors in the ordinary families.
    /// </summary>
    public static string WriteEnergy(double? wallWatts, double totalKWh) {
      StringBuilder text = new StringBuilder(320);
      if (wallWatts.HasValue && double.IsFinite(wallWatts.Value)) {
        text.Append("# HELP ohm_pc_power_watts Power the whole PC draws from the wall, in watts.\n");
        text.Append("# TYPE ohm_pc_power_watts gauge\n");
        text.Append("ohm_pc_power_watts ")
          .Append(Math.Round(wallWatts.Value, 2).ToString("G15", CultureInfo.InvariantCulture)).Append('\n');
      }
      if (double.IsFinite(totalKWh) && totalKWh >= 0) {
        text.Append("# HELP ohm_energy_kwh_total Energy the PC used from the wall while monitored, in kilowatt-hours.\n");
        text.Append("# TYPE ohm_energy_kwh_total counter\n");
        text.Append("ohm_energy_kwh_total ")
          .Append(Math.Round(totalKWh, 6).ToString("G15", CultureInfo.InvariantCulture)).Append('\n');
      }
      return text.ToString();
    }

    private static void AppendSample(StringBuilder text, string name, double scale,
      SensorSample sample) {
      text.Append(name);
      text.Append("{hardware=\"");
      AppendLabelValue(text, sample.HardwareName);
      text.Append("\",hardware_type=\"");
      AppendLabelValue(text, HardwareTypeLabel(sample.HardwareType));
      text.Append("\",sensor=\"");
      AppendLabelValue(text, sample.SensorName);
      text.Append("\",id=\"");
      AppendLabelValue(text, sample.SensorId);
      text.Append("\"} ");
      text.Append(FormatValue(sample.Value!.Value, scale));
      text.Append('\n');
    }

    /// <summary>
    /// The value in the family's unit. Floats are widened through their
    /// shortest decimal form, so 45.3 stays "45.3" and not
    /// "45.29999923706055", and scaled results are rounded to 15 digits.
    /// </summary>
    public static string FormatValue(float value, double scale) {
      if (float.IsNaN(value))
        return "NaN";
      if (float.IsPositiveInfinity(value))
        return "+Inf";
      if (float.IsNegativeInfinity(value))
        return "-Inf";
      double exact = double.Parse(value.ToString("R", CultureInfo.InvariantCulture),
        NumberStyles.Float, CultureInfo.InvariantCulture);
      double scaled = exact * scale;
      return scaled.ToString("G15", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Label values escape backslash, double quote and line feed, as the
    /// exposition format requires. Anything else is UTF-8 as it is.
    /// </summary>
    public static void AppendLabelValue(StringBuilder text, string value) {
      foreach (char c in value) {
        switch (c) {
          case '\\': text.Append("\\\\"); break;
          case '"': text.Append("\\\""); break;
          case '\n': text.Append("\\n"); break;
          case '\r': break;   // never meaningful in a name; would split the line for lenient parsers
          default: text.Append(c); break;
        }
      }
    }

    /// <summary>HELP text escapes only backslash and line feed.</summary>
    private static void AppendHelp(StringBuilder text, string help) {
      foreach (char c in help) {
        if (c == '\\') text.Append("\\\\");
        else if (c == '\n') text.Append("\\n");
        else text.Append(c);
      }
    }

    /// <summary>"GpuNvidia" becomes "gpu_nvidia", "CPU" becomes "cpu".</summary>
    public static string HardwareTypeLabel(HardwareType type) {
      return SnakeCase(type.ToString());
    }

    private static string SnakeCase(string name) {
      StringBuilder s = new StringBuilder(name.Length + 4);
      for (int i = 0; i < name.Length; i++) {
        char c = name[i];
        if (char.IsUpper(c)) {
          bool boundary = i > 0 && (char.IsLower(name[i - 1]) ||
            (i + 1 < name.Length && char.IsLower(name[i + 1]) && char.IsUpper(name[i - 1])));
          if (boundary)
            s.Append('_');
          s.Append(char.ToLowerInvariant(c));
        } else if (char.IsLetterOrDigit(c)) {
          s.Append(c);
        } else {
          s.Append('_');
        }
      }
      return s.ToString();
    }
  }
}
