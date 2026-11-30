/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.History {

  /// <summary>A sensor to record, with the loads its band follows and the part it belongs to.</summary>
  internal sealed class HistoryChoice {
    public HistoryChoice(ISensor sensor, string part, string? load, string? extraLoad) {
      Sensor = sensor;
      Part = part;
      Load = load;
      ExtraLoad = extraLoad;
    }

    public readonly ISensor Sensor;
    public readonly string Part;
    public readonly string? Load;
    public readonly string? ExtraLoad;
  }

  /// <summary>
  /// Which sensors the long history records by default, found the way cooling
  /// health finds its components (<see cref="CoolingDetector"/>): processor
  /// package temperature, power and load; graphics card temperature, hot spot,
  /// power and load; drive temperatures; every fan speed; the PC's power at the
  /// wall ("This PC"). The user adds and removes sensors on top; the loads the
  /// recorded sensors are matched by are always recorded too.
  /// </summary>
  internal static class HistoryDefaults {

    public const string WallSensor = "/pc/power/0";

    public static List<HistoryChoice> Choose(IComputer computer, ICollection<string> added, ICollection<string> removed) {
      List<ComponentBinding> components = new List<ComponentBinding>();
      List<AmbientCandidate> ambient = new List<AmbientCandidate>();
      try {
        CoolingDetector.Detect(computer, components, ambient);
      } catch (Exception) {
        components.Clear();   // a sensor tree half built while hardware opens: try again on the next change
      }

      Dictionary<string, ISensor> all = new Dictionary<string, ISensor>(StringComparer.Ordinal);
      computer.Accept(new SensorVisitor(sensor => {
        string id = sensor.Identifier.ToString();
        if (!all.ContainsKey(id))
          all.Add(id, sensor);
      }));

      ISensor? cpuLoad = null, gpuLoad = null;
      foreach (ComponentBinding c in components) {
        if (c.Kind == CoolingComponentKind.Cpu && cpuLoad == null)
          cpuLoad = c.Load;
        if (c.Kind == CoolingComponentKind.Gpu && gpuLoad == null)
          gpuLoad = c.Load;
      }
      string? cpu = cpuLoad?.Identifier.ToString();
      string? gpu = gpuLoad?.Identifier.ToString();

      List<HistoryChoice> result = new List<HistoryChoice>();
      HashSet<string> taken = new HashSet<string>(StringComparer.Ordinal);
      void Take(ISensor? sensor, string part, string? load, string? extra) {
        if (sensor == null)
          return;
        string id = sensor.Identifier.ToString();
        if (removed.Contains(id) || !taken.Add(id))
          return;
        // A sensor is not matched against itself.
        if (load == id)
          load = null;
        if (extra == id)
          extra = null;
        result.Add(new HistoryChoice(sensor, part, load, extra));
      }

      foreach (ComponentBinding c in components) {
        string? load = c.Load?.Identifier.ToString();
        string? extra = c.ExtraLoad?.Identifier.ToString();
        switch (c.Kind) {
          case CoolingComponentKind.Cpu:
            Take(c.Temperature, "cpu", load, extra);
            Take(c.Power, "cpu", load, extra);
            Take(c.Load, "cpu", null, null);
            break;
          case CoolingComponentKind.Gpu:
            Take(c.Temperature, "gpu", load, extra);
            Take(c.Secondary, "gpu", load, extra);
            Take(c.Power, "gpu", load, extra);
            Take(c.Load, "gpu", null, null);
            break;
          case CoolingComponentKind.Drive:
            Take(c.Temperature, "drive", load, extra);
            break;
        }
      }
      foreach (ISensor sensor in all.Values)
        if (sensor.SensorType == SensorType.Fan) {
          Take(sensor, "fan", cpu, gpu);
          // The fan's setting (duty) beside its speed: fan wear compares the
          // speed at the same setting over weeks.
          string fanId = sensor.Identifier.ToString();
          string? control = FanWearHistory.ControlFor(fanId);
          if (control != null && !removed.Contains(fanId) && all.TryGetValue(control, out ISensor? duty) &&
            duty.SensorType == SensorType.Control)
            Take(duty, "fan", null, null);
        }
      if (all.TryGetValue(WallSensor, out ISensor? wall))
        Take(wall, "pc", cpu, gpu);

      // The user's own additions, matched by the load of their part.
      foreach (string id in added) {
        if (!all.TryGetValue(id, out ISensor? sensor))
          continue;
        HardwareType? type = sensor.Hardware?.HardwareType;
        if (type == HardwareType.CPU) {
          Take(sensor, "cpu", cpu, null);
        } else if (type.HasValue && CoolingDetector.IsGpu(type.Value)) {
          string? own = null;
          foreach (ComponentBinding c in components)
            if (c.Kind == CoolingComponentKind.Gpu && c.Temperature.Hardware == sensor.Hardware)
              own = c.Load?.Identifier.ToString();
          Take(sensor, "gpu", own ?? gpu, null);
        } else {
          Take(sensor, type == HardwareType.HDD ? "drive" : type == HardwareType.RAM ? "memory" : "other", cpu, gpu);
        }
      }

      // The loads every recorded sensor is matched by, even if taken out by hand.
      foreach (HistoryChoice choice in result.ToArray()) {
        foreach (string? load in new[] { choice.Load, choice.ExtraLoad }) {
          if (load == null || taken.Contains(load) || !all.TryGetValue(load, out ISensor? sensor))
            continue;
          taken.Add(load);
          result.Add(new HistoryChoice(sensor, sensor.Hardware != null && CoolingDetector.IsGpu(sensor.Hardware.HardwareType)
            ? "gpu" : "cpu", null, null));
        }
      }
      return result;
    }
  }
}
