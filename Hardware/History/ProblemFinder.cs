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
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.History {

  /// <summary>What a finding is about.</summary>
  public enum ProblemKind {
    /// <summary>A temperature at the same load moved after a change.</summary>
    TemperatureAfterChange,
    /// <summary>Power at the same load moved after a change.</summary>
    PowerAfterChange,
    /// <summary>A drive's media error count started to rise.</summary>
    DriveErrorsRising,
    /// <summary>Benchmark scores moved after a change.</summary>
    BenchmarkAfterChange,
    /// <summary>Windows began reporting hardware errors.</summary>
    HardwareErrorsStarted,
    /// <summary>Windows restarted unexpectedly or stopped with an error several times lately.</summary>
    RepeatedCrashes
  }

  /// <summary>
  /// One sentence of the problem timeline, with what it rests on. Findings
  /// are only made when the data is broad enough (see <see cref="ProblemFinder"/>);
  /// a finding never says a part is faulty, only what changed and when.
  /// </summary>
  public sealed class ProblemFinding {
    public string Id { get; internal set; } = "";
    public ProblemKind Kind { get; internal set; }

    /// <summary>"The graphics card runs 6 °C warmer at the same load since the driver update on 3 Mar."</summary>
    public string Sentence { get; internal set; } = "";

    /// <summary>A finding about a hot spot sensor (merged into the core's finding).</summary>
    internal bool HotSpot { get; set; }

    /// <summary>"cpu", "gpu", "drive", "system".</summary>
    public string? Part { get; internal set; }
    public string? Component { get; internal set; }

    /// <summary>From when it applies.</summary>
    public DateTime SinceUtc { get; internal set; }

    /// <summary>The timeline event it follows (a driver update, a BIOS update), or null.</summary>
    public string? CauseKey { get; internal set; }
    public TimelineEventKind? CauseKind { get; internal set; }

    public HistoryConfidence Confidence { get; internal set; }

    /// <summary>True for a change for the worse (warmer, slower, errors); false for one for the better.</summary>
    public bool IsConcern { get; internal set; }

    /// <summary>The size of the change in <see cref="Unit"/> (°C, W, %, errors).</summary>
    public double Change { get; internal set; }
    public string Unit { get; internal set; } = "";

    /// <summary>Numbers, dates and sample counts behind the sentence.</summary>
    public IReadOnlyList<string> Evidence { get; internal set; } = Array.Empty<string>();

    /// <summary>What the finding cannot tell.</summary>
    public IReadOnlyList<string> Limits { get; internal set; } = Array.Empty<string>();
  }

  /// <summary>A drive's media error counter per day, from drive-wear.json.</summary>
  public sealed class DriveErrorSeries {
    public DriveErrorSeries(string name, IReadOnlyList<(DateTime Date, double MediaErrors)> days) {
      Name = name;
      Days = days;
    }

    public string Name { get; }

    /// <summary>The counter at the end of each recorded day, oldest first.</summary>
    public IReadOnlyList<(DateTime Date, double MediaErrors)> Days { get; }

    /// <summary>Reads every drive from the drive wear history in the data folder; empty when there is none.</summary>
    public static List<DriveErrorSeries> Read(string dataDirectory) {
      List<DriveErrorSeries> result = new List<DriveErrorSeries>();
      DriveWearHistory? history = HealthFile.Read(Path.Combine(dataDirectory, DriveWearService.FileName),
        "drive wear history", DriveWearHistory.Deserialize, out _);
      if (history == null)
        return result;
      foreach (DriveRecord drive in history.Drives) {
        List<(DateTime, double)> days = new List<(DateTime, double)>();
        foreach (DriveDay day in drive.Days)
          if (!double.IsNaN(day.MediaErrors))
            days.Add((day.Date, day.MediaErrors));
        if (days.Count > 0)
          result.Add(new DriveErrorSeries(drive.Name, days));
      }
      return result;
    }
  }

  /// <summary>
  /// The rules of the problem timeline. Each looks at the timeline and the
  /// long history and makes a finding only on broad enough data:
  /// <list type="bullet">
  /// <item>Temperature or power at the same load, two weeks before against
  /// up to two weeks after a BIOS, microcode, memory or graphics driver
  /// change: at least an hour of steady readings on two days on each side
  /// in a band, a change of at least 3 °C (or 10 % and 5 W) that is larger
  /// than the usual spread, in two bands or with high confidence in one.</item>
  /// <item>Drive media errors: the counter rose on at least two days in the
  /// last 60.</item>
  /// <item>Benchmarks: at least two runs before and two after a change, a
  /// difference of 5 % or more and larger than the runs' own spread.</item>
  /// <item>Windows hardware errors: at least three on two days in the last
  /// 30 days, after at least 30 quiet days on the timeline.</item>
  /// <item>Crashes: three or more unexpected restarts or stop errors in 14 days.</item>
  /// </list>
  /// </summary>
  public static class ProblemFinder {

    public static readonly TimeSpan ChangeWindow = TimeSpan.FromDays(14);
    public static readonly TimeSpan MinimumSide = TimeSpan.FromDays(2);
    public static readonly TimeSpan Settle = TimeSpan.FromHours(1);
    public static readonly TimeSpan LookBack = TimeSpan.FromDays(120);

    public const double ChangeMinutes = 60;
    public const int ChangeDays = 2;
    public const double TemperatureThreshold = 3;
    public const double PowerFraction = 0.10;
    public const double PowerWatts = 5;
    public const double BenchmarkFraction = 0.05;

    /// <summary>Every finding, most recent first.</summary>
    public static List<ProblemFinding> Find(IReadOnlyList<TimelineEvent> events, LongHistoryService? history,
      IReadOnlyList<DriveErrorSeries>? drives, DateTime nowUtc, bool fahrenheit) {
      List<ProblemFinding> findings = new List<ProblemFinding>();
      List<TimelineEvent> sorted = new List<TimelineEvent>(events);
      sorted.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));
      if (history != null)
        AfterChange(sorted, history, nowUtc, fahrenheit, findings);
      if (drives != null)
        DriveErrors(drives, nowUtc, findings);
      Benchmarks(sorted, nowUtc, findings);
      HardwareErrors(sorted, nowUtc, findings);
      Crashes(sorted, nowUtc, findings);
      foreach (ProblemFinding f in findings)
        f.Evidence = new List<string>(f.Evidence).FindAll(line => line.Length > 0);
      findings.Sort((a, b) => b.SinceUtc.CompareTo(a.SinceUtc));
      return findings;
    }

    private static bool AffectsCpu(TimelineEventKind kind) {
      return kind == TimelineEventKind.BiosUpdated || kind == TimelineEventKind.MicrocodeChanged ||
        kind == TimelineEventKind.MemoryChanged;
    }

    /// <summary>Changes this close together are one update (a BIOS brings its microcode).</summary>
    public static readonly TimeSpan SameUpdate = TimeSpan.FromHours(6);

    /// <summary>True when another change of the kind <paramref name="relevant"/> accepts came shortly before: then it leads.</summary>
    private static bool Follows(TimelineEvent change, List<TimelineEvent> events, Func<TimelineEvent, bool> relevant) {
      foreach (TimelineEvent other in events)
        if (other != change && relevant(other) && other.TimeUtc <= change.TimeUtc &&
          change.TimeUtc - other.TimeUtc <= SameUpdate && (other.TimeUtc < change.TimeUtc ||
          string.CompareOrdinal(other.Key, change.Key) < 0))
          return true;
      return false;
    }

    /// <summary>The changes that came with <paramref name="change"/> (within a few hours after it).</summary>
    private static List<TimelineEvent> Companions(TimelineEvent change, List<TimelineEvent> events,
      Func<TimelineEvent, bool> relevant) {
      List<TimelineEvent> list = new List<TimelineEvent>();
      foreach (TimelineEvent other in events)
        if (other != change && relevant(other) && other.TimeUtc >= change.TimeUtc &&
          other.TimeUtc - change.TimeUtc <= SameUpdate && !Follows(change, events, relevant))
          list.Add(other);
      return list;
    }

    private static string WithCompanions(List<TimelineEvent> companions) {
      List<string> parts = new List<string>();
      foreach (TimelineEvent c in companions)
        parts.Add(HistoryText.ChangeName(c.Kind) + (c.Detail != null ? " (" + c.Detail + ")" : ""));
      return TrF("Together with {0}.", string.Join(" " + Tr("and") + " ", parts));
    }

    // ---- temperature and power after a change ---------------------------------------

    private static void AfterChange(List<TimelineEvent> events, LongHistoryService history, DateTime nowUtc,
      bool fahrenheit, List<ProblemFinding> findings) {
      IReadOnlyList<HistorySeriesInfo> series = history.Series;
      for (int i = 0; i < events.Count; i++) {
        TimelineEvent change = events[i];
        bool cpu = AffectsCpu(change.Kind);
        bool gpu = change.Kind == TimelineEventKind.DriverUpdated;
        if ((!cpu && !gpu) || change.TimeUtc < nowUtc - LookBack || nowUtc - change.TimeUtc < MinimumSide + Settle)
          continue;
        string part = cpu ? "cpu" : "gpu";
        Func<TimelineEvent, bool> relevant = o => cpu ? AffectsCpu(o.Kind) : o.Kind == TimelineEventKind.DriverUpdated;
        if (Follows(change, events, relevant))
          continue;   // part of an earlier update, which speaks for both
        List<TimelineEvent> companions = Companions(change, events, relevant);
        // The windows stop at the neighbouring changes of the same part, so a
        // difference is not pinned on the wrong one.
        DateTime beforeFrom = change.TimeUtc - ChangeWindow, afterTo = Min(nowUtc, change.TimeUtc + ChangeWindow);
        foreach (TimelineEvent other in events) {
          if (other == change || !relevant(other) || companions.Contains(other))
            continue;
          if (other.TimeUtc < change.TimeUtc && other.TimeUtc + Settle > beforeFrom)
            beforeFrom = other.TimeUtc + Settle;
          if (other.TimeUtc > change.TimeUtc && other.TimeUtc < afterTo)
            afterTo = other.TimeUtc;
        }
        DateTime beforeTo = change.TimeUtc, afterFrom = change.TimeUtc + Settle;
        if (beforeTo - beforeFrom < MinimumSide || afterTo - afterFrom < MinimumSide)
          continue;

        HistoryTier tier = beforeFrom >= LongHistoryStore.TierCutoff(HistoryTier.Minute, nowUtc, history.RetentionDays)
          ? HistoryTier.Minute : HistoryTier.Quarter;
        int gpuSeries = 0;
        foreach (HistorySeriesInfo s in series)
          if (s.Part == "gpu" && s.SensorType == SensorType.Temperature &&
            s.Name.IndexOf("hot", StringComparison.OrdinalIgnoreCase) < 0)
            gpuSeries++;
        List<ProblemFinding> found = new List<ProblemFinding>();
        foreach (HistorySeriesInfo s in series) {
          if (s.Part != part || (s.SensorType != SensorType.Temperature && s.SensorType != SensorType.Power) ||
            s.Load == null)
            continue;
          if (gpu && gpuSeries > 1 && change.Component != null && s.HardwareName != change.Component)
            continue;
          List<HistoryAnalysis.Banded>? banded = history.ReadBanded(s, beforeFrom, afterTo, tier);
          if (banded == null)
            continue;
          ProblemFinding? f = CompareSides(s, change, banded, beforeFrom, beforeTo, afterFrom, afterTo, tier,
            nowUtc, fahrenheit);
          if (f != null) {
            if (companions.Count > 0)
              f.Evidence = new List<string>(f.Evidence) { WithCompanions(companions) };
            found.Add(f);
          }
        }
        Merge(found, findings);
      }
    }

    /// <summary>
    /// One finding per part and kind: a hot spot that moved with the core is
    /// a line of the core's evidence, not a second sentence.
    /// </summary>
    private static void Merge(List<ProblemFinding> found, List<ProblemFinding> findings) {
      foreach (ProblemKind kind in new[] { ProblemKind.TemperatureAfterChange, ProblemKind.PowerAfterChange }) {
        List<ProblemFinding> same = found.FindAll(f => f.Kind == kind);
        if (same.Count == 0)
          continue;
        ProblemFinding main = same.Find(f => !f.HotSpot) ?? same[0];
        List<string> evidence = new List<string>(main.Evidence);
        foreach (ProblemFinding other in same)
          if (other != main)
            evidence.Add(TrF("Also: {0}", other.Sentence));
        main.Evidence = evidence;
        findings.Add(main);
      }
    }

    private static DateTime Min(DateTime a, DateTime b) {
      return a < b ? a : b;
    }

    internal static ProblemFinding? CompareSides(HistorySeriesInfo s, TimelineEvent change,
      List<HistoryAnalysis.Banded> banded, DateTime beforeFrom, DateTime beforeTo, DateTime afterFrom,
      DateTime afterTo, HistoryTier tier, DateTime nowUtc, bool fahrenheit) {
      bool temperature = s.SensorType == SensorType.Temperature;
      List<(LoadBand Band, LoadBandStatistics Before, LoadBandStatistics After, double Change, HistoryConfidence Confidence)> agreeing =
        new List<(LoadBand, LoadBandStatistics, LoadBandStatistics, double, HistoryConfidence)>();
      List<string> evidence = new List<string>();
      int up = 0, down = 0;
      foreach (LoadBand band in CoolingBands.All) {
        LoadBandStatistics? before = HistoryAnalysis.Statistics(banded, band, beforeFrom, beforeTo, tier);
        LoadBandStatistics? after = HistoryAnalysis.Statistics(banded, band, afterFrom, afterTo, tier);
        if (before == null || after == null || before.Minutes < ChangeMinutes || after.Minutes < ChangeMinutes ||
          before.Days < ChangeDays || after.Days < ChangeDays)
          continue;
        HistoryAnalysis.Adjusted? adjusted = HistoryAnalysis.AtSameLoad(banded, band, beforeFrom, beforeTo,
          afterFrom, afterTo);
        if (adjusted == null)
          continue;
        double delta = adjusted.Value.Change;
        double spread = Math.Max(HistoryAnalysis.MinimumSpread, adjusted.Value.Spread);
        double threshold = temperature ? TemperatureThreshold
          : Math.Max(PowerWatts, PowerFraction * Math.Abs(before.Median));
        evidence.Add(TrF("{0}; {1} at the same load",
          HistoryText.BandEvidence(band, before, after, s.SensorType, fahrenheit, Tr("before"), Tr("after")),
          HistoryText.Change(delta, s.SensorType, fahrenheit)));
        if (Math.Abs(delta) < threshold || Math.Abs(delta) < 0.8 * spread)
          continue;
        HistoryConfidence confidence = HistoryAnalysis.Confidence(before, after);
        if (confidence < HistoryConfidence.Medium)
          continue;
        if (delta > 0) up++; else down++;
        agreeing.Add((band, before, after, delta, confidence));
      }
      if (agreeing.Count == 0 || (up > 0 && down > 0))
        return null;
      bool solid = agreeing.Count >= 2 || agreeing[0].Confidence == HistoryConfidence.High;
      if (!solid)
        return null;
      // The band with the most data leads the sentence.
      var lead = agreeing[0];
      foreach (var a in agreeing)
        if (a.Before.Minutes + a.After.Minutes > lead.Before.Minutes + lead.After.Minutes)
          lead = a;
      bool warmer = lead.Change > 0;
      string who = HistoryText.PartName(s.Part, s.Name, true);
      bool hotSpot = s.Name.IndexOf("hot", StringComparison.OrdinalIgnoreCase) >= 0;
      if (hotSpot)
        who = TrF("{0} hot spot", who);
      string sentence;
      string since = HistoryText.ChangeName(change.Kind), day = HistoryText.Day(change.TimeUtc, nowUtc);
      if (temperature) {
        string amount = HistoryText.TemperatureChange(lead.Change, fahrenheit);
        sentence = warmer ? TrF("{0} runs {1} warmer at the same load since {2} on {3}.", who, amount, since, day)
          : TrF("{0} runs {1} cooler at the same load since {2} on {3}.", who, amount, since, day);
      } else {
        string watts = Math.Abs(lead.Change).ToString(Math.Abs(lead.Change) < 10 ? "0.#" : "0", CultureInfo.InvariantCulture);
        sentence = warmer ? TrF("{0} draws {1} W more at the same load since {2} on {3}.", who, watts, since, day)
          : TrF("{0} draws {1} W less at the same load since {2} on {3}.", who, watts, since, day);
      }
      if (change.Detail != null)
        evidence.Insert(0, Capitalize(HistoryText.ChangeName(change.Kind)) + ": " + change.Detail + ".");
      List<string> limits = new List<string> {
        Tr("Other changes in the same weeks, such as a new game, a fan curve or the season, can have the same effect.")
      };
      if (temperature)
        limits.Add(Tr("Room temperature is not taken into account."));
      if (tier == HistoryTier.Quarter)
        limits.Add(Tr("The readings before are 15-minute averages, so short loads blur into the band around them."));
      bool high = agreeing.Count >= 2 && agreeing.TrueForAll(a => a.Confidence == HistoryConfidence.High);
      return new ProblemFinding {
        Id = (temperature ? "temp:" : "power:") + s.Sensor + ":" + change.Key,
        Kind = temperature ? ProblemKind.TemperatureAfterChange : ProblemKind.PowerAfterChange,
        Sentence = sentence,
        HotSpot = hotSpot,
        Part = s.Part,
        Component = s.HardwareName,
        SinceUtc = change.TimeUtc,
        CauseKey = change.Key,
        CauseKind = change.Kind,
        Confidence = high ? HistoryConfidence.High : HistoryConfidence.Medium,
        IsConcern = warmer,
        Change = lead.Change,
        Unit = temperature ? "°C" : "W",
        Evidence = evidence,
        Limits = limits
      };
    }

    private static string Capitalize(string text) {
      return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);
    }

    // ---- drive media errors ---------------------------------------------------------

    internal static void DriveErrors(IReadOnlyList<DriveErrorSeries> drives, DateTime nowUtc, List<ProblemFinding> findings) {
      DateTime from = nowUtc.Date.AddDays(-60);
      foreach (DriveErrorSeries drive in drives) {
        List<(DateTime Date, double From, double To)> rises = new List<(DateTime, double, double)>();
        double previous = double.NaN;
        foreach ((DateTime date, double errors) in drive.Days) {
          if (!double.IsNaN(previous) && errors > previous && date >= from)
            rises.Add((date, previous, errors));
          previous = errors;
        }
        if (rises.Count < 2)
          continue;
        CultureInfo c = CultureInfo.InvariantCulture;
        double start = rises[0].From, end = rises[rises.Count - 1].To;
        List<string> evidence = new List<string> {
          TrF("Media errors {0} on {1}, {2} on {3}.", start.ToString("0", c), rises[0].Date.AddDays(-1).ToString("yyyy-MM-dd", c),
            end.ToString("0", c), rises[rises.Count - 1].Date.ToString("yyyy-MM-dd", c)),
          string.Format(c, TrNFormat(rises.Count, "The count rose on {0} days: {1}.", "The count rose on {0} days: {1}."),
            rises.Count.ToString(c), string.Join(", ",
            rises.ConvertAll(r => r.Date.ToString(Tr("d MMM"), HistoryText.DateCulture) + " (+" + (r.To - r.From).ToString("0", c) + ")")))
        };
        findings.Add(new ProblemFinding {
          Id = "drive-errors:" + drive.Name,
          Kind = ProblemKind.DriveErrorsRising,
          Sentence = TrF("{0}: media errors started rising on {1} ({2} → {3}).", drive.Name,
            rises[0].Date.ToString(Tr("d MMM"), HistoryText.DateCulture), start.ToString("0", c), end.ToString("0", c)),
          Part = "drive",
          Component = drive.Name,
          SinceUtc = DateTime.SpecifyKind(rises[0].Date, DateTimeKind.Utc),
          Confidence = rises.Count >= 3 ? HistoryConfidence.High : HistoryConfidence.Medium,
          IsConcern = true,
          Change = end - start,
          Unit = "errors",
          Evidence = evidence,
          Limits = new[] {
            Tr("The drive counts these itself. A rising count is a reason to keep a fresh backup; it does not say when or whether the drive fails.")
          }
        });
      }
    }

    // ---- benchmarks -----------------------------------------------------------------

    private static void Benchmarks(List<TimelineEvent> events, DateTime nowUtc, List<ProblemFinding> findings) {
      List<TimelineEvent> runs = events.FindAll(e => e.Kind == TimelineEventKind.Benchmark &&
        !double.IsNaN(e.Value("cpuMulti")));
      if (runs.Count < 4)
        return;
      Func<TimelineEvent, bool> relevant = o => AffectsCpu(o.Kind) || o.Kind == TimelineEventKind.WindowsUpdated;
      foreach (TimelineEvent change in events) {
        if (!relevant(change) || change.TimeUtc < nowUtc - TimeSpan.FromDays(365) || Follows(change, events, relevant))
          continue;
        List<TimelineEvent> companions = Companions(change, events, relevant);
        foreach ((string key, string label) in new[] { ("cpuMulti", "all-core"), ("cpuSingle", "single-core") }) {
          List<double> before = new List<double>(), after = new List<double>();
          DateTime? firstAfter = null;
          for (int i = runs.Count - 1; i >= 0 && before.Count < 5; i--)
            if (runs[i].TimeUtc < change.TimeUtc && runs[i].TimeUtc > change.TimeUtc.AddDays(-180) &&
              SameCpu(runs[i], change, runs))
              before.Add(runs[i].Value(key));
          foreach (TimelineEvent r in runs)
            if (r.TimeUtc > change.TimeUtc && after.Count < 5 && SameCpu(r, change, runs)) {
              // Only until the next change of the same kind of thing.
              if (events.Exists(o => o != change && relevant(o) && !companions.Contains(o) &&
                o.TimeUtc > change.TimeUtc && o.TimeUtc < r.TimeUtc))
                break;
              after.Add(r.Value(key));
              firstAfter ??= r.TimeUtc;
            }
          if (before.Count < 2 || after.Count < 2)
            continue;
          double b = HistoryAnalysis.Median(before), a = HistoryAnalysis.Median(after);
          if (b <= 0)
            continue;
          double delta = (a - b) / b;
          double noise = Math.Max(Range(before) / b, Range(after) / a);
          if (Math.Abs(delta) < BenchmarkFraction || Math.Abs(delta) <= 1.5 * noise)
            continue;
          CultureInfo c = CultureInfo.InvariantCulture;
          string percent = Math.Abs(delta * 100).ToString("0", c) + " %";
          findings.Add(new ProblemFinding {
            Id = "bench:" + key + ":" + change.Key,
            Kind = ProblemKind.BenchmarkAfterChange,
            Sentence = BenchmarkSentence(key == "cpuMulti", delta < 0, percent, HistoryText.ChangeName(change.Kind),
              HistoryText.Day(change.TimeUtc, nowUtc)),
            Part = "cpu",
            Component = change.Component,
            SinceUtc = change.TimeUtc,
            CauseKey = change.Key,
            CauseKind = change.Kind,
            Confidence = before.Count >= 3 && after.Count >= 3 ? HistoryConfidence.High : HistoryConfidence.Medium,
            IsConcern = delta < 0,
            Change = delta * 100,
            Unit = "%",
            Evidence = new[] {
              string.Format(c, TrNFormat(before.Count, "Before: {1} (median {2}, {0} runs).", "Before: {1} (median {2}, {0} runs)."),
                before.Count.ToString(c), string.Join(", ", before.ConvertAll(v => v.ToString("N0", c))), b.ToString("N0", c)),
              string.Format(c, TrNFormat(after.Count, "After: {1} (median {2}, {0} runs).", "After: {1} (median {2}, {0} runs)."),
                after.Count.ToString(c), string.Join(", ", after.ConvertAll(v => v.ToString("N0", c))), a.ToString("N0", c)),
              Capitalize(HistoryText.ChangeName(change.Kind)) + (change.Detail != null ? ": " + change.Detail : "") + ".",
              companions.Count > 0 ? WithCompanions(companions) : ""
            },
            Limits = new[] {
              Tr("Programs running at the same time, power plans and temperature also move scores.")
            }
          });
        }
      }
    }

    private static bool SameCpu(TimelineEvent run, TimelineEvent change, List<TimelineEvent> runs) {
      // Runs on another processor (after an upgrade) are a different machine.
      string? latest = runs[runs.Count - 1].Component;
      return string.IsNullOrEmpty(latest) || string.Equals(run.Component, latest, StringComparison.Ordinal);
    }

    private static double Range(List<double> values) {
      double min = double.MaxValue, max = double.MinValue;
      foreach (double v in values) {
        min = Math.Min(min, v);
        max = Math.Max(max, v);
      }
      return max - min;
    }

    // ---- Windows errors -------------------------------------------------------------

    private static void HardwareErrors(List<TimelineEvent> events, DateTime nowUtc, List<ProblemFinding> findings) {
      if (events.Count == 0 || events[0].TimeUtc > nowUtc.AddDays(-60))
        return;   // the timeline is too young to say something "started"
      DateTime recentFrom = nowUtc.AddDays(-30), quietFrom = nowUtc.AddDays(-60);
      double recent = 0, quiet = 0;
      HashSet<DateTime> days = new HashSet<DateTime>();
      DateTime? first = null;
      foreach (TimelineEvent e in events) {
        if (e.Kind != TimelineEventKind.HardwareError)
          continue;
        double count = double.IsNaN(e.Value("count")) ? 1 : e.Value("count");
        if (e.TimeUtc >= recentFrom) {
          recent += count;
          days.Add(e.TimeUtc.Date);
          first ??= e.TimeUtc;
        } else if (e.TimeUtc >= quietFrom) {
          quiet += count;
        }
      }
      if (recent < 3 || days.Count < 2 || quiet > 0 || first == null)
        return;
      TimelineEvent? cause = null;
      foreach (TimelineEvent e in events)
        if (e.IsChange && e.TimeUtc <= first.Value && e.TimeUtc >= first.Value.AddDays(-3))
          cause = e;
      CultureInfo c = CultureInfo.InvariantCulture;
      findings.Add(new ProblemFinding {
        Id = "whea:" + first.Value.ToString("yyyy-MM-dd", c),
        Kind = ProblemKind.HardwareErrorsStarted,
        Sentence = TrF("Windows began reporting hardware errors on {0}: {1} since, on {2}.", HistoryText.Day(first.Value, nowUtc),
          recent.ToString("0", c), HistoryText.Days(days.Count)) +
          (cause != null ? " " + DaysAfter(cause.TimeUtc, first.Value, HistoryText.ChangeName(cause.Kind)) : ""),
        Part = "system",
        SinceUtc = first.Value,
        CauseKey = cause?.Key,
        CauseKind = cause?.Kind,
        Confidence = days.Count >= 5 ? HistoryConfidence.High : HistoryConfidence.Medium,
        IsConcern = true,
        Change = recent,
        Unit = "errors",
        Evidence = new[] {
          TrF("{0} hardware error records in the last 30 days, none in the 30 days before.", recent.ToString("0", c)),
          Tr("Read from the Windows System log (WHEA-Logger).")
        },
        Limits = new[] {
          Tr("Corrected errors are fixed by the hardware as they happen. Many of them, or new ones after a change, are worth a stability test.")
        }
      });
    }

    /// <summary>"This came 2 days after the driver update."</summary>
    private static string DaysAfter(DateTime cause, DateTime first, string change) {
      int days = (int)Math.Round((first - cause).TotalDays);
      return days <= 0 ? TrF("This came the same day as {0}.", change)
        : days == 1 ? TrF("This came a day after {0}.", change)
        : string.Format(CultureInfo.InvariantCulture, TrNFormat(days, "This came {0} days after {1}.", "This came {0} days after {1}."),
          days.ToString(CultureInfo.InvariantCulture), change);
    }

    private static string BenchmarkSentence(bool allCores, bool lower, string percent, string since, string day) {
      if (allCores)
        return lower ? TrF("Processor all-core score {0} lower since {1} on {2}.", percent, since, day)
          : TrF("Processor all-core score {0} higher since {1} on {2}.", percent, since, day);
      return lower ? TrF("Processor single-core score {0} lower since {1} on {2}.", percent, since, day)
        : TrF("Processor single-core score {0} higher since {1} on {2}.", percent, since, day);
    }

    private static void Crashes(List<TimelineEvent> events, DateTime nowUtc, List<ProblemFinding> findings) {
      DateTime from = nowUtc.AddDays(-14);
      List<TimelineEvent> crashes = events.FindAll(e => e.TimeUtc >= from &&
        (e.Kind == TimelineEventKind.UnexpectedRestart || e.Kind == TimelineEventKind.StopError));
      if (crashes.Count < 3)
        return;
      CultureInfo c = CultureInfo.InvariantCulture;
      int stops = crashes.FindAll(e => e.Kind == TimelineEventKind.StopError).Count;
      findings.Add(new ProblemFinding {
        Id = "crashes:" + crashes[0].TimeUtc.ToString("yyyy-MM-dd", c),
        Kind = ProblemKind.RepeatedCrashes,
        Sentence = string.Format(c, TrNFormat(crashes.Count,
          "Windows restarted without shutting down or stopped with an error {0} times in the last two weeks.",
          "Windows restarted without shutting down or stopped with an error {0} times in the last two weeks."),
          crashes.Count.ToString(c)),
        Part = "system",
        SinceUtc = crashes[0].TimeUtc,
        Confidence = crashes.Count >= 5 ? HistoryConfidence.High : HistoryConfidence.Medium,
        IsConcern = true,
        Change = crashes.Count,
        Unit = "times",
        Evidence = new[] {
          TrF("{0} unexpected restarts and {1} stop errors since {2}.", (crashes.Count - stops).ToString(c),
            stops.ToString(c), crashes[0].TimeUtc.ToString("yyyy-MM-dd", c))
        },
        Limits = new[] {
          Tr("A power cut or holding the power button counts as an unexpected restart too.")
        }
      });
    }
  }
}
