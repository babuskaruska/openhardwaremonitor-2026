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
using System.Globalization;
using System.Text;

namespace OpenHardwareMonitor.Hardware.Gpu {

  /// <summary>
  /// An Intel GPU (integrated graphics or Arc) with the engine loads and
  /// video memory the Windows graphics kernel reports. Follows
  /// LibreHardwareMonitor's IntelIntegratedGpu without the MSR power reading
  /// (that needs the kernel driver) and without Intel's control library.
  /// </summary>
  internal sealed class IntelGpu : Hardware {

    public const int VendorId = 0x8086;

    private readonly D3DAdapter adapter;
    private readonly D3DGpuEngines engines;

    public IntelGpu(D3DAdapter adapter, int index, ISettings settings)
      : base(GetName(adapter), new Identifier("intelgpu",
          index.ToString(CultureInfo.InvariantCulture)), settings)
    {
      this.adapter = adapter;
      engines = new D3DGpuEngines(this, adapter, settings, ActivateSensor, 0, 0,
        true, true);
      engines.Update();
    }

    private static string GetName(D3DAdapter adapter) {
      string? description = adapter.GetDescription();
      return string.IsNullOrWhiteSpace(description) ? "Intel Graphics" :
        NormalizeName(description);
    }

    /// <summary>"Intel(R) UHD Graphics 770" becomes "Intel UHD Graphics 770".</summary>
    internal static string NormalizeName(string name) {
      StringBuilder b = new StringBuilder(name);
      b.Replace("(R)", "").Replace("(TM)", "").Replace("(r)", "").Replace("(tm)", "");
      string s = b.ToString();
      while (s.Contains("  ", StringComparison.Ordinal))
        s = s.Replace("  ", " ", StringComparison.Ordinal);
      return s.Trim();
    }

    public override HardwareType HardwareType {
      get { return HardwareType.GpuIntel; }
    }

    /// <summary>True for integrated graphics, false for an Arc card.</summary>
    public bool IsIntegrated {
      get { return adapter.Integrated || adapter.DedicatedVideoMemory < 1024UL * 1024 * 1024; }
    }

    public override void Update() {
      engines.Update();
    }

    public override string GetReport() {
      StringBuilder r = new StringBuilder();
      r.AppendLine("Intel GPU");
      r.AppendLine();
      r.AppendFormat(CultureInfo.InvariantCulture, " Instance: {0}{1}", adapter.InstanceId,
        Environment.NewLine);
      r.AppendFormat(CultureInfo.InvariantCulture, " Integrated: {0}{1}", IsIntegrated,
        Environment.NewLine);
      r.AppendFormat(CultureInfo.InvariantCulture, " Dedicated Video Memory: {0} MB{1}",
        adapter.DedicatedVideoMemory >> 20, Environment.NewLine);
      r.AppendFormat(CultureInfo.InvariantCulture, " Shared System Memory: {0} MB{1}",
        adapter.SharedSystemMemory >> 20, Environment.NewLine);
      r.AppendFormat(CultureInfo.InvariantCulture, " Engines: {0}{1}", adapter.Nodes.Length,
        Environment.NewLine);
      r.AppendLine();
      return r.ToString();
    }

    public override void Close() {
      engines.Close();
      base.Close();
    }
  }

  /// <summary>Every Intel graphics adapter the graphics kernel lists.</summary>
  internal sealed class IntelGpuGroup : IGroup {

    private readonly List<IntelGpu> hardware = new List<IntelGpu>();

    public IntelGpuGroup(ISettings settings) {
      foreach (D3DAdapter adapter in D3DDisplayDevice.GetAdapters())
        if (adapter.VendorId == IntelGpu.VendorId)
          hardware.Add(new IntelGpu(adapter, hardware.Count, settings));
    }

    public IHardware[] Hardware {
      get { return hardware.ToArray(); }
    }

    public string GetReport() {
      return "";
    }

    public void Close() {
      foreach (IntelGpu gpu in hardware)
        gpu.Close();
    }
  }
}
