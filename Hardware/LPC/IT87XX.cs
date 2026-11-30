/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  The chip list, channel counts, voltage gains, extended PWM registers, the
  alternate sixth tachometer of the IT8625E/IT8665E, the bank 0 selection of
  the IT8655E/IT8665E and the Gigabyte controller handling are adapted from
  LibreHardwareMonitor (MPL-2.0),
  LibreHardwareMonitorLib/Hardware/Motherboard/Lpc/IT87XX.cs. The IT8689E PWM
  6 enable bit and the bank select field were cross-checked against the
  register documentation in the Linux it87 driver
  (github.com/frankcrawford/it87); no code was taken from it.

*/

using System.Globalization;
using System.Text;
using System;

namespace OpenHardwareMonitor.Hardware.LPC {
  internal class IT87XX : ISuperIO, ISuperIODefaults, IDisposable {

    private const int MAX_FAN_HEADERS = 6;

    private readonly IPortAccess port;

    private readonly ushort address;
    private readonly Chip chip;
    private readonly byte version;

    private readonly ushort gpioAddress;
    private readonly int gpioCount;

    private readonly ushort addressReg;
    private readonly ushort dataReg;

    private readonly float?[] voltages = new float?[0];
    private readonly float?[] temperatures = new float?[0];
    private readonly float?[] fans = new float?[0];
    private readonly float?[] controls = new float?[0];

    // Channels the firmware left disabled. They are never read (fans) or
    // written (controls).
    private readonly bool[] fansDisabled = new bool[0];
    private readonly bool[] controlsDisabled = new bool[0];

    private readonly float voltageGain;
    private readonly bool has16bitFanCounter;

    // 8-bit PWM duty lives in FAN_PWM_CTRL_EXT_REG instead of the 7-bit
    // field of FAN_PWM_CTRL_REG.
    private readonly bool hasExtReg;

    // The sixth tachometer of the IT8625E and IT8665E is at 0x93/0x94.
    private readonly bool hasAlt6thFanReg;

    // Registers 0x10-0xAF are banked; bits 5-6 of BANK_REGISTER select the
    // bank. Only bank 0 holds the monitoring and fan control registers.
    // The IT8689E is checked without being changed; the IT8655E and IT8665E
    // are switched back to bank 0 before every read, as their readings are
    // otherwise wrong after resume.
    private readonly bool hasBankSelect;
    private readonly bool requiresBankSelect;

    private IGigabyteController gigabyteController;

    // Consts
    private static readonly byte[] ITE_VENDOR_IDS = { 0x90, 0x7F };

    // Environment Controller
    private const byte ADDRESS_REGISTER_OFFSET = 0x05;
    private const byte DATA_REGISTER_OFFSET = 0x06;

    // Environment Controller Registers
    private const byte CONFIGURATION_REGISTER = 0x00;
    private const byte BANK_REGISTER = 0x06;
    private const byte BANK_SELECT_MASK = 0x60;
    private const byte TEMPERATURE_BASE_REG = 0x29;
    private const byte VENDOR_ID_REGISTER = 0x58;
    private const byte FAN_TACHOMETER_DIVISOR_REGISTER = 0x0B;
    private const byte FAN_TACHOMETER_16BIT_REGISTER = 0x0C;
    private const byte FAN_TACHOMETER_16BIT_REGISTER_ALT = 0x0B;
    // VIN0-VIN8 are contiguous; VIN9 (AVCC3) sits after the temperatures,
    // VIN10-12 share registers with temperatures 4-6 (Linux it87 order).
    private static readonly byte[] VOLTAGE_REG = { 0x20, 0x21, 0x22, 0x23,
      0x24, 0x25, 0x26, 0x27, 0x28, 0x2f, 0x2c, 0x2d, 0x2e };
    private static readonly byte[] FAN_TACHOMETER_REG =
      { 0x0d, 0x0e, 0x0f, 0x80, 0x82, 0x4c };
    private static readonly byte[] FAN_TACHOMETER_EXT_REG =
      { 0x18, 0x19, 0x1a, 0x81, 0x83, 0x4d };
    private static readonly byte[] FAN_TACHOMETER_REG_ALT =
      { 0x0d, 0x0e, 0x0f, 0x80, 0x82, 0x93 };
    private static readonly byte[] FAN_TACHOMETER_EXT_REG_ALT =
      { 0x18, 0x19, 0x1a, 0x81, 0x83, 0x94 };
    private const byte FAN_MAIN_CTRL_REG = 0x13;
    private readonly byte[] FAN_PWM_CTRL_REG;
    private static readonly byte[] FAN_PWM_CTRL_EXT_REG =
      { 0x63, 0x6b, 0x73, 0x7b, 0xa3, 0xab };

