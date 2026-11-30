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

namespace OpenHardwareMonitor.Hardware.History {

  /// <summary>What happened.</summary>
  public enum TimelineEventKind {
    // Detected changes.
    PartAdded,
    PartRemoved,
    BiosUpdated,
    MicrocodeChanged,
    DriverUpdated,
    MemoryChanged,
    WindowsUpdated,
    PawnIoChanged,
    // Care.
    CoolingBaseline,
    Maintenance,
    Note,
    // Tests.
    StressPassed,
    StressFailed,
    Benchmark,
    // Problems from the Windows System log.
    HardwareError,
    UnexpectedRestart,
    StopError,
    /// <summary>The first snapshot: where the timeline starts.</summary>
    Started
  }

  /// <summary>The filter groups of the timeline.</summary>
  public enum TimelineCategory {
    Changes,
    Care,
    Tests,
    Problems
  }

  /// <summary>
  /// One event on the timeline. Events are kept in timeline.json in the data
  /// folder; the ones copied from elsewhere (test results, benchmark scores,
  /// Windows errors, cooling baselines) are kept there too, so the timeline
  /// outlives those files' own limits.
  /// </summary>
  public sealed class TimelineEvent {

    /// <summary>Unique: the same thing imported twice is one event.</summary>
    public string Key { get; set; } = "";
    public DateTime TimeUtc { get; set; }
    public TimelineEventKind Kind { get; set; }

    /// <summary>A short line: "Graphics driver updated".</summary>
    public string Title { get; set; } = "";

    /// <summary>The details: "566.14 → 572.16".</summary>
    public string? Detail { get; set; }

    /// <summary>"cpu", "gpu", "memory", "drive", "board" or "system".</summary>
    public string? Part { get; set; }

    /// <summary>The part's name, such as "NVIDIA GeForce RTX 3070".</summary>
    public string? Component { get; set; }
    public string? Before { get; set; }
    public string? After { get; set; }

    /// <summary>Numbers that rules use: benchmark scores, error counts.</summary>
    public Dictionary<string, double> Values { get; } = new Dictionary<string, double>(StringComparer.Ordinal);

    /// <summary>"detected", "stress", "benchmark", "windows", "cooling", "maintenance" or "user".</summary>
    public string Source { get; set; } = "detected";

    public TimelineCategory Category {
      get { return CategoryOf(Kind); }
    }

    public static TimelineCategory CategoryOf(TimelineEventKind kind) {
      switch (kind) {
        case TimelineEventKind.CoolingBaseline:
        case TimelineEventKind.Maintenance:
        case TimelineEventKind.Note:
        case TimelineEventKind.Started:
          return TimelineCategory.Care;
        case TimelineEventKind.StressPassed:
        case TimelineEventKind.StressFailed:
        case TimelineEventKind.Benchmark:
          return TimelineCategory.Tests;
        case TimelineEventKind.HardwareError:
        case TimelineEventKind.UnexpectedRestart:
        case TimelineEventKind.StopError:
          return TimelineCategory.Problems;
        default:
          return TimelineCategory.Changes;
      }
    }

    /// <summary>A change that can explain a later difference (BIOS, driver, microcode, a new part, Windows).</summary>
    public bool IsChange {
      get { return Category == TimelineCategory.Changes; }
    }

    public double Value(string name) {
      return Values.TryGetValue(name, out double v) ? v : double.NaN;
    }

    /// <summary>
    /// <see cref="Title"/> in the current language. Titles are kept in
    /// English in timeline.json (written in whatever language was in use
    /// would mix languages later); the ones the program writes are
    /// translated here, a user's own text is shown as it is.
    /// </summary>
    public string DisplayTitle {
      get { return TimelineText.Title(this); }
    }

    /// <summary><see cref="Detail"/> in the current language, as <see cref="DisplayTitle"/>.</summary>
    public string? DisplayDetail {
      get { return TimelineText.Detail(this); }
    }

