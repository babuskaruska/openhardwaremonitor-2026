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

namespace OpenHardwareMonitor.Hardware {

  /// <summary>Where a fan setting settles under the tuner's load: measured, or predicted by the model.</summary>
  public sealed class FanTunerPrediction {

    public FanTunerPrediction(string label, float temperature, float duty, float? rpm, bool measured) {
      Label = label;
      Temperature = temperature;
      Duty = duty;
      Rpm = rpm;
      Measured = measured;
    }

    /// <summary>"Your curve", "Fixed 60 %", "Automatic", "Proposed curve".</summary>
    public string Label { get; }

    /// <summary>The settled temperature in °C.</summary>
    public float Temperature { get; }

    /// <summary>The settled duty in percent.</summary>
    public float Duty { get; }

    /// <summary>The settled fan speed, the noise proxy; null without a speed sensor.</summary>
    public float? Rpm { get; }

    /// <summary>True when it was measured, false when the model predicts it.</summary>
    public bool Measured { get; }
  }

  /// <summary>The curve the tuner proposes and why.</summary>
  public sealed class FanCurvePlan {

    public FanCurvePlan(FanCurve curve, float requiredDuty, float target, float margin,
      bool targetReachable, FanTunerPrediction after, IReadOnlyList<string> notes) {
      Curve = curve;
      RequiredDuty = requiredDuty;
      Target = target;
      Margin = margin;
      TargetReachable = targetReachable;
      After = after;
      Notes = notes;
    }

    public FanCurve Curve { get; }

    /// <summary>The lowest duty the model says holds <see cref="Target"/> minus <see cref="Margin"/>.</summary>
    public float RequiredDuty { get; }

    public float Target { get; }

    /// <summary>The margin kept below the target, in °C (the user's plus the model's uncertainty).</summary>
    public float Margin { get; }

    /// <summary>False when even full speed is predicted to miss the target at this load.</summary>
    public bool TargetReachable { get; }

    /// <summary>Where the proposed curve settles under the tuner's load.</summary>
    public FanTunerPrediction After { get; }

    public IReadOnlyList<string> Notes { get; }
  }

  /// <summary>
  /// Turns a fitted thermal model into the quietest curve that keeps a target,
  /// and predicts where any curve settles.
  ///
  /// A curve and the cooler meet where <c>T = T_settled(duty(T))</c>. That
  /// settled temperature falls as the duty rises, so if the curve gives at
  /// least the required duty at <c>target − margin</c>, the meeting point is at
  /// or below it. The proposed curve therefore runs the fan at its floor (never
  /// below the measured start duty) up to a quiet temperature, rises to the
  /// required duty at <c>target − margin</c>, and reaches full speed 10 °C above
  /// the target, so a heavier load than the tuner's still gets cooled.
  /// </summary>
  public static class FanCurvePlanner {

    /// <summary>The temperature range equilibria are searched in.</summary>
    private const float SearchLow = 0, SearchHigh = 130, SearchStep = 0.25f;

    /// <summary>
    /// The settled temperature, duty and speed of a fan following
    /// <paramref name="dutyAt"/> (duty against the tuned temperature) under the
    /// measured load. Null when the model predicts no meeting point in range
    /// (the part would run away).
    /// </summary>
    public static (float Temperature, float Duty)? Equilibrium(Func<float, float> dutyAt, IThermalModel model,
      FanAirflowMap map, double? powerWatts) {
      if (dutyAt == null || model == null || map == null)
        throw new ArgumentNullException(dutyAt == null ? nameof(dutyAt) : model == null ? nameof(model) : nameof(map));
      float previousT = SearchLow;
      double previousG = double.NaN;
      for (float t = SearchLow; t <= SearchHigh; t += SearchStep) {
        float duty = Math.Clamp(dutyAt(t), 0, 100);
        double g = model.PredictSteady(map.AirflowAt(duty), powerWatts) - t;
        if (g <= 0) {
          if (double.IsNaN(previousG))
            return (t, duty);
          // Linear interpolation between the last two temperatures.
          double f = previousG / (previousG - g);
          float te = (float)(previousT + (t - previousT) * f);
          return (te, Math.Clamp(dutyAt(te), 0, 100));
        }
        previousT = t;
        previousG = g;
      }
      return null;
    }

    /// <summary>A prediction for <paramref name="dutyAt"/> with a label; null when it runs away.</summary>
    public static FanTunerPrediction? Predict(string label, Func<float, float> dutyAt, IThermalModel model,
      FanAirflowMap map, double? powerWatts) {
      var e = Equilibrium(dutyAt, model, map, powerWatts);
      if (!e.HasValue)
        return null;
      return new FanTunerPrediction(label, e.Value.Temperature, e.Value.Duty, map.RpmAt(e.Value.Duty), false);
    }

