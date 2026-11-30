/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using OpenHardwareMonitor.Hardware.Integrations;

namespace OpenHardwareMonitor.Hardware.Alerts {

  /// <summary>A Windows system sound.</summary>
  public enum AlertSound {
    None,
    /// <summary>Windows' "Asterisk" sound, a gentle chime.</summary>
    Chime,
    /// <summary>Windows' "Exclamation" sound.</summary>
    Warning,
    /// <summary>Windows' "Critical Stop" sound.</summary>
    Critical
  }

  /// <summary>What happens to the PC after an alert, after a 60-second countdown that can be cancelled.</summary>
  public enum AlertPowerAction {
    None,
    Sleep,
    ShutDown
  }

  /// <summary>
  /// What an alert does besides its notification. Immutable. A program is
  /// allowed only on rules the user made, and is stored encrypted for this
  /// Windows user (DPAPI), so a settings file copied from another user or
  /// PC, or edited by hand, cannot make Open Hardware Monitor run anything.
  /// </summary>
  public sealed class AlertActions : IEquatable<AlertActions> {

    public static readonly AlertActions None = new AlertActions(AlertSound.None, null, null, AlertPowerAction.None);

    public AlertActions(AlertSound sound, string? programPath, string? programArguments, AlertPowerAction power) {
      Sound = Enum.IsDefined(typeof(AlertSound), sound) ? sound : AlertSound.None;
      ProgramPath = string.IsNullOrWhiteSpace(programPath) ? null : programPath!.Trim();
      ProgramArguments = ProgramPath == null || string.IsNullOrWhiteSpace(programArguments)
        ? null : programArguments!.Trim();
      Power = Enum.IsDefined(typeof(AlertPowerAction), power) ? power : AlertPowerAction.None;
    }

    public AlertSound Sound { get; }
    public string? ProgramPath { get; }
    public string? ProgramArguments { get; }
    public AlertPowerAction Power { get; }

    /// <summary>
    /// True when a program was stored but could not be decrypted (another
    /// user or PC, or a damaged entry): it will not run until set again.
    /// </summary>
    public bool ProgramUnreadable { get; private set; }

    public bool IsEmpty {
      get { return Sound == AlertSound.None && ProgramPath == null && Power == AlertPowerAction.None; }
    }

    /// <summary>The same actions without a program (for built-in rules).</summary>
    public AlertActions WithoutProgram() {
      return ProgramPath == null ? this : new AlertActions(Sound, null, null, Power);
    }

    public static string SoundKey(AlertSound sound) {
      switch (sound) {
        case AlertSound.Chime: return "chime";
        case AlertSound.Warning: return "warning";
        case AlertSound.Critical: return "critical";
        default: return "none";
      }
    }

    public static string PowerKey(AlertPowerAction power) {
      switch (power) {
        case AlertPowerAction.Sleep: return "sleep";
        case AlertPowerAction.ShutDown: return "shutdown";
        default: return "none";
      }
    }

    /// <summary>
    /// Fields for a settings string: "sound=chime;power=sleep;run=dpapi:…",
    /// empty when there is nothing. <paramref name="protect"/> encrypts the
    /// program (DPAPI in the application; tests pass their own).
    /// </summary>
    public string Serialize(Func<string, string>? protect = null) {
      string text = "";
      if (Sound != AlertSound.None)
        text += ";sound=" + SoundKey(Sound);
      if (Power != AlertPowerAction.None)
        text += ";power=" + PowerKey(Power);
      if (ProgramPath != null) {
        string command = ProgramPath + "\n" + (ProgramArguments ?? "");
        text += ";run=" + (protect ?? SecretProtector.Protect)(command);
      }
      return text.Length > 0 ? text.Substring(1) : "";
    }

    /// <summary>
    /// Reads the fields written by <see cref="Serialize"/> from a parsed
    /// settings string; unknown values become none.
    /// </summary>
    public static AlertActions Parse(string? sound, string? power, string? run,
      Func<string, string?>? unprotect = null) {
      AlertSound s = AlertSound.None;
      switch (sound) {
        case "chime": s = AlertSound.Chime; break;
        case "warning": s = AlertSound.Warning; break;
        case "critical": s = AlertSound.Critical; break;
      }
      AlertPowerAction p = AlertPowerAction.None;
      switch (power) {
        case "sleep": p = AlertPowerAction.Sleep; break;
        case "shutdown": p = AlertPowerAction.ShutDown; break;
      }
      string? path = null, arguments = null;
      bool unreadable = false;
      if (!string.IsNullOrEmpty(run)) {
        string? command = (unprotect ?? SecretProtector.Unprotect)(run!);
        if (command == null) {
          unreadable = true;
        } else {
          int newline = command.IndexOf('\n');
          path = newline < 0 ? command : command.Substring(0, newline);
          arguments = newline < 0 ? null : command.Substring(newline + 1);
        }
      }
      return new AlertActions(s, path, arguments, p) { ProgramUnreadable = unreadable };
    }

