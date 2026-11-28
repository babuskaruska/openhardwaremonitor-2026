/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.Hardware.Lighting {

  /// <summary>
  /// Runs lighting effects and sends the colours to the backends.
  ///
  /// <list type="bullet">
  /// <item>Nothing is sent until <see cref="ControlEnabled"/> is set. While it
  /// is off the worker thread does not exist.</item>
  /// <item>The worker renders at most <see cref="MaxFramesPerSecond"/> frames
  /// a second, and only while an effect is animating; static colours and
  /// settled sensor colours put it to sleep until something changes.</item>
  /// <item>A device is sent colours only when at least one LED changed.</item>
  /// <item>Sensor values arrive through <see cref="PublishSensors"/> as an
  /// immutable snapshot; the worker never touches hardware.</item>
  /// </list>
  /// </summary>
  public sealed class LightingEngine : IDisposable {

    public const int FrameRateLimit = 30;

    private readonly ILightingBackend[] backends;
    private readonly object sync = new object();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly AutoResetEvent wake = new AutoResetEvent(false);
    // Worker-only state, keyed by device object: a new device object (after
    // a reconnect) starts with nothing sent.
    private readonly Dictionary<LightingDevice, DeviceFrame> frames =
      new Dictionary<LightingDevice, DeviceFrame>();
    private Dictionary<string, LightingEffect> deviceEffects =
      new Dictionary<string, LightingEffect>(StringComparer.Ordinal);
    private LightingEffect allDevicesEffect = LightingEffect.Off;
    private LightingSensorSnapshot sensors = LightingSensorSnapshot.Empty;
    private IReadOnlyList<LightingDevice> devices = Array.Empty<LightingDevice>();
    private Dictionary<LightingDevice, ILightingBackend> owner =
      new Dictionary<LightingDevice, ILightingBackend>(ReferenceEqualityComparer.Instance);
    private IReadOnlyList<LightingDevice>? framesFor;
    private Thread? worker;
    private volatile bool stopRequested;
    private bool controlEnabled;
    private bool discoveryEnabled;
    private bool backendsRunning;
    private int maxFramesPerSecond = FrameRateLimit;
    private bool disposed;

    private sealed class DeviceFrame {
      public DeviceFrame(int count) {
        Current = new RgbColor[count];
        Sent = new RgbColor[count];
      }
      public RgbColor[] Current { get; }
      public RgbColor[] Sent { get; }
      public bool HasSent { get; set; }
      public EffectState State { get; } = new EffectState();
    }

    public LightingEngine(params ILightingBackend[] backends) {
      this.backends = backends;
      foreach (ILightingBackend backend in backends)
        backend.Changed += OnBackendChanged;
    }

    public IReadOnlyList<ILightingBackend> Backends => backends;

    /// <summary>All devices of all backends; replaced, never mutated.</summary>
    public IReadOnlyList<LightingDevice> Devices => Volatile.Read(ref devices);

    /// <summary>Backend state or the device list changed. Raised on any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Seconds on the engine's clock, shared with the page's previews so both stay in phase.</summary>
    public double Time => clock.Elapsed.TotalSeconds;

    /// <summary>What happens to the devices when control ends.</summary>
    public LightingReleaseMode ReleaseMode { get; set; } = LightingReleaseMode.LeaveAsIs;

    public int MaxFramesPerSecond {
      get { return maxFramesPerSecond; }
      set { maxFramesPerSecond = Math.Clamp(value, 1, FrameRateLimit); }
    }

    /// <summary>Frames rendered by the worker, for diagnostics and tests.</summary>
    public long FramesRendered { get; private set; }

    /// <summary>Colour updates handed to backends.</summary>
    public long UpdatesSent { get; private set; }

    /// <summary>
    /// The master switch. On starts the backends and the worker; off stops
    /// the worker, applies <see cref="ReleaseMode"/> and stops the backends
    /// unless discovery is still wanted.
    /// </summary>
    public bool ControlEnabled {
      get { lock (sync) return controlEnabled; }
      set {
        lock (sync) {
          if (disposed || controlEnabled == value)
            return;
          controlEnabled = value;
        }
        if (value) {
          UpdateBackends();
          StartWorker();
        } else {
          StopWorker();
          UpdateBackends();
        }
      }
    }

    /// <summary>
    /// Finds devices without controlling them, for example while the Lighting
    /// page is open with control off. Reading a device list never changes a
    /// device.
    /// </summary>
    public bool DiscoveryEnabled {
      get { lock (sync) return discoveryEnabled; }
      set {
        lock (sync) {
          if (disposed || discoveryEnabled == value)
            return;
          discoveryEnabled = value;
        }
        UpdateBackends();
      }
    }

    private void UpdateBackends() {
      bool run;
      lock (sync) {
        run = !disposed && (controlEnabled || discoveryEnabled);
        if (run == backendsRunning)
          return;
        backendsRunning = run;
      }
      foreach (ILightingBackend backend in backends) {
        try {
          if (run)
            backend.Start();
          else
            backend.Stop();
        } catch (Exception ex) {
          ApplicationLog.Warning("Lighting backend " + backend.Name + " failed to " +
            (run ? "start." : "stop."), ex);
        }
      }
      if (!run)
        OnBackendChanged(this, EventArgs.Empty);
    }

    // ---- effects -------------------------------------------------------------------

    /// <summary>The effect of every device without one of its own.</summary>
    public LightingEffect AllDevicesEffect {
      get { return Volatile.Read(ref allDevicesEffect); }
      set {
        Volatile.Write(ref allDevicesEffect, value ?? LightingEffect.Off);
        Wake();
      }
    }

    /// <summary>Devices with their own effect, by device id.</summary>
    public IReadOnlyDictionary<string, LightingEffect> DeviceEffects => Volatile.Read(ref deviceEffects);

    public LightingEffect GetEffect(string deviceId) {
      return DeviceEffects.TryGetValue(deviceId, out LightingEffect? effect) ? effect : AllDevicesEffect;
    }

    public bool HasOwnEffect(string deviceId) {
      return DeviceEffects.ContainsKey(deviceId);
    }

    /// <summary>Gives a device its own effect, or null to follow "all devices" again.</summary>
    public void SetDeviceEffect(string deviceId, LightingEffect? effect) {
      lock (sync) {
        Dictionary<string, LightingEffect> copy =
          new Dictionary<string, LightingEffect>(deviceEffects, StringComparer.Ordinal);
        if (effect == null)
          copy.Remove(deviceId);
        else
          copy[deviceId] = effect;
        Volatile.Write(ref deviceEffects, copy);
      }
      Wake();
    }

    /// <summary>Replaces every effect at once, for example when a profile is applied.</summary>
    public void SetEffects(LightingEffect allDevices, IReadOnlyDictionary<string, LightingEffect> perDevice) {
      lock (sync) {
        Volatile.Write(ref deviceEffects,
          new Dictionary<string, LightingEffect>(perDevice, StringComparer.Ordinal));
        Volatile.Write(ref allDevicesEffect, allDevices);
      }
      Wake();
    }

    // ---- sensors -------------------------------------------------------------------

    /// <summary>True when any effect in use reads a sensor.</summary>
    public bool NeedsSensors {
      get {
        if (AllDevicesEffect.UsesSensor)
          return true;
        foreach (LightingEffect effect in DeviceEffects.Values)
          if (effect.UsesSensor)
            return true;
        return false;
      }
    }

    /// <summary>Sensor ids chosen explicitly by effects in use (defaults come with every snapshot).</summary>
    public IReadOnlyCollection<string> RequiredSensorIds {
      get {
        HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
        if (AllDevicesEffect.UsesSensor && AllDevicesEffect.SensorId != null)
          ids.Add(AllDevicesEffect.SensorId);
        foreach (LightingEffect effect in DeviceEffects.Values)
          if (effect.UsesSensor && effect.SensorId != null)
            ids.Add(effect.SensorId);
        return ids;
      }
    }

    public LightingSensorSnapshot Sensors => Volatile.Read(ref sensors);

    /// <summary>Called from the sensor thread after each update; cheap.</summary>
    public void PublishSensors(LightingSensorSnapshot snapshot) {
      Volatile.Write(ref sensors, snapshot ?? LightingSensorSnapshot.Empty);
      if (NeedsSensors)
        Wake();
    }

    // ---- worker --------------------------------------------------------------------

    private void OnBackendChanged(object? sender, EventArgs e) {
      List<LightingDevice> all = new List<LightingDevice>();
      Dictionary<LightingDevice, ILightingBackend> owners =
        new Dictionary<LightingDevice, ILightingBackend>(ReferenceEqualityComparer.Instance);
      foreach (ILightingBackend backend in backends) {
        foreach (LightingDevice device in backend.Devices) {
          all.Add(device);
          owners[device] = backend;
        }
      }
      lock (sync) {
        Volatile.Write(ref owner, owners);
        Volatile.Write(ref devices, all);
      }
      Wake();
      try {
        Changed?.Invoke(this, EventArgs.Empty);
      } catch (Exception ex) {
        ApplicationLog.Warning("A lighting change handler failed.", ex);
      }
    }

    private void Wake() {
      try {
        wake.Set();
      } catch (ObjectDisposedException) {
        // A late sensor snapshot or backend event after Dispose.
      }
    }

    private void StartWorker() {
      lock (sync) {
        if (worker != null)
          return;
        stopRequested = false;
        worker = new Thread(Run) {
          IsBackground = true,
          Name = "Lighting effects",
          // Effects are decoration: they must never compete with the
          // interface or the sensor thread.
          Priority = ThreadPriority.BelowNormal
        };
        worker.Start();
      }
    }

    private void StopWorker() {
      Thread? running;
      lock (sync) {
        running = worker;
        worker = null;
        stopRequested = true;
      }
      if (running == null)
        return;
      Wake();
      if (running != Thread.CurrentThread && !running.Join(5000))
        ApplicationLog.Warning("The lighting worker did not stop in time.");
    }

    private void Run() {
      try {
        double next = 0;
        while (!stopRequested) {
          double now = Time;
          bool animating = RenderFrame(now);
          if (stopRequested)
            break;
          int wait = Timeout.Infinite;
          if (animating) {
            double interval = 1.0 / maxFramesPerSecond;
            next = Math.Max(next + interval, now + interval * 0.5);
            wait = Math.Max(1, (int)Math.Round((next - Time) * 1000));
          }
          wake.WaitOne(wait);
        }
      } catch (Exception ex) {
        ApplicationLog.Error("The lighting worker stopped unexpectedly.", ex);
      } finally {
        ReleaseBackends();
      }
    }

    private void ReleaseBackends() {
      LightingReleaseMode mode = ReleaseMode;
      foreach (ILightingBackend backend in backends) {
        try {
          backend.Release(mode);
        } catch (Exception ex) {
          ApplicationLog.Warning("Lighting backend " + backend.Name + " failed to release its devices.", ex);
        }
      }
      frames.Clear();
      framesFor = null;
    }

    /// <summary>
    /// Renders one frame for every device and sends what changed. Called by
    /// the worker; public so tests and measurements can drive it with a
    /// chosen time. Must not be called concurrently with the worker.
    /// </summary>
    /// <returns>True when another frame is needed soon.</returns>
    public bool RenderFrame(double time) {
      IReadOnlyList<LightingDevice> current;
      Dictionary<LightingDevice, ILightingBackend> owners;
      lock (sync) {
        current = devices;
        owners = owner;
      }
      if (!ReferenceEquals(current, framesFor)) {
        // Forget devices that went away.
        if (frames.Count > 0) {
          HashSet<LightingDevice> alive = new HashSet<LightingDevice>(current);
          List<LightingDevice> gone = new List<LightingDevice>();
          foreach (LightingDevice device in frames.Keys)
            if (!alive.Contains(device))
              gone.Add(device);
          foreach (LightingDevice device in gone)
            frames.Remove(device);
        }
        framesFor = current;
      }

      LightingSensorSnapshot snapshot = Sensors;
      bool animating = false;
      foreach (LightingDevice device in current) {
        if (device.LedCount == 0)
          continue;
        if (!frames.TryGetValue(device, out DeviceFrame? frame)) {
          frame = new DeviceFrame(device.LedCount);
          frames[device] = frame;
        }
        LightingEffect effect = GetEffect(device.Id);
        animating |= EffectRenderer.Render(effect, device, time, snapshot, frame.State, frame.Current);
        if (frame.HasSent && frame.Current.AsSpan().SequenceEqual(frame.Sent))
          continue;
        if (!owners.TryGetValue(device, out ILightingBackend? backend))
          continue;
        try {
          backend.SendColors(device, frame.Current);
          frame.Current.CopyTo(frame.Sent, 0);
          frame.HasSent = true;
          UpdatesSent++;
        } catch (Exception ex) {
          ApplicationLog.Warning("Sending colours to " + device.Name + " failed.", ex);
        }
      }
      FramesRendered++;
      return animating;
    }

    public void Dispose() {
      lock (sync) {
        if (disposed)
          return;
        controlEnabled = false;
      }
      StopWorker();
      lock (sync) {
        disposed = true;
        discoveryEnabled = false;
      }
      foreach (ILightingBackend backend in backends) {
        backend.Changed -= OnBackendChanged;
        try {
          backend.Dispose();
        } catch (Exception ex) {
          ApplicationLog.Warning("Lighting backend " + backend.Name + " failed to close.", ex);
        }
      }
      wake.Dispose();
    }
  }
}
