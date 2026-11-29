/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using OpenHardwareMonitor.Hardware.Integrations.Mqtt;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// An in-process MQTT 3.1.1 broker on loopback, just enough to test the
  /// client: it answers CONNECT, PUBLISH QoS 1 and PINGREQ, records every
  /// packet, keeps retained messages, publishes the will when a client drops
  /// without DISCONNECT, and can cut all connections to test reconnecting.
  /// </summary>
  internal sealed class FakeMqttBroker : IDisposable {

    internal sealed class ConnectInfo {
      public string ClientId = "";
      public string? Username;
      public string? Password;
      public bool CleanSession;
      public ushort KeepAlive;
      public string? WillTopic;
      public string? WillPayload;
      public bool WillRetain;
      public MqttQos WillQos;
    }

    private readonly TcpListener listener;
    private readonly Thread acceptThread;
    private readonly X509Certificate2? certificate;
    private readonly object sync = new object();
    private readonly List<TcpClient> clients = new List<TcpClient>();
    private volatile bool disposed;

    public FakeMqttBroker(X509Certificate2? certificate = null) {
      this.certificate = certificate;
      listener = new TcpListener(IPAddress.Loopback, 0);
      listener.Start();
      Port = ((IPEndPoint)listener.LocalEndpoint).Port;
      acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "Fake MQTT broker" };
      acceptThread.Start();
    }

    public int Port { get; }

    /// <summary>CONNACK return code to answer with (0 accepts).</summary>
    public byte ConnAckCode { get; set; }

    /// <summary>When false, QoS 1 publishes get no PUBACK (a hung broker).</summary>
    public bool Acknowledge { get; set; } = true;

    public List<ConnectInfo> Connects { get; } = new List<ConnectInfo>();
    public List<MqttPackets.PublishInfo> Publishes { get; } = new List<MqttPackets.PublishInfo>();
    public Dictionary<string, string> Retained { get; } = new Dictionary<string, string>();
    public int Disconnects;
    public int Pings;

    public T Locked<T>(Func<FakeMqttBroker, T> read) {
      lock (sync)
        return read(this);
    }

    /// <summary>Waits until the condition holds, checking under the lock.</summary>
    public bool WaitUntil(Func<FakeMqttBroker, bool> condition, int milliseconds = 5000) {
      long deadline = Environment.TickCount64 + milliseconds;
      while (Environment.TickCount64 < deadline) {
        lock (sync) {
          if (condition(this))
            return true;
        }
        Thread.Sleep(10);
      }
      lock (sync)
        return condition(this);
    }

    /// <summary>Closes every connection without warning, like a broker restart.</summary>
    public void DropAll() {
      lock (sync) {
        foreach (TcpClient client in clients) {
          try { client.Client.LingerState = new LingerOption(true, 0); } catch (Exception) { }
          try { client.Close(); } catch (Exception) { }
        }
        clients.Clear();
      }
    }

    private void AcceptLoop() {
      while (!disposed) {
        TcpClient client;
        try {
          client = listener.AcceptTcpClient();
        } catch (Exception) {
          return;
        }
        lock (sync)
          clients.Add(client);
        new Thread(() => Serve(client)) { IsBackground = true }.Start();
      }
    }

    private void Serve(TcpClient client) {
      ConnectInfo? info = null;
      bool graceful = false;
      try {
        Stream stream = client.GetStream();
        if (certificate != null) {
          SslStream ssl = new SslStream(stream, false);
          ssl.AuthenticateAsServer(certificate, false, false);
          stream = ssl;
        }
        while (!disposed) {
          MqttPacket packet = MqttPackets.Read(stream);
          switch (packet.Type) {
            case MqttPacketType.Connect:
              info = ParseConnect(packet.Body);
              lock (sync)
                Connects.Add(info);
              Write(stream, new byte[] { 0x20, 2, 0, ConnAckCode });
              if (ConnAckCode != 0)
                return;
              break;
            case MqttPacketType.Publish:
              MqttPackets.PublishInfo publish = MqttPackets.ParsePublish(packet);
              lock (sync) {
                Publishes.Add(publish);
                if (publish.Retain) {
                  if (publish.Payload.Length == 0)
                    Retained.Remove(publish.Topic);
                  else
                    Retained[publish.Topic] = publish.PayloadText;
                }
              }
              if (publish.Qos == MqttQos.AtLeastOnce && Acknowledge)
                Write(stream, new byte[] { 0x40, 2, (byte)(publish.PacketId >> 8), (byte)publish.PacketId });
              break;
            case MqttPacketType.PingReq:
              lock (sync)
                Pings++;
              Write(stream, new byte[] { 0xD0, 0 });
              break;
            case MqttPacketType.Disconnect:
              graceful = true;
              lock (sync)
                Disconnects++;
              return;
          }
        }
      } catch (Exception) {
        // Connection closed or cut by DropAll.
      } finally {
        if (!graceful && info?.WillTopic != null) {
          lock (sync) {
            Publishes.Add(new MqttPackets.PublishInfo {
              Topic = info.WillTopic, Payload = Encoding.UTF8.GetBytes(info.WillPayload ?? ""),
              Retain = info.WillRetain, Qos = info.WillQos
            });
            if (info.WillRetain)
              Retained[info.WillTopic] = info.WillPayload ?? "";
          }
        }
        try { client.Close(); } catch (Exception) { }
      }
    }

    private static void Write(Stream stream, byte[] bytes) {
      stream.Write(bytes, 0, bytes.Length);
      stream.Flush();
    }

    public static ConnectInfo ParseConnect(byte[] body) {
      int offset = 0;
      string protocol = ReadString(body, ref offset);
      if (protocol != "MQTT" || body[offset++] != 4)
        throw new InvalidDataException("Not MQTT 3.1.1");
      byte flags = body[offset++];
      ConnectInfo info = new ConnectInfo {
        CleanSession = (flags & 0x02) != 0,
        KeepAlive = (ushort)((body[offset] << 8) | body[offset + 1])
      };
      offset += 2;
      info.ClientId = ReadString(body, ref offset);
      if ((flags & 0x04) != 0) {
        info.WillTopic = ReadString(body, ref offset);
        info.WillPayload = ReadString(body, ref offset);
        info.WillQos = (MqttQos)((flags >> 3) & 0x03);
        info.WillRetain = (flags & 0x20) != 0;
      }
      if ((flags & 0x80) != 0)
        info.Username = ReadString(body, ref offset);
      if ((flags & 0x40) != 0)
        info.Password = ReadString(body, ref offset);
      if (offset != body.Length)
        throw new InvalidDataException("Trailing bytes in CONNECT");
      return info;
    }

    private static string ReadString(byte[] body, ref int offset) {
      int length = (body[offset] << 8) | body[offset + 1];
      string value = Encoding.UTF8.GetString(body, offset + 2, length);
      offset += 2 + length;
      return value;
    }

    public void Dispose() {
      disposed = true;
      try { listener.Stop(); } catch (Exception) { }
      DropAll();
    }
  }
}
