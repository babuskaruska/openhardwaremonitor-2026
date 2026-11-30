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
using System.Linq;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>What the tuner dialog needs from the application.</summary>
  public interface IFanCurveTunerHost {

    /// <summary>Why this fan cannot be tuned now, or null when it can.</summary>
    string? CannotTuneReason(ISensor control);

    /// <summary>The temperature a tuned curve follows by default: the fan's curve's, else the processor package.</summary>
    string? DefaultSource(ISensor control);

    IReadOnlyList<ISensor> TemperatureSensors();

    ISensor? FindSensor(string identifier);

    FanCalibration? Calibration(ISensor control);

    FanCurve? CurrentCurve(ISensor control);

    /// <summary>The processor limit the stress test uses, which the tuner stops 5 °C short of.</summary>
    double CpuLimit { get; }

    /// <summary>True when the stress test can provide the controlled load.</summary>
    bool TestLoadAvailable { get; }

    /// <summary>The running (or most recent) tuner run.</summary>
    FanCurveTuner? Tuner { get; }

    /// <summary>Starts a run; null with a reason when it cannot.</summary>
    FanCurveTuner? Start(ISensor control, string sourceIdentifier, float target, bool testLoad, out string? problem);

    void Cancel();

    /// <summary>Makes the proposed curve the fan's curve, keeping the previous setting for <see cref="Revert"/>.</summary>
    void Apply(ISensor control, FanCurve curve);

    bool CanRevert(ISensor control);

    bool Revert(ISensor control);
  }

  /// <summary>
  /// The fan curve tuner: a page that explains the run and asks for the
  /// target, the run itself (chart, steps, cancel), and the result (before
  /// and after, notes, apply or not, revert). Nothing starts until the user
  /// presses Start, and nothing is applied until they press Apply.
  /// </summary>
  internal sealed class FanTunerDialog : ModernDialog {

    private readonly ISensor control;
    private readonly IFanCurveTunerHost host;
    private readonly Panel body;
    private readonly ModernButton start, apply, revert, cancelRun, close;
    private readonly Timer timer;
    private FanCurveTuner? tuner;
    private string? sourceIdentifier;
    private float target = 80;
    private bool testLoad = true;
    // A graphics card fan: the core temperature, the GPU test load, the card's minimum as the floor.
    private readonly bool graphics;
    private bool applied;
    private Page page = Page.Setup;
    private TunerChart? chart;
    private TunerSteps? steps;
    private TunerText? status;
    private FanCurve? curveBefore;

    private enum Page { Setup, Running, Result }

    public FanTunerDialog(Theme theme, ISensor control, IFanCurveTunerHost host)
      : base(theme, Tr("Find the quietest curve"), control.Hardware.Name + "  ·  " + control.Name) {
      this.control = control;
      this.host = host;
      graphics = FanControlService.IsGraphicsCard(control);
      if (graphics)
        target = GpuFanTuning.DefaultTarget;
      ClientSize = new Size(Px(760), Px(720));
      MinimumSize = new Size(Px(600), Px(520));
      body = new BufferedScrollPanel { AutoScroll = true, BackColor = theme.Background, Padding = new Padding(Px(24), Px(4), Px(24), Px(16)) };
      body.Resize += delegate { LayoutBody(); };
      SetContent(body);

      close = AddButton(Tr("Close"), ButtonKind.Secondary, Close);
      revert = AddButton(Tr("Put back the previous setting"), ButtonKind.Secondary, OnRevert);
      cancelRun = AddButton(Tr("Cancel the run"), ButtonKind.Secondary, OnCancelRun);
      apply = AddButton(Tr("Apply curve"), ButtonKind.Primary, OnApply);
      start = AddButton(Tr("Start"), ButtonKind.Primary, OnStart);
      // Footer order, right to left: primary, then the others, then Close.
      timer = new Timer { Interval = 1000 };
      timer.Tick += delegate { Poll(); };

      sourceIdentifier = host.DefaultSource(control);
      curveBefore = host.CurrentCurve(control);
      FanCurveTuner? existing = host.Tuner;
      if (existing != null && existing.IsRunning && existing.ControlIdentifier == control.Identifier.ToString()) {
        tuner = existing;
        ShowRunning(existing.Progress);
        timer.Start();
      } else {
        ShowSetup();
      }
    }

    /// <summary>The run shown, for the window that opened the dialog.</summary>
    public FanCurveTuner? Run {
      get { return tuner; }
    }

    // ---- pages ---------------------------------------------------------------------

    private void SetButtons(bool showStart, bool showApply, bool showCancel, bool showRevert) {
      SetButtonVisible(start, showStart);
      SetButtonVisible(apply, showApply);
      SetButtonVisible(cancelRun, showCancel);
      SetButtonVisible(revert, showRevert);
      SetButtonVisible(close, !showCancel);
    }

    private void Clear() {
      foreach (Control c in body.Controls.Cast<Control>().ToList()) {
        body.Controls.Remove(c);
        c.Dispose();
      }
      chart = null;
      steps = null;
      status = null;
    }

    private T Add<T>(T child) where T : Control {
      if (child is TunerView view)
        view.Theme = UiTheme;
      body.Controls.Add(child);
      return child;
    }

    private void LayoutBody() {
      int width = Math.Max(Px(200), body.ClientSize.Width - body.Padding.Horizontal);
      int y = body.Padding.Top + body.AutoScrollPosition.Y;
      foreach (Control c in body.Controls) {
        if (c is TunerText text)
          c.Height = text.Measure(width);
        else if (c is TunerSteps table)
          c.Height = table.PreferredHeight;
        c.Bounds = new Rectangle(body.Padding.Left, y, width, c.Height);
        y += c.Height + Px(c is TunerText t && t.Tight ? 6 : 14);
      }
      int total = y - body.AutoScrollPosition.Y + body.Padding.Bottom;
      if (body.AutoScrollMinSize.Height != total)
        body.AutoScrollMinSize = new Size(0, total);
    }

    /// <summary>The first page: what happens, the target, the load; Start.</summary>
    internal void ShowSetup() {
      page = Page.Setup;
      Clear();
      body.SuspendLayout();
      string? reason = host.CannotTuneReason(control);
      FanCalibration? calibration = host.Calibration(control);
      float floor = calibration != null
        ? Math.Min(control.Control?.MaxSoftwareValue ?? 100, Math.Max(control.Control?.MinSoftwareValue ?? 0, calibration.StartDuty))
        : float.NaN;
      CultureInfo c = CultureInfo.CurrentCulture;

      Add(new TunerText(graphics
        ? Tr("The tuner runs this fan at several speeds while the graphics card works, measures how the " +
          "temperature responds, and proposes the quietest curve that keeps the temperature you choose. " +
          "It takes 10 to 20 minutes. Fan speed stands in for noise; if you own a sound meter you can add " +
          "its readings at the end.")
        : Tr("The tuner runs this fan at several speeds while the processor works, measures how the " +
        "temperature responds, and proposes the quietest curve that keeps the temperature you choose. " +
        "It takes 10 to 20 minutes. Fan speed stands in for noise; if you own a sound meter you can add " +
        "its readings at the end.")));

      TunerSettingRow sourceRow = Add(new TunerSettingRow(Tr("Temperature to keep")) { Theme = UiTheme });
      ModernButton sourceButton = new ModernButton { Kind = ButtonKind.Secondary, Theme = UiTheme, SurfaceColor = UiTheme.Background };
      sourceButton.Text = SourceName(sourceIdentifier) + "  ▾";
      sourceButton.Click += delegate { ShowSourceMenu(sourceButton); };
      sourceRow.SetEditor(sourceButton);

      TunerSettingRow targetRow = Add(new TunerSettingRow(Tr("Target under load")) { Theme = UiTheme });
      TunerStepper stepper = new TunerStepper(UiTheme, target, 50, 95, v => target = v);
      targetRow.SetEditor(stepper);

      TunerSettingRow loadRow = Add(new TunerSettingRow(Tr("Load during the run")) { Theme = UiTheme });
      SegmentedControl load = new SegmentedControl {
        Items = new[] { Tr("Test load (moderate)"), Tr("My own load") },
        Theme = UiTheme, SurfaceColor = UiTheme.Background
      };
      load.SelectedIndex = testLoad && host.TestLoadAvailable ? 0 : 1;
      testLoad = load.SelectedIndex == 0;
      load.Enabled = host.TestLoadAvailable;
      load.SelectedIndexChanged += delegate {
        testLoad = load.SelectedIndex == 0;
        ShowSetupNotes();
      };
      loadRow.SetEditor(load);

      Add(new TunerText(Theme.Caption(Tr("What happens"))) { Tight = true, Caption = true });
      notes = Add(new TunerText(""));
      ShowSetupNotes();

      if (reason != null)
        Add(new TunerText(reason) { Warm = true });
      body.ResumeLayout(false);
      LayoutBody();
      Header.Subtitle = control.Hardware.Name + "  ·  " + control.Name;
      start.Enabled = reason == null && sourceIdentifier != null;
      SetButtons(true, false, false, host.CanRevert(control));
      ActiveControl = start.Enabled ? start : close;

      void ShowSetupNotes() {
        string text = "•  " + (float.IsFinite(floor)
            ? graphics
              ? TrF("First your current setting is watched under the load until the temperature settles. Then the fan runs " +
                "at full speed, then slower in steps, down to {0:0} %, the card's minimum for this fan. Below it a card with a zero-RPM mode " +
                "may stop the fan, so the run and the curve never go lower.", floor)
              : TrF("First your current setting is watched under the load until the temperature settles. Then the fan runs " +
                "at full speed, then slower in steps, down to {0:0} %, the slowest speed it reliably starts at (from its calibration). " +
                "It never goes lower.", floor)
            : Tr("First your current setting is watched under the load until the temperature settles. Then the fan runs " +
              "at full speed, then slower in steps.")) +
          "\n•  " + TrF("The run stops at once, ends the load and gives the fan its previous setting back if a temperature " +
            "comes within 5 °C of its limit (processor {0:0} °C, graphics card 90 °C, its hot spot 105 °C), " +
            "a reading is lost, the fan stops, something else changes the fan, or you cancel. The fan watchdog keeps watching throughout.",
            host.CpuLimit) +
          "\n•  " + Tr("Nothing is applied until you confirm the result, and your previous setting can be put back with one click.");
        if (testLoad && graphics)
          text += "\n•  " + Tr("The test load runs the stress test's graphics card test at a moderate level (the card works about " +
            "70 % of the time). The card gets warm and the fan loud at full speed; that is expected.");
        else if (testLoad)
          text += "\n•  " + Tr("The test load keeps every processor thread busy at a moderate level (the stress test's medium data). " +
            "The PC gets warm and the fan loud at full speed; that is expected.");
        else
          text += "\n•  " + (graphics
            ? Tr("Keep your own load (a game, a render) steady for the whole run; a load that changes makes the result less certain. " +
              "A game in a fixed scene, or its benchmark on a loop, works well.")
            : Tr("Keep your own load (a game, a render) steady for the whole run; a load that changes makes the result less certain."));
        if (notes != null) {
          notes.Value = text;
          LayoutBody();
        }
      }
    }

    private TunerText? notes;

    private string SourceName(string? id) {
      if (id == null)
        return Tr("No temperature sensor");
      ISensor? sensor = host.FindSensor(id);
      return sensor != null ? FanCurveEditor.SensorName(sensor) : Tr("A sensor that is not available");
    }

    private void ShowSourceMenu(ModernButton button) {
      ContextMenuStrip menu = new ContextMenuStrip();
      IHardware? group = null;
      foreach (ISensor sensor in host.TemperatureSensors()) {
        if (sensor.Hardware != group) {
          if (menu.Items.Count > 0)
            menu.Items.Add(new ToolStripSeparator());
          group = sensor.Hardware;
          menu.Items.Add(new ToolStripMenuItem(group?.Name ?? "") { Enabled = false });
        }
        string id = sensor.Identifier.ToString();
        ToolStripMenuItem item = new ToolStripMenuItem(sensor.Name) { Checked = id == sourceIdentifier };
        item.Click += delegate {
          sourceIdentifier = id;
          button.Text = SourceName(id) + "  ▾";
          start.Enabled = host.CannotTuneReason(control) == null;
        };
        menu.Items.Add(item);
      }
      menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
      menu.Show(button, new Point(0, button.Height));
    }

    /// <summary>The run: chart, status, steps; Cancel.</summary>
    internal void ShowRunning(FanTunerProgress progress) {
      if (page != Page.Running || chart == null) {
        page = Page.Running;
        Clear();
        chart = Add(new TunerChart { Height = Px(280) });
        status = Add(new TunerText("") { Strong = true });
        steps = Add(new TunerSteps());
        SetButtons(false, false, true, false);
        Header.Subtitle = control.Name + "  ·  " + Tr("keep this window open; closing it stops the run");
      }
      chart.SetProgress(progress, tuner?.Options.TargetTemperature ?? target);
      CultureInfo c = CultureInfo.CurrentCulture;
      List<string> parts = new List<string> { progress.Description };
      parts.Add(TrF("{0} of about {1}", Clock(progress.ElapsedSeconds), Clock(progress.EstimatedSeconds)));
      if (progress.Temperature.HasValue)
        parts.Add(progress.Temperature.Value.ToString("0.0", c) + " °C");
      if (progress.Rpm.HasValue)
        parts.Add(progress.Rpm.Value.ToString("N0", c) + " RPM");
      status!.Value = string.Join("  ·  ", parts);
      steps!.SetRows(progress.Observations, progress.IsRunning
        ? (progress.Phase == FanTunerPhase.Baseline ? Tr("Your setting: measuring…")
          : TrF("Step {0}: measuring at {1:0} %…", progress.StepIndex + 1, progress.Duty ?? 0))
        : null);
      LayoutBody();
    }

    private static string Clock(double seconds) {
      TimeSpan t = TimeSpan.FromSeconds(Math.Max(0, seconds));
      return ((int)t.TotalMinutes).ToString(CultureInfo.CurrentCulture) + ":" + t.Seconds.ToString("00", CultureInfo.CurrentCulture);
    }

    /// <summary>The result: before and after, notes, apply; or why the run stopped.</summary>
    internal void ShowResult(FanTunerResult result) {
      page = Page.Result;
      Clear();
      CultureInfo c = CultureInfo.CurrentCulture;
      if (result.Outcome == FanTunerOutcome.Completed && result.Plan != null) {
        FanCurvePlan plan = result.Plan;
        Add(new TunerText(result.Message) { Strong = true, Warm = !plan.TargetReachable });
        TunerComparison comparison = Add(new TunerComparison { Height = Px(230) });
        comparison.SetResult(result, curveBefore);
        List<string> lines = new List<string>();
        lines.Add(TrF("The curve keeps {0:0} °C with {1:0} °C to spare under the load of the run ({2}). " +
          "A heavier load gets more cooling: the curve reaches full speed at {3:0} °C.",
          plan.Target, plan.Margin, result.LoadDescription, plan.Curve.Points[plan.Curve.Points.Count - 1].Temperature));
        if (result.Before != null && result.BeforePredicted != null)
          lines.Add(TrF("Check of the model: it puts your setting at {0:0.0} °C; measured {1:0.0} °C.",
            result.BeforePredicted.Temperature, result.Before.Temperature));
        if (result.Model != null)
          lines.Add(TrF("Model: {0}; fit uncertainty about {1:0.0} °C.", result.Model.Name, result.Model.RmsError));
        lines.AddRange(plan.Notes);
        Add(new TunerText(string.Join("\n", lines.Select(l => "•  " + l))));
        steps = Add(new TunerSteps());
        steps.SetRows(result.Observations, null);
        Add(new TunerText(Theme.Caption(Tr("Your sound meter (optional)"))) { Tight = true, Caption = true });
        TunerSettingRow noise = Add(new TunerSettingRow(Tr("dB(A) before and after")) { Theme = UiTheme });
        noise.SetEditor(new TunerNoiseFields(UiTheme, result, () => comparison.Invalidate()));
        SetButtons(false, !applied, false, applied || host.CanRevert(control));
        apply.Enabled = !applied;
        Header.Subtitle = control.Name + "  ·  " + (applied ? Tr("nothing has been applied") : Tr("nothing has been applied yet"));
        if (applied)
          Header.Subtitle = control.Name + "  ·  " + Tr("the proposed curve is applied");
      } else {
        Add(new TunerText(result.Message) { Strong = true, Warm = result.Outcome != FanTunerOutcome.Cancelled });
        Add(new TunerText(OutcomeText(result.Outcome)));
        if (result.Observations.Count > 0) {
          steps = Add(new TunerSteps());
          steps.SetRows(result.Observations, null);
        }
        SetButtons(false, false, false, host.CanRevert(control));
        Header.Subtitle = control.Name + "  ·  " + Tr("nothing was changed");
      }
      LayoutBody();
    }

    private static string OutcomeText(FanTunerOutcome outcome) {
      switch (outcome) {
        case FanTunerOutcome.SafetyStop:
          return Tr("The load was stopped and the fan has its previous setting back. No curve was proposed: a curve " +
            "from an interrupted run could be wrong. Check the cooler (dust, a fan that does not spin, the pump) before " +
            "trying again.");
        case FanTunerOutcome.Interrupted:
          return Tr("Something else (a profile, another program, the fan's own controller) changed the fan during the run, " +
            "so the tuner stopped and left the fan as that set it.");
        case FanTunerOutcome.TimedOut:
          return Tr("The run took longer than its time budget, which happens with a load that keeps changing. Try the test load.");
        case FanTunerOutcome.Cancelled:
          return Tr("The fan has its previous setting back.");
        default:
          return Tr("The fan has its previous setting back.");
      }
    }

    // ---- actions ---------------------------------------------------------------------

    private void OnStart() {
      if (sourceIdentifier == null)
        return;
      FanCurveTuner? started = host.Start(control, sourceIdentifier, target, testLoad, out string? problem);
      if (started == null) {
        ModernMessage.Show(this, Tr("Find the quietest curve"), problem ?? Tr("The run could not start."), Tr("Not started"), Severity.Warm);
        return;
      }
      tuner = started;
      applied = false;
      ShowRunning(started.Progress);
      timer.Start();
    }

    private void Poll() {
      FanCurveTuner? run = tuner;
      if (run == null) {
        timer.Stop();
        return;
      }
      FanTunerProgress progress = run.Progress;
      if (progress.IsRunning) {
        ShowRunning(progress);
        return;
      }
      timer.Stop();
      if (run.Result != null)
        ShowResult(run.Result);
    }

    private void OnCancelRun() {
      host.Cancel();
      Poll();
    }

    private void OnApply() {
      FanCurve? curve = tuner?.Result?.Plan?.Curve;
      if (curve == null)
        return;
      host.Apply(control, curve);
      applied = true;
      if (tuner?.Result != null)
        ShowResult(tuner.Result);
    }

    private void OnRevert() {
      if (!host.Revert(control))
        return;
      applied = false;
      ModernMessage.Show(this, Tr("Find the quietest curve"), Tr("The fan has the setting it had before the tuned curve."));
      if (page == Page.Result && tuner?.Result != null)
        ShowResult(tuner.Result);
      else
        ShowSetup();
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
      if (tuner != null && tuner.IsRunning) {
        if (!ModernMessage.Confirm(this, Tr("Stop the run?"), Tr("Closing this window stops the run. The load stops and the " +
          "fan gets its previous setting back."), Tr("Stop the run"))) {
          e.Cancel = true;
          return;
        }
        host.Cancel();
      }
      timer.Stop();
      base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        timer.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>A paragraph (or several, one per line) that wraps to the width it is given.</summary>
  internal sealed class TunerText : TunerView {

    private string value;

    public TunerText(string text) {
      value = text;
    }

    public string Value {
      get { return value; }
      set {
        this.value = value ?? "";
        AccessibleName = this.value;
        Invalidate();
      }
    }

    public bool Strong { get; set; }
    public bool Warm { get; set; }
    public bool Caption { get; set; }
    /// <summary>Less space after it (a caption above its content).</summary>
    public bool Tight { get; set; }

    private Font Font0 {
      get { return Caption ? CaptionFont : Strong ? StrongFont : BodyFont; }
    }

    public int Measure(int width) {
      return TextRenderer.MeasureText(value.Length == 0 ? " " : value, Font0, new Size(width, int.MaxValue),
        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak).Height;
    }

    protected override void OnPaint(PaintEventArgs e) {
      e.Graphics.Clear(Parent?.BackColor ?? Theme.Background);
      Color color = Caption ? Theme.TextTertiary : Warm ? Theme.Blend(Theme.Warm, Theme.Text, Theme.IsDark ? 0.15f : 0.2f)
        : Strong ? Theme.Text : Theme.TextSecondary;
      TextRenderer.DrawText(e.Graphics, value, Font0, ClientRectangle, color,
        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
    }
  }

  /// <summary>A label on the left and one control on the right, on a hairline module.</summary>
  internal sealed class TunerSettingRow : Panel {

    private readonly string label;
    private Control? editor;
    private Theme theme = Theme.Current;

    public TunerSettingRow(string label) {
      this.label = label;
      DoubleBuffered = true;
      ResizeRedraw = true;
      Height = (int)Math.Round(48 * DeviceDpi / 96f);
    }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = value.Surface;
        Invalidate();
      }
    }

    public void SetEditor(Control control) {
      editor = control;
      if (control is ModernControl modern) {
        modern.Theme = theme;
        modern.SurfaceColor = theme.Surface;
      }
      Controls.Add(control);
      PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      if (editor == null)
        return;
      float s = DeviceDpi / 96f;
      Size size = editor is SegmentedControl || editor is ModernButton ? editor.GetPreferredSize(Size.Empty) : editor.Size;
      editor.Bounds = new Rectangle(Width - size.Width - (int)(16 * s), (Height - size.Height) / 2, size.Width, size.Height);
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      g.Clear(Parent?.BackColor ?? theme.Background);
      g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
      float s = DeviceDpi / 96f;
      RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
      using (var path = Theme.RoundedRect(r, Theme.RadiusModule * s)) {
        g.FillPath(PaintCache.Brush(theme.Surface), path);
        g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, s)), path);
      }
      using (Font font = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, DeviceDpi))
        TextRenderer.DrawText(g, label, font, new Rectangle((int)(16 * s), 0, Width / 2, Height), theme.Text,
          TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
    }
  }

  /// <summary>− 80 °C +: whole degrees between a minimum and a maximum.</summary>
  internal sealed class TunerStepper : Panel {

    private readonly ModernButton less, more;
    private readonly Label value;
    private float current;

    public TunerStepper(Theme theme, float start, float minimum, float maximum, Action<float> changed) {
      current = start;
      float s = DeviceDpi / 96f;
      Size = new Size((int)(150 * s), (int)(32 * s));
      BackColor = theme.Surface;
      less = new ModernButton { Text = "−", Theme = theme, SurfaceColor = theme.Surface, AccessibleName = Tr("Lower target") };
      more = new ModernButton { Text = "+", Theme = theme, SurfaceColor = theme.Surface, AccessibleName = Tr("Higher target") };
      value = new Label {
        TextAlign = ContentAlignment.MiddleCenter, ForeColor = theme.Text, BackColor = theme.Surface,
        Font = Theme.FigureFont(DeviceDpi, 12f)
      };
      void Update() {
        value.Text = current.ToString("0", CultureInfo.CurrentCulture) + " °C";
        AccessibleName = TrF("Target {0}", value.Text);
        less.Enabled = current > minimum;
        more.Enabled = current < maximum;
      }
      less.Click += delegate { current = Math.Max(minimum, current - 1); Update(); changed(current); };
      more.Click += delegate { current = Math.Min(maximum, current + 1); Update(); changed(current); };
      Controls.Add(less);
      Controls.Add(value);
      Controls.Add(more);
      Update();
    }

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      if (less == null)
        return;
      int h = Height;
      less.Bounds = new Rectangle(0, 0, h, h);
      more.Bounds = new Rectangle(Width - h, 0, h, h);
      value.Bounds = new Rectangle(h, 0, Width - 2 * h, h);
    }
  }

  /// <summary>Two numbers a user with a sound meter may enter; shown in the comparison, used for nothing else.</summary>
  internal sealed class TunerNoiseFields : Panel {

    public TunerNoiseFields(Theme theme, FanTunerResult result, Action changed) {
      float s = DeviceDpi / 96f;
      Size = new Size((int)(230 * s), (int)(30 * s));
      BackColor = theme.Surface;
      ModernTextField before = new ModernTextField { Theme = theme, SurfaceColor = theme.Surface, LogicalWidth = 90,
        Placeholder = Tr("before"), AccessibleName = Tr("Sound level before, dB(A)") };
      ModernTextField after = new ModernTextField { Theme = theme, SurfaceColor = theme.Surface, LogicalWidth = 90,
        Placeholder = Tr("after"), AccessibleName = Tr("Sound level after, dB(A)") };
      if (result.NoiseBeforeDb.HasValue)
        before.Text = result.NoiseBeforeDb.Value.ToString("0.0", CultureInfo.CurrentCulture);
      if (result.NoiseAfterDb.HasValue)
        after.Text = result.NoiseAfterDb.Value.ToString("0.0", CultureInfo.CurrentCulture);
      static float? Parse(string text) {
        return float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out float v) && v > 0 && v < 140
          ? v : null;
      }
      before.TextChanged += delegate { result.NoiseBeforeDb = Parse(before.Text); changed(); };
      after.TextChanged += delegate { result.NoiseAfterDb = Parse(after.Text); changed(); };
      before.Bounds = new Rectangle(0, 0, (int)(110 * s), Height);
      after.Bounds = new Rectangle((int)(120 * s), 0, (int)(110 * s), Height);
      Controls.Add(before);
      Controls.Add(after);
    }
  }
}
