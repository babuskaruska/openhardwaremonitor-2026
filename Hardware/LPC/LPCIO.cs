/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  The chip IDs, the board-dependent Nuvoton variants (NCT5585D, NCT6796D-S,
  NCT6687D-R), the NCT6701D activation and alternate base address and the
  Gigabyte controller probing are adapted from LibreHardwareMonitor
  (MPL-2.0), LibreHardwareMonitorLib/Hardware/Motherboard/Lpc/LpcIO.cs.

*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using OpenHardwareMonitor.Hardware.Mainboard;

namespace OpenHardwareMonitor.Hardware.LPC {

  /// <summary>
  /// What Super I/O detection needs to know about the board: a few chip IDs
  /// are shared by different parts, and the Gigabyte fan controller only
  /// exists on Gigabyte boards.
  /// </summary>
  internal sealed class LPCBoardInfo {
    public static readonly LPCBoardInfo Unknown =
      new LPCBoardInfo(Manufacturer.Unknown, Model.Unknown, null, false);

    public LPCBoardInfo(Manufacturer manufacturer, Model model,
      string productName, bool amdProcessor)
    {
      Manufacturer = manufacturer;
      Model = model;
      ProductName = productName ?? string.Empty;
      IsAmdProcessor = amdProcessor;
    }

    public Manufacturer Manufacturer { get; }
    public Model Model { get; }
    public string ProductName { get; }
    public bool IsAmdProcessor { get; }
  }

  internal class LPCIO {

    private readonly List<ISuperIO> superIOs = new List<ISuperIO>();
    private readonly StringBuilder report = new StringBuilder();
    private readonly LPCBoardInfo board;
    private readonly IPortAccess io;

    // I/O Ports
    private readonly ushort[] REGISTER_PORTS = new ushort[] { 0x2E, 0x4E };
    private readonly ushort[] VALUE_PORTS = new ushort[] { 0x2F, 0x4F };

    // Registers
    private const byte CHIP_ID_REGISTER = 0x20;
    private const byte CHIP_REVISION_REGISTER = 0x21;
    private const byte BASE_ADDRESS_REGISTER = 0x60;
    private const byte ALTERNATE_BASE_ADDRESS_REGISTER = 0x64;
    private const byte LOGICAL_DEVICE_ACTIVATE_REGISTER = 0x30;
    private const byte LOGICAL_DEVICE_ACTIVATE_ENABLED = 0x01;

    private void ReportUnknownChip(LPCPort port, string type, int chip) {
      report.Append("Chip ID: Unknown ");
      report.Append(type);
      report.Append(" with ID 0x");
      report.Append(chip.ToString("X", CultureInfo.InvariantCulture));
      report.Append(" at 0x");
      report.Append(port.RegisterPort.ToString("X",
        CultureInfo.InvariantCulture));
      report.Append("/0x");
      report.AppendLine(port.ValuePort.ToString("X",
        CultureInfo.InvariantCulture));
      report.AppendLine();
    }

    private static bool IsInvalidRuntimeBase(ushort address) {
      return address < 0x100 || (address & 0xF007) != 0;
    }

    #region Winbond, Nuvoton, Fintek

    private const byte FINTEK_VENDOR_ID_REGISTER = 0x23;
    private const ushort FINTEK_VENDOR_ID = 0x1934;

    private const byte WINBOND_NUVOTON_HARDWARE_MONITOR_LDN = 0x0B;

    private const byte F71858_HARDWARE_MONITOR_LDN = 0x02;
    private const byte FINTEK_HARDWARE_MONITOR_LDN = 0x04;