    public TimelineEvent Copy() {
      TimelineEvent fresh = new TimelineEvent {
        Key = Key, TimeUtc = TimeUtc, Kind = Kind, Title = Title, Detail = Detail, Part = Part,
        Component = Component, Before = Before, After = After, Source = Source
      };
      foreach (KeyValuePair<string, double> pair in Values)
        fresh.Values[pair.Key] = pair.Value;
      return fresh;
    }
  }

  /// <summary>
  /// The English titles and details <see cref="TimelineService"/> keeps,
  /// in the current language for display. Anything not recognised (a
  /// user's note, an older wording) is shown unchanged.
  /// </summary>
  internal static class TimelineText {

    public static string Title(TimelineEvent e) {
      string title = e.Title;
      if (e.Source == "user" || title.Length == 0)
        return title;
      switch (title) {
        case "Quick benchmark": return Tr("Quick benchmark");
        case "Cooling health started over": return Tr("Cooling health started over");
        case "New cooling baseline": return Tr("New cooling baseline");
        case "Hardware error reported by Windows": return Tr("Hardware error reported by Windows");
        case "Windows restarted without shutting down": return Tr("Windows restarted without shutting down");
        case "Windows stopped with an error (blue screen)": return Tr("Windows stopped with an error (blue screen)");
        case "A corrected hardware error reported by Windows": return Tr("A corrected hardware error reported by Windows");
        case "The timeline starts": return Tr("The timeline starts");
        case "BIOS updated": return Tr("BIOS updated");
        case "Windows updated": return Tr("Windows updated");
        case "PawnIO driver changed": return Tr("PawnIO driver changed");
        case "Processor microcode changed": return Tr("Processor microcode changed");
        case "Graphics driver updated": return Tr("Graphics driver updated");
        case "Memory changed": return Tr("Memory changed");
      }
      if (e.Kind == TimelineEventKind.HardwareError && title.EndsWith(" corrected hardware errors reported by Windows",
        StringComparison.Ordinal) && e.Values.TryGetValue("count", out double count))
        return TrN((long)count, "A corrected hardware error reported by Windows",
          "{0} corrected hardware errors reported by Windows");
      string? rest;
      if ((rest = After(title, "Stability test passed: ")) != null && StressName(rest) is string passed)
        return TrF("Stability test passed: {0}", passed);
      if ((rest = After(title, "Stability test failed: ")) != null && StressName(rest) is string failed)
        return TrF("Stability test failed: {0}", failed);
      if ((rest = After(title, "Stability test stopped for safety: ")) != null && StressName(rest) is string stopped)
        return TrF("Stability test stopped for safety: {0}", stopped);
      string? name = e.Component;
      if (name != null && (e.Kind == TimelineEventKind.PartAdded || e.Kind == TimelineEventKind.PartRemoved)) {
        switch (e.Part) {
          case "cpu":
            if (title == "New processor: " + name) return TrF("New processor: {0}", name);
            if (title == "Processor found again: " + name) return TrF("Processor found again: {0}", name);
            if (title == "Processor no longer found: " + name) return TrF("Processor no longer found: {0}", name);
            break;
          case "gpu":
            if (title == "New graphics card: " + name) return TrF("New graphics card: {0}", name);
            if (title == "Graphics card found again: " + name) return TrF("Graphics card found again: {0}", name);
            if (title == "Graphics card no longer found: " + name) return TrF("Graphics card no longer found: {0}", name);
            break;
          case "memory":
            if (title == "New memory: " + name) return TrF("New memory: {0}", name);
            if (title == "Memory found again: " + name) return TrF("Memory found again: {0}", name);
            if (title == "Memory no longer found: " + name) return TrF("Memory no longer found: {0}", name);
            break;
          case "drive":
            if (title == "New drive: " + name) return TrF("New drive: {0}", name);
            if (title == "Drive found again: " + name) return TrF("Drive found again: {0}", name);
            if (title == "Drive no longer found: " + name) return TrF("Drive no longer found: {0}", name);
            break;
          default:
            if (title == "New motherboard: " + name) return TrF("New motherboard: {0}", name);
            if (title == "Motherboard found again: " + name) return TrF("Motherboard found again: {0}", name);
            if (title == "Motherboard no longer found: " + name) return TrF("Motherboard no longer found: {0}", name);
            break;
        }
      }
      return title;
    }

