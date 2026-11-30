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
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The one-click "Export for AI" command: captures a diagnostics snapshot,
  /// writes it as Markdown and JSON under Documents, copies the Markdown to the
  /// clipboard and shows the file in Explorer. Nothing leaves the machine.
  /// </summary>
  internal static class DiagnosticsExport {

    private static string Caption => Tr("Export for AI");

    /// <summary>Supplies the cooling-health report to include; set by the application.</summary>
    internal static Func<Hardware.Health.CoolingReport?>? CoolingReport;

    /// <summary>Supplies the energy report to include; set by the application.</summary>
    internal static Func<Hardware.Energy.EnergyReport?>? EnergyReport { get; set; }

    private static Hardware.Energy.EnergyReport? TryGetEnergyReport() {
      try {
        return EnergyReport?.Invoke();
      } catch (Exception ex) {
        Hardware.Maintenance.NonFatalErrors.Report("Energy", ex);
        return null;
      }
    }

    private static Hardware.Health.CoolingReport? TryGetCoolingReport() {
      try {
        return CoolingReport?.Invoke();
      } catch (Exception ex) {
        // A missing section is better than no export.
        Hardware.Maintenance.NonFatalErrors.Report("Cooling health", ex);
        return null;
      }
    }

    /// <summary>Supply the drive wear, throttling and network usage reports to include; set by the application.</summary>
    internal static Func<Hardware.Health.DriveWearReport?>? DriveWearReport;

    /// <inheritdoc cref="DriveWearReport"/>
    internal static Func<Hardware.Health.ThrottleReport?>? ThrottleReport;

    /// <inheritdoc cref="DriveWearReport"/>
    internal static Func<Hardware.Network.NetworkUsageReport?>? NetworkUsageReport;

    /// <summary>Supplies the stress tests and benchmarks section (StressFormat.ToMarkdown); set by the application.</summary>
    internal static Func<string?>? StressSummary { get; set; }

    private static T? TryGet<T>(Func<T?>? supplier, string what) where T : class {
      try {
        return supplier?.Invoke();
      } catch (Exception ex) {
        Hardware.Maintenance.NonFatalErrors.Report(what, ex);
        return null;
      }
    }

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
        // Cooling health keeps its own copy of its data; read it outside the hardware lock.
        // The engines that keep their latest report are read in the app's
        // language (an English evaluation would be kept and shown); the
        // rest, built just for this, and the files are English.
        Hardware.Health.CoolingReport? cooling = TryGetCoolingReport();
        Hardware.Health.DriveWearReport? driveWear = TryGet(DriveWearReport, "Drive wear");
        Hardware.Health.ThrottleReport? throttling = TryGet(ThrottleReport, "Throttling log");
        Hardware.Network.NetworkUsageReport? networkUsage = TryGet(NetworkUsageReport, "Network data usage");
        using IDisposable english = Translations.Scope(Catalog.English);
        Hardware.Energy.EnergyReport? energy = TryGetEnergyReport();
        string? stress = TryGet(StressSummary, "Stress tests");
        DiagnosticSnapshot snapshot;
        lock (hardwareLock ?? new object())
          snapshot = DiagnosticSnapshot.Capture(computer,
          new DiagnosticCaptureOptions {
            ApplicationName = "OHM Bench",
            RecentAlerts = recentAlerts,
            Cooling = cooling,
            Energy = energy,
            DriveWear = driveWear,
            Throttling = throttling,
            NetworkUsage = networkUsage,
            StressMarkdown = stress
          });
        return DiagnosticExporter.WriteFiles(snapshot,
          DiagnosticExporter.DefaultDirectory);
      } finally {
        Cursor.Current = Cursors.Default;
      }
    }

    /// <summary>
    /// Whether the report is on the clipboard, what the automatic checks
    /// found, and the two files with Open. Explorer no longer opens by
    /// itself; the sheet's Show button opens the folder.
    /// </summary>
    private static void ShowResult(IWin32Window? owner, DiagnosticExportResult result) {
      bool copied = TryCopyToClipboard(result.Markdown);

      DiagnosticSnapshot s = result.Snapshot;
      int critical = s.CountFindings(DiagnosticSeverity.Critical);
      int warnings = s.CountFindings(DiagnosticSeverity.Warning);
      int notes = s.CountFindings(DiagnosticSeverity.Info);
      CultureInfo c = CultureInfo.CurrentCulture;
      Theme theme = Theme.Current;
      string findings = critical + warnings + notes == 0 ? Tr("Nothing stands out.")
        : TrN(critical, "{0} critical", "{0} critical") + "  ·  " + TrN(warnings, "{0} warning", "{0} warnings") +
          "  ·  " + TrN(notes, "{0} for information", "{0} for information");

      using (MessageSheet sheet = new MessageSheet(theme, Caption,
        Tr("Every sensor with automatic findings, as text an AI assistant understands."))) {
        sheet.Lamp(copied ? Tr("Copied") : Tr("Clipboard busy"), copied ? Severity.Normal : Severity.Warm,
          copied
            ? Tr("The report is on the clipboard. Paste it into your AI assistant and describe " +
              "the problem you are seeing.")
            : Tr("The report was saved, but the clipboard was busy. Open it and copy its contents " +
              "into your AI assistant."));
        sheet.Facts(new[] {
          new FactList.Item(Tr("Findings"), findings,
            critical > 0 ? theme.Hot : warnings > 0 ? theme.Warm : theme.Signal)
        });
        sheet.Files(Tr("Files"), (Tr("Report for an AI assistant"), result.MarkdownPath),
          (Tr("Structured data (JSON)"), result.JsonPath));
        sheet.Button(Tr("Done"), ButtonKind.Primary, DialogResult.OK);
        sheet.Button(Tr("Copy again"), ButtonKind.Secondary, DialogResult.None,
          () => TryCopyToClipboard(result.Markdown));
        sheet.Ask(owner);
      }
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
        ModernMessage.Show(owner, Caption, TrF("The diagnostics could not be exported: {0} Folder: {1}.", ex.Message,
          MessageSheet.DisplayPath(DiagnosticExporter.DefaultDirectory)),
          Tr("Not exported"), Severity.Hot);
      } catch (Exception) {
        // Nothing more can be done without a working message box.
      }
    }
  }
}
