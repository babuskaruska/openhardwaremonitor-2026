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
using OpenHardwareMonitor.Hardware.Reports;

namespace OpenHardwareMonitor.GUI.Modern {

  // ---- shared pieces -----------------------------------------------------------------------

  /// <summary>A sentence after a lamp on a tinted, hairlined strip: the privacy note, a result line.</summary>
  internal sealed class NoteStrip : Control {

    private const TextFormatFlags Wrap = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;

    private readonly Theme theme;
    private string title, text;
    private Color tint;
    private int fontDpi;
    private Font? titleFont, bodyFont;

    public NoteStrip(Theme theme, string title, string text, Color tint) {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
        ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      this.theme = theme;
      this.title = title;
      this.text = text;
      this.tint = tint;
      BackColor = theme.Background;
      AccessibleRole = AccessibleRole.StaticText;
      AccessibleName = title;
      AccessibleDescription = text;
    }

    public void Set(string newTitle, string newText, Color newTint) {
      title = newTitle;
      text = newText;
      tint = newTint;
      AccessibleName = newTitle;
      AccessibleDescription = newText;
      Invalidate();
    }

    private float S(float v) => v * DeviceDpi / 96f;

    private void EnsureFonts() {
      if (titleFont != null && fontDpi == DeviceDpi)
        return;
      titleFont?.Dispose();
      bodyFont?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 9.5f, FontStyle.Regular, fontDpi);
      bodyFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, fontDpi);
    }

    private int TextWidth(int width) => Math.Max(20, (int)(width - S(14) * 2 - S(16)));

    public int MeasureHeight(int width) {
      EnsureFonts();
      int body = TextRenderer.MeasureText(text, bodyFont!, new Size(TextWidth(width), int.MaxValue), Wrap).Height;
      return (int)Math.Ceiling(S(12) + titleFont!.Height + S(3) + body + S(12));
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using (GraphicsPath path = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(Theme.Blend(theme.Background, tint, theme.IsDark ? 0.09f : 0.06f)), path);
        g.DrawPath(PaintCache.Pen(Theme.Blend(theme.Background, tint, 0.45f), Math.Max(1f, S(1))), path);
      }
      float dot = S(6);
      float x = S(14), y = S(12);
      g.FillRectangle(PaintCache.Brush(tint), x, y + (titleFont!.Height - dot) / 2, dot, dot);
      float tx = x + S(16);
      TextRenderer.DrawText(g, title, titleFont, new Point((int)tx, (int)y), theme.Text, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
      y += titleFont.Height + S(3);
      TextRenderer.DrawText(g, text, bodyFont!, new Rectangle((int)tx, (int)y, TextWidth(Width), Height), theme.TextSecondary, Wrap);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        titleFont?.Dispose();
        bodyFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }

  // ---- Help verify your hardware -----------------------------------------------------------

  /// <summary>A caption and a segmented meter: the sensor sample's progress.</summary>
  internal sealed class SampleProgress : Control {

    private readonly Theme theme;
    private string caption = "";
    private double fraction;
    private int fontDpi;
    private Font? captionFont;

    public SampleProgress(Theme theme) {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
        ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      this.theme = theme;
      BackColor = theme.Background;
      AccessibleRole = AccessibleRole.ProgressBar;
    }

    public void Set(string text, double value) {
      caption = text;
      fraction = Math.Max(0, Math.Min(1, value));
      AccessibleName = text;
      Invalidate();
    }

    private float S(float v) => v * DeviceDpi / 96f;

    private void EnsureFonts() {
      if (captionFont != null && fontDpi == DeviceDpi)
        return;
      captionFont?.Dispose();
      fontDpi = DeviceDpi;
      captionFont = Theme.CaptionFont(fontDpi, 7.5f);
    }

    public int MeasureHeight(int width) {
      EnsureFonts();
      return (int)Math.Ceiling(captionFont!.Height + S(8) + S(8));
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      TextRenderer.DrawText(g, Theme.Caption(caption), captionFont!, new Point(0, 0), theme.TextTertiary,
        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
      int segments = 30;
      float gap = Math.Max(1f, S(2));
      float top = captionFont!.Height + S(8);
      float w = (Width - gap * (segments - 1)) / segments;
      int on = (int)Math.Round(fraction * segments);
      for (int i = 0; i < segments; i++)
        g.FillRectangle(PaintCache.Brush(i < on ? theme.Signal : theme.SurfaceSunken), i * (w + gap), top, w, S(8));
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        captionFont?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>The full report text, read-only, in a framed sunken well with a monospaced font.</summary>
  internal sealed class ReportTextView : Control {

    private readonly Theme theme;
    private readonly TextBox box;
    private int fontDpi;
    private Font? font;

    public ReportTextView(Theme theme) {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
        ControlStyles.ResizeRedraw, true);
      this.theme = theme;
      BackColor = theme.Background;
      box = new TextBox {
        Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Vertical, WordWrap = false,
        BackColor = theme.SurfaceSunken, ForeColor = theme.Text, TabStop = true
      };
      box.AccessibleName = Tr("Report text");
      Controls.Add(box);
    }

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text {
      get { return box.Text; }
      set { box.Text = (value ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n"); }
    }

    private float S(float v) => v * DeviceDpi / 96f;

    private void EnsureFont() {
      if (font != null && fontDpi == DeviceDpi)
        return;
      fontDpi = DeviceDpi;
      Font? old = font;
      font = Theme.CreateFont(Theme.MonoFamily, 8.5f, FontStyle.Regular, fontDpi);
      box.Font = font;
      old?.Dispose();
    }

    /// <summary>Tall enough for about 18 lines; the text scrolls inside.</summary>
    public int MeasureHeight(int width) {
      EnsureFont();
      return (int)Math.Ceiling(font!.Height * 18 + S(20));
    }

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      EnsureFont();
      int pad = (int)S(10);
      box.Bounds = new Rectangle(pad, pad, Math.Max(10, Width - 2 * pad + (int)S(4)), Math.Max(10, Height - 2 * pad));
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using (GraphicsPath path = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(theme.SurfaceSunken), path);
        g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), path);
      }
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        font?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>
  /// Help verify your hardware: what it is for, the privacy note, the sensor
  /// sample's progress, and the full report text once it is ready. Save,
  /// Copy and "Open a report on GitHub" act only when clicked; nothing is
  /// sent from here.
  /// </summary>
  internal sealed class VerifyHardwareDialog : BlockDialog {

    public static string Title => Tr("Help verify your hardware");

    private readonly NoteStrip privacy;
    private readonly SampleProgress progress;
    private readonly TextBlock intro;
    private readonly ReportTextView view;
    private readonly NoteStrip result;
    private readonly ModernButton openButton, saveButton, copyButton;
    private bool ready;

    public VerifyHardwareDialog(Theme theme)
      : base(theme, Title, Tr("Your report helps move hardware from \"recognised\" to \"verified on a real PC\" in OHM Bench's support list."), 720) {
      intro = new TextBlock(theme, TextBlock.Role.Body,
        Tr("OHM Bench reads every sensor for a minute and lists the lowest, average and highest value of each, with where it " +
        "comes from and what is missing per part, together with the parts, the sensor access and the app version."));
      Add(intro, w => intro.MeasureHeight(w));
      privacy = new NoteStrip(theme, Tr("Nothing leaves this PC on its own"),
        Tr("No serial numbers, user name or computer name are in the report, and network adapters are left out. Read it in full " +
        "below. Save keeps a copy; Open a report on GitHub fills in a new issue in your browser, which you check and post " +
        "yourself."), theme.Signal);
      Add(privacy, w => privacy.MeasureHeight(w), 12);
      progress = new SampleProgress(theme);
      Add(progress, w => progress.MeasureHeight(w), 16);
      view = new ReportTextView(theme);
      Add(view, w => view.MeasureHeight(w), 12);
      result = new NoteStrip(theme, "", "", theme.Accent) { Visible = false };
      Add(result, w => result.MeasureHeight(w), 12);
      openButton = AddButton("Open a report on GitHub", ButtonKind.Primary, () => OpenIssueRequested?.Invoke());
      saveButton = AddButton("Save…", ButtonKind.Secondary, () => SaveRequested?.Invoke());
      copyButton = AddButton("Copy", ButtonKind.Secondary, () => CopyRequested?.Invoke());
      AddButton("Close", ButtonKind.Subtle, Close);
      SetReady(false);
    }

    public Action? OpenIssueRequested { get; set; }
    public Action? SaveRequested { get; set; }
    public Action? CopyRequested { get; set; }

    public bool Ready => ready;

    private void SetReady(bool value) {
      ready = value;
      openButton.Enabled = value;
      saveButton.Enabled = value;
      copyButton.Enabled = value;
    }

    /// <summary>While sampling: the seconds done of the total; the first call also shows a preview of the text.</summary>
    public void ShowProgress(int seconds, int total, string preview) {
      int left = Math.Max(0, total - seconds);
      progress.Set(TrF("Reading every sensor for a minute  ·  {0} s left", left.ToString(CultureInfo.CurrentCulture)),
        total <= 0 ? 1 : seconds / (double)total);
      // The text is set once, so a reader's scroll position is not reset every second.
      if (view.Text.Length == 0)
        view.Text = preview;
    }

    /// <summary>The finished report.</summary>
    public void ShowReport(string text, int sensors, int parts) {
      progress.Set(TrF("Done  ·  {0} on {1}", TrN(sensors, "{0} sensor", "{0} sensors"),
        TrN(parts, "{0} part", "{0} parts")), 1);
      view.Text = text;
      SetReady(true);
      LayoutBlocks();
    }

    /// <summary>A line under the report after an action: where the file went, or what to do in the browser.</summary>
    public void ShowResult(string title, string text, bool problem = false) {
      result.Set(title, text, problem ? UiTheme.Warm : UiTheme.Signal);
      result.Visible = true;
      LayoutBlocks();
    }
  }

  // ---- Check my PC -------------------------------------------------------------------------

  /// <summary>The result at a glance: a lamp, the headline, a sentence and the three counts.</summary>
  internal sealed class PcCheckSummary : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
    private const TextFormatFlags Wrap = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;

    private readonly Theme theme;
    private readonly PcCheckResult result;
    private int fontDpi;
    private Font? headFont, bodyFont, countFont, captionFont;

    public PcCheckSummary(Theme theme, PcCheckResult result) {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
        ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      this.theme = theme;
      this.result = result;
      BackColor = theme.Background;
      AccessibleRole = AccessibleRole.StaticText;
      AccessibleName = result.Headline;
      AccessibleDescription = result.Subline;
    }

    private float S(float v) => v * DeviceDpi / 96f;

    private void EnsureFonts() {
      if (headFont != null && fontDpi == DeviceDpi)
        return;
      foreach (Font? f in new[] { headFont, bodyFont, countFont, captionFont })
        f?.Dispose();
      fontDpi = DeviceDpi;
      headFont = Theme.CreateFont(Theme.HeadingFamily, 14f, FontStyle.Regular, fontDpi);
      bodyFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, fontDpi);
      countFont = Theme.CreateFont(Theme.DisplayFamily, 20f, FontStyle.Regular, fontDpi);
      captionFont = Theme.CaptionFont(fontDpi, 7.5f);
    }

    internal static Color GroupColor(Theme theme, PcCheckGroup group, bool serious = false) {
      switch (group) {
        case PcCheckGroup.NeedsAttention: return serious ? theme.Hot : theme.Warm;
        case PcCheckGroup.Fine: return theme.Signal;
        default: return theme.TextTertiary;
      }
    }

    internal static string GroupTitle(PcCheckGroup group) {
      switch (group) {
        case PcCheckGroup.NeedsAttention: return Tr("Needs attention");
        case PcCheckGroup.Fine: return Tr("Fine");
        default: return Tr("Not measured");
      }
    }

    private Color Tint {
      get {
        int attention = result.Count(PcCheckGroup.NeedsAttention);
        return attention > 0 ? (result.AnySerious ? theme.Hot : theme.Warm)
          : result.Count(PcCheckGroup.Fine) > 0 ? theme.Signal : theme.TextTertiary;
      }
    }

    private bool Wide(int width) => width >= S(560);

    private float CountsWidth => S(96) * 3;

    public int MeasureHeight(int width) {
      return Render(null, width);
    }

    private int Render(Graphics? g, int width) {
      EnsureFonts();
      float pad = S(Theme.ModulePadding);
      bool wide = Wide(width);
      float textWidth = width - 2 * pad - S(18) - (wide ? CountsWidth + S(16) : 0);
      float y = pad;
      if (g != null) {
        float dot = S(10);
        g.FillRectangle(PaintCache.Brush(Tint), pad, y + (headFont!.Height - dot) / 2, dot, dot);
        TextRenderer.DrawText(g, result.Headline, headFont, new Rectangle((int)(pad + S(18)), (int)y, (int)textWidth, headFont.Height),
          theme.Text, Flags | TextFormatFlags.EndEllipsis);
      }
      y += headFont!.Height + S(4);
      int sub = TextRenderer.MeasureText(result.Subline, bodyFont!, new Size((int)Math.Max(20, textWidth), int.MaxValue), Wrap).Height;
      if (g != null)
        TextRenderer.DrawText(g, result.Subline, bodyFont!, new Rectangle((int)(pad + S(18)), (int)y, (int)textWidth, sub),
          theme.TextSecondary, Wrap);
      y += sub;
      float textBottom = y;
      // The counts: three small figures, to the right when wide, else below.
      float countHeight = countFont!.Height + S(2) + captionFont!.Height;
      float cy = wide ? pad : y + S(14);
      float cx = wide ? width - pad - CountsWidth : pad + S(18);
      if (g != null) {
        foreach (PcCheckGroup group in new[] { PcCheckGroup.NeedsAttention, PcCheckGroup.Fine, PcCheckGroup.NotMeasured }) {
          int n = result.Count(group);
          Color tint = n == 0 ? theme.TextTertiary : GroupColor(theme, group, group == PcCheckGroup.NeedsAttention && result.AnySerious);
          TextRenderer.DrawText(g, n.ToString(CultureInfo.CurrentCulture), countFont, new Point((int)cx, (int)cy),
            n == 0 ? theme.TextTertiary : theme.Text, Flags);
          float dot = S(6);
          float capY = cy + countFont.Height + S(2);
          g.FillRectangle(PaintCache.Brush(tint), cx, capY + (captionFont.Height - dot) / 2, dot, dot);
          TextRenderer.DrawText(g, Theme.Caption(GroupTitle(group)), captionFont, new Point((int)(cx + dot + S(6)), (int)capY),
            theme.TextTertiary, Flags);
          cx += S(96);
        }
      }
      float bottom = wide ? Math.Max(textBottom, pad + countHeight) : y + S(14) + countHeight;
      return (int)Math.Ceiling(bottom + pad);
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using (GraphicsPath path = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(theme.Surface), path);
        g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), path);
      }
      // A slim state edge on the left, like the lamp of a front panel.
      using (GraphicsPath edge = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, S(4), Height - 1f), S(2)))
        g.FillPath(PaintCache.Brush(Tint), edge);
      Render(g, Width);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        foreach (Font? f in new[] { headFont, bodyFont, countFont, captionFont })
          f?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>
  /// One group of the Check my PC result on a module surface: per item a
  /// lamp, the title with its confidence, the sentence, what it rests on,
  /// and a link to the page with the details.
  /// </summary>
  internal sealed class PcCheckList : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
    private const TextFormatFlags Wrap = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;

    private readonly Theme theme;
    private readonly PcCheckGroup group;
    private readonly List<PcCheckItem> items;
    private readonly List<(Rectangle Bounds, PcCheckItem Item)> links = new List<(Rectangle, PcCheckItem)>();
    private int fontDpi;
    private Font? headingFont, titleFont, bodyFont, evidenceFont, chipFont, linkFont;
    private int hover = -1;

    public PcCheckList(Theme theme, PcCheckGroup group, IEnumerable<PcCheckItem> items) {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
        ControlStyles.ResizeRedraw, true);
      this.theme = theme;
      this.group = group;
      this.items = new List<PcCheckItem>(items);
      BackColor = theme.Background;
      AccessibleRole = AccessibleRole.List;
      AccessibleName = PcCheckSummary.GroupTitle(group);
      TabStop = false;
    }

    /// <summary>A link was clicked.</summary>
    public event EventHandler<PcCheckItem>? LinkClicked;

    private float S(float v) => v * DeviceDpi / 96f;

    private void EnsureFonts() {
      if (titleFont != null && fontDpi == DeviceDpi)
        return;
      foreach (Font? f in new[] { headingFont, titleFont, bodyFont, evidenceFont, chipFont, linkFont })
        f?.Dispose();
      fontDpi = DeviceDpi;
      headingFont = Theme.CaptionFont(fontDpi, 8f);
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 10f, FontStyle.Regular, fontDpi);
      bodyFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, fontDpi);
      evidenceFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, fontDpi);
      chipFont = Theme.CaptionFont(fontDpi, 7f);
      linkFont = Theme.CreateFont(Theme.SemiboldFamily, 8.5f, FontStyle.Regular, fontDpi);
    }

    public int MeasureHeight(int width) => Render(null, width);

    private static string ConfidenceChip(PcCheckItem item) {
      if (item.Group == PcCheckGroup.NotMeasured)
        return "";
      string word = item.Confidence switch {
        Hardware.Reports.HealthConfidence.High => Tr("High confidence"),
        Hardware.Reports.HealthConfidence.Medium => Tr("Medium confidence"),
        Hardware.Reports.HealthConfidence.Low => Tr("Low confidence"),
        _ => ""
      };
      return word.Length == 0 ? "" : Theme.Caption(word);
    }

    private Color Dot(PcCheckItem item) {
      if (item.Group == PcCheckGroup.NeedsAttention)
        return item.Serious ? theme.Hot : item.Tentative ? Theme.Blend(theme.Surface, theme.Warm, 0.7f) : theme.Warm;
      return PcCheckSummary.GroupColor(theme, item.Group);
    }

    private int Render(Graphics? g, int width) {
      EnsureFonts();
      if (g == null)
        links.Clear();
      float y = 0;
      // The group's heading, above its module.
      string heading = Theme.Caption(PcCheckSummary.GroupTitle(group)) + "  ·  " + items.Count.ToString(CultureInfo.CurrentCulture);
      if (g != null) {
        float dot = S(6);
        g.FillRectangle(PaintCache.Brush(PcCheckSummary.GroupColor(theme, group, items.Exists(i => i.Serious))), 0,
          y + (headingFont!.Height - dot) / 2, dot, dot);
        TextRenderer.DrawText(g, heading, headingFont, new Point((int)S(14), (int)y), theme.TextSecondary, Flags);
      }
      y += headingFont!.Height + S(8);
      float moduleTop = y;
      float pad = S(Theme.ModulePadding);
      float left = pad + S(18);
      float textWidth = width - left - pad;
      if (g != null) {
        float height = Height - moduleTop;
        using (GraphicsPath path = Theme.RoundedRect(new RectangleF(0.5f, moduleTop + 0.5f, width - 1f, height - 1f), S(Theme.RadiusModule))) {
          g.FillPath(PaintCache.Brush(theme.Surface), path);
          g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), path);
        }
      }
      y += pad - S(12);
      for (int i = 0; i < items.Count; i++) {
        PcCheckItem item = items[i];
        if (i > 0 && g != null) {
          float ry = (float)Math.Round(y) + 0.5f;
          g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), pad, ry, width - pad, ry);
        }
        y += S(12);
        string chip = ConfidenceChip(item);
        Size chipSize = chip.Length > 0 ? TextRenderer.MeasureText(chip, chipFont!, Size.Empty, Flags) : Size.Empty;
        float chipWidth = chip.Length > 0 ? chipSize.Width + S(12) : 0;
        if (g != null) {
          float dot = S(8);
          g.FillEllipse(PaintCache.Brush(Dot(item)), pad, y + (titleFont!.Height - dot) / 2, dot, dot);
          TextRenderer.DrawText(g, item.Title, titleFont, new Rectangle((int)left, (int)y,
            (int)Math.Max(10, textWidth - chipWidth - S(10)), titleFont.Height), theme.Text, Flags | TextFormatFlags.EndEllipsis);
          if (chip.Length > 0) {
            RectangleF box = new RectangleF(width - pad - chipWidth, y + (titleFont.Height - (chipFont!.Height + S(6))) / 2,
              chipWidth, chipFont.Height + S(6));
            Color tint = item.Confidence == Hardware.Reports.HealthConfidence.Low ? theme.TextTertiary : theme.TextSecondary;
            using (GraphicsPath path = Theme.RoundedRect(box, S(Theme.RadiusSmall)))
              g.DrawPath(PaintCache.Pen(Theme.Blend(theme.Surface, tint, 0.5f), Math.Max(1f, S(1))), path);
            TextRenderer.DrawText(g, chip, chipFont, Rectangle.Round(box), tint,
              Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
          }
        }
        y += titleFont!.Height + S(3);
        int body = TextRenderer.MeasureText(item.Text, bodyFont!, new Size((int)Math.Max(20, textWidth), int.MaxValue), Wrap).Height;
        if (g != null)
          TextRenderer.DrawText(g, item.Text, bodyFont!, new Rectangle((int)left, (int)y, (int)textWidth, body), theme.TextSecondary, Wrap);
        y += body;
        string evidence = item.Evidence;
        if (item.Group == PcCheckGroup.NeedsAttention && item.Limits.Length > 0)
          evidence = evidence.Length > 0 ? evidence + " " + item.Limits : item.Limits;
        if (evidence.Length > 0) {
          y += S(4);
          int ev = TextRenderer.MeasureText(evidence, evidenceFont!, new Size((int)Math.Max(20, textWidth), int.MaxValue), Wrap).Height;
          if (g != null)
            TextRenderer.DrawText(g, evidence, evidenceFont!, new Rectangle((int)left, (int)y, (int)textWidth, ev), theme.TextTertiary, Wrap);
          y += ev;
        }
        string link = PcCheckItem.LinkText(item.Link);
        if (link.Length > 0) {
          y += S(6);
          string text = link + "  ›";
          Size size = TextRenderer.MeasureText(text, linkFont!, Size.Empty, Flags);
          Rectangle bounds = new Rectangle((int)left, (int)y, size.Width, size.Height);
          if (g == null)
            links.Add((Rectangle.Inflate(bounds, (int)S(4), (int)S(3)), item));
          else
            TextRenderer.DrawText(g, text, linkFont!, bounds.Location,
              hover >= 0 && hover < links.Count && links[hover].Item == item ? Theme.Blend(theme.Accent, theme.Text, 0.3f) : theme.Accent, Flags);
          y += size.Height;
        }
        y += S(12);
      }
      y += pad - S(12);
      return (int)Math.Ceiling(y);
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      Render(g, Width);
    }

    protected override void OnSizeChanged(EventArgs e) {
      base.OnSizeChanged(e);
      Render(null, Width);
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      int index = links.FindIndex(l => l.Bounds.Contains(e.Location));
      if (index != hover) {
        hover = index;
        Cursor = index >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
      }
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      if (hover >= 0) {
        hover = -1;
        Cursor = Cursors.Default;
        Invalidate();
      }
    }

    protected override void OnMouseClick(MouseEventArgs e) {
      base.OnMouseClick(e);
      if (e.Button != MouseButtons.Left)
        return;
      foreach ((Rectangle bounds, PcCheckItem item) in links)
        if (bounds.Contains(e.Location)) {
          LinkClicked?.Invoke(this, item);
          return;
        }
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        foreach (Font? f in new[] { headingFont, titleFont, bodyFont, evidenceFont, chipFont, linkFont })
          f?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>The Check my PC result sheet: the summary, then Needs attention, Fine and Not measured.</summary>
  internal sealed class PcCheckDialog : BlockDialog {

    public static string Title => Tr("Check my PC");

    public PcCheckDialog(Theme theme, PcCheckResult result)
      : base(theme, Title, Tr("A plain answer from what this PC has measured, with how sure each one is. Nothing leaves this PC."), 720) {
      PcCheckSummary summary = new PcCheckSummary(theme, result);
      Add(summary, w => summary.MeasureHeight(w));
      if (result.Reliability != null) {
        ReliabilityBlock score = new ReliabilityBlock { Theme = theme };
        score.Bind(result.Reliability);
        Add(score, w => score.MeasureHeight(w), 12);
      }
      foreach (PcCheckGroup group in new[] { PcCheckGroup.NeedsAttention, PcCheckGroup.Fine, PcCheckGroup.NotMeasured }) {
        List<PcCheckItem> items = result.Group(group);
        if (items.Count == 0)
          continue;
        PcCheckList list = new PcCheckList(theme, group, items);
        list.LinkClicked += (sender, item) => {
          Picked = item;
          DialogResult = DialogResult.OK;
          Close();
        };
        Add(list, w => list.MeasureHeight(w), 20);
      }
      TextBlock footer = new TextBlock(theme, TextBlock.Role.Caption,
        TrF("Checked {0} in {1} s  ·  verdicts from the PC health report and a few live readings",
          result.CreatedUtc.ToLocalTime().ToString(Tr("d MMM, HH:mm"), CultureInfo.CurrentCulture),
          Math.Max(0.1, result.Milliseconds / 1000).ToString("0.0", CultureInfo.CurrentCulture)));
      Add(footer, w => footer.MeasureHeight(w), 16);
      AddButton("Close", ButtonKind.Primary, Close);
      AddButton("Save as health report…", ButtonKind.Secondary, () => {
        SaveReportRequested = true;
        DialogResult = DialogResult.OK;
        Close();
      });
    }

    /// <summary>The item whose link was clicked, or null.</summary>
    public PcCheckItem? Picked { get; private set; }

    /// <summary>"Save as health report…" was clicked.</summary>
    public bool SaveReportRequested { get; private set; }
  }

  // ---- before maintenance ------------------------------------------------------------------

  /// <summary>
  /// "I am about to clean / repaste / change a fan": what is about to happen,
  /// in plain words, and the kind of work with an optional note.
  /// </summary>
  internal sealed class MaintenanceDialog : BlockDialog {

    public static string Title => Tr("Before maintenance");

    private static string[] Choices => new[] { Tr("Clean the dust"), Tr("New thermal paste"), Tr("Change a fan"), Tr("Something else") };
    private int choice;
    private readonly ModernTextField note;

    public MaintenanceDialog(Theme theme)
      : base(theme, Title, Tr("Take a snapshot now, so you can see afterwards whether temperatures really improved."), 620) {
      SettingsSection what = new SettingsSection(Tr("What are you about to do?"), null) { Theme = theme };
      what.AddChoice("Work", null, Choices, () => choice, v => choice = v);
      note = new ModernTextField { LogicalWidth = 240, TextAlign = HorizontalAlignment.Left, Placeholder = Tr("Optional") };
      what.AddEditor("Note", "For example \"cleaned the front filter\". Stays on this PC.", note);
      Add(what, w => what.MeasureHeight(w));
      FactList steps = new FactList(theme, new[] {
        new FactList.Item(Tr("Now"), Tr("A PC health report is saved, with how warm each part runs at idle, light and heavy load."), theme.Accent),
        new FactList.Item(Tr("From tomorrow"), Tr("Cooling health learns the new normal as a new baseline. The old history is kept."), theme.Accent),
        new FactList.Item(Tr("After about three days"), Tr("The Health page compares temperatures above room temperature at the same loads, " +
          "before against after, and says how sure it is."), theme.Accent)
      });
      Add(steps, w => steps.MeasureHeight(w), 16);
      TextBlock limits = new TextBlock(theme, TextBlock.Role.Caption,
        Tr("Use the PC as usual afterwards. Idle and light use show a change within days; heavy load needs a game or a test."));
      Add(limits, w => limits.MeasureHeight(w), 12);
      AddButton("Take snapshot", ButtonKind.Primary, () => {
        DialogResult = DialogResult.OK;
        Close();
      });
      AddButton("Cancel", ButtonKind.Subtle, Close);
    }

    public MaintenanceKind Kind => choice switch {
      0 => MaintenanceKind.Clean,
      1 => MaintenanceKind.Repaste,
      2 => MaintenanceKind.Fan,
      _ => MaintenanceKind.Other
    };

    public string? Note => string.IsNullOrWhiteSpace(note.Text) ? null : note.Text.Trim();
  }

  // ---- Health page blocks ------------------------------------------------------------------

  /// <summary>The Health page's two actions: Check my PC and Before maintenance.</summary>
  internal sealed class HealthActionsBlock : HealthBlock {

    private readonly ModernButton check, maintenance;

    public HealthActionsBlock() {
      check = new ModernButton { Text = Tr("Check my PC"), Kind = ButtonKind.Primary };
      check.Click += delegate { CheckClicked?.Invoke(this, EventArgs.Empty); };
      maintenance = new ModernButton { Text = Tr("Before maintenance…"), Kind = ButtonKind.Secondary };
      maintenance.Click += delegate { MaintenanceClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(check);
      Controls.Add(maintenance);
      AccessibleName = Tr("Check my PC and maintenance");
    }

    public event EventHandler? CheckClicked;
    public event EventHandler? MaintenanceClicked;

    public bool CheckBusy {
      get { return !check.Enabled; }
      set {
        check.Enabled = !value;
        check.Text = value ? Tr("Checking…") : Tr("Check my PC");
      }
    }

    private Theme? applied;

    /// <summary>Gives the buttons the block's theme when it changed.</summary>
    private void ApplyTheme() {
      if (ReferenceEquals(applied, T))
        return;
      applied = T;
      foreach (ModernButton b in new[] { check, maintenance }) {
        b.Theme = T;
        b.SurfaceColor = T.Surface;
        b.BackColor = T.Surface;
      }
    }

    private static string CheckLine => Tr("A plain answer: what is fine, what needs attention and what could not be measured.");
    private static string MaintenanceLine => Tr("About to clean, repaste or change a fan? Take a snapshot first to see the difference.");

    protected override int Render(Graphics? g, int width) {
      EnsureFonts();
      ApplyTheme();
      if (g != null)
        Frame(g);
      int pad = S(Theme.ModulePadding);
      bool side = width >= S(700);
      int half = side ? (width - 2 * pad - S(24)) / 2 : width - 2 * pad;
      int y = pad;
      int height1 = Column(g, pad, y, half, Tr("Check my PC"), CheckLine, check);
      if (side) {
        if (g != null) {
          int x = pad + half + S(12);
          g.DrawLine(PaintCache.Pen(T.Border, Math.Max(1f, S(1))), x + 0.5f, pad, x + 0.5f, pad + height1);
        }
        int height2 = Column(g, pad + half + S(24), y, half, Tr("Before and after maintenance"), MaintenanceLine, maintenance);
        return pad + Math.Max(height1, height2) + pad;
      }
      y += height1 + S(14);
      if (g != null)
        Rule(g, y - S(7), pad, width - pad);
      int h2 = Column(g, pad, y, half, Tr("Before and after maintenance"), MaintenanceLine, maintenance);
      return y + h2 + pad;
    }

    private int Column(Graphics? g, int x, int y, int width, string title, string line, ModernButton button) {
      Size bs = button.GetPreferredSize(Size.Empty);
      int textWidth = width - bs.Width - S(16);
      bool inline = textWidth >= S(220);
      if (!inline)
        textWidth = width;
      int top = y;
      if (g != null)
        Write(g, title, TitleFont!, new Rectangle(x, y - S(2), textWidth, TitleFont!.Height), T.Text);
      y += TitleFont!.Height + S(2);
      y += Paragraph(g, line, BodyFont!, x, y, textWidth, T.TextSecondary);
      int textHeight = y - top;
      Rectangle bounds;
      if (inline) {
        bounds = new Rectangle(x + width - bs.Width, top + Math.Max(0, (textHeight - bs.Height) / 2), bs.Width, bs.Height);
      } else {
        y += S(10);
        bounds = new Rectangle(x, y, bs.Width, bs.Height);
        y += bs.Height;
      }
      if (button.Bounds != bounds)
        button.Bounds = bounds;
      return Math.Max(y - top, inline ? bs.Height : 0);
    }
  }

  /// <summary>
  /// Before and after maintenance on the Health page: "After your cleaning
  /// on 2 Dec". Learning, with progress, until a load has three days after
  /// the work; then each part and load before against after, above room
  /// temperature, with the headline and what it cannot tell.
  /// </summary>
  internal sealed class MaintenanceCard : HealthBlock {

    private readonly ModernButton compare, hide;
    private MaintenanceComparison? comparison;
    private DateTime today;

    public MaintenanceCard() {
      compare = new ModernButton { Text = Tr("Compare reports"), Kind = ButtonKind.Secondary };
      compare.Click += delegate { CompareClicked?.Invoke(this, EventArgs.Empty); };
      hide = new ModernButton { Text = Tr("Hide"), Kind = ButtonKind.Subtle };
      hide.Click += delegate { HideClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(compare);
      Controls.Add(hide);
    }

    public event EventHandler? CompareClicked;
    public event EventHandler? HideClicked;

    /// <summary>Whether the before report is still there to compare with.</summary>
    public bool CanCompare { get; set; }

    public MaintenanceComparison? Comparison => comparison;

    public void Bind(MaintenanceComparison value, DateTime localToday) {
      comparison = value;
      today = localToday.Date;
      AccessibleName = TitleText;
      AccessibleDescription = value.Headline;
      Changed();
    }

    private string TitleText {
      get {
        if (comparison == null)
          return "";
        MaintenanceRecord r = comparison.Record;
        string date = HealthText.ShortDate(r.LocalDate);
        switch (r.Kind) {
          case MaintenanceKind.Clean: return TrF("After your cleaning on {0}", date);
          case MaintenanceKind.Repaste: return TrF("After your new thermal paste on {0}", date);
          case MaintenanceKind.Fan: return TrF("After your fan change on {0}", date);
          default: return TrF("After your maintenance on {0}", date);
        }
      }
    }

    private (string Lamp, Color Tint, bool Neutral) LampState() {
      MaintenanceComparison c = comparison!;
      switch (c.State) {
        case MaintenanceState.Learning:
          return (Tr("Learning") + "  ·  " + c.ProgressShort, T.TextTertiary, true);
        case MaintenanceState.NoBefore:
          return (Tr("Nothing to compare"), T.TextTertiary, true);
      }
      List<MaintenanceRow> ready = c.Rows.FindAll(r => r.Ready);
      bool better = ready.Exists(r => r.Change <= -MaintenanceComparison.Threshold);
      bool worse = ready.Exists(r => r.Change >= MaintenanceComparison.Threshold);
      if (better && !worse)
        return (Tr("Cooler"), T.Signal, false);
      if (worse && !better)
        return (Tr("Warmer"), T.Warm, false);
      if (better && worse)
        return (Tr("Mixed"), T.Warm, false);
      return (Tr("No measurable change"), T.TextTertiary, true);
    }

    private static string Deg(double v) => v.ToString("0", CultureInfo.CurrentCulture) + " °C";

    private static string Signed(double v) {
      double r = Math.Round(v);
      return (r > 0 ? "+" : r < 0 ? "−" : "±") + Math.Abs(r).ToString("0", CultureInfo.CurrentCulture) + " °C";
    }

    private const int MaxRows = 6;
    private Theme? applied;

    protected override int Render(Graphics? g, int width) {
      EnsureFonts();
      if (!ReferenceEquals(applied, T)) {
        applied = T;
        foreach (ModernButton b in new[] { compare, hide }) {
          b.Theme = T;
          b.SurfaceColor = T.Surface;
          b.BackColor = T.Surface;
        }
      }
      if (comparison == null)
        return 0;
      MaintenanceComparison c = comparison;
      if (g != null)
        Frame(g);
      (string lamp, Color tint, bool neutral) = LampState();
      string subtitle = c.Record.Note != null ? c.Record.Note : Tr("Before and after, at the same loads");
      int y = Header(g, width, "PC", TitleText, subtitle, lamp, tint, neutral);
      int pad = S(Theme.ModulePadding);
      int inner = width - 2 * pad;
      y += S(16);

      if (c.State == MaintenanceState.Ready && c.Lead != null) {
        MaintenanceRow lead = c.Lead;
        string band = MaintenanceComparison.BandLower(lead.Band);
        string caption = (lead.AboveRoom ? TrF("{0}, above room, vs before", band) : TrF("{0}, vs before", band)) +
          "  ·  " + lead.ComponentName;
        Color heroColor = lead.Change <= -MaintenanceComparison.Threshold ? T.Signal
          : lead.Change >= MaintenanceComparison.Threshold ? T.Warm : T.Text;
        string number = Signed(lead.Change);
        int unitAt = number.LastIndexOf(" °C", StringComparison.Ordinal);
        y += Hero(g, pad, y, inner, number.Substring(0, unitAt), "°C", caption, heroColor);
        y += S(12);
      } else {
        // Progress towards the first comparison.
        if (g != null)
          Meter(g, new Rectangle(pad, y, Math.Min(inner, S(360)), S(10)), c.Progress, 12, T.Signal);
        y += S(10) + S(10);
      }
      bool justSaved = c.State == MaintenanceState.Learning && c.Record.LocalDate >= today;
      string headline = justSaved
        ? TrF("Snapshot saved today. From tomorrow cooling health learns the new normal; the comparison appears here once a load " +
          "has {0} days of steady readings.", MaintenanceComparison.RequiredDays.ToString(CultureInfo.CurrentCulture))
        : c.Headline;
      y += Paragraph(g, headline, BodyFont!, pad, y, Math.Min(inner, S(860)), T.TextSecondary);

      // The table: part and load, before, after, change. The processor and
      // graphics card always; other parts only when they changed.
      List<MaintenanceRow> rows = c.Rows.FindAll(r => r.Kind == Hardware.Health.CoolingComponentKind.Cpu ||
        r.Kind == Hardware.Health.CoolingComponentKind.Gpu || (r.Ready && Math.Abs(r.Change) >= MaintenanceComparison.Threshold));
      if (rows.Count == 0)
        rows = c.Rows.GetRange(0, Math.Min(3, c.Rows.Count));
      List<MaintenanceRow> left = c.Rows.FindAll(r => !rows.GetRange(0, Math.Min(rows.Count, MaxRows)).Contains(r));
      List<string> leftNames = new List<string>();
      foreach (MaintenanceRow r in left)
        if (!leftNames.Contains(r.ComponentName))
          leftNames.Add(r.ComponentName);
      int hidden = left.Count;
      if (rows.Count > 0) {
        y += S(12);
        // A readable table on a wide window: the columns stay near their labels.
        int table = Math.Min(inner, S(820));
        int colChange = S(86), colAfter = S(110), colBefore = S(96);
        int labelWidth = table - colChange - colAfter - colBefore;
        if (g != null) {
          int hx = pad;
          Write(g, Theme.Caption(Tr("Part and load")), CaptionFont!, new Rectangle(hx, y, labelWidth, CaptionFont!.Height), T.TextTertiary);
          TextRight(g, Theme.Caption(Tr("Before")), CaptionFont!, pad + labelWidth + colBefore, y, T.TextTertiary);
          TextRight(g, Theme.Caption(Tr("After")), CaptionFont!, pad + labelWidth + colBefore + colAfter, y, T.TextTertiary);
          TextRight(g, Theme.Caption(Tr("Change")), CaptionFont!, pad + table, y, T.TextTertiary);
        }
        y += CaptionFont!.Height + S(6);
        int shown = 0;
        foreach (MaintenanceRow r in rows) {
          if (shown >= MaxRows)
            break;
          shown++;
          int row = RowHeight;
          if (g != null) {
            Rule(g, y, pad, pad + table);
            int ty = y + (row - RowFont!.Height) / 2;
            int vy = y + (row - ValueFont!.Height) / 2;
            Write(g, r.ComponentName + "  ·  " + MaintenanceComparison.BandText(r.Band), RowFont,
              new Rectangle(pad, ty, labelWidth - S(8), RowFont.Height), T.TextSecondary);
            string over = r.AboveRoom ? "+" : "";
            TextRight(g, over + Deg(r.Before), ValueFont, pad + labelWidth + colBefore, vy, T.TextSecondary);
            if (r.Ready) {
              TextRight(g, over + Deg(r.After), ValueFont, pad + labelWidth + colBefore + colAfter, vy, T.Text);
              Color ch = r.Change <= -MaintenanceComparison.Threshold ? T.Signal
                : r.Change >= MaintenanceComparison.Threshold ? T.Warm : T.TextTertiary;
              TextRight(g, Signed(r.Change), ValueFont, pad + table, vy, ch);
            } else {
              string learning = !r.SameLoad && r.AfterDays > 0 ? Tr("other load")
                : TrF("{0} of {1} days", r.AfterDays.ToString(CultureInfo.CurrentCulture),
                  MaintenanceComparison.RequiredDays.ToString(CultureInfo.CurrentCulture));
              TextRight(g, learning, RowFont, pad + labelWidth + colBefore + colAfter, ty, T.TextTertiary);
              TextRight(g, "–", ValueFont, pad + table, vy, T.TextTertiary);
            }
          }
          y += row;
        }
      }

      if (hidden > 0) {
        y += S(6);
        string more = (c.State == MaintenanceState.Ready
          ? TrN(hidden, "+ {0} more reading without a measurable change", "+ {0} more readings without a measurable change")
          : TrN(hidden, "+ {0} more reading still learning", "+ {0} more readings still learning")) +
          ": " + string.Join(", ", leftNames) + ".";
        y += Paragraph(g, more, RowFont!, pad, y, Math.Min(inner, S(860)), T.TextTertiary);
      }
      y += S(12);
      string limits = c.Limits + (c.Record.ReportFile != null && CanCompare
        ? " " + Tr("The PC health report from before is kept for a full comparison.") : "");
      y += Paragraph(g, limits, CaptionFontBody(), pad, y, Math.Min(inner, S(860)), T.TextTertiary);

      // Actions.
      y += S(14);
      Size cs = compare.GetPreferredSize(Size.Empty), hs = hide.GetPreferredSize(Size.Empty);
      compare.Visible = CanCompare;
      int bx = pad;
      if (CanCompare) {
        Rectangle cb = new Rectangle(bx, y, cs.Width, cs.Height);
        if (compare.Bounds != cb)
          compare.Bounds = cb;
        bx += cs.Width + S(10);
      }
      Rectangle hb = new Rectangle(bx, y, hs.Width, hs.Height);
      if (hide.Bounds != hb)
        hide.Bounds = hb;
      y += Math.Max(cs.Height, hs.Height);
      return y + pad;
    }

    private Font CaptionFontBody() => RowFont!;

  }
}
