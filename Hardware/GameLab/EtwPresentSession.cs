/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

namespace OpenHardwareMonitor.Hardware.GameLab {

  /// <summary>Whether frame times can be captured right now.</summary>
  public enum CaptureState {
    /// <summary>No session: no game, or capture is off.</summary>
    Off,
    Starting,
    Running,
    /// <summary>Windows refused the session: it needs administrator rights or the Performance Log Users group.</summary>
    NeedsAdministrator,
    /// <summary>Another failure; <see cref="IPresentCapture.Problem"/> says which.</summary>
    Unavailable
  }

  /// <summary>Where frame times come from: the ETW session, or a fake in tests and renders.</summary>
  internal interface IPresentCapture : IDisposable {
    CaptureState State { get; }
    string? Problem { get; }
    FrameTracker Tracker { get; }
    /// <summary>Starts capturing if not already; returns at once (the session starts on its own thread).</summary>
    void Start();
    /// <summary>Stops capturing; may wait up to a second for the session to flush.</summary>
    void Stop();
  }

  /// <summary>
  /// A real-time ETW session on the present events of Microsoft-Windows-DXGI,
  /// Microsoft-Windows-D3D9 and Microsoft-Windows-DxgKrnl, the method of
  /// PresentMon: nothing is injected into games, Windows reports each
  /// Present call. Events are filtered by ID in the providers, so only
  /// present events are delivered (a few per frame).
  ///
  /// <para>The session, its consumer and the callback run on one dedicated
  /// background thread, started by <see cref="Start"/> and ended by
  /// <see cref="Stop"/>; nothing runs while it is stopped. A session left
  /// behind by a crash (same name) is stopped and replaced. Without
  /// administrator rights Windows refuses the session: the state becomes
  /// <see cref="CaptureState.NeedsAdministrator"/> and nothing else happens.</para>
  /// </summary>
  internal sealed unsafe class EtwPresentSession : IPresentCapture {

    /// <summary>
    /// The name of the event session, one for each data folder. A second
    /// copy with its own data folder (a portable copy, a test copy) used to
    /// share the name, and on starting it stopped the first copy's session
    /// as "left behind by an earlier run".
    /// </summary>
    public static readonly string SessionName = "OHM Bench Game lab" + Maintenance.AppDataPaths.InstanceSuffix;

    // DXGI and D3D9 are small providers: every keyword, and the event ID filter
    // keeps only the present events. The graphics kernel has costly keywords
    // (profiler, references, memory), so only Base and the channel keywords,
    // as PresentMon enables it.
    private const ulong AllKeywords = ulong.MaxValue;
    private const ulong KernelKeywords = 0x1 | 0xFF00000000000000;

    private static EtwPresentSession? active;

    private readonly object sync = new object();
    private readonly FrameTracker tracker = new FrameTracker();
    private readonly Func<int, int, int> modelOffset;
    private readonly ModelOffsetCache offsets = new ModelOffsetCache();
    private Thread? thread;
    private long sessionHandle;
    private long traceHandle = EtwNative.InvalidProcessTraceHandle;
    private volatile CaptureState state = CaptureState.Off;
    private volatile string? problem;
    private volatile bool stopRequested;
    private int pendingModelOffset = -1;
    private bool leftoverChecked;

    public EtwPresentSession() {
      modelOffset = (id, version) => pendingModelOffset;
    }

    public CaptureState State {
      get { return state; }
    }

    public string? Problem {
      get { return problem; }
    }

    public FrameTracker Tracker {
      get { return tracker; }
    }

    public void Start() {
      lock (sync) {
        if (thread != null && thread.IsAlive)
          return;
        stopRequested = false;
        state = CaptureState.Starting;
        problem = null;
        thread = new Thread(Run) {
          IsBackground = true,
          Name = "Game lab frame capture"
        };
        thread.Start();
      }
    }

    public void Stop() {
      Thread? running;
      lock (sync) {
        stopRequested = true;
        running = thread;
        StopSession();
      }
      if (running != null && running != Thread.CurrentThread && !running.Join(TimeSpan.FromSeconds(3)))
        problem = Tr("The capture thread did not stop in time.");
      lock (sync) {
        if (state == CaptureState.Running || state == CaptureState.Starting)
          state = CaptureState.Off;
      }
    }

    public void Dispose() {
      Stop();
    }

    /// <summary>
    /// Stops a session of the same name that a crash or a killed process
    /// left behind. Real-time sessions outlive their process: without this,
    /// such a session keeps the graphics providers enabled (every present
    /// on the PC still raises its events into buffers nobody reads) until
    /// the next capture or a restart, and with capture off or without
    /// administrator rights that next capture may never come. Does nothing
    /// once this instance has started a session of its own, and runs at most
    /// once. Call off the UI thread (stopping a session flushes it).
    /// </summary>
    public void StopLeftover() {
      lock (sync) {
        if (leftoverChecked || thread != null)
          return;
        leftoverChecked = true;
        IntPtr properties = Marshal.AllocHGlobal(EtwNative.PropertiesBytes);
        try {
          EtwNative.WriteProperties(new Span<byte>((void*)properties, EtwNative.PropertiesBytes), SessionName, true);
          int status = EtwNative.ControlTrace(0, SessionName, properties, EtwNative.EventTraceControlStop);
          if (status == EtwNative.ErrorSuccess)
            Maintenance.ApplicationLog.Info("Game lab: stopped a frame capture session left behind by an earlier run.");
        } catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) {
        } finally {
          Marshal.FreeHGlobal(properties);
        }
      }
    }

