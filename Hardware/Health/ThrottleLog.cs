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
using System.Text.Json;

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>What held a processor or graphics card back.</summary>
  public enum ThrottleReason {
    /// <summary>Too hot: the chip lowered its clocks to stay below its temperature limit.</summary>
    Thermal,
    /// <summary>At its power limit (PL1/PL2, PPT, the graphics card's power target).</summary>
    Power,
    /// <summary>At a current limit (TDC, EDC, IccMax).</summary>
    Current,
    /// <summary>The PROCHOT signal: the motherboard or its voltage regulators asked the processor to slow down.</summary>
    Prochot,
    /// <summary>A hardware slowdown of the graphics card: power brake or a signal from the board.</summary>
    Hardware,
    /// <summary>A limit flag with an unknown name.</summary>
    Other
  }

  public enum ThrottleDevice {
    Cpu,
    Gpu
  }

  /// <summary>One throttling episode: from its start until the limit was off for a while.</summary>
  internal sealed class ThrottleEpisode {
    public DateTime StartUtc;
    /// <summary>Seconds the limit was actually on (short gaps inside the episode excluded).</summary>
    public double Seconds;
    public ThrottleDevice Device;
    public string HardwareName = "";
    public ThrottleReason Reason;
    /// <summary>Which limit, when known: "PL1", "PL2", "PPT", "TDC", "EDC".</summary>
    public string? Detail;
    public double PeakTemperature = double.NaN;
    public double PeakPower = double.NaN;
    /// <summary>The program in the foreground when it started (file name only), or null.</summary>
    public string? App;
  }

  /// <summary>The stored episodes, oldest first.</summary>
  internal sealed class ThrottleLogData {

    public const int FormatVersion = 1;
    public const string FormatName = "ohm-throttle-log";

    public DateTime CreatedUtc;
    public readonly List<ThrottleEpisode> Episodes = new List<ThrottleEpisode>();

    internal static readonly string[] ReasonKeys = { "thermal", "power", "current", "prochot", "hardware", "other" };

    public ThrottleLogData Copy() {
      ThrottleLogData copy = new ThrottleLogData { CreatedUtc = CreatedUtc };
      copy.Episodes.AddRange(Episodes);   // episodes are not changed once stored
      return copy;
    }

    public byte[] Serialize(DateTime savedUtc) {
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        w.WriteStartObject();
        w.WriteString("format", FormatName);
        w.WriteNumber("version", FormatVersion);
        w.WriteString("saved", HealthFile.Utc(savedUtc));
        w.WriteString("created", HealthFile.Utc(CreatedUtc));
        w.WriteStartArray("episodes");
        foreach (ThrottleEpisode e in Episodes) {
          w.WriteStartObject();
          w.WriteString("t", HealthFile.Utc(e.StartUtc));
          w.WriteNumber("s", Math.Round(e.Seconds, 1));
          w.WriteString("d", e.Device == ThrottleDevice.Gpu ? "gpu" : "cpu");
          w.WriteString("h", e.HardwareName);
          w.WriteString("r", ReasonKeys[(int)e.Reason]);
          if (e.Detail != null)
            w.WriteString("x", e.Detail);
          if (!double.IsNaN(e.PeakTemperature))
            w.WriteNumber("pt", Math.Round(e.PeakTemperature, 1));
          if (!double.IsNaN(e.PeakPower))
            w.WriteNumber("pp", Math.Round(e.PeakPower, 1));
          if (e.App != null)
            w.WriteString("a", e.App);
          w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
        w.Flush();
        return stream.ToArray();
      }
    }

    public static ThrottleLogData Deserialize(byte[] data) {
      return HealthFile.Parse(data, FormatName, FormatVersion, (root, version) => {
        ThrottleLogData log = new ThrottleLogData {
          CreatedUtc = HealthFile.ReadUtc(root, "created") ?? DateTime.UtcNow
        };
        if (!root.TryGetProperty("episodes", out JsonElement episodes) || episodes.ValueKind != JsonValueKind.Array)
          return log;
        foreach (JsonElement e in episodes.EnumerateArray()) {
          DateTime? start = HealthFile.ReadUtc(e, "t");
          int reason = Array.IndexOf(ReasonKeys, HealthFile.ReadString(e, "r"));
          double seconds = HealthFile.ReadDouble(e, "s");
          if (!start.HasValue || reason < 0 || double.IsNaN(seconds) || seconds < 0)
            continue;
          log.Episodes.Add(new ThrottleEpisode {
            StartUtc = start.Value,
            Seconds = seconds,
            Device = HealthFile.ReadString(e, "d") == "gpu" ? ThrottleDevice.Gpu : ThrottleDevice.Cpu,
            HardwareName = HealthFile.ReadString(e, "h") ?? "",
            Reason = (ThrottleReason)reason,
            Detail = HealthFile.ReadString(e, "x"),
            PeakTemperature = HealthFile.ReadDouble(e, "pt"),
            PeakPower = HealthFile.ReadDouble(e, "pp"),
            App = HealthFile.ReadString(e, "a")
          });
        }
        log.Episodes.Sort((a, b) => a.StartUtc.CompareTo(b.StartUtc));
        return log;
      });
    }
  }
}
