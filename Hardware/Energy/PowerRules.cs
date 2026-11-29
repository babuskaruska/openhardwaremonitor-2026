/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Text.RegularExpressions;

namespace OpenHardwareMonitor.Hardware.Energy {

  /// <summary>
  /// The rule-of-thumb watts for parts without a power sensor, in one place.
  /// They describe a typical part at a typical moment; the calibration with
  /// a wall meter corrects whatever they miss on a given PC.
  /// </summary>
  public static class PowerRules {

    /// <summary>Motherboard, chipset, USB, network and audio of a desktop, W.</summary>
    public const double DesktopBoardWatts = 15;
    /// <summary>The same in a laptop, W.</summary>
    public const double LaptopBoardWatts = 4;
    /// <summary>Losses of the processor's voltage regulators, as a share of the processor's power.</summary>
    public const double DesktopVrmLoss = 0.10;
    public const double LaptopVrmLoss = 0.06;
    /// <summary>One memory module, W.</summary>
    public const double DimmWatts = 3;
    public const double LaptopDimmWatts = 1.5;
    /// <summary>Drives, W, averaged over typical use.</summary>
    public const double NvmeWatts = 3.5;
    public const double SataSsdWatts = 1.5;
    public const double HardDiskWatts = 6;
    public const double UnknownDriveWatts = 3;
    /// <summary>A spinning case or cooler fan, W.</summary>
    public const double FanWatts = 1.5;
    /// <summary>A liquid cooler's pump, W.</summary>
    public const double PumpWatts = 4;
    /// <summary>Fans below this speed are stopped (or a header reads noise).</summary>
    public const double FanMinRpm = 150;

    /// <summary>A graphics card without a power sensor, idle and full load, W.</summary>
    public const double GpuIdleWatts = 12;
    public const double GpuFullWatts = 180;

    /// <summary>The power supply capacity assumed for the efficiency curve when unknown, W.</summary>
    public const double DefaultPsuCapacity = 650;

    /// <summary>
    /// Efficiency at a load, from the user's typical efficiency (the figure
    /// at 20-50 % load, such as 88 for an 80 PLUS Gold unit): a few points
    /// lower at very light loads and slightly lower at full load, like the
    /// published curves of most units.
    /// </summary>
    public static double PsuEfficiency(double typicalPercent, double dcWatts, double capacityWatts) {
      if (capacityWatts <= 0)
        capacityWatts = DefaultPsuCapacity;
      double f = Math.Max(0, dcWatts / capacityWatts);
      double delta;
      if (f <= 0.05) delta = -12 + (f / 0.05) * 5;            // -12 .. -7
      else if (f <= 0.10) delta = -7 + (f - 0.05) / 0.05 * 3;  // -7 .. -4
      else if (f <= 0.20) delta = -4 + (f - 0.10) / 0.10 * 3;  // -4 .. -1
      else if (f <= 0.50) delta = -1 + (f - 0.20) / 0.30 * 2;  // -1 .. +1
      else if (f <= 1.00) delta = 1 - (f - 0.50) / 0.50 * 2.5; // +1 .. -1.5
      else delta = -1.5;
      return Math.Min(99, Math.Max(50, typicalPercent + delta)) / 100.0;
    }

    private static readonly Regex Wattage = new Regex(@"(\d{3,4})\s*[A-Za-z]{0,2}\b", RegexOptions.CultureInvariant);

    /// <summary>The capacity in a power supply's name ("Corsair HX850i" is 850 W), or null.</summary>
    public static double? CapacityFromName(string name) {
      foreach (Match m in Wattage.Matches(name ?? "")) {
        if (double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Integer,
          System.Globalization.CultureInfo.InvariantCulture, out double w) && w >= 300 && w <= 2500)
          return w;
      }
      return null;
    }

