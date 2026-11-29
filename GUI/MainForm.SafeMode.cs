/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The safe mode banner (see <see cref="SafeMode"/>; decided in
  /// Program.BeginSession): what is off and why, "Start normally" and
  /// "Report a problem".
  /// </summary>
  partial class MainForm {

    private SafeModeBar? safeModeBar;

    /// <summary>The banner's sentence for the current safe mode.</summary>
    internal static string SafeModeMessage() {
      return SafeMode.DescribeReason() + ": " + SafeMode.DescribeOff() + " are off for now. " +
        "Your settings are kept.";
    }

    /// <summary>Called from InitializePages once the navigation bar is docked.</summary>
    private void InitializeSafeModeBanner() {
      if (!SafeMode.IsActive)
        return;
      safeModeBar = new SafeModeBar {
        Dock = DockStyle.Top,
        Theme = uiTheme,
        Message = SafeModeMessage(),
        Visible = true
      };
      safeModeBar.StartNormallyClicked += delegate { StartNormally(); };
      safeModeBar.ReportClicked += delegate { ReportProblem(); };
      Controls.Add(safeModeBar);
      // Docks right after the navigation bar (the last child docks first).
      Controls.SetChildIndex(safeModeBar, Controls.Count - 2);
    }

    /// <summary>Forgets the earlier problems and starts again without safe mode.</summary>
    private void StartNormally() {
      SessionMarker.ForgetProblems(AppDataPaths.Root);
      ApplicationLog.Info("Safe mode: starting normally at the user's request.");
      RestartApplication();
    }
  }
}
