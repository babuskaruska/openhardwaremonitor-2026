/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Threading;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>
  /// How every settings and data file is written and moved aside, so that no
  /// update, crash or unlucky moment can lose what the application learned:
  ///
  ///  - A write goes to a temporary file first and then replaces the old
  ///    file, which is kept as ".bak". A crash mid-write leaves the old file.
  ///  - A file that could not be read when it was loaded (locked by a virus
  ///    scanner, no access) is never overwritten blindly: before the first
  ///    write a copy is set aside ("name.unread-&lt;time&gt;.json"). If even
  ///    that copy fails, the write is refused and the data stays in memory.
  ///  - A damaged file or one from a newer version is moved aside under a new
  ///    name, never deleted.
  /// </summary>
  public static class SafeFile {

    // Files whose last load failed with an I/O error, by full path.
    private static readonly ConcurrentDictionary<string, bool> unread =
      new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

    /// <summary>A UTC time for the names of files set aside, such as 20261129-153000.</summary>
    public static string Stamp(DateTime utc) {
      return utc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// "folder\name&lt;suffix&gt;.ext" for "folder\name.ext"; a ".bak" at the end
    /// is dropped first, so the backup of a file is named like the file.
    /// </summary>
    public static string AsideName(string path, string suffix) {
      string directory = Path.GetDirectoryName(path) ?? "";
      string name = Path.GetFileName(path);
      if (name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
        name = name.Substring(0, name.Length - 4);
      string extension = Path.GetExtension(name);
      return Path.Combine(directory, Path.GetFileNameWithoutExtension(name) + suffix + extension);
    }

    /// <summary>
    /// Moves <paramref name="path"/> aside under a free name built from
    /// <paramref name="suffix"/>. Returns the new file name, or null when it
    /// could not be moved (the file is then left where it is).
    /// </summary>
    public static string? MoveAside(string path, string suffix) {
      string target = FreeName(AsideName(path, suffix));
      try {
        DataPathGuard.Check(path);
        DataPathGuard.Check(target);
        File.Move(path, target, false);
        return Path.GetFileName(target);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return null;
      }
    }

    /// <summary>Copies <paramref name="path"/> aside; returns the new name, or null on failure.</summary>
    public static string? CopyAside(string path, string suffix) {
      string target = FreeName(AsideName(path, suffix));
      try {
        DataPathGuard.Check(target);
        File.Copy(path, target, false);
        return Path.GetFileName(target);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return null;
      }
    }

    // Never replace an earlier copy that was set aside: add -2, -3, ...
    private static string FreeName(string path) {
      if (!File.Exists(path))
        return path;
      string directory = Path.GetDirectoryName(path) ?? "";
      string stem = Path.GetFileNameWithoutExtension(path);
      string extension = Path.GetExtension(path);
      for (int i = 2; ; i++) {
        string candidate = Path.Combine(directory, stem + "-" + i.ToString(CultureInfo.InvariantCulture) + extension);
        if (!File.Exists(candidate))
          return candidate;
      }
    }

    /// <summary>
    /// Records that <paramref name="path"/> exists but could not be read, so
    /// the next <see cref="WriteAtomic"/> sets a copy aside before replacing it.
    /// </summary>
    public static void MarkUnread(string path) {
      unread[Path.GetFullPath(path)] = true;
    }

    /// <summary>True while a file marked by <see cref="MarkUnread"/> has not been set aside yet.</summary>
    public static bool IsMarkedUnread(string path) {
      return unread.ContainsKey(Path.GetFullPath(path));
    }

    /// <summary>For tests.</summary>
    internal static void ForgetUnread() {
      unread.Clear();
    }

    /// <summary>
    /// Reads a whole file, trying again briefly while another program (a
    /// virus scanner, a backup tool) has it open without sharing.
    /// </summary>
    public static byte[] ReadAllBytes(string path) {
      for (int attempt = 0; ; attempt++) {
        try {
          using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete)) {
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
        } catch (IOException ex) when (attempt < 3 && !(ex is FileNotFoundException) &&
          !(ex is DirectoryNotFoundException)) {
          Thread.Sleep(50 * (attempt + 1));
        }
      }
    }

    /// <summary>
    /// Writes atomically: a temporary file, flushed to disk, then a replace
    /// that keeps the previous file as ".bak". Throws IOException when the
    /// file was marked unread and no copy could be set aside.
    /// </summary>
    public static void WriteAtomic(string path, byte[] data) {
      string full = Path.GetFullPath(path);
      DataPathGuard.Check(full);
      string? directory = Path.GetDirectoryName(full);
      if (!string.IsNullOrEmpty(directory))
        Directory.CreateDirectory(directory);

      if (unread.ContainsKey(full) && File.Exists(full)) {
        if (CopyAside(full, ".unread-" + Stamp(DateTime.UtcNow)) == null)
          throw new IOException(Path.GetFileName(full) + " could not be read when it was loaded and " +
            "could not be copied aside, so it was not overwritten.");
      }
      unread.TryRemove(full, out _);

      string temporary = full + ".tmp";
      // Again after creating the folder, and for each name used below.
      DataPathGuard.Check(full);
      DataPathGuard.Check(temporary);
      DataPathGuard.Check(full + ".bak");
      using (FileStream stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None,
        4096, FileOptions.WriteThrough)) {
        stream.Write(data, 0, data.Length);
        stream.Flush(true);
      }
      if (File.Exists(full)) {
        try {
          File.Replace(temporary, full, full + ".bak", true);
          return;
        } catch (IOException) {
          // Some file systems cannot replace; fall back to a copy and a move.
        } catch (PlatformNotSupportedException) {
        } catch (UnauthorizedAccessException) {
        }
        try {
          File.Copy(full, full + ".bak", true);
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
          // The new file still goes in; only the previous copy is missing.
        }
      }
      File.Move(temporary, full, true);
    }
  }
}
