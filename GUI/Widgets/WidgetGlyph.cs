/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System.Drawing;

namespace OpenHardwareMonitor.GUI.Modern {

  public static partial class ModernIcons {

    /// <summary>Desktop widgets: a tall card and two small ones stacked beside it, the middle one with a trend.</summary>
    private static void DrawWidgets(Graphics g, float s, Pen pen, Brush brush) {
      Rounded(g, pen, 2.6f, 3.2f, 5.6f, 9.6f, 1.2f, s);
      Rounded(g, pen, 9.6f, 3.2f, 3.8f, 4f, 1f, s);
      Rounded(g, pen, 9.6f, 8.8f, 3.8f, 4f, 1f, s);
      g.DrawLines(pen, new[] { P(3.9f, 9.8f, s), P(5f, 8.2f, s), P(5.9f, 9.2f, s), P(7f, 6.8f, s) });
    }
  }
}
