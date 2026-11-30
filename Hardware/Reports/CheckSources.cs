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
using OpenHardwareMonitor.Hardware.History;

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>
  /// The sources Check my PC and the PC health report add on top of the
  /// health checks: the long history's findings and unusual temperatures,
  /// fan wear, and the PC doctor; in the same model (verdict, evidence,
  /// confidence, limits) and with one item per issue.
  ///
  /// <para>Several sources can see the same issue (the PC doctor and the
  /// problem timeline both compare temperatures before and after a BIOS
  /// update; both count crashes; the Windows log check and the timeline
  /// both see hardware errors). Each item gets an issue key; items with the
  /// same key become one, keeping the best evidence: a verdict beats "not
  /// enough data", higher confidence beats lower, and a concern is never
  /// dropped silently (it stays as evidence when the other item wins).</para>
  /// </summary>
  public static class CheckSources {

    /// <summary>The area of the long history's summary item.</summary>
    public const string HistoryArea = "Changes over time";

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    // ---- the long history ----------------------------------------------------------------

    private static HealthConfidence Map(HistoryConfidence confidence) {
      switch (confidence) {
        case HistoryConfidence.High: return HealthConfidence.High;
        case HistoryConfidence.Medium: return HealthConfidence.Medium;
        case HistoryConfidence.Low: return HealthConfidence.Low;
        default: return HealthConfidence.None;
      }
    }

    private static string ChangeTitle(TimelineEventKind? kind) {
      switch (kind) {
        case TimelineEventKind.BiosUpdated: return Tr("After the BIOS update");
        case TimelineEventKind.MicrocodeChanged: return Tr("After the microcode change");
        case TimelineEventKind.DriverUpdated: return Tr("After the driver update");
        case TimelineEventKind.MemoryChanged: return Tr("After the memory change");
        default: return Tr("After a change");
      }
    }

    /// <summary>
    /// The long history's findings and unusual temperatures as health items,
    /// each in the area of the issue it is about, plus one "Changes over
    /// time" item: fine when the history is broad and nothing stands out,
    /// "not enough data" (with the reason) when it is off or young.
    /// </summary>
    public static List<HealthItem> FromInsights(HistoryInsights? insights, bool fahrenheit, DateTime nowUtc) {
      List<HealthItem> list = new List<HealthItem>();
      if (insights == null) {
        list.Add(new HealthItem {
          Area = HistoryArea, Verdict = HealthVerdict.NotEnoughData,
          Headline = Tr("The long sensor history was not available, so changes over weeks were not looked for."),
          Limits = Tr("Turn on Settings › Logging and recording › Long sensor history.")
        }.Named(HistoryTitle));
        return list;
      }
      int concerns = 0;
      foreach (ProblemFinding f in insights.Findings) {
        if (f.Confidence == HistoryConfidence.NotEnoughData)
          continue;
        HealthItem item = new HealthItem {
          Verdict = !f.IsConcern ? HealthVerdict.Good
            : f.Confidence == HistoryConfidence.High ? HealthVerdict.Problem : HealthVerdict.Watch,
          Headline = f.Sentence, Confidence = Map(f.Confidence), Evidence = new List<string>(f.Evidence),
          Limits = string.Join(" ", f.Limits)
        };
        item.Evidence.Add(Tr("From the problem timeline (long sensor history and Windows log)."));
        switch (f.Kind) {
          case ProblemKind.TemperatureAfterChange:
          case ProblemKind.PowerAfterChange:
          case ProblemKind.BenchmarkAfterChange:
            item.Area = "Updates";
            TimelineEventKind? cause = f.CauseKind;
            item.Named(() => ChangeTitle(cause));
            break;
          case ProblemKind.DriveErrorsRising:
            item.Area = "Drives";
            string? component = f.Component;
            item.Named(() => string.IsNullOrEmpty(component) ? Tr("Drive errors") : component!);
            break;
          case ProblemKind.HardwareErrorsStarted:
            item.Area = "Windows errors";
            item.Named(() => Tr("Windows hardware errors"));
            break;
          default:
            item.Area = "Crashes";
            item.Named(() => Tr("Unexpected restarts"));
            break;
        }
        if (f.IsConcern)
          concerns++;
        list.Add(item);
      }
      foreach (TemperatureAnomaly a in insights.Anomalies) {
        if (a.Confidence == HistoryConfidence.NotEnoughData)
          continue;
        concerns++;
        TemperatureAnomaly anomaly = a;
        list.Add(new HealthItem {
          Area = "Cooling",
          Verdict = HealthVerdict.Watch, Confidence = Map(a.Confidence) > HealthConfidence.Medium ? HealthConfidence.Medium : Map(a.Confidence),
          Headline = HistoryText.Anomaly(a, fahrenheit),
          Evidence = { TrF("{0} at {1}, the last day against the 30 days before.", a.Name, HistoryText.BandName(a.Band)) },
          Limits = Tr("A note, not an alarm: a warm room, a dusty filter or a new background program also does this.")
        }.Named(() => TrF("Unusual lately: {0}",
          HistoryText.PartName(anomaly.Part, anomaly.HardwareName.Length > 0 ? anomaly.HardwareName : anomaly.Name, true))));
      }
      // What the history rests on, as its own line.
      DateTime? since = insights.HistorySinceUtc;
      int days = since.HasValue ? Math.Max(0, (int)(nowUtc - since.Value).TotalDays) : 0;
      if (!insights.HistoryEnabled || since == null || days < 7) {
        list.Add(new HealthItem {
          Area = HistoryArea, Verdict = HealthVerdict.NotEnoughData,
          Headline = insights.Limits.Count > 0 ? insights.Limits[0]
            : Tr("The long sensor history is less than a week old; comparisons over time need more days."),
          Evidence = { since.HasValue
            ? TrN(days, "The long sensor history holds {0} day.", "The long sensor history holds {0} days.")
            : Tr("No long sensor history yet.") },
          Limits = string.Join(" ", insights.Limits)
        }.Named(HistoryTitle));
      } else if (concerns == 0) {
        list.Add(new HealthItem {
          Area = HistoryArea, Verdict = HealthVerdict.Good,
          Headline = Tr("Nothing changed for the worse after updates, and no part ran unusually warm lately."),
          Confidence = days >= 30 ? HealthConfidence.Medium : HealthConfidence.Low,
          Evidence = { TrF("Based on {0} days of the long sensor history and the timeline.", days.ToString(C)) },
          Limits = Tr("Only what the history records (temperatures, power, loads, fans) and what Windows logged.")
        }.Named(HistoryTitle));
      }
      return list;
    }

    // ---- one item per issue ------------------------------------------------------------------

    /// <summary>The name of the long history's summary item.</summary>
    private static string HistoryTitle() => Tr("Changes over time");

    /// <summary>The start of an unusual temperature's name, in English (it is matched on the item's <see cref="HealthItem.Id"/>).</summary>
    internal const string UnusualPrefix = "Unusual lately: ";

    private static string Lower(string s) => s.Trim().ToLowerInvariant();

    /// <summary>The issue an item is about, so two sources about the same issue become one item.</summary>
    public static string KeyOf(HealthItem item) {
      string name = item.Id;
      switch (item.Area) {
        case "Cooling":
          if (name.StartsWith(UnusualPrefix, StringComparison.Ordinal))
            return "anomaly:" + Lower(name.Substring(UnusualPrefix.Length));
          if (name == "Processor cooling") return "cooling:cpu";
          if (name == "Graphics card cooling") return "cooling:gpu";
          return "cooling:" + Lower(name);
        case "Drives":
          return "drive:" + Lower(name);
        case "Crashes":
          if (name == "Unexpected restarts" || name == "Crashes and restarts") return "crashes";
          if (name == "Hardware errors (WHEA)") return "whea";
          return "crashes:" + Lower(name);
        case "Windows errors":
          return "whea";
        case "Updates":
          if (name.StartsWith("BIOS", StringComparison.Ordinal) || name == "After the BIOS update") return "change:bios";
          if (name.StartsWith("Graphics driver", StringComparison.Ordinal) || name == "After the driver update") return "change:gpu-driver";
          return "change:" + Lower(name);
        case "Fans":
          return "fan:" + Lower(name);
        default:
          return Lower(item.Area ?? "") + ":" + Lower(name);
      }
    }

    private static int Severity(HealthVerdict v) => v == HealthVerdict.Problem ? 3 : v == HealthVerdict.Watch ? 2 : v == HealthVerdict.Good ? 1 : 0;

    private static bool IsConcern(HealthItem item) => item.Verdict == HealthVerdict.Watch || item.Verdict == HealthVerdict.Problem;

    private static HealthItem Copy(HealthItem item) => new HealthItem {
      Area = item.Area, Name = item.Name, Key = item.Key, Verdict = item.Verdict, Headline = item.Headline,
      Evidence = new List<string>(item.Evidence), Confidence = item.Confidence, Limits = item.Limits
    };

    /// <summary>
    /// The better of two items about the same issue: one with a verdict over
    /// one without; then the higher confidence; then the more serious. A
    /// concern from the other item is kept as evidence ("Also: …").
    /// </summary>
    public static HealthItem Combine(HealthItem a, HealthItem b) {
      if (b.Verdict == HealthVerdict.NotEnoughData)
        return a;
      if (a.Verdict == HealthVerdict.NotEnoughData)
        return b;
      bool aWins = a.Confidence != b.Confidence ? a.Confidence > b.Confidence : Severity(a.Verdict) >= Severity(b.Verdict);
      HealthItem winner = aWins ? a : b, loser = aWins ? b : a;
      if (!IsConcern(loser) || loser.Headline == winner.Headline)
        return winner;
      HealthItem merged = Copy(winner);
      merged.Evidence.Add(TrF("Also ({0}): {1}", HealthReport.ConfidenceText(loser.Confidence).ToLowerInvariant(), loser.Headline));
      return merged;
    }

    /// <summary>
    /// Adds <paramref name="extras"/> to <paramref name="items"/>, one item
    /// per issue: an extra about an issue already listed is combined with it
    /// in place; an unusual temperature joins its part's cooling item when
    /// that one is already a concern (the same issue seen over a day).
    /// </summary>
    public static void Merge(List<HealthItem> items, IReadOnlyList<HealthItem>? extras) {
      if (extras == null)
        return;
      foreach (HealthItem extra in extras) {
        string key = KeyOf(extra);
        int index = items.FindIndex(i => KeyOf(i) == key);
        if (index < 0 && key.StartsWith("anomaly:", StringComparison.Ordinal)) {
          string part = key.Substring("anomaly:".Length);
          string cooling = part.StartsWith("the processor", StringComparison.Ordinal) ? "cooling:cpu"
            : part.StartsWith("the graphics card", StringComparison.Ordinal) ? "cooling:gpu" : "cooling:" + part;
          int c = items.FindIndex(i => KeyOf(i) == cooling);
          if (c >= 0 && IsConcern(items[c])) {
            HealthItem merged = Copy(items[c]);
            merged.Evidence.Add(TrF("Also lately: {0}", extra.Headline));
            items[c] = merged;
            continue;
          }
        }
        if (index < 0)
          items.Add(extra);
        else
          items[index] = Combine(items[index], extra);
      }
    }
  }
}
