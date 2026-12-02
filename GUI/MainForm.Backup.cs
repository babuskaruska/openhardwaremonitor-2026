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
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Settings › Data and backup: the data folder, backing up and restoring
  /// the settings and everything learned (<see cref="DataBackup"/>), and
  /// deleting what each feature learned.
  /// </summary>
  partial class MainForm {

    private bool backupBusy;

    private static string ShortPath(string path) {
      return path.Replace(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "%LOCALAPPDATA%", StringComparison.OrdinalIgnoreCase);
    }

    private void BuildDataSettings(SettingsPanel page) {
      SettingsSection backup = page.AddSection("Back up and restore",
        "Settings and learned data in one file: for a new PC, a fresh Windows, or before trying something.");
      backup.AddButton("Back up settings and learned data", "Settings (with fan curves, alert rules and lighting " +
        "profiles), cooling health, energy, drive wear, network data, the throttling log and test results.",
        "Back up…", BackUpData, ButtonKind.Primary);
      backup.KeywordsForLastRow("backup export save zip migrate");
      backup.AddButton("Restore from a backup", "Replaces the files the backup holds and restarts. The files it " +
        "replaces are kept in Backups in the data folder.", "Restore…", RestoreData);
      backup.KeywordsForLastRow("import load zip");
      backup.AddButton("Restore waiting", "A backup is put in place the next time OHM Bench starts.",
        "Cancel", () => {
          DataBackup.CancelPending(AppDataPaths.Root);
          settingsPage?.RefreshValues();
        });
      backup.ShowLastRowWhen(() => DataBackup.HasPending(AppDataPaths.Root));

      SettingsSection learned = page.AddSection("Learned data",
        "What each feature learned on this PC. Deleting it starts that feature over; settings are kept.");
      if (coolingHealth != null)
        learned.AddButton("Cooling health", "Temperatures per load over weeks, and the baseline.", "Delete…",
          ResetCoolingData);
      if (energy != null)
        learned.AddButton("Energy", "Every hour, day and month of energy use.", "Delete…", DeleteEnergyData);
      if (driveWear != null)
        learned.AddButton("Drive wear", "Daily writes and health counters of each SSD.", "Delete…",
          ResetDriveWearData);
      if (throttleLog != null)
        learned.AddButton("Throttling log", "When and why the processor or graphics card was held back.", "Delete…",
          ResetThrottleLogData);
      if (networkUsage != null)
        learned.AddButton("Network data usage", "Downloads and uploads per day.", "Delete…", ResetNetworkUsageData);
      if (longHistory != null)
        learned.AddButton("Sensor history and timeline", "Up to a year of chosen sensors, and the timeline of " +
          "hardware changes, tests and problems.", "Delete…", DeleteLongHistoryData); // MainForm.LongHistory.cs

      SettingsSection folder = page.AddSection("Where things are kept",
        "Everything stays on this PC. Nothing is sent anywhere unless you send it yourself, such as a problem " +
        "report. Downloads are only update checks, exchange prices if you use them, and PawnIO modules when you " +
        "set them up.");
      folder.AddButton("Data folder", null, "Open folder", () => OpenFolder(AppDataPaths.Root),
        describe: DescribeDataFolder);
      folder.KeywordsForLastRow("appdata location files portable usb");
      folder.AddButton("Portable mode", "Keeps settings and data in a Data folder next to OpenHardwareMonitor.exe, " +
        "for example on a USB stick. Your data is copied there; the current folder is left as it is.",
        "Make portable…", MakePortable);
      folder.ShowLastRowWhen(() => AppDataPaths.Mode == DataFolderMode.Standard);
      folder.KeywordsForLastRow("portable usb stick copy move data folder");
      folder.AddButton("Crash reports", "Written when something goes wrong. They stay here until you attach one " +
        "to a report yourself.", "Open folder", () => OpenFolder(CrashReport.DefaultDirectory));
      folder.AddButton("Application log", "What OHM Bench did and when, for finding a problem.",
        "Open folder", () => OpenFolder(ApplicationLog.DefaultDirectory));
    }

    /// <summary>The data folder row: where, and in which mode.</summary>
    internal static string DescribeDataFolder() {
      switch (AppDataPaths.Mode) {
        case DataFolderMode.Portable:
          return TrF("Portable: {0}. To go back to {1}, exit, then delete portable.ini and move the Data folder away from the program.",
            AppDataPaths.Root, @"%LOCALAPPDATA%\OpenHardwareMonitor");
        case DataFolderMode.Overridden:
          return TrF("Chosen by {0}: {1}", AppDataPaths.OverrideVariable, AppDataPaths.Root);
        default:
          return TrF("Installed: {0}", ShortPath(AppDataPaths.Root));
      }
    }

    /// <summary>
    /// Copies the data next to the executable after a confirmation and a
    /// check that the folder is writable, then restarts in portable mode.
    /// </summary>
    private void MakePortable() {
      if (backupBusy)
        return;
      string exeDirectory = AppDataPaths.ExecutableDirectory;
      string source = AppDataPaths.Root;
      string? problem = PortableMode.Problem(exeDirectory, source);
      if (problem != null) {
        ModernMessage.Show(this, Tr("Portable mode"), problem, Tr("Not possible here"), Severity.Warm);
        return;
      }
      string target = AppDataPaths.PortableRoot(exeDirectory);
      if (!ModernMessage.Confirm(this, Tr("Make portable"),
        TrF("Your settings and learned data are copied to {0}, and OHM Bench restarts " +
        "and keeps everything there from now on. {1} is left as it is, so nothing is lost.", target, ShortPath(source)) +
        (startupManager != null && startupManager.Startup
          ? " " + (startupManager.ProtectedCopyFolder != null
            ? Tr("Start with Windows starts the copy in Program Files, which keeps its settings in the usual folder.")
            : Tr("Starting with Windows keeps starting this program file.")) : ""),
        Tr("Copy and restart")))
        return;
      backupBusy = true;
      try {
        SaveConfiguration();
        int copied = PortableMode.MakePortable(source, exeDirectory, DateTime.Now);
        ApplicationLog.Info("Portable mode: copied " + copied.ToString(CultureInfo.InvariantCulture) +
          " files to " + target + "; restarting.");
        if (StartNewInstance(false))
          Close();
        else
          ModernMessage.Show(this, Tr("Portable mode"), Tr("The data was copied. Exit OHM Bench and start it " +
            "again to use it."), Tr("Copied"), Severity.Normal);
      } catch (PortableModeException ex) {
        ModernMessage.Show(this, Tr("Portable mode"), ex.Message, Tr("Not changed"), Severity.Hot);
      } finally {
        backupBusy = false;
      }
    }

    /// <summary>Asks what goes in, where to save it, then writes it on a background thread.</summary>
    private async void BackUpData() {
      if (backupBusy)
        return;
      string root = AppDataPaths.Root;
      SaveConfiguration();
      List<string> names = DataBackup.CollectFiles(root);
      if (names.Count == 0) {
        ModernMessage.Show(this, Tr("Back up"), Tr("There is nothing to back up yet."));
        return;
      }
      long historyBytes = DataBackup.HistorySize(root);
      if (!BackupSheets.ConfirmBackup(this, uiTheme, names, historyBytes, out bool includeHistory))
        return;
      string path;
      using (SaveFileDialog dialog = new SaveFileDialog {
        Title = Tr("Back up settings and learned data"),
        Filter = Tr("Backup (*.zip)|*.zip"),
        FileName = DataBackup.SuggestedFileName(DateTime.Now),
        InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        OverwritePrompt = true
      }) {
        if (dialog.ShowDialog(this) != DialogResult.OK)
          return;
        path = dialog.FileName;
      }
      backupBusy = true;
      try {
        DataBackupManifest manifest = await Task.Run(() => {
          // The latest of what was learned, not the last periodic save.
          SaveLearnedData();
          return DataBackup.Create(root, path, Application.ProductVersion, DateTimeOffset.Now, includeHistory);
        });
        ApplicationLog.Info("Backed up " + manifest.Files.Count.ToString(CultureInfo.InvariantCulture) + " files.");
        using (MessageSheet sheet = new MessageSheet(uiTheme, Tr("Backup saved"),
          string.Format(CultureInfo.CurrentCulture, TrNFormat(manifest.Files.Count, "{0} files, {1} before compression.",
            "{0} files, {1} before compression."), manifest.Files.Count, BackupSheets.FormatSize(manifest.TotalSize)))) {
          sheet.Files(Tr("Backup"), (Tr("Backup file"), path));
          sheet.Button(Tr("Done"), ButtonKind.Primary, DialogResult.OK);
          sheet.Ask(this);
        }
      } catch (DataBackupException ex) {
        ModernMessage.Show(this, Tr("Back up"), ex.Message, Tr("Not saved"), Severity.Hot);
      } catch (Exception ex) {
        ApplicationLog.Error("Backing up failed.", ex);
        ModernMessage.Show(this, Tr("Back up"), TrF("The backup could not be written: {0}", ex.Message), Tr("Not saved"),
          Severity.Hot);
      } finally {
        backupBusy = false;
      }
    }

    /// <summary>Writes each history file now. Each service saves atomically under its own lock.</summary>
    private void SaveLearnedData() {
      try { coolingHealth?.Save(); } catch (Exception ex) { NonFatalErrors.Report("Backup", ex); }
      try { energy?.Save(); } catch (Exception ex) { NonFatalErrors.Report("Backup", ex); }
      try { driveWear?.Save(); } catch (Exception ex) { NonFatalErrors.Report("Backup", ex); }
      try { throttleLog?.Save(); } catch (Exception ex) { NonFatalErrors.Report("Backup", ex); }
      try { networkUsage?.Save(); } catch (Exception ex) { NonFatalErrors.Report("Backup", ex); }
      try { longHistory?.Flush(); } catch (Exception ex) { NonFatalErrors.Report("Backup", ex); }
      try { timeline?.Save(); } catch (Exception ex) { NonFatalErrors.Report("Backup", ex); }
    }

    /// <summary>Checks a backup, shows what it replaces, stages it and restarts.</summary>
    private async void RestoreData() {
      if (backupBusy)
        return;
      string path;
      using (OpenFileDialog dialog = new OpenFileDialog {
        Title = Tr("Restore from a backup"),
        Filter = Tr("Backup (*.zip)|*.zip"),
        InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
      }) {
        if (dialog.ShowDialog(this) != DialogResult.OK)
          return;
        path = dialog.FileName;
      }
      string root = AppDataPaths.Root;
      backupBusy = true;
      try {
        DataBackupManifest manifest = await Task.Run(() => DataBackup.Read(path));
        List<string> replaced = DataBackup.WouldReplace(manifest, root);
        if (!BackupSheets.ConfirmRestore(this, uiTheme, manifest, replaced, Application.ProductVersion))
          return;
        await Task.Run(() => DataBackup.Stage(path, root));
        ApplicationLog.Info("A backup with " + manifest.Files.Count.ToString(CultureInfo.InvariantCulture) +
          " files is staged; restarting to restore it.");
        if (StartNewInstance(false)) {
          Close();
        } else {
          settingsPage?.RefreshValues();
          ModernMessage.Show(this, Tr("Restore"), Tr("The backup is ready and is put in place the next time OHM " +
            "Bench starts. Exit it and start it again."), Tr("Waiting"), Severity.Warm);
        }
      } catch (DataBackupException ex) {
        ModernMessage.Show(this, Tr("Restore"), ex.Message, Tr("Not restored"), Severity.Hot);
      } catch (Exception ex) {
        ApplicationLog.Error("Restoring failed.", ex);
        ModernMessage.Show(this, Tr("Restore"), TrF("The backup could not be restored: {0}", ex.Message), Tr("Not restored"),
          Severity.Hot);
      } finally {
        backupBusy = false;
      }
    }

    /// <summary>After a restart that restored a backup: say so once.</summary>
    private void AnnounceRestore() {
      DataRestoreResult? result = Program.RestoreResult;
      if (result == null)
        return;
      systemTray.ShowNotification(Tr("Backup restored"),
        TrN(result.Restored, "{0} file was restored.", "{0} files were restored.") + (result.SafetyFolder != null
          ? " " + TrF("The files it replaced are in {0}.", ShortPath(result.SafetyFolder)) : ""),
        ToolTipIcon.Info, () => ShowSettings(SettingsCategories.Data));
    }
  }
}
