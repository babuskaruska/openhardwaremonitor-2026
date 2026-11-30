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
  /// fingerprint of path and arguments, and an elevated application starts
  /// nothing else. Not elevated, there are no rights to hand over and
  /// nothing is asked.
  /// </summary>
  public static class AlertProgramApproval {

    private const string KeyPath = @"SOFTWARE\OHM Bench\ApprovedAlertPrograms";

    /// <summary>For tests: replaces the registry (fingerprint in, approved out) and the elevation check.</summary>
    internal static Func<string, bool>? LookupOverride { get; set; }
    internal static Func<string, bool>? StoreOverride { get; set; }
    internal static bool? ElevatedOverride { get; set; }

    /// <summary>SHA-256 of the command as it is started, in lower-case hex.</summary>
    public static string Fingerprint(string path, string? arguments) {
      string command = (path ?? "").Trim() + "\n" + (arguments ?? "").Trim();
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

    /// <summary>True when the command may be started: approved, or no approval is needed.</summary>
    public static bool MayRun(string path, string? arguments) {
      return !IsRequired || IsApproved(path, arguments);
    }

    public static bool IsApproved(string path, string? arguments) {
      string fingerprint = Fingerprint(path, arguments);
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

    /// <summary>
    /// Remembers a command the user confirmed. False when it could not be
    /// written (not an administrator, where no approval is needed anyway).
    /// </summary>
    public static bool Approve(string path, string? arguments) {
      string fingerprint = Fingerprint(path, arguments);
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
}
