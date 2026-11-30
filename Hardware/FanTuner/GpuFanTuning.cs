/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.Hardware {

  /// <summary>
  /// The fan curve tuner on an NVIDIA graphics card's fans. They cannot be
  /// calibrated like a motherboard fan (the driver owns the low range), so
  /// the tuner's floor is the card's own minimum, and never under
  /// <see cref="ZeroRpmStartDuty"/>: cards with a zero-RPM mode stop their
  /// fans below about that duty, and the tuner never asks for a stop.
  /// </summary>
  public static class GpuFanTuning {

    /// <summary>
    /// The lowest duty the tuner writes to a graphics card fan when the card
    /// reports a lower minimum: under it, cards with a zero-RPM mode may stop
    /// the fan instead of turning it slowly.
    /// </summary>
    public const float ZeroRpmStartDuty = 30;

    /// <summary>The usual target for the graphics core under load, °C.</summary>
    public const float DefaultTarget = 75;

    /// <summary>The share of the time the moderate GPU test load works.</summary>
    public const double ModerateLoadShare = 0.7;

    /// <summary>Graphics card fans the tuner can drive: NVIDIA (its fan control is verified).</summary>
    public static bool IsTunable(HardwareType? type) {
      return type == HardwareType.GpuNvidia;
    }

    /// <summary>
    /// The calibration the tuner uses for a graphics card fan: the start duty
    /// is the card's minimum, at least <see cref="ZeroRpmStartDuty"/>, and at
    /// least a measured one if there is one. The fan counts as one that stops
    /// (zero-RPM), so the planner never goes below that duty.
    /// </summary>
    public static FanCalibration CalibrationFor(float minimumDuty, float maximumDuty, FanCalibration? measured) {
      float floor = Math.Max(ZeroRpmStartDuty, float.IsFinite(minimumDuty) ? minimumDuty : 0);
      if (measured != null)
        floor = Math.Max(floor, measured.StartDuty);
      if (float.IsFinite(maximumDuty) && maximumDuty > 0)
        floor = Math.Min(floor, maximumDuty);
      return new FanCalibration(floor, floor, true);
    }

    /// <summary>
    /// The stress test's adapter for a card: the adapter of the same name,
    /// else the one with the most video memory (the discrete card); -1 when
    /// there is none.
    /// </summary>
    public static int ChooseAdapter(IReadOnlyList<(string Name, long VideoMemoryBytes)> adapters, string? cardName) {
      if (adapters.Count == 0)
        return -1;
      if (!string.IsNullOrWhiteSpace(cardName)) {
        string name = cardName!.Trim();
        for (int i = 0; i < adapters.Count; i++)
          if (string.Equals(adapters[i].Name?.Trim(), name, StringComparison.OrdinalIgnoreCase))
            return i;
        for (int i = 0; i < adapters.Count; i++) {
          string a = adapters[i].Name ?? "";
          if (a.Length > 0 && (a.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0))
            return i;
        }
      }
      int best = 0;
      for (int i = 1; i < adapters.Count; i++)
        if (adapters[i].VideoMemoryBytes > adapters[best].VideoMemoryBytes)
          best = i;
      return best;
    }
  }

  /// <summary>
  /// The tuner's controlled load for a graphics card fan: the stress
  /// engine's graphics card test at a moderate level (the card works
  /// <see cref="GpuFanTuning.ModerateLoadShare"/> of the time). The stress
  /// engine keeps its own safety stops (90 °C core, 105 °C hot spot).
  /// </summary>
  public sealed class GpuStressFanTunerLoad : IFanTunerLoad {

    private readonly StressService service;
    private readonly int adapter;
    private bool started;

    public GpuStressFanTunerLoad(StressService service, int adapter) {
      this.service = service ?? throw new ArgumentNullException(nameof(service));
      this.adapter = adapter;
    }

    public string Description {
      get { return Tr("Graphics card stress test, moderate (the card works about 70 % of the time)"); }
    }

    public bool Start(out string? problem) {
      problem = null;
      if (service.IsRunning) {
        problem = Tr("a stability test is already running");
        return false;
      }
      if (adapter < 0) {
        problem = Tr("no graphics card can run the test");
        return false;
      }
      try {
        service.Start(new StressOptions {
          Kind = StressKind.Gpu,
          GpuAdapter = adapter,
          GpuLoadShare = GpuFanTuning.ModerateLoadShare,
          // Longer than the tuner's budget; the tuner stops it when it ends.
          Duration = TimeSpan.FromMinutes(25),
          StopOnError = true
        });
        started = true;
        return true;
      } catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException) {
        problem = ex.Message;
        return false;
      }
    }

    public void Stop() {
      if (started)
        service.Stop();
      started = false;
    }

    public bool IsRunning {
      get { return started && service.IsRunning; }
    }

    public string? StopReason {
      get { return started && !service.IsRunning ? service.Status?.Message : null; }
    }
  }
}
