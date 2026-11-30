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

  /// <summary>What one duty step of the curve tuner measured.</summary>
  public sealed class ThermalObservation {

    public ThermalObservation(float duty, float? rpm, float steadyTemperature, float? powerWatts,
      bool settled, double seconds, float lastTemperature, bool isBaseline = false) {
      Duty = duty;
      Rpm = rpm;
      SteadyTemperature = steadyTemperature;
      PowerWatts = powerWatts;
      Settled = settled;
      Seconds = seconds;
      LastTemperature = lastTemperature;
      IsBaseline = isBaseline;
    }

    /// <summary>The duty the fan ran at, in percent.</summary>
    public float Duty { get; }

    /// <summary>The fan speed over the end of the step, or null without a speed sensor.</summary>
    public float? Rpm { get; }

    /// <summary>
    /// The temperature the step settled at, or, when it had not settled, the
    /// one a first-order fit of the step says it was heading to.
    /// </summary>
    public float SteadyTemperature { get; }

    /// <summary>The temperature last read in the step.</summary>
    public float LastTemperature { get; }

    /// <summary>The mean package power over the end of the step, when a power sensor exists.</summary>
    public float? PowerWatts { get; }

    /// <summary>True when the temperature had settled; false when <see cref="SteadyTemperature"/> is a fit.</summary>
    public bool Settled { get; }

    /// <summary>How long the step lasted.</summary>
    public double Seconds { get; }

    /// <summary>The user's own setting, measured before the tuner took the fan.</summary>
    public bool IsBaseline { get; }
  }

  /// <summary>
  /// Fan speed against duty, from what the tuner measured, as a share of the
  /// speed at full duty: the airflow a duty gives. Without speed readings the
  /// duty itself stands in (a rough guess, and said so).
  /// </summary>
  public sealed class FanAirflowMap {

    /// <summary>No duty counts as giving less airflow than this, so 1/airflow stays finite.</summary>
    public const double MinimumAirflow = 0.05;

    private readonly (double Duty, double Rpm)[] table;
    private readonly double fullRpm;

    public FanAirflowMap(IEnumerable<(float Duty, float? Rpm)> points) {
      if (points == null)
        throw new ArgumentNullException(nameof(points));
      List<(double Duty, double Rpm)> list = new List<(double, double)>();
      foreach ((float duty, float? rpm) in points) {
        if (rpm.HasValue && float.IsFinite(rpm.Value) && rpm.Value > 0 && float.IsFinite(duty))
          list.Add((duty, rpm.Value));
      }
      // One value per duty (the mean), in duty order, never falling.
      table = list.GroupBy(p => Math.Round(p.Duty, 1))
        .Select(g => (Duty: g.Key, Rpm: g.Average(p => p.Rpm)))
        .OrderBy(p => p.Duty).ToArray();
      for (int i = 1; i < table.Length; i++) {
        if (table[i].Rpm < table[i - 1].Rpm)
          table[i] = (table[i].Duty, table[i - 1].Rpm);
      }
      HasSpeed = table.Length >= 2 && table[table.Length - 1].Duty > table[0].Duty;
      fullRpm = HasSpeed ? RpmAtCore(100) : 0;
      if (!(fullRpm > 0))
        HasSpeed = false;
    }

    /// <summary>True when the map comes from speed readings at two or more duties.</summary>
    public bool HasSpeed { get; }

    private double RpmAtCore(double duty) {
      if (duty <= table[0].Duty) {
        // Below the lowest measured duty: extend the first segment.
        if (table.Length < 2)
          return table[0].Rpm;
        double slope = (table[1].Rpm - table[0].Rpm) / Math.Max(1e-6, table[1].Duty - table[0].Duty);
        return Math.Max(0, table[0].Rpm + slope * (duty - table[0].Duty));
      }
      for (int i = 1; i < table.Length; i++) {
        if (duty <= table[i].Duty) {
          double f = (duty - table[i - 1].Duty) / (table[i].Duty - table[i - 1].Duty);
          return table[i - 1].Rpm + (table[i].Rpm - table[i - 1].Rpm) * f;
        }
      }
      int n = table.Length - 1;
      if (n < 1)
        return table[n].Rpm;
      double top = (table[n].Rpm - table[n - 1].Rpm) / Math.Max(1e-6, table[n].Duty - table[n - 1].Duty);
      return table[n].Rpm + Math.Max(0, top) * (duty - table[n].Duty);
    }

    /// <summary>The speed expected at <paramref name="duty"/>, or null without speed readings.</summary>
    public float? RpmAt(float duty) {
      return HasSpeed ? (float)RpmAtCore(Math.Clamp(duty, 0, 100)) : null;
    }

    /// <summary>The airflow at <paramref name="duty"/> as a share of full duty's.</summary>
    public double AirflowAt(float duty) {
      double share = HasSpeed ? RpmAtCore(Math.Clamp(duty, 0, 100)) / fullRpm : Math.Clamp(duty, 0, 100) / 100.0;
      return Math.Max(MinimumAirflow, share);
    }

    /// <summary>The airflow a measured speed means.</summary>
    public double AirflowForRpm(float rpm) {
      return HasSpeed ? Math.Max(MinimumAirflow, rpm / fullRpm) : MinimumAirflow;
    }
  }

  /// <summary>
  /// A thermal model the curve tuner fits to its steps and plans with. It is
  /// pluggable so a better model can replace the default without touching the
  /// tuner.
  /// </summary>
  public interface IThermalModel {

    /// <summary>A short name for the result page.</summary>
    string Name { get; }

    /// <summary>
    /// Fits the model to what a run measured. False, with a reason, when the
    /// data cannot carry the model. A true result may still carry a remark.
    /// </summary>
    bool Fit(ThermalFitData data, out string? problem);

    /// <summary>The settled temperature at <paramref name="airflow"/> and <paramref name="powerWatts"/> (null: the measured load).</summary>
    double PredictSteady(double airflow, double? powerWatts);

    /// <summary>Root mean square difference between the fit and the observations, in °C.</summary>
    double RmsError { get; }

    /// <summary>
    /// The part of the thermal resistance that depends on the fan, in K/W,
    /// at <paramref name="airflow"/>; null without a power reading.
    /// </summary>
    double? FanResistance(double airflow);
  }

  /// <summary>One reading of a run, for models that use the whole time series.</summary>
  public readonly struct ThermalSample {
    public ThermalSample(double seconds, double temperature, double airflow, double? powerWatts) {
      Seconds = seconds;
      Temperature = temperature;
      Airflow = airflow;
      PowerWatts = powerWatts;
    }

    public double Seconds { get; }
    public double Temperature { get; }
    /// <summary>A share of full duty's airflow.</summary>
    public double Airflow { get; }
    public double? PowerWatts { get; }
  }

  /// <summary>What a run measured: its steps and every reading.</summary>
  public sealed class ThermalFitData {

    public ThermalFitData(IReadOnlyList<ThermalObservation> observations,
      Func<ThermalObservation, double> airflow, IReadOnlyList<ThermalSample>? samples = null) {
      Observations = observations ?? throw new ArgumentNullException(nameof(observations));
      Airflow = airflow ?? throw new ArgumentNullException(nameof(airflow));
      Samples = samples ?? Array.Empty<ThermalSample>();
    }

    /// <summary>The steps (and the baseline, when its airflow is known).</summary>
    public IReadOnlyList<ThermalObservation> Observations { get; }

    /// <summary>Each observation's airflow.</summary>
    public Func<ThermalObservation, double> Airflow { get; }

    /// <summary>Every reading, in time order (may be empty).</summary>
    public IReadOnlyList<ThermalSample> Samples { get; }
  }

  /// <summary>
  /// The steady-state model: the settled temperature is
  /// <c>T = c + b · (P / P̄) / airflow</c>. Physically, the cooler's thermal
  /// resistance is <c>R = R0 + k / airflow</c> (the fin-to-air part falls as the
  /// air moves faster), so <c>T = T_ambient + P·R0 + P·k / airflow</c>; the fit
  /// cannot separate the ambient from <c>P·R0</c>, so both live in <c>c</c>,
  /// and <c>b = P̄·k</c>. When a power reading exists, each step's power
  /// scales its fan-dependent part, which absorbs a load that wanders a
  /// little (the user's own load).
  /// </summary>
  public sealed class ResistanceThermalModel : IThermalModel {

    private double c, b, meanPower;
    private bool hasPower;

    public string Name {
      get { return Tr("Thermal resistance R = R0 + k / airflow"); }
    }

    public double RmsError { get; private set; }

    /// <summary>The fitted constant part, in °C.</summary>
    public double Constant {
      get { return c; }
    }

    /// <summary>The fitted fan-dependent part at full airflow, in °C.</summary>
    public double FanPart {
      get { return b; }
    }

    public bool Fit(ThermalFitData data, out string? problem) {
      if (data == null)
        throw new ArgumentNullException(nameof(data));
      return Fit(data.Observations, data.Airflow, out problem);
    }

    /// <summary>Fits the steps' settled (or estimated) temperatures.</summary>
    public bool Fit(IReadOnlyList<ThermalObservation> observations, Func<ThermalObservation, double> airflow,
      out string? problem) {
      problem = null;
      if (observations == null || airflow == null)
        throw new ArgumentNullException(observations == null ? nameof(observations) : nameof(airflow));
      List<ThermalObservation> usable = observations.Where(o => float.IsFinite(o.SteadyTemperature)).ToList();
      if (usable.Count < 2) {
        problem = Tr("At least two steps are needed to tell how the temperature depends on the fan speed.");
        return false;
      }
      hasPower = usable.All(o => o.PowerWatts.HasValue && o.PowerWatts.Value > 1);
      meanPower = hasPower ? usable.Average(o => o.PowerWatts!.Value) : 0;

      // Weighted least squares: a fitted (not settled) step counts half.
      double sw = 0, sx = 0, sy = 0, sxx = 0, sxy = 0;
      double[] xs = new double[usable.Count];
      for (int i = 0; i < usable.Count; i++) {
        ThermalObservation o = usable[i];
        double x = 1.0 / Math.Max(FanAirflowMap.MinimumAirflow, airflow(o));
        if (hasPower)
          x *= o.PowerWatts!.Value / meanPower;
        xs[i] = x;
        double w = o.Settled ? 1 : 0.5;
        double y = o.SteadyTemperature;
        sw += w;
        sx += w * x;
        sy += w * y;
        sxx += w * x * x;
        sxy += w * x * y;
      }
      double det = sw * sxx - sx * sx;
      if (Math.Abs(det) < 1e-9 * Math.Max(1, sw * sxx)) {
        problem = Tr("The steps ran the fan at too similar speeds to tell their effect apart.");
        return false;
      }
      b = (sw * sxy - sx * sy) / det;
      c = (sy - b * sx) / sw;
      if (b < 0) {
        // Hotter with more air: noise or a load that changed. The fan then
        // does not measurably matter; say so rather than invent a slope.
        b = 0;
        c = sy / sw;
        problem = Tr("The temperature did not measurably fall at higher fan speeds.");
      }
      double se = 0;
      for (int i = 0; i < usable.Count; i++) {
        double e = c + b * xs[i] - usable[i].SteadyTemperature;
        se += e * e;
      }
      RmsError = Math.Sqrt(se / usable.Count);
      return true;
    }

    public double PredictSteady(double airflow, double? powerWatts) {
      double scale = hasPower && powerWatts.HasValue && meanPower > 0 ? powerWatts.Value / meanPower : 1;
      return c + b * scale / Math.Max(FanAirflowMap.MinimumAirflow, airflow);
    }

    public double? FanResistance(double airflow) {
      if (!hasPower || meanPower <= 0)
        return null;
      return b / meanPower / Math.Max(FanAirflowMap.MinimumAirflow, airflow);
    }
  }

  /// <summary>
  /// Fits <c>T(t) = T∞ + (T0 − T∞) · e^(−t/τ)</c> to the samples of one step,
  /// to know where the temperature is heading before it gets there. τ is
  /// searched on a grid; for each τ the two other parameters are a linear
  /// least-squares fit, so the fit cannot diverge.
  /// </summary>
  public static class FirstOrderFit {

    public readonly struct Result {
      public Result(double steady, double tau, double rms) {
        Steady = steady;
        Tau = tau;
        Rms = rms;
      }

      /// <summary>T∞, the temperature the step is heading to.</summary>
      public double Steady { get; }

      /// <summary>τ in seconds.</summary>
      public double Tau { get; }

      /// <summary>Root mean square residual in °C.</summary>
      public double Rms { get; }
    }

    /// <summary>Null with fewer than five samples.</summary>
    public static Result? Fit(IReadOnlyList<double> seconds, IReadOnlyList<double> temperatures) {
      if (seconds == null || temperatures == null)
        throw new ArgumentNullException(seconds == null ? nameof(seconds) : nameof(temperatures));
      int n = Math.Min(seconds.Count, temperatures.Count);
      if (n < 5)
        return null;
      double t0 = seconds[0];
      double span = Math.Max(1, seconds[n - 1] - t0);
      Result? best = null;
      // τ from 3 s to 20 times the window, 48 steps on a log scale.
      double low = 3, high = Math.Max(30, span * 20);
      for (int k = 0; k < 48; k++) {
        double tau = low * Math.Pow(high / low, k / 47.0);
        double s1 = 0, se = 0, see = 0, sy = 0, sey = 0;
        for (int i = 0; i < n; i++) {
          double e = Math.Exp(-(seconds[i] - t0) / tau);
          double y = temperatures[i];
          s1 += 1;
          se += e;
          see += e * e;
          sy += y;
          sey += e * y;
        }
        double det = s1 * see - se * se;
        if (Math.Abs(det) < 1e-12)
          continue;
        double a = (s1 * sey - se * sy) / det;   // T0 − T∞
        double steady = (sy - a * se) / s1;
        double rss = 0;
        for (int i = 0; i < n; i++) {
          double r = steady + a * Math.Exp(-(seconds[i] - t0) / tau) - temperatures[i];
          rss += r * r;
        }
        double rms = Math.Sqrt(rss / n);
        if (best == null || rms < best.Value.Rms - 1e-9)
          best = new Result(steady, tau, rms);
      }
      return best;
    }
  }
}
