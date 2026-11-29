/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using HidSharp;

namespace OpenHardwareMonitor.Hardware.Controller {

  /// <summary>
  /// Aqua Computer devices that report their sensors in an input report:
  /// D5 NEXT, OCTO, QUADRO, high flow NEXT and Aquastream ULTIMATE. The
  /// offsets come from LibreHardwareMonitor's per-device classes, kept here
  /// as one table each. Nothing is ever written to these devices.
  /// </summary>
  internal sealed class AquaComputer : HidHardware {

    public const int VendorId = 0x0C70;

    /// <summary>One reading: a big-endian word at an offset, divided by a scale.</summary>
    internal readonly struct Channel {
      public Channel(string name, int index, SensorType type, int offset, float divisor) {
        Name = name; Index = index; Type = type; Offset = offset; Divisor = divisor;
      }
      public string Name { get; }
      public int Index { get; }
      public SensorType Type { get; }
      public int Offset { get; }
      public float Divisor { get; }
    }

    internal sealed class Model {
      public Model(string name, string key, int reportLength, int firmwareOffset,
        Channel[] channels)
      {
        Name = name; Key = key; ReportLength = reportLength;
        FirmwareOffset = firmwareOffset; Channels = channels;
      }
      public string Name { get; }
      public string Key { get; }
      public int ReportLength { get; }
      public int FirmwareOffset { get; }
      public Channel[] Channels { get; }
    }

    /// <summary>The models by product ID.</summary>
    internal static readonly IReadOnlyDictionary<int, Model> Models = new Dictionary<int, Model> {
      { 0xF00E, new Model("Aqua Computer D5 NEXT", "d5next", 1025, 13, new[] {
          new Channel("Coolant", 0, SensorType.Temperature, 87, 100),
          new Channel("Pump", 0, SensorType.Fan, 116, 1),
          new Channel("Fan", 1, SensorType.Fan, 103, 1),
          new Channel("Fan", 0, SensorType.Voltage, 97, 100),
          new Channel("Pump", 1, SensorType.Voltage, 110, 100),
          new Channel("+5V", 2, SensorType.Voltage, 57, 100),
          new Channel("+12V", 3, SensorType.Voltage, 55, 100),
          new Channel("Fan", 0, SensorType.Power, 101, 100),
          new Channel("Pump", 1, SensorType.Power, 114, 100),
          new Channel("Virtual Flow", 0, SensorType.Flow, 89, 10),
          new Channel("Fan", 0, SensorType.Level, 95, 100),
          new Channel("Pump", 1, SensorType.Level, 108, 100),
        }) },
      { 0xF011, new Model("Aqua Computer OCTO", "octo", 1025, 13,
          FanController(new[] { 61, 63, 65, 67 }, 117, 127, 8, -1)) },
      { 0xF00D, new Model("Aqua Computer QUADRO", "quadro", 210, 13,
          FanController(new[] { 52, 54, 56, 58 }, 108, 114, 4, 110)) },
      { 0xF012, new Model("Aqua Computer high flow NEXT", "highflownext", 1025, 13, new[] {
          new Channel("Coolant", 0, SensorType.Temperature, 85, 100),
          new Channel("External", 1, SensorType.Temperature, 87, 100),
          new Channel("Flow", 0, SensorType.Flow, 81, 10),
          new Channel("Water Quality", 0, SensorType.Level, 89, 100),
          new Channel("Dissipated", 0, SensorType.Power, 91, 1),
          new Channel("Coolant", 0, SensorType.Conductivity, 95, 10),
          new Channel("VCC", 0, SensorType.Voltage, 97, 100),
          new Channel("VCC USB", 1, SensorType.Voltage, 99, 100),
        }) },
      { 0xF00B, new Model("Aqua Computer Aquastream ULTIMATE", "aquastreamultimate", 104, 0x0D, new[] {
          new Channel("Coolant", 0, SensorType.Temperature, 0x2D, 100),
          new Channel("External", 1, SensorType.Temperature, 0x2F, 100),
          new Channel("Pump", 0, SensorType.Fan, 0x51, 1),
          new Channel("Fan", 1, SensorType.Fan, 0x47, 1),
          new Channel("Pump", 0, SensorType.Voltage, 0x3D, 100),
          new Channel("Fan", 1, SensorType.Voltage, 0x43, 100),
          new Channel("Pump", 0, SensorType.Current, 0x53, 1000),
          new Channel("Fan", 1, SensorType.Current, 0x41, 1000),
          new Channel("Pump", 0, SensorType.Power, 0x55, 100),
          new Channel("Fan", 1, SensorType.Power, 0x45, 100),
          new Channel("Pump", 0, SensorType.Flow, 0x37, 1),
          new Channel("Pressure (bar)", 0, SensorType.Factor, 0x57, 1000),
        }) },
    };

