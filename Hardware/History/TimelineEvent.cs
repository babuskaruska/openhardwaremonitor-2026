/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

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
}
