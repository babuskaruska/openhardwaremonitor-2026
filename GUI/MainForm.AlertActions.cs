/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Alert actions in the application: system sounds, programs the user
  /// chose for their own rules, and sleep or shut down after a 60-second
  /// countdown that can be cancelled. The engine decides when (once per
  /// alert episode); this part only carries them out.
  /// </summary>
  partial class MainForm : IAlertActionHost {

    private AlertActionRunner? alertActions;
    private PowerCountdownDialog? powerCountdown;

    private void InitializeAlertActions() {
      alertActions = new AlertActionRunner(alerts, this);
    }

    /// <summary>On the sensor thread, for every logged alert.</summary>
    private void RunAlertActions(AlertRecord record) {
      try {
        AlertActions? ran = alertActions?.Handle(record, AlertsPaused);
        if (ran != null)
          using (Translations.Scope(Catalog.English))
            ApplicationLog.Info("Alert actions for \"" + record.Title + "\": " + ran.Describe() + ".");
      } catch (Exception ex) {
        ApplicationLog.Warning("Alert actions failed: " + ex.Message);
      }
    }

    void IAlertActionHost.PlaySound(AlertSound sound) {
      AlertSounds.Play(sound);
    }

    void IAlertActionHost.RunProgram(string path, string? arguments) {
      if (UiThread.Redirect(() => ((IAlertActionHost)this).RunProgram(path, arguments)))
        return;
      // As administrator only what was confirmed in the alert dialog on this
      // PC is started, and only while the program file is unchanged: the
      // settings file can be written without those rights. The file stays
      // open against changes until it has started.
      using IDisposable? hold = AlertProgramApproval.OpenForRun(path, arguments);
      if (hold == null) {
        ApplicationLog.Warning("The alert's program was not started: " + path +
          " was not approved on this PC, or the file changed since it was approved.");
        systemTray.ShowNotification(Tr("Alert program not approved"),
          TrF("{0} was not started: it was not approved in OHM Bench, or the file changed since. Open the alert rule and save its actions again to approve it.",
            Path.GetFileName(path)), ToolTipIcon.Warning, BringWindowForward);
        return;
      }
      try {
        ProcessStartInfo info = new ProcessStartInfo(path) {
          UseShellExecute = true,
          Arguments = arguments ?? ""
        };
        string? folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
          info.WorkingDirectory = folder;
        using (Process.Start(info)) { }
      } catch (Exception ex) {
        ApplicationLog.Warning("The alert's program could not start: " + ex.Message);
        systemTray.ShowNotification(Tr("Alert program did not start"), Path.GetFileName(path) + ": " + ex.Message,
          ToolTipIcon.Warning, BringWindowForward);
      }
    }

    void IAlertActionHost.RequestPower(AlertPowerAction action, string reason) {
      if (UiThread.Redirect(() => ((IAlertActionHost)this).RequestPower(action, reason)))
        return;
      // One countdown at a time; a later alert does not restart it.
      if (powerCountdown != null || action == AlertPowerAction.None)
        return;
      PowerCountdown countdown = new PowerCountdown(action, DateTime.UtcNow, PowerCountdown.DefaultLength);
      PowerCountdownDialog dialog = new PowerCountdownDialog(uiTheme, countdown, reason);
      powerCountdown = dialog;
      dialog.FormClosed += delegate {
        powerCountdown = null;
        bool go = dialog.Confirmed && !countdown.Cancelled;
        dialog.Dispose();
        if (go)
          CarryOutPowerAction(action);
        else
          ApplicationLog.Info("Alert action cancelled: " + AlertActions.PowerKey(action) + ".");
      };
      dialog.Show();
      dialog.Activate();
    }

    private void CarryOutPowerAction(AlertPowerAction action) {
      ApplicationLog.Info("Alert action: " + AlertActions.PowerKey(action) + ".");
      try {
        if (action == AlertPowerAction.Sleep) {
          Application.SetSuspendState(PowerState.Suspend, false, false);
        } else if (action == AlertPowerAction.ShutDown) {
          SaveConfiguration();
          // The full path: a bare "shutdown.exe" is looked up in the
          // application's own folder first, and this process usually runs as
          // administrator from a folder the user (or a download) can write to.
          string shutdown = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
            "shutdown.exe");
          using (Process.Start(new ProcessStartInfo(shutdown, "/s /t 0") {
            UseShellExecute = false,
            CreateNoWindow = true
          })) { }
        }
      } catch (Exception ex) {
        ApplicationLog.Warning("The alert's power action failed: " + ex.Message);
      }
    }

    // ---- settings and dialogs ----------------------------------------------------

    private void ShowBuiltInAlertActions() {
      using (BuiltInAlertActionsDialog dialog = new BuiltInAlertActionsDialog(uiTheme, alerts))
        dialog.ShowDialog(this);
      settingsPage?.RefreshValues();
    }

    private string DescribeBuiltInActions() {
      int count = 0;
      foreach (AlertRuleInfo rule in AlertEngine.BuiltInRules)
        if (!alerts.GetBuiltInActions(rule.Id).IsEmpty)
          count++;
      return count == 0
        ? Tr("A sound, or sleep or shut down after a countdown, when a built-in alert fires. None set.")
        : TrN(count, "1 rule has actions. Sleep and shut down wait 60 seconds so you can cancel.",
          "{0} rules have actions. Sleep and shut down wait 60 seconds so you can cancel.");
    }
  }
}
