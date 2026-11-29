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
  /// Corsair HXi and RMi power supplies with a USB link. Ported from
  /// LibreHardwareMonitor's CorsairPsu and its UsbApi. Only reading
  /// commands are sent: the protocol has configuration commands too, and a
  /// wrong one can lock up the microcontroller.
  /// </summary>
  internal sealed class CorsairPsu : HidHardware {

    public const int VendorId = 0x1B1C;

    /// <summary>The supported product IDs and their models.</summary>
    public static readonly IReadOnlyDictionary<int, string> Models = new Dictionary<int, string> {
      { 0x1C03, "HX550i" }, { 0x1C04, "HX650i" }, { 0x1C05, "HX750i" },
      { 0x1C06, "HX850i" }, { 0x1C07, "HX1000i" }, { 0x1C1E, "HX1000i" },
      { 0x1C08, "HX1200i" }, { 0x1C1F, "HX1500i" }, { 0x1C09, "RM550i" },
      { 0x1C0A, "RM650i" }, { 0x1C0B, "RM750i" }, { 0x1C0C, "RM850i" },
      { 0x1C0D, "RM1000i" },
    };

    internal enum Command : byte {
      SelectRail = 0x00,
      InputVolts = 0x88,
      InputAmps = 0x89,
      RailVolts = 0x8B,
      RailAmps = 0x8C,
      Temperature0 = 0x8D,
      Temperature1 = 0x8E,
      FanRpm = 0x90,
      RailWatts = 0x96,
      VendorString = 0x99,
      ProductString = 0x9A,
      TotalUptime = 0xD1,
      Uptime = 0xD2,
      TotalWatts = 0xEE,
      Init = 0xFE,
    }

    private readonly byte[] command = new byte[65];
    private readonly byte[] reply;
    private readonly List<(Sensor Sensor, Command Command, byte Rail)> readings =
      new List<(Sensor, Command, byte)>();
    private readonly Sensor[] railPower = new Sensor[3];
    private readonly Sensor totalOutput;

    public CorsairPsu(HidDevice device, int index, ISettings settings)
      : base("Corsair " + (Models.TryGetValue(device.ProductID, out string? model) ?
          model : "PSU"), new Identifier("corsairpsu",
          index.ToString(CultureInfo.InvariantCulture)), device, settings)
    {
      reply = new byte[Math.Max(64, device.GetMaxInputReportLength())];
      HidStream? stream = Stream;
      if (stream == null)
        throw new System.IO.IOException("The power supply cannot be opened.");

      // The init command has its length and command bytes swapped.
      Send(stream, (byte)Command.Init, (Command)3, 0);
      string vendor = Send(stream, 3, Command.VendorString, 0) ?
        HidDecode.Ascii(reply, 3, 16) : "";
      string product = Send(stream, 3, Command.ProductString, 0) ?
        HidDecode.Ascii(reply, 3, 16) : "";
      if (product.Length > 0)
        Name = (vendor.Length > 0 ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(
          vendor.ToLowerInvariant()) + " " : "Corsair ") + product;

      Add("VRM", 0, SensorType.Temperature, Command.Temperature0);
      Add("Case", 1, SensorType.Temperature, Command.Temperature1);
      Add("PSU Fan", 0, SensorType.Fan, Command.FanRpm);
      Add("Input", 0, SensorType.Voltage, Command.InputVolts);
      Add("+12V", 1, SensorType.Voltage, Command.RailVolts, 0);
      Add("+5V", 2, SensorType.Voltage, Command.RailVolts, 1);
      Add("+3.3V", 3, SensorType.Voltage, Command.RailVolts, 2);
      // Not every model measures the input current.
      if (TryGet(stream, Command.InputAmps, 0).HasValue)
        Add("Input", 0, SensorType.Current, Command.InputAmps);
      Add("+12V", 1, SensorType.Current, Command.RailAmps, 0);
      Add("+5V", 2, SensorType.Current, Command.RailAmps, 1);
      Add("+3.3V", 3, SensorType.Current, Command.RailAmps, 2);
      railPower[0] = Add("+12V", 0, SensorType.Power, Command.RailWatts, 0);
      railPower[1] = Add("+5V", 1, SensorType.Power, Command.RailWatts, 1);
      railPower[2] = Add("+3.3V", 2, SensorType.Power, Command.RailWatts, 2);
      Add("Input", 3, SensorType.Power, Command.TotalWatts);
      totalOutput = new Sensor("Output", 4, SensorType.Power, this, settings);
      ActivateSensor(totalOutput);
      Add("Uptime", 0, SensorType.TimeSpan, Command.Uptime);
      Add("Total Uptime", 1, SensorType.TimeSpan, Command.TotalUptime);
    }

    public override HardwareType HardwareType {
      get { return HardwareType.Psu; }
    }

    private Sensor Add(string name, int index, SensorType type, Command cmd, byte rail = 0) {
      Sensor sensor = new Sensor(name, index, type, this, settings);
      readings.Add((sensor, cmd, rail));
      ActivateSensor(sensor);
      return sensor;
    }

    protected override IEnumerable<Sensor> ReadingSensors {
      get {
        foreach (var reading in readings)
          yield return reading.Sensor;
        yield return totalOutput;
      }
    }

    protected override void Read(HidStream stream) {
      foreach (var (sensor, cmd, rail) in readings)
        sensor.Value = TryGet(stream, cmd, rail);
      float? sum = null;
      foreach (Sensor rail in railPower)
        if (rail.Value.HasValue)
          sum = (sum ?? 0) + rail.Value.Value;
      totalOutput.Value = sum;
    }

    private float? TryGet(HidStream stream, Command cmd, byte rail) {
      switch (cmd) {
        case Command.RailVolts:
        case Command.RailAmps:
        case Command.RailWatts:
          // Rail commands act on the rail chosen last (0 = 12 V, 1 = 5 V, 2 = 3.3 V).
          if (!Send(stream, 2, Command.SelectRail, rail))
            return null;
          break;
      }
      if (!Send(stream, 3, cmd, 0))
        return null;
      return Decode(cmd, reply, 3);
    }

    /// <summary>A reply's value: LINEAR11 for measurements, seconds for uptimes.</summary>
    internal static float? Decode(Command cmd, byte[] data, int offset) {
      int raw = BitConverter.ToInt32(data, offset);
      switch (cmd) {
        case Command.Uptime:
        case Command.TotalUptime:
          return raw;
        case Command.InputVolts:
        case Command.InputAmps:
        case Command.RailVolts:
        case Command.RailAmps:
        case Command.RailWatts:
        case Command.Temperature0:
        case Command.Temperature1:
        case Command.FanRpm:
        case Command.TotalWatts:
          return HidDecode.Linear11((ushort)raw);
        default:
          return null;
      }
    }

    /// <summary>
    /// Sends [length][command][argument] and reads the reply, which echoes
    /// the length and command before the data.
    /// </summary>
    private bool Send(HidStream stream, byte length, Command cmd, byte argument) {
      Array.Clear(command);
      command[1] = length;
      command[2] = (byte)cmd;
      command[3] = argument;
      stream.Write(command);
      int count = stream.Read(reply, 0, reply.Length);
      return count >= 4 && reply[1] == length && reply[2] == (byte)cmd;
    }
  }
}
