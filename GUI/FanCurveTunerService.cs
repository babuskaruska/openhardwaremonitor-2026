/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The fan curve tuner for the Fans page: checks a fan can be tuned, builds
  /// the run from the sensors, the fan's calibration and (if chosen) the
  /// stress test, starts it on the sensor thread under the hardware lock, and
  /// applies or reverts the result. It never starts a run by itself.
  /// </summary>
  internal sealed class FanCurveTunerService : IFanCurveTunerHost {

    // The tuner reads once a second however slow the chosen interval is.
    private const int TunerIntervalMilliseconds = 1000;

    private readonly Control owner;
    private readonly IComputer computer;
    private readonly ISettings settings;
    private readonly FanCurveController curves;
    private readonly FanControlService fans;
    private readonly SensorPoller poller;
    private readonly Func<StressService?> stress;
    private readonly FanTunerStore store;
    private int restoreInterval;

    public FanCurveTunerService(Control owner, IComputer computer, ISettings settings, FanCurveController curves,
      FanControlService fans, SensorPoller poller, Func<StressService?> stress) {
      this.owner = owner;
      this.computer = computer;
      this.settings = settings;
      this.curves = curves;
      this.fans = fans;
      this.poller = poller;
      this.stress = stress;
      store = new FanTunerStore(settings);
    }

    /// <summary>Raised on the UI thread when a run ends.</summary>
    public event EventHandler? Finished;

    public string? CannotTuneReason(ISensor control) {
      if (!FanControlSettings.IsEnabled(settings))
        return Tr("Fan control is off, so the tuner cannot change the fan.");
      if (control.Control == null)
        return Tr("This fan cannot be controlled.");
      if (!FanControlSettings.MayWrite(settings, control.Control))
        return Tr("Fan control on this hardware is experimental. Allow experimental fan control in Settings first.");
      bool graphics = FanControlService.IsGraphicsCard(control);
      if (graphics && !GpuFanTuning.IsTunable(control.Hardware?.HardwareType))
        return Tr("Only NVIDIA graphics card fans can be tuned for now. Tune a processor, pump or case fan.");
      // A graphics card fan's floor is the card's own minimum (GpuFanTuning), not a calibration.
      if (!graphics && curves.Store.GetCalibration(control.Identifier.ToString()) == null)
        return Tr("Calibrate this fan first (Detect and calibrate), so the tuner knows the slowest speed it starts at.");
      FanTuningSession? detection = curves.Tuning;
      if (detection != null && detection.IsRunning)
        return Tr("Fan detection is running. Wait for it to finish.");
      FanCurveTuner? running = curves.CurveTuner;
      if (running != null && running.IsRunning && running.ControlIdentifier != control.Identifier.ToString())
        return Tr("The tuner is already running for another fan.");
      return null;
    }

    public string? DefaultSource(ISensor control) {
      FanCurve? curve = curves.GetCurve(control);
      return curve?.SourceSensorIdentifier ?? poller.RunLocked(() => fans.DefaultSource(control));
    }

    public IReadOnlyList<ISensor> TemperatureSensors() {
      return poller.RunLocked(() => fans.GetTemperatureSensors());
    }

    public ISensor? FindSensor(string identifier) {
      ISensor? found = null;
      poller.RunLocked(() => computer.Accept(new SensorVisitor(sensor => {
        if (found == null && sensor.Identifier.ToString() == identifier)
          found = sensor;
      })));
      return found;
    }

    public FanCalibration? Calibration(ISensor control) {
      FanCalibration? stored = curves.Store.GetCalibration(control.Identifier.ToString());
      if (FanControlService.IsGraphicsCard(control) && control.Control != null)
        return GpuFanTuning.CalibrationFor(control.Control.MinSoftwareValue, control.Control.MaxSoftwareValue, stored);
      return stored;
    }

    public FanCurve? CurrentCurve(ISensor control) {
      return curves.GetCurve(control);
    }

    public double CpuLimit {
      get {
        try {
          return stress()?.DefaultCpuTemperatureLimit ?? 95;
        } catch (Exception) {
          return 95;
        }
      }
    }

    public bool TestLoadAvailable {
      get {
        StressService? service = stress();
        return service != null && service.IsAvailable && !service.IsRunning;
      }
    }

    public FanCurveTuner? Tuner {
      get { return curves.CurveTuner; }
    }

    public FanCurveTuner? Start(ISensor control, string sourceIdentifier, float target, bool testLoad,
      out string? problem) {
      problem = CannotTuneReason(control);
      if (problem != null)
        return null;
      string id = control.Identifier.ToString();
      bool graphics = FanControlService.IsGraphicsCard(control);
      FanCalibration calibration = Calibration(control)!;
      IFanTunerLoad? load = null;
      if (testLoad) {
        StressService? service = stress();
        if (service == null || !service.IsAvailable) {
          problem = Tr("The test load is not available on this PC. Choose your own load.");
          return null;
        }
        if (service.IsRunning) {
          problem = Tr("A stability test is running. Wait for it to finish, or choose your own load.");
          return null;
        }
        if (graphics) {
          int adapter = GpuFanTuning.ChooseAdapter(service.GpuAdapters, control.Hardware?.Name);
          if (adapter < 0) {
            problem = Tr("The graphics card test cannot run on this PC. Choose your own load, such as a game.");
            return null;
          }
          load = new GpuStressFanTunerLoad(service, adapter);
        } else {
          load = new StressFanTunerLoad(service);
        }
      }
      string? speed = graphics ? GraphicsFanSpeed(control) : curves.Store.GetPairing(id)?.SpeedSensorIdentifier;
      ComputerFanTunerRig rig = poller.RunLocked(() => new ComputerFanTunerRig(computer, sourceIdentifier, id, speed));
      double gpu = StressService.DefaultGpuTemperatureLimit, hotSpot = StressService.DefaultGpuHotSpotLimit;
      FanTunerOptions options = new FanTunerOptions {
        TargetTemperature = target,
        CpuLimit = rig.CpuLimit,
        GpuLimit = gpu,
        GpuHotSpotLimit = hotSpot
      };
      FanCurveTuner tuner = new FanCurveTuner(rig, id, FanCurveEditor.SensorName(control), control.Control,
        sourceIdentifier, calibration, curves.GetCurve(control), load, options);
      tuner.Finished += OnFinished;
      string? refused = poller.RunLocked(() => {
        try {
          curves.StartCurveTuner(tuner);
        } catch (InvalidOperationException ex) {
          return ex.Message;
        }
        int interval = poller.IntervalMilliseconds;
        if (interval > TunerIntervalMilliseconds) {
          restoreInterval = interval;
          poller.IntervalMilliseconds = TunerIntervalMilliseconds;
        }
        return (string?)null;
      });
      if (refused != null) {
        problem = refused;
        return null;
      }
      Hardware.Maintenance.ApplicationLog.Info("Fan curve tuner started by the user for " + id + ", target " +
        target.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " °C, " +
        (load != null ? "test load." : "the user's own load."));
      return tuner;
    }

    /// <summary>A graphics card fan's speed: the card's own fan sensor (the tuner's stall check).</summary>
    private string? GraphicsFanSpeed(ISensor control) {
      IHardware? card = control.Hardware;
      if (card == null)
        return null;
      return poller.RunLocked(() => {
        foreach (ISensor sensor in card.Sensors)
          if (sensor.SensorType == SensorType.Fan)
            return sensor.Identifier.ToString();
        return (string?)null;
      });
    }

    /// <summary>On the sensor thread (or the UI thread on cancel).</summary>
    private void OnFinished(FanCurveTuner tuner) {
      int interval = Interlocked.Exchange(ref restoreInterval, 0);
      if (interval > 0 && poller.IntervalMilliseconds == TunerIntervalMilliseconds)
        poller.IntervalMilliseconds = interval;
      try {
        if (!owner.IsDisposed && owner.IsHandleCreated)
          owner.BeginInvoke((Action)(() => Finished?.Invoke(this, EventArgs.Empty)));
      } catch (InvalidOperationException) {
      }
    }

    public void Cancel() {
      poller.RunLocked(() => curves.CurveTuner?.Cancel());
    }

    public void Apply(ISensor control, FanCurve curve) {
      poller.RunLocked(() => store.Apply(curves, control, curve));
      Hardware.Maintenance.ApplicationLog.Info("Tuned fan curve applied by the user to " + control.Identifier + ".");
    }

    public bool CanRevert(ISensor control) {
      return store.CanRevert(control.Identifier.ToString());
    }

    public bool Revert(ISensor control) {
      bool done = poller.RunLocked(() => store.Revert(curves, control));
      if (done)
        Hardware.Maintenance.ApplicationLog.Info("Tuned fan curve reverted by the user on " + control.Identifier + ".");
      return done;
    }
  }
}
