/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace OpenHardwareMonitor.Hardware.Lighting.OpenRgb {

  /// <summary>
  /// A client for the OpenRGB SDK server (Settings › SDK Server in OpenRGB,
  /// default 127.0.0.1:6742).
  ///
  /// One background task reads every packet from the server: replies complete
  /// the single outstanding request (requests are serialised, as in OpenRGB's
  /// own NetworkClient), and DEVICE_LIST_UPDATED notifications, which the
  /// server may send at any moment, raise <see cref="DeviceListUpdated"/>.
  /// Colour updates have no reply, so they are plain synchronous writes with a
  /// send timeout: a hung server can delay a frame, never the caller forever.
  /// </summary>
  internal sealed class OpenRgbClient : IDisposable {

    public const int DefaultPort = 6742;

    private readonly string clientName;
    private readonly object writeLock = new object();
    private readonly object pendingLock = new object();
    private readonly SemaphoreSlim requestGate = new SemaphoreSlim(1, 1);
    private TcpClient? tcp;
    private NetworkStream? stream;
    private CancellationTokenSource? readCancel;
    private Task? readTask;
    private PendingRequest? pending;
    private int disconnectRaised;
    private bool disposed;

    public OpenRgbClient(string clientName = "OHM Bench") {
      this.clientName = clientName;
    }

    /// <summary>
    /// The newest protocol to ask for. 4 (OpenRGB 0.9) is the default: every
    /// newer server still speaks it, and it carries everything this
    /// application uses. 5 is parsed too; 6 changes device addressing and is
    /// not supported.
    /// </summary>
    public uint MaxProtocolVersion { get; set; } = 4;

    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(2);

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Protocol 0 servers never answer the version request, so the client
    /// waits this long and then assumes 0, as OpenRGB's own client does.
    /// </summary>
    public TimeSpan ProtocolVersionTimeout { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>The negotiated protocol version: the lower of ours and the server's.</summary>
    public uint ProtocolVersion { get; private set; }

    /// <summary>The server's own protocol version, or 0 when it did not say.</summary>
    public uint ServerProtocolVersion { get; private set; }

    public bool IsConnected {
      get { return stream != null && Volatile.Read(ref disconnectRaised) == 0; }
    }

    /// <summary>The server's device list changed; read the controllers again. Raised on a worker thread.</summary>
    public event EventHandler? DeviceListUpdated;

    /// <summary>The connection was lost (not raised by <see cref="Dispose"/>). Raised on a worker thread.</summary>
    public event EventHandler<Exception?>? Disconnected;

    /// <summary>
    /// Connects, negotiates the protocol version and announces the client
    /// name. Throws <see cref="SocketException"/>, <see cref="TimeoutException"/>
    /// or <see cref="IOException"/> when the server is not reachable.
    /// </summary>
    public async Task ConnectAsync(string host, int port, CancellationToken cancellationToken = default) {
      ObjectDisposedException.ThrowIf(disposed, this);
      if (tcp != null)
        throw new InvalidOperationException("Already connected.");

      TcpClient client = new TcpClient { NoDelay = true };
      client.SendTimeout = 2000;
      try {
        using (CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)) {
          timeout.CancelAfter(ConnectTimeout);
          try {
            await client.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
          } catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) {
            throw new TimeoutException("The OpenRGB SDK server did not accept the connection in time.");
          }
        }
      } catch {
        client.Dispose();
        throw;
      }

      tcp = client;
      stream = client.GetStream();
      disconnectRaised = 0;
      readCancel = new CancellationTokenSource();
      readTask = Task.Run(() => ReadLoopAsync(stream, readCancel.Token));

      try {
        uint clientVersion = Math.Min(MaxProtocolVersion, OpenRgbProtocol.MaxSupportedVersion);
        byte[]? reply = await RequestAsync(OpenRgbProtocol.BuildRequestProtocolVersion(clientVersion),
          OpenRgbPacketId.RequestProtocolVersion, 0, ProtocolVersionTimeout, true,
          cancellationToken).ConfigureAwait(false);
        ServerProtocolVersion = reply != null ? OpenRgbProtocol.ReadUInt32Reply(reply) : 0;
        ProtocolVersion = Math.Min(ServerProtocolVersion, clientVersion);
        Send(OpenRgbProtocol.BuildSetClientName(clientName));
      } catch {
        Close();
        throw;
      }
    }

    public async Task<int> RequestControllerCountAsync(CancellationToken cancellationToken = default) {
      byte[]? reply = await RequestAsync(OpenRgbProtocol.BuildRequestControllerCount(),
        OpenRgbPacketId.RequestControllerCount, 0, RequestTimeout, false,
        cancellationToken).ConfigureAwait(false);
      uint count = OpenRgbProtocol.ReadUInt32Reply(reply!);
      if (count > 4096)
        throw new OpenRgbProtocolException("The server reported an implausible number of devices.");
      return (int)count;
    }

    public async Task<OpenRgbController> RequestControllerAsync(int index,
      CancellationToken cancellationToken = default) {
      uint version = ProtocolVersion;
      byte[]? reply = await RequestAsync(OpenRgbProtocol.BuildRequestControllerData((uint)index, version),
        OpenRgbPacketId.RequestControllerData, (uint)index, RequestTimeout, false,
        cancellationToken).ConfigureAwait(false);
      return OpenRgbProtocol.ParseController(reply!, version, index);
    }

    /// <summary>Reads every controller, in server order.</summary>
    public async Task<IReadOnlyList<OpenRgbController>> RequestControllersAsync(
      CancellationToken cancellationToken = default) {
      int count = await RequestControllerCountAsync(cancellationToken).ConfigureAwait(false);
      List<OpenRgbController> controllers = new List<OpenRgbController>(count);
      for (int i = 0; i < count; i++)
        controllers.Add(await RequestControllerAsync(i, cancellationToken).ConfigureAwait(false));
      return controllers;
    }

    /// <summary>Switches a device to its software-controlled ("Direct") mode.</summary>
    public void SetCustomMode(int deviceIndex) {
      Send(OpenRgbProtocol.BuildSetCustomMode((uint)deviceIndex));
    }

    /// <summary>One colour per LED of the device.</summary>
    public void UpdateLeds(int deviceIndex, ReadOnlySpan<RgbColor> colors) {
      Send(OpenRgbProtocol.BuildUpdateLeds((uint)deviceIndex, colors));
    }

    public void UpdateZoneLeds(int deviceIndex, int zoneIndex, ReadOnlySpan<RgbColor> colors) {
      Send(OpenRgbProtocol.BuildUpdateZoneLeds((uint)deviceIndex, (uint)zoneIndex, colors));
    }

    public void UpdateSingleLed(int deviceIndex, int ledIndex, RgbColor color) {
      Send(OpenRgbProtocol.BuildUpdateSingleLed((uint)deviceIndex, ledIndex, color));
    }

    /// <summary>Selects a hardware mode, for example to hand a device back to its own effect.</summary>
    public void UpdateMode(int deviceIndex, int modeIndex, OpenRgbMode mode) {
      Send(OpenRgbProtocol.BuildUpdateMode((uint)deviceIndex, modeIndex, mode, ProtocolVersion));
    }

    // ---- plumbing -------------------------------------------------------------------

    private sealed class PendingRequest {
      public PendingRequest(uint packetId, uint deviceIndex) {
        PacketId = packetId;
        DeviceIndex = deviceIndex;
      }
      public uint PacketId { get; }
      public uint DeviceIndex { get; }
      public TaskCompletionSource<byte[]> Completion { get; } =
        new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <returns>The reply payload, or null on timeout when <paramref name="nullOnTimeout"/> is set.</returns>
    private async Task<byte[]?> RequestAsync(byte[] packet, uint replyId, uint deviceIndex,
      TimeSpan timeout, bool nullOnTimeout, CancellationToken cancellationToken) {
      ObjectDisposedException.ThrowIf(disposed, this);
      await requestGate.WaitAsync(cancellationToken).ConfigureAwait(false);
      PendingRequest request = new PendingRequest(replyId, deviceIndex);
      try {
        lock (pendingLock)
          pending = request;
        if (!IsConnected)
          throw new IOException("Not connected to the OpenRGB SDK server.");
        Send(packet);
        Task finished = await Task.WhenAny(request.Completion.Task,
          Task.Delay(timeout, cancellationToken)).ConfigureAwait(false);
        if (finished != request.Completion.Task) {
          cancellationToken.ThrowIfCancellationRequested();
          // The request may still fail later (the connection drops): seen
          // here, so it is not reported as an unobserved background error.
          _ = request.Completion.Task.ContinueWith(t => _ = t.Exception,
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
          if (nullOnTimeout)
            return null;
          throw new TimeoutException("The OpenRGB SDK server did not answer in time.");
        }
        return await request.Completion.Task.ConfigureAwait(false);
      } finally {
        lock (pendingLock) {
          if (pending == request)
            pending = null;
        }
        requestGate.Release();
      }
    }

    private void Send(byte[] packet) {
      NetworkStream? current = stream;
      if (current == null || !IsConnected)
        throw new IOException("Not connected to the OpenRGB SDK server.");
      try {
        lock (writeLock)
          current.Write(packet, 0, packet.Length);
      } catch (Exception ex) when (ex is IOException || ex is SocketException ||
        ex is ObjectDisposedException) {
        OnConnectionLost(ex);
        throw new IOException("The connection to the OpenRGB SDK server was lost.", ex);
      }
    }

    private async Task ReadLoopAsync(NetworkStream source, CancellationToken cancellationToken) {
      byte[] header = new byte[OpenRgbProtocol.HeaderSize];
      Exception? error = null;
      try {
        while (!cancellationToken.IsCancellationRequested) {
          await source.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
          OpenRgbProtocol.Header h = OpenRgbProtocol.ReadHeader(header);
          byte[] payload = h.PayloadSize == 0 ? Array.Empty<byte>() : new byte[h.PayloadSize];
          if (payload.Length > 0)
            await source.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
          Dispatch(h, payload);
        }
      } catch (OperationCanceledException) {
        return;
      } catch (Exception ex) {
        error = ex;
      }
      if (!cancellationToken.IsCancellationRequested)
        OnConnectionLost(error);
    }

    private void Dispatch(OpenRgbProtocol.Header header, byte[] payload) {
      if (header.PacketId == OpenRgbPacketId.DeviceListUpdated) {
        try {
          DeviceListUpdated?.Invoke(this, EventArgs.Empty);
        } catch (Exception) {
          // A subscriber's failure must not stop the reader.
        }
        return;
      }
      PendingRequest? request;
      lock (pendingLock)
        request = pending;
      // Replies to anything else (for example a late version reply after a
      // timeout) are dropped.
      if (request != null && request.PacketId == header.PacketId &&
        (request.PacketId != OpenRgbPacketId.RequestControllerData ||
         request.DeviceIndex == header.DeviceIndex))
        request.Completion.TrySetResult(payload);
    }

    private void OnConnectionLost(Exception? error) {
      if (Interlocked.Exchange(ref disconnectRaised, 1) != 0)
        return;
      PendingRequest? request;
      lock (pendingLock)
        request = pending;
      request?.Completion.TrySetException(new IOException(
        "The connection to the OpenRGB SDK server was lost.", error));
      if (disposed)
        return;
      try {
        Disconnected?.Invoke(this, error);
      } catch (Exception) {
        // Subscribers must not break the reader.
      }
    }

    private void Close() {
      Interlocked.Exchange(ref disconnectRaised, 1);
      readCancel?.Cancel();
      try {
        stream?.Dispose();
        tcp?.Dispose();
      } catch (Exception) {
        // Closing is best effort.
      }
      PendingRequest? request;
      lock (pendingLock)
        request = pending;
      request?.Completion.TrySetException(new IOException("The client was closed."));
      stream = null;
      tcp = null;
    }

    public void Dispose() {
      if (disposed)
        return;
      disposed = true;
      Close();
      try {
        readTask?.Wait(1000);
      } catch (Exception) {
        // The reader ends with the socket.
      }
      // The request gate is not disposed: a request finishing on another
      // thread may still release it, and it holds no kernel handle.
      readCancel?.Dispose();
    }
  }
}
