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
using System.Text;
using System.Text.Json;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>One recorded episode, for readers.</summary>
  public sealed class ThrottleEvent {

    internal ThrottleEvent(ThrottleEpisode e) {
      StartUtc = e.StartUtc;
      Seconds = e.Seconds;
      Device = e.Device;
      HardwareName = e.HardwareName;
      Reason = e.Reason;
      Detail = e.Detail;
      PeakTemperature = e.PeakTemperature;
      PeakPower = e.PeakPower;
      App = e.App;
    }

    public DateTime StartUtc { get; }
    public double Seconds { get; }
    public ThrottleDevice Device { get; }
    public string HardwareName { get; }
    public ThrottleReason Reason { get; }
    public string? Detail { get; }
    /// <summary>°C, NaN when unknown.</summary>
    public double PeakTemperature { get; }
    /// <summary>W, NaN when unknown.</summary>
    public double PeakPower { get; }
    public string? App { get; }
  }

  /// <summary>Episodes of one device, reason and detail over a period, added up.</summary>
  public sealed class ThrottleSummary {

    internal ThrottleSummary() { }

    public ThrottleDevice Device { get; internal set; }
    public string HardwareName { get; internal set; } = "";
    public ThrottleReason Reason { get; internal set; }
    public string? Detail { get; internal set; }
    public double Seconds { get; internal set; }
    public int Episodes { get; internal set; }
    /// <summary>The program in front during most of it, or null.</summary>
    public string? TopApp { get; internal set; }
    public double PeakTemperature { get; internal set; } = double.NaN;
    public double PeakPower { get; internal set; } = double.NaN;

    /// <summary>"CPU power-limited 4 min (PL1) during 'game.exe'".</summary>
    public string Sentence { get; internal set; } = "";

    /// <summary>True for reasons that point at cooling or the board rather than designed limits.</summary>
    public bool IsConcern {
      get { return ThrottleText.IsConcern(Reason); }
    }
  }

  /// <summary>Throttling per day, for the chart.</summary>
  public readonly struct ThrottleDay {

    public ThrottleDay(DateTime date, double cpuSeconds, double gpuSeconds, double concernSeconds) {
      Date = date;
      CpuSeconds = cpuSeconds;
      GpuSeconds = gpuSeconds;
      ConcernSeconds = concernSeconds;
    }

    public DateTime Date { get; }
    public double CpuSeconds { get; }
    public double GpuSeconds { get; }
    /// <summary>Of those, heat, PROCHOT and hardware slowdowns.</summary>
    public double ConcernSeconds { get; }
  }

  /// <summary>What the throttling log knows: today, the last 7 and 30 days, the latest episodes.</summary>
  public sealed class ThrottleReport {

    internal ThrottleReport() { }

    public DateTime GeneratedUtc { get; internal set; }
    public bool Enabled { get; internal set; }
    public DateTime Today { get; internal set; }
    public string? LoadProblem { get; internal set; }

    /// <summary>What is watched, such as "CPU: power limit"; empty when nothing reports limits.</summary>
    public IReadOnlyList<string> Watched { get; internal set; } = Array.Empty<string>();

    public IReadOnlyList<ThrottleSummary> TodaySummary { get; internal set; } = Array.Empty<ThrottleSummary>();
    public IReadOnlyList<ThrottleSummary> Last7Days { get; internal set; } = Array.Empty<ThrottleSummary>();
    public IReadOnlyList<ThrottleSummary> Last30Days { get; internal set; } = Array.Empty<ThrottleSummary>();

    /// <summary>The latest episodes, newest first (at most 50).</summary>
    public IReadOnlyList<ThrottleEvent> Recent { get; internal set; } = Array.Empty<ThrottleEvent>();

    /// <summary>The last 30 days, today last.</summary>
    public IReadOnlyList<ThrottleDay> Daily { get; internal set; } = Array.Empty<ThrottleDay>();

    public int EpisodeCount { get; internal set; }
    public DateTime? FirstDate { get; internal set; }

    /// <summary>Seconds of heat, PROCHOT and hardware slowdowns over the last 7 days.</summary>
    public double ConcernSeconds7Days { get; internal set; }
  }

  internal static class ThrottleEvaluator {

    public const int RecentCount = 50;

    public static ThrottleReport Build(ThrottleLogData log, IReadOnlyList<string> watched, DateTime today,
      DateTime nowUtc, TimeZoneInfo zone, bool enabled, string? loadProblem) {
      DateTime from30 = today.AddDays(-29), from7 = today.AddDays(-6);
      double[] cpu = new double[30], gpu = new double[30], concern = new double[30];
      List<ThrottleEpisode> todays = new List<ThrottleEpisode>(), week = new List<ThrottleEpisode>(),
        month = new List<ThrottleEpisode>();
      DateTime? first = null;
      foreach (ThrottleEpisode e in log.Episodes) {
        DateTime date = HealthFile.LocalDate(e.StartUtc, zone);
        if (!first.HasValue || date < first.Value)
          first = date;
        if (date > today || date < from30)
          continue;
        month.Add(e);
        if (date >= from7)
          week.Add(e);
        if (date == today)
          todays.Add(e);
        int i = (int)(date - from30).TotalDays;
        if (e.Device == ThrottleDevice.Cpu)
          cpu[i] += e.Seconds;
        else
          gpu[i] += e.Seconds;
        if (ThrottleText.IsConcern(e.Reason))
          concern[i] += e.Seconds;
      }
      ThrottleDay[] daily = new ThrottleDay[30];
      double concern7 = 0;
      for (int i = 0; i < 30; i++) {
        daily[i] = new ThrottleDay(from30.AddDays(i), cpu[i], gpu[i], concern[i]);
        if (i >= 23)
          concern7 += concern[i];
      }
      List<ThrottleEvent> recent = new List<ThrottleEvent>();
      for (int i = log.Episodes.Count - 1; i >= 0 && recent.Count < RecentCount; i--)
        recent.Add(new ThrottleEvent(log.Episodes[i]));
      recent.Sort((a, b) => b.StartUtc.CompareTo(a.StartUtc));
      return new ThrottleReport {
        GeneratedUtc = nowUtc,
        Enabled = enabled,
        Today = today,
        LoadProblem = loadProblem,
        Watched = watched,
        TodaySummary = Summarize(todays),
        Last7Days = Summarize(week),
        Last30Days = Summarize(month),
        Recent = recent,
        Daily = daily,
        EpisodeCount = log.Episodes.Count,
        FirstDate = first,
        ConcernSeconds7Days = concern7
      };
    }

    internal static IReadOnlyList<ThrottleSummary> Summarize(List<ThrottleEpisode> episodes) {
      Dictionary<string, (ThrottleSummary Summary, Dictionary<string, double> Apps)> groups =
        new Dictionary<string, (ThrottleSummary, Dictionary<string, double>)>();
      foreach (ThrottleEpisode e in episodes) {
        string key = e.Device + "|" + e.HardwareName + "|" + e.Reason + "|" + e.Detail;
        if (!groups.TryGetValue(key, out var group)) {
          group = (new ThrottleSummary {
            Device = e.Device, HardwareName = e.HardwareName, Reason = e.Reason, Detail = e.Detail
          }, new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase));
          groups[key] = group;
        }
        ThrottleSummary s = group.Summary;
        s.Seconds += e.Seconds;
        s.Episodes++;
        if (!double.IsNaN(e.PeakTemperature) && (double.IsNaN(s.PeakTemperature) || e.PeakTemperature > s.PeakTemperature))
          s.PeakTemperature = e.PeakTemperature;
        if (!double.IsNaN(e.PeakPower) && (double.IsNaN(s.PeakPower) || e.PeakPower > s.PeakPower))
          s.PeakPower = e.PeakPower;
        if (e.App != null) {
          group.Apps.TryGetValue(e.App, out double seconds);
          group.Apps[e.App] = seconds + e.Seconds;
        }
      }
      List<ThrottleSummary> result = new List<ThrottleSummary>();
      foreach ((ThrottleSummary s, Dictionary<string, double> apps) in groups.Values) {
        double best = 0;
        foreach (KeyValuePair<string, double> app in apps)
          if (app.Value > best) {
            best = app.Value;
            s.TopApp = app.Key;
          }
        s.Sentence = ThrottleText.Sentence(s);
        result.Add(s);
      }
      // Concerns first, then the longest.
      result.Sort((a, b) => a.IsConcern != b.IsConcern ? (a.IsConcern ? -1 : 1) : b.Seconds.CompareTo(a.Seconds));
      return result;
    }
  }

  /// <summary>The plain words of the throttling log.</summary>
  public static class ThrottleText {

    /// <summary>Heat, PROCHOT and hardware slowdowns point at cooling or the board; power and current limits are designed behaviour.</summary>
    public static bool IsConcern(ThrottleReason reason) {
      return reason == ThrottleReason.Thermal || reason == ThrottleReason.Prochot || reason == ThrottleReason.Hardware;
    }

    /// <summary>"slowed by heat", "power-limited", "current-limited".</summary>
    public static string Verb(ThrottleReason reason) {
      switch (reason) {
        case ThrottleReason.Thermal: return Tr("slowed by heat");
        case ThrottleReason.Power: return Tr("power-limited");
        case ThrottleReason.Current: return Tr("current-limited");
        case ThrottleReason.Prochot: return Tr("slowed by the board (PROCHOT)");
        case ThrottleReason.Hardware: return Tr("slowed by the board (hardware slowdown)");
        default: return Tr("limited");
      }
    }

    /// <summary>"heat", "power limit", "current limit".</summary>
    public static string Noun(ThrottleReason reason) {
      switch (reason) {
        case ThrottleReason.Thermal: return Tr("heat");
        case ThrottleReason.Power: return Tr("power limit");
        case ThrottleReason.Current: return Tr("current limit");
        case ThrottleReason.Prochot: return "PROCHOT";
        case ThrottleReason.Hardware: return Tr("hardware slowdown");
        default: return Tr("other limit");
      }
    }

    public static string DeviceName(ThrottleDevice device) {
      return device == ThrottleDevice.Gpu ? "GPU" : "CPU";
    }

    /// <summary>"45 s", "4 min", "1 h 20 min".</summary>
    public static string Duration(double seconds) {
      CultureInfo c = CultureInfo.CurrentCulture;
      if (seconds < 60)
        return Math.Max(1, Math.Round(seconds)).ToString("0", c) + " s";
      double minutes = Math.Round(seconds / 60);
      if (minutes < 60)
        return TrF("{0} min", minutes.ToString("0", c));
      int h = (int)(minutes / 60), m = (int)(minutes % 60);
      return m > 0 ? TrF("{0} h {1} min", h.ToString(c), m.ToString(c)) : TrF("{0} h", h.ToString(c));
    }

    /// <summary>"CPU power-limited 4 min (PL1) during 'game.exe'".</summary>
    public static string Sentence(ThrottleSummary s) {
      string text = TrF("{0} {1} {2}", DeviceName(s.Device), Verb(s.Reason), Duration(s.Seconds));
      if (s.Reason == ThrottleReason.Other && s.Detail != null)
        text = TrF("{0} limited by \"{1}\" {2}", DeviceName(s.Device), s.Detail, Duration(s.Seconds));
      else if (s.Detail != null)
        text += " (" + s.Detail + ")";
      if (s.TopApp != null)
        text = TrF("{0} during '{1}'", text, s.TopApp);
      return text;
    }

    /// <summary>What a reason means, in a sentence, for the details.</summary>
    public static string Explain(ThrottleReason reason) {
      switch (reason) {
        case ThrottleReason.Thermal:
          return Tr("The chip reached its temperature limit and lowered its clocks. Dust, dried thermal paste or a weak fan are the usual causes.");
        case ThrottleReason.Power:
          return Tr("The chip ran at its power limit. This is designed behaviour under full load, not a fault.");
        case ThrottleReason.Current:
          return Tr("The chip reached a current limit of its power supply circuit. Normal under heavy load.");
        case ThrottleReason.Prochot:
          return Tr("The motherboard asked the processor to slow down, usually because its voltage regulators got hot.");
        case ThrottleReason.Hardware:
          return Tr("The graphics card slowed itself on a hardware signal: its power connectors or the board.");
        default:
          return Tr("A limit flag of the driver was on.");
      }
    }
  }

  /// <summary>The throttling report as JSON and Markdown.</summary>
  public static class ThrottleFormat {

    public const int SchemaVersion = 1;

    public static byte[] ToUtf8Bytes(ThrottleReport report) {
      using IDisposable english = Translations.Scope(Catalog.English);
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        Write(w, report);
        w.Flush();
        return stream.ToArray();
      }
    }

    private static void Summaries(Utf8JsonWriter w, string name, IReadOnlyList<ThrottleSummary> list) {
      w.WriteStartArray(name);
      foreach (ThrottleSummary s in list) {
        w.WriteStartObject();
        w.WriteString("device", ThrottleText.DeviceName(s.Device).ToLowerInvariant());
        w.WriteString("hardware", s.HardwareName);
        w.WriteString("reason", ThrottleLogData.ReasonKeys[(int)s.Reason]);
        if (s.Detail != null)
          w.WriteString("detail", s.Detail);
        w.WriteNumber("seconds", Math.Round(s.Seconds));
        w.WriteNumber("episodes", s.Episodes);
        HealthFile.WriteNumber(w, "peakTemperature", s.PeakTemperature, 1);
        HealthFile.WriteNumber(w, "peakPower", s.PeakPower, 1);
        if (s.TopApp != null)
          w.WriteString("app", s.TopApp);
        w.WriteString("sentence", ThrottleText.Sentence(s));
        w.WriteEndObject();
      }
      w.WriteEndArray();
    }

    public static void Write(Utf8JsonWriter w, ThrottleReport r) {
      using IDisposable english = Translations.Scope(Catalog.English);
      if (r == null)
        throw new ArgumentNullException(nameof(r));
      w.WriteStartObject();
      w.WriteNumber("schemaVersion", SchemaVersion);
      w.WriteString("generated", DateTime.SpecifyKind(r.GeneratedUtc, DateTimeKind.Utc));
      w.WriteBoolean("enabled", r.Enabled);
      w.WriteStartArray("watched");
      foreach (string what in r.Watched)
        w.WriteStringValue(what);
      w.WriteEndArray();
      Summaries(w, "today", r.TodaySummary);
      Summaries(w, "last7Days", r.Last7Days);
      Summaries(w, "last30Days", r.Last30Days);
      w.WriteStartArray("recent");
      foreach (ThrottleEvent e in r.Recent) {
        w.WriteStartObject();
        w.WriteString("start", DateTime.SpecifyKind(e.StartUtc, DateTimeKind.Utc));
        w.WriteNumber("seconds", Math.Round(e.Seconds, 1));
        w.WriteString("device", ThrottleText.DeviceName(e.Device).ToLowerInvariant());
        w.WriteString("reason", ThrottleLogData.ReasonKeys[(int)e.Reason]);
        if (e.Detail != null)
          w.WriteString("detail", e.Detail);
        HealthFile.WriteNumber(w, "peakTemperature", e.PeakTemperature, 1);
        HealthFile.WriteNumber(w, "peakPower", e.PeakPower, 1);
        if (e.App != null)
          w.WriteString("app", e.App);
        w.WriteEndObject();
      }
      w.WriteEndArray();
      w.WriteEndObject();
    }

    /// <summary>A Markdown section for Export for AI.</summary>
    public static string ToMarkdown(ThrottleReport r) {
      using IDisposable english = Translations.Scope(Catalog.English);
      StringBuilder md = new StringBuilder();
      md.Append("## Throttling log\n\n");
      if (r.Watched.Count == 0) {
        md.Append("No processor or graphics card limit flags are readable on this PC.\n\n");
        return md.ToString();
      }
      md.Append("Watched: ").Append(string.Join("; ", r.Watched)).Append(".\n\n");
      void List(string title, IReadOnlyList<ThrottleSummary> list) {
        md.Append("**").Append(title).Append(":** ");
        if (list.Count == 0) {
          md.Append("no throttling.\n\n");
          return;
        }
        md.Append('\n');
        foreach (ThrottleSummary s in list) {
          md.Append("- ").Append(ThrottleText.Sentence(s)).Append(" (").Append(s.Episodes.ToString(CultureInfo.InvariantCulture))
            .Append(s.Episodes == 1 ? " episode" : " episodes");
          if (!double.IsNaN(s.PeakTemperature))
            md.Append(", peak ").Append(s.PeakTemperature.ToString("0", CultureInfo.InvariantCulture)).Append(" °C");
          if (!double.IsNaN(s.PeakPower))
            md.Append(", peak ").Append(s.PeakPower.ToString("0", CultureInfo.InvariantCulture)).Append(" W");
          md.Append(")\n");
        }
        md.Append('\n');
      }
      List("Today", r.TodaySummary);
      List("Last 7 days", r.Last7Days);
      List("Last 30 days", r.Last30Days);
      return md.ToString();
    }
  }
}
