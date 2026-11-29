/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;

namespace OpenHardwareMonitor.Hardware.CPU {

  /// <summary>Where the SVI2 telemetry of a Zen processor is.</summary>
  internal readonly struct ZenSviLayout {
    public ZenSviLayout(uint corePlane, uint socPlane, bool socAlwaysValid) {
      CorePlane = corePlane;
      SocPlane = socPlane;
      SocAlwaysValid = socAlwaysValid;
    }

    /// <summary>SMN address of the core rail's telemetry.</summary>
    public uint CorePlane { get; }

    /// <summary>SMN address of the SoC rail's telemetry.</summary>
    public uint SocPlane { get; }

    /// <summary>True when the SoC reading is valid whatever the TFN bits say.</summary>
    public bool SocAlwaysValid { get; }
  }

  /// <summary>
  /// Register decoding for AMD Zen processors (families 17h to 1Ah), kept
  /// free of hardware access so it can be tested. Register layouts follow
  /// LibreHardwareMonitor's Amd17Cpu and Linux's k10temp driver.
  /// </summary>
  internal static class ZenDecoding {

    public const uint ThmTconCurTmp = 0x00059800;
    public const uint SviBase = 0x0005A000;
    public const uint SviTfn = SviBase + 0x8;

    public const uint MsrPstate0 = 0xC0010064;
    public const uint MsrPwrUnit = 0xC0010299;
    public const uint MsrCoreEnergyStat = 0xC001029A;
    public const uint MsrPkgEnergyStat = 0xC001029B;
    public const uint MsrHardwarePstateStatus = 0xC0010293;
    public const uint MsrMperfReadOnly = 0xC00000E7;
    public const uint MsrAperfReadOnly = 0xC00000E8;

    private const uint TempRangeSelect = 0x80000;
    private const uint TempTjSelectMask = 0x30000;
    private const uint CcdTemperatureValid = 0x800;

    /// <summary>
    /// Tctl from THM_TCON_CUR_TMP: bits 31:21 in steps of 1/8 °C, minus 49
    /// when the range select bit (19) is set or TJ_SEL (17:16) is 11b.
    /// </summary>
    public static float DecodeTctl(uint raw) {
      float temperature = (raw >> 21) * 0.125f;
      if ((raw & TempRangeSelect) != 0 || (raw & TempTjSelectMask) == TempTjSelectMask)
        temperature -= 49;
      return temperature;
    }

    /// <summary>
    /// How far Tctl reads above the real die temperature on early parts
    /// (k10temp's tctl_offset_table). Zero for everything else.
    /// </summary>
    public static float GetTctlOffset(string? name) {
      if (string.IsNullOrWhiteSpace(name))
        return 0;
      if (name!.Contains("1600X") || name.Contains("1700X") || name.Contains("1800X"))
        return 20;
      if (name.Contains("Threadripper 19") || name.Contains("Threadripper 29"))
        return 27;
      if (name.Contains("2700X"))
        return 10;
      return 0;
    }

    /// <summary>
    /// The SMN address of the first CCD temperature register and how many
    /// CCDs there can be; a count of 0 when the processor has none we know.
    /// Follows k10temp's model ranges.
    /// </summary>
    public static (uint Base, int Count) GetCcdLayout(uint family, uint model) {
      const uint zen2 = ThmTconCurTmp + 0x154;
      const uint zen3Apu = ThmTconCurTmp + 0x300;
      const uint zen4 = ThmTconCurTmp + 0x308;
      const uint zen5Server = ThmTconCurTmp + 0x1F0;
      switch (family) {
        case 0x17:
          switch (model) {
            case 0x01: case 0x08: case 0x11: case 0x18:
              return (zen2, 4);
            case 0x31: case 0x60: case 0x68: case 0x71:
              return (zen2, 8);
          }
          break;
        case 0x19:
          if (model <= 0x01 || model == 0x08 || model == 0x21 ||
            (model >= 0x50 && model <= 0x5F))
            return (zen2, 8);
          if (model >= 0x40 && model <= 0x4F)
            return (zen3Apu, 8);
          if (model >= 0x60 && model <= 0x7F)
            return (zen4, 8);
          if ((model >= 0x10 && model <= 0x1F) || (model >= 0xA0 && model <= 0xAF))
            return (zen3Apu, 12);
          break;
        case 0x1A:
          if (model <= 0x1F)
            return (zen5Server, 16);
          if (model >= 0x40 && model <= 0x4F)
            return (zen4, 8);
          break;
      }
      return (0, 0);
    }

