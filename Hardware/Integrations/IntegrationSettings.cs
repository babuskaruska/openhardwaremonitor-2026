/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using OpenHardwareMonitor.Hardware.Integrations.Mqtt;

namespace OpenHardwareMonitor.Hardware.Integrations {

  /// <summary>
  /// The persisted settings of the MQTT and in-game overlay integrations.
  /// Everything is off by default. The MQTT password is stored only as a
  /// DPAPI blob (see <see cref="SecretProtector"/>).
  /// </summary>
  public sealed class IntegrationSettings {

    public const string MqttEnabledKey = "mqtt.enabled";
    public const string MqttHostKey = "mqtt.host";
    public const string MqttPortKey = "mqtt.port";
    public const string MqttTlsKey = "mqtt.tls";
    public const string MqttUsernameKey = "mqtt.username";
    public const string MqttPasswordKey = "mqtt.password";
    public const string MqttTopicPrefixKey = "mqtt.topicPrefix";
    public const string MqttDiscoveryPrefixKey = "mqtt.discoveryPrefix";
    public const string MqttNodeIdKey = "mqtt.nodeId";
    public const string MqttIntervalKey = "mqtt.interval";
    public const string MqttRetainKey = "mqtt.retain";
    public const string MqttSensorsKey = "mqtt.sensors";
    public const string RtssEnabledKey = "rtss.enabled";
    public const string RtssLayoutKey = "rtss.layout";
    public const string RtssSensorsKey = "rtss.sensors";

    public const string DefaultTopicPrefix = "openhardwaremonitor";
    public const string DefaultDiscoveryPrefix = "homeassistant";
    public static readonly int[] MqttIntervals = { 5, 10, 30, 60 };

    private readonly ISettings store;

    public IntegrationSettings(ISettings store) {
      this.store = store ?? throw new ArgumentNullException(nameof(store));
    }

    // ---- MQTT ---------------------------------------------------------------------

    public bool MqttEnabled {
      get { return GetBool(MqttEnabledKey, false); }
      set { SetBool(MqttEnabledKey, value); }
    }

    public string MqttHost {
      get { return store.GetValue(MqttHostKey, "").Trim(); }
      set { store.SetValue(MqttHostKey, (value ?? "").Trim()); }
    }

    public bool MqttTls {
      get { return GetBool(MqttTlsKey, false); }
      set { SetBool(MqttTlsKey, value); }
    }

    /// <summary>1883, or 8883 with TLS, unless set.</summary>
    public int MqttPort {
      get { return Math.Clamp(GetInt(MqttPortKey, MqttTls ? 8883 : 1883), 1, 65535); }
      set { SetInt(MqttPortKey, Math.Clamp(value, 1, 65535)); }
    }

    public string MqttUsername {
      get { return store.GetValue(MqttUsernameKey, ""); }
      set { store.SetValue(MqttUsernameKey, value ?? ""); }
    }

    public bool HasMqttPassword {
      get { return store.GetValue(MqttPasswordKey, "").Length > 0; }
    }

    /// <summary>
    /// The password, decrypted on demand. Null when none is saved or it
    /// cannot be decrypted (the settings were copied from another account).
    /// </summary>
    public string? MqttPassword {
      get { return SecretProtector.Unprotect(store.GetValue(MqttPasswordKey, "")); }
      set { store.SetValue(MqttPasswordKey, SecretProtector.Protect(value)); }
    }

    public string MqttTopicPrefix {
      get { return CleanTopic(store.GetValue(MqttTopicPrefixKey, DefaultTopicPrefix), DefaultTopicPrefix); }
      set { store.SetValue(MqttTopicPrefixKey, CleanTopic(value, DefaultTopicPrefix)); }
    }

    /// <summary>Home Assistant's discovery prefix. Empty turns discovery off.</summary>
    public string MqttDiscoveryPrefix {
      get { return CleanTopic(store.GetValue(MqttDiscoveryPrefixKey, DefaultDiscoveryPrefix), ""); }
      set { store.SetValue(MqttDiscoveryPrefixKey, CleanTopic(value, "")); }
    }

