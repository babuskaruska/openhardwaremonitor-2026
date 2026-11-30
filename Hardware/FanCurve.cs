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
using System.Linq;
using System.Text;

namespace OpenHardwareMonitor.Hardware {

  public readonly struct FanCurvePoint {

    public FanCurvePoint(float temperature, float duty) {
      Temperature = temperature;
      Duty = duty;
    }

    /// <summary>Temperature in degrees Celsius.</summary>
    public float Temperature { get; }

    /// <summary>Fan duty in percent.</summary>
    public float Duty { get; }
  }

  /// <summary>
  /// A piecewise-linear mapping from temperature to fan duty. Between two
  /// points the duty is interpolated; beyond the first or last point it is held
  /// at that point's duty.
  ///
  /// A curve may follow several temperatures (<see cref="Sources"/>), each
  /// with its own points and offset. The per-source duties are combined by
  /// <see cref="Combine"/> (the highest by default), a duty offset is added,
  /// and <see cref="RampUpSeconds"/> / <see cref="RampDownSeconds"/> limit how
  /// fast the commanded duty may change. A curve with one source and no
  /// options is exactly the single-source curve of earlier versions and
  /// serializes to the same text.
  /// </summary>
  public sealed class FanCurve {

    public const float DefaultHysteresis = 3f;

    /// <summary>The most sources one curve may follow.</summary>
    public const int MaxSources = 8;

    /// <summary>Largest duty offset either way, in percent.</summary>
    public const float MaxDutyOffset = 30;

    /// <summary>
    /// Longest ramp-up time: a slower rise would delay cooling a part that is
    /// heating up. The run-away rule and the sensor-loss fail-safe never wait
    /// for the ramp.
    /// </summary>
    public const float MaxRampUpSeconds = 30;

    /// <summary>Longest ramp-down time.</summary>
    public const float MaxRampDownSeconds = 120;

    private readonly FanCurveSource[] sources;

    public FanCurve(string sourceSensorIdentifier,
      IEnumerable<FanCurvePoint> points, float hysteresis = DefaultHysteresis)
      : this(new[] { new FanCurveSource(sourceSensorIdentifier, points) }, hysteresis) {
    }

    /// <param name="sources">One or more sources; the first is the primary one shown by single-source views.</param>
    /// <param name="hysteresis">See <see cref="Hysteresis"/>.</param>
    /// <param name="combine">How the per-source duties become one.</param>
    /// <param name="dutyOffset">Percent added to the combined duty (may be negative).</param>
    /// <param name="rampUpSeconds">Seconds a rise from 0 to 100 % takes at the fastest; 0 is immediate.</param>
    /// <param name="rampDownSeconds">Seconds a fall from 100 to 0 % takes at the fastest; 0 is immediate.</param>
    public FanCurve(IEnumerable<FanCurveSource> sources, float hysteresis = DefaultHysteresis,
      FanCurveCombine combine = FanCurveCombine.Max, float dutyOffset = 0,
      float rampUpSeconds = 0, float rampDownSeconds = 0) {
      if (sources == null)
        throw new ArgumentNullException(nameof(sources));
      if (!float.IsFinite(hysteresis) || hysteresis < 0)
        throw new ArgumentOutOfRangeException(nameof(hysteresis),
          "Hysteresis must be a non-negative number.");
      if (!Enum.IsDefined(typeof(FanCurveCombine), combine))
        throw new ArgumentOutOfRangeException(nameof(combine));
      if (!float.IsFinite(dutyOffset))
        throw new ArgumentOutOfRangeException(nameof(dutyOffset));
      if (!float.IsFinite(rampUpSeconds) || rampUpSeconds < 0)
        throw new ArgumentOutOfRangeException(nameof(rampUpSeconds));
      if (!float.IsFinite(rampDownSeconds) || rampDownSeconds < 0)
        throw new ArgumentOutOfRangeException(nameof(rampDownSeconds));

      FanCurveSource[] list = sources.ToArray();
      if (list.Length == 0)
        throw new ArgumentException("A source sensor is required.", nameof(sources));
      if (list.Length > MaxSources)
        throw new ArgumentException("A curve follows at most " +
          MaxSources.ToString(CultureInfo.InvariantCulture) + " sources.", nameof(sources));
      HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
      foreach (FanCurveSource source in list) {
        if (source == null)
          throw new ArgumentNullException(nameof(sources));
        if (!seen.Add(source.Identifier))
          throw new ArgumentException("Each source may appear only once.", nameof(sources));
      }

      this.sources = list;
      Hysteresis = hysteresis;
      Combine = combine;
      DutyOffset = Math.Clamp(dutyOffset, -MaxDutyOffset, MaxDutyOffset);
      RampUpSeconds = Math.Min(rampUpSeconds, MaxRampUpSeconds);
      RampDownSeconds = Math.Min(rampDownSeconds, MaxRampDownSeconds);
    }

