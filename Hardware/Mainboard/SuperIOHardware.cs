/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  The per-board sensor names and voltage, temperature and fan mappings are
  ported from LibreHardwareMonitor (MPL-2.0),
  LibreHardwareMonitorLib/Hardware/Motherboard/SuperIOHardware.cs. They are
  split by chip vendor into the SuperIOHardware.*.cs files.

*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using OpenHardwareMonitor.Hardware.LPC;

namespace OpenHardwareMonitor.Hardware.Mainboard {
  internal sealed partial class SuperIOHardware : Hardware {

    private readonly Mainboard mainboard;
    private readonly ISuperIO superIO;
    private readonly Model model;

    private readonly List<Sensor> voltages = new List<Sensor>();
    private readonly List<Sensor> temperatures = new List<Sensor>();
    private readonly List<Sensor> fans = new List<Sensor>();
    private readonly List<Sensor> controls = new List<Sensor>();

    private delegate float? ReadValueDelegate(int index);
    private delegate void UpdateDelegate();

    // delegates for mainboard specific sensor reading code
    private readonly ReadValueDelegate readVoltage;
    private readonly ReadValueDelegate readTemperature;
    private readonly ReadValueDelegate readFan;
    private readonly ReadValueDelegate readControl;

    // delegate for post update mainboard specific code
    private readonly UpdateDelegate postUpdate;

    // mainboard specific mutex
    private readonly Mutex mutex;

    /// <param name="index">The position of this chip among chips of the
    /// same type. The first keeps the plain identifier, so existing settings
    /// stay attached to it.</param>
    public SuperIOHardware(Mainboard mainboard, ISuperIO superIO,
      Manufacturer manufacturer, Model model, ISettings settings,
      int index = 0)
      : base(ChipName.GetName(superIO.Chip), CreateIdentifier(superIO, index),
        settings)
    {
      this.mainboard = mainboard;
      this.superIO = superIO;
      this.model = model;

      IList<Voltage> v;
      IList<Temperature> t;
      IList<Fan> f;
      IList<Ctrl> c;
      GetBoardSpecificConfiguration(superIO, manufacturer, model, index,
        out v, out t, out f, out c,
        out readVoltage, out readTemperature, out readFan, out readControl,
        out postUpdate, out mutex);

      CreateVoltageSensors(superIO, settings, v);
      CreateTemperatureSensors(superIO, settings, t);
      CreateFanSensors(superIO, settings, f);
      CreateControlSensors(superIO, settings, c);
    }

    private static Identifier CreateIdentifier(ISuperIO superIO, int index) {
      string chip = superIO.Chip.ToString().ToLowerInvariant();
      return index == 0 ? new Identifier("lpc", chip) :
        new Identifier("lpc", chip,
          index.ToString(CultureInfo.InvariantCulture));
    }

    private void CreateControlSensors(ISuperIO superIO, ISettings settings,
      IList<Ctrl> c)
    {
      foreach (Ctrl ctrl in c) {
        int index = ctrl.Index;
        if (index < superIO.Controls.Length) {
          Sensor sensor = new Sensor(ctrl.Name, index, SensorType.Control,
            this, settings);
          // Fan control has been checked on real hardware only on the IT8689E.
          Control control = new Control(sensor, settings, 0, 100, superIO.Chip == Chip.IT8689E);
          control.ControlModeChanged += (cc) => {
            switch (cc.ControlMode) {
              case ControlMode.Undefined:
                return;
              case ControlMode.Default:
                WriteControl(index, null);
                break;
              case ControlMode.Software:
                WriteControl(index, (byte)(cc.SoftwareValue * 2.55));
                break;
              default:
                return;
            }
          };
          control.SoftwareControlValueChanged += (cc) => {
            if (cc.ControlMode == ControlMode.Software)
              WriteControl(index, (byte)(cc.SoftwareValue * 2.55));
          };

          switch (control.ControlMode) {
            case ControlMode.Undefined:
              break;
            case ControlMode.Default:
              WriteControl(index, null);
              break;
            case ControlMode.Software:
              WriteControl(index, (byte)(control.SoftwareValue * 2.55));
              break;
            default:
              break;
          }

          sensor.Control = control;
          controls.Add(sensor);
          ActivateSensor(sensor);
        }
      }
    }

    private void CreateFanSensors(ISuperIO superIO, ISettings settings,
      IList<Fan> f)
    {
      foreach (Fan fan in f) {
        if (fan.Index < superIO.Fans.Length) {
          Sensor sensor = new Sensor(fan.Name, fan.Index, SensorType.Fan,
            this, settings);
          fans.Add(sensor);
        }
      }
    }

    private void CreateTemperatureSensors(ISuperIO superIO, ISettings settings,
      IList<Temperature> t)
    {
      foreach (Temperature temperature in t)
        if (temperature.Index < superIO.Temperatures.Length) {
          Sensor sensor = new Sensor(temperature.Name, temperature.Index,
            SensorType.Temperature, this, new[] {
          new ParameterDescription("Offset [°C]", "Temperature offset.", 0)
        }, settings);
          temperatures.Add(sensor);
        }
    }

