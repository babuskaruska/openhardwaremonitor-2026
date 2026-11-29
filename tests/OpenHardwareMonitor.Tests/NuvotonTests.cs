/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System.Collections.Generic;
using OpenHardwareMonitor.Hardware.LPC;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The EC space of the NCT6683D/NCT6686D/NCT6687D: a page register at
  /// base+4 (0xFF while free), an index register at base+5 and data at
  /// base+6.
  /// </summary>
  internal sealed class FakeNct668xEcSpace : IPortAccess {
    public const ushort Base = 0x0A20;
    public readonly Dictionary<int, byte> Memory = new Dictionary<int, byte>();
    public readonly List<(int Address, byte Value)> Writes =
      new List<(int Address, byte Value)>();
    private byte page = 0xFF;
    private byte index;

    public byte Get(int address) {
      return Memory.TryGetValue(address, out byte value) ? value : (byte)0;
    }

    public byte ReadIoPort(ushort port) {
      switch (port - Base) {
        case 4: return page;
        case 5: return index;
        case 6: return Get((page << 8) | index);
        default: return 0xFF;
      }
    }

    public void WriteIoPort(ushort port, byte value) {
      switch (port - Base) {
        case 4: page = value; break;
        case 5: index = value; break;
        case 6:
          Memory[(page << 8) | index] = value;
          Writes.Add(((page << 8) | index, value));
          break;
      }
    }

    public bool WaitIsaBusMutex(int millisecondsTimeout) { return true; }
    public void ReleaseIsaBusMutex() { }
  }

  public class NuvotonTests {

    private const ushort MonitorBase = 0x0A40;

    private static (NCT677X Chip, FakeSuperIoChip Fake) Create(Chip chip,
      byte id, byte revision)
    {
      FakeSuperIoChip fake = FakeSuperIoChip.Nuvoton(0x2E, id, revision,
        MonitorBase);
      // The NCT610X keeps its vendor ID at 0x80FE/0x00FE.
      fake.SetMonitorRegister(0x80FE, 0x5C);
      fake.SetMonitorRegister(0x00FE, 0xA3);
      BusPortAccess io = new BusPortAccess(fake);
      return (new NCT677X(chip, revision, MonitorBase,
        new LPCPort(0x2E, 0x2F, io)), fake);
    }

    [Theory]
    [InlineData((int)Chip.NCT6779D, 16, 5, 5)]
    [InlineData((int)Chip.NCT6791D, 16, 6, 6)]
    [InlineData((int)Chip.NCT6796DR, 16, 7, 7)]
    [InlineData((int)Chip.NCT6798D, 16, 7, 7)]
    [InlineData((int)Chip.NCT6799D, 16, 7, 7)]
    [InlineData((int)Chip.NCT6796DS, 16, 7, 7)]
    [InlineData((int)Chip.NCT5585D, 16, 7, 7)]
    [InlineData((int)Chip.NCT6776F, 9, 5, 3)]
    [InlineData((int)Chip.NCT610X, 9, 3, 3)]
    public void ChannelCountsMatchTheChip(int chipValue, int voltages,
      int fans, int controls)
    {
      NCT677X chip = Create((Chip)chipValue, 0xD4, 0x2B).Chip;
      Assert.Equal(voltages, chip.Voltages.Length);
      Assert.Equal(fans, chip.Fans.Length);
      Assert.Equal(controls, chip.Controls.Length);
    }

    [Fact]
    public void WithoutTheNuvotonVendorIdNothingIsExposed() {
      FakeSuperIoChip fake = FakeSuperIoChip.Nuvoton(0x2E, 0xD4, 0x2B,
        MonitorBase);
      fake.SetMonitorRegister(0x804F, 0x12);
      NCT677X chip = new NCT677X(Chip.NCT6798D, 0x2B, MonitorBase,
        new LPCPort(0x2E, 0x2F, new BusPortAccess(fake)));
      Assert.Empty(chip.Voltages);
      Assert.Empty(chip.Controls);
    }

    [Fact]
    public void Nct6798dVoltagesFansAndControlsDecode() {
      var (chip, fake) = Create(Chip.NCT6798D, 0xD4, 0x2B);
      fake.SetMonitorRegister(0x480, 125);   // VIN0: 125 x 8 mV
      fake.SetMonitorRegister(0x488, 150);   // VBAT
      fake.SetMonitorRegister(0x005D, 0x00); // VBAT monitor off
      fake.SetMonitorRegister(0x4B0, 0x0A);  // fan 1 count 0x14E
      fake.SetMonitorRegister(0x4B1, 0x0E);
      fake.SetMonitorRegister(0x4B2, 0xFF);  // fan 2 count 0x1FFF: stopped
      fake.SetMonitorRegister(0x4B3, 0x1F);
      fake.SetMonitorRegister(0x001, 128);   // PWM 1 output

      chip.Update();
      IT8689ETests.AssertNear(1.0, chip.Voltages[0], 0.001);
      Assert.Null(chip.Voltages[8]);
      IT8689ETests.AssertNear(1.35e6 / 0x14E, chip.Fans[0], 0.1);
      Assert.Equal(0f, chip.Fans[1]);
      IT8689ETests.AssertNear(50.2, chip.Controls[0], 0.1);

      fake.SetMonitorRegister(0x005D, 0x01);
      chip.Update();
      IT8689ETests.AssertNear(1.2, chip.Voltages[8], 0.001);
    }

    [Fact]
    public void Nct6798dTemperaturesFollowTheirSourceRegisters() {
      var (chip, fake) = Create(Chip.NCT6798D, 0xD4, 0x2B);
      fake.SetMonitorRegister(0x100, 16);   // slot 1 monitors PECI 0
      fake.SetMonitorRegister(0x073, 40);
      fake.SetMonitorRegister(0x074, 0x80); // + 0.5
      fake.SetMonitorRegister(0x200, 2);    // slot 2 monitors CPUTIN
      fake.SetMonitorRegister(0x075, 35);
      fake.SetMonitorRegister(0x300, 1);    // slot 3 monitors SYSTIN
      fake.SetMonitorRegister(0x077, 30);
      fake.SetMonitorRegister(0x621, 7);    // AUXTIN4 at 0x027
      fake.SetMonitorRegister(0x027, 25);
      fake.SetMonitorRegister(0x492, 28);   // AUXTIN0 alternate register

      chip.Update();
      Assert.Equal(40.5f, chip.Temperatures[0]); // PECI_0
      Assert.Equal(35f, chip.Temperatures[1]);   // CPUTIN
      Assert.Equal(30f, chip.Temperatures[2]);   // SYSTIN
      Assert.Equal(28f, chip.Temperatures[3]);   // AUXTIN0 (alternate)
      Assert.Equal(25f, chip.Temperatures[7]);   // AUXTIN4
    }

    [Fact]
    public void Nct6798dControlIsSavedAndRestored() {
      var (chip, fake) = Create(Chip.NCT6798D, 0xD4, 0x2B);
      fake.SetMonitorRegister(0x102, 0x50); // SmartFan mode
      fake.SetMonitorRegister(0x109, 0x33);

      chip.SetControl(0, 0x80);
      Assert.Equal(0, fake.GetMonitorRegister(0x102));
      Assert.Equal(0x80, fake.GetMonitorRegister(0x109));

      chip.SetControl(0, null);
      Assert.Equal(0x50, fake.GetMonitorRegister(0x102));
      Assert.Equal(0x33, fake.GetMonitorRegister(0x109));
    }

    [Fact]
    public void Nct6687dReadsThroughTheEcSpace() {
      FakeNct668xEcSpace ec = new FakeNct668xEcSpace();
      ec.Memory[0x120] = 0x3F; // +12V: (16 x 0x3F + 4) mV x 12
      ec.Memory[0x121] = 0x40;
      ec.Memory[0x124] = 0x52; // Vcore: 16 x 0x52 + 0 mV
      ec.Memory[0x100] = 45;   // CPU 45.5 degrees
      ec.Memory[0x101] = 0x80;
      ec.Memory[0x140] = 0x04; // CPU fan 1200 RPM
      ec.Memory[0x141] = 0xB0;
      ec.Memory[0x160] = 0xFF; // CPU fan duty 100 %

      NCT677X chip = new NCT677X(Chip.NCT6687D, 0x92, FakeNct668xEcSpace.Base,
        new LPCPort(0x2E, 0x2F, ec));
      Assert.Equal(14, chip.Voltages.Length);
      Assert.Equal(11, chip.Temperatures.Length);
      Assert.Equal(17, chip.Fans.Length);
      Assert.Equal(8, chip.Controls.Length);

      // Construction enables the voltage monitor, as LibreHardwareMonitor
      // does: bit 7 of 0x180 and the SIO voltage selection at 0x1BB-0x1BF.
      Assert.Equal(0x80, ec.Get(0x180));
      Assert.Equal(0x61, ec.Get(0x1BB));
      Assert.Equal(0x65, ec.Get(0x1BF));

      chip.Update();
      IT8689ETests.AssertNear(12.144, chip.Voltages[0], 0.001);
      IT8689ETests.AssertNear(1.312, chip.Voltages[2], 0.001);
      Assert.Equal(45.5f, chip.Temperatures[0]);
      Assert.Equal(1200f, chip.Fans[0]);
      Assert.Equal(100f, chip.Controls[0]);

      // The page register is released after every access.
      Assert.Equal(0xFF, ec.ReadIoPort(FakeNct668xEcSpace.Base + 4));
    }

    [Theory]
    [InlineData((int)Chip.NCT6687D)]
    [InlineData((int)Chip.NCT6687DR)]
    public void Nct668xDetectionWritesNothingWhenTheFirmwareEnabledMonitoring(int chip) {
      FakeNct668xEcSpace ec = new FakeNct668xEcSpace();
      ec.Memory[0x180] = 0x81;
      for (int i = 0; i < 5; i++)
        ec.Memory[0x1BB + i] = (byte)(0x61 + i);

      NCT677X nct = new NCT677X((Chip)chip, 0x92, FakeNct668xEcSpace.Base,
        new LPCPort(0x2E, 0x2F, ec));
      nct.Update();
      Assert.Empty(ec.Writes);

      // Only the registers that differ are written.
      ec = new FakeNct668xEcSpace();
      ec.Memory[0x180] = 0x80;
      ec.Memory[0x1BB] = 0x61;
      ec.Memory[0x1BC] = 0x62;
      ec.Memory[0x1BE] = 0x64;
      ec.Memory[0x1BF] = 0x65;
      new NCT677X((Chip)chip, 0x92, FakeNct668xEcSpace.Base,
        new LPCPort(0x2E, 0x2F, ec));
      Assert.Equal(new[] { (0x1BD, (byte)0x63) }, ec.Writes);
    }

    [Fact]
    public void Nct6687drIgnoresHeadersWithoutAControlRegister() {
      FakeNct668xEcSpace ec = new FakeNct668xEcSpace();
      NCT677X chip = new NCT677X(Chip.NCT6687DR, 0x92,
        FakeNct668xEcSpace.Base, new LPCPort(0x2E, 0x2F, ec));
      Assert.Equal(16, chip.Controls.Length);
      ec.Writes.Clear();

      chip.SetControl(4, 0x80); // unused slot
      chip.SetControl(8, 0x80);
      Assert.Empty(ec.Writes);
    }
  }
}
