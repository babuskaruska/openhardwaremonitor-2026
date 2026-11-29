/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>
  /// Every number the cooling-health engine decides with, in one place. The
  /// values were tuned with the simulations in CoolingHealthSimulationTests:
  /// a year of seasons (room 18 to 28 °C), workload changes and fan curves
  /// must never raise Watch, while dust (+25 % °C/W over four months), a
  /// paste failure and a struggling fan must.
  /// </summary>
  public static class CoolingThresholds {

    // ---- load bands -------------------------------------------------------------

    /// <summary>Upper edges of Idle, Light and Medium, in % load.</summary>
    internal static readonly double[] BandEdges = { 5, 30, 70 };

    /// <summary>
    /// Hysteresis per edge, in % load: leaving a band needs the smoothed load
    /// this far past its edge, so a load hovering at 30 % does not flip.
    /// </summary>
    internal static readonly double[] BandHysteresis = { 1.5, 3, 3 };

    /// <summary>
    /// Time constant of the load smoothing, s. Raw CPU load jumps every
    /// second with background work; 15 s keeps a desktop at rest "Idle".
    /// </summary>
    public const double LoadSmoothingSeconds = 15;

    // ---- steady state -----------------------------------------------------------

    /// <summary>Temperatures are averaged in blocks of this length for the slope check, s.</summary>
    public const double SlopeBlockSeconds = 30;

    /// <summary>
    /// A gap between samples longer than this (sleep, a hang, a clock change)
    /// starts every steady-state wait over, s.
    /// </summary>
    public const double MaxSampleGapSeconds = 15;

    /// <summary>
    /// One sample never counts for more than this, s. Samples count for the
    /// time since the previous one, so a 5 s update interval counts as much
    /// steady time as five 1 s updates.
    /// </summary>
    public const double MaxSampleWeightSeconds = MaxSampleGapSeconds;

    /// <summary>
    /// How long the load must stay in a band before samples count, s, per
    /// component kind (rows) and band (columns: idle, light, medium, heavy).
    /// Processor dies settle in under a minute, but the cooler takes longer
    /// to cool after a load (hence 90 s idle); graphics cards carry a larger
    /// heatsink; power stages, drives, chipsets and memory only follow slowly.
    /// </summary>
    public static double DwellSeconds(CoolingComponentKind kind, LoadBand band) {
      switch (kind) {
        case CoolingComponentKind.Cpu:
          return band == LoadBand.Idle ? 90 : 60;
        case CoolingComponentKind.Gpu:
          return 120;
        default:
          return 300;
      }
    }

    /// <summary>
    /// The largest change between two consecutive 30 s block means that
    /// still counts as steady, °C. A heating graphics card changes several
    /// degrees per block; a settled one well under one.
    /// </summary>
    public static double SlopeLimit(CoolingComponentKind kind) {
      switch (kind) {
        case CoolingComponentKind.Cpu:
          return 1.0;
        case CoolingComponentKind.Gpu:
          return 0.75;
        default:
          return 0.4;
      }
    }

    // ---- plausibility -----------------------------------------------------------

    public const double MinTemperature = 1;
    public const double MaxTemperature = 125;
    public const double MinAmbient = 5;
    public const double MaxAmbient = 55;

    // ---- days and baselines -----------------------------------------------------

    /// <summary>
    /// Steady minutes a band needs on a day for that day to count, per band
    /// (idle, light, medium, heavy). Heavy use comes in shorter sessions.
    /// </summary>
    public static double MinutesPerDay(LoadBand band) {
      return band == LoadBand.Idle || band == LoadBand.Light ? 20 : 10;
    }

    /// <summary>Qualifying days in a baseline.</summary>
    public const int BaselineDays = 7;

    /// <summary>The recent window: the last this many qualifying days...</summary>
    public const int RecentDays = 7;

    /// <summary>...within this many calendar days.</summary>
    public const int RecentWindowDays = 30;

    /// <summary>Recent days needed before comparing.</summary>
    public const int MinRecentDays = 3;

    /// <summary>Recent days that must show a change before it is reported.</summary>
    public const int ConsistentDays = 3;

    /// <summary>
    /// A change of twice the Worse threshold on the last two days is reported
    /// at once (a paste failure or a stopped fan is not a slow drift).
    /// </summary>
    public const int SuddenDays = 2;

    /// <summary>Days kept in the history file (two years, so summers can be compared).</summary>
    public const int RetentionDays = 730;

    /// <summary>Minimum days between two notifications for the same component.</summary>
    public const int NotificationIntervalDays = 7;

    // ---- verdicts ---------------------------------------------------------------

    /// <summary>Idle rise above the ambient sensor, °C: Watch and Worse.</summary>
    public const double IdleRiseWatch = 4;
    public const double IdleRiseWorse = 7;

    /// <summary>
    /// Idle rise above the other components' idle temperatures (no room
    /// sensor), °C. The stand-in follows the room less exactly.
    /// </summary>
    public const double RelativeRiseWatch = 5;
    public const double RelativeRiseWorse = 8;

    /// <summary>
    /// Absolute idle temperature with nothing to compare against, °C. Never
    /// more than Watch: a hot summer alone moves it this far.
    /// </summary>
    public const double AbsoluteRiseWatch = 8;

    /// <summary>Light-band rise, °C; at most Watch, since light work varies more.</summary>
    public const double LightRiseWatch = 6;

    /// <summary>
    /// Medium and heavy rise for components without a power reading (drives,
    /// chipset, memory), °C, when the mean load is similar; at most Watch.
    /// </summary>
    public const double LoadedRiseWatch = 8;

    /// <summary>Mean loads further apart than this, in % points, are not compared.</summary>
    public const double SimilarLoad = 10;

    /// <summary>°C per W, relative: Watch and Worse (medium and heavy bands).</summary>
    public const double ResistanceWatch = 0.08;
    public const double ResistanceWorse = 0.15;

    /// <summary>
    /// Power needed for °C per W to mean anything, W: CPU and VRM, GPU.
    /// Below it the ratio is dominated by sensor offsets.
    /// </summary>
    public const double MinCpuPower = 25;
    public const double MinGpuPower = 50;

    /// <summary>
    /// °C per W needs at least this rise over idle, °C. Many sensors report
    /// whole degrees, so a smaller step is mostly rounding.
    /// </summary>
    public const double MinResistanceRise = 10;

    /// <summary>Mean powers this far apart (ratio) are not compared.</summary>
    public const double PowerRatioLimit = 1.3;

    /// <summary>Fan speed at a similar temperature, relative: Watch only.</summary>
    public const double FanWatch = 0.15;

    /// <summary>Temperatures (and rises) within this many °C count as similar for the fan comparison.</summary>
    public const double SimilarTemperature = 2;

    /// <summary>Fan settings within this many % points count as similar.</summary>
    public const double SimilarDuty = 5;

    /// <summary>Fans slower than this, RPM, are left out (zero-RPM modes).</summary>
    public const double MinFanRpm = 300;

    /// <summary>GPU hot spot gap, °C above its baseline: Watch and Worse.</summary>
    public const double HotSpotGapWatch = 5;
    public const double HotSpotGapWorse = 10;
  }
}
