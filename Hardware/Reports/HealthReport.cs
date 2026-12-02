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
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>How a part is doing, worst last.</summary>
  public enum HealthVerdict {
    /// <summary>Too little data to say anything, either way.</summary>
    NotEnoughData,
    Good,
    /// <summary>Something changed or stands out; worth keeping an eye on, not a fault.</summary>
    Watch,
    /// <summary>A clear problem, backed by enough data.</summary>
    Problem
  }

  /// <summary>How sure a verdict is, from how much data it rests on.</summary>
  public enum HealthConfidence {
    None,
    Low,
    Medium,
    High
  }

  /// <summary>A label and a value, kept in order.</summary>
  public sealed class ReportFact {
    public ReportFact() { }
    public ReportFact(string label, string value) {
      Label = label;
      Value = value;
    }
    public string Label { get; set; } = "";
    public string Value { get; set; } = "";
  }

  /// <summary>One verdict about one part: what it rests on, how sure it is and what it cannot tell.</summary>
  public sealed class HealthItem {
    /// <summary>Cooling, Drives, Battery, Throttling, Stability, Windows errors, Performance.</summary>
    public string Area { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>
    /// The English name when <see cref="Name"/> is in another language, so
    /// reports in different languages still match; null when the name is English.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Key { get; set; }
    /// <summary>The name to match on: the English one.</summary>
    [JsonIgnore]
    public string Id => Key ?? Name;
    public HealthVerdict Verdict { get; set; }
    /// <summary>One plain sentence.</summary>
    public string Headline { get; set; } = "";
    public List<string> Evidence { get; set; } = new List<string>();
    public HealthConfidence Confidence { get; set; }
    /// <summary>What the verdict cannot tell, in plain words.</summary>
    public string Limits { get; set; } = "";

    /// <summary>
    /// Sets <see cref="Name"/> from a text made with Tr, and <see cref="Key"/>
    /// to the same text in English when it differs. Returns this item.
    /// </summary>
    public HealthItem Named(Func<string> name) {
      Name = name();
      string english = HealthReport.English(name);
      Key = string.Equals(english, Name, StringComparison.Ordinal) ? null : english;
      return this;
    }
  }

  /// <summary>A part with its kind code, for comparing two reports.</summary>
  public sealed class HardwarePart {
    public HardwarePart() { }
    public HardwarePart(string kind, string name) {
      Kind = kind;
      Name = name;
    }
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
  }

  /// <summary>Recent temperature of a part in one load band (idle, light, medium, heavy), from cooling health.</summary>
  public sealed class LoadTemperature {
    public string Component { get; set; } = "";
    public string Band { get; set; } = "";
    public double MeanCelsius { get; set; }
    public double MaxCelsius { get; set; }
    public double Hours { get; set; }
  }

  public sealed class DriveHealthFacts {
    public string Name { get; set; } = "";
    public HealthVerdict Verdict { get; set; }
    public double? LifeRemainingPercent { get; set; }
    public double? WrittenTerabytes { get; set; }
    public double? PowerOnHours { get; set; }
    public double? MediaErrors { get; set; }
  }

  /// <summary>One benchmark figure, the latest against the earlier runs.</summary>
  public sealed class BenchmarkFigure {
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "";
    public double Latest { get; set; }
    /// <summary>The median of up to five earlier runs, when there were any.</summary>
    public double? Earlier { get; set; }
    public bool HigherIsBetter { get; set; } = true;
  }

  public sealed class TestEntry {
    public DateTime StartedUtc { get; set; }
    public string Test { get; set; } = "";
    public string Result { get; set; } = "";
    public double Minutes { get; set; }
    public int Errors { get; set; }
    public int WheaErrors { get; set; }
    public string? CertificateId { get; set; }
  }

  public sealed class CertificateEntry {
    public string Id { get; set; } = "";
    public DateTime IssuedUtc { get; set; }
    public string Test { get; set; } = "";
    public double Minutes { get; set; }
    public bool ChecksumValid { get; set; }
  }

  /// <summary>
  /// The PC health report: a dated, checksummed account of how each part is
  /// doing, what every verdict rests on, how sure it is and what it cannot
  /// tell; what is measured and what is estimated; tests, certificates,
  /// benchmarks and energy. Written as JSON (the data and its checksum),
  /// HTML (with the JSON embedded, so the page can be checked too) and PNG.
  ///
  /// <para>The checksum works like the stability certificate's: SHA-256 over
  /// the canonical JSON without the checksum. It shows a file was changed
  /// after it was written; it is not a signature.</para>
  /// </summary>
  public sealed class HealthReport {

    public const string FormatName = "ohm-health-report";
    public const int FormatVersion = 1;
    public const string FileStem = "OHM-health-report-";
    public const string Folder = "Reports";

    public string Format { get; set; } = FormatName;
    public int Version { get; set; } = FormatVersion;
    public string Id { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public string AppVersion { get; set; } = "";
    /// <summary>The language the report's texts are in; null for English (and reports made before languages existed).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Language { get; set; }
    public HealthVerdict Overall { get; set; }
    public string OverallText { get; set; } = "";
    public List<ReportFact> System { get; set; } = new List<ReportFact>();
    public List<HardwarePart> Hardware { get; set; } = new List<HardwarePart>();
    public string? Bios { get; set; }
    public List<HealthItem> Items { get; set; } = new List<HealthItem>();
    public List<CoverageRow> Coverage { get; set; } = new List<CoverageRow>();
    public List<LoadTemperature> Temperatures { get; set; } = new List<LoadTemperature>();
    /// <summary>Cooling efficiency per part; null in reports made before it existed, so their checksum still holds.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CoolingEfficiencyEntry>? CoolingEfficiency { get; set; }
    /// <summary>The long-term reliability score; null in reports made before it existed, so their checksum still holds.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReliabilitySection? Reliability { get; set; }
    public List<DriveHealthFacts> Drives { get; set; } = new List<DriveHealthFacts>();
    public List<BenchmarkFigure> Benchmarks { get; set; } = new List<BenchmarkFigure>();
    public DateTime? BenchmarkUtc { get; set; }
    public List<TestEntry> Tests { get; set; } = new List<TestEntry>();
    public List<CertificateEntry> Certificates { get; set; } = new List<CertificateEntry>();
    public List<ReportFact> Energy { get; set; } = new List<ReportFact>();
    /// <summary>What the whole report cannot tell.</summary>
    public List<string> Limits { get; set; } = new List<string>();
    public string Checksum { get; set; } = "";

    /// <summary>The items that are a problem or worth watching, worst first.</summary>
    [JsonIgnore]
    public List<HealthItem> Problems {
      get {
        List<HealthItem> list = Items.FindAll(i => i.Verdict == HealthVerdict.Watch || i.Verdict == HealthVerdict.Problem);
        list.Sort((a, b) => b.Verdict.CompareTo(a.Verdict));
        return list;
      }
    }

    public static string FileName(DateTime localTime, string extension) {
      return FileStem + localTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + extension;
    }

    // ---- JSON and checksum ------------------------------------------------------------

    private static readonly JsonSerializerOptions Compact = Options(false);
    private static readonly JsonSerializerOptions Indented = Options(true);

    private static JsonSerializerOptions Options(bool indented) {
      JsonSerializerOptions options = new JsonSerializerOptions {
        WriteIndented = indented,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // Non-ASCII stays as text, but < > & ' are escaped, so the JSON is safe inside a <script> block.
        Encoder = JavaScriptEncoder.Create(global::System.Text.Unicode.UnicodeRanges.All),
        MaxDepth = 16,
        NumberHandling = JsonNumberHandling.Strict
      };
      options.Converters.Add(new JsonStringEnumConverter());
      options.MakeReadOnly(true);
      return options;
    }

    /// <summary>The bytes the checksum covers: the compact JSON with an empty checksum.</summary>
    public byte[] Canonical() {
      string saved = Checksum;
      try {
        Checksum = "";
        return JsonSerializer.SerializeToUtf8Bytes(this, Compact);
      } finally {
        Checksum = saved;
      }
    }

    public string ComputeChecksum() {
      return Convert.ToHexString(SHA256.HashData(Canonical())).ToLowerInvariant();
    }

    /// <summary>Sets <see cref="Checksum"/> from the content; call once the report is complete.</summary>
    public void Seal() {
      Checksum = ComputeChecksum();
    }

    public bool VerifyChecksum() {
      return Checksum.Length == 64 && string.Equals(ComputeChecksum(), Checksum, StringComparison.Ordinal);
    }

    public byte[] ToJson(bool indented = true) {
      return JsonSerializer.SerializeToUtf8Bytes(this, indented ? Indented : Compact);
    }

    /// <summary>Reads a report's JSON; throws FormatException when it is not one.</summary>
    public static HealthReport Parse(byte[] json) {
      HealthReport? report;
      try {
        report = JsonSerializer.Deserialize<HealthReport>(json, Compact);
      } catch (JsonException ex) {
        throw new FormatException(TrF("The report file is damaged: {0}", ex.Message), ex);
      } catch (NotSupportedException ex) {
        throw new FormatException(TrF("The report file is damaged: {0}", ex.Message), ex);
      }
      if (report == null || report.Format != FormatName)
        throw new FormatException(Tr("Not a PC health report."));
      if (report.Version > FormatVersion)
        throw new FormatException(Tr("The report was written by a newer version of OHM Bench."));
      return report;
    }

    private const string EmbedStart = "<script type=\"application/json\" id=\"ohm-health-report\">";
    private const string EmbedEnd = "</script>";

    /// <summary>Reads a report from its JSON or HTML file (the HTML carries the JSON).</summary>
    public static HealthReport Load(string path) {
      byte[] data = File.ReadAllBytes(path);
      if (path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase)) {
        string html = Encoding.UTF8.GetString(data);
        int a = html.IndexOf(EmbedStart, StringComparison.Ordinal);
        int b = a < 0 ? -1 : html.IndexOf(EmbedEnd, a + EmbedStart.Length, StringComparison.Ordinal);
        if (a < 0 || b < 0)
          throw new FormatException(Tr("This page is not a PC health report."));
        a += EmbedStart.Length;
        data = Encoding.UTF8.GetBytes(html.Substring(a, b - a));
      } else if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) {
        return Load(Path.ChangeExtension(path, ".json"));
      }
      return Parse(data);
    }

    /// <summary>
    /// Checks a report file: the checksum, and for the page also that it is
    /// exactly what the embedded data produces, so an edited figure on the
    /// page is caught. An image is checked through the JSON beside it.
    /// </summary>
    public static bool VerifyFile(string path) {
      try {
        HealthReport report = Load(path);
        if (!report.VerifyChecksum())
          return false;
        if (path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
          return string.Equals(File.ReadAllText(path, Encoding.UTF8), report.ToHtml(), StringComparison.Ordinal);
        return true;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException ||
        ex is ArgumentException || ex is NotSupportedException) {
        return false;
      }
    }

    // ---- words -------------------------------------------------------------------------

    /// <summary>A text made with Tr, in English (the text itself when English is in use).</summary>
    internal static string English(Func<string> text) {
      if (Translations.Current.IsSource)
        return text();
      using (Translations.Scope(Catalog.English))
        return text();
    }

    /// <summary>The catalog the report's own texts are in.</summary>
    private Catalog LanguageCatalog() {
      return Language == null ? Catalog.English : Translations.Get(Language) ?? Catalog.English;
    }

    public static string VerdictText(HealthVerdict verdict) {
      switch (verdict) {
        case HealthVerdict.Good: return Tr("Good");
        case HealthVerdict.Watch: return Tr("Keep an eye on it");
        case HealthVerdict.Problem: return Tr("Problem");
        default: return Tr("Not enough data");
      }
    }

    public static string ConfidenceText(HealthConfidence confidence) {
      switch (confidence) {
        case HealthConfidence.High: return Tr("High confidence");
        case HealthConfidence.Medium: return Tr("Medium confidence");
        case HealthConfidence.Low: return Tr("Low confidence");
        default: return Tr("No verdict possible");
      }
    }

    /// <summary>
    /// An item's area (stored in English, as it is matched on) in the
    /// current language.
    /// </summary>
    public static string AreaText(string area) {
      switch (area) {
        case "Cooling": return Tr("Cooling");
        case "Drives": return Tr("Drives");
        case "Battery": return Tr("Battery");
        case "Throttling": return Tr("Throttling");
        case "Stability": return Tr("Stability");
        case "Windows errors": return Tr("Windows errors");
        case "Performance": return Tr("Performance");
        case "Crashes": return Tr("Crashes");
        case "Power supply": return Tr("Power supply");
        case "Updates": return Tr("Updates");
        case "Fans": return Tr("Fans");
        case "Changes over time": return Tr("Changes over time");
        default: return area;
      }
    }

    /// <summary>A load band (stored in English, as it is matched on) in the current language.</summary>
    public static string BandText(string band) {
      switch (band) {
        case "Idle": return TrC("load", "Idle");
        case "Light": return TrC("load", "Light");
        case "Medium": return TrC("load", "Medium");
        case "Heavy": return TrC("load", "Heavy");
        default: return band;
      }
    }

    /// <summary>"idle load" and so on, for a band stored in English.</summary>
    public static string BandLoadText(string band) {
      switch (band) {
        case "Idle": return Tr("idle load");
        case "Light": return Tr("light load");
        case "Medium": return Tr("medium load");
        case "Heavy": return Tr("heavy load");
        default: return band.ToLowerInvariant() + " load";
      }
    }

    /// <summary>A benchmark figure's name (stored in English, as it is matched on) in the current language.</summary>
    public static string FigureText(string name) {
      switch (name) {
        case "Processor, one core": return Tr("Processor, one core");
        case "Processor, all cores": return Tr("Processor, all cores");
        case "Memory read": return Tr("Memory read");
        case "Memory write": return Tr("Memory write");
        case "Memory copy": return Tr("Memory copy");
        case "Memory latency": return Tr("Memory latency");
        case "Graphics card": return Tr("Graphics card");
        default: return name;
      }
    }

    internal static string VerdictClass(HealthVerdict verdict) {
      switch (verdict) {
        case HealthVerdict.Good: return "good";
        case HealthVerdict.Watch: return "watch";
        case HealthVerdict.Problem: return "bad";
        default: return "none";
      }
    }

    // ---- HTML --------------------------------------------------------------------------

    /// <summary>The certificate-like page. The same report always gives the same bytes.</summary>
    public string ToHtml() {
      // In the report's own language, so a saved page can be checked whatever language is in use now.
      using (Translations.Scope(LanguageCatalog()))
        return Html();
    }

    private string Html() {
      CultureInfo c = CultureInfo.InvariantCulture;
      StringBuilder sb = new StringBuilder();
      string E(string? s) => ReportHtml.E(s);
      string T(string s) => ReportHtml.T(s);
      ReportHtml.Begin(sb, TrF("PC health report {0}", Id), Tr("PC health report"),
        "OHM Bench " + AppVersion + " · " + Id);

      sb.Append("<section class=\"card ").Append(VerdictClass(Overall)).Append("\"><div class=\"verdict\"><span class=\"lamp\"></span>")
        .Append(E(VerdictText(Overall))).Append("</div>\n<p class=\"muted\" style=\"margin:6px 0 0\">").Append(E(OverallText)).Append("</p>\n");
      sb.Append("<p class=\"caption\" style=\"margin:6px 0 0\">")
        .Append(ReportHtml.F(Tr("Made {0} on this PC. Every verdict below lists what it rests on, how sure it is and what it cannot tell."),
          ReportHtml.Date(CreatedUtc))).Append("</p></section>\n");

      Reliability?.AppendHtml(sb);

      sb.Append("<div class=\"grid\">\n<section class=\"card\"><h2>").Append(T(Tr("This PC"))).Append("</h2><table>");
      foreach (ReportFact f in System)
        sb.Append("<tr><td class=\"k\">").Append(E(f.Label)).Append("</td><td>").Append(E(f.Value)).Append("</td></tr>");
      sb.Append("</table></section>\n<section class=\"card\"><h2>").Append(T(Tr("At a glance"))).Append("</h2><table>");
      foreach (HealthItem item in Items)
        sb.Append("<tr class=\"").Append(VerdictClass(item.Verdict)).Append("\"><td class=\"k\"><span class=\"lamp\"></span>")
          .Append(E(item.Name)).Append("</td><td>").Append(E(VerdictText(item.Verdict))).Append("</td></tr>");
      sb.Append("</table></section>\n</div>\n");

      List<HealthItem> problems = Problems;
      sb.Append("<section class=\"card\" style=\"margin-top:12px\"><h2>").Append(T(Tr("Problems found"))).Append("</h2>");
      if (problems.Count == 0)
        sb.Append("<p class=\"muted\" style=\"margin:0\">")
          .Append(T(Tr("None in what could be measured. Parts without enough data are listed below as such."))).Append("</p>");
      foreach (HealthItem p in problems)
        Item(sb, p);
      sb.Append("</section>\n");

      sb.Append("<section class=\"card\"><h2>").Append(T(Tr("Component health"))).Append("</h2>");
      foreach (HealthItem item in Items)
        if (item.Verdict != HealthVerdict.Watch && item.Verdict != HealthVerdict.Problem)
          Item(sb, item);
      if (problems.Count > 0)
        sb.Append("<p class=\"caption\">").Append(T(Tr("The parts with problems are described above."))).Append("</p>");
      sb.Append("</section>\n");

      if (Coverage.Count > 0) {
        sb.Append("<section class=\"card\"><h2>").Append(T(Tr("Sensor coverage"))).Append("</h2><p class=\"caption\" style=\"margin:0 0 8px\">")
          .Append(T(Tr("Measured readings come from the part's own sensor. Estimated ones are worked out by OHM Bench. " +
            "Unsupported means the part cannot report it here."))).Append("</p><table><tr><th>").Append(T(Tr("Part")))
          .Append("</th><th>").Append(T(Tr("Measured"))).Append("</th><th>").Append(T(Tr("Estimated"))).Append("</th><th>")
          .Append(T(Tr("Unsupported"))).Append("</th></tr>");
        foreach (CoverageRow row in Coverage) {
          sb.Append("<tr><td><span class=\"chip\">").Append(E(row.Kind)).Append("</span> ").Append(E(row.Part));
          if (!string.IsNullOrEmpty(row.Note))
            sb.Append("<div class=\"caption\">").Append(E(row.Note)).Append("</div>");
          sb.Append("</td><td class=\"small\">").Append(E(Join(row.Measured))).Append("</td><td class=\"small note\">")
            .Append(E(Join(Concat(row.Estimated, row.Calibrated, Tr(" (calibrated)"))))).Append("</td><td class=\"small muted\">")
            .Append(E(Join(row.Unsupported))).Append("</td></tr>");
        }
        sb.Append("</table></section>\n");
      }

      if (Temperatures.Count > 0) {
        sb.Append("<section class=\"card\"><h2>").Append(T(Tr("Temperatures by load"))).Append("</h2><p class=\"caption\" style=\"margin:0 0 8px\">")
          .Append(T(Tr("Averages over the recent days at each load, learned by cooling health. Measured."))).Append("</p>")
          .Append("<table><tr><th>").Append(T(Tr("Part"))).Append("</th><th>").Append(T(Tr("Load"))).Append("</th><th class=\"n\">")
          .Append(T(Tr("Average"))).Append("</th><th class=\"n\">").Append(T(Tr("Highest"))).Append("</th><th class=\"n\">")
          .Append(T(Tr("Hours"))).Append("</th></tr>");
        foreach (LoadTemperature t in Temperatures)
          sb.Append("<tr><td>").Append(E(t.Component)).Append("</td><td>").Append(E(BandText(t.Band))).Append("</td><td class=\"n\">")
            .Append(t.MeanCelsius.ToString("0.0", c)).Append(" °C</td><td class=\"n\">").Append(t.MaxCelsius.ToString("0", c))
            .Append(" °C</td><td class=\"n\">").Append(t.Hours.ToString("0.#", c)).Append("</td></tr>");
        sb.Append("</table></section>\n");
      }

      CoolingEfficiencySection.AppendHtml(sb, CoolingEfficiency);

      if (Drives.Count > 0) {
        sb.Append("<section class=\"card\"><h2>").Append(T(Tr("Drives"))).Append("</h2><table><tr><th>").Append(T(Tr("Drive")))
          .Append("</th><th>").Append(T(Tr("Health"))).Append("</th><th class=\"n\">").Append(T(Tr("Life left")))
          .Append("</th><th class=\"n\">").Append(T(Tr("Written"))).Append("</th><th class=\"n\">").Append(T(Tr("Powered on")))
          .Append("</th><th class=\"n\">").Append(T(Tr("Media errors"))).Append("</th></tr>");
        foreach (DriveHealthFacts d in Drives)
          sb.Append("<tr class=\"").Append(VerdictClass(d.Verdict)).Append("\"><td>").Append(E(d.Name)).Append("</td><td><span class=\"lamp\"></span>")
            .Append(E(VerdictText(d.Verdict))).Append("</td><td class=\"n\">").Append(d.LifeRemainingPercent.HasValue ? d.LifeRemainingPercent.Value.ToString("0", c) + " %" : "–")
            .Append("</td><td class=\"n\">").Append(d.WrittenTerabytes.HasValue ? d.WrittenTerabytes.Value.ToString("0.0", c) + " TB" : "–")
            .Append("</td><td class=\"n\">").Append(d.PowerOnHours.HasValue ? d.PowerOnHours.Value.ToString("N0", c) + " h" : "–")
            .Append("</td><td class=\"n\">").Append(d.MediaErrors.HasValue ? d.MediaErrors.Value.ToString("0", c) : "–").Append("</td></tr>");
        sb.Append("</table></section>\n");
      }

      if (Tests.Count > 0 || Certificates.Count > 0) {
        sb.Append("<section class=\"card\"><h2>").Append(T(Tr("Stability tests"))).Append("</h2>");
        if (Certificates.Count > 0) {
          sb.Append("<table><tr><th>").Append(T(Tr("Certificate"))).Append("</th><th>").Append(T(Tr("Test")))
            .Append("</th><th class=\"n\">").Append(T(Tr("Length"))).Append("</th><th>").Append(T(Tr("Issued")))
            .Append("</th><th>").Append(T(Tr("Checksum"))).Append("</th></tr>");
          foreach (CertificateEntry cert in Certificates)
            sb.Append("<tr><td><code>").Append(E(cert.Id)).Append("</code></td><td>").Append(E(cert.Test)).Append("</td><td class=\"n\">")
              .Append(ReportHtml.F(Tr("{0} min"), cert.Minutes.ToString("0", c))).Append("</td><td>").Append(cert.IssuedUtc.ToString("yyyy-MM-dd", c))
              .Append("</td><td>").Append(cert.ChecksumValid ? "<span class=\"up\">" + T(Tr("Valid")) + "</span>"
                : "<span class=\"down\">" + T(Tr("Does not match")) + "</span>").Append("</td></tr>");
          sb.Append("</table>");
        }
        if (Tests.Count > 0) {
          sb.Append("<table style=\"margin-top:10px\"><tr><th>").Append(T(Tr("Date"))).Append("</th><th>").Append(T(Tr("Test")))
            .Append("</th><th>").Append(T(Tr("Result"))).Append("</th><th class=\"n\">").Append(T(Tr("Length")))
            .Append("</th><th class=\"n\">").Append(T(Tr("Errors"))).Append("</th><th class=\"n\">WHEA</th></tr>");
          foreach (TestEntry t in Tests)
            sb.Append("<tr><td>").Append(t.StartedUtc.ToString("yyyy-MM-dd", c)).Append("</td><td>").Append(E(t.Test)).Append("</td><td>")
              .Append(E(t.Result)).Append("</td><td class=\"n\">").Append(ReportHtml.F(Tr("{0} min"), t.Minutes.ToString("0", c))).Append("</td><td class=\"n\">")
              .Append(t.Errors.ToString(c)).Append("</td><td class=\"n\">").Append(t.WheaErrors.ToString(c)).Append("</td></tr>");
          sb.Append("</table>");
        }
        sb.Append("</section>\n");
      }

      if (Benchmarks.Count > 0) {
        sb.Append("<section class=\"card\"><h2>").Append(T(Tr("Benchmarks"))).Append("</h2><p class=\"caption\" style=\"margin:0 0 8px\">")
          .Append(BenchmarkUtc.HasValue
            ? ReportHtml.F(Tr("Latest run, {0}, against the median of up to five earlier runs. A few per cent either way is normal."),
              BenchmarkUtc.Value.ToString("yyyy-MM-dd", c))
            : T(Tr("Latest run, against the median of up to five earlier runs. A few per cent either way is normal."))).Append("</p>")
          .Append("<table><tr><th>").Append(T(Tr("Figure"))).Append("</th><th class=\"n\">").Append(T(Tr("Latest")))
          .Append("</th><th class=\"n\">").Append(T(Tr("Earlier"))).Append("</th><th class=\"n\">").Append(T(Tr("Change"))).Append("</th></tr>");
        foreach (BenchmarkFigure b in Benchmarks) {
          sb.Append("<tr><td>").Append(E(FigureText(b.Name))).Append("</td><td class=\"n\">").Append(b.Latest.ToString("#,0.#", c)).Append(' ').Append(E(b.Unit))
            .Append("</td><td class=\"n\">").Append(b.Earlier.HasValue ? b.Earlier.Value.ToString("#,0.#", c) + " " + E(b.Unit) : "–").Append("</td><td class=\"n\">");
          if (b.Earlier.HasValue && b.Earlier.Value > 0) {
            double change = (b.Latest - b.Earlier.Value) / b.Earlier.Value * 100;
            bool better = b.HigherIsBetter ? change > 0 : change < 0;
            sb.Append("<span class=\"").Append(Math.Abs(change) < 5 ? "muted" : better ? "up" : "down").Append("\">")
              .Append(change >= 0 ? "+" : "−").Append(Math.Abs(change).ToString("0.#", c)).Append(" %</span>");
          } else {
            sb.Append('–');
          }
          sb.Append("</td></tr>");
        }
        sb.Append("</table></section>\n");
      }

      if (Energy.Count > 0) {
        sb.Append("<section class=\"card\"><h2>").Append(T(Tr("Energy"))).Append("</h2><table>");
        foreach (ReportFact f in Energy)
          sb.Append("<tr><td class=\"k\">").Append(E(f.Label)).Append("</td><td>").Append(E(f.Value)).Append("</td></tr>");
        sb.Append("</table></section>\n");
      }

      if (Limits.Count > 0) {
        sb.Append("<section class=\"card\"><h2>").Append(T(Tr("What this report cannot tell"))).Append("</h2><ul>");
        foreach (string l in Limits)
          sb.Append("<li>").Append(E(l)).Append("</li>");
        sb.Append("</ul></section>\n");
      }

      sb.Append("<footer><p>").Append(T(Tr("Checksum (SHA-256 over the report's data):"))).Append(" <code>").Append(E(Checksum)).Append("</code></p>\n");
      sb.Append("<p>").Append(T(Tr("The checksum shows whether this file was changed after it was written. It is not a signature: it cannot " +
        "prove who made the file. OHM Bench checks it when you compare or open a report. No user name, " +
        "computer name or serial numbers are in this report."))).Append("</p></footer>\n");
      sb.Append(EmbedStart).Append(Encoding.UTF8.GetString(ToJson(false))).Append(EmbedEnd).Append('\n');
      ReportHtml.End(sb);
      return sb.ToString();
    }

    private static void Item(StringBuilder sb, HealthItem item) {
      string E(string? s) => ReportHtml.E(s);
      sb.Append("<div class=\"").Append(VerdictClass(item.Verdict)).Append("\" style=\"padding:10px 0;border-top:1px solid var(--border)\">");
      sb.Append("<div><span class=\"lamp\"></span><strong>").Append(E(item.Name)).Append("</strong> <span class=\"chip\">")
        .Append(E(AreaText(item.Area))).Append("</span> <span class=\"chip\">").Append(E(ConfidenceText(item.Confidence))).Append("</span></div>");
      sb.Append("<p style=\"margin:4px 0 0\">").Append(E(item.Headline)).Append("</p>");
      if (item.Evidence.Count > 0) {
        sb.Append("<ul class=\"small\">");
        foreach (string e in item.Evidence)
          sb.Append("<li>").Append(E(e)).Append("</li>");
        sb.Append("</ul>");
      }
      if (!string.IsNullOrEmpty(item.Limits))
        sb.Append("<p class=\"caption\" style=\"margin:4px 0 0\">").Append(ReportHtml.F(Tr("Limits: {0}"), item.Limits)).Append("</p>");
      sb.Append("</div>");
    }

    private static string Join(IReadOnlyList<string> list) {
      return list.Count == 0 ? "–" : string.Join(", ", list);
    }

    private static List<string> Concat(IReadOnlyList<string> a, IReadOnlyList<string> b, string suffix) {
      List<string> list = new List<string>(a);
      foreach (string s in b)
        list.Add(s + suffix);
      return list;
    }

    // ---- saving --------------------------------------------------------------------------

    /// <summary>
    /// Writes the JSON and HTML (and the image, when a renderer is given)
    /// into <paramref name="folder"/> and returns their paths. Seals first.
    /// </summary>
    public (string Json, string Html, string? Png) Save(string folder, DateTime localTime, Func<HealthReport, string, bool>? image) {
      Seal();
      Directory.CreateDirectory(folder);
      string stem = FileName(localTime, "");
      string json = Path.Combine(folder, stem + ".json");
      for (int n = 2; File.Exists(json); n++) {
        stem = FileName(localTime, "") + "-" + n.ToString(CultureInfo.InvariantCulture);
        json = Path.Combine(folder, stem + ".json");
      }
      string html = Path.Combine(folder, stem + ".html");
      string png = Path.Combine(folder, stem + ".png");
      Maintenance.DataPathGuard.Check(json);
      Maintenance.DataPathGuard.Check(html);
      Maintenance.DataPathGuard.Check(png);
      File.WriteAllBytes(json, ToJson(true));
      File.WriteAllText(html, ToHtml(), new UTF8Encoding(false));
      bool hasImage = false;
      if (image != null) {
        try {
          hasImage = image(this, png);
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
          ex is InvalidOperationException || ex is global::System.Runtime.InteropServices.ExternalException) {
          hasImage = false;
        }
      }
      return (json, html, hasImage ? png : null);
    }

    /// <summary>Saved reports in a folder, newest first, with their files; damaged ones are skipped.</summary>
    public static List<(HealthReport Report, string Path)> List(string folder) {
      List<(HealthReport, string)> list = new List<(HealthReport, string)>();
      if (!Directory.Exists(folder))
        return list;
      string[] files;
      try {
        files = Directory.GetFiles(folder, FileStem + "*.json");
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return list;
      }
      foreach (string file in files) {
        try {
          list.Add((Load(file), file));
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException) {
        }
      }
      list.Sort((a, b) => b.Item1.CreatedUtc.CompareTo(a.Item1.CreatedUtc));
      return list;
    }
  }
}
