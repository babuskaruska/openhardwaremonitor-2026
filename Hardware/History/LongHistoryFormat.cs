/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.History {

  /// <summary>How finely a stretch of the long history is kept.</summary>
  public enum HistoryTier {
    /// <summary>Every sample, at the chosen interval; kept for a day.</summary>
    Raw = 0,
    /// <summary>Lowest, average and highest of each minute; kept for 30 days.</summary>
    Minute = 1,
    /// <summary>Lowest, average and highest of each quarter hour; kept for the whole retention.</summary>
    Quarter = 2
  }

  /// <summary>
  /// One point of the long history: the lowest, average and highest reading
  /// of a time slice (a raw sample has all three equal and a count of one).
  /// </summary>
  public readonly struct HistoryPoint {

    public HistoryPoint(DateTime timeUtc, float minimum, float average, float maximum, int count) {
      TimeUtc = timeUtc;
      Minimum = minimum;
      Average = average;
      Maximum = maximum;
      Count = count;
    }

    /// <summary>The start of the slice (the moment of a raw sample).</summary>
    public DateTime TimeUtc { get; }
    public float Minimum { get; }
    public float Average { get; }
    public float Maximum { get; }

    /// <summary>Readings the slice summarises.</summary>
    public int Count { get; }

    /// <summary>Two pieces of the same slice (written before and after a restart) as one.</summary>
    public static HistoryPoint Merge(HistoryPoint a, HistoryPoint b) {
      int count = a.Count + b.Count;
      if (count <= 0)
        return a;
      float average = (float)(((double)a.Average * a.Count + (double)b.Average * b.Count) / count);
      return new HistoryPoint(a.TimeUtc, Math.Min(a.Minimum, b.Minimum), average,
        Math.Max(a.Maximum, b.Maximum), count);
    }
  }

  /// <summary>
  /// The bytes of the long history (history\*.ohh). Every file is a 16-byte
  /// header followed by blocks appended one at a time:
  ///
  /// <code>
  /// file header  "OHBH" | version u16 | tier u8 | 0 u8 | period start, Unix seconds i64
  /// block        "HBLK" | payload length u32 | CRC-32 of the payload u32 | payload
  /// payload      base second (varint) | group count (varint) | groups
  /// group        series id (varint) | decimals u8 | record count (varint) | records
  /// raw record   seconds since the previous record, or the base (varint) | value code
  /// slice record seconds as above | average code | zig-zag (average - lowest) | zig-zag (highest - average) | count (varint)
  /// </code>
  ///
  /// Readings are fixed-point numbers at the precision the interface shows
  /// (<see cref="SensorHistory.StoredDecimals"/>), coded as zig-zag deltas from
  /// the previous reading of the group shifted left by one; an odd code 1 is a
  /// missing reading and 3 is followed by a raw float for a value that does not
  /// fit. A steady temperature costs about three bytes a sample.
  ///
  /// Writes only ever append, so a crash can at most leave a torn last block:
  /// its CRC fails and the reader stops there (or finds the next block marker).
  /// The writer cuts such a tail off before it appends to the file again.
  /// </summary>
  internal static class LongHistoryFormat {

    public const uint FileMagic = 0x4842484F;   // "OHBH" little-endian
    public const uint BlockMagic = 0x4B4C4248;  // "HBLK" little-endian
    public const ushort Version = 1;
    public const int FileHeaderSize = 16;
    public const int BlockHeaderSize = 12;

    /// <summary>A block larger than this is damage, not data.</summary>
    public const int MaxPayload = 8 * 1024 * 1024;

    private const int MaxDecimals = 6;
    private const double FixedLimit = 1L << 50;

    // ---- CRC-32 (IEEE 802.3, as in zip) ---------------------------------------------

    private static readonly uint[] crcTable = CreateCrcTable();

    private static uint[] CreateCrcTable() {
      uint[] table = new uint[256];
      for (uint i = 0; i < 256; i++) {
        uint c = i;
        for (int k = 0; k < 8; k++)
          c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        table[i] = c;
      }
      return table;
    }

    public static uint Crc32(ReadOnlySpan<byte> data) {
      uint crc = 0xFFFFFFFFu;
      foreach (byte b in data)
        crc = crcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
      return ~crc;
    }

    // ---- headers ------------------------------------------------------------------

    public static void WriteFileHeader(Span<byte> target, HistoryTier tier, long periodSecond) {
      BinaryPrimitives.WriteUInt32LittleEndian(target, FileMagic);
      BinaryPrimitives.WriteUInt16LittleEndian(target.Slice(4), Version);
      target[6] = (byte)tier;
      target[7] = 0;
      BinaryPrimitives.WriteInt64LittleEndian(target.Slice(8), periodSecond);
    }

    /// <summary>True for a header of this format and a version this build reads.</summary>
    public static bool ReadFileHeader(ReadOnlySpan<byte> data, out HistoryTier tier, out long periodSecond) {
      tier = HistoryTier.Raw;
      periodSecond = 0;
      if (data.Length < FileHeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(data) != FileMagic)
        return false;
      ushort version = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(4));
      if (version < 1 || version > Version || data[6] > (byte)HistoryTier.Quarter)
        return false;
      tier = (HistoryTier)data[6];
      periodSecond = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(8));
      return true;
    }

    /// <summary>
    /// Finds the blocks of a file: calls <paramref name="block"/> with each
    /// payload whose CRC matches, in order, and returns where the last good
    /// block ends (an append continues there, cutting off a torn tail). A damaged
    /// block is skipped by searching for the next block marker, so one bad
    /// sector does not hide everything after it.
    /// </summary>
    public static int ScanBlocks(ReadOnlySpan<byte> data, BlockAction? block, out bool damaged) {
      damaged = false;
      int position = FileHeaderSize;
      int goodEnd = FileHeaderSize;
      while (position + BlockHeaderSize <= data.Length) {
        if (BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(position)) != BlockMagic) {
          damaged = true;
          position = FindMarker(data, position + 1);
          continue;
        }
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(position + 4));
        uint crc = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(position + 8));
        int payloadStart = position + BlockHeaderSize;
        if (length > MaxPayload || payloadStart + (long)length > data.Length ||
          Crc32(data.Slice(payloadStart, (int)length)) != crc) {
          damaged = true;
          position = FindMarker(data, position + 1);
          continue;
        }
        block?.Invoke(data.Slice(payloadStart, (int)length));
        position = payloadStart + (int)length;
        goodEnd = position;
      }
      // A few bytes left over: the start of a block that was never finished.
      if (position < data.Length)
        damaged = true;
      return goodEnd;
    }

    public delegate void BlockAction(ReadOnlySpan<byte> payload);

    private static int FindMarker(ReadOnlySpan<byte> data, int from) {
      ReadOnlySpan<byte> marker = stackalloc byte[] { 0x48, 0x42, 0x4C, 0x4B };
      if (from >= data.Length)
        return data.Length;
      int found = data.Slice(from).IndexOf(marker);
      return found < 0 ? data.Length : from + found;
    }

    // ---- payloads -----------------------------------------------------------------

    /// <summary>
    /// Decodes a payload, calling <paramref name="point"/> for every record of
    /// a series that <paramref name="wanted"/> accepts. Throws
    /// <see cref="FormatException"/> for a payload that does not parse.
    /// </summary>
    public static void DecodePayload(ReadOnlySpan<byte> payload, HistoryTier tier, Func<int, bool>? wanted,
      Action<int, HistoryPoint> point) {
      int position = 0;
      long baseSecond = (long)ReadVarint(payload, ref position);
      ulong groups = ReadVarint(payload, ref position);
      if (groups > 100000)
        throw new FormatException("Too many groups.");
      for (ulong g = 0; g < groups; g++) {
        int series = (int)ReadVarint(payload, ref position);
        if (position >= payload.Length)
          throw new FormatException("Truncated group.");
        int decimals = payload[position++];
        if (decimals > MaxDecimals)
          throw new FormatException("Bad decimals.");
        double scale = Pow10(decimals);
        ulong count = ReadVarint(payload, ref position);
        if (count > (ulong)payload.Length)
          throw new FormatException("Bad count.");
        bool keep = wanted == null || wanted(series);
        long second = baseSecond;
        long fixedValue = 0;
        for (ulong i = 0; i < count; i++) {
          second += (long)ReadVarint(payload, ref position);
          float value = ReadValue(payload, ref position, ref fixedValue, scale);
          if (tier == HistoryTier.Raw) {
            if (keep && !float.IsNaN(value))
              point(series, new HistoryPoint(FromUnix(second), value, value, value, 1));
          } else {
            long below = Unzig(ReadVarint(payload, ref position));
            long above = Unzig(ReadVarint(payload, ref position));
            int readings = (int)Math.Min(int.MaxValue, ReadVarint(payload, ref position));
            if (keep && !float.IsNaN(value) && readings > 0) {
              float minimum = (float)(value - below / scale);
              float maximum = (float)(value + above / scale);
              point(series, new HistoryPoint(FromUnix(second), minimum, value, maximum, readings));
            }
          }
        }
      }
    }

    private static float ReadValue(ReadOnlySpan<byte> payload, ref int position, ref long fixedValue,
      double scale) {
      ulong code = ReadVarint(payload, ref position);
      if ((code & 1) == 0) {
        fixedValue += Unzig(code >> 1);
        return (float)(fixedValue / scale);
      }
      if (code == 1)
        return float.NaN;
      if (code == 3) {
        if (position + 4 > payload.Length)
          throw new FormatException("Truncated value.");
        float raw = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(position));
        position += 4;
        return raw;
      }
      throw new FormatException("Bad value code.");
    }

    public static ulong ReadVarint(ReadOnlySpan<byte> data, ref int position) {
      ulong result = 0;
      for (int shift = 0; shift < 64; shift += 7) {
        if (position >= data.Length)
          throw new FormatException("Truncated number.");
        byte b = data[position++];
        result |= (ulong)(b & 0x7F) << shift;
        if (b < 0x80)
          return result;
      }
      throw new FormatException("Number too long.");
    }

    public static long Unzig(ulong value) {
      return (long)(value >> 1) ^ -(long)(value & 1);
    }

    public static ulong Zig(long value) {
      return (ulong)((value << 1) ^ (value >> 63));
    }

    public static double Pow10(int decimals) {
      double scale = 1;
      for (int i = 0; i < decimals; i++)
        scale *= 10;
      return scale;
    }

    public static int ClampDecimals(int decimals) {
      return Math.Max(0, Math.Min(MaxDecimals, decimals));
    }

    // ---- time ---------------------------------------------------------------------

    public static long ToUnix(DateTime utc) {
      return (utc.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerSecond;
    }

    public static DateTime FromUnix(long second) {
      long ticks = DateTime.UnixEpoch.Ticks + second * TimeSpan.TicksPerSecond;
      if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)
        throw new FormatException("Time out of range.");
      return new DateTime(ticks, DateTimeKind.Utc);
    }

    /// <summary>The length of one slice of a tier, in seconds (raw: 0).</summary>
    public static int SliceSeconds(HistoryTier tier) {
      return tier == HistoryTier.Minute ? 60 : tier == HistoryTier.Quarter ? 900 : 0;
    }

    // ---- encoding -----------------------------------------------------------------

    /// <summary>
    /// Builds one block (header and payload) in a reused buffer. Call
    /// <see cref="Begin"/>, then for each series <see cref="BeginGroup"/> and
    /// its records in time order, then <see cref="Finish"/>.
    /// </summary>
    internal sealed class BlockBuilder {

      private byte[] buffer = new byte[4096];
      private int length;
      private int groupCountPosition;
      private int groups;
      private int recordCountPosition;
      private int records;
      private long baseSecond;
      private long previousSecond;
      private long previousFixed;
      private double scale = 1;
      private int decimals;
      private bool inGroup;

      public byte[] Buffer { get { return buffer; } }
      public int Length { get { return length; } }
      public int GroupCount { get { return groups; } }

      public void Begin(long baseSecond) {
        length = BlockHeaderSize;
        this.baseSecond = baseSecond;
        groups = 0;
        inGroup = false;
        WriteVarint((ulong)Math.Max(0, baseSecond));
        // A fixed five-byte slot for the group count, patched in Finish.
        groupCountPosition = length;
        Reserve(5);
        length += 5;
      }

      public void BeginGroup(int series, int decimals) {
        EndGroup();
        this.decimals = ClampDecimals(decimals);
        scale = Pow10(this.decimals);
        WriteVarint((ulong)series);
        Reserve(1);
        buffer[length++] = (byte)this.decimals;
        recordCountPosition = length;
        Reserve(5);
        length += 5;
        records = 0;
        previousSecond = baseSecond;
        previousFixed = 0;
        inGroup = true;
        groups++;
      }

      public void AddRaw(long second, float value) {
        WriteTime(second);
        WriteValue(value);
        records++;
      }

      public void AddSlice(long second, float minimum, float average, float maximum, int count) {
        WriteTime(second);
        long avgFixed = WriteValue(average);
        bool finite = float.IsFinite(average) && Math.Abs(average * scale) <= FixedLimit;
        long minFixed = finite && float.IsFinite(minimum) ? (long)Math.Round(minimum * scale) : avgFixed;
        long maxFixed = finite && float.IsFinite(maximum) ? (long)Math.Round(maximum * scale) : avgFixed;
        WriteVarint(Zig(finite ? avgFixed - minFixed : 0));
        WriteVarint(Zig(finite ? maxFixed - avgFixed : 0));
        WriteVarint((ulong)Math.Max(0, count));
        records++;
      }

      private void WriteTime(long second) {
        long delta = Math.Max(0, second - previousSecond);
        WriteVarint((ulong)delta);
        previousSecond += delta;
      }

      /// <summary>Writes a value code; returns the fixed-point value it stands for.</summary>
      private long WriteValue(float value) {
        if (float.IsNaN(value)) {
          WriteVarint(1);
          return previousFixed;
        }
        double scaled = value * scale;
        if (double.IsInfinity(scaled) || Math.Abs(scaled) > FixedLimit) {
          WriteVarint(3);
          Reserve(4);
          BinaryPrimitives.WriteSingleLittleEndian(new Span<byte>(buffer, length, 4), value);
          length += 4;
          return previousFixed;
        }
        long fixedValue = (long)Math.Round(scaled);
        WriteVarint(Zig(fixedValue - previousFixed) << 1);
        previousFixed = fixedValue;
        return fixedValue;
      }

      private void EndGroup() {
        if (!inGroup)
          return;
        WritePadded(recordCountPosition, (ulong)records);
        inGroup = false;
      }

      /// <summary>Closes the payload and fills in the block header.</summary>
      public void Finish() {
        EndGroup();
        WritePadded(groupCountPosition, (ulong)groups);
        int payload = length - BlockHeaderSize;
        Span<byte> header = new Span<byte>(buffer, 0, BlockHeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(header, BlockMagic);
        BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(4), (uint)payload);
        BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(8),
          Crc32(new ReadOnlySpan<byte>(buffer, BlockHeaderSize, payload)));
      }

      /// <summary>A five-byte varint (continuation bits padded), so a count can be patched in place.</summary>
      private void WritePadded(int position, ulong value) {
        for (int i = 0; i < 4; i++) {
          buffer[position + i] = (byte)((value & 0x7F) | 0x80);
          value >>= 7;
        }
        buffer[position + 4] = (byte)(value & 0x7F);
      }

      private void WriteVarint(ulong value) {
        Reserve(10);
        while (value >= 0x80) {
          buffer[length++] = (byte)(value | 0x80);
          value >>= 7;
        }
        buffer[length++] = (byte)value;
      }

      private void Reserve(int bytes) {
        if (length + bytes > buffer.Length)
          Array.Resize(ref buffer, Math.Max(buffer.Length * 2, length + bytes));
      }
    }

    /// <summary>Points of one series in time order, with the pieces of the same slice merged.</summary>
    public static void SortAndMerge(List<HistoryPoint> points) {
      bool sorted = true;
      for (int i = 1; i < points.Count && sorted; i++)
        sorted = points[i - 1].TimeUtc <= points[i].TimeUtc;
      if (!sorted)
        points.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));
      int write = 0;
      for (int read = 0; read < points.Count; read++) {
        if (write > 0 && points[write - 1].TimeUtc == points[read].TimeUtc)
          points[write - 1] = HistoryPoint.Merge(points[write - 1], points[read]);
        else
          points[write++] = points[read];
      }
      if (write < points.Count)
        points.RemoveRange(write, points.Count - write);
    }
  }
}
