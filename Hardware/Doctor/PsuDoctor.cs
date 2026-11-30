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
using OpenHardwareMonitor.Hardware.Energy;
using OpenHardwareMonitor.Hardware.Reports;

namespace OpenHardwareMonitor.Hardware.Doctor {

  /// <summary>One supply rail now: its voltage, and current and power when the power supply reports them.</summary>
  public sealed class PsuRail {
    /// <summary>"+12V".</summary>
    public string Name { get; init; } = "";
    /// <summary>12, 5 or 3.3.</summary>
    public double Nominal { get; init; }
    public double? Volts { get; init; }
    public double? Amps { get; init; }
    public double? Watts { get; init; }
    /// <summary>"Corsair HX1000i" or "Nuvoton NCT6798D (Super I/O)".</summary>
    public string Source { get; init; } = "";
    /// <summary>A Super I/O reading: scaled by the board's resistors, so only approximate.</summary>
    public bool Approximate { get; init; }

    /// <summary>The deviation from nominal in %, or NaN.</summary>
    public double DeviationPercent => Volts.HasValue ? PsuMath.Deviation(Volts.Value, Nominal) : double.NaN;

    public bool WithinTolerance => !Volts.HasValue || Math.Abs(DeviationPercent) <= PsuMath.AtxTolerancePercent;
  }

  /// <summary>What a power supply with USB telemetry (Corsair HXi/RMi/AXi, MSI Ai1300P) reports now.</summary>
  public sealed class PsuTelemetry {
    public string Name { get; init; } = "";
    /// <summary>The rating from the model name (HX1000i → 1000 W), when it has one.</summary>
    public double? RatedWatts { get; init; }
    public double? InputWatts { get; init; }
    public double? OutputWatts { get; init; }
    /// <summary>The efficiency in %, worked out or reported; null below <see cref="PsuMath.MinInputWatts"/>.</summary>
    public double? Efficiency { get; init; }
    /// <summary>True when the power supply reports its efficiency itself (MSI); false when worked out from input and output.</summary>
    public bool EfficiencyReported { get; init; }
    public double? LoadPercent { get; init; }
    public double? Temperature { get; init; }
    /// <summary>"Case", "VRM".</summary>
    public string? TemperatureName { get; init; }
    public double? FanRpm { get; init; }
    public double? InputVolts { get; init; }
    public List<PsuRail> Rails { get; init; } = new List<PsuRail>();

    private static float? Get(IHardware h, SensorType type, params string[] names) {
      foreach (string name in names)
        foreach (ISensor s in h.Sensors ?? Array.Empty<ISensor>())
          if (s.SensorType == type && string.Equals(s.DefaultName, name, StringComparison.OrdinalIgnoreCase) &&
            s.Value.HasValue && float.IsFinite(s.Value.Value))
            return s.Value.Value;
      return null;
    }

    /// <summary>Reads a power supply's sensors now. Call on the thread that owns the sensor tree.</summary>
    public static PsuTelemetry Read(IHardware psu) {
      double? input = Get(psu, SensorType.Power, "Input", "Input Power", "Power In");
      double? output = Get(psu, SensorType.Power, "Output", "Output Power", "Power Out");
      double? reported = Get(psu, SensorType.Level, "Efficiency");
      double? rated = PowerRules.CapacityFromName(psu.Name);
      double? efficiency = reported.HasValue && reported.Value > 0 && reported.Value <= 100 && (input ?? output ?? 0) >= PsuMath.MinInputWatts * 0.8
        ? reported : PsuMath.Efficiency(input, output);
      string? tempName = null;
      double? temperature = null;
      foreach (string name in new[] { "Case", "VRM", "Temperature" }) {
        float? t = Get(psu, SensorType.Temperature, name);
        if (t.HasValue && (!temperature.HasValue || t.Value > temperature.Value)) {
          temperature = t;
          tempName = name;
        }
      }
      List<PsuRail> rails = new List<PsuRail>();
      foreach ((string name, double nominal) in new[] { ("+12V", 12.0), ("+5V", 5.0), ("+3.3V", 3.3) }) {
        float? v = Get(psu, SensorType.Voltage, name);
        float? a = Get(psu, SensorType.Current, name);
        float? w = Get(psu, SensorType.Power, name);
        if (v.HasValue || a.HasValue || w.HasValue)
          rails.Add(new PsuRail { Name = name, Nominal = nominal, Volts = v, Amps = a, Watts = w, Source = psu.Name });
      }
      return new PsuTelemetry {
        Name = psu.Name, RatedWatts = rated, InputWatts = input, OutputWatts = output, Efficiency = efficiency,
        EfficiencyReported = reported.HasValue && efficiency == reported,
        LoadPercent = PsuMath.LoadPercent(output, rated), Temperature = temperature, TemperatureName = tempName,
        FanRpm = Get(psu, SensorType.Fan, "PSU Fan", "Fan"), InputVolts = Get(psu, SensorType.Voltage, "Input"), Rails = rails
      };
    }

