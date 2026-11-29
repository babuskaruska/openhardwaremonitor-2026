/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Utilities;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// "Install updates automatically" in the interface. The policy lives in
  /// <see cref="AutoUpdater"/>; this part stages a release when the update
  /// check finds one, says so once, and installs it when the window closes.
  /// Installing at start-up happens in <see cref="AutomaticUpdates"/>, before
  /// any window exists.
  /// </summary>
  partial class MainForm {

    private AutoUpdater? autoUpdater;
    private SemanticVersion? announcedStaged;
    private bool restartingAsAdministrator;

    /// <summary>Called from InitializeMaintenance, after the update checker exists.</summary>
    private void InitializeAutoUpdate() {
      string? executable = InstallableExecutable;
      if (executable == null)
        return;
      autoUpdater = new AutoUpdater(settings, Application.ProductVersion, executable);
      updateChecker.StateChanged += delegate {
        if (!UiThread.Redirect(StageAvailableUpdate))
          StageAvailableUpdate();
      };
      FormClosed += InstallStagedUpdateOnExit;
      // A release found in an earlier session.
      System.Threading.SynchronizationContext.Current?.Post(_ => StageAvailableUpdate(), null);
    }

    private bool AutoInstallEnabled {
      get { return autoUpdater != null && autoUpdater.Enabled; }
    }

    private void SetAutoInstall(bool enabled) {
      if (autoUpdater == null)
        return;
      autoUpdater.Enabled = enabled;
      if (enabled)
        StageAvailableUpdate();
      else
        autoUpdater.CleanUp();
      settingsPage?.RefreshValues();
    }

    /// <summary>Downloads an available release in the background when automatic installation is on.</summary>
    private async void StageAvailableUpdate() {
      try {
        AutoUpdater? updater = autoUpdater;
        ReleaseInfo? update = AvailableUpdate;
        if (updater == null || update == null || !updater.Enabled || installingUpdate || IsDisposed)
          return;
        StagedUpdate? staged = await updater.StageAsync(update, updateCancellation.Token);
        if (IsDisposed)
          return;
        if (settingsPage != null && settingsPage.Visible)
          settingsPage.RefreshValues();
        if (staged == null || staged.Version.Equals(announcedStaged))
          return;
        announcedStaged = staged.Version;
        string page = staged.PageUrl;
        systemTray.ShowNotification("Open Hardware Monitor " + staged.Tag + " is ready",
          "It installs when you exit or restart Open Hardware Monitor. Click for what is new.",
          ToolTipIcon.Info, () => ShellLauncher.OpenUrl(page));
      } catch (Exception ex) {
        // An update must never take the application down.
        ApplicationLog.Error("Preparing an automatic update failed.", ex);
      }
    }

    /// <summary>The quiet moment: the user is closing the application anyway.</summary>
    private void InstallStagedUpdateOnExit(object? sender, FormClosedEventArgs e) {
      AutoUpdater? updater = autoUpdater;
      // A restart as administrator has already started this version again;
      // that copy installs the update itself when it starts.
      if (updater == null || installingUpdate || restartingAsAdministrator)
        return;
      // While Windows shuts down, a process that takes too long is ended,
      // possibly between the two renames, which would leave no program file.
      // The next start installs the update before any window instead.
      if (e.CloseReason == CloseReason.WindowsShutDown)
        return;
      try {
        StagedUpdate? staged = updater.TakeForInstall();
        if (staged == null)
          return;
        // Remember the attempt even though the configuration was already saved.
        try {
          settings.Save(GetConfigurationPath());
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        }
        DataBackup.CreateSafetyBackup(AppDataPaths.Root, Application.ProductVersion, DateTimeOffset.Now);
        updater.Install(staged);
      } catch (UpdateInstallException ex) {
        ApplicationLog.Warning("Automatic update on exit failed: " + ex.Message);
      } catch (Exception ex) {
        ApplicationLog.Error("Automatic update on exit failed.", ex);
      }
    }

    /// <summary>A line for Settings › Updates when automatic installation has news, else null.</summary>
    private string? DescribeAutoUpdate() {
      AutoUpdater? updater = autoUpdater;
      if (updater == null || !updater.Enabled)
        return null;
      if (updater.IsStaging)
        return "Downloading the new version in the background…";
      StagedUpdate? staged = updater.Staged;
      if (staged != null)
        return "Version " + staged.Version + " is downloaded and verified. It installs when you " +
          "exit or restart Open Hardware Monitor.";
      return updater.LastProblem;
    }
  }

  /// <summary>
  /// Installs a staged update when Open Hardware Monitor starts, before the
  /// window, the hardware or the sensor thread exist, then starts the new
  /// version and lets this one exit. The quickest and quietest moment.
  /// </summary>
  internal static class AutomaticUpdates {

    /// <summary>True when the new version was started and this process should exit.</summary>
    public static bool InstallStagedAndRestart() {
      try {
        string? executable = Environment.ProcessPath;
        if (executable == null || !string.Equals(Path.GetFileName(executable),
          UpdateInstaller.ExecutableName, StringComparison.OrdinalIgnoreCase))
          return false;
        if (!File.Exists(executable + AutoUpdater.MarkerSuffix))
          return false;

        string configuration = MainForm.GetConfigurationPath();
        PersistentSettings settings = new PersistentSettings();
        settings.Load(configuration);
        AutoUpdater updater = new AutoUpdater(settings, Application.ProductVersion, executable);
        updater.CleanUp();
        StagedUpdate? staged = updater.TakeForInstall();
        if (staged == null)
          return false;
        settings.Save(configuration);
        DataBackup.CreateSafetyBackup(AppDataPaths.Root, Application.ProductVersion, DateTimeOffset.Now);
        updater.Install(staged);
        Process.Start(new ProcessStartInfo(executable,
          AutoUpdater.RestartArguments(Environment.ProcessId)) {
          UseShellExecute = false,
          WorkingDirectory = Path.GetDirectoryName(executable) ?? ""
        });
        ApplicationLog.Info("Automatic update: started version " + staged.Version + ".");
        return true;
      } catch (Exception ex) {
        // Whatever happened, this version still starts normally.
        ApplicationLog.Warning("Automatic update at start-up failed: " + ex.Message);
        return false;
      }
    }
  }
}
