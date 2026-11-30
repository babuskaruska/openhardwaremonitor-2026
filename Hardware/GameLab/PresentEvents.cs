/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Buffers.Binary;
using System.Text;

namespace OpenHardwareMonitor.Hardware.GameLab {

  /// <summary>What an ETW event about a present says.</summary>
  internal enum PresentEventKind {
    None,
    /// <summary>IDXGISwapChain::Present called (Microsoft-Windows-DXGI, Present_Start).</summary>
    DxgiPresentStart,
    DxgiPresentStop,
    /// <summary>IDirect3DDevice9::Present called (Microsoft-Windows-D3D9, Present_Start).</summary>
    D3d9PresentStart,
    D3d9PresentStop,
    /// <summary>A full-screen exclusive flip (Microsoft-Windows-DxgKrnl, Flip_Info).</summary>
    KernelFlip,
    /// <summary>A copy (blt model) present (Microsoft-Windows-DxgKrnl, Blit_Info).</summary>
    KernelBlit,
    /// <summary>A present handed to the compositor or flip queue (Microsoft-Windows-DxgKrnl, PresentHistory(Detailed)_Start).</summary>
    KernelPresentHistory
  }

  /// <summary>One parsed present event. Timestamps are QueryPerformanceCounter ticks.</summary>
  internal struct PresentEvent {
    public PresentEventKind Kind;
    public int ProcessId;
    public int ThreadId;
    public long Timestamp;
    /// <summary>The swap chain (or device) pointer from the event; 0 when the event has none.</summary>
    public long SwapChain;
    /// <summary>DXGI's SyncInterval (0 = no V-Sync); -1 when unknown.</summary>
    public int SyncInterval;
    /// <summary>The present flags of DXGI or D3D9; 0 when unknown.</summary>
    public int Flags;
    /// <summary>The kernel's D3DKMT_PRESENT_MODEL for a present history event; -1 when unknown.</summary>
    public int Model;
  }

  /// <summary>
  /// The providers and events Game lab listens to, the same ones PresentMon
  /// uses, and the parser that turns an event's user data into a
  /// <see cref="PresentEvent"/>. Parsing never throws: a payload shorter than
  /// expected is ignored.
  /// </summary>
  internal static unsafe class PresentEvents {

