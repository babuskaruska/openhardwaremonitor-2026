/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Cooling health in the application: the engine learns on the sensor
  /// thread (PollOnSensorThread); this part loads and saves its history,
  /// runs the periodic evaluation off the UI thread, turns "became Worse"
  /// into an alert with a notification, and offers a small settings section.
  /// The Health page itself reads <see cref="coolingHealth"/>.
  /// </summary>
  partial class MainForm {

    private CoolingHealthService? coolingHealth;
    private Task? coolingLoad;
    private Task? coolingMaintenance;
    private System.Windows.Forms.Timer? coolingTimer;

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
      alerts.Report(DiagnosticRules.CoolingWorse, DiagnosticSeverity.Warning,
        e.Component.Name + ": cooling has got worse", e.Finding.Message, e.Component.HardwareName);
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
      section.AddInfo("Status", DescribeCoolingHealth);
      section.AddButton("New baseline",
        "After cleaning or new thermal paste: compare from tomorrow on, and show what it changed.",
        "Start", () => {
          if (ModernMessage.Confirm(this, "Start a new cooling baseline?",
            "Use this after cleaning the PC, new thermal paste or a new cooler. Temperatures from " +
            "tomorrow on become the new normal, and the improvement is shown once a few days are " +
            "learned. The history is kept.", "Start new baseline"))
            RunCoolingAction(() => service.SetBaseline(null, "Set in Settings"));
        });
      section.AddButton("Learned data",
        "Deletes everything learned so far, including the baseline. Learning starts over.",
        "Reset", () => {
          if (ModernMessage.Confirm(this, "Reset learned cooling data?",
            "Everything learned about your PC's temperatures is deleted, including the baseline, and " +
            "learning starts over. This cannot be undone.", "Reset"))
            RunCoolingAction(service.ResetData);
        });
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
