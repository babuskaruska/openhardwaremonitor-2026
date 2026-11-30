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
using System.Linq;
using System.Text;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Diagnostics;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The recent-alert log, newest first, as one ruled sheet: a severity dot,
  /// the title, the time as a caption and the message under it. Lamps above
  /// the sheet count the alerts by severity; Copy puts the log on the
  /// clipboard as plain text for a bug report or an AI assistant.
  /// </summary>
  internal sealed class RecentAlertsDialog : ModernDialog {

    public RecentAlertsDialog(Theme theme, IReadOnlyList<AlertRecord> alerts)
      : base(theme, Tr("Recent alerts"),
        TrN(AlertEngine.MaxRecentAlerts, "The last {0} alert since OHM Bench started, newest first.",
          "The last {0} alerts since OHM Bench started, newest first.")) {
      if (alerts.Count == 0) {
        Header.EmptyMessage = Tr("Nothing yet. Alerts appear here when a reading needs attention.");
      } else {
        Panel body = new BufferedScrollPanel { AutoScroll = true, BackColor = theme.Background };
        int warnings = Count(alerts, DiagnosticSeverity.Warning);
        SeverityLamps lamps = new SeverityLamps(theme, new[] {
          (Count(alerts, DiagnosticSeverity.Critical), Tr("Critical"), theme.Hot),
          (warnings, TrN(warnings, "Warning", "Warnings"), theme.Warm),
          (Count(alerts, DiagnosticSeverity.Info), Tr("Information"), theme.Signal)
        });
        FactList list = new FactList(theme, alerts.Select(alert => new FactList.Item(alert.DisplayTitle,
          alert.DisplayMessage, Tint(theme, alert.Severity), AlertValueFormat.Time(alert.Time))));
        body.Controls.Add(lamps);
        body.Controls.Add(list);
        body.Resize += delegate {
          int margin = Px(24);
          int width = Math.Max(Px(200), body.ClientSize.Width - 2 * margin);
          Point scroll = body.AutoScrollPosition;
          int lampHeight = lamps.MeasureHeight();
          lamps.Bounds = new Rectangle(margin + scroll.X, Px(2) + scroll.Y, width, lampHeight);
          list.Bounds = new Rectangle(margin + scroll.X, Px(2) + lampHeight + Px(12) + scroll.Y,
            width, list.MeasureHeight(width));
          body.AutoScrollMargin = new Size(0, Px(16));
        };
        SetContent(body);
      }
      AddButton("Close", ButtonKind.Primary, Close);
      if (alerts.Count > 0)
        AddButton("Copy", ButtonKind.Secondary, () => DiagnosticsExport.TryCopyToClipboard(AsText(alerts)));
      // With nothing to list, the sentence needs no tall empty sheet under it.
      ClientSize = new Size(Px(640), Px(alerts.Count == 0 ? 230 : 620));
      MinimumSize = new Size(Px(420), Px(alerts.Count == 0 ? 200 : 360));
    }

    private static int Count(IReadOnlyList<AlertRecord> alerts, DiagnosticSeverity severity) {
      return alerts.Count(a => a.Severity == severity);
    }

    private static Color Tint(Theme theme, DiagnosticSeverity severity) {
      return severity == DiagnosticSeverity.Critical ? theme.Hot
        : severity == DiagnosticSeverity.Warning ? theme.Warm : theme.Signal;
    }

    /// <summary>The log as plain text, oldest last, as it is shown.</summary>
    internal static string AsText(IReadOnlyList<AlertRecord> alerts) {
      StringBuilder text = new StringBuilder();
      foreach (AlertRecord alert in alerts) {
        text.Append(alert.Time.LocalDateTime.ToString("g", CultureInfo.CurrentCulture))
          .Append("  ").Append(alert.Severity).Append("  ").AppendLine(alert.DisplayTitle);
        text.Append("  ").AppendLine(alert.DisplayMessage);
      }
      return text.ToString();
    }

    /// <summary>A row of lamps counting alerts by severity; empty counts are left out.</summary>
    private sealed class SeverityLamps : Control {

      private readonly Theme theme;
      private readonly (int Count, string Label, Color Tint)[] counts;
      private int fontDpi;
      private Font? font;

      public SeverityLamps(Theme theme, (int Count, string Label, Color Tint)[] counts) {
        this.theme = theme;
        this.counts = counts;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
          ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = string.Join(", ", counts.Where(c => c.Count > 0)
          .Select(c => c.Count + " " + c.Label));
      }

      private float S(float logical) {
        return logical * DeviceDpi / 96f;
      }

      private void EnsureFont() {
        if (font != null && fontDpi == DeviceDpi)
          return;
        font?.Dispose();
        fontDpi = DeviceDpi;
        font = Theme.CaptionFont(fontDpi, 7.5f);
      }

      public int MeasureHeight() {
        EnsureFont();
        return (int)Math.Ceiling(Lamp.Measure("0", font!, S(1)).Height);
      }

      protected override void OnPaint(PaintEventArgs e) {
        EnsureFont();
        Graphics g = e.Graphics;
        g.Clear(theme.Background);
        float x = 0;
        foreach ((int count, string label, Color tint) in counts) {
          if (count == 0)
            continue;
          string text = count.ToString(CultureInfo.CurrentCulture) + "  " + label;
          Lamp.Draw(g, theme, new PointF(x, 0), text, font!, tint, S(1), theme.Background);
          x += Lamp.Measure(text, font!, S(1)).Width + S(8);
        }
      }

      protected override void Dispose(bool disposing) {
        if (disposing)
          font?.Dispose();
        base.Dispose(disposing);
      }
    }
  }
}
