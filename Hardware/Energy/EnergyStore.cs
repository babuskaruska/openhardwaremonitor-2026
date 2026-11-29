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

namespace OpenHardwareMonitor.Hardware.Energy {

  /// <summary>
  /// Reads and writes energy-history.json: compact JSON with one array per
  /// row, so a year of hours stays well under a megabyte. Hour rows are
  /// [start, seconds, Wh, cpu, gpu, rest, loss, monitor, peak W, cost,
  /// priced Wh, idle s, idle Wh, heavy s, heavy Wh], start in Unix
  /// seconds; day rows put the local date and the day's length in hours
  /// first. Saving uses the same atomic write as the cooling history
  /// (temporary file, replace, ".bak" of the previous save).
  /// </summary>
  internal static class EnergyStore {

    public const string FormatName = "ohm-energy-history";

    private const int Fields = 15;

    public static byte[] Serialize(EnergyHistory history, DateTime savedUtc) {
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        w.WriteStartObject();
        w.WriteString("format", FormatName);
        w.WriteNumber("version", EnergyHistory.FormatVersion);
        w.WriteString("saved", Utc(savedUtc));
        w.WriteString("created", Utc(history.CreatedUtc));
        if (history.Currency != null)
          w.WriteString("currency", history.Currency);
        w.WriteStartArray("hours");
        foreach (EnergyBucket b in history.Hours) {
          if (b.Seconds <= 0 && b.Wh <= 0)
            continue;
          w.WriteStartArray();
          w.WriteNumberValue(SpotPriceTable.ToUnix(b.StartUtc));
          WriteValues(w, b);
          w.WriteEndArray();
        }
        w.WriteEndArray();
        w.WriteStartArray("days");
        foreach (EnergyBucket b in history.Days) {
          w.WriteStartArray();
          w.WriteStringValue(b.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
          w.WriteNumberValue(Math.Round(b.LengthHours, 2));
          w.WriteNumberValue(SpotPriceTable.ToUnix(b.StartUtc));
          WriteValues(w, b);
          w.WriteEndArray();
        }
        w.WriteEndArray();
        w.WriteEndObject();
        w.Flush();
        return stream.ToArray();
      }
    }

    private static void WriteValues(Utf8JsonWriter w, EnergyBucket b) {
      w.WriteNumberValue(Math.Round(b.Seconds, 1));
      w.WriteNumberValue(Math.Round(b.Wh, 3));
      w.WriteNumberValue(Math.Round(b.CpuWh, 2));
      w.WriteNumberValue(Math.Round(b.GpuWh, 2));
      w.WriteNumberValue(Math.Round(b.RestWh, 2));
      w.WriteNumberValue(Math.Round(b.LossWh, 2));
      w.WriteNumberValue(Math.Round(b.MonitorWh, 2));
      w.WriteNumberValue(Math.Round(b.PeakW, 1));
      w.WriteNumberValue(Math.Round(b.Cost, 6));
      w.WriteNumberValue(Math.Round(b.PricedWh, 3));
      w.WriteNumberValue(Math.Round(b.IdleSeconds, 0));
      w.WriteNumberValue(Math.Round(b.IdleWh, 2));
      w.WriteNumberValue(Math.Round(b.HeavySeconds, 0));
      w.WriteNumberValue(Math.Round(b.HeavyWh, 2));
    }

    /// <summary>Thrown for a file that is not an energy history or is damaged.</summary>
    public sealed class CorruptHistoryException : Exception {
      public CorruptHistoryException(string message) : base(message) { }
    }

    /// <summary>Thrown for a file written by a newer version, which must not be overwritten.</summary>
    public sealed class NewerVersionException : Exception {
      public NewerVersionException(int version) : base("The energy history was written by a newer version (format " +
        version.ToString(CultureInfo.InvariantCulture) + ").") {
        Version = version;
      }

      public int Version { get; }
    }

