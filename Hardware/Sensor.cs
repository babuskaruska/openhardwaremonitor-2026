/*
 
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.
 
  Copyright (C) 2009-2012 Michael Möller <mmoeller@openhardwaremonitor.org>
	
*/

using System;
using System.Collections.Generic;
using System.Globalization;
using OpenHardwareMonitor.Collections;

namespace OpenHardwareMonitor.Hardware {

  internal class Sensor : ISensor {

    private readonly string defaultName;
    private string name;
    private readonly int index;
    private readonly bool defaultHidden;
    private readonly SensorType sensorType;
    private readonly Hardware hardware;
    private readonly ReadOnlyArray<IParameter> parameters;
    private float? currentValue;
    private float? minValue;
    private float? maxValue;
    // Packed to 8 bytes a sample; see SensorValueHistory.
    private readonly SensorValueHistory values = new SensorValueHistory();
    private readonly ISettings settings;
    private IControl control;
    
    private float sum;
    private int count;

    // Confidence and customisation; see ISensor. All value types, so an
    // update allocates nothing.
    private SensorSource source = SensorSource.Measured;
    private string sourceDetail;
    private SensorCorrection correction = SensorCorrection.None;
    private bool hasCorrection;
    private float? rawValue;
    private SensorQualityTracker quality;
    private double averageSum;
    private long averageCount;
    private float loadReference = float.NaN;
    private sbyte countsForSystem = -1;
    private bool everHadValue;

    public Sensor(string name, int index, SensorType sensorType,
      Hardware hardware, ISettings settings) : 
      this(name, index, sensorType, hardware, null, settings) { }

    public Sensor(string name, int index, SensorType sensorType,
      Hardware hardware, ParameterDescription[] parameterDescriptions, 
      ISettings settings) :
      this(name, index, false, sensorType, hardware,
        parameterDescriptions, settings) { }

    public Sensor(string name, int index, bool defaultHidden, 
      SensorType sensorType, Hardware hardware, 
      ParameterDescription[] parameterDescriptions, ISettings settings) 
    {           
      this.index = index;
      this.defaultHidden = defaultHidden;
      this.sensorType = sensorType;
      this.hardware = hardware;
      Parameter[] parameters = new Parameter[parameterDescriptions == null ?
        0 : parameterDescriptions.Length];
      for (int i = 0; i < parameters.Length; i++ ) 
        parameters[i] = new Parameter(parameterDescriptions[i], this, settings);
      this.parameters = parameters;

      this.settings = settings;
      this.defaultName = name; 
      this.name = settings.GetValue(
        new Identifier(Identifier, "name").ToString(), name);
      correction = SensorCorrection.Parse(settings.GetValue(
        new Identifier(Identifier, CorrectionSetting).ToString(), null));
      hasCorrection = !correction.IsNone;

      GetSensorValuesFromSettings();

      hardware.Closing += delegate(IHardware h) {
        SensorValue[] copy = new SensorValue[values.Count];
        values.CopyTo(copy, 0);
        StoreHistory(SensorHistory.Encode(copy, copy.Length, sensorType));
        closed = true;
      };
    }

    private bool closed;

    /// <summary>
    /// True once the hardware has closed and written the final history.
    /// Read under the hardware lock.
    /// </summary>
    internal bool IsClosed {
      get { return closed; }
    }

    /// <summary>
    /// Copies the samples into <paramref name="buffer"/>, growing it when
    /// needed, and returns how many there are. Call under the hardware lock.
    /// </summary>
    internal int CopyValues(ref SensorValue[] buffer) {
      if (buffer == null || buffer.Length < values.Count)
        buffer = new SensorValue[values.Count + values.Count / 8 + 16];
      values.CopyTo(buffer, 0);
      return values.Count;
    }

    /// <summary>Stores a string from <see cref="SensorHistory.Encode"/>.</summary>
    internal void StoreHistory(string encoded) {
      string name = new Identifier(Identifier, "values").ToString();
      if (string.IsNullOrEmpty(encoded))
        settings.Remove(name);
      else
        settings.SetValue(name, encoded);
    }

