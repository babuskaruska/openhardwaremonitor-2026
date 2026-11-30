/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Text;

namespace OpenHardwareMonitor.Hardware.FanSafety {

  /// <summary>What handing one fan back did.</summary>
  public enum FanRestoreResult {
    /// <summary>Back on the hardware's automatic control (or the state it had before).</summary>
    Restored,
    /// <summary>Its earlier state was not known or not safe, so it was set to full speed.</summary>
    FullSpeed,
    /// <summary>The saved state was put in place without changing the fan (it is under software control again).</summary>
    StateLoaded,
    /// <summary>The fan was not found among the opened hardware.</summary>
    NotFound,
    /// <summary>The hardware cannot be handed back from another process; it was left as it is.</summary>
    Unsupported,
    /// <summary>The record belongs to another chip than the one found; nothing was written.</summary>
    Mismatch,
    /// <summary>Writing failed.</summary>
    Failed
  }

  /// <summary>
  /// Hardware whose fan controls can be handed back by a process that did not
  /// take them: the fan watchdog after the application died, or the next
  /// session after a crash. Implemented by the Super I/O motherboard chips
  /// and the NVIDIA and AMD graphics cards.
  /// </summary>
  internal interface IFanRestorable {

    /// <summary>What another process needs to hand <paramref name="controlSensor"/> back, or null.</summary>
    FanRestoreRecord? CaptureRestore(ISensor controlSensor);

    /// <summary>
    /// Hands the fan back. With <paramref name="handBack"/> false the saved
    /// state is only put in place (so a later hand back writes the right
    /// registers) and the fan is not changed.
    /// </summary>
    FanRestoreResult Restore(ISensor controlSensor, FanRestoreRecord record, bool handBack);
  }

  /// <summary>Finds the fans of a restore list among opened hardware and hands them back.</summary>
  public static class FanRestorer {

    /// <summary>
    /// Hands back every fan in <paramref name="records"/> found in
    /// <paramref name="computer"/>. <paramref name="handBack"/> decides per
    /// fan whether to change it or only load its saved state; null means
    /// always change it. Never throws.
    /// </summary>
    public static IReadOnlyList<(FanRestoreRecord Record, FanRestoreResult Result)> Restore(
      IComputer computer, IReadOnlyList<FanRestoreRecord> records, Func<ISensor, bool>? handBack = null) {
      Dictionary<string, ISensor> controls = new Dictionary<string, ISensor>(StringComparer.Ordinal);
      try {
        computer.Accept(new SensorVisitor(sensor => {
          if (sensor.SensorType == SensorType.Control)
            controls[sensor.Identifier.ToString()] = sensor;
        }));
      } catch (Exception) {
        // A failing device must not stop the others being handed back.
      }

      List<(FanRestoreRecord, FanRestoreResult)> results = new List<(FanRestoreRecord, FanRestoreResult)>();
      foreach (FanRestoreRecord record in records) {
        FanRestoreResult result;
        if (record.Kind == FanRestoreKind.Unknown) {
          result = FanRestoreResult.Unsupported;
        } else if (!controls.TryGetValue(record.SensorIdentifier, out ISensor? sensor)) {
          result = FanRestoreResult.NotFound;
        } else {
          IFanRestorable? hardware = null;
          try {
            hardware = sensor.Hardware as IFanRestorable;
          } catch (Exception) {
          }
          if (hardware == null) {
            result = FanRestoreResult.Unsupported;
          } else {
            try {
              result = hardware.Restore(sensor, record, handBack == null || handBack(sensor));
            } catch (Exception) {
              result = FanRestoreResult.Failed;
            }
          }
        }
        results.Add((record, result));
      }
      return results;
    }

    /// <summary>"/lpc/nct6798d/control/1 restored, /nvidiagpu/0/control/0 not found" for the log.</summary>
    public static string Describe(IReadOnlyList<(FanRestoreRecord Record, FanRestoreResult Result)> results) {
      StringBuilder text = new StringBuilder();
      foreach ((FanRestoreRecord record, FanRestoreResult result) in results) {
        if (text.Length > 0)
          text.Append(", ");
        text.Append(record.SensorIdentifier).Append(' ').Append(Describe(result));
      }
      return text.Length == 0 ? "no fans" : text.ToString();
    }

    public static string Describe(FanRestoreResult result) {
      switch (result) {
        case FanRestoreResult.Restored: return "back on automatic";
        case FanRestoreResult.FullSpeed: return "set to full speed (its automatic state was not known)";
        case FanRestoreResult.StateLoaded: return "automatic state loaded";
        case FanRestoreResult.NotFound: return "not found";
        case FanRestoreResult.Unsupported: return "left as it is (cannot be handed back from here)";
        case FanRestoreResult.Mismatch: return "left as it is (different chip)";
        default: return "failed";
      }
    }

    /// <summary>True when every fan is now on automatic or at full speed.</summary>
    public static bool AllSafe(IReadOnlyList<(FanRestoreRecord Record, FanRestoreResult Result)> results) {
      foreach ((FanRestoreRecord _, FanRestoreResult result) in results)
        if (result != FanRestoreResult.Restored && result != FanRestoreResult.FullSpeed)
          return false;
      return true;
    }
  }
}
