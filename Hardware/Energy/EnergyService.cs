/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;

namespace OpenHardwareMonitor.Hardware.Energy {

  /// <summary>
  /// Power and running cost of the whole PC. CONTRACT STUB: the public
  /// members below are what the user interface uses; the energy engine
  /// replaces the bodies (and may add members). Threading follows
  /// <see cref="Health.CoolingHealthService"/>: <see cref="Sample"/> runs on
  /// the sensor thread, cheap and allocation-free; everything else may be
  /// called from any thread.
  /// </summary>
  public sealed class EnergyService {

    public const string FileName = "energy-history.json";

    // Settings keys (values are invariant-culture strings).
    public const string EnabledSetting = "energy.enabled";             // "true" (default) / "false"
    public const string PriceModeSetting = "energy.priceMode";         // PriceMode name, default None
    public const string FixedPriceSetting = "energy.price";            // per kWh, e.g. "0.18"
    public const string DayPriceSetting = "energy.dayPrice";
    public const string NightPriceSetting = "energy.nightPrice";
    public const string NightStartSetting = "energy.nightStart";       // hour 0-23, default 22
    public const string NightEndSetting = "energy.nightEnd";           // hour 0-23, default 7
    public const string WeekendNightSetting = "energy.weekendIsNight"; // "true" / "false"
    public const string SpotAreaSetting = "energy.spotArea";           // bidding zone, e.g. "EE"
    public const string SpotExtraSetting = "energy.spotExtra";         // per kWh added to the exchange price (margin, network fee, excise)
    public const string VatSetting = "energy.vatPercent";              // applied to spot price + extra, e.g. "24"
    public const string CurrencySetting = "energy.currency";           // ISO code, default from the region
    public const string PsuEfficiencySetting = "energy.psuEfficiency"; // percent, default 88
    public const string RestWattsSetting = "energy.restWatts";         // "auto" or watts for board, memory, drives, fans
    public const string MonitorWattsSetting = "energy.monitorWatts";   // watts to add for a monitor, default 0
    public const string CalibrationSetting = "energy.calibration";     // factor from a wall meter, default 1

    private readonly IComputer computer;
    private readonly ISettings settings;

    /// <param name="dataDirectory">The folder for <see cref="FileName"/>, normally
    /// <see cref="Maintenance.AppDataPaths.Root"/>.</param>
    public EnergyService(IComputer computer, ISettings settings, string dataDirectory) {
      this.computer = computer ?? throw new ArgumentNullException(nameof(computer));
      this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
      FilePath = System.IO.Path.Combine(dataDirectory, FileName);
    }

    public string FilePath { get; }

    public bool Enabled { get; set; } = true;

    /// <summary>The latest reading; null before the first sample.</summary>
    public PowerReading? Current => null;

    /// <summary>Raised (on the thread that caused it) when the report changed in a way worth a repaint: a new hour, new prices, changed settings.</summary>
    public event EventHandler? Changed;

    /// <summary>Called on the sensor thread after every sensor update.</summary>
    public void Sample() {
    }

    /// <summary>A fresh snapshot; cheap enough to call once a second.</summary>
    public EnergyReport Report() {
      return new EnergyReport { GeneratedUtc = DateTime.UtcNow };
    }

    /// <summary>Re-reads the settings keys above after the user changed them.</summary>
    public void ReloadSettings() {
      Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Downloads today's and tomorrow's exchange prices when <see cref="PriceMode.Spot"/> is chosen and they are missing or stale. Does nothing otherwise.</summary>
    public Task RefreshPricesAsync(CancellationToken cancellation) {
      return Task.CompletedTask;
    }

    /// <summary>Scales the estimate so that the current reading equals what a wall meter shows.</summary>
    public void Calibrate(double wallMeterWatts) {
    }

    /// <summary>Forgets the calibration.</summary>
    public void ClearCalibration() {
    }

    /// <summary>The bidding zones <see cref="PriceMode.Spot"/> supports, code and name.</summary>
    public static (string Code, string Name)[] SpotAreas => Array.Empty<(string, string)>();

    public void Load() {
    }

    public bool Save() {
      return true;
    }

    /// <summary>Deletes everything recorded.</summary>
    public void ResetData() {
    }
  }
}
