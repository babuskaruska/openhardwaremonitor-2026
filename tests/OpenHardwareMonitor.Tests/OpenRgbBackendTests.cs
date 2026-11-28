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
using OpenHardwareMonitor.Hardware.Lighting;
using OpenHardwareMonitor.Hardware.Lighting.OpenRgb;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class OpenRgbBackendTests {

    private static OpenRgbBackend NewBackend(FakeOpenRgbServer fake) {
      OpenRgbBackend backend = new OpenRgbBackend(() => new OpenRgbClient("OHM tests") {
        ProtocolVersionTimeout = TimeSpan.FromMilliseconds(300)
      }) {
        MinRetry = TimeSpan.FromMilliseconds(100),
        MaxRetry = TimeSpan.FromMilliseconds(400)
      };
      backend.SetAddress("127.0.0.1", fake.Port);
      return backend;
    }

    [Fact]
    public void MapsControllersToTheNeutralModel() {
      LightingDevice keyboard = OpenRgbBackend.ToDevice(FakeOpenRgbServer.Keyboard());
      Assert.Equal(LightingDeviceKind.Keyboard, keyboard.Kind);
      Assert.Equal("openrgb:Test Keyboard|KB-1", keyboard.Id);
      Assert.Equal(12, keyboard.LedCount);
      Assert.Equal(LightingZoneShape.Matrix, keyboard.Zones[0].Shape);
      Assert.Equal(LightingZoneShape.Single, keyboard.Zones[1].Shape);
      Assert.Equal(11, keyboard.Zones[1].StartIndex);
      Assert.Equal(4, keyboard.GridColumns);
      Assert.Equal(4, keyboard.GridRows); // 3 matrix rows + the logo row
      Assert.Equal("Key 5", keyboard.Leds[5].Name);

      // Two identical sticks without serials are told apart by location.
      Dictionary<string, int> seen = new Dictionary<string, int>();
      LightingDevice a = OpenRgbBackend.ToDevice(FakeOpenRgbServer.Ram("Vengeance", "I2C: 0x58"), seen);
      LightingDevice b = OpenRgbBackend.ToDevice(FakeOpenRgbServer.Ram("Vengeance", "I2C: 0x59"), seen);
      Assert.NotEqual(a.Id, b.Id);
      LightingDevice c = OpenRgbBackend.ToDevice(FakeOpenRgbServer.Ram("Vengeance", "I2C: 0x59"), seen);
      Assert.Equal(b.Id + "#2", c.Id);
      Assert.Equal(LightingDeviceKind.Memory, a.Kind);
      Assert.Equal(LightingDeviceKind.Unknown, OpenRgbBackend.MapKind(999));
    }

    [Fact]
    public void ConnectsSendsAndRestoresTheOriginalMode() {
      using FakeOpenRgbServer fake = new FakeOpenRgbServer(4,
        FakeOpenRgbServer.Ram("Stick", "A"), FakeOpenRgbServer.Keyboard());
      using OpenRgbBackend backend = NewBackend(fake);
      Assert.Equal(LightingBackendState.Stopped, backend.State);
      backend.Start();
      Assert.True(FakeOpenRgbServer.WaitUntil(() => backend.Devices.Count == 2));
      Assert.Equal(LightingBackendState.Connected, backend.State);
      Assert.Equal(4, backend.ProtocolVersion);
      // Reading the devices sent nothing to them.
      Assert.DoesNotContain(fake.Packets, p => p.PacketId >= 1000);

      LightingDevice ram = backend.Devices[0];
      RgbColor[] red = Enumerable.Repeat(new RgbColor(255, 0, 0), 10).ToArray();
      backend.SendColors(ram, red);
      backend.SendColors(ram, red);
      // A short buffer is padded to the device's LED count.
      backend.SendColors(backend.Devices[1], new RgbColor[3]);
      Assert.True(FakeOpenRgbServer.WaitUntil(() => fake.PacketsWithId(OpenRgbPacketId.UpdateLeds).Count == 3));
      // Direct mode is selected once per device, before its first colours.
      List<FakeOpenRgbServer.Received> custom = fake.PacketsWithId(OpenRgbPacketId.SetCustomMode);
      Assert.Equal(new uint[] { 0, 1 }, custom.Select(p => p.DeviceIndex));
      Assert.Equal(12, OpenRgbProtocol.ParseUpdateLeds(
        fake.PacketsWithId(OpenRgbPacketId.UpdateLeds)[2].Payload).Length);

      backend.Release(LightingReleaseMode.Restore);
      Assert.True(FakeOpenRgbServer.WaitUntil(() => fake.PacketsWithId(OpenRgbPacketId.UpdateMode).Count == 1));
      FakeOpenRgbServer.Received restore = fake.PacketsWithId(OpenRgbPacketId.UpdateMode)[0];
      // Only the RAM had a hardware effect before (the keyboard was in Direct).
      Assert.Equal(0u, restore.DeviceIndex);
      OpenRgbMode mode = OpenRgbProtocol.ParseUpdateMode(restore.Payload, 4, out int index);
      Assert.Equal(1, index);
      Assert.Equal("Rainbow Wave", mode.Name);

      // After release, sending again selects direct mode again.
      backend.SendColors(ram, red);
      Assert.True(FakeOpenRgbServer.WaitUntil(() => fake.PacketsWithId(OpenRgbPacketId.SetCustomMode).Count == 3));
    }

    [Fact]
    public void TurnOffSendsBlackAndLeaveAsIsSendsNothing() {
      using FakeOpenRgbServer fake = new FakeOpenRgbServer(3, FakeOpenRgbServer.Ram("Stick", "A"));
      using OpenRgbBackend backend = NewBackend(fake);
      backend.Start();
      Assert.True(FakeOpenRgbServer.WaitUntil(() => backend.Devices.Count == 1));
      LightingDevice ram = backend.Devices[0];

      backend.SendColors(ram, Enumerable.Repeat(RgbColor.White, 10).ToArray());
      backend.Release(LightingReleaseMode.LeaveAsIs);
      backend.SendColors(ram, Enumerable.Repeat(RgbColor.White, 10).ToArray());
      backend.Release(LightingReleaseMode.TurnOff);
      Assert.True(FakeOpenRgbServer.WaitUntil(() => fake.PacketsWithId(OpenRgbPacketId.UpdateLeds).Count == 3));
      Assert.All(OpenRgbProtocol.ParseUpdateLeds(fake.PacketsWithId(OpenRgbPacketId.UpdateLeds)[2].Payload),
        c => Assert.Equal(RgbColor.Black, c));
      Assert.Empty(fake.PacketsWithId(OpenRgbPacketId.UpdateMode));
    }

    [Fact]
    public void RereadsOnNotificationAndReconnectsAfterALostConnection() {
      using FakeOpenRgbServer fake = new FakeOpenRgbServer(4, FakeOpenRgbServer.Ram("Stick", "A"));
      using OpenRgbBackend backend = NewBackend(fake);
      int changes = 0;
      backend.Changed += delegate { changes++; };
      backend.Start();
      Assert.True(FakeOpenRgbServer.WaitUntil(() => backend.Devices.Count == 1));
      LightingDevice before = backend.Devices[0];

      fake.Controllers.Add(FakeOpenRgbServer.Keyboard());
      fake.NotifyDeviceListUpdated();
      Assert.True(FakeOpenRgbServer.WaitUntil(() => backend.Devices.Count == 2));

      fake.DropClients();
      Assert.True(FakeOpenRgbServer.WaitUntil(() => fake.Connections >= 2 && backend.Devices.Count == 2 &&
        backend.State == LightingBackendState.Connected));
      Assert.True(changes >= 3);

      // A device object from the old connection is ignored: its index might
      // point at a different device now.
      int sent = fake.PacketsWithId(OpenRgbPacketId.UpdateLeds).Count;
      backend.SendColors(before, new RgbColor[10]);
      System.Threading.Thread.Sleep(100);
      Assert.Equal(sent, fake.PacketsWithId(OpenRgbPacketId.UpdateLeds).Count);
    }

    [Fact]
    public void ReportsUnavailableWhenOpenRgbIsNotRunning() {
      FakeOpenRgbServer fake = new FakeOpenRgbServer(4);
      int port = fake.Port;
      fake.Dispose();
      OpenRgbBackend backend = new OpenRgbBackend(() => new OpenRgbClient()) {
        MinRetry = TimeSpan.FromMilliseconds(100)
      };
      backend.SetAddress("127.0.0.1", port);
      backend.Start();
      Assert.True(FakeOpenRgbServer.WaitUntil(() => backend.State == LightingBackendState.Unavailable));
      Assert.Contains("OpenRGB is not running", backend.StatusMessage);
      Assert.Empty(backend.Devices);
      backend.Stop();
      Assert.Equal(LightingBackendState.Stopped, backend.State);
      backend.Dispose();
    }
  }
}
