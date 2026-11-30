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
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace OpenHardwareMonitor.GUI.Panels {

  /// <summary>
  /// The panel picture at the size of its screen: the canvas scaled to fit
  /// (letterboxed in the background colour) in a frame bitmap. A tick
  /// redraws only the elements that changed, each clipped to its own area,
  /// and reports those areas so the window repaints just them.
  /// </summary>
  internal sealed class PanelSurface : IDisposable {

    private readonly PanelRenderer renderer;
    private Bitmap? frame;
    private Graphics? graphics;
    private float scale = 1, offsetX, offsetY;
    // The frame lives in a DIB section, so a repaint is one BitBlt from a
    // memory DC: no GDI+ call and no managed allocation per paint.
    private IntPtr dib, memoryDc, oldBitmap;

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER {
      public int biSize, biWidth, biHeight;
      public short biPlanes, biBitCount;
      public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits,
      IntPtr section, uint offset);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr gdiObject);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr gdiObject);
    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sx, int sy,
      uint rop);

    private const uint SRCCOPY = 0x00CC0020;

    public PanelSurface(PanelRenderer renderer) {
      this.renderer = renderer;
    }

    public PanelRenderer Renderer {
      get { return renderer; }
    }

    public Size Size { get; private set; }

    public float Scale {
      get { return scale; }
    }

    /// <summary>Makes the frame for <paramref name="pixels"/> and draws everything.</summary>
    public void SetSize(Size pixels) {
      if (pixels.Width < 1 || pixels.Height < 1)
        return;
      if (frame != null && pixels == Size)
        return;
      Release();
      Size = pixels;
      frame = CreateFrame(pixels);
      graphics = Graphics.FromImage(frame);
      PanelRenderer.Prepare(graphics);
      float w = renderer.Document.Width, h = renderer.Document.Height;
      scale = Math.Min(pixels.Width / w, pixels.Height / h);
      offsetX = (pixels.Width - w * scale) / 2;
      offsetY = (pixels.Height - h * scale) / 2;
      graphics.Clear(renderer.Background);
      graphics.TranslateTransform(offsetX, offsetY);
      graphics.ScaleTransform(scale, scale);
      Redraw();
    }

    private Bitmap CreateFrame(Size pixels) {
      BITMAPINFOHEADER info = new BITMAPINFOHEADER {
        biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = pixels.Width, biHeight = -pixels.Height, // top-down
        biPlanes = 1, biBitCount = 32
      };
      dib = CreateDIBSection(IntPtr.Zero, ref info, 0, out IntPtr bits, IntPtr.Zero, 0);
      if (dib != IntPtr.Zero) {
        memoryDc = CreateCompatibleDC(IntPtr.Zero);
        if (memoryDc != IntPtr.Zero) {
          oldBitmap = SelectObject(memoryDc, dib);
          return new Bitmap(pixels.Width, pixels.Height, pixels.Width * 4, PixelFormat.Format32bppPArgb, bits);
        }
        DeleteObject(dib);
        dib = IntPtr.Zero;
      }
      // Without a DIB (out of GDI resources) the frame is an ordinary bitmap.
      return new Bitmap(pixels.Width, pixels.Height, PixelFormat.Format32bppPArgb);
    }

    /// <summary>True when the frame can be copied with <see cref="Blit"/>.</summary>
    public bool HasDib {
      get { return memoryDc != IntPtr.Zero && graphics != null; }
    }

    /// <summary>
    /// Copies <paramref name="area"/> of the frame to a window DC (WM_PAINT);
    /// false when there is no DIB and <see cref="Paint"/> must be used.
    /// </summary>
    public bool Blit(IntPtr targetDc, Rectangle area) {
      if (memoryDc == IntPtr.Zero || graphics == null)
        return false;
      Rectangle clip = Rectangle.Intersect(area, new Rectangle(Point.Empty, Size));
      if (clip.Width > 0 && clip.Height > 0)
        BitBlt(targetDc, clip.X, clip.Y, clip.Width, clip.Height, memoryDc, clip.X, clip.Y, SRCCOPY);
      return true;
    }

    private void Release() {
      graphics?.Dispose();
      graphics = null;
      frame?.Dispose();
      frame = null;
      if (memoryDc != IntPtr.Zero) {
        SelectObject(memoryDc, oldBitmap);
        DeleteDC(memoryDc);
        memoryDc = IntPtr.Zero;
      }
      if (dib != IntPtr.Zero) {
        DeleteObject(dib);
        dib = IntPtr.Zero;
      }
    }

    /// <summary>Draws the whole canvas again.</summary>
    public void Redraw() {
      if (graphics == null)
        return;
      graphics.ResetClip();
      renderer.DrawAll(graphics, scale);
      renderer.ClearDirty();
    }

    /// <summary>
    /// Samples the sensors and redraws what changed; calls
    /// <paramref name="invalidate"/> with each changed area in pixels.
    /// Returns the number of elements redrawn.
    /// </summary>
    public int Tick(Action<Rectangle>? invalidate) {
      if (graphics == null)
        return 0;
      int dirty = renderer.Sample();
      if (dirty == 0)
        return 0;
      for (int i = 0; i < renderer.Count; i++) {
        if (!renderer.IsDirty(i))
          continue;
        RectangleF area = renderer.Bounds(i);
        graphics.SetClip(area);
        renderer.Draw(graphics, area, scale);
        invalidate?.Invoke(ToPixels(area));
      }
      graphics.ResetClip();
      graphics.Flush(FlushIntention.Sync);
      renderer.ClearDirty();
      return dirty;
    }

    public Rectangle ToPixels(RectangleF canvas) {
      int x0 = (int)Math.Floor(canvas.X * scale + offsetX) - 1;
      int y0 = (int)Math.Floor(canvas.Y * scale + offsetY) - 1;
      int x1 = (int)Math.Ceiling(canvas.Right * scale + offsetX) + 1;
      int y1 = (int)Math.Ceiling(canvas.Bottom * scale + offsetY) + 1;
      return Rectangle.FromLTRB(x0, y0, x1, y1);
    }

    /// <summary>Copies the frame's <paramref name="clip"/> to <paramref name="target"/>.</summary>
    public void Paint(Graphics target, Rectangle clip) {
      if (frame == null) {
        target.Clear(renderer.Background);
        return;
      }
      target.CompositingMode = CompositingMode.SourceCopy;
      target.InterpolationMode = InterpolationMode.NearestNeighbor;
      target.PixelOffsetMode = PixelOffsetMode.Half;
      Rectangle area = Rectangle.Intersect(clip, new Rectangle(Point.Empty, Size));
      if (area.Width > 0 && area.Height > 0)
        target.DrawImage(frame, area, area, GraphicsUnit.Pixel);
    }

    /// <summary>The current frame (renders and tests).</summary>
    public Bitmap? Frame {
      get { return frame; }
    }

    public void Dispose() {
      Release();
    }
  }
}
