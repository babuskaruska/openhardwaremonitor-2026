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
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.History;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The "compared with the past" module under the history chart: the
  /// sensor's last two days against a week, a month and a year ago, matched
  /// by load band, one row per band with readings now. Also where a sensor
  /// is added to or taken out of the long history.
  /// </summary>
  public sealed class HistoryComparePanel : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine;

    private static string[]? columns;
    private static string[] Columns => columns ??= new[] { Tr("Now"), Tr("A week ago"), Tr("A month ago"), Tr("A year ago") };

    private readonly ModernButton recordButton;
    private Theme theme = Theme.Current;
    private IReadOnlyList<PastComparison>? comparisons;
    private bool recorded;
    private bool available;
    private bool fahrenheit;
    // Set from the start: the page can be painted (a page transition takes
    // a picture of it) before Bind has run, and with neither a message nor
    // comparisons the paint failed and took the window to the crash dialog.
    private string? message = Tr("Choose a sensor to compare it with the past.");
    private int fontDpi;
    private Font? captionFont, valueFont, bodyFont, changeFont;

    public HistoryComparePanel() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      AccessibleRole = AccessibleRole.Table;
      AccessibleName = Tr("Compared with the past");
      recordButton = new ModernButton { Text = Tr("Record long-term"), Kind = ButtonKind.Secondary };
      recordButton.Click += delegate { RecordToggled?.Invoke(this, !recorded); };
      Controls.Add(recordButton);
    }

    /// <summary>Raised with true to start recording the sensor long-term, false to stop.</summary>
    public event EventHandler<bool>? RecordToggled;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        recordButton.Theme = theme;
        Invalidate();
      }
    }

    /// <summary>
    /// What to show: the comparisons (null while reading), whether the
    /// sensor is recorded, and whether there is a sensor at all.
    /// </summary>
    public void Bind(IReadOnlyList<PastComparison>? value, bool isRecorded, bool hasSensor, bool useFahrenheit) {
      comparisons = value;
      recorded = isRecorded;
      available = hasSensor;
      fahrenheit = useFahrenheit;
      recordButton.Text = recorded ? Tr("Stop recording long-term") : Tr("Record long-term");
      recordButton.Visible = hasSensor;
      message = null;
      if (!hasSensor)
        message = Tr("Choose a sensor to compare it with the past.");
      else if (!recorded && (value == null || !Any(value)))
        message = Tr("This sensor is not in the long history. Record it to compare it with a week, a month and a year ago.");
      else if (value == null)
        message = Tr("Reading the long history…");
      else if (!Any(value))
        message = Tr("Comparisons appear once there are readings at the same load from a week ago. Until then this shows nothing rather than a guess.");
      AccessibleDescription = Describe();
      PerformLayout();
      Invalidate();
    }

    private static bool Any(IReadOnlyList<PastComparison> list) {
      foreach (PastComparison p in list)
        if (p.HasResult)
          return true;
      return false;
    }

    private string Describe() {
      if (message != null || comparisons == null)
        return message ?? "";
      List<string> parts = new List<string>();
      foreach (PastComparison p in comparisons)
        parts.Add(HistoryText.Comparison(p, fahrenheit));
      return string.Join(" ", parts);
    }

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && captionFont != null)
        return;
      foreach (Font? f in new[] { captionFont, valueFont, bodyFont, changeFont })
        f?.Dispose();
      fontDpi = DeviceDpi;
      captionFont = Theme.CaptionFont(DeviceDpi, 7.5f);
      valueFont = Theme.FigureFont(DeviceDpi, 10.5f);
      changeFont = Theme.FigureFont(DeviceDpi, 9f);
      bodyFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        foreach (Font? f in new[] { captionFont, valueFont, bodyFont, changeFont })
          f?.Dispose();
      base.Dispose(disposing);
    }

    private List<LoadBand> Rows() {
      List<LoadBand> rows = new List<LoadBand>();
      if (comparisons == null || comparisons.Count == 0)
        return rows;
      foreach (BandComparison b in comparisons[0].Bands)
        if (b.Now != null && b.Now.Minutes >= HistoryAnalysis.MinimumMinutes)
          rows.Add(b.Band);
      return rows;
    }

    /// <summary>The height the module needs at <paramref name="width"/>.</summary>
    public int MeasureHeight(int width) {
      EnsureFonts();
      int pad = S(Theme.ModulePadding);
      int head = captionFont!.Height + S(12);
      if (message != null) {
        int text = TextRenderer.MeasureText(message, bodyFont!, new Size(Math.Max(1, width - 2 * pad - S(220)), int.MaxValue),
          TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
        return pad + head + Math.Max(text, recordButton.GetPreferredSize(Size.Empty).Height) + pad;
      }
      int rows = Math.Max(1, Rows().Count);
      return pad + head + S(22) + rows * S(28) + S(8) + bodyFont!.Height + pad;
    }

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      int pad = S(Theme.ModulePadding);
      Size size = recordButton.GetPreferredSize(Size.Empty);
      recordButton.Bounds = new Rectangle(Width - pad - size.Width, pad - S(4), size.Width, size.Height);
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      RectangleF surface = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      using (GraphicsPath path = Theme.RoundedRect(surface, S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(theme.Surface), path);
        g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), path);
      }
      int pad = S(Theme.ModulePadding);
      int right = recordButton.Visible ? recordButton.Left - S(12) : Width - pad;
      TextRenderer.DrawText(g, Theme.Caption(Tr("Same load, compared with the past")), captionFont,
        new Rectangle(pad, pad, Math.Max(1, right - pad), captionFont!.Height), theme.TextTertiary,
        Flags | TextFormatFlags.EndEllipsis);
      int y = pad + captionFont.Height + S(12);
      if (message != null || comparisons == null || comparisons.Count == 0) {
        TextRenderer.DrawText(g, message ?? "", bodyFont, new Rectangle(pad, y, Math.Max(1, Width - 2 * pad - S(220)),
          Height - y - pad), theme.TextSecondary, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        return;
      }

      SensorType type = comparisons![0].SensorType;
      int bandWidth = S(90);
      int columnWidth = (Width - 2 * pad - bandWidth) / Columns.Length;
      for (int c = 0; c < Columns.Length; c++)
        TextRenderer.DrawText(g, Theme.Caption(Columns[c]), captionFont,
          new Point(pad + bandWidth + c * columnWidth, y), theme.TextSecondary, Flags);
      y += S(22);
      foreach (LoadBand band in Rows()) {
        float ry = y + 0.5f;
        g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), pad, ry, Width - pad, ry);
        int row = S(28);
        int ty = y + (row - valueFont!.Height) / 2;
        TextRenderer.DrawText(g, HistoryText.BandTitle(band), bodyFont, new Point(pad, y + (row - bodyFont!.Height) / 2),
          theme.TextSecondary, Flags);
        BandComparison now = Find(comparisons[0], band)!;
        TextRenderer.DrawText(g, HistoryText.Value(now.Now!.Median, type, fahrenheit), valueFont,
          new Point(pad + bandWidth, ty), theme.Text, Flags);
        for (int c = 0; c < comparisons.Count && c < 3; c++) {
          BandComparison? b = Find(comparisons[c], band);
          int x = pad + bandWidth + (c + 1) * columnWidth;
          if (b == null || b.Confidence == HistoryConfidence.NotEnoughData) {
            TextRenderer.DrawText(g, "—", valueFont, new Point(x, ty), theme.TextTertiary, Flags);
            continue;
          }
          string value = HistoryText.Value(b.Past!.Median, type, fahrenheit);
          TextRenderer.DrawText(g, value, valueFont, new Point(x, ty), theme.TextSecondary, Flags);
          Size size = TextRenderer.MeasureText(value, valueFont, Size.Empty, Flags);
          string change = TrF("{0} now", HistoryText.Change(b.Change, type, fahrenheit));
          Size changeSize = TextRenderer.MeasureText(change, changeFont!, Size.Empty, Flags);
          if (size.Width + S(8) + changeSize.Width <= columnWidth - S(6))
            TextRenderer.DrawText(g, change, changeFont, new Point(x + size.Width + S(8),
              ty + (int)Math.Round(Theme.Ascent(valueFont) - Theme.Ascent(changeFont!))), theme.TextTertiary, Flags);
        }
        y += row;
      }
      if (Rows().Count == 0) {
        TextRenderer.DrawText(g, Tr("No steady readings in the last two days yet."), bodyFont, new Point(pad, y + S(6)),
          theme.TextSecondary, Flags);
        y += S(28);
      }
      // What it cannot see, in one line.
      string limit = "";
      string room = LongHistoryService.RoomLimit;
      foreach (PastComparison p in comparisons)
        foreach (string l in p.Limits)
          if (limit.Length == 0 || (l == room && limit != room))
            limit = l;
      if (limit.Length > 0)
        TextRenderer.DrawText(g, TrF("Last two days against two days around then, steady minutes only. {0}", limit), bodyFont,
          new Rectangle(pad, y + S(8), Width - 2 * pad, bodyFont!.Height), theme.TextTertiary, Flags | TextFormatFlags.EndEllipsis);
    }

    private static BandComparison? Find(PastComparison p, LoadBand band) {
      foreach (BandComparison b in p.Bands)
        if (b.Band == band)
          return b;
      return null;
    }
  }
}