    /// <param name="model">A fitted model.</param>
    /// <param name="map">Airflow against duty from the tuner's steps.</param>
    /// <param name="sourceIdentifier">The temperature the target applies to.</param>
    /// <param name="target">The temperature to keep, in °C.</param>
    /// <param name="userMargin">Degrees to stay below the target; the model's error is added.</param>
    /// <param name="floorDuty">The lowest duty the fan may get: at least its measured start duty.</param>
    /// <param name="maxDuty">The control's maximum.</param>
    /// <param name="idleTemperature">The temperature before the load, for the quiet end of the curve.</param>
    /// <param name="powerWatts">The load to plan for (null: as measured).</param>
    /// <param name="current">The fan's current curve: its other sources and options are kept.</param>
    public static FanCurvePlan Plan(IThermalModel model, FanAirflowMap map, string sourceIdentifier,
      float target, float userMargin, float floorDuty, float maxDuty, float? idleTemperature,
      double? powerWatts, FanCurve? current) {
      if (model == null || map == null)
        throw new ArgumentNullException(model == null ? nameof(model) : nameof(map));
      if (string.IsNullOrWhiteSpace(sourceIdentifier))
        throw new ArgumentException("A source is required.", nameof(sourceIdentifier));
      CultureInfo culture = CultureInfo.CurrentCulture;
      List<string> notes = new List<string>();
      maxDuty = Math.Clamp(maxDuty, 1, 100);
      floorDuty = Math.Clamp(floorDuty, 0, maxDuty);

      // The model's own error widens the margin: never plan to the edge of noise.
      float margin = (float)Math.Max(Math.Max(0, userMargin), Math.Ceiling(2 * model.RmsError));
      float goal = target - margin;

      float? required = null;
      for (float d = (float)Math.Ceiling(floorDuty); d <= maxDuty + 0.01f; d += 1) {
        float duty = Math.Min(d, maxDuty);
        if (model.PredictSteady(map.AirflowAt(duty), powerWatts) <= goal) {
          required = Math.Max(duty, floorDuty);
          break;
        }
      }
      bool reachable = required.HasValue;
      float requiredDuty = required ?? maxDuty;
      if (!reachable) {
        double best = model.PredictSteady(map.AirflowAt(maxDuty), powerWatts);
        notes.Add(string.Format(culture,
          Tr("Even full speed is predicted to settle at {0:0} °C under this load, above {1:0} °C. " +
          "The curve runs the fan at full speed from {2:0} °C."), best, goal, goal - 5));
      }
      if (!map.HasSpeed)
        notes.Add(Tr("No fan speed reading was available, so airflow is estimated from the duty."));

      // The quiet end: 5 °C above idle, kept well below the goal.
      float quiet = idleTemperature.HasValue && float.IsFinite(idleTemperature.Value)
        ? idleTemperature.Value + 5 : goal - 25;
      quiet = (float)Math.Floor(Math.Min(Math.Max(quiet, 25), goal - 8));

      List<FanCurvePoint> points = new List<FanCurvePoint>();
      if (!reachable) {
        points.Add(new FanCurvePoint(quiet, floorDuty));
        points.Add(new FanCurvePoint((float)Math.Round(goal - 5), maxDuty));
      } else {
        float g = (float)Math.Round(goal, 1);
        points.Add(new FanCurvePoint(quiet, floorDuty));
        points.Add(new FanCurvePoint(g, (float)Math.Ceiling(requiredDuty)));
        if (requiredDuty < maxDuty - 0.5f) {
          float mid = Math.Min(maxDuty, (float)Math.Ceiling(requiredDuty + (maxDuty - requiredDuty) * 0.5f));
          if (mid > requiredDuty + 0.5f && target + 4 > g)
            points.Add(new FanCurvePoint((float)Math.Round(target + 4, 1), mid));
          points.Add(new FanCurvePoint((float)Math.Round(target + 10, 1), maxDuty));
        }
      }

      FanCurveSource tuned = new FanCurveSource(sourceIdentifier, points);
      FanCurve curve;
      if (current != null && current.Combine == FanCurveCombine.Max) {
        // Keep the other parts the current curve follows (graphics card, drive, ...).
        List<FanCurveSource> sources = new List<FanCurveSource> { tuned };
        sources.AddRange(current.Sources.Where(s => s.Identifier != sourceIdentifier));
        curve = new FanCurve(sources.Take(FanCurve.MaxSources), current.Hysteresis, FanCurveCombine.Max,
          0, current.RampUpSeconds, current.RampDownSeconds);
        if (sources.Count > 1)
          notes.Add(Tr("The other temperatures your curve follows are kept unchanged."));
      } else {
        curve = new FanCurve(new[] { tuned }, FanCurve.DefaultHysteresis);
      }

      FanTunerPrediction after = Predict(Tr("Proposed curve"), t => tuned.Evaluate(t), model, map, powerWatts) ??
        new FanTunerPrediction(Tr("Proposed curve"), float.NaN, maxDuty, map.RpmAt(maxDuty), false);
      return new FanCurvePlan(curve, requiredDuty, target, margin, reachable, after, notes);
    }
  }
}
