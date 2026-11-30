/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Panels {

  /// <summary>
  /// The panel on its screen: borderless and covering the whole monitor.
  /// It never takes the focus (a touch or click on the panel does not pull
  /// a full-screen game out of focus and minimise it), is not in the taskbar
  /// or Alt+Tab, cannot be minimised, moved or resized by Windows, Show
  /// desktop or a game, and stays above other windows on that monitor.
  /// In window mode (to try a panel without a second screen) it is an
  /// ordinary sizable window instead.
  /// </summary>
  internal sealed class SensorPanelWindow : Form {

    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_NOACTIVATE = 3;
    private const int WM_SYSCOMMAND = 0x0112;
    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private const int SC_MASK = 0xFFF0;
    private const int SC_SIZE = 0xF000, SC_MOVE = 0xF010, SC_MINIMIZE = 0xF020, SC_MAXIMIZE = 0xF030;
    private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_HIDEWINDOW = 0x0080;

    private readonly bool windowed;
    private readonly Action<Rectangle> invalidate;
    private PanelSurface? surface;
    private Rectangle target;
    private bool closingAllowed;

    public SensorPanelWindow(bool windowed, Rectangle bounds, bool topMost) {
      this.windowed = windowed;
      invalidate = InvalidateArea;
      Text = Tr("Sensor panel");
      ShowIcon = false;
      StartPosition = FormStartPosition.Manual;
      AutoScaleMode = AutoScaleMode.None;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
      SetStyle(ControlStyles.OptimizedDoubleBuffer, false);
      if (windowed) {
        FormBorderStyle = FormBorderStyle.Sizable;
        ShowInTaskbar = true;
        MinimizeBox = true;
        MaximizeBox = true;
        Bounds = bounds;
      } else {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        TopMost = topMost;
        target = bounds;
        Bounds = bounds;
      }
    }

    public bool Windowed {
      get { return windowed; }
    }

    /// <summary>The picture shown; the window owns neither it nor its renderer.</summary>
    public PanelSurface? Surface {
      get { return surface; }
      set {
        surface = value;
        surface?.SetSize(ClientSize);
        Invalidate();
      }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT {
      public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PAINTSTRUCT {
      public IntPtr hdc;
      public int fErase;
      public RECT rcPaint;
      public int fRestore, fIncUpdate;
      public long reserved0, reserved1, reserved2, reserved3;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr window, out PAINTSTRUCT paint);
    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr window, ref PAINTSTRUCT paint);

    private const int WM_PAINT = 0x000F;
    private const int WM_ERASEBKGND = 0x0014;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InvalidateRect(IntPtr window, ref RECT area, [MarshalAs(UnmanagedType.Bool)] bool erase);

    /// <summary>
    /// Marks an area for repainting straight through Windows: Control.Invalidate
    /// allocates event arguments on every call, once per changed element per tick.
    /// </summary>
    private void InvalidateArea(Rectangle area) {
      if (!IsHandleCreated)
        return;
      RECT rc = new RECT { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
      InvalidateRect(Handle, ref rc, false);
    }

    /// <summary>Moves a full-screen panel to another monitor rectangle.</summary>
    public void Place(Rectangle bounds) {
      if (windowed)
        return;
      target = bounds;
      Bounds = bounds;
    }

    /// <summary>Redraws the elements that changed and repaints just their areas.</summary>
    public void Tick() {
      surface?.Tick(invalidate);
    }

    protected override bool ShowWithoutActivation {
      get { return !windowed; }
    }

    protected override CreateParams CreateParams {
      get {
        CreateParams cp = base.CreateParams;
        if (!windowed) {
          cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
          if (TopMost)
            cp.ExStyle |= WS_EX_TOPMOST;
        }
        return cp;
      }
    }

    protected override void OnResize(EventArgs e) {
      base.OnResize(e);
      if (surface != null && ClientSize.Width > 0 && ClientSize.Height > 0) {
        surface.SetSize(ClientSize);
        Invalidate();
      }
    }

    protected override void OnPaintBackground(PaintEventArgs e) {
      // The frame covers every pixel.
    }

    protected override void OnPaint(PaintEventArgs e) {
      if (surface == null) {
        e.Graphics.Clear(Color.Black);
        return;
      }
      surface.Paint(e.Graphics, e.ClipRectangle);
    }

    /// <summary>Closes the window for real (the panel turned off, the app exiting).</summary>
    public void CloseForGood() {
      closingAllowed = true;
      Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
      // Alt+F4 cannot reach a window that never takes the focus; a full-screen
      // panel closes only from OHM Bench. A windowed one closes like any window.
      if (!windowed && !closingAllowed && e.CloseReason == CloseReason.UserClosing)
        e.Cancel = true;
      base.OnFormClosing(e);
    }

    protected override void WndProc(ref Message m) {
      // Painted straight from the frame's memory DC: one BitBlt of the changed
      // area, without the graphics objects and event arguments of OnPaint.
      if (m.Msg == WM_ERASEBKGND && surface != null) {
        m.Result = (IntPtr)1;
        return;
      }
      if (m.Msg == WM_PAINT && surface != null && surface.HasDib) {
        IntPtr dc = BeginPaint(m.HWnd, out PAINTSTRUCT ps);
        if (dc != IntPtr.Zero)
          surface.Blit(dc, Rectangle.FromLTRB(ps.rcPaint.Left, ps.rcPaint.Top, ps.rcPaint.Right, ps.rcPaint.Bottom));
        EndPaint(m.HWnd, ref ps);
        m.Result = IntPtr.Zero;
        return;
      }
      if (!windowed) {
        switch (m.Msg) {
          case WM_MOUSEACTIVATE:
            m.Result = (IntPtr)MA_NOACTIVATE;
            return;
          case WM_SYSCOMMAND: {
            int command = (int)(m.WParam.ToInt64() & SC_MASK);
            if (command == SC_MINIMIZE || command == SC_MAXIMIZE || command == SC_MOVE || command == SC_SIZE)
              return;
            break;
          }
          case WM_WINDOWPOSCHANGING:
            KeepInPlace(m.LParam);
            break;
        }
      }
      base.WndProc(ref m);
    }

    // WINDOWPOS: hwnd, hwndInsertAfter, x, y, cx, cy, flags.
    private void KeepInPlace(IntPtr windowPos) {
      if (windowPos == IntPtr.Zero || target.Width <= 0)
        return;
      int offset = 2 * IntPtr.Size;
      uint flags = (uint)Marshal.ReadInt32(windowPos, offset + 16);
      if ((flags & SWP_HIDEWINDOW) != 0)
        return;
      if ((flags & SWP_NOMOVE) == 0) {
        Marshal.WriteInt32(windowPos, offset, target.X);
        Marshal.WriteInt32(windowPos, offset + 4, target.Y);
      }
      if ((flags & SWP_NOSIZE) == 0) {
        Marshal.WriteInt32(windowPos, offset + 8, target.Width);
        Marshal.WriteInt32(windowPos, offset + 12, target.Height);
      }
    }
  }
}
