/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Doctor;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Reports;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The PC doctor in the application: crashes and restarts, the power
  /// supply, and BIOS or driver changes. Two minutes after start (and once a
  /// day) it notes the firmware and driver versions; while the Health page
  /// shows, it analyses every ten minutes on the thread pool (the sensor
  /// history is copied under the poller lock, the Windows logs are read
  /// outside it). Nothing runs while the page is hidden, apart from the
  /// daily version check.
  /// </summary>
  partial class MainForm {

    private DoctorService? doctor;
    private System.Windows.Forms.Timer? doctorTimer;
    private Task? doctorWork;
    private int doctorQueued;
    private DateTime doctorVersionsUtc = DateTime.MinValue;

    /// <summary>The PC doctor's latest report, for "Check my PC" and other readers; null before the first analysis.</summary>
    internal DoctorReport? DoctorReport => doctor?.LatestReport;

    /// <summary>Called from InitializePages, after the stability tests and the throttling log.</summary>
    private void InitializeDoctor() {
      try {
        doctor = new DoctorService(AppDataPaths.Root);
        if (doctor.Versions.LoadProblem != null)
          ApplicationLog.Warning("PC doctor: " + doctor.Versions.LoadProblem);
      } catch (Exception ex) {
        NonFatalErrors.Report("PC doctor", ex);
        return;
      }
      doctorTimer = new System.Windows.Forms.Timer { Interval = 120_000 };
      doctorTimer.Tick += delegate {
        doctorTimer.Interval = (int)DoctorService.EventCacheTime.TotalMilliseconds;
        bool versions = (DateTime.UtcNow - doctorVersionsUtc).Duration() > TimeSpan.FromHours(24);
        bool page = healthPage != null && Animator.IsOnScreen(healthPage);
        if (versions || page)
          RunDoctor(versions, page);
      };
      doctorTimer.Start();
      if (healthPage != null)
        healthPage.VisibleChanged += delegate {
          if (healthPage.Visible && (doctor.LatestReport == null ||
            (DateTime.UtcNow - doctor.LatestReport.GeneratedUtc).Duration() > DoctorService.EventCacheTime))
            RunDoctor(false, true);
          else if (healthPage.Visible)
            healthPage.ShowDoctor(doctor.LatestReport);
        };
      FormClosed += delegate {
        doctorTimer.Dispose();
        try {
          doctorWork?.Wait(TimeSpan.FromSeconds(3));
        } catch (AggregateException) {
        }
      };
    }

    /// <summary>Starts a background pass unless one runs. UI thread.</summary>
    private void RunDoctor(bool versions, bool analyse) {
      DoctorService? service = doctor;
      if (service == null || (doctorWork != null && !doctorWork.IsCompleted))
        return;
      if (versions)
        doctorVersionsUtc = DateTime.UtcNow;
      IReadOnlyList<ThrottleEvent>? throttling = throttleLog?.LatestReport?.Recent;
      StressService? tests = stress;
      ReportSources? reliabilitySources = analyse ? CaptureReportSources() : null;
      doctorWork = Task.Run(() => {
        try {
          DoctorSnapshot snapshot = CaptureDoctorSnapshot();
          IReadOnlyList<StressRunRecord>? runs = tests?.RunHistory;
          if (versions) {
            List<VersionChange> found = service.ObserveVersions(VersionSnapshot.Read(), snapshot.History, runs);
            foreach (VersionChange c in found)
              ApplicationLog.Info("PC doctor: " + c.KindText + " found, " + c.From + " to " + c.To + ".");
          }
          if (analyse) {
            service.Analyze(snapshot, throttling, tests?.BenchmarkHistory, runs);
            OnDoctorChanged();
            UpdateReliability(reliabilitySources); // MainForm.Reliability.cs: the score and fan wear
          }
        } catch (Exception ex) {
          NonFatalErrors.Report("PC doctor", ex);
        }
      });
    }

    /// <summary>Pool thread; coalesced into one UI update.</summary>
    private void OnDoctorChanged() {
      if (Interlocked.Exchange(ref doctorQueued, 1) == 1)
        return;
      void Apply() {
        Volatile.Write(ref doctorQueued, 0);
        if (!IsDisposed && healthPage != null && healthPage.Visible && doctor != null)
          healthPage.ShowDoctor(doctor.LatestReport);
      }
      if (!UiThread.Redirect(Apply))
        Apply();
    }

    /// <summary>
    /// The PC doctor's findings for the PC health report: the latest report
    /// when it is fresh, else a new analysis (reads the Windows logs, up to a
    /// few seconds). Any thread; prefer the thread pool. Never throws.
    /// </summary>
    private List<HealthItem>? DoctorItemsForReport() {
      DoctorService? service = doctor;
      if (service == null)
        return null;
      try {
        DoctorReport? report = service.LatestReport;
        if (report == null || (DateTime.UtcNow - report.GeneratedUtc).Duration() > DoctorService.EventCacheTime) {
          DoctorSnapshot snapshot = CaptureDoctorSnapshot();
          report = service.Analyze(snapshot, throttleLog?.LatestReport?.Recent, stress?.BenchmarkHistory, stress?.RunHistory);
        }
        return report.ReportItems;
      } catch (Exception ex) {
        NonFatalErrors.Report("PC doctor", ex);
        return null;
      }
    }
  }
}
