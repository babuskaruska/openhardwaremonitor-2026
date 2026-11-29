/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>One component's statistics for one local calendar day, per band. Immutable.</summary>
  internal sealed class DayRecord {

    public DayRecord(DateTime date, int ambientEpoch, BandDay?[] bands) {
      Date = date.Date;
      AmbientEpoch = ambientEpoch;
      Bands = bands;
    }

    /// <summary>The local date (time of day zero, kind unspecified).</summary>
    public readonly DateTime Date;

    /// <summary>Which ambient sensor the rise values refer to (see <see cref="CoolingHistory.AmbientEpoch"/>).</summary>
    public readonly int AmbientEpoch;

    /// <summary>Indexed by <see cref="LoadBand"/>; null where the band had no steady time.</summary>
    public readonly BandDay?[] Bands;

    public BandDay? this[LoadBand band] {
      get { return Bands[(int)band]; }
    }

    public static DayRecord Merge(DayRecord a, DayRecord b) {
      BandDay?[] bands = new BandDay?[CoolingBands.Count];
      for (int i = 0; i < bands.Length; i++)
        bands[i] = a.Bands[i] == null && b.Bands[i] == null ? null
          : BandDay.Merge(a.Bands[i], b.Bands[i]);
      return new DayRecord(a.Date, Math.Max(a.AmbientEpoch, b.AmbientEpoch), bands);
    }
  }

  /// <summary>
  /// Everything remembered about one component. Mutated only under the
  /// service lock; readers copy <see cref="Days"/> under it, and the day
  /// records themselves are immutable.
  /// </summary>
  internal sealed class ComponentRecord {

    public ComponentRecord(string id, CoolingComponentKind kind) {
      Id = id;
      Kind = kind;
    }

    public readonly string Id;
    public readonly CoolingComponentKind Kind;
    public string Name = "";
    public string HardwareName = "";
    public string SensorName = "";
    public string? SecondaryName;
    public string? FanName;
    public bool HasPower;
    public DateTime FirstSeen;
    public DateTime LastSeenUtc;

    /// <summary>The first local date the current baseline may use.</summary>
    public DateTime BaselineStart;

    /// <summary>True when the user started the current baseline (after cleaning, for example).</summary>
    public bool BaselineFromUser;

    public DateTime? LastNotifiedUtc;
    public CoolingVerdict LastVerdict;

    /// <summary>Sorted by date, one record per date.</summary>
    public readonly List<DayRecord> Days = new List<DayRecord>();

    /// <summary>Adds a day, merging with a record already kept for the same date.</summary>
    public void AddDay(DayRecord day) {
      int index = Days.Count - 1;
      while (index >= 0 && Days[index].Date > day.Date)
        index--;
      if (index >= 0 && Days[index].Date == day.Date)
        Days[index] = DayRecord.Merge(Days[index], day);
      else
        Days.Insert(index + 1, day);
    }
  }

  /// <summary>A baseline reset or another event, with what the readings were before it.</summary>
  internal sealed class EventRecord {

    public EventRecord(DateTime timeUtc, CoolingEventKind kind, string? componentId, string? note) {
      TimeUtc = timeUtc;
      Kind = kind;
      ComponentId = componentId;
      Note = note;
    }

    public readonly DateTime TimeUtc;
    public readonly CoolingEventKind Kind;

    /// <summary>Null for every component.</summary>
    public readonly string? ComponentId;
    public readonly string? Note;

    /// <summary>The local date the event happened on.</summary>
    public DateTime LocalDate;

    /// <summary>Per component: the recent values just before the event.</summary>
    public readonly Dictionary<string, BeforeValues> Before =
      new Dictionary<string, BeforeValues>(StringComparer.Ordinal);
  }

  /// <summary>Recent per-band values of one component at the time of an event.</summary>
  internal sealed class BeforeValues {

    public BeforeValues(CoolingReference reference, int ambientEpoch) {
      Reference = reference;
      AmbientEpoch = ambientEpoch;
    }

    public readonly CoolingReference Reference;
    public readonly int AmbientEpoch;

    /// <summary>Median daily temperature above the reference, per band; NaN when unknown.</summary>
    public readonly double[] Rise = { double.NaN, double.NaN, double.NaN, double.NaN };

    /// <summary>Median daily °C per W, per band; NaN when unknown.</summary>
    public readonly double[] Resistance = { double.NaN, double.NaN, double.NaN, double.NaN };
  }

  /// <summary>The whole learned history, as saved in the history file.</summary>
  internal sealed class CoolingHistory {

    public const int FormatVersion = 1;

    /// <summary>The chosen ambient (room) proxy sensor, or null before one is chosen.</summary>
    public string? AmbientId;
    public string? AmbientName;

    /// <summary>
    /// Increases whenever the ambient sensor changes, so rises measured
    /// against different sensors are never compared.
    /// </summary>
    public int AmbientEpoch;

    public DateTime CreatedUtc;

    public readonly List<ComponentRecord> Components = new List<ComponentRecord>();
    public readonly List<EventRecord> Events = new List<EventRecord>();

    public ComponentRecord? Find(string id) {
      foreach (ComponentRecord record in Components)
        if (record.Id == id)
          return record;
      return null;
    }
  }

  internal static class CoolingBands {
    public const int Count = 4;

    public static readonly LoadBand[] All = { LoadBand.Idle, LoadBand.Light, LoadBand.Medium, LoadBand.Heavy };

    public static string Key(LoadBand band) {
      switch (band) {
        case LoadBand.Idle: return "idle";
        case LoadBand.Light: return "light";
        case LoadBand.Medium: return "medium";
        default: return "heavy";
      }
    }

    public static bool TryParse(string? key, out LoadBand band) {
      foreach (LoadBand b in All) {
        if (Key(b) == key) {
          band = b;
          return true;
        }
      }
      band = LoadBand.Idle;
      return false;
    }
  }
}
