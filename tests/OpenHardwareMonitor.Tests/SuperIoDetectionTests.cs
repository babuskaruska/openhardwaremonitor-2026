/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System.Collections.Generic;
using System.Linq;
using System.Text;
using OpenHardwareMonitor.Hardware.LPC;
using Xunit;
using Manufacturer = OpenHardwareMonitor.Hardware.Mainboard.Manufacturer;
using Model = OpenHardwareMonitor.Hardware.Mainboard.Model;

namespace OpenHardwareMonitor.Tests {

  /// <summary>Raw port access over a <see cref="SimulatedIsaBus"/>.</summary>
  internal sealed class BusPortAccess : IPortAccess {
    public BusPortAccess(params FakeSuperIoChip[] chips) {
      Bus.Chips.AddRange(chips);
    }

    public SimulatedIsaBus Bus { get; } = new SimulatedIsaBus();
    public int MutexDepth { get; private set; }
    public List<ushort> Prepared { get; } = new List<ushort>();

    public byte ReadIoPort(ushort port) {
      return Bus.In(port);
    }

    public void WriteIoPort(ushort port, byte value) {
      Bus.Out(port, value);
    }

    public bool WaitIsaBusMutex(int millisecondsTimeout) {
      MutexDepth++;
      return true;
    }

    public void ReleaseIsaBusMutex() {
      MutexDepth--;
    }

    public bool PrepareSuperIoAccess(ushort registerPort) {
      Prepared.Add(registerPort);
      return true;
    }
  }

  internal sealed class FakeGigabyteController : IGigabyteController {
    public List<bool> Enables { get; } = new List<bool>();
    public int Restores { get; private set; }
    public bool Disposed { get; private set; }

    public bool Enable(bool enabled) {
      Enables.Add(enabled);
      return true;
    }

    public void Restore() {
      Restores++;
    }

    public void Dispose() {
      Disposed = true;
    }
  }

  public class SuperIoDetectionTests {

    private const ushort MonitorBase = 0x0A40;
    private const ushort GpioBase = 0x0A00;

    private static LPCBoardInfo Board(Manufacturer manufacturer, Model model,
      string name = "", bool amd = false)
    {
      return new LPCBoardInfo(manufacturer, model, name, amd);
    }

    [Theory]
    [InlineData(0x8613, (int)Chip.IT8613E)]
    [InlineData(0x8620, (int)Chip.IT8620E)]
    [InlineData(0x8625, (int)Chip.IT8625E)]
    [InlineData(0x8628, (int)Chip.IT8628E)]
    [InlineData(0x8631, (int)Chip.IT8631E)]
    [InlineData(0x8638, (int)Chip.IT8638E)]
    [InlineData(0x8655, (int)Chip.IT8655E)]
    [InlineData(0x8665, (int)Chip.IT8665E)]
    [InlineData(0x8686, (int)Chip.IT8686E)]
    [InlineData(0x8688, (int)Chip.IT8688E)]
    [InlineData(0x8689, (int)Chip.IT8689E)]
    [InlineData(0x8695, (int)Chip.IT87952E)]
    [InlineData(0x8696, (int)Chip.IT8696E)]
    [InlineData(0x8705, (int)Chip.IT8705F)]
    [InlineData(0x8712, (int)Chip.IT8712F)]
    [InlineData(0x8716, (int)Chip.IT8716F)]
    [InlineData(0x8718, (int)Chip.IT8718F)]
    [InlineData(0x8720, (int)Chip.IT8720F)]
    [InlineData(0x8721, (int)Chip.IT8721F)]
    [InlineData(0x8726, (int)Chip.IT8726F)]
    [InlineData(0x8728, (int)Chip.IT8728F)]
    [InlineData(0x8733, (int)Chip.IT879XE)]
    [InlineData(0x8771, (int)Chip.IT8771E)]
    [InlineData(0x8772, (int)Chip.IT8772E)]
    [InlineData(0x8790, (int)Chip.IT8790E)]
    [InlineData(0x8883, (int)Chip.Unknown)]
    [InlineData(0xFFFF, (int)Chip.Unknown)]
    public void IteChipIdsMapToChips(int id, int expected) {
      Assert.Equal((Chip)expected, LPCIO.IdentifyIT87((ushort)id));
    }

