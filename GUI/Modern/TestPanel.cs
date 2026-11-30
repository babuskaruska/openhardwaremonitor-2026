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
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The Test page: stability tests, quick benchmarks, storage speed and
  /// certificates.
  ///
  /// Top to bottom: the header with one chip (READY, RUNNING 12:34,
  /// PASSED...); the stability test, as a chooser, the live run or the
  /// result; benchmarks and storage speed (side by side on wide windows);
  /// and the certificates issued on this PC.
  ///
  /// The page shows what it is given and never polls: the owner calls
  /// <see cref="ShowRun"/> about once a second while a test runs, and the
  /// other Show methods when something changed. Nothing runs while the page
  /// is hidden and idle; each module repaints only what changed.
  /// </summary>
  public sealed class TestPanel : UserControl {

    private readonly TestHeader header;
    private readonly TestScroller scroller;
    private readonly HealthMessageCard unavailableCard;
    private readonly TestChooserCard chooser;
    private readonly TestLiveCard live;
    private readonly TestResultCard result;
    private readonly TestBenchmarkCard bench;
    private readonly TestDriveCard drive;
    private readonly TestCertificatesCard certificates;
    private readonly TestHistoryCard history;
    private IReadOnlyList<TestRunEntry> runs = Array.Empty<TestRunEntry>();
    private Theme theme = Theme.Current;
    private TestEnvironment environment = new TestEnvironment();
    private StressStatus? status;
    private bool running, benchRunning, driveRunning, unavailable;
    private IReadOnlyList<BenchmarkResult> benchHistory = Array.Empty<BenchmarkResult>();
    private IReadOnlyList<DriveBenchmarkResult> driveHistory = Array.Empty<DriveBenchmarkResult>();
    private string? benchProgress, benchProblem, driveProgress, driveProblem;

    // Which parts are on; a child's Visible reads false while the page is hidden.
    private readonly HashSet<Control> shown = new HashSet<Control>();

    public TestPanel() {
      SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
      header = new TestHeader { Dock = DockStyle.Top };
      scroller = new TestScroller { Dock = DockStyle.Fill, AutoScroll = true };
      scroller.Resize += delegate { LayoutContent(); };

      unavailableCard = new HealthMessageCard {
        Visible = false,
        Title = "Stability tests are not available in this build",
        Body = "This copy of OHM Bench was built without the test engine, so stability tests, " +
          "benchmarks and storage speed cannot run. Certificates issued earlier are still listed below."
      };
      chooser = new TestChooserCard { Visible = false };
      chooser.StartClicked += delegate { StartRequested?.Invoke(this, chooser.Options); };
      chooser.OptionsChanged += delegate { OptionsChanged?.Invoke(this, EventArgs.Empty); };
      live = new TestLiveCard { Visible = false };
      live.StopClicked += delegate { StopRequested?.Invoke(this, EventArgs.Empty); };
      result = new TestResultCard { Visible = false };
      result.NewTestClicked += delegate { ShowChooser(true); };
      result.RunAgainClicked += delegate {
        if (result.Result != null)
          StartRequested?.Invoke(this, result.Result.Options);
      };
      result.CertificateAction += (sender, e) => OnCertificateAction(e.Certificate, e.Action);
      bench = new TestBenchmarkCard { Visible = false };
      bench.RunClicked += delegate { BenchmarkRequested?.Invoke(this, EventArgs.Empty); };
      bench.CancelClicked += delegate { BenchmarkCancelRequested?.Invoke(this, EventArgs.Empty); };
      bench.HealthClicked += delegate { HealthRequested?.Invoke(this, EventArgs.Empty); };
      drive = new TestDriveCard { Visible = false };
      drive.RunClicked += delegate {
        if (drive.SelectedVolume != null)
          DriveRequested?.Invoke(this, (drive.SelectedVolume, drive.TestFileBytes));
      };
      drive.CancelClicked += delegate { DriveCancelRequested?.Invoke(this, EventArgs.Empty); };
      drive.SelectionChanged += delegate { OptionsChanged?.Invoke(this, EventArgs.Empty); };
      certificates = new TestCertificatesCard { Visible = false };
      certificates.OpenClicked += (sender, c) => OnCertificateAction(c, "open");
      certificates.VerifyClicked += (sender, c) => Verify(c);
      certificates.FolderClicked += delegate { CertificateActions.OpenFolder(null, CertificatesFolder); };

      history = new TestHistoryCard { Visible = false };
      foreach (EnergyModule module in new EnergyModule[] { chooser, live, result, history, bench, drive, certificates })
        module.HeightChanged += delegate { LayoutContent(); };
      foreach (Control c in new Control[] { unavailableCard, chooser, live, result, history, bench, drive, certificates })
        scroller.Controls.Add(c);
      Controls.Add(scroller);
      Controls.Add(header);
      ApplyTheme();
      ShowChooser(false);
      Show(bench, true);
      Show(drive, true);
      Show(certificates, true);
      Show(history, true);
      history.Bind(runs, environment.CoreKinds);
      bench.Bind(benchHistory, false, null, null, null);
      drive.Bind(environment.Volumes, driveHistory, false, null, null, null);
      certificates.Bind(Array.Empty<StressCertificate>());
      UpdateHeader();
    }

    // ---- events ---------------------------------------------------------------------

    /// <summary>Start (or Run again) with these options; the owner confirms long runs and starts the engine.</summary>
    public event EventHandler<StressOptions>? StartRequested;

    /// <summary>Stop, or Esc, while a test runs.</summary>
    public event EventHandler? StopRequested;

    public event EventHandler? BenchmarkRequested;
    public event EventHandler? BenchmarkCancelRequested;

    /// <summary>Run the storage benchmark on (volume, test file bytes).</summary>
    public event EventHandler<(string Volume, long Bytes)>? DriveRequested;
    public event EventHandler? DriveCancelRequested;

    /// <summary>"Open the Health page" under a fallen processor score.</summary>
    public event EventHandler? HealthRequested;

    /// <summary>A test option, the drive or the size changed: worth remembering.</summary>
    public event EventHandler? OptionsChanged;

    // ---- properties -----------------------------------------------------------------

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        ApplyTheme();
      }
    }

    /// <summary>Where certificates are kept, for Open folder.</summary>
    public string CertificatesFolder { get; set; } = "";

    /// <summary>Checks a certificate's file: true unchanged, false edited, null missing.</summary>
    public Func<StressCertificate, bool?> VerifyCertificate { get; set; } = c => {
      // The web page, or the data file next to it.
      foreach (string? path in new[] { c.HtmlPath, c.JsonPath })
        if (path != null && System.IO.File.Exists(path))
          return StressService.VerifyCertificate(path);
      return null;
    };

    public TestEnvironment Environment {
      get { return environment; }
      set {
        environment = value;
        chooser.Bind(value);
        history.Bind(runs, value.CoreKinds);
        drive.Bind(value.Volumes, driveHistory, driveRunning, driveProgress, driveProblem, DriveBlocked);
        if (status != null && running)
          live.Bind(status, value);
        else if (status != null && shown.Contains(result))
          result.Bind(status, null, value);
      }
    }

    /// <summary>The chosen test options.</summary>
    public StressOptions Options {
      get { return chooser.Options; }
      set { chooser.SetOptions(value); }
    }

    public string? DriveVolume {
      get { return drive.SelectedVolume; }
      set { drive.SelectedVolume = value; }
    }

    public long DriveTestBytes {
      get { return drive.TestFileBytes; }
      set { drive.TestFileBytes = value; }
    }

    public bool IsRunning {
      get { return running; }
    }

    /// <summary>True while a result is on screen (until New test).</summary>
    public bool ShowsResult {
      get { return shown.Contains(result); }
    }

    private void ApplyTheme() {
      BackColor = theme.Background;
      scroller.BackColor = theme.Background;
      header.Theme = theme;
      unavailableCard.Theme = theme;
      foreach (EnergyModule m in new EnergyModule[] { chooser, live, result, history, bench, drive, certificates })
        m.Theme = theme;
      theme.ApplyScrollbars(scroller);
      Invalidate(true);
    }

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    private void Show(Control control, bool value) {
      if (value)
        shown.Add(control);
      else
        shown.Remove(control);
      // Set every time: while the page is hidden, Visible reads false whatever the child's own state.
      control.Visible = value;
    }

    protected override void OnVisibleChanged(EventArgs e) {
      base.OnVisibleChanged(e);
      if (Visible)
        LayoutContent();
    }

    // ---- state ----------------------------------------------------------------------

    /// <summary>The engine is missing from this build: tests and benchmarks cannot run.</summary>
    public void SetUnavailable(bool value) {
      unavailable = value;
      Show(unavailableCard, value);
      Show(chooser, !value && !running && !shown.Contains(result));
      Show(bench, !value);
      Show(drive, !value);
      UpdateBlocks();
      UpdateHeader();
      LayoutContent();
    }

    /// <summary>A run in progress, about once a second.</summary>
    public void ShowRun(StressStatus value) {
      bool starting = !running;
      status = value;
      running = true;
      live.Bind(value, environment);
      if (starting) {
        live.Stopping = false;
        Show(chooser, false);
        Show(result, false);
        Show(live, true);
        UpdateBlocks();
        LayoutContent();
        scroller.AutoScrollPosition = Point.Empty;
        if (ContainsFocus)
          live.FocusStop();
      }
      UpdateHeader();
    }

    /// <summary>Stop was pressed; the engine winds down.</summary>
    public void SetStopping() {
      if (running)
        live.Stopping = true;
    }

    /// <summary>A run ended: the result replaces the live view until New test.</summary>
    public void ShowResult(StressStatus value, StressCertificate? certificate) {
      bool focus = ContainsFocus;
      status = value;
      running = false;
      result.TakeCores(live);
      result.Bind(value, certificate, environment);
      Show(live, false);
      Show(chooser, false);
      Show(result, true);
      UpdateBlocks();
      UpdateHeader();
      LayoutContent();
      scroller.AutoScrollPosition = Point.Empty;
      if (focus)
        result.FocusNewTest();
    }

    /// <summary>Back to choosing a test.</summary>
    public void ShowChooser(bool focus) {
      running = false;
      Show(live, false);
      Show(result, false);
      Show(chooser, !unavailable);
      UpdateBlocks();
      UpdateHeader();
      LayoutContent();
      if (focus)
        chooser.Focus();
    }

    public void ShowBenchmarks(IReadOnlyList<BenchmarkResult> history, bool isRunning, string? progress, string? problem) {
      benchHistory = history;
      benchRunning = isRunning;
      benchProgress = progress;
      benchProblem = problem;
      UpdateBlocks();
    }

    public void ShowDrives(IReadOnlyList<DriveBenchmarkResult> history, bool isRunning, string? progress, string? problem) {
      driveHistory = history;
      driveRunning = isRunning;
      driveProgress = progress;
      driveProblem = problem;
      UpdateBlocks();
    }

    /// <summary>Every finished stability run, newest first.</summary>
    public void ShowHistory(IReadOnlyList<TestRunEntry> newestFirst) {
      runs = newestFirst;
      history.Bind(newestFirst, environment.CoreKinds);
    }

    /// <summary>The history's filter: 0 for all tests, else 1 + the test's place in the chooser.</summary>
    public int HistoryFilter {
      get { return history.Filter; }
      set { history.Filter = value; }
    }

    public void ShowCertificates(IReadOnlyList<StressCertificate> list) {
      certificates.Bind(list);
    }

    public void SetCertificateVerified(string id, bool? unchanged) {
      certificates.SetVerified(id, unchanged);
    }

    private string? DriveBlocked {
      get {
        return running ? "Not while a stability test runs." : benchRunning ? "Not while the benchmark runs." : null;
      }
    }

    /// <summary>One thing at a time: a test, the benchmark or the storage benchmark.</summary>
    private void UpdateBlocks() {
      chooser.BlockedReason = benchRunning ? "Wait for the benchmark to finish."
        : driveRunning ? "Wait for the storage benchmark to finish." : null;
      bench.Bind(benchHistory, benchRunning, benchProgress, benchProblem,
        running ? "Not while a stability test runs." : driveRunning ? "Not while the storage benchmark runs." : null);
      drive.Bind(environment.Volumes, driveHistory, driveRunning, driveProgress, driveProblem, DriveBlocked);
    }

    private void UpdateHeader() {
      if (unavailable && !running) {
        header.SetChip("Not available", TestTone.Neutral);
        return;
      }
      (string text, TestTone tone) = TestText.Chip(running || shown.Contains(result) ? status : null, running);
      header.SetChip(text, tone);
    }

    /// <summary>Esc on the page: stops a running test. True when handled.</summary>
    public bool HandleEscape() {
      if (!running)
        return false;
      StopRequested?.Invoke(this, EventArgs.Empty);
      return true;
    }

    // ---- certificates -----------------------------------------------------------------

    private void OnCertificateAction(StressCertificate certificate, string action) {
      IWin32Window? owner = FindForm();
      switch (action) {
        case "open":
          using (CertificateDialog dialog = new CertificateDialog(theme, certificate, CertificatesFolder))
            dialog.ShowDialog(owner);
          break;
        case "save":
          CertificateActions.SaveImage(owner, certificate);
          break;
        case "copy":
          CertificateActions.CopyImage(certificate);
          break;
        case "html":
          CertificateActions.OpenHtml(owner, certificate);
          break;
        case "folder":
          CertificateActions.OpenFolder(certificate, CertificatesFolder);
          break;
      }
    }

    private void Verify(StressCertificate certificate) {
      bool? state;
      try {
        state = VerifyCertificate(certificate);
      } catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException) {
        state = null;
      }
      certificates.SetVerified(certificate.Id, state);
    }

    // ---- layout ---------------------------------------------------------------------

    internal void LayoutContent() {
      if (IsDisposed)
        return;
      int margin = S(Theme.PageMargin), gap = S(Theme.Gutter);
      int width = Math.Max(S(320), scroller.ClientSize.Width - 2 * margin);
      Point scroll = scroller.AutoScrollPosition;
      int y = S(4);
      int tab = 0;
      scroller.SuspendLayout();

      void Place(Control control, int x, int top, int w, int h) {
        Rectangle bounds = new Rectangle(x + scroll.X, top + scroll.Y, w, h);
        if (control.Bounds != bounds)
          control.Bounds = bounds;
        control.TabIndex = tab++;
      }

      int Height(Control c, int w) {
        return c is EnergyModule m ? m.MeasureHeight(w) : c is HealthMessageCard n ? n.MeasureHeight(w) : 0;
      }

      foreach (Control c in new Control[] { unavailableCard, result, live, chooser, history }) {
        if (!shown.Contains(c))
          continue;
        int h = Height(c, width);
        Place(c, margin, y, width, h);
        y += h + gap;
      }

      bool both = shown.Contains(bench) && shown.Contains(drive);
      if (both && width >= S(1380)) {
        int left = (width - gap) / 2;
        int right = width - gap - left;
        int h = Math.Max(bench.MeasureHeight(left), drive.MeasureHeight(right));
        Place(bench, margin, y, left, h);
        Place(drive, margin + left + gap, y, right, h);
        y += h + gap;
      } else {
        foreach (Control c in new Control[] { bench, drive }) {
          if (!shown.Contains(c))
            continue;
          int h = Height(c, width);
          Place(c, margin, y, width, h);
          y += h + gap;
        }
      }
      if (shown.Contains(certificates)) {
        int h = certificates.MeasureHeight(width);
        Place(certificates, margin, y, width, h);
        y += h + gap;
      }
      scroller.AutoScrollMargin = new Size(0, margin);
      scroller.ResumeLayout(true);
      header.RightInset = Math.Max(0, scroller.Width - scroller.ClientSize.Width);
    }

    /// <summary>The height of everything in the scrolling area, for renders.</summary>
    public int ContentHeight {
      get {
        int bottom = 0;
        foreach (Control control in scroller.Controls)
          if (shown.Contains(control))
            bottom = Math.Max(bottom, control.Bottom - scroller.AutoScrollPosition.Y);
        return header.Height + bottom + S(Theme.PageMargin);
      }
    }

    /// <summary>Scrolls the page to the stability test, the benchmarks or the certificates (renders, links).</summary>
    public void Reveal(string part) {
      Control? target = part switch {
        "history" => history,
        "benchmarks" => bench,
        "storage" => drive,
        "certificates" => certificates,
        _ => null
      };
      int top = target == null ? 0 : target.Top - scroller.AutoScrollPosition.Y - S(4);
      scroller.AutoScrollPosition = new Point(0, Math.Max(0, top));
    }

    /// <summary>The certificate as an image (light, twice the size), for saving and the README.</summary>
    public static Bitmap RenderCertificate(StressCertificate certificate, Theme? theme = null, float scale = 2f) {
      return CertificateRenderer.Render(certificate, theme, scale);
    }

    private sealed class TestScroller : Panel {
      public TestScroller() {
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
      }

      protected override Point ScrollToControl(Control activeControl) {
        return DisplayRectangle.Location;
      }
    }
  }

  /// <summary>Page title, explanation and the state chip.</summary>
  internal sealed class TestHeader : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
    private const string TitleText = "Test";
    private const string SubtitleText = "Stability tests, benchmarks and storage speed. Certificates for passed 30- " +
      "and 60-minute runs.";

    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? titleFont, subtitleFont, chipFont;
    private string chip = "";
    private TestTone tone;
    private Rectangle chipBounds;
    private int rightInset;

    /// <summary>
    /// Room on the right taken by the content's scroll bar, so the chip lines
    /// up with the modules below it.
    /// </summary>
    public int RightInset {
      get { return rightInset; }
      set {
        if (rightInset == value)
          return;
        rightInset = value;
        Invalidate();
      }
    }

    public TestHeader() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      AccessibleRole = AccessibleRole.StaticText;
    }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        Invalidate();
      }
    }

    public void SetChip(string text, TestTone value) {
      if (chip == text && tone == value)
        return;
      bool sameSize = chip.Length == text.Length && tone == value;
      chip = text;
      tone = value;
      AccessibleName = TitleText + ": " + text;
      // The running clock changes every second: repaint only the chip.
      if (sameSize && chipBounds.Width > 0)
        Invalidate(Rectangle.Inflate(chipBounds, 2, 2));
      else
        Invalidate();
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      foreach (Font? font in new[] { titleFont, subtitleFont, chipFont })
        font?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.HeadingFamily, 17f, FontStyle.Regular, DeviceDpi);
      subtitleFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
      chipFont = Theme.CaptionFont(DeviceDpi, 8f);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      fontDpi = 0;
      UpdateHeight();
    }

    protected override void OnSizeChanged(EventArgs e) {
      base.OnSizeChanged(e);
      UpdateHeight();
    }

    private void UpdateHeight() {
      int height = Render(null);
      if (Height != height)
        Height = height;
    }

    private int Render(Graphics? g) {
      EnsureFonts();
      int margin = (int)S(Theme.PageMargin);
      int width = Math.Max(100, Width - 2 * margin);
      float y = S(22);
      if (chip.Length > 0) {
        // The chip keeps the width of its widest clock so it does not jitter.
        Size size = TestPaint.LampSize(chip, chipFont!, S(1));
        if (tone == TestTone.Running)
          size.Width = Math.Max(size.Width, TestPaint.LampSize("Running  00:00:00", chipFont!, S(1)).Width);
        chipBounds = new Rectangle(Width - margin - rightInset - size.Width, (int)(y + (titleFont!.Height - size.Height) / 2),
          size.Width, size.Height);
      }
      if (g != null) {
        TextRenderer.DrawText(g, TitleText, titleFont!, new Point(margin, (int)y), theme.Text,
          Flags | TextFormatFlags.SingleLine);
        if (chip.Length > 0)
          TestPaint.LampChip(g, theme, chipBounds, chip, chipFont!, tone, theme.Background, S(1));
      }
      y += titleFont!.Height + S(6);
      Size subtitle = TextRenderer.MeasureText(SubtitleText, subtitleFont!, new Size(width, int.MaxValue),
        Flags | TextFormatFlags.WordBreak);
      if (g != null)
        TextRenderer.DrawText(g, SubtitleText, subtitleFont!, new Rectangle(margin, (int)y, width, subtitle.Height),
          theme.TextSecondary, Flags | TextFormatFlags.WordBreak);
      y += subtitle.Height;
      return (int)Math.Ceiling(y + S(16));
    }

    protected override void OnPaint(PaintEventArgs e) {
      e.Graphics.Clear(theme.Background);
      e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
      Render(e.Graphics);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        foreach (Font? font in new[] { titleFont, subtitleFont, chipFont })
          font?.Dispose();
      base.Dispose(disposing);
    }
  }
}

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>The calm confirmation before a long, extreme or combined run.</summary>
  internal static class TestSheets {

    /// <summary>A sheet with what the run does, heat and noise, the safety limits and "save your work"; OK starts.</summary>
    public static MessageSheet Confirm(Theme theme, StressOptions options, TestEnvironment environment) {
      string length = TestText.LengthWords(options.Duration);
      // "60-minute", "2-hour": the length as an adjective.
      string adjective = TestText.LengthWords(options.Duration).Replace(TestText.Space, "-").Replace("minutes", "minute")
        .Replace("hours", "hour").Replace("seconds", "second");
      string title = options.Kind == StressKind.Power ? "Start the power test?"
        : options.Kind == StressKind.CpuCoreCycle ? "Start a " + adjective + " core-by-core test?"
        : "Start a " + adjective + " " + TestText.KindTitle(options.Kind).ToLowerInvariant() + " test?";
      MessageSheet sheet = new MessageSheet(theme, title, TestText.Summary(options));
      string what;
      switch (options.Kind) {
        case StressKind.CpuCoreCycle:
          what = "Each core in turn runs verified math on its own, at its highest boost clock, for " + length +
            " in all. Every result is checked, so a single unstable core shows up by number.";
          break;
        case StressKind.Memory:
          what = "Fills " + TestText.Percent(options.MemoryShare) + " of the free memory with patterns and checks them, " +
            "over and over, for " + length + ".";
          break;
        case StressKind.Gpu:
          what = "The graphics card runs verified compute and checks its video memory for " + length + ".";
          break;
        case StressKind.Power:
          what = "The processor and the graphics card run at full load together for " + length + ": the most power " +
            "the PC can draw, for the power supply and the cooling.";
          break;
        default:
          what = "Every core runs verified math" + (options.Intensity == StressIntensity.Extreme
            ? " with the widest instructions it has" : "") + " for " + length + ", and every result is checked.";
          break;
      }
      string part = options.Kind == StressKind.Gpu ? "graphics card" : options.Kind == StressKind.Power
        ? "processor and graphics card" : options.Kind == StressKind.Memory ? "processor and memory" : "processor";
      List<string> limits = new List<string>();
      if (TestText.UsesCpu(options.Kind))
        limits.Add("the processor reaches " + TestText.Temperature(options.CpuTemperatureLimit ?? environment.CpuLimitDefault,
          environment.Fahrenheit));
      if (TestText.UsesGpu(options.Kind))
        limits.Add("the graphics card reaches " + TestText.Temperature(options.GpuTemperatureLimit ?? environment.GpuLimitDefault,
          environment.Fahrenheit));
      sheet.Facts(new[] {
        new FactList.Item("What it does", what),
        new FactList.Item("Heat and noise", "The " + part + " will run as hot as it gets, and the fans will be loud. That " +
          "is expected and does no harm."),
        new FactList.Item("Safety", "It stops by itself if " + string.Join(" or ", limits) + ", if a fan stops, or if a part " +
          "reports a problem. Stop it any time with Stop or Esc; the rest of the app stays usable."),
        new FactList.Item("Before you start", "Save your work and close games. An unstable PC can freeze or restart " +
          "during the test: that is exactly what the test is there to find.")
      });
      sheet.Button("Start test", ButtonKind.Primary, DialogResult.OK)
        .Button("Cancel", ButtonKind.Secondary, DialogResult.Cancel);
      return sheet;
    }
  }
}
