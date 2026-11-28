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
using System.Threading;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>
  /// What the application was doing, for crash reports: the hardware, the
  /// page, the last sensor update, whether a recording or fan control ran.
  /// The interface sets <see cref="StateProvider"/>; a crash report calls it
  /// and survives it failing.
  /// </summary>
  public static class CrashContext {

    public const int MaxLength = 4000;

    /// <summary>Returns a few lines of "name: value". Must not take the hardware lock.</summary>
    public static Func<string?>? StateProvider { get; set; }

    public static string? Describe() {
      Func<string?>? provider = StateProvider;
      if (provider == null)
        return null;
      try {
        string? state = provider();
        if (string.IsNullOrWhiteSpace(state))
          return null;
        return state.Length <= MaxLength ? state : state.Substring(0, MaxLength) + "\n(cut)";
      } catch (Exception ex) {
        // The state may be what is broken.
        return "(The state could not be read: " + ex.GetType().Name + ".)";
      }
    }
  }

  /// <summary>
  /// Errors that are caught so one part (a page, the tray, a fan curve, a
  /// background task) cannot take the application down. Each is logged with
  /// its stack trace, a recurring one at most once an hour with a count, and
  /// counted for diagnostics.
  /// </summary>
  public static class NonFatalErrors {

    private static readonly RepeatedErrorFilter filter =
      new RepeatedErrorFilter(TimeSpan.FromHours(1));
    private static readonly object sync = new object();
    private static readonly Dictionary<string, int> bySource =
      new Dictionary<string, int>(StringComparer.Ordinal);
    private static int count;

    /// <summary>Errors caught since start.</summary>
    public static int Count {
      get { return Volatile.Read(ref count); }
    }

    /// <summary>Safe from any thread. Never throws.</summary>
    public static void Report(string source, Exception exception) {
      try {
        Interlocked.Increment(ref count);
        lock (sync) {
          bySource.TryGetValue(source, out int n);
          bySource[source] = n + 1;
        }
        if (filter.ShouldLog(exception, out int suppressed))
          ApplicationLog.Error(source + " failed and was skipped" + (suppressed > 0
            ? " (the same error occurred " + suppressed.ToString(CultureInfo.InvariantCulture) +
              " more times since it was last logged)." : "."), exception);
      } catch (Exception) {
        // Reporting an error must never become one.
      }
    }

    /// <summary>"overview 3, tray 1", or null when nothing failed.</summary>
    public static string? Summary() {
      lock (sync) {
        if (bySource.Count == 0)
          return null;
        List<string> parts = new List<string>();
        foreach (KeyValuePair<string, int> pair in bySource)
          parts.Add(pair.Key + " " + pair.Value.ToString(CultureInfo.InvariantCulture));
        return string.Join(", ", parts);
      }
    }
  }
}