    /// <summary>Identifier of the (primary) temperature sensor that drives the curve.</summary>
    public string SourceSensorIdentifier {
      get { return sources[0].Identifier; }
    }

    /// <summary>The primary source's points, in ascending temperature order.</summary>
    public IReadOnlyList<FanCurvePoint> Points {
      get { return sources[0].Points; }
    }

    /// <summary>Every source, the primary one first.</summary>
    public IReadOnlyList<FanCurveSource> Sources {
      get { return sources; }
    }

    /// <summary>True when the curve follows more than one temperature.</summary>
    public bool IsMultiSource {
      get { return sources.Length > 1; }
    }

    /// <summary>
    /// How many degrees a temperature must fall below the one that set the
    /// current duty before the duty is lowered. See <see cref="FanCurveState"/>.
    /// Applies to every source.
    /// </summary>
    public float Hysteresis { get; }

    public FanCurveCombine Combine { get; }

    /// <summary>Percent added to the combined duty before the fan's limits.</summary>
    public float DutyOffset { get; }

    public float RampUpSeconds { get; }

    public float RampDownSeconds { get; }

    /// <summary>True when only the plain single-source settings are used.</summary>
    public bool IsSimple {
      get {
        return sources.Length == 1 && sources[0].Offset == 0 && sources[0].Weight == 1 &&
          Combine == FanCurveCombine.Max && DutyOffset == 0 && RampUpSeconds == 0 && RampDownSeconds == 0;
      }
    }

    /// <summary>The primary source's duty at <paramref name="temperature"/> (its offset applied).</summary>
    public float Evaluate(float temperature) {
      return sources[0].Evaluate(temperature);
    }

    /// <summary>
    /// The combined duty for one temperature per source (in <see cref="Sources"/>
    /// order; null or not a number for a source without a reading), without
    /// hysteresis or ramps. Sources without a reading are left out; with none
    /// at all the result is 100 %, failing towards cooling.
    /// </summary>
    public float EvaluateCombined(IReadOnlyList<float?> temperatures) {
      if (temperatures == null)
        throw new ArgumentNullException(nameof(temperatures));
      float?[] duties = new float?[sources.Length];
      for (int i = 0; i < sources.Length; i++) {
        float? t = i < temperatures.Count ? temperatures[i] : null;
        if (t.HasValue && float.IsFinite(t.Value))
          duties[i] = sources[i].Evaluate(t.Value);
      }
      return CombineDuties(duties) ?? 100f;
    }

    /// <summary>
    /// Combines per-source duties (null for a source left out) and adds the
    /// duty offset. Null when every source is left out.
    /// </summary>
    public float? CombineDuties(IReadOnlyList<float?> duties) {
      if (duties == null)
        throw new ArgumentNullException(nameof(duties));
      double max = double.NegativeInfinity, sum = 0, weighted = 0, weights = 0;
      int count = 0;
      for (int i = 0; i < sources.Length && i < duties.Count; i++) {
        float? d = duties[i];
        if (!d.HasValue || !float.IsFinite(d.Value))
          continue;
        count++;
        max = Math.Max(max, d.Value);
        sum += d.Value;
        weighted += d.Value * sources[i].Weight;
        weights += sources[i].Weight;
      }
      if (count == 0)
        return null;
      double combined;
      switch (Combine) {
        case FanCurveCombine.Average:
          combined = sum / count;
          break;
        case FanCurveCombine.Weighted:
          combined = weights > 0 ? weighted / weights : sum / count;
          break;
        default:
          combined = max;
          break;
      }
      return (float)Math.Clamp(combined + DutyOffset, 0, 100);
    }

