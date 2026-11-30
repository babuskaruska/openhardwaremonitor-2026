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
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>How the graphics card rounds a multiply-add, found by comparing with the processor.</summary>
  internal enum GpuArithmetic {
    Unknown,
    /// <summary>One rounding (a fused multiply-add), like MathF.FusedMultiplyAdd.</summary>
    Fused,
    /// <summary>A rounded multiply, then a rounded add.</summary>
    Separate,
    /// <summary>Neither could be reproduced; results are only compared between copies on the card.</summary>
    NotReproducible
  }

  /// <summary>
  /// The graphics card's results checked on the processor. Every seed is
  /// computed by many threads spread over the whole card, so the copies must
  /// agree bit for bit; a copy that differs from the majority is an error.
  /// A sample is also re-computed on the processor with the card's rounding.
  /// Pure; tested with injected bit flips.
  /// </summary>
  internal static class GpuResultComparer {

    /// <summary>Floats per seed in the input buffer: m, 1/m, a, b, then eight starting values.</summary>
    public const int FloatsPerSeed = 12;
    public const int Chains = 8;

    /// <summary>A wrong copy: the thread, what the majority computed and what it gave.</summary>
    public readonly struct Mismatch {
      public Mismatch(int thread, uint expected, uint actual) {
        Thread = thread;
        Expected = expected;
        Actual = actual;
      }

      public int Thread { get; }
      public uint Expected { get; }
      public uint Actual { get; }
    }

    /// <summary>
    /// Compares the copies of each seed (thread t computes seed t mod
    /// <paramref name="seedCount"/>). Returns the number of wrong copies,
    /// the first ones in <paramref name="mismatches"/>, and each seed's
    /// majority value in <paramref name="majority"/>; a seed whose copies
    /// have no majority counts every copy as wrong.
    /// </summary>
    public static int Compare(ReadOnlySpan<uint> results, int seedCount, uint[] majority,
      List<Mismatch> mismatches, int maxMismatches) {
      int wrong = 0;
      for (int s = 0; s < seedCount; s++) {
        // Boyer–Moore vote, then a count.
        uint candidate = 0;
        int votes = 0;
        for (int t = s; t < results.Length; t += seedCount) {
          if (votes == 0) {
            candidate = results[t];
            votes = 1;
          } else if (results[t] == candidate) {
            votes++;
          } else {
            votes--;
          }
        }
        int copies = 0, agree = 0;
        for (int t = s; t < results.Length; t += seedCount) {
          copies++;
          if (results[t] == candidate)
            agree++;
        }
        majority[s] = candidate;
        bool hasMajority = agree * 2 > copies;
        for (int t = s; t < results.Length; t += seedCount) {
          if (hasMajority && results[t] == candidate)
            continue;
          wrong++;
          if (mismatches.Count < maxMismatches)
            mismatches.Add(new Mismatch(t, candidate, results[t]));
        }
      }
      return wrong;
    }

    /// <summary>Fills the per-seed input: constants that keep the chain in range, and starting values.</summary>
    public static void MakeSeeds(Span<float> into, int seedCount, ulong seed) {
      ulong s = seed;
      for (int i = 0; i < seedCount; i++) {
        int o = i * FloatsPerSeed;
        float m = 1.0f + 0.5f * Unit(ref s);
        float mi = 1.0f / m;
        float a = 0.25f + 0.25f * Unit(ref s);
        into[o] = m;
        into[o + 1] = mi;
        into[o + 2] = a;
        into[o + 3] = -(a * mi);
        for (int k = 0; k < Chains; k++)
          into[o + 4 + k] = 1.0f + Unit(ref s);
      }
    }

    private static float Unit(ref ulong s) => (CpuKernels.SplitMix(ref s) >> 40) * (1.0f / (1 << 24));

    /// <summary>What the shader computes for one seed, with the given rounding.</summary>
    public static uint Reproduce(ReadOnlySpan<float> seeds, int seedIndex, int iterations, bool fused) {
      int o = seedIndex * FloatsPerSeed;
      float m = seeds[o], mi = seeds[o + 1], a = seeds[o + 2], b = seeds[o + 3];
      Span<float> x = stackalloc float[Chains];
      seeds.Slice(o + 4, Chains).CopyTo(x);
      uint h = 0;
      for (int i = 0; i < iterations; i += 4) {
        for (int k = 0; k < 4; k++) {
          for (int c = 0; c < Chains; c++)
            x[c] = fused ? MathF.FusedMultiplyAdd(x[c], mi, b) : x[c] * mi + b;
          for (int c = 0; c < Chains; c++)
            x[c] = fused ? MathF.FusedMultiplyAdd(x[c], m, a) : x[c] * m + a;
        }
        uint sum = 0;
        for (int c = 0; c < Chains; c++)
          sum += BitConverter.SingleToUInt32Bits(x[c]);
        h += sum;
      }
      uint r = h;
      for (int c = 0; c < Chains; c++)
        r = r * 0x9E3779B1u + BitConverter.SingleToUInt32Bits(x[c]);
      return r;
    }

    /// <summary>Which rounding reproduces <paramref name="gpuValue"/>.</summary>
    public static GpuArithmetic Detect(ReadOnlySpan<float> seeds, int seedIndex, int iterations, uint gpuValue) {
      if (Reproduce(seeds, seedIndex, iterations, true) == gpuValue)
        return GpuArithmetic.Fused;
      if (Reproduce(seeds, seedIndex, iterations, false) == gpuValue)
        return GpuArithmetic.Separate;
      return GpuArithmetic.NotReproducible;
    }

    /// <summary>Reads the video memory check's error buffer: a count, then (word, expected, actual) triples.</summary>
    public static int ParseMemoryErrors(ReadOnlySpan<uint> buffer, long blockOffsetBytes, List<MemoryError> errors, int max) {
      if (buffer.Length == 0)
        return 0;
      int count = (int)Math.Min(buffer[0], int.MaxValue);
      int listed = Math.Min(count, (buffer.Length - 1) / 3);
      for (int i = 0; i < listed && errors.Count < max; i++)
        errors.Add(new MemoryError(blockOffsetBytes + 4L * buffer[1 + i * 3], buffer[2 + i * 3], buffer[3 + i * 3]));
      return count;
    }

    /// <summary>"Video memory error at 345.2 MiB: wrote 0x1234ABCD, read 0x1234ABCF (bit 1 wrong)."</summary>
    public static string DescribeMemoryError(MemoryError e) {
      CultureInfo c = CultureInfo.InvariantCulture;
      uint bits = (uint)(e.Expected ^ e.Actual);
      int count = BitOperations.PopCount(bits);
      return string.Format(c, TrNFormat(count, "Video memory error at {1} MiB: wrote 0x{2}, read 0x{3} ({0} bit wrong).",
        "Video memory error at {1} MiB: wrote 0x{2}, read 0x{3} ({0} bits wrong)."), count.ToString(c),
        (e.ByteOffset / (1024.0 * 1024.0)).ToString("#,0.0", c), ((uint)e.Expected).ToString("X8", c),
        ((uint)e.Actual).ToString("X8", c));
    }
  }

  /// <summary>
  /// The graphics card test on Direct3D 11 compute: long chains of
  /// multiply-adds from seeds, every result checked on the processor, and
  /// most of the free video memory written with patterns and checked.
  /// Dispatches are sized to stay well under 100 ms, so the Windows GPU
  /// watchdog (TDR, 2 s) never fires and the desktop stays usable.
  /// </summary>
  internal sealed class GpuStressEngine : IDisposable {

    internal const string FmaShader = @"
cbuffer Params : register(b0) { uint iterations; uint seedMask; uint pad0; uint pad1; };
RWStructuredBuffer<uint> results : register(u0);
RWStructuredBuffer<float> seeds : register(u1);
[numthreads(256, 1, 1)]
void main(uint3 id : SV_DispatchThreadID) {
  uint s = (id.x & seedMask) * 12;
  float m = seeds[s], mi = seeds[s + 1], a = seeds[s + 2], b = seeds[s + 3];
  float x0 = seeds[s + 4], x1 = seeds[s + 5], x2 = seeds[s + 6], x3 = seeds[s + 7];
  float x4 = seeds[s + 8], x5 = seeds[s + 9], x6 = seeds[s + 10], x7 = seeds[s + 11];
  uint h = 0;
  [loop] for (uint i = 0; i < iterations; i += 4) {
    [unroll] for (uint k = 0; k < 4; k++) {
      x0 = mad(x0, mi, b); x1 = mad(x1, mi, b); x2 = mad(x2, mi, b); x3 = mad(x3, mi, b);
      x4 = mad(x4, mi, b); x5 = mad(x5, mi, b); x6 = mad(x6, mi, b); x7 = mad(x7, mi, b);
      x0 = mad(x0, m, a); x1 = mad(x1, m, a); x2 = mad(x2, m, a); x3 = mad(x3, m, a);
      x4 = mad(x4, m, a); x5 = mad(x5, m, a); x6 = mad(x6, m, a); x7 = mad(x7, m, a);
    }
    h += ((asuint(x0) + asuint(x1)) + (asuint(x2) + asuint(x3))) + ((asuint(x4) + asuint(x5)) + (asuint(x6) + asuint(x7)));
  }
  uint r = h;
  r = r * 0x9E3779B1u + asuint(x0); r = r * 0x9E3779B1u + asuint(x1);
  r = r * 0x9E3779B1u + asuint(x2); r = r * 0x9E3779B1u + asuint(x3);
  r = r * 0x9E3779B1u + asuint(x4); r = r * 0x9E3779B1u + asuint(x5);
  r = r * 0x9E3779B1u + asuint(x6); r = r * 0x9E3779B1u + asuint(x7);
  results[id.x] = r;
}";

    internal const string MemoryShader = @"
cbuffer Params : register(b0) { uint passSeed; uint words; uint mode; uint stride; };
RWStructuredBuffer<uint> mem : register(u0);
RWStructuredBuffer<uint> err : register(u1);
uint mixbits(uint x) { x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16; return x; }
uint pattern(uint i) {
  if (mode == 0) return mixbits(i ^ passSeed);
  if (mode == 1) return (i * 4u) ^ passSeed;
  return ~mixbits(i + passSeed);
}
[numthreads(256, 1, 1)]
void fill(uint3 id : SV_DispatchThreadID) {
  for (uint i = id.x; i < words; i += stride) mem[i] = pattern(i);
}
[numthreads(256, 1, 1)]
void check(uint3 id : SV_DispatchThreadID) {
  for (uint i = id.x; i < words; i += stride) {
    uint v = mem[i];
    uint e = pattern(i);
    if (v != e) {
      uint n;
      InterlockedAdd(err[0], 1, n);
      if (n < 32) { err[1 + n * 3] = i; err[2 + n * 3] = e; err[3 + n * 3] = v; }
    }
  }
}";

    internal const int ErrorWords = 1 + 32 * 3;
    /// <summary>The most the video memory check takes on integrated graphics (which uses the computer's RAM).</summary>
    internal const long UnifiedMemoryCapBytes = 2L << 30;
    internal const int BlockWords = 32 << 20;   // 128 MiB, under every Direct3D 11 resource limit

    /// <summary>Sizes; the defaults suit real cards, the tests use tiny ones on WARP.</summary>
    internal sealed class Settings {
      public int Groups = 1024;
      public int SeedCount = 1024;
      public int StartIterations = 64;
      public double TargetMilliseconds = 40;
      public double MaxMilliseconds = 90;
      public int MaxIterations = 1 << 22;
      public double VideoMemoryShare = 0.8;
      public long VideoMemoryMaxBytes = long.MaxValue;
      public long VideoMemoryReserveBytes = 512L << 20;
      public int MemoryGroups = 4096;
      public TimeSpan MemoryPassInterval = TimeSpan.FromSeconds(10);
    }

    private readonly Settings settings;
    private readonly ulong runSeed;
    private D3D11Compute? device;
    private IntPtr fmaShader, fillShader, checkShader;
    private IntPtr resultsBuffer, resultsView, seedsBuffer, seedsView, resultsStaging, constants;
    private IntPtr errorBuffer, errorView, errorStaging;
    private readonly List<(IntPtr Buffer, IntPtr View, int Words, long Offset)> videoBlocks = new List<(IntPtr, IntPtr, int, long)>();
    private int iterations;
    private float[] seedData = Array.Empty<float>();
    private uint[] results = Array.Empty<uint>();
    private uint[] majority = Array.Empty<uint>();
    private ulong dispatchCounter;

    public GpuStressEngine(Settings? settings = null, ulong? seed = null) {
      this.settings = settings ?? new Settings();
      runSeed = seed ?? BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8), 0);
    }

    /// <summary>
    /// The share of the time the card works, 0.2–1: after each dispatch the
    /// engine pauses so that work over work plus pause is this share (the
    /// fan curve tuner's moderate load). 1, the default, never pauses.
    /// </summary>
    public double LoadShare {
      get { return loadShare; }
      set { loadShare = double.IsFinite(value) ? Math.Clamp(value, 0.2, 1) : 1; }
    }

    private double loadShare = 1;

    /// <summary>The pause after a dispatch of <paramref name="dispatchMilliseconds"/> that keeps <paramref name="share"/>.</summary>
    internal static int PauseMilliseconds(double dispatchMilliseconds, double share) {
      if (share >= 1 || !double.IsFinite(dispatchMilliseconds) || dispatchMilliseconds <= 0)
        return 0;
      return (int)Math.Round(Math.Min(500, dispatchMilliseconds * (1 - share) / share));
    }

    public string AdapterName => device?.AdapterName ?? "";
    public GpuArithmetic Arithmetic { get; private set; }
    public int Iterations => iterations;
    public long VideoMemoryTestedBytes { get; private set; }
    public double LastDispatchMilliseconds { get; private set; }

    /// <summary>Tests only: flips a bit in the next read-back (as a wrong result on the card would).</summary>
    internal volatile int InjectResultFlipAt = -1;
    /// <summary>Tests only: runs between filling and checking video memory (to corrupt a block).</summary>
    internal Action<D3D11Compute, IntPtr>? AfterVideoFill;

    internal D3D11Compute? Device => device;

    /// <summary>Opens the device, compiles the shaders and makes the buffers. Throws D3D11Exception or DllNotFoundException.</summary>
    public void Open(int? dxgiIndex) {
      device = D3D11Compute.Create(dxgiIndex);
      fmaShader = device.CreateComputeShader(FmaShader, "main");
      int threads = settings.Groups * 256;
      if ((settings.SeedCount & (settings.SeedCount - 1)) != 0 || threads % settings.SeedCount != 0)
        throw new ArgumentException("The seed count must be a power of two that divides the thread count.");
      (resultsBuffer, resultsView) = device.CreateUavBuffer(threads);
      (seedsBuffer, seedsView) = device.CreateUavBuffer(settings.SeedCount * GpuResultComparer.FloatsPerSeed);
      resultsStaging = device.CreateStagingBuffer(threads);
      constants = device.CreateConstantBuffer(16);
      results = new uint[threads];
      majority = new uint[settings.SeedCount];
      seedData = new float[settings.SeedCount * GpuResultComparer.FloatsPerSeed];
      iterations = Math.Max(4, settings.StartIterations & ~3);
    }

    /// <summary>Reserves video memory for the pattern test: a share of what is free, in 128 MiB blocks.</summary>
    public long AllocateVideoMemory() {
      D3D11Compute d = device!;
      fillShader = d.CreateComputeShader(MemoryShader, "fill");
      checkShader = d.CreateComputeShader(MemoryShader, "check");
      (errorBuffer, errorView) = d.CreateUavBuffer(ErrorWords);
      errorStaging = d.CreateStagingBuffer(ErrorWords);
      long target = VideoMemoryTarget(settings, d.QueryVideoMemory(), d.IsUnifiedMemory);
      long offset = 0;
      while (offset < target) {
        int words = (int)Math.Min(BlockWords, (target - offset) / 4);
        if (words < 1024)
          break;
        try {
          (IntPtr b, IntPtr v) = d.CreateUavBuffer(words);
          videoBlocks.Add((b, v, words, offset));
        } catch (OutOfMemoryException) {
          break;
        } catch (D3D11Exception ex) when (!ex.DeviceLost) {
          break;
        }
        offset += 4L * words;
      }
      VideoMemoryTestedBytes = offset;
      return offset;
    }

    /// <summary>
    /// How much video memory to check: a share of what is free; on
    /// integrated graphics, whose budget is the computer's RAM, at most a
    /// quarter of the budget and 2 GiB.
    /// </summary>
    internal static long VideoMemoryTarget(Settings settings, (long Budget, long Usage)? memory, bool unified) {
      long free = memory.HasValue ? memory.Value.Budget - memory.Value.Usage - settings.VideoMemoryReserveBytes : 256L << 20;
      long target = Math.Min(settings.VideoMemoryMaxBytes, (long)(Math.Max(0, free) * settings.VideoMemoryShare));
      if (unified) {
        long cap = UnifiedMemoryCapBytes;
        if (memory.HasValue)
          cap = Math.Min(cap, memory.Value.Budget / 4);
        target = Math.Min(target, cap);
      }
      return Math.Max(0, target);
    }

    /// <summary>
    /// One verified compute dispatch: new seeds, the shader, read-back and
    /// comparison. Reports wrong copies to <paramref name="error"/> and
    /// returns the floating-point operations done.
    /// </summary>
    public double DispatchOnce(Action<string> error, Action<string>? info = null) {
      D3D11Compute d = device!;
      int threads = results.Length;
      GpuResultComparer.MakeSeeds(seedData, settings.SeedCount, runSeed + 0x9E3779B97F4A7C15UL * ++dispatchCounter);
      d.Upload<float>(seedsBuffer, seedData);
      ReadOnlySpan<uint> cb = stackalloc uint[4] { (uint)iterations, (uint)(settings.SeedCount - 1), 0, 0 };
      d.Upload(constants, cb);
      Stopwatch watch = Stopwatch.StartNew();
      d.Dispatch(fmaShader, constants, resultsView, seedsView, settings.Groups);
      d.Copy(resultsStaging, resultsBuffer);
      d.Read(resultsStaging, results);
      double ms = watch.Elapsed.TotalMilliseconds;
      LastDispatchMilliseconds = ms;
      int flip = InjectResultFlipAt;
      if (flip >= 0 && flip < results.Length) {
        InjectResultFlipAt = -1;
        results[flip] ^= 1u << 7;
      }

      var mismatches = new List<GpuResultComparer.Mismatch>();
      int wrong = GpuResultComparer.Compare(results, settings.SeedCount, majority, mismatches, 4);
      if (wrong > 0) {
        GpuResultComparer.Mismatch first = mismatches[0];
        error(TrF("Wrong result on the graphics card: {0} of {1} threads disagreed with the other copies (thread {2}, " +
          "0x{3} instead of 0x{4}).", wrong.ToString("#,0", CultureInfo.InvariantCulture),
          threads.ToString("#,0", CultureInfo.InvariantCulture), first.Thread.ToString(CultureInfo.InvariantCulture),
          first.Actual.ToString("X8", CultureInfo.InvariantCulture), first.Expected.ToString("X8", CultureInfo.InvariantCulture)));
      } else {
        int sample = (int)(dispatchCounter % (ulong)settings.SeedCount);
        if (Arithmetic == GpuArithmetic.Unknown) {
          Arithmetic = GpuResultComparer.Detect(seedData, sample, iterations, majority[sample]);
          if (Arithmetic == GpuArithmetic.NotReproducible)
            info?.Invoke(Tr("The graphics driver's rounding could not be reproduced on the processor; results are compared between copies on the card."));
        } else if (Arithmetic != GpuArithmetic.NotReproducible) {
          uint cpu = GpuResultComparer.Reproduce(seedData, sample, iterations, Arithmetic == GpuArithmetic.Fused);
          if (cpu != majority[sample])
            error(TrF("Wrong result on the graphics card: every copy of a work unit differs from the processor's result " +
              "(0x{0} instead of 0x{1}).", majority[sample].ToString("X8", CultureInfo.InvariantCulture),
              cpu.ToString("X8", CultureInfo.InvariantCulture)));
        }
      }

      double flops = (double)threads * iterations * GpuResultComparer.Chains * 2 * 2;
      Calibrate(ms);
      return flops;
    }

    /// <summary>Keeps each dispatch near the target time (and far from the watchdog).</summary>
    private void Calibrate(double ms) {
      if (ms <= 0)
        return;
      double scale = settings.TargetMilliseconds / ms;
      if (ms > settings.MaxMilliseconds)
        scale = Math.Min(scale, 0.5);
      scale = Math.Max(0.25, Math.Min(4, scale));
      if (scale > 0.9 && scale < 1.1)
        return;
      int next = (int)(iterations * scale) & ~3;
      iterations = Math.Max(4, Math.Min(settings.MaxIterations, next));
    }

    /// <summary>Writes a pattern into every video memory block, then checks every block. Returns the number of wrong words.</summary>
    public int VideoMemoryPass(int pass, Action<string> error) {
      D3D11Compute d = device!;
      if (videoBlocks.Count == 0)
        return 0;
      uint seed = (uint)(runSeed >> 7) ^ (uint)pass * 0x9E3779B1u;
      uint mode = (uint)(pass % 3);
      uint stride = (uint)settings.MemoryGroups * 256;
      Span<uint> cb = stackalloc uint[4] { seed, 0, mode, stride };
      foreach (var block in videoBlocks) {
        cb[1] = (uint)block.Words;
        d.Upload<uint>(constants, cb);
        d.Dispatch(fillShader, constants, block.View, errorView, settings.MemoryGroups);
        d.Flush();
      }
      AfterVideoFill?.Invoke(d, videoBlocks[0].Buffer);
      int total = 0;
      uint[] errs = new uint[ErrorWords];
      uint[] zeros = new uint[ErrorWords];
      var list = new List<MemoryError>();
      foreach (var block in videoBlocks) {
        d.Upload<uint>(errorBuffer, zeros);
        cb[1] = (uint)block.Words;
        d.Upload<uint>(constants, cb);
        d.Dispatch(checkShader, constants, block.View, errorView, settings.MemoryGroups);
        d.Copy(errorStaging, errorBuffer);
        d.Read(errorStaging, errs);
        list.Clear();
        int count = GpuResultComparer.ParseMemoryErrors(errs, block.Offset, list, 4);
        total += count;
        if (count > 0) {
          string message = GpuResultComparer.DescribeMemoryError(list[0]);
          if (count > 1)
            message += " " + TrF("{0} wrong words in this block.", count.ToString("#,0", CultureInfo.InvariantCulture));
          error(message);
        }
      }
      return total;
    }

    /// <summary>Runs the test until the run stops. Blocks; reports to <paramref name="run"/>.</summary>
    public void Run(StressRun run, int dxgiIndex) {
      try {
        try {
          Open(dxgiIndex);
          AllocateVideoMemory();
        } catch (Exception ex) when (ex is D3D11Exception || ex is DllNotFoundException ||
          ex is EntryPointNotFoundException || ex is OutOfMemoryException) {
          run.CouldNotRun(TrF("Direct3D 11 compute is not available on this graphics card: {0}", ex.Message));
          return;
        }
        Detail = AdapterName + (VideoMemoryTestedBytes > 0 ? " · " + TrF("{0} video memory checked",
          MemoryStressEngine.FormatBytes(VideoMemoryTestedBytes)) : "");
        // Calibrate before the clock starts.
        for (int i = 0; i < 6 && !run.Token.IsCancellationRequested; i++)
          DispatchOnce(m => run.Error(m), run.Info);
        run.EngineReady();
        Stopwatch sinceMemory = Stopwatch.StartNew();
        int pass = 0;
        VideoMemoryPass(pass++, m => run.MemoryError(m));
        while (!run.Token.IsCancellationRequested) {
          double flops = DispatchOnce(m => run.Error(m), run.Info);
          run.AddGpuWork(flops / 1e9);
          int pause = PauseMilliseconds(LastDispatchMilliseconds, loadShare);
          if (pause > 0 && run.Token.WaitHandle.WaitOne(pause))
            break;
          if (sinceMemory.Elapsed >= settings.MemoryPassInterval) {
            VideoMemoryPass(pass++, m => run.MemoryError(m));
            sinceMemory.Restart();
          }
        }
      } catch (D3D11Exception ex) when (ex.DeviceLost) {
        // Windows resets the driver for every program when one of them hangs
        // the card, and also for a driver update; which one did it cannot be
        // told from here, so this is no verdict on the card.
        string text = DeviceResetMessage(ex.Message);
        run.AddEvent("warning", text);
        run.RequestStop(StressOutcome.CouldNotRun, text);
      } catch (D3D11Exception ex) {
        run.CouldNotRun(TrF("The graphics card test stopped: {0}", ex.Message));
      }
    }

    public string Detail { get; private set; } = "";

    /// <summary>The result when the graphics driver was reset during the test.</summary>
    internal static string DeviceResetMessage(string detail) {
      return TrF("The graphics driver was reset during the test (by this test or another program; {0}). This is not " +
        "proof that the graphics card is unstable: run the test again with other programs closed. If the reset happens " +
        "again during the test, the card is not stable at these settings.", detail.TrimEnd('.'));
    }

    /// <summary>The adapter a benchmark measures: the one with the most dedicated video memory (a discrete card before integrated graphics).</summary>
    internal static GpuAdapterInfo? ChooseBenchmarkAdapter(IReadOnlyList<GpuAdapterInfo> adapters) {
      GpuAdapterInfo? best = null;
      foreach (GpuAdapterInfo a in adapters)
        if (!a.IsSoftware && (best == null || a.DedicatedVideoMemory > best.DedicatedVideoMemory))
          best = a;
      return best;
    }

    /// <summary>Measures FP32 throughput for <paramref name="duration"/>; null when the results were wrong.</summary>
    public double? MeasureGflops(TimeSpan duration, System.Threading.CancellationToken cancellation) {
      bool bad = false;
      for (int i = 0; i < 6; i++)
        DispatchOnce(_ => bad = true);
      double flops = 0;
      Stopwatch watch = Stopwatch.StartNew();
      while (watch.Elapsed < duration && !cancellation.IsCancellationRequested)
        flops += DispatchOnce(_ => bad = true);
      double seconds = watch.Elapsed.TotalSeconds;
      return bad || seconds <= 0 ? null : flops / seconds / 1e9;
    }

    public void Dispose() {
      device?.Dispose();
      device = null;
      videoBlocks.Clear();
    }
  }
}
