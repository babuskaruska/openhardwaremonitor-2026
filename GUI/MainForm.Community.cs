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
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.LowLevel;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Reports;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The 1.0.1 trust features in the application:
  /// <list type="bullet">
  /// <item>Help verify your hardware (⋯ menu, Settings › Trust and privacy):
  /// a minute's sensor sample with the anonymous hardware report, shown in
  /// full, saved or opened as a prefilled GitHub issue only on a click.</item>
  /// <item>Check my PC (overview header, Health page, ⋯ menu): the health
  /// report plus live checks, off the UI thread, as a result sheet.</item>
  /// <item>Before and after maintenance (Health page, ⋯ menu): a snapshot
  /// and a new cooling baseline, then the comparison card.</item>
  /// <item>Lighter in the tray (MainForm.TrayLight.cs).</item>
  /// </list>
  /// </summary>
  partial class MainForm {

    /// <summary>How long the hardware verification reads the sensors.</summary>
    internal const int VerificationSeconds = 60;
    /// <summary>The after card is shown for this long after the work.</summary>
    private const int MaintenanceCardDays = 90;

    private MaintenanceLog maintenanceLog = new MaintenanceLog();
    private HealthActionsBlock? healthActions;
    private MaintenanceCard? maintenanceCard;
    private bool pcCheckRunning;

    private static string MaintenancePath => AppDataPaths.Combine(MaintenanceLog.FileName);

    /// <summary>Called from InitializePages, once the pages exist.</summary>
    private void InitializeCommunity() {
      InitializeTrayLight(); // MainForm.TrayLight.cs

      overview.ShowCheckButton = true;
      overview.CheckRequested += delegate { RunPcCheck(); };

      maintenanceLog = MaintenanceLog.Load(MaintenancePathSafe(), out string? problem);
      if (problem != null)
        ApplicationLog.Warning("Maintenance records: " + problem);

      if (healthPage == null)
        return;
      healthActions = new HealthActionsBlock();
      healthActions.CheckClicked += delegate { RunPcCheck(); };
      healthActions.MaintenanceClicked += delegate { StartMaintenance(); };
      maintenanceCard = new MaintenanceCard();
      maintenanceCard.CompareClicked += delegate { CompareMaintenanceReports(); };
      maintenanceCard.HideClicked += delegate { HideMaintenanceCard(); };
      healthPage.VisibleChanged += delegate {
        if (healthPage.Visible)
          RefreshCommunityBlocks();
      };
      RefreshCommunityBlocks();
    }

    private static string MaintenancePathSafe() {
      try {
        return MaintenancePath;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) {
        return Path.Combine(Path.GetTempPath(), MaintenanceLog.FileName);
      }
    }

    /// <summary>Called from ShowMoreMenu: the care group (Check my PC leads the menu on its own).</summary>
    private void AddCommunityMenuItems(ContextMenuStrip menu) {
      menu.Items.Add(new ToolStripMenuItem(Tr("I am about to clean / repaste / change a fan…"), null, delegate { StartMaintenance(); }));
      menu.Items.Add(new ToolStripMenuItem(VerifyHardwareDialog.Title + "…", null, delegate { ShowHardwareVerification(); }));
      menu.Items.Add(new ToolStripMenuItem(SupportDialog.Title + "…", null, delegate { ShowSupport(); }));
    }

    /// <summary>Settings › Trust and privacy: Help verify your hardware.</summary>
    private void BuildVerifySettings(SettingsPanel page) {
      SettingsSection verify = page.AddSection(VerifyHardwareDialog.Title,
        "Physically verified support for more processors, graphics cards and boards comes from reports like yours.");
      verify.AddButton("Hardware verification",
        "Reads every sensor for a minute and shows the full anonymous report: parts, sensors with their lowest, average and " +
        "highest value, access and version. Nothing is sent: you save it, or open a prefilled report on GitHub yourself.",
        "Start", ShowHardwareVerification);
      verify.KeywordsForLastRow("community verify github issue report sensors support");
      verify.AddButton(SupportDialog.Title, "Each part of this PC: what it reads, whether that is verified on a real PC or " +
        "only recognised, and what needs PawnIO or administrator rights.", "Show", ShowSupport);
      verify.KeywordsForLastRow("supported hardware verified recognised pawnio administrator chip");
      verify.AddButton("Supported hardware", "Which hardware is verified on a real PC and which is only recognised.", "Open",
        () => ShellLauncher.OpenUrl(CommunityLinks.HardwareListUrl));
    }

    // ---- Help verify your hardware ------------------------------------------------------

    private VerificationFacts CaptureVerificationFacts() {
      PawnIoSetupStatus? pawn = null;
      try {
        pawn = PawnIoStatusSource();
      } catch (Exception ex) {
        NonFatalErrors.Report("PawnIO status", ex);
      }
      return new VerificationFacts {
        AppVersion = HealthReportBuilder.CurrentVersion(),
        Tier = HardwareAccess.Tier,
        Elevated = isElevated,
        PawnIoInstalled = pawn?.DriverInstalled == true,
        PawnIoVersion = pawn?.DriverInstalled == true ? pawn.DriverVersion : null
      };
    }

    private void ShowHardwareVerification() {
      VerifyHardwareDialog? dialog = null;
      System.Windows.Forms.Timer? timer = null;
      try {
        Cursor.Current = Cursors.WaitCursor;
        InventoryReport inventory = BuildInventory(false);
        VerificationFacts facts = CaptureVerificationFacts();
        Hardware.Energy.EnergyReport? energyReport = null;
        try {
          energyReport = energy?.Report();
        } catch (Exception ex) {
          NonFatalErrors.Report("Energy", ex);
        }
        List<CoverageRow> coverage = poller.RunLocked(() => SensorCoverage.Build(computer, energyReport, HardwareAccess.Tier));
        SensorSampler sampler = new SensorSampler();
        poller.RunLocked(() => sampler.Observe(computer));
        Stopwatch clock = Stopwatch.StartNew();
        HardwareVerificationReport report = HardwareVerificationReport.Build(inventory, coverage, sampler, facts, null, DateTime.UtcNow);
        string? savedPath = null;

        dialog = new VerifyHardwareDialog(uiTheme);
        VerifyHardwareDialog d = dialog;
        d.ShowProgress(0, VerificationSeconds, report.ToText());
        timer = new System.Windows.Forms.Timer { Interval = 1000 };
        System.Windows.Forms.Timer t = timer;
        t.Tick += delegate {
          if (d.IsDisposed)
            return;
          poller.RunLocked(() => sampler.Observe(computer));
          int seconds = (int)Math.Min(VerificationSeconds, Math.Round(clock.Elapsed.TotalSeconds));
          if (seconds >= VerificationSeconds) {
            t.Stop();
            report = HardwareVerificationReport.Build(inventory, coverage, sampler, facts, null, DateTime.UtcNow);
            d.ShowReport(report.ToText(), report.SensorCount, report.Parts.Count);
          } else {
            d.ShowProgress(seconds, VerificationSeconds, "");
          }
        };
        d.SaveRequested = () => {
          string? path = SaveVerification(d, report);
          if (path == null)
            return;
          savedPath = path;
          d.ShowResult(Tr("Saved"), TrF("{0}. Attach this file to the report on GitHub for the full sensor list.", MessageSheet.DisplayPath(path)));
        };
        d.CopyRequested = () => {
          DiagnosticsExport.TryCopyToClipboard(report.ToText());
          d.ShowResult(Tr("Copied"), Tr("The whole report is on the clipboard."));
        };
        d.OpenIssueRequested = () => {
          string url = report.IssueUrl();
          if (!CommunityLinks.IsTrusted(url) || !ShellLauncher.OpenUrl(url)) {
            d.ShowResult(Tr("The browser could not be opened"),
              TrF("Open {0} and choose Hardware report; attach the saved file.", CommunityLinks.NewIssueUrl), true);
            return;
          }
          d.ShowResult(Tr("A new report opened in your browser"), savedPath == null
            ? Tr("Check the fields and add what was right or wrong. Save the report here and attach the file for the " +
              "full sensor list. Nothing is posted until you post it.")
            : Tr("Check the fields and add what was right or wrong. Attach the file you saved for the full sensor list. " +
              "Nothing is posted until you post it."));
        };
        d.FormClosed += delegate { t.Stop(); };
        Cursor.Current = Cursors.Default;
        t.Start();
        d.ShowDialog(ReportOwner);
      } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
        ReportFailed(VerifyHardwareDialog.Title, ex);
      } finally {
        Cursor.Current = Cursors.Default;
        timer?.Dispose();
        dialog?.Dispose();
      }
    }

    private string? SaveVerification(IWin32Window owner, HardwareVerificationReport report) {
      using (SaveFileDialog dialog = new SaveFileDialog {
        Title = Tr("Save the hardware verification report"),
        FileName = HardwareVerificationReport.FileName(DateTime.Now),
        Filter = Tr("Text (*.txt)|*.txt|Markdown (*.md)|*.md"),
        DefaultExt = "txt",
        AddExtension = true,
        InitialDirectory = DocumentsReports
      }) {
        try {
          Directory.CreateDirectory(DocumentsReports);
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        }
        if (dialog.ShowDialog(owner) != DialogResult.OK)
          return null;
        try {
          File.WriteAllText(dialog.FileName, report.ToText().Replace("\n", "\r\n"), new UTF8Encoding(false));
          return dialog.FileName;
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
          ModernMessage.Show(owner, VerifyHardwareDialog.Title, TrF("The report could not be saved: {0}", ex.Message), Tr("Not saved"), Severity.Hot);
          return null;
        }
      }
    }

    // ---- Check my PC ----------------------------------------------------------------------

    private void SetPcCheckBusy(bool busy) {
      pcCheckRunning = busy;
      overview.CheckBusy = busy;
      if (healthActions != null)
        healthActions.CheckBusy = busy;
    }

    /// <summary>The health report and the live checks, off the UI thread; then the result sheet.</summary>
    private async void RunPcCheck() {
      if (pcCheckRunning)
        return;
      SetPcCheckBusy(true);
      Stopwatch clock = Stopwatch.StartNew();
      PcCheckResult result;
      HealthReport? report = null;
      try {
        ReportSources sources = CaptureReportSources();
        VerificationFacts facts = CaptureVerificationFacts();
        bool elevated = isElevated;
        (result, report) = await Task.Run(() => {
          HealthReport? built = null;
          try {
            built = BuildHealthReport(sources);
          } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
            NonFatalErrors.Report("Check my PC: health report", ex);
          }
          PcLiveSnapshot live = poller.RunLocked(() => PcLiveSnapshot.Capture(computer));
          PcCheckResult r = PcCheck.Run(new PcCheckInput {
            NowUtc = DateTime.UtcNow,
            Report = built,
            Cooling = TryGet(DiagnosticsExport.CoolingReport, "Cooling health"),
            Throttling = TryGet(DiagnosticsExport.ThrottleReport, "Throttling log"),
            DriveWear = TryGet(DiagnosticsExport.DriveWearReport, "Drive wear"),
            Live = live,
            WindowsErrors = sources.WindowsErrors,
            WindowsErrorsProblem = sources.WindowsErrorsProblem,
            BootUtc = DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64),
            Tier = facts.Tier,
            PawnIoInstalled = facts.PawnIoInstalled,
            PawnIoVersion = facts.PawnIoVersion,
            Elevated = elevated
          });
          return (r, built);
        });
        result.Milliseconds = clock.Elapsed.TotalMilliseconds;
        ApplicationLog.Info("Check my PC took " + result.Milliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms: " +
          result.Count(PcCheckGroup.NeedsAttention).ToString(CultureInfo.InvariantCulture) + " need attention, " +
          result.Count(PcCheckGroup.Fine).ToString(CultureInfo.InvariantCulture) + " fine, " +
          result.Count(PcCheckGroup.NotMeasured).ToString(CultureInfo.InvariantCulture) + " not measured.");
      } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
        SetPcCheckBusy(false);
        ReportFailed(PcCheckDialog.Title, ex);
        return;
      }
      SetPcCheckBusy(false);
      if (IsDisposed)
        return;
      PcCheckItem? picked;
      bool save;
      using (PcCheckDialog dialog = new PcCheckDialog(uiTheme, result)) {
        dialog.ShowDialog(ReportOwner);
        picked = dialog.Picked;
        save = dialog.SaveReportRequested;
      }
      if (save && report != null)
        SaveCheckedReport(report);
      else if (picked != null)
        OpenCheckLink(picked);
    }

    private void SaveCheckedReport(HealthReport report) {
      (string Json, string Html, string? Png) files;
      try {
        Cursor.Current = Cursors.WaitCursor;
        files = report.Save(ReportsFolder, DateTime.Now, WriteHealthImage);
      } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
        ReportFailed("PC health report", ex);
        return;
      } finally {
        Cursor.Current = Cursors.Default;
      }
      ShowHealthReportResult(report, files);
    }

    private void OpenCheckLink(PcCheckItem item) {
      switch (item.Link) {
        case PcCheckLink.Health:
          ShowHealthPage(item.LinkTarget);
          break;
        case PcCheckLink.HealthDrives:
          ShowHealthPage(null);
          healthPage?.RevealDrives();
          break;
        case PcCheckLink.Test:
          if (testPage != null && Array.IndexOf(pages, testPage) >= 0)
            ShowPage(Array.IndexOf(pages, testPage));
          break;
        case PcCheckLink.Energy:
          ShowEnergyPage();
          break;
        case PcCheckLink.Access:
          ShowSettings(SettingsCategories.Access);
          break;
      }
    }

    // ---- before and after maintenance -----------------------------------------------------

    private async void StartMaintenance() {
      if (healthReportRunning)
        return;
      MaintenanceKind kind;
      string? note;
      using (MaintenanceDialog dialog = new MaintenanceDialog(uiTheme)) {
        if (dialog.ShowDialog(ReportOwner) != DialogResult.OK)
          return;
        kind = dialog.Kind;
        note = dialog.Note;
      }
      HealthReport report;
      (string Json, string Html, string? Png) files;
      MaintenanceRecord record;
      healthReportRunning = true;
      try {
        UseWaitCursor = true;
        // In this order: the report and the cooling figures describe the PC
        // before the new baseline is set. The report reads the Windows logs:
        // on the thread pool.
        report = await BuildHealthReportAsync();
        if (IsDisposed)
          return;
        files = report.Save(ReportsFolder, DateTime.Now, WriteHealthImage);
        CoolingReport? cooling = coolingHealth != null ? FreshCoolingReport(coolingHealth) : null;
        record = MaintenanceRecord.Capture(kind, note, cooling, DateTime.UtcNow, DateTime.Now.Date, Path.GetFileName(files.Json));
        coolingHealth?.SetBaseline(null, MaintenanceRecord.BaselineNote(kind, note));
        maintenanceLog.Add(record);
        maintenanceLog.Save(MaintenancePathSafe());
        string kindText;
        using (Translations.Scope(Catalog.English))
          kindText = MaintenanceRecord.KindText(kind);
        ApplicationLog.Info("Before maintenance: snapshot saved (" + kindText + ", " +
          record.Before.Count.ToString(CultureInfo.InvariantCulture) + " cooling figures); a new cooling baseline starts tomorrow.");
      } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
        if (!IsDisposed)
          ReportFailed(MaintenanceDialog.Title, ex);
        return;
      } finally {
        healthReportRunning = false;
        if (!IsDisposed)
          UseWaitCursor = false;
      }
      RefreshCommunityBlocks();
      using (MessageSheet sheet = new MessageSheet(uiTheme, Tr("Snapshot saved"),
        kind switch {
          MaintenanceKind.Clean => Tr("Go ahead with the cleaning. OHM Bench keeps learning in the background."),
          MaintenanceKind.Repaste => Tr("Go ahead with the new thermal paste. OHM Bench keeps learning in the background."),
          MaintenanceKind.Fan => Tr("Go ahead with the fan change. OHM Bench keeps learning in the background."),
          _ => Tr("Go ahead with the maintenance. OHM Bench keeps learning in the background.")
        })) {
        sheet.Lamp(Tr("Saved"), Severity.Normal, record.Before.Count > 0
          ? TrN(MaintenanceComparison.RequiredDays,
            "How warm each part runs now is kept with a PC health report. From tomorrow cooling health learns the new normal, " +
            "and the Health page compares the same loads once there are {0} days of readings.",
            "How warm each part runs now is kept with a PC health report. From tomorrow cooling health learns the new normal, " +
            "and the Health page compares the same loads once there are {0} days of readings.")
          : Tr("A PC health report is kept. Cooling health has no steady temperatures from before yet, so the Health page " +
            "can only show the new normal, not the change."));
        sheet.Files(Tr("Files"), (Tr("PC health report, before"), files.Html));
        sheet.Button(Tr("Done"), ButtonKind.Primary, DialogResult.OK);
        sheet.Button(Tr("Health page"), ButtonKind.Secondary, DialogResult.Retry);
        if (sheet.Ask(ReportOwner) == DialogResult.Retry)
          ShowHealthPage(null);
      }
    }

    /// <summary>The record the after card shows, or null.</summary>
    private MaintenanceRecord? CurrentMaintenance() {
      MaintenanceRecord? record = maintenanceLog.Latest;
      if (record == null || record.Dismissed || (DateTime.UtcNow - record.CreatedUtc).TotalDays > MaintenanceCardDays)
        return null;
      return record;
    }

    private string? BeforeReportPath(MaintenanceRecord record) {
      if (string.IsNullOrEmpty(record.ReportFile))
        return null;
      string path = Path.Combine(ReportsFolder, Path.GetFileName(record.ReportFile));
      return File.Exists(path) ? path : null;
    }

    /// <summary>Puts Check my PC and the maintenance card on the Health page. UI thread.</summary>
    private void RefreshCommunityBlocks() {
      if (healthPage == null || healthActions == null || maintenanceCard == null)
        return;
      List<HealthBlock> blocks = new List<HealthBlock> { EnsureReliabilityBlock(), healthActions };
      MaintenanceRecord? record = CurrentMaintenance();
      if (record != null) {
        try {
          CoolingReport? cooling = coolingHealth != null && (coolingLoad == null || coolingLoad.IsCompleted)
            ? FreshCoolingReport(coolingHealth) : null;
          maintenanceCard.CanCompare = BeforeReportPath(record) != null;
          maintenanceCard.Bind(MaintenanceComparison.Compare(record, cooling), DateTime.Now);
          blocks.Add(maintenanceCard);
        } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
          NonFatalErrors.Report("Maintenance card", ex);
        }
      }
      healthPage.SetTopBlocks(blocks);
    }

    private void HideMaintenanceCard() {
      MaintenanceRecord? record = CurrentMaintenance();
      if (record == null)
        return;
      record.Dismissed = true;
      try {
        maintenanceLog.Save(MaintenancePathSafe());
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        NonFatalErrors.Report("Maintenance records", ex);
      }
      RefreshCommunityBlocks();
    }

    /// <summary>The before report against a fresh one, in the report comparison.</summary>
    private async void CompareMaintenanceReports() {
      MaintenanceRecord? record = CurrentMaintenance();
      string? path = record == null ? null : BeforeReportPath(record);
      if (path == null || healthReportRunning)
        return;
      ReportComparison comparison;
      healthReportRunning = true;
      try {
        UseWaitCursor = true;
        HealthReport before = HealthReport.Load(path);
        comparison = ReportComparison.Compare(before, Sealed(await BuildHealthReportAsync()));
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
      using (ComparisonDialog dialog = new ComparisonDialog(uiTheme, comparison)) {
        dialog.SaveRequested = c => SaveComparison(dialog, c);
        dialog.ShowDialog(ReportOwner);
      }
    }
  }
}