    public static EnergyHistory Deserialize(byte[] data) {
      JsonDocument document;
      try {
        document = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 16 });
      } catch (JsonException ex) {
        throw new CorruptHistoryException("The energy history is damaged: " + ex.Message);
      }
      using (document) {
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
          !root.TryGetProperty("format", out JsonElement format) || format.ValueKind != JsonValueKind.String ||
          format.GetString() != FormatName)
          throw new CorruptHistoryException("Not an energy history file.");
        int version = root.TryGetProperty("version", out JsonElement v) && v.ValueKind == JsonValueKind.Number &&
          v.TryGetInt32(out int parsed) ? parsed : 0;
        if (version > EnergyHistory.FormatVersion)
          throw new NewerVersionException(version);
        if (version < 1)
          throw new CorruptHistoryException("Unknown energy history format version.");
        try {
          return Read(root);
        } catch (Exception ex) when (ex is InvalidOperationException || ex is FormatException ||
          ex is OverflowException || ex is IndexOutOfRangeException || ex is ArgumentException) {
          throw new CorruptHistoryException("The energy history is damaged: " + ex.Message);
        }
      }
    }

    private static EnergyHistory Read(JsonElement root) {
      EnergyHistory history = new EnergyHistory {
        CreatedUtc = ReadUtc(root, "created") ?? DateTime.UtcNow,
        Currency = root.TryGetProperty("currency", out JsonElement c) && c.ValueKind == JsonValueKind.String
          ? c.GetString() : null
      };
      if (root.TryGetProperty("hours", out JsonElement hours) && hours.ValueKind == JsonValueKind.Array) {
        foreach (JsonElement row in hours.EnumerateArray()) {
          if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() < Fields)
            continue;
          EnergyBucket b = new EnergyBucket {
            StartUtc = DateTime.UnixEpoch.AddSeconds(row[0].GetInt64())
          };
          if (ReadValues(row, 1, b))
            history.MergeHour(b);
        }
      }
      if (root.TryGetProperty("days", out JsonElement days) && days.ValueKind == JsonValueKind.Array) {
        foreach (JsonElement row in days.EnumerateArray()) {
          if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() < Fields + 2 ||
            row[0].ValueKind != JsonValueKind.String ||
            !DateTime.TryParseExact(row[0].GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
              DateTimeStyles.None, out DateTime date))
            continue;
          EnergyBucket b = new EnergyBucket {
            Day = date,
            LengthHours = Math.Min(26, Math.Max(2, row[1].GetDouble())),
            StartUtc = DateTime.UnixEpoch.AddSeconds(row[2].GetInt64())
          };
          if (ReadValues(row, 3, b))
            history.MergeDay(b);
        }
      }
      return history;
    }

    private static bool ReadValues(JsonElement row, int i, EnergyBucket b) {
      b.Seconds = Positive(row[i]);
      b.Wh = Positive(row[i + 1]);
      b.CpuWh = Positive(row[i + 2]);
      b.GpuWh = Positive(row[i + 3]);
      b.RestWh = Positive(row[i + 4]);
      b.LossWh = Positive(row[i + 5]);
      b.MonitorWh = Positive(row[i + 6]);
      b.PeakW = Positive(row[i + 7]);
      b.Cost = Finite(row[i + 8]);
      b.PricedWh = Math.Min(b.Wh, Positive(row[i + 9]));
      b.IdleSeconds = Positive(row[i + 10]);
      b.IdleWh = Positive(row[i + 11]);
      b.HeavySeconds = Positive(row[i + 12]);
      b.HeavyWh = Positive(row[i + 13]);
      // A bucket covers at most its own length of clock time, but a clock set
      // back within the hour makes it count real seconds twice: keep the
      // energy (it was used) and cap the time, rather than drop the hour.
      double length = b.LengthHours * 3600;
      if (b.Seconds > length + 60) {
        double k = length / b.Seconds;
        b.Seconds = length;
        b.IdleSeconds *= k;
        b.HeavySeconds *= k;
      }
      return b.Wh < 1e7;
    }

    private static double Positive(JsonElement e) {
      double v = e.GetDouble();
      return double.IsFinite(v) && v > 0 ? v : 0;
    }

    private static double Finite(JsonElement e) {
      double v = e.GetDouble();
      return double.IsFinite(v) ? v : 0;
    }

    private static string Utc(DateTime value) {
      return DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",
        CultureInfo.InvariantCulture);
    }

    private static DateTime? ReadUtc(JsonElement parent, string name) {
      if (!parent.TryGetProperty(name, out JsonElement e) || e.ValueKind != JsonValueKind.String)
        return null;
      return DateTime.TryParseExact(e.GetString(), "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime value)
        ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : (DateTime?)null;
    }

    /// <summary>Writes atomically, keeping the previous file as ".bak".</summary>
    public static void WriteFile(string path, byte[] data) {
      Health.CoolingStore.WriteFile(path, data);
    }
  }
}
