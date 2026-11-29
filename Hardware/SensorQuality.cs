/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;

namespace OpenHardwareMonitor.Hardware {

  /// <summary>Where a reading comes from.</summary>
  public enum SensorSource {
    /// <summary>Read directly from a hardware sensor.</summary>
    Measured,
    /// <summary>
    /// Worked out exactly from measured readings (the highest or the average
    /// of several, a rate from a counter). Nothing is modelled.
    /// </summary>
    Computed,
    /// <summary>Modelled: a figure the hardware does not report, worked out from other readings and assumptions.</summary>
    Estimated,
    /// <summary>A correction from the user (an offset, a factor or a meter calibration) is applied.</summary>
    Calibrated,
    /// <summary>There is no reading now: unsupported at this access level, or the hardware gave none.</summary>
    NoReading
  }

  /// <summary>What looks wrong with a sensor's recent readings. Empty when nothing does.</summary>
  [Flags]
  public enum SensorQuality {
    Good = 0,
    /// <summary>The reading dropped out several times recently.</summary>
    Gaps = 1,
    /// <summary>The identical value for a long time while the load changed.</summary>
    Stuck = 2,
    /// <summary>Sudden jumps that went straight back.</summary>
    Unstable = 4,
    /// <summary>A value outside what is physically possible for this kind of sensor.</summary>
    OutOfRange = 8
  }

  /// <summary>
  /// A user's correction of a reading: value × <see cref="Multiplier"/> +
  /// <see cref="Offset"/>, in the sensor's own unit (°C for temperatures).
  /// </summary>
  public readonly struct SensorCorrection : IEquatable<SensorCorrection> {

    public static readonly SensorCorrection None = new SensorCorrection(1, 0, null, null);

    public SensorCorrection(float multiplier, float offset, DateTime? calibratedUtc = null,
      string? method = null) {
      Multiplier = float.IsFinite(multiplier) && multiplier != 0 ? multiplier : 1;
      Offset = float.IsFinite(offset) ? offset : 0;
      CalibratedUtc = calibratedUtc;
      Method = string.IsNullOrWhiteSpace(method) ? null : method!.Trim();
    }

    public float Multiplier { get; }
    public float Offset { get; }
    /// <summary>When a calibration wizard stored it; null for a hand-entered correction.</summary>
    public DateTime? CalibratedUtc { get; }
    /// <summary>How it was found, in plain words ("Probe thermometer"); null when typed in.</summary>
    public string? Method { get; }

    /// <summary>True when it changes nothing. A default instance counts as none too.</summary>
    public bool IsNone {
      get { return (Multiplier == 1 || Multiplier == 0) && Offset == 0; }
    }

    public float Apply(float value) {
      float m = Multiplier == 0 ? 1 : Multiplier;
      return value * m + Offset;
    }

    /// <summary>The raw value that <see cref="Apply"/> turns into <paramref name="corrected"/>.</summary>
    public float Unapply(float corrected) {
      float m = Multiplier == 0 ? 1 : Multiplier;
      return (corrected - Offset) / m;
    }

    /// <summary>The kinds of reading a correction makes sense for (not loads, limits or counters).</summary>
    public static bool Supports(SensorType type) {
      switch (type) {
        case SensorType.Temperature:
        case SensorType.Voltage:
        case SensorType.Current:
        case SensorType.Power:
        case SensorType.Fan:
        case SensorType.Flow:
        case SensorType.Clock:
        case SensorType.Noise:
        case SensorType.Humidity:
        case SensorType.Conductivity:
          return true;
        default:
          return false;
      }
    }

    /// <summary>"multiplier;offset;calibratedTicks;method", invariant; empty for none.</summary>
    public string Serialize() {
      if (IsNone)
        return "";
      CultureInfo c = CultureInfo.InvariantCulture;
      return Multiplier.ToString("R", c) + ";" + Offset.ToString("R", c) + ";" +
        (CalibratedUtc.HasValue ? CalibratedUtc.Value.Ticks.ToString(c) : "") + ";" +
        (Method ?? "").Replace(";", ",");
    }

    public static SensorCorrection Parse(string? text) {
      if (string.IsNullOrEmpty(text))
        return None;
      string[] parts = text!.Split(';');
      CultureInfo c = CultureInfo.InvariantCulture;
      if (parts.Length < 2 ||
        !float.TryParse(parts[0], NumberStyles.Float, c, out float m) ||
        !float.TryParse(parts[1], NumberStyles.Float, c, out float o))
        return None;
      DateTime? when = null;
      if (parts.Length > 2 && long.TryParse(parts[2], NumberStyles.Integer, c, out long ticks) &&
        ticks > 0 && ticks <= DateTime.MaxValue.Ticks)
        when = new DateTime(ticks, DateTimeKind.Utc);
      string? method = parts.Length > 3 ? parts[3] : null;
      return new SensorCorrection(m, o, when, method);
    }

    public bool Equals(SensorCorrection other) {
      return Multiplier == other.Multiplier && Offset == other.Offset &&
        CalibratedUtc == other.CalibratedUtc && Method == other.Method;
    }

    public override bool Equals(object? obj) {
      return obj is SensorCorrection other && Equals(other);
    }

    public override int GetHashCode() {
      return HashCode.Combine(Multiplier, Offset, CalibratedUtc, Method);
    }
  }

