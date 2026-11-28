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
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using OpenHardwareMonitor.Hardware.Diagnostics;

namespace OpenHardwareMonitor.Hardware.Recording {

  /// <summary>Statistics of one sensor over a recording.</summary>
  public sealed class RecordedStats {
    public int Count { get; internal set; }
    public double Min { get; internal set; } = double.NaN;
    public double Max { get; internal set; } = double.NaN;
    public double Average { get; internal set; } = double.NaN;
    /// <summary>95th percentile: what the sensor stayed under 95 % of the time.</summary>
    public double P95 { get; internal set; } = double.NaN;
    public int MaxIndex { get; internal set; } = -1;
    /// <summary>The same, only while the hardware was under load.</summary>
    public int LoadCount { get; internal set; }
    public double LoadAverage { get; internal set; } = double.NaN;
    public double LoadMax { get; internal set; } = double.NaN;
    /// <summary>The first sample a limit was active, or -1.</summary>
    public int FirstActive { get; internal set; } = -1;
  }

  /// <summary>
  /// Turns a <see cref="SensorRecording"/> into a report an AI assistant (or a
  /// person) can work from: the configuration, what peaked and when, which
  /// limits held the hardware back, and every sensor's statistics. Rules
  /// only state what the data shows; the judgement is left to the reader.
  /// </summary>
  public static class RecordingReport {

    /// <summary>CPU or GPU load at or above this counts as "under load".</summary>
    public const double LoadThreshold = 70;

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    // 13th and 14th generation desktop Core processors (Raptor Lake), which
    // Intel's Vmin shift instability guidance applies to. Mobile parts
    // (H, HX, U, P) are excluded by the word boundary after the digits.
    private static readonly Regex RaptorLakeDesktop =
      new Regex(@"\bi[3579]-1[34]\d{3}(KS|KF|K|F|T)?\b", RegexOptions.CultureInvariant);

    public sealed class Analysis {
      internal Analysis(SensorRecording recording) {
        Recording = recording;
      }

      public SensorRecording Recording { get; }
      public Dictionary<RecordedSensor, RecordedStats> Stats { get; } =
        new Dictionary<RecordedSensor, RecordedStats>();
      public bool[] CpuLoad { get; internal set; } = Array.Empty<bool>();
      public bool[] GpuLoad { get; internal set; } = Array.Empty<bool>();
      public double[] HottestCore { get; internal set; } = Array.Empty<double>();
      public List<string> Observations { get; } = new List<string>();
    }

    public static Analysis Analyze(SensorRecording recording) {
      Analysis a = new Analysis(recording);
      int n = recording.Times.Count;
      a.CpuLoad = LoadMask(Find(recording, HardwareType.CPU, SensorType.Load, "CPU Total") ??
        recording.Sensors.FirstOrDefault(s => s.HardwareType == HardwareType.CPU &&
          s.SensorType == SensorType.Load), n);
      RecordedSensor? gpuLoad = recording.Sensors.FirstOrDefault(s => IsGpu(s.HardwareType) &&
        s.SensorType == SensorType.Load && s.Name == "GPU Core");
      a.GpuLoad = LoadMask(gpuLoad, n);

      foreach (RecordedSensor sensor in recording.Sensors)
        a.Stats[sensor] = Compute(sensor, IsGpu(sensor.HardwareType) ? a.GpuLoad : a.CpuLoad);

      List<RecordedSensor> cores = recording.Sensors.Where(s => s.HardwareType == HardwareType.CPU &&
        s.SensorType == SensorType.Temperature && s.Name != "CPU Package").ToList();
      double[] hottest = new double[n];
      for (int i = 0; i < n; i++) {
        double max = double.NaN;
        foreach (RecordedSensor core in cores) {
          float v = core.values[i];
          if (!float.IsNaN(v) && (double.IsNaN(max) || v > max))
            max = v;
        }
        hottest[i] = max;
      }
      a.HottestCore = hottest;
      Observe(a);
      return a;
    }

