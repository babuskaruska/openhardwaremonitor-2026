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
using OpenHardwareMonitor.Hardware.Integrations;

namespace OpenHardwareMonitor.Hardware.Notifications {

  /// <summary>How Home Assistant is reached.</summary>
  public enum HomeAssistantRoute {
    /// <summary>The REST API's notify service, with a long-lived access token.</summary>
    Rest,
    /// <summary>An event entity on the MQTT connection set up under Integrations.</summary>
    Mqtt
  }

  /// <summary>How often the summary goes out.</summary>
  public enum SummarySchedule {
    Off,
    Daily,
    Weekly
  }

  /// <summary>
  /// One channel as saved: everything off by default. Addresses that are
  /// secrets themselves (a Discord or generic webhook, an ntfy topic, which
  /// anyone who knows it can read) and tokens are kept only as DPAPI blobs
  /// for this Windows user (<see cref="SecretProtector"/>), never in plain
  /// text in the settings file. Home Assistant's base address is not a
  /// secret and is kept as typed.
  /// </summary>
  public sealed class NotificationChannel {
    public NotificationService Service { get; set; }
    public bool Enabled { get; set; }
    /// <summary>ntfy: the server ("https://ntfy.sh"); Discord and webhook: the full address; Home Assistant: its base address.</summary>
    public string Url { get; set; } = "";
    /// <summary>ntfy only: the topic.</summary>
    public string Topic { get; set; } = "";
    /// <summary>ntfy access token, Home Assistant long-lived token, or a webhook's bearer token; optional except for Home Assistant's REST route.</summary>
    public string Token { get; set; } = "";
    /// <summary>The least urgent level this channel gets.</summary>
    public NotificationLevel MinLevel { get; set; } = NotificationLevel.Warning;
    public HomeAssistantRoute HomeAssistantRoute { get; set; } = HomeAssistantRoute.Rest;
    /// <summary>Home Assistant's notify service, for example "mobile_app_pixel_8" or "notify".</summary>
    public string HomeAssistantService { get; set; } = "notify";
    /// <summary>True when a secret was saved but cannot be decrypted (another user or PC).</summary>
    public bool SecretUnreadable { get; set; }

    /// <summary>Whether enough is filled in to send.</summary>
    public bool IsConfigured {
      get {
        switch (Service) {
          case NotificationService.Ntfy:
            return Url.Length > 0 && NotificationPayloads.IsValidTopic(Topic);
          case NotificationService.HomeAssistant:
            return HomeAssistantRoute == HomeAssistantRoute.Mqtt ||
              (Url.Length > 0 && Token.Length > 0 && NotificationPayloads.IsValidServiceName(HomeAssistantService));
          default:
            return Url.Length > 0;
        }
      }
    }

    public NotificationChannel Clone() {
      return (NotificationChannel)MemberwiseClone();
    }
  }

  /// <summary>
  /// Persisted settings of phone notifications ("notify.*" keys). Read and
  /// written on the UI thread; the dispatcher takes a snapshot.
  /// </summary>
  public sealed class NotificationSettings {

    public const string DefaultNtfyServer = "https://ntfy.sh";
    private const string Prefix = "notify.";
    public const string AliasKey = Prefix + "alias";
    public const string IncludeComputerNameKey = Prefix + "includeComputerName";
    public const string RecoveriesKey = Prefix + "recoveries";
    public const string SummaryKey = Prefix + "summary";
    public const string SummaryHourKey = Prefix + "summaryHour";
    public const string LastSummaryKey = Prefix + "lastSummary";
    public const string ExcludedRulesKey = Prefix + "excludedRules";
    public const int DefaultSummaryHour = 19;
    public const int MaxAliasLength = 40;

    private readonly ISettings store;

    /// <summary>Encrypts a secret; replaceable in tests.</summary>
    internal Func<string, string> Protect = SecretProtector.Protect;
    /// <summary>Decrypts a secret; replaceable in tests.</summary>
    internal Func<string, string?> Unprotect = SecretProtector.Unprotect;

