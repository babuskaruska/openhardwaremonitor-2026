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
using System.Text.Json;
using Microsoft.Win32;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Reports;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.Hardware.Doctor {

  public enum VersionKind {
    Bios,
    GpuDriver
  }

  /// <summary>The firmware and driver versions now.</summary>
  public sealed class VersionSnapshot {
    public string? BiosVersion { get; init; }
    /// <summary>"2026-03-01", when the firmware reports it.</summary>
    public string? BiosDate { get; init; }
    /// <summary>Each graphics adapter's name and driver version.</summary>
    public List<(string Name, string Version)> GpuDrivers { get; init; } = new List<(string, string)>();

    /// <summary>
    /// Reads the BIOS version Windows recorded at start (the SMBIOS data that
    /// Win32_BIOS shows too) and each graphics adapter's driver version
    /// through the Configuration Manager, as the reports do. Never throws.
    /// </summary>
    public static VersionSnapshot Read() {
      string? version = null, date = null;
      try {
        using (RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS")) {
          version = (key?.GetValue("BIOSVersion") as string)?.Trim();
          date = key?.GetValue("BIOSReleaseDate") as string;
          if (date != null && DateTime.TryParseExact(date, "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d))
            date = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
      } catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException) {
      }
      List<(string, string)> gpus = new List<(string, string)>();
      foreach (GraphicsAdapterFacts a in SystemFacts.GraphicsAdapters())
        if (!string.IsNullOrWhiteSpace(a.DriverVersion) && !gpus.Exists(g => g.Item1 == a.Name))
          gpus.Add((a.Name, a.DriverVersion!));
      return new VersionSnapshot { BiosVersion = string.IsNullOrWhiteSpace(version) ? null : version, BiosDate = date, GpuDrivers = gpus };
    }
  }

  /// <summary>A signal's mean in one load band over some minutes: the "same load" a before and after compares.</summary>
  public sealed class LoadBandStat {
    public DoctorSignal Signal { get; init; }
    /// <summary>0 idle (under 10 %), 1 light (10–40 %), 2 medium (40–80 %), 3 heavy (80 % and up).</summary>
    public int Band { get; init; }
    public double Mean { get; init; }
    /// <summary>Minutes of readings behind the mean.</summary>
    public double Minutes { get; init; }
  }

  /// <summary>A BIOS or graphics driver version change, with the readings before it.</summary>
  public sealed class VersionChange {
    public VersionKind Kind { get; init; }
    /// <summary>The motherboard or graphics adapter.</summary>
    public string Component { get; init; } = "";
    public string From { get; init; } = "";
    public string To { get; init; } = "";
    /// <summary>When OHM Bench first saw the new version: the change happened before, since the last time it looked.</summary>
    public DateTime DetectedUtc { get; init; }
    /// <summary>When OHM Bench last saw the old version, when known: the change happened between the two.</summary>
    public DateTime? LastSeenOldUtc { get; init; }
    /// <summary>"seen at start" or "from the stability test history".</summary>
    public string Source { get; init; } = "";
    /// <summary>Temperatures and power per load band from before the change, kept when it was found (the history then still held them).</summary>
    public List<LoadBandStat> Before { get; init; } = new List<LoadBandStat>();

    /// <summary>"BIOS update" or "graphics driver update", in English (logs).</summary>
    public string KindText => Kind == VersionKind.Bios ? "BIOS update" : "graphics driver update";

    /// <summary><see cref="KindText"/> in the interface language.</summary>
    public string KindLabel => Kind == VersionKind.Bios ? Tr("BIOS update") : Tr("graphics driver update");

    /// <summary><see cref="Source"/> (stored in English) in the interface language.</summary>
    public string SourceText => Source switch {
      "seen at start" => Tr("seen at start"),
      "from the stability test history" => Tr("from the stability test history"),
      _ => Source
    };
  }

  /// <summary>
  /// pc-changes.json in the data folder: the versions last seen and every
  /// BIOS or graphics driver change found, with the readings from before
  /// each. A change is noticed at the first start with the new version;
  /// the 24-hour history then still holds the day before, so the "before"
  /// readings are kept right away. Thread-safe.
  /// </summary>
  public sealed class VersionChangeStore {

    public const string FileName = "pc-changes.json";
    public const string FormatName = "ohm-pc-changes";
    public const int FormatVersion = 1;
    public const int MaxChanges = 50;

    private readonly object sync = new object();
    private Data data = new Data();

    public VersionChangeStore(string dataDirectory) {
      FilePath = Path.Combine(dataDirectory, FileName);
      Data? loaded = HealthFile.Read(FilePath, "BIOS and driver changes", Parse, out string? problem);
      LoadProblem = problem;
      if (loaded != null)
        data = loaded;
    }

    public string FilePath { get; }
    public string? LoadProblem { get; }

    public IReadOnlyList<VersionChange> Changes {
      get { lock (sync) return data.Changes.ToArray(); }
    }

    /// <summary>
    /// Compares a snapshot with the versions last seen; records and returns
    /// the changes. The first snapshot only sets the starting point. The
    /// readings before a BIOS change are those up to <paramref name="bootUtc"/>
    /// (a BIOS update needs a restart); before a driver change, those up to
    /// the last time the old version was seen.
    /// </summary>
    public List<VersionChange> Observe(VersionSnapshot now, DateTime nowUtc, ISensorHistorySource? history = null,
      DateTime? bootUtc = null) {
      List<VersionChange> found = new List<VersionChange>();
      lock (sync) {
        DateTime biosUntil = bootUtc.HasValue && bootUtc.Value < nowUtc ? bootUtc.Value : nowUtc;
        DateTime driverUntil = data.SeenUtc.HasValue && data.SeenUtc.Value < nowUtc ? data.SeenUtc.Value : nowUtc;
        List<LoadBandStat> Before(DateTime until) => history != null
          ? BeforeAfterAnalyzer.BandStats(history, BeforeAfterAnalyzer.BeforeFrom(history, until), until) : new List<LoadBandStat>();
        if (now.BiosVersion != null) {
          if (data.Bios != null && !string.Equals(data.Bios, now.BiosVersion, StringComparison.Ordinal))
            found.Add(new VersionChange {
              Kind = VersionKind.Bios, Component = "Motherboard", From = data.Bios, To = now.BiosVersion, DetectedUtc = nowUtc,
              LastSeenOldUtc = data.SeenUtc, Source = "seen at start",
              Before = Before(biosUntil)
            });
          data.Bios = now.BiosVersion;
        }
        foreach ((string name, string version) in now.GpuDrivers) {
          int i = data.Gpus.FindIndex(g => g.Name == name);
          if (i >= 0 && !string.Equals(data.Gpus[i].Version, version, StringComparison.Ordinal)) {
            found.Add(new VersionChange {
              Kind = VersionKind.GpuDriver, Component = name, From = data.Gpus[i].Version, To = version, DetectedUtc = nowUtc,
              LastSeenOldUtc = data.SeenUtc, Source = "seen at start",
              Before = Before(driverUntil)
            });
            data.Gpus[i] = (name, version);
          } else if (i < 0) {
            data.Gpus.Add((name, version));
          }
        }
        data.Changes.AddRange(found);
        while (data.Changes.Count > MaxChanges)
          data.Changes.RemoveAt(0);
        data.SeenUtc = nowUtc;
        Save();
      }
      return found;
    }

    /// <summary>
    /// Adds BIOS changes the stability test history shows (each run notes
    /// the BIOS version) that happened before this store existed.
    /// </summary>
    public int Backfill(IReadOnlyList<StressRunRecord> runs) {
      List<StressRunRecord> sorted = new List<StressRunRecord>();
      foreach (StressRunRecord r in runs)
        if (!string.IsNullOrWhiteSpace(r.BiosVersion))
          sorted.Add(r);
      sorted.Sort((a, b) => a.StartedUtc.CompareTo(b.StartedUtc));
      int added = 0;
      lock (sync) {
        for (int i = 1; i < sorted.Count; i++) {
          StressRunRecord before = sorted[i - 1], after = sorted[i];
          if (string.Equals(before.BiosVersion, after.BiosVersion, StringComparison.Ordinal))
            continue;
          bool known = data.Changes.Exists(c => c.Kind == VersionKind.Bios && c.From == before.BiosVersion && c.To == after.BiosVersion);
          if (known)
            continue;
          data.Changes.Add(new VersionChange {
            Kind = VersionKind.Bios, Component = "Motherboard", From = before.BiosVersion!, To = after.BiosVersion!,
            DetectedUtc = after.StartedUtc, LastSeenOldUtc = before.StartedUtc, Source = "from the stability test history"
          });
          added++;
        }
        if (added > 0) {
          data.Changes.Sort((a, b) => a.DetectedUtc.CompareTo(b.DetectedUtc));
          while (data.Changes.Count > MaxChanges)
            data.Changes.RemoveAt(0);
          Save();
        }
      }
      return added;
    }

    private void Save() {
      try {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath) ?? ".");
        HealthFile.Write(FilePath, Serialize(data));
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
    }

    internal sealed class Data {
      public string? Bios;
      public DateTime? SeenUtc;
      public List<(string Name, string Version)> Gpus = new List<(string, string)>();
      public List<VersionChange> Changes = new List<VersionChange>();
    }

    internal static byte[] Serialize(Data d) {
      MemoryStream stream = new MemoryStream();
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true })) {
        w.WriteStartObject();
        w.WriteString("format", FormatName);
        w.WriteNumber("version", FormatVersion);
        if (d.SeenUtc.HasValue) w.WriteString("seen", HealthFile.Utc(d.SeenUtc.Value));
        if (d.Bios != null) w.WriteString("bios", d.Bios);
        w.WriteStartArray("gpus");
        foreach ((string name, string version) in d.Gpus) {
          w.WriteStartObject();
          w.WriteString("name", name);
          w.WriteString("driver", version);
          w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("changes");
        foreach (VersionChange c in d.Changes) {
          w.WriteStartObject();
          w.WriteString("kind", c.Kind.ToString());
          w.WriteString("component", c.Component);
          w.WriteString("from", c.From);
          w.WriteString("to", c.To);
          w.WriteString("detected", HealthFile.Utc(c.DetectedUtc));
          if (c.LastSeenOldUtc.HasValue) w.WriteString("lastSeenOld", HealthFile.Utc(c.LastSeenOldUtc.Value));
          w.WriteString("source", c.Source);
          w.WriteStartArray("before");
          foreach (LoadBandStat s in c.Before) {
            w.WriteStartObject();
            w.WriteString("signal", s.Signal.ToString());
            w.WriteNumber("band", s.Band);
            HealthFile.WriteNumber(w, "mean", s.Mean, 2);
            HealthFile.WriteNumber(w, "minutes", s.Minutes, 1);
            w.WriteEndObject();
          }
          w.WriteEndArray();
          w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
      }
      return stream.ToArray();
    }

    internal static Data Parse(byte[] bytes) {
      return HealthFile.Parse(bytes, FormatName, FormatVersion, (root, version) => {
        Data d = new Data { Bios = HealthFile.ReadString(root, "bios"), SeenUtc = HealthFile.ReadUtc(root, "seen") };
        if (root.TryGetProperty("gpus", out JsonElement gpus) && gpus.ValueKind == JsonValueKind.Array)
          foreach (JsonElement g in gpus.EnumerateArray()) {
            string? name = HealthFile.ReadString(g, "name"), driver = HealthFile.ReadString(g, "driver");
            if (name != null && driver != null)
              d.Gpus.Add((name, driver));
          }
        if (root.TryGetProperty("changes", out JsonElement changes) && changes.ValueKind == JsonValueKind.Array)
          foreach (JsonElement c in changes.EnumerateArray()) {
            DateTime? detected = HealthFile.ReadUtc(c, "detected");
            if (detected == null || !Enum.TryParse(HealthFile.ReadString(c, "kind"), out VersionKind kind))
              continue;
            List<LoadBandStat> before = new List<LoadBandStat>();
            if (c.TryGetProperty("before", out JsonElement b) && b.ValueKind == JsonValueKind.Array)
              foreach (JsonElement s in b.EnumerateArray()) {
                if (!Enum.TryParse(HealthFile.ReadString(s, "signal"), out DoctorSignal signal))
                  continue;
                double mean = HealthFile.ReadDouble(s, "mean"), minutes = HealthFile.ReadDouble(s, "minutes");
                if (double.IsNaN(mean) || double.IsNaN(minutes))
                  continue;
                before.Add(new LoadBandStat { Signal = signal, Band = HealthFile.ReadInt(s, "band"), Mean = mean, Minutes = minutes });
              }
            d.Changes.Add(new VersionChange {
              Kind = kind, Component = HealthFile.ReadString(c, "component") ?? "", From = HealthFile.ReadString(c, "from") ?? "",
              To = HealthFile.ReadString(c, "to") ?? "", DetectedUtc = detected.Value, LastSeenOldUtc = HealthFile.ReadUtc(c, "lastSeenOld"),
              Source = HealthFile.ReadString(c, "source") ?? "", Before = before
            });
          }
        return d;
      });
    }
  }
}
