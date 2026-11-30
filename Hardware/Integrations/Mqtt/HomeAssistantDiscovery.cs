/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace OpenHardwareMonitor.Hardware.Integrations.Mqtt {

  /// <summary>How a sensor type appears in Home Assistant.</summary>
  public readonly struct HomeAssistantKind {
    public HomeAssistantKind(string? deviceClass, string? unit, double scale, int precision,
      string? icon = null) {
      DeviceClass = deviceClass;
      Unit = unit;
      Scale = scale;
      Precision = precision;
      Icon = icon;
    }
    /// <summary>A Home Assistant sensor device class, or null for none.</summary>
    public string? DeviceClass { get; }
    public string? Unit { get; }
    /// <summary>What the reading is multiplied by before it is published.</summary>
    public double Scale { get; }
    public int Precision { get; }
    public string? Icon { get; }
  }

  /// <summary>
  /// Topics and payloads for MQTT publishing with Home Assistant MQTT
  /// discovery. Each sensor gets a plain-number state topic
  /// (&lt;prefix&gt;/&lt;node&gt;/&lt;sensor&gt;), so other MQTT tools can
  /// read it too, and a retained discovery config under
  /// &lt;discovery&gt;/sensor/&lt;node&gt;/&lt;sensor&gt;/config. Every
  /// hardware item becomes a device; one availability topic, set to offline
  /// by the last will, covers them all.
  /// </summary>
  public static class HomeAssistantDiscovery {

    public const string Online = "online";
    public const string Offline = "offline";
    public const string ProjectUrl = "https://github.com/" +
      OpenHardwareMonitor.Hardware.Maintenance.UpdateChecker.Repository;

    public static string AvailabilityTopic(string prefix, string node) {
      return prefix + "/" + node + "/availability";
    }

    public static string StateTopic(string prefix, string node, string objectId) {
      return prefix + "/" + node + "/" + objectId;
    }

    public static string ConfigTopic(string discoveryPrefix, string node, string objectId) {
      return discoveryPrefix + "/sensor/" + node + "/" + objectId + "/config";
    }

    /// <summary>
    /// Units and device classes Home Assistant knows, so it converts and
    /// graphs them: temperatures stay Celsius (Home Assistant shows them in
    /// the user's unit), data is GiB and MiB because the sensors count in
    /// powers of two, battery energy is published in Wh.
    /// </summary>
    public static HomeAssistantKind KindOf(SensorType type) {
      switch (type) {
        case SensorType.Temperature: return new HomeAssistantKind("temperature", "°C", 1, 1);
        case SensorType.Voltage: return new HomeAssistantKind("voltage", "V", 1, 3);
        case SensorType.Current: return new HomeAssistantKind("current", "A", 1, 2);
        case SensorType.Power: return new HomeAssistantKind("power", "W", 1, 1);
        case SensorType.Clock: return new HomeAssistantKind("frequency", "MHz", 1, 0);
        case SensorType.Frequency: return new HomeAssistantKind("frequency", "Hz", 1, 0);
        case SensorType.Load: return new HomeAssistantKind(null, "%", 1, 1, "mdi:gauge");
        case SensorType.Control: return new HomeAssistantKind(null, "%", 1, 0, "mdi:fan-chevron-up");
        case SensorType.Level: return new HomeAssistantKind(null, "%", 1, 1, "mdi:percent");
        case SensorType.Humidity: return new HomeAssistantKind("humidity", "%", 1, 1);
        case SensorType.Fan: return new HomeAssistantKind(null, "RPM", 1, 0, "mdi:fan");
        case SensorType.Flow: return new HomeAssistantKind(null, "L/h", 1, 1, "mdi:water-pump");
        case SensorType.Data: return new HomeAssistantKind("data_size", "GiB", 1, 2);
        case SensorType.SmallData: return new HomeAssistantKind("data_size", "MiB", 1, 0);
        case SensorType.Throughput: return new HomeAssistantKind("data_rate", "MiB/s", 1, 2);
        case SensorType.Energy: return new HomeAssistantKind("energy_storage", "Wh", 0.001, 2);
        case SensorType.TimeSpan: return new HomeAssistantKind("duration", "s", 1, 0);
        case SensorType.Timing: return new HomeAssistantKind(null, "ns", 1, 1, "mdi:timer-outline");
        case SensorType.Noise: return new HomeAssistantKind("sound_pressure", "dBA", 1, 1);
        case SensorType.Conductivity: return new HomeAssistantKind("conductivity", "µS/cm", 1, 1);
        case SensorType.Limit: return new HomeAssistantKind(null, null, 1, 0, "mdi:speedometer-slow");
        default: return new HomeAssistantKind(null, null, 1, 2);
      }
    }

    /// <summary>
    /// The kind of one sensor: as <see cref="KindOf(SensorType)"/>, except
    /// that the energy counters of the "This PC" item (a power monitor) are
    /// published in kWh with the energy device class, which Home Assistant's
    /// Energy dashboard accepts.
    /// </summary>
    public static HomeAssistantKind KindOf(SensorSample sample) {
      if (IsEnergyMeter(sample))
        return new HomeAssistantKind("energy", "kWh", 1e-6, 3);
      return KindOf(sample.SensorType);
    }

    /// <summary>An energy counter of a power monitor: published with state_class total_increasing.</summary>
    public static bool IsEnergyMeter(SensorSample sample) {
      return sample.SensorType == SensorType.Energy && sample.HardwareType == HardwareType.PowerMonitor;
    }

    /// <summary>The state payload of one sensor, in the unit of <see cref="KindOf(SensorSample)"/>.</summary>
    public static string FormatState(SensorSample sample, float value) {
      return FormatState(KindOf(sample), value);
    }

    /// <summary>The state payload: a plain number in the unit of <see cref="KindOf(SensorType)"/>.</summary>
    public static string FormatState(SensorType type, float value) {
      return FormatState(KindOf(type), value);
    }

    private static string FormatState(HomeAssistantKind kind, float value) {
      double exact = double.Parse(value.ToString("R", CultureInfo.InvariantCulture),
        NumberStyles.Float, CultureInfo.InvariantCulture);
      double scaled = Math.Round(exact * kind.Scale, Math.Max(kind.Precision, 3),
        MidpointRounding.AwayFromZero);
      return scaled.ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>The retained discovery config for one sensor.</summary>
    /// <param name="expireAfterSeconds">After this long without a state, Home
    /// Assistant shows the sensor as unavailable; 0 to never expire.</param>
    public static byte[] Config(SensorSample sample, string node, string prefix,
      string softwareVersion, int expireAfterSeconds) {
      string objectId = SensorSamples.ObjectId(sample.SensorId);
      string deviceId = node + "_" + SensorSamples.ObjectId(sample.HardwareId);
      HomeAssistantKind kind = KindOf(sample);

      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        w.WriteStartObject();
        w.WriteString("name", sample.SensorName);
        w.WriteString("unique_id", node + "_" + objectId);
        w.WriteString("state_topic", StateTopic(prefix, node, objectId));
        w.WriteString("availability_topic", AvailabilityTopic(prefix, node));
        w.WriteString("payload_available", Online);
        w.WriteString("payload_not_available", Offline);
        if (kind.DeviceClass != null)
          w.WriteString("device_class", kind.DeviceClass);
        if (kind.Unit != null)
          w.WriteString("unit_of_measurement", kind.Unit);
        w.WriteString("state_class", IsEnergyMeter(sample) ? "total_increasing" : "measurement");
        w.WriteNumber("suggested_display_precision", kind.Precision);
        if (kind.Icon != null)
          w.WriteString("icon", kind.Icon);
        if (expireAfterSeconds > 0)
          w.WriteNumber("expire_after", expireAfterSeconds);

        w.WriteStartObject("device");
        w.WriteStartArray("identifiers");
        w.WriteStringValue(deviceId);
        w.WriteEndArray();
        w.WriteString("name", sample.HardwareName);
        w.WriteString("model", ModelOf(sample.HardwareType));
        w.WriteEndObject();

        w.WriteStartObject("origin");
        // Kept from before the rename to OHM Bench: Home Assistant derives new
        // entity ids from the device name (see docs/naming.md).
        w.WriteString("name", "Open Hardware Monitor");
        w.WriteString("sw_version", softwareVersion);
        w.WriteString("support_url", ProjectUrl);
        w.WriteEndObject();

        w.WriteEndObject();
        w.Flush();
        return stream.ToArray();
      }
    }

    private static string ModelOf(HardwareType type) {
      switch (type) {
        case HardwareType.CPU: return "Processor";
        case HardwareType.GpuNvidia:
        case HardwareType.GpuAti:
        case HardwareType.GpuIntel: return "Graphics card";
        case HardwareType.RAM: return "Memory";
        case HardwareType.HDD: return "Storage";
        case HardwareType.Mainboard: return "Motherboard";
        case HardwareType.SuperIO: return "Sensor chip";
        case HardwareType.Network: return "Network adapter";
        case HardwareType.Battery: return "Battery";
        case HardwareType.Psu: return "Power supply";
        case HardwareType.Cooler: return "Cooler";
        case HardwareType.EmbeddedController: return "Embedded controller";
        case HardwareType.PowerMonitor: return "Power monitor";
        default: return "Fan controller";
      }
    }
  }
}
