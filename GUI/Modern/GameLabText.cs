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
using OpenHardwareMonitor.Hardware.GameLab;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>All the games played, one row each.</summary>
  internal sealed class GameSummary {
    public string Exe = "";
    public string Name = "";
    public int Sessions;
    public double Seconds;
    /// <summary>Total frames over total frame time.</summary>
    public double AverageFps = double.NaN;
    /// <summary>The sessions' 1 % lows, weighted by playing time.</summary>
    public double Low1Fps = double.NaN;
    public double FpsPerWallWatt = double.NaN;
    public double FpsPerGpuWatt = double.NaN;
    public double? Cost;
    public string? Currency;
    public DateTime LastUtc;
    public List<GameSessionRecord> Records = new List<GameSessionRecord>();
  }

  /// <summary>Game lab's words and numbers, without WinForms, so the tests can check them.</summary>
  internal static class GameLabText {

    private const string Dash = "—";

    private static CultureInfo C {
      get { return CultureInfo.CurrentCulture; }
    }

    /// <summary>"2 h 14 min", "45 min", "40 s".</summary>
    public static string Duration(double seconds) {
      if (double.IsNaN(seconds) || seconds < 0)
        return Dash;
      if (seconds < 60)
        return Math.Round(seconds).ToString("0", C) + " s";
      long minutes = (long)Math.Round(seconds / 60);
      if (minutes < 60)
        return minutes.ToString(C) + " min";
      long hours = minutes / 60;
      long rest = minutes % 60;
      return hours.ToString(C) + " h" + (rest > 0 ? " " + rest.ToString(C) + " min" : "");
    }

    /// <summary>A frame rate as a whole number: "92"; a dash when unknown.</summary>
    public static string Fps(double fps) {
      return double.IsNaN(fps) || double.IsInfinity(fps) ? Dash : Math.Round(fps).ToString("0", C);
    }

    /// <summary>A frame time: "10.9".</summary>
    public static string Ms(double ms) {
      return double.IsNaN(ms) || double.IsInfinity(ms) ? Dash : ms.ToString(ms < 100 ? "0.0" : "0", C);
    }

    /// <summary>Frames per second per watt: "0.27".</summary>
    public static string PerWatt(double value) {
      return double.IsNaN(value) || double.IsInfinity(value) ? Dash : value.ToString(value < 10 ? "0.00" : "0.0", C);
    }

    public static string Percent(double value) {
      return double.IsNaN(value) ? Dash : Math.Round(value).ToString("0", C) + " %";
    }

    public static string Temperature(double celsius) {
      return double.IsNaN(celsius) ? Dash : Math.Round(celsius).ToString("0", C) + " °C";
    }

    public static string Watts(double watts) {
      return double.IsNaN(watts) ? Dash : Math.Round(watts).ToString("0", C) + " W";
    }

    /// <summary>"31 c", "€1.24"; null without a price.</summary>
    public static string? Cost(double? cost, string? code) {
      if (!cost.HasValue || double.IsNaN(cost.Value))
        return null;
      return EnergyText.Money(cost.Value, GameLabService.CurrencySymbol(code ?? "EUR"), code ?? "EUR", C);
    }

    /// <summary>"Cyberpunk 2077, 2 h 14 min, 92 FPS, 1 % low 61, 31 c".</summary>
    public static string SessionLine(GameSessionRecord r, bool withName = true) {
      List<string> parts = new List<string>();
      if (withName)
        parts.Add(r.Name);
      parts.Add(Duration(r.Seconds));
      parts.Add(Fps(r.AverageFps) + " FPS");
      parts.Add(TrF("1 % low {0}", Fps(r.Low1Fps)));
      string? cost = Cost(r.Cost, r.Currency);
      if (cost != null)
        parts.Add(cost);
      return string.Join(", ", parts);
    }

    /// <summary>"Sat 28 Nov, 20:14".</summary>
    public static string When(DateTime utc, DateTime nowUtc) {
      DateTime local = utc.ToLocalTime();
      DateTime today = nowUtc.ToLocalTime().Date;
      string day = local.Date == today ? Tr("Today") : local.Date == today.AddDays(-1) ? Tr("Yesterday")
        : local.Year == today.Year ? local.ToString("ddd d MMM", EnergyText.DateCulture)
        : local.ToString(Tr("d MMM yyyy"), EnergyText.DateCulture);
      return day + ", " + local.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    public static string Confidence(HintConfidence confidence) {
      switch (confidence) {
        case HintConfidence.High: return Tr("High confidence");
        case HintConfidence.Medium: return Tr("Medium confidence");
        default: return Tr("Low confidence");
      }
    }

    /// <summary>"Flip model · V-Sync off · DXGI", from what is known.</summary>
    public static string PresentLine(string? mode, int syncInterval, bool tearing, string? source) {
      List<string> parts = new List<string>();
      if (mode != null)
        parts.Add(Tr(mode));   // kept in English with the session (GameSessionRecorder.PresentModeText)
      if (syncInterval == 0)
        parts.Add(tearing ? Tr("V-Sync off, tearing allowed") : Tr("V-Sync off"));
      else if (syncInterval > 0)
        parts.Add(Tr("V-Sync on"));
      if (source != null)
        parts.Add(source == "Kernel" ? Tr("Vulkan or OpenGL") : source);
      return string.Join("  ·  ", parts);
    }

    /// <summary>The lamp of the page header: text and state.</summary>
    public static (string Text, int Kind) Lamp(GameLabLive live) {
      // Kind: 0 neutral, 1 good, 2 warm.
      if (live.Mode == CaptureMode.Off)
        return (Tr("Off"), 0);
      if (live.Capture == CaptureState.NeedsAdministrator)
        return (Tr("Needs administrator"), 2);
      if (live.Capture == CaptureState.Unavailable)
        return (Tr("Not available"), 2);
      if (live.Playing)
        return (Tr("Live"), 1);
      if (live.Checking != null)
        return (TrF("Checking {0}", live.Checking), 0);
      return (Tr("Waiting for a game"), 0);
    }

    /// <summary>One row per game, most recently played first.</summary>
    public static List<GameSummary> Summaries(IReadOnlyList<GameSessionRecord> sessions) {
      Dictionary<string, GameSummary> byExe = new Dictionary<string, GameSummary>(StringComparer.OrdinalIgnoreCase);
      foreach (GameSessionRecord r in sessions) {
        if (!byExe.TryGetValue(r.Exe, out GameSummary? g))
          byExe[r.Exe] = g = new GameSummary { Exe = r.Exe };
        g.Records.Add(r);
      }
      List<GameSummary> list = new List<GameSummary>();
      foreach (GameSummary g in byExe.Values) {
        g.Records.Sort((a, b) => a.StartUtc.CompareTo(b.StartUtc));
        GameSessionRecord last = g.Records[g.Records.Count - 1];
        g.Name = last.Name;
        g.LastUtc = last.StartUtc;
        g.Sessions = g.Records.Count;
        double frames = 0, frameSeconds = 0, lowWeight = 0, lowSum = 0, wallWeight = 0, wallSum = 0, gpuWeight = 0,
          gpuSum = 0, cost = 0;
        bool priced = false;
        foreach (GameSessionRecord r in g.Records) {
          g.Seconds += r.Seconds;
          if (r.Frames > 0 && !double.IsNaN(r.AverageFps) && r.AverageFps > 0) {
            frames += r.Frames;
            frameSeconds += r.Frames / r.AverageFps;
          }
          if (!double.IsNaN(r.Low1Fps)) {
            lowSum += r.Low1Fps * r.Seconds;
            lowWeight += r.Seconds;
          }
          if (!double.IsNaN(r.FpsPerWallWatt)) {
            wallSum += r.FpsPerWallWatt * r.Seconds;
            wallWeight += r.Seconds;
          }
          if (!double.IsNaN(r.FpsPerGpuWatt)) {
            gpuSum += r.FpsPerGpuWatt * r.Seconds;
            gpuWeight += r.Seconds;
          }
          if (r.Cost.HasValue) {
            cost += r.Cost.Value;
            priced = true;
            g.Currency ??= r.Currency;
          }
        }
        g.AverageFps = frameSeconds > 0 ? frames / frameSeconds : double.NaN;
        g.Low1Fps = lowWeight > 0 ? lowSum / lowWeight : double.NaN;
        g.FpsPerWallWatt = wallWeight > 0 ? wallSum / wallWeight : double.NaN;
        g.FpsPerGpuWatt = gpuWeight > 0 ? gpuSum / gpuWeight : double.NaN;
        g.Cost = priced ? cost : (double?)null;
        list.Add(g);
      }
      list.Sort((a, b) => b.LastUtc.CompareTo(a.LastUtc));
      return list;
    }
  }
}