    /// <summary>The first power supply with telemetry in the tree, or null. Call on the thread that owns the sensor tree.</summary>
    public static PsuTelemetry? Find(IComputer computer) {
      foreach (IHardware h in Walk(computer))
        if (h.HardwareType == HardwareType.Psu)
          return Read(h);
      return null;
    }

    /// <summary>The motherboard's +12/+5/+3.3 V readings from the Super I/O chip (approximate). Call on the thread that owns the sensor tree.</summary>
    public static List<PsuRail> BoardRails(IComputer computer) {
      List<PsuRail> rails = new List<PsuRail>();
      foreach (IHardware h in Walk(computer)) {
        if (h.HardwareType != HardwareType.SuperIO)
          continue;
        foreach ((string[] names, string label, double nominal) in new[] {
          (new[] { "+12V" }, "+12V", 12.0), (new[] { "+5V" }, "+5V", 5.0), (new[] { "+3.3V", "3VCC", "VCC3V" }, "+3.3V", 3.3) }) {
          if (rails.Exists(r => r.Name == label))
            continue;
          float? v = Get(h, SensorType.Voltage, names);
          if (v.HasValue && v.Value > 0)
            rails.Add(new PsuRail { Name = label, Nominal = nominal, Volts = v, Source = h.Name + " (Super I/O)", Approximate = true });
        }
      }
      return rails;
    }

    private static IEnumerable<IHardware> Walk(IComputer computer) {
      Stack<IHardware> stack = new Stack<IHardware>();
      IHardware[] roots;
      try {
        roots = computer.Hardware ?? Array.Empty<IHardware>();
      } catch (Exception) {
        yield break;
      }
      for (int i = roots.Length - 1; i >= 0; i--)
        stack.Push(roots[i]);
      while (stack.Count > 0) {
        IHardware h = stack.Pop();
        yield return h;
        IHardware[] subs = h.SubHardware ?? Array.Empty<IHardware>();
        for (int i = subs.Length - 1; i >= 0; i--)
          stack.Push(subs[i]);
      }
    }
  }

  /// <summary>Power supply arithmetic, kept apart so it can be tested on its own.</summary>
  public static class PsuMath {

    /// <summary>The ATX specification allows ±5 % on the +12, +5 and +3.3 V rails.</summary>
    public const double AtxTolerancePercent = 5;
    /// <summary>Below this input the efficiency is not worked out: at a few watts, rounding dominates, W.</summary>
    public const double MinInputWatts = 30;

    /// <summary>Output over input in %, or null when it cannot be trusted (low input, output above input, or a ratio under 50 %).</summary>
    public static double? Efficiency(double? inputWatts, double? outputWatts) {
      if (!inputWatts.HasValue || !outputWatts.HasValue)
        return null;
      double input = inputWatts.Value, output = outputWatts.Value;
      if (double.IsNaN(input) || double.IsNaN(output) || input < MinInputWatts || output <= 0)
        return null;
      double ratio = output / input;
      // A ratio over 100 % or under 50 % is a reading problem, not an efficiency.
      if (ratio > 1.0 || ratio < 0.5)
        return null;
      return ratio * 100;
    }

    /// <summary>The output as a share of the rating in %, or null.</summary>
    public static double? LoadPercent(double? outputWatts, double? ratedWatts) {
      if (!outputWatts.HasValue || !ratedWatts.HasValue || ratedWatts.Value <= 0 || double.IsNaN(outputWatts.Value) || outputWatts.Value < 0)
        return null;
      return outputWatts.Value / ratedWatts.Value * 100;
    }

    /// <summary>The deviation from nominal in % (12.24 V on +12 V is +2 %).</summary>
    public static double Deviation(double volts, double nominal) {
      return nominal > 0 ? (volts - nominal) / nominal * 100 : double.NaN;
    }

