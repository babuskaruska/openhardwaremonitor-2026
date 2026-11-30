/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;

namespace OpenHardwareMonitor.Hardware.Notifications {

  /// <summary>The services a phone notification can go through.</summary>
  public enum NotificationService {
    /// <summary>ntfy (ntfy.sh or a server of your own): a topic the phone app subscribes to.</summary>
    Ntfy,
    /// <summary>A Discord channel's webhook.</summary>
    Discord,
    /// <summary>Home Assistant: its notify service over the REST API, or an event entity over MQTT.</summary>
    HomeAssistant,
    /// <summary>Any address that takes a JSON POST (automation tools, a script of your own).</summary>
    Webhook
  }

  /// <summary>How urgent a notification is. Ordered: a channel set to Warning also gets Critical.</summary>
  public enum NotificationLevel {
    Info = 0,
    Warning = 1,
    Critical = 2
  }

  /// <summary>What a notification is about.</summary>
  public enum NotificationKind {
    /// <summary>An alert was raised or got worse.</summary>
    Alert,
    /// <summary>An alert cleared.</summary>
    Recovered,
    /// <summary>The daily or weekly summary.</summary>
    Summary,
    /// <summary>"Send a test notification".</summary>
    Test
  }

  /// <summary>
  /// One message for the phone. Immutable. The text is what OHM Bench
  /// writes about the PC (alert titles and messages, a summary); it never
  /// carries the Windows user name, and the computer's name only when the
  /// user allowed it (see <see cref="NotificationSettings.IncludeComputerName"/>).
  /// </summary>
  public sealed class PhoneNotification {

    /// <summary>Longest title any service is given.</summary>
    public const int MaxTitleLength = 200;
    /// <summary>Longest message any service is given (Discord's embed limit is 4096, ntfy's 4096 bytes).</summary>
    public const int MaxMessageLength = 1800;

    public PhoneNotification(NotificationKind kind, NotificationLevel level, string title, string message,
      DateTime timeUtc, string? ruleId = null, string? dedupeKey = null) {
      Kind = kind;
      Level = Enum.IsDefined(typeof(NotificationLevel), level) ? level : NotificationLevel.Info;
      Title = Clip(Clean(title), MaxTitleLength);
      Message = Clip(Clean(message), MaxMessageLength);
      TimeUtc = DateTime.SpecifyKind(timeUtc, DateTimeKind.Utc);
      RuleId = ruleId;
      DedupeKey = string.IsNullOrEmpty(dedupeKey) ? kind + "|" + Title : dedupeKey!;
    }

    public NotificationKind Kind { get; }
    public NotificationLevel Level { get; }
    public string Title { get; }
    public string Message { get; }
    public DateTime TimeUtc { get; }
    /// <summary>The alert rule (a <see cref="Diagnostics.DiagnosticRules"/> id or "custom"), for routing.</summary>
    public string? RuleId { get; }
    /// <summary>Messages with the same key inside the de-duplication window are sent once.</summary>
    public string DedupeKey { get; }

    /// <summary>A copy with a sentence added to the message (for "3 more were held back").</summary>
    /// <summary>
    /// A recovery names the alerts it ends (the start of their key). Once
    /// it has gone out, the same alert coming back is news again: without
    /// this the phone would keep saying "recovered" while the alert is
    /// active, for as long as the alert is treated as a repeat.
    /// </summary>
    public string? EndsKeyPrefix { get; init; }

    public PhoneNotification WithFootnote(string footnote) {
      if (string.IsNullOrEmpty(footnote))
        return this;
      return new PhoneNotification(Kind, Level, Title, Message + (Message.Length > 0 ? "\n" : "") + footnote,
        TimeUtc, RuleId, DedupeKey) { EndsKeyPrefix = EndsKeyPrefix };
    }

    /// <summary>A copy whose title starts with the PC's alias: "Studio PC: Graphics card hot".</summary>
    public PhoneNotification WithSender(string? sender) {
      if (string.IsNullOrWhiteSpace(sender))
        return this;
      return new PhoneNotification(Kind, Level, sender!.Trim() + ": " + Title, Message, TimeUtc, RuleId, DedupeKey) {
        EndsKeyPrefix = EndsKeyPrefix
      };
    }

    /// <summary>"warning", "critical", "info".</summary>
    public static string LevelKey(NotificationLevel level) {
      switch (level) {
        case NotificationLevel.Critical: return "critical";
        case NotificationLevel.Warning: return "warning";
        default: return "info";
      }
    }

    /// <summary>"alert", "recovered", "summary", "test".</summary>
    public static string KindKey(NotificationKind kind) {
      switch (kind) {
        case NotificationKind.Recovered: return "recovered";
        case NotificationKind.Summary: return "summary";
        case NotificationKind.Test: return "test";
        default: return "alert";
      }
    }

    /// <summary>Control characters other than line breaks and tabs removed; line breaks normalized.</summary>
    internal static string Clean(string? text) {
      if (string.IsNullOrEmpty(text))
        return "";
      System.Text.StringBuilder b = new System.Text.StringBuilder(text!.Length);
      foreach (char ch in text.Replace("\r\n", "\n")) {
        if (ch == '\n' || ch == '\t' || !char.IsControl(ch))
          b.Append(ch);
      }
      return b.ToString().Trim();
    }

    /// <summary>Cut to a length without splitting a surrogate pair, with an ellipsis.</summary>
    internal static string Clip(string text, int max) {
      if (text.Length <= max)
        return text;
      int cut = max - 1;
      if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
        cut--;
      return text.Substring(0, cut) + "…";
    }
  }
}
