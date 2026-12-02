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
using System.Linq;
using System.Text;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>Why the application started in safe mode.</summary>
  public enum SafeModeReason {
    None,
    /// <summary>It did not close properly several times in a short while.</summary>
    RepeatedProblems,
    /// <summary>Started with --safe.</summary>
    CommandLine,
    /// <summary>Shift was held while it started.</summary>
    ShiftKey
  }

  /// <summary>
  /// Safe mode, for one session: no fan speed is written (the saved fan
  /// settings are kept for the next normal start), no lighting control, no
  /// integrations (MQTT, in-game overlay, web server), no stress tests or
  /// benchmarks, and the hardware groups that were being opened when the
  /// application last stopped unexpectedly are left out. Nothing is changed
  /// in the saved settings.
  /// </summary>
  public static class SafeMode {

    public const string CommandLineFlag = "--safe";

    private static volatile bool active;
    private static string[] skippedGroups = Array.Empty<string>();

    public static bool IsActive {
      get { return active; }
    }

    public static SafeModeReason Reason { get; private set; }

    /// <summary>Unclean starts that led to safe mode (for the banner and the log).</summary>
    public static int UncleanStarts { get; private set; }

    /// <summary>Hardware groups left out this session, by the names Computer uses ("Motherboard", ...).</summary>
    public static IReadOnlyList<string> SkippedGroups {
      get { return skippedGroups; }
    }

    /// <summary>The sentence a stress test or benchmark refuses with.</summary>
    public const string StressBlocked = "Stress tests and benchmarks are off in safe mode. " +
      "Start OHM Bench normally to run them.";

    public static void Activate(SafeModeReason reason, int uncleanStarts, IEnumerable<string>? groups) {
      List<string> list = new List<string>();
      if (groups != null)
        foreach (string g in groups)
          if (!string.IsNullOrWhiteSpace(g) && !list.Contains(g))
            list.Add(g);
      skippedGroups = list.ToArray();
      Reason = reason;
      UncleanStarts = uncleanStarts;
      active = reason != SafeModeReason.None;
    }

    /// <summary>For tests.</summary>
    internal static void Deactivate() {
      active = false;
      Reason = SafeModeReason.None;
      UncleanStarts = 0;
      skippedGroups = Array.Empty<string>();
    }

    public static bool IsGroupSkipped(string name) {
      if (!active)
        return false;
      foreach (string g in skippedGroups)
        if (string.Equals(g, name, StringComparison.OrdinalIgnoreCase))
          return true;
      return false;
    }

    /// <summary>
    /// Told by Computer when a hardware group starts (true) and finishes
    /// (false) opening, so a crash while opening one can be traced to it.
    /// </summary>
    public static Action<string, bool>? GroupOpening { get; set; }

    internal static void ReportGroupOpening(string name, bool opening) {
      try {
        GroupOpening?.Invoke(name, opening);
      } catch (Exception) {
        // Bookkeeping must never stop the hardware from opening.
      }
    }

    /// <summary>What is off, in words, for the banner: "fan control, lighting, ...".</summary>
    public static string DescribeOff() {
      List<string> parts = new List<string> {
        Tr("fan control"), Tr("lighting"), Tr("integrations (MQTT, overlay, web server)"), Tr("stress tests")
      };
      if (skippedGroups.Length > 0)
        parts.Add(TrF("reading the {0}", string.Join(", ", skippedGroups).ToLowerInvariant()));
      return TrF("{0} and {1}", string.Join(", ", parts.Take(parts.Count - 1)), parts[parts.Count - 1]);
    }

    /// <summary>Why, in words, for the banner.</summary>
    public static string DescribeReason() {
      switch (Reason) {
        case SafeModeReason.CommandLine: return Tr("Started in safe mode (--safe)");
        case SafeModeReason.ShiftKey: return Tr("Started in safe mode (Shift was held)");
        default: return Tr("Started in safe mode after repeated problems");
      }
    }
  }

  /// <summary>What <see cref="SessionMarker.Begin"/> found about earlier sessions.</summary>
  public sealed class SessionCheck {
    public SessionCheck(int recentUncleanStarts, bool previousUnclean, IReadOnlyList<string> groupsOpenAtCrash) {
      RecentUncleanStarts = recentUncleanStarts;
      PreviousUnclean = previousUnclean;
      GroupsOpenAtCrash = groupsOpenAtCrash;
    }

    /// <summary>Sessions that ended without closing properly within <see cref="SessionMarker.Window"/>.</summary>
    public int RecentUncleanStarts { get; }

    /// <summary>True when the session right before this one did not close properly.</summary>
    public bool PreviousUnclean { get; }

    /// <summary>Hardware groups that were being opened when a recent session stopped.</summary>
    public IReadOnlyList<string> GroupsOpenAtCrash { get; }

    /// <summary>True when this start should be in safe mode.</summary>
    public bool ShouldStartSafe {
      get { return PreviousUnclean && RecentUncleanStarts >= SessionMarker.Threshold; }
    }
  }

  /// <summary>
  /// Crash-loop detection. A marker file is written at start and removed on
  /// a clean exit; a marker still there at the next start means that session
  /// ended badly (a crash, a hang that was ended, a power cut). After
  /// <see cref="Threshold"/> such starts within <see cref="Window"/>, the
  /// next start is in safe mode. While a hardware group opens, its name is
  /// in the marker too, so a crash inside a driver can be traced to it.
  /// </summary>
  public sealed class SessionMarker {

    public const string MarkerName = "session-running.txt";
    public const string HistoryName = "session-problems.txt";

    /// <summary>Unclean starts within <see cref="Window"/> that turn safe mode on.</summary>
    public const int Threshold = 2;

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private const int MaxHistory = 20;

    private readonly string directory;
    private readonly Func<DateTime> clock;
    private readonly object sync = new object();
    private readonly List<string> opening = new List<string>();
    private DateTime startedUtc;
    private bool begun;

    public SessionMarker(string directory, Func<DateTime>? clock = null) {
      this.directory = directory;
      this.clock = clock ?? (() => DateTime.UtcNow);
    }

    private string MarkerPath => Path.Combine(directory, MarkerName);
    private string HistoryPath => Path.Combine(directory, HistoryName);

    /// <summary>
    /// Reads what the previous session left, writes this session's marker and
    /// returns what was found. Never throws.
    /// </summary>
    public SessionCheck Begin() {
      DateTime now = clock();
      List<(DateTime Time, string[] Groups)> history = ReadHistory();
      bool previousUnclean = false;
      try {
        if (File.Exists(MarkerPath)) {
          previousUnclean = true;
          (DateTime started, string[] open) = ParseMarker(File.ReadAllLines(MarkerPath));
          history.Add((started == DateTime.MinValue ? now : started, open));
        }
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
      history.RemoveAll(h => now - h.Time > TimeSpan.FromDays(7));
      while (history.Count > MaxHistory)
        history.RemoveAt(0);
      WriteHistory(history);

      int recent = 0;
      List<string> groups = new List<string>();
      foreach ((DateTime time, string[] g) in history) {
        if (now - time > Window || time > now + TimeSpan.FromMinutes(5))
          continue;
        recent++;
        foreach (string name in g)
          if (!groups.Contains(name))
            groups.Add(name);
      }

      lock (sync) {
        startedUtc = now;
        opening.Clear();
        begun = true;
        WriteMarker();
      }
      return new SessionCheck(recent, previousUnclean, groups);
    }

    /// <summary>A hardware group starts (true) or finishes (false) opening.</summary>
    public void GroupOpening(string name, bool isOpening) {
      lock (sync) {
        if (!begun)
          return;
        if (isOpening) {
          opening.Add(name);
        } else {
          opening.Remove(name);
        }
        WriteMarker();
      }
    }

    /// <summary>A clean exit: the marker goes and earlier problems are forgotten.</summary>
    public void EndClean() {
      lock (sync) {
        begun = false;
        TryDelete(MarkerPath);
        TryDelete(HistoryPath);
      }
    }

    /// <summary>"Start normally": forget earlier problems so the next start is not in safe mode.</summary>
    public void ForgetProblems() {
      TryDelete(HistoryPath);
    }

    /// <summary>The same, without an instance (from the banner).</summary>
    public static void ForgetProblems(string directory) {
      TryDelete(Path.Combine(directory, HistoryName));
    }

    private void WriteMarker() {
      StringBuilder text = new StringBuilder();
      text.Append("started=").Append(startedUtc.ToString("o", CultureInfo.InvariantCulture)).Append('\n');
      foreach (string name in opening)
        text.Append("opening=").Append(name).Append('\n');
      try {
        Directory.CreateDirectory(directory);
        DataPathGuard.Check(MarkerPath);
        File.WriteAllText(MarkerPath, text.ToString());
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
    }

    internal static (DateTime Started, string[] Groups) ParseMarker(string[] lines) {
      DateTime started = DateTime.MinValue;
      List<string> groups = new List<string>();
      foreach (string raw in lines) {
        string line = raw.Trim();
        if (line.StartsWith("started=", StringComparison.Ordinal)) {
          if (DateTime.TryParse(line.Substring(8), CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out DateTime t))
            started = t.ToUniversalTime();
        } else if (line.StartsWith("opening=", StringComparison.Ordinal)) {
          string name = line.Substring(8).Trim();
          if (name.Length > 0 && name.Length < 80 && !groups.Contains(name))
            groups.Add(name);
        }
      }
      return (started, groups.ToArray());
    }

    private List<(DateTime, string[])> ReadHistory() {
      List<(DateTime, string[])> list = new List<(DateTime, string[])>();
      try {
        if (!File.Exists(HistoryPath))
          return list;
        foreach (string raw in File.ReadAllLines(HistoryPath)) {
          string[] parts = raw.Split('|');
          if (parts.Length == 0 || !DateTime.TryParse(parts[0], CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out DateTime t))
            continue;
          string[] groups = parts.Length > 1 && parts[1].Length > 0
            ? parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : Array.Empty<string>();
          list.Add((t.ToUniversalTime(), groups));
        }
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
      return list;
    }

    private void WriteHistory(List<(DateTime Time, string[] Groups)> history) {
      try {
        if (history.Count == 0) {
          TryDelete(HistoryPath);
          return;
        }
        StringBuilder text = new StringBuilder();
        foreach ((DateTime time, string[] groups) in history)
          text.Append(time.ToString("o", CultureInfo.InvariantCulture)).Append('|')
            .Append(string.Join(",", groups)).Append('\n');
        Directory.CreateDirectory(directory);
        DataPathGuard.Check(HistoryPath);
        File.WriteAllText(HistoryPath, text.ToString());
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
    }

    private static void TryDelete(string path) {
      try {
        if (File.Exists(path)) {
          DataPathGuard.Check(path);
          File.Delete(path);
        }
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
    }
  }
}
