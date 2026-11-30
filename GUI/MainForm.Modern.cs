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
using Aga.Controls.Tree;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The 2026 interface: an overview of cards as the default screen, the full
  /// sensor list one click away, one theme across menus, lists and window
  /// chrome, and short transitions between the two views.
  /// </summary>
  partial class MainForm {

    private Theme uiTheme = null!;
    private OverviewPanel overview = null!;
    private DetailsHeader detailsHeader = null!;
    private ToolStripMenuItem overviewMenuItem = null!;
    private ToolStripMenuItem allSensorsMenuItem = null!;
    private SensorTreeStyle? treeStyle;

    private int ScaleLogical(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    /// <summary>
    /// Called from the constructor after the computer exists and before it is
    /// opened, so the overview receives every HardwareAdded event.
    /// </summary>
    private void InitializeModernInterface() {
      uiTheme = Theme.Current;
      BackColor = uiTheme.Background;
      ForeColor = uiTheme.Text;

      // Menu bar, drop-downs, the sensor context menu and the tray menus all
      // render through the manager renderer.
      ToolStripManager.Renderer = new ModernMenuRenderer(uiTheme);
      ModernMenuRenderer.Apply(mainMenu, uiTheme);

      overviewMenuItem = new ToolStripMenuItem(Tr("Overview"), null,
        delegate { ShowOverview(); }) {
        ShortcutKeys = Keys.Control | Keys.D1,
        Checked = true
      };
      allSensorsMenuItem = new ToolStripMenuItem(Tr("All sensors"), null,
        delegate { ShowDetails(null); }) {
        ShortcutKeys = Keys.Control | Keys.D2
      };
      viewMenuItem.DropDownItems.Insert(0, overviewMenuItem);
      viewMenuItem.DropDownItems.Insert(1, allSensorsMenuItem);
      viewMenuItem.DropDownItems.Insert(2, new ToolStripSeparator());

      // Overview, the default screen. Index 0 docks last, below the menu.
      overview = new OverviewPanel(computer, unitManager) {
        Dock = DockStyle.Fill,
        Theme = uiTheme,
        ShowExportButton = true
      };
      overview.DetailsRequested += delegate(object? sender, IHardware? hardware) {
        ShowDetails(hardware);
      };
      overview.ExportRequested += delegate {
        exportDiagnosticsMenuItem_Click(this, EventArgs.Empty);
      };
      Controls.Add(overview);
      Controls.SetChildIndex(overview, 0);

      // The full list: a header with the way back, and the tree with room
      // to breathe instead of grid lines.
      detailsHeader = new DetailsHeader { Dock = DockStyle.Top, Theme = uiTheme };
      detailsHeader.BackClicked += delegate { ShowOverview(); };

      Panel treeHost = new Panel {
        Dock = DockStyle.Fill,
        BackColor = uiTheme.Background,
        Padding = new Padding(ScaleLogical(18), ScaleLogical(2), ScaleLogical(18), ScaleLogical(10))
      };
      splitContainer.Panel1.Controls.Remove(treeView);
      treeHost.Controls.Add(treeView);
      splitContainer.Panel1.Controls.Add(treeHost);
      splitContainer.Panel1.Controls.Add(detailsHeader);

      splitContainer.BackColor = uiTheme.Background;
      splitContainer.Panel1.BackColor = uiTheme.Background;
      splitContainer.Panel2.BackColor = uiTheme.Background;
      splitContainer.Color = uiTheme.Background;
      splitContainer.BorderStyle = BorderStyle.None;
      splitContainer.Border3DStyle = Border3DStyle.Adjust;

      treeStyle = SensorTreeStyle.Attach(treeView, uiTheme, nodeTextBoxText,
        new[] { nodeTextBoxValue, nodeTextBoxMin, nodeTextBoxMax, nodeTextBoxAverage });
      root.Image = ModernIcons.Computer();

      // The lower pane held the plot window, which the history page replaced.
      splitContainer.Panel2Collapsed = true;
      splitContainer.Visible = false;
      overview.Visible = true;
    }

    private SensorPoller poller = null!;

    /// <summary>
    /// Sensors are read on a background thread so the window never waits for
    /// hardware, and that thread also opens the computer. Created early in the
    /// constructor, because the sensor options use its lock, and started at
    /// the end.
    /// </summary>
    private void CreateSensorPoller() {
      UiThread.Initialize();
      poller = new SensorPoller(computer, this, PollOnSensorThread, RefreshAfterPoll, () => {
        try {
          computer.Open();
        } finally {
          // Fans a crashed session left under control, before anything drives them.
          RestoreFansAfterOpen(); // MainForm.FanSafety.cs
        }
      });
    }

    private void StartSensorPolling() {
      poller.Start();
    }

    private void StopSensorPolling() {
      poller?.Stop();
    }

    /// <summary>
    /// Runs on the sensor thread after each update, under the hardware lock.
    /// Each part is guarded on its own: a failing alert rule must not stop
    /// fan curves, and the other way round.
    /// </summary>
    // When to look for added or removed drives and network adapters (a tick
    // count; 0: nothing pending). Set when Windows reports a device change,
    // a few seconds ahead so the device has settled.
    private long deviceRescanDue;

    private void RequestDeviceRescan() {
      System.Threading.Volatile.Write(ref deviceRescanDue, Environment.TickCount64 + 3000);
    }

    private void OnNetworkAddressChanged(object? sender, EventArgs e) {
      RequestDeviceRescan();
    }

    private void RescanDevicesIfDue() {
      long due = System.Threading.Volatile.Read(ref deviceRescanDue);
      if (due == 0 || Environment.TickCount64 < due)
        return;
      System.Threading.Volatile.Write(ref deviceRescanDue, 0);
      if (computer.RescanDevices())
        Hardware.Maintenance.ApplicationLog.Info("Drives or network adapters changed; they were detected again.");
    }

    private void PollOnSensorThread() {
      try { RescanDevicesIfDue(); } catch (Exception ex) { NonFatalErrors.Report("Device detection", ex); }
      try { fanSafety?.BeforeFanUpdate(); } catch (Exception ex) { NonFatalErrors.Report("Fan watchdog", ex); }
      try { fanCurves.Update(); } catch (Exception ex) { NonFatalErrors.Report("Fan curves", ex); }
      try { fanSafety?.AfterFanUpdate(poller.IntervalMilliseconds); } catch (Exception ex) { NonFatalErrors.Report("Fan watchdog", ex); }
      try { alerts.Update(); } catch (Exception ex) { NonFatalErrors.Report("Alerts", ex); }
      try { recorder?.Tick(); } catch (Exception ex) { NonFatalErrors.Report("Recording", ex); }
      try { coolingHealth?.Sample(); } catch (Exception ex) { NonFatalErrors.Report("Cooling health", ex); }
      try { longHistory?.Sample(); } catch (Exception ex) { NonFatalErrors.Report("Sensor history", ex); }
      try { energy?.Sample(); } catch (Exception ex) { NonFatalErrors.Report("Energy", ex); }
      SampleExtras(); // MainForm.Extras.cs, guarded inside
      try { gameLab?.Sample(); } catch (Exception ex) { NonFatalErrors.Report("Game lab", ex); }
      try { lighting?.OnSensorThread(); } catch (Exception ex) { NonFatalErrors.Report("Lighting", ex); }
      try { integrations?.OnSensorThread(); } catch (Exception ex) { NonFatalErrors.Report("Integrations", ex); }
      try {
        if (logSensors != null && logSensors.Value && delayCount >= 4)
          logger.Log();
      } catch (Exception ex) {
        NonFatalErrors.Report("Sensor logging", ex);
      }
      if (delayCount < 4)
        delayCount++;
      // Only with --debug-freeze-sensor-thread-after (a fan watchdog test).
      Hardware.FanSafety.FanSafetyDebug.FreezeIfDue();
    }

    /// <summary>
    /// Runs on the UI thread after each update while the sensor thread waits,
    /// so nothing reads sensor values while they change. Work for views that
    /// are not visible is skipped. Each part is guarded on its own, so one
    /// failing view never stops the others (or crashes the application).
    /// </summary>
    private void RefreshAfterPoll() {
      // Before the overview, whose power readout shows the reading it smooths.
      try { UpdateEnergyLive(); } catch (Exception ex) { NonFatalErrors.Report("Energy", ex); }
      try { overview.UpdateValues(); } catch (Exception ex) { NonFatalErrors.Report("Overview", ex); }
      if (splitContainer.Visible)
        treeView.Invalidate();
      try { systemTray.Redraw(); } catch (Exception ex) { NonFatalErrors.Report("Tray icons", ex); }
      try { widgets?.Update(); } catch (Exception ex) { NonFatalErrors.Report("Desktop widgets", ex); }
      try { RefreshSensorPanel(); } catch (Exception ex) { NonFatalErrors.Report("Sensor panel", ex); } // MainForm.SensorPanel.cs
      try { if (fansPage != null && fansPage.Visible) fansPage.UpdateValues(); } catch (Exception ex) { NonFatalErrors.Report("Fans page", ex); }
      try { if (settingsPage != null && settingsPage.Visible) settingsPage.RefreshValues(); } catch (Exception ex) { NonFatalErrors.Report("Settings page", ex); }
      try { if (lightingPage != null && lightingPage.Visible) lightingPage.UpdateValues(); } catch (Exception ex) { NonFatalErrors.Report("Lighting page", ex); }
      try { UpdateHistoryPage(); } catch (Exception ex) { NonFatalErrors.Report("History", ex); }
      try { UpdateGameLabPage(); } catch (Exception ex) { NonFatalErrors.Report("Game lab", ex); }
      try { UpdateThermalMap(); } catch (Exception ex) { NonFatalErrors.Report("Thermal map", ex); }
      try { UpdateRecordingState(); } catch (Exception ex) { NonFatalErrors.Report("Recording state", ex); }
    }

    protected override void OnHandleCreated(EventArgs e) {
      base.OnHandleCreated(e);
      uiTheme?.ApplyWindowChrome(this);
    }

    /// <summary>
    /// The overview skips building its modules while it cannot be seen; it
    /// catches up the moment it shows again (restored, back from the tray,
    /// or its page opened) instead of at the next update. Under the
    /// hardware lock, like every other read of sensor values.
    /// </summary>
    private void RefreshOverviewIfStale(bool showing = false) {
      if (overview == null || poller == null || !overview.ValuesPending)
        return;
      if (!showing && (!Visible || WindowState == FormWindowState.Minimized || !overview.Visible))
        return;
      poller.RunLocked(() => {
        try {
          overview.UpdateValues(true);
        } catch (Exception ex) {
          NonFatalErrors.Report("Overview", ex);
        }
      });
    }

    protected override void OnVisibleChanged(EventArgs e) {
      base.OnVisibleChanged(e);
      RefreshOverviewIfStale();
    }

    protected override void OnResize(EventArgs e) {
      base.OnResize(e);
      RefreshOverviewIfStale();
    }

    private void ShowDetails(IHardware? hardware) {
      if (hardware != null)
        RevealHardware(hardware);

      ShowPage(1);

      if (hardware != null && treeView.SelectedNode != null)
        treeView.EnsureVisible(treeView.SelectedNode);
      treeView.Focus();
    }

    private void ShowOverview() {
      ShowPage(0);
    }

    /// <summary>Expands and selects the list entry of one piece of hardware.</summary>
    private void RevealHardware(IHardware hardware) {
      foreach (TreeNodeAdv node in treeView.AllNodes) {
        if (node.Tag is HardwareNode hardwareNode && hardwareNode.Hardware == hardware) {
          node.IsExpanded = true;
          treeView.SelectedNode = node;
          treeView.EnsureVisible(node);
          return;
        }
      }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
      if (ProcessHistoryKey(keyData) || ProcessPcsKey(keyData) || ProcessGameLabKey(keyData)) // MainForm.MultiPc.cs, MainForm.GameLab.cs
        return true;
      // Esc on the Test page stops a running test before it means "back".
      if (keyData == Keys.Escape && ProcessStressEscape())
        return true;
      // Leave Escape to an in-place sensor rename, which hosts an editor
      // inside the tree.
      bool editing = treeView.ContainsFocus && !treeView.Focused;
      if (currentPage != 0 && !editing &&
        (keyData == Keys.Escape || keyData == (Keys.Alt | Keys.Left))) {
        ShowOverview();
        return true;
      }
      // Ctrl+1..9 open the pages in the order of the numbered tabs, so a
      // new page gets its shortcut without another case here.
      Keys key = keyData & Keys.KeyCode;
      if ((keyData & Keys.Modifiers) == Keys.Control && key >= Keys.D1 && key <= Keys.D9) {
        ShowPage(key - Keys.D1);
        return true;
      }
      switch (keyData) {
        case Keys.Control | Keys.R:
          ResetMinMax();
          return true;
        case Keys.Control | Keys.Shift | Keys.R:
          ToggleRecording();
          return true;
        case Keys.Control | Keys.E:
          exportDiagnosticsMenuItem_Click(this, EventArgs.Empty);
          return true;
        case Keys.Control | Keys.F:
          // Searches the settings on the Settings page.
          if (settingsPage != null && settingsPage.Visible) {
            settingsPage.FocusSearch();
            return true;
          }
          break;
        case Keys.Control | Keys.Oemcomma:
          // Ctrl+, opens Settings, as in many Windows programs.
          ShowPage(SettingsPageIndex);
          return true;
        case Keys.F10:
          // The ⋯ menu is drawn in the bar, not a focusable button, so the
          // key that opens a window's menu in Windows opens it.
          navigation.ShowMore();
          return true;
        case Keys.Apps:
        case Keys.Shift | Keys.F10:
          if (treeView.Focused && ShowTreeContextMenuFromKeyboard())
            return true;
          break;
      }
      return base.ProcessCmdKey(ref msg, keyData);
    }
  }
}
