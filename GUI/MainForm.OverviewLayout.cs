/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The customizable overview and the theme choices: the layout kept in the
  /// settings file, Edit layout and display profiles in the ⋯ menu, and the
  /// accent, style and profile pickers in Settings › Appearance. A style or
  /// accent applies at the next start, like light and dark.
  /// </summary>
  partial class MainForm {

    private AccentPicker? accentPicker;
    private PreviewPicker? stylePicker, profilePicker;

    private void InitializeOverviewLayout() {
      overview.LayoutStore = new OverviewLayoutStore(
        key => settings.Contains(key) ? settings.GetValue(key, "") : null,
        (key, value) => {
          if (value == null)
            settings.Remove(key);
          else
            settings.SetValue(key, value);
        });
      overview.ProfileApplied += delegate(object? sender, DisplayProfile profile) {
        settings.SetValue(ThemeSettings.StyleKey, (int)profile.Style);
        settings.SetValue(ThemeSettings.AccentKey, (int)profile.Accent);
        SyncThemePickers();
        UpdateRestartNotice();
      };
      overview.RestartPending = ThemeRestartPending;
      overview.RestartRequested += delegate { RestartApplication(); };
    }

    private ThemeStyle ChosenStyle {
      get { return (ThemeStyle)settings.GetValue(ThemeSettings.StyleKey, 0); }
    }

    private AccentColor ChosenAccent {
      get { return (AccentColor)settings.GetValue(ThemeSettings.AccentKey, 0); }
    }

    /// <summary>True when the chosen theme differs from the one this run started with.</summary>
    private bool ThemeRestartPending() {
      return ChosenStyle != Theme.ActiveStyle || ChosenAccent != Theme.ActiveAccent ||
        (startupTheme >= 0 && theme.Value != startupTheme);
    }

    /// <summary>The overview's Edit layout, from the ⋯ menu or Settings.</summary>
    private void EditOverviewLayout() {
      ShowPage(0);
      overview.BeginEditLayout();
    }

    /// <summary>Edit layout and the display profiles, in the ⋯ menu.</summary>
    private void AddOverviewLayoutMenuItems(ContextMenuStrip menu) {
      menu.Items.Add(new ToolStripMenuItem(Tr("Edit overview layout"), null, delegate { EditOverviewLayout(); }));
      ToolStripMenuItem profiles = new ToolStripMenuItem(Tr("Display profile"));
      string current = overview.LayoutStore.ProfileId;
      foreach (DisplayProfile profile in DisplayProfiles.All) {
        DisplayProfile chosen = profile;
        profiles.DropDownItems.Add(new ToolStripMenuItem(profile.Name, null, delegate {
          ShowPage(0);
          overview.ApplyProfile(chosen);
        }) { Checked = profile.Id == current, ToolTipText = profile.Description });
      }
      menu.Items.Add(profiles);
    }

    // ---- Settings › Appearance ------------------------------------------------------

    private static string StyleDescription(ThemeStyle style) {
      switch (style) {
        case ThemeStyle.Minimal: return Tr("fewer lines and more room");
        case ThemeStyle.Professional: return Tr("denser, with smaller type");
        case ThemeStyle.UltraDark: return Tr("a true black ground for OLED screens, always dark");
        default: return Tr("hairline modules on paper or graphite");
      }
    }

    /// <summary>Accent and style, under the Theme choice of the Look section.</summary>
    private void BuildThemeStyleRows(SettingsSection look) {
      accentPicker = new AccentPicker { SelectedIndex = (int)ChosenAccent };
      accentPicker.SelectedIndexChanged += delegate {
        settings.SetValue(ThemeSettings.AccentKey, accentPicker.SelectedIndex);
        stylePicker?.RefreshPreviews();
        UpdateRestartNotice();
        settingsPage?.RefreshValues();
      };
      look.AddEditor("Accent",
        "The colour of normal readings: sparklines, meters and lamps. Warm and hot keep their colours, and " +
        "controls stay ink. Takes effect the next time OHM Bench starts.", accentPicker);
      look.KeywordsForLastRow("colour color accent teal blue violet amber rose green graphite");
      look.BadgeForLastRow(() => ChosenAccent != Theme.ActiveAccent ? "Restart to apply" : null);

      stylePicker = new PreviewPicker { SelectedIndex = (int)ChosenStyle, AccessibleName = Tr("Style") };
      stylePicker.SetItems(Enum.GetValues<ThemeStyle>().Select(style => new PreviewPicker.Item(
        ThemePalette.StyleNames[(int)style],
        () => Theme.Create(Theme.Current.IsDark, style, ChosenAccent),
        LayoutSpec.Default())));
      stylePicker.SelectedIndexChanged += delegate {
        settings.SetValue(ThemeSettings.StyleKey, stylePicker.SelectedIndex);
        UpdateRestartNotice();
        settingsPage?.RefreshValues();
      };
      look.AddEditor("Style",
        TrF("Bench: {0}. Minimal: {1}. Professional: {2}. Ultra Dark: {3}. Takes effect the next time OHM Bench starts.",
          StyleDescription(ThemeStyle.Bench), StyleDescription(ThemeStyle.Minimal),
          StyleDescription(ThemeStyle.Professional), StyleDescription(ThemeStyle.UltraDark)), stylePicker);
      look.KeywordsForLastRow("theme style minimal professional dense compact ultra dark oled black");
      look.BadgeForLastRow(() => ChosenStyle != Theme.ActiveStyle ? "Restart to apply" : null);
    }

    /// <summary>The Overview section of Appearance: profiles and the layout editor.</summary>
    private void BuildOverviewLayoutSettings(SettingsPanel page) {
      SettingsSection section = page.AddSection("Overview",
        "Which modules the overview shows, in what order and size. Drag them in Edit layout, or start from a " +
        "profile. Each window width keeps its own layout.");
      profilePicker = new PreviewPicker { AccessibleName = Tr("Display profile") };
      profilePicker.SetItems(DisplayProfiles.All.Select(profile => new PreviewPicker.Item(profile.Name,
        () => Theme.Create(Theme.Current.IsDark, profile.Style, profile.Accent), profile.Layout)));
      profilePicker.SelectedIndex = ProfileIndex();
      profilePicker.SelectedIndexChanged += delegate {
        int index = profilePicker.SelectedIndex;
        if (index >= 0 && index < DisplayProfiles.All.Count)
          overview.ApplyProfile(DisplayProfiles.All[index]);
      };
      section.AddEditor("Display profile",
        "A ready layout with its style and accent. Gaming puts graphics, processor and the frame rate first; " +
        "Troubleshooting opens every module; Everyday keeps temperatures, load, power and storage; Small " +
        "screen shows compact strips with big figures. The style and accent apply at the next start.",
        profilePicker);
      section.KeywordsForLastRow("profile gaming troubleshooting everyday small screen layout");
      // Rows with a custom editor have no refresh of their own; this one
      // follows edits made on the overview (the profile becomes Custom).
      section.ShowLastRowWhen(() => {
        profilePicker.SelectedIndex = ProfileIndex();
        return true;
      });
      section.AddButton("Edit layout", "Move, hide and widen the overview modules, and pin favorite sensors.",
        "Edit layout", EditOverviewLayout);
      section.KeywordsForLastRow("customize arrange reorder favorites pin hide modules");
    }

    private int ProfileIndex() {
      string id = overview.LayoutStore.ProfileId;
      for (int i = 0; i < DisplayProfiles.All.Count; i++)
        if (DisplayProfiles.All[i].Id == id)
          return i;
      return -1;
    }

    private void SyncThemePickers() {
      if (accentPicker != null)
        accentPicker.SelectedIndex = (int)ChosenAccent;
      if (stylePicker != null) {
        stylePicker.SelectedIndex = (int)ChosenStyle;
        stylePicker.RefreshPreviews();
      }
      if (profilePicker != null)
        profilePicker.SelectedIndex = ProfileIndex();
      settingsPage?.RefreshValues();
    }

    private void ResetThemeStyle() {
      settings.SetValue(ThemeSettings.StyleKey, 0);
      settings.SetValue(ThemeSettings.AccentKey, 0);
      SyncThemePickers();
    }
  }
}
