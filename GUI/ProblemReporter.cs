/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// "Report a problem": exports the diagnostics, opens a new GitHub bug
  /// report with the version, Windows version and access tier filled in, and
  /// shows the exported file in Explorer so it can be attached. Nothing is
  /// sent until the user submits the issue.
  /// </summary>
  internal static class ProblemReporter {

    private static string Caption => Tr("Report a problem");

    /// <summary>Must be called on the UI thread, which owns the sensor tree.</summary>
    public static void Run(IWin32Window? owner, IComputer computer, object hardwareLock,
      IReadOnlyList<AlertRecord>? recentAlerts = null) {
      string hardware = DescribeHardware(computer);
      DiagnosticsExport.Run(owner, computer, hardwareLock, recentAlerts,
        (o, result) => Present(o, result, hardware),
        (o, error) => PresentWithoutExport(o, error, hardware));
    }

    /// <summary>"Intel Core i7-14700KF, NVIDIA GeForce RTX 3070, ..." for the issue's Hardware field.</summary>
    internal static string DescribeHardware(IComputer computer) {
      List<string> names = new List<string>();
      try {
        foreach (IHardware hardware in computer.Hardware) {
          if (hardware.HardwareType == HardwareType.HDD || names.Contains(hardware.Name))
            continue;
          names.Add(hardware.Name);
        }
      } catch (Exception) {
        // Best effort; the user can type it.
      }
      return string.Join(", ", names);
    }

    private static string OpenIssue(string hardware) {
      try {
        return IssueLink.ProblemReport(EnvironmentFacts.Capture(), hardware);
      } catch (Exception) {
        return IssueLink.NewIssueUrl;
      }
    }

    /// <summary>
    /// The export failed (a full disk, a sensor that throws): still open the
    /// issue, with the facts, the state and the last log lines on the
    /// clipboard, so reporting never depends on the part that broke.
    /// </summary>
    private static void PresentWithoutExport(IWin32Window? owner, Exception error, string hardware) {
      NonFatalErrors.Report("The diagnostics export", error);
      string text;
      try {
        EnvironmentFacts facts = EnvironmentFacts.Capture();
        System.Text.StringBuilder s = new System.Text.StringBuilder();
        s.AppendLine("OHM Bench problem report (the diagnostics export failed: " +
          error.GetType().Name + ": " + error.Message + ")");
        s.AppendLine();
        s.AppendLine("Version: " + facts.ApplicationVersion);
        s.AppendLine("Windows: " + facts.Windows);
        s.AppendLine("Access: " + facts.DescribeAccess());
        s.AppendLine("Hardware: " + hardware);
        string? state = CrashContext.Describe();
        if (state != null) {
          s.AppendLine();
          s.AppendLine(state.TrimEnd());
        }
        s.AppendLine();
        s.AppendLine("Last application log entries:");
        foreach (string line in ApplicationLog.Tail(CrashReport.LogLines))
          s.AppendLine(line);
        text = PrivacyFilter.Current.Scrub(s.ToString());
      } catch (Exception ex) {
        text = "OHM Bench problem report. The details could not be collected (" +
          ex.GetType().Name + ").";
      }
      bool copied = DiagnosticsExport.TryCopyToClipboard(text);
      bool opened = ShellLauncher.OpenUrl(OpenIssue(hardware));
      using (MessageSheet sheet = new MessageSheet(Theme.Current, Caption,
        opened ? Tr("A new GitHub issue is opening in your browser.")
          : TrF("Report the problem at {0}.", IssueLink.NewIssueUrl))) {
        sheet.Lamp(Tr("Partial"), Severity.Warm, TrF("The full diagnostics could not be exported ({0}).",
          error.Message));
        if (copied)
          sheet.Paragraph(Tr("A short report with the version, Windows, the application state and " +
            "the latest log entries is on the clipboard. Paste it into the issue."));
        sheet.Ask(owner);
      }
    }

    private static void Present(IWin32Window? owner, DiagnosticExportResult result, string hardware) {
      bool copied = DiagnosticsExport.TryCopyToClipboard(result.Markdown);
      DiagnosticsExport.TryShowInExplorer(result.MarkdownPath);
      bool opened = ShellLauncher.OpenUrl(OpenIssue(hardware));
      ApplicationLog.Info("Report a problem: diagnostics exported as " +
        Path.GetFileName(result.MarkdownPath) + ".");

      using (MessageSheet sheet = new MessageSheet(Theme.Current, Caption,
        opened
          ? Tr("A new GitHub issue is opening in your browser, with the version, Windows version " +
            "and hardware filled in.")
          : TrF("The browser could not be opened. Report the problem at {0}.", IssueLink.NewIssueUrl))) {
        if (copied)
          sheet.Lamp(Tr("Copied"), Severity.Normal, Tr("The diagnostics report is on the clipboard. Paste " +
            "it into the diagnostics field, or drag the file from File Explorer into the issue."));
        else
          sheet.Paragraph(Tr("File Explorer shows the diagnostics report. Drag the file into the issue."));
        sheet.Paragraph(Tr("The report lists your hardware and sensor readings. Nothing is sent until " +
          "you submit the issue."));
        sheet.Files(Tr("File"), (Tr("Diagnostics report"), result.MarkdownPath));
        sheet.Ask(owner);
      }
    }
  }
}
