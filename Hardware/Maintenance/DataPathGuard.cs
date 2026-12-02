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
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>A write, move or delete in the data folder was refused because the path leads somewhere else.</summary>
  public sealed class RedirectedPathException : IOException {
    public RedirectedPathException(string message) : base(message) {
    }
  }

  /// <summary>
  /// Keeps the application, while it runs as administrator, from being steered
  /// into changing files outside its data folder.
  ///
  /// The data folder belongs to the user, so anything running with the user's
  /// rights can replace a folder in it with a junction or a link, or put a
  /// hard link to another file in it. An administrator process that then
  /// writes, replaces or deletes "its" file would change that other file
  /// instead: the known way from a user account to any file on the system.
  /// Before each such change this refuses paths inside the data folder that
  /// pass through a junction or link, or that name a link or a file with
  /// more than one hard link.
  ///
  /// This narrows the hole but cannot close it: a link made between the check
  /// and the write still works. The real fix is a small administrator part
  /// that does not touch the user's files at all (roadmap 1.3).
  /// </summary>
  public static class DataPathGuard {

    /// <summary>
    /// Throws <see cref="RedirectedPathException"/> when this process runs as
    /// administrator and <paramref name="path"/> is inside the data folder
    /// but leads elsewhere. Does nothing for paths outside the data folder
    /// and for a process with the user's normal rights, which cannot reach
    /// more through a link than it can directly.
    /// </summary>
    public static void Check(string path) {
      string[]? roots = testRoots.Value;
      if (roots != null) {
        Check(path, roots, Inspect);
        return;
      }
      if (!Environment.IsPrivilegedProcess)
        return;
      Check(path, Roots(), Inspect);
    }

    // Tests act as an administrator process whose data folder is one of these.
    private static readonly System.Threading.AsyncLocal<string[]?> testRoots =
      new System.Threading.AsyncLocal<string[]?>();

    /// <summary>
    /// For tests: until disposed, <see cref="Check"/> on this thread (and
    /// the work it awaits) behaves as in an administrator process whose data
    /// folders are <paramref name="roots"/>.
    /// </summary>
    internal static IDisposable ActAsAdministrator(params string[] roots) {
      string[]? previous = testRoots.Value;
      testRoots.Value = roots;
      return new Restore(previous);
    }

    private sealed class Restore : IDisposable {
      private readonly string[]? previous;

      public Restore(string[]? previous) {
        this.previous = previous;
      }

      public void Dispose() {
        testRoots.Value = previous;
      }
    }

    /// <summary>The folders whose contents the user controls.</summary>
    private static IEnumerable<string> Roots() {
      yield return AppDataPaths.Root;
      string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
      if (!string.IsNullOrEmpty(localAppData)) {
        yield return Path.Combine(localAppData, AppDataPaths.FolderName);
        yield return Path.Combine(localAppData, AppDataPaths.LegacyFolderName);
      }
    }

    /// <summary>What is on disk at one path, without following a link there.</summary>
    internal readonly struct Entry {
      public Entry(bool exists, bool isLink, int hardLinks) {
        Exists = exists;
        IsLink = isLink;
        HardLinks = hardLinks;
      }

      public bool Exists { get; }

      /// <summary>A junction, symbolic link or other reparse point.</summary>
      public bool IsLink { get; }

      /// <summary>The number of names of a file; 1 for folders.</summary>
      public int HardLinks { get; }
    }

    /// <summary>For tests: the roots and the file system are given.</summary>
    internal static void Check(string path, IEnumerable<string> roots, Func<string, Entry> inspect) {
      string full = Path.GetFullPath(path);
      foreach (string root in roots) {
        string? reason = Reason(full, root, inspect);
        if (reason != null)
          throw new RedirectedPathException(reason);
      }
    }

    private static string? Reason(string full, string root, Func<string, Entry> inspect) {
      string top;
      try {
        top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
      } catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException ||
        ex is PathTooLongException) {
        return null;
      }
      if (top.Length == 0 || Path.GetPathRoot(top) == top)
        return null;
      bool same = string.Equals(full, top, StringComparison.OrdinalIgnoreCase);
      if (!same && !full.StartsWith(top + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        return null;

      // The data folder itself, then each folder below it, then the target.
      string current = top;
      string[] parts = same ? Array.Empty<string>()
        : full.Substring(top.Length + 1).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
      for (int i = 0; ; i++) {
        Entry entry = inspect(current);
        if (!entry.Exists)
          return null;  // Nothing below a missing folder exists either.
        bool target = i == parts.Length;
        if (entry.IsLink)
          return target
            ? "OHM Bench did not change " + full + ": it is a link to another place."
            : "OHM Bench did not change " + full + ": the folder " + current + " is a link to another place. " +
              "Delete the link and start OHM Bench again.";
        if (target)
          return entry.HardLinks > 1
            ? "OHM Bench did not change " + full + ": the file has other names (hard links) elsewhere."
            : null;
        current = Path.Combine(current, parts[i]);
      }
    }

    /// <summary>What is on disk at <paramref name="path"/>; internal for tests.</summary>
    internal static Entry Inspect(string path) {
      using (SafeFileHandle handle = CreateFile(path, FileReadAttributes,
        FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open,
        FileFlagBackupSemantics | FileFlagOpenReparsePoint, IntPtr.Zero)) {
        if (handle.IsInvalid) {
          int error = Marshal.GetLastWin32Error();
          if (error == ErrorFileNotFound || error == ErrorPathNotFound)
            return new Entry(false, false, 0);
          // Unreadable: treated as suspicious rather than as safe.
          return new Entry(true, true, 0);
        }
        if (!GetFileInformationByHandle(handle, out FileInformation information))
          return new Entry(true, true, 0);
        bool link = (information.FileAttributes & (uint)FileAttributes.ReparsePoint) != 0;
        bool folder = (information.FileAttributes & (uint)FileAttributes.Directory) != 0;
        return new Entry(true, link, folder ? 1 : (int)information.NumberOfLinks);
      }
    }

    private const uint FileReadAttributes = 0x80;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation {
      public uint FileAttributes;
      public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
      public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
      public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
      public uint VolumeSerialNumber;
      public uint FileSizeHigh;
      public uint FileSizeLow;
      public uint NumberOfLinks;
      public uint FileIndexHigh;
      public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, FileShare shareMode,
      IntPtr securityAttributes, FileMode creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);
  }
}
