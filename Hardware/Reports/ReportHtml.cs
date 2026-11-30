/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.Text;

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>
  /// The pieces every report page shares: the Bench palette for light and
  /// dark (the page follows the reader's system setting), the mark, and
  /// escaping. Pages are self-contained: no scripts, fonts or images are
  /// loaded from anywhere.
  /// </summary>
  internal static class ReportHtml {

    /// <summary>Paper by default, graphite when the reader's system is dark. Same tokens as Theme.cs.</summary>
    public const string Style =
      ":root{color-scheme:light dark;--bg:#F2F1ED;--surface:#FAFAF8;--sunken:#E7E5DF;--border:#DEDBD3;--strong:#C6C2B8;" +
      "--text:#141414;--text2:#5E5C57;--text3:#716E69;--signal:#0E816B;--warm:#A26100;--hot:#D7261E}\n" +
      "@media (prefers-color-scheme:dark){:root{--bg:#0E0F11;--surface:#16171A;--sunken:#212327;--border:#26282D;" +
      "--strong:#3A3C42;--text:#ECEBE7;--text2:#A3A29C;--text3:#84837F;--signal:#4FD1B5;--warm:#F2B33D;--hot:#FF5A4E}}\n" +
      "*{box-sizing:border-box}html{-webkit-text-size-adjust:100%}\n" +
      "body{margin:0;background:var(--bg);color:var(--text);font:15px/1.5 \"Segoe UI Variable Text\",\"Segoe UI\",system-ui,-apple-system,sans-serif}\n" +
      ".page{max-width:920px;margin:0 auto;padding:32px 16px 48px}\n" +
      "header.top{display:flex;align-items:center;gap:14px;margin-bottom:24px}\n" +
      ".mark{flex:none}.mark rect{fill:var(--surface);stroke:var(--border)}.mark polyline{stroke:var(--signal)}\n" +
      "h1{font-size:22px;font-weight:600;margin:0;line-height:1.25}.sub{color:var(--text2);margin:2px 0 0}\n" +
      ".card{background:var(--surface);border:1px solid var(--border);border-radius:6px;padding:18px 20px;margin-bottom:12px}\n" +
      "h2{font:600 12px/1.4 Bahnschrift,\"Segoe UI\",system-ui,sans-serif;letter-spacing:.08em;text-transform:uppercase;color:var(--text3);margin:0 0 10px}\n" +
      "h3{font-size:15px;font-weight:600;margin:14px 0 4px}h3:first-of-type{margin-top:0}\n" +
      "table{width:100%;border-collapse:collapse}td,th{padding:6px 0;border-top:1px solid var(--border);vertical-align:top;text-align:left}\n" +
      "tr:first-child td,tr:first-child th{border-top:0}td.k{color:var(--text2);width:38%;padding-right:12px}\n" +
      "th{font:600 11px/1.4 Bahnschrift,\"Segoe UI\",system-ui,sans-serif;letter-spacing:.06em;text-transform:uppercase;color:var(--text3);padding-right:12px}\n" +
      "td.n,th.n{text-align:right;font-variant-numeric:tabular-nums;padding-left:12px}\n" +
      ".grid{display:grid;grid-template-columns:1fr 1fr;gap:12px}.grid .card{margin-bottom:0}\n" +
      "@media(max-width:700px){.grid{grid-template-columns:1fr}td.k{width:45%}}\n" +
      ".lamp{display:inline-block;width:10px;height:10px;border-radius:50%;background:var(--text3);flex:none;vertical-align:middle;margin-right:8px}\n" +
      ".good .lamp,.lamp.good{background:var(--signal)}.watch .lamp,.lamp.watch{background:var(--warm)}.bad .lamp,.lamp.bad{background:var(--hot)}\n" +
      ".chip{display:inline-block;font:600 11px/1.6 Bahnschrift,\"Segoe UI\",system-ui,sans-serif;letter-spacing:.05em;text-transform:uppercase;" +
      "padding:0 6px;border-radius:2px;background:var(--sunken);color:var(--text2);white-space:nowrap}\n" +
      ".chip.measured{color:var(--signal)}.chip.estimated{color:var(--warm)}.chip.unsupported{color:var(--text3)}\n" +
      ".verdict{display:flex;align-items:center;font-size:19px;font-weight:600}\n" +
      ".muted{color:var(--text2)}.small{font-size:13px}.caption{color:var(--text3);font-size:12px}\n" +
      "ul{margin:4px 0 0;padding-left:18px;color:var(--text2)}li{margin:2px 0}\n" +
      "dl{display:grid;grid-template-columns:max-content 1fr;gap:2px 12px;margin:6px 0 0;font-size:13px}dt{color:var(--text3)}dd{margin:0;color:var(--text2)}\n" +
      "footer{color:var(--text3);font-size:12px;margin-top:24px}\n" +
      "code{font-family:\"Cascadia Mono\",Consolas,ui-monospace,monospace;font-size:12px;color:var(--text2);word-break:break-all}\n" +
      ".up{color:var(--signal)}.down{color:var(--hot)}.note{color:var(--warm)}\n" +
      "@media print{body{background:#fff}.card{break-inside:avoid}}\n";

    /// <summary>The application's mark: a trace on a dark tile, drawn in the page's colours.</summary>
    public const string Mark =
      "<svg class=\"mark\" width=\"40\" height=\"40\" viewBox=\"0 0 40 40\" aria-hidden=\"true\"><rect x=\".5\" y=\".5\" width=\"39\" height=\"39\" rx=\"8\"/>" +
      "<polyline points=\"7,26 13,26 16,15 21,31 25,11 28,26 33,26\" fill=\"none\" stroke-width=\"2.4\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/></svg>";

    public static void Begin(StringBuilder sb, string title, string heading, string subtitle) {
      sb.Append("<!DOCTYPE html>\n<html lang=\"").Append(E(global::OpenHardwareMonitor.Localization.Translations.Current.Id)).Append("\">\n<head>\n<meta charset=\"utf-8\">\n");
      sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
      sb.Append("<meta name=\"color-scheme\" content=\"light dark\">\n");
      sb.Append("<title>").Append(E(title)).Append("</title>\n<style>\n").Append(Style).Append("</style>\n</head>\n<body>\n<div class=\"page\">\n");
      sb.Append("<header class=\"top\">").Append(Mark).Append("<div><h1>").Append(E(heading)).Append("</h1><p class=\"sub\">")
        .Append(E(subtitle)).Append("</p></div></header>\n");
    }

    public static void End(StringBuilder sb) {
      sb.Append("</div>\n</body>\n</html>\n");
    }

    /// <summary>Escapes the characters HTML gives meaning to; everything else stays as UTF-8 text.</summary>
    public static string E(string? text) {
      if (string.IsNullOrEmpty(text))
        return "";
      StringBuilder sb = new StringBuilder(text.Length + 8);
      foreach (char ch in text) {
        switch (ch) {
          case '&': sb.Append("&amp;"); break;
          case '<': sb.Append("&lt;"); break;
          case '>': sb.Append("&gt;"); break;
          case '"': sb.Append("&quot;"); break;
          case '\'': sb.Append("&#39;"); break;
          default: sb.Append(ch); break;
        }
      }
      return sb.ToString();
    }

    /// <summary>
    /// A fixed (translated) text for the page: only &amp;, &lt; and &gt; are
    /// escaped, so an English text without them comes out exactly as written.
    /// </summary>
    public static string T(string text) {
      if (text.IndexOfAny(Special) < 0)
        return text;
      return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    }

    private static readonly char[] Special = { '&', '<', '>' };

    /// <summary>
    /// A translated format with values: the format as <see cref="T"/>, the
    /// values escaped fully with <see cref="E"/>.
    /// </summary>
    public static string F(string format, params string?[] values) {
      object[] escaped = new object[values.Length];
      for (int i = 0; i < values.Length; i++)
        escaped[i] = E(values[i]);
      try {
        return string.Format(CultureInfo.InvariantCulture, T(format), escaped);
      } catch (FormatException) {
        return T(format);
      }
    }

    public static string Date(DateTime utc) {
      return utc.ToString("d MMMM yyyy, HH:mm 'UTC'", CultureInfo.InvariantCulture);
    }
  }
}
