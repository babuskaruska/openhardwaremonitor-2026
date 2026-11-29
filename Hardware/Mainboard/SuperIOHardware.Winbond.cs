/*
 
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.
 
  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  Winbond board configurations, ported from LibreHardwareMonitor (MPL-2.0),
  LibreHardwareMonitorLib/Hardware/Motherboard/SuperIOHardware.cs.

*/

using System;
using System.Collections.Generic;
using System.Threading;
using OpenHardwareMonitor.Hardware.LPC;

namespace OpenHardwareMonitor.Hardware.Mainboard {
  internal sealed partial class SuperIOHardware {

    private static void GetWinbondConfigurationEhf(Manufacturer manufacturer, Model model, IList<Voltage> v, IList<Temperature> t, IList<Fan> f, IList<Ctrl> c) {
      switch (manufacturer) {
        case Manufacturer.ASRock:
          switch (model) {
            case Model.AOD790GX_128M: // W83627EHF
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 4, 10, 10));
              v.Add(new Voltage("+5V", 5, 20, 10));
              v.Add(new Voltage("+12V", 6, 28, 5));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Motherboard", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("Chassis Fan", 1));
              c.Add(new Ctrl("System Fan", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("Auxiliary Fan", 2));

              break;

            default:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("Voltage #10", 9, true));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Auxiliary", 1));
              t.Add(new Temperature("System", 2));
              f.Add(new Fan("System Fan", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Auxiliary Fan", 2));
              f.Add(new Fan("CPU Fan #2", 3));
              f.Add(new Fan("Auxiliary Fan #2", 4));
              c.Add(new Ctrl("System Fan", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("Auxiliary Fan", 2));

              break;
          }

          break;

        default:
          v.Add(new Voltage("Vcore", 0));
          v.Add(new Voltage("Voltage #2", 1, true));
          v.Add(new Voltage("AVCC", 2, 34, 34));
          v.Add(new Voltage("+3.3V", 3, 34, 34));
          v.Add(new Voltage("Voltage #5", 4, true));
          v.Add(new Voltage("Voltage #6", 5, true));
          v.Add(new Voltage("Voltage #7", 6, true));
          v.Add(new Voltage("+3V Standby", 7, 34, 34));
          v.Add(new Voltage("CMOS Battery", 8, 34, 34));
          v.Add(new Voltage("Voltage #10", 9, true));
          t.Add(new Temperature("CPU", 0));
          t.Add(new Temperature("Auxiliary", 1));
          t.Add(new Temperature("System", 2));
          f.Add(new Fan("System Fan", 0));
          f.Add(new Fan("CPU Fan", 1));
          f.Add(new Fan("Auxiliary Fan", 2));
          f.Add(new Fan("CPU Fan #2", 3));
          f.Add(new Fan("Auxiliary Fan #2", 4));
          c.Add(new Ctrl("System Fan", 0));
          c.Add(new Ctrl("CPU Fan", 1));
          c.Add(new Ctrl("Auxiliary Fan", 2));

          break;
      }
    }

    private static void GetWinbondConfigurationHg(Manufacturer manufacturer, Model model, IList<Voltage> v, IList<Temperature> t, IList<Fan> f, IList<Ctrl> c) {
      switch (manufacturer) {
        case Manufacturer.ASRock:
          switch (model) {
            case Model._880GMH_USB3: // W83627DHG-P
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+5V", 5, 15, 7.5f));
              v.Add(new Voltage("+12V", 6, 56, 10));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Motherboard", 2));
              f.Add(new Fan("Chassis Fan", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Power Fan", 2));
              c.Add(new Ctrl("System Fan", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("Auxiliary Fan", 2));

              break;

            default:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Auxiliary", 1));
              t.Add(new Temperature("System", 2));
              f.Add(new Fan("System Fan", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Auxiliary Fan", 2));
              f.Add(new Fan("CPU Fan #2", 3));
              f.Add(new Fan("Auxiliary Fan #2", 4));
              c.Add(new Ctrl("System Fan", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("Auxiliary Fan", 2));

              break;
          }

          break;
        case Manufacturer.ASUS:
          switch (model) {
            case Model.P6T: // W83667HG
            case Model.P6X58D_E: // W83667HG
            case Model.RAMPAGE_II_GENE: // W83667HG
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+12V", 1, 11.5f, 1.91f));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+5V", 4, 15, 7.5f));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Motherboard", 2));
              f.Add(new Fan("Chassis Fan #1", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Power Fan", 2));
              f.Add(new Fan("Chassis Fan #2", 3));
              f.Add(new Fan("Chassis Fan #3", 4));
              c.Add(new Ctrl("System Fan", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("Auxiliary Fan", 2));

              break;

            case Model.RAMPAGE_EXTREME: // W83667HG
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+12V", 1, 12, 2));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+5V", 4, 15, 7.5f));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Motherboard", 2));
              f.Add(new Fan("Chassis Fan #1", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Power Fan", 2));
              f.Add(new Fan("Chassis Fan #2", 3));
              f.Add(new Fan("Chassis Fan #3", 4));
              c.Add(new Ctrl("System Fan", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("Auxiliary Fan", 2));

              break;

            default:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Auxiliary", 1));
              t.Add(new Temperature("System", 2));
              f.Add(new Fan("System Fan", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Auxiliary Fan", 2));
              f.Add(new Fan("CPU Fan #2", 3));
              f.Add(new Fan("Auxiliary Fan #2", 4));
              c.Add(new Ctrl("System Fan", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("Auxiliary Fan", 2));

              break;
          }

          break;

        default:
          v.Add(new Voltage("Vcore", 0));
          v.Add(new Voltage("Voltage #2", 1, true));
          v.Add(new Voltage("AVCC", 2, 34, 34));
          v.Add(new Voltage("+3.3V", 3, 34, 34));
          v.Add(new Voltage("Voltage #5", 4, true));
          v.Add(new Voltage("Voltage #6", 5, true));
          v.Add(new Voltage("Voltage #7", 6, true));
          v.Add(new Voltage("+3V Standby", 7, 34, 34));
          v.Add(new Voltage("CMOS Battery", 8, 34, 34));
          t.Add(new Temperature("CPU", 0));
          t.Add(new Temperature("Auxiliary", 1));
          t.Add(new Temperature("System", 2));
          f.Add(new Fan("System Fan", 0));
          f.Add(new Fan("CPU Fan", 1));
          f.Add(new Fan("Auxiliary Fan", 2));
          f.Add(new Fan("CPU Fan #2", 3));
          f.Add(new Fan("Auxiliary Fan #2", 4));
          c.Add(new Ctrl("System Fan", 0));
          c.Add(new Ctrl("CPU Fan", 1));
          c.Add(new Ctrl("Auxiliary Fan", 2));

          break;
      }
    }
  }
}
