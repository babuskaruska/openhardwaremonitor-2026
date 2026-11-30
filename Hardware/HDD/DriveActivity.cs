/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace OpenHardwareMonitor.Hardware.HDD {

  /// <summary>
  /// One reading of a drive's cumulative performance counters, as
  /// IOCTL_DISK_PERFORMANCE returns them: bytes moved since the counters
  /// started, the time the drive was idle, and when it was read (both in
  /// 100 ns units).
  /// </summary>
  internal readonly struct DriveCounters {
    public DriveCounters(long bytesRead, long bytesWritten, long idleTime, long queryTime) {
      BytesRead = bytesRead;
      BytesWritten = bytesWritten;
      IdleTime = idleTime;
      QueryTime = queryTime;
    }

    public long BytesRead { get; }
    public long BytesWritten { get; }
    public long IdleTime { get; }
    public long QueryTime { get; }
  }

  /// <summary>The rates between two readings.</summary>
  internal readonly struct DriveRates {
    public DriveRates(float activity, float readRate, float writeRate) {
      Activity = activity;
      ReadRate = readRate;
      WriteRate = writeRate;
    }

    /// <summary>Share of the time the drive was busy, 0-100 % (Task Manager's "Active time").</summary>
    public float Activity { get; }
    /// <summary>MB/s (2^20 bytes), like the other throughput sensors.</summary>
    public float ReadRate { get; }
    public float WriteRate { get; }
  }

  /// <summary>The arithmetic of drive activity, kept apart so it is tested without a drive.</summary>
  internal static class DriveActivityMath {

    private const double TicksPerSecond = 1e7;
    private const double BytesPerMB = 1024.0 * 1024.0;

    /// <summary>
    /// Rates from two readings. False when the pair says nothing: no time
    /// passed (or the clock went back), or a counter went down, which means
    /// the counters restarted (the drive was re-enumerated, the PC resumed or
    /// a 64-bit counter wrapped) — the newer reading then becomes the base.
    /// </summary>
    public static bool TryRates(in DriveCounters previous, in DriveCounters now, out DriveRates rates) {
      rates = default;
      long elapsed = now.QueryTime - previous.QueryTime;
      if (elapsed <= 0)
        return false;
      long read = now.BytesRead - previous.BytesRead;
      long written = now.BytesWritten - previous.BytesWritten;
      long idle = now.IdleTime - previous.IdleTime;
      if (read < 0 || written < 0 || idle < 0)
        return false;
      double seconds = elapsed / TicksPerSecond;
      // Idle time and query time come from different clocks in the driver,
      // so a fully idle drive can show slightly more idle than elapsed time.
      double busy = 100.0 * (1.0 - (double)idle / elapsed);
      rates = new DriveRates(
        (float)Math.Clamp(busy, 0.0, 100.0),
        (float)(read / seconds / BytesPerMB),
        (float)(written / seconds / BytesPerMB));
      return true;
    }
  }

  /// <summary>
  /// Activity, read rate and write rate of one physical drive from
  /// IOCTL_DISK_PERFORMANCE. The drive is opened with no access rights, like
  /// the NVMe health queries, so no administrator rights are needed; the
  /// counters are the ones Task Manager and Performance Monitor show.
  /// Reading allocates nothing: the struct is blittable and kept on the stack.
  /// </summary>
  internal sealed class DriveActivityMeter : IDisposable {

    private const uint IOCTL_DISK_PERFORMANCE = 0x00070020;

    // DISK_PERFORMANCE: five LARGE_INTEGERs, four DWORDs, the query time,
    // the device number and an 8-character manager name; 88 bytes on x64.
    [StructLayout(LayoutKind.Explicit, Size = 88)]
    private struct DiskPerformance {
      [FieldOffset(0)] public long BytesRead;
      [FieldOffset(8)] public long BytesWritten;
      [FieldOffset(16)] public long ReadTime;
      [FieldOffset(24)] public long WriteTime;
      [FieldOffset(32)] public long IdleTime;
      [FieldOffset(56)] public long QueryTime;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFile(string fileName,
      uint desiredAccess, uint shareMode, IntPtr securityAttributes,
      uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device,
      uint ioControlCode, IntPtr inBuffer, uint inBufferSize,
      out DiskPerformance outBuffer, uint outBufferSize, out uint bytesReturned,
      IntPtr overlapped);

    private readonly SafeFileHandle handle;
    private readonly Sensor activity, readRate, writeRate;
    private readonly Action<Sensor> activate;
    private DriveCounters previous;
    private bool primed;
    private bool shown;

    private DriveActivityMeter(SafeFileHandle handle, Hardware owner, ISettings settings, Action<Sensor> activate) {
      this.handle = handle;
      this.activate = activate;
      activity = new Sensor("Total Activity", 1, SensorType.Load, owner, settings);
      readRate = new Sensor("Read Rate", 0, SensorType.Throughput, owner, settings);
      writeRate = new Sensor("Write Rate", 1, SensorType.Throughput, owner, settings);
    }

    /// <summary>
    /// A meter for physical drive <paramref name="index"/>, or null when the
    /// drive cannot be opened or does not keep performance counters.
    /// <paramref name="activate"/> is the owner's ActivateSensor.
    /// </summary>
    public static DriveActivityMeter? Open(int index, Hardware owner, ISettings settings, Action<Sensor> activate) {
      const uint OPEN_EXISTING = 3;
      const uint FILE_SHARE_READ_WRITE = 3;
      SafeFileHandle handle;
      try {
        handle = CreateFile(@"\\.\PhysicalDrive" + index, 0, FILE_SHARE_READ_WRITE, IntPtr.Zero,
          OPEN_EXISTING, 0, IntPtr.Zero);
      } catch (Exception) {
        return null;
      }
      if (handle.IsInvalid) {
        handle.Dispose();
        return null;
      }
      DriveActivityMeter meter = new DriveActivityMeter(handle, owner, settings, activate);
      if (!meter.TryRead(out meter.previous)) {
        meter.Dispose();
        return null;
      }
      meter.primed = true;
      return meter;
    }

    private bool TryRead(out DriveCounters counters) {
      counters = default;
      if (handle.IsClosed)
        return false;
      if (!DeviceIoControl(handle, IOCTL_DISK_PERFORMANCE, IntPtr.Zero, 0, out DiskPerformance p,
        (uint)Marshal.SizeOf<DiskPerformance>(), out uint returned, IntPtr.Zero) || returned < 64)
        return false;
      counters = new DriveCounters(p.BytesRead, p.BytesWritten, p.IdleTime, p.QueryTime);
      return true;
    }

    /// <summary>Reads the counters and sets the three sensors; call once per update.</summary>
    public void Update() {
      if (!TryRead(out DriveCounters now)) {
        // A drive that stops answering (removed, behind a sleeping bridge) shows
        // no value rather than a stale one; its next answer is a fresh base.
        primed = false;
        activity.Value = readRate.Value = writeRate.Value = null;
        return;
      }
      if (primed && DriveActivityMath.TryRates(previous, now, out DriveRates rates)) {
        activity.Value = rates.Activity;
        readRate.Value = rates.ReadRate;
        writeRate.Value = rates.WriteRate;
        if (!shown) {
          shown = true;
          activate(activity);
          activate(readRate);
          activate(writeRate);
        }
      }
      previous = now;
      primed = true;
    }

    public void Dispose() {
      handle.Dispose();
    }
  }
}
