/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Remote;
using OpenHardwareMonitor.Utilities;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Several PCs: the PCs page (other PCs running OHM Bench, polled every
  /// five seconds while the page is open), pairing a phone or another PC
  /// with a QR code, and optional discovery on the LAN.
  ///
  /// Nothing here touches the network until the user acts: the page polls
  /// only the PCs the user added and only while it is open; this PC
  /// announces itself only when the user allowed it and remote access is
  /// on; it listens for others only while the page is open and finding is on.
  /// </summary>
  partial class MainForm {

    private const string AnnounceSetting = "multiPc.announce";
    private const string DiscoverSetting = "multiPc.discover";
    private const string InstanceSetting = "multiPc.instanceId";

    private PcsPanel? pcsPage;
    private RemotePoller? remotePoller;
    private HttpRemoteFetcher? remoteFetcher;
    private LanDiscovery? discovery;
    private List<RemotePeer> remotePeers = new List<RemotePeer>();
    private bool remoteRefreshQueued;

    /// <summary>Called at the end of InitializePages.</summary>
    private void InitializeMultiPc() {
      server.Alerts = alerts;
      if (settings.GetValue(AnnounceSetting, false))
        UpdateAnnouncing();
      FormClosed += delegate {
        remotePoller?.Dispose();
        remoteFetcher?.Dispose();
        discovery?.Dispose();
      };
      Resize += delegate { UpdatePcsActivity(); };
      VisibleChanged += delegate { UpdatePcsActivity(); };
    }

    private string InstanceId {
      get {
        string id = settings.GetValue(InstanceSetting, "");
        if (!DiscoveryPacket.IsValidId(id)) {
          id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
          settings.SetValue(InstanceSetting, id);
        }
        return id;
      }
    }

    private LanDiscovery Discovery {
      get {
        if (discovery == null) {
          discovery = new LanDiscovery(InstanceId);
          discovery.FoundChanged += delegate { QueueRemoteRefresh(); };
        }
        return discovery;
      }
    }

    // ---- the page --------------------------------------------------------------------

    private Control? VisiblePcsPage {
      get { return pcsPage != null && pcsPage.Visible ? pcsPage : null; }
    }

    private void EnsurePcsPage() {
      if (pcsPage != null)
        return;
      remotePeers = RemotePeerStore.Load(settings);
      remoteFetcher = new HttpRemoteFetcher();
      remotePoller = new RemotePoller(remoteFetcher);
      remotePoller.SetPeers(remotePeers);
      remotePoller.Changed += delegate { QueueRemoteRefresh(); };

      pcsPage = new PcsPanel {
        Dock = DockStyle.Fill,
        Theme = uiTheme,
        Visible = false
      };
      pcsPage.BackClicked += delegate { ShowPage(currentPage); };
      pcsPage.AddClicked += delegate { AddRemotePc(null, null); };
      pcsPage.PairClicked += delegate { ShowPairing(); };
      pcsPage.OpenRequested += (sender, peer) => ShellLauncher.OpenUrl(peer.DashboardUrl);
      pcsPage.RenameRequested += (sender, peer) => RenameRemotePc(peer);
      pcsPage.RemoveRequested += (sender, peer) => RemoveRemotePc(peer);
      pcsPage.CopyAddressRequested += (sender, peer) => {
        try {
          Clipboard.SetText(peer.Address);
        } catch (Exception) {
          // The clipboard can be held by another program; copying is best effort.
        }
      };
      pcsPage.AddFoundRequested += (sender, pc) => AddRemotePc(pc.Address, pc.Name);
      pcsPage.VisibleChanged += delegate { UpdatePcsActivity(); };
      // The sensor history opened from "⋯" while this page shows replaces it.
      if (historyPage != null)
        historyPage.VisibleChanged += delegate {
          if (historyPage.Visible && pcsPage.Visible)
            pcsPage.Visible = false;
        };
      SuspendLayout();
      Controls.Add(pcsPage);
      Controls.SetChildIndex(pcsPage, 0);   // below the navigation bar
      ResumeLayout(true);
    }

    /// <summary>"⋯" › PCs on your network.</summary>
    private void ShowPcs() {
      EnsurePcsPage();
      pcsPage!.BackText = currentPage < navigation.Tabs.Length ? navigation.Tabs[currentPage] : Tr("Back");
      pcsPage.Fahrenheit = unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit;
      RefreshPcsPage();
      if (!pcsPage.Visible)
        ViewTransition.Switch(CurrentView, pcsPage, true);
      pcsPage.Focus();
    }

    /// <summary>Polls and listens only while the page is on screen.</summary>
    private void UpdatePcsActivity() {
      if (remotePoller == null || pcsPage == null)
        return;
      bool active = pcsPage.Visible && Visible && WindowState != FormWindowState.Minimized;
      if (active && !remotePoller.IsRunning) {
        remotePoller.PollSoon();
        remotePoller.Start();
      } else if (!active && remotePoller.IsRunning) {
        remotePoller.Stop();
      }
      bool listen = active && settings.GetValue(DiscoverSetting, false);
      if (listen && !Discovery.IsListening) {
        if (!Discovery.StartListening())
          pcsPage.DiscoveryNote = TrF("Finding PCs is on, but the port for it ({0}) is in use by another program.",
            LanDiscovery.Port);
        else
          pcsPage.DiscoveryNote = Tr("Looking for PCs that announce themselves (Settings › Integrations › Other PCs)…");
      } else if (!listen && discovery != null && discovery.IsListening) {
        discovery.StopListening();
      }
      if (!settings.GetValue(DiscoverSetting, false))
        pcsPage.DiscoveryNote = null;
    }

    private void QueueRemoteRefresh() {
      if (remoteRefreshQueued || !IsHandleCreated)
        return;
      remoteRefreshQueued = true;
      try {
        BeginInvoke((Action)(() => {
          remoteRefreshQueued = false;
          RefreshPcsPage();
        }));
      } catch (InvalidOperationException) {
        remoteRefreshQueued = false;   // closing
      }
    }

    private void RefreshPcsPage() {
      if (pcsPage == null || remotePoller == null)
        return;
      DateTime now = DateTime.UtcNow;
      pcsPage.SetStates(remotePoller.Snapshot(), now);
      if (discovery != null && discovery.IsListening) {
        HashSet<string> added = new HashSet<string>(remotePeers.Select(p => p.Address), StringComparer.OrdinalIgnoreCase);
        List<DiscoveredPc> found = discovery.Found(now).Where(pc => !added.Contains(pc.Address)).ToList();
        pcsPage.SetFound(found);
        if (found.Count > 0)
          pcsPage.DiscoveryNote = null;
      } else {
        pcsPage.SetFound(Array.Empty<DiscoveredPc>());
      }
    }

    private void SavePeers() {
      RemotePeerStore.Save(settings, remotePeers);
      remotePoller?.SetPeers(remotePeers);
      RefreshPcsPage();
    }

    private void AddRemotePc(string? address, string? name) {
      if (remotePeers.Count >= RemotePeerStore.MaxPeers) {
        ModernMessage.Show(this, Tr("Add a PC"), TrF("The page holds up to {0} PCs. " +
          "Remove one first.", RemotePeerStore.MaxPeers), Tr("Full"), Severity.Warm);
        return;
      }
      using (AddPcDialog dialog = new AddPcDialog(uiTheme, address, name)) {
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Result == null)
          return;
        RemotePeer peer = dialog.Result;
        // The same PC again replaces the old entry (a new code, say).
        remotePeers.RemoveAll(p => string.Equals(p.Address, peer.Address, StringComparison.OrdinalIgnoreCase));
        remotePeers.Add(peer);
      }
      SavePeers();
      remotePoller?.PollSoon();
    }

    private void RenameRemotePc(RemotePeer peer) {
      string machine = remotePoller?.Snapshot().FirstOrDefault(s => s.Peer.Id == peer.Id)?.Summary?.Machine ?? "";
      using (RenamePcDialog dialog = new RenamePcDialog(uiTheme, peer.Alias, machine)) {
        if (dialog.ShowDialog(this) != DialogResult.OK)
          return;
        peer.Alias = dialog.Result;
      }
      SavePeers();
    }

    private void RemoveRemotePc(RemotePeer peer) {
      string name = peer.Alias.Length > 0 ? peer.Alias : peer.Address;
      if (!ModernMessage.Confirm(this, TrF("Remove {0}", name), Tr("Its module and stored pairing code are removed from " +
        "this PC. The other PC is not changed; add it again with its code at any time."), Tr("Remove")))
        return;
      remotePeers.RemoveAll(p => p.Id == peer.Id);
      SavePeers();
    }

    // ---- pairing -------------------------------------------------------------------

    /// <summary>The address other devices reach this PC on, or null.</summary>
    internal static string? LocalLanAddress() {
      string? fallback = null;
      try {
        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces()) {
          if (nic.OperationalStatus != OperationalStatus.Up ||
            nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
            nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
            continue;
          IPInterfaceProperties properties = nic.GetIPProperties();
          bool gateway = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
            !g.Address.Equals(IPAddress.Any));
          foreach (UnicastIPAddressInformation unicast in properties.UnicastAddresses) {
            IPAddress ip = unicast.Address;
            if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip))
              continue;
            byte[] b = ip.GetAddressBytes();
            if (b[0] == 169 && b[1] == 254)
              continue;   // link-local: no DHCP answer
            if (gateway)
              return ip.ToString();
            fallback ??= ip.ToString();
          }
        }
      } catch (NetworkInformationException) {
      }
      return fallback;
    }

    private string? PairingLinkNow() {
      if (!runWebServer.Value || !server.AllowRemoteConnections || !server.IsListening)
        return null;
      string? host = LocalLanAddress();
      return host == null ? null : server.GetUrl(host, server.ListenerPort, true);
    }

    private void ShowPairing() {
      string? link = PairingLinkNow();
      string? address = null, code = null;
      void Describe() {
        if (link != null && PairingLink.TryParse(link, null, out string host, out int port, out string token, out _)) {
          address = PairingLink.FormatAddress(host, port);
          code = PairingLink.GroupToken(token);
        }
      }
      Describe();
      using (PairingDialog dialog = new PairingDialog(uiTheme, address, code, link, () => {
        if (!runWebServer.Value)
          runWebServer.Value = true;
        if (runWebServer.Value)
          SetAllowRemoteConnections(true); // MainForm.Settings.cs: asks first
        link = PairingLinkNow();
        Describe();
        return link;
      }))
        dialog.ShowDialog(this);
      UpdateAnnouncing();
    }

    // ---- discovery ------------------------------------------------------------------

    private void UpdateAnnouncing() {
      if (!settings.GetValue(AnnounceSetting, false)) {
        discovery?.SetAnnouncing(null);
        return;
      }
      string id = InstanceId;
      // The whole network hears this: the chosen name, never the computer name.
      Discovery.SetAnnouncing(() => server.AllowRemoteConnections && server.IsListening
        ? new DiscoveryPacket(id, server.ListenerPort,
            PcDisplayName.ForAnnouncement(settings.GetValue(PcDisplayName.Setting, ""), id)) : null);
    }

    // ---- settings -------------------------------------------------------------------

    /// <summary>In Settings › Integrations › Web server.</summary>
    private void BuildPairingSettings(SettingsSection web) {
      web.AddButton("Pair a phone or PC", "A QR code and a code for your phone or another PC running OHM Bench.",
        "Pair", ShowPairing);
      web.KeywordsForLastRow("qr phone mobile pwa pairing token");
      web.AddButton("New pairing code", "Replaces the code, for example when a device you paired is lost or was " +
        "lent out. Everything paired with the old code loses access.", "Renew", RenewPairingCode);
      web.KeywordsForLastRow("token reset revoke pairing code");
    }

    private void RenewPairingCode() {
      if (!ModernMessage.Confirm(this, Tr("New pairing code"),
        Tr("Phones, browsers and PCs paired with the current code lose access at once. Pair the ones you " +
        "still use again with the new code."), Tr("Renew")))
        return;
      server.RenewAccessToken();
      Hardware.Maintenance.ApplicationLog.Info("Web server: a new pairing code was made; the previous one no longer works.");
      ModernMessage.Show(this, Tr("New pairing code"), Tr("The old code no longer works. Pair your devices again."),
        Tr("Renewed"), Severity.Normal);
    }

    /// <summary>Settings › Integrations › Other PCs.</summary>
    private void BuildMultiPcSettings(SettingsPanel page) {
      SettingsSection section = page.AddSection("Other PCs",
        "Watch other PCs running OHM Bench on your network: ⋯ › PCs on your network. Each is added with its address and pairing " +
        "code; nothing is shared until you pair.");
      section.AddButton("PCs on your network", null, "Open", ShowPcs);
      section.KeywordsForLastRow("multi pc remote lan network computers");
      ModernTextField nameField = new ModernTextField {
        LogicalWidth = 180,
        Text = PcDisplayName.Clean(settings.GetValue(PcDisplayName.Setting, "")),
        PlaceholderSource = () => PcDisplayName.Generic(InstanceId)
      };
      nameField.TextChanged += delegate {
        string chosen = PcDisplayName.Clean(nameField.Text);
        if (chosen.Length == 0)
          settings.Remove(PcDisplayName.Setting);
        else
          settings.SetValue(PcDisplayName.Setting, chosen);
      };
      section.AddEditor("Name for other devices",
        TrF("How this PC is listed when other PCs find it, and on paired phones and PCs. Empty: found PCs see " +
        "\"{0}\" with a code, paired devices see the computer name.", PcDisplayName.GenericName), nameField);
      section.KeywordsForLastRow("alias display name computer name");
      section.AddToggle("Let other PCs find this one",
        "While connections from other devices are allowed, announces the name above (never the computer " +
        "name) and the web server port on the local network every 15 seconds. Never the pairing code.",
        () => settings.GetValue(AnnounceSetting, false), value => {
          settings.SetValue(AnnounceSetting, value);
          UpdateAnnouncing();
        });
      section.KeywordsForLastRow("discovery broadcast announce");
      section.AddToggle("Find PCs on this network",
        "While the PCs page is open, lists PCs that announce themselves. Windows may ask to let OHM Bench " +
        "through the firewall.",
        () => settings.GetValue(DiscoverSetting, false), value => {
          settings.SetValue(DiscoverSetting, value);
          UpdatePcsActivity();
          RefreshPcsPage();
        });
      section.KeywordsForLastRow("discovery find scan");
    }

    /// <summary>Esc or Alt+Left on the PCs page goes back.</summary>
    private bool ProcessPcsKey(Keys keyData) {
      if (VisiblePcsPage == null)
        return false;
      if (keyData == Keys.Escape || keyData == (Keys.Alt | Keys.Left)) {
        ShowPage(currentPage);
        return true;
      }
      return false;
    }
  }
}
