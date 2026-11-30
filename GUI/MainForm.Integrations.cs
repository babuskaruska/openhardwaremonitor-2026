/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Integrations;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Settings and sensor menu entries for the integrations: Prometheus
  /// metrics on the web server, MQTT with Home Assistant discovery, and the
  /// RivaTuner in-game overlay. The work itself lives in
  /// <see cref="IntegrationService"/>; MainForm only forwards the sensor
  /// update (PollOnSensorThread).
  /// </summary>
  partial class MainForm {

    private IntegrationService? integrations;

    /// <summary>Called from InitializePages, before the settings page is built.</summary>
    private void InitializeIntegrations() {
      integrations = new IntegrationService(computer, settings, poller.Sync,
        () => unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit);
      logger.SetSelection(IntegrationDefaults.ParseIdentifiers(
        settings.GetValue(LoggedSensorsSetting, "")), false);
      InitializePhoneNotifications(); // MainForm.PhoneNotifications.cs
    }

    // ---- CSV log: which sensors (a row in the logging section) -------------------

    private const string LoggedSensorsSetting = "logSensors.sensors";

    private void BuildLoggingSelection(SettingsSection logging) {
      logging.AddButton("Logged sensors", null, "Log all", () => SetLoggedSensors(null),
        visible: () => !logger.LogsAllSensors,
        describe: () => (logger.LogsAllSensors ? Tr("Every sensor.")
          : ChosenSensors(logger.SelectedCount)) +
          " " + Tr("Right-click a sensor under Sensors and choose “Log to file” to change. " +
          "Each day gets its own file; the header names each sensor with its unit."));
    }

    private void SetLoggedSensors(System.Collections.Generic.List<string>? ids) {
      logger.SetSelection(ids);
      settings.SetValue(LoggedSensorsSetting, ids == null ? "" : IntegrationDefaults.FormatIdentifiers(ids));
      settingsPage?.RefreshValues();
    }

    private void ToggleLogged(ISensor sensor) {
      System.Collections.Generic.List<string> ids;
      if (logger.LogsAllSensors) {
        ids = new System.Collections.Generic.List<string>();
        foreach (SensorSample sample in SensorSamples.Collect(computer.Hardware))
          ids.Add(sample.SensorId);
      } else {
        ids = IntegrationDefaults.ParseIdentifiers(settings.GetValue(LoggedSensorsSetting, ""));
      }
      string id = sensor.Identifier.ToString();
      if (!ids.Remove(id))
        ids.Add(id);
      SetLoggedSensors(ids.Count > 0 ? ids : new System.Collections.Generic.List<string> { "/none" });
    }

    // ---- Prometheus (a row in the web server section) ----------------------------

    private void BuildPrometheusSettings(SettingsSection web) {
      web.AddToggle("Prometheus metrics",
        "Serves every sensor at /metrics for Prometheus and Grafana, with the same access rules as the API.",
        () => server.PrometheusEnabled, value => server.PrometheusEnabled = value);
      web.AddInfo("Metrics address", () => server.GetUrl("localhost", server.ListenerPort, false) + "metrics" +
        (server.IsListening ? "" : "  " + Tr("(start the web server to use it)")));
      web.ShowLastRowWhen(() => server.PrometheusEnabled);
    }

    // ---- MQTT and the overlay ------------------------------------------------------

    private void BuildIntegrationSettings(SettingsPanel page) {
      if (integrations == null)
        return;
      IntegrationService service = integrations;
      IntegrationSettings s = service.Settings;

      SettingsSection mqtt = page.AddSection("MQTT and Home Assistant",
        "Publishes sensors to an MQTT broker. Home Assistant finds them by itself through MQTT discovery.");
      mqtt.AddToggle("Publish to an MQTT broker", null,
        () => service.MqttEnabled, value => {
          if (value && s.MqttHost.Length == 0 && !ChangeMqttBroker())
            return;
          service.MqttEnabled = value;
        });
      mqtt.AddButton("Broker", null, "Change", () => ChangeMqttBroker(),
        describe: () => s.MqttHost.Length == 0 ? Tr("Not set.")
          : s.MqttHost + ":" + s.MqttPort.ToString(CultureInfo.InvariantCulture) +
            (s.MqttTls ? ", TLS" : "") + "  ·  " +
            (s.MqttUsername.Length > 0
              ? (s.HasMqttPassword ? TrF("signed in as {0} with a saved password", s.MqttUsername)
                : TrF("signed in as {0}", s.MqttUsername))
              : Tr("no sign-in")));
      mqtt.AddToggle("Encrypt with TLS",
        "The broker's certificate must be trusted by Windows. The usual TLS port is 8883.",
        () => s.MqttTls, value => {
          bool defaultPort = s.MqttPort == (s.MqttTls ? 8883 : 1883);
          s.MqttTls = value;
          if (defaultPort)
            s.MqttPort = value ? 8883 : 1883;
          service.ApplyMqttSettings();
        });
      mqtt.AddButton("Topics", null, "Change", ChangeMqttTopics,
        describe: () => s.MqttTopicPrefix + "/" + s.MqttNodeId + "/…  ·  " +
          (s.MqttDiscoveryPrefix.Length > 0 ? TrF("discovery under {0}/", s.MqttDiscoveryPrefix) : Tr("discovery off")));
      int[] intervals = IntegrationSettings.MqttIntervals;
      mqtt.AddChoice("Publish every", null, new[] { "5 s", "10 s", "30 s", "1 min" },
        () => Array.IndexOf(intervals, s.MqttIntervalSeconds),
        index => {
          s.MqttIntervalSeconds = intervals[index];
          service.ApplyMqttSettings();
        });
      mqtt.AddToggle("Retain values",
        "The broker keeps the last value of each sensor for clients that connect later.",
        () => s.MqttRetainStates, value => {
          s.MqttRetainStates = value;
          service.ApplyMqttSettings();
        });
      mqtt.AddButton("Sensors", null, "Use defaults", () => service.UseDefaultMqttSensors(),
        visible: () => !service.MqttUsesDefaults, describe: () => DescribeSelection(service.MqttUsesDefaults, service.MqttSensorCount,
          Tr("Processor and graphics temperatures, load and power, fans, memory and drives"),
          Tr("Publish to MQTT")));
      mqtt.AddButton("Test connection", null, "Test", service.TestMqttConnection,
        describe: () => service.MqttTestResult ?? Tr("Connects once with these settings and reports the result."));
      mqtt.AddInfo("Status", () => service.MqttStatus);

      SettingsSection overlay = page.AddSection("In-game overlay",
        "Shows chosen sensors on top of games through RivaTuner Statistics Server (RTSS), which must be running.");
      overlay.AddToggle("Show sensors in games",
        "OHM Bench only hands RTSS the text; RTSS draws it. Nothing is injected into games by this program.",
        () => service.RtssEnabled, value => service.RtssEnabled = value);
      overlay.AddChoice("Layout", null, new[] { "A line per device", "One line" },
        () => service.RtssLayout, index => service.RtssLayout = index);
      overlay.AddButton("Sensors", null, "Use defaults", () => service.UseDefaultOverlaySensors(),
        visible: () => !service.OverlayUsesDefaults, describe: () => DescribeSelection(service.OverlayUsesDefaults, service.OverlaySensorCount,
          Tr("Processor and graphics card temperature, load and power"),
          Tr("Show in game")));
      overlay.AddInfo("Status", () => service.RtssStatus);
      overlay.AddButton("Get RivaTuner Statistics Server",
        "Free, from Guru3D. Nothing is downloaded by OHM Bench.",
        "Open website", () => ShellLauncher.OpenUrl("https://www.guru3d.com/download/rtss-rivatuner-statistics-server-download/"));
    }

    private static string DescribeSelection(bool defaults, int count, string defaultSet, string menuItem) {
      string tip = " " + TrF("Right-click a sensor under Sensors and choose “{0}” to change.", menuItem);
      if (defaults)
        return (count >= 0 ? string.Format(CultureInfo.CurrentCulture, TrNFormat(count, "{1} ({0} sensor).", "{1} ({0} sensors)."),
          count, defaultSet) : defaultSet + ".") + tip;
      return (count >= 0 ? ChosenSensors(count) : Tr("Chosen sensors.")) + tip;
    }

    private static string ChosenSensors(int count) {
      return count == 0 ? Tr("No sensors chosen.") : TrN(count, "{0} chosen sensor.", "{0} chosen sensors.");
    }

    /// <summary>Asks for the broker address and sign-in. True when saved.</summary>
    private bool ChangeMqttBroker() {
      if (integrations == null)
        return false;
      IntegrationSettings s = integrations.Settings;
      using (LightingInputDialog dialog = new LightingInputDialog(uiTheme, Tr("MQTT broker"),
        Tr("Host name or address of the broker, for example homeassistant.local. Leave the password empty to keep the saved one; clear the user name to connect without signing in."),
        new[] {
          (Tr("Host"), s.MqttHost),
          (Tr("Port"), s.MqttPort.ToString(CultureInfo.InvariantCulture)),
          (Tr("User name (optional)"), s.MqttUsername),
          (Tr("Password"), "")
        }, Tr("Save"),
        values => values[0].Length == 0 ? Tr("Enter the broker's host name or address.")
          : values[0].IndexOfAny(new[] { ' ', '/', '\\' }) >= 0 ? Tr("Enter only a host name or address, without spaces, slashes or a scheme.")
          : !int.TryParse(values[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) ||
            port < 1 || port > 65535 ? Tr("The port is a number from 1 to 65535.") : null)) {
        dialog.MaskField(3);
        if (dialog.ShowDialog(this) != DialogResult.OK)
          return false;
        string[] values = dialog.Values;
        s.MqttHost = values[0];
        s.MqttPort = int.Parse(values[1], NumberStyles.Integer, CultureInfo.InvariantCulture);
        s.MqttUsername = values[2];
        string password = dialog.RawValue(3);
        if (values[2].Length == 0)
          s.MqttPassword = null;
        else if (password.Length > 0)
          s.MqttPassword = password;
        integrations.ApplyMqttSettings();
        settingsPage?.RefreshValues();
        return true;
      }
    }

    private void ChangeMqttTopics() {
      if (integrations == null)
        return;
      IntegrationSettings s = integrations.Settings;
      using (LightingInputDialog dialog = new LightingInputDialog(uiTheme, Tr("MQTT topics"),
        Tr("Values go to <prefix>/<computer>/<sensor>. Home Assistant reads its discovery prefix, normally homeassistant; leave it empty to turn discovery off."),
        new[] {
          (Tr("Topic prefix"), s.MqttTopicPrefix),
          (Tr("Computer ID"), s.MqttNodeId),
          (Tr("Discovery prefix"), s.MqttDiscoveryPrefix)
        }, Tr("Save"),
        values => values[0].IndexOfAny(new[] { '+', '#' }) >= 0 || values[2].IndexOfAny(new[] { '+', '#' }) >= 0
          ? Tr("Topics cannot contain + or #.") : null)) {
        if (dialog.ShowDialog(this) != DialogResult.OK)
          return;
        string[] values = dialog.Values;
        s.MqttTopicPrefix = values[0];
        s.MqttNodeId = values[1];
        s.MqttDiscoveryPrefix = values[2];
        integrations.ApplyMqttSettings();
        settingsPage?.RefreshValues();
      }
    }

    // ---- sensor context menu -------------------------------------------------------

    /// <summary>Adds "Publish to MQTT" and "Show in game" to a sensor's menu.</summary>
    private void AddIntegrationMenuItems(ContextMenuStrip menu, ISensor sensor) {
      if (integrations == null)
        return;
      IntegrationService service = integrations;
      ToolStripMenuItem mqtt = new ToolStripMenuItem(Tr("Publish to MQTT")) {
        Checked = service.IsPublished(sensor)
      };
      mqtt.Click += delegate { service.SetPublished(sensor, !mqtt.Checked); };
      menu.Items.Add(mqtt);
      ToolStripMenuItem overlay = new ToolStripMenuItem(Tr("Show in game")) {
        Checked = service.IsInOverlay(sensor)
      };
      overlay.Click += delegate { service.SetInOverlay(sensor, !overlay.Checked); };
      menu.Items.Add(overlay);
      ToolStripMenuItem log = new ToolStripMenuItem(Tr("Log to file")) {
        Checked = logger.IsLogged(sensor)
      };
      log.Click += delegate { ToggleLogged(sensor); };
      menu.Items.Add(log);
    }
  }
}
