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

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>How a drive is doing, worst last.</summary>
  public enum DriveWearVerdict {
    /// <summary>Not enough days yet to know the pace, and nothing wrong.</summary>
    Learning,
    Good,
    Watch,
    Worse
  }

  /// <summary>Where the endurance in a forecast comes from.</summary>
  public enum EnduranceSource {
    /// <summary>No forecast possible: neither a wear indicator nor a capacity.</summary>
    None,
    /// <summary>The wear indicator moved while it was watched: writes per 1 % measured on this drive.</summary>
    Measured,
    /// <summary>The drive's own wear indicator against everything written so far.</summary>
    WearIndicator,
    /// <summary>A typical endurance for drives of this capacity.</summary>
    Typical
  }

  public enum DriveFindingKind {
    Good,
    Note,
    Watch,
    Worse
  }

  /// <summary>One plain sentence about a drive.</summary>
  public sealed class DriveWearFinding {

    internal DriveWearFinding(DriveFindingKind kind, string key, string message) {
      Kind = kind;
      Key = key;
      Message = message;
    }

    public DriveFindingKind Kind { get; }

    /// <summary>A stable identifier, such as "media-errors-rising".</summary>
    public string Key { get; }

    public string Message { get; }
  }

  /// <summary>Writes on one day, for the chart.</summary>
  public readonly struct DriveWritePoint {

    public DriveWritePoint(DateTime date, double gigabytes) {
      Date = date;
      Gigabytes = gigabytes;
    }

    public DateTime Date { get; }

    /// <summary>GB written that day (NaN when not known).</summary>
    public double Gigabytes { get; }
  }

  /// <summary>What was learned about one solid state drive, and its forecast.</summary>
  public sealed class DriveWear {

    internal DriveWear() { }

    public string Id { get; internal set; } = "";
    public string Name { get; internal set; } = "";
    public bool IsPresent { get; internal set; }
    public DateTime LastSeenUtc { get; internal set; }
    public DateTime FirstDate { get; internal set; }
    public int DaysRecorded { get; internal set; }

    /// <summary>Decimal GB, NaN when unknown.</summary>
    public double CapacityGigabytes { get; internal set; } = double.NaN;

    // The latest readings; NaN where the drive does not report them.
    public double WrittenGigabytes { get; internal set; } = double.NaN;
    public double LifeRemaining { get; internal set; } = double.NaN;
    public double UsedPercent { get; internal set; } = double.NaN;
    public double Spare { get; internal set; } = double.NaN;
    public double SpareThreshold { get; internal set; } = double.NaN;
    public double MediaErrors { get; internal set; } = double.NaN;
    public double UnsafeShutdowns { get; internal set; } = double.NaN;
    public double ThrottleEvents { get; internal set; } = double.NaN;
    public double PowerOnHours { get; internal set; } = double.NaN;
    public double MaxTemperatureToday { get; internal set; } = double.NaN;

    /// <summary>Changes over the last 30 days (or since first seen); NaN when unknown.</summary>
    public double MediaErrorsRecent { get; internal set; } = double.NaN;
    public double UnsafeShutdownsRecent { get; internal set; } = double.NaN;
    public double ThrottleEventsRecent { get; internal set; } = double.NaN;

    /// <summary>GB a day over the last 30 days, NaN until two days are known.</summary>
    public double Rate30 { get; internal set; } = double.NaN;
    public int Rate30Days { get; internal set; }
    /// <summary>GB a day over the last 90 days.</summary>
    public double Rate90 { get; internal set; } = double.NaN;
    public int Rate90Days { get; internal set; }

    /// <summary>The pace the forecast uses, GB a day, NaN while unknown.</summary>
    public double Pace { get; internal set; } = double.NaN;
    /// <summary>The days behind <see cref="Pace"/>.</summary>
    public int PaceDays { get; internal set; }

    public bool HasPace {
      get { return !double.IsNaN(Pace); }
    }

    /// <summary>True when almost nothing was written lately (under 0.1 GB a day).</summary>
    public bool IsIdle {
      get { return HasPace && Pace < DriveWearEvaluator.IdlePace; }
    }

    /// <summary>True while the pace rests on less than a week.</summary>
    public bool PaceIsEarly {
      get { return HasPace && PaceDays < DriveWearEvaluator.SettledPaceDays; }
    }

    public EnduranceSource Source { get; internal set; }

    /// <summary>The rated endurance in GB written, NaN when unknown.</summary>
    public double EnduranceGigabytes { get; internal set; } = double.NaN;
    /// <summary>Endurance left in GB written.</summary>
    public double RemainingGigabytes { get; internal set; } = double.NaN;
    /// <summary>GB written per 1 % of wear (Measured and WearIndicator).</summary>
    public double GigabytesPerPercent { get; internal set; } = double.NaN;
    /// <summary>The typical endurance used (Typical), decimal TB.</summary>
    public double TypicalTerabytes { get; internal set; } = double.NaN;
    /// <summary>The capacity class of the typical figure, decimal GB.</summary>
    public double TypicalClassGigabytes { get; internal set; } = double.NaN;

    /// <summary>Years until the rated endurance is used up at the pace, NaN when unknown.</summary>
    public double YearsLeft { get; internal set; } = double.NaN;

    public DriveWearVerdict Verdict { get; internal set; }

    /// <summary>The forecast in one sentence.</summary>
    public string Forecast { get; internal set; } = "";

    /// <summary>What the forecast rests on, in one sentence.</summary>
    public string Basis { get; internal set; } = "";

    public IReadOnlyList<DriveWearFinding> Findings { get; internal set; } = Array.Empty<DriveWearFinding>();

    /// <summary>GB written per day, oldest first, for the last 90 days with data.</summary>
    public IReadOnlyList<DriveWritePoint> Daily { get; internal set; } = Array.Empty<DriveWritePoint>();
  }

  /// <summary>The drive wear forecast for every solid state drive seen.</summary>
  public sealed class DriveWearReport {

    internal DriveWearReport() { }

    public DateTime GeneratedUtc { get; internal set; }
    public bool Enabled { get; internal set; }
    public string? LoadProblem { get; internal set; }
    public IReadOnlyList<DriveWear> Drives { get; internal set; } = Array.Empty<DriveWear>();

    /// <summary>The worst verdict of the drives present (Learning when none).</summary>
    public DriveWearVerdict Verdict {
      get {
        DriveWearVerdict worst = DriveWearVerdict.Learning;
        foreach (DriveWear d in Drives)
          if (d.IsPresent && d.Verdict > worst)
            worst = d.Verdict;
        return worst;
      }
    }

    public DriveWear? Find(string id) {
      foreach (DriveWear d in Drives)
        if (d.Id == id)
          return d;
      return null;
    }
  }

  /// <summary>Turns the daily rows into rates, a forecast, a verdict and sentences.</summary>
  internal static class DriveWearEvaluator {

    /// <summary>A pace from fewer days is shown as an early estimate.</summary>
    public const int SettledPaceDays = 7;

    /// <summary>The window for "recent" changes of the error counters.</summary>
    public const int RecentDays = 30;

    /// <summary>Below this, writes are "almost nothing", GB a day.</summary>
    public const double IdlePace = 0.1;

    /// <summary>Typical consumer endurance per capacity class: decimal GB → decimal TB written.</summary>
    internal static readonly (double Gigabytes, double Terabytes)[] TypicalEndurance = {
      (128, 75), (256, 150), (512, 300), (1000, 600), (2000, 1200), (4000, 2400), (8000, 4800)
    };

    /// <summary>GiB (what the drive sensors call GB) per decimal TB.</summary>
    internal const double GigabytesPerTerabyte = 1e12 / 1073741824.0;

    /// <summary>The typical class for a capacity, or null when too small to say.</summary>
    internal static (double Gigabytes, double Terabytes)? TypicalFor(double capacity) {
      if (double.IsNaN(capacity) || capacity < 100)
        return null;
      foreach ((double gb, double tb) in TypicalEndurance)
        if (capacity <= gb * 1.1)
          return (gb, tb);
      (double lastGb, double lastTb) = TypicalEndurance[TypicalEndurance.Length - 1];
      return (capacity, lastTb * capacity / lastGb);
    }

    public static DriveWearReport Evaluate(DriveWearHistory history, ICollection<string> present, DateTime today,
      DateTime nowUtc, bool enabled, string? loadProblem) {
      List<DriveWear> drives = new List<DriveWear>();
      foreach (DriveRecord record in history.Drives)
        drives.Add(EvaluateDrive(record, present.Contains(record.Id), today));
      // Drives present first, the most serious first, then by name.
      drives.Sort((a, b) => a.IsPresent != b.IsPresent ? (a.IsPresent ? -1 : 1)
        : a.Verdict != b.Verdict ? b.Verdict.CompareTo(a.Verdict)
        : string.Compare(a.Name, b.Name, StringComparison.CurrentCulture));
      return new DriveWearReport {
        GeneratedUtc = nowUtc,
        Enabled = enabled,
        LoadProblem = loadProblem,
        Drives = drives
      };
    }

    internal static DriveWear EvaluateDrive(DriveRecord record, bool isPresent, DateTime today) {
      DriveWear d = new DriveWear {
        Id = record.Id,
        Name = record.Name,
        IsPresent = isPresent,
        LastSeenUtc = record.LastSeenUtc,
        FirstDate = record.Days.Count > 0 ? record.Days[0].Date : record.FirstSeen,
        DaysRecorded = record.Days.Count,
        CapacityGigabytes = record.CapacityGigabytes
      };
      List<DriveDay> days = record.Days;
      d.WrittenGigabytes = Latest(days, x => x.Written);
      d.LifeRemaining = Latest(days, x => x.Life);
      d.UsedPercent = double.IsNaN(d.LifeRemaining) ? double.NaN : 100 - d.LifeRemaining;
      d.Spare = Latest(days, x => x.Spare);
      d.SpareThreshold = Latest(days, x => x.SpareThreshold);
      d.MediaErrors = Latest(days, x => x.MediaErrors);
      d.UnsafeShutdowns = Latest(days, x => x.UnsafeShutdowns);
      d.ThrottleEvents = Latest(days, x => x.ThrottleEvents);
      d.PowerOnHours = Latest(days, x => x.PowerOnHours);
      if (days.Count > 0 && days[days.Count - 1].Date == today)
        d.MaxTemperatureToday = days[days.Count - 1].MaxTemperature;
      d.MediaErrorsRecent = Change(days, x => x.MediaErrors, today);
      d.UnsafeShutdownsRecent = Change(days, x => x.UnsafeShutdowns, today);
      d.ThrottleEventsRecent = Change(days, x => x.ThrottleEvents, today);

      (d.Rate30, d.Rate30Days) = Rate(days, today, 30);
      (d.Rate90, d.Rate90Days) = Rate(days, today, 90);
      // The longer window once it has a month behind it: steadier.
      if (!double.IsNaN(d.Rate90) && d.Rate90Days >= 30) {
        d.Pace = d.Rate90;
        d.PaceDays = d.Rate90Days;
      } else if (!double.IsNaN(d.Rate30)) {
        d.Pace = d.Rate30;
        d.PaceDays = d.Rate30Days;
      }

      Endurance(record, d);
      if (!double.IsNaN(d.RemainingGigabytes) && d.HasPace && d.Pace >= IdlePace)
        d.YearsLeft = d.RemainingGigabytes / d.Pace / 365.25;

      d.Daily = Daily(days, today);
      List<DriveWearFinding> findings = new List<DriveWearFinding>();
      d.Verdict = Judge(d, findings);
      d.Findings = findings;
      d.Forecast = DriveWearText.Forecast(d);
      d.Basis = DriveWearText.Basis(d);
      return d;
    }

    private static double Latest(List<DriveDay> days, Func<DriveDay, double> field) {
      for (int i = days.Count - 1; i >= 0; i--) {
        double v = field(days[i]);
        if (!double.IsNaN(v))
          return v;
      }
      return double.NaN;
    }

    /// <summary>How much a counter rose over the last <see cref="RecentDays"/> (or since first seen).</summary>
    internal static double Change(List<DriveDay> days, Func<DriveDay, double> field, DateTime today) {
      double now = Latest(days, field);
      if (double.IsNaN(now))
        return double.NaN;
      DateTime from = today.AddDays(-RecentDays);
      double before = double.NaN;
      // The last value on or before the window start, else the first one inside it.
      for (int i = 0; i < days.Count; i++) {
        double v = field(days[i]);
        if (double.IsNaN(v))
          continue;
        if (days[i].Date <= from || double.IsNaN(before))
          before = v;
        if (days[i].Date > from)
          break;
      }
      return double.IsNaN(before) ? double.NaN : Math.Max(0, now - before);
    }

    /// <summary>GB a day over a window ending at the latest reading, with the days it spans.</summary>
    internal static (double Rate, int Days) Rate(List<DriveDay> days, DateTime today, int window) {
      int end = -1;
      for (int i = days.Count - 1; i >= 0; i--)
        if (!double.IsNaN(days[i].Written)) {
          end = i;
          break;
        }
      if (end < 0)
        return (double.NaN, 0);
      DateTime from = days[end].Date.AddDays(-window);
      int start = -1;
      for (int i = 0; i < end; i++) {
        if (double.IsNaN(days[i].Written))
          continue;
        if (days[i].Date <= from || start < 0)
          start = i;
        if (days[i].Date >= from)
          break;
      }
      if (start < 0)
        return (double.NaN, 0);
      int span = (int)Math.Round((days[end].Date - days[start].Date).TotalDays);
      double written = days[end].Written - days[start].Written;
      if (span < 1 || written < 0)
        return (double.NaN, 0);
      return (written / span, span);
    }

    private static void Endurance(DriveRecord record, DriveWear d) {
      double written = d.WrittenGigabytes;
      double life = d.LifeRemaining;
      // Measured: the indicator moved at least one step while watched.
      if (record.Steps.Count >= 2 && !double.IsNaN(life)) {
        WearStep first = record.Steps[0], last = record.Steps[record.Steps.Count - 1];
        double drop = first.Life - last.Life;
        double moved = last.Written - first.Written;
        if (drop >= 1 && moved > 0) {
          d.Source = EnduranceSource.Measured;
          d.GigabytesPerPercent = moved / drop;
          d.EnduranceGigabytes = d.GigabytesPerPercent * 100;
          d.RemainingGigabytes = d.GigabytesPerPercent * Math.Max(0, life);
          return;
        }
      }
      // The indicator against the lifetime writes. It counts whole percent,
      // so a reading of n means somewhere in [n, n+1): take the middle.
      if (!double.IsNaN(life) && !double.IsNaN(written) && written > 0 && d.UsedPercent >= 1) {
        d.Source = EnduranceSource.WearIndicator;
        d.GigabytesPerPercent = written / (d.UsedPercent + 0.5);
        d.EnduranceGigabytes = d.GigabytesPerPercent * 100;
        d.RemainingGigabytes = d.GigabytesPerPercent * Math.Max(0, life);
        return;
      }
      (double Gigabytes, double Terabytes)? typical = TypicalFor(record.CapacityGigabytes);
      if (typical.HasValue && !double.IsNaN(written)) {
        d.Source = EnduranceSource.Typical;
        d.TypicalClassGigabytes = typical.Value.Gigabytes;
        d.TypicalTerabytes = typical.Value.Terabytes;
        d.EnduranceGigabytes = typical.Value.Terabytes * GigabytesPerTerabyte;
        d.RemainingGigabytes = Math.Max(0, d.EnduranceGigabytes - written);
      }
    }

    private static IReadOnlyList<DriveWritePoint> Daily(List<DriveDay> days, DateTime today) {
      List<DriveWritePoint> points = new List<DriveWritePoint>();
      DateTime from = today.AddDays(-90);
      double previous = double.NaN;
      foreach (DriveDay day in days) {
        double written = double.IsNaN(previous) || double.IsNaN(day.Written) ? double.NaN
          : Math.Max(0, day.Written - previous);
        if (!double.IsNaN(day.Written))
          previous = day.Written;
        if (day.Date > from)
          points.Add(new DriveWritePoint(day.Date, written));
      }
      return points;
    }

    private static DriveWearVerdict Judge(DriveWear d, List<DriveWearFinding> findings) {
      DriveWearVerdict verdict = DriveWearVerdict.Good;
      void Add(DriveFindingKind kind, string key, string message) {
        findings.Add(new DriveWearFinding(kind, key, message));
        if (kind == DriveFindingKind.Worse && verdict < DriveWearVerdict.Worse)
          verdict = DriveWearVerdict.Worse;
        else if (kind == DriveFindingKind.Watch && verdict < DriveWearVerdict.Watch)
          verdict = DriveWearVerdict.Watch;
      }
      CultureInfo c = CultureInfo.CurrentCulture;

      if (!double.IsNaN(d.MediaErrorsRecent) && d.MediaErrorsRecent > 0)
        Add(DriveFindingKind.Worse, "media-errors-rising", string.Format(c, TrNFormat((long)Math.Round(d.MediaErrorsRecent),
          "{0} new media error in the last {1} days ({2} in total). The drive could not read some data back. Back up " +
          "what matters now, and consider replacing it.",
          "{0} new media errors in the last {1} days ({2} in total). The drive could not read some data back. Back up " +
          "what matters now, and consider replacing it."),
          d.MediaErrorsRecent.ToString("0", c), RecentDays.ToString(c), d.MediaErrors.ToString("0", c)));
      else if (d.MediaErrors > 0)
        Add(DriveFindingKind.Watch, "media-errors", string.Format(c, TrNFormat((long)Math.Round(d.MediaErrors),
          "{0} media error over the drive's life, none new lately. Worth keeping backups current.",
          "{0} media errors over the drive's life, none new lately. Worth keeping backups current."),
          d.MediaErrors.ToString("0", c)));

      if (!double.IsNaN(d.Spare) && !double.IsNaN(d.SpareThreshold) && d.SpareThreshold > 0) {
        if (d.Spare <= d.SpareThreshold)
          Add(DriveFindingKind.Worse, "spare-exhausted", TrF("Spare blocks are down to {0} %, at the drive's own limit " +
            "of {1} %. Replace it soon.", d.Spare.ToString("0", c), d.SpareThreshold.ToString("0", c)));
        else if (d.Spare <= d.SpareThreshold + 10)
          Add(DriveFindingKind.Watch, "spare-low", TrF("Spare blocks are down to {0} %, close to the drive's limit of {1} %.",
            d.Spare.ToString("0", c), d.SpareThreshold.ToString("0", c)));
      }

      if (!double.IsNaN(d.LifeRemaining)) {
        if (d.LifeRemaining <= 5)
          Add(DriveFindingKind.Worse, "life-low", TrF("The drive's wear indicator is at {0} % used. It may keep working " +
            "past 100 %, but keep backups current and plan a replacement.", d.UsedPercent.ToString("0", c)));
        else if (d.LifeRemaining <= 20)
          Add(DriveFindingKind.Watch, "life-low", TrF("The drive's wear indicator is at {0} % used.",
            d.UsedPercent.ToString("0", c)));
      }

      if (!double.IsNaN(d.YearsLeft) && d.YearsLeft < 3 && (!d.PaceIsEarly || d.YearsLeft < 1))
        Add(DriveFindingKind.Watch, "endurance-soon", TrF("At this pace the rated endurance is used up in {0}.",
          DriveWearText.Duration(d.YearsLeft)));

      if (d.UnsafeShutdownsRecent >= 1)
        Add(DriveFindingKind.Note, "unsafe-shutdowns", string.Format(c, TrNFormat((long)Math.Round(d.UnsafeShutdownsRecent),
          "{0} unsafe shutdown in the last {1} days: power cuts or forced restarts. Each can lose what was being " +
          "written at that moment.",
          "{0} unsafe shutdowns in the last {1} days: power cuts or forced restarts. Each can lose what was being " +
          "written at that moment."), d.UnsafeShutdownsRecent.ToString("0", c), RecentDays.ToString(c)));

      if (d.ThrottleEventsRecent >= 1)
        Add(d.ThrottleEventsRecent >= 50 ? DriveFindingKind.Watch : DriveFindingKind.Note, "thermal-throttling",
          TrF("It slowed itself down {0} in the last {1} days because it got too hot. A heatsink or more airflow helps.",
            DriveWearText.Times(d.ThrottleEventsRecent), RecentDays.ToString(c)));

      if (verdict == DriveWearVerdict.Good) {
        bool noErrors = !double.IsNaN(d.MediaErrors);
        string health = double.IsNaN(d.Spare)
          ? (noErrors ? Tr("No media errors.") : Tr("No warnings."))
          : noErrors ? TrF("No media errors, spare at {0} %.", d.Spare.ToString("0", c))
            : TrF("No warnings, spare at {0} %.", d.Spare.ToString("0", c));
        Add(DriveFindingKind.Good, "healthy", health);
        if (!d.HasPace)
          verdict = DriveWearVerdict.Learning;
      }
      return verdict;
    }
  }

  /// <summary>The plain sentences of the drive wear forecast.</summary>
  public static class DriveWearText {

    private static CultureInfo C {
      get { return CultureInfo.CurrentCulture; }
    }

    internal static string Times(double n) {
      return Math.Round(n) == 1 ? Tr("once") : Math.Round(n) == 2 ? Tr("twice")
        : string.Format(C, TrNFormat((long)Math.Round(n), "{0} time", "{0} times"), n.ToString("0", C));
    }

    /// <summary>GB a day as a short figure: "38 GB", "0.4 GB", "1.2 TB".</summary>
    public static string PerDay(double gigabytes) {
      if (double.IsNaN(gigabytes))
        return "–";
      if (gigabytes >= 1000)
        return Terabytes(gigabytes);
      return gigabytes.ToString(gigabytes < 10 ? "0.0" : "0", C) + " GB";
    }

    /// <summary>GB (as the drive reports them) in decimal TB: "61 TB", "2.4 TB".</summary>
    public static string Terabytes(double gigabytes) {
      if (double.IsNaN(gigabytes))
        return "–";
      double tb = gigabytes / DriveWearEvaluator.GigabytesPerTerabyte;
      if (tb < 1)
        return gigabytes.ToString("0", C) + " GB";
      return tb.ToString(tb < 10 ? "0.0" : "#,0", C) + " TB";
    }

    /// <summary>A decimal capacity as sold: "1 TB", "512 GB".</summary>
    public static string Capacity(double gigabytes) {
      if (double.IsNaN(gigabytes))
        return "";
      return gigabytes >= 1000 ? (gigabytes / 1000).ToString("0.#", C) + " TB" : gigabytes.ToString("0", C) + " GB";
    }

    /// <summary>"about 41 years", "about 8 months", "well over 100 years".</summary>
    public static string Duration(double years) {
      if (double.IsNaN(years))
        return "";
      return Duration(years, false);
    }

    /// <summary>"about 41 more years" when <paramref name="more"/>; months and "less than a month" stay as they are.</summary>
    private static string Duration(double years, bool more) {
      if (double.IsNaN(years))
        return "";
      if (years >= 100)
        return more ? Tr("well over 100 more years") : Tr("well over 100 years");
      if (years < 1.0 / 12)
        return Tr("less than a month");
      if (years < 1) {
        int months = Math.Max(1, (int)Math.Round(years * 12));
        return string.Format(C, TrNFormat(months, "about {0} month", "about {0} months"), months.ToString(C));
      }
      if (years < 3) {
        string text = years.ToString("0.#", C);
        if (Math.Round(years, 1) == 1)
          return more ? Tr("about 1 more year") : Tr("about 1 year");
        return string.Format(C, more ? TrC("decimal", "about {0} more years") : TrC("decimal", "about {0} years"), text);
      }
      long whole = (long)Math.Round(years);
      return string.Format(C, more ? TrNFormat(whole, "about {0} more year", "about {0} more years")
        : TrNFormat(whole, "about {0} year", "about {0} years"), Math.Round(years).ToString("0", C));
    }

    internal static string Forecast(DriveWear d) {
      if (!double.IsNaN(d.LifeRemaining) && d.LifeRemaining <= 0)
        return Tr("The drive's wear indicator is past its rated endurance. It may keep working, but keep backups current.");
      if (!d.HasPace) {
        string so = d.WrittenGigabytes > 0 ? " " + (double.IsNaN(d.UsedPercent)
          ? TrF("So far {0} written.", Terabytes(d.WrittenGigabytes))
          : TrF("So far {0} written, {1} % of its rated life used.", Terabytes(d.WrittenGigabytes),
            d.UsedPercent.ToString("0", C))) : "";
        return Tr("Learning how much you write: the forecast appears after the second day.") + so;
      }
      if (d.Pace < DriveWearEvaluator.IdlePace)
        return Tr("Almost nothing was written lately, so the drive is hardly wearing at all.");
      string pace = PerDay(d.Pace);
      if (d.Source == EnduranceSource.None || double.IsNaN(d.YearsLeft))
        return TrF("At your pace of {0} a day. The drive does not report its wear or its size, so there is no forecast.", pace);
      string sentence = d.YearsLeft < 1
        ? TrF("At your pace of {0} a day, this drive's rated endurance is used up in {1}.", pace, Duration(d.YearsLeft))
        : TrF("At your pace of {0} a day, this drive's rated endurance lasts {1}.", pace, Duration(d.YearsLeft, true));
      return sentence + (d.PaceIsEarly ? " " + string.Format(C, TrNFormat(d.PaceDays, "An early estimate, from {0} day.",
        "An early estimate, from {0} days."), d.PaceDays.ToString("0", C)) : "");
    }

    internal static string Basis(DriveWear d) {
      switch (d.Source) {
        case EnduranceSource.Measured:
          return TrF("Measured on this drive: each 1 % of wear took {0} of writes, so its rated life is about {1}.",
            Terabytes(d.GigabytesPerPercent), Terabytes(d.EnduranceGigabytes));
        case EnduranceSource.WearIndicator:
          return TrF("From the drive's own wear indicator: {0} % used after {1} written, about {2} in all.",
            d.UsedPercent.ToString("0", C), Terabytes(d.WrittenGigabytes), Terabytes(d.EnduranceGigabytes));
        case EnduranceSource.Typical:
          return double.IsNaN(d.LifeRemaining)
            ? TrF("Based on a typical {0} TB written for {1} drives; the drive does not report its own wear.",
              d.TypicalTerabytes.ToString("0", C), Capacity(d.TypicalClassGigabytes))
            : TrF("Based on a typical {0} TB written for {1} drives; the drive's own wear indicator still reads 0 % used.",
              d.TypicalTerabytes.ToString("0", C), Capacity(d.TypicalClassGigabytes));
        default:
          return "";
      }
    }

    /// <summary>"Good", "Watch", "Worse", "Learning".</summary>
    public static string Verdict(DriveWearVerdict verdict) {
      return verdict.ToString();
    }
  }
}
