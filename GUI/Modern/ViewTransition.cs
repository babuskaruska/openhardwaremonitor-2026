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
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Switches between two sibling views with a short cross-fade and a small
  /// horizontal slide: forward (towards more detail) moves left, back moves
  /// right. The live views are swapped immediately; only a snapshot animates
  /// on top, so input goes to the new view at once.
  /// </summary>
  public static class ViewTransition {

    public static void Switch(Control from, Control to, bool forward) {
      Control? host = from.Parent;
      if (host == null || to.Parent != host || !host.IsHandleCreated ||
        !Animator.Enabled || !from.Visible || from.Width < 2 || from.Height < 2) {
        to.Visible = true;
        from.Visible = false;
        return;
      }

      Bitmap before = Capture(from);
      to.Visible = true;
      to.BringToFront();
      from.Visible = false;
      host.PerformLayout();
      Bitmap after = Capture(to);

      TransitionOverlay overlay = new TransitionOverlay(before, after, forward) {
        Bounds = to.Bounds
      };
      host.Controls.Add(overlay);
      overlay.BringToFront();
      overlay.Start();
    }

    private static Bitmap Capture(Control control) {
      Bitmap bitmap = new Bitmap(Math.Max(1, control.Width), Math.Max(1, control.Height));
      try {
        control.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
      } catch (Exception) {
        // A control that cannot print just transitions from blank.
      }
      return bitmap;
    }

    private sealed class TransitionOverlay : Control {

      private const float Seconds = Motion.Page;
      private readonly ImageAttributes fade = new ImageAttributes();
      private readonly ColorMatrix matrix = new ColorMatrix();

      private readonly Bitmap before;
      private readonly Bitmap after;
      private readonly bool forward;
      private double start;

      public TransitionOverlay(Bitmap before, Bitmap after, bool forward) {
        this.before = before;
        this.after = after;
        this.forward = forward;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
          ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
      }

      public void Start() {
        start = Animator.Now;
        Animator.Run(() => {
          if (IsDisposed)
            return false;
          if (Animator.Now - start >= Seconds) {
            Parent?.Controls.Remove(this);
            Dispose();
            return false;
          }
          Invalidate();
          return true;
        });
      }

      /// <summary>
      /// Depth, not a slide show: the outgoing view recedes (shrinks a little
      /// and fades) as if pushed back into the rack, while the incoming one
      /// slides in from the side of travel and settles.
      /// </summary>
      protected override void OnPaint(PaintEventArgs e) {
        float raw = (float)((Animator.Now - start) / Seconds);
        float t = Easing.OutQuint(raw);
        float distance = 24 * DeviceDpi / 96f;
        float direction = forward ? 1 : -1;
        Graphics g = e.Graphics;
        g.Clear(BackColorFrom(after));

        // Outgoing: fades out over the first two thirds while receding.
        float outAlpha = 1 - Math.Min(1, raw * 1.5f);
        if (outAlpha > 0) {
          float scale = 1 - 0.015f * t;
          float w = before.Width * scale, h = before.Height * scale;
          g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
          DrawFaded(g, before, new RectangleF((before.Width - w) / 2, (before.Height - h) / 2, w, h), outAlpha);
        }
        float offset = direction * distance * (1 - t);
        DrawFaded(g, after, new RectangleF(offset, 0, after.Width, after.Height), Math.Min(1, t * 1.2f));
      }

      private void DrawFaded(Graphics g, Bitmap image, RectangleF target, float alpha) {
        if (alpha <= 0)
          return;
        if (alpha >= 0.999f) {
          g.DrawImage(image, target);
          return;
        }
        matrix.Matrix33 = alpha;
        fade.SetColorMatrix(matrix);
        g.DrawImage(image, Rectangle.Round(target), 0, 0, image.Width, image.Height,
          GraphicsUnit.Pixel, fade);
      }

      private static Color BackColorFrom(Bitmap image) {
        return image.GetPixel(Math.Min(image.Width - 1, 2), Math.Min(image.Height - 1, 2));
      }

      protected override void Dispose(bool disposing) {
        if (disposing) {
          before.Dispose();
          after.Dispose();
          fade.Dispose();
        }
        base.Dispose(disposing);
      }
    }
  }
}
