/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Energy;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Energy in the application: the engine samples on the sensor thread
  /// (PollOnSensorThread) and saves its history by itself every ten minutes;
  /// this part loads it off the UI thread, saves it on exit, asks for
  /// exchange prices when they are chosen, adds the "This PC" sensors, feeds
  /// the Energy page and the overview's power readout, and builds
  /// Settings › Energy.
  ///
  /// Cost while idle: one smoothed number and a ring of 300 floats per
  /// sensor update. The page does nothing while hidden; the overview reads
  /// the latest reading each update and the report once a minute.
  /// </summary>
  partial class MainForm {

    private const int EnergyTrendLength = 300;
    // The engine throttles itself (and does nothing unless the exchange price is chosen).
    private static readonly TimeSpan EnergyPriceInterval = TimeSpan.FromSeconds(60);

    private EnergyService? energy;
    private Task? energyLoad, energyPrices;
    private readonly CancellationTokenSource energyCancel = new CancellationTokenSource();
    private System.Windows.Forms.Timer? energyPriceTimer, energyReloadTimer;
    private EnergyPanel? energyPage;
    private int energyChangeQueued;

    // The live reading, smoothed lightly so one-second spikes do not jump
    // the digits, and the last five minutes of it for the page's trend.
    private double energyWatts = double.NaN;
    // What the readouts show: it follows the smoothed reading only when that
    // moved by 2 W (1 % above 200 W) or after five seconds, so an idle PC does
    // not roll its digits every second.
    private double energyShown = double.NaN;
    private int energyHold;
    private readonly float[] energyTrend = new float[EnergyTrendLength];
    private int energyTrendCount, energyTrendNext;

    // The overview's line about today, from the report once a minute.
    private string? energyCaption, energyCaptionInline;
    private DateTime energyCaptionUtc = DateTime.MinValue;

    /// <summary>Called from InitializePages, before sensor polling starts.</summary>
    private void InitializeEnergy() {
      energy = new EnergyService(computer, settings, AppDataPaths.Root);
      EnergyService service = energy;
      // "This PC" (wall power, parts, energy today and in total) as ordinary
      // sensors for the tray, gadget, logging and integrations. Before the
      // sensor thread opens the computer.
      service.AttachSensors(computer);
      server.Energy = service;
      DiagnosticsExport.EnergyReport = () => service.Report();

      // The history grows to a few hundred kilobytes; read it off the UI thread.
      energyLoad = Task.Run(() => {
        try {
          service.Load();
          if (service.LoadProblem != null)
            ApplicationLog.Warning("Energy: " + service.LoadProblem);
        } catch (Exception ex) {
          NonFatalErrors.Report("Energy", ex);
        }
      });
      energyLoad.ContinueWith(_ => {
        OnEnergyChanged(null, EventArgs.Empty);
        UiThread.Redirect(RefreshEnergyPrices);
        UiThread.Redirect(RefreshEnergyCo2);
      }, System.Threading.Tasks.TaskScheduler.Default);

      // The engine saves its history every ten minutes by itself while it changed.

      // Exchange prices: asked every minute; the engine downloads only when
      // today's or tomorrow's are missing or stale, and backs off on failures.
      energyPriceTimer = new System.Windows.Forms.Timer { Interval = (int)EnergyPriceInterval.TotalMilliseconds };
      energyPriceTimer.Tick += delegate {
        RefreshEnergyPrices();
        RefreshEnergyCo2(); // MainForm.Co2.cs
      };
      energyPriceTimer.Start();

      // Typed settings apply after a short pause, not on every keystroke.
      energyReloadTimer = new System.Windows.Forms.Timer { Interval = 600 };
      energyReloadTimer.Tick += delegate {
        energyReloadTimer.Stop();
        RunEnergyAction(service.ReloadSettings);
        RefreshEnergyPrices();
        RefreshEnergyCo2();
      };

      service.Changed += OnEnergyChanged;
      InitializeEnergyPage(service);

      // After the sensor thread has stopped (MainForm_FormClosed runs first).
      FormClosed += delegate {
        energyPriceTimer.Dispose();
        energyReloadTimer.Dispose();
        energyCancel.Cancel();
        try {
          energyLoad?.Wait(TimeSpan.FromSeconds(5));
        } catch (AggregateException) {
        }
        // Not loaded yet: saving would write a nearly empty history over the file.
        if (energyLoad != null && !energyLoad.IsCompleted) {
          ApplicationLog.Warning("Energy: the history was not saved; it was still loading when the application closed.");
          return;
        }
        try {
          if (!service.Save())
            ApplicationLog.Warning("Energy: the history could not be saved.");
        } catch (Exception ex) {
          NonFatalErrors.Report("Energy", ex);
        }
      };
    }

    private bool EnergyLoaded {
      get { return energyLoad == null || energyLoad.IsCompleted; }
    }

    private PriceMode EnergyPriceMode {
      get {
        return Enum.TryParse(settings.GetValue(EnergyService.PriceModeSetting, nameof(PriceMode.None)), true,
          out PriceMode mode) ? mode : PriceMode.None;
      }
    }

    /// <summary>Asks the engine for exchange prices when they are chosen. UI thread.</summary>
    private void RefreshEnergyPrices() {
      EnergyService? service = energy;
      if (service == null || !service.Enabled || !EnergyLoaded || EnergyPriceMode != PriceMode.Spot ||
        (energyPrices != null && !energyPrices.IsCompleted) || energyCancel.IsCancellationRequested)
        return;
      CancellationToken token = energyCancel.Token;
      energyPrices = Task.Run(async () => {
        try {
          await service.RefreshPricesAsync(token).ConfigureAwait(false);
        } catch (OperationCanceledException) {
        } catch (Exception ex) {
          NonFatalErrors.Report("Energy prices", ex);
        }
      });
    }

    /// <summary>Raised on any thread; coalesced into one UI update.</summary>
    private void OnEnergyChanged(object? sender, EventArgs e) {
      if (Interlocked.Exchange(ref energyChangeQueued, 1) == 1)
        return;
      if (!UiThread.Redirect(ApplyEnergyChange))
        ApplyEnergyChange();
    }

    private void ApplyEnergyChange() {
      Volatile.Write(ref energyChangeQueued, 0);
      if (IsDisposed || energy == null)
        return;
      energyCaptionUtc = DateTime.MinValue;
      if (energyPage != null && energyPage.Visible)
        RefreshEnergyPage();
    }

    // ---- the live reading, the page and the overview ------------------------------------

    private void InitializeEnergyPage(EnergyService service) {
      energyPage = new EnergyPanel {
        Dock = DockStyle.Fill,
        Theme = uiTheme,
        Visible = false
      };
      energyPage.PriceSettingsRequested += delegate { ShowEnergySettings(true); };
      energyPage.SettingsRequested += delegate { ShowEnergySettings(); };
      energyPage.CalibrateRequested += delegate { ShowEnergyCalibration(); };
      energyPage.SetUpAccessRequested += delegate { ShowPawnIoSetup(); };
      energyPage.TurnOnRequested += delegate { SetEnergyEnabled(true); };
      overview.PowerStatus = OverviewPower;
      overview.PowerTag = OverviewPowerTag; // MainForm.SensorCustomization.cs
      overview.PowerRequested += delegate { ShowEnergyPage(); };
    }

    /// <summary>After each sensor update, on the UI thread while the sensor thread waits.</summary>
    private void UpdateEnergyLive() {
      EnergyService? service = energy;
      if (service == null)
        return;
      PowerReading? reading = service.Enabled ? service.Current : null;
      double watts = reading?.WallWatts ?? double.NaN;
      if (double.IsNaN(watts) || double.IsInfinity(watts))
        energyWatts = double.NaN;
      else
        energyWatts = double.IsNaN(energyWatts) ? watts : energyWatts + (watts - energyWatts) * 0.6;
      if (double.IsNaN(energyWatts)) {
        energyShown = double.NaN;
      } else if (double.IsNaN(energyShown) || Math.Abs(energyWatts - energyShown) >= Math.Max(2, energyShown * 0.01) ||
        ++energyHold >= 5) {
        energyShown = energyWatts;
        energyHold = 0;
      }
      energyTrend[energyTrendNext] = (float)energyWatts;
      energyTrendNext = (energyTrendNext + 1) % EnergyTrendLength;
      if (energyTrendCount < EnergyTrendLength)
        energyTrendCount++;

      // The page works only while it can be seen.
      if (energyPage != null && Animator.IsOnScreen(energyPage)) {
        RefreshEnergyPage();
        energyPage.SetLive(energyShown, energyTrend, energyTrendCount, energyTrendNext);
      }
    }

    /// <summary>For the overview's readout: cheap, allocation-free except once a minute.</summary>
    private (double Watts, string? Caption) OverviewPower() {
      EnergyService? service = energy;
      if (service == null || !service.Enabled || double.IsNaN(energyShown))
        return (double.NaN, null);
      return (energyShown, EnergyTodayCaption(service));
    }

    /// <summary>"Today 1.24 kWh · 21 c", from the report at most once a minute (or after a change).</summary>
    private string? EnergyTodayCaption(EnergyService service) {
      DateTime now = DateTime.UtcNow;
      if (EnergyLoaded && (now - energyCaptionUtc).Duration() > TimeSpan.FromMinutes(1)) {
        energyCaptionUtc = now;
        try {
          EnergyReport report = service.Report();
          energyCaption = OverviewCaption(report, false);
          energyCaptionInline = OverviewCaption(report, true);
        } catch (Exception ex) {
          NonFatalErrors.Report("Energy", ex);
          energyCaption = null;
          energyCaptionInline = null;
        }
      }
      return energyCaption;
    }

    /// <summary>"today 0.4 kWh", after another part of a sentence; with <see cref="EnergyTodayCaption"/>.</summary>
    private string? EnergyTodayInline(EnergyService service) {
      EnergyTodayCaption(service);
      return energyCaptionInline;
    }

    private static string? OverviewCaption(EnergyReport report, bool inline) {
      EnergyPeriod? today = report.Today;
      if (today == null)
        return null;
      string text = inline ? TrF("today {0}", EnergyText.Energy(today.KWh)) : TrF("Today {0}", EnergyText.Energy(today.KWh));
      if (report.PriceMode != PriceMode.None && today.Cost is double cost)
        text += "  ·  " + EnergyText.Money(cost, report.CurrencySymbol, report.CurrencyCode);
      return text;
    }

    /// <summary>Shows the current report on the Energy page. UI thread.</summary>
    private void RefreshEnergyPage() {
      EnergyService? service = energy;
      if (energyPage == null || service == null)
        return;
      if (!EnergyLoaded) {
        energyPage.ShowStarting();
        return;
      }
      try {
        energyPage.ShowReport(service.Report(), service.Enabled);
      } catch (Exception ex) {
        NonFatalErrors.Report("Energy page", ex);
      }
    }

    private void ShowEnergyPage() {
      if (energyPage == null)
        return;
      int index = Array.IndexOf(pages, energyPage);
      if (index < 0)
        return;
      ShowPage(index);
      RefreshEnergyPage();
      energyPage.SetLive(energyShown, energyTrend, energyTrendCount, energyTrendNext);
    }

    /// <summary>Opens Settings › Energy; "Add price" goes straight to the price.</summary>
    private void ShowEnergySettings(bool price = false) {
      ShowSettings(SettingsCategories.Energy, price ? EnergyPriceSection : null);
    }

    private const string EnergyPriceSection = "Electricity price";

    private void ShowEnergyCalibration() {
      EnergyService? service = energy;
      if (service == null)
        return;
      bool calibrated = IsEnergyCalibrated();
      using (EnergyCalibrateDialog dialog = new EnergyCalibrateDialog(uiTheme, () => energyWatts, calibrated)) {
        if (dialog.ShowDialog(this) != DialogResult.OK || double.IsNaN(dialog.Watts))
          return;
        RunEnergyAction(() => service.Calibrate(dialog.Watts));
      }
      settingsPage?.RefreshValues();
      // The engine limits the correction to between half and double the estimate.
      double factor = EnergyCalibration();
      if (Math.Abs(factor - EnergyService.MaxCalibration) < 1e-6 || Math.Abs(factor - EnergyService.MinCalibration) < 1e-6)
        ModernMessage.Show(this, Tr("Calibration limited"),
          factor > 1
            ? Tr("The wall meter reading is far from the estimate, so the correction was limited to double the estimate. " +
              "Check that only this PC (and the monitor, if you added its watts) is plugged into the meter, and that the PC " +
              "was at a steady load.")
            : Tr("The wall meter reading is far from the estimate, so the correction was limited to half the estimate. " +
              "Check that only this PC (and the monitor, if you added its watts) is plugged into the meter, and that the PC " +
              "was at a steady load."), Tr("Limited"), Severity.Warm);
    }

    private double EnergyCalibration() {
      string value = settings.GetValue(EnergyService.CalibrationSetting, "1");
      return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double factor) &&
        double.IsFinite(factor) && factor > 0 ? factor : 1;
    }

    private bool IsEnergyCalibrated() {
      return Math.Abs(EnergyCalibration() - 1) > 1e-6;
    }

    private void SetEnergyEnabled(bool value) {
      EnergyService? service = energy;
      if (service == null)
        return;
      // The service stores the setting itself.
      RunEnergyAction(() => service.Enabled = value);
      if (!value)
        energyWatts = energyShown = double.NaN;
      RefreshEnergyPrices();
      RefreshEnergyPage();
    }

    private void RunEnergyAction(Action action) {
      try {
        action();
      } catch (Exception ex) {
        NonFatalErrors.Report("Energy", ex);
      }
    }

    // ---- settings ---------------------------------------------------------------

    private static readonly string[] EnergyCurrencies =
      { "EUR", "USD", "GBP", "SEK", "NOK", "DKK", "PLN", "CHF", "CZK", "HUF", "CAD", "AUD" };

    private void BuildEnergySettings(SettingsPanel page) {
      EnergyService? service = energy;
      if (service == null)
        return;
      SettingsSection tracking = page.AddSection("Energy tracking",
        "Worked out from the power sensors, and stays on this PC.");
      tracking.AddToggle("Track energy", "Counts energy while OHM Bench runs (a few kilobytes a day).",
        () => service.Enabled, SetEnergyEnabled);
      tracking.AddInfo("Now", DescribeEnergy);
      tracking.AddButton("Energy page", "Power, use and cost by hour, day and month (Ctrl+5).", "Open", ShowEnergyPage);
      tracking.AddButton("Recorded energy", "Deletes every hour, day and month recorded so far. Settings and prices " +
        "are kept.", "Delete…", DeleteEnergyData);

      // Price.
      SettingsSection section = page.AddSection(EnergyPriceSection,
        "What you pay, so the Energy page can show the cost.");
      section.AddChoice("Price", "What you pay per kWh, with network fees and taxes.",
        new[] { "None", "Fixed", "Day and night", "Exchange price" },
        () => (int)EnergyPriceMode,
        index => {
          settings.SetValue(EnergyService.PriceModeSetting, ((PriceMode)index).ToString());
          ReloadEnergySettings(true);
          section.RefreshValues();
        });
      string currency = EnergyCurrency();
      section.AddEditor("Price per kWh", TrF("Everything included, in {0} per kWh, for example {1}.", currency, Example(0.18)),
        EnergyField(EnergyService.FixedPriceSetting, 90, v => v >= 0 && v < 100));
      section.ShowLastRowWhen(() => EnergyPriceMode == PriceMode.Fixed);
      section.AddEditor("Day price", TrF("Per kWh, everything included, in {0}.", currency),
        EnergyField(EnergyService.DayPriceSetting, 90, v => v >= 0 && v < 100));
      section.ShowLastRowWhen(() => EnergyPriceMode == PriceMode.DayNight);
      section.AddEditor("Night price", TrF("Per kWh, everything included, in {0}.", currency),
        EnergyField(EnergyService.NightPriceSetting, 90, v => v >= 0 && v < 100));
      section.ShowLastRowWhen(() => EnergyPriceMode == PriceMode.DayNight);
      section.AddEditor("Night starts", "When the night price begins.", EnergyHourPicker(EnergyService.NightStartSetting, 22));
      section.ShowLastRowWhen(() => EnergyPriceMode == PriceMode.DayNight);
      section.AddEditor("Night ends", "When the day price begins again.", EnergyHourPicker(EnergyService.NightEndSetting, 7));
      section.ShowLastRowWhen(() => EnergyPriceMode == PriceMode.DayNight);
      section.AddToggle("Weekends at the night price", "Saturdays and Sundays count as night all day.",
        () => settings.GetValue(EnergyService.WeekendNightSetting, "false") == "true",
        value => {
          settings.SetValue(EnergyService.WeekendNightSetting, value ? "true" : "false");
          ReloadEnergySettings(false);
        });
      section.ShowLastRowWhen(() => EnergyPriceMode == PriceMode.DayNight);

      section.AddEditor("Price area", "The exchange's bidding zone, for example EE for Estonia.", EnergyAreaPicker());
      section.ShowLastRowWhen(() => EnergyPriceMode == PriceMode.Spot);
      section.AddEditor("Extra per kWh", TrF("Added to the exchange price before VAT: your seller's margin, the network " +
        "fee and excise, in euros per kWh, for example {0}.", Example(0.09)),
        EnergyField(EnergyService.SpotExtraSetting, 90, v => v >= -10 && v < 100));
      section.ShowLastRowWhen(() => EnergyPriceMode == PriceMode.Spot);
      section.AddEditor("VAT (%)", EnergyService.DefaultVatPercent(EnergyService.DefaultSpotArea) is double vat
        ? TrF("Applied to the exchange price and the extra. Empty uses the usual rate of the area ({0} % for {1}).",
          vat.ToString("0.##", CultureInfo.CurrentCulture), EnergyService.DefaultSpotArea)
        : Tr("Applied to the exchange price and the extra. Empty uses the usual rate of the area."),
        EnergyField(EnergyService.VatSetting, 70, v => v >= 0 && v <= 100, () =>
          EnergyService.DefaultVatPercent(settings.GetValue(EnergyService.SpotAreaSetting, EnergyService.DefaultSpotArea)
            ?? EnergyService.DefaultSpotArea) is double rate ? EnergyText.ForField(EnergyText.Invariant(rate)) : null));
      section.ShowLastRowWhen(() => EnergyPriceMode == PriceMode.Spot);
      section.AddInfo("About the exchange price", () =>
        Tr("Day-ahead prices in euros are downloaded once or twice a day from a public price service (Elering for " +
        "the Baltics and Finland, Energy-Charts elsewhere). Only the price area is asked for; nothing about this PC " +
        "is sent."));
      section.ShowLastRowWhen(() => EnergyPriceMode == PriceMode.Spot);
      section.AddEditor("Currency", "For a fixed or day and night price. The exchange price is always in euros.",
        EnergyCurrencyPicker());
      section.KeywordsForLastRow("eur usd gbp money");

      // The estimate.
      SettingsSection estimate = page.AddSection("Power estimate",
        "How the draw from the wall is worked out from the parts that have power sensors.");
      estimate.AddEditor("Power supply efficiency (%)", "How much of what it takes from the wall reaches the parts. " +
        "About 85 to 92 for a good one; see its 80 PLUS rating.",
        EnergyEstimateField(EnergyField(EnergyService.PsuEfficiencySetting, 70, v => v >= 50 && v <= 99.5,
          () => EnergyText.ForField(EnergyText.Invariant(EnergyService.DefaultPsuEfficiency)))));
      ModernTextField restField = EnergyField(EnergyService.RestWattsSetting, 70, v => v >= 0 && v <= 500);
      EnergyEstimateField(restField);
      estimate.AddChoice("Rest of the PC", "Motherboard, memory, drives and fans, which have no power sensor.",
        new[] { "Automatic", "Fixed watts" },
        () => IsEnergyRestAutomatic() ? 0 : 1,
        index => {
          if (index == 0)
            settings.SetValue(EnergyService.RestWattsSetting, "auto");
          else if (IsEnergyRestAutomatic())
            settings.SetValue(EnergyService.RestWattsSetting, "40");
          // The field was filled when the page was built; show the watts now in use.
          if (index == 1 && string.IsNullOrWhiteSpace(restField.Text))
            restField.Text = EnergyText.ForField(settings.GetValue(EnergyService.RestWattsSetting, ""));
          ReloadEnergySettings(false);
          estimate.RefreshValues();
        });
      estimate.AddEditor("Rest of the PC (W)", "Watts for the motherboard, memory, drives and fans together.",
        restField);
      estimate.ShowLastRowWhen(() => !IsEnergyRestAutomatic());
      estimate.AddEditor("Monitor (W)", "Added to the total when the monitor should count; see its label or the " +
        "manufacturer's sheet. 0 leaves it out.",
        EnergyEstimateField(EnergyField(EnergyService.MonitorWattsSetting, 70, v => v >= 0 && v <= 1000, () => "0")));
      estimate.AddButton("Wall meter", null, "Calibrate…", ShowEnergyCalibration, ButtonKind.Secondary,
        () => !service.HasPowerSupplyTelemetry,
        () => service.HasPowerSupplyTelemetry
          ? Tr("Your power supply measures what it takes from the wall, so no calibration is needed.")
          : IsEnergyCalibrated()
            ? TrF("Calibrated: every figure is scaled by {0} to match the wall meter reading you entered.",
              EnergyCalibration().ToString("0.00", CultureInfo.CurrentCulture))
            : Tr("Enter what a plug-in wall meter shows, and every figure is scaled to match it."));
      estimate.AddButton("Calibration", "Go back to the estimate from the sensors alone.", "Clear", () => {
        RunEnergyAction(service.ClearCalibration);
        estimate.RefreshValues();
      });
      estimate.ShowLastRowWhen(IsEnergyCalibrated);
    }

    /// <summary>The fields of Settings › Energy › Power estimate, emptied by a reset.</summary>
    private ModernTextField[] energyEstimateFields = Array.Empty<ModernTextField>();

    private ModernTextField EnergyEstimateField(ModernTextField field) {
      ModernTextField[] list = new ModernTextField[energyEstimateFields.Length + 1];
      energyEstimateFields.CopyTo(list, 0);
      list[energyEstimateFields.Length] = field;
      energyEstimateFields = list;
      return field;
    }

    /// <summary>
    /// Settings › Energy › Reset to defaults: tracking on and the estimate
    /// automatic. Prices, currency, calibration and history are kept, because
    /// they are what the user entered or measured.
    /// </summary>
    private void ResetEnergySettings() {
      if (energy != null && !energy.Enabled)
        SetEnergyEnabled(true);
      // Empty fields stand for the defaults; emptying them removes the settings.
      foreach (ModernTextField field in energyEstimateFields)
        field.Text = "";
      settings.Remove(EnergyService.PsuEfficiencySetting);
      settings.Remove(EnergyService.MonitorWattsSetting);
      settings.SetValue(EnergyService.RestWattsSetting, "auto");
      ReloadEnergySettings(true);
    }

    /// <summary>Asks, then deletes the recorded energy (Settings › Energy and › Data and backup).</summary>
    private void DeleteEnergyData() {
      EnergyService? service = energy;
      if (service != null && ModernMessage.Confirm(this, Tr("Delete the recorded energy data?"),
        Tr("Every hour, day and month recorded so far is deleted, and the totals start from zero. Your settings " +
        "and prices are kept. This cannot be undone."), Tr("Delete")))
        RunEnergyAction(service.ResetData);
    }

    /// <summary>An example number as the user types it: "0,18" on an Estonian Windows. Either mark is accepted.</summary>
    private static string Example(double value) {
      return value.ToString("0.00", CultureInfo.CurrentCulture);
    }

    private bool IsEnergyRestAutomatic() {
      string value = settings.GetValue(EnergyService.RestWattsSetting, "auto");
      return !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    }

    private string EnergyCurrency() {
      string code = settings.GetValue(EnergyService.CurrencySetting, "");
      if (code.Length == 0) {
        try {
          code = energy?.Report().CurrencyCode ?? "EUR";
        } catch (Exception) {
          code = "EUR";
        }
      }
      return code;
    }

    /// <summary>Applies changed settings now (choices) or after typing pauses (fields).</summary>
    private void ReloadEnergySettings(bool now) {
      if (energyReloadTimer == null)
        return;
      energyReloadTimer.Stop();
      if (now) {
        RunEnergyAction(() => energy?.ReloadSettings());
        RefreshEnergyPrices();
      } else {
        energyReloadTimer.Start();
      }
    }

    /// <summary>A number field for a setting: accepts "0,18" and "0.18", stores invariant, ignores what does not parse.</summary>
    /// <param name="placeholder">What an empty field stands for (the default), shown in grey.</param>
    private ModernTextField EnergyField(string key, float width, Func<double, bool> valid,
      Func<string?>? placeholder = null) {
      ModernTextField field = new ModernTextField {
        LogicalWidth = width,
        Text = EnergyText.ForField(settings.GetValue(key, "")),
        PlaceholderSource = placeholder
      };
      field.TextChanged += delegate {
        if (EnergyText.TryParseDecimal(field.Text, out double value) && valid(value)) {
          settings.SetValue(key, EnergyText.Invariant(value));
          ReloadEnergySettings(false);
        } else if (string.IsNullOrWhiteSpace(field.Text) && key != EnergyService.RestWattsSetting) {
          settings.Remove(key);
          ReloadEnergySettings(false);
        }
      };
      return field;
    }

    /// <summary>A button that opens a menu of choices: for lists too long for a segmented control.</summary>
    private ModernButton EnergyMenuPicker(Func<string> text, Func<(string Label, string Value, bool Checked)[]> items,
      Action<string> choose) {
      ModernButton button = new ModernButton { Text = text() + "  ▾" };
      button.Click += delegate {
        ContextMenuStrip menu = new ContextMenuStrip();
        (string Label, string Value, bool Checked)[] list = items();
        if (list.Length == 0)
          menu.Items.Add(new ToolStripMenuItem(Tr("Not available yet")) { Enabled = false });
        foreach ((string label, string value, bool isChecked) in list) {
          string chosen = value;
          menu.Items.Add(new ToolStripMenuItem(label, null, delegate {
            choose(chosen);
            button.Text = text() + "  ▾";
            button.Parent?.PerformLayout();
          }) { Checked = isChecked });
        }
        menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
        menu.Show(button, new Point(0, button.Height));
      };
      return button;
    }

    private ModernButton EnergyHourPicker(string key, int fallback) {
      int Hour() {
        return int.TryParse(settings.GetValue(key, fallback.ToString(CultureInfo.InvariantCulture)),
          NumberStyles.Integer, CultureInfo.InvariantCulture, out int h) && h >= 0 && h < 24 ? h : fallback;
      }
      return EnergyMenuPicker(
        () => Hour().ToString("00", CultureInfo.InvariantCulture) + ":00",
        () => {
          (string, string, bool)[] hours = new (string, string, bool)[24];
          int current = Hour();
          for (int h = 0; h < 24; h++)
            hours[h] = (h.ToString("00", CultureInfo.InvariantCulture) + ":00", h.ToString(CultureInfo.InvariantCulture),
              h == current);
          return hours;
        },
        value => {
          settings.SetValue(key, value);
          ReloadEnergySettings(true);
        });
    }

    private ModernButton EnergyAreaPicker() {
      string Area() {
        return settings.GetValue(EnergyService.SpotAreaSetting, "");
      }
      string Name(string code) {
        foreach ((string Code, string Name) area in EnergyService.SpotAreas)
          if (area.Code == code)
            return area.Name;
        return code.Length > 0 ? code : Tr("Choose");
      }
      return EnergyMenuPicker(
        () => Name(Area()),
        () => {
          (string Code, string Name)[] areas = EnergyService.SpotAreas;
          (string, string, bool)[] items = new (string, string, bool)[areas.Length];
          string current = Area();
          for (int i = 0; i < areas.Length; i++)
            items[i] = (areas[i].Name + "  (" + areas[i].Code + ")", areas[i].Code, areas[i].Code == current);
          return items;
        },
        value => {
          settings.SetValue(EnergyService.SpotAreaSetting, value);
          ReloadEnergySettings(true);
        });
    }

    private ModernButton EnergyCurrencyPicker() {
      return EnergyMenuPicker(
        EnergyCurrency,
        () => {
          (string, string, bool)[] items = new (string, string, bool)[EnergyCurrencies.Length];
          string current = EnergyCurrency();
          for (int i = 0; i < EnergyCurrencies.Length; i++)
            items[i] = (EnergyCurrencies[i], EnergyCurrencies[i], EnergyCurrencies[i] == current);
          return items;
        },
        value => {
          settings.SetValue(EnergyService.CurrencySetting, value);
          ReloadEnergySettings(true);
        });
    }

    private string DescribeEnergy() {
      EnergyService? service = energy;
      if (service == null)
        return "";
      if (!service.Enabled)
        return Tr("Off. What was recorded is kept.");
      if (!EnergyLoaded)
        return Tr("Starting.");
      string now = double.IsNaN(energyShown) ? Tr("No power reading yet") : TrF("{0} from the wall", EnergyText.Watts(energyShown));
      string? today = EnergyTodayInline(service);
      return now + (today != null ? "  ·  " + today : "") + ".";
    }
  }
}
