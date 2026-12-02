/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.Hardware.Maintenance;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Throwaway ECDSA P-256 keys for tests, made fresh for every test run. They
  /// sign exactly like the release workflow: SHA-256, DER, base64 text.
  /// </summary>
  internal sealed class TestSigningKey {

    public static readonly TestSigningKey First = new TestSigningKey();
    public static readonly TestSigningKey Second = new TestSigningKey();

    /// <summary>The key list an installer under test trusts: <see cref="First"/> only.</summary>
    public static readonly IReadOnlyList<string> Keys = new[] { First.PublicKey };

    private readonly byte[] pkcs8;

    private TestSigningKey() {
      using (ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256)) {
        pkcs8 = key.ExportPkcs8PrivateKey();
        PublicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
      }
    }

    public string PublicKey { get; }

    /// <summary>The content of a SHA256SUMS.txt.sig for <paramref name="data"/>.</summary>
    public byte[] SignText(byte[] data,
      DSASignatureFormat format = DSASignatureFormat.Rfc3279DerSequence) {
      using (ECDsa key = ECDsa.Create()) {
        key.ImportPkcs8PrivateKey(pkcs8, out _);
        return Encoding.ASCII.GetBytes(Convert.ToBase64String(
          key.SignData(data, HashAlgorithmName.SHA256, format)) + "\n");
      }
    }
  }

  /// <summary>
  /// Signed updates: the signature of SHA256SUMS.txt, key rotation, the
  /// version from which a signature is required, and the repository rename
  /// (both names trusted, look-alikes not, GitHub's redirect followed).
  /// </summary>
  public class UpdateSignatureTests {

    private static readonly byte[] Sums = Encoding.UTF8.GetBytes(
      new string('a', 64) + "  OpenHardwareMonitor-win-x64.zip\n" +
      new string('c', 64) + "  OHMBench.exe\n");

    private static SemanticVersion V(string text) {
      Assert.True(SemanticVersion.TryParse(text, out SemanticVersion? version));
      return version!;
    }

    // ---- the signature --------------------------------------------------------------

    [Fact]
    public void AValidSignatureIsAccepted() {
      Assert.True(UpdateSignature.Verify(Sums, TestSigningKey.First.SignText(Sums), TestSigningKey.Keys));
    }

    [Fact]
    public void TamperedSumsAreRejected() {
      byte[] signature = TestSigningKey.First.SignText(Sums);
      byte[] tampered = (byte[])Sums.Clone();
      tampered[3] = (byte)'b';
      Assert.False(UpdateSignature.Verify(tampered, signature, TestSigningKey.Keys));
      // One more line break is a different file too: the exact bytes are signed.
      byte[] longer = new byte[Sums.Length + 1];
      Sums.CopyTo(longer, 0);
      longer[Sums.Length] = (byte)'\n';
      Assert.False(UpdateSignature.Verify(longer, signature, TestSigningKey.Keys));
    }

    [Fact]
    public void ASignatureByAnotherKeyIsRejected() {
      Assert.False(UpdateSignature.Verify(Sums, TestSigningKey.Second.SignText(Sums), TestSigningKey.Keys));
      Assert.False(UpdateSignature.Verify(Sums, TestSigningKey.First.SignText(Sums),
        UpdateSignature.TrustedPublicKeys));
    }

    [Fact]
    public void MalformedSignaturesAreRejectedWithoutThrowing() {
      Assert.False(UpdateSignature.Verify(Sums, null, TestSigningKey.Keys));
      Assert.False(UpdateSignature.Verify(Sums, Array.Empty<byte>(), TestSigningKey.Keys));
      Assert.False(UpdateSignature.Verify(Sums, Encoding.ASCII.GetBytes("not base64 !"), TestSigningKey.Keys));
      Assert.False(UpdateSignature.Verify(Sums, Encoding.ASCII.GetBytes("AAAA"), TestSigningKey.Keys));
      Assert.False(UpdateSignature.Verify(Sums, new byte[10000], TestSigningKey.Keys));
      // The format is DER; the IEEE P1363 form of the same signature is not accepted.
      Assert.False(UpdateSignature.Verify(Sums,
        TestSigningKey.First.SignText(Sums, DSASignatureFormat.IeeeP1363FixedFieldConcatenation),
        TestSigningKey.Keys));
      // A broken key in the list does not stop a good one from verifying.
      Assert.True(UpdateSignature.Verify(Sums, TestSigningKey.First.SignText(Sums),
        new[] { "broken", "AAAA", TestSigningKey.First.PublicKey }));
    }

    [Fact]
    public void TwoTrustedKeysAllowRotation() {
      IReadOnlyList<string> both = new[] { TestSigningKey.First.PublicKey, TestSigningKey.Second.PublicKey };
      Assert.True(UpdateSignature.Verify(Sums, TestSigningKey.First.SignText(Sums), both));
      Assert.True(UpdateSignature.Verify(Sums, TestSigningKey.Second.SignText(Sums), both));
      // A later release drops the old key.
      IReadOnlyList<string> rotated = new[] { TestSigningKey.Second.PublicKey };
      Assert.False(UpdateSignature.Verify(Sums, TestSigningKey.First.SignText(Sums), rotated));
      Assert.True(UpdateSignature.Verify(Sums, TestSigningKey.Second.SignText(Sums), rotated));
    }

    [Fact]
    public void TheEmbeddedKeyIsAP256PublicKey() {
      Assert.NotEmpty(UpdateSignature.TrustedPublicKeys);
      foreach (string key in UpdateSignature.TrustedPublicKeys) {
        using (ECDsa ecdsa = ECDsa.Create()) {
          ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out int read);
          Assert.Equal(Convert.FromBase64String(key).Length, read);
          Assert.Equal(256, ecdsa.KeySize);
          // A public key only: there is nothing private to export.
          Assert.ThrowsAny<CryptographicException>(() => ecdsa.ExportPkcs8PrivateKey());
        }
      }
      Assert.Contains("MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEpmsi1+DWPaXTRJ/OOrSljQpcuz1klcrc4EEndD2LmvQL3dwCUBuq3gmYJBgOnxg1r/OHmc+8p99KX50sx9o/DQ==",
        UpdateSignature.TrustedPublicKeys);
    }

    [Fact]
    public void SignaturesAreRequiredAfterVersion101() {
      Assert.False(UpdateSignature.IsRequired(V("1.0.0")));
      Assert.False(UpdateSignature.IsRequired(V("1.0.1")));
      Assert.False(UpdateSignature.IsRequired(V("1.0.1-beta.1")));
      Assert.True(UpdateSignature.IsRequired(V("1.0.2")));
      Assert.True(UpdateSignature.IsRequired(V("1.0.2-beta.1")));
      Assert.True(UpdateSignature.IsRequired(V("1.1.0")));
      Assert.True(UpdateSignature.IsRequired(V("2.0.0")));

      // 1.0.1 may come without a signature, a later version may not.
      UpdateInstaller.CheckSignature(V("1.0.1"), Sums, null, TestSigningKey.Keys);
      UpdateSignatureException missing = Assert.Throws<UpdateSignatureException>(() =>
        UpdateInstaller.CheckSignature(V("1.0.2"), Sums, null, TestSigningKey.Keys));
      Assert.Equal("The update is not signed by OHM Bench. It was not installed.", missing.Message);
      // A signature that is there must be valid, even for 1.0.1.
      Assert.Throws<UpdateSignatureException>(() =>
        UpdateInstaller.CheckSignature(V("1.0.1"), Sums, TestSigningKey.Second.SignText(Sums), TestSigningKey.Keys));
      UpdateInstaller.CheckSignature(V("1.0.2"), Sums, TestSigningKey.First.SignText(Sums), TestSigningKey.Keys);
    }

    // ---- end to end against a fake GitHub ---------------------------------------------

    private sealed class FakeGitHub : HttpMessageHandler {
      public Dictionary<string, Func<HttpResponseMessage>> Routes { get; } =
        new Dictionary<string, Func<HttpResponseMessage>>();
      public List<string> Requested { get; } = new List<string>();

      public void Body(string url, byte[] body) {
        Routes[url] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
      }

      public void Redirect(string url, string location) {
        Routes[url] = () => {
          HttpResponseMessage response = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
          response.Headers.Location = new Uri(location);
          return response;
        };
      }

      protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken) {
        string url = request.RequestUri!.AbsoluteUri;
        lock (Requested)
          Requested.Add(url);
        HttpResponseMessage response = Routes.TryGetValue(url, out var route)
          ? route() : new HttpResponseMessage(HttpStatusCode.NotFound);
        response.RequestMessage = request;
        return Task.FromResult(response);
      }
    }

    private const string OldApi = "https://api.github.com/repos/babuskaruska/openhardwaremonitor-2026";
    private const string NewApi = "https://api.github.com/repos/babuskaruska/ohm-bench";
    private const string MovedApi = "https://api.github.com/repositories/123456789";
    private const string NewRepo = "https://github.com/babuskaruska/ohm-bench";

    /// <summary>Publishes a release under the new repository name, as after the rename.</summary>
    private static byte[] Publish(FakeGitHub github, string apiBase, string tag, byte[] exe,
      Func<byte[], byte[]?> sign) {
      string download = NewRepo + "/releases/download/" + tag + "/";
      byte[] sums = Encoding.UTF8.GetBytes(Convert.ToHexString(SHA256.HashData(exe)).ToLowerInvariant() +
        "  OHMBench.exe\n");
      byte[]? signature = sign(sums);
      github.Body(apiBase + "/releases/tags/" + tag, Encoding.UTF8.GetBytes(
        "{\"tag_name\":\"" + tag + "\",\"assets\":[" +
        "{\"name\":\"OHMBench.exe\",\"size\":" + exe.Length +
        ",\"browser_download_url\":\"" + download + "OHMBench.exe\"}," +
        (signature != null ? "{\"name\":\"SHA256SUMS.txt.sig\",\"size\":100,\"browser_download_url\":\"" +
          download + "SHA256SUMS.txt.sig\"}," : "") +
        "{\"name\":\"SHA256SUMS.txt\",\"size\":100,\"browser_download_url\":\"" + download + "SHA256SUMS.txt\"}]}"));
      github.Body(download + "SHA256SUMS.txt", sums);
      if (signature != null)
        github.Body(download + "SHA256SUMS.txt.sig", signature);
      github.Body(download + "OHMBench.exe", exe);
      return sums;
    }

    private static ReleaseInfo Release(string tag) {
      return new ReleaseInfo(tag, V(tag), tag, NewRepo + "/releases/tag/" + tag);
    }

    private static async Task WithProgramFolder(Func<string, Task> test) {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-signature-test-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(folder);
      try {
        string current = Path.Combine(folder, "OpenHardwareMonitor.exe");
        File.WriteAllText(current, "old executable");
        await test(current);
      } finally {
        Directory.Delete(folder, true);
      }
    }

    [Fact]
    public Task InstallsASignedReleaseAfterTheRenameRedirect() {
      return WithProgramFolder(async current => {
        FakeGitHub github = new FakeGitHub();
        byte[] exe = Encoding.ASCII.GetBytes("signed 1.0.2");
        // The old API address answers with GitHub's 301 for a renamed repository.
        github.Redirect(OldApi + "/releases/tags/v1.0.2", MovedApi + "/releases/tags/v1.0.2");
        Publish(github, MovedApi, "v1.0.2", exe, s => TestSigningKey.First.SignText(s));

        string downloaded = await new UpdateInstaller("1.0.1", github, TestSigningKey.Keys)
          .DownloadAsync(Release("v1.0.2"), current, null, CancellationToken.None);

        Assert.Equal(exe, File.ReadAllBytes(downloaded));
        Assert.Contains(MovedApi + "/releases/tags/v1.0.2", github.Requested);
        Assert.Contains(NewRepo + "/releases/download/v1.0.2/SHA256SUMS.txt.sig", github.Requested);
      });
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("wrong key")]
    [InlineData("tampered")]
    public Task RefusesAReleaseWithoutAValidSignature(string problem) {
      return WithProgramFolder(async current => {
        FakeGitHub github = new FakeGitHub();
        byte[] exe = Encoding.ASCII.GetBytes("1.0.2 from somewhere");
        Func<byte[], byte[]?> sign = problem == "missing" ? (_ => null)
          : problem == "wrong key" ? (s => TestSigningKey.Second.SignText(s))
          : sums => TestSigningKey.First.SignText(Encoding.UTF8.GetBytes(new string('0', 64) +
            "  OHMBench.exe\n"));
        Publish(github, OldApi, "v1.0.2", exe, sign);

        UpdateSignatureException error = await Assert.ThrowsAsync<UpdateSignatureException>(() =>
          new UpdateInstaller("1.0.1", github, TestSigningKey.Keys).DownloadAsync(Release("v1.0.2"),
            current, null, CancellationToken.None));

        Assert.Equal(UpdateSignature.NotSignedMessage, error.Message);
        Assert.IsAssignableFrom<UpdateInstallException>(error);
        // Refused before the executable was even downloaded.
        Assert.DoesNotContain(NewRepo + "/releases/download/v1.0.2/OHMBench.exe", github.Requested);
        Assert.False(File.Exists(current + UpdateInstaller.DownloadSuffix));
        Assert.Equal("old executable", File.ReadAllText(current));
      });
    }

    [Fact]
    public Task Version101MayStillBeInstalledWithoutASignature() {
      return WithProgramFolder(async current => {
        FakeGitHub github = new FakeGitHub();
        byte[] exe = Encoding.ASCII.GetBytes("1.0.1");
        Publish(github, OldApi, "v1.0.1", exe, _ => null);
        string downloaded = await new UpdateInstaller("1.0.0", github, TestSigningKey.Keys)
          .DownloadAsync(Release("v1.0.1"), current, null, CancellationToken.None);
        Assert.Equal(exe, File.ReadAllBytes(downloaded));
      });
    }

    [Fact]
    public Task AChecksumMismatchIsStillRefusedWhenTheSignatureIsValid() {
      return WithProgramFolder(async current => {
        FakeGitHub github = new FakeGitHub();
        Publish(github, OldApi, "v1.0.2", Encoding.ASCII.GetBytes("genuine"), s => TestSigningKey.First.SignText(s));
        // The executable is swapped after signing.
        github.Body(NewRepo + "/releases/download/v1.0.2/OHMBench.exe", Encoding.ASCII.GetBytes("swapped"));
        UpdateInstallException error = await Assert.ThrowsAsync<UpdateInstallException>(() =>
          new UpdateInstaller("1.0.1", github, TestSigningKey.Keys).DownloadAsync(Release("v1.0.2"),
            current, null, CancellationToken.None));
        Assert.Contains("checksum", error.Message);
      });
    }

    // ---- the repository rename ------------------------------------------------------

    [Theory]
    [InlineData("https://github.com/babuskaruska/openhardwaremonitor-2026/releases/download/v1.0.2/OHMBench.exe", true)]
    [InlineData("https://github.com/babuskaruska/ohm-bench/releases/download/v1.0.2/OHMBench.exe", true)]
    [InlineData("https://GitHub.com/Babuskaruska/OHM-Bench/releases/download/v1.0.2/SHA256SUMS.txt.sig", true)]
    [InlineData("http://github.com/babuskaruska/ohm-bench/releases/download/v1/x", false)]
    [InlineData("https://github.com:8443/babuskaruska/ohm-bench/releases/download/v1/x", false)]
    [InlineData("https://user@github.com/babuskaruska/ohm-bench/releases/download/v1/x", false)]
    [InlineData("https://github.com/babuskaruska/ohm-bench-evil/releases/download/v1/x", false)]
    [InlineData("https://github.com/babuskaruska/ohm-benc/releases/download/v1/x", false)]
    [InlineData("https://github.com/babuskaruska/openhardwaremonitor-2026x/releases/download/v1/x", false)]
    [InlineData("https://github.com/babuskaruska2/ohm-bench/releases/download/v1/x", false)]
    [InlineData("https://github.com/someone/ohm-bench/releases/download/v1/x", false)]
    [InlineData("https://github.com.evil.example/babuskaruska/ohm-bench/releases/download/v1/x", false)]
    [InlineData("https://evil.example/github.com/babuskaruska/ohm-bench/releases/download/v1/x", false)]
    [InlineData("https://github.com/babuskaruska/ohm-bench/releases/download/../../../someone/else/releases/download/x", false)]
    [InlineData("https://github.com/babuskaruska/ohm-bench/archive/v1.zip", false)]
    [InlineData("not a url", false)]
    public void BothRepositoryNamesAreTrustedAndLookAlikesAreNot(string url, bool trusted) {
      Assert.Equal(trusted, UpdateInstaller.IsTrustedDownload(url));
    }

    [Fact]
    public void ReleasePagesOfBothNamesAreKept() {
      Assert.Equal("https://github.com/babuskaruska/ohm-bench/releases/tag/v1.0.2",
        UpdateChecker.TrustedPageUrl("https://github.com/babuskaruska/ohm-bench/releases/tag/v1.0.2", "v1.0.2"));
      Assert.Equal("https://github.com/babuskaruska/openhardwaremonitor-2026/releases/tag/v1.0.2",
        UpdateChecker.TrustedPageUrl("https://github.com/babuskaruska/openhardwaremonitor-2026/releases/tag/v1.0.2", "v1.0.2"));
      Assert.Equal(UpdateChecker.ReleasesPageUrl + "/tag/v1.0.2",
        UpdateChecker.TrustedPageUrl("https://github.com/babuskaruska/ohm-bench-fake/releases/tag/v1.0.2", "v1.0.2"));
      // The new name first; the old one when the new one is not there (yet).
      Assert.Equal(new[] { "babuskaruska/ohm-bench", "babuskaruska/openhardwaremonitor-2026" },
        ReleaseRepository.Trusted);
    }

    [Theory]
    [InlineData("https://api.github.com/repositories/123/releases/latest", true)]
    [InlineData("https://api.github.com/repos/babuskaruska/ohm-bench/releases/latest", true)]
    [InlineData("http://api.github.com/repositories/123/releases/latest", false)]
    [InlineData("https://api.github.com.evil.example/repositories/123", false)]
    [InlineData("https://evil.example/repos/babuskaruska/ohm-bench/releases/latest", false)]
    public void ApiRedirectsStayOnGitHub(string location, bool followed) {
      Assert.Equal(followed, ReleaseRepository.IsTrustedApiRedirect(new Uri(location)));
    }

    private static string LatestJson(string tag) {
      return "{\"tag_name\":\"" + tag + "\",\"name\":\"OHM Bench " + tag + "\",\"html_url\":\"" +
        NewRepo + "/releases/tag/" + tag + "\"}";
    }

    [Fact]
    public async Task TheCheckStillFollowsGitHubsRedirectFromTheOldName() {
      FakeGitHub github = new FakeGitHub();
      github.Redirect(OldApi + "/releases/latest", MovedApi + "/releases/latest");
      github.Body(MovedApi + "/releases/latest", Encoding.UTF8.GetBytes(LatestJson("v1.0.2")));
      UpdateChecker checker = new UpdateChecker(new UpdateCheckerTests.MemorySettings(), "1.0.1", github);

      UpdateCheckResult result = await checker.CheckNowAsync();

      Assert.Equal(UpdateCheckOutcome.UpdateAvailable, result.Outcome);
      Assert.Equal(NewRepo + "/releases/tag/v1.0.2", result.Latest!.PageUrl);
      Assert.Equal(new[] { NewApi + "/releases/latest", OldApi + "/releases/latest", MovedApi + "/releases/latest" },
        github.Requested);
    }

    [Fact]
    public async Task TheCheckAsksTheNewNameFirst() {
      FakeGitHub github = new FakeGitHub();
      github.Body(NewApi + "/releases/latest", Encoding.UTF8.GetBytes(LatestJson("v1.0.2")));
      UpdateCheckResult result = await new UpdateChecker(new UpdateCheckerTests.MemorySettings(), "1.0.1",
        github).CheckNowAsync();
      Assert.Equal(UpdateCheckOutcome.UpdateAvailable, result.Outcome);
      Assert.Equal(new[] { NewApi + "/releases/latest" }, github.Requested);
    }

    [Fact]
    public async Task BeforeTheRenameTheOldNameAnswers() {
      FakeGitHub github = new FakeGitHub();
      github.Body(OldApi + "/releases/latest", Encoding.UTF8.GetBytes(LatestJson("v1.0.2")));
      UpdateCheckResult result = await new UpdateChecker(new UpdateCheckerTests.MemorySettings(), "1.0.1",
        github).CheckNowAsync();
      Assert.Equal(UpdateCheckOutcome.UpdateAvailable, result.Outcome);
      Assert.Equal(new[] { NewApi + "/releases/latest", OldApi + "/releases/latest" }, github.Requested);
    }

    [Fact]
    public async Task TheCheckDoesNotFollowARedirectOffGitHub() {
      FakeGitHub github = new FakeGitHub();
      github.Redirect(OldApi + "/releases/latest", "https://evil.example/releases/latest");
      github.Body("https://evil.example/releases/latest", Encoding.UTF8.GetBytes(LatestJson("v9.9.9")));
      UpdateCheckResult result = await new UpdateChecker(new UpdateCheckerTests.MemorySettings(), "1.0.1",
        github).CheckNowAsync();
      Assert.Equal(UpdateCheckOutcome.Failed, result.Outcome);
      Assert.Contains("unexpected address", result.Error);
      Assert.DoesNotContain("https://evil.example/releases/latest", github.Requested);
    }

    [Fact]
    public async Task ARedirectLoopEnds() {
      FakeGitHub github = new FakeGitHub();
      github.Redirect(OldApi + "/releases/latest", MovedApi + "/releases/latest");
      github.Redirect(MovedApi + "/releases/latest", OldApi + "/releases/latest");
      UpdateCheckResult result = await new UpdateChecker(new UpdateCheckerTests.MemorySettings(), "1.0.1",
        github).CheckNowAsync();
      Assert.Equal(UpdateCheckOutcome.Failed, result.Outcome);
      Assert.InRange(github.Requested.Count, 2, 10);
    }
  }
}
