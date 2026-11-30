/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

namespace OpenHardwareMonitor.Hardware.LPC {

  /// <summary>
  /// The register state a Super I/O chip had before software control took a
  /// fan channel, so another process (the fan watchdog) or a later session
  /// can hand the channel back after this one died.
  ///
  /// A chip saves that state the first time <see cref="ISuperIO.SetControl"/>
  /// sets a value, and restores it on <c>SetControl(index, null)</c>. That only
  /// works inside the process that saved it; a fresh process has nothing saved
  /// and its <c>SetControl(index, null)</c> does nothing. This interface moves
  /// the saved state across processes.
  /// </summary>
  internal interface ISuperIODefaults {

    /// <summary>The saved state of channel <paramref name="index"/>, or null when this process has not taken it.</summary>
    byte[]? GetSavedDefault(int index);

    /// <summary>
    /// True when <paramref name="state"/> hands the channel to the chip's own
    /// automatic control, or holds it at half speed or more. Only such a state
    /// is ever loaded: the file it comes from is writable by the user.
    /// </summary>
    bool IsSafeDefault(int index, byte[] state);

    /// <summary>
    /// Makes <paramref name="state"/> the saved state of the channel, so the
    /// next <c>SetControl(index, null)</c> writes it. Replaces a state this
    /// process saved itself (which may be the manual duty a crashed session
    /// left behind). False when the state is not accepted.
    /// </summary>
    bool LoadSavedDefault(int index, byte[] state);

    /// <summary>Drops the saved state without writing anything, so closing the hardware leaves the channel as it is.</summary>
    void ForgetSavedDefault(int index);
  }
}
