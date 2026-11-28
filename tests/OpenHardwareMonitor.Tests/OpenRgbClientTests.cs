/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.Hardware.Lighting;
using OpenHardwareMonitor.Hardware.Lighting.OpenRgb;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>The client against <see cref="FakeOpenRgbServer"/>, an in-process fake.</summary>
  public class OpenRgbClientTests {

    private static OpenRgbClient NewClient() {
      return new OpenRgbClient("OHM tests") {
        ConnectTimeout = TimeSpan.FromSeconds(2),
        RequestTimeout = TimeSpan.FromSeconds(3),
        ProtocolVersionTimeout = TimeSpan.FromMilliseconds(300)
      };
    }

    [Theory]
    [InlineData(4u, 4u, 4u)]
    [InlineData(3u, 4u, 3u)]
    [InlineData(5u, 4u, 4u)]
    [InlineData(5u, 5u, 5u)]
    [InlineData(6u, 5u, 5u)]
    public async Task NegotiatesTheLowerVersion(uint server, uint client, uint expected) {
      using FakeOpenRgbServer fake = new FakeOpenRgbServer(server, FakeOpenRgbServer.Keyboard());
      using OpenRgbClient rgb = NewClient();
      rgb.MaxProtocolVersion = client;
      await rgb.ConnectAsync("127.0.0.1", fake.Port);
      Assert.Equal(expected, rgb.ProtocolVersion);
      Assert.Equal(server, rgb.ServerProtocolVersion);

      OpenRgbController keyboard = Assert.Single(await rgb.RequestControllersAsync());
      Assert.Equal(expected, fake.LastRequestedVersion);
      Assert.Equal("Test Keyboard", keyboard.Name);
      Assert.Equal(12, keyboard.Leds.Count);
      Assert.True(FakeOpenRgbServer.WaitUntil(() => fake.ClientName == "OHM tests"));
    }

    [Fact]
    public async Task FallsBackToProtocol0WhenTheServerDoesNotAnswer() {
      using FakeOpenRgbServer fake = new FakeOpenRgbServer(null,
        FakeOpenRgbServer.Ram("Stick", "I2C: 0x58"), FakeOpenRgbServer.Ram("Stick", "I2C: 0x59"));
      using OpenRgbClient rgb = NewClient();
      await rgb.ConnectAsync("127.0.0.1", fake.Port);
      Assert.Equal(0u, rgb.ProtocolVersion);
      IReadOnlyList<OpenRgbController> controllers = await rgb.RequestControllersAsync();
      Assert.Equal(2, controllers.Count);
      Assert.Equal("I2C: 0x59", controllers[1].Location);
      Assert.Equal(1, controllers[1].Index);
      // Protocol 0 requests carry no version payload.
      Assert.All(fake.PacketsWithId(OpenRgbPacketId.RequestControllerData), p => Assert.Empty(p.Payload));
    }

    [Fact]
    public async Task SendsColourAndModeCommands() {
      using FakeOpenRgbServer fake = new FakeOpenRgbServer(4, FakeOpenRgbServer.Ram("Stick", "A"));
      using OpenRgbClient rgb = NewClient();
      await rgb.ConnectAsync("127.0.0.1", fake.Port);
      RgbColor[] colors = Enumerable.Range(0, 10).Select(i => new RgbColor((byte)i, 0, 255)).ToArray();
      rgb.SetCustomMode(0);
      rgb.UpdateLeds(0, colors);
      rgb.UpdateZoneLeds(0, 0, colors);
      rgb.UpdateSingleLed(0, 3, RgbColor.White);
      rgb.UpdateMode(0, 1, FakeOpenRgbServer.Ram("Stick", "A").Modes[1]);

      Assert.True(FakeOpenRgbServer.WaitUntil(() => fake.PacketsWithId(OpenRgbPacketId.UpdateMode).Count == 1));
      Assert.Single(fake.PacketsWithId(OpenRgbPacketId.SetCustomMode));
      Assert.Equal(colors, OpenRgbProtocol.ParseUpdateLeds(
        fake.PacketsWithId(OpenRgbPacketId.UpdateLeds)[0].Payload));
      Assert.Single(fake.PacketsWithId(OpenRgbPacketId.UpdateZoneLeds));
      Assert.Single(fake.PacketsWithId(OpenRgbPacketId.UpdateSingleLed));
      OpenRgbMode mode = OpenRgbProtocol.ParseUpdateMode(
        fake.PacketsWithId(OpenRgbPacketId.UpdateMode)[0].Payload, 4, out int index);
      Assert.Equal(1, index);
      Assert.Equal("Rainbow Wave", mode.Name);
      Assert.Equal(3, mode.Value);

      // The order on the wire is the order of the calls.
      List<uint> ids = fake.Packets.Select(p => p.PacketId).Where(id => id >= 1000).ToList();
      Assert.Equal(new uint[] { 1100, 1050, 1051, 1052, 1101 }, ids);
    }

    [Fact]
    public async Task RaisesDeviceListUpdatedAndDisconnected() {
      using FakeOpenRgbServer fake = new FakeOpenRgbServer(4, FakeOpenRgbServer.Keyboard());
      using OpenRgbClient rgb = NewClient();
      using ManualResetEventSlim updated = new ManualResetEventSlim();
      using ManualResetEventSlim lost = new ManualResetEventSlim();
      rgb.DeviceListUpdated += delegate { updated.Set(); };
      rgb.Disconnected += delegate { lost.Set(); };
      await rgb.ConnectAsync("127.0.0.1", fake.Port);

      fake.NotifyDeviceListUpdated();
      Assert.True(updated.Wait(3000));
      // A notification between requests does not confuse the next reply.
      Assert.Equal(1, await rgb.RequestControllerCountAsync());

      fake.DropClients();
      Assert.True(lost.Wait(3000));
      Assert.False(rgb.IsConnected);
      Assert.ThrowsAny<System.IO.IOException>(() => rgb.UpdateLeds(0, new RgbColor[12]));
      await Assert.ThrowsAnyAsync<System.IO.IOException>(() => rgb.RequestControllerCountAsync());
    }

    [Fact]
    public async Task ConnectingToAClosedPortFailsQuickly() {
      // Reserve a free port, then close it so nothing listens there.
      TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
      probe.Start();
      int port = ((IPEndPoint)probe.LocalEndpoint).Port;
      probe.Stop();
      using OpenRgbClient rgb = NewClient();
      rgb.ConnectTimeout = TimeSpan.FromMilliseconds(500);
      // Windows retries a refused loopback connection for about two seconds,
      // so the timeout usually wins; elsewhere the refusal arrives first.
      Exception error = await Assert.ThrowsAnyAsync<Exception>(() => rgb.ConnectAsync("127.0.0.1", port));
      Assert.True(error is SocketException || error is TimeoutException, error.GetType().Name);
      Assert.False(rgb.IsConnected);
    }

    [Fact]
    public async Task ConnectHonoursCancellation() {
      using FakeOpenRgbServer fake = new FakeOpenRgbServer(4);
      using OpenRgbClient rgb = NewClient();
      using CancellationTokenSource cancel = new CancellationTokenSource();
      cancel.Cancel();
      await Assert.ThrowsAnyAsync<OperationCanceledException>(
        () => rgb.ConnectAsync("127.0.0.1", fake.Port, cancel.Token));
    }

    [Fact]
    public async Task AServerSpeakingAnotherProtocolIsRejected() {
      TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
      listener.Start();
      int port = ((IPEndPoint)listener.LocalEndpoint).Port;
      Task server = Task.Run(async () => {
        using TcpClient client = await listener.AcceptTcpClientAsync();
        byte[] junk = System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 400 Bad Request\r\n\r\n");
        await client.GetStream().WriteAsync(junk);
        await Task.Delay(500);
      });
      try {
        using OpenRgbClient rgb = NewClient();
        using ManualResetEventSlim lost = new ManualResetEventSlim();
        rgb.Disconnected += delegate { lost.Set(); };
        // The version request times out or fails; either way the client
        // reports protocol 0 or an error, and then notices the bad stream.
        try {
          await rgb.ConnectAsync("127.0.0.1", port);
        } catch (System.IO.IOException) {
          return;
        }
        Assert.True(lost.Wait(3000));
      } finally {
        listener.Stop();
        await server;
      }
    }
  }
}
