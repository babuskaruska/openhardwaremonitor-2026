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
using System.IO;
using System.Reflection;
using System.Threading;

namespace OpenHardwareMonitor.Localization {

  /// <summary>
  /// The language of the interface. English is the source and the default;
  /// every other language is a JSON catalog embedded from Resources/Lang
  /// (any xx.json there is picked up automatically). The language is chosen
  /// under Settings › General and applies from the next start, so it is set
  /// once in Program before any window exists and then never changes.
  /// </summary>
  public static class Translations {

    /// <summary>The settings key (Settings › General › Language): a language code, "en" by default.</summary>
    public const string SettingKey = "language";
    /// <summary>Set once the hint offering the Windows language has been shown.</summary>
    public const string HintShownKey = "languageHintShown";

    private const string ResourcePrefix = "OpenHardwareMonitor.Lang.";
    private const string ResourceSuffix = ".json";

    // The display order of the bundled languages; others follow by native name.
    private static readonly string[] Preferred = { "en", "et", "pl", "de" };

    private static volatile Catalog current = Catalog.English;
    [ThreadStatic] private static Catalog? scoped;

    private static readonly object gate = new object();
    private static readonly Dictionary<string, Catalog> loaded = new Dictionary<string, Catalog>(StringComparer.OrdinalIgnoreCase);
    private static string[]? ids;

    /// <summary>The language in use: a scoped one on this thread (<see cref="Scope"/>), else the chosen one.</summary>
    public static Catalog Current => scoped ?? current;

    /// <summary>The language chosen for the process (not a scoped one).</summary>
    public static Catalog Chosen => current;

    /// <summary>
    /// The culture for numbers and dates: the language's culture, except
    /// for English, which keeps the Windows format settings as before.
    /// </summary>
    public static CultureInfo Culture {
      get {
        Catalog? s = scoped;
        Catalog c = s ?? current;
        if (!c.IsSource)
          return c.Culture;
        // English for machine output (a scope) while another language is
        // chosen: the invariant culture, not the language's decimal comma.
        return s != null && !current.IsSource ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture;
      }
    }

    /// <summary>The codes of every language there is a catalog for, English first.</summary>
    public static IReadOnlyList<string> Available {
      get {
        string[]? list = ids;
        if (list != null)
          return list;
        var found = new List<string> { "en" };
        foreach (string name in typeof(Translations).Assembly.GetManifestResourceNames()) {
          if (!name.StartsWith(ResourcePrefix, StringComparison.Ordinal) ||
            !name.EndsWith(ResourceSuffix, StringComparison.Ordinal))
            continue;
          string id = name.Substring(ResourcePrefix.Length, name.Length - ResourcePrefix.Length - ResourceSuffix.Length);
          if (id.Length == 0 || id.Contains("template", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(id, "en", StringComparison.OrdinalIgnoreCase) || found.Contains(id))
            continue;
          found.Add(id);
        }
        found.Sort((a, b) => {
          int ia = Array.IndexOf(Preferred, a), ib = Array.IndexOf(Preferred, b);
          if (ia >= 0 || ib >= 0)
            return (ia < 0 ? int.MaxValue : ia).CompareTo(ib < 0 ? int.MaxValue : ib);
          return string.Compare(Get(a)?.NativeName ?? a, Get(b)?.NativeName ?? b, StringComparison.CurrentCultureIgnoreCase);
        });
        list = found.ToArray();
        ids = list;
        return list;
      }
    }

    /// <summary>The catalog for a language code, loaded once; null when there is none or it cannot be read.</summary>
    public static Catalog? Get(string id) {
      if (string.IsNullOrEmpty(id))
        return null;
      if (string.Equals(id, "en", StringComparison.OrdinalIgnoreCase))
        return Catalog.English;
      lock (gate) {
        if (loaded.TryGetValue(id, out Catalog? cached))
          return cached;
        Catalog? catalog = null;
        Assembly assembly = typeof(Translations).Assembly;
        try {
          using (Stream? stream = assembly.GetManifestResourceStream(ResourcePrefix + id + ResourceSuffix)) {
            if (stream != null)
              catalog = Catalog.Load(stream);
          }
        } catch (Exception ex) when (ex is FormatException || ex is System.Text.Json.JsonException || ex is IOException) {
          catalog = null;
        }
        if (catalog != null)
          loaded[id] = catalog;
        return catalog;
      }
    }

    /// <summary>
    /// Uses a language for the whole process from now on, and its culture for
    /// numbers and dates on new threads and this one (English keeps the
    /// Windows culture). An unknown code means English. Returns the catalog used.
    /// </summary>
    public static Catalog Use(string? id) {
      Catalog catalog = Get(id ?? "en") ?? Catalog.English;
      current = catalog;
      if (!catalog.IsSource) {
        CultureInfo.DefaultThreadCurrentCulture = catalog.Culture;
        CultureInfo.DefaultThreadCurrentUICulture = catalog.Culture;
        Thread.CurrentThread.CurrentCulture = catalog.Culture;
        Thread.CurrentThread.CurrentUICulture = catalog.Culture;
      }
      return catalog;
    }

    /// <summary>Back to English without touching the culture (tests).</summary>
    internal static void Reset() {
      current = Catalog.English;
    }

    /// <summary>
    /// Uses <paramref name="catalog"/> on this thread until disposed, for
    /// output that has its own language (a certificate checked in the
    /// language it was written in). Nested scopes restore the outer one.
    /// </summary>
    public static IDisposable Scope(Catalog catalog) {
      var s = new ScopeHandle(scoped);
      scoped = catalog;
      return s;
    }

    private sealed class ScopeHandle : IDisposable {
      private readonly Catalog? previous;
      private bool done;
      public ScopeHandle(Catalog? previous) { this.previous = previous; }
      public void Dispose() {
        if (done)
          return;
        done = true;
        scoped = previous;
      }
    }

    /// <summary>
    /// The language matching Windows' display language when a catalog exists
    /// for it and it is not English; else null. Used for the one-time hint.
    /// </summary>
    public static string? WindowsLanguage(CultureInfo? ui = null) {
      ui ??= CultureInfo.InstalledUICulture;
      string two = ui.TwoLetterISOLanguageName;
      if (string.Equals(two, "en", StringComparison.OrdinalIgnoreCase))
        return null;
      foreach (string id in Available)
        if (string.Equals(id, two, StringComparison.OrdinalIgnoreCase) ||
          string.Equals(id, ui.Name, StringComparison.OrdinalIgnoreCase))
          return id;
      return null;
    }
  }
}
