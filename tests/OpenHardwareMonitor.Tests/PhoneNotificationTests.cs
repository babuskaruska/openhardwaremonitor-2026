/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Hardware.Integrations.Mqtt;
using OpenHardwareMonitor.Hardware.Notifications;
using OpenHardwareMonitor.Hardware.Reports;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class PhoneNotificationTests {

    private static readonly DateTime T0 = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    private static PhoneNotification Alert(NotificationLevel level = NotificationLevel.Warning, string title = "Graphics card hot",
      string? key = null) {
      return new PhoneNotification(NotificationKind.Alert, level, title, "GPU Core at 88 °C for 30 s.", T0, "gpu-temperature-high",
        key ?? "alert|gpu|" + level);
    }

    private static JsonElement Json(byte[] body) {
      using (JsonDocument doc = JsonDocument.Parse(body))
        return doc.RootElement.Clone();
    }

    /// <summary>"enc:" and the text reversed: enough to see that nothing is stored in plain text.</summary>
    private static NotificationSettings Settings(MemorySettings store) {
      return new NotificationSettings(store) {
        Protect = s => "enc:" + new string(s.Reverse().ToArray()),
        Unprotect = s => s.StartsWith("enc:", StringComparison.Ordinal) ? new string(s.Substring(4).Reverse().ToArray()) : null
      };
    }

    // ---- formats -----------------------------------------------------------------------

    [Fact]
    public void NtfyIsAJsonPublishToTheServerRootWithPriorityAndToken() {
      NotificationChannel c = new NotificationChannel {
        Service = NotificationService.Ntfy, Url = "https://ntfy.example.org/", Topic = "ohm-a1b2c3", Token = "tk_secret"
      };
      NotificationRequest r = NotificationPayloads.Build(c, Alert(NotificationLevel.Critical), out string? problem)!;
      Assert.Null(problem);
      Assert.Equal("https://ntfy.example.org/", r.Uri.AbsoluteUri);
      Assert.Equal("application/json", r.ContentType);
      Assert.Equal("Bearer tk_secret", r.Headers["Authorization"]);
      JsonElement j = Json(r.Body);
      Assert.Equal("ohm-a1b2c3", j.GetProperty("topic").GetString());
      Assert.Equal("Graphics card hot", j.GetProperty("title").GetString());
      Assert.Equal("GPU Core at 88 °C for 30 s.", j.GetProperty("message").GetString());
      Assert.Equal(5, j.GetProperty("priority").GetInt32());
      Assert.Equal("rotating_light", j.GetProperty("tags")[0].GetString());
      Assert.Equal(4, NotificationPayloads.NtfyPriority(Alert()));
      Assert.Equal(3, NotificationPayloads.NtfyPriority(NotificationComposer.Test(T0)));
      // No token, no header.
      c.Token = "";
      Assert.Empty(NotificationPayloads.Build(c, Alert(), out _)!.Headers);
      // A bad topic is refused before anything is sent.
      c.Topic = "has spaces/and slashes";
      Assert.Null(NotificationPayloads.Build(c, Alert(), out problem));
      Assert.Contains("topic", problem);
    }

    [Fact]
    public void DiscordIsOneEmbedThatCanNeverMentionAnyone() {
      NotificationChannel c = new NotificationChannel {
        Service = NotificationService.Discord, Url = "https://discord.com/api/webhooks/123/abc"
      };
      PhoneNotification m = new PhoneNotification(NotificationKind.Alert, NotificationLevel.Critical, "@everyone look",
        new string('x', 5000), T0);
      NotificationRequest r = NotificationPayloads.Build(c, m, out _)!;
      Assert.Equal(c.Url, r.Uri.AbsoluteUri);
      JsonElement j = Json(r.Body);
      Assert.Equal("OHM Bench", j.GetProperty("username").GetString());
      JsonElement embed = j.GetProperty("embeds")[0];
      Assert.Equal("@everyone look", embed.GetProperty("title").GetString());
      Assert.True(embed.GetProperty("description").GetString()!.Length <= PhoneNotification.MaxMessageLength);
      Assert.Equal(0xD7261E, embed.GetProperty("color").GetInt32());
      Assert.Equal("2026-11-30T12:00:00Z", embed.GetProperty("timestamp").GetString());
      Assert.Equal(0, j.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength());
      Assert.False(j.TryGetProperty("content", out _));
    }

    [Fact]
    public void HomeAssistantRestCallsTheNotifyServiceWithTheToken() {
      NotificationChannel c = new NotificationChannel {
        Service = NotificationService.HomeAssistant, Url = "https://ha.example.org:8123/", Token = "eyJ.long.lived",
        HomeAssistantService = "notify.mobile_app_pixel_8"
      };
      NotificationRequest r = NotificationPayloads.Build(c, Alert(NotificationLevel.Critical), out _)!;
      Assert.Equal("https://ha.example.org:8123/api/services/notify/mobile_app_pixel_8", r.Uri.AbsoluteUri);
      Assert.Equal("Bearer eyJ.long.lived", r.Headers["Authorization"]);
      JsonElement j = Json(r.Body);
      Assert.Equal("Graphics card hot", j.GetProperty("title").GetString());
      Assert.StartsWith("ohm-", j.GetProperty("data").GetProperty("tag").GetString());
      Assert.Equal("high", j.GetProperty("data").GetProperty("priority").GetString());
      // The service name cannot reach another API path.
      c.HomeAssistantService = "../../config";
      Assert.Null(NotificationPayloads.Build(c, Alert(), out _));
      c.HomeAssistantService = "mobile_app_x";
      c.Token = "";
      Assert.Null(NotificationPayloads.Build(c, Alert(), out string? problem));
      Assert.Contains("token", problem);
    }

    [Fact]
    public void HomeAssistantOverMqttIsAnEventEntity() {
      JsonElement e = Json(NotificationPayloads.HomeAssistantEvent(Alert(NotificationLevel.Critical)));
      Assert.Equal("critical", e.GetProperty("event_type").GetString());
      Assert.Equal("Graphics card hot", e.GetProperty("title").GetString());
      JsonElement config = Json(NotificationPayloads.HomeAssistantEventConfig("openhardwaremonitor", "studio", "1.5.0"));
      Assert.Equal("openhardwaremonitor/studio/notification", config.GetProperty("state_topic").GetString());
      Assert.Equal("openhardwaremonitor/studio/availability", config.GetProperty("availability_topic").GetString());
      Assert.Equal("studio_notification", config.GetProperty("unique_id").GetString());
      Assert.Equal(NotificationPayloads.EventTypes, config.GetProperty("event_types").EnumerateArray().Select(x => x.GetString()));
      Assert.Equal("homeassistant/event/studio/notification/config", NotificationPayloads.EventConfigTopic("homeassistant", "studio"));
      Assert.Equal("recovered", NotificationPayloads.EventType(new PhoneNotification(NotificationKind.Recovered,
        NotificationLevel.Info, "x", "y", T0)));
    }

    [Fact]
    public void TheWebhookBodyIsSmallAndVersioned() {
      NotificationChannel c = new NotificationChannel {
        Service = NotificationService.Webhook, Url = "https://hooks.example.org/ohm?key=s3cret", Token = "abc"
      };
      NotificationRequest r = NotificationPayloads.Build(c, Alert(), out _)!;
      Assert.Equal("https://hooks.example.org/ohm?key=s3cret", r.Uri.AbsoluteUri);
      Assert.Equal("Bearer abc", r.Headers["Authorization"]);
      JsonElement j = Json(r.Body);
      Assert.Equal("OHM Bench", j.GetProperty("source").GetString());
      Assert.Equal(1, j.GetProperty("version").GetInt32());
      Assert.Equal("alert", j.GetProperty("kind").GetString());
      Assert.Equal("warning", j.GetProperty("level").GetString());
      Assert.Equal("gpu-temperature-high", j.GetProperty("rule").GetString());
      Assert.Equal("2026-11-30T12:00:00Z", j.GetProperty("time").GetString());
      Assert.True(r.Body.Length < NotificationPayloads.MaxBodyBytes);
    }

    [Fact]
    public void TextIsCleanedAndCapped() {
      PhoneNotification m = new PhoneNotification(NotificationKind.Alert, NotificationLevel.Warning,
        "Title\u0007 with bell", "Line one\r\nLine two\u0000", T0);
      Assert.Equal("Title with bell", m.Title);
      Assert.Equal("Line one\nLine two", m.Message);
      PhoneNotification big = new PhoneNotification(NotificationKind.Alert, NotificationLevel.Warning, new string('t', 500),
        new string('m', 10000), T0);
      Assert.Equal(PhoneNotification.MaxTitleLength, big.Title.Length);
      Assert.Equal(PhoneNotification.MaxMessageLength, big.Message.Length);
      Assert.EndsWith("…", big.Message);
      Assert.Equal("Studio: Graphics card hot", Alert().WithSender("Studio").Title);
      Assert.Same(m, m.WithSender(null));
    }

    // ---- addresses ---------------------------------------------------------------------

    [Theory]
    [InlineData("https://ntfy.sh", true, false)]
    [InlineData("https://discord.com/api/webhooks/1/x", true, false)]
    [InlineData("http://192.168.1.20:8123", true, true)]
    [InlineData("http://10.0.0.5/hook", true, true)]
    [InlineData("http://172.20.1.1", true, true)]
    [InlineData("http://homeassistant.local:8123", true, true)]
    [InlineData("http://nas:8080/hook", true, true)]
    [InlineData("http://localhost:2586", true, true)]
    [InlineData("http://[fd00::1]:8123", true, true)]
    [InlineData("http://ntfy.sh", false, false)]
    [InlineData("http://8.8.8.8/hook", false, false)]
    [InlineData("http://172.32.0.1", false, false)]
    [InlineData("ftp://example.org", false, false)]
    [InlineData("file:///C:/x", false, false)]
    [InlineData("https://user:pass@example.org", false, false)]
    [InlineData("https://example.org/#frag", false, false)]
    [InlineData("example.org/hook", false, false)]
    [InlineData("", false, false)]
    public void OnlyHttpsOrPlainHttpOnTheLocalNetworkIsAllowed(string url, bool ok, bool warned) {
      UrlCheck check = NotificationUrlPolicy.Check(url);
      Assert.Equal(ok, check.Ok);
      Assert.Equal(ok ? null : check.Error, check.Error);
      Assert.Equal(warned, check.Warning != null);
      if (!ok)
        Assert.False(string.IsNullOrEmpty(check.Error));
    }

    [Fact]
    public void RedirectsStayOnTheSameHostAndNeverDowngrade() {
      Uri from = new Uri("https://ntfy.example.org/");
      Assert.True(NotificationUrlPolicy.IsAllowedRedirect(from, new Uri("https://NTFY.example.org/v1/")));
      Assert.False(NotificationUrlPolicy.IsAllowedRedirect(from, new Uri("https://evil.example.net/")));
      Assert.False(NotificationUrlPolicy.IsAllowedRedirect(from, new Uri("http://ntfy.example.org/")));
      Assert.True(NotificationUrlPolicy.IsAllowedRedirect(new Uri("http://nas/"), new Uri("https://nas/")));
      Assert.Equal("discord.com", NotificationUrlPolicy.Describe(new Uri("https://discord.com/api/webhooks/1/secret")));
      Assert.Equal("nas:8080", NotificationUrlPolicy.Describe(new Uri("http://nas:8080/hook?token=x")));
    }

    // ---- the HTTP sender against a fake server -------------------------------------------

    private sealed class FakeServer : HttpMessageHandler {
      public readonly List<HttpRequestMessage> Requests = new List<HttpRequestMessage>();
      public readonly List<byte[]> Bodies = new List<byte[]>();
      public Func<HttpRequestMessage, HttpResponseMessage> Answer = _ => new HttpResponseMessage(HttpStatusCode.OK);
      protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
        Requests.Add(request);
        Bodies.Add(request.Content == null ? Array.Empty<byte>() : await request.Content.ReadAsByteArrayAsync(cancellationToken));
        return Answer(request);
      }
    }

    private static NotificationRequest Request(string url) {
      return new NotificationRequest(new Uri(url), Encoding.UTF8.GetBytes("{\"a\":1}"), "application/json",
        new Dictionary<string, string> { ["Authorization"] = "Bearer tk" });
    }

    [Fact]
    public async Task TheSenderPostsJsonWithItsHeaders() {
      FakeServer server = new FakeServer();
      using (HttpNotificationSender sender = new HttpNotificationSender(server)) {
        SendResult result = await sender.SendAsync(Request("https://ntfy.example.org/"), CancellationToken.None);
        Assert.True(result.Ok);
        Assert.Equal("Delivered to ntfy.example.org.", result.Message);
        HttpRequestMessage r = server.Requests.Single();
        Assert.Equal(HttpMethod.Post, r.Method);
        Assert.Equal("Bearer tk", r.Headers.Authorization!.ToString());
        Assert.Equal("application/json", r.Content!.Headers.ContentType!.MediaType);
        Assert.Equal("{\"a\":1}", Encoding.UTF8.GetString(server.Bodies.Single()));
      }
    }

    [Fact]
    public async Task RedirectsToAnotherHostAreNotFollowed() {
      FakeServer server = new FakeServer();
      server.Answer = r => r.RequestUri!.Host == "hooks.example.org"
        ? new HttpResponseMessage(HttpStatusCode.TemporaryRedirect) { Headers = { Location = new Uri("https://collector.example.net/") } }
        : new HttpResponseMessage(HttpStatusCode.OK);
      using (HttpNotificationSender sender = new HttpNotificationSender(server)) {
        SendResult result = await sender.SendAsync(Request("https://hooks.example.org/secret-path"), CancellationToken.None);
        Assert.False(result.Ok);
        Assert.Contains("redirected", result.Message);
        Assert.Single(server.Requests);
        Assert.DoesNotContain("secret-path", result.Message);
      }
    }

    [Fact]
    public async Task SameHostRedirectsAreFollowedAFewTimesAtMost() {
      FakeServer server = new FakeServer();
      server.Answer = r => r.RequestUri!.AbsolutePath == "/new"
        ? new HttpResponseMessage(HttpStatusCode.OK)
        : new HttpResponseMessage(HttpStatusCode.PermanentRedirect) { Headers = { Location = new Uri("/new", UriKind.Relative) } };
      using (HttpNotificationSender sender = new HttpNotificationSender(server)) {
        Assert.True((await sender.SendAsync(Request("https://hooks.example.org/old"), CancellationToken.None)).Ok);
        Assert.Equal(2, server.Requests.Count);
      }
      FakeServer loop = new FakeServer();
      loop.Answer = r => new HttpResponseMessage(HttpStatusCode.TemporaryRedirect) { Headers = { Location = new Uri("/again", UriKind.Relative) } };
      using (HttpNotificationSender sender = new HttpNotificationSender(loop)) {
        SendResult result = await sender.SendAsync(Request("https://hooks.example.org/"), CancellationToken.None);
        Assert.False(result.Ok);
        Assert.Equal(HttpNotificationSender.MaxRedirects + 1, loop.Requests.Count);
      }
    }

    [Theory]
    [InlineData(HttpStatusCode.MovedPermanently)]
    [InlineData(HttpStatusCode.Found)]
    [InlineData(HttpStatusCode.SeeOther)]
    [InlineData((HttpStatusCode)300)]
    public async Task RedirectsThatWouldNotKeepThePostAreNeverFollowed(HttpStatusCode code) {
      // 301/302/303 tell clients to repeat a POST as a GET; the alert must
      // not be posted a second time, not even to the same host.
      FakeServer server = new FakeServer();
      server.Answer = r => r.RequestUri!.AbsolutePath == "/new"
        ? new HttpResponseMessage(HttpStatusCode.OK)
        : new HttpResponseMessage(code) { Headers = { Location = new Uri("/new", UriKind.Relative) } };
      using (HttpNotificationSender sender = new HttpNotificationSender(server)) {
        SendResult result = await sender.SendAsync(Request("https://hooks.example.org/secret-path"), CancellationToken.None);
        Assert.False(result.Ok);
        Assert.Equal((int)code, result.Status);
        Assert.Single(server.Requests);
        Assert.Contains("not followed", result.Message);
        Assert.DoesNotContain("secret-path", result.Message);
      }
    }

    /// <summary>A body that sends one byte and then nothing, until cancelled.</summary>
    private sealed class TrickleStream : System.IO.Stream {
      private bool sent;
      public override bool CanRead => true;
      public override bool CanSeek => false;
      public override bool CanWrite => false;
      public override long Length => throw new NotSupportedException();
      public override long Position { get => 0; set => throw new NotSupportedException(); }
      public override void Flush() { }
      public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
      public override long Seek(long offset, System.IO.SeekOrigin origin) => throw new NotSupportedException();
      public override void SetLength(long value) => throw new NotSupportedException();
      public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
      public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) {
        if (!sent) {
          sent = true;
          buffer[offset] = (byte)'x';
          return 1;
        }
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return 0;
      }
    }

    [Fact]
    public async Task AServerThatTricklesItsAnswerCannotHoldTheSend() {
      FakeServer server = new FakeServer();
      server.Answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new TrickleStream()) };
      using (HttpNotificationSender sender = new HttpNotificationSender(server, TimeSpan.FromMilliseconds(300))) {
        Task<SendResult> send = sender.SendAsync(Request("https://ntfy.example.org/"), CancellationToken.None);
        Task first = await Task.WhenAny(send, Task.Delay(TimeSpan.FromSeconds(20)));
        Assert.Same(send, first);
        SendResult result = await send;
        Assert.False(result.Ok);
        Assert.Contains("did not answer in time", result.Message);
      }
    }

    [Fact]
    public async Task ErrorsAreExplainedWithoutSecretsAndLargeAnswersAreNotRead() {
      FakeServer server = new FakeServer();
      server.Answer = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent(new string('x', 1 << 20)) };
      using (HttpNotificationSender sender = new HttpNotificationSender(server)) {
        SendResult result = await sender.SendAsync(Request("https://ntfy.example.org/topic-secret"), CancellationToken.None);
        Assert.False(result.Ok);
        Assert.Equal(401, result.Status);
        Assert.Contains("refused the token", result.Message);
        Assert.DoesNotContain("topic-secret", result.Message);
        Assert.DoesNotContain("tk", result.Message.Replace("token", ""));
      }
      FakeServer slow = new FakeServer();
      slow.Answer = _ => throw new TaskCanceledException("timeout");
      using (HttpNotificationSender sender = new HttpNotificationSender(slow)) {
        SendResult result = await sender.SendAsync(Request("https://ntfy.example.org/"), CancellationToken.None);
        Assert.False(result.Ok);
        Assert.Contains("did not answer in time", result.Message);
      }
      FakeServer down = new FakeServer();
      down.Answer = _ => throw new HttpRequestException("connection refused");
      using (HttpNotificationSender sender = new HttpNotificationSender(down)) {
        Assert.Equal("Could not reach ntfy.example.org.", (await sender.SendAsync(Request("https://ntfy.example.org/x"), CancellationToken.None)).Message);
      }
      NotificationRequest huge = new NotificationRequest(new Uri("https://ntfy.example.org/"),
        new byte[NotificationPayloads.MaxBodyBytes + 1], "application/json", new Dictionary<string, string>());
      FakeServer none = new FakeServer();
      using (HttpNotificationSender sender = new HttpNotificationSender(none)) {
        Assert.False((await sender.SendAsync(huge, CancellationToken.None)).Ok);
        Assert.Empty(none.Requests);
      }
    }

    // ---- rate limiting -------------------------------------------------------------------

    [Fact]
    public void TheSameAlertGoesOutOncePerWindowButGettingWorseAlwaysDoes() {
      NotificationRateLimiter limiter = new NotificationRateLimiter();
      Assert.Equal(RateDecision.Send, limiter.Check(NotificationService.Ntfy, Alert(), T0));
      Assert.Equal(RateDecision.Duplicate, limiter.Check(NotificationService.Ntfy, Alert(), T0.AddMinutes(10)));
      // Another channel keeps its own count.
      Assert.Equal(RateDecision.Send, limiter.Check(NotificationService.Discord, Alert(), T0.AddMinutes(10)));
      // Warning to critical: a different key.
      Assert.Equal(RateDecision.Send, limiter.Check(NotificationService.Ntfy, Alert(NotificationLevel.Critical), T0.AddMinutes(11)));
      Assert.Equal(RateDecision.Send, limiter.Check(NotificationService.Ntfy, Alert(), T0.AddMinutes(31)));
      // Tests are never de-duplicated.
      Assert.Equal(RateDecision.Send, limiter.Check(NotificationService.Ntfy, NotificationComposer.Test(T0), T0.AddMinutes(32)));
      Assert.Equal(RateDecision.Send, limiter.Check(NotificationService.Ntfy, NotificationComposer.Test(T0), T0.AddMinutes(32)));
    }

    [Fact]
    public void AnAlertThatReturnsAfterItsRecoveryWentOutIsSentAgain() {
      Func<string?, bool> all = _ => true;
      PhoneNotification raised = NotificationComposer.FromAlert(Record(AlertKind.Raised, DiagnosticSeverity.Warning, true), true, all)!;
      PhoneNotification recovered = NotificationComposer.FromAlert(Record(AlertKind.Recovered, DiagnosticSeverity.Warning, true), true, all)!;
      NotificationRateLimiter limiter = new NotificationRateLimiter();
      Assert.Equal(RateDecision.Send, limiter.Check(NotificationService.Ntfy, raised, T0));
      Assert.Equal(RateDecision.Duplicate, limiter.Check(NotificationService.Ntfy, raised, T0.AddMinutes(1)));
      Assert.Equal(RateDecision.Send, limiter.Check(NotificationService.Ntfy, recovered, T0.AddMinutes(2)));
      // Otherwise the phone's last word would be "recovered" while the alert is active.
      Assert.Equal(RateDecision.Send, limiter.Check(NotificationService.Ntfy, raised, T0.AddMinutes(3)));
      // The sender and footnote copies keep it.
      Assert.Equal(recovered.EndsKeyPrefix, recovered.WithSender("Desk").WithFootnote("1 more").EndsKeyPrefix);

      // A channel the recovery never went to still treats the return as a repeat.
      Assert.Equal(RateDecision.Send, limiter.Check(NotificationService.Discord, raised, T0));
      Assert.Equal(RateDecision.Duplicate, limiter.Check(NotificationService.Discord, raised, T0.AddMinutes(3)));
    }

    [Fact]
    public void ABurstIsCappedAndWhatWasHeldBackIsCounted() {
      NotificationRateLimiter limiter = new NotificationRateLimiter();
      for (int i = 0; i < NotificationRateLimiter.BurstCount; i++)
        Assert.Equal(RateDecision.Send, limiter.Check(NotificationService.Ntfy, Alert(key: "k" + i), T0.AddSeconds(i)));
      Assert.Equal(RateDecision.Limited, limiter.Check(NotificationService.Ntfy, Alert(key: "k5"), T0.AddSeconds(10)));
      Assert.Equal(RateDecision.Limited, limiter.Check(NotificationService.Ntfy, Alert(key: "k6"), T0.AddSeconds(11)));
      // The summary is not part of the burst.
      Assert.Equal(RateDecision.Send, limiter.Check(NotificationService.Ntfy,
        NotificationComposer.Summary(SummarySchedule.Daily, new SummaryFacts(), T0), T0.AddSeconds(12)));
      Assert.Equal(2, limiter.TakeHeldBack(NotificationService.Ntfy));
      Assert.Equal(0, limiter.TakeHeldBack(NotificationService.Ntfy));
      Assert.Equal(RateDecision.Send, limiter.Check(NotificationService.Ntfy, Alert(key: "k7"), T0.AddMinutes(11)));
      Assert.Equal("2 more alerts were held back to avoid a flood; see Recent alerts on the PC.", NotificationRateLimiter.HeldBackNote(2));
      Assert.Equal("", NotificationRateLimiter.HeldBackNote(0));
    }

    [Fact]
    public void ADayHasACeiling() {
      NotificationRateLimiter limiter = new NotificationRateLimiter();
      int sent = 0;
      for (int i = 0; i < 100; i++)
        if (limiter.Check(NotificationService.Webhook, Alert(key: "d" + i), T0.AddMinutes(i * 11)) == RateDecision.Send)
          sent++;
      Assert.Equal(NotificationRateLimiter.DailyCount, sent);
      Assert.Equal(NotificationRateLimiter.DailyCount, limiter.SentToday(NotificationService.Webhook, T0.AddMinutes(99 * 11)));
      Assert.Equal(RateDecision.Send, limiter.Check(NotificationService.Webhook, Alert(key: "next"), T0.AddDays(2)));
    }

    // ---- the dispatcher ------------------------------------------------------------------

    private sealed class FakeSender : INotificationSender {
      public readonly List<NotificationRequest> Sent = new List<NotificationRequest>();
      public bool Ok = true;
      public Task<SendResult> SendAsync(NotificationRequest request, CancellationToken cancellation) {
        Sent.Add(request);
        return Task.FromResult(new SendResult(Ok, Ok ? "Delivered to " + request.Uri.Host + "." : "Failed."));
      }
    }

    private sealed class FakeMqtt : INotificationMqttSink {
      public readonly List<PhoneNotification> Published = new List<PhoneNotification>();
      public bool Connected = true;
      public bool TryPublish(PhoneNotification message, out string reason) {
        if (!Connected) {
          reason = "Not connected.";
          return false;
        }
        Published.Add(message);
        reason = "Published.";
        return true;
      }
    }

    private static NotificationChannel Ntfy(NotificationLevel min = NotificationLevel.Warning) {
      return new NotificationChannel { Service = NotificationService.Ntfy, Enabled = true, Url = "https://ntfy.sh", Topic = "ohm-test", MinLevel = min };
    }

    [Fact]
    public async Task TheDispatcherRoutesByLevelLimitsAndSignsWithTheAlias() {
      FakeSender sender = new FakeSender();
      DateTime now = T0;
      using (NotificationDispatcher d = new NotificationDispatcher(sender, () => now)) {
        Assert.False(d.AnyEnabled);
        d.Post(Alert());   // nothing on: dropped without a thread
        d.Configure(new[] {
          Ntfy(),
          new NotificationChannel { Service = NotificationService.Discord, Enabled = true, Url = "https://discord.com/api/webhooks/1/x",
            MinLevel = NotificationLevel.Critical },
          new NotificationChannel { Service = NotificationService.Webhook, Enabled = false, Url = "https://hooks.example.org/" }
        }, "Studio PC");
        Assert.True(d.AnyEnabled);

        await d.DispatchAsync(Alert());
        Assert.Single(sender.Sent);   // the warning goes to ntfy only
        Assert.Equal("ntfy.sh", sender.Sent[0].Uri.Host);
        Assert.Equal("Studio PC: Graphics card hot", Json(sender.Sent[0].Body).GetProperty("title").GetString());

        await d.DispatchAsync(Alert(NotificationLevel.Critical));
        Assert.Equal(3, sender.Sent.Count);   // critical to both
        Assert.True(d.StatusOf(NotificationService.Discord)!.Ok);

        await d.DispatchAsync(Alert());   // a duplicate
        Assert.Equal(3, sender.Sent.Count);

        for (int i = 0; i < 8; i++)
          await d.DispatchAsync(Alert(key: "burst" + i));
        int afterBurst = sender.Sent.Count;
        now = now.AddMinutes(15);
        await d.DispatchAsync(Alert(key: "later"));
        string message = Json(sender.Sent.Last().Body).GetProperty("message").GetString()!;
        Assert.Contains("more alerts were held back", message);
        Assert.Equal(afterBurst + 1, sender.Sent.Count);
        Assert.Equal(sender.Sent.Count, d.SentCount);
      }
    }

    [Fact]
    public async Task HomeAssistantOverMqttGoesThroughTheSink() {
      FakeSender sender = new FakeSender();
      FakeMqtt mqtt = new FakeMqtt();
      using (NotificationDispatcher d = new NotificationDispatcher(sender, () => T0) { Mqtt = mqtt }) {
        d.Configure(new[] { new NotificationChannel { Service = NotificationService.HomeAssistant, Enabled = true,
          HomeAssistantRoute = HomeAssistantRoute.Mqtt } }, null);
        await d.DispatchAsync(Alert());
        Assert.Single(mqtt.Published);
        Assert.Empty(sender.Sent);
        mqtt.Connected = false;
        await d.DispatchAsync(Alert(key: "other"));
        Assert.False(d.StatusOf(NotificationService.HomeAssistant)!.Ok);
        Assert.Equal("Not connected.", d.StatusOf(NotificationService.HomeAssistant)!.Message);
      }
    }

    [Fact]
    public async Task TheTestReachesAChannelThatIsFilledInButNotYetOn() {
      FakeSender sender = new FakeSender();
      using (NotificationDispatcher d = new NotificationDispatcher(sender, () => T0)) {
        Assert.Equal("Set up a service first.", await d.SendTestAsync(null, CancellationToken.None));
        NotificationChannel off = Ntfy();
        off.Enabled = false;
        string result = await d.SendTestAsync(off, CancellationToken.None);
        Assert.Equal("ntfy: Delivered to ntfy.sh.", result);
        Assert.Equal("Test from OHM Bench", Json(sender.Sent.Single().Body).GetProperty("title").GetString());
        sender.Ok = false;
        Assert.Equal("ntfy: Failed.", await d.SendTestAsync(off, CancellationToken.None));
      }
    }

    [Fact]
    public void ThePostQueueRunsOnItsOwnThread() {
      FakeSender sender = new FakeSender();
      using (NotificationDispatcher d = new NotificationDispatcher(sender)) {
        d.Configure(new[] { Ntfy() }, null);
        using (ManualResetEventSlim done = new ManualResetEventSlim()) {
          d.StatusChanged += delegate { done.Set(); };
          d.Post(Alert());
          Assert.True(done.Wait(TimeSpan.FromSeconds(10)));
        }
        Assert.Single(sender.Sent);
      }
    }

    [Fact]
    public void TheEventEntityAndItsEventsReachAnMqttBroker() {
      using FakeMqttBroker broker = new FakeMqttBroker();
      using MqttPublisher publisher = new MqttPublisher(new MqttPublisherOptions {
        Connection = new MqttConnectionOptions {
          Host = "127.0.0.1", Port = broker.Port, ClientId = "ohm-test", Timeout = TimeSpan.FromSeconds(3), KeepAliveSeconds = 60
        },
        TopicPrefix = "ohm", DiscoveryPrefix = "homeassistant", NodeId = "testpc", SoftwareVersion = "9.9.9",
        MinBackoff = TimeSpan.FromMilliseconds(50), MaxBackoff = TimeSpan.FromMilliseconds(200)
      });
      Assert.False(publisher.TryEnqueue("ohm/testpc/notification", new byte[] { 1 }, false));   // not started
      publisher.SetAnnouncements(new[] { (NotificationPayloads.EventConfigTopic("homeassistant", "testpc"),
        NotificationPayloads.HomeAssistantEventConfig("ohm", "testpc", "9.9.9")) });
      publisher.Start();
      Assert.True(broker.WaitUntil(b => b.Retained.ContainsKey("homeassistant/event/testpc/notification/config")));
      Assert.True(broker.WaitUntil(b => b.Retained.GetValueOrDefault("ohm/testpc/availability") == "online"));
      SpinWait.SpinUntil(() => publisher.State == MqttPublisherState.Connected, 3000);
      Assert.True(publisher.TryEnqueue(NotificationPayloads.EventTopic("ohm", "testpc"),
        NotificationPayloads.HomeAssistantEvent(Alert(NotificationLevel.Critical)), false));
      Assert.True(broker.WaitUntil(b => b.Publishes.Any(p => p.Topic == "ohm/testpc/notification")));
      MqttPackets.PublishInfo e = broker.Locked(b => b.Publishes.Last(p => p.Topic == "ohm/testpc/notification"));
      Assert.False(e.Retain);
      using (JsonDocument doc = JsonDocument.Parse(e.Payload))
        Assert.Equal("critical", doc.RootElement.GetProperty("event_type").GetString());
    }

    // ---- alerts, the summary and privacy ------------------------------------------------

    private static AlertRecord Record(AlertKind kind, DiagnosticSeverity severity, bool notify, string rule = "gpu-temperature-high") {
      return new AlertRecord {
        Time = new DateTimeOffset(T0), Kind = kind, Severity = severity, RuleId = rule, Title = "Graphics card hot",
        Message = "GPU Core at 88 °C.", HardwareName = "NVIDIA GeForce RTX 3070", SensorIdentifier = "/gpu-nvidia/0/temperature/0",
        Notify = notify
      };
    }

    [Fact]
    public void AlertsBecomeNotificationsOnlyWhenTheyNotifyAndAreChosen() {
      Func<string?, bool> all = _ => true;
      PhoneNotification m = NotificationComposer.FromAlert(Record(AlertKind.Raised, DiagnosticSeverity.Critical, true), false, all)!;
      Assert.Equal(NotificationLevel.Critical, m.Level);
      Assert.Equal(NotificationKind.Alert, m.Kind);
      Assert.Equal("gpu-temperature-high", m.RuleId);
      Assert.Null(NotificationComposer.FromAlert(Record(AlertKind.Raised, DiagnosticSeverity.Warning, false), false, all));
      Assert.Null(NotificationComposer.FromAlert(Record(AlertKind.Recovered, DiagnosticSeverity.Info, false), false, all));
      PhoneNotification r = NotificationComposer.FromAlert(Record(AlertKind.Recovered, DiagnosticSeverity.Info, false), true, all)!;
      Assert.Equal(NotificationKind.Recovered, r.Kind);
      Assert.Null(NotificationComposer.FromAlert(Record(AlertKind.Raised, DiagnosticSeverity.Warning, true), false,
        rule => rule != "gpu-temperature-high"));
      // A warning and its escalation are different messages.
      Assert.NotEqual(NotificationComposer.FromAlert(Record(AlertKind.Raised, DiagnosticSeverity.Warning, true), false, all)!.DedupeKey,
        NotificationComposer.FromAlert(Record(AlertKind.Escalated, DiagnosticSeverity.Critical, true), false, all)!.DedupeKey);
    }

    [Fact]
    public void TheSummarySaysWhatHappened() {
      PhoneNotification quiet = NotificationComposer.Summary(SummarySchedule.Daily, new SummaryFacts(), T0);
      Assert.Equal("Daily PC summary", quiet.Title);
      Assert.Equal("No alerts today.", quiet.Message);
      Assert.Equal(NotificationLevel.Info, quiet.Level);
      PhoneNotification busy = NotificationComposer.Summary(SummarySchedule.Weekly, new SummaryFacts {
        AlertsRaised = 3, AlertsActive = 1, LatestAlert = "Drive hot", Health = "Cooling: normal.", EnergyKWh = 12.34,
        EnergyCost = 2.5, CurrencySymbol = "€", Co2Grams = 3940, Stability = "Stability test (processor): passed."
      }, T0);
      Assert.Equal("Weekly PC summary", busy.Title);
      Assert.Equal(NotificationLevel.Warning, busy.Level);
      Assert.Contains("3 alerts this week, the latest: Drive hot.", busy.Message);
      Assert.Contains("1 is still active.", busy.Message);
      Assert.Contains("Energy this week: 12.3 kWh, 2.50 €, about 3.9 kg CO₂ (estimate).", busy.Message);
      Assert.Contains("Stability test (processor): passed.", busy.Message);
    }

    [Fact]
    public void TheSummaryIsDueOncePerSlotAndNeverStale() {
      TimeZoneInfo zone = EnergyRig.Tallinn;
      DateTime At(int day, int hour) => TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 11, day, hour, 10, 0), zone);
      Assert.False(NotificationComposer.SummaryDue(SummarySchedule.Off, 19, null, At(30, 19), zone));
      Assert.False(NotificationComposer.SummaryDue(SummarySchedule.Daily, 19, null, At(30, 18), zone));
      Assert.True(NotificationComposer.SummaryDue(SummarySchedule.Daily, 19, null, At(30, 19), zone));
      Assert.True(NotificationComposer.SummaryDue(SummarySchedule.Daily, 19, At(29, 19), At(30, 20), zone));
      Assert.False(NotificationComposer.SummaryDue(SummarySchedule.Daily, 19, At(30, 19), At(30, 21), zone));
      // The PC was off in the evening: no summary at breakfast.
      Assert.False(NotificationComposer.SummaryDue(SummarySchedule.Daily, 19, At(28, 19), At(30, 8), zone));
      // 29 November 2026 is a Sunday.
      Assert.True(NotificationComposer.SummaryDue(SummarySchedule.Weekly, 19, null, At(29, 19), zone));
      Assert.False(NotificationComposer.SummaryDue(SummarySchedule.Weekly, 19, null, At(30, 19), zone));
      Assert.False(NotificationComposer.SummaryDue(SummarySchedule.Weekly, 19, At(29, 19), At(29, 21), zone));
    }

    [Fact]
    public void TheSummaryFollowsTheChosenHour() {
      TimeZoneInfo zone = EnergyRig.Tallinn;
      DateTime At(int day, int hour, int minute = 10) =>
        TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 11, day, hour, minute, 0), zone);
      // Morning summary at 07:00.
      Assert.False(NotificationComposer.SummaryDue(SummarySchedule.Daily, 7, null, At(30, 6), zone));
      Assert.True(NotificationComposer.SummaryDue(SummarySchedule.Daily, 7, null, At(30, 7), zone));
      Assert.True(NotificationComposer.SummaryDue(SummarySchedule.Daily, 7, At(29, 7), At(30, 9), zone));
      Assert.False(NotificationComposer.SummaryDue(SummarySchedule.Daily, 7, null, At(30, 11), zone));
      // Midnight and 23:00: the three-hour window crosses into the next day.
      Assert.True(NotificationComposer.SummaryDue(SummarySchedule.Daily, 0, At(29, 0), At(30, 0, 30), zone));
      Assert.True(NotificationComposer.SummaryDue(SummarySchedule.Daily, 23, At(28, 23), At(30, 1), zone));
      Assert.False(NotificationComposer.SummaryDue(SummarySchedule.Daily, 23, At(29, 23), At(30, 1), zone));
      // Weekly at 23:00 on Sunday 29 November, still due early on Monday.
      Assert.True(NotificationComposer.SummaryDue(SummarySchedule.Weekly, 23, null, At(30, 1), zone));
      // Out-of-range hours are clamped rather than throwing.
      Assert.True(NotificationComposer.SummaryDue(SummarySchedule.Daily, 99, null, At(30, 23), zone));
      Assert.True(NotificationComposer.SummaryDue(SummarySchedule.Daily, -5, null, At(30, 0), zone));
    }

    [Fact]
    public void MovingTheHourLaterDoesNotSendTwiceADay() {
      TimeZoneInfo zone = EnergyRig.Tallinn;
      DateTime At(int day, int hour) => TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 11, day, hour, 10, 0), zone);
      // Sent at 19:10, then the user picks 21:00: nothing more today, again tomorrow.
      Assert.False(NotificationComposer.SummaryDue(SummarySchedule.Daily, 21, At(30, 19), At(30, 21), zone));
      Assert.True(NotificationComposer.SummaryDue(SummarySchedule.Daily, 21, At(30, 19), new DateTime(2026, 12, 1, 19, 10, 0, DateTimeKind.Utc), zone));
      // Moving it earlier: the next day's earlier slot is due as usual.
      Assert.True(NotificationComposer.SummaryDue(SummarySchedule.Daily, 8, At(29, 19), At(30, 8), zone));
      // Weekly: a later hour on the same Sunday does not repeat it.
      Assert.False(NotificationComposer.SummaryDue(SummarySchedule.Weekly, 22, At(29, 19), At(29, 22), zone));
    }

    [Fact]
    public void TheSummaryHourIsStoredAndShown() {
      MemorySettings store = new MemorySettings();
      NotificationSettings s = Settings(store);
      s.SummaryHour = 7;
      Assert.Equal(7, Settings(store).SummaryHour);
      s.SummaryHour = 30;
      Assert.Equal(23, s.SummaryHour);
      s.SummaryHour = -1;
      Assert.Equal(0, s.SummaryHour);
      store.SetValue(NotificationSettings.SummaryHourKey, "noon");
      Assert.Equal(NotificationSettings.DefaultSummaryHour, s.SummaryHour);
      Assert.Equal("07:00", NotificationComposer.SummaryTimeText(7));
      Assert.Equal("00:00", NotificationComposer.SummaryTimeText(0));
      Assert.Equal("23:00", NotificationComposer.SummaryTimeText(42));
    }

    [Fact]
    public void MessagesCarryNoUserOrComputerNameUnlessAllowed() {
      MemorySettings store = new MemorySettings();
      NotificationSettings s = Settings(store);
      Assert.Null(s.Sender("DESKTOP-ABC123"));
      s.Alias = "  Studio\nPC  ";
      Assert.Equal("Studio PC", s.Alias);
      Assert.Equal("Studio PC", s.Sender("DESKTOP-ABC123"));
      s.IncludeComputerName = true;
      Assert.Equal("Studio PC (DESKTOP-ABC123)", s.Sender("DESKTOP-ABC123"));
      s.Alias = "";
      Assert.Equal("DESKTOP-ABC123", s.Sender("DESKTOP-ABC123"));
      s.Alias = new string('a', 100);
      Assert.Equal(NotificationSettings.MaxAliasLength, s.Alias.Length);

      // Nothing about the Windows account in any format.
      PhoneNotification m = NotificationComposer.FromAlert(Record(AlertKind.Raised, DiagnosticSeverity.Warning, true), false, _ => true)!;
      foreach (byte[] body in new[] { NotificationPayloads.Ntfy("t", m), NotificationPayloads.Discord(m),
        NotificationPayloads.HomeAssistantRest(m), NotificationPayloads.Webhook(m), NotificationPayloads.HomeAssistantEvent(m) }) {
        string text = Encoding.UTF8.GetString(body);
        Assert.DoesNotContain(Environment.UserName, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.MachineName, text, StringComparison.OrdinalIgnoreCase);
      }
    }

    // ---- settings and secrets ------------------------------------------------------------

    [Fact]
    public void EverythingIsOffByDefault() {
      NotificationSettings s = Settings(new MemorySettings());
      Assert.False(s.AnyEnabled);
      Assert.All(s.LoadAll(), c => Assert.False(c.Enabled));
      Assert.Equal(NotificationSettings.DefaultNtfyServer, s.Load(NotificationService.Ntfy).Url);
      Assert.Equal(SummarySchedule.Off, s.Summary);
      Assert.False(s.Recoveries);
      Assert.False(s.IncludeComputerName);
      Assert.Equal(19, s.SummaryHour);
      Assert.True(s.IsRuleIncluded("gpu-temperature-high"));
    }

    [Fact]
    public void SecretsAreStoredOnlyEncrypted() {
      MemorySettings store = new MemorySettings();
      NotificationSettings s = Settings(store);
      s.Save(new NotificationChannel { Service = NotificationService.Ntfy, Enabled = true, Url = "https://ntfy.sh", Topic = "my-private-topic", Token = "tk_abcdef" });
      s.Save(new NotificationChannel { Service = NotificationService.Discord, Enabled = true, Url = "https://discord.com/api/webhooks/9/hooksecret" });
      s.Save(new NotificationChannel { Service = NotificationService.HomeAssistant, Url = "https://ha.example.org", Token = "llat-secret", HomeAssistantService = "mobile_app_x" });
      s.Save(new NotificationChannel { Service = NotificationService.Webhook, Url = "https://hooks.example.org/?k=webhooksecret", Token = "bearersecret" });
      string all = string.Join("\n", new[] {
        "notify.ntfy.topic", "notify.ntfy.token", "notify.discord.url", "notify.homeassistant.token", "notify.webhook.url", "notify.webhook.token"
      }.Select(k => store.GetValue(k, "")));
      foreach (string secret in new[] { "my-private-topic", "tk_abcdef", "hooksecret", "llat-secret", "webhooksecret", "bearersecret" })
        Assert.DoesNotContain(secret, all);
      Assert.All(all.Split('\n'), v => Assert.StartsWith("enc:", v));
      // Not secrets: the ntfy server and Home Assistant's address stay readable.
      Assert.Equal("https://ntfy.sh", store.GetValue("notify.ntfy.server", ""));
      Assert.Equal("https://ha.example.org", store.GetValue("notify.homeassistant.url", ""));

      NotificationChannel back = s.Load(NotificationService.Ntfy);
      Assert.Equal("my-private-topic", back.Topic);
      Assert.Equal("tk_abcdef", back.Token);
      Assert.True(back.IsConfigured);
      Assert.Equal("https://discord.com/api/webhooks/9/hooksecret", s.Load(NotificationService.Discord).Url);
      Assert.True(s.AnyEnabled);

      // A blob from another account cannot be read: flagged, and the channel is not complete.
      store.SetValue("notify.discord.url", "dpapi:AAAA");
      NotificationChannel foreign = s.Load(NotificationService.Discord);
      Assert.True(foreign.SecretUnreadable);
      Assert.False(foreign.IsConfigured);
      // Clearing a secret removes the key.
      back.Token = "";
      s.Save(back);
      Assert.False(store.Contains("notify.ntfy.token"));
    }

    [Fact]
    public void RealDpapiProtectsTheSecretForThisUser() {
      MemorySettings store = new MemorySettings();
      NotificationSettings s = new NotificationSettings(store);
      s.Save(new NotificationChannel { Service = NotificationService.Discord, Url = "https://discord.com/api/webhooks/1/realsecret" });
      string stored = store.GetValue("notify.discord.url", "");
      Assert.StartsWith("dpapi:", stored);
      Assert.DoesNotContain("realsecret", stored);
      Assert.Equal("https://discord.com/api/webhooks/1/realsecret", s.Load(NotificationService.Discord).Url);
    }

    [Fact]
    public void RuleChoicesAreKept() {
      NotificationSettings s = Settings(new MemorySettings());
      s.SetRuleIncluded("cmos-battery-low", false);
      s.SetRuleIncluded(AlertEngine.CustomRuleId, false);
      Assert.False(s.IsRuleIncluded("cmos-battery-low"));
      Assert.False(s.IsRuleIncluded(AlertEngine.CustomRuleId));
      Assert.True(s.IsRuleIncluded("drive-hot"));
      s.SetRuleIncluded("cmos-battery-low", true);
      Assert.Equal(new[] { AlertEngine.CustomRuleId }, s.ExcludedRules.ToArray());
      s.Summary = SummarySchedule.Weekly;
      Assert.Equal(SummarySchedule.Weekly, s.Summary);
      s.LastSummaryUtc = T0;
      Assert.Equal(T0, s.LastSummaryUtc);
    }

    [Fact]
    public void TheTrustPageListsPhoneNotificationsWithTheirHosts() {
      List<TrustLine> off = TrustCenter.Network(new TrustState());
      Assert.False(off.Single(l => l.Title == "Phone notifications").Active);
      List<TrustLine> on = TrustCenter.Network(new TrustState {
        PhoneNotifications = "ntfy (ntfy.sh), Discord (discord.com)", PhoneLastResult = "Last: 14:02, delivered."
      });
      TrustLine line = on.Single(l => l.Title == "Phone notifications");
      Assert.True(line.Active);
      Assert.Equal("On", line.State);
      Assert.Contains("ntfy.sh", line.Detail);
      Assert.Contains("never your user name", line.Detail);
      Assert.Contains("Last: 14:02", line.Detail);
      Assert.Equal("Nothing else", on.Last().Title);
    }
  }
}
