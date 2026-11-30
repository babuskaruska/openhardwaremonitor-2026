/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>
  /// The shared state of one run, written by the load engines and the
  /// monitor and read by <see cref="StressService.Status"/>. Thread-safe.
  /// </summary>
  internal sealed class StressRun {

    /// <summary>At most this many events are kept (errors are still counted).</summary>
    internal const int MaxEvents = 400;

    private readonly object sync = new object();
    private readonly CancellationTokenSource stop = new CancellationTokenSource();
    private readonly List<StressEvent> events = new List<StressEvent>();
    private readonly Func<TimeSpan> clock;
    private readonly CoreTracker[] cores;
    private StressOutcome? requested;
    private string? requestedMessage;
    private int errors;
    private int whea;
    private double cpuWork, gpuWork;
    private TimeSpan? loadStartedAt;
    private int pendingEngines;

    public StressRun(StressOptions options, CpuTopology topology, Func<TimeSpan>? clock = null) {
      Options = options;
      Topology = topology;
      if (clock == null) {
        Stopwatch watch = Stopwatch.StartNew();
        clock = () => watch.Elapsed;
      }
      this.clock = clock;
      cores = new CoreTracker[topology.Cores.Count];
      for (int i = 0; i < cores.Length; i++)
        cores[i] = new CoreTracker();
    }

    public StressOptions Options { get; }
    public CpuTopology Topology { get; }
    public CancellationToken Token => stop.Token;

    /// <summary>Time since the run object was made (preparation included).</summary>
    public TimeSpan Now => clock();

    /// <summary>Time under load: zero until every engine has started.</summary>
    public TimeSpan Elapsed {
      get {
        TimeSpan? start = loadStartedAt;
        return start.HasValue ? clock() - start.Value : TimeSpan.Zero;
      }
    }

    public bool LoadStarted => loadStartedAt.HasValue;

    /// <summary>The core-cycling test's core under test; null otherwise.</summary>
    public int? CurrentCore { get; set; }

    public string Phase { get; set; } = "preparing";

    public int Errors => Volatile.Read(ref errors);
    public int WheaErrors => Volatile.Read(ref whea);

    public StressOutcome? RequestedOutcome {
      get { lock (sync) return requested; }
    }

    public string? RequestedMessage {
      get { lock (sync) return requestedMessage; }
    }

    /// <summary>Called once per engine before it starts; load time counts once all have reported ready.</summary>
    public void ExpectEngines(int count) {
      lock (sync)
        pendingEngines = count;
    }

    /// <summary>An engine finished its preparation and is loading the hardware now.</summary>
    public void EngineReady() {
      lock (sync) {
        if (pendingEngines > 0)
          pendingEngines--;
        if (pendingEngines == 0 && !loadStartedAt.HasValue) {
          loadStartedAt = clock();
          Phase = "running";
        }
      }
    }

    /// <summary>Ends the run with this outcome; the first request wins.</summary>
    public void RequestStop(StressOutcome outcome, string? message) {
      lock (sync) {
        if (requested.HasValue)
          return;
        requested = outcome;
        requestedMessage = message;
      }
      try {
        stop.Cancel();
      } catch (ObjectDisposedException) {
      }
    }

    public void AddEvent(string kind, string message, int? core = null, int? logical = null) {
      // Whether the message already names the core (by its label, which is not translated).
      bool namesCore = core.HasValue && core.Value >= 0 && core.Value < Topology.Cores.Count &&
        Topology.Cores[core.Value].Label.Length > 0 &&
        message.IndexOf(Topology.Cores[core.Value].Label, StringComparison.Ordinal) >= 0;
      StressEvent e = new StressEvent(Elapsed, kind, message, core) { LogicalProcessor = logical, NamesCore = namesCore };
      lock (sync) {
        if (events.Count < MaxEvents)
          events.Add(e);
      }
    }

    public void Info(string message) => AddEvent("info", message);

    /// <summary>A wrong result. Stops the run when <see cref="StressOptions.StopOnError"/> is set.</summary>
    public void Error(string message, int? logical = null) {
      int? core = null;
      if (logical.HasValue && logical.Value >= 0 && logical.Value < Topology.Logical.Count) {
        core = Topology.Logical[logical.Value].Core;
        cores[core.Value].AddError();
      }
      Interlocked.Increment(ref errors);
      AddEvent("error", message, core, logical);
      if (Options.StopOnError)
        RequestStop(StressOutcome.Failed, message);
    }

    /// <summary>A memory error (main or video memory): an <see cref="Error"/> kept as the run's first memory error.</summary>
    public void MemoryError(string message, int? logical = null) {
      Interlocked.CompareExchange(ref firstMemoryError, message, null);
      Error(message, logical);
    }

    private string? firstMemoryError;

    /// <summary>The first memory error's message, or null.</summary>
    public string? FirstMemoryError => Volatile.Read(ref firstMemoryError);

    /// <summary>A Windows hardware error record. Always fails the run (it does not have to stop).</summary>
    public void Whea(string message, int? logical) {
      int? core = null;
      if (logical.HasValue && logical.Value >= 0 && logical.Value < Topology.Logical.Count)
        core = Topology.Logical[logical.Value].Core;
      Interlocked.Increment(ref whea);
      AddEvent("whea", message, core, logical);
      if (Options.StopOnError)
        RequestStop(StressOutcome.Failed, message);
    }

    public void CouldNotRun(string message) => RequestStop(StressOutcome.CouldNotRun, message);

    public void AddCpuWork(double amount) {
      lock (sync)
        cpuWork += amount;
    }

    public void AddGpuWork(double amount) {
      lock (sync)
        gpuWork += amount;
    }

    public (double Cpu, double Gpu) Work {
      get { lock (sync) return (cpuWork, gpuWork); }
    }

    public IReadOnlyList<StressEvent> Events {
      get { lock (sync) return events.ToArray(); }
    }

    public CoreTracker Core(int index) => cores[index];

    public int CoreCount => cores.Length;

    public bool AnyCoreTracked {
      get {
        foreach (CoreTracker c in cores)
          if (c.State != StressCoreState.Untested)
            return true;
        return false;
      }
    }

    public IReadOnlyList<StressCoreResult> CoreResults() {
      if (!AnyCoreTracked)
        return Array.Empty<StressCoreResult>();
      var list = new StressCoreResult[cores.Length];
      for (int i = 0; i < cores.Length; i++) {
        PhysicalCore core = Topology.Cores[i];
        int[] logical = new int[core.Threads.Count];
        for (int t = 0; t < logical.Length; t++)
          logical[t] = core.Threads[t].Index;
        list[i] = cores[i].Snapshot(i, core.Label, core.TypeLetter, logical, clock());
      }
      return list;
    }

    public void Dispose() {
      stop.Dispose();
    }
  }

  /// <summary>Per-core progress of a processor test.</summary>
  internal sealed class CoreTracker {
    private readonly object sync = new object();
    private StressCoreState state;
    private int errors;
    private TimeSpan tested;
    private TimeSpan? since;

    public StressCoreState State {
      get { lock (sync) return state; }
    }

    public int Errors {
      get { lock (sync) return errors; }
    }

    public void Begin(TimeSpan now) {
      lock (sync) {
        since = now;
        if (state != StressCoreState.Failed)
          state = StressCoreState.Testing;
      }
    }

    public void End(TimeSpan now) {
      lock (sync) {
        if (since.HasValue)
          tested += now - since.Value;
        since = null;
        if (state == StressCoreState.Testing)
          state = StressCoreState.Passed;
      }
    }

    public void AddError() {
      lock (sync) {
        errors++;
        state = StressCoreState.Failed;
      }
    }

    public StressCoreResult Snapshot(int index, string label, string type, int[] logical, TimeSpan now) {
      lock (sync) {
        TimeSpan total = tested + (since.HasValue ? now - since.Value : TimeSpan.Zero);
        return new StressCoreResult {
          Core = index, Label = label, Type = type, LogicalProcessors = logical,
          State = state, Errors = errors, Tested = total
        };
      }
    }
  }
}
