/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Energy {

  // CONTRACT between the energy engine and the user interface. The engine
  // fills these immutable snapshots; the Energy page, the overview, the web
  // API and Export for AI only read them. Add members freely; do not rename
  // or remove one without updating both sides.

  /// <summary>Where the wall power figure comes from.</summary>
  public enum PowerSource {
    /// <summary>Sum of the parts' sensors plus an estimate for the rest and the power supply's losses.</summary>
    Estimated,
    /// <summary>The estimate, scaled to match a wall meter reading the user entered.</summary>
    Calibrated,
    /// <summary>A power supply with telemetry (Corsair HXi/RMi/AXi and similar) reports its input power.</summary>
    MeasuredPsu
  }

  /// <summary>How electricity is priced.</summary>
  public enum PriceMode {
    /// <summary>No price: energy only, no costs.</summary>
    None,
    /// <summary>One price per kWh.</summary>
    Fixed,
    /// <summary>A day price and a night price (night hours and, optionally, weekends).</summary>
    DayNight,
    /// <summary>Day-ahead exchange price per hour or quarter hour for a bidding zone, plus extras and VAT.</summary>
    Spot
  }

  /// <summary>One part of the PC's power, for the breakdown bar.</summary>
  public sealed class PowerPart {
    public PowerPart(string id, string label, double watts, bool estimated) {
      Id = id;
      Label = label;
      Watts = watts;
      Estimated = estimated;
    }

    /// <summary>"cpu", "gpu" (one per card: "gpu/0", "gpu/1"), "board", "memory", "drives", "fans", "monitor", "psu-loss", "other".</summary>
    public string Id { get; }
    /// <summary>For people, for example "Processor", "RTX 3070", "Power supply losses".</summary>
    public string Label { get; }
    public double Watts { get; }
    /// <summary>True when this part is a rule-of-thumb estimate rather than a sensor reading.</summary>
    public bool Estimated { get; }
  }

  /// <summary>What the PC draws right now.</summary>
  public sealed class PowerReading {
    public PowerReading(DateTime timeUtc, double wallWatts, PowerSource source,
      IReadOnlyList<PowerPart> parts, double? pricePerKWh, double? costPerHour) {
      TimeUtc = timeUtc;
      WallWatts = wallWatts;
      Source = source;
      Parts = parts;
      PricePerKWh = pricePerKWh;
      CostPerHour = costPerHour;
    }

    public DateTime TimeUtc { get; }
    /// <summary>Power drawn from the wall, in watts, including the monitor when the user added one.</summary>
    public double WallWatts { get; }
    public PowerSource Source { get; }
    /// <summary>The parts, largest first; they add up to <see cref="WallWatts"/>.</summary>
    public IReadOnlyList<PowerPart> Parts { get; }
    /// <summary>The price now, in the currency per kWh; null without a price.</summary>
    public double? PricePerKWh { get; }
    /// <summary>What running the PC like this for an hour costs; null without a price.</summary>
    public double? CostPerHour { get; }
  }

  /// <summary>Energy and cost over a span of time (an hour, a day, a month...).</summary>
  public sealed class EnergyPeriod {
    public EnergyPeriod(DateTime startUtc, DateTime endUtc, double kWh, double? cost,
      double coveredHours, double averageWatts, double peakWatts,
      IReadOnlyDictionary<string, double> kWhByPart) {
      StartUtc = startUtc;
      EndUtc = endUtc;
      KWh = kWh;
      Cost = cost;
      CoveredHours = coveredHours;
      AverageWatts = averageWatts;
      PeakWatts = peakWatts;
      KWhByPart = kWhByPart;
    }

    public DateTime StartUtc { get; }
    public DateTime EndUtc { get; }
    /// <summary>Energy from the wall while Open Hardware Monitor ran, in kWh.</summary>
    public double KWh { get; }
    /// <summary>Its cost at the price of each moment; null without a price.</summary>
    public double? Cost { get; }
    /// <summary>Hours within the span when the PC was on and measured.</summary>
    public double CoveredHours { get; }
    /// <summary>Mean wall power over the covered hours.</summary>
    public double AverageWatts { get; }
    public double PeakWatts { get; }
    /// <summary>kWh per part id ("cpu", "gpu", "rest", "psu-loss", "monitor").</summary>
    public IReadOnlyDictionary<string, double> KWhByPart { get; }
  }

  /// <summary>The final price (exchange price plus extras plus VAT) for a span of time.</summary>
  public sealed class PricePoint {
    public PricePoint(DateTime startUtc, TimeSpan length, double pricePerKWh) {
      StartUtc = startUtc;
      Length = length;
      PricePerKWh = pricePerKWh;
    }

    public DateTime StartUtc { get; }
    /// <summary>One hour, or 15 minutes since the exchanges moved to quarter hours.</summary>
    public TimeSpan Length { get; }
    /// <summary>In the currency per kWh, everything included.</summary>
    public double PricePerKWh { get; }
  }

  /// <summary>The cheapest run of consecutive hours, for "best time for a long render".</summary>
  public sealed class CheapWindow {
    public CheapWindow(DateTime startUtc, TimeSpan length, double averagePricePerKWh) {
      StartUtc = startUtc;
      Length = length;
      AveragePricePerKWh = averagePricePerKWh;
    }

    public DateTime StartUtc { get; }
    public TimeSpan Length { get; }
    public double AveragePricePerKWh { get; }
  }

  /// <summary>Everything the Energy page shows, at one moment.</summary>
  public sealed class EnergyReport {
    public DateTime GeneratedUtc { get; init; }
    /// <summary>Null until the first sample, or when no power sensor at all is available.</summary>
    public PowerReading? Now { get; init; }
    /// <summary>For example "€", "$", "kr".</summary>
    public string CurrencySymbol { get; init; } = "€";
    /// <summary>ISO code, for example "EUR".</summary>
    public string CurrencyCode { get; init; } = "EUR";
    public PriceMode PriceMode { get; init; }
    /// <summary>The bidding zone for <see cref="PriceMode.Spot"/>, for example "EE".</summary>
    public string? SpotArea { get; init; }

    public EnergyPeriod? Today { get; init; }
    public EnergyPeriod? Yesterday { get; init; }
    public EnergyPeriod? Last7Days { get; init; }
    public EnergyPeriod? ThisMonth { get; init; }
    public EnergyPeriod? LastMonth { get; init; }
    public EnergyPeriod? ThisYear { get; init; }
    public EnergyPeriod? AllTime { get; init; }
    /// <summary>This month's expected total at the current pace; null in its first two days.</summary>
    public double? MonthProjectionKWh { get; init; }
    public double? MonthProjectionCost { get; init; }

    /// <summary>The last 48 hours, one per hour, oldest first (hours with no data have CoveredHours 0).</summary>
    public IReadOnlyList<EnergyPeriod> Hours { get; init; } = Array.Empty<EnergyPeriod>();
    /// <summary>Up to 400 days, oldest first.</summary>
    public IReadOnlyList<EnergyPeriod> Days { get; init; } = Array.Empty<EnergyPeriod>();
    /// <summary>Every month with data, oldest first.</summary>
    public IReadOnlyList<EnergyPeriod> Months { get; init; } = Array.Empty<EnergyPeriod>();

    /// <summary>Known prices from the start of today to the end of tomorrow (tomorrow's arrive in the early afternoon, Central European time).</summary>
    public IReadOnlyList<PricePoint> Prices { get; init; } = Array.Empty<PricePoint>();
    /// <summary>The cheapest three consecutive hours still ahead today, and tomorrow when known.</summary>
    public CheapWindow? CheapestToday { get; init; }
    public CheapWindow? CheapestTomorrow { get; init; }
    /// <summary>Why prices are missing ("No connection to the price service", ...); null when fine.</summary>
    public string? PriceProblem { get; init; }
    public DateTime? PricesUpdatedUtc { get; init; }

    /// <summary>Typical wall power when idle and under heavy load, from the last 14 days; null until known.</summary>
    public double? TypicalIdleWatts { get; init; }
    public double? TypicalHeavyWatts { get; init; }
    /// <summary>What a month costs if the PC idled around the clock; null without a price.</summary>
    public double? IdleAllMonthCost { get; init; }
    /// <summary>What an hour of heavy use (a game) costs at the average price of the last 30 days.</summary>
    public double? HeavyHourCost { get; init; }

    /// <summary>When the history starts.</summary>
    public DateTime? TrackingSinceUtc { get; init; }
    /// <summary>True when the processor's power is estimated from its load (no full sensor access).</summary>
    public bool CpuPowerEstimated { get; init; }

    // ---- added by the engine (not in the first contract) ----

    /// <summary>The price rule in words, for example "Day-ahead price EE + 0.05 €/kWh, VAT 24 %" or "No price".</summary>
    public string PriceDescription { get; init; } = Tr("No price");
    /// <summary>
    /// The price per kWh the "typical" costs use: the mean of what was paid over the
    /// last 30 days, or from the settings until enough is recorded; null without a price.
    /// </summary>
    public double? AveragePricePerKWh { get; init; }
    /// <summary>The wall meter factor (1 when not calibrated). It applies only to the estimate, not to a measuring power supply.</summary>
    public double CalibrationFactor { get; init; } = 1;

    /// <summary>
    /// The CO₂ estimate (Co2Service.cs), set by the engine once before the
    /// report is handed out; null when the estimate is turned off.
    /// </summary>
    public Co2Report? Co2 { get; internal set; }
  }
}
