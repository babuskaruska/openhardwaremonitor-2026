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
using System.Linq;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Modules for the hardware ported from LibreHardwareMonitor: network,
  /// battery, power supplies and coolers, and the D3D engine rows of GPUs.
  /// </summary>
  partial class OverviewPanel {

    /// <summary>MB/s (2^20 bytes) to Mbit/s, the unit network speeds are sold in.</summary>
    private const float MegabitsPerMegabyte = 1048576f * 8 / 1000000f;

    internal static string Megabits(float? megabytesPerSecond) {
      if (!megabytesPerSecond.HasValue)
        return "–";
      float mbit = megabytesPerSecond.Value * MegabitsPerMegabyte;
      CultureInfo c = CultureInfo.CurrentCulture;
      if (mbit >= 1000)
        return (mbit / 1000).ToString("F2", c) + " Gbit/s";
      if (mbit >= 1)
        return mbit.ToString(mbit < 100 ? "F1" : "F0", c) + " Mbit/s";
      return (mbit * 1000).ToString("F0", c) + " kbit/s";
    }

    // ---- GPU engines ------------------------------------------------------------

    /// <summary>
    /// The D3D engine loads of a GPU as rows with meters: 3D, copy, video
    /// decode and encode and compute. Hidden-by-default engines stay out.
    /// </summary>
    private static void AddEngineRows(CardModel model, IList<ISensor> sensors) {
      foreach (ISensor engine in sensors
        .Where(s => s.SensorType == SensorType.Load && !s.IsDefaultHidden &&
          s.Name.StartsWith("D3D ", StringComparison.Ordinal) && HasValue(s))
        .OrderBy(s => s.Index).Take(6))
        model.Rows.Add(new CardMetric(EngineLabel(engine.Name),
          Percent(engine.Value), fraction: engine.Value / 100));
    }

    /// <summary>"D3D Video Decode" becomes "Video decode engine".</summary>
    internal static string EngineLabel(string sensorName) {
      string name = sensorName.StartsWith("D3D ", StringComparison.Ordinal) ?
        sensorName.Substring(4) : sensorName;
      if (name.Length > 1)
        name = name.Substring(0, 1) + name.Substring(1).ToLowerInvariant();
      return name.Replace("3d", "3D", StringComparison.Ordinal) + " engine";
    }

    // ---- network ----------------------------------------------------------------

    /// <summary>The network module, for its data usage table while its sheet is open.</summary>
    private SensorCard? networkCard;
    private Hardware.Network.NetworkUsageReport? usageShown;
    private string usageLine = "", usageLabel = "";

    /// <summary>
    /// This month's data usage as a row ("412 GB ↓ · 38 GB ↑", with the cap
    /// as a meter), and per adapter in the sheet. From the cached report.
    /// </summary>
    private void AddNetworkUsage(CardModel model) {
      Hardware.Network.NetworkUsageReport? usage = NetworkUsage?.Invoke();
      if (usage == null || !usage.Enabled || !usage.FirstDate.HasValue)
        return;
      Hardware.Network.DataCapState cap = usage.CapState;
      // The report changes once a minute at most; its line is worded once.
      if (!ReferenceEquals(usage, usageShown)) {
        usageShown = usage;
        usageLine = Hardware.Network.NetworkUsageFormat.DownUp(usage.Cycle);
        usageLabel = usage.CycleLabel;
      }
      model.Rows.Add(new CardMetric(usageLabel, usageLine,
        cap == Hardware.Network.DataCapState.Over ? Severity.Hot
          : cap == Hardware.Network.DataCapState.Near ? Severity.Warm : Severity.Normal,
        cap == Hardware.Network.DataCapState.None ? (float?)null : (float)usage.CapUsed));
      if (networkCard == null || !networkCard.Expanded)
        return;
      SpecGroup group = new SpecGroup("Data usage", "", "Today", usage.CycleLabel, "30 days");
      foreach (Hardware.Network.AdapterUsage a in usage.Adapters)
        group.AddRow(a.Name, Hardware.Network.NetworkUsageFormat.Bytes(a.Today.Total),
          Hardware.Network.NetworkUsageFormat.Bytes(a.Cycle.Total),
          Hardware.Network.NetworkUsageFormat.Bytes(a.Last30Days.Total));
      if (usage.Adapters.Count > 1)
        group.AddRow("All", Hardware.Network.NetworkUsageFormat.Bytes(usage.TodayTotals.Total),
          Hardware.Network.NetworkUsageFormat.Bytes(usage.Cycle.Total),
          Hardware.Network.NetworkUsageFormat.Bytes(usage.Last30Days.Total));
      model.Specs.Add(group);
    }

    private CardModel BuildNetwork() {
      List<IHardware> adapters = computer.Hardware
        .Where(h => h.HardwareType == HardwareType.Network).ToList();
      CardModel model = new CardModel {
        Badge = "NET",
        Title = "Network",
        Subtitle = adapters.Count == 1 ? adapters[0].Name : adapters.Count + " adapters"
      };

      float? down = null, up = null, downloaded = null, uploaded = null;
      ISensor? busiest = null;
      ISensor? trend = null;
      foreach (IHardware adapter in adapters) {
        List<ISensor> sensors = AllSensors(adapter).ToList();
        ISensor? d = Find(sensors, SensorType.Throughput, "Download Speed");
        ISensor? u = Find(sensors, SensorType.Throughput, "Upload Speed");
        ISensor? load = Find(sensors, SensorType.Load, "Network Utilization");
        ISensor? dd = Find(sensors, SensorType.Data, "Data Downloaded");
        ISensor? ud = Find(sensors, SensorType.Data, "Data Uploaded");
        if (HasValue(d)) {
          down = (down ?? 0) + d!.Value!.Value;
          if (trend == null || d.Value > (trend.Value ?? 0))
            trend = d;
        }
        if (HasValue(u))
          up = (up ?? 0) + u!.Value!.Value;
        if (HasValue(dd))
          downloaded = (downloaded ?? 0) + dd!.Value!.Value;
        if (HasValue(ud))
          uploaded = (uploaded ?? 0) + ud!.Value!.Value;
        if (HasValue(load) && (busiest == null || load!.Value > busiest.Value))
          busiest = load;

        model.Rows.Add(new CardMetric(adapter.Name,
          "↓ " + Megabits(d?.Value) + "   ↑ " + Megabits(u?.Value),
          AtLeast(load?.Value, 80, 95), load?.Value / 100));
      }

      // The same units as the rows below: kbit/s, Mbit/s or Gbit/s.
      float mbit = (down ?? 0) * MegabitsPerMegabyte;
      float scale = mbit >= 1000 ? 0.001f : mbit >= 1 ? 1 : 1000;
      float shown = mbit * scale;
      model.HeroNumber = down.HasValue ? shown : (float?)null;
      model.HeroDecimals = mbit >= 1000 || (mbit >= 1 && mbit < 10) ? 1 : 0;
      model.HeroValue = "–";
      model.HeroUnit = mbit >= 1000 ? "Gbit/s" : mbit >= 1 ? "Mbit/s" : "kbit/s";
      model.HeroLabel = "Download";
      model.HeroSeverity = Severity.Normal;
      model.Trend = Trend(trend);
      model.TrendSensor = trend;
      model.TrendLabel = "Last 5 minutes";

      model.Metrics.Add(new CardMetric("Upload", Megabits(up)));
      model.Metrics.Add(new CardMetric("Link use", Percent(busiest?.Value),
        AtLeast(busiest?.Value, 80, 95), busiest?.Value / 100));
      model.Metrics.Add(new CardMetric("Received", Gigabytes(downloaded)));
      model.Metrics.Add(new CardMetric("Sent", Gigabytes(uploaded)));
      AddNetworkUsage(model);
      return model;
    }

    // ---- battery ----------------------------------------------------------------

    internal static string Duration(float? seconds) {
      if (!seconds.HasValue || seconds.Value < 0)
        return "–";
      return SensorTypeInfo.FormatDuration(seconds.Value);
    }

    private CardModel BuildBattery(IHardware battery) {
      List<ISensor> sensors = AllSensors(battery).ToList();
      CardModel model = new CardModel { Badge = "BAT", Title = battery.Name };

      ISensor? level = Find(sensors, SensorType.Level, "Charge Level");
      ISensor? wear = Find(sensors, SensorType.Level, "Wear Level");
      ISensor? charge = Find(sensors, SensorType.Power, "Charge Rate");
      ISensor? discharge = Find(sensors, SensorType.Power, "Discharge Rate");
      ISensor? remaining = Find(sensors, SensorType.TimeSpan, "Remaining Time");
      ISensor? voltage = Find(sensors, SensorType.Voltage, "Voltage");
      ISensor? design = Find(sensors, SensorType.Energy, "Designed Capacity");
      ISensor? full = Find(sensors, SensorType.Energy, "Fully-Charged Capacity");

      bool charging = (charge?.Value ?? 0) > 0;
      bool discharging = (discharge?.Value ?? 0) > 0;
      model.Subtitle = "Battery  ·  " + (charging ? "charging" : discharging ? "on battery" :
        "plugged in");
      if (HasValue(design))
        model.Subtitle += "  ·  " + (design!.Value!.Value / 1000).ToString("F0",
          CultureInfo.CurrentCulture) + " Wh design";

      // A low charge is the state worth colouring; a full battery is calm.
      Severity low = !HasValue(level) || charging ? Severity.Normal
        : level!.Value <= 10 ? Severity.Hot : level.Value <= 20 ? Severity.Warm : Severity.Normal;
      SetHeroPercent(model, level?.Value, charging ? "Charge  ·  charging" : "Charge",
        low, level);

      model.Metrics.Add(new CardMetric(charging ? "Charging at" : "Drawing",
        Watts(charging ? charge?.Value : discharge?.Value)));
      model.Metrics.Add(FromSensor(discharging ? "Time left" : "Remaining time",
        Duration(remaining?.Value), remaining));
      model.Metrics.Add(new CardMetric("Wear", Percent(wear?.Value),
        AtLeast(wear?.Value, 30, 50), wear?.Value / 100));
      if (HasValue(full) && HasValue(design))
        model.Rows.Add(new CardMetric("Full charge capacity",
          (full!.Value!.Value / 1000).ToString("F1", CultureInfo.CurrentCulture) + " of " +
          (design!.Value!.Value / 1000).ToString("F1", CultureInfo.CurrentCulture) + " Wh",
          fraction: full.Value / design.Value));
      if (HasValue(voltage))
        model.Rows.Add(new CardMetric("Voltage", Volts(voltage!.Value)));
      return model;
    }

    // ---- power supplies ---------------------------------------------------------

    private CardModel BuildPsu(IHardware psu) {
      List<ISensor> sensors = AllSensors(psu).ToList();
      CardModel model = new CardModel { Badge = "PSU", Title = psu.Name,
        Subtitle = "Power supply" };

      ISensor? output = Find(sensors, SensorType.Power, "Output");
      ISensor? input = Find(sensors, SensorType.Power, "Input");
      ISensor? efficiency = Find(sensors, SensorType.Level, "Efficiency");
      ISensor? temperature = sensors
        .Where(s => s.SensorType == SensorType.Temperature && HasValue(s))
        .OrderByDescending(s => s.Value).FirstOrDefault();
      ISensor? fan = sensors.FirstOrDefault(s => s.SensorType == SensorType.Fan && HasValue(s));

      model.HeroNumber = output?.Value ?? input?.Value;
      model.HeroDecimals = 0;
      model.HeroValue = "–";
      model.HeroUnit = "W";
      model.HeroLabel = output != null ? "Output power" : "Input power";
      model.HeroSeverity = Severity.Normal;
      ISensor? trend = output ?? input;
      model.Trend = Trend(trend);
      model.TrendSensor = trend;
      model.TrendLabel = "Last 5 minutes";

      float? eff = efficiency?.Value;
      if (!eff.HasValue && HasValue(output) && HasValue(input) && input!.Value > 1)
        eff = 100 * output!.Value / input.Value;
      if (HasValue(input))
        model.Metrics.Add(new CardMetric("Input", Watts(input!.Value)));
      model.Metrics.Add(new CardMetric("Efficiency", Percent(eff), fraction: eff / 100));
      model.Metrics.Add(new CardMetric("Temperature", Temperature(temperature?.Value),
        AtLeast(temperature?.Value, 55, 70)));
      model.Metrics.Add(new CardMetric("Fan", Rpm(fan?.Value)));

      foreach (ISensor rail in sensors.Where(s => s.SensorType == SensorType.Voltage &&
        HasValue(s))) {
        float? nominal = NominalVoltage(rail.Name);
        Severity severity = Severity.Normal;
        if (nominal.HasValue && nominal.Value > 3.0f) {
          float deviation = Math.Abs(rail.Value!.Value - nominal.Value) / nominal.Value;
          severity = deviation > 0.05f ? Severity.Hot : deviation > 0.03f ? Severity.Warm :
            Severity.Normal;
        }
        ISensor? current = Find(sensors, SensorType.Current, rail.Name);
        string text = Volts(rail.Value);
        if (HasValue(current))
          text += "  ·  " + current!.Value!.Value.ToString("F1", CultureInfo.CurrentCulture) + " A";
        model.Rows.Add(new CardMetric(rail.Name, text, severity));
      }
      return model;
    }

    // ---- coolers ----------------------------------------------------------------

    private CardModel BuildCooler(IHardware cooler) {
      List<ISensor> sensors = AllSensors(cooler).ToList();
      CardModel model = new CardModel { Badge = "AIO", Title = cooler.Name,
        Subtitle = "Liquid cooling" };

      List<ISensor> temperatures = sensors
        .Where(s => s.SensorType == SensorType.Temperature && HasValue(s)).ToList();
      ISensor? liquid = temperatures.FirstOrDefault(s =>
        Contains(s.Name, "Liquid") || Contains(s.Name, "Coolant")) ?? temperatures.FirstOrDefault();
      ISensor? flow = sensors.FirstOrDefault(s => s.SensorType == SensorType.Flow && HasValue(s));

      // Coolant above about 40 °C means the loop is near its capacity.
      Severity Heat(float? value) => AtLeast(value, 40, 45);
      if (liquid != null) {
        SetHero(model, liquid.Value, liquid.Name + " temperature", Heat(liquid.Value), liquid);
        SetScale(model, 20, 55, 40, 45);
      } else {
        model.HeroValue = "–";
        model.HeroLabel = "No temperature";
      }
      foreach (ISensor other in temperatures.Where(s => s != liquid).Take(3))
        model.Metrics.Add(new CardMetric(other.Name, Temperature(other.Value), Heat(other.Value)));
      if (flow != null)
        model.Metrics.Add(new CardMetric(flow.Name, flow.Value!.Value.ToString("F0",
          CultureInfo.CurrentCulture) + " L/h"));
      foreach (ISensor fan in sensors.Where(s => s.SensorType == SensorType.Fan &&
        HasValue(s)).Take(8)) {
        ISensor? duty = sensors.FirstOrDefault(s => s.SensorType == SensorType.Control &&
          s.Name == fan.Name && HasValue(s));
        model.Rows.Add(new CardMetric(fan.Name, Rpm(fan.Value), fraction: duty?.Value / 100));
      }
      return model;
    }
  }
}
