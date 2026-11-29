/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>The vector width the processor test runs with.</summary>
  internal enum CpuVectorPath {
    Scalar,
    Vector128,
    Vector256,
    Vector512
  }

  /// <summary>
  /// The processor test's work units. Each one computes a deterministic
  /// 64-bit result from a seed, so the same unit run on two cores must give
  /// the same bits; a different result is a computation error.
  ///
  /// <para>The floating-point units run pairs of fused multiply-adds that
  /// together come back to (almost) the starting value, so the numbers stay
  /// in range for any length and an error never fades away: x is first
  /// scaled down by about 1/M and then back up by M. After every pair the
  /// raw bits of each value are added into a running sum. Rounding is
  /// monotonic, so an error keeps its sign until it would vanish, and the
  /// sum of its effect never cancels.</para>
  ///
  /// <para>Every method is compiled fully optimized at once
  /// (AggressiveOptimization), so a unit runs the same machine code from the
  /// first call and the reference and the workers compute identically.</para>
  /// </summary>
  internal static class CpuKernels {

    /// <summary>Lane-level fused multiply-adds per Extreme unit (about 15 ms on a fast core with AVX2).</summary>
    internal const long ExtremeLaneFmasPerUnit = 1L << 29;
    /// <summary>Lane-level fused multiply-adds per Small unit.</summary>
    internal const long SmallLaneFmasPerUnit = 1L << 27;
    /// <summary>Medium: 8-byte words per thread working set (4 MiB).</summary>
    internal const int MediumWords = 1 << 19;
    /// <summary>Medium: dependent read-modify-write steps per unit and chain.</summary>
    internal const int MediumStepsPerChain = 1 << 19;
    internal const int MediumChains = 4;
    /// <summary>Small: (M, 1/M, A, B) quadruples in the table, 64 KiB with 128-bit lanes.</summary>
    internal const int SmallTableEntries = 1024;

    private const int Accumulators = 8;
    private const int Accumulators512 = 16;

    /// <summary>The widest path this processor supports.</summary>
    public static CpuVectorPath WidestPath {
      get {
        if (Avx512F.IsSupported)
          return CpuVectorPath.Vector512;
        if (Avx2.IsSupported && Fma.IsSupported)
          return CpuVectorPath.Vector256;
        if (Sse2.IsSupported || AdvSimd.IsSupported)
          return CpuVectorPath.Vector128;
        return CpuVectorPath.Scalar;
      }
    }

    /// <summary>True when 128-bit fused multiply-add is in hardware (FMA3 or NEON).</summary>
    public static bool HasFma128 => Fma.IsSupported || AdvSimd.Arm64.IsSupported;

    /// <summary>"AVX-512", "AVX2 + FMA3", "SSE2", "NEON"...</summary>
    public static string Describe(CpuVectorPath path) {
      switch (path) {
        case CpuVectorPath.Vector512: return "AVX-512";
        case CpuVectorPath.Vector256: return "AVX2 + FMA3";
        case CpuVectorPath.Vector128:
          if (AdvSimd.IsSupported) return "NEON";
          return Fma.IsSupported ? "SSE2 + FMA3" : "SSE2";
        default: return "scalar";
      }
    }

    public static int Lanes(CpuVectorPath path) {
      switch (path) {
        case CpuVectorPath.Vector512: return 8;
        case CpuVectorPath.Vector256: return 4;
        case CpuVectorPath.Vector128: return 2;
        default: return 1;
      }
    }

    /// <summary>Iterations of the accumulator loop that make one Extreme unit.</summary>
    public static int ExtremeIterations(CpuVectorPath path) {
      int accumulators = path == CpuVectorPath.Vector512 ? Accumulators512 : Accumulators;
      return (int)(ExtremeLaneFmasPerUnit / (2L * accumulators * Lanes(path)));
    }

    /// <summary>Floating-point operations in one Extreme unit (a fused multiply-add counts as two).</summary>
    public static double ExtremeFlops(CpuVectorPath path, int iterations) {
      int accumulators = path == CpuVectorPath.Vector512 ? Accumulators512 : Accumulators;
      return 4.0 * accumulators * Lanes(path) * iterations;
    }

    public static int SmallIterations => (int)(SmallLaneFmasPerUnit / (2L * Accumulators * 2));

    public static double SmallFlops(int iterations) => 4.0 * Accumulators * 2 * iterations;

    /// <summary>Bytes the Medium unit reads and writes (fill, steps, final fold).</summary>
    public static double MediumBytes(int steps) => 8.0 * MediumWords * 2 + 16.0 * steps * MediumChains;

    // ---- seeds ---------------------------------------------------------------

    internal static ulong SplitMix(ref ulong state) {
      ulong z = state += 0x9E3779B97F4A7C15UL;
      z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
      z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
      return z ^ (z >> 31);
    }

    /// <summary>A double in [low, low + width) with a full random mantissa.</summary>
    private static double Uniform(ref ulong state, double low, double width) {
      return low + width * ((SplitMix(ref state) >> 11) * (1.0 / (1UL << 53)));
    }

    /// <summary>The per-lane constants: M in [1, 1.5), its reciprocal, A in [0.25, 0.5) and B = -A/M.</summary>
    private static void Constants(ref ulong state, out double m, out double minv, out double a, out double b) {
      m = Uniform(ref state, 1.0, 0.5);
      minv = 1.0 / m;
      a = Uniform(ref state, 0.25, 0.25);
      b = -(a * minv);
    }

    private static ulong Fold(ulong h, ulong v) {
      h ^= v;
      h *= 0x9E3779B97F4A7C15UL;
      return h ^ (h >> 29);
    }

    // ---- Extreme -------------------------------------------------------------

    /// <summary>
    /// The Extreme unit on <paramref name="path"/>. <paramref name="flipAt"/>
    /// (tests only) flips bit <paramref name="flipBit"/> of the first value at
    /// that iteration, as a hardware error would.
    /// </summary>
    public static ulong RunExtreme(CpuVectorPath path, ulong seed, int iterations, int flipAt = -1, int flipBit = 0) {
      switch (path) {
        case CpuVectorPath.Vector512:
          return Extreme512(seed, iterations, flipAt, flipBit);
        case CpuVectorPath.Vector256:
          return Extreme256(seed, iterations, flipAt, flipBit);
        case CpuVectorPath.Vector128:
          return Extreme128(seed, iterations, flipAt, flipBit);
        default:
          return ExtremeScalar(seed, iterations, flipAt, flipBit);
      }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static ulong Extreme512(ulong seed, int iterations, int flipAt, int flipBit) {
      ulong s = seed;
      Span<double> m = stackalloc double[8], mi = stackalloc double[8], a = stackalloc double[8], b = stackalloc double[8];
      for (int l = 0; l < 8; l++)
        Constants(ref s, out m[l], out mi[l], out a[l], out b[l]);
      Vector512<double> vm = Vector512.Create((ReadOnlySpan<double>)m), vmi = Vector512.Create((ReadOnlySpan<double>)mi);
      Vector512<double> va = Vector512.Create((ReadOnlySpan<double>)a), vb = Vector512.Create((ReadOnlySpan<double>)b);
      Span<double> init = stackalloc double[8];
      Vector512<double>[] x = new Vector512<double>[Accumulators512];
      for (int k = 0; k < Accumulators512; k++) {
        for (int l = 0; l < 8; l++)
          init[l] = Uniform(ref s, 1.0, 1.0);
        x[k] = Vector512.Create((ReadOnlySpan<double>)init);
      }
      Vector512<double> x0 = x[0], x1 = x[1], x2 = x[2], x3 = x[3], x4 = x[4], x5 = x[5], x6 = x[6], x7 = x[7];
      Vector512<double> x8 = x[8], x9 = x[9], x10 = x[10], x11 = x[11], x12 = x[12], x13 = x[13], x14 = x[14], x15 = x[15];
      Vector512<ulong> h0 = Vector512<ulong>.Zero, h1 = Vector512<ulong>.Zero;
      Vector512<double> flip = Vector512.CreateScalar(1UL << flipBit).AsDouble();
      for (int i = 0; i < iterations; i++) {
        if (i == flipAt)
          x0 = (x0.AsUInt64() ^ flip.AsUInt64()).AsDouble();
        x0 = Avx512F.FusedMultiplyAdd(x0, vmi, vb); x1 = Avx512F.FusedMultiplyAdd(x1, vmi, vb);
        x2 = Avx512F.FusedMultiplyAdd(x2, vmi, vb); x3 = Avx512F.FusedMultiplyAdd(x3, vmi, vb);
        x4 = Avx512F.FusedMultiplyAdd(x4, vmi, vb); x5 = Avx512F.FusedMultiplyAdd(x5, vmi, vb);
        x6 = Avx512F.FusedMultiplyAdd(x6, vmi, vb); x7 = Avx512F.FusedMultiplyAdd(x7, vmi, vb);
        x8 = Avx512F.FusedMultiplyAdd(x8, vmi, vb); x9 = Avx512F.FusedMultiplyAdd(x9, vmi, vb);
        x10 = Avx512F.FusedMultiplyAdd(x10, vmi, vb); x11 = Avx512F.FusedMultiplyAdd(x11, vmi, vb);
        x12 = Avx512F.FusedMultiplyAdd(x12, vmi, vb); x13 = Avx512F.FusedMultiplyAdd(x13, vmi, vb);
        x14 = Avx512F.FusedMultiplyAdd(x14, vmi, vb); x15 = Avx512F.FusedMultiplyAdd(x15, vmi, vb);
        x0 = Avx512F.FusedMultiplyAdd(x0, vm, va); x1 = Avx512F.FusedMultiplyAdd(x1, vm, va);
        x2 = Avx512F.FusedMultiplyAdd(x2, vm, va); x3 = Avx512F.FusedMultiplyAdd(x3, vm, va);
        x4 = Avx512F.FusedMultiplyAdd(x4, vm, va); x5 = Avx512F.FusedMultiplyAdd(x5, vm, va);
        x6 = Avx512F.FusedMultiplyAdd(x6, vm, va); x7 = Avx512F.FusedMultiplyAdd(x7, vm, va);
        x8 = Avx512F.FusedMultiplyAdd(x8, vm, va); x9 = Avx512F.FusedMultiplyAdd(x9, vm, va);
        x10 = Avx512F.FusedMultiplyAdd(x10, vm, va); x11 = Avx512F.FusedMultiplyAdd(x11, vm, va);
        x12 = Avx512F.FusedMultiplyAdd(x12, vm, va); x13 = Avx512F.FusedMultiplyAdd(x13, vm, va);
        x14 = Avx512F.FusedMultiplyAdd(x14, vm, va); x15 = Avx512F.FusedMultiplyAdd(x15, vm, va);
        h0 += ((x0.AsUInt64() + x1.AsUInt64()) + (x2.AsUInt64() + x3.AsUInt64()))
          + ((x4.AsUInt64() + x5.AsUInt64()) + (x6.AsUInt64() + x7.AsUInt64()));
        h1 += ((x8.AsUInt64() + x9.AsUInt64()) + (x10.AsUInt64() + x11.AsUInt64()))
          + ((x12.AsUInt64() + x13.AsUInt64()) + (x14.AsUInt64() + x15.AsUInt64()));
      }
      ulong r = 0x243F6A8885A308D3UL;
      Vector512<double>[] final = { x0, x1, x2, x3, x4, x5, x6, x7, x8, x9, x10, x11, x12, x13, x14, x15 };
      for (int l = 0; l < 8; l++) {
        r = Fold(r, h0.GetElement(l));
        r = Fold(r, h1.GetElement(l));
      }
      foreach (Vector512<double> v in final)
        for (int l = 0; l < 8; l++)
          r = Fold(r, v.AsUInt64().GetElement(l));
      return r;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static ulong Extreme256(ulong seed, int iterations, int flipAt, int flipBit) {
      ulong s = seed;
      Span<double> m = stackalloc double[4], mi = stackalloc double[4], a = stackalloc double[4], b = stackalloc double[4];
      for (int l = 0; l < 4; l++)
        Constants(ref s, out m[l], out mi[l], out a[l], out b[l]);
      Vector256<double> vm = Vector256.Create((ReadOnlySpan<double>)m), vmi = Vector256.Create((ReadOnlySpan<double>)mi);
      Vector256<double> va = Vector256.Create((ReadOnlySpan<double>)a), vb = Vector256.Create((ReadOnlySpan<double>)b);
      Span<double> init = stackalloc double[4];
      Vector256<double>[] x = new Vector256<double>[Accumulators];
      for (int k = 0; k < Accumulators; k++) {
        for (int l = 0; l < 4; l++)
          init[l] = Uniform(ref s, 1.0, 1.0);
        x[k] = Vector256.Create((ReadOnlySpan<double>)init);
      }
      Vector256<double> x0 = x[0], x1 = x[1], x2 = x[2], x3 = x[3], x4 = x[4], x5 = x[5], x6 = x[6], x7 = x[7];
      Vector256<ulong> h = Vector256<ulong>.Zero;
      Vector256<double> flip = Vector256.CreateScalar(1UL << flipBit).AsDouble();
      for (int i = 0; i < iterations; i++) {
        if (i == flipAt)
          x0 = Avx.Xor(x0, flip);
        x0 = Fma.MultiplyAdd(x0, vmi, vb); x1 = Fma.MultiplyAdd(x1, vmi, vb);
        x2 = Fma.MultiplyAdd(x2, vmi, vb); x3 = Fma.MultiplyAdd(x3, vmi, vb);
        x4 = Fma.MultiplyAdd(x4, vmi, vb); x5 = Fma.MultiplyAdd(x5, vmi, vb);
        x6 = Fma.MultiplyAdd(x6, vmi, vb); x7 = Fma.MultiplyAdd(x7, vmi, vb);
        x0 = Fma.MultiplyAdd(x0, vm, va); x1 = Fma.MultiplyAdd(x1, vm, va);
        x2 = Fma.MultiplyAdd(x2, vm, va); x3 = Fma.MultiplyAdd(x3, vm, va);
        x4 = Fma.MultiplyAdd(x4, vm, va); x5 = Fma.MultiplyAdd(x5, vm, va);
        x6 = Fma.MultiplyAdd(x6, vm, va); x7 = Fma.MultiplyAdd(x7, vm, va);
        h = Avx2.Add(h, Avx2.Add(
          Avx2.Add(Avx2.Add(x0.AsUInt64(), x1.AsUInt64()), Avx2.Add(x2.AsUInt64(), x3.AsUInt64())),
          Avx2.Add(Avx2.Add(x4.AsUInt64(), x5.AsUInt64()), Avx2.Add(x6.AsUInt64(), x7.AsUInt64()))));
      }
      ulong r = 0x243F6A8885A308D3UL;
      for (int l = 0; l < 4; l++)
        r = Fold(r, h.GetElement(l));
      Vector256<double>[] final = { x0, x1, x2, x3, x4, x5, x6, x7 };
      foreach (Vector256<double> v in final)
        for (int l = 0; l < 4; l++)
          r = Fold(r, v.AsUInt64().GetElement(l));
      return r;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<double> Fma128(Vector128<double> x, Vector128<double> m, Vector128<double> a) {
      if (Fma.IsSupported)
        return Fma.MultiplyAdd(x, m, a);
      if (AdvSimd.Arm64.IsSupported)
        return AdvSimd.Arm64.FusedMultiplyAdd(a, x, m);
      return x * m + a;   // SSE2 only: a separate multiply and add, the same on every core
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static ulong Extreme128(ulong seed, int iterations, int flipAt, int flipBit) {
      ulong s = seed;
      Constants(ref s, out double m0, out double mi0, out double a0, out double b0);
      Constants(ref s, out double m1, out double mi1, out double a1, out double b1);
      Vector128<double> vm = Vector128.Create(m0, m1), vmi = Vector128.Create(mi0, mi1);
      Vector128<double> va = Vector128.Create(a0, a1), vb = Vector128.Create(b0, b1);
      Vector128<double>[] x = new Vector128<double>[Accumulators];
      for (int k = 0; k < Accumulators; k++)
        x[k] = Vector128.Create(Uniform(ref s, 1.0, 1.0), Uniform(ref s, 1.0, 1.0));
      Vector128<double> x0 = x[0], x1 = x[1], x2 = x[2], x3 = x[3], x4 = x[4], x5 = x[5], x6 = x[6], x7 = x[7];
      Vector128<ulong> h = Vector128<ulong>.Zero;
      Vector128<ulong> flip = Vector128.CreateScalar(1UL << flipBit);
      for (int i = 0; i < iterations; i++) {
        if (i == flipAt)
          x0 = (x0.AsUInt64() ^ flip).AsDouble();
        x0 = Fma128(x0, vmi, vb); x1 = Fma128(x1, vmi, vb); x2 = Fma128(x2, vmi, vb); x3 = Fma128(x3, vmi, vb);
        x4 = Fma128(x4, vmi, vb); x5 = Fma128(x5, vmi, vb); x6 = Fma128(x6, vmi, vb); x7 = Fma128(x7, vmi, vb);
        x0 = Fma128(x0, vm, va); x1 = Fma128(x1, vm, va); x2 = Fma128(x2, vm, va); x3 = Fma128(x3, vm, va);
        x4 = Fma128(x4, vm, va); x5 = Fma128(x5, vm, va); x6 = Fma128(x6, vm, va); x7 = Fma128(x7, vm, va);
        h += ((x0.AsUInt64() + x1.AsUInt64()) + (x2.AsUInt64() + x3.AsUInt64()))
          + ((x4.AsUInt64() + x5.AsUInt64()) + (x6.AsUInt64() + x7.AsUInt64()));
      }
      ulong r = 0x243F6A8885A308D3UL;
      r = Fold(Fold(r, h.GetElement(0)), h.GetElement(1));
      Vector128<double>[] final = { x0, x1, x2, x3, x4, x5, x6, x7 };
      foreach (Vector128<double> v in final)
        r = Fold(Fold(r, v.AsUInt64().GetElement(0)), v.AsUInt64().GetElement(1));
      return r;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static ulong ExtremeScalar(ulong seed, int iterations, int flipAt, int flipBit) {
      ulong s = seed;
      Constants(ref s, out double m, out double mi, out double a, out double b);
      Span<double> x = stackalloc double[Accumulators];
      for (int k = 0; k < Accumulators; k++)
        x[k] = Uniform(ref s, 1.0, 1.0);
      ulong h = 0;
      for (int i = 0; i < iterations; i++) {
        if (i == flipAt)
          x[0] = BitConverter.UInt64BitsToDouble(BitConverter.DoubleToUInt64Bits(x[0]) ^ (1UL << flipBit));
        for (int k = 0; k < Accumulators; k++) {
          double v = x[k] * mi + b;
          v = v * m + a;
          x[k] = v;
          h += BitConverter.DoubleToUInt64Bits(v);
        }
      }
      ulong r = Fold(0x243F6A8885A308D3UL, h);
      for (int k = 0; k < Accumulators; k++)
        r = Fold(r, BitConverter.DoubleToUInt64Bits(x[k]));
      return r;
    }

    // ---- Small ---------------------------------------------------------------

    /// <summary>
    /// A cache-resident table of per-iteration constants for the Small unit,
    /// filled from the seed: four 128-bit vectors (M, 1/M, A, B) per entry.
    /// </summary>
    public static double[] NewSmallTable() => new double[SmallTableEntries * 8];

    /// <summary>
    /// The Small unit: 128-bit fused multiply-adds whose constants are loaded
    /// from a 64 KiB table that stays in the caches. Light instructions keep
    /// the clocks at their highest, where voltage is tightest.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static ulong RunSmall(ulong seed, int iterations, double[] table, int flipAt = -1, int flipBit = 0) {
      ulong s = seed;
      for (int e = 0; e < SmallTableEntries; e++) {
        for (int l = 0; l < 2; l++) {
          Constants(ref s, out double m, out double mi, out double a, out double b);
          table[e * 8 + l] = m;
          table[e * 8 + 2 + l] = mi;
          table[e * 8 + 4 + l] = a;
          table[e * 8 + 6 + l] = b;
        }
      }
      Vector128<double>[] x = new Vector128<double>[Accumulators];
      for (int k = 0; k < Accumulators; k++)
        x[k] = Vector128.Create(Uniform(ref s, 1.0, 1.0), Uniform(ref s, 1.0, 1.0));
      Vector128<double> x0 = x[0], x1 = x[1], x2 = x[2], x3 = x[3], x4 = x[4], x5 = x[5], x6 = x[6], x7 = x[7];
      Vector128<ulong> h = Vector128<ulong>.Zero;
      Vector128<ulong> flip = Vector128.CreateScalar(1UL << flipBit);
      ReadOnlySpan<double> t = table;
      int mask = SmallTableEntries - 1;
      for (int i = 0; i < iterations; i++) {
        if (i == flipAt)
          x0 = (x0.AsUInt64() ^ flip).AsDouble();
        int e = (i & mask) * 8;
        Vector128<double> vm = Vector128.Create(t.Slice(e, 2));
        Vector128<double> vmi = Vector128.Create(t.Slice(e + 2, 2));
        Vector128<double> va = Vector128.Create(t.Slice(e + 4, 2));
        Vector128<double> vb = Vector128.Create(t.Slice(e + 6, 2));
        x0 = Fma128(x0, vmi, vb); x1 = Fma128(x1, vmi, vb); x2 = Fma128(x2, vmi, vb); x3 = Fma128(x3, vmi, vb);
        x4 = Fma128(x4, vmi, vb); x5 = Fma128(x5, vmi, vb); x6 = Fma128(x6, vmi, vb); x7 = Fma128(x7, vmi, vb);
        x0 = Fma128(x0, vm, va); x1 = Fma128(x1, vm, va); x2 = Fma128(x2, vm, va); x3 = Fma128(x3, vm, va);
        x4 = Fma128(x4, vm, va); x5 = Fma128(x5, vm, va); x6 = Fma128(x6, vm, va); x7 = Fma128(x7, vm, va);
        h += ((x0.AsUInt64() + x1.AsUInt64()) + (x2.AsUInt64() + x3.AsUInt64()))
          + ((x4.AsUInt64() + x5.AsUInt64()) + (x6.AsUInt64() + x7.AsUInt64()));
      }
      ulong r = 0x13198A2E03707344UL;
      r = Fold(Fold(r, h.GetElement(0)), h.GetElement(1));
      Vector128<double>[] final = { x0, x1, x2, x3, x4, x5, x6, x7 };
      foreach (Vector128<double> v in final)
        r = Fold(Fold(r, v.AsUInt64().GetElement(0)), v.AsUInt64().GetElement(1));
      return r;
    }

    // ---- Medium --------------------------------------------------------------

    public static ulong[] NewMediumBuffer() => GC.AllocateUninitializedArray<ulong>(MediumWords);

    /// <summary>
    /// The Medium unit: a 4 MiB working set filled from the seed, then four
    /// interleaved chains of dependent random read-modify-writes that mix
    /// integer multiplies, rotations and hashing with a floating-point
    /// multiply-add, then a fold of the whole buffer. It loads the caches,
    /// the memory controller and the integer units together.
    /// <paramref name="flipAt"/> (tests only) flips a bit of a word in the
    /// buffer before that step.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static ulong RunMedium(ulong seed, ulong[] buffer, int steps, int flipAt = -1, int flipBit = 0) {
      return RunMixed(seed, buffer.AsSpan(0, MediumWords), steps, flipAt, flipBit);
    }

    /// <summary>The Medium unit's mix over any power-of-two working set (the benchmark uses 256 KiB).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static ulong RunMixed(ulong seed, Span<ulong> buf, int steps, int flipAt = -1, int flipBit = 0) {
      if (buf.Length < 2 || (buf.Length & (buf.Length - 1)) != 0)
        throw new ArgumentException("The working set must be a power of two words.", nameof(buf));
      ulong s = seed;
      int shift = 64 - BitOperations.Log2((uint)buf.Length);
      int mask = buf.Length - 1;
      for (int i = 0; i < buf.Length; i++)
        buf[i] = SplitMix(ref s);
      ulong h0 = SplitMix(ref s), h1 = SplitMix(ref s), h2 = SplitMix(ref s), h3 = SplitMix(ref s);
      double d0 = 0.5, d1 = 0.75, d2 = 1.0, d3 = 1.25;
      const double K = 0.7071067811865476;
      for (int i = 0; i < steps; i++) {
        if (i == flipAt)
          buf[(int)(h0 >> shift) & mask] ^= 1UL << flipBit;
        int i0 = (int)(h0 >> shift) & mask, i1 = (int)(h1 >> shift) & mask, i2 = (int)(h2 >> shift) & mask, i3 = (int)(h3 >> shift) & mask;
        ulong v0 = buf[i0], v1 = buf[i1], v2 = buf[i2], v3 = buf[i3];
        v0 = (v0 ^ (v0 >> 31)) * 0x9E3779B97F4A7C15UL; v0 ^= v0 >> 29;
        v1 = (v1 ^ (v1 >> 31)) * 0x9E3779B97F4A7C15UL; v1 ^= v1 >> 29;
        v2 = (v2 ^ (v2 >> 31)) * 0x9E3779B97F4A7C15UL; v2 ^= v2 >> 29;
        v3 = (v3 ^ (v3 >> 31)) * 0x9E3779B97F4A7C15UL; v3 ^= v3 >> 29;
        d0 = Math.FusedMultiplyAdd(d0, K, (v0 >> 11) * (1.0 / (1UL << 53)));
        d1 = Math.FusedMultiplyAdd(d1, K, (v1 >> 11) * (1.0 / (1UL << 53)));
        d2 = Math.FusedMultiplyAdd(d2, K, (v2 >> 11) * (1.0 / (1UL << 53)));
        d3 = Math.FusedMultiplyAdd(d3, K, (v3 >> 11) * (1.0 / (1UL << 53)));
        h0 = BitOperations.RotateLeft(h0 ^ v0, 23) + BitConverter.DoubleToUInt64Bits(d0);
        h1 = BitOperations.RotateLeft(h1 ^ v1, 23) + BitConverter.DoubleToUInt64Bits(d1);
        h2 = BitOperations.RotateLeft(h2 ^ v2, 23) + BitConverter.DoubleToUInt64Bits(d2);
        h3 = BitOperations.RotateLeft(h3 ^ v3, 23) + BitConverter.DoubleToUInt64Bits(d3);
        buf[i0] = v0 + h0;
        buf[i1] = v1 + h1;
        buf[i2] = v2 + h2;
        buf[i3] = v3 + h3;
      }
      ulong r = Fold(Fold(Fold(Fold(0x452821E638D01377UL, h0), h1), h2), h3);
      ulong sum = 0;
      for (int i = 0; i < buf.Length; i++)
        sum = BitOperations.RotateLeft(sum, 1) ^ buf[i];
      return Fold(r, sum);
    }

    // ---- benchmark --------------------------------------------------------------

    /// <summary>Words in the benchmark unit's working set (256 KiB, inside a core's L2 cache).</summary>
    internal const int BenchmarkWords = 1 << 15;
    internal const int BenchmarkSteps = 1 << 15;
    internal const int BenchmarkFmaIterations = 1 << 15;

    /// <summary>
    /// The benchmark's fixed mixed unit: integer hashing and dependent loads
    /// over 256 KiB (in the L2 cache), then 128-bit multiply-add chains. The
    /// same work on every processor, so scores compare across machines.
    /// </summary>
    public static ulong RunBenchmarkUnit(ulong seed, ulong[] buffer) {
      ulong a = RunMixed(seed, buffer.AsSpan(0, BenchmarkWords), BenchmarkSteps);
      ulong b = Extreme128(seed ^ a, BenchmarkFmaIterations, -1, 0);
      return Fold(a, b);
    }
  }
}
