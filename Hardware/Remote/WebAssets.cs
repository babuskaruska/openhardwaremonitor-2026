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

namespace OpenHardwareMonitor.Hardware.Remote {

  /// <summary>
  /// The files of the embedded web dashboard (Resources/Web) and how they
  /// are served: the fixed list (nothing else can ever be served), the
  /// content types, the caching and the Content-Security-Policy. The web
  /// server uses this, and the tests check it against the files.
  /// </summary>
  public static class WebAssets {

    /// <summary>
    /// Scripts, styles, images, the manifest and the worker only from this
    /// server; no inline script or style, no frames, no forms, no plug-ins.
    /// manifest-src and worker-src are spelled out although default-src and
    /// script-src cover them, so the policy says what the page may install.
    /// </summary>
    public const string ContentSecurityPolicy =
      "default-src 'self'; img-src 'self'; style-src 'self'; " +
      "script-src 'self'; connect-src 'self'; manifest-src 'self'; worker-src 'self'; " +
      "object-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    /// <summary>Every file served, as request paths below the root.</summary>
    public static readonly IReadOnlyList<string> Files = new[] {
      "index.html", "view.js", "app.js", "app.css", "manifest.webmanifest", "sw.js",
      "images/transparent.png", "images/mark.png", "images/icon-192.png", "images/icon-512.png",
      "images/icon-maskable-512.png"
    };

    /// <summary>
    /// The page's texts in the language chosen in the app (built by the web
    /// server, not a file): {"language", "culture", "plural", "strings"}.
    /// </summary>
    public const string LanguagePath = "i18n.json";

    /// <summary>
    /// Whether a request path is part of the page shell (the files above and
    /// the root). Other devices may load the shell without the token: it
    /// holds no readings, and the phone app, opened from its home-screen icon
    /// without the pairing link, must be able to ask for the pairing code.
    /// Every reading still needs the token.
    /// </summary>
    public static bool IsShellFile(string path) {
      // The page's texts in the app's language hold no readings either.
      if (path.Length == 0 || string.Equals(path, LanguagePath, StringComparison.Ordinal))
        return true;
      foreach (string file in Files)
        if (string.Equals(file, path, StringComparison.Ordinal))
          return true;
      return false;
    }

    public static string ContentType(string path) {
      switch (Extension(path)) {
        case ".html": return "text/html; charset=utf-8";
        case ".js": return "text/javascript; charset=utf-8";
        case ".css": return "text/css; charset=utf-8";
        case ".webmanifest": return "application/manifest+json; charset=utf-8";
        case ".png": return "image/png";
        default: return "application/octet-stream";
      }
    }

    /// <summary>
    /// Icons may be cached for a day; the page, the script, the manifest and
    /// the worker are revalidated every time, so an update shows at once.
    /// </summary>
    public static string CacheControl(string path) {
      return Extension(path) == ".png" ? "public, max-age=86400" : "no-cache";
    }

    /// <summary>The page gets the policy; the other files cannot run as a page.</summary>
    public static bool NeedsPolicy(string path) {
      return Extension(path) == ".html";
    }

    /// <summary>
    /// Extra headers for a file. The worker may control the whole site (it
    /// is served from the root anyway).
    /// </summary>
    public static IEnumerable<KeyValuePair<string, string>> ExtraHeaders(string path) {
      if (path == "sw.js")
        yield return new KeyValuePair<string, string>("Service-Worker-Allowed", "/");
    }

    private static string Extension(string path) {
      return Path.GetExtension(path.Length == 0 ? "index.html" : path).ToLowerInvariant();
    }
  }
}