    [Theory]
    [InlineData(0x05, 0x07, (int)Chip.F71858, 0x02)]
    [InlineData(0x05, 0x41, (int)Chip.F71882, 0x04)]
    [InlineData(0x10, 0x07, (int)Chip.F71869A, 0x04)]
    [InlineData(0x11, 0x18, (int)Chip.F71811, 0x04)]
    [InlineData(0x11, 0x06, (int)Chip.F71878AD, 0x04)]
    [InlineData(0x52, 0x3A, (int)Chip.W83627HF, 0x0B)]
    [InlineData(0xB4, 0x75, (int)Chip.NCT6771F, 0x0B)]
    [InlineData(0xC4, 0x51, (int)Chip.NCT610X, 0x0B)]
    [InlineData(0xC7, 0x32, (int)Chip.NCT6683D, 0x0B)]
    [InlineData(0xD4, 0x23, (int)Chip.NCT6796D, 0x0B)]
    [InlineData(0xD4, 0x2A, (int)Chip.NCT6796DR, 0x0B)]
    [InlineData(0xD4, 0x2B, (int)Chip.NCT6798D, 0x0B)]
    [InlineData(0xD4, 0x40, (int)Chip.NCT6686D, 0x0B)]
    [InlineData(0xD4, 0x41, (int)Chip.NCT6686D, 0x0B)]
    [InlineData(0xD4, 0x51, (int)Chip.NCT6797D, 0x0B)]
    [InlineData(0xD5, 0x92, (int)Chip.NCT6687D, 0x0B)]
    [InlineData(0xD8, 0x02, (int)Chip.NCT6799D, 0x0B)]
    [InlineData(0xD8, 0x06, (int)Chip.NCT6701D, 0x0B)]
    [InlineData(0xD8, 0x07, (int)Chip.Unknown, 0x0B)]
    public void WinbondNuvotonFintekIdsMapToChips(int id, int revision,
      int expected, int logicalDevice)
    {
      Chip chip = LPCIO.IdentifyWinbondFintek((byte)id, (byte)revision,
        LPCBoardInfo.Unknown, out byte ldn);
      Assert.Equal((Chip)expected, chip);
      if (expected != (int)Chip.Unknown)
        Assert.Equal(logicalDevice, ldn);
    }

    [Fact]
    public void SharedNuvotonIdsAreToldApartByTheBoard() {
      Assert.Equal(Chip.NCT5585D, LPCIO.IdentifyWinbondFintek(0xD4, 0x2A,
        Board(Manufacturer.ASRock, Model.X870E_NOVA_WIFI), out _));
      Assert.Equal(Chip.NCT6796DS, LPCIO.IdentifyWinbondFintek(0xD8, 0x02,
        Board(Manufacturer.ASRock, Model.B650M_HDV_M_2), out _));
      Assert.Equal(Chip.NCT6687DR, LPCIO.IdentifyWinbondFintek(0xD5, 0x92,
        Board(Manufacturer.MSI, Model.Unknown, "MAG X870 TOMAHAWK WIFI"),
        out _));
      Assert.Equal(Chip.NCT6687DR, LPCIO.IdentifyWinbondFintek(0xD5, 0x92,
        Board(Manufacturer.MSI, Model.Unknown, "PRO z890-p wifi"), out _));
      // The same series name on another manufacturer's board is a plain
      // NCT6687D, as are older MSI boards.
      Assert.Equal(Chip.NCT6687D, LPCIO.IdentifyWinbondFintek(0xD5, 0x92,
        Board(Manufacturer.Gigabyte, Model.Unknown, "X870 EAGLE"), out _));
      Assert.Equal(Chip.NCT6687D, LPCIO.IdentifyWinbondFintek(0xD5, 0x92,
        Board(Manufacturer.MSI, Model.Unknown, "MAG B650 TOMAHAWK"), out _));
    }

    [Fact]
    public void ChipNamesCoverEveryChip() {
      foreach (Chip chip in System.Enum.GetValues(typeof(Chip))) {
        if (chip == Chip.Unknown)
          continue;
        Assert.NotEqual("Unknown", ChipName.GetName(chip));
      }
    }

    [Fact]
    public void LpcioDetectsNewIteChipsAndPreparesAccess() {
      FakeSuperIoChip ite = FakeSuperIoChip.Ite(0x2E, 0x8696, MonitorBase,
        GpioBase);
      BusPortAccess io = new BusPortAccess(ite);

      LPCIO lpcio = new LPCIO(LPCBoardInfo.Unknown, io);

      ISuperIO chip = Assert.Single(lpcio.SuperIO);
      Assert.Equal(Chip.IT8696E, chip.Chip);
      Assert.Equal(10, chip.Voltages.Length);
      Assert.Equal(6, chip.Controls.Length);
      Assert.Contains((ushort)0x2E, io.Prepared);
      Assert.False(ite.InConfigMode);
      Assert.Equal(0, io.MutexDepth);
    }

    [Fact]
    public void ASecondIteChipAlreadyInConfigurationModeIsNotEnteredAgain() {
      FakeSuperIoChip second = FakeSuperIoChip.Ite(0x4E, 0x8695, 0x0A60,
        0x0A08);
      second.ForceConfigMode();
      BusPortAccess io = new BusPortAccess(second);

      LPCIO lpcio = new LPCIO(LPCBoardInfo.Unknown, io);

      ISuperIO chip = Assert.Single(lpcio.SuperIO);
      Assert.Equal(Chip.IT87952E, chip.Chip);
      Assert.Equal(0, second.ConfigEntries);
      // The second chip is never taken out of configuration mode.
      Assert.True(second.InConfigMode);
    }

