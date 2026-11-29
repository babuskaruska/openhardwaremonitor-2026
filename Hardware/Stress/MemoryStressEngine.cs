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
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>The memory test's patterns, run in this order, round and round.</summary>
  internal enum MemoryPattern {
    /// <summary>A single 1 bit moving through each word, shifted by one per word.</summary>
    WalkingOnes,
    /// <summary>A single 0 bit moving the same way.</summary>
    WalkingZeros,
    /// <summary>Random words from a seeded xorshift generator.</summary>
    Random,
    /// <summary>A random word, then its inverse, written upwards and downwards in place (catches coupling between cells).</summary>
    MovingInversions,
    /// <summary>Each word holds its own address (catches address lines that alias).</summary>
    AddressInAddress
  }

  /// <summary>A word that read back wrong.</summary>
  internal readonly struct MemoryError {
    public MemoryError(long byteOffset, ulong expected, ulong actual) {
      ByteOffset = byteOffset;
      Expected = expected;
      Actual = actual;
    }

    /// <summary>Bytes from the start of the tested memory.</summary>
    public long ByteOffset { get; }
    public ulong Expected { get; }
    public ulong Actual { get; }
    public ulong BadBits => Expected ^ Actual;

    /// <summary>"Memory error at 1,234.5 MB into the tested memory: wrote 0x…, read 0x… (bits 3 and 17 wrong)."</summary>
    public string Describe(MemoryPattern pattern) {
      CultureInfo c = CultureInfo.InvariantCulture;
      var sb = new StringBuilder();
      sb.Append("Memory error at ").Append((ByteOffset / (1024.0 * 1024.0)).ToString("#,0.0", c))
        .Append(" MiB into the tested memory (").Append(Name(pattern)).Append("): wrote 0x")
        .Append(Expected.ToString("X16", c)).Append(", read 0x").Append(Actual.ToString("X16", c)).Append(" (");
      ulong bits = BadBits;
      int count = BitOperations.PopCount(bits);
      sb.Append(count == 1 ? "bit " : "bits ");
      int shown = 0;
      for (int b = 0; b < 64 && shown < 6; b++) {
        if ((bits & (1UL << b)) == 0)
          continue;
        if (shown > 0)
          sb.Append(", ");
        sb.Append(b.ToString(c));
        shown++;
      }
      if (count > shown)
        sb.Append(" and ").Append((count - shown).ToString(c)).Append(" more");
      sb.Append(" wrong).");
      return sb.ToString();
    }

    public static string Name(MemoryPattern pattern) {
      switch (pattern) {
        case MemoryPattern.WalkingOnes: return "walking ones";
        case MemoryPattern.WalkingZeros: return "walking zeros";
        case MemoryPattern.Random: return "random data";
        case MemoryPattern.MovingInversions: return "moving inversions";
        default: return "address in address";
      }
    }
  }

  /// <summary>
  /// Fills and checks spans of words. Each pattern is a function of the word's
  /// place, so a check needs no copy of what was written. Pure; the tests use
  /// small arrays.
  /// </summary>
  internal static class MemoryPatterns {

    /// <summary>The word a closed-form pattern puts at global word <paramref name="word"/>.</summary>
    public static ulong Expected(MemoryPattern pattern, long word, ulong seed, ulong address) {
      switch (pattern) {
        case MemoryPattern.WalkingOnes:
          return BitOperations.RotateLeft(1UL, (int)(((ulong)word + seed) & 63));
        case MemoryPattern.WalkingZeros:
          return ~BitOperations.RotateLeft(1UL, (int)(((ulong)word + seed) & 63));
        case MemoryPattern.AddressInAddress:
          return address ^ seed;
        default:
          throw new ArgumentOutOfRangeException(nameof(pattern));
      }
    }

    private static ulong RandomStart(ulong seed, long word) {
      ulong s = seed ^ ((ulong)word * 0x9E3779B97F4A7C15UL);
      return CpuKernels.SplitMix(ref s) | 1;
    }

    private static ulong Next(ref ulong x) {
      x ^= x << 13;
      x ^= x >> 7;
      x ^= x << 17;
      return x * 0x2545F4914F6CDD1DUL;
    }

    /// <summary>
    /// Writes <paramref name="pattern"/> (not MovingInversions) into
    /// <paramref name="span"/>, whose first word is global word
    /// <paramref name="firstWord"/> at address <paramref name="address"/>.
    /// </summary>
    public static void Fill(Span<ulong> span, MemoryPattern pattern, ulong seed, long firstWord, ulong address) {
      switch (pattern) {
        case MemoryPattern.Random: {
            ulong x = RandomStart(seed, firstWord);
            for (int i = 0; i < span.Length; i++)
              span[i] = Next(ref x);
            break;
          }
        case MemoryPattern.AddressInAddress:
          for (int i = 0; i < span.Length; i++)
            span[i] = (address + (ulong)i * 8) ^ seed;
          break;
        default: {
            // The pattern repeats every 64 words: write one period, then copy it.
            Span<ulong> period = stackalloc ulong[64];
            for (int i = 0; i < 64; i++)
              period[i] = Expected(pattern, firstWord + i, seed, 0);
            int done = 0;
            while (done < span.Length) {
              int n = Math.Min(64, span.Length - done);
              period.Slice(0, n).CopyTo(span.Slice(done, n));
              done += n;
            }
            break;
          }
      }
    }

    /// <summary>
    /// Checks what <see cref="Fill"/> wrote; returns the number of wrong
    /// words and adds the first ones (up to <paramref name="maxErrors"/>) to
    /// <paramref name="errors"/>, with offsets counted from
    /// <paramref name="firstByteOffset"/>.
    /// </summary>
    public static int Verify(ReadOnlySpan<ulong> span, MemoryPattern pattern, ulong seed, long firstWord, ulong address,
      long firstByteOffset, List<MemoryError> errors, int maxErrors) {
      int bad = 0;
      switch (pattern) {
        case MemoryPattern.Random: {
            ulong x = RandomStart(seed, firstWord);
            for (int i = 0; i < span.Length; i++) {
              ulong e = Next(ref x);
              if (span[i] != e)
                bad += Report(errors, maxErrors, firstByteOffset + 8L * i, e, span[i]);
            }
            break;
          }
        case MemoryPattern.AddressInAddress:
          for (int i = 0; i < span.Length; i++) {
            ulong e = (address + (ulong)i * 8) ^ seed;
            if (span[i] != e)
              bad += Report(errors, maxErrors, firstByteOffset + 8L * i, e, span[i]);
          }
          break;
        default: {
            Span<ulong> period = stackalloc ulong[64];
            for (int i = 0; i < 64; i++)
              period[i] = Expected(pattern, firstWord + i, seed, 0);
            int done = 0;
            while (done < span.Length) {
              int n = Math.Min(64, span.Length - done);
              ReadOnlySpan<ulong> part = span.Slice(done, n);
              if (!part.SequenceEqual(period.Slice(0, n))) {
                for (int i = 0; i < n; i++)
                  if (part[i] != period[i])
                    bad += Report(errors, maxErrors, firstByteOffset + 8L * (done + i), period[i], part[i]);
              }
              done += n;
            }
            break;
          }
      }
      return bad;
    }

    /// <summary>
    /// Moving inversions on one span: fill with <paramref name="value"/>;
    /// upwards, check each word and write its inverse; downwards, check the
    /// inverse and write the value back; then check the value once more.
    /// <paramref name="afterUp"/> (tests only) runs between the two sweeps.
    /// </summary>
    public static int MovingInversions(Span<ulong> span, ulong value, long firstByteOffset,
      List<MemoryError> errors, int maxErrors, Action<Span<ulong>>? afterUp = null) {
      int bad = 0;
      ulong inverse = ~value;
      span.Fill(value);
      for (int i = 0; i < span.Length; i++) {
        if (span[i] != value)
          bad += Report(errors, maxErrors, firstByteOffset + 8L * i, value, span[i]);
        span[i] = inverse;
      }
      afterUp?.Invoke(span);
      for (int i = span.Length - 1; i >= 0; i--) {
        if (span[i] != inverse)
          bad += Report(errors, maxErrors, firstByteOffset + 8L * i, inverse, span[i]);
        span[i] = value;
      }
      for (int i = 0; i < span.Length; i++)
        if (span[i] != value)
          bad += Report(errors, maxErrors, firstByteOffset + 8L * i, value, span[i]);
      return bad;
    }

    private static int Report(List<MemoryError> errors, int max, long offset, ulong expected, ulong actual) {
      if (errors.Count < max)
        errors.Add(new MemoryError(offset, expected, actual));
      return 1;
    }

    /// <summary>Times each byte is touched by one pass of a pattern (writes plus reads).</summary>
    public static int Traversals(MemoryPattern pattern) => pattern == MemoryPattern.MovingInversions ? 6 : 2;
  }

  /// <summary>Physical memory figures from GlobalMemoryStatusEx.</summary>
  internal static class PhysicalMemory {

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx {
      public uint Length;
      public uint MemoryLoad;
      public ulong TotalPhys;
      public ulong AvailPhys;
      public ulong TotalPageFile;
      public ulong AvailPageFile;
      public ulong TotalVirtual;
      public ulong AvailVirtual;
      public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    /// <summary>(total, available) bytes; zeros when unknown.</summary>
    public static (long Total, long Available) Read() {
      try {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (GlobalMemoryStatusEx(ref status))
          return ((long)status.TotalPhys, (long)status.AvailPhys);
      } catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) {
      }
      return (0, 0);
    }
  }

  /// <summary>
  /// The memory test: takes <see cref="StressOptions.MemoryShare"/> of the
  /// available physical memory in native blocks (outside the garbage
  /// collector, freed at the end), splits it between worker threads and runs
  /// the patterns over it, checking every word of every pass.
  /// </summary>
  internal sealed unsafe class MemoryStressEngine : IDisposable {

    internal const long BlockBytes = 256L << 20;
    /// <summary>Each worker handles its memory in segments of this size, checking for a stop between them.</summary>
    internal const int SegmentWords = 8 << 20;   // 64 MiB
    internal const long MinimumBytes = 64L << 20;
    private const int MaxErrorsPerSegment = 8;

    private static readonly MemoryPattern[] Order = {
      MemoryPattern.WalkingOnes, MemoryPattern.Random, MemoryPattern.MovingInversions,
      MemoryPattern.AddressInAddress, MemoryPattern.WalkingZeros
    };

    private readonly StressRun run;
    private readonly List<(IntPtr Pointer, long Bytes, long Offset)> blocks = new List<(IntPtr, long, long)>();
    private readonly ulong runSeed;

    public MemoryStressEngine(StressRun run, ulong? seed = null) {
      this.run = run;
      runSeed = seed ?? BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8), 0);
    }

    public long AllocatedBytes { get; private set; }
    public int Blocks => blocks.Count;

    /// <summary>Tests only: a fixed amount to test instead of the share of the free memory.</summary>
    internal long? TargetBytesOverride;

    /// <summary>Tests only: a hook that runs after each fill and before its check.</summary>
    internal Action<IntPtr, long>? AfterFill;

    /// <summary>How many bytes to test: the share of the available memory, rounded down to whole MiB.</summary>
    internal static long TargetBytes(long availableBytes, double share) {
      share = Math.Max(0.1, Math.Min(0.9, double.IsNaN(share) ? 0.75 : share));
      long target = (long)(availableBytes * share);
      return target & ~((1L << 20) - 1);
    }

    /// <summary>Allocates up to <paramref name="target"/> bytes in blocks; stops at the first refusal.</summary>
    public long Allocate(long target) {
      while (AllocatedBytes < target && !run.Token.IsCancellationRequested) {
        long bytes = Math.Min(BlockBytes, target - AllocatedBytes);
        bytes &= ~4095L;
        if (bytes < 4096)
          break;
        IntPtr p;
        try {
          p = (IntPtr)NativeMemory.Alloc((nuint)bytes);
        } catch (OutOfMemoryException) {
          break;
        }
        blocks.Add((p, bytes, AllocatedBytes));
        AllocatedBytes += bytes;
      }
      return AllocatedBytes;
    }

    /// <summary>Allocates, then loads the memory until the run stops. Blocks.</summary>
    public void Run() {
      (long total, long available) = PhysicalMemory.Read();
      if (available <= 0) {
        run.CouldNotRun("The amount of free memory could not be read.");
        return;
      }
      long target = TargetBytesOverride ?? TargetBytes(available, run.Options.MemoryShare);
      long got = Allocate(target);
      if (got < MinimumBytes) {
        run.CouldNotRun("Not enough free memory to test (" + FormatBytes(got) + " could be reserved).");
        return;
      }
      if (got < target)
        run.Info("Windows gave " + FormatBytes(got) + " of the " + FormatBytes(target) + " asked for; the test uses that.");
      int threads = Math.Max(1, Math.Min(run.Options.Threads ?? Environment.ProcessorCount, Environment.ProcessorCount));
      var segments = Segments();
      var perThread = new List<(IntPtr, int, long)>[threads];
      for (int t = 0; t < threads; t++)
        perThread[t] = new List<(IntPtr, int, long)>();
      for (int i = 0; i < segments.Count; i++)
        perThread[i % threads].Add(segments[i]);
      Detail = FormatBytes(got) + " in " + blocks.Count.ToString(CultureInfo.InvariantCulture) + " blocks, " +
        threads.ToString(CultureInfo.InvariantCulture) + " threads";

      var workers = new List<Thread>();
      run.EngineReady();
      for (int t = 0; t < threads; t++) {
        var mine = perThread[t];
        int index = t;
        LogicalProcessor processor = run.Topology.Logical[t % run.Topology.Logical.Count];
        workers.Add(CpuStressEngine.StartPinned(() => Work(mine, index), processor,
          "memory " + t.ToString(CultureInfo.InvariantCulture)));
      }
      foreach (Thread w in workers)
        w.Join();
    }

    public string Detail { get; private set; } = "";

    private List<(IntPtr Pointer, int Words, long Offset)> Segments() {
      var list = new List<(IntPtr, int, long)>();
      foreach (var block in blocks) {
        long words = block.Bytes / 8;
        for (long w = 0; w < words; w += SegmentWords) {
          int n = (int)Math.Min(SegmentWords, words - w);
          list.Add((block.Pointer + (nint)(w * 8), n, block.Offset + w * 8));
        }
      }
      return list;
    }

    private void Work(List<(IntPtr Pointer, int Words, long Offset)> segments, int thread) {
      var errors = new List<MemoryError>();
      ulong s = runSeed ^ ((ulong)thread << 32);
      for (int pass = 0; !run.Token.IsCancellationRequested; pass++) {
        MemoryPattern pattern = Order[pass % Order.Length];
        ulong seed = CpuKernels.SplitMix(ref s);
        if (pattern == MemoryPattern.MovingInversions) {
          foreach (var seg in segments) {
            if (run.Token.IsCancellationRequested)
              return;
            errors.Clear();
            Span<ulong> span = new Span<ulong>((void*)seg.Pointer, seg.Words);
            int bad = MemoryPatterns.MovingInversions(span, seed, seg.Offset, errors, MaxErrorsPerSegment);
            Account(pattern, seg.Words, bad, errors);
          }
          continue;
        }
        foreach (var seg in segments) {
          if (run.Token.IsCancellationRequested)
            return;
          Span<ulong> span = new Span<ulong>((void*)seg.Pointer, seg.Words);
          MemoryPatterns.Fill(span, pattern, seed, seg.Offset / 8, (ulong)seg.Pointer);
          AfterFill?.Invoke(seg.Pointer, seg.Words);
          run.AddCpuWork(seg.Words * 8.0 / 1e9);
        }
        foreach (var seg in segments) {
          if (run.Token.IsCancellationRequested)
            return;
          errors.Clear();
          ReadOnlySpan<ulong> span = new ReadOnlySpan<ulong>((void*)seg.Pointer, seg.Words);
          int bad = MemoryPatterns.Verify(span, pattern, seed, seg.Offset / 8, (ulong)seg.Pointer, seg.Offset,
            errors, MaxErrorsPerSegment);
          if (bad == 0)
            run.AddCpuWork(seg.Words * 8.0 / 1e9);
          else
            Report(pattern, bad, errors);
        }
      }
    }

    private void Account(MemoryPattern pattern, int words, int bad, List<MemoryError> errors) {
      if (bad == 0)
        run.AddCpuWork(words * 8.0 * MemoryPatterns.Traversals(pattern) / 1e9);
      else
        Report(pattern, bad, errors);
    }

    private void Report(MemoryPattern pattern, int bad, List<MemoryError> errors) {
      for (int i = 0; i < errors.Count; i++) {
        string message = errors[i].Describe(pattern);
        if (i == 0 && bad > errors.Count)
          message += " " + bad.ToString("#,0", CultureInfo.InvariantCulture) + " wrong words in this 64 MiB.";
        run.Error(message);
        if (run.Options.StopOnError)
          return;
      }
    }

    internal static string FormatBytes(long bytes) {
      CultureInfo c = CultureInfo.InvariantCulture;
      if (bytes >= 1L << 30)
        return (bytes / (double)(1L << 30)).ToString("0.0", c) + " GB";
      return (bytes / (double)(1L << 20)).ToString("0", c) + " MB";
    }

    public void Dispose() {
      foreach (var block in blocks)
        NativeMemory.Free((void*)block.Pointer);
      blocks.Clear();
      AllocatedBytes = 0;
    }
  }
}
