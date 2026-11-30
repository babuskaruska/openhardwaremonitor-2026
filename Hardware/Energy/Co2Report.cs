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

namespace OpenHardwareMonitor.Hardware.Energy {

  /// <summary>Where the CO₂ estimate's intensity comes from.</summary>
  public enum Co2Mode {
    /// <summary>No CO₂ estimate.</summary>
    Off,
    /// <summary>The country's yearly average (a built-in table; no network).</summary>
    Average,
    /// <summary>Energy-Charts' measured intensity per hour where known, else the yearly average (opt-in network).</summary>
    Hourly
  }

  /// <summary>
  /// The CO₂ estimate for the energy report: an estimate, always, because
  /// the energy itself is mostly estimated and the grid's intensity is an
  /// average over a country (or a country-wide hour), not your supplier's
  /// contract. Grams of CO₂-equivalent.
  /// </summary>
  public sealed class Co2Report {
    public Co2Mode Mode { get; init; }
    /// <summary>ISO country code the intensity is for ("EE"), or "WORLD" for the world average.</summary>
    public string Country { get; init; } = "";
    /// <summary>"Estonia".</summary>
    public string CountryName { get; init; } = "";
    /// <summary>The yearly average intensity used where no hourly value is known.</summary>
    public double AverageGramsPerKWh { get; init; }
    /// <summary>Its year, for example 2025.</summary>
    public int AverageYear { get; init; }
    /// <summary>"Ember, Yearly Electricity Data (via Our World in Data)".</summary>
    public string AverageSource { get; init; } = Co2Factors.Source;
    /// <summary>"Energy-Charts (Fraunhofer ISE)" in hourly mode, else null.</summary>
    public string? HourlySource { get; init; }
    /// <summary>The share of this month's energy priced with an hourly intensity (0-1); 0 in average mode.</summary>
    public double HourlyShareThisMonth { get; init; }
    /// <summary>The intensity used for the hour now, gCO₂e/kWh.</summary>
    public double CurrentGramsPerKWh { get; init; }
    /// <summary>True when <see cref="CurrentGramsPerKWh"/> is an hourly value, not the average.</summary>
    public bool CurrentIsHourly { get; init; }
    /// <summary>Grams per hour at the power drawn now; null without a reading.</summary>
    public double? GramsPerHourNow { get; init; }
    /// <summary>This month's grams per hour the PC was on; null before any use.</summary>
    public double? GramsPerHourOfUse { get; init; }

    public double Today { get; init; }
    public double Yesterday { get; init; }
    public double Last7Days { get; init; }
    public double ThisMonth { get; init; }
    public double LastMonth { get; init; }
    public double ThisYear { get; init; }
    public double AllTime { get; init; }
    /// <summary>This month's expected total at the current pace; null in its first two days.</summary>
    public double? MonthProjection { get; init; }

    /// <summary>Grams per local month with data, oldest first ("2026-11").</summary>
    public IReadOnlyList<KeyValuePair<string, double>> Months { get; init; } = Array.Empty<KeyValuePair<string, double>>();

    /// <summary>Why hourly values are missing ("No connection to Energy-Charts"); null when fine or not used.</summary>
    public string? Problem { get; init; }
    public DateTime? HourlyUpdatedUtc { get; init; }

    /// <summary>Kilometres in a typical petrol car with the same CO₂.</summary>
    public static double CarKilometres(double grams) {
      return grams / Co2Format.CarGramsPerKm;
    }
  }

  /// <summary>Wording and units of the CO₂ estimate, shared by the page, the API and the summary.</summary>
  public static class Co2Format {

    /// <summary>
    /// About 400 g of CO₂ per mile (249 g/km) for a typical passenger
    /// vehicle: US EPA, "Greenhouse Gas Emissions from a Typical Passenger
    /// Vehicle" (tailpipe CO₂, petrol car at 22.2 mpg). See docs/co2.md.
    /// </summary>
    public const double CarGramsPerKm = 400 / 1.609344;
    public const string CarSource = "US EPA, typical passenger vehicle (about 400 g CO₂ per mile)";
    public const string HourlySourceName = "Energy-Charts (Fraunhofer ISE)";

    /// <summary>"850 g", "4.2 kg", "1.3 t".</summary>
    public static string Mass(double grams, CultureInfo? culture = null) {
      CultureInfo c = culture ?? CultureInfo.InvariantCulture;
      if (grams < 1000)
        return Math.Round(grams).ToString("0", c) + " g";
      if (grams < 1000000)
        return (grams / 1000).ToString(grams < 10000 ? "0.0" : "0", c) + " kg";
      return (grams / 1000000).ToString("0.0", c) + " t";
    }

    /// <summary>"25 km", "1.5 km", "under 1 km".</summary>
    public static string Kilometres(double km, CultureInfo? culture = null) {
      CultureInfo c = culture ?? CultureInfo.InvariantCulture;
      if (km < 1)
        return Tr("under 1 km");
      return km.ToString(km < 10 ? "0.#" : "0", c) + " km";
    }

    /// <summary>"Estonia's grid, 319 g/kWh on average in 2025 (Ember)".</summary>
    public static string Basis(Co2Report r, CultureInfo? culture = null) {
      CultureInfo c = culture ?? CultureInfo.InvariantCulture;
      string average = Math.Round(r.AverageGramsPerKWh).ToString("0", c) + " g/kWh";
      // English says "Estonia's grid"; other languages get the plain name for their own grammar.
      string place = r.Country == "WORLD" ? Tr("The world average")
        : TrF("{0} grid", OpenHardwareMonitor.Localization.Translations.Current.IsSource ? Possessive(r.CountryName) : Tr(r.CountryName));
      if (r.Mode == Co2Mode.Hourly)
        return TrF("{0} hour by hour from {1} where known, else {2} ({3} average, Ember)", place, HourlySourceName,
          average, r.AverageYear.ToString(c));
      return TrF("{0}, {1} on average in {2} (Ember)", place, average, r.AverageYear.ToString(c));
    }

    private static string Possessive(string name) {
      if (name.StartsWith("the ", StringComparison.Ordinal))
        return "The " + name.Substring(4) + "'s";
      return name.EndsWith("s", StringComparison.Ordinal) ? name + "'" : name + "'s";
    }
  }
}