    /// <summary>
    /// Idle and full-load package power of a processor from its name, for
    /// when no power sensor can be read. Desktop parts boost past their rated
    /// TDP under full load (unlocked Intel parts to about 1.6 times).
    /// </summary>
    public static (double Idle, double Full) CpuFromName(string name, bool laptop) {
      string n = (name ?? "").ToUpperInvariant();
      double tdp;
      double boost;
      bool mobile = laptop;
      Match intel = Regex.Match(n, @"\b(?:I[3579]|ULTRA\s*[3579])[\s-]+(\d{3,5})([A-Z]*)\b");
      Match amd = Regex.Match(n, @"RYZEN\s+(?:AI\s+)?(?:\d|THREADRIPPER)?\s*(?:PRO\s+)?(?:HX\s+)?(\d{3,4})([A-Z0-9]*)\b");
      if (n.Contains("THREADRIPPER")) {
        tdp = 280; boost = 1.0;
      } else if (intel.Success) {
        string s = intel.Groups[2].Value;
        if (s.StartsWith("K")) { tdp = 125; boost = 1.6; }
        else if (s == "T") { tdp = 35; boost = 1.5; }
        else if (s.StartsWith("HX")) { tdp = 55; boost = 2.0; mobile = true; }
        else if (s.StartsWith("H")) { tdp = 45; boost = 1.5; mobile = true; }
        else if (s == "P") { tdp = 28; boost = 1.5; mobile = true; }
        else if (s == "U" || s == "V") { tdp = 15; boost = 1.6; mobile = true; }
        else if (s == "Y") { tdp = 7; boost = 1.5; mobile = true; }
        else { tdp = 65; boost = 1.4; }
      } else if (amd.Success) {
        string s = amd.Groups[2].Value;
        if (s.StartsWith("X3D")) { tdp = 120; boost = 1.35; }
        else if (s.StartsWith("X")) { tdp = 105; boost = 1.35; }
        else if (s.StartsWith("HX")) { tdp = 55; boost = 1.4; mobile = true; }
        else if (s.StartsWith("HS")) { tdp = 35; boost = 1.4; mobile = true; }
        else if (s.StartsWith("H")) { tdp = 45; boost = 1.3; mobile = true; }
        else if (s.StartsWith("U")) { tdp = 15; boost = 1.8; mobile = true; }
        else if (s.StartsWith("GE")) { tdp = 35; boost = 1.3; }
        else { tdp = 65; boost = 1.35; }
      } else if (laptop) {
        tdp = 25; boost = 1.4;
      } else {
        tdp = 65; boost = 1.35;
      }
      double full = tdp * boost;
      double idle;
      if (mobile)
        idle = Math.Max(2, tdp * 0.08);
      else if (n.Contains("AMD") || n.Contains("RYZEN"))
        idle = 20;   // the I/O die keeps desktop Ryzen parts near 20 W at rest
      else
        idle = Math.Max(5, tdp * 0.08);
      return (idle, full);
    }

    /// <summary>Full-load board power of a graphics card without a power sensor, from its name.</summary>
    public static (double Idle, double Full) GpuFromName(string name) {
      string n = (name ?? "").ToUpperInvariant();
      if (n.Contains("ARC")) {
        if (n.Contains("A3")) return (8, 75);
        if (n.Contains("A5")) return (20, 175);
        if (n.Contains("A7")) return (30, 225);
        if (n.Contains("B5")) return (20, 190);
      }
      return (GpuIdleWatts, GpuFullWatts);
    }

    /// <summary>Whether a graphics adapter is built into the processor (its power is in the package).</summary>
    public static bool IsIntegratedGpuName(HardwareType type, string name) {
      string n = (name ?? "").ToUpperInvariant();
      if (type == HardwareType.GpuIntel) {
        if (Regex.IsMatch(n, @"ARC\s*\(?[A-Z]*\)?\s*[AB]\d{3}"))
          return false;   // Arc A380, A770, B580: discrete cards
        return true;      // UHD, Iris, HD Graphics, "Arc Graphics" of Core Ultra
      }
      if (type == HardwareType.GpuAti) {
        if (n.Contains("RX ") || n.Contains("PRO W") || n.Contains("RADEON VII") || n.Contains("FIREPRO"))
          return false;
        if (Regex.IsMatch(n, @"RADEON(\(TM\))?\s+GRAPHICS") || n.Contains("VEGA") ||
          Regex.IsMatch(n, @"RADEON(\(TM\))?\s+\d{3}M\b"))
          return true;
      }
      return false;
    }
  }
}
