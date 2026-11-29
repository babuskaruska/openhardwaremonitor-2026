/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace OpenHardwareMonitor.Hardware {

  /// <summary>
  /// Loads the Windows DLLs the application calls (wevtapi, d3dcompiler_47,
  /// d3d11, dwmapi, the GPU driver libraries...) from System32 by full path.
  ///
  /// [DefaultDllImportSearchPaths(System32)] alone is not enough: .NET first
  /// probes its own native search directories, which for a self-contained
  /// build is the application folder. Run from Downloads, a DLL of the same
  /// name saved there (a drive-by download) would be loaded into a process
  /// that usually runs as administrator. A resolver runs before that probe.
  /// Names that are not in System32 keep the normal lookup.
  /// </summary>
  public static class SystemLibraries {

#pragma warning disable CA2255 // A library module initializer, on purpose: before any P/Invoke runs.
    [ModuleInitializer]
    internal static void RegisterThisLibrary() {
      UseSystem32For(typeof(SystemLibraries).Assembly);
    }
#pragma warning restore CA2255

    /// <summary>
    /// Resolves the P/Invokes of <paramref name="assembly"/> through
    /// <see cref="Resolve"/>. Call once per assembly, before its first P/Invoke.
    /// </summary>
    public static void UseSystem32For(Assembly assembly) {
      try {
        NativeLibrary.SetDllImportResolver(assembly, Resolve);
      } catch (InvalidOperationException) {
        // A resolver is already set for this assembly.
      } catch (ArgumentException) {
        // Not a runtime assembly.
      }
    }

    /// <summary>Loads <paramref name="name"/> from System32 when it is there; otherwise IntPtr.Zero (normal lookup).</summary>
    internal static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath) {
      string? path = SystemPath(name);
      if (path == null)
        return IntPtr.Zero;
      return NativeLibrary.TryLoad(path, out IntPtr handle) ? handle : IntPtr.Zero;
    }

    /// <summary>The full System32 path of a bare DLL name, or null when it is not a bare name or not there.</summary>
    public static string? SystemPath(string? name) {
      if (string.IsNullOrWhiteSpace(name) || OperatingSystem.IsUnix ||
        name.IndexOfAny(new[] { '\\', '/', ':' }) >= 0)
        return null;
      try {
        string file = Path.HasExtension(name) ? name : name + ".dll";
        string system = Environment.SystemDirectory;
        if (string.IsNullOrEmpty(system))
          return null;
        string full = Path.Combine(system, file);
        return File.Exists(full) ? full : null;
      } catch (Exception ex) when (ex is ArgumentException || ex is IOException ||
        ex is UnauthorizedAccessException || ex is NotSupportedException) {
        return null;
      }
    }
  }
}
