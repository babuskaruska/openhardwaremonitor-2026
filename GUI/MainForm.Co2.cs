/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Energy;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The CO₂ estimate in the application: Settings › Energy › CO₂ estimate,
  /// and the hourly intensity download, asked on the exchange price timer
  /// (every minute; the engine downloads at most once an hour and only in
  /// hourly mode, which the user chooses).
  /// </summary>
  partial class MainForm {

    private Task? energyCo2;

    /// <summary>Whether hourly intensity downloads are on now (for the Trust page).</summary>
    private bool Co2HourlyActive {
      get {
        EnergyService? service = energy;
        return service != null && service.Enabled && service.Co2.Mode == Co2Mode.Hourly &&
          Co2Service.HasHourly(service.Co2.Country) && !SafeMode.IsActive;
      }
    }

    /// <summary>Asks the engine for hourly CO₂ intensity when chosen. UI thread.</summary>
    private void RefreshEnergyCo2() {
      EnergyService? service = energy;
      if (service == null || !service.Enabled || !EnergyLoaded || service.Co2.Mode != Co2Mode.Hourly ||
        SafeMode.IsActive || (energyCo2 != null && !energyCo2.IsCompleted) || energyCancel.IsCancellationRequested)
        return;
      System.Threading.CancellationToken token = energyCancel.Token;
      energyCo2 = Task.Run(async () => {
        try {
          await service.Co2.RefreshAsync(token).ConfigureAwait(false);
        } catch (OperationCanceledException) {
        } catch (Exception ex) {
          NonFatalErrors.Report("CO2 intensity", ex);
        }
        OnEnergyChanged(null, EventArgs.Empty);
      });
    }

    private Co2Mode EnergyCo2Mode {
      get { return Co2Service.ParseMode(settings.GetValue(Co2Service.ModeSetting, "average")); }
    }

    private void BuildCo2Settings(SettingsPanel page) {
      EnergyService? service = energy;
      if (service == null)
        return;
      SettingsSection section = page.AddSection("CO₂ estimate",
        "An estimate of the emissions behind the electricity the PC used, shown on the Energy page.");
      section.AddChoice("Estimate", "The yearly average needs no network. Hourly values come from Energy-Charts " +
        "(Fraunhofer ISE) about once an hour; only the country is sent.",
        new[] { "Off", "Yearly average", "Hourly (download)" },
        () => (int)EnergyCo2Mode,
        index => {
          settings.SetValue(Co2Service.ModeSetting, Co2Service.ModeKey((Co2Mode)index));
          ReloadEnergySettings(true);
          section.RefreshValues();
        });
      section.KeywordsForLastRow("co2 carbon emissions climate footprint grid intensity");
      section.AddEditor("Country", "Whose electricity grid. Automatic follows the exchange price area, or Windows' region.",
        Co2CountryPicker());
      section.ShowLastRowWhen(() => EnergyCo2Mode != Co2Mode.Off);
      section.AddInfo("Basis", () => DescribeCo2Basis(service));
      section.ShowLastRowWhen(() => EnergyCo2Mode != Co2Mode.Off);
    }

    private string DescribeCo2Basis(EnergyService service) {
      Co2Service co2 = service.Co2;
      Co2Factor factor = Co2Factors.For(co2.Country);
      string average = TrF("{0}: {1} g CO₂e per kWh in {2} ({3}, life-cycle).",
        factor.Country == "WORLD" ? Tr("The world average") : factor.DisplayName,
        factor.GramsPerKWh.ToString("0", CultureInfo.CurrentCulture),
        factor.Year.ToString(CultureInfo.InvariantCulture), Co2Factors.Source);
      if (co2.Mode != Co2Mode.Hourly)
        return average + " " + Tr("An estimate: your supplier's mix may differ.");
      if (!Co2Service.HasHourly(co2.Country))
        return Tr("Energy-Charts has no hourly values for this country, so the yearly average is used.") + " " + average;
      string? problem = service.Report().Co2?.Problem;
      return Tr("Hourly where Energy-Charts knows the hour, else the yearly average.") + " " + average +
        (problem != null ? " " + problem : "");
    }

    private ModernButton Co2CountryPicker() {
      string Chosen() {
        return settings.GetValue(Co2Service.CountrySetting, "").Trim().ToUpperInvariant();
      }
      string Label() {
        string chosen = Chosen();
        Co2Factor? f = Co2Factors.Find(chosen);
        if (f != null)
          return f.DisplayName;
        string auto = energy?.Co2.Country ?? "";
        Co2Factor resolved = Co2Factors.For(auto);
        return TrF("Automatic ({0})", resolved.Country == "WORLD" ? Tr("world average") : resolved.DisplayName);
      }
      return EnergyMenuPicker(Label,
        () => {
          List<(string, string, bool)> items = new List<(string, string, bool)>();
          string current = Chosen();
          items.Add((Tr("Automatic"), "", current.Length == 0 || Co2Factors.Find(current) == null));
          List<Co2Factor> sorted = new List<Co2Factor>(Co2Factors.All);
          sorted.RemoveAll(f => f.Country == "EU");
          sorted.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCulture));
          foreach (Co2Factor f in sorted)
            items.Add((f.DisplayName, f.Country, f.Country == current));
          return items.ToArray();
        },
        value => {
          settings.SetValue(Co2Service.CountrySetting, value);
          ReloadEnergySettings(true);
        });
    }
  }
}
