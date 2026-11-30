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
  /// The drive wear report as JSON (diagnostics export) and Markdown (Export
  /// for AI). Data in GB as the drives report them, unknown numbers null.
  /// </summary>
  public static class DriveWearFormat {

    public const int SchemaVersion = 1;

    public static string Key(DriveWearVerdict verdict) {
      return verdict.ToString().ToLowerInvariant();
    }

    public static byte[] ToUtf8Bytes(DriveWearReport report) {
      using IDisposable english = Translations.Scope(Catalog.English);
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        Write(w, report);
        w.Flush();
        return stream.ToArray();
      }
    }

    public static void Write(Utf8JsonWriter w, DriveWearReport report) {
      using IDisposable english = Translations.Scope(Catalog.English);
      if (report == null)
        throw new ArgumentNullException(nameof(report));
      w.WriteStartObject();
      w.WriteNumber("schemaVersion", SchemaVersion);
      w.WriteString("generated", DateTime.SpecifyKind(report.GeneratedUtc, DateTimeKind.Utc));
      w.WriteBoolean("enabled", report.Enabled);
      w.WriteString("verdict", Key(report.Verdict));
      w.WriteStartArray("drives");
      foreach (DriveWear d in report.Drives) {
        w.WriteStartObject();
        w.WriteString("id", d.Id);
        w.WriteString("name", d.Name);
        w.WriteBoolean("present", d.IsPresent);
        w.WriteString("verdict", Key(d.Verdict));
        w.WriteString("firstDate", HealthFile.Date(d.FirstDate));
        w.WriteNumber("daysRecorded", d.DaysRecorded);
        HealthFile.WriteNumber(w, "capacityGB", d.CapacityGigabytes, 1);
        HealthFile.WriteNumber(w, "writtenGB", d.WrittenGigabytes, 1);
        HealthFile.WriteNumber(w, "lifeRemaining", d.LifeRemaining, 1);
        HealthFile.WriteNumber(w, "spare", d.Spare, 1);
        HealthFile.WriteNumber(w, "spareThreshold", d.SpareThreshold, 1);
        HealthFile.WriteNumber(w, "mediaErrors", d.MediaErrors, 0);
        HealthFile.WriteNumber(w, "mediaErrorsLast30Days", d.MediaErrorsRecent, 0);
        HealthFile.WriteNumber(w, "unsafeShutdowns", d.UnsafeShutdowns, 0);
        HealthFile.WriteNumber(w, "unsafeShutdownsLast30Days", d.UnsafeShutdownsRecent, 0);
        HealthFile.WriteNumber(w, "thermalThrottleEvents", d.ThrottleEvents, 0);
        HealthFile.WriteNumber(w, "thermalThrottleEventsLast30Days", d.ThrottleEventsRecent, 0);
        HealthFile.WriteNumber(w, "powerOnHours", d.PowerOnHours, 0);
        HealthFile.WriteNumber(w, "gbPerDay30", d.Rate30, 2);
        HealthFile.WriteNumber(w, "gbPerDay90", d.Rate90, 2);
        HealthFile.WriteNumber(w, "paceGBPerDay", d.Pace, 2);
        w.WriteNumber("paceDays", d.PaceDays);
        w.WriteString("enduranceSource", Camel(d.Source.ToString()));
        HealthFile.WriteNumber(w, "enduranceGB", d.EnduranceGigabytes, 0);
        HealthFile.WriteNumber(w, "remainingGB", d.RemainingGigabytes, 0);
        HealthFile.WriteNumber(w, "yearsLeft", d.YearsLeft, 1);
        w.WriteString("forecast", d.Forecast);
        w.WriteString("basis", d.Basis);
        w.WriteStartArray("findings");
        foreach (DriveWearFinding f in d.Findings) {
          w.WriteStartObject();
          w.WriteString("kind", Camel(f.Kind.ToString()));
          w.WriteString("key", f.Key);
          w.WriteString("message", f.Message);
          w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
      }
      w.WriteEndArray();
      w.WriteEndObject();
    }

    private static string Camel(string name) {
      return char.ToLowerInvariant(name[0]) + name.Substring(1);
    }

    /// <summary>A Markdown section for Export for AI.</summary>
    public static string ToMarkdown(DriveWearReport report) {
      using IDisposable english = Translations.Scope(Catalog.English);
      StringBuilder md = new StringBuilder();
      CultureInfo c = CultureInfo.InvariantCulture;
      md.Append("## Drive wear (learned over time)\n\n");
      int shown = 0;
      foreach (DriveWear d in report.Drives) {
        if (!d.IsPresent)
          continue;
        shown++;
        md.Append("### ").Append(d.Name).Append(": ").Append(DriveWearText.Verdict(d.Verdict)).Append("\n\n");
        md.Append("- ").Append(d.Forecast).Append('\n');
        if (d.Basis.Length > 0)
          md.Append("- ").Append(d.Basis).Append('\n');
        if (!double.IsNaN(d.Rate30) || !double.IsNaN(d.Rate90))
          md.Append("- Writes: ").Append(double.IsNaN(d.Rate30) ? "–" : d.Rate30.ToString("0.0", c))
            .Append(" GB/day over the last 30 days, ")
            .Append(double.IsNaN(d.Rate90) ? "–" : d.Rate90.ToString("0.0", c)).Append(" GB/day over 90 days\n");
        md.Append("- Counters: life remaining ").Append(Num(d.LifeRemaining, "0", " %"))
          .Append(", spare ").Append(Num(d.Spare, "0", " %"))
          .Append(", media errors ").Append(Num(d.MediaErrors, "0", ""))
          .Append(", unsafe shutdowns ").Append(Num(d.UnsafeShutdowns, "0", ""))
          .Append(", thermal throttle events ").Append(Num(d.ThrottleEvents, "0", "")).Append('\n');
        foreach (DriveWearFinding f in d.Findings)
          if (f.Kind != DriveFindingKind.Good)
            md.Append("- ").Append(f.Kind).Append(": ").Append(f.Message).Append('\n');
        md.Append('\n');
      }
      if (shown == 0)
        md.Append("No solid state drives recorded yet.\n\n");
      return md.ToString();
    }

    private static string Num(double value, string format, string unit) {
      return double.IsNaN(value) ? "not reported" : value.ToString(format, CultureInfo.InvariantCulture) + unit;
    }
  }
}
