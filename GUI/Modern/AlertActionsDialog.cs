/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Media;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Alerts;

namespace OpenHardwareMonitor.GUI.Modern {

  internal static class AlertSounds {
    public static readonly string[] Names = { "None", "Chime", "Warning", "Critical" };

    public static void Play(AlertSound sound) {
      try {
        switch (sound) {
          case AlertSound.Chime: SystemSounds.Asterisk.Play(); break;
          case AlertSound.Warning: SystemSounds.Exclamation.Play(); break;
          case AlertSound.Critical: SystemSounds.Hand.Play(); break;
        }
      } catch (Exception) {
        // A missing sound scheme is not worth an error.
      }
    }
  }

  /// <summary>
  /// What one of your own alert rules does besides its notification: a
  /// sound, a program, sleep or shut down. A new or changed program is
  /// confirmed before it is stored. The rule can also be removed here.
  /// </summary>
  internal sealed class AlertActionsDialog : ModernDialog {

    private static readonly string[] PowerNames = { "Nothing", "Sleep", "Shut down" };

    private readonly CustomAlertRule rule;
    private readonly SettingsPanel sheet;
    private readonly ModernTextField program;
    private readonly ModernTextField arguments;
    private AlertSound sound;
    private AlertPowerAction power;

    public AlertActionsDialog(Theme theme, CustomAlertRule rule, string ruleTitle)
      : base(theme, Tr("Alert actions"), ruleTitle) {
      this.rule = rule;
      sound = rule.Actions.Sound;
      power = rule.Actions.Power;
      ClientSize = new Size(Px(640), Px(600));
      MinimumSize = new Size(Px(480), Px(420));

      sheet = new SettingsPanel { Theme = theme, ShowHeader = false };
      SettingsSection actions = sheet.AddSection("When this alert fires",
        "Besides the notification. Actions run once when the alert starts, and not again until it has cleared " +
        "and the notification wait has passed. Pausing notifications silences the sound only.");
      actions.AddChoice("Sound", "A Windows system sound.", AlertSounds.Names, () => (int)sound, index => {
        sound = (AlertSound)index;
        AlertSounds.Play(sound);
      });
      actions.AddChoice("Then", "Sleep or shut down after a 60-second countdown that you can cancel.", PowerNames,
        () => (int)power, index => power = (AlertPowerAction)index);

      program = new ModernTextField { LogicalWidth = 300, TextAlign = HorizontalAlignment.Left,
        Text = rule.Actions.ProgramPath ?? "" };
      arguments = new ModernTextField { LogicalWidth = 300, TextAlign = HorizontalAlignment.Left,
        Text = rule.Actions.ProgramArguments ?? "" };
      SettingsSection run = sheet.AddSection("Run a program",
        "Starts a program you choose, for example a script that logs the event or messages you. It runs with " +
        "the same rights as OHM Bench. Leave empty for none.");
      run.AddEditor("Program", "The full path of the program or script.", program);
      run.AddButton("Choose the program", null, "Browse…", Browse);
      run.AddEditor("Arguments", "Optional.", arguments);
      if (rule.Actions.ProgramUnreadable)
        run.AddInfo("Not used", () => Tr("A program set by another Windows user or on another PC was ignored. " +
          "Choose it again to use it."));

      SettingsSection remove = sheet.AddSection("Rule", null);
      remove.AddButton("Remove this rule", "The rule and its actions are deleted.", "Remove", () => {
        RemoveRequested = true;
        DialogResult = DialogResult.Abort;
        Close();
      });

      SetContent(sheet);
      AddButton("Save", ButtonKind.Primary, Save);
      AddButton("Cancel", ButtonKind.Secondary, Close);
    }

    /// <summary>The rule with the chosen actions, after OK.</summary>
    public CustomAlertRule? Result { get; private set; }

    /// <summary>True when the user chose to remove the rule (DialogResult.Abort).</summary>
    public bool RemoveRequested { get; private set; }

