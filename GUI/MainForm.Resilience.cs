/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Recording;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Keeps one failing part from taking the rest down, and tells a crash
  /// report what the application was doing.
  /// </summary>
  partial class MainForm {


    /// <summary>Called from InitializeMaintenance.</summary>
    private void InitializeCrashContext() {
      CrashContext.StateProvider = DescribeState;
      FormClosed += delegate { CrashContext.StateProvider = null; };
    }

    /// <summary>
    /// A few lines for a crash report. It may run on any thread while the
    /// sensor thread works, so it takes no lock and reads only simple fields.
    /// </summary>
    private string DescribeState() {
      StringBuilder s = new StringBuilder();
      CultureInfo c = CultureInfo.InvariantCulture;
      int page = currentPage;
      // The names come from the navigation bar, so a new page (Test) is named right.
      string[] names = navigation?.Tabs ?? Array.Empty<string>();
      s.Append("Page:           ").AppendLine(page >= 0 && page < names.Length
        ? names[page] : page.ToString(c));
      s.Append("Window:         ").AppendLine(IsDisposed ? "closed" : !Visible ? "hidden"
        : WindowState == FormWindowState.Minimized ? "minimized" : "shown");
      SensorPoller? sensors = poller;
      if (sensors != null) {
        s.Append("Sensor update:  ").Append(sensors.LastUpdateMilliseconds.ToString("0", c))
          .Append(" ms, every ").Append(sensors.IntervalMilliseconds.ToString(c)).AppendLine(" ms");
        Exception? last = sensors.LastError;
        if (last != null)
          s.Append("Last update error: ").Append(last.GetType().Name).Append(": ")
            .AppendLine(last.Message);
      }
      try {
        foreach (IHardware hardware in computer.Hardware)
          s.Append("Hardware:       ").Append(hardware.HardwareType.ToString()).Append(", ")
            .Append(hardware.Name).Append(" (")
            .Append(hardware.Sensors.Length.ToString(c)).AppendLine(" sensors)");
      } catch (Exception) {
        s.AppendLine("Hardware:       (could not be listed)");
      }
      s.Append("Fan control:    ").AppendLine(FanControlSettings.IsEnabled(settings) ? "on" : "off");
      s.Append("Experimental:   ").AppendLine(FanControlSettings.ExperimentalAllowed(settings)
        ? "fan control allowed" : "fan control not allowed");
      SensorRecorder? recording = recorder;
      s.Append("Recording:      ").AppendLine(recording != null && recording.IsRecording
        ? "running, " + recording.SampleCount.ToString(c) + " samples" : "no");
      s.Append("Stress test:    ").AppendLine(DescribeStress()); // MainForm.Stress.cs
      AlertEngine? alertEngine = alerts;
      if (alertEngine != null)
        s.Append("Active alerts:  ").AppendLine(alertEngine.ActiveCount.ToString(c));
      return s.ToString();
    }
  }
}
