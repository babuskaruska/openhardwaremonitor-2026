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

    /// <summary>The clock for <see cref="RunawaySeconds"/>; tests replace it.</summary>
    internal Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    private readonly IComputer computer;
    private readonly ISettings settings;
    private readonly object sync = new object();
    private FanTuningSession? tuning;
    private readonly SensorIndex index;

    // Keyed by the control sensor's identifier.
    private readonly Dictionary<string, Entry> entries =
      new Dictionary<string, Entry>(StringComparer.Ordinal);

    private sealed class Entry {
      public Entry(FanCurve curve) {
        Curve = curve;
      }

      public FanCurve Curve;
      public readonly FanCurveState State = new FanCurveState();
      public int MissingTicks;
      public DateTime? MissingSinceUtc;
      public bool FailedSafe;
      public bool FailedSafeAtFullSpeed;
      public IControl? DrivenControl;
      public DateTime? HotSinceUtc;
      public bool Overheated;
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
        tuning = session;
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
      lock (sync)
        session = tuning;
      // Tick catches its own exceptions and restores the fan.
      session?.Tick();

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
          if (!index.TryGet(pair.Key, out ISensor? controlSensor) || controlSensor == null)
            continue;
          IControl? control = controlSensor.Control;
          if (control == null)
            continue;

          Entry entry = pair.Value;
          if (session != null && session.IsBusy(pair.Key)) {
            // Detection owns this fan for now; start afresh when it hands back.
            entry.State.Reset();
            entry.MissingTicks = 0;
            entry.MissingSinceUtc = null;
            continue;
          }

          float? temperature = null;
          if (index.TryGet(entry.Curve.SourceSensorIdentifier, out ISensor? source) &&
            source != null)
            temperature = source.Value;
          if (FanSafety.FanSafetyDebug.IsSourceLossActive(Clock()))
            temperature = null;

          if (!temperature.HasValue || !float.IsFinite(temperature.Value)) {
            GuardLostSource(pair.Key, entry, controlSensor, control);
            continue;
          }

          if (entry.FailedSafe) {
            Maintenance.ApplicationLog.Info("Fan curve resumed: " + pair.Key +
              " follows " + entry.Curve.SourceSensorIdentifier + " again.");
            RaiseSource(SourceRecovered, pair.Key, controlSensor, entry, entry.FailedSafeAtFullSpeed);
          }
          entry.MissingTicks = 0;
          entry.MissingSinceUtc = null;
          entry.FailedSafe = false;
          entry.FailedSafeAtFullSpeed = false;

          if (GuardRunaway(pair.Key, entry, control, source!, temperature.Value))
            continue;

          float duty = entry.State.Next(entry.Curve, temperature.Value);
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
        }
      }
    }

    /// <summary>
    /// Whether a fan whose curve lost its sensor goes back to the hardware's
    /// automatic control rather than full speed: graphics card fans, whose
    /// driver reads the card's own temperature.
    /// </summary>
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
      entry.State.Reset();
      entry.HotSinceUtc = null;
      entry.Overheated = false;
      if (LostSourceGoesAutomatic(controlSensor)) {
        entry.FailedSafeAtFullSpeed = false;
        control.SetDefault();
        entry.DrivenControl = null;
        Maintenance.ApplicationLog.Warning("Fan curve fail-safe: " + id +
          " returned to automatic control because " + entry.Curve.SourceSensorIdentifier +
          " stopped reporting.");
      } else {
        entry.FailedSafeAtFullSpeed = true;
        control.SetSoftware(control.MaxSoftwareValue);
        entry.DrivenControl = control;
        Maintenance.ApplicationLog.Warning("Fan curve fail-safe: " + id +
          " went to full speed because " + entry.Curve.SourceSensorIdentifier +
          " stopped reporting.");
      }
      RaiseSource(SourceLost, id, controlSensor, entry, entry.FailedSafeAtFullSpeed);
    }

    private void RaiseSource(EventHandler<FanSourceLostEventArgs>? handler, string id, ISensor controlSensor,
      Entry entry, bool fullSpeed) {
      if (handler == null)
        return;
      string sourceName = entry.Curve.SourceSensorIdentifier;
      if (index.TryGet(entry.Curve.SourceSensorIdentifier, out ISensor? source) && source != null &&
        !string.IsNullOrEmpty(source.Name))
        sourceName = source.Name;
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
    /// The run-away rule (see the class summary). True while the fan is held
    /// at full speed, so the curve must not drive it. Under the lock.
    /// </summary>
    private bool GuardRunaway(string id, Entry entry, IControl control, ISensor source, float temperature) {
      float? limit = RunawayLimit(source);
      if (!limit.HasValue) {
        entry.HotSinceUtc = null;
        entry.Overheated = false;
        return false;
      }
      DateTime now = Clock();
      if (entry.Overheated) {
        if (temperature <= limit.Value - RunawayRecoveryMargin) {
          entry.Overheated = false;
          entry.HotSinceUtc = null;
          entry.State.Reset();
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
      bool belowFull = control.ControlMode != ControlMode.Software ||
        control.SoftwareValue < control.MaxSoftwareValue - 0.5f;
      if (temperature < limit.Value || !belowFull) {
        entry.HotSinceUtc = null;
        return false;
      }
      entry.HotSinceUtc ??= now;
      if ((now - entry.HotSinceUtc.Value).TotalSeconds < RunawaySeconds)
        return false;

      entry.Overheated = true;
      control.SetSoftware(control.MaxSoftwareValue);
      entry.DrivenControl = control;
      entry.State.Reset();
      Maintenance.ApplicationLog.Warning("Fan curve safety: " + id + " went to full speed because " +
        source.Identifier + " (" + (source.Name ?? "") + ") stayed at " +
        temperature.ToString("0", CultureInfo.InvariantCulture) + " °C, at or above " +
        limit.Value.ToString("0", CultureInfo.InvariantCulture) + " °C, for " +
        RunawaySeconds.ToString("0", CultureInfo.InvariantCulture) + " seconds. The curve takes over again below " +
        (limit.Value - RunawayRecoveryMargin).ToString("0", CultureInfo.InvariantCulture) + " °C.");
      try {
        Overheated?.Invoke(this, new FanRunawayEventArgs(id, source.Name ?? source.Identifier.ToString(),
          temperature, limit.Value));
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
      lock (sync)
        session = tuning;
      try {
        session?.Release();
      } catch (Exception) {
        // Best effort during shutdown; the curves below must still be released.
      }

      lock (sync) {
        foreach (Entry entry in entries.Values) {
          IControl? control = entry.DrivenControl;
          entry.DrivenControl = null;
          entry.State.Reset();
          entry.HotSinceUtc = null;
          entry.Overheated = false;
          entry.FailedSafe = false;
          entry.FailedSafeAtFullSpeed = false;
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
