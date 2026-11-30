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
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// One component on the Health page, as a Bench module: code box, name and
  /// verdict lamp; the headline change; a table of the four load bands
  /// (baseline, now, change); up to two sentences; a weekly trend over
  /// months with the baseline and every new start marked; and the actions.
  /// Wide modules put the trend beside the reading and the table.
  ///
  /// Nothing here moves on its own: the module repaints when it is bound to
  /// a new report (every ten minutes at most) or the user interacts.
  /// </summary>
  internal sealed partial class HealthCard : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine;
    private const TextFormatFlags WrapFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.WordBreak;
    private const int ChangeSegments = 8;
    private const double ChangeScale = 10; // °C for a full change meter
    private const int MaxSentences = 2;

    private readonly SegmentedControl bandPicker;
    private readonly ModernButton baselineButton;
    private readonly ModernButton detailsButton;
    private Theme theme = Theme.Current;
    private ComponentHealth? component;
    private CoolingReport? report;
    private bool fahrenheit;
    private bool expanded;
    private bool highlighted;
    private bool bandChosen;
    private LoadBand chartBand = LoadBand.Idle;
    private HealthHero hero;
    private readonly List<(CoolingFinding? Finding, string Text, Color Lamp)> sentences =
      new List<(CoolingFinding?, string, Color)>();

    // Layout of the last measure at layoutWidth.
    private int layoutWidth = -1;
    private int layoutHeight;
    private bool twoColumns;
    private Rectangle heroBounds, tableBounds, sentencesBounds, chartBounds, chartHeaderBounds,
      detailsBounds, actionsBounds;
    private int sentencesTop;
    private Rectangle statusBounds;
    private int learningDetailsTop;
    private bool showBaseline;
    private string? signature;
    private string status = "";
    private int fontDpi;
    private Font? badgeFont, titleFont, captionFont, heroFont, unitFont, rowFont, valueFont, bodyFont,
      lampFont, axisFont;

    public HealthCard() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      AccessibleRole = AccessibleRole.Grouping;

      bandPicker = new SegmentedControl { Items = HealthText.BandNames, SelectedIndex = 0, AccessibleName = Tr("Trend load") };
      bandPicker.SelectedIndexChanged += delegate {
        if (bandPicker.SelectedIndex < 0)
          return;
        bandChosen = true;
        chartBand = (LoadBand)bandPicker.SelectedIndex;
        Invalidate(Rectangle.Inflate(Rectangle.Union(chartBounds, chartHeaderBounds), S(4), S(4)));
      };
      baselineButton = new ModernButton { Text = Tr("I cleaned / repasted it: set new baseline") };
      baselineButton.Click += delegate { BaselineRequested?.Invoke(this, EventArgs.Empty); };
      detailsButton = new ModernButton { Text = Tr("Details"), Kind = ButtonKind.Subtle };
      detailsButton.Click += delegate { Expanded = !Expanded; };
      // Tab order follows reading order: the trend's load, then the actions.
      bandPicker.TabIndex = 0;
      baselineButton.TabIndex = 1;
      detailsButton.TabIndex = 2;
      Controls.Add(bandPicker);
      Controls.Add(baselineButton);
      Controls.Add(detailsButton);
      ApplyTheme();
    }

    /// <summary>"I cleaned / repasted it" was chosen; the owner confirms and sets the baseline.</summary>
    public event EventHandler? BaselineRequested;

    /// <summary>The module needs a new height (Details opened or closed).</summary>
    public event EventHandler? HeightChanged;

    public string ComponentId {
      get { return component?.Id ?? ""; }
    }

    public ComponentHealth? Component {
      get { return component; }
    }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        ApplyTheme();
      }
    }

    private void ApplyTheme() {
      BackColor = theme.Background;
      foreach (ModernControl control in new ModernControl[] { bandPicker, baselineButton, detailsButton }) {
        control.Theme = theme;
        control.SurfaceColor = theme.Surface;
        control.BackColor = theme.Surface;
      }
      Invalidate(true);
    }

    public bool Expanded {
      get { return expanded; }
      set {
        if (expanded == value)
          return;
        expanded = value;
        detailsButton.Text = value ? Tr("Hide details") : Tr("Details");
        layoutWidth = -1;
        Invalidate();
        HeightChanged?.Invoke(this, EventArgs.Empty);
      }
    }

    /// <summary>A stronger frame, after a notification or the overview opened this module.</summary>
    public bool Highlighted {
      get { return highlighted; }
      set {
        if (highlighted == value)
          return;
        highlighted = value;
        Invalidate();
      }
    }

    /// <summary>Shows a component. Cheap when nothing changed.</summary>
    public void Bind(ComponentHealth c, CoolingReport owner, bool useFahrenheit) {
      bool same = component != null && component.Id == c.Id;
      component = c;
      report = owner;
      fahrenheit = useFahrenheit;
      hero = HealthText.Hero(c, fahrenheit);
      if (!same || !bandChosen) {
        chartBand = DefaultBand(c);
        bandPicker.SelectedIndex = (int)chartBand;
        bandChosen = false;
      }
      sentences.Clear();
      foreach (CoolingFinding f in c.Findings) {
        if (f.Kind == CoolingFindingKind.Note || sentences.Count >= MaxSentences)
          continue;
        sentences.Add((f, HealthText.Sentence(f), LampColor(f)));
      }
      if (sentences.Count == 0 && c.Learning.Ready)
        sentences.Add((null, c.Summary, c.Verdict == CoolingVerdict.Good ? theme.Signal : theme.TextTertiary));
      status = c.Learning.Ready ? "" : LearningStatus(c);
      // Visibility is kept in a field: a child's Visible reads false while
      // the page is hidden, and the layout runs before the page shows.
      showBaseline = c.Learning.Ready || c.Learning.FromUser;
      baselineButton.Visible = showBaseline;
      bandPicker.Visible = c.Learning.Ready;
      AccessibleName = c.Name + ", " + HealthText.Verdict(c.Verdict);
      AccessibleDescription = c.Summary;
      BindEfficiency(c, owner);
      // The page re-reads the report about once a minute; most of the time
      // nothing on the module changed, and then nothing is repainted.
      string next = Signature(c, owner, useFahrenheit);
      if (next == signature)
        return;
      signature = next;
      layoutWidth = -1;
      Invalidate();
    }

    /// <summary>Everything the module draws, as text, to tell whether a new report changes it.</summary>
    private string Signature(ComponentHealth c, CoolingReport owner, bool useFahrenheit) {
      System.Text.StringBuilder b = new System.Text.StringBuilder(256);
      b.Append(useFahrenheit).Append('|').Append(c.Verdict).Append('|').Append(hero.Number).Append(hero.Caption)
        .Append('|').Append(status).Append('|').Append(c.Learning.Text).Append('|').Append(owner.AmbientSensorName);
      foreach ((CoolingFinding? _, string text, Color _) in sentences)
        b.Append('|').Append(text);
      foreach (CoolingBandHealth band in c.Bands)
        b.Append('|').Append(band.Verdict).Append(band.BaselineDays).Append(':').Append(band.RecentDays)
          .Append(':').Append(Math.Round(band.BaselineRise, 1)).Append(':').Append(Math.Round(band.RecentRise, 1))
          .Append(':').Append(Math.Round(band.BaselineResistance, 4)).Append(':').Append(Math.Round(band.RecentResistance, 4))
          .Append(':').Append(Math.Round(band.BaselineFanRpm)).Append(':').Append(Math.Round(band.RecentFanRpm))
          .Append(':').Append(Math.Round((band.Baseline?.Hours ?? 0) + (band.Recent?.Hours ?? 0), 1));
      foreach (CoolingTrend trend in c.Trends) {
        b.Append('|').Append(trend.Weeks.Count);
        if (trend.Weeks.Count > 0)
          b.Append(':').Append(Math.Round(trend.Weeks[trend.Weeks.Count - 1].MeanRise, 1))
            .Append(':').Append(Math.Round(trend.Weeks[trend.Weeks.Count - 1].MeanTemperature, 1));
      }
      b.Append('|').Append(owner.Events.Count).Append('|').Append(c.DaysRecorded);
      AppendEfficiencySignature(b);
      return b.ToString();
    }

    private static LoadBand DefaultBand(ComponentHealth c) {
      foreach (CoolingFinding f in c.Findings)
        if (f.Kind != CoolingFindingKind.Note && f.Metric == CoolingMetric.TemperatureRise)
          return f.Band;
      foreach (CoolingFinding f in c.Findings)
        if (f.Kind == CoolingFindingKind.Worse || f.Kind == CoolingFindingKind.Watch)
          return f.Band;
      int best = 0, bestWeeks = -1;
      for (int i = 0; i < c.Trends.Count; i++) {
        // Idle unless another band has clearly more history.
        int weeks = c.Trends[i].Weeks.Count - (i == 0 ? 0 : 2);
        if (weeks > bestWeeks) {
          best = i;
          bestWeeks = weeks;
        }
      }
      return (LoadBand)best;
    }

    private Color LampColor(CoolingFinding f) {
      switch (f.Kind) {
        case CoolingFindingKind.Worse: return theme.Hot;
        case CoolingFindingKind.Watch: return theme.Warm;
        case CoolingFindingKind.Better: return theme.Signal;
        case CoolingFindingKind.AfterBaselineReset: return f.Change < 0 ? theme.Signal : theme.TextTertiary;
        default: return theme.TextTertiary;
      }
    }

    private Color StateColor(CoolingVerdict verdict) {
      switch (verdict) {
        case CoolingVerdict.Worse: return theme.Hot;
        case CoolingVerdict.Watch: return theme.Warm;
        case CoolingVerdict.Good: return theme.Signal;
        default: return theme.TextTertiary;
      }
    }

    // ---- fonts and sizes ------------------------------------------------------------

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && badgeFont != null)
        return;
      DisposeFonts();
      int dpi = DeviceDpi;
      fontDpi = dpi;
      badgeFont = Theme.CaptionFont(dpi, 7.5f);
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, dpi);
      captionFont = Theme.CaptionFont(dpi, 7.5f);
      heroFont = Theme.CreateFont(Theme.DisplayFamily, 34f, FontStyle.Regular, dpi);
      unitFont = Theme.CreateFont(Theme.FigureLightFamily, 15f, FontStyle.Regular, dpi);
      rowFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, dpi);
      valueFont = Theme.FigureFont(dpi, 10.5f);
      bodyFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, dpi);
      lampFont = Theme.CaptionFont(dpi, 8f);
      axisFont = Theme.CaptionFont(dpi, 7f);
      layoutWidth = -1;
    }

    private void DisposeFonts() {
      foreach (Font? font in new[] { badgeFont, titleFont, captionFont, heroFont, unitFont, rowFont, valueFont,
        bodyFont, lampFont, axisFont })
        font?.Dispose();
      badgeFont = null;
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      fontDpi = 0;
      layoutWidth = -1;
      Invalidate();
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        DisposeFonts();
      base.Dispose(disposing);
    }

    private static Size Measure(string text, Font font) {
      return TextRenderer.MeasureText(text, font, Size.Empty, Flags);
    }

    private static int WrapHeight(string text, Font font, int width) {
      return TextRenderer.MeasureText(text, font, new Size(Math.Max(1, width), int.MaxValue), WrapFlags).Height;
    }

    // ---- layout ---------------------------------------------------------------------

    private int RowHeight {
      get { return S(30); }
    }

    private bool Learning {
      get { return component == null || !component.Learning.Ready; }
    }

    /// <summary>Height at <paramref name="width"/>; also places the buttons and the sections.</summary>
    public int MeasureHeight(int width) {
      if (width == layoutWidth)
        return layoutHeight;
      EnsureFonts();
      int pad = S(Theme.ModulePadding);
      int inner = Math.Max(S(200), width - 2 * pad);
      int y = pad + HeaderHeight + S(16);

      twoColumns = inner >= S(760);
      int heroHeight = heroFont!.Height + captionFont!.Height;
      int tableHeight = captionFont.Height + S(10) + 4 * RowHeight;
      int pickerHeight = bandPicker.GetPreferredSize(Size.Empty).Height;
      int pickerWidth = bandPicker.GetPreferredSize(Size.Empty).Width;
      statusBounds = Rectangle.Empty;

      if (twoColumns) {
        int left = Math.Max(S(330), Math.Min(S(440), (int)(inner * 0.4)));
        int gap = S(32);
        int rightX = pad + left + gap, rightWidth = inner - left - gap;
        heroBounds = new Rectangle(pad, y, left, heroHeight);
        if (Learning) {
          // The reading and what is left to learn beside the progress table.
          // Details sits under the sentence; there is nothing else to do yet.
          int statusHeight = WrapHeight(status, bodyFont!, left);
          statusBounds = new Rectangle(pad, y + heroHeight + S(14), left, statusHeight);
          learningDetailsTop = statusBounds.Bottom + S(12);
          tableBounds = new Rectangle(rightX, y, Math.Min(rightWidth, S(640)), tableHeight);
          chartHeaderBounds = Rectangle.Empty;
          chartBounds = Rectangle.Empty;
          y = Math.Max(learningDetailsTop + detailsButton.GetPreferredSize(Size.Empty).Height, tableBounds.Bottom);
        } else {
          tableBounds = new Rectangle(pad, y + heroHeight + S(18), left, tableHeight);
          int columnHeight = tableBounds.Bottom - y;
          chartHeaderBounds = new Rectangle(rightX, y, rightWidth, pickerHeight);
          chartBounds = new Rectangle(rightX, y + pickerHeight + S(10), rightWidth,
            Math.Max(S(120), columnHeight - pickerHeight - S(10)));
          y += Math.Max(columnHeight, chartBounds.Bottom - y);
        }
      } else {
        heroBounds = new Rectangle(pad, y, inner, heroHeight);
        y += heroHeight;
        if (Learning) {
          int statusHeight = WrapHeight(status, bodyFont!, inner);
          statusBounds = new Rectangle(pad, y + S(14), inner, statusHeight);
          y = statusBounds.Bottom + S(18);
          tableBounds = new Rectangle(pad, y, inner, tableHeight);
          y += tableHeight;
          chartHeaderBounds = Rectangle.Empty;
          chartBounds = Rectangle.Empty;
        } else {
          y += S(18);
          tableBounds = new Rectangle(pad, y, inner, tableHeight);
          y += tableHeight + S(20);
          chartHeaderBounds = new Rectangle(pad, y, inner, pickerHeight);
          y += pickerHeight + S(10);
          chartBounds = new Rectangle(pad, y, inner, S(150));
          y += chartBounds.Height;
        }
      }

      // Sentences under everything, full width.
      int textWidth = inner - S(18);
      int sentencesHeight = 0;
      List<(CoolingFinding?, string, Color)> lines = SentenceLines();
      foreach ((CoolingFinding? _, string text, Color _) in lines)
        sentencesHeight += WrapHeight(text, bodyFont!, textWidth) + S(8);
      if (sentencesHeight > 0) {
        y += S(18);
        sentencesTop = y;
        sentencesBounds = new Rectangle(pad, y, inner, sentencesHeight - S(8));
        y += sentencesHeight - S(8);
      } else {
        sentencesBounds = Rectangle.Empty;
      }

      if (expanded) {
        y += S(18);
        int detailsHeight = DetailsHeight(inner);
        detailsBounds = new Rectangle(pad, y, inner, detailsHeight);
        y += detailsHeight;
      } else {
        detailsBounds = Rectangle.Empty;
      }

      // Actions behind a hairline.
      int buttonHeight = baselineButton.GetPreferredSize(Size.Empty).Height;
      Size details = detailsButton.GetPreferredSize(Size.Empty);
      Size baseline = baselineButton.GetPreferredSize(Size.Empty);
      Rectangle detailsRect, baselineRect;
      if (Learning && twoColumns && !showBaseline) {
        actionsBounds = Rectangle.Empty;
        detailsRect = new Rectangle(pad - S(6), learningDetailsTop, details.Width, buttonHeight);
        baselineRect = Rectangle.Empty;
        y += pad;
      } else {
        y += S(16);
        actionsBounds = new Rectangle(0, y, width, S(12) + buttonHeight + pad);
        int buttonY = y + S(12);
        detailsRect = new Rectangle(width - pad - details.Width + S(6), buttonY, details.Width, buttonHeight);
        int baselineWidth = Math.Min(baseline.Width, detailsRect.Left - pad - S(8));
        baselineRect = new Rectangle(pad, buttonY, baselineWidth, buttonHeight);
        if (!showBaseline)
          detailsRect.X = pad - S(6);
        y = actionsBounds.Bottom;
      }

      if (!Learning) {
        Rectangle picker = new Rectangle(chartHeaderBounds.Right - pickerWidth, chartHeaderBounds.Top,
          pickerWidth, pickerHeight);
        if (bandPicker.Bounds != picker)
          bandPicker.Bounds = picker;
      }
      if (baselineButton.Bounds != baselineRect)
        baselineButton.Bounds = baselineRect;
      if (detailsButton.Bounds != detailsRect)
        detailsButton.Bounds = detailsRect;

      layoutWidth = width;
      layoutHeight = y;
      return y;
    }

    private List<(CoolingFinding?, string, Color)> SentenceLines() {
      return sentences;
    }

    /// <summary>What is left to learn, in a sentence: under the reading of a learning module.</summary>
    private static string LearningStatus(ComponentHealth c) {
      int left = c.Learning.RequiredDays - c.Learning.BaselineDays;
      string text = c.Learning.BaselineDays == 0
        ? Tr("Nothing steady recorded yet. Keep using the PC as usual.")
        : TrN(left, "About {0} more day of normal use until the baseline is complete.",
          "About {0} more days of normal use until the baseline is complete.");
      bool heavyMissing = (c.Kind == CoolingComponentKind.Cpu || c.Kind == CoolingComponentKind.Gpu) &&
        c.Band(LoadBand.Heavy).BaselineDays == 0;
      if (heavyMissing)
        text += " " + Tr("Heavy load needs a game or a benchmark.");
      return text;
    }

    private int HeaderHeight {
      get {
        EnsureFonts();
        return titleFont!.Height + S(2) + captionFont!.Height;
      }
    }

    // ---- painting -------------------------------------------------------------------

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      if (component == null)
        return;
      if (layoutWidth != Width)
        MeasureHeight(Width);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.Half;

      RectangleF surface = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      using (GraphicsPath path = Theme.RoundedRect(surface, S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(theme.Surface), path);
        Color frame = highlighted ? Theme.Blend(theme.Surface, theme.Text, 0.55f) : theme.Border;
        g.DrawPath(PaintCache.Pen(frame, Math.Max(1f, highlighted ? S(1.5f) : S(1))), path);
      }

      Rectangle clip = e.ClipRectangle;
      DrawHeader(g);
      if (clip.IntersectsWith(heroBounds))
        DrawHero(g);
      if (clip.IntersectsWith(tableBounds)) {
        if (Learning)
          DrawProgressTable(g, tableBounds);
        else
          DrawBandTable(g, tableBounds);
      }
      if (!chartBounds.IsEmpty && clip.IntersectsWith(Rectangle.Union(chartHeaderBounds, chartBounds)))
        DrawChart(g);
      if (!statusBounds.IsEmpty && clip.IntersectsWith(statusBounds))
        TextRenderer.DrawText(g, status, bodyFont, statusBounds, theme.TextSecondary, WrapFlags);
      if (!sentencesBounds.IsEmpty && clip.IntersectsWith(sentencesBounds))
        DrawSentences(g);
      if (!detailsBounds.IsEmpty && clip.IntersectsWith(detailsBounds))
        DrawDetails(g, detailsBounds);
      if (!actionsBounds.IsEmpty)
        Rule(g, actionsBounds.Top);
    }

    private void Rule(Graphics g, int y) {
      float ry = y + 0.5f;
      g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), S(1), ry, Width - S(1) - 1, ry);
    }

    private void Write(Graphics g, string text, Font font, Rectangle bounds, Color color,
      TextFormatFlags extra = TextFormatFlags.Default) {
      TextRenderer.DrawText(g, text, font, bounds, color, Flags | TextFormatFlags.EndEllipsis | extra);
    }

    private void TextRight(Graphics g, string text, Font font, int right, int y, Color color) {
      Size size = Measure(text, font);
      TextRenderer.DrawText(g, text, font, new Point(right - size.Width, y), color, Flags);
    }

    private void DrawHeader(Graphics g) {
      ComponentHealth c = component!;
      int pad = S(Theme.ModulePadding);
      int x = pad, y = pad;

      // Verdict lamp on the right: a hairline box in the state colour.
      string word = Theme.Caption(HealthText.Verdict(c.Verdict));
      Size wordSize = Measure(word, lampFont!);
      int dot = S(6);
      Color tint = StateColor(c.Verdict);
      Rectangle lamp = new Rectangle(Width - pad - (S(8) + dot + S(7) + wordSize.Width + S(9)), y,
        S(8) + dot + S(7) + wordSize.Width + S(9), lampFont!.Height + S(8));
      using (GraphicsPath path = Theme.RoundedRect(lamp, S(Theme.RadiusSmall))) {
        g.FillPath(PaintCache.Brush(Theme.Blend(theme.Surface, tint, theme.IsDark ? 0.10f : 0.07f)), path);
        g.DrawPath(PaintCache.Pen(Theme.Blend(theme.Surface, tint, 0.55f), Math.Max(1f, S(1))), path);
      }
      g.FillRectangle(PaintCache.Brush(tint), lamp.Left + S(8), lamp.Top + (lamp.Height - dot) / 2, dot, dot);
      TextRenderer.DrawText(g, word, lampFont, new Point(lamp.Left + S(8) + dot + S(7),
        lamp.Top + (lamp.Height - wordSize.Height) / 2),
        c.Verdict == CoolingVerdict.Learning ? theme.TextSecondary
          : Theme.Blend(tint, theme.Text, theme.IsDark ? 0.25f : 0.35f), Flags);

      // Code box, name, and what is followed.
      string badge = HealthText.Badge(c.Kind);
      Size badgeText = Measure(badge, badgeFont!);
      int badgeWidth = Math.Max(S(30), badgeText.Width + S(10));
      Rectangle box = new Rectangle(x, y + S(1), badgeWidth, S(18));
      using (GraphicsPath path = Theme.RoundedRect(box, S(Theme.RadiusSmall)))
        g.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, S(1))), path);
      TextRenderer.DrawText(g, badge, badgeFont, box, theme.TextSecondary,
        Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
      int titleX = x + badgeWidth + S(10);
      int efficiencyLeft = DrawEfficiencyBadge(g, lamp.Left - S(8), lamp.Top, lamp.Height, titleX + S(150));
      int titleWidth = Math.Max(S(40), efficiencyLeft - S(12) - titleX);
      Write(g, c.Name, titleFont!, new Rectangle(titleX, y - S(2), titleWidth, titleFont!.Height), theme.Text);
      string subtitle = c.HardwareName.Length > 0 && c.HardwareName != c.Name
        ? c.HardwareName + "  ·  " + c.SensorName : c.SensorName;
      Write(g, Theme.Caption(subtitle), captionFont!,
        new Rectangle(titleX, y - S(2) + titleFont.Height + S(2), titleWidth, captionFont!.Height), theme.TextTertiary);
    }

    private Color HeroColor() {
      if (hero.Improved)
        return theme.Signal;
      switch (hero.Verdict) {
        case CoolingVerdict.Worse: return theme.Hot;
        case CoolingVerdict.Watch: return theme.Warm;
        default: return theme.Text;
      }
    }

    private void DrawHero(Graphics g) {
      Rectangle b = heroBounds;
      Size number = Measure(hero.Number, heroFont!);
      TextRenderer.DrawText(g, hero.Number, heroFont, new Point(b.Left - S(1), b.Top), HeroColor(), Flags);
      if (hero.Unit.Length > 0) {
        float baseline = b.Top + Theme.Ascent(heroFont!);
        TextRenderer.DrawText(g, hero.Unit, unitFont, new Point(b.Left + number.Width + S(4),
          (int)Math.Round(baseline - Theme.Ascent(unitFont!))), theme.TextTertiary, Flags);
      }
      Write(g, Theme.Caption(hero.Caption), captionFont!,
        new Rectangle(b.Left, b.Top + heroFont!.Height - S(2), b.Width, captionFont!.Height), theme.TextTertiary);
    }

    // ---- the band table ---------------------------------------------------------------

    private struct Columns {
      public int Label, Baseline, Now, Change, MeterLeft, MeterRight;
    }

    private Columns ColumnsFor(Rectangle t) {
      int meter = Math.Min(S(72), (int)(t.Width * 0.2));
      Columns c;
      c.Label = t.Left;
      c.MeterRight = t.Right;
      c.MeterLeft = t.Right - meter;
      c.Change = c.MeterLeft - S(14);
      int span = c.Change - t.Left;
      c.Now = t.Left + (int)(span * 0.72);
      c.Baseline = t.Left + (int)(span * 0.46);
      return c;
    }

    private void DrawTableHead(Graphics g, Rectangle t, params (string Text, int Right)[] columns) {
      int y = t.Top;
      Write(g, Tr("LOAD"), captionFont!, new Rectangle(t.Left, y, S(80), captionFont!.Height), theme.TextTertiary);
      foreach ((string text, int right) in columns)
        TextRight(g, Theme.Caption(text), captionFont, right, y, theme.TextTertiary);
      Rule(g, t.Top + captionFont.Height + S(6), t.Left, t.Right);
    }

    private void Rule(Graphics g, int y, int left, int right) {
      float ry = y + 0.5f;
      g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), left, ry, right, ry);
    }

    private string Over() {
      CoolingReference reference = component!.Band(LoadBand.Idle).Reference;
      string over = HealthText.Over(reference);
      return over.Length == 0 ? "" : over;
    }

    private void DrawBandTable(Graphics g, Rectangle t) {
      ComponentHealth c = component!;
      Columns col = ColumnsFor(t);
      string versus = c.Learning.FromUser ? Tr("New baseline") : Tr("First week");
      DrawTableHead(g, t, (versus, col.Baseline), (Tr("Now"), col.Now), (TrC("column", "Change"), col.MeterRight));
      int y = t.Top + captionFont!.Height + S(10);
      int row = RowHeight;
      for (int i = 0; i < 4; i++) {
        CoolingBandHealth band = c.Bands[i];
        int textY = y + (row - valueFont!.Height) / 2;
        int labelY = y + (row - rowFont!.Height) / 2;
        if (i > 0)
          Rule(g, y, t.Left, t.Right);
        // A band with a problem of any kind gets a lamp by its name.
        int labelX = col.Label;
        if (band.Verdict >= CoolingVerdict.Watch) {
          int dot = S(6);
          g.FillRectangle(PaintCache.Brush(band.Verdict == CoolingVerdict.Worse ? theme.Hot : theme.Warm),
            labelX, labelY + (rowFont.Height - dot) / 2 + S(1), dot, dot);
          labelX += S(12);
        }
        Write(g, HealthText.BandNames[i], rowFont, new Rectangle(labelX, labelY, col.Baseline - labelX - S(60),
          rowFont.Height), band.Verdict >= CoolingVerdict.Watch ? theme.Text : theme.TextSecondary);
        bool hasBaseline = !double.IsNaN(band.BaselineRise);
        bool hasRecent = !double.IsNaN(band.RecentRise);
        TextRight(g, hasBaseline ? HealthText.Level(band.BaselineRise, band.Reference, fahrenheit) : "—",
          valueFont, col.Baseline, textY, hasBaseline ? theme.TextSecondary : theme.TextTertiary);
        TextRight(g, hasRecent ? HealthText.Level(band.RecentRise, band.Reference, fahrenheit) : "—",
          valueFont, col.Now, textY, hasRecent ? theme.Text : theme.TextTertiary);
        if (hasBaseline && hasRecent) {
          // The change of the shown (rounded) values, so the row adds up.
          double unitScale = fahrenheit ? 1.8 : 1;
          double shown = HealthText.ShownChange(band, fahrenheit);
          // Colour only when this band's temperature itself is the problem.
          CoolingVerdict rise = RiseVerdict((LoadBand)i);
          Color state = rise == CoolingVerdict.Worse ? theme.Hot
            : rise == CoolingVerdict.Watch ? theme.Warm : theme.Signal;
          Color text = rise >= CoolingVerdict.Watch ? state : theme.Text;
          TextRight(g, HealthText.Signed(shown) + (fahrenheit ? " °F" : " °C"), valueFont, col.Change, textY, text);
          double magnitude = Math.Abs(shown) < 1 ? 0 : Math.Abs(shown / unitScale) / ChangeScale;
          DrawMeter(g, new Rectangle(col.MeterLeft, y + (row - S(10)) / 2, col.MeterRight - col.MeterLeft, S(10)),
            Math.Min(1, magnitude), ChangeSegments, state);
        } else {
          string learning = band.BaselineDays < band.RequiredBaselineDays
            ? Tr("learning") + "  ·  " + string.Format(System.Globalization.CultureInfo.CurrentCulture,
              TrNFormat(band.RequiredBaselineDays, "{0} of {1} day", "{0} of {1} days"), band.BaselineDays, band.RequiredBaselineDays)
            : Tr("no recent days");
          TextRight(g, learning, rowFont, col.MeterRight, labelY, theme.TextTertiary);
        }
        y += row;
      }
    }

    /// <summary>The verdict of a band's temperature above room alone (not its fan or hot spot).</summary>
    private CoolingVerdict RiseVerdict(LoadBand band) {
      CoolingVerdict verdict = CoolingVerdict.Good;
      foreach (CoolingFinding f in component!.Findings)
        if (f.Band == band && f.Metric == CoolingMetric.TemperatureRise &&
          (f.Kind == CoolingFindingKind.Worse || f.Kind == CoolingFindingKind.Watch) && f.Verdict > verdict)
          verdict = f.Verdict;
      return verdict;
    }

    /// <summary>Before the first baseline: how many days each band has, and how much steady time.</summary>
    private void DrawProgressTable(Graphics g, Rectangle t) {
      ComponentHealth c = component!;
      int timeRight = t.Right;
      int daysRight = t.Right - Math.Max(S(90), (int)(t.Width * 0.18));
      int meterLeft = t.Left + Math.Max(S(90), (int)(t.Width * 0.2));
      int meterRight = Math.Min(meterLeft + S(200), daysRight - S(90));
      DrawTableHead(g, t, (Tr("Days learned"), daysRight), (Tr("Steady time"), timeRight));
      int y = t.Top + captionFont!.Height + S(10);
      int row = RowHeight;
      for (int i = 0; i < 4; i++) {
        CoolingBandHealth band = c.Bands[i];
        if (i > 0)
          Rule(g, y, t.Left, t.Right);
        int labelY = y + (row - rowFont!.Height) / 2;
        int textY = y + (row - valueFont!.Height) / 2;
        Write(g, HealthText.BandNames[i], rowFont, new Rectangle(t.Left, labelY, meterLeft - t.Left - S(8),
          rowFont.Height), theme.TextSecondary);
        int required = Math.Max(1, band.RequiredBaselineDays);
        DrawMeter(g, new Rectangle(meterLeft, y + (row - S(10)) / 2, meterRight - meterLeft, S(10)),
          Math.Min(1, band.BaselineDays / (double)required), required, theme.Signal);
        string days = TrF("{0} of {1}", band.BaselineDays.ToString(System.Globalization.CultureInfo.CurrentCulture),
          required.ToString(System.Globalization.CultureInfo.CurrentCulture));
        TextRight(g, days, valueFont, daysRight, textY, band.BaselineDays > 0 ? theme.Text : theme.TextTertiary);
        double hours = band.Baseline?.Hours ?? 0;
        TextRight(g, hours > 0 ? HealthText.Hours(hours) : "—", valueFont, timeRight, textY,
          hours > 0 ? theme.TextSecondary : theme.TextTertiary);
        y += row;
      }
    }

    /// <summary>A segmented meter: lit segments in the state colour, unlit sunken.</summary>
    private void DrawMeter(Graphics g, Rectangle bounds, double fraction, int segments, Color lit) {
      if (bounds.Width <= 0)
        return;
      float gap = Math.Max(1f, S(2));
      float width = (bounds.Width - gap * (segments - 1)) / segments;
      if (width < 1)
        return;
      int on = (int)Math.Round(Math.Max(0, Math.Min(1, fraction)) * segments);
      if (on == 0 && fraction > 0)
        on = 1;
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.None;
      for (int i = 0; i < segments; i++) {
        float x = bounds.Left + i * (width + gap);
        g.FillRectangle(PaintCache.Brush(i < on ? lit : theme.SurfaceSunken), x, bounds.Top, width, bounds.Height);
      }
      g.SmoothingMode = mode;
    }

    // ---- sentences ----------------------------------------------------------------------

    private void DrawSentences(Graphics g) {
      int x = sentencesBounds.Left;
      int y = sentencesTop;
      int width = sentencesBounds.Width - S(18);
      int dot = S(6);
      foreach ((CoolingFinding? f, string text, Color lamp) in SentenceLines()) {
        int height = WrapHeight(text, bodyFont!, width);
        g.FillRectangle(PaintCache.Brush(lamp), x, y + (bodyFont!.Height - dot) / 2 + S(1), dot, dot);
        TextRenderer.DrawText(g, text, bodyFont, new Rectangle(x + S(18), y, width, height),
          f == null && Learning ? theme.TextTertiary : theme.TextSecondary, WrapFlags);
        y += height + S(8);
      }
    }

    // ---- the trend ------------------------------------------------------------------------

    private void DrawChart(Graphics g) {
      ComponentHealth c = component!;
      CoolingBandHealth band = c.Band(chartBand);
      bool ambient = report != null && report.AmbientKnown;
      Rectangle head = chartHeaderBounds;
      int room = Math.Max(S(40), bandPicker.Left - head.Left - S(12));
      string what = Tr("Weekly");
      foreach (string candidate in ambient
        ? new[] { Tr("Weekly") + "  ·  " + Tr("above room temperature"), Tr("Weekly") + "  ·  " + Tr("above room") }
        : new[] { Tr("Weekly") + "  ·  " + Tr("temperature") }) {
        if (Measure(Theme.Caption(candidate), captionFont!).Width <= room) {
          what = candidate;
          break;
        }
      }
      Write(g, Theme.Caption(what), captionFont!,
        new Rectangle(head.Left, head.Top + (head.Height - captionFont!.Height) / 2, room, captionFont.Height),
        theme.TextTertiary);

      IReadOnlyList<CoolingTrendPoint> weeks = c.Trends.Count > (int)chartBand
        ? c.Trends[(int)chartBand].Weeks : Array.Empty<CoolingTrendPoint>();
      List<(DateTime Week, double Value)> points = new List<(DateTime, double)>();
      foreach (CoolingTrendPoint p in weeks) {
        double v = ambient ? p.MeanRise : p.MeanTemperature;
        if (!double.IsNaN(v))
          points.Add((p.WeekStart, v));
      }
      double baseline = ambient ? band.Baseline?.MeanRise ?? double.NaN : band.Baseline?.MeanTemperature ?? double.NaN;

      // Axis labels need room on the left and at the bottom.
      Rectangle area = chartBounds;
      int axisWidth = Measure("100°", axisFont!).Width + S(8);
      Rectangle plot = Rectangle.FromLTRB(area.Left + axisWidth, area.Top + S(14), area.Right - S(4),
        area.Bottom - axisFont!.Height - S(8));

      if (points.Count == 0) {
        using (GraphicsPath frame = Theme.RoundedRect(new RectangleF(area.Left + 0.5f, area.Top + 0.5f,
          area.Width - 1, area.Height - 1), S(Theme.RadiusSmall)))
          g.FillPath(PaintCache.Brush(Theme.Blend(theme.Surface, theme.SurfaceSunken, 0.45f)), frame);
        string empty = TrF("No steady weeks in {0} use yet", HealthText.Band(chartBand).ToLowerInvariant());
        TextRenderer.DrawText(g, empty, rowFont, area, theme.TextTertiary,
          Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        return;
      }

      // Time: from the first week to the last, at least eight weeks wide.
      DateTime last = points[points.Count - 1].Week.AddDays(7);
      DateTime first = points[0].Week;
      if ((last - first).TotalDays < 56)
        first = last.AddDays(-56);
      double span = (last - first).TotalDays;
      float X(DateTime date) {
        return plot.Left + (float)((date - first).TotalDays / span) * plot.Width;
      }

      // Values: around the data and the baseline, never narrower than the
      // noise of weekly means (8 °C), on round steps.
      double scale = fahrenheit ? 1.8 : 1;
      double offset = fahrenheit && !ambient ? 32 : 0;
      double min = double.MaxValue, max = double.MinValue;
      foreach ((DateTime _, double v) in points) {
        min = Math.Min(min, v);
        max = Math.Max(max, v);
      }
      if (!double.IsNaN(baseline)) {
        min = Math.Min(min, baseline);
        max = Math.Max(max, baseline);
      }
      min = min * scale + offset;
      max = max * scale + offset;
      double floor = 8 * scale;
      if (max - min < floor) {
        double mid = (max + min) / 2;
        min = mid - floor / 2;
        max = mid + floor / 2;
      }
      double step = NiceStep((max - min) / 3);
      double low = Math.Floor(min / step) * step, high = Math.Ceiling(max / step) * step;
      if (high - low < step * 2)
        high = low + step * 2;
      float Y(double celsius) {
        double v = celsius * scale + offset;
        return plot.Bottom - (float)((v - low) / (high - low)) * plot.Height;
      }

      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.None;
      Color guide = Theme.Blend(theme.Surface, theme.Border, theme.IsDark ? 0.9f : 0.8f);
      string unit = fahrenheit ? "°" : "°";
      for (double v = low; v <= high + step / 2; v += step) {
        int y = (int)Math.Round(plot.Bottom - (v - low) / (high - low) * plot.Height);
        g.DrawLine(PaintCache.Pen(guide, Math.Max(1f, S(1))), plot.Left, y, plot.Right, y);
        string label = HealthText.Whole(v) + unit;
        Size size = Measure(label, axisFont);
        TextRenderer.DrawText(g, label, axisFont, new Point(plot.Left - S(8) - size.Width, y - size.Height / 2),
          theme.TextTertiary, Flags);
      }

      // The weeks the baseline was learned, shaded.
      DateTime baselineStart = c.Learning.BaselineStart;
      if (baselineStart > DateTime.MinValue) {
        float bx0 = Math.Max(plot.Left, X(baselineStart));
        float bx1 = Math.Min(plot.Right, X(baselineStart.AddDays(c.Learning.RequiredDays)));
        if (bx1 > bx0 + 1)
          g.FillRectangle(PaintCache.Brush(Color.FromArgb(theme.IsDark ? 34 : 60, theme.SurfaceSunken)),
            bx0, plot.Top, bx1 - bx0, plot.Height);
      }

      // Month ticks.
      DateTime month = new DateTime(first.Year, first.Month, 1).AddMonths(1);
      float lastLabelRight = float.MinValue;
      while (month < last) {
        float x = X(month);
        string label = Theme.Caption(month.ToString(month.Month == 1 ? "MMM yyyy" : "MMM",
          EnergyText.DateCulture));
        Size size = Measure(label, axisFont);
        g.DrawLine(PaintCache.Pen(guide, Math.Max(1f, S(1))), (int)x, plot.Bottom, (int)x, plot.Bottom + S(4));
        if (x - size.Width / 2f > lastLabelRight + S(10) && x + size.Width / 2f <= area.Right) {
          TextRenderer.DrawText(g, label, axisFont, new Point((int)(x - size.Width / 2f), plot.Bottom + S(6)),
            theme.TextTertiary, Flags);
          lastLabelRight = x + size.Width / 2f;
        }
        month = month.AddMonths(1);
      }
      g.SmoothingMode = mode;

      // New baselines the user started (after cleaning, for example).
      if (report != null) {
        foreach (CoolingEvent ev in report.Events) {
          if (ev.Kind != CoolingEventKind.BaselineReset || (ev.ComponentId != null && ev.ComponentId != c.Id))
            continue;
          float x = X(ev.LocalDate.AddDays(1));
          if (x < plot.Left || x > plot.Right)
            continue;
          using (Pen pen = new Pen(theme.TextTertiary, Math.Max(1f, S(1))) { DashPattern = new[] { 2f, 3f } })
            g.DrawLine(pen, x, plot.Top - S(10), x, plot.Bottom);
          string label = Theme.Caption(string.IsNullOrEmpty(ev.Note) ? Tr("New baseline") : ev.Note!);
          Size size = Measure(label, axisFont);
          int lx = (int)x + S(4);
          if (lx + size.Width > plot.Right)
            lx = (int)x - S(4) - size.Width;
          TextRenderer.DrawText(g, label, axisFont, new Point(lx, plot.Top - S(14)), theme.TextSecondary, Flags);
        }
      }

      // The baseline level.
      if (!double.IsNaN(baseline)) {
        float y = Y(baseline);
        using (Pen pen = new Pen(Theme.Blend(theme.Surface, theme.TextSecondary, 0.8f), Math.Max(1f, S(1))) {
          DashPattern = new[] { 4f, 3f }
        })
          g.DrawLine(pen, plot.Left, y, plot.Right, y);
      }

      // The weekly line, in the band's state colour.
      Color color = band.Verdict == CoolingVerdict.Worse ? theme.Hot
        : band.Verdict == CoolingVerdict.Watch ? theme.Warm : theme.Signal;
      PointF[] line = new PointF[points.Count];
      for (int i = 0; i < points.Count; i++)
        line[i] = new PointF(X(points[i].Week.AddDays(3.5)), Y(points[i].Value));
      using (Pen pen = new Pen(color, S(1.75f)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round }) {
        if (line.Length > 1)
          g.DrawLines(pen, line);
      }
      float r = S(2f);
      for (int i = 0; i < line.Length - 1; i++)
        g.FillEllipse(PaintCache.Brush(color), line[i].X - r, line[i].Y - r, 2 * r, 2 * r);
      PointF end = line[line.Length - 1];
      float dot = S(3.5f), ring = dot + S(1.5f);
      g.FillEllipse(PaintCache.Brush(theme.Surface), end.X - ring, end.Y - ring, ring * 2, ring * 2);
      g.FillEllipse(PaintCache.Brush(color), end.X - dot, end.Y - dot, dot * 2, dot * 2);

      // The baseline's name on top, on the side away from the line's start.
      if (!double.IsNaN(baseline)) {
        float y = Y(baseline);
        string label = Theme.Caption(c.Learning.FromUser ? Tr("New baseline") : Tr("Baseline"));
        Size size = Measure(label, axisFont);
        bool above = line[0].Y > y || line[0].X > plot.Left + size.Width + S(16);
        Rectangle tag = new Rectangle(plot.Left + S(2), above ? (int)y - size.Height - S(3) : (int)y + S(3),
          size.Width + S(6), size.Height + S(1));
        g.FillRectangle(PaintCache.Brush(theme.Surface), tag);
        TextRenderer.DrawText(g, label, axisFont, new Point(tag.Left + S(3), tag.Top), theme.TextTertiary, Flags);
      }
    }

    private static double NiceStep(double raw) {
      foreach (double step in new[] { 1.0, 2, 2.5, 5, 10, 20, 25, 50 })
        if (step >= raw)
          return step;
      return 100;
    }

    // ---- details ----------------------------------------------------------------------------

    private List<(string Label, string Value)> DetailFacts() {
      ComponentHealth c = component!;
      List<(string, string)> facts = new List<(string, string)>();
      facts.Add((Tr("Temperature"), c.SensorName + (c.HardwareName.Length > 0 ? "  ·  " + c.HardwareName : "")));
      if (!string.IsNullOrEmpty(c.SecondaryName))
        facts.Add((Tr("Hot spot"), c.SecondaryName!));
      if (!string.IsNullOrEmpty(c.FanName))
        facts.Add((Tr("Fan"), c.FanName!));
      CoolingReference reference = c.Band(LoadBand.Idle).Reference;
      string room = report != null && report.AmbientKnown
        ? report.AmbientSensorName ?? Tr("Motherboard sensor")
        : reference == CoolingReference.OtherComponents ? Tr("Not measured; compared with the other parts' idle temperatures")
        : Tr("Not measured; absolute temperatures with wider margins");
      facts.Add((Tr("Room temperature"), room));
      facts.Add((Tr("Baseline"), c.Learning.FromUser
        ? TrF("Set by you, from {0}", HealthText.Date(c.Learning.BaselineStart))
        : TrF("First week, from {0}", HealthText.Date(c.Learning.BaselineStart))));
      facts.Add((Tr("Data since"), HealthText.Date(c.FirstSeen) + "  ·  " + TrN(c.DaysRecorded, "{0} day", "{0} days")));
      return facts;
    }

    private int DetailsHeight(int width) {
      EnsureFonts();
      int table = captionFont!.Height + S(10) + 4 * RowHeight;
      int facts = DetailFacts().Count;
      int columns = width >= S(560) ? 2 : 1;
      int factRows = (facts + columns - 1) / columns;
      return S(4) + captionFont.Height + S(10) + table + S(18) + factRows * (captionFont.Height + S(2) + rowFont!.Height + S(10)) +
        RenderEfficiency(null, 0, 0, width);
    }

    private void DrawDetails(Graphics g, Rectangle b) {
      ComponentHealth c = component!;
      Rule(g, b.Top - S(10), b.Left, b.Right);
      int y = b.Top + S(4);
      Write(g, Tr("DETAILS FOR ENTHUSIASTS"), captionFont!, new Rectangle(b.Left, y, b.Width, captionFont!.Height),
        theme.TextSecondary);
      y += captionFont.Height + S(10);

      // Per band: °C per W over idle, fan speed, days and steady hours.
      Rectangle t = new Rectangle(b.Left, y, b.Width, captionFont.Height + S(10) + 4 * RowHeight);
      int[] rights = {
        t.Left + (int)(t.Width * 0.40), t.Left + (int)(t.Width * 0.62), t.Left + (int)(t.Width * 0.82), t.Right
      };
      DrawTableHead(g, t, (Tr("°C/W  base → now"), rights[0]), (Tr("Fan RPM  base → now"), rights[1]),
        (Tr("Days  base · recent"), rights[2]), (Tr("Steady hours"), rights[3]));
      int ry = t.Top + captionFont.Height + S(10);
      for (int i = 0; i < 4; i++) {
        CoolingBandHealth band = c.Bands[i];
        if (i > 0)
          Rule(g, ry, t.Left, t.Right);
        int labelY = ry + (RowHeight - rowFont!.Height) / 2;
        int textY = ry + (RowHeight - valueFont!.Height) / 2;
        Write(g, HealthText.BandNames[i], rowFont, new Rectangle(t.Left, labelY, S(80), rowFont.Height),
          theme.TextSecondary);
        string perWatt = double.IsNaN(band.BaselineResistance) && double.IsNaN(band.RecentResistance) ? "—"
          : PerWatt(band.BaselineResistance) + " → " + PerWatt(band.RecentResistance);
        string fan = double.IsNaN(band.BaselineFanRpm) && double.IsNaN(band.RecentFanRpm) ? "—"
          : Rpm(band.BaselineFanRpm) + " → " + Rpm(band.RecentFanRpm);
        string days = band.BaselineDays.ToString(System.Globalization.CultureInfo.CurrentCulture) + " · " +
          band.RecentDays.ToString(System.Globalization.CultureInfo.CurrentCulture);
        double hours = (band.Baseline?.Hours ?? 0) + (band.Recent?.Hours ?? 0);
        TextRight(g, perWatt, valueFont, rights[0], textY, perWatt == "—" ? theme.TextTertiary : theme.Text);
        TextRight(g, fan, valueFont, rights[1], textY, fan == "—" ? theme.TextTertiary : theme.Text);
        TextRight(g, days, valueFont, rights[2], textY, theme.TextSecondary);
        TextRight(g, hours > 0 ? HealthText.Hours(hours) : "—", valueFont, rights[3], textY, theme.TextSecondary);
        ry += RowHeight;
      }

      // Facts in one or two columns.
      y = t.Bottom + S(18);
      List<(string Label, string Value)> facts = DetailFacts();
      int columns = b.Width >= S(560) ? 2 : 1;
      int gap = S(24);
      int columnWidth = (b.Width - gap * (columns - 1)) / columns;
      int rowHeight = captionFont.Height + S(2) + rowFont!.Height + S(10);
      for (int i = 0; i < facts.Count; i++) {
        int column = i % columns, rowIndex = i / columns;
        int x = b.Left + column * (columnWidth + gap);
        int fy = y + rowIndex * rowHeight;
        Write(g, Theme.Caption(facts[i].Label), captionFont, new Rectangle(x, fy, columnWidth, captionFont.Height),
          theme.TextTertiary);
        Write(g, facts[i].Value, rowFont, new Rectangle(x, fy + captionFont.Height + S(2), columnWidth, rowFont.Height),
          theme.Text);
      }
      RenderEfficiency(g, b.Left, y + (facts.Count + columns - 1) / columns * rowHeight, b.Width);
    }

    private static string PerWatt(double value) {
      return double.IsNaN(value) ? "—" : value.ToString("0.000", System.Globalization.CultureInfo.CurrentCulture);
    }

    private static string Rpm(double value) {
      return double.IsNaN(value) ? "—" : value.ToString("#,0", System.Globalization.CultureInfo.CurrentCulture);
    }
  }
}
