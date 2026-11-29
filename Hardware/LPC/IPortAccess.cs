/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

namespace OpenHardwareMonitor.Hardware.LPC {

  /// <summary>
  /// Port access used by the Super I/O code. Production code goes through
  /// <see cref="Ring0"/>; unit tests substitute an emulated chip.
  /// </summary>
  internal interface IPortAccess {
    byte ReadIoPort(ushort port);
    void WriteIoPort(ushort port, byte value);
    bool WaitIsaBusMutex(int millisecondsTimeout);
    void ReleaseIsaBusMutex();

    /// <summary>
    /// See <see cref="Ring0.PrepareSuperIoAccess"/>. Emulations that do not
    /// restrict port access need not implement it.
    /// </summary>
    bool PrepareSuperIoAccess(ushort registerPort) {
      return false;
    }
  }

  /// <summary>The production <see cref="IPortAccess"/>.</summary>
  internal sealed class Ring0PortAccess : IPortAccess {
    public static readonly Ring0PortAccess Instance = new Ring0PortAccess();

    private Ring0PortAccess() { }

    public byte ReadIoPort(ushort port) {
      return Ring0.ReadIoPort(port);
    }

    public void WriteIoPort(ushort port, byte value) {
      Ring0.WriteIoPort(port, value);
    }

    public bool WaitIsaBusMutex(int millisecondsTimeout) {
      return Ring0.WaitIsaBusMutex(millisecondsTimeout);
    }

    public void ReleaseIsaBusMutex() {
      Ring0.ReleaseIsaBusMutex();
    }

    public bool PrepareSuperIoAccess(ushort registerPort) {
      return Ring0.PrepareSuperIoAccess(registerPort);
    }
  }
}
