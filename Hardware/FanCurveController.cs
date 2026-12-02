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

namespace OpenHardwareMonitor.Hardware {

  /// <summary>
  /// Drives fan controls from temperature curves, and owns fan detection and
  /// calibration while one runs.
  ///
  /// Open Hardware Monitor could already set a fan to a fixed percentage; this
  /// is the part that was missing - a fan that follows a temperature.
  ///
  /// Safety, in order of importance:
  ///  1. The commanded duty is clamped to the control's own minimum and maximum,
  ///     and a non-zero duty is never below the calibrated minimum that keeps
  ///     the fan turning (or the duty that starts it, when it may be stopped).
  ///  2. If the source sensor stops reporting (no value, not a number, or
  ///     gone) for <see cref="LostSourceSeconds"/> seconds and at least
  ///     <see cref="LostSourceTicks"/> updates, the fan goes to a safe duty
  ///     rather than holding whatever duty the last reading produced: a
  ///     graphics card fan back to the driver's automatic control (the driver
  ///     reads its own temperature), every other fan - processor, pump, case -
  ///     to full speed. <see cref="SourceLost"/> tells the window once; when
  ///     the sensor reports again the curve takes over and
  ///     <see cref="SourceRecovered"/> says so.
  ///  2b. A source of a multi-source curve that stops reporting while others
  ///     still do is left out of the combination, but the duty it last asked
  ///     for stays a floor while it is missing. When that source is the
  ///     curve's processor (package) temperature and it has been missing for
  ///     <see cref="LostCpuSourceSeconds"/> seconds, the fan goes to the same
  ///     safe duty as in 2 until it reports again.
  ///  3. If the temperature a curve follows runs away - a processor within
  ///     <see cref="CpuRunawayMargin"/> °C of its TjMax, a graphics card at
  ///     <see cref="GpuRunawayCelsius"/> °C (hot spot and memory
  ///     <see cref="GpuHotSpotRunawayCelsius"/> °C) - for
  ///     <see cref="RunawaySeconds"/> seconds while the fan is below full
  ///     speed, the fan goes to full speed until the temperature has fallen
  ///     <see cref="RunawayRecoveryMargin"/> °C below that limit; then the
  ///     curve takes over again. <see cref="Overheated"/> tells the window.
  ///  4. <see cref="Release"/> stops a running detection and hands every fan
  ///     this instance drove back to the hardware. The application calls it on
  ///     close and on process exit, so a crash does not leave a fan pinned at a
  ///     fixed speed.
  ///
  /// Detection runs through <see cref="Update"/> rather than beside it, so it is
  /// advanced on the sensor thread under the hardware lock, curves keep their
  /// hands off the fan it is testing, and every exit path that releases curves
  /// also stops it.
  /// </summary>
  public sealed class FanCurveController {

    /// <summary>How long a curve's sensor may be missing before its fan goes to a safe duty.</summary>
    public const double LostSourceSeconds = 5;

    /// <summary>And in at least this many updates, so a single slow update is not a loss.</summary>
    public const int LostSourceTicks = 2;

    /// <summary>
    /// How long the processor (package) source of a multi-source curve may be
    /// missing while other sources report before the fan goes to a safe duty
    /// anyway, as if every source were lost.
    /// </summary>
    public const double LostCpuSourceSeconds = 30;

    /// <summary>Degrees below TjMax at which a processor temperature counts as running away.</summary>
    public const float CpuRunawayMargin = 3;

    /// <summary>A graphics card core temperature that counts as running away.</summary>
    public const float GpuRunawayCelsius = 90;

    /// <summary>The same for a graphics card hot spot (junction) or memory temperature.</summary>
    public const float GpuHotSpotRunawayCelsius = 105;

    /// <summary>How long the temperature must stay at the limit before the fan goes to full speed.</summary>
    public const double RunawaySeconds = 10;

    /// <summary>Degrees below the limit the temperature must fall before the curve takes over again.</summary>
    public const float RunawayRecoveryMargin = 10;

    /// <summary>
    /// Raised on the sensor thread when a fan was sent to full speed because
    /// the temperature its curve follows ran away (see the class summary).
    /// </summary>
    public event EventHandler<FanRunawayEventArgs>? Overheated;

    /// <summary>Raised on the sensor thread, once per loss, when a curve's sensor stopped reporting and its fan went to a safe duty.</summary>
    public event EventHandler<FanSourceLostEventArgs>? SourceLost;

    /// <summary>Raised on the sensor thread when that sensor reports again and the curve takes over.</summary>
    public event EventHandler<FanSourceLostEventArgs>? SourceRecovered;

