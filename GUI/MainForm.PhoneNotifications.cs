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
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Energy;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Notifications;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Phone notifications: alerts (and an optional daily or weekly summary)
  /// sent to ntfy, Discord, Home Assistant or a webhook. All off until the
  /// user sets a service up. The engine (Hardware/Notifications) does the
  /// formats, limits and sending on its own thread; this part keeps its
  /// settings, forwards alerts from the sensor thread, checks every five
  /// minutes whether the summary is due, and builds the "Phone
  /// notifications" section of Settings › Alerts.
  /// </summary>
  partial class MainForm {

    private const string PhoneSection = "Phone notifications";
    private static readonly TimeSpan PhoneSummaryCheck = TimeSpan.FromMinutes(5);

    private NotificationSettings? phoneSettings;
    private NotificationDispatcher? phone;
    private System.Windows.Forms.Timer? phoneTimer;
    private volatile string? phoneTestResult;
    private volatile bool phoneTesting;
    private int phoneChangeQueued;

    /// <summary>Called from InitializeIntegrations, so Home Assistant over MQTT can find the publisher.</summary>
    private void InitializePhoneNotifications() {
      phoneSettings = new NotificationSettings(settings);
      phone = new NotificationDispatcher(new HttpNotificationSender()) { Mqtt = integrations };
      phone.StatusChanged += delegate { OnPhoneStatusChanged(); };
      ApplyPhoneSettings();

      phoneTimer = new System.Windows.Forms.Timer { Interval = (int)PhoneSummaryCheck.TotalMilliseconds };
      phoneTimer.Tick += delegate { SendPhoneSummaryIfDue(); };
      phoneTimer.Start();
      FormClosed += delegate {
        phoneTimer.Dispose();
        phone?.Dispose();
      };
    }

    /// <summary>Hands the dispatcher the saved channels and sender; after any change. UI thread.</summary>
    private void ApplyPhoneSettings() {
      if (phone == null || phoneSettings == null)
        return;
      List<NotificationChannel> channels = phoneSettings.LoadAll();
      // Safe mode starts nothing that uses the network this session; the settings are kept.
      if (SafeMode.IsActive)
        foreach (NotificationChannel c in channels)
          c.Enabled = false;
      phone.Configure(channels, phoneSettings.Sender(Environment.MachineName));
      NotificationChannel ha = channels.Find(c => c.Service == NotificationService.HomeAssistant)!;
      if (integrations != null)
        integrations.NotificationEvents = ha.Enabled && ha.HomeAssistantRoute == HomeAssistantRoute.Mqtt;
    }

    /// <summary>On the sensor thread, for every logged alert. Only queues.</summary>
    private void ForwardAlertToPhone(AlertRecord record) {
      NotificationDispatcher? dispatcher = phone;
      NotificationSettings? s = phoneSettings;
      if (dispatcher == null || s == null || !dispatcher.AnyEnabled || AlertsPaused)
        return;
      try {
        PhoneNotification? message = NotificationComposer.FromAlert(record, s.Recoveries, s.IsRuleIncluded);
        if (message != null)
          dispatcher.Post(message);
      } catch (Exception ex) {
        NonFatalErrors.Report("Phone notifications", ex);
      }
    }

    private void OnPhoneStatusChanged() {
      if (Interlocked.Exchange(ref phoneChangeQueued, 1) == 1)
        return;
      void Apply() {
        Volatile.Write(ref phoneChangeQueued, 0);
        trustState = null;
        if (!IsDisposed && settingsPage != null && settingsPage.Visible)
          settingsPage.RefreshValues();
      }
      if (!UiThread.Redirect(Apply))
        Apply();
    }

    // ---- the summary --------------------------------------------------------------

    private void SendPhoneSummaryIfDue() {
      NotificationDispatcher? dispatcher = phone;
      NotificationSettings? s = phoneSettings;
      if (dispatcher == null || s == null || !dispatcher.AnyEnabled)
        return;
      DateTime now = DateTime.UtcNow;
      SummarySchedule schedule = s.Summary;
      if (!NotificationComposer.SummaryDue(schedule, s.SummaryHour, s.LastSummaryUtc, now, TimeZoneInfo.Local))
        return;
      s.LastSummaryUtc = now;
      try {
        dispatcher.Post(NotificationComposer.Summary(schedule, CollectSummaryFacts(schedule, now), now));
      } catch (Exception ex) {
        NonFatalErrors.Report("Phone summary", ex);
      }
    }

    /// <summary>What the summary says, from the alerts, cooling health, energy and the stability tests.</summary>
    private SummaryFacts CollectSummaryFacts(SummarySchedule schedule, DateTime nowUtc) {
      DateTime since = nowUtc - (schedule == SummarySchedule.Weekly ? TimeSpan.FromDays(7) : TimeSpan.FromDays(1));
      int raised = 0;
      string? latest = null;
      foreach (AlertRecord record in alerts.GetRecentAlerts()) {
        if (record.Kind != AlertKind.Raised || record.Time.UtcDateTime < since)
          continue;
        raised++;
        latest ??= record.DisplayTitle;   // the list is newest first
      }
      double? kWh = null, cost = null, co2 = null;
      string? symbol = null;
      try {
        EnergyReport? report = energy != null && energy.Enabled ? energy.Report() : null;
        EnergyPeriod? period = schedule == SummarySchedule.Weekly ? report?.Last7Days : report?.Today;
        if (report != null && period != null && period.CoveredHours > 0) {
          kWh = period.KWh;
          cost = period.Cost;
          symbol = report.CurrencySymbol;
          if (report.Co2 != null)
            co2 = schedule == SummarySchedule.Weekly ? report.Co2.Last7Days : report.Co2.Today;
        }
      } catch (Exception ex) {
        NonFatalErrors.Report("Phone summary", ex);
      }
      string? stability = null;
      StressService? tests = stress;
      if (tests != null) {
        IReadOnlyList<StressRunRecord> runs = tests.RunHistory;
        for (int i = runs.Count - 1; i >= 0; i--) {
          StressRunRecord run = runs[i];
          if (run.StartedUtc < since)
            break;
          if (run.Outcome == StressOutcome.Passed || run.Outcome == StressOutcome.Failed ||
            run.Outcome == StressOutcome.StoppedForSafety) {
            string kindName = TestKindName(run.Kind);
            stability = run.Outcome == StressOutcome.Passed ? TrF("Stability test ({0}): passed.", kindName)
              : run.Outcome == StressOutcome.Failed ? TrF("Stability test ({0}): found errors.", kindName)
              : TrF("Stability test ({0}): stopped for safety.", kindName);
            break;
          }
        }
      }
      return new SummaryFacts {
        AlertsRaised = raised,
        AlertsActive = alerts.ActiveCount,
        LatestAlert = latest,
        Health = coolingStatus.Text != null ? TrF("Cooling: {0}.", coolingStatus.Text) : null,
        EnergyKWh = kWh,
        EnergyCost = cost,
        CurrencySymbol = symbol,
        Co2Grams = co2,
        Stability = stability
      };
    }

    private static string TestKindName(StressKind kind) {
      switch (kind) {
        case StressKind.CpuCoreCycle: return Tr("core by core");
        case StressKind.Memory: return Tr("memory");
        case StressKind.Gpu: return Tr("graphics card");
        case StressKind.Power: return Tr("processor and graphics card");
        default: return Tr("processor");
      }
    }

    // ---- settings -----------------------------------------------------------------

    private void BuildPhoneNotificationSettings(SettingsPanel page) {
      if (phoneSettings == null || phone == null)
        return;
      NotificationSettings s = phoneSettings;
      SettingsSection section = page.AddSection(PhoneSection,
        "Alerts on your phone through a service you choose. Off until you set one up. Messages say what happened " +
        "and the reading; they never include your user name, and the PC's name only if you allow it.");

      foreach (NotificationService service in NotificationSettings.Services) {
        NotificationService current = service;
        string name = NotificationSettings.Name(service);
        section.AddToggle(name, PhoneServiceBlurb(service),
          () => s.Load(current).Enabled,
          value => {
            NotificationChannel c = s.Load(current);
            if (value && !c.IsConfigured && !ChangePhoneChannel(current))
              return;
            c = s.Load(current);
            c.Enabled = value && c.IsConfigured;
            s.Save(c);
            ApplyPhoneSettings();
            ApplicationLog.Info("Phone notifications via " + name + (c.Enabled ? " turned on." : " turned off."));
            section.RefreshValues();
          });
        section.KeywordsForLastRow(PhoneKeywords(service));
        if (service == NotificationService.HomeAssistant) {
          section.AddChoice("Home Assistant route", "The REST API needs a long-lived token. MQTT uses the broker set " +
            "under Integrations and adds a Notification event entity.", new[] { "REST API", "MQTT" },
            () => s.Load(current).HomeAssistantRoute == HomeAssistantRoute.Mqtt ? 1 : 0,
            index => {
              NotificationChannel c = s.Load(current);
              c.HomeAssistantRoute = index == 1 ? HomeAssistantRoute.Mqtt : HomeAssistantRoute.Rest;
              if (c.Enabled && !c.IsConfigured)
                c.Enabled = false;
              s.Save(c);
              ApplyPhoneSettings();
              section.RefreshValues();
            });
          section.ShowLastRowWhen(() => s.Load(current).Enabled);
        }
        section.AddButton(TrF("{0} settings", name), null, "Change", () => {
          ChangePhoneChannel(current);
          section.RefreshValues();
        }, describe: () => DescribePhoneChannel(s.Load(current)));
        section.ShowLastRowWhen(() => s.Load(current).Enabled);
        section.AddChoice(TrF("Send to {0}", name), null, new[] { "Warnings and critical", "Critical only" },
          () => s.Load(current).MinLevel == NotificationLevel.Critical ? 1 : 0,
          index => {
            NotificationChannel c = s.Load(current);
            c.MinLevel = index == 1 ? NotificationLevel.Critical : NotificationLevel.Warning;
            s.Save(c);
            ApplyPhoneSettings();
          });
        section.ShowLastRowWhen(() => s.Load(current).Enabled);
      }

      section.AddButton("Which alerts", null, "Choose…", ShowPhoneRules, describe: DescribePhoneRules);
      section.KeywordsForLastRow("rules per rule");
      section.AddToggle("When an alert clears", "Also a short note when the problem is over.",
        () => s.Recoveries, value => s.Recoveries = value);
      section.AddChoice("Summary", "Alerts, health, energy and stability tests in one message, at the time below " +
        "(weekly on Sundays).",
        new[] { "Off", "Daily", "Weekly" }, () => (int)s.Summary, index => {
          s.Summary = (SummarySchedule)index;
          section.RefreshValues();
        });
      section.KeywordsForLastRow("daily weekly report digest");
      section.AddEditor("Summary time", "This PC's local time. A PC that is off then sends it within three hours " +
        "after, or skips it.", PhoneSummaryHourPicker(s));
      section.ShowLastRowWhen(() => s.Summary != SummarySchedule.Off);
      section.KeywordsForLastRow("hour clock evening when");
      section.AddButton("Name of this PC", null, "Change", () => {
        ChangePhoneAlias();
        section.RefreshValues();
      }, describe: DescribePhoneSender);
      section.KeywordsForLastRow("alias privacy computer name");
      section.AddToggle("Include the computer's name", "Adds this PC's Windows name to every message, after the name " +
        "above. Off keeps it private.", () => s.IncludeComputerName, value => {
          s.IncludeComputerName = value;
          ApplyPhoneSettings();
        });
      section.AddButton("Send a test notification", null, "Send test", SendPhoneTest,
        describe: () => phoneTestResult ?? Tr("Sends “Test from OHM Bench” to every service that is on, or to the one you " +
          "set up last, and shows what each answered."));
      section.KeywordsForLastRow("try check message");
      section.AddInfo("Limits", () => DescribePhoneLimits());
    }

    /// <summary>The summary's hour, from a menu of the 24 hours like the night price hours on the Energy page.</summary>
    private ModernButton PhoneSummaryHourPicker(NotificationSettings s) {
      return EnergyMenuPicker(
        () => NotificationComposer.SummaryTimeText(s.SummaryHour),
        () => {
          (string, string, bool)[] hours = new (string, string, bool)[24];
          int current = s.SummaryHour;
          for (int h = 0; h < 24; h++)
            hours[h] = (NotificationComposer.SummaryTimeText(h), h.ToString(CultureInfo.InvariantCulture), h == current);
          return hours;
        },
        value => {
          if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int hour))
            s.SummaryHour = hour;
        });
    }

    private static string PhoneServiceBlurb(NotificationService service) {
      switch (service) {
        case NotificationService.Ntfy:
          return Tr("Free phone app; ntfy.sh or a server of your own. Anyone who knows the topic can read it, so pick a long, random one.");
        case NotificationService.Discord:
          return Tr("A message in a Discord channel through its webhook.");
        case NotificationService.HomeAssistant:
          return Tr("The Home Assistant companion app, or an event for your automations.");
        default:
          return Tr("A JSON POST to an address of your own, for automation tools and scripts.");
      }
    }

    private static string PhoneKeywords(NotificationService service) {
      switch (service) {
        case NotificationService.Ntfy: return Tr("ntfy push phone android ios topic");
        case NotificationService.Discord: return Tr("discord webhook chat");
        case NotificationService.HomeAssistant: return Tr("home assistant hass companion mqtt event");
        default: return Tr("webhook http post json automation n8n");
      }
    }

    private static string DescribePhoneChannel(NotificationChannel c) {
      if (c.SecretUnreadable)
        return Tr("The saved address or token was encrypted for another Windows user or PC. Enter it again.");
      string where;
      switch (c.Service) {
        case NotificationService.Ntfy: {
          string host = NotificationUrlPolicy.Describe(NotificationUrlPolicy.Check(c.Url).Uri);
          where = c.Token.Length > 0 ? TrF("{0}, topic {1}, with an access token", host, MaskTopic(c.Topic))
            : TrF("{0}, topic {1}", host, MaskTopic(c.Topic));
          break;
        }
        case NotificationService.HomeAssistant:
          where = c.HomeAssistantRoute == HomeAssistantRoute.Mqtt ? Tr("over MQTT (Integrations › MQTT)")
            : NotificationUrlPolicy.Describe(NotificationUrlPolicy.Check(c.Url).Uri) + ", notify." +
              c.HomeAssistantService.Replace("notify.", "");
          break;
        default: {
          string host = NotificationUrlPolicy.Describe(NotificationUrlPolicy.Check(c.Url).Uri);
          where = c.Token.Length > 0 ? TrF("{0}, with a token", host) : host;
          break;
        }
      }
      UrlCheck check = NotificationUrlPolicy.Check(c.Url);
      string warning = check.Warning != null && !(c.Service == NotificationService.HomeAssistant &&
        c.HomeAssistantRoute == HomeAssistantRoute.Mqtt) ? " " + Tr("Not encrypted: plain http on your network.") : "";
      return TrF("{0}. Stored encrypted for your Windows account.", where) + warning;
    }

    /// <summary>"ohm-…f3a9": enough to recognize the topic, not enough to subscribe to it.</summary>
    private static string MaskTopic(string topic) {
      if (topic.Length <= 6)
        return "…";
      return topic.Substring(0, 3) + "…" + topic.Substring(topic.Length - 3);
    }

    private string DescribePhoneRules() {
      if (phoneSettings == null)
        return "";
      HashSet<string> excluded = phoneSettings.ExcludedRules;
      int total = AlertEngine.BuiltInRules.Count + 1;
      int off = 0;
      foreach (AlertRuleInfo rule in AlertEngine.BuiltInRules)
        if (excluded.Contains(rule.Id))
          off++;
      if (excluded.Contains(AlertEngine.CustomRuleId))
        off++;
      return off == 0 ? TrF("Every alert that notifies on this PC, including your own rules. A repeat inside the " +
        "{0}-minute wait is not sent.", alerts.Cooldown.TotalMinutes.ToString("0", CultureInfo.CurrentCulture))
        : TrF("{0} of {1} kinds of alert go to the phone.", (total - off).ToString(CultureInfo.CurrentCulture),
          total.ToString(CultureInfo.CurrentCulture));
    }

    private string DescribePhoneSender() {
      if (phoneSettings == null)
        return "";
      string? sender = phoneSettings.Sender(Environment.MachineName);
      return sender == null ? Tr("None: messages do not say which PC sent them. Set a name if you have several.")
        : TrF("Messages start with “{0}: ”.", sender);
    }

    private string DescribePhoneLimits() {
      NotificationDispatcher? dispatcher = phone;
      StringBuilder b = new StringBuilder();
      b.Append(TrF("At most {0} messages in 10 minutes and {1} a day per service; the same alert once in 30 minutes. " +
        "What is held back is counted in the next message.", NotificationRateLimiter.BurstCount.ToString(CultureInfo.CurrentCulture),
        NotificationRateLimiter.DailyCount.ToString(CultureInfo.CurrentCulture)));
      if (SafeMode.IsActive)
        b.Append(' ').Append(Tr("Safe mode: nothing is sent this session."));
      if (dispatcher != null) {
        foreach (NotificationService service in NotificationSettings.Services) {
          ChannelStatus? status = dispatcher.StatusOf(service);
          if (status == null)
            continue;
          b.Append('\n').Append(NotificationSettings.Name(service)).Append(", ")
            .Append(status.TimeUtc.ToLocalTime().ToString("t", CultureInfo.CurrentCulture)).Append(": ")
            .Append(status.Message);
        }
      }
      return b.ToString();
    }

    /// <summary>For the Trust page: the channels that are on, with their hosts.</summary>
    private (string Channels, string? Last) DescribePhoneForTrust() {
      if (phoneSettings == null || SafeMode.IsActive)
        return ("", null);
      List<string> on = new List<string>();
      foreach (NotificationChannel c in phoneSettings.LoadAll()) {
        if (!c.Enabled || !c.IsConfigured)
          continue;
        string host = c.Service == NotificationService.HomeAssistant && c.HomeAssistantRoute == HomeAssistantRoute.Mqtt
          ? Tr("your MQTT broker") : NotificationUrlPolicy.Describe(NotificationUrlPolicy.Check(c.Url).Uri);
        on.Add(NotificationSettings.Name(c.Service) + " (" + host + ")");
      }
      string? last = null;
      DateTime newest = DateTime.MinValue;
      if (phone != null)
        foreach (NotificationService service in NotificationSettings.Services) {
          ChannelStatus? status = phone.StatusOf(service);
          if (status != null && status.TimeUtc > newest) {
            newest = status.TimeUtc;
            string time = status.TimeUtc.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
            last = status.Ok ? TrF("Last: {0}, delivered.", time) : TrF("Last: {0}, failed.", time);
          }
        }
      return (string.Join(", ", on), last);
    }

    // ---- dialogs ------------------------------------------------------------------

    /// <summary>Asks for a service's address and token. True when saved and complete.</summary>
    private bool ChangePhoneChannel(NotificationService service) {
      if (phoneSettings == null)
        return false;
      NotificationChannel c = phoneSettings.Load(service);
      if (service == NotificationService.HomeAssistant && c.HomeAssistantRoute == HomeAssistantRoute.Mqtt) {
        if (integrations == null || !integrations.MqttEnabled) {
          ShowSettings(SettingsCategories.Integrations, "MQTT and Home Assistant");
          return false;
        }
        return true;
      }
      string Keep = " " + Tr("Leave a secret field empty to keep the saved one.");
      (string Label, string Value)[] fields;
      string title = NotificationSettings.Name(service), subtitle;
      int[] masked;
      switch (service) {
        case NotificationService.Ntfy:
          subtitle = Tr("Install the ntfy app on your phone and subscribe to the same topic.") + Keep;
          fields = new[] { (Tr("Server"), c.Url.Length > 0 ? c.Url : NotificationSettings.DefaultNtfyServer),
            (Tr("Topic (letters, digits, - and _)"), ""), (Tr("Access token (optional)"), "") };
          masked = new[] { 1, 2 };
          break;
        case NotificationService.Discord:
          subtitle = Tr("In Discord: channel settings › Integrations › Webhooks › Copy webhook URL.") + Keep;
          fields = new[] { (Tr("Webhook address"), "") };
          masked = new[] { 0 };
          break;
        case NotificationService.HomeAssistant:
          subtitle = Tr("Your Home Assistant's address, a notify service such as mobile_app_your_phone, and a long-lived " +
            "token from your profile › Security.") + Keep;
          fields = new[] { (Tr("Address"), c.Url.Length > 0 ? c.Url : "https://homeassistant.local:8123"),
            (Tr("Notify service"), c.HomeAssistantService), (Tr("Long-lived access token"), "") };
          masked = new[] { 2 };
          break;
        default:
          subtitle = Tr("OHM Bench sends a JSON POST with kind, level, title, message and time.") + Keep;
          fields = new[] { (Tr("Address"), ""), (Tr("Bearer token (optional)"), "") };
          masked = new[] { 0, 1 };
          break;
      }
      // Secrets are never shown again; an empty field keeps them.
      using (LightingInputDialog dialog = new LightingInputDialog(uiTheme, title, subtitle, fields, Tr("Save"), values => {
        NotificationChannel test = Merge(c, service, values);
        UrlCheck check = NotificationUrlPolicy.Check(test.Url);
        if (!check.Ok)
          return check.Error;
        if (service == NotificationService.Ntfy && !NotificationPayloads.IsValidTopic(test.Topic))
          return Tr("Enter a topic of letters, digits, - and _ (up to 64).");
        if (service == NotificationService.HomeAssistant) {
          if (!NotificationPayloads.IsValidServiceName(test.HomeAssistantService))
            return Tr("The notify service is a name such as mobile_app_pixel_8.");
          if (test.Token.Length == 0)
            return Tr("Enter a long-lived access token.");
        }
        return null;
      })) {
        foreach (int index in masked)
          dialog.MaskField(index);
        if (dialog.ShowDialog(this) != DialogResult.OK)
          return false;
        NotificationChannel saved = Merge(c, service, RawValues(dialog, fields.Length));
        phoneSettings.Save(saved);
        phoneTestTarget = service;
        ApplyPhoneSettings();
        settingsPage?.RefreshValues();
        return saved.IsConfigured;
      }
    }

    private NotificationService? phoneTestTarget;

    private static string[] RawValues(LightingInputDialog dialog, int count) {
      string[] values = new string[count];
      for (int i = 0; i < count; i++)
        values[i] = dialog.RawValue(i).Trim();
      return values;
    }

    /// <summary>The channel with the dialog's values; empty secret fields keep the saved secret.</summary>
    private static NotificationChannel Merge(NotificationChannel saved, NotificationService service, string[] v) {
      NotificationChannel c = saved.Clone();
      switch (service) {
        case NotificationService.Ntfy:
          c.Url = v[0].TrimEnd('/');
          if (v[1].Length > 0)
            c.Topic = v[1];
          if (v[2].Length > 0)
            c.Token = v[2];
          break;
        case NotificationService.Discord:
          if (v[0].Length > 0)
            c.Url = v[0];
          break;
        case NotificationService.HomeAssistant:
          c.Url = v[0].TrimEnd('/');
          c.HomeAssistantService = v[1];
          if (v[2].Length > 0)
            c.Token = v[2];
          break;
        default:
          if (v[0].Length > 0)
            c.Url = v[0];
          if (v[1].Length > 0)
            c.Token = v[1];
          break;
      }
      c.SecretUnreadable = false;
      return c;
    }

    private void ChangePhoneAlias() {
      if (phoneSettings == null)
        return;
      using (LightingInputDialog dialog = new LightingInputDialog(uiTheme, Tr("Name of this PC"),
        Tr("A short name at the start of every message, such as Studio PC, so you know which PC it is about. Empty for none."),
        new[] { (Tr("Name"), phoneSettings.Alias) }, Tr("Save"),
        values => values[0].Length > NotificationSettings.MaxAliasLength
          ? TrN(NotificationSettings.MaxAliasLength, "At most {0} character.", "At most {0} characters.") : null)) {
        if (dialog.ShowDialog(this) != DialogResult.OK)
          return;
        phoneSettings.Alias = dialog.Values[0];
        ApplyPhoneSettings();
      }
    }

    private void ShowPhoneRules() {
      if (phoneSettings == null)
        return;
      using (PhoneRulesDialog dialog = new PhoneRulesDialog(uiTheme, phoneSettings))
        dialog.ShowDialog(this);
      settingsPage?.RefreshValues();
    }

    /// <summary>Sends the test message off the UI thread and shows each service's answer.</summary>
    private void SendPhoneTest() {
      NotificationDispatcher? dispatcher = phone;
      if (dispatcher == null || phoneSettings == null || phoneTesting)
        return;
      NotificationChannel? only = null;
      if (!dispatcher.AnyEnabled) {
        NotificationService? target = phoneTestTarget;
        foreach (NotificationChannel c in phoneSettings.LoadAll())
          if (c.IsConfigured && (target == null || c.Service == target))
            only ??= c;
        if (only == null) {
          phoneTestResult = Tr("Set up a service first.");
          settingsPage?.RefreshValues();
          return;
        }
      }
      if (SafeMode.IsActive) {
        phoneTestResult = Tr("Safe mode: nothing is sent this session.");
        settingsPage?.RefreshValues();
        return;
      }
      phoneTesting = true;
      phoneTestResult = Tr("Sending…");
      settingsPage?.RefreshValues();
      Task.Run(async () => {
        string result;
        try {
          result = await dispatcher.SendTestAsync(only, CancellationToken.None).ConfigureAwait(false);
        } catch (Exception ex) {
          result = TrF("The test could not be sent: {0}", ex.Message);
        }
        phoneTestResult = result;
        phoneTesting = false;
        OnPhoneStatusChanged();
      });
    }
  }
}
