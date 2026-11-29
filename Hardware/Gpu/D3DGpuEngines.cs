/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OpenHardwareMonitor.Hardware.Gpu {

  /// <summary>
  /// Engine loads and video memory of one graphics adapter from the Windows
  /// graphics kernel, added to the sensors of a GPU. Engines that share a
  /// name (a GPU often has several copy engines) are shown as one sensor
  /// with the load of the busiest. The update allocates nothing: it reuses
  /// one native buffer and only needs the adapter LUID, no open handle.
  ///
  /// Each statistics query costs about 0.2 ms on current NVIDIA drivers, and
  /// a GPU has a dozen or more engine nodes, so querying all of them every
  /// second was the most expensive sensor reading of the application. Nodes
  /// that were idle at their last reading are therefore read only on every
  /// <see cref="FullScanInterval"/>th update; busy nodes, and every node on
  /// those updates, are read each time. A node that wakes up is noticed
  /// within that interval, and its first load is the average since it was
  /// last read, so no work goes uncounted. Video memory is read every
  /// update where it is the GPU's only memory reading, and every
  /// <see cref="SharedMemoryInterval"/>th update where the vendor reports it.
  /// </summary>
  internal sealed class D3DGpuEngines {

    /// <summary>Every how many updates idle engine nodes are read.</summary>
    public const int FullScanInterval = 4;

    /// <summary>Every how many updates memory is read next to a vendor memory sensor.</summary>
    public const int SharedMemoryInterval = 3;

    private readonly uint luidLow;
    private readonly int luidHigh;
    private readonly int segmentCount;
    private readonly int[] nodeIds;
    private readonly int[] nodeGroup;
    private readonly long[] previousRunning;
    private readonly long[] previousTime;
    private readonly bool[] idle;
    private readonly int memoryInterval;
    private int updates;
    private readonly float[] groupLoad;
    private readonly Sensor[] engines;
    private readonly Sensor? total;
    private readonly Sensor dedicatedUsed;
    private readonly Sensor sharedUsed;
    private readonly Sensor? sharedTotal;
    private readonly Sensor? dedicatedTotal;
    private readonly Action<ISensor> activate;
    private IntPtr buffer;
    private bool primed;

    /// <param name="hardware">The GPU the sensors belong to.</param>
    /// <param name="adapter">The matching adapter.</param>
    /// <param name="activate">Activates a sensor on the GPU.</param>
    /// <param name="loadIndex">First free index for load sensors.</param>
    /// <param name="dataIndex">First free index for SmallData sensors.</param>
    /// <param name="withTotal">
    /// Also add "GPU Core" load, the busiest engine, as Task Manager shows it;
    /// for GPUs without a vendor load sensor.
    /// </param>
    /// <param name="withTotals">
    /// Also show the dedicated and shared memory sizes, for GPUs without a
    /// vendor memory sensor.
    /// </param>
    public D3DGpuEngines(Hardware hardware, D3DAdapter adapter, ISettings settings,
      Action<ISensor> activate, int loadIndex, int dataIndex, bool withTotal,
      bool withTotals)
    {
      this.activate = activate;
      luidLow = adapter.LuidLow;
      luidHigh = adapter.LuidHigh;
      segmentCount = adapter.SegmentCount;

      // Group the engines by name, in name order so indices stay stable.
      SortedDictionary<string, List<int>> groups =
        new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
      foreach (D3DNode node in adapter.Nodes) {
        if (!groups.TryGetValue(node.Name, out List<int>? ids))
          groups.Add(node.Name, ids = new List<int>());
        ids.Add(node.Id);
      }

      if (withTotal)
        total = new Sensor("GPU Core", loadIndex++, SensorType.Load, hardware, settings);

      engines = new Sensor[groups.Count];
      groupLoad = new float[groups.Count];
      nodeIds = new int[adapter.Nodes.Length];
      nodeGroup = new int[adapter.Nodes.Length];
      previousRunning = new long[adapter.Nodes.Length];
      previousTime = new long[adapter.Nodes.Length];
      idle = new bool[adapter.Nodes.Length];
      memoryInterval = withTotals ? 1 : SharedMemoryInterval;
      int group = 0, n = 0;
      foreach (KeyValuePair<string, List<int>> pair in groups) {
        engines[group] = new Sensor(pair.Key, loadIndex + group,
          !D3DDisplayDevice.IsPrimaryEngine(pair.Key), SensorType.Load, hardware,
          null, settings);
        foreach (int id in pair.Value) {
          nodeIds[n] = id;
          nodeGroup[n] = group;
          n++;
        }
        group++;
      }

      dedicatedUsed = new Sensor("D3D Dedicated Memory Used", dataIndex++,
        SensorType.SmallData, hardware, settings);
      sharedUsed = new Sensor("D3D Shared Memory Used", dataIndex++,
        SensorType.SmallData, hardware, settings);
      if (withTotals && adapter.DedicatedVideoMemory > 0) {
        dedicatedTotal = new Sensor("D3D Dedicated Memory Total", dataIndex++,
          SensorType.SmallData, hardware, settings);
        dedicatedTotal.Value = adapter.DedicatedVideoMemory / (1024f * 1024f);
      }
      if (withTotals && adapter.SharedSystemMemory > 0) {
        sharedTotal = new Sensor("D3D Shared Memory Total", dataIndex++,
          SensorType.SmallData, hardware, settings);
        sharedTotal.Value = adapter.SharedSystemMemory / (1024f * 1024f);
      }

      buffer = Marshal.AllocHGlobal(D3DDisplayDevice.StatisticsSize);
      for (int i = 0; i < D3DDisplayDevice.StatisticsSize; i += 8)
        Marshal.WriteInt64(buffer, i, 0);
    }

    /// <summary>The engine load sensors, one per engine name.</summary>
    public IReadOnlyList<ISensor> Engines {
      get { return engines; }
    }

    /// <summary>Engine nodes read by the last update, for tests.</summary>
    internal int LastNodeQueries { get; private set; }

    /// <summary>Reads the counters. Call under the hardware lock.</summary>
    public void Update() {
      if (buffer == IntPtr.Zero)
        return;

      if (updates % memoryInterval == 0)
        UpdateMemory();
      int queries = 0;

      bool fullScan = !primed || updates % FullScanInterval == 0;
      updates++;
      long timestamp = Stopwatch.GetTimestamp();
      Array.Clear(groupLoad);
      bool ok = true;
      for (int i = 0; i < nodeIds.Length; i++) {
        // An idle node counts as idle until the next full scan reads it.
        if (!fullScan && idle[i])
          continue;
        D3DDisplayDevice.PrepareStatistics(buffer,
          D3DDisplayDevice.QUERYSTATISTICS_NODE, luidLow, luidHigh, nodeIds[i]);
        queries++;
        if (D3DDisplayDevice.D3DKMTQueryStatistics(buffer) !=
          D3DDisplayDevice.STATUS_SUCCESS)
        {
          ok = false;
          break;
        }
        // RunningTime is in 100 ns units.
        long running = Marshal.ReadInt64(buffer, D3DDisplayDevice.StatisticsResult +
          D3DDisplayDevice.NodeRunningTime);
        double elapsed = (timestamp - previousTime[i]) * 1e7 / Stopwatch.Frequency;
        if (primed && elapsed > 0) {
          long busy = running - previousRunning[i];
          idle[i] = busy <= 0;
          float load = (float)(100.0 * busy / elapsed);
          if (load > groupLoad[nodeGroup[i]])
            groupLoad[nodeGroup[i]] = Math.Min(load, 100f);
        }
        previousRunning[i] = running;
        previousTime[i] = timestamp;
      }
      LastNodeQueries = queries;

      if (!ok) {
        // The adapter went away (driver update or reset); show no readings
        // rather than stale ones until it answers again.
        primed = false;
        Array.Clear(idle);
        for (int i = 0; i < engines.Length; i++)
          engines[i].Value = null;
        if (total != null)
          total.Value = null;
        return;
      }

      if (!primed) {
        primed = true;
        return;
      }

      float busiest = 0;
      for (int i = 0; i < engines.Length; i++) {
        engines[i].Value = groupLoad[i];
        activate(engines[i]);
        if (groupLoad[i] > busiest)
          busiest = groupLoad[i];
      }
      if (total != null) {
        total.Value = busiest;
        activate(total);
      }
    }

    private void UpdateMemory() {
      ulong dedicated = 0, shared = 0;
      for (int i = 0; i < segmentCount; i++) {
        D3DDisplayDevice.PrepareStatistics(buffer,
          D3DDisplayDevice.QUERYSTATISTICS_SEGMENT, luidLow, luidHigh, i);
        if (D3DDisplayDevice.D3DKMTQueryStatistics(buffer) !=
          D3DDisplayDevice.STATUS_SUCCESS)
        {
          dedicatedUsed.Value = null;
          sharedUsed.Value = null;
          return;
        }
        ulong resident = (ulong)Marshal.ReadInt64(buffer,
          D3DDisplayDevice.StatisticsResult + D3DDisplayDevice.SegmentBytesResident);
        // An aperture segment is system memory the GPU maps.
        if (Marshal.ReadInt32(buffer, D3DDisplayDevice.StatisticsResult +
          D3DDisplayDevice.SegmentAperture) != 0)
          shared += resident;
        else
          dedicated += resident;
      }
      dedicatedUsed.Value = dedicated / (1024f * 1024f);
      sharedUsed.Value = shared / (1024f * 1024f);
      activate(dedicatedUsed);
      activate(sharedUsed);
      if (dedicatedTotal != null)
        activate(dedicatedTotal);
      if (sharedTotal != null)
        activate(sharedTotal);
    }

    public void Close() {
      IntPtr p = buffer;
      buffer = IntPtr.Zero;
      if (p != IntPtr.Zero)
        Marshal.FreeHGlobal(p);
    }
  }
}
