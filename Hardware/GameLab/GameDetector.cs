/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.GameLab {

  /// <summary>The window in the foreground, as the game detection sees it.</summary>
  public sealed class ForegroundWindow {
    public int ProcessId { get; set; }
    /// <summary>"game.exe"; null when the process could not be asked.</summary>
    public string? ExeName { get; set; }
    /// <summary>The full path of the executable, for its display name; never stored.</summary>
    public string? Path { get; set; }
    /// <summary>The window covers its whole monitor: full screen or borderless.</summary>
    public bool CoversMonitor { get; set; }
  }

  /// <summary>A game being played.</summary>
  public sealed class DetectedGame {
    public int ProcessId { get; set; }
    public string ExeName { get; set; } = "";
    public string? Path { get; set; }
    public string DisplayName { get; set; } = "";
    public DateTime StartUtc { get; set; }
    public DateTime LastActiveUtc { get; set; }
    /// <summary>In the user's list of games rather than found by the heuristic.</summary>
    public bool Listed { get; set; }
  }

  internal enum DetectorEvent {
    None,
    Started,
    Ended
  }

  /// <summary>
  /// Decides when a game is being played, once a second, from the window in
  /// the foreground and how fast it presents frames.
  ///
  /// <para>A program becomes a <b>candidate</b> when its window is in the
  /// foreground and covers the whole monitor (full screen or borderless), or
  /// when it is in the user's list of games. Only then is frame capture
  /// started, so nothing runs at the desktop. A candidate is a <b>game</b>
  /// once it presents at least 20 frames per second for 5 seconds (any rate
  /// for 2 seconds when listed); a candidate that does not is set aside for
  /// ten minutes. The game ends when its process exits, or after a minute
  /// in which it neither presented nor was in the foreground.</para>
  ///
  /// <para>Never a game: OHM Bench itself, the desktop and shell (Explorer,
  /// the compositor DWM), browsers and video players (they play full-screen
  /// video at 24 to 60 frames per second), remote desktops and virtual
  /// machines, and anything in the user's "not a game" list. The user's list
  /// of games wins over the built-in exclusions.</para>
  /// </summary>
  internal sealed class GameDetector {

    public const double MinGameFps = 20;
    public const double ConfirmSeconds = 5;
    public const double ListedConfirmSeconds = 2;
    public const double GiveUpSeconds = 20;
    public const double EndAfterSeconds = 60;
    public static readonly TimeSpan RejectFor = TimeSpan.FromMinutes(10);

    /// <summary>Programs that are never games, by file name.</summary>
    public static readonly IReadOnlySet<string> BuiltInExcluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
      // Windows shell and compositor
      "dwm.exe", "explorer.exe", "ShellExperienceHost.exe", "StartMenuExperienceHost.exe", "SearchHost.exe",
      "SearchApp.exe", "TextInputHost.exe", "LockApp.exe", "LogonUI.exe", "ApplicationFrameHost.exe",
      "SystemSettings.exe", "Taskmgr.exe", "ScreenClippingHost.exe", "SnippingTool.exe",
      // browsers
      "chrome.exe", "msedge.exe", "firefox.exe", "opera.exe", "brave.exe", "vivaldi.exe", "iexplore.exe",
      "arc.exe", "waterfox.exe", "librewolf.exe", "chromium.exe", "yandex.exe", "thorium.exe", "zen.exe",
      // video players and streaming
      "vlc.exe", "mpc-hc.exe", "mpc-hc64.exe", "mpc-be.exe", "mpc-be64.exe", "PotPlayer.exe", "PotPlayer64.exe",
      "PotPlayerMini.exe", "PotPlayerMini64.exe", "mpv.exe", "wmplayer.exe", "Video.UI.exe",
      "Microsoft.Media.Player.exe", "kodi.exe", "plex.exe", "Plex HTPC.exe", "Spotify.exe", "obs64.exe",
      "steamwebhelper.exe",
      // calls, slides, remote desktops and virtual machines
      "Discord.exe", "Teams.exe", "ms-teams.exe", "Zoom.exe", "POWERPNT.EXE", "mstsc.exe", "msrdc.exe",
      "vmconnect.exe", "VirtualBoxVM.exe", "vmware-vmx.exe", "vmware.exe", "parsecd.exe", "Moonlight.exe",
      // OHM Bench (OpenHardwareMonitor.exe up to 1.1.2)
      "OHMBench.exe", "OpenHardwareMonitor.exe"
    };

    private readonly int ownProcessId;
    private readonly HashSet<string> games = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> rejected = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
    private ForegroundWindow? candidate;
    private DateTime candidateSinceUtc;
    private DateTime? aboveSinceUtc;

    public GameDetector(int ownProcessId) {
      this.ownProcessId = ownProcessId;
    }

    public DetectedGame? Game { get; private set; }

    /// <summary>The program being checked, or null.</summary>
    public ForegroundWindow? Candidate {
      get { return candidate; }
    }

    /// <summary>Whether frame capture should run: a game, or a candidate to check.</summary>
    public bool WantsCapture {
      get { return Game != null || candidate != null; }
    }

    /// <summary>The game that just ended (set by a step that returns <see cref="DetectorEvent.Ended"/>).</summary>
    public DetectedGame? EndedGame { get; private set; }

    /// <summary>Sets the user's lists: exe names separated by semicolons, commas or new lines.</summary>
    public void SetLists(string? gameList, string? ignoreList) {
      games.Clear();
      ignored.Clear();
      foreach (string name in ParseList(gameList))
        games.Add(name);
      foreach (string name in ParseList(ignoreList))
        ignored.Add(name);
      rejected.Clear();
    }

    public static IEnumerable<string> ParseList(string? text) {
      if (string.IsNullOrWhiteSpace(text))
        yield break;
      foreach (string part in text!.Split(new[] { ';', ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)) {
        string name = part.Trim().Trim('"');
        int slash = name.LastIndexOfAny(new[] { '\\', '/' });
        if (slash >= 0)
          name = name.Substring(slash + 1);
        if (name.Length == 0 || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
          continue;
        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
          name += ".exe";
        yield return name;
      }
    }

    public bool IsListed(string? exe) {
      return exe != null && games.Contains(exe);
    }

    /// <summary>Why a program is never treated as a game, or null when it may be one.</summary>
    public string? Exclusion(ForegroundWindow? window) {
      if (window == null)
        return "nothing in the foreground";
      if (window.ProcessId == ownProcessId || window.ProcessId <= 4)
        return "OHM Bench or Windows itself";
      string? exe = window.ExeName;
      if (exe == null)
        return "a program OHM Bench cannot see";
      if (games.Contains(exe))
        return null;
      if (ignored.Contains(exe))
        return "in your list of programs that are not games";
      if (BuiltInExcluded.Contains(exe))
        return "a browser, video player or part of Windows";
      return null;
    }

    /// <summary>One step, about once a second.</summary>
    public DetectorEvent Step(ForegroundWindow? window, Func<int, double> presentRate, Func<int, bool> isRunning,
      Func<int, string, string?, string> displayName, DateTime now) {
      EndedGame = null;
      DetectedGame? game = Game;
      if (game != null) {
        bool alive = isRunning(game.ProcessId);
        if (alive && (presentRate(game.ProcessId) >= 1 || window?.ProcessId == game.ProcessId))
          game.LastActiveUtc = now;
        if (!alive || (now - game.LastActiveUtc).TotalSeconds >= EndAfterSeconds) {
          Game = null;
          EndedGame = game;
          candidate = null;
          return DetectorEvent.Ended;
        }
        candidate = null;
        return DetectorEvent.None;
      }

      foreach (string key in new List<string>(rejected.Keys))
        if (rejected[key] <= now)
          rejected.Remove(key);

      bool eligible = window != null && Exclusion(window) == null && !rejected.ContainsKey(window.ExeName!) &&
        (window.CoversMonitor || games.Contains(window.ExeName!));
      if (!eligible) {
        candidate = null;
        aboveSinceUtc = null;
        return DetectorEvent.None;
      }
      if (candidate == null || candidate.ProcessId != window!.ProcessId) {
        // A copy: the probe reuses its object.
        candidate = new ForegroundWindow {
          ProcessId = window!.ProcessId,
          ExeName = window.ExeName,
          Path = window.Path,
          CoversMonitor = window.CoversMonitor
        };
        candidateSinceUtc = now;
        aboveSinceUtc = null;
      }
      bool listed = games.Contains(window!.ExeName!);
      double rate = presentRate(window.ProcessId);
      double threshold = listed ? 1 : MinGameFps;
      if (rate >= threshold) {
        aboveSinceUtc ??= now;
        if ((now - aboveSinceUtc.Value).TotalSeconds >= (listed ? ListedConfirmSeconds : ConfirmSeconds)) {
          Game = new DetectedGame {
            ProcessId = window.ProcessId,
            ExeName = window.ExeName!,
            Path = window.Path,
            DisplayName = displayName(window.ProcessId, window.ExeName!, window.Path),
            StartUtc = aboveSinceUtc.Value,
            LastActiveUtc = now,
            Listed = listed
          };
          candidate = null;
          aboveSinceUtc = null;
          return DetectorEvent.Started;
        }
      } else {
        aboveSinceUtc = null;
      }
      if ((now - candidateSinceUtc).TotalSeconds >= GiveUpSeconds) {
        rejected[window.ExeName!] = now + RejectFor;
        candidate = null;
      }
      return DetectorEvent.None;
    }

    /// <summary>Ends the game at once (capture turned off, the application closing).</summary>
    public DetectedGame? EndNow() {
      DetectedGame? game = Game;
      Game = null;
      candidate = null;
      return game;
    }
  }
}
