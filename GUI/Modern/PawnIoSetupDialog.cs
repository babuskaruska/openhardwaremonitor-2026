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
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.LowLevel;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Guides the user to full sensor access: install PawnIO, download its
  /// modules, restart as administrator. One button always does the next
  /// thing. The restart itself belongs to the main window, so the dialog only
  /// reports <see cref="RestartRequested"/>.
  /// </summary>
  internal sealed class PawnIoSetupDialog : Form {

    private static readonly PawnIoSetupStep[] Steps = {
      PawnIoSetupStep.InstallDriver, PawnIoSetupStep.InstallModules,
      PawnIoSetupStep.RestartAsAdministrator
    };

    private readonly Theme theme;
    private readonly PawnIoSetupRunner runner;
    private readonly Func<PawnIoSetupStatus> captureStatus;
    private readonly PageHeader header;
    private readonly Panel sheet;
    private readonly SetupStepView[] stepViews;
    private int footerTop;
    private readonly SetupNoteView note;
    private readonly ModernButton actionButton;
    private readonly ModernButton closeButton;
    private readonly System.Windows.Forms.Timer spinner;

    private PawnIoSetupStatus status;
    private CancellationTokenSource? cancellation;
    private bool busy, closeRequested;
    private PawnIoSetupStep workingStep;
    private PawnIoSetupStep? failedStep;
    private string? error, progressText;

    public PawnIoSetupDialog(Theme theme)
      : this(theme, new PawnIoSetupRunner(ShellLauncher.OpenUrl), PawnIoSetupStatus.Capture) {
    }

    public PawnIoSetupDialog(Theme theme, PawnIoSetupRunner runner,
      Func<PawnIoSetupStatus> captureStatus) {
      this.theme = theme;
      this.runner = runner;
      this.captureStatus = captureStatus;
      status = captureStatus();

      Text = Tr("Full sensor access");
      FormBorderStyle = FormBorderStyle.FixedDialog;
      MaximizeBox = false;
      MinimizeBox = false;
      ShowIcon = false;
      ShowInTaskbar = false;
      StartPosition = FormStartPosition.CenterParent;
      AutoScaleMode = AutoScaleMode.None;
      BackColor = theme.Background;
      ForeColor = theme.Text;

      header = new PageHeader {
        Theme = theme,
        Title = Tr("Set up full sensor access"),
        Subtitle = Tr("Three steps unlock processor temperatures and power, and " +
          "motherboard fans, voltages and temperatures. Everything else already works.")
      };
      stepViews = new[] {
        new SetupStepView(theme, 1, Tr("Install the PawnIO driver"),
          Tr("PawnIO is a small, signed kernel driver that gives limited access to " +
          "sensor chips. It is installed with winget, and Windows asks for your permission.")),
        new SetupStepView(theme, 2, Tr("Download the sensor modules"),
          Tr("Signed modules from the PawnIO.Modules project on GitHub, saved in your " +
          "user folder. PawnIO checks each module's signature before using it.")),
        new SetupStepView(theme, 3, Tr("Restart as administrator"),
          Tr("PawnIO only works for apps running as administrator. OHM Bench " +
          "restarts, and Windows asks for your permission."))
      };
      // The steps share one ruled sheet, like the rows of a spec sheet,
      // rather than floating as separate cards.
      sheet = new Panel { BackColor = theme.Surface };
      sheet.Paint += (sender, e) => {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(theme.Background);
        using (GraphicsPath path = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, sheet.Width - 1f,
          sheet.Height - 1f), S(Theme.RadiusModule))) {
          g.FillPath(PaintCache.Brush(theme.Surface), path);
          g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), path);
        }
      };
      for (int i = 0; i < stepViews.Length; i++)
        stepViews[i].First = i == 0;
      sheet.Controls.AddRange(stepViews);
      note = new SetupNoteView(theme);
      actionButton = new ModernButton { Theme = theme, Kind = ButtonKind.Primary };
      closeButton = new ModernButton { Theme = theme, Kind = ButtonKind.Secondary, Text = Tr("Not now") };
      actionButton.Click += delegate { OnAction(); };
      closeButton.Click += delegate { Close(); };

      spinner = new System.Windows.Forms.Timer { Interval = 40 };
      spinner.Tick += delegate {
        foreach (SetupStepView view in stepViews)
          if (view.State == SetupStepState.Working)
            view.AdvanceSpinner();
      };

      Controls.Add(header);
      Controls.Add(sheet);
      Controls.Add(note);
      Controls.Add(closeButton);
      Controls.Add(actionButton);
      RefreshView();
    }

    /// <summary>True when the user chose to restart as administrator.</summary>
    public bool RestartRequested { get; private set; }

    /// <summary>A one-sentence state of the setup, for the settings page.</summary>
    internal static string Summarize(PawnIoSetupStatus status) {
      if (status.IsComplete)
        return TrF("Done. PawnIO {0} and its modules are in use.", status.DriverVersion);
      List<string> steps = new List<string>();
      foreach (PawnIoSetupStep step in status.RemainingSteps) {
        switch (step) {
          case PawnIoSetupStep.InstallDriver: steps.Add(Tr("install PawnIO")); break;
          case PawnIoSetupStep.InstallModules: steps.Add(Tr("download its modules")); break;
          default: steps.Add(status.IsElevated ? Tr("restart") : Tr("restart as administrator")); break;
        }
      }
      string list = steps.Count == 1 ? steps[0] :
        TrF("{0} and {1}", string.Join(", ", steps.GetRange(0, steps.Count - 1)), steps[steps.Count - 1]);
      return string.Format(System.Globalization.CultureInfo.CurrentCulture, TrNFormat(steps.Count,
        "One step left: {1}. A guided setup does this for you.",
        "{0} steps left: {1}. A guided setup does this for you."), steps.Count, list);
    }

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    protected override void OnHandleCreated(EventArgs e) {
      base.OnHandleCreated(e);
      theme.ApplyWindowChrome(this);
      LayoutContent();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e) {
      base.OnDpiChanged(e);
      LayoutContent();
    }

    // ---- state ------------------------------------------------------------------

    private void RefreshView() {
      if (!busy)
        status = captureStatus();

      bool installPending = !status.IsDone(PawnIoSetupStep.InstallDriver) ||
        !status.IsDone(PawnIoSetupStep.InstallModules);
      for (int i = 0; i < Steps.Length; i++) {
        PawnIoSetupStep step = Steps[i];
        SetupStepView view = stepViews[i];
        if (busy && step == workingStep) {
          view.State = SetupStepState.Working;
          view.Detail = progressText ?? Tr("Working…");
        } else if (!busy && failedStep == step && error != null) {
          view.State = SetupStepState.Failed;
          view.Detail = error;
        } else if (status.IsDone(step)) {
          view.State = SetupStepState.Done;
          view.Detail = DoneDetail(step);
        } else {
          view.State = SetupStepState.Pending;
          view.Detail = PendingDetail(step);
        }
      }
      spinner.Enabled = busy;

      if (busy) {
        note.Text = Tr("You can keep using OHM Bench while this runs.");
        note.Warning = false;
        actionButton.Text = Tr("Working…");
        actionButton.Enabled = false;
        closeButton.Text = Tr("Cancel");
        closeButton.Visible = true;
      } else if (status.IsComplete) {
        note.Text = null;
        actionButton.Text = Tr("Done");
        actionButton.Enabled = true;
        closeButton.Visible = false;
      } else if (installPending) {
        // The consent the winget command gives on the user's behalf is stated
        // before the button that gives it.
        note.Text = !status.DriverInstalled
          ? Tr("Install adds PawnIO, a signed kernel driver, and accepts the winget " +
            "source and package agreements on your behalf.")
          : Tr("Install downloads the modules from github.com.");
        note.Warning = !status.DriverInstalled;
        actionButton.Text = failedStep != null ? Tr("Try again") : Tr("Install");
        actionButton.Enabled = true;
        closeButton.Text = Tr("Not now");
        closeButton.Visible = true;
      } else {
        note.Text = null;
        actionButton.Text = status.IsElevated ? Tr("Restart") : Tr("Restart as administrator");
        actionButton.Enabled = true;
        closeButton.Text = Tr("Not now");
        closeButton.Visible = true;
      }
      LayoutContent();
    }

    private string? DoneDetail(PawnIoSetupStep step) {
      switch (step) {
        case PawnIoSetupStep.InstallDriver:
          return TrF("Installed, version {0}.", status.DriverVersion);
        case PawnIoSetupStep.InstallModules:
          return TrF("{0} are ready.", PawnIoSetupStatus.JoinNames(status.RequiredModules));
        default:
          return Tr("Running as administrator with full sensor access.");
      }
    }

    private string? PendingDetail(PawnIoSetupStep step) {
      switch (step) {
        case PawnIoSetupStep.InstallModules:
          return status.MissingModules.Count < status.RequiredModules.Count
            ? TrF("Missing: {0}.", string.Join(", ", status.MissingModules)) : null;
        case PawnIoSetupStep.RestartAsAdministrator:
          if (!status.IsElevated || !status.DriverInstalled || !status.ModulesInstalled)
            return null;
          // Everything is in place and elevated, yet not loaded: either it was
          // installed during this session or PawnIO refused something.
          return HardwareAccess.Tier == AccessTier.Deep && HardwareAccess.UnavailableReason != null
            ? HardwareAccess.UnavailableReason
            : Tr("Restart once so OHM Bench can load PawnIO.");
        default:
          return null;
      }
    }

    private async void OnAction() {
      if (busy)
        return;
      if (status.IsComplete) {
        DialogResult = DialogResult.OK;
        return;
      }
      if (!status.IsDone(PawnIoSetupStep.InstallDriver) ||
        !status.IsDone(PawnIoSetupStep.InstallModules)) {
        await RunInstallAsync();
        return;
      }
      RestartRequested = true;
      DialogResult = DialogResult.OK;
    }

    private async Task RunInstallAsync() {
      busy = true;
      failedStep = null;
      error = null;
      progressText = null;
      workingStep = status.DriverInstalled ? PawnIoSetupStep.InstallModules : PawnIoSetupStep.InstallDriver;
      cancellation = new CancellationTokenSource();
      RefreshView();

      // Progress<T> captures the UI thread, so reports arrive there.
      Progress<PawnIoSetupProgress> progress = new Progress<PawnIoSetupProgress>(report => {
        if (!busy || IsDisposed)
          return;
        workingStep = report.Step;
        progressText = report.Message;
        RefreshView();
      });

      try {
        PawnIoSetupRunResult result = await runner.RunAsync(progress, cancellation.Token);
        failedStep = result.FailedStep;
        error = result.Error;
      } catch (OperationCanceledException) {
        failedStep = workingStep;
        error = workingStep == PawnIoSetupStep.InstallDriver
          ? Tr("Stopped waiting for winget. PawnIO may still finish installing; choose Try again to check.")
          : Tr("The download was cancelled.");
      } catch (Exception ex) {
        failedStep = workingStep;
        error = TrF("Something went wrong: {0} Try again, or follow the " +
          "manual steps in Settings › Hardware access.", ex.Message);
      } finally {
        busy = false;
        progressText = null;
        cancellation.Dispose();
        cancellation = null;
      }

      if (IsDisposed)
        return;
      if (closeRequested) {
        Close();
        return;
      }
      RefreshView();
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
      if (busy) {
        // Close once the running step has stopped, so nothing is left writing
        // files behind a closed window.
        e.Cancel = true;
        closeRequested = true;
        progressText = Tr("Stopping…");
        cancellation?.Cancel();
        RefreshView();
      }
      base.OnFormClosing(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
      if (keyData == Keys.Escape) {
        Close();
        return true;
      }
      return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---- layout -------------------------------------------------------------------

    private void LayoutContent() {
      int pad = S(24);
      int width = S(560);
      int inner = width - 2 * pad;
      SuspendLayout();

      header.Bounds = new Rectangle(0, 0, width, header.Height);
      int y = header.Height;
      int line = Math.Max(1, S(1));
      int sheetY = line;
      foreach (SetupStepView view in stepViews) {
        int height = view.MeasureHeight(inner - 2 * line);
        view.Bounds = new Rectangle(line, sheetY, inner - 2 * line, height);
        sheetY += height;
      }
      sheet.Bounds = new Rectangle(pad, y, inner, sheetY + line);
      sheet.Invalidate();
      y += sheet.Height + S(14);

      note.Visible = !string.IsNullOrEmpty(note.Text);
      if (note.Visible) {
        int height = note.MeasureHeight(inner);
        note.Bounds = new Rectangle(pad, y + S(2), inner, height);
        y += height + S(2);
      }

      // The actions sit on a strip under a hairline, as in every dialog.
      y += S(10);
      footerTop = y;
      Size action = actionButton.GetPreferredSize(Size.Empty);
      Size close = closeButton.GetPreferredSize(Size.Empty);
      action.Width = Math.Max(action.Width, S(96));
      close.Width = Math.Max(close.Width, S(96));
      int buttonY = y + (S(64) - action.Height) / 2;
      actionButton.Bounds = new Rectangle(width - pad - action.Width, buttonY, action.Width, action.Height);
      closeButton.Bounds = new Rectangle(actionButton.Left - S(10) - close.Width, buttonY,
        close.Width, close.Height);
      y += S(64);
      Invalidate();

      Size client = new Size(width, y);
      if (ClientSize != client)
        ClientSize = client;
      ResumeLayout(false);
    }

    protected override void OnPaint(PaintEventArgs e) {
      base.OnPaint(e);
      if (footerTop > 0)
        e.Graphics.DrawLine(PaintCache.Pen(theme.Border, 1), 0, footerTop, Width, footerTop);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        spinner.Dispose();
        cancellation?.Dispose();
      }
      base.Dispose(disposing);
    }
  }

  internal enum SetupStepState {
    Pending,
    Working,
    Done,
    Failed
  }

  /// <summary>One numbered step on a card, with its state and a detail line.</summary>
  internal sealed class SetupStepView : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding |
      TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;

    private readonly Theme theme;
    private readonly int number;
    private readonly string title;
    private readonly string body;
    private SetupStepState state;
    private string? detail;
    private float spinnerAngle;
    private int fontDpi;
    private Font? titleFont, bodyFont;

    public SetupStepView(Theme theme, int number, string title, string body) {
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      this.theme = theme;
      this.number = number;
      this.title = title;
      this.body = body;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      BackColor = theme.Surface;
      AccessibleRole = AccessibleRole.StaticText;
      AccessibleName = TrF("Step {0}: {1}", number, title);
    }

    public SetupStepState State {
      get { return state; }
      set {
        if (state == value)
          return;
        state = value;
        UpdateAccessibility();
        Invalidate();
      }
    }

    public string? Detail {
      get { return detail; }
      set {
        if (detail == value)
          return;
        detail = value;
        UpdateAccessibility();
        Invalidate();
      }
    }

    /// <summary>The first row of the sheet has no hairline above it.</summary>
    public bool First { get; set; }

    public void AdvanceSpinner() {
      spinnerAngle = (spinnerAngle + 18) % 360;
      Invalidate();
    }

    private void UpdateAccessibility() {
      string text = state == SetupStepState.Done ? Tr("Done") :
        state == SetupStepState.Working ? Tr("In progress") :
        state == SetupStepState.Failed ? Tr("Failed") : Tr("Not done");
      AccessibleDescription = string.IsNullOrEmpty(detail) ? text : text + ". " + detail;
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      titleFont?.Dispose();
      bodyFont?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, DeviceDpi);
      bodyFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
      captionFont?.Dispose();
      captionFont = Theme.CaptionFont(DeviceDpi, 7.5f);
    }

    private Font? captionFont;

    private int TextLeft {
      get { return (int)(S(Theme.ModulePadding) + S(24) + S(14)); }
    }

    private int TextWidth(int width) {
      return Math.Max(80, width - TextLeft - (int)S(Theme.ModulePadding));
    }

    /// <summary>The lamp on the title line, or null while the step waits.</summary>
    private (string Text, Color Tint)? StateLamp {
      get {
        switch (state) {
          case SetupStepState.Done: return (Tr("Done"), theme.Signal);
          case SetupStepState.Working: return (Tr("Working"), theme.TextSecondary);
          case SetupStepState.Failed: return (Tr("Failed"), theme.Hot);
          default: return null;
        }
      }
    }

    private int Measure(string text, int width) {
      return TextRenderer.MeasureText(text, bodyFont!, new Size(width, int.MaxValue), Flags).Height;
    }

    public int MeasureHeight(int width) {
      EnsureFonts();
      int textWidth = TextWidth(width);
      int height = (int)S(16) + titleFont!.Height + (int)S(3) + Measure(body, textWidth);
      if (!string.IsNullOrEmpty(detail))
        height += (int)S(8) + Measure(detail, textWidth);
      return height + (int)S(16);
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Surface);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.HighQuality;
      float pad = S(Theme.ModulePadding);
      if (!First)
        g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), pad, 0.5f, Width - pad, 0.5f);

      float top = S(16);
      DrawIndicator(g, pad + S(12), top + titleFont!.Height / 2f);

      int textLeft = TextLeft;
      int textWidth = TextWidth(Width);
      (string Text, Color Tint)? lamp = StateLamp;
      if (lamp.HasValue) {
        SizeF size = Lamp.Measure(lamp.Value.Text, captionFont!, S(1));
        Lamp.Draw(g, theme, new PointF(Width - pad - size.Width, top + (titleFont.Height - size.Height) / 2),
          lamp.Value.Text, captionFont!, lamp.Value.Tint, S(1), theme.Surface);
      }
      TextRenderer.DrawText(g, title, titleFont, new Point(textLeft, (int)top), theme.Text,
        Flags & ~TextFormatFlags.WordBreak);
      int y = (int)top + titleFont.Height + (int)S(3);
      int bodyHeight = Measure(body, textWidth);
      TextRenderer.DrawText(g, body, bodyFont!, new Rectangle(textLeft, y, textWidth, bodyHeight),
        theme.TextSecondary, Flags);
      y += bodyHeight;

      if (!string.IsNullOrEmpty(detail)) {
        y += (int)S(8);
        Color color = state == SetupStepState.Failed ? theme.Hot
          : state == SetupStepState.Working ? theme.Accent
          : state == SetupStepState.Done ? theme.Good : theme.TextSecondary;
        TextRenderer.DrawText(g, detail, bodyFont!,
          new Rectangle(textLeft, y, textWidth, Measure(detail, textWidth)), color, Flags);
      }
    }

    /// <summary>
    /// The step number in a hairline box, like the code box of a module; a
    /// filled box with a tick when done, with a bar when failed, and an
    /// arc turning inside the box while the step runs.
    /// </summary>
    private void DrawIndicator(Graphics g, float cx, float cy) {
      float r = S(12);
      RectangleF circle = new RectangleF(cx - r, cy - r, 2 * r, 2 * r);
      float radius = S(Theme.RadiusSmall + 1);
      switch (state) {
        case SetupStepState.Done:
          using (GraphicsPath box = Theme.RoundedRect(circle, radius))
            g.FillPath(PaintCache.Brush(theme.Signal), box);
          using (Pen pen = new Pen(theme.OnAccent, S(2.2f)) {
            StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
          })
            g.DrawLines(pen, new[] {
              new PointF(cx - S(5.5f), cy + S(0.5f)),
              new PointF(cx - S(1.5f), cy + S(4.5f)),
              new PointF(cx + S(6), cy - S(4.5f))
            });
          break;
        case SetupStepState.Failed:
          using (GraphicsPath box = Theme.RoundedRect(circle, radius))
            g.FillPath(PaintCache.Brush(theme.Hot), box);
          using (Pen pen = new Pen(theme.OnAccent, S(2.4f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(pen, cx, cy - S(6), cx, cy + S(1.5f));
          g.FillEllipse(PaintCache.Brush(theme.OnAccent), cx - S(1.5f), cy + S(4), S(3), S(3));
          break;
        case SetupStepState.Working:
          using (GraphicsPath box = Theme.RoundedRect(RectangleF.Inflate(circle, -S(0.5f), -S(0.5f)), radius))
            g.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, S(1))), box);
          RectangleF ring = RectangleF.Inflate(circle, -S(6), -S(6));
          using (Pen arc = new Pen(theme.Accent, S(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawArc(arc, ring, spinnerAngle, 100);
          break;
        default:
          using (GraphicsPath box = Theme.RoundedRect(RectangleF.Inflate(circle, -S(0.5f), -S(0.5f)), radius))
            g.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, S(1))), box);
          TextRenderer.DrawText(g, number.ToString(System.Globalization.CultureInfo.CurrentCulture),
            captionFont!, Rectangle.Round(circle), theme.TextSecondary,
            TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
          break;
      }
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        titleFont?.Dispose();
        bodyFont?.Dispose();
        captionFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }

  /// <summary>A short wrapped note under the steps, plain or as a caution.</summary>
  internal sealed class SetupNoteView : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding |
      TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;

    private readonly Theme theme;
    private int fontDpi;
    private Font? font;
    private bool warning;

    public SetupNoteView(Theme theme) {
      this.theme = theme;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      BackColor = theme.Background;
      AccessibleRole = AccessibleRole.StaticText;
    }

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text {
      get { return base.Text; }
      set {
        base.Text = value;
        AccessibleName = value;
        Invalidate();
      }
    }

    public bool Warning {
      get { return warning; }
      set {
        warning = value;
        Invalidate();
      }
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFont() {
      if (fontDpi == DeviceDpi && font != null)
        return;
      font?.Dispose();
      fontDpi = DeviceDpi;
      font = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
    }

    public int MeasureHeight(int width) {
      EnsureFont();
      return TextRenderer.MeasureText(Text, font!,
        new Size(Math.Max(80, width - (int)S(18)), int.MaxValue), Flags).Height + (int)S(2);
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFont();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      float dot = S(7);
      using (SolidBrush brush = new SolidBrush(warning ? theme.Warm : theme.TextTertiary))
        g.FillEllipse(brush, S(2), font!.Height / 2f - dot / 2, dot, dot);
      TextRenderer.DrawText(g, Text, font,
        new Rectangle((int)S(18), 0, Math.Max(80, Width - (int)S(18)), Height),
        warning ? Theme.Blend(theme.Warm, theme.Text, theme.IsDark ? 0.35f : 0.25f) : theme.TextSecondary,
        Flags);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        font?.Dispose();
      base.Dispose(disposing);
    }
  }
}
