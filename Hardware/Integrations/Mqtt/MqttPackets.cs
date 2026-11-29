/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.IO;
using System.Text;

namespace OpenHardwareMonitor.Hardware.Integrations.Mqtt {

  public enum MqttPacketType : byte {
    Connect = 1,
    ConnAck = 2,
    Publish = 3,
    PubAck = 4,
    PubRec = 5,
    PubRel = 6,
    PubComp = 7,
    Subscribe = 8,
    SubAck = 9,
    Unsubscribe = 10,
    UnsubAck = 11,
    PingReq = 12,
    PingResp = 13,
    Disconnect = 14
  }

  public enum MqttQos : byte {
    AtMostOnce = 0,
    AtLeastOnce = 1
  }

  /// <summary>A received control packet: the fixed header split up, and the rest.</summary>
  public sealed class MqttPacket {
    public MqttPacket(MqttPacketType type, byte flags, byte[] body) {
      Type = type;
      Flags = flags;
      Body = body;
    }
    public MqttPacketType Type { get; }
    /// <summary>The low four bits of the first byte.</summary>
    public byte Flags { get; }
    public byte[] Body { get; }
  }

  /// <summary>The last will: published by the broker if the connection is lost.</summary>
  public sealed class MqttWill {
    public MqttWill(string topic, byte[] payload, MqttQos qos, bool retain) {
      Topic = topic;
      Payload = payload;
      Qos = qos;
      Retain = retain;
    }
    public string Topic { get; }
    public byte[] Payload { get; }
    public MqttQos Qos { get; }
    public bool Retain { get; }
  }

  public sealed class MqttProtocolException : Exception {
    public MqttProtocolException(string message) : base(message) { }
  }

  /// <summary>
  /// Encoding and decoding of the MQTT 3.1.1 control packets this client
  /// uses (OASIS standard, 29 October 2014). Only what a publisher needs:
  /// CONNECT, PUBLISH at QoS 0 and 1, PINGREQ and DISCONNECT out, CONNACK,
  /// PUBACK and PINGRESP in. Pure functions on byte arrays, so every packet
  /// is unit tested without a socket.
  /// </summary>
  public static class MqttPackets {

    /// <summary>The largest remaining length the four-byte encoding allows.</summary>
    public const int MaxRemainingLength = 268_435_455;

    public static byte[] Connect(string clientId, string? username, byte[]? password,
      int keepAliveSeconds, bool cleanSession, MqttWill? will) {
      if (password != null && username == null)
        throw new ArgumentException("MQTT 3.1.1 allows a password only together with a user name.");
      if (keepAliveSeconds < 0 || keepAliveSeconds > 65535)
        throw new ArgumentOutOfRangeException(nameof(keepAliveSeconds));

      using (MemoryStream body = new MemoryStream()) {
        WriteString(body, "MQTT");
        body.WriteByte(4);   // protocol level 4 = 3.1.1
        byte flags = 0;
        if (cleanSession) flags |= 0x02;
        if (will != null) {
          flags |= 0x04;
          flags |= (byte)((byte)will.Qos << 3);
          if (will.Retain) flags |= 0x20;
        }
        if (password != null) flags |= 0x40;
        if (username != null) flags |= 0x80;
        body.WriteByte(flags);
        body.WriteByte((byte)(keepAliveSeconds >> 8));
        body.WriteByte((byte)keepAliveSeconds);

        WriteString(body, clientId);
        if (will != null) {
          WriteString(body, will.Topic);
          WriteBinary(body, will.Payload);
        }
        if (username != null)
          WriteString(body, username);
        if (password != null)
          WriteBinary(body, password);
        return Frame((byte)((byte)MqttPacketType.Connect << 4), body.ToArray());
      }
    }

