/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.History {

  /// <summary>
  /// What the long history and the timeline have to say, in one object, for
  /// a report such as Check my PC: the problem timeline in words (each finding
  /// with its evidence, confidence and limits), unusual temperatures lately,
  /// the events of the last 30 days, and what the history rests on. Built off
  /// the UI thread (it reads files); immutable afterwards.
  /// </summary>
  public sealed class HistoryInsights {

    private HistoryInsights() { }

    public DateTime GeneratedUtc { get; private set; }

    /// <summary>Findings, most recent first. Empty when nothing stands out or the data is too thin.</summary>
    public IReadOnlyList<ProblemFinding> Findings { get; private set; } = Array.Empty<ProblemFinding>();

    /// <summary>Temperatures that ran unusually warm for their load in the last day. Notes, not alarms.</summary>
    public IReadOnlyList<TemperatureAnomaly> Anomalies { get; private set; } = Array.Empty<TemperatureAnomaly>();

    /// <summary>Timeline events of the last 30 days, newest first.</summary>
    public IReadOnlyList<TimelineEvent> RecentEvents { get; private set; } = Array.Empty<TimelineEvent>();

    /// <summary>Whether the long history records (findings about temperatures need it).</summary>
    public bool HistoryEnabled { get; private set; }

    /// <summary>The oldest data of the long history, or null without any.</summary>
    public DateTime? HistorySinceUtc { get; private set; }

    /// <summary>When the timeline started (its first event), or null.</summary>
    public DateTime? TimelineSinceUtc { get; private set; }

    /// <summary>What the findings cannot see, in plain words (no history yet, no timeline).</summary>
    public IReadOnlyList<string> Limits { get; private set; } = Array.Empty<string>();

    /// <summary>
    /// Gathers everything. Either service may be null (switched off or not
    /// loaded); what it would add is then named in <see cref="Limits"/>.
    /// </summary>
    public static HistoryInsights Build(TimelineService? timeline, LongHistoryService? history, bool fahrenheit) {
      DateTime now = DateTime.UtcNow;
      HistoryInsights insights = new HistoryInsights { GeneratedUtc = now };
      List<string> limits = new List<string>();
      if (history != null && history.IsLoaded) {
        insights.HistoryEnabled = history.Enabled;
        insights.HistorySinceUtc = history.Store.OldestFile();
        try {
          insights.Anomalies = history.FindAnomalies();
        } catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException) {
          limits.Add(TrF("The long history could not be read: {0}", ex.Message));
        }
        if (!history.Enabled)
          limits.Add(Tr("The long sensor history is switched off, so temperatures and power are not compared over time."));
        else if (insights.HistorySinceUtc == null || insights.HistorySinceUtc > now.AddDays(-7))
          limits.Add(Tr("The long sensor history is less than a week old; comparisons over time need more days."));
      } else {
        limits.Add(Tr("No long sensor history, so temperatures and power are not compared over time."));
      }
      if (timeline != null) {
        IReadOnlyList<TimelineEvent> events = timeline.Events;
        if (events.Count > 0)
          insights.TimelineSinceUtc = events[events.Count - 1].TimeUtc;
        List<TimelineEvent> recent = new List<TimelineEvent>();
        foreach (TimelineEvent e in events)
          if (e.TimeUtc >= now.AddDays(-30))
            recent.Add(e);
        insights.RecentEvents = recent;
        try {
          insights.Findings = timeline.FindProblems(history != null && history.IsLoaded ? history : null, fahrenheit);
        } catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException) {
          limits.Add(TrF("The timeline could not be read: {0}", ex.Message));
        }
      } else {
        limits.Add(Tr("No timeline, so changes such as a BIOS or driver update are not known."));
      }
      insights.Limits = limits;
      return insights;
    }
  }
}
