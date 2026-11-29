/*
 
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.
 
  Copyright (C) 2009-2012 Michael Möller <mmoeller@openhardwaremonitor.org>
	
*/

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Collections;

namespace OpenHardwareMonitor.Hardware {

  public enum SensorType {
    Voltage, // V
    Clock, // MHz
    Temperature, // °C
    Load, // %
    Fan, // RPM
    Flow, // L/h
    Control, // %
    Level, // %
    Factor, // 1
    Power, // W
    Data, // GB = 2^30 Bytes    
    SmallData, // MB = 2^20 Bytes
    Throughput, // MB/s = 2^20 Bytes/s
    Limit, // 1 while a limit (thermal, power, current) holds the hardware back, else 0
    Current, // A
    Frequency, // Hz
    Energy, // mWh
    TimeSpan, // s
    Timing, // ns
    Noise, // dBA
    Conductivity, // µS/cm
    Humidity, // %
  }

  public struct SensorValue {
    private readonly float value;
    private readonly DateTime time;

    public SensorValue(float value, DateTime time) {
      this.value = value;
      this.time = time;
    }

    public float Value { get { return value; } }
    public DateTime Time { get { return time; } }
  }

  public interface ISensor : IElement {

    IHardware Hardware { get; }

    SensorType SensorType { get; }
    Identifier Identifier { get; }

    string Name { get; set; }
    int Index { get; }

    bool IsDefaultHidden { get; }

    IReadOnlyArray<IParameter> Parameters { get; }

    float? Value { get; }
    float? Min { get; }
    float? Max { get; }

    void ResetMin();
    void ResetMax();

    IEnumerable<SensorValue> Values { get; }

    IControl Control { get; }

    // Confidence and customisation (1.0). Default members keep other
    // implementations (test doubles, plug-ins) compiling unchanged.

    /// <summary>Where the current reading comes from.</summary>
    SensorSource Source { get { return Value.HasValue ? SensorSource.Measured : SensorSource.NoReading; } }

    /// <summary>
    /// How the reading is obtained, in plain words, for a non-measured
    /// <see cref="Source"/> ("Worked out from …"); null when it is a plain
    /// hardware reading.
    /// </summary>
    string SourceDetail { get { return null; } }

    /// <summary>Problems seen in the recent readings; <see cref="SensorQuality.Good"/> when none.</summary>
    SensorQuality Quality { get { return SensorQuality.Good; } }

    /// <summary>The most important quality problem in plain words, or null.</summary>
    string QualityReason { get { return null; } }

    /// <summary>The average since the application started or the last reset.</summary>
    float? Average { get { return null; } }

    void ResetAverage() { }

    /// <summary>The name the hardware gives the sensor, before any rename.</summary>
    string DefaultName { get { return Name; } }

    /// <summary>
    /// The user's correction, applied to every reading before anything sees
    /// it (the interface, logging, alerts, the web server, MQTT). Setting it
    /// stores it in the settings.
    /// </summary>
    SensorCorrection Correction { get { return SensorCorrection.None; } set { } }

    /// <summary>The last reading before the <see cref="Correction"/>.</summary>
    float? RawValue { get { return Value; } }
  }

}