    private static bool IsGpu(HardwareType type) {
      return type == HardwareType.GpuNvidia || type == HardwareType.GpuAti;
    }

    private static RecordedSensor? Find(SensorRecording r, HardwareType hardware, SensorType type,
      string name) {
      return r.Sensors.FirstOrDefault(s => s.HardwareType == hardware && s.SensorType == type &&
        s.Name == name);
    }

    private static bool[] LoadMask(RecordedSensor? load, int n) {
      bool[] mask = new bool[n];
      if (load == null)
        return mask;
      for (int i = 0; i < n && i < load.values.Count; i++)
        mask[i] = load.values[i] >= LoadThreshold;
      return mask;
    }

    internal static RecordedStats Compute(RecordedSensor sensor, bool[] load) {
      RecordedStats s = new RecordedStats();
      List<float> valid = new List<float>(sensor.values.Count);
      double sum = 0, loadSum = 0;
      for (int i = 0; i < sensor.values.Count; i++) {
        float v = sensor.values[i];
        if (float.IsNaN(v))
          continue;
        valid.Add(v);
        sum += v;
        if (double.IsNaN(s.Max) || v > s.Max) {
          s.Max = v;
          s.MaxIndex = i;
        }
        if (double.IsNaN(s.Min) || v < s.Min)
          s.Min = v;
        if (sensor.SensorType == SensorType.Limit && v >= 0.5f && s.FirstActive < 0)
          s.FirstActive = i;
        if (i < load.Length && load[i]) {
          s.LoadCount++;
          loadSum += v;
          if (double.IsNaN(s.LoadMax) || v > s.LoadMax)
            s.LoadMax = v;
        }
      }
      s.Count = valid.Count;
      if (s.Count > 0) {
        s.Average = sum / s.Count;
        valid.Sort();
        s.P95 = valid[Math.Min(valid.Count - 1, (int)Math.Ceiling(valid.Count * 0.95) - 1)];
      }
      if (s.LoadCount > 0)
        s.LoadAverage = loadSum / s.LoadCount;
      return s;
    }

    // ---- observations -------------------------------------------------------------

