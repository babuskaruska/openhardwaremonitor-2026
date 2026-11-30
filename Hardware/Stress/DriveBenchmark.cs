/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>The arithmetic of the storage benchmark, kept apart so it can be tested.</summary>
  internal static class DriveMath {

    public const int SequentialBlock = 1 << 20;
    public const int RandomBlock = 4096;
    public const long MinimumFile = 256L << 20;
    public const long MaximumFile = 4L << 30;

    /// <summary>MB/s with MB = 10^6 bytes, as disk benchmarks report it.</summary>
    public static double MBps(long bytes, double seconds) => seconds > 0 ? bytes / 1e6 / seconds : 0;

    public static double Iops(long operations, double seconds) => seconds > 0 ? operations / seconds : 0;

    /// <summary>Average time per operation at queue depth 1, µs.</summary>
    public static double LatencyMicroseconds(double seconds, long operations) => operations > 0 ? seconds * 1e6 / operations : 0;

    /// <summary>A random block-aligned offset inside the file.</summary>
    public static long RandomOffset(ref ulong state, long fileBytes, int blockBytes) {
      long blocks = Math.Max(1, fileBytes / blockBytes);
      return (long)(CpuKernels.SplitMix(ref state) % (ulong)blocks) * blockBytes;
    }

    /// <summary>The test file size: clamped to 256 MiB – 4 GiB and rounded down to whole MiB.</summary>
    public static long ClampFileSize(long bytes) {
      bytes = Math.Max(MinimumFile, Math.Min(MaximumFile, bytes));
      return bytes & ~((1L << 20) - 1);
    }

    /// <summary>Space to leave free next to the test file: 1 GiB or a quarter of the file, whichever is more.</summary>
    public static long RequiredFree(long fileBytes) => fileBytes + Math.Max(1L << 30, fileBytes / 4);
  }

  /// <summary>
  /// A storage benchmark in the manner of CrystalDiskMark: a temporary file
  /// opened without the Windows cache (FILE_FLAG_NO_BUFFERING |
  /// FILE_FLAG_WRITE_THROUGH) is filled with random data that cannot be
  /// compressed, then read and written sequentially in 1 MiB blocks at queue
  /// depth 8 and randomly in 4 KiB blocks at queue depths 32 and 1, using
  /// overlapped I/O. The file is opened delete-on-close, so Windows removes
  /// it even if the program is killed; files left by an older crash are
  /// removed at the start.
  /// </summary>
  internal sealed class DriveBenchmark {

    public const string FolderName = "OhmDriveBenchmark";
    public const string FilePrefix = "ohm-bench-";
    private const FileOptions NoBuffering = (FileOptions)0x20000000;
    private const int RandomPoolBytes = 16 << 20;

    public TimeSpan TestLength { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>The folder the test file goes in on <paramref name="volume"/>: the temporary folder when it is on that volume, else a hidden folder at its root.</summary>
    public static string FolderFor(string volume) {
      string temp = Path.GetTempPath();
      string root = Path.GetPathRoot(Path.GetFullPath(volume)) ?? volume;
      if (string.Equals(Path.GetPathRoot(temp), root, StringComparison.OrdinalIgnoreCase))
        return Path.Combine(temp, FolderName);
      return Path.Combine(root, FolderName);
    }

    /// <summary>True when <paramref name="folder"/> is a junction or symbolic link.</summary>
    internal static bool IsRedirected(string folder) {
      return (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0;
    }

    /// <summary>Removes test files an earlier run could not (a crash with the file still open is handled by Windows).</summary>
    public static int CleanUp(string folder) {
      int removed = 0;
      if (!Directory.Exists(folder))
        return 0;
      try {
        if (IsRedirected(folder))
          return 0;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return 0;
      }
      try {
        foreach (string file in Directory.GetFiles(folder, FilePrefix + "*.tmp")) {
          try {
            File.Delete(file);
            removed++;
          } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
            // In use by another run, or not ours to delete.
          }
        }
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
      return removed;
    }

    /// <summary>Runs the whole benchmark on <paramref name="folder"/>. Never leaves the file behind.</summary>
    public async Task<DriveBenchmarkResult> RunAsync(string volume, string folder, long fileBytes,
      IProgress<string>? progress, CancellationToken cancellation, string? driveName = null) {
      CultureInfo c = CultureInfo.InvariantCulture;
      DriveBenchmarkResult Problem(string message) => new DriveBenchmarkResult {
        Volume = volume, DriveName = driveName ?? "", TimeUtc = DateTime.UtcNow, TestFileBytes = fileBytes, Problem = message
      };
      try {
        Directory.CreateDirectory(folder);
        // This process usually runs as administrator, and anyone may create
        // a folder at the root of a second drive: a junction there would send
        // the test file (and the clean-up) into a folder of the attacker's
        // choosing, such as System32.
        if (IsRedirected(folder))
          return Problem(TrF("The test folder {0} is a link to another place, so no test file was written. " +
            "Delete it and try again.", folder));
        if (!folder.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase))
          File.SetAttributes(folder, File.GetAttributes(folder) | FileAttributes.Hidden);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return Problem(TrF("A test file cannot be written on {0}: {1}", volume, ex.Message));
      }
      CleanUp(folder);
      long free;
      try {
        free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder)) ?? volume).AvailableFreeSpace;
      } catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException) {
        return Problem(TrF("The free space on {0} could not be read.", volume));
      }
      if (free < DriveMath.RequiredFree(fileBytes))
        return Problem(TrF("Not enough free space on {0}: the test needs {1} free, {2} is.", volume,
          MemoryStressEngine.FormatBytes(DriveMath.RequiredFree(fileBytes)), MemoryStressEngine.FormatBytes(free)));

      string path = Path.Combine(folder, FilePrefix + Guid.NewGuid().ToString("N").Substring(0, 12) + ".tmp");
      SafeFileHandle handle;
      try {
        handle = File.OpenHandle(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
          FileOptions.Asynchronous | FileOptions.WriteThrough | FileOptions.DeleteOnClose | NoBuffering, fileBytes);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) {
        return Problem(TrF("A test file cannot be written on {0}: {1}", volume, ex.Message));
      }
      using var pool = new AlignedBuffer(RandomPoolBytes);
      try {
        FillRandom(pool.Span, 0xD15C0B5ED1UL ^ (ulong)DateTime.UtcNow.Ticks);
        using (handle) {
          progress?.Report(TrF("Preparing a {0} test file", MemoryStressEngine.FormatBytes(fileBytes)));
          await Prepare(handle, fileBytes, pool, cancellation).ConfigureAwait(false);

          progress?.Report(Tr("Sequential read, 1 MiB, queue depth 8"));
          var seqRead = await Measure(handle, fileBytes, pool, false, DriveMath.SequentialBlock, 8, true, cancellation).ConfigureAwait(false);
          progress?.Report(Tr("Sequential write, 1 MiB, queue depth 8"));
          var seqWrite = await Measure(handle, fileBytes, pool, true, DriveMath.SequentialBlock, 8, true, cancellation).ConfigureAwait(false);
          progress?.Report(Tr("Random read, 4 KiB, queue depth 32"));
          var q32Read = await Measure(handle, fileBytes, pool, false, DriveMath.RandomBlock, 32, false, cancellation).ConfigureAwait(false);
          progress?.Report(Tr("Random write, 4 KiB, queue depth 32"));
          var q32Write = await Measure(handle, fileBytes, pool, true, DriveMath.RandomBlock, 32, false, cancellation).ConfigureAwait(false);
          progress?.Report(Tr("Random read, 4 KiB, queue depth 1"));
          var q1Read = await Measure(handle, fileBytes, pool, false, DriveMath.RandomBlock, 1, false, cancellation).ConfigureAwait(false);
          progress?.Report(Tr("Random write, 4 KiB, queue depth 1"));
          var q1Write = await Measure(handle, fileBytes, pool, true, DriveMath.RandomBlock, 1, false, cancellation).ConfigureAwait(false);

          return new DriveBenchmarkResult {
            Volume = volume,
            DriveName = driveName ?? "",
            TimeUtc = DateTime.UtcNow,
            TestFileBytes = fileBytes,
            SequentialReadMBps = Math.Round(DriveMath.MBps(seqRead.Bytes, seqRead.Seconds), 1),
            SequentialWriteMBps = Math.Round(DriveMath.MBps(seqWrite.Bytes, seqWrite.Seconds), 1),
            Random4kQ32ReadMBps = Math.Round(DriveMath.MBps(q32Read.Bytes, q32Read.Seconds), 2),
            Random4kQ32WriteMBps = Math.Round(DriveMath.MBps(q32Write.Bytes, q32Write.Seconds), 2),
            Random4kQ1ReadMBps = Math.Round(DriveMath.MBps(q1Read.Bytes, q1Read.Seconds), 2),
            Random4kQ1WriteMBps = Math.Round(DriveMath.MBps(q1Write.Bytes, q1Write.Seconds), 2),
            Random4kQ32ReadIops = Math.Round(DriveMath.Iops(q32Read.Operations, q32Read.Seconds)),
            Random4kQ32WriteIops = Math.Round(DriveMath.Iops(q32Write.Operations, q32Write.Seconds)),
            Random4kQ1ReadIops = Math.Round(DriveMath.Iops(q1Read.Operations, q1Read.Seconds)),
            Random4kQ1WriteIops = Math.Round(DriveMath.Iops(q1Write.Operations, q1Write.Seconds)),
            Random4kQ1ReadLatencyMicroseconds = Math.Round(DriveMath.LatencyMicroseconds(q1Read.Seconds, q1Read.Operations), 1),
            Random4kQ1WriteLatencyMicroseconds = Math.Round(DriveMath.LatencyMicroseconds(q1Write.Seconds, q1Write.Operations), 1)
          };
        }
      } catch (IOException ex) {
        return Problem(TrF("The storage benchmark stopped: {0}", ex.Message));
      } finally {
        // Delete-on-close has removed it; this catches a file system that ignores the flag.
        try {
          if (File.Exists(path))
            File.Delete(path);
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        }
      }
    }

    private static void FillRandom(Span<byte> span, ulong seed) {
      Span<ulong> words = MemoryMarshal.Cast<byte, ulong>(span);
      ulong s = seed;
      for (int i = 0; i < words.Length; i++)
        words[i] = CpuKernels.SplitMix(ref s);
    }

    /// <summary>Writes the whole file once with random data, so reads hit real data.</summary>
    private static async Task Prepare(SafeFileHandle handle, long fileBytes, AlignedBuffer pool, CancellationToken cancellation) {
      long next = 0;
      int block = (int)Math.Min(DriveMath.SequentialBlock, fileBytes);
      async Task Writer(int worker) {
        while (true) {
          long offset = Interlocked.Add(ref next, block) - block;
          if (offset >= fileBytes)
            return;
          cancellation.ThrowIfCancellationRequested();
          int length = (int)Math.Min(block, fileBytes - offset);
          int from = (int)((offset / block * 4096 + worker * 65536L) % (RandomPoolBytes - block)) & ~4095;
          await RandomAccess.WriteAsync(handle, pool.Memory.Slice(from, length), offset, cancellation).ConfigureAwait(false);
        }
      }
      var tasks = new Task[8];
      for (int i = 0; i < tasks.Length; i++)
        tasks[i] = Writer(i);
      await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>One test: <paramref name="depth"/> workers each with one request in flight, for <see cref="TestLength"/>.</summary>
    internal async Task<(long Bytes, long Operations, double Seconds)> Measure(SafeFileHandle handle, long fileBytes, AlignedBuffer pool,
      bool write, int block, int depth, bool sequential, CancellationToken cancellation) {
      long operations = 0;
      long next = 0;
      long blocks = Math.Max(1, fileBytes / block);
      var watch = Stopwatch.StartNew();
      long stopAt = (long)TestLength.TotalMilliseconds;
      using var readBuffers = new AlignedBuffer(depth * block);
      async Task Worker(int worker) {
        ulong state = 0x9E3779B97F4A7C15UL * (ulong)(worker + 1) ^ (ulong)Environment.TickCount64;
        Memory<byte> mine = readBuffers.Memory.Slice(worker * block, block);
        while (watch.ElapsedMilliseconds < stopAt) {
          cancellation.ThrowIfCancellationRequested();
          long offset = sequential ? (Interlocked.Increment(ref next) - 1) % blocks * block
            : DriveMath.RandomOffset(ref state, fileBytes, block);
          if (write) {
            int from = (int)((ulong)offset % (ulong)(RandomPoolBytes - block)) & ~4095;
            await RandomAccess.WriteAsync(handle, pool.Memory.Slice(from, block), offset, cancellation).ConfigureAwait(false);
          } else {
            await RandomAccess.ReadAsync(handle, mine, offset, cancellation).ConfigureAwait(false);
          }
          Interlocked.Increment(ref operations);
        }
      }
      var tasks = new Task[depth];
      for (int i = 0; i < depth; i++) {
        int worker = i;
        tasks[i] = Task.Run(() => Worker(worker), cancellation);
      }
      await Task.WhenAll(tasks).ConfigureAwait(false);
      double seconds = watch.Elapsed.TotalSeconds;
      return (operations * block, operations, seconds);
    }

    // ---- the drive behind a volume ----------------------------------------------------------

    /// <summary>The model of the drive holding <paramref name="volume"/> ("Samsung SSD 990 PRO 2TB"), or null.</summary>
    public static string? DriveModel(string volume) {
      string? root = Path.GetPathRoot(volume);
      if (root == null || root.Length < 2 || root[1] != ':')
        return null;
      int? disk = DiskNumber(root.Substring(0, 2));
      if (!disk.HasValue)
        return null;
      using SafeFileHandle h = NativeMethods.CreateFile(@"\\.\PhysicalDrive" + disk.Value.ToString(CultureInfo.InvariantCulture),
        0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
      if (h.IsInvalid)
        return null;
      // STORAGE_PROPERTY_QUERY: StorageDeviceProperty (0), PropertyStandardQuery (0).
      byte[] query = new byte[12];
      byte[] output = new byte[1024];
      if (!NativeMethods.DeviceIoControl(h, 0x002D1400, query, query.Length, output, output.Length, out int returned, IntPtr.Zero) ||
        returned < 24)
        return null;
      // STORAGE_DEVICE_DESCRIPTOR: VendorIdOffset at 12, ProductIdOffset at 16 (the serial number is not read).
      string vendor = AsciiAt(output, BitConverter.ToInt32(output, 12), returned);
      string product = AsciiAt(output, BitConverter.ToInt32(output, 16), returned);
      string name = (vendor.Length > 0 && !product.StartsWith(vendor, StringComparison.OrdinalIgnoreCase) ? vendor + " " : "") + product;
      return name.Length > 0 ? name : null;
    }

    private static string AsciiAt(byte[] data, int offset, int length) {
      if (offset <= 0 || offset >= length)
        return "";
      int end = offset;
      while (end < length && data[end] != 0)
        end++;
      return Encoding.ASCII.GetString(data, offset, end - offset).Trim();
    }

    private static int? DiskNumber(string letter) {
      using SafeFileHandle volume = NativeMethods.CreateFile(@"\\.\" + letter, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
      if (volume.IsInvalid)
        return null;
      // VOLUME_DISK_EXTENTS: a count, then 24-byte extents (disk number first) from offset 8.
      byte[] buffer = new byte[8 + 24 * 4];
      if (!NativeMethods.DeviceIoControl(volume, 0x00560000, null, 0, buffer, buffer.Length, out int returned, IntPtr.Zero) ||
        returned < 32)
        return null;
      return BitConverter.ToInt32(buffer, 8);
    }

    private static class NativeMethods {
      [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
      public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);

      [DllImport("kernel32.dll", SetLastError = true)]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize,
        byte[] output, int outputSize, out int returned, IntPtr overlapped);
    }
  }

  /// <summary>Page-aligned native memory as Memory&lt;byte&gt; (unbuffered I/O needs sector-aligned buffers).</summary>
  internal sealed unsafe class AlignedBuffer : MemoryManager<byte> {
    private byte* pointer;
    private readonly int length;

    public AlignedBuffer(int length) {
      this.length = length;
      pointer = (byte*)NativeMemory.AlignedAlloc((nuint)length, 4096);
      new Span<byte>(pointer, length).Clear();
    }

    public Span<byte> Span => GetSpan();

    public override Span<byte> GetSpan() => new Span<byte>(pointer, length);

    public override MemoryHandle Pin(int elementIndex = 0) => new MemoryHandle(pointer + elementIndex);

    public override void Unpin() {
    }

    protected override void Dispose(bool disposing) {
      if (pointer != null) {
        NativeMemory.AlignedFree(pointer);
        pointer = null;
      }
    }
  }
}
