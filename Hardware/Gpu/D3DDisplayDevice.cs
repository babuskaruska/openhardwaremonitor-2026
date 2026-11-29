/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

  Ported from LibreHardwareMonitor's D3DDisplayDevice, which in turn
  follows Process Hacker's gpumon.c. The structures are declared by hand
  (no source generator) with the offsets of the 64-bit Windows headers.

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OpenHardwareMonitor.Hardware.Gpu {

  /// <summary>One engine ("node") of a graphics adapter.</summary>
  internal sealed class D3DNode {
    public D3DNode(int id, int engineType, string name) {
      Id = id;
      EngineType = engineType;
      Name = name;
    }

    public int Id { get; }
    /// <summary>A DXGK_ENGINE_TYPE value.</summary>
    public int EngineType { get; }
    /// <summary>The sensor name, for example "D3D 3D" or "D3D Copy".</summary>
    public string Name { get; }
  }

  /// <summary>A hardware graphics adapter as the Windows graphics kernel sees it.</summary>
  internal sealed class D3DAdapter {
    public string DevicePath = "";
    /// <summary>The PnP instance ID, for example PCI\VEN_10DE&amp;DEV_2484&amp;...\4&amp;...</summary>
    public string InstanceId = "";
    public int VendorId = -1;
    public int DeviceId = -1;
    /// <summary>PCI location, or -1 when the adapter has none.</summary>
    public int Bus = -1;
    public int Device = -1;
    public int Function = -1;
    public uint LuidLow;
    public int LuidHigh;
    public bool Integrated;
    public ulong DedicatedVideoMemory;
    public ulong DedicatedSystemMemory;
    public ulong SharedSystemMemory;
    public int SegmentCount;
    public D3DNode[] Nodes = Array.Empty<D3DNode>();

    /// <summary>The DeviceDesc of the adapter from the registry, if any.</summary>
    public string? GetDescription() {
      try {
        if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Enum\" +
          InstanceId, "DeviceDesc", null) is string desc)
          return D3DDisplayDevice.CleanDeviceDescription(desc);
      } catch (Exception e) when (e is System.Security.SecurityException ||
        e is UnauthorizedAccessException || e is System.IO.IOException ||
        e is ArgumentException) {
      }
      return null;
    }
  }

  /// <summary>
  /// Finds graphics adapters through the D3DKMT interface of the Windows
  /// graphics kernel. It needs neither elevation nor a vendor driver API and
  /// reports engine running times and video memory for every WDDM adapter.
  /// </summary>
  internal static class D3DDisplayDevice {

    // GUID_DISPLAY_DEVICE_ARRIVAL
    private static readonly Guid DisplayDeviceArrival =
      new Guid("1CA05180-A699-450A-9A0C-DE4FBE3DDD89");

    internal const int STATUS_SUCCESS = 0;

    // KMTQUERYADAPTERINFOTYPE
    internal const int KMTQAITYPE_GETSEGMENTSIZE = 3;
    internal const int KMTQAITYPE_ADAPTERADDRESS = 6;
    internal const int KMTQAITYPE_ADAPTERTYPE = 15;
    internal const int KMTQAITYPE_NODEMETADATA = 25;

    // D3DKMT_QUERYSTATISTICS_TYPE
    internal const int QUERYSTATISTICS_ADAPTER = 0;
    internal const int QUERYSTATISTICS_SEGMENT = 3;
    internal const int QUERYSTATISTICS_NODE = 5;

    // D3DKMT_QUERYSTATISTICS (x64): Type at 0, AdapterLuid at 4, hProcess at
    // 16, the result union at 24 and the query union (segment or node id) at
    // 800. Verified against the kernel: an out-of-range id at 800 is refused.
    internal const int StatisticsSize = 1024;
    internal const int StatisticsResult = 24;
    internal const int StatisticsQueryId = 800;
    // Offsets within the result union.
    internal const int AdapterNbSegments = 0;
    internal const int AdapterNodeCount = 4;
    internal const int NodeRunningTime = 0;
    internal const int SegmentBytesResident = 16;
    internal const int SegmentAperture = 40;

    // D3DKMT_NODEMETADATA: NodeOrdinalAndAdapterIndex, EngineType,
    // FriendlyName[32], Flags, GpuMmuSupported, IoMmuSupported.
    private const int NodeMetadataSize = 78;

    // D3DKMT_ADAPTERTYPE bits.
    private const uint AdapterTypeSoftwareDevice = 1u << 2;
    private const uint AdapterTypeHybridIntegrated = 1u << 5;

    private const int CR_SUCCESS = 0;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_Interface_List_SizeW(out uint length,
      ref Guid interfaceClass, string? deviceId, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_Interface_ListW(ref Guid interfaceClass,
      string? deviceId, [Out] char[] buffer, uint length, uint flags);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int D3DKMTOpenAdapterFromDeviceName(IntPtr data);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int D3DKMTQueryAdapterInfo(IntPtr data);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    internal static extern int D3DKMTQueryStatistics(IntPtr data);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int D3DKMTCloseAdapter(IntPtr data);

    /// <summary>
    /// The structure offsets are those of 64-bit Windows; a 32-bit process
    /// would lay them out differently, so it gets no D3D data.
    /// </summary>
    public static bool IsSupported {
      get { return IntPtr.Size == 8 && System.OperatingSystem.IsWindows(); }
    }

    /// <summary>
    /// Every hardware (non-software) graphics adapter. Never throws; returns
    /// an empty list when the interface is unavailable.
    /// </summary>
    public static IReadOnlyList<D3DAdapter> GetAdapters() {
      List<D3DAdapter> list = new List<D3DAdapter>();
      if (!IsSupported)
        return list;
      try {
        foreach (string path in GetDevicePaths()) {
          D3DAdapter? adapter = Open(path);
          if (adapter != null)
            list.Add(adapter);
        }
      } catch (Exception e) when (e is DllNotFoundException ||
        e is EntryPointNotFoundException || e is BadImageFormatException) {
      }
      return list;
    }

    /// <summary>The adapter of a vendor on a PCI bus, or null.</summary>
    public static D3DAdapter? Find(IReadOnlyList<D3DAdapter> adapters,
      int vendorId, int bus)
    {
      if (adapters == null)
        return null;
      foreach (D3DAdapter adapter in adapters)
        if (adapter.VendorId == vendorId && adapter.Bus == bus)
          return adapter;
      return null;
    }

    private static string[] GetDevicePaths() {
      Guid guid = DisplayDeviceArrival;
      if (CM_Get_Device_Interface_List_SizeW(out uint length, ref guid, null, 0)
        != CR_SUCCESS || length == 0)
        return Array.Empty<string>();
      char[] buffer = new char[length];
      if (CM_Get_Device_Interface_ListW(ref guid, null, buffer, length, 0)
        != CR_SUCCESS)
        return Array.Empty<string>();
      return SplitMultiString(buffer);
    }

    /// <summary>Splits a REG_MULTI_SZ style list of null-terminated strings.</summary>
    internal static string[] SplitMultiString(char[] buffer) {
      return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static IntPtr AllocZeroed(int size) {
      IntPtr p = Marshal.AllocHGlobal(size);
      for (int i = 0; i < size; i += 8)
        Marshal.WriteInt64(p, i, 0);
      return p;
    }

    private static D3DAdapter? Open(string path) {
      // D3DKMT_OPENADAPTERFROMDEVICENAME: pDeviceName, hAdapter (at 8), AdapterLuid (at 12).
      IntPtr name = Marshal.StringToHGlobalUni(path);
      IntPtr open = AllocZeroed(24);
      IntPtr data = AllocZeroed(256);
      IntPtr statistics = AllocZeroed(StatisticsSize);
      try {
        Marshal.WriteIntPtr(open, 0, name);
        if (D3DKMTOpenAdapterFromDeviceName(open) != STATUS_SUCCESS)
          return null;
        uint handle = (uint)Marshal.ReadInt32(open, 8);
        try {
          if (QueryAdapterInfo(handle, KMTQAITYPE_ADAPTERTYPE, data, 4) != STATUS_SUCCESS)
            return null;
          uint type = (uint)Marshal.ReadInt32(data);
          if ((type & AdapterTypeSoftwareDevice) != 0)
            return null;

          D3DAdapter adapter = new D3DAdapter {
            DevicePath = path,
            InstanceId = GetInstanceId(path),
            LuidLow = (uint)Marshal.ReadInt32(open, 12),
            LuidHigh = Marshal.ReadInt32(open, 16),
            Integrated = (type & AdapterTypeHybridIntegrated) != 0
          };
          TryParseIds(path, out adapter.VendorId, out adapter.DeviceId);

          if (QueryAdapterInfo(handle, KMTQAITYPE_ADAPTERADDRESS, data, 12) == STATUS_SUCCESS) {
            int bus = Marshal.ReadInt32(data, 0);
            int device = Marshal.ReadInt32(data, 4);
            int function = Marshal.ReadInt32(data, 8);
            if (bus >= 0 && bus < 256 && device >= 0 && device < 32) {
              adapter.Bus = bus;
              adapter.Device = device;
              adapter.Function = function;
            }
          }

          if (QueryAdapterInfo(handle, KMTQAITYPE_GETSEGMENTSIZE, data, 24) == STATUS_SUCCESS) {
            adapter.DedicatedVideoMemory = (ulong)Marshal.ReadInt64(data, 0);
            adapter.DedicatedSystemMemory = (ulong)Marshal.ReadInt64(data, 8);
            adapter.SharedSystemMemory = (ulong)Marshal.ReadInt64(data, 16);
          }

          PrepareStatistics(statistics, QUERYSTATISTICS_ADAPTER,
            adapter.LuidLow, adapter.LuidHigh, 0);
          if (D3DKMTQueryStatistics(statistics) != STATUS_SUCCESS)
            return null;
          int segments = Marshal.ReadInt32(statistics, StatisticsResult + AdapterNbSegments);
          int nodes = Marshal.ReadInt32(statistics, StatisticsResult + AdapterNodeCount);
          if (segments < 0 || segments > 64 || nodes < 0 || nodes > 256)
            return null;
          adapter.SegmentCount = segments;

          D3DNode[] list = new D3DNode[nodes];
          for (int i = 0; i < nodes; i++) {
            for (int j = 0; j < 256; j += 8)
              Marshal.WriteInt64(data, j, 0);
            Marshal.WriteInt32(data, 0, i);
            int engineType = -1;
            string friendlyName = "";
            if (QueryAdapterInfo(handle, KMTQAITYPE_NODEMETADATA, data,
              NodeMetadataSize) == STATUS_SUCCESS)
            {
              engineType = Marshal.ReadInt32(data, 4);
              friendlyName = Marshal.PtrToStringUni(data + 8, 32).TrimEnd('\0');
              int end = friendlyName.IndexOf('\0');
              if (end >= 0)
                friendlyName = friendlyName.Substring(0, end);
            }
            list[i] = new D3DNode(i, engineType, GetEngineName(engineType, friendlyName));
          }
          adapter.Nodes = list;
          return adapter;
        } finally {
          Marshal.WriteInt32(data, 0, (int)handle);
          D3DKMTCloseAdapter(data);
        }
      } finally {
        Marshal.FreeHGlobal(statistics);
        Marshal.FreeHGlobal(data);
        Marshal.FreeHGlobal(open);
        Marshal.FreeHGlobal(name);
      }
    }

    private static int QueryAdapterInfo(uint handle, int type, IntPtr data, int size) {
      // D3DKMT_QUERYADAPTERINFO: hAdapter, Type, pPrivateDriverData (at 8),
      // PrivateDriverDataSize (at 16).
      IntPtr query = AllocZeroed(24);
      try {
        Marshal.WriteInt32(query, 0, (int)handle);
        Marshal.WriteInt32(query, 4, type);
        Marshal.WriteIntPtr(query, 8, data);
        Marshal.WriteInt32(query, 16, size);
        return D3DKMTQueryAdapterInfo(query);
      } finally {
        Marshal.FreeHGlobal(query);
      }
    }

    /// <summary>
    /// Fills the input fields of a D3DKMT_QUERYSTATISTICS buffer. Only the
    /// fields the kernel reads are written, so it allocates nothing.
    /// </summary>
    internal static void PrepareStatistics(IntPtr buffer, int type, uint luidLow,
      int luidHigh, int id)
    {
      Marshal.WriteInt32(buffer, 0, type);
      Marshal.WriteInt32(buffer, 4, (int)luidLow);
      Marshal.WriteInt32(buffer, 8, luidHigh);
      Marshal.WriteInt64(buffer, 16, 0); // hProcess
      Marshal.WriteInt32(buffer, StatisticsQueryId, id);
    }

    /// <summary>
    /// The PnP instance ID of a device interface path, for example
    /// \\?\PCI#VEN_1002&amp;DEV_731F#6&amp;e539058&amp;0&amp;00000019#{guid} becomes
    /// PCI\VEN_1002&amp;DEV_731F\6&amp;e539058&amp;0&amp;00000019.
    /// </summary>
    internal static string GetInstanceId(string devicePath) {
      if (string.IsNullOrEmpty(devicePath))
        return devicePath ?? "";
      string id = devicePath;
      if (id.StartsWith(@"\\?\", StringComparison.Ordinal))
        id = id.Substring(4);
      if (id.Length > 0 && id[id.Length - 1] == '}') {
        int brace = id.LastIndexOf('{');
        if (brace > 0)
          id = id.Substring(0, brace - 1);
      }
      return id.Replace('#', '\\');
    }

    /// <summary>Reads VEN_xxxx and DEV_xxxx from a device path or instance ID.</summary>
    internal static bool TryParseIds(string path, out int vendorId, out int deviceId) {
      vendorId = ReadHexField(path, "VEN_");
      deviceId = ReadHexField(path, "DEV_");
      return vendorId >= 0 && deviceId >= 0;
    }

    private static int ReadHexField(string text, string key) {
      if (string.IsNullOrEmpty(text))
        return -1;
      int start = text.IndexOf(key, StringComparison.OrdinalIgnoreCase);
      if (start < 0)
        return -1;
      start += key.Length;
      int end = start;
      while (end < text.Length && end - start < 4 && Uri.IsHexDigit(text[end]))
        end++;
      if (end - start != 4)
        return -1;
      return int.Parse(text.AsSpan(start, 4), NumberStyles.HexNumber,
        CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The sensor name of an engine. The kernel reports a type for every
    /// engine and a friendly name only for vendor-specific ("other") ones.
    /// </summary>
    internal static string GetEngineName(int engineType, string? friendlyName) {
      switch (engineType) {
        case 1: return "D3D 3D";
        case 2: return "D3D Video Decode";
        case 3: return "D3D Video Encode";
        case 4: return "D3D Video Processing";
        case 5: return "D3D Scene Assembly";
        case 6: return "D3D Copy";
        case 7: return "D3D Overlay";
        case 8: return "D3D Crypto";
        case 0: {
          string name = string.IsNullOrWhiteSpace(friendlyName) ? "Other" :
            friendlyName.Trim();
          if (name.StartsWith("JPEG_Decode_", StringComparison.OrdinalIgnoreCase))
            name = "JPEG Decode " + name.Substring("JPEG_Decode_".Length);
          else if (name.StartsWith("OFA_", StringComparison.OrdinalIgnoreCase))
            name = "Optical Flow Accelerator " + name.Substring("OFA_".Length);
          else if (name.StartsWith("Compute_", StringComparison.OrdinalIgnoreCase))
            name = "Compute " + name.Substring("Compute_".Length);
          return "D3D " + name;
        }
        default: return "D3D Unknown";
      }
    }

    /// <summary>
    /// True for the engines worth showing by default: 3D, compute, copy and
    /// video. Overlay, security and similar engines are hidden by default.
    /// </summary>
    internal static bool IsPrimaryEngine(string name) {
      return name == "D3D 3D" || name == "D3D Copy" ||
        name == "D3D Video Decode" || name == "D3D Video Encode" ||
        name == "D3D Video Processing" ||
        name.StartsWith("D3D Compute", StringComparison.Ordinal) ||
        name.StartsWith("D3D Cuda", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A registry DeviceDesc such as "@oem12.inf,%iigd%;Intel(R) UHD Graphics 770"
    /// without its INF reference.
    /// </summary>
    internal static string CleanDeviceDescription(string description) {
      if (string.IsNullOrEmpty(description))
        return description ?? "";
      int semicolon = description.LastIndexOf(';');
      return (semicolon >= 0 ? description.Substring(semicolon + 1) : description).Trim();
    }
  }
}
