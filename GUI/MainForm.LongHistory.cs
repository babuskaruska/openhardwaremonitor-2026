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
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.History;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Reports;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The long sensor history and the timeline in the application. The
  /// history samples on the sensor thread (allocation-free) and writes once
  /// a minute on its own timer thread; the timeline takes a hardware snapshot
  /// two minutes after the start and then daily, and reads the Windows
  /// System log and the test results hourly, all off the UI thread. The
  /// history page gets 7 days to a year, the comparison with the past and
  /// the timeline view; the Health page an "Unusual lately" module.
  ///
  /// <para>For other features (such as Check my PC): <see cref="LongHistory"/>,
  /// <see cref="Timeline"/> and <see cref="GetHistoryInsightsAsync"/>.</para>
  /// </summary>
  partial class MainForm {

    private LongHistoryService? longHistory;
    private TimelineService? timeline;
    private Task? longHistoryLoad;
    private volatile bool longHistoryLoaded;
    private Task? timelineJob;
    private System.Windows.Forms.Timer? timelineTimer;
    private int longRangesQueued;
    private DateTime longRangesCheckedUtc;
    private HistoryUsage? usageCache;
    private DateTime usageCacheUtc;

    /// <summary>The long sensor history, or null before the window built it.</summary>
    internal LongHistoryService? LongHistory {
      get { return longHistory; }
    }

    /// <summary>The timeline, or null before the window built it.</summary>
    internal TimelineService? Timeline {
      get { return timeline; }
    }

    /// <summary>
    /// Findings, unusual temperatures and recent events for a report, built
    /// off the UI thread. Safe to call any time; before loading finished the
    /// insights say so in their limits.
    /// </summary>
    internal Task<HistoryInsights> GetHistoryInsightsAsync() {
      TimelineService? line = longHistoryLoaded ? timeline : null;
      LongHistoryService? history = longHistoryLoaded ? longHistory : null;
      bool fahrenheit = Fahrenheit;
      return Task.Run(() => HistoryInsights.Build(line, history, fahrenheit));
    }

    private bool Fahrenheit {
      get { return unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit; }
    }

    /// <summary>Called from InitializeHistory, before sensor polling starts.</summary>
    private void InitializeLongHistory() {
      string root = AppDataPaths.Root;
      LongHistoryService history = new LongHistoryService(computer, settings, root);
      TimelineService line = new TimelineService(root);
      longHistory = history;
      timeline = line;

      longHistoryLoad = Task.Run(() => {
        RunExtras("Sensor history", () => {
          history.Load();
          Warn("Sensor history", history.LoadProblem);
        });
        RunExtras("Timeline", () => {
          line.Load();
          Warn("Timeline", line.LoadProblem);
        });
        longHistoryLoaded = true;
        QueueLongRanges(true);
      });

      if (historyPage != null) {
        historyPage.LongQuery = (id, from, to) => history.IsLoaded ? history.Query(id, from, to) : null;
        historyPage.CompareQuery = id => history.IsLoaded ? history.CompareWithPast(id) : Array.Empty<PastComparison>();
        historyPage.IsRecorded = id => history.IsRecorded(id);
        historyPage.SetRecorded = (id, record) => history.SetRecorded(id, record);
        historyPage.Fahrenheit = () => Fahrenheit;
        historyPage.TimelineRequested += delegate { RefreshTimelineView(); };
        historyPage.VisibleChanged += delegate {
          if (historyPage.Visible)
            QueueLongRanges(false);
        };
      }
      history.Changed += delegate { QueueLongRanges(false); };
      if (stress != null)
        stress.Finished += delegate { RunTimelineJob(false); };
      InitializeUnusual(history);

      // The first snapshot two minutes in, once the hardware is open; then hourly
      // (a snapshot only once a day, the System log and test results every time).
      timelineTimer = new System.Windows.Forms.Timer { Interval = 120_000 };
      timelineTimer.Tick += delegate {
        timelineTimer.Interval = 3_600_000;
        RunTimelineJob(false);
      };
      timelineTimer.Start();

      // After the sensor thread has stopped (MainForm_FormClosed runs first).
      FormClosed += delegate {
        timelineTimer.Dispose();
        try {
          longHistoryLoad?.Wait(TimeSpan.FromSeconds(5));
          timelineJob?.Wait(TimeSpan.FromSeconds(10));
        } catch (AggregateException) {
        }
        RunExtras("Sensor history", () => history.Dispose());
        if (longHistoryLoaded && !line.Save())
          ApplicationLog.Warning("Timeline: the file could not be saved.");
      };
    }

    // ---- the history page ------------------------------------------------------------

    /// <summary>
    /// Works out (off the UI thread, at most every ten minutes unless forced)
    /// how many long ranges the history page offers: 7 days once there is a
    /// day of data, 30 days after a week, 90 after a month, a year after 90
    /// days, within the retention.
    /// </summary>
    private void QueueLongRanges(bool force) {
      LongHistoryService? history = longHistory;
      if (history == null || !history.IsLoaded)
        return;
      if (!force && DateTime.UtcNow - longRangesCheckedUtc < TimeSpan.FromMinutes(10))
        return;
      if (Interlocked.Exchange(ref longRangesQueued, 1) == 1)
        return;
      longRangesCheckedUtc = DateTime.UtcNow;
      Task.Run(() => {
        int count = 0;
        try {
          DateTime now = DateTime.UtcNow;
          DateTime? oldest = history.Store.OldestFile();
          int retention = history.RetentionDays;
          if (oldest.HasValue) {
            if (oldest < now.AddDays(-1)) count = 1;
            if (oldest < now.AddDays(-7) && retention >= 30) count = 2;
            if (oldest < now.AddDays(-30) && retention >= 90) count = 3;
            if (oldest < now.AddDays(-90) && retention >= 365) count = 4;
          }
        } catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException) {
        }
        Volatile.Write(ref longRangesQueued, 0);
        UiThread.Redirect(() => {
          if (historyPage != null && !historyPage.IsDisposed)
            historyPage.LongRanges = count;
        });
      });
    }

    /// <summary>Opens the timeline over the current page (filter 0: everything, 2: problems).</summary>
    internal void ShowTimelinePage(int filter = 0) {
      if (historyPage == null)
        return;
      historyPage.BackText = currentPage < navigation.Tabs.Length ? navigation.Tabs[currentPage] : Tr("Back");
      historyPage.ShowTimeline(filter);
      if (!historyPage.Visible)
        ViewTransition.Switch(CurrentView, historyPage, true);
      historyPage.Focus();
      RefreshTimelineView();
    }

    /// <summary>Reads the timeline, its findings and the unusual temperatures, then shows them.</summary>
    private void RefreshTimelineView() {
      HistoryPanel? page = historyPage;
      if (page == null)
        return;
      if (!longHistoryLoaded) {
        page.SetTimeline(null, null, null);
        return;
      }
      TimelineService line = timeline!;
      LongHistoryService history = longHistory!;
      bool fahrenheit = Fahrenheit;
      Task.Run(() => {
        IReadOnlyList<TimelineEvent> events = Array.Empty<TimelineEvent>();
        IReadOnlyList<ProblemFinding> findings = Array.Empty<ProblemFinding>();
        IReadOnlyList<TemperatureAnomaly> anomalies = Array.Empty<TemperatureAnomaly>();
        try {
          line.ImportTestFiles();
          events = line.Events;
          findings = line.FindProblems(history, fahrenheit);
          anomalies = history.FindAnomalies();
        } catch (Exception ex) {
          NonFatalErrors.Report("Timeline", ex);
        }
        UiThread.Redirect(() => {
          if (!page.IsDisposed)
            page.SetTimeline(events, findings, anomalies);
        });
      });
    }

    // ---- snapshots, the System log and test results ----------------------------------

    /// <summary>The periodic job, off the UI thread; a run still going is not doubled.</summary>
    private void RunTimelineJob(bool forceSnapshot) {
      if (!longHistoryLoaded || (timelineJob != null && !timelineJob.IsCompleted))
        return;
      TimelineService line = timeline!;
      timelineJob = Task.Run(() => {
        RunExtras("Timeline", () => {
          if (forceSnapshot || line.SnapshotDue()) {
            Hardware.LowLevel.PawnIoSetupStatus? pawn = null;
            try {
              pawn = PawnIoStatusSource();
            } catch (Exception ex) {
              NonFatalErrors.Report("PawnIO status", ex);
            }
            InventoryReport inventory = poller.RunLocked(() =>
              InventoryBuilder.Build(computer, new InventoryOptions { PawnIo = pawn }));
            IReadOnlyList<TimelineEvent> found = line.RecordSnapshot(HardwareSnapshot.From(inventory, computer));
            foreach (TimelineEvent e in found)
              if (e.IsChange)
                ApplicationLog.Info("Timeline: " + e.Title + (e.Detail != null ? " (" + e.Detail + ")" : "") + ".");
          }
          // What Windows logged since the last read (90 days back on the first run).
          DateTime now = DateTime.UtcNow;
          DateTime since = line.WindowsLogReadUntil;
          if (since < now.AddDays(-90))
            since = now.AddDays(-90);
          (List<WindowsErrorRecord> records, string? problem) = WindowsErrorLog.Read(since);
          if (problem == null)
            line.ImportWindowsErrors(records, now);
          CoolingReport? cooling = coolingHealth?.LatestReport;
          if (cooling != null)
            line.ImportCoolingEvents(cooling.Events);
          line.ImportTestFiles();
          line.Save();
        });
      });
    }

    // ---- the Health page: Unusual lately ---------------------------------------------

    private void InitializeUnusual(LongHistoryService history) {
      if (healthPage == null)
        return;
      healthPage.TimelineRequested += delegate { ShowTimelinePage(2); };
      healthPage.VisibleChanged += delegate {
        if (healthPage.Visible)
          RefreshUnusual();
      };
    }

    /// <summary>Finds the unusual temperatures off the UI thread and shows them on the Health page.</summary>
    private void RefreshUnusual() {
      HealthPanel? page = healthPage;
      LongHistoryService? history = longHistory;
      if (page == null || history == null)
        return;
      if (!longHistoryLoaded) {
        page.ShowUnusual(null, history.Enabled, Fahrenheit);
        return;
      }
      bool fahrenheit = Fahrenheit;
      Task.Run(() => {
        IReadOnlyList<TemperatureAnomaly> anomalies = Array.Empty<TemperatureAnomaly>();
        try {
          anomalies = history.FindAnomalies();
        } catch (Exception ex) {
          NonFatalErrors.Report("Sensor history", ex);
        }
        UiThread.Redirect(() => {
          if (!page.IsDisposed)
            page.ShowUnusual(anomalies, history.Enabled, fahrenheit);
        });
      });
    }

    // ---- settings ---------------------------------------------------------------------

    private static string[] RetentionNames => new[] { Tr("7 days"), Tr("30 days"), Tr("90 days"), Tr("1 year") };
    private static string[] IntervalNames => new[] { "1 s", "5 s", "30 s", Tr("1 min"), Tr("5 min") };
    private static readonly string[] LimitNames = { "50 MB", "100 MB", "200 MB", "500 MB", "1 GB" };

    /// <summary>Settings › Logging and recording › Long sensor history.</summary>
    private void BuildLongHistorySettings(SettingsPanel page) {
      LongHistoryService? history = longHistory;
      if (history == null)
        return;
      SettingsSection s = page.AddSection("Long sensor history",
        "Keeps chosen sensors for up to a year in the data folder, so today can be compared with a week, a month " +
        "or a year ago at the same load. The last day keeps every sample; older readings are kept as 1-minute and " +
        "15-minute summaries. Everything stays on this PC.");
      s.AddToggle("Record the long history", "Processor and graphics card temperatures, power and load, drive " +
        "temperatures, fan speeds and the power at the wall, unless you choose others on a sensor's history page.",
        () => history.Enabled, value => history.Enabled = value);
      s.KeywordsForLastRow("history long term year month week record archive trend");
      s.AddChoice("Keep", null, RetentionNames,
        () => Array.IndexOf(LongHistoryService.RetentionChoices, history.RetentionDays),
        i => history.RetentionDays = LongHistoryService.RetentionChoices[i]);
      s.AddChoice("Sample every", "Finer samples cost more disk for the last day only.", IntervalNames,
        () => Array.IndexOf(LongHistoryService.IntervalChoices, history.IntervalSeconds),
        i => history.IntervalSeconds = LongHistoryService.IntervalChoices[i]);
      s.AddChoice("Storage limit", "When the folder reaches it, the oldest detail goes first and the 15-minute " +
        "summaries last.", LimitNames,
        () => Array.IndexOf(LongHistoryService.LimitChoices, history.LimitMegabytes),
        i => history.LimitMegabytes = LongHistoryService.LimitChoices[i]);
      s.AddButton("Sensors", null, "Use the defaults", () => {
        history.ResetSensors();
        settingsPage?.RefreshValues();
      }, visible: () => history.HasCustomSensors, describe: () => DescribeRecordedSensors(history));
      s.AddInfo("Disk use", () => DescribeHistoryUsage(history));
      s.AddButton("Timeline", "Hardware changes, tests, care and problems on one line, with what changed since.",
        "Open", () => ShowTimelinePage());
      s.KeywordsForLastRow("timeline changes bios driver events problems crash whea");
    }

    private static string DescribeRecordedSensors(LongHistoryService history) {
      int count = history.RecordedSensors.Count;
      return (history.HasCustomSensors
          ? TrN(count, "{0} sensor, your own choice.", "{0} sensors, your own choice.")
          : TrN(count, "{0} sensor, the defaults.", "{0} sensors, the defaults.")) + " " +
        Tr("Add or remove one with Record long-term on its history page.");
    }

    private string DescribeHistoryUsage(LongHistoryService history) {
      // The folder is listed at most every 30 seconds while Settings shows.
      if (usageCache == null || DateTime.UtcNow - usageCacheUtc > TimeSpan.FromSeconds(30)) {
        try {
          usageCache = history.Usage();
        } catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException) {
          return Tr("The history folder could not be read.");
        }
        usageCacheUtc = DateTime.UtcNow;
      }
      HistoryUsage u = usageCache;
      if (u.Bytes == 0)
        return Tr("Nothing recorded yet.");
      string folder = history.Directory.Replace(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "%LOCALAPPDATA%", StringComparison.OrdinalIgnoreCase);
      if (u.OldestUtc.HasValue)
        return TrF("{0} of {1}, since {2}. In {3}.", BackupSheets.FormatSize(u.Bytes), BackupSheets.FormatSize(u.LimitBytes),
          u.OldestUtc.Value.ToLocalTime().ToString(Tr("d MMM yyyy"), CultureInfo.CurrentCulture), folder);
      return TrF("{0} of {1}. In {2}.", BackupSheets.FormatSize(u.Bytes), BackupSheets.FormatSize(u.LimitBytes), folder);
    }

    /// <summary>Settings › Data and backup › Learned data › Sensor history and timeline.</summary>
    private void DeleteLongHistoryData() {
      LongHistoryService? history = longHistory;
      TimelineService? line = timeline;
      if (history == null || line == null)
        return;
      if (!ModernMessage.Confirm(this, Tr("Delete the sensor history and timeline"),
        Tr("Everything the long history recorded and every event on the timeline is deleted. Recording carries on " +
        "from now, and the timeline starts again with the next snapshot. This cannot be undone."), Tr("Delete")))
        return;
      Task.Run(() => {
        RunExtras("Sensor history", () => history.DeleteAll());
        RunExtras("Timeline", () => line.ResetData());
        usageCache = null;
        UiThread.Redirect(() => settingsPage?.RefreshValues());
      });
      ApplicationLog.Info("The sensor history and the timeline were deleted.");
    }
  }
}
