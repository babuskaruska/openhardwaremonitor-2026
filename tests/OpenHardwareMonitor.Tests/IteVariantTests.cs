/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Linq;
using OpenHardwareMonitor.Hardware.LowLevel;
using OpenHardwareMonitor.Hardware.LPC;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The ITE chips ported from LibreHardwareMonitor, driven through the
  /// emulated environment controller, and the Gigabyte fan controller.
  /// </summary>
  public class IteVariantTests {

    private static FakeIT87Controller Controller() {
      FakeIT87Controller controller = new FakeIT87Controller();
      controller.Registers[0x58] = 0x90; // vendor ID
      controller.Registers[0x00] = 0x10; // configuration
      return controller;
    }

    private static IT87XX Create(FakeIT87Controller controller, Chip chip,
      IGigabyteController gigabyte = null!)
    {
      return new IT87XX(chip, FakeIT87Controller.BaseAddress, 0, 2,
        controller, gigabyte);
    }

    [Theory]
    [InlineData((int)Chip.IT8613E, 10, 4, 5, 4)]
    [InlineData((int)Chip.IT8620E, 9, 3, 5, 5)]
    [InlineData((int)Chip.IT8625E, 7, 3, 6, 6)]
    [InlineData((int)Chip.IT8628E, 10, 6, 6, 6)]
    [InlineData((int)Chip.IT8631E, 9, 2, 2, 2)]
    [InlineData((int)Chip.IT8638E, 9, 2, 2, 2)]
    [InlineData((int)Chip.IT8655E, 9, 6, 3, 3)]
    [InlineData((int)Chip.IT8665E, 9, 6, 6, 6)]
    [InlineData((int)Chip.IT8686E, 10, 7, 6, 5)]
    [InlineData((int)Chip.IT8688E, 11, 6, 6, 5)]
    [InlineData((int)Chip.IT8689E, 10, 6, 6, 6)]
    [InlineData((int)Chip.IT8696E, 10, 6, 6, 6)]
    [InlineData((int)Chip.IT87952E, 9, 3, 3, 3)]
    [InlineData((int)Chip.IT879XE, 9, 3, 3, 3)]
    [InlineData((int)Chip.IT8705F, 9, 3, 3, 3)]
    [InlineData((int)Chip.IT8728F, 9, 3, 5, 3)]
    public void ChannelCountsMatchTheChip(int chipValue, int voltages,
      int temperatures, int fans, int controls)
    {
      IT87XX chip = Create(Controller(), (Chip)chipValue);
      Assert.Equal(voltages, chip.Voltages.Length);
      Assert.Equal(temperatures, chip.Temperatures.Length);
      Assert.Equal(fans, chip.Fans.Length);
      Assert.Equal(controls, chip.Controls.Length);
    }

    [Theory]
    [InlineData((int)Chip.IT8613E, 0.012f)]
    [InlineData((int)Chip.IT8696E, 0.012f)]
    [InlineData((int)Chip.IT8625E, 0.011f)]
    [InlineData((int)Chip.IT87952E, 0.011f)]
    [InlineData((int)Chip.IT879XE, 0.011f)]
    [InlineData((int)Chip.IT8655E, 0.0109f)]
    [InlineData((int)Chip.IT8665E, 0.0109f)]
    [InlineData((int)Chip.IT8712F, 0.016f)]
    public void VoltageGainsMatchTheChip(int chipValue, float gain) {
      FakeIT87Controller controller = Controller();
      controller.Registers[0x20] = 100;
      IT87XX chip = Create(controller, (Chip)chipValue);
      chip.Update();
      IT8689ETests.AssertNear(100 * gain, chip.Voltages[0], 0.0001);
    }

    [Fact]
    public void VendorId0x7FIsAccepted() {
      FakeIT87Controller controller = Controller();
      controller.Registers[0x58] = 0x7F;
      Assert.Equal(10, Create(controller, Chip.IT8696E).Voltages.Length);

      controller.Registers[0x58] = 0x12;
      Assert.Empty(Create(controller, Chip.IT8696E).Voltages);
    }

    [Fact]
    public void VoltagesTenToTwelveShareTheTemperatureRegisters() {
      FakeIT87Controller controller = Controller();
      controller.Registers[0x2F] = 50;
      controller.Registers[0x2C] = 60;
      IT87XX chip = Create(controller, Chip.IT8688E);
      chip.Update();
      IT8689ETests.AssertNear(50 * 0.012, chip.Voltages[9]);
      IT8689ETests.AssertNear(60 * 0.012, chip.Voltages[10]);
    }

    [Fact]
    public void TheIT8665ESixthFanUsesTheAlternateRegisters() {
      FakeIT87Controller controller = Controller();
      controller.Registers[0x0C] = 0x30;  // fans 4 and 5 enabled
      controller.Registers[0x0B] = 0x08;  // fan 6 enabled (alternate bit)
      controller.Registers[0x93] = 0x40;  // fan 6 count 0x0140
      controller.Registers[0x94] = 0x01;
      controller.Registers[0x4C] = 0xFF;  // the normal fan 6 registers
      controller.Registers[0x4D] = 0x00;
      IT87XX chip = Create(controller, Chip.IT8665E);
      chip.Update();

      IT8689ETests.AssertNear(1.35e6 / (0x140 * 2), chip.Fans[5], 0.5);
    }

    [Fact]
    public void DisabledTachometersAreNotRead() {
      FakeIT87Controller controller = Controller();
      controller.Registers[0x0C] = 0x00;
      controller.Registers[0x80] = 0x40;
      controller.Registers[0x81] = 0x01;
      IT87XX chip = Create(controller, Chip.IT8696E);
      chip.Update();
      Assert.Null(chip.Fans[3]);

      controller.Registers[0x0C] = 0x10;
      chip = Create(controller, Chip.IT8696E);
      chip.Update();
      Assert.NotNull(chip.Fans[3]);
    }

    [Fact]
    public void TheIT8655EIsSwitchedBackToBankZeroBeforeReading() {
      FakeIT87Controller controller = Controller();
      controller.Registers[0x06] = 0x18 | 0x40; // bank 2 left selected
      controller.Registers[0x29] = 40;
      IT87XX chip = Create(controller, Chip.IT8655E);
      chip.Update();

      Assert.Equal(new[] { ((byte)0x06, (byte)0x18) }, controller.DataWrites);
      Assert.Equal(40f, chip.Temperatures[0]);

      // Already on bank 0: nothing is written.
      controller.DataWrites.Clear();
      chip.Update();
      Assert.Empty(controller.DataWrites);
    }

    [Fact]
    public void TheIT8689EBankIsNeverChanged() {
      FakeIT87Controller controller = FakeIT87Controller.FromB760MDump();
      controller.Registers[0x06] = 0x18 | 0x40;
      IT87XX chip = Create(controller, Chip.IT8689E);
      chip.Update();
      Assert.Empty(controller.DataWrites);
    }

    [Fact]
    public void TheIT87952EHasThreePwmOutputsWithExtendedDuty() {
      FakeIT87Controller controller = Controller();
      controller.Registers[0x17] = 0x00;  // PWM 3 in software mode
      controller.Registers[0x73] = 0x80;  // 50 %
      IT87XX chip = Create(controller, Chip.IT87952E);
      chip.Update();
      Assert.Equal(3, chip.Controls.Length);
      Assert.Equal(50f, chip.Controls[2]);
    }

    [Fact]
    public void TheIT8665EUsesItsOwnPwmRegisters() {
      FakeIT87Controller controller = Controller();
      controller.Registers[0x1E] = 0x00;  // PWM 4 in software mode
      controller.Registers[0x7B] = 0xFF;
      controller.Registers[0x7F] = 0x80;  // the default PWM 4 register
      IT87XX chip = Create(controller, Chip.IT8665E);
      chip.Update();
      Assert.Equal(100f, chip.Controls[3]);
    }

    [Fact]
    public void TheGigabyteControllerIsDisabledWhileAFanIsControlled() {
      FakeIT87Controller controller = Controller();
      controller.Registers[0x15] = 0x80;
      controller.Registers[0x16] = 0x80;
      FakeGigabyteController gigabyte = new FakeGigabyteController();
      IT87XX chip = Create(controller, Chip.IT87952E, gigabyte);

      chip.SetControl(0, 0x40);
      chip.SetControl(1, 0x40);
      Assert.Equal(new[] { false, false }, gigabyte.Enables);

      chip.SetControl(0, null);
      Assert.Equal(0, gigabyte.Restores);
      chip.SetControl(1, null);
      Assert.Equal(1, gigabyte.Restores);

      chip.Dispose();
      Assert.True(gigabyte.Disposed);
      Assert.Equal(0, controller.MutexDepth);
    }

    [Fact]
    public void ReadingNeverWritesOnTheNewChips() {
      foreach (Chip chipType in new[] { Chip.IT8613E, Chip.IT8625E,
        Chip.IT8628E, Chip.IT8631E, Chip.IT8638E, Chip.IT8696E,
        Chip.IT87952E, Chip.IT8790E })
      {
        FakeIT87Controller controller = Controller();
        IT87XX chip = Create(controller, chipType);
        chip.Update();
        chip.GetReport();
        Assert.Empty(controller.DataWrites);
      }
    }
  }

  /// <summary>The IsaBridgeEC module, emulating the controller's RAM.</summary>
  internal sealed class FakeIsaBridgeModule : IPawnIoModule {
    public byte EnableValue = 1;
    public bool Found = true;
    public long State = 0;
    public bool Mapped;
    public List<string> Calls { get; } = new List<string>();
    public List<byte> Writes { get; } = new List<byte>();
    public bool Disposed;

    public bool Execute(string function, ulong[] input, ulong[] output,
      out int hresult) {
      hresult = 0;
      Calls.Add(function);
      switch (function) {
        case IsaBridgeEc.FindMmioFunction:
          Assert.Equal(6, output.Length);
          if (Found) {
            output[0] = 0xFE000000;
            output[3] = 0xFE010000;
          }
          return true;
        case IsaBridgeEc.GetOriginalStateFunction:
          output[0] = 0;
          return true;
        case IsaBridgeEc.MapFunction:
          Mapped = true;
          return true;
        case IsaBridgeEc.UnmapFunction:
          Mapped = false;
          return true;
        case IsaBridgeEc.SetStateFunction:
          State = (long)input[0];
          return true;
        case IsaBridgeEc.AccessMmioFunction:
          Assert.Equal(5, input.Length);
          Assert.True(Mapped);
          Assert.Equal(2, State); // enabled for the chip at 0x4E
          Assert.Equal(1UL, input[0]);  // second Super I/O
          Assert.Equal(0x947UL, input[1]);
          if (input[3] == 1) {
            EnableValue = (byte)input[4];
            Writes.Add(EnableValue);
          } else {
            output[0] = EnableValue;
          }
          return true;
        default:
          hresult = -1;
          return false;
      }
    }

    public void Dispose() {
      Disposed = true;
    }
  }

  public class GigabyteControllerTests {

    public GigabyteControllerTests() {
      IsaBridgeGigabyteController.SettleMilliseconds = 0;
    }

    [Fact]
    public void IsaBridgeControllerIsDisabledAndRestored() {
      FakeIsaBridgeModule module = new FakeIsaBridgeModule();
      IsaBridgeGigabyteController controller =
        IsaBridgeGigabyteController.TryCreate(module);
      Assert.NotNull(controller);
      // Detection only reads: the ISA bridge decoding is left alone until
      // fan control needs the controller.
      Assert.DoesNotContain(IsaBridgeEc.SetStateFunction, module.Calls);
      Assert.DoesNotContain(IsaBridgeEc.MapFunction, module.Calls);
      Assert.DoesNotContain(IsaBridgeEc.AccessMmioFunction, module.Calls);

      Assert.True(controller.Enable(false));
      Assert.False(module.Mapped);
      Assert.Equal(-1, module.State); // back to the original state
      Assert.Equal(new byte[] { 0 }, module.Writes);
      Assert.True(controller.Enable(false));
      Assert.Equal(new byte[] { 0 }, module.Writes);

      controller.Restore();
      Assert.Equal(new byte[] { 0, 1 }, module.Writes);
      Assert.False(module.Mapped);

      controller.Dispose();
      Assert.True(module.Disposed);
    }

    [Fact]
    public void MissingControllerRamMeansNoController() {
      FakeIsaBridgeModule module = new FakeIsaBridgeModule { EnableValue = 0xFF };
      IsaBridgeGigabyteController absent =
        IsaBridgeGigabyteController.TryCreate(module);
      Assert.NotNull(absent);
      Assert.False(absent.Enable(false));
      Assert.False(absent.Enable(false));
      Assert.Empty(module.Writes);
      Assert.False(module.Mapped);
      Assert.Equal(-1, module.State);
      absent.Dispose();
      Assert.True(module.Disposed);
      Assert.Empty(module.Writes);

      module = new FakeIsaBridgeModule { Found = false };
      Assert.Null(IsaBridgeGigabyteController.TryCreate(module));
      Assert.True(module.Disposed);

      Assert.Null(IsaBridgeGigabyteController.TryCreate(null!));
    }

    /// <summary>The IT879xE ECIO mailbox at 0x3F0/0x3F4.</summary>
    private sealed class FakeEcio : IPortAccess {
      public readonly Dictionary<int, byte> Ram = new Dictionary<int, byte>();
      private readonly Queue<byte> data = new Queue<byte>();
      private byte command;
      private int offset;
      private int stage;
      private byte? pending;
      public List<(int Offset, byte Value)> Writes =
        new List<(int Offset, byte Value)>();

      public byte ReadIoPort(ushort port) {
        if (port == IT879xEcioPort.RegisterPort)
          return (byte)(pending.HasValue ? 1 : 0); // OBF, IBF never set
        if (port == IT879xEcioPort.ValuePort) {
          byte value = pending ?? 0;
          pending = null;
          return value;
        }
        return 0xFF;
      }

      public void WriteIoPort(ushort port, byte value) {
        if (port == IT879xEcioPort.RegisterPort) {
          command = value;
          stage = 0;
          return;
        }
        if (port != IT879xEcioPort.ValuePort)
          return;
        if (stage == 0) {
          offset = value << 8;
          stage = 1;
        } else if (stage == 1) {
          offset |= value;
          stage = 2;
          if (command == 0xB0)
            pending = Ram.TryGetValue(offset, out byte v) ? v : (byte)0;
        } else if (command == 0xB1) {
          Ram[offset] = value;
          Writes.Add((offset, value));
        }
      }

      public bool WaitIsaBusMutex(int millisecondsTimeout) { return true; }
      public void ReleaseIsaBusMutex() { }
    }

    [Fact]
    public void EcioControllerChecksTheVersionAndRestoresTheState() {
      FakeEcio ecio = new FakeEcio();
      LPCPort port = new LPCPort(0x4E, 0x4F, ecio);
      Assert.Null(EcioPortGigabyteController.TryCreate(port));

      ecio.Ram[0x900] = 1;
      ecio.Ram[0x947] = 1;
      EcioPortGigabyteController controller =
        EcioPortGigabyteController.TryCreate(port);
      Assert.NotNull(controller);

      Assert.True(controller.Enable(false));
      Assert.Equal(new[] { (0x947, (byte)0) }, ecio.Writes);
      controller.Dispose();
      Assert.Equal(new[] { (0x947, (byte)0), (0x947, (byte)1) }, ecio.Writes);
    }

    /// <summary>Nothing at 0x3F0/0x3F4: every read floats high.</summary>
    private sealed class FloatingBus : IPortAccess {
      public int Writes;
      public byte ReadIoPort(ushort port) { return 0xFF; }
      public void WriteIoPort(ushort port, byte value) { Writes++; }
      public bool WaitIsaBusMutex(int millisecondsTimeout) { return true; }
      public void ReleaseIsaBusMutex() { }
    }

    [Fact]
    public void EcioProbeGivesUpAtOnceWhenNothingAnswers() {
      FloatingBus bus = new FloatingBus();
      System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
      Assert.Null(EcioPortGigabyteController.TryCreate(new LPCPort(0x4E, 0x4F, bus)));
      Assert.True(clock.ElapsedMilliseconds < 500, clock.ElapsedMilliseconds + " ms");
      Assert.Equal(0, bus.Writes);
    }
  }
}
