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

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Cooling health in the application: the engine learns on the sensor
  /// thread (PollOnSensorThread); this part loads and saves its history,
  /// runs the periodic evaluation off the UI thread, turns "became Worse"
  /// into an alert with a notification, and offers a small settings section.
  /// It also feeds the Health page and the overview's cooling chip; both only
  /// change when the report does (every ten minutes at most), and the page
  /// does nothing while it is hidden.
  /// </summary>
  partial class MainForm {

    private CoolingHealthService? coolingHealth;
    private Task? coolingLoad;
    private Task? coolingMaintenance;
    private System.Windows.Forms.Timer? coolingTimer;
    private HealthPanel? healthPage;
    private System.Windows.Forms.Timer? healthTimer;
    private int coolingChangeQueued;
    private CoolingReport? healthShown;
    private bool healthShownFahrenheit;
    private (string? Text, Severity Severity, string? ComponentId) coolingStatus;

    /// <summary>Called from InitializePages, before sensor polling starts.</summary>
    private void InitializeCoolingHealth() {
      coolingHealth = new CoolingHealthService(computer, settings, AppDataPaths.Root) {
        Fahrenheit = unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit
      };
      coolingHealth.ComponentWorse += OnCoolingWorse;
      CoolingHealthService service = coolingHealth;

      // The history can be a few megabytes after a year: read it off the UI
      // thread, then evaluate once so the report is ready for readers.
      coolingLoad = Task.Run(() => {
        try {
          service.Load();
          if (service.LoadProblem != null)
            ApplicationLog.Warning("Cooling health: " + service.LoadProblem);
          service.Maintain();
        } catch (Exception ex) {
          NonFatalErrors.Report("Cooling health", ex);
        }
      });

      // The first run comes two minutes in, once the hardware is open and the
      // components are known; then every ten minutes.
      coolingTimer = new System.Windows.Forms.Timer { Interval = 120_000 };
      coolingTimer.Tick += delegate {
        coolingTimer.Interval = (int)CoolingHealthService.SaveInterval.TotalMilliseconds;
        MaintainCoolingHealth();
      };
      coolingTimer.Start();

      server.CoolingHealth = service;
      DiagnosticsExport.CoolingReport = () => FreshCoolingReport(service);
      InitializeHealthPage(service);

      // After the sensor thread has stopped (MainForm_FormClosed runs first).
      FormClosed += delegate {
        coolingTimer.Dispose();
        try {
          coolingLoad?.Wait(TimeSpan.FromSeconds(5));
          coolingMaintenance?.Wait(TimeSpan.FromSeconds(5));
        } catch (AggregateException) {
        }
        if (!service.Save())
          ApplicationLog.Warning("Cooling health: the history could not be saved.");
      };
    }

    // ---- the Health page and the overview chip -----------------------------------------

    private void InitializeHealthPage(CoolingHealthService service) {
      healthPage = new HealthPanel {
        Dock = DockStyle.Fill,
        Theme = uiTheme,
        Visible = false,
        Fahrenheit = () => unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit
      };
      healthPage.NewBaselineRequested += (sender, id) => ConfirmNewBaseline(id);
      healthPage.SetUpAccessRequested += delegate { ShowPawnIoSetup(); };
      healthPage.TurnOnRequested += delegate { RunCoolingAction(() => service.Enabled = true); };

      // While the page is open it re-reads the report once a minute; the
      // report itself changes every ten minutes, so most ticks repaint nothing.
      healthTimer = new System.Windows.Forms.Timer { Interval = 60_000 };
      healthTimer.Tick += delegate {
        if (healthPage != null && Animator.IsOnScreen(healthPage))
          RefreshHealthPage();
      };
      healthPage.VisibleChanged += delegate { healthTimer.Enabled = healthPage.Visible; };
      FormClosed += delegate { healthTimer.Dispose(); };

      service.Changed += OnCoolingChanged;
      overview.CoolingStatus = () => (coolingStatus.Text, coolingStatus.Severity);
      overview.CoolingRequested += delegate { ShowHealthPage(coolingStatus.ComponentId); };
    }

    /// <summary>Raised on the thread pool (or the UI thread); coalesced into one UI update.</summary>
    private void OnCoolingChanged(object? sender, EventArgs e) {
      if (Interlocked.Exchange(ref coolingChangeQueued, 1) == 1)
        return;
      if (!UiThread.Redirect(ApplyCoolingChange))
        ApplyCoolingChange();
    }

    private void ApplyCoolingChange() {
      Volatile.Write(ref coolingChangeQueued, 0);
      if (IsDisposed || coolingHealth == null)
        return;
      coolingStatus = HealthText.OverviewStatus(coolingHealth.LatestReport);
      if (healthPage != null && healthPage.Visible)
        RefreshHealthPage();
    }

    /// <summary>Shows the current report on the Health page. UI thread.</summary>
    private void RefreshHealthPage() {
      CoolingHealthService? service = coolingHealth;
      if (healthPage == null || service == null)
        return;
      if (coolingLoad != null && !coolingLoad.IsCompleted) {
        healthPage.ShowStarting();
        healthShown = null;
        return;
      }
      bool fahrenheit = unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit;
      try {
        CoolingReport report;
        if (service.Fahrenheit != fahrenheit) {
          // The finding sentences carry the unit; word them again.
          service.Fahrenheit = fahrenheit;
          report = service.Evaluate();
        } else {
          report = FreshCoolingReport(service);
        }
        healthPage.FullAccess = HardwareAccess.Tier == AccessTier.Deep;
        if (!ReferenceEquals(report, healthShown) || fahrenheit != healthShownFahrenheit) {
          healthShown = report;
          healthShownFahrenheit = fahrenheit;
          healthPage.ShowReport(report);
          coolingStatus = HealthText.OverviewStatus(report);
        }
      } catch (Exception ex) {
        NonFatalErrors.Report("Health page", ex);
      }
    }

    /// <summary>Opens the Health page, on one component's module when given.</summary>
    private void ShowHealthPage(string? componentId) {
      if (healthPage == null)
        return;
      int index = Array.IndexOf(pages, healthPage);
      if (index < 0)
        return;
      ShowPage(index);
      RefreshHealthPage();
      if (componentId != null)
        healthPage.Reveal(componentId);
    }

    private void ConfirmNewBaseline(string? componentId) {
      CoolingHealthService? service = coolingHealth;
      if (service == null)
        return;
      ComponentHealth? component = componentId != null ? healthPage?.Report?.Find(componentId) : null;
      string text = component != null
        ? "Use this after cleaning the cooler or new thermal paste on this part: " + component.Name + ". " +
          "Temperatures from tomorrow on become its new normal, and the change is shown here once a few days " +
          "are learned. The history is kept."
        : "Use this after cleaning the whole PC, new thermal paste or a new cooler. Temperatures from tomorrow " +
          "on become the new normal for every part, and the change is shown here once a few days are learned. " +
          "The history is kept.";
      if (!ModernMessage.Confirm(this, component != null ? "Set a new baseline?" : "Set a new baseline for all parts?",
        text, "Set new baseline"))
        return;
      RunCoolingAction(() => service.SetBaseline(component?.Id, component != null ? "Cleaned or repasted" : "Cleaned"));
    }

    /// <summary>Evaluates, notifies and saves on the thread pool. Call on the UI thread.</summary>
    private void MaintainCoolingHealth() {
      CoolingHealthService? service = coolingHealth;
      if (service == null || (coolingMaintenance != null && !coolingMaintenance.IsCompleted) ||
        (coolingLoad != null && !coolingLoad.IsCompleted))
        return;
      service.Fahrenheit = unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit;
      coolingMaintenance = Task.Run(() => {
        try {
          service.Maintain();
        } catch (Exception ex) {
          NonFatalErrors.Report("Cooling health", ex);
        }
      });
    }

    /// <summary>The cached report, re-evaluated when older than a minute (a few milliseconds).</summary>
    private static CoolingReport FreshCoolingReport(CoolingHealthService service) {
      CoolingReport? report = service.LatestReport;
      if (report == null || (DateTime.UtcNow - report.GeneratedUtc).Duration() > TimeSpan.FromMinutes(1))
        report = service.Evaluate();
      return report;
    }

    /// <summary>Raised on the thread pool; the alert engine notifies through the tray.</summary>
    private void OnCoolingWorse(object? sender, CoolingNotification e) {
      // The component's id rides along, so clicking the notification opens its module.
      alerts.Report(DiagnosticRules.CoolingWorse, DiagnosticSeverity.Warning,
        e.Component.Name + ": cooling has got worse", e.Finding.Message, e.Component.HardwareName, e.Component.Id);
    }

    // ---- settings ---------------------------------------------------------------

    private void BuildCoolingHealthSettings(SettingsPanel page) {
      CoolingHealthService? service = coolingHealth;
      if (service == null)
        return;
      SettingsSection section = page.AddSection("Cooling health",
        "Learns over weeks how warm each part runs at each load, and tells you when cooling gets " +
        "worse: dust, dried thermal paste, a weakening fan or pump. Passive, and stays on this PC.");
      section.AddToggle("Learn cooling health",
        "Records steady temperatures as daily statistics (about 2 MB a year).",
        () => service.Enabled, value => service.Enabled = value);
      section.KeywordsForLastRow("dust thermal paste degradation");
      section.AddInfo("Status", DescribeCoolingHealth);
      section.AddButton("Health page", "Every part against its baseline, with weekly trends (Ctrl+4).",
        "Open", () => ShowHealthPage(null));
      section.AddButton("New baseline",
        "After cleaning or new thermal paste: compare from tomorrow on, and show what it changed.",
        "Start", () => {
          if (ModernMessage.Confirm(this, "Start a new cooling baseline?",
            "Use this after cleaning the PC, new thermal paste or a new cooler. Temperatures from " +
            "tomorrow on become the new normal, and the improvement is shown once a few days are " +
            "learned. The history is kept.", "Start new baseline"))
            RunCoolingAction(() => service.SetBaseline(null, "Cleaned"));
        });
      section.AddButton("Learned data",
        "Deletes everything learned so far, including the baseline. Learning starts over.",
        "Reset", ResetCoolingData);
    }

    /// <summary>Asks, then deletes what cooling health learned (also under Settings › Data and privacy).</summary>
    private void ResetCoolingData() {
      CoolingHealthService? service = coolingHealth;
      if (service != null && ModernMessage.Confirm(this, "Reset learned cooling data?",
        "Everything learned about your PC's temperatures is deleted, including the baseline, and " +
        "learning starts over. This cannot be undone.", "Reset"))
        RunCoolingAction(service.ResetData);
    }

    private void RunCoolingAction(Action action) {
      try {
        action();
      } catch (Exception ex) {
        NonFatalErrors.Report("Cooling health", ex);
      }
    }

    private string DescribeCoolingHealth() {
      CoolingHealthService? service = coolingHealth;
      if (service == null)
        return "";
      if (!service.Enabled)
        return "Off. What was learned is kept.";
      if (coolingLoad != null && !coolingLoad.IsCompleted)
        return "Starting.";
      CoolingReport report = FreshCoolingReport(service);
      int present = 0;
      ComponentHealth? worst = null;
      ComponentHealth? learning = null;
      foreach (ComponentHealth c in report.Components) {
        if (!c.IsPresent)
          continue;
        present++;
        if (worst == null || c.Verdict > worst.Verdict)
          worst = c;
        if (!c.Learning.Ready && (learning == null || c.Learning.BaselineDays > learning.Learning.BaselineDays))
          learning = c;
      }
      if (present == 0)
        return "No temperature sensors found yet.";
      CultureInfo culture = CultureInfo.CurrentCulture;
      string parts = present.ToString(culture) + (present == 1 ? " part" : " parts");
      switch (report.Verdict) {
        case CoolingVerdict.Worse:
        case CoolingVerdict.Watch:
          return worst!.Summary;
        case CoolingVerdict.Good:
          return "Cooling as good as in the baseline (" + parts + " watched" +
            (report.AmbientKnown ? ", room temperature from " + report.AmbientSensorName : "") + ").";
        default:
          return "Learning: " + (learning?.Learning.Text ?? "0 of 7 days") + " (" + parts + ").";
      }
    }
  }
}
