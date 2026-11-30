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
        hints.Add(new BottleneckHint(BottleneckKind.None, HintConfidence.Low, Tr("Not enough data yet"),
          Tr("A hint needs at least half a minute of play."), null));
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
        string time = Minutes(e.CpuThermalSeconds + e.ProchotSeconds + e.GpuThermalSeconds);
        hints.Add(new BottleneckHint(BottleneckKind.Thermal, heat >= 0.30 ? HintConfidence.High : HintConfidence.Medium,
          Tr("Held back by heat"),
          e.GpuThermalSeconds > e.CpuThermalSeconds + e.ProchotSeconds
            ? TrF("The graphics card lowered its clocks because of heat for {0} of the time ({1}).", Percent(heat), time)
            : TrF("The processor lowered its clocks because of heat for {0} of the time ({1}).", Percent(heat), time),
          Tr("From the chips' own limit flags. Cleaner filters, better airflow or new thermal paste usually help; the " +
          "Health page shows the cooling trend.")));
      }

      bool capped = !double.IsNaN(e.ShareNearMedian) && e.ShareNearMedian >= 0.80 && gpuBusy < 0.5 &&
        saturated < 0.5;
      if (capped) {
        double frameMs = double.IsNaN(e.AverageFps) || e.AverageFps <= 0 ? double.NaN : 1000 / e.AverageFps;
        bool known = e.SyncInterval >= 1 || NearRefreshRate(e.AverageFps);
        object[] args = { Percent(e.ShareNearMedian), Ms(frameMs), Fps(e.AverageFps), Load(gpuAverage) };
        bool vsync = e.SyncInterval >= 1;
        string evidence = double.IsNaN(gpuAverage)
          ? (vsync ? TrF("{0} of frames took {1} ({2}) give or take 4 %; the game asked for V-Sync.", args)
            : TrF("{0} of frames took {1} ({2}) give or take 4 %.", args))
          : (vsync ? TrF("{0} of frames took {1} ({2}) give or take 4 %, with the graphics card at {3} on average; the " +
              "game asked for V-Sync.", args)
            : TrF("{0} of frames took {1} ({2}) give or take 4 %, with the graphics card at {3} on average.", args));
        hints.Add(new BottleneckHint(BottleneckKind.FrameCap, known ? HintConfidence.High : HintConfidence.Medium,
          Tr("Frame-rate limit"), evidence,
          Tr("A cap set in the game or the driver, or V-Sync. The PC was waiting on purpose and could likely run faster.")));
      } else if (gpuBusy >= 0.60) {
        double power = Share(e.GpuPowerSeconds, e.Seconds);
        hints.Add(new BottleneckHint(BottleneckKind.Gpu, gpuBusy >= 0.80 ? HintConfidence.High : HintConfidence.Medium,
          Tr("Graphics card bound"),
          double.IsNaN(coreAverage)
            ? TrF("The graphics card was at 95 % load or more for {0} of the time.", Percent(gpuBusy))
            : TrF("The graphics card was at 95 % load or more for {0} of the time; the busiest processor core averaged {1}.",
              Percent(gpuBusy), Load(coreAverage)),
          power >= 0.30
            ? TrF("It ran at its power limit {0} of the time, which is normal for a busy graphics card. " +
              "Lower resolution or graphics settings raise the frame rate.", Percent(power))
            : Tr("Lower resolution or graphics settings raise the frame rate; a faster processor would not.")));
      } else if (saturated >= 0.50) {
        bool high = saturated >= 0.75 && gpuLow >= 0.5;
        hints.Add(new BottleneckHint(BottleneckKind.Cpu, high ? HintConfidence.High : HintConfidence.Medium,
          Tr("Processor bound"),
          double.IsNaN(gpuAverage)
            ? TrF("A processor core was at 90 % or more while the graphics card stayed below 85 %, for {0} of the time.",
              Percent(saturated))
            : TrF("A processor core was at 90 % or more while the graphics card stayed below 85 %, for {0} of the time " +
              "(graphics card {1} on average).", Percent(saturated), Load(gpuAverage)),
          Tr("From per-core load: one busy thread on a core it shares with another can read lower than 100 %. Closing " +
          "background programs or lowering crowd, physics and view-distance settings helps.")));
        if (Share(e.CpuPowerSeconds, e.Seconds) >= 0.30)
          hints.Add(new BottleneckHint(BottleneckKind.Power, HintConfidence.Medium, Tr("Processor at its power limit"),
            TrF("The processor ran at its power limit for {0} of the time while it was the bottleneck.",
              Percent(Share(e.CpuPowerSeconds, e.Seconds))),
            Tr("The limits are set in the BIOS (PL1/PL2, PPT); raising them costs heat and power.")));
      } else if (gpuLow >= 0.60 && !double.IsNaN(e.AverageFps) && e.AverageFps < 60) {
        hints.Add(new BottleneckHint(BottleneckKind.Cpu, HintConfidence.Low, Tr("Processor or game engine"),
          TrF("The graphics card was below 70 % load for {0} of the time at {1}, but no processor core was saturated.",
            Percent(gpuLow), Fps(e.AverageFps)),
          Tr("Often the game engine itself, a background task or memory speed; per-core load cannot show which.")));
      }

      if (vramFull >= 0.20) {
        bool uneven = !double.IsNaN(e.AverageFps) && !double.IsNaN(e.Low1Fps) && e.AverageFps > 0 &&
          e.Low1Fps / e.AverageFps < 0.6;
        hints.Add(new BottleneckHint(BottleneckKind.Vram, uneven ? HintConfidence.Medium : HintConfidence.Low,
          Tr("Video memory nearly full"),
          double.IsNaN(e.VramPeakPercent)
            ? (uneven
              ? TrF("Dedicated video memory was 95 % full or more for {0} of the time, and the 1 % low was well below " +
                "the average.", Percent(vramFull))
              : TrF("Dedicated video memory was 95 % full or more for {0} of the time.", Percent(vramFull)))
            : (uneven
              ? TrF("Dedicated video memory was 95 % full or more for {0} of the time (peak {1}), and the 1 % low was " +
                "well below the average.", Percent(vramFull), Load(e.VramPeakPercent))
              : TrF("Dedicated video memory was 95 % full or more for {0} of the time (peak {1}).", Percent(vramFull),
                Load(e.VramPeakPercent))),
          Tr("Games often fill video memory on purpose. Stutter is the sign it really ran out; lower texture quality to test.")));
      }

      if (hints.Count == 0 || (hints.Count == 1 && hints[0].Kind == BottleneckKind.Vram)) {
        hints.Add(new BottleneckHint(BottleneckKind.Unclear, HintConfidence.Low, Tr("No single limit"),
          TrF("The graphics card averaged {0} and the busiest processor core {1}; neither stayed at its limit.",
            Load(gpuAverage), Load(coreAverage)),
          Tr("The limit moved between parts from scene to scene, or the game waits on something not measured here.")));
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
      return double.IsNaN(percent) ? Tr("an unknown load") : Math.Round(percent).ToString("0", CultureInfo.CurrentCulture) + " %";
    }

    private static string Fps(double fps) {
      return double.IsNaN(fps) ? Tr("an unknown rate") : Math.Round(fps).ToString("0", CultureInfo.CurrentCulture) + " FPS";
    }

    private static string Ms(double ms) {
      return double.IsNaN(ms) ? Tr("the same time") : ms.ToString("0.0", CultureInfo.CurrentCulture) + " ms";
    }

    private static string Minutes(int seconds) {
      if (seconds < 90)
        return seconds.ToString(CultureInfo.CurrentCulture) + " s";
      return Math.Round(seconds / 60.0).ToString("0", CultureInfo.CurrentCulture) + " min";
    }
  }
}
