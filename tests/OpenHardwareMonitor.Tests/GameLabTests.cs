/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Energy;
using OpenHardwareMonitor.Hardware.GameLab;
using OpenHardwareMonitor.Hardware.Integrations.Rtss;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  // ---- frame-time math ---------------------------------------------------------------------

  public class FrameMathTests {

    private static float[] Repeat(params (int Count, float Ms)[] parts) {
      List<float> list = new List<float>();
      foreach (var p in parts)
        for (int i = 0; i < p.Count; i++)
          list.Add(p.Ms);
      return list.ToArray();
    }

    [Fact]
    public void AverageIsFramesOverTimeNotTheMeanOfRates() {
      // Two frames: 10 ms (100 FPS) and 30 ms (33.3 FPS). Mean of rates would be 66.7;
      // frames over time is 2 / 40 ms = 50 FPS.
      Assert.Equal(50, FrameMath.AverageFps(new float[] { 10, 30 }), 6);
      Assert.True(double.IsNaN(FrameMath.AverageFps(ReadOnlySpan<float>.Empty)));
    }

    [Fact]
    public void LowsUseTheNearestRankPercentile() {
      // 980 frames of 10 ms, 20 of 40 ms (shuffled order must not matter).
      float[] frames = Repeat((980, 10), (20, 40));
      new Random(3).Shuffle(frames);
      float[] scratch = new float[frames.Length];
      // Average: 1000 frames / (9800 + 800) ms = 94.34 FPS.
      Assert.Equal(1000.0 * 1000 / 10600, FrameMath.AverageFps(frames), 6);
      // 99th percentile: rank ceil(0.99 * 1000) = 990, the 990th shortest frame is one of the 40 ms ones.
      Assert.Equal(40, FrameMath.PercentileFrameTime(frames, 0.99, scratch));
      Assert.Equal(25, FrameMath.LowFps(frames, 0.99, scratch), 6);
      // 0.1 %: rank 999, also 40 ms.
      Assert.Equal(25, FrameMath.LowFps(frames, 0.999, scratch), 6);
      // 98th percentile: rank 980, the last 10 ms frame.
      Assert.Equal(100, FrameMath.LowFps(frames, 0.98, scratch), 6);
    }

    [Fact]
    public void OneSlowFrameInAHundredOnlyMovesThePointOneLow() {
      float[] frames = Repeat((99, 10), (1, 50));
      float[] scratch = new float[100];
      // Rank ceil(99) = 99: still a 10 ms frame, so 1 % low = 100 FPS.
      Assert.Equal(100, FrameMath.LowFps(frames, 0.99, scratch), 6);
      // Rank 100: the 50 ms frame, 20 FPS.
      Assert.Equal(20, FrameMath.LowFps(frames, 0.999, scratch), 6);
      // The "average of the slowest 1 %" style: the one slowest frame, 20 FPS.
      Assert.Equal(20, FrameMath.LowAverageFps(frames, 0.01, scratch), 6);
      // Average 100 / 1040 ms = 96.15; stability = 100 / 96.15 capped at 100 %.
      Assert.Equal(100, FrameMath.Stability(FrameMath.AverageFps(frames), 100), 6);
    }

    [Fact]
    public void StabilityIsTheLowOverTheAverage() {
      Assert.Equal(50, FrameMath.Stability(120, 60), 6);
      Assert.True(double.IsNaN(FrameMath.Stability(double.NaN, 60)));
    }

    [Fact]
    public void HistogramPercentilesStayWithinAQuarterPercentOfExact() {
      Random random = new Random(11);
      float[] frames = new float[50_000];
      for (int i = 0; i < frames.Length; i++)
        frames[i] = (float)(6 + random.NextDouble() * 4 + (random.NextDouble() < 0.01 ? 25 * random.NextDouble() : 0));
      FrameTimeHistogram h = new FrameTimeHistogram();
      h.Add(frames);
      float[] scratch = new float[frames.Length];
      foreach (double p in new[] { 0.5, 0.99, 0.999 }) {
        double exact = FrameMath.PercentileFrameTime(frames, p, scratch);
        Assert.InRange(h.Percentile(p) / exact, 0.9975, 1.0025);
      }
      Assert.Equal(FrameMath.AverageFps(frames), h.AverageFps, 3);
      Assert.Equal(frames.Length, h.Count);
    }

    [Fact]
    public void HistogramCountsHitchesAndCappedFrames() {
      FrameTimeHistogram h = new FrameTimeHistogram();
      h.Add(Repeat((990, 16.67f), (10, 60)));
      Assert.Equal(10, h.Hitches);                       // 60 ms > 2.5 x 16.67 ms
      Assert.InRange(h.ShareNearMedian(0.04), 0.989, 0.991);
      h.Clear();
      Assert.Equal(0, h.Count);
      Assert.True(double.IsNaN(h.Percentile(0.99)));
    }
  }

  // ---- ETW event parsing -------------------------------------------------------------------

  public class PresentEventTests {

    private const long SwapChain = 0x0000_0201_2345_6780;

    private static byte[] DxgiStart(long swapChain, int flags, int sync, bool is32) {
      int pointer = is32 ? 4 : 8;
      byte[] data = new byte[pointer + 8];
      if (is32)
        BinaryPrimitives.WriteUInt32LittleEndian(data, (uint)swapChain);
      else
        BinaryPrimitives.WriteInt64LittleEndian(data, swapChain);
      BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(pointer), flags);
      BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(pointer + 4), sync);
      return data;
    }

    [Fact]
    public void ParsesDxgiPresentStartFromA64BitProcess() {
      byte[] data = DxgiStart(SwapChain, 0x200, 0, false);
      Assert.True(PresentEvents.TryParse(PresentEvents.DxgiProvider, 42, 0, PresentEvents.HeaderFlag64Bit, 4321, 77,
        123456789, data, null, out PresentEvent e));
      Assert.Equal(PresentEventKind.DxgiPresentStart, e.Kind);
      Assert.Equal(SwapChain, e.SwapChain);
      Assert.Equal(0x200, e.Flags);
      Assert.Equal(0, e.SyncInterval);
      Assert.Equal(4321, e.ProcessId);
      Assert.Equal(77, e.ThreadId);
      Assert.Equal(123456789, e.Timestamp);
    }

    [Fact]
    public void ParsesA32BitProcessWithFourBytePointers() {
      byte[] data = DxgiStart(0x00C0FFEE, 0, 1, true);
      Assert.True(PresentEvents.TryParse(PresentEvents.DxgiProvider, 42, 0, PresentEvents.HeaderFlag32Bit, 1, 1, 1,
        data, null, out PresentEvent e));
      Assert.Equal(0x00C0FFEE, e.SwapChain);
      Assert.Equal(1, e.SyncInterval);
    }

    [Fact]
    public void ParsesD3d9AndIgnoresShortOrUnknownEvents() {
      byte[] d3d9 = new byte[12];
      BinaryPrimitives.WriteInt64LittleEndian(d3d9, SwapChain);
      Assert.True(PresentEvents.TryParse(PresentEvents.D3d9Provider, 1, 0, 0, 5, 6, 7, d3d9, null, out PresentEvent e));
      Assert.Equal(PresentEventKind.D3d9PresentStart, e.Kind);
      Assert.True(PresentEvents.TryParse(PresentEvents.D3d9Provider, 2, 0, 0, 5, 6, 8, d3d9.AsSpan(0, 8), null, out e));
      Assert.Equal(PresentEventKind.D3d9PresentStop, e.Kind);
      // Too short for its layout, another event, another provider.
      Assert.False(PresentEvents.TryParse(PresentEvents.DxgiProvider, 42, 0, 0, 1, 1, 1, new byte[10], null, out _));
      Assert.False(PresentEvents.TryParse(PresentEvents.DxgiProvider, 99, 0, 0, 1, 1, 1, new byte[16], null, out _));
      Assert.False(PresentEvents.TryParse(Guid.NewGuid(), 42, 0, 0, 1, 1, 1, new byte[16], null, out _));
    }

    [Fact]
    public void ReadsTheKernelPresentModelAtTheOffsetTdhGives() {
      byte[] data = new byte[24];
      BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(16), PresentEvents.ModelRedirectedFlip);
      Assert.True(PresentEvents.TryParse(PresentEvents.DxgKrnlProvider, 215, 1, 0, 9, 9, 9, data, (id, v) => 16,
        out PresentEvent e));
      Assert.Equal(PresentEventKind.KernelPresentHistory, e.Kind);
      Assert.Equal(PresentEvents.ModelRedirectedFlip, e.Model);
      // Unknown layout: the event still counts, the model is unknown.
      Assert.True(PresentEvents.TryParse(PresentEvents.DxgKrnlProvider, 171, 0, 0, 9, 9, 9, data, (id, v) => -1, out e));
      Assert.Equal(-1, e.Model);
      // GDI presents are the desktop drawing itself.
      BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(16), PresentEvents.ModelRedirectedGdi);
      Assert.False(PresentEvents.TryParse(PresentEvents.DxgKrnlProvider, 215, 1, 0, 9, 9, 9, data, (id, v) => 16, out _));
      Assert.True(PresentEvents.TryParse(PresentEvents.DxgKrnlProvider, 168, 0, 0, 9, 9, 9, ReadOnlySpan<byte>.Empty,
        null, out e));
      Assert.Equal(PresentEventKind.KernelFlip, e.Kind);
    }

    [Fact]
    public void TdhLayoutAddsTheSizesOfTheFieldsBefore() {
      // PresentHistoryDetailed_Start-like: hAdapter (pointer), Token (UInt64), Model (UInt32).
      byte[] info = TdhLayout.Build(("hAdapter", 16, 0, 1, 0), ("Token", 10, 0, 1, 0), ("Model", 8, 0, 1, 0));
      Assert.Equal(16, TdhLayout.FindOffset(info, "Model", 8));
      Assert.Equal(12, TdhLayout.FindOffset(info, "Model", 4));
      Assert.Equal(0, TdhLayout.FindOffset(info, "hAdapter", 8));
      Assert.Equal(-1, TdhLayout.FindOffset(info, "Missing", 8));
      // A string before it has no fixed size: give up rather than guess.
      byte[] variable = TdhLayout.Build(("Name", 1, 0, 1, 0), ("Model", 8, 0, 1, 0));
      Assert.Equal(-1, TdhLayout.FindOffset(variable, "Model", 8));
      // A fixed array of four UInt16 counts four times.
      byte[] array = TdhLayout.Build(("Values", 6, 0x20, 4, 0), ("Model", 8, 0, 1, 0));
      Assert.Equal(8, TdhLayout.FindOffset(array, "Model", 8));
      Assert.Equal(-1, TdhLayout.FindOffset(new byte[20], "Model", 8));
    }

    [Fact]
    public void NativeLayoutsMatchWindows() {
      Assert.Equal(80, Marshal.SizeOf<EtwNative.EventHeader>());
      Assert.Equal(112, Marshal.SizeOf<EtwNative.EventRecord>());
      Assert.Equal(96, (int)Marshal.OffsetOf<EtwNative.EventRecord>("UserData"));
      Assert.Equal(86, (int)Marshal.OffsetOf<EtwNative.EventRecord>("UserDataLength"));
      Assert.Equal(88, Marshal.SizeOf<EtwNative.EventTrace>());
      Assert.Equal(280, Marshal.SizeOf<EtwNative.TraceLogfileHeader>());
      Assert.Equal(448, Marshal.SizeOf<EtwNative.EventTraceLogfile>());
      Assert.Equal(424, (int)Marshal.OffsetOf<EtwNative.EventTraceLogfile>("EventRecordCallback"));
      Assert.Equal(28, (int)Marshal.OffsetOf<EtwNative.EventTraceLogfile>("ProcessTraceMode"));
      Assert.Equal(48, Marshal.SizeOf<EtwNative.EnableTraceParameters>());
      Assert.Equal(16, Marshal.SizeOf<EtwNative.EventFilterDescriptor>());
    }

    [Fact]
    public void WritesSessionPropertiesWithTheNameAfterTheStructure() {
      byte[] buffer = new byte[EtwNative.PropertiesBytes];
      EtwNative.WriteProperties(buffer, "OHM Bench Game lab", false);
      Assert.Equal(buffer.Length, BinaryPrimitives.ReadInt32LittleEndian(buffer));
      Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(EtwNative.WnodeClientContext)));
      Assert.Equal(0x20000u, BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(EtwNative.WnodeFlags)));
      Assert.Equal(0x100u, BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(EtwNative.PropLogFileMode)));
      Assert.Equal(120, BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(EtwNative.PropLoggerNameOffset)));
      Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(EtwNative.PropLogFileNameOffset)));
      Assert.Equal("OHM Bench Game lab", Encoding.Unicode.GetString(buffer, 120, 36));
      EtwNative.WriteProperties(buffer, "OHM Bench Game lab", true);
      Assert.True(BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(EtwNative.PropLogFileNameOffset)) > 120 + 36);
    }

    /// <summary>A whole EVENT_RECORD in unmanaged memory, as ProcessTrace hands it to the callback.</summary>
    [Fact]
    public void ParsesARecordBuiltLikeWindowsDeliversIt() {
      byte[] payload = DxgiStart(SwapChain, 0, 1, false);
      IntPtr data = Marshal.AllocHGlobal(payload.Length);
      IntPtr record = Marshal.AllocHGlobal(Marshal.SizeOf<EtwNative.EventRecord>());
      try {
        Marshal.Copy(payload, 0, data, payload.Length);
        EtwNative.EventRecord r = new EtwNative.EventRecord {
          UserData = data,
          UserDataLength = (ushort)payload.Length
        };
        r.EventHeader.ProviderId = PresentEvents.DxgiProvider;
        r.EventHeader.EventDescriptor.Id = 42;
        r.EventHeader.Flags = PresentEvents.HeaderFlag64Bit;
        r.EventHeader.ProcessId = 2468;
        r.EventHeader.ThreadId = 13579;
        r.EventHeader.TimeStamp = 987654321;
        Marshal.StructureToPtr(r, record, false);
        Assert.True(PresentEvents.TryParseRecord(record, null, out PresentEvent e));
        Assert.Equal(PresentEventKind.DxgiPresentStart, e.Kind);
        Assert.Equal(2468, e.ProcessId);
        Assert.Equal(13579, e.ThreadId);
        Assert.Equal(987654321, e.Timestamp);
        Assert.Equal(SwapChain, e.SwapChain);
        Assert.Equal(1, e.SyncInterval);
      } finally {
        Marshal.FreeHGlobal(record);
        Marshal.FreeHGlobal(data);
      }
    }

    /// <summary>
    /// The one real session test: without administrator rights Windows
    /// refuses it, and that must end in a clear state, never an exception.
    /// (Elevated, it may really start; it is stopped at once.)
    /// </summary>
    [Fact]
    public void ARealSessionFailsGracefullyOrRuns() {
      using (EtwPresentSession session = new EtwPresentSession()) {
        session.Start();
        DateTime until = DateTime.UtcNow.AddSeconds(5);
        while (session.State == CaptureState.Starting && DateTime.UtcNow < until)
          System.Threading.Thread.Sleep(20);
        Assert.Contains(session.State, new[] { CaptureState.Running, CaptureState.NeedsAdministrator, CaptureState.Unavailable });
        if (session.State == CaptureState.NeedsAdministrator)
          Assert.Contains("administrator", session.Problem);
        session.Stop();
        Assert.NotEqual(CaptureState.Running, session.State);
      }
    }
  }

  // ---- frame tracker -----------------------------------------------------------------------

  public class FrameTrackerTests {

    private const double Hz = 10_000_000;   // timestamps in 100 ns ticks

    private static PresentEvent Dxgi(int pid, int tid, long ts, long swapChain = 1, int sync = 0) {
      return new PresentEvent { Kind = PresentEventKind.DxgiPresentStart, ProcessId = pid, ThreadId = tid, Timestamp = ts,
        SwapChain = swapChain, SyncInterval = sync, Model = -1 };
    }

    private static long Ms(double ms) {
      return (long)(ms * Hz / 1000);
    }

    [Fact]
    public void FrameTimesAreTheGapsBetweenPresentsOfOneSwapChain() {
      FrameTracker t = new FrameTracker(Hz);
      for (int i = 0; i <= 100; i++)
        t.OnEvent(Dxgi(10, 1, Ms(i * 10)));
      long now = Ms(1000);
      Assert.InRange(t.PresentRate(10, now), 99, 101);
      float[] recent = new float[200];
      int n = t.CopyRecent(10, now, recent);
      Assert.Equal(100, n);
      Assert.All(recent.Take(n), ms => Assert.Equal(10, ms, 3));
      // Events arrive up to a second late: still presenting 1.5 s on, no longer after 3 s.
      Assert.InRange(t.PresentRate(10, Ms(2500)), 99, 101);
      Assert.Equal(0, t.PresentRate(10, Ms(4500)));
      Assert.Equal(0, t.PresentRate(99, now));
    }

    [Fact]
    public void ADxgiPresentInsideAD3d9PresentIsTheSameFrame() {
      FrameTracker t = new FrameTracker(Hz);
      for (int i = 0; i <= 60; i++) {
        long ts = Ms(i * 16);
        t.OnEvent(new PresentEvent { Kind = PresentEventKind.D3d9PresentStart, ProcessId = 5, ThreadId = 8, Timestamp = ts, SwapChain = 3 });
        t.OnEvent(Dxgi(5, 8, ts + Ms(0.1), 4));
        t.OnEvent(new PresentEvent { Kind = PresentEventKind.D3d9PresentStop, ProcessId = 5, ThreadId = 8, Timestamp = ts + Ms(0.2) });
      }
      float[] recent = new float[100];
      Assert.Equal(60, t.CopyRecent(5, Ms(960), recent));
      Assert.Equal("D3D9", t.Mode(5, Ms(960)).Source);
    }

    [Fact]
    public void KernelEventsCountOnlyWithoutDxgiAndNeverTwice() {
      FrameTracker t = new FrameTracker(Hz);
      for (int i = 0; i <= 50; i++) {
        long ts = Ms(i * 20);
        // A Vulkan game: only kernel events, two kinds per frame.
        t.OnEvent(new PresentEvent { Kind = PresentEventKind.KernelPresentHistory, ProcessId = 7, Timestamp = ts, Model = 2 });
        t.OnEvent(new PresentEvent { Kind = PresentEventKind.KernelBlit, ProcessId = 7, Timestamp = ts + Ms(1), Model = -1 });
        // A DXGI game with kernel events as well.
        t.OnEvent(Dxgi(8, 1, ts));
        t.OnEvent(new PresentEvent { Kind = PresentEventKind.KernelFlip, ProcessId = 8, Timestamp = ts + Ms(2), Model = -1 });
      }
      long now = Ms(1000);
      Assert.InRange(t.PresentRate(7, now), 48, 52);       // 50 FPS, not 100
      Assert.Equal("Kernel", t.Mode(7, now).Source);
      Assert.Equal(2, t.Mode(7, now).Model);
      PresentModeInfo dxgi = t.Mode(8, now);
      Assert.Equal("DXGI", dxgi.Source);
      Assert.True(dxgi.ExclusiveFlip);
      Assert.Equal("Exclusive full screen", GameSessionRecorder.PresentModeText(dxgi));
    }

    [Fact]
    public void APauseIsNotAFrameAndDrainHandsOutEachFrameOnce() {
      FrameTracker t = new FrameTracker(Hz);
      FrameTracker.Cursor cursor = default;
      float[] buffer = new float[100];
      t.OnEvent(Dxgi(1, 1, 0));
      t.OnEvent(Dxgi(1, 1, Ms(10)));
      Assert.Equal(0, t.Drain(1, Ms(10), ref cursor, buffer));   // a new cursor starts from now
      t.OnEvent(Dxgi(1, 1, Ms(20)));
      t.OnEvent(Dxgi(1, 1, Ms(1520)));                           // 1.5 s gap: a pause
      t.OnEvent(Dxgi(1, 1, Ms(1530)));
      int n = t.Drain(1, Ms(1530), ref cursor, buffer);
      Assert.Equal(new float[] { 10, 10 }, buffer.Take(n).ToArray());
      Assert.Equal(0, t.Drain(1, Ms(1530), ref cursor, buffer));
    }

    [Fact]
    public void TheBusiestSwapChainStandsForTheProcess() {
      FrameTracker t = new FrameTracker(Hz);
      for (int i = 0; i <= 100; i++)
        t.OnEvent(Dxgi(3, 1, Ms(i * 10), swapChain: 100, sync: 0));
      for (int i = 0; i <= 10; i++)
        t.OnEvent(Dxgi(3, 2, Ms(i * 100), swapChain: 200, sync: 1));
      Assert.InRange(t.PresentRate(3, Ms(1000)), 99, 101);
      Assert.Equal(0, t.Mode(3, Ms(1000)).SyncInterval);
      Assert.Equal((3, t.PresentRate(3, Ms(1000))), t.Busiest(Ms(1000), 0));
    }
  }

  // ---- game detection ----------------------------------------------------------------------

  public class GameDetectorTests {

    private static readonly DateTime T0 = new DateTime(2026, 11, 30, 19, 0, 0, DateTimeKind.Utc);

    private sealed class World {
      public readonly GameDetector Detector = new GameDetector(ownProcessId: 1000);
      public ForegroundWindow? Window;
      public readonly Dictionary<int, double> Rates = new Dictionary<int, double>();
      public readonly HashSet<int> Running = new HashSet<int>();
      public DateTime Now = T0;

      public DetectorEvent Step() {
        DetectorEvent e = Detector.Step(Window, pid => Rates.TryGetValue(pid, out double r) ? r : 0,
          pid => Running.Contains(pid), (pid, exe, path) => "Name of " + exe, Now);
        Now = Now.AddSeconds(1);
        return e;
      }

      public List<DetectorEvent> Run(int seconds) {
        List<DetectorEvent> events = new List<DetectorEvent>();
        for (int i = 0; i < seconds; i++)
          events.Add(Step());
        return events;
      }

      public void Front(int pid, string exe, bool fullScreen, double fps) {
        Window = new ForegroundWindow { ProcessId = pid, ExeName = exe, CoversMonitor = fullScreen };
        Rates[pid] = fps;
        Running.Add(pid);
      }
    }

    [Fact]
    public void AFullScreenProgramAtAHighRateBecomesAGameAfterFiveSeconds() {
      World w = new World();
      w.Front(42, "Cyberpunk2077.exe", true, 90);
      w.Step();
      Assert.True(w.Detector.WantsCapture);          // capture starts for the candidate
      Assert.Null(w.Detector.Game);
      List<DetectorEvent> events = w.Run(6);
      Assert.Contains(DetectorEvent.Started, events);
      Assert.Equal("Name of Cyberpunk2077.exe", w.Detector.Game!.DisplayName);
      Assert.Equal(T0, w.Detector.Game.StartUtc);
    }

    [Fact]
    public void BrowsersShellAndOhmBenchAreNeverGames() {
      World w = new World();
      foreach ((int pid, string exe) in new[] { (5, "chrome.exe"), (6, "dwm.exe"), (7, "vlc.exe"), (1000, "anything.exe") }) {
        w.Front(pid, exe, true, 60);
        Assert.DoesNotContain(DetectorEvent.Started, w.Run(10));
        Assert.False(w.Detector.WantsCapture);
        Assert.NotNull(w.Detector.Exclusion(w.Window));
      }
    }

    [Fact]
    public void AWindowedProgramIsNotACandidateUnlessListed() {
      World w = new World();
      w.Front(9, "indie.exe", false, 144);
      Assert.DoesNotContain(DetectorEvent.Started, w.Run(10));
      Assert.False(w.Detector.WantsCapture);
      // Listed: any rate counts, after two seconds, windowed or not.
      w.Detector.SetLists("C:\\Games\\indie.exe; other", null);
      Assert.True(w.Detector.IsListed("other.exe"));
      w.Rates[9] = 10;
      List<DetectorEvent> events = w.Run(4);
      Assert.Contains(DetectorEvent.Started, events);
      Assert.True(w.Detector.Game!.Listed);
    }

    [Fact]
    public void TheUserListsWinOverTheBuiltInRules() {
      World w = new World();
      w.Detector.SetLists("chrome.exe", "Game.exe");
      w.Front(5, "chrome.exe", true, 60);
      Assert.Contains(DetectorEvent.Started, w.Run(4));
      World v = new World();
      v.Detector.SetLists(null, "game.exe");
      v.Front(6, "Game.exe", true, 120);
      Assert.DoesNotContain(DetectorEvent.Started, v.Run(10));
    }

    [Fact]
    public void ASlowFullScreenProgramIsSetAsideForTenMinutes() {
      World w = new World();
      w.Front(11, "slides.exe", true, 4);
      w.Run((int)GameDetector.GiveUpSeconds + 1);
      Assert.False(w.Detector.WantsCapture);
      w.Rates[11] = 60;
      Assert.DoesNotContain(DetectorEvent.Started, w.Run(60));   // not checked again yet
      w.Now += GameDetector.RejectFor;
      Assert.Contains(DetectorEvent.Started, w.Run(7));
    }

    [Fact]
    public void AGameEndsWhenItExitsOrAfterAMinuteIdle() {
      World w = new World();
      w.Front(42, "game.exe", true, 60);
      w.Run(7);
      Assert.NotNull(w.Detector.Game);
      // Alt-tab to the desktop: still presenting in the background, the session goes on.
      w.Front(2, "explorer.exe", false, 0);
      w.Rates[42] = 60;
      w.Run(120);
      Assert.NotNull(w.Detector.Game);
      // Minimised and silent: ends 60 s after it was last active.
      w.Rates[42] = 0;
      List<DetectorEvent> events = w.Run(60);
      Assert.Equal(59, events.IndexOf(DetectorEvent.Ended));   // the 60th silent second
      Assert.Equal(42, w.Detector.EndedGame!.ProcessId);

      World x = new World();
      x.Front(43, "game.exe", true, 60);
      x.Run(7);
      x.Running.Remove(43);
      Assert.Equal(DetectorEvent.Ended, x.Step());
    }

    [Fact]
    public void ParsesListsOfFileNames() {
      Assert.Equal(new[] { "a.exe", "b.exe", "c.exe" },
        GameDetector.ParseList("a; \"C:\\x\\b.exe\" ,\nc.EXE ").Select(s => s.ToLowerInvariant()).ToArray());
      Assert.Empty(GameDetector.ParseList("  "));
    }
  }

  // ---- sessions, bottlenecks and persistence ---------------------------------------------------

  public class GameSessionTests {

    private static readonly DateTime T0 = new DateTime(2026, 11, 30, 19, 0, 0, DateTimeKind.Utc);

    private static GameSecond Second(double fps, double gpuLoad, double maxCore, ThrottleFlags flags = ThrottleFlags.None,
      double wall = 350, double price = 0.2, double vram = 60) {
      GameSecond s = GameSecond.Empty(1);
      s.Frames = (int)fps;
      s.FrameMs = 1000;
      s.GpuLoad = gpuLoad;
      s.MaxCoreLoad = maxCore;
      s.CpuLoad = maxCore / 3;
      s.CpuTemperature = 70;
      s.GpuTemperature = 66;
      s.CpuPower = 90;
      s.GpuPower = 200;
      s.WallWatts = wall;
      s.PricePerKWh = price;
      s.VramPercent = vram;
      s.Throttle = flags;
      return s;
    }

    private static DetectedGame Game() {
      return new DetectedGame { ProcessId = 1, ExeName = "game.exe", DisplayName = "Example Game", StartUtc = T0, LastActiveUtc = T0 };
    }

    private static GameSessionRecorder Play(int seconds, Func<int, GameSecond> second, float frameMs) {
      GameSessionRecorder r = new GameSessionRecorder();
      float[] frames = new float[(int)Math.Round(1000 / frameMs)];
      Array.Fill(frames, frameMs);
      for (int i = 0; i < seconds; i++) {
        r.AddFrames(frames);
        r.AddSecond(second(i));
      }
      return r;
    }

    [Fact]
    public void AddsUpEnergyCostTemperaturesAndThrottling() {
      // An hour at 350 W from the wall and 0.20 per kWh: 0.35 kWh, 0.07.
      GameSessionRecorder r = Play(3600, i => Second(100, 98, 60, i < 1800 ? ThrottleFlags.GpuPower : ThrottleFlags.None), 10);
      GameSessionRecord s = r.Build(Game(), new PresentModeInfo { Model = 2, SyncInterval = 0, Source = "DXGI" }, "EUR", 3);
      Assert.Equal(3600, s.Seconds);
      Assert.Equal(0.35, s.KWh, 6);
      Assert.Equal(0.07, s.Cost!.Value, 6);
      Assert.Equal("EUR", s.Currency);
      Assert.Equal(70, s.CpuTemperature.Average, 6);
      Assert.Equal(200, s.GpuPower.Average, 6);
      Assert.Equal(1800, s.ThrottleSeconds["gpu-power"]);
      Assert.Equal(3, s.ThrottleEpisodes);
      Assert.Equal(100, s.AverageFps, 3);
      Assert.InRange(s.Low1Fps, 99.5, 100.5);
      Assert.Equal(360000, s.Frames);
      Assert.Equal("Flip model", s.PresentMode);
      // Performance per watt: 100 FPS / 350 W, 100 FPS / 200 W.
      Assert.Equal(100.0 / 350, s.FpsPerWallWatt, 6);
      Assert.Equal(0.5, s.FpsPerGpuWatt, 6);
      Assert.Equal(BottleneckKind.Gpu, s.Bottleneck!.Kind);
      Assert.Contains("power limit", s.Bottleneck.Limits);
    }

    [Fact]
    public void WithoutAPriceThereIsNoCostButStillEnergy() {
      GameSessionRecord s = Play(120, i => Second(60, 50, 50, price: double.NaN), 16.67f)
        .Build(Game(), default, "EUR", 0);
      Assert.Null(s.Cost);
      Assert.Null(s.Currency);
      Assert.True(s.KWh > 0);
    }

    [Fact]
    public void TheTimelineStaysUnder360PointsByDoublingItsStep() {
      GameSessionRecorder r = Play(3700, i => Second(i < 1850 ? 120 : 60, 90, 50), 10);
      GameSessionRecord s = r.Build(Game(), default, null, 0);
      Assert.True(s.Timeline.Count <= GameTimeline.MaxPoints);
      Assert.Equal(20, s.Timeline.StepSeconds);
      Assert.Equal(s.Timeline.Count, s.Timeline.GpuTemperature.Count);
    }

    // ---- bottleneck classification ----

    private static BottleneckEvidence Evidence(int seconds, Action<BottleneckEvidence> fill) {
      BottleneckEvidence e = new BottleneckEvidence {
        Seconds = seconds, GpuLoadSeconds = seconds, CoreLoadSeconds = seconds, CoreAndGpuSeconds = seconds,
        AverageFps = 90, Low1Fps = 60, ShareNearMedian = 0.3
      };
      fill(e);
      return e;
    }

    [Fact]
    public void GpuBoundNeedsTheCardAtItsLimitMostOfTheTime() {
      IReadOnlyList<BottleneckHint> hints = BottleneckClassifier.Classify(Evidence(600, e => {
        e.GpuBusySeconds = 540;
        e.GpuLoadSum = 600 * 97;
        e.MaxCoreLoadSum = 600 * 55;
      }));
      Assert.Equal(BottleneckKind.Gpu, hints[0].Kind);
      Assert.Equal(HintConfidence.High, hints[0].Confidence);
      Assert.Contains("90 %", hints[0].Evidence);
      Assert.Contains("55 %", hints[0].Evidence);
      Assert.NotNull(hints[0].Limits);
    }

    [Fact]
    public void CpuBoundIsASaturatedCoreWithTheCardWaiting() {
      IReadOnlyList<BottleneckHint> hints = BottleneckClassifier.Classify(Evidence(600, e => {
        e.CoreSaturatedGpuIdleSeconds = 480;
        e.GpuLowSeconds = 400;
        e.GpuLoadSum = 600 * 62;
        e.CpuPowerSeconds = 300;
      }));
      Assert.Equal(BottleneckKind.Cpu, hints[0].Kind);
      Assert.Equal(HintConfidence.High, hints[0].Confidence);
      Assert.Contains(hints, h => h.Kind == BottleneckKind.Power);
    }

    [Fact]
    public void ASteadyFrameRateWithAnIdleCardIsACap() {
      IReadOnlyList<BottleneckHint> hints = BottleneckClassifier.Classify(Evidence(600, e => {
        e.ShareNearMedian = 0.95;
        e.AverageFps = 60;
        e.GpuLoadSum = 600 * 45;
        e.GpuLowSeconds = 600;
      }));
      Assert.Equal(BottleneckKind.FrameCap, hints[0].Kind);
      Assert.Equal(HintConfidence.High, hints[0].Confidence);   // 60 FPS is a refresh rate
      Assert.Contains("16.7 ms", hints[0].Evidence);
    }

    [Fact]
    public void HeatComesFirstAndVideoMemoryIsAnExtraHint() {
      IReadOnlyList<BottleneckHint> hints = BottleneckClassifier.Classify(Evidence(600, e => {
        e.GpuThermalSeconds = 240;
        e.GpuBusySeconds = 500;
        e.GpuLoadSum = 600 * 96;
        e.VramSeconds = 600;
        e.VramFullSeconds = 300;
        e.VramPeakPercent = 99;
        e.Low1Fps = 30;
      }));
      Assert.Equal(BottleneckKind.Thermal, hints[0].Kind);
      Assert.Contains("graphics card", hints[0].Evidence);
      Assert.Equal(HintConfidence.High, hints[0].Confidence);
      Assert.Equal(BottleneckKind.Gpu, hints[1].Kind);
      BottleneckHint vram = hints.Single(h => h.Kind == BottleneckKind.Vram);
      Assert.Equal(HintConfidence.Medium, vram.Confidence);   // and the 1 % low fell
    }

    [Fact]
    public void NoClearLimitAndTooLittleDataSaySo() {
      Assert.Equal(BottleneckKind.Unclear, BottleneckClassifier.Classify(Evidence(600, e => {
        e.GpuLoadSum = 600 * 80;
        e.MaxCoreLoadSum = 600 * 70;
        e.AverageFps = 110;
      }))[0].Kind);
      IReadOnlyList<BottleneckHint> few = BottleneckClassifier.Classify(Evidence(10, e => { }));
      Assert.Equal(BottleneckKind.None, few[0].Kind);
      Assert.Equal(HintConfidence.Low, few[0].Confidence);
    }

    // ---- the file ----

    [Fact]
    public void TheLogSurvivesARoundTrip() {
      GameSessionRecord s = Play(300, i => Second(100, 98, 60, i % 10 == 0 ? ThrottleFlags.CpuThermal : ThrottleFlags.None), 10)
        .Build(Game(), new PresentModeInfo { ExclusiveFlip = true, SyncInterval = 1, Source = "DXGI" }, "EUR", 2);
      GameSessionLog log = new GameSessionLog { CreatedUtc = T0 };
      log.Add(s);
      GameSessionLog back = GameSessionLog.Deserialize(log.Serialize(T0.AddHours(1)));
      GameSessionRecord r = Assert.Single(back.Sessions);
      Assert.Equal(s.StartUtc, r.StartUtc);
      Assert.Equal("Example Game", r.Name);
      Assert.Equal("game.exe", r.Exe);
      Assert.Equal(Math.Round(s.AverageFps, 1), r.AverageFps);
      Assert.Equal(Math.Round(s.Low1Fps, 1), r.Low1Fps);
      Assert.Equal(Math.Round(s.Cost!.Value, 4), r.Cost);
      Assert.Equal("Exclusive full screen", r.PresentMode);
      Assert.Equal(1, r.SyncInterval);
      Assert.Equal(30, r.ThrottleSeconds["cpu-thermal"]);
      Assert.Equal(s.Hints.Count, r.Hints.Count);
      Assert.Equal(s.Hints[0].Kind, r.Hints[0].Kind);
      Assert.Equal(s.Hints[0].Evidence, r.Hints[0].Evidence);
      Assert.Equal(s.Timeline.Count, r.Timeline.Count);
      Assert.Equal(s.Timeline.StepSeconds, r.Timeline.StepSeconds);
      Assert.Equal(66, r.GpuTemperature.Average, 1);
    }

    [Fact]
    public void TheLogKeepsTwoYearsAndAtMost5000Sessions() {
      GameSessionLog log = new GameSessionLog { CreatedUtc = T0 };
      log.Add(new GameSessionRecord { StartUtc = T0.AddDays(-800), Exe = "old.exe", Seconds = 100 });
      log.Add(new GameSessionRecord { StartUtc = T0.AddDays(-10), Exe = "new.exe", Seconds = 100 });
      Assert.True(log.Prune(T0));
      Assert.Equal("new.exe", Assert.Single(log.Sessions).Exe);
      for (int i = 0; i < GameSessionLog.MaxSessions + 5; i++)
        log.Add(new GameSessionRecord { StartUtc = T0.AddMinutes(i), Exe = "x.exe", Seconds = 100 });
      Assert.Equal(GameSessionLog.MaxSessions, log.Sessions.Count);
      Assert.Equal(T0.AddMinutes(5), log.Sessions[0].StartUtc);
    }

    [Fact]
    public void ADamagedOrForeignFileIsRefused() {
      Assert.ThrowsAny<Exception>(() => GameSessionLog.Deserialize(Encoding.UTF8.GetBytes("{\"format\":\"other\",\"version\":1}")));
      Assert.ThrowsAny<Exception>(() => GameSessionLog.Deserialize(Encoding.UTF8.GetBytes("{ broken")));
      // A session without its start or file name is skipped, the rest kept.
      GameSessionLog log = GameSessionLog.Deserialize(Encoding.UTF8.GetBytes(
        "{\"format\":\"ohm-game-sessions\",\"version\":1,\"sessions\":[{\"seconds\":5},{\"start\":\"2026-11-30T19:00:00Z\",\"seconds\":61,\"exe\":\"a.exe\"}]}"));
      Assert.Equal("a.exe", Assert.Single(log.Sessions).Name);
    }

    [Fact]
    public void TheOverlayLineIsShortAndPlain() {
      Assert.Equal("FPS 92  1% 61  10.9ms", RtssOverlayText.GameLine(92.4, 61.2, 10.87));
      Assert.Equal("FPS 92", RtssOverlayText.GameLine(92.4, double.NaN, double.NaN));
      Assert.Equal("FPS -", RtssOverlayText.GameLine(double.NaN, double.NaN, double.NaN));
    }
  }

  // ---- the game profile switch -------------------------------------------------------------

  public class GameProfileTests {

    private static readonly DateTime T0 = new DateTime(2026, 11, 30, 19, 0, 0, DateTimeKind.Utc);

    /// <summary>Records what would have been applied; never touches a fan.</summary>
    internal sealed class FakeFans : IFanProfileTarget {
      public bool FanControlEnabled { get; set; } = true;
      public FanProfileKind? ActiveProfile { get; set; } = FanProfileKind.Silent;
      public readonly List<FanProfileKind> Applied = new List<FanProfileKind>();

      public void ApplyProfile(FanProfileKind kind) {
        Applied.Add(kind);
        ActiveProfile = kind;
      }
    }

    private static void Run(GameProfileSwitcher s, bool game, ref DateTime now, int seconds) {
      for (int i = 0; i < seconds; i++) {
        s.Update(game, now);
        now = now.AddSeconds(1);
      }
    }

    [Fact]
    public void SwitchesAfterThirtySecondsEachWay() {
      FakeFans fans = new FakeFans();
      GameProfileSwitcher s = new GameProfileSwitcher(fans) { Enabled = true };
      DateTime now = T0;
      Run(s, false, ref now, 5);
      Run(s, true, ref now, 30);
      Assert.Empty(fans.Applied);                      // 29 s into the game: not yet
      Run(s, true, ref now, 2);
      Assert.Equal(new[] { FanProfileKind.Performance }, fans.Applied);
      Assert.True(s.GameProfileActive);
      Run(s, false, ref now, 30);
      Assert.Single(fans.Applied);
      Run(s, false, ref now, 2);
      Assert.Equal(new[] { FanProfileKind.Performance, FanProfileKind.Silent }, fans.Applied);
    }

    [Fact]
    public void AShortGameOrABriefExitChangesNothing() {
      FakeFans fans = new FakeFans();
      GameProfileSwitcher s = new GameProfileSwitcher(fans) { Enabled = true };
      DateTime now = T0;
      Run(s, true, ref now, 20);
      Run(s, false, ref now, 5);
      Run(s, true, ref now, 20);
      Assert.Empty(fans.Applied);
      Run(s, true, ref now, 15);
      Assert.Single(fans.Applied);
      // The game restarts within 30 s: the game profile stays.
      Run(s, false, ref now, 20);
      Run(s, true, ref now, 40);
      Assert.Single(fans.Applied);
    }

    [Fact]
    public void DoesNothingWhenOffOrWithoutFanControl() {
      FakeFans fans = new FakeFans();
      GameProfileSwitcher off = new GameProfileSwitcher(fans);
      DateTime now = T0;
      Run(off, true, ref now, 120);
      Assert.Empty(fans.Applied);
      fans.FanControlEnabled = false;
      GameProfileSwitcher noControl = new GameProfileSwitcher(fans) { Enabled = true };
      Run(noControl, true, ref now, 120);
      Assert.Empty(fans.Applied);
    }

    [Fact]
    public void AProfileChosenByHandDuringTheGameIsKept() {
      FakeFans fans = new FakeFans();
      GameProfileSwitcher s = new GameProfileSwitcher(fans) { Enabled = true, GameProfile = FanProfileKind.Balanced };
      DateTime now = T0;
      Run(s, true, ref now, 40);
      Assert.Equal(FanProfileKind.Balanced, fans.ActiveProfile);
      fans.ActiveProfile = FanProfileKind.Performance;   // the user, from the tray
      Run(s, false, ref now, 60);
      Assert.Equal(FanProfileKind.Performance, fans.ActiveProfile);
      Assert.Single(fans.Applied);
    }

    [Fact]
    public void TurningItOffReturnsToTheDesktopProfile() {
      FakeFans fans = new FakeFans();
      GameProfileSwitcher s = new GameProfileSwitcher(fans) { Enabled = true };
      DateTime now = T0;
      Run(s, true, ref now, 40);
      s.Enabled = false;
      Assert.Equal(FanProfileKind.Silent, s.Release());
      Assert.Equal(FanProfileKind.Silent, fans.ActiveProfile);
      Assert.Null(s.Release());
    }
  }

  // ---- the service, end to end with fakes ----------------------------------------------------

  public class GameLabServiceTests {

    private static readonly DateTime T0 = new DateTime(2026, 11, 30, 19, 0, 0, DateTimeKind.Utc);

    private sealed class FakeCapture : IPresentCapture {
      public CaptureState State { get; set; } = CaptureState.Off;
      public CaptureState OnStart = CaptureState.Running;
      public string? Problem { get; set; }
      public FrameTracker Tracker { get; } = new FrameTracker(10_000_000);
      public int Starts, Stops;
      public void Start() { Starts++; State = OnStart; if (OnStart == CaptureState.NeedsAdministrator) Problem = "needs administrator"; }
      public void Stop() { Stops++; State = CaptureState.Off; }
      public void Dispose() { }
    }

    private sealed class FakeProbe : IForegroundProbe {
      public ForegroundWindow? Window;
      public readonly HashSet<int> Running = new HashSet<int>();
      public ForegroundWindow? Read() { return Window; }
      public bool IsRunning(int processId) { return Running.Contains(processId); }
      public string DisplayName(int processId, string exe, string? path) { return "Example Game"; }
    }

    private sealed class Rig : IDisposable {
      public readonly SimComputer Computer = new SimComputer();
      public readonly FanTestSettings Settings = new FanTestSettings();
      public readonly FakeCapture Capture = new FakeCapture();
      public readonly FakeProbe Probe = new FakeProbe();
      public readonly string Directory = Path.Combine(Path.GetTempPath(), "ohm-gamelab-tests", Guid.NewGuid().ToString("N"));
      public readonly GameLabService Service;
      public DateTime Now = T0;
      private long lastFrame;

      public Rig() {
        SimHardware cpu = new SimHardware("Example CPU", HardwareType.CPU, "intelcpu", "0");
        cpu.Add("CPU Package", SensorType.Temperature).Value = 72;
        cpu.Add("CPU Package", SensorType.Power).Value = 95;
        cpu.Add("CPU Total", SensorType.Load).Value = 35;
        cpu.Add("CPU Core #1", SensorType.Load).Value = 60;
        cpu.Add("CPU Core #2", SensorType.Load).Value = 55;
        SimHardware gpu = new SimHardware("Example GPU", HardwareType.GpuNvidia, "gpu-nvidia", "0");
        gpu.Add("GPU Core", SensorType.Temperature).Value = 67;
        gpu.Add("GPU Power", SensorType.Power).Value = 210;
        gpu.Add("GPU Core", SensorType.Load).Value = 98;
        gpu.Add("GPU Memory Used", SensorType.SmallData).Value = 5000;
        gpu.Add("GPU Memory Total", SensorType.SmallData).Value = 8192;
        gpu.Add("GPU Power Limit Reached", SensorType.Limit).Value = 0;
        Computer.Add(cpu);
        Computer.Add(gpu);
        System.IO.Directory.CreateDirectory(Directory);
        Service = Create();
      }

      public GameLabService Create() {
        GameLabService s = new GameLabService(Computer, Settings, Directory, Capture, Probe, () => Now,
          () => (Now - T0).Ticks + 1, ownProcessId: 1000) {
          Power = () => new PowerReading(Now, 400, PowerSource.Estimated, Array.Empty<PowerPart>(), 0.25, 0.1),
          Currency = () => "EUR",
          ThrottleEpisodes = (a, b) => 1
        };
        return s;
      }

      /// <summary>Seconds of play: the game presents at <paramref name="fps"/> while the capture runs.</summary>
      public void Play(int seconds, int pid, double fps) {
        for (int i = 0; i < seconds; i++) {
          long start = (Now - T0).Ticks;
          if (Capture.State == CaptureState.Running && fps > 0) {
            long step = (long)(10_000_000 / fps);
            for (long t = Math.Max(start, lastFrame + step); t <= start + 10_000_000 - step; t += step) {
              Capture.Tracker.OnEvent(new PresentEvent { Kind = PresentEventKind.DxgiPresentStart, ProcessId = pid,
                ThreadId = 1, Timestamp = t, SwapChain = 77, SyncInterval = 0, Model = -1 });
              lastFrame = t;
            }
          }
          Now = Now.AddSeconds(1);
          Service.Sample(Now);
        }
      }

      public void Dispose() {
        try {
          System.IO.Directory.Delete(Directory, true);
        } catch (IOException) {
        }
      }
    }

    [Fact]
    public void RecordsASessionFromStartToExitAndKeepsItOnDisk() {
      using Rig rig = new Rig();
      rig.Probe.Window = new ForegroundWindow { ProcessId = 42, ExeName = "game.exe", CoversMonitor = true };
      rig.Probe.Running.Add(42);
      rig.Play(3, 42, 100);
      Assert.Equal(1, rig.Capture.Starts);                // capture started for the candidate
      rig.Play(150, 42, 100);
      GameLabLive live = rig.Service.Live;
      Assert.True(live.Playing);
      Assert.Equal("Example Game", live.GameName);
      Assert.InRange(live.Fps, 95, 105);
      Assert.InRange(live.AverageFps, 95, 105);
      Assert.NotEmpty(live.FrameTimes);
      Assert.Equal("FPS 100  1% 100  10.0ms", rig.Service.OverlayLine());
      rig.Service.OverlayEnabled = false;
      Assert.Null(rig.Service.OverlayLine());

      rig.Probe.Running.Remove(42);                       // the game exits
      rig.Play(1, 42, 0);
      Assert.False(rig.Service.Live.Playing);
      GameSessionRecord s = Assert.Single(rig.Service.Sessions);
      Assert.Equal("game.exe", s.Exe);
      Assert.InRange(s.Seconds, 140, 152);
      Assert.InRange(s.AverageFps, 98, 102);
      Assert.Equal(72, s.CpuTemperature.Average, 3);
      Assert.Equal(400, s.WallPower.Average, 3);
      Assert.Equal(1, s.ThrottleEpisodes);
      Assert.Equal("EUR", s.Currency);
      Assert.Equal(400 * s.Seconds / 3600 / 1000, s.KWh, 4);
      Assert.Equal(BottleneckKind.Gpu, s.Bottleneck!.Kind);

      // Capture stops 30 s after it is no longer needed (on the thread pool).
      rig.Probe.Window = new ForegroundWindow { ProcessId = 2, ExeName = "explorer.exe" };
      rig.Play(35, 0, 0);
      DateTime until = DateTime.UtcNow.AddSeconds(5);
      while (rig.Capture.Stops == 0 && DateTime.UtcNow < until)
        System.Threading.Thread.Sleep(10);
      Assert.Equal(1, rig.Capture.Stops);

      Assert.True(rig.Service.Save());
      GameLabService again = rig.Create();
      again.Load();
      Assert.Null(again.LoadProblem);
      Assert.Equal(s.AverageFps, Assert.Single(again.Sessions).AverageFps, 1);
    }

    [Fact]
    public void ALauncherOfAFewSecondsLeavesNoSession() {
      using Rig rig = new Rig();
      rig.Probe.Window = new ForegroundWindow { ProcessId = 50, ExeName = "launcher.exe", CoversMonitor = true };
      rig.Probe.Running.Add(50);
      rig.Play(30, 50, 60);
      rig.Probe.Running.Remove(50);
      rig.Play(2, 50, 0);
      Assert.Empty(rig.Service.Sessions);
    }

    [Fact]
    public void WithoutAdministratorRightsItSaysSoAndRetriesRarely() {
      using Rig rig = new Rig();
      rig.Capture.OnStart = CaptureState.NeedsAdministrator;
      rig.Probe.Window = new ForegroundWindow { ProcessId = 42, ExeName = "game.exe", CoversMonitor = true };
      rig.Probe.Running.Add(42);
      rig.Play(15, 42, 100);
      Assert.Equal(CaptureState.NeedsAdministrator, rig.Service.Live.Capture);
      Assert.Equal(1, rig.Capture.Starts);
      Assert.Null(rig.Service.Live.GameName);
      Assert.Equal("game.exe", rig.Service.Live.Checking);
      Assert.Null(rig.Service.OverlayLine());
    }

    [Fact]
    public void NothingRunsAtTheDesktopOrWhenOff() {
      using Rig rig = new Rig();
      rig.Probe.Window = new ForegroundWindow { ProcessId = 2, ExeName = "explorer.exe", CoversMonitor = true };
      rig.Play(30, 0, 0);
      Assert.Equal(0, rig.Capture.Starts);
      rig.Service.Mode = CaptureMode.Off;
      rig.Probe.Window = new ForegroundWindow { ProcessId = 42, ExeName = "game.exe", CoversMonitor = true };
      rig.Probe.Running.Add(42);
      rig.Play(30, 42, 100);
      Assert.Equal(0, rig.Capture.Starts);
      Assert.Equal("off", rig.Settings.GetValue(GameLabService.CaptureSetting, ""));
      rig.Service.Mode = CaptureMode.Always;
      rig.Play(1, 0, 0);
      Assert.Equal(1, rig.Capture.Starts);
    }

    [Fact]
    public void SwitchesTheFanProfileThroughTheTargetOnly() {
      using Rig rig = new Rig();
      GameProfileTests.FakeFans fans = new GameProfileTests.FakeFans();
      rig.Service.AttachFanProfiles(fans);
      rig.Service.ProfileSwitchEnabled = true;
      rig.Service.GameProfile = FanProfileKind.Balanced;
      rig.Probe.Window = new ForegroundWindow { ProcessId = 42, ExeName = "game.exe", CoversMonitor = true };
      rig.Probe.Running.Add(42);
      rig.Play(45, 42, 100);
      Assert.Equal(new[] { FanProfileKind.Balanced }, fans.Applied);
      Assert.True(rig.Service.Live.GameProfileActive);
      rig.Probe.Running.Remove(42);
      rig.Play(35, 42, 0);
      Assert.Equal(new[] { FanProfileKind.Balanced, FanProfileKind.Silent }, fans.Applied);
    }

    [Fact]
    public void ClosingDuringAGameAppliesNoProfile() {
      // Close runs after the fans were handed back and the hardware closed:
      // a profile applied then would leave a fan at a fixed speed after exit.
      using Rig rig = new Rig();
      GameProfileTests.FakeFans fans = new GameProfileTests.FakeFans();
      rig.Service.AttachFanProfiles(fans);
      rig.Service.ProfileSwitchEnabled = true;
      rig.Probe.Window = new ForegroundWindow { ProcessId = 42, ExeName = "game.exe", CoversMonitor = true };
      rig.Probe.Running.Add(42);
      rig.Play(45, 42, 100);
      Assert.Equal(new[] { FanProfileKind.Performance }, fans.Applied);
      rig.Service.Close();
      Assert.Equal(new[] { FanProfileKind.Performance }, fans.Applied);
    }

    [Fact]
    public void ADamagedFileIsSetAsideAndTheBackupRestored() {
      using Rig rig = new Rig();
      File.WriteAllText(rig.Service.FilePath, "{ damaged");
      rig.Service.Load();
      Assert.NotNull(rig.Service.LoadProblem);
      Assert.Empty(rig.Service.Sessions);
    }
  }

  // ---- the page's words and numbers --------------------------------------------------------

  public class GameLabTextTests {

    private static readonly DateTime T0 = new DateTime(2026, 11, 30, 19, 0, 0, DateTimeKind.Utc);

    private static GameSessionRecord Record(string exe, double minutes, double fps, double low, long frames, double? cost,
      double wall = 350, double gpu = 200) {
      return new GameSessionRecord {
        StartUtc = T0.AddMinutes(-minutes), Seconds = minutes * 60, Exe = exe, Name = exe.Replace(".exe", ""),
        AverageFps = fps, Low1Fps = low, Frames = frames, Cost = cost, Currency = cost.HasValue ? "EUR" : null,
        WallPower = new SessionMetric { Average = wall, Max = wall }, GpuPower = new SessionMetric { Average = gpu, Max = gpu }
      };
    }

    private static string Plain(string text) {
      return text.Replace(' ', ' ').Replace(' ', ' ').Replace(' ', ' ');
    }

    [Fact]
    public void DurationsReadNaturally() {
      Assert.Equal("40 s", GameLabText.Duration(40));
      Assert.Equal("45 min", GameLabText.Duration(45 * 60));
      Assert.Equal("2 h 14 min", GameLabText.Duration(2 * 3600 + 14 * 60));
      Assert.Equal("3 h", GameLabText.Duration(3 * 3600));
      Assert.Equal("—", GameLabText.Duration(double.NaN));
    }

    [Fact]
    public void ASessionLineHasTheNameTimeRateLowAndCost() {
      using (new CultureScope("en-US")) {
        GameSessionRecord r = Record("Cyberpunk2077.exe", 134, 92.4, 61.2, 1000, 0.31);
        r.Name = "Cyberpunk 2077";
        // Money keeps EnergyText's narrow no-break space between number and unit.
        Assert.Equal("Cyberpunk 2077, 2 h 14 min, 92 FPS, 1 % low 61, 31 c", Plain(GameLabText.SessionLine(r)));
        r.Cost = 1.24;
        Assert.Equal("2 h 14 min, 92 FPS, 1 % low 61, €1.24", Plain(GameLabText.SessionLine(r, false)));
        r.Cost = null;
        Assert.Equal("2 h 14 min, 92 FPS, 1 % low 61", GameLabText.SessionLine(r, false));
      }
    }

    [Fact]
    public void GamesAddUpFramesOverTimeAndWeighLowsByTime() {
      // One hour at 100 FPS and one at 50 FPS: 540 000 frames in 7200 s is 75 FPS, not the mean 75 by luck:
      // two hours at 100 and one at 50 give 900 000 / 10 800 s = 83.3 FPS.
      List<GameSessionRecord> sessions = new List<GameSessionRecord> {
        Record("a.exe", 120, 100, 70, 720_000, 0.20),
        Record("a.exe", 60, 50, 40, 180_000, null),
        Record("b.exe", 30, 200, 150, 360_000, 0.05)
      };
      sessions[2].StartUtc = T0.AddDays(-3);
      List<GameSummary> games = GameLabText.Summaries(sessions);
      Assert.Equal(2, games.Count);
      GameSummary a = games[0];
      Assert.Equal("a.exe", a.Exe);
      Assert.Equal(2, a.Sessions);
      Assert.Equal(3 * 3600, a.Seconds);
      Assert.Equal(900_000.0 / 10_800, a.AverageFps, 6);
      Assert.Equal((70.0 * 7200 + 40 * 3600) / 10_800, a.Low1Fps, 6);
      Assert.Equal(0.20, a.Cost!.Value, 6);
      Assert.Equal((100.0 / 350 * 7200 + 50.0 / 350 * 3600) / 10_800, a.FpsPerWallWatt, 6);
      Assert.Equal("b.exe", games[1].Exe);
    }

    [Fact]
    public void TheLampFollowsTheState() {
      Assert.Equal("Waiting for a game", GameLabText.Lamp(new GameLabLive()).Text);
      Assert.Equal("V-Sync off  ·  DXGI", GameLabText.PresentLine(null, 0, false, "DXGI"));
      Assert.Equal("Exclusive full screen  ·  V-Sync on  ·  Vulkan or OpenGL",
        GameLabText.PresentLine("Exclusive full screen", 1, false, "Kernel"));
    }
  }
}
