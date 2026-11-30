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

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Shortcuts in the menu of the icon next to the clock: open any page
  /// (new pages appear by themselves, as the list is read from the
  /// navigation bar when the menu opens), Settings, and pausing alert
  /// notifications for an hour. Fan control and recording add their own.
  /// </summary>
  partial class MainForm {

    private ToolStripMenuItem? trayPauseItem;

    /// <summary>Called from InitializeAlerts, so these come first in the menu.</summary>
    private void InitializeTrayShortcuts() {
      ToolStripMenuItem open = new ToolStripMenuItem(Tr("Open"));
      // A placeholder, so the submenu arrow shows before the first opening.
      open.DropDownItems.Add(new ToolStripMenuItem(Tr("Overview")));
      open.DropDownOpening += delegate {
        open.DropDownItems.Clear();
        if (navigation == null || pages.Length == 0)
          return;
        string[] tabs = navigation.Tabs;
        for (int i = 0; i < tabs.Length && i < pages.Length; i++) {
          int index = i;
          ToolStripMenuItem item = new ToolStripMenuItem(tabs[i]) {
            ShortcutKeyDisplayString = TrF("Ctrl+{0}", (i + 1).ToString(CultureInfo.InvariantCulture)),
            Checked = Visible && WindowState != FormWindowState.Minimized && index == currentPage
          };
          item.Click += delegate {
            BringWindowForward();
            ShowPage(index);
          };
          open.DropDownItems.Add(item);
        }
      };
      systemTray.AddMenuItem(open);

      trayPauseItem = new ToolStripMenuItem(Tr("Pause alerts for 1 hour"));
      trayPauseItem.Click += delegate {
        if (AlertsPaused)
          ResumeAlerts();
        else
          PauseAlerts(TimeSpan.FromHours(1));
      };
      systemTray.AddMenuItem(trayPauseItem);

      // A backup restored at this start is announced once the window runs.
      System.Threading.SynchronizationContext.Current?.Post(_ => AnnounceRestore(), null);
      // So are fans handed back after a session that ended badly.
      System.Threading.SynchronizationContext.Current?.Post(_ => AnnounceFanStartup(), null);
    }

    private void UpdateTrayPauseItem() {
      if (trayPauseItem == null)
        return;
      trayPauseItem.Text = AlertsPaused
        ? TrF("Resume alerts (paused until {0})", new DateTime(System.Threading.Interlocked.Read(ref alertsPausedUntil),
          DateTimeKind.Utc).ToLocalTime().ToString("t", CultureInfo.CurrentCulture))
        : Tr("Pause alerts for 1 hour");
      trayPauseItem.Checked = AlertsPaused;
    }
  }
}
