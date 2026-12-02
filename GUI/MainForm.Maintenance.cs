/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// What keeps a long-running installation understandable and current: the
  /// update check (notify only), "Report a problem", and application log
  /// entries for closing, sleep and sign-out.
  /// </summary>
  partial class MainForm {

    // The first automatic check waits until start-up has settled. After that
    // the timer only asks; UpdateChecker allows one request per 24 hours.
    private const int FirstUpdateCheckDelayMilliseconds = 30 * 1000;
    private const int UpdateTimerIntervalMilliseconds = 60 * 60 * 1000;
    // A new version that has run this long is trusted, and the previous one
    // it could roll back to is removed.
    private const int ConfirmUpdateDelayMilliseconds = 60 * 1000;

    private UpdateChecker updateChecker = null!;
    private System.Windows.Forms.Timer? updateTimer;
    private readonly CancellationTokenSource updateCancellation = new CancellationTokenSource();
    private SemanticVersion? announcedUpdate;

    /// <summary>
    /// Raised on the UI thread the first time in a session that a newer,
    /// not skipped release is known, including one found in an earlier
    /// session. Meant for an unobtrusive notification such as a tray balloon.
    /// </summary>
    internal event EventHandler<ReleaseInfo>? UpdateAvailable;

    /// <summary>The release to offer, or null. Read on the UI thread.</summary>
    internal ReleaseInfo? AvailableUpdate {
      get { return updateChecker?.AvailableUpdate; }
    }

    /// <summary>Called from InitializePages, before the settings page is built.</summary>
    private void InitializeMaintenance() {
      updateChecker = new UpdateChecker(settings, Application.ProductVersion);
      updateChecker.StateChanged += delegate {
        if (!UiThread.Redirect(OnUpdateStateChanged))
          OnUpdateStateChanged();
      };

      updateTimer = new System.Windows.Forms.Timer {
        Interval = FirstUpdateCheckDelayMilliseconds
      };
      updateTimer.Tick += delegate {
        updateTimer.Interval = UpdateTimerIntervalMilliseconds;
        // Never throws; the result arrives through StateChanged.
        _ = updateChecker.CheckIfDueAsync(updateCancellation.Token);
      };
      updateTimer.Start();

      SystemEvents.PowerModeChanged += LogPowerModeChanged;
      SystemEvents.SessionEnded += LogSessionEnded;
      FormClosing += LogClosing;
      FormClosed += delegate {
        updateTimer.Stop();
        updateTimer.Dispose();
        updateCancellation.Cancel();
        // Static events would keep the form alive.
        SystemEvents.PowerModeChanged -= LogPowerModeChanged;
        SystemEvents.SessionEnded -= LogSessionEnded;
      };

      // A newer release is announced once per session in the notification area;
      // clicking the notification opens Settings, where it can be installed.
      UpdateAvailable += (sender, update) => systemTray.ShowNotification(
        TrF("OHM Bench {0} is available", update.Tag),
        InstallableExecutable != null
          ? Tr("Click to install it from Settings › Updates.")
          : Tr("Click to see it in Settings › Updates."),
        ToolTipIcon.Info, ShowUpdateSettings);

      if (startupManager.Retargeted != null)
        ApplicationLog.Info("Start with Windows: the logon task now starts the protected copy in " +
          startupManager.ProtectedCopyFolder + " instead of " + startupManager.Retargeted + ".");
      // A test or portable copy never writes to Program Files by itself.
      if (startupManager.NeedsProtectedCopy && !StartupManager.IsTestCopy)
        _ = KeepProtectedCopyAsync(false, updateCancellation.Token);

      // Left behind by an update; its presence means this start is the new version.
      string? executable = InstallableExecutable;
      if (executable != null) {
        PendingUpdateState pending = Program.PendingUpdate;
        // Versions before 0.14 left only the ".old" file, without a marker.
        bool updated = pending == PendingUpdateState.FirstStart ||
          (pending == PendingUpdateState.None && File.Exists(executable + ".old"));
        UpdateInstaller.CleanUp(executable);
        // Safe mode hides the problems a new version may have, so it does not
        // count as proof that the update works (MainForm.SafeMode.cs).
        if (pending != PendingUpdateState.None && !SafeMode.IsActive)
          ConfirmUpdateLater(executable);
        if (updated) {
          ApplicationLog.Info("Updated to " + Application.ProductVersion + ".");
          // The click opens the highlights in the window (MainForm.Welcome.cs).
          SynchronizationContext.Current?.Post(_ => systemTray.ShowNotification(
            Tr("OHM Bench was updated"),
            TrF("You now have version {0}. Click for what is new.", updateChecker.RunningVersion),
            ToolTipIcon.Info, ShowWhatsNew), null);
        }
      }
      InitializeAutoUpdate();
      InitializeCrashContext();

      // Announce an update found in an earlier session once subscribers exist.
      SynchronizationContext.Current?.Post(_ => OnUpdateStateChanged(), null);
    }

    /// <summary>
    /// Once this version has run for a minute, it is kept: the previous
    /// version it could roll back to is removed.
    /// </summary>
    private void ConfirmUpdateLater(string executable) {
      System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer {
        Interval = ConfirmUpdateDelayMilliseconds
      };
      bool confirmed = false;
      System.Diagnostics.Stopwatch running = System.Diagnostics.Stopwatch.StartNew();
      void Confirm(string how) {
        if (confirmed)
          return;
        confirmed = true;
        UpdateInstaller.ConfirmUpdate(executable);
        ApplicationLog.Info("Version " + Application.ProductVersion + " " + how + "; the " +
          "previous version was removed.");
      }
      timer.Tick += delegate {
        timer.Stop();
        timer.Dispose();
        Confirm("runs normally");
      };
      FormClosed += delegate {
        timer.Dispose();
        // A normal close after a short run also proves the version works;
        // otherwise a few quick starts and closes would roll back a good
        // update. A crash never gets here.
        if (running.Elapsed >= TimeSpan.FromSeconds(10))
          Confirm("closed normally");
      };
      timer.Start();
    }

    /// <summary>The release page of the running version, for "what is new".</summary>
    private string ReleaseNotesUrl() {
      ReleaseInfo? latest = updateChecker.LatestRelease;
      SemanticVersion? running = updateChecker.RunningVersion;
      if (latest != null && running != null && latest.Version.CompareTo(running) == 0)
        return latest.PageUrl;
      return running != null
        ? UpdateChecker.ReleasesPageUrl + "/tag/v" + running.Core
        : UpdateChecker.ReleasesPageUrl;
    }

    private void OnUpdateStateChanged() {
      if (IsDisposed)
        return;
      if (settingsPage != null && settingsPage.Visible)
        settingsPage.RefreshValues();
      ReleaseInfo? update = AvailableUpdate;
      if (update != null && !update.Version.Equals(announcedUpdate)) {
        announcedUpdate = update.Version;
        UpdateAvailable?.Invoke(this, update);
      }
    }

    // ---- settings -----------------------------------------------------------------

    private void BuildUpdateSettings(SettingsPanel page) {
      SettingsSection updates = updatesSection = page.AddSection("New versions",
        "OHM Bench checks for new versions. It installs one when you choose Install, " +
        "or by itself when automatic installation is on.");
      updates.AddToggle("Check for updates", "Looks for a new release on GitHub once a day.",
        () => updateChecker.AutomaticChecks, value => updateChecker.AutomaticChecks = value);
      updates.AddToggle("Install updates automatically",
        "Downloads a new version in the background, checks its signature and the release's checksums " +
        "and installs it when you exit or restart OHM Bench. Nothing restarts while " +
        "you use it, and your settings stay as they are.",
        () => AutoInstallEnabled, SetAutoInstall,
        () => autoUpdater != null && updateChecker.AutomaticChecks);
      updates.AddInfo("Status", DescribeUpdateStatus);
      updates.AddButton("Check for a new version", null, "Check now",
        () => { _ = updateChecker.CheckNowAsync(updateCancellation.Token); });
      updates.AddButton("Install the new version",
        "Downloads it from GitHub, checks its signature and the release's checksums, replaces " +
        "this copy and restarts. Starting with Windows keeps working.",
        "Install", InstallAvailableUpdate, ButtonKind.Primary);
      updates.ShowLastRowWhen(() => AvailableUpdate != null && InstallableExecutable != null &&
        !installingUpdate);
      updates.AddButton("Release page", "What is new, and the files to download yourself.",
        "Open", OpenAvailableUpdate);
      updates.ShowLastRowWhen(() => AvailableUpdate != null);
      updates.AddButton("Skip this version",
        "No more reminders about this version. A later version is still shown.",
        "Skip", SkipAvailableUpdate);
      updates.ShowLastRowWhen(() => AvailableUpdate != null);
    }

    private string DescribeUpdateStatus() {
      UpdateChecker checker = updateChecker;
      if (installStatus != null)
        return installStatus;
      if (checker.IsChecking)
        return Tr("Checking…");

      string running = checker.RunningVersion?.ToString() ?? Application.ProductVersion;
      ReleaseInfo? update = checker.AvailableUpdate;
      if (update != null && unsignedUpdate != null && unsignedUpdate.Equals(update.Version))
        return Tr(UpdateSignature.NotSignedMessage) + " " +
          TrF("Version {0} is available, but it could not be verified. You have {1}.", update.Version, running);
      ReleaseInfo? latest = checker.LatestRelease;
      DateTimeOffset? lastCheck = checker.LastCheck;
      string status;
      if (update != null)
        status = TrF("Version {0} is available. You have {1}.", update.Version, running) +
          (DescribeAutoUpdate() is string auto ? " " + auto : "");
      else if (checker.LastError != null)
        status = TrF("The last check failed. {0}", Tr(checker.LastError));   // English in UpdateChecker (logged); display-keys
      else if (latest != null && UpdateChecker.IsNewer(latest.Version, checker.RunningVersion))
        status = TrF("You skipped version {0}. You have {1}.", latest.Version, running);
      else if (latest != null)
        status = TrF("You have the latest version, {0}.", running);
      else if (lastCheck.HasValue)
        status = TrF("No release information yet. You have version {0}.", running);
      else
        status = checker.AutomaticChecks ? TrF("Not checked yet. You have version {0}.", running)
          : TrF("Automatic checks are off. You have version {0}.", running);
      if (lastCheck.HasValue)
        status += " " + TrF("Last checked {0}.", FormatWhen(lastCheck.Value));
      return status;
    }

    private static string FormatWhen(DateTimeOffset time) {
      DateTime local = time.ToLocalTime().DateTime;
      string clock = local.ToString("t", CultureInfo.CurrentCulture);
      if (local.Date == DateTime.Today)
        return TrF("today at {0}", clock);
      if (local.Date == DateTime.Today.AddDays(-1))
        return TrF("yesterday at {0}", clock);
      return TrF("{0} at {1}", local.ToString("d", CultureInfo.CurrentCulture), clock);
    }

    private void OpenAvailableUpdate() {
      ReleaseInfo? update = AvailableUpdate;
      if (update == null)
        return;
      if (!ShellLauncher.OpenUrl(update.PageUrl))
        ModernMessage.Show(this, Tr("Updates"), TrF("The browser could not be opened. The new version " +
          "is at {0}", update.PageUrl));
    }

    private bool installingUpdate;
    private string? installStatus;
    /// <summary>The version whose signature was missing or wrong in this session.</summary>
    private SemanticVersion? unsignedUpdate;

    /// <summary>
    /// The executable an update can replace: the published single-file build.
    /// A development run through the dotnet host has none.
    /// </summary>
    private static string? InstallableExecutable {
      get {
        string? path = Environment.ProcessPath;
        return path != null && string.Equals(Path.GetFileName(path),
          UpdateInstaller.ExecutableName, StringComparison.OrdinalIgnoreCase) ? path : null;
      }
    }

    private void ShowUpdateSettings() {
      ShowSettings(SettingsCategories.Updates);
    }

    private SettingsSection? updatesSection;

    private void SetInstallStatus(string? status) {
      if (status == installStatus)
        return;
      installStatus = status;
      // Only the Updates rows: refreshing the whole page re-reads every
      // setting (Start with Windows, PawnIO), far too slow to do per percent.
      if (settingsPage != null && settingsPage.Visible) {
        if (updatesSection != null)
          updatesSection.RefreshValues();
        else
          settingsPage.RefreshValues();
      }
    }

    private async void InstallAvailableUpdate() {
      ReleaseInfo? update = AvailableUpdate;
      string? executable = InstallableExecutable;
      if (update == null || installingUpdate)
        return;
      if (executable == null) {
        OpenAvailableUpdate();
        return;
      }
      UpdateDialog.Choice choice;
      using (UpdateDialog dialog = new UpdateDialog(uiTheme, update,
        updateChecker.RunningVersion?.ToString() ?? Application.ProductVersion))
        choice = dialog.Ask(this);
      if (choice == UpdateDialog.Choice.ReleasePage) {
        OpenAvailableUpdate();
        return;
      }
      if (choice != UpdateDialog.Choice.Install)
        return;

      installingUpdate = true;
      string version = update.Version.ToString();
      SetInstallStatus(TrF("Downloading version {0}…", version));
      try {
        Progress<double> progress = new Progress<double>(share =>
          SetInstallStatus(TrF("Downloading version {0}… {1}", version,
            share.ToString("P0", CultureInfo.CurrentCulture))));
        string downloaded = await new UpdateInstaller(Application.ProductVersion)
          .DownloadAsync(update, executable, progress, updateCancellation.Token);
        SetInstallStatus(TrF("Installing version {0}…", version));
        SaveConfiguration();
        await System.Threading.Tasks.Task.Run(() => DataBackup.CreateSafetyBackup(AppDataPaths.Root, Application.ProductVersion,
          DateTimeOffset.Now));
        UpdateInstaller.Replace(downloaded, executable);
        ApplicationLog.Info("Installed version " + version + "; restarting.");
        try {
          // Started directly, so it keeps this process's rights. It waits
          // for this one to close before taking over.
          Process.Start(new ProcessStartInfo(executable, "--wait-for-pid " +
            Environment.ProcessId.ToString(CultureInfo.InvariantCulture)) {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? ""
          });
        } catch (Exception ex) {
          ModernMessage.Show(this, Tr("Install update"), TrF("Version {0} is installed, but " +
            "it could not be started: {1} Start OHM Bench again yourself.", version, ex.Message),
            Tr("Installed"), Severity.Warm);
        }
        Close();
      } catch (UpdateSignatureException ex) {
        // Not offered for download either: a release without a valid
        // signature may not be genuine.
        unsignedUpdate = update.Version;
        ApplicationLog.Warning("Update to " + version + " refused: " + ex.Message);
        if (!IsDisposed)
          ModernMessage.Show(this, Tr("The update was not installed"), Tr(ex.Message) +
            " " + Tr("This copy is unchanged."), Tr("OK"), Severity.Hot);
      } catch (UpdateInstallException ex) {
        ApplicationLog.Warning("Update to " + version + " failed: " + ex.Message);
        OfferReleasePage(ex.Message);
      } catch (OperationCanceledException) {
        // Closing.
      } catch (Exception ex) {
        // An update must never take the application down; this copy is unchanged.
        ApplicationLog.Error("Update to " + version + " failed.", ex);
        OfferReleasePage(TrF("Something unexpected went wrong: {0}\n\nThis version is unchanged.", ex.Message));
      } finally {
        installingUpdate = false;
        if (!IsDisposed)
          SetInstallStatus(null);
      }
    }

    private void OfferReleasePage(string problem) {
      if (IsDisposed)
        return;
      if (ModernMessage.Confirm(this, Tr("The update was not installed"), problem +
        "\n\n" + Tr("Open the release page to download the new version yourself?"), Tr("Open release page"),
        Tr("Not now")))
        OpenAvailableUpdate();
    }

    private void SkipAvailableUpdate() {
      ReleaseInfo? update = AvailableUpdate;
      if (update != null)
        updateChecker.SkipVersion(update);
    }

    // ---- ⋯ menu -----------------------------------------------------------------------

    /// <summary>An available update, at the top of the menu. Adds nothing otherwise.</summary>
    private void AddUpdateMenuItem(ContextMenuStrip menu) {
      ReleaseInfo? update = AvailableUpdate;
      if (update == null)
        return;
      menu.Items.Add(new ToolStripMenuItem(TrF("Version {0} is available", update.Version),
        null, delegate { ShowUpdateSettings(); }) {
        ToolTipText = Tr("Shows it in Settings › Updates, where it can be installed.")
      });
      menu.Items.Add(new ToolStripSeparator());
    }

    private ToolStripMenuItem CreateReportProblemMenuItem() {
      return new ToolStripMenuItem(Tr("Report a problem…"), null, delegate { ReportProblem(); });
    }

    private void ReportProblem() {
      ProblemReporter.Run(Visible ? this : null, computer, poller.Sync,
        alerts.GetRecentAlerts());
    }

    // ---- application log ----------------------------------------------------------

    private void LogClosing(object? sender, FormClosingEventArgs e) {
      string access = HardwareAccess.Tier == AccessTier.Deep
        ? "Deep (" + HardwareAccess.BackendName + ")" : "Base";
      ApplicationLog.Info("Closing (" + e.CloseReason + "). Sensor access: " + access +
        ". Last sensor update took " +
        poller.LastUpdateMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms.");
    }

    private static void LogPowerModeChanged(object? sender, PowerModeChangedEventArgs e) {
      if (e.Mode == PowerModes.Suspend) {
        ApplicationLog.Info("Windows is going to sleep.");
        ApplicationLog.Flush();
      } else if (e.Mode == PowerModes.Resume) {
        ApplicationLog.Info("Windows woke from sleep.");
      }
    }

    private static void LogSessionEnded(object? sender, SessionEndedEventArgs e) {
      ApplicationLog.Info(e.Reason == SessionEndReasons.Logoff
        ? "Windows is signing out." : "Windows is shutting down.");
      ApplicationLog.Flush();
    }
  }
}
