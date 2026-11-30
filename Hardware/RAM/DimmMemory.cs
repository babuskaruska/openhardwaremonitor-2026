/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System.Collections.Generic;
using System.Globalization;

namespace OpenHardwareMonitor.Hardware.RAM {

  /// <summary>
  /// One memory module found on the SMBus, after LibreHardwareMonitor's
  /// DimmMemory: its thermal sensor (DDR4 TSE2004av or the DDR5 SPD hub) and
  /// the timings from its SPD. The SPD is read on the first update, on the
  /// sensor thread, so detection at start-up stays a handful of reads.
  /// </summary>
  internal sealed class DimmMemory : Hardware, IHardwareSpecs {

    private readonly SpdDevice device;
    private readonly ISmbus bus;
    private readonly Sensor temperature;
    private SpdInfo? info;
    private (float? Low, float? High, float? Critical, float? CriticalLow) limits;
    private bool detailsRead;

    private static readonly (string Name, System.Func<SpdTimings, double?> Get)[] timingSensors = {
      ("tCKmin (cycle time)", t => t.CycleTimeMin),
      ("tAA (CAS latency)", t => t.CasLatency),
      ("tRCD (RAS to CAS delay)", t => t.RasToCas),
      ("tRP (row precharge)", t => t.RowPrecharge),
      ("tRAS (active to precharge)", t => t.ActiveToPrecharge),
      ("tRC (active to active)", t => t.ActiveToActive),
      ("tWR (write recovery)", t => t.WriteRecovery),
      ("tRFC1 (refresh recovery)", t => t.RefreshRecovery1)
    };

    public DimmMemory(SpdDevice device, ISmbus bus, string name, ISettings settings)
      : base(name, new Identifier("ram", "dimm",
        device.Slot.ToString(CultureInfo.InvariantCulture)), settings) {
      this.device = device;
      this.bus = bus;
      temperature = new Sensor("DIMM #" + (device.Slot + 1), 0, SensorType.Temperature,
        this, settings);
      if (device.ThermalSensorAddress.HasValue)
        ActivateSensor(temperature);
    }

    public override HardwareType HardwareType {
      get { return HardwareType.RAM; }
    }

    internal SpdDevice Device {
      get { return device; }
    }

    public override void Update() {
      if (!detailsRead) {
        // The SMBus is shared. One failed read at start (another tool on
        // the bus) used to leave the module without timings and limits for
        // the whole session, so it is tried a few more times.
        detailsRead = ReadDetails() || ++detailsAttempts >= MaxDetailsAttempts;
      }
      if (device.ThermalSensorAddress.HasValue)
        temperature.Value = SpdDetector.ReadTemperature(bus, device);
    }

    private const int MaxDetailsAttempts = 5;
    private int detailsAttempts;

    /// <summary>False when the SPD should have been readable but was not.</summary>
    private bool ReadDetails() {
      byte[]? spd = SpdDetector.ReadFirstPage(bus, device);
      if (spd != null) {
        info = SpdDecoding.Decode(spd);
        for (int i = 0; i < timingSensors.Length; i++) {
          double? value = timingSensors[i].Get(info.Timings);
          if (!value.HasValue)
            continue;
          Sensor sensor = new Sensor(timingSensors[i].Name, i, SensorType.Timing, this,
            settings);
          sensor.Value = (float)value.Value;
          ActivateSensor(sensor);
        }
      }
      limits = SpdDetector.ReadLimits(bus, device);
      return spd != null || !device.FirstPageReadable;
    }