    public NotificationSettings(ISettings store) {
      this.store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public static readonly NotificationService[] Services = {
      NotificationService.Ntfy, NotificationService.Discord, NotificationService.HomeAssistant, NotificationService.Webhook
    };

    public static string Key(NotificationService service) {
      switch (service) {
        case NotificationService.Ntfy: return "ntfy";
        case NotificationService.Discord: return "discord";
        case NotificationService.HomeAssistant: return "homeassistant";
        default: return "webhook";
      }
    }

    public static string Name(NotificationService service) {
      switch (service) {
        case NotificationService.Ntfy: return "ntfy";
        case NotificationService.Discord: return "Discord";
        case NotificationService.HomeAssistant: return "Home Assistant";
        default: return "Webhook";
      }
    }

    // ---- channels -------------------------------------------------------------------

    public NotificationChannel Load(NotificationService service) {
      string k = Prefix + Key(service) + ".";
      NotificationChannel c = new NotificationChannel { Service = service };
      c.Enabled = store.GetValue(k + "enabled", "false") == "true";
      c.MinLevel = ParseLevel(store.GetValue(k + "level", "warning"));
      bool unreadable = false;
      string? Secret(string name) {
        string stored = store.GetValue(k + name, "");
        if (stored.Length == 0)
          return "";
        string? plain = Unprotect(stored);
        if (plain == null)
          unreadable = true;
        return plain ?? "";
      }
      switch (service) {
        case NotificationService.Ntfy:
          c.Url = store.GetValue(k + "server", DefaultNtfyServer).Trim();
          c.Topic = Secret("topic") ?? "";
          c.Token = Secret("token") ?? "";
          break;
        case NotificationService.HomeAssistant:
          c.Url = store.GetValue(k + "url", "").Trim();
          c.Token = Secret("token") ?? "";
          c.HomeAssistantRoute = store.GetValue(k + "route", "rest") == "mqtt" ? HomeAssistantRoute.Mqtt : HomeAssistantRoute.Rest;
          c.HomeAssistantService = store.GetValue(k + "service", "notify").Trim();
          break;
        default:
          c.Url = Secret("url") ?? "";
          c.Token = service == NotificationService.Webhook ? Secret("token") ?? "" : "";
          break;
      }
      c.SecretUnreadable = unreadable;
      return c;
    }

    public void Save(NotificationChannel c) {
      if (c == null)
        throw new ArgumentNullException(nameof(c));
      string k = Prefix + Key(c.Service) + ".";
      store.SetValue(k + "enabled", c.Enabled ? "true" : "false");
      store.SetValue(k + "level", LevelKey(c.MinLevel));
      void Secret(string name, string value) {
        if (string.IsNullOrEmpty(value))
          store.Remove(k + name);
        else
          store.SetValue(k + name, Protect(value));
      }
      switch (c.Service) {
        case NotificationService.Ntfy:
          store.SetValue(k + "server", c.Url.Trim());
          Secret("topic", c.Topic.Trim());
          Secret("token", c.Token.Trim());
          break;
        case NotificationService.HomeAssistant:
          store.SetValue(k + "url", c.Url.Trim());
          Secret("token", c.Token.Trim());
          store.SetValue(k + "route", c.HomeAssistantRoute == HomeAssistantRoute.Mqtt ? "mqtt" : "rest");
          store.SetValue(k + "service", c.HomeAssistantService.Trim());
          break;
        default:
          Secret("url", c.Url.Trim());
          if (c.Service == NotificationService.Webhook)
            Secret("token", c.Token.Trim());
          break;
      }
    }

    public List<NotificationChannel> LoadAll() {
      List<NotificationChannel> list = new List<NotificationChannel>();
      foreach (NotificationService service in Services)
        list.Add(Load(service));
      return list;
    }

    /// <summary>Whether any channel is on (and so whether anything can leave the PC).</summary>
    public bool AnyEnabled {
      get {
        foreach (NotificationService service in Services)
          if (store.GetValue(Prefix + Key(service) + ".enabled", "false") == "true")
            return true;
        return false;
      }
    }

    // ---- what is said ---------------------------------------------------------------

    /// <summary>A name for this PC in messages, such as "Studio PC"; empty by default.</summary>
    public string Alias {
      get { return CleanAlias(store.GetValue(AliasKey, "")); }
      set { store.SetValue(AliasKey, CleanAlias(value)); }
    }

    /// <summary>Off by default: the computer's Windows name is added only when the user opts in.</summary>
    public bool IncludeComputerName {
      get { return store.GetValue(IncludeComputerNameKey, "false") == "true"; }
      set { store.SetValue(IncludeComputerNameKey, value ? "true" : "false"); }
    }

    /// <summary>Also send a note when an alert clears. Off by default.</summary>
    public bool Recoveries {
      get { return store.GetValue(RecoveriesKey, "false") == "true"; }
      set { store.SetValue(RecoveriesKey, value ? "true" : "false"); }
    }

    public SummarySchedule Summary {
      get {
        switch (store.GetValue(SummaryKey, "off")) {
          case "daily": return SummarySchedule.Daily;
          case "weekly": return SummarySchedule.Weekly;
          default: return SummarySchedule.Off;
        }
      }
      set {
        store.SetValue(SummaryKey, value == SummarySchedule.Daily ? "daily" : value == SummarySchedule.Weekly ? "weekly" : "off");
      }
    }

    /// <summary>Local hour (0-23) the summary goes out; 19 by default.</summary>
    public int SummaryHour {
      get {
        return int.TryParse(store.GetValue(SummaryHourKey, ""), NumberStyles.Integer, CultureInfo.InvariantCulture,
          out int hour) && hour >= 0 && hour <= 23 ? hour : DefaultSummaryHour;
      }
      set { store.SetValue(SummaryHourKey, Math.Clamp(value, 0, 23).ToString(CultureInfo.InvariantCulture)); }
    }

    /// <summary>When the last summary went out (UTC), or null.</summary>
    public DateTime? LastSummaryUtc {
      get {
        return long.TryParse(store.GetValue(LastSummaryKey, ""), NumberStyles.Integer, CultureInfo.InvariantCulture,
          out long ticks) && ticks > 0 && ticks < DateTime.MaxValue.Ticks
          ? new DateTime(ticks, DateTimeKind.Utc) : (DateTime?)null;
      }
      set {
        if (value.HasValue)
          store.SetValue(LastSummaryKey, value.Value.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture));
        else
          store.Remove(LastSummaryKey);
      }
    }

