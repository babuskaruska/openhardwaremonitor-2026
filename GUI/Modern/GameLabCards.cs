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
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.GameLab;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>Drawing shared by the Game lab modules: figure cells, hints and line charts.</summary>
  internal abstract class GameLabModule : EnergyModule {

    protected Font HeroFont = null!, HeroUnitFont = null!, FigureFont = null!;

    protected override void CreateFonts(int dpi) {
      HeroFont = Theme.CreateFont(Theme.DisplayFamily, 34f, FontStyle.Regular, dpi);
      HeroUnitFont = Theme.CreateFont(Theme.FigureLightFamily, 14f, FontStyle.Regular, dpi);
      FigureFont = Theme.FigureFont(dpi, 13f);
    }

    protected override void DisposeFonts() {
      HeroFont?.Dispose();
      HeroUnitFont?.Dispose();
      FigureFont?.Dispose();
      base.DisposeFonts();
    }

    /// <summary>A caption over a reading: "1 % LOW" over "61".</summary>
    protected int CellHeight {
      get { return CaptionFont.Height + S(4) + FigureFont.Height; }
    }

    protected void DrawCell(Graphics g, string caption, string value, string? unit, int x, int y, int width) {
      Write(g, EnergyText.Caption(caption), CaptionFont, new Rectangle(x, y, width, CaptionFont.Height), Theme.TextTertiary);
      int vy = y + CaptionFont.Height + S(4);
      Size size = Measure(value, FigureFont);
      Write(g, value, FigureFont, new Point(x, vy), Theme.Text);
      if (!string.IsNullOrEmpty(unit)) {
        float baseline = vy + Theme.Ascent(FigureFont);
        Write(g, unit!, SmallFont, new Point(x + size.Width + S(3), (int)Math.Round(baseline - Theme.Ascent(SmallFont))),
          Theme.TextTertiary);
      }
    }

    /// <summary>Lays out a row of cells across <paramref name="width"/>; returns how many rows of cells it took.</summary>
    protected int CellColumns(int width, int count, int minimum) {
      return Math.Max(1, Math.Min(count, width / Math.Max(1, minimum)));
    }

    protected Color HintColor(BottleneckHint hint) {
      return hint.Kind == BottleneckKind.Thermal ? Theme.Warm : Theme.TextTertiary;
    }

    /// <summary>Height of a hint at a width: title line, evidence, limits.</summary>
    protected int HintHeight(BottleneckHint hint, int width) {
      int text = width - S(14);
      int h = TitleFont.Height + S(4) + WrapHeight(hint.Evidence, BodyFont, text);
      if (hint.Limits != null)
        h += S(4) + WrapHeight(hint.Limits, SmallFont, text);
      return h;
    }

    protected int DrawHint(Graphics g, BottleneckHint hint, int x, int y, int width) {
      Lamp(g, x, y, TitleFont, HintColor(hint));
      int tx = x + S(14), text = width - S(14);
      Size title = Measure(hint.Title, TitleFont);
      Write(g, hint.Title, TitleFont, new Point(tx, y), Theme.Text);
      string confidence = EnergyText.Caption(GameLabText.Confidence(hint.Confidence));
      Write(g, confidence, CaptionFont, new Point(tx + title.Width + S(10),
        y + (TitleFont.Height - CaptionFont.Height) / 2 + S(1)), Theme.TextTertiary);
      y += TitleFont.Height + S(4);
      int eh = WrapHeight(hint.Evidence, BodyFont, text);
      Wrap(g, hint.Evidence, BodyFont, new Rectangle(tx, y, text, eh), Theme.TextSecondary);
      y += eh;
      if (hint.Limits != null) {
        y += S(4);
        int lh = WrapHeight(hint.Limits, SmallFont, text);
        Wrap(g, hint.Limits, SmallFont, new Rectangle(tx, y, text, lh), Theme.TextTertiary);
        y += lh;
      }
      return y;
    }

    /// <summary>Hairline grid lines with captions at the left, for a value range.</summary>
    protected void DrawGrid(Graphics g, Rectangle plot, double top, double step) {
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.None;
      for (double v = 0; v <= top + step / 2; v += step) {
        int y = plot.Bottom - (int)Math.Round(v / top * plot.Height);
        g.DrawLine(PaintCache.Pen(Theme.Border, Math.Max(1f, SF(1))), plot.Left, y, plot.Right, y);
      }
      g.SmoothingMode = mode;
    }

    /// <summary>
    /// The grid's captions, drawn after the series on a small chip of the card
    /// colour so a line passing under "100 FPS" never cuts through it.
    /// </summary>
    protected void DrawGridLabels(Graphics g, Rectangle plot, double top, double step, Func<double, string> label) {
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      Color chip = Color.FromArgb(225, Theme.Surface);
      for (double v = step; v <= top + step / 2; v += step) {
        int y = plot.Bottom - (int)Math.Round(v / top * plot.Height);
        string text = label(v);
        Size size = Measure(text, AxisFont);
        RectangleF back = new RectangleF(plot.Left + S(1), y + S(1), size.Width + S(6), size.Height + S(1));
        using (GraphicsPath path = Theme.RoundedRect(back, SF(3)))
          g.FillPath(PaintCache.Brush(chip), path);
        Write(g, text, AxisFont, new Point(plot.Left + S(4), y + S(1)), Theme.TextTertiary);
      }
      g.SmoothingMode = mode;
    }

    /// <summary>A polyline through the finite points; gaps where a value is missing.</summary>
    protected void DrawSeries(Graphics g, IReadOnlyList<float> values, Rectangle plot, double min, double max, Color color,
      float width, int start = 0, int count = -1, int slots = -1) {
      if (count < 0)
        count = values.Count - start;
      if (slots < 0)
        slots = count;
      if (count < 2 || max <= min)
        return;
      Pen pen = PaintCache.Pen(color, Math.Max(1f, SF(width)));
      PointF? last = null;
      int offset = slots - count;
      for (int i = 0; i < count; i++) {
        float v = values[start + i];
        if (float.IsNaN(v) || float.IsInfinity(v)) {
          last = null;
          continue;
        }
        float x = plot.Left + (float)(offset + i) / Math.Max(1, slots - 1) * plot.Width;
        float y = plot.Bottom - (float)((Math.Clamp(v, min, max) - min) / (max - min)) * plot.Height;
        PointF p = new PointF(x, y);
        if (last.HasValue)
          g.DrawLine(pen, last.Value, p);
        last = p;
      }
    }
  }

  /// <summary>
  /// The game being played: the frame rate as the hero, the lows and frame
  /// time, a frame-time graph of the last few seconds, the bottleneck hint
  /// so far and a line on the present mode, power and cost.
  /// </summary>
  internal sealed class GameLiveCard : GameLabModule {

    private GameLabLive live = new GameLabLive();
    private Rectangle graph, left, hintBounds;
    private int cellsTop, cellColumns, footerTop;

    public void Bind(GameLabLive value) {
      live = value;
      string signature = value.GameName + "|" + GameLabText.Fps(value.Fps) + "|" + GameLabText.Fps(value.Low1Fps) + "|" +
        GameLabText.Fps(value.Low01Fps) + "|" + GameLabText.Ms(value.FrameTimeMs) + "|" + GameLabText.Fps(value.AverageFps) +
        "|" + (int)(value.SessionSeconds / 60) + "|" + value.FrameTimes.Length + "|" +
        (value.FrameTimes.Length > 0 ? value.FrameTimes[value.FrameTimes.Length - 1] : 0) + "|" +
        (value.Hints.Count > 0 ? value.Hints[0].Evidence : "") + "|" + Footer();
      Changed(signature);
    }

    private string Footer() {
      List<string> parts = new List<string>();
      string present = GameLabText.PresentLine(live.PresentMode, live.SyncInterval, live.AllowTearing, live.Source);
      if (present.Length > 0)
        parts.Add(present);
      if (!double.IsNaN(live.WallWatts))
        parts.Add(TrF("PC {0} ({1} FPS/W)", GameLabText.Watts(live.WallWatts), GameLabText.PerWatt(live.FpsPerWallWatt)));
      if (!double.IsNaN(live.GpuWatts))
        parts.Add(TrF("Graphics card {0} ({1} FPS/W)", GameLabText.Watts(live.GpuWatts), GameLabText.PerWatt(live.FpsPerGpuWatt)));
      string? cost = GameLabText.Cost(live.Cost, live.Currency);
      if (live.KWh > 0)
        parts.Add(TrF("So far {0}", EnergyText.Energy(live.KWh)) + (cost != null ? ", " + cost : ""));
      if (live.GameProfileActive)
        parts.Add(Tr("Game fan profile on"));
      return string.Join("  ·  ", parts);
    }

    protected override int Arrange(int width) {
      int pad = S(Theme.ModulePadding);
      int inner = width - 2 * pad;
      bool wide = width >= S(720);
      int leftWidth = wide ? Math.Min(S(380), (int)(inner * 0.42)) : inner;
      int y = pad;
      int nameHeight = CaptionFont.Height + S(4) + TitleFont.Height;
      int heroTop = y + nameHeight + S(10);
      int heroHeight = HeroFont.Height;
      cellsTop = heroTop + heroHeight + S(8);
      cellColumns = CellColumns(leftWidth, 4, S(86));
      int rows = (4 + cellColumns - 1) / cellColumns;
      int leftBottom = cellsTop + rows * CellHeight + (rows - 1) * S(10);
      left = new Rectangle(pad, y, leftWidth, leftBottom - y);
      if (wide) {
        graph = new Rectangle(pad + leftWidth + S(24), y + S(4), inner - leftWidth - S(24), leftBottom - y - S(4));
        y = leftBottom;
      } else {
        graph = new Rectangle(pad, leftBottom + S(16), inner, S(110));
        y = graph.Bottom;
      }
      y += S(16);
      BottleneckHint? hint = live.Hints.Count > 0 ? live.Hints[0] : null;
      int hh = hint != null ? HintHeight(hint, inner) : 0;
      hintBounds = new Rectangle(pad, y + S(12), inner, hh);
      y = hintBounds.Bottom + S(12);
      footerTop = y;
      string footer = Footer();
      if (footer.Length > 0)
        y += S(10) + WrapHeight(footer, SmallFont, inner);
      return y + pad;
    }

    protected override void PaintContent(Graphics g, Rectangle clip) {
      int pad = S(Theme.ModulePadding);
      int inner = Width - 2 * pad;
      string caption = Tr("Now playing") + (live.SessionSeconds >= 60 ? "  ·  " + GameLabText.Duration(live.SessionSeconds) : "");
      Write(g, EnergyText.Caption(caption), CaptionFont, new Rectangle(left.X, left.Y, left.Width, CaptionFont.Height),
        Theme.Signal);
      Write(g, live.GameName ?? "", TitleFont, new Rectangle(left.X, left.Y + CaptionFont.Height + S(4), left.Width,
        TitleFont.Height), Theme.Text);
      int heroTop = left.Y + CaptionFont.Height + S(4) + TitleFont.Height + S(10);
      string fps = GameLabText.Fps(live.Fps);
      Size hero = Measure(fps, HeroFont);
      Write(g, fps, HeroFont, new Point(left.X - S(2), heroTop), Theme.Text);
      float baseline = heroTop + Theme.Ascent(HeroFont);
      Write(g, "FPS", HeroUnitFont, new Point(left.X + hero.Width + S(4), (int)Math.Round(baseline - Theme.Ascent(HeroUnitFont))),
        Theme.TextTertiary);

      (string Caption, string Value, string? Unit)[] cells = {
        (Tr("1 % low"), GameLabText.Fps(live.Low1Fps), "FPS"),
        (Tr("0.1 % low"), GameLabText.Fps(live.Low01Fps), "FPS"),
        (Tr("Frame time"), GameLabText.Ms(live.FrameTimeMs), "ms"),
        (Tr("Average"), GameLabText.Fps(live.AverageFps), "FPS")
      };
      int cellWidth = left.Width / cellColumns;
      for (int i = 0; i < cells.Length; i++) {
        int col = i % cellColumns, row = i / cellColumns;
        DrawCell(g, cells[i].Caption, cells[i].Value, cells[i].Unit, left.X + col * cellWidth,
          cellsTop + row * (CellHeight + S(10)), cellWidth - S(8));
      }

      DrawFrameTimes(g);

      Rule(g, hintBounds.Y - S(12), pad, Width - pad);
      if (live.Hints.Count > 0)
        DrawHint(g, live.Hints[0], hintBounds.X, hintBounds.Y, hintBounds.Width);
      string footer = Footer();
      if (footer.Length > 0) {
        Rule(g, footerTop, pad, Width - pad);
        Wrap(g, footer, SmallFont, new Rectangle(pad, footerTop + S(10), inner, WrapHeight(footer, SmallFont, inner)),
          Theme.TextTertiary);
      }
    }

    private void DrawFrameTimes(Graphics g) {
      Rectangle plot = new Rectangle(graph.X, graph.Y + CaptionFont.Height + S(6), graph.Width,
        graph.Height - CaptionFont.Height - S(6));
      Write(g, EnergyText.Caption(TrN(live.FrameTimes.Length, "Frame time, last {0} frame", "Frame time, last {0} frames")), CaptionFont, new Rectangle(graph.X, graph.Y, graph.Width, CaptionFont.Height), Theme.TextTertiary);
      if (plot.Height < S(30))
        return;
      float[] frames = live.FrameTimes;
      double max = 0;
      foreach (float f in frames)
        max = Math.Max(max, f);
      // Never less than 33 ms, so a steady 60 FPS reads flat rather than as drama.
      (double top, double step) = EnergyText.Axis(Math.Max(33.4, Math.Min(250, max * 1.1)), 3);
      DrawGrid(g, plot, top, step);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      DrawSeries(g, frames, plot, 0, top, Theme.Signal, 1.25f, 0, frames.Length, GameLabService.GraphFrames);
      DrawGridLabels(g, plot, top, step, v => v.ToString("0", CultureInfo.CurrentCulture) + " ms");
      if (frames.Length > 0) {
        float last = frames[frames.Length - 1];
        float y = plot.Bottom - (float)(Math.Min(last, top) / top) * plot.Height;
        float dot = SF(3);
        g.FillEllipse(PaintCache.Brush(Theme.Signal), plot.Right - dot, y - dot, dot * 2, dot * 2);
      }
    }
  }

  /// <summary>Every game played, a row each: sessions, time, frame rate, lows, performance per watt and cost.</summary>
  internal sealed class GamesTableCard : GameLabModule {

    private List<GameSummary> games = new List<GameSummary>();
    private readonly List<Rectangle> rows = new List<Rectangle>();
    private string? selected;
    private int hover = -1;
    private int headerTop, columnsShown;

    public GamesTableCard() {
      Cursor = Cursors.Default;
      // Keyboard: Tab reaches the table, the arrow keys choose a game (RowKeys.cs).
      SetStyle(ControlStyles.Selectable, true);
      TabStop = true;
      AccessibleName = Tr("Games");
      AccessibleRole = AccessibleRole.List;
    }

    protected override bool IsInputKey(Keys keyData) {
      return RowKeys.IsRowKey(keyData) || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      int current = games.FindIndex(x => string.Equals(x.Exe, selected, StringComparison.OrdinalIgnoreCase));
      int next = RowKeys.Next(e.KeyCode, current, games.Count);
      if (next < 0)
        return;
      e.Handled = true;
      if (next == current)
        return;
      Selected = games[next].Exe;
      AccessibleDescription = games[next].Name;
      GameSelected?.Invoke(this, games[next].Exe);
    }

    protected override void OnGotFocus(EventArgs e) {
      base.OnGotFocus(e);
      Invalidate();
    }

    protected override void OnLostFocus(EventArgs e) {
      base.OnLostFocus(e);
      Invalidate();
    }

    public event EventHandler<string>? GameSelected;

    public string? Selected {
      get { return selected; }
      set {
        if (string.Equals(selected, value, StringComparison.OrdinalIgnoreCase))
          return;
        selected = value;
        Invalidate();
      }
    }

    public void Bind(List<GameSummary> value) {
      games = value;
      System.Text.StringBuilder sb = new System.Text.StringBuilder();
      foreach (GameSummary g in value)
        sb.Append(g.Exe).Append(g.Sessions).Append('|').Append(g.Seconds).Append('|').Append(g.Cost).Append(';');
      Changed(sb.ToString());
    }

    // Column: caption, logical width (0 = the rest), the narrowest table that shows it.
    private static (string Caption, int Width, int MinTable)[]? columns;

    private static (string Caption, int Width, int MinTable)[] Columns => columns ??= new (string, int, int)[] {
      (Tr("Game"), 0, 0), (Tr("Sessions"), 70, 900), (Tr("Played"), 96, 0), (Tr("Average"), 76, 0), (Tr("1 % low"), 70, 0),
      (Tr("FPS per watt"), 96, 980), (Tr("Cost"), 76, 600)
    };

    protected override int Arrange(int width) {
      int pad = S(Theme.ModulePadding);
      int y = pad + HeadHeight + S(14);
      headerTop = y;
      y += CaptionFont.Height + S(8);
      rows.Clear();
      int rowHeight = S(32);
      foreach (GameSummary _ in games) {
        rows.Add(new Rectangle(pad / 2, y, width - pad, rowHeight));
        y += rowHeight;
      }
      columnsShown = width;
      return y + pad - S(4);
    }

    private IEnumerable<(int Index, int X, int Width)> ColumnLayout(int width) {
      int pad = S(Theme.ModulePadding);
      int fixedWidth = 0;
      for (int i = 1; i < Columns.Length; i++)
        if (width >= S(Columns[i].MinTable))
          fixedWidth += S(Columns[i].Width);
      int x = pad;
      int first = width - 2 * pad - fixedWidth;
      yield return (0, x, first);
      x += first;
      for (int i = 1; i < Columns.Length; i++) {
        if (width < S(Columns[i].MinTable))
          continue;
        yield return (i, x, S(Columns[i].Width));
        x += S(Columns[i].Width);
      }
    }

    protected override void PaintContent(Graphics g, Rectangle clip) {
      int pad = S(Theme.ModulePadding);
      DrawHead(g, Tr("Games"), TrN(games.Count, "{0} game", "{0} games"),
        pad, pad, Width - 2 * pad);
      foreach ((int index, int x, int w) in ColumnLayout(Width)) {
        string caption = EnergyText.Caption(Columns[index].Caption);
        if (index == 0)
          Write(g, caption, CaptionFont, new Point(x, headerTop), Theme.TextTertiary);
        else
          TextRight(g, caption, CaptionFont, x + w, headerTop, Theme.TextTertiary);
      }
      Rule(g, headerTop + CaptionFont.Height + S(6), pad, Width - pad);
      for (int r = 0; r < rows.Count && r < games.Count; r++) {
        Rectangle row = rows[r];
        GameSummary game = games[r];
        bool isSelected = string.Equals(game.Exe, selected, StringComparison.OrdinalIgnoreCase);
        if (isSelected || r == hover) {
          using (GraphicsPath path = Theme.RoundedRect(row, SF(Theme.RadiusControl)))
            g.FillPath(PaintCache.Brush(isSelected ? Theme.SurfaceSunken : Theme.SurfaceHover), path);
        }
        if (isSelected && Focused && ShowFocusCues)
          RowKeys.DrawFocus(g, Theme, row, SF(Theme.RadiusControl), SF(1));
        int ty = row.Y + (row.Height - BodyFont.Height) / 2;
        int vy = row.Y + (row.Height - ValueFont.Height) / 2;
        foreach ((int index, int x, int w) in ColumnLayout(Width)) {
          string text;
          switch (index) {
            case 0:
              Write(g, game.Name, BodyFont, new Rectangle(x, ty, w - S(12), BodyFont.Height), Theme.Text);
              continue;
            case 1: text = game.Sessions.ToString(CultureInfo.CurrentCulture); break;
            case 2: text = GameLabText.Duration(game.Seconds); break;
            case 3: text = GameLabText.Fps(game.AverageFps) + " FPS"; break;
            case 4: text = GameLabText.Fps(game.Low1Fps); break;
            case 5: text = GameLabText.PerWatt(game.FpsPerWallWatt); break;
            default: text = GameLabText.Cost(game.Cost, game.Currency) ?? "—"; break;
          }
          TextRight(g, text, ValueFont, x + w, vy, index == 3 ? Theme.Text : Theme.TextSecondary);
        }
      }
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      int over = rows.FindIndex(r => r.Contains(e.Location));
      Cursor = over >= 0 ? Cursors.Hand : Cursors.Default;
      if (over != hover) {
        hover = over;
        Invalidate();
      }
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      if (hover != -1) {
        hover = -1;
        Invalidate();
      }
    }

    protected override void OnMouseClick(MouseEventArgs e) {
      base.OnMouseClick(e);
      int at = rows.FindIndex(r => r.Contains(e.Location));
      if (at >= 0 && at < games.Count) {
        Selected = games[at].Exe;
        GameSelected?.Invoke(this, games[at].Exe);
      }
    }
  }

  /// <summary>
  /// One game in depth: a session's frame rate over time against the
  /// graphics card's temperature and the PC's power, its figures, the
  /// bottleneck hints with their evidence, and the list of sessions.
  /// </summary>
  internal sealed class GameDetailCard : GameLabModule {

    private const int ListedSessions = 8;

    private GameSummary? game;
    private GameSessionRecord? session;
    private DateTime nowUtc = DateTime.UtcNow;
    private readonly List<(Rectangle Bounds, GameSessionRecord Record)> sessionRows = new List<(Rectangle, GameSessionRecord)>();
    private Rectangle chart, legend;
    private int figuresTop, figureColumns, hintsTop, listTop;
    private int hover = -1;

    public GameDetailCard() {
      // Keyboard: Tab reaches the card, the arrow keys choose a session (RowKeys.cs).
      SetStyle(ControlStyles.Selectable, true);
      TabStop = true;
      AccessibleName = Tr("Sessions");
    }

    protected override bool IsInputKey(Keys keyData) {
      return RowKeys.IsRowKey(keyData) || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      int current = sessionRows.FindIndex(r => ReferenceEquals(r.Record, session));
      int next = RowKeys.Next(e.KeyCode, current, sessionRows.Count);
      if (next < 0)
        return;
      e.Handled = true;
      if (next == current)
        return;
      session = sessionRows[next].Record;
      AccessibleDescription = GameLabText.When(session.StartUtc, nowUtc) + ", " + GameLabText.SessionLine(session, false);
      Changed((game?.Exe ?? "") + "|" + (game?.Sessions ?? 0) + "|" + session.StartUtc.Ticks);
    }

    protected override void OnGotFocus(EventArgs e) {
      base.OnGotFocus(e);
      Invalidate();
    }

    protected override void OnLostFocus(EventArgs e) {
      base.OnLostFocus(e);
      Invalidate();
    }

    public void Bind(GameSummary? value, DateTime now) {
      nowUtc = now;
      if (value == null || game == null || !string.Equals(value.Exe, game.Exe, StringComparison.OrdinalIgnoreCase) ||
        session == null || !value.Records.Contains(session))
        session = value != null && value.Records.Count > 0 ? value.Records[value.Records.Count - 1] : null;
      game = value;
      Changed((value?.Exe ?? "") + "|" + (value?.Sessions ?? 0) + "|" + session?.StartUtc.Ticks);
    }

    public GameSessionRecord? Session {
      get { return session; }
    }

    private (string Caption, string Value, string? Unit)[] Figures() {
      GameSessionRecord s = session!;
      return new (string, string, string?)[] {
        (Tr("Average"), GameLabText.Fps(s.AverageFps), "FPS"),
        (Tr("1 % low"), GameLabText.Fps(s.Low1Fps), "FPS"),
        (Tr("0.1 % low"), GameLabText.Fps(s.Low01Fps), "FPS"),
        (Tr("Stability"), GameLabText.Percent(s.Stability), null),
        (Tr("Per watt, PC"), GameLabText.PerWatt(s.FpsPerWallWatt), "FPS/W"),
        (Tr("Per watt, graphics"), GameLabText.PerWatt(s.FpsPerGpuWatt), "FPS/W"),
        (Tr("Energy"), s.KWh > 0 ? EnergyText.EnergyParts(s.KWh).Number : "—", s.KWh > 0 ? EnergyText.EnergyParts(s.KWh).Unit : null),
        (Tr("Cost"), GameLabText.Cost(s.Cost, s.Currency) ?? "—", null),
        (Tr("CPU, avg / max"), Pair(s.CpuTemperature), "°C"),
        (Tr("GPU, avg / max"), Pair(s.GpuTemperature), "°C"),
        (Tr("GPU power"), GameLabText.Fps(s.GpuPower.Average), "W"),
        (Tr("Throttled"), Throttled(s), null)
      };
    }

    private static string Pair(SessionMetric m) {
      return m.HasValue ? GameLabText.Fps(m.Average) + " / " + GameLabText.Fps(m.Max) : "—";
    }

    private static string Throttled(GameSessionRecord s) {
      double total = 0;
      foreach (double v in s.ThrottleSeconds.Values)
        total += v;
      return total <= 0 ? Tr("No") : GameLabText.Duration(total);
    }

    protected override int Arrange(int width) {
      int pad = S(Theme.ModulePadding);
      int inner = width - 2 * pad;
      int y = pad + HeadHeight + S(14);
      sessionRows.Clear();
      if (session == null)
        return y + pad;
      chart = new Rectangle(pad, y, inner, width >= S(1000) ? S(190) : S(150));
      y = chart.Bottom + S(8);
      legend = new Rectangle(pad, y, inner, CaptionFont.Height);
      y = legend.Bottom + S(16);
      figuresTop = y;
      figureColumns = CellColumns(inner, 12, S(118));
      int rows = (12 + figureColumns - 1) / figureColumns;
      y += rows * CellHeight + (rows - 1) * S(12) + S(16);
      hintsTop = y + S(12);
      y = hintsTop;
      foreach (BottleneckHint hint in session.Hints)
        y += HintHeight(hint, inner) + S(12);
      y += S(4);
      listTop = y + S(12);
      y = listTop + CaptionFont.Height + S(8);
      int rowHeight = S(28);
      int start = Math.Max(0, game!.Records.Count - ListedSessions);
      for (int i = game.Records.Count - 1; i >= start; i--) {
        sessionRows.Add((new Rectangle(pad / 2, y, width - pad, rowHeight), game.Records[i]));
        y += rowHeight;
      }
      return y + pad - S(4);
    }

    protected override void PaintContent(Graphics g, Rectangle clip) {
      int pad = S(Theme.ModulePadding);
      int inner = Width - 2 * pad;
      if (game == null || session == null) {
        DrawHead(g, Tr("Sessions"), Tr("Choose a game above"), pad, pad, inner);
        return;
      }
      DrawHead(g, game.Name, TrN(game.Sessions, "{0} session", "{0} sessions") + "  ·  " +
        TrF("{0} played", GameLabText.Duration(game.Seconds)) + "  ·  " +
        TrF("this session {0}", GameLabText.When(session.StartUtc, nowUtc)), pad, pad, inner);
      DrawChart(g);

      int columnWidth = inner / figureColumns;
      (string Caption, string Value, string? Unit)[] figures = Figures();
      for (int i = 0; i < figures.Length; i++) {
        int col = i % figureColumns, row = i / figureColumns;
        DrawCell(g, figures[i].Caption, figures[i].Value, figures[i].Unit, pad + col * columnWidth,
          figuresTop + row * (CellHeight + S(12)), columnWidth - S(8));
      }

      Rule(g, hintsTop - S(12), pad, Width - pad);
      int y = hintsTop;
      foreach (BottleneckHint hint in session.Hints)
        y = DrawHint(g, hint, pad, y, inner) + S(12);

      Rule(g, listTop - S(12), pad, Width - pad);
      Write(g, EnergyText.Caption(Tr("Latest sessions")), CaptionFont, new Point(pad, listTop), Theme.TextTertiary);
      for (int i = 0; i < sessionRows.Count; i++) {
        (Rectangle row, GameSessionRecord r) = sessionRows[i];
        bool isSelected = ReferenceEquals(r, session);
        if (isSelected || i == hover)
          using (GraphicsPath path = Theme.RoundedRect(row, SF(Theme.RadiusControl)))
            g.FillPath(PaintCache.Brush(isSelected ? Theme.SurfaceSunken : Theme.SurfaceHover), path);
        if (isSelected && Focused && ShowFocusCues)
          RowKeys.DrawFocus(g, Theme, row, SF(Theme.RadiusControl), SF(1));
        int ty = row.Y + (row.Height - BodyFont.Height) / 2;
        string when = GameLabText.When(r.StartUtc, nowUtc);
        int whenWidth = Math.Min(S(170), inner / 3);
        Write(g, when, BodyFont, new Rectangle(pad, ty, whenWidth, BodyFont.Height), Theme.TextSecondary);
        Write(g, GameLabText.SessionLine(r, false), BodyFont,
          new Rectangle(pad + whenWidth, ty, inner - whenWidth, BodyFont.Height), Theme.Text);
      }
    }

    private void DrawChart(Graphics g) {
      GameTimeline t = session!.Timeline;
      if (t.Count < 2) {
        Write(g, Tr("Too short for a chart."), BodyFont, new Point(chart.X, chart.Y), Theme.TextTertiary);
        return;
      }
      double max = 0;
      foreach (float f in t.Fps)
        if (!float.IsNaN(f))
          max = Math.Max(max, f);
      (double top, double step) = EnergyText.Axis(Math.Max(30, max), 3);
      DrawGrid(g, chart, top, step);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      // Temperature and power on their own scales (their ranges in the legend), behind the frame rate.
      // Wide minimum ranges, so ordinary wobble stays a gentle line under the frame rate.
      (double tMin, double tMax, double tLow, double tHigh) = Range(t.GpuTemperature, 40);
      (double wMin, double wMax, double wLow, double wHigh) = Range(t.WallWatts, 250);
      Color temperature = Theme.Blend(Theme.Surface, Theme.Signal, Theme.IsDark ? 0.42f : 0.40f);
      Color power = Theme.Blend(Theme.Surface, Theme.TextTertiary, Theme.IsDark ? 0.55f : 0.45f);
      DrawSeries(g, t.WallWatts, chart, wLow, wHigh, power, 1f);
      DrawSeries(g, t.GpuTemperature, chart, tLow, tHigh, temperature, 1f);
      DrawSeries(g, t.Fps, chart, 0, top, Theme.Signal, 1.5f);
      DrawGridLabels(g, chart, top, step, v => v.ToString("0", CultureInfo.CurrentCulture) + " FPS");

      // Legend: a short line in each series colour, then what it is and its range.
      int x = legend.X;
      void Key(Color color, string text) {
        int y = legend.Y + legend.Height / 2;
        g.DrawLine(PaintCache.Pen(color, Math.Max(1f, SF(2))), x, y, x + S(14), y);
        x += S(20);
        string caption = EnergyText.Caption(text);
        Write(g, caption, CaptionFont, new Point(x, legend.Y), Theme.TextTertiary);
        x += Measure(caption, CaptionFont).Width + S(18);
      }
      Key(Theme.Signal, Tr("Frame rate"));
      if (!double.IsNaN(tMin))
        Key(temperature, "GPU " + GameLabText.Fps(tMin) + "–" + GameLabText.Fps(tMax) + " °C");
      if (!double.IsNaN(wMin))
        Key(power, TrF("PC {0}", GameLabText.Fps(wMin) + "–" + GameLabText.Fps(wMax) + " W"));
      string span = TrF("Every {0}", GameLabText.Duration(t.StepSeconds));
      TextRight(g, EnergyText.Caption(span), CaptionFont, legend.Right, legend.Y, Theme.TextTertiary);
    }

    /// <summary>
    /// The range of a series (for the legend) and the scale it is drawn on, at
    /// least <paramref name="minimum"/> wide so noise stays flat; NaN when empty.
    /// </summary>
    private static (double Min, double Max, double ScaleMin, double ScaleMax) Range(List<float> values, double minimum) {
      double lo = double.NaN, hi = double.NaN;
      foreach (float v in values) {
        if (float.IsNaN(v))
          continue;
        lo = double.IsNaN(lo) ? v : Math.Min(lo, v);
        hi = double.IsNaN(hi) ? v : Math.Max(hi, v);
      }
      if (double.IsNaN(lo))
        return (double.NaN, double.NaN, double.NaN, double.NaN);
      double scaleLo = lo, scaleHi = hi;
      if (hi - lo < minimum) {
        double mid = (hi + lo) / 2;
        scaleLo = mid - minimum / 2;
        scaleHi = mid + minimum / 2;
      }
      return (lo, hi, scaleLo, scaleHi);
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      int over = sessionRows.FindIndex(r => r.Bounds.Contains(e.Location));
      Cursor = over >= 0 ? Cursors.Hand : Cursors.Default;
      if (over != hover) {
        hover = over;
        Invalidate();
      }
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      if (hover != -1) {
        hover = -1;
        Invalidate();
      }
    }

    protected override void OnMouseClick(MouseEventArgs e) {
      base.OnMouseClick(e);
      int at = sessionRows.FindIndex(r => r.Bounds.Contains(e.Location));
      if (at < 0 || ReferenceEquals(sessionRows[at].Record, session))
        return;
      session = sessionRows[at].Record;
      Changed((game?.Exe ?? "") + "|" + (game?.Sessions ?? 0) + "|" + session.StartUtc.Ticks);
    }
  }
}
