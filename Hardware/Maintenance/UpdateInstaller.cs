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
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>What <see cref="UpdateInstaller.CheckPendingUpdate"/> found at start-up.</summary>
  public enum PendingUpdateState {
    /// <summary>No update waits to be confirmed.</summary>
    None,
    /// <summary>The first start of a freshly installed version.</summary>
    FirstStart,
    /// <summary>A later start of a version that has not yet run long enough.</summary>
    Starting,
    /// <summary>The new version failed to start repeatedly; the previous one is back.</summary>
    RolledBack
  }

  public class UpdateInstallException : Exception {
    public UpdateInstallException(string message) : base(message) { }
    public UpdateInstallException(string message, Exception inner) : base(message, inner) { }
  }

  /// <summary>GitHub has no such release or asset (HTTP 404), as for a development build's version.</summary>
  public sealed class ReleaseNotFoundException : UpdateInstallException {
    public ReleaseNotFoundException(string message) : base(message) { }
  }

  /// <summary>
  /// Installs a release in place of the running executable, only when the user
  /// asks for it.
  ///
  /// The single-file executable is downloaded from the release, the release's
  /// SHA256SUMS.txt is checked against its signature (SHA256SUMS.txt.sig, see
  /// <see cref="UpdateSignature"/>), the executable's SHA-256 is checked
  /// against SHA256SUMS.txt, and only then is it swapped in: Windows allows renaming a running executable, so the current file
  /// becomes OHMBench.exe.old and the new one takes its name. The
  /// path stays the same, so shortcuts and the logon task start the new
  /// version. Installing in place matters: a downloaded copy elsewhere left
  /// the logon task starting the old one, which kept offering the update.
  /// </summary>
  public sealed class UpdateInstaller {

    /// <summary>The release asset, and the program file from 1.1.3.</summary>
    public const string ExecutableName = "OHMBench.exe";

    /// <summary>The program file up to 1.1.2; a copy of that name is updated in place and keeps it.</summary>
    public const string LegacyExecutableName = "OpenHardwareMonitor.exe";

    /// <summary>True when <paramref name="path"/> is the published single-file program, under either name.</summary>
    public static bool IsPublishedExecutable(string? path) {
      if (string.IsNullOrEmpty(path))
        return false;
      string name = Path.GetFileName(path);
      return string.Equals(name, ExecutableName, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, LegacyExecutableName, StringComparison.OrdinalIgnoreCase);
    }
    /// <summary>Next to the executable while a new version has not yet proven itself.</summary>
    public const string PendingSuffix = ".pending";
    /// <summary>A new version that was rolled back, kept until the next clean-up.</summary>
    public const string FailedSuffix = ".failed";
    /// <summary>Starts a new version gets before the previous one is restored.</summary>
    public const int MaxUnconfirmedStarts = 3;
    /// <summary>A download started from Settings › Updates, while it is incomplete.</summary>
    public const string DownloadSuffix = ".download";
    /// <summary>A background download for automatic installation, while it is incomplete.</summary>
    public const string StagingDownloadSuffix = ".staging";
    public const string ChecksumsName = "SHA256SUMS.txt";
    internal const long MaxExecutableBytes = 300L * 1024 * 1024;
    private const int MaxSmallBytes = 1024 * 1024;
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(10);

    private readonly HttpMessageHandler? handler;
    private readonly string userAgent;
    private readonly IReadOnlyList<string> trustedKeys;

    /// <param name="trustedKeys">The public keys a release's signature is
    /// checked against; null uses <see cref="UpdateSignature.TrustedPublicKeys"/>.
    /// Tests pass their own.</param>
    public UpdateInstaller(string? runningVersion = null, HttpMessageHandler? handler = null,
      IReadOnlyList<string>? trustedKeys = null) {
      this.handler = handler;
      this.trustedKeys = trustedKeys ?? UpdateSignature.TrustedPublicKeys;
      userAgent = "OpenHardwareMonitor/" + (runningVersion ?? "unknown") +
        " (+https://github.com/" + UpdateChecker.Repository + ")";
    }

    /// <summary>The asset addresses of a release, as far as installing needs them.</summary>
    internal sealed class ReleaseAssets {
      public ReleaseAssets(string executableUrl, long executableSize, string checksumsUrl,
        string? signatureUrl = null) {
        ExecutableUrl = executableUrl;
        ExecutableSize = executableSize;
        ChecksumsUrl = checksumsUrl;
        SignatureUrl = signatureUrl;
      }
      public string ExecutableUrl { get; }
      public long ExecutableSize { get; }
      public string ChecksumsUrl { get; }
      /// <summary>SHA256SUMS.txt.sig; null when the release has none.</summary>
      public string? SignatureUrl { get; }
    }

    /// <summary>The keys release signatures are checked against.</summary>
    internal IReadOnlyList<string> TrustedKeys {
      get { return trustedKeys; }
    }

    /// <summary>A verified download with the signed list it was checked against.</summary>
    internal sealed class VerifiedDownload {
      public VerifiedDownload(string path, byte[] sums, byte[]? signature) {
        Path = path;
        Sums = sums;
        Signature = signature;
      }
      public string Path { get; }
      /// <summary>The exact bytes of the release's SHA256SUMS.txt.</summary>
      public byte[] Sums { get; }
      /// <summary>The content of SHA256SUMS.txt.sig; null for a release that may be unsigned.</summary>
      public byte[]? Signature { get; }
    }

    /// <summary>
    /// Downloads and verifies the release's executable next to
    /// <paramref name="currentExecutable"/>. Returns the verified file, named
    /// the executable's own name plus ".download". Progress is reported from 0 to 1.
    /// </summary>
    /// <param name="downloadSuffix">Appended to the executable's name for the
    /// download. The background download of automatic updates uses its own
    /// name, so an Install clicked meanwhile cannot write into the same file.</param>
    public async Task<string> DownloadAsync(ReleaseInfo release, string currentExecutable,
      IProgress<double>? progress, CancellationToken cancellationToken,
      string downloadSuffix = DownloadSuffix) {
      return (await DownloadVerifiedAsync(release, currentExecutable, progress, cancellationToken,
        downloadSuffix).ConfigureAwait(false)).Path;
    }

    /// <summary>
    /// <see cref="DownloadAsync"/>, also returning the signed list, so a
    /// staged update can be checked against it again when it is installed.
    /// </summary>
    internal async Task<VerifiedDownload> DownloadVerifiedAsync(ReleaseInfo release,
      string currentExecutable, IProgress<double>? progress, CancellationToken cancellationToken,
      string downloadSuffix = DownloadSuffix) {
      if (release == null)
        throw new ArgumentNullException(nameof(release));
      string directory = Path.GetDirectoryName(Path.GetFullPath(currentExecutable)) ??
        throw new UpdateInstallException("The program folder could not be found.");
      // The running file's own name, so the clean-up after an update finds it.
      string target = Path.Combine(directory, Path.GetFileName(currentExecutable) + downloadSuffix);

      using (CancellationTokenSource timeout =
        CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)) {
        timeout.CancelAfter(Timeout);
        CancellationToken token = timeout.Token;
        using (HttpClient client = CreateClient()) {
          try {
            byte[] releaseJson = await GetSmallAsync(client,
              "/releases/tags/" + Uri.EscapeDataString(release.Tag), true, token)
              .ConfigureAwait(false);
            ReleaseAssets assets = ParseAssets(releaseJson);
            byte[] sums = await GetSmallAsync(client, assets.ChecksumsUrl, false, token)
              .ConfigureAwait(false);
            byte[]? signature = assets.SignatureUrl == null ? null :
              await GetSmallAsync(client, assets.SignatureUrl, false, token).ConfigureAwait(false);
            CheckSignature(release.Version, sums, signature, trustedKeys);
            string expected = FindChecksum(Encoding.UTF8.GetString(sums), ExecutableName) ??
              throw new UpdateInstallException("The release does not list a checksum for " +
                ExecutableName + ".");
            string actual = await DownloadFileAsync(client, assets, target, progress, token)
              .ConfigureAwait(false);
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) {
              TryDelete(target);
              throw new UpdateInstallException("The download did not match the release's " +
                "checksum, so it was not installed.");
            }
            return new VerifiedDownload(target, sums, signature);
          } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
            TryDelete(target);
            throw new UpdateInstallException("The download took too long.");
          } catch (HttpRequestException ex) {
            TryDelete(target);
            throw new UpdateInstallException("GitHub could not be reached: " + ex.Message, ex);
          } catch (IOException ex) {
            TryDelete(target);
            throw new UpdateInstallException("The new version could not be saved: " + ex.Message, ex);
          } catch (UnauthorizedAccessException ex) {
            TryDelete(target);
            throw new UpdateInstallException("OHM Bench may not write to its own " +
              "folder. Download the new version from the release page instead.", ex);
          }
        }
      }
    }

    /// <summary>
    /// The text of SHA256SUMS.txt of release v<paramref name="version"/>,
    /// after checking its signature (the executable is not downloaded). Start
    /// with Windows checks its protected copy against it (<see cref="ProtectedCopy"/>).
    /// Throws <see cref="UpdateSignatureException"/> when the list is not
    /// signed, another <see cref="UpdateInstallException"/> when it cannot be
    /// fetched.
    /// </summary>
    public async Task<string> GetVerifiedChecksumsAsync(SemanticVersion version,
      CancellationToken cancellationToken) {
      if (version == null)
        throw new ArgumentNullException(nameof(version));
      string tag = "v" + version;
      using (CancellationTokenSource timeout =
        CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)) {
        timeout.CancelAfter(TimeSpan.FromMinutes(1));
        CancellationToken token = timeout.Token;
        using (HttpClient client = CreateClient()) {
          try {
            byte[] releaseJson = await GetSmallAsync(client,
              "/releases/tags/" + Uri.EscapeDataString(tag), true, token).ConfigureAwait(false);
            ReleaseAssets assets = ParseAssets(releaseJson);
            byte[] sums = await GetSmallAsync(client, assets.ChecksumsUrl, false, token)
              .ConfigureAwait(false);
            byte[]? signature = assets.SignatureUrl == null ? null :
              await GetSmallAsync(client, assets.SignatureUrl, false, token).ConfigureAwait(false);
            CheckSignature(version, sums, signature, trustedKeys);
            return Encoding.UTF8.GetString(sums);
          } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
            throw new UpdateInstallException("GitHub took too long to answer.");
          } catch (HttpRequestException ex) {
            throw new UpdateInstallException("GitHub could not be reached: " + ex.Message, ex);
          }
        }
      }
    }

    private HttpClient CreateClient() {
      HttpMessageHandler messageHandler = handler ?? new SocketsHttpHandler {
        AutomaticDecompression = DecompressionMethods.All,
        AllowAutoRedirect = true
      };
      return new HttpClient(messageHandler, handler == null) {
        Timeout = System.Threading.Timeout.InfiniteTimeSpan
      };
    }

    /// <summary>
    /// Throws <see cref="UpdateSignatureException"/> unless the checksum list
    /// carries a valid signature by a trusted key. A release up to
    /// <see cref="UpdateSignature.LastUnsignedVersion"/> may have none; a
    /// signature that is present must always be valid.
    /// </summary>
    internal static void CheckSignature(SemanticVersion version, byte[] sums, byte[]? signature,
      IReadOnlyList<string> keys) {
      if (signature == null) {
        if (UpdateSignature.IsRequired(version)) {
          ApplicationLog.Warning("Update: version " + version + " has no " +
            UpdateSignature.SignatureName + "; it was not installed.");
          throw new UpdateSignatureException();
        }
        ApplicationLog.Info("Update: version " + version + " is not signed; it is checked by " +
          "its checksums only, which is allowed up to " + UpdateSignature.LastUnsignedVersion + ".");
        return;
      }
      if (!UpdateSignature.Verify(sums, signature, keys)) {
        ApplicationLog.Warning("Update: the signature of version " + version +
          " does not match the OHM Bench key; it was not installed.");
        throw new UpdateSignatureException();
      }
      ApplicationLog.Info("Update: the signature of version " + version + " is valid.");
    }

    /// <param name="url">An absolute address, or for the API a path below the repository.</param>
    private async Task<byte[]> GetSmallAsync(HttpClient client, string url, bool api,
      CancellationToken token) {
      using (HttpResponseMessage response = api
        ? await ReleaseRepository.GetFromApiAsync(client, url, u => CreateRequest(u, true),
          message => new UpdateInstallException(message), token).ConfigureAwait(false)
        : await SendAsync(client, url, token).ConfigureAwait(false)) {
        Check(response);
        using (Stream stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
        using (MemoryStream buffer = new MemoryStream()) {
          byte[] chunk = new byte[16 * 1024];
          int read;
          while ((read = await stream.ReadAsync(chunk.AsMemory(), token).ConfigureAwait(false)) > 0) {
            if (buffer.Length + read > MaxSmallBytes)
              throw new UpdateInstallException("The answer from GitHub was unexpectedly large.");
            buffer.Write(chunk, 0, read);
          }
          return buffer.ToArray();
        }
      }
    }

    private async Task<string> DownloadFileAsync(HttpClient client, ReleaseAssets assets,
      string target, IProgress<double>? progress, CancellationToken token) {
      using (HttpRequestMessage request = CreateRequest(assets.ExecutableUrl, false))
      using (HttpResponseMessage response = await client.SendAsync(request,
        HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false)) {
        Check(response);
        long expected = assets.ExecutableSize;
        long? length = response.Content.Headers.ContentLength;
        if (length.HasValue && expected > 0 && length.Value != expected)
          throw new UpdateInstallException("The download has an unexpected size.");
        DataPathGuard.Check(target);
        using (SHA256 sha = SHA256.Create())
        using (Stream input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
        using (FileStream output = new FileStream(target, FileMode.Create, FileAccess.Write,
          FileShare.None)) {
          // Below 85,000 bytes, so it is not a large object: one per download
          // used to land on the large object heap and force full collections.
          byte[] chunk = new byte[64 * 1024];
          long total = 0;
          int read;
          // Network reads return a few kilobytes at a time; reporting each
          // one flooded the window with thousands of updates and froze it.
          int reportedPercent = -1;
          while ((read = await input.ReadAsync(chunk.AsMemory(), token).ConfigureAwait(false)) > 0) {
            total += read;
            if (total > MaxExecutableBytes || (expected > 0 && total > expected))
              throw new UpdateInstallException("The download is larger than the release says.");
            sha.TransformBlock(chunk, 0, read, null, 0);
            await output.WriteAsync(chunk.AsMemory(0, read), token).ConfigureAwait(false);
            if (expected > 0 && progress != null) {
              int percent = (int)(total * 100 / expected);
              if (percent != reportedPercent) {
                reportedPercent = percent;
                progress.Report((double)total / expected);
              }
            }
          }
          sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
          if (expected > 0 && total != expected)
            throw new UpdateInstallException("The download ended early.");
          await output.FlushAsync(token).ConfigureAwait(false);
          output.Flush(true);
          return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
        }
      }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpClient client, string url,
      CancellationToken token) {
      using (HttpRequestMessage request = CreateRequest(url, false))
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
          .ConfigureAwait(false);
    }

    private HttpRequestMessage CreateRequest(string url, bool api) {
      HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url);
      request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
      if (api) {
        request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
      }
      return request;
    }

    private static void Check(HttpResponseMessage response) {
      // Release assets redirect to GitHub's download servers; any hop off
      // HTTPS is refused.
      Uri? final = response.RequestMessage?.RequestUri;
      if (final != null && final.Scheme != Uri.UriSchemeHttps)
        throw new UpdateInstallException("The download was redirected to an insecure address.");
      int status = (int)response.StatusCode;
      if (status == 403 || status == 429)
        throw new UpdateInstallException("GitHub is limiting requests from this network. " +
          "Try again later, or download the new version from the release page.");
      if (status == 404)
        throw new ReleaseNotFoundException("GitHub answered with an error (HTTP 404).");
      if (!response.IsSuccessStatusCode)
        throw new UpdateInstallException("GitHub answered with an error (HTTP " +
          status.ToString(CultureInfo.InvariantCulture) + ").");
    }

    /// <summary>
    /// Finds the executable and the checksum list among the release's assets.
    /// Both must be download addresses of this repository on github.com.
    /// </summary>
    internal static ReleaseAssets ParseAssets(byte[] json) {
      try {
        using (JsonDocument document = JsonDocument.Parse(json)) {
          string? exe = null, sums = null, signature = null;
          long exeSize = 0;
          if (document.RootElement.ValueKind == JsonValueKind.Object &&
            document.RootElement.TryGetProperty("assets", out JsonElement assets) &&
            assets.ValueKind == JsonValueKind.Array) {
            foreach (JsonElement asset in assets.EnumerateArray()) {
              if (asset.ValueKind != JsonValueKind.Object)
                continue;
              string? name = asset.TryGetProperty("name", out JsonElement n) &&
                n.ValueKind == JsonValueKind.String ? n.GetString() : null;
              string? url = asset.TryGetProperty("browser_download_url", out JsonElement u) &&
                u.ValueKind == JsonValueKind.String ? u.GetString() : null;
              if (name == null || !IsTrustedDownload(url))
                continue;
              if (name == ExecutableName) {
                exe = url;
                exeSize = asset.TryGetProperty("size", out JsonElement s) &&
                  s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out long size) ? size : 0;
              } else if (name == ChecksumsName) {
                sums = url;
              } else if (name == UpdateSignature.SignatureName) {
                signature = url;
              }
            }
          }
          if (exe == null)
            throw new UpdateInstallException("This release has no " + ExecutableName +
              " to install. Download it from the release page instead.");
          if (sums == null)
            throw new UpdateInstallException("This release has no checksums, so it cannot " +
              "be checked. Download it from the release page instead.");
          if (exeSize <= 0 || exeSize > MaxExecutableBytes)
            throw new UpdateInstallException("The release lists an unexpected file size.");
          return new ReleaseAssets(exe, exeSize, sums, signature);
        }
      } catch (JsonException) {
        throw new UpdateInstallException("The answer from GitHub could not be read.");
      }
    }

    internal static bool IsTrustedDownload(string? url) {
      return ReleaseRepository.IsTrustedDownload(url);
    }

    /// <summary>Reads "&lt;sha256&gt;  &lt;file&gt;" lines as written by the release workflow.</summary>
    internal static string? FindChecksum(string sums, string fileName) {
      foreach (string rawLine in sums.Split('\n')) {
        string line = rawLine.Trim().TrimStart((char)0xFEFF);
        int space = line.IndexOf(' ');
        if (space != 64)
          continue;
        string hash = line.Substring(0, 64);
        string name = line.Substring(space).Trim().TrimStart('*');
        if (string.Equals(name, fileName, StringComparison.Ordinal) && IsHex(hash))
          return hash.ToLowerInvariant();
      }
      return null;
    }

    private static bool IsHex(string text) {
      foreach (char c in text)
        if (!Uri.IsHexDigit(c))
          return false;
      return true;
    }

    /// <summary>
    /// Puts the verified download in place of the running executable. The
    /// running file is renamed, never deleted, and restored if anything fails.
    /// The previous version stays as "OHMBench.exe.old" until the
    /// new one confirms that it runs (<see cref="ConfirmUpdate"/>); until
    /// then <see cref="CheckPendingUpdate"/> can bring it back.
    /// </summary>
    public static void Replace(string downloaded, string currentExecutable) {
      string current = Path.GetFullPath(currentExecutable);
      string old = current + ".old";
      // Wait for a scanner to let go of the download before the running
      // version is moved aside, so the moment without a program file is as
      // short as two renames.
      WaitUntilUnused(downloaded);
      TryDelete(old);
      try {
        Move(current, old);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        throw new UpdateInstallException("The running version could not be moved aside: " +
          ex.Message, ex);
      }
      try {
        Move(downloaded, current);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        try {
          // Without this the program would be gone: nothing could start it again.
          Move(old, current);
        } catch (Exception) {
          // Nothing more can be done; the message below says what happened.
        }
        throw new UpdateInstallException("The new version could not be put in place: " +
          ex.Message, ex);
      }
      try {
        DataPathGuard.Check(current + PendingSuffix);
        File.WriteAllText(current + PendingSuffix, "0");
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        // Without the marker the update simply cannot be rolled back.
      }
    }

    /// <summary>
    /// Call once at start-up, before any window. Counts the starts of a new
    /// version that has not yet confirmed itself; when it reaches
    /// <see cref="MaxUnconfirmedStarts"/> without ever running long enough,
    /// the previous version is put back in place (the new one is kept as
    /// ".failed") and <see cref="PendingUpdateState.RolledBack"/> is returned:
    /// the caller then starts the executable again and exits. Never throws.
    /// </summary>
    public static PendingUpdateState CheckPendingUpdate(string currentExecutable,
      int maxStarts = MaxUnconfirmedStarts) {
      try {
        string current = Path.GetFullPath(currentExecutable);
        string pending = current + PendingSuffix;
        if (!File.Exists(pending))
          return PendingUpdateState.None;
        int.TryParse(File.ReadAllText(pending).Trim(), NumberStyles.Integer,
          CultureInfo.InvariantCulture, out int starts);
        string old = current + ".old";
        if (starts >= maxStarts && File.Exists(old)) {
          string failed = current + FailedSuffix;
          TryDelete(failed);
          Move(current, failed);
          try {
            Move(old, current);
          } catch (Exception) {
            Move(failed, current);
            throw;
          }
          TryDelete(pending);
          return PendingUpdateState.RolledBack;
        }
        DataPathGuard.Check(pending);
        File.WriteAllText(pending, (starts + 1).ToString(CultureInfo.InvariantCulture));
        return starts == 0 ? PendingUpdateState.FirstStart : PendingUpdateState.Starting;
      } catch (Exception) {
        // A start must never fail because of update bookkeeping.
        return PendingUpdateState.None;
      }
    }

    /// <summary>
    /// The new version has run long enough to be trusted: forget the previous
    /// one. Never throws.
    /// </summary>
    public static void ConfirmUpdate(string currentExecutable) {
      string current = Path.GetFullPath(currentExecutable);
      TryDelete(current + PendingSuffix);
      TryDelete(current + ".old");
    }

    /// <summary>
    /// After a roll-back: stop offering the version that failed, so the
    /// restored version does not install it again by itself.
    /// </summary>
    public static void RememberFailedVersion(ISettings settings, string? version) {
      if (settings != null && SemanticVersion.TryParse(version, out SemanticVersion? parsed))
        settings.SetValue(UpdateChecker.SkippedVersionKey, parsed!.ToString());
    }

    /// <summary>
    /// Removes what an update left behind. Call at startup. The previous
    /// version is kept while the new one is unconfirmed.
    /// </summary>
    public static void CleanUp(string currentExecutable) {
      string current = Path.GetFullPath(currentExecutable);
      if (!File.Exists(current + PendingSuffix))
        TryDelete(current + ".old");
      TryDelete(current + DownloadSuffix);
      TryDelete(current + StagingDownloadSuffix);
      TryDelete(current + FailedSuffix);
    }

    // A virus scanner opens a new executable the moment it is written and
    // holds it for a few hundred milliseconds; a rename in that window fails
    // with a sharing violation. Waiting a little is enough.
    // About 6 s in all: an antivirus scan of a 130 MB executable can hold it
    // for several seconds after the download.
    private static readonly int[] MoveRetryDelaysMilliseconds = { 100, 200, 400, 800, 1600, 3200 };

    /// <summary>File.Move, tried again a few times while the file is in use.</summary>
    internal static void Move(string source, string destination) {
      DataPathGuard.Check(source);
      DataPathGuard.Check(destination);
      for (int attempt = 0; ; attempt++) {
        try {
          File.Move(source, destination);
          return;
        } catch (IOException ex) when (
          // Access denied (no rights to the folder) does not pass by waiting.
          !(ex is FileNotFoundException) && !(ex is DirectoryNotFoundException) &&
          attempt < MoveRetryDelaysMilliseconds.Length && File.Exists(source) &&
          !File.Exists(destination)) {
          Thread.Sleep(MoveRetryDelaysMilliseconds[attempt]);
        }
      }
    }

    /// <summary>Waits briefly until nobody else has the file open. Never throws.</summary>
    private static void WaitUntilUnused(string path) {
      for (int attempt = 0; ; attempt++) {
        try {
          using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            return;
        } catch (Exception) when (attempt < MoveRetryDelaysMilliseconds.Length && File.Exists(path)) {
          Thread.Sleep(MoveRetryDelaysMilliseconds[attempt]);
        } catch (Exception) {
          // Missing or still busy: the move reports it.
          return;
        }
      }
    }

    private static void TryDelete(string path) {
      try {
        if (File.Exists(path)) {
          DataPathGuard.Check(path);
          File.Delete(path);
        }
      } catch (Exception) {
        // Still in use or not ours to delete; the next start tries again.
      }
    }
  }
}
