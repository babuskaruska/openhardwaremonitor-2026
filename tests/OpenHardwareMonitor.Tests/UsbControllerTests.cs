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
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Controller;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Decoding of the USB cooler and power supply protocols, and the
  /// detection rules that keep every other USB device untouched.
  /// </summary>
  public class UsbControllerTests {

    [Theory]
    // LINEAR11: exponent in the top 5 bits, mantissa in the low 11.
    [InlineData(0x0000, 0f)]
    [InlineData(0xF8D8, 108f)]        // exponent -1, mantissa 216: 108 (V or A)
    [InlineData(0xD3C6, 15.09375f)]   // exponent -6, mantissa 966
    [InlineData(0x0809, 18f)]         // exponent 1, mantissa 9
    [InlineData(0x07FF, -1f)]         // exponent 0, mantissa -1
    public void Linear11(int raw, float expected) {
      Assert.Equal(expected, HidDecode.Linear11((ushort)raw), 4);
    }

    [Fact]
    public void AquaValuesAreBigEndianAndMissingSensorsReadNull() {
      byte[] data = { 0x00, 0x0A, 0x28, 0x7F, 0xFF };
      Assert.Equal((ushort)0x0A28, HidDecode.AquaValue(data, 1));
      Assert.Null(HidDecode.AquaValue(data, 3));
      Assert.Null(HidDecode.AquaValue(data, 4));
    }

    [Fact]
    public void CorsairRepliesDecodeLinear11AndUptimes() {
      byte[] reply = new byte[16];
      reply[3] = 0xD8; reply[4] = 0xF8; // 108 in LINEAR11, little endian
      Assert.Equal(108f, CorsairPsu.Decode(CorsairPsu.Command.InputVolts, reply, 3));
      reply[3] = 0x10; reply[4] = 0x0E; reply[5] = 0; reply[6] = 0; // 3600 s
      Assert.Equal(3600f, CorsairPsu.Decode(CorsairPsu.Command.Uptime, reply, 3));
      Assert.Null(CorsairPsu.Decode(CorsairPsu.Command.VendorString, reply, 3));
    }

    [Fact]
    public void MsiWordsFollowTheReplyHeader() {
      byte[] reply = new byte[64];
      // Word 18 (temperature) at 2 + 18 * 2 + 1 = 39: 45 °C is 0x002D.
      reply[39] = 0x2D;
      Assert.Equal(45f, MsiPsu.DecodeWord(reply, MsiPsu.Temperature));
    }

    [Fact]
    public void KrakenStatusReport() {
      byte[] report = new byte[64];
      report[0] = 0x75; report[1] = 0x01;
      report[15] = 31; report[16] = 4;      // 31.4 °C
      report[17] = 0x10; report[18] = 0x0A; // pump 2576 RPM
      report[19] = 70;                      // pump 70 %
      report[23] = 0xB0; report[24] = 0x04; // fans 1200 RPM
      report[25] = 45;
      var status = KrakenV3.Decode(report, true);
      Assert.Equal(31.4f, status.Liquid, 3);
      Assert.Equal(2576, status.PumpRpm);
      Assert.Equal(70, status.PumpDuty);
      Assert.Equal(1200, status.FanRpm);
      Assert.Equal(45, status.FanDuty);
      Assert.Equal(0, KrakenV3.Decode(report, false).FanRpm);
    }

    [Fact]
    public void KrakenDutyCommandsClampAndFillEveryStep() {
      byte[] target = new byte[64];
      target[0] = 0x72; target[1] = 0x01;
      KrakenV3.FillDuty(target, 150);
      Assert.Equal(0x72, target[0]);
      Assert.All(target.Skip(4), b => Assert.Equal(100, b));
      KrakenV3.FillDuty(target, -5);
      Assert.All(target.Skip(4), b => Assert.Equal(0, b));
    }

    [Fact]
    public void AquaComputerTablesDecode() {
      AquaComputer.Model octo = AquaComputer.Models[0xF011];
      byte[] report = new byte[1025];
      // Temperature #1 at 61: 27.35 °C; fan #2 speed at 127 + 13 + 6 = 146.
      report[61] = 0x0A; report[62] = 0xAF;
      report[146] = 0x03; report[147] = 0xE8;
      // Temperature #2 not connected.
      report[63] = 0x7F; report[64] = 0xFF;
      AquaComputer.Channel t1 = octo.Channels.First(c => c.Name == "Temperature #1");
      AquaComputer.Channel t2 = octo.Channels.First(c => c.Name == "Temperature #2");
      AquaComputer.Channel fan2 = octo.Channels.First(c => c.Name == "Fan #2" &&
        c.Type == SensorType.Fan);
      Assert.Equal(27.35f, AquaComputer.DecodeChannel(report, t1)!.Value, 3);
      Assert.Null(AquaComputer.DecodeChannel(report, t2));
      Assert.Equal(1000f, AquaComputer.DecodeChannel(report, fan2));
    }

    [Fact]
    public void EveryAquaChannelFitsItsReportAndHasAUniqueIdentifier() {
      foreach (AquaComputer.Model model in AquaComputer.Models.Values) {
        HashSet<string> ids = new HashSet<string>();
        foreach (AquaComputer.Channel c in model.Channels) {
          Assert.True(c.Offset + 1 < model.ReportLength, model.Name + " " + c.Name);
          Assert.True(ids.Add(c.Type + "/" + c.Index), model.Name + " " + c.Type + " " + c.Index);
        }
      }
    }

    [Theory]
    [InlineData(0x1B1C, 0x1C06, "corsairpsu")] // HX850i
    [InlineData(0x0DB0, 0x56D4, "msipsu")]
    [InlineData(0x1E71, 0x3008, "krakenv3")]   // Kraken Z3
    [InlineData(0x1E71, 0x170E, "krakenv2")]
    [InlineData(0x0C70, 0xF00E, "aquacomputer")] // D5 NEXT
    public void KnownDevicesAreRecognised(int vendor, int product, string kind) {
      Assert.Equal(kind, ControllerGroup.Classify(vendor, product));
    }

    [Theory]
    [InlineData(0x1532, 0x02A2)] // a Razer keyboard
    [InlineData(0x1B1C, 0x1B2D)] // a Corsair keyboard
    [InlineData(0x046D, 0xC52B)] // a Logitech receiver
    [InlineData(0x1E71, 0x1711)] // NZXT GRID+ V3: not supported (its init writes fan speeds)
    public void OtherDevicesAreNeverOpened(int vendor, int product) {
      Assert.Null(ControllerGroup.Classify(vendor, product));
    }

    [Fact]
    public void CollectionsOfOneDeviceShareAPath() {
      Assert.Equal(
        ControllerGroup.PhysicalPath(@"\\?\hid#vid_0c70&pid_f011&col01#7&1&0&0000#{4d1e55b2}"),
        ControllerGroup.PhysicalPath(@"\\?\HID#VID_0C70&PID_F011&Col02#7&1&0&0001#{4d1e55b2}")
          .Replace("0001", "0000"));
    }

    /// <summary>
    /// On this PC no supported device is attached, so the group must find
    /// nothing and open nothing.
    /// </summary>
    [Fact]
    public void GroupOpensWithoutError() {
      ControllerGroup group = new ControllerGroup(new TestSettings());
      try {
        foreach (IHardware hardware in group.Hardware)
          Assert.True(hardware.HardwareType == HardwareType.Cooler ||
            hardware.HardwareType == HardwareType.Psu);
        Assert.False(string.IsNullOrEmpty(group.GetReport()));
      } finally {
        group.Close();
      }
    }

    private sealed class TestSettings : ISettings {
      private readonly Dictionary<string, string> values = new Dictionary<string, string>();
      public bool Contains(string name) { return values.ContainsKey(name); }
      public void SetValue(string name, string value) { values[name] = value; }
      public string GetValue(string name, string value) {
        return values.TryGetValue(name, out string? found) ? found : value;
      }
      public void Remove(string name) { values.Remove(name); }
    }
  }
}