    private bool[] restoreDefaultFanPwmControlRequired =
      new bool[MAX_FAN_HEADERS];
    private bool[] initialFanOutputModeEnabled = new bool[3];
    private byte[] initialFanPwmControl = new byte[MAX_FAN_HEADERS];
    private byte[] initialFanPwmControlExt = new byte[MAX_FAN_HEADERS];

    private byte ReadByte(byte register, out bool valid) {
      port.WriteIoPort(addressReg, register);
      byte value = port.ReadIoPort(dataReg);
      // The IT8688E does not return the written index when the address
      // register is read back, so the check is skipped for it. The IT8689E
      // does echo the index (verified on a Gigabyte B760M GAMING PLUS WIFI
      // DDR4: 0x20, 0x29 and 0x58 read back unchanged) and keeps the check.
      if (this.chip == Chip.IT8688E)
        valid = true;
      else
        valid = register == port.ReadIoPort(addressReg);
      return value;
    }

    private bool WriteByte(byte register, byte value) {
      port.WriteIoPort(addressReg, register);
      port.WriteIoPort(dataReg, value);
      return register == port.ReadIoPort(addressReg);
    }

    // Checks (without changing it) that bank 0 is mapped. Another program
    // may have left a different bank selected; reads would then return
    // unrelated registers and writes would corrupt them.
    private bool IsDefaultBankSelected() {
      if (!hasBankSelect)
        return true;

      byte value = ReadByte(BANK_REGISTER, out bool valid);
      return valid && (value & BANK_SELECT_MASK) == 0;
    }

    // Maps bank 0 on chips that need it before every access.
    private void SelectDefaultBank() {
      if (!requiresBankSelect)
        return;

      byte value = ReadByte(BANK_REGISTER, out bool valid);
      if (valid && (value & BANK_SELECT_MASK) != 0)
        WriteByte(BANK_REGISTER, (byte)(value & ~BANK_SELECT_MASK));
    }

    public byte? ReadGPIO(int index) {
      if (index >= gpioCount)
        return null;

      return port.ReadIoPort((ushort)(gpioAddress + index));
    }

    public void WriteGPIO(int index, byte value) {
      if (index >= gpioCount)
        return;

      port.WriteIoPort((ushort)(gpioAddress + index), value);
    }

    private void SaveDefaultFanPwmControl(int index) {
      if (!restoreDefaultFanPwmControlRequired[index]) {
        initialFanPwmControl[index] = ReadByte(FAN_PWM_CTRL_REG[index], out _);

        if (index < 3) {
          initialFanOutputModeEnabled[index] =
            (ReadByte(FAN_MAIN_CTRL_REG, out _) & (1 << index)) > 0;
        }

        if (hasExtReg) {
          initialFanPwmControlExt[index] =
            ReadByte(FAN_PWM_CTRL_EXT_REG[index], out _);
        }
        restoreDefaultFanPwmControlRequired[index] = true;
      }
    }

