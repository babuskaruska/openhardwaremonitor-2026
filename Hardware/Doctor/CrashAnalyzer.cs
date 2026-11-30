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
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Reports;

namespace OpenHardwareMonitor.Hardware.Doctor {

  /// <summary>One signal around an event: the mean and the peak over the minutes before it.</summary>
  public sealed class SignalWindow {
    public DoctorSignal Signal { get; init; }
    public double Mean { get; init; }
    public double Max { get; init; }
    public string Source { get; init; } = "";
    public bool Approximate { get; init; }
  }

  /// <summary>What the PC was doing just before an event, as far as the history knows.</summary>
  public sealed class IncidentContext {
    /// <summary>The history had readings close enough before the event.</summary>
    public bool HasReadings { get; init; }
    /// <summary>Why there are no readings, when there are none.</summary>
    public string? Missing { get; init; }
    public DateTime? LastReadingUtc { get; init; }
    public List<SignalWindow> Readings { get; init; } = new List<SignalWindow>();
    /// <summary>The program in front, from the throttling log, when it noted one shortly before.</summary>
    public string? App { get; init; }
    /// <summary>"the graphics card was held back by its power limit", from the throttling log.</summary>
    public string? Throttling { get; init; }
    public bool HeavyCpu { get; init; }
    public bool HeavyGpu { get; init; }
    public bool HighPower { get; init; }
    public bool Hot { get; init; }
    public bool Idle { get; init; }
    /// <summary>The power figure the high-power test used (W), and what it is.</summary>
    public double? Power { get; init; }
    public string? PowerBasis { get; init; }

    public SignalWindow? Find(DoctorSignal signal) => Readings.Find(r => r.Signal == signal);

    /// <summary>"GPU 97 % at 312 W, 83 °C; CPU 41 %, 71 °C; system 356 W (power supply)".</summary>
    public string Summary {
      get {
        if (!HasReadings)
          return Missing ?? Tr("No readings from just before.");
        CultureInfo c = CultureInfo.InvariantCulture;
        List<string> parts = new List<string>();
        string Part(string label, DoctorSignal load, DoctorSignal power, DoctorSignal temperature) {
          List<string> bits = new List<string>();
          SignalWindow? l = Find(load), p = Find(power), t = Find(temperature);
          if (l != null) bits.Add(l.Mean.ToString("0", c) + " %");
          if (p != null) bits.Add(p.Max.ToString("0", c) + " W");
          if (t != null) bits.Add(t.Max.ToString("0", c) + " °C");
          return bits.Count == 0 ? "" : label + " " + string.Join(", ", bits);
        }
        string gpu = Part("GPU", DoctorSignal.GpuLoad, DoctorSignal.GpuPower, DoctorSignal.GpuTemperature);
        string cpu = Part("CPU", DoctorSignal.CpuLoad, DoctorSignal.CpuPower, DoctorSignal.CpuTemperature);
        if (gpu.Length > 0) parts.Add(gpu);
        if (cpu.Length > 0) parts.Add(cpu);
        SignalWindow? psu = Find(DoctorSignal.PsuOutputPower);
        if (psu != null)
          parts.Add(TrF("power supply {0} W", psu.Max.ToString("0", c)));
        return parts.Count == 0 ? Tr("Readings were recorded, but none of load, power or temperature.") : string.Join("; ", parts);
      }
    }
  }

  /// <summary>One crash, restart or error, with the events behind it and what the PC was doing.</summary>
  public sealed class CrashIncident {
    public DateTime TimeUtc { get; init; }
    public CrashEventKind Kind { get; init; }
    public List<CrashEvent> Events { get; init; } = new List<CrashEvent>();
    /// <summary>How many events of the same kind and device this incident stands for (disk and corrected errors are grouped by hour).</summary>
    public int Count { get; init; } = 1;
    public StopCodeInfo? Stop { get; init; }
    public bool PowerButton { get; init; }
    public string? Device { get; init; }
    public IncidentContext Context { get; init; } = new IncidentContext();

    /// <summary>"Stop error 0x00000124 WHEA_UNCORRECTABLE_ERROR".</summary>
    public string Title {
      get {
        CultureInfo c = CultureInfo.InvariantCulture;
        switch (Kind) {
          case CrashEventKind.StopError: return Stop != null ? TrF("Blue screen {0}", Stop.Title) : Tr("Blue screen");
          case CrashEventKind.UnexpectedRestart: return PowerButton ? Tr("Switched off with the power button") : Tr("Unexpected restart");
          case CrashEventKind.DisplayDriverReset: return Device != null ? TrF("Display driver reset ({0})", Device) : Tr("Display driver reset");
          case CrashEventKind.HardwareError:
            string what = Events.Count > 0 && Events[0].Corrected ? Tr("Corrected hardware error") : Tr("Hardware error");
            if (Device != null)
              what = TrF("{0} ({1})", what, Device);
            return Count > 1 ? TrF("{0} × {1}", Count.ToString(c), what) : what;
          case CrashEventKind.DiskError:
            if (Count > 1)
              return Device != null ? TrF("{0} × disk error on {1}", Count.ToString(c), Device) : TrF("{0} × disk error", Count.ToString(c));
            return Device != null ? TrF("Disk error on {0}", Device) : Tr("Disk error");
          case CrashEventKind.FileSystemError: return Device != null ? TrF("File system error on {0}", Device) : Tr("File system error");
          default: return Tr("OHM Bench crashed");
        }
      }
    }
  }

