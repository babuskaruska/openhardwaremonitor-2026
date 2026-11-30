/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace OpenHardwareMonitor.Localization {

  /// <summary>
  /// One language: the translations of the English source texts, frozen once
  /// loaded. The key of every entry is the English text itself, so a missing
  /// entry simply shows the English text. See docs/translation.md.
  /// </summary>
  public sealed class Catalog {

    /// <summary>English: the source language, which needs no catalog.</summary>
    public static readonly Catalog English = new Catalog("en", "English", "English", "en-US", "en",
      Array.Empty<string>(), FrozenDictionary<string, string>.Empty, FrozenDictionary<string, string?[]>.Empty,
      Array.Empty<string>());

    private readonly FrozenDictionary<string, string> strings;
    private readonly FrozenDictionary<string, string?[]> plurals;

    private Catalog(string id, string name, string nativeName, string culture, string plural,
      string[] translators, FrozenDictionary<string, string> strings, FrozenDictionary<string, string?[]> plurals,
      string[] problems) {
      Id = id;
      Name = name;
      NativeName = nativeName;
      CultureName = culture;
      PluralRule = plural;
      Translators = translators;
      this.strings = strings;
      this.plurals = plurals;
      Problems = problems;
      IsSource = id == "en";
      CultureInfo c;
      try {
        c = CultureInfo.GetCultureInfo(culture);
      } catch (CultureNotFoundException) {
        c = CultureInfo.InvariantCulture;
      }
      Culture = c;
    }

    /// <summary>The language code, for example "et" (also the file name, et.json).</summary>
    public string Id { get; }
    /// <summary>The language's English name, for example "Estonian".</summary>
    public string Name { get; }
    /// <summary>The language's own name, shown in the language list, for example "Eesti".</summary>
    public string NativeName { get; }
    /// <summary>The culture for numbers and dates, for example "et-EE".</summary>
    public string CultureName { get; }
    public CultureInfo Culture { get; }
    /// <summary>The plural rule id (see <see cref="PluralRules"/>).</summary>
    public string PluralRule { get; }
    public IReadOnlyList<string> Translators { get; }
    /// <summary>Whether this is English, the source language.</summary>
    public bool IsSource { get; }
    /// <summary>Entries that were left out while loading, and why (duplicates, placeholders).</summary>
    public IReadOnlyList<string> Problems { get; }

    public int Count => strings.Count + plurals.Count;
    public IEnumerable<string> Keys {
      get {
        foreach (string k in strings.Keys)
          yield return k;
        foreach (string k in plurals.Keys)
          yield return k;
      }
    }

    /// <summary>The translation of <paramref name="english"/>, or the English text itself.</summary>
    public string Get(string english) {
      if (english == null)
        return english!;
      return strings.TryGetValue(english, out string? value) ? value : english;
    }

    public bool Contains(string english) => strings.ContainsKey(english) || plurals.ContainsKey(english);

    /// <summary>
    /// The plural form for <paramref name="n"/>: the catalog's form for its
    /// category, else its "other" form, else the English one or other.
    /// The key is the English "other" form.
    /// </summary>
    public string Plural(long n, string one, string other) {
      if (!IsSource && plurals.TryGetValue(other, out string?[]? forms)) {
        string? form = forms[(int)PluralRules.Select(PluralRule, n)] ?? forms[(int)PluralCategory.Other];
        if (form != null)
          return form;
      }
      return n == 1 || n == -1 ? one : other;
    }

    /// <summary>
    /// The translated plural forms of the English "other" form
    /// <paramref name="other"/> by category name ("one", "few"...), or null
    /// when it has none (the web dashboard picks the form itself).
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>>? PluralForms(string other) {
      if (IsSource || other == null || !plurals.TryGetValue(other, out string?[]? forms))
        return null;
      var list = new List<KeyValuePair<string, string>>();
      for (int i = 0; i < forms.Length; i++)
        if (forms[i] != null)
          list.Add(new KeyValuePair<string, string>(PluralRules.Name((PluralCategory)i), forms[i]!));
      return list;
    }

    // ---- loading ------------------------------------------------------------------------

    /// <summary>
    /// Reads a catalog file. Entries whose placeholders do not match the
    /// English text are left out (they would throw when formatted), as are
    /// repeated keys; each is listed in <see cref="Problems"/>.
    /// </summary>
    public static Catalog Load(Stream stream) {
      byte[] data;
      using (var ms = new MemoryStream()) {
        stream.CopyTo(ms);
        data = ms.ToArray();
      }
      return Load(data);
    }

    public static Catalog Load(byte[] utf8) {
      var problems = new List<string>();
      var strings = new Dictionary<string, string>(StringComparer.Ordinal);
      var plurals = new Dictionary<string, string?[]>(StringComparer.Ordinal);
      string id = "", name = "", nativeName = "", culture = "", plural = "";
      var translators = new List<string>();

      var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
      ReadOnlySpan<byte> span = utf8;
      if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF)
        span = span.Slice(3);
      using (JsonDocument doc = JsonDocument.Parse(span.ToArray(), options)) {
        JsonElement root = doc.RootElement;
        foreach (JsonProperty p in root.EnumerateObject()) {
          switch (p.Name) {
            case "language": id = p.Value.GetString() ?? ""; break;
            case "name": name = p.Value.GetString() ?? ""; break;
            case "nativeName": nativeName = p.Value.GetString() ?? ""; break;
            case "culture": culture = p.Value.GetString() ?? ""; break;
            case "plural": plural = p.Value.GetString() ?? ""; break;
            case "translators":
              if (p.Value.ValueKind == JsonValueKind.Array)
                foreach (JsonElement t in p.Value.EnumerateArray())
                  if (t.ValueKind == JsonValueKind.String)
                    translators.Add(t.GetString()!);
              break;
            case "strings":
              ReadStrings(p.Value, strings, plurals, problems);
              break;
          }
        }
      }
      if (id.Length == 0)
        throw new FormatException("The catalog has no \"language\".");
      if (plural.Length == 0)
        plural = PluralRules.ForLanguage(id);
      if (culture.Length == 0)
        culture = id;
      return new Catalog(id, name.Length > 0 ? name : id, nativeName.Length > 0 ? nativeName : name, culture, plural,
        translators.ToArray(), strings.ToFrozenDictionary(StringComparer.Ordinal),
        plurals.ToFrozenDictionary(StringComparer.Ordinal), problems.ToArray());
    }

    private static void ReadStrings(JsonElement element, Dictionary<string, string> strings,
      Dictionary<string, string?[]> plurals, List<string> problems) {
      if (element.ValueKind != JsonValueKind.Object)
        return;
      foreach (JsonProperty p in element.EnumerateObject()) {
        string key = p.Name;
        if (strings.ContainsKey(key) || plurals.ContainsKey(key)) {
          problems.Add("Repeated key: " + key);
          continue;
        }
        if (p.Value.ValueKind == JsonValueKind.String) {
          string value = p.Value.GetString()!;
          // An empty value means "not translated yet" (the template's way).
          if (value.Length == 0)
            continue;
          if (!Placeholders.Same(key, value)) {
            problems.Add("Placeholders differ: " + key);
            continue;
          }
          strings[key] = value;
        } else if (p.Value.ValueKind == JsonValueKind.Object) {
          var forms = new string?[6];
          bool any = false, ok = true;
          foreach (JsonProperty f in p.Value.EnumerateObject()) {
            if (!PluralRules.TryParse(f.Name, out PluralCategory category) || f.Value.ValueKind != JsonValueKind.String) {
              problems.Add("Unknown plural form \"" + f.Name + "\": " + key);
              ok = false;
              break;
            }
            string form = f.Value.GetString()!;
            if (form.Length == 0)
              continue;
            // A form may leave out the number ("one fan"), but must not add
            // placeholders the English text does not have.
            if (!Placeholders.SubsetOf(form, key)) {
              problems.Add("Placeholders differ in \"" + f.Name + "\": " + key);
              ok = false;
              break;
            }
            forms[(int)category] = form;
            any = true;
          }
          if (ok && any)
            plurals[key] = forms;
        } else {
          problems.Add("Not a text: " + key);
        }
      }
    }
  }

  /// <summary>The {0}, {1:0.0}... placeholders of a composite format string.</summary>
  public static class Placeholders {

    /// <summary>The placeholder indexes in <paramref name="format"/>, sorted, without repeats. Null when the braces do not balance.</summary>
    public static SortedSet<int>? Indexes(string format) {
      var set = new SortedSet<int>();
      for (int i = 0; i < format.Length; i++) {
        char c = format[i];
        if (c == '{') {
          if (i + 1 < format.Length && format[i + 1] == '{') {
            i++;
            continue;
          }
          int end = format.IndexOf('}', i);
          if (end < 0)
            return null;
          int n = 0, j = i + 1;
          bool digits = false;
          while (j < end && format[j] >= '0' && format[j] <= '9') {
            n = n * 10 + (format[j] - '0');
            j++;
            digits = true;
          }
          if (!digits)
            return null;
          set.Add(n);
          i = end;
        } else if (c == '}') {
          if (i + 1 < format.Length && format[i + 1] == '}') {
            i++;
            continue;
          }
          return null;
        }
      }
      return set;
    }

    /// <summary>Whether both texts use the same placeholders. Texts without braces always match.</summary>
    public static bool Same(string english, string translation) {
      SortedSet<int>? a = Indexes(english);
      SortedSet<int>? b = Indexes(translation);
      if (a == null)
        // The English text is not a format (a literal brace): the translation only has to be text too.
        return b == null || b.Count == 0;
      return b != null && a.SetEquals(b);
    }

    public static bool SubsetOf(string translation, string english) {
      SortedSet<int>? a = Indexes(english);
      SortedSet<int>? b = Indexes(translation);
      if (a == null)
        return b == null || b.Count == 0;
      return b != null && b.IsSubsetOf(a);
    }

    /// <summary>"{0} {1}" for messages.</summary>
    public static string Describe(SortedSet<int>? set) {
      if (set == null)
        return "(unbalanced braces)";
      var sb = new StringBuilder();
      foreach (int i in set)
        sb.Append('{').Append(i.ToString(CultureInfo.InvariantCulture)).Append('}');
      return sb.ToString();
    }
  }
}