    /// <summary>
    /// Raised on the sensor thread, once per loss, when one source of a
    /// multi-source curve stopped reporting while others still report: it is
    /// left out and the curve follows the others (<see cref="FanSourceLostEventArgs.FullSpeed"/> is false).
    /// </summary>
    public event EventHandler<FanSourceLostEventArgs>? SourceIgnored;

    /// <summary>The clock for <see cref="RunawaySeconds"/>; tests replace it.</summary>
    internal Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    private readonly IComputer computer;
    private readonly ISettings settings;
    private readonly object sync = new object();
    private FanTuningSession? tuning;
    private FanCurveTuner? curveTuner;
    private readonly SensorIndex index;

    // Keyed by the control sensor's identifier.
    private readonly Dictionary<string, Entry> entries =
      new Dictionary<string, Entry>(StringComparer.Ordinal);

    private sealed class Entry {
      public Entry(FanCurve curve) {
        Curve = curve;
        int n = curve.Sources.Count;
        Temperatures = new float?[n];
        SourceSensors = new ISensor?[n];
        SourceMissingTicks = new int[n];
        SourceMissingSinceUtc = new DateTime?[n];
        SourceDropped = new bool[n];
      }

      public FanCurve Curve;
      public readonly FanCurveRuntime Runtime = new FanCurveRuntime();
      // Per source, reused every update.
      public readonly float?[] Temperatures;
      public readonly ISensor?[] SourceSensors;
      public readonly int[] SourceMissingTicks;
      public readonly DateTime?[] SourceMissingSinceUtc;
      // A source of a multi-source curve lost for good while others report: left out.
      public readonly bool[] SourceDropped;
      // When no source at all reports (see GuardLostSource).
      public int MissingTicks;
      public DateTime? MissingSinceUtc;
      public bool FailedSafe;
      public bool FailedSafeAtFullSpeed;
      public IControl? DrivenControl;
      // When the duty was last written again although it had not changed (see ReassertSeconds).
      public DateTime? ReassertedUtc;
      public DateTime? HotSinceUtc;
      public bool Overheated;
      // The processor source of a multi-source curve missing too long (see GuardLostCpuSource).
      public bool CpuSourceLost;
      // The last update of this fan threw (logged once until it works again).
      public bool UpdateFailed;
    }

    public FanCurveController(IComputer computer, ISettings settings) {
      this.computer = computer ?? throw new ArgumentNullException(nameof(computer));
      this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
      index = new SensorIndex(computer);
      Store = new FanTuningStore(settings);
    }

    /// <summary>Detected pairings and calibrations.</summary>
    public FanTuningStore Store { get; }

    /// <summary>The running or most recent detection, if any.</summary>
    public FanTuningSession? Tuning {
      get {
        lock (sync)
          return tuning;
      }
    }

    /// <summary>
    /// Starts advancing <paramref name="session"/> on every <see cref="Update"/>.
    /// Call under the hardware lock.
    /// </summary>
    public void StartTuning(FanTuningSession session) {
      if (session == null)
        throw new ArgumentNullException(nameof(session));
      lock (sync) {
        if (tuning != null && tuning.IsRunning)
          throw new InvalidOperationException("Fan detection is already running.");
        if (curveTuner != null && curveTuner.IsRunning)
          throw new InvalidOperationException("The fan curve tuner is running.");
        tuning = session;
      }
    }

    /// <summary>The running or most recent curve tuner run, if any.</summary>
    public FanCurveTuner? CurveTuner {
      get {
        lock (sync)
          return curveTuner;
      }
    }

    /// <summary>
    /// Starts advancing the curve tuner on every <see cref="Update"/>. It
    /// never starts on its own: only the user's explicit start on the Fans
    /// page calls this. Call under the hardware lock.
    /// </summary>
    public void StartCurveTuner(FanCurveTuner tuner) {
      if (tuner == null)
        throw new ArgumentNullException(nameof(tuner));
      lock (sync) {
        if (curveTuner != null && curveTuner.IsRunning)
          throw new InvalidOperationException("The fan curve tuner is already running.");
        if (tuning != null && tuning.IsRunning)
          throw new InvalidOperationException("Fan detection is running.");
        curveTuner = tuner;
      }
    }

    private static string SettingKey(ISensor controlSensor) {
      return new Identifier(controlSensor.Identifier, "curve").ToString();
    }

    public bool HasCurve(ISensor controlSensor) {
      return GetCurve(controlSensor) != null;
    }

