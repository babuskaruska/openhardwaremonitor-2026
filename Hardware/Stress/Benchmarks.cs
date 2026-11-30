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
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Text.Json;
using System.Threading;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>
  /// The quick benchmark: processor scores on one thread and on all threads
  /// with a fixed mixed workload, memory read, write and copy bandwidth, and
  /// memory latency by pointer chasing.
  ///
  /// <para>Score: 1000 points is one thread of the reference machine, an
  /// Intel Core i7-14700KF performance core at stock settings with
  /// DDR4-3200 (640 units a second of
  /// <see cref="CpuKernels.RunBenchmarkUnit"/>, measured in November 2026); the
  /// multi-thread score adds every thread up on the same scale.</para>
  /// </summary>
  internal sealed class BenchmarkRunner {

    /// <summary>Benchmark units per second of one reference thread (see the class summary).</summary>
    internal const double ReferenceUnitsPerSecond = 640;

    public TimeSpan Warmup { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan CpuPhase { get; set; } = TimeSpan.FromSeconds(8);
    public TimeSpan MemoryPhase { get; set; } = TimeSpan.FromSeconds(3);
    public TimeSpan LatencyPhase { get; set; } = TimeSpan.FromSeconds(3);
    /// <summary>Memory buffer size; 0 = a quarter of the free memory, between 256 MB and 1 GB.</summary>
    public long MemoryBytes { get; set; }
    /// <summary>Latency buffer size; 0 = 256 MB (far larger than any L3 cache).</summary>
    public long LatencyBytes { get; set; }
    public int Threads { get; set; } = Environment.ProcessorCount;

    public static double Score(double unitsPerSecond) => unitsPerSecond / ReferenceUnitsPerSecond * 1000;

    /// <summary>Benchmark units per second on <paramref name="threads"/> threads.</summary>
    public double CpuRate(int threads, CancellationToken cancellation) {
      long units = 0;
      bool measuring = false;
      var watch = new Stopwatch();
      using var start = new Barrier(threads + 1);
      var workers = new Thread[threads];
      long stopAt = 0;
      for (int t = 0; t < threads; t++) {
        ulong seed = 0xC0FFEE + (ulong)t * 0x9E3779B97F4A7C15UL;
        workers[t] = new Thread(() => {
          ulong[] buffer = new ulong[CpuKernels.BenchmarkWords];
          ulong s = seed;
          start.SignalAndWait();
          while (!cancellation.IsCancellationRequested) {
            CpuKernels.RunBenchmarkUnit(CpuKernels.SplitMix(ref s), buffer);
            if (Volatile.Read(ref measuring))
              Interlocked.Increment(ref units);
            if (Environment.TickCount64 >= Volatile.Read(ref stopAt))
              break;
          }
        }) { IsBackground = true, Name = "Benchmark CPU" };
        workers[t].Start();
      }
      Volatile.Write(ref stopAt, Environment.TickCount64 + (long)(Warmup + CpuPhase).TotalMilliseconds + 1000);
      start.SignalAndWait();
      Sleep(Warmup, cancellation);
      Interlocked.Exchange(ref units, 0);
      Volatile.Write(ref measuring, true);
      watch.Start();
      Sleep(CpuPhase, cancellation);
      long counted = Interlocked.Read(ref units);
      double seconds = watch.Elapsed.TotalSeconds;
      Volatile.Write(ref stopAt, 0);
      foreach (Thread w in workers)
        w.Join();
      return seconds > 0 ? counted / seconds : 0;
    }

    private static void Sleep(TimeSpan time, CancellationToken cancellation) {
      cancellation.WaitHandle.WaitOne(time);
    }

    /// <summary>Read, write and copy bandwidth in GB/s (10^9 bytes; copy counts each byte copied once).</summary>
    public unsafe (double Read, double Write, double Copy) MemoryBandwidth(CancellationToken cancellation) {
      long bytes = MemoryBytes;
      if (bytes <= 0) {
        long available = PhysicalMemory.Read().Available;
        bytes = Math.Max(256L << 20, Math.Min(1L << 30, available / 4));
      }
      int threads = Math.Max(1, Threads);
      long slice = (bytes / threads) & ~4095L;
      if (slice < 8192)
        return (double.NaN, double.NaN, double.NaN);
      bytes = slice * threads;
      byte* buffer = (byte*)NativeMemory.AlignedAlloc((nuint)bytes, 4096);
      try {
        new Span<byte>(buffer, (int)Math.Min(int.MaxValue, bytes)).Clear();
        for (long done = int.MaxValue; done < bytes; done += int.MaxValue)
          new Span<byte>(buffer + done, (int)Math.Min(int.MaxValue, bytes - done)).Clear();
        double read = Parallel(threads, slice, cancellation, (p, n) => ReadSum(buffer + p, n));
        double write = Parallel(threads, slice, cancellation, (p, n) => Write(buffer + p, n));
        double copy = Parallel(threads, slice / 2, cancellation, (p, n) => {
          long half = slice / 2;
          long start = p / half * slice;
          Buffer.MemoryCopy(buffer + start, buffer + start + half, half, n);
        });
        return (read, write, copy);
      } finally {
        NativeMemory.AlignedFree(buffer);
      }
    }

    /// <summary>Runs <paramref name="body"/> on every slice, again and again for <see cref="MemoryPhase"/>; returns GB/s.</summary>
    private double Parallel(int threads, long slice, CancellationToken cancellation, Action<long, long> body) {
      long passes = 0;
      long stopAt = 0;
      var watch = new Stopwatch();
      // The measuring time is set while every thread still waits at the
      // second gate. Set after it, by this thread, it came too late for the
      // worker that opened the gate: that one runs straight on, found no
      // time set and left without a single pass (0 GB/s with one thread,
      // too little with many).
      using var start = new Barrier(threads + 1, gate => {
        if (gate.CurrentPhaseNumber == 1) {
          watch.Start();
          Volatile.Write(ref stopAt, Environment.TickCount64 + (long)MemoryPhase.TotalMilliseconds);
        }
      });
      var workers = new Thread[threads];
      for (int t = 0; t < threads; t++) {
        long offset = slice * t;
        workers[t] = new Thread(() => {
          start.SignalAndWait();
          body(offset, slice);   // warm-up pass
          start.SignalAndWait();
          while (Environment.TickCount64 < Volatile.Read(ref stopAt) && !cancellation.IsCancellationRequested) {
            body(offset, slice);
            Interlocked.Increment(ref passes);
          }
        }) { IsBackground = true, Name = "Benchmark memory" };
        workers[t].Start();
      }
      start.SignalAndWait();
      start.SignalAndWait();
      foreach (Thread w in workers)
        w.Join();
      double seconds = watch.Elapsed.TotalSeconds;
      return seconds > 0 ? passes * (double)slice / seconds / 1e9 : double.NaN;
    }

    private static unsafe void ReadSum(byte* p, long n) {
      if (Avx2.IsSupported) {
        Vector256<ulong> a = Vector256<ulong>.Zero, b = a, c = a, d = a;
        for (long i = 0; i + 128 <= n; i += 128) {
          a = Avx2.Xor(a, Avx.LoadAlignedVector256((ulong*)(p + i)));
          b = Avx2.Xor(b, Avx.LoadAlignedVector256((ulong*)(p + i + 32)));
          c = Avx2.Xor(c, Avx.LoadAlignedVector256((ulong*)(p + i + 64)));
          d = Avx2.Xor(d, Avx.LoadAlignedVector256((ulong*)(p + i + 96)));
        }
        Sink = (a ^ b ^ c ^ d).GetElement(0);
      } else {
        ulong x = 0;
        for (long i = 0; i + 8 <= n; i += 8)
          x ^= *(ulong*)(p + i);
        Sink = x;
      }
    }

    private static unsafe void Write(byte* p, long n) {
      if (Avx.IsSupported) {
        Vector256<byte> v = Vector256.Create((byte)0x5A);
        for (long i = 0; i + 128 <= n; i += 128) {
          Avx.StoreAlignedNonTemporal(p + i, v);
          Avx.StoreAlignedNonTemporal(p + i + 32, v);
          Avx.StoreAlignedNonTemporal(p + i + 64, v);
          Avx.StoreAlignedNonTemporal(p + i + 96, v);
        }
        Sse.StoreFence();
      } else {
        for (long done = 0; done < n; done += int.MaxValue)
          new Span<byte>(p + done, (int)Math.Min(int.MaxValue, n - done)).Fill(0x5A);
      }
    }

    internal static ulong Sink;

    /// <summary>
    /// Average memory latency in nanoseconds: a chain of dependent loads
    /// through one random cycle over every 64-byte line of a buffer much
    /// larger than the caches. It includes the page-table walks a random
    /// access over this much memory needs with normal 4 KiB pages.
    /// </summary>
    public unsafe double MemoryLatency(CancellationToken cancellation) {
      long bytes = LatencyBytes > 0 ? LatencyBytes : 256L << 20;
      int lines = (int)(bytes / 64);
      if (lines < 16)
        return double.NaN;
      byte* buffer = (byte*)NativeMemory.AlignedAlloc((nuint)bytes, 4096);
      try {
        BuildCycle(buffer, lines, 0x1234567);
        void* p = buffer;
        // Warm up: once around.
        for (int i = 0; i < lines && !cancellation.IsCancellationRequested; i++)
          p = *(void**)p;
        long steps = 0;
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < LatencyPhase && !cancellation.IsCancellationRequested) {
          for (int i = 0; i < 1 << 18; i++)
            p = *(void**)p;
          steps += 1 << 18;
        }
        double seconds = watch.Elapsed.TotalSeconds;
        Sink = (ulong)p;
        return steps > 0 ? seconds * 1e9 / steps : double.NaN;
      } finally {
        NativeMemory.AlignedFree(buffer);
      }
    }

    /// <summary>Links every line into one random cycle (Sattolo's algorithm): line k's first word points at the next line.</summary>
    internal static unsafe void BuildCycle(byte* buffer, int lines, ulong seed) {
      int[] order = new int[lines];
      for (int i = 0; i < lines; i++)
        order[i] = i;
      ulong s = seed;
      for (int i = lines - 1; i > 0; i--) {
        int j = (int)(CpuKernels.SplitMix(ref s) % (ulong)i);
        (order[i], order[j]) = (order[j], order[i]);
      }
      for (int i = 0; i < lines; i++) {
        byte* from = buffer + 64L * order[i];
        byte* to = buffer + 64L * order[(i + 1) % lines];
        *(void**)from = to;
      }
    }

    /// <summary>The whole benchmark. <paramref name="gpu"/> measures GFLOPS (null to skip).</summary>
    public BenchmarkResult Run(IProgress<string>? progress, CancellationToken cancellation, Func<(double? Gflops, string? Name)>? gpu,
      string cpuName, string appVersion) {
      progress?.Report(Tr("Processor, one thread"));
      double single = Score(CpuRate(1, cancellation));
      cancellation.ThrowIfCancellationRequested();
      progress?.Report(TrN(Threads, "Processor, all {0} threads", "Processor, all {0} threads"));
      double multi = Score(CpuRate(Threads, cancellation));
      cancellation.ThrowIfCancellationRequested();
      progress?.Report(Tr("Memory bandwidth"));
      (double read, double write, double copy) = MemoryBandwidth(cancellation);
      cancellation.ThrowIfCancellationRequested();
      progress?.Report(Tr("Memory latency"));
      double latency = MemoryLatency(cancellation);
      cancellation.ThrowIfCancellationRequested();
      double? gflops = null;
      string? gpuName = null;
      if (gpu != null) {
        progress?.Report(Tr("Graphics card compute"));
        (gflops, gpuName) = gpu();
      }
      cancellation.ThrowIfCancellationRequested();
      return new BenchmarkResult {
        TimeUtc = DateTime.UtcNow,
        AppVersion = appVersion,
        CpuName = cpuName,
        Threads = Threads,
        CpuSingleThreadScore = Math.Round(single),
        CpuMultiThreadScore = Math.Round(multi),
        MemoryReadGBps = Math.Round(read, 2),
        MemoryWriteGBps = Math.Round(write, 2),
        MemoryCopyGBps = Math.Round(copy, 2),
        MemoryLatencyNanoseconds = Math.Round(latency, 1),
        GpuGflops = gflops.HasValue ? Math.Round(gflops.Value) : null,
        GpuName = gpuName
      };
    }
  }

  /// <summary>
  /// benchmarks.json in the data folder: every benchmark and storage
  /// benchmark run on this PC, oldest first, so the page can say "your
  /// processor score dropped 8 % since March". Thread-safe.
  /// </summary>
  internal sealed class BenchmarkStore {

    public const string FormatName = "ohm-benchmarks";
    public const int FormatVersion = 1;
    public const int MaxEntries = 1000;

    private readonly object sync = new object();
    private readonly List<BenchmarkResult> benchmarks = new List<BenchmarkResult>();
    private readonly List<DriveBenchmarkResult> drives = new List<DriveBenchmarkResult>();

    public BenchmarkStore(string path) {
      FilePath = path;
      Data? loaded = HealthFile.Read(path, "benchmark history", Parse, out string? problem);
      LoadProblem = problem;
      if (loaded != null) {
        benchmarks.AddRange(loaded.Benchmarks);
        drives.AddRange(loaded.Drives);
      }
    }

    public string FilePath { get; }
    public string? LoadProblem { get; }

    public IReadOnlyList<BenchmarkResult> Benchmarks {
      get { lock (sync) return benchmarks.ToArray(); }
    }

    public IReadOnlyList<DriveBenchmarkResult> Drives {
      get { lock (sync) return drives.ToArray(); }
    }

    public void Add(BenchmarkResult result) {
      lock (sync) {
        benchmarks.Add(result);
        if (benchmarks.Count > MaxEntries)
          benchmarks.RemoveAt(0);
        Save();
      }
    }

    public void Add(DriveBenchmarkResult result) {
      lock (sync) {
        drives.Add(result);
        if (drives.Count > MaxEntries)
          drives.RemoveAt(0);
        Save();
      }
    }

    private void Save() {
      try {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath) ?? ".");
        HealthFile.Write(FilePath, Serialize(benchmarks, drives));
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        // The result is still returned and shown; only the history misses it.
      }
    }

    internal sealed class Data {
      public readonly List<BenchmarkResult> Benchmarks = new List<BenchmarkResult>();
      public readonly List<DriveBenchmarkResult> Drives = new List<DriveBenchmarkResult>();
    }

    internal static byte[] Serialize(IReadOnlyList<BenchmarkResult> benchmarks, IReadOnlyList<DriveBenchmarkResult> drives) {
      var stream = new MemoryStream();
      using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true })) {
        w.WriteStartObject();
        w.WriteString("format", FormatName);
        w.WriteNumber("version", FormatVersion);
        w.WriteStartArray("benchmarks");
        foreach (BenchmarkResult b in benchmarks) {
          w.WriteStartObject();
          w.WriteString("time", HealthFile.Utc(b.TimeUtc));
          w.WriteString("appVersion", b.AppVersion);
          w.WriteString("cpu", b.CpuName);
          w.WriteNumber("threads", b.Threads);
          HealthFile.WriteNumber(w, "cpuSingle", b.CpuSingleThreadScore, 1);
          HealthFile.WriteNumber(w, "cpuMulti", b.CpuMultiThreadScore, 1);
          HealthFile.WriteNumber(w, "memoryRead", b.MemoryReadGBps, 2);
          HealthFile.WriteNumber(w, "memoryWrite", b.MemoryWriteGBps, 2);
          HealthFile.WriteNumber(w, "memoryCopy", b.MemoryCopyGBps, 2);
          HealthFile.WriteNumber(w, "memoryLatency", b.MemoryLatencyNanoseconds, 1);
          if (b.GpuGflops.HasValue)
            HealthFile.WriteNumber(w, "gpuGflops", b.GpuGflops.Value, 0);
          if (b.GpuName != null)
            w.WriteString("gpu", b.GpuName);
          w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("drives");
        foreach (DriveBenchmarkResult d in drives) {
          w.WriteStartObject();
          w.WriteString("time", HealthFile.Utc(d.TimeUtc));
          w.WriteString("drive", d.DriveName);
          w.WriteString("volume", d.Volume);
          w.WriteNumber("fileBytes", d.TestFileBytes);
          HealthFile.WriteNumber(w, "seqRead", d.SequentialReadMBps, 1);
          HealthFile.WriteNumber(w, "seqWrite", d.SequentialWriteMBps, 1);
          HealthFile.WriteNumber(w, "q32Read", d.Random4kQ32ReadMBps, 2);
          HealthFile.WriteNumber(w, "q32Write", d.Random4kQ32WriteMBps, 2);
          HealthFile.WriteNumber(w, "q1Read", d.Random4kQ1ReadMBps, 2);
          HealthFile.WriteNumber(w, "q1Write", d.Random4kQ1WriteMBps, 2);
          HealthFile.WriteNumber(w, "q32ReadIops", d.Random4kQ32ReadIops, 0);
          HealthFile.WriteNumber(w, "q32WriteIops", d.Random4kQ32WriteIops, 0);
          HealthFile.WriteNumber(w, "q1ReadIops", d.Random4kQ1ReadIops, 0);
          HealthFile.WriteNumber(w, "q1WriteIops", d.Random4kQ1WriteIops, 0);
          HealthFile.WriteNumber(w, "q1ReadLatency", d.Random4kQ1ReadLatencyMicroseconds, 1);
          HealthFile.WriteNumber(w, "q1WriteLatency", d.Random4kQ1WriteLatencyMicroseconds, 1);
          if (d.Problem != null)
            w.WriteString("problem", d.Problem);
          w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
      }
      return stream.ToArray();
    }

    internal static Data Parse(byte[] bytes) {
      return HealthFile.Parse(bytes, FormatName, FormatVersion, (root, version) => {
        var data = new Data();
        if (root.TryGetProperty("benchmarks", out JsonElement list) && list.ValueKind == JsonValueKind.Array) {
          foreach (JsonElement e in list.EnumerateArray()) {
            double gpu = HealthFile.ReadDouble(e, "gpuGflops");
            data.Benchmarks.Add(new BenchmarkResult {
              TimeUtc = HealthFile.ReadUtc(e, "time") ?? DateTime.MinValue,
              AppVersion = HealthFile.ReadString(e, "appVersion") ?? "",
              CpuName = HealthFile.ReadString(e, "cpu") ?? "",
              Threads = HealthFile.ReadInt(e, "threads"),
              CpuSingleThreadScore = HealthFile.ReadDouble(e, "cpuSingle"),
              CpuMultiThreadScore = HealthFile.ReadDouble(e, "cpuMulti"),
              MemoryReadGBps = HealthFile.ReadDouble(e, "memoryRead"),
              MemoryWriteGBps = HealthFile.ReadDouble(e, "memoryWrite"),
              MemoryCopyGBps = HealthFile.ReadDouble(e, "memoryCopy"),
              MemoryLatencyNanoseconds = HealthFile.ReadDouble(e, "memoryLatency"),
              GpuGflops = double.IsNaN(gpu) ? null : gpu,
              GpuName = HealthFile.ReadString(e, "gpu")
            });
          }
        }
        if (root.TryGetProperty("drives", out list) && list.ValueKind == JsonValueKind.Array) {
          foreach (JsonElement e in list.EnumerateArray()) {
            data.Drives.Add(new DriveBenchmarkResult {
              TimeUtc = HealthFile.ReadUtc(e, "time") ?? DateTime.MinValue,
              DriveName = HealthFile.ReadString(e, "drive") ?? "",
              Volume = HealthFile.ReadString(e, "volume") ?? "",
              TestFileBytes = e.TryGetProperty("fileBytes", out JsonElement fb) && fb.TryGetInt64(out long n) ? n : 0,
              SequentialReadMBps = HealthFile.ReadDouble(e, "seqRead"),
              SequentialWriteMBps = HealthFile.ReadDouble(e, "seqWrite"),
              Random4kQ32ReadMBps = HealthFile.ReadDouble(e, "q32Read"),
              Random4kQ32WriteMBps = HealthFile.ReadDouble(e, "q32Write"),
              Random4kQ1ReadMBps = HealthFile.ReadDouble(e, "q1Read"),
              Random4kQ1WriteMBps = HealthFile.ReadDouble(e, "q1Write"),
              Random4kQ32ReadIops = HealthFile.ReadDouble(e, "q32ReadIops"),
              Random4kQ32WriteIops = HealthFile.ReadDouble(e, "q32WriteIops"),
              Random4kQ1ReadIops = HealthFile.ReadDouble(e, "q1ReadIops"),
              Random4kQ1WriteIops = HealthFile.ReadDouble(e, "q1WriteIops"),
              Random4kQ1ReadLatencyMicroseconds = HealthFile.ReadDouble(e, "q1ReadLatency"),
              Random4kQ1WriteLatencyMicroseconds = HealthFile.ReadDouble(e, "q1WriteLatency"),
              Problem = HealthFile.ReadString(e, "problem")
            });
          }
        }
        return data;
      });
    }
  }
}