    /// <summary>The 10 % load band a share of the rating falls in (0–9 → 0, 10–19 → 1, …), or the 50 W band without a rating.</summary>
    public static int LoadBand(double outputWatts, double? ratedWatts) {
      if (ratedWatts.HasValue && ratedWatts.Value > 0)
        return Math.Max(0, Math.Min(10, (int)Math.Floor(outputWatts / ratedWatts.Value * 10)));
      return Math.Max(0, (int)Math.Floor(outputWatts / 50));
    }

    /// <summary>"40–50 %" or "200–250 W".</summary>
    public static string BandText(int band, bool rated) {
      CultureInfo c = CultureInfo.InvariantCulture;
      return rated ? TrF("{0}–{1} % load", (band * 10).ToString(c), (band * 10 + 10).ToString(c))
        : (band * 50).ToString(c) + "–" + (band * 50 + 50).ToString(c) + " W";
    }
  }

  /// <summary>Something that changed in the power supply's behaviour over time.</summary>
  public sealed class PsuAnomaly {
    /// <summary>"Efficiency", "Temperature", "Rail drift", "Rail droop".</summary>
    public string Kind { get; init; } = "";
    public string Sentence { get; init; } = "";
    public double Change { get; init; }
    public Reports.HealthConfidence Confidence { get; init; }
  }

  /// <summary>The thresholds of the anomaly rules.</summary>
  public static class PsuThresholds {
    /// <summary>An efficiency this many percentage points lower at the same load is an anomaly.</summary>
    public const double EfficiencyDrop = 2.0;
    /// <summary>A power supply temperature this much higher at the same load is an anomaly, °C.</summary>
    public const double TemperatureRise = 5.0;
    /// <summary>A rail's mean moving this much is drift, % of nominal.</summary>
    public const double RailDrift = 1.0;
    /// <summary>A rail sagging this much from light to heavy load is droop, % of nominal.</summary>
    public const double RailDroop = 3.0;
    /// <summary>Each side of a comparison needs this many samples in a band.</summary>
    public const int MinSamples = 20;
    /// <summary>A change over time needs history spanning at least this long.</summary>
    public static readonly TimeSpan MinSpan = TimeSpan.FromDays(2);
    /// <summary>Efficiency and temperature are compared over this long at most (seasons move them).</summary>
    public static readonly TimeSpan SeasonWindow = TimeSpan.FromDays(90);
    /// <summary>A power supply above this share of its rating for long is working near its limit, %.</summary>
    public const double HighLoadPercent = 90;
  }

  public sealed class PsuAnalysisInput {
    public DateTime NowUtc { get; set; } = DateTime.UtcNow;
    public PsuTelemetry? Telemetry { get; set; }
    /// <summary>The Super I/O rails now, used when there is no telemetry.</summary>
    public IReadOnlyList<PsuRail>? BoardRails { get; set; }
    public ISensorHistorySource? History { get; set; }
  }

  /// <summary>The power supply module: what it reports, what changed, and one finding.</summary>
  public sealed class PsuAnalysis {
    public PsuTelemetry? Telemetry { get; init; }
    /// <summary>The rails shown: the power supply's own, or the motherboard's (approximate).</summary>
    public List<PsuRail> Rails { get; init; } = new List<PsuRail>();
    public bool HasTelemetry => Telemetry != null;
    public List<PsuAnomaly> Anomalies { get; init; } = new List<PsuAnomaly>();
    /// <summary>The +12 V rail's drift over the history, % of nominal; NaN when the history is too short.</summary>
    public double Drift12 { get; init; } = double.NaN;
    /// <summary>The span of history the anomaly rules could use.</summary>
    public TimeSpan HistorySpan { get; init; }
    public string HistoryName { get; init; } = "";
    /// <summary>Recent output power (W) and efficiency (%) samples for a small chart; empty without telemetry.</summary>
    public List<SignalSample> RecentOutput { get; init; } = new List<SignalSample>();
    public List<HealthItem> Findings { get; init; } = new List<HealthItem>();
    public HealthItem Finding => Findings[0];
  }

  /// <summary>
  /// Power supply diagnostics: reads what a power supply with telemetry
  /// reports and compares its efficiency and temperature at the same load
  /// over time; without one, shows the motherboard's rail readings as
  /// approximate, with their drift. Rails alone never give a fault verdict.
  /// </summary>
  public static class PsuAnalyzer {

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;
    public const string Area = "Power supply";

