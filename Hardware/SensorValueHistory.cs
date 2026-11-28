/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using OpenHardwareMonitor.Collections;

namespace OpenHardwareMonitor.Hardware {

  /// <summary>
  /// A sensor's samples in half the memory of <see cref="SensorValue"/>.
  ///
  /// A <see cref="SensorValue"/> is 16 bytes (a float padded next to a
  /// DateTime). Kept for a day, a changing sensor holds about 21,600 samples,
  /// so a few hundred sensors held tens of megabytes. Here each sample is a
  /// float and a 32-bit count of quarter seconds since 2020 (good until 2054),
  /// 8 bytes. Times are rounded up to the next quarter second; samples are at
  /// least a second apart and the saved history keeps whole seconds anyway.
  ///
  /// Readers see an ordinary list of <see cref="SensorValue"/>.
  /// </summary>
  internal sealed class SensorValueHistory : IReadOnlyList<SensorValue> {

    private readonly struct Packed {
      public Packed(float value, uint time) {
        Value = value;
        Time = time;
      }
      public readonly float Value;
      public readonly uint Time;
    }

    private static readonly long EpochTicks =
      new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
    private const long TicksPerUnit = TimeSpan.TicksPerMillisecond * 250;

    private readonly RingCollection<Packed> ring = new RingCollection<Packed>();

    internal static uint PackTime(DateTime time) {
      long offset = time.Ticks - EpochTicks;
      if (offset <= 0)
        return 0;
      long units = (offset + TicksPerUnit - 1) / TicksPerUnit;
      return units >= uint.MaxValue ? uint.MaxValue : (uint)units;
    }

    internal static DateTime UnpackTime(uint time) {
      return new DateTime(EpochTicks + time * TicksPerUnit, DateTimeKind.Utc);
    }

    private static SensorValue Unpack(Packed packed) {
      return new SensorValue(packed.Value, UnpackTime(packed.Time));
    }

    public int Count {
      get { return ring.Count; }
    }

    public SensorValue this[int index] {
      get { return Unpack(ring[index]); }
    }

    public SensorValue First {
      get { return Unpack(ring.First); }
    }

    public SensorValue Last {
      get { return Unpack(ring.Last); }
      set { ring.Last = new Packed(value.Value, PackTime(value.Time)); }
    }

    /// <summary>The value of the sample at <paramref name="index"/>, without building a SensorValue.</summary>
    public float ValueAt(int index) {
      return ring[index].Value;
    }

    public void Append(float value, DateTime time) {
      ring.Append(new Packed(value, PackTime(time)));
    }

    public void RemoveFirst() {
      ring.Remove();
    }

    public void CopyTo(SensorValue[] destination, int index) {
      if (destination == null)
        throw new ArgumentNullException(nameof(destination));
      if (index < 0 || destination.Length - index < ring.Count)
        throw new ArgumentOutOfRangeException(nameof(index));
      for (int i = 0; i < ring.Count; i++)
        destination[index + i] = Unpack(ring[i]);
    }

    public IEnumerator<SensorValue> GetEnumerator() {
      for (int i = 0; i < ring.Count; i++)
        yield return Unpack(ring[i]);
    }

    IEnumerator IEnumerable.GetEnumerator() {
      return GetEnumerator();
    }
  }
}
