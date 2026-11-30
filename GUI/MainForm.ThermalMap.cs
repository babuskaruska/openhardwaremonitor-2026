/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// The thermal map on the Health page (its Map view). The layout is built
  /// from the sensor tree after a poll, when the view first opens and again
  /// after hardware comes or goes; then each poll only reads the bound sensors
  /// and repaints the parts that changed. Nothing runs while the map is hidden.
  /// </summary>
  partial class MainForm {

    private bool thermalMapDirty = true;

    private void InitializeThermalMap(HealthPanel page) {
      ThermalMapView map = page.Map;
      map.Fahrenheit = () => unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit;
      map.HistoryRequested += (sender, sensor) => ShowHistory(sensor);
      map.ModuleRequested += (sender, id) => page.Reveal(id);
      computer.HardwareAdded += delegate { thermalMapDirty = true; };
      computer.HardwareRemoved += delegate { thermalMapDirty = true; };
    }

    /// <summary>In the refresh after each sensor update (the sensor thread waits meanwhile).</summary>
    private void UpdateThermalMap() {
      HealthPanel? page = healthPage;
      if (page == null || !page.MapShown || !page.Visible)
        return;
      if (thermalMapDirty || page.Map.MapLayout == null) {
        thermalMapDirty = false;
        page.Map.SetLayout(ThermalMapLayout.Create(ThermalMapBuilder.FromComputer(computer)));
        page.LayoutContent();
        return;
      }
      page.Map.UpdateValues();
    }
  }
}