    /// <summary>
    /// Maps a Winbond, Nuvoton or Fintek chip ID and revision to the chip and
    /// the logical device number of its hardware monitor. Some IDs are shared
    /// between parts and are told apart by the board.
    /// </summary>
    internal static Chip IdentifyWinbondFintek(byte id, byte revision,
      LPCBoardInfo board, out byte logicalDeviceNumber)
    {
      logicalDeviceNumber = WINBOND_NUVOTON_HARDWARE_MONITOR_LDN;
      board = board ?? LPCBoardInfo.Unknown;

      switch (id) {
        case 0x05:
          switch (revision) {
            case 0x07:
              logicalDeviceNumber = F71858_HARDWARE_MONITOR_LDN;
              return Chip.F71858;
            case 0x41:
              logicalDeviceNumber = FINTEK_HARDWARE_MONITOR_LDN;
              return Chip.F71882;
          } break;
        case 0x06:
          if (revision == 0x01) {
            logicalDeviceNumber = FINTEK_HARDWARE_MONITOR_LDN;
            return Chip.F71862;
          } break;
        case 0x07:
          if (revision == 0x23) {
            logicalDeviceNumber = FINTEK_HARDWARE_MONITOR_LDN;
            return Chip.F71889F;
          } break;
        case 0x08:
          if (revision == 0x14) {
            logicalDeviceNumber = FINTEK_HARDWARE_MONITOR_LDN;
            return Chip.F71869;
          } break;
        case 0x09:
          switch (revision) {
            case 0x01:
              logicalDeviceNumber = FINTEK_HARDWARE_MONITOR_LDN;
              return Chip.F71808E;
            case 0x09:
              logicalDeviceNumber = FINTEK_HARDWARE_MONITOR_LDN;
              return Chip.F71889ED;
          } break;
        case 0x10:
          switch (revision) {
            case 0x05:
              logicalDeviceNumber = FINTEK_HARDWARE_MONITOR_LDN;
              return Chip.F71889AD;
            case 0x07:
              logicalDeviceNumber = FINTEK_HARDWARE_MONITOR_LDN;
              return Chip.F71869A;
          } break;
        case 0x11:
          switch (revision) {
            case 0x06:
              logicalDeviceNumber = FINTEK_HARDWARE_MONITOR_LDN;
              return Chip.F71878AD;
            case 0x18:
              logicalDeviceNumber = FINTEK_HARDWARE_MONITOR_LDN;
              return Chip.F71811;
          } break;
        case 0x52:
          switch (revision) {
            case 0x17:
            case 0x3A:
            case 0x41:
              return Chip.W83627HF;
          } break;
        case 0x82:
          if ((revision & 0xF0) == 0x80)
            return Chip.W83627THF;
          break;
        case 0x85:
          if (revision == 0x41)
            return Chip.W83687THF;
          break;
        case 0x88:
          switch (revision & 0xF0) {
            case 0x50:
            case 0x60:
              return Chip.W83627EHF;
          } break;
        case 0xA0:
          if ((revision & 0xF0) == 0x20)
            return Chip.W83627DHG;
          break;
        case 0xA5:
          if ((revision & 0xF0) == 0x10)
            return Chip.W83667HG;
          break;
        case 0xB0:
          if ((revision & 0xF0) == 0x70)
            return Chip.W83627DHGP;
          break;
        case 0xB3:
          if ((revision & 0xF0) == 0x50)
            return Chip.W83667HGB;
          break;
        case 0xB4:
          if ((revision & 0xF0) == 0x70)
            return Chip.NCT6771F;
          break;
        case 0xC3:
          if ((revision & 0xF0) == 0x30)
            return Chip.NCT6776F;
          break;
        case 0xC4:
          if ((revision & 0xF0) == 0x50)
            return Chip.NCT610X;
          break;
        case 0xC5:
          if ((revision & 0xF0) == 0x60)
            return Chip.NCT6779D;
          break;
        case 0xC7:
          if (revision == 0x32)
            return Chip.NCT6683D;
          break;
        case 0xC8:
          if (revision == 0x03)
            return Chip.NCT6791D;
          break;
        case 0xC9:
          switch (revision) {
            case 0x11: return Chip.NCT6792D;
            case 0x13: return Chip.NCT6792DA;
          } break;
        case 0xD1:
          if (revision == 0x21)
            return Chip.NCT6793D;
          break;
        case 0xD3:
          if (revision == 0x52)
            return Chip.NCT6795D;
          break;
        case 0xD4:
          switch (revision) {
            case 0x23: return Chip.NCT6796D;
            case 0x2A:
              return board.Model == Model.X870E_NOVA_WIFI ?
                Chip.NCT5585D : Chip.NCT6796DR;
            case 0x2B: return Chip.NCT6798D;
            case 0x40:
            case 0x41: return Chip.NCT6686D;
            case 0x51: return Chip.NCT6797D;
          } break;
        case 0xD5:
          if (revision == 0x92)
            return IsMsiNct6687DRBoard(board) ? Chip.NCT6687DR : Chip.NCT6687D;
          break;
        case 0xD8:
          switch (revision) {
            case 0x02:
              // UNTESTED. Register-compatible with the NCT6798D. A few ASRock
              // boards report the same ID for an NCT6796D-S.
              return board.Model == Model.X870E_NOVA_WIFI ||
                board.Model == Model.B650M_HDV_M_2 ?
                Chip.NCT6796DS : Chip.NCT6799D;
            case 0x06: return Chip.NCT6701D;
          } break;
      }
      return Chip.Unknown;
    }

