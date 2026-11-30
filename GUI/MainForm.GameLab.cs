/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.GameLab;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Game lab in the application: the service samples on the sensor thread
  /// after every update (a foreground check a second; the event session
  /// only while a game is found), the page drills in from the overview's
  /// "Playing" chip, the ⋯ menu and Settings › Game lab, the overlay gets
  /// its frame-rate line, and the fan profile follows games when the user
  /// asks for it.
  /// </summary>
  partial class MainForm {

    private GameLabService? gameLab;
    private GameLabPanel? gameLabPage;
    private Task? gameLabLoad;
    private volatile bool gameLabLoaded;
    private volatile bool gameLabSessionsStale = true;
    private int gameLabChangeQueued;
    private string? gameChipText;
    private double gameChipFps = double.NaN;

    /// <summary>Called from InitializePages after InitializeExtras, before sensor polling starts.</summary>
    private void InitializeGameLab() {
      GameLabService service = new GameLabService(computer, settings, AppDataPaths.Root);
      gameLab = service;
      service.Power = () => energy?.Current;
      service.ThrottleEpisodes = (start, end) => throttleLog?.EpisodesBetween(start, end) ?? 0;
      service.AttachFanProfiles(new GameFanTarget(this));
      if (integrations != null)
        integrations.GameLine = service.OverlayLine;

      gameLabLoad = Task.Run(() => {
        RunExtras("Game lab", () => {
          service.Load();
          Warn("Game lab", service.LoadProblem);
        });
        gameLabLoaded = true;
      });

      GameLabPanel page = new GameLabPanel {
        Dock = DockStyle.Fill,
        Theme = uiTheme,
        Visible = false
      };
      gameLabPage = page;
      page.BackClicked += delegate { ShowPage(currentPage); };
      page.SettingsRequested += delegate { ShowSettings(SettingsCategories.GameLab); };
      page.TurnOnRequested += delegate {
        service.Mode = CaptureMode.Automatic;
        page.ShowLive(service.Live);
      };
      SuspendLayout();
      Controls.Add(page);
      // Index 0 docks last, below the navigation bar.
      Controls.SetChildIndex(page, 0);
      ResumeLayout(true);

      service.SessionsChanged += OnGameLabSessionsChanged;
      overview.GameStatus = () => GameChip(service.Live);
      overview.GameRequested += delegate { ShowGameLab(); };
      // The module of the same name: present while a game runs, placed by the layout
      // (right after the graphics card in the Gaming profile).
      overview.AddModule(ModuleKeys.GameLab, () => service.Live.Playing,
        () => GameLabOverviewModule.Build(service.Live), ShowGameLab);

      // After the sensor thread has stopped (MainForm_FormClosed runs first).
      FormClosed += delegate {
        try {
          gameLabLoad?.Wait(TimeSpan.FromSeconds(5));
        } catch (AggregateException) {
        }
        if (!gameLabLoaded) {
          ApplicationLog.Warning("Game lab: the sessions were not saved: they were still loading when the " +
            "application closed.");
          service.Dispose();
          return;
        }
        if (!service.Close())
          ApplicationLog.Warning("Game lab: the sessions could not be saved.");
      };
    }

    /// <summary>"Playing · 92 FPS" while a game runs; made again only when the whole number changes.</summary>
    private string? GameChip(GameLabLive live) {
      if (!live.Playing)
        return null;
      double fps = Math.Round(live.Fps);
      if (gameChipText == null || fps != gameChipFps) {
        gameChipFps = fps;
        gameChipText = "Playing  ·  " + GameLabText.Fps(live.Fps) + " FPS";
      }
      return gameChipText;
    }

    /// <summary>The Game lab page while it is showing, for ShowPage to leave from.</summary>
    private Control? VisibleGameLabPage {
      get { return gameLabPage != null && gameLabPage.Visible ? gameLabPage : null; }
    }

    /// <summary>Opens Game lab over the current page.</summary>
    private void ShowGameLab() {
      GameLabPanel? page = gameLabPage;
      GameLabService? service = gameLab;
      if (page == null || service == null)
        return;
      BringWindowForward();
      page.BackText = currentPage < navigation.Tabs.Length ? navigation.Tabs[currentPage] : "Back";
      RefreshGameLabSessions(true);
      page.ShowLive(service.Live);
      if (!page.Visible) {
        ViewTransition.Switch(CurrentView, page, true);
      }
      page.Focus();
    }

    /// <summary>After each sensor update: the live figures while the page is on screen.</summary>
    private void UpdateGameLabPage() {
      GameLabPanel? page = gameLabPage;
      GameLabService? service = gameLab;
      if (page == null || service == null || !page.Visible || !Animator.IsOnScreen(page))
        return;
      page.ShowLive(service.Live);
      if (gameLabSessionsStale)
        RefreshGameLabSessions(false);
    }

    private void RefreshGameLabSessions(bool force) {
      GameLabPanel? page = gameLabPage;
      GameLabService? service = gameLab;
      if (page == null || service == null || (!force && !gameLabSessionsStale))
        return;
      if (gameLabLoad != null && !gameLabLoad.IsCompleted)
        return;
      gameLabSessionsStale = false;
      page.ShowSessions(service.Sessions);
    }

    /// <summary>Raised on the sensor thread or the thread pool; coalesced into one UI update.</summary>
    private void OnGameLabSessionsChanged(object? sender, EventArgs e) {
      gameLabSessionsStale = true;
      if (Interlocked.Exchange(ref gameLabChangeQueued, 1) == 1)
        return;
      void Apply() {
        Volatile.Write(ref gameLabChangeQueued, 0);
        if (!IsDisposed && gameLabPage != null && gameLabPage.Visible)
          RefreshGameLabSessions(false);
      }
      if (!UiThread.Redirect(Apply))
        Apply();
    }

    // ---- the game fan profile -------------------------------------------------------------

    /// <summary>The fan profiles for Game lab: read anywhere, applied on the UI thread through FanControlService.</summary>
    private sealed class GameFanTarget : IFanProfileTarget {
      private readonly MainForm form;

      public GameFanTarget(MainForm form) {
        this.form = form;
      }

      public bool FanControlEnabled {
        get { return FanControlSettings.IsEnabled(form.settings); }
      }

      public FanProfileKind? ActiveProfile {
        get { return form.FanService.Profiles.Active; }
      }

      public void ApplyProfile(FanProfileKind kind) {
        void Apply() {
          if (form.IsDisposed)
            return;
          ApplicationLog.Info("Game lab: fan profile " + FanProfileStore.DisplayName(kind) + " (game profile switch).");
          form.FanService.ApplyProfile(kind);
        }
        if (!UiThread.Redirect(Apply))
          Apply();
      }
    }

    // ---- settings -----------------------------------------------------------------------

    private static readonly string[] ProfileNames = { "Silent", "Balanced", "Performance" };

    private void BuildGameLabSettings(SettingsPanel page) {
      GameLabService? service = gameLab;
      if (service == null)
        return;
      SettingsSection capture = page.AddSection("Frame rate capture",
        "Reads Windows' own graphics events, the method PresentMon uses: nothing is injected into games, and nothing " +
        "runs at the desktop. Needs OHM Bench to run as administrator. Stays on this PC.");
      capture.AddChoice("Capture", "Automatic starts when a game is found and stops after it. Always captures any " +
        "program that draws frames.", new[] { "Automatic", "Always", "Off" },
        () => (int)service.Mode, index => service.Mode = (CaptureMode)index);
      capture.KeywordsForLastRow("fps frame rate presentmon etw");
      capture.AddInfo("Status", () => DescribeGameLab(service));
      capture.AddButton("Game lab page", "The live frame rate, every game played and each session in depth.", "Open",
        ShowGameLab);

      SettingsSection detection = page.AddSection("Which programs are games",
        "A program counts as a game when its window fills the screen (full screen or borderless) and it draws 20 " +
        "frames a second or more. Browsers, video players and Windows itself never count.");
      ModernTextField games = new ModernTextField { Text = service.GameList, Placeholder = "game.exe; other.exe", TextAlign = HorizontalAlignment.Left, LogicalWidth = 260 };
      games.TextChanged += delegate { service.GameList = games.Text; };
      detection.AddEditor("Always games", "File names, separated by semicolons. Counted even in a window.", games);
      detection.KeywordsForLastRow("exe list windowed");
      ModernTextField ignored = new ModernTextField { Text = service.IgnoreList, Placeholder = "player.exe", TextAlign = HorizontalAlignment.Left, LogicalWidth = 260 };
      ignored.TextChanged += delegate { service.IgnoreList = ignored.Text; };
      detection.AddEditor("Never games", "Programs that fill the screen but are not games, such as a video player.",
        ignored);

      SettingsSection overlayRows = page.AddSection("In-game overlay",
        "With RivaTuner Statistics Server and Settings › Integrations › In-game overlay on.");
      overlayRows.AddToggle("Show frame rate in the overlay",
        "Adds \"FPS 92  1% 61  10.9ms\" above the sensors while a game runs. Turn off if RivaTuner already shows its " +
        "own frame rate.", () => service.OverlayEnabled, value => service.OverlayEnabled = value);
      overlayRows.KeywordsForLastRow("rtss rivatuner osd");

      SettingsSection profile = page.AddSection("Game fan profile",
        "Stronger cooling while a game runs and the quiet profile at the desktop, switched 30 seconds after a game " +
        "starts or ends. Uses the profiles of the Fans page and only works while fan control is on.");
      profile.AddToggle("Switch fan profile for games", null, () => service.ProfileSwitchEnabled,
        value => service.ProfileSwitchEnabled = value, () => FanControlSettings.IsEnabled(settings));
      profile.KeywordsForLastRow("fan profile performance silent automatic");
      profile.AddChoice("While a game runs", null, ProfileNames, () => (int)service.GameProfile,
        index => service.GameProfile = (FanProfileKind)index);
      profile.AddChoice("At the desktop", null, ProfileNames, () => (int)service.DesktopProfile,
        index => service.DesktopProfile = (FanProfileKind)index);
      profile.AddInfo("Fan control", () => FanControlSettings.IsEnabled(settings)
        ? "On. The game profile switch may change fan speeds."
        : "Off (Settings › Fans), so the game profile switch does nothing.");

      SettingsSection data = page.AddSection("Recorded sessions", "In game-sessions.json, for two years.");
      data.AddButton("Recorded sessions", "Deletes every recorded game session. Settings are kept.", "Delete…", ResetGameLabData);
    }

    private static string DescribeGameLab(GameLabService service) {
      GameLabLive live = service.Live;
      if (live.Mode == CaptureMode.Off)
        return "Off. Recorded sessions are kept.";
      switch (live.Capture) {
        case CaptureState.NeedsAdministrator:
          return "Needs administrator rights: start OHM Bench as administrator.";
        case CaptureState.Unavailable:
          return live.CaptureProblem ?? "Not available on this PC.";
      }
      if (live.Playing)
        return "Capturing " + live.GameName + " at " + GameLabText.Fps(live.Fps) + " FPS.";
      if (live.Checking != null)
        return "Checking " + live.Checking + ".";
      int count = service.Sessions.Count;
      return "Waiting for a game. " + (count == 0 ? "No sessions recorded yet."
        : count == 1 ? "1 session recorded." : count.ToString(System.Globalization.CultureInfo.CurrentCulture) +
          " sessions recorded.");
    }

    private void ResetGameLabData() {
      GameLabService? service = gameLab;
      if (service != null && ModernMessage.Confirm(this, "Delete the game sessions?", "Every recorded game session is " +
        "deleted. This cannot be undone.", "Delete"))
        RunExtras("Game lab", service.ResetData);
    }

    /// <summary>Esc or Alt+Left on the Game lab page returns to where it was opened.</summary>
    private bool ProcessGameLabKey(Keys keyData) {
      if (VisibleGameLabPage == null)
        return false;
      if (keyData == Keys.Escape || keyData == (Keys.Alt | Keys.Left)) {
        ShowPage(currentPage);
        return true;
      }
      return false;
    }
  }
}
