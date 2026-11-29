/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>A graphics adapter as DXGI lists it.</summary>
  internal sealed class GpuAdapterInfo {
    /// <summary>Index in DXGI's EnumAdapters1 order.</summary>
    public int DxgiIndex;
    public string Name = "";
    public uint VendorId, DeviceId;
    public long DedicatedVideoMemory;
    public long Luid;
    public bool IsSoftware;
  }

  /// <summary>An HRESULT failure from Direct3D or DXGI.</summary>
  internal sealed class D3D11Exception : Exception {
    public D3D11Exception(string what, int hresult)
      : base(what + " failed (0x" + hresult.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + ").") {
      HResult = hresult;
    }

    public bool DeviceLost => HResult == DxgiErrorDeviceRemoved || HResult == DxgiErrorDeviceHung ||
      HResult == DxgiErrorDeviceReset || HResult == DxgiErrorDriverInternalError;

    public const int DxgiErrorDeviceRemoved = unchecked((int)0x887A0005);
    public const int DxgiErrorDeviceHung = unchecked((int)0x887A0006);
    public const int DxgiErrorDeviceReset = unchecked((int)0x887A0007);
    public const int DxgiErrorDriverInternalError = unchecked((int)0x887A0020);
  }

  /// <summary>
  /// A minimal Direct3D 11 compute device, called through the COM vtables by
  /// hand (no wrapper library): DXGI adapter enumeration, device creation,
  /// structured buffers with unordered-access views, compute shaders
  /// compiled with D3DCompile (d3dcompiler_47.dll ships with Windows 10 and
  /// 11), Dispatch and read-back through a staging buffer. Every COM pointer
  /// is released in <see cref="Dispose"/>. One thread at a time.
  /// </summary>
  internal sealed unsafe class D3D11Compute : IDisposable {

    // vtable slots (IUnknown: 0 QueryInterface, 1 AddRef, 2 Release)
    private const int FactoryEnumAdapters1 = 12;
    private const int AdapterGetDesc1 = 10;
    private const int Adapter3QueryVideoMemoryInfo = 14;
    private const int DeviceCreateBuffer = 3;
    private const int DeviceCreateUnorderedAccessView = 8;
    private const int DeviceCreateComputeShader = 18;
    private const int DeviceCheckFeatureSupport = 33;
    private const int FeatureD3D11Options2 = 14;
    private const int DeviceGetDeviceRemovedReason = 39;
    private const int ContextMap = 14;
    private const int ContextUnmap = 15;
    private const int ContextDispatch = 41;
    private const int ContextCopyResource = 47;
    private const int ContextUpdateSubresource = 48;
    private const int ContextCSSetUnorderedAccessViews = 68;
    private const int ContextCSSetShader = 69;
    private const int ContextCSSetConstantBuffers = 71;
    private const int ContextClearState = 110;
    private const int ContextFlush = 111;
    private const int BlobGetBufferPointer = 3;
    private const int BlobGetBufferSize = 4;

    private const int DriverTypeUnknown = 0;
    private const int DriverTypeWarp = 5;
    private const uint SdkVersion = 7;
    private const uint UsageDefault = 0, UsageStaging = 3;
    private const uint BindConstantBuffer = 0x4, BindUnorderedAccess = 0x80;
    private const uint CpuAccessRead = 0x20000;
    private const uint MiscBufferStructured = 0x40;
    private const uint MapRead = 1;
    private const uint AdapterFlagSoftware = 2;
    private const int E_OUTOFMEMORY = unchecked((int)0x8007000E);

    private static readonly Guid IidFactory1 = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
    private static readonly Guid IidAdapter3 = new Guid("645967a4-1392-4310-a798-8053ce3e93fd");

    private void* factory, adapter, device, context;
    private readonly List<IntPtr> owned = new List<IntPtr>();

    private D3D11Compute() { }

    public string AdapterName { get; private set; } = "";
    public bool IsWarp { get; private set; }

    // ---- COM helpers -------------------------------------------------------------

    private static void* Slot(void* obj, int index) => (*(void***)obj)[index];

    private static uint Release(void* obj) {
      if (obj == null)
        return 0;
      return ((delegate* unmanaged[Stdcall]<void*, uint>)Slot(obj, 2))(obj);
    }

    private static int QueryInterface(void* obj, Guid iid, void** result) {
      return ((delegate* unmanaged[Stdcall]<void*, Guid*, void**, int>)Slot(obj, 0))(obj, &iid, result);
    }

    private static void Check(int hr, string what) {
      if (hr < 0)
        throw new D3D11Exception(what, hr);
    }

    private IntPtr Own(void* p) {
      owned.Add((IntPtr)p);
      return (IntPtr)p;
    }

    /// <summary>Releases one object made by this device early (for example a video memory block).</summary>
    public void Free(IntPtr p) {
      if (p == IntPtr.Zero)
        return;
      if (owned.Remove(p))
        Release((void*)p);
    }

    // ---- adapters ------------------------------------------------------------------

    /// <summary>Every adapter DXGI lists, software ones included (marked).</summary>
    public static List<GpuAdapterInfo> EnumerateAdapters() {
      var list = new List<GpuAdapterInfo>();
      void* f = null;
      Guid iid = IidFactory1;
      try {
        if (NativeMethods.CreateDXGIFactory1(&iid, &f) < 0 || f == null)
          return list;
        for (uint i = 0; i < 16; i++) {
          void* a = null;
          int hr = ((delegate* unmanaged[Stdcall]<void*, uint, void**, int>)Slot(f, FactoryEnumAdapters1))(f, i, &a);
          if (hr < 0 || a == null)
            break;
          try {
            GpuAdapterInfo? info = Describe(a, (int)i);
            if (info != null)
              list.Add(info);
          } finally {
            Release(a);
          }
        }
      } catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) {
      } finally {
        Release(f);
      }
      return list;
    }

    private static GpuAdapterInfo? Describe(void* adapter, int index) {
      // DXGI_ADAPTER_DESC1: Description WCHAR[128] (256 bytes), VendorId 256,
      // DeviceId 260, SubSysId 264, Revision 268, DedicatedVideoMemory 272,
      // DedicatedSystemMemory 280, SharedSystemMemory 288, AdapterLuid 296, Flags 304.
      byte* desc = stackalloc byte[320];
      new Span<byte>(desc, 320).Clear();
      int hr = ((delegate* unmanaged[Stdcall]<void*, byte*, int>)Slot(adapter, AdapterGetDesc1))(adapter, desc);
      if (hr < 0)
        return null;
      string name = new string((char*)desc).Trim();
      return new GpuAdapterInfo {
        DxgiIndex = index,
        Name = name,
        VendorId = *(uint*)(desc + 256),
        DeviceId = *(uint*)(desc + 260),
        DedicatedVideoMemory = (long)*(nuint*)(desc + 272),
        Luid = *(long*)(desc + 296),
        IsSoftware = (*(uint*)(desc + 304) & AdapterFlagSoftware) != 0 ||
          (*(uint*)(desc + 256) == 0x1414 && *(uint*)(desc + 260) == 0x8C)
      };
    }

    /// <summary>
    /// Opens a compute device on DXGI adapter <paramref name="dxgiIndex"/>,
    /// or on the WARP software rasterizer when it is null (for tests).
    /// </summary>
    public static D3D11Compute Create(int? dxgiIndex) {
      var d = new D3D11Compute();
      try {
        d.Open(dxgiIndex);
        return d;
      } catch {
        d.Dispose();
        throw;
      }
    }

    private void Open(int? dxgiIndex) {
      void* f = null, a = null, dev = null, ctx = null;
      Guid iid = IidFactory1;
      if (dxgiIndex.HasValue) {
        Check(NativeMethods.CreateDXGIFactory1(&iid, &f), "CreateDXGIFactory1");
        factory = f;
        Check(((delegate* unmanaged[Stdcall]<void*, uint, void**, int>)Slot(f, FactoryEnumAdapters1))(
          f, (uint)dxgiIndex.Value, &a), "EnumAdapters1");
        adapter = a;
        AdapterName = Describe(a, dxgiIndex.Value)?.Name ?? "";
      } else {
        IsWarp = true;
        AdapterName = "WARP";
      }
      int* levels = stackalloc int[] { 0xB100, 0xB000 };
      int level = 0;
      int hr = NativeMethods.D3D11CreateDevice(a, a != null ? DriverTypeUnknown : DriverTypeWarp, IntPtr.Zero, 0,
        levels, 2, SdkVersion, &dev, &level, &ctx);
      if (hr < 0) // Direct3D 11.0 runtimes refuse the 11.1 level
        hr = NativeMethods.D3D11CreateDevice(a, a != null ? DriverTypeUnknown : DriverTypeWarp, IntPtr.Zero, 0,
          levels + 1, 1, SdkVersion, &dev, &level, &ctx);
      Check(hr, "D3D11CreateDevice");
      device = dev;
      context = ctx;
      FeatureLevel = level;
      IsUnifiedMemory = IsWarp || QueryUnifiedMemory();
    }

    /// <summary>
    /// True when the graphics processor shares the system memory (integrated
    /// graphics, WARP): its video memory budget is the computer's RAM.
    /// </summary>
    public bool IsUnifiedMemory { get; private set; }

    private bool QueryUnifiedMemory() {
      // D3D11_FEATURE_DATA_D3D11_OPTIONS2: eight 4-byte fields, UnifiedMemoryArchitecture last (offset 28).
      int* options = stackalloc int[8];
      new Span<int>(options, 8).Clear();
      int hr = ((delegate* unmanaged[Stdcall]<void*, int, void*, uint, int>)Slot(device, DeviceCheckFeatureSupport))(
        device, FeatureD3D11Options2, options, 32);
      return hr >= 0 && options[7] != 0;
    }

    public int FeatureLevel { get; private set; }

    /// <summary>
    /// The video memory the operating system lets this process use now
    /// (budget) and what it already uses, from IDXGIAdapter3; null when the
    /// adapter does not say (WARP, old drivers).
    /// </summary>
    public (long Budget, long Usage)? QueryVideoMemory() {
      if (adapter == null)
        return null;
      void* a3 = null;
      if (QueryInterface(adapter, IidAdapter3, &a3) < 0 || a3 == null)
        return null;
      try {
        // DXGI_QUERY_VIDEO_MEMORY_INFO: Budget, CurrentUsage, AvailableForReservation, CurrentReservation.
        ulong* info = stackalloc ulong[4];
        int hr = ((delegate* unmanaged[Stdcall]<void*, uint, int, ulong*, int>)Slot(a3, Adapter3QueryVideoMemoryInfo))(
          a3, 0, 0, info);
        if (hr < 0)
          return null;
        return ((long)info[0], (long)info[1]);
      } finally {
        Release(a3);
      }
    }

    // ---- resources -------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    private struct BufferDesc {
      public uint ByteWidth, Usage, BindFlags, CpuAccessFlags, MiscFlags, StructureByteStride;
    }

    private void* CreateBufferRaw(BufferDesc desc, string what) {
      void* buffer = null;
      int hr = ((delegate* unmanaged[Stdcall]<void*, BufferDesc*, void*, void**, int>)Slot(device, DeviceCreateBuffer))(
        device, &desc, null, &buffer);
      if (hr == E_OUTOFMEMORY)
        throw new OutOfMemoryException(what + ": the graphics card is out of memory.");
      Check(hr, what);
      return buffer;
    }

    /// <summary>A read/write structured buffer of 32-bit words and its view (for RWStructuredBuffer&lt;uint&gt;).</summary>
    public (IntPtr Buffer, IntPtr View) CreateUavBuffer(int words) {
      void* buffer = CreateBufferRaw(new BufferDesc {
        ByteWidth = (uint)words * 4, Usage = UsageDefault, BindFlags = BindUnorderedAccess,
        MiscFlags = MiscBufferStructured, StructureByteStride = 4
      }, "CreateBuffer (read/write)");
      IntPtr b = Own(buffer);
      void* view = null;
      Check(((delegate* unmanaged[Stdcall]<void*, void*, void*, void**, int>)Slot(device, DeviceCreateUnorderedAccessView))(
        device, buffer, null, &view), "CreateUnorderedAccessView");
      return (b, Own(view));
    }

    /// <summary>A buffer the processor can read after <see cref="Copy"/>.</summary>
    public IntPtr CreateStagingBuffer(int words) {
      return Own(CreateBufferRaw(new BufferDesc {
        ByteWidth = (uint)words * 4, Usage = UsageStaging, CpuAccessFlags = CpuAccessRead
      }, "CreateBuffer (staging)"));
    }

    /// <summary>A constant buffer of <paramref name="bytes"/> (a multiple of 16).</summary>
    public IntPtr CreateConstantBuffer(int bytes) {
      return Own(CreateBufferRaw(new BufferDesc {
        ByteWidth = (uint)((bytes + 15) & ~15), Usage = UsageDefault, BindFlags = BindConstantBuffer
      }, "CreateBuffer (constants)"));
    }

    /// <summary>Copies <paramref name="data"/> into a default-usage buffer (UpdateSubresource).</summary>
    public void Upload<T>(IntPtr buffer, ReadOnlySpan<T> data) where T : unmanaged {
      fixed (T* p = data)
        ((delegate* unmanaged[Stdcall]<void*, void*, uint, void*, void*, uint, uint, void>)Slot(context, ContextUpdateSubresource))(
          context, (void*)buffer, 0, null, p, 0, 0);
    }

    public void Copy(IntPtr destination, IntPtr source) {
      ((delegate* unmanaged[Stdcall]<void*, void*, void*, void>)Slot(context, ContextCopyResource))(
        context, (void*)destination, (void*)source);
    }

    /// <summary>Maps a staging buffer (waits for the graphics card), copies it out and unmaps it.</summary>
    public void Read(IntPtr staging, Span<uint> into) {
      // D3D11_MAPPED_SUBRESOURCE: pData, RowPitch, DepthPitch.
      byte* mapped = stackalloc byte[16];
      int hr = ((delegate* unmanaged[Stdcall]<void*, void*, uint, uint, uint, void*, int>)Slot(context, ContextMap))(
        context, (void*)staging, 0, MapRead, 0, mapped);
      if (hr < 0)
        throw new D3D11Exception("Map" + RemovedReason(), hr);
      try {
        new ReadOnlySpan<uint>(*(void**)mapped, into.Length).CopyTo(into);
      } finally {
        ((delegate* unmanaged[Stdcall]<void*, void*, uint, void>)Slot(context, ContextUnmap))(context, (void*)staging, 0);
      }
    }

    /// <summary>" (device removed: 0x887A0006)" when the device is gone, else "".</summary>
    private string RemovedReason() {
      int reason = ((delegate* unmanaged[Stdcall]<void*, int>)Slot(device, DeviceGetDeviceRemovedReason))(device);
      return reason < 0 ? " (device removed: 0x" + reason.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + ")" : "";
    }

    // ---- shaders and dispatch ---------------------------------------------------------

    /// <summary>Compiles HLSL for cs_5_0 and creates the compute shader.</summary>
    public IntPtr CreateComputeShader(string hlsl, string entryPoint) {
      byte[] source = Encoding.ASCII.GetBytes(hlsl);
      byte[] entry = Encoding.ASCII.GetBytes(entryPoint + "\0");
      byte[] target = Encoding.ASCII.GetBytes("cs_5_0\0");
      byte[] name = Encoding.ASCII.GetBytes("stress.hlsl\0");
      void* code = null, errors = null;
      int hr;
      const uint OptimizationLevel3 = 1 << 15;
      fixed (byte* s = source)
      fixed (byte* e = entry)
      fixed (byte* t = target)
      fixed (byte* n = name)
        hr = NativeMethods.D3DCompile(s, (nuint)source.Length, n, null, null, e, t, OptimizationLevel3, 0, &code, &errors);
      try {
        if (hr < 0) {
          string message = errors != null ? BlobText(errors) : "";
          throw new D3D11Exception("Compiling the compute shader" + (message.Length > 0 ? " (" + message.Trim() + ")" : ""), hr);
        }
        void* bytecode = ((delegate* unmanaged[Stdcall]<void*, void*>)Slot(code, BlobGetBufferPointer))(code);
        nuint length = ((delegate* unmanaged[Stdcall]<void*, nuint>)Slot(code, BlobGetBufferSize))(code);
        void* shader = null;
        Check(((delegate* unmanaged[Stdcall]<void*, void*, nuint, void*, void**, int>)Slot(device, DeviceCreateComputeShader))(
          device, bytecode, length, null, &shader), "CreateComputeShader");
        return Own(shader);
      } finally {
        Release(code);
        Release(errors);
      }
    }

    private static string BlobText(void* blob) {
      void* p = ((delegate* unmanaged[Stdcall]<void*, void*>)Slot(blob, BlobGetBufferPointer))(blob);
      nuint length = ((delegate* unmanaged[Stdcall]<void*, nuint>)Slot(blob, BlobGetBufferSize))(blob);
      return Encoding.ASCII.GetString((byte*)p, (int)Math.Min(length, 4096)).TrimEnd('\0');
    }

    /// <summary>Binds the shader, its constants and up to two views, and dispatches <paramref name="groups"/> thread groups.</summary>
    public void Dispatch(IntPtr shader, IntPtr constants, IntPtr view0, IntPtr view1, int groups) {
      ((delegate* unmanaged[Stdcall]<void*, void*, void*, uint, void>)Slot(context, ContextCSSetShader))(
        context, (void*)shader, null, 0);
      void* cb = (void*)constants;
      ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, void>)Slot(context, ContextCSSetConstantBuffers))(
        context, 0, 1, &cb);
      void** views = stackalloc void*[2];
      views[0] = (void*)view0;
      views[1] = (void*)view1;
      uint* counts = stackalloc uint[2] { uint.MaxValue, uint.MaxValue };
      ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, uint*, void>)Slot(context, ContextCSSetUnorderedAccessViews))(
        context, 0, view1 != IntPtr.Zero ? 2u : 1u, views, counts);
      ((delegate* unmanaged[Stdcall]<void*, uint, uint, uint, void>)Slot(context, ContextDispatch))(
        context, (uint)groups, 1, 1);
      // Unbind so a buffer can be copied or bound elsewhere next.
      views[0] = null;
      views[1] = null;
      ((delegate* unmanaged[Stdcall]<void*, uint, uint, void**, uint*, void>)Slot(context, ContextCSSetUnorderedAccessViews))(
        context, 0, 2, views, counts);
    }

    public void Flush() {
      ((delegate* unmanaged[Stdcall]<void*, void>)Slot(context, ContextFlush))(context);
    }

    public void Dispose() {
      if (context != null)
        ((delegate* unmanaged[Stdcall]<void*, void>)Slot(context, ContextClearState))(context);
      for (int i = owned.Count - 1; i >= 0; i--)
        Release((void*)owned[i]);
      owned.Clear();
      Release(context);
      context = null;
      Release(device);
      device = null;
      Release(adapter);
      adapter = null;
      Release(factory);
      factory = null;
    }

    private static class NativeMethods {
      [DllImport("dxgi.dll", ExactSpelling = true)]
      public static extern int CreateDXGIFactory1(Guid* riid, void** factory);

      [DllImport("d3d11.dll", ExactSpelling = true)]
      public static extern int D3D11CreateDevice(void* adapter, int driverType, IntPtr software, uint flags,
        int* featureLevels, uint featureLevelCount, uint sdkVersion, void** device, int* featureLevel, void** context);

      [DllImport("d3dcompiler_47.dll", ExactSpelling = true)]
      public static extern int D3DCompile(byte* source, nuint sourceSize, byte* sourceName, void* defines, void* include,
        byte* entryPoint, byte* target, uint flags1, uint flags2, void** code, void** errorMessages);
    }
  }
}