    public static PsuAnalysis Analyze(PsuAnalysisInput input) {
      ISensorHistorySource? history = input.History;
      PsuTelemetry? t = input.Telemetry;
      List<PsuRail> rails = t != null && t.Rails.Exists(r => r.Volts.HasValue) ? t.Rails
        : new List<PsuRail>(input.BoardRails ?? Array.Empty<PsuRail>());
      List<PsuAnomaly> anomalies = new List<PsuAnomaly>();
      TimeSpan span = TimeSpan.Zero;
      double drift = double.NaN;
      List<SignalSample> recent = new List<SignalSample>();
      DateTime from = input.NowUtc - (history?.Retention ?? TimeSpan.Zero);
      // Efficiency and temperature follow the room: with a long history they
      // are compared over the last few months only, not summer against winter.
      DateTime seasonFrom = input.NowUtc - PsuThresholds.SeasonWindow > from ? input.NowUtc - PsuThresholds.SeasonWindow : from;
      if (history != null) {
        if (t != null) {
          IReadOnlyList<SignalSample> output = history.Read(DoctorSignal.PsuOutputPower, seasonFrom, input.NowUtc.AddSeconds(1));
          IReadOnlyList<SignalSample> inputPower = history.Read(DoctorSignal.PsuInputPower, seasonFrom, input.NowUtc.AddSeconds(1));
          IReadOnlyList<SignalSample> reported = history.Read(DoctorSignal.PsuEfficiency, seasonFrom, input.NowUtc.AddSeconds(1));
          IReadOnlyList<SignalSample> temperature = history.Read(DoctorSignal.PsuTemperature, seasonFrom, input.NowUtc.AddSeconds(1));
          if (output.Count > 1)
            span = output[output.Count - 1].TimeUtc - output[0].TimeUtc;
          recent.AddRange(Tail(output, input.NowUtc.AddHours(-24)));
          List<(DateTime Time, double Output, double Efficiency)> efficiency = EfficiencySeries(output, inputPower, reported);
          PsuAnomaly? drop = EfficiencyDrop(efficiency, t.RatedWatts);
          if (drop != null) anomalies.Add(drop);
          PsuAnomaly? rise = TemperatureRise(output, temperature, t.RatedWatts);
          if (rise != null) anomalies.Add(rise);
        }
        IReadOnlyList<SignalSample> rail12 = history.Read(DoctorSignal.Rail12V, from, input.NowUtc.AddSeconds(1));
        if (rail12.Count > 1 && span == TimeSpan.Zero)
          span = rail12[rail12.Count - 1].TimeUtc - rail12[0].TimeUtc;
        SignalBinding? binding = history.Binding(DoctorSignal.Rail12V);
        bool approximate = binding?.Approximate ?? true;
        drift = RailDrift(rail12, 12);
        if (!double.IsNaN(drift) && Math.Abs(drift) >= PsuThresholds.RailDrift)
          anomalies.Add(new PsuAnomaly {
            Kind = "Rail drift", Change = drift, Confidence = HealthConfidence.Low,
            Sentence = approximate ? TrF("The +12 V reading moved {0} % over {1} (motherboard reading, approximate).", Signed(drift), Days(rail12))
              : TrF("The +12 V reading moved {0} % over {1}.", Signed(drift), Days(rail12))
          });
        IReadOnlyList<SignalSample> load = history.Read(t != null ? DoctorSignal.PsuOutputPower : DoctorSignal.CpuPower, from,
          input.NowUtc.AddSeconds(1));
        double droop = RailDroop(rail12, load, 12);
        if (!double.IsNaN(droop) && droop >= PsuThresholds.RailDroop)
          anomalies.Add(new PsuAnomaly {
            Kind = "Rail droop", Change = droop, Confidence = HealthConfidence.Low,
            Sentence = approximate
              ? TrF("The +12 V reading sags {0} % from light to heavy load (motherboard reading, approximate).", droop.ToString("0.0", C))
              : TrF("The +12 V reading sags {0} % from light to heavy load.", droop.ToString("0.0", C))
          });
      }
      HealthItem item = t != null ? TelemetryFinding(t, anomalies, history, span) : RailsFinding(rails, anomalies, history);
      return new PsuAnalysis {
        Telemetry = t, Rails = rails, Anomalies = anomalies, Drift12 = drift, HistorySpan = span,
        HistoryName = history?.Name ?? "", RecentOutput = recent, Findings = new List<HealthItem> { item }
      };
    }

