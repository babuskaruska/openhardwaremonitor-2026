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

namespace OpenHardwareMonitor.Hardware.GameLab {

  public enum BottleneckKind {
    /// <summary>Too little data for a hint.</summary>
    None,
    Gpu,
    Cpu,
    /// <summary>A frame-rate cap or V-Sync: the PC was waiting on purpose.</summary>
    FrameCap,
    Thermal,
    Power,
    Vram,
    /// <summary>No single part stood out.</summary>
    Unclear
  }

  public enum HintConfidence {
    Low,
    Medium,
    High
  }

  /// <summary>One conclusion about what held the frame rate back, always with its evidence and limits.</summary>
  public sealed class BottleneckHint {
    public BottleneckHint(BottleneckKind kind, HintConfidence confidence, string title, string evidence, string? limits) {
      Kind = kind;
      Confidence = confidence;
      Title = title;
      Evidence = evidence;
      Limits = limits;
    }

    public BottleneckKind Kind { get; }
    public HintConfidence Confidence { get; }
    /// <summary>"Graphics card bound".</summary>
    public string Title { get; }
    /// <summary>The measurements behind it, in a sentence.</summary>
    public string Evidence { get; }
    /// <summary>What the measurement cannot tell, or null.</summary>
    public string? Limits { get; }

    public static string Key(BottleneckKind kind) {
      switch (kind) {
        case BottleneckKind.Gpu: return "gpu";
        case BottleneckKind.Cpu: return "cpu";
        case BottleneckKind.FrameCap: return "cap";
        case BottleneckKind.Thermal: return "thermal";
        case BottleneckKind.Power: return "power";
        case BottleneckKind.Vram: return "vram";
        case BottleneckKind.Unclear: return "unclear";
        default: return "none";
      }
    }

    public static BottleneckKind ParseKind(string? key) {
      foreach (BottleneckKind kind in Enum.GetValues<BottleneckKind>())
        if (Key(kind) == key)
          return kind;
      return BottleneckKind.None;
    }
  }

  /// <summary>Counts of seconds over a session (or the session so far), for the classifier.</summary>
  public sealed class BottleneckEvidence {
    /// <summary>Seconds in which the game presented frames.</summary>
    public int Seconds;
    public int GpuLoadSeconds, GpuBusySeconds, GpuLowSeconds;
    public double GpuLoadSum;
    public int CoreLoadSeconds, CoreSaturatedSeconds, CoreAndGpuSeconds, CoreSaturatedGpuIdleSeconds;
    public double MaxCoreLoadSum;
    public int CpuThermalSeconds, GpuThermalSeconds, ProchotSeconds, CpuPowerSeconds, CpuCurrentSeconds,
      GpuPowerSeconds, GpuHardwareSeconds;
    public int VramSeconds, VramFullSeconds;
    public double VramPeakPercent = double.NaN;
    public double AverageFps = double.NaN, Low1Fps = double.NaN;
    /// <summary>Share of frames within 4 % of the median frame time: near 1 when capped.</summary>
    public double ShareNearMedian = double.NaN;
    /// <summary>DXGI SyncInterval of the presents (0 V-Sync off), -1 unknown.</summary>
    public int SyncInterval = -1;
    public long Hitches;
  }

  /// <summary>
  /// Turns the per-second counts of a session into bottleneck hints, most
  /// likely first. Rules, over the seconds in which the game presented:
  /// <list type="bullet">
  /// <item><b>Thermal</b>: a heat limit (thermal flag or PROCHOT) on for 10 %
  /// of the time or more.</item>
  /// <item><b>Frame-rate cap</b>: 80 % of frames within 4 % of the median
  /// and the graphics card busy (95 % or more) less than half the time.</item>
  /// <item><b>Graphics card</b>: load 95 % or more for 60 % of the time
  /// (high confidence from 80 %).</item>
  /// <item><b>Processor</b>: a core at 90 % or more while the graphics card
  /// stays below 85 %, for half the time (high from 75 % with the card
  /// mostly below 70 %). The graphics card mostly idle at a low frame rate
  /// without a saturated core is a low-confidence processor or engine hint.</item>
  /// <item><b>Power</b>: the processor at its power limit for 30 % of the
  /// time while processor-bound (the graphics card's power limit is normal
  /// when it is the bottleneck and is noted there).</item>
  /// <item><b>Video memory</b>: dedicated memory 95 % full for 20 % of the time.</item>
  /// </list>
  /// Fewer than 30 seconds give no hint.
  /// </summary>
  public static class BottleneckClassifier {

