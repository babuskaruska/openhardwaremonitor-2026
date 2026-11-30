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
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace OpenHardwareMonitor.Hardware.Notifications {

  /// <summary>The outcome of one send. The text never contains a token or a webhook's path.</summary>
  public sealed class SendResult {
    public SendResult(bool ok, string message, int? status = null) {
      Ok = ok;
      Message = message;
      Status = status;
    }

    public bool Ok { get; }
    public string Message { get; }
    public int? Status { get; }
  }

  /// <summary>Sends a request; a fake in tests.</summary>
  public interface INotificationSender {
    /// <summary>Must not throw for network failures; returns a result instead.</summary>
    Task<SendResult> SendAsync(NotificationRequest request, CancellationToken cancellation);
  }

  /// <summary>
  /// Sends notifications over HTTPS with strict limits: a 10-second
  /// timeout, at most <see cref="NotificationPayloads.MaxBodyBytes"/> out
  /// and <see cref="MaxResponseBytes"/> read back, no cookies, no proxy
  /// credentials, and redirects followed by hand only when they keep the
  /// POST (307 and 308), only to the same host and never from HTTPS to HTTP
  /// (at most three).
  /// </summary>
  public sealed class HttpNotificationSender : INotificationSender, IDisposable {

    public const int MaxResponseBytes = 8 * 1024;
    public const int MaxRedirects = 3;
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly HttpClient client;
    private readonly TimeSpan deadline;

    public HttpNotificationSender() : this(null) { }

    /// <summary>With a handler of the test's own (a fake server) and, for the tests, a shorter deadline.</summary>
    internal HttpNotificationSender(HttpMessageHandler? handler, TimeSpan? deadline = null) {
      this.deadline = deadline ?? Timeout;
      handler ??= new SocketsHttpHandler {
        AllowAutoRedirect = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(6),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        MaxResponseHeadersLength = 32,   // kilobytes
        AutomaticDecompression = DecompressionMethods.None
      };
      client = new HttpClient(handler) {
        Timeout = this.deadline,
        MaxResponseContentBufferSize = MaxResponseBytes
      };
      Version? version = typeof(HttpNotificationSender).Assembly.GetName().Version;
      client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("OpenHardwareMonitor",
        version != null ? version.ToString(3) : "1.0"));
    }

    public async Task<SendResult> SendAsync(NotificationRequest request, CancellationToken cancellation) {
      if (request.Body.Length > NotificationPayloads.MaxBodyBytes)
        return new SendResult(false, "The message is too large to send.");
      Uri uri = request.Uri;
      string host = NotificationUrlPolicy.Describe(uri);
      // HttpClient.Timeout stops at the headers (ResponseHeadersRead) and
      // restarts on every redirect; this bounds the whole send, reading the
      // answer included, so a server that trickles its answer cannot hold
      // the queue (later alerts wait behind this one).
      using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
      bounded.CancelAfter(deadline);
      CancellationToken token = bounded.Token;
      try {
        for (int hop = 0; hop <= MaxRedirects; hop++) {
          using (HttpRequestMessage message = new HttpRequestMessage(HttpMethod.Post, uri)) {
            ByteArrayContent content = new ByteArrayContent(request.Body);
            content.Headers.ContentType = MediaTypeHeaderValue.Parse(request.ContentType + "; charset=utf-8");
            message.Content = content;
            foreach (KeyValuePair<string, string> header in request.Headers)
              message.Headers.TryAddWithoutValidation(header.Key, header.Value);
            using (HttpResponseMessage response = await client.SendAsync(message,
              HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false)) {
              int status = (int)response.StatusCode;
              if (status >= 300 && status < 400 && !IsRepeatableRedirect(status))
                // 301, 302 and 303 tell a client to repeat a POST as a GET
                // (or leave it undefined); re-posting the alert there could
                // send it twice or to a page that was never meant to take it.
                return new SendResult(false, host + " moved the address (" +
                  status.ToString(CultureInfo.InvariantCulture) + "); not followed. Enter the new address.", status);
              if (status >= 300 && status < 400 && response.Headers.Location != null) {
                Uri next = response.Headers.Location.IsAbsoluteUri ? response.Headers.Location
                  : new Uri(uri, response.Headers.Location);
                if (!NotificationUrlPolicy.IsAllowedRedirect(uri, next))
                  return new SendResult(false, host + " redirected to another address; not followed.", status);
                uri = next;
                continue;
              }
              // Read a little of the answer, never more, for the error text.
              string body = await ReadCapped(response, token).ConfigureAwait(false);
              if (response.IsSuccessStatusCode)
                return new SendResult(true, "Delivered to " + host + ".", status);
              return new SendResult(false, DescribeStatus(host, status, body), status);
            }
          }
        }
        return new SendResult(false, host + " redirected too many times.");
      } catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) {
        return new SendResult(false, host + " did not answer in time.");
      } catch (HttpRequestException ex) {
        return new SendResult(false, "Could not reach " + host + DescribeNetwork(ex) + ".");
      } catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is FormatException) {
        return new SendResult(false, "Could not send to " + host + ".");
      }
    }

    /// <summary>
    /// Only 307 and 308 promise that the same POST may be sent again to the
    /// new address; every other redirect is reported, not followed.
    /// </summary>
    internal static bool IsRepeatableRedirect(int status) {
      return status == 307 || status == 308;
    }

    private static async Task<string> ReadCapped(HttpResponseMessage response, CancellationToken cancellation) {
      try {
        using (Stream stream = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false)) {
          byte[] buffer = new byte[1024];
          int total = 0;
          while (total < buffer.Length) {
            int n = await stream.ReadAsync(buffer, total, buffer.Length - total, cancellation).ConfigureAwait(false);
            if (n <= 0)
              break;
            total += n;
          }
          return System.Text.Encoding.UTF8.GetString(buffer, 0, total);
        }
      } catch (Exception ex) when (ex is IOException || ex is HttpRequestException) {
        return "";
      }
    }

    internal static string DescribeStatus(string host, int status, string body) {
      string code = status.ToString(CultureInfo.InvariantCulture);
      switch (status) {
        case 401:
        case 403:
          return host + " refused the token (" + code + "). Check the token or access rights.";
        case 404:
          return host + " does not know this address (404). Check the topic, webhook or service name.";
        case 413:
          return host + " found the message too large (413).";
        case 429:
          return host + " asks to slow down (429); later messages are sent as usual.";
        default:
          return host + " answered " + code + (status >= 500 ? ", a problem on its side." : ".");
      }
    }

    private static string DescribeNetwork(HttpRequestException ex) {
      if (ex.InnerException is System.Security.Authentication.AuthenticationException)
        return " (its certificate is not trusted)";
      if (ex.InnerException is System.Net.Sockets.SocketException socket) {
        switch (socket.SocketErrorCode) {
          case System.Net.Sockets.SocketError.HostNotFound:
          case System.Net.Sockets.SocketError.NoData:
            return " (the name was not found)";
          case System.Net.Sockets.SocketError.ConnectionRefused:
            return " (nothing is listening there)";
          case System.Net.Sockets.SocketError.TimedOut:
            return " (no answer)";
        }
      }
      return "";
    }

    public void Dispose() {
      client.Dispose();
    }
  }
}
