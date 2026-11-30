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
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Widgets {

  /// <summary>
  /// One widget's settings. Every change shows on the desktop at once, so
  /// there is nothing to confirm: Done closes the sheet.
  /// </summary>
  internal sealed class WidgetEditorDialog : ModernDialog {

    private static readonly int[] Opacities = { 100, 90, 80, 70, 60, 40 };

    private readonly WidgetManager manager;
    private readonly WidgetConfig config;
    private readonly IComputer computer;

    public WidgetEditorDialog(Theme theme, WidgetManager manager, WidgetConfig config, IComputer computer, string title)
      : base(theme, title, Tr("Changes show on the desktop right away.")) {
      this.manager = manager;
      this.config = config;
      this.computer = computer;
      ClientSize = new Size(Px(620), Px(600));
      MinimumSize = new Size(Px(480), Px(360));

      SettingsPanel sheet = new SettingsPanel { Theme = theme, ShowHeader = false };

      SettingsSection look = sheet.AddSection("Look");
      look.AddChoice("Size", "Compact shows the headline and two readings, Large everything.",
        new[] { "Compact", "Normal", "Large" }, () => (int)config.Size, index => Change(() => config.Size = (WidgetSize)index));
      look.AddChoice("Theme", "Auto follows the theme of OHM Bench.", new[] { "Auto", "Dark", "Light" },
        () => (int)config.Theme, index => Change(() => config.Theme = (WidgetTheme)index));
      look.AddToggle("No background", "Only the readings, with a soft edge that keeps them readable on the wallpaper.",
        () => config.Transparent, value => Change(() => config.Transparent = value));
      int[] opacities = WithCurrent(Opacities, config.Opacity);
      look.AddChoice("Opacity", null,
        Array.ConvertAll(opacities, o => o.ToString(CultureInfo.CurrentCulture) + " %"),
        () => Array.IndexOf(opacities, config.Opacity), index => Change(() => config.Opacity = opacities[index]));

      SettingsSection place = sheet.AddSection("Place");
      place.AddToggle("On top of windows", "Off: the widget stays on the desktop, under every window, and comes " +
        "forward when you show the desktop.", () => config.Layer == WidgetLayer.OnTop,
        value => Change(() => config.Layer = value ? WidgetLayer.OnTop : WidgetLayer.Desktop));
      place.AddToggle("Lock position", "The widget cannot be dragged; it still has its right-click menu.",
        () => config.Locked, value => Change(() => config.Locked = value));

      if (config.Kind == WidgetKind.Custom)
        BuildSensors(sheet);
      else
        BuildDevice(sheet);

      SetContent(sheet);
      AddButton(Tr("Done"), ButtonKind.Primary, Close);
      AddButton(Tr("Remove widget"), ButtonKind.Subtle, () => {
        manager.Remove(config);
        Close();
      });
    }

    private void Change(Action change) {
      change();
      manager.Apply(config);
    }

    private static int[] WithCurrent(int[] usual, int current) {
      if (Array.IndexOf(usual, current) >= 0)
        return usual;
      List<int> all = new List<int>(usual) { current };
      all.Sort((a, b) => b.CompareTo(a));
      return all.ToArray();
    }

    private void BuildDevice(SettingsPanel sheet) {
      List<IHardware> candidates = new List<IHardware>();
      foreach (IHardware hardware in computer.Hardware)
        if (WidgetFeed.Fits(config.Kind, hardware))
          candidates.Add(hardware);
      SettingsSection shows = sheet.AddSection("Shows");
      if (candidates.Count <= 1) {
        shows.AddInfo("Device", () => candidates.Count == 1 ? candidates[0].Name : Tr("None found yet."));
        return;
      }
      shows.AddButton("Device", null, "Change…", () => {
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem(Tr("Automatic"), null, delegate { Change(() => config.Hardware = null); }) {
          Checked = config.Hardware == null
        });
        foreach (IHardware hardware in candidates) {
          string id = hardware.Identifier.ToString();
          menu.Items.Add(new ToolStripMenuItem(hardware.Name, null, delegate { Change(() => config.Hardware = id); }) {
            Checked = config.Hardware == id
          });
        }
        menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
        menu.Show(Cursor.Position);
      }, describe: () => {
        if (config.Hardware != null)
          foreach (IHardware hardware in candidates)
            if (hardware.Identifier.ToString() == config.Hardware)
              return hardware.Name;
        IHardware? automatic = WidgetFeed.DefaultHardware(config.Kind, candidates);
        return automatic != null ? TrF("Automatic: {0}", automatic.Name) : Tr("Automatic");
      });
    }

    private void BuildSensors(SettingsPanel sheet) {
      SettingsSection shows = sheet.AddSection("Sensors",
        "To add one, right-click it on the Sensors page and choose “Show in widget”.");
      shows.AddToggle("Device names", "A caption above each device's sensors.", () => config.HardwareNames,
        value => Change(() => config.HardwareNames = value));
      for (int i = 0; i < WidgetConfig.MaxSensors; i++) {
        int slot = i;
        shows.AddButton("Sensor", null, "Remove", () => {
          if (slot < config.Sensors.Count) {
            config.Sensors.RemoveAt(slot);
            manager.Apply(config);
            sheet.RefreshValues();
          }
        }, ButtonKind.Subtle, describe: () => slot < config.Sensors.Count ? Describe(config.Sensors[slot]).Device : "");
        shows.TitleForLastRow(() => slot < config.Sensors.Count ? Describe(config.Sensors[slot]).Name : Tr("Sensor"));
        shows.ShowLastRowWhen(() => slot < config.Sensors.Count);
      }
    }

    /// <summary>A sensor's name and device, or a note when it is not there now (a device unplugged).</summary>
    private (string Name, string Device) Describe(string id) {
      foreach (IHardware hardware in computer.Hardware) {
        (string, string)? found = Find(hardware, id, hardware.Name);
        if (found.HasValue)
          return found.Value;
      }
      return (id, Tr("Not available now"));
    }

    private static (string, string)? Find(IHardware hardware, string id, string device) {
      foreach (ISensor sensor in hardware.Sensors)
        if (sensor.Identifier.ToString() == id)
          return (sensor.Name, device + "  ·  " + SensorTypeInfo.Title(sensor.SensorType, false));
      foreach (IHardware sub in hardware.SubHardware) {
        (string, string)? found = Find(sub, id, device);
        if (found.HasValue)
          return found;
      }
      return null;
    }
  }
}
