/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;

namespace OpenHardwareMonitor.Hardware.GameLab {

  /// <summary>The fan profiles as the game profile switch sees them: the application's FanControlService, or a fake.</summary>
  public interface IFanProfileTarget {
    /// <summary>Whether the user lets OHM Bench control fans at all.</summary>
    bool FanControlEnabled { get; }
    FanProfileKind? ActiveProfile { get; }
    void ApplyProfile(FanProfileKind kind);
  }

  /// <summary>
  /// One-click game profile: a stronger fan profile while a game runs, the
  /// quiet one at the desktop, through the existing fan profiles.
  ///
  /// <para>Hysteresis: a game must run for 30 seconds before the game
  /// profile is applied, and the desktop profile returns 30 seconds after
  /// the game ended, so a launcher, a short menu or a quick restart of the
  /// game does not make the fans pump. Nothing happens unless the user
  /// turned the switch on and fan control is enabled. A profile the user
  /// chooses by hand during a game wins: the switch then leaves the fans
  /// alone until the next game.</para>
  /// </summary>
  public sealed class GameProfileSwitcher {

    public static readonly TimeSpan DefaultHysteresis = TimeSpan.FromSeconds(30);

    private readonly IFanProfileTarget target;
    private readonly TimeSpan hysteresis;
    private bool lastGame;
    private DateTime changedUtc;
    private bool hasState;
    /// <summary>Whether the game profile is what this switch last applied.</summary>
    private bool inGameProfile;
    private FanProfileKind? applied;

    public GameProfileSwitcher(IFanProfileTarget target) : this(target, DefaultHysteresis) {
    }

    public GameProfileSwitcher(IFanProfileTarget target, TimeSpan hysteresis) {
      this.target = target ?? throw new ArgumentNullException(nameof(target));
      this.hysteresis = hysteresis;
    }

    public bool Enabled { get; set; }
    public FanProfileKind GameProfile { get; set; } = FanProfileKind.Performance;
    public FanProfileKind DesktopProfile { get; set; } = FanProfileKind.Silent;

    /// <summary>Whether the game profile is on because of this switch.</summary>
    public bool GameProfileActive {
      get { return inGameProfile; }
    }

    /// <summary>Call about once a second with whether a game is running. Returns the profile applied, if any.</summary>
    public FanProfileKind? Update(bool gameRunning, DateTime nowUtc) {
      if (!hasState || gameRunning != lastGame) {
        lastGame = gameRunning;
        changedUtc = nowUtc;
        hasState = true;
      }
      if (!Enabled || !target.FanControlEnabled)
        return null;
      if (nowUtc - changedUtc < hysteresis)
        return null;
      if (gameRunning && !inGameProfile) {
        inGameProfile = true;
        return Apply(GameProfile);
      }
      if (!gameRunning && inGameProfile) {
        inGameProfile = false;
        // The user picked another profile during the game: theirs stays.
        if (applied.HasValue && target.ActiveProfile != applied)
          return null;
        return Apply(DesktopProfile);
      }
      return null;
    }

    private FanProfileKind? Apply(FanProfileKind kind) {
      applied = kind;
      if (target.ActiveProfile == kind)
        return null;
      target.ApplyProfile(kind);
      return kind;
    }

    /// <summary>
    /// At exit: forgets the game profile without applying anything. The
    /// application hands every fan back to the hardware as it closes, so a
    /// profile applied now would write to fans after that hand-back (and
    /// after the hardware closed), leaving a fixed speed with nothing to
    /// watch it.
    /// </summary>
    public void Forget() {
      inGameProfile = false;
      applied = null;
    }

    /// <summary>The switch was turned off: back to the desktop profile now, if the game profile is on because of it.</summary>
    public FanProfileKind? Release() {
      if (!inGameProfile)
        return null;
      inGameProfile = false;
      if (!target.FanControlEnabled || (applied.HasValue && target.ActiveProfile != applied))
        return null;
      return Apply(DesktopProfile);
    }
  }
}