    private void RestoreDefaultFanPwmControl(int index) {
      if (restoreDefaultFanPwmControlRequired[index]) {
        // IT8689E: put the saved duty (the automatic mode start value) back
        // before handing the channel back to the firmware.
        if (chip == Chip.IT8689E)
          WriteByte(FAN_PWM_CTRL_EXT_REG[index], initialFanPwmControlExt[index]);

        WriteByte(FAN_PWM_CTRL_REG[index], initialFanPwmControl[index]);

        if (index < 3) {
          var value = ReadByte(FAN_MAIN_CTRL_REG, out _);

          if ((value & (1 << index)) > 0 != initialFanOutputModeEnabled[index]) {
            WriteByte(FAN_MAIN_CTRL_REG, (byte)(value ^ (1 << index)));
          }
        }

        if (hasExtReg && chip != Chip.IT8689E) {
          WriteByte(FAN_PWM_CTRL_EXT_REG[index], initialFanPwmControlExt[index]);
        }
        restoreDefaultFanPwmControlRequired[index] = false;

        // Hand the fans back to the Gigabyte controller once none is under
        // software control any more.
        if (gigabyteController != null &&
          Array.TrueForAll(restoreDefaultFanPwmControlRequired, r => !r)) {
          gigabyteController.Restore();
          // A state loaded from another process: this process never saw the
          // controller enabled, so Restore alone would leave it off.
          if (loadedGigabyteEnabled == true)
            gigabyteController.Enable(true);
          loadedGigabyteEnabled = null;
        }
      }
    }

    // ---- ISuperIODefaults -------------------------------------------------
    // State: FAN_PWM_CTRL, output mode enabled (0/1), FAN_PWM_CTRL_EXT, and
    // the Gigabyte controller's first state (0 off, 1 on, 2 unknown).

    private bool? loadedGigabyteEnabled;

    public byte[] GetSavedDefault(int index) {
      if (index < 0 || index >= restoreDefaultFanPwmControlRequired.Length ||
        !restoreDefaultFanPwmControlRequired[index])
        return null;
      bool? gigabyte = (gigabyteController as IGigabyteInitialState)?.InitialEnabled;
      return new byte[] {
        initialFanPwmControl[index],
        (byte)(index < 3 && initialFanOutputModeEnabled[index] ? 1 : 0),
        initialFanPwmControlExt[index],
        (byte)(gigabyte == null ? 2 : gigabyte.Value ? 1 : 0)
      };
    }

    public bool IsSafeDefault(int index, byte[] state) {
      if (state == null || state.Length != 4 || index < 0 || index >= controls.Length)
        return false;
      // Bit 7 set: automatic (SmartGuardian) mode.
      if ((state[0] & 0x80) != 0)
        return true;
      int duty = hasExtReg ? state[2] : (state[0] & 0x7F) << 1;
      return duty >= 0x80;
    }

    public bool LoadSavedDefault(int index, byte[] state) {
      if (!IsSafeDefault(index, state))
        return false;
      initialFanPwmControl[index] = state[0];
      if (index < 3)
        initialFanOutputModeEnabled[index] = state[1] != 0;
      initialFanPwmControlExt[index] = state[2];
      if (state[3] < 2)
        loadedGigabyteEnabled = state[3] == 1;
      restoreDefaultFanPwmControlRequired[index] = true;
      return true;
    }

    public void ForgetSavedDefault(int index) {
      if (index >= 0 && index < restoreDefaultFanPwmControlRequired.Length)
        restoreDefaultFanPwmControlRequired[index] = false;
    }

    public void SetControl(int index, byte? value) {
      if (index < 0 || index >= controls.Length)
        throw new ArgumentOutOfRangeException("index");

      // Never drive a PWM output the firmware has not enabled.
      if (controlsDisabled[index])
        return;

      if (!port.WaitIsaBusMutex(10))
        return;

      try {
        // Fan control registers are banked; do not write into another bank.
        SelectDefaultBank();
        if (!IsDefaultBankSelected())
          return;

        if (value.HasValue) {
          SaveDefaultFanPwmControl(index);

          // The Gigabyte controller would override the value otherwise.
          gigabyteController?.Enable(false);

          if (index < 3) {
            if (!initialFanOutputModeEnabled[index]) {
              WriteByte(FAN_MAIN_CTRL_REG,
                (byte)(ReadByte(FAN_MAIN_CTRL_REG, out _) | (1 << index)));
            }
          }

          if (chip == Chip.IT8689E) {
            // Load the duty first and only then clear the automatic mode
            // bit (bit 7), keeping the other bits as the firmware set them,
            // so the fan never runs at the automatic start value in between.
            // Gigabyte firmware can additionally enable extra SmartFan
            // vectors in banks 2 and 3 that may override a manual duty;
            // those are not touched here.
            WriteByte(FAN_PWM_CTRL_EXT_REG[index], value.Value);
            WriteByte(FAN_PWM_CTRL_REG[index],
              (byte)(initialFanPwmControl[index] & 0x7F));
          } else if (hasExtReg) {
            WriteByte(FAN_PWM_CTRL_REG[index],
              (byte)(initialFanPwmControl[index] & 0x7F));
            WriteByte(FAN_PWM_CTRL_EXT_REG[index], value.Value);
          } else {
            WriteByte(FAN_PWM_CTRL_REG[index], (byte)(value.Value >> 1));
          }
        } else {
          RestoreDefaultFanPwmControl(index);
        }
      } finally {
        port.ReleaseIsaBusMutex();
      }
    }

