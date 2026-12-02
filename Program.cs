/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Threading;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI;
using OpenHardwareMonitor.Hardware.FanSafety;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Utilities;

namespace OpenHardwareMonitor {
  public static class Program {

    // Per-session. Two copies would fight over the same settings file, the
    // same tray icons and the same web server port, and autostart plus a
    // manual launch is an easy way to end up with two.
    private const string SingleInstanceMutexName =
      @"Local\OpenHardwareMonitor.SingleInstance";

    /// <summary>Whether this start belongs to a freshly installed update.</summary>
    internal static PendingUpdateState PendingUpdate { get; private set; }

    [STAThread]
    public static void Main(string[] args) {
      // Windows DLLs from System32 only, never from the application folder.
      Hardware.SystemLibraries.UseSystem32For(typeof(Program).Assembly);
      // The fan watchdog (FanWatchdog): no window, no single-instance lock,
      // no session marker; it only writes to the application log.
      if (Array.IndexOf(args, FanWatchdog.LaunchFlag) >= 0) {
        Environment.ExitCode = FanWatchdog.MainLaunch(args);
        return;
      }
      if (Array.IndexOf(args, FanWatchdog.CommandLineFlag) >= 0) {
        ApplicationLog.Open();
        try {
          Environment.ExitCode = FanWatchdog.Main(args);
        } finally {
          ApplicationLog.Close();
        }
        return;
      }
      // Setup's uninstaller turning Start with Windows off: no window, no
      // single-instance lock (the running copy has been closed by then).
      if (Array.IndexOf(args, ElevatedStartup.UninstallFlag) >= 0) {
        ApplicationLog.Open();
        try {
          Environment.ExitCode = StartupManager.RemoveForUninstall();
        } finally {
          ApplicationLog.Close();
        }
        return;
      }
      // Before anything else, so that a problem during start-up leaves a trace.
      ApplicationLog.Open();
      try {
        Run(args);
      } finally {
        ApplicationLog.Close();
      }
    }

    private static void Run(string[] args) {
      #if !DEBUG
        Application.ThreadException +=
          new ThreadExceptionEventHandler(Application_ThreadException);
        Application.SetUnhandledExceptionMode(
          UnhandledExceptionMode.CatchException);

        AppDomain.CurrentDomain.UnhandledException +=
          new UnhandledExceptionEventHandler(CurrentDomain_UnhandledException);
      #endif
      System.Threading.Tasks.TaskScheduler.UnobservedTaskException +=
        TaskScheduler_UnobservedTaskException;

      // The former startup checks - that the .NET Framework 4.5 was installed
      // and that the dependency DLLs sat next to the executable - are gone.
      // Neither is meaningful on .NET 10, and the second one broke single-file
      // publishing, where those DLLs are bundled into the executable.

      // A copy with its own data folder (OHM_DATA_DIR, used by tests) is a
      // separate instance.
      using (Mutex mutex = new Mutex(true,
        SingleInstanceMutexName + AppDataPaths.InstanceSuffix, out bool createdNew)) {
        // A restart (for example as administrator) waits for the previous
        // instance to finish closing instead of giving up straight away.
        if (!createdNew && !WaitForPreviousInstance(args, mutex)) {
          ApplicationLog.Info("Another instance is already running, so this one exits.");
          SignalRunningInstance();
          return;
        }
        // 1.1.3 renamed the data folder. Here, with the lock held, no other
        // copy uses the old one (the lock's name did not change).
        MoveDataFolder();
        CreateShowSignal();
        LogStart();
        // Test switches for the fan watchdog (--debug-freeze-...); off unless given.
        FanSafetyDebug.Configure(FanSafetyDebug.Parse(args), DateTime.UtcNow);

        // A backup chosen under Settings › Data and backup › Restore is put
        // in place now, before anything reads the settings or the data files.
        ApplyPendingRestore();

        // A new version that keeps failing to start is replaced by the
        // previous one, which then starts instead.
        if (RollBackFailedUpdate())
          return;

        // A downloaded update installs here, before anything else starts.
        if (AutomaticUpdates.InstallStagedAndRestart())
          return;

        // Crash-loop detection and safe mode (--safe, Shift held, or
        // repeated problems), before any hardware or integration starts.
        SessionMarker session = BeginSession(args);
        currentSession = session;

        // Both of these must precede creating any window. DPI awareness is
        // declared here rather than in the manifest so the WinForms runtime
        // can scale correctly per monitor.
        // The language (Settings › General) is fixed for the session, before
        // any text is made.
        ApplyLanguage();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        // Before the colour mode, and never fatal. SetColorMode waits for
        // Windows to confirm the change and pumps messages while it waits;
        // when the answer does not come at once, that pump creates WinForms'
        // first (hidden) window, and this call then refuses to run. With the
        // colour mode first, such a start ended in a crash report.
        try {
          Application.SetCompatibleTextRenderingDefault(false);
        } catch (InvalidOperationException) {
          // false is the default already; nothing is lost
        }
        Application.SetColorMode(ReadColorMode());

        using (MainForm form = new MainForm()) {
          form.FormClosed += delegate(object sender, FormClosedEventArgs e) {
            Application.Exit();
          };
          Application.Run();
        }

        // A clean exit: the next start is not counted as a problem.
        if (!crashed)
          session.EndClean();
        GC.KeepAlive(mutex);
      }
    }

