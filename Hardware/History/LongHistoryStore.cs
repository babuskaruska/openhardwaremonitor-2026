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

namespace OpenHardwareMonitor.Hardware.History {

  /// <summary>
  /// The data files of the long history in history\: one file per UTC day
  /// for raw samples ("raw-20261130.ohh") and minute slices
  /// ("min-20261130.ohh"), one per UTC month for quarter-hour slices
  /// ("q15-202611.ohh"). Expired data goes a whole file at a time, so
  /// retention and the size limit never rewrite anything.
  ///
  /// Thread-safe: appends, reads and pruning take one lock; readers open
  /// files with sharing and treat a block being written as a torn tail.
  /// </summary>
  public sealed class LongHistoryStore {

    public const string Extension = ".ohh";

    /// <summary>Raw samples are kept this long.</summary>
    public static readonly TimeSpan RawRetention = TimeSpan.FromDays(1);

    /// <summary>Minute slices are kept this long (or the retention, when shorter).</summary>
    public static readonly TimeSpan MinuteRetention = TimeSpan.FromDays(30);

    private readonly object gate = new object();
    private readonly HashSet<string> checkedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public LongHistoryStore(string directory) {
      Directory = directory ?? throw new ArgumentNullException(nameof(directory));
    }

    public string Directory { get; }

    /// <summary>Files that held damaged blocks or a torn tail, since the start (for diagnostics).</summary>
    public int DamagedFiles { get; private set; }

    // ---- names ----------------------------------------------------------------------

    private static string Prefix(HistoryTier tier) {
      return tier == HistoryTier.Raw ? "raw-" : tier == HistoryTier.Minute ? "min-" : "q15-";
    }

    /// <summary>The start of the file period that holds <paramref name="second"/>.</summary>
    internal static DateTime PeriodStart(HistoryTier tier, DateTime utc) {
      return tier == HistoryTier.Quarter
        ? new DateTime(utc.Year, utc.Month, 1, 0, 0, 0, DateTimeKind.Utc)
        : new DateTime(utc.Year, utc.Month, utc.Day, 0, 0, 0, DateTimeKind.Utc);
    }

    internal static DateTime PeriodEnd(HistoryTier tier, DateTime start) {
      return tier == HistoryTier.Quarter ? start.AddMonths(1) : start.AddDays(1);
    }

    internal string PathFor(HistoryTier tier, DateTime periodStart) {
      string stamp = tier == HistoryTier.Quarter
        ? periodStart.ToString("yyyyMM", CultureInfo.InvariantCulture)
        : periodStart.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
      return Path.Combine(Directory, Prefix(tier) + stamp + Extension);
    }

    /// <summary>A data file in the folder: its tier and period, oldest first.</summary>
    internal readonly struct DataFile {
      public DataFile(string path, HistoryTier tier, DateTime start, long size) {
        Path = path;
        Tier = tier;
        Start = start;
        Size = size;
      }

      public string Path { get; }
      public HistoryTier Tier { get; }
      public DateTime Start { get; }
      public long Size { get; }
      public DateTime End { get { return PeriodEnd(Tier, Start); } }
    }

