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

  /// <summary>A country's yearly average carbon intensity of electricity.</summary>
  public sealed class Co2Factor {
    internal Co2Factor(string country, string name, double gramsPerKWh, int year) {
      Country = country;
      Name = name;
      GramsPerKWh = gramsPerKWh;
      Year = year;
    }

    /// <summary>ISO 3166 alpha-2, "EU" for the European Union, "WORLD" for the world average.</summary>
    public string Country { get; }
    /// <summary>In English ("Estonia", "the world"); see <see cref="DisplayName"/>.</summary>
    public string Name { get; }
    /// <summary><see cref="Name"/> in the interface language.</summary>
    public string DisplayName => Tr(Name);
    /// <summary>Grams of CO₂-equivalent per kWh generated, life-cycle.</summary>
    public double GramsPerKWh { get; }
    public int Year { get; }
  }

  /// <summary>
  /// Yearly average carbon intensity of electricity per country, for the CO₂
  /// estimate without any network use. The figures are the life-cycle
  /// carbon intensity of electricity generation (gCO₂e/kWh) for 2025 from
  /// Ember's Yearly Electricity Data, as published by Our World in Data
  /// ("Carbon intensity of electricity generation", grapher
  /// carbon-intensity-electricity, updated 30 June 2026, CC BY 4.0),
  /// rounded to whole grams. Ukraine and Iceland have no 2025 figure there;
  /// their latest years are used. See docs/co2.md.
  /// </summary>
  public static class Co2Factors {

    public const string Source = "Ember, Yearly Electricity Data (via Our World in Data)";
    public const string SourceUrl = "https://ourworldindata.org/grapher/carbon-intensity-electricity";
    public const int Year = 2025;

    private static readonly Co2Factor[] all = {
      F("AT", "Austria", 117), F("BA", "Bosnia and Herzegovina", 571), F("BE", "Belgium", 150),
      F("BG", "Bulgaria", 276), F("CH", "Switzerland", 39), F("CY", "Cyprus", 489), F("CZ", "Czechia", 401),
      F("DE", "Germany", 330), F("DK", "Denmark", 114), F("EE", "Estonia", 319), F("ES", "Spain", 154),
      F("FI", "Finland", 57), F("FR", "France", 41), F("GB", "United Kingdom", 217), F("GE", "Georgia", 146),
      F("GR", "Greece", 315), F("HR", "Croatia", 159), F("HU", "Hungary", 163), F("IE", "Ireland", 257),
      F("IS", "Iceland", 28, 2024), F("IT", "Italy", 285), F("LT", "Lithuania", 138), F("LU", "Luxembourg", 123),
      F("LV", "Latvia", 139), F("MD", "Moldova", 633), F("ME", "Montenegro", 264), F("MK", "North Macedonia", 441),
      F("MT", "Malta", 484), F("NL", "Netherlands", 254), F("NO", "Norway", 28), F("PL", "Poland", 589),
      F("PT", "Portugal", 128), F("RO", "Romania", 251), F("RS", "Serbia", 696), F("SE", "Sweden", 35),
      F("SI", "Slovenia", 183), F("SK", "Slovakia", 95), F("TR", "Turkey", 475), F("UA", "Ukraine", 250, 2022),
      F("US", "United States", 384), F("CA", "Canada", 191), F("MX", "Mexico", 474), F("BR", "Brazil", 110),
      F("AR", "Argentina", 346), F("CL", "Chile", 289), F("AU", "Australia", 525), F("NZ", "New Zealand", 93),
      F("JP", "Japan", 477), F("KR", "South Korea", 417), F("TW", "Taiwan", 633), F("CN", "China", 525),
      F("IN", "India", 670), F("SG", "Singapore", 497), F("ZA", "South Africa", 699),
      F("EU", "the European Union", 210)
    };

    /// <summary>The world average, for a country not in the table.</summary>
    public static readonly Co2Factor World = F("WORLD", "the world", 458);

    private static readonly Dictionary<string, Co2Factor> byCountry = Build();

    private static Co2Factor F(string code, string name, double grams, int year = Year) {
      return new Co2Factor(code, name, grams, year);
    }

    private static Dictionary<string, Co2Factor> Build() {
      Dictionary<string, Co2Factor> map = new Dictionary<string, Co2Factor>(StringComparer.OrdinalIgnoreCase);
      foreach (Co2Factor f in all)
        map[f.Country] = f;
      map["UK"] = map["GB"];
      return map;
    }

    public static IReadOnlyList<Co2Factor> All {
      get { return all; }
    }

    /// <summary>The factor for a country code, or null when it is not in the table.</summary>
    public static Co2Factor? Find(string? country) {
      if (string.IsNullOrWhiteSpace(country))
        return null;
      return byCountry.TryGetValue(country!.Trim(), out Co2Factor? f) ? f : null;
    }

    /// <summary>The factor for a country, or the world average.</summary>
    public static Co2Factor For(string? country) {
      return Find(country) ?? World;
    }

    /// <summary>The country of a bidding zone: "DE-LU" is Germany, "SE3" Sweden, "IT-North" Italy.</summary>
    public static string CountryOfArea(string? area) {
      if (string.IsNullOrWhiteSpace(area) || area!.Trim().Length < 2)
        return "";
      return area.Trim().Substring(0, 2).ToUpperInvariant();
    }

    /// <summary>
    /// The country to use: the setting if one is chosen, else the exchange
    /// price area's country when that is the price, else Windows' region.
    /// </summary>
    public static string ResolveCountry(string? setting, PriceMode mode, string? spotArea, string? region) {
      if (!string.IsNullOrWhiteSpace(setting) && Find(setting) != null)
        return setting!.Trim().ToUpperInvariant() == "UK" ? "GB" : setting.Trim().ToUpperInvariant();
      if (mode == PriceMode.Spot && CountryOfArea(spotArea).Length == 2)
        return CountryOfArea(spotArea);
      if (!string.IsNullOrWhiteSpace(region))
        return region!.Trim().ToUpperInvariant();
      return "";
    }

    /// <summary>Windows' region, or "" when unknown.</summary>
    public static string WindowsRegion() {
      try {
        return RegionInfo.CurrentRegion.TwoLetterISORegionName;
      } catch (ArgumentException) {
        return "";
      }
    }
  }
}
