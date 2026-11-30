/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// A control that keeps something only to paint faster: a pre-rendered
  /// bitmap, a layer, fonts it builds again when it needs them. While the
  /// window stays hidden these are released (MainForm.TrayLight.cs) and
  /// rebuilt by the next paint.
  /// </summary>
  internal interface IUiCacheOwner {
    /// <summary>Frees what the next paint can rebuild. UI thread, between paints.</summary>
    void ReleaseCaches();
  }

  internal static class UiCaches {

    /// <summary>Releases the caches of <paramref name="root"/> and every control under it, shown or not. Returns how many released.</summary>
    public static int Release(Control root) {
      int count = 0;
      if (root is IUiCacheOwner owner) {
        owner.ReleaseCaches();
        count++;
      }
      foreach (Control child in root.Controls)
        count += Release(child);
      return count;
    }
  }
}
