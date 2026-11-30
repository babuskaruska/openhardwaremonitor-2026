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
using OpenHardwareMonitor.Hardware.Reports;

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>One slice of a fan's history: its speed and its setting over a minute or a quarter hour.</summary>
  public readonly struct FanPoint {
    public FanPoint(DateTime timeUtc, double rpm, double rpmMin, double rpmMax, double duty, double dutyMin, double dutyMax,
      double minutes) {
      TimeUtc = timeUtc;
      Rpm = rpm;
      RpmMin = rpmMin;
      RpmMax = rpmMax;
      Duty = duty;
      DutyMin = dutyMin;
      DutyMax = dutyMax;
      Minutes = minutes;
    }

    /// <summary>A steady slice: the same speed and setting throughout.</summary>
    public FanPoint(DateTime timeUtc, double rpm, double duty, double minutes)
      : this(timeUtc, rpm, rpm, rpm, duty, duty, duty, minutes) { }

    public DateTime TimeUtc { get; }
    public double Rpm { get; }
    public double RpmMin { get; }
    public double RpmMax { get; }
    /// <summary>The fan setting in %, NaN when unknown.</summary>
    public double Duty { get; }
    public double DutyMin { get; }
    public double DutyMax { get; }
    /// <summary>How long the slice summarises.</summary>
    public double Minutes { get; }
  }

  /// <summary>A fan's speed history with its setting, oldest first.</summary>
  public sealed class FanSeries {
    public string Id { get; init; } = "";
    /// <summary>"CPU Fan", "Fan #2", "GPU Fan".</summary>
    public string Name { get; init; } = "";
    public string HardwareName { get; init; } = "";
    /// <summary>Whether the fan's setting (duty) is recorded beside its speed.</summary>
    public bool HasDuty { get; init; }
    public IReadOnlyList<FanPoint> Points { get; init; } = Array.Empty<FanPoint>();
    /// <summary>"the long sensor history", for evidence sentences.</summary>
    public string Source { get; init; } = Tr("the long sensor history");
  }

  public enum FanWearKind {
    /// <summary>Not enough steady readings yet, or the setting is not recorded.</summary>
    NotEnoughData,
    /// <summary>The same speed at the same setting.</summary>
    Steady,
    /// <summary>Slower at the same setting than weeks ago.</summary>
    Slower,
    /// <summary>Faster at the same setting than weeks ago.</summary>
    Faster,
    /// <summary>Stopped while its setting asked it to turn.</summary>
    Stalls
  }

  /// <summary>The rules of fan wear. Conservative: a fan is never called worn, only slower or faster than it was.</summary>
  public static class FanWearThresholds {
    /// <summary>A fan's history must reach back this long before it is judged.</summary>
    public const double MinSpanDays = 21;
    /// <summary>The early readings: the first two weeks of the history.</summary>
    public const double BeforeDays = 14;
    /// <summary>The readings now: the last week.</summary>
    public const double NowDays = 7;
    /// <summary>Each side needs this many minutes at the same setting, on this many days.</summary>
    public const double MinMinutes = 60;
    public const int MinDays = 2;
    /// <summary>A change smaller than this share is no change.</summary>
    public const double Change = 0.08;
    /// <summary>And it must stand out from the day-to-day spread by this factor.</summary>
    public const double NoiseFactor = 2.5;
    /// <summary>A steady slice: the setting moved at most this many points.</summary>
    public const double SteadyDuty = 3;
    /// <summary>A steady slice: the speed moved at most this share (or 80 RPM).</summary>
    public const double SteadyRpm = 0.08;
    /// <summary>Settings below this and speeds below this are left out (fans stop or creep there by design).</summary>
    public const double MinDuty = 20;
    public const double MinRpm = 200;
    /// <summary>Settings are grouped in steps of this many points.</summary>
    public const double DutyStep = 5;
    /// <summary>A stall: below this speed while the setting stayed at or above <see cref="StallDuty"/>.</summary>
    public const double StallRpm = 50;
    public const double StallDuty = 30;
    /// <summary>Stalls are only counted for a fan that turns at such settings this share of the time (no zero-RPM mode).</summary>
    public const double UsuallyTurns = 0.9;
    /// <summary>Stalls are looked for over this many days.</summary>
    public const double StallDays = 30;
  }

  /// <summary>What fan wear says about one fan, with what it rests on.</summary>
  public sealed class FanWearFinding {
    public string FanId { get; init; } = "";
    public string Fan { get; init; } = "";
    public string HardwareName { get; init; } = "";
    public FanWearKind Kind { get; init; }
    public HealthConfidence Confidence { get; init; }
    /// <summary>The setting compared, %, or NaN.</summary>
    public double Duty { get; init; } = double.NaN;
    public double BeforeRpm { get; init; } = double.NaN;
    public double NowRpm { get; init; } = double.NaN;
    /// <summary>now / before − 1.</summary>
    public double Change { get; init; } = double.NaN;
    public DateTime? BeforeFromUtc { get; init; }
    public DateTime? BeforeToUtc { get; init; }
    public int StallEpisodes { get; init; }
    public int StallDays { get; init; }
    /// <summary>Days of fan readings so far, and the days needed, while learning.</summary>
    public double DaysSoFar { get; init; }
    public double DaysNeeded { get; init; } = FanWearThresholds.MinSpanDays;
    /// <summary>"CPU Fan: 1,120 RPM at 60 % in October, 980 RPM now (−12 %)."</summary>
    public string Sentence { get; init; } = "";
    public List<string> Evidence { get; init; } = new List<string>();
    public string Limits { get; init; } = "";
    /// <summary>"the long sensor history" or "cooling health".</summary>
    public string Source { get; init; } = "";

    public bool IsConcern => Kind == FanWearKind.Slower || Kind == FanWearKind.Faster || Kind == FanWearKind.Stalls;

    /// <summary>The finding in the health report's model (area "Fans").</summary>
    public HealthItem ToHealthItem() {
      string fan = Fan;
      return new HealthItem {
        Area = FanWearAnalyzer.Area,
        Verdict = Kind == FanWearKind.NotEnoughData ? HealthVerdict.NotEnoughData
          : Kind == FanWearKind.Steady ? HealthVerdict.Good : HealthVerdict.Watch,
        Headline = Sentence, Evidence = new List<string>(Evidence),
        Confidence = Kind == FanWearKind.NotEnoughData ? HealthConfidence.None : Confidence, Limits = Limits
      }.Named(() => TrF("{0} wear", fan));
    }
  }

  /// <summary>Fan wear for every recorded fan.</summary>
  public sealed class FanWearReport {
    public DateTime GeneratedUtc { get; init; }
    public List<FanWearFinding> Fans { get; init; } = new List<FanWearFinding>();
    /// <summary>What fan wear cannot see on this PC, in plain words.</summary>
    public List<string> Limits { get; init; } = new List<string>();

    public bool AnyConcern => Fans.Exists(f => f.IsConcern);

    /// <summary>
    /// The findings as health items: one per fan with a verdict, and one
    /// "Fan wear" item for the fans still learning (with progress), so a
    /// PC with six fan headers does not list six "not yet" lines.
    /// </summary>
    public List<HealthItem> Items() {
      List<HealthItem> list = new List<HealthItem>();
      List<FanWearFinding> learning = new List<FanWearFinding>();
      foreach (FanWearFinding f in Fans) {
        if (f.Kind == FanWearKind.NotEnoughData)
          learning.Add(f);
        else
          list.Add(f.ToHealthItem());
      }
      if (learning.Count > 0) {
        double best = 0;
        List<string> names = new List<string>(), noDuty = new List<string>();
        foreach (FanWearFinding f in learning) {
          names.Add(f.Fan);
          if (f.Evidence.Count > 0 && f.Evidence[0].Equals(FanWearAnalyzer.NoDutyEvidence, StringComparison.Ordinal))
            noDuty.Add(f.Fan);
          else
            best = Math.Max(best, f.DaysSoFar);
        }
        HealthItem item = new HealthItem {
          Area = FanWearAnalyzer.Area, Verdict = HealthVerdict.NotEnoughData,
          Headline = noDuty.Count == learning.Count
            ? Tr("The fans' settings are not recorded, so their speed cannot be compared at the same setting.")
            : TrF("Needs three weeks of fan readings at steady settings: {0} so far.", FanWearAnalyzer.DaysText(best)),
          Limits = Tr("Compares each fan's speed at the same setting over weeks; dust, a clogged filter or a changed fan mode also move it.")
        }.Named(() => Tr("Fan wear"));
        item.Evidence.Add(TrF("Fans: {0}.", string.Join(", ", names)));
        if (noDuty.Count > 0 && noDuty.Count < learning.Count)
          item.Evidence.Add(TrF("No setting recorded for {0}.", string.Join(", ", noDuty)));
        list.Add(item);
      }
      return list;
    }
  }

  /// <summary>
  /// Fan wear: a fan that turns slower at the same setting over weeks (a
  /// tired bearing, dust, something touching the blades), faster at the same
  /// setting (less resistance, or a looser bearing), or stops while its
  /// setting asks it to turn. Pure: works on a fan's history, no I/O.
  /// Never calls a fan faulty; each finding says what else moves the speed.
  /// </summary>
  public static class FanWearAnalyzer {

    public const string Area = "Fans";
    internal static string NoDutyEvidence => Tr("The fan's setting is not recorded beside its speed.");

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    public static FanWearReport Analyze(IReadOnlyList<FanSeries> fans, DateTime nowUtc) {
      FanWearReport report = new FanWearReport { GeneratedUtc = nowUtc };
      foreach (FanSeries fan in fans)
        report.Fans.Add(Analyze(fan, nowUtc));
      report.Fans.Sort((a, b) => Rank(a).CompareTo(Rank(b)));
      if (fans.Count == 0)
        report.Limits.Add(Tr("No fan speeds are recorded in the long sensor history."));
      return report;
    }

    private static int Rank(FanWearFinding f) {
      switch (f.Kind) {
        case FanWearKind.Stalls: return 0;
        case FanWearKind.Slower: return 1;
        case FanWearKind.Faster: return 2;
        case FanWearKind.Steady: return 3;
        default: return 4;
      }
    }

    internal static string Rpm(double rpm) => Math.Round(rpm).ToString("#,0", C) + " RPM";

    private static string Percent(double fraction) {
      double p = Math.Round(fraction * 100);
      return (p < 0 ? "−" : "+") + Math.Abs(p).ToString("0", C) + " %";
    }

    private static string Duration(double minutes) {
      return minutes < 90 ? Math.Round(minutes).ToString("0", C) + " min"
        : (minutes / 60).ToString(minutes < 600 ? "0.0" : "0", C) + " h";
    }

    internal static string DaysText(double days) {
      int d = (int)Math.Floor(days);
      return TrN(d, "{0} day", "{0} days");
    }

    /// <summary>"in October", "in October 2025", or "on 3 Nov" when it was this month.</summary>
    private static string When(DateTime fromUtc, DateTime toUtc, DateTime nowUtc) {
      DateTime mid = fromUtc + TimeSpan.FromTicks((toUtc - fromUtc).Ticks / 2);
      DateTime local = mid.ToLocalTime();
      if ((nowUtc - mid).TotalDays < 30)
        return TrF("on {0}", local.ToString(Tr("d MMM"), C));
      return TrF("in {0}", local.ToString(local.Year == nowUtc.ToLocalTime().Year ? "MMMM" : "MMMM yyyy", C));
    }

    private static bool Steady(FanPoint p) {
      return !double.IsNaN(p.Duty) && p.DutyMax - p.DutyMin <= FanWearThresholds.SteadyDuty &&
        p.Duty >= FanWearThresholds.MinDuty && p.Rpm >= FanWearThresholds.MinRpm &&
        p.RpmMax - p.RpmMin <= Math.Max(80, FanWearThresholds.SteadyRpm * p.Rpm);
    }

    private static double Bucket(double duty) => Math.Round(duty / FanWearThresholds.DutyStep) * FanWearThresholds.DutyStep;

    private static double Median(List<double> values) {
      if (values.Count == 0)
        return double.NaN;
      values.Sort();
      int mid = values.Count / 2;
      return values.Count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2;
    }

    private sealed class Side {
      public readonly List<double> Rpm = new List<double>();
      public readonly Dictionary<DateTime, List<double>> Days = new Dictionary<DateTime, List<double>>();
      public double Minutes;

      public void Add(FanPoint p) {
        Rpm.Add(p.Rpm);
        DateTime day = p.TimeUtc.ToLocalTime().Date;
        if (!Days.TryGetValue(day, out List<double>? list))
          Days[day] = list = new List<double>();
        list.Add(p.Rpm);
        Minutes += p.Minutes;
      }

      public bool Enough => Minutes >= FanWearThresholds.MinMinutes && Days.Count >= FanWearThresholds.MinDays;
    }

    /// <summary>One fan.</summary>
    public static FanWearFinding Analyze(FanSeries fan, DateTime nowUtc) {
      string source = fan.Source;
      if (!fan.HasDuty) {
        return new FanWearFinding {
          FanId = fan.Id, Fan = fan.Name, HardwareName = fan.HardwareName, Kind = FanWearKind.NotEnoughData, Source = source,
          Sentence = TrF("{0}: its setting is not recorded, so its speed cannot be compared at the same setting.", fan.Name),
          Evidence = { NoDutyEvidence },
          Limits = Tr("Without the setting, a slower fan cannot be told apart from a calmer fan curve.")
        };
      }
      List<FanPoint> steady = new List<FanPoint>();
      foreach (FanPoint p in fan.Points)
        if (Steady(p))
          steady.Add(p);
      double span = steady.Count > 0 ? (nowUtc - steady[0].TimeUtc).TotalDays : 0;
      (int episodes, int stallDays, bool stallsJudged) = Stalls(fan, nowUtc);
      FanWearFinding Learning(string sentence) => new FanWearFinding {
        FanId = fan.Id, Fan = fan.Name, HardwareName = fan.HardwareName, Kind = FanWearKind.NotEnoughData, Source = source,
        DaysSoFar = Math.Max(0, span), Sentence = sentence,
        Evidence = { TrF("Steady readings from {0}: {1}.", source, DaysText(Math.Max(0, span))) },
        Limits = Tr("Compares the speed at the same setting over weeks; needs readings at a steady setting early on and in the last week.")
      };

      // Speed at the same setting: the first two weeks against the last week.
      FanWearFinding? speed = null;
      if (span < FanWearThresholds.MinSpanDays) {
        speed = Learning(TrF("{0}: needs three weeks of readings at steady settings, {1} so far.", fan.Name, DaysText(Math.Max(0, span))));
      } else {
        DateTime first = steady[0].TimeUtc;
        DateTime beforeEnd = first.AddDays(FanWearThresholds.BeforeDays);
        DateTime nowStart = nowUtc.AddDays(-FanWearThresholds.NowDays);
        if (beforeEnd > nowStart)
          beforeEnd = nowStart;
        Dictionary<double, (Side Before, Side Now)> buckets = new Dictionary<double, (Side, Side)>();
        foreach (FanPoint p in steady) {
          bool before = p.TimeUtc < beforeEnd, now = p.TimeUtc >= nowStart && p.TimeUtc <= nowUtc;
          if (!before && !now)
            continue;
          double key = Bucket(p.Duty);
          if (!buckets.TryGetValue(key, out (Side Before, Side Now) pair))
            buckets[key] = pair = (new Side(), new Side());
          (before ? pair.Before : pair.Now).Add(p);
        }
        List<(double Duty, Side Before, Side Now)> qualified = new List<(double, Side, Side)>();
        foreach (KeyValuePair<double, (Side Before, Side Now)> b in buckets)
          if (b.Value.Before.Enough && b.Value.Now.Enough)
            qualified.Add((b.Key, b.Value.Before, b.Value.Now));
        if (qualified.Count == 0) {
          speed = Learning(TrF("{0}: no setting was held long enough both early on and in the last week to compare.", fan.Name));
        } else {
          // Each setting compared on its own; the one shown is the
          // significant change with the most minutes, else the setting with
          // the most minutes (a fan that only changed at one setting is still
          // a finding, at low confidence when the others stayed put).
          List<(double Duty, Side Before, Side Now, double Change, double Noise, bool Significant)> judged =
            new List<(double, Side, Side, double, double, bool)>();
          foreach ((double duty, Side b, Side n) in qualified) {
            double mb = Median(new List<double>(b.Rpm)), mn = Median(new List<double>(n.Rpm));
            double change = mn / mb - 1;
            List<double> deviations = new List<double>();
            foreach (List<double> d in b.Days.Values)
              deviations.Add(Math.Abs(Median(new List<double>(d)) / mb - 1));
            double noise = 1.4826 * Median(deviations);
            judged.Add((duty, b, n, change, noise,
              Math.Abs(change) >= Math.Max(FanWearThresholds.Change, FanWearThresholds.NoiseFactor * noise)));
          }
          judged.Sort((x, y) => x.Significant != y.Significant ? (x.Significant ? -1 : 1)
            : Math.Min(y.Before.Minutes, y.Now.Minutes).CompareTo(Math.Min(x.Before.Minutes, x.Now.Minutes)));
          (double pDuty, Side pb, Side pn, double primaryChange, double primaryNoise, bool primarySignificant) = judged[0];
          int agree = 0, disagree = 0;
          for (int i = 1; i < judged.Count; i++) {
            if (judged[i].Significant && Math.Sign(judged[i].Change) == Math.Sign(primaryChange))
              agree++;
            else
              disagree++;
          }
          double before = Median(new List<double>(pb.Rpm)), now = Median(new List<double>(pn.Rpm));
          DateTime bFrom = first, bTo = beforeEnd;
          string when = When(bFrom, bTo, nowUtc);
          string sentence = TrF("{0}: {1} at {2} % {3}, {4} now ({5}).", fan.Name, Rpm(before), pDuty.ToString("0", C), when, Rpm(now),
            primarySignificant ? Percent(primaryChange) : Tr("no clear change"));
          List<string> evidence = new List<string> {
            TrF("{0} at about {1} % {2} (median of {3} on {4}).", Rpm(before), pDuty.ToString("0", C), when,
              Duration(pb.Minutes), DaysText(pb.Days.Count)),
            TrF("{0} at the same setting in the last week (median of {1} on {2}).", Rpm(now), Duration(pn.Minutes),
              DaysText(pn.Days.Count)),
            TrF("Day-to-day spread early on: ±{0} %; {1}", (primaryNoise * 100).ToString("0.0", C),
              TrN(qualified.Count, "one setting compared.", "{0} settings compared."))
          };
          if (primarySignificant) {
            bool slower = primaryChange < 0;
            bool medium = agree >= 1 || (disagree == 0 && pb.Days.Count >= 4 && pn.Days.Count >= 4 && span >= 42);
            speed = new FanWearFinding {
              FanId = fan.Id, Fan = fan.Name, HardwareName = fan.HardwareName,
              Kind = slower ? FanWearKind.Slower : FanWearKind.Faster,
              Confidence = medium ? HealthConfidence.Medium : HealthConfidence.Low, Duty = pDuty, BeforeRpm = before,
              NowRpm = now, Change = primaryChange, BeforeFromUtc = bFrom, BeforeToUtc = bTo, Source = source,
              Sentence = sentence, Evidence = evidence,
              Limits = slower
                ? Tr("Dust on the blades or a clogged filter also lowers the speed, as does a fan header switched between DC and PWM. " +
                  "Only the speed is measured, not noise or vibration.")
                : Tr("Less resistance to the air (a filter or panel taken off) also raises the speed; a looser bearing can too, and " +
                  "would usually be heard, but only the speed is measured.")
            };
          } else {
            speed = new FanWearFinding {
              FanId = fan.Id, Fan = fan.Name, HardwareName = fan.HardwareName, Kind = FanWearKind.Steady,
              Confidence = pb.Minutes >= 240 && pn.Minutes >= 240 ? HealthConfidence.Medium : HealthConfidence.Low,
              Duty = pDuty, BeforeRpm = before, NowRpm = now, Change = primaryChange, BeforeFromUtc = bFrom, BeforeToUtc = bTo,
              Source = source, Sentence = sentence, Evidence = evidence,
              Limits = Tr("Only the speed is measured, not noise or vibration; a fan can wear without turning slower.")
            };
          }
        }
      }

      // Stops while the setting asked it to turn.
      if (stallsJudged && episodes >= 2) {
        bool medium = episodes >= 3 && stallDays >= 2;
        string stall = TrF("{0} stopped {1} times on {2} in the last {3} days while its setting asked it to turn.", fan.Name,
          episodes.ToString(C), DaysText(stallDays), FanWearThresholds.StallDays.ToString("0", C));
        List<string> evidence = new List<string> {
          TrF("Below {0} RPM with the setting at {1} % or more; at such settings it otherwise turns at least {2} % of the time.",
            FanWearThresholds.StallRpm.ToString("0", C), FanWearThresholds.StallDuty.ToString("0", C),
            (FanWearThresholds.UsuallyTurns * 100).ToString("0", C))
        };
        if (speed != null && speed.IsConcern) {
          evidence.Insert(0, speed.Sentence);
          evidence.AddRange(speed.Evidence);
        }
        return new FanWearFinding {
          FanId = fan.Id, Fan = fan.Name, HardwareName = fan.HardwareName, Kind = FanWearKind.Stalls,
          Confidence = medium || (speed != null && speed.IsConcern) ? HealthConfidence.Medium : HealthConfidence.Low,
          StallEpisodes = episodes, StallDays = stallDays, Duty = speed?.Duty ?? double.NaN, BeforeRpm = speed?.BeforeRpm ?? double.NaN,
          NowRpm = speed?.NowRpm ?? double.NaN, Change = speed?.Change ?? double.NaN, Source = source, Sentence = stall,
          Evidence = evidence,
          Limits = Tr("A reading of 0 RPM can also be a loose fan cable or a header that changed mode; check that the fan turns.")
        };
      }
      return speed!;
    }

    /// <summary>Stall episodes and their days in the last 30 days; judged only for a fan that usually turns at such settings.</summary>
    private static (int Episodes, int Days, bool Judged) Stalls(FanSeries fan, DateTime nowUtc) {
      int asked = 0, turning = 0;
      foreach (FanPoint p in fan.Points) {
        if (double.IsNaN(p.DutyMin) || p.DutyMin < FanWearThresholds.StallDuty)
          continue;
        asked++;
        if (p.RpmMin >= FanWearThresholds.StallRpm)
          turning++;
      }
      if (asked < 100 || turning < FanWearThresholds.UsuallyTurns * asked)
        return (0, 0, false);
      DateTime from = nowUtc.AddDays(-FanWearThresholds.StallDays);
      int episodes = 0;
      HashSet<DateTime> days = new HashSet<DateTime>();
      DateTime last = DateTime.MinValue;
      foreach (FanPoint p in fan.Points) {
        if (p.TimeUtc < from || double.IsNaN(p.DutyMin) || p.DutyMin < FanWearThresholds.StallDuty ||
          p.RpmMin >= FanWearThresholds.StallRpm)
          continue;
        if (last == DateTime.MinValue || (p.TimeUtc - last).TotalMinutes > 2 * Math.Max(1, p.Minutes))
          episodes++;
        last = p.TimeUtc;
        days.Add(p.TimeUtc.ToLocalTime().Date);
      }
      return (episodes, days.Count, true);
    }

    /// <summary>
    /// Adds cooling health's "slower at the same fan setting" findings for
    /// fans the long history has no verdict on (it was off, or the fan's
    /// setting is not recorded there).
    /// </summary>
    public static void AddCoolingFindings(FanWearReport report, CoolingReport? cooling) {
      if (cooling == null || !cooling.Enabled)
        return;
      foreach (ComponentHealth c in cooling.Components) {
        if (c.FanName == null)
          continue;
        foreach (CoolingFinding f in c.Findings) {
          if (f.Metric != CoolingMetric.FanSpeedAtDuty)
            continue;
          int index = report.Fans.FindIndex(x => string.Equals(x.Fan, c.FanName, StringComparison.OrdinalIgnoreCase));
          if (index >= 0 && report.Fans[index].Kind != FanWearKind.NotEnoughData)
            continue;
          FanWearFinding finding = new FanWearFinding {
            FanId = c.Id + "/fan", Fan = c.FanName, HardwareName = c.HardwareName,
            Kind = f.Change < 0 ? FanWearKind.Slower : FanWearKind.Faster,
            Confidence = HealthConfidence.Low, BeforeRpm = f.BaselineValue, NowRpm = f.RecentValue, Change = f.Change,
            Source = Tr("cooling health"), Sentence = f.Message,
            Evidence = { TrF("From cooling health's daily fan readings for {0} ({1} compared).", c.Name, DaysText(f.DaysCompared)) },
            Limits = Tr("Dust on the blades or a clogged filter also lowers the speed. Only the speed is measured, not noise.")
          };
          if (index >= 0)
            report.Fans[index] = finding;
          else
            report.Fans.Insert(0, finding);
        }
      }
    }
  }
}
