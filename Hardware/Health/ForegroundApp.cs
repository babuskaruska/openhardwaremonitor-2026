/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.IO;
using System.Runtime.InteropServices;

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>
  /// The file name of the program whose window is in the foreground, such as
  /// "game.exe". Asks Windows directly (no Process objects); the name of the
  /// last process is kept, so asking again for the same one allocates
  /// nothing. Needs no special rights: limited query access is granted for
  /// every process of the same user and most others.
  /// </summary>
  internal sealed class ForegroundApp {

    private const uint ProcessQueryLimitedInformation = 0x1000;

    private readonly char[] buffer = new char[1024];
    private uint lastProcess;
    private string? lastName;

    public string? Name() {
      try {
        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero)
          return null;
        GetWindowThreadProcessId(window, out uint process);
        if (process == 0)
          return null;
        if (process == lastProcess)
          return lastName;
        string? name = Query(process);
        lastProcess = process;
        lastName = name;
        return name;
      } catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) {
        return null;
      }
    }

    private string? Query(uint process) {
      IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, process);
      if (handle == IntPtr.Zero)
        return null;
      try {
        uint length = (uint)buffer.Length;
        if (!QueryFullProcessImageName(handle, 0, buffer, ref length) || length == 0)
          return null;
        string path = new string(buffer, 0, (int)length);
        string name = Path.GetFileName(path);
        return name.Length > 0 ? name : null;
      } finally {
        CloseHandle(handle);
      }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint process);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] name, ref uint size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
  }
}
