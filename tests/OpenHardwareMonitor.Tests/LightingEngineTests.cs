/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Lighting;
using Xunit;
using Xunit.Abstractions;

namespace OpenHardwareMonitor.Tests {

  /// <summary>A backend that records what it is sent.</summary>
  internal sealed class RecordingBackend : ILightingBackend {

    private readonly object sync = new object();
    private IReadOnlyList<LightingDevice> devices;

    public RecordingBackend(params LightingDevice[] devices) {
      this.devices = devices;
    }

    public string Name => "Recording";
    public LightingBackendState State { get; private set; } = LightingBackendState.Stopped;
    public string? StatusMessage => null;
    public IReadOnlyList<LightingDevice> Devices => State == LightingBackendState.Connected ? devices : Array.Empty<LightingDevice>();
    public event EventHandler? Changed;
    public List<(LightingDevice Device, RgbColor[] Colors)> Sent { get; } = new List<(LightingDevice, RgbColor[])>();
    public List<LightingReleaseMode> Releases { get; } = new List<LightingReleaseMode>();
    public int Starts { get; private set; }
    public int Stops { get; private set; }

    public int SentCount {
      get { lock (sync) return Sent.Count; }
    }

    public void Start() {
      Starts++;
      State = LightingBackendState.Connected;
      Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Stop() {
      Stops++;
      State = LightingBackendState.Stopped;
      Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ReplaceDevices(params LightingDevice[] replacement) {
      devices = replacement;
      Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SendColors(LightingDevice device, ReadOnlySpan<RgbColor> colors) {
      lock (sync)
        Sent.Add((device, colors.ToArray()));
    }

    public void Release(LightingReleaseMode mode) {
      lock (sync)
        Releases.Add(mode);
    }

    public void Dispose() {
    }
  }

  public class LightingEngineTests {

    private readonly ITestOutputHelper output;

    public LightingEngineTests(ITestOutputHelper output) {
      this.output = output;
    }

    internal static LightingDevice Strip(string id, int leds) {
      return new LightingDevice(id, id, "Test", LightingDeviceKind.LedStrip,
        new[] { new LightingZone("Strip", LightingZoneShape.Linear, leds) });
    }

    internal static LightingDevice KeyboardGrid(string id, int width, int height) {
      int[] map = Enumerable.Range(0, width * height).ToArray();
      return new LightingDevice(id, id, "Test", LightingDeviceKind.Keyboard,
        new[] { new LightingZone("Keys", LightingZoneShape.Matrix, width * height, width, height, map) });
    }

    private static LightingSensorSnapshot Snapshot(string id, float value) {
      return new LightingSensorSnapshot(new Dictionary<string, float> { [id] = value }, id, id);
    }

    [Fact]
    public void NothingIsSentWhileControlIsOff() {
      RecordingBackend backend = new RecordingBackend(Strip("a", 8));
      using LightingEngine engine = new LightingEngine(backend);
      engine.AllDevicesEffect = new LightingEffect(LightingEffectKind.RainbowWave);
      Assert.Equal(0, backend.Starts);

      // Discovery lists devices but does not start the worker.
      engine.DiscoveryEnabled = true;
      Assert.Equal(1, backend.Starts);
      Assert.Single(engine.Devices);
      Thread.Sleep(150);
      Assert.Equal(0, backend.SentCount);
      Assert.Equal(0, engine.FramesRendered);

      engine.DiscoveryEnabled = false;
      Assert.Equal(1, backend.Stops);
      Assert.Empty(engine.Devices);
    }

    [Fact]
    public void SendsOnlyWhenColoursChange() {
      LightingDevice strip = Strip("a", 8);
      RecordingBackend backend = new RecordingBackend(strip);
      using LightingEngine engine = new LightingEngine(backend);
      backend.Start();
      engine.AllDevicesEffect = new LightingEffect(LightingEffectKind.Static, new RgbColor(255, 0, 0));

      Assert.False(engine.RenderFrame(0));
      Assert.False(engine.RenderFrame(1));
      Assert.False(engine.RenderFrame(2));
      Assert.Single(backend.Sent);
      Assert.All(backend.Sent[0].Colors, c => Assert.Equal(new RgbColor(255, 0, 0), c));

      engine.AllDevicesEffect = engine.AllDevicesEffect.WithBrightness(0.5f);
      engine.RenderFrame(3);
      Assert.Equal(2, backend.Sent.Count);
      Assert.Equal(new RgbColor(128, 0, 0), backend.Sent[1].Colors[0]);

      // Animated effects ask for more frames and send as they move.
      engine.AllDevicesEffect = new LightingEffect(LightingEffectKind.RainbowWave);
      Assert.True(engine.RenderFrame(4));
      Assert.True(engine.RenderFrame(4.5));
      Assert.Equal(4, backend.Sent.Count);
    }

    [Fact]
    public void PerDeviceEffectsOverrideAllDevices() {
      LightingDevice a = Strip("a", 4), b = Strip("b", 4);
      RecordingBackend backend = new RecordingBackend(a, b);
      using LightingEngine engine = new LightingEngine(backend);
      backend.Start();
      engine.AllDevicesEffect = new LightingEffect(LightingEffectKind.Static, new RgbColor(0, 0, 255));
      engine.SetDeviceEffect("b", new LightingEffect(LightingEffectKind.Off));
      Assert.True(engine.HasOwnEffect("b"));
      engine.RenderFrame(0);
      Assert.Equal(new RgbColor(0, 0, 255), backend.Sent.Single(s => s.Device == a).Colors[0]);
      Assert.Equal(RgbColor.Black, backend.Sent.Single(s => s.Device == b).Colors[0]);

      engine.SetDeviceEffect("b", null);
      engine.RenderFrame(1);
      Assert.Equal(new RgbColor(0, 0, 255), backend.Sent.Last(s => s.Device == b).Colors[0]);
    }

    [Fact]
    public void WorkerRunsOnlyWhileControlIsOnAndReleasesOnStop() {
      RecordingBackend backend = new RecordingBackend(Strip("a", 8));
      using LightingEngine engine = new LightingEngine(backend);
      engine.ReleaseMode = LightingReleaseMode.TurnOff;
      engine.AllDevicesEffect = new LightingEffect(LightingEffectKind.Breathing, speed: 1);
      engine.ControlEnabled = true;
      Assert.True(FakeOpenRgbServer.WaitUntil(() => backend.SentCount >= 5));
      engine.ControlEnabled = false;
      Assert.Equal(new[] { LightingReleaseMode.TurnOff }, backend.Releases);
      Assert.Equal(1, backend.Stops);
      int sent = backend.SentCount;
      long frames = engine.FramesRendered;
      Thread.Sleep(150);
      Assert.Equal(sent, backend.SentCount);
      Assert.Equal(frames, engine.FramesRendered);
    }

    [Fact]
    public void StaticEffectsLetTheWorkerSleep() {
      RecordingBackend backend = new RecordingBackend(Strip("a", 8));
      using LightingEngine engine = new LightingEngine(backend);
      engine.AllDevicesEffect = new LightingEffect(LightingEffectKind.Static, RgbColor.White);
      engine.ControlEnabled = true;
      Assert.True(FakeOpenRgbServer.WaitUntil(() => backend.SentCount == 1));
      // A wake-up queued while the worker started can render one more frame
      // (unchanged, so nothing is sent). Wait until the worker has settled;
      // reading the counter between those two frames made this test flaky.
      long frames = engine.FramesRendered;
      for (int i = 0; i < 40; i++) {
        Thread.Sleep(50);
        long now = engine.FramesRendered;
        if (now == frames)
          break;
        frames = now;
      }
      Assert.True(frames <= 3, "The worker kept rendering a static effect: " + frames + " frames.");
      Thread.Sleep(200);
      // No frames at all while nothing changes.
      Assert.Equal(frames, engine.FramesRendered);
      Assert.Equal(1, backend.SentCount);
      engine.AllDevicesEffect = new LightingEffect(LightingEffectKind.Static, new RgbColor(1, 2, 3));
      Assert.True(FakeOpenRgbServer.WaitUntil(() => backend.SentCount == 2));
      engine.ControlEnabled = false;
    }

    [Fact]
    public void FrameRateStaysAtOrBelowTheLimit() {
      RecordingBackend backend = new RecordingBackend(Strip("a", 8));
      using LightingEngine engine = new LightingEngine(backend);
      engine.AllDevicesEffect = new LightingEffect(LightingEffectKind.RainbowWave, speed: 1);
      engine.ControlEnabled = true;
      Thread.Sleep(100);
      long start = engine.FramesRendered;
      Stopwatch watch = Stopwatch.StartNew();
      Thread.Sleep(1000);
      long frames = engine.FramesRendered - start;
      double seconds = watch.Elapsed.TotalSeconds;
      engine.ControlEnabled = false;
      output.WriteLine("Frames per second: " + (frames / seconds).ToString("0.0"));
      Assert.InRange(frames / seconds, 5, LightingEngine.FrameRateLimit + 2);
    }

    [Fact]
    public void SensorSnapshotsDriveTemperatureEffects() {
      LightingDevice strip = Strip("a", 4);
      RecordingBackend backend = new RecordingBackend(strip);
      using LightingEngine engine = new LightingEngine(backend);
      backend.Start();
      engine.AllDevicesEffect = new LightingEffect(LightingEffectKind.Temperature, low: 30, high: 90);
      Assert.True(engine.NeedsSensors);
      Assert.Empty(engine.RequiredSensorIds);
      engine.SetDeviceEffect("a", engine.AllDevicesEffect.WithSensor("/gpu/0/temperature/0"));
      Assert.Equal(new[] { "/gpu/0/temperature/0" }, engine.RequiredSensorIds);

      engine.PublishSensors(Snapshot("/gpu/0/temperature/0", 30));
      engine.RenderFrame(0);
      RgbColor cool = backend.Sent.Last().Colors[0];
      Assert.True(cool.B > cool.R);

      engine.PublishSensors(Snapshot("/gpu/0/temperature/0", 89));
      // Smoothing: the colour moves over a few seconds, not in one jump.
      Assert.True(engine.RenderFrame(0.1));
      RgbColor moving = backend.Sent.Last().Colors[0];
      Assert.NotEqual(cool, moving);
      for (double t = 0.2; t < 15; t += 0.1)
        engine.RenderFrame(t);
      RgbColor hot = backend.Sent.Last().Colors[0];
      Assert.True(hot.R > 200 && hot.B < 80, hot.ToString());
      int sent = backend.Sent.Count;
      Assert.False(engine.RenderFrame(16));
      Assert.Equal(sent, backend.Sent.Count);
    }

    [Fact]
    public void ReconnectedDevicesAreSentAgain() {
      RecordingBackend backend = new RecordingBackend(Strip("a", 4));
      using LightingEngine engine = new LightingEngine(backend);
      backend.Start();
      engine.AllDevicesEffect = new LightingEffect(LightingEffectKind.Static, RgbColor.White);
      engine.RenderFrame(0);
      backend.ReplaceDevices(Strip("a", 4));
      engine.RenderFrame(1);
      Assert.Equal(2, backend.Sent.Count);
    }

    /// <summary>
    /// The budget is 1 % of one core at 30 fps for ~100 LEDs, that is 333 µs
    /// per frame. Rendering and comparing is measured here (sending is the
    /// backend's socket write); the assertion allows a slow CI machine 4x.
    /// </summary>
    [Fact]
    public void ARainbowFrameForAHundredLedsIsCheap() {
      LightingDevice keyboard = KeyboardGrid("kb", 22, 4); // 88 LEDs
      LightingDevice strip = Strip("strip", 12);
      RecordingBackend backend = new RecordingBackend(keyboard, strip);
      using LightingEngine engine = new LightingEngine(backend);
      backend.Start();
      engine.AllDevicesEffect = new LightingEffect(LightingEffectKind.RainbowWave);
      for (int i = 0; i < 200; i++)
        engine.RenderFrame(i / 30.0);
      backend.Sent.Clear();
      const int frames = 3000;
      TimeSpan cpuBefore = Process.GetCurrentProcess().TotalProcessorTime;
      Stopwatch watch = Stopwatch.StartNew();
      for (int i = 0; i < frames; i++) {
        engine.RenderFrame(10 + i / 30.0);
        if (backend.Sent.Count > 64)
          backend.Sent.Clear();
      }
      double microseconds = watch.Elapsed.TotalMilliseconds * 1000 / frames;
      output.WriteLine("Rainbow, 100 LEDs: " + microseconds.ToString("0.0") +
        " µs per frame = " + (microseconds * 30 / 10000).ToString("0.000") + " % of one core at 30 fps");
      Assert.True(microseconds < 4 * 333, microseconds.ToString("0.0") + " µs per frame");
    }
  }
}
