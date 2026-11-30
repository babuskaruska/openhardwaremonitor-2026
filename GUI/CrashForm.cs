/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Shown after an unhandled exception, once <see cref="CrashReporter"/> has
  /// saved the report. The 2009 dialog asked for an email address and a
  /// comment to upload to a server that no longer exists; this one points to
  /// the saved file and to GitHub instead.
  ///
  /// It is laid out like the other dialogs (a state lamp, a heading, the
  /// report in a ruled well, the actions on a strip under a hairline) but
  /// with plain controls and no animation, since it runs after something
  /// already went wrong.
  /// </summary>
  internal sealed class CrashForm : Form {

    private readonly string? reportPath;
    private readonly string issueUrl;
    private readonly Theme theme = Theme.Current;
    private readonly Font reportFont;
    private readonly ModernButton closeButton;
    private readonly ModernButton copyButton;
    private readonly bool canContinue;

    private readonly string report;

    /// <summary>True when the user chose to keep running (only offered when continuable).</summary>
    public bool KeepRunning { get; private set; }

    /// <param name="canContinue">The error left the process intact (UI thread):
    /// offer to keep running instead of only closing.</param>
    public CrashForm(string report, string? reportPath, string issueUrl, bool canContinue = false) {
      this.report = report ?? "";
      this.reportPath = reportPath;
      this.issueUrl = issueUrl;
      this.canContinue = canContinue;
      int dpi = DeviceDpi;
      reportFont = Theme.CreateFont(Theme.MonoFamily, 9f, FontStyle.Regular, dpi);

      SuspendLayout();
      Text = "OHM Bench";
      // Sizes below are already in device pixels.
      AutoScaleMode = AutoScaleMode.None;
      BackColor = theme.Background;
      ForeColor = theme.Text;
      MinimizeBox = false;
      MaximizeBox = false;
      ShowIcon = false;
      // The main window may be hidden in the notification area.
      ShowInTaskbar = true;
      StartPosition = FormStartPosition.CenterScreen;
      KeyPreview = true;
      ClientSize = new Size(S(700), S(560));
      MinimumSize = new Size(S(540), S(440));

      LampHeading heading = new LampHeading(theme,
        canContinue ? Tr("Error") : Tr("Stopped"), canContinue ? theme.Warm : theme.Hot,
        canContinue ? Tr("Something went wrong") : Tr("OHM Bench stopped working"));
      TextBlock message = new TextBlock(theme, TextBlock.Role.Lead,
        (canContinue ? Tr("Monitoring and fan control are still running, so you can keep " +
            "working; closing and starting again is the safest choice.") + " " : "") +
          (reportPath != null
          ? Tr("A crash report was saved. It lists the error and facts about the app " +
            "and Windows, and nothing personal. To help fix the problem, report it " +
            "on GitHub and attach the report.")
          : Tr("The crash report could not be saved. To help fix the problem, report " +
            "it on GitHub and paste the text below.")));

      // The report in a ruled well, as in the technical report dialog.
      Panel well = new Panel {
        BackColor = theme.Surface,
        Padding = new Padding(S(14), S(10), S(2), S(2))
      };
      well.Paint += delegate(object? sender, PaintEventArgs e) {
        e.Graphics.DrawRectangle(PaintCache.Pen(theme.Border, 1), 0, 0, well.Width - 1, well.Height - 1);
      };
      TextBox reportBox = new TextBox {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        WordWrap = false,
        ScrollBars = ScrollBars.Both,
        BorderStyle = BorderStyle.None,
        BackColor = theme.Surface,
        ForeColor = theme.Text,
        Font = reportFont,
        TabStop = false,
        Text = (report ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n")
      };
      theme.ApplyScrollbars(reportBox);
      well.Controls.Add(reportBox);

      TextBlock location = new TextBlock(theme, TextBlock.Role.Body,
        reportPath != null ? TrF("Saved as {0}", PrivacyFilter.Current.Scrub(reportPath)) : "") {
        Color = theme.TextTertiary
      };

      closeButton = canContinue
        ? CreateButton(Tr("Keep running"), ButtonKind.Primary, () => { KeepRunning = true; Close(); })
        : CreateButton(Tr("Close"), ButtonKind.Primary, Close);
      ModernButton? closeAppButton = canContinue
        ? CreateButton(Tr("Close the app"), ButtonKind.Secondary, Close) : null;
      ModernButton gitHubButton = CreateButton(Tr("Report on GitHub"), ButtonKind.Secondary,
        ReportOnGitHub);
      ModernButton openButton = CreateButton(Tr("Open report"), ButtonKind.Subtle, OpenReport);
      openButton.Enabled = reportPath != null;
      // Works when the file could not be saved or the browser cannot open.
      copyButton = CreateButton(Tr("Copy report"), ButtonKind.Subtle, CopyReport);

      Controls.Add(heading);
      Controls.Add(message);
      Controls.Add(well);
      Controls.Add(location);
      // Tab follows the buttons from left to right; Keep running (or Close)
      // still has the focus when the window opens.
      Controls.Add(copyButton);
      Controls.Add(openButton);
      Controls.Add(gitHubButton);
      if (closeAppButton != null)
        Controls.Add(closeAppButton);
      Controls.Add(closeButton);

      int footerTop = 0;
      void Arrange() {
        int margin = S(24);
        int width = ClientSize.Width - 2 * margin;
        int y = S(22);
        int h = heading.MeasureHeight(width);
        heading.Bounds = new Rectangle(margin, y, width, h);
        y += h + S(8);
        h = message.MeasureHeight(width);
        message.Bounds = new Rectangle(margin, y, width, h);
        y += h + S(16);

        footerTop = ClientSize.Height - S(64);
        int locationHeight = location.MeasureHeight(width);
        int wellBottom = footerTop - S(14) - locationHeight - S(8);
        well.Bounds = new Rectangle(margin, y, width, Math.Max(S(60), wellBottom - y));
        location.Bounds = new Rectangle(margin, well.Bottom + S(8), width, locationHeight);

        // Primary on the right, the file actions on the left.
        int x = ClientSize.Width - margin;
        foreach (ModernButton? button in new[] { closeButton, closeAppButton, gitHubButton }) {
          if (button == null)
            continue;
          Size size = button.GetPreferredSize(Size.Empty);
          x -= size.Width;
          button.Bounds = new Rectangle(x, footerTop + (S(64) - size.Height) / 2, size.Width, size.Height);
          x -= S(8);
        }
        int left = margin - S(10);
        foreach (ModernButton button in new[] { copyButton, openButton }) {
          Size size = button.GetPreferredSize(Size.Empty);
          button.Bounds = new Rectangle(left, footerTop + (S(64) - size.Height) / 2, size.Width, size.Height);
          left += size.Width + S(4);
        }
        Invalidate();
      }
      Resize += delegate { Arrange(); };
      Paint += delegate(object? sender, PaintEventArgs e) {
        e.Graphics.DrawLine(PaintCache.Pen(theme.Border, 1), 0, footerTop, ClientSize.Width, footerTop);
      };
      Arrange();
      ResumeLayout(true);

      Shown += delegate { closeButton.Focus(); };
    }

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    private ModernButton CreateButton(string text, ButtonKind kind, Action action) {
      ModernButton button = new ModernButton {
        Text = text,
        Kind = kind,
        Theme = theme,
        SurfaceColor = theme.Background
      };
      button.Click += delegate { action(); };
      return button;
    }

    private void CopyReport() {
      if (!DiagnosticsExport.TryCopyToClipboard(report)) {
        MessageBox.Show(this, Tr("The clipboard is busy. Select the text above and copy it."), Text,
          MessageBoxButtons.OK, MessageBoxIcon.Information);
        return;
      }
      // Confirms the copy in place for a moment; the clipboard is unchanged.
      copyButton.Text = Tr("Copied");
      Timer reset = new Timer { Interval = 2000 };
      reset.Tick += delegate {
        reset.Dispose();
        if (!copyButton.IsDisposed)
          copyButton.Text = Tr("Copy report");
      };
      reset.Start();
    }

    private void OpenReport() {
      if (reportPath != null && !ShellLauncher.OpenFile(reportPath))
        ShellLauncher.ShowInExplorer(reportPath);
    }

    private void ReportOnGitHub() {
      // Explorer shows the file, ready to drag into the issue.
      if (reportPath != null)
        ShellLauncher.ShowInExplorer(reportPath);
      if (!ShellLauncher.OpenUrl(issueUrl))
        MessageBox.Show(this, TrF("The browser could not be opened. Report the problem at:\n\n{0}",
          IssueLink.NewIssueUrl), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    protected override void OnHandleCreated(EventArgs e) {
      base.OnHandleCreated(e);
      theme.ApplyWindowChrome(this);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (e.KeyCode == Keys.Escape) {
        e.Handled = true;
        Close();
      }
    }

    protected override void Dispose(bool disposing) {
      base.Dispose(disposing);
      if (disposing)
        reportFont.Dispose();
    }

    /// <summary>A state lamp above the heading.</summary>
    private sealed class LampHeading : Control {

      private readonly Theme theme;
      private readonly string lamp;
      private readonly Color tint;
      private int fontDpi;
      private Font? captionFont, headingFont;

      public LampHeading(Theme theme, string lamp, Color tint, string heading) {
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        this.theme = theme;
        this.lamp = lamp;
        this.tint = tint;
        Text = heading;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
          ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = lamp + ". " + heading;
      }

      private float Scale1 {
        get { return DeviceDpi / 96f; }
      }

      private void EnsureFonts() {
        if (captionFont != null && fontDpi == DeviceDpi)
          return;
        captionFont?.Dispose();
        headingFont?.Dispose();
        fontDpi = DeviceDpi;
        captionFont = Theme.CaptionFont(fontDpi, 7.5f);
        headingFont = Theme.CreateFont(Theme.HeadingFamily, 17f, FontStyle.Regular, fontDpi);
      }

      public int MeasureHeight(int width) {
        EnsureFonts();
        return (int)Math.Ceiling(Lamp.Measure(lamp, captionFont!, Scale1).Height + 10 * Scale1 +
          headingFont!.Height);
      }

      protected override void OnPaint(PaintEventArgs e) {
        EnsureFonts();
        Graphics g = e.Graphics;
        g.Clear(theme.Background);
        SizeF lampSize = Lamp.Measure(lamp, captionFont!, Scale1);
        Lamp.Draw(g, theme, PointF.Empty, lamp, captionFont!, tint, Scale1, theme.Background);
        TextRenderer.DrawText(g, Text, headingFont!,
          new Point(0, (int)(lampSize.Height + 10 * Scale1)), theme.Text,
          TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
          TextFormatFlags.EndEllipsis);
      }

      protected override void Dispose(bool disposing) {
        if (disposing) {
          captionFont?.Dispose();
          headingFont?.Dispose();
        }
        base.Dispose(disposing);
      }
    }
  }
}
