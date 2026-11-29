/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>
  /// Streaming mean, variance and maximum (Welford), mergeable (Chan et al.),
  /// so a day of samples costs a few numbers instead of a list.
  /// A mutable struct: update it through a field, never a copy.
  /// </summary>
  internal struct RunningStats {

    public long Count;
    public double Mean;
    public double M2;
    public double Max;

    public RunningStats(long count, double mean, double m2, double max) {
      Count = count;
      Mean = mean;
      M2 = m2;
      Max = max;
    }

    public bool IsEmpty {
      get { return Count == 0; }
    }

    public double Variance {
      get { return Count > 1 ? M2 / (Count - 1) : 0; }
    }

    /// <summary>The mean, or NaN without samples.</summary>
    public double MeanOrNaN {
      get { return Count > 0 ? Mean : double.NaN; }
    }

    public void Add(double x) {
      Count++;
      double delta = x - Mean;
      Mean += delta / Count;
      M2 += delta * (x - Mean);
      if (Count == 1 || x > Max)
        Max = x;
    }

    public void Merge(in RunningStats other) {
      if (other.Count == 0)
        return;
      if (Count == 0) {
        this = other;
        return;
      }
      long n = Count + other.Count;
      double delta = other.Mean - Mean;
      Mean += delta * other.Count / n;
      M2 += other.M2 + delta * delta * ((double)Count * other.Count / n);
      Count = n;
      if (other.Max > Max)
        Max = other.Max;
    }

    public void Reset() {
      this = default;
    }
  }

  /// <summary>
  /// A fixed histogram of temperatures in 1 °C bins from -20 °C to 107 °C,
  /// for percentiles without keeping samples. Allocated once per component
  /// and band; adding is an array increment.
  /// </summary>
  internal static class HistogramBins {

    public const int Bins = 128;
    public const int Offset = 20;

    public static int Bin(double value) {
      int bin = (int)Math.Floor(value) + Offset;
      return bin < 0 ? 0 : bin >= Bins ? Bins - 1 : bin;
    }

    /// <summary>
    /// The value below which <paramref name="fraction"/> of the samples lie,
    /// interpolated inside the bin; NaN when empty.
    /// </summary>
    public static double Percentile(int[]? bins, double fraction) {
      if (bins == null)
        return double.NaN;
      long total = 0;
      foreach (int count in bins)
        total += count;
      if (total == 0)
        return double.NaN;
      double target = fraction * total;
      long seen = 0;
      for (int i = 0; i < bins.Length; i++) {
        if (bins[i] == 0)
          continue;
        if (seen + bins[i] >= target) {
          double within = (target - seen) / bins[i];
          return i - Offset + Math.Max(0, Math.Min(1, within));
        }
        seen += bins[i];
      }
      return bins.Length - Offset;
    }

    public static void Add(int[] target, int[]? source) {
      if (source == null)
        return;
      for (int i = 0; i < target.Length && i < source.Length; i++)
        target[i] += source[i];
    }

    public static bool IsEmpty(int[]? bins) {
      if (bins == null)
        return true;
      foreach (int count in bins)
        if (count != 0)
          return false;
      return true;
    }
  }

  /// <summary>
  /// One component's steady-state statistics for one load band on one day.
  /// Immutable once built; the sampler builds new ones from its accumulators.
  /// </summary>
  internal sealed class BandDay {

    public BandDay(double seconds, RunningStats temperature, RunningStats rise,
      RunningStats ambient, RunningStats power, RunningStats fan, RunningStats duty,
      RunningStats gap, RunningStats load, int[]? riseHistogram, int[]? temperatureHistogram) {
      Seconds = seconds;
      Temperature = temperature;
      Rise = rise;
      Ambient = ambient;
      Power = power;
      Fan = fan;
      Duty = duty;
      Gap = gap;
      Load = load;
      RiseHistogram = riseHistogram;
      TemperatureHistogram = temperatureHistogram;
    }

    /// <summary>Steady time counted, in seconds.</summary>
    public readonly double Seconds;

    /// <summary>Absolute temperature, °C.</summary>
    public readonly RunningStats Temperature;

    /// <summary>Temperature above the ambient sensor, °C, for samples with an ambient reading.</summary>
    public readonly RunningStats Rise;

    public readonly RunningStats Ambient;
    public readonly RunningStats Power;
    public readonly RunningStats Fan;
    public readonly RunningStats Duty;

    /// <summary>Second temperature (GPU hot spot) minus the main one, °C.</summary>
    public readonly RunningStats Gap;

    public readonly RunningStats Load;

    /// <summary>Rise samples (with ambient), 1 °C bins; null when none.</summary>
    public readonly int[]? RiseHistogram;

    /// <summary>Absolute temperatures of samples without ambient; null when none.</summary>
    public readonly int[]? TemperatureHistogram;

    public static BandDay Merge(BandDay? a, BandDay? b) {
      if (a == null)
        return b!;
      if (b == null)
        return a;
      RunningStats t = a.Temperature; t.Merge(b.Temperature);
      RunningStats r = a.Rise; r.Merge(b.Rise);
      RunningStats am = a.Ambient; am.Merge(b.Ambient);
      RunningStats p = a.Power; p.Merge(b.Power);
      RunningStats f = a.Fan; f.Merge(b.Fan);
      RunningStats d = a.Duty; d.Merge(b.Duty);
      RunningStats g = a.Gap; g.Merge(b.Gap);
      RunningStats l = a.Load; l.Merge(b.Load);
      return new BandDay(a.Seconds + b.Seconds, t, r, am, p, f, d, g, l,
        MergeBins(a.RiseHistogram, b.RiseHistogram),
        MergeBins(a.TemperatureHistogram, b.TemperatureHistogram));
    }

    private static int[]? MergeBins(int[]? a, int[]? b) {
      if (HistogramBins.IsEmpty(a) && HistogramBins.IsEmpty(b))
        return null;
      int[] sum = new int[HistogramBins.Bins];
      HistogramBins.Add(sum, a);
      HistogramBins.Add(sum, b);
      return sum;
    }
  }

  /// <summary>
  /// The current day's statistics for one component and band, updated on the
  /// sensor thread without allocating.
  /// </summary>
  internal sealed class BandAccumulator {

    public double Seconds;
    public RunningStats Temperature;
    public RunningStats Rise;
    public RunningStats Ambient;
    public RunningStats Power;
    public RunningStats Fan;
    public RunningStats Duty;
    public RunningStats Gap;
    public RunningStats Load;
    public readonly int[] RiseBins = new int[HistogramBins.Bins];
    public readonly int[] TemperatureBins = new int[HistogramBins.Bins];

    public bool IsEmpty {
      get { return Temperature.Count == 0; }
    }

    public void Add(double dt, double temperature, double ambient, double power, double fan,
      double duty, double gap, double load) {
      Seconds += dt;
      Temperature.Add(temperature);
      if (!double.IsNaN(ambient)) {
        double rise = temperature - ambient;
        Rise.Add(rise);
        Ambient.Add(ambient);
        RiseBins[HistogramBins.Bin(rise)]++;
      } else {
        TemperatureBins[HistogramBins.Bin(temperature)]++;
      }
      if (!double.IsNaN(power))
        Power.Add(power);
      if (!double.IsNaN(fan))
        Fan.Add(fan);
      if (!double.IsNaN(duty))
        Duty.Add(duty);
      if (!double.IsNaN(gap))
        Gap.Add(gap);
      if (!double.IsNaN(load))
        Load.Add(load);
    }

    /// <summary>An immutable copy, or null when nothing was counted.</summary>
    public BandDay? Snapshot() {
      if (IsEmpty)
        return null;
      return new BandDay(Seconds, Temperature, Rise, Ambient, Power, Fan, Duty, Gap, Load,
        Rise.Count > 0 ? (int[])RiseBins.Clone() : null,
        Rise.Count < Temperature.Count ? (int[])TemperatureBins.Clone() : null);
    }

    public void Reset() {
      Seconds = 0;
      Temperature.Reset();
      Rise.Reset();
      Ambient.Reset();
      Power.Reset();
      Fan.Reset();
      Duty.Reset();
      Gap.Reset();
      Load.Reset();
      Array.Clear(RiseBins, 0, RiseBins.Length);
      Array.Clear(TemperatureBins, 0, TemperatureBins.Length);
    }
  }
}
