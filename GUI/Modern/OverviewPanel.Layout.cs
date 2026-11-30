/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// How the rack scales from two modules to a dozen or more: the order of
  /// the modules, the number of columns for the window width, one memory
  /// module for the whole kit, and compact strips for connections, power and
  /// cooling once the rack is crowded.
  /// </summary>
  partial class OverviewPanel {

    /// <summary>Narrowest a module gets before the rack drops a column (96 DPI).</summary>
    private const int MinimumModuleWidth = 340;

    /// <summary>More columns than this make the rack hard to scan on very wide screens.</summary>
    private const int MaximumColumns = 4;

    /// <summary>
    /// From this many modules on, the secondary modules (network, battery,
    /// cooling, power, external controllers) fold to a compact strip with
    /// their headline reading. Their Details toggle still unfolds the full
    /// module. A count rather than the window size decides, so modules do
    /// not change shape while the window is resized.
    /// </summary>
    private const int CompactThreshold = 7;

    /// <summary>Discrete graphics before integrated: NVIDIA, AMD, then Intel. -1 for no GPU.</summary>
    private static int GpuRank(HardwareType type) {
      switch (type) {
        case HardwareType.GpuNvidia: return 0;
        case HardwareType.GpuAti: return 1;
        case HardwareType.GpuIntel: return 2;
        default: return -1;
      }
    }

    /// <summary>Columns the window width has room for, whatever the number of modules.</summary>
    private int ColumnsThatFit(int available, int gap) {
      return Math.Max(1, Math.Min(MaximumColumns, (available + gap) / (S(MinimumModuleWidth) + gap)));
    }

    private int ColumnCount(int available, int gap) {
      // Never more columns than modules, so two modules share the width
      // instead of leaving empty columns. A wide module counts as two.
      int demand = 0;
      foreach (CardSlot slot in slots)
        if (Laid(slot))
          demand += slot.Wide ? 2 : 1;
      return Math.Max(1, Math.Min(ColumnsThatFit(available, gap), Math.Max(1, demand)));
    }

    /// <summary>Folding follows the layout: crowded secondary modules (Auto), none, or all.</summary>
    private void ApplyCompactPolicy() {
      bool crowded = LaidCount >= CompactThreshold;
      foreach (CardSlot slot in slots)
        slot.Card.Compact = currentSpec.Fold == FoldMode.Always ||
          (currentSpec.Fold == FoldMode.Auto && crowded && slot.Secondary);
    }

    // ---- memory -------------------------------------------------------------------

    /// <summary>SPD modules (DIMMs) carry the identifier /ram/dimm/n.</summary>
    private static bool IsMemoryModule(IHardware hardware) {
      return hardware.Identifier.ToString().StartsWith("/ram/dimm/", StringComparison.Ordinal);
    }

    /// <summary>
    /// One memory module for the whole kit: system memory use as the
    /// headline, each DIMM with a temperature sensor as a row, and every
    /// DIMM's SPD facts and timings in the spec sheet. Without the system
    /// memory sensors, the hottest DIMM becomes the headline.
    /// </summary>
    private void AddMemory(IHardware[] all) {
      List<IHardware> memory = all.Where(h => h.HardwareType == HardwareType.RAM).ToList();
      if (memory.Count == 0)
        return;
      IHardware system = memory.FirstOrDefault(h => !IsMemoryModule(h)) ?? memory[0];
      List<IHardware> modules = memory.Where(IsMemoryModule).ToList();
      List<IHardware> sources = new List<IHardware> { system };
      sources.AddRange(modules.Where(m => m != system));
      Add(system, () => BuildMemory(system, modules), () => sources);
    }

    /// <summary>"Corsair CMK32GX4M2E3200C16 (DIMM #1)" becomes "DIMM #1".</summary>
    internal static string ModuleLabel(string name) {
      int open = name.LastIndexOf("(DIMM", StringComparison.Ordinal);
      if (open >= 0 && name.EndsWith(")", StringComparison.Ordinal))
        return name.Substring(open + 1, name.Length - open - 2);
      return name;
    }

    private void AddModuleRows(CardModel model, IReadOnlyList<IHardware> modules, bool hero) {
      // DDR5 modules throttle at 85 °C; DDR4 thermal sensors use the same limit.
      Severity Heat(float? value) => AtLeast(value, 70, 85);
      ISensor? hottest = null;
      foreach (IHardware module in modules) {
        ISensor? temperature = AllSensors(module).FirstOrDefault(s =>
          s.SensorType == SensorType.Temperature && HasValue(s));
        if (temperature == null)
          continue;
        if (hottest == null || temperature.Value > hottest.Value)
          hottest = temperature;
        model.Rows.Add(new CardMetric(ModuleLabel(module.Name), Temperature(temperature.Value),
          Heat(temperature.Value)));
      }
      if (!hero)
        return;
      model.Title = Tr("Memory");
      if (hottest != null)
        SetHero(model, hottest.Value, Tr("Hottest module"), Heat(hottest.Value), hottest);
      else
        model.Note = AccessNote(Tr("Memory temperatures"));
    }
  }
}
