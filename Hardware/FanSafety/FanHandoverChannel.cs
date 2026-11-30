/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace OpenHardwareMonitor.Hardware.FanSafety {

  /// <summary>Flags the application writes into the handover (only it writes them).</summary>
  [Flags]
  public enum FanHandoverMainFlags {
    None = 0,
    /// <summary>The application closed properly and handed its fans back itself.</summary>
    CleanExit = 1,
    /// <summary>No fan is under software control any more.</summary>
    NothingControlled = 2
  }

  /// <summary>The application's side of the handover (a fake in tests).</summary>
  public interface IFanHandoverSink : IDisposable {
    void WriteHeartbeat(long heartbeat, long milliseconds, int intervalMilliseconds);
    bool WriteList(string text);
    void SetMainFlags(FanHandoverMainFlags flags);
    /// <summary>See <see cref="FanHandoverSnapshot.HangRestores"/>.</summary>
    int HangRestores { get; }
  }

  /// <summary>One read of the handover.</summary>
  public sealed class FanHandoverSnapshot {
    public FanHandoverSnapshot(long heartbeat, long heartbeatMilliseconds, int intervalMilliseconds,
      FanHandoverMainFlags mainFlags, int hangRestores, int listVersion, string listText) {
      Heartbeat = heartbeat;
      HeartbeatMilliseconds = heartbeatMilliseconds;
      IntervalMilliseconds = intervalMilliseconds;
      MainFlags = mainFlags;
      HangRestores = hangRestores;
      ListVersion = listVersion;
      ListText = listText;
    }

    /// <summary>Counts up with every sensor update of the application.</summary>
    public long Heartbeat { get; }

    /// <summary>When the last heartbeat was written, on <see cref="FanSafetyClock"/>.</summary>
    public long HeartbeatMilliseconds { get; }

    /// <summary>The application's sensor update interval.</summary>
    public int IntervalMilliseconds { get; }

    public FanHandoverMainFlags MainFlags { get; }

    /// <summary>
    /// How often the watchdog handed the fans back because the application
    /// stopped responding. Only the watchdog writes it; the application
    /// notices when it goes up.
    /// </summary>
    public int HangRestores { get; }

    public int ListVersion { get; }

    /// <summary>The restore list (<see cref="FanRestoreList"/>).</summary>
    public string ListText { get; }
  }

  /// <summary>
  /// The small named shared memory between the application and its fan
  /// watchdog: a heartbeat written after every sensor update, the list of
  /// fans under software control, and a few flags. 8 KB, no disk access.
  ///
  /// Layout (little endian):
  ///   0 magic, 4 version, 8 heartbeat counter, 16 heartbeat time (ms),
  ///   24 update interval (ms), 28 application flags, 32 hang restores (watchdog),
  ///   36 watchdog process id, 40 list version, 44 list length in bytes
  ///   (-1 while it is written), 48 the list in UTF-8.
  /// Every field has a single writer, so no locking is needed; the list is
  /// read again when its version changed during the read.
  /// </summary>
  public sealed class FanHandoverChannel : IFanHandoverSink {

    public const int Capacity = 8192;
    private const int Magic = 0x574D484F; // "OHMW"
    private const int Version = 1;
    private const int HeaderBytes = 48;
    public const int MaxListBytes = Capacity - HeaderBytes;

    private const int OffsetMagic = 0, OffsetVersion = 4, OffsetHeartbeat = 8, OffsetHeartbeatTime = 16,
      OffsetInterval = 24, OffsetMainFlags = 28, OffsetHangRestores = 32, OffsetWatchdogPid = 36,
      OffsetListVersion = 40, OffsetListLength = 44;

    private readonly MemoryMappedFile map;
    private readonly MemoryMappedViewAccessor view;
    private int listVersion;
    private int cachedListVersion = -1;
    private string cachedList = "";

    private FanHandoverChannel(MemoryMappedFile map) {
      this.map = map;
      view = map.CreateViewAccessor(0, Capacity, MemoryMappedFileAccess.ReadWrite);
    }

    /// <summary>The name of the shared memory for a session token.</summary>
    public static string MapName(string token) {
      return @"Local\OpenHardwareMonitor.FanWatchdog." + token;
    }

    /// <summary>A random token: 32 hexadecimal digits.</summary>
    public static string NewToken() {
      return Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16))
        .ToLowerInvariant();
    }

    /// <summary>Tokens are hexadecimal only, so a command line cannot point the watchdog at another name.</summary>
    public static bool IsValidToken(string? token) {
      if (token == null || token.Length < 16 || token.Length > 64)
        return false;
      foreach (char c in token)
        if (!char.IsAsciiHexDigitLower(c) && !char.IsAsciiDigit(c))
          return false;
      return true;
    }

    /// <summary>Creates the shared memory (the application).</summary>
    public static FanHandoverChannel Create(string token) {
      if (!IsValidToken(token))
        throw new ArgumentException("Invalid token.", nameof(token));
      MemoryMappedFile map = MemoryMappedFile.CreateNew(MapName(token), Capacity,
        MemoryMappedFileAccess.ReadWrite);
      FanHandoverChannel channel = new FanHandoverChannel(map);
      channel.view.Write(OffsetVersion, Version);
      channel.view.Write(OffsetListLength, 0);
      Thread.MemoryBarrier();
      channel.view.Write(OffsetMagic, Magic);
      return channel;
    }

    /// <summary>Opens the application's shared memory (the watchdog), or null when it is gone.</summary>
    public static FanHandoverChannel? TryOpen(string token) {
      if (!IsValidToken(token))
        return null;
      MemoryMappedFile? map = null;
      try {
        map = MemoryMappedFile.OpenExisting(MapName(token), MemoryMappedFileRights.ReadWrite);
        FanHandoverChannel channel = new FanHandoverChannel(map);
        if (channel.view.ReadInt32(OffsetMagic) != Magic || channel.view.ReadInt32(OffsetVersion) != Version) {
          channel.Dispose();
          return null;
        }
        return channel;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
        ex is FileNotFoundException || ex is PlatformNotSupportedException) {
        map?.Dispose();
        return null;
      }
    }

    public void WriteHeartbeat(long heartbeat, long milliseconds, int intervalMilliseconds) {
      view.Write(OffsetHeartbeatTime, milliseconds);
      view.Write(OffsetInterval, intervalMilliseconds);
      Thread.MemoryBarrier();
      view.Write(OffsetHeartbeat, heartbeat);
    }

    /// <summary>Writes the restore list. False when it does not fit (it is then left as it was).</summary>
    public bool WriteList(string text) {
      byte[] bytes = Encoding.UTF8.GetBytes(text ?? "");
      if (bytes.Length > MaxListBytes)
        return false;
      view.Write(OffsetListLength, -1);
      Thread.MemoryBarrier();
      view.WriteArray(HeaderBytes, bytes, 0, bytes.Length);
      Thread.MemoryBarrier();
      view.Write(OffsetListLength, bytes.Length);
      view.Write(OffsetListVersion, ++listVersion);
      return true;
    }

    public void SetMainFlags(FanHandoverMainFlags flags) {
      view.Write(OffsetMainFlags, (int)flags);
    }

    public void SetHangRestores(int count) {
      view.Write(OffsetHangRestores, count);
    }

    public int HangRestores {
      get { return view.ReadInt32(OffsetHangRestores); }
    }

    public void SetWatchdogProcessId(int pid) {
      view.Write(OffsetWatchdogPid, pid);
    }

    public int WatchdogProcessId {
      get { return view.ReadInt32(OffsetWatchdogPid); }
    }

    public FanHandoverSnapshot Read() {
      long heartbeat = view.ReadInt64(OffsetHeartbeat);
      Thread.MemoryBarrier();
      long time = view.ReadInt64(OffsetHeartbeatTime);
      int interval = view.ReadInt32(OffsetInterval);
      FanHandoverMainFlags main = (FanHandoverMainFlags)view.ReadInt32(OffsetMainFlags);
      int hangRestores = view.ReadInt32(OffsetHangRestores);
      int version = ReadList(out string list);
      return new FanHandoverSnapshot(heartbeat, time, interval, main, hangRestores, version, list);
    }

    private int ReadList(out string text) {
      for (int attempt = 0; attempt < 20; attempt++) {
        int before = view.ReadInt32(OffsetListVersion);
        if (before == cachedListVersion) {
          text = cachedList;
          return before;
        }
        Thread.MemoryBarrier();
        int length = view.ReadInt32(OffsetListLength);
        if (length >= 0 && length <= MaxListBytes) {
          byte[] bytes = new byte[length];
          view.ReadArray(HeaderBytes, bytes, 0, length);
          Thread.MemoryBarrier();
          if (view.ReadInt32(OffsetListLength) == length && view.ReadInt32(OffsetListVersion) == before) {
            cachedList = Encoding.UTF8.GetString(bytes);
            cachedListVersion = before;
            text = cachedList;
            return before;
          }
        }
        Thread.Sleep(1);
      }
      // Being written all the time: the last complete list.
      text = cachedList;
      return cachedListVersion;
    }

    public void Dispose() {
      view.Dispose();
      map.Dispose();
    }
  }

  /// <summary>
  /// Milliseconds that do not advance while the PC sleeps
  /// (QueryUnbiasedInterruptTime), so waking up from sleep never looks like
  /// an application that stopped responding.
  /// </summary>
  public static class FanSafetyClock {

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryUnbiasedInterruptTime(out ulong unbiasedTime);

    public static long NowMilliseconds() {
      try {
        if (QueryUnbiasedInterruptTime(out ulong time))
          return (long)(time / 10000);
      } catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) {
      }
      return Environment.TickCount64;
    }
  }
}
