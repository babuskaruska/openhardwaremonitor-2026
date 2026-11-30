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
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Diagnostics;

namespace OpenHardwareMonitor.Hardware.Notifications {

  /// <summary>What the summary reports; the application fills what it knows, the rest stays null.</summary>
  public sealed class SummaryFacts {
    /// <summary>Alerts raised in the period.</summary>
    public int AlertsRaised { get; init; }
    /// <summary>Alerts active now.</summary>
    public int AlertsActive { get; init; }
    /// <summary>The most recent alert's title in the period, if any.</summary>
    public string? LatestAlert { get; init; }
    /// <summary>A health line such as "Cooling normal for every part"; null when not known.</summary>
    public string? Health { get; init; }
    public double? EnergyKWh { get; init; }
    public double? EnergyCost { get; init; }
    public string? CurrencySymbol { get; init; }
    public double? Co2Grams { get; init; }
    /// <summary>The latest stability test in the period, such as "CPU stress test passed (30 min)".</summary>
    public string? Stability { get; init; }
  }

  /// <summary>Turns alerts and facts into phone notifications, and decides when the summary is due.</summary>
  public static class NotificationComposer {

    /// <summary>
    /// The notification for an alert, or null when it should not go to the
    /// phone: a repeat inside the alert cooldown, a recovery while
    /// recoveries are off, or a rule the user left out.
    /// </summary>
    public static PhoneNotification? FromAlert(AlertRecord record, bool recoveries, Func<string?, bool> ruleIncluded) {
      if (record == null)
        return null;
      string rule = record.RuleId == AlertEngine.CustomRuleId ? AlertEngine.CustomRuleId : record.RuleId;
      if (!ruleIncluded(rule))
        return null;
      DateTime utc = record.Time.UtcDateTime;
      string where = record.SensorIdentifier ?? record.HardwareName ?? "";
      switch (record.Kind) {
        case AlertKind.Raised:
        case AlertKind.Escalated:
          if (!record.Notify)
            return null;
          NotificationLevel level = record.Severity == DiagnosticSeverity.Critical
            ? NotificationLevel.Critical : NotificationLevel.Warning;
          return new PhoneNotification(NotificationKind.Alert, level, record.DisplayTitle, record.DisplayMessage, utc, rule,
            "alert|" + rule + "|" + (record.CustomRuleId ?? "") + "|" + where + "|" + PhoneNotification.LevelKey(level));
        case AlertKind.Recovered:
          if (!recoveries)
            return null;
          return new PhoneNotification(NotificationKind.Recovered, NotificationLevel.Info,
            record.DisplayTitle, record.DisplayMessage, utc, rule, "recovered|" + rule + "|" + (record.CustomRuleId ?? "") + "|" + where) {
            EndsKeyPrefix = "alert|" + rule + "|" + (record.CustomRuleId ?? "") + "|" + where + "|"
          };
        default:
          return null;
      }
    }

    /// <summary>"Test from OHM Bench": what the test button sends.</summary>
    public static PhoneNotification Test(DateTime utc) {
      return new PhoneNotification(NotificationKind.Test, NotificationLevel.Info, Tr("Test from OHM Bench"),
        Tr("Phone notifications work. Alerts will arrive like this."), utc, null, "test");
    }