    private static void Observe(Analysis a) {
      SensorRecording r = a.Recording;
      int loadSamples = a.CpuLoad.Count(x => x);
      CpuPowerLimits? limits = r.PowerLimits;

      RecordedSensor? package = Find(r, HardwareType.CPU, SensorType.Temperature, "CPU Package");
      float? tjMax = limits?.TjMax;
      if (package != null && tjMax.HasValue && a.Stats[package].Count > 0) {
        double max = a.Stats[package].Max;
        double headroom = tjMax.Value - (limits?.TccOffset ?? 0) - max;
        if (headroom <= 1)
          a.Observations.Add("The CPU package reached its temperature limit (" + Temp(max) +
            " against TjMax " + Temp(tjMax.Value) + "): cooling, not power, decided the clocks at the peak.");
        else if (headroom <= 10)
          a.Observations.Add("The CPU package peaked at " + Temp(max) + ", " + Number(headroom, 0) +
            " °C below its limit: little thermal headroom left.");
        else
          a.Observations.Add("The CPU package peaked at " + Temp(max) + ", " + Number(headroom, 0) +
            " °C below its limit: thermal headroom remains.");
      }

      foreach (RecordedSensor limit in r.Sensors.Where(s => s.SensorType == SensorType.Limit)) {
        RecordedStats s = a.Stats[limit];
        if (s.Count == 0 || s.FirstActive < 0)
          continue;
        a.Observations.Add(limit.HardwareName + ": \"" + limit.Name + "\" was active " +
          Percent(s.Average) + " of the time" + (s.LoadCount > 0
            ? " (" + Percent(s.LoadAverage) + " while under load)" : "") +
          ", first at " + Clock(r, s.FirstActive) + ".");
      }

      RecordedSensor? power = Find(r, HardwareType.CPU, SensorType.Power, "CPU Package");
      if (power != null && limits?.Pl1Watts > 0 && limits.Pl2Watts > 0 && loadSamples > 0) {
        int atPl2 = 0, atPl1 = 0;
        for (int i = 0; i < a.CpuLoad.Length && i < power.values.Count; i++) {
          if (!a.CpuLoad[i] || float.IsNaN(power.values[i]))
            continue;
          float w = power.values[i];
          if (w >= limits.Pl2Watts.Value * 0.95f)
            atPl2++;
          else if (Math.Abs(w - limits.Pl1Watts.Value) <= limits.Pl1Watts.Value * 0.04f)
            atPl1++;
        }
        a.Observations.Add("Under load the CPU package drew " + Watts(a.Stats[power].LoadAverage) +
          " on average and " + Watts(a.Stats[power].LoadMax) + " at most. It ran at PL2 (" +
          Watts(limits.Pl2Watts.Value) + ") " + Percent((double)atPl2 / loadSamples) +
          " and at PL1 (" + Watts(limits.Pl1Watts.Value) + ") " + Percent((double)atPl1 / loadSamples) +
          " of the time under load.");
      }

      RecordedSensor? vid = Find(r, HardwareType.CPU, SensorType.Voltage, "CPU Core VID (highest)");
      if (vid != null && a.Stats[vid].Count > 0 && a.Stats[vid].Max >= 1.5)
        a.Observations.Add("The highest requested core voltage (VID) was " +
          Number(a.Stats[vid].Max, 3) + " V.");

      string? cpuName = r.Sensors.FirstOrDefault(s => s.HardwareType == HardwareType.CPU)?.HardwareName;
      uint? microcode = r.MicrocodeRevision;
      if (cpuName != null && RaptorLakeDesktop.IsMatch(cpuName) && microcode.HasValue) {
        if (microcode.Value < 0x12B)
          a.Observations.Add("This is a 13th/14th generation Core desktop processor running microcode " +
            Microcode.Format(microcode.Value) + ". Intel's fixes for the Vmin shift instability are in " +
            "0x129, 0x12B and 0x12F; a BIOS update with 0x12F or newer is strongly advised before any tuning.");
        else
          a.Observations.Add("Microcode " + Microcode.Format(microcode.Value) + " is loaded" +
            (microcode.Value >= 0x12F ? ", which includes Intel's published Vmin shift fixes up to 0x12F."
              : "; Intel's 0x12F update adds a further Vmin shift fix."));
      }

      if (loadSamples == 0)
        a.Observations.Add("The CPU never reached " + Number(LoadThreshold, 0) +
          " % load, so no load figures exist for it.");
    }

    // ---- writers -----------------------------------------------------------------

