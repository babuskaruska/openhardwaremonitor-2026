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

  /// <summary>Totals of several buckets.</summary>
  internal struct EnergyAcc {
    public double Seconds, Wh, Cpu, Gpu, Rest, Loss, Monitor, Peak, Cost, PricedWh;

    public void Add(EnergyBucket b) {
      Seconds += b.Seconds;
      Wh += b.Wh;
      Cpu += b.CpuWh;
      Gpu += b.GpuWh;
      Rest += b.RestWh;
      Loss += b.LossWh;
      Monitor += b.MonitorWh;
      Peak = Math.Max(Peak, b.PeakW);
      Cost += b.Cost;
      PricedWh += b.PricedWh;
    }

    public void Add(in EnergyAcc a) {
      Seconds += a.Seconds;
      Wh += a.Wh;
      Cpu += a.Cpu;
      Gpu += a.Gpu;
      Rest += a.Rest;
      Loss += a.Loss;
      Monitor += a.Monitor;
      Peak = Math.Max(Peak, a.Peak);
      Cost += a.Cost;
      PricedWh += a.PricedWh;
    }
  }

  /// <summary>What the report builder needs, copied under the service lock.</summary>
  internal sealed class ReportInput {
    public DateTime NowUtc;
    public TimeZoneInfo Zone = TimeZoneInfo.Utc;
    public EnergySettings Settings = new EnergySettings();
    public int Version;
    public EnergyBucket[] ClosedHours = Array.Empty<EnergyBucket>();
    public EnergyBucket[] Days = Array.Empty<EnergyBucket>();
    public EnergyBucket? Current;
    public DateTime? CreatedUtc;
    public SpotPriceTable Prices = SpotPriceTable.Empty;
    public int PricesVersion;
    public int SettingsVersion;
  }

  /// <summary>
  /// Builds <see cref="EnergyReport"/>s. The parts that only change with
  /// closed hours (day, month and year totals, the hour and day lists,
  /// typical watts) are built once per history version and reused; each
  /// report then adds only the hour being filled. So a report a second costs
  /// a few small objects, not a pass over a year of rows.
  /// </summary>
  internal sealed class EnergyReportBuilder {

    public const int HourCount = 48;
    public const int DayCount = 400;
    public const int TypicalDays = 14;
    public const int AveragePriceDays = 30;
    public const double CheapWindowHours = 3;

    private static readonly IReadOnlyDictionary<string, double> NoParts = Parts(default);

    private Closed? closed;
    private PriceCache? priceCache;

    private sealed class Closed {
      public int Version;
      public DateTime Today;
      public DateTime CurrentHourStart;
      public PriceMode Mode;
      public TimeZoneInfo Zone = TimeZoneInfo.Utc;
      public readonly Dictionary<DateTime, EnergyAcc> ByDay = new Dictionary<DateTime, EnergyAcc>();
      public readonly Dictionary<int, EnergyAcc> ByMonth = new Dictionary<int, EnergyAcc>();
      public EnergyAcc All;
      public DateTime? FirstDate;
      public EnergyPeriod[] HourSlots = Array.Empty<EnergyPeriod>();   // all but the last
      public DateTime[] HourStarts = Array.Empty<DateTime>();          // HourCount + 1 boundaries
      public List<EnergyPeriod> DayPeriods = new List<EnergyPeriod>(); // all but today
      public List<EnergyPeriod> MonthPeriods = new List<EnergyPeriod>(); // all but this month
      public double? TypicalIdle;
      public double? TypicalHeavy;
      public double? AveragePrice;
    }

    private sealed class PriceCache {
      public int PricesVersion;
      public int SettingsVersion;
      public DateTime Today;
      public PricePoint[] Points = Array.Empty<PricePoint>();
    }

    public EnergyReport Build(ReportInput input, PowerReading? now, bool cpuEstimated, string? priceProblem,
      DateTime? pricesUpdatedUtc) {
      TimeZoneInfo zone = input.Zone;
      EnergySettings s = input.Settings;
      DateTime nowUtc = input.NowUtc;
      DateTime today = EnergyTime.LocalDate(nowUtc, zone);
      DateTime currentHour = input.Current?.StartUtc ?? EnergyTime.HourStartUtc(nowUtc, zone);
      if (input.Current != null && nowUtc >= input.Current.EndUtc)
        currentHour = EnergyTime.HourStartUtc(nowUtc, zone);
      Closed c = closed != null && closed.Version == input.Version && closed.Today == today &&
        closed.CurrentHourStart == currentHour && closed.Mode == s.Mode && closed.Zone == zone
        ? closed : (closed = BuildClosed(input, today, currentHour));

      EnergyBucket? cur = input.Current;
      EnergyAcc curAcc = default;
      DateTime curDate = today;
      if (cur != null) {
        curAcc.Add(cur);
        curDate = EnergyTime.LocalDate(cur.StartUtc, zone);
      }

      DateTime todayStart = EnergyTime.DayStartUtc(today, zone);
      DateTime tomorrowStart = EnergyTime.DayStartUtc(today.AddDays(1), zone);
      DateTime monthStartDate = new DateTime(today.Year, today.Month, 1);

      EnergyAcc DayTotal(DateTime date) {
        c.ByDay.TryGetValue(date, out EnergyAcc a);
        if (cur != null && curDate == date)
          a.Add(curAcc);
        return a;
      }

      EnergyAcc Range(DateTime fromDate, DateTime toDateExclusive) {
        EnergyAcc a = default;
        for (DateTime d = fromDate; d < toDateExclusive; d = d.AddDays(1))
          a.Add(DayTotal(d));
        return a;
      }

      EnergyAcc MonthTotal(int year, int month) {
        c.ByMonth.TryGetValue(year * 12 + month - 1, out EnergyAcc a);
        if (cur != null && curDate.Year == year && curDate.Month == month)
          a.Add(curAcc);
        return a;
      }

      EnergyAcc todayAcc = DayTotal(today);
      EnergyAcc yesterdayAcc = DayTotal(today.AddDays(-1));
      EnergyAcc last7 = Range(today.AddDays(-6), today.AddDays(1));
      EnergyAcc thisMonth = MonthTotal(today.Year, today.Month);
      DateTime lastMonthDate = monthStartDate.AddMonths(-1);
      EnergyAcc lastMonth = MonthTotal(lastMonthDate.Year, lastMonthDate.Month);
      EnergyAcc thisYear = default;
      for (int m = 1; m <= today.Month; m++)
        thisYear.Add(MonthTotal(today.Year, m));
      EnergyAcc all = c.All;
      all.Add(curAcc);

      PriceMode mode = s.Mode;
      EnergyPeriod todayPeriod = ToPeriod(todayAcc, todayStart, tomorrowStart, mode);
      DateTime monthStart = EnergyTime.MonthStartUtc(today, zone);
      DateTime nextMonthStart = EnergyTime.MonthStartUtc(monthStartDate.AddMonths(1), zone);
      EnergyPeriod monthPeriod = ToPeriod(thisMonth, monthStart, nextMonthStart, mode);

      // Hours: the cached closed slots plus the current hour.
      EnergyPeriod[] hours = new EnergyPeriod[HourCount];
      Array.Copy(c.HourSlots, hours, HourCount - 1);
      EnergyAcc hourAcc = default;
      if (cur != null && cur.StartUtc == currentHour)
        hourAcc.Add(cur);
      hours[HourCount - 1] = ToPeriod(hourAcc, c.HourStarts[HourCount - 1], c.HourStarts[HourCount], mode);

      List<EnergyPeriod> days = new List<EnergyPeriod>(c.DayPeriods.Count + 1);
      days.AddRange(c.DayPeriods);
      if (todayAcc.Seconds > 0 || days.Count > 0)
        days.Add(todayPeriod);
      List<EnergyPeriod> months = new List<EnergyPeriod>(c.MonthPeriods.Count + 1);
      months.AddRange(c.MonthPeriods);
      if (thisMonth.Seconds > 0 || months.Count > 0)
        months.Add(monthPeriod);

      double? projectionKWh = null, projectionCost = null;
      double elapsed = (nowUtc - monthStart).TotalHours;
      double monthHours = (nextMonthStart - monthStart).TotalHours;
      if (today.Day > 2 && elapsed > 0 && thisMonth.Wh > 0) {
        double factor = monthHours / elapsed;
        projectionKWh = thisMonth.Wh / 1000 * factor;
        if (monthPeriod.Cost.HasValue)
          projectionCost = monthPeriod.Cost.Value * factor;
      }

      PricePoint[] prices = Prices(input, today, todayStart, tomorrowStart);
      CheapWindow? cheapestToday = null, cheapestTomorrow = null;
      if (mode == PriceMode.Spot || (mode == PriceMode.DayNight && s.DayPrice != s.NightPrice)) {
        cheapestToday = Cheapest(prices, nowUtc, tomorrowStart, true);
        cheapestTomorrow = Cheapest(prices, tomorrowStart, EnergyTime.DayStartUtc(today.AddDays(2), zone), false);
      }

      double? averagePrice = c.AveragePrice ?? SettingsAveragePrice(s, prices);
      double? idleMonth = null, heavyHour = null;
      if (averagePrice.HasValue && mode != PriceMode.None) {
        if (c.TypicalIdle.HasValue)
          idleMonth = c.TypicalIdle.Value / 1000 * 24 * 30.44 * averagePrice.Value;
        if (c.TypicalHeavy.HasValue)
          heavyHour = c.TypicalHeavy.Value / 1000 * averagePrice.Value;
      }

      DateTime? since = null;
      if (input.Days.Length > 0)
        since = input.Days[0].StartUtc;
      else if (input.ClosedHours.Length > 0)
        since = input.ClosedHours[0].StartUtc;
      else if (cur != null)
        since = cur.StartUtc;

      return new EnergyReport {
        GeneratedUtc = nowUtc,
        Now = now,
        CurrencySymbol = s.EffectiveCurrencySymbol,
        CurrencyCode = s.EffectiveCurrencyCode,
        PriceMode = mode,
        SpotArea = mode == PriceMode.Spot ? s.SpotArea : null,
        PriceDescription = s.Describe(),
        Today = todayPeriod,
        Yesterday = ToPeriod(yesterdayAcc, EnergyTime.DayStartUtc(today.AddDays(-1), zone), todayStart, mode),
        Last7Days = ToPeriod(last7, EnergyTime.DayStartUtc(today.AddDays(-6), zone), tomorrowStart, mode),
        ThisMonth = monthPeriod,
        LastMonth = ToPeriod(lastMonth, EnergyTime.MonthStartUtc(lastMonthDate, zone), monthStart, mode),
        ThisYear = ToPeriod(thisYear, EnergyTime.DayStartUtc(new DateTime(today.Year, 1, 1), zone),
          EnergyTime.DayStartUtc(new DateTime(today.Year + 1, 1, 1), zone), mode),
        AllTime = ToPeriod(all, since ?? todayStart, nowUtc > tomorrowStart ? nowUtc : tomorrowStart, mode),
        MonthProjectionKWh = projectionKWh,
        MonthProjectionCost = projectionCost,
        Hours = hours,
        Days = days,
        Months = months,
        Prices = prices,
        CheapestToday = cheapestToday,
        CheapestTomorrow = cheapestTomorrow,
        PriceProblem = mode == PriceMode.Spot ? priceProblem : null,
        PricesUpdatedUtc = mode == PriceMode.Spot && input.Prices.Count > 0 && input.Prices.Area == s.SpotArea
          ? pricesUpdatedUtc ?? input.Prices.UpdatedUtc : null,
        TypicalIdleWatts = c.TypicalIdle,
        TypicalHeavyWatts = c.TypicalHeavy,
        IdleAllMonthCost = idleMonth,
        HeavyHourCost = heavyHour,
        AveragePricePerKWh = mode == PriceMode.None ? null : averagePrice,
        TrackingSinceUtc = since,
        CpuPowerEstimated = cpuEstimated,
        CalibrationFactor = s.Calibration
      };
    }

    // ---- the closed part ----------------------------------------------------------

    private static Closed BuildClosed(ReportInput input, DateTime today, DateTime currentHour) {
      TimeZoneInfo zone = input.Zone;
      PriceMode mode = input.Settings.Mode;
      Closed c = new Closed {
        Version = input.Version,
        Today = today,
        CurrentHourStart = currentHour,
        Mode = mode,
        Zone = zone
      };

      void AddTo(DateTime date, EnergyBucket b) {
        c.ByDay.TryGetValue(date, out EnergyAcc d);
        d.Add(b);
        c.ByDay[date] = d;
        int key = date.Year * 12 + date.Month - 1;
        c.ByMonth.TryGetValue(key, out EnergyAcc m);
        m.Add(b);
        c.ByMonth[key] = m;
        c.All.Add(b);
        if (!c.FirstDate.HasValue || date < c.FirstDate.Value)
          c.FirstDate = date;
      }

      foreach (EnergyBucket b in input.Days)
        AddTo(b.Day, b);
      foreach (EnergyBucket b in input.ClosedHours)
        AddTo(EnergyTime.LocalDate(b.StartUtc, zone), b);
      if (input.Current != null) {
        DateTime d = EnergyTime.LocalDate(input.Current.StartUtc, zone);
        if (!c.FirstDate.HasValue || d < c.FirstDate.Value)
          c.FirstDate = d;
      }

      // Hour slots, local hours back from the current one.
      DateTime[] starts = new DateTime[HourCount + 1];
      starts[HourCount - 1] = currentHour;
      starts[HourCount] = EnergyTime.NextHourStartUtc(currentHour, zone);
      for (int i = HourCount - 2; i >= 0; i--)
        starts[i] = EnergyTime.HourStartUtc(starts[i + 1].AddTicks(-1), zone);
      c.HourStarts = starts;
      c.HourSlots = new EnergyPeriod[HourCount - 1];
      for (int i = 0; i < HourCount - 1; i++) {
        EnergyAcc a = default;
        int index = Find(input.ClosedHours, starts[i]);
        if (index >= 0)
          a.Add(input.ClosedHours[index]);
        c.HourSlots[i] = ToPeriod(a, starts[i], starts[i + 1], mode);
      }

      // Days, every day from the first with data (at most DayCount back), today excluded.
      if (c.FirstDate.HasValue) {
        DateTime first = c.FirstDate.Value;
        if (first < today.AddDays(-(DayCount - 1)))
          first = today.AddDays(-(DayCount - 1));
        for (DateTime d = first; d < today; d = d.AddDays(1)) {
          c.ByDay.TryGetValue(d, out EnergyAcc a);
          c.DayPeriods.Add(ToPeriod(a, EnergyTime.DayStartUtc(d, zone), EnergyTime.DayStartUtc(d.AddDays(1), zone),
            mode));
        }
        DateTime month = new DateTime(c.FirstDate.Value.Year, c.FirstDate.Value.Month, 1);
        DateTime thisMonth = new DateTime(today.Year, today.Month, 1);
        for (; month < thisMonth; month = month.AddMonths(1)) {
          c.ByMonth.TryGetValue(month.Year * 12 + month.Month - 1, out EnergyAcc a);
          c.MonthPeriods.Add(ToPeriod(a, EnergyTime.DayStartUtc(month, zone),
            EnergyTime.DayStartUtc(month.AddMonths(1), zone), mode));
        }
      }

      // Typical watts at rest and under heavy load: medians of hourly means.
      DateTime typicalFrom = input.NowUtc.AddDays(-TypicalDays);
      DateTime priceFrom = input.NowUtc.AddDays(-AveragePriceDays);
      List<double> idle = new List<double>();
      List<double> heavy = new List<double>();
      double cost = 0, priced = 0;
      foreach (EnergyBucket b in input.ClosedHours) {
        if (b.StartUtc >= typicalFrom) {
          if (b.IdleSeconds >= 600)
            idle.Add(b.IdleWh * 3600 / b.IdleSeconds);
          if (b.HeavySeconds >= 300)
            heavy.Add(b.HeavyWh * 3600 / b.HeavySeconds);
        }
        if (b.StartUtc >= priceFrom && b.PricedWh > 0) {
          cost += b.Cost;
          priced += b.PricedWh;
        }
      }
      c.TypicalIdle = idle.Count >= 3 ? Median(idle) : (double?)null;
      c.TypicalHeavy = heavy.Count >= 2 ? Median(heavy) : (double?)null;
      c.AveragePrice = priced >= 50 ? cost / priced * 1000 : (double?)null;
      return c;
    }

    internal static double Median(List<double> values) {
      values.Sort();
      int n = values.Count;
      return n % 2 == 1 ? values[n / 2] : (values[n / 2 - 1] + values[n / 2]) / 2;
    }

    private static int Find(EnergyBucket[] hours, DateTime start) {
      int lo = 0, hi = hours.Length - 1;
      while (lo <= hi) {
        int mid = (lo + hi) >> 1;
        int cmp = hours[mid].StartUtc.CompareTo(start);
        if (cmp == 0)
          return mid;
        if (cmp < 0)
          lo = mid + 1;
        else
          hi = mid - 1;
      }
      return -1;
    }

    internal static EnergyPeriod ToPeriod(in EnergyAcc a, DateTime start, DateTime end, PriceMode mode) {
      double? cost;
      if (a.PricedWh > 0)
        cost = a.Cost;
      else if (mode != PriceMode.None && a.Wh <= 0)
        cost = 0;
      else
        cost = null;
      double hours = a.Seconds / 3600;
      return new EnergyPeriod(start, end, a.Wh / 1000, cost, hours, hours > 0 ? a.Wh / hours : 0, a.Peak,
        a.Wh > 0 ? Parts(a) : NoParts);
    }

    private static IReadOnlyDictionary<string, double> Parts(in EnergyAcc a) {
      return new Dictionary<string, double>(5, StringComparer.Ordinal) {
        { "cpu", a.Cpu / 1000 },
        { "gpu", a.Gpu / 1000 },
        { "rest", a.Rest / 1000 },
        { "psu-loss", a.Loss / 1000 },
        { "monitor", a.Monitor / 1000 }
      };
    }

    // ---- prices -----------------------------------------------------------------

    private PricePoint[] Prices(ReportInput input, DateTime today, DateTime todayStart, DateTime tomorrowStart) {
      PriceCache? cache = priceCache;
      if (cache != null && cache.PricesVersion == input.PricesVersion &&
        cache.SettingsVersion == input.SettingsVersion && cache.Today == today)
        return cache.Points;
      EnergySettings s = input.Settings;
      TimeZoneInfo zone = input.Zone;
      DateTime end = EnergyTime.DayStartUtc(today.AddDays(2), zone);
      List<PricePoint> points = new List<PricePoint>();
      switch (s.Mode) {
        case PriceMode.Fixed:
        case PriceMode.DayNight:
          for (DateTime t = todayStart; t < end; t = EnergyTime.NextHourStartUtc(t, zone)) {
            DateTime next = EnergyTime.NextHourStartUtc(t, zone);
            double price = s.Mode == PriceMode.Fixed ? s.FixedPrice
              : s.IsNight(EnergyTime.ToLocal(t, zone)) ? s.NightPrice : s.DayPrice;
            points.Add(new PricePoint(t, next - t, price));
          }
          break;
        case PriceMode.Spot:
          SpotPriceTable table = input.Prices;
          if (table.Area != s.SpotArea)
            break;
          for (int i = 0; i < table.Count; i++) {
            DateTime start = table.StartUtc(i);
            TimeSpan length = TimeSpan.FromSeconds(table.LengthSeconds(i));
            if (start + length <= todayStart || start >= end)
              continue;
            points.Add(new PricePoint(start, length, s.SpotFinal(table.Price(i))));
          }
          break;
      }
      cache = new PriceCache {
        PricesVersion = input.PricesVersion,
        SettingsVersion = input.SettingsVersion,
        Today = today,
        Points = points.ToArray()
      };
      priceCache = cache;
      return cache.Points;
    }

    /// <summary>
    /// The cheapest run of <see cref="CheapWindowHours"/> consecutive hours
    /// within [from, to): for today, from the period now running onwards.
    /// Periods must follow each other without a gap.
    /// </summary>
    internal static CheapWindow? Cheapest(IReadOnlyList<PricePoint> prices, DateTime fromUtc, DateTime toUtc,
      bool fromRunningPeriod) {
      double need = CheapWindowHours * 3600;
      CheapWindow? best = null;
      for (int i = 0; i < prices.Count; i++) {
        PricePoint first = prices[i];
        DateTime firstEnd = first.StartUtc + first.Length;
        if (fromRunningPeriod ? firstEnd <= fromUtc : first.StartUtc < fromUtc)
          continue;
        double seconds = 0, sum = 0;
        DateTime expected = first.StartUtc;
        for (int j = i; j < prices.Count && seconds < need; j++) {
          PricePoint p = prices[j];
          if (p.StartUtc != expected || p.StartUtc + p.Length > toUtc)
            break;
          double take = Math.Min(p.Length.TotalSeconds, need - seconds);
          sum += p.PricePerKWh * take;
          seconds += take;
          expected = p.StartUtc + p.Length;
        }
        if (seconds < need - 1)
          continue;
        double average = sum / seconds;
        if (best == null || average < best.AveragePricePerKWh - 1e-12)
          best = new CheapWindow(first.StartUtc, TimeSpan.FromHours(CheapWindowHours), average);
      }
      return best;
    }

    /// <summary>The price to expect when no costs were recorded yet: from the settings or the known prices.</summary>
    private static double? SettingsAveragePrice(EnergySettings s, PricePoint[] prices) {
      switch (s.Mode) {
        case PriceMode.Fixed:
          return s.FixedPrice;
        case PriceMode.DayNight: {
          int night = 0;
          DateTime monday = new DateTime(2024, 1, 1);   // a Monday
          for (int h = 0; h < 168; h++)
            if (s.IsNight(monday.AddHours(h)))
              night++;
          return (night * s.NightPrice + (168 - night) * s.DayPrice) / 168;
        }
        case PriceMode.Spot: {
          double sum = 0, seconds = 0;
          foreach (PricePoint p in prices) {
            sum += p.PricePerKWh * p.Length.TotalSeconds;
            seconds += p.Length.TotalSeconds;
          }
          return seconds > 0 ? sum / seconds : (double?)null;
        }
        default:
          return null;
      }
    }
  }
}
