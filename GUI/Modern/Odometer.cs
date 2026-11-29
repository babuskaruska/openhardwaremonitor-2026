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
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Draws a reading in fixed digit cells and rolls the digits that change,
  /// like the drum counter of an odometer: a rising value brings new digits
  /// up from below, a falling one down from above. The cells also keep
  /// proportional figures (Bahnschrift has no tabular ones) from shifting
  /// sideways as a value updates.
  /// </summary>
  public sealed class Odometer {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding |
      TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
      TextFormatFlags.PreserveGraphicsTranslateTransform |
      TextFormatFlags.PreserveGraphicsClipping;

    private readonly AnimatedValue roll;
    private string current = "";
    private string previous = "";
    private float lastNumber = float.NaN;
    private int direction = 1;

    private Font? measuredFont;
    private float digitWidth;
    private int fontHeight;
    private readonly float[] charWidths = new float[128];
    private readonly float[] glyphWidths = new float[10];

    // One-character strings, so drawing a digit allocates nothing.
    private static readonly string[] Characters = CreateCharacters();

    private static string[] CreateCharacters() {
      string[] characters = new string[128];
      for (int i = 0; i < characters.Length; i++)
        characters[i] = ((char)i).ToString();
      return characters;
    }

    private static string Str(char c) {
      return c < 128 ? Characters[c] : c.ToString();
    }

    public Odometer(Control owner) {
      // The last quarter of the roll moves the digits by less than half a
      // pixel; it ends there instead of repainting for nothing.
      roll = new AnimatedValue(owner, Motion.Medium, Easing.OutCubic) { SettleWithin = 0.015f };
      roll.Set(1);
    }

    /// <summary>The part of the owner to repaint while digits roll.</summary>
    public Func<Rectangle>? InvalidateRegion {
      get { return roll.InvalidateRegion; }
      set { roll.InvalidateRegion = value; }
    }

    public string Text {
      get { return current; }
    }

    /// <summary>Shows <paramref name="text"/>; <paramref name="number"/> decides the roll direction.</summary>
    public void Set(string text, float number, bool animate = true) {
      if (text == current)
        return;
      previous = current;
      current = text;
      if (!float.IsNaN(lastNumber) && !float.IsNaN(number))
        direction = number >= lastNumber ? 1 : -1;
      lastNumber = number;
      roll.Set(0, false);
      roll.Set(1, animate && previous.Length > 0);
    }

    private void EnsureMetrics(Font font) {
      if (ReferenceEquals(font, measuredFont))
        return;
      measuredFont = font;
      fontHeight = font.Height;
      Array.Clear(charWidths);
      digitWidth = 0;
      for (char c = '0'; c <= '9'; c++) {
        glyphWidths[c - '0'] = TextRenderer.MeasureText(Str(c), font, Size.Empty, Flags).Width;
        digitWidth = Math.Max(digitWidth, glyphWidths[c - '0']);
      }
    }

    private float CharWidth(char c, Font font) {
      if (c >= '0' && c <= '9')
        return digitWidth;
      if (c < 128 && charWidths[c] > 0)
        return charWidths[c];
      float width = TextRenderer.MeasureText(Str(c), font, Size.Empty, Flags).Width;
      if (c == ' ')
        width = font.Size * 0.28f;
      if (c < 128)
        charWidths[c] = width;
      return width;
    }

    /// <summary>Width of the current text in digit cells.</summary>
    public float Measure(Font font) {
      EnsureMetrics(font);
      float width = 0;
      foreach (char c in current)
        width += CharWidth(c, font);
      return width;
    }

    /// <summary>Width of the wider of the current and the previous text.</summary>
    public float MeasureWidest(Font font) {
      EnsureMetrics(font);
      float now = 0, before = 0;
      foreach (char c in current)
        now += CharWidth(c, font);
      foreach (char c in previous)
        before += CharWidth(c, font);
      return Math.Max(now, before);
    }

    /// <summary>
    /// Draws at <paramref name="origin"/> (top left). <paramref name="background"/>
    /// is the colour behind, used to fade rolling digits in and out.
    /// </summary>
    /// <param name="batch">When active, the digits are queued on it instead of drawn at once.</param>
    public void Draw(Graphics g, Font font, PointF origin, Color color, Color background,
      TextBatch? batch = null) {
      bool queue = batch != null && batch.Active;
      EnsureMetrics(font);
      float t = roll.Value;
      bool rolling = t < 1 && previous.Length > 0;
      float x = origin.X;
      int height = fontHeight;
      for (int i = 0; i < current.Length; i++) {
        char c = current[i];
        float width = CharWidth(c, font);
        int fromEnd = current.Length - 1 - i;
        int previousIndex = previous.Length - 1 - fromEnd;
        char old = previousIndex >= 0 ? previous[previousIndex] : ' ';
        bool changes = rolling && old != c && (c >= '0' && c <= '9');
        // Digits are centred in their cell; other characters sit at its left.
        float offset = (c >= '0' && c <= '9') ? (width - glyphWidths[c - '0']) / 2 : 0;
        if (!changes) {
          Point at = new Point((int)Math.Round(x + offset), (int)origin.Y);
          if (queue)
            batch!.Draw(Str(c), font, at, color, Flags);
          else
            TextRenderer.DrawText(g, Str(c), font, at, color, Flags);
        } else if (queue) {
          Rectangle cell = Rectangle.Round(new RectangleF(x - 1, origin.Y, width + 2, height));
          float travel = height * 0.72f;
          float newY = origin.Y + direction * (1 - t) * travel;
          float oldY = origin.Y - direction * t * travel;
          if ((old >= '0' && old <= '9')) {
            float oldOffset = (width - glyphWidths[old - '0']) / 2;
            batch!.Draw(Str(old), font,
              new Point((int)Math.Round(x + oldOffset), (int)Math.Round(oldY)),
              Theme.Blend(background, color, 1 - t), Flags, cell);
          }
          batch!.Draw(Str(c), font,
            new Point((int)Math.Round(x + offset), (int)Math.Round(newY)),
            Theme.Blend(background, color, t), Flags, cell);
        } else {
          GraphicsState state = g.Save();
          g.SetClip(new RectangleF(x - 1, origin.Y, width + 2, height), CombineMode.Intersect);
          float travel = height * 0.72f;
          float newY = origin.Y + direction * (1 - t) * travel;
          float oldY = origin.Y - direction * t * travel;
          if ((old >= '0' && old <= '9')) {
            float oldOffset = (width - glyphWidths[old - '0']) / 2;
            TextRenderer.DrawText(g, Str(old), font,
              new Point((int)Math.Round(x + oldOffset), (int)Math.Round(oldY)),
              Theme.Blend(background, color, 1 - t), Flags);
          }
          TextRenderer.DrawText(g, Str(c), font,
            new Point((int)Math.Round(x + offset), (int)Math.Round(newY)),
            Theme.Blend(background, color, t), Flags);
          g.Restore(state);
        }
        x += width;
      }
    }
  }
}
