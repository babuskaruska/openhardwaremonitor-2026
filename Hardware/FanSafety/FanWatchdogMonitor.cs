/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.FanSafety {

  /// <summary>What the watchdog does next.</summary>
  public enum FanWatchdogAction {
    /// <summary>Keep watching.</summary>
    Wait,
    /// <summary>Nothing to do any more (clean exit, or no fan under control): exit.</summary>
    Exit,
    /// <summary>The application died without a clean exit: hand the fans back, then exit.</summary>
    RestoreAndExit,
    /// <summary>The application stopped responding: try to hand the fans back, keep watching.</summary>
    RestoreForHang
  }

  /// <summary>
  /// The fan watchdog's decisions, without any hardware or process access, so
  /// they can be tested with a fake clock. <see cref="FanWatchdog"/> feeds it
  /// one observation a second and does what it says.
  ///
  /// The rules:
  /// <list type="bullet">
  /// <item>A clean exit flag wins: the application handed its fans back itself.</item>
  /// <item>The application's process ended without that flag: hand every
  /// listed fan back and exit.</item>
  /// <item>No fan under control any more: exit.</item>
  /// <item>The heartbeat has not moved for <see cref="HangThreshold"/> while
  /// the process lives: try once to hand the fans back (the caller first takes
  /// the bus locks, so it never writes while the application is in the middle
  /// of a hardware access). If that was not possible, try again every
  /// <see cref="HangRetryMilliseconds"/>. After a hand back, wait for the
  /// heartbeat to move again before another one.</item>
  /// </list>
  /// </summary>
  public sealed class FanWatchdogMonitor {

    /// <summary>The heartbeat may stand still this long before the application counts as not responding.</summary>
    public const long HangMilliseconds = 10000;

    /// <summary>With a slow update interval, this many intervals instead (5 s interval: 15 s).</summary>
    public const int HangIntervals = 3;

    /// <summary>Between attempts when the bus locks could not be taken.</summary>
    public const long HangRetryMilliseconds = 5000;

    private long lastHeartbeat = long.MinValue;
    private long lastChangeMilliseconds;
    private long nextAttemptMilliseconds;
    private int listVersion = int.MinValue;
    private IReadOnlyList<FanRestoreRecord> records = Array.Empty<FanRestoreRecord>();

    /// <param name="initialRecords">The list from the handover file, used until the shared memory provides one.</param>
    public FanWatchdogMonitor(IReadOnlyList<FanRestoreRecord>? initialRecords = null) {
      if (initialRecords != null)
        records = initialRecords;
    }

    /// <summary>The fans to hand back, as last read.</summary>
    public IReadOnlyList<FanRestoreRecord> Records {
      get { return records; }
    }

    /// <summary>True after a hand back for a hang, until the heartbeat moves again.</summary>
    public bool RestoredForHang { get; private set; }

    /// <summary>How long the heartbeat has stood still, at the last observation.</summary>
    public long StalledMilliseconds { get; private set; }

    public static long HangThreshold(int intervalMilliseconds) {
      long byInterval = intervalMilliseconds > 0 ? (long)intervalMilliseconds * HangIntervals : 0;
      return Math.Max(HangMilliseconds, byInterval);
    }

    /// <param name="processExited">Whether the application's process has ended.</param>
    /// <param name="snapshot">The shared memory, or null when there is none.</param>
    /// <param name="nowMilliseconds">Now on <see cref="FanSafetyClock"/>.</param>
    public FanWatchdogAction Observe(bool processExited, FanHandoverSnapshot? snapshot, long nowMilliseconds) {
      if (snapshot != null) {
        if (snapshot.ListVersion != listVersion) {
          listVersion = snapshot.ListVersion;
          // Version 0 is the empty list of a fresh shared memory; the file's
          // list is kept until the application writes one.
          if (snapshot.ListVersion != 0 || records.Count == 0)
            records = FanRestoreList.Parse(snapshot.ListText);
        }
        if ((snapshot.MainFlags & FanHandoverMainFlags.CleanExit) != 0)
          return FanWatchdogAction.Exit;
      }

      if (processExited)
        return records.Count > 0 ? FanWatchdogAction.RestoreAndExit : FanWatchdogAction.Exit;

      if (snapshot == null)
        return FanWatchdogAction.Wait;

      if ((snapshot.MainFlags & FanHandoverMainFlags.NothingControlled) != 0 && records.Count == 0)
        return FanWatchdogAction.Exit;

      if (snapshot.Heartbeat != lastHeartbeat) {
        lastHeartbeat = snapshot.Heartbeat;
        lastChangeMilliseconds = nowMilliseconds;
        StalledMilliseconds = 0;
        RestoredForHang = false;
        nextAttemptMilliseconds = 0;
        return FanWatchdogAction.Wait;
      }

      StalledMilliseconds = nowMilliseconds - lastChangeMilliseconds;
      if (records.Count == 0 || RestoredForHang)
        return FanWatchdogAction.Wait;
      if (StalledMilliseconds >= HangThreshold(snapshot.IntervalMilliseconds) &&
        nowMilliseconds >= nextAttemptMilliseconds)
        return FanWatchdogAction.RestoreForHang;
      return FanWatchdogAction.Wait;
    }

    /// <summary>Tells the monitor how a <see cref="FanWatchdogAction.RestoreForHang"/> went.</summary>
    public void HangRestoreFinished(bool handedBack, long nowMilliseconds) {
      if (handedBack) {
        RestoredForHang = true;
      } else {
        nextAttemptMilliseconds = nowMilliseconds + HangRetryMilliseconds;
      }
    }
  }
}