    /// <summary>
    /// A CCD temperature (bits 10:0 in 1/8 °C, minus 49), or null when the
    /// valid bit is clear or the value is implausible.
    /// </summary>
    public static float? DecodeCcdTemperature(uint raw) {
      if ((raw & CcdTemperatureValid) == 0)
        return null;
      float temperature = (raw & 0x7FF) * 0.125f - 49;
      return temperature < 125 && temperature > -40 ? temperature : (float?)null;
    }

    /// <summary>
    /// The SVI2 telemetry registers, or null for processors without SVI2
    /// (Zen 4 and Zen 5 use SVI3, which this does not decode) or whose
    /// layout is unknown.
    /// </summary>
    public static ZenSviLayout? GetSviLayout(uint family, uint model) {
      switch (family) {
        case 0x17:
          switch (model) {
            case 0x31:                                   // Threadripper 3000
              return new ZenSviLayout(SviBase + 0x14, SviBase + 0x10, true);
            case 0x71:                                   // Matisse
              return new ZenSviLayout(SviBase + 0x10, SviBase + 0xC, true);
            case 0x11:                                   // Raven Ridge
              return new ZenSviLayout(SviBase + 0xC, SviBase + 0x10, true);
            case 0x01: case 0x08: case 0x18:             // Zen, Zen+
              return new ZenSviLayout(SviBase + 0xC, SviBase + 0x10, false);
          }
          break;
        case 0x19:
          if (model == 0x21)                             // Vermeer
            return new ZenSviLayout(SviBase + 0x10, SviBase + 0xC, true);
          break;
      }
      return null;
    }

    /// <summary>SVI2 telemetry voltage: bits 24:16 as a VID.</summary>
    public static float DecodeSvi2Telemetry(uint telemetry) {
      return DecodeSvi2Vid((telemetry >> 16) & 0xFF);
    }

    /// <summary>SVI2 VID to volts: 1.55 V minus 6.25 mV per step.</summary>
    public static float DecodeSvi2Vid(uint vid) {
      return (float)(1.550 - 0.00625 * vid);
    }

    /// <summary>
    /// True when the P-state VID uses the SVI2 encoding: every family 17h
    /// part and family 19h before Rembrandt (Zen 3+) and Raphael.
    /// </summary>
    public static bool UsesSvi2Vid(uint family, uint model) {
      if (family == 0x17)
        return true;
      return family == 0x19 && model < 0x60 && !(model >= 0x40 && model <= 0x4F) &&
        !(model >= 0x10 && model <= 0x1F);
    }

    /// <summary>CurCpuVid, bits 21:14 of the P-state status.</summary>
    public static uint GetCurrentVid(uint hardwarePstateStatus) {
      return (hardwarePstateStatus >> 14) & 0xFF;
    }

    /// <summary>
    /// The P0 multiplier from MSR PStateDef[0], from which the reference
    /// (bus) clock follows: TSC frequency / multiplier.
    /// </summary>
    public static double GetPstateMultiplier(uint family, uint pstate) {
      if (family == 0x1A) {
        // Zen 5: CpuFid[11:0] in 5 MHz steps over a 100 MHz reference.
        return (pstate & 0xFFF) * 5 / 100.0;
      }
      uint dfsId = (pstate >> 8) & 0x3F;
      uint fid = pstate & 0xFF;
      return dfsId == 0 ? 0 : 2.0 * fid / dfsId;
    }

    /// <summary>
    /// The current core frequency from the hardware P-state status, scaled
    /// by APERF/MPERF when the core was not in that state the whole time.
    /// </summary>
    public static double GetCoreClock(uint family, uint hardwarePstateStatus,
      double busClock, ulong aperfDelta, ulong mperfDelta, out double multiplier) {
      double clock;
      if (family == 0x1A) {
        uint fid = hardwarePstateStatus & 0xFFF;
        clock = fid * 5.0;
        multiplier = busClock > 0 ? clock / busClock : 0;
      } else {
        uint dfsId = (hardwarePstateStatus >> 8) & 0x3F;
        uint fid = hardwarePstateStatus & 0xFF;
        multiplier = dfsId == 0 ? 0 : 2.0 * fid / dfsId;
        clock = multiplier * busClock;
      }
      if (mperfDelta > 0 && aperfDelta < mperfDelta)
        clock *= (double)aperfDelta / mperfDelta;
      return clock;
    }

