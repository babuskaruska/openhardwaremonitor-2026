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
  /// Raw day-ahead prices of one bidding zone, in EUR/MWh, sorted by start.
  /// Immutable: the sensor thread looks prices up in a snapshot without a
  /// lock, and a refresh replaces the whole object. Periods are 15 minutes
  /// or one hour (the exchanges moved to quarter hours in October 2025;
  /// older data and some sources are hourly).
  /// </summary>
  internal sealed class SpotPriceTable {

    public static readonly SpotPriceTable Empty = new SpotPriceTable("", "", DateTime.MinValue,
      Array.Empty<long>(), Array.Empty<int>(), Array.Empty<double>());

    private readonly long[] starts;      // Unix seconds
    private readonly int[] lengths;      // seconds
    private readonly double[] prices;    // EUR/MWh

    public SpotPriceTable(string area, string source, DateTime updatedUtc, long[] starts, int[] lengths,
      double[] prices) {
      Area = area;
      Source = source;
      UpdatedUtc = updatedUtc;
      this.starts = starts;
      this.lengths = lengths;
      this.prices = prices;
    }

    public string Area { get; }
    /// <summary>"elering" or "energy-charts".</summary>
    public string Source { get; }
    public DateTime UpdatedUtc { get; }
    public int Count { get { return starts.Length; } }

    public DateTime StartUtc(int i) { return DateTime.UnixEpoch.AddSeconds(starts[i]); }
    public long StartUnix(int i) { return starts[i]; }
    public int LengthSeconds(int i) { return lengths[i]; }
    public double Price(int i) { return prices[i]; }

    /// <summary>The index of the period containing the moment, or -1. Allocation-free.</summary>
    public int IndexOf(DateTime utc) {
      long t = (long)Math.Floor((utc - DateTime.UnixEpoch).TotalSeconds);
      int lo = 0, hi = starts.Length - 1;
      while (lo <= hi) {
        int mid = (lo + hi) >> 1;
        if (starts[mid] <= t) {
          if (t < starts[mid] + lengths[mid])
            return mid;
          lo = mid + 1;
        } else {
          hi = mid - 1;
        }
      }
      return -1;
    }

    /// <summary>Seconds of [from, to) that have a price.</summary>
    public double CoveredSeconds(DateTime fromUtc, DateTime toUtc) {
      long from = ToUnix(fromUtc), to = ToUnix(toUtc);
      double covered = 0;
      for (int i = 0; i < starts.Length; i++) {
        long s = Math.Max(starts[i], from), e = Math.Min(starts[i] + lengths[i], to);
        if (e > s)
          covered += e - s;
      }
      return covered;
    }

    /// <summary>The time-weighted mean raw price over [from, to), or null unless fully covered.</summary>
    public double? Mean(DateTime fromUtc, DateTime toUtc) {
      long from = ToUnix(fromUtc), to = ToUnix(toUtc);
      if (to <= from)
        return null;
      double sum = 0, covered = 0;
      for (int i = 0; i < starts.Length; i++) {
        long s = Math.Max(starts[i], from), e = Math.Min(starts[i] + lengths[i], to);
        if (e > s) {
          sum += prices[i] * (e - s);
          covered += e - s;
        }
      }
      if (covered < (to - from) - 1)
        return null;
      return sum / covered;
    }

    /// <summary>A copy with only the periods ending after <paramref name="keepFromUtc"/>, merged with newer data.</summary>
    public SpotPriceTable Merge(SpotPriceTable newer, DateTime keepFromUtc) {
      long keep = ToUnix(keepFromUtc);
      SortedDictionary<long, (int Length, double Price)> map = new SortedDictionary<long, (int, double)>();
      if (newer.Area == Area)
        for (int i = 0; i < Count; i++)
          if (starts[i] + lengths[i] > keep)
            map[starts[i]] = (lengths[i], prices[i]);
      // A newer series replaces what it covers, including a change from hours to quarters.
      if (newer.Count > 0) {
        long nFrom = newer.starts[0];
        long nTo = newer.starts[newer.Count - 1] + newer.lengths[newer.Count - 1];
        List<long> remove = new List<long>();
        foreach (KeyValuePair<long, (int Length, double Price)> p in map)
          if (p.Key < nTo && p.Key + p.Value.Length > nFrom)
            remove.Add(p.Key);
        foreach (long key in remove)
          map.Remove(key);
      }
      for (int i = 0; i < newer.Count; i++)
        if (newer.starts[i] + newer.lengths[i] > keep)
          map[newer.starts[i]] = (newer.lengths[i], newer.prices[i]);
      long[] s = new long[map.Count];
      int[] l = new int[map.Count];
      double[] p2 = new double[map.Count];
      int n = 0;
      foreach (KeyValuePair<long, (int Length, double Price)> item in map) {
        s[n] = item.Key;
        l[n] = item.Value.Length;
        p2[n] = item.Value.Price;
        n++;
      }
      return new SpotPriceTable(newer.Area, newer.Source, newer.UpdatedUtc, s, l, p2);
    }

    /// <summary>A copy without the periods that ended before <paramref name="keepFromUtc"/>.</summary>
    public SpotPriceTable Prune(DateTime keepFromUtc) {
      long keep = ToUnix(keepFromUtc);
      int first = 0;
      while (first < Count && starts[first] + lengths[first] <= keep)
        first++;
      if (first == 0)
        return this;
      int n = Count - first;
      long[] s = new long[n];
      int[] l = new int[n];
      double[] p = new double[n];
      Array.Copy(starts, first, s, 0, n);
      Array.Copy(lengths, first, l, 0, n);
      Array.Copy(prices, first, p, 0, n);
      return new SpotPriceTable(Area, Source, UpdatedUtc, s, l, p);
    }

    // Period starts outside 2000-2100 are not prices but a broken answer (a
    // service that switched to milliseconds, say). Kept, they made every
    // DateTime conversion throw, from the cache too, at every start.
    internal const long MinStartUnix = 946684800;    // 2000-01-01
    internal const long MaxStartUnix = 4102444800;   // 2100-01-01

    internal static bool IsPlausibleStart(long start) {
      return start >= MinStartUnix && start < MaxStartUnix;
    }

    internal static long ToUnix(DateTime utc) {
      return (long)Math.Floor((DateTime.SpecifyKind(utc, DateTimeKind.Utc) - DateTime.UnixEpoch).TotalSeconds);
    }

    /// <summary>
    /// Builds a table from (start, price) pairs. Each period lasts until the
    /// next start; the last one as long as the most common step (15 minutes
    /// when unknown). Duplicates and non-finite prices are dropped.
    /// </summary>
    public static SpotPriceTable FromPoints(string area, string source, DateTime updatedUtc,
      List<(long Start, double Price)> points) {
      points.Sort((a, b) => a.Start.CompareTo(b.Start));
      List<(long Start, double Price)> clean = new List<(long, double)>(points.Count);
      foreach ((long start, double price) in points) {
        if (!double.IsFinite(price) || price < -10000 || price > 100000 || !IsPlausibleStart(start))
          continue;
        if (clean.Count > 0 && clean[clean.Count - 1].Start == start)
          continue;
        clean.Add((start, price));
      }
      Dictionary<long, int> stepCounts = new Dictionary<long, int>();
      for (int i = 1; i < clean.Count; i++) {
        long step = clean[i].Start - clean[i - 1].Start;
        stepCounts[step] = stepCounts.TryGetValue(step, out int c) ? c + 1 : 1;
      }
      long common = 900;
      int best = 0;
      foreach (KeyValuePair<long, int> p in stepCounts)
        if ((p.Key == 900 || p.Key == 3600) && p.Value > best) {
          common = p.Key;
          best = p.Value;
        }
      long[] s = new long[clean.Count];
      int[] l = new int[clean.Count];
      double[] pr = new double[clean.Count];
      for (int i = 0; i < clean.Count; i++) {
        s[i] = clean[i].Start;
        long length = i + 1 < clean.Count ? clean[i + 1].Start - clean[i].Start : common;
        // A gap in the data must not stretch a price over the missing periods.
        if (length <= 0 || length > common)
          length = common;
        l[i] = (int)length;
        pr[i] = clean[i].Price;
      }
      return new SpotPriceTable(area, source, updatedUtc, s, l, pr);
    }
  }

  /// <summary>Parses the JSON of the price services and reads and writes the local price cache.</summary>
  internal static class SpotPriceParser {

    public const string CacheFormat = "ohm-energy-prices";
    public const int CacheVersion = 1;

    /// <summary>
    /// Elering's dashboard API:
    /// {"success":true,"data":{"ee":[{"timestamp":1795903200,"price":116.0}, ...],"fi":[...],...}}.
    /// Prices are EUR/MWh; timestamps are Unix seconds of the period start.
    /// </summary>
    public static SpotPriceTable ParseElering(string json, string area, DateTime updatedUtc) {
      using JsonDocument document = Parse(json);
      JsonElement root = document.RootElement;
      if (root.ValueKind != JsonValueKind.Object)
        throw new FormatException("Unexpected answer from the price service.");
      if (root.TryGetProperty("success", out JsonElement success) && success.ValueKind == JsonValueKind.False)
        throw new FormatException("The price service reported an error.");
      if (!root.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object)
        throw new FormatException("Unexpected answer from the price service.");
      List<(long, double)> points = new List<(long, double)>();
      foreach (JsonProperty zone in data.EnumerateObject()) {
        if (!string.Equals(zone.Name, area, StringComparison.OrdinalIgnoreCase) ||
          zone.Value.ValueKind != JsonValueKind.Array)
          continue;
        foreach (JsonElement item in zone.Value.EnumerateArray()) {
          if (item.ValueKind != JsonValueKind.Object ||
            !item.TryGetProperty("timestamp", out JsonElement t) || t.ValueKind != JsonValueKind.Number ||
            !item.TryGetProperty("price", out JsonElement p) || p.ValueKind != JsonValueKind.Number)
            continue;
          if (t.TryGetInt64(out long start) && p.TryGetDouble(out double price))
            points.Add((start, price));
        }
      }
      return SpotPriceTable.FromPoints(area.ToUpperInvariant(), "elering", updatedUtc, points);
    }

    /// <summary>
    /// Energy-Charts (Fraunhofer ISE):
    /// {"license_info":"...","unix_seconds":[...],"price":[...],"unit":"EUR / MWh","deprecated":false}.
    /// A price may be null for a missing period.
    /// </summary>
    public static SpotPriceTable ParseEnergyCharts(string json, string area, DateTime updatedUtc) {
      using JsonDocument document = Parse(json);
      JsonElement root = document.RootElement;
      if (root.ValueKind != JsonValueKind.Object ||
        !root.TryGetProperty("unix_seconds", out JsonElement times) || times.ValueKind != JsonValueKind.Array ||
        !root.TryGetProperty("price", out JsonElement prices) || prices.ValueKind != JsonValueKind.Array)
        throw new FormatException("Unexpected answer from the price service.");
      if (root.TryGetProperty("unit", out JsonElement unit) && unit.ValueKind == JsonValueKind.String) {
        string u = (unit.GetString() ?? "").Replace(" ", "").ToUpperInvariant();
        if (u.Length > 0 && u != "EUR/MWH")
          throw new FormatException("The price service answered in an unknown unit (" + unit.GetString() + ").");
      }
      List<(long, double)> points = new List<(long, double)>();
      int n = Math.Min(times.GetArrayLength(), prices.GetArrayLength());
      for (int i = 0; i < n; i++) {
        JsonElement t = times[i], p = prices[i];
        if (t.ValueKind != JsonValueKind.Number || p.ValueKind != JsonValueKind.Number)
          continue;
        if (t.TryGetInt64(out long start) && p.TryGetDouble(out double price))
          points.Add((start, price));
      }
      return SpotPriceTable.FromPoints(area, "energy-charts", updatedUtc, points);
    }

    private static JsonDocument Parse(string json) {
      try {
        return JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
      } catch (JsonException ex) {
        throw new FormatException("Unexpected answer from the price service: " + ex.Message);
      }
    }

    // ---- cache file -------------------------------------------------------------

    public static byte[] SerializeCache(SpotPriceTable table) {
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        w.WriteStartObject();
        w.WriteString("format", CacheFormat);
        w.WriteNumber("version", CacheVersion);
        w.WriteString("area", table.Area);
        w.WriteString("source", table.Source);
        w.WriteString("updated", table.UpdatedUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        w.WriteString("unit", "EUR/MWh");
        w.WriteStartArray("points");
        for (int i = 0; i < table.Count; i++) {
          w.WriteStartArray();
          w.WriteNumberValue(table.StartUnix(i));
          w.WriteNumberValue(table.LengthSeconds(i));
          w.WriteNumberValue(Math.Round(table.Price(i), 4));
          w.WriteEndArray();
        }
        w.WriteEndArray();
        w.WriteEndObject();
        w.Flush();
        return stream.ToArray();
      }
    }

    /// <summary>Reads the cache; null when it is missing, damaged or of another format.</summary>
    public static SpotPriceTable? DeserializeCache(byte[] data) {
      try {
        using JsonDocument document = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 16 });
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
          !root.TryGetProperty("format", out JsonElement f) || f.ValueKind != JsonValueKind.String ||
          f.GetString() != CacheFormat ||
          !root.TryGetProperty("version", out JsonElement v) || v.ValueKind != JsonValueKind.Number ||
          v.GetInt32() != CacheVersion)
          return null;
        string area = root.TryGetProperty("area", out JsonElement a) && a.ValueKind == JsonValueKind.String
          ? a.GetString() ?? "" : "";
        string source = root.TryGetProperty("source", out JsonElement s) && s.ValueKind == JsonValueKind.String
          ? s.GetString() ?? "" : "";
        DateTime updated = DateTime.MinValue;
        if (root.TryGetProperty("updated", out JsonElement u) && u.ValueKind == JsonValueKind.String &&
          DateTime.TryParseExact(u.GetString(), "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime parsed))
          updated = DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
        if (!root.TryGetProperty("points", out JsonElement points) || points.ValueKind != JsonValueKind.Array)
          return null;
        List<long> starts = new List<long>();
        List<int> lengths = new List<int>();
        List<double> prices = new List<double>();
        long previousEnd = long.MinValue;
        foreach (JsonElement p in points.EnumerateArray()) {
          if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != 3)
            continue;
          long start = p[0].GetInt64();
          int length = p[1].GetInt32();
          double price = p[2].GetDouble();
          if (length <= 0 || length > 3600 || !double.IsFinite(price) || start < previousEnd ||
            !SpotPriceTable.IsPlausibleStart(start))
            continue;
          starts.Add(start);
          lengths.Add(length);
          prices.Add(price);
          previousEnd = start + length;
        }
        return new SpotPriceTable(area, source, updated, starts.ToArray(), lengths.ToArray(), prices.ToArray());
      } catch (Exception ex) when (ex is JsonException || ex is InvalidOperationException ||
        ex is FormatException || ex is OverflowException || ex is IndexOutOfRangeException) {
        return null;
      }
    }
  }
}