    private static List<SignalSample> Tail(IReadOnlyList<SignalSample> samples, DateTime since) {
      List<SignalSample> list = new List<SignalSample>();
      foreach (SignalSample s in samples)
        if (s.TimeUtc >= since)
          list.Add(s);
      return list;
    }

    private static string Signed(double v) => (v >= 0 ? "+" : "−") + Math.Abs(v).ToString("0.0", C);

    private static string Days(IReadOnlyList<SignalSample> samples) {
      double days = samples.Count > 1 ? (samples[samples.Count - 1].TimeUtc - samples[0].TimeUtc).TotalDays : 0;
      return days >= 2 ? Count(days, "{0} days", "{0} days") : Count(days * 24, "{0} hours", "{0} hours");
    }

    /// <summary>A rounded amount with the plural form for it.</summary>
    private static string Count(double value, string one, string other) {
      long n = (long)Math.Round(value, MidpointRounding.AwayFromZero);
      return string.Format(C, TrNFormat(n, one, other), value.ToString("0", C));
    }

    /// <summary>Efficiency at each output sample: reported where the supply gives it, else worked out from input and output.</summary>
    internal static List<(DateTime Time, double Output, double Efficiency)> EfficiencySeries(IReadOnlyList<SignalSample> output,
      IReadOnlyList<SignalSample> input, IReadOnlyList<SignalSample> reported) {
      List<(DateTime, double, double)> list = new List<(DateTime, double, double)>();
      Dictionary<DateTime, double> inputs = new Dictionary<DateTime, double>();
      foreach (SignalSample s in input) inputs[s.TimeUtc] = s.Value;
      Dictionary<DateTime, double> reports = new Dictionary<DateTime, double>();
      foreach (SignalSample s in reported) reports[s.TimeUtc] = s.Value;
      foreach (SignalSample o in output) {
        double? e = null;
        if (reports.TryGetValue(o.TimeUtc, out double r) && r > 0 && r <= 100 && o.Value >= PsuMath.MinInputWatts * 0.8)
          e = r;
        else if (inputs.TryGetValue(o.TimeUtc, out double i))
          e = PsuMath.Efficiency(i, o.Value);
        if (e.HasValue)
          list.Add((o.TimeUtc, o.Value, e.Value));
      }
      return list;
    }

    /// <summary>
    /// Compares the oldest third of the history with the newest third, load
    /// band by load band: the same supply at the same load should be as
    /// efficient as before. Needs <see cref="PsuThresholds.MinSpan"/> of
    /// history and <see cref="PsuThresholds.MinSamples"/> samples a side.
    /// </summary>
    internal static PsuAnomaly? EfficiencyDrop(List<(DateTime Time, double Output, double Efficiency)> series, double? rated) {
      List<(DateTime, double, double)> s = series.ConvertAll(x => (x.Time, x.Output, x.Efficiency));
      (double change, int band, int agreeing) = CompareByBand(s, rated, higherIsWorse: false);
      if (double.IsNaN(change) || -change < PsuThresholds.EfficiencyDrop)
        return null;
      return new PsuAnomaly {
        Kind = "Efficiency", Change = change,
        Confidence = agreeing >= 2 ? HealthConfidence.Medium : HealthConfidence.Low,
        Sentence = agreeing >= 2
          ? TrF("Efficiency at {0} dropped {1} points compared with earlier in the history, and in {2} load bands.",
            PsuMath.BandText(band, rated.HasValue), (-change).ToString("0.0", C), agreeing.ToString(C))
          : TrF("Efficiency at {0} dropped {1} points compared with earlier in the history.",
            PsuMath.BandText(band, rated.HasValue), (-change).ToString("0.0", C))
      };
    }

    internal static PsuAnomaly? TemperatureRise(IReadOnlyList<SignalSample> output, IReadOnlyList<SignalSample> temperature, double? rated) {
      Dictionary<DateTime, double> temps = new Dictionary<DateTime, double>();
      foreach (SignalSample s in temperature) temps[s.TimeUtc] = s.Value;
      List<(DateTime, double, double)> series = new List<(DateTime, double, double)>();
      foreach (SignalSample o in output)
        if (temps.TryGetValue(o.TimeUtc, out double t))
          series.Add((o.TimeUtc, o.Value, t));
      (double change, int band, int agreeing) = CompareByBand(series, rated, higherIsWorse: true);
      if (double.IsNaN(change) || change < PsuThresholds.TemperatureRise)
        return null;
      return new PsuAnomaly {
        Kind = "Temperature", Change = change, Confidence = HealthConfidence.Low,
        Sentence = TrF("At {0} the power supply runs {1} °C warmer than earlier in the history; dust in its fan or a warmer room can do this.",
          PsuMath.BandText(band, rated.HasValue), change.ToString("0", C))
      };
    }

