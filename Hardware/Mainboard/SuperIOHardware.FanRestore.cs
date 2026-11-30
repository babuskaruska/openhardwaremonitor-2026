/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using OpenHardwareMonitor.Hardware.FanSafety;
using OpenHardwareMonitor.Hardware.LPC;

namespace OpenHardwareMonitor.Hardware.Mainboard {

  /// <summary>
  /// Hands a Super I/O fan channel back from a process that did not take it
  /// (see <see cref="IFanRestorable"/> and <see cref="ISuperIODefaults"/>).
  /// </summary>
  internal sealed partial class SuperIOHardware : IFanRestorable {

    /// <summary>How long a hand back waits for another program's Super I/O access to finish.</summary>
    internal const int RestoreMutexMilliseconds = 2000;

    FanRestoreRecord? IFanRestorable.CaptureRestore(ISensor controlSensor) {
      int index = controlSensor.Index;
      byte[]? state = (superIO as ISuperIODefaults)?.GetSavedDefault(index);
      return new FanRestoreRecord(controlSensor.Identifier.ToString(), FanRestoreKind.SuperIO,
        superIO.Chip.ToString(), state);
    }

    FanRestoreResult IFanRestorable.Restore(ISensor controlSensor, FanRestoreRecord record, bool handBack) {
      if (record.Kind != FanRestoreKind.SuperIO || record.Chip != superIO.Chip.ToString())
        return FanRestoreResult.Mismatch;
      int index = controlSensor.Index;
      if (index < 0 || index >= superIO.Controls.Length)
        return FanRestoreResult.Mismatch;
      ISuperIODefaults? defaults = superIO as ISuperIODefaults;

      // SetControl waits only 10 ms for the bus; a hand back waits longer so
      // another monitoring program reading the chip does not make it fail.
      if (!Ring0.WaitIsaBusMutex(RestoreMutexMilliseconds))
        return FanRestoreResult.Failed;
      // A manual duty still waiting for the bus must not be written after
      // the fan has been handed back.
      lock (pendingControls)
        pendingControls.Remove(index);
      try {
        if (defaults != null && record.State.Length > 0 &&
          defaults.LoadSavedDefault(index, record.State)) {
          if (!handBack)
            return FanRestoreResult.StateLoaded;
          superIO.SetControl(index, null);
          return FanRestoreResult.Restored;
        }
        if (!handBack)
          return FanRestoreResult.Unsupported;
        // The automatic state is not known (or not safe to write): full
        // speed, and forget what SetControl saved - that is the manual duty
        // the dead session left - so closing the hardware keeps full speed.
        if (defaults == null)
          return FanRestoreResult.Unsupported;
        superIO.SetControl(index, 255);
        defaults.ForgetSavedDefault(index);
        return FanRestoreResult.FullSpeed;
      } finally {
        Ring0.ReleaseIsaBusMutex();
      }
    }
  }
}
