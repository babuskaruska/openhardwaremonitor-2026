/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>
  /// Where releases come from. The repository was renamed from
  /// babuskaruska/openhardwaremonitor-2026 to babuskaruska/ohm-bench with
  /// 1.1.3, so both names are trusted: the new one is asked first, the old
  /// one when the new one answers 404 (a build made before the rename on
  /// GitHub; after it, GitHub answers the old name with a 301 to the new
  /// one, which is followed). Download and release page addresses of either
  /// repository are accepted; anything else, including look-alike names,
  /// is not.
  /// </summary>
  public static class ReleaseRepository {

    public const string Owner = "babuskaruska";
    public const string OldName = "openhardwaremonitor-2026";
    public const string NewName = "ohm-bench";

    /// <summary>The repository asked first, and used in links and the User-Agent.</summary>
    public const string Primary = Owner + "/" + NewName;
    /// <summary>The name up to 1.1.2, asked when the new one answers 404.</summary>
    public const string Previous = Owner + "/" + OldName;

    public const string ApiHost = "api.github.com";

    /// <summary>Owner/name of every trusted repository, the one asked first first.</summary>
    public static readonly IReadOnlyList<string> Trusted = new[] { Primary, Previous };

    /// <summary>"https://api.github.com/repos/owner/name" of each trusted repository.</summary>
    public static IEnumerable<string> ApiBases() {
      foreach (string repository in Trusted)
        yield return "https://" + ApiHost + "/repos/" + repository;
    }

    /// <summary>True for an https github.com address under "/owner/name/<paramref name="section"/>/" of a trusted repository.</summary>
    internal static bool IsGitHubPath(string? url, string section) {
      if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
        uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort ||
        !string.IsNullOrEmpty(uri.UserInfo) ||
        !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        return false;
      foreach (string repository in Trusted)
        if (uri.AbsolutePath.StartsWith("/" + repository + "/" + section + "/",
          StringComparison.OrdinalIgnoreCase))
          return true;
      return false;
    }

    /// <summary>A release asset address: https://github.com/owner/name/releases/download/…</summary>
    public static bool IsTrustedDownload(string? url) {
      return IsGitHubPath(url, "releases/download");
    }

    /// <summary>A release page address: https://github.com/owner/name/releases/…</summary>
    public static bool IsTrustedReleasePage(string? url) {
      return IsGitHubPath(url, "releases");
    }

    /// <summary>
    /// True when an API answer may be followed to <paramref name="location"/>:
    /// GitHub moves a renamed repository's API to
    /// https://api.github.com/repositories/&lt;id&gt;/…, so any https address on
    /// api.github.com is accepted, nothing else.
    /// </summary>
    public static bool IsTrustedApiRedirect(Uri? location) {
      return location != null && location.IsAbsoluteUri &&
        location.Scheme == Uri.UriSchemeHttps && location.IsDefaultPort &&
        string.IsNullOrEmpty(location.UserInfo) &&
        string.Equals(location.Host, ApiHost, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The status codes that move a resource.</summary>
    internal static bool IsRedirect(int status) {
      return status == 301 || status == 302 || status == 303 || status == 307 || status == 308;
    }

    /// <summary>Hops followed at most; GitHub uses one for a rename.</summary>
    internal const int MaxRedirects = 5;

    /// <summary>
    /// GETs <paramref name="path"/> (for example "/releases/latest") from the
    /// API of the first trusted repository that does not answer 404, following
    /// redirects within api.github.com. The caller disposes the response and
    /// checks its status.
    /// </summary>
    /// <param name="createRequest">Builds the request for an absolute address, with its headers.</param>
    /// <param name="redirectError">The exception for a redirect that is not followed.</param>
    internal static async Task<HttpResponseMessage> GetFromApiAsync(HttpClient client,
      string path, Func<string, HttpRequestMessage> createRequest,
      Func<string, Exception> redirectError, CancellationToken token) {
      HttpResponseMessage? response = null;
      foreach (string apiBase in ApiBases()) {
        response?.Dispose();
        response = await GetFollowingApiRedirectsAsync(client, apiBase + path, createRequest,
          redirectError, token).ConfigureAwait(false);
        if ((int)response.StatusCode != 404)
          return response;
      }
      return response!;
    }

    private static async Task<HttpResponseMessage> GetFollowingApiRedirectsAsync(
      HttpClient client, string url, Func<string, HttpRequestMessage> createRequest,
      Func<string, Exception> redirectError, CancellationToken token) {
      Uri current = new Uri(url);
      for (int hop = 0; ; hop++) {
        HttpResponseMessage response;
        using (HttpRequestMessage request = createRequest(current.AbsoluteUri))
          response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
            token).ConfigureAwait(false);
        if (!IsRedirect((int)response.StatusCode))
          return response;
        Uri? location = response.Headers.Location;
        response.Dispose();
        if (location != null && !location.IsAbsoluteUri)
          location = new Uri(current, location);
        if (hop >= MaxRedirects || !IsTrustedApiRedirect(location))
          throw redirectError("GitHub redirected the request to an unexpected address.");
        current = location!;
      }
    }
  }
}