    /// <summary>
    /// Effective clock in MHz: actual cycles (APERF) over the sampling time.
    /// </summary>
    public static double GetEffectiveClock(ulong aperfDelta, double seconds) {
      return seconds > 0 ? aperfDelta / (seconds * 1e6) : 0;
    }

    /// <summary>Joules per energy counter increment, from MSR_PWR_UNIT[12:8].</summary>
    public static double GetEnergyUnit(uint pwrUnit) {
      return Math.Pow(0.5, (pwrUnit >> 8) & 0x1F);
    }

    /// <summary>Counter increments between two reads of a 32-bit counter.</summary>
    public static uint GetEnergyDelta(uint previous, uint current) {
      return unchecked(current - previous);
    }

    /// <summary>"Zen 3"-style name from the family and model, or null.</summary>
    public static string? GetMicroarchitecture(uint family, uint model) {
      switch (family) {
        case 0x17:
          if (model == 0x08 || model == 0x18)
            return "Zen+";
          if (model < 0x30)
            return "Zen";
          return "Zen 2";
        case 0x19:
          if ((model >= 0x10 && model <= 0x1F) || model >= 0x60)
            return model >= 0xA0 && model <= 0xAF ? "Zen 4c" : "Zen 4";
          if (model >= 0x40 && model <= 0x4F)
            return "Zen 3+";
          return "Zen 3";
        case 0x1A:
          return "Zen 5";
        default:
          return null;
      }
    }

    /// <summary>The power table's reading for a sensor, or null if absent or zero.</summary>
    public static float? ReadSlot(float[]? table, int index) {
      if (table == null || index < 0 || index >= table.Length)
        return null;
      float value = table[index];
      return value != 0 && !float.IsNaN(value) && !float.IsInfinity(value)
        ? value : (float?)null;
    }

    /// <summary>
    /// True when a limit value from the power table is believable for its
    /// role, so a misread table never shows nonsense as a processor limit.
    /// </summary>
    public static bool IsPlausibleLimit(SmuRole role, float value) {
      switch (role) {
        case SmuRole.PptLimit: return value >= 5 && value <= 1500;
        case SmuRole.TdcLimit:
        case SmuRole.EdcLimit: return value >= 5 && value <= 1500;
        case SmuRole.ThermalLimit: return value >= 50 && value <= 115;
        default: return true;
      }
    }

    /// <summary>
    /// True while a reading is at its limit. AMD's SMU holds the reading at
    /// or just below the limit while it limits, so 98 % counts.
    /// </summary>
    public static bool IsAtLimit(float? value, float? limit, bool thermal = false) {
      if (!value.HasValue || !limit.HasValue || limit.Value <= 0)
        return false;
      return thermal ? value.Value >= limit.Value - 1 : value.Value >= limit.Value * 0.98f;
    }
  }

  /// <summary>
  /// Register decoding for AMD families 10h to 16h, after
  /// LibreHardwareMonitor's Amd10Cpu and the original Open Hardware Monitor
  /// code.
  /// </summary>
  internal static class K10Decoding {

    public const uint CofVidStatus = 0xC0010071;
    public const uint ReportedTemperatureControl = 0xA4;
    public const uint ClockPowerTimingControl0 = 0xD4;
    public const uint SmuReportedTemperatureControl = 0xD8200CA4;

    /// <summary>True for the family 15h models whose temperature is in the SMU.</summary>
    public static bool HasSmuTemperature(uint family, uint model) {
      return family == 0x15 && ((model & 0xF0) == 0x60 || (model & 0xF0) == 0x70);
    }

    /// <summary>True for processors with the SVI2 voltage interface.</summary>
    public static bool IsSvi2(uint family, uint model) {
      return (family == 0x15 && model >= 0x10) || family == 0x16;
    }

    /// <summary>
    /// Temperature from the reported temperature control register: bits
    /// 31:21 in 1/8 °C, minus 49 on families 15h/16h when CurTmpTjSel
    /// (17:16) is 11b. LibreHardwareMonitor compares against 0x3000 here,
    /// which can never match; 0x30000 is the field.
    /// </summary>
    public static float DecodeTemperature(uint family, uint model, uint value) {
      if ((family == 0x15 || family == 0x16) && (value & 0x30000) == 0x30000) {
        uint mask = family == 0x15 && (model & 0xF0) == 0x00 ? 0x7FCu : 0x7FFu;
        return ((value >> 21) & mask) / 8.0f - 49;
      }
      return ((value >> 21) & 0x7FF) / 8.0f;
    }

