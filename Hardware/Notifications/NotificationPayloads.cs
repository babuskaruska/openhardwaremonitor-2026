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
using System.IO;
using System.Text.Json;

namespace OpenHardwareMonitor.Hardware.Notifications {

  /// <summary>One HTTP POST, ready to send. Immutable.</summary>
  public sealed class NotificationRequest {
    public NotificationRequest(Uri uri, byte[] body, string contentType, IReadOnlyDictionary<string, string> headers) {
      Uri = uri;
      Body = body;
      ContentType = contentType;
      Headers = headers;
    }

    public Uri Uri { get; }
    public byte[] Body { get; }
    public string ContentType { get; }
    /// <summary>Extra headers, such as Authorization. Never logged.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; }
  }

  /// <summary>
  /// The message formats of each service. Pure functions, so every format
  /// is tested against the services' documented shapes:
  /// <list type="bullet">
  /// <item>ntfy: a JSON publish to the server's root (topic, title, message,
  /// priority 1-5, tags), with "Authorization: Bearer" for an access token
  /// (docs.ntfy.sh/publish, "Publish as JSON").</item>
  /// <item>Discord: an execute-webhook body with one embed and mentions
  /// turned off, so a message can never ping anyone.</item>
  /// <item>Home Assistant: POST /api/services/notify/&lt;service&gt; with
  /// title and message and a long-lived token; or, over MQTT, an event
  /// entity whose state topic gets {"event_type": …}.</item>
  /// <item>Webhook: a small, versioned JSON object.</item>
  /// </list>
  /// </summary>
  public static class NotificationPayloads {

    public const string UserName = "OHM Bench";
    /// <summary>The largest body ever sent.</summary>
    public const int MaxBodyBytes = 16 * 1024;

    private static readonly IReadOnlyDictionary<string, string> NoHeaders = new Dictionary<string, string>();

