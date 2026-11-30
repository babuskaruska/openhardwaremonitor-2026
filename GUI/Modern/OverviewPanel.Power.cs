/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The whole PC's power from the wall, at the top right of the overview:
  /// a small framed readout with rolling digits and, when there is room,
  /// what today used and cost. Clicking it opens the Energy page.
  /// </summary>
  partial class OverviewPanel {

    /// <summary>
    /// The PC's power from the wall in watts (NaN hides the readout) and a
    /// short line about today, such as "Today 1.24 kWh · 21 c". Read after
    /// each update while the overview shows, so it must be cheap: the line
    /// should be cached by the owner.
    /// </summary>
    public Func<(double Watts, string? Caption)>? PowerStatus { get; set; }

    /// <summary>
    /// "EST" or "CAL" after the readout's label when the figure is estimated
    /// or calibrated rather than measured; null for a measured one.
    /// </summary>
    public Func<string?>? PowerTag { get; set; }

    /// <summary>Raised when the power readout is clicked.</summary>
    public event EventHandler? PowerRequested;

    private void UpdatePower() {
      if (PowerStatus == null) {
        header.SetPower(double.NaN, null);
        return;
      }
      (double watts, string? caption) = PowerStatus();
      header.SetPowerTag(PowerTag?.Invoke());
      header.SetPower(watts, caption);
    }
  }

  partial class OverviewHeader {

    private static string PowerLabelMeasured => Tr("PC POWER  ›");
    private static string PowerLabelEstimated => Tr("PC POWER · EST  ›");
    private static string PowerLabelCalibrated => Tr("PC POWER · CAL  ›");
    private string PowerLabel = PowerLabelMeasured;

    /// <summary>Marks the figure as estimated ("EST") or calibrated ("CAL"); null for measured.</summary>
    public void SetPowerTag(string? tag) {
      string label = tag == "EST" ? PowerLabelEstimated : tag == "CAL" ? PowerLabelCalibrated : PowerLabelMeasured;
      if (ReferenceEquals(label, PowerLabel))
        return;
      PowerLabel = label;
      if (!powerBounds.IsEmpty)
        Invalidate();
    }

    // Whole watts as text, made once each: the readout changes every second
    // and should not allocate a string for it.
    private static readonly string?[] wattTexts = new string?[2000];
    private static CultureInfo? wattCulture;

    private Odometer? powerOdometer;
    private double powerWatts = double.NaN;
    private int powerShown = int.MinValue;
    private string? powerCaption;
    private Rectangle powerBounds;
    private bool powerHover;
    private int powerDpi;
    private Font? powerFont, powerUnitFont;

    public event EventHandler? PowerClicked;

    /// <summary>Whether the readout is drawn; for tests and renders.</summary>
    internal bool ShowsPower {
      get { return !powerBounds.IsEmpty; }
    }

    private static string WattText(double watts) {
      if (watts < 9.95 || watts >= wattTexts.Length - 0.5)
        return EnergyText.WattsNumber(watts);
      CultureInfo culture = CultureInfo.CurrentCulture;
      if (!ReferenceEquals(culture, wattCulture)) {
        Array.Clear(wattTexts);
        wattCulture = culture;
      }
      int n = (int)Math.Round(watts);
      return wattTexts[n] ??= EnergyText.WattsNumber(n, culture);
    }

    /// <summary>Shows the reading; repaints only the readout, and only when its text changed.</summary>
    public void SetPower(double watts, string? caption) {
      bool before = !double.IsNaN(powerWatts), now = !double.IsNaN(watts);
      powerWatts = watts;
      if (before != now) {
        powerShown = int.MinValue;
        Invalidate();
      }
      if (!string.Equals(caption, powerCaption, StringComparison.Ordinal)) {
        powerCaption = caption;
        // A longer line can change the readout's width.
        Invalidate();
      }
      if (!now)
        return;
      int key = watts < 9.95 ? -1 - (int)Math.Round(Math.Max(0, watts) * 10) : (int)Math.Round(watts);
      if (key == powerShown)
        return;
      bool widthChanges = powerShown == int.MinValue ||
        (powerShown < 0) != (key < 0) || Digits(powerShown) != Digits(key);
      powerShown = key;
      powerOdometer ??= new Odometer(this) { InvalidateRegion = () => powerBounds };
      powerOdometer.Set(WattText(watts), (float)watts);
      if (widthChanges)
        Invalidate();
    }

    private static int Digits(int key) {
      return key < 0 ? 1 : key < 10 ? 1 : key < 100 ? 2 : key < 1000 ? 3 : 4;
    }

    private void SetPowerHover(bool value) {
      if (powerHover == value)
        return;
      powerHover = value;
      if (!powerBounds.IsEmpty)
        Invalidate(powerBounds);
    }

    private void EnsurePowerFonts() {
      if (powerDpi == DeviceDpi && powerFont != null)
        return;
      DisposePowerFonts();
      powerDpi = DeviceDpi;
      powerFont = Theme.CreateFont(Theme.DisplayFamily, 29f, FontStyle.Regular, DeviceDpi);
      powerUnitFont = Theme.CreateFont(Theme.FigureLightFamily, 14f, FontStyle.Regular, DeviceDpi);
    }

    private void DisposePowerFonts() {
      powerFont?.Dispose();
      powerUnitFont?.Dispose();
      powerFont = null;
      powerUnitFont = null;
    }

    /// <summary>The width of the smallest readout (the figure alone); 0 while there is no reading.</summary>
    private float PowerMinimumWidth() {
      if (double.IsNaN(powerWatts) || powerOdometer == null)
        return 0;
      EnsurePowerFonts();
      float figureWidth = Math.Max(powerOdometer.MeasureWidest(powerFont!),
        TextRenderer.MeasureText("888", powerFont!, Size.Empty, Flags).Width);
      return S(14) + figureWidth + S(5) + TextRenderer.MeasureText("W", powerUnitFont!, Size.Empty, Flags).Width + S(14);
    }

    /// <summary>
    /// Draws the readout right-aligned at <paramref name="right"/>, as tall as
    /// the title block. It drops today's line, then its label, when the
    /// title and chips leave too little room.
    /// </summary>
    /// <returns>The readout's left edge, or <paramref name="right"/> when it is hidden.</returns>
    private float DrawPower(Graphics g, float right, float top, float height, float leftExtent) {
      powerBounds = Rectangle.Empty;
      if (double.IsNaN(powerWatts) || powerOdometer == null)
        return right;
      EnsurePowerFonts();
      Font figure = powerFont!, unit = powerUnitFont!, caption = chipFont!;
      float pad = S(14);
      float figureWidth = Math.Max(powerOdometer.MeasureWidest(figure),
        TextRenderer.MeasureText("888", figure, Size.Empty, Flags).Width);
      float unitWidth = TextRenderer.MeasureText("W", unit, Size.Empty, Flags).Width;
      float reading = figureWidth + S(5) + unitWidth;
      string today = powerCaption != null ? EnergyText.Caption(powerCaption) : "";
      float lamp = S(6) + S(7);
      float labelWidth = lamp + TextRenderer.MeasureText(PowerLabel, caption, Size.Empty, Flags).Width;
      float todayWidth = today.Length > 0 ? TextRenderer.MeasureText(today, caption, Size.Empty, Flags).Width : 0;
      float gap = S(28);

      float available = right - leftExtent - S(24);
      float full = pad + reading + gap + Math.Max(labelWidth, todayWidth) + pad;
      float medium = pad + reading + gap + labelWidth + pad;
      float small = pad + reading + pad;
      int variant = today.Length > 0 && full <= available ? 2 : medium <= available ? 1 : 0;
      float width = variant == 2 ? full : variant == 1 ? medium : small;
      RectangleF box = new RectangleF(right - width, top, width, height);
      powerBounds = Rectangle.Ceiling(RectangleF.Inflate(box, 1, 1));

      Color fill = powerHover ? theme.SurfaceHover : theme.Surface;
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using (GraphicsPath path = Theme.RoundedRect(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1),
        S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(fill), path);
        g.DrawPath(PaintCache.Pen(powerHover ? theme.BorderStrong : theme.Border, Math.Max(1f, S(1))), path);
      }
      g.SmoothingMode = mode;

      float figureY = box.Top + (box.Height - figure.Height) / 2f + S(2);
      float x = box.Left + pad;
      powerOdometer.Draw(g, figure, new PointF(x - S(1), figureY), theme.Text, fill);
      float drawn = powerOdometer.Measure(figure);
      float baseline = figureY + Theme.Ascent(figure);
      TextRenderer.DrawText(g, "W", unit, new Point((int)(x - S(1) + drawn + S(5)),
        (int)Math.Round(baseline - Theme.Ascent(unit))), theme.TextTertiary, Flags);
      if (variant == 0)
        return box.Left;

      float textX = x + reading + gap;
      float ruleX = (float)Math.Round(textX - gap / 2) + 0.5f;
      g.SmoothingMode = SmoothingMode.None;
      g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), ruleX, box.Top + S(10), ruleX, box.Bottom - S(10));
      g.SmoothingMode = mode;
      // A live lamp before the label, like the status chips: this reading moves.
      void Label(float y) {
        float dot = S(6);
        g.FillRectangle(PaintCache.Brush(theme.Signal), textX, y + (caption.Height - dot) / 2f, dot, dot);
        TextRenderer.DrawText(g, PowerLabel, caption, new Point((int)(textX + lamp), (int)y), theme.TextSecondary, Flags);
      }
      if (variant == 1) {
        Label(box.Top + (box.Height - caption.Height) / 2);
        return box.Left;
      }
      float lines = caption.Height * 2 + S(6);
      float labelTop = box.Top + (box.Height - lines) / 2;
      Label(labelTop);
      TextRenderer.DrawText(g, today, caption, new Point((int)textX, (int)(labelTop + caption.Height + S(6))),
        theme.TextTertiary, Flags);
      return box.Left;
    }
  }
}
