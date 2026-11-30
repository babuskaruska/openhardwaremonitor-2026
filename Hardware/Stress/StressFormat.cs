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
using System.IO;
using System.Text;
using System.Text.Json;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>
  /// The stress tests as JSON for GET /api/v1/stress, and as Markdown for
  /// the Export for AI: the run in progress or the last one, the latest
  /// benchmark and storage benchmark, recent runs and certificates. No
  /// file paths are included.
  /// </summary>
  public static class StressFormat {

    public static byte[] ToUtf8Bytes(StressService service) {
      using IDisposable english = Translations.Scope(Catalog.English);
      var stream = new MemoryStream();
      using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true })) {
        w.WriteStartObject();
        w.WriteString("format", "ohm-stress-status");
        w.WriteNumber("version", 1);
        w.WriteBoolean("running", service.IsRunning);
        w.WriteString("cpuInstructionSet", service.CpuInstructionSet);
        StressStatus? s = service.Status;
        if (s != null) {
          w.WriteStartObject("status");
          w.WriteString("kind", s.Options.Kind.ToString());
          w.WriteString("intensity", s.Options.Intensity.ToString());
          w.WriteString("outcome", s.Outcome.ToString());
          w.WriteString("phase", s.Phase);
          w.WriteString("started", HealthFile.Utc(s.StartedUtc));
          w.WriteNumber("elapsedSeconds", Math.Round(s.Elapsed.TotalSeconds));
          w.WriteNumber("durationSeconds", Math.Round(s.Options.Duration.TotalSeconds));
          w.WriteNumber("progress", Math.Round(s.Progress, 4));
          HealthFile.WriteNumber(w, "throughput", s.Throughput, 1);
          w.WriteString("throughputUnit", s.ThroughputUnit);
          w.WriteNumber("errors", s.Errors);
          w.WriteNumber("wheaErrors", s.WheaErrors);
          if (s.CurrentCore.HasValue)
            w.WriteNumber("currentCore", s.CurrentCore.Value);
          if (s.Message != null)
            w.WriteString("message", s.Message);
          if (s.Detail != null)
            w.WriteString("detail", s.Detail);
          w.WriteStartObject("latest");
          foreach (StressSeries series in s.Series) {
            float last = series.Values.Count > 0 ? series.Values[series.Values.Count - 1] : float.NaN;
            HealthFile.WriteNumber(w, series.Id, last, 1);
          }
          w.WriteEndObject();
          if (s.CoreResults.Count > 0) {
            w.WriteStartArray("cores");
            foreach (StressCoreResult c in s.CoreResults) {
              w.WriteStartObject();
              w.WriteString("label", c.Label);
              w.WriteString("state", c.State.ToString());
              w.WriteNumber("errors", c.Errors);
              w.WriteNumber("testedSeconds", Math.Round(c.Tested.TotalSeconds));
              w.WriteEndObject();
            }
            w.WriteEndArray();
          }
          w.WriteStartArray("events");
          IReadOnlyList<StressEvent> events = s.Events;
          for (int i = Math.Max(0, events.Count - 20); i < events.Count; i++) {
            w.WriteStartObject();
            w.WriteNumber("atSeconds", Math.Round(events[i].At.TotalSeconds));
            w.WriteString("kind", events[i].Kind);
            w.WriteString("message", events[i].Message);
            w.WriteEndObject();
          }
          w.WriteEndArray();
          w.WriteEndObject();
        }
        IReadOnlyList<BenchmarkResult> benchmarks = service.BenchmarkHistory;
        if (benchmarks.Count > 0) {
          BenchmarkResult b = benchmarks[benchmarks.Count - 1];
          w.WriteStartObject("lastBenchmark");
          w.WriteString("time", HealthFile.Utc(b.TimeUtc));
          HealthFile.WriteNumber(w, "cpuSingleThread", b.CpuSingleThreadScore, 0);
          HealthFile.WriteNumber(w, "cpuMultiThread", b.CpuMultiThreadScore, 0);
          HealthFile.WriteNumber(w, "memoryReadGBps", b.MemoryReadGBps, 2);
          HealthFile.WriteNumber(w, "memoryWriteGBps", b.MemoryWriteGBps, 2);
          HealthFile.WriteNumber(w, "memoryCopyGBps", b.MemoryCopyGBps, 2);
          HealthFile.WriteNumber(w, "memoryLatencyNs", b.MemoryLatencyNanoseconds, 1);
          if (b.GpuGflops.HasValue)
            HealthFile.WriteNumber(w, "gpuGflops", b.GpuGflops.Value, 0);
          w.WriteEndObject();
        }
        IReadOnlyList<DriveBenchmarkResult> drives = service.DriveBenchmarkHistory;
        if (drives.Count > 0) {
          DriveBenchmarkResult d = drives[drives.Count - 1];
          w.WriteStartObject("lastDriveBenchmark");
          w.WriteString("time", HealthFile.Utc(d.TimeUtc));
          w.WriteString("drive", d.DriveName);
          w.WriteString("volume", d.Volume);
          HealthFile.WriteNumber(w, "sequentialReadMBps", d.SequentialReadMBps, 0);
          HealthFile.WriteNumber(w, "sequentialWriteMBps", d.SequentialWriteMBps, 0);
          HealthFile.WriteNumber(w, "random4kQ32ReadMBps", d.Random4kQ32ReadMBps, 1);
          HealthFile.WriteNumber(w, "random4kQ32WriteMBps", d.Random4kQ32WriteMBps, 1);
          HealthFile.WriteNumber(w, "random4kQ1ReadMBps", d.Random4kQ1ReadMBps, 1);
          HealthFile.WriteNumber(w, "random4kQ1WriteMBps", d.Random4kQ1WriteMBps, 1);
          w.WriteEndObject();
        }
        IReadOnlyList<StressRunRecord> runs = service.RunHistory;
        w.WriteStartArray("recentRuns");
        for (int i = runs.Count - 1; i >= Math.Max(0, runs.Count - 10); i--) {
          StressRunRecord r = runs[i];
          w.WriteStartObject();
          w.WriteString("started", HealthFile.Utc(r.StartedUtc));
          w.WriteString("kind", r.Kind.ToString());
          w.WriteString("outcome", r.Outcome.ToString());
          w.WriteNumber("actualSeconds", Math.Round(r.ActualDuration.TotalSeconds));
          w.WriteNumber("errors", r.Errors);
          w.WriteNumber("wheaErrors", r.WheaErrors);
          if (r.CertificateId != null)
            w.WriteString("certificate", r.CertificateId);
          w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("certificates");
        foreach (StressCertificate c in service.Certificates) {
          w.WriteStartObject();
          w.WriteString("id", c.Id);
          w.WriteString("issued", HealthFile.Utc(c.IssuedUtc));
          w.WriteString("kind", c.Kind.ToString());
          w.WriteNumber("durationSeconds", Math.Round(c.Duration.TotalSeconds));
          w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
      }
      return stream.ToArray();
    }

    /// <summary>A short Markdown section for the Export for AI; null when nothing was ever run.</summary>
    public static string? ToMarkdown(StressService service) {
      using IDisposable english = Translations.Scope(Catalog.English);
      // Export for AI stays English whatever the interface language.
      using (OpenHardwareMonitor.Localization.Translations.Scope(OpenHardwareMonitor.Localization.Catalog.English))
        return Markdown(service);
    }

    private static string? Markdown(StressService service) {
      CultureInfo c = CultureInfo.InvariantCulture;
      IReadOnlyList<BenchmarkResult> benchmarks = service.BenchmarkHistory;
      IReadOnlyList<DriveBenchmarkResult> drives = service.DriveBenchmarkHistory;
      IReadOnlyList<StressRunRecord> runs = service.RunHistory;
      IReadOnlyList<StressCertificate> certificates = service.Certificates;
      if (benchmarks.Count == 0 && drives.Count == 0 && runs.Count == 0)
        return null;
      var sb = new StringBuilder();
      sb.Append("## Stress tests and benchmarks\n\n");
      if (benchmarks.Count > 0) {
        BenchmarkResult b = benchmarks[benchmarks.Count - 1];
        sb.Append("- Last benchmark (").Append(b.TimeUtc.ToString("yyyy-MM-dd", c)).Append("): processor ")
          .Append(b.CpuSingleThreadScore.ToString("0", c)).Append(" single-thread, ")
          .Append(b.CpuMultiThreadScore.ToString("0", c)).Append(" multi-thread (1000 = one i7-14700KF P-core); memory read ")
          .Append(b.MemoryReadGBps.ToString("0.0", c)).Append(" GB/s, write ").Append(b.MemoryWriteGBps.ToString("0.0", c))
          .Append(" GB/s, copy ").Append(b.MemoryCopyGBps.ToString("0.0", c)).Append(" GB/s, latency ")
          .Append(b.MemoryLatencyNanoseconds.ToString("0", c)).Append(" ns");
        if (b.GpuGflops.HasValue)
          sb.Append("; graphics card ").Append(b.GpuGflops.Value.ToString("#,0", c)).Append(" GFLOPS");
        sb.Append(".\n");
      }
      if (drives.Count > 0) {
        DriveBenchmarkResult d = drives[drives.Count - 1];
        sb.Append("- Last storage benchmark (").Append(d.DriveName).Append(", ").Append(d.TimeUtc.ToString("yyyy-MM-dd", c))
          .Append("): sequential ").Append(d.SequentialReadMBps.ToString("0", c)).Append(" / ")
          .Append(d.SequentialWriteMBps.ToString("0", c)).Append(" MB/s read/write, 4K Q32 ")
          .Append(d.Random4kQ32ReadMBps.ToString("0", c)).Append(" / ").Append(d.Random4kQ32WriteMBps.ToString("0", c))
          .Append(" MB/s, 4K Q1 ").Append(d.Random4kQ1ReadMBps.ToString("0.0", c)).Append(" / ")
          .Append(d.Random4kQ1WriteMBps.ToString("0.0", c)).Append(" MB/s.\n");
      }
      for (int i = runs.Count - 1; i >= Math.Max(0, runs.Count - 5); i--) {
        StressRunRecord r = runs[i];
        sb.Append("- Stability run ").Append(r.StartedUtc.ToString("yyyy-MM-dd", c)).Append(": ").Append(StressText.KindName(r.Kind))
          .Append(", ").Append(StressText.Duration(r.ActualDuration.TotalSeconds)).Append(" of ")
          .Append(StressText.Duration(r.PlannedDuration.TotalSeconds)).Append(", ").Append(r.Outcome.ToString());
        if (r.Errors > 0)
          sb.Append(", ").Append(r.Errors.ToString(c)).Append(" wrong results");
        if (r.WheaErrors > 0)
          sb.Append(", ").Append(r.WheaErrors.ToString(c)).Append(" Windows hardware errors");
        if (r.FailedCores.Count > 0)
          sb.Append(" (").Append(string.Join(", ", r.FailedCores)).Append(')');
        if (r.BiosVersion != null)
          sb.Append("; BIOS ").Append(r.BiosVersion);
        if (r.MemorySpeed != null)
          sb.Append(", memory ").Append(r.MemorySpeed);
        if (r.Message != null)
          sb.Append(". ").Append(r.Message.TrimEnd('.'));
        sb.Append(".\n");
      }
      if (certificates.Count > 0)
        sb.Append("- Certificates: ").Append(certificates.Count.ToString(c)).Append(", latest ").Append(certificates[0].Id)
          .Append(" (").Append(StressText.KindName(certificates[0].Kind)).Append(", ")
          .Append(StressText.Duration(certificates[0].Duration.TotalSeconds)).Append(").\n");
      return sb.ToString();
    }
  }
}
