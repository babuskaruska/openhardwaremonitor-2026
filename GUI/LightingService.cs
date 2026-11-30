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
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Lighting;
using OpenHardwareMonitor.Hardware.Lighting.OpenRgb;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>A sensor an effect can follow.</summary>
  public sealed class LightingSensorChoice {
    public LightingSensorChoice(string id, string name, string hardware, float? value) {
      Id = id;
      Name = name;
      Hardware = hardware;
      Value = value;
    }
    public string Id { get; }
    public string Name { get; }
    public string Hardware { get; }
    public float? Value { get; }
  }

  /// <summary>
  /// The application side of lighting: builds the engine and its backends
  /// from the settings, persists every change, hands sensor values from the
  /// sensor thread to the effects and stops everything on exit.
  ///
  /// Exit is hooked through <see cref="Application.ApplicationExit"/> and
  /// <see cref="AppDomain.ProcessExit"/>, so the main window needs no extra
  /// shutdown code and every way out (window closed, tray Exit, logoff)
  /// stops the worker and applies the user's "when control ends" choice.
  /// </summary>
  public sealed class LightingService : IDisposable {

    private readonly IComputer? computer;
    private readonly object hardwareLock;
    private readonly LightingSettings settings;
    private readonly OpenRgbBackend? openRgb;
    // Sensor cache, used only on the sensor thread.
    private readonly Dictionary<string, ISensor> sensorCache = new Dictionary<string, ISensor>(StringComparer.Ordinal);
    private volatile bool sensorCacheDirty = true;
    private string? defaultTemperature, defaultLoad;
    private readonly object shutdownLock = new object();
    private bool previewActive;
    private bool shutDown;

    /// <param name="backends">Backends to use instead of the real ones, for previews and tests.</param>
    public LightingService(IComputer? computer, ISettings store, object hardwareLock,
      IReadOnlyList<ILightingBackend>? backends = null) {
      this.computer = computer;
      this.hardwareLock = hardwareLock;
      settings = new LightingSettings(store);
      if (backends == null) {
        openRgb = new OpenRgbBackend { Enabled = settings.OpenRgbEnabled };
        openRgb.SetAddress(settings.OpenRgbHost, settings.OpenRgbPort);
        backends = new ILightingBackend[] { openRgb };
      }
      Engine = new LightingEngine(backends.ToArray()) {
        ReleaseMode = settings.ReleaseMode
      };
      Engine.SetEffects(settings.AllDevicesEffect, settings.DeviceEffects);
      Engine.Changed += delegate { Changed?.Invoke(this, EventArgs.Empty); };

      if (computer != null) {
        computer.HardwareAdded += delegate { sensorCacheDirty = true; };
        computer.HardwareRemoved += delegate { sensorCacheDirty = true; };
      }
      Application.ApplicationExit += delegate { Shutdown(); };
      AppDomain.CurrentDomain.ProcessExit += delegate { Shutdown(); };

      // Safe mode sends nothing to lighting devices this session.
      if (settings.ControlEnabled && !SafeMode.IsActive) {
        Engine.ControlEnabled = true;
        ApplicationLog.Info("Lighting control is on.");
      }
    }

    public LightingEngine Engine { get; }

    public LightingSettings Settings => settings;

    /// <summary>Backend state or devices changed. Raised on any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>The OpenRGB backend, or null when backends were supplied.</summary>
    public OpenRgbBackend? OpenRgb => openRgb;

    /// <summary>The master switch. Nothing is sent to any device while it is off.</summary>
    public bool ControlEnabled {
      get { return Engine.ControlEnabled; }
      set {
        if (shutDown || value == Engine.ControlEnabled)
          return;
        settings.ControlEnabled = value;
        Engine.ControlEnabled = value;
        ApplicationLog.Info(value ? "Lighting control turned on."
          : "Lighting control turned off (" + DescribeRelease(Engine.ReleaseMode) + ").");
        Changed?.Invoke(this, EventArgs.Empty);
      }
    }

    /// <summary>
    /// While the Lighting page is open the backends list devices even with
    /// control off, so the page can show what is there. Listing never
    /// changes a device.
    /// </summary>
    public bool PreviewActive {
      get { return previewActive; }
      set {
        if (shutDown || previewActive == value)
          return;
        previewActive = value;
        Engine.DiscoveryEnabled = value;
      }
    }

    public bool OpenRgbEnabled {
      get { return settings.OpenRgbEnabled; }
      set {
        settings.OpenRgbEnabled = value;
        if (openRgb != null)
          openRgb.Enabled = value;
        Changed?.Invoke(this, EventArgs.Empty);
      }
    }

    public string OpenRgbHost => settings.OpenRgbHost;

    public int OpenRgbPort => settings.OpenRgbPort;

    public void SetOpenRgbAddress(string host, int port) {
      settings.OpenRgbHost = host;
      settings.OpenRgbPort = port;
      openRgb?.SetAddress(settings.OpenRgbHost, settings.OpenRgbPort);
      Changed?.Invoke(this, EventArgs.Empty);
    }

    public LightingReleaseMode ReleaseMode {
      get { return Engine.ReleaseMode; }
      set {
        Engine.ReleaseMode = value;
        settings.ReleaseMode = value;
      }
    }

    public static string DescribeRelease(LightingReleaseMode mode) {
      switch (mode) {
        case LightingReleaseMode.TurnOff: return "lights switched off";
        case LightingReleaseMode.Restore: return "devices back on their own effects";
        default: return "devices keep their last colours";
      }
    }

    // ---- effects and profiles -----------------------------------------------------

    public LightingEffect AllDevicesEffect {
      get { return Engine.AllDevicesEffect; }
      set {
        Engine.AllDevicesEffect = value;
        settings.AllDevicesEffect = value;
        settings.ActiveProfile = null;
      }
    }

    public LightingEffect GetEffect(LightingDevice device) {
      return Engine.GetEffect(device.Id);
    }

    public bool HasOwnEffect(LightingDevice device) {
      return Engine.HasOwnEffect(device.Id);
    }

    /// <summary>Gives a device its own effect, or null to follow "All devices".</summary>
    public void SetDeviceEffect(LightingDevice device, LightingEffect? effect) {
      Engine.SetDeviceEffect(device.Id, effect);
      settings.DeviceEffects = new Dictionary<string, LightingEffect>(Engine.DeviceEffects);
      settings.ActiveProfile = null;
    }

    public IReadOnlyList<LightingProfile> Profiles => settings.Profiles;

    public string? ActiveProfile => settings.ActiveProfile;

    /// <summary>Saves the current effects under a name, replacing a profile of that name.</summary>
    public void SaveProfile(string name) {
      name = name.Trim();
      if (name.Length == 0)
        return;
      List<LightingProfile> profiles = settings.Profiles;
      LightingProfile profile = new LightingProfile(name, Engine.AllDevicesEffect, Engine.DeviceEffects);
      int index = profiles.FindIndex(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));
      if (index >= 0)
        profiles[index] = profile;
      else if (profiles.Count < LightingSettings.MaxProfiles)
        profiles.Add(profile);
      else
        return;
      settings.Profiles = profiles;
      settings.ActiveProfile = name;
    }

    public void ApplyProfile(LightingProfile profile) {
      Engine.SetEffects(profile.AllDevices, profile.PerDevice);
      settings.AllDevicesEffect = profile.AllDevices;
      settings.DeviceEffects = new Dictionary<string, LightingEffect>(profile.PerDevice);
      settings.ActiveProfile = profile.Name;
    }

    public void DeleteProfile(string name) {
      List<LightingProfile> profiles = settings.Profiles;
      profiles.RemoveAll(p => p.Name == name);
      settings.Profiles = profiles;
      if (settings.ActiveProfile == name)
        settings.ActiveProfile = null;
    }

    // ---- sensors ----------------------------------------------------------------------

    /// <summary>
    /// Runs on the sensor thread after each update, under the hardware lock.
    /// Reads only the sensors in use and only while effects can be seen.
    /// </summary>
    public void OnSensorThread() {
      if (computer == null || shutDown || !Engine.NeedsSensors ||
        !(Engine.ControlEnabled || previewActive))
        return;
      IReadOnlyCollection<string> required = Engine.RequiredSensorIds;
      if (sensorCacheDirty || required.Any(id => !sensorCache.ContainsKey(id)))
        RebuildSensorCache();
      Dictionary<string, float> values = new Dictionary<string, float>(StringComparer.Ordinal);
      foreach (string id in required)
        Add(values, id);
      Add(values, defaultTemperature);
      Add(values, defaultLoad);
      Engine.PublishSensors(new LightingSensorSnapshot(values, defaultTemperature, defaultLoad));
    }

    private void Add(Dictionary<string, float> values, string? id) {
      if (id != null && sensorCache.TryGetValue(id, out ISensor? sensor) && sensor.Value is float value)
        values[id] = value;
    }

    private void RebuildSensorCache() {
      sensorCacheDirty = false;
      sensorCache.Clear();
      ISensor? cpuPackage = null, cpuTemperature = null, gpuTemperature = null, cpuTotal = null, gpuLoad = null;
      computer!.Accept(new SensorVisitor(sensor => {
        sensorCache[sensor.Identifier.ToString()] = sensor;
        HardwareType type = sensor.Hardware.HardwareType;
        bool gpu = type == HardwareType.GpuNvidia || type == HardwareType.GpuAti;
        if (sensor.SensorType == SensorType.Temperature) {
          if (type == HardwareType.CPU) {
            if (cpuPackage == null && sensor.DefaultName.Contains("Package", StringComparison.OrdinalIgnoreCase))
              cpuPackage = sensor;
            cpuTemperature ??= sensor;
          } else if (gpu && gpuTemperature == null) {
            gpuTemperature = sensor;
          }
        } else if (sensor.SensorType == SensorType.Load) {
          if (type == HardwareType.CPU && cpuTotal == null &&
            sensor.DefaultName.Contains("Total", StringComparison.OrdinalIgnoreCase))
            cpuTotal = sensor;
          else if (gpu && gpuLoad == null)
            gpuLoad = sensor;
        }
      }));
      defaultTemperature = (cpuPackage ?? cpuTemperature ?? gpuTemperature)?.Identifier.ToString();
      defaultLoad = (cpuTotal ?? gpuLoad)?.Identifier.ToString();
    }

    /// <summary>Temperature or load sensors for the effect editor, read under the hardware lock.</summary>
    public IReadOnlyList<LightingSensorChoice> GetSensorChoices(bool load) {
      List<LightingSensorChoice> choices = new List<LightingSensorChoice>();
      if (computer == null)
        return choices;
      SensorType wanted = load ? SensorType.Load : SensorType.Temperature;
      lock (hardwareLock) {
        computer.Accept(new SensorVisitor(sensor => {
          if (sensor.SensorType == wanted)
            choices.Add(new LightingSensorChoice(sensor.Identifier.ToString(), sensor.Name,
              sensor.Hardware.Name, sensor.Value));
        }));
      }
      return choices;
    }

    /// <summary>"CPU Package" or "Automatic (CPU Package)" for a null id.</summary>
    public string DescribeSensor(string? id, bool load) {
      string? resolved = id ?? (load ? Engine.Sensors.DefaultLoadSensor : Engine.Sensors.DefaultTemperatureSensor);
      string? name = null;
      if (resolved != null && computer != null) {
        lock (hardwareLock) {
          computer.Accept(new SensorVisitor(sensor => {
            if (name == null && sensor.Identifier.ToString() == resolved)
              name = sensor.Hardware.Name + " · " + sensor.Name;
          }));
        }
      }
      if (id == null)
        return name != null ? TrF("Automatic ({0})", name) : Tr("Automatic");
      return name ?? Tr("A sensor that is no longer available");
    }

    // ---- shutdown ---------------------------------------------------------------------

    /// <summary>
    /// Stops the worker (which applies the release choice) and the backends.
    /// Safe to call more than once and from any thread.
    /// </summary>
    public void Shutdown() {
      lock (shutdownLock) {
        if (shutDown)
          return;
        shutDown = true;
      }
      try {
        bool wasOn = Engine.ControlEnabled;
        Engine.Dispose();
        if (wasOn)
          ApplicationLog.Info("Lighting stopped (" + DescribeRelease(Engine.ReleaseMode) + ").");
      } catch (Exception ex) {
        ApplicationLog.Warning("Stopping lighting failed.", ex);
      }
    }

    public void Dispose() {
      Shutdown();
    }

    internal static string FormatValue(float? value, bool load, bool fahrenheit) {
      if (value is not float v || !float.IsFinite(v))
        return "–";
      if (load)
        return v.ToString("0", CultureInfo.CurrentCulture) + " %";
      return fahrenheit
        ? (v * 1.8f + 32).ToString("0", CultureInfo.CurrentCulture) + " °F"
        : v.ToString("0", CultureInfo.CurrentCulture) + " °C";
    }
  }
}
