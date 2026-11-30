/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Diagnostics;

namespace OpenHardwareMonitor.Hardware.GameLab {

  /// <summary>How a process shows its frames, as far as the events tell.</summary>
  public struct PresentModeInfo {
    /// <summary>Recent full-screen exclusive flips (the kernel's legacy flip).</summary>
    public bool ExclusiveFlip;
    /// <summary>The latest D3DKMT_PRESENT_MODEL of the process; -1 when unknown.</summary>
    public int Model;
    /// <summary>DXGI SyncInterval of the latest present (0: V-Sync off); -1 when unknown.</summary>
    public int SyncInterval;
    /// <summary>The latest present asked to allow tearing (DXGI_PRESENT_ALLOW_TEARING).</summary>
    public bool AllowTearing;
    /// <summary>Which events the frame times come from: "DXGI", "D3D9", "Kernel" or null.</summary>
    public string? Source;
  }

  /// <summary>
  /// Turns present events into frame times, per process and swap chain, in
  /// fixed ring buffers (8192 frame times each, at most 64 swap chains), and
  /// answers what the user interface and the session recorder ask: the
  /// present rate of a process, its recent frame times, the frames since the
  /// last call, and its present mode.
  ///
  /// <para>A frame time is the time from one Present call to the next on the
  /// same swap chain (PresentMon's MsBetweenPresents). Gaps longer than a
  /// second (a pause, a loading screen that stops presenting) are not
  /// frames. A DXGI present made inside a D3D9 present on the same thread
  /// is the same frame and is skipped, as PresentMon does. Kernel events
  /// count only for a process that shows no DXGI or D3D9 presents (Vulkan or
  /// OpenGL), and only one kind of them, so no frame is counted twice.</para>
  ///
  /// <para>Threading: <see cref="OnEvent"/> runs on the ETW thread; the
  /// queries run anywhere. One short lock; nothing is allocated after a swap
  /// chain's buffer exists.</para>
  /// </summary>
  internal sealed class FrameTracker {

    public const int MaxStreams = 64;
    public const int RingSize = 8192;
    /// <summary>A longer time between two presents is a pause, not a frame, ms.</summary>
    public const double PauseMs = 1000;
    /// <summary>The rate is measured over this window of frames, s.</summary>
    public const double RecentSeconds = 2;
    /// <summary>
    /// A swap chain silent for longer no longer presents, s. Longer than the
    /// window, because a real-time session delivers its events up to a
    /// second or so late (its buffers flush once a second).
    /// </summary>
    public const double StaleSeconds = 3;
    private const double RecycleSeconds = 10;
    private const int MaxThreads = 64;

    private sealed class Stream {
      public int ProcessId;
      public long Key;
      public bool Api;
      public PresentEventKind Kind;
      public int Generation;
      public bool InUse;
      public bool HasLast;
      public long LastTimestamp;
      public long Written;
      public float[] Ring = new float[RingSize];
      public int SyncInterval = -1;
      public int Flags;
      public int Model = -1;
    }

    private struct ThreadState {
      public int ThreadId;
      public bool InD3d9Present;
      public long Timestamp;
    }

    /// <summary>Where a reader left off: which stream and how many frames of it were read.</summary>
    public struct Cursor {
      internal int Slot;
      internal int Generation;
      internal long Position;
      internal bool Valid;
    }

    private readonly object sync = new object();
    private readonly Stream?[] streams = new Stream?[MaxStreams];
    private readonly ThreadState[] threads = new ThreadState[MaxThreads];
    private readonly double frequency;
    private long events;

    public FrameTracker() : this(Stopwatch.Frequency) {
    }

    /// <param name="ticksPerSecond">Of the event timestamps (QueryPerformanceFrequency).</param>
    public FrameTracker(double ticksPerSecond) {
      frequency = ticksPerSecond > 0 ? ticksPerSecond : Stopwatch.Frequency;
    }

    public double TicksPerSecond {
      get { return frequency; }
    }

    /// <summary>Events seen since the start, for the status line.</summary>
    public long EventCount {
      get { return System.Threading.Interlocked.Read(ref events); }
    }

    public void Reset() {
      lock (sync) {
        foreach (Stream? s in streams)
          if (s != null) {
            s.InUse = false;
            s.Generation++;
          }
        Array.Clear(threads);
      }
    }

    // ---- events (ETW thread) ----------------------------------------------------------

