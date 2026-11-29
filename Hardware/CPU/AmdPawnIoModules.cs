/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using OpenHardwareMonitor.Hardware.LowLevel;

namespace OpenHardwareMonitor.Hardware.CPU {

  /// <summary>
  /// The functions of the AMDFamily17 PawnIO module (families 17h to 1Ah),
  /// after LibreHardwareMonitor's PawnIo/AmdFamily17.cs. Every call reports
  /// failure instead of throwing: a refused read is normal (the MSR is not
  /// on the module's whitelist, or the module is not loaded).
  /// </summary>
  internal sealed class AmdFamily17Module {

    private readonly IPawnIoModule module;

    public AmdFamily17Module(IPawnIoModule module) {
      this.module = module ?? throw new ArgumentNullException(nameof(module));
    }

    // A sensor update reads several registers per core: one pair of
    // buffers per thread instead of two new arrays per read.
    [ThreadStatic] private static ulong[]? input;
    [ThreadStatic] private static ulong[]? output;

    private static ulong[] Input(ulong value) {
      ulong[] buffer = input ??= new ulong[1];
      buffer[0] = value;
      return buffer;
    }

    private static ulong[] Output() {
      ulong[] buffer = output ??= new ulong[1];
      buffer[0] = 0;
      return buffer;
    }

    public bool TryReadMsr(uint index, out ulong value) {
      ulong[] result = Output();
      bool ok = module.Execute("ioctl_read_msr", Input(index), result, out _);
      value = ok ? result[0] : 0;
      return ok;
    }

    /// <summary>
    /// Reads a register of the System Management Network through the data
    /// fabric's index/data pair. The caller should hold the PCI bus mutex.
    /// </summary>
    public bool TryReadSmn(uint address, out uint value) {
      ulong[] result = Output();
      bool ok = module.Execute("ioctl_read_smn", Input(address), result, out _);
      value = ok ? (uint)result[0] : 0;
      return ok;
    }
  }

  /// <summary>
  /// The functions of the AMDFamily10 PawnIO module (families 10h to 16h),
  /// after LibreHardwareMonitor's PawnIo/AmdFamily10.cs.
  /// </summary>
  internal sealed class AmdFamily10Module {

    private readonly IPawnIoModule module;

    public AmdFamily10Module(IPawnIoModule module) {
      this.module = module ?? throw new ArgumentNullException(nameof(module));
    }

    /// <summary>
    /// The module counts "CPU clocks not halted" over one operating-system
    /// tick with boost disabled and returns the count together with the
    /// COFVID status, from which the bus clock follows. It saves and
    /// restores the performance counter itself, so no MSR writes are needed
    /// here (the old code wrote HWCR and PERF_CTL directly).
    /// </summary>
    public bool TryMeasureTscMultiplier(out ulong countsPerTick, out uint cofVid) {
      ulong[] output = new ulong[2];
      bool ok = module.Execute("ioctl_measure_tsc_multiplier", Array.Empty<ulong>(),
        output, out _);
      countsPerTick = ok ? output[0] : 0;
      cofVid = ok ? (uint)output[1] : 0;
      return ok;
    }

    public bool TryReadCstateResidency(out byte first, out byte second) {
      ulong[] output = new ulong[2];
      bool ok = module.Execute("ioctl_read_cstate_residency", Array.Empty<ulong>(),
        output, out _);
      first = ok ? (byte)output[0] : (byte)0;
      second = ok ? (byte)output[1] : (byte)0;
      return ok;
    }

    /// <summary>
    /// Reads a register of the processor's miscellaneous control function
    /// (PCI 0:18h+<paramref name="processor"/>.3). The module allows only
    /// 0x00, 0xA4 (reported temperature) and 0xD4 (clock power timing).
    /// </summary>
    public bool TryReadMiscCtl(int processor, uint offset, out uint value) {
      ulong[] output = new ulong[1];
      bool ok = module.Execute("ioctl_read_miscctl",
        new ulong[] { (ulong)processor, offset }, output, out _);
      value = ok ? (uint)output[0] : 0;
      return ok;
    }

    /// <summary>
    /// The family 15h models 60h-7Fh SMU temperature register; the module
    /// accepts no other address.
    /// </summary>
    public bool TryReadSmu(uint address, out uint value) {
      ulong[] output = new ulong[1];
      bool ok = module.Execute("ioctl_read_smu", new ulong[] { address }, output, out _);
      value = ok ? (uint)output[0] : 0;
      return ok;
    }
  }

  /// <summary>
  /// The functions of the AMDFamily0F PawnIO module, after
  /// LibreHardwareMonitor's PawnIo/AmdFamily0F.cs.
  /// </summary>
  internal sealed class AmdFamily0FModule {

    private readonly IPawnIoModule module;

    public AmdFamily0FModule(IPawnIoModule module) {
      this.module = module ?? throw new ArgumentNullException(nameof(module));
    }

    /// <summary>
    /// The THERMTRIP status register of <paramref name="core"/> (0 or 1) of
    /// processor <paramref name="processor"/> (0 or 1). The module selects
    /// the core itself, including the swapped selection of revision F and G.
    /// </summary>
    public bool TryGetThermtrip(int processor, int core, out uint value) {
      ulong[] output = new ulong[1];
      bool ok = module.Execute("ioctl_get_thermtrip",
        new ulong[] { (ulong)processor, (ulong)core }, output, out _);
      value = ok ? (uint)output[0] : 0;
      return ok;
    }
  }

  /// <summary>
  /// The functions of the RyzenSMU PawnIO module, after
  /// LibreHardwareMonitor's PawnIo/RyzenSmu.cs. Only reads are used: the
  /// module can also send arbitrary SMU commands and write SMU registers,
  /// which this application never does.
  /// </summary>
  internal sealed class RyzenSmuModule : IDisposable {

    private readonly IPawnIoModule module;

    public RyzenSmuModule(IPawnIoModule module) {
      this.module = module ?? throw new ArgumentNullException(nameof(module));
    }

    public bool TryGetCodeName(out int codeName) {
      ulong[] output = new ulong[1];
      bool ok = module.Execute("ioctl_get_code_name", Array.Empty<ulong>(), output, out _);
      codeName = ok ? unchecked((int)(long)output[0]) : -1;
      return ok;
    }

    public bool TryGetSmuVersion(out uint version) {
      ulong[] output = new ulong[1];
      bool ok = module.Execute("ioctl_get_smu_version", Array.Empty<ulong>(), output, out _);
      version = ok ? (uint)output[0] : 0;
      return ok;
    }

    public bool TryResolvePmTable(out uint version, out ulong tableBase) {
      ulong[] output = new ulong[2];
      bool ok = module.Execute("ioctl_resolve_pm_table", Array.Empty<ulong>(), output, out _);
      version = ok ? (uint)output[0] : 0;
      tableBase = ok ? output[1] : 0;
      return ok;
    }

    /// <summary>Asks the SMU to copy its current power table to memory.</summary>
    public bool TryUpdatePmTable() {
      return module.Execute("ioctl_update_pm_table", Array.Empty<ulong>(),
        Array.Empty<ulong>(), out _);
    }

    /// <summary>Reads <paramref name="qwords"/> 64-bit words of the table.</summary>
    public bool TryReadPmTable(int qwords, out ulong[] table) {
      table = new ulong[qwords];
      return qwords > 0 &&
        module.Execute("ioctl_read_pm_table", Array.Empty<ulong>(), table, out _);
    }

    public void Dispose() {
      module.Dispose();
    }
  }
}
