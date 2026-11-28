/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Text;
using OpenHardwareMonitor.Hardware.Lighting;
using OpenHardwareMonitor.Hardware.Lighting.OpenRgb;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class OpenRgbProtocolTests {

    /// <summary>Builds payloads byte by byte, independently of the codec under test.</summary>
    private sealed class Bytes {
      private readonly List<byte> data = new List<byte>();
      public Bytes U16(int v) { data.Add((byte)v); data.Add((byte)(v >> 8)); return this; }
      public Bytes U32(uint v) { for (int i = 0; i < 4; i++) data.Add((byte)(v >> (8 * i))); return this; }
      public Bytes I32(int v) { return U32((uint)v); }
      public Bytes Str(string s) {
        byte[] b = Encoding.ASCII.GetBytes(s);
        U16(b.Length + 1);
        data.AddRange(b);
        data.Add(0);
        return this;
      }
      public Bytes Rgb(byte r, byte g, byte b) { data.Add(r); data.Add(g); data.Add(b); data.Add(0); return this; }
      public byte[] WithSize() {
        byte[] result = new byte[data.Count + 4];
        BitConverter.GetBytes((uint)result.Length).CopyTo(result, 0);
        data.CopyTo(result, 4);
        return result;
      }
    }

    // A "recorded" REQUEST_CONTROLLER_DATA reply of a protocol 0 server: an
    // LED strip with one mode, one linear zone of three LEDs.
    private static byte[] StripV0() {
      return new Bytes()
        .I32(4)                                   // type: LED strip
        .Str("Strip")                             // name
        .Str("Addressable strip")                 // description
        .Str("1.2")                               // version
        .Str("SN1")                               // serial
        .Str("COM3")                              // location
        .U16(1)                                   // num_modes
        .I32(0)                                   // active_mode
        .Str("Direct").I32(0xFFFF).U32(1 << 5)    // name, value, flags
        .U32(0).U32(0)                            // speed min/max
        .U32(0).U32(0)                            // colors min/max
        .U32(0).U32(0).U32(1)                     // speed, direction, color_mode
        .U16(0)                                   // mode colours
        .U16(1)                                   // num_zones
        .Str("Strip").I32(1).U32(1).U32(60).U32(3).U16(0)
        .U16(3)                                   // num_leds
        .Str("LED 1").U32(0).Str("LED 2").U32(1).Str("LED 3").U32(2)
        .U16(3).Rgb(255, 0, 0).Rgb(0, 255, 0).Rgb(0, 0, 255)
        .WithSize();
    }

    [Fact]
    public void ParsesAHandBuiltProtocol0Controller() {
      OpenRgbController c = OpenRgbProtocol.ParseController(StripV0(), 0, 7);
      Assert.Equal(7, c.Index);
      Assert.Equal(4, c.Type);
      Assert.Equal("Strip", c.Name);
      Assert.Equal("", c.Vendor);
      Assert.Equal("Addressable strip", c.Description);
      Assert.Equal("COM3", c.Location);
      OpenRgbMode mode = Assert.Single(c.Modes);
      Assert.Equal("Direct", mode.Name);
      Assert.Equal(0xFFFF, mode.Value);
      Assert.Equal(OpenRgbModeFlags.HasPerLedColor, mode.Flags);
      OpenRgbZone zone = Assert.Single(c.Zones);
      Assert.Equal(3u, zone.LedCount);
      Assert.Null(zone.MatrixMap);
      Assert.Equal(3, c.Leds.Count);
      Assert.Equal("LED 3", c.Leds[2].Name);
      Assert.Equal(new[] { new RgbColor(255, 0, 0), new RgbColor(0, 255, 0), new RgbColor(0, 0, 255) }, c.Colors);
      Assert.Equal(0, c.FindDirectMode());
    }

    [Fact]
    public void ParsesAHandBuiltProtocol4ControllerWithMatrixAndSegments() {
      byte[] payload = new Bytes()
        .I32(5).Str("Board").Str("Vendor").Str("Desc").Str("V").Str("").Str("Loc")
        .U16(1).I32(0)
        .Str("Static").I32(1).U32((1 << 4) | (1 << 6))
        .U32(1).U32(2)              // speed min/max
        .U32(10).U32(200)           // brightness min/max (v3+)
        .U32(1).U32(1)              // colors min/max
        .U32(1).U32(150)            // speed, brightness (v3+)
        .U32(0).U32(2)              // direction, color mode
        .U16(1).Rgb(1, 2, 3)
        .U16(1)
        .Str("Keys").I32(2).U32(4).U32(4).U32(4)
        .U16(8 + 4 * 4).U32(2).U32(2).U32(0).U32(1).U32(0xFFFFFFFF).U32(3)
        .U16(1).Str("Seg").I32(1).U32(0).U32(4)   // segments (v4+)
        .U16(4).Str("A").U32(0).Str("B").U32(1).Str("C").U32(2).Str("D").U32(3)
        .U16(0)
        .WithSize();
      OpenRgbController c = OpenRgbProtocol.ParseController(payload, 4);
      Assert.Equal("Vendor", c.Vendor);
      OpenRgbMode mode = c.Modes[0];
      Assert.Equal(10u, mode.BrightnessMin);
      Assert.Equal(200u, mode.BrightnessMax);
      Assert.Equal(150u, mode.Brightness);
      Assert.Equal(new RgbColor(1, 2, 3), Assert.Single(mode.Colors));
      OpenRgbZone zone = c.Zones[0];
      Assert.Equal(2u, zone.MatrixWidth);
      Assert.Equal(new uint[] { 0, 1, 0xFFFFFFFF, 3 }, zone.MatrixMap);
      Assert.Equal("Seg", Assert.Single(zone.Segments).Name);
      Assert.Equal(-1, OpenRgbProtocol.MatrixCellToLed(0xFFFFFFFF));
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(2u)]
    [InlineData(3u)]
    [InlineData(4u)]
    [InlineData(5u)]
    public void SerialisedControllersRoundTripAtEveryVersion(uint version) {
      OpenRgbController original = FakeOpenRgbServer.Keyboard();
      original.LedDisplayNames.Add("Escape");
      original.Flags = 3;
      original.Zones[0].Flags = 9;
      byte[] payload = OpenRgbProtocol.SerializeController(original, version);
      OpenRgbController parsed = OpenRgbProtocol.ParseController(payload, version);

      Assert.Equal(original.Name, parsed.Name);
      Assert.Equal(version >= 1 ? original.Vendor : "", parsed.Vendor);
      Assert.Equal(original.Modes.Count, parsed.Modes.Count);
      Assert.Equal(version >= 3 ? 255u : 0u, parsed.Modes[0].BrightnessMax);
      Assert.Equal(2, parsed.Zones.Count);
      Assert.Equal(original.Zones[0].MatrixMap, parsed.Zones[0].MatrixMap);
      Assert.Equal(version >= 4 ? 1 : 0, parsed.Zones[0].Segments.Count);
      Assert.Equal(version >= 5 ? 9u : 0u, parsed.Zones[0].Flags);
      Assert.Equal(version >= 5 ? 1 : 0, parsed.LedDisplayNames.Count);
      Assert.Equal(version >= 5 ? 3u : 0u, parsed.Flags);
      Assert.Equal(12, parsed.Leds.Count);
    }

    [Fact]
    public void HeaderIsLittleEndianWithMagic() {
      byte[] packet = OpenRgbProtocol.BuildSetCustomMode(3);
      Assert.Equal(new byte[] {
        (byte)'O', (byte)'R', (byte)'G', (byte)'B',
        3, 0, 0, 0,
        0x4C, 0x04, 0, 0,   // 1100
        0, 0, 0, 0 }, packet);
      OpenRgbProtocol.Header h = OpenRgbProtocol.ReadHeader(packet);
      Assert.Equal(3u, h.DeviceIndex);
      Assert.Equal(OpenRgbPacketId.SetCustomMode, h.PacketId);
      Assert.Equal(0u, h.PayloadSize);
    }

    [Fact]
    public void RejectsForeignOrOversizedHeaders() {
      byte[] http = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n");
      Assert.Throws<OpenRgbProtocolException>(() => OpenRgbProtocol.ReadHeader(http));
      byte[] huge = OpenRgbProtocol.BuildSetCustomMode(0);
      BitConverter.GetBytes(uint.MaxValue).CopyTo(huge, 12);
      Assert.Throws<OpenRgbProtocolException>(() => OpenRgbProtocol.ReadHeader(huge));
    }

    [Fact]
    public void UpdateLedsCarriesSizeCountAndColours() {
      byte[] packet = OpenRgbProtocol.BuildUpdateLeds(2,
        new[] { new RgbColor(0x11, 0x22, 0x33), new RgbColor(0xAA, 0xBB, 0xCC) });
      OpenRgbProtocol.Header h = OpenRgbProtocol.ReadHeader(packet);
      Assert.Equal(OpenRgbPacketId.UpdateLeds, h.PacketId);
      Assert.Equal(2u, h.DeviceIndex);
      Assert.Equal(14u, h.PayloadSize);
      Assert.Equal(new byte[] {
        14, 0, 0, 0,           // data_size includes itself
        2, 0,                  // num_colors
        0x11, 0x22, 0x33, 0,   // R, G, B, pad
        0xAA, 0xBB, 0xCC, 0 }, packet[16..]);
    }

    [Fact]
    public void UpdateZoneLedsAndSingleLedLayouts() {
      byte[] zone = OpenRgbProtocol.BuildUpdateZoneLeds(1, 4, new[] { new RgbColor(1, 2, 3) });
      Assert.Equal(new byte[] { 14, 0, 0, 0, 4, 0, 0, 0, 1, 0, 1, 2, 3, 0 }, zone[16..]);
      Assert.Equal(OpenRgbPacketId.UpdateZoneLeds, OpenRgbProtocol.ReadHeader(zone).PacketId);

      byte[] single = OpenRgbProtocol.BuildUpdateSingleLed(1, 9, new RgbColor(7, 8, 9));
      Assert.Equal(new byte[] { 9, 0, 0, 0, 7, 8, 9, 0 }, single[16..]);
      Assert.Equal(8u, OpenRgbProtocol.ReadHeader(single).PayloadSize);
    }

    [Fact]
    public void ClientRequestsMatchTheDocumentedPayloads() {
      Assert.Equal(new byte[] { 4, 0, 0, 0 }, OpenRgbProtocol.BuildRequestProtocolVersion(4)[16..]);
      Assert.Empty(OpenRgbProtocol.BuildRequestControllerData(5, 0)[16..]);
      byte[] data = OpenRgbProtocol.BuildRequestControllerData(5, 3);
      Assert.Equal(5u, OpenRgbProtocol.ReadHeader(data).DeviceIndex);
      Assert.Equal(new byte[] { 3, 0, 0, 0 }, data[16..]);
      byte[] name = OpenRgbProtocol.BuildSetClientName("OHM");
      Assert.Equal(new byte[] { (byte)'O', (byte)'H', (byte)'M', 0 }, name[16..]);
      Assert.Empty(OpenRgbProtocol.BuildRequestControllerCount()[16..]);
    }

    [Fact]
    public void UpdateModeEchoesTheModeAtTheNegotiatedVersion() {
      OpenRgbMode mode = FakeOpenRgbServer.Mode("Rainbow", 42, OpenRgbModeFlags.HasSpeed, 0);
      mode.Colors = new[] { new RgbColor(9, 8, 7) };
      foreach (uint version in new uint[] { 0, 3 }) {
        byte[] packet = OpenRgbProtocol.BuildUpdateMode(1, 2, mode, version);
        byte[] payload = packet[16..];
        Assert.Equal((uint)payload.Length, BitConverter.ToUInt32(payload, 0));
        OpenRgbMode parsed = OpenRgbProtocol.ParseUpdateMode(payload, version, out int index);
        Assert.Equal(2, index);
        Assert.Equal(42, parsed.Value);
        Assert.Equal("Rainbow", parsed.Name);
        Assert.Equal(version >= 3 ? 255u : 0u, parsed.Brightness);
        Assert.Equal(new RgbColor(9, 8, 7), Assert.Single(parsed.Colors));
      }
    }

    [Fact]
    public void TruncatedOrInconsistentDataThrows() {
      byte[] good = StripV0();
      byte[] truncated = good[..(good.Length - 6)];
      BitConverter.GetBytes((uint)truncated.Length).CopyTo(truncated, 0);
      Assert.Throws<OpenRgbProtocolException>(() => OpenRgbProtocol.ParseController(truncated, 0));

      byte[] lying = (byte[])good.Clone();
      BitConverter.GetBytes((uint)good.Length + 100).CopyTo(lying, 0);
      Assert.Throws<OpenRgbProtocolException>(() => OpenRgbProtocol.ParseController(lying, 0));

      byte[] badMatrix = new Bytes()
        .I32(5).Str("K").Str("D").Str("V").Str("S").Str("L")
        .U16(0).I32(0)
        .U16(1).Str("Keys").I32(2).U32(1).U32(1).U32(1).U16(8 + 4).U32(2).U32(2).U32(0)
        .U16(0).U16(0)
        .WithSize();
      Assert.Throws<OpenRgbProtocolException>(() => OpenRgbProtocol.ParseController(badMatrix, 0));
    }
  }
}
