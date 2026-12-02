/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using System;
using System.Security.Cryptography;
using System.Text;

namespace OpenHardwareMonitor.Hardware.Remote {

  /// <summary>What the web server does with a request.</summary>
  public enum WebAccessResult {
    Granted,
    /// <summary>From another device while connections from other devices are off.</summary>
    RemoteDisabled,
    /// <summary>From another device without the right access token (pairing code).</summary>
    TokenRequired
  }

  /// <summary>
  /// Who may read the web server (Utilities/HttpServer.cs), and its access
  /// token, which the pairing dialog shows as the pairing code.
  /// </summary>
  public static class WebAccess {

    public const string TokenSetting = "webServer.accessToken";

    /// <summary>32 hex characters, 128 bits.</summary>
    private const int TokenBytes = 16;

    /// <param name="peerIsLocal">The connection comes from this PC (HttpListenerRequest.IsLocal).</param>
    /// <param name="url">The request address, built from its Host header; null when it could not be read.</param>
    /// <param name="queryToken">The token= query value, if any.</param>
    /// <param name="authorization">The Authorization header, if any ("Bearer &lt;token&gt;").</param>
    public static WebAccessResult Decide(bool peerIsLocal, Uri? url, bool allowRemote,
      string? queryToken, string? authorization, string accessToken) {
      // Local means both a loopback peer AND a loopback Host header. Checking
      // the peer alone is not enough in remote mode: with DNS rebinding, a web
      // page the user visits can make their own browser send requests from
      // this machine under an attacker's host name.
      if (peerIsLocal && url != null && url.IsLoopback)
        return WebAccessResult.Granted;

      if (!allowRemote)
        return WebAccessResult.RemoteDisabled;

      string? supplied = queryToken;
      if (supplied == null && authorization != null &&
        authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        supplied = authorization.Substring(7).Trim();

      if (!string.IsNullOrEmpty(accessToken) && supplied != null &&
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(supplied),
          Encoding.UTF8.GetBytes(accessToken)))
        return WebAccessResult.Granted;

      return WebAccessResult.TokenRequired;
    }

    /// <summary>The stored token; a new one when there is none or it is too short.</summary>
    public static string LoadOrCreateToken(ISettings settings) {
      if (settings == null)
        throw new ArgumentNullException(nameof(settings));
      string token = settings.GetValue(TokenSetting, "");
      return token.Length < TokenBytes * 2 ? NewToken(settings) : token;
    }

    /// <summary>Makes, stores and returns a new token; the previous one stops working.</summary>
    public static string NewToken(ISettings settings) {
      if (settings == null)
        throw new ArgumentNullException(nameof(settings));
      string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(TokenBytes)).ToLowerInvariant();
      settings.SetValue(TokenSetting, token);
      return token;
    }
  }
}
