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
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.Hardware.Maintenance;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Start with Windows as administrator: the elevated logon task may only
  /// ever start the protected copy in Program Files, never a copy in a folder
  /// the user (or malware running as the user) can write to. The copy is made
  /// only from bytes listed in the release's signed SHA256SUMS.txt.
  /// </summary>
  public sealed class ElevatedStartupTests : IDisposable {

    private readonly string root;
    private readonly string protectedFolder;
    private readonly string running;
    private readonly byte[] runningBytes = Encoding.ASCII.GetBytes("OHM Bench 1.1.3, the genuine release");
    private int checksumRequests;

    public ElevatedStartupTests() {
      root = Path.Combine(Path.GetTempPath(), "ohm-startup-test-" + Guid.NewGuid().ToString("N"));
      protectedFolder = Path.Combine(root, "Program Files", "OHM Bench");
      string downloads = Path.Combine(root, "Downloads");
      Directory.CreateDirectory(downloads);
      running = Path.Combine(downloads, "OpenHardwareMonitor.exe");
      File.WriteAllBytes(running, runningBytes);
    }

    public void Dispose() {
      try {
        Directory.Delete(root, true);
      } catch (IOException) {
      }
    }

    private sealed class FakeStore : IStartupTaskStore {
      public string? Path;
      public int Registrations;
      /// <summary>The task still has its name from 1.1.2 and earlier.</summary>
      public bool UnderOldName { get; set; }
      public string? ReadTaskPath() => Path;
      public void Register(string executablePath) {
        Path = executablePath;
        Registrations++;
        UnderOldName = false;
      }
      public void Delete() {
        Path = null;
        UnderOldName = false;
      }
    }

    private static string Sha(byte[] data) {
      return Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    }

    /// <summary>The release's signed list (already verified), listing <paramref name="listed"/>.</summary>
    private Func<CancellationToken, Task<string>> SignedList(byte[] listed) {
      return _ => {
        Interlocked.Increment(ref checksumRequests);
        return Task.FromResult(Sha(Encoding.ASCII.GetBytes("the setup")) + "  OHM-Bench-Setup.exe\n" +
          Sha(listed) + "  OHMBench.exe\n");
      };
    }

    private ProtectedCopy Copy(Func<CancellationToken, Task<string>>? list = null,
      Func<string, bool>? isProtected = null) {
      return new ProtectedCopy(protectedFolder, list ?? SignedList(runningBytes),
        "OHMBench.exe", isProtected ?? (_ => true));
    }

    private ElevatedStartup Startup(FakeStore store, ProtectedCopy? copy = null, bool isTestCopy = false,
      Func<string, SemanticVersion?>? readVersion = null, string runningVersion = "1.1.3") {
      // By default a file is 1.1.3 when it holds the running bytes, else 1.1.2.
      return new ElevatedStartup(store, copy ?? Copy(), running, SemanticVersion.Parse(runningVersion), isTestCopy,
        readVersion ?? (path => File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(runningBytes)
          ? SemanticVersion.Parse("1.1.3") : SemanticVersion.Parse("1.1.2")));
    }

    private string ProtectedExe {
      get { return Path.Combine(protectedFolder, "OHMBench.exe"); }
    }

    // ---- where the task points --------------------------------------------------------

    [Fact]
    public void TurningItOnPointsTheTaskAtTheProtectedCopy() {
      FakeStore store = new FakeStore();
      ElevatedStartup startup = Startup(store);
      startup.Load();
      Assert.False(startup.Enabled);

      startup.Enable();

      Assert.True(startup.Enabled);
      Assert.Equal(ProtectedExe, store.Path, ignoreCase: true);
      Assert.NotEqual(running, store.Path, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void ATaskWithItsOldNameGetsTheNewOne() {
      // Folder "Open Hardware Monitor", task "Startup" up to 1.1.2.
      FakeStore store = new FakeStore { Path = ProtectedExe, UnderOldName = true };
      ElevatedStartup startup = Startup(store);

      startup.Load();

      Assert.True(startup.Enabled);
      Assert.Null(startup.Retargeted);
      Assert.Equal(1, store.Registrations);
      Assert.False(store.UnderOldName);
      Assert.Equal(ProtectedExe, store.Path, ignoreCase: true);
    }

    [Fact]
    public void ATestCopyLeavesTheOldNameAlone() {
      FakeStore store = new FakeStore { Path = ProtectedExe, UnderOldName = true };
      ElevatedStartup startup = Startup(store, isTestCopy: true);

      startup.Load();

      Assert.True(startup.Enabled);
      Assert.Equal(0, store.Registrations);
    }

    public static IEnumerable<object[]> OtherCopies() {
      // 1.1.2 and older pointed the task at the running copy.
      yield return new object[] { "running" };
      // A copy that is gone (deleted, or a USB stick that is not plugged in).
      yield return new object[] { "missing" };
      // An older copy left in another folder.
      yield return new object[] { "older" };
    }

    [Theory]
    [MemberData(nameof(OtherCopies))]
    public void ATaskThatStartsAnyOtherCopyIsMovedToTheProtectedCopy(string which) {
      string other = which == "running" ? running : Path.Combine(root, "Old", "OpenHardwareMonitor.exe");
      if (which == "older") {
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllText(other, "an older version");
      }
      FakeStore store = new FakeStore { Path = other };
      ElevatedStartup startup = Startup(store, readVersion: _ => SemanticVersion.Parse("1.1.1"));

      startup.Load();

      // Still on, as the user had it, but never starting a writable copy.
      Assert.True(startup.Enabled);
      Assert.Equal(ProtectedExe, store.Path, ignoreCase: true);
      Assert.Equal(other, startup.Retargeted);
    }

    [Fact]
    public void ATaskAtTheProtectedCopyIsLeftAsItIs() {
      FakeStore store = new FakeStore { Path = "\"" + ProtectedExe.ToUpperInvariant() + "\"" };
      ElevatedStartup startup = Startup(store);
      startup.Load();
      Assert.True(startup.Enabled);
      Assert.Equal(0, store.Registrations);
      Assert.Null(startup.Retargeted);
    }

    [Fact]
    public void ATestCopyNeverChangesTheTaskByItself() {
      string installed = Path.Combine(root, "Installed", "OpenHardwareMonitor.exe");
      FakeStore store = new FakeStore { Path = installed };
      ElevatedStartup startup = Startup(store, isTestCopy: true);
      startup.Load();
      Assert.Equal(installed, store.Path);
      Assert.Equal(0, store.Registrations);
      Assert.False(startup.Enabled);
    }

    // ---- turning it off ---------------------------------------------------------------

    [Fact]
    public async Task TurningItOffRemovesTheTaskAndTheCopyItMade() {
      FakeStore store = new FakeStore();
      ElevatedStartup startup = Startup(store);
      startup.Load();
      startup.Enable();
      Assert.True(await startup.EnsureCopyAsync(CancellationToken.None));
      Assert.True(File.Exists(ProtectedExe));

      startup.Disable();

      Assert.False(startup.Enabled);
      Assert.Null(store.Path);
      Assert.False(File.Exists(ProtectedExe));
    }

    [Fact]
    public void TurningItOffKeepsAnInstallationItDidNotMake() {
      // Setup's "install for all users" puts the program in the same folder.
      Directory.CreateDirectory(protectedFolder);
      File.WriteAllText(ProtectedExe, "installed for all users by setup");
      FakeStore store = new FakeStore { Path = ProtectedExe };
      ElevatedStartup startup = Startup(store);
      startup.Load();

      startup.Disable();

      Assert.Null(store.Path);
      Assert.Equal("installed for all users by setup", File.ReadAllText(ProtectedExe));
    }

    [Fact]
    public async Task TurningItOffKeepsACopyThatSetupInstalledOverLater() {
      FakeStore store = new FakeStore();
      ElevatedStartup startup = Startup(store);
      startup.Load();
      startup.Enable();
      await startup.EnsureCopyAsync(CancellationToken.None);
      // Later, setup installs for all users into the same folder.
      File.WriteAllText(ProtectedExe, "installed for all users by setup");
      File.WriteAllText(Path.Combine(protectedFolder, "unins000.dat"), "setup's uninstall log");

      startup.Disable();

      Assert.Null(store.Path);
      Assert.Equal("installed for all users by setup", File.ReadAllText(ProtectedExe));
    }

    // ---- uninstalling ------------------------------------------------------------------

    [Fact]
    public async Task UninstallRemovesTheTaskWhereverItPointsAndTheCopyItMade() {
      FakeStore store = new FakeStore();
      ElevatedStartup startup = Startup(store);
      startup.Load();
      startup.Enable();
      await startup.EnsureCopyAsync(CancellationToken.None);
      store.Path = Path.Combine(root, "Somewhere", "OpenHardwareMonitor.exe");

      ElevatedStartup.RemoveForUninstall(store, Copy());

      Assert.Null(store.Path);
      Assert.False(File.Exists(ProtectedExe));
      Assert.False(Directory.Exists(protectedFolder));
    }

    [Fact]
    public void UninstallKeepsAnInstallationBySetup() {
      Directory.CreateDirectory(protectedFolder);
      File.WriteAllText(ProtectedExe, "installed for all users by setup");
      FakeStore store = new FakeStore { Path = ProtectedExe };

      ElevatedStartup.RemoveForUninstall(store, Copy());

      Assert.Null(store.Path);
      Assert.True(File.Exists(ProtectedExe));
    }

    private static string RepositoryRoot() {
      string? dir = AppContext.BaseDirectory;
      while (dir != null && !File.Exists(Path.Combine(dir, "OpenHardwareMonitor.slnx")))
        dir = Path.GetDirectoryName(dir);
      return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }

    [Fact]
    public void SetupsUninstallerRunsTheProtectedCopyWithTheRemoveFlag() {
      string script = File.ReadAllText(Path.Combine(RepositoryRoot(), "packaging", "installer", "OHMBench.iss"));
      // The same flag, folder and marker as the application.
      Assert.Contains("'" + ElevatedStartup.UninstallFlag + "'", script);
      Assert.Contains("{commonpf64}\\" + ProtectedCopy.FolderName + "\\", script);
      Assert.Contains(ProtectedCopy.MarkerName, script);
      // Elevated from the protected copy, never from the folder being uninstalled
      // (a per-user folder any program could have changed).
      Assert.Contains("ShellExec('runas', ProtectedExe", script);
    }

    // ---- making the copy --------------------------------------------------------------

    [Fact]
    public async Task TheCopyIsMadeFromAVerifiedRelease() {
      FakeStore store = new FakeStore();
      ElevatedStartup startup = Startup(store);
      startup.Load();
      startup.Enable();
      Assert.True(startup.NeedsCopy);

      Assert.True(await startup.EnsureCopyAsync(CancellationToken.None));

      Assert.Equal(runningBytes, File.ReadAllBytes(ProtectedExe));
      Assert.False(startup.NeedsCopy);
      Assert.Empty(Directory.GetFiles(protectedFolder, "*.new"));
    }

    [Fact]
    public async Task ACopyThatIsAsNewIsNotMadeAgain() {
      Directory.CreateDirectory(protectedFolder);
      File.WriteAllText(ProtectedExe, "1.1.3 already there");
      FakeStore store = new FakeStore { Path = ProtectedExe };
      ElevatedStartup startup = Startup(store, readVersion: _ => SemanticVersion.Parse("1.1.3"));
      startup.Load();

      Assert.False(startup.NeedsCopy);
      Assert.False(await startup.EnsureCopyAsync(CancellationToken.None));

      Assert.Equal("1.1.3 already there", File.ReadAllText(ProtectedExe));
      Assert.Equal(0, checksumRequests);
    }

    [Fact]
    public async Task AnOlderCopyIsReplacedByTheVerifiedNewOne() {
      Directory.CreateDirectory(protectedFolder);
      File.WriteAllText(ProtectedExe, "1.1.2");
      FakeStore store = new FakeStore { Path = ProtectedExe };
      ElevatedStartup startup = Startup(store, readVersion: _ => SemanticVersion.Parse("1.1.2"));
      startup.Load();

      Assert.True(await startup.EnsureCopyAsync(CancellationToken.None));

      Assert.Equal(runningBytes, File.ReadAllBytes(ProtectedExe));
    }

    // A release candidate and the release share the file version (1.1.3.0):
    // only the full version tells them apart. Found preparing 1.1.3-rc.1.
    [Fact]
    public async Task AReleaseCandidateCopyIsReplacedByTheRelease() {
      Directory.CreateDirectory(protectedFolder);
      File.WriteAllText(ProtectedExe, "1.1.3-rc.1");
      FakeStore store = new FakeStore { Path = ProtectedExe };
      ElevatedStartup startup = Startup(store, readVersion: _ => SemanticVersion.Parse("1.1.3-rc.1+abc"));
      startup.Load();

      Assert.True(startup.NeedsCopy);
      Assert.True(await startup.EnsureCopyAsync(CancellationToken.None));
      Assert.Equal(runningBytes, File.ReadAllBytes(ProtectedExe));
    }

    [Fact]
    public void ALaterReleaseCandidateReplacesAnEarlierOne() {
      Directory.CreateDirectory(protectedFolder);
      File.WriteAllText(ProtectedExe, "1.1.3-rc.1");
      FakeStore store = new FakeStore { Path = ProtectedExe };
      ElevatedStartup startup = Startup(store, readVersion: _ => SemanticVersion.Parse("1.1.3-rc.1"),
        runningVersion: "1.1.3-rc.2");
      startup.Load();

      Assert.True(startup.NeedsCopy);
    }

    [Fact]
    public void AReleaseCopyIsNotReplacedByItsReleaseCandidateOrADevelopmentBuild() {
      Directory.CreateDirectory(protectedFolder);
      File.WriteAllText(ProtectedExe, "1.1.3");
      FakeStore store = new FakeStore { Path = ProtectedExe };
      foreach (string older in new[] { "1.1.3-rc.1", "1.1.3-dev+c0e010a" }) {
        ElevatedStartup startup = Startup(store, readVersion: _ => SemanticVersion.Parse("1.1.3+def"),
          runningVersion: older);
        startup.Load();
        Assert.False(startup.NeedsCopy, older);
      }
    }

    [Fact]
    public void ACopyWhoseVersionCannotBeReadIsReplaced() {
      Directory.CreateDirectory(protectedFolder);
      File.WriteAllText(ProtectedExe, "no version");
      FakeStore store = new FakeStore { Path = ProtectedExe };
      ElevatedStartup startup = Startup(store, readVersion: _ => null);
      startup.Load();

      Assert.True(startup.NeedsCopy);
    }

    [Fact]
    public async Task ACopyThatIsNotInTheSignedListIsRefused() {
      FakeStore store = new FakeStore();
      // A development build, or a file someone changed: its hash is not listed.
      ElevatedStartup startup = Startup(store, Copy(SignedList(Encoding.ASCII.GetBytes("something else"))));
      startup.Load();
      startup.Enable();

      ProtectedCopyException error = await Assert.ThrowsAsync<ProtectedCopyException>(() =>
        startup.EnsureCopyAsync(CancellationToken.None));

      Assert.Equal(ProtectedCopyProblem.NotVerified, error.Problem);
      Assert.False(File.Exists(ProtectedExe));
      Assert.True(!Directory.Exists(protectedFolder) || Directory.GetFiles(protectedFolder).Length == 0);
    }

    [Fact]
    public async Task AFolderOthersCanWriteToIsRefused() {
      FakeStore store = new FakeStore();
      // The real check: a folder in the temp folder belongs to the user.
      ElevatedStartup startup = Startup(store, Copy(isProtected: ProtectedLocation.IsProtected));
      startup.Load();
      startup.Enable();

      ProtectedCopyException error = await Assert.ThrowsAsync<ProtectedCopyException>(() =>
        startup.EnsureCopyAsync(CancellationToken.None));

      Assert.Equal(ProtectedCopyProblem.UnsafeFolder, error.Problem);
      Assert.False(File.Exists(ProtectedExe));
    }

    [Fact]
    public async Task NoConnectionIsReportedAsSuch() {
      FakeStore store = new FakeStore();
      ElevatedStartup startup = Startup(store, Copy(_ => Task.FromException<string>(
        new UpdateInstallException("GitHub could not be reached: no route"))));
      startup.Load();
      startup.Enable();

      ProtectedCopyException error = await Assert.ThrowsAsync<ProtectedCopyException>(() =>
        startup.EnsureCopyAsync(CancellationToken.None));

      Assert.Equal(ProtectedCopyProblem.Unreachable, error.Problem);
      Assert.False(File.Exists(ProtectedExe));
    }

    [Fact]
    public async Task ABadSignatureIsNotVerified() {
      FakeStore store = new FakeStore();
      ElevatedStartup startup = Startup(store, Copy(_ => Task.FromException<string>(
        new UpdateSignatureException())));
      startup.Load();
      startup.Enable();

      ProtectedCopyException error = await Assert.ThrowsAsync<ProtectedCopyException>(() =>
        startup.EnsureCopyAsync(CancellationToken.None));

      Assert.Equal(ProtectedCopyProblem.NotVerified, error.Problem);
    }

    // ---- the folder check -------------------------------------------------------------

    [Fact]
    public void AFolderOfTheUserIsNotProtected() {
      Assert.False(ProtectedLocation.IsProtected(running));
      Assert.False(ProtectedLocation.IsProtected(root));
      Assert.False(ProtectedLocation.IsProtected(Path.Combine(root, "does not exist", "x.exe")));
    }

    [Fact]
    public void AWindowsSystemFileIsProtected() {
      Assert.True(ProtectedLocation.IsProtected(Path.Combine(Environment.SystemDirectory, "kernel32.dll")));
      Assert.True(ProtectedLocation.IsProtected(Environment.SystemDirectory));
      // The protected copy relies on this.
      Assert.True(ProtectedLocation.IsProtected(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)));
    }

    // ---- which line of SHA256SUMS.txt -------------------------------------------------

    [Fact]
    public void EachArchitectureHasItsOwnChecksumLine() {
      Assert.Equal("OHMBench.exe", ProtectedCopy.ChecksumNameFor(Architecture.X64));
      // The ARM64 executable is only inside its zip; its line names it apart,
      // so tools that look up OHMBench.exe never match it.
      Assert.Equal("OHMBench-arm64.exe", ProtectedCopy.ChecksumNameFor(Architecture.Arm64));
      Assert.DoesNotContain("OHMBench.exe", ProtectedCopy.ChecksumNameFor(Architecture.Arm64));
    }

    // ---- the signed list from GitHub --------------------------------------------------

    private sealed class FakeGitHub : HttpMessageHandler {
      public Dictionary<string, byte[]> Bodies { get; } = new Dictionary<string, byte[]>();
      public List<string> Requested { get; } = new List<string>();

      protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken) {
        string url = request.RequestUri!.AbsoluteUri;
        lock (Requested)
          Requested.Add(url);
        HttpResponseMessage response = Bodies.TryGetValue(url, out byte[]? body)
          ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
          : new HttpResponseMessage(HttpStatusCode.NotFound);
        response.RequestMessage = request;
        return Task.FromResult(response);
      }
    }

    private const string Api = "https://api.github.com/repos/babuskaruska/openhardwaremonitor-2026";
    private const string Download = "https://github.com/babuskaruska/openhardwaremonitor-2026/releases/download/v1.1.3/";

    private static FakeGitHub Release(byte[] sums, byte[]? signature) {
      FakeGitHub github = new FakeGitHub();
      github.Bodies[Api + "/releases/tags/v1.1.3"] = Encoding.UTF8.GetBytes(
        "{\"tag_name\":\"v1.1.3\",\"assets\":[" +
        "{\"name\":\"OHMBench.exe\",\"size\":100,\"browser_download_url\":\"" + Download + "OHMBench.exe\"}," +
        (signature != null ? "{\"name\":\"SHA256SUMS.txt.sig\",\"size\":100,\"browser_download_url\":\"" +
          Download + "SHA256SUMS.txt.sig\"}," : "") +
        "{\"name\":\"SHA256SUMS.txt\",\"size\":100,\"browser_download_url\":\"" + Download + "SHA256SUMS.txt\"}]}");
      github.Bodies[Download + "SHA256SUMS.txt"] = sums;
      if (signature != null)
        github.Bodies[Download + "SHA256SUMS.txt.sig"] = signature;
      return github;
    }

    [Fact]
    public async Task TheListIsTakenFromTheReleaseOnlyWhenSigned() {
      byte[] sums = Encoding.UTF8.GetBytes(new string('c', 64) + "  OHMBench.exe\n");
      FakeGitHub github = Release(sums, TestSigningKey.First.SignText(sums));

      string text = await new UpdateInstaller("1.1.3", github, TestSigningKey.Keys)
        .GetVerifiedChecksumsAsync(new SemanticVersion(1, 1, 3), CancellationToken.None);

      Assert.Equal(Encoding.UTF8.GetString(sums), text);
      // Only the small files: the executable itself is not downloaded.
      Assert.DoesNotContain(Download + "OHMBench.exe", github.Requested);
    }

    [Fact]
    public async Task AVersionWithoutAReleaseIsNotVerifiedRatherThanUnreachable() {
      // A development build: GitHub has no release with its tag.
      FakeGitHub github = new FakeGitHub();
      ProtectedCopy copy = new ProtectedCopy(protectedFolder,
        token => new UpdateInstaller("1.1.3-dev", github, TestSigningKey.Keys)
          .GetVerifiedChecksumsAsync(new SemanticVersion(1, 1, 3), token),
        "OHMBench.exe", _ => true);

      ProtectedCopyException error = await Assert.ThrowsAsync<ProtectedCopyException>(() =>
        copy.InstallFromAsync(running, CancellationToken.None));

      Assert.Equal(ProtectedCopyProblem.NotVerified, error.Problem);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("wrong key")]
    public async Task AnUnsignedListIsRefused(string problem) {
      byte[] sums = Encoding.UTF8.GetBytes(new string('c', 64) + "  OHMBench.exe\n");
      FakeGitHub github = Release(sums, problem == "missing" ? null : TestSigningKey.Second.SignText(sums));

      await Assert.ThrowsAsync<UpdateSignatureException>(() =>
        new UpdateInstaller("1.1.3", github, TestSigningKey.Keys)
          .GetVerifiedChecksumsAsync(new SemanticVersion(1, 1, 3), CancellationToken.None));
    }
  }
}
