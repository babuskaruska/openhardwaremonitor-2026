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

  /// <summary>One update's readings for the curve tuner.</summary>
  public readonly struct FanTunerSample {

    public FanTunerSample(float? source, float? cpu, float? gpu, float? gpuHotSpot, float? rpm,
      float? powerWatts, float? controlDuty) {
      Source = source;
      Cpu = cpu;
      Gpu = gpu;
      GpuHotSpot = gpuHotSpot;
      Rpm = rpm;
      PowerWatts = powerWatts;
      ControlDuty = controlDuty;
    }

    /// <summary>The temperature the target applies to.</summary>
    public float? Source { get; }

    /// <summary>The hottest processor temperature (safety).</summary>
    public float? Cpu { get; }

    /// <summary>The graphics card core temperature (safety).</summary>
    public float? Gpu { get; }

    /// <summary>The graphics card hot spot (safety).</summary>
    public float? GpuHotSpot { get; }

    /// <summary>The tuned fan's speed, when its speed sensor is known.</summary>
    public float? Rpm { get; }

    /// <summary>The processor package power, when it is read.</summary>
    public float? PowerWatts { get; }

    /// <summary>The duty the fan's control reports (also under automatic control, when it can).</summary>
    public float? ControlDuty { get; }
  }

  /// <summary>What the curve tuner reads. The application implements it over the sensors; tests over a simulated PC.</summary>
  public interface IFanTunerRig {

    /// <summary>A monotonic clock in seconds.</summary>
    double NowSeconds { get; }

    FanTunerSample Read();
  }

  /// <summary>A controlled load for the tuner (the stress engine at a moderate level).</summary>
  public interface IFanTunerLoad {

    /// <summary>For the result page, for example "Processor stress test, moderate (medium data)".</summary>
    string Description { get; }

    bool Start(out string? problem);

    void Stop();

    bool IsRunning { get; }

    /// <summary>Why it stopped by itself, if it did.</summary>
    string? StopReason { get; }
  }

  /// <summary>Settings of one tuner run. The defaults give a 10 to 20 minute run.</summary>
  public sealed class FanTunerOptions {

    /// <summary>The temperature to keep under the load, in °C.</summary>
    public float TargetTemperature { get; set; } = 80;

    /// <summary>Degrees to stay below the target; the model's error is added.</summary>
    public float Margin { get; set; } = 2;

    /// <summary>The processor limit (as the stress test: TjMax + 1, else 95 °C).</summary>
    public double CpuLimit { get; set; } = 95;

    /// <summary>The graphics card core limit (as the stress test).</summary>
    public double GpuLimit { get; set; } = 90;

    /// <summary>The graphics card hot spot limit (as the stress test).</summary>
    public double GpuHotSpotLimit { get; set; } = 105;

    /// <summary>The run stops when any temperature comes this close to its limit.</summary>
    public double NearLimitMargin { get; set; } = 5;

    /// <summary>The run also stops when the tuned temperature is this far above the target.</summary>
    public float AbortAboveTarget { get; set; } = 15;

    /// <summary>A step that settles this far above the target ends the descent (lower duties are useless).</summary>
    public float StopAboveTarget { get; set; } = 4;

    /// <summary>Duties to try, from high to low; the fan's start duty is added as the last.</summary>
    public float[] StepDuties { get; set; } = { 100, 78, 60, 46, 36 };

    /// <summary>The user's own setting is watched under the load for at least this long first.</summary>
    public double BaselineMinSeconds { get; set; } = 90;

    public double BaselineMaxSeconds { get; set; } = 240;

    public double StepMinSeconds { get; set; } = 60;

    public double StepMaxSeconds { get; set; } = 150;

    /// <summary>Readings in the first seconds after a duty change are left out (the fan spins up or down).</summary>
    public double StepSkipSeconds { get; set; } = 4;

    /// <summary>A step has settled when its recent mean is this close to where it is heading.</summary>
    public float SettleBand { get; set; } = 0.6f;

    /// <summary>The whole run never takes longer.</summary>
    public double MaxSeconds { get; set; } = 22 * 60;

    /// <summary>
    /// The tuned temperature, or a processor or graphics card safety
    /// temperature that reported earlier in the run, missing this long stops
    /// the run.
    /// </summary>
    public double MissingSeconds { get; set; } = 5;

    /// <summary>Below this the fan counts as stopped.</summary>
    public float StallRpm { get; set; } = 100;

    /// <summary>A fan stopped this long stops the run.</summary>
    public double StallSeconds { get; set; } = 4;

    /// <summary>The power to plan for; null plans for the measured load.</summary>
    public double? PlanPowerWatts { get; set; }
  }

  public enum FanTunerPhase {
    Waiting,
    Baseline,
    Stepping,
    Finished
  }

  public enum FanTunerOutcome {
    Running,
    /// <summary>A curve was proposed.</summary>
    Completed,
    Cancelled,
    /// <summary>A temperature neared its limit, a temperature could not be read, or the fan stopped.</summary>
    SafetyStop,
    /// <summary>Something else changed the fan; it was left as that set it.</summary>
    Interrupted,
    TimedOut,
    Failed,
    ApplicationExit
  }

  /// <summary>One point of the run's chart.</summary>
  public readonly struct FanTunerPoint {
    public FanTunerPoint(float seconds, float temperature, float duty, float? rpm, float? powerWatts = null) {
      Seconds = seconds;
      Temperature = temperature;
      Duty = duty;
      Rpm = rpm;
      PowerWatts = powerWatts;
    }

    public float Seconds { get; }
    public float Temperature { get; }
    /// <summary>The commanded duty, or the reported one during the baseline (NaN when unknown).</summary>
    public float Duty { get; }
    public float? Rpm { get; }
    public float? PowerWatts { get; }
  }

  /// <summary>An immutable snapshot for the interface, safe to read from any thread.</summary>
  public sealed class FanTunerProgress {

    private readonly FanTunerPoint[] series;

    internal FanTunerProgress(bool isRunning, FanTunerPhase phase, int stepIndex, int stepCount,
      float? duty, float? temperature, float? rpm, double elapsedSeconds, double estimatedSeconds,
      string description, IReadOnlyList<ThermalObservation> observations, FanTunerPoint[] series,
      int seriesCount, FanTunerOutcome outcome, FanTunerResult? result) {
      IsRunning = isRunning;
      Phase = phase;
      StepIndex = stepIndex;
      StepCount = stepCount;
      Duty = duty;
      Temperature = temperature;
      Rpm = rpm;
      ElapsedSeconds = elapsedSeconds;
      EstimatedSeconds = estimatedSeconds;
      Description = description;
      Observations = observations;
      this.series = series;
      SeriesCount = seriesCount;
      Outcome = outcome;
      Result = result;
    }

    public bool IsRunning { get; }
    public FanTunerPhase Phase { get; }
    /// <summary>Zero-based step being measured (meaningful while <see cref="Phase"/> is Stepping).</summary>
    public int StepIndex { get; }
    public int StepCount { get; }
    public float? Duty { get; }
    public float? Temperature { get; }
    public float? Rpm { get; }
    public double ElapsedSeconds { get; }
    /// <summary>A rough estimate of the whole run.</summary>
    public double EstimatedSeconds { get; }
    public string Description { get; }
    public IReadOnlyList<ThermalObservation> Observations { get; }
    public int SeriesCount { get; }
    public FanTunerOutcome Outcome { get; }
    public FanTunerResult? Result { get; }

    public FanTunerPoint SeriesAt(int index) {
      if ((uint)index >= (uint)SeriesCount)
        throw new ArgumentOutOfRangeException(nameof(index));
      return series[index];
    }
  }

  /// <summary>What a tuner run found.</summary>
  public sealed class FanTunerResult {

    internal FanTunerResult(FanTunerOutcome outcome, string message, string controlIdentifier,
      string fanName, string sourceIdentifier, float target, IReadOnlyList<ThermalObservation> observations,
      FanCurvePlan? plan, IThermalModel? model, FanTunerPrediction? before, FanTunerPrediction? beforePredicted,
      float? idleTemperature, double seconds, string loadDescription) {
      Outcome = outcome;
      Message = message;
      ControlIdentifier = controlIdentifier;
      FanName = fanName;
      SourceIdentifier = sourceIdentifier;
      Target = target;
      Observations = observations;
      Plan = plan;
      Model = model;
      Before = before;
      BeforePredicted = beforePredicted;
      IdleTemperature = idleTemperature;
      Seconds = seconds;
      LoadDescription = loadDescription;
    }

    public FanTunerOutcome Outcome { get; }
    public string Message { get; }
    public string ControlIdentifier { get; }
    public string FanName { get; }
    public string SourceIdentifier { get; }
    public float Target { get; }
    public IReadOnlyList<ThermalObservation> Observations { get; }

    /// <summary>The proposed curve; null unless <see cref="Outcome"/> is Completed.</summary>
    public FanCurvePlan? Plan { get; }

    public IThermalModel? Model { get; }

    /// <summary>The user's own setting, measured under the load before the tuner took the fan.</summary>
    public FanTunerPrediction? Before { get; }

    /// <summary>The same setting as the model predicts it (a check of the model), when it is a curve or a fixed speed.</summary>
    public FanTunerPrediction? BeforePredicted { get; }

    public float? IdleTemperature { get; }
    public double Seconds { get; }
    public string LoadDescription { get; }

    /// <summary>The user's own sound level readings, if they measured them (dB(A)); kept with the result only.</summary>
    public float? NoiseBeforeDb { get; set; }
    public float? NoiseAfterDb { get; set; }
  }

  /// <summary>
  /// Finds the quietest curve that keeps a target temperature, for one fan.
  ///
  /// It is a state machine advanced by <see cref="Tick"/> after every sensor
  /// update, on the thread that owns the hardware and under its lock (through
  /// <see cref="FanCurveController.StartCurveTuner"/>); it never sleeps and
  /// starts no thread. It only runs when the user starts it.
  ///
  /// The run:
  ///  1. Baseline: the load starts (the stress engine at a moderate level, or
  ///     the user's own load) and the user's own setting is watched until the
  ///     temperature settles: the measured "before".
  ///  2. Steps: the fan runs at full duty, then at lower duties down to its
  ///     measured start duty, each until the temperature settles (or a
  ///     first-order fit says where it is heading). The descent ends early
  ///     once a step settles above the target.
  ///  3. The thermal model is fitted to the steps, the planner proposes the
  ///     quietest curve, and the fan goes back to the user's setting. Nothing
  ///     is applied: the user confirms (see <see cref="FanTunerStore"/>).
  ///
  /// Safety, every update in every phase:
  ///  - any processor or graphics card temperature within
  ///    <see cref="FanTunerOptions.NearLimitMargin"/> of the stress test's
  ///    limits, the tuned temperature <see cref="FanTunerOptions.AbortAboveTarget"/>
  ///    above the target, the tuned temperature or a processor or graphics
  ///    card safety temperature that stops reporting for
  ///    <see cref="FanTunerOptions.MissingSeconds"/>, the fan
  ///    stopping, the load stopping by itself, an error, the time budget,
  ///    <see cref="Cancel"/> and <see cref="Release"/> all stop the run, stop
  ///    the load and give the fan its previous setting back;
  ///  - no duty below the fan's measured start duty is ever written;
  ///  - the fan stays under software control throughout, so the fan watchdog
  ///    covers it like any curve;
  ///  - if anything else changes the fan, the run stops and leaves it alone.
  /// </summary>
  public sealed class FanCurveTuner {

    private readonly IFanTunerRig rig;
    private readonly IControl control;
    private readonly FanCalibration calibration;
    private readonly FanCurve? currentCurve;
    private readonly IFanTunerLoad? load;
    private readonly FanTunerOptions options;
    private readonly IThermalModel? chosenModel;
    private IThermalModel model;
    private readonly float floor;
    private readonly float[] duties;
    private readonly List<ThermalObservation> observations = new List<ThermalObservation>();

    private volatile FanTunerProgress progress;
    private volatile bool running = true;
    private bool started;
    private bool loadStarted;
    private FanTunerPhase phase = FanTunerPhase.Waiting;
    private FanTunerOutcome outcome = FanTunerOutcome.Running;
    private string message = Tr("Waiting for the next sensor update");
    private double startSeconds, phaseStart, lastFitAt = double.NegativeInfinity;
    private int stepIndex = -1;
    private float? commanded;
    private ControlMode previousMode;
    private float previousValue;
    private float? idleTemperature;
    private double? missingSince, stallSince;
    // The safety temperatures: whether each reported in this run, and since when it is missing.
    private readonly bool[] safetySeen = new bool[3];
    private readonly double?[] safetyMissingSince = new double?[3];
    private int nearLimitTicks;
    private FanTunerSample last;
    private FanTunerResult? result;
    private FirstOrderFit.Result? lastFit;

    // Samples of the current phase.
    private readonly List<double> times = new List<double>();
    private readonly List<double> temperatures = new List<double>();
    private readonly List<(double Time, float? Rpm, float? Power, float? Duty)> extras =
      new List<(double, float?, float?, float?)>();

    private FanTunerPoint[] series = new FanTunerPoint[512];
    private int seriesCount;

    /// <param name="rig">The readings.</param>
    /// <param name="controlIdentifier">The control sensor's identifier.</param>
    /// <param name="fanName">For messages.</param>
    /// <param name="control">The fan output.</param>
    /// <param name="sourceIdentifier">The temperature the target applies to.</param>
    /// <param name="calibration">The fan's calibration: required, for its start duty.</param>
    /// <param name="currentCurve">The fan's curve, if it follows one (kept, and predicted for "before").</param>
    /// <param name="load">The controlled load, or null for the user's own.</param>
    /// <param name="model">The thermal model; null for <see cref="DynamicResistanceThermalModel"/>, with <see cref="ResistanceThermalModel"/> as its fallback.</param>
    public FanCurveTuner(IFanTunerRig rig, string controlIdentifier, string fanName, IControl control,
      string sourceIdentifier, FanCalibration calibration, FanCurve? currentCurve, IFanTunerLoad? load,
      FanTunerOptions? options = null, IThermalModel? model = null) {
      this.rig = rig ?? throw new ArgumentNullException(nameof(rig));
      this.control = control ?? throw new ArgumentNullException(nameof(control));
      this.calibration = calibration ?? throw new ArgumentNullException(nameof(calibration),
        "The tuner needs the fan's calibration (Detect and calibrate) to know its start duty.");
      if (string.IsNullOrEmpty(controlIdentifier))
        throw new ArgumentException("An identifier is required.", nameof(controlIdentifier));
      if (string.IsNullOrWhiteSpace(sourceIdentifier))
        throw new ArgumentException("A temperature source is required.", nameof(sourceIdentifier));
      ControlIdentifier = controlIdentifier;
      FanName = fanName ?? controlIdentifier;
      SourceIdentifier = sourceIdentifier;
      this.currentCurve = currentCurve;
      this.load = load;
      this.options = options ?? new FanTunerOptions();
      chosenModel = model;
      this.model = model ?? new DynamicResistanceThermalModel();

      float max = control.MaxSoftwareValue;
      floor = Math.Min(max, Math.Max(control.MinSoftwareValue, calibration.StartDuty));
      List<float> list = new List<float>();
      foreach (float d in this.options.StepDuties.OrderByDescending(d => d)) {
        float duty = Math.Min(max, d);
        if (duty >= floor + 3 && list.All(x => Math.Abs(x - duty) >= 3))
          list.Add(duty);
      }
      if (list.Count == 0 || Math.Abs(list[list.Count - 1] - floor) >= 3)
        list.Add(floor);
      duties = list.ToArray();
      progress = BuildProgress();
    }

    public string ControlIdentifier { get; }
    public string FanName { get; }
    public string SourceIdentifier { get; }

    /// <summary>The lowest duty the run writes: the fan's measured start duty (or the control's minimum, if higher).</summary>
    public float FloorDuty {
      get { return floor; }
    }

    /// <summary>The duties the steps use, high to low.</summary>
    public IReadOnlyList<float> StepDuties {
      get { return duties; }
    }

    public FanTunerOptions Options {
      get { return options; }
    }

    public bool IsRunning {
      get { return running; }
    }

    public FanTunerProgress Progress {
      get { return progress; }
    }

    /// <summary>The result once the run ended (any outcome).</summary>
    public FanTunerResult? Result {
      get { return result; }
    }

    /// <summary>Raised on the sensor thread when the run ends, whatever the outcome.</summary>
    public event Action<FanCurveTuner>? Finished;

    /// <summary>True while the tuner drives this fan, so curves keep their hands off it.</summary>
    public bool IsBusy(string controlIdentifier) {
      return running && phase == FanTunerPhase.Stepping &&
        string.Equals(ControlIdentifier, controlIdentifier, StringComparison.Ordinal);
    }

    /// <summary>Call after every sensor update, under the hardware lock.</summary>
    public void Tick() {
      if (!running)
        return;
      try {
        TickCore();
      } catch (Exception ex) {
        Abort(FanTunerOutcome.Failed, TrF("Stopped because of an error: {0} The fan has its previous setting back.",
          ex.Message));
      }
      progress = BuildProgress();
    }

    /// <summary>Stops now; the fan gets its previous setting back. Call under the hardware lock.</summary>
    public void Cancel() {
      Abort(FanTunerOutcome.Cancelled, Tr("Cancelled. The fan has its previous setting back."));
      progress = BuildProgress();
    }

    /// <summary>For application exit or fan control turned off: stops now and gives the fan back.</summary>
    public void Release() {
      Abort(FanTunerOutcome.ApplicationExit, Tr("Stopped because fan control was released."));
      progress = BuildProgress();
    }

    // ---- the state machine ------------------------------------------------------

    private void TickCore() {
      double now = rig.NowSeconds;
      FanTunerSample sample = rig.Read();
      last = sample;
      CultureInfo culture = CultureInfo.CurrentCulture;

      if (!started) {
        started = true;
        startSeconds = now;
        if (!Valid(sample.Source)) {
          Abort(FanTunerOutcome.Failed, Tr("The temperature to keep cannot be read, so overheating " +
            "could not be noticed. Nothing was changed."));
          return;
        }
        string? hot = NearLimit(sample, startCheck: true);
        if (hot != null) {
          Abort(FanTunerOutcome.SafetyStop, TrF("Not started: {0} Try again when the PC is cooler.", hot));
          return;
        }
        idleTemperature = sample.Source;
        SafetyTemperatureMissing(sample, now);
        previousMode = control.ControlMode;
        previousValue = control.SoftwareValue;
        if (load != null) {
          if (!load.Start(out string? problem)) {
            Abort(FanTunerOutcome.Failed, string.IsNullOrEmpty(problem)
              ? Tr("The test load could not start. Nothing was changed.")
              : TrF("The test load could not start: {0} Nothing was changed.", problem));
            return;
          }
          loadStarted = true;
        }
        BeginPhase(FanTunerPhase.Baseline, now);
        message = load != null ? Tr("Load running; watching your current setting") : Tr("Watching your current setting under your load");
        return;
      }

      // Safety comes first, every update, in every phase.
      if (!Valid(sample.Source)) {
        missingSince ??= now;
        if (now - missingSince.Value >= options.MissingSeconds) {
          Abort(FanTunerOutcome.SafetyStop, Tr("Stopped: the temperature to keep could no longer be read."));
          return;
        }
      } else {
        missingSince = null;
      }
      string? gone = SafetyTemperatureMissing(sample, now);
      if (gone != null) {
        Abort(FanTunerOutcome.SafetyStop, TrF("Stopped: {0} could no longer be read, so overheating " +
          "could not be noticed. The fan has its previous setting back.", gone));
        return;
      }
      string? near = NearLimit(sample, startCheck: false);
      if (near != null) {
        if (++nearLimitTicks >= 2) {
          Abort(FanTunerOutcome.SafetyStop, TrF("Stopped for safety: {0}", near));
          return;
        }
      } else {
        nearLimitTicks = 0;
      }
      if (loadStarted && load != null && !load.IsRunning) {
        string reason = load.StopReason ?? "";
        Abort(FanTunerOutcome.SafetyStop, reason.Length > 0
          ? TrF("Stopped: the test load ended by itself ({0}).", reason)
          : Tr("Stopped: the test load ended by itself."));
        return;
      }
      if (phase == FanTunerPhase.Stepping && commanded.HasValue) {
        if (control.ControlMode != ControlMode.Software ||
          Math.Abs(control.SoftwareValue - commanded.Value) > 0.5f) {
          Abort(FanTunerOutcome.Interrupted, Tr("Stopped: something else changed the fan, " +
            "so it was left as that set it."));
          return;
        }
        if (sample.Rpm.HasValue && sample.Rpm.Value < options.StallRpm) {
          stallSince ??= now;
          if (now - stallSince.Value >= options.StallSeconds) {
            Abort(FanTunerOutcome.SafetyStop, string.Format(culture,
              Tr("Stopped for safety: the fan stopped at {0:0} %."), commanded.Value));
            return;
          }
        } else {
          stallSince = null;
        }
      }
      if (now - startSeconds > options.MaxSeconds) {
        if (observations.Count(o => !o.IsBaseline) >= 2) {
          message = Tr("Time is up; planning with the steps measured so far");
          Complete(now);
        } else {
          Abort(FanTunerOutcome.TimedOut, Tr("Stopped: the run took longer than its time budget. " +
            "The fan has its previous setting back."));
        }
        return;
      }

      Record(now, sample);

      double elapsed = now - phaseStart;
      if (phase == FanTunerPhase.Baseline) {
        if (StepDone(now, options.BaselineMinSeconds, options.BaselineMaxSeconds, 0)) {
          observations.Add(Observe(now, BaselineDuty(), true));
          BeginStep(0, now);
        }
        return;
      }

      // Stepping.
      float target = options.TargetTemperature;
      // Well above the target and still rising: no need to wait for it to settle.
      bool clearlyTooHot = Valid(sample.Source) && sample.Source!.Value > target + options.StopAboveTarget + 3 &&
        elapsed >= options.StepSkipSeconds + 15 && RecentSlope(now, 15) > 0;
      if (clearlyTooHot || StepDone(now, options.StepMinSeconds, options.StepMaxSeconds, options.StepSkipSeconds)) {
        ThermalObservation o = Observe(now, commanded ?? floor, false);
        observations.Add(o);
        bool aboveTarget = clearlyTooHot || o.SteadyTemperature > target + options.StopAboveTarget;
        bool isLast = stepIndex + 1 >= duties.Length;
        int steps = observations.Count(x => !x.IsBaseline);
        // Above the target, lower duties cannot help; but the model needs two
        // steps for a slope, so a first step above the target gets one more.
        if (isLast || (aboveTarget && steps >= 2))
          Complete(now);
        else
          BeginStep(stepIndex + 1, now);
      }
    }

    /// <summary>
    /// The safety temperature (processor, graphics core, graphics hot spot)
    /// that reported earlier in this run and has now been missing for
    /// <see cref="FanTunerOptions.MissingSeconds"/>, as words; else null. One
    /// that never reported (no graphics card, or no processor temperature at
    /// this access level) is not watched.
    /// </summary>
    private string? SafetyTemperatureMissing(FanTunerSample s, double now) {
      float?[] values = { s.Cpu, s.Gpu, s.GpuHotSpot };
      string[] names = { Tr("the processor temperature"), Tr("the graphics card temperature"),
        Tr("the graphics card's hot spot temperature") };
      string? gone = null;
      for (int i = 0; i < values.Length; i++) {
        if (Valid(values[i])) {
          safetySeen[i] = true;
          safetyMissingSince[i] = null;
          continue;
        }
        if (!safetySeen[i])
          continue;
        safetyMissingSince[i] ??= now;
        if (gone == null && now - safetyMissingSince[i]!.Value >= options.MissingSeconds)
          gone = names[i];
      }
      return gone;
    }

    private static bool Valid(float? value) {
      return value.HasValue && float.IsFinite(value.Value) && value.Value > -50;
    }

    /// <summary>A sentence when a temperature is near its limit, else null.</summary>
    private string? NearLimit(FanTunerSample s, bool startCheck) {
      CultureInfo c = CultureInfo.CurrentCulture;
      // A run does not start within 5 °C more of a limit.
      double margin = options.NearLimitMargin + (startCheck ? 5 : 0);
      if (Valid(s.Cpu) && s.Cpu!.Value >= options.CpuLimit - margin)
        return string.Format(c, Tr("the processor reached {0:0} °C, near its {1:0} °C limit."), s.Cpu.Value, options.CpuLimit);
      if (Valid(s.Gpu) && s.Gpu!.Value >= options.GpuLimit - margin)
        return string.Format(c, Tr("the graphics card reached {0:0} °C, near its {1:0} °C limit."), s.Gpu.Value, options.GpuLimit);
      if (Valid(s.GpuHotSpot) && s.GpuHotSpot!.Value >= options.GpuHotSpotLimit - margin)
        return string.Format(c, Tr("the graphics card's hot spot reached {0:0} °C, near its {1:0} °C limit."),
          s.GpuHotSpot.Value, options.GpuHotSpotLimit);
      // Above the target only counts once the tuner drives the fan: the
      // user's own setting may well run hotter than the target they want.
      // Measured from the target, or from where the user's own setting
      // settled when that was hotter.
      float baseline = observations.Count > 0 && observations[0].IsBaseline ? observations[0].SteadyTemperature : float.NaN;
      float above = (float.IsFinite(baseline) ? Math.Max(options.TargetTemperature, baseline) : options.TargetTemperature) +
        options.AbortAboveTarget;
      if (!startCheck && phase == FanTunerPhase.Stepping && Valid(s.Source) && s.Source!.Value >= above)
        return string.Format(c, Tr("the temperature reached {0:0} °C, {1:0} °C above the target."),
          s.Source.Value, s.Source.Value - options.TargetTemperature);
      return null;
    }

    private void BeginPhase(FanTunerPhase next, double now) {
      phase = next;
      phaseStart = now;
      times.Clear();
      temperatures.Clear();
      extras.Clear();
      lastFit = null;
      lastFitAt = double.NegativeInfinity;
    }

    private void BeginStep(int index, double now) {
      stepIndex = index;
      BeginPhase(FanTunerPhase.Stepping, now);
      float duty = FanDutyLimits.Clamp(duties[index], control.MinSoftwareValue, control.MaxSoftwareValue,
        calibration, false);
      duty = Math.Max(duty, floor);
      commanded = duty;
      stallSince = null;
      control.SetSoftware(duty);
      message = string.Format(CultureInfo.CurrentCulture, Tr("Step {0} of {1}: fan at {2:0} %"),
        index + 1, duties.Length, duty);
    }

    private void Record(double now, FanTunerSample s) {
      float duty = phase == FanTunerPhase.Stepping && commanded.HasValue ? commanded.Value
        : s.ControlDuty ?? float.NaN;
      if (Valid(s.Source)) {
        times.Add(now);
        temperatures.Add(s.Source!.Value);
        if (seriesCount == series.Length)
          Array.Resize(ref series, series.Length * 2);
        series[seriesCount] = new FanTunerPoint((float)(now - startSeconds), s.Source.Value, duty, s.Rpm, s.PowerWatts);
        seriesCount++;
      }
      extras.Add((now, s.Rpm, s.PowerWatts, s.ControlDuty));
    }

    /// <summary>Whether the phase has settled (or run out of time).</summary>
    private bool StepDone(double now, double minSeconds, double maxSeconds, double skipSeconds) {
      double elapsed = now - phaseStart;
      if (elapsed >= maxSeconds)
        return true;
      if (elapsed < minSeconds)
        return false;
      // Refit every 5 s; fitting is a few thousand exponentials.
      if (now - lastFitAt >= 5) {
        lastFitAt = now;
        lastFit = FitPhase(skipSeconds);
      }
      if (!lastFit.HasValue)
        return false;
      double recent = RecentMean(now, 15);
      // Where it is heading is close, and it has stopped moving: under
      // a tenth of the band per 10 s over the last 40 s.
      return Math.Abs(lastFit.Value.Steady - recent) <= options.SettleBand &&
        Math.Abs(RecentSlope(now, 40)) * 10 <= options.SettleBand * 0.5;
    }

    private FirstOrderFit.Result? FitPhase(double skipSeconds) {
      List<double> t = new List<double>(times.Count);
      List<double> y = new List<double>(times.Count);
      for (int i = 0; i < times.Count; i++) {
        if (times[i] - phaseStart < skipSeconds)
          continue;
        t.Add(times[i]);
        y.Add(temperatures[i]);
      }
      return FirstOrderFit.Fit(t, y);
    }

    /// <summary>The least-squares slope of the readings over the last <paramref name="window"/> seconds, in °C/s.</summary>
    private double RecentSlope(double until, double window) {
      double st = 0, sy = 0, stt = 0, sty = 0;
      int n = 0;
      for (int i = times.Count - 1; i >= 0 && times[i] >= until - window; i--) {
        double t = times[i] - until;
        st += t;
        sy += temperatures[i];
        stt += t * t;
        sty += t * temperatures[i];
        n++;
      }
      double det = n * stt - st * st;
      return n >= 5 && det > 0 ? (n * sty - st * sy) / det : double.PositiveInfinity;
    }

    private double RecentMean(double until, double window) {
      double sum = 0;
      int n = 0;
      for (int i = times.Count - 1; i >= 0; i--) {
        if (times[i] > until)
          continue;
        if (times[i] < until - window)
          break;
        sum += temperatures[i];
        n++;
      }
      return n > 0 ? sum / n : (temperatures.Count > 0 ? temperatures[temperatures.Count - 1] : double.NaN);
    }

    private float BaselineDuty() {
      List<float> values = extras.Where(e => e.Time >= rig.NowSeconds - 30 && e.Duty.HasValue &&
        float.IsFinite(e.Duty.Value)).Select(e => e.Duty!.Value).ToList();
      return values.Count > 0 ? values.Average() : float.NaN;
    }

    private ThermalObservation Observe(double now, float duty, bool baseline) {
      double recent = RecentMean(now, 15);
      bool settled;
      double steady;
      FirstOrderFit.Result? fit = FitPhase(baseline ? 0 : options.StepSkipSeconds);
      if (fit.HasValue && Math.Abs(fit.Value.Steady - recent) <= options.SettleBand) {
        settled = true;
        steady = recent;
      } else if (fit.HasValue) {
        settled = false;
        // A fit far beyond the data is not trusted further than 8 °C.
        steady = Math.Clamp(fit.Value.Steady, recent - 8, recent + 8);
      } else {
        settled = false;
        steady = recent;
      }
      List<float> rpms = extras.Where(e => e.Time >= now - 15 && e.Rpm.HasValue && float.IsFinite(e.Rpm.Value))
        .Select(e => e.Rpm!.Value).OrderBy(v => v).ToList();
      float? rpm = rpms.Count > 0 ? rpms[rpms.Count / 2] : null;
      List<float> powers = extras.Where(e => e.Time >= now - 15 && e.Power.HasValue &&
        float.IsFinite(e.Power.Value)).Select(e => e.Power!.Value).ToList();
      float? power = powers.Count > 0 ? powers.Average() : null;
      float lastT = temperatures.Count > 0 ? (float)temperatures[temperatures.Count - 1] : float.NaN;
      return new ThermalObservation(duty, rpm, (float)steady, power, settled, now - phaseStart, lastT, baseline);
    }

    /// <summary>The steps are done: fit, plan, hand the fan back.</summary>
    private void Complete(double now) {
      List<ThermalObservation> steps = observations.Where(o => !o.IsBaseline).ToList();
      ThermalObservation? baseline = observations.FirstOrDefault(o => o.IsBaseline);
      StopLoad();
      RestoreFan();
      running = false;
      phase = FanTunerPhase.Finished;

      FanAirflowMap map = new FanAirflowMap(observations.Select(o => (o.Duty, o.Rpm)));
      List<ThermalObservation> fitData = new List<ThermalObservation>(steps);
      // The baseline joins the fit when its airflow is known from its speed.
      if (baseline != null && baseline.Rpm.HasValue && map.HasSpeed)
        fitData.Add(baseline);
      Func<ThermalObservation, double> airflow = o =>
        o.Rpm.HasValue && map.HasSpeed ? map.AirflowForRpm(o.Rpm.Value) : map.AirflowAt(o.Duty);

      FanTunerPrediction? before = baseline == null ? null : new FanTunerPrediction(
        BeforeLabel(), baseline.SteadyTemperature, baseline.Duty, baseline.Rpm, true);

      ThermalFitData data = new ThermalFitData(fitData, airflow, Samples(map));
      string? problem;
      bool fitted = model.Fit(data, out problem);
      if (!fitted && chosenModel == null) {
        // The whole-run fit failed: the settled steps alone.
        model = new ResistanceThermalModel();
        fitted = model.Fit(data, out problem);
      }
      if (!fitted || (problem != null && steps.Count < 2)) {
        Finish(FanTunerOutcome.Failed, TrF("No curve could be proposed: {0} The fan has its previous setting back.",
          problem ?? Tr("the model did not fit.")), null, before, null, now);
        return;
      }

      double? power = options.PlanPowerWatts;
      FanCurvePlan plan = FanCurvePlanner.Plan(model, map, SourceIdentifier, options.TargetTemperature,
        options.Margin, floor, control.MaxSoftwareValue, idleTemperature, power, currentCurve);
      List<string> notes = new List<string>(plan.Notes);
      if (problem != null)
        notes.Insert(0, problem);
      if (steps.Any(o => !o.Settled))
        notes.Add(Tr("Some steps had not fully settled; their end temperatures are estimated from the trend."));

      FanTunerPrediction? beforePredicted = null;
      if (PreviousWasCurve && currentCurve != null) {
        FanCurveSource primary = currentCurve.Sources.FirstOrDefault(s => s.Identifier == SourceIdentifier) ??
          currentCurve.Sources[0];
        beforePredicted = FanCurvePlanner.Predict(Tr("Your curve (model)"), t => primary.Evaluate(t), model, map, power);
      } else if (previousMode == ControlMode.Software) {
        float fixedDuty = previousValue;
        beforePredicted = FanCurvePlanner.Predict(Tr("Your fixed speed (model)"), _ => fixedDuty, model, map, power);
      }

      FanCurvePlan final = new FanCurvePlan(plan.Curve, plan.RequiredDuty, plan.Target, plan.Margin,
        plan.TargetReachable, plan.After, notes);
      CultureInfo c = CultureInfo.CurrentCulture;
      string text = plan.TargetReachable
        ? string.Format(c, Tr("Proposed: {0:0} % holds {1:0} °C under this load (predicted {2:0.#} °C)."),
          plan.RequiredDuty, plan.Target, plan.After.Temperature)
        : string.Format(c, Tr("The target of {0:0} °C cannot be held under this load even at full speed."), plan.Target);
      Finish(FanTunerOutcome.Completed, text, final, before, beforePredicted, now);
    }

    /// <summary>Every reading from the baseline on whose airflow is known, for the whole-run fit.</summary>
    private List<ThermalSample> Samples(FanAirflowMap map) {
      List<ThermalSample> list = new List<ThermalSample>(seriesCount);
      for (int i = 0; i < seriesCount; i++) {
        FanTunerPoint p = series[i];
        double airflow;
        if (p.Rpm.HasValue && map.HasSpeed && p.Rpm.Value > 0)
          airflow = map.AirflowForRpm(p.Rpm.Value);
        else if (float.IsFinite(p.Duty))
          airflow = map.AirflowAt(p.Duty);
        else
          continue;
        list.Add(new ThermalSample(p.Seconds, p.Temperature, airflow, p.PowerWatts));
      }
      return list;
    }

    private bool PreviousWasCurve {
      get { return currentCurve != null; }
    }

    private string BeforeLabel() {
      if (currentCurve != null)
        return Tr("Your curve");
      if (previousMode == ControlMode.Software)
        return string.Format(CultureInfo.CurrentCulture, Tr("Your fixed speed ({0:0} %)"), previousValue);
      return Tr("Automatic (motherboard)");
    }

    private void Finish(FanTunerOutcome final, string text, FanCurvePlan? plan, FanTunerPrediction? before,
      FanTunerPrediction? beforePredicted, double now) {
      outcome = final;
      message = text;
      result = new FanTunerResult(final, text, ControlIdentifier, FanName, SourceIdentifier,
        options.TargetTemperature, observations.ToArray(), plan, plan != null ? model : null, before,
        beforePredicted, idleTemperature, started ? now - startSeconds : 0, load?.Description ?? Tr("Your own load"));
      try {
        Maintenance.ApplicationLog.Info("Fan curve tuner, " + ControlIdentifier + ": " + final + ". " + text);
      } catch (Exception) {
      }
      Action<FanCurveTuner>? handler = Finished;
      if (handler != null) {
        try {
          handler(this);
        } catch (Exception) {
        }
      }
    }

    private void Abort(FanTunerOutcome final, string text) {
      if (!running)
        return;
      running = false;
      phase = FanTunerPhase.Finished;
      StopLoad();
      if (final != FanTunerOutcome.Interrupted)
        RestoreFan();
      ThermalObservation? baseline = observations.FirstOrDefault(o => o.IsBaseline);
      FanTunerPrediction? before = baseline == null ? null : new FanTunerPrediction(
        BeforeLabel(), baseline.SteadyTemperature, baseline.Duty, baseline.Rpm, true);
      Finish(final, text, null, before, null, started ? rig.NowSeconds : 0);
    }

    private void StopLoad() {
      if (!loadStarted || load == null)
        return;
      loadStarted = false;
      try {
        load.Stop();
      } catch (Exception) {
        // The load's own safety and timeout still end it.
      }
    }

    /// <summary>Gives the fan its previous setting back, if the run touched it.</summary>
    private void RestoreFan() {
      running = false;
      if (!commanded.HasValue)
        return;
      commanded = null;
      try {
        if (previousMode == ControlMode.Software || currentCurve != null) {
          // A curve takes over again at the next update from here.
          float value = previousMode == ControlMode.Software ? previousValue : control.MaxSoftwareValue;
          control.SetSoftware(FanDutyLimits.Clamp(value, control.MinSoftwareValue, control.MaxSoftwareValue,
            calibration, false));
        } else {
          control.SetDefault();
        }
      } catch (Exception) {
        // Best effort; the fan watchdog still covers a fan left in software control.
      }
    }

    private FanTunerProgress BuildProgress() {
      double now = started ? rig.NowSeconds : 0;
      double elapsed = started ? now - startSeconds : 0;
      double estimate = (options.BaselineMinSeconds + options.BaselineMaxSeconds) / 2 +
        duties.Length * (options.StepMinSeconds + options.StepMaxSeconds) / 2;
      float? duty = phase == FanTunerPhase.Stepping ? commanded : last.ControlDuty;
      return new FanTunerProgress(running, phase, Math.Max(0, stepIndex), duties.Length, duty, last.Source,
        last.Rpm, elapsed, Math.Min(options.MaxSeconds, Math.Max(estimate, elapsed)), message,
        observations.ToArray(), series, seriesCount, outcome, result);
    }
  }
}
