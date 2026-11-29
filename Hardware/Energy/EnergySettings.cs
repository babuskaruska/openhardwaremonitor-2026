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

  /// <summary>
  /// The energy settings, read once from <see cref="ISettings"/> and then
  /// immutable, so the sensor thread can use a snapshot without locks.
  /// Values that cannot be parsed fall back to their defaults.
  /// </summary>
  internal sealed class EnergySettings {

    public const double DefaultPsuEfficiency = 88;
    public const int DefaultNightStart = 22;
    public const int DefaultNightEnd = 7;

    public bool Enabled { get; private set; } = true;
    public PriceMode Mode { get; private set; } = PriceMode.None;
    public double FixedPrice { get; private set; }
    public double DayPrice { get; private set; }
    public double NightPrice { get; private set; }
    public int NightStart { get; private set; } = DefaultNightStart;
    public int NightEnd { get; private set; } = DefaultNightEnd;
    public bool WeekendIsNight { get; private set; }
    public string SpotArea { get; private set; } = "EE";
    public double SpotExtra { get; private set; }
    public double VatPercent { get; private set; }
    /// <summary>True when the VAT came from the zone's default rather than the settings.</summary>
    public bool VatIsDefault { get; private set; }
    public string CurrencyCode { get; private set; } = "EUR";
    public string CurrencySymbol { get; private set; } = "€";
    public double PsuEfficiency { get; private set; } = DefaultPsuEfficiency;
    /// <summary>Watts for board, memory, drives and fans together, or null for automatic.</summary>
    public double? RestWatts { get; private set; }
    public double MonitorWatts { get; private set; }
    public double Calibration { get; private set; } = 1;

    public static EnergySettings Read(ISettings settings) {
      EnergySettings s = new EnergySettings();
      s.Enabled = settings.GetValue(EnergyService.EnabledSetting, "true") != "false";
      if (Enum.TryParse(settings.GetValue(EnergyService.PriceModeSetting, "None"), true, out PriceMode mode) &&
        Enum.IsDefined(typeof(PriceMode), mode))
        s.Mode = mode;
      s.FixedPrice = Number(settings, EnergyService.FixedPriceSetting, 0, -10, 100);
      s.DayPrice = Number(settings, EnergyService.DayPriceSetting, 0, -10, 100);
      s.NightPrice = Number(settings, EnergyService.NightPriceSetting, 0, -10, 100);
      s.NightStart = (int)Number(settings, EnergyService.NightStartSetting, DefaultNightStart, 0, 23);
      s.NightEnd = (int)Number(settings, EnergyService.NightEndSetting, DefaultNightEnd, 0, 23);
      s.WeekendIsNight = settings.GetValue(EnergyService.WeekendNightSetting, "false") == "true";
      string area = (settings.GetValue(EnergyService.SpotAreaSetting, "") ?? "").Trim();
      s.SpotArea = SpotAreas.Find(area)?.Code ?? SpotAreas.DefaultArea(RegionCode());
      s.SpotExtra = Number(settings, EnergyService.SpotExtraSetting, 0, -10, 100);
      string vat = settings.GetValue(EnergyService.VatSetting, "") ?? "";
      if (TryNumber(vat, out double vatValue) && vatValue >= 0 && vatValue <= 100) {
        s.VatPercent = vatValue;
      } else {
        s.VatPercent = SpotAreas.DefaultVatPercent(s.SpotArea) ?? 0;
        s.VatIsDefault = true;
      }
      string currency = (settings.GetValue(EnergyService.CurrencySetting, "") ?? "").Trim().ToUpperInvariant();
      if (currency.Length != 3)
        currency = DefaultCurrency();
      s.CurrencyCode = currency;
      s.CurrencySymbol = Currencies.Symbol(currency);
      s.PsuEfficiency = Number(settings, EnergyService.PsuEfficiencySetting, DefaultPsuEfficiency, 50, 99);
      string rest = (settings.GetValue(EnergyService.RestWattsSetting, "auto") ?? "auto").Trim();
      if (TryNumber(rest, out double restWatts) && restWatts >= 0 && restWatts <= 1000)
        s.RestWatts = restWatts;
      s.MonitorWatts = Number(settings, EnergyService.MonitorWattsSetting, 0, 0, 2000);
      s.Calibration = Number(settings, EnergyService.CalibrationSetting, 1,
        EnergyService.MinCalibration, EnergyService.MaxCalibration);
      return s;
    }

    /// <summary>The currency costs are shown in. Exchange prices are in euros and are not converted.</summary>
    public string EffectiveCurrencyCode {
      get { return Mode == PriceMode.Spot ? "EUR" : CurrencyCode; }
    }

    public string EffectiveCurrencySymbol {
      get { return Mode == PriceMode.Spot ? "€" : CurrencySymbol; }
    }

    private static double Number(ISettings settings, string key, double fallback, double min, double max) {
      string text = settings.GetValue(key, "") ?? "";
      if (!TryNumber(text, out double value) || value < min || value > max)
        return fallback;
      return value;
    }

    /// <summary>Invariant culture first; a decimal comma is accepted too.</summary>
    internal static bool TryNumber(string text, out double value) {
      text = text.Trim();
      if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        double.IsFinite(value))
        return true;
      if (text.IndexOf(',') >= 0 && text.IndexOf('.') < 0 &&
        double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        double.IsFinite(value))
        return true;
      value = 0;
      return false;
    }

    private static string RegionCode() {
      try {
        return RegionInfo.CurrentRegion.TwoLetterISORegionName;
      } catch (ArgumentException) {
        return "";
      }
    }

    internal static string DefaultCurrency() {
      try {
        string code = RegionInfo.CurrentRegion.ISOCurrencySymbol;
        return code.Length == 3 ? code.ToUpperInvariant() : "EUR";
      } catch (ArgumentException) {
        return "EUR";
      }
    }

    /// <summary>Whether a local time falls in the night (or weekend) tariff.</summary>
    public bool IsNight(DateTime local) {
      if (WeekendIsNight && (local.DayOfWeek == DayOfWeek.Saturday || local.DayOfWeek == DayOfWeek.Sunday))
        return true;
      int h = local.Hour;
      if (NightStart == NightEnd)
        return false;
      if (NightStart > NightEnd)
        return h >= NightStart || h < NightEnd;
      return h >= NightStart && h < NightEnd;
    }

    /// <summary>The final price per kWh for a raw exchange price in EUR/MWh.</summary>
    public double SpotFinal(double eurPerMWh) {
      return (eurPerMWh / 1000.0 + SpotExtra) * (1 + VatPercent / 100.0);
    }

    /// <summary>Short text for people, such as "Nord Pool EE + 0.05 €/kWh, VAT 24 %".</summary>
    public string Describe() {
      CultureInfo c = CultureInfo.InvariantCulture;
      switch (Mode) {
        case PriceMode.Fixed:
          return FixedPrice.ToString("0.####", c) + " " + CurrencySymbol + "/kWh";
        case PriceMode.DayNight:
          return "Day " + DayPrice.ToString("0.####", c) + ", night " + NightPrice.ToString("0.####", c) + " " +
            CurrencySymbol + "/kWh (night " + NightStart.ToString("00", c) + ":00-" + NightEnd.ToString("00", c) +
            ":00" + (WeekendIsNight ? ", weekends" : "") + ")";
        case PriceMode.Spot:
          string text = "Day-ahead price " + SpotArea;
          if (SpotExtra != 0)
            text += " + " + SpotExtra.ToString("0.#####", c) + " €/kWh";
          if (VatPercent != 0)
            text += ", VAT " + VatPercent.ToString("0.##", c) + " %";
          return text;
        default:
          return "No price";
      }
    }
  }

  /// <summary>A bidding zone with day-ahead prices.</summary>
  internal sealed class SpotArea {
    public SpotArea(string code, string name, string energyChartsCode, bool elering, double? vat, params string[] regions) {
      Code = code;
      Name = name;
      EnergyChartsCode = energyChartsCode;
      Elering = elering;
      VatPercent = vat;
      Regions = regions;
    }

    public string Code { get; }
    public string Name { get; }
    /// <summary>The bzn parameter of api.energy-charts.info.</summary>
    public string EnergyChartsCode { get; }
    /// <summary>True when Elering's dashboard API publishes this zone (EE, LV, LT, FI).</summary>
    public bool Elering { get; }
    /// <summary>The usual VAT on household electricity, percent, or null when not known well.</summary>
    public double? VatPercent { get; }
    /// <summary>Countries (ISO 3166 alpha-2) whose default zone this is.</summary>
    public string[] Regions { get; }
  }

  /// <summary>The supported bidding zones.</summary>
  internal static class SpotAreas {

    public static readonly SpotArea[] All = {
      new SpotArea("EE", "Estonia", "EE", true, 24, "EE"),
      new SpotArea("LV", "Latvia", "LV", true, 21, "LV"),
      new SpotArea("LT", "Lithuania", "LT", true, 21, "LT"),
      new SpotArea("FI", "Finland", "FI", true, 25.5, "FI"),
      new SpotArea("SE1", "Sweden 1 (Luleå)", "SE1", false, 25),
      new SpotArea("SE2", "Sweden 2 (Sundsvall)", "SE2", false, 25),
      new SpotArea("SE3", "Sweden 3 (Stockholm)", "SE3", false, 25, "SE"),
      new SpotArea("SE4", "Sweden 4 (Malmö)", "SE4", false, 25),
      new SpotArea("NO1", "Norway 1 (Oslo)", "NO1", false, 25, "NO"),
      new SpotArea("NO2", "Norway 2 (Kristiansand)", "NO2", false, 25),
      new SpotArea("NO3", "Norway 3 (Trondheim)", "NO3", false, 25),
      new SpotArea("NO4", "Norway 4 (Tromsø)", "NO4", false, null),
      new SpotArea("NO5", "Norway 5 (Bergen)", "NO5", false, 25),
      new SpotArea("DK1", "Denmark West", "DK1", false, 25, "DK"),
      new SpotArea("DK2", "Denmark East", "DK2", false, 25),
      new SpotArea("DE-LU", "Germany and Luxembourg", "DE-LU", false, 19, "DE", "LU"),
      new SpotArea("AT", "Austria", "AT", false, 20, "AT"),
      new SpotArea("NL", "Netherlands", "NL", false, 21, "NL"),
      new SpotArea("BE", "Belgium", "BE", false, null, "BE"),
      new SpotArea("FR", "France", "FR", false, null, "FR"),
      new SpotArea("PL", "Poland", "PL", false, 23, "PL"),
      new SpotArea("CZ", "Czechia", "CZ", false, 21, "CZ"),
      new SpotArea("SK", "Slovakia", "SK", false, 23, "SK"),
      new SpotArea("HU", "Hungary", "HU", false, null, "HU"),
      new SpotArea("SI", "Slovenia", "SI", false, null, "SI"),
      new SpotArea("HR", "Croatia", "HR", false, null, "HR"),
      new SpotArea("RO", "Romania", "RO", false, null, "RO"),
      new SpotArea("BG", "Bulgaria", "BG", false, null, "BG"),
      new SpotArea("GR", "Greece", "GR", false, null, "GR"),
      new SpotArea("CH", "Switzerland", "CH", false, null, "CH"),
      new SpotArea("ES", "Spain", "ES", false, null, "ES"),
      new SpotArea("PT", "Portugal", "PT", false, null, "PT"),
      new SpotArea("IT-North", "Italy North", "IT-North", false, null, "IT"),
      new SpotArea("IT-Centre-North", "Italy Centre-North", "IT-Centre-North", false, null),
      new SpotArea("IT-Centre-South", "Italy Centre-South", "IT-Centre-South", false, null),
      new SpotArea("IT-South", "Italy South", "IT-South", false, null),
      new SpotArea("IT-Sicily", "Italy Sicily", "IT-Sicily", false, null),
      new SpotArea("IT-Sardinia", "Italy Sardinia", "IT-Sardinia", false, null),
      new SpotArea("RS", "Serbia", "RS", false, null, "RS"),
    };

    private static readonly Dictionary<string, SpotArea> byCode = Build();

    private static Dictionary<string, SpotArea> Build() {
      Dictionary<string, SpotArea> map = new Dictionary<string, SpotArea>(StringComparer.OrdinalIgnoreCase);
      foreach (SpotArea area in All)
        map[area.Code] = area;
      return map;
    }

    public static SpotArea? Find(string? code) {
      if (string.IsNullOrWhiteSpace(code))
        return null;
      return byCode.TryGetValue(code!.Trim(), out SpotArea? area) ? area : null;
    }

    /// <summary>The zone of a country, Estonia when unknown.</summary>
    public static string DefaultArea(string region) {
      foreach (SpotArea area in All)
        foreach (string r in area.Regions)
          if (string.Equals(r, region, StringComparison.OrdinalIgnoreCase))
            return area.Code;
      return "EE";
    }

    public static double? DefaultVatPercent(string code) {
      return Find(code)?.VatPercent;
    }
  }

  /// <summary>Currency symbols for ISO codes.</summary>
  internal static class Currencies {

    private static readonly Dictionary<string, string> known = new Dictionary<string, string>(StringComparer.Ordinal) {
      { "EUR", "€" }, { "USD", "$" }, { "GBP", "£" }, { "SEK", "kr" }, { "NOK", "kr" }, { "DKK", "kr" },
      { "ISK", "kr" }, { "PLN", "zł" }, { "CZK", "Kč" }, { "HUF", "Ft" }, { "CHF", "CHF" }, { "JPY", "¥" },
      { "CNY", "¥" }, { "INR", "₹" }, { "RUB", "₽" }, { "UAH", "₴" }, { "TRY", "₺" }, { "RON", "lei" },
      { "BGN", "лв" }, { "RSD", "дин" }, { "CAD", "$" }, { "AUD", "$" }, { "NZD", "$" }, { "BRL", "R$" },
      { "KRW", "₩" }, { "ZAR", "R" }, { "MXN", "$" }
    };

    public static string Symbol(string code) {
      if (known.TryGetValue(code, out string? symbol))
        return symbol;
      return code;
    }
  }
}