    public IReadOnlyList<HardwareSpec> GetSpecs() {
      CultureInfo c = CultureInfo.InvariantCulture;
      SpecList specs = new SpecList().Group("Module");
      SpdInfo? spd = info;
      string type = SpdDecoding.Format(device.MemoryType);
      if (spd?.ModuleType != null)
        type += " " + spd.ModuleType;
      specs.Add("Type", type);
      if (spd != null) {
        int? speed = spd.SpeedMts;
        int? cl = spd.CasLatencyClocks;
        if (speed.HasValue)
          specs.Add("JEDEC speed", SpdDecoding.Format(device.MemoryType) + "-" +
            speed.Value.ToString(c) + (cl.HasValue ? " CL" + cl.Value.ToString(c) : ""));
        int? rcd = SpdDecoding.ToClocks(spd.Timings.RasToCas, spd.Timings.CycleTimeMin);
        int? rp = SpdDecoding.ToClocks(spd.Timings.RowPrecharge, spd.Timings.CycleTimeMin);
        int? ras = SpdDecoding.ToClocks(spd.Timings.ActiveToPrecharge, spd.Timings.CycleTimeMin);
        if (cl.HasValue && rcd.HasValue && rp.HasValue && ras.HasValue)
          specs.Add("JEDEC timings", cl.Value.ToString(c) + "-" + rcd.Value.ToString(c) + "-" +
            rp.Value.ToString(c) + "-" + ras.Value.ToString(c));
        if (spd.CapacityBytes.HasValue)
          specs.Add("Capacity", (spd.CapacityBytes.Value / (1024.0 * 1024 * 1024))
            .ToString("0.#", c) + " GB");
        if (spd.DieDensityGigabits.HasValue)
          specs.Add("Die density", spd.DieDensityGigabits.Value.ToString("0.#", c) + " Gb");
        specs.Add("SPD revision", (spd.Revision >> 4).ToString(c) + "." +
          (spd.Revision & 0x0F).ToString(c));
      } else if (detailsRead && !device.FirstPageReadable) {
        specs.Add("SPD", "another program left a different SPD page selected");
      }
      specs.Add("SMBus address", "0x" + device.Address.ToString("X2", c) + " on " + bus.Name);
      specs.Add("Thermal sensor", device.ThermalSensorState);

      if (limits.High.HasValue || limits.Critical.HasValue) {
        specs.Group("Thermal sensor limits")
          .Add("Low", limits.Low, "0.##", " °C")
          .Add("High", limits.High, "0.##", " °C")
          .Add("Critical", limits.Critical, "0.##", " °C")
          .Add("Critical low", limits.CriticalLow, "0.##", " °C");
      }

      if (spd != null) {
        SpdTimings t = spd.Timings;
        double? tck = t.CycleTimeMin;
        specs.Group("SPD timings");
        void Timing(string label, double? ns) {
          if (!ns.HasValue)
            return;
          int? clocks = SpdDecoding.ToClocks(ns, tck);
          specs.Add(label, ns.Value.ToString("0.###", c) + " ns" +
            (clocks.HasValue && label != "tCKmin" && label != "tCKmax"
              ? " (" + clocks.Value.ToString(c) + " clk)" : ""));
        }
        Timing("tCKmin", t.CycleTimeMin);
        Timing("tCKmax", t.CycleTimeMax);
        Timing("tAA", t.CasLatency);
        Timing("tRCD", t.RasToCas);
        Timing("tRP", t.RowPrecharge);
        Timing("tRAS", t.ActiveToPrecharge);
        Timing("tRC", t.ActiveToActive);
        Timing("tWR", t.WriteRecovery);
        Timing("tRFC1", t.RefreshRecovery1);
        Timing("tRFC2", t.RefreshRecovery2);
        Timing(device.IsDdr5 ? "tRFCsb" : "tRFC4", t.RefreshRecovery3);
        Timing("tFAW", t.FourActivateWindow);
        Timing("tRRD_S", t.ActivateToActivateShort);
        Timing("tRRD_L", t.ActivateToActivateLong);
        Timing("tCCD_L", t.CasToCasLong);
        Timing("tWTR_S", t.WriteToReadShort);
        Timing("tWTR_L", t.WriteToReadLong);
      }
      return specs.ToList();
    }

    public override string GetReport() {
      CultureInfo c = CultureInfo.InvariantCulture;
      return "DIMM #" + (device.Slot + 1).ToString(c) + ": " +
        SpdDecoding.Format(device.MemoryType) + " at 0x" + device.Address.ToString("X2", c) +
        " on " + bus.Name + ", thermal sensor " + device.ThermalSensorState +
        (device.FirstPageReadable ? "" : ", SPD page 0 not selected") +
        System.Environment.NewLine;
    }
  }
}
