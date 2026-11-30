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
using System.Text.Json;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Hardware.Energy;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.Remote {

  /// <summary>Temperature and load of a processor or graphics card.</summary>
  public sealed class RemoteChip {
    public string Name { get; init; } = "";
    /// <summary>°C, or null when there is no reading.</summary>
    public double? Temperature { get; init; }
    /// <summary>Percent, or null.</summary>
    public double? Load { get; init; }
  }

  /// <summary>One component's cooling verdict.</summary>
  public sealed class RemoteHealth {
    public string Name { get; init; } = "";
    /// <summary>Learning, Good, Watch, Worse, or Unknown for a value this version does not know.</summary>
    public string Verdict { get; init; } = "Unknown";
    public string Summary { get; init; } = "";
  }

  /// <summary>One recent alert.</summary>
  public sealed class RemoteAlert {
    public DateTimeOffset? Time { get; init; }
    /// <summary>Info, Warning, Critical, or Unknown.</summary>
    public string Severity { get; init; } = "Unknown";
    public string Title { get; init; } = "";
    public string Message { get; init; } = "";
  }

  /// <summary>
  /// What a PC card and the phone dashboard show at a glance:
  /// GET /api/v1/summary. Small (well under 4 KB) so polling several PCs
  /// every few seconds costs nothing.
  /// </summary>
  public sealed class RemoteSummary {
    public const int ApiVersion = 1;
    public const string Kind = "ohm-bench-summary";

    /// <summary>
    /// The name chosen under Settings › Integrations › Other PCs › Name for
    /// other devices, else the Windows computer name. The summary needs the
    /// pairing code from other devices, like data.json (<see cref="PcDisplayName.ForSummary"/>).
    /// </summary>
    public string Machine { get; init; } = "";
    public string Version { get; init; } = "";
    public DateTimeOffset? Timestamp { get; init; }
    public RemoteChip? Cpu { get; init; }
    public RemoteChip? Gpu { get; init; }
    /// <summary>Watts at the wall, or null.</summary>
    public double? PowerWatts { get; init; }
    /// <summary>Estimated, Calibrated, MeasuredPsu or Unknown; null without a power figure.</summary>
    public string? PowerSource { get; init; }
    public double? EnergyTodayKWh { get; init; }
    public double? CostToday { get; init; }
    /// <summary>ISO code such as EUR; empty when there is no price.</summary>
    public string CurrencyCode { get; init; } = "";
    public string CurrencySymbol { get; init; } = "";
    /// <summary>The overall cooling verdict, or null when cooling health is off.</summary>
    public string? HealthVerdict { get; init; }
    public IReadOnlyList<RemoteHealth> Health { get; init; } = Array.Empty<RemoteHealth>();
    /// <summary>Newest first.</summary>
    public IReadOnlyList<RemoteAlert> Alerts { get; init; } = Array.Empty<RemoteAlert>();
  }

  /// <summary>Limits shared by the writer and the parser.</summary>
  public static class RemoteLimits {
    /// <summary>A larger answer is refused before it is parsed.</summary>
    public const int MaxSummaryBytes = 32 * 1024;
    public const int MaxHealth = 8;
    public const int MaxAlerts = 5;
    public const int MachineLength = 48;
    public const int NameLength = 64;
    public const int SummaryLength = 160;
    public const int TitleLength = 96;
    public const int MessageLength = 200;
    public const int VersionLength = 32;
  }

  /// <summary>Writes <see cref="RemoteSummary"/> as JSON.</summary>
  public static class RemoteSummaryFormat {

    public static byte[] ToUtf8Bytes(RemoteSummary summary) {
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        w.WriteStartObject();
        w.WriteNumber("apiVersion", RemoteSummary.ApiVersion);
        w.WriteString("kind", RemoteSummary.Kind);
        w.WriteString("machine", summary.Machine);
        w.WriteString("version", summary.Version);
        if (summary.Timestamp.HasValue)
          w.WriteString("timestamp", summary.Timestamp.Value);
        WriteChip(w, "cpu", summary.Cpu);
        WriteChip(w, "gpu", summary.Gpu);

        if (summary.PowerWatts.HasValue) {
          w.WriteStartObject("power");
          WriteNumber(w, "watts", summary.PowerWatts, 1);
          w.WriteString("source", summary.PowerSource ?? "Unknown");
          w.WriteEndObject();
        } else {
          w.WriteNull("power");
        }

        if (summary.EnergyTodayKWh.HasValue) {
          w.WriteStartObject("energyToday");
          WriteNumber(w, "kWh", summary.EnergyTodayKWh, 3);
          WriteNumber(w, "cost", summary.CostToday, 2);
          w.WriteString("currency", summary.CurrencyCode);
          w.WriteString("symbol", summary.CurrencySymbol);
          w.WriteEndObject();
        } else {
          w.WriteNull("energyToday");
        }

        if (summary.HealthVerdict != null)
          w.WriteString("healthVerdict", summary.HealthVerdict);
        else
          w.WriteNull("healthVerdict");
        w.WriteStartArray("health");
        foreach (RemoteHealth health in summary.Health) {
          w.WriteStartObject();
          w.WriteString("name", health.Name);
          w.WriteString("verdict", health.Verdict);
          w.WriteString("summary", health.Summary);
          w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WriteStartArray("alerts");
        foreach (RemoteAlert alert in summary.Alerts) {
          w.WriteStartObject();
          if (alert.Time.HasValue)
            w.WriteString("time", alert.Time.Value);
          w.WriteString("severity", alert.Severity);
          w.WriteString("title", alert.Title);
          w.WriteString("message", alert.Message);
          w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WriteEndObject();
        w.Flush();
        return stream.ToArray();
      }
    }

    private static void WriteChip(Utf8JsonWriter w, string name, RemoteChip? chip) {
      if (chip == null) {
        w.WriteNull(name);
        return;
      }
      w.WriteStartObject(name);
      w.WriteString("name", chip.Name);
      WriteNumber(w, "temperature", chip.Temperature, 1);
      WriteNumber(w, "load", chip.Load, 1);
      w.WriteEndObject();
    }

    private static void WriteNumber(Utf8JsonWriter w, string name, double? value, int decimals) {
      if (value.HasValue && double.IsFinite(value.Value))
        w.WriteNumber(name, Math.Round(value.Value, decimals));
      else
        w.WriteNull(name);
    }
  }

  /// <summary>
  /// Reads a summary from another PC, which is not trusted: the size is
  /// capped before parsing, the nesting is limited, the document must say
  /// what it is, every string is cleaned and shortened, every number must be
  /// finite and plausible (otherwise it is dropped), lists are capped, and
  /// enumerations outside the known values become "Unknown". Fields of the
  /// wrong type are treated as missing; unknown fields are ignored.
  /// </summary>
  public static class RemoteSummaryParser {

    private static readonly string[] Verdicts = { "Learning", "Good", "Watch", "Worse" };
    private static readonly string[] Severities = { "Info", "Warning", "Critical" };
    private static readonly string[] PowerSources = { "Estimated", "Calibrated", "MeasuredPsu" };

    /// <summary>The summary, or null with the reason in <paramref name="error"/>.</summary>
    public static RemoteSummary? Parse(ReadOnlySpan<byte> json, out string? error) {
      error = null;
      if (json.Length == 0) {
        error = "The answer was empty.";
        return null;
      }
      if (json.Length > RemoteLimits.MaxSummaryBytes) {
        error = "The answer was too large.";
        return null;
      }
      try {
        using (JsonDocument document = JsonDocument.Parse(json.ToArray(),
          new JsonDocumentOptions { MaxDepth = 6, AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow })) {
          return Read(document.RootElement, out error);
        }
      } catch (JsonException) {
        error = "The answer was not valid JSON.";
        return null;
      } catch (ArgumentException) {
        error = "The answer was not valid JSON.";
        return null;
      } catch (InvalidOperationException) {
        // A string with invalid UTF-8 or a lone surrogate escape: the whole
        // answer is refused rather than repaired.
        error = "The answer contained invalid text.";
        return null;
      }
    }

    private static RemoteSummary? Read(JsonElement root, out string? error) {
      error = null;
      if (root.ValueKind != JsonValueKind.Object) {
        error = "The answer was not a summary.";
        return null;
      }
      if (!root.TryGetProperty("kind", out JsonElement kind) || kind.ValueKind != JsonValueKind.String ||
        kind.GetString() != RemoteSummary.Kind) {
        error = "The answer was not an OHM Bench summary.";
        return null;
      }
      if (!root.TryGetProperty("apiVersion", out JsonElement api) || api.ValueKind != JsonValueKind.Number ||
        !api.TryGetInt32(out int version) || version != RemoteSummary.ApiVersion) {
        error = "The other PC runs a version of OHM Bench this one cannot read.";
        return null;
      }

      List<RemoteHealth> health = new List<RemoteHealth>();
      if (root.TryGetProperty("health", out JsonElement healthArray) && healthArray.ValueKind == JsonValueKind.Array)
        foreach (JsonElement item in healthArray.EnumerateArray()) {
          if (health.Count >= RemoteLimits.MaxHealth)
            break;
          if (item.ValueKind != JsonValueKind.Object)
            continue;
          health.Add(new RemoteHealth {
            Name = Text(item, "name", RemoteLimits.NameLength),
            Verdict = OneOf(item, "verdict", Verdicts),
            Summary = Text(item, "summary", RemoteLimits.SummaryLength)
          });
        }

      List<RemoteAlert> alerts = new List<RemoteAlert>();
      if (root.TryGetProperty("alerts", out JsonElement alertArray) && alertArray.ValueKind == JsonValueKind.Array)
        foreach (JsonElement item in alertArray.EnumerateArray()) {
          if (alerts.Count >= RemoteLimits.MaxAlerts)
            break;
          if (item.ValueKind != JsonValueKind.Object)
            continue;
          alerts.Add(new RemoteAlert {
            Time = Time(item, "time"),
            Severity = OneOf(item, "severity", Severities),
            Title = Text(item, "title", RemoteLimits.TitleLength),
            Message = Text(item, "message", RemoteLimits.MessageLength)
          });
        }

      double? watts = null, kWh = null, cost = null;
      string? source = null;
      string code = "", symbol = "";
      if (root.TryGetProperty("power", out JsonElement power) && power.ValueKind == JsonValueKind.Object) {
        watts = Number(power, "watts", 0, 10000);
        if (watts.HasValue)
          source = OneOf(power, "source", PowerSources);
      }
      if (root.TryGetProperty("energyToday", out JsonElement energy) && energy.ValueKind == JsonValueKind.Object) {
        kWh = Number(energy, "kWh", 0, 1000);
        cost = kWh.HasValue ? Number(energy, "cost", 0, 1e6) : null;
        code = Text(energy, "currency", 3);
        if (code.Length != 3 || !IsLetters(code))
          code = "";
        symbol = Text(energy, "symbol", 4);
      }

      string? overall = null;
      if (root.TryGetProperty("healthVerdict", out JsonElement verdict) && verdict.ValueKind == JsonValueKind.String)
        overall = OneOf(root, "healthVerdict", Verdicts);

      return new RemoteSummary {
        Machine = Text(root, "machine", RemoteLimits.MachineLength),
        Version = Text(root, "version", RemoteLimits.VersionLength),
        Timestamp = Time(root, "timestamp"),
        Cpu = Chip(root, "cpu"),
        Gpu = Chip(root, "gpu"),
        PowerWatts = watts,
        PowerSource = source,
        EnergyTodayKWh = kWh,
        CostToday = cost,
        CurrencyCode = code,
        CurrencySymbol = symbol,
        HealthVerdict = overall,
        Health = health,
        Alerts = alerts
      };
    }

    private static RemoteChip? Chip(JsonElement parent, string name) {
      if (!parent.TryGetProperty(name, out JsonElement chip) || chip.ValueKind != JsonValueKind.Object)
        return null;
      double? temperature = Number(chip, "temperature", -60, 200);
      double? load = Number(chip, "load", 0, 100);
      return new RemoteChip {
        Name = Text(chip, "name", RemoteLimits.NameLength),
        Temperature = temperature,
        Load = load
      };
    }

    private static string Text(JsonElement parent, string name, int max) {
      if (!parent.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
        return "";
      return RemoteText.Clean(value.GetString(), max);
    }

    private static string OneOf(JsonElement parent, string name, string[] allowed) {
      if (!parent.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
        return "Unknown";
      string? text = value.GetString();
      foreach (string candidate in allowed)
        if (string.Equals(candidate, text, StringComparison.Ordinal))
          return candidate;
      return "Unknown";
    }

    private static double? Number(JsonElement parent, string name, double min, double max) {
      if (!parent.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Number)
        return null;
      if (!value.TryGetDouble(out double number) || !double.IsFinite(number) || number < min || number > max)
        return null;
      return number;
    }

    private static DateTimeOffset? Time(JsonElement parent, string name) {
      if (!parent.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
        return null;
      return value.TryGetDateTimeOffset(out DateTimeOffset time) ? time : null;
    }

    private static bool IsLetters(string text) {
      foreach (char c in text)
        if (c < 'A' || c > 'Z')
          return false;
      return true;
    }
  }

  /// <summary>Builds the summary from the engine's reports.</summary>
  public static class RemoteSummaryBuilder {

    /// <summary>
    /// Processor and graphics card readings. Reads sensors, so call it where
    /// the sensor tree may be read (the UI thread in the application).
    /// </summary>
    public static (RemoteChip? Cpu, RemoteChip? Gpu) PickChips(IEnumerable<IHardware> hardware) {
      RemoteChip? cpu = null, gpu = null;
      foreach (IHardware item in Flatten(hardware)) {
        if (cpu == null && item.HardwareType == HardwareType.CPU)
          cpu = Chip(item, "CPU Package", "CPU Total");
        else if (gpu == null && IsGpu(item.HardwareType))
          gpu = Chip(item, "GPU Core", "GPU Core");
      }
      return (cpu, gpu);
    }

    private static bool IsGpu(HardwareType type) {
      return type == HardwareType.GpuNvidia || type == HardwareType.GpuAti || type == HardwareType.GpuIntel;
    }

    private static IEnumerable<IHardware> Flatten(IEnumerable<IHardware> hardware) {
      foreach (IHardware item in hardware) {
        yield return item;
        foreach (IHardware sub in Flatten(item.SubHardware))
          yield return sub;
      }
    }

    private static RemoteChip Chip(IHardware hardware, string temperatureName, string loadName) {
      ISensor? temperature = null, hottest = null, load = null, firstLoad = null;
      foreach (ISensor sensor in hardware.Sensors) {
        float? value = sensor.Value;
        if (!value.HasValue || !float.IsFinite(value.Value))
          continue;
        if (sensor.SensorType == SensorType.Temperature) {
          if (temperature == null && sensor.DefaultName == temperatureName)
            temperature = sensor;
          if (hottest == null || value > hottest.Value)
            hottest = sensor;
        } else if (sensor.SensorType == SensorType.Load) {
          if (load == null && sensor.DefaultName == loadName)
            load = sensor;
          firstLoad ??= sensor;
        }
      }
      return new RemoteChip {
        Name = hardware.Name,
        Temperature = (temperature ?? hottest)?.Value,
        Load = (load ?? firstLoad)?.Value
      };
    }

    /// <summary>Everything else; safe on any thread (the reports are copies).</summary>
    public static RemoteSummary Build(string machine, string version, DateTimeOffset now,
      RemoteChip? cpu, RemoteChip? gpu, EnergyReport? energy, CoolingReport? cooling,
      IReadOnlyList<AlertRecord>? alerts) {
      List<RemoteHealth> health = new List<RemoteHealth>();
      if (cooling != null && cooling.Enabled)
        foreach (ComponentHealth component in cooling.Components) {
          if (!component.IsPresent)
            continue;
          if (health.Count >= RemoteLimits.MaxHealth)
            break;
          health.Add(new RemoteHealth {
            Name = RemoteText.Clean(component.Name, RemoteLimits.NameLength),
            Verdict = component.Verdict.ToString(),
            Summary = RemoteText.Clean(component.Summary, RemoteLimits.SummaryLength)
          });
        }

      List<RemoteAlert> recent = new List<RemoteAlert>();
      if (alerts != null)
        foreach (AlertRecord record in alerts) {   // newest first
          if (recent.Count >= RemoteLimits.MaxAlerts)
            break;
          if (now - record.Time > TimeSpan.FromHours(24))
            break;
          recent.Add(new RemoteAlert {
            Time = record.Time,
            Severity = record.Severity.ToString(),
            Title = RemoteText.Clean(record.Title, RemoteLimits.TitleLength),
            Message = RemoteText.Clean(record.Message, RemoteLimits.MessageLength)
          });
        }

      PowerReading? reading = energy?.Now;
      EnergyPeriod? today = energy?.Today;
      return new RemoteSummary {
        Machine = RemoteText.Clean(machine, RemoteLimits.MachineLength),
        Version = RemoteText.Clean(version.Split('+')[0], RemoteLimits.VersionLength),
        Timestamp = now,
        Cpu = cpu,
        Gpu = gpu,
        PowerWatts = reading?.WallWatts,
        PowerSource = reading?.Source.ToString(),
        EnergyTodayKWh = today?.KWh,
        CostToday = today?.Cost,
        CurrencyCode = today?.Cost != null ? energy!.CurrencyCode : "",
        CurrencySymbol = today?.Cost != null ? energy!.CurrencySymbol : "",
        HealthVerdict = cooling != null && cooling.Enabled ? cooling.Verdict.ToString() : null,
        Health = health,
        Alerts = recent
      };
    }
  }
}