    private void CreateVoltageSensors(ISuperIO superIO, ISettings settings,
      IList<Voltage> v)
    {
      const string formula = "Voltage = value + (value - Vf) * Ri / Rf.";
      foreach (Voltage voltage in v)
        if (voltage.Index < superIO.Voltages.Length) {
          Sensor sensor = new Sensor(voltage.Name, voltage.Index,
            voltage.Hidden, SensorType.Voltage, this, new[] {
            new ParameterDescription("Ri [kΩ]", "Input resistance.\n" +
              formula, voltage.Ri),
            new ParameterDescription("Rf [kΩ]", "Reference resistance.\n" +
              formula, voltage.Rf),
            new ParameterDescription("Vf [V]", "Reference voltage.\n" +
              formula, voltage.Vf)
            }, settings);
          voltages.Add(sensor);
        }
    }

    // Fallback for Gigabyte IT8689E boards without their own entry. Channels
    // wired the same way on every Gigabyte IT8689E board that
    // LibreHardwareMonitor maps (B560M, B650, B660, Z690, Z790, X670E) get
    // names and dividers. Channels that differ between those boards keep
    // numbered names. VIN6 (DDR4 VDD read directly on some boards, DDR5 5 V
    // behind a 1.5:1 divider on others) and AVCC3 are hidden.
    private static void GetGigabyteIT8689EDefaultConfiguration(
      ISuperIO superIO, IList<Voltage> v, IList<Temperature> t, IList<Fan> f,
      IList<Ctrl> c)
    {
      v.Add(new Voltage("CPU VCore", 0));
      v.Add(new Voltage("+3.3V", 1, 6.49f, 10));
      v.Add(new Voltage("+12V", 2, 5f, 1));
      v.Add(new Voltage("+5V", 3, 1.5f, 1));
      v.Add(new Voltage("Voltage #5", 4));
      v.Add(new Voltage("Voltage #6", 5));
      v.Add(new Voltage("Voltage #7", 6, true));
      v.Add(new Voltage("Standby +3.3V", 7, 10, 10));
      v.Add(new Voltage("VBat", 8, 10, 10));
      v.Add(new Voltage("AVCC3", 9, 10, 10, 0, true));
      t.Add(new Temperature("System 1", 0));
      t.Add(new Temperature("PCH", 1));
      t.Add(new Temperature("CPU", 2));
      t.Add(new Temperature("PCIEX16", 3));
      t.Add(new Temperature("VRM MOS", 4));
      for (int i = 5; i < superIO.Temperatures.Length; i++)
        t.Add(new Temperature("Temperature #" + (i + 1), i));
      f.Add(new Fan("CPU Fan", 0));
      f.Add(new Fan("System Fan #1", 1));
      f.Add(new Fan("System Fan #2", 2));
      for (int i = 3; i < superIO.Fans.Length; i++)
        f.Add(new Fan("Fan #" + (i + 1), i));
      c.Add(new Ctrl("CPU Fan", 0));
      c.Add(new Ctrl("System Fan #1", 1));
      c.Add(new Ctrl("System Fan #2", 2));
      for (int i = 3; i < superIO.Controls.Length; i++)
        c.Add(new Ctrl("Fan Control #" + (i + 1), i));
    }

    public override HardwareType HardwareType {
      get { return HardwareType.SuperIO; }
    }

    public override IHardware Parent {
      get { return mainboard; }
    }

    public override string GetReport() {
      return superIO.GetReport();
    }

    // The chips' SetControl waits only 10 ms for the bus lock shared with
    // other monitoring programs and then drops the write without a word,
    // while the control already remembers the new duty - so a dropped write
    // (even the one to full speed of a fail-safe) was never written again.
    private const int WriteWaitMilliseconds = 250;
    private const int FanRestoreWaitMilliseconds = 2000;
    private readonly Dictionary<int, byte?> pendingControls = new Dictionary<int, byte?>();

    /// <summary>
    /// Writes a fan's duty (null: back to automatic), waiting for the bus
    /// lock; a write that still cannot get it is kept and written at the
    /// next update.
    /// </summary>
    private void WriteControl(int index, byte? value, int waitMilliseconds = WriteWaitMilliseconds) {
      lock (pendingControls) {
        if (!Ring0.WaitIsaBusMutex(waitMilliseconds)) {
          pendingControls[index] = value;
          return;
        }
        try {
          pendingControls.Remove(index);
          superIO.SetControl(index, value);
        } finally {
          Ring0.ReleaseIsaBusMutex();
        }
      }
    }

    private void WritePendingControls() {
      KeyValuePair<int, byte?>[] waiting;
      lock (pendingControls) {
        if (pendingControls.Count == 0)
          return;
        waiting = new KeyValuePair<int, byte?>[pendingControls.Count];
        ((ICollection<KeyValuePair<int, byte?>>)pendingControls).CopyTo(waiting, 0);
      }
      foreach (KeyValuePair<int, byte?> pair in waiting)
        WriteControl(pair.Key, pair.Value);
    }

    // The chips skip an update without a word when the bus lock shared with
    // other monitoring programs is busy, and their readings then stay what
    // they were. For a moment that is right; but a program that keeps the
    // lock for long left temperatures frozen, and a fan curve following one
    // went on trusting it. After this long without the bus, temperatures and
    // fan speeds are no reading, which the curves answer with their fail-safe.
    internal const double StaleSeconds = 10;
    private DateTime? busBusySince;
    private bool readingsStale;

