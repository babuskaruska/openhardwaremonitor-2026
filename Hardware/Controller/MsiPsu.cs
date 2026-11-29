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
  /// MSI power supplies with a USB link (MEG Ai1300P). Ported from
  /// LibreHardwareMonitor's MsiPsu and its UsbApi; reads only.
  /// </summary>
  internal sealed class MsiPsu : HidHardware {

    public const int VendorId = 0x0DB0;
    public static readonly int[] ProductIds = { 0x56D4 };

    // Positions of the LINEAR11 words in the basic information reply.
    internal const int Volts12 = 10, Amps12 = 11, Volts5 = 12, Amps5 = 13,
      Volts3 = 14, Amps3 = 15, PowerOut = 16, Efficiency = 17, Temperature = 18,
      FanRpm = 19;

    private readonly byte[] request = new byte[65];
    private readonly byte[] reply;
    private readonly List<(Sensor Sensor, int Word)> readings =
      new List<(Sensor, int)>();
    private readonly Sensor runtime;

    public MsiPsu(HidDevice device, int index, ISettings settings)
      : base("MSI PSU", new Identifier("msipsu",
          index.ToString(CultureInfo.InvariantCulture)), device, settings)
    {
      reply = new byte[Math.Max(64, device.GetMaxInputReportLength())];
      HidStream? stream = Stream;
      if (stream == null)
        throw new System.IO.IOException("The power supply cannot be opened.");
      if (Request(stream, 0xFA, 0x51)) {
        string product = HidDecode.Ascii(reply, 3, 40);
        if (product.Length > 0)
          Name = "MSI " + product;
      }

      Add("PSU Fan", 0, SensorType.Fan, FanRpm);
      Add("Case", 0, SensorType.Temperature, Temperature);
      Add("+12V", 0, SensorType.Voltage, Volts12);
      Add("+5V", 1, SensorType.Voltage, Volts5);
      Add("+3.3V", 2, SensorType.Voltage, Volts3);
      Add("+12V", 0, SensorType.Current, Amps12);
      Add("+5V", 1, SensorType.Current, Amps5);
      Add("+3.3V", 2, SensorType.Current, Amps3);
      Add("Efficiency", 0, SensorType.Level, Efficiency);
      Add("Output", 0, SensorType.Power, PowerOut);
      runtime = new Sensor("Total Uptime", 0, SensorType.TimeSpan, this, settings);
      ActivateSensor(runtime);
    }

    public override HardwareType HardwareType {
      get { return HardwareType.Psu; }
    }

    private void Add(string name, int index, SensorType type, int word) {
      Sensor sensor = new Sensor(name, index, type, this, settings);
      readings.Add((sensor, word));
      ActivateSensor(sensor);
    }

    protected override IEnumerable<Sensor> ReadingSensors {
      get {
        foreach (var reading in readings)
          yield return reading.Sensor;
        yield return runtime;
      }
    }

    protected override void Read(HidStream stream) {
      if (Request(stream, 0x51, 0xE0)) {
        foreach (var (sensor, word) in readings)
          sensor.Value = DecodeWord(reply, word);
      } else {
        foreach (var reading in readings)
          reading.Sensor.Value = null;
      }
      runtime.Value = Request(stream, 0x51, 0xD1) ?
        BitConverter.ToInt32(reply, 2) / 100 : null;
    }

    /// <summary>The n-th LINEAR11 word of a basic information reply.</summary>
    internal static float DecodeWord(byte[] reply, int word) {
      // The reply data starts at byte 2; word n sits at data[2n + 1].
      return HidDecode.Linear11(HidDecode.UInt16LE(reply, 2 + word * 2 + 1));
    }

    private bool Request(HidStream stream, byte first, byte second) {
      Array.Clear(request);
      request[1] = first;
      request[2] = second;
      stream.Write(request);
      int count = stream.Read(reply, 0, reply.Length);
      return count >= 44 && reply[0] == request[0] && reply[1] == request[1];
    }
  }
}
