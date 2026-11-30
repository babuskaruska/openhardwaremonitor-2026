/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Runtime.InteropServices;

namespace OpenHardwareMonitor.Hardware.GameLab {

  /// <summary>
  /// The Event Tracing for Windows calls of a real-time session, declared by
  /// hand (no TraceEvent package). advapi32 and tdh load from System32 by
  /// full path through <see cref="SystemLibraries"/>. Layouts are those of
  /// a 64-bit process; GameLab tests check the sizes and offsets.
  /// </summary>
  internal static unsafe class EtwNative {

    public const int ErrorSuccess = 0;
    public const int ErrorAccessDenied = 5;
    public const int ErrorInsufficientBuffer = 122;
    public const int ErrorAlreadyExists = 183;
    public const int ErrorMoreData = 234;
    public const int ErrorWmiInstanceNotFound = 4201;
    public const int ErrorCancelled = 1223;

    public const uint WnodeFlagTracedGuid = 0x00020000;
    public const uint EventTraceRealTimeMode = 0x00000100;
    public const uint ProcessTraceModeRealTime = 0x00000100;
    public const uint ProcessTraceModeEventRecord = 0x10000000;
    /// <summary>Keeps the session's own clock (QueryPerformanceCounter) instead of converting to system time.</summary>
    public const uint ProcessTraceModeRawTimestamp = 0x00001000;
    public const uint EventTraceControlStop = 1;
    public const uint EventControlCodeEnableProvider = 1;
    public const uint EventControlCodeDisableProvider = 0;
    public const uint EnableTraceParametersVersion2 = 2;
    public const uint EventFilterTypeEventId = 0x80000200;
    public const byte TraceLevelVerbose = 5;
    public const long InvalidProcessTraceHandle = -1;

    /// <summary>sizeof(EVENT_TRACE_PROPERTIES); the session name follows it.</summary>
    public const int PropertiesSize = 120;
    // Offsets into EVENT_TRACE_PROPERTIES.
    public const int WnodeBufferSize = 0;
    public const int WnodeClientContext = 40;
    public const int WnodeFlags = 44;
    public const int PropBufferSize = 48;
    public const int PropMinimumBuffers = 52;
    public const int PropMaximumBuffers = 56;
    public const int PropLogFileMode = 64;
    public const int PropFlushTimer = 68;
    public const int PropEventsLost = 88;
    public const int PropLogFileNameOffset = 112;
    public const int PropLoggerNameOffset = 116;
    /// <summary>Room for the session name (up to 255 characters) before the log file name.</summary>
    private const int NameRoom = 512;

