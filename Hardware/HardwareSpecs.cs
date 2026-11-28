/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System.Collections.Generic;
using System.Globalization;

namespace OpenHardwareMonitor.Hardware {

  /// <summary>One line of a hardware spec sheet, for example "Firmware: 4B2QJXD7".</summary>
  public sealed class HardwareSpec {

    public HardwareSpec(string group, string label, string value) {
      Group = group;
      Label = label;
      Value = value;
    }

    /// <summary>Heading the line is listed under, for example "Identification".</summary>
    public string Group { get; }
    public string Label { get; }
    public string Value { get; }
  }

  /// <summary>
  /// Static facts about a piece of hardware that are not sensors: model
  /// numbers, firmware, limits, installed modules. Read-only, cheap, and
  /// safe to call from the UI thread because it reads cached values only.
  /// </summary>
  public interface IHardwareSpecs {
    IReadOnlyList<HardwareSpec> GetSpecs();
  }

  /// <summary>Builds spec lists, skipping unknown values.</summary>
  internal sealed class SpecList {

    private readonly List<HardwareSpec> specs = new List<HardwareSpec>();
    private string group = "";

    public SpecList Group(string name) {
      group = name;
      return this;
    }

    public SpecList Add(string label, string? value) {
      if (!string.IsNullOrWhiteSpace(value))
        specs.Add(new HardwareSpec(group, label, value!.Trim()));
      return this;
    }

    public SpecList Add(string label, float? value, string format, string unit) {
      if (value.HasValue)
        Add(label, value.Value.ToString(format, CultureInfo.InvariantCulture) + unit);
      return this;
    }

    public IReadOnlyList<HardwareSpec> ToList() {
      return specs;
    }
  }
}
