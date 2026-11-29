/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using N = OpenHardwareMonitor.Hardware.Battery.BatteryNative;

namespace OpenHardwareMonitor.Hardware.Battery {

  /// <summary>
  /// A laptop battery: charge level, capacities, wear, voltage, charge and
  /// discharge rate and current, remaining time and (where the firmware has
  /// it) temperature. Ported from LibreHardwareMonitor's Battery.
  /// </summary>
  internal sealed class Battery : Hardware {

    private const int BufferSize = 256;

    private readonly string devicePath;
    private readonly string manufacturer;
    private readonly BatteryChemistry chemistry;
    private SafeFileHandle handle;
    private uint tag;
    private IntPtr buffer;
    private bool relativeCapacity;
    private uint cycleCount;

    private readonly Sensor chargeLevel;
    private readonly Sensor wearLevel;
    private readonly Sensor designedCapacity;
    private readonly Sensor fullChargedCapacity;
    private readonly Sensor remainingCapacity;
    private readonly Sensor voltage;
    private readonly Sensor chargeRate;
    private readonly Sensor dischargeRate;
    private readonly Sensor chargeCurrent;
    private readonly Sensor dischargeCurrent;
    private readonly Sensor remainingTime;
    private readonly Sensor temperature;

    public Battery(string name, string manufacturer, string devicePath,
      SafeFileHandle handle, uint tag, IntPtr information, int index,
      ISettings settings)
      : base(name, new Identifier("battery",
          index.ToString(CultureInfo.InvariantCulture)), settings)
    {
      this.devicePath = devicePath;
      this.manufacturer = manufacturer;
      this.handle = handle;
      this.tag = tag;
      byte[] chemistryBytes = new byte[4];
      Marshal.Copy(information + 8, chemistryBytes, 0, 4);
      chemistry = N.ParseChemistry(chemistryBytes);

      chargeLevel = new Sensor("Charge Level", 0, SensorType.Level, this, settings);
      wearLevel = new Sensor("Wear Level", 1, SensorType.Level, this, settings);
      designedCapacity = new Sensor("Designed Capacity", 0, SensorType.Energy, this, settings);
      fullChargedCapacity = new Sensor("Fully-Charged Capacity", 1, SensorType.Energy, this, settings);
      remainingCapacity = new Sensor("Remaining Capacity", 2, SensorType.Energy, this, settings);
      voltage = new Sensor("Voltage", 0, SensorType.Voltage, this, settings);
      chargeRate = new Sensor("Charge Rate", 0, SensorType.Power, this, settings);
      dischargeRate = new Sensor("Discharge Rate", 1, SensorType.Power, this, settings);
      chargeCurrent = new Sensor("Charge Current", 0, SensorType.Current, this, settings);
      dischargeCurrent = new Sensor("Discharge Current", 1, SensorType.Current, this, settings);
      remainingTime = new Sensor("Remaining Time", 0, SensorType.TimeSpan, this, settings);
      remainingTime.SetSource(SensorSource.Estimated,
        "Estimated by Windows from the present discharge rate; it changes with the load.");
      wearLevel.SetSource(SensorSource.Computed,
        "Computed: the lost share of the designed capacity, from the battery's own figures.");
      temperature = new Sensor("Battery", 0, SensorType.Temperature, this, settings);

      buffer = Marshal.AllocHGlobal(BufferSize);
      ApplyInformation(information);
      Update();
    }

    public override HardwareType HardwareType {
      get { return HardwareType.Battery; }
    }

    public string Manufacturer {
      get { return manufacturer; }
    }

    public BatteryChemistry Chemistry {
      get { return chemistry; }
    }

    /// <summary>Charge cycles, 0 when the battery does not report them.</summary>
    public uint CycleCount {
      get { return cycleCount; }
    }

    private void ApplyInformation(IntPtr information) {
      uint capabilities = (uint)Marshal.ReadInt32(information, 0);
      uint designed = (uint)Marshal.ReadInt32(information, 12);
      uint full = (uint)Marshal.ReadInt32(information, 16);
      cycleCount = (uint)Marshal.ReadInt32(information, 32);
      // Some batteries report capacities in percent instead of mWh.
      relativeCapacity = (capabilities & N.BATTERY_CAPACITY_RELATIVE) != 0;
      if (!relativeCapacity && full != N.BATTERY_UNKNOWN_CAPACITY &&
        designed != N.BATTERY_UNKNOWN_CAPACITY && designed > 0)
      {
        designedCapacity.Value = designed;
        fullChargedCapacity.Value = full;
        wearLevel.Value = N.WearLevel(designed, full);
        ActivateSensor(designedCapacity);
        ActivateSensor(fullChargedCapacity);
        ActivateSensor(wearLevel);
      }
      fullCharged = full;
    }

    private uint fullCharged;

    public override void Update() {
      if (buffer == IntPtr.Zero)
        return;
      // Windows changes the tag whenever the battery's characteristics
      // change; queries with the old tag then fail for good. Re-read the tag
      // (and reopen the device if needed) once and retry.
      if (!TryUpdate() && Reacquire())
        TryUpdate();
    }

