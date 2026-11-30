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
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// A Windows combo box dressed in the Bench style: the frame, the arrow
  /// button and the list follow the theme (dark mode included) like
  /// <see cref="ModernTextField"/>, while typing, the drop-down list,
  /// keyboard and screen readers stay the native ones. The chrome is painted
  /// over the native frame after each paint (and into WM_PRINT, so off-screen
  /// renders match); the text area is left to Windows.
  /// </summary>
  public class BenchComboBox : ComboBox {

    private const int WM_PAINT = 0x000F;
    private const int WM_PRINT = 0x0317;
    private const int WM_PRINTCLIENT = 0x0318;

    private Theme theme;
    private bool hover;

    public BenchComboBox(Theme theme) {
      this.theme = theme;
      FlatStyle = FlatStyle.Flat;
      DrawMode = DrawMode.OwnerDrawFixed;
      IntegralHeight = false;
      ApplyColors();
    }

    /// <summary>The theme to draw with; set again when the theme changes.</summary>
    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        ApplyColors();
        ApplyListTheme();
        Invalidate();
      }
    }

    private void ApplyColors() {
      BackColor = theme.SurfaceSunken;
      ForeColor = theme.Text;
    }

    private int Px(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    protected override void OnHandleCreated(EventArgs e) {
      // The selected-item part of an owner-drawn list combo is as tall as an
      // item. An editable combo keeps its own height: changing it selects its text.
      if (DropDownStyle == ComboBoxStyle.DropDownList)
        ItemHeight = Math.Max(ItemHeight, Font.Height + Px(4));
      base.OnHandleCreated(e);
    }

    protected override void OnDropDown(EventArgs e) {
      base.OnDropDown(e);
      ApplyListTheme();
    }

    /// <summary>Dark or light scrollbars on the drop-down list.</summary>
    private void ApplyListTheme() {
      if (!IsHandleCreated)
        return;
      try {
        COMBOBOXINFO info = new COMBOBOXINFO { cbSize = Marshal.SizeOf<COMBOBOXINFO>() };
        if (GetComboBoxInfo(Handle, ref info) && info.hwndList != IntPtr.Zero)
          SetWindowTheme(info.hwndList, theme.IsDark ? "DarkMode_Explorer" : "Explorer", null);
      } catch (Exception) {
        // uxtheme missing: keep the default list.
      }
    }

    protected override void OnDrawItem(DrawItemEventArgs e) {
      Graphics g = e.Graphics;
      bool editPortion = (e.State & DrawItemState.ComboBoxEdit) != 0;
      bool selected = (e.State & DrawItemState.Selected) != 0 && !editPortion;
      g.FillRectangle(PaintCache.Brush(selected ? theme.Selection : theme.SurfaceSunken), e.Bounds);
      if (e.Index < 0 || e.Index >= Items.Count)
        return;
      string text = GetItemText(Items[e.Index]) ?? "";
      Rectangle bounds = new Rectangle(e.Bounds.X + Px(editPortion ? 4 : 6), e.Bounds.Y,
        Math.Max(0, e.Bounds.Width - Px(editPortion ? 4 : 10)), e.Bounds.Height);
      TextRenderer.DrawText(g, text, e.Font ?? Font, bounds, Enabled ? theme.Text : theme.TextTertiary,
        TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
        TextFormatFlags.SingleLine);
    }

    protected override void OnMouseEnter(EventArgs e) {
      base.OnMouseEnter(e);
      hover = true;
      Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      hover = false;
      Invalidate();
    }

    protected override void OnGotFocus(EventArgs e) {
      base.OnGotFocus(e);
      Invalidate();
    }

    protected override void OnLostFocus(EventArgs e) {
      base.OnLostFocus(e);
      Invalidate();
    }

    protected override void WndProc(ref Message m) {
      base.WndProc(ref m);
      if (m.Msg == WM_PAINT) {
        using Graphics g = Graphics.FromHwnd(Handle);
        PaintChrome(g);
      } else if ((m.Msg == WM_PRINT || m.Msg == WM_PRINTCLIENT) && m.WParam != IntPtr.Zero) {
        using Graphics g = Graphics.FromHdc(m.WParam);
        PaintChrome(g);
      }
    }

    /// <summary>The colour around the rounded corners: whatever the combo sits on.</summary>
    private Color Behind {
      get {
        Control? parent = Parent;
        while (parent != null && parent.BackColor.A < 255)
          parent = parent.Parent;
        return parent?.BackColor ?? theme.Background;
      }
    }

    private void PaintChrome(Graphics g) {
      Rectangle client = ClientRectangle;
      if (client.Width < 8 || client.Height < 8)
        return;
      Rectangle button = ButtonBounds(client);
      // The inner rectangle Windows paints the text in; everything outside it is ours.
      Rectangle item = ItemBounds(client, button);

      using (Region ring = new Region(client)) {
        ring.Exclude(item);
        g.SetClip(ring, CombineMode.Replace);
        g.Clear(Behind);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        RectangleF bounds = new RectangleF(0.5f, 0.5f, client.Width - 1f, client.Height - 1f);
        bool focused = Focused || ContainsFocus || DroppedDown;
        Color border = !Enabled ? theme.Border
          : focused ? theme.Accent
          : hover ? Theme.Blend(theme.BorderStrong, theme.Text, 0.3f) : theme.BorderStrong;
        using (GraphicsPath path = Theme.RoundedRect(bounds, Px(Theme.RadiusControl))) {
          g.FillPath(PaintCache.Brush(theme.SurfaceSunken), path);
          g.DrawPath(PaintCache.Pen(border, Math.Max(1f, Px(1))), path);
        }

        // The chevron, like the Bench pickers.
        float chevron = Px(8);
        float cx = button.Left + button.Width / 2f, cy = client.Height / 2f;
        using (Pen pen = new Pen(Enabled ? theme.TextSecondary : theme.TextTertiary, Math.Max(1f, Px(1) * 1.5f))) {
          pen.StartCap = pen.EndCap = LineCap.Round;
          g.DrawLines(pen, new[] {
            new PointF(cx - chevron / 2, cy - chevron / 4),
            new PointF(cx, cy + chevron / 4),
            new PointF(cx + chevron / 2, cy - chevron / 4)
          });
        }
        g.ResetClip();
      }
    }

    private Rectangle ButtonBounds(Rectangle client) {
      if (IsHandleCreated) {
        COMBOBOXINFO info = new COMBOBOXINFO { cbSize = Marshal.SizeOf<COMBOBOXINFO>() };
        try {
          if (GetComboBoxInfo(Handle, ref info) && info.rcButton.Right > info.rcButton.Left) {
            int left = Math.Min(info.rcButton.Left, client.Right - Px(20));
            return new Rectangle(left, client.Top, client.Right - left, client.Height);
          }
        } catch (Exception) {
          // user32 refusing: fall through to the estimate.
        }
      }
      int width = Math.Max(SystemInformation.VerticalScrollBarWidth, Px(20));
      return new Rectangle(client.Right - width, client.Top, width, client.Height);
    }

    private Rectangle ItemBounds(Rectangle client, Rectangle button) {
      int inset = Math.Max(2, Px(2));
      if (IsHandleCreated) {
        COMBOBOXINFO info = new COMBOBOXINFO { cbSize = Marshal.SizeOf<COMBOBOXINFO>() };
        try {
          if (GetComboBoxInfo(Handle, ref info) && info.rcItem.Right > info.rcItem.Left) {
            Rectangle r = Rectangle.FromLTRB(info.rcItem.Left, info.rcItem.Top, info.rcItem.Right, info.rcItem.Bottom);
            r.Intersect(Rectangle.FromLTRB(client.Left + inset, client.Top + inset, button.Left, client.Bottom - inset));
            return r;
          }
        } catch (Exception) {
          // Fall through.
        }
      }
      return Rectangle.FromLTRB(client.Left + inset, client.Top + inset, button.Left, client.Bottom - inset);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT {
      public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct COMBOBOXINFO {
      public int cbSize;
      public RECT rcItem;
      public RECT rcButton;
      public int stateButton;
      public IntPtr hwndCombo;
      public IntPtr hwndItem;
      public IntPtr hwndList;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetComboBoxInfo(IntPtr hwnd, ref COMBOBOXINFO info);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? appName, string? idList);
  }
}