    /// <summary>
    /// <paramref name="target"/> limited by the ramp rates, coming from
    /// <paramref name="previous"/> over <paramref name="seconds"/>.
    /// </summary>
    public float Ramp(float previous, float target, double seconds) {
      if (!float.IsFinite(previous) || !float.IsFinite(target) || !(seconds > 0))
        return target;
      if (target > previous && RampUpSeconds > 0) {
        float step = (float)(100.0 / RampUpSeconds * seconds);
        return Math.Min(target, previous + step);
      }
      if (target < previous && RampDownSeconds > 0) {
        float step = (float)(100.0 / RampDownSeconds * seconds);
        return Math.Max(target, previous - step);
      }
      return target;
    }

    /// <summary>A copy with some settings changed.</summary>
    public FanCurve With(IEnumerable<FanCurveSource>? sources = null, float? hysteresis = null,
      FanCurveCombine? combine = null, float? dutyOffset = null, float? rampUpSeconds = null,
      float? rampDownSeconds = null) {
      return new FanCurve(sources ?? this.sources, hysteresis ?? Hysteresis, combine ?? Combine,
        dutyOffset ?? DutyOffset, rampUpSeconds ?? RampUpSeconds, rampDownSeconds ?? RampDownSeconds);
    }

    private static string Number(float value) {
      return value.ToString("R", CultureInfo.InvariantCulture);
    }

    private static string PointText(IReadOnlyList<FanCurvePoint> points) {
      return string.Join(",", points.Select(p => Number(p.Temperature) + ":" + Number(p.Duty)));
    }

    /// <summary>
    /// A settings string such as
    /// "source=/intelcpu/0/temperature/8;hysteresis=3;points=30:30,70:80".
    /// Always culture-invariant, so a settings file survives a locale change.
    /// Options and further sources are added as keys that earlier versions
    /// ignore ("offset", "weight", "combine", "dutyOffset", "rampUp",
    /// "rampDown", then "source2", "points2", "offset2", "weight2" and so on),
    /// and only when they are used, so a simple curve's text is unchanged. An
    /// earlier version reading a multi-source curve follows its primary source.
    /// </summary>
    public string Serialize() {
      StringBuilder text = new StringBuilder();
      text.Append("source=").Append(sources[0].Identifier)
        .Append(";hysteresis=").Append(Number(Hysteresis))
        .Append(";points=").Append(PointText(sources[0].Points));
      AppendSourceOptions(text, sources[0], "");
      if (Combine != FanCurveCombine.Max)
        text.Append(";combine=").Append(Combine.ToString().ToLowerInvariant());
      if (DutyOffset != 0)
        text.Append(";dutyOffset=").Append(Number(DutyOffset));
      if (RampUpSeconds != 0)
        text.Append(";rampUp=").Append(Number(RampUpSeconds));
      if (RampDownSeconds != 0)
        text.Append(";rampDown=").Append(Number(RampDownSeconds));
      for (int i = 1; i < sources.Length; i++) {
        string n = (i + 1).ToString(CultureInfo.InvariantCulture);
        text.Append(";source").Append(n).Append('=').Append(sources[i].Identifier)
          .Append(";points").Append(n).Append('=').Append(PointText(sources[i].Points));
        AppendSourceOptions(text, sources[i], n);
      }
      return text.ToString();
    }

    private static void AppendSourceOptions(StringBuilder text, FanCurveSource source, string suffix) {
      if (source.Offset != 0)
        text.Append(";offset").Append(suffix).Append('=').Append(Number(source.Offset));
      if (source.Weight != 1)
        text.Append(";weight").Append(suffix).Append('=').Append(Number(source.Weight));
    }

    private static bool TryParsePoints(string text, out List<FanCurvePoint> parsed) {
      parsed = new List<FanCurvePoint>();
      foreach (string pair in text.Split(',')) {
        string[] values = pair.Split(':');
        if (values.Length != 2 ||
          !float.TryParse(values[0], NumberStyles.Float,
            CultureInfo.InvariantCulture, out float temperature) ||
          !float.TryParse(values[1], NumberStyles.Float,
            CultureInfo.InvariantCulture, out float duty))
          return false;
        parsed.Add(new FanCurvePoint(temperature, duty));
      }
      return true;
    }

    private static bool TryNumber(string value, out float number) {
      return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number) &&
        float.IsFinite(number);
    }

    private struct ParsedSource {
      public string? Source;
      public string? Points;
      public float Offset;
      public float Weight;
    }

