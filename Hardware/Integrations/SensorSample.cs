/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Integrations {

  /// <summary>
  /// One sensor reading together with the names an integration labels it
  /// with. A value copy: the strings are shared with the sensor tree, so
  /// taking a snapshot costs one array and no string work, and the snapshot
  /// can be read on any thread after the sensor thread has moved on.
  /// </summary>
  public readonly record struct SensorSample(
    string HardwareId,
    string HardwareName,
    HardwareType HardwareType,
    string SensorId,
    string SensorName,
    SensorType SensorType,
    float? Value,
    SensorSource Source = SensorSource.Measured,
    SensorQuality Quality = SensorQuality.Good) {

    /// <summary>Reads one sensor. Call it under the hardware lock.</summary>
    public static SensorSample From(ISensor sensor) {
      IHardware hardware = sensor.Hardware;
      return new SensorSample(hardware.Identifier.ToString(), hardware.Name,
        hardware.HardwareType, sensor.Identifier.ToString(), sensor.Name,
        sensor.SensorType, sensor.Value, sensor.Source, sensor.Quality);
    }

    /// <summary>"measured", "computed", "estimated", "calibrated" or "none", for exports.</summary>
    public static string SourceLabel(SensorSource source) {
      switch (source) {
        case SensorSource.Computed: return "computed";
        case SensorSource.Estimated: return "estimated";
        case SensorSource.Calibrated: return "calibrated";
        case SensorSource.NoReading: return "none";
        default: return "measured";
      }
    }

    /// <summary>"good", or the problems joined by commas ("stuck,gaps"), for exports.</summary>
    public static string QualityLabel(SensorQuality quality) {
      if (quality == SensorQuality.Good)
        return "good";
      string text = "";
      if ((quality & SensorQuality.OutOfRange) != 0) text += ",out_of_range";
      if ((quality & SensorQuality.Stuck) != 0) text += ",stuck";
      if ((quality & SensorQuality.Unstable) != 0) text += ",unstable";
      if ((quality & SensorQuality.Gaps) != 0) text += ",gaps";
      return text.Substring(1);
    }
  }

  public static class SensorSamples {

    /// <summary>
    /// Every sensor of the given hardware and its sub-hardware, in tree
    /// order. Call it where reading the tree is safe (the UI thread or under
    /// the hardware lock).
    /// </summary>
    public static List<SensorSample> Collect(IEnumerable<IHardware> hardware,
      Func<ISensor, bool>? include = null) {
      List<SensorSample> samples = new List<SensorSample>();
      foreach (IHardware item in hardware)
        Collect(item, include, samples);
      return samples;
    }

    private static void Collect(IHardware hardware, Func<ISensor, bool>? include,
      List<SensorSample> samples) {
      foreach (ISensor sensor in hardware.Sensors) {
        if (include == null || include(sensor))
          samples.Add(SensorSample.From(sensor));
      }
      foreach (IHardware sub in hardware.SubHardware)
        Collect(sub, include, samples);
    }

    /// <summary>
    /// A topic- and id-safe form of a sensor or hardware identifier:
    /// "/intelcpu/0/temperature/0" becomes "intelcpu_0_temperature_0".
    /// Only a-z, 0-9 and underscores remain.
    /// </summary>
    public static string ObjectId(string identifier) {
      char[] buffer = new char[identifier.Length];
      int length = 0;
      bool pendingSeparator = false;
      foreach (char c in identifier) {
        char lower = char.ToLowerInvariant(c);
        bool keep = (lower >= 'a' && lower <= 'z') || (lower >= '0' && lower <= '9');
        if (!keep) {
          pendingSeparator = length > 0;
          continue;
        }
        if (pendingSeparator) {
          buffer[length++] = '_';
          pendingSeparator = false;
        }
        buffer[length++] = lower;
      }
      return length == 0 ? "unnamed" : new string(buffer, 0, length);
    }
  }
}
