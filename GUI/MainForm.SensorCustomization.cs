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
using System.Windows.Forms;
using Aga.Controls.Tree;
using Aga.Controls.Tree.NodeControls;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Energy;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Sensor confidence and customisation on the Sensors page: the Average
  /// column, marks for estimated and doubtful readings with their tooltips,
  /// the customise dialog (name, listing, correction), moving a sensor
  /// within its group, resetting extremes, the calibration wizard, and the
  /// Settings rows for all of it.
  /// </summary>
  partial class MainForm {

    private const string ShowMarksSetting = "sensorMarks";

    private TreeColumn averageColumn = null!;
    private NodeTextBox nodeTextBoxAverage = null!;
    private SensorMarkControl markControl = null!;
    private readonly ToolStripMenuItem averageMenuItem = new ToolStripMenuItem(Tr("Average"));
    private UserOption showAverage = null!;

    /// <summary>
    /// The Average column and the marks; before the modern style attaches,
    /// so the column is styled with the others.
    /// </summary>
    private void InitializeSensorColumns() {
      averageColumn = new TreeColumn { Header = "Average", SortOrder = SortOrder.None, TooltipText = null };
      averageColumn.Width = Math.Max(DpiHelper.LogicalToDeviceUnits(20), Math.Min(
        DpiHelper.LogicalToDeviceUnits(400),
        settings.GetValue("treeView.Columns." + averageColumn.Header + ".Width",
          DpiHelper.LogicalToDeviceUnits(100))));
      treeView.Columns.Add(averageColumn);

      nodeTextBoxAverage = new NodeTextBox {
        DataPropertyName = "Average",
        IncrementalSearchEnabled = true,
        LeftMargin = 3,
        ParentColumn = averageColumn,
        Trimming = System.Drawing.StringTrimming.EllipsisCharacter
      };
      nodeTextBoxAverage.DrawText += nodeTextBoxText_DrawText;
      treeView.NodeControls.Add(nodeTextBoxAverage);

      markControl = new SensorMarkControl(() => uiTheme) {
        ParentColumn = value,
        Enabled = settings.GetValue(ShowMarksSetting, true)
      };
      treeView.NodeControls.Insert(treeView.NodeControls.IndexOf(nodeTextBoxValue), markControl);

      treeView.ShowNodeToolTips = true;
      treeView.DefaultToolTipProvider = new SensorToolTipProvider();

      columnsMenuItem.DropDownItems.Add(averageMenuItem);
      showAverage = new UserOption("averageMenuItem", false, averageMenuItem, settings);
      showAverage.Changed += delegate { averageColumn.IsVisible = showAverage.Value; };
    }

    private bool ShowMarks {
      get { return markControl.Enabled; }
      set {
        markControl.Enabled = value;
        settings.SetValue(ShowMarksSetting, value);
        treeView.FullUpdate();
      }
    }

    // ---- menu -------------------------------------------------------------------

    /// <summary>The sensor menu's customisation items, after Rename and Hide.</summary>
    private void AddCustomizationMenuItems(ContextMenuStrip menu, SensorNode node) {
      ISensor sensor = node.Sensor;
      menu.Items.Add(new ToolStripMenuItem(Tr("Customize…"), null, delegate { ShowSensorCustomization(node); }));
      if (CanCalibrate(sensor))
        menu.Items.Add(new ToolStripMenuItem(Tr("Calibrate…"), null, delegate { ShowCalibration(sensor); }));
      menu.Items.Add(new ToolStripMenuItem(Tr("Reset minimum, maximum and average"), null, delegate {
        poller.RunLocked(() => {
          sensor.ResetMin();
          sensor.ResetMax();
          sensor.ResetAverage();
        });
        treeView.Invalidate();
      }));
      Node? parent = node.Parent;
      if (parent != null && parent.Nodes.Count > 1) {
        int index = parent.Nodes.IndexOf(node);
        ToolStripMenuItem up = new ToolStripMenuItem(Tr("Move up"), null, delegate { MoveSensor(node, -1); }) {
          Enabled = index > 0
        };
        ToolStripMenuItem down = new ToolStripMenuItem(Tr("Move down"), null, delegate { MoveSensor(node, 1); }) {
          Enabled = index < parent.Nodes.Count - 1
        };
        menu.Items.Add(up);
        menu.Items.Add(down);
      }
    }

    private void MoveSensor(SensorNode node, int direction) {
      if (!HardwareNode.Move(node, direction))
        return;
      TreeNodeAdv? moved = treeView.FindNode(treeModel.GetPath(node));
      if (moved != null) {
        treeView.SelectedNode = moved;
        treeView.EnsureVisible(moved);
      }
    }

    /// <summary>Temperatures (probe thermometer) and the whole-PC power (wall meter).</summary>
    private bool CanCalibrate(ISensor sensor) {
      if (sensor.SensorType == SensorType.Temperature)
        return true;
      return energy != null && IsWallPower(sensor);
    }

    private static bool IsWallPower(ISensor sensor) {
      return sensor.SensorType == SensorType.Power && sensor.Hardware?.HardwareType == HardwareType.PowerMonitor &&
        sensor.Index == 0;
    }

    private void ShowSensorCustomization(SensorNode node) {
      DialogResult result;
      using (SensorCustomizeDialog dialog = new SensorCustomizeDialog(uiTheme, node, unitManager,
        action => poller.RunLocked(action), CanCalibrate(node.Sensor)))
        result = dialog.ShowDialog(this);
      treeView.FullUpdate();
      overview.UpdateValues();
      if (result == DialogResult.Retry)
        ShowCalibration(node.Sensor);
    }

    // ---- calibration ------------------------------------------------------------

    /// <summary>The wizard for one sensor, or the chooser's (null: temperature with a list).</summary>
    private void ShowCalibration(ISensor? sensor) {
      if (sensor != null && IsWallPower(sensor)) {
        ShowPowerCalibration();
        return;
      }
      using (CalibrationWizard wizard = new CalibrationWizard(uiTheme, unitManager, sensor,
        sensor == null ? TemperatureSensors() : Array.Empty<ISensor>(),
        (s, correction) => poller.RunLocked(() => s.Correction = correction)))
        wizard.ShowDialog(this);
      treeView.FullUpdate();
      overview.UpdateValues();
      settingsPage?.RefreshValues();
    }

    private void ShowPowerCalibration() {
      EnergyService? service = energy;
      if (service == null)
        return;
      using (CalibrationWizard wizard = new CalibrationWizard(uiTheme, unitManager, new EnergyCalibrationTarget(this, service)))
        wizard.ShowDialog(this);
      settingsPage?.RefreshValues();
      RefreshEnergyPage();
    }

    private List<ISensor> TemperatureSensors() {
      List<ISensor> list = new List<ISensor>();
      foreach (SensorNode node in AllSensorNodes())
        if (node.Sensor.SensorType == SensorType.Temperature)
          list.Add(node.Sensor);
      return list;
    }

    private IEnumerable<SensorNode> AllSensorNodes() {
      Stack<Node> stack = new Stack<Node>();
      stack.Push(root);
      while (stack.Count > 0) {
        Node node = stack.Pop();
        if (node is SensorNode s) {
          yield return s;
          continue;
        }
        for (int i = node.Nodes.Count - 1; i >= 0; i--)
          stack.Push(node.Nodes[i]);
      }
    }

    /// <summary>The energy engine as the wizard sees it.</summary>
    private sealed class EnergyCalibrationTarget : IPowerCalibrationTarget {
      private readonly MainForm form;
      private readonly EnergyService service;
      public EnergyCalibrationTarget(MainForm form, EnergyService service) {
        this.form = form;
        this.service = service;
      }
      public double ShownWatts { get { return form.energyWatts; } }
      public double UncalibratedWatts { get { return service.UncalibratedWatts; } }
      public double MonitorWatts { get { return service.MonitorWatts; } }
      public double CurrentFactor { get { return form.EnergyCalibration(); } }
      public DateTime? CalibratedAtUtc { get { return service.CalibratedAtUtc; } }
      public bool Measured {
        get { return service.Current?.Source == PowerSource.MeasuredPsu; }
      }
      public double Apply(double factor) {
        double stored = double.NaN;
        form.RunEnergyAction(() => stored = service.SetCalibrationFactor(factor));
        return stored;
      }
    }

    // ---- overview -------------------------------------------------------------

    /// <summary>"EST" or "CAL" beside the PC power readout; null when measured.</summary>
    private string? OverviewPowerTag() {
      EnergyService? service = energy;
      PowerReading? reading = service != null && service.Enabled ? service.Current : null;
      if (reading == null)
        return null;
      switch (reading.Source) {
        case PowerSource.Estimated: return "EST";
        case PowerSource.Calibrated: return "CAL";
        default: return null;
      }
    }

    // ---- settings -------------------------------------------------------------

    /// <summary>Settings › Appearance: the rows after the sensor list's columns.</summary>
    private void BuildSensorListExtras(SettingsSection list) {
      list.AddToggle("Average", "The average since start or the last reset.", () => showAverage.Value,
        value => showAverage.Value = value);
      list.KeywordsForLastRow("column mean");
      list.AddToggle("Marks for estimates and doubtful readings",
        "EST before an estimate, CAL before a corrected reading, and STUCK, GAPS, JUMPS or RANGE when recent " +
        "readings look wrong. Point at a mark to see why.",
        () => ShowMarks, value => ShowMarks = value);
      list.KeywordsForLastRow("quality confidence estimated calibrated stuck source");
    }

    /// <summary>Settings › Appearance › Sensor customizations.</summary>
    private void BuildSensorCustomizationSettings(SettingsPanel page) {
      SettingsSection section = page.AddSection("Sensor customizations",
        "Names, hidden sensors, corrections and the order within a group. Right-click a sensor on the Sensors " +
        "page and choose Customize to change one.");
      section.AddInfo("Now", CustomizationSummary);
      section.AddButton("Calibrate a temperature",
        "Compare a temperature sensor with a probe thermometer and store the correction.",
        "Calibrate…", () => ShowCalibration(null));
      section.KeywordsForLastRow("probe thermometer offset correction");
      if (energy != null) {
        section.AddButton("Calibrate power with a wall meter",
          "Make the whole-PC figure match a plug-in power meter, step by step.",
          "Calibrate…", ShowPowerCalibration);
        section.KeywordsForLastRow("wall meter energy watts");
      }
      section.AddButton("Reset all customizations",
        "Every sensor gets its hardware name back, is listed again unless hidden by default, loses its " +
        "correction and returns to its place. The power calibration in Energy is kept.",
        "Reset…", ResetSensorCustomizations);
      section.KeywordsForLastRow("rename hidden offset order defaults");
    }

    private string CustomizationSummary() {
      int renamed = 0, hidden = 0, corrected = 0, moved = 0;
      foreach (SensorNode node in AllSensorNodes()) {
        ISensor s = node.Sensor;
        if (s.Name != s.DefaultName) renamed++;
        if (!node.IsVisible && !s.IsDefaultHidden) hidden++;
        if (!s.Correction.IsNone) corrected++;
        if (node.SortKey != s.Index) moved++;
      }
      List<string> parts = new List<string>();
      if (renamed > 0) parts.Add(TrN(renamed, "{0} renamed", "{0} renamed"));
      if (hidden > 0) parts.Add(TrN(hidden, "{0} hidden", "{0} hidden"));
      if (corrected > 0) parts.Add(TrN(corrected, "{0} corrected", "{0} corrected"));
      if (moved > 0) parts.Add(TrN(moved, "{0} moved", "{0} moved"));
      return parts.Count == 0 ? Tr("No customizations: every sensor shows as the hardware reports it.") :
        string.Join(", ", parts) + ".";
    }

    private void ResetSensorCustomizations() {
      if (!ModernMessage.Confirm(this, Tr("Reset all sensor customizations?"),
        Tr("Names, hidden sensors, corrections and the order within groups go back to the hardware's. This cannot " +
        "be undone."), Tr("Reset")))
        return;
      List<SensorNode> nodes = new List<SensorNode>(AllSensorNodes());
      poller.RunLocked(() => {
        foreach (SensorNode node in nodes)
          node.Sensor.Correction = SensorCorrection.None;
      });
      foreach (SensorNode node in nodes) {
        ISensor s = node.Sensor;
        if (s.Name != s.DefaultName)
          node.Text = s.DefaultName;
        if (node.IsVisible == s.IsDefaultHidden)
          node.IsVisible = !s.IsDefaultHidden;
        node.SortKey = s.Index;
      }
      foreach (Node n in root.Nodes)
        ResortHardware(n);
      treeView.FullUpdate();
      overview.UpdateValues();
      settingsPage?.RefreshValues();
    }

    private static void ResortHardware(Node node) {
      if (node is HardwareNode hardware) {
        hardware.Resort();
        foreach (Node child in hardware.Nodes)
          ResortHardware(child);
      }
    }
  }
}
