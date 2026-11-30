/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using OpenHardwareMonitor.Hardware.CPU;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>One logical processor (hardware thread) as the operating system numbers it.</summary>
  internal sealed class LogicalProcessor {
    /// <summary>0-based, ordered by processor group, then by number in the group.</summary>
    public int Index;
    public ushort Group;
    /// <summary>Bit in the group's affinity mask.</summary>
    public int Number;
    /// <summary>Index into <see cref="CpuTopology.Cores"/>.</summary>
    public int Core;
    /// <summary>0 for the first thread of a core, 1 for its SMT sibling.</summary>
    public int Sibling;
    /// <summary>Initial APIC id, when it could be read (Windows hardware error records name it).</summary>
    public uint? ApicId;

    public GroupAffinity Affinity => GroupAffinity.Single(Group, Number);
  }

  /// <summary>One physical core and its hardware threads.</summary>
  internal sealed class PhysicalCore {
    public int Index;
    /// <summary>"P-Core #3", "E-Core #1" or "CPU Core #5", like the sensor names.</summary>
    public string Label = "";
    public CoreType Type;
    /// <summary>The operating system's efficiency class: higher is faster.</summary>
    public int EfficiencyClass;
    public readonly List<LogicalProcessor> Threads = new List<LogicalProcessor>();

    /// <summary>"P", "E" or "" on a processor with one kind of core.</summary>
    public string TypeLetter => Type == CoreType.Performance ? "P" : Type == CoreType.Efficiency ? "E" : "";
  }

  /// <summary>
  /// Which logical processors belong to which core, and which cores are
  /// performance or efficiency cores, read from the operating system
  /// (GetLogicalProcessorInformationEx). Cores are numbered per kind in the
  /// operating system's order, which matches the per-core sensor names.
  /// </summary>
  internal sealed class CpuTopology {

    private CpuTopology(List<PhysicalCore> cores, List<LogicalProcessor> logical) {
      Cores = cores;
      Logical = logical;
    }

    public IReadOnlyList<PhysicalCore> Cores { get; }
    public IReadOnlyList<LogicalProcessor> Logical { get; }

    public bool IsHybrid {
      get {
        foreach (PhysicalCore c in Cores)
          if (c.Type == CoreType.Efficiency)
            return true;
        return false;
      }
    }

    /// <summary>"P-Core #3 (logical processor 5)".</summary>
    public string Describe(int logicalIndex) {
      if (logicalIndex < 0 || logicalIndex >= Logical.Count)
        return TrF("logical processor {0}", logicalIndex.ToString(CultureInfo.InvariantCulture));
      LogicalProcessor p = Logical[logicalIndex];
      return TrF("{0} (logical processor {1})", Cores[p.Core].Label, p.Index.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>The logical processor with this APIC id, or -1.</summary>
    public int FindByApicId(uint apicId) {
      foreach (LogicalProcessor p in Logical)
        if (p.ApicId == apicId)
          return p.Index;
      return -1;
    }

    private static CpuTopology? current;
    private static readonly object currentSync = new object();

    /// <summary>The topology of this PC, read once.</summary>
    public static CpuTopology Current {
      get {
        lock (currentSync) {
          if (current == null) {
            current = TryRead() ?? Fallback(Environment.ProcessorCount);
            ReadApicIds(current);
          }
          return current;
        }
      }
    }

    /// <summary>One core per logical processor in group 0 (when the system information cannot be read).</summary>
    internal static CpuTopology Fallback(int count) {
      count = Math.Max(1, Math.Min(64, count));
      var cores = new List<PhysicalCore>();
      var logical = new List<LogicalProcessor>();
      for (int i = 0; i < count; i++) {
        var core = new PhysicalCore { Index = i, Label = "CPU Core #" + (i + 1).ToString(CultureInfo.InvariantCulture) };
        var p = new LogicalProcessor { Index = i, Group = 0, Number = i, Core = i };
        core.Threads.Add(p);
        cores.Add(core);
        logical.Add(p);
      }
      return new CpuTopology(cores, logical);
    }

    private static CpuTopology? TryRead() {
      if (!System.OperatingSystem.IsWindows())
        return null;
      try {
        uint length = 0;
        NativeMethods.GetLogicalProcessorInformationEx(RelationProcessorCore, null, ref length);
        if (length == 0)
          return null;
        byte[] buffer = new byte[length];
        if (!NativeMethods.GetLogicalProcessorInformationEx(RelationProcessorCore, buffer, ref length))
          return null;
        return Parse(buffer, (int)length);
      } catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) {
        return null;
      }
    }

    private const int RelationProcessorCore = 0;

    /// <summary>
    /// Parses SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX records of the
    /// RelationProcessorCore kind: relationship (4), size (4), then
    /// PROCESSOR_RELATIONSHIP: flags (1), efficiency class (1), 20 reserved,
    /// group count (2) and GROUP_AFFINITY entries of 16 bytes (mask 8, group 2, 6 reserved) from offset 32.
    /// </summary>
    internal static CpuTopology? Parse(byte[] buffer, int length) {
      var raw = new List<(int EfficiencyClass, List<(ushort Group, int Number)> Threads)>();
      int offset = 0;
      while (offset + 32 <= length) {
        int relationship = BitConverter.ToInt32(buffer, offset);
        int size = BitConverter.ToInt32(buffer, offset + 4);
        if (size <= 0 || offset + size > length)
          break;
        if (relationship == RelationProcessorCore) {
          int efficiency = buffer[offset + 9];
          int groupCount = BitConverter.ToUInt16(buffer, offset + 30);
          var threads = new List<(ushort, int)>();
          for (int g = 0; g < groupCount; g++) {
            int at = offset + 32 + 16 * g;
            if (at + 16 > offset + size)
              break;
            ulong mask = BitConverter.ToUInt64(buffer, at);
            ushort group = BitConverter.ToUInt16(buffer, at + 8);
            for (int bit = 0; bit < 64; bit++)
              if ((mask & (1UL << bit)) != 0)
                threads.Add((group, bit));
          }
          if (threads.Count > 0)
            raw.Add((efficiency, threads));
        }
        offset += size;
      }
      if (raw.Count == 0)
        return null;

      // Logical indices follow the group and number order.
      var all = new List<(ushort Group, int Number)>();
      foreach (var r in raw)
        all.AddRange(r.Threads);
      all.Sort((a, b) => a.Group != b.Group ? a.Group.CompareTo(b.Group) : a.Number.CompareTo(b.Number));
      var indexOf = new Dictionary<(ushort, int), int>();
      for (int i = 0; i < all.Count; i++)
        indexOf[all[i]] = i;

      // Cores in the order of their first logical processor.
      raw.Sort((a, b) => indexOf[a.Threads[0]].CompareTo(indexOf[b.Threads[0]]));

      int minClass = int.MaxValue, maxClass = int.MinValue;
      foreach (var r in raw) {
        minClass = Math.Min(minClass, r.EfficiencyClass);
        maxClass = Math.Max(maxClass, r.EfficiencyClass);
      }
      bool hybrid = maxClass > minClass;

      var cores = new List<PhysicalCore>();
      var logical = new LogicalProcessor[all.Count];
      int performance = 0, efficiencyCount = 0;
      foreach (var r in raw) {
        var core = new PhysicalCore { Index = cores.Count, EfficiencyClass = r.EfficiencyClass };
        if (hybrid) {
          core.Type = r.EfficiencyClass == maxClass ? CoreType.Performance : CoreType.Efficiency;
          core.Label = core.Type == CoreType.Performance
            ? "P-Core #" + (++performance).ToString(CultureInfo.InvariantCulture)
            : "E-Core #" + (++efficiencyCount).ToString(CultureInfo.InvariantCulture);
        } else {
          core.Label = "CPU Core #" + (core.Index + 1).ToString(CultureInfo.InvariantCulture);
        }
        var sorted = new List<(ushort Group, int Number)>(r.Threads);
        sorted.Sort((a, b) => indexOf[a].CompareTo(indexOf[b]));
        for (int s = 0; s < sorted.Count; s++) {
          var p = new LogicalProcessor {
            Index = indexOf[sorted[s]], Group = sorted[s].Group, Number = sorted[s].Number,
            Core = core.Index, Sibling = s
          };
          logical[p.Index] = p;
          core.Threads.Add(p);
        }
        cores.Add(core);
      }
      return new CpuTopology(cores, new List<LogicalProcessor>(logical));
    }

    private static void ReadApicIds(CpuTopology topology) {
      if (!CpuInstructions.IsAvailable)
        return;
      foreach (LogicalProcessor p in topology.Logical) {
        try {
          CPUID? id = CPUID.Get(p.Group, p.Number);
          if (id != null)
            p.ApicId = id.ApicId;
        } catch (Exception) {
          // The APIC id only helps name the core in a hardware error record.
        }
      }
    }

    private static class NativeMethods {
      [DllImport("kernel32.dll", SetLastError = true)]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool GetLogicalProcessorInformationEx(int relationshipType,
        byte[]? buffer, ref uint returnedLength);
    }
  }
}
