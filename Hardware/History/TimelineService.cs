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
using System.Text.Json;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Reports;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.Hardware.History {

  /// <summary>When a part was first and last seen, for telling a removed part from a missed reading.</summary>
  internal sealed class SeenPart {
    public DateTime FirstUtc;
    public DateTime LastUtc;
    public bool ReportedMissing;
    public string Kind = "";
    public string Name = "";
  }

  /// <summary>
  /// The timeline: hardware changes found by comparing daily snapshots, and
  /// what else happened to the PC (stability tests, benchmarks, cooling
  /// baselines, maintenance, Windows hardware errors, crashes), in
  /// timeline.json in the data folder. Thread-safe.
  /// </summary>
  public sealed class TimelineService {

    public const string FileName = "timeline.json";
    public const string FormatName = "ohm-timeline";
    public const int FormatVersion = 1;
    public const int MaxEvents = 4000;

    /// <summary>A snapshot is taken at start and then once a day.</summary>
    public static readonly TimeSpan SnapshotInterval = TimeSpan.FromDays(1);

    /// <summary>A part must be missing this long before the timeline says it was removed.</summary>
    public static readonly TimeSpan MissingAfter = TimeSpan.FromDays(3);

    private readonly object sync = new object();
    private readonly Func<DateTime> clock;
    private readonly List<TimelineEvent> events = new List<TimelineEvent>();
    private readonly Dictionary<string, TimelineEvent> byKey = new Dictionary<string, TimelineEvent>(StringComparer.Ordinal);
    private readonly Dictionary<string, SeenPart> seen = new Dictionary<string, SeenPart>(StringComparer.Ordinal);
    private HardwareSnapshot? snapshot;
    private DateTime windowsLogUntil;
    private bool dirty;
    private volatile string? loadProblem;

    public TimelineService(string dataDirectory) : this(dataDirectory, null) {
    }

    internal TimelineService(string dataDirectory, Func<DateTime>? utcClock) {
      if (string.IsNullOrWhiteSpace(dataDirectory))
        throw new ArgumentException("A data folder is required.", nameof(dataDirectory));
      DataDirectory = dataDirectory;
      FilePath = Path.Combine(dataDirectory, FileName);
      clock = utcClock ?? (() => DateTime.UtcNow);
    }

    public string DataDirectory { get; }
    public string FilePath { get; }
    public string? LoadProblem { get { return loadProblem; } }

    /// <summary>Raised (on the thread that changed it) when events were added.</summary>
    public event EventHandler? Changed;

    /// <summary>Every event, newest first (copies).</summary>
    public IReadOnlyList<TimelineEvent> Events {
      get {
        List<TimelineEvent> list = new List<TimelineEvent>();
        lock (sync)
          foreach (TimelineEvent e in events)
            list.Add(e.Copy());
        list.Sort((a, b) => b.TimeUtc.CompareTo(a.TimeUtc));
        return list;
      }
    }

    /// <summary>The latest snapshot, or null before the first.</summary>
    public HardwareSnapshot? LastSnapshot {
      get {
        lock (sync)
          return snapshot;
      }
    }

    /// <summary>Until when the Windows System log was read (to read only what is new next time).</summary>
    public DateTime WindowsLogReadUntil {
      get {
        lock (sync)
          return windowsLogUntil;
      }
    }

    /// <summary>Whether a snapshot is due (none yet, or the last one is a day old).</summary>
    public bool SnapshotDue() {
      lock (sync)
        return snapshot == null || clock() - snapshot.TakenUtc >= SnapshotInterval || clock() < snapshot.TakenUtc;
    }

    // ---- events ---------------------------------------------------------------------

    /// <summary>Adds an event unless one with its key exists; returns false for a duplicate. Under the lock.</summary>
    private bool AddLocked(TimelineEvent e) {
      if (string.IsNullOrEmpty(e.Key))
        e.Key = e.Kind.ToString() + ":" + e.TimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
      if (byKey.ContainsKey(e.Key))
        return false;
      byKey.Add(e.Key, e);
      events.Add(e);
      dirty = true;
      if (events.Count > MaxEvents) {
        events.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));
        int remove = events.Count - MaxEvents;
        for (int i = 0; i < remove; i++)
          byKey.Remove(events[i].Key);
        events.RemoveRange(0, remove);
      }
      return true;
    }

    /// <summary>
    /// Adds an event of your own, such as a maintenance marker ("Cleaned the
    /// dust filters") or a note. A repeated <paramref name="key"/> adds nothing.
    /// Returns the event as stored.
    /// </summary>
    public TimelineEvent AddEvent(TimelineEventKind kind, string title, string? detail = null, string? part = null,
      DateTime? timeUtc = null, string? key = null, string source = "user") {
      TimelineEvent e = new TimelineEvent {
        Kind = kind,
        Title = title ?? "",
        Detail = detail,
        Part = part,
        TimeUtc = timeUtc ?? clock(),
        Source = source
      };
      if (key != null)
        e.Key = key;
      bool added;
      lock (sync) {
        added = AddLocked(e);
        if (!added && key != null && byKey.TryGetValue(key, out TimelineEvent? existing))
          e = existing;
      }
      if (added)
        RaiseChanged();
      return e.Copy();
    }

    /// <summary>Removes an event the user added (a note or a maintenance marker).</summary>
    public bool RemoveEvent(string key) {
      bool removed = false;
      lock (sync) {
        if (byKey.TryGetValue(key, out TimelineEvent? e) && (e.Source == "user" || e.Source == "maintenance")) {
          byKey.Remove(key);
          events.Remove(e);
          dirty = true;
          removed = true;
        }
      }
      if (removed)
        RaiseChanged();
      return removed;
    }

    private void RaiseChanged() {
      try {
        Changed?.Invoke(this, EventArgs.Empty);
      } catch (Exception) {
      }
    }

    // ---- snapshots and change detection ---------------------------------------------

    /// <summary>
    /// Compares a new snapshot with the last one, adds an event for each
    /// change, and keeps it as the last. Returns the new events.
    /// </summary>
    public IReadOnlyList<TimelineEvent> RecordSnapshot(HardwareSnapshot current) {
      List<TimelineEvent> found;
      lock (sync) {
        found = ChangeDetector.Compare(snapshot, current, seen);
        List<TimelineEvent> added = new List<TimelineEvent>();
        foreach (TimelineEvent e in found)
          if (AddLocked(e))
            added.Add(e);
        found = added;
        snapshot = current;
        dirty = true;
      }
      if (found.Count > 0)
        RaiseChanged();
      List<TimelineEvent> copies = new List<TimelineEvent>();
      foreach (TimelineEvent e in found)
        copies.Add(e.Copy());
      return copies;
    }

    // ---- imports --------------------------------------------------------------------

    private int Import(IEnumerable<TimelineEvent> items) {
      int added = 0;
      lock (sync)
        foreach (TimelineEvent e in items)
          if (AddLocked(e))
            added++;
      if (added > 0)
        RaiseChanged();
      return added;
    }

    /// <summary>Stability test results: passes, failures and safety stops (cancelled runs are left out).</summary>
    public int ImportStressRuns(IEnumerable<StressRunRecord> runs) {
      List<TimelineEvent> list = new List<TimelineEvent>();
      foreach (StressRunRecord r in runs) {
        TimelineEventKind kind;
        string title;
        switch (r.Outcome) {
          case StressOutcome.Passed:
            kind = TimelineEventKind.StressPassed;
            title = "Stability test passed: " + StressName(r.Kind);
            break;
          case StressOutcome.Failed:
            kind = TimelineEventKind.StressFailed;
            title = "Stability test failed: " + StressName(r.Kind);
            break;
          case StressOutcome.StoppedForSafety:
            kind = TimelineEventKind.StressFailed;
            title = "Stability test stopped for safety: " + StressName(r.Kind);
            break;
          default:
            continue;
        }
        TimelineEvent e = new TimelineEvent {
          Key = "stress:" + r.StartedUtc.Ticks.ToString(CultureInfo.InvariantCulture),
          TimeUtc = r.StartedUtc,
          Kind = kind,
          Title = title,
          Detail = Minutes(r.ActualDuration) + (r.Message != null ? ". " + r.Message : ""),
          Part = r.Kind == StressKind.Gpu ? "gpu" : r.Kind == StressKind.Memory ? "memory" : "cpu",
          Component = r.Kind == StressKind.Gpu ? r.GpuName : r.CpuName,
          Source = "stress"
        };
        e.Values["errors"] = r.Errors;
        e.Values["whea"] = r.WheaErrors;
        if (r.CpuTemperatureMax.HasValue)
          e.Values["cpuMax"] = r.CpuTemperatureMax.Value;
        if (r.GpuTemperatureMax.HasValue)
          e.Values["gpuMax"] = r.GpuTemperatureMax.Value;
        list.Add(e);
      }
      return Import(list);
    }

    private static string Minutes(TimeSpan t) {
      return t.TotalMinutes >= 1 ? Math.Round(t.TotalMinutes).ToString("0", CultureInfo.InvariantCulture) + " min"
        : Math.Round(t.TotalSeconds).ToString("0", CultureInfo.InvariantCulture) + " s";
    }

    private static string StressName(StressKind kind) {
      switch (kind) {
        case StressKind.Cpu: return "processor";
        case StressKind.CpuCoreCycle: return "processor, one core at a time";
        case StressKind.Memory: return "memory";
        case StressKind.Gpu: return "graphics card";
        default: return "processor and graphics card";
      }
    }

    /// <summary>Quick benchmark results, with their scores for the rules.</summary>
    public int ImportBenchmarks(IEnumerable<BenchmarkResult> results) {
      List<TimelineEvent> list = new List<TimelineEvent>();
      CultureInfo c = CultureInfo.InvariantCulture;
      foreach (BenchmarkResult r in results) {
        TimelineEvent e = new TimelineEvent {
          Key = "bench:" + r.TimeUtc.Ticks.ToString(c),
          TimeUtc = r.TimeUtc,
          Kind = TimelineEventKind.Benchmark,
          Title = "Quick benchmark",
          Detail = "Processor " + r.CpuSingleThreadScore.ToString("N0", c) + " on one core, " +
            r.CpuMultiThreadScore.ToString("N0", c) + " on all cores; memory " +
            r.MemoryReadGBps.ToString("0.#", c) + " GB/s",
          Part = "cpu",
          Component = r.CpuName,
          Source = "benchmark"
        };
        e.Values["cpuSingle"] = r.CpuSingleThreadScore;
        e.Values["cpuMulti"] = r.CpuMultiThreadScore;
        e.Values["memoryRead"] = r.MemoryReadGBps;
        e.Values["latency"] = r.MemoryLatencyNanoseconds;
        if (r.GpuGflops.HasValue)
          e.Values["gpuGflops"] = r.GpuGflops.Value;
        list.Add(e);
      }
      return Import(list);
    }

    /// <summary>Cooling health baselines ("I cleaned it") and resets.</summary>
    public int ImportCoolingEvents(IEnumerable<CoolingEvent> coolingEvents) {
      List<TimelineEvent> list = new List<TimelineEvent>();
      foreach (CoolingEvent ce in coolingEvents) {
        if (ce.Kind == CoolingEventKind.AmbientChanged)
          continue;
        list.Add(new TimelineEvent {
          Key = "cooling:" + ce.Kind.ToString() + ":" + ce.TimeUtc.Ticks.ToString(CultureInfo.InvariantCulture),
          TimeUtc = ce.TimeUtc,
          Kind = TimelineEventKind.CoolingBaseline,
          Title = ce.Kind == CoolingEventKind.DataReset ? "Cooling health started over" : "New cooling baseline",
          Detail = ce.Note,
          Part = ce.ComponentId == null ? null : ce.ComponentId.StartsWith("gpu", StringComparison.Ordinal) ? "gpu"
            : ce.ComponentId.StartsWith("cpu", StringComparison.Ordinal) ? "cpu" : null,
          Source = "cooling"
        });
      }
      return Import(list);
    }

    /// <summary>
    /// Windows hardware errors, unexpected restarts and stop errors read up to
    /// <paramref name="readUntilUtc"/>. Corrected hardware errors (which can
    /// come by the hundred) are counted per day in one event.
    /// </summary>
    public int ImportWindowsErrors(IEnumerable<WindowsErrorRecord> records, DateTime readUntilUtc) {
      int added = 0;
      bool changed = false;
      lock (sync) {
        foreach (WindowsErrorRecord r in records) {
          if (r.TimeUtc < windowsLogUntil)
            continue;   // read before
          if (r.Kind == WindowsErrorKind.HardwareError && r.Level == 3) {
            string key = "whea:" + r.TimeUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ":corrected";
            if (byKey.TryGetValue(key, out TimelineEvent? day)) {
              day.Values["count"] = day.Value("count") + 1;
              day.Title = CorrectedTitle((int)day.Value("count"));
              if (r.TimeUtc < day.TimeUtc)
                day.TimeUtc = r.TimeUtc;
              dirty = changed = true;
              continue;
            }
            TimelineEvent e = new TimelineEvent {
              Key = key, TimeUtc = r.TimeUtc, Kind = TimelineEventKind.HardwareError,
              Title = CorrectedTitle(1), Detail = Trim(r.Message), Part = "system", Source = "windows"
            };
            e.Values["count"] = 1;
            if (AddLocked(e))
              added++;
            continue;
          }
          TimelineEventKind kind = r.Kind == WindowsErrorKind.HardwareError ? TimelineEventKind.HardwareError
            : r.Kind == WindowsErrorKind.UnexpectedRestart ? TimelineEventKind.UnexpectedRestart
            : TimelineEventKind.StopError;
          string title = r.Kind == WindowsErrorKind.HardwareError ? "Hardware error reported by Windows"
            : r.Kind == WindowsErrorKind.UnexpectedRestart ? "Windows restarted without shutting down"
            : "Windows stopped with an error (blue screen)";
          TimelineEvent single = new TimelineEvent {
            Key = "win:" + r.EventId.ToString(CultureInfo.InvariantCulture) + ":" +
              r.TimeUtc.Ticks.ToString(CultureInfo.InvariantCulture),
            TimeUtc = r.TimeUtc, Kind = kind, Title = title, Detail = Trim(r.Message), Part = "system",
            Source = "windows"
          };
          single.Values["count"] = 1;
          if (AddLocked(single))
            added++;
        }
        if (readUntilUtc > windowsLogUntil) {
          windowsLogUntil = readUntilUtc;
          dirty = true;
        }
      }
      if (added > 0 || changed)
        RaiseChanged();
      return added;
    }

    private static string CorrectedTitle(int count) {
      return count == 1 ? "A corrected hardware error reported by Windows"
        : count.ToString(CultureInfo.InvariantCulture) + " corrected hardware errors reported by Windows";
    }

    private static string? Trim(string? text) {
      if (string.IsNullOrWhiteSpace(text))
        return null;
      return text!.Length > 240 ? text.Substring(0, 240) + "…" : text;
    }

    /// <summary>Reads the stability test runs and benchmark results from their files in the data folder.</summary>
    public void ImportTestFiles() {
      try {
        StressHistoryStore runs = new StressHistoryStore(Path.Combine(DataDirectory, StressHistoryStore.FileName));
        ImportStressRuns(runs.Runs);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException) {
      }
      try {
        BenchmarkStore benchmarks = new BenchmarkStore(Path.Combine(DataDirectory, StressService.HistoryFileName));
        ImportBenchmarks(benchmarks.Benchmarks);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException) {
      }
    }

    // ---- findings -------------------------------------------------------------------

    /// <summary>
    /// The problem timeline in words: findings from the timeline, the long
    /// history (temperatures and power at the same load) and the drive wear
    /// history, most recent first. Reads files; call off the UI thread.
    /// </summary>
    public IReadOnlyList<ProblemFinding> FindProblems(LongHistoryService? history, bool fahrenheit) {
      List<DriveErrorSeries> drives;
      try {
        drives = DriveErrorSeries.Read(DataDirectory);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        drives = new List<DriveErrorSeries>();
      }
      return ProblemFinder.Find(Events, history, drives, clock(), fahrenheit);
    }

    // ---- file -----------------------------------------------------------------------

    public void Load() {
      TimelineData? data = HealthFile.Read(FilePath, "timeline", Parse, out string? problem);
      loadProblem = problem;
      lock (sync) {
        events.Clear();
        byKey.Clear();
        seen.Clear();
        snapshot = null;
        windowsLogUntil = DateTime.MinValue;
        if (data != null) {
          foreach (TimelineEvent e in data.Events)
            AddLocked(e);
          foreach (KeyValuePair<string, SeenPart> pair in data.Seen)
            seen[pair.Key] = pair.Value;
          snapshot = data.Snapshot;
          windowsLogUntil = data.WindowsLogUntil;
        }
        dirty = false;
      }
      RaiseChanged();
    }

    /// <summary>Writes the file when something changed. Returns false when it could not be written.</summary>
    public bool Save() {
      byte[] bytes;
      lock (sync) {
        if (!dirty)
          return true;
        bytes = ToBytes();
        dirty = false;
      }
      try {
        HealthFile.Write(FilePath, bytes);
        return true;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        lock (sync)
          dirty = true;
        return false;
      }
    }

    /// <summary>Deletes every event and the snapshot; the next snapshot starts the timeline again.</summary>
    public void ResetData() {
      lock (sync) {
        events.Clear();
        byKey.Clear();
        seen.Clear();
        snapshot = null;
        dirty = true;
      }
      Save();
      RaiseChanged();
    }

    private sealed class TimelineData {
      public readonly List<TimelineEvent> Events = new List<TimelineEvent>();
      public readonly Dictionary<string, SeenPart> Seen = new Dictionary<string, SeenPart>(StringComparer.Ordinal);
      public HardwareSnapshot? Snapshot;
      public DateTime WindowsLogUntil;
    }

    private byte[] ToBytes() {
      using (MemoryStream memory = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(memory)) {
        w.WriteStartObject();
        w.WriteString("format", FormatName);
        w.WriteNumber("version", FormatVersion);
        if (windowsLogUntil > DateTime.MinValue)
          w.WriteString("windowsLogUntil", HealthFile.Utc(windowsLogUntil));
        if (snapshot != null) {
          w.WritePropertyName("snapshot");
          snapshot.Write(w);
        }
        w.WriteStartArray("seen");
        foreach (KeyValuePair<string, SeenPart> pair in seen) {
          w.WriteStartObject();
          w.WriteString("key", pair.Key);
          w.WriteString("kind", pair.Value.Kind);
          w.WriteString("name", pair.Value.Name);
          w.WriteString("first", HealthFile.Utc(pair.Value.FirstUtc));
          w.WriteString("last", HealthFile.Utc(pair.Value.LastUtc));
          if (pair.Value.ReportedMissing)
            w.WriteBoolean("missing", true);
          w.WriteEndObject();
        }
        w.WriteEndArray();
        List<TimelineEvent> sorted = new List<TimelineEvent>(events);
        sorted.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));
        w.WriteStartArray("events");
        foreach (TimelineEvent e in sorted) {
          w.WriteStartObject();
          w.WriteString("key", e.Key);
          w.WriteString("time", HealthFile.Utc(e.TimeUtc));
          w.WriteString("kind", e.Kind.ToString());
          w.WriteString("title", e.Title);
          if (e.Detail != null) w.WriteString("detail", e.Detail);
          if (e.Part != null) w.WriteString("part", e.Part);
          if (e.Component != null) w.WriteString("component", e.Component);
          if (e.Before != null) w.WriteString("before", e.Before);
          if (e.After != null) w.WriteString("after", e.After);
          w.WriteString("source", e.Source);
          if (e.Values.Count > 0) {
            w.WriteStartObject("values");
            foreach (KeyValuePair<string, double> v in e.Values)
              HealthFile.WriteNumber(w, v.Key, v.Value, 3);
            w.WriteEndObject();
          }
          w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
        w.Flush();
        return memory.ToArray();
      }
    }

    private static TimelineData Parse(byte[] bytes) {
      return HealthFile.Parse(bytes, FormatName, FormatVersion, (root, version) => {
        TimelineData data = new TimelineData {
          WindowsLogUntil = HealthFile.ReadUtc(root, "windowsLogUntil") ?? DateTime.MinValue
        };
        if (root.TryGetProperty("snapshot", out JsonElement s) && s.ValueKind == JsonValueKind.Object)
          data.Snapshot = HardwareSnapshot.Read(s);
        if (root.TryGetProperty("seen", out JsonElement seenArray) && seenArray.ValueKind == JsonValueKind.Array)
          foreach (JsonElement p in seenArray.EnumerateArray()) {
            string? key = HealthFile.ReadString(p, "key");
            if (key == null)
              continue;
            data.Seen[key] = new SeenPart {
              Kind = HealthFile.ReadString(p, "kind") ?? "",
              Name = HealthFile.ReadString(p, "name") ?? "",
              FirstUtc = HealthFile.ReadUtc(p, "first") ?? DateTime.MinValue,
              LastUtc = HealthFile.ReadUtc(p, "last") ?? DateTime.MinValue,
              ReportedMissing = p.TryGetProperty("missing", out JsonElement m) && m.ValueKind == JsonValueKind.True
            };
          }
        if (root.TryGetProperty("events", out JsonElement array) && array.ValueKind == JsonValueKind.Array)
          foreach (JsonElement x in array.EnumerateArray()) {
            DateTime? time = HealthFile.ReadUtc(x, "time");
            if (time == null || !Enum.TryParse(HealthFile.ReadString(x, "kind"), out TimelineEventKind kind))
              continue;   // an event of a newer kind: skipped, the rest still reads
            TimelineEvent e = new TimelineEvent {
              Key = HealthFile.ReadString(x, "key") ?? "",
              TimeUtc = time.Value,
              Kind = kind,
              Title = HealthFile.ReadString(x, "title") ?? "",
              Detail = HealthFile.ReadString(x, "detail"),
              Part = HealthFile.ReadString(x, "part"),
              Component = HealthFile.ReadString(x, "component"),
              Before = HealthFile.ReadString(x, "before"),
              After = HealthFile.ReadString(x, "after"),
              Source = HealthFile.ReadString(x, "source") ?? "detected"
            };
            if (x.TryGetProperty("values", out JsonElement values) && values.ValueKind == JsonValueKind.Object)
              foreach (JsonProperty v in values.EnumerateObject()) {
                double n = HealthFile.Number(v.Value);
                if (!double.IsNaN(n))
                  e.Values[v.Name] = n;
              }
            data.Events.Add(e);
          }
        return data;
      });
    }
  }

  /// <summary>Finds what changed between two hardware snapshots.</summary>
  internal static class ChangeDetector {

    private static string PartWord(string kind) {
      switch (kind) {
        case "cpu": return "processor";
        case "gpu": return "graphics card";
        case "memory": return "memory";
        case "drive": return "drive";
        default: return "motherboard";
      }
    }

    private static string Capital(string text) {
      return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);
    }

    private static string Stamp(DateTime utc) {
      return utc.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
    }

    private static bool Changed(string? before, string? after) {
      return !string.IsNullOrWhiteSpace(before) && !string.IsNullOrWhiteSpace(after) &&
        !string.Equals(before!.Trim(), after!.Trim(), StringComparison.Ordinal);
    }

    public static List<TimelineEvent> Compare(HardwareSnapshot? previous, HardwareSnapshot current,
      Dictionary<string, SeenPart> seen) {
      List<TimelineEvent> found = new List<TimelineEvent>();
      DateTime now = current.TakenUtc;
      string stamp = Stamp(now);

      if (previous == null) {
        List<string> names = new List<string>();
        foreach (SnapshotPart p in current.Parts)
          if (p.Kind == "cpu" || p.Kind == "gpu")
            names.Add(p.Name);
        found.Add(new TimelineEvent {
          Key = "started:" + stamp, TimeUtc = now, Kind = TimelineEventKind.Started,
          Title = "The timeline starts", Detail = names.Count > 0 ? string.Join(", ", names) : null, Part = "system"
        });
      } else {
        if (Changed(previous.BiosVersion, current.BiosVersion) || Changed(previous.BiosDate, current.BiosDate))
          found.Add(new TimelineEvent {
            Key = "bios:" + stamp, TimeUtc = now, Kind = TimelineEventKind.BiosUpdated, Title = "BIOS updated",
            Detail = (previous.BiosVersion ?? "?") + " → " + (current.BiosVersion ?? "?") +
              (current.BiosDate != null ? " (dated " + current.BiosDate + ")" : ""),
            Part = "board", Before = previous.BiosVersion, After = current.BiosVersion
          });
        if (Changed(previous.WindowsBuild, current.WindowsBuild))
          found.Add(new TimelineEvent {
            Key = "windows:" + stamp, TimeUtc = now, Kind = TimelineEventKind.WindowsUpdated, Title = "Windows updated",
            Detail = "Build " + previous.WindowsBuild + " → " + current.WindowsBuild, Part = "system",
            Before = previous.WindowsBuild, After = current.WindowsBuild
          });
        if (Changed(previous.PawnIo, current.PawnIo))
          found.Add(new TimelineEvent {
            Key = "pawnio:" + stamp, TimeUtc = now, Kind = TimelineEventKind.PawnIoChanged,
            Title = "PawnIO driver changed", Detail = previous.PawnIo + " → " + current.PawnIo, Part = "system",
            Before = previous.PawnIo, After = current.PawnIo
          });
        Dictionary<string, SnapshotPart> before = new Dictionary<string, SnapshotPart>(StringComparer.Ordinal);
        foreach (SnapshotPart p in previous.Parts)
          before[p.Key] = p;
        foreach (SnapshotPart p in current.Parts) {
          if (!before.TryGetValue(p.Key, out SnapshotPart? old))
            continue;
          if (p.Kind == "cpu" && Changed(old.Version, p.Version))
            found.Add(new TimelineEvent {
              Key = "microcode:" + p.Name + ":" + stamp, TimeUtc = now, Kind = TimelineEventKind.MicrocodeChanged,
              Title = "Processor microcode changed", Detail = old.Version + " → " + p.Version, Part = "cpu",
              Component = p.Name, Before = old.Version, After = p.Version
            });
          else if (p.Kind == "gpu" && Changed(old.Version, p.Version))
            found.Add(new TimelineEvent {
              Key = "driver:" + p.Name + ":" + stamp, TimeUtc = now, Kind = TimelineEventKind.DriverUpdated,
              Title = "Graphics driver updated", Detail = old.Version + " → " + p.Version, Part = "gpu",
              Component = p.Name, Before = old.Version, After = p.Version
            });
          else if (p.Kind == "memory" && previous.ReadKinds.Contains("memory") && current.ReadKinds.Contains("memory") &&
            Changed(old.Detail, p.Detail))
            found.Add(new TimelineEvent {
              Key = "memory:" + stamp, TimeUtc = now, Kind = TimelineEventKind.MemoryChanged, Title = "Memory changed",
              Detail = old.Detail + " → " + p.Detail, Part = "memory", Before = old.Detail, After = p.Detail
            });
        }
      }

      // Parts: new ones at once, missing ones only after a few days of absence.
      HashSet<string> present = new HashSet<string>(StringComparer.Ordinal);
      foreach (SnapshotPart p in current.Parts) {
        if (p.Kind == "memory")
          continue;   // memory changes are a change of size or speed, above
        present.Add(p.Key);
        if (seen.TryGetValue(p.Key, out SeenPart? known)) {
          if (known.ReportedMissing && previous != null)
            found.Add(new TimelineEvent {
              Key = "back:" + p.Key + ":" + stamp, TimeUtc = now, Kind = TimelineEventKind.PartAdded,
              Title = Capital(PartWord(p.Kind)) + " found again: " + p.Name, Detail = p.Detail, Part = p.Kind,
              Component = p.Name, After = p.Name
            });
          known.ReportedMissing = false;
          known.LastUtc = now;
          continue;
        }
        seen[p.Key] = new SeenPart { FirstUtc = now, LastUtc = now, Kind = p.Kind, Name = p.Name };
        if (previous != null)
          found.Add(new TimelineEvent {
            Key = "added:" + p.Key + ":" + stamp, TimeUtc = now, Kind = TimelineEventKind.PartAdded,
            Title = "New " + PartWord(p.Kind) + ": " + p.Name, Detail = p.Detail, Part = p.Kind,
            Component = p.Name, After = p.Name
          });
      }
      foreach (KeyValuePair<string, SeenPart> pair in seen) {
        SeenPart s = pair.Value;
        if (present.Contains(pair.Key) || s.ReportedMissing || !current.ReadKinds.Contains(s.Kind) ||
          now - s.LastUtc < TimelineService.MissingAfter)
          continue;
        s.ReportedMissing = true;
        found.Add(new TimelineEvent {
          Key = "removed:" + pair.Key + ":" + stamp, TimeUtc = s.LastUtc, Kind = TimelineEventKind.PartRemoved,
          Title = Capital(PartWord(s.Kind)) + " no longer found: " + s.Name,
          Detail = "Last seen " + s.LastUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".",
          Part = s.Kind, Component = s.Name, Before = s.Name
        });
      }
      return found;
    }
  }
}
