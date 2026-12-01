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
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Security.Principal;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.GUI.Widgets;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Utilities;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Page navigation (Overview, Sensors, Fans, Health, Energy, Test, Lighting, Settings), the Fans page's
  /// connection to the hardware, and every setting in one place. Replaces the
  /// classic menu bar, whose items remain as the backing options.
  /// </summary>
  partial class MainForm : IFanControlHost {

    private static readonly bool isElevated = DetectElevation();

    private NavigationBar navigation = null!;
    private FansPanel? fansPage;
    private SettingsPanel? settingsPage;
    private Control[] pages = Array.Empty<Control>();
    private int currentPage;

    private static bool DetectElevation() {
      try {
        using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
          return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
      } catch (Exception) {
        return false;
      }
    }

    /// <summary>
    /// Called at the end of the constructor, once every option and the web
    /// server exist, so the settings page can bind to all of them.
    /// </summary>
    private void InitializePages() {
      InitializeAlerts();
      Animator.UserDisabled = !settings.GetValue("animations", true);
      poller.IntervalMilliseconds = settings.GetValue("sensorUpdateInterval", 1000);

      navigation = new NavigationBar {
        Dock = DockStyle.Top,
        Theme = uiTheme,
        Tabs = new[] { Tr("Overview"), Tr("Sensors"), Tr("Fans"), Tr("Health"), Tr("Energy"), Tr("Test"), Tr("Lighting"), Tr("Settings") }
      };
      navigation.SelectedIndexChanged += delegate { ShowPage(navigation.SelectedIndex); };
      navigation.ExportClicked += delegate { exportDiagnosticsMenuItem_Click(this, EventArgs.Empty); };
      navigation.MoreClicked += delegate(object? sender, Point location) { ShowMoreMenu(location); };

      fansPage = new FansPanel(computer, this) {
        Dock = DockStyle.Fill,
        Theme = uiTheme,
        Visible = false
      };
      settingsPage = new SettingsPanel {
        Dock = DockStyle.Fill,
        Theme = uiTheme,
        Visible = false
      };
      InitializeMaintenance();
      InitializeLighting(); // MainForm.Lighting.cs
      InitializeIntegrations(); // MainForm.Integrations.cs
      ScheduleSettingsBuild();
      InitializeFanControl();
      InitializeRecording(); // MainForm.Recording.cs
      InitializeCoolingHealth(); // MainForm.Health.cs
      InitializeEnergy(); // MainForm.Energy.cs
      InitializeStress(); // MainForm.Stress.cs: the Test page
      InitializeExtras(); // MainForm.Extras.cs: drive wear, data usage, throttling
      InitializeGameLab(); // MainForm.GameLab.cs: frame rate and game sessions
      InitializeDoctor(); // MainForm.Doctor.cs: crashes, power supply, BIOS and driver changes
      InitializeMultiPc(); // MainForm.MultiPc.cs: other PCs, pairing
      InitializeIntroduction(); // MainForm.Welcome.cs
      InitializeCommunity(); // MainForm.Community.cs: verify hardware, Check my PC, maintenance, lighter tray
      InitializeOverviewLayout(); // MainForm.OverviewLayout.cs

      SuspendLayout();
      Controls.Add(fansPage);
      Controls.SetChildIndex(fansPage, 0);
      Controls.Add(healthPage!);
      Controls.SetChildIndex(healthPage!, 0);
      Controls.Add(energyPage!);
      Controls.SetChildIndex(energyPage!, 0);
      Controls.Add(testPage!);
      Controls.SetChildIndex(testPage!, 0);
      Controls.Add(lightingPage!);
      Controls.SetChildIndex(lightingPage!, 0);
      Controls.Add(settingsPage);
      Controls.SetChildIndex(settingsPage, 0);
      // The last child docks first, so the bar sits above every page.
      Controls.Add(navigation);
      Controls.SetChildIndex(navigation, Controls.Count - 1);
      InitializeSafeModeBanner(); // MainForm.SafeMode.cs
      mainMenu.Visible = false;
      ResumeLayout(true);

      // The navigation bar carries these actions now.
      overview.ShowExportButton = false;
      overview.ShowDetailsButton = false;
      detailsHeader.Visible = false;

      pages = new Control[] { overview, splitContainer, fansPage, healthPage!, energyPage!, testPage!, lightingPage!, settingsPage };
      currentPage = splitContainer.Visible ? 1 : 0;
      navigation.SelectedIndex = currentPage;
    }

    /// <summary>
    /// The narrowest window in which the navigation bar keeps every tab clear
    /// of its buttons (also while recording) and the pages keep their layout.
    /// </summary>
    private void ApplyMinimumSize() {
      MinimumSize = SizeFromClientSize(new Size(ScaleLogical(760), ScaleLogical(480)));
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e) {
      base.OnDpiChanged(e);
      ApplyMinimumSize();
    }

    /// <summary>Index of the Settings page in <see cref="pages"/>.</summary>
    private int SettingsPageIndex {
      get { return Math.Max(0, Array.IndexOf(pages, settingsPage)); }
    }

    /// <summary>
    /// What is on screen: a drill-in page (sensor history and timeline, Game
    /// lab, PCs on your network) over the current page, or the page itself.
    /// Every page switch and drill-in leaves from here, so two never show at once.
    /// </summary>
    private Control CurrentView {
      get { return VisibleHistoryPage ?? VisibleGameLabPage ?? VisiblePcsPage ?? pages[currentPage]; }
    }

    private void ShowPage(int index) {
      if (pages.Length == 0 || index < 0 || index >= pages.Length)
        return;
      navigation.SelectedIndex = index;
      if (index == currentPage && pages[index].Visible)
        return;

      Control from = CurrentView;
      Control to = pages[index];
      bool forward = index > currentPage && from == pages[currentPage];
      currentPage = index;

      if (to == overview)
        RefreshOverviewIfStale(true);
      if (to == fansPage)
        fansPage.UpdateValues();
      if (to == healthPage)
        RefreshHealthPage(); // MainForm.Health.cs
      if (to == energyPage)
        RefreshEnergyPage(); // MainForm.Energy.cs
      if (to == testPage)
        RefreshTestPage(); // MainForm.Stress.cs
      if (to == settingsPage) {
        EnsureSettingsBuilt();
        settingsPage.RefreshValues();
      }

      ViewTransition.Switch(from, to, forward);
      overviewMenuItem.Checked = index == 0;
      allSensorsMenuItem.Checked = index == 1;
      if (to == splitContainer)
        treeView.Focus();
    }

    /// <summary>
    /// The ⋯ menu, in groups: places to go, what the window shows, reports,
    /// care of the PC, then help. Each group is in the order people need it.
    /// </summary>
    private void ShowMoreMenu(Point screenLocation) {
      ContextMenuStrip menu = new ContextMenuStrip();
      AddUpdateMenuItem(menu);
      // Go to
      menu.Items.Add(new ToolStripMenuItem(OverviewHeader.CheckText, null, delegate { RunPcCheck(); })); // MainForm.Community.cs
      menu.Items.Add(new ToolStripMenuItem(Tr("Sensor history"), null,
        delegate { ShowHistoryFromMenu(); }));
      menu.Items.Add(new ToolStripMenuItem(Tr("Timeline"), null,
        delegate { ShowTimelinePage(); })); // MainForm.LongHistory.cs
      menu.Items.Add(new ToolStripMenuItem(Tr("Game lab"), null, delegate { ShowGameLab(); })); // MainForm.GameLab.cs
      menu.Items.Add(new ToolStripMenuItem(Tr("PCs on your network"), null,
        delegate { ShowPcs(); })); // MainForm.MultiPc.cs
      menu.Items.Add(new ToolStripSeparator());
      // What the window and the desktop show
      AddOverviewLayoutMenuItems(menu); // MainForm.OverviewLayout.cs
      if (widgets != null)
        menu.Items.Add(CheckItem(Tr("Show desktop widgets"), showGadget.Value, value => {
          showGadget.Value = value;
          // As in Settings: with no widget yet, showing them would show nothing.
          WidgetManager? manager = widgets;
          if (value && manager != null && manager.Widgets.Count == 0)
            manager.Add(WidgetKind.Cpu);
        }));
      if (sensorPanel != null)
        menu.Items.Add(CheckItem(Tr("Show the sensor panel"), sensorPanel.IsOpen,
          value => SetSensorPanelOpen(value))); // MainForm.SensorPanel.cs
      menu.Items.Add(CheckItem(Tr("Show hidden sensors"), showHiddenSensors.Value,
        value => showHiddenSensors.Value = value));
      menu.Items.Add(new ToolStripSeparator());
      // Reports
      menu.Items.Add(new ToolStripMenuItem(Tr("Save technical report…"), null,
        delegate { saveReportMenuItem_Click(this, EventArgs.Empty); }));
      AddReportMenuItems(menu); // MainForm.Reports.cs
      menu.Items.Add(new ToolStripSeparator());
      // Care of the PC
      AddCommunityMenuItems(menu); // MainForm.Community.cs
      menu.Items.Add(new ToolStripMenuItem(Tr("Reset minimum and maximum values"), null,
        delegate { resetMinMaxMenuItem_Click(this, EventArgs.Empty); }));
      menu.Items.Add(new ToolStripMenuItem(Tr("Rescan hardware"), null,
        delegate { resetClick(this, EventArgs.Empty); }));
      menu.Items.Add(new ToolStripSeparator());
      // Help
      menu.Items.Add(CreateReportProblemMenuItem());
      menu.Items.Add(new ToolStripMenuItem(Tr("Welcome"), null, delegate { ShowWelcome(); }));
      menu.Items.Add(new ToolStripMenuItem(Tr("What is new"), null, delegate { ShowWhatsNew(); }));
      menu.Items.Add(new ToolStripMenuItem(Tr("About OHM Bench"), null,
        delegate { aboutMenuItem_Click(this, EventArgs.Empty); }));
      menu.Items.Add(new ToolStripSeparator());
      menu.Items.Add(new ToolStripMenuItem(Tr("Exit"), null, delegate { Close(); }));
      menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
      menu.Show(screenLocation, ToolStripDropDownDirection.BelowLeft);
    }

    private static ToolStripMenuItem CheckItem(string text, bool isChecked, Action<bool> set) {
      ToolStripMenuItem item = new ToolStripMenuItem(text) { Checked = isChecked };
      item.Click += delegate { set(!item.Checked); };
      return item;
    }

    // ---- fans -----------------------------------------------------------------

    string? IFanControlHost.AccessNote {
      get {
        if (!isElevated)
          return Tr("Changing fan speeds needs OHM Bench to run as administrator (Settings › Hardware access).");
        if (!HardwareAccess.SupportsIoPort)
          return Tr("Motherboard fans need PawnIO. Graphics card fans work without it.");
        return null;
      }
    }

    FanMode IFanControlHost.GetMode(ISensor control) {
      if (fanCurves.HasCurve(control))
        return FanMode.Curve;
      return control.Control != null && control.Control.ControlMode == ControlMode.Software
        ? FanMode.Fixed : FanMode.Automatic;
    }

    string? IFanControlHost.DescribeCurve(ISensor control) {
      FanCurve? curve = fanCurves.GetCurve(control);
      if (curve == null)
        return null;
      string source = FindSensorName(curve.SourceSensorIdentifier) ??
        Tr("a sensor that is no longer available");
      return string.Format(CultureInfo.CurrentCulture, TrNFormat(curve.Points.Count, "Follows {1}  ·  {0} points",
        "Follows {1}  ·  {0} points"), curve.Points.Count, source);
    }

    void IFanControlHost.SetAutomatic(ISensor control) {
      poller.RunLocked(() => {
        fanCurves.RemoveCurve(control);
        control.Control?.SetDefault();
      });
    }

    void IFanControlHost.SetFixed(ISensor control, float percent) {
      poller.RunLocked(() => {
        fanCurves.RemoveCurve(control);
        control.Control?.SetSoftware(fanCurves.LimitDuty(control, percent, false));
      });
    }

    void IFanControlHost.EditCurve(ISensor control) {
      ShowFanCurveForm(control);
    }

    private string? FindSensorName(string identifier) {
      string? name = null;
      computer.Accept(new SensorVisitor(sensor => {
        if (name == null && sensor.Identifier.ToString() == identifier)
          name = sensor.Hardware.Name + " · " + sensor.Name;
      }));
      return name;
    }
  }
}
