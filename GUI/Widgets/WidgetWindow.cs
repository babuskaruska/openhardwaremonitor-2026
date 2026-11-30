/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Widgets {

  /// <summary>
  /// A borderless per-pixel-alpha window for one widget. It never takes the
  /// focus, sits either under every normal window (pinned to the desktop) or
  /// above them, can let the mouse fall through (click-through), and is
  /// dragged by any point of the card. Contents are drawn with GDI+ straight
  /// into a DIB section and handed to UpdateLayeredWindow, so there is no
  /// WM_PAINT and no extra copy.
  /// </summary>
  internal sealed class WidgetWindow : NativeWindow, IDisposable {

    private Point location;
    private Size size = new Size(1, 1);
    private bool visible;
    private bool topMost;
    private bool raised;
    private bool clickThrough;
    private byte alpha = 255;
    private bool moving;
    private int dpi = 96;

    private IntPtr memoryDC;
    private IntPtr dib;
    private IntPtr oldBitmap;
    private Bitmap? surface;
    private Graphics? graphics;
    private Size bufferSize;

    public WidgetWindow(Point location, bool topMost, bool clickThrough) {
      this.location = location;
      this.topMost = topMost;
      this.clickThrough = clickThrough;
      CreateParams cp = new CreateParams {
        Caption = Tr("OHM Bench widget"),
        X = location.X,
        Y = location.Y,
        Width = 1,
        Height = 1,
        Style = unchecked((int)WS_POPUP),
        ExStyle = ExStyle(),
        ClassStyle = CS_DBLCLKS
      };
      CreateHandle(cp);
      try {
        // Not faded to a glass sheet when the taskbar's Peek shows the desktop.
        int value = 1;
        NativeMethods.DwmSetWindowAttribute(Handle, DWMWA_EXCLUDED_FROM_PEEK, ref value, sizeof(int));
      } catch (DllNotFoundException) {
      } catch (EntryPointNotFoundException) {
      }
      dpi = QueryDpi();
      ApplyZOrder();
    }

    private int ExStyle() {
      int style = WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
      if (clickThrough)
        style |= WS_EX_TRANSPARENT;
      if (topMost)
        style |= WS_EX_TOPMOST;
      return style;
    }

    /// <summary>The DPI of the monitor the window is on.</summary>
    public int Dpi {
      get { return dpi; }
    }

    public Point Location {
      get { return location; }
    }

    public Size Size {
      get { return size; }
    }

    public Rectangle Bounds {
      get { return new Rectangle(location, size); }
    }

    public bool IsMoving {
      get { return moving; }
    }

    /// <summary>The user finished dragging the widget.</summary>
    public event EventHandler? Moved;

    /// <summary>The window reached a monitor with another scale; lay out and draw again.</summary>
    public event EventHandler? DpiChanged;

    public event EventHandler<Point>? MenuRequested;

    public event EventHandler? DoubleClicked;

    /// <summary>While dragging: the proposed bounds in, the snapped top-left corner out.</summary>
    public Func<Rectangle, Point>? Snap { get; set; }

    /// <summary>The window cannot be dragged (it still shows its menu).</summary>
    public bool Locked { get; set; }

    public bool TopMost {
      get { return topMost; }
      set {
        if (topMost == value)
          return;
        topMost = value;
        ApplyZOrder();
      }
    }

    /// <summary>"Show desktop" is on: even a desktop widget comes forward, as the old gadget did.</summary>
    public bool Raised {
      get { return raised; }
      set {
        if (raised == value)
          return;
        raised = value;
        ApplyZOrder();
      }
    }

    public bool ClickThrough {
      get { return clickThrough; }
      set {
        if (clickThrough == value)
          return;
        clickThrough = value;
        NativeMethods.SetWindowLongPtr(Handle, GWL_EXSTYLE, (IntPtr)ExStyle());
        // The topmost flag is not changed through the style; keep the order.
        ApplyZOrder();
      }
    }

    /// <summary>Opacity 0-255, applied to the whole window by the compositor.</summary>
    public byte Alpha {
      get { return alpha; }
      set { alpha = value; }
    }

    public bool Visible {
      get { return visible; }
      set {
        if (visible == value)
          return;
        visible = value;
        NativeMethods.ShowWindow(Handle, value ? SW_SHOWNOACTIVATE : SW_HIDE);
        if (value)
          ApplyZOrder();
      }
    }

    private void ApplyZOrder() {
      if (Handle == IntPtr.Zero)
        return;
      IntPtr after = topMost || raised ? HWND_TOPMOST : HWND_BOTTOM;
      NativeMethods.SetWindowPos(Handle, after, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>Moves the window without drawing (the next <see cref="Present"/> draws).</summary>
    public void MoveTo(Point point) {
      if (point == location)
        return;
      location = point;
      NativeMethods.SetWindowPos(Handle, IntPtr.Zero, point.X, point.Y, 0, 0,
        SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
      int now = QueryDpi();
      if (now != dpi) {
        dpi = now;
        DpiChanged?.Invoke(this, EventArgs.Empty);
      }
    }

    private int QueryDpi() {
      try {
        int value = (int)NativeMethods.GetDpiForWindow(Handle);
        return value > 0 ? value : 96;
      } catch (EntryPointNotFoundException) {
        return 96;
      }
    }

    /// <summary>
    /// Draws the window's contents at <paramref name="newSize"/> with
    /// <paramref name="paint"/> and shows them, at the current place and
    /// opacity.
    /// </summary>
    public void Present(Size newSize, Action<Graphics> paint) {
      newSize = new Size(Math.Max(1, newSize.Width), Math.Max(1, newSize.Height));
      if (graphics == null || newSize != bufferSize)
        CreateBuffer(newSize);
      size = newSize;
      paint(graphics!);
      graphics!.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
      Point source = Point.Empty;
      Point destination = location;
      Size target = size;
      BlendFunction blend = new BlendFunction { BlendOp = AC_SRC_OVER, SourceConstantAlpha = alpha, AlphaFormat = AC_SRC_ALPHA };
      NativeMethods.UpdateLayeredWindow(Handle, IntPtr.Zero, ref destination, ref target, memoryDC, ref source, 0,
        ref blend, ULW_ALPHA);
    }

    private void CreateBuffer(Size newSize) {
      DisposeBuffer();
      IntPtr screen = NativeMethods.GetDC(IntPtr.Zero);
      memoryDC = NativeMethods.CreateCompatibleDC(screen);
      NativeMethods.ReleaseDC(IntPtr.Zero, screen);
      BitmapInfoHeader info = new BitmapInfoHeader {
        Size = Marshal.SizeOf<BitmapInfoHeader>(),
        Width = newSize.Width,
        Height = -newSize.Height, // top-down, the layout GDI+ expects
        Planes = 1,
        BitCount = 32
      };
      dib = NativeMethods.CreateDIBSection(memoryDC, ref info, 0, out IntPtr bits, IntPtr.Zero, 0);
      if (dib == IntPtr.Zero)
        throw new InvalidOperationException("The widget's drawing surface could not be created.");
      oldBitmap = NativeMethods.SelectObject(memoryDC, dib);
      // GDI+ draws straight into the DIB, premultiplied, as UpdateLayeredWindow wants it.
      surface = new Bitmap(newSize.Width, newSize.Height, newSize.Width * 4, PixelFormat.Format32bppPArgb, bits);
      graphics = Graphics.FromImage(surface);
      bufferSize = newSize;
    }

    private void DisposeBuffer() {
      graphics?.Dispose();
      graphics = null;
      surface?.Dispose();
      surface = null;
      if (memoryDC != IntPtr.Zero) {
        if (oldBitmap != IntPtr.Zero)
          NativeMethods.SelectObject(memoryDC, oldBitmap);
        NativeMethods.DeleteDC(memoryDC);
        memoryDC = IntPtr.Zero;
        oldBitmap = IntPtr.Zero;
      }
      if (dib != IntPtr.Zero) {
        NativeMethods.DeleteObject(dib);
        dib = IntPtr.Zero;
      }
      bufferSize = Size.Empty;
    }

    protected override void WndProc(ref Message m) {
      switch (m.Msg) {
        case WM_NCHITTEST:
          // Any point drags the card, unless it is locked in place.
          m.Result = (IntPtr)(Locked ? HTCLIENT : HTCAPTION);
          return;
        case WM_MOUSEACTIVATE:
          m.Result = (IntPtr)MA_NOACTIVATE;
          return;
        case WM_NCRBUTTONDOWN:
        case WM_RBUTTONDOWN:
          m.Result = IntPtr.Zero;
          return;
        case WM_NCRBUTTONUP:
        case WM_RBUTTONUP:
        case WM_CONTEXTMENU:
          MenuRequested?.Invoke(this, Cursor.Position);
          m.Result = IntPtr.Zero;
          return;
        case WM_NCLBUTTONDBLCLK:
        case WM_LBUTTONDBLCLK:
          DoubleClicked?.Invoke(this, EventArgs.Empty);
          m.Result = IntPtr.Zero;
          return;
        case WM_ENTERSIZEMOVE:
          moving = true;
          break;
        case WM_MOVING:
          if (Snap != null && (Control.ModifierKeys & Keys.Alt) == 0) {
            // Hold Alt to place a widget freely.
            Rect rect = Marshal.PtrToStructure<Rect>(m.LParam);
            Rectangle proposed = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            Point snapped = Snap(proposed);
            rect = new Rect { Left = snapped.X, Top = snapped.Y, Right = snapped.X + proposed.Width, Bottom = snapped.Y + proposed.Height };
            Marshal.StructureToPtr(rect, m.LParam, false);
            m.Result = (IntPtr)1;
            return;
          }
          break;
        case WM_EXITSIZEMOVE:
          moving = false;
          base.WndProc(ref m);
          if (NativeMethods.GetWindowRect(Handle, out Rect bounds))
            location = new Point(bounds.Left, bounds.Top);
          Moved?.Invoke(this, EventArgs.Empty);
          return;
        case WM_WINDOWPOSCHANGING:
          if (!topMost && !raised) {
            // Pinned to the desktop: whatever activates or moves it, it stays under the other windows.
            WindowPos wp = Marshal.PtrToStructure<WindowPos>(m.LParam);
            wp.hwndInsertAfter = HWND_BOTTOM;
            wp.flags &= ~SWP_NOZORDER;
            Marshal.StructureToPtr(wp, m.LParam, false);
          }
          break;
        case WM_WINDOWPOSCHANGED: {
            WindowPos wp = Marshal.PtrToStructure<WindowPos>(m.LParam);
            if ((wp.flags & SWP_NOMOVE) == 0)
              location = new Point(wp.x, wp.y);
          }
          break;
        case WM_DPICHANGED:
          int newDpi = (int)((long)m.WParam & 0xFFFF);
          if (newDpi > 0 && newDpi != dpi) {
            dpi = newDpi;
            DpiChanged?.Invoke(this, EventArgs.Empty);
          }
          m.Result = IntPtr.Zero;
          return;
      }
      base.WndProc(ref m);
    }

    public void Dispose() {
      DisposeBuffer();
      if (Handle != IntPtr.Zero)
        DestroyHandle();
    }

    // ---- native ---------------------------------------------------------------------

    private const uint WS_POPUP = 0x80000000;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int CS_DBLCLKS = 0x0008;
    private const int GWL_EXSTYLE = -20;
    private const int SW_HIDE = 0;
    private const int SW_SHOWNOACTIVATE = 4;

    private static readonly IntPtr HWND_BOTTOM = (IntPtr)1;
    private static readonly IntPtr HWND_TOPMOST = (IntPtr)(-1);

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    private const int ULW_ALPHA = 0x00000002;
    private const byte AC_SRC_OVER = 0x00;
    private const byte AC_SRC_ALPHA = 0x01;

    private const int HTCLIENT = 1;
    private const int HTCAPTION = 2;
    private const int MA_NOACTIVATE = 3;
    private const int DWMWA_EXCLUDED_FROM_PEEK = 12;

    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private const int WM_WINDOWPOSCHANGED = 0x0047;
    private const int WM_CONTEXTMENU = 0x007B;
    private const int WM_NCHITTEST = 0x0084;
    private const int WM_NCLBUTTONDBLCLK = 0x00A3;
    private const int WM_NCRBUTTONDOWN = 0x00A4;
    private const int WM_NCRBUTTONUP = 0x00A5;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int WM_MOVING = 0x0216;
    private const int WM_ENTERSIZEMOVE = 0x0231;
    private const int WM_EXITSIZEMOVE = 0x0232;
    private const int WM_DPICHANGED = 0x02E0;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect {
      public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos {
      public IntPtr hwnd;
      public IntPtr hwndInsertAfter;
      public int x, y, cx, cy;
      public uint flags;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BlendFunction {
      public byte BlendOp;
      public byte BlendFlags;
      public byte SourceConstantAlpha;
      public byte AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader {
      public int Size;
      public int Width;
      public int Height;
      public short Planes;
      public short BitCount;
      public int Compression;
      public int SizeImage;
      public int XPelsPerMeter;
      public int YPelsPerMeter;
      public int ClrUsed;
      public int ClrImportant;
    }

    private static class NativeMethods {
      [DllImport("user32.dll", SetLastError = true)]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref Point pptDst, ref Size psize,
        IntPtr hdcSrc, ref Point pptSrc, int crKey, ref BlendFunction pblend, int dwFlags);

      [DllImport("user32.dll")]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

      [DllImport("user32.dll")]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

      [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
      public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

      [DllImport("user32.dll")]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

      [DllImport("user32.dll")]
      public static extern uint GetDpiForWindow(IntPtr hwnd);

      [DllImport("user32.dll")]
      public static extern IntPtr GetDC(IntPtr hWnd);

      [DllImport("user32.dll")]
      public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

      [DllImport("gdi32.dll")]
      public static extern IntPtr CreateCompatibleDC(IntPtr hDC);

      [DllImport("gdi32.dll")]
      public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfoHeader pbmi, uint usage,
        out IntPtr bits, IntPtr section, uint offset);

      [DllImport("gdi32.dll")]
      public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

      [DllImport("gdi32.dll")]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool DeleteObject(IntPtr hObject);

      [DllImport("gdi32.dll")]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool DeleteDC(IntPtr hdc);

      [DllImport("dwmapi.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
      public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
  }
}
