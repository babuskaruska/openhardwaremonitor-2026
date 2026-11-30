/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Net;
using OpenHardwareMonitor.Hardware.Alerts;
using OpenHardwareMonitor.Hardware.Energy;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Remote;

namespace OpenHardwareMonitor.Utilities {

  /// <summary>
  /// GET /api/v1/summary: what a PC card on another PC and the phone
  /// dashboard show at a glance (processor and graphics temperature and
  /// load, power, energy today and its cost, cooling verdicts, recent
  /// alerts). Small, so several PCs can poll it every few seconds.
  /// </summary>
  public partial class HttpServer {

    /// <summary>Recent alerts for the summary; null leaves them out. Set by the application.</summary>
    public AlertEngine? Alerts { get; set; }

    private sealed class ChipPair {
      public RemoteChip? Cpu;
      public RemoteChip? Gpu;
    }

    private static bool IsShellFile(HttpListenerRequest request) {
      return WebAssets.IsShellFile(Uri.UnescapeDataString(request.Url?.AbsolutePath ?? "/").TrimStart('/'));
    }

    private void SendSummary(HttpListenerResponse response, bool headOnly) {
      // Only the two sensor readings need the UI thread; the reports are copies.
      ChipPair? chips = OnUiThread(() => {
        (RemoteChip? cpu, RemoteChip? gpu) = RemoteSummaryBuilder.PickChips(computer.Hardware);
        return new ChipPair { Cpu = cpu, Gpu = gpu };
      }, SnapshotTimeout);
      if (chips == null) {
        SendText(response, 503, "Sensor data is temporarily unavailable.", headOnly);
        return;
      }

      byte[] body;
      try {
        EnergyService? energy = Energy;
        EnergyReport? energyReport = energy != null && energy.Enabled ? EnergyReportOrNull() : null;
        CoolingReport? cooling = CoolingHealth?.LatestReport;
        IReadOnlyList<AlertRecord>? alerts = Alerts?.GetRecentAlerts();
        // The name the user chose for this PC, else the computer name; only
        // devices with the pairing code see it (as in data.json).
        string machine = PcDisplayName.ForSummary(settings.GetValue(PcDisplayName.Setting, ""), Environment.MachineName);
        RemoteSummary summary = RemoteSummaryBuilder.Build(machine, GetVersion(),
          DateTimeOffset.Now, chips.Cpu, chips.Gpu, energyReport, cooling, alerts);
        body = RemoteSummaryFormat.ToUtf8Bytes(summary);
      } catch (Exception) {
        SendText(response, 500, "The summary could not be generated.", headOnly);
        return;
      }
      response.AddHeader("Cache-Control", "no-store");
      Send(response, 200, "application/json; charset=utf-8", body, headOnly);
    }
  }
}
