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
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Alerts in the interface. The engine lives in the library and runs on the
  /// sensor thread after every update (PollOnSensorThread); this part turns
  /// its alerts into Windows notifications, the overview chip, a settings
  /// section and the rule and history dialogs.
  /// </summary>
  partial class MainForm {

    private const string AlertNotificationsSetting = "alerts.notifications";

    private AlertEngine alerts = null!;

    /// <summary>Called from InitializePages, before sensor polling starts.</summary>
    private void InitializeAlerts() {
      alerts = new AlertEngine(computer, settings) { FormatValue = FormatAlertValue };
      alerts.AlertRaised += OnAlertRaised;
      InitializeAlertActions(); // MainForm.AlertActions.cs
      overview.AlertStatus = GetAlertStatus;
      overview.AlertsRequested += delegate { ShowRecentAlerts(); };
      InitializeTrayShortcuts(); // MainForm.Tray.cs
    }

    private (int Count, Severity Severity) GetAlertStatus() {
      int count = alerts.ActiveCount;
      Severity severity = alerts.HighestActiveSeverity == DiagnosticSeverity.Critical
        ? Severity.Hot : Severity.Warm;
      return (count, severity);
    }

    // Called on the sensor thread; it only reads the unit setting.
    private string FormatAlertValue(float value, SensorType type) {
      return AlertValueFormat.Format(value, type, unitManager.TemperatureUnit);
    }

    /// <summary>Raised on the sensor thread; the tray marshals to the UI thread.</summary>
    private void OnAlertRaised(object? sender, AlertRecord record) {
      // Actions follow the rule, not the notification switch; the engine
      // decides once per episode (AlertActionRunner).
      RunAlertActions(record);
      ForwardAlertToPhone(record); // MainForm.PhoneNotifications.cs
      if (!record.Notify || !settings.GetValue(AlertNotificationsSetting, true) || AlertsPaused)
        return;
      // Cooling notifications open the Health page on the component they are about.
      string? cooling = record.RuleId == DiagnosticRules.CoolingWorse ? record.SensorIdentifier : null;
      // Data cap notifications open the data usage details.
      bool dataCap = record.RuleId == DiagnosticRules.DataCap;
      systemTray.ShowNotification(record.DisplayTitle, record.DisplayMessage,
        record.Severity == DiagnosticSeverity.Critical ? ToolTipIcon.Error : ToolTipIcon.Warning,
        dataCap ? () => {
          BringWindowForward();
          ShowNetworkUsage();
        } : cooling == null ? BringWindowForward : () => {
          BringWindowForward();
          ShowHealthPage(cooling);
        });
    }

    private System.Threading.RegisteredWaitHandle? showSignalWait;

    /// <summary>
    /// Shows the window when a second copy of the application is started
    /// (Program.ShowSignal): otherwise double-clicking the shortcut while
    /// the window is in the tray looks as if nothing happened.
    /// </summary>
    private void WatchShowSignal() {
      System.Threading.EventWaitHandle? signal = Program.ShowSignal;
      if (signal == null)
        return;
      showSignalWait = System.Threading.ThreadPool.RegisterWaitForSingleObject(signal, delegate {
        try {
          if (!IsDisposed && IsHandleCreated)
            BeginInvoke((Action)BringWindowForward);
        } catch (Exception) {
          // The window is closing.
        }
      }, null, System.Threading.Timeout.Infinite, false);
      FormClosed += delegate { showSignalWait?.Unregister(null); };
    }

    private void BringWindowForward() {
      if (!Visible)
        Visible = true;
      if (WindowState == FormWindowState.Minimized)
        WindowState = FormWindowState.Normal;
      Activate();
    }

    // ---- settings ---------------------------------------------------------------

    private void BuildAlertSettings(SettingsPanel page) {
      SettingsSection section = page.AddSection("Watching and notifications",
        "Readings are checked after every update. You are told when something needs attention.");
      section.AddToggle("Watch for problems", "Check sensors against the rules below.",
        () => alerts.Enabled, value => alerts.Enabled = value);
      section.AddToggle("Show notifications",
        TrF("A Windows notification when an alert fires. The same alert repeats at most every {0} minutes.",
          alerts.Cooldown.TotalMinutes.ToString("0", CultureInfo.CurrentCulture)),
        () => settings.GetValue(AlertNotificationsSetting, true),
        value => settings.SetValue(AlertNotificationsSetting, value),
        () => alerts.Enabled);
      section.KeywordsForLastRow("toast windows notifications");
      section.AddButton("Pause notifications", "No notifications for an hour, for a game or a benchmark. Alerts " +
        "are still recorded. Also in the menu of the icon next to the clock.", "Pause for 1 hour",
        () => PauseAlerts(TimeSpan.FromHours(1)));
      section.ShowLastRowWhen(() => !AlertsPaused);
      section.KeywordsForLastRow("mute silence quiet do not disturb");
      section.AddButton("Notifications paused", null, "Resume", ResumeAlerts,
        describe: () => TrF("Until {0}. Alerts are still recorded.", new DateTime(System.Threading.Interlocked.Read(ref alertsPausedUntil),
          DateTimeKind.Utc).ToLocalTime().ToString("t", CultureInfo.CurrentCulture)));
      section.ShowLastRowWhen(() => AlertsPaused);

      foreach (AlertRuleInfo rule in AlertEngine.BuiltInRules) {
        section.AddToggle(rule.Title, DescribeAlertRule(rule),
          () => alerts.IsRuleEnabled(rule.Id), value => alerts.SetRuleEnabled(rule.Id, value),
          () => alerts.Enabled);
        // Descriptions quote temperatures, which follow the unit setting.
        BindDescription(section, () => DescribeAlertRule(rule));
      }

      section.AddButton("Custom rules", DescribeCustomRules(), "Manage", ShowAlertRulesDialog);
      BindDescription(section, DescribeCustomRules);
      section.AddButton("Actions for built-in rules", DescribeBuiltInActions(), "Choose…", ShowBuiltInAlertActions);
      BindDescription(section, DescribeBuiltInActions);
      section.KeywordsForLastRow("sound sleep shut down shutdown program run action");
      section.AddInfo("Latest alert", DescribeLatestAlert);
      section.AddButton("Recent alerts",
        TrF("The last {0} alerts since OHM Bench started.", AlertEngine.MaxRecentAlerts.ToString(CultureInfo.CurrentCulture)),
        "Show", ShowRecentAlerts);
    }

    /// <summary>
    /// Lets the row just added re-read its description whenever the page
    /// refreshes. The settings API only offers that for info rows, so this
    /// reaches the row directly; it is always the section's last child.
    /// </summary>
    private static void BindDescription(SettingsSection section, Func<string> description) {
      if (section.Controls.Count > 0 &&
        section.Controls[section.Controls.Count - 1] is SettingRow row)
        row.DescriptionProvider = description;
    }

    private string DescribeAlertRule(AlertRuleInfo rule) {
      TemperatureUnit unit = unitManager.TemperatureUnit;
      string duration = AlertValueFormat.Duration((int)rule.Duration.TotalSeconds);
      switch (rule.Id) {
        case DiagnosticRules.CpuTemperatureNearTjMax:
          return TrF("Within {0} of the throttling limit (TjMax) for {1}.", AlertValueFormat.TemperatureDifference(
            DiagnosticThresholds.CpuTjMaxWarningMargin, unit), duration);
        case DiagnosticRules.GpuTemperatureHigh:
          return TrF("Graphics core at {0} or hotter for {1}.", AlertValueFormat.Format(DiagnosticThresholds.GpuCoreWarning,
            SensorType.Temperature, unit), duration);
        case DiagnosticRules.StorageTemperatureHigh:
          return TrF("A drive at {0} or hotter for {1}.", AlertValueFormat.Format(DiagnosticThresholds.StorageTemperatureWarning,
            SensorType.Temperature, unit), duration);
        case DiagnosticRules.FanStoppedWhileHot:
          return TrF("A fan stays at 0 RPM for {0} while its hardware is above {1}.", duration,
            AlertValueFormat.Format(DiagnosticThresholds.FanHotTemperature,
              SensorType.Temperature, unit));
        case DiagnosticRules.StorageMediaErrors:
          return Tr("A drive reports more media errors than last time. Errors it already had do not alert again.");
        case DiagnosticRules.StorageSpareLow:
          return TrF("SSD spare capacity below {0} or below the drive's own limit.", AlertValueFormat.Format(
            DiagnosticThresholds.StorageSpareWarning, SensorType.Level, unit));
        case DiagnosticRules.VoltageOutOfRange:
          return TrF("A 3.3, 5 or 12 V supply rail more than {0} off for {1}.", AlertValueFormat.Format(
            DiagnosticThresholds.RailTolerance * 100, SensorType.Level, unit), duration);
        case DiagnosticRules.CmosBatteryLow:
          return TrF("The motherboard coin cell below {0} for {1}.", AlertValueFormat.Format(
            DiagnosticThresholds.CmosBatteryLow, SensorType.Voltage, unit), duration);
        case DiagnosticRules.CoolingWorse:
          return Tr("Cooling health finds a part clearly warmer than its learned baseline (dust, paste, a fan). " +
            "At most once a week per part.");
        case DiagnosticRules.DataCap:
          return Tr("This PC's downloads (and uploads, if they count) reach 80 % and then 100 % of the monthly data " +
            "cap set under Network data usage. Once each per billing cycle.");
        default:
          return "";
      }
    }

    private string DescribeCustomRules() {
      int count = alerts.CustomRules.Count;
      string What = Tr("Alert when a sensor you choose goes above or below a value, with a sound, a program, " +
        "sleep or shut down if you like.");
      if (count == 0)
        return What;
      return TrN(count, "1 rule.", "{0} rules.") + " " + What;
    }

    private string DescribeLatestAlert() {
      AlertRecord? latest = alerts.LatestAlert;
      if (latest == null)
        return alerts.Enabled ? Tr("None since OHM Bench started.") : Tr("Alerts are off.");
      return AlertValueFormat.Time(latest.Time) + "  ·  " + latest.DisplayTitle;
    }

    // ---- pausing notifications --------------------------------------------------

    // UTC ticks; read on the sensor thread.
    private long alertsPausedUntil;
    private Timer? alertsPauseTimer;

    private bool AlertsPaused {
      get { return DateTime.UtcNow.Ticks < System.Threading.Interlocked.Read(ref alertsPausedUntil); }
    }

    private void PauseAlerts(TimeSpan duration) {
      System.Threading.Interlocked.Exchange(ref alertsPausedUntil, DateTime.UtcNow.Add(duration).Ticks);
      alertsPauseTimer?.Dispose();
      alertsPauseTimer = new Timer { Interval = (int)Math.Min(int.MaxValue, duration.TotalMilliseconds + 500) };
      alertsPauseTimer.Tick += delegate { ResumeAlerts(); };
      alertsPauseTimer.Start();
      ApplicationLog.Info("Alert notifications paused for " + duration.TotalMinutes.ToString("0", CultureInfo.InvariantCulture) + " minutes.");
      OnAlertPauseChanged();
    }

    private void ResumeAlerts() {
      alertsPauseTimer?.Dispose();
      alertsPauseTimer = null;
      if (System.Threading.Interlocked.Exchange(ref alertsPausedUntil, 0) != 0)
        OnAlertPauseChanged();
    }

    private void OnAlertPauseChanged() {
      UpdateTrayPauseItem(); // MainForm.Tray.cs
      if (settingsPage != null && settingsPage.Visible)
        settingsPage.RefreshValues();
    }

    // ---- dialogs ----------------------------------------------------------------

    private void ShowAlertRulesDialog() {
      List<AlertSensorChoice> sensors = poller.RunLocked(() => AlertSensorChoice.Collect(computer));
      using (AlertRulesDialog dialog = new AlertRulesDialog(uiTheme, alerts, sensors, unitManager))
        dialog.ShowDialog(this);
      settingsPage?.RefreshValues();
    }

    private void ShowRecentAlerts() {
      using (RecentAlertsDialog dialog = new RecentAlertsDialog(uiTheme, alerts.GetRecentAlerts()))
        dialog.ShowDialog(this);
    }
  }
}
