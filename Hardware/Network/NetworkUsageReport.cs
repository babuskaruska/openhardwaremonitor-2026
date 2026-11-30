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
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.Hardware.Network {

  /// <summary>Bytes downloaded and uploaded.</summary>
  public readonly struct UsageTotals {

    public UsageTotals(double down, double up) {
      Down = down;
      Up = up;
    }

    public double Down { get; }
    public double Up { get; }

    public double Total {
      get { return Down + Up; }
    }

    internal UsageTotals Plus(double down, double up) {
      return new UsageTotals(Down + down, Up + up);
    }
  }

  /// <summary>One day of every adapter together, for the chart.</summary>
  public readonly struct UsagePoint {

    public UsagePoint(DateTime date, double down, double up) {
      Date = date;
      Down = down;
      Up = up;
    }

    public DateTime Date { get; }
    public double Down { get; }
    public double Up { get; }
  }

  /// <summary>Where the billing cycle stands against the data cap.</summary>
  public enum DataCapState {
    /// <summary>No cap set.</summary>
    None,
    Under,
    /// <summary>80 % or more used.</summary>
    Near,
    /// <summary>100 % or more used.</summary>
    Over
  }

  /// <summary>One adapter's totals.</summary>
  public sealed class AdapterUsage {

    internal AdapterUsage() { }

    public string Id { get; internal set; } = "";
    public string Name { get; internal set; } = "";
    public bool IsPresent { get; internal set; }
    public UsageTotals Today { get; internal set; }
    public UsageTotals Cycle { get; internal set; }
    public UsageTotals Last30Days { get; internal set; }
  }

  /// <summary>Data usage for today, this billing cycle and the last 30 days.</summary>
  public sealed class NetworkUsageReport {

    internal NetworkUsageReport() { }

    public DateTime GeneratedUtc { get; internal set; }
    public bool Enabled { get; internal set; }
    public DateTime Today { get; internal set; }

    /// <summary>The first day of the billing cycle (the month when it starts on the 1st).</summary>
    public DateTime CycleStart { get; internal set; }
    /// <summary>The first day of the next cycle.</summary>
    public DateTime CycleEnd { get; internal set; }
    public int CycleDay { get; internal set; } = 1;

    public UsageTotals TodayTotals { get; internal set; }
    public UsageTotals Cycle { get; internal set; }
    public UsageTotals Last30Days { get; internal set; }

    /// <summary>The monthly data cap in bytes, 0 when none.</summary>
    public double CapBytes { get; internal set; }
    public bool CapCountsUpload { get; internal set; } = true;

    /// <summary>What counts against the cap this cycle, bytes.</summary>
    public double CycleCounted {
      get { return Cycle.Down + (CapCountsUpload ? Cycle.Up : 0); }
    }

    /// <summary>The share of the cap used this cycle, NaN without a cap.</summary>
    public double CapUsed {
      get { return CapBytes > 0 ? CycleCounted / CapBytes : double.NaN; }
    }

    public DataCapState CapState {
      get {
        if (CapBytes <= 0)
          return DataCapState.None;
        double used = CapUsed;
        return used >= 1 ? DataCapState.Over : used >= NetworkUsageService.NearCap ? DataCapState.Near
          : DataCapState.Under;
      }
    }

    /// <summary>What the cycle comes to at its pace so far, bytes (counted as for the cap).</summary>
    public double ProjectedCycle { get; internal set; } = double.NaN;

    public IReadOnlyList<AdapterUsage> Adapters { get; internal set; } = Array.Empty<AdapterUsage>();

    /// <summary>The last 30 days (today last), every adapter together; days without data are zero.</summary>
    public IReadOnlyList<UsagePoint> Daily { get; internal set; } = Array.Empty<UsagePoint>();

    /// <summary>When recording started, or null before the first day.</summary>
    public DateTime? FirstDate { get; internal set; }

    /// <summary>"This month" or "Since 15 Nov", for the cycle's totals.</summary>
    public string CycleLabel {
      get {
        return CycleDay <= 1 ? Tr("This month")
          : TrF("Since {0}", CycleStart.ToString(Tr("d MMM"), CultureInfo.CurrentCulture));
      }
    }
  }

  /// <summary>Builds the report from the daily rows; JSON and plain text.</summary>
  public static class NetworkUsageFormat {

    public const int SchemaVersion = 1;

    /// <summary>The first day of the billing cycle that contains <paramref name="today"/>.</summary>
    public static DateTime CycleStart(DateTime today, int cycleDay) {
      cycleDay = Math.Max(1, Math.Min(28, cycleDay));
      DateTime start = new DateTime(today.Year, today.Month, 1).AddDays(cycleDay - 1);
      return today >= start ? start : start.AddMonths(-1);
    }

    internal static NetworkUsageReport Build(NetworkUsageHistory history, ICollection<string> present, DateTime today,
      DateTime nowUtc, bool enabled, int cycleDay, double capBytes, bool countsUpload) {
      DateTime cycleStart = CycleStart(today, cycleDay);
      DateTime cycleEnd = cycleStart.AddMonths(1);
      DateTime from30 = today.AddDays(-29);
      double[] down = new double[30], up = new double[30];
      UsageTotals todayTotals = default, cycle = default, last30 = default;
      List<AdapterUsage> adapters = new List<AdapterUsage>();
      DateTime? first = null;
      foreach (AdapterRecord a in history.Adapters) {
        AdapterUsage usage = new AdapterUsage { Id = a.Id, Name = a.Name, IsPresent = present.Contains(a.Id) };
        UsageTotals t = default, c = default, l = default;
        foreach (UsageDay day in a.Days) {
          if (!first.HasValue || day.Date < first.Value)
            first = day.Date;
          if (day.Date > today)
            continue;
          if (day.Date == today)
            t = t.Plus(day.Down, day.Up);
          if (day.Date >= cycleStart)
            c = c.Plus(day.Down, day.Up);
          if (day.Date >= from30) {
            l = l.Plus(day.Down, day.Up);
            int i = (int)(day.Date - from30).TotalDays;
            down[i] += day.Down;
            up[i] += day.Up;
          }
        }
        usage.Today = t;
        usage.Cycle = c;
        usage.Last30Days = l;
        todayTotals = todayTotals.Plus(t.Down, t.Up);
        cycle = cycle.Plus(c.Down, c.Up);
        last30 = last30.Plus(l.Down, l.Up);
        adapters.Add(usage);
      }
      adapters.Sort((x, y) => y.Cycle.Total.CompareTo(x.Cycle.Total));
      UsagePoint[] daily = new UsagePoint[30];
      for (int i = 0; i < 30; i++)
        daily[i] = new UsagePoint(from30.AddDays(i), down[i], up[i]);

      NetworkUsageReport report = new NetworkUsageReport {
        GeneratedUtc = nowUtc,
        Enabled = enabled,
        Today = today,
        CycleStart = cycleStart,
        CycleEnd = cycleEnd,
        CycleDay = Math.Max(1, Math.Min(28, cycleDay)),
        TodayTotals = todayTotals,
        Cycle = cycle,
        Last30Days = last30,
        CapBytes = capBytes > 0 ? capBytes : 0,
        CapCountsUpload = countsUpload,
        Adapters = adapters,
        Daily = daily,
        FirstDate = first
      };
      // The pace of the cycle so far, over the days recorded in it (today counts as a full day).
      DateTime counted = first.HasValue && first.Value > cycleStart ? first.Value : cycleStart;
      double daysIn = (today - counted).TotalDays + 1;
      double cycleDays = (cycleEnd - counted).TotalDays;
      if (first.HasValue && daysIn >= 3)
        report.ProjectedCycle = report.CycleCounted / daysIn * cycleDays;
      return report;
    }

    /// <summary>"412 GB", "4.2 GB", "1.24 TB", "380 MB": decimal units, as providers count data.</summary>
    public static string Bytes(double bytes) {
      CultureInfo c = CultureInfo.CurrentCulture;
      if (double.IsNaN(bytes))
        return "–";
      if (bytes >= 1e12)
        return (bytes / 1e12).ToString(bytes >= 1e13 ? "0.0" : "0.00", c) + " TB";
      if (bytes >= 1e9)
        return (bytes / 1e9).ToString(bytes >= 1e10 ? "0" : "0.0", c) + " GB";
      if (bytes >= 1e6)
        return (bytes / 1e6).ToString("0", c) + " MB";
      if (bytes >= 1e3)
        return (bytes / 1e3).ToString("0", c) + " kB";
      return bytes.ToString("0", c) + " B";
    }

    /// <summary>"412 GB ↓ · 38 GB ↑".</summary>
    public static string DownUp(UsageTotals totals) {
      return Bytes(totals.Down) + " ↓ · " + Bytes(totals.Up) + " ↑";
    }

    /// <summary>The cap in a sentence: "412 GB of 500 GB used (82 %), about 560 GB by 1 Dec at this pace."</summary>
    public static string CapSentence(NetworkUsageReport r) {
      if (r.CapBytes <= 0)
        return "";
      CultureInfo c = CultureInfo.CurrentCulture;
      string percent = (r.CapUsed * 100).ToString("0", c);
      if (!double.IsNaN(r.ProjectedCycle) && r.CapState != DataCapState.Over)
        return TrF("{0} of {1} used ({2} %), about {3} by {4} at this pace.", Bytes(r.CycleCounted), Bytes(r.CapBytes),
          percent, Bytes(r.ProjectedCycle), r.CycleEnd.AddDays(-1).ToString(Tr("d MMM"), c));
      return TrF("{0} of {1} used ({2} %).", Bytes(r.CycleCounted), Bytes(r.CapBytes), percent);
    }

    public static byte[] ToUtf8Bytes(NetworkUsageReport report) {
      using IDisposable english = Translations.Scope(Catalog.English);
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        Write(w, report);
        w.Flush();
        return stream.ToArray();
      }
    }

    private static void Totals(Utf8JsonWriter w, string name, UsageTotals t) {
      w.WriteStartObject(name);
      w.WriteNumber("downloadedBytes", Math.Round(t.Down));
      w.WriteNumber("uploadedBytes", Math.Round(t.Up));
      w.WriteEndObject();
    }

    /// <summary>The report as one JSON object (GET /api/v1/network-usage). Bytes; dates are local.</summary>
    public static void Write(Utf8JsonWriter w, NetworkUsageReport r) {
      using IDisposable english = Translations.Scope(Catalog.English);
      if (r == null)
        throw new ArgumentNullException(nameof(r));
      w.WriteStartObject();
      w.WriteNumber("schemaVersion", SchemaVersion);
      w.WriteString("generated", DateTime.SpecifyKind(r.GeneratedUtc, DateTimeKind.Utc));
      w.WriteBoolean("enabled", r.Enabled);
      w.WriteString("today", HealthFile.Date(r.Today));
      if (r.FirstDate.HasValue)
        w.WriteString("firstDate", HealthFile.Date(r.FirstDate.Value));
      else
        w.WriteNull("firstDate");
      w.WriteStartObject("cycle");
      w.WriteNumber("startDay", r.CycleDay);
      w.WriteString("start", HealthFile.Date(r.CycleStart));
      w.WriteString("end", HealthFile.Date(r.CycleEnd));
      w.WriteEndObject();
      Totals(w, "todayTotals", r.TodayTotals);
      Totals(w, "cycleTotals", r.Cycle);
      Totals(w, "last30Days", r.Last30Days);
      w.WriteStartObject("cap");
      if (r.CapBytes > 0) {
        w.WriteNumber("bytes", Math.Round(r.CapBytes));
        w.WriteBoolean("countsUpload", r.CapCountsUpload);
        w.WriteNumber("used", Math.Round(r.CapUsed, 4));
        HealthFile.WriteNumber(w, "projectedBytes", r.ProjectedCycle, 0);
      } else {
        w.WriteNull("bytes");
      }
      w.WriteString("state", r.CapState.ToString().ToLowerInvariant());
      w.WriteEndObject();
      w.WriteStartArray("adapters");
      foreach (AdapterUsage a in r.Adapters) {
        w.WriteStartObject();
        w.WriteString("id", a.Id);
        w.WriteString("name", a.Name);
        w.WriteBoolean("present", a.IsPresent);
        Totals(w, "today", a.Today);
        Totals(w, "cycle", a.Cycle);
        Totals(w, "last30Days", a.Last30Days);
        w.WriteEndObject();
      }
      w.WriteEndArray();
      w.WriteStartArray("daily");
      foreach (UsagePoint p in r.Daily) {
        w.WriteStartObject();
        w.WriteString("date", HealthFile.Date(p.Date));
        w.WriteNumber("downloadedBytes", Math.Round(p.Down));
        w.WriteNumber("uploadedBytes", Math.Round(p.Up));
        w.WriteEndObject();
      }
      w.WriteEndArray();
      w.WriteEndObject();
    }

    /// <summary>A short Markdown section for Export for AI.</summary>
    public static string ToMarkdown(NetworkUsageReport r) {
      using IDisposable english = Translations.Scope(Catalog.English);
      StringBuilder md = new StringBuilder();
      md.Append("## Network data usage\n\n");
      md.Append("- Today: ").Append(DownUp(r.TodayTotals)).Append('\n');
      md.Append("- ").Append(r.CycleLabel).Append(": ").Append(DownUp(r.Cycle)).Append('\n');
      md.Append("- Last 30 days: ").Append(DownUp(r.Last30Days)).Append('\n');
      if (r.CapBytes > 0)
        md.Append("- Data cap: ").Append(CapSentence(r)).Append('\n');
      md.Append('\n');
      return md.ToString();
    }
  }
}
