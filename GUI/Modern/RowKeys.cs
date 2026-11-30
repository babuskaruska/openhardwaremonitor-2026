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
  /// The keyboard path through a painted list (the games and sessions of
  /// Game lab, the PCs on your network): Tab reaches the list, the arrow
  /// keys, Home and End move the choice, and the chosen row gets the same
  /// focus ring as the other controls.
  /// </summary>
  internal static class RowKeys {

    /// <summary>True for an unmodified Up, Down, Home or End (and Left and Right when <paramref name="grid"/>).</summary>
    public static bool IsRowKey(Keys keyData, bool grid = false) {
      if ((keyData & Keys.Modifiers) != 0)
        return false;
      Keys key = keyData & Keys.KeyCode;
      return key == Keys.Up || key == Keys.Down || key == Keys.Home || key == Keys.End ||
        (grid && (key == Keys.Left || key == Keys.Right));
    }

    /// <summary>The row a key moves to from <paramref name="current"/> (-1: none yet), or -1 for other keys.</summary>
    public static int Next(Keys key, int current, int count) {
      if (count <= 0)
        return -1;
      switch (key) {
        case Keys.Up:
        case Keys.Left:
          return current <= 0 ? 0 : current - 1;
        case Keys.Down:
        case Keys.Right:
          return current < 0 ? 0 : Math.Min(count - 1, current + 1);
        case Keys.Home:
          return 0;
        case Keys.End:
          return count - 1;
        default:
          return -1;
      }
    }

    /// <summary>The focus ring around a chosen row, as the buttons and switches draw theirs.</summary>
    public static void DrawFocus(Graphics g, Theme theme, RectangleF row, float radius, float scale) {
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using (GraphicsPath path = Theme.RoundedRect(row, radius))
      using (Pen pen = new Pen(theme.Accent, Math.Max(1f, 1.5f * scale)))
        g.DrawPath(pen, path);
      g.SmoothingMode = mode;
    }
  }
}
