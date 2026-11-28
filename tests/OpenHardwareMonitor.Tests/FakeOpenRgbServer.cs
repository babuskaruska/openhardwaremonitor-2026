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
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.Hardware.Lighting;
using OpenHardwareMonitor.Hardware.Lighting.OpenRgb;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// An in-process stand-in for OpenRGB's SDK server on a free loopback
  /// port. It answers the requests the client makes, records every packet it
  /// receives and can push notifications or drop the connection. Tests never
  /// talk to a real OpenRGB.
  /// </summary>
  internal sealed class FakeOpenRgbServer : IDisposable {

    internal sealed record Received(uint DeviceIndex, uint PacketId, byte[] Payload);

    private readonly TcpListener listener;
    private readonly CancellationTokenSource stop = new CancellationTokenSource();
    private readonly List<TcpClient> clients = new List<TcpClient>();
    private readonly object sync = new object();
    private readonly Task acceptTask;

    /// <param name="protocolVersion">The server's version; null behaves like a
    /// protocol 0 server, which never answers the version request.</param>
    public FakeOpenRgbServer(uint? protocolVersion, params OpenRgbController[] controllers) {
      ProtocolVersion = protocolVersion;
      Controllers = new List<OpenRgbController>(controllers);
      listener = new TcpListener(IPAddress.Loopback, 0);
      listener.Start();
      acceptTask = Task.Run(AcceptLoopAsync);
    }

    public uint? ProtocolVersion { get; }

    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public List<OpenRgbController> Controllers { get; }

    public ConcurrentQueue<Received> Packets { get; } = new ConcurrentQueue<Received>();

    /// <summary>The protocol the connected client asked for in REQUEST_CONTROLLER_DATA.</summary>
    public uint LastRequestedVersion { get; private set; }

    public string? ClientName { get; private set; }

    public int Connections { get; private set; }

    private uint Negotiated(uint clientVersion) {
      return Math.Min(ProtocolVersion ?? 0, clientVersion);
    }

    private async Task AcceptLoopAsync() {
      while (!stop.IsCancellationRequested) {
        TcpClient client;
        try {
          client = await listener.AcceptTcpClientAsync(stop.Token);
        } catch (Exception) {
          return;
        }
        lock (sync) {
          clients.Add(client);
          Connections++;
        }
        _ = Task.Run(() => ServeAsync(client));
      }
    }

    private async Task ServeAsync(TcpClient client) {
      uint clientVersion = 0;
      try {
        NetworkStream stream = client.GetStream();
        byte[] header = new byte[OpenRgbProtocol.HeaderSize];
        while (!stop.IsCancellationRequested) {
          await stream.ReadExactlyAsync(header, stop.Token);
          OpenRgbProtocol.Header h = OpenRgbProtocol.ReadHeader(header);
          byte[] payload = new byte[h.PayloadSize];
          if (payload.Length > 0)
            await stream.ReadExactlyAsync(payload, stop.Token);
          Packets.Enqueue(new Received(h.DeviceIndex, h.PacketId, payload));

          switch (h.PacketId) {
            case OpenRgbPacketId.RequestProtocolVersion:
              clientVersion = OpenRgbProtocol.ReadUInt32Reply(payload);
              if (ProtocolVersion is uint version)
                Reply(stream, 0, h.PacketId, BitConverter.GetBytes(version));
              break;
            case OpenRgbPacketId.SetClientName:
              ClientName = System.Text.Encoding.UTF8.GetString(payload).TrimEnd('\0');
              break;
            case OpenRgbPacketId.RequestControllerCount:
              Reply(stream, 0, h.PacketId, BitConverter.GetBytes((uint)Controllers.Count));
              break;
            case OpenRgbPacketId.RequestControllerData:
              uint requested = payload.Length >= 4 ? OpenRgbProtocol.ReadUInt32Reply(payload) : 0;
              LastRequestedVersion = requested;
              OpenRgbController controller = Controllers[(int)h.DeviceIndex];
              Reply(stream, h.DeviceIndex, h.PacketId,
                OpenRgbProtocol.SerializeController(controller, Negotiated(Math.Max(requested, 0))));
              break;
          }
        }
      } catch (Exception) {
        // The client went away or the server is stopping.
      } finally {
        client.Dispose();
      }
    }

    private readonly object writeLock = new object();

    private void Reply(NetworkStream stream, uint device, uint packetId, byte[] payload) {
      lock (writeLock)
        stream.Write(OpenRgbProtocol.BuildPacket(device, packetId, payload));
    }

    /// <summary>Tells every client the device list changed.</summary>
    public void NotifyDeviceListUpdated() {
      lock (sync) {
        foreach (TcpClient client in clients) {
          try {
            Reply(client.GetStream(), 0, OpenRgbPacketId.DeviceListUpdated, Array.Empty<byte>());
          } catch (Exception) {
            // Already closed.
          }
        }
      }
    }

    /// <summary>Closes every client connection, like OpenRGB exiting.</summary>
    public void DropClients() {
      lock (sync) {
        foreach (TcpClient client in clients)
          client.Dispose();
        clients.Clear();
      }
    }

    public List<Received> PacketsWithId(uint packetId) {
      List<Received> list = new List<Received>();
      foreach (Received packet in Packets)
        if (packet.PacketId == packetId)
          list.Add(packet);
      return list;
    }

    /// <summary>Polls until <paramref name="condition"/> holds or the timeout passes.</summary>
    public static bool WaitUntil(Func<bool> condition, int timeoutMilliseconds = 5000) {
      DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
      while (DateTime.UtcNow < end) {
        if (condition())
          return true;
        Thread.Sleep(10);
      }
      return condition();
    }

    public void Dispose() {
      stop.Cancel();
      listener.Stop();
      DropClients();
      try {
        acceptTask.Wait(1000);
      } catch (Exception) {
      }
      stop.Dispose();
    }

    // ---- sample devices -------------------------------------------------------------

    public static OpenRgbController Ram(string name, string location) {
      OpenRgbController c = new OpenRgbController {
        Type = 1, Name = name, Vendor = "Corsair", Description = "DDR4", Version = "1.0",
        Serial = "", Location = location, ActiveMode = 1
      };
      c.Modes.Add(Mode("Direct", 0, OpenRgbModeFlags.HasPerLedColor, 1));
      c.Modes.Add(Mode("Rainbow Wave", 3, OpenRgbModeFlags.HasSpeed, 0));
      OpenRgbZone zone = new OpenRgbZone { Name = "DRAM", Type = 1, LedsMin = 10, LedsMax = 10, LedCount = 10 };
      c.Zones.Add(zone);
      for (int i = 0; i < 10; i++)
        c.Leds.Add(new OpenRgbLed { Name = "DRAM LED " + (i + 1), Value = (uint)i });
      c.Colors = new RgbColor[10];
      return c;
    }

    public static OpenRgbController Keyboard() {
      OpenRgbController c = new OpenRgbController {
        Type = 5, Name = "Test Keyboard", Vendor = "Acme", Description = "Keyboard",
        Version = "2", Serial = "KB-1", Location = "HID: \\\\?\\hid#1", ActiveMode = 0
      };
      c.Modes.Add(Mode("Direct", 0, OpenRgbModeFlags.HasPerLedColor, 1));
      // A 3x4 grid with one empty cell.
      uint empty = 0xFFFFFFFF;
      OpenRgbZone zone = new OpenRgbZone {
        Name = "Keys", Type = 2, LedsMin = 11, LedsMax = 11, LedCount = 11,
        MatrixHeight = 3, MatrixWidth = 4,
        MatrixMap = new uint[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, empty }
      };
      zone.Segments.Add(new OpenRgbSegment { Name = "All", Type = 1, StartIndex = 0, LedCount = 11 });
      c.Zones.Add(zone);
      c.Zones.Add(new OpenRgbZone { Name = "Logo", Type = 0, LedsMin = 1, LedsMax = 1, LedCount = 1 });
      for (int i = 0; i < 12; i++)
        c.Leds.Add(new OpenRgbLed { Name = "Key " + i, Value = (uint)i });
      c.Colors = new RgbColor[12];
      return c;
    }

    public static OpenRgbMode Mode(string name, int value, OpenRgbModeFlags flags, uint colorMode) {
      return new OpenRgbMode {
        Name = name, Value = value, Flags = flags, SpeedMin = 0, SpeedMax = 100,
        BrightnessMin = 0, BrightnessMax = 255, ColorsMin = 0, ColorsMax = 0, Speed = 50,
        Brightness = 255, Direction = 0, ColorMode = colorMode
      };
    }
  }
}
