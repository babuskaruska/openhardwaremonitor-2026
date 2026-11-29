/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Integrations;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class PrometheusExporterTests {

    private static SensorSample Sample(string sensor, SensorType type, float? value,
      string hardware = "Intel Core i7-14700KF", HardwareType hardwareType = HardwareType.CPU,
      string? id = null) {
      string hardwareId = hardwareType == HardwareType.CPU ? "/intelcpu/0" : "/gpu-nvidia/0";
      return new SensorSample(hardwareId, hardware, hardwareType,
        id ?? hardwareId + "/" + type.ToString().ToLowerInvariant() + "/0", sensor, type, value);
    }

    // ---- a small parser for the text format, strict where it matters ---------

    private sealed class ParsedSample {
      public string Name = "";
      public Dictionary<string, string> Labels = new Dictionary<string, string>();
      public double Value;
    }

    private sealed class Parsed {
      public Dictionary<string, string> Help = new Dictionary<string, string>();
      public Dictionary<string, string> Types = new Dictionary<string, string>();
      public List<ParsedSample> Samples = new List<ParsedSample>();
      /// <summary>The ohm_sensor_info series, kept apart from the readings.</summary>
      public List<ParsedSample> Info = new List<ParsedSample>();
    }

    private static readonly Regex MetricName = new Regex("^[a-zA-Z_:][a-zA-Z0-9_:]*$");
    private static readonly Regex LabelName = new Regex("^[a-zA-Z_][a-zA-Z0-9_]*$");

    /// <summary>
    /// Parses the exposition the way Prometheus does and fails on anything it
    /// would reject: bad names, unterminated or badly escaped label values,
    /// samples before their TYPE, a family split in two, duplicate series.
    /// </summary>
    private static Parsed Parse(string text) {
      Parsed parsed = new Parsed();
      Assert.EndsWith("\n", text);
      Assert.DoesNotContain("\r", text);
      string? currentFamily = null;
      HashSet<string> closedFamilies = new HashSet<string>();
      HashSet<string> series = new HashSet<string>();
      foreach (string line in text.Split('\n')) {
        if (line.Length == 0)
          continue;
        if (line.StartsWith("# HELP ", StringComparison.Ordinal) ||
          line.StartsWith("# TYPE ", StringComparison.Ordinal)) {
          string rest = line.Substring(7);
          int space = rest.IndexOf(' ');
          Assert.True(space > 0, "comment without text: " + line);
          string name = rest.Substring(0, space);
          Assert.Matches(MetricName, name);
          if (currentFamily != name) {
            if (currentFamily != null)
              closedFamilies.Add(currentFamily);
            Assert.DoesNotContain(name, closedFamilies);
            currentFamily = name;
          }
          if (line[2] == 'H') {
            Assert.False(parsed.Help.ContainsKey(name), "second HELP for " + name);
            parsed.Help[name] = rest.Substring(space + 1);
          } else {
            Assert.False(parsed.Types.ContainsKey(name), "second TYPE for " + name);
            string type = rest.Substring(space + 1);
            Assert.Contains(type, new[] { "gauge", "counter", "untyped", "summary", "histogram" });
            parsed.Types[name] = type;
          }
          continue;
        }
        Assert.False(line.StartsWith("#", StringComparison.Ordinal), "unknown comment: " + line);

        ParsedSample sample = new ParsedSample();
        int i = 0;
        while (i < line.Length && line[i] != '{' && line[i] != ' ')
          i++;
        sample.Name = line.Substring(0, i);
        Assert.Matches(MetricName, sample.Name);
        Assert.Equal(currentFamily, sample.Name);
        Assert.True(parsed.Types.ContainsKey(sample.Name), "sample before TYPE: " + line);
        if (i < line.Length && line[i] == '{') {
          i++;
          while (line[i] != '}') {
            int eq = line.IndexOf('=', i);
            string label = line.Substring(i, eq - i);
            Assert.Matches(LabelName, label);
            Assert.Equal('"', line[eq + 1]);
            StringBuilder value = new StringBuilder();
            int j = eq + 2;
            for (; ; j++) {
              Assert.True(j < line.Length, "unterminated label value: " + line);
              char c = line[j];
              if (c == '"')
                break;
              if (c == '\\') {
                char next = line[++j];
                if (next == 'n') value.Append('\n');
                else if (next == '\\') value.Append('\\');
                else if (next == '"') value.Append('"');
                else Assert.Fail("invalid escape \\" + next + " in " + line);
              } else {
                value.Append(c);
              }
            }
            Assert.False(sample.Labels.ContainsKey(label), "duplicate label " + label);
            sample.Labels[label] = value.ToString();
            i = j + 1;
            if (line[i] == ',')
              i++;
          }
          i++;
        }
        Assert.Equal(' ', line[i]);
        string number = line.Substring(i + 1);
        Assert.DoesNotContain(" ", number);   // no timestamps are written
        sample.Value = number switch {
          "NaN" => double.NaN,
          "+Inf" => double.PositiveInfinity,
          "-Inf" => double.NegativeInfinity,
          _ => double.Parse(number, NumberStyles.Float, CultureInfo.InvariantCulture)
        };
        string key = sample.Name + "|" + string.Join("|",
          sample.Labels.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value));
        Assert.True(series.Add(key), "duplicate series " + key);
        (sample.Name == "ohm_sensor_info" ? parsed.Info : parsed.Samples).Add(sample);
      }
      return parsed;
    }

    // ---- tests ------------------------------------------------------------------

    [Fact]
    public void WritesOneGaugeFamilyPerTypeWithLabels() {
      string text = PrometheusExporter.Write(new[] {
        Sample("CPU Package", SensorType.Temperature, 62.5f),
        Sample("CPU Total", SensorType.Load, 35f),
        Sample("CPU Package", SensorType.Power, 88.25f),
        Sample("GPU Core", SensorType.Temperature, 71f, "NVIDIA GeForce RTX 3070", HardwareType.GpuNvidia),
      }, "0.15.0");

      Parsed parsed = Parse(text);
      Assert.Equal("gauge", parsed.Types["ohm_temperature_celsius"]);
      Assert.Equal("gauge", parsed.Types["ohm_load_ratio"]);
      Assert.Equal("gauge", parsed.Types["ohm_power_watts"]);
      Assert.Equal("gauge", parsed.Types["ohm_build_info"]);

      ParsedSample gpu = parsed.Samples.Single(s => s.Labels.GetValueOrDefault("sensor") == "GPU Core");
      Assert.Equal("ohm_temperature_celsius", gpu.Name);
      Assert.Equal("NVIDIA GeForce RTX 3070", gpu.Labels["hardware"]);
      Assert.Equal("gpu_nvidia", gpu.Labels["hardware_type"]);
      Assert.Equal("/gpu-nvidia/0/temperature/0", gpu.Labels["id"]);
      Assert.Equal(71, gpu.Value);

      ParsedSample info = parsed.Samples.Single(s => s.Name == "ohm_build_info");
      Assert.Equal("0.15.0", info.Labels["version"]);
      Assert.Equal(1, info.Value);
    }

    [Fact]
    public void ConvertsToBaseUnits() {
      Parsed parsed = Parse(PrometheusExporter.Write(new[] {
        Sample("CPU Total", SensorType.Load, 45.3f),
        Sample("Core #1", SensorType.Clock, 5600f),
        Sample("Memory Used", SensorType.Data, 2f, id: "/ram/data/0"),
        Sample("GPU Memory Used", SensorType.SmallData, 512f, id: "/gpu/smalldata/0"),
        Sample("Read Rate", SensorType.Throughput, 1.5f),
        Sample("tCL", SensorType.Timing, 14f),
        Sample("Capacity", SensorType.Energy, 1000f),
        Sample("Fan #1", SensorType.Fan, 1234f),
      }));

      double Value(string sensor) => parsed.Samples.Single(s => s.Labels["sensor"] == sensor).Value;
      string Family(string sensor) => parsed.Samples.Single(s => s.Labels["sensor"] == sensor).Name;

      Assert.Equal(0.453, Value("CPU Total"), 12);
      Assert.Equal("ohm_load_ratio", Family("CPU Total"));
      Assert.Equal(5.6e9, Value("Core #1"));
      Assert.Equal("ohm_clock_hertz", Family("Core #1"));
      Assert.Equal(2.0 * 1024 * 1024 * 1024, Value("Memory Used"));
      Assert.Equal(512.0 * 1024 * 1024, Value("GPU Memory Used"));
      Assert.Equal("ohm_data_bytes", Family("Memory Used"));
      Assert.Equal("ohm_data_bytes", Family("GPU Memory Used"));
      Assert.Equal(1.5 * 1024 * 1024, Value("Read Rate"));
      Assert.Equal("ohm_throughput_bytes_per_second", Family("Read Rate"));
      Assert.Equal(14.0, Value("tCL") * 1e9, 9);
      Assert.Equal(3600, Value("Capacity"), 9);
      Assert.Equal("ohm_fan_rpm", Family("Fan #1"));
    }

    [Fact]
    public void FamiliesSharingANameAreWrittenAsOneBlock() {
      string text = PrometheusExporter.Write(new[] {
        Sample("Used", SensorType.Data, 1f, id: "/a/data/0"),
        Sample("Temp", SensorType.Temperature, 40f),
        Sample("Small", SensorType.SmallData, 1f, id: "/a/smalldata/0"),
      });
      Parse(text);   // fails if ohm_data_bytes appears in two blocks
      Assert.Single(Regex.Matches(text, "# TYPE ohm_data_bytes "));
    }

    [Fact]
    public void EscapesLabelValues() {
      string text = PrometheusExporter.Write(new[] {
        Sample("Say \"hi\" \\ back\nslash", SensorType.Temperature, 1f, hardware: "Ünïcode ✓ GPU"),
      });
      Assert.Contains("sensor=\"Say \\\"hi\\\" \\\\ back\\nslash\"", text);
      Parsed parsed = Parse(text);
      ParsedSample sample = Assert.Single(parsed.Samples);
      Assert.Equal("Say \"hi\" \\ back\nslash", sample.Labels["sensor"]);
      Assert.Equal("Ünïcode ✓ GPU", sample.Labels["hardware"]);
    }

    [Fact]
    public void SkipsSensorsWithoutAFiniteValue() {
      string text = PrometheusExporter.Write(new[] {
        Sample("None", SensorType.Temperature, null),
        Sample("NaN", SensorType.Temperature, float.NaN, id: "/x/1"),
        Sample("Inf", SensorType.Power, float.PositiveInfinity, id: "/x/2"),
        Sample("Fine", SensorType.Voltage, 1.2f),
      });
      Parsed parsed = Parse(text);
      Assert.Equal("Fine", Assert.Single(parsed.Samples).Labels["sensor"]);
      Assert.DoesNotContain("ohm_temperature_celsius", text);
    }

    [Fact]
    public void TheSourceIsASeparateInfoSeriesSoCalibratingKeepsTheReadingSeries() {
      SensorSample measured = Sample("CPU Package", SensorType.Power, 65f);
      Parsed before = Parse(PrometheusExporter.Write(new[] { measured }));
      Parsed after = Parse(PrometheusExporter.Write(new[] { measured with { Source = SensorSource.Calibrated } }));

      ParsedSample reading = Assert.Single(before.Samples);
      Assert.False(reading.Labels.ContainsKey("source"));
      Assert.Equal(reading.Labels, Assert.Single(after.Samples).Labels);

      ParsedSample info = Assert.Single(before.Info);
      Assert.Equal(new[] { "id", "source" }, info.Labels.Keys.OrderBy(k => k, StringComparer.Ordinal));
      Assert.Equal(reading.Labels["id"], info.Labels["id"]);
      Assert.Equal("measured", info.Labels["source"]);
      Assert.Equal(1, info.Value);
      Assert.Equal("calibrated", Assert.Single(after.Info).Labels["source"]);
      Assert.Equal("gauge", before.Types["ohm_sensor_info"]);
    }

    [Fact]
    public void SensorsWithoutAReadingHaveNoInfoSeries() {
      Parsed parsed = Parse(PrometheusExporter.Write(new[] {
        Sample("None", SensorType.Temperature, null),
        Sample("Fine", SensorType.Voltage, 1.2f),
      }));
      Assert.Equal("/intelcpu/0/voltage/0", Assert.Single(parsed.Info).Labels["id"]);
    }

    [Fact]
    public void EmptyInputIsValid() {
      Assert.Equal("", PrometheusExporter.Write(Array.Empty<SensorSample>()));
    }

    [Fact]
    public void ValuesUseTheShortestDecimalForm() {
      Assert.Equal("45.3", PrometheusExporter.FormatValue(45.3f, 1));
      Assert.Equal("0.453", PrometheusExporter.FormatValue(45.3f, 0.01));
      Assert.Equal("-12.5", PrometheusExporter.FormatValue(-12.5f, 1));
      Assert.Equal("NaN", PrometheusExporter.FormatValue(float.NaN, 1));
      Assert.Equal("+Inf", PrometheusExporter.FormatValue(float.PositiveInfinity, 1));
    }

    [Fact]
    public void EveryTypeHasAValidFamilyName() {
      foreach (SensorType type in Enum.GetValues<SensorType>()) {
        PrometheusExporter.Family family = PrometheusExporter.FamilyOf(type);
        Assert.Matches(MetricName, family.Name);
        Assert.StartsWith("ohm_", family.Name);
        Assert.True(family.Scale > 0);
      }
      Assert.Equal("gpu_nvidia", PrometheusExporter.HardwareTypeLabel(HardwareType.GpuNvidia));
      Assert.Equal("cpu", PrometheusExporter.HardwareTypeLabel(HardwareType.CPU));
      Assert.Equal("hdd", PrometheusExporter.HardwareTypeLabel(HardwareType.HDD));
      Assert.Equal("super_io", PrometheusExporter.HardwareTypeLabel(HardwareType.SuperIO));
      Assert.Equal("embedded_controller", PrometheusExporter.HardwareTypeLabel(HardwareType.EmbeddedController));
    }

    [Fact]
    public void ObjectIdsAreTopicSafe() {
      Assert.Equal("intelcpu_0_temperature_0", SensorSamples.ObjectId("/intelcpu/0/temperature/0"));
      Assert.Equal("gpu_nvidia_0_load_1", SensorSamples.ObjectId("/gpu-nvidia/0/load/1"));
      Assert.Equal("hdd_0", SensorSamples.ObjectId("/HDD/0/"));
      Assert.Equal("unnamed", SensorSamples.ObjectId("///"));
    }
  }
}