    internal static bool TryParseName(string fileName, out HistoryTier tier, out DateTime start) {
      tier = HistoryTier.Raw;
      start = default;
      if (!fileName.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
        return false;
      string stem = fileName.Substring(0, fileName.Length - Extension.Length);
      string format;
      if (stem.StartsWith("raw-", StringComparison.Ordinal)) {
        tier = HistoryTier.Raw;
        format = "yyyyMMdd";
      } else if (stem.StartsWith("min-", StringComparison.Ordinal)) {
        tier = HistoryTier.Minute;
        format = "yyyyMMdd";
      } else if (stem.StartsWith("q15-", StringComparison.Ordinal)) {
        tier = HistoryTier.Quarter;
        format = "yyyyMM";
      } else {
        return false;
      }
      string stamp = stem.Substring(4);
      if (stamp.Length != format.Length || !DateTime.TryParseExact(stamp, format, CultureInfo.InvariantCulture,
        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime parsed))
        return false;
      start = DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
      return true;
    }

    internal List<DataFile> ListFiles() {
      List<DataFile> files = new List<DataFile>();
      if (!System.IO.Directory.Exists(Directory))
        return files;
      foreach (string path in System.IO.Directory.GetFiles(Directory, "*" + Extension)) {
        if (!TryParseName(Path.GetFileName(path), out HistoryTier tier, out DateTime start))
          continue;
        long size;
        try {
          size = new FileInfo(path).Length;
        } catch (IOException) {
          continue;
        }
        files.Add(new DataFile(path, tier, start, size));
      }
      files.Sort((a, b) => a.Tier != b.Tier ? a.Tier.CompareTo(b.Tier) : a.Start.CompareTo(b.Start));
      return files;
    }

    // ---- writing --------------------------------------------------------------------

    /// <summary>
    /// Appends one finished block to the file of <paramref name="tier"/> that
    /// holds <paramref name="periodTime"/>. The first append to a file in a
    /// session checks it and cuts off a torn tail, so the new block is
    /// reachable; a file of another format is set aside, not overwritten.
    /// </summary>
    internal void Append(HistoryTier tier, DateTime periodTime, byte[] block, int length) {
      DateTime start = PeriodStart(tier, periodTime);
      string path = PathFor(tier, start);
      lock (gate) {
        System.IO.Directory.CreateDirectory(Directory);
        if (!checkedFiles.Contains(path)) {
          PrepareForAppend(path);
          checkedFiles.Add(path);
        }
        Maintenance.DataPathGuard.Check(path);
        using (FileStream stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite,
          FileShare.Read | FileShare.Delete)) {
          if (stream.Length < LongHistoryFormat.FileHeaderSize) {
            stream.SetLength(0);
            byte[] header = new byte[LongHistoryFormat.FileHeaderSize];
            LongHistoryFormat.WriteFileHeader(header, tier, LongHistoryFormat.ToUnix(start));
            stream.Write(header, 0, header.Length);
          }
          stream.Seek(0, SeekOrigin.End);
          stream.Write(block, 0, length);
          stream.Flush();
        }
      }
    }

