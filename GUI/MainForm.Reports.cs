/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Hardware.Integrations;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Reports;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Hardware report, PC health report, comparing two reports and the
  /// diagnostic bundle: the ⋯ menu entries, a Reports section under
  /// Settings › About, and the work behind them. Nothing runs until one is
  /// asked for; the sensor tree is read under the hardware lock on the UI
  /// thread, the rest from what the services already keep.
  /// </summary>
  partial class MainForm {

    /// <summary>Where PC health reports are kept: &lt;data&gt;\Reports.</summary>
    internal static string ReportsFolder => AppDataPaths.Combine(HealthReport.Folder);

    private static string DocumentsReports {
      get {
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Path.Combine(string.IsNullOrEmpty(documents) ? AppDataPaths.Root : documents, "OpenHardwareMonitor", "Reports");
      }
    }

    private IWin32Window? ReportOwner => Visible ? this : null;

    /// <summary>Called from ShowMoreMenu: the report entries as one group.</summary>
    private void AddReportMenuItems(ContextMenuStrip menu) {
      menu.Items.Add(new ToolStripMenuItem(Tr("Hardware report…"), null, delegate { ShowHardwareReport(); }));
      menu.Items.Add(new ToolStripMenuItem(Tr("PC health report…"), null, delegate { MakeHealthReport(); }));
      menu.Items.Add(new ToolStripMenuItem(Tr("Compare health reports…"), null, delegate { CompareHealthReports(); }));
      menu.Items.Add(new ToolStripMenuItem(Tr("Diagnostic bundle…"), null, delegate { ShowDiagnosticBundle(); }));
    }

    /// <summary>Settings › About › Reports.</summary>
    private void BuildReportSettings(SettingsPanel page) {
      SettingsSection reports = page.AddSection("Reports",
        "Documents about this PC, made on this PC. Nothing is sent anywhere; you choose who gets them.");
      reports.AddButton("Hardware report", "Every part, with its spec sheet, as HTML, CSV or XML. No serial numbers unless you ask.",
        "Open", ShowHardwareReport);
      reports.KeywordsForLastRow("inventory hwinfo summary system information specs");
      reports.AddButton("PC health report", "How each part is doing, with the evidence, how sure it is and what it cannot tell. " +
        "Good when selling or buying a used PC.", "Make", MakeHealthReport);
      reports.KeywordsForLastRow("certificate sell used checksum");
      reports.AddButton("Compare health reports", "What changed between two reports, for example before and after a repair or an upgrade.",
        "Compare", CompareHealthReports);
      reports.AddButton("Diagnostic bundle", "One ZIP with exactly the parts you choose, for a forum, a repair shop or a bug report.",
        "Choose", ShowDiagnosticBundle);
      reports.KeywordsForLastRow("zip support logs whea");
    }

    private static T? TryGet<T>(Func<T?>? supplier, string what) where T : class {
      try {
        return supplier?.Invoke();
      } catch (Exception ex) {
        NonFatalErrors.Report(what, ex);
        return null;
      }
    }

    // ---- hardware report ------------------------------------------------------------------

    private InventoryReport BuildInventory(bool serials) => BuildInventory(serials, false);

    private InventoryReport BuildInventory(bool serials, bool english) {
      // Read before an English scope: drive wear keeps the report it evaluates, and shows it.
      Hardware.Health.DriveWearReport? wear = TryGet(DiagnosticsExport.DriveWearReport, "Drive wear");
      Hardware.LowLevel.PawnIoSetupStatus? pawn = null;
      try {
        pawn = PawnIoStatusSource();
      } catch (Exception ex) {
        NonFatalErrors.Report("PawnIO status", ex);
      }
      using (english ? Translations.Scope(Catalog.English) : null)
        return poller.RunLocked(() => InventoryBuilder.Build(computer, new InventoryOptions {
          IncludeSerialNumbers = serials, DriveWear = wear, PawnIo = pawn
        }));
    }

    private void ShowHardwareReport() {
      try {
        Cursor.Current = Cursors.WaitCursor;
        using (HardwareReportDialog dialog = new HardwareReportDialog(uiTheme, BuildInventory)) {
          dialog.SaveRequested = report => SaveHardwareReport(dialog, report);
          Cursor.Current = Cursors.Default;
          dialog.ShowDialog(ReportOwner);
        }
      } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
        ReportFailed("Hardware report", ex);
      } finally {
        Cursor.Current = Cursors.Default;
      }
    }

    private void SaveHardwareReport(IWin32Window owner, InventoryReport report) {
      string name = InventoryReport.FileName(DateTime.Now, "");
      using (SaveFileDialog dialog = new SaveFileDialog {
        Title = Tr("Save the hardware report"),
        FileName = name,
        Filter = Tr("Web page (*.html)|*.html|Spreadsheet (*.csv)|*.csv|XML (*.xml)|*.xml"),
        DefaultExt = "html",
        AddExtension = true,
        InitialDirectory = DocumentsReports
      }) {
        try {
          Directory.CreateDirectory(DocumentsReports);
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        }
        if (dialog.ShowDialog(owner) != DialogResult.OK)
          return;
        string path = dialog.FileName;
        try {
          UTF8Encoding utf8 = new UTF8Encoding(false);
          switch (Path.GetExtension(path).ToLowerInvariant()) {
            case ".csv": File.WriteAllText(path, report.ToCsv(), new UTF8Encoding(true)); break; // a BOM so Excel reads UTF-8
            case ".xml": File.WriteAllText(path, report.ToXml(), utf8); break;
            default: File.WriteAllText(path, report.ToHtml(), utf8); break;
          }
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
          ModernMessage.Show(owner, Tr("Hardware report"), TrF("The report could not be saved: {0}", ex.Message), Tr("Not saved"), Severity.Hot);
          return;
        }
        using (MessageSheet sheet = new MessageSheet(uiTheme, Tr("Hardware report saved"),
          report.IncludesSerialNumbers ? Tr("It includes serial numbers: share it only with people who need them.")
            : Tr("No user name, computer name or serial numbers are in it."))) {
          sheet.Files(Tr("File"), (Tr("Hardware report"), path));
          sheet.Button(Tr("Done"), ButtonKind.Primary, DialogResult.OK);
          sheet.Ask(owner);
        }
      }
    }

    // ---- health report --------------------------------------------------------------------

    /// <summary>A fresh health report of this PC (not saved).</summary>
    private HealthReport BuildHealthReport() {
      return BuildHealthReport(CaptureReportSources());
    }

    /// <summary>
    /// What the health report reads from lists the UI thread changes (test
    /// history, certificates, benchmarks), copied there; and, once the
    /// report is built, the Windows records it read.
    /// </summary>
    private sealed class ReportSources {
      public Hardware.Stress.StressRunRecord[]? Runs { get; init; }
      public Hardware.Stress.StressCertificate[]? Certificates { get; init; }
      public Hardware.Stress.BenchmarkResult[]? Benchmarks { get; init; }
      public List<WindowsErrorRecord>? WindowsErrors { get; set; }
      public string? WindowsErrorsProblem { get; set; }
    }

    /// <summary>Call on the UI thread.</summary>
    private ReportSources CaptureReportSources() {
      Hardware.Stress.StressService? service = stress;
      return new ReportSources {
        Runs = service == null ? null : new List<Hardware.Stress.StressRunRecord>(service.RunHistory).ToArray(),
        Certificates = service == null ? null : new List<Hardware.Stress.StressCertificate>(service.Certificates).ToArray(),
        Benchmarks = service == null ? null : new List<Hardware.Stress.BenchmarkResult>(service.BenchmarkHistory).ToArray()
      };
    }

    /// <summary>A fresh health report from sources captured on the UI thread; safe on another thread.</summary>
    private HealthReport BuildHealthReport(ReportSources sources) {
      Hardware.Health.CoolingReport? cooling = TryGet(DiagnosticsExport.CoolingReport, "Cooling health");
      Hardware.Health.DriveWearReport? wear = TryGet(DiagnosticsExport.DriveWearReport, "Drive wear");
      Hardware.Health.ThrottleReport? throttling = TryGet(DiagnosticsExport.ThrottleReport, "Throttling log");
      System.Threading.Tasks.Task<CheckExtras> extras = System.Threading.Tasks.Task.Run(() => GatherCheckExtras(cooling));
      Hardware.Energy.EnergyReport? energyReport = null;
      try {
        energyReport = energy?.Report();
      } catch (Exception ex) {
        NonFatalErrors.Report("Energy", ex);
      }
      Hardware.LowLevel.PawnIoSetupStatus? pawn = null;
      try {
        pawn = PawnIoStatusSource();
      } catch (Exception ex) {
        NonFatalErrors.Report("PawnIO status", ex);
      }
      (InventoryReport inventory, List<CoverageRow> coverage, List<BatteryFacts> batteries) = poller.RunLocked(() => (
        InventoryBuilder.Build(computer, new InventoryOptions { DriveWear = wear, PawnIo = pawn }),
        SensorCoverage.Build(computer, energyReport, HardwareAccess.Tier),
        BatteryFacts.Read(computer)));
      DateTime since = DateTime.UtcNow.AddDays(-30);
      (List<WindowsErrorRecord> errors, string? problem) = WindowsErrorLog.Read(since);
      sources.WindowsErrors = problem != null && errors.Count == 0 ? null : errors;
      sources.WindowsErrorsProblem = problem;
      CheckExtras more = extras.Result;
      lastFanWear = more.FanWear;
      return HealthReportBuilder.Build(new HealthReportInput {
        AppVersion = HealthReportBuilder.CurrentVersion(),
        Inventory = inventory,
        Coverage = coverage,
        Cooling = cooling,
        DriveWear = wear,
        Throttling = throttling,
        Energy = energyReport,
        Batteries = batteries,
        Runs = sources.Runs,
        Certificates = sources.Certificates,
        Benchmarks = sources.Benchmarks,
        WindowsErrors = problem != null && errors.Count == 0 ? null : errors,
        WindowsErrorsProblem = problem,
        DoctorItems = DoctorItemsForReport(),
        ExtraItems = more.Items,
        HistorySinceUtc = more.HistorySinceUtc
      });
    }

    /// <summary>The health report's image, drawn on the UI thread.</summary>
    private static bool WriteHealthImage(HealthReport report, string path) {
      return HealthReportImage.Save(report, path);
    }

    private bool healthReportRunning;

    /// <summary>
    /// A fresh health report built on the thread pool from sources captured
    /// here on the UI thread (it reads the Windows logs; see MakeHealthReport).
    /// </summary>
    private System.Threading.Tasks.Task<HealthReport> BuildHealthReportAsync() {
      ReportSources sources = CaptureReportSources();
      return System.Threading.Tasks.Task.Run(() => BuildHealthReport(sources));
    }

    /// <summary>
    /// Builds the report on the thread pool: it reads the Windows logs twice
    /// (errors, and the PC doctor's crash events when its analysis is older
    /// than ten minutes), a few seconds on a busy PC, which froze the window.
    /// The image is drawn and the files saved back on the UI thread.
    /// </summary>
    private async void MakeHealthReport() {
      if (healthReportRunning)
        return;
      healthReportRunning = true;
      HealthReport report;
      (string Json, string Html, string? Png) files;
      try {
        UseWaitCursor = true;
        report = await BuildHealthReportAsync();
        if (IsDisposed)
          return;
        files = report.Save(ReportsFolder, DateTime.Now, WriteHealthImage);
      } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
        if (!IsDisposed)
          ReportFailed("PC health report", ex);
        return;
      } finally {
        healthReportRunning = false;
        if (!IsDisposed)
          UseWaitCursor = false;
      }
      ShowHealthReportResult(report, files);
    }

    private void ShowHealthReportResult(HealthReport report, (string Json, string Html, string? Png) files) {
      Theme t = uiTheme;
      Severity state = report.Overall == HealthVerdict.Problem ? Severity.Hot
        : report.Overall == HealthVerdict.Watch ? Severity.Warm : Severity.Normal;
      using (MessageSheet sheet = new MessageSheet(t, Tr("PC health report"), Tr("Saved with a checksum. Every verdict lists its evidence, " +
        "how sure it is and what it cannot tell."))) {
        sheet.Lamp(HealthReport.VerdictText(report.Overall), state, report.OverallText, report.Overall != HealthVerdict.NotEnoughData);
        List<FactList.Item> items = new List<FactList.Item>();
        foreach (HealthItem item in report.Items) {
          Color dot = item.Verdict == HealthVerdict.Good ? t.Signal : item.Verdict == HealthVerdict.Watch ? t.Warm
            : item.Verdict == HealthVerdict.Problem ? t.Hot : t.TextTertiary;
          items.Add(new FactList.Item(item.Name, item.Headline, dot, HealthReport.VerdictText(item.Verdict)));
        }
        sheet.Facts(items);
        List<(string, string)> list = new List<(string, string)> { (Tr("Report (web page)"), files.Html) };
        if (files.Png != null)
          list.Add((Tr("Image, for a listing or a message"), files.Png));
        list.Add((Tr("Data with checksum (JSON)"), files.Json));
        sheet.Files(Tr("Files"), list.ToArray());
        sheet.Button(Tr("Done"), ButtonKind.Primary, DialogResult.OK);
        sheet.Button(Tr("Compare…"), ButtonKind.Secondary, DialogResult.Retry);
        if (sheet.Ask(ReportOwner) == DialogResult.Retry)
          CompareHealthReports();
      }
    }

    // ---- comparison -----------------------------------------------------------------------

    private async void CompareHealthReports() {
      if (healthReportRunning)
        return;
      List<(HealthReport Report, string Path)> saved = HealthReport.List(ReportsFolder);
      List<object?> picked;
      using (ReportPickDialog picker = new ReportPickDialog(uiTheme, saved)) {
        picker.OpenFile = path => {
          try {
            return (HealthReport.Load(path), path);
          } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException) {
            ModernMessage.Show(picker, Tr("Compare health reports"), TrF("This file is not a PC health report that can be read: {0}", ex.Message),
              Tr("Not opened"), Severity.Warm);
            return null;
          }
        };
        if (picker.ShowDialog(ReportOwner) != DialogResult.OK)
          return;
        picked = picker.Picked;
      }
      if (picked.Count != 2 || healthReportRunning)
        return;
      HealthReport[] reports = new HealthReport[2];
      healthReportRunning = true;
      try {
        UseWaitCursor = true;
        for (int i = 0; i < 2; i++)
          reports[i] = picked[i] == ReportPickDialog.NowTag ? Sealed(await BuildHealthReportAsync())
            : HealthReport.Load((string)picked[i]!);
      } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
        if (!IsDisposed)
          ReportFailed("Compare health reports", ex);
        return;
      } finally {
        healthReportRunning = false;
        if (!IsDisposed)
          UseWaitCursor = false;
      }
      if (IsDisposed)
        return;
      ReportComparison comparison = ReportComparison.Compare(reports[0], reports[1]);
      using (ComparisonDialog dialog = new ComparisonDialog(uiTheme, comparison)) {
        dialog.SaveRequested = c => SaveComparison(dialog, c);
        dialog.ShowDialog(ReportOwner);
      }
    }

    private static HealthReport Sealed(HealthReport report) {
      report.Seal();
      return report;
    }

    private void SaveComparison(IWin32Window owner, ReportComparison comparison) {
      using (SaveFileDialog dialog = new SaveFileDialog {
        Title = Tr("Save the comparison"),
        FileName = "OHM-report-comparison-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture),
        Filter = Tr("Web page (*.html)|*.html"),
        DefaultExt = "html",
        AddExtension = true,
        InitialDirectory = ReportsFolder
      }) {
        if (dialog.ShowDialog(owner) != DialogResult.OK)
          return;
        try {
          File.WriteAllText(dialog.FileName, comparison.ToHtml(), new UTF8Encoding(false));
          ShellLauncher.OpenFile(dialog.FileName);
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
          ModernMessage.Show(owner, Tr("Comparison"), TrF("The page could not be saved: {0}", ex.Message), Tr("Not saved"), Severity.Hot);
        }
      }
    }

    // ---- diagnostic bundle ----------------------------------------------------------------

    internal static List<BundlePart> BundleParts() {
      return new List<BundlePart> {
        new BundlePart(DiagnosticBundle.Inventory, Tr("Hardware report"), Tr("Every part with its spec sheet (HTML and CSV)."), true),
        new BundlePart(DiagnosticBundle.Health, Tr("PC health report"), Tr("Verdicts with evidence, coverage, tests (HTML and JSON)."), true),
        new BundlePart(DiagnosticBundle.History, Tr("Sensor history"), Tr("Readings of the last 24 hours as a CSV file."), false),
        new BundlePart(DiagnosticBundle.Tests, Tr("Benchmarks and test history"), Tr("Benchmark, storage speed and stability test results."), true),
        new BundlePart(DiagnosticBundle.Certificates, Tr("Certificates"), Tr("Stability certificates with their checksums."), true),
        new BundlePart(DiagnosticBundle.WindowsErrors, Tr("Windows hardware errors"),
          Tr("WHEA records, unexpected restarts (Kernel-Power 41) and stop errors of the last 30 days."), true),
        new BundlePart(DiagnosticBundle.ApplicationLog, Tr("Application log"), Tr("What OHM Bench did and any errors, scrubbed."), true),
        new BundlePart(DiagnosticBundle.ExportForAi, Tr("Export for AI"), Tr("Every sensor with automatic findings, as Markdown and JSON."), false)
      };
    }

    /// <summary>The files of one bundle part. Runs on the UI thread.</summary>
    private IReadOnlyList<BundleFile> CollectBundlePart(string id, int historyChoice) {
      switch (id) {
        case DiagnosticBundle.Inventory: {
          // The bundle is for maintainers: in English.
          InventoryReport inventory = BuildInventory(false, true);
          using (Translations.Scope(Catalog.English)) {
            return new[] { new BundleFile("hardware-report.html", inventory.ToHtml()), new BundleFile("hardware-report.csv", inventory.ToCsv()) };
          }
        }
        case DiagnosticBundle.Health: {
          HealthReport report = Sealed(BuildHealthReport());
          return new[] { new BundleFile("health-report.html", report.ToHtml()), new BundleFile("health-report.json", report.ToJson()) };
        }
        case DiagnosticBundle.History: {
          List<ISensor> sensors = poller.RunLocked(() => HistorySensors(historyChoice));
          string csv = poller.RunLocked(() => DiagnosticBundle.SensorHistoryCsv(sensors));
          return new[] { new BundleFile("sensor-history/sensors.csv", csv) };
        }
        case DiagnosticBundle.Tests:
          return DiagnosticBundle.DataFiles(AppDataPaths.Root, "tests/", Hardware.Stress.StressService.HistoryFileName,
            Hardware.Stress.StressService.RunHistoryFileName);
        case DiagnosticBundle.Certificates:
          return DiagnosticBundle.DataFiles(Path.Combine(AppDataPaths.Root, Hardware.Stress.StressService.CertificatesFolder),
            "certificates/", "OHM-*.json", "OHM-*.html");
        case DiagnosticBundle.WindowsErrors: {
          using (Translations.Scope(Catalog.English)) {
            DateTime since = DateTime.UtcNow.AddDays(-30);
            (List<WindowsErrorRecord> records, string? problem) = WindowsErrorLog.Read(since);
            return new[] { new BundleFile("windows-errors.txt", WindowsErrorLog.ToText(records, since, problem)) };
          }
        }
        case DiagnosticBundle.ApplicationLog:
          ApplicationLog.Flush();
          return DiagnosticBundle.ScrubbedLog(ApplicationLog.FilePath ?? Path.Combine(ApplicationLog.DefaultDirectory, ApplicationLog.FileName),
            PrivacyFilter.Current);
        case DiagnosticBundle.ExportForAi: {
          DiagnosticSnapshot snapshot = poller.RunLocked(() => DiagnosticSnapshot.Capture(computer, new DiagnosticCaptureOptions {
            ApplicationName = "OHM Bench",
            // The bundle has its own hardware report; the long text report adds nothing to it.
            IncludeReport = false,
            RecentAlerts = alerts.GetRecentAlerts(),
            Cooling = TryGet(DiagnosticsExport.CoolingReport, "Cooling health"),
            DriveWear = TryGet(DiagnosticsExport.DriveWearReport, "Drive wear"),
            Throttling = TryGet(DiagnosticsExport.ThrottleReport, "Throttling log"),
            NetworkUsage = TryGet(DiagnosticsExport.NetworkUsageReport, "Network data usage"),
            StressMarkdown = TryGet(DiagnosticsExport.StressSummary, "Stress tests")
          }));
          // The writers scrub every value with the snapshot's privacy filter
          // (PrivacyFilter.Current). Scrubbing the serialized JSON text instead
          // would miss paths, whose backslashes are escaped there.
          return new[] {
            new BundleFile("export-for-ai/diagnostics.md", DiagnosticMarkdownWriter.ToMarkdown(snapshot)),
            new BundleFile("export-for-ai/diagnostics.json", Encoding.UTF8.GetString(DiagnosticJsonWriter.ToUtf8Bytes(snapshot)))
          };
        }
      }
      return Array.Empty<BundleFile>();
    }

    /// <summary>The sensors whose history goes in: key readings, the logged ones, or all.</summary>
    private List<ISensor> HistorySensors(int choice) {
      HashSet<string>? logged = null;
      if (choice == 1) {
        List<string> ids = IntegrationDefaults.ParseIdentifiers(settings.GetValue("logSensors.sensors", ""));
        if (ids.Count > 0)
          logged = new HashSet<string>(ids, StringComparer.Ordinal);
      }
      List<ISensor> list = new List<ISensor>();
      computer.Accept(new SensorVisitor(sensor => {
        if (choice == 2 || (choice == 1 && (logged == null || logged.Contains(sensor.Identifier.ToString())))) {
          list.Add(sensor);
          return;
        }
        if (choice != 0)
          return;
        bool key = sensor.SensorType == SensorType.Temperature || sensor.SensorType == SensorType.Power ||
          sensor.SensorType == SensorType.Fan ||
          (sensor.SensorType == SensorType.Load && (sensor.DefaultName.Contains("Total") || sensor.DefaultName == "GPU Core" || sensor.DefaultName == "Memory")) ||
          (sensor.SensorType == SensorType.Clock && (sensor.DefaultName == "GPU Core" || sensor.DefaultName.StartsWith("P-Core #1", StringComparison.Ordinal) ||
            sensor.DefaultName == "CPU Core #1"));
        if (key && !sensor.IsDefaultHidden)
          list.Add(sensor);
      }));
      return list;
    }

    private void ShowDiagnosticBundle() {
      try {
        using (BundleDialog dialog = new BundleDialog(uiTheme, BundleParts(), CollectBundlePart)) {
          dialog.SaveRequested = files => SaveDiagnosticBundle(dialog, files);
          dialog.ShowDialog(ReportOwner);
        }
      } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
        ReportFailed("Diagnostic bundle", ex);
      }
    }

    private void SaveDiagnosticBundle(Form owner, List<BundleFile> files) {
      using (SaveFileDialog dialog = new SaveFileDialog {
        Title = Tr("Save the diagnostic bundle"),
        FileName = DiagnosticBundle.FileName(DateTime.Now),
        Filter = Tr("ZIP archive (*.zip)|*.zip"),
        DefaultExt = "zip",
        AddExtension = true,
        InitialDirectory = DocumentsReports
      }) {
        try {
          Directory.CreateDirectory(DocumentsReports);
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        }
        if (dialog.ShowDialog(owner) != DialogResult.OK)
          return;
        List<BundleFile> written;
        try {
          written = DiagnosticBundle.Write(dialog.FileName, files, HealthReportBuilder.CurrentVersion(), DateTime.UtcNow);
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException) {
          ModernMessage.Show(owner, Tr("Diagnostic bundle"), TrF("The ZIP could not be saved: {0}", ex.Message), Tr("Not saved"), Severity.Hot);
          return;
        }
        owner.DialogResult = DialogResult.OK;
        owner.Close();
        long size = 0;
        try {
          size = new FileInfo(dialog.FileName).Length;
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        }
        using (MessageSheet sheet = new MessageSheet(uiTheme, Tr("Diagnostic bundle saved"),
          string.Format(CultureInfo.CurrentCulture, TrNFormat(written.Count, "{0} file, {1}. Its README lists what is inside. Nothing was sent anywhere.",
            "{0} files, {1}. Its README lists what is inside. Nothing was sent anywhere."), written.Count, DiagnosticBundle.Size(size)))) {
          sheet.Files(Tr("File"), (Tr("Diagnostic bundle"), dialog.FileName));
          sheet.Button(Tr("Done"), ButtonKind.Primary, DialogResult.OK);
          sheet.Ask(ReportOwner);
        }
      }
    }

    private void ReportFailed(string caption, Exception ex) {
      NonFatalErrors.Report(caption, ex);
      try {
        ModernMessage.Show(ReportOwner, Tr(caption), TrF("It could not be made: {0}", ex.Message), Tr("Not made"), Severity.Hot);
      } catch (Exception) {
        // Nothing more can be done without a working message box.
      }
    }
  }
}
