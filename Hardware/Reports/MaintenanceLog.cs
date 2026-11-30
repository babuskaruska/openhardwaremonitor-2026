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
using System.Text.Json.Serialization;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>What the user is about to do.</summary>
  public enum MaintenanceKind {
    Clean,
    Repaste,
    Fan,
    Other
  }

  /// <summary>One part at one load: how warm it ran, above room temperature when the room is measured.</summary>
  public sealed class MaintenanceBand {
    public string ComponentId { get; set; } = "";
    public string ComponentName { get; set; } = "";
    public CoolingComponentKind Kind { get; set; }
    public LoadBand Band { get; set; }
    /// <summary>°C above room temperature; NaN (null in the file) when the room is not measured.</summary>
    public double? Rise { get; set; }
    public double? Temperature { get; set; }
    /// <summary>The part's average load in this band, %.</summary>
    public double? Load { get; set; }
    public double? Power { get; set; }
    public int Days { get; set; }
    public double Hours { get; set; }

    /// <summary>The figure compared: above room when known, else the plain temperature.</summary>
    [JsonIgnore]
    public double? Value => Rise ?? Temperature;
  }

  /// <summary>"I am about to clean / repaste / change a fan": what the cooling looked like before.</summary>
  public sealed class MaintenanceRecord {
    public string Id { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    /// <summary>The local day of the work; the new cooling baseline starts the day after.</summary>
    public DateTime LocalDate { get; set; }
    public MaintenanceKind Kind { get; set; }
    public string? Note { get; set; }
    /// <summary>The PC health report saved just before, by file name in the reports folder, or null.</summary>
    public string? ReportFile { get; set; }
    public bool AmbientKnown { get; set; }
    public string? AmbientSensor { get; set; }
    public List<MaintenanceBand> Before { get; set; } = new List<MaintenanceBand>();
    /// <summary>The user closed the after card.</summary>
    public bool Dismissed { get; set; }

    public static string KindText(MaintenanceKind kind) {
      switch (kind) {
        case MaintenanceKind.Clean: return Tr("cleaning");
        case MaintenanceKind.Repaste: return Tr("new thermal paste");
        case MaintenanceKind.Fan: return Tr("fan change");
        default: return Tr("maintenance");
      }
    }

    /// <summary>"Cleaned", the note stored with the cooling baseline.</summary>
    public static string BaselineNote(MaintenanceKind kind, string? note) {
      string text = kind switch {
        MaintenanceKind.Clean => Tr("Cleaned"),
        MaintenanceKind.Repaste => Tr("New thermal paste"),
        MaintenanceKind.Fan => Tr("Changed a fan"),
        _ => Tr("Maintenance")
      };
      return string.IsNullOrWhiteSpace(note) ? text : TrF("{0}: {1}", text, note!.Trim());
    }

    /// <summary>
    /// The "before" figures from cooling health: per present part and load
    /// (idle, light, heavy), the most recent days (or the baseline days when
    /// there are no recent ones).
    /// </summary>
    public static MaintenanceRecord Capture(MaintenanceKind kind, string? note, CoolingReport? cooling, DateTime utc,
      DateTime localDate, string? reportFile) {
      MaintenanceRecord record = new MaintenanceRecord {
        Id = utc.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture),
        CreatedUtc = utc, LocalDate = localDate.Date, Kind = kind,
        Note = string.IsNullOrWhiteSpace(note) ? null : note!.Trim(),
        ReportFile = reportFile,
        AmbientKnown = cooling?.AmbientKnown == true, AmbientSensor = cooling?.AmbientSensorName
      };
      if (cooling == null)
        return record;
      foreach (ComponentHealth c in cooling.Components) {
        if (!c.IsPresent)
          continue;
        foreach (LoadBand band in MaintenanceComparison.Bands) {
          if ((int)band >= c.Bands.Count)
            continue;
          CoolingBandHealth health = c.Band(band);
          CoolingBandSummary? s = health.Recent != null && health.Recent.Days > 0 ? health.Recent : health.Baseline;
          MaintenanceBand? b = From(c, band, s);
          if (b != null)
            record.Before.Add(b);
        }
      }
      return record;
    }

    internal static MaintenanceBand? From(ComponentHealth c, LoadBand band, CoolingBandSummary? s) {
      if (s == null || s.Days == 0 || double.IsNaN(s.MeanTemperature))
        return null;
      return new MaintenanceBand {
        ComponentId = c.Id, ComponentName = c.Name, Kind = c.Kind, Band = band,
        Rise = Num(s.MeanRise), Temperature = Num(s.MeanTemperature), Load = Num(s.MeanLoad), Power = Num(s.MeanPower),
        Days = s.Days, Hours = Math.Round(s.Hours, 1)
      };
    }

    private static double? Num(double value) => double.IsNaN(value) || double.IsInfinity(value) ? null : Math.Round(value, 2);
  }

  /// <summary>The maintenance records, newest last, in maintenance.json in the data folder.</summary>
  public sealed class MaintenanceLog {

    public const string FileName = "maintenance.json";
    public const string FormatName = "ohm-maintenance";
    public const int FormatVersion = 1;
    /// <summary>Older records are dropped; the cooling history keeps its own events.</summary>
    public const int MaxRecords = 20;

    public string Format { get; set; } = FormatName;
    public int Version { get; set; } = FormatVersion;
    public List<MaintenanceRecord> Records { get; set; } = new List<MaintenanceRecord>();

    [JsonIgnore]
    public MaintenanceRecord? Latest => Records.Count > 0 ? Records[Records.Count - 1] : null;

    // Made on first use: most sessions never read or write the file.
    private static readonly Lazy<JsonSerializerOptions> Options = new Lazy<JsonSerializerOptions>(CreateOptions);

    private static JsonSerializerOptions CreateOptions() {
      JsonSerializerOptions options = new JsonSerializerOptions {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 16,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
      };
      options.Converters.Add(new JsonStringEnumConverter());
      options.MakeReadOnly(true);
      return options;
    }

    public void Add(MaintenanceRecord record) {
      Records.Add(record);
      while (Records.Count > MaxRecords)
        Records.RemoveAt(0);
    }

    public byte[] ToJson() => JsonSerializer.SerializeToUtf8Bytes(this, Options.Value);

    public static MaintenanceLog Parse(byte[] json) {
      MaintenanceLog? log;
      try {
        log = JsonSerializer.Deserialize<MaintenanceLog>(json, Options.Value);
      } catch (JsonException ex) {
        throw new FormatException("The maintenance file is damaged: " + ex.Message, ex);
      } catch (NotSupportedException ex) {
        throw new FormatException("The maintenance file is damaged: " + ex.Message, ex);
      }
      if (log == null || log.Format != FormatName)
        throw new FormatException("Not a maintenance file.");
      if (log.Version > FormatVersion)
        throw new FormatException("The maintenance file was written by a newer version.");
      log.Records ??= new List<MaintenanceRecord>();
      log.Records.RemoveAll(r => r == null);
      return log;
    }

    /// <summary>Reads the log; an empty one when there is none or it cannot be read (the problem is returned).</summary>
    public static MaintenanceLog Load(string path, out string? problem) {
      problem = null;
      if (!File.Exists(path))
        return new MaintenanceLog();
      try {
        return Parse(File.ReadAllBytes(path));
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException) {
        problem = ex.Message;
        return new MaintenanceLog();
      }
    }

    public void Save(string path) {
      string? folder = Path.GetDirectoryName(path);
      if (!string.IsNullOrEmpty(folder))
        Directory.CreateDirectory(folder);
      HealthFile.Write(path, ToJson());
    }
  }

  /// <summary>How the after card stands.</summary>
  public enum MaintenanceState {
    /// <summary>Not enough steady days after the work yet.</summary>
    Learning,
    /// <summary>At least one part and load has enough days to compare.</summary>
    Ready,
    /// <summary>Nothing to compare: no cooling data from before, or a newer baseline replaced this one.</summary>
    NoBefore
  }

  /// <summary>One part at one load, before against after.</summary>
  public sealed class MaintenanceRow {
    public string ComponentId { get; init; } = "";
    public string ComponentName { get; init; } = "";
    public CoolingComponentKind Kind { get; init; }
    public LoadBand Band { get; init; }
    public double Before { get; init; }
    public double After { get; init; } = double.NaN;
    public double Change => After - Before;
    public int BeforeDays { get; init; }
    public int AfterDays { get; init; }
    /// <summary>The loads matched closely enough to compare.</summary>
    public bool SameLoad { get; init; } = true;
    public bool AboveRoom { get; init; }
    public bool Ready => AfterDays >= MaintenanceComparison.RequiredDays && SameLoad && !double.IsNaN(After);
  }

  /// <summary>
  /// Before and after maintenance: each part's temperature above room
  /// temperature at the same load (idle, light, heavy), the days before the
  /// work against the new baseline days after it. Shows learning, with
  /// progress, until a load has <see cref="RequiredDays"/> steady days after
  /// the work. A change under <see cref="Threshold"/> °C is called no
  /// measurable change; loads that differ by more than
  /// <see cref="CoolingThresholds.SimilarLoad"/> points are not compared.
  /// </summary>
  public sealed class MaintenanceComparison {

    public static readonly LoadBand[] Bands = { LoadBand.Idle, LoadBand.Light, LoadBand.Heavy };
    public const int RequiredDays = CoolingThresholds.MinRecentDays;
    public const double Threshold = 2;

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    public MaintenanceRecord Record { get; }
    public MaintenanceState State { get; private set; }
    public List<MaintenanceRow> Rows { get; } = new List<MaintenanceRow>();
    /// <summary>0 to 1: how far the nearest load is from enough days.</summary>
    public double Progress { get; private set; }
    public string ProgressText { get; private set; } = "";
    /// <summary><see cref="ProgressText"/> for a lamp: "3 of 7 days  ·  light load".</summary>
    public string ProgressShort { get; private set; } = "";
    public string Headline { get; private set; } = "";
    public string Limits { get; private set; } = "";
    /// <summary>The row the headline is about, once ready; null while learning.</summary>
    public MaintenanceRow? Lead { get; private set; }

    private MaintenanceComparison(MaintenanceRecord record) {
      Record = record;
    }

    public static string BandText(LoadBand band) {
      switch (band) {
        case LoadBand.Idle: return Tr("Idle");
        case LoadBand.Light: return Tr("Light load");
        case LoadBand.Medium: return Tr("Medium load");
        default: return Tr("Heavy load");
      }
    }

    /// <summary>"idle", "light load" and so on, inside a sentence.</summary>
    public static string BandLower(LoadBand band) {
      switch (band) {
        case LoadBand.Idle: return Tr("idle");
        case LoadBand.Light: return Tr("light load");
        case LoadBand.Medium: return Tr("medium load");
        default: return Tr("heavy load");
      }
    }

    /// <summary>
    /// The "after" figures from the current report: each part's new
    /// baseline days, when the baseline started after the work.
    /// </summary>
    public static List<MaintenanceBand> AfterBands(MaintenanceRecord record, CoolingReport? cooling) {
      List<MaintenanceBand> list = new List<MaintenanceBand>();
      if (cooling == null)
        return list;
      foreach (ComponentHealth c in cooling.Components) {
        if (!c.IsPresent || c.Learning.BaselineStart <= record.LocalDate)
          continue;
        foreach (LoadBand band in Bands) {
          if ((int)band >= c.Bands.Count)
            continue;
          MaintenanceBand? b = MaintenanceRecord.From(c, band, c.Band(band).Baseline);
          if (b != null)
            list.Add(b);
        }
      }
      return list;
    }

    public static MaintenanceComparison Compare(MaintenanceRecord record, CoolingReport? cooling) {
      return Compare(record, AfterBands(record, cooling));
    }

    public static MaintenanceComparison Compare(MaintenanceRecord record, IReadOnlyList<MaintenanceBand> after) {
      if (record == null)
        throw new ArgumentNullException(nameof(record));
      MaintenanceComparison cmp = new MaintenanceComparison(record);
      foreach (MaintenanceBand before in record.Before) {
        if (!before.Value.HasValue)
          continue;
        MaintenanceBand? now = null;
        foreach (MaintenanceBand a in after)
          if (a.ComponentId == before.ComponentId && a.Band == before.Band)
            now = a;
        // Above room on both sides, or the plain temperature on both.
        bool aboveRoom = before.Rise.HasValue && (now == null || now.Rise.HasValue);
        double b = aboveRoom ? before.Rise!.Value : before.Temperature ?? double.NaN;
        double n = now == null ? double.NaN : aboveRoom ? now.Rise ?? double.NaN : now.Temperature ?? double.NaN;
        bool sameLoad = now == null || !before.Load.HasValue || !now.Load.HasValue ||
          Math.Abs(before.Load.Value - now.Load.Value) <= CoolingThresholds.SimilarLoad;
        if (sameLoad && before.Band == LoadBand.Heavy && before.Power.HasValue && now?.Power != null && before.Power.Value > 0 &&
          now.Power.Value > 0) {
          double ratio = now.Power.Value / before.Power.Value;
          sameLoad = ratio <= CoolingThresholds.PowerRatioLimit && ratio >= 1 / CoolingThresholds.PowerRatioLimit;
        }
        if (double.IsNaN(b))
          continue;
        cmp.Rows.Add(new MaintenanceRow {
          ComponentId = before.ComponentId, ComponentName = before.ComponentName, Kind = before.Kind, Band = before.Band,
          Before = b, After = n, BeforeDays = before.Days, AfterDays = now?.Days ?? 0, SameLoad = sameLoad, AboveRoom = aboveRoom
        });
      }
      cmp.Settle();
      return cmp;
    }

    private static string Delta(double value) => Math.Abs(value).ToString("0", C) + " °C";

    private void Settle() {
      if (Rows.Count == 0) {
        State = MaintenanceState.NoBefore;
        Progress = 0;
        Headline = Tr("There were no steady temperatures from before to compare with.");
        ProgressText = "";
        ProgressShort = "";
        Limits = Tr("Cooling health needs some days of readings before the work. The new baseline still starts, so a later " +
          "change will show on the Health page.");
        return;
      }
      int bestDays = 0;
      LoadBand bestBand = LoadBand.Idle;
      foreach (MaintenanceRow r in Rows)
        if (r.SameLoad && r.AfterDays > bestDays) {
          bestDays = r.AfterDays;
          bestBand = r.Band;
        }
      List<MaintenanceRow> ready = Rows.FindAll(r => r.Ready);
      if (ready.Count == 0) {
        State = MaintenanceState.Learning;
        Progress = Math.Min(1, bestDays / (double)RequiredDays);
        ProgressText = bestDays > 0
          ? TrF("{0} of {1} days at {2}", bestDays.ToString(C), RequiredDays.ToString(C), BandLower(bestBand))
          : TrF("{0} of {1} days", bestDays.ToString(C), RequiredDays.ToString(C));
        ProgressShort = bestDays > 0
          ? TrF("{0} of {1} days", bestDays.ToString(C), RequiredDays.ToString(C)) + "  ·  " + BandLower(bestBand)
          : TrF("{0} of {1} days", bestDays.ToString(C), RequiredDays.ToString(C));
        Headline = TrF("Learning the new normal. The comparison appears once a load has {0} days of steady readings since the work.",
          RequiredDays.ToString(C));
      } else {
        State = MaintenanceState.Ready;
        Progress = 1;
        ProgressText = "";
        ProgressShort = "";
        Lead = PickLead(ready);
        Headline = Summary(ready, Lead);
      }
      bool aboveRoom = Rows.TrueForAll(r => r.AboveRoom);
      Limits = (aboveRoom
        ? Record.AmbientSensor != null
          ? TrF("Compared above room temperature (from {0}), at the same load, so a warmer day does not count as worse cooling.",
            Record.AmbientSensor)
          : Tr("Compared above room temperature, at the same load, so a warmer day does not count as worse cooling.")
        : Tr("Room temperature is not measured on this board, so a warmer or cooler day shows as a change too.")) +
        " " + TrF("A difference under {0} °C is normal day-to-day spread.", Threshold.ToString("0", C));
    }

    /// <summary>The headline from the loads ready to compare, the main part first.</summary>
    private static string Summary(List<MaintenanceRow> ready, MaintenanceRow? lead) {
      List<MaintenanceRow> better = ready.FindAll(r => r.Change <= -Threshold);
      List<MaintenanceRow> worse = ready.FindAll(r => r.Change >= Threshold);
      if (lead == null || Math.Abs(lead.Change) < Threshold)
        return TrF("No measurable change yet at the same loads: within {0} °C of before.", Threshold.ToString("0", C));
      string where = Where(lead);
      if (better.Count > 0 && worse.Count > 0)
        return where + " " + Tr("Some readings are warmer, so check the details.");
      return where;
    }

    /// <summary>"CPU idles 5 °C cooler above room temperature than before." and its variants.</summary>
    private static string Where(MaintenanceRow lead) {
      string name = lead.ComponentName, delta = Delta(lead.Change);
      bool cooler = lead.Change < 0;
      if (lead.Band == LoadBand.Idle) {
        if (lead.AboveRoom)
          return cooler ? TrF("{0} idles {1} cooler above room temperature than before.", name, delta)
            : TrF("{0} idles {1} warmer above room temperature than before.", name, delta);
        return cooler ? TrF("{0} idles {1} cooler than before.", name, delta)
          : TrF("{0} idles {1} warmer than before.", name, delta);
      }
      string band = BandLower(lead.Band);
      if (lead.AboveRoom)
        return cooler ? TrF("{0} runs {1} cooler above room temperature at {2} than before.", name, delta, band)
          : TrF("{0} runs {1} warmer above room temperature at {2} than before.", name, delta, band);
      return cooler ? TrF("{0} runs {1} cooler at {2} than before.", name, delta, band)
        : TrF("{0} runs {1} warmer at {2} than before.", name, delta, band);
    }

    /// <summary>
    /// The row the card leads with: a clear change at idle first (the
    /// steadiest comparison), then a clear change at any load, improvements
    /// before worsening; else the first ready row.
    /// </summary>
    private static MaintenanceRow? PickLead(List<MaintenanceRow> ready) {
      if (ready.Count == 0)
        return null;
      List<MaintenanceRow> better = ready.FindAll(r => r.Change <= -Threshold);
      List<MaintenanceRow> worse = ready.FindAll(r => r.Change >= Threshold);
      foreach (List<MaintenanceRow> group in new[] { better, worse }) {
        List<MaintenanceRow> idle = group.FindAll(r => r.Band == LoadBand.Idle);
        if (idle.Count > 0)
          return Biggest(idle);
        if (group.Count > 0)
          return Biggest(group);
      }
      return ready[0];
    }

    private static MaintenanceRow Biggest(List<MaintenanceRow> rows) {
      MaintenanceRow best = rows[0];
      foreach (MaintenanceRow r in rows)
        if (Math.Abs(r.Change) > Math.Abs(best.Change))
          best = r;
      return best;
    }
  }
}