    /// <summary>Plain words, for a rule's line: "Sound, then sleep".</summary>
    public string Describe() {
      string text = "";
      if (Sound != AlertSound.None)
        text = Tr("plays a sound");
      if (ProgramPath != null)
        text += (text.Length > 0 ? ", " : "") + TrF("runs {0}", System.IO.Path.GetFileName(ProgramPath));
      if (Power == AlertPowerAction.Sleep)
        text += (text.Length > 0 ? ", " : "") + Tr("puts the PC to sleep");
      else if (Power == AlertPowerAction.ShutDown)
        text += (text.Length > 0 ? ", " : "") + Tr("shuts the PC down");
      if (text.Length == 0)
        return Tr("Notification only");
      return TrF("Also {0}", text);
    }

    public bool Equals(AlertActions? other) {
      return other != null && Sound == other.Sound && Power == other.Power &&
        ProgramPath == other.ProgramPath && ProgramArguments == other.ProgramArguments;
    }

    public override bool Equals(object? obj) {
      return Equals(obj as AlertActions);
    }

    public override int GetHashCode() {
      return HashCode.Combine(Sound, Power, ProgramPath, ProgramArguments);
    }
  }

  /// <summary>What the application does for an alert's actions; a fake in tests.</summary>
  public interface IAlertActionHost {
    void PlaySound(AlertSound sound);
    /// <summary>Starts a program the user chose. Must not throw.</summary>
    void RunProgram(string path, string? arguments);
    /// <summary>Starts the 60-second countdown to sleep or shut down, which the user can cancel.</summary>
    void RequestPower(AlertPowerAction action, string reason);
  }

  /// <summary>
  /// Runs a rule's actions when its alert is raised: at most once per alert
  /// episode, and not again inside the notification cooldown, because it
  /// acts on <see cref="AlertRecord.Notify"/> for raised alerts only (an
  /// escalation or a recovery runs nothing). Paused notifications silence
  /// the sound but not a program or a power action, which protect the PC.
  /// </summary>
  public sealed class AlertActionRunner {

    private readonly AlertEngine engine;
    private readonly IAlertActionHost host;

    public AlertActionRunner(AlertEngine engine, IAlertActionHost host) {
      this.engine = engine ?? throw new ArgumentNullException(nameof(engine));
      this.host = host ?? throw new ArgumentNullException(nameof(host));
    }

    /// <summary>Returns the actions it ran (for the log), or null.</summary>
    public AlertActions? Handle(AlertRecord record, bool notificationsPaused) {
      if (record == null || record.Kind != AlertKind.Raised || !record.Notify)
        return null;
      AlertActions actions = engine.ActionsFor(record);
      if (actions.IsEmpty)
        return null;
      if (actions.Sound != AlertSound.None && !notificationsPaused)
        host.PlaySound(actions.Sound);
      // Only a user's own rule carries a program (ActionsFor drops it otherwise).
      if (actions.ProgramPath != null)
        host.RunProgram(actions.ProgramPath, actions.ProgramArguments);
      if (actions.Power != AlertPowerAction.None)
        host.RequestPower(actions.Power, record.Title);
      return actions;
    }
  }

  /// <summary>The cancellable countdown before sleep or shut down.</summary>
  public sealed class PowerCountdown {

    public static readonly TimeSpan DefaultLength = TimeSpan.FromSeconds(60);

    private readonly DateTime dueUtc;

    public PowerCountdown(AlertPowerAction action, DateTime startUtc, TimeSpan length) {
      if (action == AlertPowerAction.None)
        throw new ArgumentOutOfRangeException(nameof(action));
      Action = action;
      dueUtc = startUtc + length;
    }

    public AlertPowerAction Action { get; }
    public bool Cancelled { get; private set; }

    public void Cancel() {
      Cancelled = true;
    }

    public TimeSpan Remaining(DateTime nowUtc) {
      TimeSpan left = dueUtc - nowUtc;
      return left < TimeSpan.Zero ? TimeSpan.Zero : left;
    }

    /// <summary>True once the time is up and it was not cancelled.</summary>
    public bool IsDue(DateTime nowUtc) {
      return !Cancelled && nowUtc >= dueUtc;
    }

    /// <summary>"Shutting down in 42 s".</summary>
    public string Describe(DateTime nowUtc) {
      int seconds = (int)Math.Ceiling(Remaining(nowUtc).TotalSeconds);
      string n = seconds.ToString(CultureInfo.CurrentCulture);
      return Action == AlertPowerAction.Sleep ? TrF("Going to sleep in {0} s", n) : TrF("Shutting down in {0} s", n);
    }
  }
}
