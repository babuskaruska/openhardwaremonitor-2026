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
using System.Linq;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The highlights of the installed version as a short sheet. Opened from
  /// the banner on the overview, the "updated" notification or the ⋯ menu,
  /// never by itself.
  /// </summary>
  internal sealed class WhatsNewDialog : ModernDialog {

    public WhatsNewDialog(Theme theme, string version, IReadOnlyList<ReleaseHighlight> highlights,
      Action openReleaseNotes)
      : base(theme, TrF("What is new in {0}", version),
        highlights.Count > 0
          ? TrF("Version {0} is installed. The highlights, in short:", version)
          : TrF("Version {0} is installed. It brings fixes and smaller improvements.", version)) {
      Panel body = new Panel { BackColor = theme.Background, AutoScroll = true };
      FactList list = new FactList(theme, highlights.Select(h =>
        new FactList.Item(Tr(h.Title), Tr(h.Text))));
      TextBlock more = new TextBlock(theme, TextBlock.Role.Body,
        Tr("The release notes on GitHub list every change."));
      if (highlights.Count > 0)
        body.Controls.Add(list);
      body.Controls.Add(more);
      body.Resize += delegate {
        int margin = Px(24);
        int width = body.ClientSize.Width - 2 * margin;
        int y = Px(4) + body.AutoScrollPosition.Y;
        if (highlights.Count > 0) {
          int h = list.MeasureHeight(width);
          list.Bounds = new Rectangle(margin, y, width, h);
          y += h + Px(16);
        }
        more.Bounds = new Rectangle(margin, y, width, more.MeasureHeight(width));
        body.AutoScrollMinSize = new Size(0, y - body.AutoScrollPosition.Y +
          more.Height + Px(12));
      };
      SetContent(body);
      AddButton("Close", ButtonKind.Primary, Close);
      AddButton("Release notes", ButtonKind.Secondary, openReleaseNotes);
      ClientSize = new Size(Px(620), Px(highlights.Count > 0
        ? Math.Min(240 + 76 * highlights.Count, 860) : 250));
      MinimumSize = new Size(Px(460), Px(250));
    }
  }

  /// <summary>
  /// A one-line notice above the overview modules, for news that should be
  /// offered rather than pushed (an installed update): a lamp, a sentence,
  /// one action and a way to dismiss it.
  /// </summary>
  internal sealed class NoticeBar : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;

    private Theme theme = Theme.Current;
    private readonly ModernButton action;
    private readonly ModernButton dismiss;
    private string lamp = "", text = "";
    private int fontDpi;
    private Font? captionFont, textFont;

    public NoticeBar() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      action = new ModernButton { Kind = ButtonKind.Secondary };
      dismiss = new ModernButton { Kind = ButtonKind.Subtle, Text = Tr("Dismiss") };
      action.Click += delegate { ActionClicked?.Invoke(this, EventArgs.Empty); };
      dismiss.Click += delegate { DismissClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(action);
      Controls.Add(dismiss);
      AccessibleRole = AccessibleRole.Alert;
      Visible = false;
    }

    public event EventHandler? ActionClicked;
    public event EventHandler? DismissClicked;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        foreach (ModernButton button in new[] { action, dismiss }) {
          button.Theme = theme;
          button.SurfaceColor = theme.Surface;
        }
        Invalidate();
      }
    }

    public void Show(string lampText, string message, string actionText) {
      lamp = lampText;
      text = message;
      action.Text = actionText;
      AccessibleName = lampText + ": " + message;
      Visible = true;
      UpdateHeight();
      PerformLayout();
      Invalidate();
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

    private void UpdateHeight() {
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

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      RectangleF strip = Strip;
      float x = strip.Right - S(10);
      foreach (ModernButton button in new[] { dismiss, action }) {
        Size size = button.GetPreferredSize(Size.Empty);
        x -= size.Width;
        button.Bounds = new Rectangle((int)x, (int)(strip.Top + (strip.Height - size.Height) / 2),
          size.Width, size.Height);
        x -= S(6);
      }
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
        g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), path);
      }
      SizeF lampSize = Lamp.Measure(lamp, captionFont!, S(1));
      float x = strip.Left + S(Theme.ModulePadding);
      Lamp.Draw(g, theme, new PointF(x, strip.Top + (strip.Height - lampSize.Height) / 2), lamp,
        captionFont!, theme.Signal, S(1), theme.Surface);
      x += lampSize.Width + S(12);
      float right = action.Left - S(12);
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
