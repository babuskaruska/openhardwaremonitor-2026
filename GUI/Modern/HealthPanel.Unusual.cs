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
using System.Text;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.History;
using OpenHardwareMonitor.Hardware.Reports;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>The Health page's "Unusual lately" module, after drive wear and throttling.</summary>
  public sealed partial class HealthPanel {

    private readonly HealthSectionHeading unusualHeading = new HealthSectionHeading();
    private readonly UnusualCard unusualCard = new UnusualCard();
    private bool unusualShown;
    private bool extrasShown;
    private DriveWearReport? lastDrives;
    private ThrottleReport? lastThrottling;
    private bool lastFullAccess = true;

    /// <summary>Raised when the unusual module is clicked: open the timeline.</summary>
    public event EventHandler? TimelineRequested;

    /// <summary>
    /// Shows unusual temperatures from the long history (null while it is
    /// read), or hides the module when the history is switched off.
    /// </summary>
    public void ShowUnusual(IReadOnlyList<TemperatureAnomaly>? anomalies, bool historyEnabled, bool fahrenheit) {
      unusualShown = historyEnabled;
      if (historyEnabled) {
        unusualHeading.Set("Unusual lately", "Temperatures of the last day against the 30 days before, at the same " +
          "load. Notes, not alarms: a game in a warm room can be the reason.");
        unusualCard.Bind(anomalies, fahrenheit);
      }
      if (extrasShown)
        ShowExtras(lastDrives, lastThrottling, lastFullAccess);
      else
        SetExtras(UnusualBlocks());
    }

    private void RememberExtras(DriveWearReport? drives, ThrottleReport? throttling, bool fullAccess) {
      lastDrives = drives;
      lastThrottling = throttling;
      lastFullAccess = fullAccess;
      extrasShown = true;
    }

    private List<HealthBlock> UnusualBlocks() {
      List<HealthBlock> blocks = new List<HealthBlock>();
      if (unusualShown) {
        if (unusualCard.Clicked == null)
          unusualCard.Clicked = () => TimelineRequested?.Invoke(this, EventArgs.Empty);
        blocks.Add(unusualHeading);
        blocks.Add(unusualCard);
      }
      return blocks;
    }
  }

  /// <summary>
  /// Temperatures that ran unusually warm for their load: one sentence each
  /// with the numbers behind it, or a calm line when nothing stands out.
  /// Clicking it opens the timeline.
  /// </summary>
  internal sealed class UnusualCard : HealthBlock {

    private const int MaxShown = 4;
    private IReadOnlyList<TemperatureAnomaly>? anomalies;
    private bool fahrenheit;
    private string? signature;

    public Action? Clicked;

    public UnusualCard() {
      Cursor = Cursors.Hand;
      AccessibleName = "Unusual lately";
      AccessibleRole = AccessibleRole.PushButton;
    }

    public void Bind(IReadOnlyList<TemperatureAnomaly>? value, bool useFahrenheit) {
      anomalies = value;
      fahrenheit = useFahrenheit;
      StringBuilder b = new StringBuilder();
      b.Append(value == null ? "null" : value.Count.ToString()).Append(useFahrenheit);
      if (value != null)
        foreach (TemperatureAnomaly a in value)
          b.Append('|').Append(HistoryText.Anomaly(a, useFahrenheit));
      string next = b.ToString();
      if (next == signature)
        return;
      signature = next;
      AccessibleDescription = value == null || value.Count == 0 ? "Nothing unusual." : b.ToString();
      Changed();
    }

    protected override void OnClick(EventArgs e) {
      base.OnClick(e);
      Clicked?.Invoke();
    }

    protected override int Render(Graphics? g, int width) {
      EnsureFonts();
      if (g != null)
        Frame(g);
      int pad = S(Theme.ModulePadding);
      int inner = Math.Max(S(200), width - 2 * pad);
      int count = anomalies?.Count ?? 0;
      string lamp = anomalies == null ? "Reading" : count == 0 ? "Nothing unusual"
        : count == 1 ? "1 note" : count.ToString(System.Globalization.CultureInfo.CurrentCulture) + " notes";
      // A note is information, not a state of alarm: amber only to mark that there is one.
      Color tint = anomalies == null ? T.TextTertiary : count == 0 ? T.Signal : T.Warm;
      int y = Header(g, width, "TEMP", "Unusual lately", "Against the last 30 days at the same load", lamp, tint,
        anomalies == null) + S(16);
      if (anomalies == null) {
        y += Paragraph(g, "Reading the long history…", BodyFont!, pad, y, inner, T.TextSecondary);
      } else if (count == 0) {
        y += Paragraph(g, "Every recorded temperature was within its usual range for the load in the last day. This " +
          "needs about a week of history at each load before it can say anything.", BodyFont!, pad, y, inner,
          T.TextSecondary);
      } else {
        for (int i = 0; i < count && i < MaxShown; i++) {
          TemperatureAnomaly a = anomalies[i];
          if (i > 0)
            y += S(10);
          y += Lamped(g, HistoryText.Anomaly(a, fahrenheit), T.Warm, pad, y, inner, T.Text);
          y += S(2);
          y += Paragraph(g, HistoryText.Confidence(a.Confidence) + ": " + HistoryText.Minutes(a.RecentMinutes) +
            " in the last day against " + HistoryText.Minutes(a.UsualMinutes) + " before, usual spread " +
            HistoryText.TemperatureChange(a.UsualSpread, fahrenheit) + ".", RowFont!, pad + S(16), y, inner - S(16),
            T.TextTertiary);
        }
        if (count > MaxShown)
          y += S(8) + Paragraph(g, (count - MaxShown).ToString(System.Globalization.CultureInfo.CurrentCulture) +
            " more on the timeline.", RowFont!, pad, y + S(8), inner, T.TextTertiary);
      }
      y += S(12);
      y += Paragraph(g, "Open the timeline for what changed and when.", RowFont!, pad, y, inner, T.TextSecondary);
      return y + pad;
    }
  }
}