  /// <summary>The crash analysis: the incidents, newest first, and findings with evidence, confidence and limits.</summary>
  public sealed class CrashAnalysis {
    public DateTime GeneratedUtc { get; init; }
    public int Days { get; init; }
    public List<CrashIncident> Incidents { get; init; } = new List<CrashIncident>();
    /// <summary>Findings in the health report's model (Area "Crashes").</summary>
    public List<HealthItem> Findings { get; init; } = new List<HealthItem>();
    public string? Problem { get; init; }
    public string HistoryName { get; init; } = "";
    public int Restarts { get; init; }
    public int StopErrors { get; init; }
    public int DisplayResets { get; init; }
    public int DiskErrors { get; init; }
    /// <summary>The worst finding's verdict.</summary>
    public HealthVerdict Verdict { get; init; }
    /// <summary>The first finding's headline: the one to show at a glance.</summary>
    public string Headline { get; init; } = "";
  }

  /// <summary>The thresholds the correlation uses; named so tests and the documentation agree.</summary>
  public static class CrashThresholds {
    /// <summary>Load at or above this is heavy, %.</summary>
    public const double HeavyLoad = 80;
    /// <summary>Both loads below this is idle or light, %.</summary>
    public const double IdleLoad = 20;
    /// <summary>The power supply's output at or above this is high, W.</summary>
    public const double HighSystemPower = 300;
    /// <summary>Without power supply telemetry: processor plus graphics card at or above this is high, W.</summary>
    public const double HighComponentPower = 250;
    /// <summary>A processor temperature at or above its TjMax is hot; without a TjMax, at or above this.</summary>
    public const double CpuLimitWithoutTjMax = 95;
    /// <summary>Only when nothing is known about the sensor (not even that it is a processor's): hot from here, °C.</summary>
    public const double HotCpu = 90;
    /// <summary>The same for a graphics card temperature; a known graphics card uses the stress test's core limit.</summary>
    public const double HotGpu = 85;

    /// <summary>The temperature at which a processor temperature counts as hot (see the constants above).</summary>
    public static double CpuHotLimit(SignalBinding? binding) {
      if (binding?.TemperatureLimit is double limit && double.IsFinite(limit))
        return limit;
      return binding != null && binding.HardwareType == HardwareType.CPU ? CpuLimitWithoutTjMax : HotCpu;
    }

    /// <summary>The temperature at which a graphics card temperature counts as hot.</summary>
    public static double GpuHotLimit(SignalBinding? binding) {
      if (binding?.TemperatureLimit is double limit && double.IsFinite(limit))
        return limit;
      return binding != null && (binding.HardwareType == HardwareType.GpuNvidia ||
        binding.HardwareType == HardwareType.GpuAti || binding.HardwareType == HardwareType.GpuIntel)
        ? Stress.StressService.DefaultGpuTemperatureLimit : HotGpu;
    }
    /// <summary>The span before the last reading that describes "just before", minutes.</summary>
    public const double WindowMinutes = 3;
    /// <summary>
    /// A restart is logged when Windows starts again, and the history is
    /// saved every ten minutes: the last reading may be this far before the
    /// restart event and still be "just before" it, minutes.
    /// </summary>
    public const double MaxGapRestart = 20;
    /// <summary>For events logged as they happen (display resets, app crashes), minutes.</summary>
    public const double MaxGapLive = 3;
    /// <summary>A pattern needs at least this many incidents with readings that match it.</summary>
    public const int MinPatternMatches = 2;
    /// <summary>… and this share of the incidents with readings.</summary>
    public const double MinPatternShare = 2.0 / 3.0;
    /// <summary>Medium confidence needs this many matches and this share; correlation alone never gives high confidence.</summary>
    public const int MediumPatternMatches = 3;
    public const double MediumPatternShare = 0.75;
    /// <summary>Restart and stop error events this close together are one crash, minutes.</summary>
    public const double MergeMinutes = 10;
    /// <summary>This many crashes in the period is a problem in itself, whatever the cause.</summary>
    public const int ProblemRestarts = 5;
    public const int WatchDisplayResets = 3;
    public const int WatchCorrectedErrors = 3;
  }

  /// <summary>Everything the crash analysis reads. Only the events are needed; the rest adds context.</summary>
  public sealed class CrashAnalysisInput {
    public DateTime NowUtc { get; set; } = DateTime.UtcNow;
    public int Days { get; set; } = 30;
    public IReadOnlyList<CrashEvent> Events { get; set; } = Array.Empty<CrashEvent>();
    public string? Problem { get; set; }
    public ISensorHistorySource? History { get; set; }
    /// <summary>The throttling log's recent episodes: the program in front and what held the hardware back.</summary>
    public IReadOnlyList<ThrottleEvent>? Throttling { get; set; }
  }

  /// <summary>A pattern the incidents share.</summary>
  internal enum CrashPattern {
    None,
    GpuHeavyHighPower,
    CpuHeavyHighPower,
    HeavyHighPower,
    Hot,
    Idle
  }

  /// <summary>
  /// Groups crash events into incidents, looks up what the PC was doing just
  /// before each, and says what they have in common. A shared pattern is a
  /// correlation: it is worded as "possible", needs at least two incidents
  /// with readings, and never gets more than medium confidence.
  /// </summary>
  public static class CrashAnalyzer {

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;
    public const string Area = "Crashes";

