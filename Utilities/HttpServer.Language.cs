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
using System.Net;
using OpenHardwareMonitor.Hardware.Remote;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.Utilities {

  /// <summary>
  /// GET /i18n.json: the dashboard's texts in the language chosen in the
  /// app (WebLanguage). The language is fixed for the session, so the
  /// document is built once; it holds no readings and loads without the
  /// token, like the page shell.
  /// </summary>
  public partial class HttpServer {

    private static readonly object languageGate = new object();
    private static IReadOnlyList<string>? webKeys;
    private static string? languageId;
    private static byte[]? languageBody;

    /// <summary>The English texts the embedded page files use, scanned once.</summary>
    private static IReadOnlyList<string> WebKeys() {
      IReadOnlyList<string>? keys = webKeys;
      if (keys != null)
        return keys;
      var sources = new List<string>();
      foreach (string file in WebFiles) {
        if (!file.EndsWith(".js", StringComparison.Ordinal) && !file.EndsWith(".html", StringComparison.Ordinal))
          continue;
        using (Stream? stream = typeof(HttpServer).Assembly.GetManifestResourceStream(
          "OpenHardwareMonitor.Resources.Web." + file.Replace('/', '.'))) {
          if (stream != null)
            sources.Add(WebLanguage.ReadSource(stream));
        }
      }
      keys = WebLanguage.ScanKeys(sources);
      webKeys = keys;
      return keys;
    }

    private static byte[] LanguageDocument() {
      Catalog catalog = Translations.Chosen;
      lock (languageGate) {
        if (languageBody == null || languageId != catalog.Id) {
          languageBody = WebLanguage.BuildDocument(catalog, WebKeys());
          languageId = catalog.Id;
        }
        return languageBody;
      }
    }

    private void SendLanguage(HttpListenerResponse response, bool headOnly) {
      byte[] body;
      try {
        body = LanguageDocument();
      } catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is ArgumentException) {
        SendText(response, 500, "The texts could not be generated.", headOnly);
        return;
      }
      // Changes only with the app's language (at a restart): revalidated every time.
      response.AddHeader("Cache-Control", "no-cache");
      Send(response, 200, "application/json; charset=utf-8", body, headOnly);
    }
  }
}
