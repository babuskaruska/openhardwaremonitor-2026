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

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>Where a reading comes from, as the reports show it.</summary>
  public enum ReportSensorSource {
    /// <summary>Read from the hardware's own sensor.</summary>
    Measured,
    /// <summary>Worked out by Open Hardware Monitor from other readings or rules of thumb.</summary>
    Estimated,
    /// <summary>Measured or estimated, then corrected against a physical meter the user compared it with.</summary>
    Calibrated,
    /// <summary>This part cannot report it here (or not with the current access).</summary>
    Unsupported
  }

  /// <summary>
  /// The one place reports ask where a reading comes from. Until every
  /// sensor carries its own source, it uses what is known today: the energy
  /// engine's estimated parts and wall power source, and that "This PC" is
  /// computed. Set <see cref="Resolve"/> to the sensor's own source once it
  /// exists; a null answer falls back to these rules.
  /// </summary>
  public static class SensorSourceAdapter {

    /// <summary>The sensor's own source, when the application knows it. Null falls back to the rules below.</summary>
    public static Func<ISensor, ReportSensorSource?>? Resolve { get; set; } = FromSensor;

    /// <summary>
    /// The sensor model's own source when it says more than the default:
    /// Measured (also the default of sensors that never set one) falls back
    /// to the rules in <see cref="Of"/>, so derived sensors are not counted
    /// as measured by accident. An exact computation counts as measured.
    /// </summary>
    public static ReportSensorSource? FromSensor(ISensor sensor) {
      switch (sensor.Source) {
        case SensorSource.Measured:
          return null;
        case SensorSource.Computed:
          return ReportSensorSource.Measured;
        case SensorSource.Estimated:
          return ReportSensorSource.Estimated;
        case SensorSource.Calibrated:
          return ReportSensorSource.Calibrated;
        default:
          return ReportSensorSource.Unsupported;
      }
    }

    /// <summary>The source of a reading, given what the energy engine reported.</summary>
    public static ReportSensorSource Of(ISensor sensor, Energy.EnergyReport? energy) {
      ReportSensorSource? own = null;
      try {
        own = Resolve?.Invoke(sensor);
      } catch (Exception) {
        own = null;
      }
      if (own.HasValue)
        return own.Value;
      IHardware? hardware = sensor.Hardware;
      if (hardware != null && hardware.HardwareType == HardwareType.PowerMonitor) {
        // "This PC": the wall figure follows the engine's source; the parts follow its flags.
        if (sensor.SensorType == SensorType.Power && sensor.Index == 0 && energy?.Now != null)
          return energy.Now.Source == Energy.PowerSource.MeasuredPsu ? ReportSensorSource.Measured
            : energy.Now.Source == Energy.PowerSource.Calibrated ? ReportSensorSource.Calibrated
            : ReportSensorSource.Estimated;
        if (sensor.SensorType == SensorType.Power && energy?.Now != null) {
          string id = sensor.Index == 1 ? "cpu" : sensor.Index == 2 ? "gpu" : "";
          if (id.Length > 0)
            foreach (Energy.PowerPart part in energy.Now.Parts)
              if (part.Id == id || part.Id.StartsWith(id + "/", StringComparison.Ordinal))
                return part.Estimated ? ReportSensorSource.Estimated : ReportSensorSource.Measured;
        }
        return ReportSensorSource.Estimated;
      }
      if (sensor.DefaultName.IndexOf("estimated", StringComparison.OrdinalIgnoreCase) >= 0)
        return ReportSensorSource.Estimated;
      return ReportSensorSource.Measured;
    }
  }

  /// <summary>Sensor coverage of one part: what it measures, what is estimated and what it cannot report.</summary>
  public sealed class CoverageRow {
    public string Part { get; init; } = "";
    /// <summary>The caption code: CPU, GPU, MB, RAM, SSD, BAT, USB, PC.</summary>
    public string Kind { get; init; } = "";
    public IReadOnlyList<string> Measured { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Estimated { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Calibrated { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Unsupported { get; init; } = Array.Empty<string>();
    public int MeasuredCount { get; init; }
    public int EstimatedCount { get; init; }
    /// <summary>Why something is missing, when it is known (for example "needs PawnIO").</summary>
    public string? Note { get; init; }
  }

  /// <summary>Builds the coverage table from the live sensor tree. Call on the thread that owns it.</summary>
  public static class SensorCoverage {

    public static string KindName(SensorType type) {
      switch (type) {
        case SensorType.Temperature: return Tr("Temperatures");
        case SensorType.Clock: return Tr("Clocks");
        case SensorType.Load: return Tr("Loads");
        case SensorType.Power: return Tr("Power");
        case SensorType.Voltage: return Tr("Voltages");
        case SensorType.Current: return Tr("Currents");
        case SensorType.Fan: return Tr("Fan speeds");
        case SensorType.Control: return Tr("Fan controls");
        case SensorType.Flow: return Tr("Flow");
        case SensorType.Level: return Tr("Levels");
        case SensorType.Energy: return Tr("Energy");
        case SensorType.Data:
        case SensorType.SmallData: return Tr("Memory use");
        case SensorType.Throughput: return Tr("Throughput");
        case SensorType.Timing: return Tr("Timings");
        case SensorType.Factor: return Tr("Counters");
        case SensorType.Frequency: return Tr("Frequencies");
        case SensorType.TimeSpan: return Tr("Times");
        case SensorType.Limit: return Tr("Limits");
        default: return type.ToString();
      }
    }

    /// <summary>The kinds of reading people expect from a part, to tell what is missing.</summary>
    private static SensorType[] Expected(HardwareType type) {
      switch (type) {
        case HardwareType.CPU: return new[] { SensorType.Temperature, SensorType.Power, SensorType.Clock, SensorType.Load, SensorType.Voltage };
        case HardwareType.GpuNvidia:
        case HardwareType.GpuAti:
        case HardwareType.GpuIntel: return new[] { SensorType.Temperature, SensorType.Power, SensorType.Clock, SensorType.Load, SensorType.Fan };
        case HardwareType.Mainboard: return new[] { SensorType.Temperature, SensorType.Fan, SensorType.Voltage };
        case HardwareType.HDD: return new[] { SensorType.Temperature, SensorType.Level };
        case HardwareType.RAM: return new[] { SensorType.Load, SensorType.Temperature };
        case HardwareType.Battery: return new[] { SensorType.Level, SensorType.Energy };
        default: return Array.Empty<SensorType>();
      }
    }

    internal static string Code(HardwareType type) {
      switch (type) {
        case HardwareType.CPU: return "CPU";
        case HardwareType.GpuNvidia:
        case HardwareType.GpuAti:
        case HardwareType.GpuIntel: return "GPU";
        case HardwareType.Mainboard: return "MB";
        case HardwareType.RAM: return "RAM";
        case HardwareType.HDD: return "SSD";
        case HardwareType.Battery: return "BAT";
        case HardwareType.Network: return "NET";
        case HardwareType.PowerMonitor: return "PC";
        default: return "USB";
      }
    }

    public static List<CoverageRow> Build(IComputer computer, Energy.EnergyReport? energy, AccessTier tier) {
      List<CoverageRow> rows = new List<CoverageRow>();
      IHardware[] roots;
      try {
        roots = computer.Hardware ?? Array.Empty<IHardware>();
      } catch (Exception) {
        return rows;
      }
      foreach (IHardware h in roots) {
        if (h.HardwareType == HardwareType.Network)
          continue; // throughput counters only; nothing to judge health by
        SortedSet<string> measured = new SortedSet<string>(StringComparer.Ordinal);
        SortedSet<string> estimated = new SortedSet<string>(StringComparer.Ordinal);
        SortedSet<string> calibrated = new SortedSet<string>(StringComparer.Ordinal);
        HashSet<SensorType> present = new HashSet<SensorType>();
        int measuredCount = 0, estimatedCount = 0;
        void Visit(IHardware hardware) {
          foreach (ISensor s in InventoryBuilder.Sensors(hardware)) {
            if (!s.Value.HasValue || !float.IsFinite(s.Value.Value))
              continue;
            present.Add(s.SensorType);
            string kind = KindName(s.SensorType);
            switch (SensorSourceAdapter.Of(s, energy)) {
              case ReportSensorSource.Estimated: estimated.Add(kind); estimatedCount++; break;
              case ReportSensorSource.Calibrated: calibrated.Add(kind); estimatedCount++; break;
              case ReportSensorSource.Unsupported: break;
              default: measured.Add(kind); measuredCount++; break;
            }
          }
          foreach (IHardware sub in hardware.SubHardware ?? Array.Empty<IHardware>())
            Visit(sub);
        }
        Visit(h);
        List<string> unsupported = new List<string>();
        foreach (SensorType type in Expected(h.HardwareType))
          if (!present.Contains(type))
            unsupported.Add(KindName(type));
        string? note = null;
        if (unsupported.Count > 0 && tier != AccessTier.Deep &&
          (h.HardwareType == HardwareType.CPU || h.HardwareType == HardwareType.Mainboard || h.HardwareType == HardwareType.RAM))
          note = Tr("Needs the PawnIO driver and administrator rights (Settings › Hardware access).");
        else if (h.HardwareType == HardwareType.CPU && energy != null && energy.CpuPowerEstimated)
          note = Tr("Processor power is estimated from its load and limits.");
        if (h.HardwareType == HardwareType.PowerMonitor)
          note = energy?.Now?.Source == Energy.PowerSource.MeasuredPsu
            ? Tr("Wall power comes from the power supply's own telemetry.")
            : energy?.Now?.Source == Energy.PowerSource.Calibrated
              ? Tr("Computed from the parts and corrected against your wall meter reading.")
              : Tr("Computed from the parts plus rules of thumb for the rest; a plug-in wall meter is more accurate.");
        if (measured.Count + estimated.Count + calibrated.Count + unsupported.Count == 0)
          continue;
        rows.Add(new CoverageRow {
          Part = h.Name,
          Kind = Code(h.HardwareType),
          Measured = new List<string>(measured),
          Estimated = new List<string>(estimated),
          Calibrated = new List<string>(calibrated),
          Unsupported = unsupported,
          MeasuredCount = measuredCount,
          EstimatedCount = estimatedCount,
          Note = note
        });
      }
      return rows;
    }

    /// <summary>"12 measured · 2 estimated".</summary>
    public static string Count(CoverageRow row) {
      CultureInfo c = CultureInfo.InvariantCulture;
      return row.EstimatedCount > 0
        ? TrF("{0} measured · {1} estimated", row.MeasuredCount.ToString(c), row.EstimatedCount.ToString(c))
        : TrF("{0} measured", row.MeasuredCount.ToString(c));
    }
  }
}
