/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.IO;

namespace OpenHardwareMonitor.Hardware.HDD {

  /// <summary>
  /// A drive that knows its size, for the drive wear forecast's "typical
  /// endurance" estimate when the drive's own wear indicator is too coarse.
  /// </summary>
  internal interface IDriveCapacity {

    /// <summary>The capacity in decimal gigabytes (10^9 bytes), or null when unknown.</summary>
    double? CapacityGigabytes { get; }
  }

  internal static class DriveCapacity {

    /// <summary>The sum of the volumes' sizes in decimal gigabytes, or null.</summary>
    public static double? FromVolumes(DriveInfo[] volumes) {
      double total = 0;
      foreach (DriveInfo info in volumes) {
        try {
          total += info.TotalSize;
        } catch (IOException) {
        } catch (UnauthorizedAccessException) {
        }
      }
      return total > 0 ? total / 1e9 : (double?)null;
    }
  }
}
