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
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>A Run button with Cancel and a progress line in a module's head, shared by the benchmark modules.</summary>
  internal abstract class TestTaskModule : EnergyModule {

    protected readonly ModernButton RunButton;
    protected readonly ModernButton CancelButton;
    protected string? Progress;
    protected bool Running;
    protected string? Problem;
    protected string? Blocked;

    protected TestTaskModule(string runText) {
      RunButton = new ModernButton { Kind = ButtonKind.Primary, Text = runText };
      RunButton.Click += delegate { RunClicked?.Invoke(this, EventArgs.Empty); };
      CancelButton = new ModernButton { Text = Tr("Cancel"), Visible = false };
      CancelButton.Click += delegate { CancelClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(RunButton);
      Controls.Add(CancelButton);
    }

    public event EventHandler? RunClicked;
    public event EventHandler? CancelClicked;

    protected void SetTask(bool running, string? progress, string? problem, string? blocked) {
      Running = running;
      Progress = progress;
      Problem = problem;
      Blocked = blocked;
      RunButton.Visible = !running;
      RunButton.Enabled = blocked == null;
      CancelButton.Visible = running;
    }

    /// <summary>Places Run (or Cancel) at the top right; returns the left edge of the button.</summary>
    protected int PlaceTaskButtons(int width) {
      int pad = S(Theme.ModulePadding);
      ModernButton shown = Running ? CancelButton : RunButton;
      Size size = shown.GetPreferredSize(Size.Empty);
      Rectangle r = new Rectangle(width - pad - Math.Max(size.Width, S(96)), pad - S(2), Math.Max(size.Width, S(96)), size.Height);
      foreach (ModernButton b in new[] { RunButton, CancelButton })
        if (b.Bounds != r)
          b.Bounds = r;
      return r.Left;
    }

    /// <summary>The progress or why Run is unavailable, left of the button.</summary>
    protected void PaintTaskLine(Graphics g, int buttonLeft) {
      string? text = Running ? Progress ?? Tr("Working…") : Blocked;
      if (text == null)
        return;
      int pad = S(Theme.ModulePadding);
      Size size = Measure(text, SmallFont);
      int width = Math.Min(size.Width, buttonLeft - S(12) - pad - S(200));
      if (width <= S(40))
        return;
      int y = pad - S(2) + (RunButton.Height - SmallFont.Height) / 2;
      if (Running)
        Lamp(g, buttonLeft - S(12) - width - S(12), y, SmallFont, Theme.Signal);
      Write(g, text, SmallFont, new Rectangle(buttonLeft - S(12) - width, y, width, SmallFont.Height),
        Running ? Theme.TextSecondary : Theme.TextTertiary);
    }

    /// <summary>A warm line with a problem from the last run; returns the height used.</summary>
    protected int ProblemHeight(int width) {
      return Problem == null ? 0 : WrapHeight(Problem, SmallFont, width - S(14)) + S(12);
    }

    protected void PaintProblem(Graphics g, Rectangle bounds) {
      if (Problem == null || bounds.Height <= 0)
        return;
      Lamp(g, bounds.Left, bounds.Top, SmallFont, Theme.Warm);
      Wrap(g, Problem, SmallFont, new Rectangle(bounds.Left + S(14), bounds.Top, bounds.Width - S(14), bounds.Height),
        TestPaint.ToneText(Theme, TestTone.Warm));
    }
  }

  /// <summary>
  /// Quick scores to compare over time: the processor on one core and on all
  /// of them, memory read, write and copy speed and latency, and optionally
  /// the graphics card. Each score has the history as a sparkline and its
  /// change since the first and the last run; a processor score that fell
  /// points to the Health page.
  /// </summary>
  internal sealed class TestBenchmarkCard : TestTaskModule {

    private sealed class Score {
      public Score(string caption, string unit, Func<BenchmarkResult, double> value, bool higherIsBetter, Func<double, string> format) {
        Caption = caption;
        Unit = unit;
        Value = value;
        HigherIsBetter = higherIsBetter;
        Format = format;
      }

      public string Caption { get; }
      public string Unit { get; }
      public Func<BenchmarkResult, double> Value { get; }
      public bool HigherIsBetter { get; }
      public Func<double, string> Format { get; }
    }

    private static Score[]? processor, memory;

    private static Score[] Processor => processor ??= new[] {
      new Score(Tr("One core"), Tr("points"), r => r.CpuSingleThreadScore, true, TestText.Score),
      new Score(Tr("All cores"), Tr("points"), r => r.CpuMultiThreadScore, true, TestText.Score),
      new Score(Tr("Graphics card"), "GFLOPS", r => r.GpuGflops ?? double.NaN, true, TestText.Score)
    };

    private static Score[] Memory => memory ??= new[] {
      new Score(Tr("Read"), "GB/s", r => r.MemoryReadGBps, true, TestText.OneDecimal),
      new Score(Tr("Write"), "GB/s", r => r.MemoryWriteGBps, true, TestText.OneDecimal),
      new Score(TrC("column", "Copy"), "GB/s", r => r.MemoryCopyGBps, true, TestText.OneDecimal),
      new Score(Tr("Latency"), "ns", r => r.MemoryLatencyNanoseconds, false, TestText.OneDecimal)
    };

    private readonly ModernButton healthButton;
    private IReadOnlyList<BenchmarkResult> history = Array.Empty<BenchmarkResult>();
    private bool gpu;
    private string? dropNote;
    private Rectangle processorCaption, memoryCaption, footerBounds, dropBounds, problemBounds, emptyBounds;
    private readonly List<(Rectangle Bounds, Score Score)> tiles = new List<(Rectangle, Score)>();
    private int buttonLeft;

    public TestBenchmarkCard() : base(Tr("Run benchmark")) {
      AccessibleName = Tr("Benchmarks");
      healthButton = new ModernButton { Text = Tr("Open the Health page"), Kind = ButtonKind.Secondary, Visible = false };
      healthButton.Click += delegate { HealthClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(healthButton);
      RunButton.TabIndex = 0;
      CancelButton.TabIndex = 1;
      healthButton.TabIndex = 2;
    }

    public event EventHandler? HealthClicked;

    public void Bind(IReadOnlyList<BenchmarkResult> results, bool running, string? progress, string? problem, string? blocked) {
      history = results;
      SetTask(running, progress, problem, blocked);
      gpu = false;
      foreach (BenchmarkResult r in results)
        if (r.GpuGflops is double g && g > 0)
          gpu = true;
      dropNote = TestText.CpuDropNote(results);
      healthButton.Visible = dropNote != null;
      StringBuilder b = new StringBuilder();
      b.Append(running).Append('|').Append(progress).Append('|').Append(problem).Append('|').Append(blocked).Append('|')
        .Append(gpu).Append('|').Append(dropNote).Append('|').Append(results.Count);
      if (results.Count > 0)
        b.Append('|').Append(results[results.Count - 1].TimeUtc.Ticks);
      Changed(b.ToString());
    }

    protected override int Arrange(int width) {
      int pad = S(Theme.ModulePadding);
      int inner = width - 2 * pad;
      buttonLeft = PlaceTaskButtons(width);
      int y = pad + Math.Max(HeadHeight, RunButton.Height) + S(20);
      tiles.Clear();
      int columns = inner >= S(560) ? 4 : 2;
      int gap = S(20);
      int tileWidth = (inner - gap * (columns - 1)) / columns;
      // Without a history there is no trend or change to show: the tiles stay short.
      int tileHeight = history.Count == 0 ? CaptionFont.Height + S(4) + TileFont.Height
        : CaptionFont.Height + S(4) + TileFont.Height + S(4) + S(24) + S(8) + SmallFont.Height * 2 + S(2);

      int Group(ref Rectangle caption, Score[] scores, int top) {
        caption = new Rectangle(pad, top, inner, CaptionFont.Height);
        int ty = top + CaptionFont.Height + S(10);
        int n = 0;
        foreach (Score score in scores) {
          if (score.Unit == "GFLOPS" && !gpu)
            continue;
          tiles.Add((new Rectangle(pad + n % columns * (tileWidth + gap), ty + n / columns * (tileHeight + S(18)),
            tileWidth, tileHeight), score));
          n++;
        }
        int rows = (n + columns - 1) / columns;
        return ty + rows * (tileHeight + S(18)) - S(18);
      }

      if (history.Count == 0) {
        int h = WrapHeight(EmptyText, BodyFont, Math.Min(inner, S(760)));
        emptyBounds = new Rectangle(pad, y, Math.Min(inner, S(760)), h);
        y += h + S(18);
      } else {
        emptyBounds = Rectangle.Empty;
      }
      y = Group(ref processorCaption, Processor, y) + S(22);
      y = Group(ref memoryCaption, Memory, y);

      if (dropNote != null) {
        y += S(20);
        int h = WrapHeight(dropNote, BodyFont, Math.Min(inner, S(860)) - S(14));
        dropBounds = new Rectangle(pad, y, Math.Min(inner, S(860)), h);
        y += h + S(10);
        Size hb = healthButton.GetPreferredSize(Size.Empty);
        Rectangle r = new Rectangle(pad + S(14), y, hb.Width, hb.Height);
        if (healthButton.Bounds != r)
          healthButton.Bounds = r;
        y += hb.Height;
      } else {
        dropBounds = Rectangle.Empty;
      }
      int ph = ProblemHeight(inner);
      problemBounds = ph > 0 ? new Rectangle(pad, y + S(16), inner, ph - S(12)) : Rectangle.Empty;
      y += ph > 0 ? ph + S(4) : 0;
      y += S(18);
      footerBounds = new Rectangle(pad, y, inner, SmallFont.Height);
      return footerBounds.Bottom + pad;
    }

    private static string EmptyText => Tr("No benchmark yet. Run one now to have a baseline: later runs show at a glance " +
      "whether cooling, a driver or a setting changed your scores. It takes about a minute; close heavy programs first.");

    protected override void PaintContent(Graphics g, Rectangle clip) {
      int pad = S(Theme.ModulePadding);
      DrawHead(g, Tr("Benchmarks"), Tr("About a minute  ·  compare over time"), pad, pad, buttonLeft - S(12) - pad);
      PaintTaskLine(g, buttonLeft);
      if (emptyBounds.Height > 0)
        Wrap(g, EmptyText, BodyFont, emptyBounds, Theme.TextSecondary);
      Write(g, Theme.Caption(Tr("Processor")), CaptionFont, processorCaption, Theme.TextTertiary);
      Write(g, Theme.Caption(Tr("Memory")), CaptionFont, memoryCaption, Theme.TextTertiary);
      Rule(g, memoryCaption.Top - S(11), pad, Width - pad);
      foreach ((Rectangle bounds, Score score) in tiles)
        PaintTile(g, bounds, score);
      if (dropNote != null) {
        Lamp(g, dropBounds.Left, dropBounds.Top, BodyFont, Theme.Warm);
        Wrap(g, dropNote, BodyFont, new Rectangle(dropBounds.Left + S(14), dropBounds.Top, dropBounds.Width - S(14),
          dropBounds.Height), Theme.Text);
      }
      PaintProblem(g, problemBounds);
      if (history.Count > 0) {
        BenchmarkResult last = history[history.Count - 1];
        string text = TrF("Last run {0}", TestText.DateTimeText(last.TimeUtc.ToLocalTime())) +
          (last.AppVersion.Length > 0 ? "  ·  " + TrF("version {0}", last.AppVersion) : "") + "  ·  " +
          string.Format(CultureInfo.CurrentCulture, TrNFormat(history.Count, "{0:N0}\u00A0run kept in {1}",
            "{0:N0}\u00A0runs kept in {1}"), history.Count, StressService.HistoryFileName);
        Write(g, text, SmallFont, footerBounds, Theme.TextTertiary);
      } else {
        Write(g, TrF("Results stay on this PC, in {0} in the data folder.", StressService.HistoryFileName), SmallFont,
          footerBounds, Theme.TextTertiary);
      }
    }

    private void PaintTile(Graphics g, Rectangle b, Score score) {
      double value = history.Count > 0 ? score.Value(history[history.Count - 1]) : double.NaN;
      string number = score.Format(value);
      bool has = number != TestText.Dash;
      Write(g, Theme.Caption(score.Caption), CaptionFont, new Point(b.Left, b.Top), Theme.TextTertiary);
      int y = b.Top + CaptionFont.Height + S(4);
      Size size = Measure(number, TileFont);
      Write(g, number, TileFont, new Point(b.Left, y), has ? Theme.Text : Theme.TextTertiary);
      float baseline = y + Theme.Ascent(TileFont);
      if (has)
        Write(g, score.Unit, TileUnitFont, new Point(b.Left + size.Width + S(4), (int)Math.Round(baseline - Theme.Ascent(TileUnitFont))),
        Theme.TextTertiary);
      if (history.Count == 0)
        return;
      y += TileFont.Height + S(4);
      float[] values = TestText.History(history, score.Value);
      RectangleF spark = new RectangleF(b.Left + S(3), y + S(3), Math.Min(b.Width - S(10), S(220)), S(24) - S(6));
      int valid = 0;
      foreach (float v in values)
        if (!float.IsNaN(v))
          valid++;
      if (valid >= 1) {
        g.FillRectangle(PaintCache.Brush(Theme.Blend(Theme.Surface, Theme.SurfaceSunken, 0.35f)),
          spark.Left - S(3), y, spark.Width + S(6), S(24));
        ScoreChange change = TestText.Change(history, score.Value, score.HigherIsBetter);
        Color line = TestText.ChangeTone(change.SinceFirst) == TestTone.Warm ? Theme.Warm : Theme.Signal;
        if (!score.HigherIsBetter) {
          // Draw latency upside down, so better is always up.
          for (int i = 0; i < values.Length; i++)
            values[i] = float.IsNaN(values[i]) ? float.NaN : -values[i];
        }
        TestPaint.Sparkline(g, Theme, spark, values, line, SF(1), 0.08f);
      }
      y += S(24) + S(8);
      ScoreChange c = TestText.Change(history, score.Value, score.HigherIsBetter);
      string? first = TestText.SinceFirstText(c);
      string? previous = TestText.SincePreviousText(c);
      TestTone tone = TestText.ChangeTone(c.SinceFirst);
      Write(g, first ?? (valid == 1 ? Tr("First run: the baseline") : has || history.Count == 0 ? "" : Tr("Not measured in the last run")), SmallFont,
        new Rectangle(b.Left, y, b.Width, SmallFont.Height), tone == TestTone.Warm ? TestPaint.ToneText(Theme, tone)
          : first != null ? Theme.TextSecondary : Theme.TextTertiary);
      if (previous != null && valid > 2)
        Write(g, previous, SmallFont, new Rectangle(b.Left, y + SmallFont.Height + S(2), b.Width, SmallFont.Height),
          Theme.TextTertiary);
    }
  }

  /// <summary>
  /// Storage speed like a disk benchmark: a drive, a test file size, Run;
  /// sequential 1 MiB at queue depth 8 and random 4 KiB at queue depth 32
  /// and 1, read and write, in MB/s on a logarithmic meter; the random read
  /// latency; and earlier runs on the same drive.
  /// </summary>
  internal sealed class TestDriveCard : TestTaskModule {

    private readonly ModernButton volumeButton;
    private readonly SegmentedControl sizeControl;
    private IReadOnlyList<(string Volume, string Label, long FreeBytes)> volumes = Array.Empty<(string, string, long)>();
    private IReadOnlyList<DriveBenchmarkResult> history = Array.Empty<DriveBenchmarkResult>();
    private int volume;
    private Rectangle gridBounds, historyBounds, problemBounds, noteBounds;
    private int buttonLeft;
    private readonly List<DriveBenchmarkResult> earlier = new List<DriveBenchmarkResult>();

    public TestDriveCard() : base(Tr("Run")) {
      AccessibleName = Tr("Storage speed");
      volumeButton = new ModernButton { AccessibleName = Tr("Drive") };
      volumeButton.Click += delegate { ShowVolumeMenu(); };
      sizeControl = new SegmentedControl { Items = new[] { "256 MB", "1 GB", "4 GB" }, SelectedIndex = 1, AccessibleName = Tr("Test file size") };
      sizeControl.SelectedIndexChanged += delegate { SelectionChanged?.Invoke(this, EventArgs.Empty); };
      Controls.Add(volumeButton);
      Controls.Add(sizeControl);
      volumeButton.TabIndex = 0;
      sizeControl.TabIndex = 1;
      RunButton.TabIndex = 2;
      CancelButton.TabIndex = 3;
    }

    /// <summary>The drive or size changed, to remember them.</summary>
    public event EventHandler? SelectionChanged;

    public string? SelectedVolume {
      get { return volume < volumes.Count ? volumes[volume].Volume : null; }
      set {
        for (int i = 0; i < volumes.Count; i++)
          if (string.Equals(volumes[i].Volume, value, StringComparison.OrdinalIgnoreCase))
            volume = i;
        pendingVolume = value;
        UpdateVolumeText();
      }
    }

    private string? pendingVolume;

    public long TestFileBytes {
      get { return TestText.DriveTestSizes[Math.Max(0, Math.Min(TestText.DriveTestSizes.Length - 1, sizeControl.SelectedIndex))]; }
      set {
        int index = Array.IndexOf(TestText.DriveTestSizes, value);
        if (index >= 0)
          sizeControl.SelectedIndex = index;
      }
    }

    public void Bind(IReadOnlyList<(string Volume, string Label, long FreeBytes)> drives, IReadOnlyList<DriveBenchmarkResult> results,
      bool running, string? progress, string? problem, string? blocked) {
      volumes = drives;
      history = results;
      if (pendingVolume != null)
        for (int i = 0; i < volumes.Count; i++)
          if (string.Equals(volumes[i].Volume, pendingVolume, StringComparison.OrdinalIgnoreCase))
            volume = i;
      if (volume >= volumes.Count)
        volume = 0;
      string? noDrive = volumes.Count == 0 ? Tr("No fixed drive found.") : null;
      SetTask(running, progress, problem, blocked ?? noDrive);
      volumeButton.Enabled = !running && volumes.Count > 1;
      sizeControl.Enabled = !running;
      UpdateVolumeText();
      Rebind();
    }

    private void Rebind() {
      earlier.Clear();
      string? selected = SelectedVolume;
      for (int i = history.Count - 1; i >= 0; i--)
        if (selected != null && string.Equals(history[i].Volume, selected, StringComparison.OrdinalIgnoreCase))
          earlier.Add(history[i]);
      StringBuilder b = new StringBuilder();
      b.Append(Running).Append('|').Append(Progress).Append('|').Append(Problem).Append('|').Append(Blocked).Append('|')
        .Append(selected).Append('|').Append(earlier.Count);
      if (earlier.Count > 0)
        b.Append('|').Append(earlier[0].TimeUtc.Ticks);
      Changed(b.ToString());
    }

    private void UpdateVolumeText() {
      volumeButton.Text = volumes.Count == 0 ? Tr("No drive")
        : TestText.VolumeLabel(volumes[volume].Volume, volumes[volume].Label, volumes[volume].FreeBytes) +
          (volumes.Count > 1 ? "   ▾" : "");
      layoutWidth = -1;
      Invalidate();
    }

    private void ShowVolumeMenu() {
      if (volumes.Count < 2)
        return;
      ContextMenuStrip menu = new ContextMenuStrip();
      for (int i = 0; i < volumes.Count; i++) {
        int index = i;
        ToolStripMenuItem item = new ToolStripMenuItem(TestText.VolumeLabel(volumes[i].Volume, volumes[i].Label, volumes[i].FreeBytes)) {
          Checked = i == volume
        };
        item.Click += delegate {
          volume = index;
          pendingVolume = volumes[index].Volume;
          UpdateVolumeText();
          Rebind();
          SelectionChanged?.Invoke(this, EventArgs.Empty);
        };
        menu.Items.Add(item);
      }
      menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
      menu.Show(volumeButton, new Point(0, volumeButton.Height + S(2)));
    }

    private static (string Caption, string Detail)[]? rowTexts;

    private static (string Caption, string Detail)[] Rows => rowTexts ??= new[] {
      ("SEQ1M Q8T1", Tr("Sequential, large files")),
      ("RND4K Q32T1", Tr("Random, many requests")),
      ("RND4K Q1T1", Tr("Random, one at a time")),
      (Tr("Latency"), Tr("Random 4K read, one at a time"))
    };

    protected override int Arrange(int width) {
      int pad = S(Theme.ModulePadding);
      int inner = width - 2 * pad;
      buttonLeft = PlaceTaskButtons(width);
      int y = pad + Math.Max(HeadHeight, RunButton.Height) + S(18);
      Size vb = volumeButton.GetPreferredSize(Size.Empty);
      Size sb = sizeControl.GetPreferredSize(Size.Empty);
      Rectangle v = new Rectangle(pad, y, Math.Min(vb.Width, inner), vb.Height);
      bool beside = v.Width + S(12) + sb.Width <= inner;
      Rectangle sz = beside ? new Rectangle(v.Right + S(12), y + (vb.Height - sb.Height) / 2, sb.Width, sb.Height)
        : new Rectangle(pad, v.Bottom + S(10), sb.Width, sb.Height);
      if (volumeButton.Bounds != v)
        volumeButton.Bounds = v;
      if (sizeControl.Bounds != sz)
        sizeControl.Bounds = sz;
      y = Math.Max(v.Bottom, sz.Bottom) + S(20);
      int rowHeight = S(52);
      gridBounds = new Rectangle(pad, y, inner, CaptionFont.Height + S(10) + Rows.Length * rowHeight);
      y = gridBounds.Bottom + S(4);
      int ph = ProblemHeight(inner);
      problemBounds = ph > 0 ? new Rectangle(pad, y + S(10), inner, ph - S(12)) : Rectangle.Empty;
      y += ph;
      if (earlier.Count > 1) {
        y += S(18);
        int rows = Math.Min(5, earlier.Count);
        historyBounds = new Rectangle(pad, y, inner, CaptionFont.Height + S(8) + rows * (SmallFont.Height + S(8)));
        y = historyBounds.Bottom;
      } else {
        historyBounds = Rectangle.Empty;
      }
      y += S(16);
      noteBounds = new Rectangle(pad, y, inner, WrapHeight(Note, SmallFont, Math.Min(inner, S(860))));
      return noteBounds.Bottom + pad;
    }

    private static string Note => Tr("Writes a temporary test file on the drive and deletes it afterwards. Results " +
      "depend on how full and how warm the drive is; compare runs of the same size.");

    protected override void PaintContent(Graphics g, Rectangle clip) {
      int pad = S(Theme.ModulePadding);
      DrawHead(g, Tr("Storage speed"), Tr("MB/s  ·  read and write  ·  a temporary file"), pad, pad, buttonLeft - S(12) - pad);
      PaintTaskLine(g, buttonLeft);
      DriveBenchmarkResult? r = earlier.Count > 0 ? earlier[0] : null;

      Rectangle grid = gridBounds;
      int labelWidth = Math.Min(S(190), grid.Width / 3);
      int columnWidth = (grid.Width - labelWidth - S(24)) / 2;
      int readX = grid.Left + labelWidth + S(24);
      int writeX = readX + columnWidth;
      Write(g, Theme.Caption(Tr("Read")), CaptionFont, new Point(readX, grid.Top), Theme.TextTertiary);
      Write(g, Theme.Caption(Tr("Write")), CaptionFont, new Point(writeX + S(12), grid.Top), Theme.TextTertiary);
      int rowHeight = S(52);
      int top = grid.Top + CaptionFont.Height + S(10);
      for (int i = 0; i < Rows.Length; i++) {
        int y = top + i * rowHeight;
        Rule(g, y, grid.Left, grid.Right);
        Write(g, i == 3 ? Theme.Caption(Rows[i].Caption) : Rows[i].Caption, NumberFontFor(i),
          new Point(grid.Left, y + S(10)), Theme.Text);
        Write(g, Rows[i].Detail, SmallFont, new Rectangle(grid.Left, y + S(10) + ValueFont.Height + S(1), labelWidth,
          SmallFont.Height), Theme.TextTertiary);
        double read = double.NaN, write = double.NaN;
        if (r != null) {
          switch (i) {
            case 0: read = r.SequentialReadMBps; write = r.SequentialWriteMBps; break;
            case 1: read = r.Random4kQ32ReadMBps; write = r.Random4kQ32WriteMBps; break;
            case 2: read = r.Random4kQ1ReadMBps; write = r.Random4kQ1WriteMBps; break;
            default: read = r.Random4kQ1ReadLatencyMicroseconds; break;
          }
        }
        if (i < 3) {
          Cell(g, readX, y, columnWidth - S(12), read, "MB/s");
          Cell(g, writeX + S(12), y, columnWidth - S(12), write, "MB/s");
        } else {
          string number = double.IsNaN(read) || read <= 0 ? TestText.Dash
            : read >= 100 ? read.ToString("N0", CultureInfo.CurrentCulture) : read.ToString("0.0", CultureInfo.CurrentCulture);
          int ny = y + (rowHeight - TileUnitFont.Height) / 2 - S(2);
          Size size = Measure(number, ValueFont2);
          Write(g, number, ValueFont2, new Point(readX, ny), number == TestText.Dash ? Theme.TextTertiary : Theme.Text);
          if (number != TestText.Dash)
            Write(g, "µs", TileUnitFont, new Point(readX + size.Width + S(4), ny + (int)(Theme.Ascent(ValueFont2) -
              Theme.Ascent(TileUnitFont))), Theme.TextTertiary);
          Write(g, r == null ? "" : Tr("Lower is better"), SmallFont, new Point(writeX + S(12), y + (rowHeight - SmallFont.Height) / 2),
            Theme.TextTertiary);
        }
      }
      Rule(g, top + Rows.Length * rowHeight, grid.Left, grid.Right);

      PaintProblem(g, problemBounds);

      if (historyBounds.Height > 0) {
        Rectangle h = historyBounds;
        string[] heads = { Tr("Earlier on this drive"), Tr("SEQ read"), Tr("SEQ write"), Tr("RND4K Q1 read"), Tr("File") };
        int[] rights = { 0, h.Left + h.Width * 50 / 100, h.Left + h.Width * 66 / 100, h.Left + h.Width * 84 / 100, h.Right };
        Write(g, Theme.Caption(heads[0]), CaptionFont, new Point(h.Left, h.Top), Theme.TextTertiary);
        for (int c = 1; c < heads.Length; c++)
          TextRight(g, Theme.Caption(heads[c]), CaptionFont, rights[c], h.Top, Theme.TextTertiary);
        int y = h.Top + CaptionFont.Height + S(8);
        for (int i = 0; i < Math.Min(5, earlier.Count); i++) {
          DriveBenchmarkResult e = earlier[i];
          Write(g, TestText.DateTimeText(e.TimeUtc.ToLocalTime()), SmallFont, new Point(h.Left, y),
            i == 0 ? Theme.TextSecondary : Theme.TextTertiary);
          TextRight(g, TestText.MBps(e.SequentialReadMBps), SmallFont, rights[1], y, Theme.TextSecondary);
          TextRight(g, TestText.MBps(e.SequentialWriteMBps), SmallFont, rights[2], y, Theme.TextSecondary);
          TextRight(g, TestText.MBps(e.Random4kQ1ReadMBps), SmallFont, rights[3], y, Theme.TextSecondary);
          TextRight(g, TestText.Bytes(e.TestFileBytes), SmallFont, rights[4], y, Theme.TextTertiary);
          y += SmallFont.Height + S(8);
        }
      }
      Wrap(g, Note, SmallFont, new Rectangle(noteBounds.Left, noteBounds.Top, Math.Min(noteBounds.Width, S(860)),
        noteBounds.Height), Theme.TextTertiary);
    }

    private Font ValueFont2 = null!;

    protected override void CreateFonts(int dpi) {
      ValueFont2 = Theme.CreateFont(Theme.FigureLightFamily, 17f, FontStyle.Regular, dpi);
    }

    protected override void DisposeFonts() {
      ValueFont2?.Dispose();
      base.DisposeFonts();
    }

    private Font NumberFontFor(int row) {
      return row == 3 ? CaptionFont : ValueFont;
    }

    /// <summary>A speed and, under it, a meter on a logarithmic scale from 1 to 10,000 MB/s.</summary>
    private void Cell(Graphics g, int x, int y, int width, double mbps, string unit) {
      string number = TestText.MBps(mbps);
      bool has = number != TestText.Dash;
      int ny = y + S(8);
      Size size = Measure(number, ValueFont2);
      int right = x + Math.Min(width, S(220));
      Write(g, number, ValueFont2, new Point(x, ny), has ? Theme.Text : Theme.TextTertiary);
      if (has)
        Write(g, unit, TileUnitFont, new Point(x + size.Width + S(4), ny + (int)(Theme.Ascent(ValueFont2) - Theme.Ascent(TileUnitFont))),
          Theme.TextTertiary);
      double fraction = has ? Math.Log10(Math.Max(1, mbps)) / 4 : 0;
      TestPaint.Meter(g, Theme, new Rectangle(x, ny + ValueFont2.Height + S(3), right - x, S(4)), fraction, 24,
        Theme.Signal, SF(1));
    }
  }

  /// <summary>
  /// Certificates issued on this PC, newest first: each as a card with its
  /// seal, test, date and number, Open and Verify. Verify reads the saved
  /// file and says whether it is unchanged or was edited.
  /// </summary>
  internal sealed class TestCertificatesCard : EnergyModule {

    private const int MaxShown = 12;

    private readonly ModernButton folderButton;
    private readonly List<(ModernButton Open, ModernButton Verify)> buttons = new List<(ModernButton, ModernButton)>();
    private IReadOnlyList<StressCertificate> certificates = Array.Empty<StressCertificate>();
    private readonly Dictionary<string, bool?> verified = new Dictionary<string, bool?>();
    private readonly List<Rectangle> cards = new List<Rectangle>();
    private Rectangle emptyBounds;
    private int folderLeft;

    public TestCertificatesCard() {
      AccessibleName = Tr("Certificates");
      folderButton = new ModernButton { Text = Tr("Open folder"), Kind = ButtonKind.Subtle };
      folderButton.Click += delegate { FolderClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(folderButton);
    }

    public event EventHandler? FolderClicked;
    public event EventHandler<StressCertificate>? OpenClicked;
    public event EventHandler<StressCertificate>? VerifyClicked;

    public void Bind(IReadOnlyList<StressCertificate> list) {
      certificates = list;
      int shown = Math.Min(MaxShown, list.Count);
      while (buttons.Count < shown) {
        int index = buttons.Count;
        ModernButton open = new ModernButton { Text = Tr("Open") };
        ModernButton verify = new ModernButton { Text = Tr("Verify"), Kind = ButtonKind.Subtle };
        open.Click += delegate {
          if (index < certificates.Count)
            OpenClicked?.Invoke(this, certificates[index]);
        };
        verify.Click += delegate {
          if (index < certificates.Count)
            VerifyClicked?.Invoke(this, certificates[index]);
        };
        open.Theme = verify.Theme = Theme;
        open.SurfaceColor = verify.SurfaceColor = Theme.Surface;
        open.BackColor = verify.BackColor = Theme.Surface;
        Controls.Add(open);
        Controls.Add(verify);
        buttons.Add((open, verify));
      }
      for (int i = 0; i < buttons.Count; i++) {
        bool visible = i < shown;
        buttons[i].Open.Visible = visible;
        buttons[i].Verify.Visible = visible;
        buttons[i].Open.AccessibleName = visible ? TrF("Open certificate {0}", list[i].Id) : Tr("Open");
        buttons[i].Verify.AccessibleName = visible ? TrF("Verify certificate {0}", list[i].Id) : Tr("Verify");
        buttons[i].Open.TabIndex = 1 + 2 * i;
        buttons[i].Verify.TabIndex = 2 + 2 * i;
      }
      StringBuilder b = new StringBuilder();
      foreach (StressCertificate c in list)
        b.Append(c.Id).Append(verified.TryGetValue(c.Id, out bool? v) ? v?.ToString() ?? "missing" : "").Append('|');
      Changed(b.ToString());
    }

    /// <summary>The result of Verify: true unchanged, false edited, null file missing.</summary>
    public void SetVerified(string id, bool? unchanged) {
      verified[id] = unchanged;
      Bind(certificates);
      Invalidate();
    }

    protected override void OnThemeChanged() {
      foreach ((ModernButton open, ModernButton verify) in buttons)
        foreach (ModernButton b in new[] { open, verify }) {
          b.Theme = Theme;
          b.SurfaceColor = Theme.Surface;
          b.BackColor = Theme.Surface;
        }
    }

    protected override int Arrange(int width) {
      int pad = S(Theme.ModulePadding);
      int inner = width - 2 * pad;
      Size fb = folderButton.GetPreferredSize(Size.Empty);
      Rectangle f = new Rectangle(width - pad - fb.Width, pad - S(2), fb.Width, fb.Height);
      if (folderButton.Bounds != f)
        folderButton.Bounds = f;
      folderLeft = f.Left;
      int y = pad + Math.Max(HeadHeight, fb.Height) + S(18);
      cards.Clear();
      int shown = Math.Min(MaxShown, certificates.Count);
      if (shown == 0) {
        int h = WrapHeight(EmptyText, BodyFont, Math.Min(inner, S(760)));
        emptyBounds = new Rectangle(pad, y, Math.Min(inner, S(760)), h);
        return emptyBounds.Bottom + pad;
      }
      emptyBounds = Rectangle.Empty;
      int gap = S(12);
      int columns = Math.Max(1, Math.Min(4, (inner + gap) / (S(300) + gap)));
      int cardWidth = (inner - gap * (columns - 1)) / columns;
      Size ob = buttons[0].Open.GetPreferredSize(Size.Empty);
      int cardHeight = S(14) + TitleFont.Height + S(2) + CaptionFont.Height + S(10) + SmallFont.Height * 2 + S(6) +
        S(12) + ob.Height + S(14);
      for (int i = 0; i < shown; i++) {
        Rectangle card = new Rectangle(pad + i % columns * (cardWidth + gap), y + i / columns * (cardHeight + gap), cardWidth, cardHeight);
        cards.Add(card);
        Size open = buttons[i].Open.GetPreferredSize(Size.Empty);
        Size verify = buttons[i].Verify.GetPreferredSize(Size.Empty);
        Rectangle o = new Rectangle(card.Left + S(14), card.Bottom - S(14) - open.Height, open.Width, open.Height);
        Rectangle v = new Rectangle(o.Right + S(6), o.Top, verify.Width, verify.Height);
        if (buttons[i].Open.Bounds != o)
          buttons[i].Open.Bounds = o;
        if (buttons[i].Verify.Bounds != v)
          buttons[i].Verify.Bounds = v;
      }
      int rows = (shown + columns - 1) / columns;
      y += rows * (cardHeight + gap) - gap;
      if (certificates.Count > shown)
        y += S(10) + SmallFont.Height;
      return y + pad;
    }

    private static string EmptyText => Tr("No certificates yet. Pass a 30- or 60-minute test and it is kept here, with " +
      "the system, the run and its peaks, as an image and a web page you can share.");

    protected override void PaintContent(Graphics g, Rectangle clip) {
      int pad = S(Theme.ModulePadding);
      DrawHead(g, Tr("Certificates"), certificates.Count == 0 ? Tr("Passed 30- and 60-minute runs")
        : TrN(certificates.Count, "{0:N0}\u00A0certificate", "{0:N0}\u00A0certificates") + "  ·  " + Tr("newest first"), pad, pad,
        folderLeft - S(12) - pad);
      if (emptyBounds.Height > 0) {
        Wrap(g, EmptyText, BodyFont, emptyBounds, Theme.TextSecondary);
        return;
      }
      for (int i = 0; i < cards.Count; i++) {
        Rectangle card = cards[i];
        StressCertificate c = certificates[i];
        RectangleF shape = new RectangleF(card.X + 0.5f, card.Y + 0.5f, card.Width - 1, card.Height - 1);
        using (System.Drawing.Drawing2D.GraphicsPath path = Theme.RoundedRect(shape, SF(Theme.RadiusModule)))
          g.DrawPath(PaintCache.Pen(Theme.Border, Math.Max(1f, SF(1))), path);
        // The seal, small: one tick per minute, all lit.
        int seal = S(44);
        RectangleF ring = new RectangleF(card.Right - S(14) - seal, card.Top + S(14), seal, seal);
        int minutes = Math.Max(12, Math.Min(60, (int)Math.Round(c.Duration.TotalMinutes)));
        TestPaint.Ring(g, Theme, ring, 1, minutes, Theme.Signal, Theme.Surface, SF(0.42f));
        string min = Math.Round(c.Duration.TotalMinutes).ToString("0", CultureInfo.CurrentCulture);
        Write(g, min, ValueFont, new Rectangle((int)ring.Left, (int)(ring.Top + (seal - ValueFont.Height) / 2), seal,
          ValueFont.Height), Theme.Text, TextFormatFlags.HorizontalCenter);
        int x = card.Left + S(14), y = card.Top + S(14);
        int textWidth = (int)ring.Left - S(10) - x;
        Write(g, TestText.CertificateHeading(c.Kind), TitleFont, new Rectangle(x, y - S(2), textWidth, TitleFont.Height), Theme.Text);
        y += TitleFont.Height + S(2) - S(2);
        Write(g, EnergyText.Caption(TestText.CertificateTitle(c)), CaptionFont, new Rectangle(x, y, textWidth, CaptionFont.Height),
          Theme.TextTertiary);
        y += CaptionFont.Height + S(10);
        Write(g, TestText.DateTimeText(c.IssuedUtc.ToLocalTime()) + "  ·  " + TrF("No. {0}", c.Id), SmallFont,
          new Rectangle(x, y, card.Right - S(14) - x, SmallFont.Height), Theme.TextSecondary);
        y += SmallFont.Height + S(4);
        string? cpu = TestText.SystemValue(c, "Processor") ?? TestText.SystemValue(c, "CPU") ??
          TestText.SystemValue(c, "Graphics");
        if (verified.TryGetValue(c.Id, out bool? state)) {
          TestTone tone = state == true ? TestTone.Good : state == false ? TestTone.Hot : TestTone.Warm;
          string text = state == true ? Tr("Unchanged: the checksum matches")
            : state == false ? Tr("Edited: the checksum does not match") : Tr("The file is no longer in the folder");
          Lamp(g, x, y, SmallFont, TestPaint.Tone(Theme, tone));
          Write(g, text, SmallFont, new Rectangle(x + S(12), y, card.Right - S(14) - x - S(12), SmallFont.Height),
            TestPaint.ToneText(Theme, tone));
        } else if (cpu != null) {
          Write(g, cpu, SmallFont, new Rectangle(x, y, card.Right - S(14) - x, SmallFont.Height), Theme.TextTertiary);
        }
      }
      if (certificates.Count > cards.Count && cards.Count > 0)
        Write(g, "+ " + TrN(certificates.Count - cards.Count, "{0:N0}\u00A0older certificate in the folder",
          "{0:N0}\u00A0older certificates in the folder"), SmallFont, new Point(pad, cards[cards.Count - 1].Bottom + S(10)), Theme.TextTertiary);
    }
  }

  /// <summary>
  /// Every finished stability run, newest first: date, test, how long it ran,
  /// the outcome, errors and hardware errors, where it failed, and the BIOS
  /// and memory speed at the time; a filter by test; and a line where
  /// something changed ("First pass since the BIOS changed").
  /// </summary>
  internal sealed class TestHistoryCard : EnergyModule {

    private const int MaxRows = 15;
    private static string[] Filters => new[] { Tr("All"), Tr("Processor"), Tr("Cores"), Tr("Memory"), Tr("Graphics"), Tr("Power") };

    private readonly SegmentedControl filter;
    private IReadOnlyList<TestRunEntry> runs = Array.Empty<TestRunEntry>();
    private IReadOnlyList<string> coreKinds = Array.Empty<string>();
    private readonly List<TestRunEntry> visible = new List<TestRunEntry>();
    private (string Text, TestTone Tone)?[] highlights = Array.Empty<(string, TestTone)?>();
    private readonly List<(Rectangle Row, int Index)> rows = new List<(Rectangle, int)>();
    private Rectangle headerBounds, emptyBounds, moreBounds;
    private bool wide;
    private int hidden;

    public TestHistoryCard() {
      AccessibleName = Tr("Test history");
      filter = new SegmentedControl { Items = Filters, SelectedIndex = 0, AccessibleName = Tr("Show runs of") };
      filter.SelectedIndexChanged += delegate { Rebind(); };
      Controls.Add(filter);
    }

    public void Bind(IReadOnlyList<TestRunEntry> newestFirst, IReadOnlyList<string> kinds) {
      runs = newestFirst;
      coreKinds = kinds;
      Rebind();
    }

    /// <summary>Shows runs of one test only: 0 for all, else 1 + the index in <see cref="TestText.Kinds"/>.</summary>
    public int Filter {
      get { return filter.SelectedIndex; }
      set { filter.SelectedIndex = value; Rebind(); }
    }

    private void Rebind() {
      // Highlights compare runs of one kind, so they come from the whole list.
      (string Text, TestTone Tone)?[] all = TestText.HistoryHighlights(runs);
      visible.Clear();
      List<(string, TestTone)?> shownHighlights = new List<(string, TestTone)?>();
      int selected = Math.Max(0, filter.SelectedIndex);
      for (int i = 0; i < runs.Count; i++) {
        if (selected > 0 && runs[i].Kind != TestText.Kinds[selected - 1])
          continue;
        visible.Add(runs[i]);
        shownHighlights.Add(all[i]);
      }
      highlights = shownHighlights.ToArray();
      StringBuilder b = new StringBuilder();
      b.Append(selected).Append('|').Append(coreKinds.Count).Append('|');
      foreach (TestRunEntry r in visible)
        b.Append(r.StartedUtc.Ticks).Append(r.Outcome).Append(',');
      Changed(b.ToString());
    }

    protected override int Arrange(int width) {
      int pad = S(Theme.ModulePadding);
      int inner = width - 2 * pad;
      int y = pad + HeadHeight + S(14);
      Size fs = filter.GetPreferredSize(Size.Empty);
      Rectangle f = new Rectangle(pad, y, Math.Min(fs.Width, inner), fs.Height);
      if (filter.Bounds != f)
        filter.Bounds = f;
      y = f.Bottom + S(16);
      rows.Clear();
      wide = inner >= S(900);
      if (visible.Count == 0) {
        emptyBounds = new Rectangle(pad, y, inner, WrapHeight(EmptyText(), BodyFont, Math.Min(inner, S(760))));
        headerBounds = moreBounds = Rectangle.Empty;
        return emptyBounds.Bottom + pad;
      }
      emptyBounds = Rectangle.Empty;
      headerBounds = new Rectangle(pad, y, inner, CaptionFont.Height);
      y = headerBounds.Bottom + S(8);
      int line = SmallFont.Height;
      int count = Math.Min(MaxRows, visible.Count);
      for (int i = 0; i < count; i++) {
        int h = S(10) + line + (wide ? 0 : S(3) + line) + (highlights[i] != null ? S(5) + line : 0) + S(10);
        rows.Add((new Rectangle(pad, y, inner, h), i));
        y += h;
      }
      hidden = visible.Count - count;
      moreBounds = hidden > 0 ? new Rectangle(pad, y + S(10), inner, line) : Rectangle.Empty;
      return (hidden > 0 ? moreBounds.Bottom : y) + pad;
    }

    private string EmptyText() {
      int selected = Math.Max(0, filter.SelectedIndex);
      if (selected == 0)
        return Tr("No finished runs yet. Every stability test you run is listed here, with the BIOS version and memory speed " +
          "of the time, so a change that made the PC stable or unstable is easy to spot.");
      switch (TestText.Kinds[selected - 1]) {
        case StressKind.CpuCoreCycle: return Tr("No core by core runs yet.");
        case StressKind.Memory: return Tr("No memory runs yet.");
        case StressKind.Gpu: return Tr("No graphics card runs yet.");
        case StressKind.Power: return Tr("No power runs yet.");
        default: return Tr("No processor runs yet.");
      }
    }

    private int X(double fraction) {
      return headerBounds.Left + (int)(headerBounds.Width * fraction);
    }

    protected override void PaintContent(Graphics g, Rectangle clip) {
      int pad = S(Theme.ModulePadding);
      DrawHead(g, Tr("Test history"), runs.Count == 0 ? Tr("Every finished stability run")
        : TrN(runs.Count, "{0:N0}\u00A0run", "{0:N0}\u00A0runs") + "  ·  " + Tr("newest first"), pad, pad, Width - 2 * pad);
      if (emptyBounds.Height > 0) {
        Wrap(g, EmptyText(), BodyFont, new Rectangle(emptyBounds.Left, emptyBounds.Top, Math.Min(emptyBounds.Width, S(760)),
          emptyBounds.Height), Theme.TextSecondary);
        return;
      }
      // Columns: date, test, ran, result, errors, WHEA; then where, BIOS and memory on wide windows.
      int date = X(0), test = X(wide ? 0.15 : 0.27), ran = X(wide ? 0.385 : 0.6), result = X(wide ? 0.40 : 0.62),
        errors = X(wide ? 0.585 : 0.9), whea = X(wide ? 0.645 : 1.0), where = X(0.675), bios = X(0.845), memory = X(1.0);
      int top = headerBounds.Top;
      Write(g, Theme.Caption(Tr("Date")), CaptionFont, new Point(date, top), Theme.TextTertiary);
      Write(g, Theme.Caption(Tr("Test")), CaptionFont, new Point(test, top), Theme.TextTertiary);
      if (wide)
        TextRight(g, Theme.Caption(Tr("Ran")), CaptionFont, ran, top, Theme.TextTertiary);
      Write(g, Theme.Caption(Tr("Result")), CaptionFont, new Point(result + S(14), top), Theme.TextTertiary);
      TextRight(g, Theme.Caption(Tr("Errors")), CaptionFont, errors, top, Theme.TextTertiary);
      TextRight(g, Theme.Caption("WHEA"), CaptionFont, whea, top, Theme.TextTertiary);
      if (wide) {
        Write(g, Theme.Caption(Tr("Failed at")), CaptionFont, new Point(where, top), Theme.TextTertiary);
        Write(g, Theme.Caption("BIOS"), CaptionFont, new Point(bios, top), Theme.TextTertiary);
        TextRight(g, Theme.Caption(Tr("Memory")), CaptionFont, memory, top, Theme.TextTertiary);
      }
      foreach ((Rectangle row, int i) in rows) {
        TestRunEntry r = visible[i];
        Rule(g, row.Top, row.Left, row.Right);
        int y = row.Top + S(10);
        Write(g, TestText.DateTimeText(r.StartedUtc.ToLocalTime()), SmallFont,
          new Rectangle(date, y, test - date - S(8), SmallFont.Height), Theme.TextSecondary);
        string name = TestText.KindTitle(r.Kind) + (TestText.UsesIntensity(r.Kind) ? "  ·  " + TestText.IntensityTitle(r.Intensity) : "") +
          (wide ? "" : "  ·  " + TestText.Length(r.Duration));
        Write(g, name, SmallFont, new Rectangle(test, y, (wide ? ran - S(70) : result) - test - S(8), SmallFont.Height), Theme.Text);
        if (wide) {
          string ranText = r.Outcome == StressOutcome.Passed ? TestText.Length(r.Duration)
            : TrF("{0} of {1}", TestText.Clock(r.Elapsed), TestText.Length(r.Duration));
          TextRight(g, ranText, SmallFont, ran, y, Theme.TextSecondary);
        }
        TestTone tone = TestText.OutcomeTone(r.Outcome);
        Lamp(g, result, y, SmallFont, TestPaint.Tone(Theme, tone));
        Write(g, TestText.OutcomeTitle(r.Outcome) + (r.CertificateId != null ? "  ·  " + Tr("certificate") : ""), SmallFont,
          new Rectangle(result + S(14), y, errors - result - S(14) - S(48), SmallFont.Height),
          tone == TestTone.Neutral ? Theme.TextSecondary : TestPaint.ToneText(Theme, tone));
        TextRight(g, r.Errors.ToString("N0", CultureInfo.CurrentCulture), SmallFont, errors, y,
          r.Errors > 0 ? TestPaint.ToneText(Theme, TestTone.Hot) : Theme.TextTertiary);
        TextRight(g, r.WheaErrors.ToString("N0", CultureInfo.CurrentCulture), SmallFont, whea, y,
          r.WheaErrors > 0 ? TestPaint.ToneText(Theme, TestTone.Hot) : Theme.TextTertiary);
        string? failed = TestText.FailedWhere(r, coreKinds);
        if (wide) {
          Write(g, failed ?? TestText.Dash, SmallFont, new Rectangle(where, y, bios - where - S(8), SmallFont.Height),
            failed != null ? Theme.TextSecondary : Theme.TextTertiary);
          Write(g, r.Bios ?? TestText.Dash, SmallFont, new Rectangle(bios, y, X(0.92) - bios, SmallFont.Height), Theme.TextSecondary);
          TextRight(g, r.MemorySpeed ?? TestText.Dash, SmallFont, memory, y, Theme.TextSecondary);
        } else {
          y += SmallFont.Height + S(3);
          List<string> parts = new List<string>();
          if (failed != null)
            parts.Add(TrF("Failed: {0}", failed));
          if (r.Bios != null)
            parts.Add("BIOS " + r.Bios);
          if (r.MemorySpeed != null)
            parts.Add(r.MemorySpeed);
          Write(g, string.Join("  ·  ", parts), SmallFont, new Rectangle(test, y, row.Right - test, SmallFont.Height),
            Theme.TextTertiary);
        }
        if (highlights[i] is (string text, TestTone htone)) {
          y += SmallFont.Height + S(5);
          Color color = htone == TestTone.Neutral ? Theme.TextTertiary : TestPaint.Tone(Theme, htone);
          g.FillRectangle(PaintCache.Brush(color), test, y + SmallFont.Height / 2 - S(1), S(10), Math.Max(1, S(2)));
          Write(g, text, SmallFont, new Rectangle(test + S(16), y, row.Right - test - S(16), SmallFont.Height),
            htone == TestTone.Neutral ? Theme.TextSecondary : TestPaint.ToneText(Theme, htone));
        }
      }
      if (hidden > 0)
        Write(g, "+ " + TrN(hidden, "{0:N0}\u00A0older run", "{0:N0}\u00A0older runs"), SmallFont, moreBounds, Theme.TextTertiary);
    }
  }
}
