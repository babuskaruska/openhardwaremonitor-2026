/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Utilities;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The protected copy behind "Start with Windows" as administrator
  /// (<see cref="ProtectedCopy"/>): made when the option is turned on, and
  /// refreshed when a newer verified version runs, so the task never starts
  /// a copy other users or programs could change. Without a connection to
  /// GitHub the signed checksums cannot be read; that is tried again a few
  /// times. A copy that cannot be verified is never made.
  /// </summary>
  partial class MainForm {

    private static readonly TimeSpan[] ProtectedCopyRetries = {
      TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(30)
    };

    private bool keepingProtectedCopy;

    /// <param name="userTurnedOn">True right after the user turned the
    /// option on: problems are shown in a message, and an option that cannot
    /// work is turned off again.</param>
    private async Task KeepProtectedCopyAsync(bool userTurnedOn, CancellationToken token) {
      if (keepingProtectedCopy)
        return;
      keepingProtectedCopy = true;
      try {
        for (int attempt = 0; ; attempt++) {
          try {
            if (await startupManager.EnsureProtectedCopyAsync(token))
              ApplicationLog.Info("Start with Windows: the copy in " + startupManager.ProtectedCopyFolder +
                " was made from version " + Application.ProductVersion +
                " after checking it against the release's signed checksums.");
            return;
          } catch (ProtectedCopyException ex) {
            bool retry = ex.Problem == ProtectedCopyProblem.Unreachable &&
              attempt < ProtectedCopyRetries.Length;
            ApplicationLog.Warning("Start with Windows: the copy in " + startupManager.ProtectedCopyFolder +
              " could not be made (" + ex.Problem + "): " + ex.Message +
              (retry ? " Trying again later." : ""));
            if (userTurnedOn && attempt == 0) {
              ModernMessage.Show(Visible ? this : null, Tr("Start with Windows"),
                ProtectedCopyProblemText(ex), retry ? Tr("Waiting") : Tr("Not changed"),
                retry ? Severity.Warm : Severity.Hot);
              if (!retry && autoStart.Value) {
                // Turning it off again removes the task, which has nothing to start.
                autoStart.Value = false;
                return;
              }
            } else if (!retry && startupManager.ProtectedCopyMissing) {
              systemTray.ShowNotification(Tr("Start with Windows does not work yet"),
                ProtectedCopyProblemText(ex), ToolTipIcon.Warning, null);
            }
            if (!retry)
              return;
            await Task.Delay(ProtectedCopyRetries[attempt], token);
          }
        }
      } catch (OperationCanceledException) {
        // The window is closing.
      } finally {
        keepingProtectedCopy = false;
      }
    }

    private static string ProtectedCopyProblemText(ProtectedCopyException ex) {
      switch (ex.Problem) {
        case ProtectedCopyProblem.NotVerified:
          return Tr("OHM Bench starts with Windows as administrator only from a copy in Program Files " +
            "that matches the signed checksums of the release. This copy does not match them (a " +
            "development build, or a changed file). Download OHM Bench from its release page and " +
            "turn the option on there.");
        case ProtectedCopyProblem.Unreachable:
          return Tr("OHM Bench starts with Windows from a copy in Program Files, checked against the " +
            "signed checksums of the release. GitHub could not be reached to read them; OHM Bench " +
            "tries again in a few minutes.");
        case ProtectedCopyProblem.UnsafeFolder:
          return Tr("The OHM Bench folder in Program Files can be changed by users who are not " +
            "administrators, so OHM Bench does not start from it as administrator.");
        default:
          return TrF("The copy in Program Files could not be made: {0}", ex.Message);
      }
    }
  }
}
