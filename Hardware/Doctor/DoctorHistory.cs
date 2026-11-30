/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using Energy = OpenHardwareMonitor.Hardware.Energy;

namespace OpenHardwareMonitor.Hardware.Doctor {

  /// <summary>The readings the PC doctor looks at, whatever sensor carries them on this PC.</summary>
  public enum DoctorSignal {
    CpuTemperature,
    GpuTemperature,
    CpuPower,
    GpuPower,
    CpuLoad,
    GpuLoad,
    /// <summary>The processor core voltage (Vcore), from the processor or the Super I/O chip.</summary>
    CpuVoltage,
    /// <summary>What the power supply delivers (its own telemetry).</summary>
    PsuOutputPower,
    /// <summary>What the power supply draws from the wall (its own telemetry).</summary>
    PsuInputPower,
    PsuTemperature,
    PsuFan,
    /// <summary>The power supply's own efficiency figure (MSI), in %.</summary>
    PsuEfficiency,
    Rail12V,
    Rail5V,
    Rail3V3
  }

  /// <summary>One point of a signal's history: the mean and the highest reading over a short span.</summary>
  public readonly struct SignalSample {
    public SignalSample(DateTime timeUtc, double value, double max) {
      TimeUtc = timeUtc;
      Value = value;
      Max = max;
    }
    public SignalSample(DateTime timeUtc, double value) : this(timeUtc, value, value) { }
    public DateTime TimeUtc { get; }
    public double Value { get; }
    public double Max { get; }
  }

  /// <summary>Which sensor carries a signal on this PC, so every number can name its source.</summary>
  public sealed class SignalBinding {
    public DoctorSignal Signal { get; init; }
    /// <summary>The sensor's identifier ("/lpc/nct6798d/voltage/2"), for a history store keyed by it.</summary>
    public string Identifier { get; init; } = "";
    public string SensorName { get; init; } = "";
    public string HardwareName { get; init; } = "";
    public HardwareType HardwareType { get; init; }
    /// <summary>True when the reading is approximate: a Super I/O rail depends on the board's resistor scaling.</summary>
    public bool Approximate { get; init; }
    /// <summary>
    /// For a processor or graphics card temperature: the chip's limit when
    /// it is known (the processor's TjMax, the stress test's graphics core
    /// limit), in °C; else null.
    /// </summary>
    public double? TemperatureLimit { get; init; }

    /// <summary>"+12V on Nuvoton NCT6798D".</summary>
    public string Source => TrF("{0} on {1}", SensorName, HardwareName);
  }

  /// <summary>
  /// Where the PC doctor reads past readings from. The default adapter
  /// (<see cref="SensorTreeHistorySource"/>) is the 24-hour history every
  /// sensor keeps; a longer history plugs in by implementing this.
  /// Implementations must be safe to read from a pool thread.
  /// </summary>
  public interface ISensorHistorySource {
    /// <summary>"the 24-hour sensor history", for evidence and limits sentences.</summary>
    string Name { get; }
    /// <summary>How far back the history reaches at most.</summary>
    TimeSpan Retention { get; }
    /// <summary>The sensor behind a signal, or null when this PC has none.</summary>
    SignalBinding? Binding(DoctorSignal signal);
    /// <summary>The samples from <paramref name="fromUtc"/> up to (not including) <paramref name="untilUtc"/>, oldest first.</summary>
    IReadOnlyList<SignalSample> Read(DoctorSignal signal, DateTime fromUtc, DateTime untilUtc);
    /// <summary>
    /// How long the sample at <paramref name="timeUtc"/> summarises, for
    /// counting minutes: 30 seconds in the 24-hour history; a minute or a
    /// quarter hour in the long history, depending on its age.
    /// </summary>
    TimeSpan SampleSpan(DoctorSignal signal, DateTime timeUtc) => SensorTreeHistorySource.BucketSize;
  }

  /// <summary>A history held in memory: for tests, renders, and as the snapshot the sensor tree adapter fills.</summary>
  public class MemoryHistorySource : ISensorHistorySource {

