/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2009-2010 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Threading;
using OpenHardwareMonitor.Hardware.LowLevel;

namespace OpenHardwareMonitor.Hardware.CPU {

  /// <summary>
  /// Common ground of the AMD processor families. Everything below the MSRs
  /// (PCI configuration of the northbridge, SMN, the SMU) is reached through
  /// the family's PawnIO module, which performs the PCI accesses itself: no
  /// PawnIO module offers raw PCI configuration space.
  /// </summary>
  internal abstract class AMDCPU : GenericCPU {

    public AMDCPU(int processorIndex, CPUID[][] cpuid, ISettings settings)
      : base(processorIndex, cpuid, settings) { }

    /// <summary>
    /// The family module loaded by the low-level backend, or null. Owned by
    /// <see cref="Ring0"/>.
    /// </summary>
    protected static IPawnIoModule CpuModule {
      get { return Ring0.CpuModule; }
    }

    /// <summary>
    /// Runs the per-core reads in <paramref name="perCore"/> on each core in
    /// turn, at the highest thread priority so a fully loaded core lets the
    /// reader run at once (see IntelCPU.Update), and restores the affinity
    /// and priority afterwards.
    /// </summary>
    protected void ForEachCore(Action<int> perCore) {
      ForEachThread((core, thread) => {
        if (thread == 0)
          perCore(core);
      }, false);
    }

    /// <summary>
    /// Like <see cref="ForEachCore"/>, but visits every hardware thread of
    /// every core when <paramref name="allThreads"/> is set.
    /// </summary>
    protected void ForEachThread(Action<int, int> perThread, bool allThreads = true) {
      bool pinned = false;
      GroupAffinity original = GroupAffinity.Undefined;
      Thread thread = Thread.CurrentThread;
      ThreadPriority priority = thread.Priority;
      thread.Priority = ThreadPriority.Highest;
      try {
        for (int i = 0; i < cpuid.Length; i++) {
          int threads = allThreads ? cpuid[i].Length : Math.Min(1, cpuid[i].Length);
          for (int j = 0; j < threads; j++) {
            GroupAffinity previous = ThreadAffinity.Set(cpuid[i][j].Affinity);
            if (!pinned) {
              original = previous;
              pinned = true;
            }
            perThread(i, j);
          }
        }
      } finally {
        if (pinned)
          ThreadAffinity.Set(original);
        thread.Priority = priority;
      }
    }
  }
}
