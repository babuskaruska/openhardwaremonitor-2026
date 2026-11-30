/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.Hardware.Remote {

  /// <summary>
  /// The web dashboard's texts in the app's language (GET /i18n.json): the
  /// English texts the page uses, found in its files with the same patterns
  /// as tools/i18n/i18n.py (t('...'), tf('...'), tn(n, 'one', 'other') and
  /// data-i18n*="..."), and their translations in a catalog.
  /// </summary>
  public static class WebLanguage {

    private static readonly Regex Call = new Regex(
      @"\bt[f]?\(\s*(['""])((?:\\.|(?!\1).)*)\1", RegexOptions.CultureInvariant);
    private static readonly Regex PluralCall = new Regex(
      @"\btn\(\s*[^,()]*(?:\([^()]*\)[^,()]*)*,\s*(['""])((?:\\.|(?!\1).)*)\1\s*,\s*(['""])((?:\\.|(?!\3).)*)\3",
      RegexOptions.CultureInvariant);
    private static readonly Regex Attribute = new Regex(
      @"data-i18n(?:-[a-z]+)*=(['""])(.*?)\1", RegexOptions.CultureInvariant);

    /// <summary>The English texts (keys) used in the given page sources, in order of appearance, without repeats.</summary>
    public static IReadOnlyList<string> ScanKeys(IEnumerable<string> sources) {
      var keys = new List<string>();
      var seen = new HashSet<string>(StringComparer.Ordinal);
      void Add(string key) {
        if (key.Length > 0 && seen.Add(key))
          keys.Add(key);
      }
      foreach (string source in sources) {
        if (source == null)
          continue;
        foreach (Match m in Call.Matches(source))
          Add(Unescape(m.Groups[2].Value));
        foreach (Match m in PluralCall.Matches(source))
          Add(Unescape(m.Groups[4].Value));
        foreach (Match m in Attribute.Matches(source))
          Add(m.Groups[2].Value);
      }
      return keys;
    }

    private static string Unescape(string text) {
      return text.Replace("\\'", "'").Replace("\\\"", "\"");
    }

    /// <summary>
    /// The document for <paramref name="catalog"/>: only translated keys
    /// among <paramref name="keys"/>, plural entries as objects of forms.
    /// English has no strings and no culture (the page uses the browser's).
    /// </summary>
    public static byte[] BuildDocument(Catalog catalog, IEnumerable<string> keys) {
      using var stream = new MemoryStream();
      using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)
      })) {
        json.WriteStartObject();
        json.WriteString("language", catalog.Id);
        json.WriteString("culture", catalog.IsSource ? "" : catalog.CultureName);
        json.WriteString("plural", catalog.PluralRule);
        json.WriteStartObject("strings");
        if (!catalog.IsSource) {
          foreach (string key in keys) {
            IReadOnlyList<KeyValuePair<string, string>>? forms = catalog.PluralForms(key);
            if (forms != null) {
              json.WriteStartObject(key);
              foreach (KeyValuePair<string, string> form in forms)
                json.WriteString(form.Key, form.Value);
              json.WriteEndObject();
            } else if (catalog.Contains(key)) {
              string value = catalog.Get(key);
              if (!string.Equals(value, key, StringComparison.Ordinal))
                json.WriteString(key, value);
            }
          }
        }
        json.WriteEndObject();
        json.WriteEndObject();
      }
      return stream.ToArray();
    }

    /// <summary>Reads a UTF-8 page file (a leading byte order mark is skipped).</summary>
    public static string ReadSource(Stream stream) {
      using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
      return reader.ReadToEnd();
    }
  }
}
