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
using OpenHardwareMonitor.Hardware.Reports;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.Hardware.Doctor {

  /// <summary>One figure before and after a change.</summary>
  public sealed class BeforeAfterMetric {
    /// <summary>"CPU temperature at the same load".</summary>
    public string Name { get; init; } = "";
    /// <summary>The words for the headline: "CPU", "all-core score".</summary>
    public string Short { get; init; } = "";
    public string Unit { get; init; } = "";
    public double Before { get; init; }
    public double After { get; init; }
    public double Delta => After - Before;
    public double DeltaPercent => Before != 0 ? (After - Before) / Math.Abs(Before) * 100 : double.NaN;
    /// <summary>Runs, or minutes of readings, on each side.</summary>
    public double AmountBefore { get; init; }
    public double AmountAfter { get; init; }
    /// <summary>"runs" or "minutes".</summary>
    public string AmountUnit { get; init; } = "";
    /// <summary>The change is larger than the noise this kind of figure has.</summary>
    public bool Significant { get; init; }
    public bool HigherIsBetter { get; init; }
    /// <summary>Temperatures and power are compared as a difference; scores as a percentage.</summary>
    public bool Relative { get; init; }
    /// <summary>The figure got worse (and significantly so).</summary>
    public bool Worse => Significant && (HigherIsBetter ? Delta < 0 : Delta > 0);
    /// <summary>Medium when each side rests on enough data, else low.</summary>
    public HealthConfidence Confidence { get; init; }
  }

  /// <summary>A change and what moved with it.</summary>
  public sealed class BeforeAfterResult {
    public VersionChange Change { get; init; } = new VersionChange();
    public List<BeforeAfterMetric> Metrics { get; init; } = new List<BeforeAfterMetric>();
    /// <summary>"Since the BIOS update on 3 Mar: CPU 4 °C warmer at the same load, all-core score +2 %."</summary>
    public string Headline { get; init; } = "";
    public HealthItem Item { get; init; } = new HealthItem();
  }

  /// <summary>The noise floors below which a change is not called one.</summary>
  public static class BeforeAfterThresholds {
    /// <summary>A temperature at the same load must move this much, °C.</summary>
    public const double Temperature = 2.0;
    /// <summary>Power at the same load must move this much, W, and this share.</summary>
    public const double PowerWatts = 3.0;
    public const double PowerPercent = 5.0;
    /// <summary>A benchmark score must move this much, % (run-to-run noise of the quick benchmark).</summary>
    public const double Score = 2.0;
    /// <summary>A load band needs this many minutes of readings on a side.</summary>
    public const double MinBandMinutes = 10;
    /// <summary>Medium confidence for readings: this many minutes a side and two load bands.</summary>
    public const double MediumMinutes = 60;
    /// <summary>A worse temperature this large, or a score this much lower, is one to keep an eye on.</summary>
    public const double WatchTemperature = 3.0;
    public const double WatchScore = 3.0;
    /// <summary>At most this many runs a side.</summary>
    public const int MaxRuns = 5;
    /// <summary>
    /// With the long history, readings this long before and after a change
    /// are compared (two weeks, like the problem timeline), so seasons and
    /// later changes do not mix in.
    /// </summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(14);
  }

  public sealed class BeforeAfterInput {
    public DateTime NowUtc { get; set; } = DateTime.UtcNow;
    public VersionChange Change { get; set; } = new VersionChange();
    public ISensorHistorySource? History { get; set; }
    public IReadOnlyList<BenchmarkResult>? Benchmarks { get; set; }
    public IReadOnlyList<StressRunRecord>? Runs { get; set; }
  }

  /// <summary>
  /// Compares temperatures and power at the same load, benchmark scores
  /// and stability test peaks before and after a BIOS or graphics driver
  /// change. Same load means the same load band; a change below the noise
  /// floor is reported as no clear change, and a room that got warmer can
  /// look like a warmer part, so readings never give more than medium confidence.
  /// </summary>
  public static class BeforeAfterAnalyzer {

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;
    public const string Area = "Updates";

    /// <summary>The load band of a load in %.</summary>
    public static int Band(double load) => load < 10 ? 0 : load < 40 ? 1 : load < 80 ? 2 : 3;

    public static string BandName(int band) => band == 0 ? Tr("idle") : band == 1 ? Tr("light load") : band == 2 ? Tr("medium load") : Tr("heavy load");

    private static readonly (DoctorSignal Value, DoctorSignal Load)[] Pairs = {
      (DoctorSignal.CpuTemperature, DoctorSignal.CpuLoad), (DoctorSignal.CpuPower, DoctorSignal.CpuLoad),
      (DoctorSignal.GpuTemperature, DoctorSignal.GpuLoad), (DoctorSignal.GpuPower, DoctorSignal.GpuLoad)
    };

    /// <summary>Each signal's mean per load band over a span of the history.</summary>
    public static List<LoadBandStat> BandStats(ISensorHistorySource history, DateTime fromUtc, DateTime untilUtc) {
      List<LoadBandStat> stats = new List<LoadBandStat>();
      if (untilUtc <= fromUtc)
        return stats;
      foreach ((DoctorSignal value, DoctorSignal load) in Pairs) {
        if (history.Binding(value) == null || history.Binding(load) == null)
          continue;
        Dictionary<DateTime, double> loads = new Dictionary<DateTime, double>();
        foreach (SignalSample s in history.Read(load, fromUtc, untilUtc))
          loads[s.TimeUtc] = s.Value;
        // Each sample counts for the time it summarises: 30 s in the 24-hour
        // history, a minute or a quarter hour in the long history.
        double[] sum = new double[4];
        double[] minutes = new double[4];
        foreach (SignalSample s in history.Read(value, fromUtc, untilUtc)) {
          if (!loads.TryGetValue(s.TimeUtc, out double l))
            continue;
          int b = Band(l);
          double m = history.SampleSpan(value, s.TimeUtc).TotalMinutes;
          sum[b] += s.Value * m;
          minutes[b] += m;
        }
        for (int b = 0; b < 4; b++)
          if (minutes[b] > 0)
            stats.Add(new LoadBandStat { Signal = value, Band = b, Mean = sum[b] / minutes[b], Minutes = minutes[b] });
      }
      return stats;
    }

    /// <summary>
    /// Where the readings before a change start: the history's reach, but
    /// at most <see cref="BeforeAfterThresholds.Window"/> before it, so a
    /// long history compares the weeks around the change, not the seasons.
    /// </summary>
    public static DateTime BeforeFrom(ISensorHistorySource history, DateTime untilUtc) {
      TimeSpan span = history.Retention < BeforeAfterThresholds.Window ? history.Retention : BeforeAfterThresholds.Window;
      return untilUtc - span;
    }

    /// <summary>
    /// The readings after a change: the first <see cref="BeforeAfterThresholds.Window"/>
    /// after it when that has enough minutes at some load (the long history),
    /// else everything since (the 24-hour history only reaches the last day).
    /// </summary>
    internal static List<LoadBandStat> AfterStats(ISensorHistorySource history, DateTime changeUtc, DateTime nowUtc) {
      DateTime end = nowUtc.AddSeconds(1);
      if (history.Retention > BeforeAfterThresholds.Window && changeUtc + BeforeAfterThresholds.Window < end) {
        List<LoadBandStat> first = BandStats(history, changeUtc, changeUtc + BeforeAfterThresholds.Window);
        if (first.Exists(s => s.Minutes >= BeforeAfterThresholds.MinBandMinutes))
          return first;
      }
      return BandStats(history, changeUtc, end);
    }

    /// <summary>
    /// The difference after − before for one signal, averaged over the load
    /// bands both sides have <see cref="BeforeAfterThresholds.MinBandMinutes"/>
    /// in (weighted by the smaller side), with the bands and minutes used. NaN when no band qualifies.
    /// </summary>
    public static (double Delta, int Bands, double MinutesBefore, double MinutesAfter, double Before, double After) CompareBands(
      IReadOnlyList<LoadBandStat> before, IReadOnlyList<LoadBandStat> after, DoctorSignal signal) {
      double weighted = 0, weights = 0, mb = 0, ma = 0, wb = 0, wa = 0;
      int bands = 0;
      foreach (LoadBandStat b in before) {
        if (b.Signal != signal || b.Minutes < BeforeAfterThresholds.MinBandMinutes)
          continue;
        LoadBandStat? a = null;
        foreach (LoadBandStat x in after)
          if (x.Signal == signal && x.Band == b.Band)
            a = x;
        if (a == null || a.Minutes < BeforeAfterThresholds.MinBandMinutes)
          continue;
        double w = Math.Min(a.Minutes, b.Minutes);
        weighted += (a.Mean - b.Mean) * w;
        wb += b.Mean * w;
        wa += a.Mean * w;
        weights += w;
        mb += b.Minutes;
        ma += a.Minutes;
        bands++;
      }
      if (bands == 0)
        return (double.NaN, 0, 0, 0, double.NaN, double.NaN);
      return (weighted / weights, bands, mb, ma, wb / weights, wa / weights);
    }

    /// <summary>The median of a list (NaN when empty).</summary>
    public static double Median(IReadOnlyList<double> values) {
      if (values.Count == 0)
        return double.NaN;
      List<double> sorted = new List<double>(values);
      sorted.Sort();
      int mid = sorted.Count / 2;
      return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    /// <summary>
    /// The noise floor of a score in %: <see cref="BeforeAfterThresholds.Score"/>,
    /// or half the spread of either side's runs when that is larger.
    /// </summary>
    public static double ScoreNoise(IReadOnlyList<double> before, IReadOnlyList<double> after) {
      double noise = BeforeAfterThresholds.Score;
      foreach (IReadOnlyList<double> side in new[] { before, after }) {
        if (side.Count < 2)
          continue;
        double min = double.MaxValue, max = double.MinValue;
        foreach (double v in side) {
          min = Math.Min(min, v);
          max = Math.Max(max, v);
        }
        double median = Median(side);
        if (median > 0)
          noise = Math.Max(noise, (max - min) / median * 100 / 2);
      }
      return noise;
    }

    public static BeforeAfterResult Compare(BeforeAfterInput input) {
      VersionChange change = input.Change;
      bool bios = change.Kind == VersionKind.Bios;
      List<BeforeAfterMetric> metrics = new List<BeforeAfterMetric>();
      ISensorHistorySource? history = input.History;

      // Readings at the same load.
      if (history != null || change.Before.Count > 0) {
        DateTime oldEnd = change.LastSeenOldUtc ?? change.DetectedUtc;
        List<LoadBandStat> before = change.Before.Count > 0 ? change.Before : history != null
          ? BandStats(history, BeforeFrom(history, oldEnd), oldEnd) : new List<LoadBandStat>();
        List<LoadBandStat> after = history != null ? AfterStats(history, change.DetectedUtc, input.NowUtc) : new List<LoadBandStat>();
        foreach ((DoctorSignal signal, string name, string shortName, string unit, bool power) in bios
          ? new[] { (DoctorSignal.CpuTemperature, Tr("CPU temperature at the same load"), "CPU", "°C", false),
                    (DoctorSignal.CpuPower, Tr("CPU power at the same load"), "CPU", "W", true) }
          : new[] { (DoctorSignal.GpuTemperature, Tr("GPU temperature at the same load"), "GPU", "°C", false),
                    (DoctorSignal.GpuPower, Tr("GPU power at the same load"), "GPU", "W", true) }) {
          (double delta, int bands, double mb, double ma, double vb, double va) = CompareBands(before, after, signal);
          if (double.IsNaN(delta))
            continue;
          bool significant = power
            ? Math.Abs(delta) >= BeforeAfterThresholds.PowerWatts && Math.Abs(delta) >= BeforeAfterThresholds.PowerPercent / 100 * Math.Abs(vb)
            : Math.Abs(delta) >= BeforeAfterThresholds.Temperature;
          metrics.Add(new BeforeAfterMetric {
            Name = name, Short = shortName, Unit = unit, Before = vb, After = va, AmountBefore = mb, AmountAfter = ma,
            AmountUnit = "minutes", Significant = significant, HigherIsBetter = false, Relative = false,
            Confidence = bands >= 2 && mb >= BeforeAfterThresholds.MediumMinutes && ma >= BeforeAfterThresholds.MediumMinutes
              ? HealthConfidence.Medium : HealthConfidence.Low
          });
        }
      }

      // Benchmark scores of the same processor.
      if (input.Benchmarks != null) {
        string? cpu = null;
        foreach (BenchmarkResult b in input.Benchmarks)
          if (b.TimeUtc >= change.DetectedUtc)
            cpu ??= b.CpuName;
        List<BenchmarkResult> pre = new List<BenchmarkResult>(), post = new List<BenchmarkResult>();
        foreach (BenchmarkResult b in input.Benchmarks) {
          if (cpu != null && b.CpuName != cpu)
            continue;
          DateTime oldEnd = change.LastSeenOldUtc ?? change.DetectedUtc;
          if (b.TimeUtc <= oldEnd && b.TimeUtc < change.DetectedUtc) pre.Add(b);
          else if (b.TimeUtc >= change.DetectedUtc) post.Add(b);
        }
        pre.Sort((a, b) => b.TimeUtc.CompareTo(a.TimeUtc));
        post.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));
        if (pre.Count > BeforeAfterThresholds.MaxRuns) pre.RemoveRange(BeforeAfterThresholds.MaxRuns, pre.Count - BeforeAfterThresholds.MaxRuns);
        if (post.Count > BeforeAfterThresholds.MaxRuns) post.RemoveRange(BeforeAfterThresholds.MaxRuns, post.Count - BeforeAfterThresholds.MaxRuns);
        void Score(string name, string shortName, string unit, Func<BenchmarkResult, double?> get, bool higherIsBetter = true) {
          List<double> b = new List<double>(), a = new List<double>();
          foreach (BenchmarkResult r in pre) if (get(r) is double v && v > 0 && !double.IsNaN(v)) b.Add(v);
          foreach (BenchmarkResult r in post) if (get(r) is double v && v > 0 && !double.IsNaN(v)) a.Add(v);
          if (b.Count == 0 || a.Count == 0)
            return;
          double mb = Median(b), ma = Median(a);
          double pct = (ma - mb) / mb * 100;
          metrics.Add(new BeforeAfterMetric {
            Name = name, Short = shortName, Unit = unit, Before = mb, After = ma, AmountBefore = b.Count, AmountAfter = a.Count,
            AmountUnit = "runs", Significant = Math.Abs(pct) >= ScoreNoise(b, a), HigherIsBetter = higherIsBetter, Relative = true,
            Confidence = b.Count >= 2 && a.Count >= 2 ? HealthConfidence.Medium : HealthConfidence.Low
          });
        }
        if (bios) {
          Score(Tr("Single-thread score"), Tr("single-thread score"), "", r => r.CpuSingleThreadScore);
          Score(Tr("All-core score"), Tr("all-core score"), "", r => r.CpuMultiThreadScore);
          Score(Tr("Memory read"), Tr("memory read"), "GB/s", r => r.MemoryReadGBps);
          Score(Tr("Memory latency"), Tr("memory latency"), "ns", r => r.MemoryLatencyNanoseconds, false);
        } else {
          Score(Tr("GPU compute"), Tr("GPU compute"), "GFLOPS", r => r.GpuGflops);
        }
      }

      // Stability test peaks: the same test at the same intensity is the same load by construction.
      if (input.Runs != null) {
        Dictionary<string, (List<double> B, List<double> A)> peaks = new Dictionary<string, (List<double>, List<double>)>();
        foreach (StressRunRecord r in input.Runs) {
          double? peak = bios ? r.CpuTemperatureMax : r.GpuTemperatureMax;
          if (!peak.HasValue || double.IsNaN(peak.Value) || r.ActualDuration < TimeSpan.FromMinutes(2))
            continue;
          string key = r.Kind + "/" + r.Intensity;
          if (!peaks.TryGetValue(key, out var lists))
            peaks[key] = lists = (new List<double>(), new List<double>());
          if (r.StartedUtc <= (change.LastSeenOldUtc ?? change.DetectedUtc) && r.StartedUtc < change.DetectedUtc) lists.B.Add(peak.Value);
          else if (r.StartedUtc >= change.DetectedUtc) lists.A.Add(peak.Value);
        }
        string? bestKey = null;
        foreach (KeyValuePair<string, (List<double> B, List<double> A)> p in peaks)
          if (p.Value.B.Count > 0 && p.Value.A.Count > 0 && (bestKey == null || p.Value.B.Count + p.Value.A.Count >
            peaks[bestKey].B.Count + peaks[bestKey].A.Count))
            bestKey = p.Key;
        if (bestKey != null) {
          (List<double> b, List<double> a) = peaks[bestKey];
          if (b.Count > BeforeAfterThresholds.MaxRuns) b.RemoveRange(0, b.Count - BeforeAfterThresholds.MaxRuns);
          if (a.Count > BeforeAfterThresholds.MaxRuns) a.RemoveRange(BeforeAfterThresholds.MaxRuns, a.Count - BeforeAfterThresholds.MaxRuns);
          double mb = Median(b), ma = Median(a);
          metrics.Add(new BeforeAfterMetric {
            Name = TrF("{0} peak in the same stability test ({1})", bios ? "CPU" : "GPU", bestKey.Replace('/', ' ').ToLowerInvariant()),
            Short = Tr("stability test peak"), Unit = "°C", Before = mb, After = ma, AmountBefore = b.Count, AmountAfter = a.Count,
            AmountUnit = "runs", Significant = Math.Abs(ma - mb) >= BeforeAfterThresholds.Temperature, HigherIsBetter = false,
            Confidence = b.Count >= 2 && a.Count >= 2 ? HealthConfidence.Medium : HealthConfidence.Low
          });
        }
      }

      string headline = Headline(change, metrics);
      HealthItem item = new HealthItem {
        Area = Area,
        Headline = headline
      }.Named(() => bios ? TrF("BIOS {0} → {1}", change.From, change.To) : TrF("Graphics driver {0} → {1}", change.From, change.To));
      if (metrics.Count == 0) {
        item.Verdict = HealthVerdict.NotEnoughData;
      } else {
        bool watch = metrics.Exists(m => m.Worse && (m.Relative ? Math.Abs(m.DeltaPercent) >= BeforeAfterThresholds.WatchScore
          : m.Unit == "°C" && Math.Abs(m.Delta) >= BeforeAfterThresholds.WatchTemperature));
        item.Verdict = watch ? HealthVerdict.Watch : HealthVerdict.Good;
        item.Confidence = metrics.Exists(m => m.Confidence == HealthConfidence.Medium) ? HealthConfidence.Medium : HealthConfidence.Low;
      }
      item.Evidence.Add(change.LastSeenOldUtc.HasValue
        ? TrF("{0} found {1}, after the old version was last seen {2} ({3}).", Capital(change.KindLabel),
          change.DetectedUtc.ToString("yyyy-MM-dd", C), change.LastSeenOldUtc.Value.ToString("yyyy-MM-dd", C), change.SourceText)
        : TrF("{0} found {1} ({2}).", Capital(change.KindLabel), change.DetectedUtc.ToString("yyyy-MM-dd", C), change.SourceText));
      foreach (BeforeAfterMetric m in metrics)
        item.Evidence.Add(MetricLine(m));
      item.Limits = Tr("Before and after are compared at the same load band, but other things change too: the room temperature, " +
        "dust, Windows updates, background programs.") + " " + (history != null
        ? TrF("Readings come from {0}; the date is when OHM Bench first saw the new version, not when it was installed.", history.Name)
        : Tr("the date is when OHM Bench first saw the new version, not when it was installed."));
      return new BeforeAfterResult { Change = change, Metrics = metrics, Headline = headline, Item = item };
    }

    private static string Capital(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;

    /// <summary>"CPU temperature at the same load: 61.2 → 65.4 °C (+4.2 °C), 180 and 95 minutes, medium confidence".</summary>
    public static string MetricLine(BeforeAfterMetric m) {
      string format = m.Unit == "ns" || m.Unit == "GB/s" ? "0.0" : m.Relative ? "#,0" : "0.0";
      string unit = m.Unit.Length > 0 ? " " + m.Unit : "";
      string change = m.Relative ? Signed(m.DeltaPercent, "0.0") + " %" : Signed(m.Delta, "0.0") + unit;
      return TrF(m.Significant ? "{0}: {1} → {2}{3} ({4}), {5} before and {6} after." : "{0}: {1} → {2}{3} ({4}, within the noise), {5} before and {6} after.",
        m.Name, m.Before.ToString(format, C), m.After.ToString(format, C), unit, change,
        Amount(m.AmountBefore, m.AmountUnit), Amount(m.AmountAfter, m.AmountUnit));
    }

    private static string Amount(double v, string unit) {
      if (unit == "runs")
        return string.Format(C, TrNFormat((long)Math.Round(v), "{0} run", "{0} runs"), v.ToString("0", C));
      return v >= 120 ? TrF("{0} hours", (v / 60).ToString("0.#", C))
        : string.Format(C, TrNFormat((long)Math.Round(v), "{0} minutes", "{0} minutes"), v.ToString("0", C));
    }

    private static string Signed(double v, string format) => (v >= 0 ? "+" : "−") + Math.Abs(v).ToString(format, C);

    /// <summary>"Since the BIOS update on 3 Mar: CPU 4 °C warmer at the same load, all-core score +2 %."</summary>
    public static string Headline(VersionChange change, IReadOnlyList<BeforeAfterMetric> metrics) {
      string date = change.DetectedUtc.ToString(Tr("d MMM"), C);
      if (metrics.Count == 0)
        return TrF("Since the {0} on {1}: not enough readings or benchmark runs on both sides yet to compare.", change.KindLabel, date);
      List<string> parts = new List<string>();
      foreach (BeforeAfterMetric m in metrics) {
        if (!m.Significant || parts.Count >= 3)
          continue;
        if (m.Relative) {
          parts.Add(m.Short + " " + Signed(m.DeltaPercent, "0") + " %");
        } else if (m.Unit == "°C") {
          string degrees = Math.Abs(m.Delta).ToString("0", C);
          parts.Add(m.Short == Tr("stability test peak")
            ? (m.Delta > 0 ? TrF("{0} {1} °C warmer", m.Short, degrees) : TrF("{0} {1} °C cooler", m.Short, degrees))
            : m.Delta > 0 ? TrF("{0} {1} °C warmer at the same load", m.Short, degrees)
            : TrF("{0} {1} °C cooler at the same load", m.Short, degrees));
        } else {
          string watts = Math.Abs(m.Delta).ToString("0", C);
          parts.Add(m.Delta > 0 ? TrF("{0} {1} W more at the same load", m.Short, watts) : TrF("{0} {1} W less at the same load", m.Short, watts));
        }
      }
      if (parts.Count == 0)
        return TrF("Since the {0} on {1}: no clear change in temperature, power or scores.", change.KindLabel, date);
      return TrF("Since the {0} on {1}: {2}.", change.KindLabel, date, string.Join(", ", parts));
    }
  }
}
