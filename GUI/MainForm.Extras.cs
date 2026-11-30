/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Network;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Drive wear, network data usage and the throttling log in the
  /// application. All three learn on the sensor thread (one call each after
  /// every update, microseconds, no allocations); this part loads and saves
  /// their files off the UI thread, runs their periodic jobs, feeds the
  /// Health page, the overview's network module, the web API and Export for
  /// AI, turns a data cap crossing into an alert, and offers settings.
  /// </summary>
  partial class MainForm {

    private DriveWearService? driveWear;
    private NetworkUsageService? networkUsage;
    private ThrottleLogService? throttleLog;
    private Task? extrasLoad;
    private volatile bool extrasLoaded;
    private Task? extrasMaintenance;
    private System.Windows.Forms.Timer? extrasTimer;
    private System.Windows.Forms.Timer? extrasViewTimer;
    private int extrasChangeQueued;

    /// <summary>Called from InitializePages after InitializeCoolingHealth, before sensor polling starts.</summary>
    private void InitializeExtras() {
      DriveWearService drives = new DriveWearService(computer, settings, AppDataPaths.Root);
      NetworkUsageService usage = new NetworkUsageService(computer, settings, AppDataPaths.Root);
      ThrottleLogService throttling = new ThrottleLogService(computer, settings, AppDataPaths.Root);
      driveWear = drives;
      networkUsage = usage;
      throttleLog = throttling;
      usage.CapReached += OnDataCap;

      // Small files, but read off the UI thread like the cooling history;
      // the services ignore samples until they are loaded.
      extrasLoad = Task.Run(() => {
        RunExtras("Drive wear", () => { drives.Load(); Warn("Drive wear", drives.LoadProblem); });
        RunExtras("Network data usage", () => { usage.Load(); Warn("Network data usage", usage.LoadProblem); });
        RunExtras("Throttling log", () => { throttling.Load(); Warn("Throttling log", throttling.LoadProblem); });
        extrasLoaded = true;
        RunExtras("Network data usage", () => usage.Evaluate());
        RunExtras("Throttling log", () => throttling.Evaluate());
      });

      // The periodic jobs: two minutes in, then every ten minutes.
      extrasTimer = new System.Windows.Forms.Timer { Interval = 120_000 };
      extrasTimer.Tick += delegate {
        extrasTimer.Interval = 600_000;
        MaintainExtras();
      };
      extrasTimer.Start();

      // Fresh numbers for what is on screen, once a minute: the overview's
      // data usage line and the Health page. Nothing runs while neither shows.
      extrasViewTimer = new System.Windows.Forms.Timer { Interval = 60_000 };
      extrasViewTimer.Tick += delegate { RefreshExtrasViews(); };
      extrasViewTimer.Start();

      server.NetworkUsage = usage;
      server.DriveWear = drives;
      server.Throttling = throttling;
      DiagnosticsExport.DriveWearReport = () => Fresh(drives.LatestReport, drives.Evaluate);
      DiagnosticsExport.ThrottleReport = () => Fresh(throttling.LatestReport, throttling.Evaluate);
      DiagnosticsExport.NetworkUsageReport = () => Fresh(usage.LatestReport, usage.Evaluate);
      overview.NetworkUsage = () => usage.LatestReport;

      if (healthPage != null) {
        healthPage.VisibleChanged += delegate {
          if (healthPage.Visible)
            RefreshExtrasPage(true);
        };
        RefreshExtrasPage(false);
      }
      drives.Changed += OnExtrasChanged;
      throttling.Changed += OnExtrasChanged;

      // After the sensor thread has stopped (MainForm_FormClosed runs first).
      FormClosed += delegate {
        extrasTimer.Dispose();
        extrasViewTimer.Dispose();
        try {
          extrasLoad?.Wait(TimeSpan.FromSeconds(5));
          extrasMaintenance?.Wait(TimeSpan.FromSeconds(5));
        } catch (AggregateException) {
        }
        // Not loaded yet (a stalled disk at start-up): saving now would
        // write a nearly empty history over the real file.
        if (!extrasLoaded) {
          ApplicationLog.Warning("Drive wear, network data usage and the throttling log were not saved: " +
            "they were still loading when the application closed.");
          return;
        }
        if (!drives.Save())
          ApplicationLog.Warning("Drive wear: the history could not be saved.");
        if (!usage.Save())
          ApplicationLog.Warning("Network data usage: the history could not be saved.");
        if (!throttling.Close())
          ApplicationLog.Warning("Throttling log: the log could not be saved.");
      };
    }

    private static void Warn(string what, string? problem) {
      if (problem != null)
        ApplicationLog.Warning(what + ": " + problem);
    }

    private static void RunExtras(string what, Action action) {
      try {
        action();
      } catch (Exception ex) {
        NonFatalErrors.Report(what, ex);
      }
    }

    /// <summary>The cached report, evaluated again when older than a minute.</summary>
    private static T Fresh<T>(T? cached, Func<T> evaluate) where T : class {
      DateTime generated = cached switch {
        DriveWearReport d => d.GeneratedUtc,
        ThrottleReport t => t.GeneratedUtc,
        NetworkUsageReport n => n.GeneratedUtc,
        _ => DateTime.MinValue
      };
      return cached != null && (DateTime.UtcNow - generated).Duration() <= TimeSpan.FromMinutes(1)
        ? cached : evaluate();
    }

    /// <summary>On the sensor thread after every update (PollOnSensorThread). Each is guarded on its own.</summary>
    private void SampleExtras() {
      try { throttleLog?.Sample(); } catch (Exception ex) { NonFatalErrors.Report("Throttling log", ex); }
      try { networkUsage?.Sample(); } catch (Exception ex) { NonFatalErrors.Report("Network data usage", ex); }
      try { driveWear?.Sample(); } catch (Exception ex) { NonFatalErrors.Report("Drive wear", ex); }
    }

    /// <summary>Evaluates, notifies and saves on the thread pool. Call on the UI thread.</summary>
    private void MaintainExtras() {
      DriveWearService? drives = driveWear;
      NetworkUsageService? usage = networkUsage;
      ThrottleLogService? throttling = throttleLog;
      if (drives == null || usage == null || throttling == null ||
        (extrasMaintenance != null && !extrasMaintenance.IsCompleted) ||
        (extrasLoad != null && !extrasLoad.IsCompleted))
        return;
      extrasMaintenance = Task.Run(() => {
        RunExtras("Drive wear", () => drives.Maintain());
        RunExtras("Network data usage", () => usage.Maintain());
        RunExtras("Throttling log", () => throttling.Maintain());
      });
    }

    /// <summary>Once a minute: fresh data usage for the overview, and the Health page while it shows.</summary>
    private void RefreshExtrasViews() {
      NetworkUsageService? usage = networkUsage;
      bool overviewShows = overview.Visible && Visible && WindowState != FormWindowState.Minimized;
      if (usage != null && overviewShows && (extrasLoad == null || extrasLoad.IsCompleted))
        Task.Run(() => RunExtras("Network data usage", () => usage.Evaluate()));
      if (healthPage != null && Animator.IsOnScreen(healthPage))
        RefreshExtrasPage(true);
    }

    /// <summary>Raised on the thread pool; coalesced into one UI update.</summary>
    private void OnExtrasChanged(object? sender, EventArgs e) {
      if (Interlocked.Exchange(ref extrasChangeQueued, 1) == 1)
        return;
      void Apply() {
        Volatile.Write(ref extrasChangeQueued, 0);
        if (!IsDisposed && healthPage != null && healthPage.Visible)
          RefreshExtrasPage(false);
      }
      if (!UiThread.Redirect(Apply))
        Apply();
    }

    /// <summary>
    /// Binds the drive and throttling blocks of the Health page. With
    /// <paramref name="evaluate"/>, reports older than a minute are made
    /// again first (milliseconds). UI thread.
    /// </summary>
    private void RefreshExtrasPage(bool evaluate) {
      HealthPanel? page = healthPage;
      DriveWearService? drives = driveWear;
      ThrottleLogService? throttling = throttleLog;
      if (page == null || drives == null || throttling == null)
        return;
      if (extrasLoad != null && !extrasLoad.IsCompleted) {
        page.ShowExtras(null, null, true);
        return;
      }
      try {
        DriveWearReport? driveReport = evaluate ? Fresh(drives.LatestReport, drives.Evaluate) : drives.LatestReport;
        ThrottleReport? throttleReport = evaluate ? Fresh(throttling.LatestReport, throttling.Evaluate)
          : throttling.LatestReport;
        driveReport ??= drives.Evaluate();
        throttleReport ??= throttling.Evaluate();
        page.ShowExtras(driveReport, throttleReport, HardwareAccess.Tier == AccessTier.Deep);
      } catch (Exception ex) {
        NonFatalErrors.Report("Health page", ex);
      }
    }

    // ---- network data usage -------------------------------------------------------------

    /// <summary>Raised on the thread pool; the alert engine notifies through the tray.</summary>
    private void OnDataCap(object? sender, DataCapNotification e) {
      NetworkUsageReport r = e.Report;
      // Built in English for the log the API and Export for AI read, and again for display.
      alerts.Report(DiagnosticRules.DataCap, DiagnosticSeverity.Warning,
        () => e.Percent >= 100 ? Tr("Monthly data cap reached") : Tr("80 % of the monthly data cap used"),
        () => NetworkUsageFormat.CapSentence(r), null, "network-usage");
    }

    /// <summary>The data usage details with the cap settings. UI thread.</summary>
    private void ShowNetworkUsage() {
      NetworkUsageService? usage = networkUsage;
      if (usage == null)
        return;
      NetworkUsageReport report;
      try {
        report = usage.Evaluate();
      } catch (Exception ex) {
        NonFatalErrors.Report("Network data usage", ex);
        return;
      }
      using (NetworkUsageDialog dialog = new NetworkUsageDialog(uiTheme, usage, report))
        if (dialog.ShowDialog(this) == DialogResult.OK)
          Task.Run(() => RunExtras("Network data usage", () => usage.Maintain()));
    }

    // ---- settings -----------------------------------------------------------------------

    private void BuildNetworkUsageSettings(SettingsPanel page) {
      NetworkUsageService? usage = networkUsage;
      if (usage == null)
        return;
      SettingsSection network = page.AddSection("Network data usage",
        "Adds up what this PC downloads and uploads per day, across restarts, and warns before a monthly data " +
        "cap runs out. Stays on this PC.");
      network.AddInfo("Status", () => DescribeNetworkUsage(usage));
      network.AddButton("Details and data cap", "Today, this month and the last 30 days, per adapter; the cap " +
        "and the billing day.", "Open", ShowNetworkUsage);
      network.KeywordsForLastRow("quota allowance billing");
      network.AddButton("Recorded data", "Deletes the recorded days. Counting goes on from now.", "Delete…",
        ResetNetworkUsageData);
    }

    private void BuildDriveAndThrottleSettings(SettingsPanel page) {
      DriveWearService? drives = driveWear;
      ThrottleLogService? throttling = throttleLog;
      if (drives == null || throttling == null)
        return;
      SettingsSection health = page.AddSection("Drive wear and throttling",
        "Two more things the Health page learns in the background. Both stay on this PC.");
      health.AddToggle("Forecast drive wear",
        "One row a day per SSD with its writes and health counters (a few kilobytes a year).",
        () => drives.Enabled, value => RunExtras("Drive wear", () => drives.Enabled = value));
      health.KeywordsForLastRow("ssd nvme tbw endurance");
      health.AddToggle("Log throttling",
        "Each time the processor or graphics card is held back, with the reason and its peak temperature.",
        () => throttling.Enabled, value => RunExtras("Throttling log", () => throttling.Enabled = value));
      health.AddToggle("Note the program in front",
        "Which program was in the foreground when throttling started, such as a game.",
        () => throttling.RecordApps, value => throttling.RecordApps = value, () => throttling.Enabled);
      health.AddButton("Health page", "Drives and throttling are below the cooling modules (Ctrl+4).", "Open",
        () => {
          ShowHealthPage(null);
          healthPage?.RevealDrives();
        });
    }

    // ---- deleting what was learned (also under Settings › Data and backup) ----------------

    private void ResetNetworkUsageData() {
      NetworkUsageService? usage = networkUsage;
      if (usage != null && ModernMessage.Confirm(this, Tr("Delete the network data usage?"), Tr("Every recorded day is " +
        "deleted, and the month starts again from zero. This cannot be undone."), Tr("Delete")))
        RunExtras("Network data usage", usage.ResetData);
    }

    private void ResetDriveWearData() {
      DriveWearService? drives = driveWear;
      if (drives != null && ModernMessage.Confirm(this, Tr("Delete the drive wear history?"), Tr("Every daily row of " +
        "writes and health counters is deleted, and the forecast starts over. The drives themselves are not " +
        "touched. This cannot be undone."), Tr("Delete")))
        RunExtras("Drive wear", drives.ResetData);
    }

    private void ResetThrottleLogData() {
      ThrottleLogService? throttling = throttleLog;
      if (throttling != null && ModernMessage.Confirm(this, Tr("Delete the throttling log?"), Tr("Every logged throttling " +
        "event is deleted. This cannot be undone."), Tr("Delete")))
        RunExtras("Throttling log", throttling.ResetData);
    }

    private string DescribeNetworkUsage(NetworkUsageService usage) {
      if (!usage.Enabled)
        return Tr("Off. What was recorded is kept.");
      NetworkUsageReport? r = usage.LatestReport;
      if (r == null || !r.FirstDate.HasValue)
        return Tr("Counting. The first numbers appear in a minute.");
      string text = TrF("{0}: {1}.", r.CycleLabel, NetworkUsageFormat.DownUp(r.Cycle));
      if (r.CapBytes > 0)
        text += " " + NetworkUsageFormat.CapSentence(r);
      else
        text += " " + Tr("No data cap set.");
      return text;
    }
  }
}