    [Fact]
    public void GigabyteControllerIsProbedOnlyForTheSecondChipOfGigabyteBoards() {
      var calls = new List<(Chip Chip, bool Smfi)>();
      FakeGigabyteController controller = new FakeGigabyteController();
      var previous = LPCIO.GigabyteControllerFactory;
      LPCIO.GigabyteControllerFactory = (port, chip, board, smfi, report) => {
        calls.Add((chip, smfi));
        return controller;
      };
      try {
        FakeSuperIoChip first = FakeSuperIoChip.Ite(0x2E, 0x8689, MonitorBase,
          GpioBase);
        FakeSuperIoChip second = FakeSuperIoChip.Ite(0x4E, 0x8695, 0x0A60,
          0x0A08);
        second.SetDeviceRegister(0x0F, 0x30, 0x01); // SMFI active

        LPCIO other = new LPCIO(Board(Manufacturer.ASUS, Model.Unknown),
          new BusPortAccess(first, second));
        Assert.Empty(calls);
        Assert.Equal(2, other.SuperIO.Length);

        first = FakeSuperIoChip.Ite(0x2E, 0x8689, MonitorBase, GpioBase);
        second = FakeSuperIoChip.Ite(0x4E, 0x8695, 0x0A60, 0x0A08);
        second.SetDeviceRegister(0x0F, 0x30, 0x01);
        LPCIO gigabyte = new LPCIO(Board(Manufacturer.Gigabyte,
          Model.X570_AORUS_MASTER), new BusPortAccess(first, second));

        Assert.Equal(new[] { (Chip.IT87952E, true) }, calls);
        IT87XX secondChip = (IT87XX)gigabyte.SuperIO[1];
        Assert.True(secondChip.HasGigabyteController);
        Assert.False(((IT87XX)gigabyte.SuperIO[0]).HasGigabyteController);

        gigabyte.Close();
        Assert.True(controller.Disposed);
      } finally {
        LPCIO.GigabyteControllerFactory = previous;
      }
    }

    [Fact]
    public void Nct6701dIsActivatedAndUsesTheAlternateBaseAddress() {
      FakeSuperIoChip nuvoton = FakeSuperIoChip.Nuvoton(0x2E, 0xD8, 0x06,
        MonitorBase);
      // The firmware left the device inactive and the base at 0x64/0x65.
      nuvoton.SetDeviceRegister(0x0B, 0x60, 0x00);
      nuvoton.SetDeviceRegister(0x0B, 0x61, 0x00);
      nuvoton.SetDeviceRegister(0x0B, 0x64, unchecked((byte)(MonitorBase >> 8)));
      nuvoton.SetDeviceRegister(0x0B, 0x65, unchecked((byte)MonitorBase));
      nuvoton.SetDeviceRegister(0x0B, 0x30, 0x00);
      BusPortAccess io = new BusPortAccess(nuvoton);

      LPCIO lpcio = new LPCIO(LPCBoardInfo.Unknown, io);

      ISuperIO chip = Assert.Single(lpcio.SuperIO);
      Assert.Equal(Chip.NCT6701D, chip.Chip);
      Assert.Equal(0x01, nuvoton.GetDeviceRegister(0x0B, 0x30));
      Assert.Contains("0A40", chip.GetReport());
    }

    [Fact]
    public void FintekChipsNeedTheFintekVendorId() {
      FakeSuperIoChip fintek = FakeSuperIoChip.Nuvoton(0x2E, 0x10, 0x07,
        MonitorBase);
      fintek.SetDeviceRegister(0x04, 0x60, unchecked((byte)(MonitorBase >> 8)));
      fintek.SetDeviceRegister(0x04, 0x61, unchecked((byte)MonitorBase));
      // Wrong vendor: rejected and reported.
      LPCIO rejected = new LPCIO(LPCBoardInfo.Unknown,
        new BusPortAccess(fintek));
      Assert.Empty(rejected.SuperIO);
      Assert.Contains("Invalid vendor ID", rejected.GetReport());

      fintek.SetGlobalRegister(0x23, 0x19);
      fintek.SetGlobalRegister(0x24, 0x34);
      LPCIO accepted = new LPCIO(LPCBoardInfo.Unknown,
        new BusPortAccess(fintek));
      Assert.Equal(Chip.F71869A, Assert.Single(accepted.SuperIO).Chip);
    }

    [Fact]
    public void UnknownChipsAreReported() {
      FakeSuperIoChip unknown = FakeSuperIoChip.Ite(0x2E, 0x8123, MonitorBase,
        GpioBase);
      LPCIO lpcio = new LPCIO(LPCBoardInfo.Unknown,
        new BusPortAccess(unknown));
      Assert.Empty(lpcio.SuperIO);
      Assert.Contains("Unknown ITE with ID 0x8123", lpcio.GetReport());
    }

    [Fact]
    public void GigabyteFactoryReportsAController() {
      StringBuilder report = new StringBuilder();
      Assert.Null(GigabyteController.TryCreate(
        new LPCPort(0x4E, 0x4F, new BusPortAccess()), Chip.IT87952E,
        Board(Manufacturer.Gigabyte, Model.Unknown), false, report));
      Assert.Equal(0, report.Length);
    }
  }
}
