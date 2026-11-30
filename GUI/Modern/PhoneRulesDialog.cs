/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Notifications;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>Which kinds of alert go to the phone: one switch per built-in rule and one for your own rules.</summary>
  internal sealed class PhoneRulesDialog : ModernDialog {

    private readonly HashSet<string> excluded;

    public PhoneRulesDialog(Theme theme, NotificationSettings settings)
      : base(theme, Tr("Alerts on the phone"), Tr("Which alerts are sent. Every alert still shows on this PC.")) {
      excluded = settings.ExcludedRules;
      ClientSize = new Size(Px(600), Px(640));
      MinimumSize = new Size(Px(460), Px(400));

      SettingsPanel sheet = new SettingsPanel { Theme = theme, ShowHeader = false };
      SettingsSection rules = sheet.AddSection("Built-in rules",
        "A rule that is off under Watching and notifications sends nothing, whatever is chosen here.");
      foreach (AlertRuleInfo rule in AlertEngine.BuiltInRules) {
        string id = rule.Id;
        rules.AddToggle(rule.Title, null, () => !excluded.Contains(id), value => Set(id, value));
      }
      SettingsSection own = sheet.AddSection("Your own rules", null);
      own.AddToggle("Custom rules", "Every rule you made under Custom rules.",
        () => !excluded.Contains(AlertEngine.CustomRuleId), value => Set(AlertEngine.CustomRuleId, value));
      SetContent(sheet);
      AddButton("Save", ButtonKind.Primary, () => {
        settings.ExcludedRules = excluded;
        DialogResult = DialogResult.OK;
        Close();
      });
      AddButton("Cancel", ButtonKind.Secondary, Close);
    }

    private void Set(string id, bool included) {
      if (included)
        excluded.Remove(id);
      else
        excluded.Add(id);
    }
  }
}
