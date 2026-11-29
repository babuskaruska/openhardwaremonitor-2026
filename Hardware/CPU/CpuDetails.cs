/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using Microsoft.Win32;

namespace OpenHardwareMonitor.Hardware {

  /// <summary>
  /// The processor's configured power and current limits, as the processor
  /// itself reports them in MSR_PKG_POWER_LIMIT, MSR_PKG_POWER_INFO and
  /// MSR_VR_CURRENT_CONFIG. Motherboards can also program a second copy of
  /// the power limits through memory-mapped registers; the processor applies
  /// the lower of the two, and that copy cannot be read here.
  /// </summary>
  public sealed class CpuPowerLimits {

    /// <summary>PL1, the long-duration (sustained) package power limit.</summary>
    public float? Pl1Watts { get; internal set; }

    public bool Pl1Enabled { get; internal set; }

    /// <summary>Tau: how long the average may exceed PL1, up to PL2.</summary>
    public double? Pl1TimeWindowSeconds { get; internal set; }

    /// <summary>PL2, the short-duration (boost) package power limit.</summary>
    public float? Pl2Watts { get; internal set; }

    public bool Pl2Enabled { get; internal set; }

    /// <summary>True when the limits cannot be changed until the next reset.</summary>
    public bool Locked { get; internal set; }

    /// <summary>The processor's rated thermal design power.</summary>
    public float? TdpWatts { get; internal set; }

    /// <summary>The voltage regulator current limit (IccMax).</summary>
    public float? CurrentLimitAmps { get; internal set; }

    public float? TjMax { get; internal set; }

    /// <summary>Degrees below TjMax at which throttling starts (TCC offset).</summary>
    public int? TccOffset { get; internal set; }

    /// <summary>AMD: the package power tracking (PPT) limit.</summary>
    public float? PptWatts { get; internal set; }

    /// <summary>AMD: the thermal design current (TDC), the sustained VRM current limit.</summary>
    public float? TdcAmps { get; internal set; }

    /// <summary>AMD: the electrical design current (EDC), the peak VRM current limit.</summary>
    public float? EdcAmps { get; internal set; }

    /// <summary>True when the limits are AMD's PPT/TDC/EDC rather than Intel's PL1/PL2.</summary>
    public bool IsAmd {
      get { return PptWatts.HasValue || TdcAmps.HasValue || EdcAmps.HasValue; }
    }

    internal CpuPowerLimits Clone() {
      return (CpuPowerLimits)MemberwiseClone();
    }

    /// <summary>
    /// Decodes MSR_PKG_POWER_LIMIT (0x610) with the units from
    /// MSR_RAPL_POWER_UNIT (0x606).
    /// </summary>
    internal static void DecodePackageLimit(CpuPowerLimits limits, uint unitEax,
      uint eax, uint edx) {
      double powerUnit = 1.0 / (1 << (int)(unitEax & 0xF));
      double timeUnit = 1.0 / (1 << (int)((unitEax >> 16) & 0xF));
      limits.Pl1Watts = (float)((eax & 0x7FFF) * powerUnit);
      limits.Pl1Enabled = (eax & 0x8000) != 0;
      int y = (int)((eax >> 17) & 0x1F);
      int z = (int)((eax >> 22) & 0x3);
      limits.Pl1TimeWindowSeconds = Math.Pow(2, y) * (1 + z / 4.0) * timeUnit;
      limits.Pl2Watts = (float)((edx & 0x7FFF) * powerUnit);
      limits.Pl2Enabled = (edx & 0x8000) != 0;
      limits.Locked = (edx & 0x80000000) != 0;
    }

    public string Describe() {
      CultureInfo c = CultureInfo.InvariantCulture;
      string Watts(float? w) => w.HasValue ? w.Value.ToString("0.#", c) + " W" : "unknown";
      string Amps(float? a) => a.HasValue ? a.Value.ToString("0.#", c) + " A" : "unknown";
      if (IsAmd && !Pl1Watts.HasValue) {
        string amd = "PPT " + Watts(PptWatts) + "; TDC " + Amps(TdcAmps) + "; EDC " + Amps(EdcAmps);
        if (TjMax.HasValue)
          amd += "; thermal limit " + TjMax.Value.ToString("0", c) + " °C";
        return amd;
      }
      string text = "PL1 " + Watts(Pl1Watts) + (Pl1Enabled ? "" : " (disabled)");
      if (Pl1TimeWindowSeconds.HasValue)
        text += ", tau " + Pl1TimeWindowSeconds.Value.ToString("0.##", c) + " s";
      text += "; PL2 " + Watts(Pl2Watts) + (Pl2Enabled ? "" : " (disabled)");
      if (TdpWatts.HasValue)
        text += "; TDP " + Watts(TdpWatts);
      if (CurrentLimitAmps.HasValue)
        text += "; IccMax " + CurrentLimitAmps.Value.ToString("0.##", c) + " A";
      if (TjMax.HasValue)
        text += "; TjMax " + TjMax.Value.ToString("0", c) + " °C";
      if (TccOffset.HasValue && TccOffset.Value > 0)
        text += " (TCC offset " + TccOffset.Value.ToString(c) + " °C)";
      if (Locked)
        text += "; locked";
      return text;
    }
  }

  /// <summary>Processor facts beyond sensors, for reports and recordings.</summary>
  [CLSCompliant(false)]
  public interface ICpuDetails {

    /// <summary>The loaded microcode revision, or null when unknown.</summary>
    uint? MicrocodeRevision { get; }

    /// <summary>A copy of the current power limits, or null without access.</summary>
    CpuPowerLimits? PowerLimits { get; }
  }

  internal static class Microcode {

    /// <summary>
    /// The revision Windows loaded, from the registry. Reading it from the
    /// processor needs an MSR write first (IA32_BIOS_SIGN_ID), which the
    /// signed PawnIO module does not allow; this needs no driver at all.
    /// </summary>
    public static uint? ReadRevision() {
      try {
        object? value = Registry.GetValue(
          @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
          "Update Revision", null);
        return value is byte[] bytes ? Decode(bytes) : null;
      } catch (Exception) {
        return null;
      }
    }

    /// <summary>The value is 8 bytes with the revision in the upper half, or just 4.</summary>
    internal static uint? Decode(byte[] bytes) {
      uint revision;
      if (bytes.Length >= 8)
        revision = BitConverter.ToUInt32(bytes, 4) != 0
          ? BitConverter.ToUInt32(bytes, 4) : BitConverter.ToUInt32(bytes, 0);
      else if (bytes.Length >= 4)
        revision = BitConverter.ToUInt32(bytes, 0);
      else
        return null;
      return revision == 0 ? null : revision;
    }

    public static string Format(uint revision) {
      return "0x" + revision.ToString("X", CultureInfo.InvariantCulture);
    }
  }
}
