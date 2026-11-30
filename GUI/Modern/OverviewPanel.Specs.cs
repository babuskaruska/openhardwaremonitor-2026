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
using System.Linq;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The spec sheets behind each module's Details toggle: static facts from
  /// <see cref="IHardwareSpecs"/> (model numbers, firmware, limits, modules)
  /// followed by every sensor as compact tables. Built only while a sheet is
  /// open, from values the sensor thread already read.
  /// </summary>
  partial class OverviewPanel {

    private static (SensorType Type, string Title)[] SensorGroups => new (SensorType Type, string Title)[] {
      (SensorType.Temperature, Tr("Temperatures")),
      (SensorType.Clock, Tr("Clocks")),
      (SensorType.Load, Tr("Load")),
      (SensorType.Power, Tr("Power")),
      (SensorType.Energy, Tr("Energy")),
      (SensorType.Voltage, Tr("Voltages")),
      (SensorType.Current, Tr("Currents")),
      (SensorType.Fan, Tr("Fans")),
      (SensorType.Control, Tr("Fan control")),
      (SensorType.Throughput, Tr("Throughput")),
      (SensorType.Data, Tr("Data")),
      (SensorType.SmallData, Tr("Memory")),
      (SensorType.Level, Tr("Levels")),
      (SensorType.Factor, Tr("Factors")),
      (SensorType.Flow, Tr("Flow")),
      (SensorType.Frequency, Tr("Frequencies")),
      (SensorType.TimeSpan, Tr("Times")),
      (SensorType.Timing, Tr("Timings")),
      (SensorType.Noise, Tr("Noise")),
      (SensorType.Humidity, Tr("Humidity")),
      (SensorType.Conductivity, Tr("Conductivity")),
      (SensorType.Limit, Tr("Limits"))
    };

    private List<SpecGroup> BuildSpecs(IEnumerable<IHardware> hardwareList) {
      List<SpecGroup> groups = new List<SpecGroup>();
      bool several = hardwareList.Skip(1).Any();
      foreach (IHardware hardware in hardwareList) {
        // With several devices in one module (drives, board chips) each gets
        // a heading instead of repeating its name on every group.
        if (several)
          groups.Add(new SpecGroup(hardware.Name) { Heading = true });
        string prefix = "";
        AddFacts(groups, hardware, prefix);
        List<ISensor> sensors = AllSensors(hardware).Where(s => s.Value.HasValue).ToList();
        if (hardware.HardwareType == HardwareType.CPU)
          AddCoreTable(groups, sensors, prefix);
        foreach ((SensorType type, string title) in SensorGroups) {
          List<ISensor> ofType = sensors.Where(s => s.SensorType == type &&
            !(hardware.HardwareType == HardwareType.CPU && IsCoreSensor(s))).ToList();
          if (ofType.Count == 0)
            continue;
          SpecGroup group = type == SensorType.Limit
            ? new SpecGroup(prefix + title)
            : new SpecGroup(prefix + title, Tr("Sensor"), Tr("Now"), Tr("Min"), Tr("Max"));
          foreach (ISensor sensor in ofType) {
            if (type == SensorType.Limit)
              group.Add(sensor.Name, sensor.Value > 0.5f ? Tr("Active") : Tr("Not limiting"));
            else
              group.AddRow(sensor.Name, Format(sensor, sensor.Value),
                Format(sensor, sensor.Min), Format(sensor, sensor.Max));
          }
          groups.Add(group);
        }
      }
      return groups;
    }

    private static void AddFacts(List<SpecGroup> groups, IHardware hardware, string prefix) {
      if (hardware is not IHardwareSpecs source)
        return;
      IReadOnlyList<HardwareSpec> specs;
      try {
        specs = source.GetSpecs();
      } catch (Exception) {
        // A fact that cannot be read must not cost the whole sheet.
        return;
      }
      SpecGroup? current = null;
      foreach (HardwareSpec spec in specs) {
        if (current == null || current.Title != prefix + spec.Group) {
          current = new SpecGroup(prefix + spec.Group);
          groups.Add(current);
        }
        current.Add(spec.Label, spec.Value);
      }
    }

    private static bool IsCoreSensor(ISensor sensor) {
      return sensor.DefaultName.StartsWith("P-Core #", StringComparison.Ordinal) ||
        sensor.DefaultName.StartsWith("E-Core #", StringComparison.Ordinal) ||
        sensor.DefaultName.StartsWith("CPU Core #", StringComparison.Ordinal) ||
        sensor.DefaultName == "CPU Core";
    }

    /// <summary>One row per core: clock, temperature, load and VID side by side.</summary>
    private void AddCoreTable(List<SpecGroup> groups, List<ISensor> sensors, string prefix) {
      List<string> cores = sensors.Where(s => IsCoreSensor(s) && s.SensorType == SensorType.Load)
        .Select(s => s.DefaultName).Distinct().ToList();
      if (cores.Count == 0)
        cores = sensors.Where(s => IsCoreSensor(s) && s.SensorType == SensorType.Clock)
          .Select(s => s.DefaultName).Distinct().ToList();
      if (cores.Count == 0)
        return;
      bool clocks = sensors.Any(s => IsCoreSensor(s) && s.SensorType == SensorType.Clock);
      bool temperatures = sensors.Any(s => IsCoreSensor(s) && s.SensorType == SensorType.Temperature);
      bool vids = sensors.Any(s => IsCoreSensor(s) && s.SensorType == SensorType.Voltage);
      List<string> columns = new List<string> { Tr("Core") };
      if (clocks) columns.Add(Tr("Clock"));
      if (temperatures) columns.Add(Tr("Temp"));
      columns.Add(Tr("Load"));
      if (vids) columns.Add("VID");
      SpecGroup table = new SpecGroup(prefix + Tr("Cores"), columns.ToArray());
      foreach (string core in cores) {
        string Value(SensorType type, string name) {
          ISensor? sensor = sensors.FirstOrDefault(s => s.SensorType == type && s.DefaultName == name);
          return sensor == null ? "–" : Format(sensor, sensor.Value);
        }
        List<string> cells = new List<string> { core.Replace("CPU Core", "Core") };
        if (clocks) cells.Add(Value(SensorType.Clock, core));
        if (temperatures) cells.Add(Value(SensorType.Temperature, core));
        cells.Add(Value(SensorType.Load, core));
        if (vids) cells.Add(Value(SensorType.Voltage, core + " VID"));
        table.AddRow(cells.ToArray());
      }
      groups.Add(table);
    }

    private string Format(ISensor sensor, float? value) {
      if (!value.HasValue || float.IsNaN(value.Value))
        return "–";
      float v = value.Value;
      CultureInfo c = CultureInfo.CurrentCulture;
      switch (sensor.SensorType) {
        case SensorType.Temperature: return ToDisplayTemperature(v).ToString("F1", c) + " " + TemperatureUnitText;
        case SensorType.Clock: return v >= 1000 ? (v / 1000).ToString("F2", c) + " GHz" : v.ToString("F0", c) + " MHz";
        case SensorType.Load:
        case SensorType.Control:
        case SensorType.Level: return v.ToString("F0", c) + " %";
        case SensorType.Power: return v.ToString(v < 100 ? "F1" : "F0", c) + " W";
        case SensorType.Voltage: return v.ToString("F3", c) + " V";
        case SensorType.Fan: return v.ToString("N0", c) + " RPM";
        case SensorType.Flow: return v.ToString("F0", c) + " L/h";
        case SensorType.Data: return v >= 1000 ? (v / 1024).ToString("F1", c) + " TB" : v.ToString("F1", c) + " GB";
        case SensorType.SmallData: return v >= 1024 ? (v / 1024).ToString("F1", c) + " GB" : v.ToString("F0", c) + " MB";
        case SensorType.Throughput: return v < 1 ? (v * 1024).ToString("F0", c) + " KB/s" : v.ToString("F1", c) + " MB/s";
        case SensorType.TimeSpan: return SensorTypeInfo.FormatDuration(v);
        case SensorType.Energy: return v >= 1000 ? (v / 1000).ToString("F1", c) + " Wh" : v.ToString("F0", c) + " mWh";
        case SensorType.Factor: return Math.Abs(v - Math.Round(v)) < 0.0005f ? v.ToString("N0", c) : v.ToString("F2", c);
        default: return string.Format(c, SensorTypeInfo.Format(sensor.SensorType), v);
      }
    }
  }
}
