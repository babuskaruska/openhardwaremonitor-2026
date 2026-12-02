/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Stress;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>Tests that load the processor run on their own, so timing and allocation tests elsewhere are not disturbed.</summary>
  [CollectionDefinition(Name, DisableParallelization = true)]
  public sealed class StressLoadCollection {
    public const string Name = "Stress load";
  }

  public class StressKernelTests {

    private static IEnumerable<CpuVectorPath> SupportedPaths() {
      yield return CpuVectorPath.Scalar;
      yield return CpuVectorPath.Vector128;
      if (Avx2.IsSupported && Fma.IsSupported)
        yield return CpuVectorPath.Vector256;
      if (Avx512F.IsSupported)
        yield return CpuVectorPath.Vector512;
    }

    [Fact]
    public void ExtremeUnitIsDeterministicAndCatchesABitFlip() {
      foreach (CpuVectorPath path in SupportedPaths()) {
        ulong a = CpuKernels.RunExtreme(path, 42, 4000);
        ulong b = CpuKernels.RunExtreme(path, 42, 4000);
        Assert.Equal(a, b);
        Assert.NotEqual(a, CpuKernels.RunExtreme(path, 43, 4000));
        // The lowest mantissa bit (one unit in the last place) and a high one, early and late.
        foreach (int bit in new[] { 0, 1, 30, 51, 62 })
          foreach (int at in new[] { 1, 2000, 3999 })
            Assert.NotEqual(a, CpuKernels.RunExtreme(path, 42, 4000, at, bit));
      }
    }

    [Fact]
    public void ExtremeValuesStayInRangeOverLongRuns() {
      // A bounded chain: a long unit still differs from a short one and does not overflow to a constant.
      ulong longer = CpuKernels.RunExtreme(CpuVectorPath.Vector128, 7, 200_000);
      ulong shorter = CpuKernels.RunExtreme(CpuVectorPath.Vector128, 7, 100_000);
      Assert.NotEqual(longer, shorter);
    }

    [Fact]
    public void SmallUnitCatchesABitFlip() {
      double[] table = CpuKernels.NewSmallTable();
      ulong a = CpuKernels.RunSmall(5, 3000, table);
      Assert.Equal(a, CpuKernels.RunSmall(5, 3000, table));
      foreach (int bit in new[] { 0, 20, 52 })
        Assert.NotEqual(a, CpuKernels.RunSmall(5, 3000, table, 1500, bit));
    }

    [Fact]
    public void MediumUnitCatchesABitFlipInItsWorkingSet() {
      ulong[] buffer = new ulong[1 << 12];
      ulong a = CpuKernels.RunMixed(9, buffer, 5000);
      Assert.Equal(a, CpuKernels.RunMixed(9, buffer, 5000));
      foreach (int bit in new[] { 0, 33, 63 })
        Assert.NotEqual(a, CpuKernels.RunMixed(9, buffer, 5000, 2500, bit));
      Assert.Throws<ArgumentException>(() => CpuKernels.RunMixed(9, new ulong[1000], 10));
    }

    [Fact]
    public void WorkloadsDescribeThemselves() {
      Assert.Equal("MB/s", CpuWorkload.For(StressIntensity.Medium).Unit);
      Assert.Equal("GFLOPS", CpuWorkload.For(StressIntensity.Extreme).Unit);
      Assert.Equal(CpuKernels.WidestPath, CpuWorkload.For(StressIntensity.Extreme).Path);
      Assert.True(CpuWorkload.For(StressIntensity.Small).WorkPerUnit > 0);
      Assert.False(string.IsNullOrEmpty(CpuKernels.Describe(CpuKernels.WidestPath)));
    }

    [Fact]
    public void BenchmarkUnitIsDeterministic() {
      ulong[] buffer = new ulong[CpuKernels.BenchmarkWords];
      Assert.Equal(CpuKernels.RunBenchmarkUnit(1, buffer), CpuKernels.RunBenchmarkUnit(1, buffer));
    }
  }

  [Collection(StressLoadCollection.Name)]
  public class StressTopologyTests {

    /// <summary>A RelationProcessorCore record: efficiency class and the group-0 mask of its threads.</summary>
    private static byte[] Record(byte efficiencyClass, ulong mask, bool smt) {
      byte[] r = new byte[48];
      BitConverter.GetBytes(0).CopyTo(r, 0);          // RelationProcessorCore
      BitConverter.GetBytes(48).CopyTo(r, 4);         // size
      r[8] = (byte)(smt ? 1 : 0);
      r[9] = efficiencyClass;
      BitConverter.GetBytes((ushort)1).CopyTo(r, 30); // group count
      BitConverter.GetBytes(mask).CopyTo(r, 32);
      return r;
    }

    [Fact]
    public void ParsesAHybridProcessor() {
      // Two P-cores with SMT (threads 0-3), then three E-cores (4, 5, 6).
      var parts = new List<byte>();
      parts.AddRange(Record(1, 0b11, true));
      parts.AddRange(Record(1, 0b1100, true));
      parts.AddRange(Record(0, 1UL << 4, false));
      parts.AddRange(Record(0, 1UL << 5, false));
      parts.AddRange(Record(0, 1UL << 6, false));
      byte[] buffer = parts.ToArray();
      CpuTopology? t = CpuTopology.Parse(buffer, buffer.Length);
      Assert.NotNull(t);
      Assert.Equal(5, t!.Cores.Count);
      Assert.Equal(7, t.Logical.Count);
      Assert.True(t.IsHybrid);
      Assert.Equal(new[] { "P-Core #1", "P-Core #2", "E-Core #1", "E-Core #2", "E-Core #3" }, t.Cores.Select(c => c.Label));
      Assert.Equal(1, t.Logical[3].Core);
      Assert.Equal(1, t.Logical[3].Sibling);
      Assert.Equal("E", t.Cores[2].TypeLetter);
      Assert.Equal("E-Core #2 (logical processor 5)", t.Describe(5));
    }

    [Fact]
    public void ParsesAProcessorWithOneKindOfCore() {
      var parts = new List<byte>();
      parts.AddRange(Record(0, 0b11, true));
      parts.AddRange(Record(0, 0b1100, true));
      byte[] buffer = parts.ToArray();
      CpuTopology t = CpuTopology.Parse(buffer, buffer.Length)!;
      Assert.False(t.IsHybrid);
      Assert.Equal("CPU Core #2", t.Cores[1].Label);
      Assert.Equal("", t.Cores[1].TypeLetter);
    }

    [Fact]
    public void ThisPcHasATopology() {
      CpuTopology t = CpuTopology.Current;
      Assert.True(t.Cores.Count >= 1);
      Assert.Equal(Enumerable.Range(0, t.Logical.Count), t.Logical.Select(p => p.Index));
    }

    [Fact]
    public void ChoosesOneThreadPerCoreFirst() {
      var parts = new List<byte>();
      parts.AddRange(Record(0, 0b11, true));
      parts.AddRange(Record(0, 0b1100, true));
      byte[] buffer = parts.ToArray();
      CpuTopology t = CpuTopology.Parse(buffer, buffer.Length)!;
      List<LogicalProcessor> two = CpuStressEngine.ChooseProcessors(t, 2);
      Assert.Equal(new[] { 0, 2 }, two.Select(p => p.Index));
      Assert.Equal(4, CpuStressEngine.ChooseProcessors(t, null).Count);
      Assert.Single(CpuStressEngine.ChooseProcessors(t, 0));
    }

    [Fact]
    public void CoreCyclingVisitsCoresInOrderWithTheRightTime() {
      CpuTopology t = CpuTopology.Fallback(4);
      Assert.Equal(new[] { 0, 1, 2, 3 }, CpuStressEngine.CycleOrder(t).Select(c => c.Index));
      Assert.Equal(150, CpuStressEngine.SecondsPerCore(new StressOptions { Duration = TimeSpan.FromMinutes(10) }, 4));
      Assert.Equal(10, CpuStressEngine.SecondsPerCore(new StressOptions { Duration = TimeSpan.FromSeconds(20) }, 4));
      Assert.Equal(7, CpuStressEngine.SecondsPerCore(new StressOptions { CoreCycleSeconds = 7 }, 4));
    }

    [Fact]
    public void RefereeDecidesWhoWasWrong() {
      var run = new StressRun(new StressOptions(), CpuTopology.Fallback(2));
      var engine = new CpuStressEngine(run, StressIntensity.Small, 1);
      Assert.Equal(MismatchVerdict.WorkerWrong, engine.Decide(10, 11, 10, 0));
      Assert.Equal(MismatchVerdict.NoAgreement, engine.Decide(10, 11, 12, 0));
      Assert.Equal(MismatchVerdict.ReferenceWrong, engine.Decide(10, 11, 11, 0));
      Assert.Equal(11UL, engine.Reference(0));
    }

    [Fact]
    public void CoreCyclingFindsTheCoreThatGivesAWrongResult() {
      CpuTopology t = CpuTopology.Fallback(Math.Min(2, Environment.ProcessorCount));
      if (t.Cores.Count < 2)
        return;
      var options = new StressOptions {
        Kind = StressKind.CpuCoreCycle, Intensity = StressIntensity.Small, CoreCycleSeconds = 1, StopOnError = false
      };
      var run = new StressRun(options, t);
      run.ExpectEngines(1);
      var engine = new CpuStressEngine(run, StressIntensity.Small, 77);
      var visited = new List<int?>();
      var thread = new Thread(() => engine.RunCycle());
      thread.Start();
      var deadline = DateTime.UtcNow.AddSeconds(30);
      while (!run.LoadStarted && DateTime.UtcNow < deadline)
        Thread.Sleep(10);
      engine.InjectFaultOnLogical = 1;
      while (DateTime.UtcNow < deadline) {
        int? c = run.CurrentCore;
        if (visited.Count == 0 || visited[^1] != c)
          visited.Add(c);
        if (run.Core(0).State == StressCoreState.Passed && run.Core(1).State == StressCoreState.Failed)
          break;
        Thread.Sleep(10);
      }
      run.RequestStop(StressOutcome.Cancelled, null);
      thread.Join();
      Assert.Equal(StressCoreState.Passed, run.Core(0).State);
      Assert.Equal(StressCoreState.Failed, run.Core(1).State);
      Assert.Contains(0, visited.Where(v => v.HasValue).Cast<int>());
      Assert.True(run.Errors >= 1);
      StressEvent error = run.Events.First(e => e.Kind == "error");
      Assert.Equal(1, error.Core);
      Assert.Equal(1, error.LogicalProcessor);
      Assert.Contains("CPU Core #2", error.Message);
      IReadOnlyList<StressCoreResult> results = run.CoreResults();
      Assert.Equal(StressCoreState.Failed, results[1].State);
    }
  }

  public class StressMemoryTests {

    [Theory]
    [InlineData((int)MemoryPattern.WalkingOnes)]
    [InlineData((int)MemoryPattern.WalkingZeros)]
    [InlineData((int)MemoryPattern.Random)]
    [InlineData((int)MemoryPattern.AddressInAddress)]
    public void PatternsVerifyAndReportAFlippedBit(int which) {
      var pattern = (MemoryPattern)which;
      ulong[] memory = new ulong[1000];
      const ulong Address = 0x10000;
      MemoryPatterns.Fill(memory, pattern, 1234, 500, Address);
      var errors = new List<MemoryError>();
      Assert.Equal(0, MemoryPatterns.Verify(memory, pattern, 1234, 500, Address, 4000, errors, 8));
      memory[123] ^= 1UL << 17;
      Assert.Equal(1, MemoryPatterns.Verify(memory, pattern, 1234, 500, Address, 4000, errors, 8));
      MemoryError e = Assert.Single(errors);
      Assert.Equal(4000 + 123 * 8, e.ByteOffset);
      Assert.Equal(1UL << 17, e.BadBits);
      Assert.Contains("bit 17 wrong", e.Describe(pattern));
    }

    [Fact]
    public void WalkingOnesHasOneBitPerWord() {
      ulong[] memory = new ulong[130];
      MemoryPatterns.Fill(memory, MemoryPattern.WalkingOnes, 0, 0, 0);
      Assert.All(memory, w => Assert.Equal(1, System.Numerics.BitOperations.PopCount(w)));
      Assert.Equal(1UL, memory[0]);
      Assert.Equal(2UL, memory[1]);
      Assert.Equal(1UL, memory[64]);
    }

    [Fact]
    public void MovingInversionsCatchesAFlipBetweenSweeps() {
      ulong[] memory = new ulong[256];
      var errors = new List<MemoryError>();
      Assert.Equal(0, MemoryPatterns.MovingInversions(memory, 0xA5A5_0000_FFFF_1234, 0, errors, 4));
      int bad = MemoryPatterns.MovingInversions(memory, 0xA5A5_0000_FFFF_1234, 0, errors, 4, span => span[200] ^= 1UL << 3);
      Assert.Equal(1, bad);
      Assert.Equal(200 * 8, errors[0].ByteOffset);
      Assert.Equal(1UL << 3, errors[0].BadBits);
    }

    [Fact]
    public void TargetIsAShareOfTheFreeMemory() {
      Assert.Equal(6L << 30, MemoryStressEngine.TargetBytes(8L << 30, 0.75));
      Assert.Equal((long)((8L << 30) * 0.9) & ~((1L << 20) - 1), MemoryStressEngine.TargetBytes(8L << 30, 5));
      Assert.Equal(MemoryStressEngine.TargetBytes(8L << 30, 0.1), MemoryStressEngine.TargetBytes(8L << 30, 0));
    }

    [Fact]
    public void AllocatesInBlocksAndFreesEverything() {
      var run = new StressRun(new StressOptions(), CpuTopology.Fallback(1));
      using var engine = new MemoryStressEngine(run, 1);
      Assert.Equal(8L << 20, engine.Allocate(8L << 20));
      Assert.Equal(1, engine.Blocks);
      engine.Dispose();
      Assert.Equal(0, engine.AllocatedBytes);
      Assert.Equal(0, engine.Blocks);
    }

    [Fact]
    public void PhysicalMemoryCanBeRead() {
      (long total, long available) = PhysicalMemory.Read();
      Assert.True(total > 0 && available > 0 && available <= total);
    }
  }

  public class StressGpuTests {

    [Fact]
    public void IntegratedGraphicsChecksAtMostAQuarterOfItsBudgetAnd2GiB() {
      var s = new GpuStressEngine.Settings();
      const long GiB = 1L << 30;
      // A discrete card: 80 % of what is free after the reserve.
      Assert.Equal((long)((8 * GiB - GiB - (512L << 20)) * 0.8), GpuStressEngine.VideoMemoryTarget(s, (8 * GiB, GiB), false));
      // Integrated graphics with a 16 GiB budget (the computer's RAM): 2 GiB at most.
      Assert.Equal(2 * GiB, GpuStressEngine.VideoMemoryTarget(s, (16 * GiB, GiB), true));
      // A small budget: a quarter of it.
      Assert.Equal(GiB, GpuStressEngine.VideoMemoryTarget(s, (4 * GiB, 0), true));
      // Nothing free: nothing.
      Assert.Equal(0, GpuStressEngine.VideoMemoryTarget(s, (GiB, GiB), true));
    }

    [Fact]
    public void TheBenchmarkMeasuresTheCardWithTheMostVideoMemory() {
      var list = new List<GpuAdapterInfo> {
        new GpuAdapterInfo { DxgiIndex = 0, Name = "Integrated", DedicatedVideoMemory = 128L << 20 },
        new GpuAdapterInfo { DxgiIndex = 1, Name = "Discrete", DedicatedVideoMemory = 8L << 30 },
        new GpuAdapterInfo { DxgiIndex = 2, Name = "WARP", DedicatedVideoMemory = 16L << 30, IsSoftware = true }
      };
      Assert.Equal("Discrete", GpuStressEngine.ChooseBenchmarkAdapter(list)!.Name);
      Assert.Null(GpuStressEngine.ChooseBenchmarkAdapter(new List<GpuAdapterInfo>()));
    }

    [Fact]
    public void ADriverResetIsNoVerdictOnTheCard() {
      string text = GpuStressEngine.DeviceResetMessage("Map (device removed: 0x887A0006) failed (0x887A0005).");
      Assert.StartsWith("The graphics driver was reset during the test (by this test or another program; Map", text);
      Assert.Contains("not proof that the graphics card is unstable", text);
      Assert.Contains("run the test again", text);
    }

    [Fact]
    public void ComparerFindsTheOneWrongCopy() {
      const int Seeds = 8;
      uint[] results = new uint[Seeds * 5];
      for (int t = 0; t < results.Length; t++)
        results[t] = (uint)(t % Seeds) * 1000 + 7;
      uint[] majority = new uint[Seeds];
      var mismatches = new List<GpuResultComparer.Mismatch>();
      Assert.Equal(0, GpuResultComparer.Compare(results, Seeds, majority, mismatches, 4));
      results[19] ^= 1u << 9;
      Assert.Equal(1, GpuResultComparer.Compare(results, Seeds, majority, mismatches, 4));
      GpuResultComparer.Mismatch m = Assert.Single(mismatches);
      Assert.Equal(19, m.Thread);
      Assert.Equal(3007u, m.Expected);
      Assert.Equal(3007u ^ (1u << 9), m.Actual);
    }

    [Fact]
    public void ComparerCountsEveryCopyWhenThereIsNoMajority() {
      uint[] results = { 1, 2, 3, 4 };
      var mismatches = new List<GpuResultComparer.Mismatch>();
      Assert.Equal(4, GpuResultComparer.Compare(results, 1, new uint[1], mismatches, 10));
    }

    [Fact]
    public void ProcessorReproducesTheShaderArithmetic() {
      float[] seeds = new float[4 * GpuResultComparer.FloatsPerSeed];
      GpuResultComparer.MakeSeeds(seeds, 4, 99);
      uint fused = GpuResultComparer.Reproduce(seeds, 2, 64, true);
      uint separate = GpuResultComparer.Reproduce(seeds, 2, 64, false);
      Assert.Equal(GpuArithmetic.Fused, GpuResultComparer.Detect(seeds, 2, 64, fused));
      if (fused != separate)
        Assert.Equal(GpuArithmetic.Separate, GpuResultComparer.Detect(seeds, 2, 64, separate));
      Assert.Equal(GpuArithmetic.NotReproducible, GpuResultComparer.Detect(seeds, 2, 64, fused ^ separate ^ 1));
      for (int i = 0; i < 4; i++) {
        float m = seeds[i * 12], mi = seeds[i * 12 + 1];
        Assert.InRange(m, 1f, 1.5f);
        Assert.InRange(m * mi, 0.999f, 1.001f);
      }
    }

    [Fact]
    public void VideoMemoryErrorBufferIsParsed() {
      uint[] buffer = new uint[GpuStressEngine.ErrorWords];
      buffer[0] = 2;
      buffer[1] = 100; buffer[2] = 0xAAAA0000; buffer[3] = 0xAAAA0001;
      buffer[4] = 7; buffer[5] = 1; buffer[6] = 3;
      var errors = new List<MemoryError>();
      Assert.Equal(2, GpuResultComparer.ParseMemoryErrors(buffer, 1L << 27, errors, 8));
      Assert.Equal((1L << 27) + 400, errors[0].ByteOffset);
      Assert.Equal(1UL, errors[0].BadBits);
      Assert.Contains("1 bit wrong", GpuResultComparer.DescribeMemoryError(errors[0]));
    }

    /// <summary>Runs the real Direct3D 11 path on WARP (software); skipped when Direct3D 11 is not there.</summary>
    [Fact]
    public void Direct3D11ComputeRunsAndCatchesWrongResults() {
      var settings = new GpuStressEngine.Settings {
        Groups = 4, SeedCount = 64, StartIterations = 16, MaxIterations = 64, TargetMilliseconds = 1000,
        VideoMemoryMaxBytes = 4L << 20, MemoryGroups = 16
      };
      using var engine = new GpuStressEngine(settings, 5);
      try {
        engine.Open(null);
      } catch (Exception ex) when (ex is D3D11Exception || ex is DllNotFoundException || ex is EntryPointNotFoundException) {
        return;
      }
      var errors = new List<string>();
      double flops = 0;
      for (int i = 0; i < 3; i++)
        flops += engine.DispatchOnce(errors.Add);
      Assert.Empty(errors);
      Assert.True(flops > 0);
      Assert.NotEqual(GpuArithmetic.Unknown, engine.Arithmetic);
      engine.InjectResultFlipAt = 77;
      engine.DispatchOnce(errors.Add);
      Assert.Single(errors);
      Assert.Contains("thread 77", errors[0]);

      Assert.True(engine.AllocateVideoMemory() > 0);
      errors.Clear();
      Assert.Equal(0, engine.VideoMemoryPass(0, errors.Add));
      Assert.Empty(errors);
      engine.AfterVideoFill = (device, buffer) => device.Upload<uint>(buffer, new uint[(4 << 20) / 4]);
      Assert.True(engine.VideoMemoryPass(1, errors.Add) > 0);
      Assert.Contains("Video memory error", errors[0]);
    }

    [Fact]
    public void AdapterListDoesNotThrow() {
      List<GpuAdapterInfo> list = D3D11Compute.EnumerateAdapters();
      Assert.All(list, a => Assert.False(string.IsNullOrEmpty(a.Name)));
    }
  }

  public class StressSafetyTests {

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void DefaultLimits() {
      // Modern processors run at TjMax by design: the default stops above it.
      Assert.Equal(101, StressSafety.CpuLimitFor(null, 100));
      Assert.Equal(95, StressSafety.CpuLimitFor(null, null));
      Assert.Equal(85, StressSafety.CpuLimitFor(85, 100));   // the user's limit wins
      Assert.Equal(96, StressSafety.CpuLimitFor(null, 95));
      Assert.Equal((90.0, 105.0), StressSafety.GpuLimitsFor(null, null));
      Assert.Equal((80.0, 95.0), StressSafety.GpuLimitsFor(80, null));
      Assert.Equal((80.0, 100.0), StressSafety.GpuLimitsFor(80, 100));
    }

    [Fact]
    public void TemperatureMustHoldBeforeItStops() {
      var safety = new StressSafety(95, 90, 105, true, false);
      Assert.Null(safety.Check(new SafetySample { CpuTemperature = 96 }, S(10)));
      Assert.Null(safety.Check(new SafetySample { CpuTemperature = 90 }, S(11)));   // a spike, then back down
      Assert.Null(safety.Check(new SafetySample { CpuTemperature = 96 }, S(12)));
      Assert.Null(safety.Check(new SafetySample { CpuTemperature = 97 }, S(13)));
      Assert.Null(safety.Check(new SafetySample { CpuTemperature = 97 }, S(16)));   // the processor needs 5 s
      string? stop = safety.Check(new SafetySample { CpuTemperature = 97 }, S(17));
      Assert.Equal("Stopped: the processor reached 97 °C (limit 95 °C).", stop);
    }

    [Fact]
    public void GraphicsCardHotSpotStops() {
      var safety = new StressSafety(95, 90, 105, false, true);
      Assert.Null(safety.Check(new SafetySample { GpuTemperature = 80, GpuHotSpot = 106 }, S(1)));
      Assert.Contains("hot spot", safety.Check(new SafetySample { GpuTemperature = 80, GpuHotSpot = 106 }, S(3)));
    }

    [Fact]
    public void AFanThatStopsUnderLoadStops() {
      var safety = new StressSafety(95, 90, 105, true, true);
      FanReading Gpu(float rpm) => new FanReading("gpu/fan/0", "GPU", rpm, true);
      FanReading Cpu(float rpm) => new FanReading("lpc/fan/0", "CPU Fan", rpm, false);
      // A graphics card fan at 0 RPM at idle is normal (zero-RPM mode): no stop.
      for (int t = 0; t < 20; t++)
        Assert.Null(safety.Check(new SafetySample { Fans = new[] { Gpu(0), Cpu(900) } }, S(t)));
      // It spins up under load, then stops for 3 s.
      Assert.Null(safety.Check(new SafetySample { Fans = new[] { Gpu(1200), Cpu(900) } }, S(20)));
      Assert.Null(safety.Check(new SafetySample { Fans = new[] { Gpu(0), Cpu(900) } }, S(21)));
      Assert.Null(safety.Check(new SafetySample { Fans = new[] { Gpu(0), Cpu(900) } }, S(23)));
      Assert.Equal("Stopped: the fan \"GPU\" stopped while it was cooling under load.",
        safety.Check(new SafetySample { Fans = new[] { Gpu(0), Cpu(900) } }, S(24)));
    }

    [Fact]
    public void GraphicsFansAreIgnoredWhenTheCardIsNotUnderTest() {
      var safety = new StressSafety(95, 90, 105, true, false);
      var spinning = new SafetySample { Fans = new[] { new FanReading("g", "GPU", 1500, true) } };
      var stopped = new SafetySample { Fans = new[] { new FanReading("g", "GPU", 0, true) } };
      Assert.Null(safety.Check(spinning, S(0)));
      for (int t = 1; t < 10; t++)
        Assert.Null(safety.Check(stopped, S(t)));
    }

    [Fact]
    public void LosingTheTemperatureReadingStops() {
      var safety = new StressSafety(95, 90, 105, true, false);
      Assert.Null(safety.Check(new SafetySample(), S(0)));                  // never read: no stop
      Assert.Null(safety.Check(new SafetySample { CpuTemperature = 60 }, S(1)));
      Assert.Null(safety.Check(new SafetySample(), S(2)));
      Assert.Null(safety.Check(new SafetySample { CpuTemperature = 61 }, S(3)));
      Assert.Null(safety.Check(new SafetySample(), S(4)));
      Assert.Null(safety.Check(new SafetySample(), S(8)));
      Assert.Contains("could no longer be read", safety.Check(new SafetySample(), S(9)));
    }

    [Fact]
    public void SensorsAreFoundAndRead() {
      var computer = new SimComputer();
      var cpu = new SimHardware("Example CPU", HardwareType.CPU, "intelcpu", "0");
      cpu.Add("CPU Core #1", SensorType.Temperature).Value = 50;
      cpu.Add("CPU Package", SensorType.Temperature).Value = 71;
      cpu.Add("CPU Package", SensorType.Power).Value = 150;
      cpu.Add("CPU Power Limit PL1", SensorType.Power).Value = 125;
      cpu.Add("Bus Speed", SensorType.Clock).Value = 100;
      cpu.Add("P-Core #1", SensorType.Clock).Value = 5000;
      cpu.Add("E-Core #1", SensorType.Clock).Value = 4000;
      cpu.Add("Power Limit (PL1/PL2)", SensorType.Limit).Value = 1;
      var gpu = new SimHardware("Example GeForce", HardwareType.GpuNvidia, "gpu-nvidia", "0");
      gpu.Add("GPU Core", SensorType.Temperature).Value = 66;
      gpu.Add("GPU Hot Spot", SensorType.Temperature).Value = 80;
      gpu.Add("GPU Power", SensorType.Power).Value = 210;
      gpu.Add("GPU Core", SensorType.Clock).Value = 1900;
      gpu.Add("GPU", SensorType.Fan).Value = 1500;
      var board = new SimHardware("Board", HardwareType.Mainboard, "lpc", "0");
      board.Add("CPU Fan", SensorType.Fan).Value = 900;
      board.Add("System Fan #2", SensorType.Fan).Value = 2000;
      computer.Add(cpu);
      computer.Add(gpu);
      computer.Add(board);
      var sensors = new StressSensors(computer, "GeForce");
      StressReading r = sensors.Read();
      Assert.Equal(71, r.CpuTemperature);
      Assert.Equal(150, r.CpuPower);
      Assert.Equal(4500, r.CpuClock);
      Assert.Equal(66, r.GpuTemperature);
      Assert.Equal(80, r.GpuHotSpot);
      Assert.Equal(210, r.GpuPower);
      Assert.Equal(1900, r.GpuClock);
      Assert.Equal(2000, r.FanMax);
      Assert.Equal(new[] { "GPU", "CPU Fan" }, r.SafetyFans.Select(f => f.Name));
      Assert.Single(r.Limits);

      var throttle = new ThrottleTracker(99);
      Assert.Single(throttle.Add(r, 1));
      Assert.Empty(throttle.Add(r, 1));
      var total = Assert.Single(throttle.Totals());
      Assert.Equal(2, total.Seconds);
      Assert.Equal("The processor was held back by its power limit (Power Limit (PL1/PL2)) for 2 min 5 s (1 % of the run).",
        ThrottleTracker.Describe(total.Device, total.Name, 125, 10000));
    }

    [Fact]
    public void TimeAtTheThermalLimitIsCountedOnceAndToldPlainly() {
      var tracker = new ThrottleTracker(99);
      StressReading Reading(float temperature, params string[] flags) {
        var r = new StressReading { CpuTemperature = temperature };
        foreach (string f in flags)
          r.Limits.Add((ThrottleDevice.Cpu, f));
        return r;
      }
      tracker.Add(Reading(80), 1);
      tracker.Add(Reading(99), 1);                                    // at TjMax − 1
      tracker.Add(Reading(100), 1);
      tracker.Add(Reading(90, "Thermal Throttling", "Thermal Limit"), 1);   // two thermal flags count once
      tracker.Add(Reading(90, "Power Limit PL1"), 1);                  // power, not heat
      Assert.Equal(3, tracker.CpuThermalSeconds);

      Assert.Null(ThrottleTracker.ThermalSentence(0, 600, 100));
      Assert.Equal("The processor ran at its thermal limit (100 °C) for 38 % of the test and slowed itself to stay there; the cooling is at its limit.",
        ThrottleTracker.ThermalSentence(0.38 * 1800, 1800, 100));
      Assert.Equal("The processor reached its thermal limit (100 °C) for 20 s and slowed itself briefly to stay there.",
        ThrottleTracker.ThermalSentence(20, 1800, 100));
      Assert.Equal("20 s (1 % of the test)", ThrottleTracker.ThermalShare(20, 1800));
    }

    [Fact]
    public void TheSummaryNeverClaimsALimitThatWasNotWatched() {
      Assert.EndsWith("and no safety limit reached.", StressService.CertificateSummary(TimeSpan.FromMinutes(30), true, true, null));
      string baseTier = StressService.CertificateSummary(TimeSpan.FromMinutes(30), false, true, null);
      Assert.DoesNotContain("no safety limit reached", baseTier);
      Assert.Contains("Processor temperature not measured (no full sensor access); no temperature safety limit for the processor", baseTier);
    }

    [Fact]
    public void DurationsReadPlainly() {
      Assert.Equal("45 s", StressText.Duration(45));
      Assert.Equal("2 min 5 s", StressText.Duration(125));
      Assert.Equal("30 min", StressText.Duration(1800));
      Assert.Equal("1 h 0 min", StressText.Duration(3600));
    }
  }

  public class StressWheaTests {

    private const string Xml =
      "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System>" +
      "<Provider Name='Microsoft-Windows-WHEA-Logger' Guid='{c26c4f3c-3f66-4e99-8f8a-39405cfed220}'/>" +
      "<EventID>19</EventID><Version>0</Version><Level>3</Level><Task>0</Task>" +
      "<TimeCreated SystemTime='2026-11-29T18:00:05.1234567Z'/><EventRecordID>81234</EventRecordID>" +
      "<Channel>System</Channel></System><EventData><Data Name='ErrorSource'>1</Data>" +
      "<Data Name='ApicId'>8</Data><Data Name='MCABank'>1</Data></EventData></Event>";

    [Fact]
    public void QueryNamesTheProviderAndTime() {
      string q = WheaWatcher.BuildQuery(new DateTime(2026, 11, 29, 18, 0, 0, DateTimeKind.Utc));
      Assert.Equal("*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and TimeCreated[@SystemTime>='2026-11-29T18:00:00.000Z']]]", q);
    }

    [Fact]
    public void ParsesAnEventRecord() {
      WheaRecord r = WheaWatcher.ParseXml(Xml, null)!;
      Assert.Equal(19, r.EventId);
      Assert.Equal(3, r.Level);
      Assert.Equal(81234, r.RecordId);
      Assert.Equal(8u, r.ApicId);
      Assert.Equal(new DateTime(2026, 11, 29, 18, 0, 5, DateTimeKind.Utc), r.TimeUtc.AddTicks(-(r.TimeUtc.Ticks % TimeSpan.TicksPerSecond)));
      Assert.Null(WheaWatcher.ParseXml("<Event/>", null));
    }

    [Fact]
    public void DescribesTheCoreByApicId() {
      CpuTopology t = CpuTopology.Fallback(4);
      t.Logical[2].ApicId = 8;
      WheaRecord r = WheaWatcher.ParseXml(Xml,
        "A corrected hardware error has occurred.\r\n\r\nReported by component: Processor Core\r\nError Source: Corrected Machine Check\r\nError Type: Internal Timer Error\r\nProcessor APIC ID: 8")!;
      (string message, int logical) = WheaWatcher.Describe(r, t);
      Assert.Equal(2, logical);
      Assert.Equal("Windows logged a corrected hardware error (event 19): Processor Core, Internal Timer Error, on CPU Core #3 (logical processor 2).", message);
    }

    [Fact]
    public void PollKeepsNewErrorsOnly() {
      DateTime since = new DateTime(2026, 11, 29, 18, 0, 0, DateTimeKind.Utc);
      var records = new List<WheaRecord> {
        new WheaRecord { RecordId = 1, EventId = 19, Level = 3, TimeUtc = since.AddSeconds(5) },
        new WheaRecord { RecordId = 2, EventId = 46, Level = 4, TimeUtc = since.AddSeconds(6) },   // information
        new WheaRecord { RecordId = 3, EventId = 19, Level = 3, TimeUtc = since.AddSeconds(-60) }  // before the run
      };
      string? query = null;
      var watcher = new WheaWatcher(since, q => { query = q; return records; });
      Assert.Equal(1, Assert.Single(watcher.Poll()).RecordId);
      Assert.Empty(watcher.Poll());
      Assert.Contains("WHEA-Logger", query);
      records.Add(new WheaRecord { RecordId = 4, EventId = 18, Level = 2, TimeUtc = since.AddSeconds(9) });
      Assert.Equal(4, Assert.Single(watcher.Poll()).RecordId);
    }

    [Fact]
    public void ProcessorAndMemoryErrorsFailButCorrectedDeviceErrorsAreANote() {
      WheaRecord Record(int id, int level, string? text) => new WheaRecord { EventId = id, Level = level, Description = text };
      Assert.Equal(WheaClass.Failing, WheaWatcher.Classify(Record(19, 3,
        "A corrected hardware error has occurred.\r\n\r\nReported by component: Processor Core\r\nError Source: Corrected Machine Check")).Class);
      Assert.Equal(WheaClass.Failing, WheaWatcher.Classify(Record(47, 3, "Reported by component: Memory")).Class);
      Assert.Equal(WheaClass.Failing, WheaWatcher.Classify(Record(19, 3, null)).Class);
      // Uncorrected anything fails, even from a device.
      Assert.Equal(WheaClass.Failing, WheaWatcher.Classify(Record(17, 2, "Component: PCI Express Root Port")).Class);
      (WheaClass kind, string component) = WheaWatcher.Classify(Record(17, 3,
        "A corrected hardware error has occurred.\r\n\r\nComponent: PCI Express Root Port\r\nError Source: Advanced Error Reporting (PCI Express)\r\n\r\nPrimary Bus:Device:Function: 0x0:0x1C:0x0\r\nVendor ID:Device ID: 0x8086:0x7ABA\r\n"));
      Assert.Equal(WheaClass.DeviceCorrected, kind);
      Assert.Equal("PCI Express Root Port (0x8086:0x7ABA)", component);
      Assert.Equal(("PCI Express device"), WheaWatcher.Classify(Record(17, 3, null)).Component);

      string note = WheaWatcher.DeviceNote("PCI Express Root Port", 12, 10);
      Assert.StartsWith("PCI Express Root Port reported 12 corrected errors during the test", note);
      Assert.DoesNotContain("clearly more", note);
      Assert.Contains("clearly more than in the same time before the test (2)", WheaWatcher.DeviceNote("X", 12, 2));
      Assert.False(WheaWatcher.ClearlyMore(4, 0));
      Assert.True(WheaWatcher.ClearlyMore(5, 0));
    }

    [Fact]
    public void PollReadsAStormPageByPage() {
      DateTime since = new DateTime(2026, 11, 29, 18, 0, 0, DateTimeKind.Utc);
      var records = new List<WheaRecord>();
      for (int i = 0; i < 450; i++)
        records.Add(new WheaRecord { RecordId = i, EventId = 19, Level = 3, TimeUtc = since.AddMilliseconds(10 * i) });
      // Like the real log: at most a page from the queried time on.
      IEnumerable<WheaRecord> Source(string query) {
        string from = query.Substring(query.IndexOf(">='", StringComparison.Ordinal) + 3, 24);
        DateTime t = DateTime.Parse(from, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        return records.Where(r => r.TimeUtc >= t).Take(WheaWatcher.PageSize).ToList();
      }
      var watcher = new WheaWatcher(since, Source);
      Assert.Equal(450, watcher.Poll().Count);
      Assert.Empty(watcher.Poll());
      Assert.Single(new WheaWatcher(since, Source).ReadBetween(since, since.AddMilliseconds(5)));
    }

    [Fact]
    public void ReadingTheRealLogDoesNotThrow() {
      var watcher = new WheaWatcher(DateTime.UtcNow.AddDays(-1));
      watcher.Poll();
    }
  }

  public class StressCertificateTests {

    internal static StressCertificate Sample(bool experimental = false) {
      var values = new List<float>();
      for (int i = 0; i < 1800; i++)
        values.Add(60 + (i % 50) * 0.37f);
      values[5] = float.NaN;
      (List<float> down, int step) = StressCertificates.Downsample(values);
      var c = new StressCertificate {
        Id = "OHM-2026-ABCD-1234",
        IssuedUtc = new DateTime(2026, 11, 29, 18, 30, 0, DateTimeKind.Utc),
        AppVersion = "1.0.0",
        Kind = StressKind.Cpu,
        Intensity = StressIntensity.Extreme,
        Duration = TimeSpan.FromMinutes(30),
        Summary = "No wrong results in 30 min.",
        System = new List<KeyValuePair<string, string>> { new("Processor", "Example CPU <8 cores> & \"more\""), new("Windows", "Windows 11") },
        Results = new List<KeyValuePair<string, string>> { new("Processor temperature max", "88 °C") },
        Notes = new List<string> { "The processor was held back by its power limit for 2 min." },
        SeriesStepSeconds = step,
        Series = new List<StressSeries> { new StressSeries("cpu-temp", "Processor temperature", "°C", down) },
        Experimental = experimental
      };
      return StressService.WithChecksum(c);
    }

    [Fact]
    public void IdsLookRight() {
      string id = StressCertificates.NewId(new DateTime(2026, 5, 1));
      Assert.Matches("^OHM-2026-[A-Z]{4}-[0-9]{4}$", id);
      Assert.True(StressCertificates.IsValidId(id));
      Assert.DoesNotContain("I", id.Substring(9, 4));
    }

    [Fact]
    public void DownsamplesToAtMost360Points() {
      var values = Enumerable.Range(0, 3600).Select(i => (float)i).ToList();
      (List<float> down, int step) = StressCertificates.Downsample(values);
      Assert.Equal(10, step);
      Assert.Equal(360, down.Count);
      Assert.Equal(4.5f, down[0]);
    }

    [Fact]
    public void CanonicalJsonIsStableAndRoundTrips() {
      StressCertificate c = Sample();
      byte[] canonical = StressCertificates.Canonical(c);
      string text = Encoding.UTF8.GetString(canonical);
      Assert.DoesNotContain("checksum", text);
      Assert.DoesNotContain(" ", text.Substring(0, 40));
      Assert.StartsWith("{\"format\":\"ohm-stress-certificate\",\"version\":1,\"id\":\"OHM-2026-ABCD-1234\"", text);
      Assert.Equal(canonical, StressCertificates.Canonical(Sample()));
      StressCertificate parsed = StressCertificates.Parse(StressCertificates.Write(c, true, true));
      Assert.Equal(canonical, StressCertificates.Canonical(parsed));
      Assert.True(StressCertificates.Verify(parsed));
      Assert.Equal(64, c.Checksum.Length);
    }

    [Fact]
    public void SavedCopiesVerifyAndEditedOnesDoNot() {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-stress-tests", Guid.NewGuid().ToString("N"));
      try {
        StressCertificate saved = StressCertificates.Save(Sample(), folder, null);
        Assert.True(StressService.VerifyCertificate(saved.JsonPath!));
        Assert.True(StressService.VerifyCertificate(saved.HtmlPath!));
        Assert.Null(saved.ImagePath);
        Assert.DoesNotContain(folder, File.ReadAllText(saved.JsonPath!));

        string json = File.ReadAllText(saved.JsonPath!);
        string tampered = Path.Combine(folder, "tampered.json");
        File.WriteAllText(tampered, json.Replace("88 \\u00B0C", "78 \\u00B0C"));
        Assert.NotEqual(json, File.ReadAllText(tampered));
        Assert.False(StressService.VerifyCertificate(tampered));

        string html = File.ReadAllText(saved.HtmlPath!);
        string tamperedHtml = Path.Combine(folder, "tampered.html");
        File.WriteAllText(tamperedHtml, html.Replace("<td>88 °C</td>", "<td>68 °C</td>"));
        Assert.NotEqual(html, File.ReadAllText(tamperedHtml));
        Assert.False(StressService.VerifyCertificate(tamperedHtml));

        Assert.False(StressService.VerifyCertificate(Path.Combine(folder, "missing.json")));
        Assert.Single(StressCertificates.Load(folder));
      } finally {
        if (Directory.Exists(folder))
          Directory.Delete(folder, true);
      }
    }

    [Theory]
    [InlineData("[\"Windows\",\"Windows 11\"]", "[\"Windows\"]")]
    [InlineData("\"kind\":\"Cpu\"", "\"kind\":\"Toaster\"")]
    [InlineData("\"durationSeconds\":1800", "\"durationSeconds\":9223372036854775807")]
    public void ADamagedFileIsSkippedAndFailsVerification(string original, string damaged) {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-stress-tests", Guid.NewGuid().ToString("N"));
      try {
        Directory.CreateDirectory(folder);
        StressCertificates.Save(Sample(), folder, null);
        string json = Encoding.UTF8.GetString(StressCertificates.Write(Sample(), true, false));
        Assert.Contains(original, json);
        string path = Path.Combine(folder, "OHM-2026-ZZZZ-0000.json");
        File.WriteAllText(path, json.Replace(original, damaged));
        Assert.Throws<FormatException>(() => StressCertificates.Parse(File.ReadAllBytes(path)));
        Assert.False(StressService.VerifyCertificate(path));
        // One damaged file must not take the whole list down.
        Assert.Single(StressCertificates.Load(folder));
      } finally {
        if (Directory.Exists(folder))
          Directory.Delete(folder, true);
      }
    }

    [Fact]
    public void HtmlIsSelfContainedAndEscaped() {
      string html = StressCertificates.Html(Sample());
      Assert.Contains("<svg", html);
      Assert.Contains("Example CPU &lt;8 cores&gt; &amp; &quot;more&quot;", html);
      Assert.DoesNotContain("<script src", html);
      Assert.DoesNotContain("http://", html.Replace("http://www.w3.org", ""));
      Assert.Contains("not a signature", html);
    }
  }

  [Collection(StressLoadCollection.Name)]
  public class StressStorageTests {

    [Fact]
    public void DriveMathIsRight() {
      Assert.Equal(1000, Hardware.Stress.DriveMath.MBps(5_000_000_000, 5), 6);
      Assert.Equal(200_000, Hardware.Stress.DriveMath.Iops(1_000_000, 5), 6);
      Assert.Equal(50, Hardware.Stress.DriveMath.LatencyMicroseconds(5, 100_000), 6);
      Assert.Equal(256L << 20, Hardware.Stress.DriveMath.ClampFileSize(1));
      Assert.Equal(4L << 30, Hardware.Stress.DriveMath.ClampFileSize(long.MaxValue));
      Assert.Equal((1L << 30) + (1L << 30), Hardware.Stress.DriveMath.RequiredFree(1L << 30));
      ulong state = 3;
      for (int i = 0; i < 1000; i++) {
        long offset = Hardware.Stress.DriveMath.RandomOffset(ref state, 1 << 20, 4096);
        Assert.InRange(offset, 0, (1 << 20) - 4096);
        Assert.Equal(0, offset % 4096);
      }
    }

    [Fact]
    public async Task DriveBenchmarkRunsOnATinyFileAndLeavesNothing() {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-stress-tests", Guid.NewGuid().ToString("N"), DriveBenchmark.FolderName);
      Directory.CreateDirectory(folder);
      string stale = Path.Combine(folder, DriveBenchmark.FilePrefix + "stale.tmp");
      File.WriteAllText(stale, "left by a crash");
      try {
        var bench = new DriveBenchmark { TestLength = TimeSpan.FromMilliseconds(150) };
        var progress = new List<string>();
        DriveBenchmarkResult r = await bench.RunAsync("T:\\", folder, 8L << 20, new SyncProgress(progress.Add), CancellationToken.None, "Test drive");
        Assert.Null(r.Problem);
        Assert.True(r.SequentialReadMBps > 0);
        Assert.True(r.SequentialWriteMBps > 0);
        Assert.True(r.Random4kQ32ReadIops > 0);
        Assert.True(r.Random4kQ1ReadLatencyMicroseconds > 0);
        Assert.Equal(r.Random4kQ1ReadMBps, r.Random4kQ1ReadIops * 4096 / 1e6, 0);
        Assert.Equal(7, progress.Count);
        Assert.Empty(Directory.GetFiles(folder));
      } finally {
        Directory.Delete(Path.GetDirectoryName(folder)!, true);
      }
    }

    [Fact]
    public async Task DriveBenchmarkCancelsAndCleansUp() {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-stress-tests", Guid.NewGuid().ToString("N"));
      try {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var bench = new DriveBenchmark { TestLength = TimeSpan.FromSeconds(5) };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => bench.RunAsync("T:\\", folder, 8L << 20, null, cts.Token));
        Assert.Empty(Directory.GetFiles(folder));
      } finally {
        Directory.Delete(folder, true);
      }
    }

    [Fact]
    public void DriveBenchmarkRefusesWhenSpaceIsShort() {
      Assert.True(Hardware.Stress.DriveMath.RequiredFree(4L << 30) > 4L << 30);
    }

    private sealed class SyncProgress : IProgress<string> {
      private readonly Action<string> action;
      public SyncProgress(Action<string> action) { this.action = action; }
      public void Report(string value) { lock (this) action(value); }
    }

    [Fact]
    public void BenchmarkHistoryIsKept() {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-stress-tests", Guid.NewGuid().ToString("N"));
      try {
        string path = Path.Combine(folder, StressService.HistoryFileName);
        var store = new BenchmarkStore(path);
        store.Add(new BenchmarkResult {
          TimeUtc = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc), AppVersion = "1.0.0", CpuName = "Example CPU",
          Threads = 28, CpuSingleThreadScore = 1000, CpuMultiThreadScore = 15000, MemoryReadGBps = 50.5,
          MemoryWriteGBps = 45, MemoryCopyGBps = 40, MemoryLatencyNanoseconds = 80.2, GpuGflops = 15000, GpuName = "Example GPU"
        });
        store.Add(new DriveBenchmarkResult {
          TimeUtc = new DateTime(2026, 3, 2, 12, 0, 0, DateTimeKind.Utc), DriveName = "Example SSD", Volume = "C:\\",
          TestFileBytes = 1L << 30, SequentialReadMBps = 7000, Random4kQ1ReadLatencyMicroseconds = 55.5
        });
        var again = new BenchmarkStore(path);
        Assert.Null(again.LoadProblem);
        BenchmarkResult b = Assert.Single(again.Benchmarks);
        Assert.Equal(1000, b.CpuSingleThreadScore);
        Assert.Equal(50.5, b.MemoryReadGBps);
        Assert.Equal(15000, b.GpuGflops);
        Assert.Equal("Example CPU", b.CpuName);
        Assert.Equal(new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc), b.TimeUtc);
        DriveBenchmarkResult d = Assert.Single(again.Drives);
        Assert.Equal(7000, d.SequentialReadMBps);
        Assert.Equal(55.5, d.Random4kQ1ReadLatencyMicroseconds);
        Assert.True(double.IsNaN(d.Random4kQ32ReadMBps) || d.Random4kQ32ReadMBps == 0);
      } finally {
        if (Directory.Exists(folder))
          Directory.Delete(folder, true);
      }
    }

    [Fact]
    public void RunHistoryIsKeptAndCapped() {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-stress-tests", Guid.NewGuid().ToString("N"));
      try {
        string path = Path.Combine(folder, StressHistoryStore.FileName);
        var store = new StressHistoryStore(path);
        store.Add(new StressRunRecord {
          StartedUtc = new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc), Kind = StressKind.Memory,
          Intensity = StressIntensity.Medium, PlannedDuration = TimeSpan.FromMinutes(60), ActualDuration = TimeSpan.FromMinutes(12),
          Outcome = StressOutcome.Failed, Message = "1 wrong result", Errors = 1, WheaErrors = 1,
          WheaDetails = new[] { "Windows logged a corrected hardware error (event 19)." }, FailedCores = new[] { "P-Core #3" },
          FirstMemoryError = "Memory error at 12.0 MiB", CpuTemperatureMax = 81.5, CpuPowerMax = 190, AppVersion = "1.0.0",
          CpuName = "Example CPU", BiosVersion = "F10", MemorySpeed = "3200 MT/s"
        });
        StressRunRecord r = Assert.Single(new StressHistoryStore(path).Runs);
        Assert.Equal(StressKind.Memory, r.Kind);
        Assert.Equal(StressOutcome.Failed, r.Outcome);
        Assert.Equal(TimeSpan.FromMinutes(12), r.ActualDuration);
        Assert.Equal("F10", r.BiosVersion);
        Assert.Equal("3200 MT/s", r.MemorySpeed);
        Assert.Equal("P-Core #3", Assert.Single(r.FailedCores));
        Assert.Single(r.WheaDetails);
        Assert.Equal(81.5, r.CpuTemperatureMax);
        Assert.Null(r.GpuTemperatureMax);

        var many = new List<StressRunRecord>();
        for (int i = 0; i < StressHistoryStore.MaxRuns + 5; i++)
          store.Add(new StressRunRecord { StartedUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i) });
        IReadOnlyList<StressRunRecord> runs = new StressHistoryStore(path).Runs;
        Assert.Equal(StressHistoryStore.MaxRuns, runs.Count);
        Assert.True(runs[0].StartedUtc < runs[^1].StartedUtc);
      } finally {
        if (Directory.Exists(folder))
          Directory.Delete(folder, true);
      }
    }
  }

  [Collection(StressLoadCollection.Name)]
  public class StressServiceTests {

    [Fact]
    public void ShortProcessorRunPassesIsRecordedAndCertified() {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-stress-tests", Guid.NewGuid().ToString("N"));
      var computer = new SimComputer();
      var cpu = new SimHardware("Example CPU", HardwareType.CPU, "intelcpu", "0");
      cpu.Add("CPU Package", SensorType.Temperature).Value = 60;
      cpu.Add("CPU Package", SensorType.Power).Value = 120;
      computer.Add(cpu);
      using var service = new StressService(computer, new MemorySettings(), folder) {
        CertificateMinimumForTests = TimeSpan.FromSeconds(2),
        SampleInterval = TimeSpan.FromMilliseconds(200)
      };
      try {
        using var finished = new ManualResetEventSlim();
        StressCertificate? issued = null;
        service.Finished += (s, c) => { issued = c; finished.Set(); };
        service.Start(new StressOptions {
          Kind = StressKind.Cpu, Intensity = StressIntensity.Small, Duration = TimeSpan.FromSeconds(2), Threads = 2
        });
        Assert.True(service.IsRunning);
        Assert.Throws<InvalidOperationException>(() => service.Start(new StressOptions()));
        Assert.True(finished.Wait(TimeSpan.FromSeconds(60)));
        StressStatus status = service.Status!;
        Assert.Equal(StressOutcome.Passed, status.Outcome);
        Assert.Equal(0, status.Errors);
        Assert.Equal(1, status.Progress);
        Assert.Equal("done", status.Phase);
        Assert.True(status.CpuThroughput >= 0);
        Assert.Contains(status.Series, s => s.Id == "cpu-temp" && s.Values.Count > 0 && s.Values[0] == 60);
        Assert.NotNull(issued);
        Assert.True(StressService.VerifyCertificate(issued!.JsonPath!));
        Assert.Contains(issued.Results, r => r.Key == "Processor temperature max" && r.Value == "60 °C");
        Assert.Single(service.Certificates);
        StressRunRecord record = Assert.Single(service.RunHistory);
        Assert.Equal(StressOutcome.Passed, record.Outcome);
        Assert.Equal(issued.Id, record.CertificateId);
        Assert.Equal(60, record.CpuTemperatureMax);
        Assert.Contains("Stability run", StressFormat.ToMarkdown(service));
        using var json = System.Text.Json.JsonDocument.Parse(StressFormat.ToUtf8Bytes(service));
        Assert.Equal("Passed", json.RootElement.GetProperty("status").GetProperty("outcome").GetString());
        Assert.Equal(issued.Id, json.RootElement.GetProperty("certificates")[0].GetProperty("id").GetString());
        Assert.DoesNotContain(folder.Replace("\\", "\\\\"), Encoding.UTF8.GetString(StressFormat.ToUtf8Bytes(service)));
        Assert.False(service.IsRunning);
      } finally {
        service.Dispose();
        if (Directory.Exists(folder))
          Directory.Delete(folder, true);
      }
    }

    [Fact]
    public void StopCancelsAndAnOverheatStopsForSafety() {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-stress-tests", Guid.NewGuid().ToString("N"));
      var computer = new SimComputer();
      var cpu = new SimHardware("Example CPU", HardwareType.CPU, "intelcpu", "0");
      SimSensor temperature = cpu.Add("CPU Package", SensorType.Temperature);
      temperature.Value = 60;
      computer.Add(cpu);
      using var service = new StressService(computer, new MemorySettings(), folder) { SampleInterval = TimeSpan.FromMilliseconds(100) };
      try {
        var options = new StressOptions { Kind = StressKind.Cpu, Intensity = StressIntensity.Small, Duration = TimeSpan.FromMinutes(5), Threads = 1 };
        using (var done = new ManualResetEventSlim()) {
          EventHandler<StressCertificate?> h = (s, c) => done.Set();
          service.Finished += h;
          service.Start(options);
          WaitForLoad(service);
          service.Stop();
          Assert.True(done.Wait(TimeSpan.FromSeconds(30)));
          service.Finished -= h;
        }
        Assert.Equal(StressOutcome.Cancelled, service.Status!.Outcome);

        using (var done = new ManualResetEventSlim()) {
          service.Finished += (s, c) => done.Set();
          service.Start(options);
          WaitForLoad(service);
          temperature.Value = 99;
          Assert.True(done.Wait(TimeSpan.FromSeconds(30)));
        }
        StressStatus status = service.Status!;
        Assert.Equal(StressOutcome.StoppedForSafety, status.Outcome);
        Assert.StartsWith("Stopped: the processor reached 99 °C", status.Message);
        Assert.Contains(status.Events, e => e.Kind == "safety");
        Assert.Equal(2, service.RunHistory.Count);
      } finally {
        service.Dispose();
        if (Directory.Exists(folder))
          Directory.Delete(folder, true);
      }
    }

    private static void WaitForLoad(StressService service) {
      DateTime deadline = DateTime.UtcNow.AddSeconds(30);
      while (DateTime.UtcNow < deadline && service.Status?.Phase != "running")
        Thread.Sleep(20);
    }

    /// <summary>A 2 s Small processor run with these WHEA records; returns the status and the certificate.</summary>
    private static (StressStatus Status, StressCertificate? Certificate) RunWithWhea(bool withTemperature, List<WheaRecord> records) {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-stress-tests", Guid.NewGuid().ToString("N"));
      var computer = new SimComputer();
      var cpu = new SimHardware("Example CPU", HardwareType.CPU, "intelcpu", "0");
      if (withTemperature)
        cpu.Add("CPU Package", SensorType.Temperature).Value = 60;
      computer.Add(cpu);
      var service = new StressService(computer, new MemorySettings(), folder) {
        CertificateMinimumForTests = TimeSpan.FromSeconds(2),
        SampleInterval = TimeSpan.FromMilliseconds(200),
        WheaSourceForTests = _ => records
      };
      try {
        using var finished = new ManualResetEventSlim();
        StressCertificate? issued = null;
        service.Finished += (s, c) => { issued = c; finished.Set(); };
        service.Start(new StressOptions {
          Kind = StressKind.Cpu, Intensity = StressIntensity.Small, Duration = TimeSpan.FromSeconds(2), Threads = 1, StopOnError = false
        });
        Assert.True(finished.Wait(TimeSpan.FromSeconds(60)));
        return (service.Status!, issued);
      } finally {
        service.Dispose();
        if (Directory.Exists(folder))
          Directory.Delete(folder, true);
      }
    }

    [Fact]
    public void BenchmarkStopsWhenTheProcessorStaysAboveItsLimit() {
      var computer = new SimComputer();
      var cpu = new SimHardware("Example CPU", HardwareType.CPU, "intelcpu", "0");
      SimSensor temperature = cpu.Add("CPU Package", SensorType.Temperature);
      temperature.Value = 70;
      computer.Add(cpu);
      using var guard = new BenchmarkSafetyGuard(computer, CancellationToken.None, Timeout.InfiniteTimeSpan);
      guard.Check(TimeSpan.FromSeconds(1));
      temperature.Value = 99;   // no TjMax known: the limit is 95 °C, held 5 s
      guard.Check(TimeSpan.FromSeconds(2));
      guard.Check(TimeSpan.FromSeconds(4));
      Assert.False(guard.Token.IsCancellationRequested);
      guard.Check(TimeSpan.FromSeconds(7));
      Assert.True(guard.Token.IsCancellationRequested);
      Assert.Equal("The benchmark was stopped for safety. Stopped: the processor reached 99 °C (limit 95 °C).", guard.StopReason);
    }

    [Fact]
    public void ACorrectedDeviceErrorIsANoteAndAMissingTemperatureIsSaidPlainly() {
      var records = new List<WheaRecord> {
        new WheaRecord { RecordId = 7, EventId = 17, Level = 3, TimeUtc = DateTime.UtcNow,
          Description = "A corrected hardware error has occurred.\r\n\r\nComponent: PCI Express Root Port\r\nVendor ID:Device ID: 0x8086:0x7ABA\r\n" }
      };
      (StressStatus status, StressCertificate? certificate) = RunWithWhea(false, records);
      Assert.Equal(StressOutcome.Passed, status.Outcome);
      Assert.Equal(0, status.WheaErrors);
      Assert.Contains(status.Events, e => e.Kind == "whea-device");
      Assert.Contains("PCI Express Root Port (0x8086:0x7ABA) reported 1 corrected error", status.Message);
      Assert.Contains("Processor temperature not measured (no full sensor access)", status.Message);
      Assert.NotNull(certificate);
      Assert.DoesNotContain("no safety limit reached", certificate!.Summary);
      Assert.Contains("no temperature safety limit for the processor", certificate.Summary);
      Assert.Contains(certificate.Results, r => r.Key == "Corrected device errors (WHEA)" && r.Value == "1 (PCI Express Root Port (0x8086:0x7ABA))");
      Assert.Contains(certificate.Notes, n => n.StartsWith("PCI Express Root Port", StringComparison.Ordinal));
      Assert.True(StressCertificates.Verify(certificate));
    }

    [Fact]
    public void ACorrectedProcessorErrorFailsTheRun() {
      var records = new List<WheaRecord> {
        new WheaRecord { RecordId = 8, EventId = 19, Level = 3, TimeUtc = DateTime.UtcNow,
          Description = "Reported by component: Processor Core\r\nError Type: Cache Hierarchy Error" }
      };
      (StressStatus status, StressCertificate? certificate) = RunWithWhea(true, records);
      Assert.Equal(StressOutcome.Failed, status.Outcome);
      Assert.Equal(1, status.WheaErrors);
      Assert.Null(certificate);
    }

    [Fact]
    public async Task ABenchmarkCancelledBeforeItStartsDoesNotStayMarkedAsRunning() {
      using var service = new StressService(new SimComputer(), new MemorySettings(),
        Path.Combine(Path.GetTempPath(), "ohm-stress-tests", Guid.NewGuid().ToString("N")));
      using var cancelled = new CancellationTokenSource();
      cancelled.Cancel();
      for (int i = 0; i < 2; i++) {
        // The second call must not be refused with "A benchmark is already running".
        Exception? ex = await Record.ExceptionAsync(() => service.RunBenchmarkAsync(null, cancelled.Token));
        Assert.IsAssignableFrom<OperationCanceledException>(ex);
      }
    }

    [Fact]
    public void ServiceListsWhatItCanTest() {
      using var service = new StressService(new SimComputer(), new MemorySettings(),
        Path.Combine(Path.GetTempPath(), "ohm-stress-tests", Guid.NewGuid().ToString("N")));
      Assert.False(string.IsNullOrEmpty(service.CpuInstructionSet));
      Assert.NotEmpty(service.BenchmarkVolumes);
      Assert.NotEmpty(service.Cores);
      Assert.NotNull(service.GpuAdapters);
      Assert.Null(service.Status);
      Assert.True(service.IsAvailable);
      Assert.Equal(95, service.DefaultCpuTemperatureLimit);
      Assert.Empty(service.RunHistory);
      Assert.Empty(service.BenchmarkHistory);
      using var json = System.Text.Json.JsonDocument.Parse(StressFormat.ToUtf8Bytes(service));
      Assert.False(json.RootElement.GetProperty("running").GetBoolean());
      Assert.Null(StressFormat.ToMarkdown(service));
    }
  }
}
