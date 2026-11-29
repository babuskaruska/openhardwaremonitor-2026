/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

namespace OpenHardwareMonitor.Hardware.LPC {

  internal class LPCPort {
    private readonly ushort registerPort;
    private readonly ushort valuePort;
    private readonly IPortAccess io;

    public LPCPort(ushort registerPort, ushort valuePort)
      : this(registerPort, valuePort, Ring0PortAccess.Instance) { }

    public LPCPort(ushort registerPort, ushort valuePort, IPortAccess io) {
      this.registerPort = registerPort;
      this.valuePort = valuePort;
      this.io = io ?? Ring0PortAccess.Instance;
    }

    public ushort RegisterPort {
      get {
        return registerPort;
      }
    }

    public ushort ValuePort {
      get {
        return valuePort;
      }
    }

    /// <summary>The port access this configuration port pair uses.</summary>
    public IPortAccess IO {
      get { return io; }
    }

    private const byte DEVCIE_SELECT_REGISTER = 0x07;
    private const byte CONFIGURATION_CONTROL_REGISTER = 0x02;

    public byte ReadIoPort(ushort port) {
      return io.ReadIoPort(port);
    }

    public void WriteIoPort(ushort port, byte value) {
      io.WriteIoPort(port, value);
    }

    public byte ReadByte(byte register) {
      io.WriteIoPort(registerPort, register);
      return io.ReadIoPort(valuePort);
    }

    public void WriteByte(byte register, byte value) {
      io.WriteIoPort(registerPort, register);
      io.WriteIoPort(valuePort, value);
    }

    public ushort ReadWord(byte register) {
      return (ushort)((ReadByte(register) << 8) |
        ReadByte((byte)(register + 1)));
    }

    /// <summary>
    /// Reads a word without entering configuration mode first. 0xFFFF means
    /// nothing answered, i.e. the chip is not in configuration mode.
    /// </summary>
    public bool TryReadWord(byte register, out ushort value) {
      value = ReadWord(register);
      return value != 0xFFFF;
    }

    public void Select(byte logicalDeviceNumber) {
      io.WriteIoPort(registerPort, DEVCIE_SELECT_REGISTER);
      io.WriteIoPort(valuePort, logicalDeviceNumber);
    }

    /// <summary>
    /// Lets a restricted backend (PawnIO) discover the chip's address ranges.
    /// The chip must be in configuration mode.
    /// </summary>
    public bool PrepareAccess() {
      return io.PrepareSuperIoAccess(registerPort);
    }

    public void WinbondNuvotonFintekEnter() {
      io.WriteIoPort(registerPort, 0x87);
      io.WriteIoPort(registerPort, 0x87);
    }

    public void WinbondNuvotonFintekExit() {
      io.WriteIoPort(registerPort, 0xAA);
    }

    private const byte NUVOTON_HARDWARE_MONITOR_IO_SPACE_LOCK = 0x28;

    public void NuvotonDisableIOSpaceLock() {
      byte options = ReadByte(NUVOTON_HARDWARE_MONITOR_IO_SPACE_LOCK);

      // if the i/o space lock is enabled
      if ((options & 0x10) > 0) {

        // disable the i/o space lock
        WriteByte(NUVOTON_HARDWARE_MONITOR_IO_SPACE_LOCK,
          (byte)(options & ~0x10));
      }
    }

    public void IT87Enter() {
      io.WriteIoPort(registerPort, 0x87);
      io.WriteIoPort(registerPort, 0x01);
      io.WriteIoPort(registerPort, 0x55);

      if (registerPort == 0x4E) {
        io.WriteIoPort(registerPort, 0xAA);
      } else {
        io.WriteIoPort(registerPort, 0x55);
      }
    }

    public void IT87Exit() {
      // do not exit config mode for secondary super IO
      if (registerPort != 0x4E) {
        io.WriteIoPort(registerPort, CONFIGURATION_CONTROL_REGISTER);
        io.WriteIoPort(valuePort, 0x02);
      }
    }

    public void SMSCEnter() {
      io.WriteIoPort(registerPort, 0x55);
    }

    public void SMSCExit() {
      io.WriteIoPort(registerPort, 0xAA);
    }
  }

}
