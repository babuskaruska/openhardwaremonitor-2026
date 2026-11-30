/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using OpenHardwareMonitor.Hardware.Remote;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The QR encoder against published vectors (Reed-Solomon, format and
  /// version bits, capacities) and against an independent decoder written
  /// from the standard's tables: every symbol is read back, its error
  /// correction checked block by block, and its bytes compared.
  /// </summary>
  public class QrCodeTests {

    // ---- known vectors ---------------------------------------------------------------

    [Fact]
    public void ReedSolomonMatchesThePublishedHelloWorldExample() {
      // "HELLO WORLD", version 1-M (alphanumeric): the data codewords and
      // their ten error correction codewords as published in tutorials of
      // the standard.
      byte[] data = { 32, 91, 11, 120, 209, 114, 220, 77, 67, 64, 236, 17, 236, 17, 236, 17 };
      byte[] expected = { 196, 35, 39, 119, 235, 215, 231, 226, 93, 23 };
      Assert.Equal(expected, ReedSolomon.Remainder(data, ReedSolomon.Generator(10)));
    }

    [Theory]
    [InlineData(0, "101010000010010")]
    [InlineData(1, "101000100100101")]
    [InlineData(2, "101111001111100")]
    [InlineData(3, "101101101001011")]
    [InlineData(4, "100010111111001")]
    [InlineData(5, "100000011001110")]
    [InlineData(6, "100111110010111")]
    [InlineData(7, "100101010100000")]
    public void FormatBitsOfLevelMMatchTheStandardTable(int mask, string bits) {
      Assert.Equal(Convert.ToInt32(bits, 2), QrCode.FormatBits(mask));
    }

    [Theory]
    [InlineData(7, 0x07C94)]
    [InlineData(8, 0x085BC)]
    [InlineData(9, 0x09A99)]
    [InlineData(10, 0x0A4D3)]
    public void VersionBitsMatchTheStandardTable(int version, int bits) {
      Assert.Equal(bits, QrCode.VersionBits(version));
    }

    [Fact]
    public void ByteCapacitiesAtLevelMMatchTheStandard() {
      int[] expected = { 14, 26, 42, 62, 84, 106, 122, 152, 180, 213 };
      for (int version = 1; version <= 10; version++)
        Assert.Equal(expected[version - 1], QrCode.Capacity(version));
    }

    [Fact]
    public void AlignmentPatternsMatchTheStandardTable() {
      int[][] expected = {
        new int[0], new[] { 6, 18 }, new[] { 6, 22 }, new[] { 6, 26 }, new[] { 6, 30 }, new[] { 6, 34 },
        new[] { 6, 22, 38 }, new[] { 6, 24, 42 }, new[] { 6, 26, 46 }, new[] { 6, 28, 50 }
      };
      for (int version = 1; version <= 10; version++)
        Assert.Equal(expected[version - 1], QrCode.AlignmentPositions(version));
    }

    [Fact]
    public void ShortTextUsesVersionOne() {
      QrCode qr = QrCode.Encode("OHM Bench");
      Assert.Equal(1, qr.Version);
      Assert.Equal(21, qr.Size);
    }

    [Fact]
    public void APairingLinkFitsComfortably() {
      string link = PairingLink.Format("192.168.100.200", 8085, new string('a', 32));
      QrCode qr = QrCode.Encode(link);
      Assert.True(qr.Version <= 5, "version " + qr.Version);   // 67 bytes: version 5
      Assert.Equal(Encoding.UTF8.GetBytes(link), QrDecoder.Decode(qr));
    }

    [Fact]
    public void TooMuchDataIsRefused() {
      Assert.Throws<ArgumentException>(() => QrCode.Encode(new byte[214]));
      QrCode.Encode(new byte[213]);   // the most version 10 holds
    }

    // ---- round trips through the decoder ------------------------------------------------

    public static IEnumerable<object[]> Lengths() {
      // Each version's exact capacity, one byte over the previous one, and empty.
      int[] capacities = { 14, 26, 42, 62, 84, 106, 122, 152, 180, 213 };
      yield return new object[] { 0 };
      foreach (int capacity in capacities) {
        yield return new object[] { capacity };
        if (capacity < 213)
          yield return new object[] { capacity + 1 };
      }
    }

    [Theory]
    [MemberData(nameof(Lengths))]
    public void EveryVersionDecodesToTheSameBytes(int length) {
      Random random = new Random(length * 7919);
      byte[] data = new byte[length];
      random.NextBytes(data);
      QrCode qr = QrCode.Encode(data);
      Assert.Equal(data, QrDecoder.Decode(qr));
    }

    [Fact]
    public void EveryMaskDecodes() {
      byte[] data = Encoding.UTF8.GetBytes("http://[fe80::1]:8085/?token=0123456789abcdef0123456789abcdef");
      for (int mask = 0; mask < 8; mask++) {
        QrCode qr = QrCode.Encode(data, mask);
        Assert.Equal(mask, qr.Mask);
        Assert.Equal(data, QrDecoder.Decode(qr));
      }
    }

    [Fact]
    public void FunctionPatternsAreInPlace() {
      QrCode qr = QrCode.Encode(new byte[150]);   // version 8: alignment and version blocks
      Assert.Equal(8, qr.Version);
      int n = qr.Size;
      // Finder corners dark, separators light.
      foreach ((int x, int y) in new[] { (0, 0), (n - 1, 0), (0, n - 1), (6, 6), (n - 7, 6), (6, n - 7) })
        Assert.True(qr[x, y]);
      Assert.False(qr[7, 7]);
      Assert.False(qr[n - 8, 7]);
      Assert.False(qr[7, n - 8]);
      // Timing patterns alternate.
      for (int i = 8; i < n - 8; i++) {
        Assert.Equal(i % 2 == 0, qr[i, 6]);
        Assert.Equal(i % 2 == 0, qr[6, i]);
      }
      // The dark module.
      Assert.True(qr[8, n - 8]);
      // Outside the symbol reads light (the quiet zone).
      Assert.False(qr[-1, 0]);
      Assert.False(qr[n, n]);
    }
  }

  /// <summary>
  /// A minimal decoder for clean symbols, written from the standard's
  /// tables rather than from the encoder: format bits (both copies, BCH
  /// checked), function pattern map, zigzag read, unmasking,
  /// de-interleaving, Reed-Solomon syndromes, byte-mode payload.
  /// </summary>
  internal static class QrDecoder {

    // Level M per version: error correction codewords per block, and
    // (number of blocks, data codewords per block) groups.
    private static readonly (int Ecc, (int Count, int Data)[] Groups)[] Blocks = {
      (10, new[] { (1, 16) }), (16, new[] { (1, 28) }), (26, new[] { (1, 44) }), (18, new[] { (2, 32) }),
      (24, new[] { (2, 43) }), (16, new[] { (4, 27) }), (18, new[] { (4, 31) }),
      (22, new[] { (2, 38), (2, 39) }), (22, new[] { (3, 36), (2, 37) }), (26, new[] { (4, 43), (1, 44) })
    };

    private static readonly int[][] Alignment = {
      new int[0], new[] { 6, 18 }, new[] { 6, 22 }, new[] { 6, 26 }, new[] { 6, 30 }, new[] { 6, 34 },
      new[] { 6, 22, 38 }, new[] { 6, 24, 42 }, new[] { 6, 26, 46 }, new[] { 6, 28, 50 }
    };

    public static byte[] Decode(QrCode qr) {
      int n = qr.Size;
      Assert.Equal(0, (n - 17) % 4);
      int version = (n - 17) / 4;

      // Format information, both copies.
      int first = 0, second = 0;
      for (int i = 0; i <= 5; i++)
        first |= Bit(qr[8, i]) << i;
      first |= Bit(qr[8, 7]) << 6;
      first |= Bit(qr[8, 8]) << 7;
      first |= Bit(qr[7, 8]) << 8;
      for (int i = 9; i < 15; i++)
        first |= Bit(qr[14 - i, 8]) << i;
      for (int i = 0; i < 8; i++)
        second |= Bit(qr[n - 1 - i, 8]) << i;
      for (int i = 8; i < 15; i++)
        second |= Bit(qr[8, n - 15 + i]) << i;
      Assert.Equal(first, second);
      int format = first ^ 0x5412;
      int data5 = format >> 10;
      int rem = data5;
      for (int i = 0; i < 10; i++)
        rem = (rem << 1) ^ ((rem >> 9) * 0x537);
      Assert.Equal(format & 0x3FF, rem & 0x3FF);
      Assert.Equal(0, data5 >> 3);   // level M
      int mask = data5 & 7;
      Assert.True(qr[8, n - 8]);

      bool[,] function = FunctionMap(version, n);

      // Zigzag read, unmasked.
      List<int> bits = new List<int>();
      for (int right = n - 1; right >= 1; right -= 2) {
        if (right == 6)
          right = 5;
        // Column pairs from the right, skipping the timing column; the
        // first pair goes up, the next down, and so on.
        int pair = right > 6 ? (n - 1 - right) / 2 : (n - 2 - right) / 2;
        bool upward = pair % 2 == 0;
        for (int v = 0; v < n; v++) {
          int y = upward ? n - 1 - v : v;
          for (int j = 0; j < 2; j++) {
            int x = right - j;
            if (function[y, x])
              continue;
            bool dark = qr[x, y] ^ Masked(mask, x, y);
            bits.Add(dark ? 1 : 0);
          }
        }
      }
      (int ecc, (int Count, int Data)[] groups) = Blocks[version - 1];
      int blockCount = groups.Sum(g => g.Count);
      int dataTotal = groups.Sum(g => g.Count * g.Data);
      int total = dataTotal + ecc * blockCount;
      Assert.True(bits.Count >= total * 8);
      Assert.True(bits.Count - total * 8 < 8);   // remainder bits only
      byte[] codewords = new byte[total];
      for (int i = 0; i < total * 8; i++)
        codewords[i / 8] |= (byte)(bits[i] << (7 - i % 8));

      // De-interleave.
      List<int> dataLengths = new List<int>();
      foreach ((int count, int blockLength) in groups)
        for (int i = 0; i < count; i++)
          dataLengths.Add(blockLength);
      List<byte>[] blocks = dataLengths.Select(_ => new List<byte>()).ToArray();
      int k = 0;
      for (int i = 0; i < dataLengths.Max(); i++)
        for (int b = 0; b < blockCount; b++)
          if (i < dataLengths[b])
            blocks[b].Add(codewords[k++]);
      for (int i = 0; i < ecc; i++)
        for (int b = 0; b < blockCount; b++)
          blocks[b].Add(codewords[k++]);
      Assert.Equal(total, k);

      // Every block is a codeword: all syndromes are zero.
      foreach (List<byte> block in blocks)
        for (int i = 0; i < ecc; i++)
          Assert.Equal(0, Evaluate(block, Gf.Exp[i]));

      List<byte> data = new List<byte>();
      for (int b = 0; b < blockCount; b++)
        data.AddRange(blocks[b].Take(dataLengths[b]));

      // Byte mode payload.
      int position = 0;
      int Read(int count) {
        int value = 0;
        for (int i = 0; i < count; i++, position++)
          value = value << 1 | (data[position / 8] >> (7 - position % 8) & 1);
        return value;
      }
      Assert.Equal(0x4, Read(4));
      int length = Read(version < 10 ? 8 : 16);
      byte[] result = new byte[length];
      for (int i = 0; i < length; i++)
        result[i] = (byte)Read(8);
      // Padding after the terminator alternates 0xEC and 0x11.
      int padStart = (position + 4 + 7) / 8;
      for (int i = padStart, p = 0; i < data.Count; i++, p++)
        Assert.Equal(p % 2 == 0 ? 0xEC : 0x11, data[i]);
      return result;
    }

    private static int Bit(bool value) {
      return value ? 1 : 0;
    }

    private static bool Masked(int mask, int x, int y) {
      // i = row, j = column, as the standard writes them.
      int i = y, j = x;
      switch (mask) {
        case 0: return (i + j) % 2 == 0;
        case 1: return i % 2 == 0;
        case 2: return j % 3 == 0;
        case 3: return (i + j) % 3 == 0;
        case 4: return (i / 2 + j / 3) % 2 == 0;
        case 5: return (i * j) % 2 + (i * j) % 3 == 0;
        case 6: return ((i * j) % 2 + (i * j) % 3) % 2 == 0;
        default: return ((i * j) % 3 + (i + j) % 2) % 2 == 0;
      }
    }

    private static bool[,] FunctionMap(int version, int n) {
      bool[,] map = new bool[n, n];
      void Fill(int x0, int y0, int w, int h) {
        for (int y = y0; y < y0 + h; y++)
          for (int x = x0; x < x0 + w; x++)
            map[y, x] = true;
      }
      // Finders with separators and format areas.
      Fill(0, 0, 9, 9);
      Fill(n - 8, 0, 8, 9);
      Fill(0, n - 8, 9, 8);
      // Timing.
      Fill(6, 0, 1, n);
      Fill(0, 6, n, 1);
      int[] align = Alignment[version - 1];
      foreach (int cx in align)
        foreach (int cy in align) {
          bool underFinder = (cx == 6 && cy == 6) || (cx == 6 && cy == align[^1]) || (cx == align[^1] && cy == 6);
          if (!underFinder)
            Fill(cx - 2, cy - 2, 5, 5);
        }
      if (version >= 7) {
        Fill(n - 11, 0, 3, 6);
        Fill(0, n - 11, 6, 3);
      }
      return map;
    }

    /// <summary>The block as a polynomial (first codeword highest) at x.</summary>
    private static int Evaluate(List<byte> block, int x) {
      int result = 0;
      foreach (byte b in block)
        result = Gf.Multiply(result, x) ^ b;
      return result;
    }

    private static class Gf {
      public static readonly int[] Exp = new int[512];
      private static readonly int[] Log = new int[256];

      static Gf() {
        int value = 1;
        for (int i = 0; i < 255; i++) {
          Exp[i] = value;
          Log[value] = i;
          value <<= 1;
          if (value >= 256)
            value ^= 0x11D;
        }
        for (int i = 255; i < 512; i++)
          Exp[i] = Exp[i - 255];
      }

      public static int Multiply(int a, int b) {
        return a == 0 || b == 0 ? 0 : Exp[Log[a] + Log[b]];
      }
    }
  }
}