    private bool UpdateChip() {
      if (!Ring0.WaitIsaBusMutex(10)) {
        DateTime now = MonotonicTime.Now;
        busBusySince ??= now;
        return (now - busBusySince.Value).TotalSeconds < StaleSeconds;
      }
      try {
        busBusySince = null;
        superIO.Update();
        return true;
      } finally {
        Ring0.ReleaseIsaBusMutex();
      }
    }

    public override void Update() {
      WritePendingControls();
      if (!UpdateChip()) {
        if (!readingsStale) {
          readingsStale = true;
          Maintenance.ApplicationLog.Warning(Name + ": another program has held the hardware bus for " +
            StaleSeconds.ToString("0", CultureInfo.InvariantCulture) +
            " s; its temperatures and fan speeds show no reading until the bus is free again.");
        }
        foreach (Sensor sensor in temperatures)
          sensor.Value = null;
        foreach (Sensor sensor in fans)
          sensor.Value = null;
        return;
      }
      readingsStale = false;

      foreach (Sensor sensor in voltages) {
        float? value = readVoltage(sensor.Index);
        if (value.HasValue) {
          sensor.Value = value + (value - sensor.Parameters[2].Value) *
            sensor.Parameters[0].Value / sensor.Parameters[1].Value;
          ActivateSensor(sensor);
        }
      }

      foreach (Sensor sensor in temperatures) {
        float? value = readTemperature(sensor.Index);
        if (!value.HasValue && model == Model.X570_MS7C35)
          value = ReadMs7C35Thermistor(sensor.Index);
        if (value.HasValue) {
          sensor.Value = value + sensor.Parameters[0].Value;
          ActivateSensor(sensor);
        }
      }

      foreach (Sensor sensor in fans) {
        float? value = readFan(sensor.Index);
        if (value.HasValue) {
          sensor.Value = value;
          if (value.Value > 0)
            ActivateSensor(sensor);
        }
      }

      foreach (Sensor sensor in controls) {
        float? value = readControl(sensor.Index);
        sensor.Value = value;
      }

      postUpdate();
    }

    // The MSI X570 MS-7C35 wires the CPU MOS and PCH thermistors to voltage
    // inputs 6 and 11 (LibreHardwareMonitor). Temperature indices 24 and 25
    // are those virtual channels.
    private float? ReadMs7C35Thermistor(int index) {
      float? voltage = null;
      if (index == 24)
        voltage = readVoltage(6);
      else if (index == 25)
        voltage = readVoltage(11);

      if (!voltage.HasValue || voltage.Value <= 0)
        return null;

      // Thermistor resistance, then the Steinhart-Hart B equation.
      double r = 10000.0 * voltage.Value / (2.048 - 1.0);
      double kelvin = 298.15 * 3435.0 /
        (298.15 * Math.Log(r / 10000.0) + 3435.0);
      return (float)(kelvin - 273.15);
    }

    public override void Close() {
      foreach (Sensor sensor in controls) {
        // restore all controls back to default
        WriteControl(sensor.Index, null, FanRestoreWaitMilliseconds);
      }
      mutex?.Close();
      base.Close();
    }

    private sealed class Voltage {
      public readonly string Name;
      public readonly int Index;
      public readonly float Ri;
      public readonly float Rf;
      public readonly float Vf;
      public readonly bool Hidden;

      public Voltage(string name, int index, bool hidden = false) :
        this(name, index, 0, 1, 0, hidden) { }

      public Voltage(string name, int index,
        float ri, float rf, float vf = 0, bool hidden = false)
      {
        this.Name = name;
        this.Index = index;
        this.Ri = ri;
        this.Rf = rf;
        this.Vf = vf;
        this.Hidden = hidden;
      }
    }

    private sealed class Temperature {
      public readonly string Name;
      public readonly int Index;

      public Temperature(string name, int index) {
        this.Name = name;
        this.Index = index;
      }
    }

    private sealed class Fan {
      public readonly string Name;
      public readonly int Index;

      public Fan(string name, int index) {
        this.Name = name;
        this.Index = index;
      }
    }

    private sealed class Ctrl {
      public readonly string Name;
      public readonly int Index;

      public Ctrl(string name, int index) {
        this.Name = name;
        this.Index = index;
      }
    }

