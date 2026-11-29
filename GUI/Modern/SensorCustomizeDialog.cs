/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// One sensor in detail, and everything a user can change about it: where
  /// the reading comes from and how trustworthy it looks, its name, whether
  /// it is listed, and a correction (factor and offset). Changes apply on
  /// Save; a correction then applies everywhere the reading is used.
  /// </summary>
  internal sealed class SensorCustomizeDialog : ModernDialog {

    private readonly SensorNode node;
    private readonly ISensor sensor;
    private readonly UnitManager units;
    private readonly Action<Action> runLocked;
    private readonly SettingsPanel sheet;
    private readonly ModernTextField name;
    private readonly ModernTextField? factor;
    private readonly ModernTextField? offset;
    private readonly ModernButton save;
    private readonly Timer timer;
    private bool listed;

    /// <param name="runLocked">Runs an action under the sensor lock (corrections and resets).</param>
    /// <param name="canCalibrate">Whether the calibration wizard handles this sensor; its button then
    /// closes the dialog with <see cref="DialogResult.Retry"/> and the owner opens the wizard.</param>
    public SensorCustomizeDialog(Theme theme, SensorNode node, UnitManager units, Action<Action> runLocked,
      bool canCalibrate)
      : base(theme, "Customize sensor", node.Sensor.Hardware != null
          ? node.Sensor.Hardware.Name + " › " + node.Sensor.Name : node.Sensor.Name) {
      this.node = node;
      this.sensor = node.Sensor;
      this.units = units;
      this.runLocked = runLocked;
      listed = node.IsVisible;
      ClientSize = new Size(Px(640), Px(640));
      MinimumSize = new Size(Px(480), Px(420));

      sheet = new SettingsPanel { Theme = theme, ShowHeader = false };

      SettingsSection reading = sheet.AddSection("Reading", null);
      reading.AddInfo("Now", () => NowText());
      reading.AddInfo("Source", () => SensorText.SourceName(sensor.Source) + ". " +
        SourceDetailSentence());
      reading.AddInfo("Quality", () => sensor.QualityReason ??
        "Nothing unusual in the recent readings: no gaps, sudden jumps, stuck or impossible values.");
      reading.AddInfo("Minimum · maximum · average", () => node.Min + "  ·  " + node.Max + "  ·  " + node.Average +
        "  (since start or the last reset)");
      reading.AddButton("Reset minimum, maximum and average", "Start recording lows, highs and the average again.",
        "Reset", () => {
          runLocked(() => {
            sensor.ResetMin();
            sensor.ResetMax();
            sensor.ResetAverage();
          });
          sheet.RefreshValues();
        });

      string original = sensor.DefaultName;
      SettingsSection naming = sheet.AddSection("Name and list",
        "The hardware calls this sensor “" + original + "”. That name stays in its tooltip.");
      name = new ModernTextField { LogicalWidth = 240, TextAlign = HorizontalAlignment.Left, Text = sensor.Name };
      naming.AddEditor("Name", "Leave empty for the hardware's name.", name);
      naming.AddToggle("Show in the list", "Off hides it on the Sensors page until you show hidden sensors.",
        () => listed, value => listed = value);

      if (SensorCorrection.Supports(sensor.SensorType)) {
        SensorCorrection c = sensor.Correction;
        SettingsSection correction = sheet.AddSection("Correction",
          "For a sensor that reads off: the reading is multiplied by the factor, then the offset is added. " +
          "It applies everywhere the reading is used: these pages, the tray, logging, alerts, fan curves, " +
          "the web server and MQTT. The reading is then marked calibrated.");
        factor = new ModernTextField { LogicalWidth = 110, Text = c.Multiplier.ToString("0.###", CultureInfo.CurrentCulture) };
        offset = new ModernTextField { LogicalWidth = 110, Text = DisplayOffset(c.Offset).ToString("0.##", CultureInfo.CurrentCulture) };
        correction.AddEditor("Factor", "1 leaves the scale as it is.", factor);
        correction.AddEditor("Offset (" + UnitText() + ")", "0 adds nothing; a negative number subtracts.", offset);
        correction.AddInfo("Preview", () => PreviewText());
        if (c.CalibratedUtc.HasValue)
          correction.AddInfo("Calibrated", () => SensorText.Date(c.CalibratedUtc!.Value) +
            (c.Method != null ? ", with a " + c.Method.ToLowerInvariant() : ""));
        if (canCalibrate)
          correction.AddButton("Calibrate step by step",
            "Compare the reading with a trusted instrument and let the correction be worked out.",
            "Calibrate…", () => {
              DialogResult = DialogResult.Retry;
              Close();
            });
        correction.AddButton("Remove the correction", "Show the hardware's reading as it is.", "Remove", () => {
          factor.Text = "1";
          offset.Text = "0";
        }, visible: () => !c.IsNone);
        factor.TextChanged += delegate { OnCorrectionEdited(); };
        offset.TextChanged += delegate { OnCorrectionEdited(); };
      }

      SetContent(sheet);
      save = AddButton("Save", ButtonKind.Primary, Save);
      AddButton("Cancel", ButtonKind.Secondary, Close);

      timer = new Timer { Interval = 1000 };
      timer.Tick += delegate { sheet.RefreshValues(); };
      timer.Start();
    }

    private string UnitText() {
      if (sensor.SensorType == SensorType.Temperature)
        return units.TemperatureUnit == TemperatureUnit.Fahrenheit ? "°F" : "°C";
      return SensorTypeInfo.Unit(sensor.SensorType);
    }

    private bool Fahrenheit {
      get { return sensor.SensorType == SensorType.Temperature && units.TemperatureUnit == TemperatureUnit.Fahrenheit; }
    }

    private float DisplayOffset(float celsius) {
      return Fahrenheit ? celsius * 1.8f : celsius;
    }

    private string SourceDetailSentence() {
      string sentence = SensorText.SourceSentence(sensor, units);
      return sentence;
    }

    private string NowText() {
      string now = node.Value;
      if (sensor.Source == SensorSource.Calibrated && !sensor.Correction.IsNone && sensor.RawValue.HasValue)
        now += "  (the hardware reads " + node.ValueToString(sensor.RawValue) + ")";
      return now;
    }

    /// <summary>The correction typed in, or null while a field is not a number.</summary>
    private SensorCorrection? Typed() {
      if (factor == null || offset == null)
        return sensor.Correction;
      if (!EnergyText.TryParseDecimal(factor.Text, out double m) || m < CalibrationMath.MinMultiplier ||
        m > CalibrationMath.MaxMultiplier)
        return null;
      if (!EnergyText.TryParseDecimal(offset.Text, out double o) || Math.Abs(o) > 1000)
        return null;
      float celsius = (float)(Fahrenheit ? o / 1.8 : o);
      SensorCorrection current = sensor.Correction;
      bool same = Math.Abs(m - current.Multiplier) < 1e-6 && Math.Abs(celsius - current.Offset) < 1e-4;
      // An unchanged correction keeps its calibration date.
      return same ? current : new SensorCorrection((float)m, celsius);
    }

    private string PreviewText() {
      SensorCorrection? c = Typed();
      if (c == null)
        return "Type a factor between " + CalibrationMath.MinMultiplier.ToString("0.0", CultureInfo.CurrentCulture) +
          " and " + CalibrationMath.MaxMultiplier.ToString("0.0", CultureInfo.CurrentCulture) + " and an offset.";
      float? raw = sensor.RawValue;
      if (!raw.HasValue)
        return "No reading at the moment.";
      if (c.Value.IsNone)
        return node.ValueToString(raw) + " as the hardware reads it.";
      return node.ValueToString(raw) + " from the hardware  →  " + node.ValueToString(c.Value.Apply(raw.Value)) +
        " shown.";
    }

    private void OnCorrectionEdited() {
      save.Enabled = Typed() != null;
      sheet.RefreshValues();
    }

    private void Save() {
      SensorCorrection? c = Typed();
      if (c == null)
        return;
      string typed = name.Text.Trim();
      string newName = typed.Length == 0 ? sensor.DefaultName : typed;
      if (newName != sensor.Name)
        node.Text = newName;
      if (listed != node.IsVisible)
        node.IsVisible = listed;
      if (!c.Value.Equals(sensor.Correction)) {
        SensorCorrection value = c.Value.IsNone ? SensorCorrection.None : c.Value;
        runLocked(() => sensor.Correction = value);
      }
      DialogResult = DialogResult.OK;
      Close();
    }

    protected override void OnShown(EventArgs e) {
      base.OnShown(e);
      ActiveControl = name.Controls.Count > 0 ? name.Controls[0] : name;
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        timer.Dispose();
      base.Dispose(disposing);
    }
  }
}