  /// <summary>
  /// Watches one sensor's readings for gaps, a stuck value, sudden jumps
  /// that go straight back, and values outside the physical range. It runs
  /// on the sensor thread after every update, so it only compares numbers
  /// and counts: no allocation, no history of its own. Counts cover two
  /// windows of ten minutes, so a problem is reported for 10 to 20 minutes
  /// after it was last seen.
  /// </summary>
  /// <remarks>
  /// Deliberately cautious, so a warning means something:
  /// a gap is a reading that drops out and comes back (three times in the
  /// windows); a jump must leave and return within three readings and be
  /// larger than any real change (50 °C, a fan tachometer misreading), three
  /// times; "stuck" applies to temperatures and turning fans only, and needs
  /// the load to have moved meanwhile: the device's own load for ten minutes,
  /// or the processor and graphics load for two hours (a drive or board
  /// sensor has no load of its own).
  /// </remarks>
  public struct SensorQualityTracker {

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    /// <summary>Unchanged this long while the device's own load moved: stuck.</summary>
    public static readonly TimeSpan StuckOwnLoad = TimeSpan.FromMinutes(10);
    /// <summary>Unchanged this long while the processor or graphics load moved: stuck.</summary>
    public static readonly TimeSpan StuckSystemLoad = TimeSpan.FromHours(2);
    public const int OwnLoadChanges = 3;
    public const int SystemLoadChanges = 20;
    public const int GapsToReport = 3;
    public const int JumpsToReport = 3;
    /// <summary>A load sensor that moves this many points counts as one change of load.</summary>
    public const float LoadStep = 15;
    /// <summary>A stuck sensor does not move by even this much.</summary>
    public const float StuckTolerance = 0.1f;

    private DateTime windowStart;
    private DateTime lastSeen;
    private short gapsCur, gapsPrev, jumpsCur, jumpsPrev, outCur, outPrev;
    private bool hadValue, missing;
    private byte samples;
    private float prev1, prev2;
    private float lastOut;
    private bool stuckValid;
    private float stuckRef;
    private DateTime stuckSince;
    private int ownAtRef, systemAtRef, ownNow, systemNow;

    /// <summary>
    /// One update. <paramref name="ownActivity"/> and
    /// <paramref name="systemActivity"/> are counters of load changes on the
    /// sensor's device and across processors and graphics cards.
    /// </summary>
    public void Observe(float? value, SensorType type, DateTime now, int ownActivity,
      int systemActivity) {
      if (windowStart == default(DateTime)) {
        windowStart = now;
      } else if (now - windowStart >= Window || now < windowStart) {
        bool skipped = now - windowStart >= Window + Window || now < windowStart;
        gapsPrev = skipped ? (short)0 : gapsCur;
        jumpsPrev = skipped ? (short)0 : jumpsCur;
        outPrev = skipped ? (short)0 : outCur;
        gapsCur = jumpsCur = outCur = 0;
        windowStart = now;
      }
      lastSeen = now;
      ownNow = ownActivity;
      systemNow = systemActivity;

      if (!value.HasValue || !float.IsFinite(value.Value)) {
        if (hadValue && !missing && gapsCur < short.MaxValue)
          gapsCur++;
        missing = true;
        samples = 0;
        stuckValid = false;
        return;
      }
      float v = value.Value;
      missing = false;
      hadValue = true;

      if (IsOutOfRange(type, v)) {
        if (outCur < short.MaxValue)
          outCur++;
        lastOut = v;
      }

      if (samples >= 2) {
        float step = JumpStep(type, prev2);
        if (step > 0 && Math.Abs(prev1 - prev2) > step && Math.Abs(v - prev1) > step &&
          Math.Abs(v - prev2) < step * 0.5f && jumpsCur < short.MaxValue)
          jumpsCur++;
      }
      prev2 = prev1;
      prev1 = v;
      if (samples < 2)
        samples++;

      if (StuckApplies(type, v)) {
        if (!stuckValid || Math.Abs(v - stuckRef) >= StuckTolerance) {
          stuckValid = true;
          stuckRef = v;
          stuckSince = now;
          ownAtRef = ownActivity;
          systemAtRef = systemActivity;
        }
      } else {
        stuckValid = false;
      }
    }

