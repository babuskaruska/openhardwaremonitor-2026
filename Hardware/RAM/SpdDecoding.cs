/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;

namespace OpenHardwareMonitor.Hardware.RAM {

  internal enum SpdMemoryType {
    Unknown,
    Ddr4,
    Ddr4E,
    Lpddr4,
    Lpddr4X,
    Ddr5,
    Lpddr5,
    Lpddr5X
  }

  /// <summary>Minimum timings from SPD, in nanoseconds.</summary>
  internal sealed class SpdTimings {
    public double? CycleTimeMin { get; set; }
    public double? CycleTimeMax { get; set; }
    public double? CasLatency { get; set; }
    public double? RasToCas { get; set; }
    public double? RowPrecharge { get; set; }
    public double? ActiveToPrecharge { get; set; }
    public double? ActiveToActive { get; set; }
    public double? WriteRecovery { get; set; }
    public double? RefreshRecovery1 { get; set; }
    public double? RefreshRecovery2 { get; set; }

    /// <summary>tRFC4 on DDR4, tRFCsb on DDR5.</summary>
    public double? RefreshRecovery3 { get; set; }
    public double? FourActivateWindow { get; set; }
    public double? ActivateToActivateShort { get; set; }
    public double? ActivateToActivateLong { get; set; }
    public double? CasToCasLong { get; set; }
    public double? WriteToReadShort { get; set; }
    public double? WriteToReadLong { get; set; }
  }

  /// <summary>What the first SPD page says about a module.</summary>
  internal sealed class SpdInfo {
    public SpdMemoryType MemoryType { get; set; }
    public string? ModuleType { get; set; }
    public byte Revision { get; set; }

    /// <summary>Module capacity in bytes; DDR4 only (DDR5 keeps ranks on page 1).</summary>
    public long? CapacityBytes { get; set; }

    /// <summary>Density of one SDRAM die in gigabits.</summary>
    public double? DieDensityGigabits { get; set; }

    /// <summary>DDR4: byte 14 says a thermal sensor is fitted.</summary>
    public bool ThermalSensorDeclared { get; set; }

    public SpdTimings Timings { get; } = new SpdTimings();

    /// <summary>The JEDEC data rate the minimum cycle time stands for.</summary>
    public int? SpeedMts {
      get { return SpdDecoding.GetSpeedGrade(Timings.CycleTimeMin); }
    }

    /// <summary>tAA in clocks at the minimum cycle time.</summary>
    public int? CasLatencyClocks {
      get { return SpdDecoding.ToClocks(Timings.CasLatency, Timings.CycleTimeMin); }
    }
  }

  /// <summary>
  /// Decoding of DDR4 (JEDEC 21-C 4.1.2.L) and DDR5 (JESD400-5) SPD data
  /// and of the module thermal sensors (TSE2004av on DDR4, the SPD5118 hub
  /// on DDR5). LibreHardwareMonitor uses the RAMSPDToolkit package for this;
  /// this is an independent implementation of the parts needed here.
  /// </summary>
  internal static class SpdDecoding {

    private static readonly int[] speedGrades = {
      1600, 1866, 2133, 2400, 2666, 2933, 3200, 3600, 4000, 4266, 4400, 4800,
      5200, 5600, 6000, 6400, 6800, 7200, 7600, 8000, 8400, 8800, 9200, 9600
    };

    public static SpdMemoryType DecodeMemoryType(byte value) {
      switch (value) {
        case 0x0C: return SpdMemoryType.Ddr4;
        case 0x0E: return SpdMemoryType.Ddr4E;
        case 0x10: return SpdMemoryType.Lpddr4;
        case 0x11: return SpdMemoryType.Lpddr4X;
        case 0x12: return SpdMemoryType.Ddr5;
        case 0x13: return SpdMemoryType.Lpddr5;
        case 0x15: return SpdMemoryType.Lpddr5X;
        default: return SpdMemoryType.Unknown;
      }
    }

    public static bool IsDdr4Family(SpdMemoryType type) {
      return type == SpdMemoryType.Ddr4 || type == SpdMemoryType.Ddr4E ||
        type == SpdMemoryType.Lpddr4 || type == SpdMemoryType.Lpddr4X;
    }

    public static bool IsDdr5Family(SpdMemoryType type) {
      return type == SpdMemoryType.Ddr5 || type == SpdMemoryType.Lpddr5 ||
        type == SpdMemoryType.Lpddr5X;
    }

    public static string Format(SpdMemoryType type) {
      switch (type) {
        case SpdMemoryType.Ddr4: return "DDR4";
        case SpdMemoryType.Ddr4E: return "DDR4E";
        case SpdMemoryType.Lpddr4: return "LPDDR4";
        case SpdMemoryType.Lpddr4X: return "LPDDR4X";
        case SpdMemoryType.Ddr5: return "DDR5";
        case SpdMemoryType.Lpddr5: return "LPDDR5";
        case SpdMemoryType.Lpddr5X: return "LPDDR5X";
        default: return "Unknown";
      }
    }

