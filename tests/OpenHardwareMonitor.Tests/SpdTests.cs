/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Linq;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.RAM;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// An SMBus with simulated DDR4 (EE1004 + TSE2004av) and DDR5 (SPD5118)
  /// modules. It only offers reads, like the real one, and records them.
  /// </summary>
  internal sealed class FakeSmbus : ISmbus {

    public sealed class Ddr4Module {
      public byte[] Page0 = new byte[256];
      public byte[] Page1 = new byte[256];
      public ushort? SensorRegisterTemperature;   // as on the wire: MSB first
      public Dictionary<byte, ushort> SensorRegisters = new Dictionary<byte, ushort>();
    }

    public sealed class Ddr5Module {
      public byte[] Registers = new byte[128];
      public byte[][] Pages = Enumerable.Range(0, 8).Select(_ => new byte[128]).ToArray();
    }

    public Dictionary<int, Ddr4Module> Ddr4 { get; } = new Dictionary<int, Ddr4Module>();
    public Dictionary<int, Ddr5Module> Ddr5 { get; } = new Dictionary<int, Ddr5Module>();
    public int Ddr4Page { get; set; }
    public List<string> Log { get; } = new List<string>();

    public string Name { get { return "FakeSMBus"; } }

    public bool ReadByteData(byte address, byte command, out byte value) {
      Log.Add($"byte {address:X2}:{command:X2}");
      value = 0;
      int slot = address - 0x50;
      if (Ddr5.TryGetValue(slot, out Ddr5Module? hub)) {
        if (command < 0x80) {
          value = hub.Registers[command];
        } else {
          value = hub.Pages[hub.Registers[0x0B] & 7][command - 0x80];
        }
        return true;
      }
      if (Ddr4.TryGetValue(slot, out Ddr4Module? module)) {
        value = (Ddr4Page == 0 ? module.Page0 : module.Page1)[command];
        return true;
      }
      return false;
    }

    public bool ReadWordData(byte address, byte command, out ushort value) {
      Log.Add($"word {address:X2}:{command:X2}");
      value = 0;
      int slot = address - 0x50;
      if (Ddr5.TryGetValue(slot, out Ddr5Module? hub)) {
        value = (ushort)(hub.Registers[command] | hub.Registers[command + 1] << 8);
        return true;
      }
      slot = address - 0x18;
      if (address >= 0x18 && address < 0x20 && Ddr4.TryGetValue(slot, out Ddr4Module? module) &&
        module.SensorRegisterTemperature.HasValue) {
        if (command == 0x05) {
          value = Swap(module.SensorRegisterTemperature.Value);
          return true;
        }
        if (module.SensorRegisters.TryGetValue(command, out ushort register)) {
          value = Swap(register);
          return true;
        }
        return true;
      }
      return false;
    }

    private static ushort Swap(ushort wire) {
      return (ushort)(wire << 8 | wire >> 8);
    }

    public bool ReceiveByte(byte address, out byte value) {
      Log.Add($"receive {address:X2}");
      value = 0;
      // EE1004 RPA: acknowledged only while page 0 is selected.
      return address == 0x36 && Ddr4.Count > 0 && Ddr4Page == 0;
    }

    public void Dispose() {
    }
  }

  public class SpdTests {

    /// <summary>A DDR4-3200 CL16-18-18-36 8 GB single-rank x8 UDIMM with a sensor.</summary>
    private static FakeSmbus.Ddr4Module Ddr4_3200(bool sensor = true) {
      FakeSmbus.Ddr4Module m = new FakeSmbus.Ddr4Module();
      byte[] s = m.Page0;
      s[0] = 0x23; s[1] = 0x11; s[2] = 0x0C; s[3] = 0x02;
      s[4] = 0x45;                      // 8 Gb dies, 4 banks, 4 groups
      s[6] = 0x00;                      // monolithic
      s[12] = 0x01;                     // x8, 1 rank
      s[13] = 0x03;                     // 64-bit
      s[14] = (byte)(sensor ? 0x80 : 0x00);
      s[17] = 0x00;
      s[18] = 5; s[125] = 0;            // tCKmin 0.625 ns
      s[19] = 12; s[124] = 0;           // tCKmax 1.5 ns
      s[24] = 80; s[123] = 0;           // tAA 10 ns -> CL16
      s[25] = 90; s[122] = 0;           // tRCD 11.25 ns -> 18
      s[26] = 90; s[121] = 0;           // tRP 11.25 ns -> 18
      s[27] = 0x11;                     // tRAS/tRC upper nibbles
      s[28] = 0x00;                     // tRAS 256 MTB = 32 ns
      s[29] = 0x5A; s[120] = 0;         // tRC 346 MTB = 43.25 ns
      s[30] = 0x30; s[31] = 0x11;       // tRFC1 0x1130 MTB = 550 ns
      s[36] = 0x00; s[37] = 0xA8;       // tFAW 21 ns
      s[38] = 20; s[119] = unchecked((byte)-2);   // tRRD_S 2.498 ns
      s[41] = 0x00; s[42] = 120;        // tWR 15 ns
      // Page 1 would hold the part number; byte 2 there is unrelated.
      m.Page1[2] = 0x00;
      if (sensor) {
        m.SensorRegisterTemperature = (ushort)(int)(41.5 * 16);
        m.SensorRegisters[0x02] = (ushort)(85 * 16);
        m.SensorRegisters[0x03] = 0;
        m.SensorRegisters[0x04] = (ushort)(95 * 16);
      }
      return m;
    }

    /// <summary>A DDR5-6000 module (tCK 333 ps, tAA 16 ns).</summary>
    private static FakeSmbus.Ddr5Module Ddr5_6000(bool sensor = true, bool disabled = false,
      int page = 0) {
      FakeSmbus.Ddr5Module m = new FakeSmbus.Ddr5Module();
      m.Registers[0x00] = 0x51;
      m.Registers[0x01] = 0x18;
      m.Registers[0x05] = (byte)(sensor ? 0x03 : 0x01);
      m.Registers[0x0B] = (byte)page;
      m.Registers[0x1A] = (byte)(disabled ? 0x01 : 0x00);
      ushort temperature = (ushort)(int)(45.25 * 4) ;
      m.Registers[0x31] = (byte)(temperature << 2);
      m.Registers[0x32] = (byte)(temperature >> 6);
      ushort high = 85 * 4 << 2;
      m.Registers[0x1C] = (byte)high;
      m.Registers[0x1D] = (byte)(high >> 8);
      byte[] p = m.Pages[0];
      p[1] = 0x10; p[2] = 0x12; p[3] = 0x02; p[4] = 0x04;
      void Word(int index, int value) { p[index] = (byte)value; p[index + 1] = (byte)(value >> 8); }
      Word(20, 333);       // tCKmin
      Word(22, 1010);      // tCKmax
      Word(30, 16000);     // tAA -> CL48
      Word(32, 16000);     // tRCD
      Word(34, 16000);     // tRP
      Word(36, 32000);     // tRAS
      Word(38, 48000);     // tRC
      Word(40, 30000);     // tWR
      Word(42, 295);       // tRFC1, ns
      Word(44, 160);       // tRFC2, ns
      Word(46, 130);       // tRFCsb, ns
      return m;
    }

    // ---- detection -----------------------------------------------------------

    [Fact]
    public void Ddr4ModulesWithSensorsAreFound() {
      FakeSmbus bus = new FakeSmbus();
      bus.Ddr4[0] = Ddr4_3200();
      bus.Ddr4[2] = Ddr4_3200(sensor: false);

      List<SpdDevice> devices = SpdDetector.Detect(bus);

      Assert.Equal(2, devices.Count);
      Assert.Equal(0x50, devices[0].Address);
      Assert.Equal(SpdMemoryType.Ddr4, devices[0].MemoryType);
      Assert.Equal((byte)0x18, devices[0].ThermalSensorAddress);
      Assert.Equal("present", devices[0].ThermalSensorState);
      Assert.Equal(0x52, devices[1].Address);
      Assert.Null(devices[1].ThermalSensorAddress);
      Assert.Equal("not fitted", devices[1].ThermalSensorState);
      // The page is checked once, by reading.
      Assert.Single(bus.Log, l => l == "receive 36");
    }

    [Fact]
    public void Ddr4IsSkippedWhenAnotherProgramLeftPageOneSelected() {
      FakeSmbus bus = new FakeSmbus { Ddr4Page = 1 };
      bus.Ddr4[0] = Ddr4_3200();
      Assert.Empty(SpdDetector.Detect(bus));
    }

    [Fact]
    public void Ddr4SensorThatDoesNotAnswerIsReported() {
      FakeSmbus bus = new FakeSmbus();
      FakeSmbus.Ddr4Module module = Ddr4_3200();
      module.SensorRegisterTemperature = null;
      bus.Ddr4[1] = module;
      SpdDevice device = Assert.Single(SpdDetector.Detect(bus));
      Assert.Null(device.ThermalSensorAddress);
      Assert.Equal("declared but not responding", device.ThermalSensorState);
    }

    [Fact]
    public void Ddr5HubsAreFoundWithoutTouchingTheDdr4PageAddress() {
      FakeSmbus bus = new FakeSmbus();
      bus.Ddr5[0] = Ddr5_6000();
      bus.Ddr5[1] = Ddr5_6000(disabled: true);
      bus.Ddr5[2] = Ddr5_6000(sensor: false);
      bus.Ddr5[3] = Ddr5_6000(page: 3);

      List<SpdDevice> devices = SpdDetector.Detect(bus);

      Assert.Equal(4, devices.Count);
      Assert.All(devices, d => Assert.True(d.IsDdr5));
      Assert.Equal((byte)0x50, devices[0].ThermalSensorAddress);
      Assert.True(devices[0].FirstPageReadable);
      Assert.Equal("disabled by firmware", devices[1].ThermalSensorState);
      Assert.Null(devices[1].ThermalSensorAddress);
      Assert.Equal("not fitted", devices[2].ThermalSensorState);
      Assert.False(devices[3].FirstPageReadable);
      Assert.DoesNotContain(bus.Log, l => l.StartsWith("receive"));
    }

    [Fact]
    public void EmptyBusFindsNothing() {
      Assert.Empty(SpdDetector.Detect(new FakeSmbus()));
    }

    // ---- SPD and temperatures ------------------------------------------------

    [Fact]
    public void Ddr4SpdDecodes() {
      FakeSmbus bus = new FakeSmbus();
      bus.Ddr4[0] = Ddr4_3200();
      SpdDevice device = Assert.Single(SpdDetector.Detect(bus));
      byte[]? spd = SpdDetector.ReadFirstPage(bus, device);
      Assert.NotNull(spd);
      SpdInfo info = SpdDecoding.Decode(spd!);

      Assert.Equal(SpdMemoryType.Ddr4, info.MemoryType);
      Assert.Equal("UDIMM", info.ModuleType);
      Assert.Equal(8L * 1024 * 1024 * 1024, info.CapacityBytes);
      Assert.Equal(8.0, info.DieDensityGigabits);
      Assert.True(info.ThermalSensorDeclared);
      Assert.Equal(3200, info.SpeedMts);
      Assert.Equal(16, info.CasLatencyClocks);
      Assert.Equal(0.625, info.Timings.CycleTimeMin!.Value, 6);
      Assert.Equal(11.25, info.Timings.RasToCas!.Value, 6);
      Assert.Equal(32.0, info.Timings.ActiveToPrecharge!.Value, 6);
      Assert.Equal(43.25, info.Timings.ActiveToActive!.Value, 6);
      Assert.Equal(550.0, info.Timings.RefreshRecovery1!.Value, 6);
      Assert.Equal(21.0, info.Timings.FourActivateWindow!.Value, 6);
      Assert.Equal(2.498, info.Timings.ActivateToActivateShort!.Value, 6);
      Assert.Equal(15.0, info.Timings.WriteRecovery!.Value, 6);
      Assert.Equal(18, SpdDecoding.ToClocks(info.Timings.RowPrecharge, info.Timings.CycleTimeMin));
    }

    [Fact]
    public void Ddr4SpdReadsOnlyTheNeededBytes() {
      FakeSmbus bus = new FakeSmbus();
      bus.Ddr4[0] = Ddr4_3200();
      SpdDevice device = Assert.Single(SpdDetector.Detect(bus));
      bus.Log.Clear();
      SpdDetector.ReadFirstPage(bus, device);
      Assert.Equal(46 + 11, bus.Log.Count);
    }

    [Fact]
    public void Ddr5SpdDecodes() {
      FakeSmbus bus = new FakeSmbus();
      bus.Ddr5[0] = Ddr5_6000();
      SpdDevice device = Assert.Single(SpdDetector.Detect(bus));
      SpdInfo info = SpdDecoding.Decode(SpdDetector.ReadFirstPage(bus, device)!);

      Assert.Equal(SpdMemoryType.Ddr5, info.MemoryType);
      Assert.Equal("UDIMM", info.ModuleType);
      Assert.Equal(16.0, info.DieDensityGigabits);
      Assert.Null(info.CapacityBytes);
      Assert.Equal(6000, info.SpeedMts);
      Assert.Equal(48, info.CasLatencyClocks);
      Assert.Equal(295.0, info.Timings.RefreshRecovery1!.Value, 6);
      Assert.Equal(130.0, info.Timings.RefreshRecovery3!.Value, 6);
      Assert.Equal(30.0, info.Timings.WriteRecovery!.Value, 6);
    }

    [Fact]
    public void Ddr5PageOtherThanZeroIsNotRead() {
      FakeSmbus bus = new FakeSmbus();
      bus.Ddr5[0] = Ddr5_6000(page: 2);
      SpdDevice device = Assert.Single(SpdDetector.Detect(bus));
      Assert.Null(SpdDetector.ReadFirstPage(bus, device));
      // The temperature still works: it is a hub register.
      Assert.Equal(45.25f, SpdDetector.ReadTemperature(bus, device));
    }

    [Fact]
    public void TemperaturesAndLimits() {
      FakeSmbus bus = new FakeSmbus();
      bus.Ddr4[0] = Ddr4_3200();
      bus.Ddr5[1] = Ddr5_6000();
      List<SpdDevice> devices = SpdDetector.Detect(bus);

      Assert.Equal(41.5f, SpdDetector.ReadTemperature(bus, devices[0]));
      var ddr4 = SpdDetector.ReadLimits(bus, devices[0]);
      Assert.Equal(85f, ddr4.High);
      Assert.Equal(95f, ddr4.Critical);
      Assert.Equal(0f, ddr4.Low);
      Assert.Null(ddr4.CriticalLow);

      Assert.Equal(45.25f, SpdDetector.ReadTemperature(bus, devices[1]));
      Assert.Equal(85f, SpdDetector.ReadLimits(bus, devices[1]).High);
    }

    [Theory]
    [InlineData(0x02A0, 42.0f)]     // 0x02A0 = 672/16
    [InlineData(0x1FF0, -1.0f)]     // negative
    [InlineData(0xE2A0, 42.0f)]     // alarm flags in bits 15:13 are ignored
    public void Tse2004Decoding(int wire, float expected) {
      ushort smbus = (ushort)((wire & 0xFF) << 8 | wire >> 8);
      Assert.Equal(expected, SpdDecoding.DecodeTse2004Temperature(smbus));
    }

    [Theory]
    [InlineData(0x02A0, 42.0f)]
    [InlineData(0x1FFC, -0.25f)]
    [InlineData(0x02A3, 42.0f)]     // reserved low bits are ignored
    public void Spd5118Decoding(int word, float expected) {
      Assert.Equal(expected, SpdDecoding.DecodeSpd5118Temperature((ushort)word));
    }

    [Theory]
    [InlineData(0.625, 3200)]
    [InlineData(0.750, 2666)]
    [InlineData(0.937, 2133)]
    [InlineData(0.416, 4800)]
    [InlineData(0.333, 6000)]
    [InlineData(0.3125, 6400)]
    public void SpeedGrades(double cycleTime, int grade) {
      Assert.Equal(grade, SpdDecoding.GetSpeedGrade(cycleTime));
    }

    [Theory]
    [InlineData(0x0C, (int)SpdMemoryType.Ddr4)]
    [InlineData(0x12, (int)SpdMemoryType.Ddr5)]
    [InlineData(0x13, (int)SpdMemoryType.Lpddr5)]
    [InlineData(0x0B, (int)SpdMemoryType.Unknown)]     // DDR3 is not handled
    public void MemoryTypes(byte value, int type) {
      Assert.Equal((SpdMemoryType)type, SpdDecoding.DecodeMemoryType(value));
    }

    [Fact]
    public void ThreeDsStacksMultiplyTheRanks() {
      byte[] spd = new byte[128];
      spd[2] = 0x0C;
      spd[4] = 0x06;          // 16 Gb dies
      spd[6] = 0x12 | 0x00;   // 3DS (bits 1:0 = 10), 2 dies
      spd[12] = 0x08 | 0x00;  // x4, 2 ranks
      spd[13] = 0x03;         // 64-bit
      SpdInfo info = SpdDecoding.Decode(spd);
      // 16 Gb / 8 = 2 GB per die, 16 dies per rank, 2 ranks x 2 dies.
      Assert.Equal(128L * 1024 * 1024 * 1024, info.CapacityBytes);
    }

    // ---- naming --------------------------------------------------------------

    [Fact]
    public void DimmNamesUseTheCommonPartNumber() {
      SpdDevice device = new SpdDevice(1, SpdMemoryType.Ddr4);
      Assert.Equal("DDR4 DIMM #2", RAMGroup.BuildDimmName(new SMBIOS.MemoryDevice[0], device));
    }
  }
}
