/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.LowLevel;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Utilities;

namespace OpenHardwareMonitor.GUI {

  /// <summary>The ids of the settings categories, for <see cref="MainForm.ShowSettings"/>.</summary>
  internal static class SettingsCategories {
    public const string General = "general";
    public const string Appearance = "appearance";
    public const string Widgets = "widgets";
    public const string Access = "access";
    public const string Fans = "fans";
    public const string Lighting = "lighting";
    public const string Alerts = "alerts";
    public const string Health = "health";
    public const string Energy = "energy";
    public const string GameLab = "gamelab";
    public const string Network = "network";
    public const string Logging = "logging";
    public const string Integrations = "integrations";
    public const string Updates = "updates";
    public const string Data = "data";
    public const string Trust = "trust";
    public const string About = "about";
  }

  /// <summary>
  /// The settings page: its categories, in the order of the rail, and the
  /// sections each one holds. Feature files add their own sections
  /// (Build*Settings); this file decides where they go. Every setting keeps
  /// its key, so nothing changes for an existing settings file.
  /// </summary>
  partial class MainForm {

    private bool settingsBuilt;
    private Timer? settingsBuildTimer;
    private int startupTheme = -1;

    /// <summary>
    /// Filling the settings page took about 180 ms, which delayed the first
    /// paint of the window and the start of hardware detection. The rail is
    /// set up two seconds after start, or when the page is first shown if
    /// that is sooner, and each category builds its rows when it is first
    /// opened or searched.
    /// </summary>
    private void ScheduleSettingsBuild() {
      settingsBuildTimer = new Timer { Interval = 2000 };
      settingsBuildTimer.Tick += delegate { EnsureSettingsBuilt(); };
      settingsBuildTimer.Start();
    }

    private void EnsureSettingsBuilt() {
      settingsBuildTimer?.Dispose();
      settingsBuildTimer = null;
      if (settingsBuilt || settingsPage == null)
        return;
      settingsBuilt = true;
      startupTheme = theme.Value;
      settingsPage.RestartRequested += delegate { RestartApplication(); };
      BuildSettings(settingsPage);
      UpdateRestartNotice();
      if (settingsPage.Visible)
        settingsPage.RefreshValues();
    }

    /// <summary>
    /// Opens Settings on a category (an id from <see cref="SettingsCategories"/>)
    /// and, if given, scrolls to one of its sections by title. Brings the
    /// window forward, so notifications and the tray can use it too.
    /// </summary>
    private void ShowSettings(string category, string? section = null) {
      BringWindowForward();
      ShowPage(SettingsPageIndex);
      EnsureSettingsBuilt();
      settingsPage?.ShowCategory(category, section);
    }

