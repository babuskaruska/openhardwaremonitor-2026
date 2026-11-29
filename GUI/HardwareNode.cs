/*
 
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.
 
  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
	
*/

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI {
  public class HardwareNode : Node {

    private readonly PersistentSettings settings;
    private readonly UnitManager unitManager;
    private readonly IHardware hardware;
    private readonly Identifier expandedIdentifier;

    private List<TypeNode> typeNodes = new List<TypeNode>();

    public HardwareNode(IHardware hardware, PersistentSettings settings, 
      UnitManager unitManager) : base() 
    {
      this.settings = settings;
      this.unitManager = unitManager;
      this.hardware = hardware;
      this.Image = Modern.ModernIcons.ForHardware(hardware.HardwareType);

      foreach (SensorType sensorType in Enum.GetValues(typeof(SensorType)))
        typeNodes.Add(new TypeNode(sensorType, hardware, settings));

      foreach (ISensor sensor in hardware.Sensors)
        SensorAdded(sensor);

      hardware.SensorAdded +=new SensorEventHandler(SensorAdded);
      hardware.SensorRemoved += new SensorEventHandler(SensorRemoved);

      this.expandedIdentifier = new Identifier(hardware.Identifier, "expanded");
      base.IsExpanded = 
        settings.GetValue(expandedIdentifier.ToString(), base.IsExpanded);
    }

    public override string Text {
      get { return hardware.Name; }
      set { hardware.Name = value; }
    }

    public IHardware Hardware {
      get { return hardware; }
    }

    public override bool IsExpanded {
      get {
        return base.IsExpanded;
      }
      set {
        if (base.IsExpanded != value) {
          base.IsExpanded = value;
          settings.SetValue(expandedIdentifier.ToString(), value);
        }
      }
    }

    private void UpdateNode(TypeNode node) {  
      if (node.Nodes.Count > 0) {
        if (!Nodes.Contains(node)) {
          int i = 0;
          while (i < Nodes.Count &&
            ((TypeNode)Nodes[i]).SensorType < node.SensorType)
            i++;
          Nodes.Insert(i, node);  
        }
      } else {
        if (Nodes.Contains(node))
          Nodes.Remove(node);
      }
    }

    private void SensorRemoved(ISensor sensor) {
      if (UiThread.Redirect(() => SensorRemoved(sensor)))
        return;
      foreach (TypeNode typeNode in typeNodes)
        if (typeNode.SensorType == sensor.SensorType) { 
          SensorNode sensorNode = null;
          foreach (Node node in typeNode.Nodes) {
            SensorNode n = node as SensorNode;
            if (n != null && n.Sensor == sensor)
              sensorNode = n;
          }
          if (sensorNode != null) {
            sensorNode.PlotSelectionChanged -= SensorPlotSelectionChanged;
            typeNode.Nodes.Remove(sensorNode);
            UpdateNode(typeNode);
          }
        }
      if (PlotSelectionChanged != null)
        PlotSelectionChanged(this, null);
    }

    private void InsertSorted(Node node, ISensor sensor) {
      int i = 0;
      SensorNode sensorNode = new SensorNode(sensor, settings, unitManager);
      int key = sensorNode.SortKey;
      while (i < node.Nodes.Count && SortsBefore((SensorNode)node.Nodes[i], key, sensor.Index))
        i++;
      sensorNode.PlotSelectionChanged += SensorPlotSelectionChanged;
      node.Nodes.Insert(i, sensorNode);
    }

    /// <summary>The user's order first, the hardware's index between equals.</summary>
    private static bool SortsBefore(SensorNode existing, int key, int index) {
      int other = existing.SortKey;
      return other < key || (other == key && existing.Sensor.Index < index);
    }

    /// <summary>
    /// Moves a sensor one place up or down in its group and stores the new
    /// order for every sensor of the group. False when it is already at that end.
    /// </summary>
    public static bool Move(SensorNode node, int direction) {
      Node parent = node.Parent;
      if (parent == null)
        return false;
      int from = parent.Nodes.IndexOf(node);
      int to = from + Math.Sign(direction);
      if (from < 0 || to < 0 || to >= parent.Nodes.Count)
        return false;
      parent.Nodes.RemoveAt(from);
      parent.Nodes.Insert(to, node);
      for (int i = 0; i < parent.Nodes.Count; i++)
        if (parent.Nodes[i] is SensorNode sibling)
          sibling.SortKey = i;
      return true;
    }

    /// <summary>Puts a group back in the hardware's order (after the order was reset).</summary>
    public void Resort() {
      foreach (TypeNode typeNode in typeNodes) {
        List<SensorNode> sorted = new List<SensorNode>();
        foreach (Node child in typeNode.Nodes)
          if (child is SensorNode s)
            sorted.Add(s);
        sorted.Sort((a, b) => {
          int c = a.SortKey.CompareTo(b.SortKey);
          return c != 0 ? c : a.Sensor.Index.CompareTo(b.Sensor.Index);
        });
        bool same = true;
        for (int i = 0; i < sorted.Count && same; i++)
          same = ReferenceEquals(typeNode.Nodes[i], sorted[i]);
        if (same)
          continue;
        typeNode.Nodes.Clear();
        foreach (SensorNode s in sorted)
          typeNode.Nodes.Add(s);
      }
    }

    private void SensorPlotSelectionChanged(object sender, EventArgs e) {
      if (PlotSelectionChanged != null)
        PlotSelectionChanged(this, null);
    }

    private void SensorAdded(ISensor sensor) {
      if (UiThread.Redirect(() => SensorAdded(sensor)))
        return;
      foreach (TypeNode typeNode in typeNodes)
        if (typeNode.SensorType == sensor.SensorType) {
          InsertSorted(typeNode, sensor);
          UpdateNode(typeNode);          
        }
      if (PlotSelectionChanged != null)
        PlotSelectionChanged(this, null);
    }

    public event EventHandler PlotSelectionChanged;
  }
}
