/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;

namespace OpenHardwareMonitor.Hardware.GameLab {

  /// <summary>
  /// Frame-rate figures from frame times, as PresentMon and CapFrameX define
  /// them. A frame time is the time between two presents of the same swap
  /// chain (PresentMon's MsBetweenPresents), in milliseconds.
  ///
  /// <list type="bullet">
  /// <item><b>Average FPS</b> = frames ÷ total time = 1000 ÷ mean frame
  /// time. Not the mean of per-frame FPS values, which overstates it.</item>
  /// <item><b>1 % low</b> = 1000 ÷ the 99th percentile frame time
  /// (nearest rank: the ⌈0.99·N⌉-th shortest frame). This is PresentMon's
  /// 99th-percentile figure and CapFrameX's "P1"; 99 % of frames were at
  /// least this fast.</item>
  /// <item><b>0.1 % low</b> = 1000 ÷ the 99.9th percentile frame time,
  /// likewise (CapFrameX "P0.1").</item>
  /// <item><b>1 % low average</b> (shown in details only) = 1000 ÷ the
  /// mean of the slowest 1 % of frames, the "integral" style some reviewers
  /// use; always at or below the percentile figure.</item>
  /// <item><b>Stability</b> = 1 % low ÷ average FPS, in percent: 100 %
  /// means every frame took as long as the average.</item>
  /// <item><b>Hitches</b> = frames longer than 2.5 × the median frame time.</item>
  /// </list>
  /// Percentiles count frames, not time.
  /// </summary>
  public static class FrameMath {

    /// <summary>1000 × frames ÷ total milliseconds; NaN without frames.</summary>
    public static double AverageFps(ReadOnlySpan<float> frameTimes) {
      double total = 0;
      for (int i = 0; i < frameTimes.Length; i++)
        total += frameTimes[i];
      return frameTimes.Length == 0 || total <= 0 ? double.NaN : 1000.0 * frameTimes.Length / total;
    }

    /// <summary>
    /// The frame time at <paramref name="percentile"/> (0..1) by nearest
    /// rank. Sorts <paramref name="scratch"/>, a copy the caller provides
    /// (at least as long as the input), so nothing is allocated.
    /// </summary>
    public static double PercentileFrameTime(ReadOnlySpan<float> frameTimes, double percentile, Span<float> scratch) {
      int n = frameTimes.Length;
      if (n == 0)
        return double.NaN;
      Span<float> sorted = scratch.Slice(0, n);
      frameTimes.CopyTo(sorted);
      sorted.Sort();
      return sorted[Rank(n, percentile)];
    }

    /// <summary>The zero-based index of the nearest-rank percentile in a sorted list of n.</summary>
    public static int Rank(long n, double percentile) {
      long rank = (long)Math.Ceiling(Math.Clamp(percentile, 0, 1) * n);
      return (int)Math.Clamp(rank - 1, 0, n - 1);
    }

    /// <summary>1000 ÷ the 99th (or <paramref name="percentile"/>) percentile frame time.</summary>
    public static double LowFps(ReadOnlySpan<float> frameTimes, double percentile, Span<float> scratch) {
      double ms = PercentileFrameTime(frameTimes, percentile, scratch);
      return double.IsNaN(ms) || ms <= 0 ? double.NaN : 1000.0 / ms;
    }

    /// <summary>1000 ÷ the mean of the slowest <paramref name="share"/> of frames (at least one frame).</summary>
    public static double LowAverageFps(ReadOnlySpan<float> frameTimes, double share, Span<float> scratch) {
      int n = frameTimes.Length;
      if (n == 0)
        return double.NaN;
      Span<float> sorted = scratch.Slice(0, n);
      frameTimes.CopyTo(sorted);
      sorted.Sort();
      int count = (int)Math.Max(1, Math.Ceiling(share * n));
      double total = 0;
      for (int i = n - count; i < n; i++)
        total += sorted[i];
      return total <= 0 ? double.NaN : 1000.0 * count / total;
    }

    /// <summary>1 % low ÷ average, in percent; NaN when either is missing.</summary>
    public static double Stability(double averageFps, double low1Fps) {
      if (double.IsNaN(averageFps) || double.IsNaN(low1Fps) || averageFps <= 0)
        return double.NaN;
      return Math.Clamp(100.0 * low1Fps / averageFps, 0, 100);
    }
  }

  /// <summary>
  /// Every frame time of a session in fixed, logarithmically spaced bins
  /// (0.1 ms to 5 s, 0.45 % wide), so a session of any length costs the
  /// same 19 KB and percentiles stay within a quarter of a percent of the
  /// exact value. Not thread-safe.
  /// </summary>
  public sealed class FrameTimeHistogram {

    public const double MinMs = 0.1;
    public const double MaxMs = 5000;
    public const int BinCount = 2400;

    private static readonly double LogMin = Math.Log(MinMs);
    private static readonly double BinsPerLog = BinCount / (Math.Log(MaxMs) - Math.Log(MinMs));

    private readonly long[] bins = new long[BinCount];

    public long Count { get; private set; }

    /// <summary>The exact sum of every frame time added, ms.</summary>
    public double TotalMs { get; private set; }

    public void Add(double ms) {
      if (double.IsNaN(ms) || ms <= 0)
        return;
      bins[Bin(ms)]++;
      Count++;
      TotalMs += ms;
    }

    public void Add(ReadOnlySpan<float> frameTimes) {
      for (int i = 0; i < frameTimes.Length; i++)
        Add(frameTimes[i]);
    }

    public void Clear() {
      Array.Clear(bins);
      Count = 0;
      TotalMs = 0;
    }

    internal static int Bin(double ms) {
      if (ms <= MinMs)
        return 0;
      int bin = (int)((Math.Log(ms) - LogMin) * BinsPerLog);
      return Math.Clamp(bin, 0, BinCount - 1);
    }

    /// <summary>The geometric centre of a bin, ms.</summary>
    internal static double Centre(int bin) {
      return Math.Exp(LogMin + (bin + 0.5) / BinsPerLog);
    }

    public double AverageFps {
      get { return Count == 0 || TotalMs <= 0 ? double.NaN : 1000.0 * Count / TotalMs; }
    }

    /// <summary>The frame time at a percentile (nearest rank), ms; NaN when empty.</summary>
    public double Percentile(double percentile) {
      if (Count == 0)
        return double.NaN;
      long rank = FrameMath.Rank(Count, percentile) + 1L;
      long seen = 0;
      for (int i = 0; i < BinCount; i++) {
        seen += bins[i];
        if (seen >= rank)
          return Centre(i);
      }
      return Centre(BinCount - 1);
    }

    public double LowFps(double percentile) {
      double ms = Percentile(percentile);
      return double.IsNaN(ms) ? double.NaN : 1000.0 / ms;
    }

    /// <summary>Frames longer than 2.5 × the median frame time.</summary>
    public long Hitches {
      get {
        if (Count == 0)
          return 0;
        double limit = Percentile(0.5) * 2.5;
        long count = 0;
        for (int i = Bin(limit) + 1; i < BinCount; i++)
          count += bins[i];
        return count;
      }
    }

    /// <summary>The share of frames within ±<paramref name="tolerance"/> of the median: near 1 for a capped game.</summary>
    public double ShareNearMedian(double tolerance) {
      if (Count == 0)
        return double.NaN;
      double median = Percentile(0.5);
      int low = Bin(median * (1 - tolerance)), high = Bin(median * (1 + tolerance));
      long count = 0;
      for (int i = low; i <= high; i++)
        count += bins[i];
      return (double)count / Count;
    }
  }
}