    // MSI's AM5 and LGA1851 800-series boards wire the NCT6687D differently.
    private static bool IsMsiNct6687DRBoard(LPCBoardInfo board) {
      if (board.Manufacturer != Manufacturer.MSI)
        return false;
      foreach (string series in new[] { "B840", "B850", "B860", "X870", "Z890" })
        if (board.ProductName.IndexOf(series,
          StringComparison.OrdinalIgnoreCase) >= 0)
          return true;
      return false;
    }

    private static bool HasNuvotonIOSpaceLock(Chip chip) {
      switch (chip) {
        case Chip.NCT6791D:
        case Chip.NCT6792D:
        case Chip.NCT6792DA:
        case Chip.NCT6793D:
        case Chip.NCT6795D:
        case Chip.NCT6796D:
        case Chip.NCT6796DR:
        case Chip.NCT6796DS:
        case Chip.NCT6797D:
        case Chip.NCT6798D:
        case Chip.NCT6799D:
        case Chip.NCT6701D:
          return true;
        default:
          return false;
      }
    }

    private bool DetectWinbondFintek(LPCPort port) {
      port.WinbondNuvotonFintekEnter();

      byte id = port.ReadByte(CHIP_ID_REGISTER);
      byte revision = port.ReadByte(CHIP_REVISION_REGISTER);
      Chip chip = IdentifyWinbondFintek(id, revision, board,
        out byte logicalDeviceNumber);

      if (chip == Chip.Unknown) {
        if (id != 0 && id != 0xff) {
          port.WinbondNuvotonFintekExit();

          ReportUnknownChip(port, "Winbond / Nuvoton / Fintek",
            ((id << 8) | revision));
        }
        return false;
      }

      port.Select(logicalDeviceNumber);

      // Some NCT6701D firmware leaves the hardware monitor device disabled.
      if (chip == Chip.NCT6701D &&
        port.ReadByte(LOGICAL_DEVICE_ACTIVATE_REGISTER) == 0)
        port.WriteByte(LOGICAL_DEVICE_ACTIVATE_REGISTER,
          LOGICAL_DEVICE_ACTIVATE_ENABLED);

      ushort address = port.ReadWord(BASE_ADDRESS_REGISTER);
      Thread.Sleep(1);
      ushort verify = port.ReadWord(BASE_ADDRESS_REGISTER);

      // The D8 family can expose the runtime base through 0x64/0x65.
      if (chip == Chip.NCT6701D && address == verify &&
        IsInvalidRuntimeBase(address))
      {
        address = port.ReadWord(ALTERNATE_BASE_ADDRESS_REGISTER);
        Thread.Sleep(1);
        verify = port.ReadWord(ALTERNATE_BASE_ADDRESS_REGISTER);
      }

      ushort vendorID = port.ReadWord(FINTEK_VENDOR_ID_REGISTER);

      // disable the hardware monitor i/o space lock on NCT679XD chips
      if (address == verify && HasNuvotonIOSpaceLock(chip))
        port.NuvotonDisableIOSpaceLock();

      // restricted backends (PawnIO) unlock the chip's ranges in config mode
      port.PrepareAccess();
      port.WinbondNuvotonFintekExit();

      if (address != verify) {
        report.Append("Chip ID: 0x");
        report.AppendLine(chip.ToString("X"));
        report.Append("Chip revision: 0x");
        report.AppendLine(revision.ToString("X",
          CultureInfo.InvariantCulture));
        report.AppendLine("Error: Address verification failed");
        report.AppendLine();
        return false;
      }

      // some Fintek chips have address register offset 0x05 added already
      if ((address & 0x07) == 0x05)
        address &= 0xFFF8;

      if (IsInvalidRuntimeBase(address)) {
        report.Append("Chip ID: 0x");
        report.AppendLine(chip.ToString("X"));
        report.Append("Chip revision: 0x");
        report.AppendLine(revision.ToString("X",
          CultureInfo.InvariantCulture));
        report.Append("Error: Invalid address 0x");
        report.AppendLine(address.ToString("X",
          CultureInfo.InvariantCulture));
        report.AppendLine();
        return false;
      }

      switch (chip) {
        case Chip.W83627DHG:
        case Chip.W83627DHGP:
        case Chip.W83627EHF:
        case Chip.W83627HF:
        case Chip.W83627THF:
        case Chip.W83667HG:
        case Chip.W83667HGB:
        case Chip.W83687THF:
          superIOs.Add(new W836XX(chip, revision, address, io));
          break;
        case Chip.NCT610X:
        case Chip.NCT6683D:
        case Chip.NCT6686D:
        case Chip.NCT6687D:
        case Chip.NCT6687DR:
        case Chip.NCT6701D:
        case Chip.NCT5585D:
        case Chip.NCT6771F:
        case Chip.NCT6776F:
        case Chip.NCT6779D:
        case Chip.NCT6791D:
        case Chip.NCT6792D:
        case Chip.NCT6792DA:
        case Chip.NCT6793D:
        case Chip.NCT6795D:
        case Chip.NCT6796D:
        case Chip.NCT6796DR:
        case Chip.NCT6796DS:
        case Chip.NCT6797D:
        case Chip.NCT6798D:
        case Chip.NCT6799D:
          superIOs.Add(new NCT677X(chip, revision, address, port));
          break;
        case Chip.F71858:
        case Chip.F71862:
        case Chip.F71869:
        case Chip.F71878AD:
        case Chip.F71869A: // also F71811
        case Chip.F71882:
        case Chip.F71889AD:
        case Chip.F71889ED:
        case Chip.F71889F:
        case Chip.F71808E:
          if (vendorID != FINTEK_VENDOR_ID) {
            report.Append("Chip ID: 0x");
            report.AppendLine(chip.ToString("X"));
            report.Append("Chip revision: 0x");
            report.AppendLine(revision.ToString("X",
              CultureInfo.InvariantCulture));
            report.Append("Error: Invalid vendor ID 0x");
            report.AppendLine(vendorID.ToString("X",
              CultureInfo.InvariantCulture));
            report.AppendLine();
            return false;
          }
          superIOs.Add(new F718XX(chip, address, io));
          break;
        default: break;
      }

      return true;
    }

