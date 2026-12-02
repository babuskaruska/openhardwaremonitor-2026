/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using HidSharp;

namespace OpenHardwareMonitor.Hardware.Controller {

  /// <summary>
  /// NZXT Kraken X3, Z3, Kraken (2023) and Kraken Elite all-in-one coolers.
  /// Ported from LibreHardwareMonitor's KrakenV3. Reads liquid temperature,
  /// pump and fan speed and duty. Pump and fan duty can be set, but only
  /// through the fan control of this program (which honours the master
  /// switch), and nothing is written at start unless a fixed duty was chosen
  /// in an earlier session.
  /// </summary>
  internal sealed class KrakenV3 : HidHardware {

    public const int VendorId = 0x1E71;

    public static bool IsSupported(int productId) {
      switch (productId) {
        case 0x2007: case 0x2014: case 0x3008: case 0x300C: case 0x300E: case 0x3012:
          return true;
        default:
          return false;
      }
    }

    private static readonly byte[] FirmwareRequest = { 0x10, 0x01 };
    private static readonly byte[] StatusRequest = { 0x74, 0x01 };

    private readonly byte[] data;
    private readonly byte[] pumpTarget = new byte[64];
    private readonly byte[] fanTarget = new byte[64];
    private readonly bool hasFans;
    private readonly Sensor temperature;
    private readonly Sensor pumpRpm;
    private readonly Sensor pumpDuty;
    private readonly Control pumpControl;
    private readonly Sensor? fanRpm;
    private readonly Sensor? fanDuty;
    private readonly Control? fanControl;
    private bool wroteManualPump;
    private bool wroteManualFan;

    public KrakenV3(HidDevice device, int index, ISettings settings)
      : base(GetName(device.ProductID), new Identifier("nzxtkraken",
          index.ToString(CultureInfo.InvariantCulture)), device, settings)
    {
      data = new byte[Math.Max(64, device.GetMaxInputReportLength())];
      // Kraken X3 controls only the pump; the others also drive fans.
      hasFans = device.ProductID != 0x2007 && device.ProductID != 0x2014;
      bool newProtocol = device.ProductID >= 0x300C;
      pumpTarget[0] = 0x72; pumpTarget[1] = 0x01;
      pumpTarget[2] = (byte)(newProtocol ? 0x01 : 0x00);
      fanTarget[0] = 0x72; fanTarget[1] = 0x02;
      fanTarget[2] = (byte)(newProtocol ? 0x01 : 0x00);
      fanTarget[3] = (byte)(newProtocol ? 0x01 : 0x00);

      HidStream? stream = Stream;
      if (stream == null)
        throw new System.IO.IOException("The cooler cannot be opened.");
      stream.Write(FirmwareRequest);
      for (int tries = 0; FirmwareVersion == null && tries < 10; tries++) {
        int count = stream.Read(data, 0, data.Length);
        if (count > 0x13 && data[0] == 0x11 && data[1] == 0x01)
          FirmwareVersion = string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}",
            data[0x11], data[0x12], data[0x13]);
      }
      if (FirmwareVersion == null)
        throw new System.IO.IOException("The cooler does not answer.");

