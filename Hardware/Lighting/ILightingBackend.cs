/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Lighting {

  public enum LightingBackendState {
    /// <summary>Not started (lighting is off and the page is closed).</summary>
    Stopped,
    /// <summary>Looking for the service or devices.</summary>
    Connecting,
    /// <summary>Working; <see cref="ILightingBackend.Devices"/> is current.</summary>
    Connected,
    /// <summary>The service is not there, for example OpenRGB is not running.</summary>
    Unavailable
  }

  /// <summary>What a backend does when lighting control ends.</summary>
  public enum LightingReleaseMode {
    /// <summary>Devices keep the last colours they were sent.</summary>
    LeaveAsIs,
    /// <summary>Every LED is switched off.</summary>
    TurnOff,
    /// <summary>Devices return to the effect they ran before control started.</summary>
    Restore
  }

  /// <summary>
  /// A source of lighting devices. Backends do their own networking or device
  /// I/O on their own threads; the effects engine only calls
  /// <see cref="SendColors"/> from its worker, never from the UI or sensor
  /// thread.
  /// </summary>
  public interface ILightingBackend : IDisposable {

    /// <summary>For example "OpenRGB".</summary>
    string Name { get; }

    LightingBackendState State { get; }

    /// <summary>A short sentence about the state, for the page.</summary>
    string? StatusMessage { get; }

    /// <summary>A snapshot; replaced (never mutated) when the device list changes.</summary>
    IReadOnlyList<LightingDevice> Devices { get; }

    /// <summary>State or devices changed. Raised on any thread.</summary>
    event EventHandler? Changed;

    /// <summary>Starts finding devices. Reading devices never changes them.</summary>
    void Start();

    /// <summary>Stops and disconnects. Does not touch the devices.</summary>
    void Stop();

    /// <summary>
    /// Takes control of a device (for OpenRGB: switches it to its direct
    /// mode) and sends one colour per LED. Called from the engine worker.
    /// </summary>
    void SendColors(LightingDevice device, ReadOnlySpan<RgbColor> colors);

    /// <summary>Ends control of every device this backend sent colours to.</summary>
    void Release(LightingReleaseMode mode);
  }
}
