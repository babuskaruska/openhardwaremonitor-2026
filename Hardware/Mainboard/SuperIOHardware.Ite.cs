/*
 
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.
 
  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  ITE board configurations, ported from LibreHardwareMonitor (MPL-2.0),
  LibreHardwareMonitorLib/Hardware/Motherboard/SuperIOHardware.cs.

*/

using System;
using System.Collections.Generic;
using System.Threading;
using OpenHardwareMonitor.Hardware.LPC;

namespace OpenHardwareMonitor.Hardware.Mainboard {
  internal sealed partial class SuperIOHardware {

    private static void GetIteConfigurationsA
    (
      ISuperIO superIO,
      Manufacturer manufacturer,
      Model model,
      IList<Voltage> v,
      IList<Temperature> t,
      IList<Fan> f,
      ICollection<Ctrl> c,
      ref ReadValueDelegate readFan,
      ref UpdateDelegate postUpdate,
      ref Mutex mutex) {
      switch (manufacturer) {
        case Manufacturer.ASUS:
          switch (model) {
            case Model.CROSSHAIR_III_FORMULA: // IT8720F
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("CPU", 0));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              break;

            case Model.M2N_SLI_Deluxe:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("+12V", 4, 30, 10));
              v.Add(new Voltage("+5VSB", 7, 6.8f, 10));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Motherboard", 1));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("Chassis Fan #1", 1));
              f.Add(new Fan("Power Fan", 2));

              break;

            case Model.M4A79XTD_EVO: // IT8720F
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Motherboard", 1));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("Chassis Fan #1", 1));
              f.Add(new Fan("Chassis Fan #2", 2));

              break;

            default:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("Voltage #3", 2, true));
              v.Add(new Voltage("Voltage #4", 3, true));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("Voltage #8", 7, true));
              v.Add(new Voltage("CMOS Battery", 8));

