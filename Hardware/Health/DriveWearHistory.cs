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

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>
  /// One drive on one local day: the last reading of each health counter.
  /// NaN where the drive does not report it. A struct, so today's row is
  /// updated in place without allocating.
  /// </summary>
  internal struct DriveDay {
    public DateTime Date;
    /// <summary>Host writes over the drive's life, GB as the drive's sensor reports them.</summary>
    public double Written;
    /// <summary>Remaining life, % (100 minus "percentage used").</summary>
    public double Life;
    public double Spare;
    public double SpareThreshold;
    public double MediaErrors;
    public double UnsafeShutdowns;
    public double ThrottleEvents;
    public double PowerOnHours;
    /// <summary>The highest temperature of the day, °C.</summary>
    public double MaxTemperature;

    public static DriveDay Empty(DateTime date) {
      return new DriveDay {
        Date = date, Written = double.NaN, Life = double.NaN, Spare = double.NaN, SpareThreshold = double.NaN,
        MediaErrors = double.NaN, UnsafeShutdowns = double.NaN, ThrottleEvents = double.NaN,
        PowerOnHours = double.NaN, MaxTemperature = double.NaN
      };
    }
  }

  /// <summary>The moment the drive's wear indicator moved one step: what had been written then.</summary>
  internal struct WearStep {
    public DateTime Date;
    public double Written;
    public double Life;

    public WearStep(DateTime date, double written, double life) {
      Date = date;
      Written = written;
      Life = life;
    }
  }

  /// <summary>Everything remembered about one drive.</summary>
  internal sealed class DriveRecord {

    public DriveRecord(string id, string name) {
      Id = id;
      Name = name;
    }

    /// <summary>The hardware identifier, such as "/nvme/0".</summary>
    public string Id;
    public string Name;
    public double CapacityGigabytes = double.NaN;
    public DateTime FirstSeen;
    public DateTime LastSeenUtc;
    public readonly List<DriveDay> Days = new List<DriveDay>();
    public readonly List<WearStep> Steps = new List<WearStep>();

    /// <summary>The last known remaining life, NaN when never read.</summary>
    public double LastLife {
      get {
        for (int i = Days.Count - 1; i >= 0; i--)
          if (!double.IsNaN(Days[i].Life))
            return Days[i].Life;
        return double.NaN;
      }
    }
  }

  internal sealed class DriveWearHistory {

    public const int FormatVersion = 1;
    public const string FormatName = "ohm-drive-wear";

    public DateTime CreatedUtc;
    public readonly List<DriveRecord> Drives = new List<DriveRecord>();

    public DriveRecord? Find(string id) {
      foreach (DriveRecord drive in Drives)
        if (drive.Id == id)
          return drive;
      return null;
    }

    /// <summary>A copy that saving and evaluation can read outside the lock (days are structs).</summary>
    public DriveWearHistory Copy() {
      DriveWearHistory copy = new DriveWearHistory { CreatedUtc = CreatedUtc };
      foreach (DriveRecord d in Drives) {
        DriveRecord c = new DriveRecord(d.Id, d.Name) {
          CapacityGigabytes = d.CapacityGigabytes, FirstSeen = d.FirstSeen, LastSeenUtc = d.LastSeenUtc
        };
        c.Days.AddRange(d.Days);
        c.Steps.AddRange(d.Steps);
        copy.Drives.Add(c);
      }
      return copy;
    }

    // ---- file -----------------------------------------------------------------------

    public byte[] Serialize(DateTime savedUtc) {
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        w.WriteStartObject();
        w.WriteString("format", FormatName);
        w.WriteNumber("version", FormatVersion);
        w.WriteString("saved", HealthFile.Utc(savedUtc));
        w.WriteString("created", HealthFile.Utc(CreatedUtc));
        w.WriteStartArray("drives");
        foreach (DriveRecord d in Drives) {
          w.WriteStartObject();
          w.WriteString("id", d.Id);
          w.WriteString("name", d.Name);
          HealthFile.WriteNumber(w, "capacity", d.CapacityGigabytes, 1);
          w.WriteString("firstSeen", HealthFile.Date(d.FirstSeen));
          w.WriteString("lastSeen", HealthFile.Utc(d.LastSeenUtc));
          // [date, written GB, life %, spare %, spare threshold %, media errors,
          //  unsafe shutdowns, throttle events, power-on hours, max °C]
          w.WriteStartArray("days");
          foreach (DriveDay day in d.Days) {
            w.WriteStartArray();
            w.WriteStringValue(HealthFile.Date(day.Date));
            HealthFile.WriteNumber(w, day.Written, 3);
            HealthFile.WriteNumber(w, day.Life, 1);
            HealthFile.WriteNumber(w, day.Spare, 1);
            HealthFile.WriteNumber(w, day.SpareThreshold, 1);
            HealthFile.WriteNumber(w, day.MediaErrors, 0);
            HealthFile.WriteNumber(w, day.UnsafeShutdowns, 0);
            HealthFile.WriteNumber(w, day.ThrottleEvents, 0);
            HealthFile.WriteNumber(w, day.PowerOnHours, 0);
            HealthFile.WriteNumber(w, day.MaxTemperature, 1);
            w.WriteEndArray();
          }
          w.WriteEndArray();
          // [date, written GB, life %]
          w.WriteStartArray("steps");
          foreach (WearStep step in d.Steps) {
            w.WriteStartArray();
            w.WriteStringValue(HealthFile.Date(step.Date));
            HealthFile.WriteNumber(w, step.Written, 3);
            HealthFile.WriteNumber(w, step.Life, 1);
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

    public static DriveWearHistory Deserialize(byte[] data) {
      return HealthFile.Parse(data, FormatName, FormatVersion, (root, version) => {
        DriveWearHistory history = new DriveWearHistory {
          CreatedUtc = HealthFile.ReadUtc(root, "created") ?? DateTime.UtcNow
        };
        if (!root.TryGetProperty("drives", out JsonElement drives) || drives.ValueKind != JsonValueKind.Array)
          return history;
        foreach (JsonElement d in drives.EnumerateArray()) {
          string? id = HealthFile.ReadString(d, "id");
          if (id == null || history.Find(id) != null)
            continue;
          DriveRecord record = new DriveRecord(id, HealthFile.ReadString(d, "name") ?? id) {
            CapacityGigabytes = HealthFile.ReadDouble(d, "capacity"),
            LastSeenUtc = HealthFile.ReadUtc(d, "lastSeen") ?? DateTime.UtcNow
          };
          if (d.TryGetProperty("days", out JsonElement days) && days.ValueKind == JsonValueKind.Array)
            foreach (JsonElement row in days.EnumerateArray()) {
              if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() < 1)
                continue;
              DateTime? date = HealthFile.ParseDate(row[0].ValueKind == JsonValueKind.String ? row[0].GetString() : null);
              if (!date.HasValue || (record.Days.Count > 0 && date.Value <= record.Days[record.Days.Count - 1].Date))
                continue;
              record.Days.Add(new DriveDay {
                Date = date.Value,
                Written = HealthFile.At(row, 1),
                Life = HealthFile.At(row, 2),
                Spare = HealthFile.At(row, 3),
                SpareThreshold = HealthFile.At(row, 4),
                MediaErrors = HealthFile.At(row, 5),
                UnsafeShutdowns = HealthFile.At(row, 6),
                ThrottleEvents = HealthFile.At(row, 7),
                PowerOnHours = HealthFile.At(row, 8),
                MaxTemperature = HealthFile.At(row, 9)
              });
            }
          if (d.TryGetProperty("steps", out JsonElement steps) && steps.ValueKind == JsonValueKind.Array)
            foreach (JsonElement row in steps.EnumerateArray()) {
              if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() < 3)
                continue;
              DateTime? date = HealthFile.ParseDate(row[0].ValueKind == JsonValueKind.String ? row[0].GetString() : null);
              double written = HealthFile.At(row, 1), life = HealthFile.At(row, 2);
              if (date.HasValue && !double.IsNaN(written) && !double.IsNaN(life))
                record.Steps.Add(new WearStep(date.Value, written, life));
            }
          record.FirstSeen = HealthFile.ReadDate(d, "firstSeen") ??
            (record.Days.Count > 0 ? record.Days[0].Date : DateTime.Today);
          history.Drives.Add(record);
        }
        return history;
      });
    }
  }
}
