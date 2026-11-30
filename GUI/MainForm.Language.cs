/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Settings › General › Language, and the one-time hint that offers the
  /// Windows display language when there is a catalog for it. English is
  /// the default; a change applies at the next start, like the theme.
  /// </summary>
  partial class MainForm {

    private string ChosenLanguage {
      get { return settings.GetValue(Translations.SettingKey, "en"); }
    }

    private bool LanguageRestartPending() {
      return !string.Equals(ChosenLanguage, Translations.Chosen.Id, StringComparison.OrdinalIgnoreCase) &&
        !(Translations.Get(ChosenLanguage) == null && Translations.Chosen.IsSource);
    }

    private void BuildLanguageSettings(SettingsPanel page) {
      IReadOnlyList<string> ids = Translations.Available;
      string[] names = new string[ids.Count];
      for (int i = 0; i < ids.Count; i++)
        names[i] = Translations.Get(ids[i])?.NativeName ?? ids[i];
      SettingsSection section = page.AddSection("Language");
      // The language names are written in their own language and are not translated.
      section.AddChoice("Language", "The language of the interface. Numbers and dates follow it too. " +
        "Takes effect the next time OHM Bench starts.", Array.ConvertAll(names, n => n),
        () => {
          int index = IndexOfLanguage(ids, ChosenLanguage);
          return index < 0 ? 0 : index;
        },
        index => {
          settings.SetValue(Translations.SettingKey, ids[index]);
          settings.SetValue(Translations.HintShownKey, true);
          UpdateRestartNotice();
        });
      section.KeywordsForLastRow("language english eesti polski deutsch translation");
      section.BadgeForLastRow(() => LanguageRestartPending() ? "Restart to apply" : null);
    }

    private static int IndexOfLanguage(IReadOnlyList<string> ids, string id) {
      for (int i = 0; i < ids.Count; i++)
        if (string.Equals(ids[i], id, StringComparison.OrdinalIgnoreCase))
          return i;
      return -1;
    }

    /// <summary>
    /// Once: when Windows is in a language OHM Bench has, and English is in
    /// use because nothing was chosen, a notice in that language offers it.
    /// Called after what-is-new, which comes first when both apply.
    /// </summary>
    private void OfferWindowsLanguage() {
      if (settings.GetValue(Translations.HintShownKey, false) || settings.Contains(Translations.SettingKey) ||
        !Translations.Chosen.IsSource)
        return;
      string? id = Translations.WindowsLanguage();
      Catalog? catalog = id == null ? null : Translations.Get(id);
      if (catalog == null)
        return;
      string message, action;
      using (Translations.Scope(catalog)) {
        message = TrF("OHM Bench is also available in {0}.", catalog.NativeName);
        action = TrF("Use {0}", catalog.NativeName);
      }
      overview.ShowNotice(catalog.NativeName, message, action, () => {
        settings.SetValue(Translations.SettingKey, catalog.Id);
        settings.SetValue(Translations.HintShownKey, true);
        overview.HideNotice();
        RestartApplication();
      }, () => settings.SetValue(Translations.HintShownKey, true));
    }
  }
}
