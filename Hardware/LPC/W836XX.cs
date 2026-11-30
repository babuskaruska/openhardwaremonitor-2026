/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2009-2011 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  Ported from LibreHardwareMonitor (MPL-2.0),
  LibreHardwareMonitorLib/Hardware/Motherboard/Lpc/W836XX.cs. Port access goes
  through IPortAccess, i.e. the PawnIO LpcIO module in production.

*/

using System;
using System.Globalization;
using System.Text;

namespace OpenHardwareMonitor.Hardware.LPC {

  internal class W836XX : ISuperIO, ISuperIODefaults {
    private readonly IPortAccess io;
    private readonly ushort address;
    private readonly byte revision;
    private readonly bool[] peciTemperature = Array.Empty<bool>();
    private readonly byte[] voltageBank = Array.Empty<byte>();
    private readonly float voltageGain = 0.008f;
    private readonly byte[] voltageRegister = Array.Empty<byte>();

    // Added to control fans.
    private readonly byte[] fanPwmRegister = Array.Empty<byte>();
    private readonly byte[] fanPrimaryControlModeRegister = Array.Empty<byte>();
    private readonly byte[] fanPrimaryControlValue = Array.Empty<byte>();
    private readonly byte[] fanSecondaryControlModeRegister = Array.Empty<byte>();
    private readonly byte[] fanSecondaryControlValue = Array.Empty<byte>();
    private readonly byte[] fanTertiaryControlModeRegister = Array.Empty<byte>();
    private readonly byte[] fanTertiaryControlValue = Array.Empty<byte>();

    private readonly byte[] initialFanControlValue = Array.Empty<byte>();
    private readonly byte[] initialFanSecondaryControlValue = Array.Empty<byte>();
    private readonly byte[] initialFanTertiaryControlValue = Array.Empty<byte>();
    private readonly bool[] restoreDefaultFanPwmControlRequired = Array.Empty<bool>();

    public W836XX(Chip chip, byte revision, ushort address)
      : this(chip, revision, address, Ring0PortAccess.Instance) { }

