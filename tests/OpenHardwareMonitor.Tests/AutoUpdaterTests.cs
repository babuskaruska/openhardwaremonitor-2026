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
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Maintenance;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// "Install updates automatically", end to end against a fake GitHub: the
  /// check, the background download and verification, the swap of a file in
  /// a temporary folder, and the guards against loops.
  /// </summary>
  public class AutoUpdaterTests : IDisposable {

    private const string Repo = "https://github.com/babuskaruska/openhardwaremonitor-2026";
    private const string Api = "https://api.github.com/repos/babuskaruska/openhardwaremonitor-2026";

    private readonly string folder;
    private readonly string current;
    private readonly Settings settings = new Settings();
    private DateTimeOffset now = new DateTimeOffset(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);

    public AutoUpdaterTests() {
      folder = Path.Combine(Path.GetTempPath(), "ohm-autoupdate-test-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(folder);
      current = Path.Combine(folder, "OpenHardwareMonitor.exe");
      File.WriteAllText(current, "old executable");
    }

    public void Dispose() {
      try {
        Directory.Delete(folder, true);
      } catch (IOException) {
      }
    }

    private sealed class Settings : ISettings {
      private readonly Dictionary<string, string> values = new Dictionary<string, string>();
      public bool Contains(string name) { return values.ContainsKey(name); }
      public void SetValue(string name, string value) { values[name] = value; }
      public string GetValue(string name, string value) {
        return values.TryGetValue(name, out string? found) ? found : value;
      }
      public void Remove(string name) { values.Remove(name); }
    }

    private sealed class FakeGitHub : HttpMessageHandler {
      public Dictionary<string, byte[]> Responses { get; } = new Dictionary<string, byte[]>();
      public List<string> Requested { get; } = new List<string>();

      public void Publish(string tag, byte[] executable, bool goodChecksum = true, bool signed = false) {
        string download = Repo + "/releases/download/" + tag + "/";
        Responses[Api + "/releases/latest"] = Encoding.UTF8.GetBytes(
          "{\"tag_name\":\"" + tag + "\",\"name\":\"Open Hardware Monitor " + tag + "\",\"html_url\":\"" +
          Repo + "/releases/tag/" + tag + "\"}");
        Responses[Api + "/releases/tags/" + tag] = Encoding.UTF8.GetBytes(
          "{\"tag_name\":\"" + tag + "\",\"assets\":[" +
          "{\"name\":\"OpenHardwareMonitor.exe\",\"size\":" + executable.Length +
          ",\"browser_download_url\":\"" + download + "OpenHardwareMonitor.exe\"}," +
          (signed ? "{\"name\":\"SHA256SUMS.txt.sig\",\"size\":100,\"browser_download_url\":\"" +
            download + "SHA256SUMS.txt.sig\"}," : "") +
          "{\"name\":\"SHA256SUMS.txt\",\"size\":100,\"browser_download_url\":\"" + download + "SHA256SUMS.txt\"}]}");
        string hash = goodChecksum ? Convert.ToHexString(SHA256.HashData(executable)).ToLowerInvariant()
          : new string('0', 64);
        byte[] sums = Encoding.UTF8.GetBytes(hash + "  OpenHardwareMonitor.exe\n");
        Responses[download + "SHA256SUMS.txt"] = sums;
        if (signed)
          Responses[download + "SHA256SUMS.txt.sig"] = TestSigningKey.First.SignText(sums);
        Responses[download + "OpenHardwareMonitor.exe"] = executable;
      }

      protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken) {
        string url = request.RequestUri!.AbsoluteUri;
        lock (Requested)
          Requested.Add(url);
        HttpResponseMessage response = Responses.TryGetValue(url, out byte[]? body)
          ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
          : new HttpResponseMessage(HttpStatusCode.NotFound);
        response.RequestMessage = request;
        return Task.FromResult(response);
      }
    }

    private AutoUpdater Updater(string running, FakeGitHub github) {
      return new AutoUpdater(settings, running, current,
        () => new UpdateInstaller(running, github, TestSigningKey.Keys), () => now);
    }

    private string MarkerPath {
      get { return current + AutoUpdater.MarkerSuffix; }
    }

    /// <summary>Rewrites fields of the staged update's marker, as anything able to write the folder could.</summary>
    private void EditMarker(Action<System.Text.Json.Nodes.JsonObject> change) {
      System.Text.Json.Nodes.JsonObject marker =
        System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(MarkerPath))!.AsObject();
      change(marker);
      File.WriteAllText(MarkerPath, marker.ToJsonString());
    }

    private async Task<AutoUpdater> StageSignedAsync(byte[] executable) {
      FakeGitHub github = new FakeGitHub();
      github.Publish("v1.0.2", executable, signed: true);
      ReleaseInfo release = await CheckAsync("1.0.1", github);
      AutoUpdater updater = Updater("1.0.1", github);
      updater.Enabled = true;
      Assert.NotNull(await updater.StageAsync(release, CancellationToken.None));
      return Updater("1.0.1", github);
    }

    [Fact]
    public async Task ASignedReleaseIsCheckedAgainAgainstItsSignatureWhenInstalled() {
      byte[] exe = Encoding.ASCII.GetBytes("signed 1.0.2");
      AutoUpdater atStart = await StageSignedAsync(exe);
      StagedUpdate? take = atStart.TakeForInstall();
      Assert.NotNull(take);
      atStart.Install(take!);
      Assert.Equal(exe, File.ReadAllBytes(current));
    }

    [Fact]
    public async Task AStagedFileWithAForgedMarkerIsNotInstalled() {
      AutoUpdater atStart = await StageSignedAsync(Encoding.ASCII.GetBytes("signed 1.0.2"));
      // Another program swaps the staged file and writes its hash and size into the marker.
      byte[] other = Encoding.ASCII.GetBytes("something else entirely");
      File.WriteAllBytes(atStart.StagedPath, other);
      EditMarker(m => {
        m["sha256"] = Convert.ToHexString(SHA256.HashData(other)).ToLowerInvariant();
        m["size"] = other.Length;
      });

      Assert.Null(atStart.TakeForInstall());

      Assert.False(File.Exists(atStart.StagedPath));
      Assert.Equal("old executable", File.ReadAllText(current));
    }

    [Theory]
    [InlineData("no list")]
    [InlineData("other list")]
    [InlineData("no signature")]
    [InlineData("bad signature")]
    public async Task AMarkerWhoseReleaseListDoesNotHoldUpIsNotInstalled(string problem) {
      byte[] exe = Encoding.ASCII.GetBytes("signed 1.0.2");
      AutoUpdater atStart = await StageSignedAsync(exe);
      byte[] otherSums = Encoding.UTF8.GetBytes(new string('0', 64) + "  OpenHardwareMonitor.exe\n");
      EditMarker(m => {
        switch (problem) {
          case "no list":  // as written by 1.1.2 and older
            m.Remove("sums");
            m.Remove("signature");
            break;
          case "other list":  // genuinely signed, but not listing this file
            m["sums"] = Convert.ToBase64String(otherSums);
            m["signature"] = Convert.ToBase64String(TestSigningKey.First.SignText(otherSums));
            break;
          case "no signature":
            m.Remove("signature");
            break;
          default:
            m["signature"] = Convert.ToBase64String(TestSigningKey.Second.SignText(exe));
            break;
        }
      });

      Assert.Null(atStart.TakeForInstall());

      Assert.False(File.Exists(atStart.StagedPath));
      Assert.Equal("old executable", File.ReadAllText(current));
    }

    private async Task<ReleaseInfo> CheckAsync(string running, FakeGitHub github) {
      UpdateChecker checker = new UpdateChecker(settings, running, github, () => now);
      UpdateCheckResult result = await checker.CheckNowAsync();
      Assert.Equal(UpdateCheckOutcome.UpdateAvailable, result.Outcome);
      return checker.AvailableUpdate!;
    }

    [Fact]
    public async Task TheBackgroundDownloadDoesNotShareAFileWithInstallFromSettings() {
      FakeGitHub github = new FakeGitHub();
      byte[] newExe = Encoding.ASCII.GetBytes("new executable v0.13.0");
      github.Publish("v0.13.0", newExe);
      ReleaseInfo release = await CheckAsync("0.12.0+04e4d78", github);
      AutoUpdater updater = Updater("0.12.0+04e4d78", github);
      updater.Enabled = true;

      // Install, clicked in Settings, is downloading into its own file.
      StagedUpdate? staged;
      using (FileStream manual = new FileStream(current + UpdateInstaller.DownloadSuffix,
        FileMode.Create, FileAccess.Write, FileShare.None))
        staged = await updater.StageAsync(release, CancellationToken.None);

      Assert.NotNull(staged);
      Assert.Equal(newExe, File.ReadAllBytes(updater.StagedPath));
      Assert.Null(updater.LastProblem);
    }

    [Fact]
    public async Task DownloadsInTheBackgroundAndInstallsInPlace() {
      FakeGitHub github = new FakeGitHub();
      byte[] newExe = Encoding.ASCII.GetBytes("new executable v0.13.0");
      github.Publish("v0.13.0", newExe);

      ReleaseInfo release = await CheckAsync("0.12.0+04e4d78", github);
      AutoUpdater updater = Updater("0.12.0+04e4d78", github);
      updater.Enabled = true;
      StagedUpdate? staged = await updater.StageAsync(release, CancellationToken.None);

      Assert.NotNull(staged);
      Assert.Equal("v0.13.0", staged!.Tag);
      Assert.Equal(Repo + "/releases/tag/v0.13.0", staged.PageUrl);
      Assert.Equal(newExe, File.ReadAllBytes(updater.StagedPath));
      Assert.Equal("old executable", File.ReadAllText(current));
      Assert.False(File.Exists(current + ".download"));
      Assert.False(File.Exists(current + UpdateInstaller.StagingDownloadSuffix));

      // The next start (or exit) installs it.
      AutoUpdater atStart = Updater("0.12.0+04e4d78", github);
      StagedUpdate? take = atStart.TakeForInstall();
      Assert.NotNull(take);
      atStart.Install(take!);
      Assert.Equal(newExe, File.ReadAllBytes(current));
      Assert.Equal("old executable", File.ReadAllText(current + ".old"));
      Assert.False(File.Exists(updater.StagedPath));
      Assert.Equal("--wait-for-pid 4242", AutoUpdater.RestartArguments(4242));

      // The restarted copy runs the new version: nothing more to do, and
      // the leftovers are cleaned up.
      AutoUpdater restarted = Updater("0.13.0", github);
      restarted.CleanUp();
      UpdateInstaller.CleanUp(current);
      Assert.Null(restarted.Staged);
      Assert.Null(restarted.TakeForInstall());
      // The previous version stays until the new one confirms it runs.
      Assert.True(File.Exists(current + ".old"));
      UpdateInstaller.ConfirmUpdate(current);
      Assert.False(File.Exists(current + ".old"));
    }

    [Fact]
    public async Task IsOffByDefault() {
      FakeGitHub github = new FakeGitHub();
      github.Publish("v0.13.0", Encoding.ASCII.GetBytes("new"));
      ReleaseInfo release = await CheckAsync("0.12.0", github);
      int requests = github.Requested.Count;
      AutoUpdater updater = Updater("0.12.0", github);
      Assert.False(updater.Enabled);
      Assert.Null(await updater.StageAsync(release, CancellationToken.None));
      Assert.Equal(requests, github.Requested.Count);
      Assert.Null(updater.TakeForInstall());
    }

    [Fact]
    public async Task AnInstallThatDidNotTakeIsNotRepeated() {
      FakeGitHub github = new FakeGitHub();
      github.Publish("v0.13.0", Encoding.ASCII.GetBytes("new"));
      ReleaseInfo release = await CheckAsync("0.12.0", github);
      AutoUpdater updater = Updater("0.12.0", github);
      updater.Enabled = true;
      Assert.NotNull(await updater.StageAsync(release, CancellationToken.None));
      Assert.NotNull(updater.TakeForInstall());
      // Suppose the swap failed or the new file reports the old version:
      // the next start still runs 0.12.0.
      AutoUpdater nextStart = Updater("0.12.0", github);
      Assert.True(nextStart.InstallFailedBefore(release.Version));
      Assert.Null(nextStart.TakeForInstall());
      Assert.False(File.Exists(nextStart.StagedPath));
      now = now.AddDays(3);
      int requests = github.Requested.Count;
      Assert.Null(await nextStart.StageAsync(release, CancellationToken.None));
      Assert.Equal(requests, github.Requested.Count);

      // A later release is offered again.
      github.Publish("v0.13.1", Encoding.ASCII.GetBytes("newer"));
      ReleaseInfo later = await CheckAsync("0.12.0", github);
      Assert.NotNull(await nextStart.StageAsync(later, CancellationToken.None));
    }

    [Fact]
    public async Task AnUnsignedReleaseAfter101IsNotInstalledAutomatically() {
      FakeGitHub github = new FakeGitHub();
      // Publish() makes no SHA256SUMS.txt.sig, so 1.0.2 has no signature.
      github.Publish("v1.0.2", Encoding.ASCII.GetBytes("unsigned 1.0.2"));
      ReleaseInfo release = await CheckAsync("1.0.1", github);
      AutoUpdater updater = Updater("1.0.1", github);
      updater.Enabled = true;

      Assert.Null(await updater.StageAsync(release, CancellationToken.None));
      Assert.Equal("The update is not signed by OHM Bench. It was not installed.", updater.LastProblem);
      Assert.False(File.Exists(updater.StagedPath));
      Assert.Null(updater.TakeForInstall());
      Assert.Equal("old executable", File.ReadAllText(current));
    }

    [Fact]
    public async Task AFailedDownloadWaitsForTheNextCheckInterval() {
      FakeGitHub github = new FakeGitHub();
      github.Publish("v0.13.0", Encoding.ASCII.GetBytes("tampered"), goodChecksum: false);
      ReleaseInfo release = await CheckAsync("0.12.0", github);
      AutoUpdater updater = Updater("0.12.0", github);
      updater.Enabled = true;

      Assert.Null(await updater.StageAsync(release, CancellationToken.None));
      Assert.Contains("checksum", updater.LastProblem);
      Assert.False(File.Exists(updater.StagedPath));
      Assert.Equal("old executable", File.ReadAllText(current));

      int requests = github.Requested.Count;
      now = now.AddHours(2);
      Assert.Null(await updater.StageAsync(release, CancellationToken.None));
      Assert.Equal(requests, github.Requested.Count);

      now = now.AddHours(23);
      github.Publish("v0.13.0", Encoding.ASCII.GetBytes("fixed"));
      Assert.NotNull(await updater.StageAsync(release, CancellationToken.None));
    }

    [Fact]
    public async Task AStagedFileThatChangedIsDiscarded() {
      FakeGitHub github = new FakeGitHub();
      github.Publish("v0.13.0", Encoding.ASCII.GetBytes("new executable"));
      ReleaseInfo release = await CheckAsync("0.12.0", github);
      AutoUpdater updater = Updater("0.12.0", github);
      updater.Enabled = true;
      Assert.NotNull(await updater.StageAsync(release, CancellationToken.None));
      File.WriteAllText(updater.StagedPath, "NEW executable");  // same size, other bytes
      Assert.Null(updater.TakeForInstall());
      Assert.False(File.Exists(updater.StagedPath));
      Assert.Equal("old executable", File.ReadAllText(current));
    }

    [Fact]
    public async Task TurningItOffDropsAStagedUpdate() {
      FakeGitHub github = new FakeGitHub();
      github.Publish("v0.13.0", Encoding.ASCII.GetBytes("new"));
      ReleaseInfo release = await CheckAsync("0.12.0", github);
      AutoUpdater updater = Updater("0.12.0", github);
      updater.Enabled = true;
      Assert.NotNull(await updater.StageAsync(release, CancellationToken.None));
      updater.Enabled = false;
      Assert.Null(updater.TakeForInstall());
      updater.CleanUp();
      Assert.False(File.Exists(updater.StagedPath));
    }

    [Theory]
    [InlineData("v0.12.0", "0.12.0+04e4d7882ac78daf70ab2c2811f686efbe7bf85a", false)]
    [InlineData("v0.12.0", "0.12.0-dev+0de89cf", false)]
    [InlineData("v0.12.1", "0.12.0-dev+0de89cf", true)]
    [InlineData("v0.12.0", "0.11.0", true)]
    [InlineData("v0.12.0-beta.1", "0.12.0", false)]
    [InlineData("v0.13.0", "0.12.0-beta.2", true)]
    [InlineData("v0.12.0", "garbage", false)]
    public void ComparesVersionsTheWayReleasesAreTagged(string tag, string running, bool offered) {
      Assert.True(SemanticVersion.TryParse(tag, out SemanticVersion? latest));
      SemanticVersion.TryParse(running, out SemanticVersion? mine);
      Assert.Equal(offered, UpdateChecker.IsNewer(latest!, mine));
    }
  }
}
