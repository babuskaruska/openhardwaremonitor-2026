/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace OpenHardwareMonitor.Hardware.Alerts {

  /// <summary>
  /// Which programs an alert may start while the application runs as
  /// administrator.
  ///
  /// A rule's program is kept in the settings file, which any program of
  /// the user can write without administrator rights. Started from there
  /// by the elevated application, it would hand administrator rights to
  /// whatever was written into the file (or came with a restored backup).
  /// So the commands the user confirmed in the alert dialog are remembered
  /// where only an administrator can write (HKEY_LOCAL_MACHINE), as a
  /// fingerprint of path, arguments and the SHA-256 of the program file, and
  /// an elevated application starts nothing else. A program file that changed
  /// since (replaced by another program, or updated) is not started until it
  /// is confirmed again. Only a file named by its full path can be approved: a
  /// bare name is looked up in PATH, which can include folders of the user.
  /// <see cref="OpenForRun"/> keeps the file open against changes while it is
  /// started, so it cannot be swapped between the check and the start. Not
  /// elevated, there are no rights to hand over and nothing is asked.
  /// </summary>
  public static class AlertProgramApproval {

    private const string KeyPath = @"SOFTWARE\OHM Bench\ApprovedAlertPrograms";

    /// <summary>For tests: replaces the registry (fingerprint in, approved out) and the elevation check.</summary>
    internal static Func<string, bool>? LookupOverride { get; set; }
    internal static Func<string, bool>? StoreOverride { get; set; }
    internal static bool? ElevatedOverride { get; set; }

    /// <summary>
    /// SHA-256 of the command as it is started and of the program file's
    /// content (<paramref name="contentSha256"/>, hex), in lower-case hex.
    /// Approvals made before the content was included (up to 1.1.2) no longer
    /// match and are asked for again.
    /// </summary>
    public static string Fingerprint(string path, string? arguments, string contentSha256) {
      string command = "v2\n" + (path ?? "").Trim() + "\n" + (arguments ?? "").Trim() + "\n" +
        (contentSha256 ?? "").Trim().ToLowerInvariant();
      return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(command))).ToLowerInvariant();
    }

    /// <summary>Whether an approval is needed at all: only when running as administrator.</summary>
    public static bool IsRequired {
      get {
        if (ElevatedOverride.HasValue)
          return ElevatedOverride.Value;
        try {
          using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        } catch (Exception ex) when (ex is SecurityException || ex is UnauthorizedAccessException) {
          return false;
        }
      }
    }

    /// <summary>True when <paramref name="path"/> names an existing file by its full path.</summary>
    public static bool CanApprove(string path) {
      try {
        string trimmed = (path ?? "").Trim();
        return trimmed.Length > 0 && Path.IsPathFullyQualified(trimmed) && File.Exists(trimmed);
      } catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException) {
        return false;
      }
    }

    /// <summary>True when the command may be started now: approved and unchanged, or no approval is needed.</summary>
    public static bool MayRun(string path, string? arguments) {
      using (IDisposable? hold = OpenForRun(path, arguments))
        return hold != null;
    }

    /// <summary>
    /// When the command may be started, returns a handle to keep until it has
    /// started: as administrator the program file, open so nobody can change,
    /// rename or delete it meanwhile. Null when it may not be started.
    /// </summary>
    public static IDisposable? OpenForRun(string path, string? arguments) {
      if (!IsRequired)
        return NoHold.Instance;
      FileStream? file = OpenProgram(path);
      if (file == null)
        return null;
      bool approved;
      try {
        approved = Lookup(Fingerprint(path, arguments, HashOf(file)));
      } catch (IOException) {
        approved = false;
      }
      if (!approved) {
        file.Dispose();
        return null;
      }
      return file;
    }

    /// <summary>True when the command with the program file as it is now was approved.</summary>
    public static bool IsApproved(string path, string? arguments) {
      using (FileStream? file = OpenProgram(path)) {
        if (file == null)
          return false;
        try {
          return Lookup(Fingerprint(path, arguments, HashOf(file)));
        } catch (IOException) {
          return false;
        }
      }
    }

    /// <summary>
    /// Remembers a command the user confirmed, with the program file as it is
    /// now. False when it could not be written (not an administrator, where
    /// no approval is needed anyway) or the program is not a file named by its
    /// full path (<see cref="CanApprove"/>).
    /// </summary>
    public static bool Approve(string path, string? arguments) {
      using (FileStream? file = OpenProgram(path)) {
        if (file == null)
          return false;
        string fingerprint;
        try {
          fingerprint = Fingerprint(path, arguments, HashOf(file));
        } catch (IOException) {
          return false;
        }
        if (StoreOverride != null)
          return StoreOverride(fingerprint);
        try {
          using (RegistryKey key = Registry.LocalMachine.CreateSubKey(KeyPath, true)) {
            key.SetValue(fingerprint, 1, RegistryValueKind.DWord);
            return true;
          }
        } catch (Exception ex) when (ex is SecurityException || ex is UnauthorizedAccessException ||
          ex is IOException) {
          return false;
        }
      }
    }

    private static bool Lookup(string fingerprint) {
      if (LookupOverride != null)
        return LookupOverride(fingerprint);
      try {
        using (RegistryKey? key = Registry.LocalMachine.OpenSubKey(KeyPath, false))
          return key?.GetValue(fingerprint) != null;
      } catch (Exception ex) when (ex is SecurityException || ex is UnauthorizedAccessException ||
        ex is IOException) {
        return false;
      }
    }

    /// <summary>The program file, open for reading only and shared for reading only; null when it cannot be.</summary>
    private static FileStream? OpenProgram(string path) {
      if (!CanApprove(path))
        return null;
      try {
        return new FileStream(path.Trim(), FileMode.Open, FileAccess.Read, FileShare.Read);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return null;
      }
    }

    private static string HashOf(FileStream file) {
      file.Position = 0;
      string hash = Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
      file.Position = 0;
      return hash;
    }

    private sealed class NoHold : IDisposable {
      public static readonly NoHold Instance = new NoHold();
      public void Dispose() { }
    }
  }
}