    public const int MinimumSeconds = 30;

    public static IReadOnlyList<BottleneckHint> Classify(BottleneckEvidence e) {
      List<BottleneckHint> hints = new List<BottleneckHint>();
      if (e.Seconds < MinimumSeconds) {
        hints.Add(new BottleneckHint(BottleneckKind.None, HintConfidence.Low, "Not enough data yet",
          "A hint needs at least half a minute of play.", null));
        return hints;
      }
      double n = e.Seconds;
      double gpuBusy = Share(e.GpuBusySeconds, e.GpuLoadSeconds);
      double gpuLow = Share(e.GpuLowSeconds, e.GpuLoadSeconds);
      double gpuAverage = e.GpuLoadSeconds > 0 ? e.GpuLoadSum / e.GpuLoadSeconds : double.NaN;
      double coreAverage = e.CoreLoadSeconds > 0 ? e.MaxCoreLoadSum / e.CoreLoadSeconds : double.NaN;
      double saturated = Share(e.CoreSaturatedGpuIdleSeconds, e.CoreAndGpuSeconds);
      double heat = (e.CpuThermalSeconds + e.ProchotSeconds + e.GpuThermalSeconds) / n;
      double vramFull = Share(e.VramFullSeconds, e.VramSeconds);

      // Heat first: it changes what every other figure means.
      if (heat >= 0.10) {
        string who = e.GpuThermalSeconds > e.CpuThermalSeconds + e.ProchotSeconds ? "graphics card" : "processor";
        hints.Add(new BottleneckHint(BottleneckKind.Thermal, heat >= 0.30 ? HintConfidence.High : HintConfidence.Medium,
          "Held back by heat",
          "The " + who + " lowered its clocks because of heat for " + Percent(heat) + " of the time (" +
          Minutes(e.CpuThermalSeconds + e.ProchotSeconds + e.GpuThermalSeconds) + ").",
          "From the chips' own limit flags. Cleaner filters, better airflow or new thermal paste usually help; the " +
          "Health page shows the cooling trend."));
      }

      bool capped = !double.IsNaN(e.ShareNearMedian) && e.ShareNearMedian >= 0.80 && gpuBusy < 0.5 &&
        saturated < 0.5;
      if (capped) {
        double frameMs = double.IsNaN(e.AverageFps) || e.AverageFps <= 0 ? double.NaN : 1000 / e.AverageFps;
        bool known = e.SyncInterval >= 1 || NearRefreshRate(e.AverageFps);
        hints.Add(new BottleneckHint(BottleneckKind.FrameCap, known ? HintConfidence.High : HintConfidence.Medium,
          "Frame-rate limit",
          Percent(e.ShareNearMedian) + " of frames took " + Ms(frameMs) + " (" + Fps(e.AverageFps) + ") give or " +
          "take 4 %" + (double.IsNaN(gpuAverage) ? "" : ", with the graphics card at " + Load(gpuAverage) +
          " on average") + (e.SyncInterval >= 1 ? "; the game asked for V-Sync" : "") + ".",
          "A cap set in the game or the driver, or V-Sync. The PC was waiting on purpose and could likely run faster."));
      } else if (gpuBusy >= 0.60) {
        double power = Share(e.GpuPowerSeconds, e.Seconds);
        hints.Add(new BottleneckHint(BottleneckKind.Gpu, gpuBusy >= 0.80 ? HintConfidence.High : HintConfidence.Medium,
          "Graphics card bound",
          "The graphics card was at 95 % load or more for " + Percent(gpuBusy) + " of the time" +
          (double.IsNaN(coreAverage) ? "" : "; the busiest processor core averaged " + Load(coreAverage)) + ".",
          power >= 0.30
            ? "It ran at its power limit " + Percent(power) + " of the time, which is normal for a busy graphics card. " +
              "Lower resolution or graphics settings raise the frame rate."
            : "Lower resolution or graphics settings raise the frame rate; a faster processor would not."));
      } else if (saturated >= 0.50) {
        bool high = saturated >= 0.75 && gpuLow >= 0.5;
        hints.Add(new BottleneckHint(BottleneckKind.Cpu, high ? HintConfidence.High : HintConfidence.Medium,
          "Processor bound",
          "A processor core was at 90 % or more while the graphics card stayed below 85 %, for " + Percent(saturated) +
          " of the time" + (double.IsNaN(gpuAverage) ? "" : " (graphics card " + Load(gpuAverage) + " on average)") + ".",
          "From per-core load: one busy thread on a core it shares with another can read lower than 100 %. Closing " +
          "background programs or lowering crowd, physics and view-distance settings helps."));
        if (Share(e.CpuPowerSeconds, e.Seconds) >= 0.30)
          hints.Add(new BottleneckHint(BottleneckKind.Power, HintConfidence.Medium, "Processor at its power limit",
            "The processor ran at its power limit for " + Percent(Share(e.CpuPowerSeconds, e.Seconds)) +
            " of the time while it was the bottleneck.",
            "The limits are set in the BIOS (PL1/PL2, PPT); raising them costs heat and power."));
      } else if (gpuLow >= 0.60 && !double.IsNaN(e.AverageFps) && e.AverageFps < 60) {
        hints.Add(new BottleneckHint(BottleneckKind.Cpu, HintConfidence.Low, "Processor or game engine",
          "The graphics card was below 70 % load for " + Percent(gpuLow) + " of the time at " + Fps(e.AverageFps) +
          ", but no processor core was saturated.",
          "Often the game engine itself, a background task or memory speed; per-core load cannot show which."));
      }

      if (vramFull >= 0.20) {
        bool uneven = !double.IsNaN(e.AverageFps) && !double.IsNaN(e.Low1Fps) && e.AverageFps > 0 &&
          e.Low1Fps / e.AverageFps < 0.6;
        hints.Add(new BottleneckHint(BottleneckKind.Vram, uneven ? HintConfidence.Medium : HintConfidence.Low,
          "Video memory nearly full",
          "Dedicated video memory was 95 % full or more for " + Percent(vramFull) + " of the time" +
          (double.IsNaN(e.VramPeakPercent) ? "" : " (peak " + Load(e.VramPeakPercent) + ")") +
          (uneven ? ", and the 1 % low was well below the average." : "."),
          "Games often fill video memory on purpose. Stutter is the sign it really ran out; lower texture quality to test."));
      }

      if (hints.Count == 0 || (hints.Count == 1 && hints[0].Kind == BottleneckKind.Vram)) {
        hints.Add(new BottleneckHint(BottleneckKind.Unclear, HintConfidence.Low, "No single limit",
          "The graphics card averaged " + Load(gpuAverage) + " and the busiest processor core " + Load(coreAverage) +
          "; neither stayed at its limit.",
          "The limit moved between parts from scene to scene, or the game waits on something not measured here."));
      }
      // Most likely first: the order above, with a low-confidence hint after the others.
      List<BottleneckHint> ordered = new List<BottleneckHint>(hints.Count);
      ordered.AddRange(hints.FindAll(h => h.Confidence != HintConfidence.Low));
      ordered.AddRange(hints.FindAll(h => h.Confidence == HintConfidence.Low));
      return ordered;
    }

