/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace OpenHardwareMonitor.Hardware.Stress {

  // CONTRACT between the stress/benchmark engine and the user interface (the
  // Test page). The engine implements StressService; the UI only uses what is
  // declared here. Add members freely; do not rename or remove one without
  // updating both sides.

  /// <summary>What a stability test loads.</summary>
  public enum StressKind {
    /// <summary>Every logical processor with verified math (AVX2/AVX-512 FMA where available).</summary>
    Cpu,
    /// <summary>One core at a time, cycling, to find a single unstable core (for undervolting and Curve Optimizer).</summary>
    CpuCoreCycle,
    /// <summary>Most of the free memory with verified patterns.</summary>
    Memory,
    /// <summary>The graphics card through a Direct3D 11 compute shader, results and video memory verified.</summary>
    Gpu,
    /// <summary>Processor and graphics card together: the most power, for the power supply and cooling.</summary>
    Power
  }

  /// <summary>How hard a CPU test pushes.</summary>
  public enum StressIntensity {
    /// <summary>Smaller data that fits the caches: highest clocks, catches clock and voltage errors.</summary>
    Small,
    /// <summary>Medium data: the processor and its memory controller.</summary>
    Medium,
    /// <summary>The widest vector instructions on everything: the most heat and power.</summary>
    Extreme
  }

  /// <summary>Why a run ended.</summary>
  public enum StressOutcome {
    Running,
    /// <summary>Ran its full time with no error and nothing over a safety limit.</summary>
    Passed,
    /// <summary>A computation or memory check found a wrong result: the system is not stable.</summary>
    Failed,
    /// <summary>A safety limit stopped it (temperature, a stopped fan, power), before an error.</summary>
    StoppedForSafety,
    /// <summary>The user stopped it.</summary>
    Cancelled,
    /// <summary>The test could not run (no Direct3D 11, not enough memory...).</summary>
    CouldNotRun
  }

  /// <summary>What to run.</summary>
  public sealed class StressOptions {
    public StressKind Kind { get; init; }
    public StressIntensity Intensity { get; init; } = StressIntensity.Medium;
    /// <summary>Total length. Certificates need 30 or 60 minutes.</summary>
    public TimeSpan Duration { get; init; } = TimeSpan.FromMinutes(10);
    /// <summary>Logical processors to use; null = all.</summary>
    public int? Threads { get; init; }
    /// <summary>Memory test: share of the available memory to test, 0.1–0.9.</summary>
    public double MemoryShare { get; init; } = 0.75;
    /// <summary>GPU: which adapter (index into <see cref="StressService.GpuAdapters"/>).</summary>
    public int GpuAdapter { get; init; }
    /// <summary>Stop at the first error (default) or keep counting errors.</summary>
    public bool StopOnError { get; init; } = true;
    /// <summary>Stop when a processor reaches this (°C); null = TjMax − 5 or 95.</summary>
    public double? CpuTemperatureLimit { get; init; }
    /// <summary>Stop when the graphics card (core or hot spot) reaches this (°C); null = 90 core / 105 hot spot.</summary>
    public double? GpuTemperatureLimit { get; init; }
  }

  /// <summary>One reading over time for the live charts and the certificate.</summary>
  public sealed class StressSeries {
    public StressSeries(string id, string label, string unit, IReadOnlyList<float> values) {
      Id = id;
      Label = label;
      Unit = unit;
      Values = values;
    }

    /// <summary>"cpu-temp", "cpu-power", "cpu-clock", "gpu-temp", "gpu-hotspot", "gpu-power", "gpu-clock", "wall-power", "fan", "memory-used"...</summary>
    public string Id { get; }
    public string Label { get; }
    public string Unit { get; }
    /// <summary>One value a second since the start (NaN where unknown).</summary>
    public IReadOnlyList<float> Values { get; }
  }

  /// <summary>A wrong result, a safety stop or a hardware error during a run.</summary>
  public sealed class StressEvent {
    public StressEvent(TimeSpan at, string kind, string message, int? core = null) {
      At = at;
      Kind = kind;
      Message = message;
      Core = core;
    }

    public TimeSpan At { get; }
    /// <summary>"error" (wrong result), "whea" (Windows hardware error), "safety", "throttle", "info".</summary>
    public string Kind { get; }
    public string Message { get; }
    /// <summary>The logical processor or core where an error happened, when known.</summary>
    public int? Core { get; }
  }

  /// <summary>The live state of a run, polled by the page about once a second.</summary>
  public sealed class StressStatus {
    public StressOptions Options { get; init; } = new StressOptions();
    public StressOutcome Outcome { get; init; }
    public DateTime StartedUtc { get; init; }
    public TimeSpan Elapsed { get; init; }
    public double Progress => Options.Duration.TotalSeconds <= 0 ? 0
      : Math.Min(1, Elapsed.TotalSeconds / Options.Duration.TotalSeconds);
    /// <summary>Verified work per second (for example GFLOPS or GB/s), for a live figure.</summary>
    public double Throughput { get; init; }
    public string ThroughputUnit { get; init; } = "";
    public int Errors { get; init; }
    public int WheaErrors { get; init; }
    /// <summary>Core cycling: the core under test now.</summary>
    public int? CurrentCore { get; init; }
    public IReadOnlyList<StressSeries> Series { get; init; } = Array.Empty<StressSeries>();
    public IReadOnlyList<StressEvent> Events { get; init; } = Array.Empty<StressEvent>();
    /// <summary>A sentence for the page, for example "Stopped: the processor reached 100 °C".</summary>
    public string? Message { get; init; }
  }

  /// <summary>A storage speed result, like a disk benchmark.</summary>
  public sealed class DriveBenchmarkResult {
    public string DriveName { get; init; } = "";
    public string Volume { get; init; } = "";
    public DateTime TimeUtc { get; init; }
    public long TestFileBytes { get; init; }
    /// <summary>MB/s (10^6 bytes) for sequential 1 MiB reads/writes at queue depth 8.</summary>
    public double SequentialReadMBps { get; init; }
    public double SequentialWriteMBps { get; init; }
    /// <summary>MB/s and IOPS for random 4 KiB at queue depth 32 and 1.</summary>
    public double Random4kQ32ReadMBps { get; init; }
    public double Random4kQ32WriteMBps { get; init; }
    public double Random4kQ1ReadMBps { get; init; }
    public double Random4kQ1WriteMBps { get; init; }
    public double Random4kQ1ReadLatencyMicroseconds { get; init; }
    public string? Problem { get; init; }
  }

  /// <summary>Quick scores to compare over time (single and all cores, memory).</summary>
  public sealed class BenchmarkResult {
    public DateTime TimeUtc { get; init; }
    public string AppVersion { get; init; } = "";
    public double CpuSingleThreadScore { get; init; }
    public double CpuMultiThreadScore { get; init; }
    public double MemoryReadGBps { get; init; }
    public double MemoryWriteGBps { get; init; }
    public double MemoryCopyGBps { get; init; }
    public double MemoryLatencyNanoseconds { get; init; }
    /// <summary>Optional: GPU compute GFLOPS (FP32).</summary>
    public double? GpuGflops { get; init; }
  }

  /// <summary>A passed stability run of 30 or 60 minutes, kept as a certificate.</summary>
  public sealed class StressCertificate {
    public string Id { get; init; } = "";
    public DateTime IssuedUtc { get; init; }
    public string AppVersion { get; init; } = "";
    public StressKind Kind { get; init; }
    public StressIntensity Intensity { get; init; }
    public TimeSpan Duration { get; init; }
    /// <summary>"Intel Core i7-14700KF", "NVIDIA GeForce RTX 3070", memory, board and BIOS, Windows.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> System { get; init; } = Array.Empty<KeyValuePair<string, string>>();
    /// <summary>Peaks and averages: "CPU package max 88 °C", "CPU power avg 212 W"...</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Results { get; init; } = Array.Empty<KeyValuePair<string, string>>();
    /// <summary>Throttling seen during the run, in words; empty when none.</summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
    public IReadOnlyList<StressSeries> Series { get; init; } = Array.Empty<StressSeries>();
    /// <summary>SHA-256 over the canonical content: shows whether the file was edited (not a proof of who made it).</summary>
    public string Checksum { get; init; } = "";
    /// <summary>Where the HTML and PNG copies were saved.</summary>
    public string? HtmlPath { get; init; }
    public string? ImagePath { get; init; }
  }

  /// <summary>
  /// Stability tests, benchmarks and certificates. CONTRACT STUB: the engine
  /// replaces the bodies. One run at a time. Everything may be called from
  /// any thread; events are raised on a worker thread.
  /// </summary>
  public sealed class StressService : IDisposable {

    public const string CertificatesFolder = "Certificates";
    public const string HistoryFileName = "benchmarks.json";

    public StressService(IComputer computer, ISettings settings, string dataDirectory) {
      DataDirectory = dataDirectory;
    }

    public string DataDirectory { get; }

    /// <summary>Instruction sets the CPU test will use, for example "AVX2 + FMA3" or "AVX-512".</summary>
    public string CpuInstructionSet => "";

    /// <summary>Graphics adapters a GPU test can use (name, video memory bytes).</summary>
    public IReadOnlyList<(string Name, long VideoMemoryBytes)> GpuAdapters => Array.Empty<(string, long)>();

    /// <summary>Fixed drives a storage benchmark can use (volume like "C:\", label, free bytes).</summary>
    public IReadOnlyList<(string Volume, string Label, long FreeBytes)> BenchmarkVolumes =>
      Array.Empty<(string, string, long)>();

    public bool IsRunning => false;

    /// <summary>Null when nothing ran since start.</summary>
    public StressStatus? Status => null;

    /// <summary>Raised when a run ends (any outcome); a passed 30/60-minute run carries its certificate.</summary>
#pragma warning disable CS0067 // the stub never raises it
    public event EventHandler<StressCertificate?>? Finished;
#pragma warning restore CS0067

    /// <summary>Starts a stability test; throws InvalidOperationException while another runs.</summary>
    public void Start(StressOptions options) {
      throw new NotSupportedException("The stress engine is not built yet.");
    }

    /// <summary>Stops the running test; the outcome becomes Cancelled.</summary>
    public void Stop() {
    }

    /// <summary>A quick benchmark of about a minute: CPU single/multi, memory bandwidth and latency.</summary>
    public Task<BenchmarkResult> RunBenchmarkAsync(IProgress<string>? progress, CancellationToken cancellation) {
      return Task.FromException<BenchmarkResult>(new NotSupportedException());
    }

    /// <summary>A storage benchmark with a temporary test file on <paramref name="volume"/> (deleted afterwards).</summary>
    public Task<DriveBenchmarkResult> RunDriveBenchmarkAsync(string volume, long testFileBytes,
      IProgress<string>? progress, CancellationToken cancellation) {
      return Task.FromException<DriveBenchmarkResult>(new NotSupportedException());
    }

    /// <summary>Past benchmarks, oldest first.</summary>
    public IReadOnlyList<BenchmarkResult> BenchmarkHistory => Array.Empty<BenchmarkResult>();
    public IReadOnlyList<DriveBenchmarkResult> DriveBenchmarkHistory => Array.Empty<DriveBenchmarkResult>();

    /// <summary>Certificates issued on this PC, newest first.</summary>
    public IReadOnlyList<StressCertificate> Certificates => Array.Empty<StressCertificate>();

    /// <summary>Checks a certificate file's checksum: true when unchanged.</summary>
    public static bool VerifyCertificate(string path) {
      return false;
    }

    public void Dispose() {
    }
  }
}
