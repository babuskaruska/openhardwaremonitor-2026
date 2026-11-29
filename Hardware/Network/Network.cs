/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace OpenHardwareMonitor.Hardware.Network {

  /// <summary>
  /// A network adapter: throughput both ways, data moved and link
  /// utilization. Ported from LibreHardwareMonitor's Network; reads the
  /// interface counters through GetIfEntry2 into a reused buffer, so an
  /// update allocates nothing.
  /// </summary>
  internal sealed class Network : Hardware {

    private const float BytesPerMB = 1024f * 1024f;
    private const float BytesPerGB = 1024f * 1024f * 1024f;

    private readonly ulong luid;
    private readonly string description;
    private readonly int interfaceType;
    private readonly Sensor utilization;
    private readonly Sensor dataUploaded;
    private readonly Sensor dataDownloaded;
    private readonly Sensor uploadSpeed;
    private readonly Sensor downloadSpeed;
    private IntPtr row;
    private ulong lastSent;
    private ulong lastReceived;
    private long lastTimestamp;
    private bool primed;
    private ulong linkSpeed;

    public Network(NetworkInterfaceRow.Info info, ISettings settings)
      : base(string.IsNullOrEmpty(info.Alias) ? info.Description : info.Alias,
          new Identifier("nic", info.Guid.ToString("D", CultureInfo.InvariantCulture)),
          settings)
    {
      luid = info.Luid;
      description = info.Description;
      interfaceType = info.Type;
      linkSpeed = info.LinkSpeed;

      utilization = new Sensor("Network Utilization", 1, SensorType.Load, this, settings);
      dataUploaded = new Sensor("Data Uploaded", 2, SensorType.Data, this, settings);
      dataDownloaded = new Sensor("Data Downloaded", 3, SensorType.Data, this, settings);
      uploadSpeed = new Sensor("Upload Speed", 7, SensorType.Throughput, this, settings);
      downloadSpeed = new Sensor("Download Speed", 8, SensorType.Throughput, this, settings);
      const string rate = "Computed: the change of Windows' byte counter since the last reading.";
      uploadSpeed.SetSource(SensorSource.Computed, rate);
      downloadSpeed.SetSource(SensorSource.Computed, rate);
      utilization.SetSource(SensorSource.Computed,
        "Computed: upload and download together as a share of the link speed Windows reports.");
      ActivateSensor(uploadSpeed);
      ActivateSensor(downloadSpeed);
      ActivateSensor(dataUploaded);
      ActivateSensor(dataDownloaded);
      ActivateSensor(utilization);

      row = Marshal.AllocHGlobal(NetworkInterfaceRow.RowSize);
      for (int i = 0; i < NetworkInterfaceRow.RowSize; i += 8)
        Marshal.WriteInt64(row, i, 0);
    }

    public override HardwareType HardwareType {
      get { return HardwareType.Network; }
    }

    /// <summary>The adapter's description, for example its chip.</summary>
    public string Description {
      get { return description; }
    }

    /// <summary>True for a Wi-Fi adapter.</summary>
    public bool IsWireless {
      get { return interfaceType == NetworkInterfaceRow.IfTypeWireless; }
    }

    /// <summary>The link speed in bits per second, 0 when unknown.</summary>
    public ulong LinkSpeed {
      get { return linkSpeed; }
    }

    public override void Update() {
      if (row == IntPtr.Zero)
        return;

      // GetIfEntry2 looks the interface up by its LUID when one is set.
      Marshal.WriteInt64(row, NetworkInterfaceRow.InterfaceLuid, (long)luid);
      Marshal.WriteInt32(row, NetworkInterfaceRow.InterfaceIndex, 0);
      if (NetworkInterfaceRow.GetIfEntry2(row) != 0) {
        // The adapter was removed or disabled.
        primed = false;
        uploadSpeed.Value = null;
        downloadSpeed.Value = null;
        utilization.Value = null;
        return;
      }

      long timestamp = Stopwatch.GetTimestamp();
      ulong sent = (ulong)Marshal.ReadInt64(row, NetworkInterfaceRow.OutOctets);
      ulong received = (ulong)Marshal.ReadInt64(row, NetworkInterfaceRow.InOctets);
      linkSpeed = Math.Max(
        (ulong)Marshal.ReadInt64(row, NetworkInterfaceRow.TransmitLinkSpeed),
        (ulong)Marshal.ReadInt64(row, NetworkInterfaceRow.ReceiveLinkSpeed));

      dataUploaded.Value = sent / BytesPerGB;
      dataDownloaded.Value = received / BytesPerGB;

      if (primed) {
        double seconds = (timestamp - lastTimestamp) / (double)Stopwatch.Frequency;
        // The counters restart from zero when the adapter is reset, for
        // example after sleep; count from zero then.
        ulong up = sent >= lastSent ? sent - lastSent : sent;
        ulong down = received >= lastReceived ? received - lastReceived : received;
        if (seconds > 0) {
          uploadSpeed.Value = (float)(up / seconds / BytesPerMB);
          downloadSpeed.Value = (float)(down / seconds / BytesPerMB);
          utilization.Value = NetworkInterfaceRow.Utilization(up + down, seconds,
            linkSpeed);
        }
      } else {
        uploadSpeed.Value = 0;
        downloadSpeed.Value = 0;
        utilization.Value = 0;
      }

      lastSent = sent;
      lastReceived = received;
      lastTimestamp = timestamp;
      primed = true;
    }

    public override string GetReport() {
      StringBuilder r = new StringBuilder();
      r.AppendLine("Network Adapter");
      r.AppendLine();
      r.AppendFormat(CultureInfo.InvariantCulture, "Name: {0}{1}", name, Environment.NewLine);
      r.AppendFormat(CultureInfo.InvariantCulture, "Description: {0}{1}", description,
        Environment.NewLine);
      r.AppendFormat(CultureInfo.InvariantCulture, "Interface Type: {0}{1}", interfaceType,
        Environment.NewLine);
      r.AppendFormat(CultureInfo.InvariantCulture, "Link Speed: {0} Mbit/s{1}",
        linkSpeed / 1000000, Environment.NewLine);
      r.AppendLine();
      return r.ToString();
    }

    public override void Close() {
      IntPtr p = row;
      row = IntPtr.Zero;
      if (p != IntPtr.Zero)
        Marshal.FreeHGlobal(p);
      base.Close();
    }
  }
}
