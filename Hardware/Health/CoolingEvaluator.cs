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

  /// <summary>A reader's copy of one component's history, taken under the service lock.</summary>
  internal sealed class ComponentSnapshot {
    public string Id = "";
    public CoolingComponentKind Kind;
    public string Name = "";
    public string HardwareName = "";
    public string SensorName = "";
    public string? SecondaryName;
    public string? FanName;
    public bool HasPower;
    public DateTime FirstSeen;
    public DateTime LastSeenUtc;
    public DateTime BaselineStart;
    public bool BaselineFromUser;
    public bool Present;

    /// <summary>Sorted by date, including today's partial day.</summary>
    public List<DayRecord> Days = new List<DayRecord>();

    public static ComponentSnapshot From(ComponentRecord record, DayRecord? today, bool present) {
      ComponentSnapshot s = new ComponentSnapshot {
        Id = record.Id,
        Kind = record.Kind,
        Name = record.Name,
        HardwareName = record.HardwareName,
        SensorName = record.SensorName,
        SecondaryName = record.SecondaryName,
        FanName = record.FanName,
        HasPower = record.HasPower,
        FirstSeen = record.FirstSeen,
        LastSeenUtc = record.LastSeenUtc,
        BaselineStart = record.BaselineStart,
        BaselineFromUser = record.BaselineFromUser,
        Present = present,
        Days = new List<DayRecord>(record.Days)
      };
      if (today != null) {
        int last = s.Days.Count - 1;
        if (last >= 0 && s.Days[last].Date == today.Date)
          s.Days[last] = DayRecord.Merge(s.Days[last], today);
        else
          s.Days.Add(today);
      }
      return s;
    }
  }

  internal sealed class EvaluationInput {
    public DateTime NowUtc;

    /// <summary>Today's local date; only days before it are compared.</summary>
    public DateTime Today;
    public bool Enabled;
    public bool Fahrenheit;
    public string? AmbientId;
    public string? AmbientName;
    public string? LoadProblem;
    public List<ComponentSnapshot> Components = new List<ComponentSnapshot>();
    public List<EventRecord> Events = new List<EventRecord>();
  }

  /// <summary>
  /// Turns the daily statistics into verdicts, findings and trends. Pure: it
  /// reads only its input, so it runs outside the service lock.
  ///
  /// The comparisons, per component and band:
  /// <list type="bullet">
  /// <item>Each day with enough steady time "qualifies". The baseline is the
  /// first seven qualifying days from the baseline start; the recent window
  /// is the last seven qualifying days within 30 days after it. Today is
  /// never compared until it is over.</item>
  /// <item>Medians of daily values, not pooled means, so one odd day (a
  /// heat wave, a long render) moves nothing.</item>
  /// <item>A change counts only when the median moved past the threshold
  /// and at least three recent days show it on their own; a jump of twice
  /// the Worse threshold on the last two days counts at once.</item>
  /// <item>Temperatures are compared above the room (ambient sensor); without
  /// one, above the same day's idle temperatures of the other components;
  /// without those, as absolute values with a wider margin and at most
  /// Watch.</item>
  /// <item>Under load, °C per watt over the same day's idle (the "incremental"
  /// resistance), which takes out the room, the idle offset and most of the
  /// workload mix.</item>
  /// </list>
  /// </summary>
  internal sealed class CoolingEvaluator {

    private const double ReferenceIdleMinutes = 10;

    private readonly EvaluationInput input;
    private readonly Dictionary<DateTime, List<(string Id, double Temperature)>> idleByDate =
      new Dictionary<DateTime, List<(string, double)>>();

    private CoolingEvaluator(EvaluationInput input) {
      this.input = input;
    }

    public static CoolingReport Evaluate(EvaluationInput input) {
      return new CoolingEvaluator(input).Run();
    }

    private struct DayValue {
      public DateTime Date;
      public int Epoch;
      public bool Qualifies;
      public bool Usable;   // enough time to serve as the same-day idle reference
      public double Abs;
      public double RiseAmbient;
      public double RiseRelative;
      public double Power;
      public double Fan;
      public double Duty;
      public double Gap;
      public double Load;
    }

    private struct Judgement {
      public CoolingVerdict Verdict;
      public bool Better;
      public bool Judged;
      public double Baseline;
      public double Recent;
      public double Change;
      public int Affected;
      public int Compared;
    }

    private CoolingReport Run() {
      foreach (ComponentSnapshot component in input.Components) {
        foreach (DayRecord day in component.Days) {
          BandDay? idle = day[LoadBand.Idle];
          if (idle == null || idle.Seconds < ReferenceIdleMinutes * 60 || idle.Temperature.Count == 0)
            continue;
          if (!idleByDate.TryGetValue(day.Date, out List<(string, double)>? list)) {
            list = new List<(string, double)>();
            idleByDate[day.Date] = list;
          }
          list.Add((component.Id, idle.Temperature.Mean));
        }
      }

      List<ComponentHealth> components = new List<ComponentHealth>();
      List<CoolingFinding> findings = new List<CoolingFinding>();
      HashSet<DateTime> dates = new HashSet<DateTime>();
      DateTime? first = null;
      foreach (ComponentSnapshot component in input.Components) {
        ComponentHealth health = EvaluateComponent(component);
        components.Add(health);
        findings.AddRange(health.Findings);
        foreach (DayRecord day in component.Days) {
          dates.Add(day.Date);
          if (!first.HasValue || day.Date < first.Value)
            first = day.Date;
        }
      }
      components.Sort((a, b) => {
        if (a.IsPresent != b.IsPresent)
          return a.IsPresent ? -1 : 1;
        int kind = a.Kind.CompareTo(b.Kind);
        return kind != 0 ? kind : string.CompareOrdinal(a.Id, b.Id);
      });
      SortFindings(findings);

      CoolingVerdict overall = CoolingVerdict.Learning;
      foreach (ComponentHealth component in components)
        if (component.IsPresent && component.Verdict > overall)
          overall = component.Verdict;

      List<CoolingEvent> events = new List<CoolingEvent>();
      foreach (EventRecord e in input.Events)
        events.Add(new CoolingEvent {
          TimeUtc = e.TimeUtc, LocalDate = e.LocalDate, Kind = e.Kind,
          ComponentId = e.ComponentId, Note = e.Note
        });

      return new CoolingReport {
        GeneratedUtc = input.NowUtc,
        Enabled = input.Enabled,
        Verdict = overall,
        Components = components,
        Findings = findings,
        AmbientSensorId = input.AmbientId,
        AmbientSensorName = input.AmbientName,
        Events = events,
        FirstDate = first,
        DaysRecorded = dates.Count,
        LoadProblem = input.LoadProblem
      };
    }

    private static void SortFindings(List<CoolingFinding> findings) {
      // Stable: problems first (worst first), then improvements, then notes.
      List<CoolingFinding> copy = new List<CoolingFinding>(findings);
      findings.Clear();
      foreach (CoolingFindingKind kind in new[] { CoolingFindingKind.Worse, CoolingFindingKind.Watch,
        CoolingFindingKind.AfterBaselineReset, CoolingFindingKind.Better, CoolingFindingKind.Note })
        foreach (CoolingFinding f in copy)
          if (f.Kind == kind)
            findings.Add(f);
    }

    // ---- one component ----------------------------------------------------------

    private ComponentHealth EvaluateComponent(ComponentSnapshot c) {
      List<DateTime> referenceDates = new List<DateTime>();
      foreach (DayRecord day in c.Days) {
        BandDay? idle = day[LoadBand.Idle];
        if (day.Date >= c.BaselineStart && day.Date < input.Today && idle != null &&
          idle.Seconds >= ReferenceIdleMinutes * 60) {
          referenceDates.Add(day.Date);
          if (referenceDates.Count == CoolingThresholds.BaselineDays)
            break;
        }
      }
      HashSet<string> references = ReferenceSet(c.Id, referenceDates);

      List<DayValue>[] values = new List<DayValue>[CoolingBands.Count];
      for (int b = 0; b < values.Length; b++)
        values[b] = new List<DayValue>();
      foreach (DayRecord day in c.Days)
        for (int b = 0; b < CoolingBands.Count; b++) {
          BandDay? band = day.Bands[b];
          if (band != null && band.Temperature.Count > 0)
            values[b].Add(ToValue(c, day, (LoadBand)b, band, references));
        }

      List<CoolingFinding> findings = new List<CoolingFinding>();
      CoolingBandHealth[] bands = new CoolingBandHealth[CoolingBands.Count];
      CoolingVerdict verdict = CoolingVerdict.Learning;
      int bestDays = -1;
      LoadBand bestBand = LoadBand.Idle;
      bool ready = false;
      bool absoluteNote = false;

      for (int b = 0; b < CoolingBands.Count; b++) {
        LoadBand band = (LoadBand)b;
        CoolingBandHealth health = new CoolingBandHealth(band);
        bands[b] = health;

        List<DayValue> baseline = new List<DayValue>();
        foreach (DayValue v in values[b]) {
          if (v.Date < c.BaselineStart || v.Date >= input.Today || !v.Qualifies)
            continue;
          baseline.Add(v);
          if (baseline.Count == CoolingThresholds.BaselineDays)
            break;
        }
        health.BaselineDays = baseline.Count;
        if (baseline.Count > bestDays) {
          bestDays = baseline.Count;
          bestBand = band;
        }
        health.Baseline = Summarize(c, band, baseline);
        if (baseline.Count < CoolingThresholds.BaselineDays)
          continue;
        ready = true;

        DateTime after = baseline[baseline.Count - 1].Date;
        DateTime oldest = input.Today.AddDays(-CoolingThresholds.RecentWindowDays);
        List<DayValue> recent = new List<DayValue>();
        for (int i = values[b].Count - 1; i >= 0 && recent.Count < CoolingThresholds.RecentDays; i--) {
          DayValue v = values[b][i];
          if (v.Date <= after || v.Date < oldest)
            break;
          if (v.Date < input.Today && v.Qualifies)
            recent.Insert(0, v);
        }
        health.RecentDays = recent.Count;
        health.Recent = Summarize(c, band, recent);
        if (recent.Count < CoolingThresholds.SuddenDays) {
          health.Verdict = CoolingVerdict.Learning;
          continue;
        }

        CoolingVerdict bandVerdict = CoolingVerdict.Good;
        bool judged = false;
        judged |= JudgeRise(c, band, health, baseline, recent, values[(int)LoadBand.Idle], findings,
          ref bandVerdict, ref absoluteNote);
        if (band == LoadBand.Medium || band == LoadBand.Heavy) {
          judged |= JudgeResistance(c, band, health, baseline, recent, values[(int)LoadBand.Idle],
            findings, ref bandVerdict);
          judged |= JudgeHotSpot(c, band, baseline, recent, findings, ref bandVerdict);
        }
        if (band != LoadBand.Light) {
          judged |= JudgeFanAtTemperature(c, band, health, baseline, recent, findings, ref bandVerdict);
          judged |= JudgeFanAtDuty(c, band, baseline, recent, findings, ref bandVerdict);
        }
        if (judged) {
          health.Verdict = bandVerdict;
          if (bandVerdict > verdict)
            verdict = bandVerdict;
        } else {
          // Learned, but no comparison applies to this band (or too few recent days).
          health.Verdict = recent.Count >= CoolingThresholds.MinRecentDays ? CoolingVerdict.Good : CoolingVerdict.Learning;
        }
      }

      AddAfterResetFindings(c, values, findings);
      if (absoluteNote)
        findings.Add(new CoolingFinding {
          ComponentId = c.Id, ComponentName = c.Name, ComponentKind = c.Kind,
          Kind = CoolingFindingKind.Note, Verdict = CoolingVerdict.Good,
          Metric = CoolingMetric.TemperatureRise, Band = LoadBand.Idle, Reference = CoolingReference.Absolute,
          Title = Tr("Room temperature unknown"),
          Message = TrF("This PC has no motherboard sensor for the room temperature, so {0}" +
            " is compared with absolute temperatures and wider margins. A hot summer can look like " +
            "slightly worse cooling.", c.Name)
        });
      SortFindings(findings);

      ComponentHealth result = new ComponentHealth {
        Id = c.Id,
        Kind = c.Kind,
        Name = c.Name,
        SensorName = c.SensorName,
        HardwareName = c.HardwareName,
        SecondaryName = c.SecondaryName,
        FanName = c.FanName,
        IsPresent = c.Present,
        FirstSeen = c.FirstSeen,
        LastSeenUtc = c.LastSeenUtc,
        DaysRecorded = c.Days.Count,
        Verdict = verdict,
        Bands = bands,
        Findings = findings,
        Trends = BuildTrends(c),
        Learning = new CoolingLearning {
          Band = bestBand,
          BaselineDays = Math.Max(0, bestDays),
          Ready = ready,
          BaselineStart = c.BaselineStart,
          FromUser = c.BaselineFromUser,
          Text = ready ? Tr("Baseline complete") : TrF("{0} of {1} days", Math.Max(0, bestDays).ToString(CultureInfo.InvariantCulture),
            CoolingThresholds.BaselineDays.ToString(CultureInfo.InvariantCulture))
        }
      };
      result.Summary = Summarize(result, bands);
      return result;
    }

    /// <summary>
    /// The components whose idle temperatures stand in for the room: those
    /// with idle data on nearly every one of <paramref name="dates"/>. A
    /// fixed set, so a drive that is added or removed later does not move
    /// the reference.
    /// </summary>
    private HashSet<string> ReferenceSet(string id, List<DateTime> dates) {
      Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.Ordinal);
      foreach (DateTime date in dates)
        if (idleByDate.TryGetValue(date, out List<(string Id, double Temperature)>? list))
          foreach ((string other, double _) in list)
            if (other != id)
              counts[other] = counts.TryGetValue(other, out int n) ? n + 1 : 1;
      HashSet<string> set = new HashSet<string>(StringComparer.Ordinal);
      int needed = Math.Max(1, dates.Count - 2);
      foreach (KeyValuePair<string, int> pair in counts)
        if (pair.Value >= needed)
          set.Add(pair.Key);
      return set;
    }

    private DayValue ToValue(ComponentSnapshot c, DayRecord day, LoadBand band, BandDay d,
      HashSet<string> references) {
      DayValue v = new DayValue {
        Date = day.Date,
        Epoch = day.AmbientEpoch,
        Qualifies = d.Seconds >= CoolingThresholds.MinutesPerDay(band) * 60,
        Usable = d.Seconds >= ReferenceIdleMinutes * 60,
        Abs = d.Temperature.Mean,
        // Rise only when most of the day's samples had the room sensor.
        RiseAmbient = d.Rise.Count * 2 >= d.Temperature.Count ? d.Rise.Mean : double.NaN,
        RiseRelative = double.NaN,
        Power = d.Power.MeanOrNaN,
        Fan = d.Fan.MeanOrNaN,
        Duty = d.Duty.MeanOrNaN,
        Gap = d.Gap.MeanOrNaN,
        Load = d.Load.MeanOrNaN
      };
      if (references.Count > 0 &&
        idleByDate.TryGetValue(day.Date, out List<(string Id, double Temperature)>? others)) {
        double sum = 0;
        int n = 0;
        foreach ((string id, double temperature) in others) {
          if (!references.Contains(id))
            continue;
          sum += temperature;
          n++;
        }
        // Only when every reference component was there that day.
        if (n == references.Count)
          v.RiseRelative = v.Abs - sum / n;
      }
      return v;
    }

    // ---- metrics ----------------------------------------------------------------

    private static double Median(List<double> list) {
      if (list.Count == 0)
        return double.NaN;
      double[] sorted = list.ToArray();
      Array.Sort(sorted);
      int mid = sorted.Length / 2;
      return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    /// <summary>
    /// The consistency rule. <paramref name="recent"/> is in date order;
    /// <paramref name="relative"/> compares ratios instead of differences.
    /// Higher values are worse; pass negated values for the other direction.
    /// </summary>
    private static Judgement Judge(List<double> baseline, List<double> recent, double watch, double worse,
      bool relative) {
      Judgement j = new Judgement { Verdict = CoolingVerdict.Good };
      j.Baseline = Median(baseline);
      j.Recent = Median(recent);
      if (baseline.Count == 0 || recent.Count < CoolingThresholds.SuddenDays || double.IsNaN(j.Baseline) ||
        (relative && j.Baseline <= 0))
        return j;
      List<double> deltas = new List<double>(recent.Count);
      foreach (double r in recent)
        deltas.Add(relative ? r / j.Baseline - 1 : r - j.Baseline);
      double median = Median(deltas);
      j.Change = relative ? j.Recent / j.Baseline - 1 : j.Recent - j.Baseline;
      j.Compared = recent.Count;

      int n = deltas.Count;
      if (!double.IsNaN(worse) && n >= CoolingThresholds.SuddenDays &&
        deltas[n - 1] >= 2 * worse && deltas[n - 2] >= 2 * worse) {
        // A sudden change: report the last two days, not the window.
        j.Judged = true;
        j.Verdict = CoolingVerdict.Worse;
        j.Affected = Count(deltas, 2 * worse);
        j.Recent = (recent[n - 1] + recent[n - 2]) / 2;
        j.Change = relative ? j.Recent / j.Baseline - 1 : j.Recent - j.Baseline;
        return j;
      }
      if (n < CoolingThresholds.MinRecentDays)
        return j;
      j.Judged = true;
      if (!double.IsNaN(worse) && median >= worse && Count(deltas, worse) >= CoolingThresholds.ConsistentDays) {
        j.Verdict = CoolingVerdict.Worse;
        j.Affected = Count(deltas, worse);
      } else if (median >= watch && Count(deltas, watch) >= CoolingThresholds.ConsistentDays) {
        j.Verdict = CoolingVerdict.Watch;
        j.Affected = Count(deltas, watch);
      } else if (median <= -watch && CountBelow(deltas, -watch) >= CoolingThresholds.ConsistentDays) {
        j.Better = true;
        j.Affected = CountBelow(deltas, -watch);
      }
      return j;
    }

    private static int Count(List<double> values, double atLeast) {
      int n = 0;
      foreach (double v in values)
        if (v >= atLeast)
          n++;
      return n;
    }

    private static int CountBelow(List<double> values, double atMost) {
      int n = 0;
      foreach (double v in values)
        if (v <= atMost)
          n++;
      return n;
    }

    /// <summary>Chooses the best reference both windows have enough days for.</summary>
    private static CoolingReference ChooseRiseReference(List<DayValue> baseline, List<DayValue> recent,
      out int epoch) {
      epoch = recent.Count > 0 ? recent[recent.Count - 1].Epoch : 0;
      int e = epoch;
      if (CountWhere(baseline, v => !double.IsNaN(v.RiseAmbient) && v.Epoch == e) >= 4 &&
        CountWhere(recent, v => !double.IsNaN(v.RiseAmbient) && v.Epoch == e) >= CoolingThresholds.SuddenDays)
        return CoolingReference.Ambient;
      if (CountWhere(baseline, v => !double.IsNaN(v.RiseRelative)) >= 4 &&
        CountWhere(recent, v => !double.IsNaN(v.RiseRelative)) >= CoolingThresholds.SuddenDays)
        return CoolingReference.OtherComponents;
      return CoolingReference.Absolute;
    }

    private static int CountWhere(List<DayValue> list, Func<DayValue, bool> predicate) {
      int n = 0;
      foreach (DayValue v in list)
        if (predicate(v))
          n++;
      return n;
    }

    private static double RiseOf(in DayValue v, CoolingReference reference, int epoch) {
      switch (reference) {
        case CoolingReference.Ambient:
          return v.Epoch == epoch ? v.RiseAmbient : double.NaN;
        case CoolingReference.OtherComponents:
          return v.RiseRelative;
        default:
          return v.Abs;
      }
    }

    private bool JudgeRise(ComponentSnapshot c, LoadBand band, CoolingBandHealth health,
      List<DayValue> baseline, List<DayValue> recent, List<DayValue> idleDays, List<CoolingFinding> findings,
      ref CoolingVerdict verdict, ref bool absoluteNote) {
      CoolingReference reference = ChooseRiseReference(baseline, recent, out int epoch);
      health.Reference = reference;

      double watch, worse;
      bool loaded = band == LoadBand.Medium || band == LoadBand.Heavy;
      if (band == LoadBand.Idle) {
        switch (reference) {
          case CoolingReference.Ambient:
            watch = CoolingThresholds.IdleRiseWatch;
            worse = CoolingThresholds.IdleRiseWorse;
            break;
          case CoolingReference.OtherComponents:
            watch = CoolingThresholds.RelativeRiseWatch;
            worse = CoolingThresholds.RelativeRiseWorse;
            break;
          default:
            watch = CoolingThresholds.AbsoluteRiseWatch;
            worse = double.NaN;
            break;
        }
      } else if (reference == CoolingReference.Absolute) {
        return false;   // loaded temperatures without any room reference say too little
      } else if (band == LoadBand.Light) {
        watch = CoolingThresholds.LightRiseWatch + (reference == CoolingReference.Ambient ? 0 : 2);
        worse = double.NaN;
      } else if (!c.HasPower) {
        watch = CoolingThresholds.LoadedRiseWatch;
        worse = double.NaN;
      } else {
        watch = double.NaN;   // judged per watt instead
        worse = double.NaN;
      }

      // Like with like: outside idle, only days with a similar load (and power).
      double baseLoad = MedianOf(baseline, v => v.Load);
      double basePower = MedianOf(baseline, v => v.Power);
      List<double> b = new List<double>();
      List<double> r = new List<double>();
      foreach (DayValue v in baseline) {
        double x = RiseOf(v, reference, epoch);
        if (!double.IsNaN(x))
          b.Add(x);
      }
      foreach (DayValue v in recent) {
        double x = RiseOf(v, reference, epoch);
        if (double.IsNaN(x))
          continue;
        if (band != LoadBand.Idle) {
          if (!double.IsNaN(baseLoad) && !double.IsNaN(v.Load) &&
            Math.Abs(v.Load - baseLoad) > CoolingThresholds.SimilarLoad)
            continue;
          if (!double.IsNaN(basePower) && !double.IsNaN(v.Power) && basePower > 0 &&
            (v.Power / basePower > 1.25 || basePower / v.Power > 1.25))
            continue;
        }
        r.Add(x);
      }
      health.BaselineRise = Median(b);
      health.RecentRise = Median(r);
      if (double.IsNaN(watch))
        return false;

      Judgement j = Judge(b, r, watch, worse, false);
      if (!j.Judged)
        return false;
      if (reference == CoolingReference.Absolute && band == LoadBand.Idle)
        absoluteNote = true;

      // Idle power that rose a lot explains a warmer idle; say so instead.
      if (band == LoadBand.Idle && c.HasPower && j.Verdict >= CoolingVerdict.Watch) {
        double recentPower = MedianOf(recent, v => v.Power);
        if (!double.IsNaN(basePower) && !double.IsNaN(recentPower) &&
          recentPower > basePower * 1.3 && recentPower - basePower >= 5) {
          findings.Add(Finding(c, CoolingFindingKind.Note, CoolingVerdict.Good, CoolingMetric.TemperatureRise,
            band, reference, TrF("{0} uses more power at idle", c.Name),
            TrF("{0} draws more power at idle than {1} ({2} → {3}), so its idle temperature is not compared. " +
              "A changed power plan or background work can cause this.", c.Name, Ref(c), Watts(basePower),
              Watts(recentPower)), basePower, recentPower, recentPower - basePower, "W", j));
          return true;
        }
      }

      string bandText = BandText(band);
      if (j.Verdict >= CoolingVerdict.Watch) {
        CoolingFindingKind kind = j.Verdict == CoolingVerdict.Worse ? CoolingFindingKind.Worse : CoolingFindingKind.Watch;
        string title, message;
        if (reference == CoolingReference.Absolute) {
          title = TrF("{0} idles {1} warmer", c.Name, Delta(j.Change));
          message = TrF("{0} idles at {1}, {2} warmer than {3} ({4}). Room temperature is unknown on this PC, " +
            "so a warm room can cause this too. {5}", c.Name, Temp(j.Recent), Delta(j.Change), Ref(c),
            Temp(j.Baseline), Causes(c.Kind));
        } else {
          bool ambient = reference == CoolingReference.Ambient;
          bool idle = band == LoadBand.Idle;
          title = idle
            ? TrF("{0} idles {1} warmer", c.Name, Delta(j.Change))
            : TrF("{0} runs {1} warmer in {2} use", c.Name, Delta(j.Change), bandText);
          object[] args = { c.Name, Delta(j.Change), Ref(c), Delta(j.Baseline), Delta(j.Recent), Causes(c.Kind), bandText };
          if (idle)
            message = ambient
              ? TrF("{0} idles {1} warmer above room temperature than {2} (baseline {3} over room, now {4}). {5}", args)
              : TrF("{0} idles {1} warmer above your other components than {2} (baseline {3} above the others, " +
                "now {4}). Room temperature is unknown on this PC, so it is compared with the other components " +
                "instead. {5}", args);
          else
            message = ambient
              ? TrF("{0} runs {1} warmer above room temperature in {6} use than {2} (baseline {3} over room, " +
                "now {4}). {5}", args)
              : TrF("{0} runs {1} warmer above your other components in {6} use than {2} (baseline {3} above the " +
                "others, now {4}). Room temperature is unknown on this PC, so it is compared with the other " +
                "components instead. {5}", args);
        }
        findings.Add(Finding(c, kind, j.Verdict, CoolingMetric.TemperatureRise, band, reference, title, message,
          j.Baseline, j.Recent, j.Change, "°C", j));
        if (j.Verdict > verdict)
          verdict = j.Verdict;
      } else if (j.Better && band == LoadBand.Idle) {
        object[] args = { c.Name, Delta(-j.Change), Ref(c), Delta(j.Baseline), Delta(j.Recent) };
        string message = reference == CoolingReference.Ambient
          ? TrF("{0} idles {1} cooler above room temperature than {2} (baseline {3}, now {4}).", args)
          : reference == CoolingReference.OtherComponents
            ? TrF("{0} idles {1} cooler relative to your other components than {2} (baseline {3}, now {4}).", args)
            : TrF("{0} idles {1} cooler than {2} (baseline {3}, now {4}).", args);
        findings.Add(Finding(c, CoolingFindingKind.Better, CoolingVerdict.Good, CoolingMetric.TemperatureRise,
          band, reference, TrF("{0} idles {1} cooler", c.Name, Delta(-j.Change)),
          message, j.Baseline, j.Recent, j.Change, "°C", j));
      }
      return true;
    }

    private static double MedianOf(List<DayValue> list, Func<DayValue, double> pick) {
      List<double> values = new List<double>();
      foreach (DayValue v in list) {
        double x = pick(v);
        if (!double.IsNaN(x))
          values.Add(x);
      }
      return Median(values);
    }

    private static double MinPower(CoolingComponentKind kind) {
      return kind == CoolingComponentKind.Gpu ? CoolingThresholds.MinGpuPower : CoolingThresholds.MinCpuPower;
    }

    /// <summary>
    /// °C per watt over idle, per day: (T − T idle) / (P − P idle), with the
    /// same day's idle when it has one, else the window's median idle (with
    /// a room sensor only, since the room may differ between days).
    /// </summary>
    private static List<double> Resistances(List<DayValue> days, List<DayValue> idleDays,
      CoolingReference reference, int epoch, double minPower, double basePower) {
      List<double> result = new List<double>();
      if (days.Count == 0)
        return result;
      DateTime from = days[0].Date, to = days[days.Count - 1].Date;
      List<double> windowIdleT = new List<double>();
      List<double> windowIdleP = new List<double>();
      Dictionary<DateTime, DayValue> idleByDay = new Dictionary<DateTime, DayValue>();
      foreach (DayValue idle in idleDays) {
        if (!idle.Usable || idle.Date < from || idle.Date > to)
          continue;
        idleByDay[idle.Date] = idle;
        double t = reference == CoolingReference.Ambient ? RiseOf(idle, reference, epoch) : idle.Abs;
        if (!double.IsNaN(t) && !double.IsNaN(idle.Power)) {
          windowIdleT.Add(t);
          windowIdleP.Add(idle.Power);
        }
      }
      double medianT = Median(windowIdleT), medianP = Median(windowIdleP);
      foreach (DayValue v in days) {
        if (double.IsNaN(v.Power) || v.Power < minPower)
          continue;
        if (!double.IsNaN(basePower) && (v.Power / basePower > CoolingThresholds.PowerRatioLimit ||
          basePower / v.Power > CoolingThresholds.PowerRatioLimit))
          continue;
        double t = reference == CoolingReference.Ambient ? RiseOf(v, reference, epoch) : v.Abs;
        if (double.IsNaN(t))
          continue;
        double idleT = double.NaN, idleP = double.NaN;
        if (idleByDay.TryGetValue(v.Date, out DayValue idle)) {
          idleT = reference == CoolingReference.Ambient ? RiseOf(idle, reference, epoch) : idle.Abs;
          idleP = idle.Power;
        }
        if ((double.IsNaN(idleT) || double.IsNaN(idleP)) && reference == CoolingReference.Ambient) {
          idleT = medianT;
          idleP = medianP;
        }
        // Too small a step over idle is mostly sensor resolution (whole degrees).
        if (double.IsNaN(idleT) || double.IsNaN(idleP) || v.Power - idleP < minPower / 2 ||
          t - idleT < CoolingThresholds.MinResistanceRise)
          continue;
        result.Add((t - idleT) / (v.Power - idleP));
      }
      return result;
    }

    private bool JudgeResistance(ComponentSnapshot c, LoadBand band, CoolingBandHealth health,
      List<DayValue> baseline, List<DayValue> recent, List<DayValue> idleDays, List<CoolingFinding> findings,
      ref CoolingVerdict verdict) {
      if (!c.HasPower)
        return false;
      // The power stage heats slowly and only a little in medium use; its
      // medium-band ratio is mostly session length. Heavy use only.
      if (c.Kind == CoolingComponentKind.Vrm && band != LoadBand.Heavy)
        return false;
      double minPower = MinPower(c.Kind);
      double basePower = MedianOf(baseline, v => v.Power);
      if (double.IsNaN(basePower) || basePower < minPower)
        return false;

      CoolingReference reference = CoolingReference.Ambient;
      int epoch = recent.Count > 0 ? recent[recent.Count - 1].Epoch : 0;
      List<double> b = Resistances(baseline, idleDays, reference, epoch, minPower, double.NaN);
      List<double> r = Resistances(recent, idleDays, reference, epoch, minPower, basePower);
      if (b.Count < 4 || r.Count < CoolingThresholds.SuddenDays) {
        reference = CoolingReference.SameDayIdle;
        b = Resistances(baseline, idleDays, reference, epoch, minPower, double.NaN);
        r = Resistances(recent, idleDays, reference, epoch, minPower, basePower);
        if (b.Count < 4 || r.Count < CoolingThresholds.SuddenDays)
          return false;
      }
      Judgement j = Judge(b, r, CoolingThresholds.ResistanceWatch, CoolingThresholds.ResistanceWorse, true);
      health.BaselineResistance = j.Baseline;
      health.RecentResistance = j.Recent;
      if (!j.Judged)
        return false;
      if (j.Verdict >= CoolingVerdict.Watch) {
        double recentPower = MedianOf(recent, v => v.Power);
        string percent = Percent(j.Change);
        findings.Add(Finding(c, j.Verdict == CoolingVerdict.Worse ? CoolingFindingKind.Worse : CoolingFindingKind.Watch,
          j.Verdict, CoolingMetric.ThermalResistance, band, reference,
          TrF("{0}: {1} hotter per watt under {2} load", c.Name, percent, BandText(band)),
          TrF("Under {0} load {1} now runs {2} hotter per watt than {3} ({4} → {5} over idle, at about {6}). {7}",
            BandText(band), c.Name, percent, Ref(c), PerWatt(j.Baseline), PerWatt(j.Recent), Watts(recentPower),
            Causes(c.Kind)), j.Baseline, j.Recent, j.Change, "°C/W", j));
        if (j.Verdict > verdict)
          verdict = j.Verdict;
      }
      return true;
    }

    private bool JudgeHotSpot(ComponentSnapshot c, LoadBand band, List<DayValue> baseline, List<DayValue> recent,
      List<CoolingFinding> findings, ref CoolingVerdict verdict) {
      if (c.SecondaryName == null)
        return false;
      double basePower = MedianOf(baseline, v => v.Power);
      List<double> b = new List<double>();
      List<double> r = new List<double>();
      foreach (DayValue v in baseline)
        if (!double.IsNaN(v.Gap))
          b.Add(v.Gap);
      foreach (DayValue v in recent) {
        if (double.IsNaN(v.Gap))
          continue;
        if (!double.IsNaN(basePower) && !double.IsNaN(v.Power) && basePower > 0 &&
          (v.Power / basePower > 1.25 || basePower / v.Power > 1.25))
          continue;
        r.Add(v.Gap);
      }
      if (b.Count < 4)
        return false;
      Judgement j = Judge(b, r, CoolingThresholds.HotSpotGapWatch, CoolingThresholds.HotSpotGapWorse, false);
      if (!j.Judged)
        return false;
      if (j.Verdict >= CoolingVerdict.Watch) {
        findings.Add(Finding(c, j.Verdict == CoolingVerdict.Worse ? CoolingFindingKind.Worse : CoolingFindingKind.Watch,
          j.Verdict, CoolingMetric.HotSpotGap, band, CoolingReference.Absolute,
          TrF("Hot spot gap grew {0}", Delta(j.Change)),
          TrF("The hot spot of the {0} now runs {1} above the core under {2} load, {3} more than {4} ({5} → {1}). " +
            "A growing gap usually means the thermal paste is drying out or being pumped out.", c.Name,
            Delta(j.Recent), BandText(band), Delta(j.Change), Ref(c), Delta(j.Baseline)),
          j.Baseline, j.Recent, j.Change, "°C", j));
        if (j.Verdict > verdict)
          verdict = j.Verdict;
      }
      return true;
    }

    /// <summary>
    /// Fan speed under identical conditions: the same temperature (where a
    /// fan curve gives the same setting), the same rise over the room (so
    /// the room is the same too) and the same power. A healthy cooler then
    /// needs the same speed; more speed means it needs more air for the same
    /// work (a target-temperature controller compensating) or the curve changed.
    /// </summary>
    private bool JudgeFanAtTemperature(ComponentSnapshot c, LoadBand band, CoolingBandHealth health,
      List<DayValue> baseline, List<DayValue> recent, List<CoolingFinding> findings, ref CoolingVerdict verdict) {
      if (c.FanName == null)
        return false;
      double baseFan = MedianOf(baseline, v => v.Fan);
      double baseTemp = MedianOf(baseline, v => v.Abs);
      double basePower = MedianOf(baseline, v => v.Power);
      double baseLoad = MedianOf(baseline, v => v.Load);
      CoolingReference reference = ChooseRiseReference(baseline, recent, out int epoch);
      double baseRise = MedianOf(baseline, v => RiseOf(v, reference, epoch));
      health.BaselineFanRpm = baseFan;
      if (double.IsNaN(baseFan) || baseFan < CoolingThresholds.MinFanRpm)
        return false;
      List<double> b = new List<double>();
      List<double> r = new List<double>();
      foreach (DayValue v in baseline)
        if (!double.IsNaN(v.Fan))
          b.Add(v.Fan);
      foreach (DayValue v in recent) {
        if (double.IsNaN(v.Fan) || Math.Abs(v.Abs - baseTemp) > CoolingThresholds.SimilarTemperature)
          continue;
        if (reference != CoolingReference.Absolute) {
          double rise = RiseOf(v, reference, epoch);
          if (double.IsNaN(rise) || double.IsNaN(baseRise) ||
            Math.Abs(rise - baseRise) > CoolingThresholds.SimilarTemperature)
            continue;
        }
        if (!double.IsNaN(basePower) && !double.IsNaN(v.Power) && basePower > 0 &&
          (v.Power / basePower > 1.15 || basePower / v.Power > 1.15))
          continue;
        if (!double.IsNaN(baseLoad) && !double.IsNaN(v.Load) && Math.Abs(v.Load - baseLoad) > CoolingThresholds.SimilarLoad)
          continue;
        r.Add(v.Fan);
      }
      health.RecentFanRpm = Median(r);
      Judgement j = Judge(b, r, CoolingThresholds.FanWatch, double.NaN, true);
      if (!j.Judged)
        return false;
      if (j.Verdict >= CoolingVerdict.Watch) {
        string fan = c.FanName;
        findings.Add(Finding(c, CoolingFindingKind.Watch, CoolingVerdict.Watch, CoolingMetric.FanSpeedAtTemperature,
          band, CoolingReference.Absolute, TrF("{0} works {1} harder", fan, Percent(j.Change)),
          TrF("The {0} spins {1} faster than {2} at the same temperature ({3} → {4} in {5} use). The cooler needs " +
            "more airflow to hold the same temperature, typically because of dust, a clogged filter or a weakening " +
            "pump. A changed fan curve does the same.", fan, Percent(j.Change), Ref(c), Rpm(j.Baseline),
            Rpm(j.Recent), BandText(band)), j.Baseline, j.Recent, j.Change, "RPM", j));
        if (verdict < CoolingVerdict.Watch)
          verdict = CoolingVerdict.Watch;
      }
      return true;
    }

    private bool JudgeFanAtDuty(ComponentSnapshot c, LoadBand band, List<DayValue> baseline, List<DayValue> recent,
      List<CoolingFinding> findings, ref CoolingVerdict verdict) {
      if (c.FanName == null)
        return false;
      double baseDuty = MedianOf(baseline, v => v.Duty);
      double baseFan = MedianOf(baseline, v => v.Fan);
      if (double.IsNaN(baseDuty) || baseDuty < 20 || double.IsNaN(baseFan) || baseFan < CoolingThresholds.MinFanRpm)
        return false;
      // Slower is worse here: compare negated speeds.
      List<double> b = new List<double>();
      List<double> r = new List<double>();
      foreach (DayValue v in baseline)
        if (!double.IsNaN(v.Fan) && !double.IsNaN(v.Duty) && Math.Abs(v.Duty - baseDuty) <= CoolingThresholds.SimilarDuty)
          b.Add(2 * baseFan - v.Fan);
      foreach (DayValue v in recent)
        if (!double.IsNaN(v.Fan) && !double.IsNaN(v.Duty) && Math.Abs(v.Duty - baseDuty) <= CoolingThresholds.SimilarDuty)
          r.Add(2 * baseFan - v.Fan);
      if (b.Count < 4)
        return false;
      Judgement j = Judge(b, r, CoolingThresholds.FanWatch, double.NaN, true);
      if (!j.Judged)
        return false;
      if (j.Verdict >= CoolingVerdict.Watch) {
        double before = 2 * baseFan - j.Baseline, now = 2 * baseFan - j.Recent;
        double change = now / before - 1;
        string fan = c.FanName;
        findings.Add(Finding(c, CoolingFindingKind.Watch, CoolingVerdict.Watch, CoolingMetric.FanSpeedAtDuty,
          band, CoolingReference.Absolute, TrF("{0} {1} slower", fan, Percent(-change)),
          TrF("The {0} turns {1} slower than {2} at the same fan setting ({3} → {4} at about {5} %). A worn " +
            "bearing or something touching the blades can cause this.", fan, Percent(-change), Ref(c), Rpm(before),
            Rpm(now), baseDuty.ToString("0", CultureInfo.InvariantCulture)), before, now, change, "RPM", j));
        if (verdict < CoolingVerdict.Watch)
          verdict = CoolingVerdict.Watch;
      }
      return true;
    }

    // ---- after a baseline reset -------------------------------------------------

    private void AddAfterResetFindings(ComponentSnapshot c, List<DayValue>[] values, List<CoolingFinding> findings) {
      EventRecord? reset = null;
      foreach (EventRecord e in input.Events)
        if (e.Kind == CoolingEventKind.BaselineReset && e.Before.ContainsKey(c.Id) &&
          (e.ComponentId == null || e.ComponentId == c.Id))
          reset = e;
      if (reset == null || (input.Today - reset.LocalDate).TotalDays > 90)
        return;
      BeforeValues before = reset.Before[c.Id];
      double prior = before.Rise[(int)LoadBand.Idle];
      if (double.IsNaN(prior))
        return;
      List<double> after = new List<double>();
      foreach (DayValue v in values[(int)LoadBand.Idle]) {
        if (v.Date <= reset.LocalDate || v.Date >= input.Today || !v.Qualifies)
          continue;
        double x = RiseOf(v, before.Reference, before.AmbientEpoch);
        if (!double.IsNaN(x))
          after.Add(x);
        if (after.Count == CoolingThresholds.BaselineDays)
          break;
      }
      if (after.Count < CoolingThresholds.MinRecentDays)
        return;
      double now = Median(after);
      double change = now - prior;
      if (Math.Abs(change) < 2)
        return;
      string amount = Delta(Math.Abs(change));
      bool cooler = change < 0;
      string what = before.Reference == CoolingReference.Ambient
          ? (cooler ? TrF("{0} cooler above room temperature", amount) : TrF("{0} warmer above room temperature", amount))
        : before.Reference == CoolingReference.OtherComponents
          ? (cooler ? TrF("{0} cooler relative to your other components", amount)
            : TrF("{0} warmer relative to your other components", amount))
        : (cooler ? TrF("{0} cooler", amount) : TrF("{0} warmer", amount));
      string note = string.IsNullOrWhiteSpace(reset.Note) ? "" : " (" + reset.Note!.Trim() + ")";
      findings.Add(new CoolingFinding {
        ComponentId = c.Id, ComponentName = c.Name, ComponentKind = c.Kind,
        Kind = CoolingFindingKind.AfterBaselineReset,
        Verdict = CoolingVerdict.Good,
        Metric = CoolingMetric.TemperatureRise, Band = LoadBand.Idle, Reference = before.Reference,
        Title = cooler ? TrF("{0} cooler since {1}", amount, DateText(reset.LocalDate))
          : TrF("{0} warmer since {1}", amount, DateText(reset.LocalDate)),
        Message = TrF("Since the new baseline on {0}{1}, {2} idles {3} (before {4}, now {5}).", DateText(reset.LocalDate),
          note, c.Name, what, before.Reference == CoolingReference.Absolute ? Temp(prior) : Delta(prior),
          before.Reference == CoolingReference.Absolute ? Temp(now) : Delta(now)),
        BaselineValue = prior, RecentValue = now, Change = change, Unit = "°C",
        DaysAffected = after.Count, DaysCompared = after.Count, Since = reset.LocalDate
      });
    }

    /// <summary>
    /// The current level of a component per band (median of the last seven
    /// qualifying days, today included), stored with a baseline reset so
    /// the change it brings can be shown later.
    /// </summary>
    internal static BeforeValues CurrentLevel(ComponentSnapshot c, DateTime today, int currentEpoch,
      Dictionary<DateTime, List<(string Id, double Temperature)>>? idle) {
      EvaluationInput dummy = new EvaluationInput { Today = today.AddDays(1) };
      CoolingEvaluator evaluator = new CoolingEvaluator(dummy);
      if (idle != null)
        foreach (KeyValuePair<DateTime, List<(string, double)>> pair in idle)
          evaluator.idleByDate[pair.Key] = pair.Value;

      List<DateTime> referenceDates = new List<DateTime>();
      for (int i = c.Days.Count - 1; i >= 0 && referenceDates.Count < CoolingThresholds.RecentDays; i--) {
        BandDay? idleDay = c.Days[i][LoadBand.Idle];
        if (idleDay != null && idleDay.Seconds >= ReferenceIdleMinutes * 60)
          referenceDates.Add(c.Days[i].Date);
      }
      HashSet<string> references = evaluator.ReferenceSet(c.Id, referenceDates);
      List<DayValue>[] values = new List<DayValue>[CoolingBands.Count];
      for (int b = 0; b < values.Length; b++) {
        values[b] = new List<DayValue>();
        foreach (DayRecord day in c.Days) {
          BandDay? band = day.Bands[b];
          if (band != null && band.Temperature.Count > 0 && day.Date >= today.AddDays(-CoolingThresholds.RecentWindowDays))
            values[b].Add(evaluator.ToValue(c, day, (LoadBand)b, band, references));
        }
      }
      List<DayValue> idleRecent = Latest(values[(int)LoadBand.Idle]);
      CoolingReference reference = ChooseRiseReference(idleRecent, idleRecent, out int epoch);
      if (reference == CoolingReference.Ambient && epoch != currentEpoch)
        reference = CoolingReference.OtherComponents;
      BeforeValues before = new BeforeValues(reference, currentEpoch);
      for (int b = 0; b < CoolingBands.Count; b++) {
        List<DayValue> recent = Latest(values[b]);
        List<double> rises = new List<double>();
        foreach (DayValue v in recent) {
          double x = RiseOf(v, reference, currentEpoch);
          if (!double.IsNaN(x))
            rises.Add(x);
        }
        before.Rise[b] = Median(rises);
        if ((LoadBand)b == LoadBand.Medium || (LoadBand)b == LoadBand.Heavy) {
          List<double> r = Resistances(recent, values[(int)LoadBand.Idle], CoolingReference.Ambient, currentEpoch,
            MinPower(c.Kind), double.NaN);
          before.Resistance[b] = Median(r);
        }
      }
      return before;
    }

    private static List<DayValue> Latest(List<DayValue> days) {
      List<DayValue> result = new List<DayValue>();
      for (int i = days.Count - 1; i >= 0 && result.Count < CoolingThresholds.RecentDays; i--)
        if (days[i].Qualifies || (i == days.Count - 1 && days[i].Usable))
          result.Insert(0, days[i]);
      return result;
    }

    internal Dictionary<DateTime, List<(string Id, double Temperature)>> IdleByDate {
      get { return idleByDate; }
    }

    internal static Dictionary<DateTime, List<(string Id, double Temperature)>> BuildIdleIndex(
      List<ComponentSnapshot> components) {
      CoolingEvaluator evaluator = new CoolingEvaluator(new EvaluationInput { Components = components });
      foreach (ComponentSnapshot component in components)
        foreach (DayRecord day in component.Days) {
          BandDay? idle = day[LoadBand.Idle];
          if (idle == null || idle.Seconds < ReferenceIdleMinutes * 60 || idle.Temperature.Count == 0)
            continue;
          if (!evaluator.idleByDate.TryGetValue(day.Date, out List<(string, double)>? list)) {
            list = new List<(string, double)>();
            evaluator.idleByDate[day.Date] = list;
          }
          list.Add((component.Id, idle.Temperature.Mean));
        }
      return evaluator.idleByDate;
    }

    // ---- summaries and trends ---------------------------------------------------

    private static CoolingBandSummary? Summarize(ComponentSnapshot c, LoadBand band, List<DayValue> days) {
      if (days.Count == 0)
        return null;
      HashSet<DateTime> dates = new HashSet<DateTime>();
      foreach (DayValue v in days)
        dates.Add(v.Date);
      RunningStats t = default, rise = default, ambient = default, power = default, fan = default,
        duty = default, gap = default, load = default;
      double seconds = 0;
      int[] riseBins = new int[HistogramBins.Bins];
      int[] tempBins = new int[HistogramBins.Bins];
      foreach (DayRecord day in c.Days) {
        if (!dates.Contains(day.Date))
          continue;
        BandDay? d = day[band];
        if (d == null)
          continue;
        seconds += d.Seconds;
        t.Merge(d.Temperature);
        rise.Merge(d.Rise);
        ambient.Merge(d.Ambient);
        power.Merge(d.Power);
        fan.Merge(d.Fan);
        duty.Merge(d.Duty);
        gap.Merge(d.Gap);
        load.Merge(d.Load);
        HistogramBins.Add(riseBins, d.RiseHistogram);
        HistogramBins.Add(tempBins, d.TemperatureHistogram);
      }
      CoolingBandSummary s = new CoolingBandSummary {
        Days = days.Count,
        Hours = seconds / 3600,
        FirstDate = days[0].Date,
        LastDate = days[days.Count - 1].Date,
        MeanTemperature = t.MeanOrNaN,
        MaxTemperature = t.Count > 0 ? t.Max : double.NaN,
        MeanRise = rise.MeanOrNaN,
        P95Rise = HistogramBins.Percentile(riseBins, 0.95),
        MaxRise = rise.Count > 0 ? rise.Max : double.NaN,
        P95Temperature = HistogramBins.Percentile(tempBins, 0.95),
        MeanAmbient = ambient.MeanOrNaN,
        MeanPower = power.MeanOrNaN,
        MeanFanRpm = fan.MeanOrNaN,
        MeanDuty = duty.MeanOrNaN,
        MeanLoad = load.MeanOrNaN,
        HotSpotGap = gap.MeanOrNaN
      };
      if (rise.Count > 0 && power.Count > 0 && power.Mean >= MinPower(c.Kind))
        s.Resistance = rise.Mean / power.Mean;
      return s;
    }

    private static IReadOnlyList<CoolingTrend> BuildTrends(ComponentSnapshot c) {
      CoolingTrend[] trends = new CoolingTrend[CoolingBands.Count];
      for (int b = 0; b < CoolingBands.Count; b++) {
        List<CoolingTrendPoint> weeks = new List<CoolingTrendPoint>();
        DateTime week = DateTime.MinValue;
        RunningStats t = default, rise = default, ambient = default, power = default, fan = default;
        double seconds = 0;
        void Close() {
          if (t.Count == 0)
            return;
          CoolingTrendPoint p = new CoolingTrendPoint {
            WeekStart = week, Hours = seconds / 3600, MeanTemperature = t.Mean, MeanRise = rise.MeanOrNaN,
            MeanAmbient = ambient.MeanOrNaN, MeanPower = power.MeanOrNaN, MeanFanRpm = fan.MeanOrNaN
          };
          if (rise.Count > 0 && power.Count > 0 && power.Mean >= MinPower(c.Kind))
            p.Resistance = rise.Mean / power.Mean;
          weeks.Add(p);
        }
        foreach (DayRecord day in c.Days) {
          BandDay? d = day.Bands[b];
          if (d == null)
            continue;
          DateTime monday = day.Date.AddDays(-(((int)day.Date.DayOfWeek + 6) % 7));
          if (monday != week) {
            Close();
            week = monday;
            t = default; rise = default; ambient = default; power = default; fan = default;
            seconds = 0;
          }
          seconds += d.Seconds;
          t.Merge(d.Temperature);
          rise.Merge(d.Rise);
          ambient.Merge(d.Ambient);
          power.Merge(d.Power);
          fan.Merge(d.Fan);
        }
        Close();
        trends[b] = new CoolingTrend((LoadBand)b, weeks);
      }
      return trends;
    }

    private string Summarize(ComponentHealth c, CoolingBandHealth[] bands) {
      if (c.Findings.Count > 0 && c.Verdict >= CoolingVerdict.Watch)
        return c.Findings[0].Title + ".";
      if (c.Verdict == CoolingVerdict.Learning)
        return c.Learning.Ready
          ? Tr("Baseline complete; waiting for more recent days to compare.")
          : TrF("Learning how warm it runs: {0}.", c.Learning.Text);
      CoolingBandHealth idle = bands[(int)LoadBand.Idle];
      if (!double.IsNaN(idle.RecentRise) && idle.Reference == CoolingReference.Ambient)
        return TrF("Cooling as good as {0} (idles {1} above room temperature).",
          Ref(c.Learning.FromUser, c.Learning.BaselineStart), Delta(idle.RecentRise));
      return TrF("Cooling as good as {0}.", Ref(c.Learning.FromUser, c.Learning.BaselineStart));
    }

    // ---- text -------------------------------------------------------------------

    private CoolingFinding Finding(ComponentSnapshot c, CoolingFindingKind kind, CoolingVerdict verdict,
      CoolingMetric metric, LoadBand band, CoolingReference reference, string title, string message,
      double baseline, double recent, double change, string unit, Judgement j) {
      return new CoolingFinding {
        ComponentId = c.Id, ComponentName = c.Name, ComponentKind = c.Kind,
        Kind = kind, Verdict = verdict, Metric = metric, Band = band, Reference = reference,
        Title = title, Message = message,
        BaselineValue = baseline, RecentValue = recent, Change = change, Unit = unit,
        DaysAffected = j.Affected, DaysCompared = j.Compared
      };
    }

    private string Ref(ComponentSnapshot c) {
      return Ref(c.BaselineFromUser, c.BaselineStart);
    }

    private static string Ref(bool fromUser, DateTime start) {
      return fromUser ? TrF("after your new baseline of {0}", DateText(start)) : Tr("in your first week");
    }

    private static string DateText(DateTime date) {
      OpenHardwareMonitor.Localization.Catalog language = OpenHardwareMonitor.Localization.Translations.Current;
      return date.ToString(Tr("d MMM yyyy"), language.IsSource ? CultureInfo.InvariantCulture : language.Culture);
    }

    private static string BandText(LoadBand band) {
      switch (band) {
        case LoadBand.Idle: return Tr("idle");
        case LoadBand.Light: return Tr("light");
        case LoadBand.Medium: return Tr("medium");
        default: return Tr("heavy");
      }
    }

    /// <summary>A temperature difference in the user's unit.</summary>
    private string Delta(double celsius) {
      if (input.Fahrenheit)
        return (celsius * 1.8).ToString("0", CultureInfo.InvariantCulture) + " °F";
      return celsius.ToString("0", CultureInfo.InvariantCulture) + " °C";
    }

    private string Temp(double celsius) {
      if (input.Fahrenheit)
        return (celsius * 1.8 + 32).ToString("0", CultureInfo.InvariantCulture) + " °F";
      return celsius.ToString("0", CultureInfo.InvariantCulture) + " °C";
    }

    private static string Percent(double fraction) {
      return (fraction * 100).ToString("0", CultureInfo.InvariantCulture) + " %";
    }

    private static string Watts(double watts) {
      return watts.ToString("0", CultureInfo.InvariantCulture) + " W";
    }

    private static string Rpm(double rpm) {
      return rpm.ToString("0", CultureInfo.InvariantCulture) + " RPM";
    }

    private static string PerWatt(double value) {
      return value.ToString("0.000", CultureInfo.InvariantCulture) + " °C/W";
    }

    private static string Causes(CoolingComponentKind kind) {
      switch (kind) {
        case CoolingComponentKind.Cpu:
          return Tr("Common causes: dust in the cooler or filters, a slower fan or pump, or dried thermal paste.");
        case CoolingComponentKind.Gpu:
          return Tr("Common causes: dust in the graphics card's heatsink, a worn fan, or dried thermal paste or pads.");
        case CoolingComponentKind.Drive:
          return Tr("Common causes: less airflow over the drive, or a heatsink that lost contact.");
        case CoolingComponentKind.Vrm:
          return Tr("Common causes: less airflow over the motherboard, dust on the VRM heatsink, or a slower case fan.");
        case CoolingComponentKind.Chipset:
          return Tr("Common causes: less airflow in the case, or dust on the chipset heatsink.");
        default:
          return Tr("Common causes: less airflow in the case.");
      }
    }
  }
}