    public FanCurve? GetCurve(ISensor controlSensor) {
      lock (sync) {
        if (entries.TryGetValue(controlSensor.Identifier.ToString(), out Entry? entry))
          return entry.Curve;
      }
      string key = SettingKey(controlSensor);
      if (settings.Contains(key) &&
        FanCurve.TryParse(settings.GetValue(key, ""), out FanCurve? curve))
        return curve;
      return null;
    }

    public void SetCurve(ISensor controlSensor, FanCurve curve) {
      if (curve == null)
        throw new ArgumentNullException(nameof(curve));
      lock (sync) {
        string id = controlSensor.Identifier.ToString();
        Entry replacement = new Entry(curve);
        // Editing a curve must not make Release forget the fan it drives.
        if (entries.TryGetValue(id, out Entry? existing))
          replacement.DrivenControl = existing.DrivenControl;
        entries[id] = replacement;
        settings.SetValue(SettingKey(controlSensor), curve.Serialize());
      }
    }

    /// <summary>
    /// Stops following a curve. Deliberately does not change the fan: callers
    /// removing a curve are about to choose Default or a manual level themselves.
    /// </summary>
    public void RemoveCurve(ISensor controlSensor) {
      lock (sync) {
        entries.Remove(controlSensor.Identifier.ToString());
        settings.Remove(SettingKey(controlSensor));
      }
    }

    /// <summary>The duty a fixed speed or curve may actually command.</summary>
    public float LimitDuty(ISensor controlSensor, float duty, bool running) {
      IControl? control = controlSensor.Control;
      if (control == null)
        return duty;
      return FanDutyLimits.Clamp(duty, control.MinSoftwareValue, control.MaxSoftwareValue,
        Store.GetCalibration(controlSensor.Identifier.ToString()), running);
    }

    /// <summary>Call after the sensors have been updated.</summary>
    public void Update() {
      // Off: stop detection and hand every fan a curve drove back, every
      // time, so nothing is left driven if the switch flips mid-update.
      if (!FanControlSettings.IsEnabled(settings)) {
        Release();
        return;
      }

      FanTuningSession? session;
      FanCurveTuner? curveTuner;
      lock (sync) {
        session = tuning;
        curveTuner = this.curveTuner;
      }
      // Tick catches its own exceptions and restores the fan.
      session?.Tick();
      curveTuner?.Tick();

      // Reuses the sensor lookup between updates; it is rebuilt only when
      // sensors come or go, which is also when saved curves can appear.
      bool sensorsChanged = index.Refresh();

      lock (sync) {
        // Pick up curves saved in an earlier session as their fans appear.
        if (sensorsChanged) {
          foreach (ISensor controlSensor in index.Sensors) {
            if (controlSensor.Control == null)
              continue;
            string id = controlSensor.Identifier.ToString();
            if (entries.ContainsKey(id))
              continue;
            string key = SettingKey(controlSensor);
            if (settings.Contains(key) &&
              FanCurve.TryParse(settings.GetValue(key, ""), out FanCurve? saved) &&
              saved != null)
              entries[id] = new Entry(saved);
          }
        }

        foreach (KeyValuePair<string, Entry> pair in entries) {
          // One fan whose write fails must not leave the fans after it without an update.
          try {
            if (!index.TryGet(pair.Key, out ISensor? controlSensor) || controlSensor == null)
              continue;
            IControl? control = controlSensor.Control;
            if (control == null)
              continue;

            Entry entry = pair.Value;
            // Unverified hardware without the user's consent: the curve waits
            // and nothing is written, so no fail-safe may claim it acted.
            if (!FanControlSettings.MayWrite(settings, control)) {
              entry.Runtime.Reset();
              entry.MissingTicks = 0;
              entry.MissingSinceUtc = null;
              entry.HotSinceUtc = null;
              entry.FailedSafe = false;
              entry.FailedSafeAtFullSpeed = false;
              entry.DrivenControl = null;
              continue;
            }
            Reassert(entry, control);
            if ((session != null && session.IsBusy(pair.Key)) ||
              (curveTuner != null && curveTuner.IsBusy(pair.Key))) {
              // Detection or the curve tuner owns this fan for now; start afresh when it hands back.
              entry.Runtime.Reset();
              entry.MissingTicks = 0;
              entry.MissingSinceUtc = null;
              continue;
            }

            DateTime now = Clock();
            // A clock set back must not delay the fail-safes until it catches
            // up: their timers start again at the new time.
            if (entry.MissingSinceUtc > now)
              entry.MissingSinceUtc = now;
            if (entry.HotSinceUtc > now)
              entry.HotSinceUtc = now;
            for (int i = 0; i < entry.SourceMissingSinceUtc.Length; i++)
              if (entry.SourceMissingSinceUtc[i] > now)
                entry.SourceMissingSinceUtc[i] = now;
            int valid = ReadSources(pair.Key, entry, controlSensor, now);
            if (valid == 0) {
              GuardLostSource(pair.Key, entry, controlSensor, control);
              continue;
            }

            if (entry.FailedSafe) {
              Maintenance.ApplicationLog.Info("Fan curve resumed: " + pair.Key +
                " follows " + SourceList(entry) + " again.");
              RaiseSource(SourceRecovered, pair.Key, controlSensor, entry, entry.FailedSafeAtFullSpeed);
            }
            entry.MissingTicks = 0;
            entry.MissingSinceUtc = null;
            entry.FailedSafe = false;
            entry.FailedSafeAtFullSpeed = false;

            if (GuardLostCpuSource(pair.Key, entry, controlSensor, control, now))
              continue;

            if (GuardRunaway(pair.Key, entry, control))
              continue;

            float? combined = entry.Runtime.Next(entry.Curve, entry.Temperatures, entry.SourceDropped,
              (now - DateTime.UnixEpoch).TotalSeconds);
            if (!combined.HasValue) {
              GuardLostSource(pair.Key, entry, controlSensor, control);
              continue;
            }
            float duty = combined.Value;
            FanCalibration? calibration = Store.GetCalibration(pair.Key);
            // Turning under this curve since the last update: the running minimum
            // is enough. Otherwise the fan may be stopped and needs its start duty.
            bool running = entry.DrivenControl != null &&
              control.ControlMode == ControlMode.Software && calibration != null &&
              control.SoftwareValue > 0 && control.SoftwareValue >= calibration.MinRunningDuty;
            duty = FanDutyLimits.Clamp(duty, control.MinSoftwareValue,
              control.MaxSoftwareValue, calibration, running);

            // Only write when something changes; every write is a driver call.
            if (control.ControlMode != ControlMode.Software ||
              Math.Abs(control.SoftwareValue - duty) >= 1f)
              control.SetSoftware(duty);

            entry.DrivenControl = control;
          } catch (Exception ex) {
            if (!pair.Value.UpdateFailed)
              Maintenance.ApplicationLog.Warning("Fan curve: updating " + pair.Key + " failed: " + ex.Message);
            pair.Value.UpdateFailed = true;
            continue;
          }
          pair.Value.UpdateFailed = false;
        }
      }
    }

