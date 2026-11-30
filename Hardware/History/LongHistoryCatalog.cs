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
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.History {

  /// <summary>
  /// A recorded series: one sensor, keyed by its identifier so a renamed
  /// sensor or a corrected reading stays the same series.
  /// </summary>
  public sealed class HistorySeriesInfo {

    internal HistorySeriesInfo(int id, string sensor) {
      Id = id;
      Sensor = sensor;
    }

    /// <summary>The number the data files use for this series.</summary>
    public int Id { get; }

    /// <summary>The sensor's identifier, such as "/intelcpu/0/temperature/22".</summary>
    public string Sensor { get; }

    /// <summary>The sensor's name when it was last seen (it may have been renamed since).</summary>
    public string Name { get; internal set; } = "";
    public string HardwareName { get; internal set; } = "";
    public SensorType SensorType { get; internal set; }
    public int Decimals { get; internal set; } = 1;

    /// <summary>
    /// The load that decides the load band of this series (the processor's
    /// for its temperature, the graphics card's for its own), or null.
    /// </summary>
    public string? Load { get; internal set; }

    /// <summary>A second load; the higher of the two counts (drives follow both chips).</summary>
    public string? ExtraLoad { get; internal set; }

    /// <summary>Which part it belongs to: "cpu", "gpu", "drive", "fan", "pc" or "other".</summary>
    public string Part { get; internal set; } = "other";

    public DateTime FirstUtc { get; internal set; }
    public DateTime LastUtc { get; internal set; }

    internal HistorySeriesInfo Copy() {
      return (HistorySeriesInfo)MemberwiseClone();
    }
  }

  /// <summary>
  /// history\series.json: which number stands for which sensor. Small,
  /// written atomically (with a ".bak") only when a series is added or a
  /// name changes. Not thread-safe; the service guards it.
  /// </summary>
  internal sealed class LongHistoryCatalog {

    public const string FileName = "series.json";
    public const string FormatName = "ohm-history-series";
    public const int FormatVersion = 1;

    private readonly Dictionary<string, HistorySeriesInfo> bySensor =
      new Dictionary<string, HistorySeriesInfo>(StringComparer.Ordinal);
    private readonly Dictionary<int, HistorySeriesInfo> byId = new Dictionary<int, HistorySeriesInfo>();
    private int nextId = 1;

    public bool Dirty { get; set; }

    public int Count { get { return byId.Count; } }

    public IEnumerable<HistorySeriesInfo> All { get { return byId.Values; } }

    public HistorySeriesInfo? Find(string sensor) {
      return bySensor.TryGetValue(sensor, out HistorySeriesInfo? info) ? info : null;
    }

    public HistorySeriesInfo? Find(int id) {
      return byId.TryGetValue(id, out HistorySeriesInfo? info) ? info : null;
    }

    /// <summary>The series of a sensor, created on first use.</summary>
    public HistorySeriesInfo GetOrAdd(string sensor, DateTime nowUtc) {
      if (bySensor.TryGetValue(sensor, out HistorySeriesInfo? info))
        return info;
      info = new HistorySeriesInfo(nextId++, sensor) { FirstUtc = nowUtc, LastUtc = nowUtc };
      bySensor.Add(sensor, info);
      byId.Add(info.Id, info);
      Dirty = true;
      return info;
    }

    public void Clear() {
      bySensor.Clear();
      byId.Clear();
      nextId = 1;
      Dirty = true;
    }

    // ---- file -----------------------------------------------------------------------

    public byte[] ToBytes() {
      using (MemoryStream memory = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(memory, new JsonWriterOptions { Indented = true })) {
        w.WriteStartObject();
        w.WriteString("format", FormatName);
        w.WriteNumber("version", FormatVersion);
        w.WriteNumber("next", nextId);
        w.WriteStartArray("series");
        List<HistorySeriesInfo> list = new List<HistorySeriesInfo>(byId.Values);
        list.Sort((a, b) => a.Id.CompareTo(b.Id));
        foreach (HistorySeriesInfo s in list) {
          w.WriteStartObject();
          w.WriteNumber("id", s.Id);
          w.WriteString("sensor", s.Sensor);
          w.WriteString("name", s.Name);
          w.WriteString("hardware", s.HardwareName);
          w.WriteString("type", s.SensorType.ToString());
          w.WriteNumber("decimals", s.Decimals);
          w.WriteString("part", s.Part);
          if (s.Load != null)
            w.WriteString("load", s.Load);
          if (s.ExtraLoad != null)
            w.WriteString("load2", s.ExtraLoad);
          w.WriteString("first", HealthFile.Utc(s.FirstUtc));
          w.WriteString("last", HealthFile.Utc(s.LastUtc));
          w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
        w.Flush();
        return memory.ToArray();
      }
    }

    /// <summary>Reads a catalog; throws <see cref="HealthFile.CorruptException"/> or a newer-version exception.</summary>
    public static LongHistoryCatalog Parse(byte[] data) {
      return HealthFile.Parse(data, FormatName, FormatVersion, (root, version) => {
        LongHistoryCatalog catalog = new LongHistoryCatalog();
        int next = HealthFile.ReadInt(root, "next");
        if (root.TryGetProperty("series", out JsonElement array) && array.ValueKind == JsonValueKind.Array) {
          foreach (JsonElement e in array.EnumerateArray()) {
            int id = HealthFile.ReadInt(e, "id");
            string? sensor = HealthFile.ReadString(e, "sensor");
            if (id <= 0 || string.IsNullOrEmpty(sensor) || catalog.byId.ContainsKey(id) ||
              catalog.bySensor.ContainsKey(sensor))
              continue;
            HistorySeriesInfo info = new HistorySeriesInfo(id, sensor) {
              Name = HealthFile.ReadString(e, "name") ?? "",
              HardwareName = HealthFile.ReadString(e, "hardware") ?? "",
              SensorType = Enum.TryParse(HealthFile.ReadString(e, "type"), out SensorType type) ? type
                : SensorType.Temperature,
              Decimals = LongHistoryFormat.ClampDecimals(HealthFile.ReadInt(e, "decimals")),
              Part = HealthFile.ReadString(e, "part") ?? "other",
              Load = HealthFile.ReadString(e, "load"),
              ExtraLoad = HealthFile.ReadString(e, "load2"),
              FirstUtc = HealthFile.ReadUtc(e, "first") ?? DateTime.UtcNow,
              LastUtc = HealthFile.ReadUtc(e, "last") ?? DateTime.UtcNow
            };
            catalog.bySensor.Add(sensor, info);
            catalog.byId.Add(id, info);
            next = Math.Max(next, id + 1);
          }
        }
        catalog.nextId = Math.Max(1, next);
        return catalog;
      });
    }
  }
}
