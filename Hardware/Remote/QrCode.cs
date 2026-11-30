/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Text;

namespace OpenHardwareMonitor.Hardware.Remote {

  /// <summary>
  /// A small QR code encoder (ISO/IEC 18004) for the pairing link: byte mode,
  /// error correction level M, versions 1 to 10 (up to 213 bytes). Enough for
  /// "http://address:port/?token=..." and no package to download.
  ///
  /// The steps follow the standard: data bits with mode and length, padding,
  /// Reed-Solomon blocks interleaved, function patterns, the zigzag
  /// placement, the mask with the lowest penalty, format and version bits.
  /// </summary>
  public sealed class QrCode {

    /// <summary>The largest version this encoder makes.</summary>
    public const int MaxVersion = 10;

    // Level M, versions 1-10: error correction codewords per block, and blocks.
    private static readonly int[] EccPerBlock = { 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 };
    private static readonly int[] BlockCount = { 1, 1, 1, 2, 2, 4, 4, 4, 5, 5 };

    // Format bits of level M (L = 01, M = 00, Q = 11, H = 10).
    private const int LevelMBits = 0;

    private readonly bool[,] modules;    // [y, x], true = dark
    private readonly bool[,] isFunction;

    private QrCode(int version) {
      Version = version;
      Size = version * 4 + 17;
      modules = new bool[Size, Size];
      isFunction = new bool[Size, Size];
    }

    /// <summary>1 to 10.</summary>
    public int Version { get; }

    /// <summary>Modules per side, without the quiet zone (21 for version 1).</summary>
    public int Size { get; }

    /// <summary>The mask pattern chosen, 0 to 7.</summary>
    public int Mask { get; private set; }

    /// <summary>Whether the module at column x, row y is dark.</summary>
    public bool this[int x, int y] {
      get { return x >= 0 && y >= 0 && x < Size && y < Size && modules[y, x]; }
    }

    /// <summary>The bytes a version holds at level M in byte mode.</summary>
    public static int Capacity(int version) {
      if (version < 1 || version > MaxVersion)
        throw new ArgumentOutOfRangeException(nameof(version));
      int lengthBits = version < 10 ? 8 : 16;
      return (DataCodewords(version) * 8 - 4 - lengthBits) / 8;
    }

    /// <summary>Encodes text as UTF-8.</summary>
    public static QrCode Encode(string text) {
      return Encode(Encoding.UTF8.GetBytes(text ?? ""));
    }

    /// <summary>
    /// Encodes bytes in the smallest version that holds them.
    /// </summary>
    /// <exception cref="ArgumentException">More than version 10 holds.</exception>
    public static QrCode Encode(byte[] data, int forceMask = -1) {
      if (data == null)
        throw new ArgumentNullException(nameof(data));
      int version = 1;
      while (version <= MaxVersion && Capacity(version) < data.Length)
        version++;
      if (version > MaxVersion)
        throw new ArgumentException("Too long for a version " + MaxVersion + " QR code (" +
          Capacity(MaxVersion) + " bytes at most).", nameof(data));

      byte[] codewords = AddEccAndInterleave(DataCodewordsFor(data, version), version);
      QrCode qr = new QrCode(version);
      qr.DrawFunctionPatterns();
      qr.DrawCodewords(codewords);

      int mask = forceMask;
      if (mask < 0 || mask > 7) {
        int best = int.MaxValue;
        for (int candidate = 0; candidate < 8; candidate++) {
          qr.ApplyMask(candidate);
          qr.DrawFormatBits(candidate);
          int penalty = qr.Penalty();
          if (penalty < best) {
            best = penalty;
            mask = candidate;
          }
          qr.ApplyMask(candidate);   // XOR again undoes it
        }
      }
      qr.ApplyMask(mask);
      qr.DrawFormatBits(mask);
      qr.Mask = mask;
      return qr;
    }

    // ---- data -------------------------------------------------------------------

