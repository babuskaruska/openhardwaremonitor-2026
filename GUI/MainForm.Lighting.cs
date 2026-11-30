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
using OpenHardwareMonitor.Hardware.Lighting;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The Lighting page and its settings. Everything else lives in
  /// <see cref="LightingService"/>, which also stops the effects on exit by
  /// itself, so the rest of MainForm only forwards the sensor update
  /// (PollOnSensorThread) and the UI refresh (RefreshAfterPoll).
  /// </summary>
  partial class MainForm {

    private LightingService? lighting;
    private LightingPanel? lightingPage;

    /// <summary>Called from InitializePages, before the settings page is built.</summary>
    private void InitializeLighting() {
      lighting = new LightingService(computer, settings, poller.Sync);
      lightingPage = new LightingPanel(lighting) {
        Dock = DockStyle.Fill,
        Theme = uiTheme,
        Visible = false,
        Fahrenheit = () => unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit
      };
    }

    private void BuildLightingSettings(SettingsPanel page) {
      if (lighting == null)
        return;
      LightingService service = lighting;
      SettingsSection section = page.AddSection("Lighting control",
        "RGB lighting of motherboards, memory, graphics cards, fans and peripherals through OpenRGB.");
      section.AddToggle("Control lighting",
        "When off, nothing is ever sent to a lighting device. Your effects and profiles are kept.",
        () => service.ControlEnabled, value => {
          service.ControlEnabled = value;
          lightingPage?.RefreshState();
        });
      section.AddToggle("Use OpenRGB",
        "Controls every device OpenRGB supports through its SDK server. OpenRGB must be running with the server started.",
        () => service.OpenRgbEnabled, value => service.OpenRgbEnabled = value);
      section.AddButton("OpenRGB address", null, "Change", ChangeOpenRgbAddress,
        describe: () => service.OpenRgbHost + ":" + service.OpenRgbPort.ToString(CultureInfo.InvariantCulture) +
          (service.OpenRgb?.ProtocolVersion is int version
            ? "  ·  " + TrF("connected, protocol {0}", version.ToString(CultureInfo.InvariantCulture)) : ""));
      LightingReleaseMode[] modes = { LightingReleaseMode.LeaveAsIs, LightingReleaseMode.TurnOff, LightingReleaseMode.Restore };
      section.AddChoice("When lighting control ends",
        "Applies when you turn control off and when OHM Bench exits. " +
        "“Hand back” returns each device to the effect it ran before.",
        new[] { "Keep colours", "Turn off", "Hand back" },
        () => Array.IndexOf(modes, service.ReleaseMode),
        index => service.ReleaseMode = modes[index]);
      section.AddButton("Windows Dynamic Lighting",
        "Keyboards, mice and other devices with Dynamic Lighting are set up in Windows Settings.",
        "Open", () => ShellLauncher.OpenWindowsSettings("ms-settings:personalization-lighting"));
      section.AddButton("Get OpenRGB", "openrgb.org: free and open source. Nothing is downloaded by OHM Bench.",
        "Open website", () => ShellLauncher.OpenUrl("https://openrgb.org"));
    }

    private void ChangeOpenRgbAddress() {
      if (lighting == null)
        return;
      using (LightingInputDialog dialog = new LightingInputDialog(uiTheme, Tr("OpenRGB address"),
        Tr("Where OpenRGB's SDK server listens. The default is this PC (127.0.0.1), port 6742."),
        new[] {
          (Tr("Host"), lighting.OpenRgbHost),
          (Tr("Port"), lighting.OpenRgbPort.ToString(CultureInfo.InvariantCulture))
        }, Tr("Save"),
        values => values[0].Length == 0 ? Tr("Enter a host name or address.")
          : !int.TryParse(values[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) ||
            port < 1 || port > 65535 ? Tr("The port is a number from 1 to 65535.") : null)) {
        if (dialog.ShowDialog(this) != DialogResult.OK)
          return;
        lighting.SetOpenRgbAddress(dialog.Values[0],
          int.Parse(dialog.Values[1], NumberStyles.Integer, CultureInfo.InvariantCulture));
        settingsPage?.RefreshValues();
      }
    }
  }
}
