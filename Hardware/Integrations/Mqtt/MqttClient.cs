/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace OpenHardwareMonitor.Hardware.Integrations.Mqtt {

  /// <summary>Where and how to connect. The password is never logged or shown.</summary>
  public sealed class MqttConnectionOptions {
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1883;
    public bool UseTls { get; set; }
    /// <summary>Null or empty: connect without signing in.</summary>
    public string? Username { get; set; }
    /// <summary>Used only together with a user name.</summary>
    public string? Password { get; set; }
    public string ClientId { get; set; } = "openhardwaremonitor";
    public int KeepAliveSeconds { get; set; } = 60;
    public MqttWill? Will { get; set; }
    /// <summary>For connecting, the TLS handshake and each acknowledgement.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(10);
    /// <summary>
    /// Replaces the system's certificate validation. Only tests set this;
    /// the application always validates the broker's certificate.
    /// </summary>
    public RemoteCertificateValidationCallback? CertificateValidation { get; set; }

    public MqttConnectionOptions Clone() {
      return (MqttConnectionOptions)MemberwiseClone();
    }

    /// <summary>"broker.lan:1883" or "broker.lan:8883 (TLS)", for status lines.</summary>
    public string Describe() {
      return Host + ":" + Port.ToString(System.Globalization.CultureInfo.InvariantCulture) +
        (UseTls ? " (TLS)" : "");
    }
  }

  /// <summary>
  /// A minimal MQTT 3.1.1 publisher connection: CONNECT (optionally with a
  /// user name, password and last will), PUBLISH at QoS 0 or 1 with retain,
  /// PINGREQ and DISCONNECT, over TCP or TLS. Synchronous and meant to be
  /// owned by one worker thread; every network wait has a timeout, so a
  /// broker that stops answering surfaces as an exception, never a hang.
  /// It never subscribes, so the broker sends nothing it did not ask for.
  /// </summary>
  public sealed class MqttClient : IDisposable {

    private readonly MqttConnectionOptions options;
    private TcpClient? tcp;
    private Stream? stream;
    private ushort lastPacketId;
    private long lastSentTicks;

    public MqttClient(MqttConnectionOptions options) {
      this.options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public bool IsConnected { get; private set; }

    /// <summary>
    /// Connects and waits for the broker to accept. Throws
    /// <see cref="MqttConnectException"/> when it refuses, and socket, TLS,
    /// timeout or protocol exceptions otherwise.
    /// </summary>
    public void Connect() {
      if (IsConnected)
        throw new InvalidOperationException("Already connected.");
      if (string.IsNullOrWhiteSpace(options.Host))
        throw new ArgumentException("No broker address is set.");

      int timeout = (int)options.Timeout.TotalMilliseconds;
      TcpClient client = new TcpClient { NoDelay = true };
      tcp = client;
      using (CancellationTokenSource cancel = new CancellationTokenSource(options.Timeout)) {
        try {
          client.ConnectAsync(options.Host, options.Port, cancel.Token).AsTask().GetAwaiter().GetResult();
        } catch (OperationCanceledException) {
          throw new TimeoutException("The broker at " + options.Describe() + " did not answer within " +
            options.Timeout.TotalSeconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " s.");
        }
      }
      NetworkStream network = client.GetStream();
      network.ReadTimeout = timeout;
      network.WriteTimeout = timeout;
      stream = network;

      if (options.UseTls) {
        SslStream ssl = new SslStream(network, false, options.CertificateValidation);
        stream = ssl;
        ssl.ReadTimeout = timeout;
        ssl.WriteTimeout = timeout;
        ssl.AuthenticateAsClient(new SslClientAuthenticationOptions {
          TargetHost = options.Host,
          CertificateRevocationCheckMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck
        });
      }

      bool signIn = !string.IsNullOrEmpty(options.Username);
      byte[]? password = signIn && options.Password != null
        ? Encoding.UTF8.GetBytes(options.Password) : null;
      try {
        Write(MqttPackets.Connect(options.ClientId, signIn ? options.Username : null,
          password, options.KeepAliveSeconds, true, options.Will));
      } finally {
        if (password != null)
          Array.Clear(password);
      }

      MqttPacket reply = MqttPackets.Read(stream);
      byte code = MqttPackets.ParseConnAck(reply);
      if (code != 0)
        throw new MqttConnectException(code, MqttPackets.DescribeConnAck(code));
      IsConnected = true;
    }

    /// <summary>
    /// Publishes a message. At QoS 1 it waits for the broker's PUBACK, so a
    /// return means the broker has the message.
    /// </summary>
    public void Publish(string topic, byte[] payload, MqttQos qos, bool retain) {
      EnsureConnected();
      if (qos == MqttQos.AtMostOnce) {
        Write(MqttPackets.Publish(topic, payload, qos, retain));
        return;
      }
      ushort id = NextPacketId();
      Write(MqttPackets.Publish(topic, payload, qos, retain, id));
      WaitFor(MqttPacketType.PubAck, id);
    }

    public void Publish(string topic, string payload, MqttQos qos, bool retain) {
      Publish(topic, Encoding.UTF8.GetBytes(payload), qos, retain);
    }

    /// <summary>
    /// True once nothing has been sent for half the keep-alive period; the
    /// broker drops a client that stays silent for 1.5 periods.
    /// </summary>
    public bool PingDue {
      get {
        long idle = Environment.TickCount64 - Interlocked.Read(ref lastSentTicks);
        return IsConnected && idle >= options.KeepAliveSeconds * 500L;
      }
    }

    /// <summary>Sends PINGREQ and waits for PINGRESP, proving the connection works.</summary>
    public void Ping() {
      EnsureConnected();
      Write(MqttPackets.PingReq());
      WaitFor(MqttPacketType.PingResp, null);
    }

    /// <summary>
    /// Whether the broker closed the connection (or sent something
    /// unexpected) since the last exchange. Cheap: a zero-timeout poll.
    /// </summary>
    public bool PeerClosed() {
      Socket? socket = tcp?.Client;
      if (socket == null || !IsConnected)
        return true;
      try {
        // Readable with nothing to read means the peer closed. Readable with
        // data is left alone: over TLS 1.3 the server sends session tickets
        // after the handshake, which the next read (a ping or an
        // acknowledgement) consumes along with anything stale.
        return socket.Poll(0, SelectMode.SelectRead) && socket.Available == 0;
      } catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException) {
        return true;
      }
    }

    /// <summary>Says goodbye (so the broker does not publish the will) and closes.</summary>
    public void Disconnect() {
      if (IsConnected) {
        try {
          Write(MqttPackets.Disconnect());
        } catch (Exception ex) when (ex is IOException || ex is SocketException ||
          ex is ObjectDisposedException) {
        }
      }
      Close();
    }

    /// <summary>Closes without DISCONNECT; the broker then publishes the will.</summary>
    public void Dispose() {
      Close();
    }

    private void Close() {
      IsConnected = false;
      try { stream?.Dispose(); } catch (Exception) { }
      try { tcp?.Dispose(); } catch (Exception) { }
      stream = null;
      tcp = null;
    }

    private void EnsureConnected() {
      if (!IsConnected || stream == null)
        throw new InvalidOperationException("Not connected.");
    }

    private ushort NextPacketId() {
      lastPacketId++;
      if (lastPacketId == 0)
        lastPacketId = 1;
      return lastPacketId;
    }

    private void Write(byte[] packet) {
      Stream s = stream ?? throw new InvalidOperationException("Not connected.");
      s.Write(packet, 0, packet.Length);
      s.Flush();
      Interlocked.Exchange(ref lastSentTicks, Environment.TickCount64);
    }

    /// <summary>
    /// Reads until the expected acknowledgement arrives. Stale replies (a
    /// PINGRESP after a timeout, a PUBACK for an earlier message) are skipped.
    /// </summary>
    private void WaitFor(MqttPacketType type, int? packetId) {
      Stream s = stream ?? throw new InvalidOperationException("Not connected.");
      long deadline = Environment.TickCount64 + (long)options.Timeout.TotalMilliseconds;
      while (true) {
        MqttPacket packet;
        try {
          packet = MqttPackets.Read(s);
        } catch (IOException ex) when (ex.InnerException is SocketException socket &&
          socket.SocketErrorCode == SocketError.TimedOut) {
          throw new TimeoutException("The broker did not acknowledge within " +
            options.Timeout.TotalSeconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " s.");
        }
        if (packet.Type == type &&
          (packetId == null || MqttPackets.ParsePacketId(packet) == packetId.Value))
          return;
        if (packet.Type == MqttPacketType.Publish)
          throw new MqttProtocolException("The broker sent a message although nothing was subscribed.");
        if (Environment.TickCount64 > deadline)
          throw new TimeoutException("The broker did not acknowledge in time.");
      }
    }
  }

  /// <summary>The broker answered CONNECT with a refusal.</summary>
  public sealed class MqttConnectException : Exception {
    public MqttConnectException(byte returnCode, string message) : base(message) {
      ReturnCode = returnCode;
    }
    public byte ReturnCode { get; }
  }
}