    /// <param name="packetId">Required (non-zero) for QoS 1, ignored for QoS 0.</param>
    public static byte[] Publish(string topic, byte[] payload, MqttQos qos, bool retain,
      int packetId = 0, bool duplicate = false) {
      ValidateTopic(topic);
      if (qos == MqttQos.AtLeastOnce && (packetId <= 0 || packetId > 65535))
        throw new ArgumentException("A QoS 1 publish needs a packet identifier from 1 to 65535.");

      byte first = (byte)((byte)MqttPacketType.Publish << 4);
      if (duplicate && qos != MqttQos.AtMostOnce) first |= 0x08;
      first |= (byte)((byte)qos << 1);
      if (retain) first |= 0x01;

      int topicLength = Encoding.UTF8.GetByteCount(topic);
      int length = 2 + topicLength + (qos != MqttQos.AtMostOnce ? 2 : 0) + payload.Length;
      byte[] body = new byte[length];
      int offset = 0;
      body[offset++] = (byte)(topicLength >> 8);
      body[offset++] = (byte)topicLength;
      offset += Encoding.UTF8.GetBytes(topic, 0, topic.Length, body, offset);
      if (qos != MqttQos.AtMostOnce) {
        body[offset++] = (byte)(packetId >> 8);
        body[offset++] = (byte)packetId;
      }
      Buffer.BlockCopy(payload, 0, body, offset, payload.Length);
      return Frame(first, body);
    }

    public static byte[] PingReq() {
      return new byte[] { (byte)MqttPacketType.PingReq << 4, 0 };
    }

    public static byte[] Disconnect() {
      return new byte[] { (byte)MqttPacketType.Disconnect << 4, 0 };
    }

    /// <summary>
    /// Topic names (not filters) are 1 to 65535 bytes of UTF-8 with no
    /// wildcards and no null character.
    /// </summary>
    public static void ValidateTopic(string topic) {
      if (string.IsNullOrEmpty(topic))
        throw new ArgumentException("The topic is empty.");
      if (topic.IndexOfAny(new[] { '+', '#', '\0' }) >= 0)
        throw new ArgumentException("A topic name cannot contain +, # or a null character: " + topic);
      if (Encoding.UTF8.GetByteCount(topic) > 65535)
        throw new ArgumentException("The topic is longer than 65535 bytes.");
    }

    // ---- framing ------------------------------------------------------------------

    private static byte[] Frame(byte first, byte[] body) {
      if (body.Length > MaxRemainingLength)
        throw new ArgumentException("The packet is larger than MQTT allows.");
      byte[] length = EncodeRemainingLength(body.Length);
      byte[] packet = new byte[1 + length.Length + body.Length];
      packet[0] = first;
      Buffer.BlockCopy(length, 0, packet, 1, length.Length);
      Buffer.BlockCopy(body, 0, packet, 1 + length.Length, body.Length);
      return packet;
    }

    /// <summary>The variable-length encoding: seven bits per byte, low first.</summary>
    public static byte[] EncodeRemainingLength(int length) {
      if (length < 0 || length > MaxRemainingLength)
        throw new ArgumentOutOfRangeException(nameof(length));
      byte[] buffer = new byte[4];
      int count = 0;
      do {
        byte digit = (byte)(length % 128);
        length /= 128;
        if (length > 0)
          digit |= 0x80;
        buffer[count++] = digit;
      } while (length > 0);
      Array.Resize(ref buffer, count);
      return buffer;
    }

    private static void WriteString(Stream stream, string value) {
      WriteBinary(stream, Encoding.UTF8.GetBytes(value));
    }

    private static void WriteBinary(Stream stream, byte[] value) {
      if (value.Length > 65535)
        throw new ArgumentException("A field is longer than 65535 bytes.");
      stream.WriteByte((byte)(value.Length >> 8));
      stream.WriteByte((byte)value.Length);
      stream.Write(value, 0, value.Length);
    }

    // ---- reading ------------------------------------------------------------------