    /// <summary>
    /// The core multiplier from COFVID status. Family 14h needs D18F3xD4
    /// (<paramref name="clockPowerTimingControl0"/>) as well.
    /// </summary>
    public static double GetCoreMultiplier(uint family, uint cofVid,
      uint clockPowerTimingControl0) {
      switch (family) {
        case 0x10:
        case 0x11:
        case 0x15:
        case 0x16: {
            uint did = (cofVid >> 6) & 7;
            uint fid = cofVid & 0x1F;
            return 0.5 * (fid + 0x10) / (1 << (int)did);
          }
        case 0x12: {
            uint fid = (cofVid >> 4) & 0x1F;
            uint did = cofVid & 0xF;
            double divisor;
            switch (did) {
              case 0: divisor = 1; break;
              case 1: divisor = 1.5; break;
              case 2: divisor = 2; break;
              case 3: divisor = 3; break;
              case 4: divisor = 4; break;
              case 5: divisor = 6; break;
              case 6: divisor = 8; break;
              case 7: divisor = 12; break;
              case 8: divisor = 16; break;
              default: divisor = 1; break;
            }
            return (fid + 0x10) / divisor;
          }
        case 0x14: {
            uint divisorMsd = (cofVid >> 4) & 0x1F;
            uint divisorLsd = cofVid & 0xF;
            uint frequencyId = clockPowerTimingControl0 & 0x1F;
            return (frequencyId + 0x10) / (divisorMsd + divisorLsd * 0.25 + 1);
          }
        default:
          return 1;
      }
    }

    /// <summary>
    /// The TSC multiplier from the module's measurement: counter increments
    /// per performance counter tick, at the measured core multiplier.
    /// </summary>
    public static double GetTimeStampCounterMultiplier(ulong countsPerTick,
      double coreMultiplier, double timeStampCounterMhz, long stopwatchFrequency) {
      if (countsPerTick == 0 || coreMultiplier <= 0)
        return 0;
      double coreFrequency = 1e-6 * countsPerTick * stopwatchFrequency;
      double busFrequency = coreFrequency / coreMultiplier;
      return 0.25 * Math.Round(4 * timeStampCounterMhz / busFrequency);
    }

    public static float Svi1Voltage(uint vid) {
      return vid < 0x7C ? 1.550f - 0.0125f * vid : 0;
    }

    public static float Svi2Voltage(uint vid) {
      return vid < 0xF8 ? 1.550f - 0.00625f * vid : 0;
    }

    /// <summary>Core and northbridge voltages encoded in COFVID status.</summary>
    public static (float Core, float Northbridge) DecodeVoltages(bool svi2, uint cofVid) {
      uint coreVid60 = (cofVid >> 9) & 0x7F;
      if (svi2)
        return (Svi2Voltage(((cofVid >> 13) & 0x80) | coreVid60), Svi2Voltage(cofVid >> 24));
      return (Svi1Voltage(coreVid60), Svi1Voltage(cofVid >> 25));
    }
  }

  /// <summary>Register decoding for AMD family 0Fh (K8).</summary>
  internal static class K8Decoding {

    public const uint FidVidStatus = 0xC0010042;

    /// <summary>The thermal sensor offset: -49 °C, +21 on AM2+ 65 nm parts.</summary>
    public static float GetTemperatureOffset(uint model) {
      float offset = -49.0f;
      if (model >= 0x69 && model != 0xC1 && model != 0x6C && model != 0x7C)
        offset += 21;
      return offset;
    }

    /// <summary>THERMTRIP status bits 23:16 plus the offset.</summary>
    public static float DecodeThermtrip(uint value, float offset) {
      return ((value >> 16) & 0xFF) + offset;
    }

    /// <summary>Current and maximum multiplier from FIDVID status.</summary>
    public static (double Current, double Maximum) DecodeFidVid(uint eax) {
      return (0.5 * ((eax & 0x3F) + 8), 0.5 * (((eax >> 16) & 0x3F) + 8));
    }
  }
}