    private void BuildSettings(SettingsPanel page) {
      SettingsCategory general = page.AddCategory(SettingsCategories.General, "General",
        "Starting, closing, units and how often the sensors are read.", SettingsGlyph.General,
        BuildGeneralSettings);
      general.Reset = ResetGeneralSettings;
      general.ResetSummary =
        "Start minimized and Keep running when the window is closed go off, minimizing hides to the " +
        "notification area, sensors are read every second and temperatures show in °C. Start with Windows is " +
        "not changed.";

      SettingsCategory appearance = page.AddCategory(SettingsCategories.Appearance, "Appearance",
        "Theme, accent, style, the overview layout, motion and the sensor list.", SettingsGlyph.Appearance,
        BuildAppearanceSettings);
      appearance.Reset = ResetAppearanceSettings;
      appearance.ResetSummary = "The theme follows Windows (after a restart), animations go on, and the sensor " +
        "list shows the Value and Max columns and the marks for estimates without hidden sensors. Sensor " +
        "customizations are kept.";

      // Readings outside the window: widgets on the desktop, and the full-screen panel for a second screen.
      SettingsCategory widgetsCategory = page.AddCategory(SettingsCategories.Widgets, "Widgets and sensor panel",
        "Live readings outside the window: widgets on the desktop, and a full-screen sensor panel for a small " +
        "second screen.", SettingsGlyph.Widgets,
        p => {
          BuildWidgetSettings(p); // MainForm.Widgets.cs
          BuildSensorPanelSettings(p); // MainForm.SensorPanel.cs
        });
      widgetsCategory.Keywords = "gadget widget desktop sensor panel second screen";
      widgetsCategory.Reset = ResetWidgetSettings; // MainForm.Widgets.cs
      widgetsCategory.ResetSummary = "The widgets are switched off, click-through goes off, and snapping and " +
        "hiding during full-screen games go on. Your widgets and their places are kept. The sensor panel is not changed.";

      SettingsCategory access = page.AddCategory(SettingsCategories.Access, "Hardware access",
        "How deep OHM Bench can read, and which hardware it reads at all.", SettingsGlyph.Access,
        BuildAccessSettings);
      access.Keywords = "sensors pawnio administrator";
      access.Reset = ResetHardwareSettings;
      access.ResetSummary = "Every kind of hardware is read again. PawnIO and administrator rights are not changed.";

      page.AddCategory(SettingsCategories.Fans, "Fans",
        "Whether OHM Bench may change fan speeds. Curves, profiles and calibration are on the Fans page.",
        SettingsGlyph.Fans, BuildFanSettings);

      page.AddCategory(SettingsCategories.Lighting, "Lighting",
        "RGB lighting through OpenRGB and Windows Dynamic Lighting. Effects and profiles are on the Lighting page.",
        SettingsGlyph.Lighting, BuildLightingSettings);

      SettingsCategory alertsCategory = page.AddCategory(SettingsCategories.Alerts, "Alerts",
        "Which problems OHM Bench watches for, and how it tells you: on this PC and, if you set it up, on your phone.", SettingsGlyph.Alerts,
        p => {
          BuildAlertSettings(p);
          BuildPhoneNotificationSettings(p); // MainForm.PhoneNotifications.cs
        });
      alertsCategory.Keywords = "notifications phone ntfy discord webhook";
      alertsCategory.Reset = ResetAlertSettings;
      alertsCategory.ResetSummary = "Alerts and their notifications go on, and so does every built-in rule. Your " +
        "own rules and the recent alerts are kept.";

      page.AddCategory(SettingsCategories.Health, "Health",
        "Cooling health, drive wear and the throttling log: what is learned in the background.", SettingsGlyph.Health,
        p => {
          BuildCoolingHealthSettings(p); // MainForm.Health.cs
          BuildDriveAndThrottleSettings(p); // MainForm.Extras.cs
        });

      SettingsCategory energyCategory = page.AddCategory(SettingsCategories.Energy, "Energy",
        "What the PC draws from the wall, the energy it uses and what that costs.", SettingsGlyph.Energy,
        p => {
          BuildEnergySettings(p); // MainForm.Energy.cs
          BuildCo2Settings(p); // MainForm.Co2.cs
        });
      energyCategory.Reset = ResetEnergySettings; // MainForm.Energy.cs
      energyCategory.ResetSummary = "Energy tracking goes on and the power estimate goes back to automatic: " +
        "88 % power supply efficiency, the rest of the PC worked out from its parts, and no monitor. Your " +
        "electricity prices, the currency, a wall meter calibration and the recorded energy are kept.";

      SettingsCategory gameLabCategory = page.AddCategory(SettingsCategories.GameLab, "Game lab",
        "Frame rate and lows in games, a record of each session, the in-game overlay and a fan profile for games.",
        SettingsGlyph.Games, BuildGameLabSettings); // MainForm.GameLab.cs
      gameLabCategory.Keywords = "fps frame rate games presentmon 1% low overlay";

      page.AddCategory(SettingsCategories.Network, "Network data",
        "What this PC downloads and uploads per day and month, and a monthly data cap.", SettingsGlyph.Network,
        BuildNetworkUsageSettings); // MainForm.Extras.cs

      SettingsCategory logging = page.AddCategory(SettingsCategories.Logging, "Logging and recording",
        "A sensor log in CSV files, recordings of a benchmark or game session, and the long sensor history.",
        SettingsGlyph.Logging,
        p => {
          BuildLoggingSettings(p);
          BuildRecordingSettings(p); // MainForm.Recording.cs
          BuildLongHistorySettings(p); // MainForm.LongHistory.cs
        });
      logging.Reset = ResetLoggingSettings;
      logging.ResetSummary = "Logging to a file goes off, the log interval goes back to 1 s with every sensor " +
        "logged, and a recording resets minimum and maximum when it starts. Log files are kept.";

      page.AddCategory(SettingsCategories.Integrations, "Integrations",
        "Share sensors with other programs and devices: a web dashboard and API, a paired phone, other PCs on your " +
        "network, Prometheus, MQTT and Home Assistant, and an in-game overlay. All off until you turn them on.", SettingsGlyph.Integrations,
        p => {
          BuildWebServerSettings(p);
          BuildMultiPcSettings(p); // MainForm.MultiPc.cs
          BuildIntegrationSettings(p); // MainForm.Integrations.cs
        });

      SettingsCategory updates = page.AddCategory(SettingsCategories.Updates, "Updates",
        "New versions of OHM Bench, checked on GitHub.", SettingsGlyph.Updates,
        BuildUpdateSettings); // MainForm.Maintenance.cs
      updates.Keywords = "version";
      updates.Reset = ResetUpdateSettings;
      updates.ResetSummary = "Daily checks go on and automatic installation goes off.";

      SettingsCategory data = page.AddCategory(SettingsCategories.Data, "Data and backup",
        "Where everything is kept, backups, and deleting what was learned. Nothing leaves this PC unless you send it.",
        SettingsGlyph.Data, BuildDataSettings); // MainForm.Backup.cs
      data.Keywords = "backup restore folder delete";

      SettingsCategory trust = page.AddCategory(SettingsCategories.Trust, "Trust and privacy",
        "What OHM Bench can read, what it changes, what it keeps and what uses the network.",
        SettingsGlyph.Trust, BuildTrustSettings); // MainForm.Trust.cs
      trust.Keywords = "trust center security network signing checksum pawnio driver";

      page.AddCategory(SettingsCategories.About, "About",
        "Version, what is new, diagnostics and reporting a problem.", SettingsGlyph.About, BuildAboutSettings);
    }

