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
using OpenHardwareMonitor.Hardware.Recording;

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>
  /// One line for a recording report: how the recording's heavy-load
  /// temperatures compare with what cooling health learned as normal.
  /// </summary>
  public static class CoolingRecordingComparison {

    /// <summary>Heavy samples needed (after skipping each stretch's first minute).</summary>
    public const int MinSamples = 120;

    /// <summary>
    /// Observations for the processor and graphics cards, or none when the
    /// recording has too little heavy load, no room sensor or no baseline.
    /// </summary>
    /// <param name="cpuLoad">Per sample, whether the processor was loaded (the report's mask).</param>
    /// <param name="gpuLoad">Per sample, whether the graphics card was loaded.</param>
    public static IReadOnlyList<string> Describe(SensorRecording recording, bool[] cpuLoad, bool[] gpuLoad,
      CoolingReport report) {
      List<string> lines = new List<string>();
      if (recording == null || report == null || report.AmbientSensorId == null)
        return lines;
      RecordedSensor? ambient = Find(recording, report.AmbientSensorId);
      if (ambient == null)
        return lines;
      foreach (ComponentHealth component in report.Components) {
        if (component.Kind != CoolingComponentKind.Cpu && component.Kind != CoolingComponentKind.Gpu)
          continue;
        CoolingBandSummary? baseline = component.Band(LoadBand.Heavy).Baseline;
        if (baseline == null || double.IsNaN(baseline.Resistance))
          continue;
        int colon = component.Id.IndexOf(':');
        RecordedSensor? temperature = Find(recording, component.Id.Substring(colon + 1));
        if (temperature == null)
          continue;
        RecordedSensor? power = FindPower(recording, temperature, component.Kind);
        if (power == null)
          continue;
        bool[] mask = component.Kind == CoolingComponentKind.Cpu ? cpuLoad : gpuLoad;

        double t = 0, a = 0, p = 0;
        int n = 0, stretch = 0;
        for (int i = 0; i < recording.Times.Count; i++) {
          bool loaded = i < mask.Length && mask[i];
          stretch = loaded ? stretch + 1 : 0;
          if (stretch <= 60 || i >= temperature.Values.Count || i >= ambient.Values.Count || i >= power.Values.Count)
            continue;
          float tv = temperature.Values[i], av = ambient.Values[i], pv = power.Values[i];
          if (float.IsNaN(tv) || float.IsNaN(av) || float.IsNaN(pv) || pv <= 0)
            continue;
          t += tv;
          a += av;
          p += pv;
          n++;
        }
        if (n < MinSamples)
          continue;
        double meanPower = p / n;
        double resistance = (t - a) / n / meanPower;
        double change = resistance / baseline.Resistance - 1;
        CultureInfo c = CultureInfo.InvariantCulture;
        object[] args = { Lower(component.Name), resistance.ToString("0.000", c), meanPower.ToString("0", c),
          baseline.Resistance.ToString("0.000", c), baseline.MeanPower.ToString("0", c),
          (Math.Abs(change) * 100).ToString("0", c) };
        string line = Math.Abs(change) < 0.05
          ? TrF("Compared with cooling health's learned baseline, the {0} ran about as warm per watt as normal under " +
            "heavy load: {1} °C/W above room temperature at {2} W, against {3} °C/W at {4} W.", args)
          : change > 0
            ? TrF("Compared with cooling health's learned baseline, the {0} ran {5} % hotter per watt than normal under " +
              "heavy load: {1} °C/W above room temperature at {2} W, against {3} °C/W at {4} W.", args)
            : TrF("Compared with cooling health's learned baseline, the {0} ran {5} % cooler per watt than normal under " +
              "heavy load: {1} °C/W above room temperature at {2} W, against {3} °C/W at {4} W.", args);
        if (change >= CoolingThresholds.ResistanceWatch && Math.Abs(meanPower / baseline.MeanPower - 1) < 0.3)
          line += " " + Tr("If this persists, check for dust and the fans.");
        lines.Add(line);
      }
      return lines;
    }

    private static string Lower(string name) {
      return name == Tr("Processor") ? Tr("processor") : name == Tr("Graphics card") ? Tr("graphics card") : name;
    }

    private static RecordedSensor? Find(SensorRecording recording, string identifier) {
      foreach (RecordedSensor sensor in recording.Sensors)
        if (sensor.Identifier == identifier)
          return sensor;
      return null;
    }

    private static RecordedSensor? FindPower(SensorRecording recording, RecordedSensor temperature,
      CoolingComponentKind kind) {
      string[] names = kind == CoolingComponentKind.Cpu
        ? new[] { "CPU Package", "Package", "CPU PPT" }
        : new[] { "GPU Power", "GPU Package", "GPU PPT", "GPU Total" };
      foreach (string name in names)
        foreach (RecordedSensor sensor in recording.Sensors)
          if (sensor.SensorType == SensorType.Power && sensor.HardwareName == temperature.HardwareName &&
            string.Equals(sensor.Name, name, StringComparison.OrdinalIgnoreCase))
            return sensor;
      return null;
    }
  }
}