    /// <summary>
    /// Whether a fan whose curve lost its sensor goes back to the hardware's
    /// automatic control rather than full speed: graphics card fans, whose
    /// driver reads the card's own temperature.
    /// </summary>
    /// <summary>
    /// A fan a curve drives gets its duty written again this often even when
    /// it did not change, so a write the hardware dropped does not stay lost.
    /// </summary>
    public const double ReassertSeconds = 30;

    private void Reassert(Entry entry, IControl control) {
      if (!ReferenceEquals(entry.DrivenControl, control) || control.ControlMode != ControlMode.Software ||
        control is not Control real)
        return;
      DateTime now = Clock();
      if (!entry.ReassertedUtc.HasValue || entry.ReassertedUtc > now) {
        entry.ReassertedUtc = now;
        return;
      }
      if ((now - entry.ReassertedUtc.Value).TotalSeconds < ReassertSeconds)
        return;
      entry.ReassertedUtc = now;
      real.Reassert();
    }

    internal static bool LostSourceGoesAutomatic(ISensor controlSensor) {
      HardwareType? type = null;
      try {
        type = controlSensor.Hardware?.HardwareType;
      } catch (Exception) {
      }
      return type == HardwareType.GpuNvidia || type == HardwareType.GpuAti || type == HardwareType.GpuIntel;
    }

