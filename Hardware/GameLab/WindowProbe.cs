/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace OpenHardwareMonitor.Hardware.GameLab {

  /// <summary>What the game detection asks Windows: the real one, or a fake in tests.</summary>
  internal interface IForegroundProbe {
    ForegroundWindow? Read();
    bool IsRunning(int processId);
    /// <summary>The game's name from its file version information (read locally), else the file name.</summary>
    string DisplayName(int processId, string exe, string? path);
  }

  /// <summary>
  /// The foreground window, whether it covers its monitor, and whether a
  /// process still runs, straight from user32 and kernel32: microseconds,
  /// no Process objects, no special rights. The name of the last process is
  /// cached, so asking again for the same window allocates nothing.
  /// </summary>
  internal sealed class WindowProbe : IForegroundProbe {

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint StillActive = 259;
    private const uint MonitorDefaultToNearest = 2;

    private readonly char[] buffer = new char[1024];
    private readonly char[] className = new char[64];
    private readonly ForegroundWindow window = new ForegroundWindow();
    private uint lastProcess;
    private string? lastPath;

    public ForegroundWindow? Read() {
      try {
        IntPtr handle = GetForegroundWindow();
        if (handle == IntPtr.Zero)
          return null;
        GetWindowThreadProcessId(handle, out uint process);
        if (process == 0)
          return null;
        if (process != lastProcess) {
          lastPath = QueryPath(process);
          lastProcess = process;
        }
        window.ProcessId = (int)process;
        window.Path = lastPath;
        window.ExeName = lastPath != null ? System.IO.Path.GetFileName(lastPath) : null;
        window.CoversMonitor = CoversMonitor(handle);
        return window;
      } catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) {
        return null;
      }
    }

    private bool CoversMonitor(IntPtr handle) {
      if (IsIconic(handle) || !IsWindowVisible(handle))
        return false;
      // The desktop itself is a window that covers the monitor.
      int length = GetClassName(handle, className, className.Length);
      if (length > 0) {
        ReadOnlySpan<char> name = className.AsSpan(0, length);
        if (name.SequenceEqual("Progman") || name.SequenceEqual("WorkerW") || name.SequenceEqual("Shell_TrayWnd"))
          return false;
      }
      if (!GetWindowRect(handle, out Rect rect))
        return false;
      IntPtr monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
      MonitorInfo info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
      if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        return false;
      Rect m = info.Monitor;
      return rect.Left <= m.Left + 1 && rect.Top <= m.Top + 1 && rect.Right >= m.Right - 1 && rect.Bottom >= m.Bottom - 1;
    }

    private string? QueryPath(uint process) {
      IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, process);
      if (handle == IntPtr.Zero)
        return null;
      try {
        uint length = (uint)buffer.Length;
        if (!QueryFullProcessImageName(handle, 0, buffer, ref length) || length == 0)
          return null;
        return new string(buffer, 0, (int)length);
      } finally {
        CloseHandle(handle);
      }
    }

    public bool IsRunning(int processId) {
      try {
        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == IntPtr.Zero)
          return false;
        try {
          return GetExitCodeProcess(handle, out uint code) && code == StillActive;
        } finally {
          CloseHandle(handle);
        }
      } catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) {
        return false;
      }
    }

    private static readonly HashSet<string> GenericNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
      "BootstrapPackagedGame", "Unreal Engine", "UnrealEngine", "Unity", "Unity Player", "UnityPlayer", "Launcher",
      "Game", "Client", "Microsoft® Windows® Operating System", "Win64 Shipping"
    };

    public string DisplayName(int processId, string exe, string? path) {
      string fallback = Path.GetFileNameWithoutExtension(exe);
      if (path == null)
        return fallback;
      try {
        FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
        foreach (string? candidate in new[] { info.ProductName, info.FileDescription }) {
          string? name = candidate?.Trim();
          if (!string.IsNullOrEmpty(name) && name!.Length <= 80 && !GenericNames.Contains(name))
            return name;
        }
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) {
      }
      return fallback;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect {
      public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo {
      public int Size;
      public Rect Monitor;
      public Rect Work;
      public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
    private static extern int GetClassName(IntPtr window, [Out] char[] name, int max);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint process);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] name, ref uint size);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint code);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
  }
}
