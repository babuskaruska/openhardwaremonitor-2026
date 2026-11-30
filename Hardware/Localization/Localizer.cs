/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Concurrent;
using System.Text;

namespace OpenHardwareMonitor.Localization {

  /// <summary>
  /// The translation calls, imported everywhere with a global "using static"
  /// (see the .csproj files), so code reads Tr("Fans") or
  /// TrF("{0} of {1}", a, b). The English text is the key; a text the
  /// language has no entry for stays English.
  /// <para>
  /// Tr and TrN only look up and never allocate. TrF looks up the format,
  /// keeps it parsed (one CompositeFormat per format text, kept for the
  /// process) and allocates only the result, like string.Format. Code that
  /// runs on every sensor tick keeps the looked-up format in a field.
  /// </para>
  /// <para>
  /// Not for machine output: settings keys, the API, logs, MQTT and
  /// Prometheus ids, exported data and file names stay English.
  /// </para>
  /// </summary>
  public static class Localizer {

    private static readonly ConcurrentDictionary<string, CompositeFormat> formats =
      new ConcurrentDictionary<string, CompositeFormat>(StringComparer.Ordinal);

    /// <summary>The text in the current language.</summary>
    public static string Tr(string english) {
      Catalog c = Translations.Current;
      return c.IsSource ? english : c.Get(english);
    }

    /// <summary>
    /// The text in the current language, when one English text needs two
    /// translations ("Load" the noun and "Load" the verb). The catalog key
    /// is "context|text"; without an entry it is the English text.
    /// </summary>
    public static string TrC(string context, string english) {
      Catalog c = Translations.Current;
      if (c.IsSource)
        return english;
      string key = context + "|" + english;
      string value = c.Get(key);
      return ReferenceEquals(value, key) ? c.Get(english) : value;
    }

    /// <summary>
    /// The plural form for <paramref name="n"/> with {0} replaced by n:
    /// TrN(3, "{0} fan", "{0} fans"). The key is the English "other" form;
    /// a catalog gives the forms its language needs (one, few, many, other).
    /// </summary>
    public static string TrN(long n, string one, string other) {
      string form = Translations.Current.Plural(n, one, other);
      return form.IndexOf('{') < 0 ? form : string.Format(Translations.Culture, Parsed(form), n);
    }

    /// <summary>The plural format for <paramref name="n"/>, not yet formatted (no allocation).</summary>
    public static string TrNFormat(long n, string one, string other) => Translations.Current.Plural(n, one, other);

    public static string TrF<T0>(string format, T0 arg0) =>
      string.Format(Translations.Culture, Parsed(Tr(format)), arg0);

    public static string TrF<T0, T1>(string format, T0 arg0, T1 arg1) =>
      string.Format(Translations.Culture, Parsed(Tr(format)), arg0, arg1);

    public static string TrF<T0, T1, T2>(string format, T0 arg0, T1 arg1, T2 arg2) =>
      string.Format(Translations.Culture, Parsed(Tr(format)), arg0, arg1, arg2);

    public static string TrF(string format, params object?[] args) =>
      string.Format(Translations.Culture, Parsed(Tr(format)), args);

    /// <summary>
    /// A format, parsed once. A format that does not parse is shown as
    /// text rather than thrown (the catalogs are checked when loaded, so
    /// this is only a last resort).
    /// </summary>
    internal static CompositeFormat Parsed(string format) {
      if (formats.TryGetValue(format, out CompositeFormat? parsed))
        return parsed;
      try {
        parsed = CompositeFormat.Parse(format);
      } catch (FormatException) {
        parsed = CompositeFormat.Parse(format.Replace("{", "{{").Replace("}", "}}"));
      }
      // Bounded by the format texts in the program; a dynamic format would grow it.
      if (formats.Count < 20000)
        formats.TryAdd(format, parsed);
      return parsed;
    }
  }
}