    // ---- General ------------------------------------------------------------------

    private void BuildGeneralSettings(SettingsPanel page) {
      SettingsSection start = page.AddSection("Start and close");
      if (startupManager.IsAvailable) {
        start.AddToggle("Start with Windows", "OHM Bench starts when you sign in.",
          () => autoStart.Value, value => autoStart.Value = value);
        start.KeywordsForLastRow("startup autostart boot sign in");
      }
      start.AddToggle("Start minimized", "Open in the notification area instead of a window.",
        () => startMinimized.Value, value => startMinimized.Value = value);
      start.AddToggle("Minimize to the notification area",
        "Minimizing hides the window; the icon stays next to the clock.",
        () => minimizeToTray.Value, value => minimizeToTray.Value = value);
      start.KeywordsForLastRow("tray taskbar");
      start.AddToggle("Keep running when the window is closed",
        "Closing the window keeps sensors, logging and fan control running. Exit from the icon next to the clock.",
        () => minimizeOnClose.Value, value => minimizeOnClose.Value = value);
      start.KeywordsForLastRow("tray background close");

      SettingsSection measure = page.AddSection("Readings");
      measure.AddChoice("Temperature unit", "Everywhere: pages, alerts, the tray, the overlay and MQTT.",
        new[] { "°C", "°F" },
        () => unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit ? 1 : 0,
        index => {
          if (index == 1)
            fahrenheitMenuItem_Click(this, EventArgs.Empty);
          else
            celsiusMenuItem_Click(this, EventArgs.Empty);
        });
      measure.KeywordsForLastRow("celsius fahrenheit units");
      int[] updateIntervals = WithCurrent(UpdateIntervals, poller.IntervalMilliseconds);
      measure.AddChoice("Update interval",
        "How often sensors are read. Longer intervals use less power.",
        Array.ConvertAll(updateIntervals, ms => FormatInterval(TimeSpan.FromMilliseconds(ms))),
        () => Array.IndexOf(updateIntervals, poller.IntervalMilliseconds),
        index => SetUpdateInterval(updateIntervals[index]));
      measure.KeywordsForLastRow("polling refresh rate");
      measure.AddButton("Minimum and maximum values", "Start recording lows, highs and averages again (Ctrl+R).",
        "Reset", () => resetMinMaxMenuItem_Click(this, EventArgs.Empty));
      BuildLanguageSettings(page); // MainForm.Language.cs
    }

    private static readonly int[] UpdateIntervals = { 500, 1000, 2000, 5000 };

