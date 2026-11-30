/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.LowLevel;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The welcome on the first start and "what is new" after an update. The
  /// welcome waits until the window is shown (a start in the notification
  /// area keeps it for later); what is new is only offered, as a notice on
  /// the overview and through the "updated" notification.
  /// </summary>
  partial class MainForm {

    private Introduction introduction = null!;

    /// <summary>Called from InitializePages, once the overview and the settings exist.</summary>
    private void InitializeIntroduction() {
      introduction = Introduction.Evaluate(settings, Application.ProductVersion,
        settings.Contains("mainForm.Location.X"),
        Program.PendingUpdate == PendingUpdateState.FirstStart);
      if (introduction.ShowWhatsNew)
        OfferWhatsNew();
      else
        OfferWindowsLanguage(); // MainForm.Language.cs
      if (!introduction.ShowWelcome)
        return;
      // The window may start hidden in the notification area or minimized;
      // the welcome waits until it is really on screen.
      void ShowOnce(object? sender, EventArgs e) {
        if (!Visible || WindowState == FormWindowState.Minimized || IsDisposed)
          return;
        VisibleChanged -= ShowOnce;
        Resize -= ShowOnce;
        // After the first paint, so the welcome opens over a finished window.
        BeginInvoke((Action)(() => {
          if (introduction.ShowWelcome && !IsDisposed)
            ShowWelcome();
        }));
      }
      VisibleChanged += ShowOnce;
      Resize += ShowOnce;
      ShowOnce(this, EventArgs.Empty);
    }

    private void ShowWelcome() {
      WelcomeDialog.Bindings bindings = new WelcomeDialog.Bindings {
        GetTheme = () => theme.Value,
        SetTheme = value => theme.Value = value,
        GetFahrenheit = () => unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit,
        SetFahrenheit = value => {
          if (value)
            fahrenheitMenuItem_Click(this, EventArgs.Empty);
          else
            celsiusMenuItem_Click(this, EventArgs.Empty);
        },
        GetUpdateChecks = () => updateChecker.AutomaticChecks,
        SetUpdateChecks = value => updateChecker.AutomaticChecks = value,
        FullAccess = () => HardwareAccess.Tier == AccessTier.Deep,
        SetUpFullAccess = owner => {
          using (PawnIoSetupDialog dialog = new PawnIoSetupDialog(uiTheme)) {
            dialog.ShowDialog(owner);
            return dialog.RestartRequested;
          }
        }
      };
      if (startupManager.IsAvailable) {
        bindings.GetAutoStart = () => autoStart.Value;
        bindings.SetAutoStart = value => autoStart.Value = value;
      }
      bool restart;
      using (WelcomeDialog dialog = new WelcomeDialog(uiTheme, bindings)) {
        dialog.ShowDialog(this);
        restart = dialog.RestartRequested;
      }
      introduction.MarkWelcomeSeen();
      settingsPage?.RefreshValues();
      if (restart)
        RestartAsAdministrator();
    }

    /// <summary>A notice on the overview; nothing opens unasked over the user's work.</summary>
    private void OfferWhatsNew() {
      string version = introduction.Running.ToString();
      int count = introduction.Highlights.Count;
      // English runs the title into the sentence in lower case; other languages keep its
      // capitals (German nouns).
      string first = count == 0 ? "" : Translations.Current.IsSource
        ? introduction.Highlights[0].Title.ToLowerInvariant() : Tr(introduction.Highlights[0].Title);
      overview.ShowNotice(Tr("Updated"),
        count == 0 ? TrF("Version {0} is installed.", version)
          : count == 1 ? TrF("Version {0} is installed: {1}.", version, first)
          : TrF("Version {0} is installed: {1}, and more.", version, first),
        Tr("What is new"), ShowWhatsNew, introduction.MarkWhatsNewSeen);
    }

    private void ShowWhatsNew() {
      if (!Visible)
        Visible = true;
      if (WindowState == FormWindowState.Minimized)
        WindowState = FormWindowState.Normal;
      Activate();
      introduction.MarkWhatsNewSeen();
      overview.HideNotice();
      using (WhatsNewDialog dialog = new WhatsNewDialog(uiTheme, introduction.Running.ToString(),
        introduction.Highlights, () => ShellLauncher.OpenUrl(ReleaseNotesUrl())))
        dialog.ShowDialog(this);
    }
  }
}
