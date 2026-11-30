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
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.Hardware.Notifications {

  /// <summary>The outcome of one send. The text never contains a token or a webhook's path.</summary>
  public sealed class SendResult {
    public SendResult(bool ok, string message, int? status = null) : this(ok, message, status, null) { }

    private SendResult(bool ok, string message, int? status, string? display) {
      Ok = ok;
      Message = message;
      Status = status;
      Display = display ?? message;
    }

    /// <summary>
    /// A result whose text is built twice: in English for <see cref="Message"/>
    /// (the log) and in the interface language for <see cref="Display"/>.
    /// </summary>
    public static SendResult Make(bool ok, Func<string> text, int? status = null) {
      string english;
      using (Translations.Scope(Catalog.English))
        english = text();
      return new SendResult(ok, english, status, Translations.Current.IsSource ? english : text());
    }

    public bool Ok { get; }
    /// <summary>In English, for the log.</summary>
    public string Message { get; }
    /// <summary><see cref="Message"/> in the interface language, for the settings and Trust pages.</summary>
    public string Display { get; }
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
        return SendResult.Make(false, () => Tr("The message is too large to send."));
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
                return SendResult.Make(false, () => TrF("{0} moved the address ({1}); not followed. Enter the new address.",
                  host, status.ToString(CultureInfo.InvariantCulture)), status);
              if (status >= 300 && status < 400 && response.Headers.Location != null) {
                Uri next = response.Headers.Location.IsAbsoluteUri ? response.Headers.Location
                  : new Uri(uri, response.Headers.Location);
                if (!NotificationUrlPolicy.IsAllowedRedirect(uri, next))
                  return SendResult.Make(false, () => TrF("{0} redirected to another address; not followed.", host), status);
                uri = next;
                continue;
              }
              // Read a little of the answer, never more, for the error text.
              string body = await ReadCapped(response, token).ConfigureAwait(false);
              if (response.IsSuccessStatusCode)
                return SendResult.Make(true, () => TrF("Delivered to {0}.", host), status);
              return SendResult.Make(false, () => DescribeStatus(host, status, body), status);
            }
          }
        }
        return SendResult.Make(false, () => TrF("{0} redirected too many times.", host));
      } catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) {
        return SendResult.Make(false, () => TrF("{0} did not answer in time.", host));
      } catch (HttpRequestException ex) {
        return SendResult.Make(false, () => DescribeNetwork(host, ex));
      } catch (Exception ex) when (ex is IOException || ex is InvalidOperationException || ex is FormatException) {
        return SendResult.Make(false, () => TrF("Could not send to {0}.", host));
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
          return TrF("{0} refused the token ({1}). Check the token or access rights.", host, code);
        case 404:
          return TrF("{0} does not know this address (404). Check the topic, webhook or service name.", host);
        case 413:
          return TrF("{0} found the message too large (413).", host);
        case 429:
          return TrF("{0} asks to slow down (429); later messages are sent as usual.", host);
        default:
          return status >= 500 ? TrF("{0} answered {1}, a problem on its side.", host, code) : TrF("{0} answered {1}.", host, code);
      }
    }

    private static string DescribeNetwork(string host, HttpRequestException ex) {
      if (ex.InnerException is System.Security.Authentication.AuthenticationException)
        return TrF("Could not reach {0} (its certificate is not trusted).", host);
      if (ex.InnerException is System.Net.Sockets.SocketException socket) {
        switch (socket.SocketErrorCode) {
          case System.Net.Sockets.SocketError.HostNotFound:
          case System.Net.Sockets.SocketError.NoData:
            return TrF("Could not reach {0} (the name was not found).", host);
          case System.Net.Sockets.SocketError.ConnectionRefused:
            return TrF("Could not reach {0} (nothing is listening there).", host);
          case System.Net.Sockets.SocketError.TimedOut:
            return TrF("Could not reach {0} (no answer).", host);
        }
      }
      return TrF("Could not reach {0}.", host);
    }

    public void Dispose() {
      client.Dispose();
    }
  }
}
