/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware {

  /// <summary>
  /// Every sensor of a computer in a list and by identifier, kept between
  /// updates.
  ///
  /// Fan curves, the recorder and other per-update work used to walk the tree
  /// and build a fresh dictionary of identifier strings after every update,
  /// tens of kilobytes of garbage a second. <see cref="Refresh"/> instead
  /// walks the tree comparing it with the cached list, which allocates
  /// nothing, and rebuilds only when a sensor appeared or disappeared. It
  /// needs no events, so it also works with computers that raise none.
  ///
  /// Not thread-safe: use it under the hardware lock.
  /// </summary>
  public sealed class SensorIndex {

    private readonly IComputer computer;
    private readonly List<ISensor> sensors = new List<ISensor>();
    private readonly Dictionary<string, ISensor> byIdentifier =
      new Dictionary<string, ISensor>(StringComparer.Ordinal);
    private readonly CompareVisitor compare;
    private readonly SensorVisitor collect;
    private bool built;

    public SensorIndex(IComputer computer) {
      this.computer = computer ?? throw new ArgumentNullException(nameof(computer));
      compare = new CompareVisitor(sensors);
      collect = new SensorVisitor(sensor => sensors.Add(sensor));
    }

    /// <summary>Increases every time the set of sensors changes.</summary>
    public int Version { get; private set; }

    /// <summary>The sensors as of the last <see cref="Refresh"/>.</summary>
    public IReadOnlyList<ISensor> Sensors {
      get { return sensors; }
    }

    /// <summary>
    /// Brings the index up to date with the computer. Returns true when the
    /// set of sensors changed (including the first call).
    /// </summary>
    public bool Refresh() {
      if (built) {
        compare.Reset();
        computer.Accept(compare);
        if (!compare.Changed && compare.Count == sensors.Count)
          return false;
      }

      sensors.Clear();
      byIdentifier.Clear();
      computer.Accept(collect);
      foreach (ISensor sensor in sensors) {
        // Two sensors never share an identifier in practice; keep the first.
        string id = sensor.Identifier.ToString();
        if (!byIdentifier.ContainsKey(id))
          byIdentifier.Add(id, sensor);
      }
      built = true;
      Version++;
      return true;
    }

    /// <summary>Looks a sensor up by <see cref="Identifier.ToString"/>.</summary>
    public bool TryGet(string? identifier, out ISensor? sensor) {
      if (identifier == null) {
        sensor = null;
        return false;
      }
      return byIdentifier.TryGetValue(identifier, out sensor);
    }

    /// <summary>Walks the tree and notes whether it still matches the list, in order.</summary>
    private sealed class CompareVisitor : IVisitor {
      private readonly List<ISensor> expected;

      public CompareVisitor(List<ISensor> expected) {
        this.expected = expected;
      }

      public int Count { get; private set; }
      public bool Changed { get; private set; }

      public void Reset() {
        Count = 0;
        Changed = false;
      }

      public void VisitComputer(IComputer computer) {
        computer.Traverse(this);
      }

      public void VisitHardware(IHardware hardware) {
        hardware.Traverse(this);
      }

      public void VisitSensor(ISensor sensor) {
        if (Count >= expected.Count || !ReferenceEquals(expected[Count], sensor))
          Changed = true;
        Count++;
      }

      public void VisitParameter(IParameter parameter) { }
    }
  }
}