    #endregion

    #region ITE

    private const byte IT87_ENVIRONMENT_CONTROLLER_LDN = 0x04;
    private const byte IT8705_GPIO_LDN = 0x05;
    private const byte IT87XX_GPIO_LDN = 0x07;
    private const byte IT87XX_SMFI_LDN = 0x0F;
    private const byte IT87_CHIP_VERSION_REGISTER = 0x22;

    internal static Chip IdentifyIT87(ushort chipID) {
      switch (chipID) {
        case 0x8613: return Chip.IT8613E;
        case 0x8620: return Chip.IT8620E;
        case 0x8625: return Chip.IT8625E;
        case 0x8628: return Chip.IT8628E;
        case 0x8631: return Chip.IT8631E;
        case 0x8638: return Chip.IT8638E;
        case 0x8655: return Chip.IT8655E;
        case 0x8665: return Chip.IT8665E;
        case 0x8686: return Chip.IT8686E;
        case 0x8688: return Chip.IT8688E;
        case 0x8689: return Chip.IT8689E;
        case 0x8695: return Chip.IT87952E;
        case 0x8696: return Chip.IT8696E;
        case 0x8705: return Chip.IT8705F;
        case 0x8712: return Chip.IT8712F;
        case 0x8716: return Chip.IT8716F;
        case 0x8718: return Chip.IT8718F;
        case 0x8720: return Chip.IT8720F;
        case 0x8721: return Chip.IT8721F;
        case 0x8726: return Chip.IT8726F;
        case 0x8728: return Chip.IT8728F;
        case 0x8733: return Chip.IT879XE;
        case 0x8771: return Chip.IT8771E;
        case 0x8772: return Chip.IT8772E;
        case 0x8790: return Chip.IT8790E;
        default: return Chip.Unknown;
      }
    }