    private static void GetBoardSpecificConfiguration
    (
      ISuperIO superIO,
      Manufacturer manufacturer,
      Model model,
      int superIOIndex,
      out IList<Voltage> v,
      out IList<Temperature> t,
      out IList<Fan> f,
      out IList<Ctrl> c,
      out ReadValueDelegate readVoltage,
      out ReadValueDelegate readTemperature,
      out ReadValueDelegate readFan,
      out ReadValueDelegate readControl,
      out UpdateDelegate postUpdate,
      out Mutex mutex) {
      readVoltage = index => superIO.Voltages[index];
      readTemperature = index => superIO.Temperatures[index];
      readFan = index => superIO.Fans[index];
      readControl = index => superIO.Controls[index];

      postUpdate = () => { };
      mutex = null;

      v = new List<Voltage>();
      t = new List<Temperature>();
      f = new List<Fan>();
      c = new List<Ctrl>();

      switch (superIO.Chip) {
        case Chip.IT8705F:
        case Chip.IT8712F:
        case Chip.IT8716F:
        case Chip.IT8718F:
        case Chip.IT8720F:
        case Chip.IT8726F:
          GetIteConfigurationsA(superIO, manufacturer, model, v, t, f, c, ref readFan, ref postUpdate, ref mutex);
          break;

        case Chip.IT8613E:
        case Chip.IT8620E:
        case Chip.IT8625E:
        case Chip.IT8628E:
        case Chip.IT8631E:
        case Chip.IT8638E:
        case Chip.IT8655E:
        case Chip.IT8665E:
        case Chip.IT8686E:
        case Chip.IT8688E:
        case Chip.IT8689E:
        case Chip.IT8721F:
        case Chip.IT8728F:
        case Chip.IT8771E:
        case Chip.IT8772E:
        case Chip.IT8696E:
          GetIteConfigurationsB(superIO, manufacturer, model, v, t, f, c);
          break;

        case Chip.IT87952E:
        case Chip.IT879XE:
        case Chip.IT8790E:
          GetIteConfigurationsC(superIO, manufacturer, model, v, t, f, c);
          break;

        case Chip.F71858:
          v.Add(new Voltage("VCC3V", 0, 150, 150));
          v.Add(new Voltage("VSB3V", 1, 150, 150));
          v.Add(new Voltage("Battery", 2, 150, 150));

          for (int i = 0; i < superIO.Temperatures.Length; i++)
            t.Add(new Temperature("Temperature #" + (i + 1), i));

          for (int i = 0; i < superIO.Fans.Length; i++)
            f.Add(new Fan("Fan #" + (i + 1), i));

          break;

        case Chip.F71808E:
        case Chip.F71862:
        case Chip.F71869:
        case Chip.F71869A:
        case Chip.F71882:
        case Chip.F71889AD:
        case Chip.F71889ED:
        case Chip.F71889F:
          GetFintekConfiguration(superIO, manufacturer, model, v, t, f, c);
          break;

        case Chip.W83627EHF:
          GetWinbondConfigurationEhf(manufacturer, model, v, t, f, c);
          break;

        case Chip.W83627DHG:
        case Chip.W83627DHGP:
        case Chip.W83667HG:
        case Chip.W83667HGB:
          GetWinbondConfigurationHg(manufacturer, model, v, t, f, c);
          break;

        case Chip.W83627HF:
          v.Add(new Voltage("Vcore", 0));
          v.Add(new Voltage("Voltage #2", 1, true));
          v.Add(new Voltage("Voltage #3", 2, true));
          v.Add(new Voltage("AVCC", 3, 34, 51));
          v.Add(new Voltage("Voltage #5", 4, true));
          v.Add(new Voltage("+5VSB", 5, 34, 51));
          v.Add(new Voltage("CMOS Battery", 6));
          t.Add(new Temperature("CPU", 0));
          t.Add(new Temperature("Auxiliary", 1));
          t.Add(new Temperature("System", 2));
          f.Add(new Fan("System Fan", 0));
          f.Add(new Fan("CPU Fan", 1));
          f.Add(new Fan("Auxiliary Fan", 2));
          c.Add(new Ctrl("Fan 1", 0));
          c.Add(new Ctrl("Fan 2", 1));
          break;

        case Chip.W83627THF:
        case Chip.W83687THF:
          v.Add(new Voltage("Vcore", 0));
          v.Add(new Voltage("Voltage #2", 1, true));
          v.Add(new Voltage("Voltage #3", 2, true));
          v.Add(new Voltage("AVCC", 3, 34, 51));
          v.Add(new Voltage("Voltage #5", 4, true));
          v.Add(new Voltage("+5VSB", 5, 34, 51));
          v.Add(new Voltage("CMOS Battery", 6));
          t.Add(new Temperature("CPU", 0));
          t.Add(new Temperature("Auxiliary", 1));
          t.Add(new Temperature("System", 2));
          f.Add(new Fan("System Fan", 0));
          f.Add(new Fan("CPU Fan", 1));
          f.Add(new Fan("Auxiliary Fan", 2));
          c.Add(new Ctrl("System Fan", 0));
          c.Add(new Ctrl("CPU Fan", 1));
          c.Add(new Ctrl("Auxiliary Fan", 2));
          break;

        case Chip.NCT5585D:
          switch (manufacturer) {
            case Manufacturer.ASRock when model == Model.X870E_NOVA_WIFI:
              // Voltages
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("DRAM", 1));
              v.Add(new Voltage("+3.3V (AVCC)", 2, 34, 34));
              v.Add(new Voltage("+3.3V (3VCC)", 3, 34, 34));
              v.Add(new Voltage("VDD Misc", 4));
              v.Add(new Voltage("3VSB", 7, 34, 34));
              v.Add(new Voltage("VBat", 8, 34, 34));
              v.Add(new Voltage("Voltage #2", 12));
              v.Add(new Voltage("Voltage #3", 13));
              v.Add(new Voltage("Voltage #7", 14));
              v.Add(new Voltage("Voltage #9", 15));

              // Temperatures
              t.Add(new Temperature("MOS", 1));
              t.Add(new Temperature("CPU (PECI)", 2));
              t.Add(new Temperature("Auxiliary 3", 3)); // AUXTIN3

              // Fans
              f.Add(new Fan("MOS Fan", 1));

              // Controls
              c.Add(new Ctrl("MOS Fan", 1));
              break;
          }
          break;

        case Chip.NCT6771F:
        case Chip.NCT6776F:
          GetNuvotonConfigurationF(superIO, manufacturer, model, v, t, f, c);
          break;

        case Chip.NCT610X:
          switch (manufacturer) {
            case Manufacturer.Supermicro when model == Model.X11SWN_E:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("+12V", 1, 94, 10.25f));
              v.Add(new Voltage("AVSB", 2, 34, 34));
              v.Add(new Voltage("3VCC", 3, 34, 34));
              v.Add(new Voltage("+5V", 4, 14, 8.2f));
              v.Add(new Voltage("VDIMM", 5));
              v.Add(new Voltage("3VSB", 6, 34, 34));
              v.Add(new Voltage("VBat", 7, 34, 34));
              t.Add(new Temperature("System", 1));
              t.Add(new Temperature("Peripheral", 2));
              t.Add(new Temperature("CPU Core", 4));

              f.Add(new Fan("Fan #1", 1));

              c.Add(new Ctrl("Fan #1", 1));

              break;

            default:
              v.Add(new Voltage("Vcore", 0));
              v.Add(new Voltage("Voltage #0", 1, true));
              v.Add(new Voltage("AVCC", 2, 34, 34));
              v.Add(new Voltage("+3.3V", 3, 34, 34));
              v.Add(new Voltage("Voltage #1", 4, true));
              v.Add(new Voltage("Voltage #2", 5, true));
              v.Add(new Voltage("Reserved", 6, true));
              v.Add(new Voltage("+3V Standby", 7, 34, 34));
              v.Add(new Voltage("CMOS Battery", 8, 34, 34));
              v.Add(new Voltage("Voltage #10", 9, true));
              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("Auxiliary", 1));
              t.Add(new Temperature("System0", 2));
              t.Add(new Temperature("System1", 3));
              t.Add(new Temperature("System2", 4));
              t.Add(new Temperature("System3", 5));

