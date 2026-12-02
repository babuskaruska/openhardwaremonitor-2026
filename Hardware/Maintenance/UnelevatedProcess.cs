/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>
  /// Starts a program from the administrator process with the user's normal
  /// rights, and waits for it.
  ///
  /// A program found in a folder the user can write to (winget's alias in
  /// WindowsApps, a folder on PATH) must not be started as administrator:
  /// anything running as the user could have put a file of its own there.
  /// The program gets the rights of the desktop (Explorer) instead, and it can
  /// still ask Windows for more on its own, which shows the usual prompt.
  /// </summary>
  public static class UnelevatedProcess {

    /// <summary>
    /// Starts <paramref name="info"/>'s FileName with its ArgumentList and
    /// returns the exit code. Cancelling stops the wait, not the program.
    /// </summary>
    /// <exception cref="Win32Exception">The program could not be started with
    /// normal rights, for example because the desktop is not running or the
    /// Secondary Logon service is turned off. It was not started at all.</exception>
    public static async Task<int> RunAsync(ProcessStartInfo info, CancellationToken cancellationToken) {
      if (info == null)
        throw new ArgumentNullException(nameof(info));
      string commandLine = CommandLine(info.FileName, info.ArgumentList);
      SafeProcessHandle process = Start(commandLine, info.CreateNoWindow);
      using (process)
      using (ProcessWaitHandle wait = new ProcessWaitHandle(process)) {
        TaskCompletionSource<bool> exited = new TaskCompletionSource<bool>(
          TaskCreationOptions.RunContinuationsAsynchronously);
        RegisteredWaitHandle registration = ThreadPool.RegisterWaitForSingleObject(wait,
          (state, timedOut) => exited.TrySetResult(true), null, Timeout.Infinite, true);
        try {
          using (cancellationToken.Register(() => exited.TrySetCanceled(cancellationToken)))
            await exited.Task.ConfigureAwait(false);
        } finally {
          registration.Unregister(null);
        }
        if (!GetExitCodeProcess(process, out uint code))
          throw new Win32Exception(Marshal.GetLastWin32Error());
        return unchecked((int)code);
      }
    }

    /// <summary>A command line that Windows' standard rules split back into the same arguments.</summary>
    internal static string CommandLine(string fileName, System.Collections.Generic.IEnumerable<string> arguments) {
      StringBuilder line = new StringBuilder();
      line.Append('"').Append(fileName).Append('"');
      foreach (string argument in arguments) {
        line.Append(' ');
        if (argument.Length > 0 && argument.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) {
          line.Append(argument);
          continue;
        }
        line.Append('"');
        int backslashes = 0;
        foreach (char c in argument) {
          if (c == '\\') {
            backslashes++;
            continue;
          }
          if (c == '"')
            line.Append('\\', backslashes * 2 + 1);
          else
            line.Append('\\', backslashes);
          backslashes = 0;
          line.Append(c);
        }
        line.Append('\\', backslashes * 2).Append('"');
      }
      return line.ToString();
    }

    private static SafeProcessHandle Start(string commandLine, bool noWindow) {
      IntPtr shell = GetShellWindow();
      if (shell == IntPtr.Zero)
        throw new Win32Exception(ErrorNotFound, "The Windows desktop is not running.");
      if (GetWindowThreadProcessId(shell, out uint shellProcessId) == 0 || shellProcessId == 0)
        throw new Win32Exception(Marshal.GetLastWin32Error());

      using (SafeProcessHandle shellProcess = OpenProcess(ProcessQueryLimitedInformation, false, shellProcessId)) {
        if (shellProcess.IsInvalid)
          throw new Win32Exception(Marshal.GetLastWin32Error());
        if (!OpenProcessToken(shellProcess, TokenDuplicate, out SafeAccessTokenHandle shellToken))
          throw new Win32Exception(Marshal.GetLastWin32Error());
        using (shellToken) {
          if (!DuplicateTokenEx(shellToken, PrimaryTokenAccess, IntPtr.Zero, SecurityImpersonation,
            TokenPrimary, out SafeAccessTokenHandle token))
            throw new Win32Exception(Marshal.GetLastWin32Error());
          using (token) {
            if (!CreateEnvironmentBlock(out IntPtr environment, token, false))
              throw new Win32Exception(Marshal.GetLastWin32Error());
            try {
              StartupInfo startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
              uint flags = CreateUnicodeEnvironment | (noWindow ? CreateNoWindow : 0);
              if (!CreateProcessWithTokenW(token, 0, null, new StringBuilder(commandLine), flags, environment,
                Environment.SystemDirectory, ref startup, out ProcessInformation started))
                throw new Win32Exception(Marshal.GetLastWin32Error());
              CloseHandle(started.Thread);
              return new SafeProcessHandle(started.Process, true);
            } finally {
              DestroyEnvironmentBlock(environment);
            }
          }
        }
      }
    }

    private sealed class ProcessWaitHandle : WaitHandle {
      public ProcessWaitHandle(SafeProcessHandle process) {
        SafeWaitHandle = new SafeWaitHandle(process.DangerousGetHandle(), false);
      }
    }

    private const int ErrorNotFound = 1168;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenDuplicate = 0x0002;
    // TOKEN_QUERY | TOKEN_DUPLICATE | TOKEN_ASSIGN_PRIMARY | TOKEN_ADJUST_DEFAULT | TOKEN_ADJUST_SESSIONID
    private const uint PrimaryTokenAccess = 0x0008 | 0x0002 | 0x0001 | 0x0080 | 0x0100;
    private const int SecurityImpersonation = 2;
    private const int TokenPrimary = 1;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint CreateNoWindow = 0x08000000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo {
      public int Size;
      public string? Reserved;
      public string? Desktop;
      public string? Title;
      public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
      public short ShowWindow, Reserved2;
      public IntPtr Reserved3, StdInput, StdOutput, StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation {
      public IntPtr Process, Thread;
      public uint ProcessId, ThreadId;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access,
      out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateTokenEx(SafeAccessTokenHandle token, uint access, IntPtr attributes,
      int impersonationLevel, int tokenType, out SafeAccessTokenHandle newToken);

    [DllImport("userenv.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateEnvironmentBlock(out IntPtr environment, SafeAccessTokenHandle token,
      bool inherit);

    [DllImport("userenv.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyEnvironmentBlock(IntPtr environment);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessWithTokenW(SafeAccessTokenHandle token, uint logonFlags,
      string? applicationName, StringBuilder commandLine, uint creationFlags, IntPtr environment,
      string? currentDirectory, ref StartupInfo startupInfo, out ProcessInformation processInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
  }
}