    /// <summary>
    /// The usual choices plus the current value when it is none of them (set
    /// in an older version, the classic menu or the settings file), in order,
    /// so a choice is never shown with nothing selected.
    /// </summary>
    private static int[] WithCurrent(int[] usual, int current) {
      if (Array.IndexOf(usual, current) >= 0 || current < 0)
        return usual;
      int[] all = new int[usual.Length + 1];
      usual.CopyTo(all, 0);
      all[usual.Length] = current;
      Array.Sort(all);
      return all;
    }

    /// <summary>"0.5 s", "30 s", "2 min", "6 h".</summary>
    private static string FormatInterval(TimeSpan interval) {
      if (interval.TotalHours >= 1 && interval.TotalHours == Math.Floor(interval.TotalHours))
        return interval.TotalHours.ToString("0", CultureInfo.CurrentCulture) + " h";
      if (interval.TotalMinutes >= 1 && interval.TotalMinutes == Math.Floor(interval.TotalMinutes))
        return interval.TotalMinutes.ToString("0", CultureInfo.CurrentCulture) + " min";
      return interval.TotalSeconds.ToString("0.##", CultureInfo.CurrentCulture) + " s";
    }

    private void SetUpdateInterval(int milliseconds) {
      poller.IntervalMilliseconds = milliseconds;
      settings.SetValue("sensorUpdateInterval", milliseconds);
    }

    private void ResetGeneralSettings() {
      startMinimized.Value = false;
      minimizeToTray.Value = true;
      minimizeOnClose.Value = false;
      SetUpdateInterval(1000);
      if (unitManager.TemperatureUnit != TemperatureUnit.Celsius)
        celsiusMenuItem_Click(this, EventArgs.Empty);
    }

    // ---- Appearance ---------------------------------------------------------------

    private void BuildAppearanceSettings(SettingsPanel page) {
      SettingsSection look = page.AddSection("Look");
      look.AddChoice("Theme", "Light paper or dark graphite. Takes effect the next time OHM Bench starts.",
        new[] { "Follow Windows", "Light", "Dark" },
        () => theme.Value, index => {
          theme.Value = index;
          UpdateRestartNotice();
        });
      look.KeywordsForLastRow("dark mode light mode colour color");
      look.BadgeForLastRow(() => startupTheme >= 0 && theme.Value != startupTheme ? "Restart to apply" : null);
      BuildThemeStyleRows(look); // MainForm.OverviewLayout.cs
      look.AddToggle("Animations",
        "Smooth motion throughout the interface. Also follows the Windows animation effects setting.",
        () => !Animator.UserDisabled, SetAnimations);
      look.KeywordsForLastRow("motion effects");
      BuildOverviewLayoutSettings(page); // MainForm.OverviewLayout.cs

      SettingsSection list = page.AddSection("Sensor list",
        "The columns and sensors of the Sensors page (Ctrl+2).");
      list.AddToggle("Value", "The current reading.", () => showValue.Value, value => showValue.Value = value);
      list.KeywordsForLastRow("column");
      list.AddToggle("Min", "The lowest reading since start or the last reset.", () => showMin.Value,
        value => showMin.Value = value);
      list.KeywordsForLastRow("column minimum");
      list.AddToggle("Max", "The highest reading since start or the last reset.", () => showMax.Value,
        value => showMax.Value = value);
      list.KeywordsForLastRow("column maximum");
      BuildSensorListExtras(list); // MainForm.SensorCustomization.cs
      list.AddToggle("Show hidden sensors", "Include sensors hidden by default or by you.",
        () => showHiddenSensors.Value, value => showHiddenSensors.Value = value);
      BuildSensorCustomizationSettings(page);
    }

    private void SetAnimations(bool value) {
      Animator.UserDisabled = !value;
      settings.SetValue("animations", value);
    }

    private void ResetAppearanceSettings() {
      theme.Value = 0;
      ResetThemeStyle(); // MainForm.OverviewLayout.cs
      SetAnimations(true);
      showValue.Value = true;
      showMin.Value = false;
      showMax.Value = true;
      showAverage.Value = false;
      ShowMarks = true;
      showHiddenSensors.Value = false;
      UpdateRestartNotice();
    }

    // ---- Hardware access ----------------------------------------------------------

