/*
 
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.
 
  Copyright (C) 2009-2012 Michael Möller <mmoeller@openhardwaremonitor.org>
	
*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;

namespace OpenHardwareMonitor.Hardware {

  public class Computer : IComputer {

    private readonly List<IGroup> groups = new List<IGroup>();
    private readonly ISettings settings;

    private SMBIOS smbios;

    private bool open;

    private bool mainboardEnabled;
    private bool cpuEnabled;
    private bool ramEnabled;
    private bool gpuEnabled;
    private bool fanControllerEnabled;
    private bool hddEnabled;
    private bool networkEnabled;
    private bool batteryEnabled;
    private bool controllerEnabled;

    public Computer() {
      this.settings = new Settings();
    }

    public Computer(ISettings settings) {
      this.settings = settings ?? new Settings();
    }

    private void Add(IGroup group) {
      if (groups.Contains(group))
        return;

      groups.Add(group);
      hardwareArray = null;

      if (HardwareAdded != null)
        foreach (IHardware hardware in group.Hardware)
          HardwareAdded(hardware);
    }

    private void Remove(IGroup group) {
      if (!groups.Contains(group))
        return;

      groups.Remove(group);
      hardwareArray = null;

      if (HardwareRemoved != null)
        foreach (IHardware hardware in group.Hardware)
          HardwareRemoved(hardware);

      group.Close();
    }

    private void RemoveType<T>() where T : IGroup {
      List<IGroup> list = new List<IGroup>();
      foreach (IGroup group in groups)
        if (group is T)
          list.Add(group);
      foreach (IGroup group in list)
        Remove(group);
    }

    public void Open() {
      if (open)
        return;

      this.smbios = new SMBIOS();

      Ring0.Open();

      AddGroups();

      open = true;
    }

    private void AddGroups() {
      if (mainboardEnabled)
        Add(new Mainboard.MainboardGroup(smbios, settings));

      if (cpuEnabled)
        Add(new CPU.CPUGroup(settings));

      if (ramEnabled)
        Add(new RAM.RAMGroup(smbios, settings));

      if (gpuEnabled) {
        Add(new ATI.ATIGroup(settings));
        Add(new Nvidia.NvidiaGroup(settings));
        Add(new Gpu.IntelGpuGroup(settings));
      }

      if (fanControllerEnabled) {
        Add(new TBalancer.TBalancerGroup(settings));
        Add(new Heatmaster.HeatmasterGroup(settings));
      }

      if (hddEnabled)
        Add(new HDD.HarddriveGroup(settings));

      if (networkEnabled)
        Add(new Network.NetworkGroup(settings));

      if (batteryEnabled)
        Add(new Battery.BatteryGroup(settings));

      if (controllerEnabled)
        Add(new Controller.ControllerGroup(settings));
    }

    public void Reset() {
      if (!open)
        return;

      RemoveGroups();
      AddGroups();
    }

    public bool MainboardEnabled {
      get { return mainboardEnabled; }

      set {
        if (open && value != mainboardEnabled) {
          if (value)
            Add(new Mainboard.MainboardGroup(smbios, settings));
          else
            RemoveType<Mainboard.MainboardGroup>();
        }
        mainboardEnabled = value;
      }
    }

    public bool CPUEnabled {
      get { return cpuEnabled; }

      set {
        if (open && value != cpuEnabled) {
          if (value)
            Add(new CPU.CPUGroup(settings));
          else
            RemoveType<CPU.CPUGroup>();
        }
        cpuEnabled = value;
      }
    }

    public bool RAMEnabled {
      get { return ramEnabled; }

      set {
        if (open && value != ramEnabled) {
          if (value)
            Add(new RAM.RAMGroup(smbios, settings));
          else
            RemoveType<RAM.RAMGroup>();
        }
        ramEnabled = value;
      }
    }    

    public bool GPUEnabled {
      get { return gpuEnabled; }

      set {
        if (open && value != gpuEnabled) {
          if (value) {
            Add(new ATI.ATIGroup(settings));
            Add(new Nvidia.NvidiaGroup(settings));
            Add(new Gpu.IntelGpuGroup(settings));
          } else {
            RemoveType<ATI.ATIGroup>();
            RemoveType<Nvidia.NvidiaGroup>();
            RemoveType<Gpu.IntelGpuGroup>();
          }
        }
        gpuEnabled = value;
      }
    }

    public bool FanControllerEnabled {
      get { return fanControllerEnabled; }

      set {
        if (open && value != fanControllerEnabled) {
          if (value) {
            Add(new TBalancer.TBalancerGroup(settings));
            Add(new Heatmaster.HeatmasterGroup(settings));
          } else {
            RemoveType<TBalancer.TBalancerGroup>();
            RemoveType<Heatmaster.HeatmasterGroup>();
          }
        }
        fanControllerEnabled = value;
      }
    }

    public bool HDDEnabled {
      get { return hddEnabled; }

      set {
        if (open && value != hddEnabled) {
          if (value)
            Add(new HDD.HarddriveGroup(settings));
          else
            RemoveType<HDD.HarddriveGroup>();
        }
        hddEnabled = value;
      }
    }

    /// <summary>
    /// Network adapters: throughput, data moved and link utilization.
    /// </summary>
    public bool NetworkEnabled {
      get { return networkEnabled; }

      set {
        if (open && value != networkEnabled) {
          if (value)
            Add(new Network.NetworkGroup(settings));
          else
            RemoveType<Network.NetworkGroup>();
        }
        networkEnabled = value;
      }
    }

    /// <summary>
    /// Laptop batteries: charge, capacities, wear, rates and remaining time.
    /// </summary>
    public bool BatteryEnabled {
      get { return batteryEnabled; }

      set {
        if (open && value != batteryEnabled) {
          if (value)
            Add(new Battery.BatteryGroup(settings));
          else
            RemoveType<Battery.BatteryGroup>();
        }
        batteryEnabled = value;
      }
    }

    /// <summary>
    /// USB coolers and power supplies (Corsair and MSI PSUs, NZXT Kraken,
    /// Aqua Computer). Detection opens only devices with known IDs.
    /// </summary>
    public bool ControllerEnabled {
      get { return controllerEnabled; }

      set {
        if (open && value != controllerEnabled) {
          if (value)
            Add(new Controller.ControllerGroup(settings));
          else
            RemoveType<Controller.ControllerGroup>();
        }
        controllerEnabled = value;
      }
    }

    /// <summary>
    /// The fan control master switch (see <see cref="FanControlSettings"/>).
    /// Turning it off hands every fan this application set to a fixed speed
    /// back to automatic control at once. Call under the hardware lock.
    /// </summary>
    public bool FanControlEnabled {
      get { return FanControlSettings.IsEnabled(settings); }
      set {
        FanControlSettings.SetEnabled(settings, value);
        if (value)
          return;
        Accept(new SensorVisitor(sensor => {
          IControl control = sensor.Control;
          if (control != null && control.ControlMode == ControlMode.Software)
            control.SetDefault();
        }));
      }
    }

    // Groups never change their hardware after they are added, so the list
    // is built once per change of groups instead of on every update and
    // every read. Callers only read the array.
    private IHardware[] hardwareArray;

    public IHardware[] Hardware {
      get {
        IHardware[] array = hardwareArray;
        if (array == null) {
          List<IHardware> list = new List<IHardware>();
          foreach (IGroup group in groups)
            foreach (IHardware hardware in group.Hardware)
              list.Add(hardware);
          hardwareArray = array = list.ToArray();
        }
        return array;
      }
    }

    private static void NewSection(TextWriter writer) {
      for (int i = 0; i < 8; i++)
        writer.Write("----------");
      writer.WriteLine();
      writer.WriteLine();
    }

    private static int CompareSensor(ISensor a, ISensor b) {
      int c = a.SensorType.CompareTo(b.SensorType);
      if (c == 0)
        return a.Index.CompareTo(b.Index);
      else
        return c;
    }

    private static void ReportHardwareSensorTree(
      IHardware hardware, TextWriter w, string space) 
    {
      w.WriteLine("{0}|", space);
      w.WriteLine("{0}+- {1} ({2})",
        space, hardware.Name, hardware.Identifier);
      ISensor[] sensors = hardware.Sensors;
      Array.Sort(sensors, CompareSensor);
      foreach (ISensor sensor in sensors) {
        w.WriteLine("{0}|  +- {1,-14} : {2,8:G6} {3,8:G6} {4,8:G6} ({5})", 
          space, sensor.Name, sensor.Value, sensor.Min, sensor.Max, 
          sensor.Identifier);
      }
      foreach (IHardware subHardware in hardware.SubHardware)
        ReportHardwareSensorTree(subHardware, w, "|  ");
    }

    private static void ReportHardwareParameterTree(
      IHardware hardware, TextWriter w, string space) {
      w.WriteLine("{0}|", space);
      w.WriteLine("{0}+- {1} ({2})",
        space, hardware.Name, hardware.Identifier);
      ISensor[] sensors = hardware.Sensors;
      Array.Sort(sensors, CompareSensor);
      foreach (ISensor sensor in sensors) {
        string innerSpace = space + "|  ";
        if (sensor.Parameters.Length > 0) {
          w.WriteLine("{0}|", innerSpace);
          w.WriteLine("{0}+- {1} ({2})",
            innerSpace, sensor.Name, sensor.Identifier);
          foreach (IParameter parameter in sensor.Parameters) {
            string innerInnerSpace = innerSpace + "|  ";
            w.WriteLine("{0}+- {1} : {2}",
              innerInnerSpace, parameter.Name,
              string.Format(CultureInfo.InvariantCulture, "{0} : {1}",
                parameter.DefaultValue, parameter.Value));
          }
        }
      }
      foreach (IHardware subHardware in hardware.SubHardware)
        ReportHardwareParameterTree(subHardware, w, "|  ");
    }

    private static void ReportHardware(IHardware hardware, TextWriter w) {
      string hardwareReport = hardware.GetReport();
      if (!string.IsNullOrEmpty(hardwareReport)) {
        NewSection(w);
        w.Write(hardwareReport);
      }
      foreach (IHardware subHardware in hardware.SubHardware)
        ReportHardware(subHardware, w);
    }

    public string GetReport() {

      using (StringWriter w = new StringWriter(CultureInfo.InvariantCulture)) {

        w.WriteLine();
        w.WriteLine("Open Hardware Monitor Report");
        w.WriteLine();

        Version version = typeof(Computer).Assembly.GetName().Version;

        NewSection(w);
        w.Write("Version: "); w.WriteLine(version.ToString());
        w.WriteLine();

        NewSection(w);
        w.Write("Common Language Runtime: ");
        w.WriteLine(Environment.Version.ToString());
        w.Write("Operating System: ");
        w.WriteLine(Environment.OSVersion.ToString());
        w.Write("Process Type: ");
        w.WriteLine(IntPtr.Size == 4 ? "32-Bit" : "64-Bit");
        w.WriteLine();

        string r = Ring0.GetReport();
        if (r != null) {
          NewSection(w);
          w.Write(r);
          w.WriteLine();
        }

        NewSection(w);
        w.WriteLine("Sensors");
        w.WriteLine();
        foreach (IGroup group in groups) {
          foreach (IHardware hardware in group.Hardware)
            ReportHardwareSensorTree(hardware, w, "");
        }
        w.WriteLine();

        NewSection(w);
        w.WriteLine("Parameters");
        w.WriteLine();
        foreach (IGroup group in groups) {
          foreach (IHardware hardware in group.Hardware)
            ReportHardwareParameterTree(hardware, w, "");
        }
        w.WriteLine();

        foreach (IGroup group in groups) {
          string report = group.GetReport();
          if (!string.IsNullOrEmpty(report)) {
            NewSection(w);
            w.Write(report);
          }

          IHardware[] hardwareArray = group.Hardware;
          foreach (IHardware hardware in hardwareArray)
            ReportHardware(hardware, w);

        }
        return w.ToString();
      }
    }

    public void Close() {
      if (!open)
        return;

      RemoveGroups();

      Ring0.Close();

      this.smbios = null;

      open = false;
    }

    /// <summary>
    /// Writes the recorded history of every sensor to the settings. Sensors
    /// otherwise write it only when their hardware closes, so without this a
    /// crash or power cut would lose the whole run.
    ///
    /// Safe to call from any thread. <paramref name="sync"/> must be the lock
    /// held around every update: each sensor is copied under it, one at a
    /// time, and compressed outside it, so updates are held up by no more
    /// than a memory copy.
    /// </summary>
    public void SaveSensorHistory(object sync) {
      if (sync == null)
        throw new ArgumentNullException("sync");

      List<Sensor> sensors = new List<Sensor>();
      lock (sync) {
        Accept(new SensorVisitor(delegate(ISensor sensor) {
          Sensor recorded = sensor as Sensor;
          if (recorded != null)
            sensors.Add(recorded);
        }));
      }

      SensorValue[] buffer = new SensorValue[0];
      foreach (Sensor sensor in sensors) {
        int count;
        lock (sync) {
          if (sensor.IsClosed)
            continue;
          count = sensor.CopyValues(ref buffer);
        }
        string encoded = SensorHistory.Encode(buffer, count, sensor.SensorType);
        lock (sync) {
          // Closing wrote a newer history in the meantime.
          if (!sensor.IsClosed)
            sensor.StoreHistory(encoded);
        }
      }
    }

    private void RemoveGroups() {
      while (groups.Count > 0) {
        IGroup group = groups[groups.Count - 1];
        Remove(group);
      }
    }

    public event HardwareEventHandler HardwareAdded;
    public event HardwareEventHandler HardwareRemoved;

    public void Accept(IVisitor visitor) {
      if (visitor == null)
        throw new ArgumentNullException("visitor");
      visitor.VisitComputer(this);
    }

    public void Traverse(IVisitor visitor) {
      foreach (IHardware hardware in Hardware)
        hardware.Accept(visitor);
    }

    private class Settings : ISettings {

      public bool Contains(string name) {
        return false;
      }

      public void SetValue(string name, string value) { }

      public string GetValue(string name, string value) {
        return value;
      }

      public void Remove(string name) { }
    }
  }
}
