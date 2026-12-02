/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using System;
using OpenHardwareMonitor.Hardware.Remote;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The web server's access check: this PC is let in, another device only
  /// with connections from other devices turned on and the right pairing code;
  /// a DNS-rebinding page on this PC counts as another device. And the
  /// pairing code can be replaced.
  /// </summary>
  public class WebAccessTests {

    private const string Token = "0123456789abcdef0123456789abcdef";

    private static WebAccessResult Decide(bool local, string? url, bool allowRemote,
      string? query = null, string? authorization = null, string token = Token) {
      return WebAccess.Decide(local, url == null ? null : new Uri(url), allowRemote, query, authorization, token);
    }

    [Theory]
    [InlineData("http://localhost:8085/")]
    [InlineData("http://127.0.0.1:8085/api/v1/sensors")]
    [InlineData("http://[::1]:8085/")]
    public void ABrowserOnThisPcIsLetIn(string url) {
      Assert.Equal(WebAccessResult.Granted, Decide(true, url, false));
      Assert.Equal(WebAccessResult.Granted, Decide(true, url, true));
    }

    [Fact]
    public void APageUsingDnsRebindingOnThisPcCountsAsAnotherDevice() {
      // The peer is this PC, but the Host header is the attacker's name.
      Assert.Equal(WebAccessResult.RemoteDisabled, Decide(true, "http://rebind.example:8085/", false));
      Assert.Equal(WebAccessResult.TokenRequired, Decide(true, "http://rebind.example:8085/", true));
    }

    [Fact]
    public void AnotherDeviceSendingALoopbackHostIsStillAnotherDevice() {
      Assert.Equal(WebAccessResult.RemoteDisabled, Decide(false, "http://localhost:8085/", false));
      Assert.Equal(WebAccessResult.TokenRequired, Decide(false, "http://localhost:8085/", true));
    }

    [Fact]
    public void ARequestWithoutAReadableAddressIsNotLocal() {
      Assert.Equal(WebAccessResult.TokenRequired, Decide(true, null, true));
      Assert.Equal(WebAccessResult.RemoteDisabled, Decide(true, null, false));
    }

    [Fact]
    public void AnotherDeviceGetsInOnlyWithTheRightCode() {
      const string lan = "http://192.168.1.20:8085/api/v1/sensors";
      Assert.Equal(WebAccessResult.Granted, Decide(false, lan, true, query: Token));
      Assert.Equal(WebAccessResult.Granted, Decide(false, lan, true, authorization: "Bearer " + Token));
      Assert.Equal(WebAccessResult.Granted, Decide(false, lan, true, authorization: "bearer  " + Token + " "));

      Assert.Equal(WebAccessResult.TokenRequired, Decide(false, lan, true));
      Assert.Equal(WebAccessResult.TokenRequired, Decide(false, lan, true, query: ""));
      Assert.Equal(WebAccessResult.TokenRequired, Decide(false, lan, true, query: Token.Substring(0, 31)));
      Assert.Equal(WebAccessResult.TokenRequired, Decide(false, lan, true, query: Token + "0"));
      Assert.Equal(WebAccessResult.TokenRequired, Decide(false, lan, true, query: Token.ToUpperInvariant()));
      Assert.Equal(WebAccessResult.TokenRequired, Decide(false, lan, true, authorization: "Basic " + Token));
      Assert.Equal(WebAccessResult.TokenRequired, Decide(false, lan, true, authorization: Token));
      // A wrong code in the address is not rescued by a right header.
      Assert.Equal(WebAccessResult.TokenRequired,
        Decide(false, lan, true, query: "wrong", authorization: "Bearer " + Token));
    }

    [Fact]
    public void TheCodeDoesNotOpenConnectionsThatAreTurnedOff() {
      Assert.Equal(WebAccessResult.RemoteDisabled,
        Decide(false, "http://192.168.1.20:8085/", false, query: Token));
    }

    [Fact]
    public void AnEmptyStoredCodeLetsNobodyIn() {
      Assert.Equal(WebAccessResult.TokenRequired,
        Decide(false, "http://192.168.1.20:8085/", true, query: "", token: ""));
    }

    [Fact]
    public void ANewPairingCodeReplacesTheOldOne() {
      UpdateCheckerTests.MemorySettings settings = new UpdateCheckerTests.MemorySettings();
      string first = WebAccess.LoadOrCreateToken(settings);
      Assert.Equal(first, WebAccess.LoadOrCreateToken(settings));

      string second = WebAccess.NewToken(settings);

      Assert.NotEqual(first, second);
      Assert.Matches("^[0-9a-f]{32}$", second);
      Assert.Equal(second, WebAccess.LoadOrCreateToken(settings));
      const string lan = "http://192.168.1.20:8085/";
      Assert.Equal(WebAccessResult.TokenRequired, Decide(false, lan, true, query: first, token: second));
      Assert.Equal(WebAccessResult.Granted, Decide(false, lan, true, query: second, token: second));
    }

    [Fact]
    public void AStoredCodeThatIsTooShortIsReplaced() {
      UpdateCheckerTests.MemorySettings settings = new UpdateCheckerTests.MemorySettings();
      settings.SetValue(WebAccess.TokenSetting, "abc");
      Assert.Matches("^[0-9a-f]{32}$", WebAccess.LoadOrCreateToken(settings));
    }
  }
}