    /// <summary>The daily or weekly summary.</summary>
    public static PhoneNotification Summary(SummarySchedule schedule, SummaryFacts f, DateTime utc) {
      CultureInfo c = CultureInfo.InvariantCulture;
      bool weekly = schedule == SummarySchedule.Weekly;
      StringBuilder b = new StringBuilder();
      if (f.AlertsRaised == 0) {
        b.Append(weekly ? Tr("No alerts this week.") : Tr("No alerts today."));
      } else {
        string format = f.LatestAlert != null
          ? (weekly ? TrNFormat(f.AlertsRaised, "1 alert this week, the latest: {1}.", "{0} alerts this week, the latest: {1}.")
            : TrNFormat(f.AlertsRaised, "1 alert today, the latest: {1}.", "{0} alerts today, the latest: {1}."))
          : (weekly ? TrNFormat(f.AlertsRaised, "1 alert this week.", "{0} alerts this week.")
            : TrNFormat(f.AlertsRaised, "1 alert today.", "{0} alerts today."));
        b.Append(string.Format(c, format, f.AlertsRaised.ToString(c), f.LatestAlert));
      }
      if (f.AlertsActive > 0)
        b.Append(' ').Append(string.Format(c, TrNFormat(f.AlertsActive, "1 is still active.", "{0} are still active."),
          f.AlertsActive.ToString(c)));
      if (!string.IsNullOrEmpty(f.Health))
        b.Append('\n').Append(f.Health);
      if (f.EnergyKWh is double kWh && kWh > 0) {
        string energy = kWh.ToString(kWh < 10 ? "0.00" : "0.0", c);
        b.Append('\n').Append(weekly ? TrF("Energy this week: {0} kWh", energy) : TrF("Energy today: {0} kWh", energy));
        if (f.EnergyCost is double cost && f.CurrencySymbol != null)
          b.Append(", ").Append(cost.ToString("0.00", c)).Append(' ').Append(f.CurrencySymbol);
        if (f.Co2Grams is double g && g > 0)
          b.Append(", ").Append(TrF("about {0} CO₂ (estimate)", Energy.Co2Format.Mass(g)));
        b.Append('.');
      }
      if (!string.IsNullOrEmpty(f.Stability))
        b.Append('\n').Append(f.Stability);
      NotificationLevel level = f.AlertsActive > 0 ? NotificationLevel.Warning : NotificationLevel.Info;
      string title = weekly ? Tr("Weekly PC summary") : Tr("Daily PC summary");
      return new PhoneNotification(NotificationKind.Summary, level, title, b.ToString(), utc, null,
        "summary|" + utc.ToString("yyyyMMddHH", c));
    }

    /// <summary>The summary time as shown in Settings, such as "19:00".</summary>
    public static string SummaryTimeText(int hour) {
      return Math.Clamp(hour, 0, 23).ToString("00", CultureInfo.InvariantCulture) + ":00";
    }

    /// <summary>
    /// Whether the summary is due: at or after the chosen local hour, daily,
    /// or weekly on Sundays; once per day (or week), and only within three
    /// hours of that time (a PC that was off does not send a stale summary
    /// when it starts the next morning). Moving the hour later on the same
    /// day does not send a second one: at least 12 hours (3½ days for the
    /// weekly one) must have passed since the last.
    /// </summary>
    public static bool SummaryDue(SummarySchedule schedule, int hour, DateTime? lastSentUtc, DateTime nowUtc, TimeZoneInfo zone) {
      if (schedule == SummarySchedule.Off)
        return false;
      hour = Math.Clamp(hour, 0, 23);
      DateTime local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone);
      DateTime slot = local.Date.AddHours(hour);
      if (schedule == SummarySchedule.Weekly) {
        int back = ((int)local.DayOfWeek - (int)DayOfWeek.Sunday + 7) % 7;
        slot = local.Date.AddDays(-back).AddHours(hour);
        if (slot > local)
          slot = slot.AddDays(-7);
      } else if (slot > local) {
        slot = slot.AddDays(-1);
      }
      if (local - slot > TimeSpan.FromHours(3))
        return false;   // only within three hours after the slot
      if (!lastSentUtc.HasValue)
        return true;
      DateTime lastLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(lastSentUtc.Value, DateTimeKind.Utc), zone);
      TimeSpan gap = schedule == SummarySchedule.Weekly ? TimeSpan.FromHours(84) : TimeSpan.FromHours(12);
      return lastLocal < slot && nowUtc - lastSentUtc.Value >= gap;
    }
  }
}
