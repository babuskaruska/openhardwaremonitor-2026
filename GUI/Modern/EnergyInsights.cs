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
using System.Text;
using OpenHardwareMonitor.Hardware.Energy;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// What the numbers mean for the owner, in plain sentences, each with its
  /// figure: idling around the clock, an hour of gaming, sleeping instead of
  /// idling overnight, the typical idle and heavy draw, and this month
  /// against the last. Tiles sit in a ruled grid, like the cells of a spec
  /// sheet; until the typical draw is known it says so in one line.
  /// </summary>
  internal sealed class EnergyInsightsCard : EnergyModule {

    private readonly List<Insight> insights = new List<Insight>();
    private string? learning;
    private bool priced;
    private int columns = 1;
    private int[] rowHeights = Array.Empty<int>();
    private Rectangle headBounds, gridBounds, learningBounds;

    private readonly struct Insight {
      public Insight(string caption, MoneyParts figure, string sentence, Severity tone = Severity.Normal, bool good = false) {
        Caption = caption;
        Figure = figure;
        Sentence = sentence;
        Tone = tone;
        Good = good;
      }

      public string Caption { get; }
      public MoneyParts Figure { get; }
      public string Sentence { get; }
      public Severity Tone { get; }
      /// <summary>A saving, shown in the signal colour.</summary>
      public bool Good { get; }
    }

    public int Count {
      get { return insights.Count + (learning != null ? 1 : 0); }
    }

    public void Bind(EnergyReport r) {
      insights.Clear();
      learning = null;
      string symbol = r.CurrencySymbol, code = r.CurrencyCode;
      priced = r.PriceMode != PriceMode.None && EnergyText.AveragePrice(r) != null;
      double? price = EnergyText.AveragePrice(r);
      CultureInfo c = CultureInfo.CurrentCulture;

      MoneyParts Energy(double kWh) {
        (string number, string unit) = EnergyText.EnergyParts(kWh);
        return new MoneyParts("", number, unit);
      }

      if (r.TypicalIdleWatts is double idle) {
        double monthKWh = idle * 24 * 30 / 1000;
        double? cost = r.IdleAllMonthCost ?? (price is double p ? monthKWh * p : (double?)null);
        insights.Add(priced && cost is double idleCost
          ? new Insight("Idle around the clock", EnergyText.MoneyParts(idleCost, symbol, code),
            "Left on and idle day and night, at about " + EnergyText.Watts(idle) + ", the PC costs about " +
            EnergyText.Money(idleCost, symbol, code) + " a month.")
          : new Insight("Idle around the clock", Energy(monthKWh),
            "Left on and idle day and night, at about " + EnergyText.Watts(idle) + ", the PC uses about " +
            EnergyText.Energy(monthKWh) + " a month."));
      }
      if (r.TypicalHeavyWatts is double heavy) {
        double? cost = r.HeavyHourCost ?? (price is double p ? heavy / 1000 * p : (double?)null);
        insights.Add(priced && cost is double hourCost
          ? new Insight("An hour of gaming", EnergyText.MoneyParts(hourCost, symbol, code),
            "An hour of gaming or rendering, at about " + EnergyText.Watts(heavy) + ", costs about " +
            EnergyText.Money(hourCost, symbol, code) + ".")
          : new Insight("An hour of gaming", Energy(heavy / 1000),
            "An hour of gaming or rendering, at about " + EnergyText.Watts(heavy) + ", uses about " +
            EnergyText.Energy(heavy / 1000) + "."));
      }
      if (r.TypicalIdleWatts is double idleWatts && idleWatts > EnergyText.SleepWatts + 5) {
        double savedKWh = (idleWatts - EnergyText.SleepWatts) * 8 * 30 / 1000;
        insights.Add(priced && EnergyText.SleepSavingsPerMonth(r) is double saved
          ? new Insight("Sleep instead of idle", EnergyText.MoneyParts(saved, symbol, code),
            "Letting the PC sleep for 8 hours a night instead of idling would save about " +
            EnergyText.Money(saved, symbol, code) + " a month.", good: true)
          : new Insight("Sleep instead of idle", Energy(savedKWh),
            "Letting the PC sleep for 8 hours a night instead of idling would save about " +
            EnergyText.Energy(savedKWh) + " a month.", good: true));
      }
      if (r.TypicalIdleWatts is double i2 && r.TypicalHeavyWatts is double h2) {
        insights.Add(new Insight("Typical draw",
          new MoneyParts("", EnergyText.WattsNumber(i2) + EnergyText.Dash + EnergyText.WattsNumber(h2), "W"),
          "About " + EnergyText.Watts(i2) + " when idle and " + EnergyText.Watts(h2) +
          " under heavy load, from the last 14 days."));
      }
      if (EnergyText.MonthChangePercent(r) is double change && r.ThisMonth != null && r.LastMonth != null) {
        double rounded = Math.Round(change);
        string number = (rounded < 0 ? EnergyText.Minus : rounded > 0 ? "+" : "") + Math.Abs(rounded).ToString("0", c);
        string sentence = Math.Abs(rounded) < 1
          ? "This month averages " + EnergyText.Watts(r.ThisMonth.AverageWatts) + ", the same as last month."
          : "This month averages " + EnergyText.Watts(r.ThisMonth.AverageWatts) + ", " +
            Math.Abs(rounded).ToString("0", c) + " % " + (rounded < 0 ? "less" : "more") + " than last month's " +
            EnergyText.Watts(r.LastMonth.AverageWatts) + ".";
        insights.Add(new Insight("Versus last month", new MoneyParts("", number, "%"), sentence, good: rounded <= -1));
      }
      if (r.Co2 is Co2Report co2 && co2.ThisMonth >= 1) {
        // A quiet tile: always called an estimate, with its comparison and its basis.
        string mass = Co2Format.Mass(co2.ThisMonth, c);
        int space = mass.LastIndexOf(' ');
        // The small caption font has no legible subscript two, so CO₂ goes with the unit.
        insights.Add(new Insight("Emissions this month, estimate",
          new MoneyParts("≈" + EnergyText.Space, mass.Substring(0, space), mass.Substring(space + 1) + EnergyText.Space + "CO₂"),
          "Like driving " + Co2Format.Kilometres(Co2Report.CarKilometres(co2.ThisMonth), c) + " in a typical car. " +
          Co2Format.Basis(co2, c) + "."));
      }
      if (insights.Count < 6 && r.Today != null && r.Today.PeakWatts > 0 && r.Today.CoveredHours > 0.25) {
        insights.Add(new Insight("Peak today", new MoneyParts("", EnergyText.WattsNumber(r.Today.PeakWatts), "W"),
          "The most the PC drew from the wall today, for example in a game or a long compile."));
      }
      if (r.TypicalIdleWatts == null || r.TypicalHeavyWatts == null) {
        learning = r.TypicalIdleWatts == null && r.TypicalHeavyWatts == null
          ? "The typical idle and heavy draw are learned over the first days of normal use. Then this shows what " +
            "idling, an hour of gaming and sleeping overnight cost."
          : r.TypicalHeavyWatts == null
            ? "The heavy draw is learned the first time the PC works hard for a while: a game, a render or a benchmark."
            : "The idle draw is learned once the PC has sat idle for a while.";
      }

      StringBuilder b = new StringBuilder(512);
      foreach (Insight i in insights)
        b.Append(i.Caption).Append(i.Figure.ToString()).Append(i.Sentence).Append('|');
      b.Append(learning);
      Changed(b.ToString());
    }

    protected override int Arrange(int width) {
      int pad = S(Theme.ModulePadding);
      int inner = Math.Max(S(200), width - 2 * pad);
      headBounds = new Rectangle(pad, pad, inner, HeadHeight);
      int y = pad + HeadHeight + S(16);
      int n = insights.Count;
      // As many columns as fit, but rows as full as possible: five tiles
      // read better as three and two than as four and one.
      int fit = Math.Max(1, Math.Min(4, (inner + S(32)) / S(250)));
      columns = Math.Max(1, Math.Min(fit, n));
      int bestEmpty = int.MaxValue;
      for (int c = columns; c >= Math.Max(1, columns - 2) && n > 0; c--) {
        int empty = (c - n % c) % c;
        if (empty < bestEmpty) {
          bestEmpty = empty;
          columns = c;
        }
      }
      int gap = S(32);
      int columnWidth = (inner - gap * (columns - 1)) / columns;
      int rows = n == 0 ? 0 : (n + columns - 1) / columns;
      rowHeights = new int[rows];
      for (int i = 0; i < n; i++) {
        Insight insight = insights[i];
        int h = CaptionFont.Height + S(4) + TileFont.Height + S(4) + WrapHeight(insight.Sentence, BodyFont, columnWidth);
        rowHeights[i / columns] = Math.Max(rowHeights[i / columns], h);
      }
      int gridHeight = 0;
      for (int i = 0; i < rows; i++)
        gridHeight += rowHeights[i] + (i > 0 ? S(32) : 0);
      gridBounds = new Rectangle(pad, y, inner, gridHeight);
      y += gridHeight;
      if (learning != null) {
        if (n > 0)
          y += S(20);
        int h = WrapHeight(learning, BodyFont, inner - S(18));
        learningBounds = new Rectangle(pad, y, inner, h);
        y += h;
      } else {
        learningBounds = Rectangle.Empty;
      }
      return y + pad;
    }

    protected override void PaintContent(Graphics g, Rectangle clip) {
      Theme t = Theme;
      DrawHead(g, "Good to know", insights.Count == 0 ? "Learning" : priced ? "From your own use, at your price"
        : "From your own use", headBounds.Left,
        headBounds.Top, headBounds.Width);
      int gap = S(32);
      int columnWidth = (gridBounds.Width - gap * (columns - 1)) / columns;
      int y = gridBounds.Top;
      for (int row = 0; row < rowHeights.Length; row++) {
        if (row > 0) {
          Rule(g, y + S(15), gridBounds.Left, gridBounds.Right);
          y += S(32);
        }
        for (int column = 0; column < columns; column++) {
          int index = row * columns + column;
          if (index >= insights.Count)
            break;
          int x = gridBounds.Left + column * (columnWidth + gap);
          if (column > 0)
            VerticalRule(g, x - gap / 2, y, y + rowHeights[row]);
          Insight insight = insights[index];
          Write(g, Theme.Caption(insight.Caption), CaptionFont, new Rectangle(x, y, columnWidth, CaptionFont.Height),
            t.TextTertiary);
          int figureY = y + CaptionFont.Height + S(4);
          DrawFigure(g, insight.Figure, TileFont, TileUnitFont, x - S(1), figureY, insight.Good ? t.Signal : t.Text);
          int textY = figureY + TileFont.Height + S(4);
          Wrap(g, insight.Sentence, BodyFont, new Rectangle(x, textY, columnWidth,
            WrapHeight(insight.Sentence, BodyFont, columnWidth)), t.TextSecondary);
        }
        y += rowHeights[row];
      }
      if (learning != null) {
        Lamp(g, learningBounds.Left, learningBounds.Top, BodyFont, t.TextTertiary);
        Wrap(g, learning, BodyFont, new Rectangle(learningBounds.Left + S(18), learningBounds.Top,
          learningBounds.Width - S(18), learningBounds.Height), t.TextSecondary);
      }
    }
  }
}
