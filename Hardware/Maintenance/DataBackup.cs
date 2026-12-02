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
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>Thrown for a backup that cannot be read or restored; the message is a sentence for the user.</summary>
  public sealed class DataBackupException : Exception {
    public DataBackupException(string message) : base(message) { }
    public DataBackupException(string message, Exception inner) : base(message, inner) { }
  }

  /// <summary>One file in a backup.</summary>
  public sealed class DataBackupFile {
    public DataBackupFile(string name, long size, string sha256) {
      Name = name;
      Size = size;
      Sha256 = sha256;
    }

    /// <summary>Relative to the data folder, with forward slashes.</summary>
    public string Name { get; }
    public long Size { get; }
    public string Sha256 { get; }
  }

  /// <summary>What a backup holds, read from its manifest and checked against its files.</summary>
  public sealed class DataBackupManifest {
    public DataBackupManifest(string appVersion, DateTimeOffset created, IReadOnlyList<DataBackupFile> files) {
      AppVersion = appVersion;
      Created = created;
      Files = files;
    }

    public string AppVersion { get; }
    public DateTimeOffset Created { get; }
    public IReadOnlyList<DataBackupFile> Files { get; }

    public long TotalSize {
      get {
        long total = 0;
        foreach (DataBackupFile file in Files)
          total += file.Size;
        return total;
      }
    }
  }

  /// <summary>The outcome of a restore applied at start-up.</summary>
  public sealed class DataRestoreResult {
    public DataRestoreResult(int restored, string? safetyFolder) {
      Restored = restored;
      SafetyFolder = safetyFolder;
    }

    public int Restored { get; }

    /// <summary>Where the files that were replaced were kept, or null when nothing was replaced.</summary>
    public string? SafetyFolder { get; }
  }

  /// <summary>
  /// Backs up and restores the settings and everything the application has
  /// learned: OpenHardwareMonitor.config (fan curves and tuning, alert rules
  /// and lighting profiles live in it), the history files (cooling, energy,
  /// prices, drive wear, network usage, throttling, stability test runs,
  /// benchmarks), the stress test certificates and the sensor panels the
  /// user designed (panels\*.json and their images). Logs, crash and
  /// problem reports, PawnIO modules, update downloads, fans-under-control.txt
  /// and the files the stores move aside are left out.
  ///
  /// A restore never writes over files the running application still owns:
  /// <see cref="Stage"/> unpacks a checked backup into a folder of its own,
  /// the application restarts, and the new process calls
  /// <see cref="ApplyPending"/> before it reads anything. The files it
  /// replaces are moved into Backups\before-restore-&lt;time&gt; first.
  /// </summary>
  public static class DataBackup {

    public const string Format = "ohm-backup";
    /// <summary>The newest format this version reads.</summary>
    public const int FormatVersion = 2;
    /// <summary>
    /// Written when the backup holds only what 1.0.1 knows. A backup with the
    /// long history or panels is version 2, so 1.0.1 says "made by a newer
    /// version, update first" instead of refusing a file it does not know.
    /// </summary>
    internal const int BaseFormatVersion = 1;

    /// <summary>The format version a backup of <paramref name="names"/> is written with.</summary>
    internal static int VersionFor(IEnumerable<string> names) {
      foreach (string name in names)
        if (IsHistory(name) || name.StartsWith(PanelsFolder + "/", StringComparison.OrdinalIgnoreCase))
          return FormatVersion;
      return BaseFormatVersion;
    }
    public const string ManifestName = "manifest.json";
    public const string ConfigurationName = "OpenHardwareMonitor.config";
    public const string CertificatesFolder = "Certificates";

    /// <summary>The user's sensor panels (<see cref="Panels.PanelStore"/>) and, below it, their images.</summary>
    public const string PanelsFolder = Panels.PanelStore.FolderName;
    private const string PanelImagesFolder = PanelsFolder + "/images";

    /// <summary>
    /// The long sensor history (history\ in the data folder). It can be tens
    /// of megabytes, so a backup takes it only when asked to.
    /// </summary>
    public const string HistoryFolder = "history";

    /// <summary>A checked backup waiting for the next start.</summary>
    public const string PendingFolder = "restore-pending";

    /// <summary>Written last when staging, so a half-written folder is never applied.</summary>
    public const string ReadyMarker = ".ready";

    /// <summary>Where replaced files are kept.</summary>
    public const string SafetyRoot = "Backups";

    /// <summary>The suggested file name for a new backup.</summary>
    public static string SuggestedFileName(DateTime now) {
      return "OpenHardwareMonitor-backup-" + now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".zip";
    }

    // Limits against damaged or hostile archives.
    internal const long MaxFileSize = 128L * 1024 * 1024;
    internal const long MaxTotalSize = 512L * 1024 * 1024;
    internal const int MaxFiles = 2000;

    // The history files have one dot: "cooling-history.json". The copies the
    // stores move aside ("cooling-history.corrupt-2026….json", ".v3.json"),
    // the ".bak" of the previous save and update markers (".staged.json")
    // have more and are left out.
    private static readonly Regex DataFileName = new Regex(@"^[A-Za-z0-9_-]+\.json$",
      RegexOptions.CultureInvariant);

    private static readonly Regex CertificateName = new Regex(@"^[A-Za-z0-9 _.()-]+$",
      RegexOptions.CultureInvariant);

    // The long history: its series list and data files ("min-20261130.ohh"),
    // not the ".bak" of the list or files set aside.
    private static readonly Regex HistoryFileName = new Regex(@"^(series\.json|(raw|min)-[0-9]{8}\.ohh|q15-[0-9]{6}\.ohh)$",
      RegexOptions.CultureInvariant);

    /// <summary>True for a relative name (forward slashes) a backup may hold.</summary>
    public static bool IsIncluded(string name) {
      if (string.IsNullOrEmpty(name) || name.Length > 200 ||
        string.Equals(name, ManifestName, StringComparison.OrdinalIgnoreCase))
        return false;
      if (string.Equals(name, ConfigurationName, StringComparison.OrdinalIgnoreCase))
        return true;
      if (DataFileName.IsMatch(name))
        return true;
      const string history = HistoryFolder + "/";
      if (name.StartsWith(history, StringComparison.OrdinalIgnoreCase))
        return HistoryFileName.IsMatch(name.Substring(history.Length));
      // Panels: plain names only, checked as the panel store checks them
      // (no folders, no "..", no device names); panels\deleted is left out.
      const string images = PanelImagesFolder + "/";
      if (name.StartsWith(images, StringComparison.OrdinalIgnoreCase))
        return Panels.PanelStore.IsSafeImageName(name.Substring(images.Length));
      const string panels = PanelsFolder + "/";
      if (name.StartsWith(panels, StringComparison.OrdinalIgnoreCase))
        return Panels.PanelStore.IsSafeFileName(name.Substring(panels.Length));
      const string prefix = CertificatesFolder + "/";
      if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) {
        string file = name.Substring(prefix.Length);
        return file.Length > 0 && file != "." && file != ".." && !file.StartsWith(".", StringComparison.Ordinal) &&
          CertificateName.IsMatch(file);
      }
      return false;
    }

    /// <summary>True for a file of the long sensor history.</summary>
    public static bool IsHistory(string name) {
      return name.StartsWith(HistoryFolder + "/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The files of <paramref name="dataDirectory"/> a backup takes, as
    /// relative names, sorted; the long history only with
    /// <paramref name="includeHistory"/>.
    /// </summary>
    public static List<string> CollectFiles(string dataDirectory, bool includeHistory) {
      List<string> names = CollectFiles(dataDirectory);
      if (!includeHistory)
        return names;
      string history = Path.Combine(dataDirectory, HistoryFolder);
      if (Directory.Exists(history))
        foreach (string path in Directory.GetFiles(history)) {
          string name = HistoryFolder + "/" + Path.GetFileName(path);
          if (IsIncluded(name))
            names.Add(name);
        }
      names.Sort(StringComparer.OrdinalIgnoreCase);
      return names;
    }

    /// <summary>The bytes the long history takes in <paramref name="dataDirectory"/>.</summary>
    public static long HistorySize(string dataDirectory) {
      long total = 0;
      string history = Path.Combine(dataDirectory, HistoryFolder);
      if (Directory.Exists(history))
        foreach (string path in Directory.GetFiles(history))
          if (IsIncluded(HistoryFolder + "/" + Path.GetFileName(path))) {
            try {
              total += new FileInfo(path).Length;
            } catch (IOException) {
            }
          }
      return total;
    }

    /// <summary>The files of <paramref name="dataDirectory"/> a backup takes (without the long history), as relative names, sorted.</summary>
    public static List<string> CollectFiles(string dataDirectory) {
      List<string> names = new List<string>();
      if (!Directory.Exists(dataDirectory))
        return names;
      foreach (string path in Directory.GetFiles(dataDirectory)) {
        string name = Path.GetFileName(path);
        if (IsIncluded(name))
          names.Add(name);
      }
      foreach (string folder in new[] { CertificatesFolder, PanelsFolder, PanelImagesFolder }) {
        string full = Path.Combine(dataDirectory, folder.Replace('/', Path.DirectorySeparatorChar));
        if (Directory.Exists(full))
          foreach (string path in Directory.GetFiles(full)) {
            string name = folder + "/" + Path.GetFileName(path);
            if (IsIncluded(name))
              names.Add(name);
          }
      }
      names.Sort(StringComparer.OrdinalIgnoreCase);
      return names;
    }

    // ---- create -----------------------------------------------------------------

    /// <summary>
    /// Writes a backup of <paramref name="dataDirectory"/> to
    /// <paramref name="zipPath"/> (through a temporary file, so a failed
    /// write never leaves a half backup). Files in use are read with
    /// sharing, as the application keeps running.
    /// </summary>
    public static DataBackupManifest Create(string dataDirectory, string zipPath, string appVersion,
      DateTimeOffset now) {
      return Create(dataDirectory, zipPath, appVersion, now, false);
    }

    /// <summary>
    /// As <see cref="Create(string, string, string, DateTimeOffset)"/>, with the
    /// long sensor history when <paramref name="includeHistory"/> is set (as
    /// much of it as fits the size a restore accepts, newest files first).
    /// </summary>
    public static DataBackupManifest Create(string dataDirectory, string zipPath, string appVersion,
      DateTimeOffset now, bool includeHistory) {
      List<string> names = CollectFiles(dataDirectory, includeHistory);
      if (includeHistory)
        names = FitHistory(dataDirectory, names);
      if (names.Count == 0)
        throw new DataBackupException("There is nothing to back up yet: the data folder has no settings or learned data.");
      string temporary = zipPath + ".tmp";
      List<DataBackupFile> files = new List<DataBackupFile>();
      try {
        DataPathGuard.Check(temporary);
        DataPathGuard.Check(zipPath);
        using (FileStream output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        using (ZipArchive archive = new ZipArchive(output, ZipArchiveMode.Create)) {
          foreach (string name in names) {
            byte[] data;
            try {
              data = ReadShared(Path.Combine(dataDirectory, name.Replace('/', Path.DirectorySeparatorChar)));
            } catch (FileNotFoundException) {
              continue; // Removed while backing up.
            }
            ZipArchiveEntry entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            entry.LastWriteTime = now;
            using (Stream stream = entry.Open())
              stream.Write(data, 0, data.Length);
            files.Add(new DataBackupFile(name, data.LongLength, Hash(data)));
          }
          DataBackupManifest manifest = new DataBackupManifest(appVersion, now, files);
          ZipArchiveEntry manifestEntry = archive.CreateEntry(ManifestName, CompressionLevel.Optimal);
          manifestEntry.LastWriteTime = now;
          using (Stream stream = manifestEntry.Open())
            stream.Write(WriteManifest(manifest));
        }
        File.Move(temporary, zipPath, true);
      } catch (DataBackupException) {
        TryDelete(temporary);   // a file too large to back up: no half-written archive is left behind
        throw;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        TryDelete(temporary);
        throw new DataBackupException("The backup could not be written: " + ex.Message, ex);
      }
      return new DataBackupManifest(appVersion, now, files);
    }

    private static byte[] ReadShared(string path) {
      using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read,
        FileShare.ReadWrite | FileShare.Delete)) {
        if (stream.Length > MaxFileSize)
          throw new DataBackupException(Path.GetFileName(path) + " is too large to back up.");
        byte[] data = new byte[stream.Length];
        int read = 0;
        while (read < data.Length) {
          int n = stream.Read(data, read, data.Length - read);
          if (n == 0)
            break;
          read += n;
        }
        if (read != data.Length)
          Array.Resize(ref data, read);
        return data;
      }
    }

    private static string Hash(byte[] data) {
      return Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    }

    private static byte[] WriteManifest(DataBackupManifest manifest) {
      using (MemoryStream stream = new MemoryStream()) {
        using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true })) {
          writer.WriteStartObject();
          writer.WriteString("format", Format);
          writer.WriteNumber("version", VersionFor(manifest.Files.Select(f => f.Name)));
          writer.WriteString("app", manifest.AppVersion);
          writer.WriteString("created", manifest.Created.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
          writer.WriteStartArray("files");
          foreach (DataBackupFile file in manifest.Files) {
            writer.WriteStartObject();
            writer.WriteString("name", file.Name);
            writer.WriteNumber("size", file.Size);
            writer.WriteString("sha256", file.Sha256);
            writer.WriteEndObject();
          }
          writer.WriteEndArray();
          writer.WriteEndObject();
        }
        return stream.ToArray();
      }
    }

    // ---- read and check -----------------------------------------------------------

    /// <summary>Opens a backup and checks its manifest and every file against it.</summary>
    public static DataBackupManifest Read(string zipPath) {
      try {
        using (FileStream input = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (ZipArchive archive = new ZipArchive(input, ZipArchiveMode.Read))
          return Check(archive, null);
      } catch (DataBackupException) {
        throw;
      } catch (InvalidDataException ex) {
        throw new DataBackupException("This is not an OHM Bench backup, or the file is damaged.", ex);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        throw new DataBackupException("The backup could not be read: " + ex.Message, ex);
      }
    }

    /// <summary>
    /// Checks the archive; with <paramref name="extractTo"/>, also writes each
    /// checked file there.
    /// </summary>
    private static DataBackupManifest Check(ZipArchive archive, string? extractTo) {
      ZipArchiveEntry? manifestEntry = archive.GetEntry(ManifestName);
      if (manifestEntry == null)
        throw new DataBackupException("This is not an OHM Bench backup: it has no manifest.");
      if (manifestEntry.Length > 1024 * 1024)
        throw new DataBackupException("The backup's manifest is damaged.");
      DataBackupManifest manifest = ParseManifest(ReadEntry(manifestEntry, 1024 * 1024));

      HashSet<string> listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (DataBackupFile file in manifest.Files)
        listed.Add(file.Name);
      foreach (ZipArchiveEntry entry in archive.Entries) {
        if (entry.FullName == ManifestName)
          continue;
        if (!listed.Contains(entry.FullName))
          throw new DataBackupException("The backup holds a file its manifest does not list (" + entry.FullName + ").");
      }

      long total = 0;
      foreach (DataBackupFile file in manifest.Files) {
        ZipArchiveEntry? entry = archive.GetEntry(file.Name);
        if (entry == null)
          throw new DataBackupException("The backup is incomplete: " + file.Name + " is missing.");
        total += file.Size;
        if (entry.Length != file.Size || total > MaxTotalSize)
          throw new DataBackupException("The backup is damaged: " + file.Name + " has the wrong size.");
        byte[] data = ReadEntry(entry, MaxFileSize);
        if (data.LongLength != file.Size || !string.Equals(Hash(data), file.Sha256, StringComparison.OrdinalIgnoreCase))
          throw new DataBackupException("The backup is damaged: " + file.Name + " does not match its checksum.");
        if (extractTo != null) {
          string target = Path.Combine(extractTo, file.Name.Replace('/', Path.DirectorySeparatorChar));
          DataPathGuard.Check(target);
          Directory.CreateDirectory(Path.GetDirectoryName(target)!);
          DataPathGuard.Check(target);
          File.WriteAllBytes(target, data);
        }
      }
      return manifest;
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry, long limit) {
      if (entry.Length > limit)
        throw new DataBackupException("The backup is damaged: " + entry.FullName + " is too large.");
      using (Stream stream = entry.Open())
      using (MemoryStream memory = new MemoryStream((int)Math.Max(0, entry.Length))) {
        byte[] buffer = new byte[81920];
        int n;
        while ((n = stream.Read(buffer, 0, buffer.Length)) > 0) {
          memory.Write(buffer, 0, n);
          if (memory.Length > limit)
            throw new DataBackupException("The backup is damaged: " + entry.FullName + " is too large.");
        }
        return memory.ToArray();
      }
    }

    internal static DataBackupManifest ParseManifest(byte[] data) {
      try {
        using (JsonDocument document = JsonDocument.Parse(data)) {
          JsonElement root = document.RootElement;
          if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("format", out JsonElement format) || format.ValueKind != JsonValueKind.String ||
            format.GetString() != Format)
            throw new DataBackupException("This is not an OHM Bench backup.");
          if (!root.TryGetProperty("version", out JsonElement version) || !version.TryGetInt32(out int v) || v < 1)
            throw new DataBackupException("The backup's manifest is damaged.");
          if (v > FormatVersion)
            throw new DataBackupException("The backup was made by a newer version of OHM Bench. " +
              "Update first, then restore it.");
          string app = root.TryGetProperty("app", out JsonElement appElement) &&
            appElement.ValueKind == JsonValueKind.String ? appElement.GetString() ?? "" : "";
          DateTimeOffset created = root.TryGetProperty("created", out JsonElement createdElement) &&
            createdElement.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(createdElement.GetString(), CultureInfo.InvariantCulture,
              DateTimeStyles.RoundtripKind, out DateTimeOffset time) ? time : DateTimeOffset.MinValue;
          if (!root.TryGetProperty("files", out JsonElement filesElement) || filesElement.ValueKind != JsonValueKind.Array)
            throw new DataBackupException("The backup's manifest is damaged.");
          List<DataBackupFile> files = new List<DataBackupFile>();
          HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
          foreach (JsonElement item in filesElement.EnumerateArray()) {
            if (files.Count >= MaxFiles)
              throw new DataBackupException("The backup holds too many files.");
            string name = item.TryGetProperty("name", out JsonElement n) && n.ValueKind == JsonValueKind.String
              ? n.GetString() ?? "" : "";
            if (!IsIncluded(name))
              throw new DataBackupException("The backup holds a file that is not settings or learned data (" +
                (name.Length > 60 ? name.Substring(0, 60) + "…" : name) + ").");
            if (!seen.Add(name))
              throw new DataBackupException("The backup's manifest lists " + name + " twice.");
            if (!item.TryGetProperty("size", out JsonElement s) || !s.TryGetInt64(out long size) ||
              size < 0 || size > MaxFileSize)
              throw new DataBackupException("The backup's manifest is damaged.");
            string hash = item.TryGetProperty("sha256", out JsonElement h) && h.ValueKind == JsonValueKind.String
              ? h.GetString() ?? "" : "";
            if (hash.Length != 64)
              throw new DataBackupException("The backup's manifest is damaged.");
            files.Add(new DataBackupFile(name, size, hash));
          }
          if (files.Count == 0)
            throw new DataBackupException("The backup is empty.");
          return new DataBackupManifest(app, created, files);
        }
      } catch (JsonException ex) {
        throw new DataBackupException("The backup's manifest is damaged.", ex);
      }
    }

    // ---- restore --------------------------------------------------------------------

    /// <summary>The files a restore of <paramref name="manifest"/> would replace in the data folder.</summary>
    public static List<string> WouldReplace(DataBackupManifest manifest, string dataDirectory) {
      List<string> replaced = new List<string>();
      foreach (DataBackupFile file in manifest.Files)
        if (File.Exists(Path.Combine(dataDirectory, file.Name.Replace('/', Path.DirectorySeparatorChar))))
          replaced.Add(file.Name);
      return replaced;
    }

    /// <summary>
    /// Checks the backup again and unpacks it into the pending folder of
    /// <paramref name="dataDirectory"/>; the next start applies it.
    /// </summary>
    public static DataBackupManifest Stage(string zipPath, string dataDirectory) {
      string pending = Path.Combine(dataDirectory, PendingFolder);
      try {
        DeleteFolder(pending);
        Directory.CreateDirectory(pending);
        DataBackupManifest manifest;
        using (FileStream input = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (ZipArchive archive = new ZipArchive(input, ZipArchiveMode.Read))
          manifest = Check(archive, pending);
        DataPathGuard.Check(Path.Combine(pending, ReadyMarker));
        File.WriteAllText(Path.Combine(pending, ReadyMarker), manifest.AppVersion);
        return manifest;
      } catch (DataBackupException) {
        DeleteFolder(pending);
        throw;
      } catch (InvalidDataException ex) {
        DeleteFolder(pending);
        throw new DataBackupException("This is not an OHM Bench backup, or the file is damaged.", ex);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        DeleteFolder(pending);
        throw new DataBackupException("The backup could not be prepared: " + ex.Message, ex);
      }
    }

    /// <summary>True when a staged restore waits for the next start.</summary>
    public static bool HasPending(string dataDirectory) {
      return File.Exists(Path.Combine(dataDirectory, PendingFolder, ReadyMarker));
    }

    /// <summary>Drops a staged restore that was not applied.</summary>
    public static void CancelPending(string dataDirectory) {
      DeleteFolder(Path.Combine(dataDirectory, PendingFolder));
    }

    /// <summary>
    /// Applies a staged restore, if there is one: moves each file it replaces
    /// (and that file's ".bak") into a new safety folder, then moves the
    /// restored files into place. Call before anything reads the data
    /// folder. Returns null when nothing was pending.
    /// </summary>
    public static DataRestoreResult? ApplyPending(string dataDirectory, DateTime now) {
      string pending = Path.Combine(dataDirectory, PendingFolder);
      if (!File.Exists(Path.Combine(pending, ReadyMarker))) {
        // A half-written folder from an interrupted Stage.
        if (Directory.Exists(pending))
          DeleteFolder(pending);
        return null;
      }
      List<string> names = new List<string>();
      foreach (string path in Directory.GetFiles(pending, "*", SearchOption.AllDirectories)) {
        string name = Path.GetRelativePath(pending, path).Replace(Path.DirectorySeparatorChar, '/');
        if (IsIncluded(name))
          names.Add(name);
      }
      string safety = Path.Combine(dataDirectory, SafetyRoot,
        "before-restore-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
      bool safetyUsed = false;
      int restored = 0;
      // A history in the backup comes with its own series list: the files
      // there now would be read against the wrong list, so all of them move
      // into the safety folder first.
      if (names.Exists(n => string.Equals(n, HistoryFolder + "/series.json", StringComparison.OrdinalIgnoreCase))) {
        string history = Path.Combine(dataDirectory, HistoryFolder);
        if (Directory.Exists(history))
          foreach (string existing in Directory.GetFiles(history)) {
            string kept = Path.Combine(safety, Path.GetRelativePath(dataDirectory, existing));
            DataPathGuard.Check(existing);
            DataPathGuard.Check(kept);
            Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
            File.Move(existing, kept, true);
            safetyUsed = true;
          }
      }
      foreach (string name in names) {
        string relative = name.Replace('/', Path.DirectorySeparatorChar);
        string source = Path.Combine(pending, relative);
        string target = Path.Combine(dataDirectory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        foreach (string existing in new[] { target, target + ".bak" }) {
          if (!File.Exists(existing))
            continue;
          string kept = Path.Combine(safety, Path.GetRelativePath(dataDirectory, existing));
          DataPathGuard.Check(existing);
          DataPathGuard.Check(kept);
          Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
          File.Move(existing, kept, true);
          safetyUsed = true;
        }
        DataPathGuard.Check(source);
        DataPathGuard.Check(target);
        File.Move(source, target, true);
        restored++;
      }
      DeleteFolder(pending);
      return new DataRestoreResult(restored, safetyUsed ? safety : null);
    }

    /// <summary>Drops the oldest history files when everything would not fit <see cref="MaxTotalSize"/>.</summary>
    private static List<string> FitHistory(string dataDirectory, List<string> names) {
      long Size(string name) {
        try {
          return new FileInfo(Path.Combine(dataDirectory, name.Replace('/', Path.DirectorySeparatorChar))).Length;
        } catch (IOException) {
          return 0;
        }
      }
      long total = 0;
      List<string> history = new List<string>();
      foreach (string name in names) {
        if (IsHistory(name))
          history.Add(name);
        else
          total += Size(name);
      }
      // The data files' names sort by date within a tier; the list goes first, then newest first.
      history.Sort((a, b) => {
        bool aCatalog = a.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        bool bCatalog = b.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        if (aCatalog || bCatalog)
          return aCatalog == bCatalog ? 0 : aCatalog ? -1 : 1;
        return string.CompareOrdinal(b.Substring(b.Length - 12), a.Substring(a.Length - 12));
      });
      HashSet<string> keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      long room = MaxTotalSize - 16L * 1024 * 1024 - total;
      foreach (string name in history) {
        long size = Size(name);
        if (size > room || size > MaxFileSize)
          continue;
        room -= size;
        keep.Add(name);
      }
      return names.FindAll(n => !IsHistory(n) || keep.Contains(n));
    }

    // ---- safety backups before an update ------------------------------------------

    /// <summary>Safety backups taken before an update, in Backups, named before-update-&lt;time&gt;.zip.</summary>
    public const string SafetyBackupPrefix = "before-update-";

    /// <summary>How many safety backups are kept; older ones are removed.</summary>
    public const int SafetyBackupsKept = 3;

    /// <summary>
    /// Backs up the data folder into Backupsefore-update-&lt;time&gt;.zip before
    /// an update installs, and keeps only the newest <see cref="SafetyBackupsKept"/>.
    /// Never throws: an update must not fail because of it. Returns the
    /// backup, or null when there was nothing to back up or it failed.
    /// </summary>
    public static string? CreateSafetyBackup(string dataDirectory, string appVersion, DateTimeOffset now) {
      try {
        if (CollectFiles(dataDirectory).Count == 0)
          return null;
        string folder = Path.Combine(dataDirectory, SafetyRoot);
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, SafetyBackupPrefix +
          now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".zip");
        Create(dataDirectory, path, appVersion, now);
        PruneSafetyBackups(folder, SafetyBackupsKept);
        ApplicationLog.Info("Backed up the settings and learned data before the update: " + path);
        return path;
      } catch (Exception ex) {
        ApplicationLog.Warning("The backup before the update could not be written: " + ex.Message);
        return null;
      }
    }

    /// <summary>The safety backups in <paramref name="backupsFolder"/>, newest first.</summary>
    public static List<string> SafetyBackups(string backupsFolder) {
      List<string> list = new List<string>();
      if (Directory.Exists(backupsFolder))
        foreach (string path in Directory.GetFiles(backupsFolder, SafetyBackupPrefix + "*.zip"))
          list.Add(path);
      // The time in the name sorts like the time itself.
      list.Sort((a, b) => string.CompareOrdinal(Path.GetFileName(b), Path.GetFileName(a)));
      return list;
    }

    private static void PruneSafetyBackups(string folder, int keep) {
      List<string> backups = SafetyBackups(folder);
      for (int i = keep; i < backups.Count; i++)
        TryDelete(backups[i]);
    }

    private static void DeleteFolder(string path) {
      try {
        if (Directory.Exists(path)) {
          DataPathGuard.Check(path);
          Directory.Delete(path, true);
        }
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
    }

    private static void TryDelete(string path) {
      try {
        DataPathGuard.Check(path);
        File.Delete(path);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
    }
  }
}
