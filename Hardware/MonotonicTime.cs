/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Diagnostics;

namespace OpenHardwareMonitor.Hardware {

  /// <summary>
  /// A clock for measuring intervals between hardware readings (energy
  /// counters, repeated device writes). It starts at the time of day the
  /// application started and then follows the performance counter, so it
  /// never jumps when Windows corrects its clock or the user sets it.
  /// Measured against the wall clock, a clock set back an hour froze the
  /// processor power sensors for an hour (the interval was negative) and a
  /// clock set forward produced one reading that was far too low.
  /// </summary>
  internal static class MonotonicTime {

    private static readonly DateTime start = DateTime.UtcNow;
    private static readonly long startStamp = Stopwatch.GetTimestamp();

    /// <summary>Not the time of day: only differences between two values mean anything.</summary>
    public static DateTime Now {
      get { return start + Stopwatch.GetElapsedTime(startStamp); }
    }
  }
}
