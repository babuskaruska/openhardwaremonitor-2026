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
using System.Linq;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Reports;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// A themed dialog whose body is a column of blocks that scrolls, like
  /// <see cref="MessageSheet"/>, for the report dialogs that need their own
  /// controls (pickers, tables, toggles).
  /// </summary>
  internal class BlockDialog : ModernDialog {

    private readonly Panel body;
    private readonly List<(Control Control, Func<int, int> Measure, int Gap)> blocks =
      new List<(Control, Func<int, int>, int)>();

    public BlockDialog(Theme theme, string title, string subtitle, int width)
      : base(theme, title, subtitle) {
      body = new BufferedScrollPanel { AutoScroll = true, BackColor = theme.Background };
      body.Resize += delegate { LayoutBlocks(); };
      SetContent(body);
      ClientSize = new Size(Px(width), Px(480));
      MinimumSize = new Size(Px(420), Px(320));
    }

    protected T Add<T>(T control, Func<int, int> measure, int gap = 14) where T : Control {
      blocks.Add((control, measure, gap));
      body.Controls.Add(control);
      return control;
    }

    protected void Replace(Control old, Control replacement, Func<int, int> measure) {
      int index = blocks.FindIndex(b => b.Control == old);
      if (index < 0)
        return;
      blocks[index] = (replacement, measure, blocks[index].Gap);
      body.SuspendLayout();
      int z = body.Controls.GetChildIndex(old);
      body.Controls.Remove(old);
      body.Controls.Add(replacement);
      body.Controls.SetChildIndex(replacement, z);
      old.Dispose();
      body.ResumeLayout(false);
      LayoutBlocks();
    }

    protected void LayoutBlocks() {
      int margin = Px(24);
      int width = Math.Max(Px(200), body.ClientSize.Width - 2 * margin);
      Point scroll = body.AutoScrollPosition;
      int y = Px(2);
      for (int i = 0; i < blocks.Count; i++) {
        (Control control, Func<int, int> measure, int gap) = blocks[i];
        if (!control.Visible)
          continue;
        if (y > Px(2))
          y += Px(gap);
        int height = measure(width);
        control.Bounds = new Rectangle(margin + scroll.X, y + scroll.Y, width, height);
        y += height;
      }
      body.AutoScrollMinSize = new Size(0, y + Px(16));
    }

    /// <summary>Sizes the window to its content, up to most of the screen.</summary>
    protected void FitHeight() {
      Header.Width = ClientSize.Width;
      int width = ClientSize.Width - 2 * Px(24);
      int y = Px(2);
      foreach ((Control control, Func<int, int> measure, int gap) in blocks)
        if (control.Visible)
          y += (y > Px(2) ? Px(gap) : 0) + measure(width);
      int limit = (int)(Screen.FromPoint(Cursor.Position).WorkingArea.Height * 0.85);
      ClientSize = new Size(ClientSize.Width, Math.Min(limit, Header.Height + y + Px(18) + Px(64)));
      LayoutBlocks();
    }

    protected override void OnLoad(EventArgs e) {
      FitHeight();
      base.OnLoad(e);
    }

    internal void PrepareForPreview() {
      FitHeight();
    }
  }

  // ---- hardware report ---------------------------------------------------------------------

  /// <summary>
  /// Hardware report: a preview of the summary, the serial number option
  /// (off), and Save (HTML, CSV or XML) or Copy summary.
  /// </summary>
  internal sealed class HardwareReportDialog : BlockDialog {

    private readonly Func<bool, InventoryReport> build;
    private InventoryReport report;
    private FactList facts;
    private bool serials;

    public HardwareReportDialog(Theme theme, Func<bool, InventoryReport> build)
      : base(theme, Tr("Hardware report"), Tr("Every part of this PC as a spec sheet: to keep, to compare, or for a sale or a question."), 600) {
      this.build = build;
      report = build(false);
      facts = new FactList(theme, Items(report));
      Add(facts, w => facts.MeasureHeight(w));
      options = new SettingsSection(Tr("Options"), null) { Theme = theme };
      options.AddToggle("Include serial numbers",
        "Off: no serial numbers, user name or computer name are in the report. Turn on only when someone needs them, " +
        "such as a warranty claim.", () => serials, value => {
          serials = value;
          Rebuild();
        });
      Add(options, w => options.MeasureHeight(w));
      int sections = report.Sections.Count(s => s.Devices.Count > 0);
      int fields = report.AllFields().Count();
      // A sentence, so body type: captions are for short labels.
      caption = new TextBlock(theme, TextBlock.Role.Body,
        TrF("The saved report has {0} sections and {1} facts. HTML follows light or dark mode; CSV opens in a spreadsheet; " +
        "XML is for other programs.", sections.ToString(CultureInfo.CurrentCulture), fields.ToString(CultureInfo.CurrentCulture)));
      Add(caption, w => caption.MeasureHeight(w), 10);
      AddButton("Save…", ButtonKind.Primary, Save);
      AddButton("Copy summary", ButtonKind.Secondary, () => {
        DiagnosticsExport.TryCopyToClipboard(report.ToSummary(true));
        Copied?.Invoke();
      });
      AddButton("Close", ButtonKind.Subtle, Close);
    }

    private readonly SettingsSection options;
    private readonly TextBlock caption;

    /// <summary>Raised after the summary went to the clipboard.</summary>
    public event Action? Copied;

    /// <summary>Asks where to save; the application writes the file and shows it.</summary>
    public Action<InventoryReport>? SaveRequested { get; set; }

    private void Rebuild() {
      Cursor.Current = Cursors.WaitCursor;
      try {
        report = build(serials);
      } finally {
        Cursor.Current = Cursors.Default;
      }
      FactList old = facts;
      facts = new FactList(UiTheme, Items(report));
      Replace(old, facts, w => facts.MeasureHeight(w));
    }

    private void Save() {
      SaveRequested?.Invoke(report);
    }

    internal static List<FactList.Item> Items(InventoryReport report) {
      List<FactList.Item> items = new List<FactList.Item>();
      string[] lines = report.ToSummary(true).Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
      // The last line is "Report: OHM Bench 1.2, date" (in the interface language), not a fact.
      for (int i = 0; i < lines.Length - 1; i++) {
        string line = lines[i];
        int colon = line.IndexOf(": ", StringComparison.Ordinal);
        if (colon <= 0)
          continue;
        items.Add(new FactList.Item(line.Substring(0, colon), line.Substring(colon + 2)));
      }
      if (report.IncludesSerialNumbers)
        items.Add(new FactList.Item(Tr("Serial numbers"), Tr("Included in the saved report."), Theme.Current.Warm));
      return items;
    }
  }

  // ---- report picker ------------------------------------------------------------------------

  /// <summary>A list where up to two rows can be ticked, for picking the reports to compare.</summary>
  internal sealed class PickList : Control {

    public sealed class Row {
      public Row(string title, string text, string? aside, object? tag) {
        Title = title;
        Text = text;
        Aside = aside;
        Tag = tag;
      }
      public string Title { get; }
      public string Text { get; }
      public string? Aside { get; }
      public object? Tag { get; }
    }

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
      TextFormatFlags.EndEllipsis;

    private readonly Theme theme;
    private readonly List<Row> rows = new List<Row>();
    private readonly List<int> picked = new List<int>();
    private int hover = -1, focus;
    private int fontDpi;
    private Font? titleFont, bodyFont, asideFont;

    public PickList(Theme theme) {
      this.theme = theme;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
        ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
      TabStop = true;
      BackColor = theme.Background;
      AccessibleRole = AccessibleRole.List;
      AccessibleName = Tr("Reports");
    }

    public event EventHandler? PickedChanged;

    public IReadOnlyList<Row> Rows => rows;

    /// <summary>The ticked rows, in list order.</summary>
    public List<Row> Picked => picked.OrderBy(i => i).Select(i => rows[i]).ToList();

    public void Add(Row row, bool pick = false) {
      rows.Add(row);
      if (pick)
        Toggle(rows.Count - 1);
      Invalidate();
    }

    private float S(float v) => v * DeviceDpi / 96f;

    private void EnsureFonts() {
      if (titleFont != null && fontDpi == DeviceDpi)
        return;
      titleFont?.Dispose();
      bodyFont?.Dispose();
      asideFont?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 10f, FontStyle.Regular, fontDpi);
      bodyFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, fontDpi);
      asideFont = Theme.CaptionFont(fontDpi, 7.5f);
    }

    private int RowHeight {
      get {
        EnsureFonts();
        return (int)Math.Ceiling(S(10) + titleFont!.Height + S(2) + bodyFont!.Height + S(10));
      }
    }

    public int MeasureHeight(int width) => Math.Max(1, rows.Count) * RowHeight + 2;

    private void Toggle(int index) {
      if (index < 0 || index >= rows.Count)
        return;
      if (picked.Contains(index))
        picked.Remove(index);
      else {
        if (picked.Count == 2)
          picked.RemoveAt(0);
        picked.Add(index);
      }
      Invalidate();
      PickedChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      int row = e.Y / Math.Max(1, RowHeight);
      int h = row >= 0 && row < rows.Count ? row : -1;
      if (h != hover) {
        hover = h;
        Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
      }
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      hover = -1;
      Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e) {
      base.OnMouseClick(e);
      Focus();
      int row = e.Y / Math.Max(1, RowHeight);
      focus = Math.Max(0, Math.Min(rows.Count - 1, row));
      Toggle(row);
    }

    protected override bool IsInputKey(Keys keyData) {
      return keyData == Keys.Up || keyData == Keys.Down || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (e.KeyCode == Keys.Down && focus < rows.Count - 1) {
        focus++;
        Invalidate();
      } else if (e.KeyCode == Keys.Up && focus > 0) {
        focus--;
        Invalidate();
      } else if (e.KeyCode == Keys.Space) {
        Toggle(focus);
        e.Handled = true;
      }
    }

    protected override void OnGotFocus(EventArgs e) {
      base.OnGotFocus(e);
      Invalidate();
    }

    protected override void OnLostFocus(EventArgs e) {
      base.OnLostFocus(e);
      Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using (GraphicsPath frame = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(theme.Surface), frame);
        g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), frame);
      }
      int h = RowHeight;
      float pad = S(Theme.ModulePadding);
      for (int i = 0; i < rows.Count; i++) {
        Row row = rows[i];
        float y = 1 + i * h;
        bool on = picked.Contains(i);
        if (i == hover || on) {
          using (GraphicsPath tone = Theme.RoundedRect(new RectangleF(S(3), y + S(2), Width - S(6), h - S(4)), S(Theme.RadiusControl)))
            g.FillPath(PaintCache.Brush(on ? theme.SurfaceSunken : theme.SurfaceHover), tone);
        }
        if (i > 0)
          g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), pad, (float)Math.Round(y) + 0.5f, Width - pad, (float)Math.Round(y) + 0.5f);
        // A tick box: a hairline square, ink-filled with an order number when picked.
        RectangleF box = new RectangleF(pad, y + (h - S(18)) / 2, S(18), S(18));
        using (GraphicsPath b = Theme.RoundedRect(box, S(Theme.RadiusSmall + 1))) {
          if (on)
            g.FillPath(PaintCache.Brush(theme.Accent), b);
          else
            g.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, S(1.2f))), b);
        }
        if (on) {
          int order = Picked.IndexOf(row) == 0 ? 1 : 2;
          string mark = order == 1 ? "1" : "2";
          Size ms = TextRenderer.MeasureText(mark, asideFont!, Size.Empty, Flags);
          TextRenderer.DrawText(g, mark, asideFont!, new Point((int)(box.X + (box.Width - ms.Width) / 2), (int)(box.Y + (box.Height - ms.Height) / 2)),
            theme.OnAccent, Flags);
        }
        float left = box.Right + S(12);
        int asideWidth = 0;
        if (!string.IsNullOrEmpty(row.Aside)) {
          string aside = Theme.Caption(row.Aside!);
          Size a = TextRenderer.MeasureText(aside, asideFont!, Size.Empty, Flags);
          asideWidth = a.Width + (int)S(12);
          TextRenderer.DrawText(g, aside, asideFont!, new Point((int)(Width - pad - a.Width), (int)(y + S(10) + (titleFont!.Height - a.Height) / 2)),
            theme.TextTertiary, Flags);
        }
        TextRenderer.DrawText(g, row.Title, titleFont!, new Rectangle((int)left, (int)(y + S(10)), (int)(Width - pad - left - asideWidth), titleFont!.Height),
          theme.Text, Flags);
        TextRenderer.DrawText(g, row.Text, bodyFont!, new Rectangle((int)left, (int)(y + S(10) + titleFont.Height + S(2)), (int)(Width - pad - left),
          bodyFont!.Height), theme.TextSecondary, Flags);
        if (Focused && i == focus)
          using (Pen ring = new Pen(theme.Accent, Math.Max(1f, S(1.5f))) { DashStyle = DashStyle.Dot })
            g.DrawRectangle(ring, S(4), y + S(3), Width - S(9), h - S(7));
      }
      if (rows.Count == 0)
        TextRenderer.DrawText(g, Tr("No saved health reports yet."), bodyFont!, new Point((int)pad, (int)S(12)), theme.TextTertiary, Flags);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        titleFont?.Dispose();
        bodyFont?.Dispose();
        asideFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }

  /// <summary>Pick two health reports, or "Now" and one saved report.</summary>
  internal sealed class ReportPickDialog : BlockDialog {

    /// <summary>The tag of the "Now" row.</summary>
    public static readonly object NowTag = new object();

    private readonly PickList list;
    private readonly ModernButton compare;

    public ReportPickDialog(Theme theme, IReadOnlyList<(HealthReport Report, string Path)> saved)
      : base(theme, Tr("Compare health reports"), Tr("Before and after a repair, a cleaning or an upgrade: what changed."), 600) {
      lead = new TextBlock(theme, TextBlock.Role.Body,
        Tr("Tick two reports. “Now” makes a fresh report of this PC first. Reports are kept in the Reports folder of the data folder."));
      Add(lead, w => lead.MeasureHeight(w));
      list = new PickList(theme);
      Add(list, w => list.MeasureHeight(w));
      list.Add(new PickList.Row(Tr("Now"), Tr("A fresh report of this PC, made when you compare"), null, NowTag), true);
      CultureInfo c = CultureInfo.CurrentCulture;
      bool first = true;
      foreach ((HealthReport report, string path) in saved) {
        string date = report.CreatedUtc.ToLocalTime().ToString(Tr("d MMM yyyy, HH:mm"), c);
        list.Add(new PickList.Row(date, HealthReport.VerdictText(report.Overall) + "  ·  " + report.OverallText, null, path), first);
        first = false;
      }
      compare = AddButton("Compare", ButtonKind.Primary, () => {
        DialogResult = DialogResult.OK;
        Close();
      });
      AddButton("Open a file…", ButtonKind.Secondary, Browse);
      AddButton("Cancel", ButtonKind.Subtle, Close);
      list.PickedChanged += delegate { compare.Enabled = list.Picked.Count == 2; };
      compare.Enabled = list.Picked.Count == 2;
    }

    private readonly TextBlock lead;

    /// <summary>The two picked rows' tags: <see cref="NowTag"/> or a file path.</summary>
    public List<object?> Picked => list.Picked.Select(r => r.Tag).ToList();

    /// <summary>Opens a report file from anywhere; the application reads it.</summary>
    public Func<string, (HealthReport Report, string Path)?>? OpenFile { get; set; }

    private void Browse() {
      using (OpenFileDialog dialog = new OpenFileDialog {
        Title = Tr("Open a PC health report"),
        Filter = Tr("PC health report (*.json;*.html)|*.json;*.html|All files (*.*)|*.*"),
        CheckFileExists = true
      }) {
        if (dialog.ShowDialog(this) != DialogResult.OK)
          return;
        (HealthReport Report, string Path)? opened = OpenFile?.Invoke(dialog.FileName);
        if (opened == null)
          return;
        list.Add(new PickList.Row(opened.Value.Report.CreatedUtc.ToLocalTime().ToString(Tr("d MMM yyyy, HH:mm"), CultureInfo.InvariantCulture),
          System.IO.Path.GetFileName(opened.Value.Path), null, opened.Value.Path), true);
        FitHeight();
      }
    }
  }

  // ---- comparison -----------------------------------------------------------------------------

  /// <summary>The comparison as a ruled table: one block per area, before, after and the change.</summary>
  internal sealed class ComparisonTable : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private readonly Theme theme;
    private readonly List<ComparisonRow> rows;
    private int fontDpi;
    private Font? bodyFont, smallFont, captionFont, chipFont;

    public ComparisonTable(Theme theme, IEnumerable<ComparisonRow> rows) {
      this.theme = theme;
      this.rows = rows.ToList();
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
        ControlStyles.ResizeRedraw, true);
      BackColor = theme.Background;
      AccessibleRole = AccessibleRole.Table;
      AccessibleName = Tr("Changes");
    }

    private float S(float v) => v * DeviceDpi / 96f;

    private void EnsureFonts() {
      if (bodyFont != null && fontDpi == DeviceDpi)
        return;
      bodyFont?.Dispose();
      smallFont?.Dispose();
      captionFont?.Dispose();
      chipFont?.Dispose();
      fontDpi = DeviceDpi;
      bodyFont = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, fontDpi);
      smallFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, fontDpi);
      captionFont = Theme.CaptionFont(fontDpi, 7.5f);
      chipFont = Theme.CaptionFont(fontDpi, 7f);
    }

    private (float Item, float Before, float After, float Change) Columns(int width) {
      float pad = S(Theme.ModulePadding);
      float inner = width - 2 * pad;
      return (pad, pad + inner * 0.36f, pad + inner * 0.56f, pad + inner * 0.76f);
    }

    private int TextHeight(string text, Font font, float width) {
      if (string.IsNullOrEmpty(text))
        return 0;
      return TextRenderer.MeasureText(text, font, new Size(Math.Max(10, (int)width), int.MaxValue), Flags | TextFormatFlags.WordBreak).Height;
    }

    private int RowHeight(ComparisonRow r, int width) {
      (float item, float before, float after, float change) = Columns(width);
      float pad = S(Theme.ModulePadding);
      int h = Math.Max(TextHeight(r.Item, bodyFont!, before - item - S(10)),
        Math.Max(TextHeight(r.Before, bodyFont!, after - before - S(10)), TextHeight(r.After, bodyFont!, change - after - S(10))));
      int right = chipFont!.Height + (int)S(6) + (r.Note.Length > 0 ? (int)S(4) + TextHeight(r.Note, smallFont!, width - pad - change) : 0);
      return Math.Max(h, right) + (int)S(16);
    }

    public int MeasureHeight(int width) {
      EnsureFonts();
      int y = 0;
      string area = "";
      foreach (ComparisonRow r in rows) {
        if (r.Area != area) {
          area = r.Area;
          y += (y > 0 ? (int)S(18) : 0) + captionFont!.Height + (int)S(8);
        }
        y += RowHeight(r, width);
      }
      return Math.Max(1, y + 2);
    }

    private Color ChangeColor(ChangeKind change) {
      switch (change) {
        case ChangeKind.Better: return theme.Signal;
        case ChangeKind.Worse: return theme.Hot;
        case ChangeKind.Same: return theme.TextTertiary;
        default: return theme.Warm;
      }
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      (float item, float before, float after, float change) = Columns(Width);
      float pad = S(Theme.ModulePadding);
      int y = 0;
      string area = "";
      // Each area is a framed module; draw frames first by measuring each block.
      int i = 0;
      while (i < rows.Count) {
        area = rows[i].Area;
        int start = i;
        int blockHeight = 0;
        while (i < rows.Count && rows[i].Area == area) {
          blockHeight += RowHeight(rows[i], Width);
          i++;
        }
        if (start > 0)
          y += (int)S(18);
        TextRenderer.DrawText(g, Theme.Caption(area), captionFont!, new Point(0, y), theme.TextTertiary, Flags);
        foreach ((string head, float x) in new[] { (Tr("BEFORE"), before), (Tr("AFTER"), after), (Tr("CHANGE"), change) })
          TextRenderer.DrawText(g, head, captionFont!, new Point((int)x, y), theme.TextTertiary, Flags);
        y += captionFont!.Height + (int)S(8);
        RectangleF frame = new RectangleF(0.5f, y + 0.5f, Width - 1f, blockHeight - 1f);
        using (GraphicsPath path = Theme.RoundedRect(frame, S(Theme.RadiusModule))) {
          g.FillPath(PaintCache.Brush(theme.Surface), path);
          g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), path);
        }
        for (int k = start; k < i; k++) {
          ComparisonRow r = rows[k];
          int h = RowHeight(r, Width);
          if (k > start)
            g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), pad, y + 0.5f, Width - pad, y + 0.5f);
          int ty = y + (int)S(8);
          Color muted = r.Change == ChangeKind.Same ? theme.TextSecondary : theme.Text;
          TextRenderer.DrawText(g, r.Item, bodyFont!, new Rectangle((int)item, ty, (int)(before - item - S(10)), h), theme.Text,
            Flags | TextFormatFlags.WordBreak);
          TextRenderer.DrawText(g, r.Before, bodyFont!, new Rectangle((int)before, ty, (int)(after - before - S(10)), h), theme.TextSecondary,
            Flags | TextFormatFlags.WordBreak);
          TextRenderer.DrawText(g, r.After, bodyFont!, new Rectangle((int)after, ty, (int)(change - after - S(10)), h), muted,
            Flags | TextFormatFlags.WordBreak);
          // The change as a small chip in its state colour, the note under it.
          string chip = ReportComparison.ChangeText(r.Change).ToUpperInvariant();
          Size cs = TextRenderer.MeasureText(chip, chipFont!, Size.Empty, Flags);
          RectangleF chipBox = new RectangleF(change, ty, cs.Width + S(10), chipFont!.Height + S(4));
          Color tint = ChangeColor(r.Change);
          using (GraphicsPath cp = Theme.RoundedRect(chipBox, S(Theme.RadiusSmall)))
            g.FillPath(PaintCache.Brush(Theme.Blend(theme.Surface, tint, r.Change == ChangeKind.Same ? 0.08f : 0.16f)), cp);
          TextRenderer.DrawText(g, chip, chipFont!, new Point((int)(change + S(5)), (int)(ty + S(2))),
            r.Change == ChangeKind.Same ? theme.TextTertiary : TestPaint.ToneText(theme, r.Change == ChangeKind.Better ? TestTone.Good
              : r.Change == ChangeKind.Worse ? TestTone.Hot : TestTone.Warm), Flags);
          if (r.Note.Length > 0)
            TextRenderer.DrawText(g, r.Note, smallFont!, new Rectangle((int)change, (int)(chipBox.Bottom + S(4)), (int)(Width - pad - change), h),
              theme.TextTertiary, Flags | TextFormatFlags.WordBreak);
          y += h;
        }
      }
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        bodyFont?.Dispose();
        smallFont?.Dispose();
        captionFont?.Dispose();
        chipFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }

  /// <summary>The comparison of two health reports.</summary>
  internal sealed class ComparisonDialog : BlockDialog {

    public ComparisonDialog(Theme theme, ReportComparison comparison)
      : base(theme, Tr("What changed"), Describe(comparison), 720) {
      int worse = comparison.Count(ChangeKind.Worse), better = comparison.Count(ChangeKind.Better);
      SummaryLine summary = new SummaryLine(theme, comparison.Summary, worse > 0 ? theme.Hot : better > 0 ? theme.Signal
        : comparison.Changes.Count > 0 ? theme.Warm : theme.TextTertiary);
      Add(summary, w => summary.MeasureHeight(w));
      if (!comparison.BeforeChecksumValid || !comparison.AfterChecksumValid) {
        TextBlock warning = new TextBlock(theme, TextBlock.Role.Body, Tr("One of the reports was changed after it was written: its " +
          "checksum does not match. Its figures may not be what this PC measured.")) { Color = theme.Hot };
        Add(warning, w => warning.MeasureHeight(w), 8);
      }
      TextBlock note = new TextBlock(theme, TextBlock.Role.Body, Tr("Temperatures are compared at the same load. Differences under " +
        "3 °C and benchmark differences under 5 % are normal variation and count as the same."));
      Add(note, w => note.MeasureHeight(w), 8);
      ComparisonTable table = new ComparisonTable(theme, comparison.Rows);
      Add(table, w => table.MeasureHeight(w), 18);
      AddButton("Close", ButtonKind.Primary, Close);
      AddButton("Save as page…", ButtonKind.Secondary, () => SaveRequested?.Invoke(comparison));
      ClientSize = new Size(Px(720), Px(560));
    }

    public Action<ReportComparison>? SaveRequested { get; set; }

    private static string Describe(ReportComparison c) {
      CultureInfo culture = CultureInfo.CurrentCulture;
      string Date(HealthReport r) => r.CreatedUtc.ToLocalTime().ToString(Tr("d MMM yyyy, HH:mm"), culture);
      return Date(c.Before) + "  →  " + Date(c.After);
    }

    /// <summary>A lamp and a sentence in a larger type: the one line that says what happened.</summary>
    private sealed class SummaryLine : Control {
      private readonly Theme theme;
      private readonly string text;
      private readonly Color tint;
      private Font? font;
      private int fontDpi;

      public SummaryLine(Theme theme, string text, Color tint) {
        this.theme = theme;
        this.text = text;
        this.tint = tint;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
          ControlStyles.ResizeRedraw, true);
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = text;
      }

      private Font Font2 {
        get {
          if (font == null || fontDpi != DeviceDpi) {
            font?.Dispose();
            fontDpi = DeviceDpi;
            font = Theme.CreateFont(Theme.SemiboldFamily, 12f, FontStyle.Regular, fontDpi);
          }
          return font;
        }
      }

      public int MeasureHeight(int width) {
        int lamp = (int)(18 * DeviceDpi / 96f);
        return TextRenderer.MeasureText(text, Font2, new Size(Math.Max(20, width - lamp), int.MaxValue),
          TextFormatFlags.NoPadding | TextFormatFlags.WordBreak).Height + 2;
      }

      protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;
        g.Clear(theme.Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        float d = 10 * s;
        g.FillEllipse(PaintCache.Brush(tint), 0, (Font2.Height - d) / 2, d, d);
        TextRenderer.DrawText(g, text, Font2, new Rectangle((int)(18 * s), 0, Width - (int)(18 * s), Height), theme.Text,
          TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
      }

      protected override void Dispose(bool disposing) {
        if (disposing)
          font?.Dispose();
        base.Dispose(disposing);
      }
    }
  }

  // ---- diagnostic bundle ----------------------------------------------------------------------

  /// <summary>One part the user can put in the bundle.</summary>
  internal sealed class BundlePart {
    public BundlePart(string id, string title, string description, bool on) {
      Id = id;
      Title = title;
      Description = description;
      On = on;
    }
    public string Id { get; }
    public string Title { get; }
    public string Description { get; }
    public bool On { get; set; }
  }

  /// <summary>
  /// Diagnostic bundle: tick what goes in, see every file and its size, read
  /// the privacy note, save one ZIP.
  /// </summary>
  internal sealed class BundleDialog : BlockDialog {

    public static readonly string[] HistoryChoices = { "Key readings", "Logged sensors", "All sensors" };

    private readonly IReadOnlyList<BundlePart> parts;
    private readonly Func<string, int, IReadOnlyList<BundleFile>> collect;
    private readonly Dictionary<string, IReadOnlyList<BundleFile>> cache = new Dictionary<string, IReadOnlyList<BundleFile>>();
    private FactList preview;
    private readonly SectionCaption heading;
    private readonly ModernButton save;
    private int historyChoice;

    public BundleDialog(Theme theme, IReadOnlyList<BundlePart> parts, Func<string, int, IReadOnlyList<BundleFile>> collect)
      : base(theme, Tr("Diagnostic bundle"), Tr("One ZIP for a forum, a repair shop or a bug report, with exactly what you choose."), 640) {
      this.parts = parts;
      this.collect = collect;
      whatSection = new SettingsSection(Tr("What goes in"), null) { Theme = theme };
      SettingsSection what = whatSection;
      foreach (BundlePart part in parts) {
        BundlePart p = part;
        what.AddToggle(p.Title, p.Description, () => p.On, value => {
          p.On = value;
          RefreshPreview();
        });
        if (p.Id == DiagnosticBundle.History) {
          what.AddChoice("Which sensors", "Key readings: temperatures, power, fan speeds, loads and clocks of the main parts.",
            HistoryChoices, () => historyChoice, index => {
              historyChoice = index;
              RefreshPreview();
            });
          what.ShowLastRowWhen(() => p.On);
        }
      }
      Add(what, w => what.MeasureHeight(w));
      TextBlock privacy = new TextBlock(theme, TextBlock.Role.Body,
        Tr("Privacy: user names, the computer name, e-mail addresses and paths in your profile folder are replaced with " +
        "placeholders such as %USERNAME%. No serial numbers are included. Nothing is sent: the ZIP stays where you save it " +
        "until you share it yourself."));
      Add(privacy, w => privacy.MeasureHeight(w), 14);
      heading = new SectionCaption(theme, Tr("Files in the ZIP"));
      Add(heading, w => (int)(20 * heading.DeviceDpi / 96f), 18);
      preview = new FactList(theme, Array.Empty<FactList.Item>());
      Add(preview, w => preview.MeasureHeight(w), 4);
      save = AddButton("Save ZIP…", ButtonKind.Primary, () => SaveRequested?.Invoke(Files()));
      AddButton("Cancel", ButtonKind.Subtle, Close);
      RefreshPreview();
      ClientSize = new Size(Px(640), Px(640));
    }

    private readonly SettingsSection whatSection;

    /// <summary>The files of the ticked parts; the application writes the ZIP.</summary>
    public Action<List<BundleFile>>? SaveRequested { get; set; }

    public int HistoryChoice => historyChoice;

    private IReadOnlyList<BundleFile> Collect(BundlePart part) {
      string key = part.Id == DiagnosticBundle.History ? part.Id + ":" + historyChoice.ToString(CultureInfo.InvariantCulture) : part.Id;
      if (!cache.TryGetValue(key, out IReadOnlyList<BundleFile>? files)) {
        Cursor.Current = Cursors.WaitCursor;
        try {
          files = collect(part.Id, historyChoice);
        } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
          files = new[] { new BundleFile(part.Id + "-problem.txt", "This part could not be collected: " + ex.Message) };
        } finally {
          Cursor.Current = Cursors.Default;
        }
        cache[key] = files;
      }
      return files;
    }

    public List<BundleFile> Files() {
      List<BundleFile> list = new List<BundleFile>();
      foreach (BundlePart part in parts)
        if (part.On)
          list.AddRange(Collect(part));
      return list;
    }

    private void RefreshPreview() {
      List<BundleFile> files = Files();
      List<FactList.Item> items = new List<FactList.Item> {
        new FactList.Item(DiagnosticBundle.ReadmeName, "", null, "1 KB")
      };
      long bytes = 0;
      foreach (BundleFile f in files) {
        bytes += f.Data.Length;
        items.Add(new FactList.Item(f.Name, "", null, DiagnosticBundle.Size(f.Data.Length)));
      }
      FactList old = preview;
      preview = new FactList(UiTheme, items);
      Replace(old, preview, w => preview.MeasureHeight(w));
      heading.Text = Tr("Files in the ZIP") + "  ·  " + TrN(files.Count + 1, "{0} file", "{0} files") + "  ·  " +
        TrF("{0} before compression", DiagnosticBundle.Size(bytes));
      heading.Invalidate();
      save.Enabled = files.Count > 0;
      whatSection.RefreshValues();
      LayoutBlocks();
    }

    /// <summary>An uppercase caption heading between blocks.</summary>
    private sealed class SectionCaption : Control {
      private readonly Theme theme;
      public SectionCaption(Theme theme, string text) {
        this.theme = theme;
        Text = text;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
      }
      protected override void OnPaint(PaintEventArgs e) {
        e.Graphics.Clear(theme.Background);
        using (Font f = Theme.CaptionFont(DeviceDpi, 7.5f))
          TextRenderer.DrawText(e.Graphics, Theme.Caption(Text), f, new Point(0, 2), theme.TextTertiary,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
      }
    }
  }
}
