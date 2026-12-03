/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.TaskScheduler;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// "Run On Windows Startup".
  ///
  /// When running elevated, a Task Scheduler logon task is registered with the
  /// highest run level, so the application starts elevated at logon without a
  /// UAC prompt. That task only ever starts the protected copy in Program
  /// Files (see <see cref="ElevatedStartup"/> and <see cref="ProtectedCopy"/>);
  /// the main window makes or refreshes that copy afterwards
  /// (MainForm.StartupCopy.cs). Otherwise the per-user Run key is used, which
  /// starts this copy unelevated - still fully functional in the Base tier.
  /// </summary>
  public class StartupManager {

    private const string RegistryRun =
      @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RegistryValueName = "OHM Bench";
    // Its name up to 1.1.2; read, and replaced by the new one.
    private const string LegacyRegistryValueName = "OpenHardwareMonitor";

    private ElevatedStartup elevated;
    private ProtectedCopy protectedCopy;
    private bool startup;
    private bool isAvailable;

    /// <summary>
    /// Path of the running executable. Environment.ProcessPath is correct for
    /// both the apphost and single-file publishing.
    /// </summary>
    private static string ExecutablePath {
      get { return Environment.ProcessPath ?? Application.ExecutablePath; }
    }

    private static bool PathsEqual(string a, string b) {
      return ElevatedStartup.PathsEqual(a, b);
    }

    public static bool IsTestCopy {
      get {
        // A copy with its own data folder is a test run, and a portable copy
        // (on a USB stick, say) starts with Windows only when it is turned on
        // in that copy itself: neither takes Windows startup away from the
        // copy the user installed.
        return AppDataPaths.IsOverridden || AppDataPaths.IsPortable;
      }
    }

    /// <summary>The previous target when startup was moved to this copy, else null.</summary>
    public string Retargeted { get; private set; }

    /// <summary>
    /// True when the Run key should move from <paramref name="otherPath"/> to
    /// this executable: the other is Open Hardware Monitor and either gone or
    /// an older version. The Run key starts the program without administrator
    /// rights, so following another copy there gives nothing away.
    /// </summary>
    private static bool ShouldFollowRunKey(string otherPath) {
      try {
        if (IsTestCopy)
          return false;
        if (string.IsNullOrEmpty(otherPath) || PathsEqual(otherPath, ExecutablePath))
          return false;
        if (!UpdateInstaller.IsPublishedExecutable(ExecutablePath) ||
          !UpdateInstaller.IsPublishedExecutable(otherPath))
          return false;
        if (!File.Exists(otherPath))
          return true;
        Version mine = typeof(StartupManager).Assembly.GetName().Version;
        System.Diagnostics.FileVersionInfo info =
          System.Diagnostics.FileVersionInfo.GetVersionInfo(otherPath);
        Version theirs = new Version(info.FileMajorPart, info.FileMinorPart,
          info.FileBuildPart, info.FilePrivatePart);
        return mine != null && theirs < mine;
      } catch (Exception) {
        return false;
      }
    }

    private static bool IsAdministrator() {
      try {
        using (WindowsIdentity identity = WindowsIdentity.GetCurrent()) {
          return new WindowsPrincipal(identity)
            .IsInRole(WindowsBuiltInRole.Administrator);
        }
      } catch {
        return false;
      }
    }

    private static ProtectedCopy CreateProtectedCopy() {
      // The same version text the update check uses, so a beta finds its own tag.
      SemanticVersion.TryParse(Application.ProductVersion, out SemanticVersion release);
      return ProtectedCopy.CreateDefault(release, Application.ProductVersion);
    }

    /// <summary>
    /// <see cref="ElevatedStartup.UninstallFlag"/>: turns the elevated option
    /// off for setup's uninstaller. Returns the exit code: 0 done, 1 without
    /// administrator rights, 2 when Task Scheduler refused.
    /// </summary>
    public static int RemoveForUninstall() {
      if (Hardware.OperatingSystem.IsUnix)
        return 0;
      if (!IsAdministrator()) {
        ApplicationLog.Warning("Start with Windows: removing it for uninstall needs administrator rights.");
        return 1;
      }
      TaskSchedulerStore store = TaskSchedulerStore.TryConnect();
      if (store == null) {
        ApplicationLog.Warning("Start with Windows: Task Scheduler is not available to remove the task.");
        return 2;
      }
      try {
        ElevatedStartup.RemoveForUninstall(store, CreateProtectedCopy());
        ApplicationLog.Info("Start with Windows: turned off by the uninstaller.");
        return 0;
      } catch (Exception ex) when (ex is COMException || ex is UnauthorizedAccessException ||
        ex is IOException || ex is InvalidCastException || ex is ArgumentException) {
        ApplicationLog.Warning("Start with Windows: the uninstaller could not remove the task: " + ex.Message);
        return 2;
      }
    }

    /// <summary>The folder of the copy the elevated task starts, or null without one.</summary>
    public string ProtectedCopyFolder {
      get { return elevated == null ? null : protectedCopy.Directory; }
    }

    /// <summary>True when the elevated task is on and its copy is missing or older than this one.</summary>
    public bool NeedsProtectedCopy {
      get {
        try {
          return elevated != null && elevated.NeedsCopy;
        } catch (Exception) {
          return false;
        }
      }
    }

    /// <summary>True when the elevated task is on but has nothing to start yet.</summary>
    public bool ProtectedCopyMissing {
      get { return elevated != null && startup && !protectedCopy.Exists; }
    }

    /// <summary>
    /// Makes or refreshes the protected copy from this executable; see
    /// <see cref="ElevatedStartup.EnsureCopyAsync"/>. Runs off the calling thread.
    /// </summary>
    public Task<bool> EnsureProtectedCopyAsync(CancellationToken cancellationToken) {
      if (elevated == null)
        return Task.FromResult(false);
      return Task.Run(() => elevated.EnsureCopyAsync(cancellationToken), cancellationToken);
    }

    public StartupManager() {
      if (Hardware.OperatingSystem.IsUnix) {
        isAvailable = false;
        return;
      }

      if (IsAdministrator()) {
        TaskSchedulerStore store = TaskSchedulerStore.TryConnect();
        if (store != null) {
          protectedCopy = CreateProtectedCopy();
          SemanticVersion.TryParse(Application.ProductVersion, out SemanticVersion runningVersion);
          elevated = new ElevatedStartup(store, protectedCopy, ExecutablePath, runningVersion, IsTestCopy);
          try {
            elevated.Load();
            startup = elevated.Enabled;
            Retargeted = elevated.Retargeted;
          } catch (IOException) {
            startup = false;
          } catch (UnauthorizedAccessException) {
            elevated = null;
          } catch (COMException) {
            elevated = null;
          } catch (NotImplementedException) {
            elevated = null;
          }
        }
      }

      if (elevated == null) {
        try {
          using (RegistryKey key =
            Registry.CurrentUser.OpenSubKey(RegistryRun)) {
            startup = false;
            if (key != null) {
              string value = key.GetValue(RegistryValueName) as string;
              bool legacy = false;
              if (value == null) {
                value = key.GetValue(LegacyRegistryValueName) as string;
                legacy = value != null;
              }
              startup = PathsEqual(value, ExecutablePath);
              if (startup && legacy) {
                // This copy under the old name: the same entry, renamed.
                CreateRegistryRun();
              } else if (!startup && value != null && ShouldFollowRunKey(value.Trim().Trim('"'))) {
                CreateRegistryRun();
                startup = true;
                Retargeted = value;
              }
            }
          }
          isAvailable = true;
        } catch (SecurityException) {
          isAvailable = false;
        }
      } else {
        isAvailable = true;
      }
    }

    private void CreateRegistryRun() {
      using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistryRun)) {
        // Quoted. An unquoted path containing spaces is split at the first
        // space by the shell, which both breaks startup and lets a binary
        // planted at the truncated path run instead.
        key.SetValue(RegistryValueName, "\"" + ExecutablePath + "\"");
        key.DeleteValue(LegacyRegistryValueName, false);
      }
    }

    private void DeleteRegistryRun() {
      using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistryRun)) {
        key.DeleteValue(RegistryValueName, false);
        key.DeleteValue(LegacyRegistryValueName, false);
      }
    }

    public bool IsAvailable {
      get { return isAvailable; }
    }

    public bool Startup {
      get {
        return startup;
      }
      set {
        if (startup != value) {
          if (isAvailable) {
            if (elevated != null) {
              // Task Scheduler reports a refusal as a COM, access or file
              // error; the caller only expects InvalidOperationException and
              // anything else used to end in the crash dialog.
              try {
                if (value)
                  elevated.Enable();
                else
                  elevated.Disable();
              } catch (Exception ex) when (ex is COMException || ex is UnauthorizedAccessException ||
                ex is IOException || ex is InvalidCastException || ex is ArgumentException) {
                throw new InvalidOperationException(ex.Message, ex);
              }
              startup = value;
            } else {
              try {
                if (value)
                  CreateRegistryRun();
                else
                  DeleteRegistryRun();
                startup = value;
              } catch (UnauthorizedAccessException) {
                throw new InvalidOperationException();
              } catch (SecurityException) {
                throw new InvalidOperationException();
              }
            }
          } else {
            throw new InvalidOperationException();
          }
        }
      }
    }

    /// <summary>The logon task in Task Scheduler, folder "Open Hardware Monitor", task "Startup".</summary>
    private sealed class TaskSchedulerStore : IStartupTaskStore {

      // The task's folder and name are its identity. From 1.1.3 it is
      // "OHM Bench\Start with Windows"; a task found under the old name is
      // read, and registering puts it under the new name and removes the old.
      private const string TaskFolderName = "OHM Bench";
      private const string TaskName = "Start with Windows";
      private const string LegacyTaskFolderName = "Open Hardware Monitor";
      private const string LegacyTaskName = "Startup";

      public bool UnderOldName { get; private set; }

      // Logon triggers fire before Explorer has finished starting, and a
      // Shell_NotifyIcon call made before the taskbar exists is silently lost -
      // the application would be running with no tray icon. A short delay lets
      // the shell come up first.
      private const string LogonDelay = "PT15S";

      // Task Scheduler's default priority is 7, which is below-normal CPU *and*
      // very low I/O priority. 5 is normal.
      private const int NormalTaskPriority = 5;

      private readonly TaskSchedulerClass scheduler;

      private TaskSchedulerStore(TaskSchedulerClass scheduler) {
        this.scheduler = scheduler;
      }

      /// <summary>Null when Task Scheduler cannot be used.</summary>
      public static TaskSchedulerStore TryConnect() {
        TaskSchedulerClass scheduler;
        try {
          scheduler = new TaskSchedulerClass();
          scheduler.Connect(null, null, null, null);
        } catch {
          return null;
        }
        try {
          // check if the taskscheduler is running
          IRunningTaskCollection collection = scheduler.GetRunningTasks(0);
        } catch (ArgumentException) {
        } catch (Exception ex) when (ex is UnauthorizedAccessException || ex is COMException ||
          ex is NotImplementedException) {
          return null;
        }
        return new TaskSchedulerStore(scheduler);
      }

      public string ReadTaskPath() {
        UnderOldName = false;
        string path = ReadTaskPath(TaskFolderName, TaskName);
        if (path != null)
          return path;
        path = ReadTaskPath(LegacyTaskFolderName, LegacyTaskName);
        UnderOldName = path != null;
        return path;
      }

      private string ReadTaskPath(string folderName, string taskName) {
        IRegisteredTask task;
        try {
          task = scheduler.GetFolder("\\" + folderName).GetTask(taskName);
        } catch (IOException) {
          // No such folder or task (FileNotFoundException). Other errors mean
          // Task Scheduler cannot be used and are passed on, as before.
          return null;
        }
        // Task Scheduler collections are 1-based.
        if (task != null &&
          task.Definition.Triggers.Count > 0 &&
          task.Definition.Triggers[1].Type == TASK_TRIGGER_TYPE2.TASK_TRIGGER_LOGON &&
          task.Definition.Actions.Count > 0 &&
          task.Definition.Actions[1].Type == TASK_ACTION_TYPE.TASK_ACTION_EXEC &&
          task.Definition.Actions[1] is IExecAction action)
          return action.Path;
        return null;
      }

      public void Register(string executablePath) {
        ITaskDefinition definition = scheduler.NewTask(0);
        definition.RegistrationInfo.Description =
          Tr("Starts OHM Bench when you sign in.");
        definition.Principal.RunLevel =
          TASK_RUNLEVEL.TASK_RUNLEVEL_HIGHEST;
        definition.Settings.DisallowStartIfOnBatteries = false;
        definition.Settings.StopIfGoingOnBatteries = false;
        definition.Settings.ExecutionTimeLimit = "PT0S";
        definition.Settings.Priority = NormalTaskPriority;

        ILogonTrigger trigger = (ILogonTrigger)definition.Triggers.Create(
          TASK_TRIGGER_TYPE2.TASK_TRIGGER_LOGON);
        trigger.Delay = LogonDelay;
        // Without a user the trigger fires on *anyone's* logon, but the task
        // runs with the registering user's interactive token and fails for
        // everybody else.
        try {
          using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            trigger.UserId = identity.Name;
        } catch {
        }

        IExecAction action = (IExecAction)definition.Actions.Create(
          TASK_ACTION_TYPE.TASK_ACTION_EXEC);
        action.Path = executablePath;
        action.WorkingDirectory = Path.GetDirectoryName(executablePath);

        ITaskFolder root = scheduler.GetFolder("\\");
        ITaskFolder folder;
        try {
          folder = root.GetFolder(TaskFolderName);
        } catch (IOException) {
          folder = root.CreateFolder(TaskFolderName, "");
        }
        folder.RegisterTaskDefinition(TaskName, definition,
          (int)TASK_CREATION.TASK_CREATE_OR_UPDATE, null, null,
          TASK_LOGON_TYPE.TASK_LOGON_INTERACTIVE_TOKEN, "");
        // The task under its old name would start the program a second time.
        Delete(LegacyTaskFolderName, LegacyTaskName);
        UnderOldName = false;
      }

      public void Delete() {
        Delete(TaskFolderName, TaskName);
        Delete(LegacyTaskFolderName, LegacyTaskName);
        UnderOldName = false;
      }

      private void Delete(string folderName, string taskName) {
        ITaskFolder root = scheduler.GetFolder("\\");
        try {
          ITaskFolder folder = root.GetFolder(folderName);
          folder.DeleteTask(taskName, 0);
        } catch (IOException) { }
        try {
          root.DeleteFolder(folderName, 0);
        } catch (IOException) {
        } catch (COMException) {
          // The folder is not empty (another task in it) or already gone; the task itself is removed.
        }
      }
    }
  }

}
