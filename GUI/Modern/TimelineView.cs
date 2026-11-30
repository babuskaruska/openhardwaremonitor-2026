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
using OpenHardwareMonitor.Hardware.History;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The timeline: what the long history found ("runs 6 °C warmer since the
  /// driver update"), unusual temperatures, then every event on a vertical
  /// rail, newest first, grouped by month: hardware changes, tests, care and
  /// problems, each with a hardware code in a hairline box. A filter picks
  /// one group. Drawn in one control inside a scrolling panel; only what is
  /// in view is painted.
  /// </summary>
  public sealed class TimelineView : UserControl {

    public static string[] Filters => new[] { Tr("All"), Tr("Changes"), Tr("Problems"), Tr("Tests"), Tr("Care") };

    private readonly SegmentedControl filter;
    private readonly TimelineScroller scroller;
    private readonly TimelineCanvas canvas;
    private Theme theme = Theme.Current;

    public TimelineView() {
      SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
      filter = new SegmentedControl { Items = Filters, SelectedIndex = 0, AccessibleName = Tr("Show") };
      scroller = new TimelineScroller { AutoScroll = true };
      canvas = new TimelineCanvas();
      scroller.Controls.Add(canvas);
      Controls.Add(scroller);
      Controls.Add(filter);
      filter.SelectedIndexChanged += delegate {
        canvas.Filter = filter.SelectedIndex;
        LayoutCanvas();
        FilterChanged?.Invoke(this, EventArgs.Empty);
      };
      scroller.Resize += delegate { LayoutCanvas(); };
      ApplyTheme();
    }

    public event EventHandler? FilterChanged;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        ApplyTheme();
      }
    }

    /// <summary>0 all, 1 changes, 2 problems, 3 tests, 4 care.</summary>
    public int FilterIndex {
      get { return filter.SelectedIndex; }
      set { filter.SelectedIndex = Math.Max(0, Math.Min(filter.Items.Length - 1, value)); }
    }

    private void ApplyTheme() {
      BackColor = theme.Background;
      scroller.BackColor = theme.Background;
      filter.Theme = theme;
      canvas.Theme = theme;
      theme.ApplyScrollbars(scroller);
      Invalidate(true);
    }

    /// <summary>Shows what the timeline holds. Null lists show "reading the timeline".</summary>
    public void SetData(IReadOnlyList<TimelineEvent>? events, IReadOnlyList<ProblemFinding>? findings,
      IReadOnlyList<TemperatureAnomaly>? anomalies, bool fahrenheit, DateTime nowUtc) {
      canvas.SetData(events, findings, anomalies, fahrenheit, nowUtc);
      LayoutCanvas();
    }

    /// <summary>The height everything needs, for renders.</summary>
    internal int ContentHeight {
      get { return scroller.Top + canvas.Height; }
    }

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    protected override void OnLayout(LayoutEventArgs e) {
      base.OnLayout(e);
      Size size = filter.GetPreferredSize(Size.Empty);
      filter.Bounds = new Rectangle(0, 0, size.Width, size.Height);
      int top = size.Height + S(12);
      scroller.Bounds = new Rectangle(0, top, Width, Math.Max(1, Height - top));
      LayoutCanvas();
    }

    private void LayoutCanvas() {
      int width = Math.Max(S(300), scroller.ClientSize.Width);
      int height = canvas.MeasureHeight(width);
      Point scroll = scroller.AutoScrollPosition;
      Rectangle bounds = new Rectangle(scroll.X, scroll.Y, width, height);
      if (canvas.Bounds != bounds)
        canvas.Bounds = bounds;
      canvas.Invalidate();
    }

    private sealed class TimelineScroller : Panel {
      public TimelineScroller() {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
      }

      protected override Point ScrollToControl(Control activeControl) {
        return DisplayRectangle.Location;
      }
    }
  }

  /// <summary>The drawn content of the timeline.</summary>
  internal sealed class TimelineCanvas : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine;
    private const TextFormatFlags WrapFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.WordBreak;

    /// <summary>At most this many events are drawn (the newest); the rest are counted.</summary>
    internal const int MaxRows = 400;

    private Theme theme = Theme.Current;
    private IReadOnlyList<TimelineEvent>? events;
    private IReadOnlyList<ProblemFinding> findings = Array.Empty<ProblemFinding>();
    private IReadOnlyList<TemperatureAnomaly> anomalies = Array.Empty<TemperatureAnomaly>();
    private bool fahrenheit;
    private DateTime nowUtc = DateTime.UtcNow;
    private int filterIndex;
    private int fontDpi;
    private Font? captionFont, titleFont, bodyFont, smallFont, codeFont, sentenceFont, headingFont;
    private int measuredWidth = -1, measuredHeight;

    public TimelineCanvas() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      AccessibleRole = AccessibleRole.List;
      AccessibleName = Tr("Timeline");
    }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        Invalidate();
      }
    }

    public int Filter {
      get { return filterIndex; }
      set {
        filterIndex = value;
        measuredWidth = -1;
        Invalidate();
      }
    }

    public void SetData(IReadOnlyList<TimelineEvent>? newEvents, IReadOnlyList<ProblemFinding>? newFindings,
      IReadOnlyList<TemperatureAnomaly>? newAnomalies, bool useFahrenheit, DateTime now) {
      events = newEvents;
      findings = newFindings ?? Array.Empty<ProblemFinding>();
      anomalies = newAnomalies ?? Array.Empty<TemperatureAnomaly>();
      fahrenheit = useFahrenheit;
      nowUtc = now;
      measuredWidth = -1;
      UpdateAccessibleDescription();
      Invalidate();
    }

    private void UpdateAccessibleDescription() {
      List<string> lines = new List<string>();
      foreach (ProblemFinding f in findings)
        lines.Add(f.Sentence);
      foreach (TemperatureAnomaly a in anomalies)
        lines.Add(HistoryText.Anomaly(a, fahrenheit));
      AccessibleDescription = lines.Count == 0 ? Tr("Nothing stands out.") : string.Join(" ", lines);
    }

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && captionFont != null)
        return;
      DisposeFonts();
      fontDpi = DeviceDpi;
      captionFont = Theme.CaptionFont(DeviceDpi, 7.5f);
      codeFont = Theme.CaptionFont(DeviceDpi, 7f);
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 9.5f, FontStyle.Regular, DeviceDpi);
      bodyFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
      smallFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, DeviceDpi);
      sentenceFont = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, DeviceDpi);
      headingFont = Theme.CreateFont(Theme.HeadingFamily, 13f, FontStyle.Regular, DeviceDpi);
      measuredWidth = -1;
    }

    private void DisposeFonts() {
      foreach (Font? f in new[] { captionFont, codeFont, titleFont, bodyFont, smallFont, sentenceFont, headingFont })
        f?.Dispose();
      captionFont = null;
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        DisposeFonts();
      base.Dispose(disposing);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      fontDpi = 0;
      measuredWidth = -1;
      Invalidate();
    }

    public int MeasureHeight(int width) {
      EnsureFonts();
      if (width != measuredWidth) {
        measuredHeight = Render(null, width, Rectangle.Empty);
        measuredWidth = width;
      }
      return measuredHeight;
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      Render(g, Width, e.ClipRectangle);
    }

    // ---- what is shown ------------------------------------------------------------

    private bool Shows(TimelineEvent e) {
      switch (filterIndex) {
        case 1: return e.Category == TimelineCategory.Changes;
        case 2: return e.Category == TimelineCategory.Problems || e.Kind == TimelineEventKind.StressFailed;
        case 3: return e.Category == TimelineCategory.Tests;
        case 4: return e.Category == TimelineCategory.Care;
        default: return true;
      }
    }

    private bool ShowsFindings {
      get { return filterIndex == 0 || filterIndex == 2; }
    }

    /// <summary>The hardware code in the box on the rail.</summary>
    internal static string Code(TimelineEvent e) {
      switch (e.Kind) {
        case TimelineEventKind.BiosUpdated: return "BIOS";
        case TimelineEventKind.MicrocodeChanged: return "CPU";
        case TimelineEventKind.DriverUpdated: return "GPU";
        case TimelineEventKind.MemoryChanged: return "RAM";
        case TimelineEventKind.WindowsUpdated: return "WIN";
        case TimelineEventKind.PawnIoChanged: return "SYS";
        case TimelineEventKind.CoolingBaseline: return Tr("COOL");
        case TimelineEventKind.Maintenance: return Tr("CARE");
        case TimelineEventKind.Note: return Tr("NOTE");
        case TimelineEventKind.StressPassed:
        case TimelineEventKind.StressFailed: return Tr("TEST");
        case TimelineEventKind.Benchmark: return Tr("BENCH");
        case TimelineEventKind.HardwareError: return "WHEA";
        case TimelineEventKind.UnexpectedRestart: return "PWR";
        case TimelineEventKind.StopError: return Tr("STOP");
        case TimelineEventKind.Started: return "OHM";
      }
      switch (e.Part) {
        case "cpu": return "CPU";
        case "gpu": return "GPU";
        case "memory": return "RAM";
        case "drive": return "SSD";
        case "board": return "MB";
        default: return "SYS";
      }
    }

    /// <summary>A state colour only for events that are a state: problems red or amber, passed tests green.</summary>
    private Color? StateColor(TimelineEvent e) {
      switch (e.Kind) {
        case TimelineEventKind.StopError:
        case TimelineEventKind.StressFailed:
          return theme.Hot;
        case TimelineEventKind.HardwareError:
        case TimelineEventKind.UnexpectedRestart:
        case TimelineEventKind.PartRemoved:
          return theme.Warm;
        case TimelineEventKind.StressPassed:
          return theme.Signal;
        default:
          return null;
      }
    }

    // ---- drawing (and measuring with g null) ------------------------------------------

    private int Render(Graphics? g, int width, Rectangle clip) {
      int y = 0;
      CultureInfo c = CultureInfo.CurrentCulture;
      if (events == null) {
        y += Paragraph(g, Tr("Reading the timeline…"), bodyFont!, 0, y, width, theme.TextSecondary);
        return y + S(8);
      }

      if (ShowsFindings) {
        y = Section(g, y, width, Tr("What changed"),
          Tr("Read from the long history and this timeline. A finding needs readings on several days before and after, at the same load; it says what changed, not that a part is faulty."));
        if (findings.Count == 0) {
          y = Module(g, y, width, null, Tr("Nothing stands out."),
            Tr("Changes after a BIOS, microcode or driver update, rising drive errors, lower benchmark scores and new hardware errors show here once there is enough data to be sure."),
            Array.Empty<string>(), null);
        } else {
          foreach (ProblemFinding f in findings) {
            string caption = HistoryText.Confidence(f.Confidence) + "  ·  " + TrF("since {0}", HistoryText.Day(f.SinceUtc, nowUtc));
            List<string> lines = new List<string>(f.Evidence);
            if (lines.Count > 4)
              lines.RemoveRange(4, lines.Count - 4);
            y = Module(g, y, width, f.IsConcern ? theme.Warm : theme.Signal, f.Sentence, caption, lines,
              f.Limits.Count > 0 ? f.Limits[0] : null);
          }
        }
        if (anomalies.Count > 0) {
          y = Section(g, y + S(4), width, Tr("Unusual lately"),
            Tr("Temperatures against the 30 days before, at the same load. Notes, not alarms."));
          foreach (TemperatureAnomaly a in anomalies) {
            string caption = HistoryText.Confidence(a.Confidence) + "  ·  " +
              TrF("{0} at {1} in the last day", HistoryText.Minutes(a.RecentMinutes), HistoryText.BandName(a.Band));
            y = Module(g, y, width, theme.Warm, HistoryText.Anomaly(a, fahrenheit), caption,
              new[] { TrF("Usual spread {0} over {1} on {2}.", HistoryText.TemperatureChange(a.UsualSpread, fahrenheit),
                HistoryText.Minutes(a.UsualMinutes), HistoryText.Days(a.UsualDays)) },
              Tr("Room temperature is not taken into account."));
          }
        }
        y += S(12);
      }

      y = Section(g, y, width, Tr("Events"), null);
      List<TimelineEvent> shown = new List<TimelineEvent>();
      int hidden = 0;
      foreach (TimelineEvent e in events) {
        if (!Shows(e))
          continue;
        if (shown.Count < MaxRows)
          shown.Add(e);
        else
          hidden++;
      }
      if (shown.Count == 0) {
        y += Paragraph(g, events.Count == 0
          ? Tr("Nothing yet. The timeline starts with a snapshot of the hardware a few minutes after OHM Bench starts, and notes every change from then on.")
          : Tr("No events of this kind."), bodyFont!, 0, y, Math.Min(width, S(760)), theme.TextSecondary);
        return y + S(16);
      }

      int dateWidth = S(64);
      int railX = dateWidth + S(28);
      int textX = railX + S(30);
      int row = S(46);
      string month = "";
      int railTop = -1;
      foreach (TimelineEvent e in shown) {
        DateTime local = e.TimeUtc.ToLocalTime();
        string m = local.ToString("MMMM yyyy", c);
        if (m != month) {
          month = m;
          y += S(6);
          if (g != null && InView(clip, y, captionFont!.Height + S(8))) {
            TextRenderer.DrawText(g, Theme.Caption(m), captionFont, new Point(0, y), theme.TextTertiary, Flags);
            float ry = y + captionFont.Height + S(4) + 0.5f;
            g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), 0, ry, width, ry);
          }
          y += captionFont!.Height + S(10);
          railTop = y;
        }
        if (g != null && InView(clip, y, row)) {
          // The rail first, through the row (not past the last one of a month), then the box over it.
          bool last = shown.IndexOf(e) == shown.Count - 1 ||
            shown[shown.IndexOf(e) + 1].TimeUtc.ToLocalTime().ToString("MMMM yyyy", c) != month;
          Rail(g, railX, y == railTop ? y + S(8) : y, last ? y + S(14) : y + row);
          Row(g, e, local, y, width, dateWidth, railX, textX, row);
        }
        y += row;
      }
      if (hidden > 0)
        y += Paragraph(g, TrN(hidden, "{0} older events are kept but not listed.", "{0} older events are kept but not listed."),
          smallFont!, textX, y + S(4), width - textX, theme.TextTertiary) + S(4);
      return y + S(16);
    }

    private static bool InView(Rectangle clip, int y, int height) {
      return clip.IsEmpty || (y + height >= clip.Top && y <= clip.Bottom);
    }

    private void Rail(Graphics g, int x, int top, int bottom) {
      if (bottom <= top)
        return;
      float rx = x + 0.5f;
      g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), rx, top, rx, bottom);
    }

    private void Row(Graphics g, TimelineEvent e, DateTime local, int y, int width, int dateWidth, int railX,
      int textX, int row) {
      CultureInfo c = CultureInfo.CurrentCulture;
      // Date and time on the left, right-aligned against the rail.
      string day = local.ToString(Tr("d MMM"), c);
      string time = local.ToString("t", c);
      Size daySize = TextRenderer.MeasureText(day, titleFont!, Size.Empty, Flags);
      TextRenderer.DrawText(g, day, titleFont, new Point(dateWidth - daySize.Width, y + S(4)), theme.Text, Flags);
      Size timeSize = TextRenderer.MeasureText(time, smallFont!, Size.Empty, Flags);
      TextRenderer.DrawText(g, time, smallFont, new Point(dateWidth - timeSize.Width, y + S(4) + titleFont!.Height + S(1)),
        theme.TextTertiary, Flags);

      // The code box on the rail, over the line.
      string code = Code(e);
      Size codeSize = TextRenderer.MeasureText(code, codeFont!, Size.Empty, Flags);
      int boxWidth = Math.Max(S(34), codeSize.Width + S(10));
      Rectangle box = new Rectangle(railX - boxWidth / 2, y + S(4), boxWidth, S(18));
      using (GraphicsPath path = Theme.RoundedRect(box, S(Theme.RadiusSmall))) {
        g.FillPath(PaintCache.Brush(theme.Background), path);
        g.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, S(1))), path);
      }
      TextRenderer.DrawText(g, code, codeFont, box, theme.TextSecondary,
        Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

      // Title with a state lamp when it is one, detail under it.
      int x = textX;
      Color? state = StateColor(e);
      if (state.HasValue) {
        int dot = S(6);
        g.FillRectangle(PaintCache.Brush(state.Value), x, y + S(4) + (titleFont.Height - dot) / 2 + S(1), dot, dot);
        x += S(14);
      }
      string title = e.DisplayTitle;
      if (e.Component != null && e.Kind == TimelineEventKind.DriverUpdated)
        title += "  ·  " + e.Component;
      TextRenderer.DrawText(g, title, titleFont, new Rectangle(x, y + S(4), Math.Max(1, width - x), titleFont.Height),
        theme.Text, Flags | TextFormatFlags.EndEllipsis);
      string? detail = e.DisplayDetail;
      if (!string.IsNullOrEmpty(detail))
        TextRenderer.DrawText(g, detail, bodyFont, new Rectangle(x, y + S(4) + titleFont.Height + S(2),
          Math.Max(1, width - x), bodyFont!.Height), theme.TextSecondary, Flags | TextFormatFlags.EndEllipsis);
    }

    /// <summary>A heading with an optional sentence under it.</summary>
    private int Section(Graphics? g, int y, int width, string title, string? text) {
      if (g != null)
        TextRenderer.DrawText(g, title, headingFont, new Point(0, y), theme.Text, Flags);
      y += headingFont!.Height + S(4);
      if (text != null)
        y += Paragraph(g, text, bodyFont!, 0, y, Math.Min(width, S(860)), theme.TextSecondary);
      return y + S(12);
    }

    /// <summary>A finding module: lamp, sentence, a caption, evidence lines and one limit; returns the next y.</summary>
    private int Module(Graphics? g, int y, int width, Color? lamp, string sentence, string caption,
      IReadOnlyList<string> evidence, string? limit) {
      int pad = S(Theme.ModulePadding);
      int indent = lamp.HasValue ? S(16) : 0;
      int inner = Math.Max(S(120), width - 2 * pad - indent);
      int h = pad;
      int sentenceHeight = WrapHeight(sentence, sentenceFont!, inner);
      int captionHeight = WrapHeight(Theme.Caption(caption), captionFont!, inner);
      h += sentenceHeight + S(4) + captionHeight;
      List<int> lineHeights = new List<int>();
      foreach (string line in evidence) {
        if (line.Length == 0)
          continue;
        int lh = WrapHeight(line, bodyFont!, inner);
        lineHeights.Add(lh);
      }
      if (lineHeights.Count > 0)
        h += S(10);
      foreach (int lh in lineHeights)
        h += lh + S(3);
      int limitHeight = limit != null ? WrapHeight(limit, smallFont!, inner) : 0;
      if (limit != null)
        h += S(8) + limitHeight;
      h += pad;

      if (g != null) {
        RectangleF surface = new RectangleF(0.5f, y + 0.5f, width - 1f, h - 1f);
        using (GraphicsPath path = Theme.RoundedRect(surface, S(Theme.RadiusModule))) {
          g.FillPath(PaintCache.Brush(theme.Surface), path);
          g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), path);
        }
        int x = pad;
        int ty = y + pad;
        if (lamp.HasValue) {
          int dot = S(7);
          g.FillRectangle(PaintCache.Brush(lamp.Value), x, ty + (sentenceFont!.Height - dot) / 2 + S(1), dot, dot);
          x += indent;
        }
        TextRenderer.DrawText(g, sentence, sentenceFont, new Rectangle(x, ty, inner, sentenceHeight), theme.Text, WrapFlags);
        ty += sentenceHeight + S(4);
        TextRenderer.DrawText(g, Theme.Caption(caption), captionFont, new Rectangle(x, ty, inner, captionHeight),
          theme.TextTertiary, WrapFlags);
        ty += captionHeight;
        if (lineHeights.Count > 0)
          ty += S(10);
        int k = 0;
        foreach (string line in evidence) {
          if (line.Length == 0)
            continue;
          TextRenderer.DrawText(g, line, bodyFont, new Rectangle(x, ty, inner, lineHeights[k]), theme.TextSecondary, WrapFlags);
          ty += lineHeights[k] + S(3);
          k++;
        }
        if (limit != null) {
          ty += S(8);
          TextRenderer.DrawText(g, limit, smallFont, new Rectangle(x, ty, inner, limitHeight), theme.TextTertiary, WrapFlags);
        }
      }
      return y + h + S(Theme.Gutter);
    }

    private static int WrapHeight(string text, Font font, int width) {
      return TextRenderer.MeasureText(text, font, new Size(Math.Max(1, width), int.MaxValue), WrapFlags).Height;
    }

    private static int Paragraph(Graphics? g, string text, Font font, int x, int y, int width, Color color) {
      int height = WrapHeight(text, font, width);
      if (g != null)
        TextRenderer.DrawText(g, text, font, new Rectangle(x, y, width, height), color, WrapFlags);
      return height;
    }
  }
}