    private void GetSensorValuesFromSettings() {
      string name = new Identifier(Identifier, "values").ToString();
      DateTime now = DateTime.UtcNow;
      DateTime oldest = now - SensorHistory.Retention;
      foreach (SensorValue value in SensorHistory.Decode(settings.GetValue(name, null))) {
        if (value.Time > now)
          break;
        if (value.Time >= oldest)
          AppendValue(value.Value, value.Time);
      }
      if (values.Count > 0)
        AppendValue(float.NaN, now);

      // The stored string stays in the settings. It used to be removed to save
      // memory, but the settings are now also saved while running, and a save
      // before this sensor next writes its history would have dropped it.
    }

    private void AppendValue(float value, DateTime time) {
      if (values.Count >= 2 && values.ValueAt(values.Count - 1) == value &&
        values.ValueAt(values.Count - 2) == value) {
        values.Last = new SensorValue(value, time);
        return;
      }

      values.Append(value, time);
    }

    public IHardware Hardware {
      get { return hardware; }
    }

    public SensorType SensorType {
      get { return sensorType; }
    }

    private Identifier identifier;

    // Built once: it never changes, and fan curves, alerts, the recorder and
    // the interface look sensors up by it after every update. Building it each
    // time cost about 450 bytes of garbage per call.
    public Identifier Identifier {
      get {
        return identifier ??= new Identifier(hardware.Identifier,
          sensorType.ToString().ToLowerInvariant(),
          index.ToString(CultureInfo.InvariantCulture));
      }
    }

    public string Name {
      get { 
        return name; 
      }
      set {
        if (!string.IsNullOrEmpty(value)) 
          name = value;          
        else 
          name = defaultName;
        settings.SetValue(new Identifier(Identifier, "name").ToString(), name);
      }
    }

    public int Index {
      get { return index; }
    }

    public bool IsDefaultHidden {
      get { return defaultHidden; }
    }

    public IReadOnlyArray<IParameter> Parameters {
      get { return parameters; }
    }

    public float? Value {
      get { 
        return currentValue; 
      }
      set {
        DateTime now = DateTime.UtcNow;
        while (values.Count > 0 && now - values.First.Time > SensorHistory.Retention)
          values.RemoveFirst();

        // The one place a correction is applied: everything else (history,
        // min/max, the interface, logging, alerts, integrations) reads the
        // corrected value from here, so nothing applies it twice.
        rawValue = value;
        if (hasCorrection && value.HasValue)
          value = correction.Apply(value.Value);

        if (sensorType == SensorType.Load && value.HasValue)
          TrackLoad(value.Value);
        quality.Observe(value, sensorType, now, hardware.loadChanges, LoadActivity.System);

        if (value.HasValue) {
          sum += value.Value;
          count++;
          if (count == SensorHistory.ReadingsPerSample) {
            AppendValue(sum / count, now);
            sum = 0;
            count = 0;
          }
          everHadValue = true;
          if (float.IsFinite(value.Value)) {
            averageSum += value.Value;
            averageCount++;
          }
        }

        this.currentValue = value;
        // A NaN kept as the minimum or maximum would never be replaced:
        // every comparison with it is false.
        if (minValue > value || !minValue.HasValue || float.IsNaN(minValue.Value))
          minValue = value;
        if (maxValue < value || !maxValue.HasValue || float.IsNaN(maxValue.Value))
          maxValue = value;
      }
    }

    /// <summary>Counts large moves of a load, for the stuck-sensor check.</summary>
    private void TrackLoad(float value) {
      if (!float.IsFinite(value))
        return;
      if (float.IsNaN(loadReference)) {
        loadReference = value;
        return;
      }
      if (Math.Abs(value - loadReference) < SensorQualityTracker.LoadStep)
        return;
      loadReference = value;
      hardware.loadChanges++;
      if (countsForSystem < 0) {
        HardwareType type = hardware.HardwareType;
        countsForSystem = (sbyte)(type == HardwareType.CPU || type == HardwareType.GpuNvidia ||
          type == HardwareType.GpuAti || type == HardwareType.GpuIntel ? 1 : 0);
      }
      if (countsForSystem > 0)
        LoadActivity.System++;
    }