              for (int i = 0; i < superIO.Fans.Length; i++)
                f.Add(new Fan("Fan #" + (i + 1), i));

              for (int i = 0; i < superIO.Controls.Length; i++)
                c.Add(new Ctrl("Fan Control #" + (i + 1), i));

              break;
          }

          break;

        case Chip.NCT6779D:
        case Chip.NCT6791D:
        case Chip.NCT6792D:
        case Chip.NCT6792DA:
        case Chip.NCT6793D:
        case Chip.NCT6795D:
        case Chip.NCT6796D:
        case Chip.NCT6796DR:
        case Chip.NCT6796DS:
        case Chip.NCT6797D:
        case Chip.NCT6798D:
        case Chip.NCT6799D:
        case Chip.NCT6701D:
        case Chip.NCT6683D:
          GetNuvotonConfigurationD(superIO, manufacturer, model, superIOIndex, v, t, f, c);
          break;

        case Chip.NCT6686D:
        case Chip.NCT6687D:
          switch (manufacturer) {
            case Manufacturer.ASRock when model == Model.Z790_Taichi:
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("Motherboard", 1));
              t.Add(new Temperature("MOS", 2));

              f.Add(new Fan("CPU Fan #1", 0));
              f.Add(new Fan("Chassis Fan #4", 1));
              f.Add(new Fan("CPU Fan #2", 2));
              f.Add(new Fan("Chassis Fan #2", 3));
              f.Add(new Fan("Chassis Fan #1", 4));
              f.Add(new Fan("MOS Fan #1", 5));

