/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// A dismissible notice between the header and the modules, for news that
  /// is offered rather than pushed, such as what is new after an update.
  /// </summary>
  partial class OverviewPanel {

    private readonly NoticeBar notice = new NoticeBar { Dock = DockStyle.Top };
    private Action? noticeAction, noticeDismissed;

    private void InitializeNotice() {
      notice.ActionClicked += delegate { noticeAction?.Invoke(); };
      notice.DismissClicked += delegate {
        Action? dismissed = noticeDismissed;
        HideNotice();
        dismissed?.Invoke();
      };
    }

    /// <summary>Shows a notice with one action; <paramref name="dismissed"/> runs when it is closed.</summary>
    public void ShowNotice(string lamp, string message, string actionText, Action action,
      Action? dismissed = null) {
      noticeAction = action;
      noticeDismissed = dismissed;
      notice.Show(lamp, message, actionText);
    }

    public void HideNotice() {
      noticeAction = null;
      noticeDismissed = null;
      notice.Visible = false;
    }
  }
}
