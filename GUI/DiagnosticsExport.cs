/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Diagnostics;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The one-click "Export for AI" command: captures a diagnostics snapshot,
  /// writes it as Markdown and JSON under Documents, copies the Markdown to the
  /// clipboard and shows the file in Explorer. Nothing leaves the machine.
  /// </summary>
  internal static class DiagnosticsExport {

    private const string Caption = "Export for AI";

    // A message box pumps messages, so a second click (for example from the
    // tray) could otherwise start another export while one is being reported.
    private static bool running;

    /// <summary>Must be called on the UI thread, which owns the sensor tree.</summary>
    /// <param name="recentAlerts">The alert log to include, newest first, or
    /// null to leave the section out.</param>
    public static void Run(IWin32Window? owner, IComputer computer,
      object? hardwareLock = null, IReadOnlyList<AlertRecord>? recentAlerts = null) {
      Run(owner, computer, hardwareLock, recentAlerts, ShowResult);
    }

    /// <summary>
    /// Exports, then hands the files to <paramref name="present"/> under the
    /// same guard and error handling. "Report a problem" presents them its own way.
    /// </summary>
    internal static void Run(IWin32Window? owner, IComputer computer,
      object? hardwareLock, IReadOnlyList<AlertRecord>? recentAlerts,
      Action<IWin32Window?, DiagnosticExportResult> present,
      Action<IWin32Window?, Exception>? failed = null) {
      if (running)
        return;
      running = true;
      try {
        present(owner, Export(computer, hardwareLock, recentAlerts));
      } catch (Exception ex) {
        // An export is never worth taking the application down for.
        if (failed != null)
          failed(owner, ex);
        else
          ShowError(owner, ex);
      } finally {
        running = false;
      }
    }

    private static DiagnosticExportResult Export(IComputer computer,
      object? hardwareLock, IReadOnlyList<AlertRecord>? recentAlerts) {
      try {
        Cursor.Current = Cursors.WaitCursor;
        DiagnosticSnapshot snapshot;
        lock (hardwareLock ?? new object())
          snapshot = DiagnosticSnapshot.Capture(computer,
          new DiagnosticCaptureOptions {
            ApplicationName = "Open Hardware Monitor",
            RecentAlerts = recentAlerts
          });
        return DiagnosticExporter.WriteFiles(snapshot,
          DiagnosticExporter.DefaultDirectory);
      } finally {
        Cursor.Current = Cursors.Default;
      }
    }

    private static void ShowResult(IWin32Window? owner, DiagnosticExportResult result) {
      bool copied = TryCopyToClipboard(result.Markdown);
      TryShowInExplorer(result.MarkdownPath);

      DiagnosticSnapshot s = result.Snapshot;
      string findings = string.Format(CultureInfo.InvariantCulture,
        "{0} critical, {1} warning, {2} info",
        s.CountFindings(DiagnosticSeverity.Critical),
        s.CountFindings(DiagnosticSeverity.Warning),
        s.CountFindings(DiagnosticSeverity.Info));

      MessageBox.Show(owner,
        (copied
          ? "The diagnostics report was copied to the clipboard. Paste it into " +
            "your AI assistant and describe the problem you are seeing."
          : "The diagnostics report was saved, but the clipboard was busy. Open " +
            "the .md file and copy its contents into your AI assistant.") +
        "\n\nFindings: " + findings +
        "\n\nMarkdown: " + result.MarkdownPath +
        "\nJSON: " + result.JsonPath,
        Caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    internal static bool TryCopyToClipboard(string text) {
      try {
        // Another process can hold the clipboard open briefly; retry a little.
        Clipboard.SetDataObject(text, true, 5, 100);
        return true;
      } catch (Exception ex) when (ex is ExternalException ||
        ex is ThreadStateException || ex is ArgumentException) {
        return false;
      }
    }

    internal static void TryShowInExplorer(string path) {
      try {
        string explorer = Path.Combine(Environment.GetFolderPath(
          Environment.SpecialFolder.Windows), "explorer.exe");
        ProcessStartInfo info = new ProcessStartInfo(explorer,
          "/select,\"" + path + "\"") { UseShellExecute = false };
        using (Process.Start(info)) { }
      } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception ||
        ex is InvalidOperationException || ex is IOException ||
        ex is PlatformNotSupportedException) {
        // The confirmation still shows where the files are.
      }
    }

    private static void ShowError(IWin32Window? owner, Exception ex) {
      try {
        MessageBox.Show(owner,
          "The diagnostics could not be exported:\n\n" + ex.Message +
          "\n\nFolder: " + DiagnosticExporter.DefaultDirectory,
          Caption, MessageBoxButtons.OK, MessageBoxIcon.Error);
      } catch (Exception) {
        // Nothing more can be done without a working message box.
      }
    }
  }
}
