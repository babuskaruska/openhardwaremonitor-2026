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
using System.IO;
using System.Text;
using System.Text.Json;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.Hardware.Energy {

  /// <summary>
  /// The energy report as JSON (GET /api/v1/energy and the diagnostics
  /// export) and as Markdown (Export for AI). Watts and kWh are plain
  /// numbers; times are UTC in ISO 8601; costs are in the report's currency.
  /// </summary>
  public static class EnergyFormat {

    public static byte[] ToUtf8Bytes(EnergyReport report) {
      using IDisposable english = Translations.Scope(Catalog.English);
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true })) {
        Write(w, report, true);
        w.Flush();
        return stream.ToArray();
      }
    }

    /// <summary>Writes the report as one JSON object; <paramref name="full"/> adds the hour, day, month and price lists.</summary>
    public static void Write(Utf8JsonWriter w, EnergyReport r, bool full) {
      using IDisposable english = Translations.Scope(Catalog.English);
      w.WriteStartObject();
      w.WriteString("generated", Utc(r.GeneratedUtc));
      w.WriteString("currency", r.CurrencyCode);
      w.WriteString("currencySymbol", r.CurrencySymbol);
      w.WriteString("priceMode", Key(r.PriceMode));
      w.WriteString("price", r.PriceDescription);
      if (r.SpotArea != null)
        w.WriteString("spotArea", r.SpotArea);
      if (r.TrackingSinceUtc.HasValue)
        w.WriteString("trackingSince", Utc(r.TrackingSinceUtc.Value));
      w.WriteBoolean("cpuPowerEstimated", r.CpuPowerEstimated);
      w.WriteNumber("calibration", Math.Round(r.CalibrationFactor, 4));

      if (r.Now != null) {
        PowerReading n = r.Now;
        w.WriteStartObject("now");
        w.WriteString("time", Utc(n.TimeUtc));
        w.WriteNumber("wallWatts", Math.Round(n.WallWatts, 1));
        w.WriteString("source", SourceKey(n.Source));
        Number(w, "pricePerKWh", n.PricePerKWh, 5);
        Number(w, "costPerHour", n.CostPerHour, 5);
        w.WriteStartArray("parts");
        foreach (PowerPart p in n.Parts) {
          w.WriteStartObject();
          w.WriteString("id", p.Id);
          w.WriteString("label", p.Label);
          w.WriteNumber("watts", Math.Round(p.Watts, 1));
          w.WriteBoolean("estimated", p.Estimated);
          w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
      } else {
        w.WriteNull("now");
      }

      w.WriteStartObject("periods");
      Period(w, "today", r.Today);
      Period(w, "yesterday", r.Yesterday);
      Period(w, "last7Days", r.Last7Days);
      Period(w, "thisMonth", r.ThisMonth);
      Period(w, "lastMonth", r.LastMonth);
      Period(w, "thisYear", r.ThisYear);
      Period(w, "allTime", r.AllTime);
      w.WriteEndObject();
      Number(w, "monthProjectionKWh", r.MonthProjectionKWh, 3);
      Number(w, "monthProjectionCost", r.MonthProjectionCost, 2);
      Number(w, "typicalIdleWatts", r.TypicalIdleWatts, 1);
      Number(w, "typicalHeavyWatts", r.TypicalHeavyWatts, 1);
      Number(w, "idleAllMonthCost", r.IdleAllMonthCost, 2);
      Number(w, "heavyHourCost", r.HeavyHourCost, 4);
      Number(w, "averagePricePerKWh", r.AveragePricePerKWh, 5);
      Window(w, "cheapestToday", r.CheapestToday);
      Window(w, "cheapestTomorrow", r.CheapestTomorrow);
      if (r.PriceProblem != null)
        w.WriteString("priceProblem", r.PriceProblem);
      if (r.PricesUpdatedUtc.HasValue)
        w.WriteString("pricesUpdated", Utc(r.PricesUpdatedUtc.Value));
      Co2(w, r.Co2, full);

      if (full) {
        PeriodList(w, "hours", r.Hours);
        PeriodList(w, "days", r.Days);
        PeriodList(w, "months", r.Months);
        w.WriteStartArray("prices");
        foreach (PricePoint p in r.Prices) {
          w.WriteStartObject();
          w.WriteString("start", Utc(p.StartUtc));
          w.WriteNumber("minutes", Math.Round(p.Length.TotalMinutes));
          w.WriteNumber("pricePerKWh", Math.Round(p.PricePerKWh, 5));
          w.WriteEndObject();
        }
        w.WriteEndArray();
      }
      w.WriteEndObject();
    }

    /// <summary>
    /// "co2": the CO₂ estimate in grams of CO₂-equivalent, with its basis
    /// (country, intensity, source, year), or null when turned off.
    /// </summary>
    private static void Co2(Utf8JsonWriter w, Co2Report? c, bool full) {
      if (c == null) {
        w.WriteNull("co2");
        return;
      }
      w.WriteStartObject("co2");
      w.WriteBoolean("estimate", true);
      w.WriteString("unit", "gCO2e");
      w.WriteString("mode", c.Mode == Co2Mode.Hourly ? "hourly" : "average");
      w.WriteString("country", c.Country);
      w.WriteNumber("averageGramsPerKWh", Math.Round(c.AverageGramsPerKWh, 1));
      w.WriteNumber("averageYear", c.AverageYear);
      w.WriteString("averageSource", c.AverageSource);
      if (c.HourlySource != null)
        w.WriteString("hourlySource", c.HourlySource);
      w.WriteNumber("hourlyShareThisMonth", Math.Round(c.HourlyShareThisMonth, 3));
      w.WriteNumber("currentGramsPerKWh", Math.Round(c.CurrentGramsPerKWh, 1));
      w.WriteBoolean("currentIsHourly", c.CurrentIsHourly);
      Number(w, "gramsPerHourNow", c.GramsPerHourNow, 1);
      Number(w, "gramsPerHourOfUse", c.GramsPerHourOfUse, 1);
      w.WriteStartObject("periods");
      w.WriteNumber("today", Math.Round(c.Today, 1));
      w.WriteNumber("yesterday", Math.Round(c.Yesterday, 1));
      w.WriteNumber("last7Days", Math.Round(c.Last7Days, 1));
      w.WriteNumber("thisMonth", Math.Round(c.ThisMonth, 1));
      w.WriteNumber("lastMonth", Math.Round(c.LastMonth, 1));
      w.WriteNumber("thisYear", Math.Round(c.ThisYear, 1));
      w.WriteNumber("allTime", Math.Round(c.AllTime, 1));
      w.WriteEndObject();
      Number(w, "monthProjection", c.MonthProjection, 0);
      w.WriteNumber("carKmThisMonth", Math.Round(Co2Report.CarKilometres(c.ThisMonth), 1));
      w.WriteNumber("carGramsPerKm", Math.Round(Co2Format.CarGramsPerKm, 1));
      w.WriteString("carSource", Co2Format.CarSource);
      if (c.Problem != null)
        w.WriteString("problem", c.Problem);
      if (c.HourlyUpdatedUtc.HasValue)
        w.WriteString("hourlyUpdated", Utc(c.HourlyUpdatedUtc.Value));
      if (full) {
        w.WriteStartArray("months");
        foreach (KeyValuePair<string, double> m in c.Months) {
          w.WriteStartObject();
          w.WriteString("month", m.Key);
          w.WriteNumber("grams", Math.Round(m.Value, 1));
          w.WriteEndObject();
        }
        w.WriteEndArray();
      }
      w.WriteEndObject();
    }

    private static void PeriodList(Utf8JsonWriter w, string name, IReadOnlyList<EnergyPeriod> periods) {
      w.WriteStartArray(name);
      foreach (EnergyPeriod p in periods)
        PeriodBody(w, p, false);
      w.WriteEndArray();
    }

    private static void Period(Utf8JsonWriter w, string name, EnergyPeriod? p) {
      if (p == null) {
        w.WriteNull(name);
        return;
      }
      w.WritePropertyName(name);
      PeriodBody(w, p, true);
    }

    private static void PeriodBody(Utf8JsonWriter w, EnergyPeriod p, bool parts) {
      w.WriteStartObject();
      w.WriteString("start", Utc(p.StartUtc));
      w.WriteString("end", Utc(p.EndUtc));
      w.WriteNumber("kWh", Math.Round(p.KWh, 4));
      Number(w, "cost", p.Cost, 4);
      w.WriteNumber("coveredHours", Math.Round(p.CoveredHours, 3));
      w.WriteNumber("averageWatts", Math.Round(p.AverageWatts, 1));
      w.WriteNumber("peakWatts", Math.Round(p.PeakWatts, 1));
      if (parts && p.KWh > 0) {
        w.WriteStartObject("kWhByPart");
        foreach (KeyValuePair<string, double> part in p.KWhByPart)
          w.WriteNumber(part.Key, Math.Round(part.Value, 4));
        w.WriteEndObject();
      }
      w.WriteEndObject();
    }

    private static void Window(Utf8JsonWriter w, string name, CheapWindow? c) {
      if (c == null) {
        w.WriteNull(name);
        return;
      }
      w.WriteStartObject(name);
      w.WriteString("start", Utc(c.StartUtc));
      w.WriteNumber("hours", Math.Round(c.Length.TotalHours, 2));
      w.WriteNumber("averagePricePerKWh", Math.Round(c.AveragePricePerKWh, 5));
      w.WriteEndObject();
    }

    private static void Number(Utf8JsonWriter w, string name, double? value, int digits) {
      if (value.HasValue && double.IsFinite(value.Value))
        w.WriteNumber(name, Math.Round(value.Value, digits));
      else
        w.WriteNull(name);
    }

    public static string Key(PriceMode mode) {
      switch (mode) {
        case PriceMode.Fixed: return "fixed";
        case PriceMode.DayNight: return "dayNight";
        case PriceMode.Spot: return "spot";
        default: return "none";
      }
    }

    public static string SourceKey(PowerSource source) {
      switch (source) {
        case PowerSource.Calibrated: return "calibrated";
        case PowerSource.MeasuredPsu: return "measuredPsu";
        default: return "estimated";
      }
    }

    private static string Utc(DateTime value) {
      return DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",
        CultureInfo.InvariantCulture);
    }

    /// <summary>A short Markdown section for Export for AI and bug reports.</summary>
    public static string ToMarkdown(EnergyReport r) {
      using IDisposable english = Translations.Scope(Catalog.English);
      // Export for AI stays English whatever the interface language.
      using (OpenHardwareMonitor.Localization.Translations.Scope(OpenHardwareMonitor.Localization.Catalog.English))
        return Markdown(r);
    }

    private static string Markdown(EnergyReport r) {
      CultureInfo c = CultureInfo.InvariantCulture;
      StringBuilder md = new StringBuilder();
      md.Append("## Energy\n\n");
      if (r.Now != null) {
        PowerReading n = r.Now;
        md.Append("- Power from the wall now: ").Append(n.WallWatts.ToString("0", c)).Append(" W (")
          .Append(SourceText(n.Source));
        if (r.CpuPowerEstimated)
          md.Append("; processor power estimated from its load");
        md.Append(")\n");
        md.Append("- Parts: ");
        for (int i = 0; i < n.Parts.Count; i++) {
          PowerPart p = n.Parts[i];
          if (i > 0)
            md.Append(", ");
          md.Append(p.Label).Append(' ').Append(p.Watts.ToString("0", c)).Append(" W");
          if (p.Estimated)
            md.Append(" (est.)");
        }
        md.Append('\n');
      } else {
        md.Append("- No power reading.\n");
      }
      md.Append("- Price: ").Append(r.PriceDescription).Append('\n');
      if (r.PriceProblem != null)
        md.Append("- Price problem: ").Append(r.PriceProblem).Append('\n');
      Line(md, "Today", r.Today, r.CurrencySymbol);
      Line(md, "Yesterday", r.Yesterday, r.CurrencySymbol);
      Line(md, "This month", r.ThisMonth, r.CurrencySymbol);
      Line(md, "Last month", r.LastMonth, r.CurrencySymbol);
      if (r.TypicalIdleWatts.HasValue)
        md.Append("- Typical at rest: ").Append(r.TypicalIdleWatts.Value.ToString("0", c)).Append(" W\n");
      if (r.TypicalHeavyWatts.HasValue)
        md.Append("- Typical under heavy load: ").Append(r.TypicalHeavyWatts.Value.ToString("0", c)).Append(" W\n");
      if (r.Co2 is Co2Report co2) {
        md.Append("- CO₂ (estimate): today ").Append(Co2Format.Mass(co2.Today)).Append(", this month ")
          .Append(Co2Format.Mass(co2.ThisMonth)).Append(" (like driving ")
          .Append(Co2Format.Kilometres(Co2Report.CarKilometres(co2.ThisMonth))).Append(" in a typical car)");
        if (co2.GramsPerHourOfUse is double perHour)
          md.Append(", about ").Append(Co2Format.Mass(perHour)).Append(" per hour of use");
        md.Append(". Basis: ").Append(Co2Format.Basis(co2)).Append('\n');
      }
      if (Math.Abs(r.CalibrationFactor - 1) > 1e-6)
        md.Append("- Calibrated with a wall meter: factor ").Append(r.CalibrationFactor.ToString("0.###", c))
          .Append('\n');
      md.Append('\n');
      return md.ToString();
    }

    private static void Line(StringBuilder md, string name, EnergyPeriod? p, string currency) {
      if (p == null || p.CoveredHours <= 0)
        return;
      CultureInfo c = CultureInfo.InvariantCulture;
      md.Append("- ").Append(name).Append(": ").Append(p.KWh.ToString("0.###", c)).Append(" kWh over ")
        .Append(p.CoveredHours.ToString("0.#", c)).Append(" h, average ").Append(p.AverageWatts.ToString("0", c))
        .Append(" W, peak ").Append(p.PeakWatts.ToString("0", c)).Append(" W");
      if (p.Cost.HasValue)
        md.Append(", cost ").Append(p.Cost.Value.ToString("0.00", c)).Append(' ').Append(currency);
      md.Append('\n');
    }

    private static string SourceText(PowerSource source) {
      switch (source) {
        case PowerSource.Calibrated: return "estimate calibrated with a wall meter";
        case PowerSource.MeasuredPsu: return "measured by the power supply";
        default: return "estimate from the sensors";
      }
    }
  }
}
