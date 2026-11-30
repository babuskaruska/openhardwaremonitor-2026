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
using System.IO;
using System.Threading;
using OpenHardwareMonitor.Hardware.Energy;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.GameLab {

  public enum CaptureMode {
    /// <summary>Capture while a game is detected (the default): nothing runs at the desktop.</summary>
    Automatic,
    /// <summary>Capture all the time, for any program that presents.</summary>
    Always,
    /// <summary>No capture, no sessions.</summary>
    Off
  }

  /// <summary>What Game lab shows right now; a new object each second, never changed after.</summary>
  public sealed class GameLabLive {
    public CaptureMode Mode { get; internal set; }
    public CaptureState Capture { get; internal set; }
    public string? CaptureProblem { get; internal set; }
    /// <summary>The program being checked before it counts as a game, or null.</summary>
    public string? Checking { get; internal set; }
    public string? GameName { get; internal set; }
    public string? Exe { get; internal set; }
    public DateTime? StartUtc { get; internal set; }
    public double SessionSeconds { get; internal set; }
    /// <summary>Frame rate over the last second.</summary>
    public double Fps { get; internal set; } = double.NaN;
    /// <summary>Mean frame time over the last second, ms.</summary>
    public double FrameTimeMs { get; internal set; } = double.NaN;
    public double AverageFps { get; internal set; } = double.NaN;
    public double Low1Fps { get; internal set; } = double.NaN;
    public double Low01Fps { get; internal set; } = double.NaN;
    public double Stability { get; internal set; } = double.NaN;
    /// <summary>The latest frame times (oldest first, up to 600), for the frame-time graph.</summary>
    public float[] FrameTimes { get; internal set; } = Array.Empty<float>();
    public IReadOnlyList<BottleneckHint> Hints { get; internal set; } = Array.Empty<BottleneckHint>();
    public string? PresentMode { get; internal set; }
    public string? Source { get; internal set; }
    public int SyncInterval { get; internal set; } = -1;
    public bool AllowTearing { get; internal set; }
    public double WallWatts { get; internal set; } = double.NaN;
    public double GpuWatts { get; internal set; } = double.NaN;
    public double KWh { get; internal set; }
    public double? Cost { get; internal set; }
    public string? Currency { get; internal set; }
    public bool GameProfileActive { get; internal set; }

    public bool Playing {
      get { return GameName != null; }
    }

    public double FpsPerWallWatt {
      get { return double.IsNaN(Fps) || double.IsNaN(WallWatts) || WallWatts < 1 ? double.NaN : Fps / WallWatts; }
    }

    public double FpsPerGpuWatt {
      get { return double.IsNaN(Fps) || double.IsNaN(GpuWatts) || GpuWatts < 1 ? double.NaN : Fps / GpuWatts; }
    }
  }

  /// <summary>
  /// Game lab: finds the game being played, captures its frame times the
  /// PresentMon way (an ETW session, nothing injected), records each
  /// session to game-sessions.json with frame rate, lows, temperatures,
  /// power, energy, cost, throttling and a bottleneck hint, feeds the live
  /// view and the in-game overlay, and switches the fan profile for games.
  ///
  /// <para>Cost: at the desktop, one foreground-window check a second
  /// (microseconds) and no event session. Capture starts only when a
  /// candidate window is in front (full screen or borderless, or a listed
  /// game) and stops 30 seconds after the game ends. Frame events go to
  /// fixed buffers on the capture thread; this service reads them once a
  /// second on the sensor thread.</para>
  /// </summary>
  public sealed class GameLabService : IDisposable {

    public const string CaptureSetting = "gameLab.capture";          // "auto" (default), "always", "off"
    public const string GamesSetting = "gameLab.games";              // exe names, ";"-separated
    public const string IgnoreSetting = "gameLab.ignore";            // exe names that are never games
    public const string OverlaySetting = "gameLab.overlay";          // frame rate in the RTSS overlay, "true" by default
    public const string ProfileSetting = "gameLab.profile";          // "true" to switch fan profiles, off by default
    public const string GameProfileSetting = "gameLab.profile.game";
    public const string DesktopProfileSetting = "gameLab.profile.desktop";

    /// <summary>Sessions shorter than this are not kept (launchers, splash screens), s.</summary>
    public const double MinimumSessionSeconds = 60;
    /// <summary>Capture keeps running this long after it is no longer needed, s.</summary>
    public const double StopAfterSeconds = 30;
    /// <summary>After Windows refused the session, it is tried again this often, s.</summary>
    public const double RetryRefusedSeconds = 300;
    public const int GraphFrames = 600;

    private readonly object sync = new object();
    private readonly object fileSync = new object();
    private readonly IComputer computer;
    private readonly ISettings settings;
    private readonly IPresentCapture capture;
    private readonly IForegroundProbe probe;
    private readonly Func<DateTime> clock;
    private readonly Func<long> timestamp;
    private readonly GameDetector detector;
    private readonly GameSensors sensors = new GameSensors();
    private readonly SensorIndex index;
    private readonly float[] drain = new float[FrameTracker.RingSize];
    private readonly float[] recent = new float[GraphFrames];
    private readonly Func<int, double> presentRate;
    private GameSessionLog log;
    private GameSessionRecorder? recorder;
    private FrameTracker.Cursor cursor;
    private PresentModeInfo lastMode = new PresentModeInfo { Model = -1, SyncInterval = -1 };
    private GameProfileSwitcher? switcher;
    private DateTime lastStepUtc;
    private bool hasStep;
    private DateTime notNeededSinceUtc;
    private bool notNeeded;
    private DateTime lastStartUtc = DateTime.MinValue;
    private int indexVersion = -1;
    private DateTime nextBindUtc;
    private volatile CaptureMode mode;
    private volatile bool overlay;
    private volatile GameLabLive live = new GameLabLive();
    private volatile bool loading;
    private volatile string? loadProblem;
    private int stopping;
    private bool dirty;

    public GameLabService(IComputer computer, ISettings settings, string dataDirectory)
      : this(computer, settings, dataDirectory, new EtwPresentSession(), new WindowProbe(), null, null,
        Environment.ProcessId) {
    }

    internal GameLabService(IComputer computer, ISettings settings, string dataDirectory, IPresentCapture capture,
      IForegroundProbe probe, Func<DateTime>? utcClock, Func<long>? timestamp, int ownProcessId) {
      this.computer = computer ?? throw new ArgumentNullException(nameof(computer));
      this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
      if (string.IsNullOrWhiteSpace(dataDirectory))
        throw new ArgumentException("A data folder is required.", nameof(dataDirectory));
      FilePath = Path.Combine(dataDirectory, GameSessionLog.FileName);
      this.capture = capture;
      this.probe = probe;
      clock = utcClock ?? (() => DateTime.UtcNow);
      this.timestamp = timestamp ?? Stopwatch.GetTimestamp;
      detector = new GameDetector(ownProcessId);
      index = new SensorIndex(computer);
      log = new GameSessionLog { CreatedUtc = clock() };
      presentRate = pid => capture.State == CaptureState.Running ? capture.Tracker.PresentRate(pid, this.timestamp()) : 0;
      mode = ParseMode(settings.GetValue(CaptureSetting, "auto"));
      overlay = settings.GetValue(OverlaySetting, "true") != "false";
      detector.SetLists(settings.GetValue(GamesSetting, ""), settings.GetValue(IgnoreSetting, ""));
      Publish(clock());
    }

    public string FilePath { get; }

    public string? LoadProblem {
      get { return loadProblem; }
    }

    /// <summary>The PC's power from the Energy engine (wall watts and the price now), or null.</summary>
    public Func<PowerReading?>? Power { get; set; }

    /// <summary>The currency code of the prices; by default the Energy settings' currency.</summary>
    public Func<string?>? Currency { get; set; }

    private string? currencyCode;
    private DateTime currencyReadUtc = DateTime.MinValue;

    private string? CurrentCurrency(DateTime now) {
      try {
        if (Currency != null)
          return Currency();
        if (currencyCode == null || (now - currencyReadUtc).Duration() > TimeSpan.FromMinutes(1)) {
          currencyCode = EnergySettings.Read(settings).EffectiveCurrencyCode;
          currencyReadUtc = now;
        }
        return currencyCode;
      } catch (Exception) {
        return null;
      }
    }

    /// <summary>"€" for "EUR", "kr" for "SEK"; the code itself when unknown.</summary>
    public static string CurrencySymbol(string? code) {
      return string.IsNullOrEmpty(code) ? "" : Currencies.Symbol(code!);
    }

    /// <summary>The throttling log's episodes between two moments.</summary>
    public Func<DateTime, DateTime, int>? ThrottleEpisodes { get; set; }

    /// <summary>Raised (on the sensor thread or the thread pool) when a session was added or the list was reset.</summary>
    public event EventHandler? SessionsChanged;

    /// <summary>Raised on the sensor thread when a game starts or ends, or capture changes state.</summary>
    public event EventHandler? StateChanged;

    public GameLabLive Live {
      get { return live; }
    }

    // ---- settings -----------------------------------------------------------------------

    public CaptureMode Mode {
      get { return mode; }
      set {
        if (mode == value)
          return;
        mode = value;
        settings.SetValue(CaptureSetting, value == CaptureMode.Always ? "always" : value == CaptureMode.Off ? "off" : "auto");
        lastStartUtc = DateTime.MinValue;
      }
    }

    internal static CaptureMode ParseMode(string? text) {
      return text == "always" ? CaptureMode.Always : text == "off" ? CaptureMode.Off : CaptureMode.Automatic;
    }

    public string GameList {
      get { return settings.GetValue(GamesSetting, ""); }
      set {
        settings.SetValue(GamesSetting, string.Join(";", GameDetector.ParseList(value)));
        lock (sync)
          detector.SetLists(GameList, IgnoreList);
      }
    }

    public string IgnoreList {
      get { return settings.GetValue(IgnoreSetting, ""); }
      set {
        settings.SetValue(IgnoreSetting, string.Join(";", GameDetector.ParseList(value)));
        lock (sync)
          detector.SetLists(GameList, IgnoreList);
      }
    }

    /// <summary>Frame rate, 1 % low and frame time in the RivaTuner overlay while a game runs.</summary>
    public bool OverlayEnabled {
      get { return overlay; }
      set {
        overlay = value;
        settings.SetValue(OverlaySetting, value ? "true" : "false");
      }
    }

    /// <summary>Connects the fan profiles; the target applies them on the UI thread.</summary>
    public void AttachFanProfiles(IFanProfileTarget target) {
      lock (sync) {
        switcher = new GameProfileSwitcher(target) {
          Enabled = settings.GetValue(ProfileSetting, "false") == "true",
          GameProfile = ParseProfile(settings.GetValue(GameProfileSetting, ""), FanProfileKind.Performance),
          DesktopProfile = ParseProfile(settings.GetValue(DesktopProfileSetting, ""), FanProfileKind.Silent)
        };
      }
    }

    public bool ProfileSwitchEnabled {
      get { return settings.GetValue(ProfileSetting, "false") == "true"; }
      set {
        settings.SetValue(ProfileSetting, value ? "true" : "false");
        lock (sync) {
          if (switcher == null)
            return;
          switcher.Enabled = value;
          if (!value)
            switcher.Release();
        }
      }
    }

    public FanProfileKind GameProfile {
      get { return ParseProfile(settings.GetValue(GameProfileSetting, ""), FanProfileKind.Performance); }
      set {
        settings.SetValue(GameProfileSetting, value.ToString());
        lock (sync)
          if (switcher != null)
            switcher.GameProfile = value;
      }
    }

    public FanProfileKind DesktopProfile {
      get { return ParseProfile(settings.GetValue(DesktopProfileSetting, ""), FanProfileKind.Silent); }
      set {
        settings.SetValue(DesktopProfileSetting, value.ToString());
        lock (sync)
          if (switcher != null)
            switcher.DesktopProfile = value;
      }
    }

    private static FanProfileKind ParseProfile(string? text, FanProfileKind fallback) {
      return Enum.TryParse(text, false, out FanProfileKind kind) && Enum.IsDefined(typeof(FanProfileKind), kind)
        ? kind : fallback;
    }

    // ---- the sensor thread ----------------------------------------------------------------

    /// <summary>Call on the sensor thread after every update; does its work at most once a second.</summary>
    public void Sample() {
      Sample(clock());
    }

    internal void Sample(DateTime now) {
      if (loading)
        return;
      bool changed = false;
      GameSessionRecord? finished = null;
      lock (sync) {
        double dt = hasStep ? (now - lastStepUtc).TotalSeconds : 1;
        if (hasStep && dt < 0.9 && dt > -1)
          return;
        hasStep = true;
        lastStepUtc = now;
        dt = Math.Clamp(dt, 0, 5);
        CaptureState before = capture.State;
        string? beforeGame = detector.Game?.ExeName;

        if (mode == CaptureMode.Off) {
          finished = End(now);
        } else {
          ForegroundWindow? window = probe.Read();
          DetectorEvent step = detector.Step(window, presentRate, probe.IsRunning, probe.DisplayName, now);
          if (step == DetectorEvent.Started) {
            recorder = new GameSessionRecorder();
            cursor = default;
            lastMode = new PresentModeInfo { Model = -1, SyncInterval = -1 };
          } else if (step == DetectorEvent.Ended && detector.EndedGame != null) {
            finished = Finish(detector.EndedGame);
          }
          if (detector.Game != null && recorder != null)
            Record(detector.Game, now, dt);
        }
        ControlCapture(now);
        switcher?.Update(detector.Game != null, now);
        Publish(now);
        changed = capture.State != before || detector.Game?.ExeName != beforeGame;
      }
      if (finished != null)
        Keep(finished);
      if (changed)
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Record(DetectedGame game, DateTime now, double dt) {
      long ts = timestamp();
      int frames = capture.State == CaptureState.Running
        ? capture.Tracker.Drain(game.ProcessId, ts, ref cursor, drain) : 0;
      double ms = 0;
      for (int i = 0; i < frames; i++)
        ms += drain[i];
      recorder!.AddFrames(new ReadOnlySpan<float>(drain, 0, frames));
      if (capture.State == CaptureState.Running) {
        PresentModeInfo info = capture.Tracker.Mode(game.ProcessId, ts);
        if (info.Source != null)
          lastMode = info;
        recorder.NoteSyncInterval(info.SyncInterval);
      }
      // Only play counts: presenting, or the game in front (a menu that waits).
      if (game.LastActiveUtc != now)
        return;
      GameSecond s = GameSecond.Empty(dt);
      s.Frames = frames;
      s.FrameMs = ms;
      Bind(now);
      sensors.Read(ref s);
      PowerReading? power = SafePower();
      if (power != null) {
        s.WallWatts = power.WallWatts;
        s.PricePerKWh = power.PricePerKWh ?? double.NaN;
      }
      recorder.AddSecond(s);
    }

    private PowerReading? SafePower() {
      try {
        return Power?.Invoke();
      } catch (Exception) {
        return null;   // a power figure is a nicety; never worth an error on the sensor thread
      }
    }

    private void Bind(DateTime now) {
      if (now < nextBindUtc && index.Version == indexVersion)
        return;
      nextBindUtc = now.AddSeconds(30);
      if (index.Refresh() || index.Version != indexVersion) {
        indexVersion = index.Version;
        sensors.Bind(computer);
      }
    }

    /// <summary>Starts capture when needed, and stops it 30 s after it no longer is. Under the lock.</summary>
    private void ControlCapture(DateTime now) {
      bool wanted = mode == CaptureMode.Always || (mode == CaptureMode.Automatic && detector.WantsCapture);
      CaptureState state = capture.State;
      if (wanted) {
        notNeeded = false;
        bool refused = state == CaptureState.NeedsAdministrator || state == CaptureState.Unavailable;
        if (state == CaptureState.Off || (refused && (now - lastStartUtc).TotalSeconds >= RetryRefusedSeconds)) {
          if (Volatile.Read(ref stopping) == 0) {
            lastStartUtc = now;
            capture.Start();
          }
        }
        return;
      }
      if (state != CaptureState.Running && state != CaptureState.Starting)
        return;
      if (!notNeeded) {
        notNeeded = true;
        notNeededSinceUtc = now;
        return;
      }
      if ((now - notNeededSinceUtc).TotalSeconds < StopAfterSeconds || Interlocked.Exchange(ref stopping, 1) == 1)
        return;
      notNeeded = false;
      // Stopping waits for the session to flush: not on the sensor thread.
      ThreadPool.QueueUserWorkItem(_ => {
        try {
          capture.Stop();
          capture.Tracker.Reset();
        } finally {
          Volatile.Write(ref stopping, 0);
        }
      });
    }

    /// <summary>Ends the game now (capture off, closing) and returns its session if worth keeping. Under the lock.</summary>
    private GameSessionRecord? End(DateTime now) {
      DetectedGame? game = detector.EndNow();
      return game != null ? Finish(game) : null;
    }

    private GameSessionRecord? Finish(DetectedGame game) {
      GameSessionRecorder? r = recorder;
      recorder = null;
      if (r == null || r.Seconds < MinimumSessionSeconds || r.Histogram.Count == 0)
        return null;
      int episodes = 0;
      try {
        episodes = ThrottleEpisodes?.Invoke(game.StartUtc, game.LastActiveUtc) ?? 0;
      } catch (Exception) {
      }
      return r.Build(game, lastMode, CurrentCurrency(clock()), episodes);
    }

    private void Keep(GameSessionRecord record) {
      lock (sync) {
        log.Add(record);
        log.Prune(clock());
        dirty = true;
      }
      ThreadPool.QueueUserWorkItem(_ => Save());
      SessionsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Builds the live snapshot. Under the lock.</summary>
    private void Publish(DateTime now) {
      GameLabLive next = new GameLabLive {
        Mode = mode,
        Capture = capture.State,
        CaptureProblem = capture.Problem,
        Checking = detector.Candidate?.ExeName,
        GameProfileActive = switcher?.GameProfileActive ?? false
      };
      DetectedGame? game = detector.Game;
      if (game != null) {
        next.GameName = game.DisplayName;
        next.Exe = game.ExeName;
        next.StartUtc = game.StartUtc;
        GameSessionRecorder? r = recorder;
        if (r != null) {
          next.SessionSeconds = r.Seconds;
          next.AverageFps = r.Histogram.AverageFps;
          next.Low1Fps = r.Histogram.LowFps(0.99);
          next.Low01Fps = r.Histogram.LowFps(0.999);
          next.Stability = FrameMath.Stability(next.AverageFps, next.Low1Fps);
          next.Hints = BottleneckClassifier.Classify(r.Evidence());
          next.KWh = r.KWh;
          next.Cost = r.Cost;
        }
        if (capture.State == CaptureState.Running) {
          int count = capture.Tracker.CopyRecent(game.ProcessId, timestamp(), recent);
          float[] frames = new float[count];
          Array.Copy(recent, frames, count);
          next.FrameTimes = frames;
          double total = 0;
          int n = 0;
          for (int i = count - 1; i >= 0 && total < 1000; i--, n++)
            total += frames[i];
          if (n > 0 && total > 0) {
            next.Fps = n * 1000 / total;
            next.FrameTimeMs = total / n;
          }
        }
        next.PresentMode = GameSessionRecorder.PresentModeText(lastMode);
        next.Source = lastMode.Source;
        next.SyncInterval = lastMode.SyncInterval;
        next.AllowTearing = lastMode.AllowTearing;
        PowerReading? power = SafePower();
        if (power != null) {
          next.WallWatts = power.WallWatts;
          next.Currency = CurrentCurrency(now);
        }
        GameSecond s = GameSecond.Empty(1);
        Bind(now);
        sensors.Read(ref s);
        next.GpuWatts = s.GpuPower;
      }
      live = next;
    }

    /// <summary>"FPS 92  1% 61  10.9ms" for the overlay while a game runs and the option is on; null otherwise.</summary>
    public string? OverlayLine() {
      GameLabLive l = live;
      if (!overlay || !l.Playing || double.IsNaN(l.Fps))
        return null;
      return Integrations.Rtss.RtssOverlayText.GameLine(l.Fps, l.Low1Fps, l.FrameTimeMs);
    }

    // ---- sessions and the file ---------------------------------------------------------------

    public IReadOnlyList<GameSessionRecord> Sessions {
      get {
        lock (sync)
          return log.Sessions.ToArray();
      }
    }

    public void Load() {
      loading = true;
      try {
        // A capture session a crash left running (see EtwPresentSession.StopLeftover).
        try {
          (capture as EtwPresentSession)?.StopLeftover();
        } catch (Exception) {
        }
        GameSessionLog? loaded;
        string? problem;
        lock (fileSync)
          loaded = HealthFile.Read(FilePath, "game sessions", GameSessionLog.Deserialize, out problem);
        lock (sync) {
          log = loaded ?? new GameSessionLog { CreatedUtc = clock() };
          dirty = log.Prune(clock()) || problem != null;
          loadProblem = problem;
        }
      } finally {
        loading = false;
      }
      SessionsChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool Save() {
      if (loading)
        return false;
      GameSessionLog copy;
      DateTime now;
      lock (sync) {
        if (!dirty && File.Exists(FilePath))
          return true;
        now = clock();
        copy = log.Copy();
        dirty = false;
      }
      try {
        byte[] data = copy.Serialize(now);
        lock (fileSync)
          HealthFile.Write(FilePath, data);
        return true;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        lock (sync)
          dirty = true;
        return false;
      }
    }

    /// <summary>The periodic job: prunes old sessions and saves if needed.</summary>
    public void Maintain() {
      bool pruned;
      lock (sync)
        pruned = log.Prune(clock());
      if (pruned) {
        lock (sync)
          dirty = true;
        Save();
        SessionsChanged?.Invoke(this, EventArgs.Empty);
      }
    }

    /// <summary>Deletes every recorded session.</summary>
    public void ResetData() {
      lock (sync) {
        log = new GameSessionLog { CreatedUtc = clock() };
        loadProblem = null;
        dirty = true;
      }
      Save();
      SessionsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>At exit, after the sensor thread stopped: keeps a session in progress, stops capture, saves.</summary>
    public bool Close() {
      GameSessionRecord? finished;
      lock (sync) {
        finished = End(clock());
        // Never apply a profile here: Close runs after the fans were handed
        // back and the hardware closed (see GameProfileSwitcher.Forget).
        switcher?.Forget();
      }
      if (finished != null) {
        lock (sync) {
          log.Add(finished);
          dirty = true;
        }
      }
      try {
        capture.Stop();
      } catch (Exception) {
      }
      return Save();
    }

    public void Dispose() {
      capture.Dispose();
    }
  }
}
