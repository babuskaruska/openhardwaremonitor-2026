/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Net;
using System.Net.Sockets;

namespace OpenHardwareMonitor.Hardware.Notifications {

  /// <summary>The verdict on an address the user typed.</summary>
  public sealed class UrlCheck {
    internal UrlCheck(Uri? uri, string? error, string? warning) {
      Uri = uri;
      Error = error;
      Warning = warning;
    }

    /// <summary>The parsed address, or null when it is refused.</summary>
    public Uri? Uri { get; }
    /// <summary>Why it is refused, for the dialog; null when it is accepted.</summary>
    public string? Error { get; }
    /// <summary>A caution for an accepted address (plain HTTP on the local network).</summary>
    public string? Warning { get; }
    public bool Ok { get { return Uri != null; } }
  }

  /// <summary>
  /// Which addresses notifications may go to. HTTPS always; plain HTTP only
  /// to an address on the local network (a private or link-local IP,
  /// localhost, a single-label name or a .local, .lan, .home.arpa or
  /// .internal name), with a warning, because anyone on the way could read
  /// or change it. No user name or password in the address (tokens go in
  /// their own field, stored encrypted), no fragments, nothing but http and
  /// https. A redirect is followed only to the same host, never from HTTPS
  /// to HTTP.
  /// </summary>
  public static class NotificationUrlPolicy {

    public const int MaxLength = 2048;

    public static UrlCheck Check(string? text) {
      string value = (text ?? "").Trim();
      if (value.Length == 0)
        return new UrlCheck(null, "Enter an address.", null);
      if (value.Length > MaxLength)
        return new UrlCheck(null, "The address is too long.", null);
      if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri))
        return new UrlCheck(null, "This is not a complete address. It starts with https://.", null);
      if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
        return new UrlCheck(null, "Only https:// addresses are allowed (http:// on your own network).", null);
      if (uri.UserInfo.Length > 0)
        return new UrlCheck(null, "Leave the user name and password out of the address; put a token in its own field.", null);
      if (uri.Fragment.Length > 0)
        return new UrlCheck(null, "Leave out the part after #.", null);
      if (string.IsNullOrEmpty(uri.Host))
        return new UrlCheck(null, "The address has no host name.", null);
      if (uri.Scheme == Uri.UriSchemeHttp) {
        if (!IsLocalNetwork(uri))
          return new UrlCheck(null, "Use https://. Plain http:// is allowed only for an address on your own network.", null);
        return new UrlCheck(uri, null, "Plain http:// is not encrypted: anyone on your network could read these " +
          "messages and the token. Use it only at home.");
      }
      return new UrlCheck(uri, null, null);
    }

    /// <summary>True for an address on the local network (see the class summary).</summary>
    public static bool IsLocalNetwork(Uri uri) {
      if (uri == null)
        return false;
      if (uri.IsLoopback)
        return true;
      string host = uri.IdnHost.TrimEnd('.');
      if (uri.HostNameType == UriHostNameType.IPv4 || uri.HostNameType == UriHostNameType.IPv6) {
        if (!IPAddress.TryParse(host.Trim('[', ']'), out IPAddress? address))
          return false;
        return IsPrivate(address);
      }
      string lower = host.ToLowerInvariant();
      if (lower == "localhost" || lower.EndsWith(".localhost", StringComparison.Ordinal))
        return true;
      if (lower.IndexOf('.') < 0)
        return true;   // a single-label name only resolves on the local network
      foreach (string suffix in new[] { ".local", ".lan", ".home.arpa", ".internal", ".home", ".localdomain" })
        if (lower.EndsWith(suffix, StringComparison.Ordinal))
          return true;
      return false;
    }

    /// <summary>Private, loopback, link-local or unique-local addresses.</summary>
    public static bool IsPrivate(IPAddress address) {
      if (IPAddress.IsLoopback(address))
        return true;
      if (address.IsIPv4MappedToIPv6)
        address = address.MapToIPv4();
      if (address.AddressFamily == AddressFamily.InterNetwork) {
        byte[] b = address.GetAddressBytes();
        return b[0] == 10 ||
          (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
          (b[0] == 192 && b[1] == 168) ||
          (b[0] == 169 && b[1] == 254) ||
          (b[0] == 100 && b[1] >= 64 && b[1] <= 127);   // carrier-grade NAT, Tailscale
      }
      if (address.AddressFamily == AddressFamily.InterNetworkV6) {
        if (address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal || address.IsIPv6SiteLocal)
          return true;
      }
      return false;
    }

    /// <summary>
    /// Whether a redirect from <paramref name="from"/> to <paramref name="to"/>
    /// may be followed: the same host, and not from HTTPS down to HTTP.
    /// </summary>
    public static bool IsAllowedRedirect(Uri from, Uri to) {
      if (from == null || to == null || !to.IsAbsoluteUri)
        return false;
      if (!string.Equals(from.IdnHost, to.IdnHost, StringComparison.OrdinalIgnoreCase))
        return false;
      if (from.Scheme == Uri.UriSchemeHttps && to.Scheme != Uri.UriSchemeHttps)
        return false;
      return to.Scheme == Uri.UriSchemeHttps || to.Scheme == Uri.UriSchemeHttp;
    }

    /// <summary>
    /// The host only, for the status line and the log: a webhook's path and
    /// query hold its secret, so they are never shown.
    /// </summary>
    public static string Describe(Uri? uri) {
      if (uri == null)
        return "not set";
      return uri.IsDefaultPort ? uri.Host : uri.Host + ":" + uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
  }
}