    private void PrepareForAppend(string path) {
      if (!File.Exists(path))
        return;
      byte[] data;
      try {
        data = Maintenance.SafeFile.ReadAllBytes(path);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return;   // the append itself reports a real problem
      }
      if (data.Length < LongHistoryFormat.FileHeaderSize ||
        !LongHistoryFormat.ReadFileHeader(data, out _, out _)) {
        if (data.Length > 0) {
          Maintenance.SafeFile.MoveAside(path, ".unknown-" + Maintenance.SafeFile.Stamp(DateTime.UtcNow));
          DamagedFiles++;
        }
        return;
      }
      int end = LongHistoryFormat.ScanBlocks(data, null, out bool damaged);
      if (damaged)
        DamagedFiles++;
      if (end < data.Length) {
        using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read))
          stream.SetLength(end);
      }
    }

    // ---- reading --------------------------------------------------------------------

    /// <summary>The newest moment a tier holds data for, or null (reads only the newest file).</summary>
    internal DateTime? NewestFileStart(HistoryTier tier) {
      DateTime? newest = null;
      foreach (DataFile file in ListFiles())
        if (file.Tier == tier && (newest == null || file.Start > newest))
          newest = file.Start;
      return newest;
    }

    /// <summary>
    /// Calls <paramref name="point"/> for every point of <paramref name="tier"/>
    /// in [<paramref name="fromUtc"/>, <paramref name="toUtc"/>) of the series
    /// <paramref name="wanted"/> accepts, file by file in time order. Damaged
    /// blocks are skipped.
    /// </summary>
    public void Scan(HistoryTier tier, DateTime fromUtc, DateTime toUtc, Func<int, bool>? wanted,
      Action<int, HistoryPoint> point) {
      List<DataFile> files;
      lock (gate)
        files = ListFiles();
      foreach (DataFile file in files) {
        if (file.Tier != tier || file.End <= fromUtc || file.Start >= toUtc)
          continue;
        byte[] data;
        try {
          using (FileStream stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete)) {
            data = new byte[stream.Length];
            int read = 0;
            while (read < data.Length) {
              int n = stream.Read(data, read, data.Length - read);
              if (n <= 0)
                break;
              read += n;
            }
            if (read < data.Length)
              Array.Resize(ref data, read);
          }
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
          continue;   // removed by pruning, or locked: the rest still shows
        }
        if (!LongHistoryFormat.ReadFileHeader(data, out HistoryTier fileTier, out _) || fileTier != tier)
          continue;
        LongHistoryFormat.ScanBlocks(data, payload => {
          try {
            LongHistoryFormat.DecodePayload(payload, tier, wanted, (series, p) => {
              if (p.TimeUtc >= fromUtc && p.TimeUtc < toUtc)
                point(series, p);
            });
          } catch (FormatException) {
            // A block whose CRC matched but does not parse (a bug, not damage): skip it.
          }
        }, out _);
      }
    }

    /// <summary>The points of one series, sorted, with the pieces of a slice merged.</summary>
    public List<HistoryPoint> Read(int seriesId, HistoryTier tier, DateTime fromUtc, DateTime toUtc) {
      List<HistoryPoint> points = new List<HistoryPoint>();
      Scan(tier, fromUtc, toUtc, id => id == seriesId, (id, p) => points.Add(p));
      LongHistoryFormat.SortAndMerge(points);
      return points;
    }

    // ---- maintenance ----------------------------------------------------------------

    public long TotalBytes() {
      long total = 0;
      lock (gate)
        foreach (DataFile file in ListFiles())
          total += file.Size;
      return total;
    }

    /// <summary>The start of the oldest file of any tier, or null without data.</summary>
    public DateTime? OldestFile() {
      DateTime? oldest = null;
      lock (gate)
        foreach (DataFile file in ListFiles())
          if (oldest == null || file.Start < oldest)
            oldest = file.Start;
      return oldest;
    }

    /// <summary>The oldest moment each tier still holds, after retention.</summary>
    public static DateTime TierCutoff(HistoryTier tier, DateTime nowUtc, int retentionDays) {
      TimeSpan retention = TimeSpan.FromDays(Math.Max(1, retentionDays));
      switch (tier) {
        case HistoryTier.Raw:
          return nowUtc - (RawRetention < retention ? RawRetention : retention);
        case HistoryTier.Minute:
          return nowUtc - (MinuteRetention < retention ? MinuteRetention : retention);
        default:
          return nowUtc - retention;
      }
    }

    /// <summary>
    /// Deletes files past their tier's retention, then, while the folder is
    /// over <paramref name="limitBytes"/>, the oldest raw day, then the
    /// oldest minute day, then the oldest quarter-hour month: the long view
    /// is what this history is for, so it goes last. The newest file of
    /// each tier is never deleted for the limit. Returns the files deleted.
    /// </summary>
    public int Prune(DateTime nowUtc, int retentionDays, long limitBytes) {
      int deleted = 0;
      lock (gate) {
        List<DataFile> files = ListFiles();
        long total = 0;
        foreach (DataFile file in files)
          total += file.Size;
        for (int i = files.Count - 1; i >= 0; i--) {
          DataFile file = files[i];
          if (file.End <= TierCutoff(file.Tier, nowUtc, retentionDays) && TryDelete(file.Path)) {
            total -= file.Size;
            files.RemoveAt(i);
            deleted++;
          }
        }
        while (limitBytes > 0 && total > limitBytes) {
          int victim = -1;
          foreach (HistoryTier tier in new[] { HistoryTier.Raw, HistoryTier.Minute, HistoryTier.Quarter }) {
            int count = 0, oldest = -1;
            for (int i = 0; i < files.Count; i++) {
              if (files[i].Tier != tier)
                continue;
              count++;
              if (oldest < 0)
                oldest = i;   // sorted oldest first within a tier
            }
            if (count > 1) {
              victim = oldest;
              break;
            }
          }
          if (victim < 0 || !TryDelete(files[victim].Path))
            break;
          total -= files[victim].Size;
          files.RemoveAt(victim);
          deleted++;
        }
      }
      return deleted;
    }

    private bool TryDelete(string path) {
      try {
        Maintenance.DataPathGuard.Check(path);
        File.Delete(path);
        checkedFiles.Remove(path);
        return true;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return false;
      }
    }

    /// <summary>Deletes every data file (the catalog is the service's).</summary>
    public void DeleteAll() {
      lock (gate) {
        foreach (DataFile file in ListFiles())
          TryDelete(file.Path);
        checkedFiles.Clear();
      }
    }
  }
}