    private void BuildAccessSettings(SettingsPanel page) {
      SettingsSection access = page.AddSection("Sensor access",
        "Processor temperatures, motherboard sensors and fan control need the PawnIO driver and administrator " +
        "rights. Graphics cards, drives and USB devices work without them.");
      access.AddInfo("Access now", () => HardwareAccess.Tier == AccessTier.Deep
        ? TrF("Full access through {0}.", HardwareAccess.BackendName) +
          (HardwareAccess.UnavailableReason != null ? " " + HardwareAccess.UnavailableReason : "")
        : Tr("Basic access.") + " " + (HardwareAccess.UnavailableReason ?? ""));
      AddPawnIoSetupRow(access); // Guided PawnIO setup: MainForm.PawnIoSetup.cs
      access.KeywordsForLastRow("pawnio driver");
      access.AddInfo("Administrator rights", () => isElevated
        ? Tr("Running as administrator.")
        : Tr("Not running as administrator: processor temperatures, motherboard sensors and fan control are unavailable."));
      access.AddButton("Restart as administrator",
        "Enables processor temperatures, motherboard sensors and fan control.",
        "Restart", RestartAsAdministrator, ButtonKind.Primary, () => !isElevated);
      access.KeywordsForLastRow("admin elevated uac");
      access.AddButton("PawnIO modules", PawnIoModulesFolder.Replace(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "%LOCALAPPDATA%",
        StringComparison.OrdinalIgnoreCase), "Open folder", () => OpenFolder(PawnIoModulesFolder));
      access.AddInfo("Sensor update time", () => TrF("The last update of all sensors took {0} ms.",
        poller.LastUpdateMilliseconds.ToString("0", CultureInfo.CurrentCulture)));

      SettingsSection sensors = page.AddSection("Hardware to read",
        "Turn off hardware you do not need; every update then does less work.");
      sensors.AddToggle("Processor", null, () => readCpuSensors.Value,
        value => readCpuSensors.Value = value);
      sensors.KeywordsForLastRow("cpu");
      sensors.AddToggle("Graphics cards", null, () => readGpuSensors.Value,
        value => readGpuSensors.Value = value);
      sensors.KeywordsForLastRow("gpu");
      sensors.AddToggle("Memory", null, () => readRamSensors.Value,
        value => readRamSensors.Value = value);
      sensors.KeywordsForLastRow("ram dimm");
      sensors.AddToggle("Motherboard", "Fans, voltages and board temperatures.",
        () => readMainboardSensors.Value, value => readMainboardSensors.Value = value);
      sensors.AddToggle("Storage", "Drive temperatures, health and space.",
        () => readHddSensors.Value, value => readHddSensors.Value = value);
      sensors.KeywordsForLastRow("ssd hdd nvme disk");
      sensors.AddToggle("External fan controllers", "T-Balancer and Heatmaster devices. Off unless one was found before: looking for them opens every serial port.",
        () => readFanControllersSensors.Value, value => readFanControllersSensors.Value = value);
      BuildDeviceSensorSettings(sensors); // MainForm.Devices.cs
    }

    private static string PawnIoModulesFolder {
      get {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
          "OpenHardwareMonitor", "PawnIOModules");
      }
    }

    private void ResetHardwareSettings() {
      foreach (UserOption option in new[] { readCpuSensors, readGpuSensors, readRamSensors, readMainboardSensors,
        readHddSensors, readFanControllersSensors, readNetworkSensors, readBatterySensors, readControllerSensors })
        option.Value = true;
    }

    // ---- Alerts -------------------------------------------------------------------

    private void ResetAlertSettings() {
      alerts.Enabled = true;
      settings.SetValue(AlertNotificationsSetting, true);
      foreach (AlertRuleInfo rule in AlertEngine.BuiltInRules)
        alerts.SetRuleEnabled(rule.Id, true);
      ResumeAlerts();
    }

    // ---- Logging and recording -----------------------------------------------------

