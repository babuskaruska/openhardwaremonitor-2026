/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.LowLevel {

  /// <summary>
  /// Which PawnIO.Modules blob serves which processor and chipset.
  ///
  /// Every module checks the hardware itself when it is loaded and refuses to
  /// load on anything else, so loading the wrong one is harmless, but each
  /// processor family has exactly one module for its MSRs:
  /// <list type="bullet">
  /// <item>IntelMSR: any x64 Intel processor.</item>
  /// <item>AMDFamily0F: AMD family 0Fh (Athlon 64, K8). FIDVID status and
  /// the THERMTRIP register only.</item>
  /// <item>AMDFamily10: AMD families 10h to 16h. COFVID status, the
  /// miscellaneous control registers, the family 15h SMU temperature and a
  /// TSC multiplier measurement.</item>
  /// <item>AMDFamily17: AMD families 17h to 1Ah (Zen 1 to Zen 5). RAPL,
  /// P-state, APERF/MPERF and SMN reads.</item>
  /// <item>RyzenSMU: the power table of families 17h to 1Ah (and Carrizo).</item>
  /// <item>SmbusI801 / SmbusPIIX4 / SmbusNCT6793: the SMBus host of Intel
  /// chipsets, AMD FCH (00:14.0, 0x790B), and the Nuvoton Super I/O.</item>
  /// </list>
  /// </summary>
  internal static class PawnIoModuleMap {

    public const string IntelMsr = "IntelMSR";
    public const string AmdFamily0F = "AMDFamily0F";
    public const string AmdFamily10 = "AMDFamily10";
    public const string AmdFamily17 = "AMDFamily17";
    public const string RyzenSmu = "RyzenSMU";
    public const string LpcIo = "LpcIO";
    public const string SmbusI801 = "SmbusI801";
    public const string SmbusPiix4 = "SmbusPIIX4";
    public const string SmbusNct6793 = "SmbusNCT6793";

    /// <summary>
    /// The MSR module for a processor, or null when no module covers it.
    /// </summary>
    public static string? GetCpuModule(bool amd, uint family) {
      if (!amd)
        return IntelMsr;
      if (family == 0x0F)
        return AmdFamily0F;
      if (family >= 0x10 && family <= 0x16)
        return AmdFamily10;
      if (family >= 0x17 && family <= 0x1A)
        return AmdFamily17;
      return null;
    }

    /// <summary>The power table module, for Zen processors only.</summary>
    public static string? GetSmuModule(bool amd, uint family) {
      return amd && IsZen(family) ? RyzenSmu : null;
    }

    public static bool IsZen(uint family) {
      return family >= 0x17 && family <= 0x1A;
    }

    /// <summary>
    /// The SMBus module memory modules are normally reached through, or null
    /// when no module covers the platform.
    /// </summary>
    public static string? GetPrimarySmbusModule(bool amd, uint family) {
      if (!amd)
        return SmbusI801;
      return IsZen(family) ? SmbusPiix4 : null;
    }

    /// <summary>
    /// SMBus modules to try, in order. The Nuvoton Super I/O SMBus comes last:
    /// it is only on some boards, and its module shares the chip with the
    /// motherboard sensors.
    /// </summary>
    public static IReadOnlyList<string> GetSmbusCandidates(bool amd, uint family) {
      List<string> list = new List<string>();
      string? primary = GetPrimarySmbusModule(amd, family);
      if (primary != null)
        list.Add(primary);
      list.Add(SmbusNct6793);
      return list;
    }

    /// <summary>
    /// Everything the setup should make sure is installed for full sensor
    /// access: the processor module, the power table module on Zen, LpcIO for
    /// the motherboard, and the SMBus module for memory temperatures.
    /// </summary>
    public static IReadOnlyList<string> GetRequiredModules(bool amd, uint family) {
      List<string> list = new List<string>();
      string? cpu = GetCpuModule(amd, family);
      if (cpu != null)
        list.Add(cpu);
      string? smu = GetSmuModule(amd, family);
      if (smu != null)
        list.Add(smu);
      list.Add(LpcIo);
      string? smbus = GetPrimarySmbusModule(amd, family);
      if (smbus != null)
        list.Add(smbus);
      return list;
    }

    /// <summary>
    /// The display family from CPUID leaf 1: the base family, plus the
    /// extended family when the base family is 0Fh.
    /// </summary>
    public static uint DecodeFamily(uint leaf1Eax) {
      uint family = (leaf1Eax >> 8) & 0x0F;
      if (family == 0x0F)
        family += (leaf1Eax >> 20) & 0xFF;
      return family;
    }

    /// <summary>The vendor and family of the processor this runs on.</summary>
    public static (bool IsAmd, uint Family) DetectProcessor() {
      try {
        CpuInstructions.Cpuid(0, 0, out _, out uint ebx, out uint ecx, out _);
        // "AuthenticAMD" places 'htuA' in EBX and 'DMAc' in ECX.
        bool amd = ebx == 0x68747541 && ecx == 0x444D4163;
        CpuInstructions.Cpuid(1, 0, out uint eax, out _, out _, out _);
        return (amd, DecodeFamily(eax));
      } catch (System.Exception) {
        return (false, 0);
      }
    }
  }
}