    public float? Min { get { return minValue; } }
    public float? Max { get { return maxValue; } }

    public void ResetMin() {
      minValue = null;
    }

    public void ResetMax() {
      maxValue = null;
    }

    public float? Average {
      get {
        long n = averageCount;
        return n > 0 ? (float)(averageSum / n) : (float?)null;
      }
    }

    public void ResetAverage() {
      averageSum = 0;
      averageCount = 0;
    }

    public float? RawValue { get { return rawValue; } }

    public string DefaultName { get { return defaultName; } }

    /// <summary>Settings key under the identifier for <see cref="Correction"/>.</summary>
    public const string CorrectionSetting = "correction";

    public SensorCorrection Correction {
      get { return correction; }
      set {
        if (value.Equals(correction))
          return;
        correction = value;
        hasCorrection = !value.IsNone;
        string key = new Identifier(Identifier, CorrectionSetting).ToString();
        if (hasCorrection)
          settings.SetValue(key, value.Serialize());
        else
          settings.Remove(key);
        // A new scale: earlier extremes, the average and quality counts no
        // longer compare with the readings to come.
        minValue = null;
        maxValue = null;
        ResetAverage();
        quality.Reset();
        if (rawValue.HasValue)
          currentValue = hasCorrection ? correction.Apply(rawValue.Value) : rawValue;
      }
    }

    /// <summary>
    /// Marks how the hardware code obtains this reading. Cheap: call it on
    /// every update when the source can change (the energy estimate).
    /// </summary>
    internal void SetSource(SensorSource source, string detail) {
      this.source = source;
      this.sourceDetail = detail;
    }

    public SensorSource Source {
      get {
        if (!currentValue.HasValue)
          return SensorSource.NoReading;
        if (hasCorrection)
          return SensorSource.Calibrated;
        return source;
      }
    }

    public string SourceDetail {
      get {
        if (!currentValue.HasValue)
          return !everHadValue
            ? "No reading: not supported at this access level, or the hardware gives none."
            : "No reading at the moment.";
        if (!hasCorrection)
          return sourceDetail;
        string text = "Corrected by you: " + DescribeCorrection(correction, sensorType) + ".";
        if (correction.CalibratedUtc.HasValue)
          text += " Calibrated on " + correction.CalibratedUtc.Value.ToLocalTime()
            .ToString("d MMM yyyy", CultureInfo.InvariantCulture) +
            (correction.Method != null ? " against a " + correction.Method.ToLowerInvariant() : "") + ".";
        if (sourceDetail != null)
          text += " " + sourceDetail;
        return text;
      }
    }

    /// <summary>"× 1.020 + 1.5 °C", "+ 2 °C"; for people.</summary>
    public static string DescribeCorrection(SensorCorrection correction, SensorType type) {
      CultureInfo c = CultureInfo.CurrentCulture;
      string unit = SensorTypeInfo.Unit(type);
      string text = "";
      if (correction.Multiplier != 1)
        text = "× " + correction.Multiplier.ToString("0.000", c);
      if (correction.Offset != 0)
        text += (text.Length > 0 ? " " : "") + (correction.Offset < 0 ? "− " : "+ ") +
          Math.Abs(correction.Offset).ToString("0.###", c) + (unit.Length > 0 ? " " + unit : "");
      return text.Length > 0 ? text : "none";
    }

    public SensorQuality Quality {
      get { return quality.Evaluate(DateTime.UtcNow); }
    }

    public string QualityReason {
      get { return quality.Describe(sensorType, DateTime.UtcNow); }
    }

    public IEnumerable<SensorValue> Values {
      get { return values; }
    }    

    public void Accept(IVisitor visitor) {
      if (visitor == null)
        throw new ArgumentNullException("visitor");
      visitor.VisitSensor(this);
    }

    public void Traverse(IVisitor visitor) {
      foreach (IParameter parameter in parameters)
        parameter.Accept(visitor);
    }

    public IControl Control {
      get {
        return control;
      }
      internal set {
        this.control = value;
      }
    }
  }
}
