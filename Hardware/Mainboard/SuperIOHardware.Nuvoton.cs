/*
 
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.
 
  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  Nuvoton board configurations, ported from LibreHardwareMonitor (MPL-2.0),
  LibreHardwareMonitorLib/Hardware/Motherboard/SuperIOHardware.cs.

*/

using System;
using System.Collections.Generic;
using System.Threading;
using OpenHardwareMonitor.Hardware.LPC;

namespace OpenHardwareMonitor.Hardware.Mainboard {
  internal sealed partial class SuperIOHardware {

    private static void GetNuvotonConfigurationF(ISuperIO superIO, Manufacturer manufacturer, Model model, IList<Voltage> v, IList<Temperature> t, IList<Fan> f, IList<Ctrl> c) {
      switch (manufacturer) {
        case Manufacturer.ASUS:
          switch (model) {
            case Model.P8P67: // NCT6776F
            case Model.P8P67_EVO: // NCT6776F
            case Model.P8P67_PRO: // NCT6776F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+12V", 1, 11, 1));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+5V", 4, 12, 3));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Auxiliary", 2));
              t.Add(new Temperature("Motherboard", 3));
              f.Add(new Fan("Chassis Fan #1", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Power Fan", 2));
              f.Add(new Fan("Chassis Fan #2", 3));
              c.Add(new Ctrl("Chassis Fan #2", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("Chassis Fan #1", 2));

              break;

            case Model.P8P67_M_PRO: // NCT6776F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+12V", 1, 11, 1));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+5V", 4, 12, 3));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Motherboard", 3));
              f.Add(new Fan("Chassis Fan #1", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Chassis Fan #2", 2));
              f.Add(new Fan("Power Fan", 3));
              f.Add(new Fan("Auxiliary Fan", 4));

              break;

            case Model.P8Z68_V_PRO: // NCT6776F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+12V", 1, 11, 1));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+5V", 4, 12, 3));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Auxiliary", 2));
              t.Add(new Temperature("Motherboard", 3));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.P9X79: // NCT6776F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+12V", 1, 11, 1));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+5V", 4, 12, 3));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Motherboard", 3));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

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
              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("Temperature #1", 1));
              t.Add(new Temperature("Temperature #2", 2));
              t.Add(new Temperature("Temperature #3", 3));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;
          }

          break;
        case Manufacturer.ASRock:
          switch (model) {
            case Model.H61M_DGS: // NCT6776F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+12V", 1, 28, 5));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("#Voltage #5", 4, 0, 1, 0, true));
              v.Add(new Voltage("+5V", 5, 2, 1));
              v.Add(new Voltage("#Voltage #7", 6, 0, 1, 0, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              t.Add(new Temperature("CPU", 1));
              //t.Add(new Temperature("Auxiliary", 2)); // not in bios, duplicate motherboard temp
              t.Add(new Temperature("Motherboard", 3));
              f.Add(new Fan("Chassis Fan", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Power Fan", 2));
              c.Add(new Ctrl("Chassis Fan", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              //c.Add(new Ctrl("Power Fan", 2)); // not in bios, always 100%

              break;
            case Model.B85M_DGS: {
                v.Add(new Voltage("Vcore", 0, 1, 1));
                v.Add(new Voltage("+12V", 1, 56, 10));
                v.Add(new Voltage("AVCC", 2, 34, 34));
                v.Add(new Voltage("+3.3V", 3, 34, 34));
                v.Add(new Voltage("VIN1", 4, true));
                v.Add(new Voltage("+5V", 5, 12, 3));
                v.Add(new Voltage("VIN3", 6, true));
                v.Add(new Voltage("+3V Standby", 7, 34, 34));
                t.Add(new Temperature("CPU", 0));
                t.Add(new Temperature("Auxiliary", 2));
                t.Add(new Temperature("Motherboard", 3));
                f.Add(new Fan("Chassis Fan #1", 0));
                f.Add(new Fan("CPU Fan", 1));
                f.Add(new Fan("Power Fan", 2));
                f.Add(new Fan("Chassis Fan #2", 3));
                c.Add(new Ctrl("Chassis Fan #2", 0));
                c.Add(new Ctrl("CPU Fan", 1));
                c.Add(new Ctrl("Chassis Fan #1", 2));
              }

              break;
            case Model.Z77Pro4M: //NCT6776F
              v.Add(new Voltage("Vcore", 0, 0, 1));
              v.Add(new Voltage("+12V", 1, 56, 10));
              v.Add(new Voltage("AVCC", 2, 10, 10));
              v.Add(new Voltage("+3.3V", 3, 10, 10));
              //v.Add(new Voltage("#Unused #4", 4, 0, 1, 0, true));
              v.Add(new Voltage("+5V", 5, 20, 10));
              //v.Add(new Voltage("#Unused #6", 6, 0, 1, 0, true));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Auxiliary", 2));
              t.Add(new Temperature("Motherboard", 3));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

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
              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("Temperature #1", 1));
              t.Add(new Temperature("Temperature #2", 2));
              t.Add(new Temperature("Temperature #3", 3));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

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
          t.Add(new Temperature("CPU Core", 0));
          t.Add(new Temperature("Temperature #1", 1));
          t.Add(new Temperature("Temperature #2", 2));
          t.Add(new Temperature("Temperature #3", 3));

          for (int i = 0; i < superIO.Fans.Length; i++)
            f.Add(new Fan("Fan #" + (i + 1), i));

          for (int i = 0; i < superIO.Controls.Length; i++)
            c.Add(new Ctrl("Fan Control #" + (i + 1), i));

          break;
      }
    }

    private static void GetNuvotonConfigurationD(ISuperIO superIO, Manufacturer manufacturer, Model model, int index, IList<Voltage> v, IList<Temperature> t, IList<Fan> f, IList<Ctrl> c) {
      switch (manufacturer) {
        case Manufacturer.ASRock:
          switch (model) {
            case Model.A320M_HDV: //NCT6779D
              v.Add(new Voltage("Vcore", 0, 10, 10));
              v.Add(new Voltage("Chipset 1.05V", 1, 0, 1));
              v.Add(new Voltage("AVCC", 2, 10, 10));
              v.Add(new Voltage("+3.3V", 3, 10, 10));
              v.Add(new Voltage("+12V", 4, 56, 10));
              v.Add(new Voltage("VcoreRef", 5, 0, 1));
              v.Add(new Voltage("DIMM", 6, 0, 1));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              //v.Add(new Voltage("#Unused #9", 9, 0, 1, 0, true));
              //v.Add(new Voltage("#Unused #10", 10, 0, 1, 0, true));
              //v.Add(new Voltage("#Unused #11", 11, 34, 34, 0, true));
              v.Add(new Voltage("+5V", 12, 20, 10));
              //v.Add(new Voltage("#Unused #13", 13, 10, 10, 0, true));
              //v.Add(new Voltage("#Unused #14", 14, 0, 1, 0, true));

              //t.Add(new Temperature("#Unused #0", 0));
              //t.Add(new Temperature("#Unused #1", 1));
              t.Add(new Temperature("Motherboard", 2));
              //t.Add(new Temperature("#Unused #3", 3));
              //t.Add(new Temperature("#Unused #4", 4));
              t.Add(new Temperature("Auxiliary", 5));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.AB350_Pro4: //NCT6779D
            case Model.AB350M_Pro4:
            case Model.AB350M:
            case Model.Fatal1ty_AB350_Gaming_K4:
            case Model.AB350M_HDV:
            case Model.B450_Steel_Legend:
            case Model.B450M_Steel_Legend:
            case Model.B450_Pro4:
            case Model.B450M_Pro4:
              v.Add(new Voltage("Vcore", 0, 10, 10));
              //v.Add(new Voltage("#Unused", 1, 0, 1, 0, true));
              v.Add(new Voltage("AVCC", 2, 10, 10));
              v.Add(new Voltage("+3.3V", 3, 10, 10));
              v.Add(new Voltage("+12V", 4, 28, 5));
              v.Add(new Voltage("Vcore Refin", 5, 0, 1));
              //v.Add(new Voltage("#Unused #6", 6, 0, 1, 0, true));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              //v.Add(new Voltage("#Unused #9", 9, 0, 1, 0, true));
              //v.Add(new Voltage("#Unused #10", 10, 0, 1, 0, true));
              v.Add(new Voltage("Chipset 1.05V", 11, 0, 1));
              v.Add(new Voltage("+5V", 12, 20, 10));
              //v.Add(new Voltage("#Unused #13", 13, 0, 1, 0, true));
              v.Add(new Voltage("+1.8V", 14, 0, 1));
              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("Auxiliary", 3));
              t.Add(new Temperature("VRM", 4));
              t.Add(new Temperature("Auxiliary Index #2", 5));
              //t.Add(new Temperature("Temperature #6", 6));

              f.Add(new Fan("CPU Fan", 1));
              c.Add(new Ctrl("CPU Fan", 1));
              f.Add(new Fan("CPU Pump", 2));
              c.Add(new Ctrl("CPU Pump", 2));

              f.Add(new Fan("Chassis #1", 0));
              c.Add(new Ctrl("Chassis #1", 0));
              f.Add(new Fan("Chassis #2", 3));
              c.Add(new Ctrl("Chassis #2", 3));
              f.Add(new Fan("Chassis #3", 4));
              c.Add(new Ctrl("Chassis #3", 4));

              break;

            case Model.B450M_Pro4_R2_0:
              v.Add(new Voltage("Vcore", 0, 10, 10));
              //v.Add(new Voltage("#Unused #1", 1, 0, 1, 0, true));
              v.Add(new Voltage("AVCC", 2, 10, 10));
              v.Add(new Voltage("+3.3V", 3, 10, 10));
              v.Add(new Voltage("+12V", 4, 28, 5));
              v.Add(new Voltage("Vcore Refin", 5, 0, 1));
              //v.Add(new Voltage("#Unused #6", 6, 0, 1, 0, true));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              //v.Add(new Voltage("#Unused #9", 9, 0, 1, 0, true));
              //v.Add(new Voltage("#Unused #10", 10, 0, 1, 0, true));
              v.Add(new Voltage("Chipset 1.05V", 11, 0, 1));
              v.Add(new Voltage("+5V", 12, 20, 10));
              //v.Add(new Voltage("#Unused #13", 13, 0, 1, 0, true));
              v.Add(new Voltage("+1.8V", 14, 0, 1));
              //t.Add(new Temperature("Temperature #1", 1));
              t.Add(new Temperature("Motherboard", 2));
              //t.Add(new Temperature("Temperature #3", 3));
              //t.Add(new Temperature("Temperature #4", 4));
              //t.Add(new Temperature("Temperature #5", 5));
              f.Add(new Fan("Chassis #1", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Chassis #2", 2));
              f.Add(new Fan("CPU Pump", 3));
              f.Add(new Fan("Chassis #3", 4));
              c.Add(new Ctrl("Chassis #1", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("Chassis #2", 2));
              c.Add(new Ctrl("CPU Pump", 3));
              c.Add(new Ctrl("Chassis #3", 4));

              break;

            case Model.B550M_Pro4: //NCT6796D-R
              v.Add(new Voltage("Vcore", 0, 10, 10));
              v.Add(new Voltage("+5V", 1, 2, 1));
              v.Add(new Voltage("AVCC", 2, 10, 10));
              v.Add(new Voltage("+3.3V", 3, 10, 10));
              v.Add(new Voltage("+12V", 4, 56, 10));
              v.Add(new Voltage("SoC", 5, 0, 1));
              v.Add(new Voltage("DIMM", 6, 0, 1, 0));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("VPPM", 11, 3, 1));
              v.Add(new Voltage("+1.8V", 14, 1, 1));

              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("CPU", 8));

              f.Add(new Fan("Chassis #3", 0));
              c.Add(new Ctrl("Chassis #3", 0));
              f.Add(new Fan("CPU1", 1));
              c.Add(new Ctrl("CPU1", 1));
              f.Add(new Fan("CPU Pump", 2));
              c.Add(new Ctrl("CPU Pump", 2));
              f.Add(new Fan("Chassis #1", 3));
              c.Add(new Ctrl("Chassis #1", 3));
              f.Add(new Fan("Chassis #2", 4));
              c.Add(new Ctrl("Chassis #2", 4));
              f.Add(new Fan("Chassis #4", 6));
              c.Add(new Ctrl("Chassis #4", 6));

              break;

            case Model.X399_Phantom_Gaming_6: //NCT6779D
              v.Add(new Voltage("Vcore", 0, 10, 10));
              v.Add(new Voltage("Chipset 1.05V", 1, 0, 1));
              v.Add(new Voltage("AVCC", 2, 10, 10));
              v.Add(new Voltage("+3.3V", 3, 10, 10));
              v.Add(new Voltage("+12V", 4, 56, 10));
              v.Add(new Voltage("VDDCR_SOC", 5, 0, 1));
              v.Add(new Voltage("DIMM", 6, 0, 1));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              //v.Add(new Voltage("#Unused", 9, 0, 1, 0, true));
              //v.Add(new Voltage("#Unused", 10, 0, 1, 0, true));
              //v.Add(new Voltage("#Unused", 11, 0, 1, 0, true));
              v.Add(new Voltage("+5V", 12, 20, 10));
              v.Add(new Voltage("+1.8V", 13, 10, 10));
              //v.Add(new Voltage("unused", 14, 34, 34, 0, true));
              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("Motherboard", 1));
              t.Add(new Temperature("Auxiliary", 2));
              t.Add(new Temperature("Chipset", 3));
              t.Add(new Temperature("Core VRM", 4));
              t.Add(new Temperature("Core SoC", 5));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.X570_Taichi:
              v.Add(new Voltage("Vcore", 0, 10, 10));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("Voltage #11", 10, true));
              v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("Voltage #13", 12, true));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));

              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("CPU", 8));
              t.Add(new Temperature("Southbridge", 9));

              f.Add(new Fan("Chassis #3", 0));
              f.Add(new Fan("CPU #1", 1));
              f.Add(new Fan("CPU #2", 2));
              f.Add(new Fan("Chassis #1", 3));
              f.Add(new Fan("Chassis #2", 4));
              f.Add(new Fan("Southbridge Fan", 5));
              f.Add(new Fan("Chassis #4", 6));

              c.Add(new Ctrl("Chassis #3", 0));
              c.Add(new Ctrl("CPU #1", 1));
              c.Add(new Ctrl("CPU #2", 2));
              c.Add(new Ctrl("Chassis #1", 3));
              c.Add(new Ctrl("Chassis #2", 4));
              c.Add(new Ctrl("Southbridge Fan", 5));
              c.Add(new Ctrl("Chassis #4", 6));

              break;

            case Model.X570_Phantom_Gaming_ITX:
              v.Add(new Voltage("+12V", 0));
              v.Add(new Voltage("+5V", 1));
              v.Add(new Voltage("Vcore", 2));
              v.Add(new Voltage("Voltage #1", 3));
              v.Add(new Voltage("DIMM", 4));
              v.Add(new Voltage("CPU I/O", 5));
              v.Add(new Voltage("CPU System Agent", 6));
              v.Add(new Voltage("Voltage #2", 7));
              v.Add(new Voltage("AVCC3", 8));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("VRef", 10));
              v.Add(new Voltage("VSB", 11));
              v.Add(new Voltage("AVSB", 12));
              v.Add(new Voltage("CMOS Battery", 13));

              t.Add(new Temperature("Motherboard", 0));
              //t.Add(new Temperature("System", 1)); //Unused
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("Southbridge", 3));
              f.Add(new Fan("CPU Fan #1", 0)); //CPU_FAN1
              f.Add(new Fan("Chassis Fan #1", 1)); //CHA_FAN1/WP
              f.Add(new Fan("CPU Fan #2", 2)); //CPU_FAN2 (WP)
              f.Add(new Fan("Chipset Fan", 3));

              c.Add(new Ctrl("CPU Fan #1", 0));
              c.Add(new Ctrl("Chassis Fan", 1));
              c.Add(new Ctrl("CPU Fan #2", 2));
              c.Add(new Ctrl("Chipset Fan", 3));
              break;

            case Model.Z690_Extreme:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 20, 10));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 110, 10));
              v.Add(new Voltage("CPU Input Auxiliary", 5, 1, 1));
              v.Add(new Voltage("DIMM", 6));
              v.Add(new Voltage("+3.3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9, 1, 1));
              v.Add(new Voltage("CPU 1.05V", 10, 1, 1));
              v.Add(new Voltage("Chipset 0.82V", 11, 1, 1));
              v.Add(new Voltage("Chipset 1.0V", 12));
              v.Add(new Voltage("CPU System Agent", 13, 1, 1));
              v.Add(new Voltage("+5V Standby", 14, 2.35f, 1));

              f.Add(new Fan("CPU Fan #1", 1));
              f.Add(new Fan("CPU Fan #2", 2));
              f.Add(new Fan("Chassis Fan #1", 3));
              f.Add(new Fan("Chassis Fan #2", 4));
              f.Add(new Fan("Chassis Fan #3", 0));
              f.Add(new Fan("Chassis Fan #4", 5));
              f.Add(new Fan("Chassis Fan #5", 6));

              c.Add(new Ctrl("CPU Fan #1", 1)); // CPU_FAN1
              c.Add(new Ctrl("CPU Fan #2", 2)); // CPU_FAN2/WP
              c.Add(new Ctrl("Chassis Fan #1", 3)); // CHA_FAN1/WP
              c.Add(new Ctrl("Chassis Fan #2", 4)); // CHA_FAN2/WP
              c.Add(new Ctrl("Chassis Fan #3", 0)); // CHA_FAN3/WP
              c.Add(new Ctrl("Chassis Fan #4", 5)); // CHA_FAN4/WP
              c.Add(new Ctrl("Chassis Fan #5", 6)); // CHA_FAN5/WP

              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("Motherboard", 2));
              break;

            case Model.Z690_Steel_Legend:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 20, 10));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 110, 10));
              v.Add(new Voltage("CPU Input Auxiliary", 5, 1, 1));
              v.Add(new Voltage("DRAM", 6));
              v.Add(new Voltage("+3.3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9, 1, 1));
              v.Add(new Voltage("CPU 1.05V", 10, 1, 1));
              v.Add(new Voltage("Chipset 0.82V", 11, 1, 1));
              v.Add(new Voltage("Chipset 1.0V", 12));
              v.Add(new Voltage("CPU System Agent", 13, 1, 1));
              v.Add(new Voltage("+5V Standby", 14, 2.35f, 1));

              f.Add(new Fan("CPU Fan #1", 1));
              f.Add(new Fan("CPU Fan #2", 2));
              f.Add(new Fan("Chassis Fan #1", 3));
              f.Add(new Fan("Chassis Fan #2", 4));
              f.Add(new Fan("Chassis Fan #3", 0));
              f.Add(new Fan("Chassis Fan #4", 5));
              f.Add(new Fan("Chassis Fan #5", 6));

              c.Add(new Ctrl("CPU Fan #1", 1)); // CPU_FAN1
              c.Add(new Ctrl("CPU Fan #2", 2)); // CPU_FAN2/WP
              c.Add(new Ctrl("Chassis Fan #1", 3)); // CHA_FAN1/WP
              c.Add(new Ctrl("Chassis Fan #2", 4)); // CHA_FAN2/WP
              c.Add(new Ctrl("Chassis Fan #3", 0)); // CHA_FAN3/WP
              c.Add(new Ctrl("Chassis Fan #4", 5)); // CHA_FAN4/WP
              c.Add(new Ctrl("Chassis Fan #5", 6)); // CHA_FAN5/WP

              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("VRM", 1));
              t.Add(new Temperature("Motherboard", 2));
              break;

            case Model.Z790_Pro_RS:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 20, 10));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 110, 10));
              v.Add(new Voltage("CPU Input Auxiliary", 5, 1, 1));
              v.Add(new Voltage("Integrated Memory Controller", 6));
              v.Add(new Voltage("+3.3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9, 1, 1));
              v.Add(new Voltage("CPU 1.05V", 10, 1, 1));
              v.Add(new Voltage("Chipset 0.82V", 11, 1, 1));
              v.Add(new Voltage("Chipset 1.0V", 12));
              v.Add(new Voltage("CPU System Agent", 13, 1, 1));
              v.Add(new Voltage("+5V Standby", 14, 2.35f, 1));

              f.Add(new Fan("CPU Fan #1", 1));
              f.Add(new Fan("CPU Fan #2", 2));
              f.Add(new Fan("Chassis Fan #1", 3));
              f.Add(new Fan("Chassis Fan #2", 4));
              f.Add(new Fan("Chassis Fan #3", 0));
              f.Add(new Fan("Chassis Fan #4", 5));
              f.Add(new Fan("Chassis Fan #5", 6));

              c.Add(new Ctrl("CPU Fan #1", 1)); // CPU_FAN1
              c.Add(new Ctrl("CPU Fan #2", 2)); // CPU_FAN2/WP
              c.Add(new Ctrl("Chassis Fan #1", 3)); // CHA_FAN1/WP
              c.Add(new Ctrl("Chassis Fan #2", 4)); // CHA_FAN2/WP
              c.Add(new Ctrl("Chassis Fan #3", 0)); // CHA_FAN3/WP
              c.Add(new Ctrl("Chassis Fan #4", 5)); // CHA_FAN4/WP
              c.Add(new Ctrl("Chassis Fan #5", 6)); // CHA_FAN5/WP

              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("Motherboard", 2));
              break;

            case Model.X570_Phantom_Gaming_4: // NCT6796D (-R?)
              // internal on NCT6796D have a 1/2 voltage divider (by way of two 34kOhm resistors)
              // "Six internal signals connected to the power supplies (CPUVCORE, AVSB, VBAT, VTT, 3VSB, 3VCC)"
              // "All the internal inputs of the ADC, AVSB, VBAT, 3VSB, 3VCC utilize an integrated voltage divider
              //  with both resistors equal to 34kOhm"
              // it seems that VTT doesn't actually have the 1/2 divider

              // external sources can have whatever divider that gets them in the 0V to 2.048V range

              // assuming Vf = 0, then Ri = R1 and Rf = R2 (from voltage divider equation)

              v.Add(new Voltage("Vcore", 0, 1, 1));
              v.Add(new Voltage("+5V", 1, 2, 1));
              v.Add(new Voltage("AVCC", 2, 1, 1));
              v.Add(new Voltage("+3.3V", 3, 1, 1));
              v.Add(new Voltage("+12V", 4, 56, 10));
              v.Add(new Voltage("CPU SoC", 5));
              v.Add(new Voltage("DIMM", 6));
              v.Add(new Voltage("+3V Standby", 7, 1, 1));
              v.Add(new Voltage("CMOS Battery", 8, 1, 1));
              v.Add(new Voltage("DIMM Termination", 9));
              //v.Add(new Voltage("Voltage #11", 10, true)); // unknown. VIN5 pin
              v.Add(new Voltage("VPPM", 11, 3, 1));
              v.Add(new Voltage("PREM CPU SoC", 12));
              v.Add(new Voltage("DIMM Write", 13));
              v.Add(new Voltage("+1.8V", 14, 1, 1));
              //v.Add(new Voltage("Voltage #16", 15, true)); // unknown. VIN9 pin

              t.Add(new Temperature("CPU", 8)); // AKA SMBUSMASTER0
              t.Add(new Temperature("Chipset", 9)); // AKA SMBUSMASTER1
              t.Add(new Temperature("Motherboard", 2)); // AKA SYSTIN

              // no idea what these sources are actually connected to.
              //t.Add(new Temperature("CPUTIN", 1));
              //t.Add(new Temperature("Auxiliary Index #0", 3));
              //t.Add(new Temperature("Auxiliary Index #1", 4));
              //t.Add(new Temperature("Auxiliary Index #2", 5));
              //t.Add(new Temperature("Auxiliary Index #3", 6));
              //t.Add(new Temperature("Auxiliary Index #4", 7));
              //t.Add(new Temperature("TSENSOR", 8));
              //t.Add(new Temperature("VIRTUAL_TEMP", 24));

              // CHA_FAN3 header
              f.Add(new Fan("Chassis Fan #3", 0));
              c.Add(new Ctrl("Chassis Fan #3", 0));

              // CPU_FAN1 header
              f.Add(new Fan("CPU Fan #1", 1));
              c.Add(new Ctrl("CPU Fan #1", 1));

              // CPU_FAN2/WP header
              f.Add(new Fan("CPU Fan #2", 2));
              c.Add(new Ctrl("CPU Fan #2", 2));

              // CHA_FAN1/WP header
              f.Add(new Fan("Chassis Fan #1", 3));
              c.Add(new Ctrl("Chassis Fan #1", 3));

              // CHA_FAN2/WP header
              f.Add(new Fan("Chassis Fan #2", 4));
              c.Add(new Ctrl("Chassis Fan #2", 4));

              // SB_FAN1 header
              f.Add(new Fan("Chipset Fan", 5));
              c.Add(new Ctrl("Chipset Fan", 5));

              // fan/control 6 is not exposed to a header
              //f.Add(new Fan("Fan #7", 6));
              //c.Add(new Ctrl("Fan #7", 6));

              break;

            case Model.Z790_Taichi:
              v.Add(new Voltage("+1.8V", 0));
              v.Add(new Voltage("Chipset 0.82V", 1));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("CPU 1.05V", 4));
              v.Add(new Voltage("Chipset 1.05V", 12, 5, 100));

              f.Add(new Fan("Chassis Fan #5", 0));
              f.Add(new Fan("Chassis Fan #6", 1));
              f.Add(new Fan("Chassis Fan #3", 6));

              c.Add(new Ctrl("Chassis Fan #5", 0));
              c.Add(new Ctrl("Chassis Fan #6", 1));
              c.Add(new Ctrl("Chassis Fan #3", 6));
              break;

            case Model.Z790_Nova_WiFi:
              if (index != 0) {
                // second SIO
                v.Add(new Voltage("1.05V CPU", 0));
                v.Add(new Voltage("CPU I/O", 1));
                v.Add(new Voltage("0.82V Chipset", 4));
                v.Add(new Voltage("1.05V Chipset", 12, 5, 100));

                f.Add(new Fan("VRM", 0));
                f.Add(new Fan("MOS", 1));

                c.Add(new Ctrl("VRM", 0));
                c.Add(new Ctrl("MOS", 1));
              } else {
                v.Add(new Voltage("Vcore", 0));
                v.Add(new Voltage("+5V", 1, 20, 10));
                v.Add(new Voltage("+3.3V", 3, 34, 34));
                v.Add(new Voltage("+12V", 4, 110, 10));
                v.Add(new Voltage("CPU Input Auxiliary", 5, 1, 1));
                v.Add(new Voltage("CPU System Agent", 13, 1, 1));
                v.Add(new Voltage("+5V Standby", 14, 235, 100));

                f.Add(new Fan("Chassis #3", 0));
                f.Add(new Fan("CPU #1", 1));
                f.Add(new Fan("CPU #2", 2));
                f.Add(new Fan("Chassis #1", 3));
                f.Add(new Fan("Chassis #2", 4));
                f.Add(new Fan("Chassis #4", 5));
                f.Add(new Fan("Chassis #5", 6));

                c.Add(new Ctrl("Chassis #3", 0));
                c.Add(new Ctrl("CPU #1", 1));
                c.Add(new Ctrl("CPU #2", 2));
                c.Add(new Ctrl("Chassis #1", 3));
                c.Add(new Ctrl("Chassis #2", 4));
                c.Add(new Ctrl("Chassis #4", 5));
                c.Add(new Ctrl("Chassis #5", 6));

                t.Add(new Temperature("CPU Core", 0));
                t.Add(new Temperature("Motherboard", 2));
                t.Add(new Temperature("External #1", 3));
                t.Add(new Temperature("External #2", 4));
                t.Add(new Temperature("External #3", 5));
              }

              break;

            case Model.B650M_C: // NCT6799D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+12V", 1, 56, 10));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+5V", 4, 20, 10));
              v.Add(new Voltage("+1.05V ALW", 5));
              v.Add(new Voltage("+3.3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9, 1, 1));
              v.Add(new Voltage("Vcore SoC", 10, 1, 1));
              v.Add(new Voltage("Vcore Misc", 11, 1, 1));
              v.Add(new Voltage("+1.8V", 13, 1, 1));
              v.Add(new Voltage("DIMM", 14));

              t.Add(new Temperature("CPU Core", 9));
              t.Add(new Temperature("Motherboard", 2));

              f.Add(new Fan("CPU Fan #1", 1)); // CPU_FAN1
              f.Add(new Fan("CPU Fan #2", 0)); // CPU_FAN2/WP
              f.Add(new Fan("Chassis Fan #1", 3)); // CHA_FAN1/WP
              f.Add(new Fan("Chassis Fan #2", 4)); // CHA_FAN2/WP
              f.Add(new Fan("Chassis Fan #3", 6)); // CHA_FAN3/WP

              c.Add(new Ctrl("CPU Fan #1", 1)); // CPU_FAN1
              c.Add(new Ctrl("CPU Fan #2", 0)); // CPU_FAN2/WP
              c.Add(new Ctrl("Chassis Fan #1", 3)); // CHA_FAN1/WP
              c.Add(new Ctrl("Chassis Fan #2", 4)); // CHA_FAN2/WP
              c.Add(new Ctrl("Chassis Fan #3", 6)); // CHA_FAN3/WP
              break;

            case Model.B850M_STEEL_LEGEND_WIFI: // NCT6799D
              v.Add(new Voltage("Vcore", 0, 10, 10));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));

              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("PCH TS10", 9));
              t.Add(new Temperature("Thermistor Sensor", 24));

              f.Add(new Fan("CPU Fan #1", 1)); // CPU_FAN1
              f.Add(new Fan("CPU Fan #2 / Pump", 0)); // CPU_FAN2/PUMP
              f.Add(new Fan("Chassis Fan #1", 3)); // CHA_FAN1
              f.Add(new Fan("Chassis Fan #2", 4)); // CHA_FAN2
              f.Add(new Fan("Chassis Fan #3", 6)); // CHA_FAN3

              c.Add(new Ctrl("CPU Fan #1", 1)); // CPU_FAN1
              c.Add(new Ctrl("CPU Fan #2 / Pump", 0)); // CPU_FAN2/PUMP
              c.Add(new Ctrl("Chassis Fan #1", 3)); // CHA_FAN1
              c.Add(new Ctrl("Chassis Fan #2", 4)); // CHA_FAN2
              c.Add(new Ctrl("Chassis Fan #3", 6)); // CHA_FAN3
              break;

            case Model.X870E_TAICHI: // NCT6799D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+12V", 1, 56, 10));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+5V", 4, 20, 10));
              v.Add(new Voltage("+1.05V Always-on", 5));
              v.Add(new Voltage("+3.3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("Vcore SoC", 10, 1, 1));
              v.Add(new Voltage("Vcore Misc", 11, 1, 1));
              v.Add(new Voltage("+1.8V", 13, 1, 1));

              t.Add(new Temperature("Motherboard", 2));

              t.Add(new Temperature("Thermistor Sensor #1", 5)); // Thermistor Sensor 1
              t.Add(new Temperature("Thermistor Sensor #2", 6)); // Thermistor Sensor 2
              t.Add(new Temperature("Thermistor Sensor #3", 8)); // Thermistor Sensor 3

              f.Add(new Fan("CPU Fan #1", 1)); // CPU_FAN1
              f.Add(new Fan("CPU Fan #2", 2)); // CPU_FAN2
              f.Add(new Fan("AIO Pump", 3)); // AIO_PUMP
              f.Add(new Fan("Chassis Fan #1", 0)); // CHA_FAN1
              f.Add(new Fan("Chassis Fan #2", 4)); // CHA_FAN2

              c.Add(new Ctrl("CPU Fan #1", 1)); // CPU_FAN1
              c.Add(new Ctrl("CPU Fan #2", 2)); // CPU_FAN2
              c.Add(new Ctrl("AIO Pump", 3)); // AIO_PUMP
              c.Add(new Ctrl("Chassis Fan #1", 0)); // CHA_FAN1
              c.Add(new Ctrl("Chassis Fan #2", 4)); // CHA_FAN2
              break;

            case Model.X870E_NOVA_WIFI: //NCT6796D-S
              // Voltages: (VHIF and VIN10 are monitored in HWiNFO but not identified here yet)
              v.Add(new Voltage("Vcore", 0)); // CPU Core Voltage
              v.Add(new Voltage("+12V", 1, 56, 10));  // +12V
              v.Add(new Voltage("Analog VCC", 2, 34, 34)); // AVCC
              v.Add(new Voltage("+3.3V", 3, 34, 34)); // +3.3V
              v.Add(new Voltage("+5V", 4, 20, 10)); // +5V
              v.Add(new Voltage("+1.05 Standby", 5, 0, 1)); // +1.05V_ALW
              v.Add(new Voltage("Voltage #4", 6, 0, 1)); // VIN4
              v.Add(new Voltage("+3V Standby", 7, 34, 34)); // +3VSB
              v.Add(new Voltage("CMOS Battery", 8, 34, 34)); // VBAT
              v.Add(new Voltage("CPU Termination", 9, 1, 1)); // VTT
              v.Add(new Voltage("SoC", 10, 1, 1)); // VDDCR_SOC
              v.Add(new Voltage("Voltage #6", 11, 34, 34, 0)); // VIN6
              v.Add(new Voltage("Voltage #2", 12)); // VIN2
              v.Add(new Voltage("+1.8V", 13, 10, 10, 0)); // +1.8V
              v.Add(new Voltage("Voltage #7", 14, 0, 1, 0)); // VIN7
              v.Add(new Voltage("Voltage #9", 15)); // VIN9

              // Temperatures
              t.Add(new Temperature("CPU Socket", 0)); // CPUTIN
              t.Add(new Temperature("Motherboard", 1)); // SYSTIN
              t.Add(new Temperature("Auxiliary #0", 2)); // AUXTIN0
              t.Add(new Temperature("Auxiliary #1", 3)); // AUXTIN1
              t.Add(new Temperature("Thermistor Sensor #1", 4)); // AUXTIN2 (Thermistor Sensor1)
              t.Add(new Temperature("Thermistor Sensor #2", 5)); // AUXTIN3 (Thermistor Sensor2)
              t.Add(new Temperature("Auxiliary #4", 6)); // AUXTIN4
              t.Add(new Temperature("Thermistor Sensor #3", 7)); // AUXTIN5 (Thermistor Sensor3)
              t.Add(new Temperature("CPU Core", 8)); // SMBUSMASTER0 (CPU Core)
              t.Add(new Temperature("CPU (PECI)", 9)); // CPU (PECI)
              t.Add(new Temperature("Virtual", 10)); // VIRTUAL_TEMP

              // Fans
              f.Add(new Fan("Chassis Fan #1", 0)); // CHA_FAN1
              f.Add(new Fan("CPU Fan #1", 1)); // CPU_FAN1
              f.Add(new Fan("CPU Fan #2", 2)); // CPU_FAN2
              f.Add(new Fan("AIO Pump", 3)); // AIO_PUMP
              f.Add(new Fan("Water Pump", 4)); // W_PUMP
              f.Add(new Fan("Chassis Fan #2", 5)); // CHA_FAN2
              f.Add(new Fan("Chassis Fan #3", 6)); // CHA_FAN3

              // Controls
              c.Add(new Ctrl("Chassis Fan #1", 0)); // CHA_FAN1
              c.Add(new Ctrl("CPU Fan #1", 1)); // CPU_FAN1
              c.Add(new Ctrl("CPU Fan #2", 2)); // CPU_FAN2
              c.Add(new Ctrl("AIO Pump", 3)); // AIO_PUMP
              c.Add(new Ctrl("Water Pump", 4)); // W_PUMP
              c.Add(new Ctrl("Chassis Fan #2", 5)); // CHA_FAN2
              c.Add(new Ctrl("Chassis Fan #3", 6)); // CHA_FAN3
              break;

            case Model.B650M_HDV_M_2: //NCT6796D-S
              v.Add(new Voltage("Vcore", 0)); // CPU Core Voltage
              v.Add(new Voltage("+12V", 1, 56, 10)); // +12V
              v.Add(new Voltage("Analog VCC", 2, 34, 34)); // AVCC
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+5V", 4, 20, 10));
              v.Add(new Voltage("+1.05V Standby", 5, 0, 1)); // +1.05V_ALW
              v.Add(new Voltage("Voltage #7", 6, 0, 1)); // VIN4
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9, 1, 1)); // VTT
              v.Add(new Voltage("CPU NB/SoC", 10, 1, 1)); // VDDCR_SOC
              v.Add(new Voltage("CPU Misc", 11, 34, 34)); // VDD_MISC
              v.Add(new Voltage("Voltage #13", 12, 0, 1)); // VIN2
              v.Add(new Voltage("+1.8V", 13, 10, 10));
              v.Add(new Voltage("CPU VDDIO", 14, 0, 1)); // VDDIO
              v.Add(new Voltage("VIN9", 15, 0, 1));
              // These volates are displayed in HwInfo, but there are only 16 voltage registers currenty defined
              // They sit at registers 0x470, 0x471
              //v.Add(new Voltage("VHIF", 16, 34, 34));
              //v.Add(new Voltage("Voltage #18", 17, 0, 1)); // VIN10

              t.Add(new Temperature("CPU Socket", 0)); // CPUTIN
              t.Add(new Temperature("Motherboard", 1)); // SYSTIN
              t.Add(new Temperature("Auxiliary #0", 2)); // AUXTIN0
              t.Add(new Temperature("Auxiliary #1", 3)); // AUXTIN1
              t.Add(new Temperature("T Sensor #1", 4)); // AUXTIN2 (T_SEN1)
              t.Add(new Temperature("T Sensor #2", 5)); // AUXTIN3 (T_SEN2)
              t.Add(new Temperature("Auxiliary #4", 6)); // AUXTIN4
              t.Add(new Temperature("T Sensor #3", 7)); // AUXTIN5 (T_SEN3)
              t.Add(new Temperature("CPU Core", 8)); // SMBUSMASTER0 (CPU Core)
              t.Add(new Temperature("CPU (PECI)", 9)); // CPU (PECI)
              t.Add(new Temperature("Virtual", 10)); // VIRTUAL_TEMP

              f.Add(new Fan("Chassis Fan #1", 0));
              f.Add(new Fan("CPU Fan #1", 1)); // CPU1
              f.Add(new Fan("CPU Fan #2", 2));
              f.Add(new Fan("AIO Pump", 3));
              f.Add(new Fan("Chassis Fan #2", 4)); // Chassis2
              f.Add(new Fan("Fan #6", 5));
              f.Add(new Fan("Chassis Fan #3", 6));

              c.Add(new Ctrl("Chassis Fan #1", 0));
              c.Add(new Ctrl("CPU Fan #1", 1));
              c.Add(new Ctrl("CPU Fan #2", 2));
              c.Add(new Ctrl("AIO Pump", 3));
              c.Add(new Ctrl("Chassis Fan #2", 4));
              c.Add(new Ctrl("Fan #6", 5));
              c.Add(new Ctrl("Chassis Fan #3", 6));
              break;

            default:
              v.Add(new Voltage("Vcore", 0, 10, 10));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("Voltage #11", 10, true));
              v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("Voltage #13", 12, true));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));
              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("Temperature #1", 1));
              t.Add(new Temperature("Temperature #2", 2));
              t.Add(new Temperature("Temperature #3", 3));
              t.Add(new Temperature("Temperature #4", 4));
              t.Add(new Temperature("Temperature #5", 5));
              t.Add(new Temperature("Temperature #6", 6));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;
          }

          break;
        case Manufacturer.ASUS:
          string[] fanControlNames;
          switch (model) {
            case Model.P8Z77_V: // NCT6779D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("Voltage #11", 10, true));
              v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("Voltage #13", 12, true));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));
              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("Auxiliary", 1));
              t.Add(new Temperature("Motherboard", 2));
              f.Add(new Fan("Chassis Fan #1", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Chassis Fan #2", 2));
              f.Add(new Fan("Chassis Fan #3", 3));
              c.Add(new Ctrl("Chassis Fan #1", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("Chassis Fan #2", 2));
              c.Add(new Ctrl("Chassis Fan #3", 3));

              break;

            case Model.ROG_MAXIMUS_X_APEX: // NCT6793D
              v.Add(new Voltage("Vcore", 0, 2, 2));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("CPU Graphics", 6, 2, 2));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("DIMM", 10, 1, 1));
              v.Add(new Voltage("CPU System Agent", 11));
              v.Add(new Voltage("PCH Core", 12));
              v.Add(new Voltage("Phase Locked Loop", 13));
              v.Add(new Voltage("CPU VCCIO/IMC", 14));
              t.Add(new Temperature("CPU (PECI)", 0));
              t.Add(new Temperature("T2", 1));
              t.Add(new Temperature("T1", 2));
              t.Add(new Temperature("CPU", 3));
              t.Add(new Temperature("PCH", 4));
              t.Add(new Temperature("Temperature #4", 5));
              t.Add(new Temperature("Temperature #5", 6));
              f.Add(new Fan("Chassis Fan #1", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Chassis Fan #2", 2));
              f.Add(new Fan("Chassis Fan #3", 3));
              f.Add(new Fan("AIO Pump", 4));
              c.Add(new Ctrl("Chassis Fan #1", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("Chassis Fan #2", 2));
              c.Add(new Ctrl("Chassis Fan #3", 3));
              c.Add(new Ctrl("AIO Pump", 4));

              break;

            case Model.Z170_A: //NCT6793D
              v.Add(new Voltage("Vcore", 0, 2, 2));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("Voltage #6", 5, 0, 1, 0, true));
              v.Add(new Voltage("CPU Graphics", 6, 2, 2));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("DIMM", 10, 1, 1));
              v.Add(new Voltage("CPU System Agent", 11));
              v.Add(new Voltage("PCH Core", 12));
              v.Add(new Voltage("Phase Locked Loop", 13));
              v.Add(new Voltage("CPU VCCIO/IMC", 14));
              t.Add(new Temperature("CPU (PECI)", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("CPU", 3));
              t.Add(new Temperature("PCH", 4));
              t.Add(new Temperature("Temperature #4", 5));
              t.Add(new Temperature("Temperature #5", 6));

              // CPU Fan Optional uses the same fancontrol as CPU Fan.
              // Water Pump speed can only be read from the EC.
              string[] fanNames = ["Chassis Fan 1", "CPU Fan", "Chassis Fan 2", "Chassis Fan 3", "Chassis Fan 4", "CPU Fan Optional"];
              fanControlNames = ["Chassis Fan 1", "CPU Fan", "Chassis Fan 2", "Chassis Fan 3", "Chassis Fan 4", "Water Pump"];

              for (int i = 0; i < fanNames.Length; i++)
                f.Add(new Fan(fanNames[i], i));

              for (int i = 0; i < fanControlNames.Length; i++)
                c.Add(new Ctrl(fanControlNames[i], i));

              break;

            case Model.B150M_C: //NCT6791D
            case Model.B150M_C_D3: //NCT6791D
              v.Add(new Voltage("Vcore", 0, 2, 2));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              //v.Add(new Voltage("Voltage #6", 5, 0, 1, 0, true));
              //v.Add(new Voltage("CPU Graphics", 6, 2, 2));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("PCH", 9));
              //v.Add(new Voltage("DIMM", 10, 1, 1));
              //v.Add(new Voltage("CPU System Agent", 11));
              //v.Add(new Voltage("PCH Core", 12));
              //v.Add(new Voltage("Phase Locked Loop", 13));
              //v.Add(new Voltage("CPU VCCIO/IMC", 14));

              t.Add(new Temperature("CPU (PECI)", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Motherboard", 2));

              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Chassis Fan #1", 0));
              f.Add(new Fan("Chassis Fan #2", 2));

              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("System Fan #1", 0));
              c.Add(new Ctrl("System Fan #2", 2));

              break;

            case Model.TUF_GAMING_X570_PLUS_WIFI: //NCT6798D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));

              t.Add(new Temperature("CPU", 22));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("Chipset", 10));

              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("CPU Optional Fan", 6));
              f.Add(new Fan("Chassis Fan #1", 0));
              f.Add(new Fan("Chassis Fan #2", 2));
              f.Add(new Fan("Chassis Fan #3", 3));
              f.Add(new Fan("Chipset Fan", 4));
              f.Add(new Fan("AIO Pump", 5));

              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("CPU Optional Fan", 6));
              c.Add(new Ctrl("Chassis Fan #1", 0));
              c.Add(new Ctrl("Chassis Fan #2", 2));
              c.Add(new Ctrl("Chassis Fan #3", 3));
              c.Add(new Ctrl("Chipset Fan", 4));
              c.Add(new Ctrl("AIO Pump", 5));

              break;
            case Model.TUF_GAMING_B550M_PLUS_WIFI: //NCT6798D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("Voltage #11", 10, true));
              v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("Voltage #13", 12, true));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));
              t.Add(new Temperature("PECI 0", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("System", 2));
              t.Add(new Temperature("AUX 0", 3));
              t.Add(new Temperature("AUX 1", 4));
              t.Add(new Temperature("AUX 2", 5));
              t.Add(new Temperature("AUX 3", 6));
              t.Add(new Temperature("AUX 4", 7));
              t.Add(new Temperature("SMBus 0", 8));
              t.Add(new Temperature("SMBus 1", 9));
              t.Add(new Temperature("PECI 1", 10));
              t.Add(new Temperature("PCH Chip CPU Max", 11));
              t.Add(new Temperature("PCH Chip", 12));
              t.Add(new Temperature("PCH CPU", 13));
              t.Add(new Temperature("PCH MCH", 14));
              t.Add(new Temperature("Agent 0 DIMM 0", 15));
              t.Add(new Temperature("Agent 0 DIMM 1", 16));
              t.Add(new Temperature("Agent 1 DIMM 0", 17));
              t.Add(new Temperature("Agent 1 DIMM 1", 18));
              t.Add(new Temperature("Device 0", 19));
              t.Add(new Temperature("Device 1", 20));
              t.Add(new Temperature("PECI 0 Calibrated", 21));
              t.Add(new Temperature("PECI 1 Calibrated", 22));
              t.Add(new Temperature("Virtual", 23));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.TUF_GAMING_B760M_PLUS_WIFI_D4: //NCT6798D
              v.Add(new Voltage("Vcore", 0, 15, 136));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("VTT", 9, 1, 1));
              v.Add(new Voltage("DRAM", 10, 1, 1));
              v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("Voltage #13", 12, true));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));
              v.Add(new Voltage("Voltage #16", 15, true));
              v.Add(new Voltage("Voltage #17", 16, true));
              t.Add(new Temperature("CPU Package", 0));
              t.Add(new Temperature("Temperature #2", 1));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("Temperature #4", 3));
              t.Add(new Temperature("CPU", 23));

              fanControlNames = ["Chassis Fan 1", "CPU Fan", "CPU Optional Fan", "Chassis Fan 2", "Chassis Fan 3", "AIO Pump"];
              System.Diagnostics.Debug.Assert(fanControlNames.Length == superIO.Fans.Length,
                              $"Expected {fanControlNames.Length} fan register in the SuperIO chip");

              System.Diagnostics.Debug.Assert(superIO.Fans.Length == superIO.Controls.Length,
                              "Expected counts of cans controls and fan speed registers to be equal");

              for (int i = 0; i < fanControlNames.Length; i++)
                f.Add(new Fan(fanControlNames[i], i));

              for (int i = 0; i < fanControlNames.Length; i++)
                c.Add(new Ctrl(fanControlNames[i], i));

              break;

            case Model.ROG_CROSSHAIR_VIII_HERO: // NCT6798D
            case Model.ROG_CROSSHAIR_VIII_HERO_WIFI: // NCT6798D
            case Model.ROG_CROSSHAIR_VIII_DARK_HERO: // NCT6798D
            case Model.ROG_CROSSHAIR_VIII_FORMULA: // NCT6798D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("CPU SoC", 6));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("Voltage #11", 10, true));
              v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("Voltage #13", 12, true));
              v.Add(new Voltage("DIMM", 13));
              v.Add(new Voltage("Voltage #15", 14, true));
              t.Add(new Temperature("PECI 0", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("AUX 0", 3));
              t.Add(new Temperature("AUX 1", 4));
              t.Add(new Temperature("AUX 2", 5));
              t.Add(new Temperature("AUX 3", 6));
              t.Add(new Temperature("AUX 4", 7));
              t.Add(new Temperature("SMBus 0", 8));
              t.Add(new Temperature("SMBus 1", 9));
              t.Add(new Temperature("PECI 1", 10));
              t.Add(new Temperature("PCH Chip CPU Max", 11));
              t.Add(new Temperature("PCH Chip", 12));
              t.Add(new Temperature("PCH CPU", 13));
              t.Add(new Temperature("PCH MCH", 14));
              t.Add(new Temperature("Agent 0 DIMM 0", 15));
              t.Add(new Temperature("Agent 0 DIMM 1", 16));
              t.Add(new Temperature("Agent 1 DIMM 0", 17));
              t.Add(new Temperature("Agent 1 DIMM 1", 18));
              t.Add(new Temperature("Device 0", 19));
              t.Add(new Temperature("Device 1", 20));
              t.Add(new Temperature("PECI 0 Calibrated", 21));
              t.Add(new Temperature("PECI 1 Calibrated", 22));
              t.Add(new Temperature("Virtual", 23));

              fanControlNames = ["Chassis Fan 1", "CPU Fan", "Chassis Fan 2", "Chassis Fan 3", "High Amp Fan", "Waterpump", "AIO Pump"];
              System.Diagnostics.Debug.Assert(fanControlNames.Length == superIO.Fans.Length,
                              $"Expected {fanControlNames.Length} fan register in the SuperIO chip");

              System.Diagnostics.Debug.Assert(superIO.Fans.Length == superIO.Controls.Length,
                              "Expected counts of cans controls and fan speed registers to be equal");

              for (int i = 0; i < fanControlNames.Length; i++)
                f.Add(new Fan(fanControlNames[i], i));

              for (int i = 0; i < fanControlNames.Length; i++)
                c.Add(new Ctrl(fanControlNames[i], i));

              break;

            case Model.ROG_MAXIMUS_XI_FORMULA: //NC6798D
            case Model.ROG_MAXIMUS_XI_HERO: //NCT6798D, same fan header layout as the XI Formula
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("VIN8", 5));
              v.Add(new Voltage("CPU Graphics", 6));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9, 1, 1));
              v.Add(new Voltage("DIMM", 10));
              v.Add(new Voltage("CPU VCCIO", 11, 1, 1));
              v.Add(new Voltage("PCH Core", 12));
              v.Add(new Voltage("Phase Locked Loop", 13));
              v.Add(new Voltage("CPU System Agent", 14));

              t.Add(new Temperature("Motherboard", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("CPU (Weighted)", 6));
              t.Add(new Temperature("CPU (PECI)", 7));
              t.Add(new Temperature("CPU", 8));

              fanControlNames = ["Chassis Fan 1", "CPU Fan", "Chassis Fan 2", "Chassis Fan 3", "High Amp Fan", "Water Pump+", "AIO Pump"];
              System.Diagnostics.Debug.Assert(fanControlNames.Length == superIO.Fans.Length,
                              $"Expected {fanControlNames.Length} fan register in the SuperIO chip");

              System.Diagnostics.Debug.Assert(superIO.Fans.Length == superIO.Controls.Length,
                              "Expected counts of cans controls and fan speed registers to be equal");

              for (int i = 0; i < fanControlNames.Length; i++)
                f.Add(new Fan(fanControlNames[i], i));

              for (int i = 0; i < fanControlNames.Length; i++)
                c.Add(new Ctrl(fanControlNames[i], i));

              break;

            case Model.ROG_MAXIMUS_XII_Z490_FORMULA: //NCT6798D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("3VCC", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("IVR Atom L2 Cluster #1", 5));
              v.Add(new Voltage("Voltage #7", 6));
              v.Add(new Voltage("3VSB", 7, 34, 34));
              v.Add(new Voltage("VBat", 8, 34, 34));
              v.Add(new Voltage("VTT", 9, 1, 1));
              v.Add(new Voltage("Voltage #11", 10));
              v.Add(new Voltage("IVR Atom L2 Cluster #0", 11, 1, 1));
              v.Add(new Voltage("PCH", 12));
              v.Add(new Voltage("Voltage #14", 13));
              v.Add(new Voltage("Voltage #15", 14));

              t.Add(new Temperature("Temperature #1", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("Temperature #4", 4));
              t.Add(new Temperature("Temperature #5", 5));
              t.Add(new Temperature("Temperature #6", 6));
              t.Add(new Temperature("Temperature #7", 7));
              t.Add(new Temperature("PCH", 12));
              t.Add(new Temperature("Temperature #9", 21));

              fanControlNames = ["Chassis Fan 1", "CPU Fan", "Chassis Fan 2", "Chassis Fan 3", "Chassis Fan 4", "Waterpump", "AIO Pump"];

              System.Diagnostics.Debug.Assert(fanControlNames.Length == superIO.Fans.Length,
                              $"Expected {fanControlNames.Length} fan register in the SuperIO chip");

              System.Diagnostics.Debug.Assert(superIO.Fans.Length == superIO.Controls.Length,
                              "Expected counts of cans controls and fan speed registers to be equal");

              for (int i = 0; i < fanControlNames.Length; i++)
                f.Add(new Fan(fanControlNames[i], i));

              for (int i = 0; i < fanControlNames.Length; i++)
                c.Add(new Ctrl(fanControlNames[i], i));

              break;

            case Model.ROG_MAXIMUS_X_HERO_WIFI_AC: //NCT6793D
              v.Add(new Voltage("Vcore", 0, 2, 2));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("CPU Graphics", 6, 2, 2));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("DIMM", 10, 1, 1));
              v.Add(new Voltage("CPU System Agent", 11));
              v.Add(new Voltage("PCH Core", 12));
              v.Add(new Voltage("Phase Locked Loop", 13));
              v.Add(new Voltage("CPU VCCIO/IMC", 14));
              t.Add(new Temperature("CPU (PECI)", 0));
              t.Add(new Temperature("T2", 1));
              t.Add(new Temperature("Motherboard", 2)); //Verified via BIOS and HWinfo. HWinfo had T1 and Motherboard, but thye were the same.
              t.Add(new Temperature("Temperature #3", 4));
              t.Add(new Temperature("Temperature #4", 5));
              t.Add(new Temperature("Temperature #5", 6));

              // note: CPU_Opt, W_Pump+, EXT_FAN 1 & 2 are on the ASUS EC controller. Together with VRM og PCH temperatures. And additional voltages and power
              fanControlNames = ["Chassis Fan 1", "CPU Fan", "Chassis Fan 2", "Chassis Fan 3", "AIO Pump", "HAMP"];

              for (int i = 0; i < fanControlNames.Length; i++)
                f.Add(new Fan(fanControlNames[i], i));

              for (int i = 0; i < fanControlNames.Length; i++)
                c.Add(new Ctrl(fanControlNames[i], i));

              break;

            case Model.ROG_MAXIMUS_Z690_FORMULA: //NCT6798D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("3VCC", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("IVR Atom L2 Cluster #1", 5));
              v.Add(new Voltage("Voltage #7", 6));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9, 1, 1));
              v.Add(new Voltage("Voltage #10", 10));
              v.Add(new Voltage("IVR Atom L2 Cluster #0", 11, 1, 1));
              v.Add(new Voltage("PCH", 12));
              v.Add(new Voltage("Voltage #14", 13));
              v.Add(new Voltage("Voltage #15", 14));

              t.Add(new Temperature("Temperature #1", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("Temperature #4", 4));
              t.Add(new Temperature("Temperature #5", 5));
              t.Add(new Temperature("Temperature #6", 6));
              t.Add(new Temperature("Temperature #7", 7));
              t.Add(new Temperature("PCH", 12));
              t.Add(new Temperature("Temperature #9", 21));

              fanControlNames = ["Chassis Fan 1", "CPU Fan", "Chassis Fan 2", "Chassis Fan 3", "Chassis Fan 4", "Waterpump", "AIO Pump"];

              System.Diagnostics.Debug.Assert(fanControlNames.Length == superIO.Fans.Length,
                              $"Expected {fanControlNames.Length} fan register in the SuperIO chip");

              System.Diagnostics.Debug.Assert(superIO.Fans.Length == superIO.Controls.Length,
                              "Expected counts of cans controls and fan speed registers to be equal");

              for (int i = 0; i < fanControlNames.Length; i++)
                f.Add(new Fan(fanControlNames[i], i));

              for (int i = 0; i < fanControlNames.Length; i++)
                c.Add(new Ctrl(fanControlNames[i], i));

              break;

            case Model.ROG_MAXIMUS_Z690_HERO: //NCT6798D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("3VCC", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("IVR Atom L2 Cluster #1", 5));
              v.Add(new Voltage("Voltage #7", 6));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9, 1, 1));
              v.Add(new Voltage("Voltage #11", 10));
              v.Add(new Voltage("IVR Atom L2 Cluster #0", 11, 1, 1));
              v.Add(new Voltage("PCH", 12));
              v.Add(new Voltage("Voltage #14 ", 13));
              v.Add(new Voltage("Voltage #15", 14));

              t.Add(new Temperature("CPU Package", 0)); // Matches CPU Package in HWinfo & Armoury Crate.
              t.Add(new Temperature("CPU (Weighted)", 1)); // Unsure about this one. HWinfo & Armoury Crate doesn't have anything that match my values. Varies from 34 (idle) to 42C (under load). Hwinfo is 31-32C for same.

              t.Add(new Temperature("Motherboard", 2)); // Matches MB in HWinfo & Armoury Crate.
              //t.Add(new Temperature("Temperature #4", 4));  // Constant at 15C
              //t.Add(new Temperature("Temperature #5", 5));  // Varies from 15C to 123C. Probably bogus
              //t.Add(new Temperature("Temperature #6", 6));  // Constant at 32C
              //t.Add(new Temperature("Temperature #7", 7));  // Varies from 14C to 124C. Probably bogus
              t.Add(new Temperature("PCH", 12)); // Chipset. Match HWinfo & Armoury Crate
              t.Add(new Temperature("CPU", 21)); // Matches CPU in HWinfo & Armoury Crate.

              // note that CPU Opt Fan is on the ASUS EC controller. Together with VRM, Temperature Sensor, WaterIn, WaterOut and WaterFlow + additional sensors.
              fanControlNames = ["Chassis Fan 1", "CPU Fan", "Chassis Fan 2", "Chassis Fan 3", "Chassis Fan 4", "Waterpump", "AIO Pump"];

              System.Diagnostics.Debug.Assert(fanControlNames.Length == superIO.Fans.Length,
                              $"Expected {fanControlNames.Length} fan register in the SuperIO chip");

              System.Diagnostics.Debug.Assert(superIO.Fans.Length == superIO.Controls.Length,
                              "Expected counts of cans controls and fan speed registers to be equal");

              for (int i = 0; i < fanControlNames.Length; i++)
                f.Add(new Fan(fanControlNames[i], i));

              for (int i = 0; i < fanControlNames.Length; i++)
                c.Add(new Ctrl(fanControlNames[i], i));

              break;

            case Model.ROG_MAXIMUS_Z690_EXTREME_GLACIAL: //NCT6798D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("3VCC", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("IVR Atom L2 Cluster #1", 5));
              v.Add(new Voltage("Voltage #7", 6));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9, 1, 1));
              v.Add(new Voltage("Voltage #11", 10));
              v.Add(new Voltage("IVR Atom L2 Cluster #0", 11, 1, 1));
              v.Add(new Voltage("PCH", 12));
              v.Add(new Voltage("Voltage #14", 13));
              v.Add(new Voltage("Voltage #15", 14));

              t.Add(new Temperature("Temperature #1", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Motherboard", 2));
              //t.Add(new Temperature("Temperature 03", 3));
              t.Add(new Temperature("Temperature #4", 4));
              t.Add(new Temperature("Temperature #5", 5));
              t.Add(new Temperature("Temperature #6", 6));
              t.Add(new Temperature("Temperature #7", 7));
              t.Add(new Temperature("PCH", 12));
              t.Add(new Temperature("Temperature #9", 21));

              fanControlNames = ["Chassis Fan 1", "CPU Fan", "Radiator Fan 1", "Radiator Fan 2", "Chassis Fan 2", "Water Pump 1", "Water Pump 2"];
              System.Diagnostics.Debug.Assert(fanControlNames.Length == superIO.Fans.Length,
                              $"Expected {fanControlNames.Length} fan register in the SuperIO chip");

              System.Diagnostics.Debug.Assert(superIO.Fans.Length == superIO.Controls.Length,
                              "Expected counts of fan controls and fan speed registers to be equal");

              for (int i = 0; i < fanControlNames.Length; i++)
                f.Add(new Fan(fanControlNames[i], i));

              for (int i = 0; i < fanControlNames.Length; i++)
                c.Add(new Ctrl(fanControlNames[i], i));

              break;

            case Model.ROG_MAXIMUS_Z790_HERO: //NCT6798D
              t.Add(new Temperature("CPU Package", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Motherboard", 2));
              //t.Add(new Temperature("Temperature #3", 3));
              //t.Add(new Temperature("Temperature #4", 4));
              //t.Add(new Temperature("Temperature #5", 5));
              //t.Add(new Temperature("Temperature #6", 6));
              //t.Add(new Temperature("Temperature #7", 7));
              t.Add(new Temperature("Temperature #8", 8));
              t.Add(new Temperature("Temperature #9", 9));
              t.Add(new Temperature("Temperature #10", 10));
              t.Add(new Temperature("Temperature #11", 11));
              t.Add(new Temperature("Temperature #12", 12));
              t.Add(new Temperature("Chipset", 13));
              t.Add(new Temperature("Temperature #14", 14));
              t.Add(new Temperature("Temperature #15", 15));
              t.Add(new Temperature("Temperature #16", 16));
              t.Add(new Temperature("Temperature #17", 17));
              t.Add(new Temperature("Temperature #18", 18));
              t.Add(new Temperature("Temperature #19", 19));
              t.Add(new Temperature("Temperature #20", 20));
              t.Add(new Temperature("Temperature #21", 21));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.ROG_MAXIMUS_Z790_DARK_HERO: //NCT6798D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("3VCC", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("IVR Atom L2 Cluster #1", 5));
              v.Add(new Voltage("Voltage #6", 6));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9, 1, 1));
              v.Add(new Voltage("Voltage #11", 10, 1, 1));
              v.Add(new Voltage("IVR Atom L2 Cluster #0", 11, 1, 1));
              v.Add(new Voltage("PCH", 12));
              v.Add(new Voltage("CPU System Agent", 13, 1, 1));
              v.Add(new Voltage("CPU Input Auxiliary", 14, 1, 1));
              v.Add(new Voltage("Voltage #15", 15));

              t.Add(new Temperature("CPU Package", 0));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("Chipset", 12));
              t.Add(new Temperature("PCH", 13));
              t.Add(new Temperature("CPU", 22));

              f.Add(new Fan("Chassis Fan #1", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Chassis Fan #2", 2));
              f.Add(new Fan("Chassis Fan #3", 3));
              f.Add(new Fan("Chassis Fan #4", 4));
              f.Add(new Fan("Water Pump", 5));
              f.Add(new Fan("AIO Pump", 6));

              c.Add(new Ctrl("Chassis Fan #1", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("Chassis Fan #2", 2));
              c.Add(new Ctrl("Chassis Fan #3", 3));
              c.Add(new Ctrl("Chassis Fan #4", 4));
              c.Add(new Ctrl("Water Pump", 5));
              c.Add(new Ctrl("AIO Pump", 6));

              break;

            case Model.ROG_STRIX_B760_I_GAMING_WIFI: //NCT6798D

              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("3VCC", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9, 1, 1));
              v.Add(new Voltage("IMC VDD", 10, 1, 1));
              v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("Voltage #13", 12, true));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));
              v.Add(new Voltage("Voltage #16", 15, true));

              t.Add(new Temperature("CPU Package", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("VRM", 3));
              t.Add(new Temperature("Thermistor Sensor", 8));
              t.Add(new Temperature("PCH", 13));
              t.Add(new Temperature("CPU Calibrated", 22));

              f.Add(new Fan("Chassis Fan", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("AIO Pump", 5));

              c.Add(new Ctrl("Chassis Fan", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("AIO Pump", 5));

              break;

            case Model.ROG_STRIX_Z790_E_GAMING_WIFI_II: //NCT6798D

              t.Add(new Temperature("CPU Package", 0));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("Chipset", 12));
              t.Add(new Temperature("PCH", 13));
              t.Add(new Temperature("CPU", 22));

              f.Add(new Fan("Chassis Fan #1", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Chassis Fan #2", 2));
              f.Add(new Fan("Chassis Fan #3", 3));
              f.Add(new Fan("Chassis Fan #4", 4));
              f.Add(new Fan("Chassis FAN #5", 5));
              f.Add(new Fan("AIO Pump", 6));

              c.Add(new Ctrl("Chassis Fan #1", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("Chassis Fan #2", 2));
              c.Add(new Ctrl("Chassis Fan #3", 3));
              c.Add(new Ctrl("Chassis Fan #4", 4));
              c.Add(new Ctrl("Chassis Fan #5", 5));
              c.Add(new Ctrl("AIO Pump", 6));

              break;

            case Model.ROG_STRIX_B550_I_GAMING: //NCT6798D
              v.Add(new Voltage("Vcore", 0, 10, 10));
              v.Add(new Voltage("+5V", 1, 4, 1)); //Probably not updating properly
              v.Add(new Voltage("AVCC", 2, 10, 10));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1)); //Probably not updating properly
              //v.Add(new Voltage("#Unused #5", 5, 0, 1, 0, true));
              //v.Add(new Voltage("#Unused #6", 6, 0, 1, 0, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));

              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("PCH Chip CPU Max", 11));
              t.Add(new Temperature("PCH Chip", 12));
              t.Add(new Temperature("PCH CPU", 13));
              t.Add(new Temperature("PCH MCH", 14));
              t.Add(new Temperature("Agent 0 DIMM 0", 15));
              //t.Add(new Temperature("Agent 0 DIMM 1", 16));
              t.Add(new Temperature("Agent 1 DIMM 0", 17));
              //t.Add(new Temperature("Agent 1 DIMM 1", 18));
              t.Add(new Temperature("Device 0", 19));
              t.Add(new Temperature("Device 1", 20));
              t.Add(new Temperature("PECI 0 Calibrated", 21));
              t.Add(new Temperature("PECI 1 Calibrated", 22));
              t.Add(new Temperature("Virtual", 23));

              for (int i = 0; i < superIO.Fans.Length; i++) {
                switch (i) {
                  case 0:
                    f.Add(new Fan("Chassis Fan", 0));
                    break;
                  case 1:
                    f.Add(new Fan("CPU Fan", 1));
                    break;
                  case 4:
                    f.Add(new Fan("AIO Pump", 4));
                    break;
                }
              }

              for (int i = 0; i < superIO.Controls.Length; i++) {
                switch (i) {
                  case 0:
                    c.Add(new Ctrl("Chassis Fan", 0));
                    break;
                  case 1:
                    c.Add(new Ctrl("CPU Fan", 1));
                    break;
                  case 4:
                    c.Add(new Ctrl("AIO Pump", 4));
                    break;
                }
              }

              break;

            case Model.ROG_ZENITH_II_EXTREME: // NCT6798D
              // Voltage = value + (value - Vf) * Ri / Rf.
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 6, 1));
              v.Add(new Voltage("DIMM C/D", 11, 10, 10));
              v.Add(new Voltage("DIMM A/B", 13));
              v.Add(new Voltage("Phase Locked Loop", 14));

              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("Temperature #3", 3));
              t.Add(new Temperature("Temperature #4", 4));
              t.Add(new Temperature("Temperature #5", 5));
              t.Add(new Temperature("Temperature #6", 6));
              t.Add(new Temperature("Temperature #7", 7));
              t.Add(new Temperature("Temperature #21", 21));

              for (int i = 0; i < superIO.Fans.Length; i++) {
                switch (i) {
                  case 0:
                    f.Add(new Fan("Chassis Fan", 0));
                    break;
                  case 1:
                    f.Add(new Fan("CPU Fan", 1));
                    break;
                  case 2:
                    f.Add(new Fan("CPU Optional Fan", 2));
                    break;
                  case 4:
                    f.Add(new Fan("AIO Pump", 4));
                    break;
                }
              }

              for (int i = 0; i < superIO.Controls.Length; i++) {
                switch (i) {
                  case 0:
                    c.Add(new Ctrl("Chassis Fan", 0));
                    break;
                  case 1:
                    c.Add(new Ctrl("CPU Fan", 1));
                    break;
                  case 2:
                    c.Add(new Ctrl("CPU Optional Fan", 2));
                    break;
                  case 4:
                    c.Add(new Ctrl("AIO Pump", 4));
                    break;
                }
              }

              break;

            case Model.ROG_STRIX_X570_I_GAMING: //NCT6798D
              v.Add(new Voltage("Vcore", 0, 10, 10));
              v.Add(new Voltage("+5V", 1, 4, 1)); //Probably not updating properly
              v.Add(new Voltage("AVCC", 2, 10, 10));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1)); //Probably not updating properly
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("Temperature #3", 3));
              t.Add(new Temperature("Temperature #4", 4));
              t.Add(new Temperature("Temperature #5", 5));
              t.Add(new Temperature("Temperature #6", 6));
              t.Add(new Temperature("Temperature #7", 7));
              t.Add(new Temperature("Temperature #21", 21));

              for (int i = 0; i < superIO.Fans.Length; i++) {
                switch (i) {
                  case 0:
                    f.Add(new Fan("Chassis Fan", 0));
                    break;
                  case 1:
                    f.Add(new Fan("CPU Fan", 1));
                    break;
                  case 4:
                    f.Add(new Fan("AIO Pump", 4));
                    break;
                }
              }

              for (int i = 0; i < superIO.Controls.Length; i++) {
                switch (i) {
                  case 0:
                    c.Add(new Ctrl("Chassis Fan", 0));
                    break;
                  case 1:
                    c.Add(new Ctrl("CPU Fan", 1));
                    break;
                  case 4:
                    c.Add(new Ctrl("AIO Pump", 4));
                    break;
                }
              }

              break;

            case Model.ROG_STRIX_B550_F_GAMING_WIFI: // NCT6798D-R
              v.Add(new Voltage("Vcore", 0, 2, 2));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("Voltage #11", 10, true));
              v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("Voltage #13", 12, true));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));
              t.Add(new Temperature("CPU Core", 0));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.PRIME_B650_PLUS: // NCT6799D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("CPU VDDIO Memory", 10, 1, 1));

              t.Add(new Temperature("CPU", 22));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("CPU Package", 3));

              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("CPU Optional Fan", 4));
              f.Add(new Fan("Chassis Fan #1", 0));
              f.Add(new Fan("Chassis Fan #2", 2));
              f.Add(new Fan("Chassis Fan #3", 3));
              f.Add(new Fan("AIO Pump", 5));

              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("Chassis Fan #1", 0));
              c.Add(new Ctrl("Chassis Fan #2", 2));
              c.Add(new Ctrl("Chassis Fan #3", 3));
              c.Add(new Ctrl("AIO Pump", 5));

              break;

            case Model.ROG_CROSSHAIR_X670E_GENE: // NCT6799D
            case Model.ROG_CROSSHAIR_X670E_HERO:
              v.Add(new Voltage("Vcore", 0, 2, 2)); // This is wrong
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9)); // This is wrong
              v.Add(new Voltage("Voltage #11", 10, true));
              v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("Voltage #13", 12, true));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));
              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("Temperature #1", 1)); // No matching temp value
              t.Add(new Temperature("Motherboard", 2)); // Matches MB in HWinfo
              t.Add(new Temperature("Temperature #3", 3)); // No matching temp value
              t.Add(new Temperature("Temperature #4", 4)); // No matching temp value
              t.Add(new Temperature("Temperature #5", 5)); // No matching temp value
              t.Add(new Temperature("Temperature #6", 6)); // No matching temp value
              t.Add(new Temperature("Temperature #7", 8)); // Matches MB in HWinfo
              t.Add(new Temperature("CPU", 22)); // Matches MB in HWinfo
              t.Add(new Temperature("Thermistor Sensor", 24));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.ROG_STRIX_X670E_A_GAMING_WIFI: // NCT6799D
            case Model.ROG_STRIX_X670E_E_GAMING_WIFI: // NCT6799D
            case Model.ROG_STRIX_X670E_F_GAMING_WIFI: // NCT6799D
              v.Add(new Voltage("Vcore", 0, 2, 2)); // This is wrong
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9)); // This is wrong
              v.Add(new Voltage("Voltage #11", 10, true));
              v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("Voltage #13", 12, true));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));
              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("VRM", 1)); // Aligned with BIOS value ROG_STRIX_X670E_E_GAMING_WIFI
              t.Add(new Temperature("Motherboard", 2)); // Aligned with Armoury Crate ROG_STRIX_X670E_E_GAMING_WIFI
              t.Add(new Temperature("Temperature #3", 3)); // No matching temp value
              t.Add(new Temperature("Temperature #4", 4)); // No matching temp value
              t.Add(new Temperature("Temperature #5", 5)); // No matching temp value
              t.Add(new Temperature("Temperature #6", 6)); // No matching temp value
              t.Add(new Temperature("Thermistor Sensor", 24)); // Aligned with Armoury Crate ROG_STRIX_X670E_E_GAMING_WIFI

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.ROG_STRIX_X870E_E_GAMING_WIFI: // NCT6701D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9, true)); // Value does not match any in hwmonnitor
              v.Add(new Voltage("CPU VDDIO Memory", 10, 1, 1));

              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("CPU", 22));

              fanControlNames = ["Chassis Fan #1", "CPU Fan", "Chassis Fan #2", "Chassis Fan #3", "Chassis Fan #4", "Chassis Fan #5", "AIO Pump"];

              System.Diagnostics.Debug.Assert(fanControlNames.Length == superIO.Fans.Length, $"Expected {fanControlNames.Length} fan register in the SuperIO chip");
              System.Diagnostics.Debug.Assert(superIO.Fans.Length == superIO.Controls.Length, "Expected counts of cans controls and fan speed registers to be equal");

              for (int i = 0; i < fanControlNames.Length; i++)
                f.Add(new Fan(fanControlNames[i], i));

              for (int i = 0; i < fanControlNames.Length; i++)
                c.Add(new Ctrl(fanControlNames[i], i));

              break;

            case Model.PROART_X670E_CREATOR_WIFI: // NCT6799D
              v.Add(new Voltage("Vcore", 0)); // This is wrong
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              //v.Add(new Voltage("CPU Termination", 9)); // This is wrong
              t.Add(new Temperature("CPU", 22));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("Thermistor Sensor", 24)); // Aligned with Armoury Crate
              t.Add(new Temperature("Temperature #1", 1)); // Unknown, Possibly VRM with 23 offset

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.PRIME_X870_P: // NCT6701D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9, 34, 34));
              v.Add(new Voltage("CPU VDDIO Memory", 10, 1, 1));
              v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("+1.8V Standby", 12, true)); // Uknown values needed for tuning, hidden for now
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));
              v.Add(new Voltage("Voltage #16", 15, true));
              // All voltage channels above 15 cannot be added?

              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("VRM", 7));
              t.Add(new Temperature("CPU", 22));

              fanControlNames = ["Chassis Fan #1", "CPU Fan", "Chassis Fan #2", "Chassis Fan #3", "CPU_OPT", "Chassis Fan #4", "AIO Pump"];

              for (int i = 0; i < fanControlNames.Length; i++)
                f.Add(new Fan(fanControlNames[i], i));

              for (int i = 0; i < fanControlNames.Length; i++)
                c.Add(new Ctrl(fanControlNames[i], i));

              break;

            case Model.ROG_STRIX_X870_I_GAMING_WIFI: // NCT6701D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4.02f, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 10.98f, 1));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("VTT", 9, 34, 34));
              v.Add(new Voltage("CPU VDDIO Memory", 10, 34, 34));
              v.Add(new Voltage("VMISC", 11, 34, 34));
              v.Add(new Voltage("1.8V Standby", 12, 7.66f, 10));

              t.Add(new Temperature("CPU", 22));
              t.Add(new Temperature("Motherboard", 2));

              f.Add(new Fan("Chassis", 0));
              f.Add(new Fan("CPU", 1));
              f.Add(new Fan("Chipset / Disk", 5));
              f.Add(new Fan("AIO Pump", 6));

              c.Add(new Ctrl("Chassis", 0));
              c.Add(new Ctrl("CPU", 1));
              c.Add(new Ctrl("Chipset / Disk", 5));
              c.Add(new Ctrl("AIO Pump", 6));

              break;

            case Model.ROG_CROSSHAIR_X870E_APEX: { // NCT6701D
                v.Add(new Voltage("Vcore", 0, 15, 136));
                v.Add(new Voltage("+5V", 1, 4, 1));
                v.Add(new Voltage("AVSB", 2, 34, 34));
                v.Add(new Voltage("+3.3V", 3, 34, 34));
                v.Add(new Voltage("+12V", 4, 11, 1));
                v.Add(new Voltage("VMISC", 5, 9, 82));
                v.Add(new Voltage("CPU SOC", 6, 9, 82));
                v.Add(new Voltage("+3V Standby", 7, 34, 34));
                v.Add(new Voltage("CMOS Battery", 8, 34, 34));
                v.Add(new Voltage("VTT", 9, 34, 34));
                v.Add(new Voltage("Chipset 0 VDD", 10, 1, 1));
                v.Add(new Voltage("Chipset 1 VDD", 11, 1, 1));
                v.Add(new Voltage("Chipset Standby", 12));
                v.Add(new Voltage("CPU VDDIO Memory", 13, 9, 82));
                v.Add(new Voltage("1.8V PLL", 14, 17, 36));

                // The following mappings only apply when FanXpert is off in Armoury Crate.
                t.Add(new Temperature("CPU Package", 26)); // CPU PACKAGE
                t.Add(new Temperature("CPU Socket", 1)); // CPUTIN
                t.Add(new Temperature("Motherboard", 2)); // SYSTIN
                t.Add(new Temperature("DIMM Thermistor", 28));

                // BIOS 1804 or above moved CPU Temp Sensor to 21
                t.Add(new Temperature("CPU", 21)); // PECI_0_CAL

                // For BIOS 1803 or older
                t.Add(new Temperature("CPU", 22)); // PECI_1_CAL

                // Add all unmapped temperature sensors
                for (int i = 0; i < superIO.Temperatures.Length; i++) {
                  // 21 and 22 are not used at the same time
                  if (i is not (1 or 2 or 21 or 22 or 26 or 28)) {
                    t.Add(new Temperature($"Temperature #{i}", i));
                  }
                }

                fanControlNames = ["Chassis Fan #1", "CPU Fan", "Chassis Fan #2", "Extra Flow Fan", "Unused", "Water Pump", "AIO Pump"];

                System.Diagnostics.Debug.Assert(fanControlNames.Length == superIO.Fans.Length, $"Expected {fanControlNames.Length} fan register in the SuperIO chip");
                System.Diagnostics.Debug.Assert(superIO.Fans.Length == superIO.Controls.Length, "Expected counts of fan controls and fan speed registers to be equal");

                for (int i = 0; i < fanControlNames.Length; i++) {
                  f.Add(new Fan(fanControlNames[i], i));
                }

                for (int i = 0; i < fanControlNames.Length; i++) {
                  c.Add(new Ctrl(fanControlNames[i], i));
                }
              }

              break;

            case Model.ROG_CROSSHAIR_X870E_HERO: // NCT6701D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9, true)); // Value does not match any in hwmonitor
              v.Add(new Voltage("CPU VDDIO Memory", 10, 1, 1));

              t.Add(new Temperature("CPU Package", 0));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("CPU", 22));

              fanControlNames = ["Chassis Fan #1", "CPU Fan", "Chassis Fan #2", "Chassis Fan #3", "Chassis Fan #4", "Water Pump", "AIO Pump"];

              System.Diagnostics.Debug.Assert(fanControlNames.Length == superIO.Fans.Length, $"Expected {fanControlNames.Length} fan register in the SuperIO chip");
              System.Diagnostics.Debug.Assert(superIO.Fans.Length == superIO.Controls.Length, "Expected counts of fan controls and fan speed registers to be equal");

              for (int i = 0; i < fanControlNames.Length; i++)
                f.Add(new Fan(fanControlNames[i], i));

              for (int i = 0; i < fanControlNames.Length; i++)
                c.Add(new Ctrl(fanControlNames[i], i));

              break;

            case Model.PROART_X870E_CREATOR_WIFI: // NCT6701D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("Voltage #11", 10, true));
              v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("Voltage #13", 12, true));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));

              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("CPU", 22));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.PROART_B760_CREATOR_D4: // NCT6798D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("3VCC", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("IVR Atom L2 Cluster #1", 5));
              v.Add(new Voltage("Voltage #7", 6));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9, 1, 1));
              v.Add(new Voltage("Voltage #11", 10));
              v.Add(new Voltage("IVR Atom L2 Cluster #0", 11, 1, 1));
              v.Add(new Voltage("PCH", 12));
              v.Add(new Voltage("Voltage #14", 13));
              v.Add(new Voltage("Voltage #15", 14));

              t.Add(new Temperature("CPU Package", 0)); // PECI_0, CPU Package
              t.Add(new Temperature("CPU", 1)); // CPUTIN, CPU
              t.Add(new Temperature("Motherboard", 2)); // SYSTIN, MOTHERBOARD
              t.Add(new Temperature("Thermistor Sensor", 8)); // TSENSOR
              t.Add(new Temperature("PCH", 13)); // PCH_CHIP_TEMP
              t.Add(new Temperature("PECI 0 Calibrated", 22)); // PECI_0_CAL, CPU

              f.Add(new Fan("Chassis Fan #1", 0)); // CHA_FAN_1
              f.Add(new Fan("CPU Fan", 1)); // CPU_FAN
              f.Add(new Fan("Chassis Fan #2", 2)); // CHA_FAN_2
              f.Add(new Fan("Chassis Fan #3", 3)); // CHA_FAN_3
              f.Add(new Fan("Chassis Fan #4", 4)); // CHA_FAN_4
              f.Add(new Fan("CPU Optional Fan", 5)); // CPU_OPT
              f.Add(new Fan("AIO Pump", 6)); // AIO_PUMP

              c.Add(new Ctrl("Chassis Fan #1", 0)); // CHA_FAN_1
              c.Add(new Ctrl("CPU Fan", 1)); // CPU_FAN
              c.Add(new Ctrl("Chassis Fan #2", 2)); // CHA_FAN_2
              c.Add(new Ctrl("Chassis Fan #3", 3)); // CHA_FAN_3
              c.Add(new Ctrl("Chassis Fan #4", 4)); // CHA_FAN_4
              c.Add(new Ctrl("CPU Optional Fan", 5)); // CPU_OPT
              c.Add(new Ctrl("AIO Pump", 6)); // AIO_PUMP

              break;

            case Model.ROG_STRIX_B850_A_GAMING_WIFI: // NCT6701D
            case Model.TUF_GAMING_B850_BTF_WIFI_W: // NCT6701D
            case Model.TUF_GAMING_X870_PRO_WIFI7_W_NEO: // NCT6701D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4.02f, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 10.98f, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("Voltage #10", 9, true));
              v.Add(new Voltage("CPU VDDIO Memory", 10, 34, 34));
              v.Add(new Voltage("VMisc", 11, 34, 34));
              v.Add(new Voltage("1.8V Standby", 12, 7.66f, 10));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));
              v.Add(new Voltage("Voltage #16", 15, true));

              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("CPU Package", 26));
              t.Add(new Temperature("CPU", 21));

              if (model == Model.TUF_GAMING_X870_PRO_WIFI7_W_NEO) {
                t.Add(new Temperature("Temperature #14", 27));
                t.Add(new Temperature("T_Sensor", 24));

                fanControlNames = ["Chassis Fan #1", "CPU Fan", "Chassis Fan #2", "Chassis Fan #3", "Chassis Fan #4", "Water Pump+", "AIO Pump"];
              } else {
                t.Add(new Temperature("VRM", 1));
                t.Add(new Temperature("T_Sensor", 24));

                fanControlNames = ["CPU Fan", "CPU Optional Fan", "Chassis Fan #1", "Chassis Fan #2", "Chassis Fan #3", "Chassis Fan #4", "AIO Pump"];
              }

              System.Diagnostics.Debug.Assert(fanControlNames.Length == superIO.Fans.Length, $"Expected {fanControlNames.Length} fan register in the SuperIO chip");
              System.Diagnostics.Debug.Assert(superIO.Fans.Length == superIO.Controls.Length, "Expected counts of fans, controls and fan speed registers to be equal");

              for (int i = 0; i < fanControlNames.Length; i++)
                f.Add(new Fan(fanControlNames[i], i));

              for (int i = 0; i < fanControlNames.Length; i++)
                c.Add(new Ctrl(fanControlNames[i], i));

              break;

            case Model.ROG_STRIX_B850_E_GAMING_WIFI: // NCT6701D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4.02f, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 10.98f, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("VTT", 9, 34, 34));
              v.Add(new Voltage("CPU VDDIO Memory", 10, 34, 34));
              v.Add(new Voltage("VMisc", 11, 34, 34));
              v.Add(new Voltage("1.8V Standby", 12, 7.66f, 10));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));
              v.Add(new Voltage("Voltage #16", 15, true));

              t.Add(new Temperature("CPU", 21));
              //t.Add(new Temperature("CPU Package", 7));
              t.Add(new Temperature("Motherboard", 2));
              //t.Add(new Temperature("VRM", 1));

              fanControlNames = ["Chassis Fan #1", "CPU Fan", "Chassis Fan #2", "Chassis Fan #3", "Chassis Fan #4", "Chassis Fan #5", "AIO Pump"];

              System.Diagnostics.Debug.Assert(fanControlNames.Length == superIO.Fans.Length, $"Expected {fanControlNames.Length} fan register in the SuperIO chip");
              System.Diagnostics.Debug.Assert(superIO.Fans.Length == superIO.Controls.Length, "Expected counts of cans controls and fan speed registers to be equal");

              for (int i = 0; i < fanControlNames.Length; i++)
                f.Add(new Fan(fanControlNames[i], i));

              for (int i = 0; i < fanControlNames.Length; i++)
                c.Add(new Ctrl(fanControlNames[i], i));

              break;

            case Model.ROG_STRIX_B850_I_GAMING_WIFI: // NCT6701D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4.02f, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 10.98f, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("VTT", 9, 34, 34));
              v.Add(new Voltage("CPU VDDIO Memory", 10, 34, 34));
              v.Add(new Voltage("VMISC", 11, 34, 34));
              v.Add(new Voltage("1,8V Standby", 12, 7.66f, 10));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));
              v.Add(new Voltage("Voltage #16", 15, true));

              t.Add(new Temperature("CPU", 22));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("T-Sensor", 6));

              f.Add(new Fan("Chassis Fan", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("Extra Flow Fan", 5));
              f.Add(new Fan("AIO Pump", 6));

              c.Add(new Ctrl("Chassis Fan", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("Extra Flow Fan", 5));
              c.Add(new Ctrl("AIO Pump", 6));

              break;

            case Model.TUF_GAMING_B850M_PLUS_II: // NCT6701D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4.02f, 1));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 10.98f, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("VTT", 9, 34, 34));
              v.Add(new Voltage("CPU VDDIO Memory", 10, 34, 34));
              v.Add(new Voltage("VMISC", 11, 34, 34));
              v.Add(new Voltage("1,8V Standby", 12, 7.66f, 10));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));
              v.Add(new Voltage("Voltage #16", 15, true));

              t.Add(new Temperature("CPU", 22));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("T-Sensor", 6));

              f.Add(new Fan("Chassis Fan #1", 0)); // CHA_FAN_1
              f.Add(new Fan("CPU Fan", 1)); // CPU_FAN
              f.Add(new Fan("Chassis Fan #2", 2)); // CHA_FAN_2
              f.Add(new Fan("Chassis Fan #3", 3)); // CHA_FAN_3
              f.Add(new Fan("CPU Optional Fan", 4)); // CPU_OPT
              f.Add(new Fan("AIO Pump", 5)); // AIO_PUMP

              c.Add(new Ctrl("Chassis Fan #1", 0)); // CHA_FAN_1
              c.Add(new Ctrl("CPU Fan", 1)); // CPU_FAN
              c.Add(new Ctrl("Chassis Fan #2", 2)); // CHA_FAN_2
              c.Add(new Ctrl("Chassis Fan #3", 3)); // CHA_FAN_3
              c.Add(new Ctrl("CPU Optional Fan", 4)); // CPU_OPT
              c.Add(new Ctrl("AIO Pump", 5)); // AIO_PUMP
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
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("Voltage #11", 10, true));
              v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("Voltage #13", 12, true));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));
              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("Temperature #1", 1));
              t.Add(new Temperature("Temperature #2", 2));
              t.Add(new Temperature("Temperature #3", 3));
              t.Add(new Temperature("Temperature #4", 4));
              t.Add(new Temperature("Temperature #5", 5));
              t.Add(new Temperature("Temperature #6", 6));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;
          }

          break;
        case Manufacturer.MSI:
          switch (model) {
            case Model.B360M_PRO_VDH: // NCT6797D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              //v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("CPU I/O", 6));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("CPU System Agent", 10));
              //v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("Northbridge/SoC", 12));
              v.Add(new Voltage("DIMM", 13, 1, 1));
              //v.Add(new Voltage("Voltage #15", 14, true));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Auxiliary", 1));
              t.Add(new Temperature("Motherboard", 2));
              t.Add(new Temperature("Temperature #1", 5));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("System Fan #1", 2));
              f.Add(new Fan("System Fan #2", 3));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("System Fan #1", 2));
              c.Add(new Ctrl("System Fan #2", 3));

              break;

            case Model.B450A_PRO: // NCT6797D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              //v.Add(new Voltage("Voltage #6", 5, false));
              //v.Add(new Voltage("CPU I/O", 6));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("CPU System Agent", 10));
              //v.Add(new Voltage("Voltage #12", 11, false));
              v.Add(new Voltage("Northbridge/SoC", 12));
              v.Add(new Voltage("DIMM", 13, 1, 1));
              //v.Add(new Voltage("Voltage #15", 14, false));
              //t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("System", 2));
              t.Add(new Temperature("VRM MOS", 3));
              t.Add(new Temperature("PCH", 5));
              t.Add(new Temperature("SMBus 0", 8));
              f.Add(new Fan("Pump Fan", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("System Fan #1", 2));
              f.Add(new Fan("System Fan #2", 3));
              f.Add(new Fan("System Fan #3", 4));
              f.Add(new Fan("System Fan #4", 5));
              c.Add(new Ctrl("Pump Fan", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("System Fan #1", 2));
              c.Add(new Ctrl("System Fan #2", 3));
              c.Add(new Ctrl("System Fan #3", 4));
              c.Add(new Ctrl("System Fan #4", 5));

              break;

            case Model.Z270_PC_MATE: // NCT6795D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("CPU I/O", 6));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("CPU System Agent", 10));
              v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("PCH", 12));
              v.Add(new Voltage("DIMM", 13, 1, 1));
              v.Add(new Voltage("Voltage #15", 14, true));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Auxiliary", 1));
              t.Add(new Temperature("Motherboard", 2));
              f.Add(new Fan("Pump Fan", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("System Fan #1", 2));
              f.Add(new Fan("System Fan #2", 3));
              f.Add(new Fan("System Fan #3", 4));
              f.Add(new Fan("System Fan #4", 5));
              c.Add(new Ctrl("Pump Fan", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("System Fan #1", 2));
              c.Add(new Ctrl("System Fan #2", 3));
              c.Add(new Ctrl("System Fan #3", 4));
              c.Add(new Ctrl("System Fan #4", 5));

              break;

            case Model.X570_Gaming_Plus:
              // NCT6797D
              // NCT771x : PCIe 1, M.2 1, not supported
              // RF35204 : VRM not supported

              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+5V", 1, 4, 1));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("+12V", 4, 11, 1));
              //v.Add(new Voltage("Voltage #6", 5));
              v.Add(new Voltage("VIN4", 6));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              //v.Add(new Voltage("Voltage #11", 10));
              v.Add(new Voltage("Voltage #11", 11));
              v.Add(new Voltage("CPU NB/SoC", 12));
              v.Add(new Voltage("DIMM", 13, 1, 1));
              v.Add(new Voltage("Voltage #14", 14));

              //t.Add(new Temperature("Unknown Temperature #1", 1));
              t.Add(new Temperature("System", 2));
              t.Add(new Temperature("MOS", 3));
              t.Add(new Temperature("Chipset", 5));
              t.Add(new Temperature("CPU", 9));

              f.Add(new Fan("Pump Fan", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("System Fan #1", 2));
              f.Add(new Fan("System Fan #2", 3));
              f.Add(new Fan("System Fan #3", 4));
              f.Add(new Fan("System Fan #4", 5));
              f.Add(new Fan("Chipset Fan", 6));

              c.Add(new Ctrl("Pump Fan", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("System Fan #1", 2));
              c.Add(new Ctrl("System Fan #2", 3));
              c.Add(new Ctrl("System Fan #3", 4));
              c.Add(new Ctrl("System Fan #4", 5));
              c.Add(new Ctrl("Chipset Fan", 6));

              break;

            case Model.X570_MS7C35:
              // NCT6797D
              // NCT7802Y (on SMBus): SYS_FAN5, CPU 1.8V, Chipset SOC, Chipset CLDO - not supported
              // Unknown: PCIe 1, PCIe 3, M.2_1

              v.Add(new Voltage("Vcore", 0));           // CPUVCORE
              v.Add(new Voltage("+5V", 1, 12, 3));      // VIN1
              v.Add(new Voltage("AVCC", 2, 34, 34));    // AVSB, +3.3V analog power
              v.Add(new Voltage("+3.3V", 3, 34, 34));   // 3VCC
              v.Add(new Voltage("+12V", 4, 220, 20));  // VIN0
              v.Add(new Voltage("VRM MOS", 6, true)); // VIN4, temperature input
              v.Add(new Voltage("+3.3V Standby", 7, 34, 34));   // 3VSB, +3.3V digital power
              v.Add(new Voltage("CMOS Battery", 8, 34, 34, 0)); // VBAT
              v.Add(new Voltage("CPU 1.8V", 9));        // VTT, CPU_1P8
              v.Add(new Voltage("CPU VDDP", 10));       // VIN5
              v.Add(new Voltage("Voltage #6", 11, true));    // VIN6, temperature input
              v.Add(new Voltage("CPU NB/SoC", 12));     // VIN2, VCCP_NB
              v.Add(new Voltage("DIMM", 13, 1, 1));     // VIN3
              v.Add(new Voltage("+5V Standby", 14, 768, 330));  // VIN7, ATX_5VSB

              t.Add(new Temperature("CPU Socket", 1));  // CPUTIN, 10k at top side of the socket
              t.Add(new Temperature("System", 2));      // SYSTIN, P-3906
              t.Add(new Temperature("VRM MOS", 3));     // AUXTIN0, CPUMOSTIN, 10k at left side of cpu vrm
              t.Add(new Temperature("Chipset", 5));     // AUXTIN2, 10k at back side of the chipset
              t.Add(new Temperature("CPU", 23));
              // Add Thermistor Sensors for voltage inputs that are marked ad
              t.Add(new Temperature("MOS CPU", 24));  // (VIN 4 Voltage) NTC Near MOSFET CPU VRM
              t.Add(new Temperature("PCH", 25));      // (Voltage #6) X570 Platform Control HUB TEMP (NTC On Bottom of PCB)

              f.Add(new Fan("Pump Fan", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("System Fan #1", 2));
              f.Add(new Fan("System Fan #2", 3));
              f.Add(new Fan("System Fan #3", 4));
              f.Add(new Fan("System Fan #4", 5));
              f.Add(new Fan("Chipset Fan", 6));

              c.Add(new Ctrl("Pump Fan", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("System Fan #1", 2));
              c.Add(new Ctrl("System Fan #2", 3));
              c.Add(new Ctrl("System Fan #3", 4));
              c.Add(new Ctrl("System Fan #4", 5));
              c.Add(new Ctrl("Chipset Fan", 6));

              break;

            case Model.Z390_GAMING_EDGE_AC: // NCT6797D
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("+5V", 1, ri: 4, rf: 1));

              t.Add(new Temperature("System", 2));
              t.Add(new Temperature("MOS", 1));
              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("M.2", 3));
              t.Add(new Temperature("PCI-E", 4));
              t.Add(new Temperature("CPU Socket", 5));

              c.Add(new Ctrl("Pump Fan", 0));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("System Fan #1", 5));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3", 4));
              c.Add(new Ctrl("System Fan #4", 3));
              c.Add(new Ctrl("System Fan #5", 6));

              f.Add(new Fan("Pump Fan", 0));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("System Fan #1", 5));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 4));
              f.Add(new Fan("System Fan #4", 3));
              f.Add(new Fan("System Fan #5", 6));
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
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("Voltage #11", 10, true));
              v.Add(new Voltage("Voltage #12", 11, true));
              v.Add(new Voltage("Voltage #13", 12, true));
              v.Add(new Voltage("Voltage #14", 13, true));
              v.Add(new Voltage("Voltage #15", 14, true));
              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("Temperature #1", 1));
              t.Add(new Temperature("Temperature #2", 2));
              t.Add(new Temperature("Temperature #3", 3));
              t.Add(new Temperature("Temperature #4", 4));
              t.Add(new Temperature("Temperature #5", 5));
              t.Add(new Temperature("Temperature #6", 6));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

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
          v.Add(new Voltage("CPU Termination", 9));
          v.Add(new Voltage("Voltage #11", 10, true));
          v.Add(new Voltage("Voltage #12", 11, true));
          v.Add(new Voltage("Voltage #13", 12, true));
          v.Add(new Voltage("Voltage #14", 13, true));
          v.Add(new Voltage("Voltage #15", 14, true));
          t.Add(new Temperature("CPU Core", 0));
          t.Add(new Temperature("Temperature #1", 1));
          t.Add(new Temperature("Temperature #2", 2));
          t.Add(new Temperature("Temperature #3", 3));
          t.Add(new Temperature("Temperature #4", 4));
          t.Add(new Temperature("Temperature #5", 5));
          t.Add(new Temperature("Temperature #6", 6));

          for (int i = 0; i < superIO.Fans.Length; i++)
            f.Add(new Fan("Fan #" + (i + 1), i));

          for (int i = 0; i < superIO.Controls.Length; i++)
            c.Add(new Ctrl("Fan Control #" + (i + 1), i));

          break;
      }
    }
  }
}
