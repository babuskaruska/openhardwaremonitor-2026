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
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.Hardware.FanSafety {

  /// <summary>A started watchdog process, as the application sees it.</summary>
  public interface IFanWatchdogProcess : IDisposable {
    bool HasExited { get; }
  }

  /// <summary>
  /// The application's side of the fan watchdog. Called on the sensor thread
  /// after every update, under the hardware lock:
  /// <list type="bullet">
  /// <item>lists the fans under software control and what is needed to hand
  /// each back (<see cref="IFanRestorable"/>); when that list changes it goes
  /// to the shared memory and to <see cref="FanHandoverFile"/>;</item>
  /// <item>writes the heartbeat;</item>
  /// <item>starts the watchdog while the list is not empty (and again if it
  /// ends), and tells it when the list becomes empty so it exits;</item>
  /// <item>notices when the watchdog handed the fans back during a hang
  /// (<see cref="WatchdogTookOver"/>).</item>
  /// </list>
  /// Nothing is created - no shared memory, no file, no process - until a fan
  /// is first under software control.
  /// </summary>
  public sealed class FanSafetyHost : IDisposable {

    /// <summary>The list is also rebuilt this often, even when no control changed mode.</summary>
    public const long RefreshMilliseconds = 10000;

    /// <summary>Starts within this window ...</summary>
    public const long LaunchWindowMilliseconds = 60000;

    /// <summary>... more than this many, and the next waits for the window to pass.</summary>
    public const int LaunchesPerWindow = 3;

    private readonly IComputer computer;
    private readonly string dataDirectory;
    private readonly Func<string, IFanHandoverSink> createSink;
    private readonly Func<string, IFanWatchdogProcess?>? launch;
    private readonly Func<long> clock;
    private readonly int processId;
    private string? boot;

    private IFanHandoverSink? sink;
    private IFanWatchdogProcess? watchdog;
    private readonly Queue<long> launches = new Queue<long>();
    private bool launchProblemLogged;
    private bool stopRequested;
    private long heartbeat;
    private int seenHangRestores;
    private IReadOnlyList<FanRestoreRecord> published = Array.Empty<FanRestoreRecord>();
    private int signature;
    private long nextRefresh;
    private IHardware[]? hardwareSeen;
    private readonly List<ISensor> controls = new List<ISensor>();
    private bool ended;

    /// <param name="launch">Starts the watchdog for a token; null where none can run (tests, other platforms).</param>
    /// <param name="createSink">Creates the shared memory; the real one by default.</param>
    public FanSafetyHost(IComputer computer, string dataDirectory, Func<string, IFanWatchdogProcess?>? launch,
      Func<string, IFanHandoverSink>? createSink = null, Func<long>? clock = null, string? token = null,
      int? processId = null, string? boot = null) {
      this.computer = computer ?? throw new ArgumentNullException(nameof(computer));
      this.dataDirectory = dataDirectory;
      this.launch = launch;
      this.createSink = createSink ?? (t => FanHandoverChannel.Create(t));
      this.clock = clock ?? FanSafetyClock.NowMilliseconds;
      Token = token ?? FanHandoverChannel.NewToken();
      this.processId = processId ?? Environment.ProcessId;
      this.boot = boot;
    }

    /// <summary>This session's token (names the shared memory).</summary>
    public string Token { get; }

    /// <summary>The fans under software control, as last published.</summary>
    public IReadOnlyList<FanRestoreRecord> Published {
      get { return published; }
    }

    /// <summary>The process id the running watchdog wrote into the shared memory, or 0.</summary>
    public int WatchdogProcessId {
      get {
        try {
          return (sink as FanHandoverChannel)?.WatchdogProcessId ?? 0;
        } catch (Exception) {
          return 0;
        }
      }
    }

    /// <summary>Whether a watchdog process is running.</summary>
    public bool WatchdogRunning {
      get {
        try {
          return watchdog != null && !watchdog.HasExited;
        } catch (Exception) {
          return false;
        }
      }
    }

    /// <summary>
    /// Raised on the sensor thread, under the hardware lock, when the watchdog
    /// handed the fans back because this process stopped responding. The
    /// handler pauses fan control (<see cref="FanSafetyHold.PauseAfterWatchdog"/>).
    /// </summary>
    public event EventHandler? WatchdogTookOver;

    /// <summary>Call on the sensor thread before the fan curves update.</summary>
    public void BeforeFanUpdate() {
      IFanHandoverSink? current = sink;
      if (current == null || ended)
        return;
      int restores;
      try {
        restores = current.HangRestores;
      } catch (Exception) {
        return;
      }
      if (restores == seenHangRestores)
        return;
      seenHangRestores = restores;
      ApplicationLog.Warning("The fan watchdog handed the fans back while the application was not responding; " +
        "fan control is paused until it is turned on again.");
      try {
        WatchdogTookOver?.Invoke(this, EventArgs.Empty);
      } catch (Exception ex) {
        ApplicationLog.Warning("Pausing fan control failed: " + ex.Message);
      }
    }

    /// <summary>Call on the sensor thread after the fan curves updated.</summary>
    public void AfterFanUpdate(int intervalMilliseconds) {
      if (ended)
        return;
      long now = clock();
      if (ControlsChanged() || now >= nextRefresh) {
        nextRefresh = now + RefreshMilliseconds;
        Publish(Capture());
      }
      IFanHandoverSink? current = sink;
      if (current != null) {
        try {
          current.WriteHeartbeat(++heartbeat, now, intervalMilliseconds);
        } catch (Exception) {
        }
      }
      if (published.Count > 0)
        EnsureWatchdog(now);
    }

    /// <summary>
    /// A clean exit, after every fan was handed back (FanCurveController.Release
    /// and Computer.Close): the watchdog exits without touching anything, and
    /// the handover file goes.
    /// </summary>
    public void EndClean() {
      if (ended)
        return;
      ended = true;
      try {
        sink?.SetMainFlags(FanHandoverMainFlags.CleanExit);
      } catch (Exception) {
      }
      if (published.Count > 0 || sink != null)
        FanHandoverFile.Delete(dataDirectory);
    }

    // ---- the list ------------------------------------------------------------------

    private void RefreshControls() {
      IHardware[]? hardware = null;
      try {
        hardware = computer.Hardware;
      } catch (Exception) {
      }
      if (hardware != null && ReferenceEquals(hardware, hardwareSeen))
        return;
      hardwareSeen = hardware;
      controls.Clear();
      computer.Accept(new SensorVisitor(sensor => {
        if (sensor.SensorType == SensorType.Control && sensor.Control != null)
          controls.Add(sensor);
      }));
    }

    /// <summary>Cheap: which controls are under software control, as a number.</summary>
    private bool ControlsChanged() {
      RefreshControls();
      int hash = controls.Count;
      foreach (ISensor sensor in controls) {
        IControl? control = sensor.Control;
        if (control != null && control.ControlMode == ControlMode.Software)
          hash = HashCode.Combine(hash, sensor.GetHashCode());
      }
      if (hash == signature)
        return false;
      signature = hash;
      return true;
    }

    private List<FanRestoreRecord> Capture() {
      List<FanRestoreRecord> records = new List<FanRestoreRecord>();
      foreach (ISensor sensor in controls) {
        IControl? control = sensor.Control;
        if (control == null || control.ControlMode != ControlMode.Software)
          continue;
        FanRestoreRecord? record = null;
        try {
          if (sensor.Hardware is IFanRestorable restorable)
            record = restorable.CaptureRestore(sensor);
        } catch (Exception) {
        }
        record ??= new FanRestoreRecord(sensor.Identifier.ToString(), FanRestoreKind.Unknown, "", null);
        if (FanRestoreRecord.TryParse(record.Serialize(), out FanRestoreRecord? valid) && valid != null &&
          records.Count < FanRestoreList.MaxRecords)
          records.Add(valid);
      }
      return records;
    }

    private void Publish(List<FanRestoreRecord> records) {
      if (FanRestoreList.SequenceEqual(records, published))
        return;
      bool wasEmpty = published.Count == 0;
      published = records;
      if (records.Count == 0) {
        if (sink != null) {
          try {
            sink.WriteList("");
            sink.SetMainFlags(FanHandoverMainFlags.NothingControlled);
          } catch (Exception) {
          }
          stopRequested = true;
        }
        FanHandoverFile.Delete(dataDirectory);
        return;
      }

      if (sink == null) {
        try {
          sink = createSink(Token);
        } catch (Exception ex) {
          // Without it no watchdog can run; the file still helps the next start.
          if (!launchProblemLogged)
            ApplicationLog.Warning("The fan watchdog cannot run: " + ex.Message);
          launchProblemLogged = true;
        }
      }
      string text = FanRestoreList.Serialize(records);
      if (sink != null) {
        try {
          sink.WriteList(text);
          sink.SetMainFlags(FanHandoverMainFlags.None);
        } catch (Exception) {
        }
      }
      boot ??= BootIdentity.Current();
      FanHandoverFile.Write(dataDirectory, new FanHandoverState(Token, processId, boot, false, records));
      if (wasEmpty)
        ApplicationLog.Info(records.Count.ToString(CultureInfo.InvariantCulture) +
          (records.Count == 1 ? " fan is" : " fans are") + " under software control; the fan watchdog watches.");
    }

    // ---- the watchdog process ---------------------------------------------------------

    private void EnsureWatchdog(long now) {
      if (launch == null || sink == null)
        return;
      if (WatchdogRunning)
        return;
      watchdog?.Dispose();
      watchdog = null;
      // A watchdog told to exit does not count as one that keeps ending.
      if (stopRequested)
        launches.Clear();
      stopRequested = false;
      while (launches.Count > 0 && now - launches.Peek() > LaunchWindowMilliseconds)
        launches.Dequeue();
      if (launches.Count >= LaunchesPerWindow) {
        if (!launchProblemLogged)
          ApplicationLog.Warning("The fan watchdog keeps ending; it is started again in a minute.");
        launchProblemLogged = true;
        return;
      }
      launches.Enqueue(now);
      try {
        watchdog = launch(Token);
      } catch (Exception ex) {
        if (!launchProblemLogged)
          ApplicationLog.Warning("The fan watchdog could not be started: " + ex.Message);
        launchProblemLogged = true;
      }
    }

    public void Dispose() {
      watchdog?.Dispose();
      watchdog = null;
      sink?.Dispose();
      sink = null;
    }
  }
}

