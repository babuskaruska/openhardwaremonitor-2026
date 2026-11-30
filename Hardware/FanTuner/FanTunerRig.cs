/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Diagnostics;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.Hardware {

  /// <summary>
  /// The curve tuner's readings over the computer's sensors. It only reads
  /// values the sensor thread already updates; it never updates or writes
  /// hardware.
  /// </summary>
  public sealed class ComputerFanTunerRig : IFanTunerRig {

    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly SensorIndex index;
    private readonly StressSensors? safety;
    private readonly string sourceIdentifier;
    private readonly string controlIdentifier;
    private readonly string? speedIdentifier;

    /// <param name="computer">The computer.</param>
    /// <param name="sourceIdentifier">The temperature the target applies to.</param>
    /// <param name="controlIdentifier">The fan's control sensor (its value is the duty).</param>
    /// <param name="speedIdentifier">The fan's speed sensor from detection, if paired.</param>
    public ComputerFanTunerRig(IComputer computer, string sourceIdentifier, string controlIdentifier,
      string? speedIdentifier) {
      if (computer == null)
        throw new ArgumentNullException(nameof(computer));
      this.sourceIdentifier = sourceIdentifier;
      this.controlIdentifier = controlIdentifier;
      this.speedIdentifier = speedIdentifier;
      index = new SensorIndex(computer);
      index.Refresh();
      try {
        safety = new StressSensors(computer, null);
      } catch (Exception) {
        safety = null;
      }
    }

    /// <summary>The processor limit the stress test uses (TjMax + 1, else 95 °C).</summary>
    public double CpuLimit {
      get { return StressSafety.CpuLimitFor(null, safety?.CpuTjMax); }
    }

    public double NowSeconds {
      get { return clock.Elapsed.TotalSeconds; }
    }

    private float? Value(string? identifier) {
      if (identifier == null || !index.TryGet(identifier, out ISensor? sensor) || sensor == null)
        return null;
      float? v = sensor.Value;
      return v.HasValue && float.IsFinite(v.Value) ? v : null;
    }

    private static float? Finite(float value) {
      return float.IsFinite(value) ? value : null;
    }

    public FanTunerSample Read() {
      // Sensors that come or go (a USB cooler) are found again.
      index.Refresh();
      StressReading? reading = null;
      try {
        reading = safety?.Read();
      } catch (Exception) {
        reading = null;
      }
      return new FanTunerSample(Value(sourceIdentifier),
        reading != null ? Finite(reading.CpuTemperature) : null,
        reading != null ? Finite(reading.GpuTemperature) : null,
        reading != null ? Finite(reading.GpuHotSpot) : null,
        Value(speedIdentifier),
        reading != null ? Finite(reading.CpuPower) : null,
        Value(controlIdentifier));
    }
  }

  /// <summary>
  /// The tuner's controlled load: the processor stress test at a moderate
  /// level (medium data on every thread: steady heat, well below the widest
  /// vector instructions). The stress engine keeps its own safety stops.
  /// </summary>
  public sealed class StressFanTunerLoad : IFanTunerLoad {

    private readonly StressService service;
    private bool started;

    public StressFanTunerLoad(StressService service) {
      this.service = service ?? throw new ArgumentNullException(nameof(service));
    }

    public string Description {
      get { return Tr("Processor stress test, moderate (medium data, every thread)"); }
    }

    public bool Start(out string? problem) {
      problem = null;
      if (service.IsRunning) {
        problem = Tr("a stability test is already running");
        return false;
      }
      try {
        service.Start(new StressOptions {
          Kind = StressKind.Cpu,
          Intensity = StressIntensity.Medium,
          // Longer than the tuner's budget; the tuner stops it when it ends.
          Duration = TimeSpan.FromMinutes(25),
          StopOnError = true
        });
        started = true;
        return true;
      } catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException) {
        problem = ex.Message;
        return false;
      }
    }

    public void Stop() {
      if (started)
        service.Stop();
      started = false;
    }

    public bool IsRunning {
      get { return started && service.IsRunning; }
    }

    public string? StopReason {
      get { return started && !service.IsRunning ? service.Status?.Message : null; }
    }
  }
}
