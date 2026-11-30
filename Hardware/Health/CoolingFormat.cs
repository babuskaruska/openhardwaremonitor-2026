/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>
  /// The cooling report as JSON (web API GET /api/v1/cooling, the diagnostics
  /// export) and as Markdown (Export for AI). Temperatures in °C, powers in
  /// W, fan speeds in RPM; unknown numbers are null.
  /// </summary>
  public static class CoolingFormat {

    /// <summary>Bumped on a breaking change to the JSON shape.</summary>
    public const int SchemaVersion = 1;

    public static string Key(CoolingVerdict verdict) {
      return verdict.ToString().ToLowerInvariant();
    }

    private static string Camel(string name) {
      return char.ToLowerInvariant(name[0]) + name.Substring(1);
    }

    /// <summary>The report as a standalone UTF-8 JSON document.</summary>
    /// <param name="includeTrends">Weekly series per component and band (larger).</param>
    public static byte[] ToUtf8Bytes(CoolingReport report, bool includeTrends = true) {
      using IDisposable english = Translations.Scope(Catalog.English);
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        Write(w, report, includeTrends);
        w.Flush();
        return stream.ToArray();
      }
    }

    /// <summary>Writes the report as one JSON object at the writer's position.</summary>
    public static void Write(Utf8JsonWriter w, CoolingReport report, bool includeTrends) {
      using IDisposable english = Translations.Scope(Catalog.English);
      if (report == null)
        throw new ArgumentNullException(nameof(report));
      w.WriteStartObject();
      w.WriteNumber("schemaVersion", SchemaVersion);
      w.WriteString("generated", DateTime.SpecifyKind(report.GeneratedUtc, DateTimeKind.Utc));
      w.WriteBoolean("enabled", report.Enabled);
      w.WriteString("verdict", Key(report.Verdict));
      if (report.AmbientSensorName != null) {
        w.WriteStartObject("ambientSensor");
        w.WriteString("name", report.AmbientSensorName);
        w.WriteString("identifier", report.AmbientSensorId);
        w.WriteEndObject();
      } else {
        w.WriteNull("ambientSensor");
      }
      if (report.FirstDate.HasValue)
        w.WriteString("firstDate", Date(report.FirstDate.Value));
      else
        w.WriteNull("firstDate");
      w.WriteNumber("daysRecorded", report.DaysRecorded);
      if (report.LoadProblem != null)
        w.WriteString("loadProblem", report.LoadProblem);

      w.WriteStartArray("findings");
      foreach (CoolingFinding finding in report.Findings)
        WriteFinding(w, finding);
      w.WriteEndArray();

      w.WriteStartArray("components");
      foreach (ComponentHealth c in report.Components) {
        w.WriteStartObject();
        w.WriteString("id", c.Id);
        w.WriteString("kind", Camel(c.Kind.ToString()));
        w.WriteString("name", c.Name);
        w.WriteString("sensor", c.SensorName);
        w.WriteString("hardware", c.HardwareName);
        if (c.SecondaryName != null)
          w.WriteString("secondarySensor", c.SecondaryName);
        if (c.FanName != null)
          w.WriteString("fan", c.FanName);
        w.WriteBoolean("present", c.IsPresent);
        w.WriteString("verdict", Key(c.Verdict));
        w.WriteString("summary", c.Summary);
        w.WriteString("firstSeen", Date(c.FirstSeen));
        w.WriteNumber("daysRecorded", c.DaysRecorded);
        w.WriteStartObject("learning");
        w.WriteNumber("baselineDays", c.Learning.BaselineDays);
        w.WriteNumber("requiredDays", c.Learning.RequiredDays);
        w.WriteBoolean("ready", c.Learning.Ready);
        w.WriteString("band", Camel(c.Learning.Band.ToString()));
        w.WriteString("baselineStart", Date(c.Learning.BaselineStart));
        w.WriteBoolean("fromUser", c.Learning.FromUser);
        w.WriteString("text", c.Learning.Text);
        w.WriteEndObject();

        w.WriteStartArray("bands");
        foreach (CoolingBandHealth b in c.Bands) {
          w.WriteStartObject();
          w.WriteString("band", Camel(b.Band.ToString()));
          w.WriteString("verdict", Key(b.Verdict));
          w.WriteString("reference", Camel(b.Reference.ToString()));
          w.WriteNumber("baselineDays", b.BaselineDays);
          w.WriteNumber("recentDays", b.RecentDays);
          Number(w, "baselineRise", b.BaselineRise, 2);
          Number(w, "recentRise", b.RecentRise, 2);
          Number(w, "baselineResistance", b.BaselineResistance, 4);
          Number(w, "recentResistance", b.RecentResistance, 4);
          Number(w, "baselineFanRpm", b.BaselineFanRpm, 0);
          Number(w, "recentFanRpm", b.RecentFanRpm, 0);
          WriteSummary(w, "baseline", b.Baseline);
          WriteSummary(w, "recent", b.Recent);
          w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WriteStartArray("findings");
        foreach (CoolingFinding finding in c.Findings)
          WriteFinding(w, finding);
        w.WriteEndArray();

        if (includeTrends) {
          w.WriteStartObject("weekly");
          foreach (CoolingTrend trend in c.Trends) {
            w.WriteStartArray(Camel(trend.Band.ToString()));
            foreach (CoolingTrendPoint p in trend.Weeks) {
              w.WriteStartObject();
              w.WriteString("week", Date(p.WeekStart));
              Number(w, "hours", p.Hours, 2);
              Number(w, "temperature", p.MeanTemperature, 2);
              Number(w, "rise", p.MeanRise, 2);
              Number(w, "resistance", p.Resistance, 4);
              Number(w, "fanRpm", p.MeanFanRpm, 0);
              Number(w, "ambient", p.MeanAmbient, 2);
              Number(w, "power", p.MeanPower, 1);
              w.WriteEndObject();
            }
            w.WriteEndArray();
          }
          w.WriteEndObject();
        }
        w.WriteEndObject();
      }
      w.WriteEndArray();

      w.WriteStartArray("events");
      foreach (CoolingEvent e in report.Events) {
        w.WriteStartObject();
        w.WriteString("time", DateTime.SpecifyKind(e.TimeUtc, DateTimeKind.Utc));
        w.WriteString("date", Date(e.LocalDate));
        w.WriteString("kind", Camel(e.Kind.ToString()));
        if (e.ComponentId != null)
          w.WriteString("component", e.ComponentId);
        else
          w.WriteNull("component");
        if (e.Note != null)
          w.WriteString("note", e.Note);
        w.WriteEndObject();
      }
      w.WriteEndArray();
      w.WriteEndObject();
    }

    private static void WriteFinding(Utf8JsonWriter w, CoolingFinding f) {
      w.WriteStartObject();
      w.WriteString("component", f.ComponentId);
      w.WriteString("kind", Camel(f.Kind.ToString()));
      w.WriteString("verdict", Key(f.Verdict));
      w.WriteString("metric", Camel(f.Metric.ToString()));
      w.WriteString("band", Camel(f.Band.ToString()));
      w.WriteString("reference", Camel(f.Reference.ToString()));
      w.WriteString("title", f.Title);
      w.WriteString("message", f.Message);
      Number(w, "baseline", f.BaselineValue, 4);
      Number(w, "recent", f.RecentValue, 4);
      Number(w, "change", f.Change, 4);
      w.WriteString("unit", f.Unit);
      w.WriteNumber("daysAffected", f.DaysAffected);
      w.WriteNumber("daysCompared", f.DaysCompared);
      if (f.Since.HasValue)
        w.WriteString("since", Date(f.Since.Value));
      w.WriteEndObject();
    }

    private static void WriteSummary(Utf8JsonWriter w, string name, CoolingBandSummary? s) {
      if (s == null) {
        w.WriteNull(name);
        return;
      }
      w.WriteStartObject(name);
      w.WriteNumber("days", s.Days);
      Number(w, "hours", s.Hours, 2);
      w.WriteString("from", Date(s.FirstDate));
      w.WriteString("to", Date(s.LastDate));
      Number(w, "meanTemperature", s.MeanTemperature, 2);
      Number(w, "maxTemperature", s.MaxTemperature, 2);
      Number(w, "p95Temperature", s.P95Temperature, 2);
      Number(w, "meanRise", s.MeanRise, 2);
      Number(w, "p95Rise", s.P95Rise, 2);
      Number(w, "maxRise", s.MaxRise, 2);
      Number(w, "meanAmbient", s.MeanAmbient, 2);
      Number(w, "resistance", s.Resistance, 4);
      Number(w, "meanPower", s.MeanPower, 1);
      Number(w, "meanFanRpm", s.MeanFanRpm, 0);
      Number(w, "meanFanDuty", s.MeanDuty, 1);
      Number(w, "meanLoad", s.MeanLoad, 1);
      Number(w, "hotSpotGap", s.HotSpotGap, 2);
      w.WriteEndObject();
    }

    private static void Number(Utf8JsonWriter w, string name, double value, int digits) {
      if (double.IsNaN(value) || double.IsInfinity(value))
        w.WriteNull(name);
      else
        w.WriteNumber(name, Math.Round(value, digits));
    }

    private static string Date(DateTime date) {
      return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    // ---- Markdown ---------------------------------------------------------------

    /// <summary>
    /// A section for Export for AI: what the feature measures, one table row
    /// per component, and the findings in full.
    /// </summary>
    public static string ToMarkdown(CoolingReport report) {
      using IDisposable english = Translations.Scope(Catalog.English);
      if (report == null)
        throw new ArgumentNullException(nameof(report));
      StringBuilder md = new StringBuilder();
      void Line(string text = "") => md.Append(text).Append('\n');

      Line("## Cooling health (learned over time)");
      Line();
      Line("OHM Bench learns, in the background, how warm each component runs in steady " +
        "state at each load level (idle < 5 %, light 5-30 %, medium 30-70 %, heavy >= 70 %), as daily " +
        "statistics. It compares the last 7 qualifying days with a baseline (the first 7 qualifying " +
        "days, or the days after the user reset it, for example after cleaning). Temperatures are " +
        "compared above the room temperature from a motherboard sensor, so seasons do not count as " +
        "worse cooling; under load it compares °C per watt over idle. A change must show on at " +
        "least 3 of the recent days.");
      Line();
      if (!report.Enabled)
        Line("Learning is switched off in the settings.");
      Line("- Room temperature sensor: " + (report.AmbientSensorName ?? "none (comparisons use other " +
        "components or absolute temperatures, with wider margins)"));
      Line("- Overall: **" + report.Verdict + "**, " + report.DaysRecorded.ToString(CultureInfo.InvariantCulture) +
        " days recorded" + (report.FirstDate.HasValue ? " since " + Date(report.FirstDate.Value) : ""));
      if (report.LoadProblem != null)
        Line("- Note: " + report.LoadProblem);
      Line();
      if (report.Components.Count == 0) {
        Line("No components with temperature sensors were found yet.");
        Line();
        return md.ToString();
      }

      Line("| Component | Verdict | Baseline | Idle above room (baseline → now) | Heavy °C/W over idle (baseline → now) | Summary |");
      Line("|---|---|---|---|---|---|");
      foreach (ComponentHealth c in report.Components) {
        CoolingBandHealth idle = c.Band(LoadBand.Idle), heavy = c.Band(LoadBand.Heavy);
        string name = c.Name + (c.Name != c.HardwareName && c.HardwareName.Length > 0 ? " (" + c.HardwareName + ")" : "") +
          (c.IsPresent ? "" : " *not present*");
        Line("| " + Cell(name) + " | " + c.Verdict + " | " + Cell(c.Learning.Text) +
          (c.Learning.FromUser ? ", set " + Date(c.Learning.BaselineStart) : "") +
          " | " + Pair(idle.BaselineRise, idle.RecentRise, "0.0", " °C") +
          (idle.Reference != CoolingReference.Ambient && !double.IsNaN(idle.BaselineRise)
            ? " (" + Camel(idle.Reference.ToString()) + ")" : "") +
          " | " + Pair(heavy.BaselineResistance, heavy.RecentResistance, "0.000", "") +
          " | " + Cell(c.Summary) + " |");
      }
      Line();
      bool any = false;
      foreach (CoolingFinding f in report.Findings) {
        if (!any) {
          Line("Findings:");
          Line();
          any = true;
        }
        Line("- **" + f.Kind + "** (" + f.ComponentName + ", " + Camel(f.Band.ToString()) + "): " + f.Message);
      }
      if (any)
        Line();
      foreach (CoolingEvent e in report.Events)
        if (e.Kind == CoolingEventKind.BaselineReset)
          Line("- Baseline reset on " + Date(e.LocalDate) + (e.ComponentId == null ? " (all components)" : "") +
            (e.Note != null ? ": " + e.Note : ""));
      return md.ToString();
    }

    private static string Pair(double before, double after, string format, string unit) {
      if (double.IsNaN(before))
        return "–";
      return before.ToString(format, CultureInfo.InvariantCulture) + " → " +
        (double.IsNaN(after) ? "–" : after.ToString(format, CultureInfo.InvariantCulture)) + unit;
    }

    private static string Cell(string text) {
      return text.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
    }
  }
}
