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
      graphics?.Dispose();
      frame?.Dispose();
      Size = pixels;
      frame = new Bitmap(pixels.Width, pixels.Height, PixelFormat.Format32bppPArgb);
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
      graphics?.Dispose();
      frame?.Dispose();
      graphics = null;
      frame = null;
    }
  }
}
