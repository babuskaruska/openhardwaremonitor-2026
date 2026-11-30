/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using HidSharp;

namespace OpenHardwareMonitor.Hardware.Controller {

  /// <summary>
  /// Base of the USB HID devices: keeps one stream open with short timeouts
  /// (a device that stops answering must not hold up the sensor thread),
  /// reopens it after an error and clears the readings while the device
  /// is gone.
  /// </summary>
  internal abstract class HidHardware : Hardware {

    protected const int TimeoutMs = 500;

    protected readonly HidDevice device;
    private HidStream? stream;
    private int failures;

    // Streams opened by constructors still running, so that a constructor
    // that fails part-way does not leave its device open.
    [ThreadStatic]
    private static List<HidStream>? constructing;

    /// <summary>Call before constructing a device.</summary>
    internal static void BeginConstruction() {
      constructing = new List<HidStream>();
    }

    /// <summary>Call after constructing a device; closes its streams when it failed.</summary>
    internal static void EndConstruction(bool success) {
      List<HidStream>? list = constructing;
      constructing = null;
      if (success || list == null)
        return;
      foreach (HidStream s in list) {
        try {
          s.Dispose();
        } catch (Exception e) when (IsDeviceError(e)) {
        }
      }
    }

    protected HidHardware(string name, Identifier identifier, HidDevice device,
      ISettings settings) : base(name, identifier, settings)
    {
      this.device = device;
    }

    /// <summary>The open stream, opening it when needed; null when that fails.</summary>
    protected HidStream? Stream {
      get {
        if (stream != null)
          return stream;
        // After repeated failures try only every tenth update.
        if (failures > 3 && failures++ % 10 != 0)
          return null;
        try {
          if (device.TryOpen(out HidStream opened)) {
            opened.ReadTimeout = TimeoutMs;
            opened.WriteTimeout = TimeoutMs;
            stream = opened;
            constructing?.Add(opened);
            return stream;
          }
        } catch (Exception e) when (IsDeviceError(e)) {
        }
        failures++;
        return null;
      }
    }

    internal static bool IsDeviceError(Exception e) {
      return e is IOException || e is TimeoutException ||
        e is ObjectDisposedException || e is UnauthorizedAccessException ||
        e is InvalidOperationException;
    }

    public sealed override void Update() {
      HidStream? s = Stream;
      if (s == null) {
        ClearValues();
        return;
      }
      try {
        Read(s);
        failures = 0;
      } catch (Exception e) when (IsDeviceError(e)) {
        CloseStream();
        failures++;
        ClearValues();
      }
    }

    /// <summary>Reads the device into the sensors. May throw device errors.</summary>
    protected abstract void Read(HidStream stream);

    private const int DrainTimeoutMs = 2;
    private const int QueuedWithinMs = 3;

    /// <summary>
    /// Reads the newest input report of a device that sends them unasked.
    ///
    /// Windows keeps up to 32 reports per open handle and hands out the
    /// oldest. Read once per update, a device that reports a little faster
    /// than the update runs fell behind until the queue was full: the liquid
    /// temperature a fan curve acted on was then up to half a minute old. A
    /// report that was there at once came from the queue, so the reports
    /// behind it are read too and the last one is kept.
    /// </summary>
    protected int ReadLatest(HidStream stream, byte[] buffer) {
      long started = Stopwatch.GetTimestamp();
      int count = stream.Read(buffer, 0, buffer.Length);
      if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > QueuedWithinMs)
        return count;

      stream.ReadTimeout = DrainTimeoutMs;
      try {
        for (int i = 0; i < 64; i++)
          count = stream.Read(buffer, 0, buffer.Length);
      } catch (TimeoutException) {
        // The queue is empty; the buffer holds the last complete report.
      } finally {
        stream.ReadTimeout = TimeoutMs;
      }
      return count;
    }

    /// <summary>The sensors to clear while the device does not answer.</summary>
    protected abstract IEnumerable<Sensor> ReadingSensors { get; }

    private void ClearValues() {
      foreach (Sensor sensor in ReadingSensors)
        sensor.Value = null;
    }

    private void CloseStream() {
      try {
        stream?.Dispose();
      } catch (Exception e) when (IsDeviceError(e)) {
      }
      stream = null;
    }

    public override void Close() {
      CloseStream();
      base.Close();
    }
  }
}
