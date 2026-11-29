/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;

namespace OpenHardwareMonitor.Hardware.LowLevel {

  /// <summary>
  /// Opens PawnIO modules that are used by a single feature rather than by
  /// <see cref="PawnIoBackend"/> for general access: IsaBridgeEC (Gigabyte
  /// fan controller), LpcACPIEC (ACPI embedded controller) and LpcCrOSEC
  /// (ChromeOS embedded controller).
  ///
  /// A module that is missing, rejected or not permitted (PawnIO admits only
  /// administrators) simply yields null; the feature is then left out.
  /// </summary>
  internal static class PawnIoModules {

    internal const string IsaBridgeEc = "IsaBridgeEC";
    internal const string LpcAcpiEc = "LpcACPIEC";
    internal const string LpcCrOsEc = "LpcCrOSEC";

    private static Func<string, IPawnIoModule?> opener = OpenFromDisk;

    /// <summary>
    /// Opens a fresh instance of <paramref name="moduleName"/>, or returns
    /// null. The caller owns and disposes the instance.
    /// </summary>
    public static IPawnIoModule? TryOpen(string moduleName) {
      try {
        return opener(moduleName);
      } catch (Exception) {
        return null;
      }
    }

    /// <summary>
    /// Replaces the module source and returns the previous one. For unit
    /// tests only.
    /// </summary>
    internal static Func<string, IPawnIoModule?> SetOpenerForTesting(
      Func<string, IPawnIoModule?> replacement) {
      Func<string, IPawnIoModule?> previous = opener;
      opener = replacement ??
        throw new ArgumentNullException(nameof(replacement));
      return previous;
    }

    private static IPawnIoModule? OpenFromDisk(string moduleName) {
      // Without any PawnIO access in this process (not installed, not
      // elevated), do not even try: opening the driver would only fail.
      if (!Ring0.IsOpen || !(Ring0.BackendName == "PawnIO"))
        return null;
      if (!PawnIOLib.IsInstalled)
        return null;

      byte[]? blob = PawnIOLib.TryLoadModuleBlob(moduleName, out _);
      if (blob == null)
        return null;

      if (!PawnIOLib.TryOpen(out IntPtr handle, out _))
        return null;

      if (!PawnIOLib.TryLoad(handle, blob, out _)) {
        PawnIOLib.Close(handle);
        return null;
      }

      return new PawnIoModule(handle);
    }
  }
}
