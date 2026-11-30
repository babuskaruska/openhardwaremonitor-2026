/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OpenHardwareMonitor.Hardware.Lighting.OpenRgb {

  /// <summary>
  /// Every device OpenRGB supports, through its SDK server. A supervisor task
  /// connects, reads the device list, re-reads it when the server says it
  /// changed, and reconnects with a growing delay (2 s up to 30 s) when
  /// OpenRGB is closed or restarted.
  /// </summary>
  public sealed class OpenRgbBackend : ILightingBackend {

    /// <summary>First reconnect delay; doubles up to <see cref="MaxRetry"/>. Tests shorten it.</summary>
    internal TimeSpan MinRetry { get; set; } = TimeSpan.FromSeconds(2);

    internal TimeSpan MaxRetry { get; set; } = TimeSpan.FromSeconds(30);

    private readonly object sync = new object();
    private readonly Func<OpenRgbClient> clientFactory;
    // Per connection: which devices were switched to direct mode.
    private readonly HashSet<int> controlled = new HashSet<int>();
    // Per session and device id: the mode a device ran before we took
    // control, for handing it back on exit.
    private readonly Dictionary<string, (int Index, OpenRgbMode Mode)> originalModes =
      new Dictionary<string, (int, OpenRgbMode)>(StringComparer.Ordinal);
    private OpenRgbClient? client;
    private int generation;
    private CancellationTokenSource? stop;
    private Task? supervisor;
    private SemaphoreSlim? wake;
    private volatile LightingBackendState state = LightingBackendState.Stopped;
    private volatile string? statusMessage;
    private IReadOnlyList<LightingDevice> devices = Array.Empty<LightingDevice>();
    private string host = "127.0.0.1";
    private int port = OpenRgbClient.DefaultPort;
    private bool enabled = true;
    private bool wanted;

    public OpenRgbBackend() : this(() => new OpenRgbClient()) {
    }

    /// <summary>For tests: supplies a client configured with short timeouts.</summary>
    internal OpenRgbBackend(Func<OpenRgbClient> clientFactory) {
      this.clientFactory = clientFactory;
    }

    public string Name => "OpenRGB";

    public LightingBackendState State => state;

    public string? StatusMessage => statusMessage;

    public IReadOnlyList<LightingDevice> Devices => Volatile.Read(ref devices);

    public event EventHandler? Changed;

    /// <summary>The negotiated protocol version of the current connection, or null.</summary>
    public int? ProtocolVersion {
      get {
        OpenRgbClient? current = client;
        return current != null && current.IsConnected ? (int)current.ProtocolVersion : null;
      }
    }

    /// <summary>Setting a different address reconnects.</summary>
    public void SetAddress(string newHost, int newPort) {
      if (string.IsNullOrWhiteSpace(newHost))
        newHost = "127.0.0.1";
      newPort = newPort is > 0 and < 65536 ? newPort : OpenRgbClient.DefaultPort;
      bool restart;
      lock (sync) {
        if (newHost == host && newPort == port)
          return;
        host = newHost.Trim();
        port = newPort;
        restart = supervisor != null;
      }
      if (restart) {
        StopSupervisor();
        StartSupervisor();
      }
    }

    public string Address {
      get {
        lock (sync)
          return host + ":" + port.ToString(CultureInfo.InvariantCulture);
      }
    }

    /// <summary>
    /// Off keeps the backend stopped even while the engine wants devices
    /// (the "Use OpenRGB" setting); on again resumes if it was wanted.
    /// </summary>
    public bool Enabled {
      get { lock (sync) return enabled; }
      set {
        bool start;
        lock (sync) {
          if (enabled == value)
            return;
          enabled = value;
          start = value && wanted;
        }
        if (value) {
          if (start)
            StartSupervisor();
        } else {
          StopSupervisor();
        }
      }
    }

    /// <summary>Connects again at once instead of waiting for the next retry.</summary>
    public void Reconnect() {
      bool running;
      lock (sync)
        running = supervisor != null;
      if (!running)
        return;
      StopSupervisor();
      StartSupervisor();
    }

    public void Start() {
      lock (sync)
        wanted = true;
      StartSupervisor();
    }

    public void Stop() {
      lock (sync)
        wanted = false;
      StopSupervisor();
    }

    private void StartSupervisor() {
      lock (sync) {
        if (supervisor != null || !enabled)
          return;
        stop = new CancellationTokenSource();
        wake = new SemaphoreSlim(0);
        CancellationToken token = stop.Token;
        SemaphoreSlim signal = wake;
        // The state is set before the supervisor runs so a fast connection
        // cannot be overwritten by "Looking for OpenRGB".
        SetState(LightingBackendState.Connecting, Tr("Looking for OpenRGB…"));
        supervisor = Task.Run(() => SuperviseAsync(signal, token));
      }
    }

    private void StopSupervisor() {
      Task? running;
      lock (sync) {
        if (supervisor == null)
          return;
        stop!.Cancel();
        running = supervisor;
        supervisor = null;
        DisconnectLocked();
      }
      try {
        running.Wait(3000);
      } catch (Exception) {
        // Cancellation surfaces here.
      }
      Volatile.Write(ref devices, Array.Empty<LightingDevice>());
      SetState(LightingBackendState.Stopped, null);
    }

    private void DisconnectLocked() {
      client?.Dispose();
      client = null;
      controlled.Clear();
    }

    private async Task SuperviseAsync(SemaphoreSlim signal, CancellationToken token) {
      TimeSpan retry = MinRetry;
      while (!token.IsCancellationRequested) {
        OpenRgbClient candidate = clientFactory();
        string targetHost;
        int targetPort;
        lock (sync) {
          targetHost = host;
          targetPort = port;
        }
        try {
          candidate.DeviceListUpdated += delegate { signal.Release(); };
          candidate.Disconnected += delegate { signal.Release(); };
          await candidate.ConnectAsync(targetHost, targetPort, token).ConfigureAwait(false);
          lock (sync) {
            if (token.IsCancellationRequested) {
              candidate.Dispose();
              return;
            }
            client = candidate;
            controlled.Clear();
            generation++;
          }
          retry = MinRetry;

          // Read the list, then wait for a change notification or a lost
          // connection; a notification reads the list again.
          while (!token.IsCancellationRequested && candidate.IsConnected) {
            while (signal.CurrentCount > 0)
              signal.Wait(0);
            IReadOnlyList<OpenRgbController> controllers =
              await candidate.RequestControllersAsync(token).ConfigureAwait(false);
            PublishDevices(controllers);
            await signal.WaitAsync(token).ConfigureAwait(false);
          }
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
          candidate.Dispose();
          return;
        } catch (Exception ex) {
          if (token.IsCancellationRequested) {
            // stopped while waiting: the closed connection is no failure to report
            candidate.Dispose();
            return;
          }
          SetState(LightingBackendState.Unavailable, Describe(ex, targetHost, targetPort));
        }

        lock (sync) {
          if (client == candidate)
            DisconnectLocked();
          else
            candidate.Dispose();
        }
        Volatile.Write(ref devices, Array.Empty<LightingDevice>());
        if (state != LightingBackendState.Unavailable)
          SetState(LightingBackendState.Unavailable, Tr("The connection to OpenRGB was lost. Retrying…"));
        else
          RaiseChanged();

        try {
          await Task.Delay(retry, token).ConfigureAwait(false);
        } catch (OperationCanceledException) {
          return;
        }
        retry = TimeSpan.FromTicks(Math.Min(MaxRetry.Ticks, retry.Ticks * 2));
      }
    }

    private static string Describe(Exception ex, string host, int port) {
      string address = host + ":" + port.ToString(CultureInfo.InvariantCulture);
      if (ex is SocketException || ex is TimeoutException)
        return TrF("OpenRGB is not running, or its SDK server is off ({0}).", address);
      if (ex is OpenRgbProtocolException)
        return TrF("The program at {0} does not speak the OpenRGB SDK protocol.", address);
      return TrF("OpenRGB could not be reached at {0}: {1}", address, ex.Message);
    }

    private void PublishDevices(IReadOnlyList<OpenRgbController> controllers) {
      int currentGeneration;
      lock (sync)
        currentGeneration = generation;
      List<LightingDevice> list = new List<LightingDevice>(controllers.Count);
      Dictionary<string, int> seen = new Dictionary<string, int>(StringComparer.Ordinal);
      foreach (OpenRgbController controller in controllers) {
        LightingDevice device = ToDevice(controller, seen);
        device.Tag = new Handle(currentGeneration, controller.Index, controller);
        list.Add(device);
        lock (sync) {
          if (!originalModes.ContainsKey(device.Id) && controller.ActiveMode >= 0 &&
            controller.ActiveMode < controller.Modes.Count && controller.ActiveMode != controller.FindDirectMode())
            originalModes[device.Id] = (controller.ActiveMode, controller.Modes[controller.ActiveMode]);
        }
      }
      Volatile.Write(ref devices, list);
      SetState(LightingBackendState.Connected, list.Count == 0
        ? Tr("OpenRGB is running but has not found any devices.")
        : TrN(list.Count, "Connected to OpenRGB ({0} device).", "Connected to OpenRGB ({0} devices)."));
    }

    private sealed class Handle {
      public Handle(int generation, int index, OpenRgbController controller) {
        Generation = generation;
        Index = index;
        Controller = controller;
      }
      public int Generation { get; }
      public int Index { get; }
      public OpenRgbController Controller { get; }
    }

    /// <summary>Maps an OpenRGB controller to the neutral model.</summary>
    internal static LightingDevice ToDevice(OpenRgbController controller,
      Dictionary<string, int>? seenIds = null) {
      List<LightingZone> zones = new List<LightingZone>(controller.Zones.Count);
      // A device carries at most 65535 LEDs (the count in a colour packet is
      // 16 bits), so the zones together may not claim more: a server that
      // announces billions would otherwise have the layout allocate them.
      int room = ushort.MaxValue;
      foreach (OpenRgbZone zone in controller.Zones) {
        LightingZoneShape shape = zone.Type switch {
          0 => LightingZoneShape.Single,
          2 => LightingZoneShape.Matrix,
          _ => LightingZoneShape.Linear
        };
        int[]? map = null;
        if (zone.MatrixMap != null) {
          map = new int[zone.MatrixMap.Length];
          for (int i = 0; i < map.Length; i++)
            map[i] = OpenRgbProtocol.MatrixCellToLed(zone.MatrixMap[i]);
        }
        int count = (int)Math.Min(zone.LedCount, (uint)room);
        room -= count;
        zones.Add(new LightingZone(zone.Name, shape, count, (int)zone.MatrixWidth,
          (int)zone.MatrixHeight, map));
      }
      List<string> names = new List<string>(controller.Leds.Count);
      for (int i = 0; i < controller.Leds.Count; i++)
        names.Add(i < controller.LedDisplayNames.Count && controller.LedDisplayNames[i].Length > 0
          ? controller.LedDisplayNames[i] : controller.Leds[i].Name);

      string id = StableId(controller);
      if (seenIds != null) {
        // Identical devices without serials (two RAM sticks of one kit on
        // the same bus are told apart by location; a few devices report
        // neither) get a running number.
        seenIds.TryGetValue(id, out int n);
        seenIds[id] = n + 1;
        if (n > 0)
          id += "#" + (n + 1).ToString(CultureInfo.InvariantCulture);
      }
      return new LightingDevice(id, controller.Name, controller.Vendor,
        MapKind(controller.Type), zones, names);
    }

    private static string StableId(OpenRgbController controller) {
      StringBuilder builder = new StringBuilder("openrgb:");
      builder.Append(controller.Name.Trim());
      if (controller.Serial.Trim().Length > 0)
        builder.Append('|').Append(controller.Serial.Trim());
      else if (controller.Location.Trim().Length > 0)
        builder.Append('|').Append(controller.Location.Trim());
      return builder.ToString();
    }

    /// <summary>OpenRGB's device_type enumeration (RGBController.h).</summary>
    public static LightingDeviceKind MapKind(int type) {
      return type switch {
        0 => LightingDeviceKind.Motherboard,
        1 => LightingDeviceKind.Memory,
        2 => LightingDeviceKind.GraphicsCard,
        3 => LightingDeviceKind.Cooler,
        4 => LightingDeviceKind.LedStrip,
        5 => LightingDeviceKind.Keyboard,
        6 => LightingDeviceKind.Mouse,
        7 => LightingDeviceKind.Mousepad,
        8 => LightingDeviceKind.Headset,
        9 => LightingDeviceKind.HeadsetStand,
        10 => LightingDeviceKind.Gamepad,
        11 => LightingDeviceKind.Light,
        12 => LightingDeviceKind.Speaker,
        13 => LightingDeviceKind.Virtual,
        14 => LightingDeviceKind.Storage,
        15 => LightingDeviceKind.Case,
        16 => LightingDeviceKind.Microphone,
        17 => LightingDeviceKind.Accessory,
        18 => LightingDeviceKind.Keypad,
        _ => LightingDeviceKind.Unknown
      };
    }

    public void SendColors(LightingDevice device, ReadOnlySpan<RgbColor> colors) {
      if (device.Tag is not Handle handle)
        return;
      lock (sync) {
        OpenRgbClient? current = client;
        // A device from an earlier connection may have a different index now.
        if (current == null || !current.IsConnected || handle.Generation != generation)
          return;
        int count = handle.Controller.Leds.Count;
        if (count == 0)
          return;
        try {
          if (controlled.Add(handle.Index))
            current.SetCustomMode(handle.Index);
          if (colors.Length == count) {
            current.UpdateLeds(handle.Index, colors);
          } else {
            RgbColor[] fitted = new RgbColor[count];
            colors.Slice(0, Math.Min(count, colors.Length)).CopyTo(fitted);
            current.UpdateLeds(handle.Index, fitted);
          }
        } catch (IOException) {
          // The supervisor notices the lost connection and reconnects.
        }
      }
    }

    public void Release(LightingReleaseMode mode) {
      lock (sync) {
        OpenRgbClient? current = client;
        if (current != null && current.IsConnected && mode != LightingReleaseMode.LeaveAsIs) {
          foreach (LightingDevice device in Devices) {
            if (device.Tag is not Handle handle || handle.Generation != generation ||
              !controlled.Contains(handle.Index))
              continue;
            try {
              if (mode == LightingReleaseMode.TurnOff) {
                current.UpdateLeds(handle.Index, new RgbColor[handle.Controller.Leds.Count]);
              } else if (originalModes.TryGetValue(device.Id, out var original)) {
                current.UpdateMode(handle.Index, original.Index, original.Mode);
              }
            } catch (IOException) {
              break;
            }
          }
        }
        controlled.Clear();
      }
    }

    private void SetState(LightingBackendState newState, string? message) {
      state = newState;
      statusMessage = message;
      RaiseChanged();
    }

    private void RaiseChanged() {
      try {
        Changed?.Invoke(this, EventArgs.Empty);
      } catch (Exception) {
        // Subscribers must not break the supervisor.
      }
    }

    public void Dispose() {
      Stop();
    }
  }
}