    /// <summary>
    /// The worst change of the value between the oldest and the newest third,
    /// over the load bands with enough samples on both sides, and how many bands agree. NaN when none qualifies.
    /// </summary>
    internal static (double Change, int Band, int Agreeing) CompareByBand(List<(DateTime Time, double Output, double Value)> series,
      double? rated, bool higherIsWorse) {
      if (series.Count < 2 * PsuThresholds.MinSamples)
        return (double.NaN, 0, 0);
      series.Sort((a, b) => a.Time.CompareTo(b.Time));
      DateTime first = series[0].Time, last = series[series.Count - 1].Time;
      if (last - first < PsuThresholds.MinSpan)
        return (double.NaN, 0, 0);
      long third = (last - first).Ticks / 3;
      DateTime earlyEnd = first.AddTicks(third), lateStart = last.AddTicks(-third);
      Dictionary<int, (double Sum, int N)> early = new Dictionary<int, (double, int)>(), late = new Dictionary<int, (double, int)>();
      foreach ((DateTime time, double output, double value) in series) {
        if (output < PsuMath.MinInputWatts)
          continue;
        int band = PsuMath.LoadBand(output, rated);
        Dictionary<int, (double Sum, int N)>? target = time <= earlyEnd ? early : time >= lateStart ? late : null;
        if (target == null)
          continue;
        (double sum, int n) = target.TryGetValue(band, out var v) ? v : (0, 0);
        target[band] = (sum + value, n + 1);
      }
      double worst = double.NaN;
      int worstBand = 0, agreeing = 0;
      double threshold = higherIsWorse ? PsuThresholds.TemperatureRise : PsuThresholds.EfficiencyDrop;
      foreach (KeyValuePair<int, (double Sum, int N)> pair in early) {
        if (pair.Value.N < PsuThresholds.MinSamples || !late.TryGetValue(pair.Key, out var l) || l.N < PsuThresholds.MinSamples)
          continue;
        double change = l.Sum / l.N - pair.Value.Sum / pair.Value.N;
        double badness = higherIsWorse ? change : -change;
        if (badness >= threshold)
          agreeing++;
        if (double.IsNaN(worst) || badness > (higherIsWorse ? worst : -worst)) {
          worst = change;
          worstBand = pair.Key;
        }
      }
      return (worst, worstBand, agreeing);
    }

    /// <summary>The newest sixth of the readings against the oldest sixth, % of nominal; NaN under <see cref="PsuThresholds.MinSpan"/>.</summary>
    internal static double RailDrift(IReadOnlyList<SignalSample> rail, double nominal) {
      if (rail.Count < 2 * PsuThresholds.MinSamples || rail[rail.Count - 1].TimeUtc - rail[0].TimeUtc < PsuThresholds.MinSpan)
        return double.NaN;
      long sixth = (rail[rail.Count - 1].TimeUtc - rail[0].TimeUtc).Ticks / 6;
      DateTime earlyEnd = rail[0].TimeUtc.AddTicks(sixth), lateStart = rail[rail.Count - 1].TimeUtc.AddTicks(-sixth);
      double e = 0, l = 0;
      int ne = 0, nl = 0;
      foreach (SignalSample s in rail) {
        if (s.TimeUtc <= earlyEnd) { e += s.Value; ne++; }
        else if (s.TimeUtc >= lateStart) { l += s.Value; nl++; }
      }
      if (ne < PsuThresholds.MinSamples / 2 || nl < PsuThresholds.MinSamples / 2)
        return double.NaN;
      return (l / nl - e / ne) / nominal * 100;
    }

