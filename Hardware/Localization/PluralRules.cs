/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;

namespace OpenHardwareMonitor.Localization {

  /// <summary>The CLDR plural categories a catalog can give forms for.</summary>
  public enum PluralCategory { Zero, One, Two, Few, Many, Other }

  /// <summary>
  /// CLDR-style plural rules for whole numbers, by rule id. A catalog names
  /// its rule with "plural"; most languages share one of a few rules, so the
  /// id is the language that represents it:
  /// <list type="bullet">
  /// <item>"en": one (1), other. English, Estonian, German, Dutch, Swedish, Italian, Spanish...</item>
  /// <item>"fr": one (0 and 1), other. French, Portuguese (Brazil).</item>
  /// <item>"pl": one (1), few (2–4, 22–24... but not 12–14), many. Polish.</item>
  /// <item>"ru": one (1, 21, 31... but not 11), few (as Polish), many. Russian, Ukrainian, Belarusian.</item>
  /// <item>"cs": one (1), few (2–4), other. Czech, Slovak.</item>
  /// <item>"ja": other only. Japanese, Chinese, Korean, Vietnamese.</item>
  /// </list>
  /// </summary>
  public static class PluralRules {

    public static readonly string[] Known = { "en", "fr", "pl", "ru", "cs", "ja" };

    /// <summary>The rule id for a language code, "en" when it is not known.</summary>
    public static string ForLanguage(string language) {
      switch (language) {
        case "fr": case "pt-BR": return "fr";
        case "pl": return "pl";
        case "ru": case "uk": case "be": return "ru";
        case "cs": case "sk": return "cs";
        case "ja": case "zh": case "ko": case "vi": return "ja";
        default: return Array.IndexOf(Known, language) >= 0 ? language : "en";
      }
    }

    /// <summary>The category of <paramref name="n"/> under <paramref name="rule"/>.</summary>
    public static PluralCategory Select(string rule, long n) {
      long a = Math.Abs(n);
      long mod10 = a % 10, mod100 = a % 100;
      switch (rule) {
        case "fr":
          return a <= 1 ? PluralCategory.One : PluralCategory.Other;
        case "pl":
          if (a == 1)
            return PluralCategory.One;
          if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14))
            return PluralCategory.Few;
          return PluralCategory.Many;
        case "ru":
          if (mod10 == 1 && mod100 != 11)
            return PluralCategory.One;
          if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14))
            return PluralCategory.Few;
          return PluralCategory.Many;
        case "cs":
          if (a == 1)
            return PluralCategory.One;
          return a >= 2 && a <= 4 ? PluralCategory.Few : PluralCategory.Other;
        case "ja":
          return PluralCategory.Other;
        default:
          return a == 1 ? PluralCategory.One : PluralCategory.Other;
      }
    }

    /// <summary>The JSON name of a category ("one", "few"...).</summary>
    public static string Name(PluralCategory category) {
      switch (category) {
        case PluralCategory.Zero: return "zero";
        case PluralCategory.One: return "one";
        case PluralCategory.Two: return "two";
        case PluralCategory.Few: return "few";
        case PluralCategory.Many: return "many";
        default: return "other";
      }
    }

    public static bool TryParse(string name, out PluralCategory category) {
      switch (name) {
        case "zero": category = PluralCategory.Zero; return true;
        case "one": category = PluralCategory.One; return true;
        case "two": category = PluralCategory.Two; return true;
        case "few": category = PluralCategory.Few; return true;
        case "many": category = PluralCategory.Many; return true;
        case "other": category = PluralCategory.Other; return true;
        default: category = PluralCategory.Other; return false;
      }
    }
  }
}
