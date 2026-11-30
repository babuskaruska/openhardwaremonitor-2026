/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OpenHardwareMonitor.Hardware.Remote;
using OpenHardwareMonitor.Localization;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The web dashboard's texts (GET /i18n.json, Hardware/Remote/WebLanguage.cs):
  /// the keys found in the page files and the document built from a catalog.
  /// </summary>
  public class WebLanguageTests {

    private static string WebRoot() {
      string? root = AppContext.BaseDirectory;
      while (root != null && !File.Exists(Path.Combine(root, "OpenHardwareMonitor.slnx")))
        root = Path.GetDirectoryName(root);
      Assert.NotNull(root);
      return Path.Combine(root!, "Resources", "Web");
    }

    private static IReadOnlyList<string> RealKeys() {
      string web = WebRoot();
      return WebLanguage.ScanKeys(WebAssets.Files
        .Where(f => f.EndsWith(".js", StringComparison.Ordinal) || f.EndsWith(".html", StringComparison.Ordinal))
        .Select(f => File.ReadAllText(Path.Combine(web, f), Encoding.UTF8)));
    }

    [Fact]
    public void KeysAreFoundInCallsAndAttributes() {
      string js = "x = t('Good'); y = tf(\"{0} so far\", c); z = tn(list.length, '{0} sensor', '{0} sensors');\n" +
        "w = tn(Math.round(n / 60), '{0} hour', '{0} hours'); v = t('It\\'s here'); u = View.t('Dotted');\n" +
        "s.split('+'); s.at('no'); get('nope'); t(variable); tx('nope'); const tn2 = 1;";
      string html = "<p data-i18n=\"Static text\">Static text</p><i data-i18n-title='A title' " +
        "data-i18n-aria-label=\"A label\" data-i18n-placeholder=\"Find\"></i><p data-i18n=\"Good\">Good</p>";
      IReadOnlyList<string> keys = WebLanguage.ScanKeys(new[] { js, html });
      Assert.Equal(new[] { "Good", "{0} so far", "It's here", "Dotted", "{0} sensors", "{0} hours",
        "Static text", "A title", "A label", "Find" }, keys);
    }

    [Fact]
    public void ThePageFilesUseTheirTexts() {
      IReadOnlyList<string> keys = RealKeys();
      Assert.True(keys.Count > 80, keys.Count.ToString());
      Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
      foreach (string key in new[] { "Temperatures", "Fans", "Auto", "Dark", "Light", "{0} sensors", "{0} drives",
        "Pair with this PC", "Refresh interval", "Switch temperature unit", "Filter sensors", "Good",
        "Estimated from the parts", "{0} min ago", "Live · updated {0}", "None. Alerts raised on the PC show here." })
        Assert.Contains(key, keys);
      // tn's "one" form is not a key; the "other" form is.
      Assert.DoesNotContain("{0} sensor", keys);
    }

    [Fact]
    public void EveryStaticTextIsItsOwnKey() {
      // data-i18n="X">X<: the attribute must be the element's English text,
      // or the page would show something else before and after translation.
      string html = File.ReadAllText(Path.Combine(WebRoot(), "index.html"), Encoding.UTF8);
      MatchCollection matches = Regex.Matches(html, "data-i18n=\"(?<key>[^\"]*)\"[^>]*>(?<text>[^<]*)<");
      Assert.True(matches.Count > 20, matches.Count.ToString());
      foreach (Match m in matches)
        Assert.Equal(m.Groups["key"].Value, WebUtility.HtmlDecode(m.Groups["text"].Value));
      foreach (string attribute in new[] { "title", "aria-label", "placeholder" }) {
        foreach (Match m in Regex.Matches(html, "<[^>]*\\sdata-i18n-" + attribute + "=\"(?<key>[^\"]*)\"[^>]*>")) {
          Match own = Regex.Match(m.Value, "\\s" + attribute + "=\"(?<value>[^\"]*)\"");
          Assert.True(own.Success, m.Value);
          Assert.Equal(m.Groups["key"].Value, WebUtility.HtmlDecode(own.Groups["value"].Value));
        }
      }
    }

    [Fact]
    public void EnglishHasNoStrings() {
      using JsonDocument doc = JsonDocument.Parse(WebLanguage.BuildDocument(Catalog.English, RealKeys()));
      JsonElement root = doc.RootElement;
      Assert.Equal("en", root.GetProperty("language").GetString());
      Assert.Equal("", root.GetProperty("culture").GetString());
      Assert.Equal("en", root.GetProperty("plural").GetString());
      Assert.Empty(root.GetProperty("strings").EnumerateObject());
    }

    [Fact]
    public void ATranslationHasOnlyThePageKeysWithPluralsAsObjects() {
      const string json = """
        {
          "language": "pl", "name": "Polish", "nativeName": "Polski", "culture": "pl-PL", "plural": "pl",
          "strings": {
            "Good": "Dobrze",
            "Fans": "Wentylatory",
            "Not on the page": "Nie na stronie",
            "Watch": "",
            "{0} sensors": { "one": "{0} czujnik", "few": "{0} czujniki", "many": "{0} czujników", "other": "" },
            "Live · updated {0}": "Na żywo · {0} <b>&"
          }
        }
        """;
      Catalog polish = Catalog.Load(Encoding.UTF8.GetBytes(json));
      byte[] body = WebLanguage.BuildDocument(polish, new[] { "Good", "Fans", "Watch", "{0} sensors", "Live · updated {0}", "Auto" });
      using JsonDocument doc = JsonDocument.Parse(body);
      JsonElement root = doc.RootElement;
      Assert.Equal("pl", root.GetProperty("language").GetString());
      Assert.Equal("pl-PL", root.GetProperty("culture").GetString());
      Assert.Equal("pl", root.GetProperty("plural").GetString());
      JsonElement strings = root.GetProperty("strings");
      Assert.Equal(new[] { "Good", "Fans", "{0} sensors", "Live · updated {0}" },
        strings.EnumerateObject().Select(p => p.Name).ToArray());
      Assert.Equal("Dobrze", strings.GetProperty("Good").GetString());
      Assert.Equal("Na żywo · {0} <b>&", strings.GetProperty("Live · updated {0}").GetString());
      JsonElement plural = strings.GetProperty("{0} sensors");
      Assert.Equal(JsonValueKind.Object, plural.ValueKind);
      Assert.Equal(new[] { "one", "few", "many" }, plural.EnumerateObject().Select(p => p.Name).ToArray());
      Assert.Equal("{0} czujników", plural.GetProperty("many").GetString());
      // Letters stay readable; markup characters are escaped.
      string text = Encoding.UTF8.GetString(body);
      Assert.Contains("żywo", text);
      Assert.DoesNotContain("<b>", text);
    }

    [Fact]
    public void TheTextsLoadWithoutTheTokenAndAreRevalidated() {
      Assert.True(WebAssets.IsShellFile(WebAssets.LanguagePath));
      Assert.False(WebAssets.IsShellFile("I18N.JSON"));
      Assert.DoesNotContain(WebAssets.LanguagePath, WebAssets.Files);
    }
  }
}