    /// <summary>
    /// The request for a channel, or null with a reason when the channel is
    /// not complete or its address is not allowed. Home Assistant over MQTT
    /// is not an HTTP request: see <see cref="HomeAssistantEvent"/>.
    /// </summary>
    public static NotificationRequest? Build(NotificationChannel channel, PhoneNotification message, out string? problem) {
      problem = null;
      switch (channel.Service) {
        case NotificationService.Ntfy: {
            if (!IsValidTopic(channel.Topic)) {
              problem = "The ntfy topic is missing or has characters other than letters, digits, - and _.";
              return null;
            }
            UrlCheck check = NotificationUrlPolicy.Check(channel.Url);
            if (!check.Ok) {
              problem = check.Error;
              return null;
            }
            Uri root = new Uri(check.Uri!.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
            return new NotificationRequest(root, Ntfy(channel.Topic, message), "application/json", Bearer(channel.Token));
          }
        case NotificationService.Discord: {
            UrlCheck check = NotificationUrlPolicy.Check(channel.Url);
            if (!check.Ok) {
              problem = check.Error;
              return null;
            }
            return new NotificationRequest(check.Uri!, Discord(message), "application/json", NoHeaders);
          }
        case NotificationService.HomeAssistant: {
            if (channel.HomeAssistantRoute == HomeAssistantRoute.Mqtt) {
              problem = "Home Assistant over MQTT is sent on the MQTT connection.";
              return null;
            }
            if (!IsValidServiceName(channel.HomeAssistantService)) {
              problem = "The notify service is a name such as mobile_app_pixel_8: letters, digits and _.";
              return null;
            }
            if (channel.Token.Length == 0) {
              problem = "Home Assistant needs a long-lived access token (your profile › Security).";
              return null;
            }
            UrlCheck check = NotificationUrlPolicy.Check(channel.Url);
            if (!check.Ok) {
              problem = check.Error;
              return null;
            }
            string service = ServiceName(channel.HomeAssistantService);
            Uri uri = new Uri(check.Uri!.GetLeftPart(UriPartial.Authority) + check.Uri.AbsolutePath.TrimEnd('/') +
              "/api/services/notify/" + service);
            return new NotificationRequest(uri, HomeAssistantRest(message), "application/json", Bearer(channel.Token));
          }
        default: {
            UrlCheck check = NotificationUrlPolicy.Check(channel.Url);
            if (!check.Ok) {
              problem = check.Error;
              return null;
            }
            return new NotificationRequest(check.Uri!, Webhook(message), "application/json", Bearer(channel.Token));
          }
      }
    }

    private static IReadOnlyDictionary<string, string> Bearer(string token) {
      token = (token ?? "").Trim();
      if (token.Length == 0)
        return NoHeaders;
      return new Dictionary<string, string> { ["Authorization"] = "Bearer " + token };
    }

    /// <summary>An ntfy topic: 1 to 64 letters, digits, - or _ (ntfy's own rule).</summary>
    public static bool IsValidTopic(string? topic) {
      if (string.IsNullOrEmpty(topic) || topic!.Length > 64)
        return false;
      foreach (char ch in topic)
        if (!(ch < 128 && (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_')))
          return false;
      return true;
    }

    /// <summary>A Home Assistant notify service: "notify.mobile_app_x" or "mobile_app_x".</summary>
    public static bool IsValidServiceName(string? name) {
      string service = ServiceName(name);
      if (service.Length == 0 || service.Length > 100)
        return false;
      foreach (char ch in service)
        if (!((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_'))
          return false;
      return true;
    }

    private static string ServiceName(string? name) {
      string service = (name ?? "").Trim();
      if (service.StartsWith("notify.", StringComparison.Ordinal))
        service = service.Substring("notify.".Length);
      return service;
    }

    // ---- bodies -------------------------------------------------------------------

    /// <summary>ntfy priority: 5 urgent for critical, 4 high for warnings, 3 default otherwise.</summary>
    public static int NtfyPriority(PhoneNotification m) {
      if (m.Kind == NotificationKind.Recovered || m.Kind == NotificationKind.Summary || m.Kind == NotificationKind.Test)
        return 3;
      return m.Level == NotificationLevel.Critical ? 5 : m.Level == NotificationLevel.Warning ? 4 : 3;
    }

    /// <summary>ntfy emoji short codes shown before the title.</summary>
    private static string NtfyTag(PhoneNotification m) {
      switch (m.Kind) {
        case NotificationKind.Recovered: return "white_check_mark";
        case NotificationKind.Summary: return "bar_chart";
        case NotificationKind.Test: return "bell";
        default: return m.Level == NotificationLevel.Critical ? "rotating_light" : "warning";
      }
    }

    public static byte[] Ntfy(string topic, PhoneNotification m) {
      return Json(w => {
        w.WriteString("topic", topic);
        w.WriteString("title", m.Title);
        w.WriteString("message", m.Message.Length > 0 ? m.Message : m.Title);
        w.WriteNumber("priority", NtfyPriority(m));
        w.WriteStartArray("tags");
        w.WriteStringValue(NtfyTag(m));
        w.WriteEndArray();
      });
    }

    /// <summary>Embed colours: red for critical, amber for warnings, green for a recovery, grey otherwise.</summary>
    public static int DiscordColor(PhoneNotification m) {
      if (m.Kind == NotificationKind.Recovered)
        return 0x0E816B;
      if (m.Kind == NotificationKind.Alert)
        return m.Level == NotificationLevel.Critical ? 0xD7261E : 0xA26100;
      return 0x5E5C57;
    }

    public static byte[] Discord(PhoneNotification m) {
      return Json(w => {
        w.WriteString("username", UserName);
        w.WriteStartArray("embeds");
        w.WriteStartObject();
        w.WriteString("title", PhoneNotification.Clip(m.Title, 256));
        if (m.Message.Length > 0)
          w.WriteString("description", PhoneNotification.Clip(m.Message, 4096));
        w.WriteNumber("color", DiscordColor(m));
        w.WriteString("timestamp", Iso(m.TimeUtc));
        w.WriteEndObject();
        w.WriteEndArray();
        // Nothing in a message may mention @everyone, a role or a user.
        w.WriteStartObject("allowed_mentions");
        w.WriteStartArray("parse");
        w.WriteEndArray();
        w.WriteEndObject();
      });
    }

    public static byte[] HomeAssistantRest(PhoneNotification m) {
      return Json(w => {
        w.WriteString("title", m.Title);
        w.WriteString("message", m.Message.Length > 0 ? m.Message : m.Title);
        w.WriteStartObject("data");
        // The companion app replaces an earlier notification with the same tag.
        w.WriteString("tag", "ohm-" + Tag(m.DedupeKey));
        if (m.Kind == NotificationKind.Alert && m.Level == NotificationLevel.Critical)
          w.WriteString("priority", "high");
        w.WriteEndObject();
      });
    }

    public static byte[] Webhook(PhoneNotification m) {
      return Json(w => {
        w.WriteString("source", UserName);
        w.WriteNumber("version", 1);
        w.WriteString("kind", PhoneNotification.KindKey(m.Kind));
        w.WriteString("level", PhoneNotification.LevelKey(m.Level));
        w.WriteString("title", m.Title);
        w.WriteString("message", m.Message);
        w.WriteString("time", Iso(m.TimeUtc));
        if (m.RuleId != null)
          w.WriteString("rule", m.RuleId);
      });
    }

    // ---- Home Assistant over MQTT ---------------------------------------------------

    /// <summary>The event types the event entity announces.</summary>
    public static readonly string[] EventTypes = { "warning", "critical", "recovered", "summary", "test" };

    public static string EventType(PhoneNotification m) {
      switch (m.Kind) {
        case NotificationKind.Recovered: return "recovered";
        case NotificationKind.Summary: return "summary";
        case NotificationKind.Test: return "test";
        default: return m.Level == NotificationLevel.Critical ? "critical" : "warning";
      }
    }

    public static string EventTopic(string prefix, string node) {
      return prefix + "/" + node + "/notification";
    }

    public static string EventConfigTopic(string discoveryPrefix, string node) {
      return discoveryPrefix + "/event/" + node + "/notification/config";
    }

    /// <summary>The state payload of the event entity: {"event_type": "warning", "title": …, "message": …}.</summary>
    public static byte[] HomeAssistantEvent(PhoneNotification m) {
      return Json(w => {
        w.WriteString("event_type", EventType(m));
        w.WriteString("title", m.Title);
        w.WriteString("message", m.Message);
        w.WriteString("time", Iso(m.TimeUtc));
      });
    }

    /// <summary>
    /// The retained discovery config of the event entity, on the same device
    /// id scheme and availability topic as the sensors, so it appears with them.
    /// </summary>
    public static byte[] HomeAssistantEventConfig(string prefix, string node, string softwareVersion) {
      return Json(w => {
        w.WriteString("name", "Notification");
        w.WriteString("unique_id", node + "_notification");
        w.WriteString("state_topic", EventTopic(prefix, node));
        w.WriteString("availability_topic", Integrations.Mqtt.HomeAssistantDiscovery.AvailabilityTopic(prefix, node));
        w.WriteString("payload_available", Integrations.Mqtt.HomeAssistantDiscovery.Online);
        w.WriteString("payload_not_available", Integrations.Mqtt.HomeAssistantDiscovery.Offline);
        w.WriteString("icon", "mdi:bell-alert");
        w.WriteStartArray("event_types");
        foreach (string type in EventTypes)
          w.WriteStringValue(type);
        w.WriteEndArray();
        w.WriteStartObject("device");
        w.WriteStartArray("identifiers");
        w.WriteStringValue(node + "_alerts");
        w.WriteEndArray();
        w.WriteString("name", "OHM Bench alerts");
        w.WriteString("model", "Alerts");
        w.WriteEndObject();
        w.WriteStartObject("origin");
        w.WriteString("name", "Open Hardware Monitor");
        w.WriteString("sw_version", softwareVersion);
        w.WriteString("support_url", Integrations.Mqtt.HomeAssistantDiscovery.ProjectUrl);
        w.WriteEndObject();
      });
    }

    // ---- helpers --------------------------------------------------------------------

    private static string Tag(string key) {
      // A short, stable tag that does not echo the text.
      uint hash = 2166136261;
      foreach (char ch in key) {
        hash ^= ch;
        hash *= 16777619;
      }
      return hash.ToString("x8", CultureInfo.InvariantCulture);
    }

    private static string Iso(DateTime utc) {
      return DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }

    private static byte[] Json(Action<Utf8JsonWriter> body) {
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        w.WriteStartObject();
        body(w);
        w.WriteEndObject();
        w.Flush();
        byte[] bytes = stream.ToArray();
        if (bytes.Length > MaxBodyBytes)
          throw new InvalidOperationException("The notification is too large.");
        return bytes;
      }
    }
  }
}
