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
    /// <summary>Stop when a processor reaches this (°C); null = TjMax + 1 (above TjMax, held 5 s), or 95 when TjMax is unknown.</summary>
    public double? CpuTemperatureLimit { get; init; }
    /// <summary>Stop when the graphics card (core or hot spot) reaches this (°C); null = 90 core / 105 hot spot.</summary>
    public double? GpuTemperatureLimit { get; init; }

    // ---- added by the engine ----

    /// <summary>Core cycling: seconds on each core; null = Duration / cores, at least 10 s. The run cycles round again until Duration ends.</summary>
    public int? CoreCycleSeconds { get; init; }
    /// <summary>Core cycling: load both hardware threads of a core (SMT) instead of one; one thread reaches the highest boost.</summary>
    public bool CoreCycleBothThreads { get; init; }
    /// <summary>The graphics card's hot spot limit (°C); null = <see cref="GpuTemperatureLimit"/> + 15, or 105.</summary>
    public double? GpuHotSpotLimit { get; init; }
    /// <summary>
    /// GPU test: the share of the time the card works, 0.2–1, with pauses
    /// between dispatches; null = all the time. The fan curve tuner's
    /// moderate load uses a part of it, for steady heat below the maximum.
    /// </summary>
    public double? GpuLoadShare { get; init; }
  }

  /// <summary>Where one core stands in a processor test.</summary>
  public enum StressCoreState {
    /// <summary>Not loaded yet (core cycling) or not part of the test.</summary>
    Untested,
    /// <summary>Under load now.</summary>
    Testing,
    /// <summary>Loaded with no wrong result so far.</summary>
    Passed,
    /// <summary>Gave at least one wrong result.</summary>
    Failed
  }

  /// <summary>One physical core's result in a processor test (core cycling shows these as a grid).</summary>
  public sealed class StressCoreResult {
    /// <summary>0-based core index; <see cref="StressEvent.Core"/> uses the same numbers.</summary>
    public int Core { get; init; }
    /// <summary>"P-Core #3", "E-Core #1" or "CPU Core #5", like the sensor names.</summary>
    public string Label { get; init; } = "";
    /// <summary>"P", "E", or "" on a processor with one kind of core.</summary>
    public string Type { get; init; } = "";
    /// <summary>The operating system's logical processor numbers of this core.</summary>
    public IReadOnlyList<int> LogicalProcessors { get; init; } = Array.Empty<int>();
    public StressCoreState State { get; init; }
    public int Errors { get; init; }
    /// <summary>Time this core has been under load.</summary>
    public TimeSpan Tested { get; init; }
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
    /// <remarks>The engine sets the physical core index (as in <see cref="StressCoreResult.Core"/>); the logical processor is in <see cref="LogicalProcessor"/>.</remarks>
    public int? Core { get; }
    /// <summary>The operating system's logical processor number, when known.</summary>
    public int? LogicalProcessor { get; init; }
    /// <summary>Whether <see cref="Message"/> already names the core, so a page need not put its label in front.</summary>
    public bool NamesCore { get; init; }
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
    /// <summary>Core cycling: the core under test now (0-based physical core, the index into <see cref="StressService.Cores"/>).</summary>
    public int? CurrentCore { get; init; }
    public IReadOnlyList<StressSeries> Series { get; init; } = Array.Empty<StressSeries>();
    public IReadOnlyList<StressEvent> Events { get; init; } = Array.Empty<StressEvent>();
    /// <summary>A sentence for the page, for example "Stopped: the processor reached 100 °C".</summary>
    public string? Message { get; init; }

    // ---- added by the engine ----

    /// <summary>"preparing" (computing references, allocating memory, compiling the shader), "running", "finishing" or "done".</summary>
    public string Phase { get; init; } = "";
    /// <summary>Per-core results of a processor test (Cpu, CpuCoreCycle, Power); empty otherwise.</summary>
    public IReadOnlyList<StressCoreResult> CoreResults { get; init; } = Array.Empty<StressCoreResult>();
    /// <summary>Verified work per second of the processor part and the graphics part (Power shows both).</summary>
    public double CpuThroughput { get; init; }
    public double GpuThroughput { get; init; }
    /// <summary>What the test runs: "AVX2 + FMA3 · 28 threads", "12.0 GB in 48 blocks", "NVIDIA GeForce RTX 3070 · 6.1 GB video memory".</summary>
    public string? Detail { get; init; }
    /// <summary>When the run ended (UTC); null while it runs.</summary>
    public DateTime? EndedUtc { get; init; }
    /// <summary>The certificate a passed 30/60-minute run produced.</summary>
    public StressCertificate? Certificate { get; init; }

    /// <summary>Core cycling: the cores already done (passed or failed), 0-based physical indices like <see cref="CurrentCore"/>.</summary>
    public IReadOnlyList<int> TestedCores {
      get {
        var list = new List<int>();
        foreach (StressCoreResult c in CoreResults)
          if (c.State == StressCoreState.Passed || c.State == StressCoreState.Failed)
            list.Add(c.Core);
        return list;
      }
    }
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

    // ---- added by the engine ----

    /// <summary>IOPS for random 4 KiB at queue depth 32 and 1.</summary>
    public double Random4kQ32ReadIops { get; init; }
    public double Random4kQ32WriteIops { get; init; }
    public double Random4kQ1ReadIops { get; init; }
    public double Random4kQ1WriteIops { get; init; }
    /// <summary>Write latency at queue depth 1, µs.</summary>
    public double Random4kQ1WriteLatencyMicroseconds { get; init; }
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

    // ---- added by the engine ----

    /// <summary>The processor's name, so a history across upgrades is not mixed up.</summary>
    public string CpuName { get; init; } = "";
    /// <summary>The graphics card measured for <see cref="GpuGflops"/>.</summary>
    public string? GpuName { get; init; }
    /// <summary>Threads the multi-thread score used.</summary>
    public int Threads { get; init; }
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

    // ---- added by the engine ----

    /// <summary>Where the JSON copy was saved (the file <see cref="StressService.VerifyCertificate"/> checks).</summary>
    public string? JsonPath { get; init; }
    /// <summary>Seconds between two values of <see cref="Series"/> (a certificate keeps at most 360 points per series).</summary>
    public int SeriesStepSeconds { get; init; } = 1;
    /// <summary>"Passed" in words, for example "No errors in 60 min. No Windows hardware errors."</summary>
    public string Summary { get; init; } = "";
    /// <summary>
    /// Issued while the test method had not yet caught a real fault (see
    /// <see cref="StressCertificates.MethodIsExperimental"/>). Part of the
    /// checked data; certificates from 1.1.2 and earlier do not have it.
    /// </summary>
    public bool Experimental { get; init; }
  }

  /// <summary>
  /// One finished stability run in the history (every outcome, not only
  /// certificates), with a snapshot of the BIOS and memory speed so a change
  /// like "failed after the XMP change" or "stable since BIOS F10" shows.
  /// </summary>
  public sealed class StressRunRecord {
    public DateTime StartedUtc { get; init; }
    public StressKind Kind { get; init; }
    public StressIntensity Intensity { get; init; }
    public TimeSpan PlannedDuration { get; init; }
    /// <summary>Time under load until the run ended.</summary>
    public TimeSpan ActualDuration { get; init; }
    public StressOutcome Outcome { get; init; }
    /// <summary>The run's closing sentence, for example "Stopped: the processor reached 96 °C".</summary>
    public string? Message { get; init; }
    public int Errors { get; init; }
    public int WheaErrors { get; init; }
    /// <summary>Short descriptions of the Windows hardware error records (at most 10).</summary>
    public IReadOnlyList<string> WheaDetails { get; init; } = Array.Empty<string>();
    /// <summary>Labels of the cores that gave wrong results ("P-Core #3").</summary>
    public IReadOnlyList<string> FailedCores { get; init; } = Array.Empty<string>();
    /// <summary>The first memory error in words ("Memory error at 1,234.5 MiB …"), for memory and video memory tests.</summary>
    public string? FirstMemoryError { get; init; }
    public double? CpuTemperatureMax { get; init; }
    public double? GpuTemperatureMax { get; init; }
    public double? CpuPowerMax { get; init; }
    public double? GpuPowerMax { get; init; }
    public string AppVersion { get; init; } = "";
    public string CpuName { get; init; } = "";
    public string? GpuName { get; init; }
    /// <summary>"F10" or "American Megatrends 1.2", when the board reports it.</summary>
    public string? BiosVersion { get; init; }
    /// <summary>"3200 MT/s" (configured speed), when known.</summary>
    public string? MemorySpeed { get; init; }
    /// <summary>The certificate this run produced, if any.</summary>
    public string? CertificateId { get; init; }
  }

  // StressService (the engine) is in StressService.cs.
}
