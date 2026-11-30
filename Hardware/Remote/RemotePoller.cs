/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace OpenHardwareMonitor.Hardware.Remote {

  public enum RemoteStatus {
    /// <summary>Not asked yet.</summary>
    Waiting,
    Online,
    /// <summary>No answer, or an error from the web server.</summary>
    Offline,
    /// <summary>The token was refused, or remote access is off on that PC.</summary>
    Refused,
    /// <summary>It answered, but not with a summary this version can read.</summary>
    Incompatible
  }

  /// <summary>The answer to one request; StatusCode 0 when there was none.</summary>
  public sealed class RemoteFetchResult {
    public int StatusCode { get; init; }
    public byte[]? Body { get; init; }
    public string? Error { get; init; }
  }

  /// <summary>Fetches a URL from another PC; replaced by a fake in the tests.</summary>
  public interface IRemoteFetcher {
    Task<RemoteFetchResult> GetAsync(Uri uri, string token, CancellationToken cancellation);
  }

  /// <summary>
  /// HttpClient for the LAN: no proxy (the other PC is local), no cookies,
  /// no redirects (a redirect could carry the token elsewhere), a short
  /// connect timeout, a total timeout, and a size cap enforced while reading.
  /// The token goes in the Authorization header rather than the URL.
  /// </summary>
  public sealed class HttpRemoteFetcher : IRemoteFetcher, IDisposable {

    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan TotalTimeout = TimeSpan.FromSeconds(4);

    private readonly HttpClient client;
    private readonly int maxBytes;

    public HttpRemoteFetcher(int maxBytes = RemoteLimits.MaxSummaryBytes) {
      this.maxBytes = maxBytes;
      SocketsHttpHandler handler = new SocketsHttpHandler {
        UseProxy = false,
        UseCookies = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        ConnectTimeout = ConnectTimeout,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
        MaxResponseHeadersLength = 16,   // KB
        MaxConnectionsPerServer = 2
      };
      client = new HttpClient(handler) { Timeout = TotalTimeout };
      client.DefaultRequestHeaders.UserAgent.ParseAdd("OHM-Bench");
      client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public async Task<RemoteFetchResult> GetAsync(Uri uri, string token, CancellationToken cancellation) {
      // HttpClient.Timeout ends when the headers arrive (ResponseHeadersRead);
      // this one also bounds reading the body, so a PC that trickles its
      // answer a byte at a time cannot hold the request open.
      using (CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
      using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, uri)) {
        deadline.CancelAfter(TotalTimeout);
        CancellationToken reading = deadline.Token;
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try {
          using (HttpResponseMessage response = await client.SendAsync(request,
            HttpCompletionOption.ResponseHeadersRead, reading).ConfigureAwait(false)) {
            int status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
              return new RemoteFetchResult { StatusCode = status };
            long? length = response.Content.Headers.ContentLength;
            if (length.HasValue && length.Value > maxBytes)
              return new RemoteFetchResult { StatusCode = status, Error = "The answer was too large." };
            using (Stream stream = await response.Content.ReadAsStreamAsync(reading).ConfigureAwait(false)) {
              byte[] buffer = new byte[maxBytes + 1];
              int total = 0, read;
              while (total < buffer.Length &&
                (read = await stream.ReadAsync(buffer.AsMemory(total), reading).ConfigureAwait(false)) > 0)
                total += read;
              if (total > maxBytes)
                return new RemoteFetchResult { StatusCode = status, Error = "The answer was too large." };
              Array.Resize(ref buffer, total);
              return new RemoteFetchResult { StatusCode = status, Body = buffer };
            }
          }
        } catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) {
          return new RemoteFetchResult { Error = "No answer in time." };
        } catch (HttpRequestException ex) {
          return new RemoteFetchResult { Error = Describe(ex) };
        } catch (IOException) {
          return new RemoteFetchResult { Error = "The connection was interrupted." };
        }
      }
    }

    private static string Describe(HttpRequestException ex) {
      if (ex.InnerException is System.Net.Sockets.SocketException socket) {
        switch (socket.SocketErrorCode) {
          case System.Net.Sockets.SocketError.ConnectionRefused:
            return "Nothing answers on that port. Is the web server running?";
          case System.Net.Sockets.SocketError.HostNotFound:
          case System.Net.Sockets.SocketError.NoData:
            return "The address was not found.";
          case System.Net.Sockets.SocketError.TimedOut:
          case System.Net.Sockets.SocketError.HostUnreachable:
          case System.Net.Sockets.SocketError.NetworkUnreachable:
            return "The PC cannot be reached. Is it on, and is the port allowed through its firewall?";
        }
      }
      return "The connection failed.";
    }

    public void Dispose() {
      client.Dispose();
    }
  }

  /// <summary>What is known about one PC; a fresh copy after each poll.</summary>
  public sealed record RemotePeerState {
    public RemotePeer Peer { get; init; } = null!;
    public RemoteStatus Status { get; init; }
    /// <summary>The last summary that was read, kept while the PC is offline.</summary>
    public RemoteSummary? Summary { get; init; }
    public DateTime? LastSuccessUtc { get; init; }
    /// <summary>Why the last poll failed, for display; null after a success.</summary>
    public string? Problem { get; init; }
    public int Failures { get; init; }
    public DateTime NextPollUtc { get; init; }
  }

  /// <summary>
  /// Asks each PC for its summary every five seconds. A PC that does not
  /// answer is asked less often (10, 20, 40, then every 60 seconds) so an
  /// offline PC costs nothing, and again at once when the page opens.
  /// Requests to different PCs run side by side; one PC is never asked
  /// twice at the same time. Runs only while started (the PCs page is open).
  /// </summary>
  public sealed class RemotePoller : IDisposable {

    public const string SummaryPath = "api/v1/summary";
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(60);

    private readonly object sync = new object();
    private readonly IRemoteFetcher fetcher;
    private readonly Func<DateTime> clock;
    private readonly Dictionary<string, RemotePeerState> states = new Dictionary<string, RemotePeerState>();
    private readonly HashSet<string> busy = new HashSet<string>();
    private readonly List<string> order = new List<string>();
    private Timer? timer;
    private CancellationTokenSource cancellation = new CancellationTokenSource();
    private bool disposed;

    public RemotePoller(IRemoteFetcher fetcher, Func<DateTime>? clock = null) {
      this.fetcher = fetcher;
      this.clock = clock ?? (() => DateTime.UtcNow);
    }

    /// <summary>Raised on a worker thread after a PC's state changed.</summary>
    public event EventHandler? Changed;

    /// <summary>The wait before the next poll after a number of failures in a row.</summary>
    public static TimeSpan Backoff(int failures) {
      if (failures <= 0)
        return Interval;
      double seconds = Interval.TotalSeconds * Math.Pow(2, Math.Min(failures, 10));
      return TimeSpan.FromSeconds(Math.Min(seconds, MaxBackoff.TotalSeconds));
    }

    /// <summary>Replaces the list, keeping what is known about PCs still in it.</summary>
    public void SetPeers(IEnumerable<RemotePeer> peers) {
      lock (sync) {
        Dictionary<string, RemotePeerState> previous = new Dictionary<string, RemotePeerState>(states);
        states.Clear();
        order.Clear();
        foreach (RemotePeer peer in peers) {
          if (states.ContainsKey(peer.Id))
            continue;
          RemotePeerState state = previous.TryGetValue(peer.Id, out RemotePeerState? old) &&
            old.Peer.Host == peer.Host && old.Peer.Port == peer.Port && old.Peer.Token == peer.Token
            ? old with { Peer = peer }
            : new RemotePeerState { Peer = peer, NextPollUtc = DateTime.MinValue };
          states[peer.Id] = state;
          order.Add(peer.Id);
        }
      }
      Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The PCs in the order they were added.</summary>
    public IReadOnlyList<RemotePeerState> Snapshot() {
      lock (sync) {
        List<RemotePeerState> result = new List<RemotePeerState>(order.Count);
        foreach (string id in order)
          result.Add(states[id]);
        return result;
      }
    }

    /// <summary>Asks every PC on the next tick, whatever its backoff.</summary>
    public void PollSoon() {
      lock (sync)
        foreach (string id in order)
          states[id] = states[id] with { NextPollUtc = DateTime.MinValue };
    }

    public bool IsRunning {
      get {
        lock (sync)
          return timer != null;
      }
    }

    public void Start() {
      lock (sync) {
        if (disposed || timer != null)
          return;
        if (cancellation.IsCancellationRequested) {
          cancellation.Dispose();
          cancellation = new CancellationTokenSource();
        }
        timer = new Timer(_ => { _ = PollDueAsync(); }, null, TimeSpan.Zero, TimeSpan.FromSeconds(1));
      }
    }

    /// <summary>Stops polling and cancels requests in flight.</summary>
    public void Stop() {
      lock (sync) {
        timer?.Dispose();
        timer = null;
        cancellation.Cancel();
      }
    }

    /// <summary>Polls every PC whose time has come; completes when they have answered.</summary>
    public Task PollDueAsync() {
      DateTime now = clock();
      List<RemotePeerState> due = new List<RemotePeerState>();
      CancellationToken token;
      lock (sync) {
        if (disposed)
          return Task.CompletedTask;
        token = cancellation.Token;
        foreach (string id in order) {
          RemotePeerState state = states[id];
          if (state.NextPollUtc <= now && busy.Add(id))
            due.Add(state);
        }
      }
      if (due.Count == 0)
        return Task.CompletedTask;
      Task[] tasks = new Task[due.Count];
      for (int i = 0; i < due.Count; i++)
        tasks[i] = PollAsync(due[i], token);
      return Task.WhenAll(tasks);
    }

    private async Task PollAsync(RemotePeerState state, CancellationToken token) {
      RemoteFetchResult result;
      try {
        result = await fetcher.GetAsync(new Uri(state.Peer.BaseUri, SummaryPath), state.Peer.Token, token)
          .ConfigureAwait(false);
      } catch (OperationCanceledException) {
        lock (sync)
          busy.Remove(state.Peer.Id);
        return;
      } catch (Exception ex) when (ex is HttpRequestException || ex is IOException ||
        ex is InvalidOperationException || ex is UriFormatException) {
        result = new RemoteFetchResult { Error = "The connection failed." };
      } catch (Exception) {
        // Anything else must not leave this PC marked as being asked for good.
        result = new RemoteFetchResult { Error = "The connection failed." };
      }

      DateTime now = clock();
      lock (sync) {
        busy.Remove(state.Peer.Id);
        if (!states.TryGetValue(state.Peer.Id, out RemotePeerState? current) || current.Peer.Token != state.Peer.Token ||
          current.Peer.Host != state.Peer.Host || current.Peer.Port != state.Peer.Port)
          return;   // removed or changed while asking
        states[state.Peer.Id] = Apply(current, result, now);
      }
      Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The next state after an answer (or none).</summary>
    public static RemotePeerState Apply(RemotePeerState state, RemoteFetchResult result, DateTime now) {
      if (result.StatusCode == 200 && result.Body != null && result.Error == null) {
        RemoteSummary? summary = RemoteSummaryParser.Parse(result.Body, out string? error);
        if (summary != null)
          return state with {
            Status = RemoteStatus.Online, Summary = summary, LastSuccessUtc = now, Problem = null,
            Failures = 0, NextPollUtc = now + Interval
          };
        return Failed(state, RemoteStatus.Incompatible, error ?? "The answer could not be read.", now);
      }
      switch (result.StatusCode) {
        case 401:
          return Failed(state, RemoteStatus.Refused, "The pairing code was refused. Pair again with the " +
            "code shown on that PC.", now);
        case 403:
          return Failed(state, RemoteStatus.Refused, "That PC does not allow connections from other devices.", now);
        case 404:
          return Failed(state, RemoteStatus.Incompatible, "That PC runs an older OHM Bench without the " +
            "summary. Update it to see it here.", now);
        case 0:
          return Failed(state, RemoteStatus.Offline, result.Error ?? "No answer.", now);
        default:
          return Failed(state, RemoteStatus.Offline, result.Error ?? "The web server answered with error " +
            result.StatusCode + ".", now);
      }
    }

    private static RemotePeerState Failed(RemotePeerState state, RemoteStatus status, string problem, DateTime now) {
      int failures = state.Failures + 1;
      return state with {
        Status = status, Problem = problem, Failures = failures, NextPollUtc = now + Backoff(failures)
      };
    }

    public void Dispose() {
      lock (sync) {
        if (disposed)
          return;
        disposed = true;
      }
      Stop();
      cancellation.Dispose();
    }
  }
}