namespace OpenHardwareMonitor.Hardware.FanSafety {

  /// <summary>
  /// A watchdog started through the intermediate process
  /// (<see cref="FanWatchdog.LaunchFlag"/>): it is found by the process id it
  /// writes into the shared memory.
  /// </summary>
  public sealed class DetachedFanWatchdogProcess : IFanWatchdogProcess {

    /// <summary>How long the watchdog may take to appear.</summary>
    public const long StartMilliseconds = 10000;

    private readonly System.Diagnostics.Process? launcher;
    private readonly Func<int> currentProcessId;
    private readonly int previousProcessId;
    private readonly Func<long> clock;
    private readonly long started;
    private System.Diagnostics.Process? watchdog;

    public DetachedFanWatchdogProcess(System.Diagnostics.Process? launcher, Func<int> currentProcessId,
      int previousProcessId, Func<long>? clock = null) {
      this.launcher = launcher;
      this.currentProcessId = currentProcessId;
      this.previousProcessId = previousProcessId;
      this.clock = clock ?? FanSafetyClock.NowMilliseconds;
      started = this.clock();
    }

    public bool HasExited {
      get {
        if (watchdog == null) {
          int pid = currentProcessId();
          if (pid != 0 && pid != previousProcessId) {
            try {
              watchdog = System.Diagnostics.Process.GetProcessById(pid);
            } catch (ArgumentException) {
              return true;
            } catch (InvalidOperationException) {
              return true;
            }
          } else {
            // Still starting, unless that takes far too long.
            return clock() - started > StartMilliseconds;
          }
        }
        try {
          return watchdog.HasExited;
        } catch (Exception) {
          return true;
        }
      }
    }

    public void Dispose() {
      launcher?.Dispose();
      watchdog?.Dispose();
    }
  }
}
