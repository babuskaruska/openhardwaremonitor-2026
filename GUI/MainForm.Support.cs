/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Reports;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// "What is supported on this PC" (⋯ menu, Settings › Trust and privacy):
  /// each part with what it reads, verified or recognised, and what needs
  /// PawnIO or administrator rights (Hardware/Reports/HardwareSupport.cs).
  /// </summary>
  partial class MainForm {

    private void ShowSupport() {
      bool verify = false;
      try {
        Cursor.Current = Cursors.WaitCursor;
        Hardware.Energy.EnergyReport? energyReport = null;
        try {
          energyReport = energy?.Report();
        } catch (Exception ex) {
          NonFatalErrors.Report("Energy", ex);
        }
        AccessTier tier = HardwareAccess.Tier;
        List<PartSupport> parts = poller.RunLocked(() => HardwareSupport.Build(HardwareSupport.Inputs(computer),
          SensorCoverage.Build(computer, energyReport, tier), tier));
        Cursor.Current = Cursors.Default;
        using SupportDialog dialog = new SupportDialog(uiTheme, parts) {
          ListRequested = () => ShellLauncher.OpenUrl(CommunityLinks.HardwareListUrl)
        };
        dialog.ShowDialog(ReportOwner);
        verify = dialog.VerifyRequested;
      } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
        ReportFailed(SupportDialog.Title, ex);
      } finally {
        Cursor.Current = Cursors.Default;
      }
      if (verify)
        ShowHardwareVerification();
    }
  }
}