    public void OnEvent(in PresentEvent e) {
      System.Threading.Interlocked.Increment(ref events);
      lock (sync) {
        switch (e.Kind) {
          case PresentEventKind.D3d9PresentStart:
            SetThread(e.ThreadId, true, e.Timestamp);
            Frame(e, e.SwapChain, true);
            break;
          case PresentEventKind.D3d9PresentStop:
            SetThread(e.ThreadId, false, e.Timestamp);
            break;
          case PresentEventKind.DxgiPresentStart:
            if (InD3d9Present(e.ThreadId))
              break;
            Stream? s = Frame(e, e.SwapChain, true);
            if (s != null) {
              s.SyncInterval = e.SyncInterval;
              s.Flags = e.Flags;
            }
            break;
          case PresentEventKind.KernelFlip:
          case PresentEventKind.KernelBlit:
          case PresentEventKind.KernelPresentHistory:
            Stream? k = Frame(e, -(long)e.Kind, false);
            if (k != null && e.Model >= 0)
              k.Model = e.Model;
            break;
        }
      }
    }

    private Stream? Frame(in PresentEvent e, long key, bool api) {
      Stream? s = Find(e.ProcessId, key, api, e.Timestamp, true);
      if (s == null)
        return null;
      s.Kind = e.Kind;
      if (s.HasLast) {
        double ms = (e.Timestamp - s.LastTimestamp) * 1000.0 / frequency;
        if (ms > 0 && ms < PauseMs) {
          s.Ring[s.Written % RingSize] = (float)ms;
          s.Written++;
        }
      }
      if (!s.HasLast || e.Timestamp >= s.LastTimestamp) {
        s.LastTimestamp = e.Timestamp;
        s.HasLast = true;
      }
      return s;
    }

    private Stream? Find(int pid, long key, bool api, long now, bool create) {
      int free = -1, oldest = -1;
      long oldestTimestamp = long.MaxValue;
      long recycle = now - (long)(RecycleSeconds * frequency);
      for (int i = 0; i < streams.Length; i++) {
        Stream? s = streams[i];
        if (s == null || !s.InUse) {
          if (free < 0)
            free = i;
          continue;
        }
        if (s.ProcessId == pid && s.Key == key && s.Api == api)
          return s;
        if (s.LastTimestamp < recycle && s.LastTimestamp < oldestTimestamp) {
          oldest = i;
          oldestTimestamp = s.LastTimestamp;
        }
      }
      if (!create)
        return null;
      int slot = free >= 0 ? free : oldest;
      if (slot < 0)
        return null;   // every swap chain is busy: ignore a 65th rather than lose one in use
      Stream stream = streams[slot] ??= new Stream();
      stream.ProcessId = pid;
      stream.Key = key;
      stream.Api = api;
      stream.InUse = true;
      stream.Generation++;
      stream.HasLast = false;
      stream.Written = 0;
      stream.SyncInterval = -1;
      stream.Flags = 0;
      stream.Model = -1;
      return stream;
    }

    private void SetThread(int tid, bool inPresent, long timestamp) {
      int slot = -1, oldest = 0;
      for (int i = 0; i < threads.Length; i++) {
        if (threads[i].ThreadId == tid) {
          slot = i;
          break;
        }
        if (threads[i].Timestamp < threads[oldest].Timestamp)
          oldest = i;
      }
      if (slot < 0) {
        if (!inPresent)
          return;
        slot = oldest;
      }
      threads[slot] = new ThreadState { ThreadId = tid, InD3d9Present = inPresent, Timestamp = timestamp };
    }

    private bool InD3d9Present(int tid) {
      for (int i = 0; i < threads.Length; i++)
        if (threads[i].ThreadId == tid)
          return threads[i].InD3d9Present;
      return false;
    }

    // ---- queries ------------------------------------------------------------------------

    /// <summary>The stream that stands for the process now: its busiest DXGI/D3D9 swap chain, else one kind of kernel event.</summary>
    private int Select(int pid, long now, out double rate) {
      int best = -1;
      bool bestApi = false;
      rate = 0;
      for (int i = 0; i < streams.Length; i++) {
        Stream? s = streams[i];
        if (s == null || !s.InUse || s.ProcessId != pid)
          continue;
        double r = Rate(s, now);
        if (r <= 0)
          continue;
        if (best < 0 || (s.Api && !bestApi) || (s.Api == bestApi && r > rate)) {
          best = i;
          bestApi = s.Api;
          rate = r;
        }
      }
      return best;
    }

