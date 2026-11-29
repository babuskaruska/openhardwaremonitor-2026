/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  Adapted from LibreHardwareMonitor (MPL-2.0):
  LibreHardwareMonitorLib/Hardware/Motherboard/Lpc/EcioPortGigabyteController.cs
  and IT879xEcioPort.cs.

*/

using System.Diagnostics;
using System.Threading;

namespace OpenHardwareMonitor.Hardware.LPC {

  /// <summary>
  /// The ECIO mailbox of an ITE IT879xE (ports 0x3F4 status/command and
  /// 0x3F0 data), which reaches the chip's internal RAM.
  /// </summary>
  internal sealed class IT879xEcioPort {
    internal const ushort RegisterPort = 0x3F4;
    internal const ushort ValuePort = 0x3F0;
    private const byte ReadCommand = 0xB0;
    private const byte WriteCommand = 0xB1;

    /// <summary>Timeout of each handshake step.</summary>
    internal static long WaitTimeoutMilliseconds = 1000;

    private readonly IPortAccess io;

    public IT879xEcioPort(IPortAccess io) {
      this.io = io;
    }

    public bool Read(ushort offset, out byte value) {
      value = 0;
      return Init(ReadCommand, offset) && ReadFromValue(out value);
    }

    public bool Write(ushort offset, byte value) {
      return Init(WriteCommand, offset) && WriteToValue(value);
    }

    private bool Init(byte command, ushort offset) {
      return WriteToRegister(command) &&
        WriteToValue((byte)(offset >> 8)) &&
        WriteToValue((byte)offset);
    }

    private bool WriteToRegister(byte value) {
      if (!WaitInputBufferEmpty())
        return false;
      io.WriteIoPort(RegisterPort, value);
      return true;
    }

    private bool WriteToValue(byte value) {
      if (!WaitInputBufferEmpty())
        return false;
      io.WriteIoPort(ValuePort, value);
      return true;
    }

    private bool ReadFromValue(out byte value) {
      value = 0;
      if (!WaitOutputBufferFull())
        return false;
      value = io.ReadIoPort(ValuePort);
      return true;
    }

    private bool WaitInputBufferEmpty() {
      Stopwatch stopwatch = Stopwatch.StartNew();
      while ((io.ReadIoPort(RegisterPort) & 2) != 0) {
        if (stopwatch.ElapsedMilliseconds > WaitTimeoutMilliseconds)
          return false;
      }
      return true;
    }

    private bool WaitOutputBufferFull() {
      Stopwatch stopwatch = Stopwatch.StartNew();
      while ((io.ReadIoPort(RegisterPort) & 1) == 0) {
        if (stopwatch.ElapsedMilliseconds > WaitTimeoutMilliseconds)
          return false;
      }
      return true;
    }
  }

  /// <summary>
  /// The Gigabyte controller reached through the IT879xE ECIO mailbox (AMD
  /// boards).
  /// </summary>
  internal sealed class EcioPortGigabyteController : IGigabyteController {
    private const ushort ControllerVersionOffset = 0x00;
    private const ushort ControllerEnableRegister = 0x47;
    private const ushort ControllerFanControlArea = 0x900;

    private readonly IT879xEcioPort port;
    private bool? initialState;
    private bool? current;

    private EcioPortGigabyteController(IT879xEcioPort port) {
      this.port = port;
    }

    public static EcioPortGigabyteController TryCreate(LPCPort lpcPort) {
      IT879xEcioPort port = new IT879xEcioPort(lpcPort.IO);

      // Only controller version 1 is known.
      if (!port.Read(ControllerFanControlArea + ControllerVersionOffset,
        out byte majorVersion) || majorVersion != 1)
        return null;

      return new EcioPortGigabyteController(port);
    }

    public bool Enable(bool enabled) {
      const ushort offset = ControllerFanControlArea + ControllerEnableRegister;

      if (!current.HasValue) {
        if (!port.Read(offset, out byte value))
          return false;
        current = value != 0;
        initialState ??= current;
      }

      if (current != enabled) {
        if (!port.Write(offset, enabled ? (byte)1 : (byte)0))
          return false;

        if (IsaBridgeGigabyteController.SettleMilliseconds > 0)
          Thread.Sleep(IsaBridgeGigabyteController.SettleMilliseconds);
        current = enabled;
      }
      return true;
    }

    public void Restore() {
      if (initialState.HasValue)
        Enable(initialState.Value);
    }

    public void Dispose() {
      Restore();
    }
  }
}