    /// <summary>Markdown for an AI assistant: context, findings, then every sensor.</summary>
    public static string ToMarkdown(Analysis a, string applicationVersion, string windows,
      string accessTier) {
      SensorRecording r = a.Recording;
      StringBuilder md = new StringBuilder();
      DateTime start = r.StartUtc.ToLocalTime();
      md.AppendLine("# Open Hardware Monitor recording");
      md.AppendLine();
      md.AppendLine("Every sensor was recorded while the computer ran a workload such as a benchmark. " +
        "\"Under load\" means CPU (or, for graphics cards, GPU) load at or above " +
        Number(LoadThreshold, 0) + " %.");
      md.AppendLine();
      md.AppendLine("## Recording");
      md.AppendLine();
      Row(md, "Started", start.ToString("yyyy-MM-dd HH:mm:ss", C));
      Row(md, "Duration", FormatDuration(r.Duration));
      Row(md, "Samples", r.Times.Count.ToString(C) + (r.Times.Count > 1
        ? " (about one every " + Number(r.Duration.TotalSeconds / Math.Max(1, r.Times.Count - 1), 1) + " s)" : ""));
      Row(md, "CPU under load", FormatDuration(TimeSpan.FromSeconds(
        r.Duration.TotalSeconds * a.CpuLoad.Count(x => x) / Math.Max(1, r.Times.Count))));
      if (a.GpuLoad.Any(x => x))
        Row(md, "GPU under load", FormatDuration(TimeSpan.FromSeconds(
          r.Duration.TotalSeconds * a.GpuLoad.Count(x => x) / Math.Max(1, r.Times.Count))));
      if (r.Truncated)
        Row(md, "Note", "The recording reached its size limit and stopped early.");
      md.AppendLine();

      md.AppendLine("## System");
      md.AppendLine();
      foreach (var group in r.Sensors.GroupBy(s => (s.HardwareType, s.HardwareName))
        .Where(g => g.Key.HardwareType != HardwareType.Heatmaster &&
          g.Key.HardwareType != HardwareType.TBalancer))
        Row(md, Describe(group.Key.HardwareType), group.Key.HardwareName);
      if (r.MicrocodeRevision.HasValue)
        Row(md, "CPU microcode", Microcode.Format(r.MicrocodeRevision.Value));
      string? bios = ReadBios();
      if (bios != null)
        Row(md, "BIOS", bios);
      Row(md, "Windows", windows);
      Row(md, "Open Hardware Monitor", applicationVersion);
      Row(md, "Sensor access", accessTier);
      md.AppendLine();

      if (r.PowerLimits != null) {
        CpuPowerLimits l = r.PowerLimits;
        md.AppendLine("## Processor power configuration");
        md.AppendLine();
        if (l.Pl1Watts.HasValue)
          Row(md, "PL1 (long duration)", Watts(l.Pl1Watts.Value) + (l.Pl1Enabled ? "" : " (disabled)") +
            (l.Pl1TimeWindowSeconds.HasValue ? ", tau " + Number(l.Pl1TimeWindowSeconds.Value, 2) + " s" : ""));
        if (l.Pl2Watts.HasValue)
          Row(md, "PL2 (short duration)", Watts(l.Pl2Watts.Value) + (l.Pl2Enabled ? "" : " (disabled)"));
        if (l.TdpWatts.HasValue)
          Row(md, "TDP", Watts(l.TdpWatts.Value));
        if (l.CurrentLimitAmps.HasValue)
          Row(md, "Current limit (IccMax)", Number(l.CurrentLimitAmps.Value, 2) + " A");
        if (l.TjMax.HasValue)
          Row(md, "TjMax", Temp(l.TjMax.Value) + (l.TccOffset > 0
            ? ", TCC offset " + l.TccOffset.Value.ToString(C) + " °C" : ""));
        Row(md, "Limits locked", l.Locked ? "yes" : "no");
        md.AppendLine();
        md.AppendLine("These are the processor's own registers. A motherboard can also set a second copy " +
          "of the power limits that cannot be read here; the processor obeys the lower one.");
        md.AppendLine();
      }

      md.AppendLine("## Key results");
      md.AppendLine();
      md.AppendLine("| Measurement | Minimum | Average | 95 % | Maximum | Average under load | Maximum under load | Peak at |");
      md.AppendLine("|---|---|---|---|---|---|---|---|");
      foreach (RecordedSensor sensor in KeySensors(r))
        StatsRow(md, a, sensor, Label(sensor));
      if (a.HottestCore.Any(v => !double.IsNaN(v))) {
        RecordedSensor synthetic = new RecordedSensor("recording/hottest-core", "Hottest CPU core", "CPU",
          HardwareType.CPU, SensorType.Temperature);
        foreach (double v in a.HottestCore)
          synthetic.values.Add((float)v);
        a.Stats[synthetic] = Compute(synthetic, a.CpuLoad);
        StatsRow(md, a, synthetic, "Hottest CPU core");
        a.Stats.Remove(synthetic);
      }
      AppendCoreClocks(md, a);
      md.AppendLine();

      md.AppendLine("## Observations");
      md.AppendLine();
      if (a.Observations.Count == 0)
        md.AppendLine("Nothing stood out.");
      foreach (string observation in a.Observations)
        md.AppendLine("- " + observation);
      md.AppendLine();

      md.AppendLine("## Questions for the AI assistant");
      md.AppendLine();
      md.AppendLine("Please analyse this recording of my PC:");
      md.AppendLine();
      md.AppendLine("1. Did the CPU or GPU throttle? Which limit (temperature, power, current) held performance back, and when?");
      md.AppendLine("2. Is the cooling adequate for this load? How much thermal headroom is left, and do the fan speeds look right?");
      md.AppendLine("3. What tuning would improve performance or lower temperatures and power: CPU power limits (PL1, PL2, tau), " +
        "undervolting (AC/DC load line or a negative voltage offset), the current limit (IccMax), the GPU power limit or " +
        "undervolting curve, and fan curves? Give concrete values to try, one change at a time, and how to test each for stability.");
      md.AppendLine("4. If I want to overclock, what is realistic for this hardware, what are the risks, and what should I watch?");
      md.AppendLine("5. Do any readings look abnormal (voltages, drive temperatures, sensors that stopped)?");
      md.AppendLine();
      if (r.Sensors.FirstOrDefault(s => s.HardwareType == HardwareType.CPU)?.HardwareName is string cpu &&
        RaptorLakeDesktop.IsMatch(cpu))
        md.AppendLine("Important: this is an Intel 13th/14th generation Core desktop processor. Intel traced its " +
          "instability (Vmin shift) to elevated core voltage, so please do not suggest raising core voltage, " +
          "and prefer undervolting and power limits over voltage increases. Compare the settings above with " +
          "Intel Default Settings for this model.");
      md.AppendLine();

      md.AppendLine("## All sensors");
      md.AppendLine();
      foreach (var group in r.Sensors.GroupBy(s => s.HardwareName)) {
        md.AppendLine("### " + Escape(group.Key));
        md.AppendLine();
        md.AppendLine("| Sensor | Minimum | Average | 95 % | Maximum | Average under load | Maximum under load | Peak at |");
        md.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (RecordedSensor sensor in group.OrderBy(s => s.SensorType).ThenBy(s => s.Name,
          StringComparer.Ordinal))
          StatsRow(md, a, sensor, Escape(sensor.Name) + " (" + TypeName(sensor.SensorType) + ")");
        md.AppendLine();
      }
      md.AppendLine("Readings for every sample are in the CSV file saved next to this report.");
      return md.ToString();
    }

