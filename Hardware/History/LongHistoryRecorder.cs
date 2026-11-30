/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.History {

  /// <summary>A raw sample waiting to be written.</summary>
  internal struct RawSample {
    public int Series;
    public long Second;
    public float Value;
  }

  /// <summary>A minute or quarter-hour slice waiting to be written.</summary>
  internal struct SliceSample {
    public int Series;
    public long Second;
    public float Minimum;
    public float Average;
    public float Maximum;
    public int Count;
  }

  /// <summary>A sensor the recorder reads, and the series it writes to.</summary>
  internal sealed class RecorderSlot {

    public RecorderSlot(ISensor sensor, int series, int decimals) {
      Sensor = sensor;
      Series = series;
      Decimals = decimals;
    }

    public readonly ISensor Sensor;
    public readonly int Series;
    public readonly int Decimals;

    // The readings since the last raw sample.
    public double Sum;
    public int Count;

    // The readings of the current minute.
    public long Minute = -1;
    public double MinuteSum;
    public int MinuteCount;
    public float MinuteMinimum;
    public float MinuteMaximum;
  }

  /// <summary>
  /// The sensor-thread half of the long history. After every sensor update
  /// <see cref="Sample"/> adds each recorded sensor's reading to its
  /// interval and minute accumulators and, when an interval or minute ends,
  /// puts a sample into a fixed buffer. Nothing is allocated there: the
  /// buffers are sized when the sensors are bound, and a full buffer drops
  /// samples (counted) rather than growing. Once a minute the background
  /// flush swaps the buffers under the lock (microseconds) and encodes the
  /// full one outside it.
  /// </summary>
  internal sealed class LongHistoryRecorder {

    /// <summary>How many minutes the buffers hold when a flush is late.</summary>
    internal const int BufferMinutes = 5;

    private readonly object gate = new object();
    private RecorderSlot[] slots = Array.Empty<RecorderSlot>();
    private long intervalTicks = TimeSpan.TicksPerSecond * 5;
    private long nextSampleTicks;

    private RawSample[] raw = Array.Empty<RawSample>();
    private RawSample[] rawSpare = Array.Empty<RawSample>();
    private int rawCount;
    private SliceSample[] minutes = Array.Empty<SliceSample>();
    private SliceSample[] minutesSpare = Array.Empty<SliceSample>();
    private int minuteCount;

    /// <summary>Samples lost to a full buffer since the start.</summary>
    public long Dropped { get; private set; }

    public int SlotCount {
      get {
        lock (gate)
          return slots.Length;
      }
    }

    public TimeSpan Interval {
      get { return TimeSpan.FromTicks(intervalTicks); }
    }

    /// <summary>The bound slots (a copy of the array, not of the slots).</summary>
    public RecorderSlot[] Slots {
      get {
        lock (gate)
          return (RecorderSlot[])slots.Clone();
      }
    }

    /// <summary>
    /// Binds new sensors and sizes the buffers (this allocates). Samples of
    /// the old slots not yet drained are kept; their open minutes are closed
    /// at <paramref name="nowUtc"/>.
    /// </summary>
    public void Configure(RecorderSlot[] newSlots, TimeSpan interval, DateTime nowUtc) {
      lock (gate) {
        long newInterval = Math.Max(TimeSpan.TicksPerSecond, interval.Ticks);
        // Open minutes of sensors that stay keep accumulating; the others close now.
        Dictionary<int, RecorderSlot> old = new Dictionary<int, RecorderSlot>();
        foreach (RecorderSlot slot in slots)
          old[slot.Series] = slot;
        int perMinute = (int)Math.Ceiling(TimeSpan.TicksPerMinute / (double)newInterval) + 1;
        int rawCapacity = Math.Max(64, newSlots.Length * perMinute * BufferMinutes + 16);
        int minuteCapacity = Math.Max(32, (newSlots.Length + old.Count) * (BufferMinutes + 2));
        RawSample[] newRaw = new RawSample[Math.Max(rawCapacity, rawCount)];
        Array.Copy(raw, newRaw, rawCount);
        SliceSample[] newMinutes = new SliceSample[Math.Max(minuteCapacity, minuteCount + old.Count)];
        Array.Copy(minutes, newMinutes, minuteCount);
        raw = newRaw;
        minutes = newMinutes;
        rawSpare = new RawSample[raw.Length];
        minutesSpare = new SliceSample[minutes.Length];
        foreach (RecorderSlot slot in newSlots) {
          if (old.TryGetValue(slot.Series, out RecorderSlot? previous)) {
            slot.Sum = previous.Sum;
            slot.Count = previous.Count;
            slot.Minute = previous.Minute;
            slot.MinuteSum = previous.MinuteSum;
            slot.MinuteCount = previous.MinuteCount;
            slot.MinuteMinimum = previous.MinuteMinimum;
            slot.MinuteMaximum = previous.MinuteMaximum;
            old.Remove(slot.Series);
          }
        }
        foreach (RecorderSlot gone in old.Values)
          CloseMinute(gone);
        slots = newSlots;
        if (newInterval != intervalTicks) {
          intervalTicks = newInterval;
          nextSampleTicks = 0;
        }
      }
    }

    /// <summary>
    /// One sensor update: on the sensor thread, under the hardware lock.
    /// Allocates nothing.
    /// </summary>
    public void Sample(DateTime utc) {
      lock (gate) {
        long now = utc.Ticks;
        // The first call (which samples at once), or the clock went back by more than an interval.
        if (nextSampleTicks == 0 || now < nextSampleTicks - 2 * intervalTicks)
          nextSampleTicks = now / intervalTicks * intervalTicks;
        bool emit = now >= nextSampleTicks;
        long second = LongHistoryFormat.ToUnix(utc);
        long minute = second / 60;
        RecorderSlot[] current = slots;
        for (int i = 0; i < current.Length; i++) {
          RecorderSlot slot = current[i];
          if (slot.Minute >= 0 && slot.Minute != minute)
            CloseMinute(slot);
          float? reading = slot.Sensor.Value;
          if (reading.HasValue && float.IsFinite(reading.Value)) {
            float v = reading.Value;
            slot.Sum += v;
            slot.Count++;
            if (slot.MinuteCount == 0) {
              slot.Minute = minute;
              slot.MinuteMinimum = v;
              slot.MinuteMaximum = v;
            } else {
              if (v < slot.MinuteMinimum)
                slot.MinuteMinimum = v;
              if (v > slot.MinuteMaximum)
                slot.MinuteMaximum = v;
            }
            slot.MinuteSum += v;
            slot.MinuteCount++;
          }
          if (emit && slot.Count > 0) {
            if (rawCount < raw.Length) {
              ref RawSample sample = ref raw[rawCount++];
              sample.Series = slot.Series;
              sample.Second = second;
              sample.Value = (float)(slot.Sum / slot.Count);
            } else {
              Dropped++;
            }
            slot.Sum = 0;
            slot.Count = 0;
          }
        }
        if (emit)
          nextSampleTicks = (now / intervalTicks + 1) * intervalTicks;
      }
    }

    private void CloseMinute(RecorderSlot slot) {
      if (slot.MinuteCount > 0) {
        if (minuteCount < minutes.Length) {
          ref SliceSample s = ref minutes[minuteCount++];
          s.Series = slot.Series;
          s.Second = slot.Minute * 60;
          s.Minimum = slot.MinuteMinimum;
          s.Maximum = slot.MinuteMaximum;
          s.Average = (float)(slot.MinuteSum / slot.MinuteCount);
          s.Count = slot.MinuteCount;
        } else {
          Dropped++;
        }
      }
      slot.Minute = -1;
      slot.MinuteSum = 0;
      slot.MinuteCount = 0;
    }

    /// <summary>Closes every open minute, for the last flush before closing.</summary>
    public void CloseAllMinutes() {
      lock (gate) {
        foreach (RecorderSlot slot in slots)
          CloseMinute(slot);
      }
    }

    /// <summary>
    /// Hands over what was collected: swaps in the empty buffers and returns
    /// the full ones with their counts. Valid until the next call; the flush
    /// is the only caller.
    /// </summary>
    public void Drain(out RawSample[] rawSamples, out int rawSampleCount, out SliceSample[] minuteSamples,
      out int minuteSampleCount) {
      lock (gate) {
        rawSamples = raw;
        rawSampleCount = rawCount;
        minuteSamples = minutes;
        minuteSampleCount = minuteCount;
        raw = rawSpare;
        rawSpare = rawSamples;
        minutes = minutesSpare;
        minutesSpare = minuteSamples;
        rawCount = 0;
        minuteCount = 0;
      }
    }
  }

  /// <summary>
  /// Builds quarter-hour slices from minute slices on the flush thread. A
  /// quarter is written when it is complete; the open ones are written as
  /// pieces when the application closes (the reader merges pieces of the
  /// same slice).
  /// </summary>
  internal sealed class QuarterAggregator {

    private sealed class Open {
      public long Quarter = -1;
      public double Sum;
      public int Count;
      public float Minimum, Maximum;
    }

    private readonly Dictionary<int, Open> open = new Dictionary<int, Open>();

    /// <summary>Adds a minute slice; a finished quarter of the same series goes to <paramref name="output"/>.</summary>
    public void Add(in SliceSample minute, List<SliceSample> output) {
      if (minute.Count <= 0 || !float.IsFinite(minute.Average))
        return;
      long quarter = minute.Second / 900 * 900;
      if (!open.TryGetValue(minute.Series, out Open? q)) {
        q = new Open();
        open.Add(minute.Series, q);
      }
      if (q.Count > 0 && q.Quarter != quarter)
        Emit(minute.Series, q, output);
      if (q.Count == 0) {
        q.Quarter = quarter;
        q.Minimum = minute.Minimum;
        q.Maximum = minute.Maximum;
      } else {
        q.Minimum = Math.Min(q.Minimum, minute.Minimum);
        q.Maximum = Math.Max(q.Maximum, minute.Maximum);
      }
      q.Sum += (double)minute.Average * minute.Count;
      q.Count += minute.Count;
    }

    /// <summary>Emits the quarters that ended before <paramref name="nowSecond"/>.</summary>
    public void EmitFinished(long nowSecond, List<SliceSample> output) {
      foreach (KeyValuePair<int, Open> pair in open)
        if (pair.Value.Count > 0 && pair.Value.Quarter + 900 <= nowSecond)
          Emit(pair.Key, pair.Value, output);
    }

    /// <summary>Emits every open quarter as a piece (before closing).</summary>
    public void EmitAll(List<SliceSample> output) {
      foreach (KeyValuePair<int, Open> pair in open)
        if (pair.Value.Count > 0)
          Emit(pair.Key, pair.Value, output);
    }

    private static void Emit(int series, Open q, List<SliceSample> output) {
      output.Add(new SliceSample {
        Series = series,
        Second = q.Quarter,
        Minimum = q.Minimum,
        Maximum = q.Maximum,
        Average = (float)(q.Sum / q.Count),
        Count = q.Count
      });
      q.Count = 0;
      q.Sum = 0;
      q.Quarter = -1;
    }

    public void Clear() {
      open.Clear();
    }
  }
}
