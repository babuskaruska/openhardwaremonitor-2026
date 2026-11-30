/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System.Collections.Generic;
using System.Linq;
using OpenHardwareMonitor.Hardware.Doctor;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The PC doctor on the Health page: a heading, then the crashes and
  /// restarts, power supply, and BIOS and driver modules, below drives and
  /// throttling. They are bound when the doctor's report changes (minutes
  /// apart) and repaint only when what they show changed.
  /// </summary>
  public sealed partial class HealthPanel {

    private readonly HealthSectionHeading doctorHeading = new HealthSectionHeading();
    private readonly CrashCard crashCard = new CrashCard();
    private readonly PowerSupplyCard powerCard = new PowerSupplyCard();
    private readonly VersionChangeCard changeCard = new VersionChangeCard();
    private DoctorReport? doctor;

    /// <summary>The PC doctor's latest report, or null to leave its modules out.</summary>
    public void ShowDoctor(DoctorReport? report) {
      doctor = report;
      if (report != null) {
        doctorHeading.Set(Tr("Crashes, power and updates"), Tr("Reads the Windows logs for unexpected restarts, blue screens and " +
          "driver resets, with what the PC was doing just before each; watches the power supply; and compares the PC before " +
          "and after a BIOS or graphics driver update. A shared pattern is a hint, never a verdict."));
        crashCard.Bind(report.Crashes);
        powerCard.Bind(report.PowerSupply);
        changeCard.Bind(report.Changes);
      }
      List<HealthBlock> blocks = extras.Where(b => !IsDoctorBlock(b)).ToList();
      AppendDoctor(blocks);
      SetExtras(blocks);
    }

    /// <summary>Scrolls to the crashes and restarts module.</summary>
    public void RevealDoctor() {
      Reveal(doctorHeading);
    }

    private bool IsDoctorBlock(HealthBlock block) {
      return ReferenceEquals(block, doctorHeading) || ReferenceEquals(block, crashCard) || ReferenceEquals(block, powerCard) ||
        ReferenceEquals(block, changeCard) || IsFanWearBlock(block);
    }

    private void AppendDoctor(List<HealthBlock> blocks) {
      if (doctor != null) {
        blocks.Add(doctorHeading);
        blocks.Add(crashCard);
        blocks.Add(powerCard);
        blocks.Add(changeCard);
      }
      AppendFanWear(blocks); // HealthPanel.FanWear.cs
    }
  }
}
