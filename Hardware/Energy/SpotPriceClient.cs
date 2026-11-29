/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace OpenHardwareMonitor.Hardware.Energy {

  /// <summary>
  /// Downloads day-ahead prices from the two free services that need no
  /// account or key: Elering's dashboard API (Estonia's grid operator; EE,
  /// LV, LT and FI) and Energy-Charts (Fraunhofer ISE; most European
  /// zones). The requests carry only the zone and the dates, and a plain
  /// user agent with the program's name and version.
  /// </summary>
  internal static class SpotPriceClient {

    public const string EleringBase = "https://dashboard.elering.ee/api/nps/price";
    public const string EnergyChartsBase = "https://api.energy-charts.info/price";

    private static readonly Lazy<HttpClient> client = new Lazy<HttpClient>(Create);

    private static HttpClient Create() {
      HttpClient http = new HttpClient(new SocketsHttpHandler {
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        AutomaticDecompression = System.Net.DecompressionMethods.All
      }) {
        Timeout = TimeSpan.FromSeconds(20),
        MaxResponseContentBufferSize = 4 * 1024 * 1024
      };
      Version? version = typeof(SpotPriceClient).Assembly.GetName().Version;
      http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("OpenHardwareMonitor",
        version != null ? version.ToString(3) : "1.0"));
      http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
      return http;
    }

    public static async Task<string> GetStringAsync(Uri uri, CancellationToken cancellation) {
      using (HttpResponseMessage response = await client.Value.GetAsync(uri, cancellation).ConfigureAwait(false)) {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
      }
    }

    /// <summary>Elering: start and end in UTC, the end inclusive, so it stops a millisecond short.</summary>
    public static Uri EleringUri(string area, DateTime fromUtc, DateTime toUtc) {
      return new Uri(EleringBase + "?start=" + Iso(fromUtc, true) + "&end=" + Iso(toUtc.AddMilliseconds(-1), true));
    }

    /// <summary>Energy-Charts: bzn is the zone; start and end in UTC.</summary>
    public static Uri EnergyChartsUri(string bzn, DateTime fromUtc, DateTime toUtc) {
      return new Uri(EnergyChartsBase + "?bzn=" + Uri.EscapeDataString(bzn) + "&start=" + Iso(fromUtc, false) +
        "&end=" + Iso(toUtc.AddMinutes(-15), false));
    }

    private static string Iso(DateTime utc, bool milliseconds) {
      return DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString(milliseconds ? "yyyy-MM-dd'T'HH:mm:ss.fff'Z'"
        : "yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture);
    }
  }
}
