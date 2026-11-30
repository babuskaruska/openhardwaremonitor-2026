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
using OpenHardwareMonitor.Hardware.Energy;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The top of the Energy page: what the PC draws from the wall now, in
  /// rolling digits, with the last five minutes beside it; what that costs
  /// an hour; the parts as one stacked bar (estimates hatched) with a
  /// legend; and four tiles: now, today, this month and all time.
  ///
  /// The live figure updates every sensor reading but only its own digits
  /// repaint; the bar, the legend and the tiles repaint when their text
  /// changes.
  /// </summary>
  internal sealed class EnergyHeroCard : EnergyModule {

    private const int TrendLength = 300;

    private readonly Odometer odometer;
    private Font heroFont = null!, heroUnitFont = null!;
    private EnergyReport? report;
    private double liveWatts = double.NaN;
    private readonly float[] trend = new float[TrendLength];
    private int trendCount;
    private string detail = "";
    private string trendCaption = "";
    private List<BreakdownSegment> segments = new List<BreakdownSegment>();
    private readonly Tile[] tiles = new Tile[4];
    private string? liveSignature, tileSignature, barSignature;

    // Layout.
    private bool twoColumns;
    private int legendColumns;
    private Rectangle captionBounds, figureBounds, trendBounds, detailBounds, barBounds, legendBounds,
      noteBounds, tilesBounds;
    private int tileRowHeight;
    private bool anyEstimated;

    private struct Tile {
      public string Caption;
      public MoneyParts Figure;
      public string Detail;
    }

    public EnergyHeroCard() {
      odometer = new Odometer(this) { InvalidateRegion = () => Rectangle.Inflate(figureBounds, S(4), S(4)) };
      for (int i = 0; i < tiles.Length; i++)
        tiles[i] = new Tile { Caption = "", Figure = new MoneyParts("", EnergyText.Dash, ""), Detail = "" };
    }

    protected override void CreateFonts(int dpi) {
      heroFont = Theme.CreateFont(Theme.DisplayFamily, 44f, FontStyle.Regular, dpi);
      heroUnitFont = Theme.CreateFont(Theme.FigureLightFamily, 19f, FontStyle.Regular, dpi);
    }

    protected override void DisposeFonts() {
      heroFont?.Dispose();
      heroUnitFont?.Dispose();
      base.DisposeFonts();
    }

    private bool HasPrice {
      get { return report != null && report.PriceMode != PriceMode.None && report.Now?.PricePerKWh != null; }
    }

    private string Symbol {
      get { return report?.CurrencySymbol ?? "€"; }
    }

    private string Code {
      get { return report?.CurrencyCode ?? "EUR"; }
    }

    // ---- data ----------------------------------------------------------------------

    /// <summary>The latest report: parts, tiles, price.</summary>
    public void Bind(EnergyReport value) {
      report = value;
      if (double.IsNaN(liveWatts) && value.Now != null)
        SetFigure(value.Now.WallWatts);

      segments = EnergyText.Breakdown(value.Now?.Parts);
      anyEstimated = segments.Exists(s => s.Estimated);
      BuildTiles(value);
      UpdateDetail();

      StringBuilder b = new StringBuilder(128);
      foreach (BreakdownSegment s in segments)
        b.Append(s.Label).Append(':').Append(Math.Round(s.Watts)).Append(s.Estimated ? "e" : "").Append('|');
      string bar = b.ToString();

      b.Clear();
      foreach (Tile t in tiles)
        b.Append(t.Caption).Append(t.Figure.ToString()).Append(t.Detail).Append('|');
      string tileText = b.ToString();

      // The layout depends on the number of legend rows and whether there is a price.
      string layout = segments.Count + "|" + anyEstimated + "|" + HasPrice + "|" + (value.Now != null);
      if (!Changed(layout)) {
        if (bar != barSignature)
          Invalidate(Rectangle.Union(Rectangle.Union(barBounds, legendBounds), noteBounds));
        if (tileText != tileSignature)
          Invalidate(tilesBounds);
      }
      barSignature = bar;
      tileSignature = tileText;
      AccessibleName = TrF("From the wall now: {0}", double.IsNaN(liveWatts) ? Tr("no reading") : EnergyText.Watts(liveWatts));
    }

    /// <summary>The smoothed live reading and the last five minutes, every sensor update.</summary>
    public void SetLive(double watts, float[] ring, int count, int next) {
      if (!double.IsNaN(watts))
        SetFigure(watts);
      // Copy the ring oldest first; no allocation.
      int n = Math.Min(Math.Min(count, ring.Length), TrendLength);
      for (int i = 0; i < n; i++) {
        int index = (next - n + i + ring.Length) % ring.Length;
        trend[i] = ring[index];
      }
      trendCount = n;
      UpdateDetail();
      string caption = TrendCaption();
      string live = detail + caption;
      if (live != liveSignature) {
        liveSignature = live;
        trendCaption = caption;
        Invalidate(detailBounds);
      }
      Invalidate(Rectangle.Inflate(trendBounds, S(6), S(6)));
      // The "now" tile follows the live reading.
      if (HasPrice) {
        string before = tiles[0].Figure.ToString();
        tiles[0].Figure = EnergyText.MoneyParts(LiveCostPerHour(), Symbol, Code);
        if (tiles[0].Figure.ToString() != before)
          Invalidate(tilesBounds);
      }
    }

    private void SetFigure(double watts) {
      liveWatts = watts;
      odometer.Set(EnergyText.WattsNumber(watts), (float)watts);
    }

    private double LiveCostPerHour() {
      double price = report?.Now?.PricePerKWh ?? double.NaN;
      return double.IsNaN(liveWatts) ? report?.Now?.CostPerHour ?? double.NaN : liveWatts / 1000 * price;
    }

    private string TrendCaption() {
      if (trendCount < 2)
        return "";
      float min = float.MaxValue, max = float.MinValue;
      for (int i = 0; i < trendCount; i++) {
        if (float.IsNaN(trend[i]))
          continue;
        min = Math.Min(min, trend[i]);
        max = Math.Max(max, trend[i]);
      }
      if (min > max)
        return "";
      string span = trendCount >= TrendLength - 5 ? Tr("Last 5 min") : Tr("Since start");
      return span + "  ·  " + EnergyText.WattsNumber(min) + EnergyText.Dash + EnergyText.Watts(max);
    }

    private void UpdateDetail() {
      if (report == null || (report.Now == null && double.IsNaN(liveWatts))) {
        detail = Tr("Waiting for the first power reading.");
        return;
      }
      if (HasPrice) {
        detail = TrF("≈ {0} an hour at {1}", EnergyText.Money(LiveCostPerHour(), Symbol, Code),
          EnergyText.Price(report.Now!.PricePerKWh!.Value, Symbol, Code));
      } else {
        detail = report.Now != null ? SourceSentence(report.Now.Source) : "";
      }
    }

    private static string SourceSentence(PowerSource source) {
      switch (source) {
        case PowerSource.MeasuredPsu: return Tr("Measured by the power supply.");
        case PowerSource.Calibrated: return Tr("Estimated from the sensors, scaled to your wall meter.");
        default: return Tr("Estimated from the sensors and the power supply's efficiency.");
      }
    }

    private void BuildTiles(EnergyReport r) {
      string symbol = r.CurrencySymbol, code = r.CurrencyCode;
      CultureInfo c = CultureInfo.CurrentCulture;
      MoneyParts Energy(double kWh) {
        (string number, string unit) = EnergyText.EnergyParts(kWh);
        return new MoneyParts("", number, unit);
      }
      MoneyParts None() {
        return new MoneyParts("", EnergyText.Dash, "");
      }
      string Hours(double hours) {
        return hours * 60 < 0.5 ? Tr("under a minute on")
          : hours < 1 ? TrF("{0} min on", Math.Round(hours * 60).ToString("0", c))
          : TrF("{0} h on", hours.ToString(hours < 10 ? "0.0" : "0", c));
      }

      if (HasPrice) {
        tiles[0] = new Tile {
          Caption = Tr("Now"),
          Figure = EnergyText.MoneyParts(LiveCostPerHour(), symbol, code),
          Detail = TrF("an hour at {0}", EnergyText.Price(r.Now!.PricePerKWh!.Value, symbol, code))
        };
        tiles[1] = r.Today != null
          ? new Tile {
            Caption = Tr("Today"),
            Figure = r.Today.Cost is double todayCost ? EnergyText.MoneyParts(todayCost, symbol, code) : None(),
            Detail = EnergyText.Energy(r.Today.KWh) + "  ·  " + Hours(r.Today.CoveredHours)
          }
          : new Tile { Caption = Tr("Today"), Figure = None(), Detail = Tr("nothing recorded yet") };
        tiles[2] = r.ThisMonth != null
          ? new Tile {
            Caption = Tr("This month"),
            Figure = r.ThisMonth.Cost is double monthCost ? EnergyText.MoneyParts(monthCost, symbol, code) : None(),
            Detail = EnergyText.Energy(r.ThisMonth.KWh) + (r.MonthProjectionCost is double projection
              ? "  ·  " + TrF("on pace for {0}", EnergyText.Money(projection, symbol, code)) : "")
          }
          : new Tile { Caption = Tr("This month"), Figure = None(), Detail = Tr("nothing recorded yet") };
        tiles[3] = r.AllTime != null
          ? new Tile {
            Caption = Tr("All time"),
            Figure = r.AllTime.Cost is double allCost ? EnergyText.MoneyParts(allCost, symbol, code) : None(),
            Detail = EnergyText.Energy(r.AllTime.KWh) + Since(r)
          }
          : new Tile { Caption = Tr("All time"), Figure = None(), Detail = Tr("nothing recorded yet") };
      } else {
        tiles[0] = r.Today != null
          ? new Tile {
            Caption = Tr("Today"),
            Figure = Energy(r.Today.KWh),
            Detail = Hours(r.Today.CoveredHours) + (r.Today.CoveredHours > 0.05
              ? "  ·  " + TrF("average {0}", EnergyText.Watts(r.Today.AverageWatts)) : "")
          }
          : new Tile { Caption = Tr("Today"), Figure = None(), Detail = Tr("nothing recorded yet") };
        tiles[1] = r.Yesterday != null && r.Yesterday.CoveredHours > 0
          ? new Tile {
            Caption = Tr("Yesterday"),
            Figure = Energy(r.Yesterday.KWh),
            Detail = TrF("average {0}  ·  peak {1}", EnergyText.Watts(r.Yesterday.AverageWatts),
              EnergyText.Watts(r.Yesterday.PeakWatts))
          }
          : new Tile { Caption = Tr("Yesterday"), Figure = None(), Detail = Tr("not recorded") };
        tiles[2] = r.ThisMonth != null
          ? new Tile {
            Caption = Tr("This month"),
            Figure = Energy(r.ThisMonth.KWh),
            Detail = r.MonthProjectionKWh is double projection
              ? TrF("on pace for {0}", EnergyText.Energy(projection)) : Hours(r.ThisMonth.CoveredHours)
          }
          : new Tile { Caption = Tr("This month"), Figure = None(), Detail = Tr("nothing recorded yet") };
        tiles[3] = r.AllTime != null
          ? new Tile { Caption = Tr("All time"), Figure = Energy(r.AllTime.KWh), Detail = Since(r).TrimStart() }
          : new Tile { Caption = Tr("All time"), Figure = None(), Detail = Tr("nothing recorded yet") };
      }
    }

    private static string Since(EnergyReport r) {
      return r.TrackingSinceUtc is DateTime since
        ? "  " + TrF("since {0}", since.ToLocalTime().ToString(Tr("d MMM yyyy"), EnergyText.DateCulture)) : "";
    }

    // ---- layout ---------------------------------------------------------------------

    private int TileContentHeight {
      get { return CaptionFont.Height + S(6) + TileFont.Height + S(2) + SmallFont.Height; }
    }

    protected override int Arrange(int width) {
      int pad = S(20);
      int inner = Math.Max(S(240), width - 2 * pad);
      twoColumns = inner >= S(820);
      int left = twoColumns ? (int)(inner * 0.54) : inner;

      int y = pad;
      captionBounds = new Rectangle(pad, y, left, CaptionFont.Height);
      y += CaptionFont.Height + S(2);
      int reserve = Math.Max((int)odometer.MeasureWidest(heroFont), Measure("888", heroFont).Width) +
        S(6) + Measure("W", heroUnitFont).Width;
      figureBounds = new Rectangle(pad, y, reserve, heroFont.Height);
      int trendLeft = pad + reserve + S(32);
      int trendWidth = Math.Min(S(440), pad + left - trendLeft);
      trendBounds = trendWidth >= S(90)
        ? new Rectangle(trendLeft, y + S(14), trendWidth, heroFont.Height - S(30))
        : Rectangle.Empty;
      y += heroFont.Height - S(6);
      detailBounds = new Rectangle(pad, y, left, BodyFont.Height);
      y += BodyFont.Height + S(18);

      barBounds = new Rectangle(pad, y, left, S(12));
      y += S(12) + S(14);
      legendColumns = left >= S(420) ? 2 : 1;
      int rows = segments.Count == 0 ? 0 : (segments.Count + legendColumns - 1) / legendColumns;
      legendBounds = new Rectangle(pad, y, left, rows * S(24));
      y += rows * S(24);
      if (anyEstimated) {
        noteBounds = new Rectangle(pad, y + S(6), left, CaptionFont.Height);
        y += S(6) + CaptionFont.Height;
      } else {
        noteBounds = Rectangle.Empty;
      }
      int leftBottom = y;

      int tileBlock = 2 * TileContentHeight + S(33);
      if (twoColumns) {
        int x = pad + left + S(36);
        int height = Math.Max(leftBottom - pad, tileBlock);
        tilesBounds = new Rectangle(x, pad, pad + inner - x, height);
        tileRowHeight = height / 2;
        return pad + height + pad;
      }
      tilesBounds = new Rectangle(pad, leftBottom + S(24), inner, tileBlock);
      tileRowHeight = tileBlock / 2;
      return tilesBounds.Bottom + pad;
    }

    // ---- painting -------------------------------------------------------------------

    protected override void PaintContent(Graphics g, Rectangle clip) {
      Theme t = Theme;
      string caption = report?.Now != null
        ? Tr("From the wall now") + "  ·  " + EnergyText.Source(report.Now.Source) : Tr("From the wall now");
      Write(g, Theme.Caption(caption), CaptionFont, captionBounds, t.TextTertiary);

      if (clip.IntersectsWith(Rectangle.Inflate(figureBounds, S(4), S(4))))
        DrawFigure(g);
      if (!trendBounds.IsEmpty && clip.IntersectsWith(Rectangle.Inflate(trendBounds, S(6), S(6))))
        DrawTrend(g);
      if (clip.IntersectsWith(detailBounds))
        Write(g, detail, BodyFont, detailBounds, t.TextSecondary);
      if (clip.IntersectsWith(barBounds))
        DrawBar(g);
      if (clip.IntersectsWith(legendBounds))
        DrawLegend(g);
      if (!noteBounds.IsEmpty && clip.IntersectsWith(noteBounds)) {
        int box = S(10);
        EnergyPaint.Fill(g, new RectangleF(noteBounds.Left, noteBounds.Top + (CaptionFont.Height - box) / 2f, box, box),
          t.TextTertiary, true, t.Surface, SF(1));
        Write(g, Tr("HATCHED: ESTIMATED, NOT MEASURED"), CaptionFont,
          new Rectangle(noteBounds.Left + box + S(8), noteBounds.Top, noteBounds.Width - box - S(8), noteBounds.Height),
          t.TextTertiary);
      }
      if (clip.IntersectsWith(tilesBounds))
        DrawTiles(g);
    }

    private void DrawFigure(Graphics g) {
      Theme t = Theme;
      Rectangle b = figureBounds;
      if (odometer.Text.Length == 0) {
        Write(g, EnergyText.Dash, heroFont, new Point(b.Left - S(2), b.Top), t.TextTertiary);
        return;
      }
      odometer.Draw(g, heroFont, new PointF(b.Left - S(2), b.Top), t.Text, t.Surface);
      float width = odometer.Measure(heroFont);
      float baseline = b.Top + Theme.Ascent(heroFont);
      Write(g, "W", heroUnitFont, new Point((int)(b.Left - S(2) + width + S(6)),
        (int)Math.Round(baseline - Theme.Ascent(heroUnitFont))), t.TextTertiary);
    }

    private void DrawTrend(Graphics g) {
      Theme t = Theme;
      Rectangle b = trendBounds;
      if (trendCaption.Length > 0)
        TextRight(g, EnergyText.Caption(trendCaption), AxisFont, b.Right, b.Top - AxisFont.Height - S(4), t.TextTertiary);
      if (trendCount < 2) {
        Rule(g, b.Bottom - 1, b.Left, b.Right);
        return;
      }
      float min = float.MaxValue, max = float.MinValue;
      for (int i = 0; i < trendCount; i++) {
        if (float.IsNaN(trend[i]))
          continue;
        min = Math.Min(min, trend[i]);
        max = Math.Max(max, trend[i]);
      }
      if (min > max)
        return;
      // Never narrower than 40 W, so a few watts of noise are not drawn as drama.
      float floor = 40;
      if (max - min < floor) {
        float mid = (max + min) / 2;
        min = Math.Max(0, mid - floor / 2);
        max = min + floor;
      }
      float span = max - min;
      Rule(g, b.Bottom, b.Left, b.Right);
      // Always five minutes wide: a short history sits at the right end.
      float step = b.Width / (float)(TrendLength - 1);
      float x0 = b.Right - (trendCount - 1) * step;
      PointF last = PointF.Empty;
      bool drawing = false;
      using (GraphicsPath path = new GraphicsPath()) {
        PointF previous = PointF.Empty;
        for (int i = 0; i < trendCount; i++) {
          if (float.IsNaN(trend[i])) {
            drawing = false;
            continue;
          }
          PointF p = new PointF(x0 + i * step, b.Bottom - (trend[i] - min) / span * b.Height);
          if (drawing)
            path.AddLine(previous, p);
          else
            path.StartFigure();
          previous = p;
          drawing = true;
          last = p;
        }
        using (Pen pen = new Pen(t.Signal, SF(1.25f)) { LineJoin = LineJoin.Round })
          g.DrawPath(pen, path);
      }
      if (drawing) {
        float dot = SF(3f), ring = dot + SF(1.5f);
        g.FillEllipse(PaintCache.Brush(t.Surface), last.X - ring, last.Y - ring, ring * 2, ring * 2);
        g.FillEllipse(PaintCache.Brush(t.Signal), last.X - dot, last.Y - dot, dot * 2, dot * 2);
      }
    }

    private void DrawBar(Graphics g) {
      Theme t = Theme;
      Rectangle b = barBounds;
      double total = 0;
      foreach (BreakdownSegment s in segments)
        total += s.Watts;
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.None;
      if (total <= 0) {
        g.FillRectangle(PaintCache.Brush(t.SurfaceSunken), b);
        g.SmoothingMode = mode;
        return;
      }
      float gap = Math.Max(1f, SF(2));
      float usable = b.Width - gap * (segments.Count - 1);
      float x = b.Left;
      for (int i = 0; i < segments.Count; i++) {
        BreakdownSegment s = segments[i];
        float w = i == segments.Count - 1 ? b.Right - x : (float)(s.Watts / total * usable);
        if (w <= 0)
          continue;
        EnergyPaint.Fill(g, new RectangleF(x, b.Top, w, b.Height), EnergyPaint.Group(t, s.Group, s.Shade),
          s.Estimated, t.Surface, SF(1));
        g.SmoothingMode = SmoothingMode.None;
        x += w + gap;
      }
      g.SmoothingMode = mode;
    }

    private void DrawLegend(Graphics g) {
      Theme t = Theme;
      Rectangle b = legendBounds;
      int columns = legendColumns;
      int gap = S(28);
      int columnWidth = (b.Width - gap * (columns - 1)) / columns;
      int rows = (segments.Count + columns - 1) / columns;
      int rowHeight = S(24);
      double total = 0;
      foreach (BreakdownSegment s in segments)
        total += s.Watts;
      for (int i = 0; i < segments.Count; i++) {
        // Down the first column, then the second, so the order matches the bar.
        int column = i / rows, row = i % rows;
        BreakdownSegment s = segments[i];
        int x = b.Left + column * (columnWidth + gap);
        int y = b.Top + row * rowHeight;
        int box = S(10);
        EnergyPaint.Fill(g, new RectangleF(x, y + (rowHeight - box) / 2f, box, box),
          EnergyPaint.Group(t, s.Group, s.Shade), s.Estimated, t.Surface, SF(1));
        string value = EnergyText.Watts(s.Watts);
        Size valueSize = Measure(value, ValueFont);
        string share = total > 0 ? Math.Round(s.Watts / total * 100).ToString("0", CultureInfo.CurrentCulture) + " %" : "";
        Size shareSize = Measure(share, SmallFont);
        int shareWidth = Math.Max(shareSize.Width, Measure("100 %", SmallFont).Width);
        int right = x + columnWidth;
        TextRight(g, share, SmallFont, right, y + (rowHeight - SmallFont.Height) / 2, t.TextTertiary);
        TextRight(g, value, ValueFont, right - shareWidth - S(10), y + (rowHeight - ValueFont.Height) / 2, t.Text);
        int labelX = x + box + S(10);
        int labelWidth = right - shareWidth - S(10) - valueSize.Width - S(12) - labelX;
        Write(g, s.Label, BodyFont, new Rectangle(labelX, y + (rowHeight - BodyFont.Height) / 2, Math.Max(S(20), labelWidth),
          BodyFont.Height), t.TextSecondary);
      }
    }

    private void DrawTiles(Graphics g) {
      Theme t = Theme;
      Rectangle b = tilesBounds;
      int half = b.Width / 2;
      int columnGap = S(18);
      if (twoColumns)
        VerticalRule(g, b.Left - S(18), b.Top, b.Bottom);
      else
        Rule(g, b.Top - S(12), b.Left, b.Right);
      VerticalRule(g, b.Left + half, b.Top, b.Bottom);
      int ruleY = b.Top + tileRowHeight;
      Rule(g, ruleY, b.Left, b.Right);
      for (int i = 0; i < 4; i++) {
        int column = i % 2, row = i / 2;
        int x = b.Left + column * (half + columnGap) + (twoColumns || column == 1 ? 0 : 0);
        int width = half - columnGap;
        int top = row == 0 ? b.Top : ruleY + S(16);
        if (!twoColumns && row == 0)
          top = b.Top;
        Tile tile = tiles[i];
        Write(g, Theme.Caption(tile.Caption), CaptionFont, new Rectangle(x, top, width, CaptionFont.Height),
          t.TextTertiary);
        int figureY = top + CaptionFont.Height + S(4);
        bool empty = tile.Figure.Number == EnergyText.Dash;
        DrawFigure(g, tile.Figure, TileFont, TileUnitFont, x - S(1), figureY, empty ? t.TextTertiary : t.Text);
        Write(g, tile.Detail, SmallFont,
          new Rectangle(x, figureY + TileFont.Height + S(2), width, SmallFont.Height), t.TextSecondary);
      }
    }
  }
}
