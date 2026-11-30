/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Doctor;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.History;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Reports;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The PC doctor on the long history, and what Check my PC and the PC
  /// health report add on top of the health checks: the long history's
  /// findings and unusual temperatures, fan wear and the reliability score.
  ///
  /// <para>The Health page shows the score and fan wear from a health
  /// report built on the thread pool right after each PC doctor pass (only
  /// while the page shows, every ten minutes), so the page and Check my PC
  /// agree.</para>
  /// </summary>
  partial class MainForm {

    private ReliabilityBlock? reliabilityBlock;
    private int reliabilityQueued;

    /// <summary>
    /// The PC doctor's snapshot: the 24-hour history copied under the poller
    /// lock, read through the long history when it is loaded and on (up to a
    /// year of readings for crashes, the power supply and updates).
    /// </summary>
    private DoctorSnapshot CaptureDoctorSnapshot() {
      DoctorSnapshot snapshot = poller.RunLocked(() => DoctorSnapshot.Capture(computer));
      LongHistoryService? history = longHistoryLoaded ? longHistory : null;
      if (snapshot.History == null || history == null)
        return snapshot;
      return snapshot.WithHistory(LongHistorySensorSource.Wrap(history, snapshot.History));
    }

    /// <summary>What the health report adds from the long history and fan wear.</summary>
    private sealed class CheckExtras {
      public List<HealthItem> Items { get; } = new List<HealthItem>();
      public DateTime? HistorySinceUtc { get; set; }
      public FanWearReport? FanWear { get; set; }
    }

    /// <summary>
    /// The long history's findings and unusual temperatures, and fan wear,
    /// as health items. Reads the history files: pool thread. Never throws.
    /// </summary>
    private CheckExtras GatherCheckExtras(CoolingReport? cooling) {
      CheckExtras extras = new CheckExtras();
      DateTime now = DateTime.UtcNow;
      TimelineService? line = longHistoryLoaded ? timeline : null;
      LongHistoryService? history = longHistoryLoaded ? longHistory : null;
      bool fahrenheit = Fahrenheit;
      try {
        HistoryInsights insights = HistoryInsights.Build(line, history, fahrenheit);
        extras.HistorySinceUtc = insights.HistoryEnabled ? insights.HistorySinceUtc : null;
        extras.Items.AddRange(CheckSources.FromInsights(insights, fahrenheit, now));
      } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
        NonFatalErrors.Report("Check my PC: long history", ex);
        extras.Items.AddRange(CheckSources.FromInsights(null, fahrenheit, now));
      }
      try {
        extras.FanWear = FanWearHistory.Analyze(history, cooling, now);
        extras.Items.AddRange(extras.FanWear.Items());
      } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
        NonFatalErrors.Report("Fan wear", ex);
      }
      return extras;
    }

    /// <summary>The score's module above the Health page's modules (created on first use). UI thread.</summary>
    private ReliabilityBlock EnsureReliabilityBlock() {
      if (reliabilityBlock == null) {
        reliabilityBlock = new ReliabilityBlock();
        reliabilityBlock.Bind(null);
      }
      return reliabilityBlock;
    }

    /// <summary>
    /// Builds a health report for the score and fan wear and shows them on
    /// the Health page. Pool thread, after a PC doctor pass; <paramref name="sources"/>
    /// were copied on the UI thread. Never throws.
    /// </summary>
    private void UpdateReliability(ReportSources? captured) {
      if (captured == null || IsDisposed)
        return;
      try {
        HealthReport report = BuildHealthReport(captured);
        ReliabilitySection? section = report.Reliability;
        FanWearReport? wear = lastFanWear;
        if (Interlocked.Exchange(ref reliabilityQueued, 1) == 1)
          return;
        void Apply() {
          Volatile.Write(ref reliabilityQueued, 0);
          if (IsDisposed || healthPage == null)
            return;
          EnsureReliabilityBlock().Bind(section);
          healthPage.ShowFanWear(wear);
        }
        if (!UiThread.Redirect(Apply))
          Apply();
      } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
        NonFatalErrors.Report("Reliability score", ex);
      }
    }

    /// <summary>The fan wear of the latest health report (set on the pool thread that built it).</summary>
    private volatile FanWearReport? lastFanWear;
  }
}