    public IT87XX(Chip chip, ushort address, ushort gpioAddress, byte version)
      : this(chip, address, gpioAddress, version, Ring0PortAccess.Instance) { }

    internal IT87XX(Chip chip, ushort address, ushort gpioAddress, byte version,
      IPortAccess port, IGigabyteController gigabyteController = null)
    {
      if (port == null)
        throw new ArgumentNullException(nameof(port));

      this.port = port;
      this.address = address;
      this.chip = chip;
      this.version = version;
      this.addressReg = (ushort)(address + ADDRESS_REGISTER_OFFSET);
      this.dataReg = (ushort)(address + DATA_REGISTER_OFFSET);
      this.gpioAddress = gpioAddress;
      this.gigabyteController = gigabyteController;

      hasExtReg = HasExtendedPwmRegister(chip);
      hasAlt6thFanReg = chip == Chip.IT8665E || chip == Chip.IT8625E;
      hasBankSelect = chip == Chip.IT8689E;
      requiresBankSelect = chip == Chip.IT8655E || chip == Chip.IT8665E;

      // Check vendor id
      bool valid;
      byte vendorId = ReadByte(VENDOR_ID_REGISTER, out valid);
      if (!valid || Array.IndexOf(ITE_VENDOR_IDS, vendorId) < 0)
        return;

      // Bit 0x10 of the configuration register should always be 1
      byte configuration = ReadByte(CONFIGURATION_REGISTER, out valid);
      if ((configuration & 0x10) == 0 &&
        chip != Chip.IT8655E && chip != Chip.IT8665E)
        return;
      if (!valid)
        return;

      switch (chip) {
        case Chip.IT8665E:
        case Chip.IT8625E:
          FAN_PWM_CTRL_REG = new byte[] { 0x15, 0x16, 0x17, 0x1e, 0x1f, 0x92 };
          break;
        case Chip.IT879XE:
          FAN_PWM_CTRL_REG = new byte[] { 0x15, 0x16, 0x17 };
          break;
        default:
          FAN_PWM_CTRL_REG = new byte[] { 0x15, 0x16, 0x17, 0x7f, 0xa7, 0xaf };
          break;
      }

      GetChannelCounts(chip, out int voltageCount, out int temperatureCount,
        out int fanCount, out int controlCount);
      voltages = new float?[voltageCount];
      temperatures = new float?[temperatureCount];
      fans = new float?[fanCount];
      controls = new float?[controlCount];

      fansDisabled = new bool[fans.Length];
      controlsDisabled = new bool[controls.Length];

      voltageGain = GetVoltageGain(chip);

      // older IT8705F and IT8712F revisions do not have 16-bit fan counters
      has16bitFanCounter = (chip != Chip.IT8705F || version >= 3) &&
        (chip != Chip.IT8712F || version >= 8);

      if (has16bitFanCounter) {
        // Register 0x0C enables the optional tachometer inputs: bit 4 fan 4,
        // bit 5 fan 5, bit 2 fan 6 (the IT8665E keeps fan 6 in 0x0B bit 3).
        // Both are below 0x10 and therefore not banked. If the register
        // cannot be read, the optional channels are treated as disabled.
        byte fanModes = ReadByte(FAN_TACHOMETER_16BIT_REGISTER,
          out bool fanModesValid);

        if (fans.Length >= 5) {
          fansDisabled[3] = !fanModesValid || (fanModes & (1 << 4)) == 0;
          fansDisabled[4] = !fanModesValid || (fanModes & (1 << 5)) == 0;
        }

        if (fans.Length >= 6) {
          if (chip == Chip.IT8665E) {
            byte altModes = ReadByte(FAN_TACHOMETER_16BIT_REGISTER_ALT,
              out bool altValid);
            fansDisabled[5] = !altValid || (altModes & (1 << 3)) == 0;
          } else {
            fansDisabled[5] = !fanModesValid || (fanModes & (1 << 2)) == 0;
          }
        }
      }

      if (chip == Chip.IT8689E) {
        // Register 0x0B bit 3 enables PWM 6.
        byte fanDivisor = ReadByte(FAN_TACHOMETER_DIVISOR_REGISTER,
          out bool fanDivisorValid);
        controlsDisabled[5] = !fanDivisorValid || (fanDivisor & (1 << 3)) == 0;
      }

      // Set the number of GPIO sets
      switch (chip) {
        case Chip.IT8712F:
        case Chip.IT8716F:
        case Chip.IT8718F:
        case Chip.IT8726F:
          gpioCount = 5;
          break;
        case Chip.IT8720F:
        case Chip.IT8721F:
        case Chip.IT8772E:
          gpioCount = 8;
          break;
        default:
          gpioCount = 0;
          break;
      }
    }