    // Set when the application ends because of an error, so the exit is not
    // counted as clean.
    private static volatile bool crashed;

    private static SessionMarker currentSession;

    /// <summary>
    /// Windows is shutting down or signing out. The process may be ended
    /// before Main gets to mark the exit clean, and a restart or two (after
    /// Windows updates, a driver installation) would then count as crashes
    /// and start the next session in safe mode. Called once everything is
    /// closed and saved.
    /// </summary>
    internal static void SessionEndedCleanly() {
      if (!crashed)
        currentSession?.EndClean();
    }

    private const string ShowSignalName = @"Local\OpenHardwareMonitor.ShowWindow";

    /// <summary>
    /// Set by a second copy that was started while this one runs (usually
    /// from the shortcut, while the window sits in the tray): the main window
    /// shows itself. Null when the signal could not be created.
    /// </summary>
    internal static EventWaitHandle ShowSignal { get; private set; }

    private static void CreateShowSignal() {
      try {
        ShowSignal = new EventWaitHandle(false, EventResetMode.AutoReset,
          ShowSignalName + AppDataPaths.InstanceSuffix);
      } catch (Exception) {
        // Without it a second start exits without a word, as before.
      }
    }

    private static void SignalRunningInstance() {
      try {
        if (EventWaitHandle.TryOpenExisting(ShowSignalName + AppDataPaths.InstanceSuffix,
          out EventWaitHandle signal))
          using (signal)
            signal.Set();
      } catch (Exception) {
        // The running copy has other rights or is just closing.
      }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    private static bool ShiftHeld() {
      try {
        return (GetAsyncKeyState(0x10) & 0x8000) != 0;
      } catch (Exception) {
        return false;
      }
    }

    /// <summary>
    /// Writes this session's marker and decides on safe mode: asked for with
    /// --safe or by holding Shift, or after repeated unclean starts.
    /// </summary>
    private static SessionMarker BeginSession(string[] args) {
      SessionMarker session = new SessionMarker(AppDataPaths.Root);
      SessionCheck check = session.Begin();
      SafeModeReason reason = SafeModeReason.None;
      if (Array.Exists(args, a => string.Equals(a, SafeMode.CommandLineFlag, StringComparison.OrdinalIgnoreCase)))
        reason = SafeModeReason.CommandLine;
      else if (ShiftHeld())
        reason = SafeModeReason.ShiftKey;
      else if (check.ShouldStartSafe)
        reason = SafeModeReason.RepeatedProblems;
      if (reason != SafeModeReason.None) {
        SafeMode.Activate(reason, check.RecentUncleanStarts, check.GroupsOpenAtCrash);
        ApplicationLog.Warning("Safe mode: " + SafeMode.DescribeReason() + "; " + SafeMode.DescribeOff() +
          " are off for this session (" + check.RecentUncleanStarts + " unclean starts in the last " +
          (int)SessionMarker.Window.TotalMinutes + " minutes).");
      } else if (check.PreviousUnclean) {
        ApplicationLog.Warning("The previous session did not close properly.");
      }
      SafeMode.GroupOpening = session.GroupOpening;
      // Fans left under software control by a session that ended badly are
      // handed back first, and saved fan settings wait (FanSafetyStartup).
      FanStartup = FanSafetyStartup.Check(AppDataPaths.Root, check.PreviousUnclean, ReadApplySavedFanSettings);
      return session;
    }

    /// <summary>What the start decided about fans left under control by the last session.</summary>
    internal static FanStartupDecision FanStartup { get; private set; } = FanStartupDecision.Nothing;

    /// <summary>Settings › Fan control › "Use saved fan settings after a crash".</summary>
    private static bool ReadApplySavedFanSettings() {
      PersistentSettings settings = new PersistentSettings();
      settings.Load(MainForm.GetConfigurationPath());
      return settings.GetValue(FanSafetyStartup.ApplySavedKey, "false") == "true";
    }

    /// <summary>What a restore applied at this start did, for a notice in the window; null if none.</summary>
    internal static DataRestoreResult RestoreResult { get; private set; }

    /// <summary>
    /// Moves %LOCALAPPDATA%\OpenHardwareMonitor to OHMBench once (see
    /// <see cref="DataFolderMove"/>). The log, the only file open so far, is
    /// closed for the move and opened again in the folder now in use.
    /// </summary>
    private static void MoveDataFolder() {
      if (AppDataPaths.Mode != DataFolderMode.Standard || !string.Equals(System.IO.Path.GetFileName(
        AppDataPaths.Root), AppDataPaths.LegacyFolderName, StringComparison.OrdinalIgnoreCase))
        return;
      string from = AppDataPaths.Root;
      DataFolderMoveResult result;
      string problem;
      ApplicationLog.Close();
      try {
        result = DataFolderMove.RunForThisUser(out problem);
      } finally {
        ApplicationLog.Open();
      }
      if (result == DataFolderMoveResult.Moved)
        ApplicationLog.Info("Data folder moved from " + from + " to " + AppDataPaths.Root + " (new name from 1.1.3).");
      else if (result == DataFolderMoveResult.Failed)
        ApplicationLog.Warning("The data folder " + from + " could not be moved to its new name this time, so it " +
          "stays in use; the next start tries again. " + problem);
    }

    /// <summary>Puts a staged backup in place; see <see cref="DataBackup"/>.</summary>
    private static void ApplyPendingRestore() {
      try {
        RestoreResult = DataBackup.ApplyPending(AppDataPaths.Root, DateTime.Now);
        if (RestoreResult != null)
          ApplicationLog.Info("Restored " + RestoreResult.Restored + " files from a backup" +
            (RestoreResult.SafetyFolder != null ? "; the replaced files are in " + RestoreResult.SafetyFolder : "") + ".");
      } catch (Exception ex) {
        // The staged files stay and the next start tries again; the
        // application itself must start either way.
        ApplicationLog.Error("Restoring a backup failed.", ex);
      }
    }

    /// <summary>
    /// Counts this start if an update awaits confirmation, and restores the
    /// previous version when the new one has failed to start too often.
    /// True when the restored version was started and this process should exit.
    /// </summary>
    private static bool RollBackFailedUpdate() {
      string executable = System.Environment.ProcessPath;
      if (executable == null || !string.Equals(System.IO.Path.GetFileName(executable),
        UpdateInstaller.ExecutableName, StringComparison.OrdinalIgnoreCase))
        return false;
      PendingUpdate = UpdateInstaller.CheckPendingUpdate(executable);
      if (PendingUpdate != PendingUpdateState.RolledBack)
        return false;
      ApplicationLog.Warning("Version " + Application.ProductVersion + " failed to start " +
        UpdateInstaller.MaxUnconfirmedStarts + " times, so the previous version was restored.");
      try {
        PersistentSettings settings = new PersistentSettings();
        string configuration = MainForm.GetConfigurationPath();
        settings.Load(configuration);
        UpdateInstaller.RememberFailedVersion(settings, Application.ProductVersion);
        settings.Save(configuration);
      } catch (Exception) {
        // The restored version may offer the failed one again; nothing worse.
      }
      try {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(executable,
          "--wait-for-pid " + System.Environment.ProcessId) {
          UseShellExecute = false,
          WorkingDirectory = System.IO.Path.GetDirectoryName(executable) ?? ""
        });
      } catch (Exception ex) {
        ApplicationLog.Warning("The restored version could not be started: " + ex.Message);
      }
      return true;
    }

