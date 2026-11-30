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
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace OpenHardwareMonitor.Hardware.Remote {

  /// <summary>
  /// The announcement a PC broadcasts on the LAN so others can find it:
  /// its name, its web server port and a random instance id. Never the
  /// token: finding a PC is not access to it, the pairing code still has to
  /// be entered.
  ///
  /// Text, at most 512 bytes:
  /// <code>
  /// OHMB-ANNOUNCE 1
  /// id=0123456789abcdef
  /// port=8085
  /// name=Office PC
  /// </code>
  /// </summary>
  public sealed class DiscoveryPacket {

    public const string Magic = "OHMB-ANNOUNCE 1";
    public const int MaxBytes = 512;
    private const int MaxLines = 8;

    public DiscoveryPacket(string id, int port, string name) {
      Id = id;
      Port = port;
      Name = name;
    }

    /// <summary>16 lower-case hex digits.</summary>
    public string Id { get; }
    public int Port { get; }
    /// <summary>Cleaned; may be empty.</summary>
    public string Name { get; }

    public byte[] ToBytes() {
      string name = RemoteText.Clean(Name, RemoteLimits.MachineLength);
      string text = Magic + "\nid=" + Id + "\nport=" + Port.ToString(CultureInfo.InvariantCulture) +
        "\nname=" + name + "\n";
      byte[] bytes = Encoding.UTF8.GetBytes(text);
      return bytes.Length <= MaxBytes ? bytes : Encoding.UTF8.GetBytes(Magic + "\nid=" + Id + "\nport=" +
        Port.ToString(CultureInfo.InvariantCulture) + "\n");
    }

    public static bool IsValidId(string? id) {
      if (id == null || id.Length != 16)
        return false;
      foreach (char c in id)
        if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f'))
          return false;
      return true;
    }

    /// <summary>
    /// The packet, or null for anything else: wrong size or magic, invalid
    /// UTF-8, a key twice, too many lines, a missing or invalid id or port.
    /// Unknown keys are ignored, for later versions.
    /// </summary>
    public static DiscoveryPacket? Parse(ReadOnlySpan<byte> data) {
      if (data.Length < Magic.Length || data.Length > MaxBytes)
        return null;
      string text;
      try {
        text = new UTF8Encoding(false, true).GetString(data);
      } catch (ArgumentException) {
        return null;
      }
      string[] lines = text.Split('\n');
      if (lines.Length > MaxLines + 2 || lines[0].TrimEnd('\r') != Magic)
        return null;
      string? id = null, port = null, name = null;
      HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
      for (int i = 1; i < lines.Length; i++) {
        string line = lines[i].TrimEnd('\r');
        if (line.Length == 0)
          continue;
        int equals = line.IndexOf('=');
        if (equals <= 0)
          return null;
        string key = line.Substring(0, equals);
        string value = line.Substring(equals + 1);
        if (!seen.Add(key))
          return null;
        switch (key) {
          case "id": id = value; break;
          case "port": port = value; break;
          case "name": name = value; break;
        }
      }
      if (!IsValidId(id) || port == null || port.Length > 5 ||
        !int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ||
        number < 1 || number > 65535)
        return null;
      return new DiscoveryPacket(id!, number, RemoteText.Clean(name, RemoteLimits.MachineLength));
    }
  }

  /// <summary>A PC heard on the network.</summary>
  public sealed class DiscoveredPc {
    public string Id { get; init; } = "";
    public string Host { get; init; } = "";
    public int Port { get; init; }
    public string Name { get; init; } = "";
    public DateTime LastSeenUtc { get; init; }

    public string Address {
      get { return PairingLink.FormatAddress(Host, Port); }
    }
  }

  /// <summary>
  /// Finding other PCs on the LAN with a UDP broadcast. Both halves are
  /// opt-in: a PC announces itself only while remote access is on and the
  /// user allowed it to be found; a PC listens only while its PCs page is
  /// open and the user turned on finding. One small packet every 15 seconds.
  /// </summary>
  public sealed class LanDiscovery : IDisposable {

    public const int Port = 48085;
    public static readonly TimeSpan AnnounceInterval = TimeSpan.FromSeconds(15);
    /// <summary>A PC not heard for this long is no longer listed.</summary>
    public static readonly TimeSpan Freshness = TimeSpan.FromSeconds(50);
    private const int MaxFound = 32;

    private readonly object sync = new object();
    private readonly Dictionary<string, DiscoveredPc> found = new Dictionary<string, DiscoveredPc>();
    private readonly string ownId;
    private Timer? announceTimer;
    private Func<DiscoveryPacket?>? announcement;
    private UdpClient? listener;
    private bool disposed;

    /// <param name="ownId">This instance's id, so it does not find itself.</param>
    public LanDiscovery(string ownId) {
      this.ownId = ownId;
    }

    /// <summary>Raised on a worker thread when the list of found PCs changed.</summary>
    public event EventHandler? FoundChanged;

    /// <summary>
    /// Starts or stops announcing. <paramref name="packet"/> is asked before
    /// each announcement and may return null to skip one (remote access off).
    /// </summary>
    public void SetAnnouncing(Func<DiscoveryPacket?>? packet) {
      lock (sync) {
        announcement = packet;
        if (packet == null || disposed) {
          announceTimer?.Dispose();
          announceTimer = null;
        } else if (announceTimer == null) {
          announceTimer = new Timer(_ => Announce(), null, TimeSpan.FromSeconds(1), AnnounceInterval);
        }
      }
    }

    private void Announce() {
      Func<DiscoveryPacket?>? source;
      lock (sync)
        source = announcement;
      try {
        // Inside the guard: nothing may escape a timer callback.
        DiscoveryPacket? packet = source?.Invoke();
        if (packet == null)
          return;
        using (UdpClient client = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true }) {
          byte[] bytes = packet.ToBytes();
          client.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Broadcast, Port));
        }
      } catch (SocketException) {
        // No network; the next round tries again.
      } catch (ObjectDisposedException) {
      } catch (Exception) {
        // The same: the next round tries again.
      }
    }

    public bool IsListening {
      get {
        lock (sync)
          return listener != null;
      }
    }

    /// <summary>Starts listening; false when the port could not be opened.</summary>
    public bool StartListening() {
      UdpClient client;
      lock (sync) {
        if (disposed)
          return false;
        if (listener != null)
          return true;
        try {
          client = new UdpClient(AddressFamily.InterNetwork);
          client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
          client.Client.Bind(new IPEndPoint(IPAddress.Any, Port));
        } catch (SocketException) {
          return false;
        }
        listener = client;
      }
      _ = ReceiveLoop(client);
      return true;
    }

    public void StopListening() {
      UdpClient? client;
      lock (sync) {
        client = listener;
        listener = null;
        found.Clear();
      }
      client?.Dispose();
    }

    private async Task ReceiveLoop(UdpClient client) {
      while (true) {
        UdpReceiveResult result;
        try {
          result = await client.ReceiveAsync().ConfigureAwait(false);
        } catch (Exception ex) when (ex is ObjectDisposedException || ex is SocketException) {
          lock (sync)
            if (listener != client)
              return;
          if (ex is ObjectDisposedException)
            return;
          // A socket that fails every time must not spin a processor core.
          await Task.Delay(250).ConfigureAwait(false);
          continue;
        }
        try {
          if (Receive(result.Buffer, result.RemoteEndPoint, DateTime.UtcNow))
            FoundChanged?.Invoke(this, EventArgs.Empty);
        } catch (Exception) {
          // A listener that fails must not end the search for other PCs.
        }
      }
    }

    /// <summary>Takes in one datagram; true when the list changed. Public for the tests.</summary>
    public bool Receive(byte[] data, IPEndPoint from, DateTime now) {
      DiscoveryPacket? packet = DiscoveryPacket.Parse(data);
      if (packet == null || packet.Id == ownId)
        return false;
      IPAddress address = from.Address.IsIPv4MappedToIPv6 ? from.Address.MapToIPv4() : from.Address;
      if (address.AddressFamily != AddressFamily.InterNetwork)
        return false;
      lock (sync) {
        bool known = found.TryGetValue(packet.Id, out DiscoveredPc? previous);
        if (!known && found.Count >= MaxFound)
          RemoveStale(now);   // Found() prunes too, but only while the page asks
        if (!known && found.Count >= MaxFound)
          return false;
        DiscoveredPc pc = new DiscoveredPc {
          Id = packet.Id, Host = address.ToString(), Port = packet.Port, Name = packet.Name, LastSeenUtc = now
        };
        found[packet.Id] = pc;
        return !known || previous!.Host != pc.Host || previous.Port != pc.Port || previous.Name != pc.Name;
      }
    }

    private void RemoveStale(DateTime now) {
      List<string> stale = new List<string>();
      foreach (KeyValuePair<string, DiscoveredPc> pair in found)
        if (now - pair.Value.LastSeenUtc > Freshness)
          stale.Add(pair.Key);
      foreach (string id in stale)
        found.Remove(id);
    }

    /// <summary>PCs heard recently, by name.</summary>
    public List<DiscoveredPc> Found(DateTime now) {
      List<DiscoveredPc> result = new List<DiscoveredPc>();
      lock (sync) {
        List<string> stale = new List<string>();
        foreach (KeyValuePair<string, DiscoveredPc> pair in found) {
          if (now - pair.Value.LastSeenUtc > Freshness)
            stale.Add(pair.Key);
          else
            result.Add(pair.Value);
        }
        foreach (string id in stale)
          found.Remove(id);
      }
      result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
      return result;
    }

    public void Dispose() {
      lock (sync) {
        disposed = true;
        announceTimer?.Dispose();
        announceTimer = null;
        announcement = null;
      }
      StopListening();
    }
  }
}
