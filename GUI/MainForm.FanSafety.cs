/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.IO;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.FanSafety;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Fan safety when things go wrong: the watchdog process that hands the
  /// fans back if this process dies or stops responding, fans left under
  /// control by a crashed session, and the notices for a curve that lost its
  /// sensor. The logic is in Hardware/FanSafety; this only wires it up.
  /// </summary>
  partial class MainForm {

    private FanSafetyHost? fanSafety;

    /// <summary>Called from the constructor once fanCurves exists, before the sensor thread starts.</summary>
    private void InitializeFanSafety() {
      fanSafety = new FanSafetyHost(computer, AppDataPaths.Root, LaunchFanWatchdog);
      fanSafety.WatchdogTookOver += delegate {
        // On the sensor thread, under the hardware lock.
        FanSafetyHold.PauseAfterWatchdog(computer, fanCurves);
        BeginInvokeIfAlive(() => ShowFanPausedNotice(
          Tr("The app stopped responding for a while, so the fans were handed back to automatic control.")));
      };
      fanCurves.SourceLost += (sender, e) => BeginInvokeIfAlive(() => systemTray.ShowNotification(
        e.FullSpeed ? Tr("Fan at full speed") : Tr("Fan on automatic"),
        e.FullSpeed
          ? TrF("{0} stopped reporting, so {1} was set to full speed. Its curve takes over again when the sensor returns.",
            e.SourceName, e.FanName)
          : TrF("{0} stopped reporting, so {1} went back to automatic control. Its curve takes over again when the sensor returns.",
            e.SourceName, e.FanName),
        ToolTipIcon.Warning, () => ShowPage(2)));
      // One of several temperatures a curve follows stopped reporting; the others still drive the fan.
      fanCurves.SourceIgnored += (sender, e) => BeginInvokeIfAlive(() => systemTray.ShowNotification(
        Tr("Fan curve source left out"), TrF("{0} stopped reporting, so {1}" +
        " follows its other temperatures for now, never slower than that sensor last asked for. It joins again " +
        "when the sensor returns.", e.SourceName, e.FanName),
        ToolTipIcon.Info, () => ShowPage(2)));
      // Not disposed on close: the shared memory must outlive EndClean until
      // the process ends, and Windows frees it then.
    }

    /// <summary>Starts the watchdog without a living parent (see FanWatchdog.LaunchFlag).</summary>
    private IFanWatchdogProcess? LaunchFanWatchdog(string token) {
      string? executable = Environment.ProcessPath;
      // Not under "dotnet" (tests, tools): the watchdog is this executable.
      if (executable == null || !string.Equals(Path.GetExtension(executable), ".exe",
          StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
        return null;
      FanSafetyHost? host = fanSafety;
      if (host == null)
        return null;
      int previous = host.WatchdogProcessId;
      System.Diagnostics.Process? launcher = FanWatchdog.StartDetached(executable, Environment.ProcessId, token);
      return launcher == null ? null : new DetachedFanWatchdogProcess(launcher, () => host.WatchdogProcessId, previous);
    }

    /// <summary>On the sensor thread, under the lock, right after the hardware opened.</summary>
    private void RestoreFansAfterOpen() {
      try {
        FanSafetyStartup.RestoreAfterOpen(computer, Program.FanStartup, AppDataPaths.Root);
      } catch (Exception ex) {
        ApplicationLog.Error("Handing back the fans of the last session failed.", ex);
      }
    }

    /// <summary>Once the window runs: say so when this start handed fans back or paused fan control.</summary>
    private void AnnounceFanStartup() {
      FanStartupDecision decision = Program.FanStartup;
      if (!decision.FansWereControlled || !decision.Hold || !FanSafetyHold.IsActive)
        return;
      ShowFanPausedNotice(Tr("The app did not close properly last time, so the fans are on automatic control."));
    }

    private void ShowFanPausedNotice(string why) {
      systemTray.ShowNotification(Tr("Fans on automatic"), why + " " +
        Tr("Click here, or turn fan control on in Settings, to use your fan settings again."),
        ToolTipIcon.Warning, () => {
          if (FanSafetyHold.IsActive)
            FanControlEnabled = true;
          ShowPage(2);
        });
    }

    /// <summary>The one setting, under Settings › Fan control.</summary>
    private void BuildFanSafetySettings(SettingsSection fans) {
      fans.AddToggle("Use saved fan settings after a crash",
        "When off, fans stay on automatic control after the app closed unexpectedly, " +
        "until you turn fan control on again.",
        () => settings.GetValue(FanSafetyStartup.ApplySavedKey, "false") == "true",
        value => settings.SetValue(FanSafetyStartup.ApplySavedKey, value ? "true" : "false"));
      fans.KeywordsForLastRow("fan crash watchdog safety automatic");
    }
  }
}
