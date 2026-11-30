/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System.Globalization;
using System.Text;

namespace OpenHardwareMonitor.Hardware.Remote {

  /// <summary>
  /// Makes a string from another PC safe to show: no control or format
  /// characters (so no bidirectional overrides that reverse a name, no zero
  /// width tricks, no line breaks), white space collapsed, and a length
  /// limit counted in visible characters, so a surrogate pair or an accent
  /// is never cut in half.
  /// </summary>
  public static class RemoteText {

    public static string Clean(string? value, int maxLength) {
      if (string.IsNullOrEmpty(value) || maxLength <= 0)
        return "";
      StringBuilder builder = new StringBuilder(System.Math.Min(value.Length, maxLength * 2));
      bool space = false;
      foreach (char c in value) {
        UnicodeCategory category = char.GetUnicodeCategory(c);
        if (char.IsWhiteSpace(c) || category == UnicodeCategory.Control) {
          space = builder.Length > 0;
          continue;
        }
        if (category == UnicodeCategory.Format || category == UnicodeCategory.PrivateUse ||
          category == UnicodeCategory.OtherNotAssigned)
          continue;
        // Surrogates are kept here; a lone half is dropped by the pass below.
        if (space) {
          builder.Append(' ');
          space = false;
        }
        builder.Append(c);
        if (builder.Length > maxLength * 4)
          break;   // enough to cut from
      }
      string text = DropLoneSurrogates(builder.ToString());

      StringInfo info = new StringInfo(text);
      if (info.LengthInTextElements <= maxLength)
        return text;
      return info.SubstringByTextElements(0, maxLength - 1).TrimEnd() + "…";
    }

    private static string DropLoneSurrogates(string text) {
      StringBuilder? result = null;
      for (int i = 0; i < text.Length; i++) {
        char c = text[i];
        bool ok;
        if (char.IsHighSurrogate(c))
          ok = i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
        else if (char.IsLowSurrogate(c))
          ok = i > 0 && char.IsHighSurrogate(text[i - 1]);
        else
          ok = true;
        if (!ok && result == null)
          result = new StringBuilder(text, 0, i, text.Length);
        if (ok)
          result?.Append(c);
      }
      return result?.ToString() ?? text;
    }
  }
}
