/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace OpenHardwareMonitor.Hardware.Integrations.Rtss {

  public enum RtssResult {
    /// <summary>The text was written to our OSD slot.</summary>
    Updated,
    /// <summary>RivaTuner Statistics Server is not running (no shared memory).</summary>
    NotRunning,
    /// <summary>The overlay was being drawn; try again on the next update.</summary>
    Busy,
    /// <summary>The shared memory has a layout this code does not understand.</summary>
    Unsupported,
    /// <summary>Every OSD slot belongs to another application.</summary>
    NoFreeSlot,
    /// <summary>Our slot was cleared and handed back.</summary>
    Released,
    /// <summary>There was no slot of ours to release.</summary>
    NothingToRelease
  }

  /// <summary>
  /// Shows text in games through RivaTuner Statistics Server's documented
  /// shared memory (RTSSSharedMemoryV2), the interface MSI Afterburner,
  /// HWiNFO and others use.
  ///
  /// The memory starts with a header (signature 'RTSS', version, then the
  /// size, offset and count of the application and OSD arrays). Each OSD
  /// entry has a 256-byte text, a 256-byte owner name and, from version 2.7,
  /// a 4096-byte extended text. A client claims the first entry whose owner
  /// is empty by writing its name there, keeps writing to the entry with its
  /// name, and clears the entry when done. Entry 0 is left to the primary
  /// client (Afterburner). From version 2.14 bit 0 of the busy word is a
  /// lock the renderer holds while drawing. Afterwards the frame counter is
  /// incremented so RTSS picks up the change.
  ///
  /// Every offset is checked against the mapped size before it is touched,
  /// so a different RTSS version, a damaged block or no RTSS at all is a
  /// result code, never a crash. The mapping is opened for each call and
  /// closed again, as the RTSS SDK sample does, so RTSS can restart freely.
  /// </summary>
  public sealed class RtssOsd {

    public const string SharedMemoryName = "RTSSSharedMemoryV2";
    public const string DefaultOwner = "OpenHardwareMonitor";

    /// <summary>'RTSS' as the C multi-character constant: 0x52545353.</summary>
    public const int Signature = 0x52545353;
    public const int MinimumVersion = 0x00020000;
    public const int ExtendedTextVersion = 0x00020007;
    public const int BusyLockVersion = 0x0002000E;

    // Header offsets (DWORDs).
    public const int SignatureOffset = 0;
    public const int VersionOffset = 4;
    public const int OsdEntrySizeOffset = 20;
    public const int OsdArrayOffsetOffset = 24;
    public const int OsdArraySizeOffset = 28;
    public const int OsdFrameOffset = 32;
    public const int BusyOffset = 36;
    public const int HeaderSize = 40;

    // Entry layout.
    public const int TextOffset = 0;
    public const int TextSize = 256;
    public const int OwnerOffset = 256;
    public const int OwnerSize = 256;
    public const int ExtendedTextOffset = 512;
    public const int ExtendedTextSize = 4096;

    private const int MaxEntries = 256;

    private readonly string owner;
    private readonly byte[] ownerBytes;
    private readonly string mappingName;
    private readonly object sync = new object();

    public RtssOsd(string owner = DefaultOwner, string mappingName = SharedMemoryName) {
      if (string.IsNullOrEmpty(owner) || owner.Length >= OwnerSize)
        throw new ArgumentException("The owner name must be 1 to 255 characters.", nameof(owner));
      this.owner = owner;
      ownerBytes = Encoding.ASCII.GetBytes(owner);
      this.mappingName = mappingName;
    }

    public string Owner => owner;

    /// <summary>Whether the last update claimed or used a slot that we have not released.</summary>
    public bool HoldsSlot { get; private set; }

    /// <summary>Writes the overlay text, claiming a slot the first time.</summary>
    public RtssResult Update(string text) {
      lock (sync) {
        return WithView((view, length) => UpdateView(view, length, text ?? ""));
      }
    }

    /// <summary>Clears our slot so the overlay disappears and the slot is free again.</summary>
    public RtssResult Release() {
      lock (sync) {
        RtssResult result = WithView(ReleaseView);
        if (result != RtssResult.Busy)
          HoldsSlot = false;
        return result;
      }
    }

    // ---- shared memory ------------------------------------------------------------

    private RtssResult WithView(Func<IntPtr, long, RtssResult> action) {
      IntPtr mapping = OpenFileMapping(FILE_MAP_READ | FILE_MAP_WRITE, false, mappingName);
      if (mapping == IntPtr.Zero)
        return RtssResult.NotRunning;
      try {
        IntPtr view = MapViewOfFile(mapping, FILE_MAP_READ | FILE_MAP_WRITE, 0, 0, UIntPtr.Zero);
        if (view == IntPtr.Zero)
          return RtssResult.NotRunning;
        try {
          MemoryBasicInformation info;
          if (VirtualQuery(view, out info, (UIntPtr)Marshal.SizeOf<MemoryBasicInformation>()) == UIntPtr.Zero)
            return RtssResult.Unsupported;
          return action(view, (long)(ulong)info.RegionSize);
        } finally {
          UnmapViewOfFile(view);
        }
      } finally {
        CloseHandle(mapping);
      }
    }

    private readonly struct Layout {
      public Layout(int version, int entrySize, int arrayOffset, int arraySize) {
        Version = version;
        EntrySize = entrySize;
        ArrayOffset = arrayOffset;
        ArraySize = arraySize;
      }
      public int Version { get; }
      public int EntrySize { get; }
      public int ArrayOffset { get; }
      public int ArraySize { get; }
      public bool Extended => Version >= ExtendedTextVersion;
    }

    /// <summary>Reads and checks the header; null when it cannot be used safely.</summary>
    private static Layout? ReadLayout(IntPtr view, long length) {
      if (length < HeaderSize)
        return null;
      if (Marshal.ReadInt32(view, SignatureOffset) != Signature)
        return null;
      int version = Marshal.ReadInt32(view, VersionOffset);
      if (version < MinimumVersion)
        return null;
      int entrySize = Marshal.ReadInt32(view, OsdEntrySizeOffset);
      int arrayOffset = Marshal.ReadInt32(view, OsdArrayOffsetOffset);
      int arraySize = Marshal.ReadInt32(view, OsdArraySizeOffset);
      int needed = version >= ExtendedTextVersion ? ExtendedTextOffset + ExtendedTextSize
        : OwnerOffset + OwnerSize;
      if (entrySize < needed || arrayOffset < HeaderSize || arraySize < 1 || arraySize > MaxEntries)
        return null;
      if ((long)arrayOffset + (long)entrySize * arraySize > length)
        return null;
      return new Layout(version, entrySize, arrayOffset, arraySize);
    }

    private RtssResult UpdateView(IntPtr view, long length, string text) {
      Layout? read = ReadLayout(view, length);
      if (read == null)
        return RtssResult.Unsupported;
      Layout layout = read.Value;

      // First pass: our slot from before. Second pass: the first free one.
      // Entry 0 is the primary client's (Afterburner), as in the SDK sample.
      IntPtr entry = IntPtr.Zero;
      for (int pass = 0; pass < 2 && entry == IntPtr.Zero; pass++) {
        for (int i = 1; i < layout.ArraySize; i++) {
          IntPtr candidate = view + layout.ArrayOffset + i * layout.EntrySize;
          if (pass == 1 && Marshal.ReadByte(candidate, OwnerOffset) == 0)
            WriteString(candidate + OwnerOffset, ownerBytes, OwnerSize);
          if (OwnerIs(candidate)) {
            entry = candidate;
            break;
          }
        }
      }
      if (entry == IntPtr.Zero)
        return RtssResult.NoFreeSlot;
      HoldsSlot = true;

      byte[] bytes = Encode(text);
      if (layout.Extended) {
        if (layout.Version >= BusyLockVersion) {
          if (!TryLock(view))
            return RtssResult.Busy;
          try {
            WriteString(entry + ExtendedTextOffset, bytes, ExtendedTextSize);
          } finally {
            Unlock(view);
          }
        } else {
          WriteString(entry + ExtendedTextOffset, bytes, ExtendedTextSize);
        }
      } else {
        WriteString(entry + TextOffset, bytes, TextSize);
      }
      BumpFrame(view);
      return RtssResult.Updated;
    }

    private RtssResult ReleaseView(IntPtr view, long length) {
      Layout? read = ReadLayout(view, length);
      if (read == null)
        return RtssResult.Unsupported;
      Layout layout = read.Value;
      bool released = false;
      for (int i = 1; i < layout.ArraySize; i++) {
        IntPtr entry = view + layout.ArrayOffset + i * layout.EntrySize;
        if (!OwnerIs(entry))
          continue;
        // The text first, then the owner, so the renderer never sees our
        // text in a slot that looks free.
        int textEnd = layout.Extended ? ExtendedTextOffset + ExtendedTextSize : OwnerOffset;
        ZeroMemory(entry + TextOffset, TextSize);
        if (layout.Extended)
          ZeroMemory(entry + ExtendedTextOffset, ExtendedTextSize);
        ZeroMemory(entry + OwnerOffset, OwnerSize);
        if (layout.EntrySize > textEnd)
          ZeroMemory(entry + textEnd, layout.EntrySize - textEnd);
        released = true;
      }
      if (!released)
        return RtssResult.NothingToRelease;
      BumpFrame(view);
      return RtssResult.Released;
    }

    private bool OwnerIs(IntPtr entry) {
      for (int i = 0; i < ownerBytes.Length; i++) {
        if (Marshal.ReadByte(entry, OwnerOffset + i) != ownerBytes[i])
          return false;
      }
      return Marshal.ReadByte(entry, OwnerOffset + ownerBytes.Length) == 0;
    }

    /// <summary>
    /// RTSS takes text in the system ANSI code page. Latin-1 covers the
    /// degree sign and accented names; anything else becomes "?".
    /// </summary>
    public static byte[] Encode(string text) {
      byte[] bytes = new byte[text.Length];
      int count = 0;
      foreach (char c in text) {
        if (c == '\0')
          continue;
        bytes[count++] = c <= 0xFF ? (byte)c : (byte)'?';
      }
      Array.Resize(ref bytes, count);
      return bytes;
    }

    /// <summary>Copies a string and its terminating null, cut to the field size.</summary>
    private static void WriteString(IntPtr destination, byte[] bytes, int fieldSize) {
      int count = Math.Min(bytes.Length, fieldSize - 1);
      Marshal.Copy(bytes, 0, destination, count);
      Marshal.WriteByte(destination, count, 0);
    }

    private static void ZeroMemory(IntPtr destination, int count) {
      byte[] zeros = new byte[Math.Min(count, 4096)];
      for (int done = 0; done < count; done += zeros.Length)
        Marshal.Copy(zeros, 0, destination + done, Math.Min(zeros.Length, count - done));
    }

    // The busy word is shared with the renderer in another process, so it is
    // changed atomically. A ref to it is formed from the mapped address,
    // which Interlocked accepts without unsafe code; the view stays mapped
    // for the whole call.
    private static ref int Word(IntPtr view, int offset) {
      return ref Unsafe.AddByteOffset(ref Unsafe.NullRef<int>(), view + offset);
    }

    private static bool TryLock(IntPtr view) {
      return (Interlocked.Or(ref Word(view, BusyOffset), 1) & 1) == 0;
    }

    private static void Unlock(IntPtr view) {
      Interlocked.And(ref Word(view, BusyOffset), ~1);
    }

    private static void BumpFrame(IntPtr view) {
      Interlocked.Increment(ref Word(view, OsdFrameOffset));
    }

    // ---- Win32 ----------------------------------------------------------------------

    private const uint FILE_MAP_WRITE = 0x0002;
    private const uint FILE_MAP_READ = 0x0004;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryBasicInformation {
      public IntPtr BaseAddress;
      public IntPtr AllocationBase;
      public uint AllocationProtect;
      public ushort PartitionId;
      public UIntPtr RegionSize;
      public uint State;
      public uint Protect;
      public uint Type;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "OpenFileMappingW")]
    private static extern IntPtr OpenFileMapping(uint desiredAccess, bool inheritHandle, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr MapViewOfFile(IntPtr mapping, uint desiredAccess, uint offsetHigh,
      uint offsetLow, UIntPtr bytesToMap);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnmapViewOfFile(IntPtr baseAddress);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern UIntPtr VirtualQuery(IntPtr address, out MemoryBasicInformation buffer, UIntPtr length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
  }
}
