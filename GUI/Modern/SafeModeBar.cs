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
  /// The safe mode banner under the navigation bar, on every page: a lamp,
  /// what is off and why, and two actions (start normally, report a problem).
  /// It cannot be dismissed; it goes away with a normal start.
  /// </summary>
  internal sealed class SafeModeBar : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;

    private Theme theme = Theme.Current;
    private readonly ModernButton primary;
    private readonly ModernButton secondary;
    private string message = "";
    private int fontDpi;
    private Font? captionFont, textFont;

    public SafeModeBar() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      primary = new ModernButton { Kind = ButtonKind.Primary, Text = "Start normally" };
      secondary = new ModernButton { Kind = ButtonKind.Secondary, Text = "Report a problem" };
      primary.Click += delegate { StartNormallyClicked?.Invoke(this, EventArgs.Empty); };
      secondary.Click += delegate { ReportClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(primary);
      Controls.Add(secondary);
      AccessibleRole = AccessibleRole.Alert;
      Visible = false;
    }

    public event EventHandler? StartNormallyClicked;
    public event EventHandler? ReportClicked;

    public string Message {
      get { return message; }
      set {
        message = value ?? "";
        AccessibleName = "Safe mode: " + message;
        Invalidate();
      }
    }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        foreach (ModernButton button in new[] { primary, secondary }) {
          button.Theme = theme;
          button.SurfaceColor = theme.Surface;
        }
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

    protected override void OnCreateControl() {
      base.OnCreateControl();
      UpdateHeight();
    }

    private void UpdateHeight() {
      int height = (int)Math.Round(S(8) + S(60) + S(4));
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
        return new RectangleF(margin, S(8), Math.Max(10, Width - 2 * margin), S(60));
      }
    }

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      UpdateHeight();
      RectangleF strip = Strip;
      float x = strip.Right - S(12);
      foreach (ModernButton button in new[] { secondary, primary }) {
        Size size = button.GetPreferredSize(Size.Empty);
        x -= size.Width;
        button.Bounds = new Rectangle((int)x, (int)(strip.Top + (strip.Height - size.Height) / 2),
          size.Width, size.Height);
        x -= S(8);
      }
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      RectangleF strip = Strip;
      Color tint = theme.Warm;
      using (GraphicsPath path = Theme.RoundedRect(new RectangleF(strip.X + 0.5f, strip.Y + 0.5f,
        strip.Width - 1, strip.Height - 1), S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(Theme.Blend(theme.Surface, tint, theme.IsDark ? 0.10f : 0.07f)), path);
        g.DrawPath(PaintCache.Pen(Theme.Blend(theme.Surface, tint, 0.55f), Math.Max(1f, S(1))), path);
      }
      SizeF lampSize = Lamp.Measure("Safe mode", captionFont!, S(1));
      float x = strip.Left + S(Theme.ModulePadding);
      Lamp.Draw(g, theme, new PointF(x, strip.Top + (strip.Height - lampSize.Height) / 2), "Safe mode",
        captionFont!, tint, S(1), theme.Surface);
      x += lampSize.Width + S(12);
      float right = primary.Left - S(12);
      TextRenderer.DrawText(g, message, textFont!,
        new Rectangle((int)x, (int)(strip.Top + S(4)), (int)Math.Max(10, right - x), (int)(strip.Height - S(8))),
        theme.Text, Flags);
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