    internal static bool HasExtendedPwmRegister(Chip chip) {
      switch (chip) {
        case Chip.IT8613E:
        case Chip.IT8620E:
        case Chip.IT8625E:
        case Chip.IT8628E:
        case Chip.IT8631E:
        case Chip.IT8638E:
        case Chip.IT8655E:
        case Chip.IT8665E:
        case Chip.IT8686E:
        case Chip.IT8688E:
        case Chip.IT8689E:
        case Chip.IT8696E:
        case Chip.IT8721F:
        case Chip.IT8728F:
        case Chip.IT8772E:
        case Chip.IT879XE:
        case Chip.IT87952E:
          return true;
        default:
          return false;
      }
    }

    internal static float GetVoltageGain(Chip chip) {
      switch (chip) {
        case Chip.IT8613E:
        case Chip.IT8620E:
        case Chip.IT8628E:
        case Chip.IT8631E:
        case Chip.IT8638E:
        case Chip.IT8686E:
        case Chip.IT8688E:
        case Chip.IT8689E:
        case Chip.IT8696E:
        case Chip.IT8721F:
        case Chip.IT8728F:
        case Chip.IT8771E:
        case Chip.IT8772E:
          return 0.012f;
        // The Linux driver uses 10.9 mV for the IT8792E; Gigabyte's own
        // software and comparisons on Gigabyte boards agree with 11 mV.
        case Chip.IT8625E:
        case Chip.IT879XE:
        case Chip.IT87952E:
          return 0.011f;
        case Chip.IT8655E:
        case Chip.IT8665E:
          return 0.0109f;
        default:
          return 0.016f;
      }
    }

