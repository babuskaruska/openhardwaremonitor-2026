/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Lighter in the tray: when the window has been hidden or minimized for
  /// two minutes, the interface lets go of what it keeps only to paint
  /// faster (pre-rendered card and chart bitmaps, cached brushes and pens,
  /// the rows of settings categories not on screen), and the managed heap is
  /// compacted and handed back to Windows. Sensors, history, alerts, fan
  /// curves and logging keep running untouched. Everything released is
  /// rebuilt by the first paint after the window comes back; that paint is
  /// timed and logged.
  /// </summary>
  partial class MainForm {

    /// <summary>Seconds the window must stay away before the release; for tests and the perf harness.</summary>
    internal const string TrayReleaseDelaySetting = "tray.releaseDelaySeconds";
    internal const int DefaultTrayReleaseDelaySeconds = 120;

    private System.Windows.Forms.Timer? trayReleaseTimer;
    private bool uiReleased;
    private Stopwatch? firstShowClock;

    /// <summary>Called from InitializePages, once the pages exist.</summary>
    private void InitializeTrayLight() {
      int seconds = Math.Max(5, settings.GetValue(TrayReleaseDelaySetting, DefaultTrayReleaseDelaySeconds));
      trayReleaseTimer = new System.Windows.Forms.Timer { Interval = seconds * 1000 };
      trayReleaseTimer.Tick += delegate {
        trayReleaseTimer.Stop();
        if (IsWindowAway && !IsDisposed)
          ReleaseUiResources();
      };
      VisibleChanged += delegate { OnWindowAwayChanged(); };
      Resize += delegate { OnWindowAwayChanged(); };
      FormClosed += delegate { trayReleaseTimer.Dispose(); };
      OnWindowAwayChanged();
    }

    private bool IsWindowAway => !Visible || WindowState == FormWindowState.Minimized;

    private void OnWindowAwayChanged() {
      if (trayReleaseTimer == null)
        return;
      if (IsWindowAway) {
        if (!uiReleased && !trayReleaseTimer.Enabled)
          trayReleaseTimer.Start();
        return;
      }
      trayReleaseTimer.Stop();
      if (!uiReleased)
        return;
      uiReleased = false;
      // Times the first paint after the release: the cards and charts
      // rebuild their bitmaps there.
      firstShowClock = Stopwatch.StartNew();
      Application.Idle += LogFirstShow;
    }

    private void LogFirstShow(object? sender, EventArgs e) {
      Application.Idle -= LogFirstShow;
      if (firstShowClock == null)
        return;
      ApplicationLog.Info("Window shown again after the tray release; the first paint took " +
        firstShowClock.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms.");
      firstShowClock = null;
    }

    /// <summary>Frees what the hidden interface does not need. UI thread.</summary>
    internal void ReleaseUiResources() {
      Stopwatch clock = Stopwatch.StartNew();
      long before = PrivateBytes();
      int controls = UiCaches.Release(this);
      int categories = 0;
      if (settingsPage != null && settingsBuilt && pages.Length > 0 && pages[currentPage] != settingsPage) {
        // The update section is refreshed while a download runs; it stays.
        categories = settingsPage.ReleaseCategories(c => c.Id == SettingsCategories.Updates);
      }
      PaintCache.Clear();
      // Compacts the heap and returns the free space to Windows; a hidden
      // window has no frame to stutter.
      GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
      GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
      uiReleased = true;
      long after = PrivateBytes();
      GCMemoryInfo heap = GC.GetGCMemoryInfo(GCKind.Any);
      ApplicationLog.Info("Window hidden for a while: released " + controls.ToString(CultureInfo.InvariantCulture) +
        " paint caches and " + categories.ToString(CultureInfo.InvariantCulture) + " settings categories in " +
        clock.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + " ms; private memory " +
        Megabytes(before) + " → " + Megabytes(after) + " MB (managed heap " + Megabytes(heap.HeapSizeBytes) + " MB, " +
        Megabytes(heap.TotalCommittedBytes) + " MB committed).");
    }

    private static long PrivateBytes() {
      try {
        using (Process process = Process.GetCurrentProcess())
          return process.PrivateMemorySize64;
      } catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) {
        return 0;
      }
    }

    private static string Megabytes(long bytes) {
      return (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture);
    }
  }
}
