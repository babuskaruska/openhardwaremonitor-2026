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
using System.Threading;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.Hardware.FanSafety {

  /// <summary>What <see cref="FanSafetyStartup"/> decided at this start.</summary>
  public sealed class FanStartupDecision {

    public static readonly FanStartupDecision Nothing = new FanStartupDecision(false, false, false, false,
      Array.Empty<FanRestoreRecord>());

    public FanStartupDecision(bool fansWereControlled, bool hold, bool restoredByWatchdog, bool rebooted,
      IReadOnlyList<FanRestoreRecord> toRestore) {
      FansWereControlled = fansWereControlled;
      Hold = hold;
      RestoredByWatchdog = restoredByWatchdog;
      Rebooted = rebooted;
      ToRestore = toRestore;
    }

    /// <summary>The last session ended badly while fans were under software control.</summary>
    public bool FansWereControlled { get; }

    /// <summary>Fan control is paused this session (<see cref="FanSafetyHold"/>) instead of applying saved settings.</summary>
    public bool Hold { get; }

    /// <summary>The watchdog already handed those fans back.</summary>
    public bool RestoredByWatchdog { get; }

    /// <summary>Windows started again since; the firmware reset the fan chips.</summary>
    public bool Rebooted { get; }

    /// <summary>Fans to hand back once the hardware is open.</summary>
    public IReadOnlyList<FanRestoreRecord> ToRestore { get; }
  }

  /// <summary>
  /// The start after a session that ended badly (a crash, a forced end, a
  /// power cut) while fans were under software control:
  /// <list type="number">
  /// <item>Fans recorded in the same Windows start that the watchdog did not
  /// already hand back are handed back as soon as the hardware is open,
  /// before anything else drives them (<see cref="RestoreAfterOpen"/>).</item>
  /// <item>After a restart of Windows nothing needs handing back: the
  /// firmware resets the Super I/O chip and the graphics driver its fans at
  /// every start. Nothing re-applies the old state either, because ...</item>
  /// <item>... fan control is paused for the session (<see cref="FanSafetyHold"/>)
  /// unless the user chose to apply saved fan settings after a crash: saved
  /// fixed speeds and curves wait until fan control is turned on again.</item>
  /// </list>
  /// </summary>
  public static class FanSafetyStartup {

    /// <summary>The setting "Use saved fan settings after a crash"; off by default.</summary>
    public const string ApplySavedKey = "fanControl.applySavedAfterCrash";

    /// <summary>How long the start waits for the previous session's watchdog to finish.</summary>
    public const int PreviousWatchdogMilliseconds = 10000;

    /// <summary>The decision, without any file or hardware access.</summary>
    public static FanStartupDecision Decide(bool previousUnclean, FanHandoverState? state, string currentBoot,
      bool applySaved) {
      if (state == null || !previousUnclean)
        return FanStartupDecision.Nothing;
      bool rebooted = !BootIdentity.Same(state.Boot, currentBoot);
      IReadOnlyList<FanRestoreRecord> toRestore = !rebooted && !state.Restored
        ? state.Records : Array.Empty<FanRestoreRecord>();
      return new FanStartupDecision(true, !applySaved, state.Restored, rebooted, toRestore);
    }

    /// <summary>
    /// Reads the handover file and decides; activates the pause when needed.
    /// Call before the hardware opens. Never throws.
    /// </summary>
    /// <param name="readApplySaved">Reads the user's choice; only called when it matters.</param>
    public static FanStartupDecision Check(string dataDirectory, bool previousUnclean, Func<bool> readApplySaved) {
      FanHandoverState? state;
      try {
        state = FanHandoverFile.TryRead(dataDirectory);
        if (state == null)
          return FanStartupDecision.Nothing;
        if (!previousUnclean) {
          // Left over (the last session could not delete it); nothing to do.
          FanHandoverFile.Delete(dataDirectory);
          return FanStartupDecision.Nothing;
        }
        if (!state.Restored && WaitForPreviousWatchdog(state.Token))
          state = FanHandoverFile.TryRead(dataDirectory) ?? state;
      } catch (Exception) {
        return FanStartupDecision.Nothing;
      }

      bool applySaved = false;
      try {
        applySaved = readApplySaved();
      } catch (Exception) {
      }
      FanStartupDecision decision = Decide(true, state, BootIdentity.Current(), applySaved);
      if (decision.Hold)
        FanSafetyHold.Activate(FanSafetyHoldReason.UncleanExit);
      ApplicationLog.Warning("The last session ended while it controlled " + state.Records.Count + " fan" +
        (state.Records.Count == 1 ? "" : "s") + "; " +
        (decision.RestoredByWatchdog ? "the fan watchdog already handed them back"
          : decision.Rebooted ? "Windows has restarted since, which reset them"
          : "they are handed back as soon as the hardware is open") +
        (decision.Hold ? ", and fan control stays paused until it is turned on again."
          : ", and the saved fan settings are applied (as chosen in the settings)."));
      if (decision.ToRestore.Count == 0)
        FanHandoverFile.Delete(dataDirectory);
      return decision;
    }

    /// <summary>
    /// True after waiting while the previous session's watchdog still runs
    /// (its shared memory exists): it may be handing the same fans back.
    /// </summary>
    private static bool WaitForPreviousWatchdog(string token) {
      if (!FanHandoverChannel.IsValidToken(token))
        return false;
      Stopwatch clock = Stopwatch.StartNew();
      bool waited = false;
      while (clock.ElapsedMilliseconds < PreviousWatchdogMilliseconds) {
        using (FanHandoverChannel? previous = FanHandoverChannel.TryOpen(token)) {
          if (previous == null)
            return waited;
        }
        waited = true;
        Thread.Sleep(200);
      }
      return waited;
    }

    /// <summary>
    /// Hands back the fans of <paramref name="decision"/>. Call under the
    /// hardware lock right after the hardware opened, before the first update.
    /// A fan this session already drives again (saved settings applied) only
    /// gets its saved automatic state loaded, so a later "automatic" restores
    /// the right registers instead of the duty the dead session left.
    /// </summary>
    public static IReadOnlyList<(FanRestoreRecord Record, FanRestoreResult Result)> RestoreAfterOpen(
      IComputer computer, FanStartupDecision decision, string dataDirectory) {
      if (decision.ToRestore.Count == 0)
        return Array.Empty<(FanRestoreRecord, FanRestoreResult)>();
      IReadOnlyList<(FanRestoreRecord, FanRestoreResult)> results = FanRestorer.Restore(computer,
        decision.ToRestore, sensor => sensor.Control == null || sensor.Control.ControlMode != ControlMode.Software);
      ApplicationLog.Info("Fans from the last session: " + FanRestorer.Describe(results) + ".");
      FanHandoverFile.Delete(dataDirectory);
      return results;
    }
  }
}