    public static bool TryParse(string? text, out FanCurve? curve) {
      curve = null;
      if (string.IsNullOrWhiteSpace(text))
        return false;

      float hysteresis = DefaultHysteresis;
      float dutyOffset = 0, rampUp = 0, rampDown = 0;
      FanCurveCombine combine = FanCurveCombine.Max;
      // Index 1 is the primary source ("source", "points", ...), 2.. the others.
      SortedDictionary<int, ParsedSource> found = new SortedDictionary<int, ParsedSource>();

      foreach (string part in text.Split(';')) {
        int separator = part.IndexOf('=');
        if (separator <= 0)
          return false;
        string key = part.Substring(0, separator).Trim();
        string value = part.Substring(separator + 1).Trim();
        switch (key) {
          case "hysteresis":
            if (!float.TryParse(value, NumberStyles.Float,
              CultureInfo.InvariantCulture, out hysteresis))
              return false;
            continue;
          case "combine":
            if (!Enum.TryParse(value, true, out combine) ||
              !Enum.IsDefined(typeof(FanCurveCombine), combine))
              return false;
            continue;
          case "dutyOffset":
            if (!TryNumber(value, out dutyOffset))
              return false;
            continue;
          case "rampUp":
            if (!TryNumber(value, out rampUp) || rampUp < 0)
              return false;
            continue;
          case "rampDown":
            if (!TryNumber(value, out rampDown) || rampDown < 0)
              return false;
            continue;
        }

        string name = key.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        if (name != "source" && name != "points" && name != "offset" && name != "weight")
          continue;   // a key of a newer version
        int index = 1;
        if (name.Length < key.Length && (!int.TryParse(key.Substring(name.Length), NumberStyles.None,
          CultureInfo.InvariantCulture, out index) || index < 2 || index > MaxSources))
          continue;
        if (!found.TryGetValue(index, out ParsedSource entry))
          entry.Weight = 1;
        switch (name) {
          case "source":
            entry.Source = value;
            break;
          case "points":
            entry.Points = value;
            break;
          case "offset":
            if (!TryNumber(value, out entry.Offset))
              return false;
            break;
          default:
            if (!TryNumber(value, out entry.Weight))
              return false;
            break;
        }
        found[index] = entry;
      }

      if (!found.TryGetValue(1, out ParsedSource primary) || primary.Source == null || primary.Points == null)
        return false;

      try {
        List<FanCurveSource> list = new List<FanCurveSource>();
        foreach (KeyValuePair<int, ParsedSource> pair in found) {
          ParsedSource entry = pair.Value;
          if (entry.Source == null || entry.Points == null)
            continue;   // an incomplete extra source is left out
          if (!TryParsePoints(entry.Points, out List<FanCurvePoint> points))
            return false;
          list.Add(new FanCurveSource(entry.Source, points, entry.Offset, entry.Weight));
        }
        curve = new FanCurve(list, hysteresis, combine, dutyOffset, rampUp, rampDown);
        return true;
      } catch (ArgumentException) {
        return false;
      }
    }
  }

  /// <summary>
  /// Applies a curve with hysteresis. A rising temperature takes effect
  /// immediately; a falling one only lowers the duty once it has dropped
  /// <see cref="FanCurve.Hysteresis"/> degrees below the temperature that set
  /// the current duty. Without this, a temperature hovering around a curve point
  /// makes the fan audibly hunt up and down.
  /// </summary>
  public sealed class FanCurveState {

    private float governingTemperature;
    private float duty;
    private bool hasValue;

    public float Next(FanCurve curve, float temperature) {
      return Next(curve.Sources[0], curve.Hysteresis, temperature);
    }

    /// <summary>The same for one source of a multi-source curve.</summary>
    public float Next(FanCurveSource source, float hysteresis, float temperature) {
      if (!hasValue || temperature >= governingTemperature ||
        temperature <= governingTemperature - hysteresis) {
        governingTemperature = temperature;
        duty = source.Evaluate(temperature);
        hasValue = true;
      }
      return duty;
    }

    /// <summary>True once a duty has been set and not reset since.</summary>
    public bool HasValue {
      get { return hasValue; }
    }

    /// <summary>The duty last set (meaningful when <see cref="HasValue"/>).</summary>
    public float Duty {
      get { return duty; }
    }

    public void Reset() {
      hasValue = false;
    }
  }
}