    // ---- the capture thread -------------------------------------------------------

    private void Run() {
      try {
        if (!Open())
          return;
        long handle = traceHandle;
        state = CaptureState.Running;
        int status = EtwNative.ProcessTrace(&handle, 1, IntPtr.Zero, IntPtr.Zero);
        if (status != EtwNative.ErrorSuccess && status != EtwNative.ErrorCancelled && !stopRequested)
          Fail(CaptureState.Unavailable, TrF("Reading the events stopped (error {0}).", Code(status)));
      } catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) {
        Fail(CaptureState.Unavailable, Tr("Event tracing is not available on this system."));
      } finally {
        lock (sync) {
          Interlocked.CompareExchange(ref active, null, this);
          if (traceHandle != EtwNative.InvalidProcessTraceHandle) {
            EtwNative.CloseTrace(traceHandle);
            traceHandle = EtwNative.InvalidProcessTraceHandle;
          }
          StopSession();
          if (state == CaptureState.Running || state == CaptureState.Starting)
            state = CaptureState.Off;
        }
      }
    }

    private bool Open() {
      IntPtr properties = Marshal.AllocHGlobal(EtwNative.PropertiesBytes);
      try {
        int status;
        long handle;
        lock (sync) {
          if (stopRequested)
            return false;
          EtwNative.WriteProperties(new Span<byte>((void*)properties, EtwNative.PropertiesBytes), SessionName, false);
          status = EtwNative.StartTrace(out handle, SessionName, properties);
          if (status == EtwNative.ErrorAlreadyExists) {
            // Left behind by a crash: real-time sessions outlive their process.
            EtwNative.WriteProperties(new Span<byte>((void*)properties, EtwNative.PropertiesBytes), SessionName, true);
            int stopped = EtwNative.ControlTrace(0, SessionName, properties, EtwNative.EventTraceControlStop);
            EtwNative.WriteProperties(new Span<byte>((void*)properties, EtwNative.PropertiesBytes), SessionName, false);
            status = EtwNative.StartTrace(out handle, SessionName, properties);
            // Without administrator rights the session of an elevated copy
            // can be neither stopped nor replaced: say what is missing, not
            // "error 183".
            if (status == EtwNative.ErrorAlreadyExists && stopped == EtwNative.ErrorAccessDenied)
              status = EtwNative.ErrorAccessDenied;
          }
          if (status == EtwNative.ErrorAccessDenied) {
            Fail(CaptureState.NeedsAdministrator, Tr("Frame rate capture needs OHM Bench to run as administrator " +
              "(or your account in the Performance Log Users group)."));
            return false;
          }
          if (status != EtwNative.ErrorSuccess) {
            Fail(CaptureState.Unavailable, TrF("Windows did not start the event session (error {0}).", Code(status)));
            return false;
          }
          sessionHandle = handle;
        }

        // DXGI and D3D9 carry the frames; the kernel adds Vulkan and OpenGL and the present mode.
        bool dxgi = Enable(PresentEvents.DxgiProvider, PresentEvents.DxgiEvents);
        bool d3d9 = Enable(PresentEvents.D3d9Provider, PresentEvents.D3d9Events);
        bool kernel = Enable(PresentEvents.DxgKrnlProvider, PresentEvents.KernelEvents, KernelKeywords);
        if (!dxgi && !d3d9 && !kernel) {
          Fail(CaptureState.Unavailable, Tr("Windows did not enable the graphics events."));
          return false;
        }

        EtwNative.EventTraceLogfile logfile = default;
        IntPtr name = Marshal.StringToHGlobalUni(SessionName);
        try {
          logfile.LoggerName = name;
          // Raw timestamps: QueryPerformanceCounter ticks, the clock of Stopwatch that the tracker compares with.
          logfile.ProcessTraceMode = EtwNative.ProcessTraceModeRealTime | EtwNative.ProcessTraceModeEventRecord |
            EtwNative.ProcessTraceModeRawTimestamp;
          logfile.EventRecordCallback = (IntPtr)(delegate* unmanaged<EtwNative.EventRecord*, void>)&OnRecord;
          Volatile.Write(ref active, this);
          long trace = EtwNative.OpenTrace(&logfile);
          if (trace == EtwNative.InvalidProcessTraceHandle) {
            int error = Marshal.GetLastPInvokeError();
            Fail(error == EtwNative.ErrorAccessDenied ? CaptureState.NeedsAdministrator : CaptureState.Unavailable,
              TrF("Windows did not open the event session (error {0}).", Code(error)));
            return false;
          }
          lock (sync) {
            traceHandle = trace;
            if (stopRequested)
              return false;
          }
        } finally {
          Marshal.FreeHGlobal(name);
        }
        return true;
      } finally {
        Marshal.FreeHGlobal(properties);
      }
    }

    private bool Enable(Guid provider, ushort[] ids, ulong keywords = AllKeywords) {
      // EVENT_FILTER_EVENT_ID: FilterIn, Reserved, Count, then the IDs.
      int size = 4 + 2 * ids.Length;
      byte* filter = stackalloc byte[size];
      filter[0] = 1;
      filter[1] = 0;
      *(ushort*)(filter + 2) = (ushort)ids.Length;
      for (int i = 0; i < ids.Length; i++)
        *(ushort*)(filter + 4 + 2 * i) = ids[i];
      EtwNative.EventFilterDescriptor descriptor = new EtwNative.EventFilterDescriptor {
        Ptr = (ulong)filter,
        Size = (uint)size,
        Type = EtwNative.EventFilterTypeEventId
      };
      EtwNative.EnableTraceParameters parameters = new EtwNative.EnableTraceParameters {
        Version = EtwNative.EnableTraceParametersVersion2,
        EnableFilterDesc = (IntPtr)(&descriptor),
        FilterDescCount = 1
      };
      int status = EtwNative.EnableTraceEx2(sessionHandle, provider, EtwNative.EventControlCodeEnableProvider,
        EtwNative.TraceLevelVerbose, keywords, 0, 0, &parameters);
      if (status == EtwNative.ErrorSuccess)
        return true;
      // Windows before 8.1 has no event ID filter: every event of the provider then, filtered here.
      parameters.EnableFilterDesc = IntPtr.Zero;
      parameters.FilterDescCount = 0;
      status = EtwNative.EnableTraceEx2(sessionHandle, provider, EtwNative.EventControlCodeEnableProvider,
        EtwNative.TraceLevelVerbose, keywords, 0, 0, &parameters);
      return status == EtwNative.ErrorSuccess;
    }

    /// <summary>Stops the session (ProcessTrace then returns). Under the lock.</summary>
    private void StopSession() {
      if (sessionHandle == 0)
        return;
      IntPtr properties = Marshal.AllocHGlobal(EtwNative.PropertiesBytes);
      try {
        EtwNative.WriteProperties(new Span<byte>((void*)properties, EtwNative.PropertiesBytes), SessionName, true);
        EtwNative.ControlTrace(sessionHandle, null, properties, EtwNative.EventTraceControlStop);
      } catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) {
      } finally {
        Marshal.FreeHGlobal(properties);
        sessionHandle = 0;
      }
    }

    private void Fail(CaptureState kind, string text) {
      if (stopRequested)
        return;   // a failure caused by stopping is no failure
      problem = text;
      state = kind;
    }

    private static string Code(int status) {
      return status.ToString(CultureInfo.InvariantCulture);
    }

    // ---- events -------------------------------------------------------------------

    [UnmanagedCallersOnly]
    private static void OnRecord(EtwNative.EventRecord* record) {
      try {
        Volatile.Read(ref active)?.Handle(record);
      } catch (Exception) {
        // Never let an exception cross into Windows' event dispatch.
      }
    }

    private void Handle(EtwNative.EventRecord* record) {
      ref EtwNative.EventHeader h = ref record->EventHeader;
      int id = h.EventDescriptor.Id;
      int version = h.EventDescriptor.Version;
      pendingModelOffset = -1;
      if (h.ProviderId == PresentEvents.DxgKrnlProvider &&
        (id == PresentEvents.KernelPresentHistoryStart || id == PresentEvents.KernelPresentHistoryDetailedStart))
        pendingModelOffset = offsets.Get(record, id, version, PresentEvents.PointerSize(h.Flags));
      if (PresentEvents.TryParseRecord(record, modelOffset, out PresentEvent e))
        tracker.OnEvent(e);
    }

    /// <summary>Where "Model" sits in each kernel present history event version, found once through TDH.</summary>
    private sealed class ModelOffsetCache {
      private readonly int[] keys = new int[16];
      private readonly int[] values = new int[16];
      private int count;

      public int Get(EtwNative.EventRecord* record, int id, int version, int pointerSize) {
        int key = (id << 16) | (version << 4) | pointerSize;
        for (int i = 0; i < count; i++)
          if (keys[i] == key)
            return values[i];
        int offset = Resolve(record, pointerSize);
        if (count < keys.Length) {
          keys[count] = key;
          values[count] = offset;
          count++;
        }
        return offset;
      }

      private static int Resolve(EtwNative.EventRecord* record, int pointerSize) {
        try {
          uint size = 0;
          int status = EtwNative.TdhGetEventInformation(record, 0, IntPtr.Zero, null, ref size);
          if (status != EtwNative.ErrorInsufficientBuffer || size == 0 || size > 1 << 16)
            return -1;
          byte[] buffer = new byte[size];
          fixed (byte* p = buffer) {
            status = EtwNative.TdhGetEventInformation(record, 0, IntPtr.Zero, p, ref size);
            if (status != EtwNative.ErrorSuccess)
              return -1;
          }
          return TdhLayout.FindOffset(buffer, "Model", pointerSize);
        } catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) {
          return -1;
        }
      }
    }
  }
}