    /// <summary>
    /// With --wait-for-pid N, waits for that process to exit and then for
    /// the single-instance lock. Returns false when it cannot be taken.
    /// </summary>
    private static bool WaitForPreviousInstance(string[] args, Mutex mutex) {
      int index = Array.IndexOf(args, "--wait-for-pid");
      if (index < 0)
        return false;
      if (index + 1 < args.Length && int.TryParse(args[index + 1], out int pid)) {
        try {
          using (System.Diagnostics.Process previous =
            System.Diagnostics.Process.GetProcessById(pid))
            previous.WaitForExit(15000);
        } catch (ArgumentException) {
          // Already gone.
        }
      }
      try {
        return mutex.WaitOne(15000);
      } catch (AbandonedMutexException) {
        return true;
      }
    }

    /// <summary>
    /// The theme chosen under Options > Theme. It has to be read here, before
    /// MainForm exists, because WinForms applies the colour mode to windows as
    /// they are created; that is also why a change takes effect on restart.
    /// 0 = follow Windows (the default), 1 = light, 2 = dark.
    /// </summary>
    /// <summary>
    /// The language chosen under Settings › General: English unless the user
    /// picked another. Applies from the start, like the theme.
    /// </summary>
    private static void ApplyLanguage() {
      try {
        PersistentSettings settings = new PersistentSettings();
        settings.Load(MainForm.GetConfigurationPath());
        Localization.Catalog used = Localization.Translations.Use(
          settings.GetValue(Localization.Translations.SettingKey, "en"));
        if (!used.IsSource)
          ApplicationLog.Info("Interface language: " + used.Name + ".");
      } catch (Exception) {
        // An unreadable settings file must not prevent startup; English stays.
      }
    }