    /// <summary>
    /// Reads one packet. Throws <see cref="EndOfStreamException"/> when the
    /// connection closes and <see cref="MqttProtocolException"/> on a
    /// malformed header or a packet larger than <paramref name="maxLength"/>.
    /// </summary>
    public static MqttPacket Read(Stream stream, int maxLength = 1024 * 1024) {
      int first = ReadByte(stream);
      int length = 0;
      int multiplier = 1;
      for (int i = 0; ; i++) {
        if (i == 4)
          throw new MqttProtocolException("Malformed remaining length.");
        int digit = ReadByte(stream);
        length += (digit & 0x7F) * multiplier;
        if ((digit & 0x80) == 0)
          break;
        multiplier *= 128;
      }
      if (length > maxLength)
        throw new MqttProtocolException("The broker sent a packet of " + length + " bytes.");
      byte[] body = new byte[length];
      int read = 0;
      while (read < length) {
        int n = stream.Read(body, read, length - read);
        if (n <= 0)
          throw new EndOfStreamException("The connection was closed.");
        read += n;
      }
      int type = first >> 4;
      if (type < 1 || type > 14)
        throw new MqttProtocolException("Unknown packet type " + type + ".");
      return new MqttPacket((MqttPacketType)type, (byte)(first & 0x0F), body);
    }

    private static int ReadByte(Stream stream) {
      int b = stream.ReadByte();
      if (b < 0)
        throw new EndOfStreamException("The connection was closed.");
      return b;
    }

    /// <summary>The CONNACK return code (0 = accepted).</summary>
    public static byte ParseConnAck(MqttPacket packet) {
      if (packet.Type != MqttPacketType.ConnAck || packet.Body.Length != 2)
        throw new MqttProtocolException("Expected CONNACK, got " + packet.Type + ".");
      return packet.Body[1];
    }

    public static int ParsePacketId(MqttPacket packet) {
      if (packet.Body.Length < 2)
        throw new MqttProtocolException("A " + packet.Type + " without a packet identifier.");
      return (packet.Body[0] << 8) | packet.Body[1];
    }

    /// <summary>What a CONNACK refusal code means, for the status line.</summary>
    public static string DescribeConnAck(byte code) {
      switch (code) {
        case 0: return "Connection accepted.";
        case 1: return "The broker does not support MQTT 3.1.1.";
        case 2: return "The broker rejected the client identifier.";
        case 3: return "The MQTT service is unavailable.";
        case 4: return "Wrong user name or password.";
        case 5: return "Not authorized: check the user name and password.";
        default: return "The broker refused the connection (code " + code + ").";
      }
    }

    // ---- decoding for tests and the fake broker ------------------------------------

    /// <summary>A PUBLISH split into its parts, for tests and diagnostics.</summary>
    public sealed class PublishInfo {
      public string Topic = "";
      public byte[] Payload = Array.Empty<byte>();
      public MqttQos Qos;
      public bool Retain;
      public bool Duplicate;
      public int PacketId;
      public string PayloadText => Encoding.UTF8.GetString(Payload);
    }

    public static PublishInfo ParsePublish(MqttPacket packet) {
      if (packet.Type != MqttPacketType.Publish)
        throw new MqttProtocolException("Expected PUBLISH, got " + packet.Type + ".");
      byte[] b = packet.Body;
      int topicLength = (b[0] << 8) | b[1];
      PublishInfo info = new PublishInfo {
        Topic = Encoding.UTF8.GetString(b, 2, topicLength),
        Qos = (MqttQos)((packet.Flags >> 1) & 0x03),
        Retain = (packet.Flags & 0x01) != 0,
        Duplicate = (packet.Flags & 0x08) != 0
      };
      int offset = 2 + topicLength;
      if (info.Qos != MqttQos.AtMostOnce) {
        info.PacketId = (b[offset] << 8) | b[offset + 1];
        offset += 2;
      }
      info.Payload = new byte[b.Length - offset];
      Buffer.BlockCopy(b, offset, info.Payload, 0, info.Payload.Length);
      return info;
    }
  }
}