    private bool TryUpdate() {
      if (handle.IsInvalid || handle.IsClosed) {
        Clear();
        return false;
      }

      // BATTERY_WAIT_STATUS in, BATTERY_STATUS out at offset 32.
      for (int i = 0; i < N.WaitStatusSize; i += 4)
        Marshal.WriteInt32(buffer, i, 0);
      Marshal.WriteInt32(buffer, 0, (int)tag);
      bool ok = N.DeviceIoControl(handle, N.IOCTL_BATTERY_QUERY_STATUS, buffer,
        N.WaitStatusSize, buffer + 32, N.StatusSize, out _, IntPtr.Zero);
      if (!ok) {
        Clear();
        return false;
      }
      uint powerState = (uint)Marshal.ReadInt32(buffer, 32);
      uint capacity = (uint)Marshal.ReadInt32(buffer, 36);
      uint millivolts = (uint)Marshal.ReadInt32(buffer, 40);
      int rate = Marshal.ReadInt32(buffer, 44);

      if (relativeCapacity) {
        remainingCapacity.Value = null;
        chargeLevel.Value = capacity == N.BATTERY_UNKNOWN_CAPACITY ? null :
          Math.Clamp((float)capacity, 0f, 100f);
      } else {
        remainingCapacity.Value = capacity == N.BATTERY_UNKNOWN_CAPACITY ? null : capacity;
        chargeLevel.Value = N.ChargeLevel(capacity, fullCharged);
      }
      voltage.Value = millivolts == N.BATTERY_UNKNOWN_VOLTAGE || millivolts == 0 ?
        null : millivolts / 1000f;

      if (rate == N.BATTERY_UNKNOWN_RATE || relativeCapacity) {
        // A relative battery reports the rate in percent per hour, not mW.
        chargeRate.Value = null;
        dischargeRate.Value = null;
        chargeCurrent.Value = null;
        dischargeCurrent.Value = null;
      } else {
        float watts = Math.Abs(rate) / 1000f;
        float? amperes = N.Current(rate, millivolts);
        bool charging = rate > 0 || (powerState & N.BATTERY_CHARGING) != 0 && rate >= 0;
        chargeRate.Value = charging ? watts : 0;
        dischargeRate.Value = charging ? 0 : watts;
        chargeCurrent.Value = amperes.HasValue ? (charging ? amperes : 0) : null;
        dischargeCurrent.Value = amperes.HasValue ? (charging ? 0 : amperes) : null;
      }

      if (N.QueryInformation(handle, buffer, tag, N.BatteryEstimatedTime, 4)) {
        uint seconds = (uint)Marshal.ReadInt32(buffer, 16);
        remainingTime.Value = seconds == N.BATTERY_UNKNOWN_TIME ? null : seconds;
      } else {
        remainingTime.Value = null;
      }

      temperature.Value = N.QueryInformation(handle, buffer, tag,
        N.BatteryTemperature, 4) ? N.Temperature((uint)Marshal.ReadInt32(buffer, 16)) : null;

      UpdateActivation();
      return true;
    }

    private void Clear() {
      chargeLevel.Value = null;
      remainingCapacity.Value = null;
      voltage.Value = null;
      chargeRate.Value = null;
      dischargeRate.Value = null;
      chargeCurrent.Value = null;
      dischargeCurrent.Value = null;
      remainingTime.Value = null;
      temperature.Value = null;
      UpdateActivation();
    }

    private void UpdateActivation() {
      Show(chargeLevel);
      Show(remainingCapacity);
      Show(voltage);
      Show(chargeRate);
      Show(dischargeRate);
      Show(chargeCurrent);
      Show(dischargeCurrent);
      Show(remainingTime);
      Show(temperature);
    }

    private void Show(Sensor sensor) {
      if (sensor.Value.HasValue)
        ActivateSensor(sensor);
      else if (sensor != remainingTime)
        // Remaining time comes and goes with the power cable; keep it listed
        // once seen so the layout does not jump.
        DeactivateSensor(sensor);
    }

    private bool Reacquire() {
      if (handle.IsInvalid || handle.IsClosed) {
        SafeFileHandle reopened = N.Open(devicePath);
        if (reopened.IsInvalid) {
          reopened.Dispose();
          return false;
        }
        handle = reopened;
      }
      uint newTag = N.QueryTag(handle, buffer);
      if (newTag == 0) {
        // No battery behind the handle any more; reopen next time.
        handle.Dispose();
        return false;
      }
      tag = newTag;
      if (N.QueryInformation(handle, buffer, tag, N.BatteryInformation, N.InformationSize))
        ApplyInformation(buffer + 16);
      return true;
    }

    public override string GetReport() {
      StringBuilder r = new StringBuilder();
      r.AppendLine("Battery");
      r.AppendLine();
      r.AppendFormat(CultureInfo.InvariantCulture, " Name: {0}{1}", name, Environment.NewLine);
      r.AppendFormat(CultureInfo.InvariantCulture, " Manufacturer: {0}{1}", manufacturer,
        Environment.NewLine);
      r.AppendFormat(CultureInfo.InvariantCulture, " Chemistry: {0}{1}",
        N.ChemistryName(chemistry), Environment.NewLine);
      r.AppendFormat(CultureInfo.InvariantCulture, " Capacity Units: {0}{1}",
        relativeCapacity ? "relative (%)" : "mWh", Environment.NewLine);
      if (cycleCount > 0)
        r.AppendFormat(CultureInfo.InvariantCulture, " Cycle Count: {0}{1}", cycleCount,
          Environment.NewLine);
      r.AppendLine();
      return r.ToString();
    }

    public override void Close() {
      base.Close();
      handle.Dispose();
      IntPtr p = buffer;
      buffer = IntPtr.Zero;
      if (p != IntPtr.Zero)
        Marshal.FreeHGlobal(p);
    }
  }
}
