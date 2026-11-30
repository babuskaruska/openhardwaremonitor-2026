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
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.GameLab {

  /// <summary>An average and a maximum; NaN when never measured.</summary>
  public struct SessionMetric {
    public double Average;
    public double Max;

    public static SessionMetric None {
      get { return new SessionMetric { Average = double.NaN, Max = double.NaN }; }
    }

    public bool HasValue {
      get { return !double.IsNaN(Average); }
    }
  }

  /// <summary>
  /// The course of a session in equal steps (10 s, doubled whenever it would
  /// pass 360 points): frame rate, temperatures, power and graphics load.
  /// NaN where nothing was measured.
  /// </summary>
  public sealed class GameTimeline {
    public const int MaxPoints = 360;
    public int StepSeconds { get; set; } = 10;
    public List<float> Fps { get; } = new List<float>();
    public List<float> CpuTemperature { get; } = new List<float>();
    public List<float> GpuTemperature { get; } = new List<float>();
    public List<float> WallWatts { get; } = new List<float>();
    public List<float> GpuLoad { get; } = new List<float>();

    public int Count {
      get { return Fps.Count; }
    }

    internal IEnumerable<(string Key, List<float> Values)> Series() {
      yield return ("fps", Fps);
      yield return ("cpuT", CpuTemperature);
      yield return ("gpuT", GpuTemperature);
      yield return ("wall", WallWatts);
      yield return ("gpuLoad", GpuLoad);
    }
  }

  /// <summary>One played session of one game.</summary>
  public sealed class GameSessionRecord {
    public DateTime StartUtc { get; set; }
    /// <summary>Seconds of play: while the game presented or was in the foreground.</summary>
    public double Seconds { get; set; }
    public string Exe { get; set; } = "";
    /// <summary>From the game's own file version information (local only), else the file name.</summary>
    public string Name { get; set; } = "";
    public long Frames { get; set; }
    public double AverageFps { get; set; } = double.NaN;
    public double Low1Fps { get; set; } = double.NaN;
    public double Low01Fps { get; set; } = double.NaN;
    /// <summary>1 % low ÷ average, percent.</summary>
    public double Stability { get; set; } = double.NaN;
    public long Hitches { get; set; }
    /// <summary>"Exclusive full screen", "Flip model", "Copy"; null when not known.</summary>
    public string? PresentMode { get; set; }
    /// <summary>"DXGI", "D3D9" or "Kernel": where the frame times came from.</summary>
    public string? Source { get; set; }
    public int SyncInterval { get; set; } = -1;
    public SessionMetric CpuTemperature { get; set; } = SessionMetric.None;
    public SessionMetric GpuTemperature { get; set; } = SessionMetric.None;
    public SessionMetric CpuPower { get; set; } = SessionMetric.None;
    public SessionMetric GpuPower { get; set; } = SessionMetric.None;
    public SessionMetric CpuLoad { get; set; } = SessionMetric.None;
    public SessionMetric GpuLoad { get; set; } = SessionMetric.None;
    public SessionMetric WallPower { get; set; } = SessionMetric.None;
    public double VramPeakPercent { get; set; } = double.NaN;
    /// <summary>Energy from the wall during the session, kWh (the Energy engine's figure: measured, estimated or calibrated).</summary>
    public double KWh { get; set; }
    /// <summary>What that energy cost at the prices of each moment; null without a price.</summary>
    public double? Cost { get; set; }
    public string? Currency { get; set; }
    /// <summary>Seconds a limit was on, by "cpu-thermal", "gpu-power" and so on.</summary>
    public Dictionary<string, double> ThrottleSeconds { get; } = new Dictionary<string, double>(StringComparer.Ordinal);
    /// <summary>Episodes in the throttling log during the session.</summary>
    public int ThrottleEpisodes { get; set; }
    public List<BottleneckHint> Hints { get; } = new List<BottleneckHint>();
    public GameTimeline Timeline { get; } = new GameTimeline();

    public DateTime EndUtc {
      get { return StartUtc.AddSeconds(Seconds); }
    }

    public BottleneckHint? Bottleneck {
      get { return Hints.Count > 0 ? Hints[0] : null; }
    }

    /// <summary>Average FPS per watt drawn from the wall; NaN when unknown.</summary>
    public double FpsPerWallWatt {
      get { return PerWatt(AverageFps, WallPower.Average); }
    }

    /// <summary>Average FPS per watt of the graphics card; NaN when unknown.</summary>
    public double FpsPerGpuWatt {
      get { return PerWatt(AverageFps, GpuPower.Average); }
    }

    private static double PerWatt(double fps, double watts) {
      return double.IsNaN(fps) || double.IsNaN(watts) || watts < 1 ? double.NaN : fps / watts;
    }
  }

  /// <summary>
  /// game-sessions.json: every recorded session, oldest first, for two
  /// years (at most 5000). Written atomically with a ".bak" of the previous
  /// save, like the other history files; Settings › Data and backup takes
  /// it into a backup with the rest of the data folder.
  /// </summary>
  public sealed class GameSessionLog {

    public const string FileName = "game-sessions.json";
    public const string FormatName = "ohm-game-sessions";
    public const int FormatVersion = 1;
    public const int RetentionDays = 730;
    public const int MaxSessions = 5000;

    public DateTime CreatedUtc { get; set; }
    public List<GameSessionRecord> Sessions { get; } = new List<GameSessionRecord>();

    public GameSessionLog Copy() {
      GameSessionLog copy = new GameSessionLog { CreatedUtc = CreatedUtc };
      copy.Sessions.AddRange(Sessions);   // records are not changed once stored
      return copy;
    }

    /// <summary>Drops sessions older than two years and the oldest beyond the cap; true when any went.</summary>
    public bool Prune(DateTime nowUtc) {
      DateTime cutoff = nowUtc.AddDays(-RetentionDays);
      int removed = Sessions.RemoveAll(s => s.StartUtc < cutoff);
      if (Sessions.Count > MaxSessions) {
        removed += Sessions.Count - MaxSessions;
        Sessions.RemoveRange(0, Sessions.Count - MaxSessions);
      }
      return removed > 0;
    }

    public void Add(GameSessionRecord record) {
      int at = Sessions.FindLastIndex(s => s.StartUtc <= record.StartUtc);
      Sessions.Insert(at + 1, record);
      if (Sessions.Count > MaxSessions)
        Sessions.RemoveRange(0, Sessions.Count - MaxSessions);
    }

    // ---- file ---------------------------------------------------------------------------

    public byte[] Serialize(DateTime savedUtc) {
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        w.WriteStartObject();
        w.WriteString("format", FormatName);
        w.WriteNumber("version", FormatVersion);
        w.WriteString("saved", HealthFile.Utc(savedUtc));
        w.WriteString("created", HealthFile.Utc(CreatedUtc));
        w.WriteStartArray("sessions");
        foreach (GameSessionRecord s in Sessions)
          Write(w, s);
        w.WriteEndArray();
        w.WriteEndObject();
        w.Flush();
        return stream.ToArray();
      }
    }

    private static void Write(Utf8JsonWriter w, GameSessionRecord s) {
      w.WriteStartObject();
      w.WriteString("start", HealthFile.Utc(s.StartUtc));
      HealthFile.WriteNumber(w, "seconds", s.Seconds, 0);
      w.WriteString("exe", s.Exe);
      w.WriteString("name", s.Name);
      w.WriteNumber("frames", s.Frames);
      HealthFile.WriteNumber(w, "fps", s.AverageFps, 1);
      HealthFile.WriteNumber(w, "low1", s.Low1Fps, 1);
      HealthFile.WriteNumber(w, "low01", s.Low01Fps, 1);
      HealthFile.WriteNumber(w, "stability", s.Stability, 1);
      w.WriteNumber("hitches", s.Hitches);
      if (s.PresentMode != null)
        w.WriteString("presentMode", s.PresentMode);
      if (s.Source != null)
        w.WriteString("source", s.Source);
      if (s.SyncInterval >= 0)
        w.WriteNumber("syncInterval", s.SyncInterval);
      WriteMetric(w, "cpuTemp", s.CpuTemperature);
      WriteMetric(w, "gpuTemp", s.GpuTemperature);
      WriteMetric(w, "cpuPower", s.CpuPower);
      WriteMetric(w, "gpuPower", s.GpuPower);
      WriteMetric(w, "cpuLoad", s.CpuLoad);
      WriteMetric(w, "gpuLoad", s.GpuLoad);
      WriteMetric(w, "wall", s.WallPower);
      HealthFile.WriteNumber(w, "vramPeak", s.VramPeakPercent, 1);
      HealthFile.WriteNumber(w, "kWh", s.KWh, 4);
      if (s.Cost.HasValue)
        HealthFile.WriteNumber(w, "cost", s.Cost.Value, 4);
      if (s.Currency != null)
        w.WriteString("currency", s.Currency);
      if (s.ThrottleSeconds.Count > 0) {
        w.WriteStartObject("throttle");
        foreach (KeyValuePair<string, double> pair in s.ThrottleSeconds)
          HealthFile.WriteNumber(w, pair.Key, pair.Value, 0);
        w.WriteEndObject();
      }
      w.WriteNumber("throttleEpisodes", s.ThrottleEpisodes);
      w.WriteStartArray("hints");
      foreach (BottleneckHint h in s.Hints) {
        w.WriteStartObject();
        w.WriteString("kind", BottleneckHint.Key(h.Kind));
        w.WriteString("confidence", h.Confidence.ToString().ToLowerInvariant());
        w.WriteString("title", h.Title);
        w.WriteString("evidence", h.Evidence);
        if (h.Limits != null)
          w.WriteString("limits", h.Limits);
        w.WriteEndObject();
      }
      w.WriteEndArray();
      w.WriteStartObject("timeline");
      w.WriteNumber("step", s.Timeline.StepSeconds);
      foreach ((string key, List<float> values) in s.Timeline.Series()) {
        w.WriteStartArray(key);
        foreach (float v in values)
          HealthFile.WriteNumber(w, v, 1);
        w.WriteEndArray();
      }
      w.WriteEndObject();
      w.WriteEndObject();
    }

    private static void WriteMetric(Utf8JsonWriter w, string name, SessionMetric m) {
      if (!m.HasValue)
        return;
      w.WriteStartArray(name);
      HealthFile.WriteNumber(w, m.Average, 1);
      HealthFile.WriteNumber(w, m.Max, 1);
      w.WriteEndArray();
    }

    public static GameSessionLog Deserialize(byte[] data) {
      return HealthFile.Parse(data, FormatName, FormatVersion, (root, version) => {
        GameSessionLog log = new GameSessionLog { CreatedUtc = HealthFile.ReadUtc(root, "created") ?? DateTime.UtcNow };
        if (!root.TryGetProperty("sessions", out JsonElement sessions) || sessions.ValueKind != JsonValueKind.Array)
          return log;
        foreach (JsonElement e in sessions.EnumerateArray()) {
          GameSessionRecord? record = Read(e);
          if (record != null)
            log.Sessions.Add(record);
        }
        log.Sessions.Sort((a, b) => a.StartUtc.CompareTo(b.StartUtc));
        return log;
      });
    }

    private static GameSessionRecord? Read(JsonElement e) {
      DateTime? start = HealthFile.ReadUtc(e, "start");
      double seconds = HealthFile.ReadDouble(e, "seconds");
      string? exe = HealthFile.ReadString(e, "exe");
      if (!start.HasValue || double.IsNaN(seconds) || seconds < 0 || string.IsNullOrEmpty(exe))
        return null;
      GameSessionRecord s = new GameSessionRecord {
        StartUtc = start.Value,
        Seconds = seconds,
        Exe = exe!,
        Name = HealthFile.ReadString(e, "name") ?? exe!,
        Frames = (long)Math.Max(0, Nan0(HealthFile.ReadDouble(e, "frames"))),
        AverageFps = HealthFile.ReadDouble(e, "fps"),
        Low1Fps = HealthFile.ReadDouble(e, "low1"),
        Low01Fps = HealthFile.ReadDouble(e, "low01"),
        Stability = HealthFile.ReadDouble(e, "stability"),
        Hitches = (long)Math.Max(0, Nan0(HealthFile.ReadDouble(e, "hitches"))),
        PresentMode = HealthFile.ReadString(e, "presentMode"),
        Source = HealthFile.ReadString(e, "source"),
        SyncInterval = e.TryGetProperty("syncInterval", out _) ? HealthFile.ReadInt(e, "syncInterval") : -1,
        CpuTemperature = ReadMetric(e, "cpuTemp"),
        GpuTemperature = ReadMetric(e, "gpuTemp"),
        CpuPower = ReadMetric(e, "cpuPower"),
        GpuPower = ReadMetric(e, "gpuPower"),
        CpuLoad = ReadMetric(e, "cpuLoad"),
        GpuLoad = ReadMetric(e, "gpuLoad"),
        WallPower = ReadMetric(e, "wall"),
        VramPeakPercent = HealthFile.ReadDouble(e, "vramPeak"),
        KWh = Math.Max(0, Nan0(HealthFile.ReadDouble(e, "kWh"))),
        Currency = HealthFile.ReadString(e, "currency"),
        ThrottleEpisodes = Math.Max(0, HealthFile.ReadInt(e, "throttleEpisodes"))
      };
      double cost = HealthFile.ReadDouble(e, "cost");
      s.Cost = double.IsNaN(cost) ? (double?)null : cost;
      if (e.TryGetProperty("throttle", out JsonElement throttle) && throttle.ValueKind == JsonValueKind.Object)
        foreach (JsonProperty p in throttle.EnumerateObject()) {
          double v = HealthFile.Number(p.Value);
          if (!double.IsNaN(v) && v >= 0)
            s.ThrottleSeconds[p.Name] = v;
        }
      if (e.TryGetProperty("hints", out JsonElement hints) && hints.ValueKind == JsonValueKind.Array)
        foreach (JsonElement h in hints.EnumerateArray()) {
          string? title = HealthFile.ReadString(h, "title");
          string? evidence = HealthFile.ReadString(h, "evidence");
          if (title == null || evidence == null)
            continue;
          HintConfidence confidence = HealthFile.ReadString(h, "confidence") switch {
            "high" => HintConfidence.High,
            "medium" => HintConfidence.Medium,
            _ => HintConfidence.Low
          };
          s.Hints.Add(new BottleneckHint(BottleneckHint.ParseKind(HealthFile.ReadString(h, "kind")), confidence, title,
            evidence, HealthFile.ReadString(h, "limits")));
        }
      if (e.TryGetProperty("timeline", out JsonElement timeline) && timeline.ValueKind == JsonValueKind.Object) {
        int step = HealthFile.ReadInt(timeline, "step");
        s.Timeline.StepSeconds = step > 0 ? step : 10;
        foreach ((string key, List<float> values) in s.Timeline.Series()) {
          if (!timeline.TryGetProperty(key, out JsonElement array) || array.ValueKind != JsonValueKind.Array)
            continue;
          foreach (JsonElement v in array.EnumerateArray()) {
            if (values.Count >= GameTimeline.MaxPoints * 2)
              break;
            values.Add((float)HealthFile.Number(v));
          }
        }
        // Every series as long as the frame rate, so a chart can index them together.
        foreach ((string key, List<float> values) in s.Timeline.Series()) {
          while (values.Count < s.Timeline.Fps.Count)
            values.Add(float.NaN);
          if (values.Count > s.Timeline.Fps.Count)
            values.RemoveRange(s.Timeline.Fps.Count, values.Count - s.Timeline.Fps.Count);
        }
      }
      return s;
    }

    private static SessionMetric ReadMetric(JsonElement e, string name) {
      if (!e.TryGetProperty(name, out JsonElement array) || array.ValueKind != JsonValueKind.Array)
        return SessionMetric.None;
      return new SessionMetric { Average = HealthFile.At(array, 0), Max = HealthFile.At(array, 1) };
    }

    private static double Nan0(double v) {
      return double.IsNaN(v) ? 0 : v;
    }
  }
}
