/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.LowLevel;
using OpenHardwareMonitor.Hardware.Mainboard.EC;
using Xunit;
using Model = OpenHardwareMonitor.Hardware.Mainboard.Model;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The LpcACPIEC module in front of an ACPI embedded controller that
  /// implements the RD_EC/WR_EC protocol and a bank register at 0xFF.
  /// </summary>
  internal sealed class FakeAcpiEcModule : IPawnIoModule {
    public readonly Dictionary<int, byte> Ram = new Dictionary<int, byte>();
    public readonly List<(byte Register, byte Value)> Writes =
      new List<(byte Register, byte Value)>();
    public byte Bank;
    public bool Disposed;
    /// <summary>A bank the controller refuses to switch to.</summary>
    public byte? RefusedBank;

    private enum State { Idle, ReadAddress, WriteAddress, WriteData }
    private State state;
    private byte address;
    private byte? output;

    public bool Execute(string function, ulong[] input, ulong[] output,
      out int hresult) {
      hresult = 0;
      if (function == AcpiEmbeddedControllerIO.ReadPortFunction) {
        Assert.Single(input);
        Assert.Single(output);
        if (input[0] == 0x66)
          output[0] = (ulong)(this.output.HasValue ? 0x01 : 0x00);
        else if (input[0] == 0x62) {
          output[0] = this.output ?? 0;
          this.output = null;
        } else {
          hresult = -1;
          return false;
        }
        return true;
      }
      if (function == AcpiEmbeddedControllerIO.WritePortFunction) {
        Assert.Equal(2, input.Length);
        Assert.Empty(output);
        byte value = (byte)input[1];
        if (input[0] == 0x66) {
          state = value == 0x80 ? State.ReadAddress :
            value == 0x81 ? State.WriteAddress : State.Idle;
        } else if (input[0] == 0x62) {
          switch (state) {
            case State.ReadAddress:
              this.output = value == 0xFF ? Bank :
                Ram.TryGetValue((Bank << 8) | value, out byte v) ? v : (byte)0;
              state = State.Idle;
              break;
            case State.WriteAddress:
              address = value;
              state = State.WriteData;
              break;
            case State.WriteData:
              if (address == 0xFF && value == RefusedBank) {
                hresult = -1;
                return false;
              }
              Writes.Add((address, value));
              if (address == 0xFF)
                Bank = value;
              else
                Ram[(Bank << 8) | address] = value;
              state = State.Idle;
              break;
          }
        } else {
          hresult = -1;
          return false;
        }
        return true;
      }
      hresult = -1;
      return false;
    }

    public void Dispose() {
      Disposed = true;
    }
  }

  /// <summary>The LpcCrOSEC module of a Framework laptop.</summary>
  internal sealed class FakeCrOsEcModule : IPawnIoModule {
    public readonly byte[] Memory = Enumerable.Repeat((byte)0xFF, 0x100)
      .ToArray();
    public readonly Dictionary<int, string> Names = new Dictionary<int, string>();

    public bool Execute(string function, ulong[] input, ulong[] output,
      out int hresult) {
      hresult = 0;
      if (function == ChromeOSEmbeddedControllerIO.ReadMemoryFunction) {
        int offset = (int)input[0];
        int count = (int)input[1];
        Assert.Equal((count + 7) / 8, output.Length);
        byte[] bytes = new byte[output.Length * 8];
        Array.Copy(Memory, offset, bytes, 0, count);
        Buffer.BlockCopy(bytes, 0, output, 0, count);
        return true;
      }
      if (function == ChromeOSEmbeddedControllerIO.CommandFunction) {
        Assert.Equal(38, input.Length);
        Assert.Equal(0x70UL, input[1]);
        byte[] payload = new byte[8];
        Buffer.BlockCopy(input, 4 * 8, payload, 0, 8);
        if (!Names.TryGetValue(payload[0], out string? name)) {
          output[0] = unchecked((ulong)-3L);
          return true;
        }
        byte[] response = new byte[(output.Length - 1) * 8];
        Encoding.ASCII.GetBytes(name).CopyTo(response, 0);
        Buffer.BlockCopy(response, 0, output, 8, response.Length);
        return true;
      }
      hresult = -1;
      return false;
    }

    public void Dispose() { }
  }

  public class EmbeddedControllerTests {

    private static AcpiEmbeddedControllerIO Io(FakeAcpiEcModule module) {
      return new AcpiEmbeddedControllerIO(module) {
        WaitMutex = _ => true,
        ReleaseMutex = () => { }
      };
    }

    [Fact]
    public void BankZeroRegistersAreReadWithoutWritingAnything() {
      FakeAcpiEcModule module = new FakeAcpiEcModule();
      module.Ram[0x3A] = 45;
      module.Ram[0x3B] = 50;
      using AcpiEmbeddedControllerIO io = Io(module);
      byte[] data = new byte[2];

      Assert.True(io.Read(new ushort[] { 0x3A, 0x3B }, data));
      Assert.Equal(new byte[] { 45, 50 }, data);
      Assert.Empty(module.Writes);
    }

    [Fact]
    public void OtherBanksAreSelectedAndThePreviousBankRestored() {
      FakeAcpiEcModule module = new FakeAcpiEcModule();
      module.Ram[0x3A] = 45;
      module.Ram[0x100] = 30;
      using AcpiEmbeddedControllerIO io = Io(module);
      byte[] data = new byte[2];

      Assert.True(io.Read(new ushort[] { 0x3A, 0x100 }, data));
      Assert.Equal(new byte[] { 45, 30 }, data);
      Assert.Equal(new[] { ((byte)0xFF, (byte)1), ((byte)0xFF, (byte)0) },
        module.Writes);
      Assert.Equal(0, module.Bank);
    }

    [Fact]
    public void AFailedBankSwitchStillRestoresTheFirmwareBank() {
      FakeAcpiEcModule module = new FakeAcpiEcModule { RefusedBank = 2 };
      module.Ram[0x100] = 30;
      using AcpiEmbeddedControllerIO io = Io(module);
      byte[] data = new byte[3];

      Assert.False(io.Read(new ushort[] { 0x3A, 0x100, 0x200 }, data));
      // Bank 1 was selected, bank 2 refused: bank 0 must be back.
      Assert.Equal(0, module.Bank);
      Assert.Equal(((byte)0xFF, (byte)0), module.Writes[module.Writes.Count - 1]);
    }

    [Fact]
    public void NothingIsReadWithoutTheLock() {
      FakeAcpiEcModule module = new FakeAcpiEcModule();
      AcpiEmbeddedControllerIO io = new AcpiEmbeddedControllerIO(module) {
        WaitMutex = _ => false,
        ReleaseMutex = () => throw new InvalidOperationException()
      };
      Assert.False(io.Read(new ushort[] { 0x3A }, new byte[1]));
      io.Dispose();
      Assert.True(module.Disposed);
    }

    [Fact]
    public void SourcesDecodeTheirRawValues() {
      byte[] data = { 0xD8, 0x04, 0xB0, 0xFF, 0xFF, 0x2A };
      // A single signed byte; -40 means no T_Sensor.
      Assert.Null(new EmbeddedControllerSource("T", SensorType.Temperature,
        0, blank: -40).Decode(data, 0));
      // A big-endian word scaled to volts.
      Assert.Equal(1.2f, new EmbeddedControllerSource("V", SensorType.Voltage,
        0, 2, factor: 1e-3f).Decode(data, 1)!.Value, 3);
      // A little-endian word.
      Assert.Equal(0xB004, new EmbeddedControllerSource("F", SensorType.Fan,
        0, 2, isLittleEndian: true, isSigned: false).Decode(data, 1));
      // An unsigned word blank.
      Assert.Null(new EmbeddedControllerSource("F", SensorType.Fan, 0, 2,
        blank: 0xFFFF, isSigned: false).Decode(data, 3));
      // Unsigned temperature with an offset (ChromeOS: kelvin - 200).
      Assert.Equal(115f, new EmbeddedControllerSource("T",
        SensorType.Temperature, 0, offset: -73, isSigned: false)
        .Decode(new byte[] { 188 }, 0));
    }

    [Fact]
    public void AsusBoardsGetTheirEmbeddedControllerSensors() {
      FakeAcpiEcModule module = new FakeAcpiEcModule();
      module.Ram[0x3A] = 48;        // chipset
      module.Ram[0x3D] = 0xD8;      // T_Sensor not connected
      module.Ram[0xA2] = 0x04;      // CPU core 1.2 V
      module.Ram[0xA3] = 0xB0;
      module.Ram[0x100] = 31;       // water in, bank 1
      List<string> opened = new List<string>();
      var previous = PawnIoModules.SetOpenerForTesting(name => {
        opened.Add(name);
        return module;
      });
      try {
        EmbeddedController ec = EmbeddedController.Create(null!,
          Model.ROG_CROSSHAIR_VIII_HERO, new MemorySettings());
        Assert.NotNull(ec);
        Assert.Equal(new[] { PawnIoModules.LpcAcpiEc }, opened);
        Assert.Equal(HardwareType.EmbeddedController, ec.HardwareType);
        Assert.Equal("/lpc/ec", ec.Identifier.ToString());

        ec.Update();
        ISensor Find(SensorType type, string name) =>
          ec.Sensors.Single(s => s.SensorType == type && s.Name == name);
        Assert.Equal(48f, Find(SensorType.Temperature, "Chipset").Value);
        Assert.Null(Find(SensorType.Temperature, "T Sensor").Value);
        Assert.Equal(1.2f, Find(SensorType.Voltage, "CPU Core").Value!.Value,
          3);
        Assert.Equal(31f, Find(SensorType.Temperature, "Water In").Value);
        Assert.Contains(ec.Sensors, s => s.SensorType == SensorType.Flow);
        Assert.Equal(0, module.Bank);

        ec.Close();
        Assert.True(module.Disposed);
      } finally {
        PawnIoModules.SetOpenerForTesting(previous);
      }
    }

    [Fact]
    public void NoModuleOrUnknownBoardMeansNoEmbeddedController() {
      var previous = PawnIoModules.SetOpenerForTesting(_ => null);
      try {
        Assert.Null(EmbeddedController.Create(null!,
          Model.ROG_CROSSHAIR_VIII_HERO, new MemorySettings()));
        Assert.Null(EmbeddedController.Create(null!, Model.Unknown,
          new MemorySettings()));
        Assert.Null(EmbeddedController.Create(null!,
          Model.B760M_GAMING_PLUS_WIFI_DDR4, new MemorySettings()));
      } finally {
        PawnIoModules.SetOpenerForTesting(previous);
      }
    }

    [Fact]
    public void EveryKnownAsusBoardHasSensors() {
      foreach (Model model in EmbeddedController.SupportedModels.Distinct()) {
        if (model.ToString().StartsWith("FRA", StringComparison.Ordinal))
          continue; // Framework laptops discover their sensors
        Assert.True(EmbeddedController.GetSources(model).Count > 0,
          model.ToString());
      }
    }

    [Fact]
    public void FrameworkLaptopsDiscoverTheirSensors() {
      FakeCrOsEcModule module = new FakeCrOsEcModule();
      module.Memory[0x00] = 0x7E;  // 126 + 200 - 273 = 53 degrees
      module.Memory[0x01] = 0x70;
      module.Memory[0x10] = 0xB0;  // fan 1: 0x04B0 = 1200 RPM
      module.Memory[0x11] = 0x04;
      module.Names[0] = "F75303_Local";

      var previous = PawnIoModules.SetOpenerForTesting(name =>
        name == PawnIoModules.LpcCrOsEc ? module : null);
      try {
        EmbeddedController ec = EmbeddedController.Create(null!,
          Model.FRANMDCP07, new MemorySettings());
        Assert.NotNull(ec);
        ec.Update();

        Assert.Equal(new[] { "F75303_Local", "Temp 1" },
          ec.Sensors.Where(s => s.SensorType == SensorType.Temperature)
            .Select(s => s.Name));
        Assert.Equal(53f, ec.Sensors.First(s =>
          s.SensorType == SensorType.Temperature).Value);
        Assert.Equal(1200f, ec.Sensors.Single(s =>
          s.SensorType == SensorType.Fan).Value);
      } finally {
        PawnIoModules.SetOpenerForTesting(previous);
      }
    }
  }
}
