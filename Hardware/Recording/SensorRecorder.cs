/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Recording {

  /// <summary>One sensor's readings during a recording; NaN where it had none.</summary>
  public sealed class RecordedSensor {

    internal RecordedSensor(ISensor sensor, int padding) {
      Identifier = sensor.Identifier.ToString();
      Name = sensor.Name;
      DefaultName = sensor.DefaultName;
      HardwareName = sensor.Hardware.Name;
      HardwareType = sensor.Hardware.HardwareType;
      SensorType = sensor.SensorType;
      IsHidden = sensor.IsDefaultHidden;
      for (int i = 0; i < padding; i++)
        values.Add(float.NaN);
    }

    internal RecordedSensor(string identifier, string name, string hardwareName,
      HardwareType hardwareType, SensorType sensorType) {
      Identifier = identifier;
      Name = name;
      DefaultName = name;
      HardwareName = hardwareName;
      HardwareType = hardwareType;
      SensorType = sensorType;
    }

    internal readonly List<float> values = new List<float>();

    public string Identifier { get; }
    /// <summary>The name shown, which the user may have changed.</summary>
    public string Name { get; }

    /// <summary>
    /// The hardware's own name for the sensor. The report finds its sensors
    /// (CPU Package, GPU Core...) by this, so a renamed sensor is not lost.
    /// </summary>
    public string DefaultName { get; }

    public string HardwareName { get; }
    public HardwareType HardwareType { get; }
    public SensorType SensorType { get; }
    public bool IsHidden { get; }

    public IReadOnlyList<float> Values {
      get { return values; }
    }
  }

  /// <summary>A finished recording: every sensor, sampled at every update.</summary>
  public sealed class SensorRecording {

    internal SensorRecording(DateTime startUtc, DateTime endUtc, List<DateTime> times,
      List<RecordedSensor> sensors, bool truncated, CpuPowerLimits? powerLimits,
      uint? microcode) {
      StartUtc = startUtc;
      EndUtc = endUtc;
      Times = times;
      Sensors = sensors;
      Truncated = truncated;
      PowerLimits = powerLimits;
      MicrocodeRevision = microcode;
    }

    public DateTime StartUtc { get; }
    public DateTime EndUtc { get; }

    /// <summary>When each sample was taken (UTC).</summary>
    public IReadOnlyList<DateTime> Times { get; }

    public IReadOnlyList<RecordedSensor> Sensors { get; }

    /// <summary>True when the recording stopped at its size limit.</summary>
    public bool Truncated { get; }

    /// <summary>The processor's limits at the end of the recording, when known.</summary>
    public CpuPowerLimits? PowerLimits { get; }

    [CLSCompliant(false)]
    public uint? MicrocodeRevision { get; }

    public TimeSpan Duration {
      get { return EndUtc - StartUtc; }
    }
  }

  /// <summary>
  /// Records every sensor at every update between <see cref="Start"/> and
  /// <see cref="Stop"/>, for example around a benchmark, so the run can be
  /// analysed afterwards. All methods run under the hardware lock, on the
  /// sensor thread for <see cref="Tick"/>.
  /// </summary>
  public sealed class SensorRecorder {

    /// <summary>
    /// About 5.5 hours at one sample a second. 200 sensors take about 16 MB
    /// at the limit; beyond it the recording stops by itself.
    /// </summary>
    public const int MaxSamples = 20000;

    private readonly IComputer computer;
    private readonly Func<DateTime> clock;
    private readonly Dictionary<string, RecordedSensor> byId =
      new Dictionary<string, RecordedSensor>(StringComparer.Ordinal);
    private readonly List<RecordedSensor> sensors = new List<RecordedSensor>();
    private readonly List<DateTime> times = new List<DateTime>();
    private readonly SensorVisitor visitor;
    private DateTime startUtc;
    private bool truncated;
    private int sample;

    public SensorRecorder(IComputer computer, Func<DateTime>? clock = null) {
      this.computer = computer ?? throw new ArgumentNullException(nameof(computer));
      this.clock = clock ?? (() => DateTime.UtcNow);
      visitor = new SensorVisitor(Record);
    }

    public bool IsRecording { get; private set; }

    /// <summary>True when the last recording ended at <see cref="MaxSamples"/>.</summary>
    public bool ReachedLimit {
      get { return truncated; }
    }

    public DateTime StartedUtc {
      get { return startUtc; }
    }

    public int SampleCount {
      get { return times.Count; }
    }

    public void Start() {
      byId.Clear();
      sensors.Clear();
      times.Clear();
      truncated = false;
      startUtc = clock();
      IsRecording = true;
    }

    /// <summary>Takes one sample. Call after each sensor update.</summary>
    public void Tick() {
      if (!IsRecording)
        return;
      if (times.Count >= MaxSamples) {
        truncated = true;
        IsRecording = false;
        return;
      }
      sample = times.Count;
      times.Add(clock());
      computer.Accept(visitor);
      // Sensors that disappeared, or had nothing to visit, get a gap.
      foreach (RecordedSensor recorded in sensors)
        while (recorded.values.Count <= sample)
          recorded.values.Add(float.NaN);
    }

    private void Record(ISensor sensor) {
      string id = sensor.Identifier.ToString();
      if (!byId.TryGetValue(id, out RecordedSensor? recorded)) {
        recorded = new RecordedSensor(sensor, sample);
        byId[id] = recorded;
        sensors.Add(recorded);
      }
      if (recorded.values.Count > sample)
        return;
      float? value = sensor.Value;
      recorded.values.Add(value.HasValue && float.IsFinite(value.Value)
        ? value.Value : float.NaN);
    }

    /// <summary>Ends the recording and hands over its data.</summary>
    public SensorRecording Stop() {
      IsRecording = false;
      CpuPowerLimits? limits = null;
      uint? microcode = null;
      foreach (IHardware hardware in computer.Hardware) {
        if (hardware is ICpuDetails cpu) {
          limits ??= cpu.PowerLimits;
          microcode ??= cpu.MicrocodeRevision;
        }
      }
      SensorRecording recording = new SensorRecording(startUtc,
        times.Count > 0 ? times[times.Count - 1] : clock(), new List<DateTime>(times),
        new List<RecordedSensor>(sensors), truncated, limits, microcode);
      byId.Clear();
      sensors.Clear();
      times.Clear();
      return recording;
    }
  }
}
