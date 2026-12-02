/*
 
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.
 
  Copyright (C) 2010-2014 Michael Möller <mmoeller@openhardwaremonitor.org>
	
*/

using System;
using System.Globalization;

namespace OpenHardwareMonitor.Hardware {

  internal delegate void ControlEventHandler(Control control);

  internal class Control : IControl {

    private readonly Identifier identifier;
    private readonly ISettings settings;
    private ControlMode mode;
    private float softwareValue;
    private float minSoftwareValue;
    private float maxSoftwareValue;
    private readonly bool verified;

    /// <param name="verified">Fan control on this hardware has been checked
    /// on a real PC. Otherwise no speed is written without the user's consent
    /// (<see cref="FanControlSettings.ExperimentalAllowed"/>).</param>
    public Control(ISensor sensor, ISettings settings, float minSoftwareValue,
      float maxSoftwareValue, bool verified) 
    {
      this.identifier = new Identifier(sensor.Identifier, "control");
      this.settings = settings;
      this.verified = verified;
      this.minSoftwareValue = minSoftwareValue;
      this.maxSoftwareValue = maxSoftwareValue;

      if (!float.TryParse(settings.GetValue(
          new Identifier(identifier, "value").ToString(), "0"),
        NumberStyles.Float, CultureInfo.InvariantCulture,
        out this.softwareValue)) 
      {
        this.softwareValue = 0;
      }
      // A damaged or hand-edited value must never reach the chip: "NaN"
      // would be written as duty 0, a value above 100 would wrap around.
      this.softwareValue = Limit(this.softwareValue);
      int mode;
      if (!int.TryParse(settings.GetValue(
          new Identifier(identifier, "mode").ToString(),
          ((int)ControlMode.Undefined).ToString(CultureInfo.InvariantCulture)),
        NumberStyles.Integer, CultureInfo.InvariantCulture,
        out mode)) 
      {
        this.mode = ControlMode.Undefined;
      } else {
        this.mode = (ControlMode)mode;
      }

      // With fan control off, a fixed speed saved in an earlier session is
      // not applied when the hardware opens. The saved setting is kept, and
      // applied by ResumeHeld when a fan safety pause ends.
      // The same for a fan on unverified hardware without the user's consent.
      if (this.mode == ControlMode.Software && !MayWrite) {
        this.mode = ControlMode.Undefined;
        heldSoftware = true;
      }
    }

    private bool heldSoftware;

    /// <summary>Fan control on this hardware has not been checked on a real PC.</summary>
    internal bool Experimental {
      get { return !verified; }
    }

    private bool MayWrite {
      get { return FanControlSettings.MayWrite(settings, verified); }
    }

    /// <summary>A saved fixed speed is waiting for a fan safety pause to end.</summary>
    internal bool HeldSoftware {
      get { return heldSoftware; }
    }

    /// <summary>
    /// A fan safety pause (FanSafetyHold): hands a fixed speed back to the
    /// hardware without saving that, so the saved fixed speed stays.
    /// </summary>
    internal void HoldForSafety() {
      if (mode != ControlMode.Software)
        return;
      heldSoftware = true;
      mode = ControlMode.Default;
      ControlModeChanged?.Invoke(this);
    }

    /// <summary>
    /// Writes the current manual duty to the hardware again. A write can be
    /// lost without the control knowing (a graphics driver that refuses it,
    /// a chip whose register bank could not be selected, another program
    /// that overwrote it), and the control only writes when the value changes.
    /// </summary>
    internal void Reassert() {
      if (mode != ControlMode.Software || !MayWrite)
        return;
      SoftwareControlValueChanged?.Invoke(this);
    }

    /// <summary>Applies a fixed speed held by a fan safety pause again (when fan control is on).</summary>
    internal void ResumeHeld() {
      if (!heldSoftware || !MayWrite)
        return;
      heldSoftware = false;
      if (mode != ControlMode.Software)
        SetSoftware(softwareValue);
    }

    public Identifier Identifier {
      get {
        return identifier;
      }
    }

    public ControlMode ControlMode {
      get {
        return mode;
      }
      private set {
        if (mode != value) {
          mode = value;
          if (ControlModeChanged != null)
            ControlModeChanged(this);
          this.settings.SetValue(new Identifier(identifier, "mode").ToString(),
            ((int)mode).ToString(CultureInfo.InvariantCulture));
        }
      }
    }

    public float SoftwareValue {
      get {
        return softwareValue;
      }
      private set {
        if (softwareValue != value) {
          softwareValue = value;
          if (SoftwareControlValueChanged != null)
            SoftwareControlValueChanged(this);
          this.settings.SetValue(new Identifier(identifier,
            "value").ToString(),
            value.ToString(CultureInfo.InvariantCulture));
        }
      }
    }

    public void SetDefault() {
      heldSoftware = false;
      ControlMode = ControlMode.Default;
    }

    public float MinSoftwareValue {
      get {
        return minSoftwareValue;
      }
    }

    public float MaxSoftwareValue {
      get {
        return maxSoftwareValue;
      }
    }

    /// <summary>Within the control's range; full speed for a value that is no number.</summary>
    private float Limit(float value) {
      // A driver that reports a maximum below its minimum: the minimum wins
      // (as the fan code does everywhere else), never a lower duty.
      float maximum = Math.Max(maxSoftwareValue, minSoftwareValue);
      if (float.IsNaN(value))
        return maximum;
      return Math.Min(Math.Max(value, minSoftwareValue), maximum);
    }

    public void SetSoftware(float value) {
      if (!MayWrite)
        return;
      value = Limit(value);
      heldSoftware = false;
      if (mode != ControlMode.Software) {
        // Store the value before switching mode. The mode change applies
        // SoftwareValue, so switching first briefly commanded the previous
        // value - initially 0, which could stop a fan for a moment.
        softwareValue = value;
        this.settings.SetValue(new Identifier(identifier, "value").ToString(),
          value.ToString(CultureInfo.InvariantCulture));
        ControlMode = ControlMode.Software;
      } else {
        SoftwareValue = value;
      }
    }

    internal event ControlEventHandler ControlModeChanged;
    internal event ControlEventHandler SoftwareControlValueChanged;
  }
}