    private bool DetectIT87(LPCPort port) {

      // IT87XX can enter only on port 0x2E and 0x4E
      if (port.RegisterPort != 0x2E && port.RegisterPort != 0x4E)
        return false;

      // A second chip at 0x4E that is already in configuration mode is left
      // as it is: entering it again makes an IT8792E report ID 0x8883.
      ushort chipID;
      if (port.RegisterPort != 0x4E ||
        !port.TryReadWord(CHIP_ID_REGISTER, out chipID))
      {
        port.IT87Enter();
        chipID = port.ReadWord(CHIP_ID_REGISTER);
      }

      Chip chip = IdentifyIT87(chipID);
      if (chip == Chip.Unknown) {
        if (chipID != 0 && chipID != 0xffff) {
          port.IT87Exit();

          ReportUnknownChip(port, "ITE", chipID);
        }
        return false;
      }

      port.Select(IT87_ENVIRONMENT_CONTROLLER_LDN);
      ushort address = port.ReadWord(BASE_ADDRESS_REGISTER);
      Thread.Sleep(1);
      ushort verify = port.ReadWord(BASE_ADDRESS_REGISTER);

      byte version = (byte)(port.ReadByte(IT87_CHIP_VERSION_REGISTER) & 0x0F);

      ushort gpioAddress;
      ushort gpioVerify;
      if (chip == Chip.IT8705F) {
        port.Select(IT8705_GPIO_LDN);
        gpioAddress = port.ReadWord(BASE_ADDRESS_REGISTER);
        Thread.Sleep(1);
        gpioVerify = port.ReadWord(BASE_ADDRESS_REGISTER);
      } else {
        port.Select(IT87XX_GPIO_LDN);
        gpioAddress = port.ReadWord(BASE_ADDRESS_REGISTER + 2);
        Thread.Sleep(1);
        gpioVerify = port.ReadWord(BASE_ADDRESS_REGISTER + 2);
      }

      bool smfiEnabled = IsGigabyteControllerCandidate(port, chip) &&
        IsSmfiEnabled(port);

      // restricted backends (PawnIO) unlock the chip's ranges in config mode
      port.PrepareAccess();
      port.IT87Exit();

      if (address != verify || IsInvalidRuntimeBase(address)) {
        report.Append("Chip ID: 0x");
        report.AppendLine(chip.ToString("X"));
        report.Append("Error: Invalid address 0x");
        report.AppendLine(address.ToString("X",
          CultureInfo.InvariantCulture));
        report.AppendLine();
        return false;
      }

      if (gpioAddress != gpioVerify || IsInvalidRuntimeBase(gpioAddress)) {
        report.Append("Chip ID: 0x");
        report.AppendLine(chip.ToString("X"));
        report.Append("Error: Invalid GPIO address 0x");
        report.AppendLine(gpioAddress.ToString("X",
          CultureInfo.InvariantCulture));
        report.AppendLine();
        return false;
      }

      IGigabyteController gigabyteController = null;
      if (IsGigabyteControllerCandidate(port, chip))
        gigabyteController = GigabyteControllerFactory(port, chip, board,
          smfiEnabled, report);

      superIOs.Add(new IT87XX(chip, address, gpioAddress, version, io,
        gigabyteController));
      return true;
    }