    private static double Share(int part, int whole) {
      return whole <= 0 ? 0 : (double)part / whole;
    }

    private static bool NearRefreshRate(double fps) {
      foreach (double rate in new double[] { 30, 48, 50, 60, 72, 75, 90, 100, 120, 144, 165, 170, 180, 200, 240, 360 })
        if (Math.Abs(fps - rate) <= rate * 0.02)
          return true;
      return false;
    }

    private static string Percent(double share) {
      return Math.Round(share * 100).ToString("0", CultureInfo.CurrentCulture) + " %";
    }

    private static string Load(double percent) {
      return double.IsNaN(percent) ? "an unknown load" : Math.Round(percent).ToString("0", CultureInfo.CurrentCulture) + " %";
    }

    private static string Fps(double fps) {
      return double.IsNaN(fps) ? "an unknown rate" : Math.Round(fps).ToString("0", CultureInfo.CurrentCulture) + " FPS";
    }

    private static string Ms(double ms) {
      return double.IsNaN(ms) ? "the same time" : ms.ToString("0.0", CultureInfo.CurrentCulture) + " ms";
    }

    private static string Minutes(int seconds) {
      if (seconds < 90)
        return seconds.ToString(CultureInfo.CurrentCulture) + " s";
      return Math.Round(seconds / 60.0).ToString("0", CultureInfo.CurrentCulture) + " min";
    }
  }
}