    public W836XX(Chip chip, byte revision, ushort address, IPortAccess io) {
      this.io = io ?? Ring0PortAccess.Instance;
      this.address = address;
      this.revision = revision;
      Chip = chip;

      if (!IsWinbondVendor())
        return;

      Temperatures = new float?[3];
      peciTemperature = new bool[3];
      switch (chip) {
        case Chip.W83667HG:
        case Chip.W83667HGB:
          // note temperature sensor registers that read PECI
          byte flag = ReadByte(0, TEMPERATURE_SOURCE_SELECT_REG);
          peciTemperature[0] = (flag & 0x04) != 0;
          peciTemperature[1] = (flag & 0x40) != 0;
          peciTemperature[2] = false;
          break;

        case Chip.W83627DHG:
        case Chip.W83627DHGP:
          // note temperature sensor registers that read PECI
          byte sel = ReadByte(0, TEMPERATURE_SOURCE_SELECT_REG);
          peciTemperature[0] = (sel & 0x07) != 0;
          peciTemperature[1] = (sel & 0x70) != 0;
          peciTemperature[2] = false;
          break;

        default:
          // no PECI support
          peciTemperature[0] = false;
          peciTemperature[1] = false;
          peciTemperature[2] = false;
          break;
      }

      switch (chip) {
        case Chip.W83627EHF:
          Voltages = new float?[10];
          voltageRegister = new byte[] { 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x50, 0x51, 0x52 };
          voltageBank = new byte[] { 0, 0, 0, 0, 0, 0, 0, 5, 5, 5 };
          voltageGain = 0.008f;

          Fans = new float?[5];
          fanPwmRegister = new byte[] { 0x01, 0x03, 0x11 }; // Fan PWM values.
          fanPrimaryControlModeRegister = new byte[] { 0x04, 0x04, 0x12 }; // Primary control register.
          fanPrimaryControlValue = new byte[] { 0b11110011, 0b11001111, 0b11111001 }; // Values to gain control of fans.
          initialFanControlValue = new byte[3]; // To store primary default value.
          initialFanSecondaryControlValue = new byte[3]; // To store secondary default value.

          Controls = new float?[3];
          break;

        case Chip.W83627DHG:
        case Chip.W83627DHGP:
          Voltages = new float?[9];
          voltageRegister = new byte[] { 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x50, 0x51 };
          voltageBank = new byte[] { 0, 0, 0, 0, 0, 0, 0, 5, 5 };

          voltageGain = 0.008f;
          Fans = new float?[5];
          fanPwmRegister = new byte[] { 0x01, 0x03, 0x11 }; // Fan PWM values
          fanPrimaryControlModeRegister = new byte[] { 0x04, 0x04, 0x12 }; // added. Primary control register
          fanPrimaryControlValue = new byte[] { 0b11110011, 0b11001111, 0b11111001 }; // Values to gain control of fans
          initialFanControlValue = new byte[3]; // To store primary default value
          initialFanSecondaryControlValue = new byte[3]; // To store secondary default value.

          Controls = new float?[3];
          break;

        case Chip.W83667HG:
        case Chip.W83667HGB:
          Voltages = new float?[9];
          voltageRegister = new byte[] { 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x50, 0x51 };
          voltageBank = new byte[] { 0, 0, 0, 0, 0, 0, 0, 5, 5 };
          voltageGain = 0.008f;

          Fans = new float?[5];
          fanPwmRegister = new byte[] { 0x01, 0x03, 0x11 }; // Fan PWM values.
          fanPrimaryControlModeRegister = new byte[] { 0x04, 0x04, 0x12 }; // Primary control register.
          fanPrimaryControlValue = new byte[] { 0b11110011, 0b11001111, 0b11111001 }; // Values to gain control of fans.
          fanSecondaryControlModeRegister = new byte[] { 0x7c, 0x7c, 0x7c }; // Secondary control register for SmartFan4.
          fanSecondaryControlValue = new byte[] { 0b11101111, 0b11011111, 0b10111111 }; // Values for secondary register to gain control of fans.
          fanTertiaryControlModeRegister = new byte[] { 0x62, 0x7c, 0x62 }; // Tertiary control register. 2nd fan doesn't have Tertiary control, same as secondary to avoid change.
          fanTertiaryControlValue = new byte[] { 0b11101111, 0b11011111, 0b11011111 }; // Values for tertiary register to gain control of fans. 2nd fan doesn't have Tertiary control, same as secondary to avoid change.

          initialFanControlValue = new byte[3]; // To store primary default value.
          initialFanSecondaryControlValue = new byte[3]; // To store secondary default value.
          initialFanTertiaryControlValue = new byte[3]; // To store tertiary default value.
          Controls = new float?[3];
          break;

        case Chip.W83627HF:
          Voltages = new float?[7];
          voltageRegister = new byte[] { 0x20, 0x21, 0x22, 0x23, 0x24, 0x50, 0x51 };
          voltageBank = new byte[] { 0, 0, 0, 0, 0, 5, 5 };
          voltageGain = 0.016f;

          Fans = new float?[3];
          fanPwmRegister = new byte[] { 0x5A, 0x5B }; // Fan PWM values.

          Controls = new float?[2];
          break;

        case Chip.W83627THF:
          Voltages = new float?[7];
          voltageRegister = new byte[] { 0x20, 0x21, 0x22, 0x23, 0x24, 0x50, 0x51 };
          voltageBank = new byte[] { 0, 0, 0, 0, 0, 5, 5 };
          voltageGain = 0.016f;

          Fans = new float?[3];
          fanPwmRegister = new byte[] { 0x01, 0x03, 0x11 }; // Fan PWM values.
          fanPrimaryControlModeRegister = new byte[] { 0x04, 0x04, 0x12 }; // Primary control register.
          fanPrimaryControlValue = new byte[] { 0b11110011, 0b11001111, 0b11111001 }; // Values to gain control of fans.
          initialFanControlValue = new byte[3]; // To store primary default value.

          Controls = new float?[3];
          break;

        case Chip.W83687THF:
          Voltages = new float?[7];
          voltageRegister = new byte[] { 0x20, 0x21, 0x22, 0x23, 0x24, 0x50, 0x51 };
          voltageBank = new byte[] { 0, 0, 0, 0, 0, 5, 5 };
          voltageGain = 0.016f;

          Fans = new float?[3];
          break;
      }

      restoreDefaultFanPwmControlRequired = new bool[fanPrimaryControlModeRegister.Length];
    }

