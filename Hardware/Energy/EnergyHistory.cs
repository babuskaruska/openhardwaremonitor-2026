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

  /// <summary>
  /// Energy over one local hour (or, after compaction, one local day). The
  /// bucket being filled is changed in place under the service lock; every
  /// other bucket is treated as immutable and replaced, never changed, so
  /// readers may use them outside the lock.
  /// </summary>
  internal sealed class EnergyBucket {

    /// <summary>The UTC moment the local hour (or day) starts.</summary>
    public DateTime StartUtc;
    /// <summary>1 for an hour row; the day's length (23, 24 or 25) for a day row.</summary>
    public double LengthHours = 1;
    /// <summary>For a day row, its local date; default for hour rows.</summary>
    public DateTime Day;

    public double Seconds;
    public double Wh;
    public double CpuWh;
    public double GpuWh;
    public double RestWh;
    public double LossWh;
    public double MonitorWh;
    public double PeakW;
    /// <summary>Cost of <see cref="PricedWh"/>, at the price of each moment.</summary>
    public double Cost;
    /// <summary>The part of <see cref="Wh"/> that has a price.</summary>
    public double PricedWh;
    public double IdleSeconds;
    public double IdleWh;
    public double HeavySeconds;
    public double HeavyWh;

    public bool IsDay { get { return LengthHours > 1.5; } }

    public DateTime EndUtc { get { return StartUtc.AddHours(LengthHours); } }

    public double UnpricedWh { get { return Math.Max(0, Wh - PricedWh); } }

    public EnergyBucket Clone() {
      return (EnergyBucket)MemberwiseClone();
    }

    /// <summary>Adds another bucket's totals (a merge after loading, or compaction into a day).</summary>
    public void Add(EnergyBucket other) {
      Seconds += other.Seconds;
      Wh += other.Wh;
      CpuWh += other.CpuWh;
      GpuWh += other.GpuWh;
      RestWh += other.RestWh;
      LossWh += other.LossWh;
      MonitorWh += other.MonitorWh;
      PeakW = Math.Max(PeakW, other.PeakW);
      Cost += other.Cost;
      PricedWh += other.PricedWh;
      IdleSeconds += other.IdleSeconds;
      IdleWh += other.IdleWh;
      HeavySeconds += other.HeavySeconds;
      HeavyWh += other.HeavyWh;
    }
  }

  /// <summary>Everything recorded: hour rows for about 400 days, then day rows.</summary>
  internal sealed class EnergyHistory {

    public const int FormatVersion = 1;

    /// <summary>Hour rows are kept this long before they become day rows.</summary>
    public const int HourRetentionDays = 400;

    public DateTime CreatedUtc;
    /// <summary>The currency the costs were recorded in, for the record; costs are never converted.</summary>
    public string? Currency;
    /// <summary>Hour rows, sorted by start, no duplicates.</summary>
    public readonly List<EnergyBucket> Hours = new List<EnergyBucket>();
    /// <summary>Day rows (older than <see cref="HourRetentionDays"/>), sorted by start.</summary>
    public readonly List<EnergyBucket> Days = new List<EnergyBucket>();

    /// <summary>The index of the hour row starting at the moment, or the bitwise complement of where it goes.</summary>
    public int FindHour(DateTime startUtc) {
      int lo = 0, hi = Hours.Count - 1;
      while (lo <= hi) {
        int mid = (lo + hi) >> 1;
        int c = Hours[mid].StartUtc.CompareTo(startUtc);
        if (c == 0)
          return mid;
        if (c < 0)
          lo = mid + 1;
        else
          hi = mid - 1;
      }
      return ~lo;
    }

    /// <summary>Adds a row, merging it into an existing one with the same start.</summary>
    public void MergeHour(EnergyBucket bucket) {
      int i = FindHour(bucket.StartUtc);
      if (i >= 0) {
        EnergyBucket merged = Hours[i].Clone();
        merged.Add(bucket);
        Hours[i] = merged;
      } else {
        Hours.Insert(~i, bucket);
      }
    }

    public void MergeDay(EnergyBucket bucket) {
      for (int i = 0; i < Days.Count; i++) {
        if (Days[i].Day == bucket.Day) {
          EnergyBucket merged = Days[i].Clone();
          merged.Add(bucket);
          Days[i] = merged;
          return;
        }
        if (Days[i].Day > bucket.Day) {
          Days.Insert(i, bucket);
          return;
        }
      }
      Days.Add(bucket);
    }

    /// <summary>
    /// Turns hour rows that start before <paramref name="cutoffUtc"/> into
    /// day rows (local dates in <paramref name="zone"/>). Returns true when
    /// anything changed. <paramref name="keep"/> is never compacted.
    /// </summary>
    public bool Compact(DateTime cutoffUtc, TimeZoneInfo zone, EnergyBucket? keep) {
      int n = 0;
      while (n < Hours.Count && Hours[n].StartUtc < cutoffUtc && !ReferenceEquals(Hours[n], keep))
        n++;
      if (n == 0)
        return false;
      EnergyBucket? day = null;
      for (int i = 0; i < n; i++) {
        EnergyBucket hour = Hours[i];
        DateTime date = EnergyTime.LocalDate(hour.StartUtc, zone);
        if (day == null || day.Day != date) {
          if (day != null)
            MergeDay(day);
          DateTime start = EnergyTime.DayStartUtc(date, zone);
          day = new EnergyBucket {
            StartUtc = start,
            Day = date,
            LengthHours = Math.Max(2, (EnergyTime.DayStartUtc(date.AddDays(1), zone) - start).TotalHours)
          };
        }
        day.Add(hour);
      }
      if (day != null)
        MergeDay(day);
      Hours.RemoveRange(0, n);
      return true;
    }
  }

  /// <summary>Local time helpers that survive daylight saving changes and half-hour zones.</summary>
  internal static class EnergyTime {

    /// <summary>The UTC moment the local hour containing <paramref name="utc"/> starts.</summary>
    public static DateTime HourStartUtc(DateTime utc, TimeZoneInfo zone) {
      utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
      TimeSpan offset = zone.GetUtcOffset(utc);
      long localTicks = utc.Ticks + offset.Ticks;
      long hourTicks = localTicks - localTicks % TimeSpan.TicksPerHour;
      DateTime start = new DateTime(hourTicks - offset.Ticks, DateTimeKind.Utc);
      // A change of offset inside the hour (rare: only in zones whose switch
      // is not on a whole local hour) must not put the start after the moment.
      return start > utc ? utc : start;
    }

    /// <summary>The UTC moment the next local hour starts.</summary>
    public static DateTime NextHourStartUtc(DateTime hourStartUtc, TimeZoneInfo zone) {
      DateTime guess = hourStartUtc.AddHours(1);
      // Over a change to a shorter offset with a half-hour shift, the local
      // hour may end earlier or later; step back to the real local boundary.
      DateTime start = HourStartUtc(guess, zone);
      if (start <= hourStartUtc)
        return guess;
      return start;
    }

    public static DateTime ToLocal(DateTime utc, TimeZoneInfo zone) {
      return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
    }

    public static DateTime LocalDate(DateTime utc, TimeZoneInfo zone) {
      return ToLocal(utc, zone).Date;
    }

    /// <summary>The UTC moment a local date starts (skipping a time that does not exist).</summary>
    public static DateTime DayStartUtc(DateTime localDate, TimeZoneInfo zone) {
      DateTime t = DateTime.SpecifyKind(localDate.Date, DateTimeKind.Unspecified);
      for (int i = 0; i < 8 && zone.IsInvalidTime(t); i++)
        t = t.AddMinutes(30);
      try {
        return TimeZoneInfo.ConvertTimeToUtc(t, zone);
      } catch (ArgumentException) {
        return DateTime.SpecifyKind(t, DateTimeKind.Utc);
      }
    }

    public static DateTime MonthStartUtc(DateTime localDate, TimeZoneInfo zone) {
      return DayStartUtc(new DateTime(localDate.Year, localDate.Month, 1), zone);
    }
  }
}
