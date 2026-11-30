/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Notifications {

  /// <summary>What the limiter decided for one message on one channel.</summary>
  public enum RateDecision {
    Send,
    /// <summary>The same message went out inside the de-duplication window.</summary>
    Duplicate,
    /// <summary>Too many messages lately; counted and mentioned in the next one that goes out.</summary>
    Limited
  }

  /// <summary>
  /// Keeps a phone from being flooded, per channel:
  /// <list type="bullet">
  /// <item>De-duplication: the same message (its <see cref="PhoneNotification.DedupeKey"/>,
  /// which includes the level, so getting worse still goes out) is sent once
  /// per <see cref="DedupeWindow"/>.</item>
  /// <item>A burst of at most <see cref="BurstCount"/> messages per
  /// <see cref="BurstWindow"/>, and <see cref="DailyCount"/> a day.</item>
  /// <item>Held-back messages are counted; the next message that goes out
  /// says how many (<see cref="TakeHeldBack"/>).</item>
  /// </list>
  /// The summary and the test bypass the burst limit but count towards the
  /// daily one. Not thread-safe: the dispatcher's worker owns it.
  /// </summary>
  public sealed class NotificationRateLimiter {

    public static readonly TimeSpan DedupeWindow = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan BurstWindow = TimeSpan.FromMinutes(10);
    public const int BurstCount = 5;
    public const int DailyCount = 40;

    private sealed class ChannelState {
      public readonly Queue<DateTime> Sent = new Queue<DateTime>();
      public readonly Dictionary<string, DateTime> Keys = new Dictionary<string, DateTime>(StringComparer.Ordinal);
      public int HeldBack;
    }

    private readonly Dictionary<NotificationService, ChannelState> channels =
      new Dictionary<NotificationService, ChannelState>();

    private ChannelState State(NotificationService service) {
      if (!channels.TryGetValue(service, out ChannelState? state))
        channels[service] = state = new ChannelState();
      return state;
    }

    /// <summary>Decides, and records a send when the answer is <see cref="RateDecision.Send"/>.</summary>
    public RateDecision Check(NotificationService service, PhoneNotification message, DateTime nowUtc) {
      ChannelState s = State(service);
      while (s.Sent.Count > 0 && nowUtc - s.Sent.Peek() >= TimeSpan.FromDays(1))
        s.Sent.Dequeue();
      if (s.Keys.Count > 256) {
        List<string> old = new List<string>();
        foreach (KeyValuePair<string, DateTime> pair in s.Keys)
          if (nowUtc - pair.Value >= DedupeWindow)
            old.Add(pair.Key);
        foreach (string key in old)
          s.Keys.Remove(key);
      }

      bool exempt = message.Kind == NotificationKind.Test || message.Kind == NotificationKind.Summary;
      if (message.Kind != NotificationKind.Test && s.Keys.TryGetValue(message.DedupeKey, out DateTime last) &&
        nowUtc - last < DedupeWindow && nowUtc >= last)
        return RateDecision.Duplicate;

      if (s.Sent.Count >= DailyCount) {
        s.HeldBack++;
        return RateDecision.Limited;
      }
      if (!exempt) {
        int recent = 0;
        foreach (DateTime t in s.Sent)
          if (nowUtc - t < BurstWindow)
            recent++;
        if (recent >= BurstCount) {
          s.HeldBack++;
          return RateDecision.Limited;
        }
      }
      s.Sent.Enqueue(nowUtc);
      if (message.Kind != NotificationKind.Test)
        s.Keys[message.DedupeKey] = nowUtc;
      if (!string.IsNullOrEmpty(message.EndsKeyPrefix)) {
        // the recovery went out, so the alert it ends is no repeat when it returns
        List<string> ended = new List<string>();
        foreach (string key in s.Keys.Keys)
          if (key.StartsWith(message.EndsKeyPrefix!, StringComparison.Ordinal))
            ended.Add(key);
        foreach (string key in ended)
          s.Keys.Remove(key);
      }
      return RateDecision.Send;
    }

    /// <summary>How many were held back since the last message that went out; resets to 0.</summary>
    public int TakeHeldBack(NotificationService service) {
      ChannelState s = State(service);
      int count = s.HeldBack;
      s.HeldBack = 0;
      return count;
    }

    /// <summary>Messages sent on a channel in the last 24 hours.</summary>
    public int SentToday(NotificationService service, DateTime nowUtc) {
      int n = 0;
      foreach (DateTime t in State(service).Sent)
        if (nowUtc - t < TimeSpan.FromDays(1))
          n++;
      return n;
    }

    /// <summary>"2 more alerts were held back to avoid a flood."</summary>
    public static string HeldBackNote(int count) {
      if (count <= 0)
        return "";
      return (count == 1 ? "1 more alert was" : count.ToString(System.Globalization.CultureInfo.InvariantCulture) +
        " more alerts were") + " held back to avoid a flood; see Recent alerts on the PC.";
    }
  }
}