    /// <summary>The source sensor gave no usable value this update (see the class summary). Under the lock.</summary>
    private void GuardLostSource(string id, Entry entry, ISensor controlSensor, IControl control) {
      DateTime now = Clock();
      entry.MissingTicks++;
      entry.MissingSinceUtc ??= now;
      if (entry.FailedSafe) {
        // Keep it at full speed (written again only if something changed it).
        if (entry.FailedSafeAtFullSpeed &&
          (control.ControlMode != ControlMode.Software || control.SoftwareValue < control.MaxSoftwareValue - 0.5f)) {
          control.SetSoftware(control.MaxSoftwareValue);
          entry.DrivenControl = control;
        }
        return;
      }
      if (entry.MissingTicks < LostSourceTicks ||
        (now - entry.MissingSinceUtc.Value).TotalSeconds < LostSourceSeconds)
        return;

      entry.FailedSafe = true;
      entry.CpuSourceLost = false;
      entry.Runtime.Reset();
      entry.HotSinceUtc = null;
      entry.Overheated = false;
      if (LostSourceGoesAutomatic(controlSensor)) {
        entry.FailedSafeAtFullSpeed = false;
        control.SetDefault();
        entry.DrivenControl = null;
        Maintenance.ApplicationLog.Warning("Fan curve fail-safe: " + id +
          " returned to automatic control because " + SourceList(entry) +
          (entry.Curve.IsMultiSource ? " all stopped reporting." : " stopped reporting."));
      } else {
        entry.FailedSafeAtFullSpeed = true;
        control.SetSoftware(control.MaxSoftwareValue);
        entry.DrivenControl = control;
        Maintenance.ApplicationLog.Warning("Fan curve fail-safe: " + id +
          " went to full speed because " + SourceList(entry) +
          (entry.Curve.IsMultiSource ? " all stopped reporting." : " stopped reporting."));
      }
      RaiseSource(SourceLost, id, controlSensor, entry, entry.FailedSafeAtFullSpeed);
    }

    /// <summary>
    /// The processor rule of a multi-source curve: while its processor
    /// (package) source is missing the other sources drive the fan, never
    /// below the lost source's last duty (see <see cref="FanCurveRuntime"/>);
    /// once it has been missing for <see cref="LostCpuSourceSeconds"/>
    /// seconds (and <see cref="LostSourceTicks"/> updates), the fan goes to
    /// the same safe duty as when every source is lost, until it reports
    /// again. True while the fan is held there. Under the lock.
    /// </summary>
    private bool GuardLostCpuSource(string id, Entry entry, ISensor controlSensor, IControl control, DateTime now) {
      int cpu = PrimaryCpuSource(entry);
      DateTime? since = cpu >= 0 ? entry.SourceMissingSinceUtc[cpu] : null;
      bool lost = cpu >= 0 && !entry.Temperatures[cpu].HasValue && since.HasValue &&
        entry.SourceMissingTicks[cpu] >= LostSourceTicks && (now - since.Value).TotalSeconds >= LostCpuSourceSeconds;
      bool automatic = LostSourceGoesAutomatic(controlSensor);
      if (!lost) {
        if (entry.CpuSourceLost) {
          entry.CpuSourceLost = false;
          Maintenance.ApplicationLog.Info("Fan curve resumed: " + id + " follows its curve again; the processor " +
            "temperature reports again.");
          RaiseSource(SourceRecovered, id, controlSensor, entry, !automatic);
        }
        return false;
      }
      if (!entry.CpuSourceLost) {
        entry.CpuSourceLost = true;
        entry.HotSinceUtc = null;
        entry.Overheated = false;
        Maintenance.ApplicationLog.Warning("Fan curve fail-safe: " + id + (automatic
          ? " returned to automatic control because " : " went to full speed because ") +
          entry.Curve.Sources[cpu].Identifier + ", its processor temperature, stopped reporting for " +
          LostCpuSourceSeconds.ToString("0", CultureInfo.InvariantCulture) + " seconds.");
        if (automatic) {
          control.SetDefault();
          entry.DrivenControl = null;
        }
        EventHandler<FanSourceLostEventArgs>? handler = SourceLost;
        if (handler != null) {
          try {
            handler(this, new FanSourceLostEventArgs(id, controlSensor.Name ?? id, entry.Curve.Sources[cpu].Identifier,
              SourceNames(entry, cpu), !automatic));
          } catch (Exception ex) {
            Maintenance.ApplicationLog.Warning("A fan safety notice failed: " + ex.Message);
          }
        }
      }
      // Keep it at full speed (written again only if something changed it).
      if (!automatic &&
        (control.ControlMode != ControlMode.Software || control.SoftwareValue < control.MaxSoftwareValue - 0.5f)) {
        control.SetSoftware(control.MaxSoftwareValue);
        entry.DrivenControl = control;
      }
      return true;
    }

    /// <summary>
    /// The index of the processor temperature a multi-source curve follows
    /// (the package or Tctl reading when it follows several), or -1; a
    /// single-source curve has the plain fail-safe.
    /// </summary>
    private static int PrimaryCpuSource(Entry entry) {
      IReadOnlyList<FanCurveSource> sources = entry.Curve.Sources;
      if (sources.Count < 2)
        return -1;
      int first = -1;
      for (int i = 0; i < sources.Count; i++) {
        if (!IsCpuTemperature(entry.SourceSensors[i], sources[i].Identifier))
          continue;
        string name = entry.SourceSensors[i]?.Name ?? "";
        if (name.IndexOf("package", StringComparison.OrdinalIgnoreCase) >= 0 ||
          name.IndexOf("tctl", StringComparison.OrdinalIgnoreCase) >= 0)
          return i;
        if (first < 0)
          first = i;
      }
      return first;
    }