    private static SystemColorMode ReadColorMode() {
      try {
        PersistentSettings settings = new PersistentSettings();
        settings.Load(MainForm.GetConfigurationPath());
        // Style and accent (Settings > Appearance) apply from the start too.
        GUI.Modern.Theme.Configure((GUI.Modern.ThemeStyle)settings.GetValue(GUI.Modern.ThemeSettings.StyleKey, 0),
          (GUI.Modern.AccentColor)settings.GetValue(GUI.Modern.ThemeSettings.AccentKey, 0));
        if (GUI.Modern.Theme.ActiveStyle == GUI.Modern.ThemeStyle.UltraDark)
          return SystemColorMode.Dark;
        switch (settings.GetValue("theme", 0)) {
          case 1: return SystemColorMode.Classic;
          case 2: return SystemColorMode.Dark;
        }
      } catch (Exception) {
        // An unreadable settings file must not prevent startup.
      }
      return SystemColorMode.System;
    }

    // From the process start time, not a static Stopwatch: without a static
    // constructor the runtime may create static fields on first use, which
    // was only at exit, so every run logged an uptime of zero.
    private static TimeSpan ProcessUptime() {
      using (System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess())
        return DateTime.Now - process.StartTime;
    }

    /// <summary>Sensor access is logged once the hardware is open (see SensorPoller).</summary>
    private static void LogStart() {
      EnvironmentFacts facts = EnvironmentFacts.Capture();
      ApplicationLog.Info("OHM Bench " + facts.ApplicationVersion + " started on " +
        facts.Windows + ", " + facts.Architecture + ", " +
        (facts.IsElevated == true ? "as administrator." : "not as administrator."));
      Application.ApplicationExit += delegate {
        ApplicationLog.Info("OHM Bench stopped after " +
          EnvironmentFacts.FormatDuration(ProcessUptime()) + ".");
      };
    }

    private static void ReportException(Exception e) {
      // Writes the report to disk before anything is shown.
      CrashReporter.Report(e);
    }

    // An exception on the UI thread leaves the process intact, so the user
    // may keep monitoring (and fan control) running instead of losing both.
    public static void Application_ThreadException(object sender,
      ThreadExceptionEventArgs e)
    {
      bool keepRunning = false;
      try {
        keepRunning = CrashReporter.Report(e.Exception, true);
      } catch {
      } finally {
        if (!keepRunning) {
          crashed = true;
          Application.Exit();
        }
      }
    }

    // A faulted task nobody awaited. .NET does not end the process for it,
    // but it is a bug worth a log entry with its stack trace.
    private static void TaskScheduler_UnobservedTaskException(object sender,
      System.Threading.Tasks.UnobservedTaskExceptionEventArgs e)
    {
      NonFatalErrors.Report("A background task", e.Exception);
      e.SetObserved();
    }

    public static void CurrentDomain_UnhandledException(object sender,
      UnhandledExceptionEventArgs args)
    {
      crashed = true;
      try {
        Exception e = args.ExceptionObject as Exception;
        if (e != null)
          ReportException(e);
      } catch {
      } finally {
        Environment.Exit(0);
      }
    }
  }
}
