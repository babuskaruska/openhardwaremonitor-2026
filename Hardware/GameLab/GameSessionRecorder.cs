/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.GameLab {

  /// <summary>Which limit flags were on during a second.</summary>
  [Flags]
  public enum ThrottleFlags {
    None = 0,
    CpuThermal = 1,
    CpuPower = 2,
    CpuCurrent = 4,
    Prochot = 8,
    GpuThermal = 16,
    GpuPower = 32,
    GpuHardware = 64,
    Other = 128
  }

  /// <summary>What one sample (about a second) of a game session saw. NaN where a sensor is missing.</summary>
  public struct GameSecond {
    /// <summary>The time this sample stands for, s (the sensor interval, at most 5).</summary>
    public double Seconds;
    public int Frames;
    public double FrameMs;
    public double CpuTemperature, GpuTemperature, CpuPower, GpuPower, CpuLoad, GpuLoad, MaxCoreLoad;
    public double WallWatts, PricePerKWh, VramPercent;
    public ThrottleFlags Throttle;

    public static GameSecond Empty(double seconds) {
      return new GameSecond {
        Seconds = seconds,
        CpuTemperature = double.NaN, GpuTemperature = double.NaN, CpuPower = double.NaN, GpuPower = double.NaN,
        CpuLoad = double.NaN, GpuLoad = double.NaN, MaxCoreLoad = double.NaN, WallWatts = double.NaN,
        PricePerKWh = double.NaN, VramPercent = double.NaN
      };
    }
  }

  /// <summary>
  /// Adds up one game session: every frame time in a fixed histogram, a
  /// sample a second for temperatures, power, load, energy, cost and limit
  /// flags, the counts the bottleneck classifier needs, and a timeline of
  /// at most 360 points. Fixed memory whatever the length. Not thread-safe;
  /// the service calls it on the sensor thread.
  /// </summary>
  internal sealed class GameSessionRecorder {

    public const double GpuBusyLoad = 95;
    public const double GpuIdleLoad = 85;
    public const double GpuLowLoad = 70;
    public const double CoreSaturatedLoad = 90;
    public const double VramFullPercent = 95;

    private struct Metric {
      public double Sum, Max;
      public int Count;

      public void Add(double v) {
        if (double.IsNaN(v) || double.IsInfinity(v))
          return;
        Sum += v;
        Count++;
        if (Count == 1 || v > Max)
          Max = v;
      }

      public SessionMetric Result {
        get { return Count == 0 ? SessionMetric.None : new SessionMetric { Average = Sum / Count, Max = Max }; }
      }

      public float Average {
        get { return Count == 0 ? float.NaN : (float)(Sum / Count); }
      }
    }

    private readonly FrameTimeHistogram histogram = new FrameTimeHistogram();
    private readonly BottleneckEvidence evidence = new BottleneckEvidence();
    private readonly GameTimeline timeline = new GameTimeline();
    private readonly double[] throttle = new double[8];
    private Metric cpuTemperature, gpuTemperature, cpuPower, gpuPower, cpuLoad, gpuLoad, wall;
    private double vramPeak = double.NaN;
    private double wh, pricedWh, cost;
    private double seconds;
    private int syncInterval = -1;
    // The timeline step being filled.
    private double bucketSeconds, bucketFrames, bucketMs;
    private Metric bucketCpu, bucketGpu, bucketWall, bucketLoad;

    internal static readonly string[] ThrottleKeys = {
      "cpu-thermal", "cpu-power", "cpu-current", "cpu-prochot", "gpu-thermal", "gpu-power", "gpu-hardware", "other"
    };

    public FrameTimeHistogram Histogram {
      get { return histogram; }
    }

    /// <summary>Seconds of play added so far.</summary>
    public double Seconds {
      get { return seconds; }
    }

    public double KWh {
      get { return wh / 1000; }
    }

    public double? Cost {
      get { return pricedWh > 0 ? cost : (double?)null; }
    }

    public void AddFrames(ReadOnlySpan<float> frameTimes) {
      histogram.Add(frameTimes);
    }

    public void NoteSyncInterval(int value) {
      if (value >= 0)
        syncInterval = value;
    }

    public void AddSecond(in GameSecond s) {
      double dt = Math.Clamp(double.IsNaN(s.Seconds) ? 1 : s.Seconds, 0, 5);
      if (dt <= 0)
        return;
      seconds += dt;
      cpuTemperature.Add(s.CpuTemperature);
      gpuTemperature.Add(s.GpuTemperature);
      cpuPower.Add(s.CpuPower);
      gpuPower.Add(s.GpuPower);
      cpuLoad.Add(s.CpuLoad);
      gpuLoad.Add(s.GpuLoad);
      wall.Add(s.WallWatts);
      if (!double.IsNaN(s.VramPercent) && (double.IsNaN(vramPeak) || s.VramPercent > vramPeak))
        vramPeak = s.VramPercent;
      if (!double.IsNaN(s.WallWatts) && s.WallWatts > 0) {
        double e = s.WallWatts * dt / 3600;
        wh += e;
        if (!double.IsNaN(s.PricePerKWh)) {
          pricedWh += e;
          cost += e * s.PricePerKWh / 1000;
        }
      }
      for (int i = 0; i < ThrottleKeys.Length; i++)
        if (((int)s.Throttle & (1 << i)) != 0)
          throttle[i] += dt;

      if (s.Frames > 0)
        Evidence(s);
      Bucket(s, dt);
    }

    private void Evidence(in GameSecond s) {
      BottleneckEvidence e = evidence;
      e.Seconds++;
      bool gpuKnown = !double.IsNaN(s.GpuLoad);
      bool coreKnown = !double.IsNaN(s.MaxCoreLoad);
      if (gpuKnown) {
        e.GpuLoadSeconds++;
        e.GpuLoadSum += s.GpuLoad;
        if (s.GpuLoad >= GpuBusyLoad) e.GpuBusySeconds++;
        if (s.GpuLoad < GpuLowLoad) e.GpuLowSeconds++;
      }
      if (coreKnown) {
        e.CoreLoadSeconds++;
        e.MaxCoreLoadSum += s.MaxCoreLoad;
        if (s.MaxCoreLoad >= CoreSaturatedLoad) e.CoreSaturatedSeconds++;
      }
      if (gpuKnown && coreKnown) {
        e.CoreAndGpuSeconds++;
        if (s.MaxCoreLoad >= CoreSaturatedLoad && s.GpuLoad < GpuIdleLoad)
          e.CoreSaturatedGpuIdleSeconds++;
      }
      ThrottleFlags t = s.Throttle;
      if ((t & ThrottleFlags.CpuThermal) != 0) e.CpuThermalSeconds++;
      if ((t & ThrottleFlags.Prochot) != 0) e.ProchotSeconds++;
      if ((t & ThrottleFlags.GpuThermal) != 0) e.GpuThermalSeconds++;
      if ((t & ThrottleFlags.CpuPower) != 0) e.CpuPowerSeconds++;
      if ((t & ThrottleFlags.CpuCurrent) != 0) e.CpuCurrentSeconds++;
      if ((t & ThrottleFlags.GpuPower) != 0) e.GpuPowerSeconds++;
      if ((t & ThrottleFlags.GpuHardware) != 0) e.GpuHardwareSeconds++;
      if (!double.IsNaN(s.VramPercent)) {
        e.VramSeconds++;
        if (s.VramPercent >= VramFullPercent) e.VramFullSeconds++;
      }
    }

    private void Bucket(in GameSecond s, double dt) {
      bucketSeconds += dt;
      bucketFrames += s.Frames;
      bucketMs += s.FrameMs;
      bucketCpu.Add(s.CpuTemperature);
      bucketGpu.Add(s.GpuTemperature);
      bucketWall.Add(s.WallWatts);
      bucketLoad.Add(s.GpuLoad);
      if (bucketSeconds >= timeline.StepSeconds - 0.01)
        Flush();
    }

    private void Flush() {
      if (bucketSeconds <= 0)
        return;
      timeline.Fps.Add(bucketFrames > 0 && bucketMs > 0 ? (float)(bucketFrames * 1000 / bucketMs) : float.NaN);
      timeline.CpuTemperature.Add(bucketCpu.Average);
      timeline.GpuTemperature.Add(bucketGpu.Average);
      timeline.WallWatts.Add(bucketWall.Average);
      timeline.GpuLoad.Add(bucketLoad.Average);
      bucketSeconds = bucketFrames = bucketMs = 0;
      bucketCpu = bucketGpu = bucketWall = bucketLoad = default;
      if (timeline.Count > GameTimeline.MaxPoints)
        Halve();
    }

    /// <summary>Merges neighbouring points and doubles the step, so the timeline stays at most 360 points.</summary>
    private void Halve() {
      foreach ((string _, List<float> values) in timeline.Series()) {
        int n = values.Count / 2;
        for (int i = 0; i < n; i++)
          values[i] = Mean(values[2 * i], values[2 * i + 1]);
        if (values.Count % 2 == 1)
          values[n++] = values[values.Count - 1];
        values.RemoveRange(n, values.Count - n);
      }
      timeline.StepSeconds *= 2;
    }

    private static float Mean(float a, float b) {
      if (float.IsNaN(a)) return b;
      if (float.IsNaN(b)) return a;
      return (a + b) / 2;
    }

    /// <summary>The evidence so far with the frame figures filled in.</summary>
    public BottleneckEvidence Evidence() {
      evidence.AverageFps = histogram.AverageFps;
      evidence.Low1Fps = histogram.LowFps(0.99);
      evidence.ShareNearMedian = histogram.ShareNearMedian(0.04);
      evidence.Hitches = histogram.Hitches;
      evidence.VramPeakPercent = vramPeak;
      evidence.SyncInterval = syncInterval;
      return evidence;
    }

    public GameSessionRecord Build(DetectedGame game, PresentModeInfo mode, string? currency, int throttleEpisodes) {
      Flush();
      GameSessionRecord r = new GameSessionRecord {
        StartUtc = game.StartUtc,
        Seconds = Math.Round(seconds),
        Exe = game.ExeName,
        Name = game.DisplayName,
        Frames = histogram.Count,
        AverageFps = histogram.AverageFps,
        Low1Fps = histogram.LowFps(0.99),
        Low01Fps = histogram.LowFps(0.999),
        Hitches = histogram.Hitches,
        PresentMode = PresentModeText(mode),
        Source = mode.Source,
        SyncInterval = syncInterval >= 0 ? syncInterval : mode.SyncInterval,
        CpuTemperature = cpuTemperature.Result,
        GpuTemperature = gpuTemperature.Result,
        CpuPower = cpuPower.Result,
        GpuPower = gpuPower.Result,
        CpuLoad = cpuLoad.Result,
        GpuLoad = gpuLoad.Result,
        WallPower = wall.Result,
        VramPeakPercent = vramPeak,
        KWh = KWh,
        Cost = Cost,
        Currency = Cost.HasValue ? currency : null,
        ThrottleEpisodes = throttleEpisodes
      };
      r.Stability = FrameMath.Stability(r.AverageFps, r.Low1Fps);
      for (int i = 0; i < ThrottleKeys.Length; i++)
        if (throttle[i] >= 1)
          r.ThrottleSeconds[ThrottleKeys[i]] = Math.Round(throttle[i]);
      r.Hints.AddRange(BottleneckClassifier.Classify(Evidence()));
      r.Timeline.StepSeconds = timeline.StepSeconds;
      r.Timeline.Fps.AddRange(timeline.Fps);
      r.Timeline.CpuTemperature.AddRange(timeline.CpuTemperature);
      r.Timeline.GpuTemperature.AddRange(timeline.GpuTemperature);
      r.Timeline.WallWatts.AddRange(timeline.WallWatts);
      r.Timeline.GpuLoad.AddRange(timeline.GpuLoad);
      return r;
    }

    /// <summary>In words, as far as the events tell; null when they do not.</summary>
    public static string? PresentModeText(PresentModeInfo mode) {
      if (mode.ExclusiveFlip)
        return "Exclusive full screen";
      switch (mode.Model) {
        case PresentEvents.ModelRedirectedFlip:
        case PresentEvents.ModelRedirectedComposition:
          return "Flip model";
        case PresentEvents.ModelRedirectedBlt:
        case PresentEvents.ModelRedirectedVistaBlt:
          return "Copy (composed)";
      }
      return null;
    }
  }
}