    [StructLayout(LayoutKind.Sequential)]
    public struct EventDescriptor {
      public ushort Id;
      public byte Version;
      public byte Channel;
      public byte Level;
      public byte Opcode;
      public ushort Task;
      public ulong Keyword;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventHeader {
      public ushort Size;
      public ushort HeaderType;
      public ushort Flags;
      public ushort EventProperty;
      public uint ThreadId;
      public uint ProcessId;
      public long TimeStamp;
      public Guid ProviderId;
      public EventDescriptor EventDescriptor;
      public ulong ProcessorTime;
      public Guid ActivityId;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventRecord {
      public EventHeader EventHeader;
      public uint BufferContext;
      public ushort ExtendedDataCount;
      public ushort UserDataLength;
      public IntPtr ExtendedData;
      public IntPtr UserData;
      public IntPtr UserContext;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventTraceHeader {
      public ushort Size;
      public ushort FieldTypeFlags;
      public uint Version;
      public uint ThreadId;
      public uint ProcessId;
      public long TimeStamp;
      public Guid Guid;
      public ulong ProcessorTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventTrace {
      public EventTraceHeader Header;
      public uint InstanceId;
      public uint ParentInstanceId;
      public Guid ParentGuid;
      public IntPtr MofData;
      public uint MofLength;
      public uint BufferContext;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TraceLogfileHeader {
      public uint BufferSize;
      public uint Version;
      public uint ProviderVersion;
      public uint NumberOfProcessors;
      public long EndTime;
      public uint TimerResolution;
      public uint MaximumFileSize;
      public uint LogFileMode;
      public uint BuffersWritten;
      public Guid LogInstanceGuid;
      public IntPtr LoggerName;
      public IntPtr LogFileName;
      public fixed byte TimeZone[172];
      public long BootTime;
      public long PerfFreq;
      public long StartTime;
      public uint ReservedFlags;
      public uint BuffersLost;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventTraceLogfile {
      public IntPtr LogFileName;
      public IntPtr LoggerName;
      public long CurrentTime;
      public uint BuffersRead;
      public uint ProcessTraceMode;
      public EventTrace CurrentEvent;
      public TraceLogfileHeader LogfileHeader;
      public IntPtr BufferCallback;
      public uint BufferSize;
      public uint Filled;
      public uint EventsLost;
      public IntPtr EventRecordCallback;
      public uint IsKernelTrace;
      public IntPtr Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EnableTraceParameters {
      public uint Version;
      public uint EnableProperty;
      public uint ControlFlags;
      public Guid SourceId;
      public IntPtr EnableFilterDesc;
      public uint FilterDescCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventFilterDescriptor {
      public ulong Ptr;
      public uint Size;
      public uint Type;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, EntryPoint = "StartTraceW")]
    public static extern int StartTrace(out long handle, string name, IntPtr properties);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, EntryPoint = "ControlTraceW")]
    public static extern int ControlTrace(long handle, string? name, IntPtr properties, uint controlCode);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    public static extern int EnableTraceEx2(long handle, in Guid provider, uint controlCode, byte level,
      ulong matchAnyKeyword, ulong matchAllKeyword, uint timeout, EnableTraceParameters* parameters);

    [DllImport("advapi32.dll", ExactSpelling = true, EntryPoint = "OpenTraceW", SetLastError = true)]
    public static extern long OpenTrace(EventTraceLogfile* logfile);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    public static extern int ProcessTrace(long* handles, uint count, IntPtr startTime, IntPtr endTime);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    public static extern int CloseTrace(long handle);

    [DllImport("tdh.dll", ExactSpelling = true)]
    public static extern int TdhGetEventInformation(EventRecord* record, uint contextCount, IntPtr context,
      byte* buffer, ref uint size);

    /// <summary>Fills an EVENT_TRACE_PROPERTIES for a real-time session in <paramref name="buffer"/> (zeroed, large enough).</summary>
    /// <param name="forControl">For ControlTrace, which writes the log file name back as well.</param>
    public static void WriteProperties(Span<byte> buffer, string name, bool forControl) {
      buffer.Clear();
      System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(buffer.Slice(WnodeBufferSize), buffer.Length);
      // ClientContext 1: QueryPerformanceCounter timestamps, the clock of Stopwatch.
      System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(buffer.Slice(WnodeClientContext), 1);
      System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(WnodeFlags), WnodeFlagTracedGuid);
      System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(buffer.Slice(PropBufferSize), 64);  // KB
      System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(buffer.Slice(PropMinimumBuffers), 0);
      System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(buffer.Slice(PropMaximumBuffers), 0);
      System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(PropLogFileMode), EventTraceRealTimeMode);
      System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(buffer.Slice(PropFlushTimer), 1);   // s
      System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(buffer.Slice(PropLoggerNameOffset), PropertiesSize);
      if (forControl)
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(buffer.Slice(PropLogFileNameOffset),
          PropertiesSize + NameRoom);
      for (int i = 0; i < name.Length; i++)
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(buffer.Slice(PropertiesSize + 2 * i), name[i]);
    }

    /// <summary>The bytes of a properties block: the structure, the session name and a log file name.</summary>
    public const int PropertiesBytes = PropertiesSize + NameRoom + 1024;
  }
}
