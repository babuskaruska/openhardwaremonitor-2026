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
using OpenHardwareMonitor.Hardware.Network;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Network data usage in detail: today, the billing cycle and the last 30
  /// days as figures; the data cap as a meter with the pace to the end of the
  /// cycle; the last 30 days as bars; every adapter in a table. Below it, the
  /// cap, the billing day and whether uploads count.
  /// </summary>
  internal sealed class NetworkUsageDialog : ModernDialog {

    private readonly NetworkUsageService service;
    private readonly ModernTextField cap;
    private readonly ModernTextField cycleDay;
    private readonly NetworkUsageView view;
    private bool countsUpload;
    private bool enabled;

    public NetworkUsageDialog(Theme theme, NetworkUsageService service, NetworkUsageReport report)
      : base(theme, Tr("Network data usage"), Tr("What this PC downloaded and uploaded, counted here and kept on this PC.")) {
      this.service = service;
      ClientSize = new Size(Px(760), Px(900));
      MinimumSize = new Size(Px(520), Px(520));
      countsUpload = service.CapCountsUpload;
      enabled = service.Enabled;

      view = new NetworkUsageView { Theme = theme };
      view.Bind(report);

      CultureInfo c = CultureInfo.CurrentCulture;
      cap = new ModernTextField {
        LogicalWidth = 110,
        Text = service.CapGigabytes > 0 ? service.CapGigabytes.ToString("0.###", c) : ""
      };
      cycleDay = new ModernTextField { LogicalWidth = 110, Text = service.CycleDay.ToString(c) };
      SettingsPanel sheet = new SettingsPanel { Theme = theme, ShowHeader = false };
      SettingsSection section = sheet.AddSection("Data cap", "For plans with a monthly allowance. You are told at " +
        "80 % and at 100 %, once each per billing cycle.");
      section.AddEditor("Monthly data cap, GB", "Empty or 0 for no cap. Decimal gigabytes, as providers count.", cap);
      section.AddEditor("Billing cycle starts on day", "1 for calendar months; up to 28.", cycleDay);
      section.AddToggle("Uploads count toward the cap", "Most providers count both directions.",
        () => countsUpload, value => countsUpload = value);
      section.AddToggle("Record data usage", "Off keeps what was recorded.", () => enabled, value => enabled = value);

      Panel content = new BufferedScrollPanel { AutoScroll = true, BackColor = theme.Background };
      content.Controls.Add(view);
      content.Controls.Add(sheet);
      content.Resize += delegate { LayoutContent(content, sheet); };
      SetContent(content);

      AddButton("Save", ButtonKind.Primary, () => {
        if (Apply()) {
          DialogResult = DialogResult.OK;
          Close();
        }
      });
      AddButton("Cancel", ButtonKind.Secondary, Close);
    }

    private void LayoutContent(Panel content, SettingsPanel sheet) {
      int width = content.ClientSize.Width;
      int margin = Px(Theme.PageMargin);
      Point scroll = content.AutoScrollPosition;
      int viewHeight = view.MeasureHeight(width - 2 * margin);
      view.Bounds = new Rectangle(margin + scroll.X, Px(4) + scroll.Y, width - 2 * margin, viewHeight);
      sheet.Bounds = new Rectangle(scroll.X, view.Bottom + Px(4), width, Px(440));
    }

    private bool Apply() {
      CultureInfo c = CultureInfo.CurrentCulture;
      string capText = cap.Text.Trim();
      double capValue = 0;
      if (capText.Length > 0 && (!double.TryParse(capText, NumberStyles.Float, c, out capValue) || capValue < 0 ||
        capValue > 1e7)) {
        ModernMessage.Show(this, Tr("Network data usage"), Tr("The data cap must be a number of gigabytes, such as 500."),
          Tr("Not saved"), Severity.Warm);
        return false;
      }
      if (!int.TryParse(cycleDay.Text.Trim(), NumberStyles.Integer, c, out int day) || day < 1 || day > 28) {
        ModernMessage.Show(this, Tr("Network data usage"), Tr("The billing cycle starts on a day from 1 to 28."),
          Tr("Not saved"), Severity.Warm);
        return false;
      }
      service.CapGigabytes = capValue;
      service.CycleDay = day;
      service.CapCountsUpload = countsUpload;
      service.Enabled = enabled;
      return true;
    }

    /// <summary>Kept for renders: the usage view on top.</summary>
    internal NetworkUsageView View {
      get { return view; }
    }
  }

  /// <summary>The figures, the cap meter, the bars and the adapters of the data usage dialog.</summary>
  internal sealed class NetworkUsageView : HealthBlock {

    private NetworkUsageReport? report;

    public void Bind(NetworkUsageReport value) {
      report = value;
      AccessibleName = TrF("Data usage: {0} {1}", value.CycleLabel, NetworkUsageFormat.DownUp(value.Cycle));
      Changed();
    }

    private static (string Number, string Unit) Split(double bytes) {
      string text = NetworkUsageFormat.Bytes(bytes);
      int space = text.LastIndexOf(' ');
      return space < 0 ? (text, "") : (text.Substring(0, space), text.Substring(space + 1));
    }

    protected override int Render(Graphics? g, int width) {
      EnsureFonts();
      NetworkUsageReport? r = report;
      if (r == null)
        return S(40);
      int y = S(8);

      // Three figures side by side, or stacked when narrow.
      var figures = new (string Caption, UsageTotals Totals)[] {
        (Tr("Today"), r.TodayTotals), (r.CycleLabel, r.Cycle), (Tr("Last 30 days"), r.Last30Days)
      };
      bool row = width >= S(520);
      int column = row ? width / 3 : width;
      int figureHeight = 0;
      for (int i = 0; i < figures.Length; i++) {
        int x = row ? i * column : 0;
        int top = row ? y : y + i * (figureHeight + S(12));
        (string number, string unit) = Split(figures[i].Totals.Total);
        int h = Hero(g, x, top, column - S(12), number, unit, figures[i].Caption, T.Text);
        string split = "↓ " + NetworkUsageFormat.Bytes(figures[i].Totals.Down) + "  ·  ↑ " +
          NetworkUsageFormat.Bytes(figures[i].Totals.Up);
        if (g != null)
          Write(g, split, RowFont!, new Rectangle(x, top + h + S(4), column - S(12), RowFont!.Height), T.TextSecondary);
        figureHeight = h + S(4) + RowFont!.Height;
      }
      y += row ? figureHeight : figures.Length * (figureHeight + S(12)) - S(12);

      // The cap.
      y += S(20);
      if (r.CapBytes > 0) {
        Color lit = r.CapState == DataCapState.Over ? T.Hot : r.CapState == DataCapState.Near ? T.Warm : T.Signal;
        if (g != null) {
          Write(g, Theme.Caption(TrF("Data cap  ·  {0} to {1}", r.CycleStart.ToString(Tr("d MMM"), CultureInfo.CurrentCulture),
            r.CycleEnd.AddDays(-1).ToString(Tr("d MMM"), CultureInfo.CurrentCulture))), CaptionFont!,
            new Rectangle(0, y, width, CaptionFont!.Height), T.TextTertiary);
          Meter(g, new Rectangle(0, y + CaptionFont.Height + S(8), width, S(12)), r.CapUsed, 40, lit);
        }
        y += CaptionFont!.Height + S(8) + S(12) + S(10);
        y += Paragraph(g, NetworkUsageFormat.CapSentence(r), BodyFont!, 0, y, width,
          r.CapState >= DataCapState.Near ? T.Text : T.TextSecondary);
      } else {
        y += Paragraph(g, Tr("No monthly data cap is set. Set one below to be told at 80 % and at 100 %."),
          BodyFont!, 0, y, width, T.TextSecondary);
      }

      // The last 30 days.
      y += S(20);
      int chart = S(150);
      if (g != null) {
        var days = new List<(DateTime, double, double)>();
        foreach (UsagePoint p in r.Daily)
          days.Add((p.Date, (p.Down + p.Up) / 1e9, p.Up / 1e9));
        Bars(g, new Rectangle(0, y, width, chart), Tr("Per day  ·  GB, uploads on top"), days,
          Theme.Blend(T.Background, T.Text, T.IsDark ? 0.30f : 0.26f), Theme.Blend(T.Background, T.Text, 0.78f),
          v => v.ToString(v < 10 ? "0.#" : "0", CultureInfo.CurrentCulture));
      }
      y += chart;

      // Every adapter.
      if (r.Adapters.Count > 0) {
        y += S(20);
        int col = Math.Min(S(120), width / 4);
        int c0 = width - 2 * col, c1 = width - col, c3 = width;
        if (g != null) {
          Write(g, Theme.Caption(Tr("Adapter")), CaptionFont!, new Rectangle(0, y, S(160), CaptionFont!.Height), T.TextTertiary);
          TextRight(g, Theme.Caption(Tr("Today")), CaptionFont, c0, y, T.TextTertiary);
          TextRight(g, Theme.Caption(r.CycleLabel), CaptionFont, c1, y, T.TextTertiary);
          TextRight(g, Theme.Caption(Tr("30 days")), CaptionFont, c3, y, T.TextTertiary);
        }
        y += CaptionFont!.Height + S(6);
        foreach (AdapterUsage a in r.Adapters) {
          if (g != null) {
            Rule(g, y, 0, width);
            int ty = y + (RowHeight - RowFont!.Height) / 2, vy = y + (RowHeight - ValueFont!.Height) / 2;
            Write(g, a.IsPresent ? a.Name : TrF("{0}  ·  not connected", a.Name), RowFont,
              new Rectangle(0, ty, Math.Max(S(60), c0 - col), RowFont.Height), a.IsPresent ? T.Text : T.TextTertiary);
            TextRight(g, NetworkUsageFormat.Bytes(a.Today.Total), ValueFont, c0, vy, T.TextSecondary);
            TextRight(g, NetworkUsageFormat.Bytes(a.Cycle.Total), ValueFont, c1, vy, T.Text);
            TextRight(g, NetworkUsageFormat.Bytes(a.Last30Days.Total), ValueFont, c3, vy, T.TextSecondary);
          }
          y += RowHeight;
        }
      }

      y += S(16);
      string since = r.FirstDate.HasValue ? TrF("Counting since {0}.", HealthText.Date(r.FirstDate.Value)) + " " : "";
      y += Paragraph(g, since + Tr("Counted from this PC's own network adapters, so other devices on your network " +
        "are not included. Decimal units, as providers count. Stays on this PC, in network-usage.json."),
        CaptionFont!, 0, y, width, T.TextTertiary);
      return y + S(8);
    }
  }
}