    public Chip Chip { get; }

    public float?[] Controls { get; } = Array.Empty<float?>();

    public float?[] Fans { get; } = Array.Empty<float?>();

    public float?[] Temperatures { get; } = Array.Empty<float?>();

    public float?[] Voltages { get; } = Array.Empty<float?>();

    public byte? ReadGPIO(int index) {
      return null;
    }

    public void WriteGPIO(int index, byte value)
    { }

    // ---- ISuperIODefaults -------------------------------------------------
    // Which saved states are automatic is not verified for this chip, so no
    // state is handed over: the fan watchdog sets such a fan to full speed
    // instead, and only forgetting is supported.

    public byte[] GetSavedDefault(int index) {
      return null;
    }

    public bool IsSafeDefault(int index, byte[] state) {
      return false;
    }

    public bool LoadSavedDefault(int index, byte[] state) {
      return false;
    }

    public void ForgetSavedDefault(int index) {
      if (index >= 0 && index < restoreDefaultFanPwmControlRequired.Length)
        restoreDefaultFanPwmControlRequired[index] = false;
    }

    public void SetControl(int index, byte? value) {
      if (index < 0 || index >= Controls.Length)
        throw new ArgumentOutOfRangeException(nameof(index));

      if (!io.WaitIsaBusMutex(10))
        return;

      // In a finally: a failed port access must not leave the bus lock held,
      // which would shut every other monitoring program out for good.
      try {
        if (value.HasValue) {
          SaveDefaultFanPwmControl(index);
          if (fanPrimaryControlModeRegister.Length > 0) {
            WriteByte(0, fanPrimaryControlModeRegister[index], (byte)(fanPrimaryControlValue[index] & ReadByte(0, fanPrimaryControlModeRegister[index])));
            if (fanSecondaryControlModeRegister.Length > 0) {
              if (fanSecondaryControlModeRegister[index] != fanPrimaryControlModeRegister[index]) {
                WriteByte(0, fanSecondaryControlModeRegister[index], (byte)(fanSecondaryControlValue[index] & ReadByte(0, fanSecondaryControlModeRegister[index])));
              }

              if (fanTertiaryControlModeRegister.Length > 0 && fanTertiaryControlModeRegister[index] != fanSecondaryControlModeRegister[index]) {
                WriteByte(0, fanTertiaryControlModeRegister[index], (byte)(fanTertiaryControlValue[index] & ReadByte(0, fanTertiaryControlModeRegister[index])));
              }
            }
          }

          // set output value
          WriteByte(0, fanPwmRegister[index], value.Value);
        } else {
          RestoreDefaultFanPwmControl(index);
        }
      } finally {
        io.ReleaseIsaBusMutex();
      }
    }