    /// <summary>
    /// Decodes the first 128 bytes (DDR5) or the first 256 bytes (DDR4) of
    /// SPD. Missing bytes (a shorter array) leave fields unset.
    /// </summary>
    public static SpdInfo Decode(byte[] spd) {
      SpdInfo info = new SpdInfo();
      if (spd.Length < 3)
        return info;
      info.Revision = spd[1];
      info.MemoryType = DecodeMemoryType(spd[2]);
      if (IsDdr4Family(info.MemoryType))
        DecodeDdr4(spd, info);
      else if (IsDdr5Family(info.MemoryType))
        DecodeDdr5(spd, info);
      return info;
    }

    private static byte At(byte[] spd, int index) {
      return index < spd.Length ? spd[index] : (byte)0;
    }

    private static double? NonZero(double value) {
      return value > 0 ? value : (double?)null;
    }

    private static void DecodeDdr4(byte[] spd, SpdInfo info) {
      info.ModuleType = Ddr4ModuleType(At(spd, 3) & 0x0F);

      int densityCode = At(spd, 4) & 0x0F;
      double? dieMegabits = densityCode <= 7 ? 256 << densityCode
        : densityCode == 8 ? 12288 : densityCode == 9 ? 24576 : (double?)null;
      if (dieMegabits.HasValue)
        info.DieDensityGigabits = dieMegabits.Value / 1024;

      int deviceWidth = 4 << (At(spd, 12) & 0x07);
      int ranks = ((At(spd, 12) >> 3) & 0x07) + 1;
      int busWidth = 8 << (At(spd, 13) & 0x07);
      byte package = At(spd, 6);
      // 3DS stacks multiply the ranks by the dies per package.
      if ((package & 0x03) == 0x02)
        ranks *= ((package >> 4) & 0x07) + 1;
      if (dieMegabits.HasValue && spd.Length > 13 && deviceWidth <= 32 && busWidth <= 64)
        info.CapacityBytes = (long)(dieMegabits.Value / 8 * 1024 * 1024) *
          (busWidth / deviceWidth) * ranks;

      info.ThermalSensorDeclared = (At(spd, 14) & 0x80) != 0;

      // Medium time base 125 ps and fine time base 1 ps are the only ones
      // DDR4 defines (byte 17 = 0).
      if (spd.Length < 46 || At(spd, 17) != 0)
        return;
      SpdTimings t = info.Timings;
      t.CycleTimeMin = NonZero(Mtb(At(spd, 18), At(spd, 125)));
      t.CycleTimeMax = NonZero(Mtb(At(spd, 19), At(spd, 124)));
      t.CasLatency = NonZero(Mtb(At(spd, 24), At(spd, 123)));
      t.RasToCas = NonZero(Mtb(At(spd, 25), At(spd, 122)));
      t.RowPrecharge = NonZero(Mtb(At(spd, 26), At(spd, 121)));
      t.ActiveToPrecharge = NonZero(((At(spd, 27) & 0x0F) << 8 | At(spd, 28)) * 0.125);
      t.ActiveToActive = NonZero(Mtb((At(spd, 27) >> 4 & 0x0F) << 8 | At(spd, 29),
        At(spd, 120)));
      t.RefreshRecovery1 = NonZero((At(spd, 31) << 8 | At(spd, 30)) * 0.125);
      t.RefreshRecovery2 = NonZero((At(spd, 33) << 8 | At(spd, 32)) * 0.125);
      t.RefreshRecovery3 = NonZero((At(spd, 35) << 8 | At(spd, 34)) * 0.125);
      t.FourActivateWindow = NonZero(((At(spd, 36) & 0x0F) << 8 | At(spd, 37)) * 0.125);
      t.ActivateToActivateShort = NonZero(Mtb(At(spd, 38), At(spd, 119)));
      t.ActivateToActivateLong = NonZero(Mtb(At(spd, 39), At(spd, 118)));
      t.CasToCasLong = NonZero(Mtb(At(spd, 40), At(spd, 117)));
      t.WriteRecovery = NonZero(((At(spd, 41) & 0x0F) << 8 | At(spd, 42)) * 0.125);
      t.WriteToReadShort = NonZero(((At(spd, 43) & 0x0F) << 8 | At(spd, 44)) * 0.125);
      t.WriteToReadLong = NonZero(((At(spd, 43) >> 4 & 0x0F) << 8 | At(spd, 45)) * 0.125);
    }

    /// <summary>A DDR4 time: medium time base units plus a signed fine correction.</summary>
    public static double Mtb(int mediumUnits, byte fine) {
      return mediumUnits * 0.125 + (sbyte)fine * 0.001;
    }