    /// <summary>This computer in topics and ids; defaults to its name, made topic-safe.</summary>
    public string MqttNodeId {
      get {
        string stored = store.GetValue(MqttNodeIdKey, "");
        return stored.Length > 0 ? SensorSamples.ObjectId(stored) : DefaultNodeId();
      }
      set { store.SetValue(MqttNodeIdKey, string.IsNullOrWhiteSpace(value) ? "" : SensorSamples.ObjectId(value)); }
    }

    public static string DefaultNodeId() {
      return SensorSamples.ObjectId(Environment.MachineName);
    }

    public int MqttIntervalSeconds {
      get {
        int value = GetInt(MqttIntervalKey, 10);
        return Array.IndexOf(MqttIntervals, value) >= 0 ? value : 10;
      }
      set { SetInt(MqttIntervalKey, value); }
    }

    public bool MqttRetainStates {
      get { return GetBool(MqttRetainKey, false); }
      set { SetBool(MqttRetainKey, value); }
    }

    /// <summary>Chosen sensor identifiers; empty means the default set.</summary>
    public List<string> MqttSensors {
      get { return IntegrationDefaults.ParseIdentifiers(store.GetValue(MqttSensorsKey, "")); }
      set { store.SetValue(MqttSensorsKey, IntegrationDefaults.FormatIdentifiers(value)); }
    }

    /// <summary>
    /// Everything the publisher needs, with the password decrypted. Build it
    /// when (re)starting; it is not kept anywhere else.
    /// </summary>
    public MqttPublisherOptions CreatePublisherOptions(string softwareVersion) {
      string node = MqttNodeId;
      string username = MqttUsername;
      return new MqttPublisherOptions {
        Connection = new MqttConnectionOptions {
          Host = MqttHost,
          Port = MqttPort,
          UseTls = MqttTls,
          Username = username.Length > 0 ? username : null,
          Password = username.Length > 0 ? MqttPassword : null,
          ClientId = ClientIdFor(node),
          KeepAliveSeconds = 60
        },
        TopicPrefix = MqttTopicPrefix,
        DiscoveryPrefix = MqttDiscoveryPrefix,
        NodeId = node,
        IntervalSeconds = MqttIntervalSeconds,
        RetainStates = MqttRetainStates,
        SoftwareVersion = softwareVersion
      };
    }

    /// <summary>
    /// "ohm-" and the node id, cut to the 23 characters every MQTT 3.1.1
    /// broker must accept.
    /// </summary>
    public static string ClientIdFor(string node) {
      string id = "ohm-" + node;
      return id.Length > 23 ? id.Substring(0, 23) : id;
    }

    /// <summary>
    /// A topic prefix without wildcards, nulls, spaces at the ends or a
    /// leading or trailing slash.
    /// </summary>
    public static string CleanTopic(string? value, string fallback) {
      if (value == null)
        return fallback;
      string cleaned = value.Replace("+", "").Replace("#", "").Replace("\0", "").Trim().Trim('/');
      return cleaned.Length == 0 ? fallback : cleaned;
    }

    // ---- in-game overlay ----------------------------------------------------------

    public bool RtssEnabled {
      get { return GetBool(RtssEnabledKey, false); }
      set { SetBool(RtssEnabledKey, value); }
    }

    /// <summary>0: one line per device; 1: everything on one line.</summary>
    public int RtssLayout {
      get { return Math.Clamp(GetInt(RtssLayoutKey, 0), 0, 1); }
      set { SetInt(RtssLayoutKey, Math.Clamp(value, 0, 1)); }
    }

    public List<string> RtssSensors {
      get { return IntegrationDefaults.ParseIdentifiers(store.GetValue(RtssSensorsKey, "")); }
      set { store.SetValue(RtssSensorsKey, IntegrationDefaults.FormatIdentifiers(value)); }
    }

    // ---- helpers ------------------------------------------------------------------

    private bool GetBool(string key, bool fallback) {
      return bool.TryParse(store.GetValue(key, fallback ? "true" : "false"), out bool value) ? value : fallback;
    }

    // The same spelling PersistentSettings uses for its own booleans.
    private void SetBool(string key, bool value) {
      store.SetValue(key, value ? "true" : "false");
    }

    private int GetInt(string key, int fallback) {
      return int.TryParse(store.GetValue(key, fallback.ToString(CultureInfo.InvariantCulture)),
        NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;
    }

    private void SetInt(string key, int value) {
      store.SetValue(key, value.ToString(CultureInfo.InvariantCulture));
    }
  }
}
