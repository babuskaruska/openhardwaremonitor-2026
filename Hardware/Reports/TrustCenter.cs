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
using OpenHardwareMonitor.Hardware.LowLevel;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>The application's state as the Trust Center explains it. Filled by the application.</summary>
  public sealed class TrustState {
    public AccessTier Tier { get; init; }
    public string Backend { get; init; } = "";
    public bool Elevated { get; init; }
    public PawnIoSetupStatus? PawnIo { get; init; }
    /// <summary>The PawnIO driver file's signature, when it was checked.</summary>
    public (bool Signed, bool Valid, string? Signer)? DriverSignature { get; init; }

    public bool FanControlOn { get; init; }
    /// <summary>Fans the application drives right now (a curve or a fixed speed).</summary>
    public int FansControlled { get; init; }
    public bool LightingOn { get; init; }

    public bool UpdateChecksOn { get; init; }
    public bool AutoInstallOn { get; init; }
    public DateTimeOffset? LastUpdateCheck { get; init; }
    public bool SpotPricesOn { get; init; }
    public string? SpotArea { get; init; }
    public bool WebServerOn { get; init; }
    public bool WebServerRemote { get; init; }
    public int WebServerPort { get; init; }
    public bool PrometheusOn { get; init; }
    public bool MqttOn { get; init; }
    public bool OpenRgbOn { get; init; }
    /// <summary>The phone notification channels that are on, with their hosts: "ntfy (ntfy.sh), Discord (discord.com)"; empty when none.</summary>
    public string PhoneNotifications { get; init; } = "";
    /// <summary>The last delivery, such as "Delivered to ntfy.sh at 14:02"; null when nothing was sent yet.</summary>
    public string? PhoneLastResult { get; init; }
    /// <summary>Hourly grid CO₂ intensity downloads (Energy-Charts) are on.</summary>
    public bool Co2HourlyOn { get; init; }
    public string? Co2Country { get; init; }
  }

  /// <summary>One line of the Trust Center: what, whether it is on, and in plain words what it means.</summary>
  public sealed class TrustLine {
    public TrustLine(string title, bool active, string state, string detail) {
      Title = title;
      Active = active;
      State = state;
      Detail = detail;
    }

    public string Title { get; }
    public bool Active { get; }
    /// <summary>"On", "Off", "Installed"...</summary>
    public string State { get; }
    public string Detail { get; }
  }

  /// <summary>A file the application keeps, with what it holds.</summary>
  public sealed class StoredFile {
    public string Name { get; init; } = "";
    public string What { get; init; } = "";
    public long Size { get; init; }
    public int Count { get; init; } = 1;
  }

  /// <summary>
  /// The words of the Trust Center: what the application can read, what it
  /// changes on the hardware, what it stores and everything that can use the
  /// network. Pure: the application passes its state in.
  /// </summary>
  public static class TrustCenter {

    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    public const string ReleasesSource = "github.com/" + UpdateChecker.Repository;

    public static List<TrustLine> Access(TrustState s) {
      List<TrustLine> list = new List<TrustLine>();
      list.Add(new TrustLine("Access now", s.Tier == AccessTier.Deep, s.Tier == AccessTier.Deep ? "Full" : "Basic",
        s.Tier == AccessTier.Deep
          ? "Reads processor, motherboard and memory sensors through " + (s.Backend.Length > 0 ? s.Backend : "PawnIO") + ", plus everything in Basic."
          : "Reads graphics cards, drives, batteries, USB devices and Windows counters. Processor, motherboard and memory " +
            "sensors need the PawnIO driver and administrator rights."));
      PawnIoSetupStatus? p = s.PawnIo;
      if (p != null) {
        string signature = "";
        if (s.DriverSignature.HasValue) {
          (bool signed, bool valid, string? signer) = s.DriverSignature.Value;
          signature = !signed ? " Its signature is checked by Windows through the driver store."
            : valid ? " Signed by " + (signer ?? "its publisher") + "; Windows accepts the signature."
            : " Signed by " + (signer ?? "its publisher") + ", but the signature could not be confirmed.";
        }
        list.Add(new TrustLine("PawnIO driver", p.DriverInstalled, p.DriverInstalled ? "Installed" : "Not installed",
          p.DriverInstalled
            ? "Version " + (p.DriverVersion ?? "unknown") + ". An open-source driver by its own authors; OHM Bench " +
              "ships no driver of its own and only runs PawnIO's signed modules." + signature
            : "Not installed: no driver is used. Settings › Hardware access can set it up when you want full access."));
      }
      list.Add(new TrustLine("Administrator rights", s.Elevated, s.Elevated ? "Yes" : "No",
        s.Elevated ? "Running as administrator, which PawnIO and fan control need."
          : "Running with normal rights. Nothing here can change system settings."));
      list.Add(new TrustLine("Game lab", false, "Graphics events",
        "While a full-screen program is in front, reads Windows' present events (which programs draw frames, and " +
        "when) to measure the frame rate, the method PresentMon uses; nothing is injected into games. Only the game's " +
        "file name, its name and the figures are kept, in game-sessions.json. Off under Settings › Game lab."));
      return list;
    }

    public static List<TrustLine> HardwareWrites(TrustState s) {
      List<TrustLine> list = new List<TrustLine>();
      list.Add(new TrustLine("Fan speeds", s.FanControlOn && s.FansControlled > 0, s.FanControlOn ? "Allowed" : "Off",
        !s.FanControlOn ? "OHM Bench does not change any fan. Turn fan control on under Settings › Fans."
          : s.FansControlled == 0 ? "Every fan is on automatic, as the board or graphics card set it."
          : s.FansControlled.ToString(C) + (s.FansControlled == 1 ? " fan follows" : " fans follow") +
            " your curve or fixed speed. The rest stay automatic; closing the program returns them to automatic."));
      list.Add(new TrustLine("RGB lighting", s.LightingOn, s.LightingOn ? "On" : "Off",
        s.LightingOn ? "Sets the colours you chose, through OpenRGB or Windows Dynamic Lighting."
          : "No lighting is changed."));
      list.Add(new TrustLine("Everything else", false, "Read only",
        "Sensors, drives, memory and firmware are only read. No settings, clocks, voltages or BIOS values are written."));
      return list;
    }

    public static List<TrustLine> Network(TrustState s) {
      List<TrustLine> list = new List<TrustLine>();
      string last = s.LastUpdateCheck.HasValue
        ? " Last check " + s.LastUpdateCheck.Value.ToLocalTime().ToString("d MMM yyyy, HH:mm", C) + "." : "";
      list.Add(new TrustLine("Update check", s.UpdateChecksOn, s.UpdateChecksOn ? "On, daily" : "Off",
        "Asks GitHub (api.github.com) for the newest release of " + UpdateChecker.Repository +
        "; sends nothing but the version in the request." + (s.AutoInstallOn ? " Installs updates by itself." : "") + last));
      list.Add(new TrustLine("Exchange electricity prices", s.SpotPricesOn, s.SpotPricesOn ? "On" : "Off",
        s.SpotPricesOn ? "Downloads hourly prices for " + (s.SpotArea ?? "your area") + " from a public price service (Elering or Energy-Charts)."
          : "Only when the electricity price is set to the exchange price."));
      list.Add(new TrustLine("Web server", s.WebServerOn, !s.WebServerOn ? "Off" : s.WebServerRemote ? "On, network" : "On, this PC only",
        !s.WebServerOn ? "A dashboard and API for browsers and tools, when you turn it on."
          : (s.WebServerRemote ? "Other devices can read your sensors on port " : "Only this PC can read your sensors on port ") +
            s.WebServerPort.ToString(C) + "." + (s.WebServerRemote ? " They need the link with the access token." : "")));
      list.Add(new TrustLine("Prometheus", s.WebServerOn && s.PrometheusOn, s.WebServerOn && s.PrometheusOn ? "On" : "Off",
        "Sensor values for Prometheus on the web server's /metrics address."));
      list.Add(new TrustLine("MQTT and Home Assistant", s.MqttOn, s.MqttOn ? "On" : "Off",
        s.MqttOn ? "Sends sensor values to the MQTT broker you set." : "Sends sensor values to an MQTT broker, when you turn it on."));
      bool phone = s.PhoneNotifications.Length > 0;
      list.Add(new TrustLine("Phone notifications", phone, phone ? "On" : "Off",
        phone ? "Sends alerts you chose to " + s.PhoneNotifications + ". Messages name the alert and the reading, never " +
          "your user name; the computer's name only if you allowed it." + (s.PhoneLastResult != null ? " " + s.PhoneLastResult : "")
          : "Sends alerts to ntfy, Discord, Home Assistant or a webhook, when you set one up."));
      list.Add(new TrustLine("Grid CO₂ intensity", s.Co2HourlyOn, s.Co2HourlyOn ? "On" : "Off",
        s.Co2HourlyOn ? "Downloads the hourly carbon intensity of the grid for " + (string.IsNullOrEmpty(s.Co2Country) ? "your country" : s.Co2Country) +
          " from Energy-Charts (api.energy-charts.info) about once an hour; only the country is sent."
          : "The CO₂ estimate uses a built-in yearly average, with no network, unless you choose hourly values."));
      list.Add(new TrustLine("OpenRGB", s.OpenRgbOn, s.OpenRgbOn ? "On, this PC" : "Off",
        "Talks to the OpenRGB program on this PC (localhost) to set lighting."));
      list.Add(new TrustLine("PawnIO module download", false, "Only when you ask",
        "Setting up full access downloads PawnIO's signed modules from GitHub (namazso/PawnIO.Modules), only after you agree."));
      list.Add(new TrustLine("Nothing else", false, "",
        "No telemetry, no accounts, no analytics. Report a problem and Export for AI write files; they only leave the PC if you send them."));
      return list;
    }

    public static string UpdateVerification() {
      return "Updates are signed and checked against the OHM Bench key. They come only from the releases at " +
        ReleasesSource + ". Before an update is installed, the signature of the release's SHA256SUMS.txt is checked " +
        "and the download's SHA-256 checksum is compared with it; an unsigned or mismatching update is refused, and " +
        "the previous version comes back if the new one does not start.";
    }

    public static string CodeSigning((bool Signed, bool Valid, string? Signer) signature) {
      if (signature.Signed && signature.Valid)
        return "This copy is signed by " + (signature.Signer ?? "its publisher") + ".";
      if (signature.Signed)
        return "This copy carries a signature by " + (signature.Signer ?? "an unknown publisher") + " that Windows does not accept.";
      return "Not code-signed yet: Windows may warn when it starts. Signing is planned (see the roadmap). Until then, " +
        "compare the SHA-256 below with SHA256SUMS.txt on the release page.";
    }

    /// <summary>What a file or folder of the data folder holds, in words.</summary>
    public static string Describe(string name) {
      string n = name.ToLowerInvariant();
      switch (n) {
        case "openhardwaremonitor.config": return "Settings, fan curves, alert rules and lighting profiles";
        case "cooling-history.json": return "Cooling health: what was learned about your temperatures";
        case "energy-history.json": return "Energy use per hour, day and month";
        case "energy-prices.json": return "Downloaded electricity prices";
        case "drive-wear.json": return "Drive wear: daily writes and health counters";
        case "network-usage.json": return "Network data used per day";
        case "throttle-log.json": return "Throttling log";
        case "game-sessions.json": return "Game sessions: frame rate, temperatures, power and cost";
        case "benchmarks.json": return "Benchmark and storage speed results";
        case "stress-history.json": return "Stability test history";
        case "app.log":
        case "app.1.log": return "Application log (start, errors, what changed)";
        case "sensors.history": return "Sensor history of the last 24 hours";
        case "timeline.json": return "Timeline: hardware changes, tests and problems over time";
        case "history": return "Long sensor history: chosen sensors for up to a year";
        case "certificates": return "Stability certificates";
        case "reports": return "PC health reports";
        case "backups": return "Safety copies made before a restore";
        case "crashes": return "Crash reports";
        case "logs": return "Application log and sensor logs (CSV)";
        case "pawniomodules": return "PawnIO modules you downloaded";
        case "restore-pending": return "A restore that runs at the next start";
      }
      if (n.EndsWith(".bak", StringComparison.Ordinal))
        return "Previous copy of " + Path.GetFileNameWithoutExtension(name);
      if (n.EndsWith(".tmp", StringComparison.Ordinal) || n.EndsWith(".partial", StringComparison.Ordinal))
        return "Unfinished write";
      return "";
    }

    /// <summary>
    /// The files and folders in the data folder, each with what it holds and
    /// its size (folders summed). Largest first. Never throws.
    /// </summary>
    public static List<StoredFile> StoredFiles(string folder) {
      List<StoredFile> list = new List<StoredFile>();
      try {
        if (!Directory.Exists(folder))
          return list;
        foreach (string file in Directory.GetFiles(folder)) {
          try {
            list.Add(new StoredFile { Name = Path.GetFileName(file), What = Describe(Path.GetFileName(file)), Size = new FileInfo(file).Length });
          } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
          }
        }
        foreach (string sub in Directory.GetDirectories(folder)) {
          long size = 0;
          int count = 0;
          try {
            foreach (string file in Directory.EnumerateFiles(sub, "*", SearchOption.AllDirectories)) {
              try {
                size += new FileInfo(file).Length;
                count++;
              } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
              }
            }
          } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
          }
          string name = Path.GetFileName(sub);
          list.Add(new StoredFile { Name = name + "\\", What = Describe(name), Size = size, Count = count });
        }
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
      list.Sort((a, b) => b.Size.CompareTo(a.Size));
      return list;
    }
  }
}
