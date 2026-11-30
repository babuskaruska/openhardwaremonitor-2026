/*
 
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.
 
  Copyright (C) 2009-2011 Michael Möller <mmoeller@openhardwaremonitor.org>
	Copyright (C) 2010 Paul Werelds
  Copyright (C) 2011 Roland Reinl <roland-reinl@gmx.de>

*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace OpenHardwareMonitor.Hardware.HDD {
  internal class HarddriveGroup : IGroup {

    private const int MAX_DRIVES = 32;

    private readonly List<Hardware> hardware = new List<Hardware>();

    public HarddriveGroup(ISettings settings) {
      if (OperatingSystem.IsUnix) 
        return;

      ISmart smart = new WindowsSmart();

      for (int drive = 0; drive < MAX_DRIVES; drive++) {
        // NVMe is tried first. These drives cannot answer the ATA SMART
        // commands the legacy path issues, so without this they degraded to
        // a "Generic Hard Disk" with only a used-space bar - or vanished
        // entirely when they had no mounted volume.
        NVMeDrive nvme = NVMeDrive.CreateInstance(smart, drive, settings);
        if (nvme != null) {
          this.hardware.Add(nvme);
          continue;
        }

        AbstractHarddrive instance =
          AbstractHarddrive.CreateInstance(smart, drive, settings);
        if (instance != null) {
          this.hardware.Add(instance);
        }
      }
    }

    /// <summary>
    /// The fixed and removable volumes present now, as one text: when it
    /// changes, a drive was plugged in or removed and the drives are looked
    /// for again (Computer.RescanDevices).
    /// </summary>
    internal static string Signature() {
      StringBuilder text = new StringBuilder();
      try {
        foreach (System.IO.DriveInfo drive in System.IO.DriveInfo.GetDrives())
          if (drive.DriveType == System.IO.DriveType.Fixed || drive.DriveType == System.IO.DriveType.Removable)
            text.Append(drive.Name).Append(';');
      } catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException) {
      }
      return text.ToString();
    }

    public IHardware[] Hardware {
      get {
        return hardware.ToArray();
      }
    }

    public string GetReport() {
      return null;
    }

    public void Close() {
      foreach (Hardware hdd in hardware)
        hdd.Close();
    }
  }
}