    private readonly Dictionary<DoctorSignal, List<SignalSample>> series = new Dictionary<DoctorSignal, List<SignalSample>>();
    private readonly Dictionary<DoctorSignal, SignalBinding> bindings = new Dictionary<DoctorSignal, SignalBinding>();

    public MemoryHistorySource(string name, TimeSpan retention) {
      Name = name;
      Retention = retention;
    }

    public string Name { get; }
    public TimeSpan Retention { get; }

    /// <summary>Sets a signal's binding and samples (sorted here).</summary>
    public void Set(SignalBinding binding, IEnumerable<SignalSample> samples) {
      bindings[binding.Signal] = binding;
      List<SignalSample> list = new List<SignalSample>(samples);
      list.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));
      series[binding.Signal] = list;
    }

    /// <summary>Test and render shortcut: a signal with a made-up sensor name.</summary>
    public void Set(DoctorSignal signal, string sensorName, string hardwareName, IEnumerable<SignalSample> samples,
      bool approximate = false) {
      Set(new SignalBinding {
        Signal = signal, SensorName = sensorName, HardwareName = hardwareName, Approximate = approximate,
        Identifier = "/" + signal.ToString().ToLowerInvariant()
      }, samples);
    }

    public SignalBinding? Binding(DoctorSignal signal) {
      return bindings.TryGetValue(signal, out SignalBinding? b) ? b : null;
    }

    public IReadOnlyList<SignalSample> Read(DoctorSignal signal, DateTime fromUtc, DateTime untilUtc) {
      if (!series.TryGetValue(signal, out List<SignalSample>? list) || list.Count == 0)
        return Array.Empty<SignalSample>();
      int start = First(list, fromUtc);
      List<SignalSample> result = new List<SignalSample>();
      for (int i = start; i < list.Count && list[i].TimeUtc < untilUtc; i++)
        result.Add(list[i]);
      return result;
    }

    private static int First(List<SignalSample> list, DateTime time) {
      int lo = 0, hi = list.Count;
      while (lo < hi) {
        int mid = (lo + hi) >> 1;
        if (list[mid].TimeUtc < time)
          lo = mid + 1;
        else
          hi = mid;
      }
      return lo;
    }
  }

  /// <summary>
  /// The default history source: a snapshot of the 24-hour history the
  /// sensors keep (saved with the settings every ten minutes), reduced to
  /// 30-second means and peaks so the analysis can run on a pool thread
  /// without touching the sensor tree.
  /// </summary>
  public sealed class SensorTreeHistorySource : MemoryHistorySource {

    public static readonly TimeSpan BucketSize = TimeSpan.FromSeconds(30);

    private SensorTreeHistorySource() : base(Tr("the 24-hour sensor history"), SensorHistory.Retention) { }

    /// <summary>Copies the history of every signal's sensor. Call on the thread that owns the sensor tree (under the poller lock).</summary>
    public static SensorTreeHistorySource Capture(IComputer computer) {
      SensorTreeHistorySource source = new SensorTreeHistorySource();
      foreach ((SignalBinding binding, ISensor sensor) in DoctorSignals.Find(computer))
        source.Set(binding, Reduce(sensor.Values, BucketSize));
      return source;
    }

    /// <summary>Means and peaks over fixed buckets; a bucket with no reading is left out (a gap stays a gap).</summary>
    internal static List<SignalSample> Reduce(IEnumerable<SensorValue> values, TimeSpan bucket) {
      List<SignalSample> list = new List<SignalSample>();
      long size = Math.Max(1, bucket.Ticks);
      long current = long.MinValue;
      double sum = 0, max = double.NegativeInfinity;
      int count = 0;
      void Flush() {
        if (count > 0)
          list.Add(new SignalSample(new DateTime(current, DateTimeKind.Utc), sum / count, max));
        sum = 0;
        max = double.NegativeInfinity;
        count = 0;
      }
      foreach (SensorValue v in values) {
        if (float.IsNaN(v.Value) || float.IsInfinity(v.Value))
          continue;
        long key = v.Time.Ticks - v.Time.Ticks % size;
        if (key != current) {
          Flush();
          current = key;
        }
        sum += v.Value;
        max = Math.Max(max, v.Value);
        count++;
      }
      Flush();
      return list;
    }
  }

  /// <summary>Finds the sensor for each signal, by the names the hardware code gives them.</summary>
  public static class DoctorSignals {

    private static readonly string[] CpuTemperatures = { "CPU Package", "Core (Tctl/Tdie)", "CPU Tctl", "Core (Tctl)",
      "Tctl", "CPU Core Max", "Core Max", "CPU Cores", "CPU CCD Max" };
    private static readonly string[] GpuTemperatures = { "GPU Core", "GPU", "GPU Package", "GPU Temperature", "GPU Edge" };
    private static readonly string[] CpuPowers = { "CPU PPT", "CPU Package", "Package", "Package Power" };
    private static readonly string[] GpuPowers = { "GPU Power", "GPU Package", "GPU Board Power", "GPU PPT", "GPU Total",
      "GPU Core" };
    private static readonly string[] CpuLoads = { "CPU Total", "Total" };
    private static readonly string[] GpuLoads = { "GPU Core", "D3D 3D", "GPU" };
    private static readonly string[] CpuVoltages = { "CPU Core", "Vcore", "CPU VCore", "Core" };
    private static readonly string[] PsuInputs = { "Input", "Input Power", "Power In", "Total Input", "AC Input" };
    private static readonly string[] PsuOutputs = { "Output", "Output Power", "Power Out", "Total Output", "Total" };
    private static readonly string[] Rails12 = { "+12V", "12V", "+12V Rail" };
    private static readonly string[] Rails5 = { "+5V", "5V", "+5V Rail" };
    private static readonly string[] Rails33 = { "+3.3V", "3.3V", "+3.3V Rail", "3VCC", "VCC3V" };

    /// <summary>Each signal this PC has, with its sensor. Call on the thread that owns the sensor tree.</summary>
    public static List<(SignalBinding Binding, ISensor Sensor)> Find(IComputer computer) {
      List<IHardware> all = new List<IHardware>();
      try {
        foreach (IHardware h in computer.Hardware ?? Array.Empty<IHardware>())
          Flatten(h, all);
      } catch (Exception) {
        return new List<(SignalBinding, ISensor)>();
      }
      Dictionary<DoctorSignal, (SignalBinding, ISensor)> found = new Dictionary<DoctorSignal, (SignalBinding, ISensor)>();
      void Take(DoctorSignal signal, IHardware h, SensorType type, string[] names, bool approximate = false) {
        if (found.ContainsKey(signal))
          return;
        ISensor? s = Pick(h, type, names);
        if (s == null)
          return;
        double? limit = signal == DoctorSignal.CpuTemperature ? TjMax(s)
          : signal == DoctorSignal.GpuTemperature ? Stress.StressService.DefaultGpuTemperatureLimit : (double?)null;
        found[signal] = (new SignalBinding {
          Signal = signal, Identifier = s.Identifier.ToString(), SensorName = s.Name, HardwareName = h.Name,
          HardwareType = h.HardwareType, Approximate = approximate, TemperatureLimit = limit
        }, s);
      }
      // The power supply's own telemetry first: its rails are measured, the board's are scaled estimates.
      foreach (IHardware h in all) {
        if (h.HardwareType != HardwareType.Psu)
          continue;
        Take(DoctorSignal.PsuOutputPower, h, SensorType.Power, PsuOutputs);
        Take(DoctorSignal.PsuInputPower, h, SensorType.Power, PsuInputs);
        Take(DoctorSignal.PsuTemperature, h, SensorType.Temperature, new[] { "Case", "VRM", "Temperature" });
        Take(DoctorSignal.PsuFan, h, SensorType.Fan, new[] { "PSU Fan", "Fan" });
        Take(DoctorSignal.PsuEfficiency, h, SensorType.Level, new[] { "Efficiency" });
        Take(DoctorSignal.Rail12V, h, SensorType.Voltage, Rails12);
        Take(DoctorSignal.Rail5V, h, SensorType.Voltage, Rails5);
        Take(DoctorSignal.Rail3V3, h, SensorType.Voltage, Rails33);
      }
      foreach (IHardware h in all) {
        switch (h.HardwareType) {
          case HardwareType.CPU:
            Take(DoctorSignal.CpuTemperature, h, SensorType.Temperature, CpuTemperatures);
            Take(DoctorSignal.CpuPower, h, SensorType.Power, CpuPowers);
            Take(DoctorSignal.CpuLoad, h, SensorType.Load, CpuLoads);
            Take(DoctorSignal.CpuVoltage, h, SensorType.Voltage, CpuVoltages);
            break;
          case HardwareType.GpuNvidia:
          case HardwareType.GpuAti:
          case HardwareType.GpuIntel:
            if (Energy.PowerRules.IsIntegratedGpuName(h.HardwareType, h.Name))
              break;
            Take(DoctorSignal.GpuTemperature, h, SensorType.Temperature, GpuTemperatures);
            Take(DoctorSignal.GpuPower, h, SensorType.Power, GpuPowers);
            Take(DoctorSignal.GpuLoad, h, SensorType.Load, GpuLoads);
            break;
        }
      }
      foreach (IHardware h in all) {
        if (h.HardwareType != HardwareType.SuperIO)
          continue;
        Take(DoctorSignal.Rail12V, h, SensorType.Voltage, Rails12, true);
        Take(DoctorSignal.Rail5V, h, SensorType.Voltage, Rails5, true);
        Take(DoctorSignal.Rail3V3, h, SensorType.Voltage, Rails33, true);
        Take(DoctorSignal.CpuVoltage, h, SensorType.Voltage, CpuVoltages, true);
      }
      return new List<(SignalBinding, ISensor)>(found.Values);
    }

    /// <summary>The processor temperature's TjMax parameter, when it has a plausible one.</summary>
    internal static double? TjMax(ISensor sensor) {
      try {
        foreach (IParameter parameter in sensor.Parameters) {
          if (!parameter.Name.TrimStart().StartsWith("TjMax", StringComparison.OrdinalIgnoreCase))
            continue;
          float value = parameter.Value;
          return float.IsFinite(value) && value >= 60 && value <= 130 ? value : (double?)null;
        }
      } catch (Exception) {
      }
      return null;
    }

    private static void Flatten(IHardware hardware, List<IHardware> all) {
      all.Add(hardware);
      foreach (IHardware sub in hardware.SubHardware ?? Array.Empty<IHardware>())
        Flatten(sub, all);
    }

    private static ISensor? Pick(IHardware hardware, SensorType type, string[] names) {
      ISensor[] sensors = hardware.Sensors ?? Array.Empty<ISensor>();
      foreach (string name in names)
        foreach (ISensor sensor in sensors)
          if (sensor.SensorType == type && string.Equals(sensor.DefaultName, name, StringComparison.OrdinalIgnoreCase))
            return sensor;
      return null;
    }

    /// <summary>"processor temperature", for sentences.</summary>
    public static string Noun(DoctorSignal signal) {
      switch (signal) {
        case DoctorSignal.CpuTemperature: return Tr("processor temperature");
        case DoctorSignal.GpuTemperature: return Tr("graphics card temperature");
        case DoctorSignal.CpuPower: return Tr("processor power");
        case DoctorSignal.GpuPower: return Tr("graphics card power");
        case DoctorSignal.CpuLoad: return Tr("processor load");
        case DoctorSignal.GpuLoad: return Tr("graphics card load");
        case DoctorSignal.CpuVoltage: return Tr("processor core voltage");
        case DoctorSignal.PsuOutputPower: return Tr("power supply output");
        case DoctorSignal.PsuInputPower: return Tr("power supply input");
        case DoctorSignal.PsuTemperature: return Tr("power supply temperature");
        case DoctorSignal.PsuFan: return Tr("power supply fan");
        case DoctorSignal.PsuEfficiency: return Tr("power supply efficiency");
        case DoctorSignal.Rail12V: return Tr("+12 V rail");
        case DoctorSignal.Rail5V: return Tr("+5 V rail");
        default: return Tr("+3.3 V rail");
      }
    }
  }
}
