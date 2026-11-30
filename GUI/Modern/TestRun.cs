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

  /// <summary>
  /// What the live view and the result share: the cores of a core-by-core
  /// run, the charts of the run's readings and the list of events, laid out
  /// below a module's own top part.
  /// </summary>
  internal abstract class TestRunModule : EnergyModule {

    protected StressStatus? Status;
    protected TestEnvironment Environment = new TestEnvironment();
    protected readonly HashSet<int> Visited = new HashSet<int>();
    private DateTime visitedRun;

    protected Font NumberFont = null!, KindFont = null!, HeadlineFont = null!, ClockFont = null!, ClockSmallFont = null!;

    private Rectangle gridBounds, chartsBounds, eventsBounds;
    private readonly List<Rectangle> chartCells = new List<Rectangle>();
    private List<(string Group, List<StressSeries> Series)> groups = new List<(string, List<StressSeries>)>();
    private int[] coreStates = Array.Empty<int>();
    private int eventRows;

    protected override void CreateFonts(int dpi) {
      NumberFont = Theme.CreateFont(Theme.FigureFamily, 10.5f, FontStyle.Regular, dpi);
      KindFont = Theme.CaptionFont(dpi, 6f);
      HeadlineFont = Theme.CreateFont(Theme.HeadingFamily, 14f, FontStyle.Regular, dpi);
      ClockFont = Theme.CreateFont(Theme.DisplayFamily, 30f, FontStyle.Regular, dpi);
      ClockSmallFont = Theme.CreateFont(Theme.DisplayFamily, 24f, FontStyle.Regular, dpi);
    }

    protected override void DisposeFonts() {
      foreach (Font? f in new Font?[] { NumberFont, KindFont, HeadlineFont, ClockFont, ClockSmallFont })
        f?.Dispose();
      base.DisposeFonts();
    }

    /// <summary>Remembers which cores were under test in this run, for the core grid.</summary>
    protected void TrackCores(StressStatus status) {
      // The charts read the newest series; the layout only depends on how many groups there are.
      groups = TestPaint.ChartGroups(status.Series);
      if (status.StartedUtc != visitedRun) {
        visitedRun = status.StartedUtc;
        Visited.Clear();
        lastCore = null;
      }
      if (status.CurrentCore is int core) {
        if (lastCore is int previous && previous != core && status.Outcome == StressOutcome.Running)
          Visited.Add(previous);
        lastCore = core;
      }
      // The engine reports each core's state; otherwise it is worked out from the core under test.
      if (status.Options.Kind == StressKind.CpuCoreCycle && status.CoreResults.Count > 0) {
        int n = 0;
        foreach (StressCoreResult r in status.CoreResults)
          n = Math.Max(n, r.Core + 1);
        coreStates = new int[n];
        foreach (StressCoreResult r in status.CoreResults)
          if (r.Core >= 0)
            coreStates[r.Core] = r.State switch {
              StressCoreState.Passed => 1,
              StressCoreState.Testing => status.Outcome == StressOutcome.Running ? 2 : 0,
              StressCoreState.Failed => 3,
              _ => 0
            };
        return;
      }
      int cores = Environment.CoreKinds.Count;
      coreStates = status.Options.Kind == StressKind.CpuCoreCycle && cores > 0
        ? TestText.CoreStates(cores, status.Outcome == StressOutcome.Running ? status.CurrentCore : null,
          FinishedCores(status), status.Events)
        : Array.Empty<int>();
    }

    private int? lastCore;

    /// <summary>Takes over the cores another module saw under test in the same run (the live view, for the result).</summary>
    public void TakeCores(TestRunModule other) {
      visitedRun = other.visitedRun;
      lastCore = other.lastCore;
      Visited.Clear();
      Visited.UnionWith(other.Visited);
    }

    /// <summary>After a pass, every core that was reached counts as done.</summary>
    private ISet<int> FinishedCores(StressStatus status) {
      if (status.Outcome != StressOutcome.Passed)
        return Visited;
      HashSet<int> all = new HashSet<int>();
      for (int i = 0; i < Environment.CoreKinds.Count; i++)
        all.Add(i);
      return all;
    }

    protected bool HasCoreGrid {
      get { return coreStates.Length > 0; }
    }

    protected string CoreSignature() {
      StringBuilder b = new StringBuilder(coreStates.Length);
      foreach (int s in coreStates)
        b.Append((char)('0' + s));
      return b.ToString();
    }

    /// <summary>The safety limit to draw on the temperature chart (°C), or null.</summary>
    private double? TemperatureLimit(List<StressSeries> series) {
      if (Status == null)
        return null;
      bool cpu = series.Exists(s => s.Id.StartsWith("cpu", StringComparison.Ordinal));
      if (cpu && TestText.UsesCpu(Status.Options.Kind))
        return Status.Options.CpuTemperatureLimit ?? Environment.CpuLimitDefault;
      if (TestText.UsesGpu(Status.Options.Kind))
        return Status.Options.GpuTemperatureLimit ?? Environment.GpuLimitDefault;
      return null;
    }

    /// <summary>Lays out the core grid, the charts and the events from <paramref name="y"/>; returns the bottom.</summary>
    protected int ArrangeSections(int y, int width, int maxEvents) {
      int pad = S(Theme.ModulePadding);
      int inner = width - 2 * pad;
      if (HasCoreGrid) {
        y += S(18);
        int top = y + CaptionFont.Height + S(10);
        int h = TestPaint.CoreGrid(null, Theme, new Rectangle(pad, top, inner, 0), coreStates, Environment.CoreKinds,
          NumberFont, KindFont, SF(1));
        gridBounds = new Rectangle(pad, y, inner, top - y + h);
        y = gridBounds.Bottom;
      } else {
        gridBounds = Rectangle.Empty;
      }

      chartCells.Clear();
      if (groups.Count > 0) {
        y += S(22);
        int columns = inner >= S(900) ? Math.Min(3, groups.Count) : inner >= S(600) ? Math.Min(2, groups.Count) : 1;
        if (groups.Count == 4 && columns == 3)
          columns = 2;
        int gap = S(24);
        int cellWidth = (inner - gap * (columns - 1)) / columns;
        int cellHeight = S(176);
        int rowsCount = (groups.Count + columns - 1) / columns;
        for (int i = 0; i < groups.Count; i++)
          chartCells.Add(new Rectangle(pad + i % columns * (cellWidth + gap), y + i / columns * (cellHeight + S(20)),
            cellWidth, cellHeight));
        chartsBounds = new Rectangle(pad, y - S(4), inner, rowsCount * (cellHeight + S(20)) - S(20) + S(8));
        y += rowsCount * (cellHeight + S(20)) - S(20);
      } else {
        chartsBounds = Rectangle.Empty;
      }

      int events = Status?.Events.Count ?? 0;
      eventRows = Math.Min(events, maxEvents);
      y += S(22);
      int rowHeight = Math.Max(SmallFont.Height, CaptionFont.Height) + S(10);
      eventsBounds = new Rectangle(pad, y, inner, CaptionFont.Height + S(8) +
        (eventRows == 0 ? SmallFont.Height + S(6) : eventRows * rowHeight) + (events > eventRows ? SmallFont.Height + S(6) : 0));
      return eventsBounds.Bottom;
    }

    protected Rectangle DynamicSections {
      get { return Rectangle.Union(Rectangle.Union(gridBounds, chartsBounds), eventsBounds); }
    }

    protected Rectangle ChartsBounds {
      get { return chartsBounds; }
    }

    protected Rectangle GridBounds {
      get { return gridBounds; }
    }

    protected void PaintSections(Graphics g, bool live) {
      int pad = S(Theme.ModulePadding);
      int right = Width - pad;
      if (HasCoreGrid) {
        Rectangle b = gridBounds;
        Rule(g, b.Top - S(12), pad, right);
        Write(g, Theme.Caption(Tr("Cores")), CaptionFont, new Point(b.Left, b.Top), Theme.TextTertiary);
        // Legend on the right, in the order a core goes through.
        (string Text, int State)[] legend = { (Tr("Waiting"), 0), (Tr("Testing"), 2), (Tr("Done"), 1), (Tr("Failed"), 3) };
        int x = right;
        for (int i = legend.Length - 1; i >= 0; i--) {
          string text = Theme.Caption(legend[i].Text);
          Size size = Measure(text, CaptionFont);
          x -= size.Width;
          Write(g, text, CaptionFont, new Point(x, b.Top), Theme.TextTertiary);
          int sw = S(10);
          x -= S(6) + sw;
          TestPaint.CoreSwatch(g, Theme, new Rectangle(x, b.Top + (CaptionFont.Height - sw) / 2, sw, sw), legend[i].State, SF(1));
          x -= S(16);
        }
        TestPaint.CoreGrid(g, Theme, new Rectangle(pad, b.Top + CaptionFont.Height + S(10), b.Width, 0), coreStates,
          Environment.CoreKinds, NumberFont, KindFont, SF(1));
      }

      if (chartCells.Count > 0) {
        Rule(g, chartsBounds.Top - S(14), pad, right);
        double total = Status != null ? Math.Max(Status.Options.Duration.TotalSeconds, Status.Elapsed.TotalSeconds) : 60;
        if (!live && Status != null && Status.Elapsed > TimeSpan.Zero)
          total = Status.Elapsed.TotalSeconds;
        for (int i = 0; i < chartCells.Count && i < groups.Count; i++)
          TestPaint.RunChart(g, Theme, chartCells[i], TestText.GroupTitle(groups[i].Group) + (live ? "" : "  ·  " + Tr("peak")),
            groups[i].Series, groups[i].Group == "temp" ? TemperatureLimit(groups[i].Series) : null, total,
            Environment.Fahrenheit, CaptionFont, AxisFont, SmallFont, SF(1), live);
      }

      Rectangle e = eventsBounds;
      Rule(g, e.Top - S(12), pad, right);
      int count = Status?.Events.Count ?? 0;
      Write(g, Theme.Caption(count == 0 ? Tr("Events") : Tr("Events") + "  ·  " + count.ToString(CultureInfo.CurrentCulture)),
        CaptionFont, new Point(e.Left, e.Top), Theme.TextTertiary);
      int y = e.Top + CaptionFont.Height + S(8);
      if (count == 0 || Status == null) {
        Write(g, live ? Tr("Nothing to report so far: no errors, no throttling, every limit clear.")
          : Tr("Nothing happened along the way: no errors, no throttling, every limit clear."), SmallFont,
          new Rectangle(e.Left, y, e.Width, SmallFont.Height), Theme.TextTertiary);
        return;
      }
      int rowHeight = Math.Max(SmallFont.Height, CaptionFont.Height) + S(10);
      int timeWidth = Measure("0:00:00", SmallFont).Width + S(12);
      int kindWidth = 0;
      foreach (string kind in new[] { "error", "whea", "whea-device", "warning", "safety", "throttle", "note" })
        kindWidth = Math.Max(kindWidth, Measure(Theme.Caption(TestText.EventCaption(kind)), CaptionFont).Width);
      kindWidth += S(26);
      // Newest first while running; in order of time in the result.
      for (int i = 0; i < eventRows; i++) {
        StressEvent ev = live ? Status.Events[count - 1 - i] : Status.Events[i];
        int ty = y + i * rowHeight;
        if (i > 0)
          Rule(g, ty - S(5), e.Left, e.Right);
        Write(g, TestText.Clock(ev.At), SmallFont, new Point(e.Left, ty + S(1)), Theme.TextTertiary);
        TestTone tone = TestText.EventTone(ev.Kind);
        int kx = e.Left + timeWidth;
        TestPaint.Dot(g, TestPaint.Tone(Theme, tone), kx, ty + S(1), CaptionFont, SF(1));
        Write(g, Theme.Caption(TestText.EventCaption(ev.Kind)), CaptionFont, new Point(kx + S(12), ty + S(2)),
          tone == TestTone.Neutral ? Theme.TextTertiary : TestPaint.ToneText(Theme, tone));
        string message = ev.Message;
        if (ev.Core is int core && message.IndexOf("core", StringComparison.OrdinalIgnoreCase) < 0)
          message = TestText.CoreLabel(core, Environment.CoreKinds) + ": " + message;
        Write(g, message, SmallFont, new Rectangle(kx + kindWidth, ty + S(1), e.Right - kx - kindWidth, SmallFont.Height),
          Theme.TextSecondary);
      }
      if (count > eventRows)
        Write(g, "+ " + TrN(count - eventRows, "{0:N0}\u00A0earlier event", "{0:N0}\u00A0earlier events") +
          (live ? "" : " " + Tr("(all of them are in the certificate and the log)")), SmallFont,
          new Rectangle(e.Left, y + eventRows * rowHeight, e.Width, SmallFont.Height), Theme.TextTertiary);
    }

    /// <summary>A text signature of the sections, to repaint only when they changed.</summary>
    protected string SectionSignature() {
      if (Status == null)
        return "";
      StringBuilder b = new StringBuilder(128);
      b.Append(CoreSignature()).Append('|').Append(Status.Events.Count).Append('|');
      foreach (StressSeries s in Status.Series)
        b.Append(s.Id).Append(':').Append(s.Values.Count).Append(',');
      return b.ToString();
    }

    /// <summary>What changes the height: the number of chart groups, events shown, the core grid.</summary>
    protected string ShapeSignature(int maxEvents) {
      if (Status == null)
        return "";
      return TestPaint.ChartGroups(Status.Series).Count + "|" + Math.Min(Status.Events.Count, maxEvents) + "|" +
        (Status.Events.Count > maxEvents) + "|" + HasCoreGrid + "|" + Environment.CoreKinds.Count + "|" +
        Environment.Fahrenheit;
    }
  }

  /// <summary>
  /// A run in progress: the time as a ring of minute ticks with the clock
  /// inside, the time left, the verified work a second rolling like an
  /// odometer, errors and Windows hardware errors (zero in calm green), the
  /// cores of a core-by-core run, live charts, the events, and Stop.
  /// </summary>
  internal sealed class TestLiveCard : TestRunModule {

    private const int MaxEvents = 6;

    private readonly ModernButton stopButton;
    private readonly Odometer throughput;
    private Rectangle ringBounds, tilesBounds, messageBounds, stopHintBounds, throughputBounds;
    private readonly Rectangle[] tiles = new Rectangle[4];
    private string? clockSignature, tileSignature, sectionSignature;

    public TestLiveCard() {
      AccessibleName = Tr("Test running");
      stopButton = new ModernButton { Kind = ButtonKind.Primary, Text = Tr("Stop test"), AccessibleDescription = Tr("Esc") };
      stopButton.Click += delegate { StopClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(stopButton);
      throughput = new Odometer(this) { InvalidateRegion = () => Rectangle.Inflate(throughputBounds, S(4), S(4)) };
    }

    public event EventHandler? StopClicked;

    /// <summary>Stopping: the button waits for the engine.</summary>
    public bool Stopping {
      get { return !stopButton.Enabled; }
      set {
        stopButton.Enabled = !value;
        stopButton.Text = value ? Tr("Stopping…") : Tr("Stop test");
        layoutWidth = -1;
        Invalidate();
      }
    }

    /// <summary>The line under the figures: the engine's message, or what it is doing ("AVX2 FMA · 28 threads").</summary>
    private static string? LiveText(StressStatus status) {
      string? text = !string.IsNullOrWhiteSpace(status.Message) ? status.Message : status.Detail;
      if (string.IsNullOrWhiteSpace(text))
        return status.Phase == "preparing" ? Tr("Preparing the test…") : null;
      return text;
    }

    public void FocusStop() {
      stopButton.Focus();
    }

    public void Bind(StressStatus status, TestEnvironment environment) {
      Status = status;
      Environment = environment;
      TrackCores(status);
      throughput.Set(TestText.Throughput(status.Throughput), (float)status.Throughput);
      AccessibleDescription = TestText.KindTitle(status.Options.Kind) + ", " +
        TrF("{0} of {1}", TestText.Clock(status.Elapsed), TestText.Clock(status.Options.Duration)) + ", " +
        TrN(status.Errors, "{0:N0}\u00A0error", "{0:N0}\u00A0errors");
      if (Changed(ShapeSignature(MaxEvents) + "|" + status.Options.Kind + "|" + status.Options.Duration + "|" +
        (LiveText(status) != null) + "|" + status.ThroughputUnit)) {
        clockSignature = tileSignature = sectionSignature = null;
        return;
      }
      string clock = ((long)status.Elapsed.TotalSeconds).ToString(CultureInfo.InvariantCulture);
      if (clock != clockSignature) {
        clockSignature = clock;
        Invalidate(Rectangle.Inflate(ringBounds, S(2), S(2)));
        Invalidate(tiles[0]);
      }
      string figures = status.Errors + "|" + status.WheaErrors + "|" + LiveText(status);
      if (figures != tileSignature) {
        tileSignature = figures;
        Invalidate(tilesBounds);
        Invalidate(messageBounds);
      }
      string sections = SectionSignature();
      if (sections != sectionSignature) {
        sectionSignature = sections;
        Invalidate(DynamicSections);
      }
    }

    protected override int Arrange(int width) {
      int pad = S(Theme.ModulePadding);
      int inner = width - 2 * pad;
      Size stop = stopButton.GetPreferredSize(Size.Empty);
      Rectangle stopRect = new Rectangle(width - pad - Math.Max(stop.Width, S(112)), pad - S(2), Math.Max(stop.Width, S(112)), stop.Height);
      if (stopButton.Bounds != stopRect)
        stopButton.Bounds = stopRect;
      Size hint = Measure(Tr("ESC"), CaptionFont);
      stopHintBounds = new Rectangle(stopRect.Left - S(10) - hint.Width, stopRect.Top + (stopRect.Height - hint.Height) / 2,
        hint.Width, hint.Height);
      int y = pad + Math.Max(HeadHeight, stop.Height) + S(20);

      int ring = inner >= S(900) ? S(184) : S(156);
      ringBounds = new Rectangle(pad, y, ring, ring);
      int tx = ringBounds.Right + S(32);
      int tw = width - pad - tx;
      bool fourAcross = tw >= S(640);
      int columns = fourAcross ? 4 : 2;
      int gap = S(20);
      int tileWidth = (tw - gap * (columns - 1)) / columns;
      int tileHeight = CaptionFont.Height + S(4) + TileFont.Height + S(4) + SmallFont.Height;
      int rowsCount = 4 / columns;
      int tilesHeight = rowsCount * tileHeight + (rowsCount - 1) * S(18);
      int ty = y + Math.Max(0, (ring - tilesHeight - (Status != null && LiveText(Status) != null ? S(18) + SmallFont.Height * 2 : 0)) / 2);
      for (int i = 0; i < 4; i++)
        tiles[i] = new Rectangle(tx + i % columns * (tileWidth + gap), ty + i / columns * (tileHeight + S(18)), tileWidth, tileHeight);
      tilesBounds = Rectangle.Union(tiles[0], tiles[3]);
      throughputBounds = new Rectangle(tiles[1].Left, tiles[1].Top + CaptionFont.Height + S(4), tiles[1].Width, TileFont.Height);
      int below = tilesBounds.Bottom;
      if (Status != null && LiveText(Status) is string line) {
        int h = WrapHeight(line, BodyFont, tw);
        messageBounds = new Rectangle(tx, below + S(18), tw, Math.Min(h, BodyFont.Height * 2));
        below = messageBounds.Bottom;
      } else {
        messageBounds = Rectangle.Empty;
      }
      y = Math.Max(ringBounds.Bottom, below);
      return ArrangeSections(y, width, MaxEvents) + pad;
    }

    protected override void PaintContent(Graphics g, Rectangle clip) {
      StressStatus? s = Status;
      if (s == null)
        return;
      int pad = S(Theme.ModulePadding);
      // Head: the code, the test, what it uses.
      int badge = TestPaint.Badge(g, Theme, TestText.KindBadge(s.Options.Kind), CaptionFont, pad, pad + S(1), SF(1));
      int titleX = pad + badge + S(10);
      int titleWidth = stopHintBounds.Left - S(12) - titleX;
      string title = TestText.KindTitle(s.Options.Kind) +
        (TestText.UsesIntensity(s.Options.Kind) ? "  ·  " + TestText.IntensityTitle(s.Options.Intensity) : "");
      Write(g, title, TitleFont, new Rectangle(titleX, pad - S(2), titleWidth, TitleFont.Height), Theme.Text);
      List<string> parts = new List<string> { TrF("Started {0}", s.StartedUtc.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)) };
      if (TestText.UsesCpu(s.Options.Kind) && Environment.CpuInstructionSet.Length > 0 && s.Options.Kind != StressKind.Memory)
        parts.Add(Environment.CpuInstructionSet);
      if (s.Options.Kind == StressKind.Memory)
        parts.Add(TrF("{0} of free memory", TestText.Percent(s.Options.MemoryShare)));
      if (TestText.UsesGpu(s.Options.Kind) && s.Options.GpuAdapter < Environment.GpuAdapters.Count)
        parts.Add(Environment.GpuAdapters[s.Options.GpuAdapter].Name);
      parts.Add(s.Options.StopOnError ? Tr("Stops at the first error") : Tr("Counts every error"));
      Write(g, EnergyText.Caption(string.Join("  ·  ", parts)), CaptionFont,
        new Rectangle(titleX, pad - S(2) + TitleFont.Height + S(2), titleWidth, CaptionFont.Height), Theme.TextTertiary);
      Write(g, Tr("ESC"), CaptionFont, stopHintBounds.Location, Theme.TextTertiary);

      // The ring of ticks; the clock inside.
      // Sixty ticks, like the bezel of a stopwatch, whatever the length.
      const int ticks = 60;
      bool bad = s.Errors > 0 || s.WheaErrors > 0;
      TestPaint.Ring(g, Theme, ringBounds, s.Progress, ticks, bad ? Theme.Hot : Theme.Signal, Theme.Surface, SF(1));
      string clock = TestText.Clock(s.Elapsed);
      Font clockFont = clock.Length > 5 || ringBounds.Width < S(170) ? ClockSmallFont : ClockFont;
      Size clockSize = Measure(clock, clockFont);
      int cy = ringBounds.Top + ringBounds.Height / 2 - clockSize.Height / 2 - S(2);
      Write(g, Theme.Caption(Tr("Elapsed")), CaptionFont, new Rectangle(ringBounds.Left, cy - CaptionFont.Height - S(2),
        ringBounds.Width, CaptionFont.Height), Theme.TextTertiary, TextFormatFlags.HorizontalCenter);
      Write(g, clock, clockFont, new Rectangle(ringBounds.Left, cy, ringBounds.Width, clockSize.Height), Theme.Text,
        TextFormatFlags.HorizontalCenter);
      Write(g, Theme.Caption(TrF("of {0}", TestText.Clock(s.Options.Duration))), CaptionFont,
        new Rectangle(ringBounds.Left, cy + clockSize.Height + S(2), ringBounds.Width, CaptionFont.Height),
        Theme.TextTertiary, TextFormatFlags.HorizontalCenter);

      // Figures.
      TimeSpan left = s.Options.Duration - s.Elapsed;
      if (left < TimeSpan.Zero)
        left = TimeSpan.Zero;
      TestPaint.Figure(g, Theme, tiles[0], Tr("Remaining"), TestText.Clock(left), "", Theme.Text, CaptionFont, TileFont,
        TileUnitFont, SF(1), TrF("Ends at {0}", (DateTime.Now + left).ToString("HH:mm", CultureInfo.InvariantCulture)), SmallFont);

      Write(g, Theme.Caption(Tr("Verified work")), CaptionFont, new Point(tiles[1].Left, tiles[1].Top), Theme.TextTertiary);
      Point origin = new Point(throughputBounds.Left, throughputBounds.Top);
      throughput.Draw(g, TileFont, origin, s.Throughput > 0 ? Theme.Text : Theme.TextTertiary, Theme.Surface);
      if (s.ThroughputUnit.Length > 0) {
        float width = throughput.Measure(TileFont);
        float baseline = origin.Y + Theme.Ascent(TileFont);
        Write(g, s.ThroughputUnit, TileUnitFont, new Point((int)(origin.X + width + S(4)),
          (int)Math.Round(baseline - Theme.Ascent(TileUnitFont))), Theme.TextTertiary);
      }
      Write(g, Tr("Checked a second"), SmallFont, new Rectangle(tiles[1].Left, throughputBounds.Bottom + S(4), tiles[1].Width,
        SmallFont.Height), Theme.TextTertiary);

      Color errorColor = s.Errors > 0 ? Theme.Hot : Theme.Signal;
      TestPaint.Figure(g, Theme, tiles[2], Tr("Errors"), s.Errors.ToString("N0", CultureInfo.CurrentCulture), "", errorColor,
        CaptionFont, TileFont, TileUnitFont, SF(1), s.Errors > 0 ? Tr("Wrong results found") : Tr("Every result checked"), SmallFont,
        s.Errors > 0 ? TestPaint.ToneText(Theme, TestTone.Hot) : null);
      Color wheaColor = s.WheaErrors > 0 ? Theme.Hot : Theme.Signal;
      TestPaint.Figure(g, Theme, tiles[3], Tr("Hardware errors"), s.WheaErrors.ToString("N0", CultureInfo.CurrentCulture), "",
        wheaColor, CaptionFont, TileFont, TileUnitFont, SF(1), Tr("Reported by Windows (WHEA)"), SmallFont,
        s.WheaErrors > 0 ? TestPaint.ToneText(Theme, TestTone.Hot) : null);

      if (LiveText(s) is string text && messageBounds.Height > 0)
        Wrap(g, text, BodyFont, messageBounds, Theme.TextSecondary);

      PaintSections(g, true);
    }
  }

  /// <summary>
  /// The outcome of a run in plain words: Passed, Failed or Stopped with the
  /// reason and what to do; how long it ran, errors, peaks and averages; the
  /// charts and events; and, after a passed 30- or 60-minute run, the
  /// certificate with Save, Copy and Open folder.
  /// </summary>
  internal sealed class TestResultCard : TestRunModule {

    private const int MaxEvents = 10;

    private readonly ModernButton newButton;
    private readonly ModernButton againButton;
    private readonly CertificateView certificateView;
    private readonly ModernButton saveButton, copyButton, htmlButton, folderButton;
    private StressCertificate? certificate;
    private Rectangle lampBounds, headlineBounds, adviceBounds, figuresBounds, certificateHeadBounds, certificateNoteBounds;

    private static string CertificateNote => Tr("Kept as an image to share and a web page that carries the checksum. Verify, " +
      "in the list of certificates, tells whether a saved copy was edited. It shows that this PC passed this run; it is " +
      "not a proof of who ran it.");
    private readonly List<(Rectangle Bounds, string Caption, string Number, string Unit, TestTone Tone, string? Detail)> figures =
      new List<(Rectangle, string, string, string, TestTone, string?)>();
    private string headline = "", advice = "";

    public TestResultCard() {
      AccessibleRole = AccessibleRole.Grouping;
      newButton = new ModernButton { Kind = ButtonKind.Primary, Text = Tr("New test") };
      newButton.Click += delegate { NewTestClicked?.Invoke(this, EventArgs.Empty); };
      againButton = new ModernButton { Text = Tr("Run again") };
      againButton.Click += delegate { RunAgainClicked?.Invoke(this, EventArgs.Empty); };
      certificateView = new CertificateView { Visible = false };
      certificateView.Clicked += delegate {
        if (certificate != null)
          CertificateAction?.Invoke(this, (certificate, "open"));
      };
      saveButton = new ModernButton { Text = Tr("Save image…"), Visible = false };
      copyButton = new ModernButton { Text = Tr("Copy image"), Visible = false };
      htmlButton = new ModernButton { Text = Tr("Open HTML"), Visible = false };
      folderButton = new ModernButton { Text = Tr("Open folder"), Kind = ButtonKind.Subtle, Visible = false };
      saveButton.Click += delegate { Raise("save"); };
      copyButton.Click += delegate { Raise("copy"); };
      htmlButton.Click += delegate { Raise("html"); };
      folderButton.Click += delegate { Raise("folder"); };
      Control[] order = { againButton, newButton, certificateView, saveButton, copyButton, htmlButton, folderButton };
      for (int i = 0; i < order.Length; i++) {
        order[i].TabIndex = i;
        Controls.Add(order[i]);
      }
    }

    private void Raise(string action) {
      if (certificate != null)
        CertificateAction?.Invoke(this, (certificate, action));
    }

    public event EventHandler? NewTestClicked;
    public event EventHandler? RunAgainClicked;

    /// <summary>"open", "save", "copy", "html" or "folder" on the certificate.</summary>
    public event EventHandler<(StressCertificate Certificate, string Action)>? CertificateAction;

    public StressStatus? Result {
      get { return Status; }
    }

    public void FocusNewTest() {
      newButton.Focus();
    }

    protected override void OnThemeChanged() {
      certificateView.Theme = Theme;
      foreach (ModernButton b in new[] { newButton, againButton, saveButton, copyButton, htmlButton, folderButton }) {
        b.SurfaceColor = Theme.Surface;
        b.BackColor = Theme.Surface;
      }
    }

    public void Bind(StressStatus status, StressCertificate? cert, TestEnvironment environment) {
      Status = status;
      Environment = environment;
      certificate = cert;
      TrackCores(status);
      headline = TestText.ResultHeadline(status, environment.CoreKinds);
      advice = TestText.ResultAdvice(status) ?? "";
      if (cert == null && status.Outcome == StressOutcome.Passed && TestText.EarnsCertificate(status.Options.Duration))
        advice = Tr("Stable at these settings. The certificate is being written; it appears below and in the list of certificates.");
      certificateView.Certificate = cert;
      certificateView.Visible = cert != null;
      foreach (ModernButton b in new[] { saveButton, copyButton, folderButton })
        b.Visible = cert != null;
      htmlButton.Visible = cert != null && !string.IsNullOrEmpty(cert.HtmlPath);
      AccessibleName = TestText.OutcomeTitle(status.Outcome) + ". " + headline;
      BuildFigures(status);
      Changed(TestText.OutcomeTitle(status.Outcome) + "|" + headline + "|" + advice + "|" + cert?.Id + "|" +
        cert?.HtmlPath + "|" + SectionSignature() + "|" + ShapeSignature(MaxEvents));
    }

    private void BuildFigures(StressStatus s) {
      figures.Clear();
      if (s.Outcome == StressOutcome.CouldNotRun)
        return;
      void Add(string caption, string number, string unit, TestTone tone, string? detail = null) {
        figures.Add((Rectangle.Empty, caption, number, unit, tone, detail));
      }
      Add(Tr("Ran"), TestText.Clock(s.Elapsed), "", TestTone.Neutral, TrF("of {0}", TestText.Length(s.Options.Duration)));
      Add(Tr("Errors"), s.Errors.ToString("N0", CultureInfo.CurrentCulture), "", s.Errors > 0 ? TestTone.Hot : TestTone.Good);
      Add(Tr("Hardware errors"), s.WheaErrors.ToString("N0", CultureInfo.CurrentCulture), "",
        s.WheaErrors > 0 ? TestTone.Hot : TestTone.Good, "WHEA");
      foreach ((string id, string caption, bool peak) in new[] {
        ("cpu-temp", Tr("Processor peak"), true), ("cpu-power", Tr("Processor power"), false),
        ("gpu-temp", Tr("Graphics peak"), true), ("gpu-hotspot", Tr("Hot spot peak"), true),
        ("gpu-power", Tr("Graphics power"), false), ("cpu-clock", Tr("Processor clock"), false) }) {
        StressSeries? series = s.Series.Count > 0 ? FindSeries(s, id) : null;
        if (series == null || figures.Count >= 7)
          continue;
        SeriesStats stats = TestText.Stats(series.Values);
        if (stats.Count == 0)
          continue;
        double value = peak ? stats.Max : stats.Average;
        string reading = TestText.Reading(value, series.Unit, Environment.Fahrenheit);
        int space = reading.LastIndexOf(TestText.Space, StringComparison.Ordinal);
        string number = space > 0 ? reading.Substring(0, space) : reading;
        string unit = space > 0 ? reading.Substring(space + 1) : "";
        TestTone tone = TestTone.Neutral;
        if (peak && series.Unit == "°C") {
          double limit = id.StartsWith("cpu", StringComparison.Ordinal)
            ? s.Options.CpuTemperatureLimit ?? Environment.CpuLimitDefault
            : id == "gpu-hotspot" ? s.Options.GpuHotSpotLimit ?? Environment.GpuHotSpotLimitDefault
            : s.Options.GpuTemperatureLimit ?? Environment.GpuLimitDefault;
          tone = value >= limit ? TestTone.Hot : value >= limit - 10 ? TestTone.Warm : TestTone.Neutral;
        }
        Add(caption, number, unit, tone, peak ? TrF("average {0}", TestText.Reading(stats.Average, series.Unit, Environment.Fahrenheit))
          : TrF("peak {0}", TestText.Reading(stats.Max, series.Unit, Environment.Fahrenheit)));
      }
    }

    private static StressSeries? FindSeries(StressStatus s, string id) {
      foreach (StressSeries series in s.Series)
        if (series.Id == id)
          return series;
      return null;
    }

    protected override int Arrange(int width) {
      int pad = S(Theme.ModulePadding);
      int inner = width - 2 * pad;
      Size newSize = newButton.GetPreferredSize(Size.Empty), again = againButton.GetPreferredSize(Size.Empty);
      Rectangle n = new Rectangle(width - pad - Math.Max(newSize.Width, S(110)), pad - S(2), Math.Max(newSize.Width, S(110)), newSize.Height);
      Rectangle a = new Rectangle(n.Left - S(8) - again.Width, n.Top, again.Width, again.Height);
      if (newButton.Bounds != n)
        newButton.Bounds = n;
      if (againButton.Bounds != a)
        againButton.Bounds = a;

      Size lamp = TestPaint.LampSize(Status != null ? TestText.OutcomeTitle(Status.Outcome) : "", CaptionFont, SF(1));
      lampBounds = new Rectangle(pad, pad + HeadHeight + S(16), lamp.Width, lamp.Height);
      int y = lampBounds.Bottom + S(12);
      int textWidth = Math.Min(inner, S(900));
      int h = WrapHeight(headline, HeadlineFont, textWidth);
      headlineBounds = new Rectangle(pad, y, textWidth, h);
      y += h;
      if (advice.Length > 0) {
        y += S(6);
        int ah = WrapHeight(advice, BodyFont, textWidth);
        adviceBounds = new Rectangle(pad, y, textWidth, ah);
        y += ah;
      } else {
        adviceBounds = Rectangle.Empty;
      }

      // Figures: as many across as fit, at least 150 px each.
      y += S(24);
      int count = figures.Count;
      int columns = Math.Max(1, Math.Min(count, (inner + S(20)) / S(150)));
      int gap = S(20);
      int cellWidth = (inner - gap * (columns - 1)) / columns;
      int cellHeight = CaptionFont.Height + S(4) + TileFont.Height + S(2) + SmallFont.Height;
      for (int i = 0; i < count; i++) {
        var f = figures[i];
        figures[i] = (new Rectangle(pad + i % columns * (cellWidth + gap), y + i / columns * (cellHeight + S(16)), cellWidth,
          cellHeight), f.Caption, f.Number, f.Unit, f.Tone, f.Detail);
      }
      int rowsCount = (count + columns - 1) / columns;
      figuresBounds = new Rectangle(pad, y, inner, rowsCount * (cellHeight + S(16)) - S(16));
      y = figuresBounds.Bottom;

      if (certificate != null) {
        y += S(30);
        certificateHeadBounds = new Rectangle(pad, y, inner, TitleFont.Height + S(2) + CaptionFont.Height);
        y = certificateHeadBounds.Bottom + S(14);
        int cw = Math.Min(inner, S(880));
        int ch = (int)Math.Round(cw * CertificateRenderer.Aspect);
        Rectangle cv = new Rectangle(pad, y, cw, ch);
        if (certificateView.Bounds != cv)
          certificateView.Bounds = cv;
        // On wide windows the actions stand beside the certificate with a word on what each copy is for.
        bool beside = inner - cw >= S(300);
        int bx = beside ? cv.Right + S(28) : pad;
        int by = beside ? cv.Top : cv.Bottom + S(14);
        if (beside) {
          int tw = Math.Min(S(360), width - pad - bx);
          int th = WrapHeight(CertificateNote, BodyFont, tw);
          certificateNoteBounds = new Rectangle(bx, by, tw, th);
          by += th + S(16);
        } else {
          certificateNoteBounds = Rectangle.Empty;
        }
        int bottom = by;
        foreach (ModernButton b in new[] { saveButton, copyButton, htmlButton, folderButton }) {
          if (b == htmlButton && string.IsNullOrEmpty(certificate.HtmlPath))
            continue;
          Size size = b.GetPreferredSize(Size.Empty);
          Rectangle r = new Rectangle(bx, by, size.Width, size.Height);
          if (b.Bounds != r)
            b.Bounds = r;
          if (beside)
            by = r.Bottom + S(8);
          else
            bx = r.Right + S(8);
          bottom = r.Bottom;
        }
        y = beside ? Math.Max(cv.Bottom, bottom) : bottom;
      } else {
        certificateHeadBounds = certificateNoteBounds = Rectangle.Empty;
      }

      // A run that could not start has nothing to chart.
      if (Status?.Outcome == StressOutcome.CouldNotRun)
        return y + pad;
      return ArrangeSections(y, width, MaxEvents) + pad;
    }

    protected override void PaintContent(Graphics g, Rectangle clip) {
      StressStatus? s = Status;
      if (s == null)
        return;
      int pad = S(Theme.ModulePadding);
      int badge = TestPaint.Badge(g, Theme, TestText.KindBadge(s.Options.Kind), CaptionFont, pad, pad + S(1), SF(1));
      int titleX = pad + badge + S(10);
      int titleWidth = againButton.Left - S(12) - titleX;
      Write(g, TestText.Summary(s.Options), TitleFont, new Rectangle(titleX, pad - S(2), titleWidth, TitleFont.Height), Theme.Text);
      DateTime ended = (s.StartedUtc + s.Elapsed).ToLocalTime();
      Write(g, EnergyText.Caption(Tr("Result") + "  ·  " + TestText.DateTimeText(ended)), CaptionFont,
        new Rectangle(titleX, pad - S(2) + TitleFont.Height + S(2), titleWidth, CaptionFont.Height), Theme.TextTertiary);

      TestTone tone = TestText.OutcomeTone(s.Outcome);
      TestPaint.LampChip(g, Theme, lampBounds, TestText.OutcomeTitle(s.Outcome), CaptionFont, tone, Theme.Surface, SF(1));
      Wrap(g, headline, HeadlineFont, headlineBounds, Theme.Text);
      if (adviceBounds.Height > 0)
        Wrap(g, advice, BodyFont, adviceBounds, Theme.TextSecondary);

      foreach (var f in figures) {
        Color color = f.Tone == TestTone.Neutral ? Theme.Text : TestPaint.Tone(Theme, f.Tone);
        TestPaint.Figure(g, Theme, f.Bounds, f.Caption, f.Number, f.Unit, color, CaptionFont, TileFont, TileUnitFont, SF(1),
          f.Detail, SmallFont);
      }

      if (certificate != null) {
        Rectangle h = certificateHeadBounds;
        Rule(g, h.Top - S(14), pad, Width - pad);
        Write(g, Tr("Certificate"), TitleFont, new Rectangle(h.Left, h.Top - S(2), h.Width, TitleFont.Height), Theme.Text);
        Write(g, EnergyText.Caption(TrF("Saved on this PC  ·  ID {0}  ·  the checksum shows whether the file was edited", certificate.Id)),
          CaptionFont, new Rectangle(h.Left, h.Top - S(2) + TitleFont.Height + S(2), h.Width, CaptionFont.Height), Theme.TextTertiary);
        if (certificateNoteBounds.Height > 0)
          Wrap(g, CertificateNote, BodyFont, certificateNoteBounds, Theme.TextSecondary);
      }

      if (s.Outcome != StressOutcome.CouldNotRun)
        PaintSections(g, false);
    }
  }
}