    /// <summary>Total codewords of a version (data and error correction).</summary>
    internal static int RawCodewords(int version) {
      int result = (16 * version + 128) * version + 64;
      if (version >= 2) {
        int align = version / 7 + 2;
        result -= (25 * align - 10) * align - 55;
        if (version >= 7)
          result -= 36;
      }
      return result / 8;
    }

    internal static int DataCodewords(int version) {
      return RawCodewords(version) - EccPerBlock[version - 1] * BlockCount[version - 1];
    }

    /// <summary>Mode, length, data, terminator and pad bytes: the data codewords.</summary>
    internal static byte[] DataCodewordsFor(byte[] data, int version) {
      int capacityBits = DataCodewords(version) * 8;
      List<bool> bits = new List<bool>(capacityBits);
      AppendBits(bits, 0x4, 4);                                  // byte mode
      AppendBits(bits, data.Length, version < 10 ? 8 : 16);
      foreach (byte b in data)
        AppendBits(bits, b, 8);
      AppendBits(bits, 0, Math.Min(4, capacityBits - bits.Count));   // terminator
      AppendBits(bits, 0, (8 - bits.Count % 8) % 8);
      for (int pad = 0xEC; bits.Count < capacityBits; pad ^= 0xEC ^ 0x11)
        AppendBits(bits, pad, 8);

      byte[] result = new byte[bits.Count / 8];
      for (int i = 0; i < bits.Count; i++)
        if (bits[i])
          result[i >> 3] |= (byte)(0x80 >> (i & 7));
      return result;
    }

    private static void AppendBits(List<bool> bits, int value, int length) {
      for (int i = length - 1; i >= 0; i--)
        bits.Add(((value >> i) & 1) != 0);
    }

    /// <summary>Splits into blocks, adds Reed-Solomon codewords and interleaves.</summary>
    internal static byte[] AddEccAndInterleave(byte[] data, int version) {
      int blocks = BlockCount[version - 1];
      int eccLength = EccPerBlock[version - 1];
      int raw = RawCodewords(version);
      int shortBlocks = blocks - raw % blocks;
      int shortLength = raw / blocks;
      byte[] divisor = ReedSolomon.Generator(eccLength);

      List<byte[]> list = new List<byte[]>();
      int k = 0;
      for (int i = 0; i < blocks; i++) {
        int length = shortLength - eccLength + (i < shortBlocks ? 0 : 1);
        byte[] block = new byte[shortLength + 1];
        Array.Copy(data, k, block, 0, length);
        k += length;
        byte[] ecc = ReedSolomon.Remainder(block.AsSpan(0, length), divisor);
        // A short block has one data codeword less; its slot stays empty.
        Array.Copy(ecc, 0, block, shortLength + 1 - eccLength, eccLength);
        list.Add(block);
      }

      byte[] result = new byte[raw];
      int n = 0;
      for (int i = 0; i < shortLength + 1; i++)
        for (int j = 0; j < blocks; j++)
          if (i != shortLength - eccLength || j >= shortBlocks)
            result[n++] = list[j][i];
      return result;
    }

    // ---- function patterns -------------------------------------------------------

    private void SetFunction(int x, int y, bool dark) {
      modules[y, x] = dark;
      isFunction[y, x] = true;
    }

    /// <summary>Alignment pattern centres of a version, such as 6, 22, 38 for version 7.</summary>
    internal static int[] AlignmentPositions(int version) {
      if (version == 1)
        return Array.Empty<int>();
      int count = version / 7 + 2;
      int step = (version * 4 + count * 2 + 1) / (count * 2 - 2) * 2;
      int[] result = new int[count];
      result[0] = 6;
      for (int i = count - 1, pos = version * 4 + 10; i >= 1; i--, pos -= step)
        result[i] = pos;
      return result;
    }

