/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Integrations;
using OpenHardwareMonitor.Hardware.Integrations.Mqtt;
using OpenHardwareMonitor.Hardware.Integrations.Rtss;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Notifications;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The application side of MQTT publishing and the RivaTuner in-game
  /// overlay: settings, the publisher's lifetime, sensor selection, and the
  /// per-update work on the sensor thread.
  ///
  /// When both are off, <see cref="OnSensorThread"/> returns after reading
  /// two fields. When on, it does work only when something is due: a copy of
  /// the chosen sensors' values for MQTT (the network is the publisher
  /// thread's business) and a few microseconds of shared memory for RTSS.
  /// Exit is hooked through Application.ApplicationExit and
  /// AppDomain.ProcessExit, so every way out marks the computer offline and
  /// hands the overlay slot back.
  /// </summary>
  public sealed class IntegrationService : INotificationMqttSink {

    private readonly IComputer computer;
    private readonly IntegrationSettings settings;
    private readonly SensorIndex index;
    private readonly Func<bool> fahrenheit;
    private readonly RtssOsd osd = new RtssOsd();
    private readonly object lifetime = new object();
    private readonly string version;
    private readonly object hardwareLock;

    private volatile MqttPublisher? publisher;
    private volatile bool rtssEnabled;
    private volatile bool rtssSingleLine;
    private volatile bool shutDown;
    // Bumped whenever a selection or the defaults may have changed.
    private volatile int selectionVersion;

    // Sensor thread only.
    private int resolvedSelection = -1;
    private int resolvedIndex = -1;
    private ISensor[] mqttSensors = Array.Empty<ISensor>();
    private ISensor[] overlaySensors = Array.Empty<ISensor>();
    private long nextMqttTicks;
    private long nextOverlayTicks;
    private volatile int mqttIntervalMs;

    private volatile string? testResult;
    private volatile bool testing;
    private volatile RtssResult overlayResult = RtssResult.NotRunning;

    public IntegrationService(IComputer computer, ISettings store, object hardwareLock,
      Func<bool> fahrenheit) {
      this.computer = computer;
      this.hardwareLock = hardwareLock;
      this.fahrenheit = fahrenheit;
      settings = new IntegrationSettings(store);
      index = new SensorIndex(computer);
      version = GetVersion();
      // Safe mode starts no integration this session; the settings are kept.
      rtssEnabled = settings.RtssEnabled && !SafeMode.IsActive;
      rtssSingleLine = settings.RtssLayout == 1;
      mqttIntervalMs = settings.MqttIntervalSeconds * 1000;

      computer.HardwareAdded += delegate { selectionVersion++; };
      computer.HardwareRemoved += delegate { selectionVersion++; };
      Application.ApplicationExit += delegate { Shutdown(); };
      AppDomain.CurrentDomain.ProcessExit += delegate { Shutdown(); };

      if (settings.MqttEnabled && settings.MqttHost.Length > 0 && !SafeMode.IsActive)
        StartPublisher();
      if (rtssEnabled)
        ApplicationLog.Info("In-game overlay (RTSS) is on.");
    }

    public IntegrationSettings Settings => settings;

    /// <summary>Raised on any thread when a status line may have changed.</summary>
    public event EventHandler? Changed;

    // ---- MQTT ---------------------------------------------------------------------

    public bool MqttEnabled {
      get { return settings.MqttEnabled; }
      set {
        if (shutDown)
          return;
        settings.MqttEnabled = value;
        RestartPublisherInBackground();
        ApplicationLog.Info(value ? "MQTT publishing turned on." : "MQTT publishing turned off.");
      }
    }

    /// <summary>Applies changed broker, topic or interval settings.</summary>
    public void ApplyMqttSettings() {
      mqttIntervalMs = settings.MqttIntervalSeconds * 1000;
      if (shutDown)
        return;
      RestartPublisherInBackground();
    }

    private readonly object restartGate = new object();

    /// <summary>
    /// Stops the current publisher and, if MQTT is still wanted, starts one
    /// with the current settings, off the UI thread: stopping waits up to
    /// 1.5 s for a broker that may not answer. The new connection opens only
    /// after the old one has closed, so the broker never sees the same client
    /// twice (it would publish the old one's "offline" will after the new
    /// "online"). Restarts run one at a time, in order.
    /// </summary>
    private void RestartPublisherInBackground() {
      MqttPublisher? old;
      lock (lifetime) {
        old = publisher;
        publisher = null;
      }
      RaiseChanged();
      System.Threading.Tasks.Task.Run(() => {
        lock (restartGate) {
          try {
            old?.Stop(TimeSpan.FromSeconds(1.5));
            if (!shutDown && settings.MqttEnabled && settings.MqttHost.Length > 0)
              StartPublisher();
          } catch (Exception ex) {
            ApplicationLog.Warning("MQTT could not be restarted.", ex);
          }
          RaiseChanged();
        }
      });
    }

    public string MqttStatus {
      get {
        if (!settings.MqttEnabled)
          return Tr("Off.");
        if (settings.MqttHost.Length == 0)
          return Tr("Set the broker address to start publishing.");
        MqttPublisher? current = publisher;
        return current != null ? current.Status : Tr("Off.");
      }
    }

    public bool IsTestingMqtt => testing;

    /// <summary>The outcome of the last "Test connection", or null.</summary>
    public string? MqttTestResult => testResult;

    /// <summary>
    /// Connects once with the saved settings on a worker thread and reports
    /// through <see cref="MqttTestResult"/> and <see cref="Changed"/>.
    /// </summary>
    public void TestMqttConnection() {
      if (testing)
        return;
      if (settings.MqttHost.Length == 0) {
        testResult = Tr("Set the broker address first.");
        RaiseChanged();
        return;
      }
      testing = true;
      testResult = TrF("Testing {0}…", settings.CreatePublisherOptions(version).Connection.Describe());
      RaiseChanged();
      MqttConnectionOptions options = settings.CreatePublisherOptions(version).Connection;
      options.Timeout = TimeSpan.FromSeconds(8);
      Task.Run(() => {
        (bool ok, string message) = MqttPublisher.TestConnection(options);
        testResult = ok ? TrF("Success: {0}", message) : TrF("Failed: {0}", message);
        testing = false;
        RaiseChanged();
      });
    }

    private void StartPublisher() {
      lock (lifetime) {
        if (publisher != null || shutDown)
          return;
        MqttPublisher created = new MqttPublisher(settings.CreatePublisherOptions(version));
        created.StatusChanged += delegate { RaiseChanged(); };
        if (notificationEvents)
          created.SetAnnouncements(NotificationAnnouncements(created.Options));
        created.Start();
        nextMqttTicks = 0;
        publisher = created;
      }
    }

    private void StopPublisher() {
      MqttPublisher? current;
      lock (lifetime) {
        current = publisher;
        publisher = null;
      }
      // Stop waits briefly for the "offline" message and DISCONNECT; the
      // worker is a background thread, so a hung broker cannot hold us.
      current?.Stop(TimeSpan.FromSeconds(1.5));
      RaiseChanged();
    }

    // ---- phone notifications as a Home Assistant event entity ---------------------

    private volatile bool notificationEvents;

    /// <summary>
    /// Whether the notification event entity is announced to Home Assistant
    /// (phone notifications through Home Assistant over MQTT are on).
    /// </summary>
    public bool NotificationEvents {
      get { return notificationEvents; }
      set {
        if (notificationEvents == value)
          return;
        notificationEvents = value;
        MqttPublisher? current = publisher;
        if (current == null)
          return;
        // Off: an empty retained config removes the entity from Home Assistant.
        MqttPublisherOptions o = current.Options;
        if (value)
          current.SetAnnouncements(NotificationAnnouncements(o));
        else {
          current.SetAnnouncements(Array.Empty<(string, byte[])>());
          if (o.DiscoveryPrefix.Length > 0)
            current.TryEnqueue(NotificationPayloads.EventConfigTopic(o.DiscoveryPrefix, o.NodeId), Array.Empty<byte>(), true);
        }
      }
    }

    private static IReadOnlyList<(string Topic, byte[] Payload)> NotificationAnnouncements(MqttPublisherOptions o) {
      if (o.DiscoveryPrefix.Length == 0)
        return Array.Empty<(string, byte[])>();
      return new[] {
        (NotificationPayloads.EventConfigTopic(o.DiscoveryPrefix, o.NodeId),
          NotificationPayloads.HomeAssistantEventConfig(o.TopicPrefix, o.NodeId, o.SoftwareVersion))
      };
    }

    /// <summary>Queues a notification event on the MQTT connection; never blocks.</summary>
    public bool TryPublish(PhoneNotification message, out string reason) {
      MqttPublisher? current = publisher;
      if (!settings.MqttEnabled || current == null) {
        reason = Tr("MQTT is off; turn it on under Integrations.");
        return false;
      }
      MqttPublisherOptions o = current.Options;
      string topic = NotificationPayloads.EventTopic(o.TopicPrefix, o.NodeId);
      if (!current.TryEnqueue(topic, NotificationPayloads.HomeAssistantEvent(message), false)) {
        reason = Tr("Not connected to the MQTT broker right now.");
        return false;
      }
      reason = TrF("Published to {0} on {1}.", topic, o.Connection.Host);
      return true;
    }

    // ---- in-game overlay ----------------------------------------------------------

    public bool RtssEnabled {
      get { return rtssEnabled; }
      set {
        settings.RtssEnabled = value;
        rtssEnabled = value;
        nextOverlayTicks = 0;
        ApplicationLog.Info(value ? "In-game overlay (RTSS) turned on." : "In-game overlay (RTSS) turned off.");
        // Turning off: the sensor thread releases the slot on its next update.
        RaiseChanged();
      }
    }

    /// <summary>0: one line per device; 1: a single line.</summary>
    public int RtssLayout {
      get { return settings.RtssLayout; }
      set {
        settings.RtssLayout = value;
        rtssSingleLine = value == 1;
      }
    }

    public string RtssStatus {
      get {
        if (!rtssEnabled)
          return Tr("Off.");
        switch (overlayResult) {
          case RtssResult.Updated:
          case RtssResult.Busy:
            return Tr("Showing in games through RivaTuner Statistics Server.");
          case RtssResult.Unsupported:
            return Tr("This version of RivaTuner Statistics Server is not supported.");
          case RtssResult.NoFreeSlot:
            return Tr("Every overlay slot of RivaTuner Statistics Server is in use by other programs.");
          default:
            return Tr("Waiting for RivaTuner Statistics Server to start.");
        }
      }
    }

    // ---- selection ----------------------------------------------------------------

    public bool IsPublished(ISensor sensor) {
      List<string> chosen = settings.MqttSensors;
      return chosen.Count > 0 ? chosen.Contains(sensor.Identifier.ToString())
        : IntegrationDefaults.IsMqttDefault(sensor);
    }

    public bool IsInOverlay(ISensor sensor) {
      List<string> chosen = settings.RtssSensors;
      if (chosen.Count > 0)
        return chosen.Contains(sensor.Identifier.ToString());
      foreach (ISensor s in IntegrationDefaults.OverlayDefaults(computer.Hardware))
        if (s == sensor)
          return true;
      return false;
    }

    /// <summary>
    /// Adds or removes a sensor. The first change starts from the default
    /// set, so the defaults stay checked as they were.
    /// </summary>
    public void SetPublished(ISensor sensor, bool published) {
      List<string> chosen = settings.MqttSensors;
      if (chosen.Count == 0)
        chosen = DefaultMqttIds();
      Toggle(chosen, sensor.Identifier.ToString(), published);
      // An empty list would mean "defaults" again; keep a placeholder instead.
      settings.MqttSensors = chosen.Count > 0 ? chosen : new List<string> { "/none" };
      selectionVersion++;
    }

    public void SetInOverlay(ISensor sensor, bool shown) {
      List<string> chosen = settings.RtssSensors;
      if (chosen.Count == 0) {
        chosen = new List<string>();
        foreach (ISensor s in IntegrationDefaults.OverlayDefaults(computer.Hardware))
          chosen.Add(s.Identifier.ToString());
      }
      Toggle(chosen, sensor.Identifier.ToString(), shown);
      settings.RtssSensors = chosen.Count > 0 ? chosen : new List<string> { "/none" };
      selectionVersion++;
    }

    public bool MqttUsesDefaults => settings.MqttSensors.Count == 0;
    public bool OverlayUsesDefaults => settings.RtssSensors.Count == 0;

    public void UseDefaultMqttSensors() {
      settings.MqttSensors = new List<string>();
      selectionVersion++;
    }

    public void UseDefaultOverlaySensors() {
      settings.RtssSensors = new List<string>();
      selectionVersion++;
    }

    /// <summary>How many sensors MQTT publishes now (that exist on this computer).</summary>
    public int MqttSensorCount => mqttCount;
    private volatile int mqttCount = -1;
    public int OverlaySensorCount => overlayCount;
    private volatile int overlayCount = -1;

    private List<string> DefaultMqttIds() {
      List<string> ids = new List<string>();
      foreach (SensorSample sample in SensorSamples.Collect(computer.Hardware, IntegrationDefaults.IsMqttDefault))
        ids.Add(sample.SensorId);
      return ids;
    }

    private static void Toggle(List<string> list, string id, bool on) {
      list.Remove(id);
      list.Remove("/none");
      if (on)
        list.Add(id);
    }

    /// <summary>Game lab's overlay line ("FPS 92  1% 61  10.9ms"), or null; read on the sensor thread.</summary>
    public Func<string?>? GameLine { get; set; }

    // ---- sensor thread ------------------------------------------------------------

    /// <summary>Runs on the sensor thread after each update, under the hardware lock.</summary>
    public void OnSensorThread() {
      MqttPublisher? mqtt = publisher;
      bool overlay = rtssEnabled && !shutDown;
      if (!overlay && osd.HoldsSlot) {
        osd.Release();
        overlayResult = RtssResult.NotRunning;
      }
      if (mqtt == null && !overlay)
        return;

      long now = Environment.TickCount64;
      bool mqttDue = mqtt != null && now >= nextMqttTicks;
      bool overlayDue = overlay && now >= nextOverlayTicks;
      if (!mqttDue && !overlayDue)
        return;

      if (index.Refresh() || resolvedSelection != selectionVersion || resolvedIndex != index.Version)
        Resolve();

      if (mqttDue && mqtt != null) {
        // A little early rather than a whole update late.
        nextMqttTicks = now + Math.Max(1000, mqttIntervalMs - 300);
        SensorSample[] samples = new SensorSample[mqttSensors.Length];
        for (int i = 0; i < samples.Length; i++)
          samples[i] = SensorSample.From(mqttSensors[i]);
        mqtt.Submit(samples);
      }

      if (overlayDue) {
        SensorSample[] samples = new SensorSample[overlaySensors.Length];
        for (int i = 0; i < samples.Length; i++)
          samples[i] = SensorSample.From(overlaySensors[i]);
        string text = RtssOverlayText.Build(samples, rtssSingleLine, fahrenheit());
        // Game lab's frame rate first, while a game runs and its option is on.
        string? game = GameLine?.Invoke();
        if (game != null)
          text = text.Length == 0 ? game : game + (rtssSingleLine ? "   " : "\n") + text;
        RtssResult result = osd.Update(text);
        // While RTSS is not running, look for it every few seconds only.
        nextOverlayTicks = result == RtssResult.NotRunning || result == RtssResult.Unsupported
          ? now + 3000 : 0;
        if (result != overlayResult) {
          overlayResult = result;
          RaiseChanged();
        }
      }
    }

    private void Resolve() {
      resolvedSelection = selectionVersion;
      resolvedIndex = index.Version;

      List<ISensor> mqtt = new List<ISensor>();
      List<string> mqttIds = settings.MqttSensors;
      if (mqttIds.Count == 0) {
        foreach (ISensor sensor in index.Sensors)
          if (IntegrationDefaults.IsMqttDefault(sensor))
            mqtt.Add(sensor);
      } else {
        foreach (string id in mqttIds)
          if (index.TryGet(id, out ISensor? sensor) && sensor != null)
            mqtt.Add(sensor);
      }
      mqttSensors = mqtt.ToArray();
      mqttCount = mqttSensors.Length;

      List<string> overlayIds = settings.RtssSensors;
      List<ISensor> overlay;
      if (overlayIds.Count == 0) {
        overlay = IntegrationDefaults.OverlayDefaults(computer.Hardware);
      } else {
        // In tree order, so each device's readings sit together.
        HashSet<string> wanted = new HashSet<string>(overlayIds, StringComparer.Ordinal);
        overlay = new List<ISensor>();
        foreach (ISensor sensor in index.Sensors)
          if (wanted.Contains(sensor.Identifier.ToString()))
            overlay.Add(sensor);
      }
      overlaySensors = overlay.ToArray();
      overlayCount = overlaySensors.Length;
    }

    // ---- lifetime -----------------------------------------------------------------

    private void Shutdown() {
      lock (lifetime) {
        if (shutDown)
          return;
        shutDown = true;
      }
      try {
        StopPublisher();
      } catch (Exception ex) {
        ApplicationLog.Warning("MQTT did not stop cleanly.", ex);
      }
      // Under the hardware lock (briefly), so an update already running on
      // the sensor thread cannot claim the slot again after the release.
      if (!osd.HoldsSlot)
        return;
      bool locked = System.Threading.Monitor.TryEnter(hardwareLock, 1000);
      try {
        if (osd.HoldsSlot)
          osd.Release();
      } catch (Exception ex) {
        ApplicationLog.Warning("The in-game overlay slot could not be released.", ex);
      } finally {
        if (locked)
          System.Threading.Monitor.Exit(hardwareLock);
      }
    }

    private void RaiseChanged() {
      try {
        Changed?.Invoke(this, EventArgs.Empty);
      } catch (Exception) {
      }
    }

    private static string GetVersion() {
      Assembly assembly = typeof(IntegrationService).Assembly;
      string? informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
      if (informational != null) {
        int plus = informational.IndexOf('+');
        return plus > 0 ? informational.Substring(0, plus) : informational;
      }
      return assembly.GetName().Version?.ToString() ?? "";
    }
  }
}
