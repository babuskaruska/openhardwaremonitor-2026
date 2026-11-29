/*
 
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.
 
  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  Fintek board configurations, ported from LibreHardwareMonitor (MPL-2.0),
  LibreHardwareMonitorLib/Hardware/Motherboard/SuperIOHardware.cs.

*/

using System;
using System.Collections.Generic;
using System.Threading;
using OpenHardwareMonitor.Hardware.LPC;

namespace OpenHardwareMonitor.Hardware.Mainboard {
  internal sealed partial class SuperIOHardware {

    private static void GetFintekConfiguration(ISuperIO superIO, Manufacturer manufacturer, Model model, IList<Voltage> v, IList<Temperature> t, IList<Fan> f, IList<Ctrl> c) {
      switch (manufacturer) {
        case Manufacturer.EVGA:
          switch (model) {
            case Model.X58_SLI_Classified: // F71882
              v.Add(new Voltage("VCC3V", 0, 150, 150));
              v.Add(new Voltage("Vcore", 1, 47, 100));
              v.Add(new Voltage("DIMM", 2, 47, 100));
              v.Add(new Voltage("CPU Termination", 3, 24, 100));
              v.Add(new Voltage("IOH Vcore", 4, 24, 100));
              v.Add(new Voltage("+5V", 5, 51, 12));
              v.Add(new Voltage("+12V", 6, 56, 6.8f));
              v.Add(new Voltage("+3V Standby", 7, 150, 150));
              v.Add(new Voltage("CMOS Battery", 8, 150, 150));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("VREG", 1));
              t.Add(new Temperature("System", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("Power Fan", 1));
              f.Add(new Fan("Chassis Fan", 2));

              break;

            case Model.X58_3X_SLI: // F71882
              v.Add(new Voltage("VCC3V", 0, 150, 150));
              v.Add(new Voltage("Vcore", 1, 47, 100));
              v.Add(new Voltage("DIMM", 2, 47, 100));
              v.Add(new Voltage("CPU Termination", 3, 24, 100));
              v.Add(new Voltage("IOH Vcore", 4, 24, 100));
              v.Add(new Voltage("+5V", 5, 51, 12));
              v.Add(new Voltage("+12V", 6, 56, 6.8f));
              v.Add(new Voltage("+3V Standby", 7, 150, 150));
              v.Add(new Voltage("CMOS Battery", 8, 150, 150));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("VREG", 1));
              t.Add(new Temperature("System", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("Power Fan", 1));
              f.Add(new Fan("Chassis Fan", 2));
              f.Add(new Fan("Chipset Fan", 3));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("Power Fan", 1));
              c.Add(new Ctrl("Chassis Fan", 2));
              c.Add(new Ctrl("Chipset Fan", 3));

              break;

            default:
              v.Add(new Voltage("VCC3V", 0, 150, 150));
              v.Add(new Voltage("Vcore", 1));
              v.Add(new Voltage("Voltage #3", 2, true));
              v.Add(new Voltage("Voltage #4", 3, true));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("VSB3V", 7, 150, 150));
              v.Add(new Voltage("CMOS Battery", 8, 150, 150));

              for (int i = 0; i < superIO.Temperatures.Length; i++)
                t.Add(new Temperature("Temperature #" + (i + 1), i));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              break;
          }

          break;
        case Manufacturer.MSI:
          switch (model) {
            case Model.Z77_MS7751: // F71889AD
            case Model.Z68_MS7672: // F71889AD
              v.Add(new Voltage("VCC3V", 0, 150, 150));
              v.Add(new Voltage("Vcore", 1));
              v.Add(new Voltage("iGPU", 2));
              v.Add(new Voltage("+5V", 3, 20, 4.7f));
              v.Add(new Voltage("+12V", 4, 68, 6.8f));
              v.Add(new Voltage("DIMM", 5, 150, 150));
              v.Add(new Voltage("CPU I/O", 6));
              v.Add(new Voltage("+3.3V", 7, 150, 150));
              v.Add(new Voltage("CMOS Battery", 8, 150, 150));

              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Probe", 1));
              t.Add(new Temperature("System", 2));

              f.Add(new Fan("CPU Fan", 0));
              for (int i = 1; i < superIO.Fans.Length; i++)
                f.Add(new Fan("System Fan #" + i, i));

              c.Add(new Ctrl("CPU Fan", 0));
              for (int i = 1; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("System Fan #" + i, i));

              break;
            default:
              v.Add(new Voltage("VCC3V", 0, 150, 150));
              v.Add(new Voltage("Vcore", 1));
              v.Add(new Voltage("Voltage #3", 2, true));
              v.Add(new Voltage("Voltage #4", 3, true));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));

              if (superIO.Chip != Chip.F71808E)
                v.Add(new Voltage("Voltage #7", 6, true));

              v.Add(new Voltage("VSB3V", 7, 150, 150));
              v.Add(new Voltage("CMOS Battery", 8, 150, 150));

              for (int i = 0; i < superIO.Temperatures.Length; i++)
                t.Add(new Temperature("Temperature #" + (i + 1), i));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;
          }

          break;

        default:
          v.Add(new Voltage("VCC3V", 0, 150, 150));
          v.Add(new Voltage("Vcore", 1));
          v.Add(new Voltage("Voltage #3", 2, true));
          v.Add(new Voltage("Voltage #4", 3, true));
          v.Add(new Voltage("Voltage #5", 4, true));
          v.Add(new Voltage("Voltage #6", 5, true));
          if (superIO.Chip != Chip.F71808E)
            v.Add(new Voltage("Voltage #7", 6, true));

          v.Add(new Voltage("VSB3V", 7, 150, 150));
          v.Add(new Voltage("CMOS Battery", 8, 150, 150));

          for (int i = 0; i < superIO.Temperatures.Length; i++)
            t.Add(new Temperature("Temperature #" + (i + 1), i));

          for (int i = 0; i < superIO.Fans.Length; i++)
            f.Add(new Fan("Fan #" + (i + 1), i));

          for (int i = 0; i < superIO.Controls.Length; i++)
            c.Add(new Ctrl("Fan Control #" + (i + 1), i));

          break;
      }
    }
  }
}
