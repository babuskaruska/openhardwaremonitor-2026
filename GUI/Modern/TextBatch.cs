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
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Collects the text of one paint and draws it through a single device
  /// context at the end.
  ///
  /// TextRenderer on a Graphics fetches and releases the device context for
  /// every string, and that round trip is most of its cost: about 40 µs per
  /// string against 11 µs on a context that stays open. An overview module
  /// draws up to two dozen strings per paint, so batching them is the
  /// difference between a frame costing about a millisecond and a quarter
  /// of that.
  ///
  /// Text is drawn after every shape of the paint, so only text that no
  /// shape covers may be deferred. Coordinates are in the coordinates of
  /// the control; <see cref="Offset"/> is added to everything queued, for
  /// callers that draw in a translated space.
  /// </summary>
  public sealed class TextBatch : IDeviceContext {

    private const TextFormatFlags GraphicsOnlyFlags =
      TextFormatFlags.PreserveGraphicsClipping |
      TextFormatFlags.PreserveGraphicsTranslateTransform;

    private struct Item {
      public string Text;
      public Font Font;
      public Rectangle Bounds;
      public bool AtPoint;
      public Color Color;
      public TextFormatFlags Flags;
      public Rectangle Clip;
    }

    private readonly List<Item> items = new List<Item>();
    private IntPtr hdc;

    /// <summary>True between <see cref="Begin"/> and <see cref="Flush"/>.</summary>
    public bool Active { get; private set; }

    /// <summary>Added to the coordinates of everything queued.</summary>
    public Point Offset { get; set; }

    /// <summary>Number of strings queued, for tests.</summary>
    public int Count {
      get { return items.Count; }
    }

    public void Begin() {
      items.Clear();
      Offset = Point.Empty;
      Active = true;
    }

    /// <summary>Queues text whose top left corner is at <paramref name="origin"/>.</summary>
    public void Draw(string text, Font font, Point origin, Color color,
      TextFormatFlags flags, Rectangle clip = default)
    {
      Add(text, font, new Rectangle(origin, Size.Empty), true, color, flags, clip);
    }

    /// <summary>Queues text laid out in <paramref name="bounds"/>.</summary>
    public void Draw(string text, Font font, Rectangle bounds, Color color,
      TextFormatFlags flags, Rectangle clip = default)
    {
      Add(text, font, bounds, false, color, flags, clip);
    }

    private void Add(string text, Font font, Rectangle bounds, bool atPoint,
      Color color, TextFormatFlags flags, Rectangle clip)
    {
      if (string.IsNullOrEmpty(text))
        return;
      bounds.Offset(Offset);
      if (!clip.IsEmpty)
        clip.Offset(Offset);
      items.Add(new Item {
        Text = text, Font = font, Bounds = bounds, AtPoint = atPoint, Color = color,
        Flags = flags & ~GraphicsOnlyFlags, Clip = clip
      });
    }

    /// <summary>
    /// Draws everything queued onto <paramref name="graphics"/>, clipped to
    /// <paramref name="clip"/> (empty: no clip), and ends the batch. The
    /// graphics must not carry a transform the text should follow.
    /// </summary>
    public void Flush(Graphics graphics, Rectangle clip) {
      Active = false;
      if (items.Count == 0)
        return;
      hdc = graphics.GetHdc();
      try {
        int outer = SaveDC(hdc);
        if (!clip.IsEmpty)
          IntersectClipRect(hdc, clip.Left, clip.Top, clip.Right, clip.Bottom);
        for (int i = 0; i < items.Count; i++) {
          Item item = items[i];
          int inner = 0;
          if (!item.Clip.IsEmpty) {
            inner = SaveDC(hdc);
            IntersectClipRect(hdc, item.Clip.Left, item.Clip.Top, item.Clip.Right,
              item.Clip.Bottom);
          }
          if (item.AtPoint)
            TextRenderer.DrawText(this, item.Text, item.Font, item.Bounds.Location,
              item.Color, item.Flags);
          else
            TextRenderer.DrawText(this, item.Text, item.Font, item.Bounds, item.Color,
              item.Flags);
          if (inner != 0)
            RestoreDC(hdc, inner);
        }
        RestoreDC(hdc, outer);
      } finally {
        graphics.ReleaseHdc(hdc);
        hdc = IntPtr.Zero;
        items.Clear();
      }
    }

    /// <summary>Drops everything queued, for example when a paint fails.</summary>
    public void Cancel() {
      Active = false;
      items.Clear();
    }

    IntPtr IDeviceContext.GetHdc() {
      return hdc;
    }

    void IDeviceContext.ReleaseHdc() {
      // The context stays open until Flush releases it.
    }

    void IDisposable.Dispose() {
    }

    [DllImport("gdi32.dll")]
    private static extern int SaveDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool RestoreDC(IntPtr hdc, int savedDC);

    [DllImport("gdi32.dll")]
    private static extern int IntersectClipRect(IntPtr hdc, int left, int top,
      int right, int bottom);
  }
}
