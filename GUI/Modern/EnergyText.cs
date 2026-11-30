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
using OpenHardwareMonitor.Hardware.Energy;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>A money amount split for drawing: the symbol before, the number, the unit after.</summary>
  internal readonly struct MoneyParts {

    public MoneyParts(string prefix, string number, string suffix) {
      Prefix = prefix;
      Number = number;
      Suffix = suffix;
    }

    /// <summary>"€" or "$" before the number, or empty.</summary>
    public string Prefix { get; }
    public string Number { get; }
    /// <summary>"c", "kr" or "öre" after the number, or empty.</summary>
    public string Suffix { get; }

    public override string ToString() {
      return Prefix + Number + (Suffix.Length > 0 ? EnergyText.Space + Suffix : "");
    }
  }

  /// <summary>One segment of the breakdown bar: a part, or several small ones merged.</summary>
  internal readonly struct BreakdownSegment {

    public BreakdownSegment(string group, string label, double watts, bool estimated, int shade) {
      Group = group;
      Label = label;
      Watts = watts;
      Estimated = estimated;
      Shade = shade;
    }

    /// <summary>"cpu", "gpu", "rest", "monitor" or "psu-loss": decides the colour.</summary>
    public string Group { get; }
    public string Label { get; }
    public double Watts { get; }
    public bool Estimated { get; }
    /// <summary>0 for the first part of a group, 1 for the second (a second graphics card).</summary>
    public int Shade { get; }
  }

  /// <summary>
  /// Words and numbers for the Energy page and the overview's power readout.
  ///
  /// The rules, so every figure reads the same way:
  /// power in whole watts (one decimal below 10 W); energy in Wh below
  /// 1 kWh and in kWh above; money below one unit of the currency in its
  /// minor unit ("4.4 c"), from one unit on with the symbol ("€4.90"), and
  /// whole units from 100 ("€142"); prices per kWh always in the minor
  /// unit when the currency has one ("18.1 c/kWh"); times on the 24-hour
  /// clock in local time ("02:00–05:00"). Numbers follow the user's
  /// culture, so an Estonian Windows shows "4,4 c".
  ///
  /// Pure functions without WinForms, so the tests can link this file.
  /// </summary>
  internal static class EnergyText {

    public const string Minus = "−";
    /// <summary>Between a number and its unit, so a sentence never wraps "122" from "W".</summary>
    public const string Space = "\u00A0";
    public const string Dash = "–";

    /// <summary>The order the parts stack in the bar and the chart, bottom (left) first.</summary>
    public static readonly string[] Groups = { "cpu", "gpu", "rest", "monitor", "psu-loss" };

    private static CultureInfo C(CultureInfo? culture) {
      return culture ?? CultureInfo.CurrentCulture;
    }

    // ---- power and energy -------------------------------------------------------------

    /// <summary>The number of a power reading: "243", "7.5".</summary>
    public static string WattsNumber(double watts, CultureInfo? culture = null) {
      if (double.IsNaN(watts) || double.IsInfinity(watts))
        return Dash;
      // A wall reading is never negative; a sensor glitch shows as zero.
      double a = Math.Max(0, watts);
      return a < 9.95 ? a.ToString("0.0", C(culture)) : a.ToString("N0", C(culture));
    }

    /// <summary>"243 W".</summary>
    public static string Watts(double watts, CultureInfo? culture = null) {
      return WattsNumber(watts, culture) + Space + "W";
    }

    /// <summary>Energy as number and unit: Wh below 1 kWh, kWh from there.</summary>
    public static (string Number, string Unit) EnergyParts(double kWh, CultureInfo? culture = null) {
      if (double.IsNaN(kWh) || double.IsInfinity(kWh))
        return (Dash, "kWh");
      CultureInfo c = C(culture);
      double a = Math.Abs(kWh);
      string sign = kWh < 0 ? Minus : "";
      double wh = a * 1000;
      if (Math.Round(wh, wh < 9.95 ? 1 : 0) < 1000) {
        if (wh < 0.05)
          return ("0", "Wh");
        return (sign + (wh < 9.95 ? wh.ToString("0.0", c) : wh.ToString("0", c)), "Wh");
      }
      string number = a < 9.995 ? a.ToString("0.00", c)
        : a < 99.95 ? a.ToString("0.0", c)
        : a.ToString("N0", c);
      return (sign + number, "kWh");
    }

    /// <summary>"240 Wh", "1.24 kWh".</summary>
    public static string Energy(double kWh, CultureInfo? culture = null) {
      (string number, string unit) = EnergyParts(kWh, culture);
      return number + Space + unit;
    }

    // ---- money --------------------------------------------------------------------------

    /// <summary>The name of a currency's hundredth, for small amounts and prices; null when it has none in common use.</summary>
    public static string? MinorUnit(string? code) {
      switch ((code ?? "").ToUpperInvariant()) {
        case "EUR": return "c";
        case "USD":
        case "CAD":
        case "AUD":
        case "NZD": return "¢";
        case "GBP": return "p";
        case "SEK": return "öre";
        case "NOK":
        case "DKK": return "øre";
        case "CHF": return "Rp.";
        case "PLN": return "gr";
        default: return null;
      }
    }

    /// <summary>"€", "$" and "£" go before the number; "kr" and "zł" after it.</summary>
    private static bool SymbolFirst(string symbol) {
      return symbol.Length == 1 && !char.IsLetter(symbol[0]);
    }

    /// <summary>An amount of money, split for drawing.</summary>
    public static MoneyParts MoneyParts(double amount, string symbol, string? code, CultureInfo? culture = null) {
      CultureInfo c = C(culture);
      if (double.IsNaN(amount) || double.IsInfinity(amount))
        return new MoneyParts("", Dash, "");
      string sign = amount < 0 ? Minus : "";
      double a = Math.Abs(amount);
      string? minor = MinorUnit(code);
      if (minor != null && Math.Round(a * 100, a * 100 < 9.95 ? 1 : 0) < 100) {
        double cents = a * 100;
        if (cents < 0.05)
          return new MoneyParts("", cents == 0 ? "0" : "< " + 0.1.ToString("0.0", c), minor);
        string number = cents < 9.95 ? cents.ToString("0.0", c) : cents.ToString("0", c);
        return new MoneyParts("", sign + number, minor);
      }
      string major = Math.Round(a, 2) < 100 ? a.ToString("N2", c) : a.ToString("N0", c);
      return SymbolFirst(symbol)
        ? new MoneyParts(sign + symbol, major, "")
        : new MoneyParts("", sign + major, symbol);
    }

    /// <summary>"4.4 c", "€4.90", "€142", "12.40 kr".</summary>
    public static string Money(double amount, string symbol, string? code, CultureInfo? culture = null) {
      return MoneyParts(amount, symbol, code, culture).ToString();
    }

    /// <summary>A price per kWh, split: "18.1" and "c/kWh", or "€" "1.234" "/kWh".</summary>
    public static MoneyParts PriceParts(double pricePerKWh, string symbol, string? code, CultureInfo? culture = null) {
      CultureInfo c = C(culture);
      if (double.IsNaN(pricePerKWh) || double.IsInfinity(pricePerKWh))
        return new MoneyParts("", Dash, "/kWh");
      string sign = pricePerKWh < 0 ? Minus : "";
      double a = Math.Abs(pricePerKWh);
      string? minor = MinorUnit(code);
      if (minor != null) {
        double cents = a * 100;
        string number = Math.Round(cents, 1) < 100 ? cents.ToString("0.0", c) : cents.ToString("N0", c);
        if (number == 0.0.ToString("0.0", c))
          sign = "";
        return new MoneyParts("", sign + number, minor + "/kWh");
      }
      string major = a.ToString(a < 10 ? "0.000" : "N2", c);
      return SymbolFirst(symbol)
        ? new MoneyParts(sign + symbol, major, "/kWh")
        : new MoneyParts("", sign + major, symbol + "/kWh");
    }

    /// <summary>"18.1 c/kWh".</summary>
    public static string Price(double pricePerKWh, string symbol, string? code, CultureInfo? culture = null) {
      MoneyParts p = PriceParts(pricePerKWh, symbol, code, culture);
      return p.Prefix + p.Number + (p.Suffix.StartsWith("/", StringComparison.Ordinal) ? p.Suffix : Space + p.Suffix);
    }

    /// <summary>The unit of the price axis: "c/kWh", or "€/kWh".</summary>
    public static string PriceUnit(string symbol, string? code) {
      string? minor = MinorUnit(code);
      return (minor ?? symbol) + "/kWh";
    }

    /// <summary>A price in the axis unit, as a number: 0.181 € becomes 18.1 when the axis is in cents.</summary>
    public static double PriceInAxisUnit(double pricePerKWh, string? code) {
      return MinorUnit(code) != null ? pricePerKWh * 100 : pricePerKWh;
    }

    // ---- time -------------------------------------------------------------------------------

    private static DateTime Local(DateTime utc, TimeZoneInfo? zone) {
      DateTime u = utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime()
        : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
      return TimeZoneInfo.ConvertTimeFromUtc(u, zone ?? TimeZoneInfo.Local);
    }

    /// <summary>"02:00" in local time.</summary>
    public static string Time(DateTime utc, TimeZoneInfo? zone = null) {
      return Local(utc, zone).ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>"02:00–05:00"; an end at midnight reads 24:00.</summary>
    public static string Span(DateTime startUtc, TimeSpan length, TimeZoneInfo? zone = null) {
      DateTime start = Local(startUtc, zone);
      DateTime end = Local(startUtc + length, zone);
      string endText = end.TimeOfDay == TimeSpan.Zero && end.Date > start.Date && length.TotalHours <= 24
        ? "24:00" : end.ToString("HH:mm", CultureInfo.InvariantCulture);
      return start.ToString("HH:mm", CultureInfo.InvariantCulture) + "–" + endText;
    }

    /// <summary>"3 Nov 2026".</summary>
    public static string Date(DateTime local) {
      return local.ToString(Tr("d MMM yyyy"), DateCulture);
    }

    /// <summary>Month and weekday names: English as before, or the language's own.</summary>
    internal static CultureInfo DateCulture =>
      OpenHardwareMonitor.Localization.Translations.Current.IsSource ? CultureInfo.InvariantCulture
        : OpenHardwareMonitor.Localization.Translations.Culture;

    /// <summary>"Today", "Yesterday", "Tomorrow", or "Mon 3 Nov", for a local date.</summary>
    public static string Day(DateTime localDate, DateTime localToday) {
      int days = (int)Math.Round((localDate.Date - localToday.Date).TotalDays);
      switch (days) {
        case 0: return Tr("Today");
        case -1: return Tr("Yesterday");
        case 1: return Tr("Tomorrow");
        default: return localDate.ToString("ddd d MMM", DateCulture);
      }
    }

    // ---- captions ---------------------------------------------------------------------------

    private static readonly System.Collections.Generic.HashSet<string> Units = new System.Collections.Generic.HashSet<string>(
      StringComparer.Ordinal) { "W", "Wh", "kWh", "MWh", "c", "¢", "p", "öre", "øre", "kr", "Rp.", "gr", "%" };

    /// <summary>
    /// Caption type is set in capitals, but units keep their case: "LAST 48 HOURS · 3.71 kWh · 98 c",
    /// so 98 cents never reads as 98 °C.
    /// </summary>
    public static string Caption(string text, CultureInfo? culture = null) {
      CultureInfo c = C(culture);
      // Words are split at any space, the no-break one between a number and its unit included.
      return System.Text.RegularExpressions.Regex.Replace(text, @"\S+", m => {
        string bare = m.Value.TrimEnd(',', '.', ';', ':', ')');
        return Units.Contains(bare) || bare.EndsWith("/kWh", StringComparison.Ordinal) ? m.Value : m.Value.ToUpper(c);
      });
    }

    // ---- input ------------------------------------------------------------------------------

    /// <summary>
    /// Reads a number typed with a comma or a point as the decimal mark
    /// ("0,18", "0.18", " 18 "), as people in Estonia and elsewhere type it.
    /// Spaces and a single thousands mark beside a decimal mark are allowed.
    /// </summary>
    public static bool TryParseDecimal(string? text, out double value) {
      value = 0;
      if (string.IsNullOrWhiteSpace(text))
        return false;
      string t = text!.Trim().Replace(" ", "").Replace("\u00A0", "").Replace("\u202F", "").Replace("'", "")
        .Replace("−", "-");
      int comma = t.LastIndexOf(','), point = t.LastIndexOf('.');
      if (comma >= 0 && point >= 0) {
        // Both: the later one is the decimal mark, the other groups thousands.
        if (comma > point)
          t = t.Replace(".", "").Replace(',', '.');
        else
          t = t.Replace(",", "");
      } else if (comma >= 0) {
        if (t.IndexOf(',') != comma)
          return false;
        t = t.Replace(',', '.');
      }
      if (!double.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
        CultureInfo.InvariantCulture, out value))
        return false;
      return !double.IsNaN(value) && !double.IsInfinity(value);
    }

    /// <summary>How a setting stores a number: invariant, no exponent, no trailing zeros.</summary>
    public static string Invariant(double value) {
      return value.ToString("0.######", CultureInfo.InvariantCulture);
    }

    /// <summary>A stored setting back into the field, in the user's culture ("0,18" on an Estonian Windows).</summary>
    public static string ForField(string? stored, CultureInfo? culture = null) {
      if (string.IsNullOrWhiteSpace(stored) ||
        !double.TryParse(stored, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
        return "";
      return value.ToString("0.######", C(culture));
    }

    // ---- the report, in words -----------------------------------------------------------

    public static string Source(PowerSource source) {
      switch (source) {
        case PowerSource.Calibrated: return Tr("Calibrated");
        case PowerSource.MeasuredPsu: return Tr("Measured by PSU");
        default: return Tr("Estimated");
      }
    }

    /// <summary>The colour group of a part id: "cpu", "gpu", "rest", "monitor" or "psu-loss".</summary>
    public static string Group(string? partId) {
      string id = partId ?? "";
      if (id == "cpu")
        return "cpu";
      if (id == "gpu" || id.StartsWith("gpu/", StringComparison.Ordinal))
        return "gpu";
      if (id == "psu-loss")
        return "psu-loss";
      if (id == "monitor")
        return "monitor";
      return "rest";
    }

    public static string GroupLabel(string group) {
      switch (group) {
        case "cpu": return Tr("Processor");
        case "gpu": return Tr("Graphics");
        case "monitor": return Tr("Monitor");
        case "psu-loss": return Tr("Power supply losses");
        default: return Tr("Rest of PC");
      }
    }

    public static int GroupIndex(string group) {
      int index = Array.IndexOf(Groups, group);
      return index < 0 ? 2 : index;
    }

    /// <summary>
    /// The parts of a reading for the breakdown bar, in stacking order: the
    /// processor, each graphics card, the rest of the PC merged into one
    /// segment, the monitor and the power supply's losses. Parts under
    /// 0.05 W are left out.
    /// </summary>
    public static List<BreakdownSegment> Breakdown(IReadOnlyList<PowerPart>? parts) {
      List<BreakdownSegment> segments = new List<BreakdownSegment>();
      if (parts == null)
        return segments;
      double rest = 0;
      bool restEstimated = false, anyRest = false;
      int gpus = 0;
      List<BreakdownSegment> cpu = new List<BreakdownSegment>(), gpu = new List<BreakdownSegment>(),
        tail = new List<BreakdownSegment>();
      foreach (PowerPart part in parts) {
        if (part == null || double.IsNaN(part.Watts) || part.Watts < 0.05)
          continue;
        string group = Group(part.Id);
        switch (group) {
          case "cpu":
            cpu.Add(new BreakdownSegment(group, part.Label, part.Watts, part.Estimated, cpu.Count));
            break;
          case "gpu":
            gpu.Add(new BreakdownSegment(group, part.Label, part.Watts, part.Estimated, gpus++ % 2));
            break;
          case "rest":
            rest += part.Watts;
            restEstimated |= part.Estimated;
            anyRest = true;
            break;
          default:
            tail.Add(new BreakdownSegment(group, Tr(part.Label), part.Watts, part.Estimated, 0)); // "Power supply losses", "Monitor" (display-keys.txt)
            break;
        }
      }
      segments.AddRange(cpu);
      segments.AddRange(gpu);
      if (anyRest)
        segments.Add(new BreakdownSegment("rest", GroupLabel("rest"), rest, restEstimated, 0));
      tail.Sort((a, b) => GroupIndex(a.Group).CompareTo(GroupIndex(b.Group)));
      segments.AddRange(tail);
      return segments;
    }

    /// <summary>kWh per colour group of a period, in <see cref="Groups"/> order; parts the engine names otherwise count as rest.</summary>
    public static void ByGroup(EnergyPeriod period, double[] into) {
      Array.Clear(into);
      if (period.KWhByPart == null || period.KWhByPart.Count == 0) {
        into[GroupIndex("rest")] = Math.Max(0, period.KWh);
        return;
      }
      double sum = 0;
      foreach (KeyValuePair<string, double> part in period.KWhByPart) {
        if (double.IsNaN(part.Value) || part.Value <= 0)
          continue;
        into[GroupIndex(Group(part.Key))] += part.Value;
        sum += part.Value;
      }
      // The parts should add up to the total; whatever is missing is the rest.
      if (period.KWh > sum + 1e-9)
        into[GroupIndex("rest")] += period.KWh - sum;
    }

    /// <summary>The average price behind the report's monthly figures, per kWh; null without a price.</summary>
    public static double? AveragePrice(EnergyReport report) {
      if (report.AveragePricePerKWh is double average && double.IsFinite(average))
        return average;
      if (report.IdleAllMonthCost is double idleCost && report.TypicalIdleWatts is double idle && idle > 0.5)
        return idleCost / (idle * 24 * 30 / 1000);
      if (report.HeavyHourCost is double heavyCost && report.TypicalHeavyWatts is double heavy && heavy > 0.5)
        return heavyCost / (heavy / 1000);
      return report.Now?.PricePerKWh;
    }

    /// <summary>The power a desktop PC draws asleep (S3), for the overnight sleep insight.</summary>
    public const double SleepWatts = 2;

    /// <summary>What sleeping instead of idling for <paramref name="hours"/> each night would save in 30 days; null when not known.</summary>
    public static double? SleepSavingsPerMonth(EnergyReport report, double hours = 8) {
      if (report.TypicalIdleWatts is not double idle || AveragePrice(report) is not double price)
        return null;
      double saved = Math.Max(0, idle - SleepWatts) * hours * 30 / 1000 * price;
      return saved;
    }

    /// <summary>This month's average power against last month's, in percent; null until both have a day of data.</summary>
    public static double? MonthChangePercent(EnergyReport report) {
      EnergyPeriod? now = report.ThisMonth, before = report.LastMonth;
      if (now == null || before == null || now.CoveredHours < 24 || before.CoveredHours < 24 ||
        before.AverageWatts < 1)
        return null;
      return (now.AverageWatts - before.AverageWatts) / before.AverageWatts * 100;
    }

    /// <summary>The price period covering a moment, or null.</summary>
    public static PricePoint? PriceAt(IReadOnlyList<PricePoint> prices, DateTime utc) {
      for (int i = prices.Count - 1; i >= 0; i--) {
        PricePoint p = prices[i];
        if (utc >= p.StartUtc && utc < p.StartUtc + p.Length)
          return p;
      }
      return null;
    }

    /// <summary>"Best time for a long render or download today: 02:00–05:00, average 3.1 c/kWh."</summary>
    public static string CheapWindow(CheapWindow window, string when, string symbol, string? code,
      CultureInfo? culture = null, TimeZoneInfo? zone = null) {
      return TrF("Cheapest three hours {0}: {1}, average {2}.", when, Span(window.StartUtc, window.Length, zone),
        Price(window.AveragePricePerKWh, symbol, code, culture));
    }

    /// <summary>A round axis step near <paramref name="raw"/>: 1, 2, 2.5 or 5 times a power of ten.</summary>
    public static double NiceStep(double raw) {
      if (double.IsNaN(raw) || raw <= 0)
        return 1;
      double power = Math.Pow(10, Math.Floor(Math.Log10(raw)));
      foreach (double m in new[] { 1, 2, 2.5, 5, 10 })
        if (m * power >= raw * 0.999)
          return m * power;
      return 10 * power;
    }

    /// <summary>The top of a value axis starting at zero with about <paramref name="ticks"/> steps: (top, step).</summary>
    public static (double Top, double Step) Axis(double max, int ticks = 4) {
      if (double.IsNaN(max) || max <= 0)
        return (1, 0.25);
      double step = NiceStep(max / ticks);
      double top = Math.Ceiling(max / step - 1e-9) * step;
      if (top <= 0)
        top = step;
      return (top, step);
    }
  }
}