    private void SaveDefaultFanPwmControl(int index) { //added to save initial control values
      if (fanPrimaryControlModeRegister.Length > 0 &&
        initialFanControlValue.Length > 0 &&
        fanPrimaryControlValue.Length > 0 &&
        restoreDefaultFanPwmControlRequired.Length > 0 &&
        !restoreDefaultFanPwmControlRequired[index]) {
        initialFanControlValue[index] = ReadByte(0, fanPrimaryControlModeRegister[index]);
        if (fanSecondaryControlModeRegister.Length > 0 && initialFanSecondaryControlValue.Length > 0 && fanSecondaryControlValue.Length > 0) {
          if (fanSecondaryControlModeRegister[index] != fanPrimaryControlModeRegister[index]) {
            initialFanSecondaryControlValue[index] = ReadByte(0, fanSecondaryControlModeRegister[index]);
          }

          if (fanTertiaryControlModeRegister.Length > 0 &&
            initialFanTertiaryControlValue.Length > 0 &&
            fanTertiaryControlValue.Length > 0 &&
            fanTertiaryControlModeRegister[index] != fanSecondaryControlModeRegister[index]) {
            initialFanTertiaryControlValue[index] = ReadByte(0, fanTertiaryControlModeRegister[index]);
          }
        }

        restoreDefaultFanPwmControlRequired[index] = true;
      }
    }

    private void RestoreDefaultFanPwmControl(int index) { //added to restore initial control values
      if (fanPrimaryControlModeRegister.Length > 0 &&
        initialFanControlValue.Length > 0 &&
        fanPrimaryControlValue.Length > 0 &&
        restoreDefaultFanPwmControlRequired.Length > 0 &&
        restoreDefaultFanPwmControlRequired[index]) {
        WriteByte(0,
              fanPrimaryControlModeRegister[index],
              (byte)((initialFanControlValue[index] & ~fanPrimaryControlValue[index]) |
                 ReadByte(0, fanPrimaryControlModeRegister[index]))); //bitwise operands to change only desired bits

        if (fanSecondaryControlModeRegister.Length > 0 && initialFanSecondaryControlValue.Length > 0 && fanSecondaryControlValue.Length > 0) {
          if (fanSecondaryControlModeRegister[index] != fanPrimaryControlModeRegister[index]) {
            WriteByte(0,
                  fanSecondaryControlModeRegister[index],
                  (byte)((initialFanSecondaryControlValue[index] & ~fanSecondaryControlValue[index]) |
                     ReadByte(0, fanSecondaryControlModeRegister[index]))); //bitwise operands to change only desired bits
          }

          if (fanTertiaryControlModeRegister.Length > 0 &&
            initialFanTertiaryControlValue.Length > 0 &&
            fanTertiaryControlValue.Length > 0 &&
            fanTertiaryControlModeRegister[index] != fanSecondaryControlModeRegister[index]) {
            WriteByte(0,
                  fanTertiaryControlModeRegister[index],
                  (byte)((initialFanTertiaryControlValue[index] & ~fanTertiaryControlValue[index]) | ReadByte(0, fanTertiaryControlModeRegister[index]))); //bitwise operands to change only desired bits
          }
        }

        restoreDefaultFanPwmControlRequired[index] = false;
      }
    }

