/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using OpenHardwareMonitor.Hardware.Stress;
using OpenHardwareMonitor.Localization;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The translation layer: catalogs, fallback, plurals, culture and the
  /// shipped languages. Tests use <see cref="Translations.Scope"/>, which is
  /// per thread, so they never change the language of other tests.
  /// </summary>
  public class LocalizationTests {

    private static readonly string[] Shipped = { "et", "pl", "de" };

    private static Catalog Load(string json) => Catalog.Load(Encoding.UTF8.GetBytes(json));

    private static Catalog Shipping(string id) {
      Catalog? c = Translations.Get(id);
      Assert.NotNull(c);
      return c!;
    }

    // ---- loading and fallback ------------------------------------------------------------

    [Fact]
    public void EnglishIsTheDefaultAndNeedsNoCatalog() {
      Assert.True(Translations.Chosen.IsSource);
      Assert.Same(Catalog.English, Translations.Get("en"));
      Assert.Equal("en", Translations.Available[0]);
      const string text = "A text nobody translated";
      Assert.Same(text, Tr(text));
    }

    [Fact]
    public void TheShippedLanguagesAreFoundInTheirOrder() {
      IReadOnlyList<string> ids = Translations.Available;
      Assert.Equal(new[] { "en", "et", "pl", "de" }, new[] { ids[0], ids[1], ids[2], ids[3] });
      Assert.Equal("Eesti", Shipping("et").NativeName);
      Assert.Equal("Polski", Shipping("pl").NativeName);
      Assert.Equal("Deutsch", Shipping("de").NativeName);
      Assert.Null(Translations.Get("xx"));
      Assert.DoesNotContain("en-template", ids);
    }

    [Fact]
    public void AMissingKeyShowsTheEnglishText() {
      Catalog c = Load("{\"language\":\"xx\",\"strings\":{\"Fans\":\"Ventilaatorid\"}}");
      Assert.Equal("Ventilaatorid", c.Get("Fans"));
      Assert.Equal("Temperatures", c.Get("Temperatures"));
      using (Translations.Scope(c)) {
        Assert.Equal("Ventilaatorid", Tr("Fans"));
        Assert.Equal("Not in the catalog", Tr("Not in the catalog"));
        Assert.Equal("3 of 4", TrF("{0} of {1}", 3, 4));
      }
      Assert.Equal("Fans", Tr("Fans"));
    }

    [Fact]
    public void EmptyValuesCountAsUntranslated() {
      Catalog c = Load("{\"language\":\"xx\",\"strings\":{\"Fans\":\"\"}}");
      Assert.False(c.Contains("Fans"));
      Assert.Equal("Fans", c.Get("Fans"));
    }

    [Fact]
    public void RepeatedKeysAndBrokenPlaceholdersAreLeftOutAndReported() {
      Catalog c = Load("{\"language\":\"xx\",\"strings\":{" +
        "\"Fans\":\"A\",\"Fans\":\"B\"," +
        "\"{0} of {1}\":\"{0} / {2}\"," +
        "\"Up to {0}\":\"Kuni {0\"," +
        "\"{0} fans\":{\"one\":\"{0} x\",\"other\":\"{0} {1} y\"}}}");
      Assert.Equal("A", c.Get("Fans"));
      Assert.Equal("{0} of {1}", c.Get("{0} of {1}"));
      Assert.Equal("Up to {0}", c.Get("Up to {0}"));
      Assert.Equal("5 fans", TrNWith(c, 5));
      Assert.Equal(4, c.Problems.Count);
      Assert.Contains(c.Problems, p => p.StartsWith("Repeated key", StringComparison.Ordinal));
    }

    private static string TrNWith(Catalog c, long n) {
      using (Translations.Scope(c))
        return TrN(n, "{0} fan", "{0} fans");
    }

    [Fact]
    public void ContextKeysFallBackToThePlainText() {
      Catalog c = Load("{\"language\":\"xx\",\"strings\":{\"Light\":\"Hele\",\"load|Light\":\"Kerge\"}}");
      using (Translations.Scope(c)) {
        Assert.Equal("Kerge", TrC("load", "Light"));
        Assert.Equal("Hele", TrC("theme", "Light"));
        Assert.Equal("Hele", Tr("Light"));
      }
      Assert.Equal("Light", TrC("load", "Light"));
    }

    [Fact]
    public void ScopesNestAndRestore() {
      Catalog a = Load("{\"language\":\"aa\",\"strings\":{\"Fans\":\"A\"}}");
      Catalog b = Load("{\"language\":\"bb\",\"strings\":{\"Fans\":\"B\"}}");
      using (Translations.Scope(a)) {
        using (Translations.Scope(b))
          Assert.Equal("B", Tr("Fans"));
        Assert.Equal("A", Tr("Fans"));
      }
      Assert.Equal("Fans", Tr("Fans"));
    }

    // ---- the shipped catalogs -------------------------------------------------------------

    [Theory]
    [InlineData("et")]
    [InlineData("pl")]
    [InlineData("de")]
    public void ShippedCatalogsLoadWithoutProblems(string id) {
      Catalog c = Shipping(id);
      Assert.Empty(c.Problems);
      Assert.True(c.Count > 4000, id + " has " + c.Count + " entries");
      Assert.Equal(id, c.Id);
      Assert.Equal(PluralRules.ForLanguage(id), c.PluralRule);
      Assert.Equal(id switch { "et" => "et-EE", "pl" => "pl-PL", _ => "de-DE" }, c.CultureName);
    }

    /// <summary>The repository's files, read again with a reader that sees repeats.</summary>
    [Theory]
    [InlineData("et")]
    [InlineData("pl")]
    [InlineData("de")]
    public void ShippedCatalogFilesHaveNoRepeatedKeysAndMatchingPlaceholders(string id) {
      string path = Path.Combine(RepositoryRoot(), "Resources", "Lang", id + ".json");
      byte[] bytes = File.ReadAllBytes(path);
      var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
      var seen = new HashSet<string>(StringComparer.Ordinal);
      int depth = 0;
      bool inStrings = false;
      string? key = null;
      while (reader.Read()) {
        switch (reader.TokenType) {
          case JsonTokenType.StartObject:
            depth++;
            break;
          case JsonTokenType.EndObject:
            depth--;
            if (depth == 1)
              inStrings = false;
            break;
          case JsonTokenType.PropertyName:
            if (depth == 1)
              inStrings = reader.GetString() == "strings";
            else if (depth == 2 && inStrings) {
              key = reader.GetString()!;
              Assert.True(seen.Add(key), "repeated key in " + id + ": " + key);
            }
            break;
          case JsonTokenType.String:
            if (depth == 2 && inStrings && key != null)
              Assert.True(Placeholders.Same(key, reader.GetString()!), id + ": placeholders differ for " + key);
            break;
        }
      }
      Assert.True(seen.Count > 4000);
    }

    [Theory]
    [InlineData("et")]
    [InlineData("pl")]
    [InlineData("de")]
    public void ShippedCatalogsCoverTheTemplate(string id) {
      string path = Path.Combine(RepositoryRoot(), "Resources", "Lang", "en-template.json");
      using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(path));
      Catalog c = Shipping(id);
      var missing = new List<string>();
      foreach (JsonProperty p in doc.RootElement.GetProperty("strings").EnumerateObject())
        if (!c.Contains(p.Name))
          missing.Add(p.Name);
      // A new text may land before its translation (it then shows in English);
      // the coverage tool lists them. A handful is fine, a large gap is not.
      Assert.True(missing.Count <= 50, id + " misses " + missing.Count + " texts, e.g. " +
        string.Join(" | ", missing.GetRange(0, Math.Min(5, missing.Count))));
    }

    [Fact]
    public void GlossaryTermsAreUsed() {
      Assert.Equal("Ventilaatorid", Shipping("et").Get("Fans"));
      Assert.Equal("Seaded", Shipping("et").Get("Settings"));
      Assert.Equal("Ülevaade", Shipping("et").Get("Overview"));
      Assert.Equal("Wentylatory", Shipping("pl").Get("Fans"));
      Assert.Equal("Ustawienia", Shipping("pl").Get("Settings"));
      Assert.Equal("Lüfter", Shipping("de").Get("Fans"));
      Assert.Equal("Einstellungen", Shipping("de").Get("Settings"));
    }

    private static string RepositoryRoot() {
      string? dir = AppContext.BaseDirectory;
      while (dir != null && !File.Exists(Path.Combine(dir, "OpenHardwareMonitor.slnx")))
        dir = Path.GetDirectoryName(dir);
      Assert.NotNull(dir);
      return dir!;
    }

    // ---- plurals --------------------------------------------------------------------------

    [Theory]
    [InlineData(0, PluralCategory.Many)]
    [InlineData(1, PluralCategory.One)]
    [InlineData(2, PluralCategory.Few)]
    [InlineData(4, PluralCategory.Few)]
    [InlineData(5, PluralCategory.Many)]
    [InlineData(11, PluralCategory.Many)]
    [InlineData(12, PluralCategory.Many)]
    [InlineData(14, PluralCategory.Many)]
    [InlineData(21, PluralCategory.Many)]
    [InlineData(22, PluralCategory.Few)]
    [InlineData(24, PluralCategory.Few)]
    [InlineData(112, PluralCategory.Many)]
    [InlineData(122, PluralCategory.Few)]
    public void PolishHasThreeForms(long n, PluralCategory expected) {
      Assert.Equal(expected, PluralRules.Select("pl", n));
    }

    [Theory]
    [InlineData("en", 1, PluralCategory.One)]
    [InlineData("en", 0, PluralCategory.Other)]
    [InlineData("en", 2, PluralCategory.Other)]
    [InlineData("fr", 0, PluralCategory.One)]
    [InlineData("ru", 21, PluralCategory.One)]
    [InlineData("ru", 11, PluralCategory.Many)]
    [InlineData("cs", 3, PluralCategory.Few)]
    [InlineData("ja", 1, PluralCategory.Other)]
    public void OtherRules(string rule, long n, PluralCategory expected) {
      Assert.Equal(expected, PluralRules.Select(rule, n));
    }

    [Fact]
    public void TrNPicksTheLanguagesForm() {
      Catalog pl = Load("{\"language\":\"pl\",\"plural\":\"pl\",\"culture\":\"pl-PL\",\"strings\":{" +
        "\"{0} fans\":{\"one\":\"{0} wentylator\",\"few\":\"{0} wentylatory\",\"many\":\"{0} wentylatorów\"}}}");
      using (Translations.Scope(pl)) {
        Assert.Equal("1 wentylator", TrN(1, "{0} fan", "{0} fans"));
        Assert.Equal("3 wentylatory", TrN(3, "{0} fan", "{0} fans"));
        Assert.Equal("5 wentylatorów", TrN(5, "{0} fan", "{0} fans"));
        Assert.Equal("13 wentylatorów", TrN(13, "{0} fan", "{0} fans"));
        Assert.Equal("23 wentylatory", TrN(23, "{0} fan", "{0} fans"));
      }
      Assert.Equal("1 fan", TrN(1, "{0} fan", "{0} fans"));
      Assert.Equal("2 fans", TrN(2, "{0} fan", "{0} fans"));
    }

    [Fact]
    public void ShippedPolishPluralsHaveAllThreeForms() {
      string path = Path.Combine(RepositoryRoot(), "Resources", "Lang", "pl.json");
      using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(path));
      int plurals = 0;
      foreach (JsonProperty p in doc.RootElement.GetProperty("strings").EnumerateObject()) {
        if (p.Value.ValueKind != JsonValueKind.Object)
          continue;
        plurals++;
        foreach (string form in new[] { "one", "few", "many" })
          Assert.True(p.Value.TryGetProperty(form, out _), "pl " + p.Name + " has no " + form);
      }
      Assert.True(plurals > 100);
    }

    // ---- culture ---------------------------------------------------------------------------

    [Fact]
    public void NumbersAndDatesFollowTheLanguage() {
      var day = new DateTime(2026, 11, 30, 12, 0, 0);
      using (Translations.Scope(Shipping("et"))) {
        Assert.Equal("1,5 W", TrF("{0:0.0} W", 1.5));
        Assert.Equal("30. nov 2026", day.ToString("d. MMM yyyy", Translations.Culture));
      }
      using (Translations.Scope(Shipping("de")))
        Assert.Equal("1.234,5", TrF("{0:N1}", 1234.5));
      using (Translations.Scope(Shipping("pl")))
        Assert.Equal("30 listopada 2026", day.ToString("d MMMM yyyy", Translations.Culture));
    }

    [Fact]
    public void MachineOutputUnderAnEnglishScopeIsInvariant() {
      // English chosen (the test process): the culture is the system's, as before.
      using (Translations.Scope(Catalog.English))
        Assert.Equal(CultureInfo.CurrentCulture, Translations.Culture);
    }

    // ---- the language setting --------------------------------------------------------------

    [Fact]
    public void TheSettingDefaultsToEnglishAndNamesALanguageCode() {
      Assert.Equal("language", Translations.SettingKey);
      var settings = new PersistentSettings();
      Assert.Equal("en", settings.GetValue(Translations.SettingKey, "en"));
      settings.SetValue(Translations.SettingKey, "pl");
      Assert.Same(Translations.Get("pl"), Translations.Get(settings.GetValue(Translations.SettingKey, "en")));
    }

    [Theory]
    [InlineData("et-EE", "et")]
    [InlineData("pl-PL", "pl")]
    [InlineData("de-AT", "de")]
    [InlineData("en-US", null)]
    [InlineData("fr-FR", null)]
    public void TheWindowsLanguageHintOnlyOffersShippedLanguages(string culture, string? expected) {
      Assert.Equal(expected, Translations.WindowsLanguage(CultureInfo.GetCultureInfo(culture)));
    }

    // ---- no allocations on the tick paths ----------------------------------------------------

    [Fact]
    public void LookupsDoNotAllocate() {
      Catalog et = Shipping("et");
      string format = TrNFormat(5, "{0} fan", "{0} fans");
      using (Translations.Scope(et)) {
        // Warm up (the first call may JIT).
        for (int i = 0; i < 100; i++) {
          Tr("Fans");
          Tr("Not in the catalog");
          TrNFormat(i, "{0} sensor", "{0} sensors");
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        int total = 0;
        for (int i = 0; i < 10000; i++) {
          total += Tr("Fans").Length;
          total += Tr("Not in the catalog").Length;
          total += TrNFormat(i, "{0} sensor", "{0} sensors").Length;
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(total > 0);
        Assert.Equal(0, allocated);
      }
      Assert.NotNull(format);
    }

    [Fact]
    public void FormatsAreParsedOncePerText() {
      using (Translations.Scope(Shipping("de"))) {
        TrF("{0} of {1}", 1, 2);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
          TrF("{0} of {1}", 1, 2);
        long perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / 1000;
        // Only the result string (and the formatted numbers), never a new parse.
        Assert.True(perCall < 200, perCall + " bytes per call");
      }
    }

    // ---- certificates ------------------------------------------------------------------------

    [Fact]
    public void ACertificatePageInAnotherLanguageVerifiesAndKeepsItsChecksum() {
      StressCertificate c = StressCertificateTests.Sample();
      string english = StressCertificates.Html(c, Catalog.English);
      string estonian = StressCertificates.Html(c, Shipping("et"));
      Assert.Contains("<html lang=\"en\">", english);
      Assert.Contains("<html lang=\"et\">", estonian);
      Assert.Contains(Shipping("et").Get("Stability certificate"), estonian);
      Assert.NotEqual(english, estonian);
      // The data (and so the checksum) is the same whatever the labels say.
      Assert.Contains(c.Checksum, estonian);
      Assert.Equal(StressCertificates.Checksum(c), c.Checksum);

      string folder = Path.Combine(Path.GetTempPath(), "ohm-i18n-tests", Guid.NewGuid().ToString("N"));
      try {
        Directory.CreateDirectory(folder);
        string page = Path.Combine(folder, "et.html");
        File.WriteAllText(page, estonian, new UTF8Encoding(false));
        Assert.True(StressCertificates.VerifyFile(page));
        // Checked while the app runs in English: still the language of the page.
        File.WriteAllText(page, estonian.Replace("<td>88 °C</td>", "<td>68 °C</td>"), new UTF8Encoding(false));
        Assert.False(StressCertificates.VerifyFile(page));
        File.WriteAllText(page, english, new UTF8Encoding(false));
        Assert.True(StressCertificates.VerifyFile(page));
        // A page claiming a language there is no catalog for cannot be checked.
        File.WriteAllText(page, english.Replace("<html lang=\"en\">", "<html lang=\"xx\">"), new UTF8Encoding(false));
        Assert.False(StressCertificates.VerifyFile(page));
      } finally {
        if (Directory.Exists(folder))
          Directory.Delete(folder, true);
      }
    }
  }
}
