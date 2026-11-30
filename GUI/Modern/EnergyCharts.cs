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
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Energy;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>A line of a chart's hover readout: text, an optional colour swatch, bold for the first.</summary>
  internal readonly struct TipLine {

    public TipLine(string text, Color swatch = default, bool bold = false, bool hatched = false) {
      Text = text;
      Swatch = swatch;
      Bold = bold;
      Hatched = hatched;
    }

    public string Text { get; }
    public Color Swatch { get; }
    public bool Bold { get; }
    public bool Hatched { get; }
  }

  /// <summary>Shared by the two charts: the hover readout, drawn as a small level-2 panel.</summary>
  internal abstract class EnergyChartModule : EnergyModule {

    protected int hover = -1;

    protected void DrawTip(Graphics g, List<TipLine> lines, int anchorX, int top, Rectangle within) {
      if (lines.Count == 0)
        return;
      Theme t = Theme;
      int pad = S(10), swatch = S(9), lineGap = S(3);
      int width = 0, height = 0;
      foreach (TipLine line in lines) {
        Size size = Measure(line.Text, line.Bold ? TitleFont : SmallFont);
        width = Math.Max(width, size.Width + (line.Swatch.IsEmpty ? 0 : swatch + S(8)));
        height += (line.Bold ? TitleFont.Height : SmallFont.Height) + lineGap;
      }
      height -= lineGap;
      Rectangle box = new Rectangle(anchorX + S(12), top, width + 2 * pad, height + 2 * pad);
      if (box.Right > within.Right)
        box.X = anchorX - S(12) - box.Width;
      if (box.Left < within.Left)
        box.X = within.Left;
      using (GraphicsPath path = Theme.RoundedRect(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1),
        SF(Theme.RadiusControl))) {
        g.FillPath(PaintCache.Brush(t.IsDark ? Theme.Blend(t.Surface, t.Text, 0.06f) : t.Surface), path);
        g.DrawPath(PaintCache.Pen(t.BorderStrong, Math.Max(1f, SF(1))), path);
      }
      int y = box.Top + pad;
      foreach (TipLine line in lines) {
        Font font = line.Bold ? TitleFont : SmallFont;
        int x = box.Left + pad;
        if (!line.Swatch.IsEmpty) {
          EnergyPaint.Fill(g, new RectangleF(x, y + (font.Height - swatch) / 2f, swatch, swatch), line.Swatch,
            line.Hatched, t.Surface, SF(1));
          x += swatch + S(8);
        }
        Write(g, line.Text, font, new Point(x, y), line.Bold ? t.Text : t.TextSecondary);
        y += font.Height + lineGap;
      }
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      if (hover != -1) {
        hover = -1;
        Invalidate();
      }
    }

    protected void SetHover(int index) {
      if (index == hover)
        return;
      hover = index;
      Invalidate();
    }

    protected void DrawEmpty(Graphics g, Rectangle area, string text) {
      using (GraphicsPath frame = Theme.RoundedRect(new RectangleF(area.Left + 0.5f, area.Top + 0.5f,
        area.Width - 1, area.Height - 1), SF(Theme.RadiusSmall)))
        g.FillPath(PaintCache.Brush(Theme.Blend(Theme.Surface, Theme.SurfaceSunken, 0.45f)), frame);
      Rectangle inner = Rectangle.Inflate(area, -S(24), -S(12));
      int h = WrapHeight(text, BodyFont, inner.Width);
      TextRenderer.DrawText(g, text, BodyFont, new Rectangle(inner.Left, area.Top + (area.Height - h) / 2, inner.Width, h),
        Theme.TextTertiary, WrapFlags | TextFormatFlags.HorizontalCenter);
    }

    protected void DashedLine(Graphics g, Color color, float x1, float y1, float x2, float y2) {
      using (Pen pen = new Pen(color, Math.Max(1f, SF(1))) { DashPattern = new[] { 3f, 3f } })
        g.DrawLine(pen, x1, y1, x2, y2);
    }
  }

  /// <summary>
  /// Energy use as stacked bars by part: the last 48 hours, 30 days or 12
  /// months. With an exchange price the hourly view draws the price over
  /// the bars, and "now" is marked. Hovering a bar shows its numbers.
  /// </summary>
  internal sealed class EnergyUsageCard : EnergyChartModule {

    private static string[] Ranges => new[] { Tr("Day"), Tr("Month"), Tr("Year") };
    private static readonly int[] SlotCounts = { 48, 30, 12 };

    private readonly SegmentedControl picker;
    private EnergyReport? report;
    private int range;
    private Slot[] slots = Array.Empty<Slot>();
    private bool anyData;
    private readonly bool[] groupsPresent = new bool[EnergyText.Groups.Length];
    private bool showPrice;
    private string caption = "";
    private Rectangle headBounds, legendBounds, plotArea, plot;
    private double axisTop = 1, axisStep = 0.25;
    private double priceLow, priceHigh = 1, priceStep = 1;

    private struct Slot {
      public DateTime Start;      // local, for labels
      public DateTime StartUtc;
      public EnergyPeriod? Period;
      public double[] Groups;
      public double Price;        // in the axis unit (cents when the currency has them); NaN when unknown
    }

    public EnergyUsageCard() {
      picker = new SegmentedControl { Items = Ranges, SelectedIndex = 0, AccessibleName = Tr("Energy use range") };
      picker.SelectedIndexChanged += delegate {
        if (picker.SelectedIndex < 0 || picker.SelectedIndex == range)
          return;
        range = picker.SelectedIndex;
        hover = -1;
        if (report != null)
          Rebuild(report, true);
      };
      Controls.Add(picker);
      Theme = Theme;
    }

    public void Bind(EnergyReport value) {
      report = value;
      Rebuild(value, false);
    }

    private void Rebuild(EnergyReport r, bool force) {
      slots = BuildSlots(r, range);
      anyData = false;
      Array.Clear(groupsPresent);
      double max = 0, kWh = 0, cost = 0;
      bool hasCost = false;
      double priceMin = double.MaxValue, priceMax = double.MinValue;
      foreach (Slot s in slots) {
        if (s.Period == null)
          continue;
        double total = 0;
        for (int i = 0; i < s.Groups.Length; i++) {
          total += s.Groups[i];
          if (s.Groups[i] > 0)
            groupsPresent[i] = true;
        }
        // The hour in progress alone is not a chart yet: a few minutes would
        // fill the whole height. It counts from a quarter of an hour on.
        bool partial = range == 0 && s.StartUtc.AddHours(1) > DateTime.UtcNow;
        if ((s.Period.CoveredHours > 0 || total > 0) && (!partial || s.Period.CoveredHours >= 0.25))
          anyData = true;
        max = Math.Max(max, total);
        kWh += s.Period.KWh;
        if (s.Period.Cost is double c) {
          cost += c;
          hasCost = true;
        }
      }
      showPrice = range == 0 && r.PriceMode == PriceMode.Spot;
      if (showPrice) {
        foreach (Slot s in slots)
          if (!double.IsNaN(s.Price)) {
            priceMin = Math.Min(priceMin, s.Price);
            priceMax = Math.Max(priceMax, s.Price);
          }
        if (priceMin > priceMax) {
          showPrice = false;
        } else {
          double low = Math.Min(0, priceMin);
          (double top, double step) = EnergyText.Axis(Math.Max(priceMax - low, 0.01), 4);
          priceStep = step;
          priceLow = low < 0 ? Math.Floor(low / step) * step : 0;
          priceHigh = priceLow + Math.Ceiling((priceMax - priceLow) / step - 1e-9) * step;
          if (priceHigh <= priceLow)
            priceHigh = priceLow + step;
          _ = top;
        }
      }
      // Never so tight that a quiet hour, day or month looks like a full one.
      (axisTop, axisStep) = EnergyText.Axis(Math.Max(max, range == 0 ? 0.1 : range == 1 ? 1 : 10), 4);

      string span = range == 0 ? Tr("Last 48 hours") : range == 1 ? Tr("Last 30 days") : Tr("Last 12 months");
      caption = anyData
        ? span + "  ·  " + EnergyText.Energy(kWh) + (hasCost ? "  ·  " + EnergyText.Money(cost, r.CurrencySymbol, r.CurrencyCode) : "")
        : span;

      StringBuilder b = new StringBuilder(512);
      b.Append(range).Append('|').Append(caption).Append('|').Append(showPrice).Append('|')
        .Append(axisTop).Append('|').Append(DateTime.Now.Hour);
      foreach (Slot s in slots) {
        b.Append('|');
        if (s.Period != null)
          b.Append(Math.Round(s.Period.KWh * 1000)).Append(':').Append(Math.Round(s.Period.CoveredHours, 2));
        if (!double.IsNaN(s.Price))
          b.Append('p').Append(Math.Round(s.Price, 2));
      }
      if (!Changed(b.ToString()) && force)
        Invalidate();
      AccessibleName = TrF("Energy use, {0}", caption);
    }

    private static Slot[] BuildSlots(EnergyReport r, int range) {
      int count = SlotCounts[range];
      Slot[] result = new Slot[count];
      DateTime nowUtc = DateTime.UtcNow;
      if (range == 0) {
        DateTime hourUtc = new DateTime(nowUtc.Year, nowUtc.Month, nowUtc.Day, nowUtc.Hour, 0, 0, DateTimeKind.Utc);
        Dictionary<DateTime, EnergyPeriod> byHour = new Dictionary<DateTime, EnergyPeriod>();
        foreach (EnergyPeriod p in r.Hours) {
          DateTime u = p.StartUtc.Kind == DateTimeKind.Local ? p.StartUtc.ToUniversalTime() : p.StartUtc;
          byHour[new DateTime(u.Year, u.Month, u.Day, u.Hour, 0, 0, DateTimeKind.Utc)] = p;
        }
        for (int i = 0; i < count; i++) {
          DateTime start = hourUtc.AddHours(i - (count - 1));
          byHour.TryGetValue(start, out EnergyPeriod? period);
          result[i] = new Slot {
            StartUtc = start, Start = start.ToLocalTime(), Period = period, Groups = Groups(period),
            Price = EnergyText.PriceInAxisUnit(HourPrice(r.Prices, start), r.CurrencyCode)
          };
        }
      } else if (range == 1) {
        DateTime today = DateTime.Now.Date;
        Dictionary<DateTime, EnergyPeriod> byDay = new Dictionary<DateTime, EnergyPeriod>();
        foreach (EnergyPeriod p in r.Days)
          byDay[Local(p.StartUtc).AddHours(1).Date] = p;
        for (int i = 0; i < count; i++) {
          DateTime day = today.AddDays(i - (count - 1));
          byDay.TryGetValue(day, out EnergyPeriod? period);
          result[i] = new Slot {
            Start = day, StartUtc = day.ToUniversalTime(), Period = period, Groups = Groups(period), Price = double.NaN
          };
        }
      } else {
        DateTime month = new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1);
        Dictionary<DateTime, EnergyPeriod> byMonth = new Dictionary<DateTime, EnergyPeriod>();
        foreach (EnergyPeriod p in r.Months) {
          DateTime local = Local(p.StartUtc).AddHours(1);
          byMonth[new DateTime(local.Year, local.Month, 1)] = p;
        }
        for (int i = 0; i < count; i++) {
          DateTime m = month.AddMonths(i - (count - 1));
          byMonth.TryGetValue(m, out EnergyPeriod? period);
          result[i] = new Slot {
            Start = m, StartUtc = m.ToUniversalTime(), Period = period, Groups = Groups(period), Price = double.NaN
          };
        }
      }
      return result;
    }

    private static DateTime Local(DateTime utc) {
      return utc.Kind == DateTimeKind.Local ? utc : DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
    }

    private static double[] Groups(EnergyPeriod? period) {
      double[] groups = new double[EnergyText.Groups.Length];
      if (period != null)
        EnergyText.ByGroup(period, groups);
      return groups;
    }

    /// <summary>The time-weighted price of an hour (four quarter hours or one hour), or NaN.</summary>
    private static double HourPrice(IReadOnlyList<PricePoint> prices, DateTime hourUtc) {
      double sum = 0, minutes = 0;
      DateTime end = hourUtc.AddHours(1);
      foreach (PricePoint p in prices) {
        DateTime start = p.StartUtc.Kind == DateTimeKind.Local ? p.StartUtc.ToUniversalTime() : p.StartUtc;
        DateTime stop = start + p.Length;
        DateTime from = start > hourUtc ? start : hourUtc, to = stop < end ? stop : end;
        if (to <= from)
          continue;
        double m = (to - from).TotalMinutes;
        sum += p.PricePerKWh * m;
        minutes += m;
      }
      return minutes >= 30 ? sum / minutes : double.NaN;
    }

    // ---- layout ---------------------------------------------------------------------

    protected override int Arrange(int width) {
      int pad = S(Theme.ModulePadding);
      int inner = Math.Max(S(200), width - 2 * pad);
      Size pickerSize = picker.GetPreferredSize(Size.Empty);
      int headHeight = Math.Max(HeadHeight, pickerSize.Height);
      headBounds = new Rectangle(pad, pad, inner, headHeight);
      Rectangle pickerBounds = new Rectangle(pad + inner - pickerSize.Width, pad + (headHeight - pickerSize.Height) / 2,
        pickerSize.Width, pickerSize.Height);
      if (picker.Bounds != pickerBounds)
        picker.Bounds = pickerBounds;
      int y = pad + headHeight + S(12);
      legendBounds = new Rectangle(pad, y, inner, CaptionFont.Height);
      y += CaptionFont.Height + S(14);
      int chartHeight = !anyData ? S(110) : Math.Max(width >= S(900) ? S(230) : S(200), FillHeight - y - pad);
      plotArea = new Rectangle(pad, y, inner, chartHeight);

      int left = Math.Max(Measure(AxisLabel(axisTop), AxisFont).Width, Measure("000 Wh", AxisFont).Width) + S(10);
      int right = showPrice ? Measure(PriceLabel(priceHigh) + " ", AxisFont).Width + S(14) : S(4);
      plot = Rectangle.FromLTRB(plotArea.Left + left, plotArea.Top + S(16), plotArea.Right - right,
        plotArea.Bottom - AxisFont.Height - S(10));
      return plotArea.Bottom + pad;
    }

    /// <summary>An axis label with no more decimals than the step needs: "400 Wh", "2 kWh", "2.5 kWh".</summary>
    private string AxisLabel(double kWh) {
      CultureInfo c = CultureInfo.CurrentCulture;
      if (kWh == 0)
        return axisTop >= 1 ? "0" + EnergyText.Space + "kWh" : "0" + EnergyText.Space + "Wh";
      if (axisTop < 1)
        return (kWh * 1000).ToString(axisStep * 1000 < 1 ? "0.0" : "0", c) + EnergyText.Space + "Wh";
      string format = Math.Abs(axisStep - Math.Round(axisStep)) < 1e-9 ? "N0"
        : Math.Abs(axisStep * 10 - Math.Round(axisStep * 10)) < 1e-9 ? "0.0" : "0.00";
      return kWh.ToString(format, c) + EnergyText.Space + "kWh";
    }

    private string PriceLabel(double axisValue) {
      string unit = report != null && EnergyText.MinorUnit(report.CurrencyCode) is string minor ? " " + minor : "";
      double a = Math.Abs(axisValue);
      string number = a.ToString(priceStep < 1 ? "0.0" : "0", CultureInfo.CurrentCulture);
      return (axisValue < -1e-9 ? EnergyText.Minus : "") + number + unit;
    }

    // ---- painting -------------------------------------------------------------------

    protected override void PaintContent(Graphics g, Rectangle clip) {
      Theme t = Theme;
      DrawHead(g, Tr("Energy use"), caption, headBounds.Left, headBounds.Top, headBounds.Width - picker.Width - S(16));
      if (anyData)
        DrawLegend(g);
      if (!anyData) {
        DrawEmpty(g, plotArea, EmptyText());
        return;
      }
      DrawAxes(g);
      DrawBars(g);
      if (showPrice)
        DrawPriceLine(g);
      if (range == 0)
        DrawNow(g);
      if (hover >= 0 && hover < slots.Length)
        DrawHover(g);
    }

    private string EmptyText() {
      switch (range) {
        case 0:
          DateTime next = DateTime.Now.Date.AddHours(DateTime.Now.Hour + 1);
          return TrF("Usage appears here hour by hour. The first full hour is shown at {0}.",
            next.ToString("HH:mm", CultureInfo.InvariantCulture));
        case 1:
          return Tr("Days appear here as they are recorded.");
        default:
          return Tr("Months appear here as they are recorded.");
      }
    }

    private void DrawLegend(Graphics g) {
      Theme t = Theme;
      int x = legendBounds.Left;
      int box = S(9);
      for (int i = 0; i < EnergyText.Groups.Length; i++) {
        if (!groupsPresent[i])
          continue;
        string group = EnergyText.Groups[i];
        EnergyPaint.Fill(g, new RectangleF(x, legendBounds.Top + (CaptionFont.Height - box) / 2f, box, box),
          EnergyPaint.Group(t, group), false, t.Surface, SF(1));
        string label = Theme.Caption(EnergyText.GroupLabel(group));
        Write(g, label, CaptionFont, new Point(x + box + S(6), legendBounds.Top), t.TextTertiary);
        x += box + S(6) + Measure(label, CaptionFont).Width + S(16);
      }
      if (showPrice) {
        float y = legendBounds.Top + CaptionFont.Height / 2f;
        g.DrawLine(PaintCache.Pen(PriceColor, SF(1.5f)), x, y, x + S(14), y);
        string label = EnergyText.Caption(TrF("Exchange price, {0}", EnergyText.PriceUnit(report!.CurrencySymbol, report.CurrencyCode)));
        Write(g, label, CaptionFont, new Point(x + S(20), legendBounds.Top), t.TextTertiary);
      }
    }

    private Color PriceColor {
      get { return Theme.Blend(Theme.Surface, Theme.Text, 0.82f); }
    }

    private float SlotWidth {
      get { return plot.Width / (float)Math.Max(1, slots.Length); }
    }

    private float Y(double kWh) {
      return plot.Bottom - (float)(kWh / axisTop) * plot.Height;
    }

    private float PriceY(double price) {
      return plot.Bottom - (float)((price - priceLow) / (priceHigh - priceLow)) * plot.Height;
    }

    private void DrawAxes(Graphics g) {
      Theme t = Theme;
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.None;
      Color guide = Theme.Blend(t.Surface, t.Border, t.IsDark ? 0.9f : 0.8f);
      for (double v = 0; v <= axisTop + axisStep / 2; v += axisStep) {
        int y = (int)Math.Round(Y(v));
        g.DrawLine(PaintCache.Pen(v == 0 ? t.BorderStrong : guide, Math.Max(1f, SF(1))), plot.Left, y, plot.Right, y);
        string label = AxisLabel(v);
        Size size = Measure(label, AxisFont);
        Write(g, label, AxisFont, new Point(plot.Left - S(8) - size.Width, y - size.Height / 2), t.TextTertiary);
      }
      if (showPrice) {
        for (double v = priceLow; v <= priceHigh + priceStep / 2; v += priceStep) {
          int y = (int)Math.Round(PriceY(v));
          Write(g, PriceLabel(v), AxisFont, new Point(plot.Right + S(8), y - AxisFont.Height / 2), t.TextTertiary);
        }
      }

      // Time labels.
      float slot = SlotWidth;
      float lastRight = float.MinValue;
      for (int i = 0; i < slots.Length; i++) {
        Slot s = slots[i];
        string? label = null;
        bool strong = false;
        if (range == 0) {
          if (s.Start.Hour == 0) {
            label = Theme.Caption(EnergyText.Day(s.Start.Date, DateTime.Now.Date));
            strong = true;
          } else if (s.Start.Hour % 6 == 0) {
            label = s.Start.ToString("HH", CultureInfo.InvariantCulture);
          }
        } else if (range == 1) {
          if (s.Start.Day == 1) {
            label = Theme.Caption(s.Start.ToString(Tr("d MMM"), EnergyText.DateCulture));
            strong = true;
          } else if (s.Start.Day % 5 == 0 && s.Start.Day < 30) {
            label = s.Start.Day.ToString(CultureInfo.InvariantCulture);
          }
        } else {
          label = Theme.Caption(s.Start.ToString(s.Start.Month == 1 ? "MMM yy" : "MMM", EnergyText.DateCulture));
          strong = s.Start.Month == 1;
        }
        if (label == null)
          continue;
        float x = range == 2 ? plot.Left + (i + 0.5f) * slot : plot.Left + i * slot;
        Size size = Measure(label, AxisFont);
        float lx = range == 2 ? x - size.Width / 2f : x - (strong ? 0 : size.Width / 2f);
        if (strong && range != 2)
          g.DrawLine(PaintCache.Pen(t.BorderStrong, Math.Max(1f, SF(1))), (int)x, plot.Top - S(4), (int)x, plot.Bottom + S(4));
        else
          g.DrawLine(PaintCache.Pen(guide, Math.Max(1f, SF(1))), (int)x, plot.Bottom, (int)x, plot.Bottom + S(4));
        if (lx < lastRight + S(6) || lx + size.Width > plotArea.Right)
          continue;
        Write(g, label, AxisFont, new Point((int)lx, plot.Bottom + S(7)), strong ? t.TextSecondary : t.TextTertiary);
        lastRight = lx + size.Width;
      }
      g.SmoothingMode = mode;
    }

    private void DrawBars(Graphics g) {
      Theme t = Theme;
      float slot = SlotWidth;
      float barWidth = Math.Max(1f, slot * (range == 0 ? 0.72f : 0.66f));
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.None;
      Color[] colors = new Color[EnergyText.Groups.Length];
      for (int i = 0; i < colors.Length; i++)
        colors[i] = EnergyPaint.Group(t, EnergyText.Groups[i]);
      float gap = slot >= S(10) ? Math.Max(1f, SF(1)) : 0;
      for (int i = 0; i < slots.Length; i++) {
        Slot s = slots[i];
        if (s.Period == null)
          continue;
        float x = plot.Left + i * slot + (slot - barWidth) / 2;
        float bottom = plot.Bottom;
        bool dim = hover >= 0 && hover < slots.Length && hover != i;
        for (int k = 0; k < s.Groups.Length; k++) {
          double v = s.Groups[k];
          if (v <= 0)
            continue;
          float top = Y(SumTo(s.Groups, k + 1));
          float height = bottom - top;
          if (height < 0.5f)
            continue;
          Color color = dim ? Theme.Blend(t.Surface, colors[k], 0.45f) : colors[k];
          g.FillRectangle(PaintCache.Brush(color), x, top + gap, barWidth, Math.Max(0.5f, height - gap));
          bottom = top;
        }
      }
      g.SmoothingMode = mode;
    }

    private static double SumTo(double[] values, int count) {
      double sum = 0;
      for (int i = 0; i < count; i++)
        sum += values[i];
      return sum;
    }

    private void DrawPriceLine(Graphics g) {
      float slot = SlotWidth;
      Pen pen = PaintCache.Pen(PriceColor, SF(1.5f));
      PointF? previous = null;
      for (int i = 0; i < slots.Length; i++) {
        double price = slots[i].Price;
        if (double.IsNaN(price)) {
          previous = null;
          continue;
        }
        float y = PriceY(price);
        float x0 = plot.Left + i * slot, x1 = x0 + slot;
        if (previous is PointF p)
          g.DrawLine(pen, p.X, p.Y, x0, y);
        g.DrawLine(pen, x0, y, x1, y);
        previous = new PointF(x1, y);
      }
    }

    private void DrawNow(Graphics g) {
      Theme t = Theme;
      DateTime now = DateTime.UtcNow;
      if (slots.Length == 0)
        return;
      double hours = (now - slots[0].StartUtc).TotalHours;
      float x = plot.Left + (float)(hours / slots.Length) * plot.Width;
      if (x < plot.Left || x > plot.Right)
        return;
      DashedLine(g, t.TextSecondary, x, plot.Top - S(10), x, plot.Bottom);
      string label = Tr("NOW");
      Size size = Measure(label, AxisFont);
      Write(g, label, AxisFont, new Point((int)x - size.Width - S(4), plot.Top - S(14)), t.TextSecondary);
    }

    private void DrawHover(Graphics g) {
      Theme t = Theme;
      Slot s = slots[hover];
      float slot = SlotWidth;
      float x = plot.Left + hover * slot;
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.None;
      g.DrawLine(PaintCache.Pen(t.BorderStrong, Math.Max(1f, SF(1))), x + slot / 2, plot.Top, x + slot / 2, plot.Bottom);
      g.SmoothingMode = mode;

      List<TipLine> lines = new List<TipLine>();
      string when = range == 0
        ? EnergyText.Day(s.Start.Date, DateTime.Now.Date) + "  " + EnergyText.Span(s.StartUtc, TimeSpan.FromHours(1))
        : range == 1 ? s.Start.ToString("ddd d MMM yyyy", EnergyText.DateCulture)
        : s.Start.ToString("MMMM yyyy", EnergyText.DateCulture);
      lines.Add(new TipLine(when, bold: true));
      EnergyReport r = report!;
      if (s.Period == null || s.Period.CoveredHours <= 0) {
        lines.Add(new TipLine(Tr("Not recorded: the PC was off or the app was not running.")));
      } else {
        EnergyPeriod p = s.Period;
        lines.Add(new TipLine(EnergyText.Energy(p.KWh) + (p.Cost is double cost
          ? "  ·  " + EnergyText.Money(cost, r.CurrencySymbol, r.CurrencyCode) : "")));
        string on = range == 0
          ? TrF("{0} min recorded", Math.Round(p.CoveredHours * 60).ToString("0", CultureInfo.CurrentCulture))
          : TrF("{0} h recorded", p.CoveredHours.ToString(p.CoveredHours < 10 ? "0.0" : "0", CultureInfo.CurrentCulture));
        lines.Add(new TipLine(TrF("average {0}  ·  peak {1}", EnergyText.Watts(p.AverageWatts), EnergyText.Watts(p.PeakWatts))));
        lines.Add(new TipLine(on));
        for (int k = 0; k < s.Groups.Length; k++)
          if (s.Groups[k] > 0)
            lines.Add(new TipLine(EnergyText.GroupLabel(EnergyText.Groups[k]) + "  " + EnergyText.Energy(s.Groups[k]),
              EnergyPaint.Group(t, EnergyText.Groups[k])));
      }
      if (!double.IsNaN(s.Price))
        lines.Add(new TipLine(TrF("Exchange price {0}", EnergyText.Price(
          EnergyText.MinorUnit(r.CurrencyCode) != null ? s.Price / 100 : s.Price, r.CurrencySymbol, r.CurrencyCode))));
      DrawTip(g, lines, (int)(x + slot / 2), plot.Top, plotArea);
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      if (!anyData || !plot.Contains(e.Location)) {
        SetHover(-1);
        return;
      }
      SetHover(Math.Max(0, Math.Min(slots.Length - 1, (int)((e.X - plot.Left) / SlotWidth))));
    }
  }

  /// <summary>
  /// Today's and tomorrow's price, one column per hour or quarter hour:
  /// the cheapest three hours in the signal colour, the dearest tenth warm,
  /// the past dimmed, "now" marked. Under it the best time for a long job
  /// and the day's range, in sentences. A missing price is said calmly.
  /// </summary>
  internal sealed class EnergyPriceCard : EnergyChartModule {

    private EnergyReport? report;
    private readonly List<PricePoint> prices = new List<PricePoint>();
    private readonly List<(string Text, Color Lamp)> sentences = new List<(string, Color)>();
    private DateTime dayStart;    // local midnight today
    private bool tomorrowKnown;
    private double low, high = 1, step = 1;
    private double expensiveFrom = double.MaxValue;
    private bool twoLevels;
    private double cheapLevel = double.MinValue;
    private string caption = "";
    private MoneyParts nowPrice;
    private bool hasNow;
    private Rectangle headBounds, nowBounds, plotArea, plot, textBounds;

    public void Bind(EnergyReport value) {
      report = value;
      prices.Clear();
      foreach (PricePoint p in value.Prices)
        prices.Add(p);
      prices.Sort((a, b) => a.StartUtc.CompareTo(b.StartUtc));
      dayStart = DateTime.Now.Date;
      DateTime tomorrowUtc = dayStart.AddDays(1).ToUniversalTime();
      tomorrowKnown = prices.Exists(p => p.StartUtc >= tomorrowUtc);

      double min = 0, max = 0.01;
      List<double> values = new List<double>(prices.Count);
      foreach (PricePoint p in prices) {
        double v = EnergyText.PriceInAxisUnit(p.PricePerKWh, value.CurrencyCode);
        min = Math.Min(min, v);
        max = Math.Max(max, v);
        values.Add(v);
      }
      (double top, double s) = EnergyText.Axis(max - min, 4);
      step = s;
      low = min < 0 ? Math.Floor(min / s) * s : 0;
      high = low + Math.Ceiling((max - low) / s - 1e-9) * s;
      if (high <= low)
        high = low + s;
      _ = top;
      values.Sort();
      expensiveFrom = values.Count >= 8 ? values[(int)(values.Count * 0.9)] : double.MaxValue;

      string symbol = value.CurrencySymbol, code = value.CurrencyCode;
      PricePoint? now = EnergyText.PriceAt(prices, DateTime.UtcNow);
      hasNow = now != null || value.Now?.PricePerKWh != null;
      if (hasNow)
        nowPrice = EnergyText.PriceParts(now?.PricePerKWh ?? value.Now!.PricePerKWh!.Value, symbol, code);

      if (value.PriceMode == PriceMode.Spot) {
        string area = value.SpotArea ?? "";
        foreach ((string Code, string Name) a in EnergyService.SpotAreas)
          if (a.Code == value.SpotArea)
            area = a.Name;
        caption = Tr("Exchange price") + (area.Length > 0 ? "  ·  " + area : "") + "  ·  " + Tr("with extras and VAT") +
          (value.PricesUpdatedUtc is DateTime updated ? "  ·  " + TrF("updated {0}", EnergyText.Time(updated)) : "");
      } else if (value.PriceMode == PriceMode.DayNight) {
        caption = Tr("Day and night tariff");
      } else {
        caption = Tr("Fixed price");
      }

      sentences.Clear();
      twoLevels = value.PriceMode == PriceMode.DayNight;
      if (twoLevels)
        AddTariffSentences(value, symbol, code);
      else if (value.CheapestToday != null)
        sentences.Add((EnergyText.CheapWindow(value.CheapestToday, Tr("still ahead today"), symbol, code) +
          " " + Tr("A good time for a long render, a game download or a backup."), Theme.Signal));
      if (!twoLevels && value.CheapestTomorrow != null)
        sentences.Add((EnergyText.CheapWindow(value.CheapestTomorrow, Tr("tomorrow"), symbol, code), Theme.Signal));
      string? range = twoLevels ? null : TodayRange(symbol, code);
      if (range != null)
        sentences.Add((range, Theme.TextTertiary));
      if (value.PriceMode == PriceMode.Spot && !tomorrowKnown && prices.Count > 0)
        sentences.Add((Tr("Tomorrow's prices are published in the early afternoon and appear here then."), Theme.TextTertiary));
      if (!string.IsNullOrEmpty(value.PriceProblem))
        sentences.Add((Tr(value.PriceProblem!) + (prices.Count > 0 ? " " + Tr("The prices shown are the last ones received.") : ""),
          Theme.Warm));

      StringBuilder b = new StringBuilder(1024);
      b.Append(caption).Append('|').Append(nowPrice.ToString()).Append('|').Append(tomorrowKnown).Append('|')
        .Append(dayStart.Ticks).Append('|').Append(DateTime.Now.Hour).Append(DateTime.Now.Minute / 15);
      foreach ((string text, Color _) in sentences)
        b.Append('|').Append(text);
      foreach (PricePoint p in prices)
        b.Append('|').Append(p.StartUtc.Ticks).Append(':').Append(Math.Round(p.PricePerKWh, 5));
      Changed(b.ToString());
      AccessibleName = hasNow ? TrF("Electricity price, now {0}", nowPrice.ToString()) : Tr("Electricity price");
    }

    /// <summary>
    /// A day and night tariff in words: both prices, and when the next cheap
    /// stretch starts and ends ("Cheap now, until tomorrow 07:00").
    /// </summary>
    private void AddTariffSentences(EnergyReport value, string symbol, string code) {
      if (prices.Count == 0)
        return;
      double low = double.MaxValue, high = double.MinValue;
      foreach (PricePoint p in prices) {
        low = Math.Min(low, p.PricePerKWh);
        high = Math.Max(high, p.PricePerKWh);
      }
      cheapLevel = low + 1e-6;
      if (high - low < 1e-6) {
        sentences.Add((TrF("The same price all day: {0}.", EnergyText.Price(low, symbol, code)), Theme.TextTertiary));
        return;
      }
      sentences.Add((TrF("Night price {0}, day price {1}.", EnergyText.Price(low, symbol, code),
        EnergyText.Price(high, symbol, code)), Theme.TextTertiary));
      DateTime nowUtc = DateTime.UtcNow;
      int start = prices.FindIndex(p => p.StartUtc + p.Length > nowUtc && p.PricePerKWh <= cheapLevel);
      if (start < 0)
        return;
      int end = start;
      while (end + 1 < prices.Count && prices[end + 1].PricePerKWh <= cheapLevel &&
        prices[end + 1].StartUtc <= prices[end].StartUtc + prices[end].Length)
        end++;
      DateTime fromUtc = prices[start].StartUtc, toUtc = prices[end].StartUtc + prices[end].Length;
      DateTime today = DateTime.Now.Date;
      string At(DateTime utc) {
        DateTime local = utc.ToLocalTime();
        return EnergyText.Day(local.Date, today).ToLowerInvariant() + " " + EnergyText.Time(utc);
      }
      bool open = end == prices.Count - 1;
      sentences.Add((fromUtc <= nowUtc
        ? (open ? TrF("Cheap now, until at least {0}.", At(toUtc)) : TrF("Cheap now, until {0}.", At(toUtc))) +
          " " + Tr("A good time for a long render, a game download or a backup.")
        : open ? TrF("The next cheap stretch starts {0} and lasts until at least {1}.", At(fromUtc), At(toUtc))
        : TrF("The next cheap stretch starts {0} and lasts until {1}.", At(fromUtc), At(toUtc)), Theme.Signal));
    }

    /// <summary>"Today from 2.1 c/kWh at 03:00 to 24.5 c/kWh at 18:00, average 9.8 c/kWh."</summary>
    private string? TodayRange(string symbol, string code) {
      DateTime fromUtc = dayStart.ToUniversalTime(), toUtc = dayStart.AddDays(1).ToUniversalTime();
      PricePoint? cheapest = null, dearest = null;
      double sum = 0, minutes = 0;
      foreach (PricePoint p in prices) {
        if (p.StartUtc < fromUtc || p.StartUtc >= toUtc)
          continue;
        if (cheapest == null || p.PricePerKWh < cheapest.PricePerKWh)
          cheapest = p;
        if (dearest == null || p.PricePerKWh > dearest.PricePerKWh)
          dearest = p;
        sum += p.PricePerKWh * p.Length.TotalMinutes;
        minutes += p.Length.TotalMinutes;
      }
      if (cheapest == null || dearest == null || minutes <= 0)
        return null;
      return TrF("Today from {0} at {1} to {2} at {3}, average {4}.", EnergyText.Price(cheapest.PricePerKWh, symbol, code),
        EnergyText.Time(cheapest.StartUtc), EnergyText.Price(dearest.PricePerKWh, symbol, code),
        EnergyText.Time(dearest.StartUtc), EnergyText.Price(sum / minutes, symbol, code));
    }

    // ---- layout ---------------------------------------------------------------------

    protected override int Arrange(int width) {
      int pad = S(Theme.ModulePadding);
      int inner = Math.Max(S(200), width - 2 * pad);
      int nowWidth = hasNow ? FigureWidth(nowPrice, TileFont, TileUnitFont) : 0;
      int headHeight = Math.Max(HeadHeight, hasNow ? CaptionFont.Height + S(2) + TileFont.Height - S(6) : 0);
      headBounds = new Rectangle(pad, pad, inner - nowWidth - S(16), HeadHeight);
      nowBounds = hasNow ? new Rectangle(pad + inner - nowWidth, pad - S(2), nowWidth, headHeight) : Rectangle.Empty;
      int y = pad + headHeight + S(16);
      int chartHeight = prices.Count == 0 ? S(96) : S(170);
      if (FillHeight > 0 && prices.Count > 0) {
        // Beside a taller chart: the price chart takes the spare height.
        int text = 0;
        foreach ((string sentence, Color _) in sentences)
          text += WrapHeight(sentence, BodyFont, inner - S(18)) + S(8);
        chartHeight = Math.Max(chartHeight, FillHeight - y - pad - S(14) - Math.Max(0, text - S(8)));
      }
      plotArea = new Rectangle(pad, y, inner, chartHeight);
      int left = Measure(AxisLabel(high) + "  ", AxisFont).Width + S(4);
      plot = Rectangle.FromLTRB(plotArea.Left + left, plotArea.Top + S(18), plotArea.Right - S(2),
        plotArea.Bottom - AxisFont.Height - S(10));
      y = plotArea.Bottom + S(14);
      int textHeight = 0;
      int textWidth = inner - S(18);
      foreach ((string text, Color _) in sentences)
        textHeight += WrapHeight(text, BodyFont, textWidth) + S(8);
      textBounds = new Rectangle(pad, y, inner, Math.Max(0, textHeight - S(8)));
      y += Math.Max(0, textHeight - S(8));
      return y + pad;
    }

    private string AxisLabel(double value) {
      string unit = report != null && EnergyText.MinorUnit(report.CurrencyCode) is string minor ? " " + minor : "";
      double a = Math.Abs(value);
      return (value < -1e-9 ? EnergyText.Minus : "") + a.ToString(step < 1 ? "0.0" : "0", CultureInfo.CurrentCulture) + unit;
    }

    // ---- painting -------------------------------------------------------------------

    protected override void PaintContent(Graphics g, Rectangle clip) {
      Theme t = Theme;
      DrawHead(g, Tr("Electricity price"), caption, headBounds.Left, headBounds.Top, headBounds.Width);
      if (hasNow) {
        string nowLabel = Tr("NOW");
        int captionWidth = Measure(nowLabel, CaptionFont).Width;
        Write(g, nowLabel, CaptionFont, new Point(nowBounds.Right - captionWidth, nowBounds.Top + S(2)), t.TextTertiary);
        DrawFigure(g, nowPrice, TileFont, TileUnitFont, nowBounds.Left, nowBounds.Top + CaptionFont.Height, t.Text);
      }
      if (prices.Count == 0) {
        DrawEmpty(g, plotArea, report?.PriceMode == PriceMode.Spot
          ? Tr("Waiting for today's prices from the price service.")
          : Tr("No hourly prices to show."));
      } else {
        DrawChart(g);
      }
      DrawSentences(g);
    }

    private DateTime StartUtc {
      get { return dayStart.ToUniversalTime(); }
    }

    private float X(DateTime utc) {
      double hours = (utc - StartUtc).TotalHours;
      double span = (dayStart.AddDays(2).ToUniversalTime() - StartUtc).TotalHours;
      return plot.Left + (float)(hours / span) * plot.Width;
    }

    private float Y(double value) {
      return plot.Bottom - (float)((value - low) / (high - low)) * plot.Height;
    }

    private bool InWindow(CheapWindow? window, PricePoint p) {
      return window != null && p.StartUtc >= window.StartUtc && p.StartUtc < window.StartUtc + window.Length;
    }

    private void DrawChart(Graphics g) {
      Theme t = Theme;
      EnergyReport r = report!;
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.None;
      Color guide = Theme.Blend(t.Surface, t.Border, t.IsDark ? 0.9f : 0.8f);
      for (double v = low; v <= high + step / 2; v += step) {
        int y = (int)Math.Round(Y(v));
        g.DrawLine(PaintCache.Pen(Math.Abs(v) < 1e-9 ? t.BorderStrong : guide, Math.Max(1f, SF(1))), plot.Left, y, plot.Right, y);
        string label = AxisLabel(v);
        Size size = Measure(label, AxisFont);
        Write(g, label, AxisFont, new Point(plot.Left - S(8) - size.Width, y - size.Height / 2), t.TextTertiary);
      }

      // Days: the midnight between them, their names, and the hours.
      float mid = X(dayStart.AddDays(1).ToUniversalTime());
      g.DrawLine(PaintCache.Pen(t.BorderStrong, Math.Max(1f, SF(1))), (int)mid, plot.Top - S(14), (int)mid, plot.Bottom + S(4));
      Write(g, Tr("TODAY"), CaptionFont, new Point(plot.Left, plot.Top - S(16)), t.TextSecondary);
      Write(g, Tr("TOMORROW"), CaptionFont, new Point((int)mid + S(6), plot.Top - S(16)), t.TextSecondary);
      for (int h = 0; h < 48; h += 6) {
        if (h == 0 || h == 24)
          continue;
        DateTime local = dayStart.AddHours(h);
        float x = X(local.ToUniversalTime());
        string label = local.ToString("HH", CultureInfo.InvariantCulture);
        Size size = Measure(label, AxisFont);
        g.DrawLine(PaintCache.Pen(guide, Math.Max(1f, SF(1))), (int)x, plot.Bottom, (int)x, plot.Bottom + S(4));
        Write(g, label, AxisFont, new Point((int)(x - size.Width / 2f), plot.Bottom + S(7)), t.TextTertiary);
      }
      Write(g, "00", AxisFont, new Point(plot.Left, plot.Bottom + S(7)), t.TextTertiary);

      if (!tomorrowKnown) {
        RectangleF empty = RectangleF.FromLTRB(mid + S(1), plot.Top, plot.Right, plot.Bottom);
        g.FillRectangle(PaintCache.Brush(Theme.Blend(t.Surface, t.SurfaceSunken, 0.45f)), empty);
        TextRenderer.DrawText(g, Tr("Not published yet"), SmallFont, Rectangle.Round(empty), t.TextTertiary,
          Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
      }

      // The columns.
      DateTime nowUtc = DateTime.UtcNow;
      float zero = Y(0);
      Color neutral = Theme.Blend(t.Surface, t.TextTertiary, t.IsDark ? 0.55f : 0.45f);
      for (int i = 0; i < prices.Count; i++) {
        PricePoint p = prices[i];
        float x0 = X(p.StartUtc), x1 = X(p.StartUtc + p.Length);
        if (x1 <= plot.Left || x0 >= plot.Right)
          continue;
        double v = EnergyText.PriceInAxisUnit(p.PricePerKWh, r.CurrencyCode);
        // An exchange price marks the cheapest three hours and the dearest
        // tenth (warm, but toned down so it does not shout); a two-price
        // tariff marks its cheap periods.
        bool cheap = twoLevels ? p.PricePerKWh <= cheapLevel
          : InWindow(r.CheapestToday, p) || InWindow(r.CheapestTomorrow, p);
        Color color = cheap ? (twoLevels ? Theme.Blend(t.Surface, t.Signal, 0.72f) : t.Signal)
          : !twoLevels && v >= expensiveFrom ? Theme.Blend(t.Surface, t.Warm, 0.72f) : neutral;
        bool past = p.StartUtc + p.Length <= nowUtc;
        if (past)
          color = Theme.Blend(t.Surface, color, 0.40f);
        if (hover == i)
          color = Theme.Blend(color, t.Text, 0.25f);
        // A two-price tariff reads as steps, an exchange price as columns.
        float gap = !twoLevels && x1 - x0 >= S(6) ? Math.Max(1f, SF(1)) : 0;
        float y = Y(v);
        float top = Math.Min(y, zero), bottom = Math.Max(y, zero);
        g.FillRectangle(PaintCache.Brush(color), x0, top, Math.Max(0.75f, x1 - x0 - gap), Math.Max(1f, bottom - top));
      }
      g.SmoothingMode = mode;

      // Now.
      float nx = X(nowUtc);
      if (nx >= plot.Left && nx <= plot.Right) {
        g.DrawLine(PaintCache.Pen(t.Text, Math.Max(1f, SF(1.25f))), nx, plot.Top - S(2), nx, plot.Bottom);
        PricePoint? now = EnergyText.PriceAt(prices, nowUtc);
        if (now != null) {
          float y = Y(EnergyText.PriceInAxisUnit(now.PricePerKWh, r.CurrencyCode));
          float dot = SF(3.5f), ring = dot + SF(1.5f);
          g.FillEllipse(PaintCache.Brush(t.Surface), nx - ring, y - ring, ring * 2, ring * 2);
          g.FillEllipse(PaintCache.Brush(t.Text), nx - dot, y - dot, dot * 2, dot * 2);
        }
      }

      if (hover >= 0 && hover < prices.Count) {
        PricePoint p = prices[hover];
        List<TipLine> lines = new List<TipLine> {
          new TipLine(EnergyText.Day(p.StartUtc.ToLocalTime().Date, DateTime.Now.Date) + "  " +
            EnergyText.Span(p.StartUtc, p.Length), bold: true),
          new TipLine(EnergyText.Price(p.PricePerKWh, r.CurrencySymbol, r.CurrencyCode))
        };
        if (twoLevels)
          lines.Add(p.PricePerKWh <= cheapLevel ? new TipLine(Tr("Night price"), t.Signal) : new TipLine(Tr("Day price")));
        else if (InWindow(r.CheapestToday, p) || InWindow(r.CheapestTomorrow, p))
          lines.Add(new TipLine(Tr("Part of the cheapest three hours"), t.Signal));
        else if (EnergyText.PriceInAxisUnit(p.PricePerKWh, r.CurrencyCode) >= expensiveFrom)
          lines.Add(new TipLine(Tr("Among the dearest tenth"), Theme.Blend(t.Surface, t.Warm, 0.72f)));
        DrawTip(g, lines, (int)X(p.StartUtc + TimeSpan.FromTicks(p.Length.Ticks / 2)), plot.Top, plotArea);
      }
    }

    private void DrawSentences(Graphics g) {
      int y = textBounds.Top;
      int width = textBounds.Width - S(18);
      foreach ((string text, Color lamp) in sentences) {
        int height = WrapHeight(text, BodyFont, width);
        Lamp(g, textBounds.Left, y, BodyFont, lamp);
        Wrap(g, text, BodyFont, new Rectangle(textBounds.Left + S(18), y, width, height), Theme.TextSecondary);
        y += height + S(8);
      }
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      if (prices.Count == 0 || !plot.Contains(e.Location)) {
        SetHover(-1);
        return;
      }
      int found = -1;
      for (int i = 0; i < prices.Count; i++) {
        float x0 = X(prices[i].StartUtc), x1 = X(prices[i].StartUtc + prices[i].Length);
        if (e.X >= x0 && e.X < x1) {
          found = i;
          break;
        }
      }
      SetHover(found);
    }
  }
}
