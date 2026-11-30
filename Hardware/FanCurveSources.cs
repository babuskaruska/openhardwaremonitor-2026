/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenHardwareMonitor.Hardware {

  /// <summary>How the duties of a multi-source curve's sources become one.</summary>
  public enum FanCurveCombine {
    /// <summary>The highest per-source duty: every part gets at least the cooling its own curve asks for.</summary>
    Max,
    /// <summary>The mean of the per-source duties.</summary>
    Average,
    /// <summary>The mean weighted by each source's <see cref="FanCurveSource.Weight"/>.</summary>
    Weighted
  }

  /// <summary>
  /// One temperature a curve follows: the sensor, its own points, an offset
  /// added to the reading before the points are looked up, and a weight for
  /// <see cref="FanCurveCombine.Weighted"/>.
  /// </summary>
  public sealed class FanCurveSource {

    /// <summary>Largest temperature offset either way, in °C.</summary>
    public const float MaxOffset = 30;

    /// <summary>Largest weight.</summary>
    public const float MaxWeight = 10;

    private readonly FanCurvePoint[] points;

    public FanCurveSource(string identifier, IEnumerable<FanCurvePoint> points,
      float offset = 0, float weight = 1) {
      if (string.IsNullOrWhiteSpace(identifier))
        throw new ArgumentException("A source sensor is required.", nameof(identifier));
      if (points == null)
        throw new ArgumentNullException(nameof(points));
      if (!float.IsFinite(offset))
        throw new ArgumentOutOfRangeException(nameof(offset));
      if (!float.IsFinite(weight) || weight < 0)
        throw new ArgumentOutOfRangeException(nameof(weight), "A weight must be a non-negative number.");

      List<FanCurvePoint> sorted = new List<FanCurvePoint>();
      foreach (FanCurvePoint point in points) {
        if (!float.IsFinite(point.Temperature) || !float.IsFinite(point.Duty))
          throw new ArgumentException("Curve points must be finite numbers.", nameof(points));
        sorted.Add(new FanCurvePoint(point.Temperature, Math.Clamp(point.Duty, 0f, 100f)));
      }
      if (sorted.Count < 2)
        throw new ArgumentException("A curve needs at least two points.", nameof(points));
      sorted.Sort((a, b) => a.Temperature.CompareTo(b.Temperature));
      for (int i = 1; i < sorted.Count; i++) {
        if (sorted[i].Temperature == sorted[i - 1].Temperature)
          throw new ArgumentException("Each temperature may appear only once.", nameof(points));
      }

      Identifier = identifier.Trim();
      this.points = sorted.ToArray();
      Offset = Math.Clamp(offset, -MaxOffset, MaxOffset);
      Weight = Math.Min(weight, MaxWeight);
    }

    /// <summary>Identifier of the temperature sensor.</summary>
    public string Identifier { get; }

    /// <summary>Points in ascending temperature order.</summary>
    public IReadOnlyList<FanCurvePoint> Points {
      get { return points; }
    }

    /// <summary>Degrees added to the reading before the points are looked up.</summary>
    public float Offset { get; }

    /// <summary>The source's share in <see cref="FanCurveCombine.Weighted"/>.</summary>
    public float Weight { get; }

    /// <summary>The duty at the reading <paramref name="temperature"/>, the offset applied.</summary>
    public float Evaluate(float temperature) {
      // An unreadable temperature is treated as hot. The controller never
      // passes one, but a curve should fail towards cooling, not silence.
      if (float.IsNaN(temperature))
        return points[points.Length - 1].Duty;
      temperature += Offset;

      if (temperature <= points[0].Temperature)
        return points[0].Duty;

      for (int i = 1; i < points.Length; i++) {
        if (temperature <= points[i].Temperature) {
          FanCurvePoint low = points[i - 1];
          FanCurvePoint high = points[i];
          float fraction = (temperature - low.Temperature) /
            (high.Temperature - low.Temperature);
          return low.Duty + (high.Duty - low.Duty) * fraction;
        }
      }

      return points[points.Length - 1].Duty;
    }

    /// <summary>A copy with other settings.</summary>
    public FanCurveSource With(string? identifier = null, IEnumerable<FanCurvePoint>? points = null,
      float? offset = null, float? weight = null) {
      return new FanCurveSource(identifier ?? Identifier, points ?? this.points,
        offset ?? Offset, weight ?? Weight);
    }
  }

  /// <summary>
  /// Runs one multi-source curve over time: hysteresis per source, the
  /// combination, the duty offset and the ramp rates. Sources the caller
  /// marks as dropped are left out; a source that misses a reading but is
  /// not dropped yet keeps the duty it last asked for, so a short gap in the
  /// hottest sensor does not lower the fan.
  /// </summary>
  public sealed class FanCurveRuntime {

    private FanCurveState[] states = Array.Empty<FanCurveState>();
    // Reused every update: the controller runs this once a second per curve.
    private float?[] duties = Array.Empty<float?>();
    private float? output;
    private double outputSeconds;

    /// <summary>
    /// The duty for this update, or null when no source reports (the
    /// caller's fail-safe applies).
    ///
    /// <para>Sources that report are combined. A source that is missing -
    /// for a gap, or lost for good and left out - is not combined, but the
    /// duty it last asked for is a floor: the result never goes below it
    /// while the source is missing (the ramp-up rate does not delay that),
    /// and still rises with the sources that report.</para>
    /// </summary>
    /// <param name="temperatures">One reading per source, null or not a number when missing.</param>
    /// <param name="dropped">Per source: true when it is lost and left out. A dropped source keeps its floor too; kept for the callers' bookkeeping.</param>
    /// <param name="nowSeconds">A monotonic time in seconds, for the ramp rates.</param>
    public float? Next(FanCurve curve, IReadOnlyList<float?> temperatures, IReadOnlyList<bool>? dropped,
      double nowSeconds) {
      if (curve == null)
        throw new ArgumentNullException(nameof(curve));
      if (temperatures == null)
        throw new ArgumentNullException(nameof(temperatures));
      int count = curve.Sources.Count;
      if (states.Length != count) {
        states = Enumerable.Range(0, count).Select(_ => new FanCurveState()).ToArray();
        duties = new float?[count];
        output = null;
      }

      float floor = float.NegativeInfinity;
      for (int i = 0; i < count; i++) {
        duties[i] = null;
        float? t = i < temperatures.Count ? temperatures[i] : null;
        if (t.HasValue && float.IsFinite(t.Value))
          duties[i] = states[i].Next(curve.Sources[i], curve.Hysteresis, t.Value);
        else if (states[i].HasValue)
          floor = Math.Max(floor, states[i].Duty);
      }

      float? combined = curve.CombineDuties(duties);
      if (!combined.HasValue)
        return null;
      float result = output.HasValue
        ? curve.Ramp(output.Value, combined.Value, nowSeconds - outputSeconds)
        : combined.Value;
      // The floor is the lost source's duty as Max would combine it (with the duty offset).
      if (float.IsFinite(floor))
        result = Math.Max(result, Math.Clamp(floor + curve.DutyOffset, 0, 100));
      output = result;
      outputSeconds = nowSeconds;
      return result;
    }

    /// <summary>Forgets every source's state and the ramp, so the next update takes effect at once.</summary>
    public void Reset() {
      foreach (FanCurveState state in states)
        state.Reset();
      output = null;
    }
  }
}