    /// <summary>
    /// The rail at heavy load (the top fifth of the load readings) against
    /// light load (the bottom fifth), % of nominal, positive when it sags; NaN without enough of both.
    /// </summary>
    internal static double RailDroop(IReadOnlyList<SignalSample> rail, IReadOnlyList<SignalSample> load, double nominal) {
      Dictionary<DateTime, double> loads = new Dictionary<DateTime, double>();
      foreach (SignalSample s in load) loads[s.TimeUtc] = s.Value;
      List<(double Load, double Volts)> pairs = new List<(double, double)>();
      foreach (SignalSample r in rail)
        if (loads.TryGetValue(r.TimeUtc, out double l))
          pairs.Add((l, r.Value));
      if (pairs.Count < 5 * PsuThresholds.MinSamples / 2)
        return double.NaN;
      pairs.Sort((a, b) => a.Load.CompareTo(b.Load));
      int fifth = pairs.Count / 5;
      double low = 0, high = 0;
      for (int i = 0; i < fifth; i++) {
        low += pairs[i].Volts;
        high += pairs[pairs.Count - 1 - i].Volts;
      }
      // A load range too narrow to compare (an idle day) says nothing.
      if (pairs[pairs.Count - 1].Load < 2 * Math.Max(1, pairs[0].Load) || fifth == 0)
        return double.NaN;
      return (low / fifth - high / fifth) / nominal * 100;
    }

    private static HealthItem TelemetryFinding(PsuTelemetry t, List<PsuAnomaly> anomalies, ISensorHistorySource? history, TimeSpan span) {
      HealthItem item = new HealthItem { Area = Area }.Named(() => t.Name.Length > 0 ? t.Name : Tr("Power supply"));
      List<string> parts = new List<string>();
      if (t.OutputWatts.HasValue)
        parts.Add(t.RatedWatts.HasValue
          ? TrF("{0} W out of {1} W ({2} %)", t.OutputWatts.Value.ToString("0", C), t.RatedWatts.Value.ToString("0", C),
            t.LoadPercent!.Value.ToString("0", C))
          : TrF("{0} W out", t.OutputWatts.Value.ToString("0", C)));
      if (t.Efficiency.HasValue)
        parts.Add(TrF("{0} % efficient", t.Efficiency.Value.ToString("0", C)));
      if (t.Temperature.HasValue)
        parts.Add(t.Temperature.Value.ToString("0", C) + " °C");
      item.Headline = TrF("{0}: {1}.", item.Name, parts.Count > 0 ? string.Join(", ", parts) : Tr("telemetry found, no readings yet"));
      if (t.InputWatts.HasValue) {
        string output = t.OutputWatts.HasValue ? t.OutputWatts.Value.ToString("0", C) + " W" : Tr("not reported");
        string efficiency = !t.Efficiency.HasValue ? ""
          : t.EfficiencyReported ? TrF(", efficiency {0} % (reported by the power supply)", t.Efficiency.Value.ToString("0.0", C))
          : TrF(", efficiency {0} % (output over input)", t.Efficiency.Value.ToString("0.0", C));
        item.Evidence.Add(TrF("Input {0} W, output {1}{2}.", t.InputWatts.Value.ToString("0", C), output, efficiency));
      }
      foreach (PsuRail r in t.Rails)
        if (r.Volts.HasValue)
          item.Evidence.Add(r.Name + ": " + r.Volts.Value.ToString("0.00", C) + " V (" + Signed(r.DeviationPercent) + " %)" +
            (r.Amps.HasValue ? ", " + r.Amps.Value.ToString("0.0", C) + " A" : "") + (r.Watts.HasValue ? ", " + r.Watts.Value.ToString("0", C) + " W" : "") + ".");
      if (t.FanRpm.HasValue)
        item.Evidence.Add(TrF("Fan: {0}.", t.FanRpm.Value < 1 ? Tr("stopped (many supplies stop their fan at low load)") : t.FanRpm.Value.ToString("0", C) + " rpm"));
      foreach (PsuAnomaly a in anomalies)
        item.Evidence.Add(a.Sentence);
      bool railOut = t.Rails.Exists(r => !r.WithinTolerance);
      bool nearLimit = t.LoadPercent.HasValue && t.LoadPercent.Value >= PsuThresholds.HighLoadPercent;
      PsuAnomaly? main = anomalies.Find(a => a.Kind == "Efficiency") ?? anomalies.Find(a => a.Kind == "Temperature");
      if (railOut) {
        PsuRail r = t.Rails.Find(x => !x.WithinTolerance)!;
        item.Verdict = HealthVerdict.Watch;
        item.Confidence = HealthConfidence.Medium;
        item.Headline = TrF("The power supply reports {0} at {1} V, outside the ATX ±5 % range.", r.Name, r.Volts!.Value.ToString("0.00", C));
      } else if (main != null) {
        item.Verdict = HealthVerdict.Watch;
        item.Confidence = main.Confidence;
        item.Headline = main.Sentence;
      } else if (nearLimit) {
        item.Verdict = HealthVerdict.Watch;
        item.Confidence = HealthConfidence.Low;
        item.Headline = TrF("The power supply is working near its rating ({0} % of {1} W); there is little headroom for load peaks.",
          t.LoadPercent!.Value.ToString("0", C), t.RatedWatts!.Value.ToString("0", C));
      } else if (t.OutputWatts.HasValue || t.InputWatts.HasValue) {
        item.Verdict = HealthVerdict.Good;
        item.Confidence = span >= PsuThresholds.MinSpan ? HealthConfidence.Medium : HealthConfidence.Low;
        item.Evidence.Insert(0, item.Headline);
        item.Headline = span >= PsuThresholds.MinSpan
          ? TrF("Efficiency and temperature at the same load have not changed over the last {0} days.", span.TotalDays.ToString("0", C))
          : TrF("Working within its rating. Changes in efficiency or temperature at the same load show once there are {0} days of history.",
            PsuThresholds.MinSpan.TotalDays.ToString("0", C));
        if (span < PsuThresholds.MinSpan)
          item.Evidence.Add(TrF("Changes over time need at least {0} days of history; {1} has {2} hours.",
            PsuThresholds.MinSpan.TotalDays.ToString("0", C), history?.Name ?? Tr("no history"), (span.TotalHours).ToString("0", C)));
      } else {
        item.Verdict = HealthVerdict.NotEnoughData;
      }
      item.Limits = Tr("From the power supply's own telemetry, which is its own measurement, not a calibrated meter. " +
        "Efficiency changes with load and mains voltage, so only the same load band is compared. " +
        "Telemetry cannot see ripple or how the supply reacts to fast load steps.");
      return item;
    }

