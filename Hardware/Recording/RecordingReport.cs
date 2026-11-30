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
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Localization;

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

    /// <summary>CPU load at or above this counts as "under load".</summary>
    public const double LoadThreshold = 70;

    /// <summary>
    /// A graphics card counts as busy at this core load, or when it draws at
    /// least <see cref="GpuBusyPowerShare"/> of its power limit. GPU load is
    /// the share of time any work ran, so a card at its power limit can read
    /// only 60 %; the 70 % CPU threshold missed most of a real gaming run.
    /// </summary>
    public const double GpuLoadThreshold = 50;
    public const double GpuBusyPowerShare = 0.6;

    /// <summary>
    /// A fully loaded CPU drawing less than this share of PL1, cool and with
    /// no limit flag set, is held back by something outside the processor.
    /// </summary>
    public const double LowPowerShare = 0.6;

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

      /// <summary>A few plain sentences for the top of the report, in the language of the interface.</summary>
      public List<string> Summary { get; } = new List<string>();

      /// <summary>The same sentences in English, for the report files (they are for an AI assistant).</summary>
      internal List<string> ReportSummary { get; set; } = new List<string>();

      /// <summary>
      /// Sensors that repeat another sensor of the same hardware sample for
      /// sample (a drive's "Temperature" and "Temperature Sensor 1"), mapped
      /// to the one that is shown.
      /// </summary>
      public Dictionary<RecordedSensor, RecordedSensor> Duplicates { get; } =
        new Dictionary<RecordedSensor, RecordedSensor>();

      /// <summary>True when the CPU was fully loaded but far below PL1 with no limit active.</summary>
      public bool CpuUnderpowered { get; internal set; }
    }

    /// <param name="cooling">What cooling health learned, for a line comparing
    /// this run's heavy-load temperatures with the baseline; null leaves it out.</param>
    public static Analysis Analyze(SensorRecording recording, Health.CoolingReport? cooling = null) {
      Analysis a = new Analysis(recording);
      int n = recording.Times.Count;
      a.CpuLoad = LoadMask(Find(recording, HardwareType.CPU, SensorType.Load, "CPU Total") ??
        recording.Sensors.FirstOrDefault(s => s.HardwareType == HardwareType.CPU &&
          s.SensorType == SensorType.Load), n);
      a.GpuLoad = GpuBusyMask(recording, n);

      foreach (RecordedSensor sensor in recording.Sensors)
        a.Stats[sensor] = Compute(sensor, IsGpu(sensor.HardwareType) ? a.GpuLoad : a.CpuLoad);

      List<RecordedSensor> cores = recording.Sensors.Where(s => s.HardwareType == HardwareType.CPU &&
        s.SensorType == SensorType.Temperature && s.DefaultName != "CPU Package").ToList();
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
      FindDuplicates(a);
      Observe(a);
      if (cooling != null)
        a.Observations.AddRange(Health.CoolingRecordingComparison.Describe(recording, a.CpuLoad, a.GpuLoad, cooling));
      Summarize(a, a.Summary);
      if (Translations.Current.IsSource) {
        a.ReportSummary = a.Summary;
      } else {
        using (Translations.Scope(Catalog.English))
          Summarize(a, a.ReportSummary);
      }
      return a;
    }

    private static bool[] GpuBusyMask(SensorRecording r, int n) {
      bool[] mask = new bool[n];
      foreach (RecordedSensor load in r.Sensors.Where(s => IsGpu(s.HardwareType) &&
        s.SensorType == SensorType.Load && s.DefaultName == "GPU Core")) {
        RecordedSensor? power = r.Sensors.FirstOrDefault(s => s.HardwareName == load.HardwareName &&
          s.SensorType == SensorType.Power && s.DefaultName == "GPU Power");
        RecordedSensor? limit = r.Sensors.FirstOrDefault(s => s.HardwareName == load.HardwareName &&
          s.SensorType == SensorType.Power && s.DefaultName == "GPU Power Limit");
        for (int i = 0; i < n; i++) {
          if (i < load.values.Count && load.values[i] >= GpuLoadThreshold) {
            mask[i] = true;
            continue;
          }
          if (power != null && limit != null && i < power.values.Count && i < limit.values.Count &&
            limit.values[i] > 0 && power.values[i] >= limit.values[i] * GpuBusyPowerShare)
            mask[i] = true;
        }
      }
      return mask;
    }

    /// <summary>
    /// Pairs of sensors on the same hardware that report exactly the same,
    /// changing, value in every sample. Constant sensors are left alone: two
    /// different counters can both sit at 100 % without being the same thing.
    /// </summary>
    private static void FindDuplicates(Analysis a) {
      foreach (var group in a.Recording.Sensors.GroupBy(s => (s.HardwareName, s.SensorType))) {
        List<RecordedSensor> list = group.ToList();
        for (int i = 0; i < list.Count; i++) {
          RecordedSensor first = list[i];
          if (a.Duplicates.ContainsKey(first))
            continue;
          RecordedStats s = a.Stats[first];
          if (s.Count < 2 || s.Min == s.Max || first.SensorType == SensorType.Limit)
            continue;
          for (int j = i + 1; j < list.Count; j++) {
            RecordedSensor other = list[j];
            if (!a.Duplicates.ContainsKey(other) && SameSeries(first, other))
              a.Duplicates[other] = first;
          }
        }
      }
    }

    private static bool SameSeries(RecordedSensor x, RecordedSensor y) {
      if (x.values.Count != y.values.Count)
        return false;
      for (int i = 0; i < x.values.Count; i++) {
        float a = x.values[i], b = y.values[i];
        if (float.IsNaN(a) != float.IsNaN(b) || (!float.IsNaN(a) && a != b))
          return false;
      }
      return true;
    }

    /// <summary>The names a shown sensor also stands for.</summary>
    private static List<string> AlsoKnownAs(Analysis a, RecordedSensor sensor) {
      List<string> names = new List<string>();
      foreach (KeyValuePair<RecordedSensor, RecordedSensor> pair in a.Duplicates)
        if (pair.Value == sensor)
          names.Add(pair.Key.Name);
      return names;
    }

    private static bool IsGpu(HardwareType type) {
      return type == HardwareType.GpuNvidia || type == HardwareType.GpuAti ||
        type == HardwareType.GpuIntel;
    }

    private static RecordedSensor? Find(SensorRecording r, HardwareType hardware, SensorType type,
      string name) {
      return r.Sensors.FirstOrDefault(s => s.HardwareType == hardware && s.SensorType == type &&
        s.DefaultName == name);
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
        string observation = limit.HardwareName + ": \"" + limit.Name + "\" was active " +
          Percent(s.Average) + " of the time" + (s.LoadCount > 0
            ? " (" + Percent(s.LoadAverage) + " while " + (IsGpu(limit.HardwareType) ? "busy" : "under load") +
              ")" : "") + ", first at " + Clock(r, s.FirstActive) + ".";
        string? meaning = ExplainLimit(a, limit);
        a.Observations.Add(meaning == null ? observation : observation + " " + meaning);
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

      string? underpowered = ExplainLowCpuPower(a);
      if (underpowered != null) {
        a.CpuUnderpowered = true;
        a.Observations.Add(underpowered);
      }

      // Drives that report errors: worth a look whatever the workload.
      foreach (RecordedSensor errors in r.Sensors.Where(s => s.HardwareType == HardwareType.HDD &&
        s.DefaultName == "Media Errors")) {
        RecordedStats s = a.Stats[errors];
        if (s.Count == 0 || !(s.Max > 0))
          continue;
        a.Observations.Add(errors.HardwareName + " reports " + Number(s.Max, 0) + " media errors" +
          (s.Max > s.Min ? ", " + Number(s.Max - s.Min, 0) + " of them new during the recording."
            : " (none new during the recording). Back up its data and check its health with the maker's tool."));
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

    // ---- interpretation -------------------------------------------------------------

    /// <summary>What an active limit flag means, with the readings that go with it.</summary>
    private static string? ExplainLimit(Analysis a, RecordedSensor limit) {
      RecordedStats s = a.Stats[limit];
      bool gpu = IsGpu(limit.HardwareType);
      bool[] mask = gpu ? a.GpuLoad : a.CpuLoad;
      double share = s.LoadCount > 0 ? s.LoadAverage : s.Average;
      switch (limit.DefaultName) {   // the driver's name: the user may have renamed the sensor
        case "GPU Thermal Slowdown": {
          RecordedSensor? temperature = OnSameHardware(a, limit, SensorType.Temperature, "GPU Core");
          (double low, double high) = RangeWhileActive(temperature, limit, mask);
          string range = double.IsNaN(low) ? "" : " at " + TempRange(low, high);
          RecordedSensor? fan = OnSameHardware(a, limit, SensorType.Control, "GPU Fan");
          (double fanLow, double fanHigh) = RangeWhileActive(fan, limit, mask);
          string fans = double.IsNaN(fanLow) ? "" : ", with the fan at " + PercentRange(fanLow, fanHigh) + ",";
          return share >= 0.25
            ? "The card sat at its temperature target" + range + fans + " and lowered its clocks to stay " +
              "there, so cooling (case airflow, the fan curve, dust, thermal paste or pads) decided its " +
              "speed. A lower power limit or an undervolt gives about the same performance, cooler."
            : "It touched its temperature target" + range + " now and then; cooling is close to its limit.";
        }
        case "GPU Power Limit Reached": {
          RecordedSensor? limitWatts = OnSameHardware(a, limit, SensorType.Power, "GPU Power Limit");
          string watts = limitWatts != null && a.Stats[limitWatts].Count > 0
            ? " (" + Watts(a.Stats[limitWatts].Max) + ")" : "";
          return share >= 0.25
            ? "The card drew its full power limit" + watts + " for much of the run, so power capped " +
              "its clocks. That is normal for a demanding game or benchmark."
            : "It reached its power limit" + watts + " in short bursts only.";
        }
        case "GPU Hardware Slowdown":
          return "The card's own protection cut its clocks hard. Common causes are a power supply or " +
            "cable signalling overload, very hot memory or voltage regulators, or a loose power connector.";
        case "Thermal Throttling":
          return "The processor lowered its clocks because a core reached its temperature limit.";
        case "PROCHOT":
          return "PROCHOT is the emergency brake: the motherboard or the processor signalled overheating " +
            "(often the voltage regulators), forcing the processor to its lowest clocks.";
        case "Power Limit (PL1/PL2)":
          return "The processor reached a power limit (PL1 or PL2) and capped its clocks to stay within it.";
        default:
          return null;
      }
    }

    /// <summary>
    /// The CPU worked at full load but used much less power than its own
    /// long-duration limit allows, stayed cool and never flagged a limit.
    /// Then something outside the processor's limits kept the clocks down,
    /// which is worth fixing before any tuning.
    /// </summary>
    private static string? ExplainLowCpuPower(Analysis a) {
      SensorRecording r = a.Recording;
      RecordedSensor? load = Find(r, HardwareType.CPU, SensorType.Load, "CPU Total");
      RecordedSensor? power = Find(r, HardwareType.CPU, SensorType.Power, "CPU Package");
      float? pl1 = r.PowerLimits?.Pl1Watts;
      if (load == null || power == null || !(pl1 > 0))
        return null;
      RecordedStats loadStats = a.Stats[load], powerStats = a.Stats[power];
      int loadSamples = a.CpuLoad.Count(x => x);
      if (loadSamples < 10 || loadSamples < a.CpuLoad.Length / 4 ||
        !(loadStats.LoadAverage >= 95) || !(powerStats.LoadAverage < pl1.Value * LowPowerShare))
        return null;

      foreach (RecordedSensor flag in r.Sensors.Where(s => s.HardwareType == HardwareType.CPU &&
        s.SensorType == SensorType.Limit))
        if (a.Stats[flag].LoadCount > 0 && a.Stats[flag].LoadAverage > 0.05)
          return null;

      RecordedSensor? package = Find(r, HardwareType.CPU, SensorType.Temperature, "CPU Package");
      float? tjMax = r.PowerLimits?.TjMax;
      string temperature = "";
      if (package != null && a.Stats[package].LoadCount > 0) {
        double hot = a.Stats[package].LoadMax;
        if (tjMax.HasValue && tjMax.Value - (r.PowerLimits?.TccOffset ?? 0) - hot < 15)
          return null;
        temperature = ", stayed at " + Temp(a.Stats[package].LoadAverage) + " on average";
      }

      StringBuilder text = new StringBuilder();
      text.Append("The CPU was fully loaded (" + Number(loadStats.LoadAverage, 0) + " % under load) but drew only " +
        Watts(powerStats.LoadAverage) + " on average, " + Percent(powerStats.LoadAverage / pl1.Value) +
        " of its " + Watts(pl1.Value) + " PL1" + temperature + ", and no throttling flag was set. ");
      text.Append("Its own power and temperature limits did not hold it back; it was asked for low clocks. ");

      (double pAverage, double pMax) = CoreClocks(a, "P-Core");
      if (double.IsNaN(pAverage))
        (pAverage, pMax) = CoreClocks(a, "CPU Core");
      RecordedSensor? vid = Find(r, HardwareType.CPU, SensorType.Voltage, "CPU Core VID (highest)");
      if (!double.IsNaN(pAverage))
        text.Append("The performance cores averaged " + Value(pAverage, SensorType.Clock) + " under load against " +
          Value(pMax, SensorType.Clock) + " seen in the recording" +
          (vid != null && a.Stats[vid].LoadCount > 0
            ? ", at a requested voltage of about " + Number(a.Stats[vid].LoadAverage, 2) + " V" : "") + ". ");

      double spread = StandardDeviation(power, a.CpuLoad);
      bool flat = !double.IsNaN(spread) && spread < powerStats.LoadAverage * 0.03;
      text.Append("Likely causes, most common first: ");
      text.Append("(1) Windows power settings: a power plan or power mode that limits the processor " +
        "(\"Maximum processor state\" below 100 %, \"Best power efficiency\", or battery saver); ");
      text.Append("(2) the workload ran in Efficiency mode (the green leaf in Task Manager) or at low or " +
        "background priority, which Windows keeps on slow, efficient clocks; ");
      text.Append("(3) a light workload: threads that mostly wait for memory or for each other still count " +
        "as 100 % load; ");
      text.Append("(4) a lower power or current limit set in the BIOS or by a tuning tool" +
        (flat ? ", which fits here because package power stayed nearly constant at " +
          Watts(powerStats.LoadAverage) + "." : ", which would show as a flat power line.") + " ");
      text.Append("Check the power mode and the workload's priority first, then repeat the recording.");
      return text.ToString();
    }

    private static RecordedSensor? OnSameHardware(Analysis a, RecordedSensor of, SensorType type, string name) {
      return a.Recording.Sensors.FirstOrDefault(s => s.HardwareName == of.HardwareName &&
        s.SensorType == type && s.DefaultName == name);
    }

    /// <summary>
    /// The usual range of <paramref name="sensor"/> while <paramref name="limit"/>
    /// was active (and the hardware busy, when it ever was): 5th percentile to maximum.
    /// </summary>
    private static (double Low, double High) RangeWhileActive(RecordedSensor? sensor,
      RecordedSensor limit, bool[] mask) {
      if (sensor == null)
        return (double.NaN, double.NaN);
      bool anyBusy = mask.Any(x => x);
      List<float> values = new List<float>();
      for (int i = 0; i < limit.values.Count && i < sensor.values.Count; i++) {
        if (!(limit.values[i] >= 0.5f) || (anyBusy && (i >= mask.Length || !mask[i])))
          continue;
        float v = sensor.values[i];
        if (!float.IsNaN(v))
          values.Add(v);
      }
      if (values.Count == 0)
        return (double.NaN, double.NaN);
      values.Sort();
      return (values[(int)Math.Floor((values.Count - 1) * 0.05)], values[values.Count - 1]);
    }

    private static (double LoadAverage, double Max) CoreClocks(Analysis a, string prefix) {
      double loadSum = 0, max = double.NaN;
      int loadCount = 0;
      foreach (RecordedSensor clock in a.Recording.Sensors.Where(s => s.HardwareType == HardwareType.CPU &&
        s.SensorType == SensorType.Clock && s.DefaultName.StartsWith(prefix, StringComparison.Ordinal))) {
        RecordedStats s = a.Stats[clock];
        if (s.LoadCount > 0) {
          loadSum += s.LoadAverage * s.LoadCount;
          loadCount += s.LoadCount;
        }
        if (!double.IsNaN(s.Max) && (double.IsNaN(max) || s.Max > max))
          max = s.Max;
      }
      return (loadCount > 0 ? loadSum / loadCount : double.NaN, max);
    }

    private static double StandardDeviation(RecordedSensor sensor, bool[] mask) {
      double sum = 0, squares = 0;
      int count = 0;
      for (int i = 0; i < sensor.values.Count && i < mask.Length; i++) {
        float v = sensor.values[i];
        if (!mask[i] || float.IsNaN(v))
          continue;
        sum += v;
        squares += (double)v * v;
        count++;
      }
      if (count < 2)
        return double.NaN;
      double mean = sum / count;
      return Math.Sqrt(Math.Max(0, squares / count - mean * mean));
    }

    // ---- summary ------------------------------------------------------------------

    /// <summary>A few sentences a person reads first: how long, what was loaded, what held it back.</summary>
    private static void Summarize(Analysis a, List<string> summary) {
      SensorRecording r = a.Recording;
      int n = Math.Max(1, r.Times.Count);
      TimeSpan cpuTime = TimeSpan.FromSeconds(r.Duration.TotalSeconds * a.CpuLoad.Count(x => x) / n);
      TimeSpan gpuTime = TimeSpan.FromSeconds(r.Duration.TotalSeconds * a.GpuLoad.Count(x => x) / n);
      summary.Add(a.GpuLoad.Any(x => x)
        ? TrF("Recorded {0}: the CPU was under load for {1} and the graphics card busy for {2}.",
          FormatDuration(r.Duration), FormatDuration(cpuTime), FormatDuration(gpuTime))
        : TrF("Recorded {0}: the CPU was under load for {1}.", FormatDuration(r.Duration), FormatDuration(cpuTime)));

      string? cpu = SummarizeCpu(a);
      if (cpu != null)
        summary.Add(cpu);
      foreach (string gpu in SummarizeGpus(a))
        summary.Add(gpu);
      foreach (RecordedSensor errors in r.Sensors.Where(s => s.HardwareType == HardwareType.HDD &&
        s.DefaultName == "Media Errors" && a.Stats[s].Max > 0))
        summary.Add(TrF("Drive: {0} reports {1}; keep a backup.", errors.HardwareName,
          TrN((long)Math.Round(a.Stats[errors].Max, MidpointRounding.AwayFromZero), "{0} media errors", "{0} media errors")));
    }

    private static string? SummarizeCpu(Analysis a) {
      SensorRecording r = a.Recording;
      if (!a.CpuLoad.Any(x => x))
        return null;
      RecordedSensor? package = Find(r, HardwareType.CPU, SensorType.Temperature, "CPU Package");
      float? tjMax = r.PowerLimits?.TjMax;
      double limit = tjMax.HasValue ? tjMax.Value - (r.PowerLimits?.TccOffset ?? 0) : double.NaN;
      double peak = package != null && a.Stats[package].Count > 0 ? a.Stats[package].Max : double.NaN;
      if (!double.IsNaN(peak) && !double.IsNaN(limit) && limit - peak <= 1)
        return TrF("CPU: reached its temperature limit ({0}), so cooling decided its clocks at the peak.", Temp(peak));

      foreach (RecordedSensor flag in r.Sensors.Where(s => s.HardwareType == HardwareType.CPU &&
        s.SensorType == SensorType.Limit)) {
        RecordedStats s = a.Stats[flag];
        if (s.LoadCount > 0 && s.LoadAverage >= 0.1)
          return double.IsNaN(peak)
            ? TrF("CPU: held back by \"{0}\" {1} of the load time.", flag.Name, Percent(s.LoadAverage))
            : TrF("CPU: held back by \"{0}\" {1} of the load time, peaking at {2}.", flag.Name, Percent(s.LoadAverage), Temp(peak));
      }

      if (a.CpuUnderpowered) {
        RecordedSensor power = Find(r, HardwareType.CPU, SensorType.Power, "CPU Package")!;
        return TrF("CPU: fully loaded but drew only {0} of the {1} it may use (PL1), cool and without throttling: " +
          "something outside the processor kept its clocks low, most often the Windows power mode or a " +
          "workload in Efficiency mode. See Observations.", Watts(a.Stats[power].LoadAverage), Watts(r.PowerLimits!.Pl1Watts!.Value));
      }

      if (double.IsNaN(peak))
        return null;
      return double.IsNaN(limit)
        ? TrF("CPU: peaked at {0}, with no throttling.", Temp(peak))
        : TrF("CPU: peaked at {0}, {1} °C below its limit, with no throttling.", Temp(peak), Number(limit - peak, 0));
    }

    private static IEnumerable<string> SummarizeGpus(Analysis a) {
      SensorRecording r = a.Recording;
      if (!a.GpuLoad.Any(x => x))
        yield break;
      foreach (string card in r.Sensors.Where(s => IsGpu(s.HardwareType)).Select(s => s.HardwareName)
        .Distinct()) {
        RecordedSensor? thermal = r.Sensors.FirstOrDefault(s => s.HardwareName == card &&
          s.SensorType == SensorType.Limit && s.DefaultName == "GPU Thermal Slowdown");
        RecordedSensor? power = r.Sensors.FirstOrDefault(s => s.HardwareName == card &&
          s.SensorType == SensorType.Limit && s.DefaultName == "GPU Power Limit Reached");
        RecordedSensor? temperature = r.Sensors.FirstOrDefault(s => s.HardwareName == card &&
          s.SensorType == SensorType.Temperature && s.DefaultName == "GPU Core");
        double thermalShare = thermal != null && a.Stats[thermal].LoadCount > 0 ? a.Stats[thermal].LoadAverage : 0;
        double powerShare = power != null && a.Stats[power].LoadCount > 0 ? a.Stats[power].LoadAverage : 0;
        List<string> parts = new List<string>();
        if (thermalShare >= 0.25) {
          (double low, double high) = RangeWhileActive(temperature, thermal!, a.GpuLoad);
          parts.Add(double.IsNaN(low)
            ? TrF("sat at its temperature target {0} of the busy time, so cooling limited its clocks", Percent(thermalShare))
            : TrF("sat at its temperature target ({0}) {1} of the busy time, so cooling limited its clocks",
              TempRange(low, high), Percent(thermalShare)));
        }
        if (powerShare >= 0.25)
          parts.Add(parts.Count > 0
            ? TrF("it was also at its power limit {0} of the busy time", Percent(powerShare))
            : TrF("was at its power limit {0} of the busy time", Percent(powerShare)));
        if (parts.Count == 0) {
          double peak = temperature != null && a.Stats[temperature].Count > 0 ? a.Stats[temperature].Max : double.NaN;
          parts.Add(double.IsNaN(peak) ? Tr("no limit held it back") : TrF("no limit held it back; it peaked at {0}", Temp(peak)));
        }
        yield return TrF("Graphics card ({0}): {1}.", card, string.Join("; ", parts));
      }
    }

    // ---- writers -----------------------------------------------------------------

    /// <summary>Markdown for an AI assistant: context, findings, then every sensor.</summary>
    public static string ToMarkdown(Analysis a, string applicationVersion, string windows,
      string accessTier) {
      SensorRecording r = a.Recording;
      StringBuilder md = new StringBuilder();
      DateTime start = r.StartUtc.ToLocalTime();
      md.AppendLine("# OHM Bench recording");
      md.AppendLine();
      md.AppendLine("Every sensor was recorded while the computer ran a workload such as a benchmark. " +
        "\"Under load\" means CPU load at or above " + Number(LoadThreshold, 0) + " %; a graphics card " +
        "counts as busy at " + Number(GpuLoadThreshold, 0) + " % load or " +
        Number(GpuBusyPowerShare * 100, 0) + " % of its power limit.");
      md.AppendLine();
      if (a.ReportSummary.Count > 0) {
        md.AppendLine("## Summary");
        md.AppendLine();
        foreach (string line in a.ReportSummary)
          md.AppendLine("- " + Escape(line));
        md.AppendLine();
      }
      md.AppendLine("## Recording");
      md.AppendLine();
      Row(md, "Started", start.ToString("yyyy-MM-dd HH:mm:ss", C));
      Row(md, "Duration", FormatDuration(r.Duration));
      Row(md, "Samples", r.Times.Count.ToString(C) + (r.Times.Count > 1
        ? " (about one every " + Number(r.Duration.TotalSeconds / Math.Max(1, r.Times.Count - 1), 1) + " s)" : ""));
      Row(md, "CPU under load", FormatDuration(TimeSpan.FromSeconds(
        r.Duration.TotalSeconds * a.CpuLoad.Count(x => x) / Math.Max(1, r.Times.Count))));
      if (a.GpuLoad.Any(x => x))
        Row(md, "GPU busy", FormatDuration(TimeSpan.FromSeconds(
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
      Row(md, "OHM Bench", applicationVersion);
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
        if (l.PptWatts.HasValue)
          Row(md, "PPT (package power)", Watts(l.PptWatts.Value));
        if (l.TdcAmps.HasValue)
          Row(md, "TDC (sustained current)", Number(l.TdcAmps.Value, 1) + " A");
        if (l.EdcAmps.HasValue)
          Row(md, "EDC (peak current)", Number(l.EdcAmps.Value, 1) + " A");
        bool amdOnly = l.IsAmd && !l.Pl1Watts.HasValue;
        if (l.TjMax.HasValue)
          Row(md, amdOnly ? "Thermal limit" : "TjMax", Temp(l.TjMax.Value) + (l.TccOffset > 0
            ? ", TCC offset " + l.TccOffset.Value.ToString(C) + " °C" : ""));
        if (!amdOnly)
          Row(md, "Limits locked", l.Locked ? "yes" : "no");
        md.AppendLine();
        md.AppendLine(amdOnly
          ? "These are the limits the processor's SMU firmware currently applies, from its power table."
          : "These are the processor's own registers. A motherboard can also set a second copy " +
            "of the power limits that cannot be read here; the processor obeys the lower one.");
        md.AppendLine();
      }

      md.AppendLine("## Key results");
      md.AppendLine();
      md.AppendLine("| Measurement | Minimum | Average | 95 % | Maximum | Average under load | Maximum under load | Peak at |");
      md.AppendLine("|---|---|---|---|---|---|---|---|");
      foreach (RecordedSensor sensor in KeySensors(r))
        if (!a.Duplicates.ContainsKey(sensor))
          StatsRow(md, a, sensor, Label(sensor) + AlsoLabel(a, sensor));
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
          if (!a.Duplicates.ContainsKey(sensor))
            StatsRow(md, a, sensor, Escape(sensor.Name) + " (" + TypeName(sensor.SensorType) + ")" +
              AlsoLabel(a, sensor));
        md.AppendLine();
      }
      md.AppendLine("Readings for every sample are in the CSV file saved next to this report.");
      return md.ToString();
    }

    /// <summary>
    /// The same analysis as JSON, for scripts and tools: the setup, the
    /// summary and observations, and every sensor's statistics. The samples
    /// themselves stay in the CSV file.
    /// </summary>
    public static string ToJson(Analysis a, string applicationVersion, string windows,
      string accessTier) {
      SensorRecording r = a.Recording;
      using MemoryStream stream = new MemoryStream();
      using (Utf8JsonWriter json = new Utf8JsonWriter(stream, new JsonWriterOptions {
        Indented = true,
        // Sensor and hardware names contain characters such as '+' and '°'.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
      })) {
        json.WriteStartObject();
        json.WriteString("format", "ohm-recording");
        json.WriteNumber("formatVersion", 1);
        json.WriteString("application", applicationVersion);
        json.WriteString("windows", windows);
        json.WriteString("sensorAccess", accessTier);

        json.WriteStartObject("recording");
        json.WriteString("start", new DateTimeOffset(DateTime.SpecifyKind(r.StartUtc, DateTimeKind.Utc))
          .ToLocalTime().ToString("yyyy-MM-ddTHH:mm:sszzz", C));
        json.WriteNumber("durationSeconds", Math.Round(r.Duration.TotalSeconds, 1));
        json.WriteNumber("samples", r.Times.Count);
        int n = Math.Max(1, r.Times.Count);
        json.WriteNumber("cpuLoadSeconds", Math.Round(r.Duration.TotalSeconds * a.CpuLoad.Count(x => x) / n, 1));
        json.WriteNumber("gpuBusySeconds", Math.Round(r.Duration.TotalSeconds * a.GpuLoad.Count(x => x) / n, 1));
        json.WriteNumber("cpuLoadThresholdPercent", LoadThreshold);
        json.WriteNumber("gpuLoadThresholdPercent", GpuLoadThreshold);
        json.WriteBoolean("truncated", r.Truncated);
        json.WriteEndObject();

        json.WriteStartArray("hardware");
        foreach (var group in r.Sensors.GroupBy(s => (s.HardwareType, s.HardwareName))) {
          json.WriteStartObject();
          json.WriteString("type", group.Key.HardwareType.ToString());
          json.WriteString("name", group.Key.HardwareName);
          json.WriteEndObject();
        }
        json.WriteEndArray();
        if (r.MicrocodeRevision.HasValue)
          json.WriteString("cpuMicrocode", Microcode.Format(r.MicrocodeRevision.Value));
        string? bios = ReadBios();
        if (bios != null)
          json.WriteString("bios", bios);

        if (r.PowerLimits != null) {
          CpuPowerLimits l = r.PowerLimits;
          json.WriteStartObject("cpuPowerLimits");
          WriteNumber(json, "pl1Watts", l.Pl1Watts);
          json.WriteBoolean("pl1Enabled", l.Pl1Enabled);
          WriteNumber(json, "pl1TimeWindowSeconds", l.Pl1TimeWindowSeconds);
          WriteNumber(json, "pl2Watts", l.Pl2Watts);
          json.WriteBoolean("pl2Enabled", l.Pl2Enabled);
          WriteNumber(json, "tdpWatts", l.TdpWatts);
          WriteNumber(json, "currentLimitAmps", l.CurrentLimitAmps);
          WriteNumber(json, "tjMax", l.TjMax);
          WriteNumber(json, "tccOffset", l.TccOffset);
          if (l.IsAmd) {
            WriteNumber(json, "pptWatts", l.PptWatts);
            WriteNumber(json, "tdcAmps", l.TdcAmps);
            WriteNumber(json, "edcAmps", l.EdcAmps);
          }
          json.WriteBoolean("locked", l.Locked);
          json.WriteEndObject();
        }

        json.WriteStartArray("summary");
        foreach (string line in a.ReportSummary)
          json.WriteStringValue(line);
        json.WriteEndArray();
        json.WriteStartArray("observations");
        foreach (string line in a.Observations)
          json.WriteStringValue(line);
        json.WriteEndArray();
        json.WriteBoolean("cpuUnderpowered", a.CpuUnderpowered);

        json.WriteStartArray("sensors");
        foreach (RecordedSensor sensor in r.Sensors) {
          if (!a.Stats.TryGetValue(sensor, out RecordedStats? s))
            continue;
          json.WriteStartObject();
          json.WriteString("identifier", sensor.Identifier);
          json.WriteString("hardware", sensor.HardwareName);
          json.WriteString("hardwareType", sensor.HardwareType.ToString());
          json.WriteString("name", sensor.Name);
          json.WriteString("type", sensor.SensorType.ToString());
          json.WriteString("unit", sensor.SensorType == SensorType.Limit ? "active"
            : DiagnosticFormat.Unit(sensor.SensorType));
          if (a.Duplicates.TryGetValue(sensor, out RecordedSensor? same))
            json.WriteString("sameAs", same.Identifier);
          json.WriteNumber("samples", s.Count);
          WriteNumber(json, "min", s.Min);
          WriteNumber(json, "average", s.Average);
          WriteNumber(json, "p95", s.P95);
          WriteNumber(json, "max", s.Max);
          json.WriteNumber("loadSamples", s.LoadCount);
          WriteNumber(json, "loadAverage", s.LoadAverage);
          WriteNumber(json, "loadMax", s.LoadMax);
          if (s.MaxIndex >= 0)
            json.WriteNumber("maxAtSeconds", Math.Round((r.Times[s.MaxIndex] - r.StartUtc).TotalSeconds, 1));
          if (sensor.SensorType == SensorType.Limit) {
            WriteNumber(json, "activeShare", s.Average);
            WriteNumber(json, "activeShareUnderLoad", s.LoadAverage);
            if (s.FirstActive >= 0)
              json.WriteNumber("firstActiveAtSeconds",
                Math.Round((r.Times[s.FirstActive] - r.StartUtc).TotalSeconds, 1));
          }
          json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
      }
      return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteNumber(Utf8JsonWriter json, string name, double? value) {
      if (value.HasValue && double.IsFinite(value.Value))
        json.WriteNumber(name, Math.Round(value.Value, 4));
      else
        json.WriteNull(name);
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
        foreach (RecordedSensor s in r.Sensors.Where(s => s.SensorType == w.Type && s.DefaultName == w.Name &&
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
          s.SensorType == SensorType.Clock && s.DefaultName.StartsWith(prefix, StringComparison.Ordinal)).ToList();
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

    /// <summary>Names the duplicates a row stands for, so nothing seems missing.</summary>
    private static string AlsoLabel(Analysis a, RecordedSensor sensor) {
      List<string> names = AlsoKnownAs(a, sensor);
      return names.Count == 0 ? "" : ", same as " + Escape(string.Join(", ", names));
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
        case HardwareType.GpuAti:
        case HardwareType.GpuIntel: return "Graphics card";
        case HardwareType.Network: return "Network adapter";
        case HardwareType.Battery: return "Battery";
        case HardwareType.Psu: return "Power supply";
        case HardwareType.Cooler: return "Cooler";
        case HardwareType.PowerMonitor: return "Power monitor";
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

    private static string TempRange(double low, double high) {
      return Math.Round(low) == Math.Round(high) ? Temp(high) : Number(low, 0) + "–" + Temp(high);
    }

    private static string PercentRange(double low, double high) {
      return Math.Round(low) == Math.Round(high) ? Number(high, 0) + " %"
        : Number(low, 0) + "–" + Number(high, 0) + " %";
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
