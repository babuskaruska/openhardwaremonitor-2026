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
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Stability tests, benchmarks, storage speed and certificates: the Test
  /// page and its engine. The page asks; this part confirms long runs,
  /// starts and stops the engine, reads its status once a second while a
  /// test runs (and only then), marks the Test tab and the tray while it
  /// runs, shows the result, and stops a test when the window closes.
  ///
  /// Cost while idle: nothing. No timer runs unless a test does, and the
  /// page is filled only when it is opened.
  /// </summary>
  partial class MainForm {

    private const string TestSettingPrefix = "test.";

    private StressService? stress;
    private TestPanel? testPage;
    private System.Windows.Forms.Timer? stressTimer;
    private bool stressUnavailable, stressStopping, stressShownRunning;
    private CancellationTokenSource? benchmarkCancel, driveCancel;
    private string? benchmarkProblem, driveProblem;
    private TestEnvironment? testEnvironment;
    // The run whose result is on screen, so a late Finished (with the certificate) only adds it.
    private DateTime finishedRun = DateTime.MinValue;

    /// <summary>Called from InitializePages.</summary>
    private void InitializeStress() {
      try {
        // The engine reads sensor values only when a run starts, so it can be made before the computer opens.
        stress = new StressService(computer, settings, AppDataPaths.Root) { CertificateImageWriter = WriteCertificateImage };
        StressService service = stress;
        server.Stress = service;
        DiagnosticsExport.StressSummary = () => StressFormat.ToMarkdown(service);
      } catch (Exception ex) {
        NonFatalErrors.Report("Stress tests", ex);
        stress = null;
      }
      testPage = new TestPanel {
        Dock = DockStyle.Fill,
        Theme = uiTheme,
        Visible = false,
        CertificatesFolder = Path.Combine(AppDataPaths.Root, StressService.CertificatesFolder)
      };
      testPage.StartRequested += (sender, options) => StartStress(options);
      testPage.StopRequested += delegate { StopStress(); };
      testPage.BenchmarkRequested += delegate { RunBenchmark(); };
      testPage.BenchmarkCancelRequested += delegate { benchmarkCancel?.Cancel(); };
      testPage.DriveRequested += (sender, drive) => RunDriveBenchmark(drive.Volume, drive.Bytes);
      testPage.DriveCancelRequested += delegate { driveCancel?.Cancel(); };
      testPage.HealthRequested += delegate { ShowHealthPage(null); };
      testPage.OptionsChanged += delegate { SaveTestOptions(); };
      LoadTestOptions();

      // Polls the engine once a second, only while a test runs.
      stressTimer = new System.Windows.Forms.Timer { Interval = 1000 };
      stressTimer.Tick += delegate { UpdateStressRun(); };

      if (stress != null && stress.IsAvailable)
        stress.Finished += OnStressFinished;
      else
        SetStressUnavailable();

      // OnFormClosing disposes the engine before the hardware closes; this catches any other way out.
      FormClosed += delegate {
        stressTimer.Dispose();
        DisposeStress();
      };
    }

    /// <summary>Stops a run and frees the engine (it waits up to 15 seconds). Before the computer closes.</summary>
    private void DisposeStress() {
      benchmarkCancel?.Cancel();
      driveCancel?.Cancel();
      StressService? service = stress;
      stress = null;
      if (service == null)
        return;
      service.Finished -= OnStressFinished;
      server.Stress = null;
      DiagnosticsExport.StressSummary = null;
      try {
        service.Dispose();
      } catch (Exception ex) {
        NonFatalErrors.Report("Stress tests", ex);
      }
    }

    /// <summary>
    /// The engine's PNG copy of a certificate, drawn by the page's renderer so
    /// the saved image is the certificate the page shows. Called on a worker
    /// thread; the drawing shares caches with the window, so it runs on the
    /// window's thread, with the engine's own renderer if that does not answer.
    /// </summary>
    private bool WriteCertificateImage(StressCertificate certificate, string path) {
      Hardware.Maintenance.DataPathGuard.Check(path);
      bool written = false;
      try {
        if (!IsDisposed && IsHandleCreated) {
          IAsyncResult call = BeginInvoke((Action)(() => {
            using (Bitmap image = CertificateRenderer.Render(certificate))
              image.Save(path, ImageFormat.Png);
            written = true;
          }));
          if (call.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(10))) {
            EndInvoke(call);
            if (written)
              return true;
          }
        }
      } catch (Exception ex) {
        ApplicationLog.Warning("The certificate image could not be drawn by the page.", ex);
      }
      return written || Utilities.StressCertificateImage.Save(certificate, path);
    }

    private void SetStressUnavailable() {
      stressUnavailable = true;
      testPage?.SetUnavailable(true);
    }

    // ---- the page -------------------------------------------------------------------

    /// <summary>When the Test page opens: what this PC offers, the histories and the state of a run.</summary>
    private void RefreshTestPage() {
      if (testPage == null)
        return;
      StressService? service = stress;
      navigation.SetTabMark(service != null && service.IsRunning ? Array.IndexOf(pages, testPage) : -1, Severity.Normal);
      if (service == null) {
        SetStressUnavailable();
        return;
      }
      try {
        // What this PC offers is read once (adapters need Direct3D); free space every time.
        testEnvironment = testEnvironment == null ? BuildTestEnvironment(service) : WithVolumes(testEnvironment, service);
        testPage.Environment = testEnvironment;
        if (!service.IsAvailable)
          SetStressUnavailable();
        if (benchmarkCancel == null)
          testPage.ShowBenchmarks(service.BenchmarkHistory, false, null, benchmarkProblem);
        if (driveCancel == null)
          testPage.ShowDrives(service.DriveBenchmarkHistory, false, null, driveProblem);
        testPage.ShowCertificates(service.Certificates);
        testPage.ShowHistory(TestRunHistory(service));
        if (service.IsRunning)
          UpdateStressRun(true);
      } catch (NotSupportedException) {
        SetStressUnavailable();
      } catch (Exception ex) {
        NonFatalErrors.Report("Test page", ex);
      }
    }

    private TestEnvironment WithVolumes(TestEnvironment e, StressService service) {
      return new TestEnvironment {
        CpuName = e.CpuName, CpuInstructionSet = e.CpuInstructionSet, CoreKinds = e.CoreKinds, GpuAdapters = e.GpuAdapters,
        Volumes = service.BenchmarkVolumes, CpuLimitDefault = e.CpuLimitDefault, GpuLimitDefault = e.GpuLimitDefault,
        GpuHotSpotLimitDefault = e.GpuHotSpotLimitDefault,
        Fahrenheit = unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit
      };
    }

    private TestEnvironment BuildTestEnvironment(StressService service) {
      List<string> kinds = new List<string>();
      // The engine's cores, numbered like the sensors; the sensors when it has none.
      foreach (StressCoreResult core in service.Cores)
        kinds.Add(core.Type);
      bool fromSensors = kinds.Count == 0;
      double cpuLimit = 95;
      string cpuName = "";
      // The sensor list changes on the sensor thread; read it under the lock.
      poller.RunLocked(() => {
        foreach (IHardware hardware in computer.Hardware) {
          if (hardware.HardwareType != HardwareType.CPU)
            continue;
          cpuName = hardware.Name;
          if (!fromSensors)
            break;
          SortedDictionary<int, string> cores = new SortedDictionary<int, string>();
          foreach (ISensor sensor in hardware.Sensors) {
            if (sensor.SensorType != SensorType.Load)
              continue;
            Match m = Regex.Match(sensor.DefaultName, @"^(P-Core|E-Core|CPU Core) #(\d+)$");
            if (m.Success)
              cores[sensor.Index] = m.Groups[1].Value == "P-Core" ? "P" : m.Groups[1].Value == "E-Core" ? "E" : "";
          }
          kinds.AddRange(cores.Values);
          break;
        }
        // TjMax + 1 when the processor reports it, else 95; read with the sensors.
        cpuLimit = service.DefaultCpuTemperatureLimit;
      });
      return new TestEnvironment {
        CpuName = cpuName,
        CpuInstructionSet = service.CpuInstructionSet ?? "",
        CoreKinds = kinds,
        GpuAdapters = service.GpuAdapters,
        Volumes = service.BenchmarkVolumes,
        CpuLimitDefault = cpuLimit,
        GpuLimitDefault = StressService.DefaultGpuTemperatureLimit,
        GpuHotSpotLimitDefault = StressService.DefaultGpuHotSpotLimit,
        Fahrenheit = unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit
      };
    }

    private void ShowTestPage() {
      if (testPage == null)
        return;
      int index = Array.IndexOf(pages, testPage);
      if (index >= 0)
        ShowPage(index);
    }

    // ---- options --------------------------------------------------------------------

    private void LoadTestOptions() {
      if (testPage == null)
        return;
      string p = TestSettingPrefix;
      StressOptions options = new StressOptions {
        Kind = Enum.TryParse(settings.GetValue(p + "kind", nameof(StressKind.Cpu)), out StressKind kind) ? kind : StressKind.Cpu,
        Intensity = Enum.TryParse(settings.GetValue(p + "intensity", nameof(StressIntensity.Medium)), out StressIntensity i)
          ? i : StressIntensity.Medium,
        Duration = TimeSpan.FromMinutes(Math.Max(1, Math.Min(24 * 60, settings.GetValue(p + "minutes", 10)))),
        MemoryShare = Math.Max(10, Math.Min(90, settings.GetValue(p + "memoryPercent", 75))) / 100.0,
        GpuAdapter = Math.Max(0, settings.GetValue(p + "gpuAdapter", 0)),
        StopOnError = settings.GetValue(p + "stopOnError", true),
        CpuTemperatureLimit = ReadLimit(p + "cpuLimit"),
        GpuTemperatureLimit = ReadLimit(p + "gpuLimit")
      };
      testPage.Options = options;
      string volume = settings.GetValue(p + "driveVolume", "");
      if (volume.Length > 0)
        testPage.DriveVolume = volume;
      long bytes = (long)settings.GetValue(p + "driveMegabytes", 1024) << 20;
      testPage.DriveTestBytes = bytes;
    }

    private double? ReadLimit(string key) {
      int value = settings.GetValue(key, 0);
      return value >= 40 && value <= 110 ? value : (double?)null;
    }

    private void SaveTestOptions() {
      if (testPage == null)
        return;
      StressOptions o = testPage.Options;
      string p = TestSettingPrefix;
      settings.SetValue(p + "kind", o.Kind.ToString());
      settings.SetValue(p + "intensity", o.Intensity.ToString());
      if (o.Duration > TimeSpan.Zero)
        settings.SetValue(p + "minutes", (int)Math.Round(o.Duration.TotalMinutes));
      settings.SetValue(p + "memoryPercent", (int)Math.Round(o.MemoryShare * 100));
      settings.SetValue(p + "gpuAdapter", o.GpuAdapter);
      settings.SetValue(p + "stopOnError", o.StopOnError);
      settings.SetValue(p + "cpuLimit", o.CpuTemperatureLimit is double c ? (int)Math.Round(c) : 0);
      settings.SetValue(p + "gpuLimit", o.GpuTemperatureLimit is double g ? (int)Math.Round(g) : 0);
      if (testPage.DriveVolume != null)
        settings.SetValue(p + "driveVolume", testPage.DriveVolume);
      settings.SetValue(p + "driveMegabytes", (int)(testPage.DriveTestBytes >> 20));
    }

    // ---- stability tests ----------------------------------------------------------------

    private void StartStress(StressOptions options) {
      StressService? service = stress;
      if (service == null || stressUnavailable || testPage == null || options.Duration <= TimeSpan.Zero)
        return;
      if (service.IsRunning || benchmarkCancel != null || driveCancel != null)
        return;
      if (TestText.NeedsConfirmation(options)) {
        using (MessageSheet sheet = TestSheets.Confirm(uiTheme, options, testEnvironment ?? new TestEnvironment()))
          if (sheet.Ask(this) != DialogResult.OK)
            return;
      }
      try {
        service.Start(options);
      } catch (NotSupportedException) {
        SetStressUnavailable();
        return;
      } catch (InvalidOperationException ex) {
        ModernMessage.Show(this, Tr("Test not started"), ex.Message, Tr("Busy"), Severity.Warm);
        return;
      } catch (Exception ex) {
        NonFatalErrors.Report("Stress tests", ex);
        ModernMessage.Show(this, Tr("Test not started"), TrF("The test could not start: {0}", ex.Message), Tr("Failed"), Severity.Hot);
        return;
      }
      ApplicationLog.Info("Stability test started: " + TestText.Summary(options).Replace(TestText.Space, " ") + ".");
      stressStopping = false;
      stressShownRunning = false;
      stressTimer?.Start();
      UpdateStressRun();
    }

    private void StopStress() {
      StressService? service = stress;
      if (service == null || !service.IsRunning || stressStopping)
        return;
      stressStopping = true;
      testPage?.SetStopping();
      // The engine may wait for its workers; the window does not.
      Task.Run(() => {
        try {
          service.Stop();
        } catch (Exception ex) {
          NonFatalErrors.Report("Stress tests", ex);
        }
      });
    }

    /// <summary>Esc on the Test page while a test runs stops it. True when handled.</summary>
    private bool ProcessStressEscape() {
      return testPage != null && testPage.Visible && testPage.HandleEscape();
    }

    /// <summary>Once a second while a test runs: the page (when it shows), the tab mark and the tray.</summary>
    private void UpdateStressRun(bool force = false) {
      StressService? service = stress;
      if (service == null || testPage == null) {
        stressTimer?.Stop();
        return;
      }
      StressStatus? status;
      try {
        status = service.Status;
      } catch (Exception ex) {
        NonFatalErrors.Report("Stress tests", ex);
        return;
      }
      if (status == null)
        return;
      if (status.Outcome != StressOutcome.Running && !service.IsRunning) {
        // Normally Finished arrives first; this covers an engine that ends without it.
        FinishStress(null);
        return;
      }
      int index = Array.IndexOf(pages, testPage);
      navigation.SetTabMark(index, status.Errors > 0 || status.WheaErrors > 0 ? Severity.Hot : Severity.Normal);
      systemTray.MainIconText = TrF("OHM Bench · Testing… {0}", TestText.Clock(status.Elapsed));
      // The page is filled only while it can be seen (and once at the start, and when it opens).
      if (force || !stressShownRunning || Animator.IsOnScreen(testPage)) {
        stressShownRunning = true;
        try {
          testPage.ShowRun(status);
          if (stressStopping)
            testPage.SetStopping();
        } catch (Exception ex) {
          NonFatalErrors.Report("Test page", ex);
        }
      }
    }

    /// <summary>Raised on a worker thread when a run ends.</summary>
    private void OnStressFinished(object? sender, StressCertificate? certificate) {
      certificate ??= stress?.Status?.Certificate;
      if (UiThread.Redirect(() => FinishStress(certificate)))
        return;
      FinishStress(certificate);
    }

    private void FinishStress(StressCertificate? certificate) {
      if (IsDisposed || testPage == null || stress == null)
        return;
      stressTimer?.Stop();
      StressStatus? status = stress.Status;
      systemTray.MainIconText = "OHM Bench";
      stressStopping = false;
      if (status == null)
        return;
      bool again = status.StartedUtc == finishedRun;
      if (again && certificate == null)
        return;
      finishedRun = status.StartedUtc;
      testPage.ShowResult(status, certificate);
      try {
        testPage.ShowCertificates(stress.Certificates);
        testPage.ShowHistory(TestRunHistory(stress));
      } catch (Exception ex) {
        NonFatalErrors.Report("Stress tests", ex);
      }
      string headline = TestText.ResultHeadline(status, testEnvironment?.CoreKinds);
      if (again)
        return;
      ApplicationLog.Info("Stability test ended: " + TestText.OutcomeTitle(status.Outcome) + ". " +
        headline.Replace(TestText.Space, " "));

      bool seen = Visible && WindowState != FormWindowState.Minimized && testPage.Visible;
      int index = Array.IndexOf(pages, testPage);
      Severity mark = status.Outcome == StressOutcome.Failed ? Severity.Hot
        : status.Outcome == StressOutcome.StoppedForSafety || status.Outcome == StressOutcome.CouldNotRun ? Severity.Warm
        : Severity.Normal;
      // Until the page is opened, the tab keeps a lamp for the result (none after a stop by hand).
      navigation.SetTabMark(seen || status.Outcome == StressOutcome.Cancelled ? -1 : index, mark);
      if (!seen && status.Outcome != StressOutcome.Cancelled)
        systemTray.ShowNotification(NotificationTitle(status.Outcome),
          headline.Replace(TestText.Space, " "),
          status.Outcome == StressOutcome.Passed ? ToolTipIcon.Info : ToolTipIcon.Warning, () => {
            if (!Visible || WindowState == FormWindowState.Minimized)
              SysTrayHideShow();
            ShowTestPage();
          });
    }

    /// <summary>"Test passed": the title of the notification when a test ends.</summary>
    private static string NotificationTitle(StressOutcome outcome) {
      switch (outcome) {
        case StressOutcome.Running: return Tr("Test running");
        case StressOutcome.Passed: return Tr("Test passed");
        case StressOutcome.Failed: return Tr("Test failed");
        case StressOutcome.StoppedForSafety: return Tr("Test stopped for safety");
        case StressOutcome.CouldNotRun: return Tr("Test could not run");
        default: return Tr("Test stopped");
      }
    }

    /// <summary>"the memory test at 4:10 of 20:00", inside the closing question.</summary>
    private static string RunningTest(StressKind kind, string elapsed, string duration) {
      switch (kind) {
        case StressKind.CpuCoreCycle: return TrF("the core by core test at {0} of {1}", elapsed, duration);
        case StressKind.Memory: return TrF("the memory test at {0} of {1}", elapsed, duration);
        case StressKind.Gpu: return TrF("the graphics card test at {0} of {1}", elapsed, duration);
        case StressKind.Power: return TrF("the power test at {0} of {1}", elapsed, duration);
        default: return TrF("the processor test at {0} of {1}", elapsed, duration);
      }
    }

    /// <summary>
    /// Before the window closes: a running test is confirmed first (it would
    /// be lost), then stopped, before the sensors and the hardware close.
    /// </summary>
    protected override void OnFormClosing(FormClosingEventArgs e) {
      StressService? service = stress;
      if (service != null && service.IsRunning && e.CloseReason == CloseReason.UserClosing && !restartingAsAdministrator) {
        StressStatus? status = service.Status;
        string what = status != null ? RunningTest(status.Options.Kind,
          TestText.Clock(status.Elapsed), TestText.Clock(status.Options.Duration)) : Tr("the running test");
        if (!ModernMessage.Confirm(this, Tr("A test is running"),
          TrF("Closing OHM Bench stops {0}. A stopped run gives no result and no certificate.", what),
          Tr("Stop and close"), Tr("Keep testing"))) {
          e.Cancel = true;
          return;
        }
      }
      base.OnFormClosing(e);
      // The engine stops a run and frees memory and the graphics card before the hardware closes.
      if (!e.Cancel)
        DisposeStress();
    }

    /// <summary>The engine's finished runs (stress-history.json, oldest first) as the page's entries, newest first.</summary>
    private static IReadOnlyList<TestRunEntry> TestRunHistory(StressService service) {
      IReadOnlyList<StressRunRecord> records = service.RunHistory;
      List<TestRunEntry> entries = new List<TestRunEntry>(records.Count);
      for (int i = records.Count - 1; i >= 0; i--)
        entries.Add(TestRunEntry.From(records[i]));
      return entries;
    }

    // ---- benchmarks -----------------------------------------------------------------

    private async void RunBenchmark() {
      StressService? service = stress;
      if (service == null || testPage == null || stressUnavailable || service.IsRunning || benchmarkCancel != null ||
        driveCancel != null)
        return;
      CancellationTokenSource cancel = benchmarkCancel = new CancellationTokenSource();
      benchmarkProblem = null;
      IReadOnlyList<BenchmarkResult> history = service.BenchmarkHistory;
      testPage.ShowBenchmarks(history, true, Tr("Starting…"), null);
      Progress<string> progress = new Progress<string>(text => {
        if (benchmarkCancel == cancel && !IsDisposed)
          testPage.ShowBenchmarks(history, true, text, null);
      });
      try {
        BenchmarkResult result = await Task.Run(() => service.RunBenchmarkAsync(progress, cancel.Token));
        ApplicationLog.Info("Benchmark: one core " + TestText.Score(result.CpuSingleThreadScore) + ", all cores " +
          TestText.Score(result.CpuMultiThreadScore) + ", memory read " + TestText.OneDecimal(result.MemoryReadGBps) + " GB/s.");
      } catch (OperationCanceledException) {
      } catch (NotSupportedException) {
        SetStressUnavailable();
      } catch (Exception ex) {
        benchmarkProblem = TrF("The last benchmark did not finish: {0}", ex.Message);
        ApplicationLog.Warning("Benchmark failed.", ex);
      } finally {
        benchmarkCancel = null;
        cancel.Dispose();
        if (!IsDisposed && stress != null)
          testPage.ShowBenchmarks(stress.BenchmarkHistory, false, null, benchmarkProblem);
      }
    }

    private async void RunDriveBenchmark(string volume, long bytes) {
      StressService? service = stress;
      if (service == null || testPage == null || stressUnavailable || service.IsRunning || benchmarkCancel != null ||
        driveCancel != null)
        return;
      CancellationTokenSource cancel = driveCancel = new CancellationTokenSource();
      driveProblem = null;
      IReadOnlyList<DriveBenchmarkResult> history = service.DriveBenchmarkHistory;
      testPage.ShowDrives(history, true, Tr("Writing the test file…"), null);
      Progress<string> progress = new Progress<string>(text => {
        if (driveCancel == cancel && !IsDisposed)
          testPage.ShowDrives(history, true, text, null);
      });
      try {
        DriveBenchmarkResult result = await Task.Run(() => service.RunDriveBenchmarkAsync(volume, bytes, progress, cancel.Token));
        if (!string.IsNullOrEmpty(result.Problem))
          driveProblem = result.Problem;
        ApplicationLog.Info("Storage benchmark on " + TestText.VolumeName(volume) + ": sequential read " +
          TestText.MBps(result.SequentialReadMBps) + " MB/s, write " + TestText.MBps(result.SequentialWriteMBps) + " MB/s.");
      } catch (OperationCanceledException) {
      } catch (NotSupportedException) {
        SetStressUnavailable();
      } catch (Exception ex) {
        driveProblem = TrF("The last storage benchmark did not finish: {0}", ex.Message);
        ApplicationLog.Warning("Storage benchmark failed.", ex);
      } finally {
        driveCancel = null;
        cancel.Dispose();
        if (!IsDisposed && stress != null)
          testPage.ShowDrives(stress.DriveBenchmarkHistory, false, null, driveProblem);
      }
    }

    /// <summary>For the crash report: what the test engine is doing. Any thread.</summary>
    private string DescribeStress() {
      StressService? service = stress;
      if (service == null)
        return "not available";
      try {
        StressStatus? s = service.Status;
        if (!service.IsRunning || s == null)
          return benchmarkCancel != null ? "benchmark running" : driveCancel != null ? "storage benchmark running" : "idle";
        return "running " + s.Options.Kind + ", " + s.Options.Intensity + ", " +
          TestText.Clock(s.Elapsed) + " of " + TestText.Clock(s.Options.Duration) + ", " +
          s.Errors.ToString(CultureInfo.InvariantCulture) + " errors";
      } catch (Exception) {
        return "(could not be read)";
      }
    }
  }
}