    /// <summary>A processor temperature, from its hardware or, when that is unknown (or the sensor is gone), its identifier.</summary>
    internal static bool IsCpuTemperature(ISensor? sensor, string identifier) {
      HardwareType? type = null;
      if (sensor != null) {
        if (sensor.SensorType != SensorType.Temperature)
          return false;
        try {
          type = sensor.Hardware?.HardwareType;
        } catch (Exception) {
        }
      }
      if (type.HasValue)
        return type == HardwareType.CPU;
      string root = identifier.TrimStart('/');
      int slash = root.IndexOf('/');
      return slash > 0 && root.Substring(0, slash).EndsWith("cpu", StringComparison.OrdinalIgnoreCase) &&
        identifier.IndexOf("/temperature/", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private void RaiseSource(EventHandler<FanSourceLostEventArgs>? handler, string id, ISensor controlSensor,
      Entry entry, bool fullSpeed) {
      if (handler == null)
        return;
      string sourceName = SourceNames(entry, null);
      try {
        handler(this, new FanSourceLostEventArgs(id, controlSensor.Name ?? id,
          entry.Curve.SourceSensorIdentifier, sourceName, fullSpeed));
      } catch (Exception ex) {
        Maintenance.ApplicationLog.Warning("A fan safety notice failed: " + ex.Message);
      }
    }

    /// <summary>
    /// The temperature at which <paramref name="source"/> counts as running
    /// away, or null when the rule does not apply (not a processor or
    /// graphics card temperature).
    /// </summary>
    internal static float? RunawayLimit(ISensor source) {
      if (source.SensorType != SensorType.Temperature)
        return null;
      HardwareType? type = null;
      try {
        type = source.Hardware?.HardwareType;
      } catch (Exception) {
      }
      string root = source.Identifier.ToString().TrimStart('/');
      int slash = root.IndexOf('/');
      if (slash >= 0)
        root = root.Substring(0, slash);
      bool cpu = type == HardwareType.CPU ||
        (type == null && root.EndsWith("cpu", StringComparison.OrdinalIgnoreCase));
      bool gpu = type == HardwareType.GpuNvidia || type == HardwareType.GpuAti || type == HardwareType.GpuIntel ||
        (type == null && root.EndsWith("gpu", StringComparison.OrdinalIgnoreCase));
      if (cpu) {
        float tjMax = Diagnostics.DiagnosticThresholds.CpuDefaultTjMax;
        try {
          if (source.Parameters != null)
            tjMax = Diagnostics.DiagnosticAnalyzer.GetTjMax(source);
        } catch (Exception) {
        }
        return tjMax - CpuRunawayMargin;
      }
      if (gpu) {
        string name = source.Name ?? "";
        return name.IndexOf("hot spot", StringComparison.OrdinalIgnoreCase) >= 0 ||
          name.IndexOf("hotspot", StringComparison.OrdinalIgnoreCase) >= 0 ||
          name.IndexOf("junction", StringComparison.OrdinalIgnoreCase) >= 0 ||
          name.IndexOf("memory", StringComparison.OrdinalIgnoreCase) >= 0
          ? GpuHotSpotRunawayCelsius : GpuRunawayCelsius;
      }
      return null;
    }

    /// <summary>
    /// Reads every source of the entry's curve into <c>entry.Temperatures</c>
    /// and applies the per-source loss rule: a source of a multi-source curve
    /// that gives no usable value for <see cref="LostSourceSeconds"/> and
    /// <see cref="LostSourceTicks"/> updates while another source still
    /// reports is dropped (left out) until it reports again; while it is
    /// missing, the duty it last asked for stays a floor (see
    /// <see cref="FanCurveRuntime.Next"/>). Returns how many sources report.
    /// Under the lock.
    /// </summary>
    private int ReadSources(string id, Entry entry, ISensor controlSensor, DateTime now) {
      bool debugLoss = FanSafety.FanSafetyDebug.IsSourceLossActive(now);
      IReadOnlyList<FanCurveSource> sources = entry.Curve.Sources;
      int valid = 0;
      for (int i = 0; i < sources.Count; i++) {
        float? temperature = null;
        ISensor? source = null;
        if (index.TryGet(sources[i].Identifier, out source) && source != null)
          temperature = source.Value;
        if (debugLoss || !temperature.HasValue || !float.IsFinite(temperature.Value))
          temperature = null;
        entry.SourceSensors[i] = source;
        entry.Temperatures[i] = temperature;
        if (temperature.HasValue) {
          valid++;
          entry.SourceMissingTicks[i] = 0;
          entry.SourceMissingSinceUtc[i] = null;
          if (entry.SourceDropped[i]) {
            entry.SourceDropped[i] = false;
            Maintenance.ApplicationLog.Info("Fan curve source back: " + id + " follows " +
              sources[i].Identifier + " again.");
          }
        } else {
          entry.SourceMissingTicks[i]++;
          entry.SourceMissingSinceUtc[i] ??= now;
        }
      }
      if (valid == 0 || sources.Count < 2)
        return valid;

      for (int i = 0; i < sources.Count; i++) {
        if (entry.Temperatures[i].HasValue || entry.SourceDropped[i] ||
          entry.SourceMissingTicks[i] < LostSourceTicks ||
          (now - entry.SourceMissingSinceUtc[i]!.Value).TotalSeconds < LostSourceSeconds)
          continue;
        entry.SourceDropped[i] = true;
        Maintenance.ApplicationLog.Warning("Fan curve source lost: " + id + " leaves out " +
          sources[i].Identifier + ", which stopped reporting, and follows its other sources, never below the duty " +
          "the lost one last asked for.");
        EventHandler<FanSourceLostEventArgs>? handler = SourceIgnored;
        if (handler != null) {
          try {
            handler(this, new FanSourceLostEventArgs(id, controlSensor.Name ?? id, sources[i].Identifier,
              SourceNames(entry, i), false));
          } catch (Exception ex) {
            Maintenance.ApplicationLog.Warning("A fan safety notice failed: " + ex.Message);
          }
        }
      }
      return valid;
    }

    /// <summary>The identifiers of the entry's sources, for the log.</summary>
    private static string SourceList(Entry entry) {
      IReadOnlyList<FanCurveSource> sources = entry.Curve.Sources;
      if (sources.Count == 1)
        return sources[0].Identifier;
      string[] ids = new string[sources.Count];
      for (int i = 0; i < ids.Length; i++)
        ids[i] = sources[i].Identifier;
      return string.Join(", ", ids);
    }

    /// <summary>Display names of the entry's sources (or of one), for notices.</summary>
    private string SourceNames(Entry entry, int? only) {
      IReadOnlyList<FanCurveSource> sources = entry.Curve.Sources;
      List<string> names = new List<string>();
      for (int i = 0; i < sources.Count; i++) {
        if (only.HasValue && only.Value != i)
          continue;
        string name = sources[i].Identifier;
        if (index.TryGet(sources[i].Identifier, out ISensor? source) && source != null &&
          !string.IsNullOrEmpty(source.Name))
          name = source.Name;
        names.Add(name);
      }
      if (names.Count <= 1)
        return names.Count == 1 ? names[0] : "";
      return string.Join(", ", names.GetRange(0, names.Count - 1)) + " and " + names[names.Count - 1];
    }

    /// <summary>
    /// The run-away rule (see the class summary), over every source that
    /// reports: the source nearest (or furthest over) its limit decides. True
    /// while the fan is held at full speed, so the curve must not drive it.
    /// Under the lock.
    /// </summary>
    private bool GuardRunaway(string id, Entry entry, IControl control) {
      ISensor? source = null;
      float temperature = 0, limitValue = 0;
      float worst = float.NegativeInfinity;
      bool unknownLimitedSource = false;
      for (int i = 0; i < entry.Temperatures.Length; i++) {
        ISensor? candidate = entry.SourceSensors[i];
        if (candidate == null)
          continue;
        float? limit = RunawayLimit(candidate);
        if (!limit.HasValue)
          continue;
        float? t = entry.Temperatures[i];
        if (!t.HasValue) {
          // A limited source that is missing but not dropped yet: it may be the hot one.
          if (!entry.SourceDropped[i])
            unknownLimitedSource = true;
          continue;
        }
        float excess = t.Value - limit.Value;
        if (excess > worst) {
          worst = excess;
          source = candidate;
          temperature = t.Value;
          limitValue = limit.Value;
        }
      }

      if (entry.Overheated) {
        if (source != null && !unknownLimitedSource && worst <= -RunawayRecoveryMargin) {
          entry.Overheated = false;
          entry.HotSinceUtc = null;
          entry.Runtime.Reset();
          Maintenance.ApplicationLog.Info("Fan curve resumed: " + id + " follows its curve again; " +
            source.Identifier + " is down to " + temperature.ToString("0", CultureInfo.InvariantCulture) + " °C.");
          return false;
        }
        // Keep it at full speed (written again only if something changed it).
        if (control.ControlMode != ControlMode.Software || control.SoftwareValue < control.MaxSoftwareValue - 0.5f)
          control.SetSoftware(control.MaxSoftwareValue);
        entry.DrivenControl = control;
        return true;
      }
      if (source == null) {
        entry.HotSinceUtc = null;
        return false;
      }

      DateTime now = Clock();
      bool belowFull = control.ControlMode != ControlMode.Software ||
        control.SoftwareValue < control.MaxSoftwareValue - 0.5f;
      if (worst < 0 || !belowFull) {
        entry.HotSinceUtc = null;
        return false;
      }
      entry.HotSinceUtc ??= now;
      if ((now - entry.HotSinceUtc.Value).TotalSeconds < RunawaySeconds)
        return false;

      entry.Overheated = true;
      control.SetSoftware(control.MaxSoftwareValue);
      entry.DrivenControl = control;
      entry.Runtime.Reset();
      Maintenance.ApplicationLog.Warning("Fan curve safety: " + id + " went to full speed because " +
        source.Identifier + " (" + (source.Name ?? "") + ") stayed at " +
        temperature.ToString("0", CultureInfo.InvariantCulture) + " °C, at or above " +
        limitValue.ToString("0", CultureInfo.InvariantCulture) + " °C, for " +
        RunawaySeconds.ToString("0", CultureInfo.InvariantCulture) + " seconds. The curve takes over again below " +
        (limitValue - RunawayRecoveryMargin).ToString("0", CultureInfo.InvariantCulture) + " °C.");
      try {
        Overheated?.Invoke(this, new FanRunawayEventArgs(id, source.Name ?? source.Identifier.ToString(),
          temperature, limitValue));
      } catch (Exception ex) {
        Maintenance.ApplicationLog.Warning("A fan safety notice failed: " + ex.Message);
      }
      return true;
    }

    /// <summary>
    /// Stops a running detection and hands every fan this instance has driven
    /// back to the hardware. Safe to call more than once and from any thread.
    /// </summary>
    public void Release() {
      FanTuningSession? session;
      FanCurveTuner? curveTuner;
      lock (sync) {
        session = tuning;
        curveTuner = this.curveTuner;
      }
      try {
        session?.Release();
      } catch (Exception) {
        // Best effort during shutdown; the curves below must still be released.
      }
      try {
        curveTuner?.Release();
      } catch (Exception) {
        // The same.
      }

      lock (sync) {
        foreach (Entry entry in entries.Values) {
          IControl? control = entry.DrivenControl;
          entry.DrivenControl = null;
          entry.Runtime.Reset();
          entry.HotSinceUtc = null;
          entry.Overheated = false;
          entry.FailedSafe = false;
          entry.FailedSafeAtFullSpeed = false;
          entry.CpuSourceLost = false;
          entry.MissingTicks = 0;
          entry.MissingSinceUtc = null;
          if (control == null)
            continue;
          try {
            control.SetDefault();
          } catch (Exception) {
            // Best effort during shutdown; one failure must not stop the rest.
          }
        }
      }
    }
  }

  /// <summary>A curve whose sensor stopped reporting (or reports again); see <see cref="FanCurveController"/>.</summary>
  public sealed class FanSourceLostEventArgs : EventArgs {
    public FanSourceLostEventArgs(string controlIdentifier, string fanName, string sourceIdentifier,
      string sourceName, bool fullSpeed) {
      ControlIdentifier = controlIdentifier;
      FanName = fanName;
      SourceIdentifier = sourceIdentifier;
      SourceName = sourceName;
      FullSpeed = fullSpeed;
    }

    public string ControlIdentifier { get; }
    public string FanName { get; }
    public string SourceIdentifier { get; }
    public string SourceName { get; }

    /// <summary>True when the fan went to full speed, false when it went back to automatic control.</summary>
    public bool FullSpeed { get; }
  }

  /// <summary>A fan sent to full speed by the run-away rule of <see cref="FanCurveController"/>.</summary>
  public sealed class FanRunawayEventArgs : EventArgs {
    public FanRunawayEventArgs(string controlIdentifier, string sensorName, float temperature, float limit) {
      ControlIdentifier = controlIdentifier;
      SensorName = sensorName;
      Temperature = temperature;
      Limit = limit;
    }

    public string ControlIdentifier { get; }
    public string SensorName { get; }
    public float Temperature { get; }
    public float Limit { get; }
  }
}
