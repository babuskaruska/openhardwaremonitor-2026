/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.Threading;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.Hardware.FanSafety {

  /// <summary>The fan safety test switches; all off unless asked for on the command line.</summary>
  public sealed class FanSafetyDebugOptions {
    /// <summary>Freeze the sensor thread this long after the start.</summary>
    public TimeSpan? FreezeAfter { get; set; }
    /// <summary>For this long, then carry on.</summary>
    public TimeSpan FreezeFor { get; set; } = TimeSpan.FromSeconds(60);
    /// <summary>While frozen, also hold the Super I/O bus lock (the watchdog must then wait).</summary>
    public bool FreezeHoldingBus { get; set; }
    /// <summary>Every fan curve's sensor reads as missing this long after the start ...</summary>
    public TimeSpan? LoseSourcesAfter { get; set; }
    /// <summary>... for this long.</summary>
    public TimeSpan LoseSourcesFor { get; set; } = TimeSpan.FromSeconds(20);

    public bool Any {
      get { return FreezeAfter.HasValue || LoseSourcesAfter.HasValue; }
    }
  }

  /// <summary>
  /// Test switches for the fan watchdog and the sensor-loss rule, compiled
  /// into every build but doing nothing unless started with:
  /// <list type="bullet">
  /// <item><c>--debug-freeze-sensor-thread-after &lt;s&gt;</c>: the sensor
  /// thread stops (as if hung) that many seconds after the start, for
  /// <c>--debug-freeze-for &lt;s&gt;</c> (default 60) seconds, once.
  /// <c>--debug-freeze-hold-bus</c> also holds the Super I/O bus lock while
  /// frozen, so the watchdog has to keep waiting.</item>
  /// <item><c>--debug-lose-fan-sources-after &lt;s&gt;</c>: every fan curve's
  /// temperature reads as missing that many seconds after the start, for
  /// <c>--debug-lose-fan-sources-for &lt;s&gt;</c> (default 20) seconds.</item>
  /// </list>
  /// The same as environment variables: OHM_DEBUG_FREEZE_SENSOR_THREAD_AFTER,
  /// OHM_DEBUG_FREEZE_FOR, OHM_DEBUG_FREEZE_HOLD_BUS=1,
  /// OHM_DEBUG_LOSE_FAN_SOURCES_AFTER, OHM_DEBUG_LOSE_FAN_SOURCES_FOR.
  /// </summary>
  public static class FanSafetyDebug {

    public const string FreezeAfterFlag = "--debug-freeze-sensor-thread-after";
    public const string FreezeForFlag = "--debug-freeze-for";
    public const string FreezeHoldBusFlag = "--debug-freeze-hold-bus";
    public const string LoseSourcesAfterFlag = "--debug-lose-fan-sources-after";
    public const string LoseSourcesForFlag = "--debug-lose-fan-sources-for";

    private const double MaxSeconds = 24 * 3600;

    private static FanSafetyDebugOptions? options;
    private static DateTime startedUtc;
    private static int frozen;

    public static FanSafetyDebugOptions Parse(string[] args, Func<string, string?>? environment = null) {
      FanSafetyDebugOptions result = new FanSafetyDebugOptions();
      environment ??= Environment.GetEnvironmentVariable;
      TimeSpan? Seconds(string flag, string variable) {
        string? text = null;
        int index = Array.FindIndex(args, a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));
        if (index >= 0 && index + 1 < args.Length)
          text = args[index + 1];
        text ??= environment(variable);
        if (text != null && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double s) &&
          s >= 0 && s <= MaxSeconds)
          return TimeSpan.FromSeconds(s);
        return null;
      }
      result.FreezeAfter = Seconds(FreezeAfterFlag, "OHM_DEBUG_FREEZE_SENSOR_THREAD_AFTER");
      result.FreezeFor = Seconds(FreezeForFlag, "OHM_DEBUG_FREEZE_FOR") ?? result.FreezeFor;
      result.FreezeHoldingBus = Array.Exists(args, a => string.Equals(a, FreezeHoldBusFlag, StringComparison.OrdinalIgnoreCase)) ||
        environment("OHM_DEBUG_FREEZE_HOLD_BUS") == "1";
      result.LoseSourcesAfter = Seconds(LoseSourcesAfterFlag, "OHM_DEBUG_LOSE_FAN_SOURCES_AFTER");
      result.LoseSourcesFor = Seconds(LoseSourcesForFlag, "OHM_DEBUG_LOSE_FAN_SOURCES_FOR") ?? result.LoseSourcesFor;
      return result;
    }

    /// <summary>Turns the switches on for this process (from Program, once).</summary>
    public static void Configure(FanSafetyDebugOptions? debug, DateTime nowUtc) {
      startedUtc = nowUtc;
      frozen = 0;
      options = debug != null && debug.Any ? debug : null;
      if (options == null)
        return;
      if (options.FreezeAfter.HasValue)
        ApplicationLog.Warning("Test switch: the sensor thread freezes " + Seconds(options.FreezeAfter.Value) +
          " after the start, for " + Seconds(options.FreezeFor) +
          (options.FreezeHoldingBus ? ", holding the Super I/O bus lock" : "") + ".");
      if (options.LoseSourcesAfter.HasValue)
        ApplicationLog.Warning("Test switch: fan curve sensors read as missing " +
          Seconds(options.LoseSourcesAfter.Value) + " after the start, for " + Seconds(options.LoseSourcesFor) + ".");
    }

    private static string Seconds(TimeSpan span) {
      return span.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s";
    }

    public static bool IsSourceLossActive(DateTime nowUtc) {
      FanSafetyDebugOptions? current = options;
      if (current == null || !current.LoseSourcesAfter.HasValue)
        return false;
      TimeSpan elapsed = nowUtc - startedUtc;
      return elapsed >= current.LoseSourcesAfter.Value &&
        elapsed < current.LoseSourcesAfter.Value + current.LoseSourcesFor;
    }

    /// <summary>Whether the freeze is due now (once).</summary>
    internal static bool FreezeDue(DateTime nowUtc) {
      FanSafetyDebugOptions? current = options;
      return current != null && current.FreezeAfter.HasValue && frozen == 0 &&
        nowUtc - startedUtc >= current.FreezeAfter.Value;
    }

    /// <summary>Called on the sensor thread after each update: freezes it once when asked to.</summary>
    public static void FreezeIfDue() {
      FanSafetyDebugOptions? current = options;
      if (current == null || !FreezeDue(DateTime.UtcNow) || Interlocked.Exchange(ref frozen, 1) != 0)
        return;
      ApplicationLog.Warning("Test switch: the sensor thread freezes now for " + Seconds(current.FreezeFor) + ".");
      bool holding = current.FreezeHoldingBus && Ring0.WaitIsaBusMutex(1000);
      try {
        Thread.Sleep(current.FreezeFor);
      } finally {
        if (holding)
          Ring0.ReleaseIsaBusMutex();
      }
      ApplicationLog.Info("Test switch: the sensor thread carries on.");
    }
  }
}