    /// <summary>Forgets everything (after a correction changed the scale, for example).</summary>
    public void Reset() {
      this = default(SensorQualityTracker);
    }

    private bool Expired(DateTime now) {
      return windowStart == default(DateTime) || now - windowStart >= Window + Window;
    }

    public int RecentGaps(DateTime now) { return Expired(now) ? 0 : gapsCur + gapsPrev; }
    public int RecentJumps(DateTime now) { return Expired(now) ? 0 : jumpsCur + jumpsPrev; }
    public int RecentOutOfRange(DateTime now) { return Expired(now) ? 0 : outCur + outPrev; }
    public float LastOutOfRange { get { return lastOut; } }

    /// <summary>How long the value has not changed, when that counts as stuck; otherwise zero.</summary>
    public TimeSpan StuckFor {
      get {
        if (!stuckValid)
          return TimeSpan.Zero;
        TimeSpan unchanged = lastSeen - stuckSince;
        if (unchanged >= StuckOwnLoad && ownNow - ownAtRef >= OwnLoadChanges)
          return unchanged;
        if (unchanged >= StuckSystemLoad && systemNow - systemAtRef >= SystemLoadChanges)
          return unchanged;
        return TimeSpan.Zero;
      }
    }

    public SensorQuality Evaluate(DateTime now) {
      SensorQuality q = SensorQuality.Good;
      if (RecentGaps(now) >= GapsToReport)
        q |= SensorQuality.Gaps;
      if (RecentJumps(now) >= JumpsToReport)
        q |= SensorQuality.Unstable;
      if (RecentOutOfRange(now) > 0)
        q |= SensorQuality.OutOfRange;
      if (StuckFor > TimeSpan.Zero && now - lastSeen < Window)
        q |= SensorQuality.Stuck;
      return q;
    }

    /// <summary>
    /// The most important problem in plain words, or null when there is none.
    /// Built when asked (by the interface or an export), never per update.
    /// </summary>
    public string? Describe(SensorType type, DateTime now) {
      SensorQuality q = Evaluate(now);
      CultureInfo c = CultureInfo.CurrentCulture;
      if ((q & SensorQuality.OutOfRange) != 0)
        return "Out of range: read " + lastOut.ToString("0.#", c) + " " + SensorTypeInfo.Unit(type) +
          ", which this kind of sensor cannot physically show. Treat its readings with care.";
      if ((q & SensorQuality.Stuck) != 0)
        return "Stuck: has not changed for " + FormatSpan(StuckFor) +
          " while the load changed. The sensor may be frozen or disconnected.";
      if ((q & SensorQuality.Unstable) != 0)
        return "Unstable: " + RecentJumps(now).ToString(c) +
          " sudden jumps that went straight back in the last 20 minutes.";
      if ((q & SensorQuality.Gaps) != 0)
        return "Gaps: the reading dropped out " + RecentGaps(now).ToString(c) +
          " times in the last 20 minutes.";
      return null;
    }

    public static string FormatSpan(TimeSpan span) {
      CultureInfo c = CultureInfo.CurrentCulture;
      if (span.TotalHours >= 48)
        return Math.Floor(span.TotalDays).ToString(c) + " days";
      if (span.TotalMinutes >= 90)
        return Math.Floor(span.TotalHours).ToString(c) + " h";
      return Math.Max(1, Math.Floor(span.TotalMinutes)).ToString(c) + " min";
    }

    /// <summary>Values that this kind of sensor cannot physically show.</summary>
    public static bool IsOutOfRange(SensorType type, float v) {
      switch (type) {
        case SensorType.Temperature:
          return v < -60 || v > 150;
        case SensorType.Fan:
          return v < 0 || v > 25000;
        case SensorType.Load:
        case SensorType.Control:
        case SensorType.Humidity:
          return v < -0.5f || v > 100.5f;
        case SensorType.Power:
        case SensorType.Clock:
        case SensorType.Flow:
          return v < -0.5f;
        default:
          return false;
      }
    }

    /// <summary>The smallest jump that no real change makes in one reading, or 0 to not check.</summary>
    private static float JumpStep(SensorType type, float reference) {
      switch (type) {
        case SensorType.Temperature:
          return 50;
        case SensorType.Fan:
          return Math.Max(1500, Math.Abs(reference) * 0.6f);
        case SensorType.Voltage:
          return Math.Max(0.25f, Math.Abs(reference) * 0.25f);
        default:
          return 0;
      }
    }

    private static bool StuckApplies(SensorType type, float v) {
      return type == SensorType.Temperature || (type == SensorType.Fan && v > 0);
    }
  }

  /// <summary>Counters of load changes, read by <see cref="SensorQualityTracker"/>.</summary>
  internal static class LoadActivity {
    /// <summary>Changes of processor and graphics card load. Written on the sensor thread only.</summary>
    internal static int System;
  }
}