              c.Add(new Ctrl("CPU Fan #1", 0));
              c.Add(new Ctrl("Chassis Fan #4", 1));
              c.Add(new Ctrl("CPU Fan #2", 2));
              c.Add(new Ctrl("Chassis Fan #2", 3));
              c.Add(new Ctrl("Chassis Fan #1", 4));
              c.Add(new Ctrl("MOS Fan #1", 5));
              break;
            case Manufacturer.ASRock when model == Model.X870E_TAICHI:
              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("VRM MOS", 2));

              f.Add(new Fan("Water Pump", 0)); // W_PUMP
              f.Add(new Fan("Chassis Fan #3", 1)); // CHA_FAN3
              f.Add(new Fan("Chassis Fan #4", 2)); // CHA_FAN4

              c.Add(new Ctrl("Water Pump", 0)); // W_PUMP
              c.Add(new Ctrl("Chassis Fan #3", 1)); // CHA_FAN3
              c.Add(new Ctrl("Chassis Fan #4", 2)); // CHA_FAN4
              break;
            case Manufacturer.ASRock when model == Model.B850I_LIGHTNING_WIFI:
              v.Add(new Voltage("+12V", 0));
              v.Add(new Voltage("+5V", 1));
              v.Add(new Voltage("VCore", 2));
              v.Add(new Voltage("Super I/O", 3));
              v.Add(new Voltage("DRAM", 4));
              v.Add(new Voltage("+3.3V", 8));
              v.Add(new Voltage("VTT", 9));
              v.Add(new Voltage("+3.3V Standby", 11));
              v.Add(new Voltage("Battery", 13));

              t.Add(new Temperature("Motherboard", 1));
              t.Add(new Temperature("T_Sensor", 2));
              t.Add(new Temperature("CPU", 3));

              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("Pump Fan", 1));
              f.Add(new Fan("Chassis Fan", 3));

              c.Add(new Ctrl("CPU Fan", 0)); // CPU_FAN
              c.Add(new Ctrl("AIO Pump", 1)); // AIO_PUMP
              c.Add(new Ctrl("Chassis Fan", 3)); // CHA_FAN1

              break;
            case Manufacturer.MSI when model == Model.B550A_PRO:
              v.Add(new Voltage("+12V", 0));
              v.Add(new Voltage("+5V", 1));
              v.Add(new Voltage("CPU Northbridge/SoC", 2));
              v.Add(new Voltage("DIMM", 3, 1, 1));
              v.Add(new Voltage("Vcore", 4, -1, 2));
              v.Add(new Voltage("Chipset", 5));
              v.Add(new Voltage("CPU System Agent", 6));
              v.Add(new Voltage("+3.3V", 8));
              v.Add(new Voltage("+1.8V", 9));
              v.Add(new Voltage("CPU VDDP", 10));
              v.Add(new Voltage("+3V Standby", 11));
              v.Add(new Voltage("AVSB", 12));

              t.Add(new Temperature("CPU Core", 0));
              t.Add(new Temperature("System", 1));
              t.Add(new Temperature("VRM MOS", 2));
              t.Add(new Temperature("Chipset", 3));
              t.Add(new Temperature("CPU Socket", 4));
              t.Add(new Temperature("PCIe x1", 5));

              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("Pump Fan", 1));
              f.Add(new Fan("System Fan #1", 2));
              f.Add(new Fan("System Fan #2", 3));
              f.Add(new Fan("System Fan #3", 4));
              f.Add(new Fan("System Fan #4", 5));
              f.Add(new Fan("System Fan #5", 6));
              f.Add(new Fan("System Fan #6", 7));

              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("Pump Fan", 1));
              c.Add(new Ctrl("System Fan #1", 2));
              c.Add(new Ctrl("System Fan #2", 3));
              c.Add(new Ctrl("System Fan #3", 4));
              c.Add(new Ctrl("System Fan #4", 5));
              c.Add(new Ctrl("System Fan #5", 6));
              c.Add(new Ctrl("System Fan #6", 7));

              break;

            case Manufacturer.MSI when model == Model.B650M_Gaming_Plus_Wifi: // NCT6687D
              v.Add(new Voltage("+12V", 0));
              v.Add(new Voltage("+5V", 1));
              v.Add(new Voltage("CPU Northbridge/SoC", 2));
              v.Add(new Voltage("CPU VDDIO", 3, 1, 1));
              v.Add(new Voltage("Vcore", 4, -1, 2));
              v.Add(new Voltage("+3.3V", 8));
              v.Add(new Voltage("+3V Standby", 11));
              v.Add(new Voltage("AVSB", 12));
              v.Add(new Voltage("CPU Termination", 9));
              v.Add(new Voltage("CMOS Battery", 13));

              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("System", 1));
              t.Add(new Temperature("VRM MOS", 2));
              t.Add(new Temperature("Chipset", 3));
              t.Add(new Temperature("CPU Socket", 4));

              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("CPU Pump Fan", 1));
              f.Add(new Fan("System Fan #1", 2));
              f.Add(new Fan("System Fan #2", 3));
              f.Add(new Fan("System Fan #3", 4));

              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("CPU Pump Fan", 1));
              c.Add(new Ctrl("System Fan #1", 2));
              c.Add(new Ctrl("System Fan #2", 3));
              c.Add(new Ctrl("System Fan #3", 4));

              break;

            case Manufacturer.MSI when model == Model.Z790_GODLIKE_MAX: // NCT6687D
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

              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("System", 1));
              t.Add(new Temperature("VRM MOS", 2));
              t.Add(new Temperature("PCH", 3));
              t.Add(new Temperature("CPU Socket", 4));
              t.Add(new Temperature("Thermistor Sensor 1", 5));
              t.Add(new Temperature("Thermistor Sensor 2", 6));
              t.Add(new Temperature("PCIe #1", 7));
              t.Add(new Temperature("PCIe #2", 8));
              t.Add(new Temperature("M2 #1", 9));
              t.Add(new Temperature("M2 #4", 10));

              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("Pump Fan #1", 1));
              f.Add(new Fan("Pump Fan #2", 8));
              f.Add(new Fan("System Fan #1", 2));
              f.Add(new Fan("System Fan #2", 3));
              f.Add(new Fan("System Fan #3", 4));
              f.Add(new Fan("System Fan #4", 5));
              f.Add(new Fan("System Fan #5", 6));
              f.Add(new Fan("System Fan #6", 7));
              f.Add(new Fan("System Fan #7", 16));
              f.Add(new Fan("EZ-Connect Fan", 9));

              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("Pump Fan #1", 1));
              c.Add(new Ctrl("System Fan #1", 2));
              c.Add(new Ctrl("System Fan #2", 3));
              c.Add(new Ctrl("System Fan #3", 4));
              c.Add(new Ctrl("System Fan #4", 5));
              c.Add(new Ctrl("System Fan #5", 6));
              c.Add(new Ctrl("System Fan #6", 7));

              break;

            default:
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

              t.Add(new Temperature("CPU", 0));
              t.Add(new Temperature("System", 1));
              t.Add(new Temperature("VRM MOS", 2));
              t.Add(new Temperature("PCH", 3));
              t.Add(new Temperature("CPU Socket", 4));
              t.Add(new Temperature("PCIe x1", 5));
              t.Add(new Temperature("M2 #1", 6));

              f.Add(new Fan("CPU Fan", 0));
              f.Add(new Fan("Pump Fan", 1));
              f.Add(new Fan("System Fan #1", 2));
              f.Add(new Fan("System Fan #2", 3));
              f.Add(new Fan("System Fan #3", 4));
              f.Add(new Fan("System Fan #4", 5));
              f.Add(new Fan("System Fan #5", 6));
              f.Add(new Fan("System Fan #6", 7));

              c.Add(new Ctrl("CPU Fan", 0));
              c.Add(new Ctrl("Pump Fan", 1));
              c.Add(new Ctrl("System Fan #1", 2));
              c.Add(new Ctrl("System Fan #2", 3));
              c.Add(new Ctrl("System Fan #3", 4));
              c.Add(new Ctrl("System Fan #4", 5));
              c.Add(new Ctrl("System Fan #5", 6));
              c.Add(new Ctrl("System Fan #6", 7));

              break;
          }

          break;

        case Chip.NCT6687DR:

          // Universal Sensor and Control defaults
          t.Add(new Temperature("CPU Core", 0));
          t.Add(new Temperature("System", 1));
          t.Add(new Temperature("VRM MOS", 2));
          t.Add(new Temperature("Chipset", 3));

          f.Add(new Fan("CPU Fan", 0));
          f.Add(new Fan("Pump Fan #1", 1));
          f.Add(new Fan("Chipset Fan", 2));
          f.Add(new Fan("System Fan #1", 10));
          f.Add(new Fan("System Fan #2", 11));
          f.Add(new Fan("System Fan #3", 12));
          f.Add(new Fan("System Fan #4", 13));
          f.Add(new Fan("System Fan #5", 14));
          f.Add(new Fan("System Fan #6", 15));
          f.Add(new Fan("EZ-Connect Fan", 3));

          c.Add(new Ctrl("CPU Fan", 0));
          c.Add(new Ctrl("Pump Fan", 1));
          c.Add(new Ctrl("Chipset Fan", 2));
          c.Add(new Ctrl("System Fan #1", 10));
          c.Add(new Ctrl("System Fan #2", 11));
          c.Add(new Ctrl("System Fan #3", 12));
          c.Add(new Ctrl("System Fan #4", 13));
          c.Add(new Ctrl("System Fan #5", 14));
          c.Add(new Ctrl("System Fan #6", 15));
          c.Add(new Ctrl("EZ-Connect Fan", 3));

          switch (model) {
            case Model.X870E_TOMAHAWK_WIFI:
            case Model.X870E_TOMAHAWK_MAX_WIFI_PZ:
            case Model.X870E_EDGE_TI_WIFI:
              v.Add(new Voltage("+12V", 0));
              v.Add(new Voltage("+5V", 1));
              v.Add(new Voltage("CPU Northbridge/SoC", 2));
              v.Add(new Voltage("DIMM", 3, 1, 1));
              v.Add(new Voltage("Vcore", 4, -1, 2));
              v.Add(new Voltage("Chipset", 5));
              v.Add(new Voltage("CPU System Agent", 6));
              //v.Add(new Voltage("Unknown_4", 7)); //"Voltage #2"
              v.Add(new Voltage("+3.3V", 8));
              v.Add(new Voltage("VREF", 9));
              v.Add(new Voltage("+1.8V", 10));
              v.Add(new Voltage("+3V Standby", 11));
              v.Add(new Voltage("AVSB", 12));
              v.Add(new Voltage("CMOS Battery", 13));

              t.Add(new Temperature("CPU Socket", 4));

              break;

            case Model.X870E_ACE_MAX:
            case Model.X870E_UNIFY_X_MAX:
              v.Add(new Voltage("+12V", 0));
              v.Add(new Voltage("+5V", 1));
              v.Add(new Voltage("CPU Northbridge/SoC", 2));
              v.Add(new Voltage("DIMM", 3, 1, 1));
              v.Add(new Voltage("Vcore", 4, -1, 2));
              v.Add(new Voltage("Chipset", 5));
              v.Add(new Voltage("CPU System Agent", 6));
              //v.Add(new Voltage("Unknown_4", 7)); //"Voltage #2"
              v.Add(new Voltage("+3.3V", 8));
              v.Add(new Voltage("VREF", 9));
              v.Add(new Voltage("+1.8V", 10));
              v.Add(new Voltage("+3V Standby", 11));
              v.Add(new Voltage("AVSB", 12));
              v.Add(new Voltage("CMOS Battery", 13));

              t.Add(new Temperature("Chipset #2", 5));
              t.Add(new Temperature("Thermistor Sensor #1", 6));
              t.Add(new Temperature("Thermistor Sensor #2", 4));

              break;

            case Model.X870E_CARBON_WIFI:
            case Model.X870E_GODLIKE:
              f.Add(new Fan("System Fan #7", 9));
              c.Add(new Ctrl("System Fan #7", 9));

              v.Add(new Voltage("+12V", 0));
              v.Add(new Voltage("+5V", 1));
              v.Add(new Voltage("CPU Northbridge/SoC", 2));
              v.Add(new Voltage("DIMM", 3, 1, 1));
              v.Add(new Voltage("Vcore", 4, -1, 2));
              v.Add(new Voltage("Chipset", 5));
              v.Add(new Voltage("CPU System Agent", 6));
              //v.Add(new Voltage("Unknown_4", 7)); //"Voltage #2"
              v.Add(new Voltage("+3.3V", 8));
              v.Add(new Voltage("VREF", 9));
              v.Add(new Voltage("+1.8V", 10));
              v.Add(new Voltage("+3V Standby", 11));
              v.Add(new Voltage("AVSB", 12));
              v.Add(new Voltage("CMOS Battery", 13));

              t.Add(new Temperature("PCIe x1", 5));
              t.Add(new Temperature("Thermistor Sensor #1", 6));
              t.Add(new Temperature("Thermistor Sensor #2", 4));

              break;

            case Model.Z890_CARBON_WIFI:
            case Model.Z890_TOMAHAWK_WIFI:
            case Model.Z890_ACE:
            case Model.Z890_UNIFY_X:
              v.Add(new Voltage("+12V", 0));
              v.Add(new Voltage("+5V", 1));
              v.Add(new Voltage("Vcore", 2));
              v.Add(new Voltage("VIN5", 3));
              v.Add(new Voltage("VDIMM", 4));
              v.Add(new Voltage("Chipset", 5));
              //v.Add(new Voltage("CPU System Agent", 6));
              v.Add(new Voltage("VIN7", 7));
              v.Add(new Voltage("+3.3V", 8));
              v.Add(new Voltage("VTT", 9));
              v.Add(new Voltage("+1.8V", 10));
              v.Add(new Voltage("+3V Standby", 11));
              v.Add(new Voltage("AVSB", 12));
              v.Add(new Voltage("CMOS Battery", 13));

              t.Add(new Temperature("CPU Socket", 4));
              t.Add(new Temperature("PCIe x1", 5));
              t.Add(new Temperature("M2 #1", 6));

              break;

            case Model.Z890_EDGE_TI_WIFI:
            case Model.Z890I_EDGE_TI_WIFI:
            case Model.Z890P_PRO_WIFI:
            case Model.Z890A_PRO_WIFI:
            case Model.Z890S_PRO_WIFI:
            case Model.Z890_GAMING_PLUS_WIFI:
            case Model.Z890S_PRO_WIFI_PROJECT_ZERO:
              v.Add(new Voltage("+12V", 0));
              v.Add(new Voltage("+5V", 1));
              v.Add(new Voltage("Vcore", 2));
              v.Add(new Voltage("VIN5", 3));
              v.Add(new Voltage("VDIMM", 4));
              v.Add(new Voltage("Chipset", 5));
              //v.Add(new Voltage("CPU System Agent", 6));
              v.Add(new Voltage("Unknown_3", 7));
              v.Add(new Voltage("+3.3V", 8));
              v.Add(new Voltage("VTT", 9));
              v.Add(new Voltage("+1.8V", 10));
              v.Add(new Voltage("+3V Standby", 11));
              v.Add(new Voltage("AVSB", 12));
              v.Add(new Voltage("CMOS Battery", 13));

              break;

            default:
              v.Add(new Voltage("+12V", 0));
              v.Add(new Voltage("+5V", 1));
              v.Add(new Voltage("CPU Northbridge/SoC", 2));
              v.Add(new Voltage("DIMM", 3, 1, 1));
              v.Add(new Voltage("Vcore", 4, -1, 2));
              v.Add(new Voltage("Chipset", 5));
              v.Add(new Voltage("CPU System Agent", 6));
              //v.Add(new Voltage("Unknown_4", 7)); //"Voltage #2"
              v.Add(new Voltage("+3.3V", 8));
              v.Add(new Voltage("VREF", 9));
              v.Add(new Voltage("+1.8V", 10));
              v.Add(new Voltage("+3V Standby", 11));
              v.Add(new Voltage("AVSB", 12));
              v.Add(new Voltage("CMOS Battery", 13));

              break;
          }

          break;


        default:
          GetDefaultConfiguration(superIO, v, t, f, c);
          break;
      }
    }

    private static void GetDefaultConfiguration(ISuperIO superIO, ICollection<Voltage> v, ICollection<Temperature> t, ICollection<Fan> f, ICollection<Ctrl> c) {
      for (int i = 0; i < superIO.Voltages.Length; i++)
        v.Add(new Voltage("Voltage #" + (i + 1), i, true));

      for (int i = 0; i < superIO.Temperatures.Length; i++)
        t.Add(new Temperature("Temperature #" + (i + 1), i));

      for (int i = 0; i < superIO.Fans.Length; i++)
        f.Add(new Fan("Fan #" + (i + 1), i));

      for (int i = 0; i < superIO.Controls.Length; i++)
        c.Add(new Ctrl("Fan Control #" + (i + 1), i));
    }
  }
}
