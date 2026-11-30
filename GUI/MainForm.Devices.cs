/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The switches for the hardware groups ported from LibreHardwareMonitor:
  /// network adapters, batteries and USB coolers and power supplies.
  /// </summary>
  public partial class MainForm {

    private UserOption readNetworkSensors;
    private UserOption readBatterySensors;
    private UserOption readControllerSensors;

    private void InitializeDeviceOptions() {
      ToolStripMenuItem networkMenuItem = new ToolStripMenuItem(Tr("Network"));
      ToolStripMenuItem batteryMenuItem = new ToolStripMenuItem(Tr("Battery"));
      ToolStripMenuItem controllerMenuItem =
        new ToolStripMenuItem(Tr("USB Coolers and Power Supplies"));
      menuItem5.DropDownItems.AddRange(new ToolStripItem[] {
        networkMenuItem, batteryMenuItem, controllerMenuItem });

      readNetworkSensors = new UserOption("networkMenuItem", true,
        networkMenuItem, settings);
      readNetworkSensors.Changed += delegate(object sender, EventArgs e) {
        poller.RunLocked(() => computer.NetworkEnabled = readNetworkSensors.Value);
      };

      readBatterySensors = new UserOption("batteryMenuItem", true,
        batteryMenuItem, settings);
      readBatterySensors.Changed += delegate(object sender, EventArgs e) {
        poller.RunLocked(() => computer.BatteryEnabled = readBatterySensors.Value);
      };

      readControllerSensors = new UserOption("controllerMenuItem", true,
        controllerMenuItem, settings);
      readControllerSensors.Changed += delegate(object sender, EventArgs e) {
        poller.RunLocked(() => computer.ControllerEnabled = readControllerSensors.Value);
      };
    }

    private void BuildDeviceSensorSettings(SettingsSection sensors) {
      sensors.AddToggle("Network", "Upload and download speed of each adapter.",
        () => readNetworkSensors.Value, value => readNetworkSensors.Value = value);
      sensors.AddToggle("Battery", "Charge, wear and discharge rate on laptops.",
        () => readBatterySensors.Value, value => readBatterySensors.Value = value);
      sensors.AddToggle("USB coolers and power supplies",
        "Read-only sensors of Corsair, NZXT, Aqua Computer, MSI and similar USB devices.",
        () => readControllerSensors.Value, value => readControllerSensors.Value = value);
    }
  }
}
