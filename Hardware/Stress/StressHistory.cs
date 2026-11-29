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
using System.Linq;
using System.Text.Json;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>
  /// stress-history.json in the data folder: every finished stability run,
  /// oldest first, at most <see cref="MaxRuns"/>. Thread-safe.
  /// </summary>
  internal sealed class StressHistoryStore {

    public const string FileName = "stress-history.json";
    public const string FormatName = "ohm-stress-history";
    public const int FormatVersion = 1;
    public const int MaxRuns = 1000;

    private readonly object sync = new object();
    private readonly List<StressRunRecord> runs = new List<StressRunRecord>();

    public StressHistoryStore(string path) {
      FilePath = path;
      List<StressRunRecord>? loaded = HealthFile.Read(path, "stability test history", Parse, out string? problem);
      LoadProblem = problem;
      if (loaded != null)
        runs.AddRange(loaded);
    }

    public string FilePath { get; }
    public string? LoadProblem { get; }

    public IReadOnlyList<StressRunRecord> Runs {
      get { lock (sync) return runs.ToArray(); }
    }

    public void Add(StressRunRecord record) {
      lock (sync) {
        runs.Add(record);
        while (runs.Count > MaxRuns)
          runs.RemoveAt(0);
        try {
          Directory.CreateDirectory(Path.GetDirectoryName(FilePath) ?? ".");
          HealthFile.Write(FilePath, Serialize(runs));
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        }
      }
    }

    private static void Optional(Utf8JsonWriter w, string name, double? value, int digits) {
      if (value.HasValue && !double.IsNaN(value.Value))
        HealthFile.WriteNumber(w, name, value.Value, digits);
    }

    private static void Optional(Utf8JsonWriter w, string name, string? value) {
      if (value != null)
        w.WriteString(name, value);
    }

    internal static byte[] Serialize(IReadOnlyList<StressRunRecord> runs) {
      var stream = new MemoryStream();
      using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true })) {
        w.WriteStartObject();
        w.WriteString("format", FormatName);
        w.WriteNumber("version", FormatVersion);
        w.WriteStartArray("runs");
        foreach (StressRunRecord r in runs) {
          w.WriteStartObject();
          w.WriteString("started", HealthFile.Utc(r.StartedUtc));
          w.WriteString("kind", r.Kind.ToString());
          w.WriteString("intensity", r.Intensity.ToString());
          w.WriteNumber("plannedSeconds", Math.Round(r.PlannedDuration.TotalSeconds));
          w.WriteNumber("actualSeconds", Math.Round(r.ActualDuration.TotalSeconds));
          w.WriteString("outcome", r.Outcome.ToString());
          Optional(w, "message", r.Message);
          w.WriteNumber("errors", r.Errors);
          w.WriteNumber("whea", r.WheaErrors);
          w.WriteStartArray("wheaDetails");
          foreach (string s in r.WheaDetails)
            w.WriteStringValue(s);
          w.WriteEndArray();
          w.WriteStartArray("failedCores");
          foreach (string s in r.FailedCores)
            w.WriteStringValue(s);
          w.WriteEndArray();
          Optional(w, "firstMemoryError", r.FirstMemoryError);
          Optional(w, "cpuTempMax", r.CpuTemperatureMax, 1);
          Optional(w, "gpuTempMax", r.GpuTemperatureMax, 1);
          Optional(w, "cpuPowerMax", r.CpuPowerMax, 1);
          Optional(w, "gpuPowerMax", r.GpuPowerMax, 1);
          w.WriteString("appVersion", r.AppVersion);
          w.WriteString("cpu", r.CpuName);
          Optional(w, "gpu", r.GpuName);
          Optional(w, "bios", r.BiosVersion);
          Optional(w, "memorySpeed", r.MemorySpeed);
          Optional(w, "certificate", r.CertificateId);
          w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
      }
      return stream.ToArray();
    }

    private static double? Nullable(JsonElement e, string name) {
      double v = HealthFile.ReadDouble(e, name);
      return double.IsNaN(v) ? null : v;
    }

    private static List<string> Strings(JsonElement e, string name) {
      var list = new List<string>();
      if (e.TryGetProperty(name, out JsonElement a) && a.ValueKind == JsonValueKind.Array)
        foreach (JsonElement s in a.EnumerateArray())
          if (s.ValueKind == JsonValueKind.String)
            list.Add(s.GetString() ?? "");
      return list;
    }

    internal static List<StressRunRecord> Parse(byte[] bytes) {
      return HealthFile.Parse(bytes, FormatName, FormatVersion, (root, version) => {
        var list = new List<StressRunRecord>();
        if (!root.TryGetProperty("runs", out JsonElement runs) || runs.ValueKind != JsonValueKind.Array)
          return list;
        foreach (JsonElement e in runs.EnumerateArray()) {
          Enum.TryParse(HealthFile.ReadString(e, "kind"), out StressKind kind);
          Enum.TryParse(HealthFile.ReadString(e, "intensity"), out StressIntensity intensity);
          Enum.TryParse(HealthFile.ReadString(e, "outcome"), out StressOutcome outcome);
          double planned = HealthFile.ReadDouble(e, "plannedSeconds"), actual = HealthFile.ReadDouble(e, "actualSeconds");
          list.Add(new StressRunRecord {
            StartedUtc = HealthFile.ReadUtc(e, "started") ?? DateTime.MinValue,
            Kind = kind,
            Intensity = intensity,
            PlannedDuration = TimeSpan.FromSeconds(double.IsNaN(planned) ? 0 : planned),
            ActualDuration = TimeSpan.FromSeconds(double.IsNaN(actual) ? 0 : actual),
            Outcome = outcome,
            Message = HealthFile.ReadString(e, "message"),
            Errors = HealthFile.ReadInt(e, "errors"),
            WheaErrors = HealthFile.ReadInt(e, "whea"),
            WheaDetails = Strings(e, "wheaDetails"),
            FailedCores = Strings(e, "failedCores"),
            FirstMemoryError = HealthFile.ReadString(e, "firstMemoryError"),
            CpuTemperatureMax = Nullable(e, "cpuTempMax"),
            GpuTemperatureMax = Nullable(e, "gpuTempMax"),
            CpuPowerMax = Nullable(e, "cpuPowerMax"),
            GpuPowerMax = Nullable(e, "gpuPowerMax"),
            AppVersion = HealthFile.ReadString(e, "appVersion") ?? "",
            CpuName = HealthFile.ReadString(e, "cpu") ?? "",
            GpuName = HealthFile.ReadString(e, "gpu"),
            BiosVersion = HealthFile.ReadString(e, "bios"),
            MemorySpeed = HealthFile.ReadString(e, "memorySpeed"),
            CertificateId = HealthFile.ReadString(e, "certificate")
          });
        }
        return list;
      });
    }
  }

  /// <summary>
  /// What a certificate and the run history say about the PC: processor,
  /// graphics card, memory modules, board, BIOS and Windows. Taken from the
  /// hardware's own specs; never the user name, computer name or serial numbers.
  /// </summary>
  internal sealed class SystemSnapshot {
    public string Cpu = "";
    public readonly List<string> Gpus = new List<string>();
    public string? Memory;
    public string? MemorySpeed;
    public string? Board;
    public string? Bios;
    public string Windows = "";

    public static SystemSnapshot Take(IComputer? computer) {
      var s = new SystemSnapshot();
      CultureInfo c = CultureInfo.InvariantCulture;
      try {
        DiagnosticSystemInfo os = DiagnosticSystemInfo.Current();
        s.Windows = os.OsProductName + (os.OsDisplayVersion != null ? " " + os.OsDisplayVersion : "") +
          (os.OsBuild != null ? " (build " + os.OsBuild + ")" : "");
      } catch (Exception) {
        s.Windows = Environment.OSVersion.VersionString;
      }
      if (computer == null)
        return s;
      IHardware[] all;
      try {
        all = computer.Hardware;
      } catch (Exception) {
        return s;
      }
      var modules = new Dictionary<string, int>();
      var order = new List<string>();
      foreach (IHardware h in all) {
        try {
          switch (h.HardwareType) {
            case HardwareType.CPU:
              if (s.Cpu.Length == 0)
                s.Cpu = h.Name;
              break;
            case HardwareType.GpuNvidia:
            case HardwareType.GpuAti:
            case HardwareType.GpuIntel:
              s.Gpus.Add(h.Name);
              break;
            case HardwareType.Mainboard:
              if (h is IHardwareSpecs board) {
                string? maker = null, model = null, biosVendor = null, biosVersion = null;
                foreach (HardwareSpec spec in board.GetSpecs()) {
                  if (spec.Group == "Board" && spec.Label == "Manufacturer") maker = spec.Value;
                  else if (spec.Group == "Board" && spec.Label == "Model") model = spec.Value;
                  else if (spec.Group == "Firmware" && spec.Label == "BIOS vendor") biosVendor = spec.Value;
                  else if (spec.Group == "Firmware" && spec.Label == "BIOS version") biosVersion = spec.Value;
                }
                string boardName = ((maker ?? "") + " " + (model ?? "")).Trim();
                s.Board = boardName.Length > 0 ? boardName : h.Name;
                if (biosVersion != null)
                  s.Bios = biosVendor != null ? biosVersion + " (" + biosVendor + ")" : biosVersion;
              }
              break;
            case HardwareType.RAM:
              if (h is IHardwareSpecs ram) {
                var groups = new Dictionary<string, (string? Module, string? Type, string? Speed)>();
                var groupOrder = new List<string>();
                foreach (HardwareSpec spec in ram.GetSpecs()) {
                  if (!groups.TryGetValue(spec.Group, out var g)) {
                    g = (null, null, null);
                    groupOrder.Add(spec.Group);
                  }
                  if (spec.Label == "Module") g.Module = spec.Value;
                  else if (spec.Label == "Type") g.Type = spec.Value;
                  else if (spec.Label == "Speed") g.Speed = spec.Value;
                  groups[spec.Group] = g;
                }
                foreach (string key in groupOrder) {
                  var g = groups[key];
                  if (g.Speed != null)
                    s.MemorySpeed ??= g.Speed;
                  string text = string.Join(", ", new[] { g.Module, g.Type, g.Speed }.Where(x => !string.IsNullOrWhiteSpace(x)));
                  if (text.Length == 0)
                    continue;
                  if (modules.ContainsKey(text)) {
                    modules[text]++;
                  } else {
                    modules[text] = 1;
                    order.Add(text);
                  }
                }
              }
              break;
          }
        } catch (Exception) {
          // A part that cannot describe itself is left out.
        }
      }
      if (order.Count > 0) {
        var parts = new List<string>();
        foreach (string m in order)
          parts.Add((modules[m] > 1 ? modules[m].ToString(c) + " × " : "") + m);
        s.Memory = string.Join("; ", parts);
      } else {
        long total = PhysicalMemory.Read().Total;
        if (total > 0)
          s.Memory = (total / (double)(1L << 30)).ToString("0", c) + " GB";
      }
      return s;
    }

    public List<KeyValuePair<string, string>> ToPairs() {
      var list = new List<KeyValuePair<string, string>>();
      void Add(string key, string? value) {
        if (!string.IsNullOrWhiteSpace(value))
          list.Add(new KeyValuePair<string, string>(key, value!));
      }
      Add("Processor", Cpu);
      for (int i = 0; i < Gpus.Count; i++)
        Add(Gpus.Count > 1 ? "Graphics card " + (i + 1).ToString(CultureInfo.InvariantCulture) : "Graphics card", Gpus[i]);
      Add("Memory", Memory);
      Add("Motherboard", Board);
      Add("BIOS", Bios);
      Add("Windows", Windows);
      return list;
    }
  }
}