    /// <summary>Alert rules that stay off the phone (rule ids; "custom" for your own rules). Empty: every rule.</summary>
    public HashSet<string> ExcludedRules {
      get {
        HashSet<string> set = new HashSet<string>(StringComparer.Ordinal);
        foreach (string part in store.GetValue(ExcludedRulesKey, "").Split(','))
          if (part.Trim().Length > 0)
            set.Add(part.Trim());
        return set;
      }
      set {
        List<string> list = new List<string>(value ?? new HashSet<string>());
        list.Sort(StringComparer.Ordinal);
        store.SetValue(ExcludedRulesKey, string.Join(",", list));
      }
    }

    public bool IsRuleIncluded(string? ruleId) {
      if (string.IsNullOrEmpty(ruleId))
        return true;
      return !ExcludedRules.Contains(ruleId!);
    }

    public void SetRuleIncluded(string ruleId, bool included) {
      HashSet<string> set = ExcludedRules;
      if (included)
        set.Remove(ruleId);
      else
        set.Add(ruleId);
      ExcludedRules = set;
    }

    /// <summary>
    /// Who the message says it is from: the alias, the computer's name if
    /// the user opted in, both, or nothing.
    /// </summary>
    public string? Sender(string computerName) {
      string alias = Alias;
      bool withName = IncludeComputerName && !string.IsNullOrWhiteSpace(computerName);
      if (alias.Length > 0 && withName)
        return alias + " (" + computerName.Trim() + ")";
      if (alias.Length > 0)
        return alias;
      return withName ? computerName.Trim() : null;
    }

    public static string CleanAlias(string? value) {
      string text = PhoneNotification.Clean(value).Replace('\n', ' ').Replace('\t', ' ');
      return text.Length > MaxAliasLength ? text.Substring(0, MaxAliasLength).Trim() : text;
    }

    public static NotificationLevel ParseLevel(string? text) {
      switch (text) {
        case "critical": return NotificationLevel.Critical;
        case "info": return NotificationLevel.Info;
        default: return NotificationLevel.Warning;
      }
    }

    public static string LevelKey(NotificationLevel level) {
      return PhoneNotification.LevelKey(level);
    }
  }
}