              for (int i = 0; i < superIO.Temperatures.Length; i++)
                t.Add(new Temperature("Temperature #" + (i + 1), i));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;
          }

          break;
        case Manufacturer.ASRock:
          switch (model) {
            case Model.P55_Deluxe: // IT8720F
              GetASRockConfiguration(superIO,
                           v,
                           t,
                           f,
                           ref readFan,
                           ref postUpdate,
                           out mutex);

              break;

            default:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("Voltage #3", 2, true));
              v.Add(new Voltage("Voltage #4", 3, true));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("Voltage #8", 7, true));
              v.Add(new Voltage("CMOS Battery", 8));

              for (int i = 0; i < superIO.Temperatures.Length; i++)
                t.Add(new Temperature("Temperature #" + (i + 1), i));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              break;
          }

          break;
        case Manufacturer.DFI:
          switch (model) {
            case Model.LP_BI_P45_T2RS_Elite: // IT8718F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("CPU Termination", 1));
              v.Add(new Voltage("+3.3V", 2));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("+12V", 4, 30, 10));
              v.Add(new Voltage("Northbridge Core", 5));
              v.Add(new Voltage("DIMM", 6));
              v.Add(new Voltage("+5VSB", 7, 6.8f, 10));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("System", 1));
              t.Add(new Temperature("Chipset", 2));
              f.Add(new Fan("Fan #1", 0));
              f.Add(new Fan("Fan #2", 1));
              f.Add(new Fan("Fan #3", 2));

              break;

            case Model.LP_DK_P55_T3EH9: // IT8720F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("CPU Termination", 1));
              v.Add(new Voltage("+3.3V", 2));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("+12V", 4, 30, 10));
              v.Add(new Voltage("Phase Locked Loop", 5));
              v.Add(new Voltage("DIMM", 6));
              v.Add(new Voltage("+5VSB", 7, 6.8f, 10));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("Chipset", 0));
              t.Add(new Temperature("CPU PWM", 1));
              t.Add(new Temperature("CPU", 2));
              f.Add(new Fan("Fan #1", 0));
              f.Add(new Fan("Fan #2", 1));
              f.Add(new Fan("Fan #3", 2));

              break;

            default:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("CPU Termination", 1, true));
              v.Add(new Voltage("+3.3V", 2, true));
              v.Add(new Voltage("+5V", 3, 6.8f, 10, 0, true));
              v.Add(new Voltage("+12V", 4, 30, 10, 0, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("DIMM", 6, true));
              v.Add(new Voltage("+5VSB", 7, 6.8f, 10, 0, true));
              v.Add(new Voltage("CMOS Battery", 8));

              for (int i = 0; i < superIO.Temperatures.Length; i++)
                t.Add(new Temperature("Temperature #" + (i + 1), i));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;
          }

          break;
        case Manufacturer.Gigabyte:
          switch (model) {
            case Model._965P_S3: // IT8718F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("+3.3V", 2));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("+12V", 7, 24.3f, 8.2f));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 1));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan", 1));

              break;

            case Model.EP45_DS3R: // IT8718F
            case Model.EP45_UD3R:
            case Model.X38_DS5:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("+3.3V", 2));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("+12V", 7, 24.3f, 8.2f));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 1));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #2", 1));
              f.Add(new Fan("Power Fan", 2));
              f.Add(new Fan("System Fan #1", 3));

              break;

            case Model.EX58_UD5: // IT8720F
            case Model.EX58_EXTREME: // IT8720F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Northbridge", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #2", 1));
              f.Add(new Fan("Power Fan", 2));
              f.Add(new Fan("System Fan #1", 3));

              // usually CPU_FAN and SYS_FAN2 can be controlled
              // on some mainboards PWR_FAN (2) controlls CPU_FAN (0)
              // default detection to assign available controls manually
              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.P35_DS3: // IT8718F
            case Model.P35_DS3L: // IT8718F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("+3.3V", 2));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("+12V", 7, 24.3f, 8.2f));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 1));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("Power Fan", 3));

              break;

            case Model.P55_UD4: // IT8720F
            case Model.P55A_UD3: // IT8720F
            case Model.P55M_UD4: // IT8720F
            case Model.H55_USB3: // IT8720F
            case Model.EX58_UD3R: // IT8720F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("+3.3V", 2));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("+12V", 5, 24.3f, 8.2f));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #2", 1));
              f.Add(new Fan("Power Fan", 2));
              f.Add(new Fan("System Fan #1", 3));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #2", 1));

              break;

            case Model.H55N_USB3: // IT8720F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("+3.3V", 2));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("+12V", 5, 24.3f, 8.2f));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan", 1));

              break;

            case Model.G41M_COMBO: // IT8718F
            case Model.G41MT_S2: // IT8718F
            case Model.G41MT_S2P: // IT8718F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("+3.3V", 2));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("+12V", 7, 24.3f, 8.2f));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("CPU", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan", 1));

              break;

            case Model._970A_UD3: // IT8720F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("+3.3V", 2));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("+12V", 4, 24.3f, 8.2f));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 1));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("Power Fan", 4));
              c.Add(new Ctrl("PWM #1", 0));
              c.Add(new Ctrl("PWM #2", 1));
              c.Add(new Ctrl("PWM #3", 2));

              break;

            case Model.MA770T_UD3: // IT8720F
            case Model.MA770T_UD3P: // IT8720F
            case Model.MA790X_UD3P: // IT8720F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("+3.3V", 2));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("+12V", 4, 24.3f, 8.2f));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 1));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("Power Fan", 3));

              break;

            case Model.MA78LM_S2H: // IT8718F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("+3.3V", 2));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("+12V", 4, 24.3f, 8.2f));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("VRM", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("Power Fan", 3));

              break;

            case Model.MA790X_DS4: // IT8718F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("+3.3V", 2));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("+12V", 4, 24.3f, 8.2f));
              v.Add(new Voltage("VBat", 8));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 1));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("Power Fan", 4));
              //Depending on the active mode of the processor fan (DC or PWM fan), only the corresponding one should be used.
              //The incorrect one will always read and act as "100%" when it's in his "default" states, but it can be set and reset to "default".
              //It's possible to control both at the same time, but this will have wierd or no effect.
              c.Add(new Ctrl("CPU Fan DC Control", 0));
              c.Add(new Ctrl("CPU Fan PWM Control", 2));

              c.Add(new Ctrl("System Fan #1 Control", 1));//DC mode only

              break;

            case Model.MA785GM_US2H: // IT8718F
            case Model.MA785GMT_UD2H: // IT8718F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("+3.3V", 2));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("+12V", 4, 24.3f, 8.2f));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 1));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan", 1));
              f.Add(new Fan("Northbridge Fan", 2));

              break;

            case Model.X58A_UD3R: // IT8720F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("+3.3V", 2));
              v.Add(new Voltage("+5V", 3, 6.8f, 10));
              v.Add(new Voltage("+12V", 5, 24.3f, 8.2f));
              v.Add(new Voltage("CMOS Battery", 8));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Northbridge", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #2", 1));
              f.Add(new Fan("Power Fan", 2));
              f.Add(new Fan("System Fan #1", 3));

              break;

            default:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1, true));
              v.Add(new Voltage("+3.3V", 2, true));
              v.Add(new Voltage("+5V", 3, 6.8f, 10, 0, true));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("Voltage #8", 7, true));
              v.Add(new Voltage("CMOS Battery", 8));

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
          v.Add(new Voltage("Vcore", 0));
          v.Add(new Voltage("Voltage #2", 1, true));
          v.Add(new Voltage("Voltage #3", 2, true));
          v.Add(new Voltage("Voltage #4", 3, true));
          v.Add(new Voltage("Voltage #5", 4, true));
          v.Add(new Voltage("Voltage #6", 5, true));
          v.Add(new Voltage("Voltage #7", 6, true));
          v.Add(new Voltage("Voltage #8", 7, true));
          v.Add(new Voltage("CMOS Battery", 8));

          for (int i = 0; i < superIO.Temperatures.Length; i++)
            t.Add(new Temperature("Temperature #" + (i + 1), i));

          for (int i = 0; i < superIO.Fans.Length; i++)
            f.Add(new Fan("Fan #" + (i + 1), i));

          for (int i = 0; i < superIO.Controls.Length; i++)
            c.Add(new Ctrl("Fan Control #" + (i + 1), i));

          break;
      }
    }

    private static void GetASRockConfiguration
    (
      ISuperIO superIO,
      IList<Voltage> v,
      IList<Temperature> t,
      IList<Fan> f,
      ref ReadValueDelegate readFan,
      ref UpdateDelegate postUpdate,
      out Mutex mutex) {
      v.Add(new Voltage("Vcore", 0));
      v.Add(new Voltage("+3.3V", 2));
      v.Add(new Voltage("+12V", 4, 30, 10));
      v.Add(new Voltage("+5V", 5, 6.8f, 10));
      v.Add(new Voltage("CMOS Battery", 8));
      t.Add(new Temperature("CPU", 0));
      t.Add(new Temperature("Motherboard", 1));
      f.Add(new Fan("CPU Fan", 0));
      f.Add(new Fan("Chassis Fan #1", 1));

      // this mutex is also used by the official ASRock tool
      mutex = new Mutex(false, "ASRockOCMark");

      bool exclusiveAccess = false;
      try {
        exclusiveAccess = mutex.WaitOne(10, false);
      } catch (AbandonedMutexException)
      { }
      catch (InvalidOperationException)
      { }

      // only read additional fans if we get exclusive access
      if (exclusiveAccess) {
        f.Add(new Fan("Chassis Fan #2", 2));
        f.Add(new Fan("Chassis Fan #3", 3));
        f.Add(new Fan("Power Fan", 4));

        readFan = index => {
          if (index < 2) {
            return superIO.Fans[index];
          }

          // get GPIO 80-87
          byte? gpio = superIO.ReadGPIO(7);
          if (!gpio.HasValue)
            return null;

          // read the last 3 fans based on GPIO 83-85
          int[] masks = [0x05, 0x03, 0x06];
          return ((gpio.Value >> 3) & 0x07) == masks[index - 2] ? superIO.Fans[2] : null;
        };

        int fanIndex = 0;

        postUpdate = () => {
          // get GPIO 80-87
          byte? gpio = superIO.ReadGPIO(7);
          if (!gpio.HasValue)
            return;

          // prepare the GPIO 83-85 for the next update
          int[] masks = [0x05, 0x03, 0x06];
          superIO.WriteGPIO(7, (byte)((gpio.Value & 0xC7) | (masks[fanIndex] << 3)));
          fanIndex = (fanIndex + 1) % 3;
        };
      }
    }

    private static void GetIteConfigurationsB(ISuperIO superIO, Manufacturer manufacturer, Model model, IList<Voltage> v, IList<Temperature> t, IList<Fan> f, IList<Ctrl> c) {
      switch (manufacturer) {
        case Manufacturer.ASUS:
          switch (model) {
            case Model.PRIME_X370_PRO: // IT8665E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("Southbridge 2.5V", 1));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5f, 1));
              v.Add(new Voltage("Voltage #4", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3.3V", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              v.Add(new Voltage("Voltage #10", 9, true));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Motherboard", 1));
              t.Add(new Temperature("VRM", 2));

              for (int i = 3; i < superIO.Temperatures.Length; i++)
                t.Add(new Temperature("Temperature #" + (i + 1), i));

              // Don't know how to get the Pump Fans readings (bios? DC controller? driver?)
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("Chassis Fan #1", 1));
              f.Add(new Fan("Chassis Fan #2", 2));
              f.Add(new Fan("AIO Pump", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              f.Add(new Fan("Water Pump", 5));

              for (int i = 6; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.TUF_X470_PLUS_GAMING: // IT8665E
            case Model.ROG_STRIX_B450_F_GAMING: // IT8665E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("Southbridge 2.5V", 1));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5f, 1));
              v.Add(new Voltage("Voltage #4", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3.3V", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              v.Add(new Voltage("Voltage #10", 9, true));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Motherboard", 1));
              t.Add(new Temperature("PCH", 2));

              for (int i = 3; i < superIO.Temperatures.Length; i++)
                t.Add(new Temperature("Temperature #" + (i + 1), i));

              f.Add(new Fan("CPU Fan", 0));

              for (int i = 1; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.ROG_ZENITH_EXTREME: // IT8665E
              v.Add(new Voltage("Vcore", 0, 10, 10));
              v.Add(new Voltage("DIMM A/B", 1, 10, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5f, 1));
              v.Add(new Voltage("Southbridge 1.05V", 4, 10, 10));
              v.Add(new Voltage("DIMM C/D", 5, 10, 10));
              v.Add(new Voltage("Phase Locked Loop", 6, 10, 10));
              v.Add(new Voltage("+3.3V", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Motherboard", 1));
              t.Add(new Temperature("CPU Socket", 2));
              t.Add(new Temperature("Temperature #4", 3));
              t.Add(new Temperature("Temperature #5", 4));
              t.Add(new Temperature("VRM", 5));

              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("Chassis Fan #1", 1));
              f.Add(new Fan("Chassis Fan #2", 2));
              f.Add(new Fan("High Amp Fan", 3));
              f.Add(new Fan("Fan 5", 4));
              f.Add(new Fan("Fan 6", 5));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.ROG_STRIX_X470_I: // IT8665E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("Southbridge 2.5V", 1));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5f, 1));
              v.Add(new Voltage("+3.3V", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Motherboard", 1));
              t.Add(new Temperature("Thermistor Sensor", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM", 4));
              t.Add(new Temperature("Temperature #6", 5));

              f.Add(new Fan("CPU Fan", 0));

              //Does not work when in AIO pump mode (shows 0). I don't know how to fix it.
              f.Add(new Fan("Chassis Fan #1", 1));
              f.Add(new Fan("Chassis Fan #2", 2));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan #" + i, i));

              break;

            case Model.TUF_GAMING_B450_PLUS_II: // IT8665E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("Vccp2", 1));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5f, 1));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("3VSB", 7, 10, 10));
              v.Add(new Voltage("VBat", 8, 10, 10));
              //v.Add(new Voltage("AVCC3", 15, 10, 10));

              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Motherboard", 1));
              t.Add(new Temperature("Temperature #3", 2));
              t.Add(new Temperature("Temperature #4", 3));
              t.Add(new Temperature("Temperature #5", 4));
              t.Add(new Temperature("Temperature #6", 5));

              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("Chassis Fan #1", 1));
              f.Add(new Fan("Chassis Fan #2", 2));
              f.Add(new Fan("Chassis Fan #3", 3));
              //f.Add(new Fan("Chassis Fan #4", 4)); //Useless. Not connected to anything.
              f.Add(new Fan("AIO Pump", 5));

              c.Add(new Ctrl("CPU Fan Control", 0));
              c.Add(new Ctrl("Chassis Fan #1 Control", 1));
              c.Add(new Ctrl("Chassis Fan #2 Control", 2));
              c.Add(new Ctrl("Chassis Fan #3 Control", 3));
              //c.Add(new Ctrl("Chassis Fan #4 Control", 4)); //Useless. Not connected to anything.
              c.Add(new Ctrl("AIO Pump Control", 5));

              break;


            default:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("Voltage #3", 2, true));
              v.Add(new Voltage("Voltage #4", 3, true));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("Voltage #8", 7, true));
              v.Add(new Voltage("CMOS Battery", 8));

              for (int i = 0; i < superIO.Temperatures.Length; i++)
                t.Add(new Temperature("Temperature #" + (i + 1), i));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;
          }

          break;
        case Manufacturer.ECS:
          switch (model) {
            case Model.A890GXM_A: // IT8721F
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("Northbridge", 2));
              v.Add(new Voltage("AVCC", 3, 10, 10));
              // v.Add(new Voltage("DIMM", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("System", 1));
              t.Add(new Temperature("Northbridge", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan", 1));
              f.Add(new Fan("Power Fan", 2));

              break;

            default:
              v.Add(new Voltage("Voltage #1", 0, true));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("Voltage #3", 2, true));
              v.Add(new Voltage("AVCC", 3, 10, 10, 0, true));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 10, 10, 0, true));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));

              for (int i = 0; i < superIO.Temperatures.Length; i++)
                t.Add(new Temperature("Temperature #" + (i + 1), i));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;
          }

          break;
        case Manufacturer.Gigabyte:
          switch (model) {
            case Model.B760M_GAMING_PLUS_WIFI_DDR4: // IT8689E
              // Verified on this board (Open Hardware Monitor). The dividers
              // were checked against a register dump at idle: +3.3V 3.36 V,
              // +12V 11.95 V, +5V 5.13 V, VCCIN_AUX 1.84 V, DDR4 1.33 V, 3VSB
              // 3.34 V, VBAT 3.05 V. The firmware leaves tachometers 5-6 and
              // PWM 6 disabled, so only four headers are exposed.
              v.Add(new Voltage("CPU VCore", 0));
              v.Add(new Voltage("+3.3V", 1, 6.49f, 10));
              v.Add(new Voltage("+12V", 2, 5f, 1));
              v.Add(new Voltage("+5V", 3, 1.5f, 1));
              v.Add(new Voltage("iGPU VAXG", 4));
              v.Add(new Voltage("CPU VCCIN_AUX", 5));
              v.Add(new Voltage("DRAM", 6));
              v.Add(new Voltage("Standby +3.3V", 7, 10, 10));
              v.Add(new Voltage("VBat", 8, 10, 10));
              v.Add(new Voltage("AVCC3", 9, 10, 10, 0, true));
              t.Add(new Temperature("System 1", 0));
              t.Add(new Temperature("PCH", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIEX16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("System 2", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3 / Pump", 3));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3 / Pump", 3));
              break;

            case Model.H61M_DS2_REV_1_2: // IT8728F
            case Model.H61M_USB3_B3_REV_2_0: // IT8728F
              v.Add(new Voltage("CPU Termination", 0));
              v.Add(new Voltage("+12V", 2, 30.9f, 10));
              v.Add(new Voltage("Vcore", 5));
              v.Add(new Voltage("DIMM", 6));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan", 1));

              break;

            case Model.H67A_UD3H_B3: // IT8728F
            case Model.H67A_USB3_B3: // IT8728F
              v.Add(new Voltage("CPU Termination", 0));
              v.Add(new Voltage("+5V", 1, 15, 10));
              v.Add(new Voltage("+12V", 2, 30.9f, 10));
              v.Add(new Voltage("Vcore", 5));
              v.Add(new Voltage("DIMM", 6));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("Power Fan", 2));
              f.Add(new Fan("System Fan #2", 3));

              break;

            case Model.B75M_D3H: // IT8728F
              v.Add(new Voltage("CPU Termination", 0));
              v.Add(new Voltage("+3.3V", 1, 6.49f, 10));
              v.Add(new Voltage("+5V", 3, 15, 10));
              v.Add(new Voltage("+12V", 2, 10, 2));
              v.Add(new Voltage("iGPU VAXG", 4));
              v.Add(new Voltage("Vcore", 5));
              v.Add(new Voltage("DIMM", 6));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan", 1));
              c.Add(new Ctrl("CPU Fan", 2));
              c.Add(new Ctrl("System Fan", 1));

              break;

            case Model._970A_DS3P: // IT8620E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5f, 1));
              v.Add(new Voltage("+3.3V", 4, 6.5f, 10));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU Package", 1));
              t.Add(new Temperature("CPU Cores", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("Power Fan", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));

              break;

            case Model.H81M_HD3: //IT8620E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 6.5f, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5f, 1));
              v.Add(new Voltage("iGPU", 4));
              v.Add(new Voltage("CPU Input Auxiliary", 5));
              v.Add(new Voltage("DIMM", 6));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("System", 0));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan", 1));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan", 1));

              break;

            case Model.H97_D3H: //IT8620E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 6.5f, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5f, 1));
              v.Add(new Voltage("iGPU", 4));
              v.Add(new Voltage("CPU Input Auxiliary", 5));
              v.Add(new Voltage("DIMM", 6));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));

              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("System", 0));

              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("CPU Optional Fan", 1));
              f.Add(new Fan("System Fan #1", 4));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 3));

              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("CPU Optional Fan", 1));
              c.Add(new Ctrl("System Fan #1", 4));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3", 3));

              break;

            case Model.Z170N_WIFI: // ITE IT8628E
              v.Add(new Voltage("Vcore", 0, 0, 1));
              v.Add(new Voltage("+3.3V", 1, 6.5F, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5F, 1));
              // NO DIMM C/D channels on this motherboard; gives a very tiny voltage reading
              // v.Add(new Voltage("DIMM C/D", 4, 0, 1));
              v.Add(new Voltage("iGPU VAXG", 5, 0, 1));
              v.Add(new Voltage("DIMM A/B", 6, 0, 1));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              v.Add(new Voltage("AVCC3", 9, 54, 10));

              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("PCH", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM", 4));
              t.Add(new Temperature("System #2", 5));

              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan", 1));

              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan", 1));

              break;

            case Model.AX370_Gaming_K7: // IT8686E
            case Model.AX370_Gaming_5:
            case Model.AB350_Gaming_3: // IT8686E
              // Note: v3.3, v12, v5, and AVCC3 might be slightly off.
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 0.65f, 1));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5f, 1));
              v.Add(new Voltage("VSOC", 4));
              v.Add(new Voltage("VDDP", 5));
              v.Add(new Voltage("DIMM", 6));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              v.Add(new Voltage("AVCC3", 9, 7.53f, 1));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("Chipset", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.X399_AORUS_Gaming_7: // ITE IT8686E
              v.Add(new Voltage("Vcore", 0, 0, 1));
              v.Add(new Voltage("+3.3V", 1, 6.5F, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5F, 1));
              v.Add(new Voltage("DIMM C/D", 4, 0, 1));
              v.Add(new Voltage("Vcore SoC", 5, 0, 1));
              v.Add(new Voltage("DIMM A/B", 6, 0, 1));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              v.Add(new Voltage("AVCC3", 9, 54, 10));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("Chipset", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM", 4));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.B450_AORUS_PRO:
              v.Add(new Voltage("Vcore", 0, 0, 1));
              v.Add(new Voltage("+3.3V", 1, 6.5F, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5F, 1));
              v.Add(new Voltage("Vcore SoC", 4, 0, 1));
              v.Add(new Voltage("VDDP", 5, 0, 1));
              v.Add(new Voltage("DIMM", 6, 0, 1));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("Chipset", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("VSoC MOS", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));

              break;

            case Model.B450_GAMING_X:
            case Model.B450_AORUS_ELITE:
            case Model.B450M_AORUS_ELITE:
              v.Add(new Voltage("Vcore", 0, 0, 1));
              v.Add(new Voltage("+3.3V", 1, 6.5F, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5F, 1));
              v.Add(new Voltage("Vcore SoC", 4, 0, 1));
              v.Add(new Voltage("VDDP", 5, 0, 1));
              v.Add(new Voltage("DIMM", 6, 0, 1));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("Chipset", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("VSoC MOS", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 3));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3", 3));

              break;

            case Model.B450M_GAMING: // ITE IT8686E
            case Model.B450_AORUS_M:
              v.Add(new Voltage("Vcore", 0, 0, 1));
              v.Add(new Voltage("+3.3V", 1, 6.5F, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5F, 1));
              v.Add(new Voltage("Vcore SoC", 4, 0, 1));
              v.Add(new Voltage("VDDP", 5, 0, 1));
              v.Add(new Voltage("DIMM", 6, 0, 1));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("Chipset", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("VSoC MOS", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));

              break;

            case Model.B450_I_AORUS_PRO_WIFI:
            case Model.B450M_DS3H: // ITE IT8686E
            case Model.B450M_S2H:
            case Model.B450M_H:
            case Model.B450M_K:
              v.Add(new Voltage("Vcore", 0, 0, 1));
              v.Add(new Voltage("+3.3V", 1, 6.5F, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5F, 1));
              v.Add(new Voltage("Vcore SoC", 4, 0, 1));
              v.Add(new Voltage("VDDP", 5, 0, 1));
              v.Add(new Voltage("DIMM", 6, 0, 1));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("Chipset", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("VSoC MOS", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan", 1));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan", 1));

              break;

            case Model.X470_AORUS_GAMING_7_WIFI: // ITE IT8686E
              v.Add(new Voltage("Vcore", 0, 0, 1));
              v.Add(new Voltage("+3.3V", 1, 6.5F, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5F, 1));
              v.Add(new Voltage("Vcore SoC", 4, 0, 1));
              v.Add(new Voltage("VDDP", 5, 0, 1));
              v.Add(new Voltage("DIMM A/B", 6, 0, 1));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              v.Add(new Voltage("AVCC3", 9, 54, 10));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("Chipset", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM", 4));
              t.Add(new Temperature("Sensor #1", 5));
              t.Add(new Temperature("Sensor #2", 6));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.B560M_AORUS_ELITE: // IT8689E
            case Model.B560M_AORUS_PRO:
            case Model.B560M_AORUS_PRO_AX:
            case Model.B560I_AORUS_PRO_AX:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 29.4f, 45.3f));
              v.Add(new Voltage("+12V", 2, 10f, 2f));
              v.Add(new Voltage("+5V", 3, 15f, 10f));
              v.Add(new Voltage("iGPU VAGX", 4));
              v.Add(new Voltage("CPU System Agent", 5));
              v.Add(new Voltage("DIMM", 6));
              v.Add(new Voltage("+3V Standby", 7, 10f, 10f));
              v.Add(new Voltage("CMOS Battery", 8, 10f, 10f));
              v.Add(new Voltage("AVCC3", 9, 59.9f, 9.8f));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("PCH", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("System #2", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));

              break;

            case Model.B650_EAGLE_AX: // IT8689E
            case Model.B650_AORUS_ELITE: // IT8689E
            case Model.B650_AORUS_ELITE_AX: // IT8689E
            case Model.B650_AORUS_ELITE_V2: // IT8689E
            case Model.B650_AORUS_ELITE_AX_V2: // IT8689E
            case Model.B650_AORUS_ELITE_AX_ICE: // IT8689E
            case Model.B650_GAMING_X_AX: // IT8689E
            case Model.B650E_AORUS_ELITE_AX_ICE: // IT8689E
            case Model.B650M_AORUS_PRO: // IT8689E
            case Model.B650M_AORUS_PRO_AX:
            case Model.B650M_AORUS_ELITE:
            case Model.B650M_AORUS_ELITE_AX:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 29.4f, 45.3f));
              v.Add(new Voltage("+12V", 2, 10f, 2f));
              v.Add(new Voltage("+5V", 3, 15f, 10f));
              v.Add(new Voltage("Vcore SoC", 4));
              v.Add(new Voltage("Vcore Misc", 5));
              v.Add(new Voltage("Dual DDR5 5V", 6, 1.5f, 1));
              v.Add(new Voltage("+3V Standby", 7, 10f, 10f));
              v.Add(new Voltage("CMOS Battery", 8, 10f, 10f));
              v.Add(new Voltage("AVCC3", 9, 10f, 10f));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("PCH", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("VSoC MOS", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 3));

              if (model == Model.B650_EAGLE_AX) {
                f.Add(new Fan("CPU Optional Fan", 4));
              } else {
                f.Add(new Fan("System Fan #4 / Pump", 4));
                f.Add(new Fan("CPU Optional Fan", 5));
              }

              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3", 3));

              if (model == Model.B650_EAGLE_AX) {
                c.Add(new Ctrl("CPU Optional Fan", 4));
              } else {
                c.Add(new Ctrl("System Fan #4 / Pump", 4));
                c.Add(new Ctrl("CPU Optional Fan", 5));
              }

              break;

            case Model.B650I_AX: // IT8689E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 29.4f, 45.3f));
              v.Add(new Voltage("+12V", 2, 10f, 2f));
              v.Add(new Voltage("+5V", 3, 15f, 10f));
              v.Add(new Voltage("Vcore SoC", 4));
              v.Add(new Voltage("Vcore Misc", 5));

              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("PCH", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("VSoC MOS", 5));

              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));

              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));

              break;

            case Model.A320M_S2H_CF: // IT8686E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 29.4f, 45.3f));
              v.Add(new Voltage("+12V", 2, 10f, 2f));
              v.Add(new Voltage("+5V", 3, 15f, 10f));
              v.Add(new Voltage("CPU Vcore SoC", 4));
              v.Add(new Voltage("CPU VDDP", 5));
              v.Add(new Voltage("DRAM", 6));
              v.Add(new Voltage("+3V Standby", 7, 1, 1));
              v.Add(new Voltage("CMOS Battery", 8, 1, 1));
              v.Add(new Voltage("AVCC3", 9, 1, 1));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("Chipset", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("VSoC MOS", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan", 1));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan", 1));

              break;

            case Model.B360M_H: // IT8686E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 29.4f, 45.3f));
              v.Add(new Voltage("+12V", 2, 10f, 2f));
              v.Add(new Voltage("+5V", 3, 15f, 10f));
              v.Add(new Voltage("VCCSA", 5));
              v.Add(new Voltage("DIMM A/B", 6));
              v.Add(new Voltage("+3V Standby", 7, 1, 1));
              v.Add(new Voltage("CMOS Battery", 8, 1, 1));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("PCH", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("VRM MOS", 4));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan", 1));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan", 1));

              break;

            case Model.B360_AORUS_GAMING_3_WIFI_CF: // IT8688E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 29.4f, 45.3f));
              v.Add(new Voltage("+12V", 2, 10f, 2f));
              v.Add(new Voltage("+5V", 3, 15f, 10f));
              v.Add(new Voltage("CPU Vcore", 4, 0, 1));
              v.Add(new Voltage("CPU System Agent", 5, 0, 1));
              v.Add(new Voltage("DIMM A/B", 6, 0, 1));
              v.Add(new Voltage("+3V Standby", 7, 1, 1));
              v.Add(new Voltage("CMOS Battery", 8, 1, 1));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("Sensor #1", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("PCH", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("PCH Fan", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("PCH Fan", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));

              break;

            case Model.X570_AORUS_MASTER: // IT8688E
            case Model.X570_AORUS_ULTRA:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 29.4f, 45.3f));
              v.Add(new Voltage("+12V", 2, 10f, 2f));
              v.Add(new Voltage("+5V", 3, 15f, 10f));
              v.Add(new Voltage("Vcore SoC", 4));
              v.Add(new Voltage("VDDP", 5));
              v.Add(new Voltage("DIMM A/B", 6));
              v.Add(new Voltage("+3V Standby", 7, 1f, 10f));
              v.Add(new Voltage("CMOS Battery", 8, 1f, 10f));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("Sensor #1", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("PCH", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("PCH Fan", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("PCH Fan", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));

              break;

            case Model.X570_AORUS_PRO: // IT8688E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 29.4f, 45.3f));
              v.Add(new Voltage("+12V", 2, 10f, 2f));
              v.Add(new Voltage("+5V", 3, 15f, 10f));
              v.Add(new Voltage("Vcore SoC", 4));
              v.Add(new Voltage("VDDP", 5));
              v.Add(new Voltage("DIMM A/B", 6));
              v.Add(new Voltage("+3V Standby", 7, 10f, 10f));
              v.Add(new Voltage("CMOS Battery", 8, 10f, 10f));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("External #1", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("PCH", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("PCH Fan", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("PCH Fan", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));

              break;

            case Model.X570_GAMING_X: // IT8688E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 29.4f, 45.3f));
              v.Add(new Voltage("+12V", 2, 10f, 2f));
              v.Add(new Voltage("+5V", 3, 15f, 10f));
              v.Add(new Voltage("Vcore SoC", 4));
              v.Add(new Voltage("VDDP", 5));
              v.Add(new Voltage("DIMM A/B", 6));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("System #2", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("PCH", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("PCH Fan", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("PCH Fan", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));

              break;

            case Model.Z390_M_GAMING: // IT8688E
            case Model.Z390_AORUS_ULTRA:
            case Model.Z390_UD:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 6.49f, 10));
              v.Add(new Voltage("+12V", 2, 5f, 1));
              v.Add(new Voltage("+5V", 3, 1.5f, 1));
              v.Add(new Voltage("CPU VCCGT", 4));
              v.Add(new Voltage("CPU System Agent", 5));
              v.Add(new Voltage("VDDQ", 6));
              v.Add(new Voltage("DDRVTT", 7));
              v.Add(new Voltage("PCHCore", 8));
              v.Add(new Voltage("CPU VCCIO", 9));
              v.Add(new Voltage("DDRVPP", 10));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("PCH", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("System #2", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 3));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3", 3));

              break;

            case Model.Z390_AORUS_PRO:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 6.49f, 10));
              v.Add(new Voltage("+12V", 2, 5f, 1));
              v.Add(new Voltage("+5V", 3, 1.5f, 1));
              v.Add(new Voltage("CPU VCCGT", 4));
              v.Add(new Voltage("CPU System Agent", 5));
              v.Add(new Voltage("DDR", 6));
              v.Add(new Voltage("Voltage #7", 7, true));
              v.Add(new Voltage("+3V Standby", 8, 1f, 1f, -0.312f));
              v.Add(new Voltage("CMOS Battery", 9, 6f, 1f, 0.01f));
              v.Add(new Voltage("AVCC3", 10, 6f, 1f, 0.048f));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("PCH", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("Sensor #1/System #2", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));

              break;

            case Model.Z790_UD: // ITE IT8689E
            case Model.Z790_UD_AC: // ITE IT8689E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 6.49f, 10));
              v.Add(new Voltage("+12V", 2, 5f, 1));
              v.Add(new Voltage("+5V", 3, 1.5f, 1));
              v.Add(new Voltage("iGPU", 4));
              v.Add(new Voltage("CPU Input Auxiliary", 5));
              v.Add(new Voltage("Dual DDR5 5V", 6, 1.5f, 1));
              v.Add(new Voltage("+3V Standby", 7, 1, 1));
              v.Add(new Voltage("CMOS Battery", 8, 1, 1));
              v.Add(new Voltage("AVCC3", 9, true));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("Chipset", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("System #2", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3 / Pump", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3 / Pump", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));
              break;

            case Model.Z790_GAMING_X: // ITE IT8689E
            case Model.Z790_GAMING_X_AX: // ITE IT8689E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 6.49f, 10));
              v.Add(new Voltage("+12V", 2, 5f, 1));
              v.Add(new Voltage("+5V", 3, 1.5f, 1));
              v.Add(new Voltage("iGPU", 4));
              v.Add(new Voltage("CPU Input Auxiliary", 5));
              v.Add(new Voltage("Dual DDR5 5V", 6, 1.5f, 1));
              v.Add(new Voltage("+3V Standby", 7, 1, 1));
              v.Add(new Voltage("CMOS Battery", 8, 1, 1));
              v.Add(new Voltage("AVCC3", 9, true));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("Chipset", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("System #2", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 3));
              f.Add(new Fan("System Fan #4 / Pump", 4));
              f.Add(new Fan("CPU Optional Fan", 5));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3", 3));
              c.Add(new Ctrl("System Fan #4 / Pump", 4));
              c.Add(new Ctrl("CPU Optional Fan", 5));
              break;

            case Model.Z790_AORUS_PRO_X: // ITE IT8689E
            case Model.Z690_AORUS_PRO:
            case Model.Z690_AORUS_ULTRA: // ITE IT8689E
            case Model.Z690_AORUS_MASTER: // ITE IT8689E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 6.49f, 10));
              v.Add(new Voltage("+12V", 2, 5f, 1));
              v.Add(new Voltage("+5V", 3, 1.5f, 1));
              v.Add(new Voltage("iGPU VAXG", 4));
              v.Add(new Voltage("CPU Input Auxiliary", 5));
              v.Add(new Voltage("Dual DDR5 5V", 6, 1.5f, 1));
              v.Add(new Voltage("+3V Standby", 7, 1f, 1f));
              v.Add(new Voltage("CMOS Battery", 8, 1f, 1f));
              v.Add(new Voltage("AVCC3", 9, true));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("PCH", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("External #1", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3 / Pump", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3 / Pump", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));
              break;

            case Model.X870_AORUS_ELITE_WIFI7: // ITE IT8696E
            case Model.X870_AORUS_ELITE_WIFI7_ICE: // ITE IT8696E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 6.49F, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5F, 1));
              v.Add(new Voltage("CPU NB/SoC", 4, 0, 1));
              v.Add(new Voltage("CPU Misc", 5, 0, 1));
              v.Add(new Voltage("CPU VDDIO", 6));
              v.Add(new Voltage("DRAM VDD", 7));
              v.Add(new Voltage("DRAM VDDQ", 8));

              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("PCH", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("EC", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));
              break;

            case Model.Z690_GAMING_X_DDR4:
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("PCH", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("System #2", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              f.Add(new Fan("System Fan #4 / Pump", 5));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));
              c.Add(new Ctrl("System Fan #4 / Pump", 5));
              break;

            case Model.Z68A_D3H_B3: // IT8728F
              v.Add(new Voltage("CPU Termination", 0));
              v.Add(new Voltage("+3.3V", 1, 6.49f, 10));
              v.Add(new Voltage("+12V", 2, 30.9f, 10));
              v.Add(new Voltage("+5V", 3, 7.15f, 10));
              v.Add(new Voltage("Vcore", 5));
              v.Add(new Voltage("DIMM", 6));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("Power Fan", 2));
              f.Add(new Fan("System Fan #2", 3));

              break;

            case Model.P67A_UD3_B3: // IT8728F
            case Model.P67A_UD3R_B3: // IT8728F
            case Model.P67A_UD4_B3: // IT8728F
            case Model.Z68AP_D3: // IT8728F
            case Model.Z68X_UD3H_B3: // IT8728F
            case Model.Z68XP_UD3R: // IT8728F
              v.Add(new Voltage("CPU Termination", 0));
              v.Add(new Voltage("+3.3V", 1, 6.49f, 10));
              v.Add(new Voltage("+12V", 2, 30.9f, 10));
              v.Add(new Voltage("+5V", 3, 7.15f, 10));
              v.Add(new Voltage("Vcore", 5));
              v.Add(new Voltage("DIMM", 6));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #2", 1));
              f.Add(new Fan("Power Fan", 2));
              f.Add(new Fan("System Fan #1", 3));

              break;

            case Model.Z68X_UD7_B3: // IT8728F
              v.Add(new Voltage("CPU Termination", 0));
              v.Add(new Voltage("+3.3V", 1, 6.49f, 10));
              v.Add(new Voltage("+12V", 2, 30.9f, 10));
              v.Add(new Voltage("+5V", 3, 7.15f, 10));
              v.Add(new Voltage("Vcore", 5));
              v.Add(new Voltage("DIMM", 6));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("System #3", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("Power Fan", 1));
              f.Add(new Fan("System Fan #1", 2));
              f.Add(new Fan("System Fan #2", 3));
              f.Add(new Fan("System Fan #3", 4));

              break;

            case Model.X79_UD3: // IT8728F
              v.Add(new Voltage("CPU Termination", 0));
              v.Add(new Voltage("DIMM A/B", 1));
              v.Add(new Voltage("+12V", 2, 10, 2));
              v.Add(new Voltage("+5V", 3, 15, 10));
              v.Add(new Voltage("VIN4", 4));
              v.Add(new Voltage("VCore", 5));
              v.Add(new Voltage("DIMM C/D", 6));
              v.Add(new Voltage("+3V Standby", 7, 1, 1));
              v.Add(new Voltage("CMOS Battery", 8, 1, 1));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 1));
              t.Add(new Temperature("Northbridge", 2));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 3));
              f.Add(new Fan("System Fan #4", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));

              break;

            case Model.B550_AORUS_MASTER:
            case Model.B550_AORUS_PRO:
            case Model.B550_AORUS_PRO_AC:
            case Model.B550_AORUS_PRO_AX:
            case Model.B550_VISION_D:
              v.Add(new Voltage("Vcore", 0, 0, 1));
              v.Add(new Voltage("+3.3V", 1, 6.5F, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5F, 1));
              v.Add(new Voltage("Vcore SoC", 4, 0, 1));
              v.Add(new Voltage("VDDP", 5, 0, 1));
              v.Add(new Voltage("DIMM", 6, 0, 1));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("External #1", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("Chipset", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));

              break;

            case Model.B550_AORUS_ELITE:
            case Model.B550_AORUS_ELITE_AX:
            case Model.B550_GAMING_X:
            case Model.B550_UD_AC:
            case Model.B550M_AORUS_PRO:
            case Model.B550M_AORUS_PRO_AX:
              v.Add(new Voltage("Vcore", 0, 0, 1));
              v.Add(new Voltage("+3.3V", 1, 6.5F, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5F, 1));
              v.Add(new Voltage("Vcore SoC", 4, 0, 1));
              v.Add(new Voltage("VDDP", 5, 0, 1));
              v.Add(new Voltage("DIMM", 6, 0, 1));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("System #2", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("Chipset", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));

              break;

            case Model.B550I_AORUS_PRO_AX:
            case Model.B550M_AORUS_ELITE:
            case Model.B550M_GAMING:
            case Model.B550M_DS3H:
            case Model.B550M_DS3H_AC:
            case Model.B550M_S2H:
            case Model.B550M_H:
              v.Add(new Voltage("Vcore", 0, 0, 1));
              v.Add(new Voltage("+3.3V", 1, 6.5F, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5F, 1));
              v.Add(new Voltage("Vcore SoC", 4, 0, 1));
              v.Add(new Voltage("VDDP", 5, 0, 1));
              v.Add(new Voltage("DIMM", 6, 0, 1));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("VSoC MOS", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("Chipset", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));

              break;

            case Model.B660_DS3H_DDR4:
            case Model.B660_DS3H_AC_DDR4:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+3.3V", 1, 6.5F, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5F, 1));
              v.Add(new Voltage("iGPU", 4));
              v.Add(new Voltage("CPU Input Auxiliary", 5));
              v.Add(new Voltage("DIMM", 6));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("Chipset", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("System #2", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3 / Pump", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3 / Pump", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));

              break;

            case Model.B660M_DS3H_AX_DDR4:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("VAXG", 1));
              v.Add(new Voltage("CPU Input Auxiliary", 2));
              v.Add(new Voltage("DIMM A/B", 3));
              v.Add(new Voltage("+12V", 4));
              v.Add(new Voltage("+3.3V", 5));
              v.Add(new Voltage("+5V", 6));
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("PCH", 1));
              t.Add(new Temperature("PCIe x16", 2));
              t.Add(new Temperature("System #1", 3));
              t.Add(new Temperature("System #2", 4));
              t.Add(new Temperature("VRAM MOS", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 2));
              f.Add(new Fan("System Fan #2", 3));
              f.Add(new Fan("System Fan #3", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 2));
              c.Add(new Ctrl("System Fan #2", 3));
              c.Add(new Ctrl("System Fan #3", 4));

              break;

            case Model.X670E_AORUS_XTREME: // IT8689E
            case Model.X870E_AORUS_PRO: // ITE IT8696E
            case Model.X870E_AORUS_PRO_ICE: // ITE IT8696E
            case Model.X870E_AORUS_XTREME_AI_TOP: // ITE IT8696E
              v.Add(new Voltage("Vcore", 0, 0, 1));
              v.Add(new Voltage("+3.3V", 1, 6.49F, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5F, 1));
              v.Add(new Voltage("Vcore SoC", 4, 0, 1));
              v.Add(new Voltage("Vcore Misc", 5, 0, 1));
              v.Add(new Voltage("CPU VDDIO Memory", 6, 0, 1));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("PCH", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));
              t.Add(new Temperature("External #1", 5));
              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 3));
              f.Add(new Fan("CPU Optional Fan", 4));
              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));

              break;

            case Model.X670_AORUS_ELITE_AX:
              v.Add(new Voltage("Vcore", 0, 0, 1));
              v.Add(new Voltage("+3.3V", 1, 6.49F, 10));
              v.Add(new Voltage("+12V", 2, 5, 1));
              v.Add(new Voltage("+5V", 3, 1.5F, 1));
              v.Add(new Voltage("Vcore SoC", 4, 0, 1));
              v.Add(new Voltage("Vcore Misc", 5, 0, 1));
              v.Add(new Voltage("CPU VDDIO Memory", 6, 0, 1));
              v.Add(new Voltage("+3V Standby", 7, 10, 10, 0));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));

              t.Add(new Temperature("System #1", 0));
              t.Add(new Temperature("PCH", 1));
              t.Add(new Temperature("CPU", 2));
              t.Add(new Temperature("PCIe x16", 3));
              t.Add(new Temperature("VRM MOS", 4));

              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("System Fan #1", 1));
              f.Add(new Fan("System Fan #2", 2));
              f.Add(new Fan("System Fan #3", 3));
              f.Add(new Fan("CPU Optional Fan", 4));

              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("System Fan #1", 1));
              c.Add(new Ctrl("System Fan #2", 2));
              c.Add(new Ctrl("System Fan #3", 3));
              c.Add(new Ctrl("CPU Optional Fan", 4));

              break;

            default:
              if (superIO.Chip == Chip.IT8689E) {
                GetGigabyteIT8689EDefaultConfiguration(superIO, v, t, f, c);
                break;
              }

              v.Add(new Voltage("Voltage #1", 0, true));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("Voltage #3", 2, true));
              v.Add(new Voltage("Voltage #4", 3, true));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 10, 10, 0, true));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));

              for (int i = 0; i < superIO.Temperatures.Length; i++)
                t.Add(new Temperature("Temperature #" + (i + 1), i));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;
          }

          break;
        case Manufacturer.Biostar:
          switch (model) {
            case Model.B660GTN: //IT8613E
              // This board has some problems with their app controlling fans that I was able to replicate here so I guess is a BIOS problem with the pins.
              // Biostar is aware so expect changes in the control pins with new bios.
              // In the meantime, it's possible to control CPUFAN and CPUOPT1m but not SYSFAN1.
              // The parameters are extracted from the Biostar app config file.
              v.Add(new Voltage("Vcore", 0, 0, 1));
              v.Add(new Voltage("DIMM", 1, 0, 1));
              v.Add(new Voltage("+12V", 2, 5, 1)); // Reads higher than it should.
              v.Add(new Voltage("+5V", 3, 147, 100)); // Reads higher than it should.
              // Commented because I don't know if it makes sense.
              //v.Add(new Voltage("VCC ST", 4)); // Reads 4.2V.
              //v.Add(new Voltage("CPU Input Auxiliary", 5)); // Reads 2.2V.
              //v.Add(new Voltage("CPU GT", 6)); // Reads 2.6V.
              //v.Add(new Voltage("+3V Standby", 7, 10, 10)); // Reads 5.8V ?
              v.Add(new Voltage("CMOS Battery", 8, 10, 10)); // Reads higher than it should at 3.4V.
              t.Add(new Temperature("System 1", 0));
              t.Add(new Temperature("System 2", 1)); // Not sure what sensor is this.
              t.Add(new Temperature("CPU", 2));
              f.Add(new Fan("CPU Fan", 1));
              f.Add(new Fan("CPU Optional fan", 2));
              f.Add(new Fan("System Fan", 4));
              c.Add(new Ctrl("CPU Fan", 1));
              c.Add(new Ctrl("CPU Optional Fan", 2));
              c.Add(new Ctrl("System Fan", 4));

              break;

            case Model.X670E_Valkyrie: //IT8625E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("+12V", 2, 10, 2));
              // Voltage of unknown use
              v.Add(new Voltage("Voltage #4", 3, true));
              // The biostar utility shows CPU MISC Voltage.
              v.Add(new Voltage("Voltage #5", 4));
              v.Add(new Voltage("VDDP", 5));
              v.Add(new Voltage("VSOC", 6));

              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("VRM", 1));
              t.Add(new Temperature("System", 2));

              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("CPU Optional Fan", 1));
              for (int i = 2; i < superIO.Fans.Length; i++)
                f.Add(new Fan($"System Fan #{i - 1}", i));

              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("CPU Optional Fan", 1));
              for (int i = 2; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl($"System Fan #{i - 1}", i));

              break;

            default:
              v.Add(new Voltage("Voltage #1", 0, true));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("Voltage #3", 2, true));
              v.Add(new Voltage("Voltage #4", 3, true));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 10, 10, 0, true));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));

              for (int i = 0; i < superIO.Temperatures.Length; i++)
                t.Add(new Temperature("Temperature #" + (i + 1), i));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;
          }

          break;
        case Manufacturer.Shuttle:
          switch (model) {
            case Model.FH67: // IT8772E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM", 1));
              v.Add(new Voltage("PCH VCCIO", 2));
              v.Add(new Voltage("CPU VCCIO", 3));
              v.Add(new Voltage("Graphics", 4));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("System", 0));
              t.Add(new Temperature("CPU", 1));
              f.Add(new Fan("Fan #1", 0));
              f.Add(new Fan("CPU Fan", 1));

              break;

            default:
              v.Add(new Voltage("Voltage #1", 0, true));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("Voltage #3", 2, true));
              v.Add(new Voltage("Voltage #4", 3, true));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 10, 10, 0, true));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));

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
          v.Add(new Voltage("Voltage #1", 0, true));
          v.Add(new Voltage("Voltage #2", 1, true));
          v.Add(new Voltage("Voltage #3", 2, true));
          v.Add(new Voltage("Voltage #4", 3, true));
          v.Add(new Voltage("Voltage #5", 4, true));
          v.Add(new Voltage("Voltage #6", 5, true));
          v.Add(new Voltage("Voltage #7", 6, true));
          v.Add(new Voltage("+3V Standby", 7, 10, 10, 0, true));
          v.Add(new Voltage("CMOS Battery", 8, 10, 10));

          for (int i = 0; i < superIO.Temperatures.Length; i++)
            t.Add(new Temperature("Temperature #" + (i + 1), i));

          for (int i = 0; i < superIO.Fans.Length; i++)
            f.Add(new Fan("Fan #" + (i + 1), i));

          for (int i = 0; i < superIO.Controls.Length; i++)
            c.Add(new Ctrl("Fan Control #" + (i + 1), i));

          break;
      }
    }

    private static void GetIteConfigurationsC(ISuperIO superIO, Manufacturer manufacturer, Model model, IList<Voltage> v, IList<Temperature> t, IList<Fan> f, IList<Ctrl> c) {
      switch (manufacturer) {
        case Manufacturer.Gigabyte:
          switch (model) {
            case Model.X570_AORUS_MASTER: // IT879XE
            case Model.X570_AORUS_PRO:
            case Model.X570_AORUS_ULTRA:
            case Model.B550_AORUS_MASTER:
            case Model.B550_AORUS_PRO:
            case Model.B550_AORUS_PRO_AC:
            case Model.B550_AORUS_PRO_AX:
            case Model.B550_VISION_D:
              v.Add(new Voltage("VIN0", 0));
              v.Add(new Voltage("DDRVTT AB", 1));
              v.Add(new Voltage("Chipset Core", 2));
              v.Add(new Voltage("Voltage #4", 3, true));
              v.Add(new Voltage("CPU VDD18", 4));
              v.Add(new Voltage("PM_CLDO12", 5));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 1f, 1f));
              v.Add(new Voltage("CMOS Battery", 8, 1f, 1f));
              t.Add(new Temperature("PCIe x8", 0));
              t.Add(new Temperature("External #2", 1));
              t.Add(new Temperature("System #2", 2));
              f.Add(new Fan("System Fan #5 / Pump", 0));
              f.Add(new Fan("System Fan #6 / Pump", 1));
              f.Add(new Fan("System Fan #4", 2));
              c.Add(new Ctrl("System Fan #5 / Pump", 0));
              c.Add(new Ctrl("System Fan #6 / Pump", 1));
              c.Add(new Ctrl("System Fan #4", 2));

              break;

            case Model.X470_AORUS_GAMING_7_WIFI: // ITE IT8792
              v.Add(new Voltage("VIN0", 0, 0, 1));
              v.Add(new Voltage("DDR VTT", 1, 0, 1));
              v.Add(new Voltage("Chipset Core", 2, 0, 1));
              v.Add(new Voltage("VIN3", 3, 0, 1));
              v.Add(new Voltage("CPU VDD18", 4, 0, 1));
              v.Add(new Voltage("Chipset Core +2.5V", 5, 0.5F, 1));
              v.Add(new Voltage("+3V Standby", 6, 1, 10));
              v.Add(new Voltage("CMOS Battery", 7, 0.7F, 1));
              t.Add(new Temperature("PCIe x8", 0));
              t.Add(new Temperature("System #2", 2));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;

            case Model.Z390_AORUS_PRO: // IT879XE
              v.Add(new Voltage("VCore", 0));
              v.Add(new Voltage("DDRVTT AB", 1));
              v.Add(new Voltage("Chipset Core", 2));
              v.Add(new Voltage("VIN3", 3, true));
              v.Add(new Voltage("VCCIO", 4));
              v.Add(new Voltage("Voltage #7", 5, true));
              v.Add(new Voltage("DDR VPP", 6));
              v.Add(new Voltage("+3V Standby", 7, 1f, 1f));
              v.Add(new Voltage("CMOS Battery", 8, 1f, 1f));
              t.Add(new Temperature("PCIe x8", 0));
              t.Add(new Temperature("External #2", 1));
              t.Add(new Temperature("System #2", 2));
              f.Add(new Fan("System Fan #5 / Pump", 0));
              f.Add(new Fan("System Fan #6 / Pump", 1));
              f.Add(new Fan("System Fan #4", 2));
              c.Add(new Ctrl("System Fan #5 / Pump", 0));
              c.Add(new Ctrl("System Fan #6 / Pump", 1));
              c.Add(new Ctrl("System Fan #4", 2));

              break;

            case Model.Z790_AORUS_PRO_X: // ITE IT87952E
            case Model.Z690_AORUS_PRO:
            case Model.Z690_AORUS_MASTER: // ITE IT87952E
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DIMM I/O", 1));
              v.Add(new Voltage("Chipset +0.82V", 2));
              v.Add(new Voltage("Voltage #4", 3, true));
              v.Add(new Voltage("CPU System Agent", 4));
              v.Add(new Voltage("Chipset +1.8V", 5));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("PCIe x4", 0));
              t.Add(new Temperature("External #2", 1));
              t.Add(new Temperature("System #2", 2));
              f.Add(new Fan("System Fan #5 / Pump", 0));
              f.Add(new Fan("System Fan #6 / Pump", 1));
              f.Add(new Fan("System Fan #4", 2));
              c.Add(new Ctrl("System Fan #5 / Pump", 0));
              c.Add(new Ctrl("System Fan #6 / Pump", 1));
              c.Add(new Ctrl("System Fan #4", 2));
              break;

            case Model.X870E_AORUS_PRO:
            case Model.X870E_AORUS_PRO_ICE: // ITE IT87952E
            case Model.X870E_AORUS_XTREME_AI_TOP: // ITE IT87952E
              v.Add(new Voltage("VIN0", 0));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("PM_VCC18", 2));
              v.Add(new Voltage("VIN3", 3));
              v.Add(new Voltage("CPU VDD18", 4));
              v.Add(new Voltage("PM_VDD1V", 5));
              v.Add(new Voltage("VIN6", 6));
              v.Add(new Voltage("+3V Standby", 7, 1, 1));
              v.Add(new Voltage("CMOS Battery", 8, 1, 1));
              t.Add(new Temperature("PCIe x4", 0));
              t.Add(new Temperature("External #2", 1));
              t.Add(new Temperature("System #2", 2));
              f.Add(new Fan("System Fan #5 / Pump", 0));
              f.Add(new Fan("System Fan #6 / Pump", 1));
              f.Add(new Fan("System Fan #4 ", 2));
              c.Add(new Ctrl("System Fan #5 / Pump", 0));
              c.Add(new Ctrl("System Fan #6 / Pump", 1));
              c.Add(new Ctrl("System Fan #4", 2));
              break;

            case Model.X870_AORUS_ELITE_WIFI7: // ITE IT87952E
            case Model.X870_AORUS_ELITE_WIFI7_ICE: // ITE IT87952E
              v.Add(new Voltage("Voltage #1", 0, true));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("Voltage #3", 2, true));
              v.Add(new Voltage("Voltage #4", 3, true));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 10, 10));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));
              t.Add(new Temperature("PCIe x4", 0));
              t.Add(new Temperature("External #2", 1));
              t.Add(new Temperature("System #2", 2));
              f.Add(new Fan("System Fan #5 / Pump", 0));
              f.Add(new Fan("System Fan #6 / Pump", 1));
              f.Add(new Fan("System Fan #4", 2));
              c.Add(new Ctrl("System Fan #5 / Pump", 0));
              c.Add(new Ctrl("System Fan #6 / Pump", 1));
              c.Add(new Ctrl("System Fan #4", 2));
              break;

            default:
              v.Add(new Voltage("Voltage #1", 0, true));
              v.Add(new Voltage("Voltage #2", 1, true));
              v.Add(new Voltage("Voltage #3", 2, true));
              v.Add(new Voltage("Voltage #4", 3, true));
              v.Add(new Voltage("Voltage #5", 4, true));
              v.Add(new Voltage("Voltage #6", 5, true));
              v.Add(new Voltage("Voltage #7", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 10, 10, 0, true));
              v.Add(new Voltage("CMOS Battery", 8, 10, 10));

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
          v.Add(new Voltage("Voltage #1", 0, true));
          v.Add(new Voltage("Voltage #2", 1, true));
          v.Add(new Voltage("Voltage #3", 2, true));
          v.Add(new Voltage("Voltage #4", 3, true));
          v.Add(new Voltage("Voltage #5", 4, true));
          v.Add(new Voltage("Voltage #6", 5, true));
          v.Add(new Voltage("Voltage #7", 6, true));
          v.Add(new Voltage("+3V Standby", 7, 10, 10, 0, true));
          v.Add(new Voltage("CMOS Battery", 8, 10, 10));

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
