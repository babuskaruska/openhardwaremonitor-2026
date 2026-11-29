/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>What the wizard needs from the energy engine, so it can be shown without one in renders.</summary>
  internal interface IPowerCalibrationTarget {
    /// <summary>The whole-PC figure shown now, W, or NaN.</summary>
    double ShownWatts { get; }
    /// <summary>The estimate before calibration and without the monitor, W, or NaN.</summary>
    double UncalibratedWatts { get; }
    double MonitorWatts { get; }
    double CurrentFactor { get; }
    DateTime? CalibratedAtUtc { get; }
    /// <summary>True when the power supply measures its own input: nothing to calibrate.</summary>
    bool Measured { get; }
    /// <summary>Stores the factor (limited by the engine) and returns the factor stored.</summary>
    double Apply(double factor);
  }

  /// <summary>
  /// Step by step: compare a reading with a trusted instrument and store the
  /// correction, marked calibrated with the date. Power compares the
  /// whole-PC figure with a plug-in wall meter (the energy engine's own
  /// calibration); temperature compares a sensor with a probe thermometer
  /// and stores an offset, or a factor and an offset from two points.
  /// </summary>
  internal sealed class CalibrationWizard : ModernDialog {

    public enum Kind { Power, Temperature }

    private const string ProbeMethod = "Probe thermometer";

    private readonly Kind kind;
    private readonly UnitManager units;
    private readonly IPowerCalibrationTarget? power;
    private readonly IReadOnlyList<ISensor> temperatureChoices;
    private readonly Action<ISensor, SensorCorrection>? applyCorrection;
    private readonly Panel host;
    private readonly ModernButton next, back;
    private readonly Timer timer;
    private SettingsPanel? sheet;
    private ModernTextField? entry;
    private ISensor? sensor;
    private int step;
    private string? problem;

    // The points: raw (before any correction, °C or estimate W) and reference (°C or W).
    private readonly double[] raws = new double[2];
    private readonly double[] references = new double[2];
    private int points;
    private SensorCorrection? result;
    private double resultFactor = double.NaN;

    /// <summary>Calibration of the whole-PC power against a wall meter.</summary>
    public CalibrationWizard(Theme theme, UnitManager units, IPowerCalibrationTarget power)
      : this(theme, units, Kind.Power, power, null, Array.Empty<ISensor>(), null) { }

    /// <summary>
    /// Calibration of a temperature against a probe thermometer.
    /// <paramref name="choices"/> are offered when <paramref name="sensor"/> is null.
    /// </summary>
    public CalibrationWizard(Theme theme, UnitManager units, ISensor? sensor, IReadOnlyList<ISensor> choices,
      Action<ISensor, SensorCorrection> apply)
      : this(theme, units, Kind.Temperature, null, sensor, choices, apply) { }

    private CalibrationWizard(Theme theme, UnitManager units, Kind kind, IPowerCalibrationTarget? power,
      ISensor? sensor, IReadOnlyList<ISensor> choices, Action<ISensor, SensorCorrection>? apply)
      : base(theme, kind == Kind.Power ? "Calibrate power with a wall meter" : "Calibrate a temperature",
          kind == Kind.Power
            ? "Make the whole-PC figure match a plug-in power meter."
            : "Make a temperature sensor match a probe thermometer you trust.") {
      this.kind = kind;
      this.units = units;
      this.power = power;
      this.sensor = sensor;
      temperatureChoices = choices;
      applyCorrection = apply;
      ClientSize = new Size(Px(640), Px(560));
      MinimumSize = new Size(Px(480), Px(440));

      host = new Panel { BackColor = theme.Background };
      SetContent(host);
      next = AddButton("Next", ButtonKind.Primary, Next);
      back = AddButton("Back", ButtonKind.Secondary, Back);
      AddButton("Cancel", ButtonKind.Secondary, Close);

      timer = new Timer { Interval = 1000 };
      timer.Tick += delegate { sheet?.RefreshValues(); };
      timer.Start();
      ShowStep(0);
    }

    /// <summary>The step shown, from 0; for renders and tests.</summary>
    internal int Step {
      get { return step; }
    }

    /// <summary>Types a reading into the current step's field; for renders.</summary>
    internal void TypeForRender(string text) {
      if (entry != null)
        entry.Text = text;
    }

    internal void NextForRender() {
      Next();
    }

    private const int Steps = 4;

    private bool Fahrenheit {
      get { return units.TemperatureUnit == TemperatureUnit.Fahrenheit; }
    }

    private string TempUnit {
      get { return Fahrenheit ? "°F" : "°C"; }
    }

    private string Temp(double celsius) {
      double v = Fahrenheit ? celsius * 1.8 + 32 : celsius;
      return v.ToString("0.0", CultureInfo.CurrentCulture) + " " + TempUnit;
    }

    private string Caption(string title) {
      return "Step " + (step + 1).ToString(CultureInfo.CurrentCulture) + " of " +
        Steps.ToString(CultureInfo.CurrentCulture) + " · " + title;
    }

    private void ShowStep(int index) {
      step = index;
      problem = null;
      entry = null;
      SettingsPanel next = new SettingsPanel { Theme = UiTheme, ShowHeader = false, Dock = DockStyle.Fill };
      if (kind == Kind.Power)
        BuildPowerStep(next);
      else
        BuildTemperatureStep(next);
      host.SuspendLayout();
      SettingsPanel? old = sheet;
      sheet = next;
      host.Controls.Add(next);
      if (old != null) {
        host.Controls.Remove(old);
        old.Dispose();
      }
      host.ResumeLayout();
      back.Enabled = step > 0;
      if (entry != null)
        entry.TextChanged += delegate { UpdateButtons(); };
      UpdateButtons();
      if (entry != null && IsHandleCreated)
        ActiveControl = entry.Controls.Count > 0 ? entry.Controls[0] : entry;
    }

    private void UpdateButtons() {
      bool optional = step == 2;
      bool empty = entry == null || entry.Text.Trim().Length == 0;
      if (step == Steps - 1) {
        next.Text = "Save";
        next.Enabled = problem == null && (result.HasValue || !double.IsNaN(resultFactor));
      } else if (optional && empty) {
        next.Text = "Skip";
        next.Enabled = true;
      } else {
        next.Text = "Next";
        next.Enabled = step == 0 ? CanStart() : TryEntry(out _);
      }
      next.Invalidate();
    }

    private bool CanStart() {
      if (kind == Kind.Power)
        return power != null && !power.Measured;
      return sensor != null;
    }

    private bool TryEntry(out double value) {
      value = double.NaN;
      if (entry == null || !EnergyText.TryParseDecimal(entry.Text, out double v))
        return false;
      if (kind == Kind.Power) {
        value = v;
        return v >= 5 && v <= 5000;
      }
      double c = Fahrenheit ? (v - 32) / 1.8 : v;
      value = c;
      return c > -40 && c < 150;
    }

    // ---- power ------------------------------------------------------------------

    private void BuildPowerStep(SettingsPanel p) {
      IPowerCalibrationTarget t = power!;
      switch (step) {
        case 0: {
          SettingsSection s = p.AddSection(Caption("What you need"),
            "A plug-in power meter (a wall meter) between the wall socket and the PC. Plug only the PC into it, " +
            "or add the monitor's watts in Settings › Energy first. Open Hardware Monitor then scales its " +
            "whole-PC estimate to match the meter, and marks it calibrated.");
          s.AddInfo("Now shown", () => Watts(t.ShownWatts) + (Math.Abs(t.CurrentFactor - 1) > 1e-6
            ? ", with the current calibration" : ", estimated"));
          s.AddInfo("Calibration", () => t.Measured
            ? "Not needed: your power supply measures its own input, so the figure is already measured."
            : t.CalibratedAtUtc.HasValue && Math.Abs(t.CurrentFactor - 1) > 1e-6
              ? "Calibrated on " + SensorText.Date(t.CalibratedAtUtc.Value) + " (factor " +
                t.CurrentFactor.ToString("0.000", CultureInfo.CurrentCulture) + ")."
              : "Not calibrated yet: the figure is an estimate from the parts' sensors and typical values.");
          break;
        }
        case 1: {
          SettingsSection s = p.AddSection(Caption("A steady load"),
            "Let the PC settle at a steady load: idle at the desktop is fine. Wait until the meter's reading " +
            "stops changing, then type what it shows.");
          s.AddInfo("Open Hardware Monitor estimates", () => Watts(t.ShownWatts));
          entry = new ModernTextField { LogicalWidth = 110 };
          s.AddEditor("The meter shows (W)", "Watts, for example " +
            182.5.ToString("0.0", CultureInfo.CurrentCulture) + ".", entry);
          break;
        }
        case 2: {
          SettingsSection s = p.AddSection(Caption("Under load (optional)"),
            "A second point makes the fit better at other loads. Put the PC under a steady heavy load, such as " +
            "a game or a test from the Test page, wait a minute until the meter settles, and type its reading " +
            "again. Or skip this step.");
          s.AddInfo("Open Hardware Monitor estimates", () => Watts(t.ShownWatts));
          entry = new ModernTextField { LogicalWidth = 110 };
          s.AddEditor("The meter shows (W)", "Leave empty to skip.", entry);
          break;
        }
        default: {
          ComputePowerResult();
          SettingsSection s = p.AddSection(Caption("Check and save"), problem ?? warning ??
            "From now on the estimate is multiplied by this factor, and so are the energy and cost recorded " +
            "after this. The figure is then marked calibrated, with today's date.");
          s.AddInfo("Points", () => PowerPointsText());
          if (problem == null) {
            s.AddInfo("Factor", () => resultFactor.ToString("0.000", CultureInfo.CurrentCulture) +
              (Math.Abs(resultFactor - t.CurrentFactor) < 5e-4 ? " (the same as now)" : ""));
            s.AddInfo("Before", () => Watts(t.ShownWatts) + " shown now");
            s.AddInfo("After", () => {
              double u = t.UncalibratedWatts;
              return double.IsNaN(u) ? "–" : Watts(u * resultFactor + t.MonitorWatts) + " at the present load";
            });
          }
          break;
        }
      }
    }

    private string PowerPointsText() {
      CultureInfo c = CultureInfo.CurrentCulture;
      List<string> parts = new List<string>();
      for (int i = 0; i < points; i++)
        parts.Add("meter " + references[i].ToString("0", c) + " W, estimate " +
          (raws[i] + power!.MonitorWatts).ToString("0", c) + " W");
      return parts.Count == 0 ? "None" : string.Join("; ", parts);
    }

    private void ComputePowerResult() {
      resultFactor = double.NaN;
      warning = null;
      Span<double> meters = stackalloc double[2];
      for (int i = 0; i < points; i++)
        meters[i] = references[i] - power!.MonitorWatts;
      double f = CalibrationMath.EnergyFactor(raws.AsSpan(0, points), meters.Slice(0, points));
      if (double.IsNaN(f)) {
        problem = "There was no estimate to compare with while you typed the readings. Wait until the whole-PC " +
          "figure shows, then try again.";
        return;
      }
      if (f < EnergyMin || f > EnergyMax)
        warning = "The meter and the estimate differ by more than half or double, which points to a mistake. " +
          "Check that only this PC (and the monitor, if you added its watts) is plugged into the meter. Saving " +
          "limits the factor to " + (f > 1 ? "2" : "0.5") + ".";
      resultFactor = Math.Min(EnergyMax, Math.Max(EnergyMin, f));
    }

    private const double EnergyMin = 0.5, EnergyMax = 2;
    private string? warning;

    private static string Watts(double w) {
      return double.IsNaN(w) ? "No reading yet" : EnergyText.Watts(w);
    }

    // ---- temperature ------------------------------------------------------------

    private void BuildTemperatureStep(SettingsPanel p) {
      switch (step) {
        case 0: {
          SettingsSection s = p.AddSection(Caption("What you need"),
            "A probe thermometer you trust, with its tip where this sensor measures: the air at the intake for " +
            "an ambient or case sensor, the coolant for a water temperature, the surface of a drive. Processor " +
            "and graphics core temperatures are inside the chip and cannot be checked with a probe.");
          if (temperatureChoices.Count > 0) {
            ModernButton pick = new ModernButton {
              Text = sensor != null ? Label(sensor) : "Choose a sensor…",
              Kind = ButtonKind.Secondary
            };
            pick.Click += delegate { ShowSensorMenu(pick); };
            s.AddEditor("Sensor", "The temperature to calibrate.", pick);
          }
          s.AddInfo("It reads now", () => sensor == null ? "Choose a sensor first." : RawText(sensor));
          s.AddInfo("Correction now", () => sensor == null || sensor.Correction.IsNone ? "None" :
            SensorText.Correction(sensor.Correction, SensorType.Temperature, units) +
            (sensor.Correction.CalibratedUtc.HasValue ? ", calibrated on " +
              SensorText.Date(sensor.Correction.CalibratedUtc.Value) : "") +
            ". The new one replaces it.");
          break;
        }
        case 1: {
          SettingsSection s = p.AddSection(Caption("Compare"),
            "Wait until both readings are steady, then type what the probe shows.");
          s.AddInfo("The sensor reads", () => RawText(sensor!));
          entry = new ModernTextField { LogicalWidth = 110 };
          s.AddEditor("The probe shows (" + TempUnit + ")", "For example " +
            (Fahrenheit ? 77.0 : 25.0).ToString("0.0", CultureInfo.CurrentCulture) + ".", entry);
          break;
        }
        case 2: {
          SettingsSection s = p.AddSection(Caption("A second point (optional)"),
            "With a second comparison at least " + (Fahrenheit ? "9 °F" : "5 °C") + " warmer or cooler, the " +
            "scale is corrected as well as the offset: run a load for a while, or wait for the room to change. " +
            "Or skip this step for an offset only.");
          s.AddInfo("The sensor reads", () => RawText(sensor!));
          s.AddInfo("First point", () => "Sensor " + Temp(raws[0]) + ", probe " + Temp(references[0]));
          entry = new ModernTextField { LogicalWidth = 110 };
          s.AddEditor("The probe shows (" + TempUnit + ")", "Leave empty to skip.", entry);
          break;
        }
        default: {
          ComputeTemperatureResult();
          SettingsSection s = p.AddSection(Caption("Check and save"), problem ??
            "The correction applies everywhere the reading is used: these pages, the tray, logging, alerts, fan " +
            "curves, the web server and MQTT. The reading is marked calibrated, with today's date.");
          for (int i = 0; i < points; i++) {
            int k = i;
            s.AddInfo(points == 1 ? "Point" : "Point " + (k + 1).ToString(CultureInfo.CurrentCulture),
              () => "Sensor " + Temp(raws[k]) + ", probe " + Temp(references[k]));
          }
          if (result.HasValue) {
            SensorCorrection r = result.Value;
            s.AddInfo("Correction", () => SensorText.Correction(r, SensorType.Temperature, units) +
              (points == 1 ? " (an offset; one point cannot correct the scale)" : ""));
            s.AddInfo("Before", () => sensor!.RawValue.HasValue ? Temp(sensor.RawValue.Value) +
              " from the hardware" : "No reading at the moment");
            s.AddInfo("After", () => sensor!.RawValue.HasValue ? Temp(r.Apply(sensor.RawValue.Value)) + " shown" : "–");
          }
          break;
        }
      }
    }

    private static string Label(ISensor s) {
      return (s.Hardware != null ? s.Hardware.Name + " › " : "") + s.Name;
    }

    private string RawText(ISensor s) {
      float? raw = s.RawValue;
      if (!raw.HasValue)
        return "No reading at the moment.";
      string text = Temp(raw.Value);
      if (!s.Correction.IsNone && s.Value.HasValue)
        text += " from the hardware (" + Temp(s.Value.Value) + " with the present correction)";
      return text;
    }

    private void ShowSensorMenu(ModernButton anchor) {
      ContextMenuStrip menu = new ContextMenuStrip { Renderer = new ModernMenuRenderer(UiTheme) };
      foreach (ISensor s in temperatureChoices) {
        ISensor choice = s;
        ToolStripMenuItem item = new ToolStripMenuItem(Label(s)) { Checked = ReferenceEquals(s, sensor) };
        item.Click += delegate {
          sensor = choice;
          anchor.Text = Label(choice);
          anchor.Invalidate();
          sheet?.RefreshValues();
          UpdateButtons();
        };
        menu.Items.Add(item);
      }
      menu.Closed += delegate { BeginInvoke(new Action(menu.Dispose)); };
      menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void ComputeTemperatureResult() {
      result = null;
      DateTime now = DateTime.UtcNow;
      if (points == 1) {
        result = CalibrationMath.OnePoint((float)raws[0], (float)references[0], now, ProbeMethod);
      } else if (points == 2) {
        result = CalibrationMath.TwoPoint((float)raws[0], (float)references[0], (float)raws[1], (float)references[1],
          CalibrationMath.MinTemperatureSpan, now, ProbeMethod, out problem);
      }
    }

    // ---- navigation -------------------------------------------------------------

    private void Next() {
      if (step == Steps - 1) {
        Save();
        return;
      }
      if (step == 1 || step == 2) {
        bool optional = step == 2;
        if (optional && (entry == null || entry.Text.Trim().Length == 0)) {
          points = 1;
          ShowStep(3);
          return;
        }
        if (!TryEntry(out double reference))
          return;
        double raw = kind == Kind.Power ? power!.UncalibratedWatts : sensor?.RawValue ?? float.NaN;
        int index = step - 1;
        raws[index] = raw;
        references[index] = reference;
        points = index + 1;
        ShowStep(step == 1 ? 2 : 3);
        return;
      }
      ShowStep(step + 1);
    }

    private void Back() {
      if (step == 3)
        ShowStep(2);
      else if (step > 0)
        ShowStep(step - 1);
    }

    private void Save() {
      if (kind == Kind.Power) {
        if (double.IsNaN(resultFactor) || power == null)
          return;
        double stored = power.Apply(resultFactor);
        StoredFactor = stored;
      } else {
        if (!result.HasValue || sensor == null || applyCorrection == null)
          return;
        applyCorrection(sensor, result.Value);
        StoredCorrection = result.Value;
      }
      DialogResult = DialogResult.OK;
      Close();
    }

    /// <summary>The power factor stored, after OK.</summary>
    public double StoredFactor { get; private set; } = double.NaN;

    /// <summary>The temperature correction stored, after OK.</summary>
    public SensorCorrection? StoredCorrection { get; private set; }

    protected override void OnShown(EventArgs e) {
      base.OnShown(e);
      if (entry != null)
        ActiveControl = entry.Controls.Count > 0 ? entry.Controls[0] : entry;
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        timer.Dispose();
      base.Dispose(disposing);
    }
  }
}