    internal static void GetChannelCounts(Chip chip, out int voltageCount,
      out int temperatureCount, out int fanCount, out int controlCount)
    {
      switch (chip) {
        case Chip.IT8613E:
          voltageCount = 10; temperatureCount = 4; fanCount = 5;
          controlCount = 4;
          break;
        case Chip.IT8625E:
          voltageCount = 7; temperatureCount = 3; fanCount = 6;
          controlCount = 6;
          break;
        case Chip.IT8628E:
        case Chip.IT8696E:
          voltageCount = 10; temperatureCount = 6; fanCount = 6;
          controlCount = 6;
          break;
        case Chip.IT8631E:
        case Chip.IT8638E:
          voltageCount = 9; temperatureCount = 2; fanCount = 2;
          controlCount = 2;
          break;
        case Chip.IT8665E:
          voltageCount = 9; temperatureCount = 6; fanCount = 6;
          controlCount = 6;
          break;
        case Chip.IT8686E:
          voltageCount = 10; temperatureCount = 7; fanCount = 6;
          controlCount = 5;
          break;
        case Chip.IT8688E:
          voltageCount = 11; temperatureCount = 6; fanCount = 6;
          controlCount = 5;
          break;
        case Chip.IT8689E:
          // VIN0-VIN8 plus AVCC3 at 0x2F, six temperatures at 0x29-0x2E,
          // six 16-bit tachometers and six PWM outputs.
          voltageCount = 10; temperatureCount = 6; fanCount = 6;
          controlCount = 6;
          break;
        case Chip.IT8655E:
        case Chip.IT87952E:
        case Chip.IT879XE:
        case Chip.IT8705F:
          voltageCount = 9;
          temperatureCount = chip == Chip.IT8655E ? 6 : 3;
          fanCount = 3; controlCount = 3;
          break;
        case Chip.IT8620E:
          voltageCount = 9; temperatureCount = 3; fanCount = 5;
          controlCount = 5;
          break;
        default:
          voltageCount = 9; temperatureCount = 3; fanCount = 5;
          controlCount = 3;
          break;
      }
    }

    public Chip Chip { get { return chip; } }
    public float?[] Voltages { get { return voltages; } }
    public float?[] Temperatures { get { return temperatures; } }
    public float?[] Fans { get { return fans; } }
    public float?[] Controls { get { return controls; } }

    /// <summary>Whether a Gigabyte fan controller is attached.</summary>
    internal bool HasGigabyteController {
      get { return gigabyteController != null; }
    }

    private static string EnabledChannels(bool[] disabled) {
      StringBuilder s = new StringBuilder();
      for (int i = 0; i < disabled.Length; i++) {
        if (disabled[i])
          continue;
        if (s.Length > 0)
          s.Append(", ");
        s.Append((i + 1).ToString(CultureInfo.InvariantCulture));
      }
      return s.Length > 0 ? s.ToString() : "none";
    }

    public string GetReport() {
      StringBuilder r = new StringBuilder();

      r.AppendLine("LPC " + this.GetType().Name);
      r.AppendLine();
      r.Append("Chip ID: 0x"); r.AppendLine(chip.ToString("X"));
      r.Append("Chip Version: 0x"); r.AppendLine(
        version.ToString("X", CultureInfo.InvariantCulture));
      r.Append("Base Address: 0x"); r.AppendLine(
        address.ToString("X4", CultureInfo.InvariantCulture));
      r.Append("GPIO Address: 0x"); r.AppendLine(
        gpioAddress.ToString("X4", CultureInfo.InvariantCulture));
      if (has16bitFanCounter && fans.Length >= 4) {
        r.Append("Fan Tachometers Enabled: ");
        r.AppendLine(EnabledChannels(fansDisabled));
      }
      if (chip == Chip.IT8689E) {
        r.Append("PWM Outputs Enabled: ");
        r.AppendLine(EnabledChannels(controlsDisabled));
      }
      if (gigabyteController != null)
        r.AppendLine("Gigabyte Fan Controller: attached");
      r.AppendLine();

      if (!port.WaitIsaBusMutex(100))
        return r.ToString();

      try {
        SelectDefaultBank();

        r.AppendLine("Environment Controller Registers");
        r.AppendLine();
        r.AppendLine("      00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F");
        r.AppendLine();
        for (int i = 0; i <= 0xA; i++) {
          r.Append(" ");
          r.Append((i << 4).ToString("X2", CultureInfo.InvariantCulture));
          r.Append("  ");
          for (int j = 0; j <= 0xF; j++) {
            r.Append(" ");
            bool valid;
            byte value = ReadByte((byte)((i << 4) | j), out valid);
            r.Append(
              valid ? value.ToString("X2", CultureInfo.InvariantCulture) : "??");
          }
          r.AppendLine();
        }
        r.AppendLine();

        r.AppendLine("GPIO Registers");
        r.AppendLine();
        for (int i = 0; i < gpioCount; i++) {
          r.Append(" ");
          r.Append(ReadGPIO(i).Value.ToString("X2",
            CultureInfo.InvariantCulture));
        }
        r.AppendLine();
        r.AppendLine();
      } finally {
        port.ReleaseIsaBusMutex();
      }

      return r.ToString();
    }

