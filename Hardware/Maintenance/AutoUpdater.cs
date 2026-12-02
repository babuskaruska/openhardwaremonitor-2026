/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>A downloaded and verified release waiting next to the executable.</summary>
  public sealed class StagedUpdate {

    internal StagedUpdate(string tag, SemanticVersion version, string pageUrl, string sha256,
      long size, string path, byte[]? sums = null, byte[]? signature = null) {
      Tag = tag;
      Version = version;
      PageUrl = pageUrl;
      Sha256 = sha256;
      Size = size;
      Path = path;
      Sums = sums;
      Signature = signature;
    }

    public string Tag { get; }
    public SemanticVersion Version { get; }

    /// <summary>The release page, for the release notes.</summary>
    public string PageUrl { get; }
    public string Sha256 { get; }
    public long Size { get; }

    /// <summary>The verified executable, "OpenHardwareMonitor.exe.staged".</summary>
    public string Path { get; }

    /// <summary>The release's SHA256SUMS.txt, kept to check the file again before installing.</summary>
    internal byte[]? Sums { get; }

    /// <summary>Its signature (SHA256SUMS.txt.sig), if the release has one.</summary>
    internal byte[]? Signature { get; }
  }

  /// <summary>
  /// "Install updates automatically": when the update check finds a release,
  /// it is downloaded and verified in the background (<see cref="StageAsync"/>)
  /// and installed at a quiet moment: when Open Hardware Monitor exits, or at
  /// the next start before any window opens (<see cref="TakeForInstall"/>).
  /// A running recording or fan detection is never interrupted, because
  /// nothing restarts while the application is in use.
  ///
  /// Off by default: replacing a program that runs as administrator without
  /// asking should be the user's choice. Since 1.0.1 the checksum list must
  /// carry a valid signature by the OHM Bench key (see
  /// <see cref="UpdateSignature"/>), so a release that is not genuine is
  /// never staged; <see cref="LastProblem"/> then says so.
  ///
  /// The marker next to the staged file keeps the release's signed
  /// SHA256SUMS.txt and its signature. Before installing, the signature and
  /// the file's line in that list are checked again (no connection needed),
  /// so a staged file and marker written by anything else are never
  /// installed, however consistent they are with each other.
  ///
  /// No loops: each version is downloaded at most once per
  /// <see cref="UpdateChecker.CheckInterval"/> and installed at most once. If a
  /// start after an install still runs the older version, that version is
  /// not tried again automatically; Settings › Updates still offers it.
  /// </summary>
  public sealed class AutoUpdater {

    internal const string EnabledKey = "updates.autoInstall";
    internal const string DownloadAttemptKey = "updates.autoDownloadAttempt";
    internal const string InstallAttemptKey = "updates.autoInstallAttempt";

    public const string StagedSuffix = ".staged";
    public const string MarkerSuffix = ".staged.json";

    private readonly ISettings settings;
    private readonly string executable;
    private readonly Func<UpdateInstaller> installer;
    private readonly Func<DateTimeOffset> clock;
    private readonly object sync = new object();
    private Task<StagedUpdate?>? staging;

    /// <param name="executable">The executable updates replace.</param>
    /// <param name="installer">Creates the downloader; tests pass one with a fake handler.</param>
    public AutoUpdater(ISettings settings, string? runningVersion, string executable,
      Func<UpdateInstaller>? installer = null, Func<DateTimeOffset>? clock = null) {
      this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
      this.executable = Path.GetFullPath(executable ?? throw new ArgumentNullException(nameof(executable)));
      this.installer = installer ?? (() => new UpdateInstaller(runningVersion));
      this.clock = clock ?? (() => DateTimeOffset.UtcNow);
      SemanticVersion.TryParse(runningVersion, out SemanticVersion? parsed);
      RunningVersion = parsed;
    }

    public SemanticVersion? RunningVersion { get; }

    public string StagedPath {
      get { return executable + StagedSuffix; }
    }

    private string MarkerPath {
      get { return executable + MarkerSuffix; }
    }

    /// <summary>Off by default; see the class remarks.</summary>
    public bool Enabled {
      get { return settings.GetValue(EnabledKey, "false") == "true"; }
      set { settings.SetValue(EnabledKey, value ? "true" : "false"); }
    }

    /// <summary>The last reason staging or installing did not happen, for Settings.</summary>
    public string? LastProblem { get; private set; }

    public bool IsStaging {
      get {
        lock (sync)
          return staging != null;
      }
    }

    /// <summary>
    /// True when this copy may replace its own file: the folder accepts a new
    /// file. A copy under Program Files started without administrator rights
    /// cannot, and must not download for nothing.
    /// </summary>
    public bool CanReplaceExecutable() {
      string? directory = Path.GetDirectoryName(executable);
      if (directory == null)
        return false;
      string probe = Path.Combine(directory, ".ohm-write-test-" +
        Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
      try {
        DataPathGuard.Check(probe);
        using (new FileStream(probe, FileMode.Create, FileAccess.Write, FileShare.None, 1,
          FileOptions.DeleteOnClose)) {
        }
        return true;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return false;
      }
    }

    /// <summary>The staged update, if one is waiting and newer than this version.</summary>
    public StagedUpdate? Staged {
      get {
        StagedUpdate? staged = ReadMarker();
        if (staged == null || !File.Exists(staged.Path))
          return null;
        if (!UpdateChecker.IsNewer(staged.Version, RunningVersion))
          return null;
        return staged;
      }
    }

    /// <summary>
    /// Downloads and verifies <paramref name="release"/> unless it is already
    /// staged, was tried within the check interval, is not newer, or this
    /// copy cannot replace itself. Never throws; returns null when nothing
    /// was staged and sets <see cref="LastProblem"/>.
    /// </summary>
    public Task<StagedUpdate?> StageAsync(ReleaseInfo release, CancellationToken cancellationToken) {
      if (release == null)
        throw new ArgumentNullException(nameof(release));
      lock (sync) {
        if (staging != null)
          return staging;
        StagedUpdate? existing = Staged;
        if (existing != null && existing.Version.Equals(release.Version))
          return Task.FromResult<StagedUpdate?>(existing);
        if (!Enabled || !UpdateChecker.IsNewer(release.Version, RunningVersion) ||
          InstallFailedBefore(release.Version) || !DownloadDue(release.Version))
          return Task.FromResult<StagedUpdate?>(null);
        if (!CanReplaceExecutable()) {
          LastProblem = "OHM Bench may not write to its own folder, so it cannot " +
            "update itself. Start it as administrator, or download the new version yourself.";
          return Task.FromResult<StagedUpdate?>(null);
        }
        settings.SetValue(DownloadAttemptKey, release.Version + "|" + FormatTime(clock()));
        staging = Task.Run(() => StageCoreAsync(release, cancellationToken));
        return staging;
      }
    }

    private async Task<StagedUpdate?> StageCoreAsync(ReleaseInfo release,
      CancellationToken cancellationToken) {
      try {
        UpdateInstaller.VerifiedDownload download = await installer().DownloadVerifiedAsync(release,
          executable, null, cancellationToken, UpdateInstaller.StagingDownloadSuffix).ConfigureAwait(false);
        string downloaded = download.Path;
        // Verified by the download; keep the hash and the signed list to check again before installing.
        string sha = ComputeSha256(downloaded);
        long size = new FileInfo(downloaded).Length;
        DeleteStaged();
        DataPathGuard.Check(downloaded);
        DataPathGuard.Check(StagedPath);
        File.Move(downloaded, StagedPath, true);
        StagedUpdate staged = new StagedUpdate(release.Tag, release.Version, release.PageUrl,
          sha, size, StagedPath, download.Sums, download.Signature);
        WriteMarker(staged);
        LastProblem = null;
        ApplicationLog.Info("Automatic update: version " + release.Version +
          " is downloaded and verified; it installs when OHM Bench exits or starts.");
        return staged;
      } catch (OperationCanceledException) {
        return null;
      } catch (UpdateInstallException ex) {
        LastProblem = ex.Message;
        ApplicationLog.Warning("Automatic update: version " + release.Version +
          " could not be downloaded: " + ex.Message);
        return null;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        LastProblem = ex.Message;
        ApplicationLog.Warning("Automatic update: version " + release.Version +
          " could not be kept: " + ex.Message);
        return null;
      } finally {
        lock (sync)
          staging = null;
      }
    }

    /// <summary>
    /// Returns the staged update when it should be installed now: enabled,
    /// newer than this version, not tried before, and still intact. It is
    /// marked as tried before it is returned, so a failing install cannot
    /// repeat on every start. Returns null otherwise.
    /// </summary>
    public StagedUpdate? TakeForInstall() {
      if (!Enabled)
        return null;
      StagedUpdate? staged = Staged;
      if (staged == null)
        return null;
      if (InstallFailedBefore(staged.Version)) {
        // Tried and still not running it: stop here, and stop downloading it.
        DeleteStaged();
        return null;
      }
      if (!CanReplaceExecutable())
        return null;
      try {
        FileInfo file = new FileInfo(staged.Path);
        string actual = file.Length == staged.Size ? ComputeSha256(staged.Path) : "";
        if (!string.Equals(actual, staged.Sha256, StringComparison.OrdinalIgnoreCase)) {
          ApplicationLog.Warning("Automatic update: the downloaded version " + staged.Version +
            " changed on disk and was discarded.");
          DeleteStaged();
          return null;
        }
        if (!IsListedInSignedSums(staged, actual)) {
          ApplicationLog.Warning("Automatic update: the downloaded version " + staged.Version +
            " does not match the release's signed checksums and was discarded.");
          DeleteStaged();
          return null;
        }
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return null;
      }
      settings.SetValue(InstallAttemptKey, staged.Version.ToString());
      return staged;
    }

    /// <summary>
    /// True when the marker's checksum list carries a valid signature (or
    /// belongs to a version that may be unsigned) and lists
    /// <paramref name="sha256"/> for the executable.
    /// </summary>
    private bool IsListedInSignedSums(StagedUpdate staged, string sha256) {
      if (staged.Sums == null)
        return false;
      try {
        UpdateInstaller.CheckSignature(staged.Version, staged.Sums, staged.Signature,
          installer().TrustedKeys);
      } catch (UpdateSignatureException) {
        return false;
      }
      string? listed = UpdateInstaller.FindChecksum(Encoding.UTF8.GetString(staged.Sums),
        UpdateInstaller.ExecutableName);
      return listed != null && string.Equals(listed, sha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Swaps the staged file in; see <see cref="UpdateInstaller.Replace"/>.</summary>
    public void Install(StagedUpdate staged) {
      if (staged == null)
        throw new ArgumentNullException(nameof(staged));
      UpdateInstaller.Replace(staged.Path, executable);
      TryDelete(MarkerPath);
      ApplicationLog.Info("Automatic update: installed version " + staged.Version + ".");
    }

    /// <summary>The command line that restarts the executable after the swap.</summary>
    public static string RestartArguments(int processId) {
      return "--wait-for-pid " + processId.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// True when this version was installed automatically before and the
    /// application is still not running it.
    /// </summary>
    public bool InstallFailedBefore(SemanticVersion version) {
      return SemanticVersion.TryParse(settings.GetValue(InstallAttemptKey, ""),
        out SemanticVersion? tried) && tried!.Equals(version) &&
        UpdateChecker.IsNewer(version, RunningVersion);
    }

    /// <summary>Removes a staged update that is obsolete or no longer wanted. Call at startup.</summary>
    public void CleanUp() {
      StagedUpdate? marker = ReadMarker();
      bool obsolete = marker == null || !UpdateChecker.IsNewer(marker.Version, RunningVersion);
      if (obsolete || !Enabled)
        DeleteStaged();
    }

    private bool DownloadDue(SemanticVersion version) {
      string text = settings.GetValue(DownloadAttemptKey, "");
      int bar = text.IndexOf('|');
      if (bar <= 0 || !SemanticVersion.TryParse(text.Substring(0, bar), out SemanticVersion? tried) ||
        !tried!.Equals(version))
        return true;
      if (!DateTimeOffset.TryParse(text.Substring(bar + 1), CultureInfo.InvariantCulture,
        DateTimeStyles.RoundtripKind, out DateTimeOffset when))
        return true;
      DateTimeOffset now = clock();
      return when > now + TimeSpan.FromMinutes(5) || now - when >= UpdateChecker.CheckInterval;
    }

    private void DeleteStaged() {
      TryDelete(StagedPath);
      TryDelete(MarkerPath);
    }

    private StagedUpdate? ReadMarker() {
      try {
        if (!File.Exists(MarkerPath))
          return null;
        using (JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(MarkerPath))) {
          JsonElement root = document.RootElement;
          string? tag = root.GetProperty("tag").GetString();
          string? sha = root.GetProperty("sha256").GetString();
          long size = root.GetProperty("size").GetInt64();
          if (tag == null || sha == null || sha.Length != 64 ||
            !SemanticVersion.TryParse(tag, out SemanticVersion? version))
            return null;
          string page = UpdateChecker.TrustedPageUrl(
            root.TryGetProperty("page", out JsonElement p) ? p.GetString() : null, tag);
          return new StagedUpdate(tag, version!, page, sha, size, StagedPath,
            ReadBase64(root, "sums"), ReadBase64(root, "signature"));
        }
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
        ex is JsonException || ex is InvalidOperationException || ex is System.Collections.Generic.KeyNotFoundException) {
        return null;
      }
    }

    private static byte[]? ReadBase64(JsonElement root, string name) {
      if (!root.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
        return null;
      try {
        return Convert.FromBase64String(value.GetString()!);
      } catch (FormatException) {
        return null;
      }
    }

    private void WriteMarker(StagedUpdate staged) {
      using MemoryStream stream = new MemoryStream();
      using (Utf8JsonWriter json = new Utf8JsonWriter(stream)) {
        json.WriteStartObject();
        json.WriteString("tag", staged.Tag);
        json.WriteString("page", staged.PageUrl);
        json.WriteString("sha256", staged.Sha256);
        json.WriteNumber("size", staged.Size);
        if (staged.Sums != null)
          json.WriteString("sums", Convert.ToBase64String(staged.Sums));
        if (staged.Signature != null)
          json.WriteString("signature", Convert.ToBase64String(staged.Signature));
        json.WriteString("downloaded", FormatTime(clock()));
        json.WriteEndObject();
      }
      DataPathGuard.Check(MarkerPath);
      File.WriteAllBytes(MarkerPath, stream.ToArray());
    }

    internal static string ComputeSha256(string path) {
      using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
      using (SHA256 sha = SHA256.Create())
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }

    private static string FormatTime(DateTimeOffset time) {
      return time.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
    }

    private static void TryDelete(string path) {
      try {
        if (File.Exists(path)) {
          DataPathGuard.Check(path);
          File.Delete(path);
        }
      } catch (Exception) {
        // In use or not ours; the next start tries again.
      }
    }
  }
}