    /// <summary>Frames per second over its last two seconds of frames; 0 when silent for three seconds.</summary>
    private double Rate(Stream s, long now) {
      if (!s.HasLast || s.Written == 0)
        return 0;
      double since = (now - s.LastTimestamp) / frequency;
      if (since > StaleSeconds)
        return 0;
      double windowMs = RecentSeconds * 1000;
      double total = 0;
      int frames = 0;
      long available = Math.Min(s.Written, RingSize);
      while (frames < available) {
        double ms = s.Ring[(s.Written - 1 - frames) % RingSize];
        if (total + ms > windowMs && frames > 0)
          break;
        total += ms;
        frames++;
      }
      return total <= 0 ? 0 : frames * 1000.0 / total;
    }

    /// <summary>The present rate of a process, frames per second; 0 when it does not present.</summary>
    public double PresentRate(int pid, long now) {
      lock (sync)
        return Select(pid, now, out double rate) >= 0 ? rate : 0;
    }

    /// <summary>The process presenting fastest right now and its rate, or (0, 0).</summary>
    public (int ProcessId, double Rate) Busiest(long now, int exceptProcessId) {
      lock (sync) {
        int pid = 0;
        double best = 0;
        foreach (Stream? s in streams) {
          if (s == null || !s.InUse || s.ProcessId == exceptProcessId)
            continue;
          double r = Rate(s, now);
          if (r > best) {
            best = r;
            pid = s.ProcessId;
          }
        }
        return (pid, best);
      }
    }

    /// <summary>
    /// Copies the most recent frame times of the process (oldest first) into
    /// <paramref name="destination"/> and returns how many.
    /// </summary>
    public int CopyRecent(int pid, long now, Span<float> destination) {
      lock (sync) {
        int slot = Select(pid, now, out _);
        if (slot < 0)
          return 0;
        Stream s = streams[slot]!;
        int count = (int)Math.Min(Math.Min(s.Written, RingSize), destination.Length);
        for (int i = 0; i < count; i++)
          destination[i] = s.Ring[(s.Written - count + i) % RingSize];
        return count;
      }
    }

    /// <summary>
    /// Copies the frames of the process written since <paramref name="cursor"/>
    /// (oldest first) and moves the cursor on. A new cursor, or a change of the
    /// stream that stands for the process, starts from now: nothing old is
    /// replayed.
    /// </summary>
    public int Drain(int pid, long now, ref Cursor cursor, Span<float> destination) {
      lock (sync) {
        int slot = Select(pid, now, out _);
        if (slot < 0)
          return 0;
        Stream s = streams[slot]!;
        if (!cursor.Valid || cursor.Slot != slot || cursor.Generation != s.Generation) {
          cursor = new Cursor { Slot = slot, Generation = s.Generation, Position = s.Written, Valid = true };
          return 0;
        }
        long from = Math.Max(cursor.Position, s.Written - RingSize);
        int count = (int)Math.Min(s.Written - from, destination.Length);
        for (int i = 0; i < count; i++)
          destination[i] = s.Ring[(from + i) % RingSize];
        cursor.Position = from + count;
        return count;
      }
    }

    public PresentModeInfo Mode(int pid, long now) {
      PresentModeInfo info = new PresentModeInfo { Model = -1, SyncInterval = -1 };
      lock (sync) {
        int slot = Select(pid, now, out _);
        if (slot >= 0) {
          Stream chosen = streams[slot]!;
          info.Source = chosen.Kind == PresentEventKind.D3d9PresentStart ? "D3D9"
            : chosen.Api ? "DXGI" : "Kernel";
          if (chosen.Api) {
            info.SyncInterval = chosen.SyncInterval;
            info.AllowTearing = (chosen.Flags & 0x200) != 0;
          }
        }
        long recent = now - (long)(StaleSeconds * frequency);
        foreach (Stream? s in streams) {
          if (s == null || !s.InUse || s.ProcessId != pid || s.Api || s.LastTimestamp < recent)
            continue;
          if (s.Kind == PresentEventKind.KernelFlip)
            info.ExclusiveFlip = true;
          if (s.Kind == PresentEventKind.KernelPresentHistory && s.Model >= 0)
            info.Model = s.Model;
        }
      }
      return info;
    }
  }
}