    /// <summary>
    /// The Gigabyte fan controller lives in custom firmware on the second
    /// ITE chip (at 0x4E) of a few Gigabyte boards. When present it overrides
    /// manual fan speeds on that chip, so fan control disables it while a
    /// fan is under software control.
    /// </summary>
    private bool IsGigabyteControllerCandidate(LPCPort port, Chip chip) {
      return board.Manufacturer == Manufacturer.Gigabyte &&
        port.RegisterPort == 0x4E &&
        (chip == Chip.IT8790E || chip == Chip.IT879XE ||
         chip == Chip.IT87952E);
    }

    // The shared memory/flash interface device must be active for the
    // controller's RAM to be reachable through the ISA bridge.
    private static bool IsSmfiEnabled(LPCPort port) {
      port.Select(IT87XX_SMFI_LDN);
      byte enabled = port.ReadByte(LOGICAL_DEVICE_ACTIVATE_REGISTER);
      Thread.Sleep(1);
      byte enabledVerify = port.ReadByte(LOGICAL_DEVICE_ACTIVATE_REGISTER);
      return enabled == enabledVerify && enabled != 0;
    }

    /// <summary>
    /// Creates the Gigabyte controller for a candidate chip, or returns null.
    /// Replaceable for unit tests.
    /// </summary>
    internal static Func<LPCPort, Chip, LPCBoardInfo, bool, StringBuilder,
      IGigabyteController> GigabyteControllerFactory =
      GigabyteController.TryCreate;

    #endregion

    #region SMSC

    private bool DetectSMSC(LPCPort port) {
      port.SMSCEnter();

      ushort chipID = port.ReadWord(CHIP_ID_REGISTER);
      if (chipID != 0 && chipID != 0xffff) {
        port.SMSCExit();
        ReportUnknownChip(port, "SMSC", chipID);
      }

      return false;
    }

    #endregion

    private void Detect() {

      for (int i = 0; i < REGISTER_PORTS.Length; i++) {
        var port = new LPCPort(REGISTER_PORTS[i], VALUE_PORTS[i], io);

        if (DetectWinbondFintek(port)) continue;

        if (DetectIT87(port)) continue;

        if (DetectSMSC(port)) continue;
      }
    }

    public LPCIO() : this(LPCBoardInfo.Unknown) { }

    public LPCIO(LPCBoardInfo board) : this(board, null) { }

    /// <param name="io">Port access, or null for <see cref="Ring0"/>. When
    /// it is given, detection runs even without an open backend.</param>
    internal LPCIO(LPCBoardInfo board, IPortAccess io) {
      this.board = board ?? LPCBoardInfo.Unknown;
      this.io = io ?? Ring0PortAccess.Instance;

      if (io == null && !Ring0.IsOpen)
        return;

      // Detection runs once: giving up after 100 ms while another
      // monitoring tool held the bus left the session without any mainboard
      // sensor or fan control. Two seconds at start is the better trade.
      if (!this.io.WaitIsaBusMutex(2000)) {
        report.AppendLine("The ISA bus was held by another program for 2 s; " +
          "no Super I/O chip was looked for.");
        report.AppendLine();
        return;
      }

      try {
        Detect();
      } finally {
        this.io.ReleaseIsaBusMutex();
      }
    }

    public ISuperIO[] SuperIO {
      get {
        return superIOs.ToArray();
      }
    }

    public string GetReport() {
      if (report.Length > 0) {
        return "LPCIO" + Environment.NewLine + Environment.NewLine + report;
      } else
        return null;
    }

    public void Close() {
      foreach (ISuperIO superIO in superIOs)
        (superIO as IDisposable)?.Dispose();
    }
  }
}
