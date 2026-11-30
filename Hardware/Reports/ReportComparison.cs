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

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>What happened to one thing between two reports.</summary>
  public enum ChangeKind {
    Same,
    Added,
    Removed,
    /// <summary>Different, neither better nor worse (a new BIOS version).</summary>
    Changed,
    Better,
    Worse
  }

  public sealed class ComparisonRow {
    /// <summary>Hardware, BIOS, Health, Temperatures, Benchmarks, Drives.</summary>
    public string Area { get; init; } = "";
    public string Item { get; init; } = "";
    public string Before { get; init; } = "";
    public string After { get; init; } = "";
    public ChangeKind Change { get; init; }
    /// <summary>A short explanation, such as "+4 °C at the same load".</summary>
    public string Note { get; init; } = "";
  }

  /// <summary>
  /// What changed between two health reports of the same PC, or between a
  /// saved report and now: hardware, BIOS, verdicts, temperatures at the
  /// same load, benchmark figures and drive wear. Small differences that are
  /// normal noise are shown as unchanged.
  /// </summary>
  public sealed class ReportComparison {

    /// <summary>A temperature at the same load must differ by this much to count.</summary>
    public const double TemperatureThreshold = 3;
    /// <summary>A benchmark figure must differ by this share to count.</summary>
    public const double BenchmarkThreshold = 0.05;

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    public HealthReport Before { get; }
    public HealthReport After { get; }
    public bool BeforeChecksumValid { get; }
    public bool AfterChecksumValid { get; }
    public List<ComparisonRow> Rows { get; } = new List<ComparisonRow>();

    private ReportComparison(HealthReport before, HealthReport after) {
      Before = before;
      After = after;
      BeforeChecksumValid = before.Checksum.Length == 0 || before.VerifyChecksum();
      AfterChecksumValid = after.Checksum.Length == 0 || after.VerifyChecksum();
    }

    /// <summary>Compares two reports; the older one is taken as "before" whatever the order given.</summary>
    public static ReportComparison Compare(HealthReport a, HealthReport b) {
      (HealthReport before, HealthReport after) = a.CreatedUtc <= b.CreatedUtc ? (a, b) : (b, a);
      ReportComparison cmp = new ReportComparison(before, after);
      cmp.CompareHardware();
      cmp.CompareBios();
      cmp.CompareVerdicts();
      cmp.CompareTemperatures();
      cmp.CompareBenchmarks();
      cmp.CompareDrives();
      return cmp;
    }

    public int Count(ChangeKind kind) => Rows.FindAll(r => r.Change == kind).Count;

    /// <summary>The rows that changed, for the summary line.</summary>
    public List<ComparisonRow> Changes => Rows.FindAll(r => r.Change != ChangeKind.Same);

    public string Summary {
      get {
        int worse = Count(ChangeKind.Worse), better = Count(ChangeKind.Better);
        string hardwareArea = Tr("Hardware");
        int hardware = Rows.FindAll(r => r.Area == hardwareArea && r.Change != ChangeKind.Same).Count;
        List<string> parts = new List<string>();
        if (hardware > 0)
          parts.Add(Counted(hardware, "{0} hardware change", "{0} hardware changes"));
        if (better > 0)
          parts.Add(Counted(better, "{0} better", "{0} better"));
        if (worse > 0)
          parts.Add(Counted(worse, "{0} worse", "{0} worse"));
        int other = Count(ChangeKind.Changed) - Rows.FindAll(r => r.Area == hardwareArea && r.Change == ChangeKind.Changed).Count;
        if (other > 0)
          parts.Add(Counted(other, "{0} other change", "{0} other changes"));
        return parts.Count == 0 ? Tr("Nothing measurable changed.") : string.Join(", ", parts) + ".";
      }
    }

    /// <summary>A count with its noun in the current language; the number in the invariant format.</summary>
    private static string Counted(long n, string one, string other) =>
      string.Format(C, TrNFormat(n, one, other), n.ToString(C));

    private void Add(string area, string item, string before, string after, ChangeKind change, string note = "") {
      Rows.Add(new ComparisonRow { Area = area, Item = item, Before = before, After = after, Change = change, Note = note });
    }

    private void CompareHardware() {
      HashSet<string> before = new HashSet<string>(), after = new HashSet<string>();
      foreach (HardwarePart p in Before.Hardware)
        before.Add(p.Kind + "\u0001" + p.Name);
      foreach (HardwarePart p in After.Hardware)
        after.Add(p.Kind + "\u0001" + p.Name);
      foreach (HardwarePart p in Before.Hardware)
        if (!after.Contains(p.Kind + "\u0001" + p.Name))
          Add(Tr("Hardware"), p.Kind, p.Name, "–", ChangeKind.Removed);
      foreach (HardwarePart p in After.Hardware)
        if (!before.Contains(p.Kind + "\u0001" + p.Name))
          Add(Tr("Hardware"), p.Kind, "–", p.Name, ChangeKind.Added);
      if (Rows.Count == 0)
        Add(Tr("Hardware"), Tr("All parts"), Counted(Before.Hardware.Count, "{0} part", "{0} parts"),
          Counted(After.Hardware.Count, "{0} part", "{0} parts"), ChangeKind.Same);
    }

    private void CompareBios() {
      string b = Before.Bios ?? "–", a = After.Bios ?? "–";
      if (Before.Bios == null && After.Bios == null)
        return;
      Add("BIOS", "BIOS", b, a, b == a ? ChangeKind.Same : ChangeKind.Changed);
    }

    private void CompareVerdicts() {
      Dictionary<string, HealthItem> before = new Dictionary<string, HealthItem>();
      // Matched on the English area and name, so reports made in different languages still compare.
      foreach (HealthItem i in Before.Items)
        before[i.Area + "\u0001" + i.Id] = i;
      foreach (HealthItem i in After.Items) {
        string key = i.Area + "\u0001" + i.Id;
        if (!before.TryGetValue(key, out HealthItem? old)) {
          Add(Tr("Health"), i.Name, "–", HealthReport.VerdictText(i.Verdict), ChangeKind.Added, Tr("Not in the earlier report"));
          continue;
        }
        before.Remove(key);
        ChangeKind change = ChangeKind.Same;
        if (old.Verdict != i.Verdict) {
          if (old.Verdict == HealthVerdict.NotEnoughData || i.Verdict == HealthVerdict.NotEnoughData)
            change = ChangeKind.Changed;
          else
            change = i.Verdict < old.Verdict ? ChangeKind.Better : ChangeKind.Worse;
        }
        Add(Tr("Health"), i.Name, HealthReport.VerdictText(old.Verdict), HealthReport.VerdictText(i.Verdict), change,
          change == ChangeKind.Same ? "" : i.Headline);
      }
      foreach (HealthItem old in before.Values)
        Add(Tr("Health"), old.Name, HealthReport.VerdictText(old.Verdict), "–", ChangeKind.Removed, Tr("Not in the later report"));
    }

    private void CompareTemperatures() {
      Dictionary<string, LoadTemperature> before = new Dictionary<string, LoadTemperature>();
      foreach (LoadTemperature t in Before.Temperatures)
        before[t.Component + "\u0001" + t.Band] = t;
      foreach (LoadTemperature t in After.Temperatures) {
        if (!before.TryGetValue(t.Component + "\u0001" + t.Band, out LoadTemperature? old))
          continue;
        double delta = t.MeanCelsius - old.MeanCelsius;
        ChangeKind change = Math.Abs(delta) < TemperatureThreshold ? ChangeKind.Same : delta > 0 ? ChangeKind.Worse : ChangeKind.Better;
        Add(Tr("Temperatures"), t.Component + " · " + HealthReport.BandLoadText(t.Band),
          old.MeanCelsius.ToString("0.0", C) + " °C", t.MeanCelsius.ToString("0.0", C) + " °C", change,
          Math.Abs(delta) < 0.5 ? "" : TrF("{0} °C at the same load", (delta >= 0 ? "+" : "−") + Math.Abs(delta).ToString("0.0", C)));
      }
    }

    private void CompareBenchmarks() {
      Dictionary<string, BenchmarkFigure> before = new Dictionary<string, BenchmarkFigure>();
      foreach (BenchmarkFigure f in Before.Benchmarks)
        before[f.Name] = f;
      foreach (BenchmarkFigure f in After.Benchmarks) {
        if (!before.TryGetValue(f.Name, out BenchmarkFigure? old) || old.Latest <= 0)
          continue;
        double share = (f.Latest - old.Latest) / old.Latest;
        bool better = f.HigherIsBetter ? share > 0 : share < 0;
        ChangeKind change = Math.Abs(share) < BenchmarkThreshold ? ChangeKind.Same : better ? ChangeKind.Better : ChangeKind.Worse;
        Add(Tr("Benchmarks"), HealthReport.FigureText(f.Name), old.Latest.ToString("#,0.#", C) + " " + f.Unit, f.Latest.ToString("#,0.#", C) + " " + f.Unit, change,
          Math.Abs(share) < 0.005 ? "" : (share >= 0 ? "+" : "−") + Math.Abs(share * 100).ToString("0.#", C) + " %");
      }
    }

    private void CompareDrives() {
      Dictionary<string, DriveHealthFacts> before = new Dictionary<string, DriveHealthFacts>();
      foreach (DriveHealthFacts d in Before.Drives)
        before[d.Name] = d;
      foreach (DriveHealthFacts d in After.Drives) {
        if (!before.TryGetValue(d.Name, out DriveHealthFacts? old))
          continue;
        if (old.LifeRemainingPercent.HasValue && d.LifeRemainingPercent.HasValue) {
          double used = old.LifeRemainingPercent.Value - d.LifeRemainingPercent.Value;
          Add(Tr("Drives"), TrF("{0} · life left", d.Name), old.LifeRemainingPercent.Value.ToString("0", C) + " %",
            d.LifeRemainingPercent.Value.ToString("0", C) + " %", used >= 5 ? ChangeKind.Worse : ChangeKind.Same,
            used > 0 ? TrF("{0} % of its life used in between", used.ToString("0", C)) : "");
        }
        if (old.WrittenTerabytes.HasValue && d.WrittenTerabytes.HasValue) {
          double written = d.WrittenTerabytes.Value - old.WrittenTerabytes.Value;
          Add(Tr("Drives"), TrF("{0} · written", d.Name), old.WrittenTerabytes.Value.ToString("0.0", C) + " TB",
            d.WrittenTerabytes.Value.ToString("0.0", C) + " TB", ChangeKind.Same,
            written > 0 ? TrF("+{0} TB in between", written.ToString("0.0", C)) : "");
        }
        if (old.MediaErrors.HasValue && d.MediaErrors.HasValue) {
          double more = d.MediaErrors.Value - old.MediaErrors.Value;
          Add(Tr("Drives"), TrF("{0} · media errors", d.Name), old.MediaErrors.Value.ToString("0", C), d.MediaErrors.Value.ToString("0", C),
            more > 0 ? ChangeKind.Worse : ChangeKind.Same,
            more > 0 ? string.Format(C, TrNFormat((long)Math.Round(more), "+{0} new errors", "+{0} new errors"), more.ToString("0", C)) : "");
        }
      }
    }

    // ---- writing ---------------------------------------------------------------------------

    public static string ChangeText(ChangeKind change) {
      switch (change) {
        case ChangeKind.Added: return Tr("New");
        case ChangeKind.Removed: return Tr("Gone");
        case ChangeKind.Changed: return Tr("Changed");
        case ChangeKind.Better: return Tr("Better");
        case ChangeKind.Worse: return Tr("Worse");
        default: return Tr("Same");
      }
    }

    public string ToHtml() {
      StringBuilder sb = new StringBuilder();
      string E(string? s) => ReportHtml.E(s);
      ReportHtml.Begin(sb, Tr("Report comparison"), Tr("Report comparison"),
        Before.CreatedUtc.ToString(Tr("d MMM yyyy"), C) + " → " + After.CreatedUtc.ToString(Tr("d MMM yyyy"), C));
      sb.Append("<section class=\"card\"><div class=\"verdict\">").Append(E(Summary)).Append("</div>");
      string changed = Tr(" (its checksum does not match: the file was changed)");
      sb.Append("<p class=\"caption\" style=\"margin:6px 0 0\">")
        .Append(ReportHtml.F(Tr("Before: {0}, {1}{2}. After: {3}, {4}{5}."), Before.Id, ReportHtml.Date(Before.CreatedUtc),
          BeforeChecksumValid ? "" : changed, After.Id, ReportHtml.Date(After.CreatedUtc), AfterChecksumValid ? "" : changed)).Append("</p>");
      sb.Append("<p class=\"caption\" style=\"margin:4px 0 0\">")
        .Append(ReportHtml.F(Tr("Temperatures are compared at the same load; differences under {0} °C and benchmark differences under {1} % are normal variation and shown as the same."),
          TemperatureThreshold.ToString("0", C), (BenchmarkThreshold * 100).ToString("0", C))).Append("</p></section>\n");
      string area = "";
      foreach (ComparisonRow r in Rows) {
        if (r.Area != area) {
          if (area.Length > 0)
            sb.Append("</table></section>\n");
          area = r.Area;
          sb.Append("<section class=\"card\"><h2>").Append(E(area)).Append("</h2><table><tr><th></th><th>").Append(ReportHtml.T(Tr("Before")))
            .Append("</th><th>").Append(ReportHtml.T(Tr("After"))).Append("</th><th>").Append(ReportHtml.T(Tr("Change"))).Append("</th></tr>");
        }
        string css = r.Change == ChangeKind.Better ? "up" : r.Change == ChangeKind.Worse ? "down"
          : r.Change == ChangeKind.Same ? "muted" : "note";
        sb.Append("<tr><td>").Append(E(r.Item)).Append("</td><td>").Append(E(r.Before)).Append("</td><td>").Append(E(r.After))
          .Append("</td><td><span class=\"").Append(css).Append("\">").Append(E(ChangeText(r.Change))).Append("</span>");
        if (r.Note.Length > 0)
          sb.Append("<div class=\"caption\">").Append(E(r.Note)).Append("</div>");
        sb.Append("</td></tr>");
      }
      if (area.Length > 0)
        sb.Append("</table></section>\n");
      sb.Append("<footer><p>").Append(ReportHtml.T(Tr("Made by OHM Bench from two PC health reports. Nothing was sent anywhere."))).Append("</p></footer>\n");
      ReportHtml.End(sb);
      return sb.ToString();
    }
  }
}