    public void Update() {
      if (!io.WaitIsaBusMutex(10))
        return;

      // In a finally: a failed port access must not leave the bus lock held,
      // which would shut every other monitoring program out for good.
      try {
        for (int i = 0; i < Voltages.Length; i++) {
          if (voltageRegister[i] != VOLTAGE_VBAT_REG) {
            // two special VCore measurement modes for W83627THF
            float fValue;
            if ((Chip == Chip.W83627HF || Chip == Chip.W83627THF || Chip == Chip.W83687THF) && i == 0) {
              byte vrmConfiguration = ReadByte(0, 0x18);
              int value = ReadByte(voltageBank[i], voltageRegister[i]);
              if ((vrmConfiguration & 0x01) == 0)
                fValue = 0.016f * value; // VRM8 formula
              else
                fValue = (0.00488f * value) + 0.69f; // VRM9 formula
            } else {
              int value = ReadByte(voltageBank[i], voltageRegister[i]);
              fValue = voltageGain * value;
            }

            if (fValue > 0)
              Voltages[i] = fValue;
            else
              Voltages[i] = null;
          } else {
            // Battery voltage
            bool valid = (ReadByte(0, 0x5D) & 0x01) > 0;
            if (valid) {
              Voltages[i] = voltageGain * ReadByte(5, VOLTAGE_VBAT_REG);
            } else {
              Voltages[i] = null;
            }
          }
        }

        for (int i = 0; i < Temperatures.Length; i++) {
          int value = (sbyte)ReadByte(TEMPERATURE_BANK[i], TEMPERATURE_REG[i]) << 1;
          if (TEMPERATURE_BANK[i] > 0)
            value |= ReadByte(TEMPERATURE_BANK[i], (byte)(TEMPERATURE_REG[i] + 1)) >> 7;

          float temperature = value / 2.0f;
          if (temperature is <= 125 and >= -55 && !peciTemperature[i]) {
            Temperatures[i] = temperature;
          } else {
            Temperatures[i] = null;
          }
        }

        ulong bits = 0;
        foreach (byte t in FAN_BIT_REG)
          bits = (bits << 8) | ReadByte(0, t);

        ulong newBits = bits;
        for (int i = 0; i < Fans.Length; i++) {
          int count = ReadByte(FAN_TACHO_BANK[i], FAN_TACHO_REG[i]);

          // assemble fan divisor
          int divisorBits = (int)(
            (((bits >> FAN_DIV_BIT2[i]) & 1) << 2) |
            (((bits >> FAN_DIV_BIT1[i]) & 1) << 1) |
            ((bits >> FAN_DIV_BIT0[i]) & 1));

          int divisor = 1 << divisorBits;

          // A count of zero is no measurement; dividing by it gave an
          // infinite speed.
          if (count == 0)
            Fans[i] = null;
          else
            Fans[i] = count < 0xff ? 1.35e6f / (count * divisor) : 0;

          switch (count) {
            // update fan divisor
            case > 192 when divisorBits < 7:
              divisorBits++;
              break;
            case < 96 when divisorBits > 0:
              divisorBits--;
              break;
          }

          newBits = SetBit(newBits, FAN_DIV_BIT2[i], (divisorBits >> 2) & 1);
          newBits = SetBit(newBits, FAN_DIV_BIT1[i], (divisorBits >> 1) & 1);
          newBits = SetBit(newBits, FAN_DIV_BIT0[i], divisorBits & 1);
        }

        // Write the new fan divisors. Without this the divisor never
        // followed the fan: a slow fan stayed at the counter's limit and
        // read 0 RPM for good.
        for (int i = FAN_BIT_REG.Length - 1; i >= 0; i--) {
          byte oldByte = (byte)(bits & 0xFF);
          byte newByte = (byte)(newBits & 0xFF);
          bits >>= 8;
          newBits >>= 8;
          if (oldByte != newByte)
            WriteByte(0, FAN_BIT_REG[i], newByte);
        }

        for (int i = 0; i < Controls.Length; i++) {
          byte value = ReadByte(0, fanPwmRegister[i]);
          Controls[i] = (float)Math.Round(value * 100.0f / 0xFF);
        }
      } finally {
        io.ReleaseIsaBusMutex();
      }
    }

    /// <inheritdoc />

    public string GetReport() {
      StringBuilder r = new();

      r.AppendLine("LPC " + GetType().Name);
      r.AppendLine();
      r.Append("Chip Id: 0x");
      r.AppendLine(Chip.ToString("X"));
      r.Append("Chip Revision: 0x");
      r.AppendLine(revision.ToString("X", CultureInfo.InvariantCulture));
      r.Append("Base Address: 0x");
      r.AppendLine(address.ToString("X4", CultureInfo.InvariantCulture));
      r.AppendLine();

      if (!io.WaitIsaBusMutex(100))
        return r.ToString();

      // In a finally: a failed port access must not leave the bus lock held,
      // which would shut every other monitoring program out for good.
      try {
        r.AppendLine("Hardware Monitor Registers");
        r.AppendLine();
        r.AppendLine("      00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F");
        r.AppendLine();
        for (int i = 0; i <= 0x7; i++) {
          r.Append(" ");
          r.Append((i << 4).ToString("X2", CultureInfo.InvariantCulture));
          r.Append("  ");
          for (int j = 0; j <= 0xF; j++) {
            r.Append(" ");
            r.Append(ReadByte(0, (byte)((i << 4) | j)).ToString("X2", CultureInfo.InvariantCulture));
          }

          r.AppendLine();
        }

        for (int k = 1; k <= 15; k++) {
          r.AppendLine("Bank " + k);
          for (int i = 0x5; i < 0x6; i++) {
            r.Append(" ");
            r.Append((i << 4).ToString("X2", CultureInfo.InvariantCulture));
            r.Append("  ");
            for (int j = 0; j <= 0xF; j++) {
              r.Append(" ");
              r.Append(ReadByte((byte)k, (byte)((i << 4) | j)).ToString("X2", CultureInfo.InvariantCulture));
            }

            r.AppendLine();
          }
        }

        r.AppendLine();
      } finally {
        io.ReleaseIsaBusMutex();
      }
      return r.ToString();
    }