    private static HealthItem RailsFinding(List<PsuRail> rails, List<PsuAnomaly> anomalies, ISensorHistorySource? history) {
      HealthItem item = new HealthItem { Area = Area }.Named(() => Tr("Power supply"));
      if (rails.Count == 0) {
        item.Verdict = HealthVerdict.NotEnoughData;
        item.Headline = Tr("This PC has no power supply telemetry, and the motherboard does not report its supply rails.");
        item.Limits = Tr("Power supplies with a USB connection (Corsair HXi, RMi, AXi; MSI Ai1300P) report their power, efficiency and temperature.");
        return item;
      }
      List<string> readings = new List<string>();
      foreach (PsuRail r in rails)
        readings.Add(r.Name + " " + r.Volts!.Value.ToString("0.00", C) + " V");
      string source = rails[0].Source;
      PsuRail? outside = rails.Find(r => !r.WithinTolerance);
      foreach (PsuRail r in rails)
        item.Evidence.Add(TrF("{0}: {1} V ({2} % from nominal), from {3}, approximate.", r.Name, r.Volts!.Value.ToString("0.00", C),
          Signed(r.DeviationPercent), r.Source));
      foreach (PsuAnomaly a in anomalies)
        item.Evidence.Add(a.Sentence);
      if (outside != null) {
        // Rails alone never make a fault: the board's scaling can be off by more than the tolerance.
        item.Verdict = HealthVerdict.Watch;
        item.Confidence = HealthConfidence.Low;
        item.Headline = TrF("The motherboard reads {0} at {1} V, outside the ATX ±5 % range. Board readings are often scaled wrong: " +
          "compare with the BIOS or a multimeter before suspecting the power supply.", outside.Name, outside.Volts!.Value.ToString("0.00", C));
      } else if (anomalies.Count > 0) {
        item.Verdict = HealthVerdict.Watch;
        item.Confidence = HealthConfidence.Low;
        item.Headline = anomalies[0].Sentence;
      } else {
        item.Verdict = HealthVerdict.NotEnoughData;
        item.Headline = TrF("No power supply telemetry. The motherboard reads {0} (approximate), within the ATX ±5 % range.",
          string.Join(", ", readings));
      }
      item.Limits = TrF("Readings from {0}, scaled by the board's resistors, so they are approximate and say nothing " +
        "about ripple or load steps. They are no verdict on the power supply either way.", source);
      return item;
    }
  }
}