    private void DrawFunctionPatterns() {
      for (int i = 0; i < Size; i++) {
        SetFunction(6, i, i % 2 == 0);
        SetFunction(i, 6, i % 2 == 0);
      }
      DrawFinder(3, 3);
      DrawFinder(Size - 4, 3);
      DrawFinder(3, Size - 4);

      int[] align = AlignmentPositions(Version);
      int last = align.Length - 1;
      for (int i = 0; i < align.Length; i++)
        for (int j = 0; j < align.Length; j++) {
          if ((i == 0 && j == 0) || (i == 0 && j == last) || (i == last && j == 0))
            continue;   // under a finder pattern
          for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++)
              SetFunction(align[i] + dx, align[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }

      DrawFormatBits(0);   // reserves the area; drawn again with the mask
      DrawVersionBits();
    }

    private void DrawFinder(int cx, int cy) {
      for (int dy = -4; dy <= 4; dy++)
        for (int dx = -4; dx <= 4; dx++) {
          int x = cx + dx, y = cy + dy;
          if (x < 0 || y < 0 || x >= Size || y >= Size)
            continue;
          int distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
          SetFunction(x, y, distance != 2 && distance != 4);
        }
    }

    /// <summary>The 15 format bits of level M and a mask, BCH-protected and XOR-masked.</summary>
    internal static int FormatBits(int mask) {
      int data = LevelMBits << 3 | mask;
      int rem = data;
      for (int i = 0; i < 10; i++)
        rem = (rem << 1) ^ ((rem >> 9) * 0x537);
      return (data << 10 | rem) ^ 0x5412;
    }

    /// <summary>The 18 version bits (versions 7 and up).</summary>
    internal static int VersionBits(int version) {
      int rem = version;
      for (int i = 0; i < 12; i++)
        rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
      return version << 12 | rem;
    }

    private void DrawFormatBits(int mask) {
      int bits = FormatBits(mask);
      for (int i = 0; i <= 5; i++)
        SetFunction(8, i, Bit(bits, i));
      SetFunction(8, 7, Bit(bits, 6));
      SetFunction(8, 8, Bit(bits, 7));
      SetFunction(7, 8, Bit(bits, 8));
      for (int i = 9; i < 15; i++)
        SetFunction(14 - i, 8, Bit(bits, i));

      for (int i = 0; i < 8; i++)
        SetFunction(Size - 1 - i, 8, Bit(bits, i));
      for (int i = 8; i < 15; i++)
        SetFunction(8, Size - 15 + i, Bit(bits, i));
      SetFunction(8, Size - 8, true);   // the dark module
    }

    private void DrawVersionBits() {
      if (Version < 7)
        return;
      int bits = VersionBits(Version);
      for (int i = 0; i < 18; i++) {
        bool bit = Bit(bits, i);
        int a = Size - 11 + i % 3, b = i / 3;
        SetFunction(a, b, bit);
        SetFunction(b, a, bit);
      }
    }

    private static bool Bit(int value, int index) {
      return ((value >> index) & 1) != 0;
    }

    // ---- data placement and masks ------------------------------------------------------

    private void DrawCodewords(byte[] data) {
      int i = 0;
      for (int right = Size - 1; right >= 1; right -= 2) {
        if (right == 6)
          right = 5;   // skip the vertical timing pattern
        for (int vertical = 0; vertical < Size; vertical++)
          for (int j = 0; j < 2; j++) {
            int x = right - j;
            bool upward = ((right + 1) & 2) == 0;
            int y = upward ? Size - 1 - vertical : vertical;
            if (!isFunction[y, x] && i < data.Length * 8) {
              modules[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
              i++;
            }
            // Remainder bits stay light.
          }
      }
    }

    /// <summary>Whether mask pattern m inverts the module at x, y.</summary>
    internal static bool MaskBit(int mask, int x, int y) {
      switch (mask) {
        case 0: return (x + y) % 2 == 0;
        case 1: return y % 2 == 0;
        case 2: return x % 3 == 0;
        case 3: return (x + y) % 3 == 0;
        case 4: return (x / 3 + y / 2) % 2 == 0;
        case 5: return x * y % 2 + x * y % 3 == 0;
        case 6: return (x * y % 2 + x * y % 3) % 2 == 0;
        case 7: return ((x + y) % 2 + x * y % 3) % 2 == 0;
        default: throw new ArgumentOutOfRangeException(nameof(mask));
      }
    }

    private void ApplyMask(int mask) {
      for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
          if (!isFunction[y, x] && MaskBit(mask, x, y))
            modules[y, x] = !modules[y, x];
    }

    /// <summary>The standard's four penalty rules; the lowest score wins.</summary>
    private int Penalty() {
      int result = 0;
      // 1: runs of five or more in a row or column.
      for (int pass = 0; pass < 2; pass++)
        for (int a = 0; a < Size; a++) {
          int run = 1;
          for (int b = 1; b < Size; b++) {
            bool same = pass == 0 ? modules[a, b] == modules[a, b - 1] : modules[b, a] == modules[b - 1, a];
            if (same) {
              run++;
            } else {
              if (run >= 5)
                result += 3 + run - 5;
              run = 1;
            }
          }
          if (run >= 5)
            result += 3 + run - 5;
        }
      // 2: 2x2 blocks of one colour.
      for (int y = 0; y < Size - 1; y++)
        for (int x = 0; x < Size - 1; x++) {
          bool c = modules[y, x];
          if (c == modules[y, x + 1] && c == modules[y + 1, x] && c == modules[y + 1, x + 1])
            result += 3;
        }
      // 3: finder-like 1:1:3:1:1 with four light modules on one side.
      for (int pass = 0; pass < 2; pass++)
        for (int a = 0; a < Size; a++)
          for (int b = 0; b + 10 < Size; b++) {
            if (Matches(pass, a, b, true) || Matches(pass, a, b, false))
              result += 40;
          }
      // 4: balance of dark and light.
      int dark = 0;
      foreach (bool m in modules)
        if (m)
          dark++;
      int total = Size * Size;
      int k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
      result += Math.Max(0, k) * 10;
      return result;
    }

    private static readonly bool[] FinderLike = {
      true, false, true, true, true, false, true, false, false, false, false };

    private bool Matches(int pass, int a, int b, bool forward) {
      for (int i = 0; i < 11; i++) {
        bool expected = forward ? FinderLike[i] : FinderLike[10 - i];
        bool actual = pass == 0 ? modules[a, b + i] : modules[b + i, a];
        if (actual != expected)
          return false;
      }
      return true;
    }
  }

  /// <summary>Reed-Solomon over GF(256) with the QR polynomial x^8+x^4+x^3+x^2+1.</summary>
  internal static class ReedSolomon {

    public static byte Multiply(int x, int y) {
      int z = 0;
      for (int i = 7; i >= 0; i--) {
        z = (z << 1) ^ ((z >> 7) * 0x11D);
        z ^= ((y >> i) & 1) * x;
      }
      return (byte)z;
    }

    /// <summary>The generator polynomial of a degree, highest term (implicit 1) left out.</summary>
    public static byte[] Generator(int degree) {
      byte[] result = new byte[degree];
      result[degree - 1] = 1;
      int root = 1;
      for (int i = 0; i < degree; i++) {
        for (int j = 0; j < degree; j++) {
          result[j] = Multiply(result[j], root);
          if (j + 1 < degree)
            result[j] ^= result[j + 1];
        }
        root = Multiply(root, 0x02);
      }
      return result;
    }

    public static byte[] Remainder(ReadOnlySpan<byte> data, byte[] divisor) {
      byte[] result = new byte[divisor.Length];
      foreach (byte b in data) {
        int factor = b ^ result[0];
        Array.Copy(result, 1, result, 0, result.Length - 1);
        result[result.Length - 1] = 0;
        for (int i = 0; i < result.Length; i++)
          result[i] ^= Multiply(divisor[i], factor);
      }
      return result;
    }
  }
}
