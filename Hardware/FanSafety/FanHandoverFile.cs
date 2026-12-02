/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.Hardware.FanSafety {

  /// <summary>What <see cref="FanHandoverFile"/> holds.</summary>
  public sealed class FanHandoverState {
    public FanHandoverState(string token, int processId, string boot, bool restored,
      IReadOnlyList<FanRestoreRecord> records) {
      Token = token;
      ProcessId = processId;
      Boot = boot;
      Restored = restored;
      Records = records;
    }

    /// <summary>The session token of the application that wrote it.</summary>
    public string Token { get; }

    public int ProcessId { get; }

    /// <summary>Which Windows start it was written in (<see cref="BootIdentity"/>).</summary>
    public string Boot { get; }

    /// <summary>True once the watchdog has handed these fans back.</summary>
    public bool Restored { get; }

    public IReadOnlyList<FanRestoreRecord> Records { get; }
  }

  /// <summary>
  /// fans-under-control.txt in the data folder: the fans under software
  /// control, written when that list changes and deleted when it becomes
  /// empty or the application closes properly. Still there at the next start
  /// means fans were under control when the session ended badly, so they are
  /// handed back first (see <see cref="FanSafetyStartup"/>). It is also how
  /// the watchdog finds the list when the shared memory is already gone.
  /// </summary>
  public static class FanHandoverFile {

    public const string FileName = "fans-under-control.txt";

    public static string PathIn(string directory) {
      return Path.Combine(directory, FileName);
    }

    public static string Serialize(FanHandoverState state) {
      StringBuilder text = new StringBuilder();
      text.Append("version=1\n");
      text.Append("token=").Append(state.Token).Append('\n');
      text.Append("pid=").Append(state.ProcessId.ToString(CultureInfo.InvariantCulture)).Append('\n');
      text.Append("boot=").Append(state.Boot).Append('\n');
      text.Append("restored=").Append(state.Restored ? '1' : '0').Append('\n');
      foreach (FanRestoreRecord record in state.Records)
        text.Append("fan=").Append(record.Serialize()).Append('\n');
      return text.ToString();
    }

    /// <summary>Reads what <see cref="Serialize"/> wrote, or null when it is not such a file.</summary>
    public static FanHandoverState? Parse(string? text) {
      if (string.IsNullOrEmpty(text) || text.Length > 64 * 1024)
        return null;
      string token = "", boot = "";
      int pid = 0;
      bool restored = false, versionSeen = false;
      List<FanRestoreRecord> records = new List<FanRestoreRecord>();
      foreach (string raw in text.Split('\n')) {
        string line = raw.TrimEnd('\r');
        int equals = line.IndexOf('=');
        if (equals <= 0)
          continue;
        string key = line.Substring(0, equals);
        string value = line.Substring(equals + 1);
        switch (key) {
          case "version":
            if (value != "1")
              return null;
            versionSeen = true;
            break;
          case "token":
            token = FanHandoverChannel.IsValidToken(value) ? value : "";
            break;
          case "pid":
            int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out pid);
            break;
          case "boot":
            boot = value.Length <= 64 ? value : "";
            break;
          case "restored":
            restored = value == "1";
            break;
          case "fan":
            if (records.Count < FanRestoreList.MaxRecords &&
              FanRestoreRecord.TryParse(value, out FanRestoreRecord? record) && record != null &&
              !records.Exists(r => r.SensorIdentifier == record.SensorIdentifier))
              records.Add(record);
            break;
        }
      }
      if (!versionSeen)
        return null;
      return new FanHandoverState(token, pid, boot, restored, records);
    }

    /// <summary>Writes the file. Never throws.</summary>
    public static bool Write(string directory, FanHandoverState state) {
      try {
        Directory.CreateDirectory(directory);
        SafeFile.WriteAtomic(PathIn(directory), Encoding.UTF8.GetBytes(Serialize(state)));
        return true;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return false;
      }
    }

    /// <summary>The file, or null when there is none or it cannot be read. Never throws.</summary>
    public static FanHandoverState? TryRead(string directory) {
      try {
        string path = PathIn(directory);
        if (!File.Exists(path))
          return null;
        return Parse(File.ReadAllText(path));
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return null;
      }
    }

    /// <summary>Notes that the watchdog handed the fans of session <paramref name="token"/> back.</summary>
    public static void MarkRestored(string directory, string token) {
      FanHandoverState? state = TryRead(directory);
      if (state == null || state.Token != token || state.Restored)
        return;
      Write(directory, new FanHandoverState(state.Token, state.ProcessId, state.Boot, true, state.Records));
    }

    public static void Delete(string directory) {
      try {
        string path = PathIn(directory);
        if (File.Exists(path)) {
          Maintenance.DataPathGuard.Check(path);
          File.Delete(path);
        }
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
    }
  }

  /// <summary>
  /// Which Windows start this is: Windows' boot counter (BootId, which also
  /// counts starts after a fast-startup shutdown), else the boot time to the
  /// minute. The firmware resets the fan chips at every start, so fans
  /// recorded in an earlier start need not be handed back.
  /// </summary>
  public static class BootIdentity {

    public static string Current() {
      try {
        using (Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
          @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters")) {
          object? value = key?.GetValue("BootId");
          if (value is int id)
            return "id:" + id.ToString(CultureInfo.InvariantCulture);
        }
      } catch (Exception) {
        // Fall back to the boot time.
      }
      DateTime boot = DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
      return "time:" + boot.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>Whether two identities are the same start (boot times may differ by a few minutes after clock changes).</summary>
    public static bool Same(string? a, string? b) {
      if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
        return false;
      if (a == b)
        return true;
      if (a.StartsWith("time:", StringComparison.Ordinal) && b.StartsWith("time:", StringComparison.Ordinal) &&
        DateTime.TryParse(a.Substring(5), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTime ta) &&
        DateTime.TryParse(b.Substring(5), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTime tb))
        return Math.Abs((ta - tb).TotalMinutes) <= 3;
      return false;
    }
  }
}
