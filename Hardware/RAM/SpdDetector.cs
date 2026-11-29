/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.RAM {

  /// <summary>A memory module found on the SMBus.</summary>
  internal sealed class SpdDevice {

    public SpdDevice(int slot, SpdMemoryType memoryType) {
      Slot = slot;
      MemoryType = memoryType;
    }

    /// <summary>0 to 7: the SPD address is 0x50 + slot.</summary>
    public int Slot { get; }

    public byte Address {
      get { return (byte)(SpdDetector.SpdBase + Slot); }
    }

    public SpdMemoryType MemoryType { get; }

    public bool IsDdr5 {
      get { return SpdDecoding.IsDdr5Family(MemoryType); }
    }

    /// <summary>
    /// The address of the module's thermal sensor (DDR4: 0x18 + slot; DDR5:
    /// the SPD hub itself), or null when it has none or it is disabled.
    /// </summary>
    public byte? ThermalSensorAddress { get; set; }

    /// <summary>Why there is no thermal sensor, for the report and spec sheet.</summary>
    public string ThermalSensorState { get; set; } = "not fitted";

    /// <summary>
    /// True when the first SPD page can be read without changing the page,
    /// which this code never does.
    /// </summary>
    public bool FirstPageReadable { get; set; }
  }

  /// <summary>
  /// Finds memory modules on an SMBus with read transactions only.
  ///
  /// DDR4 modules carry an EE1004 SPD EEPROM at 0x50-0x57 with two 256-byte
  /// pages, switched by writes to 0x36/0x37, and usually a TSE2004av thermal
  /// sensor at 0x18-0x1F. Whether page 0 is selected can be read: a receive
  /// byte at 0x36 is acknowledged only then. DDR5 modules carry an SPD5118
  /// hub at 0x50-0x57 with the thermal sensor built in; its registers are
  /// readable in any state, its EEPROM page is in MR11.
  ///
  /// LibreHardwareMonitor (through RAMSPDToolkit) switches pages to read the
  /// part number from page 1. That is a write to the SPD bus, so this code
  /// does not: the part number already comes from SMBIOS, and when another
  /// program left a different page selected, only the timings are skipped.
  /// </summary>
  internal static class SpdDetector {

    public const byte SpdBase = 0x50;
    public const byte Tse2004Base = 0x18;
    private const byte Ee1004PageAddress = 0x36;

    // SPD5118 registers.
    public const byte HubTypeHigh = 0x00;
    public const byte HubTypeLow = 0x01;
    public const byte HubCapability = 0x05;
    public const byte HubLegacyMode = 0x0B;
    public const byte HubTemperatureConfig = 0x1A;
    public const byte HubTemperature = 0x31;
    public const byte HubNvmBase = 0x80;

    // TSE2004av registers.
    public const byte TsTemperature = 0x05;
    public const byte TsManufacturer = 0x06;

    public static List<SpdDevice> Detect(ISmbus bus) {
      List<SpdDevice> devices = new List<SpdDevice>();
      bool? ddr4FirstPage = null;

      for (int slot = 0; slot < 8; slot++) {
        byte address = (byte)(SpdBase + slot);
        if (!bus.ReadByteData(address, HubTypeHigh, out byte first) ||
          !bus.ReadByteData(address, HubTypeLow, out byte second))
          continue;

        if (first == 0x51 && second == 0x18) {
          devices.Add(DetectDdr5(bus, slot));
          continue;
        }

        // Anything else at 0x50+ should be an EE1004. Before trusting byte 2
        // make sure it came from page 0.
        ddr4FirstPage ??= bus.ReceiveByte(Ee1004PageAddress, out _);
        if (ddr4FirstPage != true)
          continue;
        if (!bus.ReadByteData(address, 2, out byte typeByte))
          continue;
        SpdMemoryType type = SpdDecoding.DecodeMemoryType(typeByte);
        if (!SpdDecoding.IsDdr4Family(type))
          continue;
        devices.Add(DetectDdr4(bus, slot, type));
      }
      return devices;
    }

    private static SpdDevice DetectDdr4(ISmbus bus, int slot, SpdMemoryType type) {
      SpdDevice device = new SpdDevice(slot, type) { FirstPageReadable = true };
      byte sensor = (byte)(Tse2004Base + slot);
      bool declared = bus.ReadByteData(device.Address, 14, out byte thermal) &&
        (thermal & 0x80) != 0;
      if (!declared) {
        device.ThermalSensorState = "not fitted";
      } else if (bus.ReadWordData(sensor, TsTemperature, out _)) {
        device.ThermalSensorAddress = sensor;
        device.ThermalSensorState = "present";
      } else {
        device.ThermalSensorState = "declared but not responding";
      }
      return device;
    }

    private static SpdDevice DetectDdr5(ISmbus bus, int slot) {
      byte address = (byte)(SpdBase + slot);
      bool legacy = bus.ReadByteData(address, HubLegacyMode, out byte mode);
      // One-byte addressing (bit 3 clear) with page 0 selected: NVM bytes
      // 0-127 answer at commands 0x80-0xFF.
      bool firstPage = legacy && (mode & 0x0F) == 0;
      SpdMemoryType type = SpdMemoryType.Ddr5;
      if (firstPage && bus.ReadByteData(address, HubNvmBase + 2, out byte typeByte) &&
        SpdDecoding.IsDdr5Family(SpdDecoding.DecodeMemoryType(typeByte)))
        type = SpdDecoding.DecodeMemoryType(typeByte);

      SpdDevice device = new SpdDevice(slot, type) { FirstPageReadable = firstPage };
      bool capable = bus.ReadByteData(address, HubCapability, out byte capability) &&
        (capability & 0x02) != 0;
      bool disabled = bus.ReadByteData(address, HubTemperatureConfig, out byte config) &&
        (config & 0x01) != 0;
      if (!capable) {
        device.ThermalSensorState = "not fitted";
      } else if (disabled) {
        device.ThermalSensorState = "disabled by firmware";
      } else {
        device.ThermalSensorAddress = address;
        device.ThermalSensorState = "present";
      }
      return device;
    }

    /// <summary>
    /// The SPD bytes the decoder needs, from the first page: DDR4 bytes
    /// 0-45 and 117-125, DDR5 bytes 0-47. Null when the page cannot be read.
    /// </summary>
    public static byte[]? ReadFirstPage(ISmbus bus, SpdDevice device) {
      if (!device.FirstPageReadable)
        return null;
      if (device.IsDdr5) {
        byte[] spd = new byte[48];
        for (int i = 0; i < spd.Length; i++)
          if (!bus.ReadByteData(device.Address, (byte)(HubNvmBase + i), out spd[i]))
            return null;
        return spd;
      } else {
        byte[] spd = new byte[128];
        for (int i = 0; i < 128; i++) {
          if (i > 45 && i < 117)
            continue;
          if (!bus.ReadByteData(device.Address, (byte)i, out spd[i]))
            return null;
        }
        return spd;
      }
    }

    /// <summary>The module temperature, or null.</summary>
    public static float? ReadTemperature(ISmbus bus, SpdDevice device) {
      if (!device.ThermalSensorAddress.HasValue)
        return null;
      byte address = device.ThermalSensorAddress.Value;
      if (device.IsDdr5) {
        return bus.ReadWordData(address, HubTemperature, out ushort word)
          ? SpdDecoding.DecodeSpd5118Temperature(word) : (float?)null;
      }
      return bus.ReadWordData(address, TsTemperature, out ushort value)
        ? SpdDecoding.DecodeTse2004Temperature(value) : (float?)null;
    }

    /// <summary>
    /// The sensor's alarm limits: low, high, critical (and, on DDR5, critical
    /// low), in °C; entries are null where unreadable.
    /// </summary>
    public static (float? Low, float? High, float? Critical, float? CriticalLow)
      ReadLimits(ISmbus bus, SpdDevice device) {
      if (!device.ThermalSensorAddress.HasValue)
        return (null, null, null, null);
      byte address = device.ThermalSensorAddress.Value;
      if (device.IsDdr5) {
        float? Hub(byte register) => bus.ReadWordData(address, register, out ushort w)
          ? SpdDecoding.DecodeSpd5118Temperature(w) : (float?)null;
        return (Hub(0x1E), Hub(0x1C), Hub(0x20), Hub(0x22));
      }
      float? Ts(byte register) => bus.ReadWordData(address, register, out ushort w)
        ? SpdDecoding.DecodeTse2004Temperature(w) : (float?)null;
      return (Ts(0x03), Ts(0x02), Ts(0x04), null);
    }
  }
}
