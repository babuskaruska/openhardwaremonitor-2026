/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The strip above the modules while the overview layout is edited: what
  /// can be done, the profile menu, Reset and Done. Shaped like the notice
  /// bar, so it reads as a temporary state of the page.
  /// </summary>
  internal sealed class OverviewEditBar : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;

    private Theme theme = Theme.Current;
    private readonly ModernButton done, reset, profile, restart;
    private string text = "";
    private int fontDpi;
    private Font? captionFont, textFont;

    public OverviewEditBar() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      done = new ModernButton { Kind = ButtonKind.Primary, Text = Tr("Done") };
      reset = new ModernButton { Kind = ButtonKind.Subtle, Text = Tr("Reset") };
      profile = new ModernButton { Kind = ButtonKind.Secondary, Text = Tr("Profile ▾") };
      restart = new ModernButton { Kind = ButtonKind.Secondary, Text = Tr("Restart to apply theme"), Visible = false };
      done.Click += delegate { DoneClicked?.Invoke(this, EventArgs.Empty); };
      reset.Click += delegate { ResetClicked?.Invoke(this, EventArgs.Empty); };
      profile.Click += delegate {
        ProfileClicked?.Invoke(this, profile.PointToScreen(new Point(0, profile.Height)));
      };
      restart.Click += delegate { RestartClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(done);
      Controls.Add(reset);
      Controls.Add(profile);
      Controls.Add(restart);
      AccessibleRole = AccessibleRole.ToolBar;
      AccessibleName = Tr("Edit layout");
      Visible = false;
    }

    public event EventHandler? DoneClicked;
    public event EventHandler? ResetClicked;
    /// <summary>Raised with the screen point under the Profile button.</summary>
    public event EventHandler<Point>? ProfileClicked;
    public event EventHandler? RestartClicked;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        foreach (ModernButton button in new[] { done, reset, profile, restart }) {
          button.Theme = theme;
          button.SurfaceColor = theme.Surface;
        }
        Invalidate();
      }
    }

    /// <summary>The sentence on the strip, such as which window width is edited.</summary>
    public string Message {
      get { return text; }
      set {
        if (text == value)
          return;
        text = value;
        Invalidate();
      }
    }

    public string ProfileText {
      get { return profile.Text; }
      set {
        if (profile.Text == value)
          return;
        profile.Text = value;
        PerformLayout();
      }
    }

    /// <summary>Shows the restart button while a chosen theme waits for the next start.</summary>
    public bool RestartPending {
      get { return restart.Visible; }
      set {
        if (restart.Visible == value)
          return;
        restart.Visible = value;
        PerformLayout();
        Invalidate();
      }
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFonts() {
      if (captionFont != null && fontDpi == DeviceDpi)
        return;
      captionFont?.Dispose();
      textFont?.Dispose();
      fontDpi = DeviceDpi;
      captionFont = Theme.CaptionFont(fontDpi, 7.5f);
      textFont = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, fontDpi);
    }

    public void UpdateHeight() {
      int height = (int)Math.Round(S(4) + S(52) + S(12));
      if (Height != height)
        Height = height;
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      UpdateHeight();
      PerformLayout();
      Invalidate();
    }

    private RectangleF Strip {
      get {
        float margin = S(Theme.PageMargin);
        return new RectangleF(margin, S(4), Width - 2 * margin, S(52));
      }
    }

    /// <summary>Left edge of the buttons, so the sentence stops before them.</summary>
    private float buttonsLeft;

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      RectangleF strip = Strip;
      float x = strip.Right - S(10);
      foreach (ModernButton button in new[] { done, reset, profile, restart }) {
        if (!button.Visible)
          continue;
        Size size = button.GetPreferredSize(Size.Empty);
        x -= size.Width;
        button.Bounds = new Rectangle((int)x, (int)(strip.Top + (strip.Height - size.Height) / 2),
          size.Width, size.Height);
        x -= S(6);
      }
      buttonsLeft = x;
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      RectangleF strip = Strip;
      using (GraphicsPath path = Theme.RoundedRect(new RectangleF(strip.X + 0.5f, strip.Y + 0.5f,
        strip.Width - 1, strip.Height - 1), S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(theme.Surface), path);
        g.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, S(1))), path);
      }
      SizeF lampSize = Lamp.Measure(Tr("Edit layout"), captionFont!, S(1));
      float x = strip.Left + S(Theme.ModulePadding);
      Lamp.Draw(g, theme, new PointF(x, strip.Top + (strip.Height - lampSize.Height) / 2), Tr("Edit layout"),
        captionFont!, theme.Signal, S(1), theme.Surface);
      x += lampSize.Width + S(12);
      float right = buttonsLeft - S(6);
      TextRenderer.DrawText(g, text, textFont!,
        new Rectangle((int)x, (int)strip.Top, (int)Math.Max(10, right - x), (int)strip.Height),
        theme.Text, Flags | TextFormatFlags.VerticalCenter);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        captionFont?.Dispose();
        textFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }
}
