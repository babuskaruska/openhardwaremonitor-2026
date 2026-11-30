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

namespace OpenHardwareMonitor.Hardware.Integrations.Rtss {

  /// <summary>
  /// The overlay text: short labels and whole numbers, one device per line
  /// ("CPU  62°C  35%  88W") or everything on one line, so it stays out of
  /// the way of the game.
  /// </summary>
  public static class RtssOverlayText {

    public static string Build(IReadOnlyList<SensorSample> samples, bool singleLine,
      bool fahrenheit) {
      // Group by hardware in order of first appearance.
      List<string> order = new List<string>();
      Dictionary<string, List<SensorSample>> groups = new Dictionary<string, List<SensorSample>>(StringComparer.Ordinal);
      foreach (SensorSample sample in samples) {
        if (!groups.TryGetValue(sample.HardwareId, out List<SensorSample>? list)) {
          groups.Add(sample.HardwareId, list = new List<SensorSample>());
          order.Add(sample.HardwareId);
        }
        list.Add(sample);
      }

      // Two graphics cards (or drives) get numbered labels.
      Dictionary<string, int> labelCounts = new Dictionary<string, int>(StringComparer.Ordinal);
      foreach (string id in order) {
        string label = Label(groups[id][0].HardwareType, groups[id][0].HardwareName);
        labelCounts[label] = labelCounts.TryGetValue(label, out int n) ? n + 1 : 1;
      }
      Dictionary<string, int> labelSeen = new Dictionary<string, int>(StringComparer.Ordinal);

      StringBuilder text = new StringBuilder(128);
      foreach (string id in order) {
        List<SensorSample> group = groups[id];
        string label = Label(group[0].HardwareType, group[0].HardwareName);
        if (labelCounts[label] > 1) {
          int index = labelSeen.TryGetValue(label, out int seen) ? seen + 1 : 1;
          labelSeen[label] = index;
          label += index.ToString(CultureInfo.InvariantCulture);
        }

        if (text.Length > 0)
          text.Append(singleLine ? "   " : "\n");
        text.Append(label);
        foreach (SensorSample sample in group)
          text.Append("  ").Append(FormatValue(sample.SensorType, sample.Value, fahrenheit));
      }
      return text.ToString();
    }

    /// <summary>
    /// Game lab's line, first in the overlay: "FPS 92  1% 61  10.9ms" (the
    /// frame rate over the last second, the session's 1 % low and the mean
    /// frame time). A missing figure is left out.
    /// </summary>
    public static string GameLine(double fps, double low1Fps, double frameTimeMs) {
      CultureInfo c = CultureInfo.InvariantCulture;
      StringBuilder text = new StringBuilder(32);
      text.Append("FPS ").Append(double.IsFinite(fps) ? Math.Round(fps).ToString("0", c) : "-");
      if (double.IsFinite(low1Fps))
        text.Append("  1% ").Append(Math.Round(low1Fps).ToString("0", c));
      if (double.IsFinite(frameTimeMs))
        text.Append("  ").Append(frameTimeMs.ToString("0.0", c)).Append("ms");
      return text.ToString();
    }

    /// <summary>A short label for a device: CPU, GPU, RAM, or its name, cut short.</summary>
    public static string Label(HardwareType type, string name) {
      switch (type) {
        case HardwareType.CPU: return "CPU";
        case HardwareType.GpuNvidia:
        case HardwareType.GpuAti:
        case HardwareType.GpuIntel: return "GPU";
        case HardwareType.RAM: return "RAM";
        case HardwareType.HDD: return "Disk";
        case HardwareType.Mainboard:
        case HardwareType.SuperIO: return "Board";
        case HardwareType.Psu: return "PSU";
        case HardwareType.Cooler: return "Cooler";
        case HardwareType.Network: return "Net";
        case HardwareType.Battery: return "Battery";
      }
      // Angle brackets start RTSS formatting tags: drop whole tags, then
      // any stray bracket.
      string cleaned = System.Text.RegularExpressions.Regex.Replace(name, "<[^<>]*>", "")
        .Replace("<", "").Replace(">", "").Trim();
      return cleaned.Length > 14 ? cleaned.Substring(0, 14) : cleaned;
    }

    /// <summary>A compact reading such as "62°C", "35%", "88W" or "1.25V".</summary>
    public static string FormatValue(SensorType type, float? value, bool fahrenheit) {
      if (!value.HasValue || !float.IsFinite(value.Value))
        return "-";
      CultureInfo c = CultureInfo.InvariantCulture;
      float v = value.Value;
      switch (type) {
        case SensorType.Temperature:
          return fahrenheit
            ? (v * 1.8f + 32).ToString("F0", c) + "°F"
            : v.ToString("F0", c) + "°C";
        case SensorType.Load:
        case SensorType.Control:
        case SensorType.Level:
        case SensorType.Humidity:
          return v.ToString("F0", c) + "%";
        case SensorType.Power: return v.ToString(v < 10 ? "F1" : "F0", c) + "W";
        case SensorType.Voltage: return v.ToString("F2", c) + "V";
        case SensorType.Current: return v.ToString("F1", c) + "A";
        case SensorType.Clock:
          return v >= 1000 ? (v / 1000).ToString("F2", c) + "GHz" : v.ToString("F0", c) + "MHz";
        case SensorType.Frequency: return v.ToString("F0", c) + "Hz";
        case SensorType.Fan: return v.ToString("F0", c) + "rpm";
        case SensorType.Flow: return v.ToString("F0", c) + "L/h";
        case SensorType.Data: return v.ToString("F1", c) + "GB";
        case SensorType.SmallData: return v.ToString("F0", c) + "MB";
        case SensorType.Throughput: return v.ToString(v < 10 ? "F1" : "F0", c) + "MB/s";
        case SensorType.Noise: return v.ToString("F0", c) + "dBA";
        default:
          return v.ToString("0.##", c) + SensorTypeInfo.Unit(type);
      }
    }
  }
}