    public static string? Detail(TimelineEvent e) {
      string? detail = e.Detail;
      if (detail == null || e.Source == "user")
        return detail;
      CultureInfo c = CultureInfo.InvariantCulture;
      if (e.Kind == TimelineEventKind.Benchmark && e.Values.TryGetValue("cpuSingle", out double single) &&
        e.Values.TryGetValue("cpuMulti", out double multi) && e.Values.TryGetValue("memoryRead", out double read) &&
        detail == "Processor " + single.ToString("N0", c) + " on one core, " + multi.ToString("N0", c) +
          " on all cores; memory " + read.ToString("0.#", c) + " GB/s")
        return TrF("Processor {0} on one core, {1} on all cores; memory {2} GB/s", single.ToString("N0", c),
          multi.ToString("N0", c), read.ToString("0.#", c));
      string? rest;
      if (e.Kind == TimelineEventKind.PartRemoved && (rest = After(detail, "Last seen ")) != null && rest.EndsWith(".", StringComparison.Ordinal))
        return TrF("Last seen {0}.", rest.Substring(0, rest.Length - 1));
      if (e.Kind == TimelineEventKind.WindowsUpdated && (rest = After(detail, "Build ")) != null)
        return TrF("Build {0}", rest);
      if (e.Kind == TimelineEventKind.BiosUpdated) {
        int dated = detail.LastIndexOf(" (dated ", StringComparison.Ordinal);
        if (dated > 0 && detail.EndsWith(")", StringComparison.Ordinal))
          return TrF("{0} (dated {1})", detail.Substring(0, dated),
            detail.Substring(dated + 8, detail.Length - dated - 9));
      }
      if (e.Kind == TimelineEventKind.PawnIoChanged || e.Kind == TimelineEventKind.MemoryChanged)
        return SnapshotValues(detail);
      return detail;
    }

    /// <summary>
    /// "Yes, version 2.1 → not installed", "31.8 GB usable, 2 modules → …":
    /// the English words <see cref="HardwareSnapshot"/> keeps, translated
    /// piece by piece; numbers, versions and sizes stay as they are.
    /// </summary>
    private static string SnapshotValues(string detail) {
      string[] sides = detail.Split(" → ");
      for (int i = 0; i < sides.Length; i++) {
        string[] pieces = sides[i].Split(", ");
        for (int j = 0; j < pieces.Length; j++)
          pieces[j] = SnapshotValue(pieces[j]);
        sides[i] = string.Join(", ", pieces);
      }
      return string.Join(" → ", sides);
    }

    private static string SnapshotValue(string piece) {
      if (piece == "not installed")
        return Tr("not installed");
      string? rest;
      if ((rest = Before(piece, " GB usable")) != null)
        return TrF("{0} GB usable", rest);
      if (((rest = Before(piece, " modules")) != null || (rest = Before(piece, " module")) != null) &&
        long.TryParse(rest, NumberStyles.Integer, CultureInfo.CurrentCulture, out long modules))
        return TrN(modules, "{0} module", "{0} modules");
      return piece;
    }

    private static string? Before(string text, string suffix) {
      return text.EndsWith(suffix, StringComparison.Ordinal) ? text.Substring(0, text.Length - suffix.Length) : null;
    }

    private static string? After(string text, string prefix) {
      return text.StartsWith(prefix, StringComparison.Ordinal) ? text.Substring(prefix.Length) : null;
    }

    private static string? StressName(string english) {
      switch (english) {
        case "processor": return Tr("processor");
        case "processor, one core at a time": return Tr("processor, one core at a time");
        case "memory": return Tr("memory");
        case "graphics card": return Tr("graphics card");
        case "processor and graphics card": return Tr("processor and graphics card");
        default: return null;
      }
    }
  }
}
