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
using System.Text.RegularExpressions;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// One finished stability run, as the Test history shows it. The page's own
  /// model: the owner fills it from the engine's run records (a thin adapter),
  /// so the page does not depend on the record type's shape.
  /// </summary>
  public sealed class TestRunEntry {
    public DateTime StartedUtc { get; set; }
    public StressKind Kind { get; set; }
    public StressIntensity Intensity { get; set; }
    /// <summary>The chosen length.</summary>
    public TimeSpan Duration { get; set; }
    /// <summary>How long it ran.</summary>
    public TimeSpan Elapsed { get; set; }
    public StressOutcome Outcome { get; set; }
    public int Errors { get; set; }
    public int WheaErrors { get; set; }
    /// <summary>The failing core (0-based), when known.</summary>
    public int? FailedCore { get; set; }
    /// <summary>Where it failed in words when not a core, for example "Memory at 14.2 GB".</summary>
    public string? FailedPart { get; set; }
    /// <summary>The BIOS version at the time, for example "F17".</summary>
    public string? Bios { get; set; }
    /// <summary>The memory speed at the time, for example "DDR4-3600".</summary>
    public string? MemorySpeed { get; set; }
    public string? CertificateId { get; set; }

    /// <summary>An entry from the engine's run record (stress-history.json).</summary>
    public static TestRunEntry From(StressRunRecord r) {
      string? where = r.FailedCores.Count > 0 ? string.Join(", ", r.FailedCores)
        : !string.IsNullOrWhiteSpace(r.FirstMemoryError) ? r.FirstMemoryError : null;
      return new TestRunEntry {
        StartedUtc = r.StartedUtc,
        Kind = r.Kind,
        Intensity = r.Intensity,
        Duration = r.PlannedDuration,
        Elapsed = r.ActualDuration,
        Outcome = r.Outcome,
        Errors = r.Errors,
        WheaErrors = r.WheaErrors,
        FailedPart = where,
        Bios = r.BiosVersion,
        MemorySpeed = r.MemorySpeed,
        CertificateId = r.CertificateId
      };
    }
  }

  /// <summary>The state colour of a chip or a figure on the Test page, without WinForms.</summary>
  internal enum TestTone {
    Neutral,
    Running,
    Good,
    Warm,
    Hot
  }

  /// <summary>Peaks and averages of one series, NaN where nothing was measured.</summary>
  internal readonly struct SeriesStats {

    public SeriesStats(double min, double max, double average, double last, int count) {
      Min = min;
      Max = max;
      Average = average;
      Last = last;
      Count = count;
    }

    public double Min { get; }
    public double Max { get; }
    public double Average { get; }
    public double Last { get; }
    /// <summary>Values that were measured (not NaN).</summary>
    public int Count { get; }
  }

  /// <summary>A score against the first and the previous run, in percent; null when there is nothing to compare.</summary>
  internal readonly struct ScoreChange {

    public ScoreChange(double? sinceFirst, double? sincePrevious, DateTime firstUtc) {
      SinceFirst = sinceFirst;
      SincePrevious = sincePrevious;
      FirstUtc = firstUtc;
    }

    /// <summary>Better is positive, whatever the direction of the figure (latency falls when it improves).</summary>
    public double? SinceFirst { get; }
    public double? SincePrevious { get; }
    public DateTime FirstUtc { get; }
  }

  /// <summary>
  /// Words and numbers for the Test page: run times, test names, results in
  /// plain words, benchmark scores and storage speeds.
  ///
  /// The rules: clocks read "04:05" and "1:02:03"; lengths "5 min" and
  /// "1 h 30 min" in captions, "30 minutes" in sentences; scores and
  /// speeds are grouped by the user's culture ("7,012 MB/s"); a change is
  /// "−8 %" with a true minus sign; units are joined by a no-break space.
  ///
  /// Pure functions without WinForms, so the tests can link this file.
  /// </summary>
  internal static class TestText {

    public const string Minus = "−";
    public const string Space = "\u00A0";
    public const string Dash = "–";

    /// <summary>The lengths offered as chips; 30 and 60 minutes earn a certificate.</summary>
    public static readonly TimeSpan[] Durations = {
      TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(60)
    };

    public static readonly TimeSpan MinimumDuration = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan MaximumDuration = TimeSpan.FromHours(24);

    /// <summary>Test file sizes for the storage benchmark.</summary>
    public static readonly long[] DriveTestSizes = { 256L << 20, 1L << 30, 4L << 30 };

    /// <summary>The order the tests are offered in.</summary>
    public static readonly StressKind[] Kinds = {
      StressKind.Cpu, StressKind.CpuCoreCycle, StressKind.Memory, StressKind.Gpu, StressKind.Power
    };

    private static CultureInfo C(CultureInfo? culture) {
      return culture ?? CultureInfo.CurrentCulture;
    }

    // ---- time ---------------------------------------------------------------------------

    /// <summary>A running clock: "04:05", "59:59", "1:02:03".</summary>
    public static string Clock(TimeSpan span) {
      if (span < TimeSpan.Zero)
        span = TimeSpan.Zero;
      long seconds = (long)Math.Floor(span.TotalSeconds);
      long h = seconds / 3600, m = seconds / 60 % 60, s = seconds % 60;
      return h > 0
        ? h.ToString(CultureInfo.InvariantCulture) + ":" + m.ToString("00", CultureInfo.InvariantCulture) + ":" +
          s.ToString("00", CultureInfo.InvariantCulture)
        : m.ToString("00", CultureInfo.InvariantCulture) + ":" + s.ToString("00", CultureInfo.InvariantCulture);
    }

    /// <summary>A length for captions: "45 s", "5 min", "1 h", "1 h 30 min".</summary>
    public static string Length(TimeSpan span) {
      if (span < TimeSpan.Zero)
        span = TimeSpan.Zero;
      if (span.TotalSeconds < 59.5)
        return Math.Round(span.TotalSeconds).ToString("0", CultureInfo.InvariantCulture) + Space + "s";
      long minutes = (long)Math.Round(span.TotalMinutes);
      long h = minutes / 60, m = minutes % 60;
      // Up to two hours in minutes: "60 min", "90 min", as the chips and the seal say.
      if (minutes < 120)
        return minutes.ToString(CultureInfo.InvariantCulture) + Space + "min";
      return h.ToString(CultureInfo.InvariantCulture) + Space + "h" +
        (m > 0 ? " " + m.ToString(CultureInfo.InvariantCulture) + Space + "min" : "");
    }

    /// <summary>A length for sentences: "45 seconds", "1 minute", "30 minutes", "1 hour 30 minutes".</summary>
    public static string LengthWords(TimeSpan span) {
      if (span < TimeSpan.Zero)
        span = TimeSpan.Zero;
      if (span.TotalSeconds < 59.5) {
        long s = (long)Math.Round(span.TotalSeconds);
        return Count(s, "second", "seconds");
      }
      long minutes = (long)Math.Round(span.TotalMinutes);
      long h = minutes / 60, m = minutes % 60;
      if (minutes < 120)
        return Count(minutes, "minute", "minutes");
      return Count(h, "hour", "hours") + (m > 0 ? " " + Count(m, "minute", "minutes") : "");
    }

    /// <summary>"1 core", "20 cores".</summary>
    public static string Count(long n, string one, string many) {
      return n.ToString("N0", CultureInfo.CurrentCulture) + Space + (n == 1 ? one : many);
    }

    /// <summary>
    /// Reads a custom length: a bare number is minutes ("45"); units may follow
    /// ("90 min", "1.5 h", "1 h 30 min", "1h30", "20m 30s"); "1:30" is hours and
    /// minutes. Between one minute and a day.
    /// </summary>
    public static bool TryParseDuration(string? text, out TimeSpan value) {
      value = TimeSpan.Zero;
      if (string.IsNullOrWhiteSpace(text))
        return false;
      string t = text!.Trim().ToLowerInvariant().Replace(',', '.').Replace('\u00A0', ' ');
      Match clock = Regex.Match(t, @"^(\d{1,2}):(\d{1,2})$");
      if (clock.Success) {
        int hours = int.Parse(clock.Groups[1].Value, CultureInfo.InvariantCulture);
        int minutes = int.Parse(clock.Groups[2].Value, CultureInfo.InvariantCulture);
        if (minutes >= 60)
          return false;
        value = new TimeSpan(hours, minutes, 0);
        return value >= MinimumDuration && value <= MaximumDuration;
      }
      MatchCollection parts = Regex.Matches(t, @"(\d+(?:\.\d+)?)\s*([a-z]*)");
      if (parts.Count == 0)
        return false;
      // Everything must be a number with an optional unit, nothing else.
      if (Regex.Replace(t, @"(\d+(?:\.\d+)?)\s*([a-z]*)", "").Trim().Length > 0)
        return false;
      double seconds = 0;
      bool bareSeen = false;
      for (int i = 0; i < parts.Count; i++) {
        double number = double.Parse(parts[i].Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture);
        string unit = parts[i].Groups[2].Value;
        double scale;
        switch (unit) {
          case "":
            // "1h30" means 30 minutes after the hours; a lone number is minutes too.
            if (bareSeen)
              return false;
            bareSeen = true;
            scale = 60;
            break;
          case "h": case "hr": case "hrs": case "hour": case "hours": scale = 3600; break;
          case "m": case "min": case "mins": case "minute": case "minutes": scale = 60; break;
          case "s": case "sec": case "secs": case "second": case "seconds": scale = 1; break;
          default: return false;
        }
        seconds += number * scale;
      }
      if (double.IsNaN(seconds) || seconds > MaximumDuration.TotalSeconds + 0.5)
        return false;
      value = TimeSpan.FromSeconds(Math.Round(seconds));
      return value >= MinimumDuration && value <= MaximumDuration;
    }

    /// <summary>A 30- or 60-minute stability run that passes is kept as a certificate.</summary>
    public static bool EarnsCertificate(TimeSpan duration) {
      return Math.Abs(duration.TotalMinutes - 30) < 0.01 || Math.Abs(duration.TotalMinutes - 60) < 0.01;
    }

    /// <summary>"3 Mar" this year, "3 Mar 2025" before.</summary>
    public static string ShortDate(DateTime local, DateTime? today = null) {
      DateTime now = today ?? DateTime.Now;
      return local.ToString(local.Year == now.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);
    }

    /// <summary>"29 Nov 2026, 21:40".</summary>
    public static string DateTimeText(DateTime local) {
      return local.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
    }

    private static DateTime ToLocal(DateTime utc) {
      return utc.Kind == DateTimeKind.Local ? utc : DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
    }

    // ---- tests ----------------------------------------------------------------------------

    public static string KindTitle(StressKind kind) {
      switch (kind) {
        case StressKind.CpuCoreCycle: return "Core by core";
        case StressKind.Memory: return "Memory";
        case StressKind.Gpu: return "Graphics card";
        case StressKind.Power: return "Power";
        default: return "Processor";
      }
    }

    /// <summary>The caption code in the hairline box, as hardware is labelled everywhere.</summary>
    public static string KindBadge(StressKind kind) {
      switch (kind) {
        case StressKind.CpuCoreCycle: return "CORE";
        case StressKind.Memory: return "RAM";
        case StressKind.Gpu: return "GPU";
        case StressKind.Power: return "PSU";
        default: return "CPU";
      }
    }

    public static string KindBlurb(StressKind kind) {
      switch (kind) {
        case StressKind.CpuCoreCycle: return "Finds a single unstable core, for undervolting and Curve Optimizer.";
        case StressKind.Memory: return "Most of the free memory, filled and checked with verified patterns.";
        case StressKind.Gpu: return "Verified compute and video memory on the graphics card.";
        case StressKind.Power: return "Processor and graphics card together: the most heat and power.";
        default: return "Every core runs verified math, with the widest instructions it has.";
      }
    }

    /// <summary>What the test loads, for sentences: "the processor", "every core, one at a time".</summary>
    public static string KindNoun(StressKind kind) {
      switch (kind) {
        case StressKind.CpuCoreCycle: return "every core, one at a time";
        case StressKind.Memory: return "the memory";
        case StressKind.Gpu: return "the graphics card";
        case StressKind.Power: return "the processor and the graphics card together";
        default: return "the processor";
      }
    }

    /// <summary>Whether a test uses the CPU intensity choice.</summary>
    public static bool UsesIntensity(StressKind kind) {
      return kind == StressKind.Cpu || kind == StressKind.CpuCoreCycle || kind == StressKind.Power;
    }

    public static bool UsesGpu(StressKind kind) {
      return kind == StressKind.Gpu || kind == StressKind.Power;
    }

    public static bool UsesCpu(StressKind kind) {
      return kind != StressKind.Gpu;
    }

    public static string IntensityTitle(StressIntensity intensity) {
      switch (intensity) {
        case StressIntensity.Small: return "Small";
        case StressIntensity.Extreme: return "Extreme";
        default: return "Medium";
      }
    }

    public static string IntensityBlurb(StressIntensity intensity) {
      switch (intensity) {
        case StressIntensity.Small:
          return "Small data that fits the caches: the highest clocks, best at catching clock and voltage errors.";
        case StressIntensity.Extreme:
          return "The widest vector instructions on every core: the most heat and power your processor can make.";
        default:
          return "Medium data: the processor and its memory controller together. A good everyday check.";
      }
    }

    /// <summary>Long, extreme and combined runs are confirmed first.</summary>
    public static bool NeedsConfirmation(StressOptions options) {
      return options.Duration >= TimeSpan.FromMinutes(30) || options.Kind == StressKind.Power ||
        (options.Intensity == StressIntensity.Extreme && UsesIntensity(options.Kind));
    }

    /// <summary>"Processor · Medium · 10 min", for the line beside Start and the result.</summary>
    public static string Summary(StressOptions options) {
      string text = KindTitle(options.Kind);
      if (UsesIntensity(options.Kind))
        text += "  ·  " + IntensityTitle(options.Intensity);
      if (options.Kind == StressKind.Memory)
        text += "  ·  " + Percent(options.MemoryShare) + " of free memory";
      return text + "  ·  " + Length(options.Duration);
    }

    /// <summary>"75 %".</summary>
    public static string Percent(double share) {
      return Math.Round(share * 100).ToString("0", CultureInfo.CurrentCulture) + Space + "%";
    }

    // ---- temperatures ---------------------------------------------------------------------

    public static double ToDisplayTemperature(double celsius, bool fahrenheit) {
      return fahrenheit ? celsius * 9 / 5 + 32 : celsius;
    }

    public static double FromDisplayTemperature(double shown, bool fahrenheit) {
      return fahrenheit ? (shown - 32) * 5 / 9 : shown;
    }

    /// <summary>"95 °C" or "203 °F".</summary>
    public static string Temperature(double celsius, bool fahrenheit) {
      return Math.Round(ToDisplayTemperature(celsius, fahrenheit)).ToString("0", CultureInfo.CurrentCulture) +
        Space + (fahrenheit ? "°F" : "°C");
    }

    /// <summary>A safety limit typed in the field, in the shown unit: 40–110 °C (104–230 °F).</summary>
    public static bool TryParseLimit(string? text, bool fahrenheit, out double celsius) {
      celsius = double.NaN;
      if (string.IsNullOrWhiteSpace(text))
        return false;
      string t = text!.Trim().Replace("°", "").Replace("C", "").Replace("c", "").Replace("F", "").Replace("f", "")
        .Replace(',', '.').Trim();
      if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double shown))
        return false;
      celsius = FromDisplayTemperature(shown, fahrenheit);
      return celsius >= 40 && celsius <= 110;
    }

    // ---- state and results ----------------------------------------------------------------

    /// <summary>The header chip: READY, RUNNING 12:34, PASSED, FAILED...</summary>
    public static (string Text, TestTone Tone) Chip(StressStatus? status, bool running) {
      if (status == null)
        return ("Ready", TestTone.Neutral);
      if (running || status.Outcome == StressOutcome.Running)
        return ("Running  " + Clock(status.Elapsed), TestTone.Running);
      switch (status.Outcome) {
        case StressOutcome.Passed: return ("Passed", TestTone.Good);
        case StressOutcome.Failed: return ("Failed", TestTone.Hot);
        case StressOutcome.StoppedForSafety: return ("Stopped for safety", TestTone.Warm);
        case StressOutcome.CouldNotRun: return ("Could not run", TestTone.Warm);
        default: return ("Stopped", TestTone.Neutral);
      }
    }

    public static string OutcomeTitle(StressOutcome outcome) {
      switch (outcome) {
        case StressOutcome.Running: return "Running";
        case StressOutcome.Passed: return "Passed";
        case StressOutcome.Failed: return "Failed";
        case StressOutcome.StoppedForSafety: return "Stopped for safety";
        case StressOutcome.CouldNotRun: return "Could not run";
        default: return "Stopped";
      }
    }

    public static TestTone OutcomeTone(StressOutcome outcome) {
      switch (outcome) {
        case StressOutcome.Passed: return TestTone.Good;
        case StressOutcome.Failed: return TestTone.Hot;
        case StressOutcome.StoppedForSafety:
        case StressOutcome.CouldNotRun: return TestTone.Warm;
        case StressOutcome.Running: return TestTone.Running;
        default: return TestTone.Neutral;
      }
    }

    /// <summary>
    /// A core numbered like the processor's sensors: P- and E-cores each from
    /// 1 ("P-core 7", "E-core 5"), other processors "Core 3".
    /// <paramref name="coreKinds"/> holds "P", "E" or "" per 0-based core.
    /// </summary>
    public static string CoreLabel(int core, IReadOnlyList<string>? coreKinds) {
      string kind = coreKinds != null && core >= 0 && core < coreKinds.Count ? coreKinds[core] : "";
      string number = CoreNumber(core, coreKinds).ToString(CultureInfo.CurrentCulture);
      return kind == "P" ? "P-core " + number : kind == "E" ? "E-core " + number : "Core " + number;
    }

    /// <summary>The 1-based number of a core among the cores of its kind.</summary>
    public static int CoreNumber(int core, IReadOnlyList<string>? coreKinds) {
      if (coreKinds == null || core < 0 || core >= coreKinds.Count || coreKinds[core].Length == 0)
        return core + 1;
      int n = 0;
      for (int i = 0; i <= core; i++)
        if (coreKinds[i] == coreKinds[core])
          n++;
      return n;
    }

    /// <summary>"after 14 min", "after 45 s".</summary>
    public static string After(TimeSpan at) {
      return "after " + Length(at);
    }

    private static StressEvent? First(IReadOnlyList<StressEvent> events, string kind) {
      foreach (StressEvent e in events)
        if (e.Kind == kind)
          return e;
      return null;
    }

    /// <summary>
    /// The result in one sentence: what happened, where and when. For example
    /// "Core 7 (P-core) returned a wrong result after 14 min."
    /// </summary>
    public static string ResultHeadline(StressStatus status, IReadOnlyList<string>? coreKinds = null) {
      StressKind kind = status.Options.Kind;
      TimeSpan length = status.Elapsed > TimeSpan.Zero ? status.Elapsed : status.Options.Duration;
      switch (status.Outcome) {
        case StressOutcome.Passed:
          switch (kind) {
            case StressKind.CpuCoreCycle:
              return "Every core ran verified math on its own for " + LengthWords(length) + " without a single error.";
            case StressKind.Memory:
              return "The memory held every test pattern for " + LengthWords(length) + " without a single error.";
            case StressKind.Gpu:
              return "The graphics card ran " + LengthWords(length) + " of verified compute without a single error.";
            case StressKind.Power:
              return "The processor and graphics card ran " + LengthWords(length) +
                " together at full power without a single error.";
            default:
              return "The processor ran " + LengthWords(length) + " of verified math without a single error.";
          }
        case StressOutcome.Failed: {
          StressEvent? error = First(status.Events, "error");
          StressEvent? whea = First(status.Events, "whea");
          if (error == null && (whea != null || status.WheaErrors > 0) && status.Errors == 0) {
            int count = Math.Max(1, status.WheaErrors);
            TimeSpan at = whea?.At ?? length;
            return "Windows reported " + (count == 1 ? "a hardware error" : Count(count, "hardware error", "hardware errors")) +
              " (WHEA) " + After(at) + ".";
          }
          TimeSpan when = error?.At ?? length;
          string where;
          if (error?.Core is int core && kind != StressKind.Memory && kind != StressKind.Gpu)
            where = CoreLabel(core, coreKinds);
          else
            where = kind == StressKind.Memory ? "The memory" : kind == StressKind.Gpu ? "The graphics card"
              : kind == StressKind.Power ? "The system, under full load," : "The processor";
          string verb = kind == StressKind.Memory ? " returned a wrong value " : " returned a wrong result ";
          if (status.Errors > 1)
            return Count(status.Errors, "wrong result", "wrong results") + "; the first from " +
              (where.StartsWith("The ", StringComparison.Ordinal) ? "t" + where.Substring(1) : where).TrimEnd(',') +
              " " + After(when) + ".";
          return where + verb + After(when) + ".";
        }
        case StressOutcome.StoppedForSafety: {
          string? message = status.Message ?? First(status.Events, "safety")?.Message;
          string text = !string.IsNullOrWhiteSpace(message) ? message!.TrimEnd('.') : "A safety limit stopped the test";
          return text + " " + After(length) + ".";
        }
        case StressOutcome.Cancelled:
          return status.Errors == 0
            ? "You stopped the test " + After(length) + ", with no errors until then."
            : "You stopped the test " + After(length) + ", with " +
              Count(status.Errors, "wrong result", "wrong results") + " until then.";
        case StressOutcome.CouldNotRun:
          return !string.IsNullOrWhiteSpace(status.Message) ? status.Message!.TrimEnd('.') + "."
            : "The test could not start.";
        default:
          return "Testing " + KindNoun(kind) + ".";
      }
    }

    /// <summary>What to do about the result, in a sentence or two; null when there is nothing to add.</summary>
    public static string? ResultAdvice(StressStatus status) {
      StressKind kind = status.Options.Kind;
      switch (status.Outcome) {
        case StressOutcome.Passed:
          return EarnsCertificate(status.Options.Duration)
            ? "Stable at these settings. The certificate below records the system, the run and its peaks."
            : "Stable at these settings. A 30- or 60-minute run earns a certificate.";
        case StressOutcome.Failed: {
          bool wheaOnly = status.Errors == 0 && status.WheaErrors > 0 && First(status.Events, "error") == null;
          if (wheaOnly)
            return "Windows logs these when the processor, memory or a PCIe device corrects or meets an error. " +
              "They often appear when a setting is right on the edge: an overclock, undervolt or memory profile.";
          StressEvent? error = First(status.Events, "error");
          switch (kind) {
            case StressKind.CpuCoreCycle:
            case StressKind.Cpu:
              return error?.Core != null
                ? "Only this core gave a wrong result. If it runs with an undervolt or a Curve Optimizer offset, " +
                  "give it a little more voltage (a smaller negative offset) and test again. At default settings, " +
                  "run the test once more; a core that fails twice there may be faulty."
                : "The processor is not stable at these settings: an overclock, undervolt or memory profile " +
                  "(XMP or EXPO) is too aggressive, or it runs too hot.";
            case StressKind.Memory:
              return "The memory is not stable: an XMP or EXPO profile or manual timings are too aggressive, or a " +
                "module is faulty. Try the default memory settings, then one module at a time.";
            case StressKind.Gpu:
              return "The graphics card is not stable: its overclock or undervolt is too aggressive, or its video " +
                "memory runs too fast or too hot.";
            default:
              return "Under full load the system is not stable. Check the power supply, any overclock or undervolt, " +
                "and the cooling.";
          }
        }
        case StressOutcome.StoppedForSafety:
          return "No error was found before it stopped. The cooling could not keep up: check that every fan spins, " +
            "the cooler sits firmly and the case gets fresh air. The limits are in the test options.";
        case StressOutcome.CouldNotRun:
          return kind == StressKind.Gpu || kind == StressKind.Power
            ? "The graphics card test needs Direct3D 11 compute, which some drivers and remote sessions do not offer."
            : null;
        default:
          return null;
      }
    }

    /// <summary>The colour of an event's lamp: errors red, safety and throttling amber, the rest quiet.</summary>
    public static TestTone EventTone(string kind) {
      switch (kind) {
        case "error":
        case "whea": return TestTone.Hot;
        case "safety":
        case "warning":
        case "throttle": return TestTone.Warm;
        default: return TestTone.Neutral;
      }
    }

    public static string EventCaption(string kind) {
      switch (kind) {
        case "error": return "Error";
        case "whea": return "WHEA";
        case "whea-device": return "Device";
        case "warning": return "Warning";
        case "safety": return "Safety";
        case "throttle": return "Throttle";
        default: return "Note";
      }
    }

    /// <summary>
    /// What each core is doing in a core-by-core run: 0 waiting, 1 done,
    /// 2 under test now, 3 failed. A core counts as done once it has been
    /// under test and another core took over.
    /// </summary>
    public static int[] CoreStates(int cores, int? current, ISet<int> visited, IReadOnlyList<StressEvent> events) {
      int[] states = new int[Math.Max(0, cores)];
      foreach (int core in visited)
        if (core >= 0 && core < states.Length)
          states[core] = 1;
      if (current is int now && now >= 0 && now < states.Length)
        states[now] = 2;
      foreach (StressEvent e in events)
        if (e.Kind == "error" && e.Core is int bad && bad >= 0 && bad < states.Length)
          states[bad] = 3;
      return states;
    }

    // ---- series ---------------------------------------------------------------------------

    public static SeriesStats Stats(IReadOnlyList<float>? values) {
      if (values == null || values.Count == 0)
        return new SeriesStats(double.NaN, double.NaN, double.NaN, double.NaN, 0);
      double min = double.MaxValue, max = double.MinValue, sum = 0, last = double.NaN;
      int n = 0;
      for (int i = 0; i < values.Count; i++) {
        float v = values[i];
        if (float.IsNaN(v) || float.IsInfinity(v))
          continue;
        min = Math.Min(min, v);
        max = Math.Max(max, v);
        sum += v;
        last = v;
        n++;
      }
      return n == 0 ? new SeriesStats(double.NaN, double.NaN, double.NaN, double.NaN, 0)
        : new SeriesStats(min, max, sum / n, last, n);
    }

    /// <summary>Which chart a series belongs on: "temp", "power", "clock", "fan", or its unit.</summary>
    public static string SeriesGroup(StressSeries series) {
      string id = series.Id ?? "";
      string unit = series.Unit ?? "";
      if (id == "throughput")
        return "throughput";
      if (id.EndsWith("-temp", StringComparison.Ordinal) || id.EndsWith("-hotspot", StringComparison.Ordinal) ||
        unit == "°C")
        return "temp";
      if (id.EndsWith("-power", StringComparison.Ordinal) || unit == "W")
        return "power";
      // Processor and graphics clocks are far apart: one chart each.
      if (id.StartsWith("gpu", StringComparison.Ordinal) && (id.EndsWith("-clock", StringComparison.Ordinal) || unit == "MHz"))
        return "gpu-clock";
      if (id.EndsWith("-clock", StringComparison.Ordinal) || unit == "MHz" || unit == "GHz")
        return "clock";
      if (id.StartsWith("fan", StringComparison.Ordinal) || unit == "RPM")
        return "fan";
      return unit.Length > 0 ? unit : id;
    }

    public static string GroupTitle(string group) {
      switch (group) {
        case "temp": return "Temperature";
        case "power": return "Power";
        case "clock": return "Processor clock";
        case "gpu-clock": return "Graphics clock";
        case "fan": return "Fans";
        case "%": return "Use";
        case "throughput": return "Verified work";
        default: return group;
      }
    }

    /// <summary>The order of the charts: temperature first, then power, clock, fans, anything else.</summary>
    public static int GroupOrder(string group) {
      switch (group) {
        case "temp": return 0;
        case "power": return 1;
        case "clock": return 2;
        case "gpu-clock": return 3;
        case "fan": return 4;
        default: return 5;
      }
    }

    /// <summary>A short legend label: the chart's title already says what is measured.</summary>
    public static string SeriesLabel(StressSeries series) {
      switch (series.Id) {
        case "cpu-temp":
        case "cpu-power": return "Processor";
        case "cpu-clock": return "Processor average";
        case "gpu-temp":
        case "gpu-power":
        case "gpu-clock": return "Graphics card";
        case "gpu-hotspot": return "Hot spot";
        case "wall-power": return "Whole PC";
        case "fan": return "Fastest fan";
        case "throughput": return "Checked a second";
        default: return series.Label;
      }
    }

    /// <summary>A reading with its unit: "88 °C", "212 W", "5,500 MHz", "1.25 V".</summary>
    public static string Reading(double value, string unit, bool fahrenheit = false) {
      if (double.IsNaN(value))
        return Dash;
      if (unit == "°C")
        return Temperature(value, fahrenheit);
      string number = Math.Abs(value) >= 100 ? value.ToString("N0", CultureInfo.CurrentCulture)
        : Math.Abs(value) >= 10 ? value.ToString("0", CultureInfo.CurrentCulture)
        : value.ToString("0.0#", CultureInfo.CurrentCulture);
      return unit.Length > 0 ? number + Space + unit : number;
    }

    // ---- figures --------------------------------------------------------------------------

    /// <summary>A score or GFLOPS: "12,345"; below 100 with one decimal.</summary>
    public static string Score(double value) {
      if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0)
        return Dash;
      return value >= 100 ? value.ToString("N0", CultureInfo.CurrentCulture)
        : value.ToString("0.0", CultureInfo.CurrentCulture);
    }

    /// <summary>Memory bandwidth and latency: "62.4", "71.3".</summary>
    public static string OneDecimal(double value) {
      if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0)
        return Dash;
      return value >= 1000 ? value.ToString("N0", CultureInfo.CurrentCulture)
        : value.ToString("0.0", CultureInfo.CurrentCulture);
    }

    /// <summary>Storage speed in MB/s: "7,012", "64.2", "1.84".</summary>
    public static string MBps(double value) {
      if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0)
        return Dash;
      return value >= 100 ? value.ToString("N0", CultureInfo.CurrentCulture)
        : value >= 10 ? value.ToString("0.0", CultureInfo.CurrentCulture)
        : value.ToString("0.00", CultureInfo.CurrentCulture);
    }

    /// <summary>The live figure of a run: "412.6", with its unit beside it.</summary>
    public static string Throughput(double value) {
      if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0)
        return Dash;
      return value >= 1000 ? value.ToString("N0", CultureInfo.CurrentCulture)
        : value >= 100 ? value.ToString("0.0", CultureInfo.CurrentCulture)
        : value.ToString("0.00", CultureInfo.CurrentCulture);
    }

    /// <summary>"412 GB", "8 GB", "512 MB", "1.5 TB" (powers of 1024, as Windows shows drives).</summary>
    public static string Bytes(long bytes) {
      double b = Math.Max(0, bytes);
      string[] units = { "B", "KB", "MB", "GB", "TB", "PB" };
      int i = 0;
      while (b >= 1024 && i < units.Length - 1) {
        b /= 1024;
        i++;
      }
      string number = b >= 100 || i == 0 ? Math.Round(b).ToString("N0", CultureInfo.CurrentCulture)
        : b >= 10 ? b.ToString("0", CultureInfo.CurrentCulture) : b.ToString("0.#", CultureInfo.CurrentCulture);
      return number + Space + units[i];
    }

    /// <summary>"C:  Windows  ·  412 GB free".</summary>
    public static string VolumeLabel(string volume, string label, long freeBytes) {
      string root = volume.TrimEnd('\\');
      string name = string.IsNullOrWhiteSpace(label) ? root : root + "  " + label.Trim();
      return name + "  ·  " + Bytes(freeBytes) + " free";
    }

    /// <summary>"C:" from "C:\".</summary>
    public static string VolumeName(string volume) {
      return string.IsNullOrEmpty(volume) ? "" : volume.TrimEnd('\\');
    }

    /// <summary>A change in percent with a true minus: "−8 %", "+3 %", "±0 %".</summary>
    public static string ChangeText(double percent) {
      double r = Math.Round(percent);
      if (r == 0)
        return "±0" + Space + "%";
      return (r < 0 ? Minus : "+") + Math.Abs(r).ToString("0", CultureInfo.CurrentCulture) + Space + "%";
    }

    /// <summary>
    /// A score against the first and the previous run, positive when better.
    /// <paramref name="higherIsBetter"/> is false for latency.
    /// </summary>
    public static ScoreChange Change(IReadOnlyList<BenchmarkResult> history, Func<BenchmarkResult, double> value,
      bool higherIsBetter = true) {
      List<BenchmarkResult> valid = new List<BenchmarkResult>();
      foreach (BenchmarkResult r in history) {
        double v = value(r);
        if (!double.IsNaN(v) && !double.IsInfinity(v) && v > 0)
          valid.Add(r);
      }
      if (valid.Count < 2)
        return new ScoreChange(null, null, valid.Count > 0 ? valid[0].TimeUtc : DateTime.MinValue);
      double last = value(valid[valid.Count - 1]);
      double first = value(valid[0]);
      double previous = value(valid[valid.Count - 2]);
      return new ScoreChange(Percent(last, first, higherIsBetter), Percent(last, previous, higherIsBetter),
        valid[0].TimeUtc);
    }

    private static double Percent(double now, double before, bool higherIsBetter) {
      double change = (now - before) / before * 100;
      return higherIsBetter ? change : -change;
    }

    /// <summary>"−8 % since 3 Mar"; null with nothing to compare.</summary>
    public static string? SinceFirstText(ScoreChange change, DateTime? today = null) {
      if (change.SinceFirst is not double percent)
        return null;
      return ChangeText(percent) + " since " + ShortDate(ToLocal(change.FirstUtc), today);
    }

    /// <summary>"+1 % vs the last run"; null with nothing to compare.</summary>
    public static string? SincePreviousText(ScoreChange change) {
      return change.SincePrevious is double percent ? ChangeText(percent) + " vs the last run" : null;
    }

    /// <summary>Beyond run-to-run noise: 5 % or more.</summary>
    public static TestTone ChangeTone(double? percent) {
      if (percent is not double p)
        return TestTone.Neutral;
      return p <= -5 ? TestTone.Warm : TestTone.Neutral;
    }

    /// <summary>
    /// A sentence when the processor's score fell 5 % or more since the first
    /// run: a hint that cooling or settings changed. Null otherwise.
    /// </summary>
    public static string? CpuDropNote(IReadOnlyList<BenchmarkResult> history, DateTime? today = null) {
      ScoreChange multi = Change(history, r => r.CpuMultiThreadScore);
      ScoreChange single = Change(history, r => r.CpuSingleThreadScore);
      double worst = Math.Min(multi.SinceFirst ?? 0, single.SinceFirst ?? 0);
      if (worst > -5)
        return null;
      string which = (multi.SinceFirst ?? 0) <= (single.SinceFirst ?? 0) ? "all-core" : "single-core";
      ScoreChange used = which == "all-core" ? multi : single;
      return "The processor's " + which + " score is " + ChangeText(-worst).TrimStart('+') + " lower than on " +
        ShortDate(ToLocal(used.FirstUtc), today) + ". If you did not change any settings, its cooling may be " +
        "holding it back: dust, dried paste or a slower fan. The Health page shows how warm it runs now.";
    }

    /// <summary>The figures of a run for a sparkline, oldest first, NaN where missing.</summary>
    public static float[] History(IReadOnlyList<BenchmarkResult> history, Func<BenchmarkResult, double> value) {
      float[] values = new float[history.Count];
      for (int i = 0; i < values.Length; i++) {
        double v = value(history[i]);
        values[i] = double.IsNaN(v) || double.IsInfinity(v) || v <= 0 ? float.NaN : (float)v;
      }
      return values;
    }

    // ---- test history ---------------------------------------------------------------------

    /// <summary>"Core 7 (P-core)", the part in words, or null when nothing failed.</summary>
    public static string? FailedWhere(TestRunEntry run, IReadOnlyList<string>? coreKinds) {
      if (run.FailedCore is int core)
        return CoreLabel(core, coreKinds);
      if (!string.IsNullOrWhiteSpace(run.FailedPart))
        return run.FailedPart;
      if (run.Outcome == StressOutcome.Failed && run.Errors == 0 && run.WheaErrors > 0)
        return "Hardware error";
      return null;
    }

    /// <summary>
    /// What changed around each run, compared with the run of the same kind
    /// before it: "First pass since the BIOS changed (F16 → F17)", "Failed
    /// after the memory speed changed (DDR4-3200 → DDR4-3600)", "Passes again
    /// after 2 failed runs". <paramref name="newestFirst"/> in that order; the
    /// result has one entry (or null) per run.
    /// </summary>
    public static (string Text, TestTone Tone)?[] HistoryHighlights(IReadOnlyList<TestRunEntry> newestFirst) {
      var result = new (string Text, TestTone Tone)?[newestFirst.Count];
      for (int i = 0; i < newestFirst.Count; i++) {
        TestRunEntry run = newestFirst[i];
        if (run.Outcome != StressOutcome.Passed && run.Outcome != StressOutcome.Failed)
          continue;
        // Earlier runs of the same kind that gave a verdict, newest first.
        List<TestRunEntry> earlier = new List<TestRunEntry>();
        for (int j = i + 1; j < newestFirst.Count; j++)
          if (newestFirst[j].Kind == run.Kind &&
            (newestFirst[j].Outcome == StressOutcome.Passed || newestFirst[j].Outcome == StressOutcome.Failed))
            earlier.Add(newestFirst[j]);
        if (earlier.Count == 0)
          continue;
        TestRunEntry previous = earlier[0];
        bool biosChanged = Known(run.Bios) && Known(previous.Bios) && run.Bios != previous.Bios;
        bool memoryChanged = Known(run.MemorySpeed) && Known(previous.MemorySpeed) && run.MemorySpeed != previous.MemorySpeed;
        if (run.Outcome == StressOutcome.Passed) {
          // The first pass since a BIOS change: look back to the last run with another BIOS.
          if (Known(run.Bios)) {
            bool passedOnThisBios = false;
            string? before = null;
            foreach (TestRunEntry e in earlier) {
              if (e.Bios != run.Bios) {
                before = e.Bios;
                break;
              }
              if (e.Outcome == StressOutcome.Passed)
                passedOnThisBios = true;
            }
            if (!passedOnThisBios && Known(before)) {
              result[i] = ("First pass since the BIOS changed (" + before + " → " + run.Bios + ")", TestTone.Good);
              continue;
            }
          }
          int failures = 0;
          foreach (TestRunEntry e in earlier) {
            if (e.Outcome != StressOutcome.Failed)
              break;
            failures++;
          }
          if (failures > 0) {
            result[i] = ("Passes again after " + (failures == 1 ? "a failed run" : Count(failures, "failed run", "failed runs")) +
              (memoryChanged ? ", with the memory at " + run.MemorySpeed : ""), TestTone.Good);
            continue;
          }
          if (memoryChanged)
            result[i] = ("Passed with the memory at " + run.MemorySpeed + " (was " + previous.MemorySpeed + ")", TestTone.Neutral);
        } else {
          if (memoryChanged)
            result[i] = ((run.Kind == StressKind.Memory ? "Memory failed" : "Failed") + " after the memory speed changed (" +
              previous.MemorySpeed + " → " + run.MemorySpeed + ")", TestTone.Hot);
          else if (biosChanged)
            result[i] = ("Failed after the BIOS changed (" + previous.Bios + " → " + run.Bios + ")", TestTone.Hot);
          else if (previous.Outcome == StressOutcome.Passed)
            result[i] = ("Passed before at the same BIOS and memory speed: something else changed, or it is on the edge",
              TestTone.Warm);
        }
      }
      return result;
    }

    private static bool Known(string? value) {
      return !string.IsNullOrWhiteSpace(value);
    }

    // ---- certificates ---------------------------------------------------------------------

    /// <summary>"Processor  ·  60 min  ·  Extreme".</summary>
    public static string CertificateTitle(StressCertificate certificate) {
      string text = KindTitle(certificate.Kind) + "  ·  " + Length(certificate.Duration);
      if (UsesIntensity(certificate.Kind))
        text += "  ·  " + IntensityTitle(certificate.Intensity);
      return text;
    }

    /// <summary>The certificate's title: "Processor stability".</summary>
    public static string CertificateHeading(StressKind kind) {
      switch (kind) {
        case StressKind.CpuCoreCycle: return "Core-by-core stability";
        case StressKind.Memory: return "Memory stability";
        case StressKind.Gpu: return "Graphics card stability";
        case StressKind.Power: return "Power and cooling stability";
        default: return "Processor stability";
      }
    }

    /// <summary>"Passed 60 minutes of verified math at Extreme intensity, without a single error."</summary>
    public static string CertificateSentence(StressCertificate certificate) {
      string length = LengthWords(certificate.Duration);
      string intensity = IntensityTitle(certificate.Intensity);
      switch (certificate.Kind) {
        case StressKind.CpuCoreCycle:
          return "Every core passed verified math on its own, " + length + " in all at " + intensity +
            " intensity, without a single error.";
        case StressKind.Memory:
          return "Passed " + length + " of verified memory patterns without a single error.";
        case StressKind.Gpu:
          return "Passed " + length + " of verified compute and video memory checks without a single error.";
        case StressKind.Power:
          return "Processor and graphics card passed " + length + " together at full power (" + intensity +
            "), without a single error.";
        default:
          return "Passed " + length + " of verified math at " + intensity + " intensity, without a single error.";
      }
    }

    /// <summary>A checksum shortened for display: "3b1c9f0a…77e9".</summary>
    public static string ShortChecksum(string checksum) {
      if (string.IsNullOrEmpty(checksum))
        return Dash;
      string c = checksum.Trim();
      return c.Length <= 16 ? c : c.Substring(0, 8) + "…" + c.Substring(c.Length - 4);
    }

    /// <summary>The first entry of the system list whose key contains <paramref name="key"/>.</summary>
    public static string? SystemValue(StressCertificate certificate, string key) {
      foreach (KeyValuePair<string, string> pair in certificate.System)
        if (pair.Key.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0)
          return pair.Value;
      return null;
    }
  }
}
