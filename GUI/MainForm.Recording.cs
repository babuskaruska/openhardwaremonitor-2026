/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Recording;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Recording a run, for example a benchmark: Record resets the minimum and
  /// maximum values (optional) and samples every sensor at every update;
  /// Stop writes a report for an AI assistant plus every sample as CSV, and
  /// puts the report on the clipboard.
  /// </summary>
  partial class MainForm {

    private const string ResetOnRecordSetting = "recording.resetMinMax";

    private SensorRecorder recorder = null!;
    private bool recordingShown;
    private ToolStripMenuItem? recordTrayItem;
    private bool savingRecording;

    private static string RecordingsDirectory {
      get {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
          "OpenHardwareMonitor", "Recordings");
      }
    }

    /// <summary>Called from InitializePages, once the navigation bar exists.</summary>
    private void InitializeRecording() {
      recorder = new SensorRecorder(computer);
      navigation.RecordClicked += delegate { ToggleRecording(); };

      recordTrayItem = new ToolStripMenuItem("Start recording");
      recordTrayItem.Click += delegate { ToggleRecording(); };
      systemTray.AddMenuItem(recordTrayItem);
      ToolStripMenuItem resetItem = new ToolStripMenuItem("Reset minimum and maximum");
      resetItem.Click += delegate { ResetMinMax(); };
      systemTray.AddMenuItem(resetItem);

      FormClosing += delegate {
        // A recording in progress is saved rather than lost.
        if (recordingShown)
          StopRecording(false);
      };
    }

    private void BuildRecordingSettings(SettingsPanel page) {
      SettingsSection section = page.AddSection("Recording",
        "Record a benchmark or game session: press Record, run it, press Stop. The report " +
        "goes to the clipboard, ready to paste into an AI assistant.");
      section.AddToggle("Reset minimum and maximum when recording starts",
        "Each recording then shows the peaks of that run only.",
        () => settings.GetValue(ResetOnRecordSetting, true),
        value => settings.SetValue(ResetOnRecordSetting, value));
      section.AddButton("Recordings folder", RecordingsDirectory.Replace(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%USERPROFILE%",
        StringComparison.OrdinalIgnoreCase), "Open", () => {
          Directory.CreateDirectory(RecordingsDirectory);
          OpenFolder(RecordingsDirectory);
        });
    }

    private void ResetMinMax() {
      resetMinMaxMenuItem_Click(this, EventArgs.Empty);
      overview.UpdateValues();
    }

    private void ToggleRecording() {
      if (savingRecording)
        return;
      if (recordingShown)
        StopRecording(true);
      else
        StartRecording();
    }

    private void StartRecording() {
      bool reset = settings.GetValue(ResetOnRecordSetting, true);
      poller.RunLocked(() => {
        if (reset)
          computer.Accept(new SensorVisitor(sensor => {
            sensor.ResetMin();
            sensor.ResetMax();
          }));
        recorder.Start();
      });
      recordingShown = true;
      UpdateRecordingIndicator();
      ApplicationLog.Info("Recording started" + (reset ? "; minimum and maximum reset." : "."));
      systemTray.ShowNotification("Recording started",
        "Run your benchmark or game, then press Stop (or Ctrl+Shift+R, or the tray menu).",
        ToolTipIcon.Info, null);
    }

    private async void StopRecording(bool interactive) {
      recordingShown = false;
      savingRecording = true;
      UpdateRecordingIndicator();
      SensorRecording recording = poller.RunLocked(() => recorder.Stop());
      try {
        if (recording.Times.Count < 2) {
          if (interactive)
            MessageBox.Show(this, "The recording was too short to keep. Record for at least a few seconds.",
              "Recording", MessageBoxButtons.OK, MessageBoxIcon.Information);
          return;
        }
        EnvironmentFacts facts = EnvironmentFacts.Capture();
        string stamp = recording.StartUtc.ToLocalTime().ToString("yyyyMMdd-HHmmss",
          CultureInfo.InvariantCulture);
        string folder = RecordingsDirectory;
        string markdownPath = Path.Combine(folder, "OHM-recording-" + stamp + ".md");
        string csvPath = Path.Combine(folder, "OHM-recording-" + stamp + ".csv");
        string jsonPath = Path.Combine(folder, "OHM-recording-" + stamp + ".json");

        // Analysing hours of samples takes a moment; keep the window responsive.
        RecordingReport.Analysis analysis = null!;
        Func<string> save = () => {
          analysis = RecordingReport.Analyze(recording);
          string text = RecordingReport.ToMarkdown(analysis, facts.ApplicationVersion,
            facts.Windows, facts.AccessTier);
          Directory.CreateDirectory(folder);
          File.WriteAllText(markdownPath, text);
          File.WriteAllText(csvPath, RecordingReport.ToCsv(recording));
          File.WriteAllText(jsonPath, RecordingReport.ToJson(analysis, facts.ApplicationVersion,
            facts.Windows, facts.AccessTier));
          return text;
        };
        // While closing there is no time to wait: save on this thread.
        string markdown = interactive ? await Task.Run(save) : save();
        ApplicationLog.Info("Recording saved: " + Path.GetFileName(markdownPath) + ", " +
          recording.Times.Count.ToString(CultureInfo.InvariantCulture) + " samples.");

        if (!interactive)
          return;
        bool copied = DiagnosticsExport.TryCopyToClipboard(markdown);
        DiagnosticsExport.TryShowInExplorer(markdownPath);
        // The summary is written for people; observations are the long form.
        string summary = string.Join("\n", analysis.Summary.GetRange(0,
          Math.Min(4, analysis.Summary.Count)).ConvertAll(o => "• " + o));
        MessageBox.Show(this,
          "Recorded " + FormatElapsed(recording.Duration) + "." +
          (summary.Length > 0 ? "\n\n" + summary : "") + "\n\n" +
          (copied
            ? "The full report is on the clipboard. Paste it into your AI assistant to ask how " +
              "the temperatures held up and what could be tuned."
            : "The clipboard was busy; open the report file and copy it into your AI assistant.") +
          "\n\nReport: " + markdownPath + "\nAll samples (CSV): " + csvPath +
          "\nFor scripts (JSON): " + jsonPath,
          "Recording saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        ApplicationLog.Warning("Recording could not be saved: " + ex.Message);
        if (interactive)
          MessageBox.Show(this, "The recording could not be saved: " + ex.Message, "Recording",
            MessageBoxButtons.OK, MessageBoxIcon.Warning);
      } finally {
        savingRecording = false;
        if (!IsDisposed)
          UpdateRecordingIndicator();
      }
    }

    /// <summary>On the UI thread after each update.</summary>
    private void UpdateRecordingState() {
      // The recorder stops by itself at its size limit.
      if (recordingShown && !recorder.IsRecording && !savingRecording) {
        StopRecording(true);
        return;
      }
      UpdateRecordingIndicator();
    }

    private void UpdateRecordingIndicator() {
      string? time = recordingShown
        ? FormatElapsed(DateTime.UtcNow - recorder.StartedUtc) : null;
      navigation.RecordingTime = savingRecording ? "Saving…" : time;
      if (recordTrayItem != null) {
        recordTrayItem.Text = recordingShown ? "Stop recording (" + time + ")" : "Start recording";
        recordTrayItem.Enabled = !savingRecording;
      }
    }

    private static string FormatElapsed(TimeSpan span) {
      if (span < TimeSpan.Zero)
        span = TimeSpan.Zero;
      return span.TotalHours >= 1
        ? ((int)span.TotalHours).ToString(CultureInfo.InvariantCulture) + ":" +
          span.ToString(@"mm\:ss", CultureInfo.InvariantCulture)
        : span.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
    }
  }
}
