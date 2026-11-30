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
using System.Text;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>
  /// The project's addresses on GitHub that the application opens itself.
  ///
  /// The repository is to be renamed to babuskaruska/ohm-bench after the
  /// 1.0.1 release. GitHub redirects every address of the old name to the
  /// new one, so <see cref="RepositoryUrl"/> keeps the name that works today
  /// and keeps working after the rename; both names are trusted, so links
  /// built from either pass <see cref="IsTrusted"/>. Switch
  /// <see cref="RepositoryUrl"/> to <see cref="RenamedRepositoryUrl"/> once
  /// the rename is done.
  /// </summary>
  public static class CommunityLinks {

    public const string RepositoryUrl = "https://github.com/babuskaruska/openhardwaremonitor-2026";
    public const string RenamedRepositoryUrl = "https://github.com/babuskaruska/ohm-bench";

    /// <summary>The repositories whose addresses the application may open, the current name first.</summary>
    public static readonly IReadOnlyList<string> TrustedRepositoryUrls = new[] { RepositoryUrl, RenamedRepositoryUrl };

    public const string NewIssueUrl = RepositoryUrl + "/issues/new";
    public const string HardwareReportTemplate = "hardware-report.yml";
    public const string HardwareListUrl = RepositoryUrl + "/blob/master/docs/HARDWARE.md";

    /// <summary>True for an https address inside one of the trusted repositories.</summary>
    public static bool IsTrusted(string? url) {
      if (string.IsNullOrEmpty(url))
        return false;
      foreach (string root in TrustedRepositoryUrls)
        if (url!.Length > root.Length && url.StartsWith(root, StringComparison.Ordinal) &&
          (url[root.Length] == '/' || url[root.Length] == '?'))
          return true;
      return false;
    }
  }

  /// <summary>One sensor over the sample: its range, average, source and quality.</summary>
  public sealed class SensorSampleRow {
    public string Part { get; init; } = "";
    /// <summary>A sub-device of the part (a memory module, a fan controller), or empty.</summary>
    public string SubPart { get; init; } = "";
    public string Sensor { get; init; } = "";
    public SensorType Type { get; init; }
    public int Readings { get; init; }
    public double Min { get; init; } = double.NaN;
    public double Average { get; init; } = double.NaN;
    public double Max { get; init; } = double.NaN;
    public ReportSensorSource Source { get; init; }
    /// <summary>The sensor's own quality note ("dropped out several times"), or null when it reads well.</summary>
    public string? Quality { get; init; }

    public bool HasReading => Readings > 0;
  }

  /// <summary>
  /// Collects every sensor's readings over a short time (the hardware
  /// verification uses a minute): the lowest, the average and the highest,
  /// with the source and quality the sensor reports. Network adapters are
  /// left out: their names can be personal and they say nothing about the
  /// hardware support. Call <see cref="Observe(IComputer)"/> on the thread
  /// that owns the sensor tree (under the hardware lock), about once a second.
  /// </summary>
  public sealed class SensorSampler {

    private sealed class Accumulator {
      public string Part = "", SubPart = "", Sensor = "";
      public HardwareType PartType;
      public SensorType Type;
      public int Order;
      public int Count;
      public double Sum, Min = double.PositiveInfinity, Max = double.NegativeInfinity;
      public ReportSensorSource Source;
      public string? Quality;
    }

    private readonly Dictionary<string, Accumulator> sensors = new Dictionary<string, Accumulator>(StringComparer.Ordinal);
    private readonly Dictionary<string, HardwareType> parts = new Dictionary<string, HardwareType>(StringComparer.Ordinal);
    private readonly List<string> partOrder = new List<string>();

    /// <summary>How many times the sensors were read.</summary>
    public int Rounds { get; private set; }
    public DateTime? FirstUtc { get; private set; }
    public DateTime? LastUtc { get; private set; }

    /// <summary>The time between the first and the last round.</summary>
    public TimeSpan Span => FirstUtc.HasValue && LastUtc.HasValue ? LastUtc.Value - FirstUtc.Value : TimeSpan.Zero;

    public void Observe(IComputer computer) {
      Observe(computer, DateTime.UtcNow);
    }

    public void Observe(IComputer computer, DateTime utc) {
      IHardware[] roots;
      try {
        roots = computer.Hardware ?? Array.Empty<IHardware>();
      } catch (Exception) {
        return;
      }
      foreach (IHardware root in roots) {
        if (root.HardwareType == HardwareType.Network)
          continue;
        Visit(root, root, "");
      }
      Rounds++;
      FirstUtc ??= utc;
      LastUtc = utc;
    }

    private void Visit(IHardware root, IHardware hardware, string subPart) {
      string part = root.Name ?? "";
      if (!parts.ContainsKey(part)) {
        parts[part] = root.HardwareType;
        partOrder.Add(part);
      }
      foreach (ISensor s in InventoryBuilder.Sensors(hardware)) {
        string id;
        try {
          id = s.Identifier.ToString();
        } catch (Exception) {
          continue;
        }
        if (!sensors.TryGetValue(id, out Accumulator? a)) {
          a = new Accumulator {
            Part = part, PartType = root.HardwareType, SubPart = subPart, Sensor = SafeName(s), Type = s.SensorType,
            Order = sensors.Count
          };
          sensors[id] = a;
        }
        float? value = s.Value;
        if (value.HasValue && float.IsFinite(value.Value)) {
          a.Count++;
          a.Sum += value.Value;
          a.Min = Math.Min(a.Min, value.Value);
          a.Max = Math.Max(a.Max, value.Value);
          a.Source = SensorSourceAdapter.Of(s, null);
        }
        try {
          a.Quality = s.Quality == SensorQuality.Good ? null : s.QualityReason;
        } catch (Exception) {
          a.Quality = null;
        }
      }
      IHardware[] subs;
      try {
        subs = hardware.SubHardware ?? Array.Empty<IHardware>();
      } catch (Exception) {
        subs = Array.Empty<IHardware>();
      }
      foreach (IHardware sub in subs)
        Visit(root, sub, sub.Name ?? "");
    }

    /// <summary>The name the hardware gives the sensor: a name the user typed may be personal.</summary>
    private static string SafeName(ISensor s) {
      try {
        string name = s.DefaultName;
        return string.IsNullOrEmpty(name) ? s.Name ?? "" : name;
      } catch (Exception) {
        return s.Name ?? "";
      }
    }

    /// <summary>The parts in the order they were found, with their type.</summary>
    public IEnumerable<(string Part, HardwareType Type)> Parts {
      get {
        foreach (string p in partOrder)
          yield return (p, parts[p]);
      }
    }

    /// <summary>Every sensor seen, in the order the parts list them.</summary>
    public List<SensorSampleRow> Rows() {
      List<Accumulator> list = new List<Accumulator>(sensors.Values);
      list.Sort((x, y) => {
        int px = partOrder.IndexOf(x.Part), py = partOrder.IndexOf(y.Part);
        return px != py ? px.CompareTo(py) : x.Order.CompareTo(y.Order);
      });
      List<SensorSampleRow> rows = new List<SensorSampleRow>(list.Count);
      foreach (Accumulator a in list)
        rows.Add(new SensorSampleRow {
          Part = a.Part, SubPart = a.SubPart, Sensor = a.Sensor, Type = a.Type, Readings = a.Count,
          Min = a.Count > 0 ? a.Min : double.NaN,
          Average = a.Count > 0 ? a.Sum / a.Count : double.NaN,
          Max = a.Count > 0 ? a.Max : double.NaN,
          Source = a.Count > 0 ? a.Source : ReportSensorSource.Unsupported,
          Quality = a.Quality
        });
      return rows;
    }
  }

  /// <summary>What the hardware verification says about this copy and its access.</summary>
  public sealed class VerificationFacts {
    public string AppVersion { get; init; } = "";
    public string ProductName { get; init; } = "OHM Bench";
    public AccessTier Tier { get; init; }
    public bool Elevated { get; init; }
    public bool PawnIoInstalled { get; init; }
    /// <summary>"2.2.0", or null when PawnIO is not installed.</summary>
    public string? PawnIoVersion { get; init; }
    public string? Windows { get; init; }
  }

  /// <summary>One part in the verification: its sensors over the sample and what it does not report.</summary>
  public sealed class VerificationPart {
    /// <summary>CPU, GPU, MB, RAM, SSD, BAT, USB, PC.</summary>
    public string Kind { get; init; } = "";
    public string Name { get; init; } = "";
    public List<SensorSampleRow> Sensors { get; } = new List<SensorSampleRow>();
    /// <summary>Kinds of reading people expect from this part that it did not give.</summary>
    public List<string> Missing { get; } = new List<string>();
    public string? Note { get; init; }
  }

  /// <summary>
  /// "Help verify your hardware": an anonymous account of the parts, the
  /// access, and every sensor over a short sample, as plain text to read
  /// in full before it goes anywhere, and the address of a prefilled GitHub
  /// issue (hardware-report.yml). Nothing is sent: the user saves the text
  /// and opens the issue page in the browser.
  ///
  /// <para>Privacy: the hardware report is built without serial numbers;
  /// sensors carry their own names, not the user's renames; network
  /// adapters are left out; and every line passes the privacy filter, which
  /// removes user and computer names, paths, addresses and product keys.</para>
  /// </summary>
  public sealed class HardwareVerificationReport {

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    public const string FileStem = "OHM-Bench-hardware-verification-";

    /// <summary>The title prefix of the hardware-report issue template.</summary>
    public const string TitlePrefix = "[Hardware report]: ";

    /// <summary>
    /// The longest address the issue link may have. GitHub answers "414 URI
    /// too long" somewhere above 8 KB, and some chat and mail clients cut
    /// shorter ones; the sensor list is shortened to stay under this.
    /// </summary>
    public const int MaxUrlLength = IssueLink.MaxUrlLength;

    public const string AttachNote = "Attach the saved file for the full list.";

    // The template's field ids (.github/ISSUE_TEMPLATE/hardware-report.yml).
    public const string VersionField = "version";
    public const string WindowsField = "windows";
    public const string HardwareField = "hardware";
    public const string AccessField = "access";
    public const string FilesField = "files";

    // The access dropdown's options, word for word: GitHub picks an option only on an exact match.
    public const string AccessBasic = "Basic (no PawnIO, or not as administrator)";
    public const string AccessFull = "Full (PawnIO and administrator)";

    public DateTime CreatedUtc { get; init; }
    public VerificationFacts Facts { get; private set; } = new VerificationFacts();
    /// <summary>"Processor: …", "Motherboard: …", one per line, from the hardware report's summary.</summary>
    public List<(string Label, string Value)> Summary { get; } = new List<(string, string)>();
    public List<VerificationPart> Parts { get; } = new List<VerificationPart>();
    public int SampleRounds { get; init; }
    public TimeSpan SampleSpan { get; init; }

    public static string FileName(DateTime localTime) {
      return FileStem + localTime.ToString("yyyyMMdd-HHmmss", C) + ".txt";
    }

    public int SensorCount {
      get {
        int n = 0;
        foreach (VerificationPart p in Parts)
          n += p.Sensors.Count;
        return n;
      }
    }

    /// <summary>
    /// Puts the report together. <paramref name="inventory"/> must be built
    /// without serial numbers (it is refused otherwise); every text passes
    /// <paramref name="filter"/>.
    /// </summary>
    public static HardwareVerificationReport Build(InventoryReport inventory, IReadOnlyList<CoverageRow>? coverage,
      SensorSampler sample, VerificationFacts facts, PrivacyFilter? filter, DateTime utc) {
      if (inventory == null)
        throw new ArgumentNullException(nameof(inventory));
      if (sample == null)
        throw new ArgumentNullException(nameof(sample));
      if (inventory.IncludesSerialNumbers)
        throw new ArgumentException("The verification never includes serial numbers.", nameof(inventory));
      filter ??= PrivacyFilter.Current;
      string F(string? s) => filter.Scrub(s ?? "").Trim();

      HardwareVerificationReport report = new HardwareVerificationReport {
        CreatedUtc = utc,
        SampleRounds = sample.Rounds,
        SampleSpan = sample.Span
      };
      report.Facts = new VerificationFacts {
        AppVersion = F(facts.AppVersion), ProductName = facts.ProductName, Tier = facts.Tier, Elevated = facts.Elevated,
        PawnIoInstalled = facts.PawnIoInstalled, PawnIoVersion = facts.PawnIoVersion == null ? null : F(facts.PawnIoVersion),
        Windows = facts.Windows == null ? null : F(facts.Windows)
      };
      foreach (string line in inventory.ToSummary().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)) {
        int colon = line.IndexOf(": ", StringComparison.Ordinal);
        if (colon <= 0 || line.StartsWith("Report:", StringComparison.Ordinal))
          continue;
        report.Summary.Add((line.Substring(0, colon), F(line.Substring(colon + 2))));
      }
      if (string.IsNullOrEmpty(report.Facts.Windows)) {
        foreach ((string label, string value) in report.Summary)
          if (label == "Windows")
            report.Facts = new VerificationFacts {
              AppVersion = report.Facts.AppVersion, ProductName = report.Facts.ProductName, Tier = report.Facts.Tier,
              Elevated = report.Facts.Elevated, PawnIoInstalled = report.Facts.PawnIoInstalled,
              PawnIoVersion = report.Facts.PawnIoVersion, Windows = value
            };
      }

      Dictionary<string, VerificationPart> byName = new Dictionary<string, VerificationPart>(StringComparer.Ordinal);
      foreach ((string name, HardwareType type) in sample.Parts) {
        CoverageRow? row = null;
        if (coverage != null)
          foreach (CoverageRow r in coverage)
            if (r.Part == name)
              row = r;
        VerificationPart part = new VerificationPart {
          Kind = SensorCoverage.Code(type), Name = F(name), Note = row?.Note == null ? null : F(row.Note)
        };
        if (row != null)
          part.Missing.AddRange(row.Unsupported);
        byName[name] = part;
        report.Parts.Add(part);
      }
      foreach (SensorSampleRow s in sample.Rows()) {
        if (!byName.TryGetValue(s.Part, out VerificationPart? part))
          continue;
        part.Sensors.Add(new SensorSampleRow {
          Part = part.Name, SubPart = F(s.SubPart), Sensor = F(s.Sensor), Type = s.Type, Readings = s.Readings,
          Min = s.Min, Average = s.Average, Max = s.Max, Source = s.Source, Quality = s.Quality == null ? null : F(s.Quality)
        });
      }
      report.Parts.RemoveAll(p => p.Sensors.Count == 0 && p.Missing.Count == 0);
      return report;
    }

    // ---- words -------------------------------------------------------------------------

    public static string AccessText(VerificationFacts facts) {
      if (facts.Tier == AccessTier.Deep)
        return "Full: PawnIO " + (facts.PawnIoVersion ?? "") + (facts.Elevated ? ", as administrator" : "");
      if (facts.PawnIoInstalled)
        return "Basic: PawnIO " + (facts.PawnIoVersion ?? "") + " is installed, but " +
          (facts.Elevated ? "its modules are not loaded" : "the application does not run as administrator");
      return "Basic: PawnIO is not installed" + (facts.Elevated ? "" : ", not as administrator");
    }

    public static string SourceText(ReportSensorSource source) {
      switch (source) {
        case ReportSensorSource.Estimated: return "estimated";
        case ReportSensorSource.Calibrated: return "calibrated";
        case ReportSensorSource.Unsupported: return "no reading";
        default: return "measured";
      }
    }

    public static string Value(double value, SensorType type) {
      if (double.IsNaN(value))
        return "–";
      int decimals = SensorTypeInfo.Decimals(type);
      string unit = type == SensorType.Limit ? "" : SensorTypeInfo.Unit(type);
      string number = value.ToString("F" + decimals.ToString(C), C);
      return unit.Length > 0 ? number + " " + unit : number;
    }

    private static string TypeName(SensorType type) {
      return type == SensorType.Limit ? "Limit (1 = held back)" : type.ToString();
    }

    public string SampleText {
      get {
        double seconds = Math.Round(SampleSpan.TotalSeconds);
        return SampleRounds <= 1 ? "one reading"
          : SampleRounds.ToString(C) + " readings over " + seconds.ToString("0", C) + " s";
      }
    }

    /// <summary>The whole report as plain text, the same as the saved file. Markdown tables, so it reads well on GitHub.</summary>
    public string ToText() {
      StringBuilder sb = new StringBuilder();
      sb.Append(Facts.ProductName).Append(" hardware verification report\n");
      sb.Append("Made ").Append(CreatedUtc.ToString("yyyy-MM-dd HH:mm", C)).Append(" UTC. ")
        .Append("No serial numbers, user name or computer name are in it.\n\n");

      sb.Append("## This copy\n");
      sb.Append("- App version: ").Append(Facts.AppVersion).Append('\n');
      sb.Append("- Sensor access: ").Append(AccessText(Facts)).Append('\n');
      sb.Append("- PawnIO: ").Append(Facts.PawnIoInstalled ? Facts.PawnIoVersion ?? "installed" : "not installed").Append('\n');
      if (!string.IsNullOrEmpty(Facts.Windows))
        sb.Append("- Windows: ").Append(Facts.Windows).Append('\n');
      sb.Append("- Sensor sample: ").Append(SampleText).Append('\n');

      sb.Append("\n## Hardware\n");
      foreach ((string label, string value) in Summary)
        if (!IsCopyFact(label))
          sb.Append("- ").Append(label).Append(": ").Append(value).Append('\n');

      sb.Append("\n## Sensors\n");
      sb.Append("Lowest, average and highest over the sample. \"Measured\" comes from the part's own sensor; " +
        "\"estimated\" is worked out by the application.\n");
      foreach (VerificationPart part in Parts) {
        sb.Append("\n### ").Append(part.Kind).Append(" · ").Append(part.Name).Append('\n');
        if (part.Sensors.Count > 0) {
          sb.Append("| Sensor | Type | Min | Avg | Max | Source | Quality |\n");
          sb.Append("|---|---|---:|---:|---:|---|---|\n");
          foreach (SensorSampleRow s in part.Sensors) {
            sb.Append("| ").Append(Cell(s.SubPart.Length > 0 ? s.SubPart + " › " + s.Sensor : s.Sensor))
              .Append(" | ").Append(TypeName(s.Type))
              .Append(" | ").Append(Value(s.Min, s.Type))
              .Append(" | ").Append(Value(s.Average, s.Type))
              .Append(" | ").Append(Value(s.Max, s.Type))
              .Append(" | ").Append(SourceText(s.Source))
              .Append(" | ").Append(s.HasReading ? Cell(s.Quality ?? "good") : "–").Append(" |\n");
          }
        }
        sb.Append("Missing: ").Append(part.Missing.Count == 0 ? "nothing expected is missing" : string.Join(", ", part.Missing)).Append('\n');
        if (!string.IsNullOrEmpty(part.Note))
          sb.Append("Note: ").Append(part.Note).Append('\n');
      }

      sb.Append("\n## What to add by hand\n");
      sb.Append("Which readings match the BIOS, the manufacturer's tool or another monitor, and which look wrong.\n");
      return sb.ToString();
    }

    /// <summary>Windows and the access are listed under "This copy" and have their own issue fields.</summary>
    private static bool IsCopyFact(string label) => label == "Windows" || label == "Sensor access";

    private static string Cell(string text) {
      return text.Replace("|", "/").Replace("\r", " ").Replace("\n", " ");
    }

    /// <summary>One compact line per sensor, for the issue: "CPU Package (Temperature): 38.0 / 41.2 / 52.0 °C".</summary>
    private static string CompactLine(SensorSampleRow s) {
      string name = s.SubPart.Length > 0 ? s.SubPart + " › " + s.Sensor : s.Sensor;
      if (!s.HasReading)
        return name + " (" + s.Type + "): no reading";
      string unit = s.Type == SensorType.Limit ? "" : SensorTypeInfo.Unit(s.Type);
      int d = SensorTypeInfo.Decimals(s.Type);
      string f = "F" + d.ToString(C);
      string line = name + " (" + s.Type + "): " + s.Min.ToString(f, C) + " / " + s.Average.ToString(f, C) + " / " +
        s.Max.ToString(f, C) + (unit.Length > 0 ? " " + unit : "");
      if (s.Source != ReportSensorSource.Measured)
        line += ", " + SourceText(s.Source);
      if (s.Quality != null)
        line += ", " + s.Quality;
      return line;
    }

    /// <summary>The sensor list for the issue field, cut to at most <paramref name="maxSensors"/> sensors.</summary>
    internal string IssueSensorText(int maxSensors, out bool truncated) {
      StringBuilder sb = new StringBuilder();
      sb.Append("Sensors, min / avg / max over ").Append(SampleText).Append(":\n");
      int shown = 0, total = SensorCount;
      foreach (VerificationPart part in Parts) {
        if (shown >= maxSensors)
          break;
        sb.Append('\n').Append(part.Kind).Append(" · ").Append(part.Name).Append('\n');
        foreach (SensorSampleRow s in part.Sensors) {
          if (shown >= maxSensors)
            break;
          sb.Append("- ").Append(CompactLine(s)).Append('\n');
          shown++;
        }
        if (part.Missing.Count > 0 && shown < maxSensors)
          sb.Append("- Missing: ").Append(string.Join(", ", part.Missing)).Append('\n');
      }
      truncated = shown < total;
      if (truncated)
        sb.Append("\n… ").Append((total - shown).ToString(C)).Append(" more sensors not shown here. ").Append(AttachNote).Append('\n');
      return sb.ToString();
    }

    public string IssueTitle {
      get {
        List<string> parts = new List<string>();
        foreach ((string label, string value) in Summary) {
          if (label != "Processor" && label != "Motherboard" && label != "Graphics")
            continue;
          string v = value;
          int comma = v.IndexOf(", ", StringComparison.Ordinal);
          if (comma > 0)
            v = v.Substring(0, comma);
          if (!parts.Contains(v))
            parts.Add(v);
        }
        string title = TitlePrefix + (parts.Count > 0 ? string.Join(" · ", parts) : "my PC");
        return title.Length <= 160 ? title : title.Substring(0, 159).TrimEnd() + "…";
      }
    }

    /// <summary>
    /// The address of a new issue from the hardware-report template, its
    /// fields filled in: title, version, Windows, the hardware summary, the
    /// access tier and as much of the sensor list as fits under
    /// <paramref name="maxLength"/>; when it is cut, the field says so and
    /// asks for the saved file. GitHub issue forms fill a field whose id
    /// matches a query parameter.
    /// </summary>
    public string IssueUrl(int maxLength = MaxUrlLength) {
      StringBuilder hardware = new StringBuilder();
      foreach ((string label, string value) in Summary)
        if (!IsCopyFact(label))
          hardware.Append(label).Append(": ").Append(value).Append('\n');
      string hardwareText = Limit(hardware.ToString(), 700);
      int maxSensors = SensorCount;
      while (true) {
        string sensors = IssueSensorText(maxSensors, out bool truncated);
        if (!truncated)
          sensors += "\n" + AttachNote + "\n";
        StringBuilder url = new StringBuilder(CommunityLinks.NewIssueUrl)
          .Append("?template=").Append(CommunityLinks.HardwareReportTemplate);
        Param(url, "title", IssueTitle);
        Param(url, VersionField, IssueLink.ShortenVersion(Facts.AppVersion));
        if (!string.IsNullOrEmpty(Facts.Windows))
          Param(url, WindowsField, Limit(Facts.Windows!, IssueLink.MaxValueLength));
        Param(url, HardwareField, hardwareText);
        Param(url, AccessField, Facts.Tier == AccessTier.Deep ? AccessFull : AccessBasic);
        Param(url, FilesField, sensors);
        if (url.Length <= maxLength || maxSensors == 0)
          return url.ToString();
        // Escaping can triple a character: cut by what is over, at least a tenth of the sensors.
        int over = url.Length - maxLength;
        int perSensor = Math.Max(1, url.Length / Math.Max(1, maxSensors + 4));
        maxSensors = Math.Max(0, Math.Min(maxSensors - Math.Max(1, maxSensors / 10), maxSensors - over / perSensor));
      }
    }

    private static string Limit(string text, int max) {
      return text.Length <= max ? text : text.Substring(0, max - 1).TrimEnd() + "…";
    }

    private static void Param(StringBuilder url, string field, string value) {
      if (string.IsNullOrWhiteSpace(value))
        return;
      StringBuilder clean = new StringBuilder(value.Length);
      foreach (char c in value)
        clean.Append(c == '\n' || !char.IsControl(c) ? c : ' ');
      url.Append('&').Append(field).Append('=').Append(Uri.EscapeDataString(clean.ToString().Trim()));
    }
  }
}
