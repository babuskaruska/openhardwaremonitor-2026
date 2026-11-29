/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>One component's live state on the sensor thread.</summary>
  internal sealed class ComponentRuntime {

    public ComponentRuntime(ComponentBinding binding, ComponentRecord record) {
      Binding = binding;
      Record = record;
      for (int i = 0; i < Accumulators.Length; i++) {
        Accumulators[i] = new BandAccumulator();
        dwell[i] = CoolingThresholds.DwellSeconds(binding.Kind, (LoadBand)i);
      }
      slopeLimit = CoolingThresholds.SlopeLimit(binding.Kind);
      Reset();
    }

    public readonly ComponentBinding Binding;
    public readonly ComponentRecord Record;
    public readonly BandAccumulator[] Accumulators = new BandAccumulator[CoolingBands.Count];
    private readonly double[] dwell = new double[CoolingBands.Count];
    private readonly double slopeLimit;

    public double SmoothedLoad;

    /// <summary>The current band, or -1 before the first reading.</summary>
    public int Band;
    public DateTime BandSince;

    private DateTime lastValid;
    private DateTime blockStart;
    private double blockSum;
    private int blockCount;
    private double previousBlock;
    private bool slopeOk;

    /// <summary>Forgets the band and slope history (after a gap or a clock jump).</summary>
    public void Reset() {
      SmoothedLoad = double.NaN;
      Band = -1;
      ResetBlocks();
    }

    private void ResetBlocks() {
      blockSum = 0;
      blockCount = 0;
      previousBlock = double.NaN;
      slopeOk = false;
    }

    public bool HasData {
      get {
        foreach (BandAccumulator accumulator in Accumulators)
          if (!accumulator.IsEmpty)
            return true;
        return false;
      }
    }

    /// <summary>
    /// One update. Returns the band when the sample was steady and counted
    /// (or would have been, with <paramref name="record"/> false), else -1.
    /// </summary>
    public int Step(DateTime utc, double dt, double ambient, bool record) {
      ComponentBinding b = Binding;
      double temperature = Read(b.Temperature, CoolingThresholds.MinTemperature, CoolingThresholds.MaxTemperature);
      if (double.IsNaN(temperature))
        return -1;   // a missed reading; a long run of them starts the wait over below
      if (Band >= 0 && (utc - lastValid).TotalSeconds > CoolingThresholds.MaxSampleGapSeconds)
        Reset();
      lastValid = utc;
      Record.LastSeenUtc = utc;

      double load;
      if (b.Load == null && b.ExtraLoad == null) {
        load = 0;   // no load signal at all: one band for everything
      } else {
        double first = Read(b.Load, 0, 100.5);
        double second = Read(b.ExtraLoad, 0, 100.5);
        load = double.IsNaN(first) ? second : double.IsNaN(second) ? first : Math.Max(first, second);
        if (double.IsNaN(load))
          return -1;
      }

      if (double.IsNaN(SmoothedLoad))
        SmoothedLoad = load;
      else
        SmoothedLoad += (load - SmoothedLoad) * (dt / (CoolingThresholds.LoadSmoothingSeconds + dt));

      int band = Band < 0 ? RawBand(SmoothedLoad) : Hysteresis(Band, SmoothedLoad);
      if (band != Band) {
        Band = band;
        BandSince = utc;
        ResetBlocks();
      }

      // The slope check: means of consecutive 30 s blocks must agree.
      if (blockCount == 0)
        blockStart = utc;
      blockSum += temperature;
      blockCount++;
      if ((utc - blockStart).TotalSeconds >= CoolingThresholds.SlopeBlockSeconds) {
        double mean = blockSum / blockCount;
        slopeOk = !double.IsNaN(previousBlock) && Math.Abs(mean - previousBlock) <= slopeLimit;
        previousBlock = mean;
        blockSum = 0;
        blockCount = 0;
      }

      if (!slopeOk || (utc - BandSince).TotalSeconds < dwell[Band])
        return -1;

      if (record) {
        double secondary = Read(b.Secondary, CoolingThresholds.MinTemperature, CoolingThresholds.MaxTemperature);
        Accumulators[Band].Add(Math.Min(dt, CoolingThresholds.MaxSampleWeightSeconds), temperature, ambient,
          Read(b.Power, 0, 2000), Read(b.Fan, 0, 30000), Read(b.Duty, 0, 100.5),
          double.IsNaN(secondary) ? double.NaN : secondary - temperature, load);
      }
      return Band;
    }

    internal static double Read(ISensor? sensor, double min, double max) {
      if (sensor == null)
        return double.NaN;
      float? value = sensor.Value;
      if (!value.HasValue)
        return double.NaN;
      float v = value.Value;
      return float.IsNaN(v) || v < min || v > max ? double.NaN : v;
    }

    internal static int RawBand(double load) {
      double[] edges = CoolingThresholds.BandEdges;
      int band = 0;
      while (band < edges.Length && load >= edges[band])
        band++;
      return band;
    }

    /// <summary>Moves a band only once the load is past an edge by its hysteresis.</summary>
    internal static int Hysteresis(int band, double load) {
      double[] edges = CoolingThresholds.BandEdges;
      double[] h = CoolingThresholds.BandHysteresis;
      while (band < edges.Length && load >= edges[band] + h[band])
        band++;
      while (band > 0 && load < edges[band - 1] - h[band - 1])
        band--;
      return band;
    }

    /// <summary>Today's statistics as a day record, or null when empty.</summary>
    public DayRecord? Snapshot(DateTime date, int epoch) {
      if (!HasData)
        return null;
      BandDay?[] bands = new BandDay?[CoolingBands.Count];
      for (int i = 0; i < bands.Length; i++)
        bands[i] = Accumulators[i].Snapshot();
      return new DayRecord(date, epoch, bands);
    }

    public void ClearAccumulators() {
      foreach (BandAccumulator accumulator in Accumulators)
        accumulator.Reset();
    }
  }

  /// <summary>
  /// The sensor-thread half of the engine: finds components, follows their
  /// load bands and steady state, and adds steady samples to today's
  /// accumulators. Closes days into the history. Not thread-safe; the
  /// service calls it under its lock.
  /// </summary>
  internal sealed class CoolingSampler {

    /// <summary>Without an idle moment, the room sensor is chosen after this long, s.</summary>
    internal const double AmbientPickTimeout = 1800;

    /// <summary>The idle time that lets the room sensor be chosen, s.</summary>
    internal const double AmbientPickIdle = 120;

    /// <summary>How long a remembered room sensor may be missing before another replaces it, s.</summary>
    internal const double AmbientReplaceAfter = 6 * 3600;

    private readonly IComputer computer;
    private readonly SensorIndex index;
    private readonly TimeZoneInfo zone;
    private readonly List<ComponentRuntime> runtimes = new List<ComponentRuntime>();
    private readonly List<ComponentBinding> bindings = new List<ComponentBinding>();
    private readonly List<AmbientCandidate> candidates = new List<AmbientCandidate>();
    private CoolingHistory history;
    private ISensor? ambient;
    private int indexVersion = -1;
    private bool hasLast;
    private DateTime last;
    private DateTime dayStartUtc;
    private DateTime dayEndUtc;
    private DateTime currentDate;
    private bool ambientPending;
    private double pendingSeconds;
    private double idleSeconds;
    private double missingSeconds;

    public CoolingSampler(IComputer computer, CoolingHistory history, TimeZoneInfo zone) {
      this.computer = computer;
      this.history = history;
      this.zone = zone;
      index = new SensorIndex(computer);
    }

    /// <summary>Raised (under the service lock) when a day closed or the history changed shape.</summary>
    public Action? HistoryChanged;

    public IReadOnlyList<ComponentRuntime> Runtimes {
      get { return runtimes; }
    }

    public DateTime CurrentDate {
      get { return currentDate; }
    }

    public bool HasDay {
      get { return hasLast; }
    }

    public ISensor? Ambient {
      get { return ambient; }
    }

    public bool AmbientPending {
      get { return ambientPending; }
    }

    /// <summary>Switches to another history (after loading or a reset), dropping live state.</summary>
    public void Attach(CoolingHistory value) {
      history = value;
      runtimes.Clear();
      indexVersion = -1;
      hasLast = false;
      ambient = null;
      ambientPending = false;
    }

    /// <summary>Forgets the timing state, as after sleep: the next sample only starts timing.</summary>
    public void Pause() {
      hasLast = false;
      foreach (ComponentRuntime runtime in runtimes)
        runtime.Reset();
    }

    public void Sample(DateTime utc) {
      if (index.Refresh() || index.Version != indexVersion)
        Rebuild(utc);

      if (!hasLast) {
        hasLast = true;
        last = utc;
        if (utc < dayStartUtc || utc >= dayEndUtc)
          RollDay(utc);
        return;
      }

      double dt = (utc - last).TotalSeconds;
      if (dt <= 0 && dt > -1)
        return;   // the same moment again
      last = utc;
      if (utc < dayStartUtc || utc >= dayEndUtc)
        RollDay(utc);
      if (dt < 0 || dt > CoolingThresholds.MaxSampleGapSeconds) {
        // Sleep, a hang or a clock change: start every wait over.
        foreach (ComponentRuntime runtime in runtimes)
          runtime.Reset();
        return;
      }

      UpdateAmbient(dt);
      double ambientValue = ComponentRuntime.Read(ambient, CoolingThresholds.MinAmbient,
        CoolingThresholds.MaxAmbient);
      bool record = !ambientPending;
      bool allIdle = runtimes.Count > 0;
      for (int i = 0; i < runtimes.Count; i++) {
        ComponentRuntime runtime = runtimes[i];
        runtime.Step(utc, dt, ambientValue, record);
        if (runtime.Band != (int)LoadBand.Idle)
          allIdle = false;
      }
      idleSeconds = allIdle ? idleSeconds + dt : 0;
    }

    // ---- days -------------------------------------------------------------------

    private void RollDay(DateTime utc) {
      if (runtimes.Count > 0)
        FlushDay();
      DateTime local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
      currentDate = local.Date;
      dayStartUtc = ToUtc(currentDate);
      dayEndUtc = ToUtc(currentDate.AddDays(1));
      if (dayStartUtc > utc)
        dayStartUtc = utc;
      if (dayEndUtc <= utc)
        dayEndUtc = utc.AddHours(1);
    }

    /// <summary>The UTC moment a local date starts (skipping a time that does not exist).</summary>
    private DateTime ToUtc(DateTime localDate) {
      DateTime t = DateTime.SpecifyKind(localDate, DateTimeKind.Unspecified);
      for (int i = 0; i < 6 && zone.IsInvalidTime(t); i++)
        t = t.AddMinutes(30);
      try {
        return TimeZoneInfo.ConvertTimeToUtc(t, zone);
      } catch (ArgumentException) {
        return DateTime.SpecifyKind(t, DateTimeKind.Utc);
      }
    }

    /// <summary>Moves today's accumulators into the history and clears them.</summary>
    public void FlushDay() {
      bool changed = false;
      foreach (ComponentRuntime runtime in runtimes) {
        DayRecord? day = runtime.Snapshot(currentDate, history.AmbientEpoch);
        if (day == null)
          continue;
        runtime.Record.AddDay(day);
        runtime.ClearAccumulators();
        changed = true;
      }
      if (changed)
        HistoryChanged?.Invoke();
    }

    /// <summary>Today's not yet closed statistics per component.</summary>
    public Dictionary<ComponentRecord, DayRecord> SnapshotToday() {
      Dictionary<ComponentRecord, DayRecord> today = new Dictionary<ComponentRecord, DayRecord>();
      foreach (ComponentRuntime runtime in runtimes) {
        DayRecord? day = runtime.Snapshot(currentDate, history.AmbientEpoch);
        if (day != null)
          today[runtime.Record] = day;
      }
      return today;
    }

    // ---- components -------------------------------------------------------------

    private void Rebuild(DateTime utc) {
      if (hasLast && runtimes.Count > 0)
        FlushDay();
      indexVersion = index.Version;
      if (currentDate == default)
        currentDate = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).Date;

      CoolingDetector.Detect(computer, bindings, candidates);
      runtimes.Clear();
      foreach (ComponentBinding binding in bindings) {
        ComponentRecord? record = history.Find(binding.Id);
        if (record == null) {
          record = new ComponentRecord(binding.Id, binding.Kind) {
            FirstSeen = currentDate,
            BaselineStart = currentDate
          };
          history.Components.Add(record);
        }
        record.Name = binding.Name;
        record.HardwareName = binding.HardwareName;
        record.SensorName = binding.Temperature.Name;
        record.SecondaryName = binding.Secondary?.Name;
        record.FanName = binding.Fan?.Name;
        record.HasPower = binding.Power != null;
        record.LastSeenUtc = utc;
        runtimes.Add(new ComponentRuntime(binding, record));
      }
      ResolveAmbient(utc);
      HistoryChanged?.Invoke();
    }

    private void ResolveAmbient(DateTime utc) {
      ambient = null;
      ambientPending = false;
      if (history.AmbientId != null && index.TryGet(history.AmbientId, out ISensor? remembered) &&
        remembered != null) {
        ambient = remembered;
        missingSeconds = 0;
        return;
      }
      if (candidates.Count == 0)
        return;
      // Never chosen, or the remembered one is gone: wait for a quiet moment.
      ambientPending = history.AmbientId == null;
      pendingSeconds = 0;
      idleSeconds = 0;
    }

    private void UpdateAmbient(double dt) {
      if (ambientPending) {
        pendingSeconds += dt;
        if (idleSeconds >= AmbientPickIdle || pendingSeconds >= AmbientPickTimeout)
          PickAmbient(pendingSeconds >= AmbientPickTimeout);
        return;
      }
      if (ambient == null && history.AmbientId != null && candidates.Count > 0) {
        missingSeconds += dt;
        if (missingSeconds >= AmbientReplaceAfter)
          PickAmbient(true);
      }
    }

    /// <summary>
    /// Chooses the room sensor: the best name (ambient, then system or case,
    /// then board), and among equals the coolest reading at a quiet moment,
    /// which is the one least heated by the processor and graphics card.
    /// </summary>
    private void PickAmbient(bool giveUpIfNone) {
      AmbientCandidate? best = null;
      double bestValue = double.NaN;
      foreach (AmbientCandidate candidate in candidates) {
        double value = ComponentRuntime.Read(candidate.Sensor, CoolingThresholds.MinAmbient,
          CoolingThresholds.MaxAmbient);
        if (double.IsNaN(value))
          continue;
        if (best == null || candidate.Priority > best.Priority ||
          (candidate.Priority == best.Priority && value < bestValue)) {
          best = candidate;
          bestValue = value;
        }
      }
      if (best == null) {
        if (giveUpIfNone)
          ambientPending = false;   // no usable reading: learn without a room sensor this time
        return;
      }

      bool replacing = history.AmbientId != null;
      // Found later than the first components (hardware access came later):
      // their baselines were learned without a room reference.
      bool late = !replacing && history.Components.Exists(r => r.Days.Count > 0);
      ambient = best.Sensor;
      ambientPending = false;
      missingSeconds = 0;
      history.AmbientId = best.Sensor.Identifier.ToString();
      history.AmbientName = best.Sensor.Name;
      if (replacing || late) {
        // Rises against another reference are not comparable: every baseline starts over.
        FlushDay();
        if (replacing)
          history.AmbientEpoch++;
        EventRecord e = new EventRecord(last, CoolingEventKind.AmbientChanged, null,
          (replacing ? "Room temperature now from " : "Room temperature sensor found: ") + best.Sensor.Name) {
          LocalDate = currentDate
        };
        history.Events.Add(e);
        foreach (ComponentRecord record in history.Components) {
          record.BaselineStart = currentDate;
          record.BaselineFromUser = false;
        }
      }
      HistoryChanged?.Invoke();
    }
  }
}
