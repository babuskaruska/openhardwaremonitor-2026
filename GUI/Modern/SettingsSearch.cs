/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Matches the settings search box against a row's words: its title,
  /// description, choices, keywords, section and category. Every word typed
  /// must match the start of a word of the row, or a word the row is known
  /// by (searching "fahrenheit" finds the temperature unit, "tray" the
  /// notification area). No WinForms, so it is unit tested directly.
  /// </summary>
  public static class SettingsSearch {

    /// <summary>
    /// Words people search for that the settings do not use, mapped to the
    /// words they do use. The key matches when typed in full or as the start
    /// of a longer word (from three letters).
    /// </summary>
    private static readonly (string Typed, string Means)[] Synonyms = {
      ("fahrenheit", "temperature unit"),
      ("celsius", "temperature unit"),
      ("tray", "notification area"),
      ("systray", "notification area"),
      ("taskbar", "notification area"),
      ("startup", "start with windows"),
      ("autostart", "start with windows"),
      ("boot", "start with windows"),
      ("login", "start with windows"),
      ("logon", "start with windows"),
      ("dark", "theme"),
      ("mode", "theme"),
      ("colour", "theme"),
      ("color", "theme"),
      ("polling", "update interval"),
      ("refresh", "update interval"),
      ("frequency", "update interval"),
      ("rgb", "lighting"),
      ("led", "lighting"),
      ("admin", "administrator"),
      ("elevated", "administrator"),
      ("uac", "administrator"),
      ("driver", "pawnio"),
      ("ring0", "pawnio"),
      ("winring", "pawnio"),
      ("notification", "alerts"),
      ("warning", "alerts"),
      ("alarm", "alerts"),
      ("csv", "log sensors"),
      ("excel", "log sensors"),
      ("osd", "in-game overlay"),
      ("rtss", "in-game overlay"),
      ("rivatuner", "in-game overlay"),
      ("afterburner", "in-game overlay"),
      ("grafana", "prometheus"),
      ("api", "web server"),
      ("http", "web server"),
      ("remote", "other devices"),
      ("homeassistant", "home assistant"),
      ("hass", "home assistant"),
      ("cost", "electricity price"),
      ("tariff", "electricity price"),
      ("money", "electricity price"),
      ("kwh", "electricity price"),
      ("watt", "power"),
      ("psu", "power supply"),
      ("upgrade", "updates"),
      ("version", "updates"),
      ("export", "back up"),
      ("backup", "back up"),
      ("import", "restore"),
      ("migrate", "back up"),
      ("dust", "cooling health"),
      ("paste", "cooling health"),
      ("ssd", "drive wear"),
      ("nvme", "drive wear"),
      ("tbw", "drive wear"),
      ("bandwidth", "network data"),
      ("traffic", "network data"),
      ("quota", "data cap"),
      ("benchmark", "recording"),
      ("gadget", "desktop widgets"),
      ("widget", "desktop widgets"),
      ("motion", "animations"),
      ("hidden", "hidden sensors"),
      ("column", "sensor list"),
      ("minimum", "minimum and maximum"),
      ("maximum", "minimum and maximum"),
      ("bug", "report a problem"),
      ("crash", "report a problem"),
      ("diagnostic", "export"),
    };

    /// <summary>Lower case, without accents and symbols, words separated by single spaces.</summary>
    public static string Normalize(string? text) {
      if (string.IsNullOrEmpty(text))
        return "";
      string decomposed = text.Normalize(NormalizationForm.FormD);
      StringBuilder builder = new StringBuilder(decomposed.Length + 2);
      builder.Append(' ');
      bool space = true;
      foreach (char c in decomposed) {
        UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(c);
        if (category == UnicodeCategory.NonSpacingMark)
          continue;
        if (char.IsLetterOrDigit(c)) {
          builder.Append(char.ToLowerInvariant(c));
          space = false;
        } else if (!space) {
          builder.Append(' ');
          space = true;
        }
      }
      if (!space)
        builder.Append(' ');
      return builder.ToString();
    }

    /// <summary>The words of a query, normalized; empty when there is nothing to search for.</summary>
    public static string[] Terms(string? query) {
      string normalized = Normalize(query).Trim();
      return normalized.Length == 0 ? Array.Empty<string>()
        : normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// The text a row is searched by. Pass the parts as they appear: the row
    /// title, its description, choices and keywords, the section and the category.
    /// </summary>
    public static string Haystack(params string?[] parts) {
      StringBuilder builder = new StringBuilder();
      foreach (string? part in parts)
        if (!string.IsNullOrEmpty(part))
          builder.Append(part).Append(' ');
      return Normalize(builder.ToString());
    }

    /// <summary>True when every term matches the haystack (see <see cref="Haystack"/>).</summary>
    public static bool Matches(string haystack, IReadOnlyList<string> terms) {
      if (terms.Count == 0)
        return false;
      foreach (string term in terms)
        if (!MatchesTerm(haystack, term))
          return false;
      return true;
    }

    /// <summary>Convenience for a single call: normalizes both.</summary>
    public static bool Matches(string text, string query) {
      return Matches(Haystack(text), Terms(query));
    }

    private static bool MatchesTerm(string haystack, string term) {
      // The start of a word: " term".
      if (haystack.IndexOf(" " + term, StringComparison.Ordinal) >= 0)
        return true;
      foreach ((string typed, string means) in Synonyms) {
        string key = Normalize(typed).Trim();
        bool hit = key == term || (term.Length >= 3 && key.StartsWith(term, StringComparison.Ordinal)) ||
          (key.Length >= 3 && term.StartsWith(key, StringComparison.Ordinal));
        if (hit && haystack.IndexOf(Normalize(means), StringComparison.Ordinal) >= 0)
          return true;
      }
      return false;
    }
  }
}
