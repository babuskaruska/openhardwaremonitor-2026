/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;

namespace OpenHardwareMonitor.Hardware.FanSafety {

  /// <summary>Why fan control is paused for this session.</summary>
  public enum FanSafetyHoldReason {
    None,
    /// <summary>The last session ended badly while it controlled fans.</summary>
    UncleanExit,
    /// <summary>The application stopped responding and the fan watchdog handed the fans back.</summary>
    WatchdogTookOver
  }

  /// <summary>
  /// Pauses fan control for the rest of this session, like safe mode does,
  /// without changing the saved choice: every fan stays on the hardware's own
  /// control until the user turns fan control on again (the master switch,
  /// or the notice). Saved fixed speeds and curves are kept and come back
  /// with <see cref="Resume"/>.
  /// </summary>
  public static class FanSafetyHold {

    private static volatile int reason;

    public static bool IsActive {
      get { return reason != 0; }
    }

    public static FanSafetyHoldReason Reason {
      get { return (FanSafetyHoldReason)reason; }
    }

    public static void Activate(FanSafetyHoldReason why) {
      reason = (int)why;
    }

    /// <summary>For tests, and by <see cref="Resume"/>.</summary>
    public static void Clear() {
      reason = 0;
    }

    /// <summary>
    /// The application stopped responding and the watchdog handed the fans
    /// back: pause, and make this process agree with the hardware - curves
    /// let go, fixed speeds shown as automatic (their saved value is kept).
    /// Call under the hardware lock.
    /// </summary>
    public static void PauseAfterWatchdog(IComputer computer, FanCurveController curves) {
      Activate(FanSafetyHoldReason.WatchdogTookOver);
      try {
        curves.Release();
      } catch (Exception) {
      }
      computer.Accept(new SensorVisitor(sensor => {
        if (sensor.Control is Control control)
          control.HoldForSafety();
      }));
    }

    /// <summary>
    /// Ends the pause and applies the saved fixed speeds again (curves pick
    /// themselves up at the next update). Call under the hardware lock.
    /// </summary>
    public static void Resume(IComputer computer) {
      Clear();
      computer.Accept(new SensorVisitor(sensor => {
        if (sensor.Control is Control control)
          control.ResumeHeld();
      }));
    }
  }
}
