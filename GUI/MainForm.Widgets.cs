/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.GUI.Widgets;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Energy;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Desktop widgets (v1.3): the manager, its place in the tray menu and the
  /// Sensors page menu, and the "Desktop widgets" settings category. The
  /// widgets replace the desktop gadget of earlier versions; its sensors and
  /// place become a Sensors widget on the first start (WidgetStore).
  /// </summary>
  partial class MainForm {

    private WidgetManager? widgets;

    // What the PC power widget shows about prices: the report is read once a minute.
    private string? widgetCurrency;
    private double? widgetCostToday;
    private DateTime widgetEnergyUtc = DateTime.MinValue;

    /// <summary>Called from the constructor on Windows, where the gadget was made before.</summary>
    private void InitializeWidgets() {
      WidgetManager manager = new WidgetManager(computer, settings, unitManager);
      widgets = manager;
      manager.Energy = WidgetEnergyNow;
      // Through the saved switch, so the classic menu and Settings agree.
      manager.VisibleRequested += value => showGadget.Value = value;
      manager.OpenMainWindowRequested += delegate { BringWindowForward(); };
      manager.OpenSettingsRequested += config => {
        ShowSettings(SettingsCategories.Widgets, config == null ? null : "Your widgets");
      };
      manager.LockedFromWidget += delegate {
        systemTray.ShowNotification(Tr("Widgets are locked"),
          TrF("Clicks now go through the desktop widgets. Unlock them with {0} or from the icon next to the clock.",
            WidgetManager.HotkeyText), ToolTipIcon.Info, null);
      };
      manager.Changed += delegate {
        if (settingsPage != null && settingsPage.Visible)
          settingsPage.RefreshValues();
      };
      systemTray.AddMenuItem(manager.CreateTrayMenu());
      FormClosed += delegate {
        manager.Dispose();
      };
    }

    private WidgetEnergy WidgetEnergyNow() {
      EnergyService? service = energy;
      if (service == null || !service.Enabled)
        return default;
      DateTime now = DateTime.UtcNow;
      if (EnergyLoaded && (now - widgetEnergyUtc).Duration() > TimeSpan.FromMinutes(1)) {
        widgetEnergyUtc = now;
        try {
          EnergyReport report = service.Report();
          widgetCurrency = report.PriceMode == PriceMode.None ? null : report.CurrencySymbol;
          widgetCostToday = report.Today?.Cost;
        } catch (Exception ex) {
          NonFatalErrors.Report("Desktop widgets", ex);
        }
      }
      return new WidgetEnergy(service.Current?.CostPerHour, widgetCostToday, widgetCurrency);
    }

    /// <summary>"Show in widget" in the Sensors page menu.</summary>
    private void AddWidgetMenuItems(ContextMenuStrip menu, ISensor sensor) {
      WidgetManager? manager = widgets;
      if (manager == null)
        return;
      List<WidgetConfig> custom = new List<WidgetConfig>(manager.CustomWidgets);
      if (custom.Count <= 1) {
        WidgetConfig? only = custom.Count == 1 ? custom[0] : null;
        ToolStripMenuItem item = new ToolStripMenuItem(Tr("Show in widget")) {
          Checked = only != null && WidgetManager.Contains(only, sensor) && manager.Visible,
          Enabled = only != null || manager.CanAdd
        };
        item.Click += delegate { manager.ToggleSensor(only, sensor); };
        menu.Items.Add(item);
        return;
      }
      ToolStripMenuItem parent = new ToolStripMenuItem(Tr("Show in widget"));
      int number = 0;
      foreach (WidgetConfig config in custom) {
        number++;
        WidgetConfig target = config;
        parent.DropDownItems.Add(new ToolStripMenuItem(TrF("Sensors widget {0}", number.ToString(CultureInfo.CurrentCulture)), null,
          delegate { manager.ToggleSensor(target, sensor); }) { Checked = WidgetManager.Contains(config, sensor) });
      }
      parent.DropDownItems.Add(new ToolStripSeparator());
      parent.DropDownItems.Add(new ToolStripMenuItem(Tr("New Sensors widget"), null,
        delegate { manager.ToggleSensor(null, sensor); }) { Enabled = manager.CanAdd });
      menu.Items.Add(parent);
    }

    // ---- settings -----------------------------------------------------------------

    private void BuildWidgetSettings(SettingsPanel page) {
      WidgetManager? manager = widgets;
      if (manager == null) {
        page.AddSection("Desktop widgets", "Desktop widgets need Windows.");
        return;
      }

      SettingsSection main = page.AddSection("Desktop widgets",
        "Small cards with live readings that sit on the desktop. Drag one anywhere: it snaps to the edges of the " +
        "screen and to the other widgets (hold Alt to place it freely). Right-click a widget for its size, theme " +
        "and opacity. They read the sensors OHM Bench reads anyway and redraw only when a reading changes.");
      main.AddToggle("Show desktop widgets", "Every widget below, on the desktop.",
        () => showGadget.Value, value => {
          showGadget.Value = value;
          if (value && manager.Widgets.Count == 0)
            manager.Add(WidgetKind.Cpu);
        });
      main.KeywordsForLastRow("gadget widget desktop");
      main.AddToggle("Click-through",
        TrF("The mouse goes through the widgets to what is under them, so they can never be in the way. Unlock them " +
        "with {0} or from the icon next to the clock.", WidgetManager.HotkeyText),
        () => manager.ClickThrough, value => manager.ClickThrough = value);
      main.KeywordsForLastRow("lock unlock transparent mouse");
      main.AddToggle("Snap to edges and other widgets", "While dragging, a widget lines up with the screen edges " +
        "and with the other widgets, with a small gap.",
        () => manager.Snap, value => manager.Snap = value);
      main.AddToggle("Hide during full-screen games",
        "Widgets on a monitor where a game, video or presentation runs full screen step aside until it ends.",
        () => manager.HideFullScreen, value => manager.HideFullScreen = value);
      main.KeywordsForLastRow("fullscreen game presentation");

      SettingsSection list = page.AddSection("Your widgets",
        TrF("Up to {0} widgets. Each one remembers " +
        "its place for every monitor setup, so docking and undocking a laptop puts them back.",
          WidgetStore.MaxWidgets.ToString(CultureInfo.CurrentCulture)));
      for (int i = 0; i < WidgetStore.MaxWidgets; i++) {
        int slot = i;
        list.AddButton("Widget", null, "Edit", () => EditWidget(slot), ButtonKind.Secondary,
          describe: () => slot < manager.Widgets.Count ? manager.Widgets[slot].Summary() : "");
        list.TitleForLastRow(() => slot < manager.Widgets.Count ? WidgetTitle(manager.Widgets[slot]) : Tr("Widget"));
        list.ShowLastRowWhen(() => slot < manager.Widgets.Count);
      }
      list.AddButton("Add a widget",
        "Processor, graphics, memory, drive, network, PC power and cost, or any sensors you pick.", "Add…",
        () => ShowAddWidgetMenu(manager), ButtonKind.Primary, visible: () => manager.CanAdd);
      list.KeywordsForLastRow("new cpu gpu memory disk network power cost sensors");
    }

    private string WidgetTitle(WidgetConfig config) {
      string name = WidgetConfig.KindName(config.Kind);
      if (config.Kind != WidgetKind.Custom && config.Hardware != null) {
        foreach (IHardware hardware in computer.Hardware)
          if (hardware.Identifier.ToString() == config.Hardware)
            return name + "  ·  " + hardware.Name;
      }
      return name;
    }

    private void ShowAddWidgetMenu(WidgetManager manager) {
      ContextMenuStrip menu = new ContextMenuStrip();
      foreach (WidgetKind kind in (WidgetKind[])Enum.GetValues(typeof(WidgetKind))) {
        WidgetKind chosen = kind;
        menu.Items.Add(new ToolStripMenuItem(WidgetConfig.KindName(kind), null, delegate {
          if (!manager.CanAdd)
            return;
          if (!showGadget.Value)
            showGadget.Value = true;
          manager.Add(chosen);
          settingsPage?.RefreshValues();
        }));
      }
      menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
      menu.Show(Cursor.Position);
    }

    private void EditWidget(int slot) {
      WidgetManager? manager = widgets;
      if (manager == null || slot >= manager.Widgets.Count)
        return;
      WidgetConfig config = manager.Widgets[slot];
      using (WidgetEditorDialog dialog = new WidgetEditorDialog(uiTheme, manager, config, computer, WidgetTitle(config)))
        dialog.ShowDialog(this);
      settingsPage?.RefreshValues();
    }

    private void ResetWidgetSettings() {
      showGadget.Value = false;
      if (widgets != null) {
        widgets.ClickThrough = false;
        widgets.Snap = true;
        widgets.HideFullScreen = true;
      }
    }
  }
}
