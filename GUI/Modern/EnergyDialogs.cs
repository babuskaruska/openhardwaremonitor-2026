/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Drawing;
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Calibration against a plug-in wall meter: shows the estimate live and
  /// takes what the meter shows now. The owner scales every figure with it.
  /// </summary>
  internal sealed class EnergyCalibrateDialog : ModernDialog {

    private readonly ModernTextField meter;
    private readonly Func<double> estimate;
    private readonly Timer timer;
    private readonly SettingsPanel sheet;
    private readonly ModernButton calibrate;

    public EnergyCalibrateDialog(Theme theme, Func<double> estimate, bool calibrated)
      : base(theme, Tr("Calibrate with a wall meter"), Tr("Makes the figure from the wall match a real measurement.")) {
      this.estimate = estimate;
      ClientSize = new Size(Px(600), Px(470));
      MinimumSize = new Size(Px(480), Px(400));

      meter = new ModernTextField { LogicalWidth = 110 };
      sheet = new SettingsPanel { Theme = theme, ShowHeader = false };
      SettingsSection section = sheet.AddSection("Wall meter",
        "Plug the PC into a wall meter (a plug-in power meter). Let it settle at a steady load, idle is fine, " +
        "and type what the meter shows. Every figure, including the history from now on, is scaled to match. " +
        "Plug only the PC into the meter, or add the monitor's watts in Settings › Energy as well.");
      section.AddInfo("OHM Bench estimates", () => {
        double w = estimate();
        return double.IsNaN(w) ? Tr("No reading yet.") : calibrated ? TrF("{0}, with the current calibration", EnergyText.Watts(w)) : EnergyText.Watts(w);
      });
      section.AddEditor("The meter shows (W)", TrF("Watts, for example {0}.", 182.5.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture)), meter);
      SetContent(sheet);

      calibrate = AddButton(Tr("Calibrate"), ButtonKind.Primary, () => {
        if (TryWatts(out double watts)) {
          Watts = watts;
          DialogResult = DialogResult.OK;
          Close();
        }
      });
      AddButton(Tr("Cancel"), ButtonKind.Secondary, Close);
      meter.TextChanged += delegate { calibrate.Enabled = TryWatts(out _); };
      calibrate.Enabled = false;

      timer = new Timer { Interval = 1000 };
      timer.Tick += delegate { sheet.RefreshValues(); };
      timer.Start();
    }

    /// <summary>What the meter showed, after OK.</summary>
    public double Watts { get; private set; } = double.NaN;

    private bool TryWatts(out double watts) {
      return EnergyText.TryParseDecimal(meter.Text, out watts) && watts >= 5 && watts <= 5000;
    }

    protected override void OnShown(EventArgs e) {
      base.OnShown(e);
      // The text box inside the well takes the typing.
      ActiveControl = meter.Controls.Count > 0 ? meter.Controls[0] : meter;
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        timer.Dispose();
      base.Dispose(disposing);
    }
  }
}