    public static CrashAnalysis Analyze(CrashAnalysisInput input) {
      DateTime since = input.NowUtc.AddDays(-input.Days);
      List<CrashEvent> events = new List<CrashEvent>();
      foreach (CrashEvent e in input.Events)
        if (e.TimeUtc >= since && e.TimeUtc <= input.NowUtc.AddMinutes(5))
          events.Add(e);
      events.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));
      List<CrashIncident> incidents = Group(events, input.History, input.Throttling, input.NowUtc);
      incidents.Sort((a, b) => b.TimeUtc.CompareTo(a.TimeUtc));

      List<HealthItem> findings = new List<HealthItem>();
      string historyName = input.History?.Name ?? Tr("no sensor history");
      List<CrashIncident> restarts = incidents.FindAll(i => i.Kind == CrashEventKind.StopError || i.Kind == CrashEventKind.UnexpectedRestart);
      if (input.Problem != null && events.Count == 0) {
        findings.Add(new HealthItem {
          Area = Area, Verdict = HealthVerdict.NotEnoughData, Headline = input.Problem,
          Limits = Tr("Without the Windows logs, crashes and restarts cannot be seen.")
        }.Named(() => Tr("Crashes and restarts")));
      } else {
        findings.Add(RestartFinding(restarts, input, historyName));
        AddStopCodes(findings, restarts, input.Days);
        AddDisplayResets(findings, incidents.FindAll(i => i.Kind == CrashEventKind.DisplayDriverReset), input.Days);
        AddHardwareErrors(findings, events.FindAll(e => e.Kind == CrashEventKind.HardwareError), input.Days);
        AddDisk(findings, events, input.Days);
        AddAppCrashes(findings, incidents.FindAll(i => i.Kind == CrashEventKind.AppCrash), input.Days);
      }
      foreach (HealthItem item in findings)
        Settle(item);
      HealthVerdict worst = HealthVerdict.NotEnoughData;
      HealthItem? lead = null;
      foreach (HealthItem item in findings) {
        if (lead == null || item.Verdict > lead.Verdict)
          lead = item;
        if (item.Verdict > worst)
          worst = item.Verdict;
      }
      return new CrashAnalysis {
        GeneratedUtc = input.NowUtc,
        Days = input.Days,
        Incidents = incidents,
        Findings = findings,
        Problem = input.Problem,
        HistoryName = historyName,
        Restarts = restarts.Count,
        StopErrors = restarts.FindAll(i => i.Kind == CrashEventKind.StopError).Count,
        DisplayResets = events.FindAll(e => e.Kind == CrashEventKind.DisplayDriverReset).Count,
        DiskErrors = events.FindAll(e => e.Kind == CrashEventKind.DiskError || e.Kind == CrashEventKind.FileSystemError).Count,
        Verdict = worst,
        Headline = lead?.Headline ?? ""
      };
    }

    /// <summary>The health report's rule: a problem resting on little data is one to watch.</summary>
    internal static void Settle(HealthItem item) {
      if (item.Verdict == HealthVerdict.Problem && item.Confidence <= HealthConfidence.Low) {
        item.Verdict = HealthVerdict.Watch;
        item.Evidence.Add(Tr("Shown as one to keep an eye on rather than a problem: there is too little data to be sure."));
      }
      if (item.Verdict == HealthVerdict.NotEnoughData)
        item.Confidence = HealthConfidence.None;
    }

    // ---- grouping -----------------------------------------------------------------------

    internal static List<CrashIncident> Group(List<CrashEvent> events, ISensorHistorySource? history,
      IReadOnlyList<ThrottleEvent>? throttling, DateTime nowUtc) {
      List<CrashIncident> incidents = new List<CrashIncident>();
      bool[] used = new bool[events.Count];
      for (int i = 0; i < events.Count; i++) {
        if (used[i])
          continue;
        CrashEvent e = events[i];
        if (e.IsRestart) {
          // A Kernel-Power 41 and the stop error report written at the same start are one crash;
          // an uncorrected hardware error logged with them belongs to it too.
          List<CrashEvent> group = new List<CrashEvent> { e };
          used[i] = true;
          for (int j = i + 1; j < events.Count && (events[j].TimeUtc - e.TimeUtc).TotalMinutes <= CrashThresholds.MergeMinutes; j++) {
            CrashEvent o = events[j];
            if (used[j])
              continue;
            bool sameCrash = (o.IsRestart && o.Kind != e.Kind && !group.Exists(g => g.Kind == o.Kind)) ||
              (o.Kind == CrashEventKind.HardwareError && !o.Corrected);
            if (sameCrash) {
              group.Add(o);
              used[j] = true;
            }
          }
          long? stop = null;
          foreach (CrashEvent g in group)
            stop ??= g.StopCode;
          bool button = group.Exists(g => g.PowerButton);
          // The earliest event is closest to the moment of the crash.
          DateTime time = group[0].TimeUtc;
          incidents.Add(new CrashIncident {
            TimeUtc = time,
            Kind = stop.HasValue ? CrashEventKind.StopError : CrashEventKind.UnexpectedRestart,
            Events = group,
            Stop = stop.HasValue ? StopCodes.Describe(stop.Value) : null,
            PowerButton = button && !stop.HasValue,
            Context = Context(history, throttling, time, CrashThresholds.MaxGapRestart, nowUtc)
          });
          continue;
        }
        if (e.Kind == CrashEventKind.DiskError || e.Kind == CrashEventKind.FileSystemError ||
          (e.Kind == CrashEventKind.HardwareError && e.Corrected)) {
          // Storms of the same error are grouped by hour and device.
          List<CrashEvent> group = new List<CrashEvent> { e };
          used[i] = true;
          for (int j = i + 1; j < events.Count && (events[j].TimeUtc - e.TimeUtc).TotalMinutes <= 60; j++) {
            CrashEvent o = events[j];
            if (!used[j] && o.Kind == e.Kind && o.Corrected == e.Corrected && string.Equals(o.Device, e.Device, StringComparison.Ordinal)) {
              group.Add(o);
              used[j] = true;
            }
          }
          incidents.Add(new CrashIncident {
            TimeUtc = e.TimeUtc, Kind = e.Kind, Events = group, Count = group.Count, Device = e.Device,
            Context = Context(history, throttling, e.TimeUtc, CrashThresholds.MaxGapLive, nowUtc)
          });
          continue;
        }
        used[i] = true;
        incidents.Add(new CrashIncident {
          TimeUtc = e.TimeUtc, Kind = e.Kind, Events = new List<CrashEvent> { e }, Device = e.Device,
          Context = Context(history, throttling, e.TimeUtc, CrashThresholds.MaxGapLive, nowUtc)
        });
      }
      return incidents;
    }

    // ---- context ------------------------------------------------------------------------

    private static readonly DoctorSignal[] ContextSignals = {
      DoctorSignal.CpuLoad, DoctorSignal.GpuLoad, DoctorSignal.CpuPower, DoctorSignal.GpuPower, DoctorSignal.CpuTemperature,
      DoctorSignal.GpuTemperature, DoctorSignal.PsuOutputPower, DoctorSignal.PsuInputPower, DoctorSignal.CpuVoltage,
      DoctorSignal.Rail12V
    };

    /// <summary>What the history and the throttling log say about the minutes before <paramref name="timeUtc"/>.</summary>
    internal static IncidentContext Context(ISensorHistorySource? history, IReadOnlyList<ThrottleEvent>? throttling,
      DateTime timeUtc, double maxGapMinutes, DateTime nowUtc) {
      (string? app, string? held) = Throttle(throttling, timeUtc, maxGapMinutes);
      if (history == null)
        return new IncidentContext { Missing = Tr("No sensor history was available."), App = app, Throttling = held };
      DateTime oldest = timeUtc.AddMinutes(-maxGapMinutes - CrashThresholds.WindowMinutes);
      DateTime last = DateTime.MinValue;
      Dictionary<DoctorSignal, IReadOnlyList<SignalSample>> series = new Dictionary<DoctorSignal, IReadOnlyList<SignalSample>>();
      foreach (DoctorSignal s in ContextSignals) {
        if (history.Binding(s) == null)
          continue;
        IReadOnlyList<SignalSample> samples = history.Read(s, oldest, timeUtc.AddSeconds(1));
        if (samples.Count == 0)
          continue;
        series[s] = samples;
        if (samples[samples.Count - 1].TimeUtc > last)
          last = samples[samples.Count - 1].TimeUtc;
      }
      if (series.Count == 0) {
        bool covered = timeUtc >= nowUtc - history.Retention;
        return new IncidentContext {
          Missing = !covered ? TrF("No readings: this is older than {0} reaches.", history.Name)
            : maxGapMinutes >= CrashThresholds.MaxGapRestart
            ? Tr("No readings from just before: OHM Bench was not recording, or the readings were not saved before the PC went down.")
            : Tr("No readings from just before: OHM Bench was not recording then.")
            ,
          App = app, Throttling = held
        };
      }
      DateTime from = last.AddMinutes(-CrashThresholds.WindowMinutes);
      List<SignalWindow> readings = new List<SignalWindow>();
      foreach (KeyValuePair<DoctorSignal, IReadOnlyList<SignalSample>> pair in series) {
        double sum = 0, max = double.NegativeInfinity;
        int n = 0;
        foreach (SignalSample sample in pair.Value) {
          if (sample.TimeUtc < from)
            continue;
          sum += sample.Value;
          max = Math.Max(max, sample.Max);
          n++;
        }
        if (n == 0)
          continue;
        SignalBinding b = history.Binding(pair.Key)!;
        readings.Add(new SignalWindow { Signal = pair.Key, Mean = sum / n, Max = max, Source = b.Source, Approximate = b.Approximate });
      }
      readings.Sort((a, b) => a.Signal.CompareTo(b.Signal));
      SignalWindow? Get(DoctorSignal s) => readings.Find(r => r.Signal == s);
      SignalWindow? cpuLoad = Get(DoctorSignal.CpuLoad), gpuLoad = Get(DoctorSignal.GpuLoad);
      SignalWindow? cpuPower = Get(DoctorSignal.CpuPower), gpuPower = Get(DoctorSignal.GpuPower), psu = Get(DoctorSignal.PsuOutputPower);
      SignalWindow? cpuTemp = Get(DoctorSignal.CpuTemperature), gpuTemp = Get(DoctorSignal.GpuTemperature);
      double? power = null;
      string? basis = null;
      bool high = false;
      if (psu != null) {
        power = psu.Max;
        basis = Tr("power supply output");
        high = psu.Max >= CrashThresholds.HighSystemPower;
      } else if (cpuPower != null || gpuPower != null) {
        power = (cpuPower?.Max ?? 0) + (gpuPower?.Max ?? 0);
        basis = cpuPower != null && gpuPower != null ? Tr("processor and graphics card together") : cpuPower != null ? Tr("processor") : Tr("graphics card");
        high = power >= CrashThresholds.HighComponentPower;
      }
      bool heavyCpu = cpuLoad != null && cpuLoad.Mean >= CrashThresholds.HeavyLoad;
      bool heavyGpu = gpuLoad != null && gpuLoad.Mean >= CrashThresholds.HeavyLoad;
      bool hot = (cpuTemp != null && cpuTemp.Max >= CrashThresholds.CpuHotLimit(history.Binding(DoctorSignal.CpuTemperature))) ||
        (gpuTemp != null && gpuTemp.Max >= CrashThresholds.GpuHotLimit(history.Binding(DoctorSignal.GpuTemperature)));
      bool idle = (cpuLoad != null || gpuLoad != null) && (cpuLoad == null || cpuLoad.Mean < CrashThresholds.IdleLoad) &&
        (gpuLoad == null || gpuLoad.Mean < CrashThresholds.IdleLoad) && !high;
      return new IncidentContext {
        HasReadings = true, LastReadingUtc = last, Readings = readings, App = app, Throttling = held,
        HeavyCpu = heavyCpu, HeavyGpu = heavyGpu, HighPower = high, Hot = hot, Idle = idle, Power = power, PowerBasis = basis
      };
    }

    private static (string? App, string? Held) Throttle(IReadOnlyList<ThrottleEvent>? events, DateTime timeUtc, double maxGapMinutes) {
      if (events == null)
        return (null, null);
      ThrottleEvent? best = null;
      foreach (ThrottleEvent e in events) {
        DateTime end = e.StartUtc.AddSeconds(e.Seconds);
        if (e.StartUtc > timeUtc.AddSeconds(30) || end < timeUtc.AddMinutes(-maxGapMinutes - CrashThresholds.WindowMinutes))
          continue;
        if (best == null || e.StartUtc > best.StartUtc)
          best = e;
      }
      if (best == null)
        return (null, null);
      string held = best.Device == ThrottleDevice.Gpu ? TrF("the graphics card was {0}", ThrottleText.Verb(best.Reason))
        : TrF("the processor was {0}", ThrottleText.Verb(best.Reason));
      return (best.App, held);
    }

    // ---- findings -----------------------------------------------------------------------

    internal static (CrashPattern Pattern, int Matches, int WithReadings) FindPattern(IReadOnlyList<CrashIncident> incidents) {
      List<IncidentContext> contexts = new List<IncidentContext>();
      foreach (CrashIncident i in incidents)
        if (i.Context.HasReadings && !i.PowerButton)
          contexts.Add(i.Context);
      int k = contexts.Count;
      if (k < CrashThresholds.MinPatternMatches)
        return (CrashPattern.None, 0, k);
      (CrashPattern, Func<IncidentContext, bool>)[] rules = {
        (CrashPattern.GpuHeavyHighPower, c => c.HeavyGpu && c.HighPower),
        (CrashPattern.CpuHeavyHighPower, c => c.HeavyCpu && c.HighPower),
        (CrashPattern.HeavyHighPower, c => (c.HeavyCpu || c.HeavyGpu) && c.HighPower),
        (CrashPattern.Hot, c => c.Hot),
        (CrashPattern.Idle, c => c.Idle)
      };
      CrashPattern best = CrashPattern.None;
      int bestMatches = 0;
      foreach ((CrashPattern pattern, Func<IncidentContext, bool> rule) in rules) {
        int m = contexts.FindAll(c => rule(c)).Count;
        // Earlier rules are more specific: a later one must match more incidents to win.
        if (m >= CrashThresholds.MinPatternMatches && m >= CrashThresholds.MinPatternShare * k - 1e-9 && m > bestMatches) {
          best = pattern;
          bestMatches = m;
        }
      }
      return (best, bestMatches, k);
    }

    internal static HealthConfidence PatternConfidence(int matches, int withReadings) {
      if (matches < CrashThresholds.MinPatternMatches || withReadings == 0)
        return HealthConfidence.None;
      return matches >= CrashThresholds.MediumPatternMatches && matches >= CrashThresholds.MediumPatternShare * withReadings - 1e-9
        ? HealthConfidence.Medium : HealthConfidence.Low;
    }

    private static string ConfidenceWord(HealthConfidence c) => c == HealthConfidence.Medium ? Tr("medium confidence")
      : c == HealthConfidence.High ? Tr("high confidence") : Tr("low confidence");

    private static (string Condition, string Cause) PatternWords(CrashPattern pattern, IReadOnlyList<CrashIncident> incidents) {
      double minPower = double.MaxValue;
      foreach (CrashIncident i in incidents)
        if (i.Context.HasReadings && i.Context.HighPower && i.Context.Power.HasValue)
          minPower = Math.Min(minPower, i.Context.Power.Value);
      string? watts = minPower < double.MaxValue ? (Math.Floor(minPower / 50) * 50).ToString("0", C) : null;
      switch (pattern) {
        case CrashPattern.GpuHeavyHighPower:
          return (watts != null ? TrF("under heavy GPU load at {0}+ W", watts) : Tr("under heavy GPU load at high power"),
            Tr("a power supply or GPU stability issue is possible"));
        case CrashPattern.CpuHeavyHighPower:
          return (watts != null ? TrF("under heavy processor load at {0}+ W", watts) : Tr("under heavy processor load at high power"),
            Tr("a power supply, processor overclock or undervolt, or motherboard power delivery issue is possible"));
        case CrashPattern.HeavyHighPower:
          return (watts != null ? TrF("under heavy load at {0}+ W", watts) : Tr("under heavy load at high power"),
            Tr("a power supply or stability issue under load is possible"));
        case CrashPattern.Hot:
          return (Tr("with the processor or graphics card at its temperature limit"), Tr("overheating is possible"));
        case CrashPattern.Idle:
          return (Tr("at idle or light load"),
            Tr("load does not seem to be the trigger; drivers, memory settings or power-saving states are more likely than the power supply"));
        default:
          return ("", "");
      }
    }

    private static string Times(int n) => n == 1 ? Tr("once") : n == 2 ? Tr("twice") : TrN(n, "{0} times", "{0} times");

    private static string Period(int days) => days == 30 ? Tr("this month") : TrN(days, "in the last {0} days", "in the last {0} days");

    /// <summary>A plural format with the count as {0} and pre-formatted values after it.</summary>
    private static string Plural(int n, string format, params object[] values) {
      object[] args = new object[values.Length + 1];
      args[0] = n.ToString(C);
      Array.Copy(values, 0, args, 1, values.Length);
      return string.Format(C, format, args);
    }

    private static HealthItem RestartFinding(List<CrashIncident> restarts, CrashAnalysisInput input, string historyName) {
      HealthItem item = new HealthItem { Area = Area }.Named(() => Tr("Unexpected restarts"));
      string period = Period(input.Days);
      int n = restarts.Count;
      if (n == 0) {
        item.Verdict = HealthVerdict.Good;
        item.Headline = TrF("No unexpected restarts or blue screens {0}.", period);
        item.Evidence.Add(TrN(input.Days, "The Windows System log has no Kernel-Power 41 or stop error record in the last {0} days.",
          "The Windows System log has no Kernel-Power 41 or stop error record in the last {0} days."));
        item.Confidence = HealthConfidence.Medium;
        item.Limits = Tr("Only what Windows logged. A PC that freezes and is reset may log nothing at all.");
        return item;
      }
      int stops = restarts.FindAll(r => r.Kind == CrashEventKind.StopError).Count;
      int buttons = restarts.FindAll(r => r.PowerButton).Count;
      (CrashPattern pattern, int matches, int withReadings) = FindPattern(restarts);
      string count = TrN(n, "{0} unexpected restart", "{0} unexpected restarts") + " " + period;
      if (stops > 0)
        count += " (" + (stops == n ? (n == 1 ? Tr("a blue screen") : Tr("all blue screens"))
          : TrN(stops, "{0} blue screen", "{0} blue screens")) + ")";
      if (pattern != CrashPattern.None) {
        HealthConfidence confidence = PatternConfidence(matches, withReadings);
        (string condition, string cause) = PatternWords(pattern, restarts);
        string share = matches == n ? (n == 2 ? Tr("both") : Tr("each")) : TrF("{0} of them", matches.ToString(C));
        item.Headline = TrF("{0}, {1} {2}: {3} ({4}).", count, share, condition, cause, ConfidenceWord(confidence));
        item.Confidence = confidence;
        item.Evidence.Add(Plural(withReadings, TrNFormat(withReadings, "{1} of the {0} restart with readings from just before share this pattern",
          "{1} of the {0} restarts with readings from just before share this pattern"), matches.ToString(C)) +
          (withReadings < n ? "; " + TrN(n - withReadings, "{0} had no readings", "{0} had no readings") : "") + ".");
      } else {
        item.Headline = count + "." + (withReadings >= CrashThresholds.MinPatternMatches
          ? " " + Tr("They have no load, power or temperature pattern in common.")
          : withReadings == 1 ? " " + Tr("Only one had readings from just before, too few to see a pattern.") : "");
        item.Confidence = n >= CrashThresholds.ProblemRestarts ? HealthConfidence.High : n >= 2 ? HealthConfidence.Medium : HealthConfidence.Low;
      }
      item.Verdict = n >= CrashThresholds.ProblemRestarts ? HealthVerdict.Problem : HealthVerdict.Watch;
      if (item.Verdict == HealthVerdict.Problem)
        item.Confidence = HealthConfidence.High; // the count is certain; the cause is not, and the headline says so
      if (buttons > 0)
        item.Evidence.Add(buttons == 1
          ? Tr("Once the power button was pressed or held before the restart: the PC may have frozen, or was switched off on purpose.")
          : buttons == 2
          ? Tr("Twice the power button was pressed or held before the restart: the PC may have frozen, or was switched off on purpose.")
          : TrN(buttons, "{0} times the power button was pressed or held before the restart: the PC may have frozen, or was switched off on purpose.",
            "{0} times the power button was pressed or held before the restart: the PC may have frozen, or was switched off on purpose."));
      int listed = 0;
      foreach (CrashIncident r in restarts) {
        if (listed++ >= 6)
          break;
        string line = r.TimeUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", C) + ", " + r.Title + ": " + r.Context.Summary;
        if (r.Context.App != null)
          line += "; " + TrF("{0} in front", r.Context.App);
        if (r.Context.Throttling != null)
          line += "; " + r.Context.Throttling;
        item.Evidence.Add(line + ".");
      }
      item.Limits = TrF("A shared pattern is a correlation, not proof of a cause. Readings come from {0}" +
        ", saved every ten minutes, so the last minutes before a sudden restart can be missing and older restarts have none. " +
        "A restart can also be a power cut or a held power button.", historyName);
      return item;
    }

    private static void AddStopCodes(List<HealthItem> findings, List<CrashIncident> restarts, int days) {
      Dictionary<long, List<CrashIncident>> byCode = new Dictionary<long, List<CrashIncident>>();
      foreach (CrashIncident r in restarts) {
        if (r.Stop == null)
          continue;
        if (!byCode.TryGetValue(r.Stop.Code, out List<CrashIncident>? list))
          byCode[r.Stop.Code] = list = new List<CrashIncident>();
        list.Add(r);
      }
      if (byCode.Count == 0)
        return;
      List<KeyValuePair<long, List<CrashIncident>>> codes = new List<KeyValuePair<long, List<CrashIncident>>>(byCode);
      codes.Sort((a, b) => b.Value.Count.CompareTo(a.Value.Count));
      StopCodeInfo top = codes[0].Value[0].Stop!;
      int topCount = codes[0].Value.Count;
      HealthItem item = new HealthItem {
        Area = Area,
        Verdict = HealthVerdict.Watch,
        Headline = TrF("Blue screen {0} {1} {2}: {3}", top.Title, Times(topCount), Period(days), LowerFirst(top.Hint)),
        Confidence = topCount >= 2 ? HealthConfidence.Medium : HealthConfidence.Low
      }.Named(() => Tr("Stop errors"));
      foreach (KeyValuePair<long, List<CrashIncident>> pair in codes) {
        StopCodeInfo info = pair.Value[0].Stop!;
        item.Evidence.Add(TrF("{0} ({1}): {2}, latest {3}.", info.Title, StopCodes.CategoryText(info.Category), Times(pair.Value.Count),
          pair.Value[0].TimeUtc.ToString("yyyy-MM-dd", C)));
      }
      item.Limits = Tr("The stop code says where Windows stopped, not always why. The memory dump in C:\\Windows\\Minidump " +
        "names the driver involved; tools like WinDbg read it.");
      findings.Add(item);
    }

    private static string LowerFirst(string s) => s.Length > 0 ? char.ToLowerInvariant(s[0]) + s.Substring(1) : s;

    private static void AddDisplayResets(List<HealthItem> findings, List<CrashIncident> resets, int days) {
      if (resets.Count == 0)
        return;
      int n = resets.Count;
      (CrashPattern pattern, int matches, int withReadings) = FindPattern(resets);
      HealthItem item = new HealthItem { Area = Area }.Named(() => Tr("Display driver resets"));
      string driver = resets[0].Device ?? Tr("the graphics driver");
      item.Headline = TrF("The display driver ({0}) stopped responding and was reset {1} {2}.", driver, Times(n), Period(days));
      if (n >= CrashThresholds.WatchDisplayResets) {
        item.Verdict = HealthVerdict.Watch;
        item.Confidence = HealthConfidence.Medium;
      } else {
        item.Verdict = HealthVerdict.Good;
        item.Confidence = HealthConfidence.Low;
        item.Headline += " " + Tr("An occasional reset is common and not a sign of a fault.");
      }
      if (pattern == CrashPattern.Hot || pattern == CrashPattern.GpuHeavyHighPower || pattern == CrashPattern.HeavyHighPower) {
        (string condition, string cause) = PatternWords(pattern, resets);
        item.Evidence.Add(Plural(withReadings, TrNFormat(withReadings, "{1} of the {0} resets with readings happened {2}: {3} ({4}).",
          "{1} of the {0} resets with readings happened {2}: {3} ({4})."), matches.ToString(C), condition, cause,
          ConfidenceWord(PatternConfidence(matches, withReadings))));
      }
      for (int i = 0; i < resets.Count && i < 5; i++)
        item.Evidence.Add(resets[i].TimeUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", C) + ": " + resets[i].Context.Summary +
          (resets[i].Context.App != null ? "; " + TrF("{0} in front", resets[i].Context.App) : "") + ".");
      item.Limits = Tr("Display 4101 records only. A reset is often the driver, sometimes an unstable, overheating or underpowered graphics card.");
      findings.Add(item);
    }

    private static void AddHardwareErrors(List<HealthItem> findings, List<CrashEvent> errors, int days) {
      if (errors.Count == 0)
        return;
      int corrected = errors.FindAll(e => e.Corrected).Count;
      int fatal = errors.Count - corrected;
      HealthItem item = new HealthItem { Area = Area }.Named(() => Tr("Hardware errors (WHEA)"));
      if (fatal > 0) {
        item.Verdict = HealthVerdict.Problem;
        item.Confidence = fatal >= 2 ? HealthConfidence.High : HealthConfidence.Medium;
        item.Headline = Plural(fatal, TrNFormat(fatal, "Windows logged {0} hardware error the hardware could not correct {1}.",
          "Windows logged {0} hardware errors the hardware could not correct {1}."), Period(days));
      } else if (corrected >= CrashThresholds.WatchCorrectedErrors) {
        item.Verdict = HealthVerdict.Watch;
        item.Confidence = HealthConfidence.Medium;
        item.Headline = Plural(corrected, TrNFormat(corrected,
          "The hardware corrected {0} errors itself {1}; often a sign of an unstable overclock or undervolt, or a device link problem.",
          "The hardware corrected {0} errors itself {1}; often a sign of an unstable overclock or undervolt, or a device link problem."),
          Period(days));
      } else {
        item.Verdict = HealthVerdict.Good;
        item.Confidence = HealthConfidence.Low;
        item.Headline = corrected == 1 ? TrF("The hardware corrected an error itself {0}; a few are harmless.", Period(days))
          : Plural(corrected, TrNFormat(corrected, "The hardware corrected {0} errors itself {1}; a few are harmless.",
            "The hardware corrected {0} errors itself {1}; a few are harmless."), Period(days));
      }
      Dictionary<string, int> components = new Dictionary<string, int>();
      foreach (CrashEvent e in errors) {
        string key = (e.Device ?? Tr("Unknown component")) + (e.Corrected ? Tr(" (corrected)") : "");
        components[key] = components.TryGetValue(key, out int c) ? c + 1 : 1;
      }
      foreach (KeyValuePair<string, int> pair in components)
        item.Evidence.Add(pair.Key + ": " + pair.Value.ToString(C) + ".");
      item.Limits = Tr("Only what the hardware reported to Windows (WHEA-Logger).");
      findings.Add(item);
    }

    private static void AddDisk(List<HealthItem> findings, List<CrashEvent> events, int days) {
      Dictionary<string, (int Serious, int Retried, int FileSystem, DateTime Latest)> devices =
        new Dictionary<string, (int, int, int, DateTime)>();
      foreach (CrashEvent e in events) {
        if (e.Kind != CrashEventKind.DiskError && e.Kind != CrashEventKind.FileSystemError)
          continue;
        string key = e.Device ?? (e.Kind == CrashEventKind.FileSystemError ? "a volume" : "a disk");
        (int serious, int retried, int fs, DateTime latest) = devices.TryGetValue(key, out var v) ? v : (0, 0, 0, DateTime.MinValue);
        if (e.Kind == CrashEventKind.FileSystemError) fs++;
        else if (e.EventId == 153 || e.EventId == 129) retried++;
        else serious++;
        devices[key] = (serious, retried, fs, e.TimeUtc > latest ? e.TimeUtc : latest);
      }
      foreach (KeyValuePair<string, (int Serious, int Retried, int FileSystem, DateTime Latest)> pair in devices) {
        (int serious, int retried, int fs, DateTime latest) = pair.Value;
        string where = DiskWhere(pair.Key);
        HealthItem item = new HealthItem { Area = Area, Verdict = HealthVerdict.Watch }.Named(() => TrF("Disk errors ({0})", DiskWhere(pair.Key)));
        if (serious > 0) {
          item.Headline = Plural(serious, TrNFormat(serious,
            "Windows logged {0} disk error on {1} {2} (bad blocks, controller or paging errors): back up what matters on it.",
            "Windows logged {0} disk errors on {1} {2} (bad blocks, controller or paging errors): back up what matters on it."),
            where, Period(days));
          item.Confidence = serious >= 3 ? HealthConfidence.Medium : HealthConfidence.Low;
        } else if (fs > 0) {
          item.Headline = TrF("NTFS found file system damage on {0} {1} {2}.", where, Times(fs), Period(days));
          item.Confidence = HealthConfidence.Low;
        } else {
          item.Headline = TrF("Windows had to retry reads or writes on {0} {1} {2}.", where, Times(retried), Period(days));
          item.Confidence = HealthConfidence.Low;
        }
        if (serious > 0) item.Evidence.Add(TrF("Bad block, controller or paging errors (disk 7, 11, 51): {0}.", serious.ToString(C)));
        if (retried > 0) item.Evidence.Add(TrF("Retried operations (disk 153, storahci 129): {0}.", retried.ToString(C)));
        if (fs > 0) item.Evidence.Add(TrF("File system errors (NTFS 55, 98): {0}.", fs.ToString(C)));
        item.Evidence.Add(TrF("Latest: {0}.", latest.ToString("yyyy-MM-dd HH:mm 'UTC'", C)));
        item.Limits = Tr("Windows names the disk by number (Harddisk1 is the second disk in Disk Management). A loose cable, " +
          "a USB drive unplugged or a sleeping external disk also log these; the drive's SMART data on the Health page says more.");
        findings.Add(item);
      }
    }

    /// <summary>The disk a group is about; the placeholders for an unnamed one are kept in English as keys.</summary>
    private static string DiskWhere(string key) => key == "a volume" ? Tr("a volume") : key == "a disk" ? Tr("a disk") : key;

    private static void AddAppCrashes(List<HealthItem> findings, List<CrashIncident> crashes, int days) {
      if (crashes.Count == 0)
        return;
      findings.Add(new HealthItem {
        Area = "OHM Bench",
        Verdict = HealthVerdict.Watch,
        Confidence = HealthConfidence.Medium,
        Headline = TrF("OHM Bench itself crashed {0} {1}. This is a problem in the app, not your PC; Report a problem sends us the details if you want.",
          Times(crashes.Count), Period(days)),
        Evidence = new List<string> { TrF("Latest: {0}.", crashes[0].TimeUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", C)) },
        Limits = Tr("From the Application log and OHM Bench's own crash reports.")
      }.Named(() => Tr("OHM Bench crashes")));
    }
  }
}
