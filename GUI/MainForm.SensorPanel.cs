/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Drawing;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.GUI.Panels;
using OpenHardwareMonitor.Hardware.Panels;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The sensor panel for a small second screen (GUI/Panels): created with
  /// the window, ticked after each sensor update, and set up in Settings ›
  /// Widgets and sensor panel, "Sensor panel", or shown from the ⋯ menu.
  /// </summary>
  partial class MainForm {

    private SensorPanelService? sensorPanel;

    private void InitializeSensorPanel() {
      sensorPanel = new SensorPanelService(computer, settings, unitManager, () => uiTheme,
        () => poller.IntervalMilliseconds, action => poller.RunLocked(action));
      FormClosed += delegate {
        sensorPanel?.Dispose();
        sensorPanel = null;
      };
      sensorPanel.StateChanged += delegate {
        if (settingsPage != null && settingsPage.Visible)
          settingsPage.RefreshValues();
      };
      sensorPanel.StartIfConfigured();
    }

    /// <summary>After each sensor update (MainForm.Modern.cs), on the UI thread under the hardware lock.</summary>
    private void RefreshSensorPanel() {
      sensorPanel?.Tick();
    }

    private void BuildSensorPanelSettings(SettingsPanel page) {
      SensorPanelService? service = sensorPanel;
      if (service == null)
        return;
      SettingsSection section = page.AddSection("Sensor panel",
        "A full-screen panel of readings for a small second screen, such as a 7\" or a 1920 × 480 USB display. " +
        "It never takes the focus from a game.");
      section.AddToggle("Show the sensor panel", "Opens the panel on its screen now.",
        () => service.IsOpen, SetSensorPanelOpen);
      section.KeywordsForLastRow("second screen display aida sensorpanel usb monitor");
      section.AddInfo("Panel", () => service.DescribePanel());
      section.AddButton("Choose the panel", "Four ready-made panels, or one you made in the designer.", "Choose…",
        () => ShowPanelMenu(service));
      section.AddInfo("Screen", () => service.DescribeScreen());
      section.AddButton("Choose the screen", "The monitor the panel fills, or a window to try it out.", "Choose…",
        () => ShowScreenMenu(service));
      section.AddToggle("Open the panel with OHM Bench", "When OHM Bench starts, the panel opens on its screen " +
        "(if that screen is connected).", () => service.AutoStart, value => service.AutoStart = value);
      section.KeywordsForLastRow("autostart start");
      section.AddToggle("Keep the panel above other windows", "Nothing dragged onto the panel's screen covers it.",
        () => service.TopMost, value => service.TopMost = value);
      section.AddButton("Panel designer", "Make your own panel: drag readings, gauges, graphs, images and clocks " +
        "onto a canvas, with live values.", "Open designer", () => service.OpenDesigner(this));
      section.KeywordsForLastRow("editor layout widgets import export ohmpanel");
    }

    /// <summary>Settings › Sensor panel and the ⋯ menu: opens the panel on its screen, or closes it.</summary>
    private void SetSensorPanelOpen(bool value) {
      SensorPanelService? service = sensorPanel;
      if (service == null)
        return;
      if (!value) {
        service.Close();
        return;
      }
      service.Open(true);
      if (service.Problem != null)
        ModernMessage.Show(this, Tr("Sensor panel"), service.Problem, Tr("Note"), Severity.Warm);
    }

    private void ShowPanelMenu(SensorPanelService service) {
      ContextMenuStrip menu = new ContextMenuStrip();
      bool mine = false;
      foreach (PanelEntry entry in service.Store.List()) {
        if (!entry.ReadyMade && !mine) {
          menu.Items.Add(new ToolStripSeparator());
          mine = true;
        }
        string key = entry.Key;
        menu.Items.Add(new ToolStripMenuItem(entry.Name + "   " + entry.Width + " × " + entry.Height +
          (entry.ReadyMade ? "   " + Tr("ready-made") : ""), null, delegate {
            service.PanelKey = key;
            settingsPage?.RefreshValues();
          }) { Checked = key == service.PanelKey });
      }
      menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
      menu.Show(Cursor.Position);
    }

    private void ShowScreenMenu(SensorPanelService service) {
      ContextMenuStrip menu = new ContextMenuStrip();
      foreach (Screen screen in Screen.AllScreens) {
        string name = screen.DeviceName;
        menu.Items.Add(new ToolStripMenuItem(SensorPanelService.Describe(screen), null, delegate {
          service.ScreenName = name;
          settingsPage?.RefreshValues();
        }) { Checked = string.Equals(name, service.ScreenName, StringComparison.OrdinalIgnoreCase) });
      }
      menu.Items.Add(new ToolStripSeparator());
      menu.Items.Add(new ToolStripMenuItem(Tr("In a window (to try it out)"), null, delegate {
        service.ScreenName = SensorPanelService.WindowScreen;
        settingsPage?.RefreshValues();
      }) { Checked = service.ScreenName == SensorPanelService.WindowScreen });
      menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
      menu.Show(Cursor.Position);
    }
  }
}
