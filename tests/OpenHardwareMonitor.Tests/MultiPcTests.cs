/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Integrations;
using OpenHardwareMonitor.Hardware.Remote;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Several PCs: the summary format and its parser against hostile
  /// answers, polling and backoff, DPAPI token storage, the pairing link,
  /// LAN discovery packets, and the web dashboard's files as served.
  /// </summary>
  public class MultiPcTests {

    private sealed class MemorySettings : ISettings {
      public Dictionary<string, string> Values { get; } = new Dictionary<string, string>();
      public bool Contains(string name) { return Values.ContainsKey(name); }
      public void SetValue(string name, string value) { Values[name] = value; }
      public string GetValue(string name, string value) {
        return Values.TryGetValue(name, out string? result) ? result : value;
      }
      public void Remove(string name) { Values.Remove(name); }
    }

    private const string Token = "0123456789abcdef0123456789abcdef";

    private static RemoteSummary Sample() {
      return new RemoteSummary {
        Machine = "OFFICE", Version = "1.5.0", Timestamp = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero),
        Cpu = new RemoteChip { Name = "Processor", Temperature = 61.24, Load = 12.5 },
        Gpu = new RemoteChip { Name = "Graphics", Temperature = 48, Load = null },
        PowerWatts = 182.44, PowerSource = "Estimated",
        EnergyTodayKWh = 1.2346, CostToday = 0.4149, CurrencyCode = "EUR", CurrencySymbol = "€",
        HealthVerdict = "Watch",
        Health = new[] { new RemoteHealth { Name = "Processor", Verdict = "Watch", Summary = "Runs 4 °C warmer." } },
        Alerts = new[] { new RemoteAlert { Time = DateTimeOffset.UnixEpoch, Severity = "Warning",
          Title = "Hot drive", Message = "The drive reached 71 °C." } }
      };
    }

    private static RemoteSummary? Parse(string json) {
      return RemoteSummaryParser.Parse(Encoding.UTF8.GetBytes(json), out _);
    }

    private const string Head = "{\"apiVersion\":1,\"kind\":\"ohm-bench-summary\"";

    // ---- summary format ---------------------------------------------------------------

    [Fact]
    public void SummaryRoundTrips() {
      byte[] json = RemoteSummaryFormat.ToUtf8Bytes(Sample());
      Assert.True(json.Length < 2048);
      RemoteSummary? read = RemoteSummaryParser.Parse(json, out string? error);
      Assert.Null(error);
      Assert.NotNull(read);
      Assert.Equal("OFFICE", read!.Machine);
      Assert.Equal(61.2, read.Cpu!.Temperature);
      Assert.Equal(12.5, read.Cpu.Load);
      Assert.Null(read.Gpu!.Load);
      Assert.Equal(182.4, read.PowerWatts);
      Assert.Equal("Estimated", read.PowerSource);
      Assert.Equal(1.235, read.EnergyTodayKWh);
      Assert.Equal(0.41, read.CostToday);
      Assert.Equal("EUR", read.CurrencyCode);
      Assert.Equal("€", read.CurrencySymbol);
      Assert.Equal("Watch", read.HealthVerdict);
      Assert.Equal("Runs 4 °C warmer.", Assert.Single(read.Health).Summary);
      RemoteAlert alert = Assert.Single(read.Alerts);
      Assert.Equal("Warning", alert.Severity);
      Assert.Equal(DateTimeOffset.UnixEpoch, alert.Time);
    }

    [Fact]
    public void BuildWithoutReportsLeavesThoseFieldsEmpty() {
      RemoteSummary summary = RemoteSummaryBuilder.Build("PC\u202Eevil", "1.5.0+abc", DateTimeOffset.Now,
        null, null, null, null, null);
      Assert.Equal("PCevil", summary.Machine);   // no bidirectional override
      Assert.Equal("1.5.0", summary.Version);
      Assert.Null(summary.PowerWatts);
      Assert.Null(summary.HealthVerdict);
      RemoteSummary? read = RemoteSummaryParser.Parse(RemoteSummaryFormat.ToUtf8Bytes(summary), out _);
      Assert.NotNull(read);
      Assert.Null(read!.Cpu);
      Assert.Null(read.EnergyTodayKWh);
      Assert.Empty(read.Alerts);
    }

    // ---- hostile answers ------------------------------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"ohm-bench-summary\"")]
    [InlineData("{}")]
    [InlineData("{\"apiVersion\":1}")]
    [InlineData("{\"apiVersion\":1,\"kind\":\"something-else\"}")]
    [InlineData("{\"apiVersion\":2,\"kind\":\"ohm-bench-summary\"}")]
    [InlineData("{\"apiVersion\":\"1\",\"kind\":\"ohm-bench-summary\"}")]
    [InlineData("{\"apiVersion\":1.5,\"kind\":\"ohm-bench-summary\"}")]
    [InlineData("{\"apiVersion\":1,\"kind\":\"ohm-bench-summary\",}")]
    [InlineData("{\"apiVersion\":1,\"kind\":\"ohm-bench-summary\" /* c */}")]
    [InlineData("{\"apiVersion\":1,\"kind\":\"ohm-bench-summary\"")]
    [InlineData("<html>Not found</html>")]
    [InlineData("{\"apiVersion\":NaN,\"kind\":\"ohm-bench-summary\"}")]
    public void InvalidDocumentsAreRefused(string json) {
      Assert.Null(RemoteSummaryParser.Parse(Encoding.UTF8.GetBytes(json), out string? error));
      Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void OversizedAnswersAreRefusedBeforeParsing() {
      string padding = new string(' ', RemoteLimits.MaxSummaryBytes);
      Assert.Null(Parse(Head + "," + "\"machine\":\"x\"" + padding + "}"));
    }

    [Fact]
    public void DeepNestingIsRefused() {
      string deep = string.Concat(Enumerable.Repeat("[", 200)) + string.Concat(Enumerable.Repeat("]", 200));
      Assert.Null(Parse(Head + ",\"cpu\":" + deep + "}"));
    }

    [Fact]
    public void ALoneSurrogateEscapeIsRefused() {
      Assert.Null(Parse(Head + ",\"machine\":\"\\ud800x\"}"));
    }

    [Fact]
    public void InvalidUtf8IsRefused() {
      byte[] bytes = Encoding.UTF8.GetBytes(Head + ",\"machine\":\"AB\"}");
      int index = Array.IndexOf(bytes, (byte)'A');
      bytes[index] = 0xC3;   // a lead byte followed by 'B'
      Assert.Null(RemoteSummaryParser.Parse(bytes, out _));
    }

    [Fact]
    public void StringsAreCleanedAndShortened() {
      string longName = new string('x', 5000);
      RemoteSummary? s = Parse(Head + ",\"machine\":\"Evil\\u202E\\u0000\\u200B\\n\\tPC  <script>alert(1)</script>" +
        "\",\"cpu\":{\"name\":\"" + longName + "\"},\"alerts\":[{\"title\":\"lone\",\"message\":\"a\\r\\nb\"}]}");
      Assert.NotNull(s);
      Assert.DoesNotContain('\u202E', s!.Machine);
      Assert.DoesNotContain('\u200B', s.Machine);
      Assert.DoesNotContain('\0', s.Machine);
      Assert.DoesNotContain('\n', s.Machine);
      Assert.StartsWith("Evil PC <script>", s.Machine);   // shown as text, never as markup
      Assert.True(s.Machine.Length <= RemoteLimits.MachineLength);
      Assert.Equal(RemoteLimits.NameLength, s.Cpu!.Name.Length);
      Assert.EndsWith("\u2026", s.Cpu.Name);
      Assert.Equal("lone", s.Alerts[0].Title);
      Assert.Equal("a b", s.Alerts[0].Message);
    }

    [Fact]
    public void ImplausibleNumbersAreDropped() {
      RemoteSummary? s = Parse(Head + ",\"cpu\":{\"temperature\":1e308,\"load\":-5}," +
        "\"gpu\":{\"temperature\":\"hot\",\"load\":101}," +
        "\"power\":{\"watts\":99999999,\"source\":\"Estimated\"}," +
        "\"energyToday\":{\"kWh\":-1,\"cost\":5,\"currency\":\"eur!\",\"symbol\":\"<b>money</b>\"}}");
      Assert.NotNull(s);
      Assert.Null(s!.Cpu!.Temperature);
      Assert.Null(s.Cpu.Load);
      Assert.Null(s.Gpu!.Temperature);
      Assert.Null(s.Gpu.Load);
      Assert.Null(s.PowerWatts);
      Assert.Null(s.PowerSource);
      Assert.Null(s.EnergyTodayKWh);
      Assert.Null(s.CostToday);   // no cost without energy
      Assert.Equal("", s.CurrencyCode);
      Assert.True(s.CurrencySymbol.Length <= 4);
    }

    [Fact]
    public void WrongTypesAreTreatedAsMissing() {
      RemoteSummary? s = Parse(Head + ",\"machine\":42,\"cpu\":\"fast\",\"gpu\":[1,2],\"power\":true," +
        "\"health\":{\"name\":\"x\"},\"alerts\":\"none\",\"healthVerdict\":7,\"timestamp\":\"yesterday\"}");
      Assert.NotNull(s);
      Assert.Equal("", s!.Machine);
      Assert.Null(s.Cpu);
      Assert.Null(s.Gpu);
      Assert.Null(s.PowerWatts);
      Assert.Empty(s.Health);
      Assert.Empty(s.Alerts);
      Assert.Null(s.HealthVerdict);
      Assert.Null(s.Timestamp);
    }

    [Fact]
    public void ListsAreCappedAndEnumerationsChecked() {
      string health = string.Join(",", Enumerable.Repeat("{\"name\":\"a\",\"verdict\":\"Exploded\"}", 300));
      string alerts = string.Join(",", Enumerable.Repeat("{\"severity\":\"Apocalyptic\",\"title\":\"t\"}", 300));
      RemoteSummary? s = Parse(Head + ",\"health\":[1,\"x\"," + health + "],\"alerts\":[null," + alerts +
        "],\"healthVerdict\":\"good\",\"power\":{\"watts\":100,\"source\":\"<img>\"}}");
      Assert.NotNull(s);
      Assert.Equal(RemoteLimits.MaxHealth, s!.Health.Count);
      Assert.All(s.Health, h => Assert.Equal("Unknown", h.Verdict));
      Assert.Equal(RemoteLimits.MaxAlerts, s.Alerts.Count);
      Assert.All(s.Alerts, a => Assert.Equal("Unknown", a.Severity));
      Assert.Equal("Unknown", s.HealthVerdict);   // case matters
      Assert.Equal("Unknown", s.PowerSource);
    }

    [Fact]
    public void UnknownFieldsAreIgnored() {
      RemoteSummary? s = Parse(Head + ",\"future\":{\"a\":[1,2,3]},\"machine\":\"PC\"}");
      Assert.Equal("PC", s!.Machine);
    }

    [Fact]
    public void RemoteTextKeepsSurrogatePairsWhole() {
      string text = string.Concat(Enumerable.Repeat("\U0001F600", 10));
      string cleaned = RemoteText.Clean(text, 5);
      Assert.Equal(string.Concat(Enumerable.Repeat("\U0001F600", 4)) + "\u2026", cleaned);
      Assert.Equal("", RemoteText.Clean(null, 5));
      Assert.Equal("", RemoteText.Clean("   \t\r\n ", 5));
    }

    // ---- polling and backoff -------------------------------------------------------------

    private sealed class FakeFetcher : IRemoteFetcher {
      public ConcurrentQueue<RemoteFetchResult> Answers { get; } = new ConcurrentQueue<RemoteFetchResult>();
      public List<(Uri Uri, string Token)> Requests { get; } = new List<(Uri, string)>();
      public TaskCompletionSource<bool>? Gate { get; set; }

      public async Task<RemoteFetchResult> GetAsync(Uri uri, string token, CancellationToken cancellation) {
        lock (Requests)
          Requests.Add((uri, token));
        if (Gate != null)
          await Gate.Task.WaitAsync(cancellation);
        return Answers.TryDequeue(out RemoteFetchResult? answer) ? answer : new RemoteFetchResult { Error = "none" };
      }
    }

    private static RemoteFetchResult Ok() {
      return new RemoteFetchResult { StatusCode = 200, Body = RemoteSummaryFormat.ToUtf8Bytes(Sample()) };
    }

    [Fact]
    public void BackoffDoublesUpToAMinute() {
      Assert.Equal(TimeSpan.FromSeconds(5), RemotePoller.Backoff(0));
      Assert.Equal(TimeSpan.FromSeconds(10), RemotePoller.Backoff(1));
      Assert.Equal(TimeSpan.FromSeconds(20), RemotePoller.Backoff(2));
      Assert.Equal(TimeSpan.FromSeconds(40), RemotePoller.Backoff(3));
      Assert.Equal(TimeSpan.FromSeconds(60), RemotePoller.Backoff(4));
      Assert.Equal(TimeSpan.FromSeconds(60), RemotePoller.Backoff(1000));
    }

    [Fact]
    public async Task PollingFollowsTheScheduleAndBacksOff() {
      DateTime now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
      FakeFetcher fetcher = new FakeFetcher();
      using RemotePoller poller = new RemotePoller(fetcher, () => now);
      RemotePeer peer = new RemotePeer("0011223344556677", "Office", "192.168.1.20", 8085, Token);
      poller.SetPeers(new[] { peer });
      Assert.Equal(RemoteStatus.Waiting, poller.Snapshot()[0].Status);

      fetcher.Answers.Enqueue(Ok());
      await poller.PollDueAsync();
      RemotePeerState state = poller.Snapshot()[0];
      Assert.Equal(RemoteStatus.Online, state.Status);
      Assert.Equal("OFFICE", state.Summary!.Machine);
      Assert.Equal(now + TimeSpan.FromSeconds(5), state.NextPollUtc);
      Assert.Equal(new Uri("http://192.168.1.20:8085/api/v1/summary"), fetcher.Requests[0].Uri);
      Assert.Equal(Token, fetcher.Requests[0].Token);

      // Not due yet: no request.
      now += TimeSpan.FromSeconds(4);
      await poller.PollDueAsync();
      Assert.Single(fetcher.Requests);

      // Failures: offline, the last summary kept, waits growing.
      TimeSpan[] waits = { TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(40),
        TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60) };
      now += TimeSpan.FromSeconds(1);
      foreach (TimeSpan wait in waits) {
        fetcher.Answers.Enqueue(new RemoteFetchResult { Error = "No answer in time." });
        await poller.PollDueAsync();
        state = poller.Snapshot()[0];
        Assert.Equal(RemoteStatus.Offline, state.Status);
        Assert.Equal("No answer in time.", state.Problem);
        Assert.NotNull(state.Summary);
        Assert.Equal(now + wait, state.NextPollUtc);
        now = state.NextPollUtc;
      }

      // Recovery resets the backoff.
      fetcher.Answers.Enqueue(Ok());
      await poller.PollDueAsync();
      state = poller.Snapshot()[0];
      Assert.Equal(RemoteStatus.Online, state.Status);
      Assert.Equal(0, state.Failures);
      Assert.Null(state.Problem);
    }

    [Theory]
    [InlineData(401, RemoteStatus.Refused)]
    [InlineData(403, RemoteStatus.Refused)]
    [InlineData(404, RemoteStatus.Incompatible)]
    [InlineData(500, RemoteStatus.Offline)]
    [InlineData(503, RemoteStatus.Offline)]
    public void HttpErrorsMapToStates(int status, RemoteStatus expected) {
      RemotePeerState state = new RemotePeerState {
        Peer = new RemotePeer("0011223344556677", "", "pc", 8085, Token) };
      DateTime now = DateTime.UtcNow;
      RemotePeerState next = RemotePoller.Apply(state, new RemoteFetchResult { StatusCode = status }, now);
      Assert.Equal(expected, next.Status);
      Assert.Equal(1, next.Failures);
      Assert.Equal(now + TimeSpan.FromSeconds(10), next.NextPollUtc);
      Assert.False(string.IsNullOrEmpty(next.Problem));
    }

    [Fact]
    public void AGarbageAnswerIsIncompatibleNotOnline() {
      RemotePeerState state = new RemotePeerState {
        Peer = new RemotePeer("0011223344556677", "", "pc", 8085, Token) };
      RemotePeerState next = RemotePoller.Apply(state, new RemoteFetchResult {
        StatusCode = 200, Body = Encoding.UTF8.GetBytes("{\"apiVersion\":1,\"kind\":\"other\"}") }, DateTime.UtcNow);
      Assert.Equal(RemoteStatus.Incompatible, next.Status);
      Assert.Null(next.Summary);
    }

    [Fact]
    public async Task APeerIsNeverAskedTwiceAtOnce() {
      DateTime now = DateTime.UtcNow;
      FakeFetcher fetcher = new FakeFetcher { Gate = new TaskCompletionSource<bool>() };
      using RemotePoller poller = new RemotePoller(fetcher, () => now);
      poller.SetPeers(new[] {
        new RemotePeer("0011223344556677", "", "a", 8085, Token),
        new RemotePeer("8899aabbccddeeff", "", "b", 8085, Token) });
      Task first = poller.PollDueAsync();
      Task second = poller.PollDueAsync();   // both still in flight
      Assert.True(second.IsCompleted);
      lock (fetcher.Requests)
        Assert.Equal(2, fetcher.Requests.Count);   // the two PCs side by side
      fetcher.Answers.Enqueue(Ok());
      fetcher.Answers.Enqueue(Ok());
      fetcher.Gate.SetResult(true);
      await first;
      Assert.All(poller.Snapshot(), s => Assert.Equal(RemoteStatus.Online, s.Status));
    }

    [Fact]
    public async Task ARemovedPeerIsNotResurrectedByALateAnswer() {
      DateTime now = DateTime.UtcNow;
      FakeFetcher fetcher = new FakeFetcher { Gate = new TaskCompletionSource<bool>() };
      using RemotePoller poller = new RemotePoller(fetcher, () => now);
      poller.SetPeers(new[] { new RemotePeer("0011223344556677", "", "a", 8085, Token) });
      Task pending = poller.PollDueAsync();
      poller.SetPeers(Array.Empty<RemotePeer>());
      fetcher.Answers.Enqueue(Ok());
      fetcher.Gate.SetResult(true);
      await pending;
      Assert.Empty(poller.Snapshot());
    }

    [Fact]
    public async Task SetPeersKeepsStateAndPollSoonSkipsTheBackoff() {
      DateTime now = DateTime.UtcNow;
      FakeFetcher fetcher = new FakeFetcher();
      using RemotePoller poller = new RemotePoller(fetcher, () => now);
      RemotePeer peer = new RemotePeer("0011223344556677", "Old", "a", 8085, Token);
      poller.SetPeers(new[] { peer });
      fetcher.Answers.Enqueue(new RemoteFetchResult { Error = "down" });
      await poller.PollDueAsync();
      peer.Alias = "New";
      poller.SetPeers(new[] { peer });
      Assert.Equal(1, poller.Snapshot()[0].Failures);
      await poller.PollDueAsync();
      Assert.Single(fetcher.Requests);   // still backing off
      poller.PollSoon();
      await poller.PollDueAsync();
      Assert.Equal(2, fetcher.Requests.Count);
    }

    [Fact]
    public async Task TheRealFetcherEnforcesTheSizeCapAndSendsTheTokenAsAHeader() {
      // A loopback listener stands in for another PC.
      int port = FreePort();
      using HttpListener listener = new HttpListener();
      listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
      listener.Start();
      string? authorization = null;
      Task server = Task.Run(async () => {
        for (int i = 0; i < 2; i++) {
          HttpListenerContext context = await listener.GetContextAsync();
          authorization = context.Request.Headers["Authorization"];
          byte[] body = context.Request.Url!.AbsolutePath.EndsWith("big")
            ? new byte[RemoteLimits.MaxSummaryBytes + 10]
            : RemoteSummaryFormat.ToUtf8Bytes(Sample());
          context.Response.SendChunked = true;   // no length: the cap must hold while reading
          await context.Response.OutputStream.WriteAsync(body);
          context.Response.Close();
        }
      });
      using HttpRemoteFetcher fetcher = new HttpRemoteFetcher();
      RemoteFetchResult ok = await fetcher.GetAsync(new Uri("http://127.0.0.1:" + port + "/api/v1/summary"),
        Token, CancellationToken.None);
      Assert.Equal(200, ok.StatusCode);
      Assert.NotNull(RemoteSummaryParser.Parse(ok.Body, out _));
      Assert.Equal("Bearer " + Token, authorization);
      RemoteFetchResult big = await fetcher.GetAsync(new Uri("http://127.0.0.1:" + port + "/big"),
        Token, CancellationToken.None);
      Assert.Null(big.Body);
      Assert.Equal("The answer was too large.", big.Error);
      await server;
    }

    [Fact]
    public async Task TheRealFetcherReportsARefusedConnection() {
      using HttpRemoteFetcher fetcher = new HttpRemoteFetcher();
      RemoteFetchResult result = await fetcher.GetAsync(new Uri("http://127.0.0.1:" + FreePort() + "/"),
        Token, CancellationToken.None);
      Assert.Equal(0, result.StatusCode);
      Assert.False(string.IsNullOrEmpty(result.Error));
    }

    [Fact]
    public async Task TheRealFetcherGivesUpOnAPcThatTricklesItsAnswer() {
      // Headers at once, then one byte and silence: HttpClient.Timeout alone
      // would not end this, because it stops counting at the headers.
      System.Net.Sockets.TcpListener listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
      listener.Start();
      int port = ((IPEndPoint)listener.LocalEndpoint).Port;
      using CancellationTokenSource stop = new CancellationTokenSource();
      Task server = Task.Run(async () => {
        try {
          using System.Net.Sockets.TcpClient client = await listener.AcceptTcpClientAsync(stop.Token);
          System.IO.Stream stream = client.GetStream();
          byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n" +
            "Content-Length: 1000\r\n\r\n{");
          await stream.WriteAsync(head, stop.Token);
          await Task.Delay(Timeout.Infinite, stop.Token);
        } catch (OperationCanceledException) {
        } catch (System.IO.IOException) {
        } catch (System.Net.Sockets.SocketException) {
        }
      });
      try {
        using HttpRemoteFetcher fetcher = new HttpRemoteFetcher();
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        RemoteFetchResult result = await fetcher.GetAsync(new Uri("http://127.0.0.1:" + port + "/api/v1/summary"),
          Token, CancellationToken.None);
        Assert.Null(result.Body);
        Assert.Equal("No answer in time.", result.Error);
        Assert.True(watch.Elapsed < HttpRemoteFetcher.TotalTimeout + TimeSpan.FromSeconds(10), watch.Elapsed.ToString());
      } finally {
        stop.Cancel();
        listener.Stop();
        await server;
      }
    }

    private static int FreePort() {
      System.Net.Sockets.TcpListener probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
      probe.Start();
      int port = ((IPEndPoint)probe.LocalEndpoint).Port;
      probe.Stop();
      return port;
    }

    // ---- DPAPI token storage ----------------------------------------------------------------

    [Fact]
    public void TokensAreStoredEncryptedAndReadBack() {
      MemorySettings settings = new MemorySettings();
      RemotePeer peer = new RemotePeer("0011223344556677", "Office", "192.168.1.20", 8085, Token);
      RemotePeerStore.Save(settings, new[] { peer });
      string stored = settings.Values[RemotePeerStore.Setting];
      Assert.DoesNotContain(Token, stored);
      Assert.Contains("dpapi:", stored);

      RemotePeer read = Assert.Single(RemotePeerStore.Load(settings));
      Assert.Equal(peer.Id, read.Id);
      Assert.Equal("Office", read.Alias);
      Assert.Equal("192.168.1.20", read.Host);
      Assert.Equal(8085, read.Port);
      Assert.Equal(Token, read.Token);

      RemotePeerStore.Save(settings, Array.Empty<RemotePeer>());
      Assert.False(settings.Contains(RemotePeerStore.Setting));
    }

    [Fact]
    public void APeerWhoseTokenCannotBeDecryptedIsDropped() {
      MemorySettings settings = new MemorySettings();
      string good = SecretProtector.Protect(Token);
      settings.Values[RemotePeerStore.Setting] = "[" +
        "{\"id\":\"0011223344556677\",\"alias\":\"plain\",\"host\":\"a\",\"port\":8085,\"token\":\"" + Token + "\"}," +
        "{\"id\":\"1111223344556677\",\"alias\":\"damaged\",\"host\":\"a\",\"port\":8085,\"token\":\"dpapi:AAAA\"}," +
        "{\"id\":\"2211223344556677\",\"alias\":\"badhost\",\"host\":\"a/b?c\",\"port\":8085,\"token\":\"" + good + "\"}," +
        "{\"id\":\"3311223344556677\",\"alias\":\"badport\",\"host\":\"a\",\"port\":70000,\"token\":\"" + good + "\"}," +
        "{\"id\":\"not hex!\",\"alias\":\"badid\",\"host\":\"a\",\"port\":8085,\"token\":\"" + good + "\"}," +
        "{\"id\":\"4411223344556677\",\"alias\":\"ok\",\"host\":\"fe80::1\",\"port\":8085,\"token\":\"" + good + "\"}," +
        "{\"id\":\"4411223344556677\",\"alias\":\"duplicate\",\"host\":\"a\",\"port\":8085,\"token\":\"" + good + "\"}," +
        "42]";
      RemotePeer peer = Assert.Single(RemotePeerStore.Load(settings));
      Assert.Equal("ok", peer.Alias);
      Assert.Equal("[fe80::1]:8085", peer.Address);
    }

    [Fact]
    public void ADamagedListLoadsEmpty() {
      MemorySettings settings = new MemorySettings();
      foreach (string value in new[] { "", "{", "{}", "null", "[[[[[[[[[[[[[[[[[[]]]]]]]]]]]]]]]]]]" }) {
        settings.Values[RemotePeerStore.Setting] = value;
        Assert.Empty(RemotePeerStore.Load(settings));
      }
    }

    [Fact]
    public void TheListIsCapped() {
      MemorySettings settings = new MemorySettings();
      List<RemotePeer> peers = Enumerable.Range(0, 40)
        .Select(i => new RemotePeer(i.ToString("x16"), "", "pc" + i, 8085, Token)).ToList();
      RemotePeerStore.Save(settings, peers);
      Assert.Equal(RemotePeerStore.MaxPeers, RemotePeerStore.Load(settings).Count);
    }

    // ---- pairing link ------------------------------------------------------------------------

    [Fact]
    public void PairingLinkRoundTrips() {
      string link = PairingLink.Format("192.168.1.20", 8085, Token);
      Assert.Equal("http://192.168.1.20:8085/?token=" + Token, link);
      Assert.True(PairingLink.TryParse(link, null, out string host, out int port, out string token, out _));
      Assert.Equal(("192.168.1.20", 8085, Token), (host, port, token));

      Assert.True(PairingLink.TryParse(PairingLink.Format("fe80::1", 9000, Token), null,
        out host, out port, out token, out _));
      Assert.Equal(("fe80::1", 9000), (host, port));
    }

    [Theory]
    [InlineData("192.168.1.20:8085", "0123-4567-89ab-cdef-0123-4567-89ab-cdef", "192.168.1.20", 8085)]
    [InlineData("192.168.1.20", "0123 4567 89AB CDEF 0123 4567 89AB CDEF", "192.168.1.20", 8085)]
    [InlineData("office-pc", "0123456789abcdef0123456789abcdef", "office-pc", 8085)]
    [InlineData("[fe80::2]:8090", "0123456789abcdef0123456789abcdef", "fe80::2", 8090)]
    [InlineData("fe80::2", "0123456789abcdef0123456789abcdef", "fe80::2", 8085)]
    public void AddressAndCodeAreAccepted(string address, string code, string expectedHost, int expectedPort) {
      Assert.True(PairingLink.TryParse(address, code, out string host, out int port, out string token,
        out string? error), error);
      Assert.Equal(expectedHost, host);
      Assert.Equal(expectedPort, port);
      Assert.Equal(Token, token);
    }

    [Theory]
    [InlineData("", "0123456789abcdef0123456789abcdef")]
    [InlineData("https://192.168.1.20:8085/?token=0123456789abcdef0123456789abcdef", null)]
    [InlineData("ftp://192.168.1.20/", "0123456789abcdef0123456789abcdef")]
    [InlineData("http://user:pass@192.168.1.20:8085/?token=0123456789abcdef0123456789abcdef", null)]
    [InlineData("http://192.168.1.20:8085/", null)]
    [InlineData("192.168.1.20:99999", "0123456789abcdef0123456789abcdef")]
    [InlineData("192.168.1.20:80a", "0123456789abcdef0123456789abcdef")]
    [InlineData("evil.com/path", "0123456789abcdef0123456789abcdef")]
    [InlineData("-bad-.host", "0123456789abcdef0123456789abcdef")]
    [InlineData("192.168.1.20", "short")]
    [InlineData("192.168.1.20", "0123456789abcdef0123456789abcdef&x=<y>")]
    [InlineData("[fe80::1%eth0]:8085", "0123456789abcdef0123456789abcdef")]
    public void BadInputIsRefusedWithAReason(string address, string? code) {
      Assert.False(PairingLink.TryParse(address, code, out _, out _, out _, out string? error));
      Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void TheCodeIsGroupedInFours() {
      Assert.Equal("0123-4567-89ab-cdef-0123-4567-89ab-cdef", PairingLink.GroupToken(Token));
    }

    // ---- discovery packets -------------------------------------------------------------------

    [Fact]
    public void DiscoveryPacketRoundTripsAndCarriesNoToken() {
      DiscoveryPacket packet = new DiscoveryPacket("0011223344556677", 8085, "Office PC");
      byte[] bytes = packet.ToBytes();
      string text = Encoding.UTF8.GetString(bytes);
      Assert.StartsWith(DiscoveryPacket.Magic + "\n", text);
      Assert.DoesNotContain("token", text);
      DiscoveryPacket? read = DiscoveryPacket.Parse(bytes);
      Assert.NotNull(read);
      Assert.Equal(("0011223344556677", 8085, "Office PC"), (read!.Id, read.Port, read.Name));
    }

    [Theory]
    [InlineData("")]
    [InlineData("OHMB-ANNOUNCE 2\nid=0011223344556677\nport=8085\n")]
    [InlineData("ohmb-announce 1\nid=0011223344556677\nport=8085\n")]
    [InlineData("OHMB-ANNOUNCE 1\nport=8085\n")]
    [InlineData("OHMB-ANNOUNCE 1\nid=0011223344556677\n")]
    [InlineData("OHMB-ANNOUNCE 1\nid=00112233445566\nport=8085\n")]
    [InlineData("OHMB-ANNOUNCE 1\nid=0011223344556677\nport=0\n")]
    [InlineData("OHMB-ANNOUNCE 1\nid=0011223344556677\nport=65536\n")]
    [InlineData("OHMB-ANNOUNCE 1\nid=0011223344556677\nport=+8085\n")]
    [InlineData("OHMB-ANNOUNCE 1\nid=0011223344556677\nport=8085\nport=9000\n")]
    [InlineData("OHMB-ANNOUNCE 1\nid=0011223344556677\nport=8085\ngarbage line\n")]
    [InlineData("OHMB-ANNOUNCE 1\nid=0011223344556677\nport=8085\na=1\nb=1\nc=1\nd=1\ne=1\nf=1\ng=1\nh=1\n")]
    [InlineData("OHMB-ANNOUNCE 1\nid=00112233445566GG\nport=8085\n")]
    public void BadDiscoveryPacketsAreIgnored(string text) {
      Assert.Null(DiscoveryPacket.Parse(Encoding.UTF8.GetBytes(text)));
    }

    [Fact]
    public void OversizedOrNonUtf8PacketsAreIgnored() {
      byte[] big = Encoding.UTF8.GetBytes(DiscoveryPacket.Magic + "\nid=0011223344556677\nport=8085\nname=" +
        new string('x', 600));
      Assert.Null(DiscoveryPacket.Parse(big));
      byte[] bad = Encoding.UTF8.GetBytes(DiscoveryPacket.Magic + "\nid=0011223344556677\nport=8085\nname=ab");
      bad[bad.Length - 1] = 0xFF;
      Assert.Null(DiscoveryPacket.Parse(bad));
    }

    [Fact]
    public void DiscoveryNamesAreCleanedAndUnknownKeysIgnored() {
      DiscoveryPacket? packet = DiscoveryPacket.Parse(Encoding.UTF8.GetBytes(
        "OHMB-ANNOUNCE 1\r\nid=0011223344556677\r\nport=8085\r\nname=Evil\u202E\u200BPC\r\nfuture=1\r\n"));
      Assert.NotNull(packet);
      Assert.Equal("EvilPC", packet!.Name);
    }

    [Fact]
    public void TheListenerKeepsFreshPcsAndIgnoresItself() {
      using LanDiscovery discovery = new LanDiscovery("ffffffffffffffff");
      DateTime now = DateTime.UtcNow;
      IPEndPoint from = new IPEndPoint(IPAddress.Parse("192.168.1.30"), 50000);
      Assert.False(discovery.Receive(new DiscoveryPacket("ffffffffffffffff", 8085, "Me").ToBytes(), from, now));
      Assert.True(discovery.Receive(new DiscoveryPacket("0011223344556677", 8085, "Office").ToBytes(), from, now));
      Assert.False(discovery.Receive(new DiscoveryPacket("0011223344556677", 8085, "Office").ToBytes(), from, now));
      Assert.False(discovery.Receive(Encoding.UTF8.GetBytes("junk"), from, now));
      DiscoveredPc pc = Assert.Single(discovery.Found(now));
      Assert.Equal("192.168.1.30:8085", pc.Address);   // the sender's address, not one from the packet
      Assert.Empty(discovery.Found(now + LanDiscovery.Freshness + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void TheAnnouncementNeverCarriesTheComputerName() {
      const string id = "3f2a00112233aabb";
      Assert.Equal("OHM Bench PC 3F2A", PcDisplayName.ForAnnouncement(null, id));
      Assert.Equal("OHM Bench PC 3F2A", PcDisplayName.ForAnnouncement("  ‮​ ", id));
      Assert.Equal("Studio", PcDisplayName.ForAnnouncement(" Studio\r\n", id));
      Assert.Equal("OHM Bench PC", PcDisplayName.Generic("not-an-id"));
      // The same in the packet that goes out.
      DiscoveryPacket packet = new DiscoveryPacket(id, 8085, PcDisplayName.ForAnnouncement("", id));
      string text = Encoding.UTF8.GetString(packet.ToBytes());
      Assert.Contains("name=OHM Bench PC 3F2A\n", text);
      Assert.DoesNotContain(Environment.MachineName, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheTokenGatedSummaryUsesTheChosenNameElseTheComputerName() {
      Assert.Equal("Studio", PcDisplayName.ForSummary("Studio", "DESKTOP-ABC123"));
      Assert.Equal("DESKTOP-ABC123", PcDisplayName.ForSummary("", "DESKTOP-ABC123"));
      Assert.Equal("DESKTOP-ABC123", PcDisplayName.ForSummary(null, "DESKTOP-ABC123"));
      Assert.Equal(48, PcDisplayName.Clean(new string('x', 200)).Length);
    }

    [Fact]
    public void AFloodOfFakeAnnouncementsDoesNotLockOutRealPcsForever() {
      using LanDiscovery discovery = new LanDiscovery("ffffffffffffffff");
      DateTime now = DateTime.UtcNow;
      IPEndPoint from = new IPEndPoint(IPAddress.Parse("192.168.1.66"), 50000);
      for (int i = 0; i < 100; i++)
        discovery.Receive(new DiscoveryPacket(i.ToString("x16"), 8085, "Fake").ToBytes(), from, now);
      // Full: a new PC is not taken in while the fakes are fresh...
      IPEndPoint real = new IPEndPoint(IPAddress.Parse("192.168.1.30"), 50000);
      Assert.False(discovery.Receive(new DiscoveryPacket("0011223344556677", 8085, "Office").ToBytes(), real, now));
      // ...but once they go stale it is, even if nobody asked for the list meanwhile.
      DateTime later = now + LanDiscovery.Freshness + TimeSpan.FromSeconds(1);
      Assert.True(discovery.Receive(new DiscoveryPacket("0011223344556677", 8085, "Office").ToBytes(), real, later));
      Assert.Equal("Office", Assert.Single(discovery.Found(later)).Name);
    }

    // ---- the web dashboard's files -------------------------------------------------------------

    private static string WebRoot() {
      string? root = AppContext.BaseDirectory;
      while (root != null && !File.Exists(Path.Combine(root, "OpenHardwareMonitor.slnx")))
        root = Path.GetDirectoryName(root);
      Assert.NotNull(root);
      return Path.Combine(root!, "Resources", "Web");
    }

    [Fact]
    public void EveryServedFileExistsAndNothingElseIsEmbedded() {
      string web = WebRoot();
      foreach (string file in WebAssets.Files)
        Assert.True(File.Exists(Path.Combine(web, file.Replace('/', Path.DirectorySeparatorChar))), file);
      foreach (string path in Directory.GetFiles(web, "*", SearchOption.AllDirectories)) {
        string relative = Path.GetRelativePath(web, path).Replace(Path.DirectorySeparatorChar, '/');
        Assert.Contains(relative, WebAssets.Files);
      }
    }

    [Theory]
    [InlineData("index.html", "text/html; charset=utf-8")]
    [InlineData("", "text/html; charset=utf-8")]
    [InlineData("app.js", "text/javascript; charset=utf-8")]
    [InlineData("sw.js", "text/javascript; charset=utf-8")]
    [InlineData("app.css", "text/css; charset=utf-8")]
    [InlineData("manifest.webmanifest", "application/manifest+json; charset=utf-8")]
    [InlineData("images/icon-192.png", "image/png")]
    public void ContentTypesAreCorrect(string path, string expected) {
      Assert.Equal(expected, WebAssets.ContentType(path));
    }

    [Fact]
    public void ThePolicyIsStrictAndOnlyThePageCarriesIt() {
      string csp = WebAssets.ContentSecurityPolicy;
      Assert.DoesNotContain("unsafe", csp);
      Assert.DoesNotContain("*", csp);
      Assert.DoesNotContain("http:", csp);
      foreach (string directive in new[] { "default-src 'self'", "script-src 'self'", "manifest-src 'self'",
        "worker-src 'self'", "connect-src 'self'", "frame-ancestors 'none'", "object-src 'none'" })
        Assert.Contains(directive, csp);
      Assert.True(WebAssets.NeedsPolicy("index.html"));
      Assert.True(WebAssets.NeedsPolicy(""));
      Assert.False(WebAssets.NeedsPolicy("sw.js"));
      Assert.Equal("no-cache", WebAssets.CacheControl("sw.js"));
      Assert.Equal("no-cache", WebAssets.CacheControl("manifest.webmanifest"));
      Assert.Contains(WebAssets.ExtraHeaders("sw.js"), h => h.Key == "Service-Worker-Allowed" && h.Value == "/");
    }

    [Fact]
    public void ThePageHasNoInlineScriptOrStyleAndLinksTheManifest() {
      string html = File.ReadAllText(Path.Combine(WebRoot(), "index.html"));
      Assert.DoesNotMatch(new Regex(@"<script(?![^>]*\bsrc=)[^>]*>", RegexOptions.IgnoreCase), html);
      Assert.DoesNotMatch(new Regex(@"\sstyle\s*=", RegexOptions.IgnoreCase), html);
      Assert.DoesNotMatch(new Regex(@"<style", RegexOptions.IgnoreCase), html);
      Assert.DoesNotMatch(new Regex(@"\son[a-z]+\s*=", RegexOptions.IgnoreCase), html);
      Assert.Contains("rel=\"manifest\" href=\"manifest.webmanifest\"", html);
      Assert.Contains("apple-touch-icon", html);
    }

    [Fact]
    public void TheManifestIsValidAndItsIconsExist() {
      string web = WebRoot();
      using JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(web, "manifest.webmanifest")));
      JsonElement root = manifest.RootElement;
      Assert.Equal("OHM Bench", root.GetProperty("name").GetString());
      Assert.Equal("standalone", root.GetProperty("display").GetString());
      Assert.Equal("./", root.GetProperty("start_url").GetString());
      Assert.Equal("./", root.GetProperty("scope").GetString());
      bool any192 = false, any512 = false, maskable = false;
      foreach (JsonElement icon in root.GetProperty("icons").EnumerateArray()) {
        string src = icon.GetProperty("src").GetString()!;
        Assert.Contains(src, WebAssets.Files);
        byte[] png = File.ReadAllBytes(Path.Combine(web, src.Replace('/', Path.DirectorySeparatorChar)));
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png.Take(4).ToArray());
        int width = png[16] << 24 | png[17] << 16 | png[18] << 8 | png[19];
        string sizes = icon.GetProperty("sizes").GetString()!;
        Assert.Equal(width + "x" + width, sizes);
        any192 |= sizes == "192x192";
        any512 |= sizes == "512x512";
        maskable |= icon.TryGetProperty("purpose", out JsonElement purpose) && purpose.GetString() == "maskable";
      }
      Assert.True(any192 && any512 && maskable);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("index.html", true)]
    [InlineData("view.js", true)]
    [InlineData("manifest.webmanifest", true)]
    [InlineData("images/icon-192.png", true)]
    [InlineData("i18n.json", true)]
    [InlineData("api/v1/sensors", false)]
    [InlineData("api/v1/summary", false)]
    [InlineData("data.json", false)]
    [InlineData("metrics", false)]
    [InlineData("api/v1/diagnostics.md", false)]
    [InlineData("images_icon/cpu.png", false)]
    [InlineData("INDEX.HTML", false)]
    [InlineData("../index.html", false)]
    public void OnlyTheShellLoadsWithoutTheToken(string path, bool shell) {
      Assert.Equal(shell, WebAssets.IsShellFile(path));
    }

    /// <summary>
    /// The page's pure helpers (Resources/Web/view.js) under Node's test
    /// runner, when Node is installed; tests/web/view.test.js.
    /// </summary>
    [Fact]
    public async Task TheDashboardHelpersPassTheirNodeTests() {
      string? node = null;
      foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)) {
        try {
          string candidate = Path.Combine(dir.Trim('"'), "node.exe");
          if (File.Exists(candidate)) {
            node = candidate;
            break;
          }
        } catch (ArgumentException) {
        }
      }
      if (node == null)
        return;   // Node is optional; the helpers are plain functions
      string script = Path.Combine(Path.GetDirectoryName(WebRoot())!, "..", "tests", "web", "view.test.js");
      var start = new System.Diagnostics.ProcessStartInfo(node) {
        RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
      };
      start.ArgumentList.Add("--test");
      start.ArgumentList.Add(Path.GetFullPath(script));
      using var process = System.Diagnostics.Process.Start(start)!;
      Task<string> output = process.StandardOutput.ReadToEndAsync();
      Task<string> errors = process.StandardError.ReadToEndAsync();
      using CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
      await process.WaitForExitAsync(timeout.Token);
      Assert.True(process.ExitCode == 0, await output + await errors);
    }

    [Fact]
    public void TheServiceWorkerCachesOnlyTheShell() {
      string sw = File.ReadAllText(Path.Combine(WebRoot(), "sw.js"));
      // The shell list holds only served files, and never an API path.
      Match list = Regex.Match(sw, @"const SHELL = \[(?<items>[^\]]*)\]");
      Assert.True(list.Success);
      string[] items = Regex.Matches(list.Groups["items"].Value, "'([^']*)'").Select(m => m.Groups[1].Value).ToArray();
      Assert.NotEmpty(items);
      foreach (string item in items) {
        // The page's texts are built by the server, not a file, and hold no readings either.
        Assert.True(item == "./" || WebAssets.Files.Contains(item) || item == WebAssets.LanguagePath, item);
        Assert.DoesNotContain("api", item);
      }
      // Requests outside the shell, the API among them, go to the network untouched.
      Assert.Contains("!SHELL_PATHS.has(url.pathname)) return;", sw);
      // Cache keys are paths without the query, which may hold the access token.
      Assert.Contains("const key = url.origin + url.pathname;", sw);
      Assert.DoesNotContain("put(request", sw);
      Assert.DoesNotContain("caches.match(request", sw);
    }
  }
}