    private void BuildLoggingSettings(SettingsPanel page) {
      SettingsSection logging = page.AddSection("Sensor log",
        "A CSV file per day that opens in Excel or any spreadsheet.");
      logging.AddToggle("Log sensors to a file", "Writes the sensors (all, or the ones you choose) to a CSV file " +
        "in the log folder.", () => logSensors.Value, value => logSensors.Value = value);
      logging.KeywordsForLastRow("csv excel spreadsheet");
      int[] logIntervals = WithCurrent(LogIntervals,
        loggingInterval.Value < LogIntervalLengths.Length ? loggingInterval.Value : -1);
      logging.AddChoice("Log interval", null,
        Array.ConvertAll(logIntervals, position => FormatInterval(LogIntervalLengths[position])),
        () => Array.IndexOf(logIntervals, loggingInterval.Value),
        index => loggingInterval.Value = logIntervals[index]);
      BuildLoggingSelection(logging); // MainForm.Integrations.cs
      logging.AddButton("Log folder", Logger.LogDirectory.Replace(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "%LOCALAPPDATA%",
        StringComparison.OrdinalIgnoreCase), "Open folder", () => OpenFolder(Logger.LogDirectory));
    }

    // Positions in the classic menu's list of intervals (1 s, 2 s, 5 s, 10 s, 30 s, 1 min, 2 min, 5 min, 10 min, 30 min…).
    private static readonly int[] LogIntervals = { 0, 2, 4, 5, 7, 9 };