      temperature = new Sensor("Liquid", 0, SensorType.Temperature, this, settings);
      pumpRpm = new Sensor("Pump", 0, SensorType.Fan, this, settings);
      pumpDuty = new Sensor("Pump", 0, SensorType.Control, this, settings);
      pumpControl = new Control(pumpDuty, settings, 20, 100, verified: false);
      pumpControl.ControlModeChanged += PumpChanged;
      pumpControl.SoftwareControlValueChanged += PumpChanged;
      pumpDuty.Control = pumpControl;
      ActivateSensor(temperature);
      ActivateSensor(pumpRpm);
      ActivateSensor(pumpDuty);
      if (hasFans) {
        fanRpm = new Sensor("Fans", 1, SensorType.Fan, this, settings);
        fanDuty = new Sensor("Fans", 1, SensorType.Control, this, settings);
        fanControl = new Control(fanDuty, settings, 20, 100, verified: false);
        fanControl.ControlModeChanged += FanChanged;
        fanControl.SoftwareControlValueChanged += FanChanged;
        fanDuty.Control = fanControl;
        ActivateSensor(fanRpm);
        ActivateSensor(fanDuty);
      }
      // Re-apply only a fixed duty chosen in an earlier session.
      if (pumpControl.ControlMode == ControlMode.Software)
        PumpChanged(pumpControl);
      if (fanControl != null && fanControl.ControlMode == ControlMode.Software)
        FanChanged(fanControl);
    }

    private static string GetName(int productId) {
      switch (productId) {
        case 0x3008: return "NZXT Kraken Z3";
        case 0x300C: return "NZXT Kraken Elite";
        case 0x3012: return "NZXT Kraken Elite v2";
        case 0x300E: return "NZXT Kraken";
        default: return "NZXT Kraken X3";
      }
    }

    public string? FirmwareVersion { get; }

    public override HardwareType HardwareType {
      get { return HardwareType.Cooler; }
    }

    /// <summary>Fills a duty command: header bytes, then the duty for every temperature step.</summary>
    internal static void FillDuty(byte[] target, float duty) {
      byte value = (byte)Math.Clamp(duty, 0, 100);
      for (int i = 4; i < target.Length; i++)
        target[i] = value;
    }

    private void Write(byte[] target) {
      HidStream? stream = Stream;
      if (stream == null)
        return;
      try {
        stream.Write(target);
      } catch (Exception e) when (IsDeviceError(e)) {
      }
    }

    private void PumpChanged(IControl control) {
      if (control.ControlMode == ControlMode.Software) {
        FillDuty(pumpTarget, control.SoftwareValue);
        wroteManualPump = true;
        Write(pumpTarget);
      } else if (control.ControlMode == ControlMode.Default && wroteManualPump) {
        // The pump has no automatic mode; 60 % is the safe level LHM uses.
        FillDuty(pumpTarget, 60);
        wroteManualPump = false;
        Write(pumpTarget);
      }
    }

    private void FanChanged(IControl control) {
      if (control.ControlMode == ControlMode.Software) {
        FillDuty(fanTarget, control.SoftwareValue);
        wroteManualFan = true;
        Write(fanTarget);
      } else if (control.ControlMode == ControlMode.Default && wroteManualFan) {
        FillDuty(fanTarget, 40);
        wroteManualFan = false;
        Write(fanTarget);
      }
    }

    protected override IEnumerable<Sensor> ReadingSensors {
      get {
        yield return temperature;
        yield return pumpRpm;
        yield return pumpDuty;
        if (fanRpm != null)
          yield return fanRpm;
        if (fanDuty != null)
          yield return fanDuty;
      }
    }

    protected override void Read(HidStream stream) {
      stream.Write(StatusRequest);
      bool found = false;
      for (int tries = 0; !found && tries < 10; tries++) {
        int count = stream.Read(data, 0, data.Length);
        found = count > 25 && data[0] == 0x75 && data[1] == 0x01;
      }
      if (!found)
        throw new TimeoutException("No status report.");
      Status status = Decode(data, hasFans);
      temperature.Value = status.Liquid;
      pumpRpm.Value = status.PumpRpm;
      pumpDuty.Value = status.PumpDuty;
      // The pump sometimes drops to 0 % after a command; repeat it.
      if (wroteManualPump && pumpControl.ControlMode == ControlMode.Software &&
        Math.Abs(status.PumpDuty - pumpControl.SoftwareValue) > 2)
        stream.Write(pumpTarget);
      if (fanRpm != null && fanDuty != null) {
        fanRpm.Value = status.FanRpm;
        fanDuty.Value = status.FanDuty;
        if (wroteManualFan && fanControl!.ControlMode == ControlMode.Software &&
          Math.Abs(status.FanDuty - fanControl.SoftwareValue) > 2)
          stream.Write(fanTarget);
      }
    }

    internal readonly struct Status {
      public Status(float liquid, int pumpRpm, int pumpDuty, int fanRpm, int fanDuty) {
        Liquid = liquid; PumpRpm = pumpRpm; PumpDuty = pumpDuty; FanRpm = fanRpm; FanDuty = fanDuty;
      }
      public float Liquid { get; }
      public int PumpRpm { get; }
      public int PumpDuty { get; }
      public int FanRpm { get; }
      public int FanDuty { get; }
    }

    /// <summary>Decodes a 0x75 0x01 status report.</summary>
    internal static Status Decode(byte[] report, bool hasFans) {
      return new Status(report[15] + report[16] / 10f,
        HidDecode.UInt16LE(report, 17), report[19],
        hasFans ? HidDecode.UInt16LE(report, 23) : 0, hasFans ? report[25] : 0);
    }

    public override void Close() {
      pumpControl.ControlModeChanged -= PumpChanged;
      pumpControl.SoftwareControlValueChanged -= PumpChanged;
      if (fanControl != null) {
        fanControl.ControlModeChanged -= FanChanged;
        fanControl.SoftwareControlValueChanged -= FanChanged;
      }
      base.Close();
    }
  }

  /// <summary>
  /// NZXT Kraken X42/X52/X62/X72. Ported from LibreHardwareMonitor's
  /// KrakenV2: the cooler streams its status, which is read; a fixed pump or
  /// fan duty set through this program's fan control is repeated every few
  /// seconds, as the cooler expects.
  /// </summary>
  internal sealed class KrakenV2 : HidHardware {

    public const int ProductId = 0x170E;
    private const byte FanChannel = 0x00;
    private const byte PumpChannel = 0x40;
    private static readonly TimeSpan RepeatInterval = TimeSpan.FromSeconds(5);

    private readonly byte[] data;
    private readonly byte[] duty = new byte[5];
    private readonly Sensor temperature;
    private readonly Sensor pumpRpm;
    private readonly Sensor fanRpm;
    private readonly Sensor pumpDuty;
    private readonly Sensor fanDuty;
    private readonly Control pumpControl;
    private readonly Control fanControl;
    private DateTime lastWrite = DateTime.MinValue;

    public KrakenV2(HidDevice device, int index, ISettings settings)
      : base("NZXT Kraken X", new Identifier("nzxtkrakenx",
          index.ToString(CultureInfo.InvariantCulture)), device, settings)
    {
      data = new byte[Math.Max(64, device.GetMaxInputReportLength())];
      HidStream? stream = Stream;
      if (stream == null)
        throw new System.IO.IOException("The cooler cannot be opened.");

      temperature = new Sensor("Liquid", 0, SensorType.Temperature, this, settings);
      pumpRpm = new Sensor("Pump", 0, SensorType.Fan, this, settings);
      fanRpm = new Sensor("Fans", 1, SensorType.Fan, this, settings);
      pumpDuty = new Sensor("Pump", 0, SensorType.Control, this, settings);
      fanDuty = new Sensor("Fans", 1, SensorType.Control, this, settings);
      pumpControl = new Control(pumpDuty, settings, 60, 100, verified: false);
      fanControl = new Control(fanDuty, settings, 0, 100, verified: false);
      pumpDuty.Control = pumpControl;
      fanDuty.Control = fanControl;
      pumpControl.ControlModeChanged += ControlChanged;
      pumpControl.SoftwareControlValueChanged += ControlChanged;
      fanControl.ControlModeChanged += ControlChanged;
      fanControl.SoftwareControlValueChanged += ControlChanged;
      ActivateSensor(temperature);
      ActivateSensor(pumpRpm);
      ActivateSensor(fanRpm);
      // The duty sensors carry the controls; they show a value only while
      // a fixed duty is set, as the cooler does not report its duty.
      ActivateSensor(pumpDuty);
      ActivateSensor(fanDuty);
    }

    public override HardwareType HardwareType {
      get { return HardwareType.Cooler; }
    }

    private void ControlChanged(IControl control) {
      // Send the new duty at the next update.
      lastWrite = DateTime.MinValue;
    }

    protected override IEnumerable<Sensor> ReadingSensors {
      get {
        yield return temperature;
        yield return pumpRpm;
        yield return fanRpm;
      }
    }

    protected override void Read(HidStream stream) {
      int count = ReadLatest(stream, data);
      if (count < 7 || data[0] != 0x04 || data[1] == 0)
        return;
      temperature.Value = data[1] + data[2] / 10f;
      fanRpm.Value = HidDecode.UInt16BE(data, 3);
      pumpRpm.Value = HidDecode.UInt16BE(data, 5);

      bool pumpManual = pumpControl.ControlMode == ControlMode.Software;
      bool fanManual = fanControl.ControlMode == ControlMode.Software;
      pumpDuty.Value = pumpManual ? pumpControl.SoftwareValue : null;
      fanDuty.Value = fanManual ? fanControl.SoftwareValue : null;
      if ((!pumpManual && !fanManual) || MonotonicTime.Now - lastWrite < RepeatInterval)
        return;
      if (fanManual)
        SetDuty(stream, FanChannel, fanControl.SoftwareValue);
      if (pumpManual)
        SetDuty(stream, PumpChannel, pumpControl.SoftwareValue);
      lastWrite = MonotonicTime.Now;
    }

    private void SetDuty(HidStream stream, byte channel, float value) {
      duty[0] = 0x02;
      duty[1] = 0x4D;
      duty[2] = channel;
      duty[3] = 0;
      duty[4] = (byte)Math.Clamp(value, 0, 100);
      stream.Write(duty);
    }

    public override void Close() {
      pumpControl.ControlModeChanged -= ControlChanged;
      pumpControl.SoftwareControlValueChanged -= ControlChanged;
      fanControl.ControlModeChanged -= ControlChanged;
      fanControl.SoftwareControlValueChanged -= ControlChanged;
      base.Close();
    }
  }
}
