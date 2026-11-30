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

namespace OpenHardwareMonitor.Hardware.Energy {

  /// <summary>
  /// The grid's carbon intensity per UTC hour for one country, in grams of
  /// CO₂-equivalent per kWh. Immutable: a refresh replaces the whole object,
  /// so the report reads it without a lock.
  /// </summary>
  internal sealed class Co2IntensityTable {

    public static readonly Co2IntensityTable Empty = new Co2IntensityTable("", DateTime.MinValue,
      Array.Empty<long>(), Array.Empty<double>());

    private readonly long[] hours;    // Unix seconds of each UTC hour's start, ascending
    private readonly double[] grams;  // gCO₂e/kWh

    public Co2IntensityTable(string country, DateTime updatedUtc, long[] hours, double[] grams) {
      Country = country;
      UpdatedUtc = updatedUtc;
      this.hours = hours;
      this.grams = grams;
    }

    /// <summary>Energy-Charts' country code, lower case ("ee", "de").</summary>
    public string Country { get; }
    public DateTime UpdatedUtc { get; }
    public int Count { get { return hours.Length; } }
    public long HourUnix(int i) { return hours[i]; }
    public double Grams(int i) { return grams[i]; }

    /// <summary>The intensity of the UTC hour containing the moment, or NaN.</summary>
    public double At(DateTime utc) {
      long t = (long)Math.Floor((DateTime.SpecifyKind(utc, DateTimeKind.Utc) - DateTime.UnixEpoch).TotalSeconds);
      long hour = t - Mod(t, 3600);
      int i = Array.BinarySearch(hours, hour);
      return i >= 0 ? grams[i] : double.NaN;
    }

    /// <summary>The start of the last hour with a value, or null.</summary>
    public DateTime? LastHourUtc {
      get { return hours.Length > 0 ? DateTime.UnixEpoch.AddSeconds(hours[hours.Length - 1]) : (DateTime?)null; }
    }

    private static long Mod(long a, long b) {
      long r = a % b;
      return r < 0 ? r + b : r;
    }

    /// <summary>This table with a newer one's hours added (newer values win), without hours before <paramref name="keepFromUtc"/>.</summary>
    public Co2IntensityTable Merge(Co2IntensityTable newer, DateTime keepFromUtc) {
      long keep = (long)Math.Floor((keepFromUtc - DateTime.UnixEpoch).TotalSeconds);
      SortedDictionary<long, double> map = new SortedDictionary<long, double>();
      if (newer.Country == Country)
        for (int i = 0; i < hours.Length; i++)
          if (hours[i] >= keep)
            map[hours[i]] = grams[i];
      for (int i = 0; i < newer.hours.Length; i++)
        if (newer.hours[i] >= keep)
          map[newer.hours[i]] = newer.grams[i];
      long[] h = new long[map.Count];
      double[] g = new double[map.Count];
      int n = 0;
      foreach (KeyValuePair<long, double> p in map) {
        h[n] = p.Key;
        g[n] = p.Value;
        n++;
      }
      return new Co2IntensityTable(newer.Country, newer.UpdatedUtc, h, g);
    }
  }

  /// <summary>Reads Energy-Charts' /co2eq answers and the local cache.</summary>
  internal static class Co2IntensityParser {

    /// <summary>Values outside this range are not believed (a unit mistake or a glitch).</summary>
    public const double MaxPlausible = 2000;

