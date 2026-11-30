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
using System.Security.Cryptography;
using System.Threading;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>
  /// One kind of work unit with its per-thread scratch memory: a pure
  /// function from a seed to a 64-bit result.
  /// </summary>
  internal sealed class CpuWorkload {

    private CpuWorkload(StressIntensity intensity, CpuVectorPath path) {
      Intensity = intensity;
      Path = path;
    }

    public StressIntensity Intensity { get; }
    public CpuVectorPath Path { get; }

    public static CpuWorkload For(StressIntensity intensity) {
      CpuVectorPath path = intensity == StressIntensity.Extreme ? CpuKernels.WidestPath
        : intensity == StressIntensity.Small ? CpuVectorPath.Vector128 : CpuVectorPath.Scalar;
      return new CpuWorkload(intensity, path);
    }

    /// <summary>"GFLOPS" or "MB/s".</summary>
    public string Unit => Intensity == StressIntensity.Medium ? "MB/s" : "GFLOPS";

    /// <summary>"AVX2 + FMA3", "SSE2 + FMA3 (128-bit)", "integer, hashing and FP, 4 MiB per thread".</summary>
    public string Description {
      get {
        switch (Intensity) {
          case StressIntensity.Small:
            return TrF("{0}, 64 KiB per thread", CpuKernels.HasFma128 ? "128-bit FMA" : "128-bit SSE2");
          case StressIntensity.Medium:
            return Tr("integer, hashing and FP, 4 MiB per thread");
          default:
            return CpuKernels.Describe(Path);
        }
      }
    }

    /// <summary>Per-thread scratch memory (a table or a working set).</summary>
    public object? NewScratch() {
      switch (Intensity) {
        case StressIntensity.Small: return CpuKernels.NewSmallTable();
        case StressIntensity.Medium: return CpuKernels.NewMediumBuffer();
        default: return null;
      }
    }

    public ulong Run(ulong seed, object? scratch, int flipAt = -1, int flipBit = 0) {
      switch (Intensity) {
        case StressIntensity.Small:
          return CpuKernels.RunSmall(seed, CpuKernels.SmallIterations, (double[])scratch!, flipAt, flipBit);
        case StressIntensity.Medium:
          return CpuKernels.RunMedium(seed, (ulong[])scratch!, CpuKernels.MediumStepsPerChain, flipAt, flipBit);
        default:
          return CpuKernels.RunExtreme(Path, seed, CpuKernels.ExtremeIterations(Path), flipAt, flipBit);
      }
    }

    /// <summary>Work of one unit in <see cref="Unit"/>·s (GFLOP or MB).</summary>
    public double WorkPerUnit {
      get {
        switch (Intensity) {
          case StressIntensity.Small: return CpuKernels.SmallFlops(CpuKernels.SmallIterations) / 1e9;
          case StressIntensity.Medium: return CpuKernels.MediumBytes(CpuKernels.MediumStepsPerChain) / 1e6;
          default: return CpuKernels.ExtremeFlops(Path, CpuKernels.ExtremeIterations(Path)) / 1e9;
        }
      }
    }
  }

  /// <summary>
  /// What the verification decided about a result that differed from the reference.
  /// </summary>
  internal enum MismatchVerdict {
    /// <summary>A third core agreed with the reference: the worker's core computed wrong.</summary>
    WorkerWrong,
    /// <summary>A third core agreed with the worker: the stored reference was wrong (and is replaced).</summary>
    ReferenceWrong,
    /// <summary>All three differ.</summary>
    NoAgreement
  }

  /// <summary>
  /// The processor test. Each worker thread is pinned to one logical
  /// processor and runs work units from a fixed set of seeds; each result is
  /// compared with a reference that two different cores computed (and
  /// agreed on) before the load started. A mismatch is re-computed on a
  /// third core, which decides whether the worker's core or the reference
  /// was wrong, so an error is always pinned to the right core.
  /// </summary>
  internal sealed class CpuStressEngine {

    internal const int SeedCount = 16;

    private readonly StressRun run;
    private readonly CpuWorkload workload;
    private readonly ulong[] seeds = new ulong[SeedCount];
    private readonly ulong[] reference = new ulong[SeedCount];
    private readonly object referenceSync = new object();

    public CpuStressEngine(StressRun run, StressIntensity intensity, ulong? seed = null) {
      this.run = run;
      workload = CpuWorkload.For(intensity);
      ulong s = seed ?? BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8), 0);
      for (int i = 0; i < SeedCount; i++)
        seeds[i] = CpuKernels.SplitMix(ref s);
    }

    public CpuWorkload Workload => workload;

    /// <summary>Tests only: makes a worker on this logical processor flip a bit in its next unit.</summary>
    internal volatile int InjectFaultOnLogical = -1;

    /// <summary>The logical processors the all-core test uses: all, or the first <paramref name="threads"/> spread over cores.</summary>
    internal static List<LogicalProcessor> ChooseProcessors(CpuTopology topology, int? threads) {
      var list = new List<LogicalProcessor>();
      int want = threads.HasValue ? Math.Max(1, Math.Min(threads.Value, topology.Logical.Count)) : topology.Logical.Count;
      // One thread per core first (the fastest cores first), then the SMT siblings.
      for (int sibling = 0; list.Count < want && sibling < 4; sibling++)
        foreach (PhysicalCore core in topology.Cores)
          if (sibling < core.Threads.Count && list.Count < want)
            list.Add(core.Threads[sibling]);
      return list;
    }

    /// <summary>The order core cycling visits the cores: the operating system's order (P-cores first on Intel hybrids).</summary>
    internal static List<PhysicalCore> CycleOrder(CpuTopology topology) {
      return new List<PhysicalCore>(topology.Cores);
    }

    /// <summary>Seconds per core for core cycling.</summary>
    internal static double SecondsPerCore(StressOptions options, int cores) {
      if (options.CoreCycleSeconds.HasValue)
        return Math.Max(1, options.CoreCycleSeconds.Value);
      return Math.Max(10, options.Duration.TotalSeconds / Math.Max(1, cores));
    }

    // ---- references -------------------------------------------------------------

    /// <summary>
    /// Computes the reference results on two different cores at once and
    /// compares them; a disagreement brings in a third core and a majority
    /// vote. Returns false (and reports an error) when no majority exists.
    /// </summary>
    internal bool ComputeReferences() {
      CpuTopology topology = run.Topology;
      int coreA = 0;
      int coreB = topology.Cores.Count > 1 ? topology.Cores.Count - 1 : 0;
      ulong[] a = new ulong[SeedCount], b = new ulong[SeedCount];
      Thread ta = StartPinned(() => ComputeAll(a), topology.Cores[coreA].Threads[0], "reference A");
      Thread tb = StartPinned(() => ComputeAll(b), topology.Cores[coreB].Threads[0], "reference B");
      ta.Join();
      tb.Join();
      if (run.Token.IsCancellationRequested)
        return false;
      bool same = true;
      for (int i = 0; i < SeedCount; i++)
        same &= a[i] == b[i];
      if (same) {
        Array.Copy(a, reference, SeedCount);
        return true;
      }
      int coreC = topology.Cores.Count > 2 ? topology.Cores.Count / 2 : coreA;
      ulong[] c = new ulong[SeedCount];
      Thread tc = StartPinned(() => ComputeAll(c), topology.Cores[coreC].Threads[0], "reference C");
      tc.Join();
      for (int i = 0; i < SeedCount; i++) {
        if (a[i] == b[i] || a[i] == c[i]) {
          reference[i] = a[i];
          if (a[i] != b[i])
            run.Error(TrF("Wrong result on {0} while preparing the test.", topology.Cores[coreB].Label), topology.Cores[coreB].Threads[0].Index);
          else if (a[i] != c[i])
            run.Error(TrF("Wrong result on {0} while preparing the test.", topology.Cores[coreC].Label), topology.Cores[coreC].Threads[0].Index);
        } else if (b[i] == c[i]) {
          reference[i] = b[i];
          run.Error(TrF("Wrong result on {0} while preparing the test.", topology.Cores[coreA].Label), topology.Cores[coreA].Threads[0].Index);
        } else {
          string unstable = Tr("Three cores gave three different results while preparing the test: the processor is not stable.");
          run.Error(unstable);
          // With "stop at the first error" off, the error alone ends nothing:
          // the test then waited two minutes and said it "did not get ready".
          run.RequestStop(StressOutcome.Failed, unstable);
          return false;
        }
      }
      return !run.Token.IsCancellationRequested;
    }

    private void ComputeAll(ulong[] results) {
      object? scratch = workload.NewScratch();
      for (int i = 0; i < SeedCount && !run.Token.IsCancellationRequested; i++)
        results[i] = workload.Run(seeds[i], scratch);
    }

    internal ulong Reference(int index) {
      lock (referenceSync)
        return reference[index];
    }

    internal static Thread StartPinned(Action body, LogicalProcessor processor, string name,
      ThreadPriority priority = ThreadPriority.BelowNormal) {
      Thread thread = new Thread(() => {
        try {
          ThreadAffinity.Set(processor.Affinity);
        } catch (Exception) {
          // Unpinned is still a valid (if less precise) test.
        }
        body();
      }, 1 << 20) {
        IsBackground = true,
        Priority = priority,
        Name = "Stress " + name
      };
      thread.Start();
      return thread;
    }

    // ---- the all-core test ---------------------------------------------------------

    /// <summary>Loads <paramref name="processors"/> until the run stops. Blocks.</summary>
    public void RunAll(IReadOnlyList<LogicalProcessor> processors) {
      if (!ComputeReferences())
        return;
      var threads = new List<Thread>();
      foreach (LogicalProcessor p in processors)
        run.Core(p.Core).Begin(run.Now);
      run.EngineReady();
      for (int i = 0; i < processors.Count; i++) {
        LogicalProcessor p = processors[i];
        int offset = i;
        threads.Add(StartPinned(() => Work(p, offset, run.Token), p,
          "CPU " + p.Index.ToString(CultureInfo.InvariantCulture)));
      }
      foreach (Thread t in threads)
        t.Join();
      foreach (LogicalProcessor p in processors)
        run.Core(p.Core).End(run.Now);
    }

    // ---- core cycling --------------------------------------------------------------

    /// <summary>
    /// Loads one core at a time, in <see cref="CycleOrder"/>, for
    /// <see cref="SecondsPerCore"/> each, around and around until the run
    /// stops. A core that failed is skipped on later rounds when the run
    /// goes on after errors. Blocks.
    /// </summary>
    public void RunCycle(Func<TimeSpan>? clock = null) {
      clock ??= () => run.Now;
      if (!ComputeReferences())
        return;
      List<PhysicalCore> order = CycleOrder(run.Topology);
      double seconds = SecondsPerCore(run.Options, order.Count);
      run.EngineReady();
      int round = 0;
      while (!run.Token.IsCancellationRequested) {
        bool any = false;
        foreach (PhysicalCore core in order) {
          if (run.Token.IsCancellationRequested)
            break;
          CoreTracker tracker = run.Core(core.Index);
          if (round > 0 && tracker.State == StressCoreState.Failed)
            continue;
          any = true;
          RunOnCore(core, TimeSpan.FromSeconds(seconds), clock);
        }
        if (!any)
          break;   // every core failed
        round++;
      }
      run.CurrentCore = null;
    }

    private void RunOnCore(PhysicalCore core, TimeSpan length, Func<TimeSpan> clock) {
      run.CurrentCore = core.Index;
      CoreTracker tracker = run.Core(core.Index);
      tracker.Begin(run.Now);
      int errorsBefore = tracker.Errors;
      using (var phase = CancellationTokenSource.CreateLinkedTokenSource(run.Token)) {
        int count = run.Options.CoreCycleBothThreads ? core.Threads.Count : 1;
        var threads = new List<Thread>();
        for (int t = 0; t < count; t++) {
          LogicalProcessor p = core.Threads[t];
          int offset = core.Index + t;
          threads.Add(StartPinned(() => Work(p, offset, phase.Token), p,
            "core " + core.Index.ToString(CultureInfo.InvariantCulture)));
        }
        TimeSpan end = clock() + length;
        while (clock() < end && !run.Token.IsCancellationRequested) {
          if (tracker.Errors > errorsBefore)
            break;   // this core failed: go on to the next one
          run.Token.WaitHandle.WaitOne(50);
        }
        phase.Cancel();
        foreach (Thread t in threads)
          t.Join();
      }
      tracker.End(run.Now);
    }

    // ---- the worker ------------------------------------------------------------------

    private void Work(LogicalProcessor processor, int offset, CancellationToken token) {
      object? scratch;
      try {
        scratch = workload.NewScratch();
      } catch (OutOfMemoryException) {
        run.CouldNotRun(Tr("Not enough memory for the processor test's working set."));
        return;
      }
      double work = workload.WorkPerUnit;
      int n = offset * 5;
      while (!token.IsCancellationRequested) {
        int index = (int)((uint)n % SeedCount);
        n++;
        int flipAt = -1;
        if (InjectFaultOnLogical == processor.Index) {
          InjectFaultOnLogical = -1;
          flipAt = 1000;
        }
        ulong result = workload.Run(seeds[index], scratch, flipAt, 37);
        if (result != Reference(index))
          Mismatch(processor, index, result);
        else
          run.AddCpuWork(work);
      }
    }

    private void Mismatch(LogicalProcessor processor, int index, ulong result) {
      MismatchVerdict verdict = Referee(processor, index, result);
      string where = run.Topology.Describe(processor.Index);
      switch (verdict) {
        case MismatchVerdict.WorkerWrong:
          run.Error(TrF("Wrong result on {0}: the processor is not stable at these settings.", where), processor.Index);
          break;
        case MismatchVerdict.ReferenceWrong:
          run.Error(Tr("A stored reference result was wrong and was replaced: a core or the memory holding it is not stable."));
          break;
        default:
          run.Error(TrF("Wrong result on {0}, and another core disagreed as well: the processor is not stable.", where), processor.Index);
          break;
      }
    }

    /// <summary>Re-computes the unit on a core other than the worker's and decides who was wrong.</summary>
    internal MismatchVerdict Referee(LogicalProcessor worker, int index, ulong result) {
      CpuTopology topology = run.Topology;
      PhysicalCore other = topology.Cores[(worker.Core + topology.Cores.Count / 2 + 1) % topology.Cores.Count];
      if (other.Index == worker.Core && topology.Cores.Count > 1)
        other = topology.Cores[(worker.Core + 1) % topology.Cores.Count];
      ulong check = 0;
      Thread t = StartPinned(() => check = workload.Run(seeds[index], workload.NewScratch()),
        other.Threads[0], "referee", ThreadPriority.Normal);
      t.Join();
      return Decide(Reference(index), result, check, index);
    }

    internal MismatchVerdict Decide(ulong stored, ulong worker, ulong referee, int index) {
      if (referee == stored)
        return MismatchVerdict.WorkerWrong;
      if (referee == worker) {
        lock (referenceSync)
          reference[index] = worker;
        return MismatchVerdict.ReferenceWrong;
      }
      return MismatchVerdict.NoAgreement;
    }
  }
}
