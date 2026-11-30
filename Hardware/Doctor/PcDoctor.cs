/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Reports;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.Hardware.Doctor {

  /// <summary>Everything the PC doctor reads. Every part is optional; a missing part is reported as missing.</summary>
  public sealed class DoctorInput {
    public DateTime NowUtc { get; set; } = DateTime.UtcNow;
    public int CrashDays { get; set; } = 30;
    public ISensorHistorySource? History { get; set; }
    public IReadOnlyList<CrashEvent>? Events { get; set; }
    public string? EventsProblem { get; set; }
    public IReadOnlyList<ThrottleEvent>? Throttling { get; set; }
    public PsuTelemetry? Psu { get; set; }
    public IReadOnlyList<PsuRail>? BoardRails { get; set; }
    public IReadOnlyList<VersionChange>? Changes { get; set; }
    public IReadOnlyList<BenchmarkResult>? Benchmarks { get; set; }
    public IReadOnlyList<StressRunRecord>? Runs { get; set; }
    /// <summary>The most recent changes compared, at most.</summary>
    public int MaxChanges { get; set; } = 3;
    /// <summary>Changes older than this are not compared any more.</summary>
    public int ChangeDays { get; set; } = 180;
  }

  /// <summary>
  /// The PC doctor's findings: crashes and restarts, the power supply, and
  /// BIOS or driver changes. Every finding is a <see cref="HealthItem"/>
  /// (verdict, headline, evidence, confidence, limits), the model the PC
  /// health report and "Check my PC" share.
  /// </summary>
  public sealed class DoctorReport {
    public DateTime GeneratedUtc { get; init; }
    public CrashAnalysis Crashes { get; init; } = new CrashAnalysis();
    public PsuAnalysis PowerSupply { get; init; } = new PsuAnalysis();
    /// <summary>The most recent BIOS and graphics driver changes, newest first, each compared before and after.</summary>
    public List<BeforeAfterResult> Changes { get; init; } = new List<BeforeAfterResult>();

    /// <summary>Every finding, in the order the Health page shows them.</summary>
    public List<HealthItem> Items {
      get {
        List<HealthItem> list = new List<HealthItem>(Crashes.Findings);
        list.AddRange(PowerSupply.Findings);
        foreach (BeforeAfterResult r in Changes)
          list.Add(r.Item);
        return list;
      }
    }

    /// <summary>
    /// The findings the PC health report adds: the crash findings that are
    /// not already its "Windows errors" check (a quiet log, OHM Bench's own
    /// crashes), the power supply, and each compared change.
    /// </summary>
    public List<HealthItem> ReportItems {
      get {
        List<HealthItem> list = new List<HealthItem>();
        foreach (HealthItem item in Crashes.Findings) {
          if (item.Area != CrashAnalyzer.Area || item.Verdict == HealthVerdict.NotEnoughData)
            continue;
          if (item.Id == "Hardware errors (WHEA)")
            continue; // the report's own Windows errors check counts these
          if (item.Id == "Unexpected restarts" && item.Verdict == HealthVerdict.Good)
            continue;
          list.Add(item);
        }
        foreach (HealthItem item in PowerSupply.Findings)
          if (PowerSupply.HasTelemetry || PowerSupply.Rails.Count > 0)
            list.Add(item);
        foreach (BeforeAfterResult r in Changes)
          if (r.Item.Verdict != HealthVerdict.NotEnoughData)
            list.Add(r.Item);
        return list;
      }
    }
  }

  /// <summary>Runs the three analyses. Pure: no I/O, safe on any thread.</summary>
  public static class PcDoctor {

    public static DoctorReport Analyze(DoctorInput input) {
      CrashAnalysis crashes = CrashAnalyzer.Analyze(new CrashAnalysisInput {
        NowUtc = input.NowUtc, Days = input.CrashDays, Events = input.Events ?? Array.Empty<CrashEvent>(),
        Problem = input.Events == null ? input.EventsProblem ?? Tr("The Windows logs were not read.") : input.EventsProblem,
        History = input.History, Throttling = input.Throttling
      });
      PsuAnalysis psu = PsuAnalyzer.Analyze(new PsuAnalysisInput {
        NowUtc = input.NowUtc, Telemetry = input.Psu, BoardRails = input.BoardRails, History = input.History
      });
      List<BeforeAfterResult> changes = new List<BeforeAfterResult>();
      if (input.Changes != null) {
        List<VersionChange> recent = new List<VersionChange>();
        foreach (VersionChange c in input.Changes)
          if (c.DetectedUtc >= input.NowUtc.AddDays(-input.ChangeDays))
            recent.Add(c);
        recent.Sort((a, b) => b.DetectedUtc.CompareTo(a.DetectedUtc));
        for (int i = 0; i < recent.Count && i < input.MaxChanges; i++)
          changes.Add(BeforeAfterAnalyzer.Compare(new BeforeAfterInput {
            NowUtc = input.NowUtc, Change = recent[i], History = input.History, Benchmarks = input.Benchmarks, Runs = input.Runs
          }));
      }
      return new DoctorReport { GeneratedUtc = input.NowUtc, Crashes = crashes, PowerSupply = psu, Changes = changes };
    }
  }

  /// <summary>What the PC doctor copies from the sensor tree, on the thread that owns it.</summary>
  public sealed class DoctorSnapshot {
    public ISensorHistorySource? History { get; init; }
    public PsuTelemetry? Psu { get; init; }
    public List<PsuRail> BoardRails { get; init; } = new List<PsuRail>();

    /// <summary>Copies the history and the power supply readings. Call under the poller lock (a memory copy, a few milliseconds).</summary>
    public static DoctorSnapshot Capture(IComputer computer) {
      return new DoctorSnapshot {
        History = SensorTreeHistorySource.Capture(computer),
        Psu = PsuTelemetry.Find(computer),
        BoardRails = PsuTelemetry.BoardRails(computer)
      };
    }

    /// <summary>The same snapshot reading its history from <paramref name="history"/> (the long history, for one).</summary>
    public DoctorSnapshot WithHistory(ISensorHistorySource? history) {
      return new DoctorSnapshot { History = history, Psu = Psu, BoardRails = BoardRails };
    }
  }

  /// <summary>
  /// The PC doctor in the application: keeps the BIOS and driver change
  /// store, reads the Windows logs at most every ten minutes, and keeps the
  /// latest report for the Health page, the PC health report and "Check my
  /// PC". <see cref="Analyze"/> does I/O; call it on a pool thread. Thread-safe.
  /// </summary>
  public sealed class DoctorService {

    /// <summary>The Windows logs are read again after this long.</summary>
    public static readonly TimeSpan EventCacheTime = TimeSpan.FromMinutes(10);

    private readonly object sync = new object();
    private readonly ICrashEventSource events;
    private readonly Func<DateTime> clock;
    private List<CrashEvent>? cachedEvents;
    private string? cachedProblem;
    private DateTime cachedUtc;
    private volatile DoctorReport? latest;

    public DoctorService(string dataDirectory) : this(dataDirectory, null, null) { }

    internal DoctorService(string dataDirectory, ICrashEventSource? events, Func<DateTime>? clock) {
      Versions = new VersionChangeStore(dataDirectory);
      this.events = events ?? new WindowsCrashEventSource();
      this.clock = clock ?? (() => DateTime.UtcNow);
    }

    public VersionChangeStore Versions { get; }

    /// <summary>The latest report, or null before the first analysis.</summary>
    public DoctorReport? LatestReport => latest;

    /// <summary>Raised on the analysing thread after each analysis.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Notes the firmware and driver versions (once a start and once a day
    /// is plenty), keeping the readings from before a change, and adds BIOS
    /// changes the stability test history shows. Pool thread.
    /// </summary>
    public List<VersionChange> ObserveVersions(VersionSnapshot snapshot, ISensorHistorySource? history,
      IReadOnlyList<StressRunRecord>? runs) {
      DateTime now = clock();
      DateTime boot = now - TimeSpan.FromMilliseconds(Environment.TickCount64);
      if (runs != null)
        Versions.Backfill(runs);
      return Versions.Observe(snapshot, now, history, boot);
    }

    /// <summary>Reads the logs (cached), analyses and keeps the report. Pool thread.</summary>
    public DoctorReport Analyze(DoctorSnapshot snapshot, IReadOnlyList<ThrottleEvent>? throttling,
      IReadOnlyList<BenchmarkResult>? benchmarks, IReadOnlyList<StressRunRecord>? runs, bool refreshEvents = false) {
      DateTime now = clock();
      List<CrashEvent> list;
      string? problem;
      lock (sync) {
        if (cachedEvents == null || refreshEvents || (now - cachedUtc).Duration() > EventCacheTime) {
          (cachedEvents, cachedProblem) = events.Read(now.AddDays(-30));
          cachedUtc = now;
        }
        list = cachedEvents;
        problem = cachedProblem;
      }
      DoctorReport report = PcDoctor.Analyze(new DoctorInput {
        NowUtc = now, History = snapshot.History, Events = list, EventsProblem = problem, Throttling = throttling,
        Psu = snapshot.Psu, BoardRails = snapshot.BoardRails, Changes = Versions.Changes, Benchmarks = benchmarks, Runs = runs
      });
      latest = report;
      Changed?.Invoke(this, EventArgs.Empty);
      return report;
    }
  }
}
