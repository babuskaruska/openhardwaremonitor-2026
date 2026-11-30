/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.History {

  /// <summary>Plain-word pieces for the sentences of the timeline, comparisons and anomalies.</summary>
  public static class HistoryText {

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    /// <summary>"3 Mar", or "3 Mar 2025" in another year than <paramref name="nowUtc"/>.</summary>
    public static string Day(DateTime utc, DateTime nowUtc) {
      DateTime local = utc.ToLocalTime();
      CultureInfo culture = DateCulture;
      return local.Year == nowUtc.ToLocalTime().Year ? local.ToString(Tr("d MMM"), culture) : local.ToString(Tr("d MMM yyyy"), culture);
    }

    /// <summary>Month names: English as always, else the language's own.</summary>
    internal static CultureInfo DateCulture {
      get {
        OpenHardwareMonitor.Localization.Catalog language = OpenHardwareMonitor.Localization.Translations.Current;
        return language.IsSource ? C : language.Culture;
      }
    }

    public static string BandName(LoadBand band) {
      switch (band) {
        case LoadBand.Idle: return Tr("idle");
        case LoadBand.Light: return Tr("light load");
        case LoadBand.Medium: return Tr("medium load");
        default: return Tr("heavy load");
      }
    }

    public static string BandTitle(LoadBand band) {
      switch (band) {
        case LoadBand.Idle: return TrC("load", "Idle");
        case LoadBand.Light: return TrC("load", "Light");
        case LoadBand.Medium: return TrC("load", "Medium");
        default: return TrC("load", "Heavy");
      }
    }

    /// <summary>The part in words: "The processor", "The graphics card".</summary>
    public static string PartName(string? part, string? name, bool capital) {
      string text;
      switch (part) {
        case "cpu": text = Tr("the processor"); break;
        case "gpu": text = Tr("the graphics card"); break;
        case "drive": text = string.IsNullOrEmpty(name) ? Tr("the drive") : name!; break;
        case "memory": text = Tr("the memory"); break;
        case "fan": text = string.IsNullOrEmpty(name) ? Tr("a fan") : name!; break;
        case "pc": text = Tr("the PC"); break;
        default: text = string.IsNullOrEmpty(name) ? Tr("this sensor") : name!; break;
      }
      return capital && text.Length > 0 ? char.ToUpperInvariant(text[0]) + text.Substring(1) : text;
    }

    /// <summary>A temperature: "64 °C" or "147 °F".</summary>
    public static string Temperature(double celsius, bool fahrenheit) {
      if (double.IsNaN(celsius))
        return "—";
      return fahrenheit ? (celsius * 1.8 + 32).ToString("0", C) + " °F" : celsius.ToString("0", C) + " °C";
    }

    /// <summary>A temperature difference without a sign: "6 °C" or "11 °F".</summary>
    public static string TemperatureChange(double celsius, bool fahrenheit) {
      double v = Math.Abs(fahrenheit ? celsius * 1.8 : celsius);
      return v.ToString(v < 10 ? "0.#" : "0", C) + (fahrenheit ? " °F" : " °C");
    }

    /// <summary>A reading in its unit.</summary>
    public static string Value(double value, SensorType type, bool fahrenheit) {
      if (double.IsNaN(value))
        return "—";
      switch (type) {
        case SensorType.Temperature: return Temperature(value, fahrenheit);
        case SensorType.Power: return value.ToString(value < 10 ? "0.#" : "0", C) + " W";
        case SensorType.Fan: return value.ToString("0", C) + " RPM";
        case SensorType.Load:
        case SensorType.Control:
        case SensorType.Level: return value.ToString("0", C) + " %";
        case SensorType.Clock: return value.ToString("0", C) + " MHz";
        case SensorType.Voltage: return value.ToString("0.000", C) + " V";
        default: return value.ToString("0.#", C);
      }
    }

    /// <summary>A signed change in the sensor's unit: "+6 °C", "−12 W".</summary>
    public static string Change(double change, SensorType type, bool fahrenheit) {
      if (double.IsNaN(change))
        return "—";
      string sign = change > 0 ? "+" : change < 0 ? "−" : "±";
      double v = Math.Abs(change);
      switch (type) {
        case SensorType.Temperature: return sign + TemperatureChange(change, fahrenheit);
        case SensorType.Power: return sign + v.ToString(v < 10 ? "0.#" : "0", C) + " W";
        case SensorType.Fan: return sign + v.ToString("0", C) + " RPM";
        case SensorType.Load:
        case SensorType.Control:
        case SensorType.Level: return sign + v.ToString("0", C) + " %";
        default: return sign + v.ToString("0.#", C);
      }
    }

    public static string Minutes(double minutes) {
      if (minutes < 120)
        return minutes.ToString("0", C) + " min";
      return (minutes / 60).ToString(minutes < 600 ? "0.#" : "0", C) + " h";
    }

    public static string Days(int days) {
      return TrN(days, "{0} day", "{0} days");
    }

    public static string Confidence(HistoryConfidence confidence) {
      switch (confidence) {
        case HistoryConfidence.High: return Tr("High confidence");
        case HistoryConfidence.Medium: return Tr("Medium confidence");
        case HistoryConfidence.Low: return Tr("Low confidence");
        default: return Tr("Not enough data");
      }
    }

    /// <summary>"since the driver update" words for a change event kind.</summary>
    public static string ChangeName(TimelineEventKind kind) {
      switch (kind) {
        case TimelineEventKind.BiosUpdated: return Tr("the BIOS update");
        case TimelineEventKind.MicrocodeChanged: return Tr("the microcode change");
        case TimelineEventKind.DriverUpdated: return Tr("the driver update");
        case TimelineEventKind.MemoryChanged: return Tr("the memory change");
        case TimelineEventKind.WindowsUpdated: return Tr("the Windows update");
        case TimelineEventKind.PawnIoChanged: return Tr("the PawnIO update");
        case TimelineEventKind.PartAdded: return Tr("the new part");
        case TimelineEventKind.CoolingBaseline: return Tr("the cleaning");
        case TimelineEventKind.Maintenance: return Tr("the maintenance");
        default: return Tr("the change");
      }
    }

    /// <summary>One line of a band comparison: "Medium load: 64 °C (6 days, 7 h) → 70 °C (5 days, 6.3 h)".</summary>
    public static string BandEvidence(LoadBand band, LoadBandStatistics before, LoadBandStatistics after,
      SensorType type, bool fahrenheit, string beforeWord, string afterWord) {
      return BandTitle(band) + ": " + Value(before.Median, type, fahrenheit) + " " + beforeWord + " (" +
        Days(before.Days) + ", " + Minutes(before.Minutes) + "), " + Value(after.Median, type, fahrenheit) +
        " " + afterWord + " (" + Days(after.Days) + ", " + Minutes(after.Minutes) + ")";
    }

    /// <summary>The sentence of an anomaly: "The graphics card ran 7 °C warmer than usual at light load in the last day."</summary>
    public static string Anomaly(TemperatureAnomaly a, bool fahrenheit) {
      string who = PartName(a.Part, a.Name, true);
      if (a.Part == "cpu" || a.Part == "gpu") {
        if (a.Name.IndexOf("hot", StringComparison.OrdinalIgnoreCase) >= 0)
          who = TrF("{0} (hot spot)", who);
      }
      return TrF("{0} ran {1} warmer than usual at {2} in the last day: {3} against a usual {4} over {5}.", who,
        TemperatureChange(a.Change, fahrenheit), BandName(a.Band), Temperature(a.Recent, fahrenheit),
        Temperature(a.Usual, fahrenheit), Days(a.UsualDays));
    }

    /// <summary>A comparison band cell in words for screen readers and exports.</summary>
    public static string Comparison(PastComparison comparison, bool fahrenheit) {
      if (!comparison.HasResult)
        return TrN(comparison.DaysAgo, "Not enough readings at the same load {0} days ago yet.",
          "Not enough readings at the same load {0} days ago yet.");
      BandComparison? best = null;
      foreach (BandComparison b in comparison.Bands)
        if (b.Confidence != HistoryConfidence.NotEnoughData &&
          (best == null || b.Now!.Minutes + b.Past!.Minutes > best.Now!.Minutes + best.Past!.Minutes))
          best = b;
      BandComparison chosen = best!;
      string when = comparison.DaysAgo == 7 ? Tr("a week ago") : comparison.DaysAgo == 30 ? Tr("a month ago")
        : comparison.DaysAgo == 365 ? Tr("a year ago") : TrN(comparison.DaysAgo, "{0} days ago", "{0} days ago");
      return TrF("At {0}: {1} now against {2} {3} ({4}).", BandName(chosen.Band),
        Value(chosen.Now!.Median, comparison.SensorType, fahrenheit),
        Value(chosen.Past!.Median, comparison.SensorType, fahrenheit), when,
        Change(chosen.Change, comparison.SensorType, fahrenheit));
    }
  }
}
