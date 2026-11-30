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
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// A small themed window: a page header, content and buttons along the
  /// bottom, so dialogs match the rest of the interface rather than stock
  /// WinForms. Escape closes it.
  /// </summary>
  internal class ModernDialog : Form {

    private readonly Panel footer;
    private readonly List<ModernButton> buttons = new List<ModernButton>();
    private Font dialogFont;

    public ModernDialog(Theme theme, string title, string subtitle) {
      UiTheme = theme;
      Text = title;
      AutoScaleMode = AutoScaleMode.None;
      // In pixels for this window's DPI, and remade when it moves to a
      // monitor with another scale (OnDpiChanged).
      dialogFont = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, DeviceDpi);
      Font = dialogFont;
      FormBorderStyle = FormBorderStyle.Sizable;
      MinimizeBox = false;
      MaximizeBox = false;
      ShowIcon = false;
      ShowInTaskbar = false;
      StartPosition = FormStartPosition.CenterParent;
      BackColor = theme.Background;
      ForeColor = theme.Text;

      Header = new PageHeader {
        Dock = DockStyle.Top,
        Theme = theme,
        Title = title,
        Subtitle = subtitle
      };
      footer = new Panel {
        Dock = DockStyle.Bottom,
        BackColor = theme.Background,
        Height = Px(64)
      };
      footer.Resize += delegate { LayoutFooter(); };
      // A hairline separates the actions from the content, like the edge of
      // an instrument's control strip.
      footer.Paint += delegate(object? sender, PaintEventArgs e) {
        e.Graphics.DrawLine(PaintCache.Pen(theme.Border, 1), 0, 0, footer.Width, 0);
      };
      theme.Attach(this);

      // Docking resolves from the last-added control, so the header claims
      // the top first; content set later docks last into what remains.
      // Tab reads like the page: the content first, then the footer.
      footer.TabIndex = 2;
      Header.TabIndex = 0;
      Controls.Add(footer);
      Controls.Add(Header);
    }

    protected Theme UiTheme { get; }

    protected PageHeader Header { get; }

    protected bool HasButtons {
      get { return buttons.Count > 0; }
    }

    protected int Px(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    protected void SetContent(Control content) {
      content.Dock = DockStyle.Fill;
      content.TabIndex = 1;
      Controls.Add(content);
      Controls.SetChildIndex(content, 0);
    }

    /// <summary>Adds a footer button; the first one added sits rightmost.</summary>
    protected ModernButton AddButton(string text, ButtonKind kind, Action click) {
      ModernButton button = new ModernButton {
        Text = Tr(text),
        Kind = kind,
        Theme = UiTheme,
        SurfaceColor = UiTheme.Background
      };
      button.Click += delegate { click(); };
      buttons.Add(button);
      footer.Controls.Add(button);
      LayoutFooter();
      return button;
    }

    private readonly HashSet<ModernButton> hiddenButtons = new HashSet<ModernButton>();

    /// <summary>Shows or hides a footer button; a hidden one takes no room.</summary>
    protected void SetButtonVisible(ModernButton button, bool visible) {
      button.Visible = visible;
      if (visible)
        hiddenButtons.Remove(button);
      else
        hiddenButtons.Add(button);
      LayoutFooter();
    }

    private void LayoutFooter() {
      int x = footer.ClientSize.Width - Px(24);
      foreach (ModernButton button in buttons) {
        if (hiddenButtons.Contains(button))
          continue;
        Size size = button.GetPreferredSize(Size.Empty);
        size.Width = Math.Max(size.Width, Px(96));
        x -= size.Width;
        button.Bounds = new Rectangle(x, (footer.ClientSize.Height - size.Height) / 2,
          size.Width, size.Height);
        x -= Px(10);
      }
      // Buttons are added from the right; Tab goes from left to right.
      for (int i = 0; i < buttons.Count; i++)
        buttons[i].TabIndex = buttons.Count - 1 - i;
    }

    protected override void OnLoad(EventArgs e) {
      base.OnLoad(e);
      // With the footer last in the tab order, the window would open with the
      // focus on the first field; the primary button keeps it, so Enter still
      // confirms. A dialog that set the focus itself keeps its choice.
      if (ActiveControl == null && buttons.Count > 0)
        ActiveControl = buttons[0];
      FitToScreen(this);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e) {
      base.OnDpiChanged(e);
      // The previous font is left to the collector: child controls may
      // still hold it until they have taken the new one.
      dialogFont = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, DeviceDpi);
      Font = dialogFont;
      footer.Height = Px(64);
      LayoutFooter();
    }

    /// <summary>
    /// Keeps a dialog inside the working area of its screen. Sizes are given
    /// in logical pixels, and at 150 % a 1080p screen has only 720 of them,
    /// so a tall dialog would otherwise reach under the taskbar. The content
    /// of every dialog scrolls, so a shorter window loses nothing.
    /// </summary>
    internal static void FitToScreen(Form form) {
      try {
        Control anchor = (Control?)form.Owner ?? form;
        Rectangle area = Screen.FromControl(anchor).WorkingArea;
        int margin = (int)Math.Round(16 * form.DeviceDpi / 96f);
        Size limit = new Size(area.Width - 2 * margin, area.Height - 2 * margin);
        if (form.MinimumSize.Width > limit.Width || form.MinimumSize.Height > limit.Height)
          form.MinimumSize = new Size(Math.Min(form.MinimumSize.Width, limit.Width),
            Math.Min(form.MinimumSize.Height, limit.Height));
        Size size = form.Size;
        Size fitted = new Size(Math.Min(size.Width, limit.Width), Math.Min(size.Height, limit.Height));
        if (fitted != size)
          form.Size = fitted;
        Rectangle bounds = form.Bounds;
        if (form.StartPosition == FormStartPosition.CenterParent && form.Owner != null) {
          Rectangle owner = form.Owner.Bounds;
          bounds.Location = new Point(owner.Left + (owner.Width - bounds.Width) / 2,
            owner.Top + (owner.Height - bounds.Height) / 2);
        }
        bounds.X = Math.Max(area.Left + margin, Math.Min(bounds.X, area.Right - margin - bounds.Width));
        bounds.Y = Math.Max(area.Top + margin, Math.Min(bounds.Y, area.Bottom - margin - bounds.Height));
        if (form.StartPosition != FormStartPosition.Manual && bounds.Location != form.Location)
          form.Location = bounds.Location;
      } catch (Exception) {
        // Placement is cosmetic.
      }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
      if (keyData == Keys.Escape) {
        Close();
        return true;
      }
      return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        dialogFont.Dispose();
      base.Dispose(disposing);
    }
  }
}
