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
using OpenHardwareMonitor.Hardware.FanSafety;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Fan detection and calibration, the inline curve editor and fan profiles:
  /// the rest of the Fans page's host, and the tray's profile menu.
  ///
  /// Detection is advanced by <see cref="FanCurveController.Update"/>, which
  /// PollOnSensorThread already calls, and stopped by
  /// <see cref="FanCurveController.Release"/>, which every exit path already
  /// calls - so nothing else in MainForm needs to know about it.
  /// </summary>
  partial class MainForm {

    private FanControlService? fanService;

    private FanControlService FanService {
      get {
        return fanService ??= new FanControlService(this, computer, settings, fanCurves, poller);
      }
    }

    /// <summary>Called from InitializePages, once the Fans page exists.</summary>
    private void InitializeFanControl() {
      FanService.StateChanged += delegate {
        if (fansPage != null && fansPage.Visible)
          fansPage.UpdateValues();
      };
      systemTray.AddMenuItem(CreateFanProfileMenu());
      // A curve whose temperature ran away sent its fan to full speed
      // (FanCurveController); raised on the sensor thread.
      fanCurves.Overheated += (sender, e) => BeginInvokeIfAlive(() => systemTray.ShowNotification(
        Tr("Fan at full speed"), TrF("{0} reached {1} °C, so its fan was set to full speed. The fan curve takes over again once it has cooled down.",
          e.SensorName, e.Temperature.ToString("0", CultureInfo.CurrentCulture)),
        ToolTipIcon.Warning, () => ShowPage(2)));
    }

    private void BeginInvokeIfAlive(Action action) {
      try {
        if (!IsDisposed && IsHandleCreated)
          BeginInvoke(action);
      } catch (InvalidOperationException) {
        // Closing.
      }
    }

    /// <summary>
    /// The master switch. Off hands every fan back to the motherboard and
    /// graphics driver at once; on applies the active profile again.
    /// </summary>
    private bool FanControlEnabled {
      get { return FanControlSettings.IsEnabled(settings); }
      set {
        if (value == FanControlEnabled)
          return;
        poller.RunLocked(() => {
          if (!value)
            fanCurves.Release();
          computer.FanControlEnabled = value;
          // Turning it on also ends a pause after a crash or hang, and
          // applies the fixed speeds that waited for it.
          if (value && FanSafetyHold.IsActive)
            FanSafetyHold.Resume(computer);
        });
        ApplicationLog.Info(value ? "Fan control turned on."
          : "Fan control turned off; every fan is on automatic control.");
        if (value && FanService.Profiles.Active is FanProfileKind active)
          FanService.ApplyProfile(active);
        if (fansPage != null && fansPage.Visible)
          fansPage.UpdateValues();
        if (settingsPage != null && settingsPage.Visible)
          settingsPage.RefreshValues();
      }
    }

    bool IFanControlHost.FanControlEnabled {
      get { return FanControlEnabled; }
      set { FanControlEnabled = value; }
    }

    /// <summary>
    /// The consent to drive fans on hardware not yet checked on a real PC
    /// (<see cref="FanControlSettings.IsExperimental"/>). Turning it on asks
    /// first; off hands those fans back to automatic control at once.
    /// </summary>
    private bool ExperimentalFanControl {
      get { return FanControlSettings.ExperimentalAllowed(settings); }
      set {
        if (value == ExperimentalFanControl)
          return;
        if (value && !ModernMessage.Confirm(this, Tr("Experimental fan control"),
          Tr("Fan control on this hardware has not been checked on a real PC yet. A wrong setting could stop " +
            "a fan or leave it at one speed while the temperature rises.") + "\n\n" +
          Tr("Watch the fan speeds after each change. If a fan stops or does not respond, set it to automatic " +
            "or turn this off; closing OHM Bench also hands every fan back to the motherboard."),
          Tr("Turn on"))) {
          if (settingsPage != null && settingsPage.Visible)
            settingsPage.RefreshValues();
          return;
        }
        poller.RunLocked(() => FanControlSettings.SetExperimentalAllowed(settings, value, new IElement[] { computer }));
        ApplicationLog.Info(value ? "Experimental fan control turned on."
          : "Experimental fan control turned off; fans on unverified hardware are on automatic control.");
        if (value && FanControlEnabled && FanService.Profiles.Active is FanProfileKind active)
          FanService.ApplyProfile(active);
        if (fansPage != null && fansPage.Visible)
          fansPage.UpdateValues();
        if (settingsPage != null && settingsPage.Visible)
          settingsPage.RefreshValues();
      }
    }

    bool IFanControlHost.ExperimentalAllowed {
      get { return FanControlSettings.ExperimentalAllowed(settings); }
    }

    bool IFanControlHost.IsExperimental(ISensor control) {
      return FanControlSettings.IsExperimental(control.Control);
    }

    private void BuildFanSettings(SettingsPanel page) {
      SettingsSection fans = page.AddSection("Fan control");
      fans.AddToggle("Let OHM Bench control fans",
        "When off, no fan speed is ever changed: fixed speeds, curves, profiles and " +
        "detection stop, and every fan follows the motherboard and graphics driver. " +
        "Your settings are kept for when you turn it back on.",
        () => FanControlEnabled, value => FanControlEnabled = value);
      fans.KeywordsForLastRow("fan control speed curve");
      fans.AddToggle("Experimental fan control",
        "Also changes fans on hardware where fan control has not been checked on a real PC yet: every " +
        "motherboard chip except the ITE IT8689E, and graphics cards other than NVIDIA. Off until you turn it on; " +
        "until then those fans follow the motherboard and graphics driver.",
        () => ExperimentalFanControl, value => ExperimentalFanControl = value);
      fans.KeywordsForLastRow("experimental unverified chip fan control");
      BuildFanSafetySettings(fans); // MainForm.FanSafety.cs
      fans.AddInfo("Access", () => ((IFanControlHost)this).AccessNote ??
        Tr("Fan speeds can be changed on this PC."));
      fans.AddButton("Fans page", "Fixed speeds, curves, profiles and calibration for each fan (Ctrl+3).", "Open",
        () => {
          int index = System.Array.IndexOf(pages, fansPage);
          if (index >= 0)
            ShowPage(index);
        });
    }

    private ToolStripMenuItem CreateFanProfileMenu() {
      ToolStripMenuItem menu = new ToolStripMenuItem(Tr("Fan profile"));
      ToolStripMenuItem enable = new ToolStripMenuItem(Tr("Fan control"));
      enable.Click += delegate { FanControlEnabled = !FanControlEnabled; };
      menu.DropDownItems.Add(enable);
      menu.DropDownItems.Add(new ToolStripSeparator());
      List<ToolStripMenuItem> items = new List<ToolStripMenuItem>();
      foreach (FanProfileKind kind in FanProfileStore.All) {
        ToolStripMenuItem item = new ToolStripMenuItem(FanProfileStore.DisplayName(kind));
        item.Click += delegate { FanService.ApplyProfile(kind); };
        items.Add(item);
        menu.DropDownItems.Add(item);
      }
      ToolStripMenuItem none = new ToolStripMenuItem(Tr("No controllable fans were found")) {
        Enabled = false,
        Visible = false
      };
      menu.DropDownItems.Add(none);
      menu.DropDownOpening += delegate {
        bool any = poller.RunLocked(() => FanService.GetControls().Count > 0);
        FanProfileKind? active = FanService.Profiles.Active;
        bool enabled = FanControlEnabled;
        enable.Checked = enabled;
        for (int i = 0; i < items.Count; i++) {
          items[i].Checked = enabled && active == FanProfileStore.All[i];
          items[i].Enabled = any && enabled;
        }
        none.Visible = !any;
      };
      return menu;
    }

    FanCurve? IFanControlHost.GetCurve(ISensor control) {
      return fanCurves.GetCurve(control);
    }

    void IFanControlHost.SetCurve(ISensor control, FanCurve curve) {
      FanService.SetCurve(control, curve);
    }

    FanCurve? IFanControlHost.CreateDefaultCurve(ISensor control) {
      return poller.RunLocked(() => FanService.CreateDefaultCurve(control));
    }

    IReadOnlyList<ISensor> IFanControlHost.GetTemperatureSensors() {
      return poller.RunLocked(() => FanService.GetTemperatureSensors());
    }

    bool IFanControlHost.CanCalibrate(ISensor control) {
      return !FanControlService.IsGraphicsCard(control);
    }

    FanPairing? IFanControlHost.GetPairing(ISensor control) {
      return fanCurves.Store.GetPairing(control.Identifier.ToString());
    }

    FanCalibration? IFanControlHost.GetCalibration(ISensor control) {
      return fanCurves.Store.GetCalibration(control.Identifier.ToString());
    }

    FanTuningProgress? IFanControlHost.TuningProgress {
      get { return fanCurves.Tuning?.Progress; }
    }

    FanTuningState IFanControlHost.GetTuningState(ISensor control) {
      return FanService.GetTuningState(control);
    }

    FanTuningResult? IFanControlHost.GetTuningResult(ISensor control) {
      return FanService.GetResult(control);
    }

    bool IFanControlHost.StartTuning(IReadOnlyList<ISensor> controls) {
      return FanService.StartTuning(controls);
    }

    void IFanControlHost.CancelTuning() {
      FanService.CancelTuning();
    }

    FanProfileKind? IFanControlHost.ActiveProfile {
      get { return FanService.Profiles.Active; }
    }

    void IFanControlHost.ApplyProfile(FanProfileKind profile) {
      FanService.ApplyProfile(profile);
    }

    void IFanControlHost.SaveProfile(FanProfileKind profile) {
      FanService.SaveProfile(profile);
    }

    private FanCurveTunerService? fanTuner;

    IFanCurveTunerHost? IFanControlHost.CurveTuner {
      get {
        return fanTuner ??= new FanCurveTunerService(this, computer, settings, fanCurves, FanService, poller,
          () => stress);
      }
    }
  }
}
