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
using OpenHardwareMonitor.Localization;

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
        return TrN(s, "{0}\u00A0second", "{0}\u00A0seconds");
      }
      long minutes = (long)Math.Round(span.TotalMinutes);
      long h = minutes / 60, m = minutes % 60;
      if (minutes < 120)
        return TrN(minutes, "{0}\u00A0minute", "{0}\u00A0minutes");
      return TrN(h, "{0}\u00A0hour", "{0}\u00A0hours") + (m > 0 ? " " + TrN(m, "{0}\u00A0minute", "{0}\u00A0minutes") : "");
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
      return local.ToString(local.Year == now.Year ? Tr("d MMM") : Tr("d MMM yyyy"), DateCulture);
    }

    /// <summary>"29 Nov 2026, 21:40".</summary>
    public static string DateTimeText(DateTime local) {
      return local.ToString(Tr("d MMM yyyy, HH:mm"), DateCulture);
    }

    // English month names as before; another language its own.
    private static CultureInfo DateCulture =>
      Translations.Current.IsSource ? CultureInfo.InvariantCulture : Translations.Culture;

    private static DateTime ToLocal(DateTime utc) {
      return utc.Kind == DateTimeKind.Local ? utc : DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
    }

    // ---- tests ----------------------------------------------------------------------------

    public static string KindTitle(StressKind kind) {
      switch (kind) {
        case StressKind.CpuCoreCycle: return Tr("Core by core");
        case StressKind.Memory: return Tr("Memory");
        case StressKind.Gpu: return Tr("Graphics card");
        case StressKind.Power: return Tr("Power");
        default: return Tr("Processor");
      }
    }

    /// <summary>The caption code in the hairline box, as hardware is labelled everywhere.</summary>
    public static string KindBadge(StressKind kind) {
      switch (kind) {
        case StressKind.CpuCoreCycle: return Tr("CORE");
        case StressKind.Memory: return "RAM";
        case StressKind.Gpu: return "GPU";
        case StressKind.Power: return "PSU";
        default: return "CPU";
      }
    }

    public static string KindBlurb(StressKind kind) {
      switch (kind) {
        case StressKind.CpuCoreCycle: return Tr("Finds a single unstable core, for undervolting and Curve Optimizer.");
        case StressKind.Memory: return Tr("Most of the free memory, filled and checked with verified patterns.");
        case StressKind.Gpu: return Tr("Verified compute and video memory on the graphics card.");
        case StressKind.Power: return Tr("Processor and graphics card together: the most heat and power.");
        default: return Tr("Every core runs verified math, with the widest instructions it has.");
      }
    }

    /// <summary>What the test loads, for sentences: "the processor", "every core, one at a time".</summary>
    public static string KindNoun(StressKind kind) {
      switch (kind) {
        case StressKind.CpuCoreCycle: return Tr("every core, one at a time");
        case StressKind.Memory: return Tr("the memory");
        case StressKind.Gpu: return Tr("the graphics card");
        case StressKind.Power: return Tr("the processor and the graphics card together");
        default: return Tr("the processor");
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
        case StressIntensity.Small: return Tr("Small");
        case StressIntensity.Extreme: return Tr("Extreme");
        default: return Tr("Medium");
      }
    }

    public static string IntensityBlurb(StressIntensity intensity) {
      switch (intensity) {
        case StressIntensity.Small:
          return Tr("Small data that fits the caches: the highest clocks, best at catching clock and voltage errors.");
        case StressIntensity.Extreme:
          return Tr("The widest vector instructions on every core: the most heat and power your processor can make.");
        default:
          return Tr("Medium data: the processor and its memory controller together. A good everyday check.");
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
        text += "  ·  " + TrF("{0} of free memory", Percent(options.MemoryShare));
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
        return (Tr("Ready"), TestTone.Neutral);
      if (running || status.Outcome == StressOutcome.Running)
        return (TrF("Running  {0}", Clock(status.Elapsed)), TestTone.Running);
      switch (status.Outcome) {
        case StressOutcome.Passed: return (Tr("Passed"), TestTone.Good);
        case StressOutcome.Failed: return (Tr("Failed"), TestTone.Hot);
        case StressOutcome.StoppedForSafety: return (Tr("Stopped for safety"), TestTone.Warm);
        case StressOutcome.CouldNotRun: return (Tr("Could not run"), TestTone.Warm);
        default: return (Tr("Stopped"), TestTone.Neutral);
      }
    }

    public static string OutcomeTitle(StressOutcome outcome) {
      switch (outcome) {
        case StressOutcome.Running: return Tr("Running");
        case StressOutcome.Passed: return Tr("Passed");
        case StressOutcome.Failed: return Tr("Failed");
        case StressOutcome.StoppedForSafety: return Tr("Stopped for safety");
        case StressOutcome.CouldNotRun: return Tr("Could not run");
        default: return Tr("Stopped");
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
      return kind == "P" ? TrF("P-core {0}", number) : kind == "E" ? TrF("E-core {0}", number) : TrF("Core {0}", number);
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
      return TrF("after {0}", Length(at));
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
              return TrF("Every core ran verified math on its own for {0} without a single error.", LengthWords(length));
            case StressKind.Memory:
              return TrF("The memory held every test pattern for {0} without a single error.", LengthWords(length));
            case StressKind.Gpu:
              return TrF("The graphics card ran {0} of verified compute without a single error.", LengthWords(length));
            case StressKind.Power:
              return TrF("The processor and graphics card ran {0} together at full power without a single error.",
                LengthWords(length));
            default:
              return TrF("The processor ran {0} of verified math without a single error.", LengthWords(length));
          }
        case StressOutcome.Failed: {
          StressEvent? error = First(status.Events, "error");
          StressEvent? whea = First(status.Events, "whea");
          if (error == null && (whea != null || status.WheaErrors > 0) && status.Errors == 0) {
            int count = Math.Max(1, status.WheaErrors);
            TimeSpan at = whea?.At ?? length;
            return string.Format(CultureInfo.CurrentCulture, TrNFormat(count,
              "Windows reported a hardware error (WHEA) after {1}.",
              "Windows reported {0:N0}\u00A0hardware errors (WHEA) after {1}."), count, Length(at));
          }
          string after = Length(error?.At ?? length);
          int errors = status.Errors;
          if (error?.Core is int core && kind != StressKind.Memory && kind != StressKind.Gpu) {
            string label = CoreLabel(core, coreKinds);
            return errors > 1
              ? string.Format(CultureInfo.CurrentCulture, TrNFormat(errors,
                "{0:N0}\u00A0wrong result; the first from {1} after {2}.",
                "{0:N0}\u00A0wrong results; the first from {1} after {2}."), errors, label, after)
              : TrF("{0} returned a wrong result after {1}.", label, after);
          }
          switch (kind) {
            case StressKind.Memory:
              return errors > 1
                ? string.Format(CultureInfo.CurrentCulture, TrNFormat(errors,
                  "{0:N0}\u00A0wrong result; the first from the memory after {1}.",
                  "{0:N0}\u00A0wrong results; the first from the memory after {1}."), errors, after)
                : TrF("The memory returned a wrong value after {0}.", after);
            case StressKind.Gpu:
              return errors > 1
                ? string.Format(CultureInfo.CurrentCulture, TrNFormat(errors,
                  "{0:N0}\u00A0wrong result; the first from the graphics card after {1}.",
                  "{0:N0}\u00A0wrong results; the first from the graphics card after {1}."), errors, after)
                : TrF("The graphics card returned a wrong result after {0}.", after);
            case StressKind.Power:
              return errors > 1
                ? string.Format(CultureInfo.CurrentCulture, TrNFormat(errors,
                  "{0:N0}\u00A0wrong result; the first from the system, under full load after {1}.",
                  "{0:N0}\u00A0wrong results; the first from the system, under full load after {1}."), errors, after)
                : TrF("The system, under full load, returned a wrong result after {0}.", after);
            default:
              return errors > 1
                ? string.Format(CultureInfo.CurrentCulture, TrNFormat(errors,
                  "{0:N0}\u00A0wrong result; the first from the processor after {1}.",
                  "{0:N0}\u00A0wrong results; the first from the processor after {1}."), errors, after)
                : TrF("The processor returned a wrong result after {0}.", after);
          }
        }
        case StressOutcome.StoppedForSafety: {
          string? message = status.Message ?? First(status.Events, "safety")?.Message;
          return !string.IsNullOrWhiteSpace(message)
            ? TrF("{0} after {1}.", message!.TrimEnd('.'), Length(length))
            : TrF("A safety limit stopped the test after {0}.", Length(length));
        }
        case StressOutcome.Cancelled:
          return status.Errors == 0
            ? TrF("You stopped the test after {0}, with no errors until then.", Length(length))
            : string.Format(CultureInfo.CurrentCulture, TrNFormat(status.Errors,
              "You stopped the test after {1}, with {0:N0}\u00A0wrong result until then.",
              "You stopped the test after {1}, with {0:N0}\u00A0wrong results until then."), status.Errors, Length(length));
        case StressOutcome.CouldNotRun:
          return !string.IsNullOrWhiteSpace(status.Message) ? status.Message!.TrimEnd('.') + "."
            : Tr("The test could not start.");
        default:
          switch (kind) {
            case StressKind.CpuCoreCycle: return Tr("Testing every core, one at a time.");
            case StressKind.Memory: return Tr("Testing the memory.");
            case StressKind.Gpu: return Tr("Testing the graphics card.");
            case StressKind.Power: return Tr("Testing the processor and the graphics card together.");
            default: return Tr("Testing the processor.");
          }
      }
    }

    /// <summary>What to do about the result, in a sentence or two; null when there is nothing to add.</summary>
    public static string? ResultAdvice(StressStatus status) {
      StressKind kind = status.Options.Kind;
      switch (status.Outcome) {
        case StressOutcome.Passed:
          return EarnsCertificate(status.Options.Duration)
            ? Tr("Stable at these settings. The certificate below records the system, the run and its peaks.")
            : Tr("Stable at these settings. A 30- or 60-minute run earns a certificate.");
        case StressOutcome.Failed: {
          bool wheaOnly = status.Errors == 0 && status.WheaErrors > 0 && First(status.Events, "error") == null;
          if (wheaOnly)
            return Tr("Windows logs these when the processor, memory or a PCIe device corrects or meets an error. " +
              "They often appear when a setting is right on the edge: an overclock, undervolt or memory profile.");
          StressEvent? error = First(status.Events, "error");
          switch (kind) {
            case StressKind.CpuCoreCycle:
            case StressKind.Cpu:
              return error?.Core != null
                ? Tr("Only this core gave a wrong result. If it runs with an undervolt or a Curve Optimizer offset, " +
                  "give it a little more voltage (a smaller negative offset) and test again. At default settings, " +
                  "run the test once more; a core that fails twice there may be faulty.")
                : Tr("The processor is not stable at these settings: an overclock, undervolt or memory profile " +
                  "(XMP or EXPO) is too aggressive, or it runs too hot.");
            case StressKind.Memory:
              return Tr("The memory is not stable: an XMP or EXPO profile or manual timings are too aggressive, or a " +
                "module is faulty. Try the default memory settings, then one module at a time.");
            case StressKind.Gpu:
              return Tr("The graphics card is not stable: its overclock or undervolt is too aggressive, or its video " +
                "memory runs too fast or too hot.");
            default:
              return Tr("Under full load the system is not stable. Check the power supply, any overclock or undervolt, " +
                "and the cooling.");
          }
        }
        case StressOutcome.StoppedForSafety:
          return Tr("No error was found before it stopped. The cooling could not keep up: check that every fan spins, " +
            "the cooler sits firmly and the case gets fresh air. The limits are in the test options.");
        case StressOutcome.CouldNotRun:
          return kind == StressKind.Gpu || kind == StressKind.Power
            ? Tr("The graphics card test needs Direct3D 11 compute, which some drivers and remote sessions do not offer.")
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
        case "error": return Tr("Error");
        case "whea": return "WHEA";
        case "whea-device": return Tr("Device");
        case "warning": return Tr("Warning");
        case "safety": return Tr("Safety");
        case "throttle": return Tr("Throttle");
        default: return Tr("Note");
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
        case "temp": return Tr("Temperature");
        case "power": return Tr("Power");
        case "clock": return Tr("Processor clock");
        case "gpu-clock": return Tr("Graphics clock");
        case "fan": return Tr("Fans");
        case "%": return Tr("Use");
        case "throughput": return Tr("Verified work");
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
        case "cpu-power": return Tr("Processor");
        case "cpu-clock": return Tr("Processor average");
        case "gpu-temp":
        case "gpu-power":
        case "gpu-clock": return Tr("Graphics card");
        case "gpu-hotspot": return Tr("Hot spot");
        case "wall-power": return Tr("Whole PC");
        case "fan": return Tr("Fastest fan");
        case "throughput": return Tr("Checked a second");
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
      return name + "  ·  " + TrF("{0} free", Bytes(freeBytes));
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
      return TrF("{0} since {1}", ChangeText(percent), ShortDate(ToLocal(change.FirstUtc), today));
    }

    /// <summary>"+1 % vs the last run"; null with nothing to compare.</summary>
    public static string? SincePreviousText(ScoreChange change) {
      return change.SincePrevious is double percent ? TrF("{0} vs the last run", ChangeText(percent)) : null;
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
      bool allCore = (multi.SinceFirst ?? 0) <= (single.SinceFirst ?? 0);
      ScoreChange used = allCore ? multi : single;
      string drop = ChangeText(-worst).TrimStart('+');
      string date = ShortDate(ToLocal(used.FirstUtc), today);
      return allCore
        ? TrF("The processor's all-core score is {0} lower than on {1}. If you did not change any settings, " +
          "its cooling may be holding it back: dust, dried paste or a slower fan. The Health page shows how warm it runs now.",
          drop, date)
        : TrF("The processor's single-core score is {0} lower than on {1}. If you did not change any settings, " +
          "its cooling may be holding it back: dust, dried paste or a slower fan. The Health page shows how warm it runs now.",
          drop, date);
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
        return Tr("Hardware error");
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
              result[i] = (TrF("First pass since the BIOS changed ({0} → {1})", before, run.Bios), TestTone.Good);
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
            result[i] = (memoryChanged
              ? string.Format(CultureInfo.CurrentCulture, TrNFormat(failures,
                "Passes again after a failed run, with the memory at {1}",
                "Passes again after {0}\u00A0failed runs, with the memory at {1}"), failures, run.MemorySpeed)
              : string.Format(CultureInfo.CurrentCulture, TrNFormat(failures,
                "Passes again after a failed run",
                "Passes again after {0}\u00A0failed runs"), failures), TestTone.Good);
            continue;
          }
          if (memoryChanged)
            result[i] = (TrF("Passed with the memory at {0} (was {1})", run.MemorySpeed, previous.MemorySpeed), TestTone.Neutral);
        } else {
          if (memoryChanged)
            result[i] = (run.Kind == StressKind.Memory
              ? TrF("Memory failed after the memory speed changed ({0} → {1})", previous.MemorySpeed, run.MemorySpeed)
              : TrF("Failed after the memory speed changed ({0} → {1})", previous.MemorySpeed, run.MemorySpeed), TestTone.Hot);
          else if (biosChanged)
            result[i] = (TrF("Failed after the BIOS changed ({0} → {1})", previous.Bios, run.Bios), TestTone.Hot);
          else if (previous.Outcome == StressOutcome.Passed)
            result[i] = (Tr("Passed before at the same BIOS and memory speed: something else changed, or it is on the edge"),
              TestTone.Warm);
        }
      }
      return result;
    }

    private static bool Known(string? value) {
      return !string.IsNullOrWhiteSpace(value);
    }

    // ---- certificates ---------------------------------------------------------------------

    /// <summary>The small caption over the certificate's name on its image.</summary>
    public static string CertificateCaption(StressCertificate certificate) {
      return certificate.Experimental ? Tr("EXPERIMENTAL STABILITY CERTIFICATE") : Tr("STABILITY CERTIFICATE");
    }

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
        case StressKind.CpuCoreCycle: return Tr("Core-by-core stability");
        case StressKind.Memory: return Tr("Memory stability");
        case StressKind.Gpu: return Tr("Graphics card stability");
        case StressKind.Power: return Tr("Power and cooling stability");
        default: return Tr("Processor stability");
      }
    }

    /// <summary>"Passed 60 minutes of verified math at Extreme intensity, without a single error."</summary>
    public static string CertificateSentence(StressCertificate certificate) {
      string length = LengthWords(certificate.Duration);
      string intensity = IntensityTitle(certificate.Intensity);
      switch (certificate.Kind) {
        case StressKind.CpuCoreCycle:
          return TrF("Every core passed verified math on its own, {0} in all at {1} intensity, without a single error.",
            length, intensity);
        case StressKind.Memory:
          return TrF("Passed {0} of verified memory patterns without a single error.", length);
        case StressKind.Gpu:
          return TrF("Passed {0} of verified compute and video memory checks without a single error.", length);
        case StressKind.Power:
          return TrF("Processor and graphics card passed {0} together at full power ({1}), without a single error.",
            length, intensity);
        default:
          return TrF("Passed {0} of verified math at {1} intensity, without a single error.", length, intensity);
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
