/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.History {

  /// <summary>How much a finding can be trusted, from how much data it rests on.</summary>
  public enum HistoryConfidence {
    /// <summary>Too little data to say anything; nothing is concluded.</summary>
    NotEnoughData,
    Low,
    Medium,
    High
  }

  /// <summary>Readings of one series at one load band over a time range (steady minutes only).</summary>
  public sealed class LoadBandStatistics {
    public LoadBand Band { get; internal set; }
    public DateTime FromUtc { get; internal set; }
    public DateTime ToUtc { get; internal set; }

    /// <summary>Minutes of steady readings at this load.</summary>
    public double Minutes { get; internal set; }

    /// <summary>Different days those minutes fall on.</summary>
    public int Days { get; internal set; }
    public double Median { get; internal set; } = double.NaN;

    /// <summary>Median absolute deviation, scaled to match a standard deviation (× 1.4826).</summary>
    public double Spread { get; internal set; } = double.NaN;
    public double Mean { get; internal set; } = double.NaN;
    public double P10 { get; internal set; } = double.NaN;
    public double P90 { get; internal set; } = double.NaN;
    public double Minimum { get; internal set; } = double.NaN;
    public double Maximum { get; internal set; } = double.NaN;

    /// <summary>The tier the numbers come from (minute slices, or quarter hours for older data).</summary>
    public HistoryTier Tier { get; internal set; }
  }

  /// <summary>One load band of a comparison between now and the past.</summary>
  public sealed class BandComparison {
    public LoadBand Band { get; internal set; }
    public LoadBandStatistics? Now { get; internal set; }
    public LoadBandStatistics? Past { get; internal set; }

    /// <summary>Now minus then, in the sensor's unit; NaN when either side has too little data.</summary>
    public double Change { get; internal set; } = double.NaN;
    public HistoryConfidence Confidence { get; internal set; }
  }

  /// <summary>A sensor now against the same load some time ago.</summary>
  public sealed class PastComparison {
    public string Sensor { get; internal set; } = "";
    public string Name { get; internal set; } = "";
    public SensorType SensorType { get; internal set; }

    /// <summary>How far back: 7, 30 or 365 days.</summary>
    public int DaysAgo { get; internal set; }
    public DateTime NowFromUtc { get; internal set; }
    public DateTime PastFromUtc { get; internal set; }
    public DateTime PastToUtc { get; internal set; }
    public IReadOnlyList<BandComparison> Bands { get; internal set; } = Array.Empty<BandComparison>();

    /// <summary>Whether any band has enough data on both sides.</summary>
    public bool HasResult {
      get {
        foreach (BandComparison b in Bands)
          if (b.Confidence != HistoryConfidence.NotEnoughData)
            return true;
        return false;
      }
    }

    /// <summary>What the comparison cannot see, in plain words.</summary>
    public IReadOnlyList<string> Limits { get; internal set; } = Array.Empty<string>();
  }

  /// <summary>A temperature unusually high for its load, against the 30 days before.</summary>
  public sealed class TemperatureAnomaly {
    public string Sensor { get; internal set; } = "";
    public string Name { get; internal set; } = "";
    public string HardwareName { get; internal set; } = "";

    /// <summary>"cpu", "gpu", "drive" or "other".</summary>
    public string Part { get; internal set; } = "other";
    public LoadBand Band { get; internal set; }

    /// <summary>The recent median, °C.</summary>
    public double Recent { get; internal set; }
    public double RecentMinutes { get; internal set; }

    /// <summary>The usual median at this load over the baseline, °C.</summary>
    public double Usual { get; internal set; }
    public double UsualSpread { get; internal set; }
    public double UsualMinutes { get; internal set; }
    public int UsualDays { get; internal set; }

    /// <summary>Recent minus usual, °C.</summary>
    public double Change { get { return Recent - Usual; } }

    /// <summary>The change in robust standard deviations.</summary>
    public double Score { get; internal set; }
    public HistoryConfidence Confidence { get; internal set; }
    public DateTime RecentFromUtc { get; internal set; }
    public DateTime UsualFromUtc { get; internal set; }
    public DateTime UsualToUtc { get; internal set; }
  }

  /// <summary>
  /// The statistics behind comparisons, anomalies and findings: load bands
  /// (the same edges and names as cooling health: Idle below 5 %, Light to
  /// 30 %, Medium to 70 %, Heavy above), steady minutes, and robust numbers
  /// (median and median absolute deviation) that one odd hour cannot move.
  /// </summary>
  public static class HistoryAnalysis {

    /// <summary>A band counts with at least this many minutes on each side.</summary>
    public const double MinimumMinutes = 30;

    /// <summary>From this many minutes on each side, and days, a result can be "high" confidence.</summary>
    public const double SolidMinutes = 120;
    public const int SolidDays = 3;

    // Anomalies: the baseline needs this much, and a change must be this large.
    public const double AnomalyBaselineMinutes = 300;
    public const int AnomalyBaselineDays = 5;
    public const double AnomalyRecentMinutes = 30;
    public const double AnomalyScore = 3.5;
    public const double AnomalyDegrees = 4;

    /// <summary>The spread never counts as smaller than this, °C, so a very steady sensor is not oversensitive.</summary>
    public const double MinimumSpread = 0.75;

    public static LoadBand Band(double load) {
      return (LoadBand)ComponentRuntime.RawBand(load);
    }

    /// <summary>A reading with the load band of its slice.</summary>
    internal readonly struct Banded {
      public Banded(DateTime timeUtc, double value, LoadBand band, double minutes, double load) {
        TimeUtc = timeUtc;
        Value = value;
        Band = band;
        Minutes = minutes;
        Load = load;
      }

      public DateTime TimeUtc { get; }
      public double Value { get; }

      /// <summary>The load of the slice, % (0 for a series without one).</summary>
      public double Load { get; }
      public LoadBand Band { get; }
      public double Minutes { get; }
    }

    /// <summary>
    /// Pairs each slice of <paramref name="target"/> with the load of the same
    /// slice (the higher of the two loads) and keeps the steady ones: on the
    /// minute tier the slice before must be in the same band, so the minutes
    /// right after a load change (still heating up or cooling down) do not
    /// count. Quarter-hour slices are averages already and all count. A
    /// series without any load counts as idle throughout.
    /// </summary>
    internal static List<Banded> Pair(IReadOnlyList<HistoryPoint> target, IReadOnlyList<HistoryPoint>? load,
      IReadOnlyList<HistoryPoint>? extraLoad, HistoryTier tier) {
      List<Banded> result = new List<Banded>(target.Count);
      int slice = LongHistoryFormat.SliceSeconds(tier);
      double minutes = slice > 0 ? slice / 60.0 : 1;
      Dictionary<DateTime, double>? loads = null;
      if (load != null || extraLoad != null) {
        loads = new Dictionary<DateTime, double>(target.Count);
        foreach (IReadOnlyList<HistoryPoint>? list in new[] { load, extraLoad }) {
          if (list == null)
            continue;
          foreach (HistoryPoint p in list) {
            if (!float.IsFinite(p.Average))
              continue;
            loads[p.TimeUtc] = loads.TryGetValue(p.TimeUtc, out double other) ? Math.Max(other, p.Average)
              : p.Average;
          }
        }
      }
      DateTime previousTime = default;
      LoadBand previousBand = LoadBand.Idle;
      bool hasPrevious = false;
      foreach (HistoryPoint p in target) {
        if (!float.IsFinite(p.Average))
          continue;
        LoadBand band;
        double l = 0;
        if (loads == null) {
          band = LoadBand.Idle;
        } else if (loads.TryGetValue(p.TimeUtc, out l)) {
          band = Band(l);
        } else {
          hasPrevious = false;
          continue;
        }
        bool steady = tier != HistoryTier.Minute ||
          (hasPrevious && (p.TimeUtc - previousTime).TotalSeconds <= slice && previousBand == band);
        if (steady)
          result.Add(new Banded(p.TimeUtc, p.Average, band, minutes, l));
        previousTime = p.TimeUtc;
        previousBand = band;
        hasPrevious = true;
      }
      return result;
    }

    /// <summary>Statistics of one band, or null when it has no readings at all.</summary>
    internal static LoadBandStatistics? Statistics(List<Banded> readings, LoadBand band, DateTime fromUtc,
      DateTime toUtc, HistoryTier tier) {
      List<double> values = new List<double>();
      HashSet<DateTime> days = new HashSet<DateTime>();
      double minutes = 0, sum = 0;
      foreach (Banded b in readings) {
        if (b.Band != band || b.TimeUtc < fromUtc || b.TimeUtc >= toUtc)
          continue;
        values.Add(b.Value);
        minutes += b.Minutes;
        sum += b.Value;
        days.Add(b.TimeUtc.Date);
      }
      if (values.Count == 0)
        return null;
      values.Sort();
      double median = SortedPercentile(values, 0.5);
      return new LoadBandStatistics {
        Band = band,
        FromUtc = fromUtc,
        ToUtc = toUtc,
        Minutes = minutes,
        Days = days.Count,
        Median = median,
        Spread = ScaledMad(values, median),
        Mean = sum / values.Count,
        P10 = SortedPercentile(values, 0.1),
        P90 = SortedPercentile(values, 0.9),
        Minimum = values[0],
        Maximum = values[values.Count - 1],
        Tier = tier
      };
    }

    /// <summary>The value at <paramref name="fraction"/> of sorted values, interpolated.</summary>
    public static double SortedPercentile(IReadOnlyList<double> sorted, double fraction) {
      if (sorted.Count == 0)
        return double.NaN;
      double position = Math.Max(0, Math.Min(1, fraction)) * (sorted.Count - 1);
      int lower = (int)Math.Floor(position);
      int upper = Math.Min(sorted.Count - 1, lower + 1);
      return sorted[lower] + (sorted[upper] - sorted[lower]) * (position - lower);
    }

    public static double Median(IEnumerable<double> values) {
      List<double> list = new List<double>(values);
      list.Sort();
      return SortedPercentile(list, 0.5);
    }

    /// <summary>The median absolute deviation × 1.4826 (a standard deviation for normal data).</summary>
    public static double ScaledMad(IReadOnlyList<double> values, double median) {
      if (values.Count == 0)
        return double.NaN;
      List<double> deviations = new List<double>(values.Count);
      foreach (double v in values)
        deviations.Add(Math.Abs(v - median));
      deviations.Sort();
      return SortedPercentile(deviations, 0.5) * 1.4826;
    }

    /// <summary>How sure a comparison of two windows can be, from the minutes and days behind each.</summary>
    public static HistoryConfidence Confidence(LoadBandStatistics? a, LoadBandStatistics? b) {
      if (a == null || b == null || a.Minutes < MinimumMinutes || b.Minutes < MinimumMinutes)
        return HistoryConfidence.NotEnoughData;
      if (a.Minutes >= SolidMinutes && b.Minutes >= SolidMinutes && a.Days >= SolidDays && b.Days >= SolidDays)
        return HistoryConfidence.High;
      if (a.Minutes >= SolidMinutes / 2 && b.Minutes >= SolidMinutes / 2)
        return HistoryConfidence.Medium;
      return HistoryConfidence.Low;
    }

    /// <summary>Compares two sets of banded readings band by band.</summary>
    internal static List<BandComparison> Compare(List<Banded> now, DateTime nowFrom, DateTime nowTo,
      HistoryTier nowTier, List<Banded> past, DateTime pastFrom, DateTime pastTo, HistoryTier pastTier) {
      List<BandComparison> bands = new List<BandComparison>();
      foreach (LoadBand band in CoolingBands.All) {
        LoadBandStatistics? a = Statistics(now, band, nowFrom, nowTo, nowTier);
        LoadBandStatistics? b = Statistics(past, band, pastFrom, pastTo, pastTier);
        HistoryConfidence confidence = Confidence(a, b);
        bands.Add(new BandComparison {
          Band = band,
          Now = a,
          Past = b,
          Confidence = confidence,
          Change = confidence == HistoryConfidence.NotEnoughData ? double.NaN : a!.Median - b!.Median
        });
      }
      return bands;
    }

    /// <summary>A change between two windows at the same load, within one band.</summary>
    internal readonly struct Adjusted {
      public Adjusted(double change, double spread, double expected, double slope) {
        Change = change;
        Spread = spread;
        Expected = expected;
        Slope = slope;
      }

      /// <summary>How far the other window's readings sit from the baseline at the same load.</summary>
      public double Change { get; }

      /// <summary>The scaled MAD of the baseline around its own load line.</summary>
      public double Spread { get; }

      /// <summary>What the baseline says the reading is at the other window's typical load.</summary>
      public double Expected { get; }

      /// <summary>How much the reading rises per % of load within the band, from the baseline.</summary>
      public double Slope { get; }
    }

    /// <summary>
    /// A band is wide (Light is 5 to 30 %), and how the load is spread inside
    /// it can move a median on its own. So the baseline gets a straight line
    /// of reading against load (least squares, never falling), and the other
    /// window is compared with that line at its own loads: the median of its
    /// distances from the line minus the baseline's own. Null without enough
    /// readings on either side.
    /// </summary>
    internal static Adjusted? AtSameLoad(List<Banded> readings, LoadBand band, DateTime baseFrom, DateTime baseTo,
      DateTime otherFrom, DateTime otherTo) {
      List<Banded> baseline = new List<Banded>(), other = new List<Banded>();
      foreach (Banded b in readings) {
        if (b.Band != band)
          continue;
        if (b.TimeUtc >= baseFrom && b.TimeUtc < baseTo)
          baseline.Add(b);
        else if (b.TimeUtc >= otherFrom && b.TimeUtc < otherTo)
          other.Add(b);
      }
      if (baseline.Count < 3 || other.Count < 1)
        return null;
      double meanLoad = 0, meanValue = 0;
      foreach (Banded b in baseline) {
        meanLoad += b.Load;
        meanValue += b.Value;
      }
      meanLoad /= baseline.Count;
      meanValue /= baseline.Count;
      double variance = 0, covariance = 0;
      foreach (Banded b in baseline) {
        variance += (b.Load - meanLoad) * (b.Load - meanLoad);
        covariance += (b.Load - meanLoad) * (b.Value - meanValue);
      }
      // Readings rise with load; a falling line would be noise or the season.
      double slope = variance > 1e-6 * baseline.Count ? Math.Max(0, Math.Min(10, covariance / variance)) : 0;
      List<double> residuals = new List<double>(baseline.Count);
      foreach (Banded b in baseline)
        residuals.Add(b.Value - (meanValue + slope * (b.Load - meanLoad)));
      residuals.Sort();
      double baseResidual = SortedPercentile(residuals, 0.5);
      double spread = ScaledMad(residuals, baseResidual);
      List<double> otherResiduals = new List<double>(other.Count);
      List<double> otherLoads = new List<double>(other.Count);
      foreach (Banded b in other) {
        otherResiduals.Add(b.Value - (meanValue + slope * (b.Load - meanLoad)));
        otherLoads.Add(b.Load);
      }
      double change = Median(otherResiduals) - baseResidual;
      double expected = meanValue + slope * (Median(otherLoads) - meanLoad) + baseResidual;
      return new Adjusted(change, spread, expected, slope);
    }

    /// <summary>
    /// The most unusual band of a temperature: the recent readings against
    /// the baseline at the same load (<see cref="AtSameLoad"/>), in robust
    /// standard deviations. Null unless the baseline is broad enough and the
    /// change both large and far outside the usual spread.
    /// </summary>
    internal static TemperatureAnomaly? FindAnomaly(List<Banded> readings, DateTime recentFrom, DateTime recentTo,
      DateTime usualFrom, DateTime usualTo) {
      TemperatureAnomaly? best = null;
      foreach (LoadBand band in CoolingBands.All) {
        LoadBandStatistics? usual = Statistics(readings, band, usualFrom, usualTo, HistoryTier.Minute);
        LoadBandStatistics? recent = Statistics(readings, band, recentFrom, recentTo, HistoryTier.Minute);
        if (usual == null || recent == null || usual.Minutes < AnomalyBaselineMinutes ||
          usual.Days < AnomalyBaselineDays || recent.Minutes < AnomalyRecentMinutes)
          continue;
        Adjusted? adjusted = AtSameLoad(readings, band, usualFrom, usualTo, recentFrom, recentTo);
        if (adjusted == null)
          continue;
        double spread = Math.Max(MinimumSpread, adjusted.Value.Spread);
        double change = adjusted.Value.Change;
        double score = change / spread;
        if (change < AnomalyDegrees || score < AnomalyScore)
          continue;
        if (best != null && score <= best.Score)
          continue;
        best = new TemperatureAnomaly {
          Band = band,
          Recent = adjusted.Value.Expected + change,
          RecentMinutes = recent.Minutes,
          Usual = adjusted.Value.Expected,
          UsualSpread = adjusted.Value.Spread,
          UsualMinutes = usual.Minutes,
          UsualDays = usual.Days,
          Score = score,
          Confidence = usual.Days >= 14 && recent.Minutes >= SolidMinutes ? HistoryConfidence.High
            : HistoryConfidence.Medium,
          RecentFromUtc = recentFrom,
          UsualFromUtc = usualFrom,
          UsualToUtc = usualTo
        };
      }
      return best;
    }
  }
}
