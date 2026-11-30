/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.History {

  /// <summary>
  /// Reads each fan's speed and setting from the long history for fan wear:
  /// minute slices for the last 30 days, quarter hours before. A fan's
  /// setting is the control sensor with the same index on the same chip
  /// ("/lpc/it8689e/fan/1" and "/lpc/it8689e/control/1"). Off the UI thread.
  /// </summary>
  public static class FanWearHistory {

    /// <summary>The control sensor that sets a fan, by the identifiers' convention; null when it does not follow it.</summary>
    public static string? ControlFor(string fanId) {
      int i = fanId.LastIndexOf("/fan/", StringComparison.Ordinal);
      if (i < 0)
        return null;
      return fanId.Substring(0, i) + "/control/" + fanId.Substring(i + "/fan/".Length);
    }

    /// <summary>Every recorded fan with its setting, if recorded too.</summary>
    public static List<FanSeries> Read(LongHistoryService history, DateTime nowUtc) {
      List<FanSeries> fans = new List<FanSeries>();
      if (!history.IsLoaded)
        return fans;
      int days = history.RetentionDays;
      DateTime from = LongHistoryStore.TierCutoff(HistoryTier.Quarter, nowUtc, days);
      DateTime split = LongHistoryStore.TierCutoff(HistoryTier.Minute, nowUtc, days);
      DateTime until = nowUtc.AddMinutes(1);
      // Every fan and its setting, read in one pass over the files per tier.
      List<(HistorySeriesInfo Fan, HistorySeriesInfo? Control)> pairs = new List<(HistorySeriesInfo, HistorySeriesInfo?)>();
      Dictionary<int, List<HistoryPoint>>[] tiers = { new Dictionary<int, List<HistoryPoint>>(), new Dictionary<int, List<HistoryPoint>>(),
        new Dictionary<int, List<HistoryPoint>>() };
      foreach (HistorySeriesInfo info in history.Series) {
        if (info.SensorType != SensorType.Fan)
          continue;
        string? controlId = ControlFor(info.Sensor);
        HistorySeriesInfo? control = controlId != null ? history.FindSeries(controlId) : null;
        pairs.Add((info, control));
        foreach (Dictionary<int, List<HistoryPoint>> t in tiers) {
          t[info.Id] = new List<HistoryPoint>();
          if (control != null)
            t[control.Id] = new List<HistoryPoint>();
        }
      }
      if (pairs.Count == 0)
        return fans;
      // Only what fan wear compares: the first two weeks of the history and
      // the last 30 days (stops), in quarter hours; the last week in minutes.
      DateTime first = until;
      foreach ((HistorySeriesInfo fan, HistorySeriesInfo? _) in pairs)
        if (fan.FirstUtc < first)
          first = fan.FirstUtc;
      if (first < from)
        first = from;
      DateTime week = nowUtc.AddDays(-FanWearThresholds.NowDays);
      DateTime month = nowUtc.AddDays(-FanWearThresholds.StallDays);
      DateTime early = first.AddDays(FanWearThresholds.BeforeDays + 1);
      if (early > month)
        early = month;
      if (week < split)
        week = split;
      (HistoryTier Tier, DateTime From, DateTime To)[] spans = {
        (HistoryTier.Quarter, first, early), (HistoryTier.Quarter, early > month ? early : month, week),
        (HistoryTier.Minute, week, until)
      };
      for (int i = 0; i < spans.Length; i++) {
        if (spans[i].To <= spans[i].From)
          continue;
        Dictionary<int, List<HistoryPoint>> lists = tiers[i];
        history.Store.Scan(spans[i].Tier, spans[i].From, spans[i].To, lists.ContainsKey, (id, p) => lists[id].Add(p));
        foreach (List<HistoryPoint> list in lists.Values)
          LongHistoryFormat.SortAndMerge(list);
      }
      foreach ((HistorySeriesInfo info, HistorySeriesInfo? control) in pairs) {
        List<FanPoint> points = new List<FanPoint>();
        for (int i = 0; i < spans.Length; i++) {
          (HistoryTier tier, DateTime a, DateTime b) = spans[i];
          if (b <= a)
            continue;
          Dictionary<DateTime, HistoryPoint> duty = new Dictionary<DateTime, HistoryPoint>();
          if (control != null)
            foreach (HistoryPoint p in tiers[i][control.Id])
              duty[p.TimeUtc] = p;
          double minutes = tier == HistoryTier.Quarter ? 15 : 1;
          foreach (HistoryPoint p in tiers[i][info.Id]) {
            if (!float.IsFinite(p.Average) || p.TimeUtc < a || p.TimeUtc >= b)
              continue;
            if (duty.TryGetValue(p.TimeUtc, out HistoryPoint d) && float.IsFinite(d.Average))
              points.Add(new FanPoint(p.TimeUtc, p.Average, p.Minimum, p.Maximum, d.Average, d.Minimum, d.Maximum, minutes));
            else
              points.Add(new FanPoint(p.TimeUtc, p.Average, p.Minimum, p.Maximum, double.NaN, double.NaN, double.NaN, minutes));
          }
        }
        fans.Add(new FanSeries {
          Id = info.Sensor, Name = info.Name.Length > 0 ? info.Name : "Fan", HardwareName = info.HardwareName,
          HasDuty = control != null, Points = points, Source = Tr("the long sensor history")
        });
      }
      return fans;
    }

    /// <summary>Fan wear from the long history (when loaded and on), with cooling health's fan findings added.</summary>
    public static FanWearReport Analyze(LongHistoryService? history, CoolingReport? cooling, DateTime nowUtc) {
      FanWearReport report;
      if (history != null && history.IsLoaded && history.Enabled) {
        report = FanWearAnalyzer.Analyze(Read(history, nowUtc), nowUtc);
      } else {
        report = new FanWearReport { GeneratedUtc = nowUtc };
        report.Limits.Add(history == null || !history.IsLoaded
          ? Tr("No long sensor history, so fan speeds are not compared over weeks.")
          : Tr("The long sensor history is switched off, so fan speeds are not compared over weeks."));
      }
      FanWearAnalyzer.AddCoolingFindings(report, cooling);
      return report;
    }
  }
}
