/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.Hardware.Integrations.Mqtt {

  public sealed class MqttPublisherOptions {
    public MqttConnectionOptions Connection { get; set; } = new MqttConnectionOptions();
    /// <summary>State and availability topics start with this.</summary>
    public string TopicPrefix { get; set; } = "openhardwaremonitor";
    /// <summary>Home Assistant's discovery prefix; empty turns discovery off.</summary>
    public string DiscoveryPrefix { get; set; } = "homeassistant";
    /// <summary>This computer in topics and ids, e.g. "gaming_pc".</summary>
    public string NodeId { get; set; } = "pc";
    public MqttQos StateQos { get; set; } = MqttQos.AtMostOnce;
    public bool RetainStates { get; set; }
    /// <summary>How often states are sent; used for expire_after.</summary>
    public int IntervalSeconds { get; set; } = 10;
    public string SoftwareVersion { get; set; } = "";
    public TimeSpan MinBackoff { get; set; } = TimeSpan.FromSeconds(2);
    public TimeSpan MaxBackoff { get; set; } = TimeSpan.FromSeconds(60);
  }

  public enum MqttPublisherState {
    Stopped,
    Connecting,
    Connected,
    Waiting
  }

  /// <summary>
  /// Publishes sensor snapshots to an MQTT broker from its own thread.
  ///
  /// The sensor thread only calls <see cref="Submit"/>, which stores the
  /// latest snapshot and wakes the worker: it never waits for the network.
  /// If the broker is slow, older snapshots are simply replaced. The worker
  /// connects with a last will that marks the computer offline, announces
  /// every sensor to Home Assistant once per connection, publishes states,
  /// keeps the connection alive with pings, and reconnects with exponential
  /// backoff (2 s doubling to a minute, with jitter) when anything fails.
  /// </summary>
  public sealed class MqttPublisher : IDisposable {

    private readonly MqttPublisherOptions options;
    private readonly AutoResetEvent wake = new AutoResetEvent(false);
    private readonly ManualResetEvent stop = new ManualResetEvent(false);
    private readonly object statusLock = new object();
    private readonly Random jitter = new Random();
    private IReadOnlyList<SensorSample>? pending;
    private Thread? thread;
    private volatile bool stopping;
    private MqttPublisherState state = MqttPublisherState.Stopped;
    private string status = Tr("Off.");
    private string? lastLoggedError;
    // Other messages (phone notifications as Home Assistant events), sent by the worker.
    private readonly ConcurrentQueue<(string Topic, byte[] Payload, bool Retain)> extras =
      new ConcurrentQueue<(string, byte[], bool)>();
    private volatile (string Topic, byte[] Payload)[] announcements = Array.Empty<(string, byte[])>();
    private const int MaxExtras = 16;

    public MqttPublisher(MqttPublisherOptions options) {
      this.options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public MqttPublisherOptions Options => options;

    public MqttPublisherState State {
      get { lock (statusLock) return state; }
    }

    /// <summary>A sentence for the settings page. Never contains the password.</summary>
    public string Status {
      get { lock (statusLock) return status; }
    }

    /// <summary>Messages published since the last start.</summary>
    public long PublishedCount => Interlocked.Read(ref publishedCount);
    private long publishedCount;

    /// <summary>Raised on the worker thread when <see cref="Status"/> changes.</summary>
    public event EventHandler? StatusChanged;

    public string AvailabilityTopic =>
      HomeAssistantDiscovery.AvailabilityTopic(options.TopicPrefix, options.NodeId);

    public void Start() {
      if (thread != null)
        return;
      stopping = false;
      stop.Reset();
      thread = new Thread(Run) {
        IsBackground = true,
        Name = "MQTT publisher"
      };
      thread.Start();
    }

    /// <summary>
    /// Hands over the latest readings. Returns at once; call it from the
    /// sensor thread. A snapshot not yet sent is replaced.
    /// </summary>
    public void Submit(IReadOnlyList<SensorSample> samples) {
      if (thread == null || stopping)
        return;
      Volatile.Write(ref pending, samples);
      wake.Set();
    }

    /// <summary>
    /// Marks the computer offline, disconnects and ends the worker, waiting
    /// at most <paramref name="timeout"/>. The worker is a background thread,
    /// so a broker that hangs cannot keep the process alive.
    /// </summary>
    public void Stop(TimeSpan timeout) {
      Thread? worker = thread;
      if (worker == null)
        return;
      stopping = true;
      stop.Set();
      wake.Set();
      if (worker != Thread.CurrentThread)
        worker.Join(timeout);
      thread = null;
    }

    public void Dispose() {
      Stop(TimeSpan.FromSeconds(2));
    }

    /// <summary>
    /// Queues one more message (a notification event) for the worker. False
    /// when not connected, or when 16 are already waiting. Never blocks.
    /// </summary>
    public bool TryEnqueue(string topic, byte[] payload, bool retain) {
      if (thread == null || stopping || State != MqttPublisherState.Connected || extras.Count >= MaxExtras)
        return false;
      extras.Enqueue((topic, payload, retain));
      wake.Set();
      return true;
    }

    /// <summary>
    /// Retained messages published on every connection after the
    /// availability message (the notification event entity's discovery
    /// config); published at once when connected now.
    /// </summary>
    public void SetAnnouncements(IReadOnlyList<(string Topic, byte[] Payload)> list) {
      (string, byte[])[] copy = new (string, byte[])[list.Count];
      for (int i = 0; i < list.Count; i++)
        copy[i] = list[i];
      announcements = copy;
      if (State == MqttPublisherState.Connected)
        foreach ((string topic, byte[] payload) in copy)
          TryEnqueue(topic, payload, true);
    }

    // ---- worker -------------------------------------------------------------------

    private MqttConnectionOptions ConnectionWithWill() {
      MqttConnectionOptions connection = options.Connection.Clone();
      connection.Will = new MqttWill(AvailabilityTopic,
        System.Text.Encoding.UTF8.GetBytes(HomeAssistantDiscovery.Offline), MqttQos.AtLeastOnce, true);
      return connection;
    }

    private void Run() {
      TimeSpan backoff = options.MinBackoff;
      string where = options.Connection.Describe();
      while (!stopping) {
        SetStatus(MqttPublisherState.Connecting, TrF("Connecting to {0}…", where));
        MqttClient client = new MqttClient(ConnectionWithWill());
        try {
          client.Connect();
          client.Publish(AvailabilityTopic, HomeAssistantDiscovery.Online, MqttQos.AtLeastOnce, true);
          Interlocked.Increment(ref publishedCount);
          foreach ((string topic, byte[] payload) in announcements) {
            client.Publish(topic, payload, MqttQos.AtLeastOnce, true);
            Interlocked.Increment(ref publishedCount);
          }
          backoff = options.MinBackoff;
          lastLoggedError = null;
          SetStatus(MqttPublisherState.Connected, TrF("Connected to {0}.", where));
          ApplicationLog.Info("MQTT: connected to " + where + ".");
          Serve(client);
          if (stopping) {
            client.Publish(AvailabilityTopic, HomeAssistantDiscovery.Offline, MqttQos.AtLeastOnce, true);
            client.Disconnect();
          }
        } catch (Exception ex) {
          // Everything is caught: an exception escaping a background thread
          // would end the whole application.
          client.Dispose();
          if (stopping)
            break;
          // English for the log, the app's language for the status line.
          string reason;
          using (Translations.Scope(Catalog.English))
            reason = Describe(ex);
          if (!IsNetworkFailure(ex) && reason != lastLoggedError)
            ApplicationLog.Error("MQTT publishing failed unexpectedly.", ex);
          TimeSpan wait = backoff + TimeSpan.FromMilliseconds(
            jitter.Next(0, (int)Math.Max(1, backoff.TotalMilliseconds / 4)));
          SetStatus(MqttPublisherState.Waiting, TrF("Not connected to {0}: {1} Retrying in {2} s.", where, Describe(ex),
            Math.Ceiling(wait.TotalSeconds).ToString(CultureInfo.InvariantCulture)));
          if (reason != lastLoggedError) {
            lastLoggedError = reason;
            ApplicationLog.Warning("MQTT: " + where + ": " + reason);
          }
          if (stop.WaitOne(wait))
            break;
          backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, options.MaxBackoff.Ticks));
        } finally {
          client.Dispose();
        }
      }
      SetStatus(MqttPublisherState.Stopped, Tr("Off."));
    }

    /// <summary>Publishes snapshots as they arrive until stopped or broken.</summary>
    private void Serve(MqttClient client) {
      // Sensors announced to Home Assistant on this connection, by object id.
      Dictionary<string, string> announced = new Dictionary<string, string>(StringComparer.Ordinal);
      bool discovery = options.DiscoveryPrefix.Length > 0;
      int keepAliveWait = Math.Max(500, options.Connection.KeepAliveSeconds * 500);
      int expireAfter = Math.Max(60, options.IntervalSeconds * 3);

      while (!stopping) {
        wake.WaitOne(Math.Min(keepAliveWait, 5000));
        if (stopping)
          return;

        IReadOnlyList<SensorSample>? samples = Interlocked.Exchange(ref pending, null);
        if (samples != null) {
          HashSet<string> current = new HashSet<string>(StringComparer.Ordinal);
          foreach (SensorSample sample in samples) {
            string objectId = SensorSamples.ObjectId(sample.SensorId);
            if (!current.Add(objectId))
              continue;
            if (discovery && !announced.ContainsKey(objectId)) {
              client.Publish(HomeAssistantDiscovery.ConfigTopic(options.DiscoveryPrefix, options.NodeId, objectId),
                HomeAssistantDiscovery.Config(sample, options.NodeId, options.TopicPrefix,
                  options.SoftwareVersion, expireAfter),
                MqttQos.AtLeastOnce, true);
              Interlocked.Increment(ref publishedCount);
              announced.Add(objectId, sample.SensorId);
            }
            if (sample.Value.HasValue && float.IsFinite(sample.Value.Value)) {
              client.Publish(HomeAssistantDiscovery.StateTopic(options.TopicPrefix, options.NodeId, objectId),
                HomeAssistantDiscovery.FormatState(sample, sample.Value.Value),
                options.StateQos, options.RetainStates);
              Interlocked.Increment(ref publishedCount);
            }
          }

          // A sensor no longer chosen (or whose hardware went away) is
          // removed from Home Assistant with an empty retained config.
          if (discovery && announced.Count > current.Count) {
            List<string> gone = new List<string>();
            foreach (string objectId in announced.Keys)
              if (!current.Contains(objectId))
                gone.Add(objectId);
            foreach (string objectId in gone) {
              client.Publish(HomeAssistantDiscovery.ConfigTopic(options.DiscoveryPrefix, options.NodeId, objectId),
                Array.Empty<byte>(), MqttQos.AtLeastOnce, true);
              announced.Remove(objectId);
            }
          }
        } else if (client.PingDue && extras.IsEmpty) {
          client.Ping();
        }

        while (extras.TryDequeue(out (string Topic, byte[] Payload, bool Retain) extra)) {
          client.Publish(extra.Topic, extra.Payload, MqttQos.AtLeastOnce, extra.Retain);
          Interlocked.Increment(ref publishedCount);
        }

        if (client.PeerClosed())
          throw new IOException("The broker closed the connection.");
      }
    }

    private void SetStatus(MqttPublisherState newState, string text) {
      bool changed;
      lock (statusLock) {
        changed = state != newState || status != text;
        state = newState;
        status = text;
      }
      if (changed) {
        try {
          StatusChanged?.Invoke(this, EventArgs.Empty);
        } catch (Exception) {
          // A listener's problem must not stop publishing.
        }
      }
    }

    private static bool IsNetworkFailure(Exception ex) {
      return ex is IOException || ex is SocketException || ex is TimeoutException ||
        ex is MqttConnectException || ex is MqttProtocolException ||
        ex is AuthenticationException || ex is ObjectDisposedException ||
        ex is InvalidOperationException || ex is ArgumentException;
    }

    /// <summary>A short, password-free explanation of a connection failure.</summary>
    public static string Describe(Exception ex) {
      switch (ex) {
        case MqttConnectException refused:
          return refused.Message;
        case AuthenticationException:
          return TrF("The TLS handshake failed ({0}). Check that the broker's certificate is trusted by Windows and matches the address.",
            Innermost(ex).Message.TrimEnd('.'));
        case SocketException socket:
          return DescribeSocket(socket);
        case IOException io when io.InnerException is SocketException inner:
          return DescribeSocket(inner);
        case TimeoutException:
          return ex.Message;
        case MqttProtocolException:
          return TrF("The broker sent something unexpected ({0}).", ex.Message.TrimEnd('.'));
        default:
          return ex.Message;
      }
    }

    private static string DescribeSocket(SocketException socket) {
      switch (socket.SocketErrorCode) {
        case SocketError.ConnectionRefused:
          return Tr("Nothing is listening at that address and port.");
        case SocketError.HostNotFound:
        case SocketError.NoData:
          return Tr("The broker's host name could not be found.");
        case SocketError.TimedOut:
          return Tr("The broker did not answer in time.");
        case SocketError.ConnectionReset:
        case SocketError.ConnectionAborted:
          return Tr("The broker closed the connection.");
        case SocketError.NetworkUnreachable:
        case SocketError.HostUnreachable:
          return Tr("The broker's network cannot be reached.");
        default:
          return socket.Message;
      }
    }

    private static Exception Innermost(Exception ex) {
      while (ex.InnerException != null)
        ex = ex.InnerException;
      return ex;
    }

    /// <summary>
    /// Connects once, waits for the broker to accept, and disconnects. For
    /// the settings page's "Test connection"; run it off the UI thread.
    /// Returns (true, message) on success, (false, reason) otherwise.
    /// </summary>
    public static (bool Ok, string Message) TestConnection(MqttConnectionOptions connection) {
      MqttConnectionOptions test = connection.Clone();
      test.Will = null;
      test.ClientId = connection.ClientId.Length > 18
        ? connection.ClientId.Substring(0, 18) + "-test" : connection.ClientId + "-test";
      MqttClient client = new MqttClient(test);
      try {
        client.Connect();
        client.Ping();
        client.Disconnect();
        return (true, string.IsNullOrEmpty(connection.Username) ? TrF("Connected to {0}.", connection.Describe())
          : TrF("Connected to {0} and signed in.", connection.Describe()));
      } catch (Exception ex) {
        return (false, Describe(ex));
      } finally {
        client.Dispose();
      }
    }
  }
}