    private byte ReadByte(byte bank, byte register) {
      io.WriteIoPort((ushort)(address + ADDRESS_REGISTER_OFFSET), BANK_SELECT_REGISTER);
      io.WriteIoPort((ushort)(address + DATA_REGISTER_OFFSET), bank);
      io.WriteIoPort((ushort)(address + ADDRESS_REGISTER_OFFSET), register);
      return io.ReadIoPort((ushort)(address + DATA_REGISTER_OFFSET));
    }

    private void WriteByte(byte bank, byte register, byte value) {
      io.WriteIoPort((ushort)(address + ADDRESS_REGISTER_OFFSET), BANK_SELECT_REGISTER);
      io.WriteIoPort((ushort)(address + DATA_REGISTER_OFFSET), bank);
      io.WriteIoPort((ushort)(address + ADDRESS_REGISTER_OFFSET), register);
      io.WriteIoPort((ushort)(address + DATA_REGISTER_OFFSET), value);
    }

    private bool IsWinbondVendor() {
      ushort vendorId = (ushort)((ReadByte(HIGH_BYTE, VENDOR_ID_REGISTER) << 8) | ReadByte(0, VENDOR_ID_REGISTER));
      return vendorId == WINBOND_VENDOR_ID;
    }

    private static ulong SetBit(ulong target, int bit, int value) {
      if ((value & 1) != value)
        throw new ArgumentException("Value must be one bit only.");

      if (bit is < 0 or > 63)
        throw new ArgumentException("Bit out of range.");

      ulong mask = (ulong)1 << bit;
      return value > 0 ? target | mask : target & ~mask;
    }
    // ReSharper disable InconsistentNaming

    private const byte ADDRESS_REGISTER_OFFSET = 0x05;
    private const byte BANK_SELECT_REGISTER = 0x4E;
    private const byte DATA_REGISTER_OFFSET = 0x06;
    private const byte HIGH_BYTE = 0x80;
    private const byte TEMPERATURE_SOURCE_SELECT_REG = 0x49;
    private const byte VENDOR_ID_REGISTER = 0x4F;
    private const byte VOLTAGE_VBAT_REG = 0x51;

    private const ushort WINBOND_VENDOR_ID = 0x5CA3;

    private readonly byte[] FAN_BIT_REG = { 0x47, 0x4B, 0x4C, 0x59, 0x5D };
    private readonly byte[] FAN_DIV_BIT0 = { 36, 38, 30, 8, 10 };
    private readonly byte[] FAN_DIV_BIT1 = { 37, 39, 31, 9, 11 };
    private readonly byte[] FAN_DIV_BIT2 = { 5, 6, 7, 23, 15 };
    private readonly byte[] FAN_TACHO_BANK = { 0, 0, 0, 0, 5 };
    private readonly byte[] FAN_TACHO_REG = { 0x28, 0x29, 0x2A, 0x3F, 0x53 };
    private readonly byte[] TEMPERATURE_BANK = { 1, 2, 0 };
    private readonly byte[] TEMPERATURE_REG = { 0x50, 0x50, 0x27 };

    // ReSharper restore InconsistentNaming
  }
}