    /// <summary>
    /// The OCTO and QUADRO layout: temperatures, input voltage, an optional
    /// flow sensor, then a 13-byte block per fan (voltage, current, power,
    /// speed).
    /// </summary>
    internal static Channel[] FanController(int[] temperatures, int inputVoltage,
      int firstFan, int fans, int flow)
    {
      List<Channel> list = new List<Channel>();
      for (int i = 0; i < temperatures.Length; i++)
        list.Add(new Channel("Temperature #" + (i + 1).ToString(CultureInfo.InvariantCulture),
          i, SensorType.Temperature, temperatures[i], 100));
      list.Add(new Channel("Input", 0, SensorType.Voltage, inputVoltage, 100));
      if (flow >= 0)
        list.Add(new Channel("Flow", 0, SensorType.Flow, flow, 10));
      for (int i = 0; i < fans; i++) {
        string name = "Fan #" + (i + 1).ToString(CultureInfo.InvariantCulture);
        int b = firstFan + 13 * i;
        list.Add(new Channel(name, i + 1, SensorType.Voltage, b, 100));
        list.Add(new Channel(name, i, SensorType.Current, b + 2, 1000));
        list.Add(new Channel(name, i, SensorType.Power, b + 4, 100));
        list.Add(new Channel(name, i, SensorType.Fan, b + 6, 1));
      }
      return list.ToArray();
    }

    private readonly Model model;
    private readonly byte[] report;
    private readonly Sensor[] sensors;

    public AquaComputer(HidDevice device, Model model, int index, ISettings settings)
      : base(model.Name, new Identifier("aquacomputer", model.Key,
          index.ToString(CultureInfo.InvariantCulture)), device, settings)
    {
      this.model = model;
      report = new byte[Math.Max(model.ReportLength, device.GetMaxInputReportLength())];
      HidStream? stream = Stream;
      if (stream == null)
        throw new System.IO.IOException("The device cannot be opened.");
      // The device pushes a report about once a second on its own; give the
      // first one time to arrive.
      int count;
      stream.ReadTimeout = FirstReportTimeoutMs;
      try {
        count = stream.Read(report, 0, report.Length);
      } finally {
        stream.ReadTimeout = TimeoutMs;
      }
      if (count <= model.FirmwareOffset + 1)
        throw new System.IO.IOException("The device sent a short report.");
      FirmwareVersion = HidDecode.UInt16BE(report, model.FirmwareOffset);

      sensors = new Sensor[model.Channels.Length];
      for (int i = 0; i < sensors.Length; i++) {
        Channel c = model.Channels[i];
        sensors[i] = new Sensor(c.Name, c.Index, c.Type, this, settings);
      }
      Decode();
    }

    public int FirmwareVersion { get; }

    public override HardwareType HardwareType {
      get { return HardwareType.Cooler; }
    }

    protected override IEnumerable<Sensor> ReadingSensors {
      get { return sensors; }
    }

    protected override void Read(HidStream stream) {
      int count;
      try {
        count = stream.Read(report, 0, report.Length);
      } catch (TimeoutException) {
        // Reports come at the device's own pace, so a poll can fall between
        // two of them. Keep the last readings unless the device has really
        // gone quiet; reopening the stream every time only lost readings.
        if (++missedReports < MaxMissedReports)
          return;
        missedReports = 0;
        throw;
      }
      missedReports = 0;
      if (count < model.ReportLength / 2)
        throw new System.IO.IOException("The device sent a short report.");
      Decode();
    }

    private const int FirstReportTimeoutMs = 3000;
    internal const int MaxMissedReports = 6;
    private int missedReports;

    private void Decode() {
      for (int i = 0; i < sensors.Length; i++) {
        float? value = DecodeChannel(report, model.Channels[i]);
        sensors[i].Value = value;
        // Unconnected sensors (0x7FFF) stay hidden until they report.
        if (value.HasValue)
          ActivateSensor(sensors[i]);
      }
    }

    internal static float? DecodeChannel(byte[] data, Channel channel) {
      ushort? raw = HidDecode.AquaValue(data, channel.Offset);
      if (!raw.HasValue)
        return null;
      // Temperatures are signed hundredths of a degree.
      if (channel.Type == SensorType.Temperature)
        return (short)raw.Value / channel.Divisor;
      return raw.Value / channel.Divisor;
    }
  }
}