    /// <summary>The length of each position in the classic menu's list.</summary>
    private static readonly TimeSpan[] LogIntervalLengths = {
      TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10),
      TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5),
      TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(30), TimeSpan.FromHours(1), TimeSpan.FromHours(2),
      TimeSpan.FromHours(6)
    };

    private void ResetLoggingSettings() {
      logSensors.Value = false;
      loggingInterval.Value = 0;
      SetLoggedSensors(null);
      settings.SetValue(ResetOnRecordSetting, true);
    }

    // ---- Integrations ---------------------------------------------------------------

    private void BuildWebServerSettings(SettingsPanel page) {
      if (server.PlatformNotSupported)
        return;
      SettingsSection web = page.AddSection("Web server",
        "A live dashboard and JSON API for browsers, Home Assistant, Grafana and similar tools.");
      web.AddToggle("Run the web server", null, () => runWebServer.Value,
        value => runWebServer.Value = value);
      web.KeywordsForLastRow("http api dashboard browser");
      web.AddToggle("Allow connections from other devices",
        "Other devices connect over plain, unencrypted HTTP with a pairing code: use it only on a network you trust. " +
        "Needs administrator rights.",
        () => server.AllowRemoteConnections, SetAllowRemoteConnections);
      web.KeywordsForLastRow("remote network phone lan");
      web.AddButton("Port and connection link", null, "Change",
        () => serverPortMenuItem_Click(this, EventArgs.Empty),
        describe: () => TrF("Port {0}.", server.ListenerPort.ToString(CultureInfo.InvariantCulture)));
      web.AddInfo("Address on this PC",
        () => server.GetUrl("localhost", server.ListenerPort, false));
      BuildPairingSettings(web); // MainForm.MultiPc.cs
      BuildPrometheusSettings(web); // MainForm.Integrations.cs
    }

    private void SetAllowRemoteConnections(bool allow) {
      if (allow == server.AllowRemoteConnections)
        return;
      if (allow && !ModernMessage.Confirm(this, Tr("Allow connections from other devices"),
        Tr("Other devices on your network will be able to read your sensors using a " +
        "link that contains an access token (Settings › Integrations › Web server › Port and " +
        "connection link). Listening on the network requires running as administrator.") + "\n\n" +
        Tr("The connection is plain HTTP, not encrypted: anyone who can watch your network traffic can read " +
        "the readings and the pairing code. Use it only on a network you trust. The phone's offline mode " +
        "needs a secure connection and does not work over it."),
        Tr("Allow")))
        return;
      server.AllowRemoteConnections = allow;
      if (runWebServer.Value && !server.IsListening) {
        string? error = server.LastError;
        runWebServer.Value = false;
        if (error != null)
          ModernMessage.Show(this, Tr("Web server"), TrF("The web server could not be restarted: {0}", error),
            Tr("Not started"), Severity.Warm);
      }
    }

    // ---- Updates --------------------------------------------------------------------

    private void ResetUpdateSettings() {
      updateChecker.AutomaticChecks = true;
      SetAutoInstall(false);
    }

    // ---- About ----------------------------------------------------------------------

    private void BuildAboutSettings(SettingsPanel page) {
      SettingsSection about = page.AddSection("OHM Bench");
      about.AddButton("Version", TrF("{0}. Free and open source under the Mozilla Public " +
        "License 2.0.", Application.ProductVersion), "About", () => aboutMenuItem_Click(this, EventArgs.Empty));
      about.AddButton("What is new", "The highlights of this version.", "Show", ShowWhatsNew);
      about.KeywordsForLastRow("release notes changelog");
      about.AddButton("Welcome", "The first-start tour again: access, start-up and the basics.", "Show", ShowWelcome);
      about.KeywordsForLastRow("tour introduction onboarding");

      SettingsSection diagnostics = page.AddSection("Diagnostics",
        "For a question or a problem. Nothing is sent anywhere by these; you choose where it goes.");
      diagnostics.AddButton("Export for AI",
        "Saves every sensor with automatic findings, ready to paste into an AI assistant (Ctrl+E).",
        "Export", () => exportDiagnosticsMenuItem_Click(this, EventArgs.Empty), ButtonKind.Primary);
      diagnostics.KeywordsForLastRow("diagnostics chatgpt claude");
      diagnostics.AddButton("Report a problem",
        "Exports the diagnostics and opens a new bug report on GitHub. Nothing is sent until you submit it.",
        "Report", ReportProblem);
      diagnostics.KeywordsForLastRow("bug issue github crash");
      diagnostics.AddButton("Technical report", "A detailed text report of all detected hardware.",
        "Save", () => saveReportMenuItem_Click(this, EventArgs.Empty));
      BuildReportSettings(page); // MainForm.Reports.cs
    }

    // ---- restart ----------------------------------------------------------------------

    private void UpdateRestartNotice() {
      if (settingsPage == null || startupTheme < 0)
        return;
      settingsPage.SetRestartNotice(ThemeRestartPending() // MainForm.OverviewLayout.cs
        ? Tr("The new theme applies after a restart. Sensors, logging and fan control pick up where they were.")
        : LanguageRestartPending() // MainForm.Language.cs
        ? Tr("The new language applies after a restart. Sensors, logging and fan control pick up where they were.")
        : null);
    }

    /// <summary>
    /// Starts a copy with the same rights and closes this one; the new copy
    /// waits for this process to exit before claiming the single-instance lock.
    /// </summary>
    private void RestartApplication() {
      if (StartNewInstance(false))
        Close();
    }

    /// <summary>
    /// Starts this version again after this process exits, elevated or with
    /// the same rights. False when it could not be started (or the
    /// administrator prompt was declined).
    /// </summary>
    private bool StartNewInstance(bool elevated) {
      string? executable = Environment.ProcessPath;
      if (executable == null)
        return false;
      string arguments = "--wait-for-pid " +
        Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
      // Development runs go through the dotnet host.
      if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet",
        StringComparison.OrdinalIgnoreCase))
        arguments = "\"" + Path.Combine(AppContext.BaseDirectory, typeof(MainForm).Assembly.GetName().Name + ".dll") + "\" " + arguments;
      try {
        ProcessStartInfo start = new ProcessStartInfo(executable, arguments) {
          WorkingDirectory = Path.GetDirectoryName(executable) ?? ""
        };
        if (elevated) {
          start.UseShellExecute = true;
          start.Verb = "runas";
        } else {
          // Started directly, so it keeps this process's rights.
          start.UseShellExecute = false;
        }
        Process.Start(start);
      } catch (Win32Exception) {
        // The administrator prompt was declined.
        return false;
      } catch (Exception ex) when (ex is InvalidOperationException || ex is IOException) {
        ModernMessage.Show(this, Tr("Restart"), TrF("OHM Bench could not be started again: {0}", ex.Message),
          Tr("Not restarted"), Severity.Warm);
        return false;
      }
      // The new copy already runs this version's file; an update installed
      // on the way out would make it count as the update's first start.
      restartingAsAdministrator = true;
      return true;
    }

    /// <summary>Starts an elevated copy and closes this one.</summary>
    private void RestartAsAdministrator() {
      if (StartNewInstance(true))
        Close();
    }

    private void OpenFolder(string path) {
      string? problem = null;
      try {
        Directory.CreateDirectory(path);
        if (!ShellLauncher.OpenFolder(path))
          problem = path;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
        ex is ArgumentException || ex is NotSupportedException) {
        problem = ex.Message;
      }
      if (problem != null)
        ModernMessage.Show(this, Tr("Folder not opened"), TrF("The folder could not be opened: {0}",
          problem), Tr("Failed"), Severity.Hot);
    }
  }
}
