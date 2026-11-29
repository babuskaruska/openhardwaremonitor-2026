/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>How busy a component was, from its load signal (smoothed, with hysteresis).</summary>
  public enum LoadBand {
    /// <summary>Below 5 %.</summary>
    Idle,
    /// <summary>5 to 30 %.</summary>
    Light,
    /// <summary>30 to 70 %.</summary>
    Medium,
    /// <summary>70 % and more.</summary>
    Heavy
  }

  public enum CoolingComponentKind {
    Cpu,
    Gpu,
    Drive,
    /// <summary>The CPU power stage (VRM MOSFETs) on the motherboard.</summary>
    Vrm,
    /// <summary>The motherboard chipset (PCH).</summary>
    Chipset,
    /// <summary>A memory module with its own thermal sensor.</summary>
    Memory
  }

  public enum CoolingVerdict {
    /// <summary>Not enough steady data yet to compare with a baseline.</summary>
    Learning,
    /// <summary>Cooling performs as in the baseline (or better).</summary>
    Good,
    /// <summary>A consistent but moderate change; worth keeping an eye on.</summary>
    Watch,
    /// <summary>Cooling has clearly got worse.</summary>
    Worse
  }

  /// <summary>What temperatures were compared against.</summary>
  public enum CoolingReference {
    /// <summary>A motherboard sensor that follows the room (best).</summary>
    Ambient,
    /// <summary>
    /// No room sensor: the same day's idle temperatures of the other
    /// components stand in for the room, so a warm day lifts everything alike.
    /// </summary>
    OtherComponents,
    /// <summary>
    /// For °C per W without a room sensor: the rise from the same day's idle
    /// temperature per extra watt, so the room cancels out.
    /// </summary>
    SameDayIdle,
    /// <summary>Absolute temperatures; room temperature unknown, so thresholds are wider.</summary>
    Absolute
  }

  public enum CoolingMetric {
    /// <summary>Temperature above the reference, °C.</summary>
    TemperatureRise,
    /// <summary>Temperature above the reference per watt, °C/W.</summary>
    ThermalResistance,
    /// <summary>Fan speed at a similar temperature, RPM.</summary>
    FanSpeedAtTemperature,
    /// <summary>Fan speed at a similar fan setting (duty), RPM.</summary>
    FanSpeedAtDuty,
    /// <summary>GPU hot spot minus core temperature, °C.</summary>
    HotSpotGap
  }

  public enum CoolingFindingKind {
    Worse,
    Watch,
    /// <summary>Clearly better than the baseline.</summary>
    Better,
    /// <summary>The change since the user reset the baseline (for example after cleaning).</summary>
    AfterBaselineReset,
    /// <summary>A caveat, such as an unknown room temperature.</summary>
    Note
  }

  public enum CoolingEventKind {
    /// <summary>The user started a new baseline.</summary>
    BaselineReset,
    /// <summary>The room temperature sensor changed; every baseline started over.</summary>
    AmbientChanged,
    /// <summary>The learned data was deleted.</summary>
    DataReset
  }

  /// <summary>Statistics of one band over a set of days. NaN marks values that are unknown.</summary>
  public sealed class CoolingBandSummary {

    internal CoolingBandSummary() { }

    public int Days { get; internal set; }

    /// <summary>Steady hours counted.</summary>
    public double Hours { get; internal set; }

    public DateTime FirstDate { get; internal set; }
    public DateTime LastDate { get; internal set; }

    public double MeanTemperature { get; internal set; } = double.NaN;
    public double MaxTemperature { get; internal set; } = double.NaN;

    /// <summary>°C above the ambient sensor (NaN without one).</summary>
    public double MeanRise { get; internal set; } = double.NaN;
    public double P95Rise { get; internal set; } = double.NaN;
    public double MaxRise { get; internal set; } = double.NaN;

    /// <summary>The 95th percentile of the absolute temperature, for days without an ambient sensor.</summary>
    public double P95Temperature { get; internal set; } = double.NaN;

    public double MeanAmbient { get; internal set; } = double.NaN;

    /// <summary>°C above ambient per W (NaN without ambient or power).</summary>
    public double Resistance { get; internal set; } = double.NaN;

    public double MeanPower { get; internal set; } = double.NaN;
    public double MeanFanRpm { get; internal set; } = double.NaN;

    /// <summary>Mean fan setting, %.</summary>
    public double MeanDuty { get; internal set; } = double.NaN;

    /// <summary>Mean load within the band, %.</summary>
    public double MeanLoad { get; internal set; } = double.NaN;

    /// <summary>Mean hot spot minus core temperature, °C.</summary>
    public double HotSpotGap { get; internal set; } = double.NaN;
  }

  /// <summary>The comparison of one load band with its baseline.</summary>
  public sealed class CoolingBandHealth {

    internal CoolingBandHealth(LoadBand band) {
      Band = band;
    }

    public LoadBand Band { get; }
    public CoolingVerdict Verdict { get; internal set; } = CoolingVerdict.Learning;

    /// <summary>What <see cref="BaselineRise"/> and <see cref="RecentRise"/> are measured against.</summary>
    public CoolingReference Reference { get; internal set; } = CoolingReference.Absolute;

    /// <summary>Days with enough steady time in this band in the baseline so far.</summary>
    public int BaselineDays { get; internal set; }
    public int RequiredBaselineDays { get; internal set; } = CoolingThresholds.BaselineDays;

    /// <summary>Recent days compared (at most <see cref="CoolingThresholds.RecentDays"/>).</summary>
    public int RecentDays { get; internal set; }

    /// <summary>Pooled statistics of the baseline days, or null before any.</summary>
    public CoolingBandSummary? Baseline { get; internal set; }

    /// <summary>Pooled statistics of the recent days, or null when none.</summary>
    public CoolingBandSummary? Recent { get; internal set; }

    /// <summary>Median daily temperature above <see cref="Reference"/> in the baseline, °C.</summary>
    public double BaselineRise { get; internal set; } = double.NaN;
    public double RecentRise { get; internal set; } = double.NaN;

    /// <summary>Recent minus baseline rise, °C (positive is warmer).</summary>
    public double RiseChange {
      get { return RecentRise - BaselineRise; }
    }

    /// <summary>Median daily °C per W in the baseline (medium and heavy bands with power).</summary>
    public double BaselineResistance { get; internal set; } = double.NaN;
    public double RecentResistance { get; internal set; } = double.NaN;

    /// <summary>Relative change of °C per W (0.1 is 10 % worse).</summary>
    public double ResistanceChange {
      get { return RecentResistance / BaselineResistance - 1; }
    }

    public double BaselineFanRpm { get; internal set; } = double.NaN;
    public double RecentFanRpm { get; internal set; } = double.NaN;

    /// <summary>Relative change of the fan speed at a similar temperature.</summary>
    public double FanChange {
      get { return RecentFanRpm / BaselineFanRpm - 1; }
    }
  }

  /// <summary>A plain-language result with the numbers behind it.</summary>
  public sealed class CoolingFinding {

    internal CoolingFinding() { }

    public string ComponentId { get; internal set; } = "";
    public string ComponentName { get; internal set; } = "";
    public CoolingComponentKind ComponentKind { get; internal set; }
    public CoolingFindingKind Kind { get; internal set; }

    /// <summary>Watch or Worse for problems, Good for improvements and notes.</summary>
    public CoolingVerdict Verdict { get; internal set; }

    public CoolingMetric Metric { get; internal set; }
    public LoadBand Band { get; internal set; }
    public CoolingReference Reference { get; internal set; }

    /// <summary>A short headline, such as "Processor idles 6 °C warmer".</summary>
    public string Title { get; internal set; } = "";

    /// <summary>The full sentence with the numbers and likely causes.</summary>
    public string Message { get; internal set; } = "";

    public double BaselineValue { get; internal set; } = double.NaN;
    public double RecentValue { get; internal set; } = double.NaN;

    /// <summary>Recent minus baseline, in <see cref="Unit"/> (relative metrics: a fraction).</summary>
    public double Change { get; internal set; } = double.NaN;

    /// <summary>"°C", "°C/W" or "RPM", the unit of the baseline and recent values.</summary>
    public string Unit { get; internal set; } = "";

    /// <summary>Recent days that showed the change, out of <see cref="DaysCompared"/>.</summary>
    public int DaysAffected { get; internal set; }
    public int DaysCompared { get; internal set; }

    /// <summary>For <see cref="CoolingFindingKind.AfterBaselineReset"/>: the local date of the reset.</summary>
    public DateTime? Since { get; internal set; }
  }

  /// <summary>One week of a band, for long-term charts. NaN where unknown.</summary>
  public sealed class CoolingTrendPoint {

    internal CoolingTrendPoint() { }

    /// <summary>The Monday the week starts on (local date).</summary>
    public DateTime WeekStart { get; internal set; }
    public double Hours { get; internal set; }
    public double MeanTemperature { get; internal set; } = double.NaN;
    public double MeanRise { get; internal set; } = double.NaN;
    public double Resistance { get; internal set; } = double.NaN;
    public double MeanFanRpm { get; internal set; } = double.NaN;
    public double MeanAmbient { get; internal set; } = double.NaN;
    public double MeanPower { get; internal set; } = double.NaN;
  }

  public sealed class CoolingTrend {

    internal CoolingTrend(LoadBand band, IReadOnlyList<CoolingTrendPoint> weeks) {
      Band = band;
      Weeks = weeks;
    }

    public LoadBand Band { get; }

    /// <summary>Oldest first; weeks without steady data are left out.</summary>
    public IReadOnlyList<CoolingTrendPoint> Weeks { get; }
  }

  /// <summary>How far the baseline has got.</summary>
  public sealed class CoolingLearning {

    internal CoolingLearning() { }

    /// <summary>The band the progress refers to (the one with the most baseline days).</summary>
    public LoadBand Band { get; internal set; }
    public int BaselineDays { get; internal set; }
    public int RequiredDays { get; internal set; } = CoolingThresholds.BaselineDays;

    /// <summary>True once at least one band has a full baseline.</summary>
    public bool Ready { get; internal set; }

    /// <summary>The first local date of the current baseline.</summary>
    public DateTime BaselineStart { get; internal set; }

    /// <summary>True when the user set the baseline (after cleaning, for example).</summary>
    public bool FromUser { get; internal set; }

    /// <summary>"4 of 7 days", or "Baseline complete".</summary>
    public string Text { get; internal set; } = "";
  }

  /// <summary>The health of one component's cooling.</summary>
  public sealed class ComponentHealth {

    internal ComponentHealth() { }

    /// <summary>Stable identifier: kind and temperature sensor, such as "cpu:/intelcpu/0/temperature/28".</summary>
    public string Id { get; internal set; } = "";
    public CoolingComponentKind Kind { get; internal set; }

    /// <summary>A short label: "Processor", "Graphics card", the drive's model, "Chipset".</summary>
    public string Name { get; internal set; } = "";

    /// <summary>The temperature sensor followed, such as "CPU Package".</summary>
    public string SensorName { get; internal set; } = "";
    public string HardwareName { get; internal set; } = "";

    /// <summary>The second temperature, such as "GPU Hot Spot", if any.</summary>
    public string? SecondaryName { get; internal set; }

    /// <summary>The fan followed, if any.</summary>
    public string? FanName { get; internal set; }

    /// <summary>Whether the component is in the sensor tree right now.</summary>
    public bool IsPresent { get; internal set; }

    public DateTime FirstSeen { get; internal set; }
    public DateTime LastSeenUtc { get; internal set; }
    public int DaysRecorded { get; internal set; }

    public CoolingVerdict Verdict { get; internal set; }

    /// <summary>One sentence for a list or a card.</summary>
    public string Summary { get; internal set; } = "";

    /// <summary>All four bands, in <see cref="LoadBand"/> order.</summary>
    public IReadOnlyList<CoolingBandHealth> Bands { get; internal set; } = Array.Empty<CoolingBandHealth>();

    /// <summary>Most severe first.</summary>
    public IReadOnlyList<CoolingFinding> Findings { get; internal set; } = Array.Empty<CoolingFinding>();

    /// <summary>Weekly series per band, in <see cref="LoadBand"/> order.</summary>
    public IReadOnlyList<CoolingTrend> Trends { get; internal set; } = Array.Empty<CoolingTrend>();

    public CoolingLearning Learning { get; internal set; } = new CoolingLearning();

    public CoolingBandHealth Band(LoadBand band) {
      return Bands[(int)band];
    }
  }

  public sealed class CoolingEvent {

    internal CoolingEvent() { }

    public DateTime TimeUtc { get; internal set; }
    public DateTime LocalDate { get; internal set; }
    public CoolingEventKind Kind { get; internal set; }

    /// <summary>The component, or null for all of them.</summary>
    public string? ComponentId { get; internal set; }

    /// <summary>The user's note, such as "Cleaned the dust filters".</summary>
    public string? Note { get; internal set; }
  }

  /// <summary>
  /// A snapshot of everything learned, from <see cref="CoolingHealthService.Evaluate"/>.
  /// Immutable; safe to read on any thread.
  /// </summary>
  public sealed class CoolingReport {

    internal CoolingReport() { }

    public DateTime GeneratedUtc { get; internal set; }

    /// <summary>Whether learning is switched on.</summary>
    public bool Enabled { get; internal set; }

    /// <summary>The worst verdict of the present components (Learning when none is ready).</summary>
    public CoolingVerdict Verdict { get; internal set; }

    /// <summary>Present components first, then remembered ones that are gone.</summary>
    public IReadOnlyList<ComponentHealth> Components { get; internal set; } = Array.Empty<ComponentHealth>();

    /// <summary>Every finding of every component, most severe first.</summary>
    public IReadOnlyList<CoolingFinding> Findings { get; internal set; } = Array.Empty<CoolingFinding>();

    /// <summary>The motherboard sensor used for the room temperature, or null when there is none.</summary>
    public string? AmbientSensorName { get; internal set; }
    public string? AmbientSensorId { get; internal set; }

    public bool AmbientKnown {
      get { return AmbientSensorId != null; }
    }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<CoolingEvent> Events { get; internal set; } = Array.Empty<CoolingEvent>();

    /// <summary>The first day anything was recorded, or null.</summary>
    public DateTime? FirstDate { get; internal set; }

    /// <summary>Distinct days with steady data, over all components.</summary>
    public int DaysRecorded { get; internal set; }

    /// <summary>Set when the history file could not be read and learning started over.</summary>
    public string? LoadProblem { get; internal set; }

    public ComponentHealth? Find(string id) {
      foreach (ComponentHealth component in Components)
        if (component.Id == id)
          return component;
      return null;
    }

    internal static CoolingReport Empty(DateTime utc, bool enabled) {
      return new CoolingReport { GeneratedUtc = utc, Enabled = enabled };
    }
  }

  /// <summary>Raised when a component's cooling became Worse (at most once a week per component).</summary>
  public sealed class CoolingNotification : EventArgs {

    internal CoolingNotification(ComponentHealth component, CoolingFinding finding) {
      Component = component;
      Finding = finding;
    }

    public ComponentHealth Component { get; }

    /// <summary>The most severe finding.</summary>
    public CoolingFinding Finding { get; }
  }
}
