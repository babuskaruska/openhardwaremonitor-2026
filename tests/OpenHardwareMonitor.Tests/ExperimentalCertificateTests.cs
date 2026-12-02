/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using System;
using System.IO;
using System.Text;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Stress;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Until the stability test method has caught a real fault, a certificate
  /// says it is experimental: in its data (covered by the checksum), on the
  /// page and on the image. Certificates written by 1.1.2 and earlier have
  /// no such mark and must still verify.
  /// </summary>
  public class ExperimentalCertificateTests {

    private static string Fixture(string name) {
      return Path.Combine(AppContext.BaseDirectory, "Fixtures", "Upgrade", "v1.1.2", name);
    }

    [Fact]
    public void NewCertificatesAreExperimental() {
      Assert.True(StressCertificates.MethodIsExperimental);
    }

    [Fact]
    public void CertificatesFrom112StillVerify() {
      Assert.True(StressService.VerifyCertificate(Fixture("OHM-2026-ABCD-1234.json")));
      Assert.True(StressService.VerifyCertificate(Fixture("OHM-2026-ABCD-1234.html")));
      StressCertificate old = StressCertificates.Parse(File.ReadAllBytes(Fixture("OHM-2026-ABCD-1234.json")));
      Assert.False(old.Experimental);
    }

    [Fact]
    public void TheMarkIsInTheCheckedData() {
      StressCertificate c = StressCertificateTests.Sample(experimental: true);
      string canonical = Encoding.UTF8.GetString(StressCertificates.Canonical(c));
      Assert.StartsWith("{\"format\":\"ohm-stress-certificate\",\"version\":2,\"experimental\":true,\"id\":", canonical);

      StressCertificate parsed = StressCertificates.Parse(StressCertificates.Write(c, true, true));
      Assert.True(parsed.Experimental);
      Assert.True(StressCertificates.Verify(parsed));

      // Taking the mark out of the file breaks the checksum.
      string stripped = Encoding.UTF8.GetString(StressCertificates.Write(c, true, false))
        .Replace("\"version\":2,\"experimental\":true,", "\"version\":1,");
      Assert.False(StressCertificates.Verify(StressCertificates.Parse(Encoding.UTF8.GetBytes(stripped))));
    }

    [Fact]
    public void ACertificateWithoutTheMarkKeepsTheOldFormat() {
      string canonical = Encoding.UTF8.GetString(StressCertificates.Canonical(StressCertificateTests.Sample()));
      Assert.StartsWith("{\"format\":\"ohm-stress-certificate\",\"version\":1,\"id\":", canonical);
      Assert.DoesNotContain("experimental", canonical);
    }

    [Fact]
    public void ThePageSaysExperimental() {
      string page = StressCertificates.Html(StressCertificateTests.Sample(experimental: true),
        OpenHardwareMonitor.Localization.Catalog.English);
      Assert.Contains("Experimental", page);
      Assert.Contains("has not yet caught a real fault", page);

      string old = StressCertificates.Html(StressCertificateTests.Sample(),
        OpenHardwareMonitor.Localization.Catalog.English);
      Assert.DoesNotContain("has not yet caught a real fault", old);
    }

    [Fact]
    public void SavedAndLoadedCopiesKeepTheMark() {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-stress-tests", Guid.NewGuid().ToString("N"));
      try {
        StressCertificate saved = StressCertificates.Save(StressCertificateTests.Sample(experimental: true), folder, null);
        Assert.True(saved.Experimental);
        Assert.True(StressService.VerifyCertificate(saved.JsonPath!));
        Assert.True(StressService.VerifyCertificate(saved.HtmlPath!));
        Assert.True(StressCertificates.Load(folder)[0].Experimental);
        Assert.True(StressService.WithChecksum(saved).Experimental);
      } finally {
        try {
          Directory.Delete(folder, true);
        } catch (IOException) {
        }
      }
    }

    [Fact]
    public void TheImagesSayExperimental() {
      StressCertificate c = StressCertificateTests.Sample(experimental: true);
      Assert.Contains("EXPERIMENTAL", TestText.CertificateCaption(c));
      Assert.DoesNotContain("EXPERIMENTAL", TestText.CertificateCaption(StressCertificateTests.Sample()));
      // The engine's own image (when the window cannot draw one) is in English.
      Assert.Equal("Experimental stability certificate", StressCertificates.EnglishTitle(c));
      Assert.Equal("Stability certificate", StressCertificates.EnglishTitle(StressCertificateTests.Sample()));
    }
  }
}
