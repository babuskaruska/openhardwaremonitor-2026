/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Gpu;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class D3DDisplayDeviceTests {

    [Theory]
    [InlineData(@"\\?\ROOT#BasicRender#0000#{1ca05180-a699-450a-9a0c-de4fbe3ddd89}",
      @"ROOT\BasicRender\0000")]
    [InlineData(@"\\?\PCI#VEN_1002&DEV_731F&SUBSYS_57051682&REV_C4#6&e539058&0&00000019#{1ca05180-a699-450a-9a0c-de4fbe3ddd89}",
      @"PCI\VEN_1002&DEV_731F&SUBSYS_57051682&REV_C4\6&e539058&0&00000019")]
    [InlineData(@"PCI\VEN_8086&DEV_A780\3&11583659&0&10", @"PCI\VEN_8086&DEV_A780\3&11583659&0&10")]
    [InlineData("", "")]
    public void InstanceIdFromInterfacePath(string path, string expected) {
      Assert.Equal(expected, D3DDisplayDevice.GetInstanceId(path));
    }

    [Theory]
    [InlineData(@"\\?\PCI#VEN_10DE&DEV_2484&SUBSYS_40691458&REV_A1#4&1&0&0008#{x}", 0x10DE, 0x2484)]
    [InlineData(@"PCI\ven_8086&dev_a780", 0x8086, 0xA780)]
    public void VendorAndDeviceIds(string path, int vendor, int device) {
      Assert.True(D3DDisplayDevice.TryParseIds(path, out int v, out int d));
      Assert.Equal(vendor, v);
      Assert.Equal(device, d);
    }

    [Theory]
    [InlineData(@"ROOT\BasicRender\0000")]
    [InlineData(@"PCI\VEN_10D&DEV_2484")]
    [InlineData("")]
    public void MissingIdsAreRejected(string path) {
      Assert.False(D3DDisplayDevice.TryParseIds(path, out _, out _));
    }

    [Theory]
    [InlineData(1, "", "D3D 3D")]
    [InlineData(2, "", "D3D Video Decode")]
    [InlineData(3, "", "D3D Video Encode")]
    [InlineData(4, "", "D3D Video Processing")]
    [InlineData(6, "", "D3D Copy")]
    [InlineData(7, "", "D3D Overlay")]
    [InlineData(8, "", "D3D Crypto")]
    [InlineData(0, "Security", "D3D Security")]
    [InlineData(0, "OFA_0", "D3D Optical Flow Accelerator 0")]
    [InlineData(0, "JPEG_Decode_1", "D3D JPEG Decode 1")]
    [InlineData(0, "Compute_0", "D3D Compute 0")]
    [InlineData(0, "", "D3D Other")]
    [InlineData(0, null, "D3D Other")]
    [InlineData(42, "x", "D3D Unknown")]
    public void EngineNames(int type, string? friendly, string expected) {
      Assert.Equal(expected, D3DDisplayDevice.GetEngineName(type, friendly));
    }

    [Fact]
    public void NodeMetadataIsPassedWithItsHeaderSize() {
      // UINT + DXGK_NODEMETADATA (EngineType, WCHAR[32], Flags, two
      // BOOLEANs) without padding: the kernel refuses the padded 80 bytes.
      Assert.Equal(4 + 4 + 64 + 4 + 2, D3DDisplayDevice.NodeMetadataSize);
    }

    [Fact]
    public void OnlyTheMainEnginesAreShownByDefault() {
      Assert.True(D3DDisplayDevice.IsPrimaryEngine("D3D 3D"));
      Assert.True(D3DDisplayDevice.IsPrimaryEngine("D3D Copy"));
      Assert.True(D3DDisplayDevice.IsPrimaryEngine("D3D Video Decode"));
      Assert.True(D3DDisplayDevice.IsPrimaryEngine("D3D Compute 0"));
      Assert.False(D3DDisplayDevice.IsPrimaryEngine("D3D Overlay"));
      Assert.False(D3DDisplayDevice.IsPrimaryEngine("D3D Security"));
    }

    [Theory]
    [InlineData("@oem12.inf,%iigd_dch%;Intel(R) UHD Graphics 770", "Intel(R) UHD Graphics 770")]
    [InlineData("AMD Radeon RX 7900 XTX", "AMD Radeon RX 7900 XTX")]
    public void DeviceDescriptionsLoseTheirInfReference(string raw, string expected) {
      Assert.Equal(expected, D3DDisplayDevice.CleanDeviceDescription(raw));
    }

    [Fact]
    public void MultiStringsSplitOnNulls() {
      Assert.Equal(new[] { "a", "bc" },
        DeviceInterfaces.SplitMultiString("a\0bc\0\0".ToCharArray()));
    }

    [Fact]
    public void FindMatchesVendorAndBus() {
      List<D3DAdapter> list = new List<D3DAdapter> {
        new D3DAdapter { VendorId = 0x8086, Bus = 0 },
        new D3DAdapter { VendorId = 0x10DE, Bus = 1 },
      };
      Assert.Same(list[1], D3DDisplayDevice.Find(list, 0x10DE, 1));
      Assert.Null(D3DDisplayDevice.Find(list, 0x1002, 1));
    }

    /// <summary>
    /// On a machine with a WDDM GPU (not on a headless build agent), the
    /// engine update must run without garbage after the first readings.
    /// </summary>
    [Fact]
    public void EngineUpdateAllocatesNothing() {
      D3DAdapter? adapter = FirstRealGpu();
      if (adapter == null)
        return;
      TestHardware hardware = new TestHardware();
      D3DGpuEngines engines = new D3DGpuEngines(hardware, adapter,
        new TestSettings(), hardware.Activate, 0, 0, true, true);
      try {
        for (int i = 0; i < 12; i++)
          engines.Update();
        Assert.NotEmpty(hardware.Sensors);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 4; i++)
          engines.Update();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        foreach (ISensor sensor in hardware.Sensors)
          if (sensor.SensorType == SensorType.Load)
            Assert.InRange(sensor.Value ?? 0, 0f, 100f);
      } finally {
        engines.Close();
      }
    }

    /// <summary>
    /// A GPU from NVIDIA, AMD or Intel, or null. Build agents are virtual
    /// machines whose only adapter is a Hyper-V display device without
    /// engines, so the tests that need a real GPU skip there.
    /// </summary>
    private static D3DAdapter? FirstRealGpu() {
      foreach (D3DAdapter adapter in D3DDisplayDevice.GetAdapters())
        if ((adapter.VendorId == 0x10DE || adapter.VendorId == 0x1002 ||
          adapter.VendorId == 0x8086))
          return adapter;
      return null;
    }

    /// <summary>
    /// Engine nodes that were idle are read only on full scans, every
    /// FullScanInterval updates; a full scan reads them all, and loads stay
    /// within range on every update in between.
    /// </summary>
    [Fact]
    public void FullScansReadEveryEngineNode() {
      D3DAdapter? adapter = FirstRealGpu();
      if (adapter == null || adapter.Nodes.Length == 0)
        return;
      TestHardware hardware = new TestHardware();
      D3DGpuEngines engines = new D3DGpuEngines(hardware, adapter,
        new TestSettings(), hardware.Activate, 0, 0, false, false);
      try {
        engines.Update();
        Assert.Equal(adapter.Nodes.Length, engines.LastNodeQueries);
        for (int i = 1; i <= 3 * D3DGpuEngines.FullScanInterval; i++) {
          System.Threading.Thread.Sleep(5);
          engines.Update();
          if (i % D3DGpuEngines.FullScanInterval == 0)
            Assert.Equal(adapter.Nodes.Length, engines.LastNodeQueries);
          else
            Assert.InRange(engines.LastNodeQueries, 0, adapter.Nodes.Length);
          foreach (ISensor sensor in hardware.Sensors)
            if (sensor.SensorType == SensorType.Load)
              Assert.InRange(sensor.Value ?? 0, 0f, 100f);
        }
      } finally {
        engines.Close();
      }
    }

    [Theory]
    [InlineData("Intel(R) UHD Graphics 770", "Intel UHD Graphics 770")]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", "Intel Arc A770 Graphics")]
    public void IntelNamesLoseTrademarks(string raw, string expected) {
      Assert.Equal(expected, IntelGpu.NormalizeName(raw));
    }

    /// <summary>
    /// The Intel GPU works from D3D data alone; any adapter (here usually
    /// another vendor's) exercises it.
    /// </summary>
    [Fact]
    public void D3DOnlyGpuShowsLoadAndMemory() {
      D3DAdapter? adapter = FirstRealGpu();
      if (adapter == null)
        return;
      IntelGpu gpu = new IntelGpu(adapter, 0, new TestSettings());
      try {
        System.Threading.Thread.Sleep(50);
        gpu.Update();
        bool core = false, dedicated = false;
        foreach (ISensor sensor in gpu.Sensors) {
          if (sensor.SensorType == SensorType.Load && sensor.Name == "GPU Core")
            core = true;
          if (sensor.SensorType == SensorType.SmallData &&
            sensor.Name == "D3D Dedicated Memory Used")
            dedicated = true;
        }
        Assert.True(core);
        Assert.True(dedicated);
        Assert.Equal(HardwareType.GpuIntel, gpu.HardwareType);
      } finally {
        gpu.Close();
      }
    }

    private sealed class TestHardware : OpenHardwareMonitor.Hardware.Hardware {
      public TestHardware() : base("GPU", new Identifier("testgpu", "0"),
        new TestSettings()) { }
      public override HardwareType HardwareType { get { return HardwareType.GpuIntel; } }
      public override void Update() { }
      public void Activate(ISensor sensor) { ActivateSensor(sensor); }
    }

    private sealed class TestSettings : ISettings {
      private readonly Dictionary<string, string> values = new Dictionary<string, string>();
      public bool Contains(string name) { return values.ContainsKey(name); }
      public void SetValue(string name, string value) { values[name] = value; }
      public string GetValue(string name, string value) {
        return values.TryGetValue(name, out string? found) ? found : value;
      }
      public void Remove(string name) { values.Remove(name); }
    }
  }
}