    public static readonly Guid DxgiProvider = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    public static readonly Guid D3d9Provider = new Guid("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    public static readonly Guid DxgKrnlProvider = new Guid("802EC45A-1E99-4B83-9920-87C98277BA9D");

    // Microsoft-Windows-DXGI
    public const int DxgiPresentStart = 42;
    public const int DxgiPresentStop = 43;
    public const int DxgiPresentMpoStart = 55;
    public const int DxgiPresentMpoStop = 56;
    // Microsoft-Windows-D3D9
    public const int D3d9PresentStart = 1;
    public const int D3d9PresentStop = 2;
    // Microsoft-Windows-DxgKrnl
    public const int KernelBlitInfo = 166;
    public const int KernelFlipInfo = 168;
    public const int KernelPresentHistoryStart = 171;
    public const int KernelPresentHistoryDetailedStart = 215;

    public static readonly ushort[] DxgiEvents = { DxgiPresentStart, DxgiPresentStop, DxgiPresentMpoStart, DxgiPresentMpoStop };
    public static readonly ushort[] D3d9Events = { D3d9PresentStart, D3d9PresentStop };
    public static readonly ushort[] KernelEvents = { KernelBlitInfo, KernelFlipInfo, KernelPresentHistoryStart, KernelPresentHistoryDetailedStart };

    // EVENT_HEADER.Flags
    public const int HeaderFlag32Bit = 0x20;
    public const int HeaderFlag64Bit = 0x40;

    // D3DKMT_PRESENT_MODEL
    public const int ModelRedirectedGdi = 1;
    public const int ModelRedirectedFlip = 2;
    public const int ModelRedirectedBlt = 3;
    public const int ModelRedirectedVistaBlt = 4;
    public const int ModelRedirectedComposition = 7;

    /// <summary>Pointer size of the process that wrote an event, from the header flags.</summary>
    public static int PointerSize(int headerFlags) {
      return (headerFlags & HeaderFlag32Bit) != 0 ? 4 : 8;
    }

    /// <summary>
    /// Parses one event. <paramref name="modelOffset"/> gives the byte offset
    /// of the "Model" field of a kernel present history event (found once per
    /// event version through TDH, as its layout differs between Windows
    /// builds), or -1 when unknown. Returns false for events of no interest.
    /// </summary>
    public static bool TryParse(Guid provider, int eventId, int version, int headerFlags, int processId, int threadId,
      long timestamp, ReadOnlySpan<byte> data, Func<int, int, int>? modelOffset, out PresentEvent e) {
      e = new PresentEvent {
        ProcessId = processId,
        ThreadId = threadId,
        Timestamp = timestamp,
        SyncInterval = -1,
        Model = -1
      };
      int pointer = PointerSize(headerFlags);
      if (provider == DxgiProvider) {
        // Present_Start: pIDXGISwapChain (pointer), Flags (UInt32), SyncInterval (Int32).
        // Present_Stop: pIDXGISwapChain (pointer), Result (UInt32).
        switch (eventId) {
          case DxgiPresentStart:
          case DxgiPresentMpoStart:
            if (data.Length < pointer + 8)
              return false;
            e.Kind = PresentEventKind.DxgiPresentStart;
            e.SwapChain = ReadPointer(data, 0, pointer);
            e.Flags = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(pointer));
            e.SyncInterval = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(pointer + 4));
            return true;
          case DxgiPresentStop:
          case DxgiPresentMpoStop:
            if (data.Length < pointer)
              return false;
            e.Kind = PresentEventKind.DxgiPresentStop;
            e.SwapChain = ReadPointer(data, 0, pointer);
            return true;
        }
        return false;
      }
      if (provider == D3d9Provider) {
        // Present_Start: pSwapchain (pointer), Flags (UInt32). Present_Stop: pSwapchain, Result.
        switch (eventId) {
          case D3d9PresentStart:
            if (data.Length < pointer + 4)
              return false;
            e.Kind = PresentEventKind.D3d9PresentStart;
            e.SwapChain = ReadPointer(data, 0, pointer);
            e.Flags = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(pointer));
            return true;
          case D3d9PresentStop:
            if (data.Length < pointer)
              return false;
            e.Kind = PresentEventKind.D3d9PresentStop;
            e.SwapChain = ReadPointer(data, 0, pointer);
            return true;
        }
        return false;
      }
      if (provider == DxgKrnlProvider) {
        switch (eventId) {
          case KernelFlipInfo:
            e.Kind = PresentEventKind.KernelFlip;
            return true;
          case KernelBlitInfo:
            e.Kind = PresentEventKind.KernelBlit;
            return true;
          case KernelPresentHistoryStart:
          case KernelPresentHistoryDetailedStart:
            e.Kind = PresentEventKind.KernelPresentHistory;
            int offset = modelOffset?.Invoke(eventId, version) ?? -1;
            if (offset >= 0 && offset + 4 <= data.Length)
              e.Model = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset));
            // GDI presents are the desktop drawing itself, not an application's frame.
            return e.Model != ModelRedirectedGdi;
        }
        return false;
      }
      return false;
    }

    /// <summary>Parses an EVENT_RECORD as Windows delivers it (header, then the user data it points to).</summary>
    public static bool TryParseRecord(EtwNative.EventRecord* record, Func<int, int, int>? modelOffset, out PresentEvent e) {
      ref EtwNative.EventHeader h = ref record->EventHeader;
      ReadOnlySpan<byte> data = record->UserData == IntPtr.Zero ? ReadOnlySpan<byte>.Empty
        : new ReadOnlySpan<byte>((void*)record->UserData, record->UserDataLength);
      return TryParse(h.ProviderId, h.EventDescriptor.Id, h.EventDescriptor.Version, h.Flags, (int)h.ProcessId,
        (int)h.ThreadId, h.TimeStamp, data, modelOffset, out e);
    }

    /// <summary>The same from an address, for tests that build a record in unmanaged memory.</summary>
    public static bool TryParseRecord(IntPtr record, Func<int, int, int>? modelOffset, out PresentEvent e) {
      return TryParseRecord((EtwNative.EventRecord*)record, modelOffset, out e);
    }

    private static long ReadPointer(ReadOnlySpan<byte> data, int offset, int size) {
      return size == 4
        ? BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset))
        : BinaryPrimitives.ReadInt64LittleEndian(data.Slice(offset));
    }
  }

  /// <summary>
  /// Finds where a named field sits in an event's user data from the event's
  /// TRACE_EVENT_INFO (what TdhGetEventInformation returns): the sum of the
  /// sizes of the top-level fields before it. Gives up (-1) when a field
  /// before it has a variable size (a string, a structure, a counted array).
  /// </summary>
  internal static class TdhLayout {

    // TRACE_EVENT_INFO
    private const int PropertyCountOffset = 100;
    private const int TopLevelPropertyCountOffset = 104;
    private const int PropertyArrayOffset = 112;
    // EVENT_PROPERTY_INFO
    public const int PropertyInfoSize = 24;
    private const int PropertyStruct = 0x1;
    private const int PropertyParamLength = 0x2;
    private const int PropertyParamCount = 0x4;
    private const int PropertyParamFixedLength = 0x10;
    private const int PropertyParamFixedCount = 0x20;

    /// <summary>The byte size of a fixed-size TDH input type, or -1 for a variable one.</summary>
    public static int SizeOf(int inType, int pointerSize) {
      switch (inType) {
        case 3: case 4: return 1;                 // INT8, UINT8
        case 5: case 6: return 2;                 // INT16, UINT16
        case 7: case 8: case 11: case 13: case 20: return 4; // INT32, UINT32, FLOAT, BOOLEAN, HEXINT32
        case 9: case 10: case 12: case 17: case 21: return 8; // INT64, UINT64, DOUBLE, FILETIME, HEXINT64
        case 15: case 18: return 16;              // GUID, SYSTEMTIME
        case 16: return pointerSize;              // POINTER
        default: return -1;                       // strings, binary, SID, structures...
      }
    }

    public static int FindOffset(ReadOnlySpan<byte> info, string name, int pointerSize) {
      if (info.Length < PropertyArrayOffset)
        return -1;
      int count = BinaryPrimitives.ReadInt32LittleEndian(info.Slice(PropertyCountOffset));
      int topLevel = BinaryPrimitives.ReadInt32LittleEndian(info.Slice(TopLevelPropertyCountOffset));
      if (count < 0 || topLevel < 0 || topLevel > count || PropertyArrayOffset + (long)count * PropertyInfoSize > info.Length)
        return -1;
      int offset = 0;
      for (int i = 0; i < topLevel; i++) {
        ReadOnlySpan<byte> p = info.Slice(PropertyArrayOffset + i * PropertyInfoSize, PropertyInfoSize);
        int flags = BinaryPrimitives.ReadInt32LittleEndian(p);
        int nameOffset = BinaryPrimitives.ReadInt32LittleEndian(p.Slice(4));
        if (NameEquals(info, nameOffset, name))
          return offset;
        if ((flags & (PropertyStruct | PropertyParamLength | PropertyParamCount)) != 0)
          return -1;
        int inType = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(8));
        int itemCount = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(16));
        int length = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(18));
        int size = SizeOf(inType, pointerSize);
        if (size < 0) {
          // Binary with a fixed length is the only variable type with a known size.
          if (inType == 14 && length > 0 && (flags & PropertyParamFixedLength) != 0)
            size = length;
          else
            return -1;
        }
        int items = itemCount > 1 || (flags & PropertyParamFixedCount) != 0 ? Math.Max(1, itemCount) : 1;
        offset += size * items;
      }
      return -1;
    }

    private static bool NameEquals(ReadOnlySpan<byte> info, int offset, string name) {
      if (offset <= 0 || offset >= info.Length)
        return false;
      int i = 0;
      for (; offset + 2 * i + 1 < info.Length; i++) {
        char c = (char)BinaryPrimitives.ReadUInt16LittleEndian(info.Slice(offset + 2 * i));
        if (c == '\0')
          return i == name.Length;
        if (i >= name.Length || c != name[i])
          return false;
      }
      return false;
    }

    /// <summary>Builds a TRACE_EVENT_INFO with the given top-level fields: for tests and documentation.</summary>
    internal static byte[] Build(params (string Name, int InType, int Flags, int Count, int Length)[] fields) {
      int names = PropertyArrayOffset + fields.Length * PropertyInfoSize;
      int size = names;
      foreach (var f in fields)
        size += (f.Name.Length + 1) * 2;
      byte[] info = new byte[size];
      BinaryPrimitives.WriteInt32LittleEndian(info.AsSpan(PropertyCountOffset), fields.Length);
      BinaryPrimitives.WriteInt32LittleEndian(info.AsSpan(TopLevelPropertyCountOffset), fields.Length);
      int at = names;
      for (int i = 0; i < fields.Length; i++) {
        Span<byte> p = info.AsSpan(PropertyArrayOffset + i * PropertyInfoSize, PropertyInfoSize);
        BinaryPrimitives.WriteInt32LittleEndian(p, fields[i].Flags);
        BinaryPrimitives.WriteInt32LittleEndian(p.Slice(4), at);
        BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(8), (ushort)fields[i].InType);
        BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(16), (ushort)fields[i].Count);
        BinaryPrimitives.WriteUInt16LittleEndian(p.Slice(18), (ushort)fields[i].Length);
        Encoding.Unicode.GetBytes(fields[i].Name).CopyTo(info, at);
        at += (fields[i].Name.Length + 1) * 2;
      }
      return info;
    }
  }
}
