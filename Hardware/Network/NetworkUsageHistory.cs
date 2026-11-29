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

namespace OpenHardwareMonitor.Hardware.Network {

  /// <summary>Bytes moved by one adapter on one local day. A struct: updated in place.</summary>
  internal struct UsageDay {
    public DateTime Date;
    public double Down;
    public double Up;

    public UsageDay(DateTime date, double down, double up) {
      Date = date;
      Down = down;
      Up = up;
    }
  }

  /// <summary>One adapter's days, and where its counters stood at the last reading.</summary>
  internal sealed class AdapterRecord {

    public AdapterRecord(string id, string name) {
      Id = id;
      Name = name;
    }

    /// <summary>The hardware identifier, "/nic/{guid}": stable across restarts.</summary>
    public readonly string Id;
    public string Name;
    public DateTime FirstSeen;
    public DateTime LastSeenUtc;

    /// <summary>The interface counters (GB since boot) at the last reading, NaN before any.</summary>
    public double CounterDown = double.NaN;
    public double CounterUp = double.NaN;

    /// <summary>When the computer started, as of the last reading: tells a restart of the app from a reboot.</summary>
    public DateTime CounterBootUtc;

    /// <summary>Windows' boot counter at the last reading (it goes up by one at every boot); null when unknown.</summary>
    public long? CounterBootId;

    public readonly List<UsageDay> Days = new List<UsageDay>();
  }

  internal sealed class NetworkUsageHistory {

    public const int FormatVersion = 1;
    public const string FormatName = "ohm-network-usage";

    public DateTime CreatedUtc;
    public readonly List<AdapterRecord> Adapters = new List<AdapterRecord>();

    /// <summary>The billing cycle (its first day) of the last 80 % and 100 % notifications.</summary>
    public DateTime? Notified80;
    public DateTime? Notified100;

    public AdapterRecord? Find(string id) {
      foreach (AdapterRecord a in Adapters)
        if (a.Id == id)
          return a;
      return null;
    }

    public NetworkUsageHistory Copy() {
      NetworkUsageHistory copy = new NetworkUsageHistory {
        CreatedUtc = CreatedUtc, Notified80 = Notified80, Notified100 = Notified100
      };
      foreach (AdapterRecord a in Adapters) {
        AdapterRecord c = new AdapterRecord(a.Id, a.Name) {
          FirstSeen = a.FirstSeen, LastSeenUtc = a.LastSeenUtc, CounterDown = a.CounterDown,
          CounterUp = a.CounterUp, CounterBootUtc = a.CounterBootUtc, CounterBootId = a.CounterBootId
        };
        c.Days.AddRange(a.Days);
        copy.Adapters.Add(c);
      }
      return copy;
    }

    public byte[] Serialize(DateTime savedUtc) {
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        w.WriteStartObject();
        w.WriteString("format", FormatName);
        w.WriteNumber("version", FormatVersion);
        w.WriteString("saved", HealthFile.Utc(savedUtc));
        w.WriteString("created", HealthFile.Utc(CreatedUtc));
        if (Notified80.HasValue)
          w.WriteString("notified80", HealthFile.Date(Notified80.Value));
        if (Notified100.HasValue)
          w.WriteString("notified100", HealthFile.Date(Notified100.Value));
        w.WriteStartArray("adapters");
        foreach (AdapterRecord a in Adapters) {
          w.WriteStartObject();
          w.WriteString("id", a.Id);
          w.WriteString("name", a.Name);
          w.WriteString("firstSeen", HealthFile.Date(a.FirstSeen));
          w.WriteString("lastSeen", HealthFile.Utc(a.LastSeenUtc));
          w.WriteStartObject("counters");
          HealthFile.WriteNumber(w, "down", a.CounterDown, 9);
          HealthFile.WriteNumber(w, "up", a.CounterUp, 9);
          w.WriteString("boot", HealthFile.Utc(a.CounterBootUtc));
          if (a.CounterBootId.HasValue)
            w.WriteNumber("bootId", a.CounterBootId.Value);
          w.WriteEndObject();
          // [date, bytes down, bytes up]
          w.WriteStartArray("days");
          foreach (UsageDay day in a.Days) {
            w.WriteStartArray();
            w.WriteStringValue(HealthFile.Date(day.Date));
            w.WriteNumberValue(Math.Round(day.Down));
            w.WriteNumberValue(Math.Round(day.Up));
            w.WriteEndArray();
          }
          w.WriteEndArray();
          w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
        w.Flush();
        return stream.ToArray();
      }
    }

    public static NetworkUsageHistory Deserialize(byte[] data) {
      return HealthFile.Parse(data, FormatName, FormatVersion, (root, version) => {
        NetworkUsageHistory history = new NetworkUsageHistory {
          CreatedUtc = HealthFile.ReadUtc(root, "created") ?? DateTime.UtcNow,
          Notified80 = HealthFile.ReadDate(root, "notified80"),
          Notified100 = HealthFile.ReadDate(root, "notified100")
        };
        if (!root.TryGetProperty("adapters", out JsonElement adapters) || adapters.ValueKind != JsonValueKind.Array)
          return history;
        foreach (JsonElement a in adapters.EnumerateArray()) {
          string? id = HealthFile.ReadString(a, "id");
          if (id == null || history.Find(id) != null)
            continue;
          AdapterRecord record = new AdapterRecord(id, HealthFile.ReadString(a, "name") ?? id) {
            LastSeenUtc = HealthFile.ReadUtc(a, "lastSeen") ?? DateTime.UtcNow
          };
          if (a.TryGetProperty("counters", out JsonElement counters) && counters.ValueKind == JsonValueKind.Object) {
            record.CounterDown = HealthFile.ReadDouble(counters, "down");
            record.CounterUp = HealthFile.ReadDouble(counters, "up");
            record.CounterBootUtc = HealthFile.ReadUtc(counters, "boot") ?? default;
            if (counters.TryGetProperty("bootId", out JsonElement bootId) && bootId.ValueKind == JsonValueKind.Number &&
              bootId.TryGetInt64(out long id64) && id64 >= 0)
              record.CounterBootId = id64;
          }
          if (a.TryGetProperty("days", out JsonElement days) && days.ValueKind == JsonValueKind.Array)
            foreach (JsonElement row in days.EnumerateArray()) {
              if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() < 3 ||
                row[0].ValueKind != JsonValueKind.String)
                continue;
              DateTime? date = HealthFile.ParseDate(row[0].GetString());
              double down = HealthFile.At(row, 1), up = HealthFile.At(row, 2);
              if (!date.HasValue || double.IsNaN(down) || double.IsNaN(up) || down < 0 || up < 0 ||
                (record.Days.Count > 0 && date.Value <= record.Days[record.Days.Count - 1].Date))
                continue;
              record.Days.Add(new UsageDay(date.Value, down, up));
            }
          record.FirstSeen = HealthFile.ReadDate(a, "firstSeen") ??
            (record.Days.Count > 0 ? record.Days[0].Date : DateTime.Today);
          history.Adapters.Add(record);
        }
        return history;
      });
    }
  }
}
