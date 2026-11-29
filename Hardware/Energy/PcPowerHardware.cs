/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

namespace OpenHardwareMonitor.Hardware.Energy {

  /// <summary>
  /// "This PC": the energy engine's results as ordinary sensors, so the
  /// tray, the gadget, logging, the overlay, Prometheus and MQTT show them
  /// like any other. Its own update does nothing; <see cref="EnergyService.Sample"/>
  /// writes the values after every other part has been read.
  /// </summary>
  internal sealed class PcPowerHardware : Hardware {

    public PcPowerHardware(ISettings settings)
      : base("This PC", new Identifier("pc"), settings) {
      Wall = Add("PC power (wall)", 0, SensorType.Power);
      Cpu = Add("CPU", 1, SensorType.Power);
      Gpu = Add("GPU", 2, SensorType.Power);
      Rest = Add("Rest", 3, SensorType.Power);
      Loss = Add("Power supply losses", 4, SensorType.Power);
      Today = Add("Today", 0, SensorType.Energy);
      Total = Add("Total", 1, SensorType.Energy);
      // Until the first sample says otherwise (EnergyService.MarkSources).
      Wall.SetSource(SensorSource.Estimated, EnergyService.WallEstimated);
      Cpu.SetSource(SensorSource.Estimated, EnergyService.PartEstimated);
      Gpu.SetSource(SensorSource.Estimated, EnergyService.PartEstimated);
      Rest.SetSource(SensorSource.Estimated, EnergyService.RestEstimated);
      Loss.SetSource(SensorSource.Estimated, EnergyService.LossEstimated);
      Today.SetSource(SensorSource.Estimated, EnergyService.EnergyEstimated);
      Total.SetSource(SensorSource.Estimated, EnergyService.EnergyEstimated);
    }

    public readonly Sensor Wall;
    public readonly Sensor Cpu;
    public readonly Sensor Gpu;
    public readonly Sensor Rest;
    public readonly Sensor Loss;
    /// <summary>Energy since local midnight, mWh.</summary>
    public readonly Sensor Today;
    /// <summary>Energy since tracking began, mWh; only grows (until the data is reset).</summary>
    public readonly Sensor Total;

    private Sensor Add(string name, int index, SensorType type) {
      Sensor sensor = new Sensor(name, index, type, this, settings);
      ActivateSensor(sensor);
      return sensor;
    }

    public override HardwareType HardwareType {
      get { return HardwareType.PowerMonitor; }
    }

    public override void Update() {
    }

    /// <summary>Clears every value (energy tracking off or no reading).</summary>
    public void Clear() {
      Wall.Value = null;
      Cpu.Value = null;
      Gpu.Value = null;
      Rest.Value = null;
      Loss.Value = null;
      Today.Value = null;
      Total.Value = null;
    }

    public override string GetReport() {
      return "This PC\r\n\r\n Whole-PC power and energy computed by Open Hardware Monitor from the other sensors.\r\n\r\n";
    }
  }

  /// <summary>The group holding <see cref="PcPowerHardware"/>.</summary>
  internal sealed class PcPowerGroup : IGroup {

    private readonly PcPowerHardware hardware;

    public PcPowerGroup(PcPowerHardware hardware) {
      this.hardware = hardware;
    }

    public IHardware[] Hardware {
      get { return new IHardware[] { hardware }; }
    }

    public string GetReport() {
      return "";
    }

    public void Close() {
      hardware.Close();
    }
  }
}
