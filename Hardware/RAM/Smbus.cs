/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using OpenHardwareMonitor.Hardware.LowLevel;

namespace OpenHardwareMonitor.Hardware.RAM {

  /// <summary>
  /// Read-only access to an SMBus host controller.
  ///
  /// There are deliberately no write operations. Memory module SPD
  /// EEPROMs can be reprogrammed over this bus, and a stray write to the
  /// wrong address can leave a module unusable, so the memory code is built
  /// to need reads only: it never switches SPD pages (see
  /// <see cref="SpdDetector"/>).
  /// </summary>
  internal interface ISmbus : IDisposable {

    /// <summary>The PawnIO module serving the bus, for reports.</summary>
    string Name { get; }

    /// <summary>SMBus "read byte data": one byte from register <paramref name="command"/>.</summary>
    bool ReadByteData(byte address, byte command, out byte value);

    /// <summary>SMBus "read word data": the first byte on the bus is the low byte.</summary>
    bool ReadWordData(byte address, byte command, out ushort value);

    /// <summary>SMBus "receive byte": a read transaction without a register.</summary>
    bool ReceiveByte(byte address, out byte value);
  }

  /// <summary>
  /// An SMBus host behind one of the PawnIO SMBus modules (SmbusI801,
  /// SmbusPIIX4, SmbusNCT6793), all of which share <c>ioctl_smbus_xfer</c>:
  /// input [address, read/write, command, protocol, data…], output [result…].
  /// Every transfer holds the system-wide SMBus mutex that other monitoring
  /// and RGB tools use, as the modules require.
  /// </summary>
  internal sealed class PawnIoSmbus : ISmbus {

    private const ulong Read = 1;
    private const ulong ProtocolByte = 1;
    private const ulong ProtocolByteData = 2;
    private const ulong ProtocolWordData = 3;

    private readonly IPawnIoModule module;
    private readonly bool holdIsaBus;
    private readonly object sync = new object();

    /// <param name="holdIsaBus">Also hold the ISA bus mutex, for the Nuvoton
    /// module, which reaches the Super I/O chip the motherboard sensors
    /// use.</param>
    public PawnIoSmbus(IPawnIoModule module, string name, bool holdIsaBus = false) {
      this.module = module ?? throw new ArgumentNullException(nameof(module));
      Name = name;
      this.holdIsaBus = holdIsaBus;
    }

    public string Name { get; }

    /// <summary>
    /// The module's identity line (controller and I/O base), or null.
    /// </summary>
    public string? GetIdentity() {
      ulong[] output = new ulong[3];
      if (!module.Execute("ioctl_identity", Array.Empty<ulong>(), output, out _))
        return null;
      char[] tag = new char[8];
      int length = 0;
      for (int i = 0; i < 8; i++) {
        char c = (char)((output[0] >> (8 * i)) & 0xFF);
        if (c >= ' ' && c < 127)
          tag[length++] = c;
      }
      CultureInfo inv = CultureInfo.InvariantCulture;
      return new string(tag, 0, length) + " at 0x" + output[1].ToString("X4", inv) +
        ", PCI " + (output[2] & 0xFFFFFFFF).ToString("X8", inv);
    }

    public bool ReadByteData(byte address, byte command, out byte value) {
      bool ok = Transfer(address, command, ProtocolByteData, out ulong result);
      value = (byte)result;
      return ok;
    }

    public bool ReadWordData(byte address, byte command, out ushort value) {
      bool ok = Transfer(address, command, ProtocolWordData, out ulong result);
      value = (ushort)result;
      return ok;
    }

    public bool ReceiveByte(byte address, out byte value) {
      bool ok = Transfer(address, 0, ProtocolByte, out ulong result);
      value = (byte)result;
      return ok;
    }

    private bool Transfer(byte address, byte command, ulong protocol, out ulong result) {
      result = 0;
      if (address > 0x7F)
        return false;
      ulong[] input = { address, Read, command, protocol };
      ulong[] output = new ulong[1];
      lock (sync) {
        if (!Ring0.WaitSmBusMutex(50))
          return false;
        bool isa = false;
        try {
          if (holdIsaBus) {
            if (!Ring0.WaitIsaBusMutex(50))
              return false;
            isa = true;
          }
          if (!module.Execute("ioctl_smbus_xfer", input, output, out _))
            return false;
          result = output[0];
          return true;
        } finally {
          if (isa)
            Ring0.ReleaseIsaBusMutex();
          Ring0.ReleaseSmBusMutex();
        }
      }
    }

    public void Dispose() {
      module.Dispose();
    }
  }
}
