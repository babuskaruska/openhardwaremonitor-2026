/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>Why the protected copy could not be made.</summary>
  public enum ProtectedCopyProblem {
    /// <summary>The bytes are not listed in the release's signed SHA256SUMS.txt, or the list is not signed.</summary>
    NotVerified,
    /// <summary>GitHub could not be reached for the list; trying again later may work.</summary>
    Unreachable,
    /// <summary>The folder could be changed by users who are not administrators.</summary>
    UnsafeFolder,
    /// <summary>Writing the file failed.</summary>
    Failed
  }

  public sealed class ProtectedCopyException : Exception {
    public ProtectedCopyException(ProtectedCopyProblem problem, string message, Exception? inner = null)
      : base(message, inner) {
      Problem = problem;
    }

    public ProtectedCopyProblem Problem { get; }
  }

  /// <summary>
  /// The copy of OHM Bench that the elevated logon task starts
  /// (<see cref="ElevatedStartup"/>): Program Files\OHM Bench\OpenHardwareMonitor.exe.
  ///
  /// It is written only by the elevated application, only into a folder no
  /// one but administrators can change (<see cref="ProtectedLocation"/>), and
  /// only with bytes whose SHA-256 the release's signed SHA256SUMS.txt lists.
  /// The hash is taken of the very bytes written, while the source is open
  /// against writes, so a file swapped during the copy cannot slip through.
  ///
  /// Setup's "install for all users" uses the same folder. The copy is
  /// removed with the option only when <see cref="MarkerName"/> says this
  /// option made it; an installation by setup is kept (it is refreshed in
  /// place like an update when it is older).
  /// </summary>
  public sealed class ProtectedCopy {

    public const string FolderName = "OHM Bench";

    /// <summary>Next to a copy that "Start with Windows" made.</summary>
    public const string MarkerName = "start-with-windows.txt";

    /// <summary>The line of SHA256SUMS.txt for the ARM64 executable, which is only inside its zip.</summary>
    public const string Arm64ChecksumName = "OpenHardwareMonitor-arm64.exe";

    /// <summary>Inno Setup's uninstall log, next to an installation by setup (packaging/installer).</summary>
    private const string SetupUninstallLog = "unins000.dat";

    private const string NewSuffix = ".new";
    private const string RemovedSuffix = ".removed";

    private readonly Func<CancellationToken, Task<string>> signedChecksums;
    private readonly string checksumName;
    private readonly Func<string, bool> isProtectedLocation;

    /// <param name="directory">Where the copy lives.</param>
    /// <param name="signedChecksums">Returns the text of this version's
    /// SHA256SUMS.txt after checking its signature. Throws
    /// <see cref="UpdateSignatureException"/> when it is not signed, another
    /// <see cref="UpdateInstallException"/> when it cannot be fetched.</param>
    /// <param name="checksumName">The file name to look up in the list.</param>
    /// <param name="isProtectedLocation">Null uses <see cref="ProtectedLocation.IsProtected"/>; tests pass their own.</param>
    public ProtectedCopy(string directory, Func<CancellationToken, Task<string>> signedChecksums,
      string checksumName, Func<string, bool>? isProtectedLocation = null) {
      Directory = directory ?? throw new ArgumentNullException(nameof(directory));
      this.signedChecksums = signedChecksums ?? throw new ArgumentNullException(nameof(signedChecksums));
      this.checksumName = checksumName ?? throw new ArgumentNullException(nameof(checksumName));
      this.isProtectedLocation = isProtectedLocation ?? ProtectedLocation.IsProtected;
    }

    /// <summary>
    /// The copy for this installation, in Program Files, checked against the
    /// signed list of <paramref name="version"/> (null: a build without a
    /// release version, which cannot be verified).
    /// </summary>
    public static ProtectedCopy CreateDefault(SemanticVersion? version, string? runningVersionText) {
      return new ProtectedCopy(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), FolderName),
        token => version == null
          ? Task.FromException<string>(new UpdateSignatureException())
          : new UpdateInstaller(runningVersionText).GetVerifiedChecksumsAsync(version, token),
        ChecksumNameFor(RuntimeInformation.ProcessArchitecture));
    }

    /// <summary>The name SHA256SUMS.txt lists the executable of <paramref name="architecture"/> under.</summary>
    public static string ChecksumNameFor(Architecture architecture) {
      return architecture == Architecture.Arm64 ? Arm64ChecksumName : UpdateInstaller.ExecutableName;
    }

    public string Directory { get; }

    public string ExecutablePath {
      get { return Path.Combine(Directory, UpdateInstaller.ExecutableName); }
    }

    public string MarkerPath {
      get { return Path.Combine(Directory, MarkerName); }
    }

    public bool Exists {
      get { return File.Exists(ExecutablePath); }
    }

    /// <summary>True when "Start with Windows" made the copy (not setup).</summary>
    public bool IsOurs {
      get { return File.Exists(MarkerPath); }
    }

    /// <summary>
    /// Copies <paramref name="source"/> into place after checking it against
    /// the signed list. Throws <see cref="ProtectedCopyException"/>; nothing
    /// is left behind when it does. Nothing happens when the source is the
    /// copy itself.
    /// </summary>
    public async Task InstallFromAsync(string source, CancellationToken cancellationToken) {
      if (source == null)
        throw new ArgumentNullException(nameof(source));
      string from = Path.GetFullPath(source);
      if (ElevatedStartup.PathsEqual(from, ExecutablePath))
        return;

      string sums;
      try {
        sums = await signedChecksums(cancellationToken).ConfigureAwait(false);
      } catch (UpdateSignatureException ex) {
        throw new ProtectedCopyException(ProtectedCopyProblem.NotVerified,
          "The release's checksum list is not signed by OHM Bench.", ex);
      } catch (ReleaseNotFoundException ex) {
        throw new ProtectedCopyException(ProtectedCopyProblem.NotVerified,
          "GitHub has no release of this version: " + ex.Message, ex);
      } catch (UpdateInstallException ex) {
        throw new ProtectedCopyException(ProtectedCopyProblem.Unreachable, ex.Message, ex);
      }
      string expected = UpdateInstaller.FindChecksum(sums, checksumName) ??
        throw new ProtectedCopyException(ProtectedCopyProblem.NotVerified,
          "The release's checksum list has no line for " + checksumName + ".");

      try {
        System.IO.Directory.CreateDirectory(Directory);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        throw new ProtectedCopyException(ProtectedCopyProblem.Failed,
          "The folder " + Directory + " could not be created: " + ex.Message, ex);
      }
      RequireProtected(Directory);

      bool fresh = !File.Exists(ExecutablePath);
      string temporary = ExecutablePath + NewSuffix;
      string actual;
      try {
        actual = CopyAndHash(from, temporary, cancellationToken);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        TryDelete(temporary);
        throw new ProtectedCopyException(ProtectedCopyProblem.Failed,
          "The copy could not be written: " + ex.Message, ex);
      } catch (OperationCanceledException) {
        TryDelete(temporary);
        throw;
      }
      if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) {
        TryDelete(temporary);
        RemoveFolderIfEmpty();
        throw new ProtectedCopyException(ProtectedCopyProblem.NotVerified,
          "This executable is not the published release (a development build, or a changed file).");
      }

      try {
        if (fresh)
          File.WriteAllText(MarkerPath, "This copy of OHM Bench was made by Start with Windows, " +
            "which starts it as administrator when you sign in. Turning the option off removes it.\r\n");
        string old = ExecutablePath + ".old";
        TryDelete(old);
        if (File.Exists(ExecutablePath))
          UpdateInstaller.Move(ExecutablePath, old);
        try {
          UpdateInstaller.Move(temporary, ExecutablePath);
        } catch (Exception) {
          if (File.Exists(old) && !File.Exists(ExecutablePath))
            UpdateInstaller.Move(old, ExecutablePath);
          throw;
        }
        // Fails while the old copy is running; the next install or Remove tries again.
        TryDelete(old);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        TryDelete(temporary);
        throw new ProtectedCopyException(ProtectedCopyProblem.Failed,
          "The copy could not be put in place: " + ex.Message, ex);
      }
      RequireProtected(ExecutablePath);
    }

    /// <summary>
    /// Removes the copy, but only when "Start with Windows" made it. A running
    /// copy is moved aside and deleted at the next restart. Never throws.
    /// </summary>
    public void Remove() {
      if (!IsOurs)
        return;
      if (File.Exists(Path.Combine(Directory, SetupUninstallLog))) {
        // Setup installed for all users over the copy since: the program is
        // setup's now, and its uninstaller removes it.
        TryDelete(MarkerPath);
        return;
      }
      if (File.Exists(ExecutablePath) && !TryDelete(ExecutablePath)) {
        // Running: Windows lets a running executable be renamed, not deleted.
        string removed = ExecutablePath + RemovedSuffix;
        try {
          TryDelete(removed);
          File.Move(ExecutablePath, removed);
          DeleteAtRestart(removed);
        } catch (Exception) {
          // Keep the marker, so a later Remove tries again.
          return;
        }
      }
      foreach (string suffix in new[] { NewSuffix, ".old", ".pending", ".failed", ".download",
        ".staging", ".staged", ".staged.json" })
        TryDelete(ExecutablePath + suffix);
      TryDelete(MarkerPath);
      RemoveFolderIfEmpty();
    }

    private void RequireProtected(string path) {
      if (isProtectedLocation(path))
        return;
      // The default owner of new files can be the user instead of the
      // Administrators group (a local policy); the owner may change the
      // permissions, so give it to the Administrators group and look again.
      ProtectedLocation.TrySetAdministratorsAsOwner(path);
      if (isProtectedLocation(path))
        return;
      if (File.Exists(path) && ElevatedStartup.PathsEqual(path, ExecutablePath)) {
        TryDelete(path);
      } else {
        TryDelete(ExecutablePath + NewSuffix);
      }
      throw new ProtectedCopyException(ProtectedCopyProblem.UnsafeFolder,
        path + " can be changed by users who are not administrators.");
    }

    private static string CopyAndHash(string source, string target, CancellationToken token) {
      // FileShare.Read: nobody may write to the source while it is copied.
      using (FileStream input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
      using (FileStream output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
      using (IncrementalHash sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256)) {
        if (input.Length > UpdateInstaller.MaxExecutableBytes)
          throw new IOException("The executable is unexpectedly large.");
        // Below 85,000 bytes: not a large object.
        byte[] buffer = new byte[64 * 1024];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0) {
          token.ThrowIfCancellationRequested();
          sha.AppendData(buffer, 0, read);
          output.Write(buffer, 0, read);
        }
        output.Flush(true);
        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
      }
    }

    private void RemoveFolderIfEmpty() {
      try {
        if (System.IO.Directory.Exists(Directory) &&
          System.IO.Directory.GetFileSystemEntries(Directory).Length == 0)
          System.IO.Directory.Delete(Directory, false);
      } catch (Exception) {
        // In use, or not empty after all.
      }
    }

    private static bool TryDelete(string path) {
      try {
        if (File.Exists(path))
          File.Delete(path);
        return true;
      } catch (Exception) {
        return false;
      }
    }

    private const int MoveFileDelayUntilReboot = 4;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool MoveFileEx(string existingFileName, string? newFileName, int flags);

    private static void DeleteAtRestart(string path) {
      try {
        MoveFileEx(path, null, MoveFileDelayUntilReboot);
      } catch (Exception) {
        // Then the file stays; the next Remove deletes it.
      }
    }
  }

  /// <summary>
  /// Whether a file or folder can be changed only by administrators, SYSTEM
  /// and TrustedInstaller: the condition for anything the elevated logon task
  /// starts. Program Files and C:\Windows qualify; a folder of the user does
  /// not, because every program the user runs carries the user's identity.
  /// </summary>
  public static class ProtectedLocation {

    private static readonly SecurityIdentifier LocalSystem =
      new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Administrators =
      new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier TrustedInstaller =
      new SecurityIdentifier("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");

    private const int GenericAll = 0x10000000;
    private const int GenericWrite = 0x40000000;

    // Changing the object itself: its content, adding files next to it (a
    // planted DLL), deleting or renaming it, or its permissions and owner.
    private const int ObjectRights = (int)(FileSystemRights.WriteData | FileSystemRights.AppendData |
      FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.Delete |
      FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership) | GenericAll | GenericWrite;

    // An enclosing folder: renaming or deleting what is inside it, or its
    // permissions and owner. Creating new entries in it is harmless (C:\
    // allows that to every user).
    private const int AncestorRights = (int)(FileSystemRights.DeleteSubdirectoriesAndFiles |
      FileSystemRights.Delete | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership) |
      GenericAll;

    /// <summary>False for anything missing, unreadable or changeable by others. Never throws.</summary>
    public static bool IsProtected(string path) {
      try {
        if (string.IsNullOrWhiteSpace(path))
          return false;
        string full = Path.GetFullPath(path);
        FileSystemSecurity security;
        if (File.Exists(full))
          security = new FileInfo(full).GetAccessControl();
        else if (Directory.Exists(full))
          security = new DirectoryInfo(full).GetAccessControl();
        else
          return false;
        if (!IsSafe(security, ObjectRights))
          return false;
        for (DirectoryInfo? folder = new DirectoryInfo(full).Parent; folder != null; folder = folder.Parent) {
          if (!IsSafe(folder.GetAccessControl(), AncestorRights))
            return false;
        }
        return true;
      } catch (Exception) {
        return false;
      }
    }

    private static bool IsSafe(FileSystemSecurity security, int dangerous) {
      if (!(security.GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner) || !IsTrusted(owner))
        return false;
      foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier))) {
        if (rule.AccessControlType != AccessControlType.Allow)
          continue;
        // Applies only to what is created inside later, not to this object.
        if ((rule.PropagationFlags & PropagationFlags.InheritOnly) != 0)
          continue;
        if (((int)rule.FileSystemRights & dangerous) == 0)
          continue;
        if (!(rule.IdentityReference is SecurityIdentifier sid) || !IsTrusted(sid))
          return false;
      }
      return true;
    }

    private static bool IsTrusted(SecurityIdentifier sid) {
      return sid.Equals(LocalSystem) || sid.Equals(Administrators) || sid.Equals(TrustedInstaller);
    }

    /// <summary>Makes the Administrators group the owner, if allowed. Never throws.</summary>
    public static void TrySetAdministratorsAsOwner(string path) {
      try {
        if (File.Exists(path)) {
          FileInfo file = new FileInfo(path);
          FileSecurity security = file.GetAccessControl();
          security.SetOwner(Administrators);
          file.SetAccessControl(security);
        } else if (Directory.Exists(path)) {
          DirectoryInfo folder = new DirectoryInfo(path);
          DirectorySecurity security = folder.GetAccessControl();
          security.SetOwner(Administrators);
          folder.SetAccessControl(security);
        }
      } catch (Exception) {
        // Not elevated, or not allowed: the check that follows decides.
      }
    }
  }
}
