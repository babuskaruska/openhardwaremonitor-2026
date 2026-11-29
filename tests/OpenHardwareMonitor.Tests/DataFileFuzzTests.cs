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
using System.Text;
using System.Text.Json.Nodes;
using OpenHardwareMonitor.Hardware.Energy;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Network;
using OpenHardwareMonitor.Hardware.Stress;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Every data file is read at start-up. A damaged or hand-edited file must
  /// only ever be reported as damaged (and set aside), never throw anything
  /// else, which would stop the service or the start, and what was read must
  /// save again. The real files of earlier versions are mutated at random.
  /// </summary>
  public class DataFileFuzzTests {

    private const int Rounds = 400;
    private static readonly DateTime Saved = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

    private static byte[] Fixture(string version, string name) {
      return File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Upgrade", version, name));
    }

    private static readonly JsonNode?[] Replacements = {
      null, JsonValue.Create("x"), JsonValue.Create(""), JsonValue.Create(-1), JsonValue.Create(0),
      JsonValue.Create(1e308), JsonValue.Create(-1e308), JsonValue.Create(long.MaxValue),
      JsonValue.Create(int.MinValue), JsonValue.Create(true), JsonValue.Create("9999-99-99"),
      JsonValue.Create("2026-02-30T25:61:61Z"), JsonValue.Create("NaN")
    };

    private static JsonNode? Replacement(Random random) {
      int pick = random.Next(Replacements.Length + 3);
      if (pick == Replacements.Length)
        return new JsonArray();
      if (pick == Replacements.Length + 1)
        return new JsonObject();
      if (pick == Replacements.Length + 2)
        return new JsonArray(JsonValue.Create("x"), null, new JsonArray());
      JsonNode? node = Replacements[pick];
      return node?.DeepClone();
    }

    private static List<JsonNode> AllNodes(JsonNode root) {
      List<JsonNode> list = new List<JsonNode>();
      void Walk(JsonNode? node) {
        if (node == null)
          return;
        list.Add(node);
        if (node is JsonObject o)
          foreach (KeyValuePair<string, JsonNode?> p in o)
            Walk(p.Value);
        else if (node is JsonArray a)
          foreach (JsonNode? item in a)
            Walk(item);
      }
      Walk(root);
      return list;
    }

    private static byte[] Mutate(byte[] original, Random random) {
      JsonNode root = JsonNode.Parse(original)!;
      int changes = 1 + random.Next(3);
      for (int c = 0; c < changes; c++) {
        List<JsonNode> nodes = AllNodes(root);
        JsonNode target = nodes[random.Next(nodes.Count)];
        if (target == root)
          continue;
        JsonNode parent = target.Parent!;
        if (parent is JsonObject o) {
          string key = target.GetPropertyName();
          if (key == "format" || (key == "version" && parent == root && random.Next(4) != 0))
            continue;
          if (random.Next(6) == 0)
            o.Remove(key);
          else
            o[key] = Replacement(random);
        } else if (parent is JsonArray a) {
          int index = target.GetElementIndex();
          if (random.Next(6) == 0)
            a.RemoveAt(index);
          else
            a[index] = Replacement(random);
        }
      }
      return Encoding.UTF8.GetBytes(root.ToJsonString());
    }

    private static void Fuzz(byte[] original, Func<byte[], object> parse, Func<object, byte[]>? save,
      params Type[] allowed) {
      Random random = new Random(20261129);
      // The original must load.
      object first = parse(original);
      save?.Invoke(first);
      for (int i = 0; i < Rounds; i++) {
        byte[] mutated = Mutate(original, random);
        object? loaded = null;
        try {
          loaded = parse(mutated);
        } catch (Exception ex) when (Array.IndexOf(allowed, ex.GetType()) >= 0) {
          continue;
        } catch (Exception ex) {
          throw new Xunit.Sdk.XunitException("Round " + i + ": " + ex.GetType().Name + ": " + ex.Message +
            "\n" + Encoding.UTF8.GetString(mutated) + "\n" + ex);
        }
        if (save != null) {
          try {
            byte[] again = save(loaded);
            parse(again);
          } catch (Exception ex) {
            throw new Xunit.Sdk.XunitException("Round " + i + " loaded but did not save and load again: " +
              ex.GetType().Name + ": " + ex.Message + "\n" + Encoding.UTF8.GetString(mutated) + "\n" + ex);
          }
        }
      }
    }

    [Fact]
    public void CoolingHistory() {
      Fuzz(Fixture("v0.17.0", "cooling-history.json"), d => CoolingStore.Deserialize(d),
        h => CoolingStore.Serialize((CoolingHistory)h, null, Saved),
        typeof(CoolingStore.CorruptHistoryException), typeof(CoolingStore.NewerVersionException));
    }

    [Fact]
    public void EnergyHistory() {
      Fuzz(Fixture("v0.17.0", "energy-history.json"), d => EnergyStore.Deserialize(d),
        h => EnergyStore.Serialize((EnergyHistory)h, Saved),
        typeof(EnergyStore.CorruptHistoryException), typeof(EnergyStore.NewerVersionException));
    }

    [Fact]
    public void ExchangePriceCache() {
      Random random = new Random(7);
      byte[] original = Fixture("v0.17.0", "energy-prices.json");
      Assert.NotNull(SpotPriceParser.DeserializeCache(original));
      for (int i = 0; i < Rounds; i++) {
        byte[] mutated = Mutate(original, random);
        SpotPriceTable? table = SpotPriceParser.DeserializeCache(mutated);   // a cache: null is fine, throwing is not
        if (table != null)
          SpotPriceParser.DeserializeCache(SpotPriceParser.SerializeCache(table));
      }
    }

    [Fact]
    public void DriveWear() {
      Fuzz(Fixture("v0.17.0", "drive-wear.json"), d => DriveWearHistory.Deserialize(d),
        h => ((DriveWearHistory)h).Serialize(Saved),
        typeof(HealthFile.CorruptException), typeof(HealthFile.NewerVersionException));
    }

    [Fact]
    public void NetworkUsage() {
      Fuzz(Fixture("v0.17.0", "network-usage.json"), d => NetworkUsageHistory.Deserialize(d),
        h => ((NetworkUsageHistory)h).Serialize(Saved),
        typeof(HealthFile.CorruptException), typeof(HealthFile.NewerVersionException));
    }

    [Fact]
    public void ThrottleLog() {
      Fuzz(Fixture("v0.17.0", "throttle-log.json"), d => ThrottleLogData.Deserialize(d),
        h => ((ThrottleLogData)h).Serialize(Saved),
        typeof(HealthFile.CorruptException), typeof(HealthFile.NewerVersionException));
    }

    [Fact]
    public void StressHistory() {
      Fuzz(Fixture("v1.0.0-dev", "stress-history.json"), d => StressHistoryStore.Parse(d),
        h => StressHistoryStore.Serialize((List<StressRunRecord>)h),
        typeof(HealthFile.CorruptException), typeof(HealthFile.NewerVersionException));
    }

    [Fact]
    public void Benchmarks() {
      Fuzz(Fixture("v1.0.0-dev", "benchmarks.json"), d => BenchmarkStore.Parse(d),
        h => BenchmarkStore.Serialize(((BenchmarkStore.Data)h).Benchmarks, ((BenchmarkStore.Data)h).Drives),
        typeof(HealthFile.CorruptException), typeof(HealthFile.NewerVersionException));
    }
  }
}
