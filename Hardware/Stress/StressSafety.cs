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
using System.Threading;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>A fan the safety check watches.</summary>
  internal readonly struct FanReading {
    public FanReading(string id, string name, float? rpm, bool isGpu) {
      Id = id;
      Name = name;
      Rpm = rpm;
      IsGpu = isGpu;
    }

    public string Id { get; }
    public string Name { get; }
    public float? Rpm { get; }
    /// <summary>A graphics card fan (watched only while the card is under test).</summary>
    public bool IsGpu { get; }
  }

  /// <summary>One second of the readings the safety check needs.</summary>
  internal sealed class SafetySample {
    public float? CpuTemperature;
    public float? GpuTemperature;
    public float? GpuHotSpot;
    public IReadOnlyList<FanReading> Fans = Array.Empty<FanReading>();
  }

  /// <summary>
  /// The safety stops, as pure logic over samples and times so they can be
  /// tested with fake sensors and a fake clock. A limit has to hold for a
  /// moment before it stops the run, so one bad reading does not end an
  /// hour-long test:
  /// <list type="bullet">
  /// <item>the processor over its limit for 5 s: by default above TjMax,
  /// since a modern processor runs at TjMax by design and slows itself down
  /// to stay there (the time spent there is reported, not stopped);</item>
  /// <item>a graphics card temperature at or over its limit for 2 s;</item>
  /// <item>a fan that was seen spinning under load reading 0 for 3 s (a
  /// graphics card's fan only once the card is loaded and its fan has spun
  /// up, because cards stop their fans at idle);</item>
  /// <item>a temperature that was read at the start and then cannot be read for 5 s.</item>
  /// </list>
  /// It never writes anything: it only says "stop".
  /// </summary>
  internal sealed class StressSafety {

    internal static readonly TimeSpan TemperatureHold = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan CpuTemperatureHold = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan FanHold = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan LossHold = TimeSpan.FromSeconds(5);
    /// <summary>A fan at or above this has been seen spinning.</summary>
    internal const float SpinningRpm = 300;
    /// <summary>A fan below this counts as stopped.</summary>
    internal const float StoppedRpm = 50;

    private readonly double cpuLimit, gpuLimit, hotSpotLimit;
    private readonly bool watchCpu, watchGpu;
    private TimeSpan? cpuOverSince, gpuOverSince, hotSpotOverSince;
    private TimeSpan? cpuLostSince, gpuLostSince;
    private bool cpuSeen, gpuSeen;
    private readonly Dictionary<string, (bool Spinning, TimeSpan? StoppedSince)> fans =
      new Dictionary<string, (bool, TimeSpan?)>();

    /// <param name="watchCpu">The processor is under test (its fans and temperature reading are watched).</param>
    /// <param name="watchGpu">The graphics card is under test.</param>
    public StressSafety(double cpuLimit, double gpuLimit, double hotSpotLimit, bool watchCpu, bool watchGpu) {
      this.cpuLimit = cpuLimit;
      this.gpuLimit = gpuLimit;
      this.hotSpotLimit = hotSpotLimit;
      this.watchCpu = watchCpu;
      this.watchGpu = watchGpu;
    }

    public double CpuLimit => cpuLimit;
    public double GpuLimit => gpuLimit;
    public double HotSpotLimit => hotSpotLimit;

    /// <summary>
    /// The processor limit: the option, else TjMax + 1 (a reading above
    /// TjMax means the processor's own protection is not keeping up), else
    /// 95 °C when TjMax is unknown.
    /// </summary>
    public static double CpuLimitFor(double? option, double? tjMax) {
      if (option.HasValue && option.Value > 0)
        return option.Value;
      if (tjMax.HasValue && tjMax.Value > 60 && tjMax.Value < 130)
        return tjMax.Value + 1;
      return 95;
    }

    /// <summary>The graphics card core and hot spot limits from the options.</summary>
    public static (double Core, double HotSpot) GpuLimitsFor(double? core, double? hotSpot) {
      double c = core.HasValue && core.Value > 0 ? core.Value : 90;
      double h = hotSpot.HasValue && hotSpot.Value > 0 ? hotSpot.Value
        : core.HasValue && core.Value > 0 ? core.Value + 15 : 105;
      return (c, h);
    }

    /// <summary>
    /// Looks at one sample taken at <paramref name="now"/> (time under load).
    /// Returns the sentence to stop with, or null to go on.
    /// </summary>
    public string? Check(SafetySample s, TimeSpan now) {
      CultureInfo c = CultureInfo.InvariantCulture;

      string? reason = Over(s.CpuTemperature, cpuLimit, ref cpuOverSince, now, CpuTemperatureHold);
      if (reason != null)
        return TrF("Stopped: the processor reached {0} °C (limit {1} °C).", reason, cpuLimit.ToString("0", c));
      reason = Over(s.GpuTemperature, gpuLimit, ref gpuOverSince, now, TemperatureHold);
      if (reason != null)
        return TrF("Stopped: the graphics card reached {0} °C (limit {1} °C).", reason, gpuLimit.ToString("0", c));
      reason = Over(s.GpuHotSpot, hotSpotLimit, ref hotSpotOverSince, now, TemperatureHold);
      if (reason != null)
        return TrF("Stopped: the graphics card's hot spot reached {0} °C (limit {1} °C).", reason, hotSpotLimit.ToString("0", c));

      if (watchCpu && Lost(s.CpuTemperature, ref cpuSeen, ref cpuLostSince, now))
        return Tr("Stopped: the processor temperature could no longer be read.");
      if (watchGpu && Lost(s.GpuTemperature, ref gpuSeen, ref gpuLostSince, now))
        return Tr("Stopped: the graphics card temperature could no longer be read.");

      foreach (FanReading fan in s.Fans) {
        if (fan.IsGpu ? !watchGpu : !watchCpu)
          continue;
        fans.TryGetValue(fan.Id, out var state);
        float rpm = fan.Rpm.HasValue && !float.IsNaN(fan.Rpm.Value) ? fan.Rpm.Value : 0;
        if (rpm >= SpinningRpm) {
          state = (true, null);
        } else if (state.Spinning && rpm < StoppedRpm) {
          state.StoppedSince ??= now;
          if (now - state.StoppedSince.Value >= FanHold) {
            fans[fan.Id] = state;
            return TrF("Stopped: the fan \"{0}\" stopped while it was cooling under load.", fan.Name);
          }
        } else if (rpm >= StoppedRpm) {
          state.StoppedSince = null;
        }
        fans[fan.Id] = state;
      }
      return null;
    }

    private static string? Over(float? value, double limit, ref TimeSpan? since, TimeSpan now, TimeSpan hold) {
      if (!value.HasValue || float.IsNaN(value.Value) || value.Value < limit) {
        since = null;
        return null;
      }
      since ??= now;
      if (now - since.Value >= hold)
        return value.Value.ToString("0", CultureInfo.InvariantCulture);
      return null;
    }

    private static bool Lost(float? value, ref bool seen, ref TimeSpan? since, TimeSpan now) {
      bool valid = value.HasValue && !float.IsNaN(value.Value) && value.Value > -50;
      if (valid) {
        seen = true;
        since = null;
        return false;
      }
      if (!seen)
        return false;
      since ??= now;
      return now - since.Value >= LossHold;
    }
  }

  /// <summary>
  /// The temperature safety stop for a benchmark: once a second it reads the
  /// sensors the application already updates and, when a limit holds (the
  /// processor above TjMax for 5 s, the graphics card at 90 °C, a cooling fan
  /// stopped), cancels <see cref="Token"/> and keeps the reason. It never
  /// writes anything.
  /// </summary>
  internal sealed class BenchmarkSafetyGuard : IDisposable {

    private readonly CancellationTokenSource stop;
    private readonly StressSensors? sensors;
    private readonly StressSafety safety;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Timer? timer;
    private int busy;
    internal const int MaxFailedReads = 5;
    private int failedReads;
    private volatile string? reason;

    /// <param name="interval">How often to check; <see cref="Timeout.InfiniteTimeSpan"/> leaves it to <see cref="Check"/> (tests).</param>
    public BenchmarkSafetyGuard(IComputer? computer, CancellationToken outer, TimeSpan interval) {
      stop = CancellationTokenSource.CreateLinkedTokenSource(outer);
      if (computer != null) {
        try {
          sensors = new StressSensors(computer, null);
        } catch (Exception) {
          sensors = null;
        }
      }
      (double gpu, double hotSpot) = StressSafety.GpuLimitsFor(null, null);
      safety = new StressSafety(StressSafety.CpuLimitFor(null, sensors?.CpuTjMax), gpu, hotSpot, true, false);
      if (sensors != null && interval != Timeout.InfiniteTimeSpan)
        timer = new Timer(_ => Check(clock.Elapsed), null, interval, interval);
    }

    public CancellationToken Token => stop.Token;

    /// <summary>Why the benchmark was stopped, or null.</summary>
    public string? StopReason => reason;

    /// <summary>One check at <paramref name="now"/> (time since the start).</summary>
    internal void Check(TimeSpan now) {
      if (sensors == null || Interlocked.Exchange(ref busy, 1) != 0)
        return;
      try {
        StressReading r = sensors.Read();
        failedReads = 0;
        string? text = safety.Check(new SafetySample {
          CpuTemperature = float.IsNaN(r.CpuTemperature) ? null : r.CpuTemperature,
          GpuTemperature = float.IsNaN(r.GpuTemperature) ? null : r.GpuTemperature,
          GpuHotSpot = float.IsNaN(r.GpuHotSpot) ? null : r.GpuHotSpot,
          Fans = r.SafetyFans
        }, now);
        if (text != null && reason == null) {
          reason = Tr("The benchmark was stopped for safety.") + " " + text;
          try {
            stop.Cancel();
          } catch (ObjectDisposedException) {
          }
        }
      } catch (Exception) {
        // A sensor that cannot be read this second is checked again the next;
        // one that cannot be read at all leaves nothing watching, so stop.
        if (++failedReads >= MaxFailedReads && reason == null) {
          reason = Tr("The benchmark was stopped for safety.") + " " +
            Tr("Stopped: the processor temperature could no longer be read.");
          try {
            stop.Cancel();
          } catch (ObjectDisposedException) {
          }
        }
      } finally {
        Volatile.Write(ref busy, 0);
      }
    }

    public void Dispose() {
      if (timer != null) {
        using var done = new ManualResetEvent(false);
        if (timer.Dispose(done))
          done.WaitOne(TimeSpan.FromSeconds(2));
      }
      stop.Dispose();
    }
  }
}
