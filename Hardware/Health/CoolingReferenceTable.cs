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
using System.Text.RegularExpressions;

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>One kind of cooler with its usual range, such as "240 mm AIO: 0.26–0.38 °C/W".</summary>
  public sealed class CoolingReferenceRow {

    internal CoolingReferenceRow(string cooler, double low, double high) {
      Cooler = cooler;
      Low = low;
      High = high;
    }

    /// <summary>"Tower air cooler", "240 mm AIO", "Triple-fan card".</summary>
    public string Cooler { get; }
    public double Low { get; }
    public double High { get; }

    public bool Contains(double value) {
      return value >= Low && value <= High;
    }

    /// <summary>How far a value is from the range, 0 inside it.</summary>
    internal double Distance(double value) {
      return value < Low ? Low - value : value > High ? value - High : 0;
    }
  }

  /// <summary>
  /// Typical values for one class of part (such as "desktop processor, up to
  /// 150 W"), and the anchors that turn a measured value into a 0–100 score.
  /// Lower values are better for every class.
  /// </summary>
  public sealed class CoolingReferenceClass {

    internal CoolingReferenceClass(string id, string name, string unit, double best, double excellent,
      double good, double fair, double zero, params CoolingReferenceRow[] rows) {
      Id = id;
      Name = name;
      Unit = unit;
      Best = best;
      Excellent = excellent;
      Good = good;
      Fair = fair;
      Zero = zero;
      Rows = rows;
    }

    /// <summary>A stable key, such as "cpu-desktop".</summary>
    public string Id { get; }

    /// <summary>"desktop processor, up to 150 W".</summary>
    public string Name { get; }

    /// <summary>"°C/W" (above room per watt) or "°C" (above room).</summary>
    public string Unit { get; }

    /// <summary>The value that scores 100.</summary>
    public double Best { get; }

    /// <summary>Values up to here score 85 or more (Excellent).</summary>
    public double Excellent { get; }

    /// <summary>Values up to here score 65 or more (Good).</summary>
    public double Good { get; }

    /// <summary>Values up to here score 45 or more (Fair); above is Weak.</summary>
    public double Fair { get; }

    /// <summary>The value that scores 0.</summary>
    public double Zero { get; }

    /// <summary>Usual ranges per cooler, best cooling last.</summary>
    public IReadOnlyList<CoolingReferenceRow> Rows { get; }

    /// <summary>0–100 from the anchors, linear between them.</summary>
    public double Score(double value) {
      if (double.IsNaN(value))
        return double.NaN;
      double[] x = { Best, Excellent, Good, Fair, Zero };
      double[] y = { 100, 85, 65, 45, 0 };
      if (value <= x[0])
        return 100;
      for (int i = 1; i < x.Length; i++)
        if (value <= x[i])
          return y[i - 1] + (y[i] - y[i - 1]) * (value - x[i - 1]) / (x[i] - x[i - 1]);
      return 0;
    }

    /// <summary>The cooler whose usual range holds the value (the better one when two do), or the nearest.</summary>
    public CoolingReferenceRow? Closest(double value) {
      CoolingReferenceRow? best = null;
      double bestDistance = double.MaxValue;
      // Best cooling last, so on a tie (overlapping ranges) the better cooler wins.
      foreach (CoolingReferenceRow row in Rows) {
        double d = row.Distance(value);
        if (d <= bestDistance) {
          best = row;
          bestDistance = d;
        }
      }
      return best;
    }

    /// <summary>"tower air cooler 0.32–0.48, 240 mm AIO 0.26–0.38".</summary>
    public string RangesText() {
      List<string> parts = new List<string>();
      foreach (CoolingReferenceRow row in Rows)
        parts.Add(row.Cooler + " " + CoolingReferenceTable.Number(row.Low, Unit) + "–" +
          CoolingReferenceTable.Number(row.High, Unit));
      return string.Join(", ", parts);
    }
  }

  /// <summary>
  /// Rough reference values for the cooling efficiency score: how warm parts
  /// of a class usually run above room temperature, per watt for processors,
  /// graphics cards and the power stage, and in plain degrees for drives.
  ///
  /// <para>The numbers are rounded from typical sustained-load results in
  /// public cooler and graphics card reviews (package or core temperature
  /// minus room temperature, divided by the package or board power). They are
  /// a guide, not a measurement standard: chip, paste, case and the review's
  /// method all move them by 20 % or more, and the score says so.</para>
  /// </summary>
  public static class CoolingReferenceTable {

    // ---- processors -------------------------------------------------------------------

    /// <summary>Laptop processors: the whole laptop is the cooler.</summary>
    public static readonly CoolingReferenceClass CpuLaptop = new CoolingReferenceClass(
      "cpu-laptop", Tr("laptop processor"), "°C/W", 0.45, 0.70, 1.10, 1.60, 3.0,
      new CoolingReferenceRow(Tr("thin laptop"), 1.20, 2.50),
      new CoolingReferenceRow(Tr("gaming laptop"), 0.60, 1.30));

    /// <summary>
    /// Desktop processors with one small chiplet (Ryzen 5 and 7 since the
    /// 3000 series, X3D included): the heat comes from a small area, so they
    /// run warmer per watt with any cooler.
    /// </summary>
    public static readonly CoolingReferenceClass CpuDense = new CoolingReferenceClass(
      "cpu-dense", Tr("desktop processor with one compute chiplet"), "°C/W", 0.32, 0.45, 0.62, 0.80, 1.4,
      new CoolingReferenceRow(Tr("stock or low-profile cooler"), 0.75, 1.10),
      new CoolingReferenceRow(Tr("tower air cooler"), 0.50, 0.75),
      new CoolingReferenceRow(Tr("240 mm AIO"), 0.42, 0.62),
      new CoolingReferenceRow(Tr("360 mm AIO"), 0.36, 0.55));

    /// <summary>Desktop processors drawing up to 150 W under heavy load.</summary>
    public static readonly CoolingReferenceClass CpuDesktop = new CoolingReferenceClass(
      "cpu-desktop", Tr("desktop processor, up to 150 W"), "°C/W", 0.18, 0.28, 0.40, 0.55, 1.1,
      new CoolingReferenceRow(Tr("stock cooler"), 0.55, 0.90),
      new CoolingReferenceRow(Tr("tower air cooler"), 0.32, 0.48),
      new CoolingReferenceRow(Tr("240 mm AIO"), 0.26, 0.38),
      new CoolingReferenceRow(Tr("360 mm AIO"), 0.22, 0.33));

    /// <summary>Desktop processors drawing 150 W or more.</summary>
    public static readonly CoolingReferenceClass CpuHighPower = new CoolingReferenceClass(
      "cpu-high", Tr("desktop processor, 150 W and more"), "°C/W", 0.15, 0.24, 0.32, 0.42, 0.8,
      new CoolingReferenceRow(Tr("tower air cooler"), 0.30, 0.42),
      new CoolingReferenceRow(Tr("240 mm AIO"), 0.25, 0.34),
      new CoolingReferenceRow(Tr("360 mm AIO"), 0.19, 0.28),
      new CoolingReferenceRow(Tr("custom water loop"), 0.15, 0.22));

    // ---- graphics cards ----------------------------------------------------------------

    public static readonly CoolingReferenceClass GpuLaptop = new CoolingReferenceClass(
      "gpu-laptop", Tr("laptop graphics"), "°C/W", 0.25, 0.35, 0.55, 0.80, 1.5,
      new CoolingReferenceRow(Tr("thin laptop"), 0.55, 1.00),
      new CoolingReferenceRow(Tr("gaming laptop"), 0.35, 0.65));

    public static readonly CoolingReferenceClass GpuLow = new CoolingReferenceClass(
      "gpu-low", Tr("graphics card, up to 150 W"), "°C/W", 0.17, 0.25, 0.36, 0.50, 0.9,
      new CoolingReferenceRow(Tr("blower or single-fan card"), 0.35, 0.55),
      new CoolingReferenceRow(Tr("dual-fan card"), 0.25, 0.40));

    public static readonly CoolingReferenceClass GpuMid = new CoolingReferenceClass(
      "gpu-mid", Tr("graphics card, 150 to 280 W"), "°C/W", 0.10, 0.15, 0.21, 0.28, 0.5,
      new CoolingReferenceRow(Tr("blower card"), 0.22, 0.32),
      new CoolingReferenceRow(Tr("dual-fan card"), 0.16, 0.24),
      new CoolingReferenceRow(Tr("triple-fan card"), 0.12, 0.19));

    public static readonly CoolingReferenceClass GpuHigh = new CoolingReferenceClass(
      "gpu-high", Tr("graphics card, 280 W and more"), "°C/W", 0.06, 0.11, 0.15, 0.20, 0.35,
      new CoolingReferenceRow(Tr("dual-fan card"), 0.12, 0.17),
      new CoolingReferenceRow(Tr("triple-fan card"), 0.09, 0.14),
      new CoolingReferenceRow(Tr("water block"), 0.05, 0.09));

    // ---- the rest ----------------------------------------------------------------------

    /// <summary>Drives report no power: °C above room under heavy use.</summary>
    public static readonly CoolingReferenceClass Drive = new CoolingReferenceClass(
      "drive", Tr("drive"), "°C", 6, 12, 20, 30, 50,
      new CoolingReferenceRow(Tr("drive without heatsink or airflow"), 18, 35),
      new CoolingReferenceRow(Tr("drive with a heatsink or in airflow"), 8, 20));

    /// <summary>The power stage: °C above room per watt of processor power.</summary>
    public static readonly CoolingReferenceClass Vrm = new CoolingReferenceClass(
      "vrm", Tr("motherboard power stage"), "°C/W", 0.07, 0.12, 0.20, 0.32, 0.7,
      new CoolingReferenceRow(Tr("board with small or no heatsinks"), 0.25, 0.50),
      new CoolingReferenceRow(Tr("board with large heatsinks"), 0.08, 0.18));

    /// <summary>Every class, for tests and documentation.</summary>
    public static IReadOnlyList<CoolingReferenceClass> All { get; } = new[] {
      CpuLaptop, CpuDense, CpuDesktop, CpuHighPower, GpuLaptop, GpuLow, GpuMid, GpuHigh, Drive, Vrm
    };

    /// <summary>Processors at or above this heavy-load power use the high-power class.</summary>
    public const double HighPowerCpu = 150;

    /// <summary>Below this heavy-load power a processor is treated as a laptop part when its name does not say.</summary>
    public const double LaptopCpuPower = 40;

    // A laptop model number: Intel i7-1260P / 13700H / 14900HX / Core Ultra 7 155H / 258V,
    // AMD Ryzen 7 7840HS / 5800U.
    private static readonly Regex LaptopModel = new Regex(@"\b(?:i[3579]-)?\d{3,5}(?:U|H|HS|HX|HK|P|V)\b",
      RegexOptions.CultureInvariant);

    private static readonly Regex DenseRyzen = new Regex(@"Ryzen\s+[57]\s+(?:PRO\s+)?([3579])\d{3}(X3D|XT|X|F)?\b",
      RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// The class for a part, from its kind, name and mean power under heavy
    /// load (NaN when unknown). Null for kinds without references (chipset, memory).
    /// </summary>
    public static CoolingReferenceClass? Lookup(CoolingComponentKind kind, string? hardwareName, double heavyPower) {
      string name = hardwareName ?? "";
      switch (kind) {
        case CoolingComponentKind.Cpu:
          if (IsLaptopCpu(name) || (!double.IsNaN(heavyPower) && heavyPower < LaptopCpuPower))
            return CpuLaptop;
          if (IsDenseCpu(name))
            return CpuDense;
          return !double.IsNaN(heavyPower) && heavyPower >= HighPowerCpu ? CpuHighPower : CpuDesktop;
        case CoolingComponentKind.Gpu:
          if (name.IndexOf("Laptop", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("Mobile", StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("Max-Q", StringComparison.OrdinalIgnoreCase) >= 0)
            return GpuLaptop;
          if (double.IsNaN(heavyPower) || heavyPower < 150)
            return GpuLow;
          return heavyPower < 280 ? GpuMid : GpuHigh;
        case CoolingComponentKind.Drive:
          return Drive;
        case CoolingComponentKind.Vrm:
          return Vrm;
        default:
          return null;
      }
    }

    internal static bool IsLaptopCpu(string name) {
      return name.IndexOf("Mobile", StringComparison.OrdinalIgnoreCase) >= 0 || LaptopModel.IsMatch(name);
    }

    /// <summary>Ryzen 5 and 7 desktop parts from the 3000 series on, without integrated graphics (G).</summary>
    internal static bool IsDenseCpu(string name) {
      Match m = DenseRyzen.Match(name);
      return m.Success && m.Groups[1].Value != "4"; // the 4000 desktop parts are monolithic APUs
    }

    internal static string Number(double value, string unit) {
      return unit == "°C"
        ? value.ToString("0", CultureInfo.InvariantCulture)
        : value.ToString("0.00", CultureInfo.InvariantCulture);
    }
  }
}
