/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using OpenHardwareMonitor.Hardware.Stress;
using Xunit;
using Xunit.Abstractions;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Short real-hardware checks (each at most about 10 s), for a developer
  /// on a real PC. They do nothing unless OHM_STRESS_SMOKE is set to 1, so
  /// the normal test run and CI never load the machine.
  /// </summary>
  public class StressSmokeTests {

    private readonly ITestOutputHelper output;

    public StressSmokeTests(ITestOutputHelper output) {
      this.output = output;
    }

    private static bool Enabled => Environment.GetEnvironmentVariable("OHM_STRESS_SMOKE") == "1";

    [Fact]
    public void SmokeCpuExtreme() {
      if (!Enabled)
        return;
      var options = new StressOptions { Kind = StressKind.Cpu, Intensity = StressIntensity.Extreme };
      var run = new StressRun(options, CpuTopology.Current);
      run.ExpectEngines(1);
      var engine = new CpuStressEngine(run, StressIntensity.Extreme);
      var watch = Stopwatch.StartNew();
      var t = new Thread(() => engine.RunAll(CpuStressEngine.ChooseProcessors(run.Topology, null)));
      t.Start();
      while (!run.LoadStarted)
        Thread.Sleep(10);
      double prep = watch.Elapsed.TotalSeconds;
      Thread.Sleep(8000);
      double work = run.Work.Cpu;
      double seconds = run.Elapsed.TotalSeconds;
      run.RequestStop(StressOutcome.Cancelled, null);
      t.Join();
      output.WriteLine($"CPU Extreme ({engine.Workload.Description}, {run.Topology.Logical.Count} threads): {work / seconds:0} GFLOPS verified, " +
        $"preparation {prep:0.00} s, errors {run.Errors}");
      Assert.Equal(0, run.Errors);
    }

    [Fact]
    public void SmokeCpuBenchmarkSingleThread() {
      if (!Enabled)
        return;
      var runner = new BenchmarkRunner { Warmup = TimeSpan.FromSeconds(1), CpuPhase = TimeSpan.FromSeconds(4) };
      double rate = runner.CpuRate(1, CancellationToken.None);
      output.WriteLine($"Benchmark unit, one thread: {rate:0.0} units/s, score {BenchmarkRunner.Score(rate):0}");
    }

    [Fact]
    public void SmokeMemory() {
      if (!Enabled)
        return;
      var run = new StressRun(new StressOptions { Kind = StressKind.Memory }, CpuTopology.Current);
      run.ExpectEngines(1);
      using var engine = new MemoryStressEngine(run) { TargetBytesOverride = 512L << 20 };
      var t = new Thread(engine.Run);
      t.Start();
      while (!run.LoadStarted && run.RequestedOutcome == null)
        Thread.Sleep(10);
      Thread.Sleep(8000);
      double gb = run.Work.Cpu;
      double seconds = run.Elapsed.TotalSeconds;
      run.RequestStop(StressOutcome.Cancelled, null);
      t.Join();
      output.WriteLine($"Memory ({engine.Detail}): {gb / seconds:0.0} GB/s verified, errors {run.Errors}");
      Assert.Equal(0, run.Errors);
    }

    [Fact]
    public void SmokeMemoryBenchmark() {
      if (!Enabled)
        return;
      var runner = new BenchmarkRunner { MemoryPhase = TimeSpan.FromSeconds(2), LatencyPhase = TimeSpan.FromSeconds(2), MemoryBytes = 512L << 20 };
      (double read, double write, double copy) = runner.MemoryBandwidth(CancellationToken.None);
      double latency = runner.MemoryLatency(CancellationToken.None);
      output.WriteLine($"Memory benchmark: read {read:0.0} GB/s, write {write:0.0} GB/s, copy {copy:0.0} GB/s, latency {latency:0.0} ns");
    }

    [Fact]
    public void SmokeGpu() {
      if (!Enabled)
        return;
      var adapters = D3D11Compute.EnumerateAdapters();
      adapters.RemoveAll(a => a.IsSoftware);
      if (adapters.Count == 0)
        return;
      using var engine = new GpuStressEngine(new GpuStressEngine.Settings { VideoMemoryMaxBytes = 512L << 20 });
      engine.Open(adapters[0].DxgiIndex);
      double? gflops = engine.MeasureGflops(TimeSpan.FromSeconds(5), CancellationToken.None);
      long vram = engine.AllocateVideoMemory();
      var errors = new System.Collections.Generic.List<string>();
      var watch = Stopwatch.StartNew();
      int wrong = engine.VideoMemoryPass(0, errors.Add);
      output.WriteLine($"GPU {engine.AdapterName}: {gflops:0} GFLOPS FP32 verified, {engine.Iterations} iterations per thread, " +
        $"dispatch {engine.LastDispatchMilliseconds:0.0} ms, rounding {engine.Arithmetic}; video memory {vram >> 20} MB checked in " +
        $"{watch.Elapsed.TotalMilliseconds:0} ms, {wrong} wrong");
      Assert.NotNull(gflops);
      Assert.Equal(0, wrong);
    }

    [Fact]
    public async System.Threading.Tasks.Task SmokeDrive() {
      if (!Enabled)
        return;
      string folder = Path.Combine(Path.GetTempPath(), DriveBenchmark.FolderName);
      var bench = new DriveBenchmark { TestLength = TimeSpan.FromSeconds(2) };
      string volume = Path.GetPathRoot(Path.GetTempPath())!;
      DriveBenchmarkResult r = await bench.RunAsync(volume, folder, 128L << 20, null, CancellationToken.None, DriveBenchmark.DriveModel(volume));
      output.WriteLine($"Drive {r.DriveName}: seq read {r.SequentialReadMBps:0} MB/s, seq write {r.SequentialWriteMBps:0} MB/s, " +
        $"4K Q32 read {r.Random4kQ32ReadMBps:0} MB/s ({r.Random4kQ32ReadIops:0} IOPS), 4K Q32 write {r.Random4kQ32WriteMBps:0} MB/s, " +
        $"4K Q1 read {r.Random4kQ1ReadMBps:0.0} MB/s ({r.Random4kQ1ReadLatencyMicroseconds:0} µs), 4K Q1 write {r.Random4kQ1WriteMBps:0.0} MB/s; problem: {r.Problem ?? "none"}");
      Assert.Null(r.Problem);
      Assert.Empty(Directory.GetFiles(folder));
    }
  }
}
