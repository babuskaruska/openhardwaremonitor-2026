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
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace OpenHardwareMonitor.Hardware.Energy {

  /// <summary>
  /// The CO₂ estimate of the recorded energy: every hour's energy times the
  /// grid's carbon intensity for that hour, worked out when the report is
  /// built, so a better intensity that arrives later (an hourly value
  /// downloaded after the hour) improves the past too. Nothing is added to
  /// the energy history.
  ///
  /// <para>Average mode (the default) multiplies by the country's yearly
  /// average from <see cref="Co2Factors"/> and uses no network. Hourly mode,
  /// which the user turns on, downloads the measured intensity per quarter
  /// hour from Energy-Charts (api.energy-charts.info/co2eq, country only, no
  /// key) at most once an hour along the exchange price path, keeps it for
  /// 400 days in energy-co2.json, and falls back to the yearly average for
  /// hours it does not know.</para>
  /// </summary>
  public sealed class Co2Service {

    public const string ModeSetting = "energy.co2Mode";        // "average" (default), "hourly", "off"
    public const string CountrySetting = "energy.co2Country";  // ISO code; empty: automatic
    public const string CacheFileName = "energy-co2.json";
    public const string EnergyChartsBase = "https://api.energy-charts.info/co2eq";

    /// <summary>Hourly values are kept as long as hour rows are.</summary>
    internal static readonly TimeSpan Retention = TimeSpan.FromDays(EnergyHistory.HourRetentionDays);
    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(1);

    /// <summary>The countries Energy-Charts publishes /co2eq for (its "Available countries"), lower case.</summary>
    public static readonly string[] EnergyChartsCountries = {
      "at", "ba", "be", "bg", "ch", "cy", "cz", "de", "dk", "ee", "es", "fi", "fr", "ge", "gr", "hr", "hu", "ie",
      "it", "lt", "lu", "lv", "md", "me", "mk", "nl", "no", "pl", "pt", "ro", "rs", "se", "si", "sk", "ua", "uk", "xk"
    };

    private readonly ISettings settings;
    private readonly Func<DateTime> clock;
    private readonly TimeZoneInfo zone;
    private readonly Func<Uri, CancellationToken, Task<string>> fetch;
    private readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
    private readonly object sync = new object();
    private readonly object fileSync = new object();

    private volatile Co2IntensityTable table = Co2IntensityTable.Empty;
    private volatile string? problem;
    private volatile Co2Mode mode;
    private volatile string country = "";
    private int tableVersion;
    private int settingsVersion;
    private DateTime nextAttemptUtc = DateTime.MinValue;
    private int failures;
    private string? fetchedCountry;

    // The closed part of the estimate, rebuilt only when the history, the table or the settings changed.
    private ClosedSums? closed;

    internal Co2Service(ISettings settings, string dataDirectory, Func<DateTime> clock, TimeZoneInfo zone,
      Func<Uri, CancellationToken, Task<string>> fetch) {
      this.settings = settings;
      this.clock = clock;
      this.zone = zone;
      this.fetch = fetch;
      CacheFilePath = Path.Combine(dataDirectory, CacheFileName);
      ReloadSettings(PriceMode.None, null);
    }

    public string CacheFilePath { get; }

    public Co2Mode Mode { get { return mode; } }

    /// <summary>The ISO country the estimate is for, "" when Windows' region is unknown (the world average is used).</summary>
    public string Country { get { return country; } }

    /// <summary>Whether hourly mode can be used for the country (Energy-Charts publishes it).</summary>
    public static bool HasHourly(string country) {
      return Array.IndexOf(EnergyChartsCountries, EnergyChartsCountry(country)) >= 0;
    }

    /// <summary>Energy-Charts' country code: lower case, "uk" for Great Britain.</summary>
    public static string EnergyChartsCountry(string country) {
      string c = (country ?? "").Trim().ToLowerInvariant();
      return c == "gb" ? "uk" : c;
    }

    public static Co2Mode ParseMode(string? text) {
      switch (text) {
        case "hourly": return Co2Mode.Hourly;
        case "off": return Co2Mode.Off;
        default: return Co2Mode.Average;
      }
    }

    public static string ModeKey(Co2Mode value) {
      return value == Co2Mode.Hourly ? "hourly" : value == Co2Mode.Off ? "off" : "average";
    }

    /// <summary>Re-reads the settings; the country may follow the exchange price area.</summary>
    public void ReloadSettings(PriceMode priceMode, string? spotArea) {
      Co2Mode m = ParseMode(settings.GetValue(ModeSetting, "average"));
      string c = Co2Factors.ResolveCountry(settings.GetValue(CountrySetting, ""), priceMode, spotArea,
        Co2Factors.WindowsRegion());
      lock (sync) {
        if (m != mode || c != country) {
          settingsVersion++;
          nextAttemptUtc = DateTime.MinValue;
        }
        mode = m;
        country = c;
        if (m != Co2Mode.Hourly)
          problem = null;
      }
    }

    // ---- hourly intensity ---------------------------------------------------------

    /// <summary>
    /// Downloads the hourly intensity when hourly mode is on and an hour has
    /// passed (or the country changed): from the start of yesterday, or from
    /// the last known hour if that is later, up to now. Backs off after
    /// failures. Safe to call every minute.
    /// </summary>
    public async Task RefreshAsync(CancellationToken cancellation) {
      if (mode != Co2Mode.Hourly)
        return;
      string c = country;
      if (!HasHourly(c)) {
        problem = "Energy-Charts has no hourly values for this country; the yearly average is used.";
        return;
      }
      string code = EnergyChartsCountry(c);
      DateTime now = clock();
      lock (sync) {
        if (now < nextAttemptUtc && code == fetchedCountry)
          return;
      }
      if (!await gate.WaitAsync(0, cancellation).ConfigureAwait(false))
        return;
      try {
        Co2IntensityTable current = table;
        DateTime from = EnergyTime.DayStartUtc(EnergyTime.LocalDate(now, zone).AddDays(-1), zone);
        if (current.Country == code && current.LastHourUtc is DateTime last && last > from)
          from = last;
        Uri uri = new Uri(EnergyChartsBase + "?country=" + Uri.EscapeDataString(code) + "&start=" +
          Iso(from) + "&end=" + Iso(now));
        string json = await fetch(uri, cancellation).ConfigureAwait(false);
        Co2IntensityTable fetched = Co2IntensityParser.ParseEnergyCharts(json, code, now);
        Co2IntensityTable merged = current.Country == code ? current.Merge(fetched, now - Retention)
          : Co2IntensityTable.Empty.Merge(fetched, now - Retention);
        lock (sync) {
          table = merged;
          tableVersion++;
          failures = 0;
          fetchedCountry = code;
          nextAttemptUtc = now + RefreshInterval;
        }
        problem = fetched.Count == 0 ? "Energy-Charts has no values for these hours yet; the yearly average is used." : null;
        SaveCache(merged);
      } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
        throw;
      } catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException ||
        ex is FormatException || ex is IOException) {
        lock (sync) {
          failures++;
          fetchedCountry = code;
          nextAttemptUtc = now + TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, Math.Min(failures - 1, 6)) * 2));
        }
        problem = Describe(ex);
      } finally {
        gate.Release();
      }
    }

    private static string Iso(DateTime utc) {
      return DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture);
    }

    private static string Describe(Exception ex) {
      if (ex is HttpRequestException http) {
        if (http.StatusCode == HttpStatusCode.TooManyRequests)
          return "Energy-Charts is busy; the yearly average is used until it answers.";
        if (http.StatusCode.HasValue)
          return "Energy-Charts answered with an error (" + ((int)http.StatusCode.Value).ToString(CultureInfo.InvariantCulture) +
            "); the yearly average is used.";
        return "No connection to Energy-Charts; the yearly average is used.";
      }
      if (ex is OperationCanceledException)
        return "Energy-Charts did not answer in time; the yearly average is used.";
      if (ex is FormatException)
        return "Energy-Charts sent something unexpected; the yearly average is used.";
      return "The hourly values could not be saved.";
    }

    private void SaveCache(Co2IntensityTable t) {
      try {
        byte[] data = Co2IntensityParser.SerializeCache(t);
        lock (fileSync)
          EnergyStore.WriteFile(CacheFilePath, data);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        // Only a cache.
      }
    }

    /// <summary>Reads the cache of hourly values; called from the energy service's Load.</summary>
    public void Load() {
      Co2IntensityTable? t = null;
      try {
        if (File.Exists(CacheFilePath))
          t = Co2IntensityParser.DeserializeCache(File.ReadAllBytes(CacheFilePath));
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
      if (t == null)
        return;
      lock (sync) {
        table = Co2IntensityTable.Empty.Merge(t, clock() - Retention);
        tableVersion++;
      }
    }

    /// <summary>Forgets the downloaded hourly values (with the recorded energy).</summary>
    public void DeleteCache() {
      lock (sync) {
        table = Co2IntensityTable.Empty;
        tableVersion++;
      }
      try {
        lock (fileSync)
          if (File.Exists(CacheFilePath)) {
            Maintenance.DataPathGuard.Check(CacheFilePath);
            File.Delete(CacheFilePath);
          }
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
    }

    internal Co2IntensityTable Table { get { return table; } }

    // ---- the estimate -------------------------------------------------------------

    private sealed class ClosedSums {
      public int Version, TableVersion, SettingsVersion;
      public DateTime Today;
      public readonly Dictionary<DateTime, (double Grams, double Wh, double HourlyWh)> ByDay =
        new Dictionary<DateTime, (double, double, double)>();
      public double AllGrams;
      /// <summary>Hours measured this month in closed rows.</summary>
      public double MonthHours;
      /// <summary>Grams per month (year * 12 + month - 1), oldest first.</summary>
      public readonly SortedDictionary<int, double> Months = new SortedDictionary<int, double>();
    }

    /// <summary>The intensity for an hour starting at <paramref name="startUtc"/>, and whether it is an hourly value.</summary>
    private (double Grams, bool Hourly) IntensityAt(DateTime startUtc, Co2Mode m, Co2IntensityTable t, double average) {
      if (m == Co2Mode.Hourly && t.Count > 0) {
        double g = t.At(startUtc);
        if (!double.IsNaN(g))
          return (g, true);
      }
      return (average, false);
    }

    /// <summary>
    /// The estimate for a report. The closed hours are summed once per
    /// history version (and table and settings); each call then adds the
    /// hour being filled, so it is cheap enough for a report a second.
    /// </summary>
    internal Co2Report? Compute(ReportInput input, PowerReading? now) {
      Co2Mode m = mode;
      if (m == Co2Mode.Off)
        return null;
      string c = country;
      Co2Factor factor = Co2Factors.For(c);
      Co2IntensityTable t = m == Co2Mode.Hourly && table.Country == EnergyChartsCountry(c) ? table : Co2IntensityTable.Empty;
      double average = factor.GramsPerKWh;
      DateTime nowUtc = input.NowUtc;
      DateTime today = EnergyTime.LocalDate(nowUtc, input.Zone);

      ClosedSums sums;
      lock (sync) {
        if (closed == null || closed.Version != input.Version || closed.TableVersion != tableVersion ||
          closed.SettingsVersion != settingsVersion || closed.Today != today) {
          ClosedSums s = new ClosedSums {
            Version = input.Version, TableVersion = tableVersion, SettingsVersion = settingsVersion, Today = today
          };
          foreach (EnergyBucket b in input.Days) {
            double g = b.Wh / 1000 * average;
            Add(s, b.Day, g, b.Wh, 0);
          }
          DateTime monthFrom = EnergyTime.MonthStartUtc(today, input.Zone);
          foreach (EnergyBucket b in input.ClosedHours) {
            (double intensity, bool hourly) = IntensityAt(b.StartUtc, m, t, average);
            Add(s, EnergyTime.LocalDate(b.StartUtc, input.Zone), b.Wh / 1000 * intensity, b.Wh, hourly ? b.Wh : 0);
            if (b.StartUtc >= monthFrom)
              s.MonthHours += b.Seconds / 3600;
          }
          foreach (KeyValuePair<DateTime, (double Grams, double Wh, double HourlyWh)> d in s.ByDay) {
            int key = d.Key.Year * 12 + d.Key.Month - 1;
            s.Months.TryGetValue(key, out double g);
            s.Months[key] = g + d.Value.Grams;
          }
          closed = s;
        }
        sums = closed;
      }

      (double Grams, double Wh, double HourlyWh) Day(DateTime date) {
        sums.ByDay.TryGetValue(date, out (double Grams, double Wh, double HourlyWh) d);
        return d;
      }

      double curGrams = 0, curWh = 0, curHourlyWh = 0;
      DateTime curDate = today;
      (double nowIntensity, bool nowHourly) = IntensityAt(nowUtc, m, t, average);
      if (input.Current != null) {
        (double intensity, bool hourly) = IntensityAt(input.Current.StartUtc, m, t, average);
        curWh = input.Current.Wh;
        curGrams = curWh / 1000 * intensity;
        curHourlyWh = hourly ? curWh : 0;
        curDate = EnergyTime.LocalDate(input.Current.StartUtc, input.Zone);
      }

      double Range(DateTime from, DateTime toExclusive) {
        double g = 0;
        for (DateTime d = from; d < toExclusive; d = d.AddDays(1))
          g += Day(d).Grams + (d == curDate ? curGrams : 0);
        return g;
      }

      DateTime monthStart = new DateTime(today.Year, today.Month, 1);
      double thisMonth = 0, monthWh = 0, monthHourlyWh = 0;
      for (DateTime d = monthStart; d <= today; d = d.AddDays(1)) {
        (double g, double wh, double hw) = Day(d);
        thisMonth += g;
        monthWh += wh;
        monthHourlyWh += hw;
      }
      if (curDate >= monthStart && curDate <= today) {
        thisMonth += curGrams;
        monthWh += curWh;
        monthHourlyWh += curHourlyWh;
      }

      // Months, oldest first: the closed sums plus the hour being filled.
      int curMonth = curDate.Year * 12 + curDate.Month - 1;
      List<KeyValuePair<string, double>> monthList = new List<KeyValuePair<string, double>>(sums.Months.Count + 1);
      bool curAdded = curGrams <= 0;
      foreach (KeyValuePair<int, double> p in sums.Months) {
        if (!curAdded && curMonth < p.Key) {
          monthList.Add(new KeyValuePair<string, double>(MonthKey(curMonth), curGrams));
          curAdded = true;
        }
        double g = p.Value;
        if (!curAdded && p.Key == curMonth) {
          g += curGrams;
          curAdded = true;
        }
        monthList.Add(new KeyValuePair<string, double>(MonthKey(p.Key), g));
      }
      if (!curAdded)
        monthList.Add(new KeyValuePair<string, double>(MonthKey(curMonth), curGrams));

      DateTime lastMonth = monthStart.AddMonths(-1);
      DateTime yearStart = new DateTime(today.Year, 1, 1);

      double? projection = null;
      DateTime monthStartUtc = EnergyTime.MonthStartUtc(today, input.Zone);
      DateTime nextMonthUtc = EnergyTime.MonthStartUtc(monthStart.AddMonths(1), input.Zone);
      double elapsed = (nowUtc - monthStartUtc).TotalHours;
      if (today.Day > 2 && elapsed > 0 && thisMonth > 0)
        projection = thisMonth * (nextMonthUtc - monthStartUtc).TotalHours / elapsed;

      // Hours of use this month, from the report's own figure when there is one.
      double? perHourOfUse = null;
      double monthHours = sums.MonthHours;
      if (input.Current != null && input.Current.StartUtc >= monthStartUtc)
        monthHours += input.Current.Seconds / 3600;
      if (monthHours > 0.25)
        perHourOfUse = thisMonth / monthHours;

      return new Co2Report {
        Mode = m,
        Country = factor.Country,
        CountryName = factor.Name,
        AverageGramsPerKWh = average,
        AverageYear = factor.Year,
        HourlySource = m == Co2Mode.Hourly ? Co2Format.HourlySourceName : null,
        HourlyShareThisMonth = monthWh > 0 ? Math.Clamp(monthHourlyWh / monthWh, 0, 1) : 0,
        CurrentGramsPerKWh = nowIntensity,
        CurrentIsHourly = nowHourly,
        GramsPerHourNow = now != null ? now.WallWatts / 1000 * nowIntensity : (double?)null,
        GramsPerHourOfUse = perHourOfUse,
        Today = Range(today, today.AddDays(1)),
        Yesterday = Range(today.AddDays(-1), today),
        Last7Days = Range(today.AddDays(-6), today.AddDays(1)),
        ThisMonth = thisMonth,
        LastMonth = Range(lastMonth, monthStart),
        ThisYear = Range(yearStart, today.AddDays(1)),
        AllTime = sums.AllGrams + curGrams,
        MonthProjection = projection,
        Months = monthList,
        Problem = m == Co2Mode.Hourly ? problem : null,
        HourlyUpdatedUtc = m == Co2Mode.Hourly && t.Count > 0 ? t.UpdatedUtc : (DateTime?)null
      };
    }

    private static string MonthKey(int key) {
      return (key / 12).ToString("0000", CultureInfo.InvariantCulture) + "-" +
        (key % 12 + 1).ToString("00", CultureInfo.InvariantCulture);
    }

    private static void Add(ClosedSums s, DateTime date, double grams, double wh, double hourlyWh) {
      s.ByDay.TryGetValue(date, out (double Grams, double Wh, double HourlyWh) d);
      s.ByDay[date] = (d.Grams + grams, d.Wh + wh, d.HourlyWh + hourlyWh);
      s.AllGrams += grams;
    }
  }
}
