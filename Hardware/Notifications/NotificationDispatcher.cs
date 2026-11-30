/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.Hardware.Notifications {

  /// <summary>Publishes Home Assistant event notifications on the MQTT connection; the integrations implement it.</summary>
  public interface INotificationMqttSink {
    /// <summary>Queues the event; false with a reason when MQTT is off or not connected. Must not block.</summary>
    bool TryPublish(PhoneNotification message, out string reason);
  }

  /// <summary>The last thing that happened on a channel, for the settings page and the Trust page.</summary>
  public sealed class ChannelStatus {
    public ChannelStatus(NotificationService service, DateTime timeUtc, bool ok, string message) {
      Service = service;
      TimeUtc = timeUtc;
      Ok = ok;
      Message = message;
    }

    public NotificationService Service { get; }
    public DateTime TimeUtc { get; }
    public bool Ok { get; }
    public string Message { get; }
  }

  /// <summary>
  /// Sends phone notifications from one background worker, so the sensor
  /// thread only queues (<see cref="Post"/> never waits for the network).
  /// Each message goes to every enabled channel whose level it reaches,
  /// through the <see cref="NotificationRateLimiter"/>. The queue holds at
  /// most <see cref="MaxQueue"/> messages; beyond that the oldest are
  /// dropped and counted as held back. Nothing is sent, and no thread is
  /// started, until a channel is on.
  /// </summary>
  public sealed class NotificationDispatcher : IDisposable {

    public const int MaxQueue = 32;

    private readonly INotificationSender sender;
    private readonly Func<DateTime> clock;
    private readonly ConcurrentQueue<PhoneNotification> queue = new ConcurrentQueue<PhoneNotification>();
    private readonly AutoResetEvent wake = new AutoResetEvent(false);
    private readonly CancellationTokenSource cancel = new CancellationTokenSource();
    private readonly NotificationRateLimiter limiter = new NotificationRateLimiter();
    private readonly object sync = new object();
    private readonly Dictionary<NotificationService, ChannelStatus> status =
      new Dictionary<NotificationService, ChannelStatus>();
    private volatile IReadOnlyList<NotificationChannel> channels = Array.Empty<NotificationChannel>();
    private volatile string? from;
    private Thread? worker;
    private int dropped;
    private long sentCount;

    public NotificationDispatcher(INotificationSender sender, Func<DateTime>? utcClock = null) {
      this.sender = sender ?? throw new ArgumentNullException(nameof(sender));
      clock = utcClock ?? (() => DateTime.UtcNow);
    }

    /// <summary>Home Assistant over MQTT; null when the integrations are not there.</summary>
    public INotificationMqttSink? Mqtt { get; set; }

    /// <summary>Raised on the worker after a send (or a failure); handlers must not block.</summary>
    public event EventHandler? StatusChanged;

    /// <summary>Messages delivered since start.</summary>
    public long SentCount { get { return Interlocked.Read(ref sentCount); } }

    /// <summary>Takes a copy of the channels (with their secrets) and who messages are from.</summary>
    public void Configure(IEnumerable<NotificationChannel> list, string? sender) {
      List<NotificationChannel> copy = new List<NotificationChannel>();
      foreach (NotificationChannel c in list)
        copy.Add(c.Clone());
      channels = copy.AsReadOnly();
      from = sender;
    }

    public bool AnyEnabled {
      get {
        foreach (NotificationChannel c in channels)
          if (c.Enabled && c.IsConfigured)
            return true;
        return false;
      }
    }

    /// <summary>Queues a message for the enabled channels. Any thread; returns at once.</summary>
    public void Post(PhoneNotification message) {
      if (message == null || !AnyEnabled || cancel.IsCancellationRequested)
        return;
      queue.Enqueue(message);
      while (queue.Count > MaxQueue && queue.TryDequeue(out _))
        Interlocked.Increment(ref dropped);
      EnsureWorker();
      wake.Set();
    }

    public ChannelStatus? StatusOf(NotificationService service) {
      lock (sync)
        return status.TryGetValue(service, out ChannelStatus? s) ? s : null;
    }

    public int SentToday(NotificationService service) {
      lock (sync)
        return limiter.SentToday(service, clock());
    }

    /// <summary>
    /// Sends the test message to one channel (or to every enabled one when
    /// null) now, and returns one line per channel. The channel need not be
    /// enabled yet, only filled in, so it can be tried before turning it on.
    /// </summary>
    public async Task<string> SendTestAsync(NotificationChannel? only, CancellationToken cancellation) {
      PhoneNotification test = NotificationComposer.Test(clock());
      List<NotificationChannel> targets = new List<NotificationChannel>();
      if (only != null)
        targets.Add(only.Clone());
      else
        foreach (NotificationChannel c in channels)
          if (c.Enabled)
            targets.Add(c);
      if (targets.Count == 0)
        return "Set up a service first.";
      List<string> lines = new List<string>();
      foreach (NotificationChannel c in targets) {
        SendResult result = await DeliverAsync(c, test, cancellation).ConfigureAwait(false);
        lines.Add(NotificationSettings.Name(c.Service) + ": " + result.Message);
      }
      return string.Join("\n", lines);
    }

    // ---- worker -------------------------------------------------------------------

    private void EnsureWorker() {
      lock (sync) {
        if (worker != null)
          return;
        worker = new Thread(Run) { IsBackground = true, Name = "Phone notifications" };
        worker.Start();
      }
    }

    private void Run() {
      while (!cancel.IsCancellationRequested) {
        wake.WaitOne(TimeSpan.FromSeconds(30));
        while (!cancel.IsCancellationRequested && queue.TryDequeue(out PhoneNotification? message)) {
          try {
            DispatchAsync(message!).GetAwaiter().GetResult();
          } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
            // Everything is caught: an exception on a background thread would end the application.
            ApplicationLog.Warning("Phone notification failed: " + ex.Message);
          }
        }
      }
    }

    /// <summary>Sends one message to every channel it is for. Internal for tests (no thread).</summary>
    internal async Task DispatchAsync(PhoneNotification message) {
      foreach (NotificationChannel c in channels) {
        if (!c.Enabled || !c.IsConfigured || !Wants(c, message))
          continue;
        PhoneNotification outgoing = message;
        lock (sync) {
          DateTime now = clock();
          RateDecision decision = limiter.Check(c.Service, message, now);
          if (decision != RateDecision.Send)
            continue;
          int held = limiter.TakeHeldBack(c.Service) + Interlocked.Exchange(ref dropped, 0);
          if (held > 0)
            outgoing = outgoing.WithFootnote(NotificationRateLimiter.HeldBackNote(held));
        }
        await DeliverAsync(c, outgoing, cancel.Token).ConfigureAwait(false);
      }
    }

    /// <summary>Whether a channel takes this message: its level or above; summaries and tests always.</summary>
    public static bool Wants(NotificationChannel c, PhoneNotification m) {
      if (m.Kind == NotificationKind.Summary || m.Kind == NotificationKind.Test)
        return true;
      if (m.Kind == NotificationKind.Recovered)
        return c.MinLevel <= NotificationLevel.Warning;
      return m.Level >= c.MinLevel;
    }

    private async Task<SendResult> DeliverAsync(NotificationChannel c, PhoneNotification message, CancellationToken cancellation) {
      PhoneNotification outgoing = message.WithSender(from);
      SendResult result;
      if (c.Service == NotificationService.HomeAssistant && c.HomeAssistantRoute == HomeAssistantRoute.Mqtt) {
        INotificationMqttSink? sink = Mqtt;
        if (sink == null)
          result = SendResult.Make(false, () => Tr("MQTT is not available."));
        else if (sink.TryPublish(outgoing, out string reason))
          result = new SendResult(true, reason);
        else
          result = new SendResult(false, reason);
      } else {
        NotificationRequest? request = NotificationPayloads.Build(c, outgoing, out string? problem);
        if (request == null)
          result = SendResult.Make(false, () => Tr(problem ?? "Not set up."));   // problems: NotificationPayloads.cs, display-keys
        else
          result = await sender.SendAsync(request, cancellation).ConfigureAwait(false);
      }
      if (result.Ok)
        Interlocked.Increment(ref sentCount);
      else
        ApplicationLog.Warning("Phone notification via " + NotificationSettings.Name(c.Service) + ": " + result.Message);
      lock (sync)
        status[c.Service] = new ChannelStatus(c.Service, clock(), result.Ok, result.Display);
      try {
        StatusChanged?.Invoke(this, EventArgs.Empty);
      } catch (Exception) {
        // A listener's problem must not stop sending.
      }
      return result;
    }

    public void Dispose() {
      cancel.Cancel();
      wake.Set();
      Thread? t;
      lock (sync)
        t = worker;
      if (t != null && t != Thread.CurrentThread)
        t.Join(TimeSpan.FromSeconds(1));
      (sender as IDisposable)?.Dispose();
    }
  }
}
