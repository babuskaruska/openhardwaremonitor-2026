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
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using OpenHardwareMonitor.Localization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>
  /// Stability certificates as files: canonical JSON with a SHA-256
  /// checksum, a self-contained HTML page (inline CSS and SVG charts, with
  /// the JSON embedded) and the checks that tell whether a file was edited.
  ///
  /// <para>The checksum is computed over the canonical JSON (fixed field
  /// order, no white space, invariant numbers, series rounded to 0.1)
  /// without the checksum itself. It shows that a file was changed after it
  /// was written; it is not a signature and cannot prove who made it, since
  /// anyone with this program can write a new one.</para>
  /// </summary>
  internal static class StressCertificates {

    public const string Format = "ohm-stress-certificate";
    /// <summary>The newest format read: 2 adds "experimental". A certificate without the mark is still written as 1.</summary>
    public const int Version = 2;

    /// <summary>
    /// The stability test method has not yet caught a real fault on real
    /// hardware, so a pass shows less than one from a long-proven test. New
    /// certificates say so until it has.
    /// </summary>
    public const bool MethodIsExperimental = true;
    /// <summary>Points kept per series.</summary>
    public const int MaxPoints = 360;
    private const string IdLetters = "ABCDEFGHJKLMNPQRSTUVWXYZ";

    /// <summary>A new id like "OHM-2026-ABCD-1234".</summary>
    public static string NewId(DateTime issuedUtc) {
      byte[] random = RandomNumberGenerator.GetBytes(8);
      var sb = new StringBuilder("OHM-");
      sb.Append(issuedUtc.Year.ToString("0000", CultureInfo.InvariantCulture)).Append('-');
      for (int i = 0; i < 4; i++)
        sb.Append(IdLetters[random[i] % IdLetters.Length]);
      sb.Append('-');
      for (int i = 4; i < 8; i++)
        sb.Append((char)('0' + random[i] % 10));
      return sb.ToString();
    }

    public static bool IsValidId(string id) => Regex.IsMatch(id, "^OHM-[0-9]{4}-[A-Z]{4}-[0-9]{4}$");

    /// <summary>Averages a one-a-second series into at most <see cref="MaxPoints"/> values, rounded to 0.1.</summary>
    public static (List<float> Values, int Step) Downsample(IReadOnlyList<float> values, int maxPoints = MaxPoints) {
      int step = Math.Max(1, (values.Count + maxPoints - 1) / maxPoints);
      var list = new List<float>();
      for (int i = 0; i < values.Count; i += step) {
        double sum = 0;
        int n = 0;
        for (int k = i; k < Math.Min(values.Count, i + step); k++) {
          if (!float.IsNaN(values[k])) {
            sum += values[k];
            n++;
          }
        }
        list.Add(n == 0 ? float.NaN : Round(sum / n));
      }
      return (list, step);
    }

    /// <summary>Rounds to 0.1, the precision the canonical form keeps.</summary>
    public static float Round(double value) => (float)Math.Round(value, 1, MidpointRounding.AwayFromZero);

    // ---- canonical JSON and checksum ----------------------------------------------------

    private static string Number(float value) => ((double)value).ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>The canonical bytes the checksum covers (everything but the checksum and local paths).</summary>
    public static byte[] Canonical(StressCertificate c) => Write(c, false, false);

    public static string Checksum(StressCertificate c) {
      byte[] hash = SHA256.HashData(Canonical(c));
      return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>The certificate as JSON: canonical when <paramref name="withChecksum"/> is false.</summary>
    public static byte[] Write(StressCertificate c, bool withChecksum, bool indented) {
      var stream = new MemoryStream();
      using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = indented })) {
        w.WriteStartObject();
        w.WriteString("format", Format);
        // Written only with the mark, so a certificate from 1.1.2 keeps its
        // bytes and its checksum.
        w.WriteNumber("version", c.Experimental ? 2 : 1);
        if (c.Experimental)
          w.WriteBoolean("experimental", true);
        w.WriteString("id", c.Id);
        w.WriteString("issuedUtc", c.IssuedUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        w.WriteString("appVersion", c.AppVersion);
        w.WriteString("kind", c.Kind.ToString());
        w.WriteString("intensity", c.Intensity.ToString());
        w.WriteNumber("durationSeconds", (long)Math.Round(c.Duration.TotalSeconds));
        w.WriteString("summary", c.Summary);
        WritePairs(w, "system", c.System);
        WritePairs(w, "results", c.Results);
        w.WriteStartArray("notes");
        foreach (string n in c.Notes)
          w.WriteStringValue(n);
        w.WriteEndArray();
        w.WriteNumber("seriesStepSeconds", c.SeriesStepSeconds);
        w.WriteStartArray("series");
        foreach (StressSeries s in c.Series) {
          w.WriteStartObject();
          w.WriteString("id", s.Id);
          w.WriteString("label", s.Label);
          w.WriteString("unit", s.Unit);
          w.WriteStartArray("values");
          foreach (float v in s.Values) {
            if (float.IsNaN(v) || float.IsInfinity(v))
              w.WriteNullValue();
            else
              w.WriteRawValue(Number(v), true);
          }
          w.WriteEndArray();
          w.WriteEndObject();
        }
        w.WriteEndArray();
        if (withChecksum)
          w.WriteString("checksum", c.Checksum);
        w.WriteEndObject();
      }
      return stream.ToArray();
    }

    private static void WritePairs(Utf8JsonWriter w, string name, IReadOnlyList<KeyValuePair<string, string>> pairs) {
      w.WriteStartArray(name);
      foreach (var p in pairs) {
        w.WriteStartArray();
        w.WriteStringValue(p.Key);
        w.WriteStringValue(p.Value);
        w.WriteEndArray();
      }
      w.WriteEndArray();
    }

    /// <summary>Reads a certificate JSON file's bytes; throws FormatException when it is not one.</summary>
    public static StressCertificate Parse(byte[] data) {
      try {
        using (JsonDocument doc = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 16 })) {
          return Parse(doc.RootElement);
        }
      } catch (JsonException ex) {
        throw new FormatException("The certificate file is damaged: " + ex.Message, ex);
      } catch (InvalidOperationException ex) {
        throw new FormatException("The certificate file is damaged: " + ex.Message, ex);
      } catch (KeyNotFoundException ex) {
        throw new FormatException("The certificate file is incomplete: " + ex.Message, ex);
      } catch (Exception ex) when (ex is IndexOutOfRangeException || ex is ArgumentException || ex is OverflowException) {
        // A pair with one element, an unknown kind or an out-of-range number
        // is damage like any other: Load skips the file, Verify says no.
        throw new FormatException("The certificate file is damaged: " + ex.Message, ex);
      }
    }

    private static StressCertificate Parse(JsonElement r) {
      if (r.ValueKind != JsonValueKind.Object || r.GetProperty("format").GetString() != Format)
        throw new FormatException("Not a certificate file.");
      if (r.GetProperty("version").GetInt32() > Version)
        throw new FormatException("The certificate was written by a newer version.");
      var series = new List<StressSeries>();
      foreach (JsonElement s in r.GetProperty("series").EnumerateArray()) {
        var values = new List<float>();
        foreach (JsonElement v in s.GetProperty("values").EnumerateArray())
          values.Add(v.ValueKind == JsonValueKind.Null ? float.NaN : (float)v.GetDouble());
        series.Add(new StressSeries(s.GetProperty("id").GetString() ?? "", s.GetProperty("label").GetString() ?? "",
          s.GetProperty("unit").GetString() ?? "", values));
      }
      var notes = new List<string>();
      foreach (JsonElement n in r.GetProperty("notes").EnumerateArray())
        notes.Add(n.GetString() ?? "");
      return new StressCertificate {
        Id = r.GetProperty("id").GetString() ?? "",
        IssuedUtc = DateTime.SpecifyKind(DateTime.ParseExact(r.GetProperty("issuedUtc").GetString() ?? "",
          "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
          DateTimeKind.Utc),
        AppVersion = r.GetProperty("appVersion").GetString() ?? "",
        Kind = Enum.Parse<StressKind>(r.GetProperty("kind").GetString() ?? ""),
        Intensity = Enum.Parse<StressIntensity>(r.GetProperty("intensity").GetString() ?? ""),
        Duration = TimeSpan.FromSeconds(r.GetProperty("durationSeconds").GetInt64()),
        Summary = r.GetProperty("summary").GetString() ?? "",
        System = ReadPairs(r.GetProperty("system")),
        Results = ReadPairs(r.GetProperty("results")),
        Notes = notes,
        SeriesStepSeconds = r.GetProperty("seriesStepSeconds").GetInt32(),
        Series = series,
        Checksum = r.TryGetProperty("checksum", out JsonElement sum) ? sum.GetString() ?? "" : "",
        Experimental = r.TryGetProperty("experimental", out JsonElement experimental) &&
          experimental.ValueKind == JsonValueKind.True
      };
    }

    private static List<KeyValuePair<string, string>> ReadPairs(JsonElement array) {
      var list = new List<KeyValuePair<string, string>>();
      foreach (JsonElement p in array.EnumerateArray())
        list.Add(new KeyValuePair<string, string>(p[0].GetString() ?? "", p[1].GetString() ?? ""));
      return list;
    }

    /// <summary>True when the certificate's stored checksum matches its content.</summary>
    public static bool Verify(StressCertificate c) {
      return c.Checksum.Length == 64 && string.Equals(Checksum(c), c.Checksum, StringComparison.Ordinal);
    }

    private const string EmbedStart = "<script type=\"application/json\" id=\"ohm-certificate\">";
    private const string EmbedEnd = "</script>";

    /// <summary>
    /// Checks a certificate file: its checksum, and for the HTML copy also
    /// that the page is exactly what the embedded data produces (so an
    /// edited figure on the page is caught too). An image cannot be checked.
    /// </summary>
    public static bool VerifyFile(string path) {
      try {
        if (path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase)) {
          string html = File.ReadAllText(path, Encoding.UTF8);
          int a = html.IndexOf(EmbedStart, StringComparison.Ordinal);
          if (a < 0)
            return false;
          a += EmbedStart.Length;
          int b = html.IndexOf(EmbedEnd, a, StringComparison.Ordinal);
          if (b < 0)
            return false;
          StressCertificate c = Parse(Encoding.UTF8.GetBytes(html.Substring(a, b - a)));
          // The page is compared in the language it was written in (its
          // lang attribute); the checksum covers only the data, never the
          // translated labels around it.
          Catalog? language = Translations.Get(PageLanguage(html)) ?? (PageLanguage(html) == "en" ? Catalog.English : null);
          return language != null && Verify(c) && string.Equals(Html(c, language), html, StringComparison.Ordinal);
        }
        if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) {
          string json = Path.ChangeExtension(path, ".json");
          return File.Exists(json) && VerifyFile(json);
        }
        return Verify(Parse(File.ReadAllBytes(path)));
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException ||
        ex is ArgumentException || ex is NotSupportedException) {
        return false;
      }
    }

    // ---- saving and loading --------------------------------------------------------------

    /// <summary>
    /// Writes the JSON and HTML copies (and the image, when a renderer is
    /// given) to <paramref name="folder"/> and returns the certificate with
    /// its paths. The files carry only file names, never the folder.
    /// </summary>
    public static StressCertificate Save(StressCertificate c, string folder, Func<StressCertificate, string, bool>? image) {
      Directory.CreateDirectory(folder);
      string json = Path.Combine(folder, c.Id + ".json");
      string html = Path.Combine(folder, c.Id + ".html");
      string png = Path.Combine(folder, c.Id + ".png");
      Maintenance.DataPathGuard.Check(json);
      Maintenance.DataPathGuard.Check(html);
      Maintenance.DataPathGuard.Check(png);
      File.WriteAllBytes(json, Write(c, true, true));
      File.WriteAllText(html, Html(c), new UTF8Encoding(false));
      bool hasImage = false;
      if (image != null) {
        try {
          hasImage = image(c, png);
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
          ex is ArgumentException || ex is InvalidOperationException || ex is ExternalException) {
          hasImage = false;
        }
      }
      return With(c, json, html, hasImage ? png : null);
    }

    private static StressCertificate With(StressCertificate c, string? json, string? html, string? png) {
      return new StressCertificate {
        Id = c.Id, IssuedUtc = c.IssuedUtc, AppVersion = c.AppVersion, Kind = c.Kind, Intensity = c.Intensity,
        Duration = c.Duration, Summary = c.Summary, System = c.System, Results = c.Results, Notes = c.Notes,
        SeriesStepSeconds = c.SeriesStepSeconds, Series = c.Series, Checksum = c.Checksum,
        Experimental = c.Experimental, JsonPath = json, HtmlPath = html, ImagePath = png
      };
    }

    /// <summary>Certificates in <paramref name="folder"/>, newest first; damaged files are skipped.</summary>
    public static List<StressCertificate> Load(string folder) {
      var list = new List<StressCertificate>();
      if (!Directory.Exists(folder))
        return list;
      string[] files;
      try {
        files = Directory.GetFiles(folder, "OHM-*.json");
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return list;
      }
      foreach (string file in files) {
        try {
          StressCertificate c = Parse(File.ReadAllBytes(file));
          string html = Path.ChangeExtension(file, ".html");
          string png = Path.ChangeExtension(file, ".png");
          list.Add(With(c, file, File.Exists(html) ? html : null, File.Exists(png) ? png : null));
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException ||
          ex is ArgumentException) {
        }
      }
      list.Sort((a, b) => b.IssuedUtc.CompareTo(a.IssuedUtc));
      return list;
    }

    // ---- HTML -----------------------------------------------------------------------------

    /// <summary>
    /// Escapes the fixed (translated) text of the page: only &amp;, &lt; and
    /// &gt;, as the English page always had them, so pages written before
    /// translations still compare equal.
    /// </summary>
    private static string HtmlText(string text) =>
      text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>Escapes the characters HTML gives meaning to; everything else stays as UTF-8 text.</summary>
    private static string E(string text) {
      var sb = new StringBuilder(text.Length + 8);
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

    private static string F(double value, string format = "0.#") => value.ToString(format, CultureInfo.InvariantCulture);

    /// <summary>
    /// The self-contained HTML page: dark graphite with a teal accent, plain
    /// type, the facts in two tables, inline SVG charts and the data
    /// embedded for checking. The same certificate always gives the same bytes.
    /// </summary>
    public static string Html(StressCertificate c) => Html(c, Translations.Current);

    /// <summary>The title on the English image the engine draws when the window cannot.</summary>
    public static string EnglishTitle(StressCertificate c) =>
      c.Experimental ? "Experimental stability certificate" : "Stability certificate";

    /// <summary>
    /// The page in <paramref name="language"/>: labels, headings and the
    /// date are translated; the certificate's own data (and so its
    /// checksum) is the same in every language. The language is named in
    /// the page's lang attribute, which <see cref="VerifyFile"/> reads.
    /// </summary>
    public static string Html(StressCertificate c, Catalog language) {
      using (Translations.Scope(language))
        return HtmlInScope(c, language);
    }

    /// <summary>The lang attribute of a certificate page, "en" when there is none.</summary>
    internal static string PageLanguage(string html) {
      const string Marker = "<html lang=\"";
      int a = html.IndexOf(Marker, StringComparison.Ordinal);
      if (a < 0)
        return "en";
      a += Marker.Length;
      int b = html.IndexOf('"', a);
      return b > a && b - a <= 16 ? html.Substring(a, b - a) : "en";
    }

    /// <summary>What "experimental" means, on the page and on the Test page.</summary>
    public static string ExperimentalNote => Tr("Experimental: this stability test has not yet caught a real fault on real " +
      "hardware, so passing it shows less than passing a long-proven test.");

    private static string HtmlInScope(StressCertificate c, Catalog language) {
      var sb = new StringBuilder();
      string title = TrF("Stability certificate {0}", c.Id);
      sb.Append("<!DOCTYPE html>\n<html lang=\"").Append(E(language.Id)).Append("\">\n<head>\n<meta charset=\"utf-8\">\n");
      sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
      sb.Append("<title>").Append(E(title)).Append("</title>\n<style>\n");
      sb.Append(":root{--bg:#0E0F11;--surface:#16171A;--sunken:#212327;--border:#26282D;--text:#ECEBE7;--text2:#A3A29C;--text3:#84837F;--signal:#4FD1B5;--warm:#F2B33D;--hot:#FF5A4E}\n");
      sb.Append("*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--text);font:15px/1.5 \"Segoe UI\",system-ui,-apple-system,sans-serif}\n");
      sb.Append(".page{max-width:880px;margin:0 auto;padding:32px 16px 48px}\n");
      sb.Append("header{display:flex;align-items:center;gap:14px;margin-bottom:24px}\n");
      sb.Append(".mark{flex:none}h1{font-size:22px;font-weight:600;margin:0}.sub{color:var(--text2);margin:2px 0 0}\n");
      sb.Append(".card{background:var(--surface);border:1px solid var(--border);border-radius:10px;padding:20px;margin-bottom:16px}\n");
      sb.Append(".verdict{display:flex;align-items:center;gap:12px;font-size:18px;font-weight:600}\n");
      sb.Append(".lamp{width:12px;height:12px;border-radius:50%;background:var(--signal);flex:none}\n");
      sb.Append(".summary{color:var(--text2);margin:6px 0 0}\n");
      sb.Append("h2{font-size:12px;letter-spacing:.08em;text-transform:uppercase;color:var(--text3);font-weight:600;margin:0 0 10px}\n");
      sb.Append("table{width:100%;border-collapse:collapse}td{padding:6px 0;border-top:1px solid var(--border);vertical-align:top}\n");
      sb.Append("tr:first-child td{border-top:0}td.k{color:var(--text2);width:42%;padding-right:12px}\n");
      sb.Append(".grid{display:grid;grid-template-columns:1fr 1fr;gap:16px}@media(max-width:700px){.grid{grid-template-columns:1fr}}\n");
      sb.Append(".grid .card{margin-bottom:0}.charts .card{margin-top:16px}\n");
      sb.Append("svg text{font:11px \"Segoe UI\",system-ui,sans-serif;fill:var(--text3)}\n");
      sb.Append(".legend{display:flex;gap:16px;flex-wrap:wrap;color:var(--text2);font-size:13px;margin-top:6px}\n");
      sb.Append(".legend i{display:inline-block;width:10px;height:3px;border-radius:2px;margin-right:6px;vertical-align:middle}\n");
      sb.Append("ul{margin:0;padding-left:18px;color:var(--text2)}footer{color:var(--text3);font-size:12px;margin-top:24px}\n");
      sb.Append("code{font-family:Consolas,ui-monospace,monospace;font-size:12px;color:var(--text2);word-break:break-all}\n");
      sb.Append("</style>\n</head>\n<body>\n<div class=\"page\">\n<header>\n");
      sb.Append("<svg class=\"mark\" width=\"40\" height=\"40\" viewBox=\"0 0 40 40\" aria-hidden=\"true\"><rect width=\"40\" height=\"40\" rx=\"9\" fill=\"#16171A\" stroke=\"#26282D\"/>");
      sb.Append("<polyline points=\"7,26 13,26 16,15 21,31 25,11 28,26 33,26\" fill=\"none\" stroke=\"#4FD1B5\" stroke-width=\"2.4\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/></svg>\n");
      sb.Append("<div><h1>").Append(HtmlText(c.Experimental ? Tr("Experimental stability certificate") : Tr("Stability certificate")))
        .Append("</h1><p class=\"sub\">OHM Bench · ").Append(E(c.Id)).Append("</p></div>\n</header>\n");
      // Only on marked certificates, so the page of an older one stays exactly as it was written.
      if (c.Experimental)
        sb.Append("<section class=\"card\" style=\"border-color:var(--warm)\"><p class=\"summary\" style=\"margin:0\">")
          .Append(HtmlText(ExperimentalNote)).Append("</p></section>\n");

      sb.Append("<section class=\"card\"><div class=\"verdict\"><span class=\"lamp\"></span>")
        .Append(HtmlText(TrF("Passed: {0}", StressText.KindName(c.Kind))));
      if (c.Kind != StressKind.Memory && c.Kind != StressKind.Gpu)
        sb.Append(" · ").Append(E(StressText.IntensityName(c.Kind == StressKind.Power ? StressIntensity.Extreme : c.Intensity)));
      sb.Append(" · ").Append(E(StressText.Duration(c.Duration.TotalSeconds))).Append("</div>\n");
      sb.Append("<p class=\"summary\">").Append(E(c.Summary)).Append("</p>\n");
      // The date pattern is translatable too ("d. MMMM yyyy" in Estonian); English keeps the invariant month names.
      CultureInfo dates = language.IsSource ? CultureInfo.InvariantCulture : language.Culture;
      sb.Append("<p class=\"summary\">").Append(HtmlText(TrF("Issued {0} by OHM Bench {1}.",
        c.IssuedUtc.ToString(Tr("d MMMM yyyy, HH:mm 'UTC'"), dates), c.AppVersion))).Append("</p></section>\n");

      sb.Append("<div class=\"grid\">\n");
      Table(sb, Tr("System"), c.System);
      Table(sb, Tr("Results"), c.Results);
      sb.Append("</div>\n");

      if (c.Notes.Count > 0) {
        sb.Append("<section class=\"card\" style=\"margin-top:16px\"><h2>").Append(HtmlText(Tr("Notes"))).Append("</h2><ul>");
        foreach (string n in c.Notes)
          sb.Append("<li>").Append(E(n)).Append("</li>");
        sb.Append("</ul></section>\n");
      }

      sb.Append("<div class=\"charts\">\n");
      Chart(sb, c, Tr("Temperatures"), "°C", new[] { "cpu-temp", "gpu-temp", "gpu-hotspot" });
      Chart(sb, c, Tr("Power"), "W", new[] { "cpu-power", "gpu-power", "wall-power" });
      Chart(sb, c, Tr("Clocks"), "MHz", new[] { "cpu-clock", "gpu-clock" });
      sb.Append("</div>\n");

      sb.Append("<footer><p>").Append(HtmlText(Tr("Checksum (SHA-256 over the certificate's data):"))).Append(" <code>").Append(E(c.Checksum)).Append("</code></p>\n");
      sb.Append("<p>").Append(HtmlText(Tr("The checksum shows whether this file was changed after it was written. It is not a signature: it cannot prove who made the file. " +
        "OHM Bench checks it with Verify certificate."))).Append("</p></footer>\n");
      sb.Append(EmbedStart).Append(Encoding.UTF8.GetString(Write(c, true, false))).Append(EmbedEnd).Append('\n');
      sb.Append("</div>\n</body>\n</html>\n");
      return sb.ToString();
    }

    private static void Table(StringBuilder sb, string heading, IReadOnlyList<KeyValuePair<string, string>> rows) {
      sb.Append("<section class=\"card\"><h2>").Append(E(heading)).Append("</h2><table>");
      foreach (var r in rows)
        sb.Append("<tr><td class=\"k\">").Append(E(Tr(r.Key))).Append("</td><td>").Append(E(r.Value)).Append("</td></tr>");
      sb.Append("</table></section>\n");
    }

    private static readonly string[] Colors = { "#4FD1B5", "#F2B33D", "#FF5A4E" };

    private static void Chart(StringBuilder sb, StressCertificate c, string heading, string unit, string[] ids) {
      var lines = new List<StressSeries>();
      foreach (string id in ids)
        foreach (StressSeries s in c.Series)
          if (s.Id == id && HasData(s.Values))
            lines.Add(s);
      if (lines.Count == 0)
        return;
      double min = double.MaxValue, max = double.MinValue;
      int count = 0;
      foreach (StressSeries s in lines) {
        count = Math.Max(count, s.Values.Count);
        foreach (float v in s.Values) {
          if (float.IsNaN(v))
            continue;
          min = Math.Min(min, v);
          max = Math.Max(max, v);
        }
      }
      (double lo, double hi, double tick) = Scale(min, max);
      const int W = 800, H = 200, L = 44, R = 8, T = 8, B = 22;
      double pw = W - L - R, ph = H - T - B;
      sb.Append("<section class=\"card\"><h2>").Append(E(heading)).Append(" (").Append(E(unit)).Append(")</h2>");
      sb.Append("<svg viewBox=\"0 0 ").Append(W).Append(' ').Append(H).Append("\" width=\"100%\" role=\"img\" aria-label=\"")
        .Append(E(heading)).Append("\">");
      for (double y = lo; y <= hi + tick / 2; y += tick) {
        double py = T + ph - (y - lo) / (hi - lo) * ph;
        sb.Append("<line x1=\"").Append(L).Append("\" x2=\"").Append(W - R).Append("\" y1=\"").Append(F(py, "0.0"))
          .Append("\" y2=\"").Append(F(py, "0.0")).Append("\" stroke=\"#26282D\"/>");
        sb.Append("<text x=\"").Append(L - 6).Append("\" y=\"").Append(F(py + 4, "0.0")).Append("\" text-anchor=\"end\">")
          .Append(F(y, "0")).Append("</text>");
      }
      double minutes = count * c.SeriesStepSeconds / 60.0;
      for (int i = 0; i <= 4; i++) {
        double px = L + pw * i / 4;
        sb.Append("<text x=\"").Append(F(px, "0.0")).Append("\" y=\"").Append(H - 6).Append("\" text-anchor=\"")
          .Append(i == 0 ? "start" : i == 4 ? "end" : "middle").Append("\">").Append(HtmlText(TrF("{0} min", F(minutes * i / 4, "0")))).Append("</text>");
      }
      for (int k = 0; k < lines.Count; k++) {
        StressSeries s = lines[k];
        var points = new StringBuilder();
        for (int i = 0; i < s.Values.Count; i++) {
          float v = s.Values[i];
          if (float.IsNaN(v)) {
            Flush(sb, points, Colors[k % Colors.Length]);
            continue;
          }
          double px = L + (count > 1 ? pw * i / (count - 1) : 0);
          double py = T + ph - (v - lo) / (hi - lo) * ph;
          points.Append(F(px, "0.0")).Append(',').Append(F(py, "0.0")).Append(' ');
        }
        Flush(sb, points, Colors[k % Colors.Length]);
      }
      sb.Append("</svg><div class=\"legend\">");
      for (int k = 0; k < lines.Count; k++)
        sb.Append("<span><i style=\"background:").Append(Colors[k % Colors.Length]).Append("\"></i>").Append(E(lines[k].Label)).Append("</span>");
      sb.Append("</div></section>\n");
    }

    private static void Flush(StringBuilder sb, StringBuilder points, string color) {
      if (points.Length == 0)
        return;
      sb.Append("<polyline fill=\"none\" stroke=\"").Append(color).Append("\" stroke-width=\"2\" stroke-linejoin=\"round\" points=\"")
        .Append(points.ToString().TrimEnd()).Append("\"/>");
      points.Clear();
    }

    private static bool HasData(IReadOnlyList<float> values) {
      foreach (float v in values)
        if (!float.IsNaN(v))
          return true;
      return false;
    }

    /// <summary>A rounded axis range with 3–6 ticks.</summary>
    internal static (double Low, double High, double Tick) Scale(double min, double max) {
      if (max - min < 1) {
        min -= 1;
        max += 1;
      }
      double span = max - min;
      double raw = span / 4;
      double magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
      double tick = magnitude;
      foreach (double m in new[] { 1.0, 2.0, 2.5, 5.0, 10.0 }) {
        tick = m * magnitude;
        if (span / tick <= 5)
          break;
      }
      double lo = Math.Floor(min / tick) * tick;
      double hi = Math.Ceiling(max / tick) * tick;
      return (lo, hi, tick);
    }
  }
}
