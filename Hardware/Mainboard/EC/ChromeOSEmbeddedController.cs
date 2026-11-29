/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  Ported from LibreHardwareMonitor (MPL-2.0),
  LibreHardwareMonitorLib/Hardware/Motherboard/Lpc/EC/ChromeOSEmbeddedController.cs,
  ChromeOSEmbeddedControllerIO.cs and LibreHardwareMonitorLib/PawnIo/LpcCrOS.cs.

*/

using System;
using System.Collections.Generic;
using System.Text;
using OpenHardwareMonitor.Hardware.LowLevel;

namespace OpenHardwareMonitor.Hardware.Mainboard.EC {

  /// <summary>
  /// The ChromeOS embedded controller (Framework laptops) through the PawnIO
  /// LpcCrOSEC module. Readings come from the controller's memory map;
  /// sensor names from the EC_CMD_TEMP_SENSOR_GET_INFO host command, which
  /// only reads.
  /// </summary>
  internal sealed class ChromeOSEmbeddedControllerIO : IEmbeddedControllerIO {

    public const string CommandFunction = "ioctl_ec_command";
    public const string ReadMemoryFunction = "ioctl_ec_readmem";

    private const int CommandTempSensorGetInfo = 0x0070;
    private const int CommandInputWords = 38;

    private IPawnIoModule module;

    /// <summary>Lock used around every access; replaceable for tests.</summary>
    internal Func<int, bool> WaitMutex = Ring0.WaitEcMutex;
    internal Action ReleaseMutex = Ring0.ReleaseEcMutex;

    /// <summary>Takes ownership of an open LpcCrOSEC module instance.</summary>
    public ChromeOSEmbeddedControllerIO(IPawnIoModule module) {
      this.module = module ?? throw new ArgumentNullException(nameof(module));
    }

    public bool Read(ushort[] registers, byte[] data) {
      if (registers.Length > data.Length)
        throw new ArgumentException("The data buffer is too small.",
          nameof(data));
      if (module == null || !WaitMutex(10))
        return false;
      try {
        for (int i = 0; i < registers.Length; i++) {
          byte[] value = ReadMemoryMapUnlocked((byte)registers[i], 1);
          if (value == null)
            return false;
          data[i] = value[0];
        }
        return true;
      } finally {
        ReleaseMutex();
      }
    }

    /// <summary>Reads <paramref name="count"/> bytes of the memory map.</summary>
    public byte[] ReadMemoryMap(byte offset, byte count) {
      if (module == null || !WaitMutex(10))
        return null;
      try {
        return ReadMemoryMapUnlocked(offset, count);
      } finally {
        ReleaseMutex();
      }
    }

    private byte[] ReadMemoryMapUnlocked(byte offset, byte count) {
      ulong[] output = new ulong[(count + 7) / 8];
      IPawnIoModule current = module;
      if (current == null || !current.Execute(ReadMemoryFunction,
        new ulong[] { offset, count }, output, out _))
        return null;
      byte[] result = new byte[count];
      Buffer.BlockCopy(output, 0, result, 0, count);
      return result;
    }

    /// <summary>The name of temperature sensor <paramref name="index"/>.</summary>
    public string GetTemperatureSensorName(byte index) {
      byte[] response = Command(0, CommandTempSensorGetInfo,
        new byte[] { index }, 33);
      if (response == null)
        return "Temp " + index;
      string name = Encoding.ASCII.GetString(response, 0, 32).TrimEnd('\0');
      return string.IsNullOrWhiteSpace(name) ? "Temp " + index : name.Trim();
    }

    private byte[] Command(int version, int command, byte[] payload,
      int responseSize)
    {
      if (module == null || !WaitMutex(10))
        return null;
      try {
        ulong[] input = new ulong[CommandInputWords];
        input[0] = (ulong)version;
        input[1] = (ulong)command;
        input[2] = (ulong)payload.Length;
        input[3] = (ulong)responseSize;
        Buffer.BlockCopy(payload, 0, input, 4 * sizeof(ulong), payload.Length);

        ulong[] output = new ulong[1 + (responseSize + 7) / 8];
        IPawnIoModule current = module;
        if (current == null || !current.Execute(CommandFunction, input, output,
          out _))
          return null;
        // The first word is the EC result; negative means an error.
        if ((long)output[0] < 0)
          return null;
        byte[] result = new byte[responseSize];
        Buffer.BlockCopy(output, sizeof(ulong), result, 0, responseSize);
        return result;
      } finally {
        ReleaseMutex();
      }
    }

    public void Dispose() {
      IPawnIoModule current = module;
      module = null;
      current?.Dispose();
    }
  }

  internal static class ChromeOSEmbeddedController {
    private const int FanSpeedEntries = 4;
    private const ushort FanSpeedNotPresent = 0xFFFF;
    private const byte MemoryMapFan = 0x10;
    private const byte MemoryMapTempSensor = 0x00;
    private const byte MemoryMapTempSensorB = 0x18;
    private const int TempSensorBEntries = 8;
    private const int TempSensorEntries = 16;
    private const byte TempSensorNotPresent = 0xFF;

    // Temperatures are stored as kelvin - 200 (200 K to 454 K).
    private const int TempSensorOffset = 200;

    public static EmbeddedController Create(Mainboard mainboard,
      ISettings settings)
    {
      IPawnIoModule module = PawnIoModules.TryOpen(PawnIoModules.LpcCrOsEc);
      if (module == null)
        return null;
      return Create(mainboard, new ChromeOSEmbeddedControllerIO(module),
        settings);
    }

    internal static EmbeddedController Create(Mainboard mainboard,
      ChromeOSEmbeddedControllerIO io, ISettings settings)
    {
      byte[] data = io.ReadMemoryMap(0x00, 0x20);
      if (data == null) {
        io.Dispose();
        return null;
      }

      List<EmbeddedControllerSource> sources =
        new List<EmbeddedControllerSource>();

      for (int i = 0; i < TempSensorEntries; i++) {
        if (data[MemoryMapTempSensor + i] == TempSensorNotPresent)
          break;
        sources.Add(new EmbeddedControllerSource(
          io.GetTemperatureSensorName((byte)i), SensorType.Temperature,
          (ushort)(MemoryMapTempSensor + i), offset: TempSensorOffset - 273,
          blank: TempSensorNotPresent, isSigned: false));
      }

      for (int i = 0; i < FanSpeedEntries; i++) {
        int fan = data[MemoryMapFan + i * 2] |
          (data[MemoryMapFan + i * 2 + 1] << 8);
        if (fan == FanSpeedNotPresent)
          break;
        sources.Add(new EmbeddedControllerSource("Fan " + (i + 1),
          SensorType.Fan, (ushort)(MemoryMapFan + i * 2), 2,
          blank: FanSpeedNotPresent, isLittleEndian: true, isSigned: false));
      }

      for (int i = 0; i < TempSensorBEntries; i++) {
        if (data[MemoryMapTempSensorB + i] == TempSensorNotPresent)
          break;
        sources.Add(new EmbeddedControllerSource(
          io.GetTemperatureSensorName((byte)(i + TempSensorEntries)),
          SensorType.Temperature, (ushort)(MemoryMapTempSensorB + i),
          offset: TempSensorOffset - 273, blank: TempSensorNotPresent,
          isSigned: false));
      }

      return new EmbeddedController(mainboard, sources, io, settings);
    }
  }
}
