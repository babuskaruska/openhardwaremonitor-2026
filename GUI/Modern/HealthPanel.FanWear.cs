/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System.Collections.Generic;
using System.Linq;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Fan wear on the Health page, after the PC doctor's modules: a heading
  /// and one module with each fan's speed at the same setting over weeks.
  /// Bound when the reliability pass finishes (minutes apart).
  /// </summary>
  public sealed partial class HealthPanel {

    private readonly HealthSectionHeading fanWearHeading = new HealthSectionHeading();
    private readonly FanWearCard fanWearCard = new FanWearCard();
    private FanWearReport? fanWear;

    /// <summary>The latest fan wear, or null to leave the module out.</summary>
    internal void ShowFanWear(FanWearReport? report) {
      fanWear = report;
      if (report != null) {
        fanWearHeading.Set("Fans", "Compares each fan's speed at the same setting over weeks: a fan that turns slower, " +
          "faster, or stops while asked to turn. Only the speed is measured, so a finding is a hint, never a verdict.");
        fanWearCard.Bind(report);
      }
      List<HealthBlock> blocks = extras.Where(b => !IsDoctorBlock(b)).ToList();
      AppendDoctor(blocks);
      SetExtras(blocks);
    }

    private bool IsFanWearBlock(HealthBlock block) {
      return ReferenceEquals(block, fanWearHeading) || ReferenceEquals(block, fanWearCard);
    }

    private void AppendFanWear(List<HealthBlock> blocks) {
      if (fanWear == null)
        return;
      blocks.Add(fanWearHeading);
      blocks.Add(fanWearCard);
    }
  }
}
