/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace OpenHardwareMonitor.Hardware.Lighting.OpenRgb {

  /// <summary>Packet ids of the OpenRGB SDK protocol used by this client.</summary>
  internal static class OpenRgbPacketId {
    public const uint RequestControllerCount = 0;
    public const uint RequestControllerData = 1;
    public const uint RequestProtocolVersion = 40;
    public const uint SetClientName = 50;
    public const uint DeviceListUpdated = 100;
    public const uint ResizeZone = 1000;
    public const uint UpdateLeds = 1050;
    public const uint UpdateZoneLeds = 1051;
    public const uint UpdateSingleLed = 1052;
    public const uint SetCustomMode = 1100;
    public const uint UpdateMode = 1101;
    public const uint SaveMode = 1102;
  }

  /// <summary>The server sent something this client cannot parse.</summary>
  internal sealed class OpenRgbProtocolException : IOException {
    public OpenRgbProtocolException(string message) : base(message) {
    }
  }

  /// <summary>
  /// Encoding and decoding of OpenRGB SDK packets, without any I/O so every
  /// byte can be unit-tested.
  ///
  /// Wire format (OpenRGB Documentation/OpenRGBSDK.md, NetworkServer.cpp):
  /// a 16-byte header "ORGB", device index, packet id and payload size, all
  /// little-endian uint32, followed by the payload. Strings are a uint16
  /// length that counts a trailing NUL, then the bytes. Colours are uint32
  /// 0x00BBGGRR, so on the wire R, G, B, 0. Variable-size payloads begin
  /// with a uint32 data size that includes its own four bytes.
  ///
  /// Fields added in later protocol versions are read and written only when
  /// the negotiated version includes them: vendor (1), mode brightness (3),
  /// zone segments (4), zone flags, LED display names and controller flags (5).
  /// Protocol 6 replaces device indices with unique ids and is not spoken.
  /// </summary>
  internal static class OpenRgbProtocol {

    public const int HeaderSize = 16;

    /// <summary>The newest protocol this codec can parse.</summary>
    public const uint MaxSupportedVersion = 5;

    /// <summary>
    /// Payloads larger than this are treated as a broken stream. The largest
    /// real controller (a full-size keyboard with names) is tens of kilobytes.
    /// </summary>
    public const int MaxPayloadSize = 8 * 1024 * 1024;

    private const uint EmptyMatrixCell = 0xFFFFFFFF;

    private static ReadOnlySpan<byte> Magic => new byte[] { (byte)'O', (byte)'R', (byte)'G', (byte)'B' };

    // ---- header ---------------------------------------------------------------

    public readonly struct Header {
      public Header(uint deviceIndex, uint packetId, uint payloadSize) {
        DeviceIndex = deviceIndex;
        PacketId = packetId;
        PayloadSize = payloadSize;
      }
      public uint DeviceIndex { get; }
      public uint PacketId { get; }
      public uint PayloadSize { get; }
    }

    public static void WriteHeader(Span<byte> destination, uint deviceIndex, uint packetId,
      uint payloadSize) {
      Magic.CopyTo(destination);
      BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(4), deviceIndex);
      BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(8), packetId);
      BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(12), payloadSize);
    }

    /// <exception cref="OpenRgbProtocolException">Bad magic or an implausible size.</exception>
    public static Header ReadHeader(ReadOnlySpan<byte> source) {
      if (source.Length < HeaderSize)
        throw new OpenRgbProtocolException("The packet header is incomplete.");
      if (!source.Slice(0, 4).SequenceEqual(Magic))
        throw new OpenRgbProtocolException("The server did not answer with the OpenRGB SDK protocol.");
      uint size = BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(12));
      if (size > MaxPayloadSize)
        throw new OpenRgbProtocolException("The server announced an implausibly large packet.");
      return new Header(BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(4)),
        BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(8)), size);
    }

    public static byte[] BuildPacket(uint deviceIndex, uint packetId, ReadOnlySpan<byte> payload) {
      byte[] packet = new byte[HeaderSize + payload.Length];
      WriteHeader(packet, deviceIndex, packetId, (uint)payload.Length);
      payload.CopyTo(packet.AsSpan(HeaderSize));
      return packet;
    }

    // ---- client requests ---------------------------------------------------------

    public static byte[] BuildRequestProtocolVersion(uint clientVersion) {
      byte[] payload = new byte[4];
      BinaryPrimitives.WriteUInt32LittleEndian(payload, clientVersion);
      return BuildPacket(0, OpenRgbPacketId.RequestProtocolVersion, payload);
    }

    public static byte[] BuildSetClientName(string name) {
      byte[] text = Encoding.UTF8.GetBytes(name);
      byte[] payload = new byte[text.Length + 1];
      text.CopyTo(payload, 0);
      return BuildPacket(0, OpenRgbPacketId.SetClientName, payload);
    }

    public static byte[] BuildRequestControllerCount() {
      return BuildPacket(0, OpenRgbPacketId.RequestControllerCount, ReadOnlySpan<byte>.Empty);
    }

    /// <summary>Protocol 0 servers expect no payload; later ones the client's version.</summary>
    public static byte[] BuildRequestControllerData(uint deviceIndex, uint protocolVersion) {
      if (protocolVersion == 0)
        return BuildPacket(deviceIndex, OpenRgbPacketId.RequestControllerData, ReadOnlySpan<byte>.Empty);
      byte[] payload = new byte[4];
      BinaryPrimitives.WriteUInt32LittleEndian(payload, protocolVersion);
      return BuildPacket(deviceIndex, OpenRgbPacketId.RequestControllerData, payload);
    }

    public static byte[] BuildSetCustomMode(uint deviceIndex) {
      return BuildPacket(deviceIndex, OpenRgbPacketId.SetCustomMode, ReadOnlySpan<byte>.Empty);
    }

    /// <summary>data_size, num_colors, colours: one per LED of the device.</summary>
    public static byte[] BuildUpdateLeds(uint deviceIndex, ReadOnlySpan<RgbColor> colors) {
      CheckColorCount(colors.Length);
      int size = 4 + 2 + 4 * colors.Length;
      byte[] packet = new byte[HeaderSize + size];
      WriteHeader(packet, deviceIndex, OpenRgbPacketId.UpdateLeds, (uint)size);
      Span<byte> p = packet.AsSpan(HeaderSize);
      BinaryPrimitives.WriteUInt32LittleEndian(p, (uint)size);
      BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(4), (ushort)colors.Length);
      WriteColors(p.Slice(6), colors);
      return packet;
    }

    /// <summary>data_size, zone index, num_colors, colours: one per LED of the zone.</summary>
    public static byte[] BuildUpdateZoneLeds(uint deviceIndex, uint zoneIndex,
      ReadOnlySpan<RgbColor> colors) {
      CheckColorCount(colors.Length);
      int size = 4 + 4 + 2 + 4 * colors.Length;
      byte[] packet = new byte[HeaderSize + size];
      WriteHeader(packet, deviceIndex, OpenRgbPacketId.UpdateZoneLeds, (uint)size);
      Span<byte> p = packet.AsSpan(HeaderSize);
      BinaryPrimitives.WriteUInt32LittleEndian(p, (uint)size);
      BinaryPrimitives.WriteUInt32LittleEndian(p.Slice(4), zoneIndex);
      BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(8), (ushort)colors.Length);
      WriteColors(p.Slice(10), colors);
      return packet;
    }

    /// <summary>LED index and colour; this packet has no data_size field.</summary>
    public static byte[] BuildUpdateSingleLed(uint deviceIndex, int ledIndex, RgbColor color) {
      byte[] packet = new byte[HeaderSize + 8];
      WriteHeader(packet, deviceIndex, OpenRgbPacketId.UpdateSingleLed, 8);
      BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(HeaderSize), ledIndex);
      WriteColor(packet.AsSpan(HeaderSize + 4), color);
      return packet;
    }

    /// <summary>data_size, mode index, then the mode as the server described it.</summary>
    public static byte[] BuildUpdateMode(uint deviceIndex, int modeIndex, OpenRgbMode mode,
      uint protocolVersion) {
      Writer body = new Writer();
      body.UInt32(0); // data_size, patched below
      body.Int32(modeIndex);
      WriteMode(body, mode, protocolVersion);
      byte[] payload = body.ToArray();
      BinaryPrimitives.WriteUInt32LittleEndian(payload, (uint)payload.Length);
      return BuildPacket(deviceIndex, OpenRgbPacketId.UpdateMode, payload);
    }

    private static void CheckColorCount(int count) {
      if (count > ushort.MaxValue)
        throw new ArgumentOutOfRangeException(nameof(count), "OpenRGB packets carry at most 65535 colours.");
    }

    private static void WriteColors(Span<byte> destination, ReadOnlySpan<RgbColor> colors) {
      for (int i = 0; i < colors.Length; i++)
        WriteColor(destination.Slice(4 * i), colors[i]);
    }

    private static void WriteColor(Span<byte> destination, RgbColor color) {
      destination[0] = color.R;
      destination[1] = color.G;
      destination[2] = color.B;
      destination[3] = 0;
    }

    // ---- server replies -----------------------------------------------------------

    public static uint ReadUInt32Reply(ReadOnlySpan<byte> payload) {
      if (payload.Length < 4)
        throw new OpenRgbProtocolException("The reply is shorter than expected.");
      return BinaryPrimitives.ReadUInt32LittleEndian(payload);
    }

    /// <summary>Parses a REQUEST_CONTROLLER_DATA reply.</summary>
    /// <exception cref="OpenRgbProtocolException">The payload is malformed.</exception>
    public static OpenRgbController ParseController(ReadOnlySpan<byte> payload, uint protocolVersion,
      int index = 0) {
      Reader r = new Reader(payload);
      uint dataSize = r.UInt32();
      if (dataSize > payload.Length || dataSize < 4)
        throw new OpenRgbProtocolException("The controller data size does not match the packet.");
      r = new Reader(payload.Slice(0, (int)dataSize));
      r.UInt32();

      OpenRgbController c = new OpenRgbController { Index = index };
      c.Type = r.Int32();
      c.Name = r.String();
      if (protocolVersion >= 1)
        c.Vendor = r.String();
      c.Description = r.String();
      c.Version = r.String();
      c.Serial = r.String();
      c.Location = r.String();

      int modeCount = r.UInt16();
      c.ActiveMode = r.Int32();
      for (int i = 0; i < modeCount; i++)
        c.Modes.Add(ReadMode(ref r, protocolVersion));

      int zoneCount = r.UInt16();
      for (int i = 0; i < zoneCount; i++)
        c.Zones.Add(ReadZone(ref r, protocolVersion));

      int ledCount = r.UInt16();
      for (int i = 0; i < ledCount; i++)
        c.Leds.Add(new OpenRgbLed { Name = r.String(), Value = r.UInt32() });

      c.Colors = ReadColors(ref r, r.UInt16());

      if (protocolVersion >= 5) {
        int names = r.UInt16();
        for (int i = 0; i < names; i++)
          c.LedDisplayNames.Add(r.String());
        c.Flags = r.UInt32();
      }
      return c;
    }

    private static OpenRgbMode ReadMode(ref Reader r, uint version) {
      OpenRgbMode m = new OpenRgbMode();
      m.Name = r.String();
      m.Value = r.Int32();
      m.Flags = (OpenRgbModeFlags)r.UInt32();
      m.SpeedMin = r.UInt32();
      m.SpeedMax = r.UInt32();
      if (version >= 3) {
        m.BrightnessMin = r.UInt32();
        m.BrightnessMax = r.UInt32();
      }
      m.ColorsMin = r.UInt32();
      m.ColorsMax = r.UInt32();
      m.Speed = r.UInt32();
      if (version >= 3)
        m.Brightness = r.UInt32();
      m.Direction = r.UInt32();
      m.ColorMode = r.UInt32();
      m.Colors = ReadColors(ref r, r.UInt16());
      return m;
    }

    private static OpenRgbZone ReadZone(ref Reader r, uint version) {
      OpenRgbZone z = new OpenRgbZone();
      z.Name = r.String();
      z.Type = r.Int32();
      z.LedsMin = r.UInt32();
      z.LedsMax = r.UInt32();
      z.LedCount = r.UInt32();
      int matrixLength = r.UInt16();
      if (matrixLength > 0) {
        if (matrixLength < 8)
          throw new OpenRgbProtocolException("A zone matrix is too short.");
        z.MatrixHeight = r.UInt32();
        z.MatrixWidth = r.UInt32();
        long cells = (long)z.MatrixHeight * z.MatrixWidth;
        if (cells * 4 != matrixLength - 8)
          throw new OpenRgbProtocolException("A zone matrix size does not match its dimensions.");
        uint[] map = new uint[cells];
        for (int i = 0; i < map.Length; i++)
          map[i] = r.UInt32();
        z.MatrixMap = map;
      }
      if (version >= 4) {
        int segments = r.UInt16();
        for (int i = 0; i < segments; i++)
          z.Segments.Add(new OpenRgbSegment {
            Name = r.String(),
            Type = r.Int32(),
            StartIndex = r.UInt32(),
            LedCount = r.UInt32()
          });
      }
      if (version >= 5)
        z.Flags = r.UInt32();
      return z;
    }

    private static RgbColor[] ReadColors(ref Reader r, int count) {
      if (count == 0)
        return Array.Empty<RgbColor>();
      RgbColor[] colors = new RgbColor[count];
      for (int i = 0; i < count; i++) {
        ReadOnlySpan<byte> bytes = r.Bytes(4);
        colors[i] = new RgbColor(bytes[0], bytes[1], bytes[2]);
      }
      return colors;
    }

    // ---- serialisation of server data (fake servers in tests, UPDATEMODE) -----------

    /// <summary>The REQUEST_CONTROLLER_DATA reply payload a server would send.</summary>
    public static byte[] SerializeController(OpenRgbController c, uint protocolVersion) {
      Writer w = new Writer();
      w.UInt32(0); // data_size, patched below
      w.Int32(c.Type);
      w.String(c.Name);
      if (protocolVersion >= 1)
        w.String(c.Vendor);
      w.String(c.Description);
      w.String(c.Version);
      w.String(c.Serial);
      w.String(c.Location);
      w.UInt16((ushort)c.Modes.Count);
      w.Int32(c.ActiveMode);
      foreach (OpenRgbMode mode in c.Modes)
        WriteMode(w, mode, protocolVersion);
      w.UInt16((ushort)c.Zones.Count);
      foreach (OpenRgbZone z in c.Zones) {
        w.String(z.Name);
        w.Int32(z.Type);
        w.UInt32(z.LedsMin);
        w.UInt32(z.LedsMax);
        w.UInt32(z.LedCount);
        if (z.MatrixMap == null) {
          w.UInt16(0);
        } else {
          w.UInt16((ushort)(8 + 4 * z.MatrixMap.Length));
          w.UInt32(z.MatrixHeight);
          w.UInt32(z.MatrixWidth);
          foreach (uint cell in z.MatrixMap)
            w.UInt32(cell);
        }
        if (protocolVersion >= 4) {
          w.UInt16((ushort)z.Segments.Count);
          foreach (OpenRgbSegment s in z.Segments) {
            w.String(s.Name);
            w.Int32(s.Type);
            w.UInt32(s.StartIndex);
            w.UInt32(s.LedCount);
          }
        }
        if (protocolVersion >= 5)
          w.UInt32(z.Flags);
      }
      w.UInt16((ushort)c.Leds.Count);
      foreach (OpenRgbLed led in c.Leds) {
        w.String(led.Name);
        w.UInt32(led.Value);
      }
      w.Colors(c.Colors);
      if (protocolVersion >= 5) {
        w.UInt16((ushort)c.LedDisplayNames.Count);
        foreach (string name in c.LedDisplayNames)
          w.String(name);
        w.UInt32(c.Flags);
      }
      byte[] data = w.ToArray();
      BinaryPrimitives.WriteUInt32LittleEndian(data, (uint)data.Length);
      return data;
    }

    private static void WriteMode(Writer w, OpenRgbMode m, uint version) {
      w.String(m.Name);
      w.Int32(m.Value);
      w.UInt32((uint)m.Flags);
      w.UInt32(m.SpeedMin);
      w.UInt32(m.SpeedMax);
      if (version >= 3) {
        w.UInt32(m.BrightnessMin);
        w.UInt32(m.BrightnessMax);
      }
      w.UInt32(m.ColorsMin);
      w.UInt32(m.ColorsMax);
      w.UInt32(m.Speed);
      if (version >= 3)
        w.UInt32(m.Brightness);
      w.UInt32(m.Direction);
      w.UInt32(m.ColorMode);
      w.Colors(m.Colors);
    }

    /// <summary>Parses an UPDATEMODE payload (used by fake servers in tests).</summary>
    public static OpenRgbMode ParseUpdateMode(ReadOnlySpan<byte> payload, uint protocolVersion,
      out int modeIndex) {
      Reader r = new Reader(payload);
      r.UInt32();
      modeIndex = r.Int32();
      return ReadMode(ref r, protocolVersion);
    }

    /// <summary>Parses an UPDATELEDS payload (used by fake servers in tests).</summary>
    public static RgbColor[] ParseUpdateLeds(ReadOnlySpan<byte> payload) {
      Reader r = new Reader(payload);
      r.UInt32();
      return ReadColors(ref r, r.UInt16());
    }

    /// <summary>Converts a matrix cell to a zone LED index, or -1 for an empty cell.</summary>
    public static int MatrixCellToLed(uint cell) {
      return cell == EmptyMatrixCell || cell > int.MaxValue ? -1 : (int)cell;
    }

    // ---- primitives --------------------------------------------------------------------

    private ref struct Reader {
      private readonly ReadOnlySpan<byte> data;
      private int position;

      public Reader(ReadOnlySpan<byte> data) {
        this.data = data;
        position = 0;
      }

      public ReadOnlySpan<byte> Bytes(int count) {
        if (count < 0 || position + count > data.Length)
          throw new OpenRgbProtocolException("The controller data ended early.");
        ReadOnlySpan<byte> slice = data.Slice(position, count);
        position += count;
        return slice;
      }

      public ushort UInt16() {
        return BinaryPrimitives.ReadUInt16LittleEndian(Bytes(2));
      }

      public uint UInt32() {
        return BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
      }

      public int Int32() {
        return BinaryPrimitives.ReadInt32LittleEndian(Bytes(4));
      }

      public string String() {
        int length = UInt16();
        ReadOnlySpan<byte> bytes = Bytes(length);
        int end = bytes.IndexOf((byte)0);
        if (end >= 0)
          bytes = bytes.Slice(0, end);
        return Encoding.UTF8.GetString(bytes);
      }
    }

    private sealed class Writer {
      private readonly MemoryStream stream = new MemoryStream();
      private readonly byte[] scratch = new byte[4];

      public void UInt16(ushort value) {
        BinaryPrimitives.WriteUInt16LittleEndian(scratch, value);
        stream.Write(scratch, 0, 2);
      }

      public void UInt32(uint value) {
        BinaryPrimitives.WriteUInt32LittleEndian(scratch, value);
        stream.Write(scratch, 0, 4);
      }

      public void Int32(int value) {
        BinaryPrimitives.WriteInt32LittleEndian(scratch, value);
        stream.Write(scratch, 0, 4);
      }

      public void String(string value) {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        UInt16((ushort)(bytes.Length + 1));
        stream.Write(bytes, 0, bytes.Length);
        stream.WriteByte(0);
      }

      public void Colors(IReadOnlyList<RgbColor> colors) {
        UInt16((ushort)colors.Count);
        foreach (RgbColor color in colors) {
          stream.WriteByte(color.R);
          stream.WriteByte(color.G);
          stream.WriteByte(color.B);
          stream.WriteByte(0);
        }
      }

      public byte[] ToArray() {
        return stream.ToArray();
      }
    }
  }
}