    private static string? Ddr4ModuleType(int code) {
      switch (code) {
        case 0x1: return "RDIMM";
        case 0x2: return "UDIMM";
        case 0x3: return "SO-DIMM";
        case 0x4: return "LRDIMM";
        case 0x5: return "Mini-RDIMM";
        case 0x6: return "Mini-UDIMM";
        case 0x8: return "72b-SO-RDIMM";
        case 0x9: return "72b-SO-UDIMM";
        case 0xC: return "16b-SO-DIMM";
        case 0xD: return "32b-SO-DIMM";
        default: return null;
      }
    }

    private static string? Ddr5ModuleType(int code) {
      switch (code) {
        case 0x1: return "RDIMM";
        case 0x2: return "UDIMM";
        case 0x3: return "SO-DIMM";
        case 0x4: return "LRDIMM";
        case 0x5: return "CUDIMM";
        case 0x6: return "CSODIMM";
        case 0x7: return "MRDIMM";
        case 0x8: return "CAMM2";
        default: return null;
      }
    }

    private static void DecodeDdr5(byte[] spd, SpdInfo info) {
      info.ModuleType = Ddr5ModuleType(At(spd, 3) & 0x0F);

      switch (At(spd, 4) & 0x1F) {
        case 1: info.DieDensityGigabits = 4; break;
        case 2: info.DieDensityGigabits = 8; break;
        case 3: info.DieDensityGigabits = 12; break;
        case 4: info.DieDensityGigabits = 16; break;
        case 5: info.DieDensityGigabits = 24; break;
        case 6: info.DieDensityGigabits = 32; break;
        case 7: info.DieDensityGigabits = 48; break;
        case 8: info.DieDensityGigabits = 64; break;
      }

      if (spd.Length < 48)
        return;
      // Picoseconds, little endian; the refresh times are in nanoseconds.
      double Ps(int index) => (At(spd, index) | At(spd, index + 1) << 8) / 1000.0;
      double Ns(int index) => At(spd, index) | At(spd, index + 1) << 8;
      SpdTimings t = info.Timings;
      t.CycleTimeMin = NonZero(Ps(20));
      t.CycleTimeMax = NonZero(Ps(22));
      t.CasLatency = NonZero(Ps(30));
      t.RasToCas = NonZero(Ps(32));
      t.RowPrecharge = NonZero(Ps(34));
      t.ActiveToPrecharge = NonZero(Ps(36));
      t.ActiveToActive = NonZero(Ps(38));
      t.WriteRecovery = NonZero(Ps(40));
      t.RefreshRecovery1 = NonZero(Ns(42));
      t.RefreshRecovery2 = NonZero(Ns(44));
      t.RefreshRecovery3 = NonZero(Ns(46));
    }

    /// <summary>
    /// The JEDEC speed grade (MT/s) for a minimum cycle time, snapped to the
    /// nearest standard grade within 2 %; null without a cycle time.
    /// </summary>
    public static int? GetSpeedGrade(double? cycleTimeNs) {
      if (!cycleTimeNs.HasValue || cycleTimeNs.Value <= 0)
        return null;
      double rate = 2000 / cycleTimeNs.Value;
      foreach (int grade in speedGrades)
        if (Math.Abs(rate - grade) <= grade * 0.02)
          return grade;
      return (int)Math.Round(rate);
    }

    /// <summary>
    /// A time in clocks, rounded up after JESD400-5's 0.3 % correction, which
    /// absorbs cycle times stored to the picosecond (333 ps for 333.3 ps).
    /// </summary>
    public static int? ToClocks(double? timeNs, double? cycleTimeNs) {
      if (!timeNs.HasValue || !cycleTimeNs.HasValue || cycleTimeNs.Value <= 0)
        return null;
      return (int)Math.Ceiling(timeNs.Value / cycleTimeNs.Value * 0.997);
    }

    /// <summary>
    /// A TSE2004av temperature or limit register as returned by an SMBus
    /// word read. The sensor sends its most significant byte first, which
    /// SMBus places in the low byte. Bits 12:0 are a two's complement
    /// value in 1/16 °C.
    /// </summary>
    public static float DecodeTse2004Temperature(ushort smbusWord) {
      int raw = (smbusWord << 8 | smbusWord >> 8) & 0x1FFF;
      if ((raw & 0x1000) != 0)
        raw -= 0x2000;
      return raw * 0.0625f;
    }

    /// <summary>
    /// An SPD5118 temperature or limit register pair (low byte first, as an
    /// SMBus word read returns it): bits 12:2 are a two's complement value
    /// in 1/4 °C.
    /// </summary>
    public static float DecodeSpd5118Temperature(ushort smbusWord) {
      int raw = (smbusWord >> 2) & 0x7FF;
      if ((raw & 0x400) != 0)
        raw -= 0x800;
      return raw * 0.25f;
    }
  }
}
