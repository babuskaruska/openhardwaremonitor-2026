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
using System.Linq;
using System.Security.AccessControl;
using System.Threading;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.Hardware.FanSafety {

  /// <summary>What the watchdog loop needs from the outside world; faked in tests.</summary>
  public interface IFanWatchdogEnvironment {
    /// <summary>Waits up to <paramref name="milliseconds"/> for the application to end; true when it has.</summary>
    bool WaitForExit(int milliseconds);
    /// <summary>The shared memory, or null when there is none.</summary>
    FanHandoverSnapshot? Read();
    long NowMilliseconds();
    /// <summary>Takes the bus locks a hand back of <paramref name="records"/> needs, or null when they are busy.</summary>
    IDisposable? TryLockBuses(IReadOnlyList<FanRestoreRecord> records, int milliseconds);
    /// <summary>Opens the hardware the records need, hands the fans back, closes it again.</summary>
    IReadOnlyList<(FanRestoreRecord Record, FanRestoreResult Result)> Restore(IReadOnlyList<FanRestoreRecord> records);
    void ReportHangRestore(int count);
    void MarkRestored();
    void Log(bool warning, string message);
    /// <summary>Raises the watchdog's priority before it acts, so a busy processor cannot delay it.</summary>
    void Hurry();
  }

  /// <summary>
  /// The fan watchdog: a second copy of the application, started with
  /// --fan-watchdog &lt;pid&gt; &lt;token&gt; while any fan is under software
  /// control. It waits on the application's process and reads its heartbeat
  /// once a second (nothing else: no window, no hardware open, low priority),
  /// and hands the fans back to the hardware when the application dies
  /// without closing properly or stops responding. See
  /// <see cref="FanWatchdogMonitor"/> for the rules.
  /// </summary>
  public sealed class FanWatchdog {

    public const string CommandLineFlag = "--fan-watchdog";

    /// <summary>
    /// Starts the watchdog and exits at once, so the watchdog has no living
    /// parent: Task Manager then shows it on its own, and ending the
    /// application there (End task, End process tree) does not end the
    /// watchdog with it.
    /// </summary>
    public const string LaunchFlag = "--fan-watchdog-launch";

    /// <summary>How long a hand back for a hang waits for the bus locks.</summary>
    public const int BusLockMilliseconds = 2000;

    private readonly IFanWatchdogEnvironment environment;
    private readonly FanWatchdogMonitor monitor;
    private int hangRestores;
    private bool busyLogged;

    public FanWatchdog(IFanWatchdogEnvironment environment, IReadOnlyList<FanRestoreRecord>? initialRecords = null) {
      this.environment = environment ?? throw new ArgumentNullException(nameof(environment));
      monitor = new FanWatchdogMonitor(initialRecords);
    }

    public FanWatchdogMonitor Monitor {
      get { return monitor; }
    }

    /// <summary>Runs until there is nothing left to watch. Returns the last action (Exit or RestoreAndExit).</summary>
    public FanWatchdogAction Run(int maxSteps = int.MaxValue) {
      for (int step = 0; step < maxSteps; step++) {
        FanWatchdogAction action = Step(1000);
        if (action == FanWatchdogAction.Exit || action == FanWatchdogAction.RestoreAndExit)
          return action;
      }
      return FanWatchdogAction.Wait;
    }

    /// <summary>One observation and what follows from it.</summary>
    public FanWatchdogAction Step(int waitMilliseconds) {
      bool exited = environment.WaitForExit(waitMilliseconds);
      FanHandoverSnapshot? snapshot = environment.Read();
      FanWatchdogAction action = monitor.Observe(exited, snapshot, environment.NowMilliseconds());
      switch (action) {
        case FanWatchdogAction.RestoreAndExit:
          RestoreAfterExit();
          break;
        case FanWatchdogAction.RestoreForHang:
          RestoreForHang();
          break;
      }
      return action;
    }

    private void RestoreAfterExit() {
      environment.Hurry();
      IReadOnlyList<FanRestoreRecord> records = monitor.Records;
      IReadOnlyList<(FanRestoreRecord, FanRestoreResult)> results;
      // The application is gone, so its locks are too (an abandoned lock is
      // taken over); still wait for another program's access to finish.
      using (environment.TryLockBuses(records, BusLockMilliseconds))
        results = environment.Restore(records);
      environment.MarkRestored();
      environment.Log(true, "The application ended without closing properly while it controlled " +
        Count(records.Count) + "; the fan watchdog handed them back: " + FanRestorer.Describe(results) + ".");
    }

    private void RestoreForHang() {
      IReadOnlyList<FanRestoreRecord> records = monitor.Records;
      long now = environment.NowMilliseconds();
      string seconds = (monitor.StalledMilliseconds / 1000).ToString(CultureInfo.InvariantCulture);
      IDisposable? locks = environment.TryLockBuses(records, BusLockMilliseconds);
      if (locks == null) {
        // The application holds a hardware lock: it may be in the middle of
        // writing to the chip, so writing now could corrupt it. Try again.
        if (!busyLogged)
          environment.Log(true, "The application has not responded for " + seconds +
            " s, but it holds a hardware lock, so the fan watchdog does not touch the fans yet; it keeps trying.");
        busyLogged = true;
        monitor.HangRestoreFinished(false, now);
        return;
      }
      IReadOnlyList<(FanRestoreRecord, FanRestoreResult)> results;
      environment.Hurry();
      using (locks)
        results = environment.Restore(records);
      busyLogged = false;
      monitor.HangRestoreFinished(true, environment.NowMilliseconds());
      environment.ReportHangRestore(++hangRestores);
      environment.Log(true, "The application has not responded for " + seconds + " s while it controlled " +
        Count(records.Count) + "; the fan watchdog handed them back: " + FanRestorer.Describe(results) + ".");
    }

    private static string Count(int fans) {
      return fans == 1 ? "1 fan" : fans.ToString(CultureInfo.InvariantCulture) + " fans";
    }

    // ---- the real process ---------------------------------------------------------

    /// <summary>Starts the intermediate process for <see cref="LaunchFlag"/>; returns it, or null.</summary>
    public static Process? StartDetached(string executable, int applicationProcessId, string token) {
      if (!FanHandoverChannel.IsValidToken(token))
        return null;
      ProcessStartInfo start = new ProcessStartInfo(executable) {
        UseShellExecute = false,
        CreateNoWindow = true,
        WorkingDirectory = System.IO.Path.GetDirectoryName(executable) ?? ""
      };
      start.ArgumentList.Add(LaunchFlag);
      start.ArgumentList.Add(applicationProcessId.ToString(CultureInfo.InvariantCulture));
      start.ArgumentList.Add(token);
      return Process.Start(start);
    }

    /// <summary>The entry point for <see cref="LaunchFlag"/>: starts the watchdog itself and returns.</summary>
    public static int MainLaunch(string[] args) {
      int index = Array.IndexOf(args, LaunchFlag);
      string? executable = Environment.ProcessPath;
      if (executable == null || index < 0 || index + 2 >= args.Length ||
        !int.TryParse(args[index + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid) ||
        !FanHandoverChannel.IsValidToken(args[index + 2]))
        return 2;
      ProcessStartInfo start = new ProcessStartInfo(executable) {
        UseShellExecute = false,
        CreateNoWindow = true,
        WorkingDirectory = System.IO.Path.GetDirectoryName(executable) ?? ""
      };
      start.ArgumentList.Add(CommandLineFlag);
      start.ArgumentList.Add(pid.ToString(CultureInfo.InvariantCulture));
      start.ArgumentList.Add(args[index + 2]);
      try {
        using (Process.Start(start)) { }
        return 0;
      } catch (Exception ex) {
        ApplicationLog.Warning("The fan watchdog could not be started: " + ex.Message);
        return 1;
      }
    }

    /// <summary>
    /// The entry point for --fan-watchdog &lt;pid&gt; &lt;token&gt;. Returns
    /// the process exit code. Never shows anything.
    /// </summary>
    public static int Main(string[] args) {
      int index = Array.IndexOf(args, CommandLineFlag);
      if (index < 0 || index + 2 >= args.Length ||
        !int.TryParse(args[index + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid) ||
        !FanHandoverChannel.IsValidToken(args[index + 2]))
        return 2;
      string token = args[index + 2];
      try {
        using (Process self = Process.GetCurrentProcess())
          self.PriorityClass = ProcessPriorityClass.BelowNormal;
      } catch (Exception) {
      }
      return Run(pid, token, AppDataPaths.Root, true);
    }

    /// <summary>
    /// The watchdog for application process <paramref name="pid"/>. With
    /// <paramref name="ownProcess"/> false (tests) the process priority is
    /// left alone.
    /// </summary>
    internal static int Run(int pid, string token, string dataDirectory, bool ownProcess) {
      FanHandoverChannel? channel = FanHandoverChannel.TryOpen(token);
      FanHandoverState? file = FanHandoverFile.TryRead(dataDirectory);
      IReadOnlyList<FanRestoreRecord>? fromFile = file != null && file.Token == token && !file.Restored
        ? file.Records : null;
      Process? process = null;
      // Without the shared memory the application is gone (it lives as long
      // as the application), and the process id may already belong to
      // another program.
      if (channel != null) {
        try {
          process = Process.GetProcessById(pid);
        } catch (ArgumentException) {
          // Already gone.
        } catch (InvalidOperationException) {
        }
      }

      using (RealEnvironment environment = new RealEnvironment(process, channel, token, dataDirectory, ownProcess)) {
        if (channel == null && fromFile == null)
          return 0;
        channel?.SetWatchdogProcessId(Environment.ProcessId);
        FanWatchdog watchdog = new FanWatchdog(environment, fromFile);
        ApplicationLog.Info("Fan watchdog started for process " + pid.ToString(CultureInfo.InvariantCulture) + ".");
        watchdog.Run();
      }
      return 0;
    }

    private sealed class RealEnvironment : IFanWatchdogEnvironment, IDisposable {

      private readonly Process? process;
      private readonly FanHandoverChannel? channel;
      private readonly string token;
      private readonly string dataDirectory;
      private readonly bool ownProcess;

      public RealEnvironment(Process? process, FanHandoverChannel? channel, string token, string dataDirectory,
        bool ownProcess) {
        this.dataDirectory = dataDirectory;
        this.ownProcess = ownProcess;
        this.process = process;
        this.channel = channel;
        this.token = token;
      }

      public bool WaitForExit(int milliseconds) {
        if (process == null)
          return true;
        try {
          return process.WaitForExit(milliseconds);
        } catch (Exception) {
          return true;
        }
      }

      public FanHandoverSnapshot? Read() {
        try {
          return channel?.Read();
        } catch (Exception) {
          return null;
        }
      }

      public long NowMilliseconds() {
        return FanSafetyClock.NowMilliseconds();
      }

      public IDisposable? TryLockBuses(IReadOnlyList<FanRestoreRecord> records, int milliseconds) {
        if (!records.Any(r => r.NeedsMainboard))
          return new BusLocks(null);
        Mutex? isa = OpenMutex(@"Global\Access_ISABUS.HTP.Method");
        if (isa == null)
          return new BusLocks(null);
        try {
          if (isa.WaitOne(milliseconds, false))
            return new BusLocks(isa);
        } catch (AbandonedMutexException) {
          // Its owner died; ownership passed to this thread.
          return new BusLocks(isa);
        } catch (Exception) {
        }
        isa.Dispose();
        return null;
      }

      private static Mutex? OpenMutex(string name) {
        try {
          return new Mutex(false, name);
        } catch (UnauthorizedAccessException) {
          try {
            return MutexAcl.OpenExisting(name, MutexRights.Synchronize | MutexRights.Modify);
          } catch (Exception) {
            return null;
          }
        } catch (Exception) {
          return null;
        }
      }

      public IReadOnlyList<(FanRestoreRecord Record, FanRestoreResult Result)> Restore(
        IReadOnlyList<FanRestoreRecord> records) {
        // Nothing this process can hand back (a cooler without an automatic
        // mode): no hardware is opened at all.
        if (!records.Any(r => r.NeedsMainboard || r.NeedsGpu))
          return FanRestorer.Restore(new Computer(), records);
        // Only the groups the fans belong to, with empty settings: no saved
        // fixed speed is applied while opening, and no other hardware is touched.
        Computer computer = new Computer();
        computer.MainboardEnabled = records.Any(r => r.NeedsMainboard);
        computer.GPUEnabled = records.Any(r => r.NeedsGpu);
        try {
          computer.Open();
        } catch (Exception ex) {
          // Groups that did open are still used.
          Log(true, "The fan watchdog could not open all hardware: " + ex.Message);
        }
        try {
          return FanRestorer.Restore(computer, records);
        } finally {
          try {
            computer.Close();
          } catch (Exception) {
          }
        }
      }

      public void ReportHangRestore(int count) {
        try {
          channel?.SetHangRestores(count);
        } catch (Exception) {
        }
      }

      public void MarkRestored() {
        FanHandoverFile.MarkRestored(dataDirectory, token);
      }

      public void Log(bool warning, string message) {
        if (warning)
          ApplicationLog.Warning(message);
        else
          ApplicationLog.Info(message);
      }

      public void Hurry() {
        if (!ownProcess)
          return;
        try {
          using (Process self = Process.GetCurrentProcess())
            self.PriorityClass = ProcessPriorityClass.AboveNormal;
        } catch (Exception) {
        }
      }

      public void Dispose() {
        process?.Dispose();
        channel?.Dispose();
      }
    }

    private sealed class BusLocks : IDisposable {
      private Mutex? isa;

      public BusLocks(Mutex? isa) {
        this.isa = isa;
      }

      public void Dispose() {
        Mutex? held = isa;
        isa = null;
        if (held == null)
          return;
        try {
          held.ReleaseMutex();
        } catch (ApplicationException) {
        }
        held.Dispose();
      }
    }
  }
}