    /// <summary>Asks before a new program is stored; replaceable for renders.</summary>
    /// <summary>Asks before a program is approved; the last argument adds a warning, or is null.</summary>
    internal Func<IWin32Window, string, string?, bool> ConfirmProgram { get; set; } = (owner, command, warning) =>
      ModernMessage.Confirm(owner, Tr("Run this program when the alert fires?"),
        TrF("OHM Bench will start\n\n{0}\n\neach time this alert starts. It runs with the same " +
        "rights as OHM Bench, which may be administrator rights. Only choose a program you trust.", command) +
        (warning != null ? "\n\n" + warning : ""),
        Tr("Run it"));

    private void Browse() {
      using (OpenFileDialog dialog = new OpenFileDialog {
        Title = Tr("Choose a program"),
        Filter = Tr("Programs and scripts|*.exe;*.bat;*.cmd;*.ps1;*.vbs;*.js|All files|*.*"),
        CheckFileExists = true
      }) {
        try {
          string current = program.Text.Trim();
          if (current.Length > 0 && Directory.Exists(Path.GetDirectoryName(current)))
            dialog.InitialDirectory = Path.GetDirectoryName(current);
        } catch (ArgumentException) {
        }
        if (dialog.ShowDialog(this) == DialogResult.OK)
          program.Text = dialog.FileName;
      }
    }

    private void Save() {
      AlertActions chosen = new AlertActions(sound, program.Text, arguments.Text, power);
      bool newProgram = chosen.ProgramPath != null &&
        (chosen.ProgramPath != rule.Actions.ProgramPath || chosen.ProgramArguments != rule.Actions.ProgramArguments);
      // Also a program that is there but was never confirmed on this PC (it
      // came with a restored backup or an edited settings file): it runs
      // with this application's rights, so it is shown and asked about once.
      if (chosen.ProgramPath != null && !newProgram &&
        !OpenHardwareMonitor.Hardware.Alerts.AlertProgramApproval.MayRun(chosen.ProgramPath, chosen.ProgramArguments))
        newProgram = true;
      if (newProgram && AlertProgramApproval.IsRequired && !AlertProgramApproval.CanApprove(chosen.ProgramPath!)) {
        ModernMessage.Show(this, Tr("Choose the program file"),
          Tr("As administrator, OHM Bench only starts a program chosen with its full path (Browse). " +
          "A name alone is looked up in folders that other programs can change."),
          Tr("Not saved"), Severity.Warm);
        return;
      }
      if (newProgram) {
        string command = "“" + chosen.ProgramPath + "”" +
          (chosen.ProgramArguments != null ? " " + chosen.ProgramArguments : "");
        string? warning = AlertProgramApproval.IsRequired &&
          !OpenHardwareMonitor.Hardware.Maintenance.ProtectedLocation.IsProtected(chosen.ProgramPath!)
          ? Tr("The program is in a folder that other programs can change. OHM Bench checks the file each " +
            "time and does not start it if it changed; then it asks again.")
          : null;
        if (!ConfirmProgram(this, command, warning))
          return;
      }
      if (chosen.ProgramPath != null)
        OpenHardwareMonitor.Hardware.Alerts.AlertProgramApproval.Approve(chosen.ProgramPath, chosen.ProgramArguments);
      Result = rule.WithActions(chosen);
      DialogResult = DialogResult.OK;
      Close();
    }
  }

  /// <summary>
  /// Sounds and sleep or shut down for the built-in rules. Programs are only
  /// for rules you make yourself.
  /// </summary>
  internal sealed class BuiltInAlertActionsDialog : ModernDialog {

    private static readonly string[] PowerNames = { "Nothing", "Sleep", "Shut down" };

    private readonly AlertEngine engine;
    private readonly Dictionary<string, AlertActions> chosen = new Dictionary<string, AlertActions>();

