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
using System.IO;
using System.Threading;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Handles an unhandled exception: the crash report is written to disk and
  /// the application log flushed first, and only then is a dialog shown. A
  /// crash during an unattended run is therefore never lost, even when the
  /// dialog cannot be created or nobody closes it.
  ///
  /// An error on the UI thread (a click, a timer, a page refresh) leaves the
  /// process intact, so the dialog offers to keep running: fan control and
  /// monitoring go on. The same error repeating quickly is not offered again.
  /// </summary>
  internal static class CrashReporter {

    private const int MaxSecondaryLogEntries = 5;

    // More continuable errors than this within the window: stop offering.
    private const int MaxContinues = 3;
    private static readonly TimeSpan ContinueWindow = TimeSpan.FromMinutes(2);

    private static int reporting;
    private static int secondary;
    private static readonly object continuesSync = new object();
    private static readonly Queue<DateTime> continues = new Queue<DateTime>();

    /// <summary>
    /// Reports the exception and returns once the dialog is closed. Safe from
    /// any thread. Returns true when the user chose to keep running, which is
    /// only offered when <paramref name="canContinue"/> is set.
    /// </summary>
    public static bool Report(Exception exception, bool canContinue = false) {
      if (Interlocked.Exchange(ref reporting, 1) != 0) {
        // Often a consequence of the first crash, raised while its dialog is
        // open. Worth a log entry, but not another report or dialog.
        if (Interlocked.Increment(ref secondary) <= MaxSecondaryLogEntries) {
          ApplicationLog.Error("Another unhandled exception while reporting a crash.", exception);
          ApplicationLog.Flush();
        }
        // Keep the process alive while the first dialog decides.
        return canContinue;
      }

      bool keepRunning = false;
      try {
        if (canContinue)
          canContinue = MayContinue();

        EnvironmentFacts facts;
        try {
          facts = EnvironmentFacts.Capture();
        } catch (Exception) {
          facts = new EnvironmentFacts();
        }

        string report;
        try {
          report = CrashReport.Format(exception, facts,
            ApplicationLog.Tail(CrashReport.LogLines), DateTimeOffset.Now, DescribeThread());
        } catch (Exception) {
          report = SafeScrub(exception.ToString());
        }

        string? path = null;
        try {
          path = CrashReport.Write(CrashReport.DefaultDirectory, report, DateTimeOffset.Now);
          ApplicationLog.Error("Unhandled " + exception.GetType().FullName +
            ". Crash report: " + Path.GetFileName(path));
        } catch (Exception ex) {
          ApplicationLog.Error("Unhandled exception. The crash report could not be written (" +
            ex.Message + ").", exception);
        }
        ApplicationLog.Flush();

        string issueUrl;
        try {
          issueUrl = IssueLink.CrashReport(facts, exception);
        } catch (Exception) {
          try {
            issueUrl = IssueLink.BugReport(facts);
          } catch (Exception) {
            issueUrl = IssueLink.NewIssueUrl;
          }
        }

        keepRunning = ShowDialog(report, path, issueUrl, canContinue);
        if (keepRunning)
          ApplicationLog.Info("The user chose to keep running after the error.");
        return keepRunning;
      } finally {
        // After "keep running" a later, different crash must be reported too.
        if (keepRunning)
          Interlocked.Exchange(ref reporting, 0);
      }
    }

    private static bool MayContinue() {
      DateTime now = DateTime.UtcNow;
      lock (continuesSync) {
        while (continues.Count > 0 && now - continues.Peek() > ContinueWindow)
          continues.Dequeue();
        continues.Enqueue(now);
        return continues.Count <= MaxContinues;
      }
    }

    private static string DescribeThread() {
      Thread thread = Thread.CurrentThread;
      return (string.IsNullOrEmpty(thread.Name) ? "Unnamed thread" : thread.Name) +
        " (" + thread.ManagedThreadId.ToString(CultureInfo.InvariantCulture) + ")";
    }

    private static string SafeScrub(string text) {
      try {
        return PrivacyFilter.Current.Scrub(text);
      } catch (Exception) {
        return "(The report could not be created.)";
      }
    }

    private static bool ShowDialog(string report, string? path, string issueUrl, bool canContinue) {
      try {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
          return ShowDialogCore(report, path, issueUrl, canContinue);
        // Worker threads are MTA and cannot host a window; give the dialog
        // its own thread and wait, because the process ends when this returns.
        bool result = false;
        Thread thread = new Thread(() => result = ShowDialogCore(report, path, issueUrl, canContinue)) {
          Name = "Crash dialog"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return result;
      } catch (Exception ex) {
        ApplicationLog.Error("The crash dialog could not be shown.", ex);
        ApplicationLog.Flush();
        return false;
      }
    }

    private static bool ShowDialogCore(string report, string? path, string issueUrl, bool canContinue) {
      try {
        using (CrashForm form = new CrashForm(report, path, issueUrl, canContinue)) {
          form.ShowDialog();
          return canContinue && form.KeepRunning;
        }
      } catch (Exception ex) {
        ApplicationLog.Error("The crash dialog could not be shown.", ex);
        ApplicationLog.Flush();
        try {
          MessageBox.Show(path != null ? TrF("OHM Bench stopped working.\n\nA crash report was saved to:\n{0}", path)
            : Tr("OHM Bench stopped working."),
            "OHM Bench", MessageBoxButtons.OK, MessageBoxIcon.Error);
        } catch (Exception) {
          // The report is on disk; nothing more can be shown.
        }
        return false;
      }
    }
  }
}
