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

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// A themed dialog with a few labelled text fields, for a profile name or
  /// the OpenRGB address.
  /// </summary>
  internal sealed class LightingInputDialog : ModernDialog {

    private readonly List<TextBox> boxes = new List<TextBox>();
    private readonly Func<string[], string?>? validate;
    private readonly Label error;

    /// <param name="validate">Returns an error message, or null when the values are fine.</param>
    public LightingInputDialog(Theme theme, string title, string subtitle,
      (string Label, string Value)[] fields, string okText, Func<string[], string?>? validate = null)
      : base(theme, title, subtitle) {
      this.validate = validate;
      ClientSize = new Size(Px(460), Px(200 + 70 * fields.Length));
      MinimumSize = Size;

      // Sized like the dialog before the fields are added: a field anchored to
      // the right keeps its distance from the panel's edge as it is at that
      // moment, and at the panel's default 200 pixels the fields ran past the
      // dialog's right edge. It scrolls when a long subtitle leaves too little room.
      Panel content = new Panel {
        BackColor = theme.Background,
        Padding = new Padding(Px(24), Px(4), Px(24), 0),
        Size = new Size(Px(460), Px(30 + 70 * fields.Length)),
        AutoScroll = true
      };
      int y = Px(4);
      foreach ((string label, string value) in fields) {
        Label caption = new Label {
          Text = label,
          AutoSize = true,
          ForeColor = theme.TextSecondary,
          BackColor = theme.Background,
          Location = new Point(Px(24), y)
        };
        content.Controls.Add(caption);
        y += Px(24);
        RoundedField field = new RoundedField(theme) {
          Location = new Point(Px(24), y),
          Size = new Size(Px(410), Px(36)),
          Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top
        };
        field.Box.Text = value;
        boxes.Add(field.Box);
        content.Controls.Add(field);
        y += Px(46);
      }
      error = new Label {
        AutoSize = true,
        ForeColor = theme.Hot,
        BackColor = theme.Background,
        Location = new Point(Px(24), y)
      };
      content.Controls.Add(error);
      SetContent(content);

      AddButton(okText, ButtonKind.Primary, Accept);
      AddButton(Tr("Cancel"), ButtonKind.Secondary, () => {
        DialogResult = DialogResult.Cancel;
        Close();
      });
    }

    /// <summary>Hides what is typed in a field, for passwords.</summary>
    public void MaskField(int index) {
      boxes[index].UseSystemPasswordChar = true;
    }

    /// <summary>A field exactly as typed, without trimming (passwords).</summary>
    public string RawValue(int index) {
      return boxes[index].Text;
    }

    public string[] Values {
      get {
        string[] values = new string[boxes.Count];
        for (int i = 0; i < boxes.Count; i++)
          values[i] = boxes[i].Text.Trim();
        return values;
      }
    }

    private void Accept() {
      string? message = validate?.Invoke(Values);
      if (message != null) {
        error.Text = message;
        return;
      }
      DialogResult = DialogResult.OK;
      Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
      if (keyData == Keys.Enter) {
        Accept();
        return true;
      }
      return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnShown(EventArgs e) {
      base.OnShown(e);
      if (boxes.Count > 0) {
        boxes[0].Focus();
        boxes[0].SelectAll();
      }
    }

    /// <summary>A borderless text box on a rounded, themed field.</summary>
    private sealed class RoundedField : Control {

      private readonly Theme theme;

      public RoundedField(Theme theme) {
        this.theme = theme;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
          ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Box = new TextBox {
          BorderStyle = BorderStyle.None,
          BackColor = theme.Surface,
          ForeColor = theme.Text
        };
        Box.GotFocus += delegate { Invalidate(); };
        Box.LostFocus += delegate { Invalidate(); };
        Controls.Add(Box);
      }

      public TextBox Box { get; }

      protected override void OnLayout(LayoutEventArgs levent) {
        base.OnLayout(levent);
        int inset = (int)Math.Round(10 * DeviceDpi / 96f);
        Box.Bounds = new Rectangle(inset, (Height - Box.PreferredHeight) / 2, Width - 2 * inset, Box.PreferredHeight);
      }

      protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;
        g.Clear(theme.Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        RectangleF bounds = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (GraphicsPath path = Theme.RoundedRect(bounds, Theme.RadiusControl * DeviceDpi / 96f))
        using (SolidBrush brush = new SolidBrush(theme.Surface))
        using (Pen pen = new Pen(Box.Focused ? theme.Accent : theme.Border, Box.Focused ? 1.5f : 1f)) {
          g.FillPath(brush, path);
          g.DrawPath(pen, path);
        }
      }

      protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        Box.Focus();
      }
    }
  }
}
