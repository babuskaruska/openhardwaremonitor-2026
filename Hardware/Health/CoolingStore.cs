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

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>
  /// Reads and writes the history file: compact JSON, one object per
  /// component with its days, each day with up to four band objects.
  /// Statistics are [count, mean, m2, max]; histograms are sparse
  /// [bin, count] pairs. Saving writes a temporary file and replaces the old
  /// one, keeping the previous file as ".bak"; loading falls back to it.
  /// </summary>
  internal static class CoolingStore {

    public const string FormatName = "ohm-cooling-history";

    private static readonly string[] KindKeys = { "cpu", "gpu", "drive", "vrm", "chipset", "memory" };

    // ---- writing ----------------------------------------------------------------

    /// <summary>
    /// Serializes <paramref name="history"/>; <paramref name="today"/> holds
    /// partial days not yet in the records, merged into the output only.
    /// </summary>
    public static byte[] Serialize(CoolingHistory history, IReadOnlyDictionary<ComponentRecord, DayRecord>? today,
      DateTime savedUtc) {
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        w.WriteStartObject();
        w.WriteString("format", FormatName);
        w.WriteNumber("version", CoolingHistory.FormatVersion);
        w.WriteString("saved", Utc(savedUtc));
        w.WriteString("created", Utc(history.CreatedUtc));
        w.WriteStartObject("ambient");
        if (history.AmbientId != null)
          w.WriteString("id", history.AmbientId);
        if (history.AmbientName != null)
          w.WriteString("name", history.AmbientName);
        w.WriteNumber("epoch", history.AmbientEpoch);
        w.WriteEndObject();

        w.WriteStartArray("components");
        foreach (ComponentRecord c in history.Components) {
          w.WriteStartObject();
          w.WriteString("id", c.Id);
          w.WriteString("kind", KindKeys[(int)c.Kind]);
          w.WriteString("name", c.Name);
          w.WriteString("hardware", c.HardwareName);
          w.WriteString("sensor", c.SensorName);
          if (c.SecondaryName != null)
            w.WriteString("secondary", c.SecondaryName);
          if (c.FanName != null)
            w.WriteString("fan", c.FanName);
          w.WriteBoolean("power", c.HasPower);
          w.WriteString("firstSeen", Date(c.FirstSeen));
          w.WriteString("lastSeen", Utc(c.LastSeenUtc));
          w.WriteString("baselineStart", Date(c.BaselineStart));
          w.WriteBoolean("baselineFromUser", c.BaselineFromUser);
          if (c.LastNotifiedUtc.HasValue)
            w.WriteString("notified", Utc(c.LastNotifiedUtc.Value));
          w.WriteString("verdict", c.LastVerdict.ToString().ToLowerInvariant());

          w.WriteStartArray("days");
          DayRecord? partial = null;
          today?.TryGetValue(c, out partial);
          bool partialWritten = partial == null;
          foreach (DayRecord day in c.Days) {
            if (!partialWritten && partial!.Date < day.Date) {
              WriteDay(w, partial);
              partialWritten = true;
            }
            if (!partialWritten && partial!.Date == day.Date) {
              WriteDay(w, DayRecord.Merge(day, partial));
              partialWritten = true;
              continue;
            }
            WriteDay(w, day);
          }
          if (!partialWritten)
            WriteDay(w, partial!);
          w.WriteEndArray();
          w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WriteStartArray("events");
        foreach (EventRecord e in history.Events) {
          w.WriteStartObject();
          w.WriteString("time", Utc(e.TimeUtc));
          w.WriteString("date", Date(e.LocalDate));
          w.WriteString("kind", EventKey(e.Kind));
          if (e.ComponentId != null)
            w.WriteString("component", e.ComponentId);
          if (e.Note != null)
            w.WriteString("note", e.Note);
          if (e.Before.Count > 0) {
            w.WriteStartObject("before");
            foreach (KeyValuePair<string, BeforeValues> pair in e.Before) {
              w.WriteStartObject(pair.Key);
              w.WriteString("reference", pair.Value.Reference.ToString());
              w.WriteNumber("epoch", pair.Value.AmbientEpoch);
              WriteNumbers(w, "rise", pair.Value.Rise);
              WriteNumbers(w, "resistance", pair.Value.Resistance);
              w.WriteEndObject();
            }
            w.WriteEndObject();
          }
          w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WriteEndObject();
        w.Flush();
        return stream.ToArray();
      }
    }

    private static void WriteDay(Utf8JsonWriter w, DayRecord day) {
      w.WriteStartObject();
      w.WriteString("d", Date(day.Date));
      w.WriteNumber("e", day.AmbientEpoch);
      for (int b = 0; b < CoolingBands.Count; b++) {
        BandDay? band = day.Bands[b];
        if (band == null)
          continue;
        w.WriteStartObject(CoolingBands.Key((LoadBand)b));
        w.WriteNumber("s", Math.Round(band.Seconds, 1));
        WriteStats(w, "t", band.Temperature);
        WriteStats(w, "r", band.Rise);
        WriteStats(w, "a", band.Ambient);
        WriteStats(w, "p", band.Power);
        WriteStats(w, "f", band.Fan);
        WriteStats(w, "u", band.Duty);
        WriteStats(w, "g", band.Gap);
        WriteStats(w, "l", band.Load);
        WriteBins(w, "rh", band.RiseHistogram);
        WriteBins(w, "th", band.TemperatureHistogram);
        w.WriteEndObject();
      }
      w.WriteEndObject();
    }

    private static void WriteStats(Utf8JsonWriter w, string name, in RunningStats s) {
      if (s.Count == 0)
        return;
      w.WriteStartArray(name);
      w.WriteNumberValue(s.Count);
      w.WriteNumberValue(Math.Round(s.Mean, 3));
      w.WriteNumberValue(Math.Round(s.M2, 2));
      w.WriteNumberValue(Math.Round(s.Max, 2));
      w.WriteEndArray();
    }

    private static void WriteBins(Utf8JsonWriter w, string name, int[]? bins) {
      if (HistogramBins.IsEmpty(bins))
        return;
      w.WriteStartArray(name);
      for (int i = 0; i < bins!.Length; i++) {
        if (bins[i] == 0)
          continue;
        w.WriteNumberValue(i);
        w.WriteNumberValue(bins[i]);
      }
      w.WriteEndArray();
    }

    private static void WriteNumbers(Utf8JsonWriter w, string name, double[] values) {
      w.WriteStartArray(name);
      foreach (double v in values)
        if (double.IsNaN(v) || double.IsInfinity(v))
          w.WriteNullValue();
        else
          w.WriteNumberValue(Math.Round(v, 4));
      w.WriteEndArray();
    }

    private static string Utc(DateTime value) {
      return DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",
        CultureInfo.InvariantCulture);
    }

    private static string Date(DateTime value) {
      return value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static string EventKey(CoolingEventKind kind) {
      switch (kind) {
        case CoolingEventKind.BaselineReset: return "baseline";
        case CoolingEventKind.AmbientChanged: return "ambient";
        default: return "reset";
      }
    }

    // ---- reading ----------------------------------------------------------------

    /// <summary>Thrown for a file that is not a history file or is damaged.</summary>
    public sealed class CorruptHistoryException : Exception {
      public CorruptHistoryException(string message) : base(message) { }
    }

    /// <summary>Thrown for a file written by a newer version, which must not be overwritten blindly.</summary>
    public sealed class NewerVersionException : Exception {
      public NewerVersionException(int version) : base("The history file was written by a newer version (format " +
        version.ToString(CultureInfo.InvariantCulture) + ").") {
        Version = version;
      }

      public int Version { get; }
    }

    public static CoolingHistory Deserialize(byte[] data) {
      JsonDocument document;
      try {
        document = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 32 });
      } catch (JsonException ex) {
        throw new CorruptHistoryException("The history file is damaged: " + ex.Message);
      }
      using (document) {
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
          !root.TryGetProperty("format", out JsonElement format) || format.ValueKind != JsonValueKind.String ||
          format.GetString() != FormatName)
          throw new CorruptHistoryException("Not a cooling history file.");
        int version = root.TryGetProperty("version", out JsonElement v) && v.ValueKind == JsonValueKind.Number &&
          v.TryGetInt32(out int parsed) ? parsed : 0;
        if (version > CoolingHistory.FormatVersion)
          throw new NewerVersionException(version);
        if (version < 1)
          throw new CorruptHistoryException("Unknown history format version.");

        try {
          return Read(root);
        } catch (Exception ex) when (ex is InvalidOperationException || ex is KeyNotFoundException ||
          ex is ArgumentException || ex is OverflowException || ex is System.FormatException ||
          ex is IndexOutOfRangeException) {
          throw new CorruptHistoryException("The history file is damaged: " + ex.Message);
        }
      }
    }

    private static CoolingHistory Read(JsonElement root) {
      CoolingHistory history = new CoolingHistory {
        CreatedUtc = ReadUtc(root, "created") ?? DateTime.UtcNow
      };
      if (root.TryGetProperty("ambient", out JsonElement ambient) && ambient.ValueKind == JsonValueKind.Object) {
        history.AmbientId = ReadString(ambient, "id");
        history.AmbientName = ReadString(ambient, "name");
        history.AmbientEpoch = ReadInt(ambient, "epoch");
      }
      if (root.TryGetProperty("components", out JsonElement components) &&
        components.ValueKind == JsonValueKind.Array) {
        foreach (JsonElement c in components.EnumerateArray()) {
          string? id = ReadString(c, "id");
          int kind = Array.IndexOf(KindKeys, ReadString(c, "kind"));
          if (id == null || kind < 0 || history.Find(id) != null)
            continue;
          ComponentRecord record = new ComponentRecord(id, (CoolingComponentKind)kind) {
            Name = ReadString(c, "name") ?? "",
            HardwareName = ReadString(c, "hardware") ?? "",
            SensorName = ReadString(c, "sensor") ?? "",
            SecondaryName = ReadString(c, "secondary"),
            FanName = ReadString(c, "fan"),
            HasPower = c.TryGetProperty("power", out JsonElement p) && p.ValueKind == JsonValueKind.True,
            FirstSeen = ReadDate(c, "firstSeen") ?? DateTime.MaxValue.Date,
            LastSeenUtc = ReadUtc(c, "lastSeen") ?? DateTime.UtcNow,
            BaselineFromUser = c.TryGetProperty("baselineFromUser", out JsonElement f) &&
              f.ValueKind == JsonValueKind.True,
            LastNotifiedUtc = ReadUtc(c, "notified")
          };
          if (Enum.TryParse(ReadString(c, "verdict"), true, out CoolingVerdict verdict))
            record.LastVerdict = verdict;
          if (c.TryGetProperty("days", out JsonElement days) && days.ValueKind == JsonValueKind.Array)
            foreach (JsonElement day in days.EnumerateArray()) {
              DayRecord? parsed = ReadDay(day);
              if (parsed != null)
                record.AddDay(parsed);
            }
          // Missing dates fall back to the first recorded day.
          if (record.FirstSeen == DateTime.MaxValue.Date)
            record.FirstSeen = record.Days.Count > 0 ? record.Days[0].Date : DateTime.Today;
          record.BaselineStart = ReadDate(c, "baselineStart") ?? record.FirstSeen;
          history.Components.Add(record);
        }
      }
      if (root.TryGetProperty("events", out JsonElement events) && events.ValueKind == JsonValueKind.Array) {
        foreach (JsonElement e in events.EnumerateArray()) {
          DateTime? time = ReadUtc(e, "time");
          CoolingEventKind? kind = ReadString(e, "kind") switch {
            "baseline" => CoolingEventKind.BaselineReset,
            "ambient" => CoolingEventKind.AmbientChanged,
            "reset" => CoolingEventKind.DataReset,
            _ => null
          };
          if (!time.HasValue || !kind.HasValue)
            continue;
          EventRecord record = new EventRecord(time.Value, kind.Value, ReadString(e, "component"),
            ReadString(e, "note")) { LocalDate = ReadDate(e, "date") ?? time.Value.Date };
          if (e.TryGetProperty("before", out JsonElement before) && before.ValueKind == JsonValueKind.Object)
            foreach (JsonProperty item in before.EnumerateObject()) {
              if (item.Value.ValueKind != JsonValueKind.Object ||
                !Enum.TryParse(ReadString(item.Value, "reference"), out CoolingReference reference))
                continue;
              BeforeValues values = new BeforeValues(reference, ReadInt(item.Value, "epoch"));
              ReadNumbers(item.Value, "rise", values.Rise);
              ReadNumbers(item.Value, "resistance", values.Resistance);
              record.Before[item.Name] = values;
            }
          history.Events.Add(record);
        }
      }
      return history;
    }

    private static DayRecord? ReadDay(JsonElement day) {
      if (day.ValueKind != JsonValueKind.Object)
        return null;
      DateTime? date = ReadDate(day, "d");
      if (!date.HasValue)
        return null;
      BandDay?[] bands = new BandDay?[CoolingBands.Count];
      bool any = false;
      for (int b = 0; b < CoolingBands.Count; b++) {
        if (!day.TryGetProperty(CoolingBands.Key((LoadBand)b), out JsonElement band) ||
          band.ValueKind != JsonValueKind.Object)
          continue;
        RunningStats t = ReadStats(band, "t");
        if (t.Count == 0)
          continue;
        bands[b] = new BandDay(band.TryGetProperty("s", out JsonElement s) && s.ValueKind == JsonValueKind.Number
          ? Math.Max(0, s.GetDouble()) : 0,
          t, ReadStats(band, "r"), ReadStats(band, "a"), ReadStats(band, "p"), ReadStats(band, "f"),
          ReadStats(band, "u"), ReadStats(band, "g"), ReadStats(band, "l"),
          ReadBins(band, "rh"), ReadBins(band, "th"));
        any = true;
      }
      return any ? new DayRecord(date.Value, ReadInt(day, "e"), bands) : null;
    }

    private static RunningStats ReadStats(JsonElement parent, string name) {
      if (!parent.TryGetProperty(name, out JsonElement a) || a.ValueKind != JsonValueKind.Array ||
        a.GetArrayLength() != 4)
        return default;
      long n = a[0].GetInt64();
      double mean = a[1].GetDouble(), m2 = a[2].GetDouble(), max = a[3].GetDouble();
      if (n <= 0 || double.IsNaN(mean) || m2 < 0)
        return default;
      return new RunningStats(n, mean, m2, max);
    }

    private static int[]? ReadBins(JsonElement parent, string name) {
      if (!parent.TryGetProperty(name, out JsonElement a) || a.ValueKind != JsonValueKind.Array)
        return null;
      int[] bins = new int[HistogramBins.Bins];
      int length = a.GetArrayLength();
      for (int i = 0; i + 1 < length; i += 2) {
        int bin = a[i].GetInt32();
        int count = a[i + 1].GetInt32();
        if (bin >= 0 && bin < bins.Length && count > 0)
          bins[bin] += count;
      }
      return HistogramBins.IsEmpty(bins) ? null : bins;
    }

    private static void ReadNumbers(JsonElement parent, string name, double[] target) {
      if (!parent.TryGetProperty(name, out JsonElement a) || a.ValueKind != JsonValueKind.Array)
        return;
      int i = 0;
      foreach (JsonElement item in a.EnumerateArray()) {
        if (i >= target.Length)
          break;
        target[i++] = item.ValueKind == JsonValueKind.Number ? item.GetDouble() : double.NaN;
      }
    }

    private static string? ReadString(JsonElement parent, string name) {
      return parent.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.String
        ? e.GetString() : null;
    }

    private static int ReadInt(JsonElement parent, string name) {
      return parent.TryGetProperty(name, out JsonElement e) && e.ValueKind == JsonValueKind.Number &&
        e.TryGetInt32(out int value) ? value : 0;
    }

    private static DateTime? ReadDate(JsonElement parent, string name) {
      string? text = ReadString(parent, name);
      return text != null && DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture,
        DateTimeStyles.None, out DateTime value) ? value : (DateTime?)null;
    }

    private static DateTime? ReadUtc(JsonElement parent, string name) {
      string? text = ReadString(parent, name);
      return text != null && DateTime.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime value)
        ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : (DateTime?)null;
    }

    // ---- files ------------------------------------------------------------------

    /// <summary>Writes atomically: a temporary file, then a replace that keeps the old file as ".bak".</summary>
    public static void WriteFile(string path, byte[] data) {
      string? directory = Path.GetDirectoryName(path);
      if (!string.IsNullOrEmpty(directory))
        Directory.CreateDirectory(directory);
      string temporary = path + ".tmp";
      using (FileStream stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None,
        4096, FileOptions.WriteThrough)) {
        stream.Write(data, 0, data.Length);
        stream.Flush(true);
      }
      if (File.Exists(path)) {
        try {
          File.Replace(temporary, path, path + ".bak", true);
          return;
        } catch (IOException) {
          // Some file systems cannot replace; fall back to a move.
        } catch (PlatformNotSupportedException) {
        }
      }
      File.Move(temporary, path, true);
    }
  }
}