    /// <summary>Every sample of every sensor: one row per sample, one column per sensor.</summary>
    public static string ToCsv(SensorRecording r) {
      StringBuilder csv = new StringBuilder();
      csv.Append("Time");
      foreach (RecordedSensor sensor in r.Sensors) {
        csv.Append(',');
        csv.Append(CsvField(sensor.HardwareName + " / " + sensor.Name + " [" +
          (sensor.SensorType == SensorType.Limit ? "active" : DiagnosticFormat.Unit(sensor.SensorType)) + "]"));
      }
      csv.AppendLine();
      for (int i = 0; i < r.Times.Count; i++) {
        csv.Append(r.Times[i].ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff", C));
        foreach (RecordedSensor sensor in r.Sensors) {
          csv.Append(',');
          float v = i < sensor.values.Count ? sensor.values[i] : float.NaN;
          if (!float.IsNaN(v))
            csv.Append(v.ToString("0.###", C));
        }
        csv.AppendLine();
      }
      return csv.ToString();
    }

    // ---- pieces -------------------------------------------------------------------

    private static IEnumerable<RecordedSensor> KeySensors(SensorRecording r) {
      (HardwareType? Hardware, SensorType Type, string Name)[] wanted = {
        (HardwareType.CPU, SensorType.Temperature, "CPU Package"),
        (HardwareType.CPU, SensorType.Power, "CPU Package"),
        (HardwareType.CPU, SensorType.Power, "CPU Cores"),
        (HardwareType.CPU, SensorType.Load, "CPU Total"),
        (HardwareType.CPU, SensorType.Voltage, "CPU Core VID (highest)"),
        (null, SensorType.Temperature, "GPU Core"),
        (null, SensorType.Temperature, "GPU Hot Spot"),
        (null, SensorType.Power, "GPU Power"),
        (null, SensorType.Load, "GPU Core"),
        (null, SensorType.Clock, "GPU Core"),
        (null, SensorType.Clock, "GPU Memory"),
        (HardwareType.RAM, SensorType.Load, "Memory"),
      };
      HashSet<RecordedSensor> seen = new HashSet<RecordedSensor>();
      foreach (var w in wanted) {
        foreach (RecordedSensor s in r.Sensors.Where(s => s.SensorType == w.Type && s.Name == w.Name &&
          (w.Hardware == null ? IsGpu(s.HardwareType) : s.HardwareType == w.Hardware))) {
          if (seen.Add(s))
            yield return s;
        }
      }
      // Fans, motherboard temperatures and drive temperatures.
      foreach (RecordedSensor s in r.Sensors.Where(s => !s.IsHidden &&
        (s.SensorType == SensorType.Fan ||
         (s.SensorType == SensorType.Temperature &&
          (s.HardwareType == HardwareType.HDD || s.HardwareType == HardwareType.SuperIO)))))
        if (seen.Add(s))
          yield return s;
    }

    private static void AppendCoreClocks(StringBuilder md, Analysis a) {
      SensorRecording r = a.Recording;
      foreach (string prefix in new[] { "P-Core", "E-Core", "CPU Core" }) {
        List<RecordedSensor> clocks = r.Sensors.Where(s => s.HardwareType == HardwareType.CPU &&
          s.SensorType == SensorType.Clock && s.Name.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        if (clocks.Count == 0)
          continue;
        double loadSum = 0, max = double.NaN;
        int loadCount = 0;
        foreach (RecordedSensor clock in clocks) {
          RecordedStats s = a.Stats[clock];
          if (s.LoadCount > 0) {
            loadSum += s.LoadAverage * s.LoadCount;
            loadCount += s.LoadCount;
          }
          if (!double.IsNaN(s.Max) && (double.IsNaN(max) || s.Max > max))
            max = s.Max;
        }
        md.AppendLine("| " + prefix + " clocks (" + clocks.Count.ToString(C) + " cores) | | | | " +
          Value(max, SensorType.Clock) + " (fastest core) | " +
          (loadCount > 0 ? Value(loadSum / loadCount, SensorType.Clock) + " (average of all cores)" : "—") +
          " | | |");
      }
    }

    private static void StatsRow(StringBuilder md, Analysis a, RecordedSensor sensor, string label) {
      if (!a.Stats.TryGetValue(sensor, out RecordedStats? s) || s.Count == 0)
        return;
      if (sensor.SensorType == SensorType.Limit) {
        md.AppendLine("| " + label + " | | active " + Percent(s.Average) + " of the time | | " +
          (s.Max >= 0.5 ? "active" : "never active") + " | " +
          (s.LoadCount > 0 ? "active " + Percent(s.LoadAverage) : "—") + " | | " +
          (s.FirstActive >= 0 ? "first " + Clock(a.Recording, s.FirstActive) : "—") + " |");
        return;
      }
      SensorType t = sensor.SensorType;
      md.AppendLine("| " + label + " | " + Value(s.Min, t) + " | " + Value(s.Average, t) + " | " +
        Value(s.P95, t) + " | " + Value(s.Max, t) + " | " +
        (s.LoadCount > 0 ? Value(s.LoadAverage, t) : "—") + " | " +
        (s.LoadCount > 0 ? Value(s.LoadMax, t) : "—") + " | " +
        (s.MaxIndex >= 0 ? Clock(a.Recording, s.MaxIndex) : "—") + " |");
    }

    private static string Label(RecordedSensor s) {
      string hardware = s.HardwareType == HardwareType.CPU ? "CPU" : IsGpu(s.HardwareType) ? "GPU"
        : s.HardwareName;
      string name = s.Name == hardware || s.Name.StartsWith(hardware + " ", StringComparison.Ordinal)
        ? s.Name : hardware + " " + s.Name;
      return Escape(name) + " (" + TypeName(s.SensorType) + ")";
    }

    private static string TypeName(SensorType type) {
      switch (type) {
        case SensorType.Temperature: return "temperature";
        case SensorType.Power: return "power";
        case SensorType.Load: return "load";
        case SensorType.Clock: return "clock";
        case SensorType.Voltage: return "voltage";
        case SensorType.Fan: return "fan";
        case SensorType.Control: return "fan output";
        case SensorType.Limit: return "limit";
        case SensorType.Throughput: return "throughput";
        default: return type.ToString().ToLowerInvariant();
      }
    }

    private static string Describe(HardwareType type) {
      switch (type) {
        case HardwareType.CPU: return "Processor";
        case HardwareType.GpuNvidia:
        case HardwareType.GpuAti: return "Graphics card";
        case HardwareType.RAM: return "Memory";
        case HardwareType.Mainboard: return "Motherboard";
        case HardwareType.SuperIO: return "Sensor chip";
        case HardwareType.HDD: return "Drive";
        default: return type.ToString();
      }
    }

    private static string? ReadBios() {
      try {
        const string key = @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS";
        string? version = Registry.GetValue(key, "BIOSVersion", null) as string;
        string? date = Registry.GetValue(key, "BIOSReleaseDate", null) as string;
        if (string.IsNullOrWhiteSpace(version))
          return null;
        return version.Trim() + (string.IsNullOrWhiteSpace(date) ? "" : " (" + date.Trim() + ")");
      } catch (Exception) {
        return null;
      }
    }

    private static void Row(StringBuilder md, string name, string value) {
      md.AppendLine("- **" + name + ":** " + Escape(value));
    }

    private static string Value(double value, SensorType type) {
      return double.IsNaN(value) ? "—" : DiagnosticFormat.WithUnit(value, type);
    }

    private static string Number(double value, int decimals) {
      return value.ToString("F" + decimals.ToString(C), C);
    }

    private static string Temp(double celsius) {
      return Number(celsius, 0) + " °C";
    }

    private static string Watts(double watts) {
      return Number(watts, 1) + " W";
    }

    private static string Percent(double share) {
      double p = share * 100;
      return (p > 0 && p < 1 ? "<1" : Number(p, 0)) + " %";
    }

    private static string Clock(SensorRecording r, int index) {
      TimeSpan offset = r.Times[index] - r.StartUtc;
      return "+" + FormatDuration(offset) + " (" + r.Times[index].ToLocalTime().ToString("HH:mm:ss", C) + ")";
    }

    private static string FormatDuration(TimeSpan span) {
      if (span < TimeSpan.Zero)
        span = TimeSpan.Zero;
      return span.TotalHours >= 1
        ? ((int)span.TotalHours).ToString(C) + ":" + span.ToString(@"mm\:ss", C)
        : span.ToString(@"m\:ss", C);
    }

    private static string Escape(string text) {
      return text.Replace("|", "\\|");
    }

    private static string CsvField(string text) {
      return text.IndexOfAny(new[] { ',', '"', '\n' }) >= 0
        ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }
  }
}