    /// <summary>
    /// Parses {"unix_seconds": [...], "co2eq": [...], "co2eq_forecast": [...]}:
    /// quarter-hour (or hourly) values of the measured intensity in
    /// gCO₂e/kWh, null where not yet known. Averages them per UTC hour; the
    /// forecast is not used, so only measured hours count. Throws
    /// <see cref="FormatException"/> for anything else.
    /// </summary>
    public static Co2IntensityTable ParseEnergyCharts(string json, string country, DateTime nowUtc) {
      try {
        using (JsonDocument doc = JsonDocument.Parse(json)) {
          JsonElement root = doc.RootElement;
          if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("unix_seconds", out JsonElement times) || times.ValueKind != JsonValueKind.Array ||
            !root.TryGetProperty("co2eq", out JsonElement values) || values.ValueKind != JsonValueKind.Array)
            throw new FormatException("Not a CO₂ intensity answer.");
          int n = Math.Min(times.GetArrayLength(), values.GetArrayLength());
          SortedDictionary<long, (double Sum, int Count)> byHour = new SortedDictionary<long, (double, int)>();
          for (int i = 0; i < n; i++) {
            JsonElement t = times[i], v = values[i];
            if (t.ValueKind != JsonValueKind.Number || v.ValueKind != JsonValueKind.Number)
              continue;
            long seconds = t.GetInt64();
            double g = v.GetDouble();
            if (!double.IsFinite(g) || g < 0 || g > MaxPlausible)
              continue;
            long hour = seconds - ((seconds % 3600) + 3600) % 3600;
            byHour.TryGetValue(hour, out (double Sum, int Count) acc);
            byHour[hour] = (acc.Sum + g, acc.Count + 1);
          }
          long[] hours = new long[byHour.Count];
          double[] grams = new double[byHour.Count];
          int k = 0;
          foreach (KeyValuePair<long, (double Sum, int Count)> p in byHour) {
            hours[k] = p.Key;
            grams[k] = Math.Round(p.Value.Sum / p.Value.Count, 1);
            k++;
          }
          return new Co2IntensityTable(country.ToLowerInvariant(), nowUtc, hours, grams);
        }
      } catch (JsonException ex) {
        throw new FormatException("Not valid JSON.", ex);
      } catch (InvalidOperationException ex) {
        throw new FormatException("Unexpected values.", ex);
      }
    }

    public static byte[] SerializeCache(Co2IntensityTable table) {
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        w.WriteStartObject();
        w.WriteNumber("version", 1);
        w.WriteString("source", "energy-charts");
        w.WriteString("country", table.Country);
        w.WriteString("updated", table.UpdatedUtc.ToString("o", CultureInfo.InvariantCulture));
        w.WriteStartArray("hours");
        for (int i = 0; i < table.Count; i++)
          w.WriteNumberValue(table.HourUnix(i));
        w.WriteEndArray();
        w.WriteStartArray("grams");
        for (int i = 0; i < table.Count; i++)
          w.WriteNumberValue(table.Grams(i));
        w.WriteEndArray();
        w.WriteEndObject();
        w.Flush();
        return stream.ToArray();
      }
    }

    /// <summary>The cache, or null when it is missing, damaged or of another version.</summary>
    public static Co2IntensityTable? DeserializeCache(byte[] data) {
      try {
        using (JsonDocument doc = JsonDocument.Parse(data)) {
          JsonElement root = doc.RootElement;
          if (!root.TryGetProperty("version", out JsonElement version) || version.GetInt32() != 1)
            return null;
          string country = root.GetProperty("country").GetString() ?? "";
          DateTime updated = DateTime.Parse(root.GetProperty("updated").GetString() ?? "", CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind | DateTimeStyles.AdjustToUniversal);
          JsonElement h = root.GetProperty("hours"), g = root.GetProperty("grams");
          int n = Math.Min(h.GetArrayLength(), g.GetArrayLength());
          List<long> hours = new List<long>(n);
          List<double> grams = new List<double>(n);
          long previous = long.MinValue;
          for (int i = 0; i < n; i++) {
            long hour = h[i].GetInt64();
            double value = g[i].GetDouble();
            if (hour <= previous || hour % 3600 != 0 || !double.IsFinite(value) || value < 0 || value > MaxPlausible)
              continue;
            hours.Add(hour);
            grams.Add(value);
            previous = hour;
          }
          return new Co2IntensityTable(country, updated, hours.ToArray(), grams.ToArray());
        }
      } catch (Exception ex) when (ex is JsonException || ex is InvalidOperationException || ex is FormatException ||
        ex is KeyNotFoundException || ex is ArgumentException) {
        return null;
      }
    }
  }
}
