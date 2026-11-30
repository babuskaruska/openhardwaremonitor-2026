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

  /// <summary>
  /// The tuner's default model. The same thermal resistance as
  /// <see cref="ResistanceThermalModel"/> (<c>R = R0 + k / airflow</c>), but
  /// fitted to the whole time series instead of to settled steps, so a step
  /// does not have to settle (a liquid cooler can take ten minutes) and every
  /// reading counts:
  ///
  /// <c>dT/dt = (T_settled(airflow, P) − T) / τ</c>, with
  /// <c>T_settled = c + d·(s − 1) + b·s / airflow</c> and <c>s = P / P̄</c>.
  ///
  /// Integrated over windows of 20 s (so sensor noise averages out) this is
  /// linear in <c>c/τ, d/τ, b/τ, 1/τ</c>, a small least-squares problem that
  /// cannot diverge. The power term <c>d</c> is only fitted when the load's
  /// power actually varied; otherwise it is zero. τ is taken as one value for
  /// the run (it changes a little with the fan speed; the error this makes is
  /// in how fast the temperature moves, not where it settles).
  /// </summary>
  public sealed class DynamicResistanceThermalModel : IThermalModel {

    /// <summary>The integration window in seconds.</summary>
    public const double WindowSeconds = 20;

    private const double Stride = 10, MaxGap = 3.5;

    private double c, d, b, meanPower;
    private bool hasPower;

    public string Name {
      get { return Tr("Thermal resistance R = R0 + k / airflow, fitted to the whole run"); }
    }

    public double RmsError { get; private set; }

    /// <summary>The fitted time constant in seconds.</summary>
    public double TimeConstant { get; private set; }

    public bool Fit(ThermalFitData data, out string? problem) {
      if (data == null)
        throw new ArgumentNullException(nameof(data));
      problem = null;
      IReadOnlyList<ThermalSample> samples = data.Samples;
      if (samples.Count < 60) {
        problem = Tr("Too few readings to fit the temperature's response.");
        return false;
      }
      hasPower = samples.All(x => x.PowerWatts.HasValue && x.PowerWatts.Value > 1);
      meanPower = hasPower ? samples.Average(x => x.PowerWatts!.Value) : 0;
      double powerSpread = 0;
      if (hasPower) {
        double variance = samples.Average(x => Math.Pow(x.PowerWatts!.Value / meanPower - 1, 2));
        powerSpread = Math.Sqrt(variance);
      }
      bool fitPower = hasPower && powerSpread >= 0.03;
      int n = fitPower ? 4 : 3;

      // Windows: y = θ1·Δt + θ2·∫s/a dt − θ3·∫T dt (+ θ4·∫(s − 1) dt).
      List<double[]> rows = new List<double[]>();
      List<double> ys = new List<double>();
      int start = 0;
      while (start + 4 < samples.Count) {
        int end = start;
        bool gap = false;
        while (end + 1 < samples.Count && samples[end + 1].Seconds - samples[start].Seconds <= WindowSeconds) {
          if (samples[end + 1].Seconds - samples[end].Seconds > MaxGap) {
            gap = true;
            break;
          }
          end++;
        }
        if (!gap && end - start >= 6 && samples[end].Seconds - samples[start].Seconds >= WindowSeconds * 0.75) {
          int sa = start + 1, eb = end - 1;
          double t0 = (samples[start].Temperature + samples[sa].Temperature + samples[sa + 1].Temperature) / 3;
          double t1 = (samples[eb - 1].Temperature + samples[eb].Temperature + samples[end].Temperature) / 3;
          double dt = samples[eb].Seconds - samples[sa].Seconds;
          double ia = 0, it = 0, ip = 0;
          for (int i = sa; i < eb; i++) {
            double h = samples[i + 1].Seconds - samples[i].Seconds;
            double s0 = Scale(samples[i]), s1 = Scale(samples[i + 1]);
            ia += h * 0.5 * (s0 / Air(samples[i]) + s1 / Air(samples[i + 1]));
            it += h * 0.5 * (samples[i].Temperature + samples[i + 1].Temperature);
            ip += h * 0.5 * (s0 - 1 + s1 - 1);
          }
          double[] row = fitPower ? new[] { dt, ia, -it, ip } : new[] { dt, ia, -it };
          rows.Add(row);
          ys.Add(t1 - t0);
        }
        // Next window start: about Stride seconds later, or after the gap.
        int next = start + 1;
        while (next < samples.Count && samples[next].Seconds - samples[start].Seconds < Stride)
          next++;
        start = gap ? end + 1 : next;
      }
      if (rows.Count < 8) {
        problem = Tr("Too few continuous readings to fit the temperature's response.");
        return false;
      }

      double[]? theta = LeastSquares(rows, ys, n);
      if (theta == null || !(theta[2] > 0)) {
        problem = Tr("The temperature's response could not be fitted.");
        return false;
      }
      double tau = 1 / theta[2];
      if (tau < 3 || tau > 3000) {
        problem = Tr("The fitted response time is not plausible.");
        return false;
      }
      TimeConstant = tau;
      c = theta[0] * tau;
      b = theta[1] * tau;
      d = fitPower ? theta[3] * tau : 0;
      if (b < 0) {
        // Hotter with more air: the fan did not measurably matter.
        c += b;
        b = 0;
        problem = Tr("The temperature did not measurably fall at higher fan speeds.");
      }

      // Uncertainty: settled steps against the model; otherwise from the
      // window residuals (an error in dT/dt of e makes τ·e in the settled
      // temperature, averaged over the windows).
      List<ThermalObservation> settled = data.Observations.Where(o => o.Settled).ToList();
      if (settled.Count >= 2) {
        RmsError = Math.Sqrt(settled.Average(o => Math.Pow(
          PredictSteady(data.Airflow(o), o.PowerWatts) - o.SteadyTemperature, 2)));
      } else {
        double rss = 0;
        for (int i = 0; i < rows.Count; i++) {
          double fit = 0;
          for (int j = 0; j < n; j++)
            fit += rows[i][j] * theta[j];
          rss += Math.Pow(fit - ys[i], 2);
        }
        double perSecond = Math.Sqrt(rss / rows.Count) / WindowSeconds;
        RmsError = tau * perSecond / Math.Sqrt(rows.Count) * 2;
      }
      return true;
    }

    private double Scale(ThermalSample s) {
      return hasPower && meanPower > 0 && s.PowerWatts.HasValue ? s.PowerWatts.Value / meanPower : 1;
    }

    private static double Air(ThermalSample s) {
      return Math.Max(FanAirflowMap.MinimumAirflow, s.Airflow);
    }

    public double PredictSteady(double airflow, double? powerWatts) {
      double s = hasPower && powerWatts.HasValue && meanPower > 0 ? powerWatts.Value / meanPower : 1;
      return c + d * (s - 1) + b * s / Math.Max(FanAirflowMap.MinimumAirflow, airflow);
    }

    public double? FanResistance(double airflow) {
      if (!hasPower || meanPower <= 0)
        return null;
      return b / meanPower / Math.Max(FanAirflowMap.MinimumAirflow, airflow);
    }

    /// <summary>Normal equations with a tiny ridge, solved by elimination with pivoting.</summary>
    private static double[]? LeastSquares(List<double[]> rows, List<double> ys, int n) {
      double[,] a = new double[n, n + 1];
      for (int r = 0; r < rows.Count; r++) {
        for (int i = 0; i < n; i++) {
          for (int j = 0; j < n; j++)
            a[i, j] += rows[r][i] * rows[r][j];
          a[i, n] += rows[r][i] * ys[r];
        }
      }
      for (int i = 0; i < n; i++)
        a[i, i] += 1e-9 * Math.Max(1, a[i, i]);
      for (int col = 0; col < n; col++) {
        int pivot = col;
        for (int r = col + 1; r < n; r++)
          if (Math.Abs(a[r, col]) > Math.Abs(a[pivot, col]))
            pivot = r;
        if (Math.Abs(a[pivot, col]) < 1e-12)
          return null;
        if (pivot != col) {
          for (int j = 0; j <= n; j++) {
            double tmp = a[col, j];
            a[col, j] = a[pivot, j];
            a[pivot, j] = tmp;
          }
        }
        for (int r = 0; r < n; r++) {
          if (r == col)
            continue;
          double f = a[r, col] / a[col, col];
          for (int j = col; j <= n; j++)
            a[r, j] -= f * a[col, j];
        }
      }
      double[] x = new double[n];
      for (int i = 0; i < n; i++) {
        x[i] = a[i, n] / a[i, i];
        if (!double.IsFinite(x[i]))
          return null;
      }
      return x;
    }
  }
}