    public void Update() {
      if (!port.WaitIsaBusMutex(10))
        return;

      try {
        SelectDefaultBank();
        if (!IsDefaultBankSelected())
          return;

        UpdateValues();
      } finally {
        port.ReleaseIsaBusMutex();
      }
    }

    private void UpdateValues() {
      for (int i = 0; i < voltages.Length; i++) {
        bool valid;

        float value = voltageGain * ReadByte(VOLTAGE_REG[i], out valid);

        if (!valid)
          continue;
        if (value > 0)
          voltages[i] = value;
        else
          voltages[i] = null;
      }

      for (int i = 0; i < temperatures.Length; i++) {
        bool valid;
        sbyte value = (sbyte)ReadByte(
          (byte)(TEMPERATURE_BASE_REG + i), out valid);
        if (!valid)
          continue;

        if (value < sbyte.MaxValue && value > 0)
          temperatures[i] = value;
        else
          temperatures[i] = null;
      }

      if (has16bitFanCounter) {
        byte[] low = hasAlt6thFanReg ? FAN_TACHOMETER_REG_ALT :
          FAN_TACHOMETER_REG;
        byte[] high = hasAlt6thFanReg ? FAN_TACHOMETER_EXT_REG_ALT :
          FAN_TACHOMETER_EXT_REG;
        for (int i = 0; i < fans.Length; i++) {
          if (fansDisabled[i])
            continue;

          bool valid;
          int value = ReadByte(low[i], out valid);
          if (!valid)
            continue;
          value |= ReadByte(high[i], out valid) << 8;
          if (!valid)
            continue;

          if (value > 0x3f) {
            fans[i] = (value < 0xffff) ? 1.35e6f / (value * 2) : 0;
          } else {
            fans[i] = null;
          }
        }
      } else {
        for (int i = 0; i < fans.Length; i++) {
          bool valid;
          int value = ReadByte(FAN_TACHOMETER_REG[i], out valid);
          if (!valid)
            continue;

          int divisor = 2;
          if (i < 2) {
            int divisors = ReadByte(FAN_TACHOMETER_DIVISOR_REGISTER, out valid);
            if (!valid)
              continue;
            divisor = 1 << ((divisors >> (3 * i)) & 0x7);
          }

          if (value > 0) {
            fans[i] = (value < 0xff) ? 1.35e6f / (value * divisor) : 0;
          } else {
            fans[i] = null;
          }
        }
      }

      for (int i = 0; i < controls.Length; i++) {
        if (controlsDisabled[i])
          continue;

        bool valid;
        byte value = ReadByte(FAN_PWM_CTRL_REG[i], out valid);
        if (!valid)
          continue;

        if ((value & 0x80) > 0) {
           // automatic operation (value can't be read)
           controls[i] = null;
        } else {
          // software operation
          if (hasExtReg) {
            value = ReadByte(FAN_PWM_CTRL_EXT_REG[i], out valid);
            if (valid)
              controls[i] = (float)Math.Round(value * 100.0f / 0xFF);
          } else {
            controls[i] = (float)Math.Round((value & 0x7F) * 100.0f / 0x7F);
          }
        }
      }
    }

    /// <summary>
    /// Restores the Gigabyte controller to the state it was found in.
    /// </summary>
    public void Dispose() {
      IGigabyteController controller = gigabyteController;
      gigabyteController = null;
      if (controller == null)
        return;
      // The ECIO route talks to the chip through ports 0x3F0/0x3F4; hold
      // the ISA bus like every other access to it.
      bool locked = port.WaitIsaBusMutex(100);
      try {
        controller.Dispose();
      } finally {
        if (locked)
          port.ReleaseIsaBusMutex();
      }
    }
  }
}
