/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>The logon task behind "Start with Windows" when OHM Bench runs as administrator.</summary>
  public interface IStartupTaskStore {
    /// <summary>The program the logon task starts, or null when there is no such task.</summary>
    string? ReadTaskPath();
    /// <summary>Creates or replaces the logon task so that it starts <paramref name="executablePath"/>.</summary>
    void Register(string executablePath);
    /// <summary>Removes the logon task, under its new and its old name; nothing happens when there is none.</summary>
    void Delete();
    /// <summary>
    /// True when the task <see cref="ReadTaskPath"/> found still has its name
    /// from 1.1.2 and earlier; <see cref="Register"/> gives it the new one.
    /// </summary>
    bool UnderOldName { get; }
  }

  /// <summary>
  /// "Start with Windows" for a copy that runs as administrator: a logon task
  /// with the highest run level starts OHM Bench without a UAC prompt.
  ///
  /// The task only ever starts the <see cref="ProtectedCopy"/> in Program
  /// Files, a folder only administrators can change. Up to 1.1.2 it started
  /// the copy that turned the option on, usually in Downloads or
  /// %LOCALAPPDATA%\Programs, where any program running as the user could
  /// replace the file and be started as administrator at the next sign-in.
  /// A task found pointing anywhere else is moved to the protected copy at
  /// once (<see cref="Load"/>); the copy itself is made or refreshed from
  /// this executable only when its bytes are listed in the release's signed
  /// SHA256SUMS.txt (<see cref="EnsureCopyAsync"/>). Until the copy exists the
  /// task simply finds nothing to start.
  /// </summary>
  public sealed class ElevatedStartup {

    private readonly IStartupTaskStore store;
    private readonly ProtectedCopy copy;
    private readonly string running;
    private readonly SemanticVersion? runningVersion;
    private readonly bool isTestCopy;
    private readonly Func<string, SemanticVersion?> readVersion;

    /// <param name="runningExecutable">The executable of this process.</param>
    /// <param name="runningVersion">Its full version (product version), to tell whether the
    /// protected copy is older. Not the file version: a release candidate and its release
    /// share 1.1.3.0, and the release must replace the candidate.</param>
    /// <param name="isTestCopy">A copy with its own data folder or a portable
    /// copy: it never changes the task by itself, only when the user turns
    /// the option on or off in it.</param>
    /// <param name="readVersion">Reads the version of the protected copy; tests pass their own.</param>
    public ElevatedStartup(IStartupTaskStore store, ProtectedCopy copy, string runningExecutable,
      SemanticVersion? runningVersion, bool isTestCopy, Func<string, SemanticVersion?>? readVersion = null) {
      this.store = store ?? throw new ArgumentNullException(nameof(store));
      this.copy = copy ?? throw new ArgumentNullException(nameof(copy));
      running = runningExecutable ?? throw new ArgumentNullException(nameof(runningExecutable));
      this.runningVersion = runningVersion;
      this.isTestCopy = isTestCopy;
      this.readVersion = readVersion ?? ReadFileVersion;
    }

    /// <summary>True when the logon task exists and starts the protected copy.</summary>
    public bool Enabled { get; private set; }

    /// <summary>The previous target when <see cref="Load"/> moved the task, else null.</summary>
    public string? Retargeted { get; private set; }

    /// <summary>
    /// Reads the task, and moves it to the protected copy when it starts
    /// anything else. Task Scheduler errors are passed on.
    /// </summary>
    public void Load() {
      Retargeted = null;
      string? path = store.ReadTaskPath();
      if (path == null) {
        Enabled = false;
        return;
      }
      if (PathsEqual(path, copy.ExecutablePath)) {
        Enabled = true;
        // The same task, registered again under the name it has from 1.1.3.
        if (store.UnderOldName && !isTestCopy)
          store.Register(copy.ExecutablePath);
        return;
      }
      if (isTestCopy) {
        Enabled = false;
        return;
      }
      // Never retarget to the running copy or any other writable one: that
      // was the hole. The user wanted it on, so it stays on.
      store.Register(copy.ExecutablePath);
      Enabled = true;
      Retargeted = path;
    }

    /// <summary>
    /// True when the task is on and the protected copy is missing or older
    /// than this executable, and this is not the protected copy itself.
    /// </summary>
    public bool NeedsCopy {
      get {
        if (!Enabled || PathsEqual(running, copy.ExecutablePath))
          return false;
        if (!copy.Exists)
          return true;
        if (runningVersion == null)
          return false;
        SemanticVersion? theirs = readVersion(copy.ExecutablePath);
        return theirs == null || theirs.CompareTo(runningVersion) < 0;
      }
    }

    /// <summary>
    /// Makes or refreshes the protected copy from this executable when
    /// <see cref="NeedsCopy"/>. Returns true when it was written. Throws
    /// <see cref="ProtectedCopyException"/> when it cannot be verified or
    /// written; the task then keeps pointing at the protected path.
    /// </summary>
    public async Task<bool> EnsureCopyAsync(CancellationToken cancellationToken) {
      if (!NeedsCopy)
        return false;
      await copy.InstallFromAsync(running, cancellationToken).ConfigureAwait(false);
      return true;
    }

    /// <summary>Turns the task on; call <see cref="EnsureCopyAsync"/> afterwards.</summary>
    public void Enable() {
      store.Register(copy.ExecutablePath);
      Enabled = true;
    }

    /// <summary>Removes the task, and the protected copy if this option made it.</summary>
    public void Disable() {
      store.Delete();
      Enabled = false;
      copy.Remove();
    }

    /// <summary>
    /// Setup's uninstaller starts the protected copy with this flag, elevated
    /// (packaging/installer/OHMBench.iss): it turns the option off without a
    /// window (<see cref="RemoveForUninstall"/>).
    /// </summary>
    public const string UninstallFlag = "--remove-start-with-windows";

    /// <summary>
    /// Removes the logon task, wherever it points, and the protected copy if
    /// this option made it. Task Scheduler errors are passed on.
    /// </summary>
    public static void RemoveForUninstall(IStartupTaskStore store, ProtectedCopy copy) {
      if (store == null)
        throw new ArgumentNullException(nameof(store));
      if (copy == null)
        throw new ArgumentNullException(nameof(copy));
      store.Delete();
      copy.Remove();
    }

    /// <summary>Paths compared the way Windows does, ignoring quotes around them.</summary>
    public static bool PathsEqual(string? a, string? b) {
      if (a == null || b == null)
        return false;
      return string.Equals(a.Trim().Trim('"'), b.Trim().Trim('"'),
        StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The copy's product version ("1.1.3-rc.1+abc"), or null when it cannot be read.</summary>
    private static SemanticVersion? ReadFileVersion(string path) {
      try {
        System.Diagnostics.FileVersionInfo info = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
        return SemanticVersion.TryParse(info.ProductVersion, out SemanticVersion? version) ? version : null;
      } catch (Exception) {
        return null;
      }
    }
  }
}
