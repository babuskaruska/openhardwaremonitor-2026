/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  Ported from LibreHardwareMonitor's Hardware/RyzenSMU.cs, which in turn
  follows https://gitlab.com/leogx9r/ryzen_smu and
  https://github.com/irusanov/SMUDebugTool.

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace OpenHardwareMonitor.Hardware.CPU {

  /// <summary>Processor code names, numbered as the RyzenSMU module returns them.</summary>
  internal enum SmuCodeName {
    Undefined = -1,
    Colfax, Renoir, Picasso, Matisse, Threadripper, CastlePeak, RavenRidge,
    RavenRidge2, SummitRidge, PinnacleRidge, Rembrandt, Vermeer, Vangogh,
    Cezanne, Milan, Dali, Raphael, GraniteRidge, Naples, FireFlight, Rome,
    Chagall, Lucienne, Phoenix, Phoenix2, Mendocino, Genoa, StormPeak,
    DragonRange, Mero, HawkPoint, StrixPoint, StrixHalo, KrackanPoint,
    KrackanPoint2, Turin, TurinD, Bergamo, ShimadaPeak, Carrizo, BristolRidge,
    StoneyRidge
  }

  /// <summary>What a power table entry means for limits and limit flags.</summary>
  internal enum SmuRole {
    None,
    PptLimit,
    Ppt,
    TdcLimit,
    Tdc,
    EdcLimit,
    Edc,
    ThermalLimit,
    Temperature
  }

  /// <summary>One sensor read from a fixed slot of the power table.</summary>
  internal readonly struct SmuSensorDefinition {
    public SmuSensorDefinition(int index, string name, SensorType type,
      SmuRole role = SmuRole.None) {
      Index = index;
      Name = name;
      Type = type;
      Role = role;
    }

    /// <summary>The slot, counted in 32-bit floats.</summary>
    public int Index { get; }
    public string Name { get; }
    public SensorType Type { get; }
    public SmuRole Role { get; }
  }

  /// <summary>Where the per-core blocks of a power table start.</summary>
  internal sealed class SmuPerCoreLayout {
    public SmuPerCoreLayout(int power, int voltage, int temperature, int frequency) {
      Power = power;
      Voltage = voltage;
      Temperature = temperature;
      Frequency = frequency;
    }

    public int Power { get; }
    public int Voltage { get; }
    public int Temperature { get; }
    public int Frequency { get; }
  }

  /// <summary>
  /// The Ryzen SMU's power table ("PM table"): a block of 32-bit floats the
  /// SMU firmware refreshes on request, with PPT/TDC/EDC values and limits,
  /// fabric and memory clocks and many more. Its layout differs per firmware
  /// table version and is only known for the versions listed here; for any
  /// other version the table is still read for the report, but no sensors
  /// are created.
  /// </summary>
  internal sealed class RyzenSmu : IDisposable {

    private static readonly Dictionary<uint, SmuSensorDefinition[]> layouts =
      new Dictionary<uint, SmuSensorDefinition[]> {
        {
          // Zen Raven Ridge APU.
          0x001E0004, new[] {
            new SmuSensorDefinition(7, "CPU TDC", SensorType.Current, SmuRole.Tdc),
            new SmuSensorDefinition(11, "CPU EDC", SensorType.Current, SmuRole.Edc),
            new SmuSensorDefinition(66, "CPU SoC", SensorType.Current),
            new SmuSensorDefinition(67, "CPU SoC", SensorType.Power),
            new SmuSensorDefinition(108, "CPU Core #1", SensorType.Temperature),
            new SmuSensorDefinition(109, "CPU Core #2", SensorType.Temperature),
            new SmuSensorDefinition(110, "CPU Core #3", SensorType.Temperature),
            new SmuSensorDefinition(111, "CPU Core #4", SensorType.Temperature),
            new SmuSensorDefinition(150, "CPU Graphics", SensorType.Voltage),
            new SmuSensorDefinition(151, "CPU Graphics", SensorType.Temperature),
            new SmuSensorDefinition(154, "CPU Graphics", SensorType.Clock),
            new SmuSensorDefinition(156, "CPU Graphics", SensorType.Load),
            new SmuSensorDefinition(166, "Fabric (FCLK)", SensorType.Clock),
            new SmuSensorDefinition(177, "Uncore (UCLK)", SensorType.Clock),
            new SmuSensorDefinition(178, "Memory (MCLK)", SensorType.Clock)
          }
        },
        {
          // Zen 2 (Matisse). The first ten slots are the limit/value pairs
          // PPT, TDC, THM, FIT and EDC (ryzen_smu's monitor_cpu); the values
          // that track the load are the "actual" ones at 15 and 21.
          0x00240903, new[] {
            new SmuSensorDefinition(0, "CPU PPT Limit", SensorType.Power, SmuRole.PptLimit),
            new SmuSensorDefinition(1, "CPU PPT", SensorType.Power, SmuRole.Ppt),
            new SmuSensorDefinition(2, "CPU TDC Limit", SensorType.Current, SmuRole.TdcLimit),
            new SmuSensorDefinition(4, "CPU Thermal Limit", SensorType.Temperature, SmuRole.ThermalLimit),
            new SmuSensorDefinition(8, "CPU EDC Limit", SensorType.Current, SmuRole.EdcLimit),
            new SmuSensorDefinition(15, "CPU TDC", SensorType.Current, SmuRole.Tdc),
            new SmuSensorDefinition(21, "CPU EDC", SensorType.Current, SmuRole.Edc),
            new SmuSensorDefinition(48, "Fabric (FCLK)", SensorType.Clock),
            new SmuSensorDefinition(50, "Uncore (UCLK)", SensorType.Clock),
            new SmuSensorDefinition(51, "Memory (MCLK)", SensorType.Clock),
            new SmuSensorDefinition(115, "CPU SoC", SensorType.Temperature)
          }
        },
        {
          // Zen 3 (Vermeer). EDC_VALUE (slot 9) needs post-processing per
          // core and is left out, as in LibreHardwareMonitor.
          0x00380805, new[] {
            new SmuSensorDefinition(0, "CPU PPT Limit", SensorType.Power, SmuRole.PptLimit),
            new SmuSensorDefinition(1, "CPU PPT", SensorType.Power, SmuRole.Ppt),
            new SmuSensorDefinition(2, "CPU TDC Limit", SensorType.Current, SmuRole.TdcLimit),
            new SmuSensorDefinition(3, "CPU TDC", SensorType.Current, SmuRole.Tdc),
            new SmuSensorDefinition(4, "CPU Thermal Limit", SensorType.Temperature, SmuRole.ThermalLimit),
            new SmuSensorDefinition(8, "CPU EDC Limit", SensorType.Current, SmuRole.EdcLimit),
            new SmuSensorDefinition(48, "Fabric (FCLK)", SensorType.Clock),
            new SmuSensorDefinition(50, "Uncore (UCLK)", SensorType.Clock),
            new SmuSensorDefinition(51, "Memory (MCLK)", SensorType.Clock),
            new SmuSensorDefinition(127, "CPU SoC", SensorType.Temperature)
          }
        },
        {
          // Zen 4 (Raphael).
          0x00540004, new[] {
            new SmuSensorDefinition(3, "CPU PPT", SensorType.Power, SmuRole.Ppt),
            new SmuSensorDefinition(11, "CPU Package (SMU)", SensorType.Temperature, SmuRole.Temperature),
            new SmuSensorDefinition(20, "CPU Cores (SMU)", SensorType.Power),
            new SmuSensorDefinition(21, "CPU SoC", SensorType.Power),
            new SmuSensorDefinition(22, "CPU Misc", SensorType.Power),
            new SmuSensorDefinition(26, "CPU Total (SMU)", SensorType.Power),
            new SmuSensorDefinition(47, "VDDCR", SensorType.Voltage),
            new SmuSensorDefinition(48, "CPU TDC", SensorType.Current, SmuRole.Tdc),
            new SmuSensorDefinition(49, "CPU EDC", SensorType.Current, SmuRole.Edc),
            new SmuSensorDefinition(52, "VDDCR SoC", SensorType.Voltage),
            new SmuSensorDefinition(57, "VDD Misc", SensorType.Voltage),
            new SmuSensorDefinition(70, "Fabric (FCLK)", SensorType.Clock),
            new SmuSensorDefinition(74, "Uncore (UCLK)", SensorType.Clock),
            new SmuSensorDefinition(78, "Memory (MCLK)", SensorType.Clock),
            new SmuSensorDefinition(211, "CPU IOD Hotspot", SensorType.Temperature),
            new SmuSensorDefinition(268, "LDO VDD", SensorType.Voltage),
            new SmuSensorDefinition(539, "CPU L3 (CCD1)", SensorType.Temperature),
            new SmuSensorDefinition(540, "CPU L3 (CCD2)", SensorType.Temperature)
          }
        },
        {
          // Zen 5 (Granite Ridge). LibreHardwareMonitor also lists slots 52,
          // 57 and 62 as temperatures named after voltage rails; their
          // meaning is unclear, so they are left out.
          0x00621202, new[] {
            new SmuSensorDefinition(0, "CPU PPT Limit", SensorType.Power, SmuRole.PptLimit),
            new SmuSensorDefinition(1, "CPU PPT", SensorType.Power, SmuRole.Ppt),
            new SmuSensorDefinition(2, "CPU PPT Fast Limit", SensorType.Power),
            new SmuSensorDefinition(3, "CPU PPT Slow", SensorType.Power),
            new SmuSensorDefinition(8, "CPU TDC Limit", SensorType.Current, SmuRole.TdcLimit),
            new SmuSensorDefinition(9, "CPU TDC", SensorType.Current, SmuRole.Tdc),
            new SmuSensorDefinition(10, "CPU Thermal Limit", SensorType.Temperature, SmuRole.ThermalLimit),
            new SmuSensorDefinition(11, "CPU Package (SMU)", SensorType.Temperature, SmuRole.Temperature),
            new SmuSensorDefinition(21, "CPU SoC", SensorType.Power),
            new SmuSensorDefinition(26, "CPU PPT Fast", SensorType.Power),
            new SmuSensorDefinition(51, "CPU EDC", SensorType.Current, SmuRole.Edc),
            new SmuSensorDefinition(54, "CPU SoC", SensorType.Voltage),
            new SmuSensorDefinition(55, "CPU SoC", SensorType.Current),
            new SmuSensorDefinition(58, "VDD Misc", SensorType.Voltage),
            new SmuSensorDefinition(63, "CPU EDC Limit", SensorType.Current, SmuRole.EdcLimit),
            new SmuSensorDefinition(71, "Fabric (FCLK)", SensorType.Clock),
            new SmuSensorDefinition(75, "Uncore (UCLK)", SensorType.Clock),
            new SmuSensorDefinition(79, "Memory (MCLK)", SensorType.Clock),
            new SmuSensorDefinition(83, "VDDCR SoC", SensorType.Voltage),
            new SmuSensorDefinition(259, "CLDO VDDG IOD", SensorType.Voltage),
            new SmuSensorDefinition(261, "CLDO VDDG CCD", SensorType.Voltage),
            new SmuSensorDefinition(269, "CLDO VDDP", SensorType.Voltage),
            new SmuSensorDefinition(595, "CPU L3 (CCD1)", SensorType.Temperature),
            new SmuSensorDefinition(596, "CPU L3 (CCD2)", SensorType.Temperature)
          }
        }
      };

    private static readonly SmuSensorDefinition[] noSensors = new SmuSensorDefinition[0];

    private readonly object sync = new object();
    private readonly RyzenSmuModule? module;
    private readonly string? initializationError;

    /// <summary>For tests and processors without the module.</summary>
    internal RyzenSmu(RyzenSmuModule? module) {
      this.module = module;
      if (module == null) {
        initializationError = "The RyzenSMU module is not loaded.";
        return;
      }

      if (!module.TryGetCodeName(out int codeName)) {
        initializationError = "The code name could not be read.";
        return;
      }
      CodeName = Enum.IsDefined(typeof(SmuCodeName), codeName)
        ? (SmuCodeName)codeName : SmuCodeName.Undefined;

      if (module.TryGetSmuVersion(out uint smuVersion))
        SmuVersion = smuVersion;

      uint version = 0;
      ulong tableBase = 0;
      if (!WithPciBus(() => module.TryResolvePmTable(out version, out tableBase),
        out bool resolved) || !resolved) {
        initializationError = "The power table could not be located.";
        return;
      }
      PmTableVersion = version;
      PmTableBase = tableBase;
      PmTableSize = GetTableSize(CodeName, PmTableVersion);
      if (PmTableSize == 0)
        initializationError = "The size of power table version 0x" +
          PmTableVersion.ToString("X8", CultureInfo.InvariantCulture) + " is unknown.";
    }

    public SmuCodeName CodeName { get; } = SmuCodeName.Undefined;

    /// <summary>The SMU firmware version, 0 when unknown.</summary>
    public uint SmuVersion { get; }

    public uint PmTableVersion { get; }

    public ulong PmTableBase { get; }

    /// <summary>Size of the table in bytes, 0 when it cannot be read.</summary>
    public uint PmTableSize { get; }

    public bool CanReadTable {
      get { return module != null && PmTableSize > 0; }
    }

    /// <summary>The sensors of this table version (empty when unknown).</summary>
    public IReadOnlyList<SmuSensorDefinition> Sensors {
      get { return CanReadTable ? GetLayout(PmTableVersion) : noSensors; }
    }

    public SmuPerCoreLayout? PerCoreLayout {
      get { return CanReadTable ? GetPerCoreLayout(PmTableVersion) : null; }
    }

    /// <summary>"Granite Ridge"-style display name, or null.</summary>
    public string? CodeNameText {
      get { return FormatCodeName(CodeName); }
    }

    public static IReadOnlyList<SmuSensorDefinition> GetLayout(uint version) {
      return layouts.TryGetValue(version, out SmuSensorDefinition[]? layout)
        ? layout : noSensors;
    }

    /// <summary>Table versions with a known layout.</summary>
    public static IEnumerable<uint> KnownLayoutVersions {
      get { return layouts.Keys; }
    }

    // One instance: this is asked for on every update.
    private static readonly SmuPerCoreLayout graniteRidgePerCore =
      new SmuPerCoreLayout(power: 301, voltage: 317, temperature: 333, frequency: 349);

    public static SmuPerCoreLayout? GetPerCoreLayout(uint version) {
      switch (version) {
        case 0x00621202:
          return graniteRidgePerCore;
        default:
          return null;
      }
    }

    public static string? FormatCodeName(SmuCodeName codeName) {
      if (codeName == SmuCodeName.Undefined)
        return null;
      string text = codeName.ToString();
      StringBuilder result = new StringBuilder();
      for (int i = 0; i < text.Length; i++) {
        if (i > 0 && (char.IsUpper(text[i]) || char.IsDigit(text[i])) &&
          !char.IsDigit(text[i - 1]))
          result.Append(' ');
        result.Append(text[i]);
      }
      return result.ToString();
    }

    /// <summary>
    /// The table size in bytes for a code name and table version, as
    /// LibreHardwareMonitor knows them; 0 when unknown.
    /// </summary>
    public static uint GetTableSize(SmuCodeName codeName, uint version) {
      switch (codeName) {
        case SmuCodeName.Matisse:
          switch (version) {
            case 0x240902: return 0x514;
            case 0x240903: return 0x518;
            case 0x240802: return 0x7E0;
            case 0x240803: return 0x7E4;
            default: return 0;
          }
        case SmuCodeName.Vermeer:
          switch (version) {
            case 0x2D0903: return 0x594;
            case 0x380904: return 0x5A4;
            case 0x380905: return 0x5D0;
            case 0x2D0803: return 0x894;
            case 0x380804: return 0x8A4;
            case 0x380805: return 0x8F0;
            default: return 0;
          }
        case SmuCodeName.Renoir:
          switch (version) {
            case 0x370000: return 0x794;
            case 0x370001: return 0x884;
            case 0x370002:
            case 0x370003: return 0x88C;
            case 0x370004: return 0x8AC;
            case 0x370005: return 0x8C8;
            default: return 0;
          }
        case SmuCodeName.Cezanne:
          return version == 0x400005 ? 0x944u : 0;
        case SmuCodeName.Picasso:
        case SmuCodeName.RavenRidge:
        case SmuCodeName.RavenRidge2:
          return 0x608 + 0xA4;
        case SmuCodeName.Raphael:
          switch (version) {
            case 0x00540004: return 0x948;
            case 0x00540104: return 0x950;
            default: return 0;
          }
        case SmuCodeName.GraniteRidge:
          return version == 0x00621202 ? 0x994u : 0;
        default:
          return 0;
      }
    }

    /// <summary>The table as floats; the module returns it in 64-bit words.</summary>
    public static float[] Decode(ulong[] raw, uint sizeBytes) {
      int count = (int)Math.Min(sizeBytes / 4, (ulong)raw.Length * 2);
      float[] table = new float[count];
      Buffer.BlockCopy(raw, 0, table, 0, count * 4);
      return table;
    }

    /// <summary>
    /// Refreshes and reads the table, or returns null. Like
    /// LibreHardwareMonitor it tries twice when the first slot reads zero,
    /// which happens while the SMU is still writing the table.
    /// </summary>
    public float[]? ReadTable() {
      if (!CanReadTable)
        return null;
      float[]? table = null;
      for (int attempt = 0; attempt < 2; attempt++) {
        table = ReadTableOnce();
        if (table != null && table.Length > 0 && table[0] != 0)
          return table;
      }
      return table;
    }

    private float[]? ReadTableOnce() {
      RyzenSmuModule smu = module!;
      int qwords = (int)((PmTableSize + 7) / 8);
      bool ok = WithPciBus(() => {
        if (!smu.TryUpdatePmTable())
          return null;
        return smu.TryReadPmTable(qwords, out ulong[] raw) ? raw : null;
      }, out ulong[]? result);
      return ok && result != null ? Decode(result, PmTableSize) : null;
    }

    private bool WithPciBus<T>(Func<T> action, out T result) {
      lock (sync) {
        if (!Ring0.WaitPciBusMutex(50)) {
          result = default!;
          return false;
        }
        try {
          result = action();
          return true;
        } finally {
          Ring0.ReleasePciBusMutex();
        }
      }
    }

    public string GetReport() {
      CultureInfo c = CultureInfo.InvariantCulture;
      StringBuilder r = new StringBuilder();
      r.AppendLine("Ryzen SMU");
      r.AppendLine();
      r.AppendLine(" Code name: " + (CodeNameText ?? "unknown"));
      if (SmuVersion != 0)
        r.AppendLine(" SMU version: " + ((SmuVersion >> 16) & 0xFF).ToString(c) + "." +
          ((SmuVersion >> 8) & 0xFF).ToString(c) + "." + (SmuVersion & 0xFF).ToString(c));
      r.AppendLine(" PM table version: 0x" + PmTableVersion.ToString("X8", c));
      r.AppendLine(" PM table layout known: " + (GetLayout(PmTableVersion).Count > 0));
      if (initializationError != null) {
        r.AppendLine(" " + initializationError);
        r.AppendLine();
        return r.ToString();
      }
      r.AppendLine(" PM table size: 0x" + PmTableSize.ToString("X3", c));
      r.AppendLine();
      float[]? table = ReadTable();
      if (table == null) {
        r.AppendLine(" The power table could not be read.");
      } else {
        r.AppendLine("  Idx  Offset  Value");
        for (int i = 0; i < table.Length; i++)
          r.AppendLine(" " + i.ToString(c).PadLeft(4) + "   0x" + (i * 4).ToString("X3", c) +
            "  " + table[i].ToString("R", c));
      }
      r.AppendLine();
      return r.ToString();
    }

    public void Dispose() {
      module?.Dispose();
    }
  }
}