    public BuiltInAlertActionsDialog(Theme theme, AlertEngine engine)
      : base(theme, Tr("Built-in alert actions"), Tr("A sound, or sleep or shut down, when a built-in alert fires.")) {
      this.engine = engine;
      ClientSize = new Size(Px(640), Px(680));
      MinimumSize = new Size(Px(480), Px(420));

      SettingsPanel sheet = new SettingsPanel { Theme = theme, ShowHeader = false };
      SettingsSection intro = sheet.AddSection("How actions run",
        "Once when an alert starts, and not again until it has cleared and the notification wait has passed. " +
        "Sleep and shut down wait 60 seconds, so you can cancel. To run a program, add a rule of your own under " +
        "Custom rules.");
      intro.AddInfo("Pausing notifications", () => Tr("Silences the sounds. Sleep and shut down still happen."));
      foreach (AlertRuleInfo info in AlertEngine.BuiltInRules) {
        string id = info.Id;
        chosen[id] = engine.GetBuiltInActions(id);
        SettingsSection s = sheet.AddSection(info.Title, null);
        s.AddChoice("Sound", null, AlertSounds.Names, () => (int)chosen[id].Sound, index => {
          chosen[id] = new AlertActions((AlertSound)index, null, null, chosen[id].Power);
          AlertSounds.Play((AlertSound)index);
        });
        s.AddChoice("Then", null, PowerNames, () => (int)chosen[id].Power,
          index => chosen[id] = new AlertActions(chosen[id].Sound, null, null, (AlertPowerAction)index));
      }
      SetContent(sheet);
      AddButton("Save", ButtonKind.Primary, () => {
        foreach (KeyValuePair<string, AlertActions> pair in chosen)
          engine.SetBuiltInActions(pair.Key, pair.Value);
        DialogResult = DialogResult.OK;
        Close();
      });
      AddButton("Cancel", ButtonKind.Secondary, Close);
    }
  }

  /// <summary>
  /// The countdown before sleep or shut down after an alert: always on top,
  /// cancel is the default button, and Escape cancels too.
  /// </summary>
  internal sealed class PowerCountdownDialog : ModernDialog {

    private readonly PowerCountdown countdown;
    private readonly Func<DateTime> clock;
    private readonly Timer timer;
    private readonly SettingsPanel sheet;

    public PowerCountdownDialog(Theme theme, PowerCountdown countdown, string reason, Func<DateTime>? clock = null)
      : base(theme, countdown.Action == AlertPowerAction.Sleep ? Tr("Going to sleep") : Tr("Shutting down"),
          TrF("Because of an alert: {0}", reason)) {
      this.countdown = countdown;
      this.clock = clock ?? (() => DateTime.UtcNow);
      TopMost = true;
      ClientSize = new Size(Px(520), Px(300));
      MinimumSize = new Size(Px(420), Px(260));
      sheet = new SettingsPanel { Theme = theme, ShowHeader = false };
      SettingsSection s = sheet.AddSection("Alert action",
        "You chose this action for the alert. Cancel to keep the PC running; save your work otherwise.");
      s.AddInfo("Countdown", () => countdown.Describe(this.clock()));
      SetContent(sheet);
      AddButton("Cancel", ButtonKind.Primary, () => {
        countdown.Cancel();
        Close();
      });
      AddButton(countdown.Action == AlertPowerAction.Sleep ? "Sleep now" : "Shut down now", ButtonKind.Secondary, () => {
        Confirmed = true;
        Close();
      });
      timer = new Timer { Interval = 250 };
      timer.Tick += delegate {
        sheet.RefreshValues();
        if (countdown.IsDue(this.clock())) {
          Confirmed = true;
          Close();
        }
      };
      timer.Start();
    }

    /// <summary>True when the time ran out or the user chose to go ahead now.</summary>
    public bool Confirmed { get; private set; }

    protected override void OnFormClosing(FormClosingEventArgs e) {
      if (!Confirmed)
        countdown.Cancel();
      timer.Stop();
      base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        timer.Dispose();
      base.Dispose(disposing);
    }
  }
}
