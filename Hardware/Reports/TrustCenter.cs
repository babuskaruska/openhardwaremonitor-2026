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
      list.Add(new TrustLine(Tr("Access now"), s.Tier == AccessTier.Deep, s.Tier == AccessTier.Deep ? Tr("Full") : Tr("Basic"),
        s.Tier == AccessTier.Deep
          ? TrF("Reads processor, motherboard and memory sensors through {0}, plus everything in Basic.", s.Backend.Length > 0 ? s.Backend : "PawnIO")
          : Tr("Reads graphics cards, drives, batteries, USB devices and Windows counters. Processor, motherboard and memory " +
            "sensors need the PawnIO driver and administrator rights.")));
      PawnIoSetupStatus? p = s.PawnIo;
      if (p != null) {
        string signature = "";
        if (s.DriverSignature.HasValue) {
          (bool signed, bool valid, string? signer) = s.DriverSignature.Value;
          signature = " " + (!signed ? Tr("Its signature is checked by Windows through the driver store.")
            : valid ? TrF("Signed by {0}; Windows accepts the signature.", signer ?? Tr("its publisher"))
            : TrF("Signed by {0}, but the signature could not be confirmed.", signer ?? Tr("its publisher")));
        }
        list.Add(new TrustLine(Tr("PawnIO driver"), p.DriverInstalled, p.DriverInstalled ? Tr("Installed") : Tr("Not installed"),
          p.DriverInstalled
            ? TrF("Version {0}. An open-source driver by its own authors; OHM Bench " +
              "ships no driver of its own and only runs PawnIO's signed modules.", p.DriverVersion ?? Tr("unknown")) + signature
            : Tr("Not installed: no driver is used. Settings › Hardware access can set it up when you want full access.")));
      }
      list.Add(new TrustLine(Tr("Administrator rights"), s.Elevated, s.Elevated ? Tr("Yes") : Tr("No"),
        s.Elevated ? Tr("Running as administrator, which PawnIO and fan control need.")
          : Tr("Running with normal rights. Nothing here can change system settings.")));
      list.Add(new TrustLine(Tr("Game lab"), false, Tr("Graphics events"),
        Tr("While a full-screen program is in front, reads Windows' present events (which programs draw frames, and " +
        "when) to measure the frame rate, the method PresentMon uses; nothing is injected into games. Only the game's " +
        "file name, its name and the figures are kept, in game-sessions.json. Off under Settings › Game lab.")));
      return list;
    }

    public static List<TrustLine> HardwareWrites(TrustState s) {
      List<TrustLine> list = new List<TrustLine>();
      list.Add(new TrustLine(Tr("Fan speeds"), s.FanControlOn && s.FansControlled > 0, s.FanControlOn ? Tr("Allowed") : Tr("Off"),
        !s.FanControlOn ? Tr("OHM Bench does not change any fan. Turn fan control on under Settings › Fans.")
          : s.FansControlled == 0 ? Tr("Every fan is on automatic, as the board or graphics card set it.")
          : TrN(s.FansControlled,
            "{0} fan follows your curve or fixed speed. The rest stay automatic; closing the program returns them to automatic.",
            "{0} fans follow your curve or fixed speed. The rest stay automatic; closing the program returns them to automatic.")));
      list.Add(new TrustLine(Tr("RGB lighting"), s.LightingOn, s.LightingOn ? Tr("On") : Tr("Off"),
        s.LightingOn ? Tr("Sets the colours you chose, through OpenRGB or Windows Dynamic Lighting.")
          : Tr("No lighting is changed.")));
      list.Add(new TrustLine(Tr("Everything else"), false, Tr("Read only"),
        Tr("Sensors, drives, memory and firmware are only read. No settings, clocks, voltages or BIOS values are written.")));
      return list;
    }

    public static List<TrustLine> Network(TrustState s) {
      List<TrustLine> list = new List<TrustLine>();
      string last = s.LastUpdateCheck.HasValue
        ? " " + TrF("Last check {0}.", s.LastUpdateCheck.Value.ToLocalTime().ToString(Tr("d MMM yyyy, HH:mm"), C)) : "";
      list.Add(new TrustLine(Tr("Update check"), s.UpdateChecksOn, s.UpdateChecksOn ? Tr("On, daily") : Tr("Off"),
        TrF("Asks GitHub (api.github.com) for the newest release of {0}; sends nothing but the version in the request.", UpdateChecker.Repository) +
        (s.AutoInstallOn ? " " + Tr("Installs updates by itself.") : "") + last));
      list.Add(new TrustLine(Tr("Exchange electricity prices"), s.SpotPricesOn, s.SpotPricesOn ? Tr("On") : Tr("Off"),
        s.SpotPricesOn ? TrF("Downloads hourly prices for {0} from a public price service (Elering or Energy-Charts).", s.SpotArea ?? Tr("your area"))
          : Tr("Only when the electricity price is set to the exchange price.")));
      string port = s.WebServerPort.ToString(C);
      list.Add(new TrustLine(Tr("Web server"), s.WebServerOn, !s.WebServerOn ? Tr("Off") : s.WebServerRemote ? Tr("On, network") : Tr("On, this PC only"),
        !s.WebServerOn ? Tr("A dashboard and API for browsers and tools, when you turn it on.")
          : s.WebServerRemote ? TrF("Other devices can read your sensors on port {0}. They need the link with the access token.", port)
          : TrF("Only this PC can read your sensors on port {0}.", port)));
      list.Add(new TrustLine("Prometheus", s.WebServerOn && s.PrometheusOn, s.WebServerOn && s.PrometheusOn ? Tr("On") : Tr("Off"),
        Tr("Sensor values for Prometheus on the web server's /metrics address.")));
      list.Add(new TrustLine(Tr("MQTT and Home Assistant"), s.MqttOn, s.MqttOn ? Tr("On") : Tr("Off"),
        s.MqttOn ? Tr("Sends sensor values to the MQTT broker you set.") : Tr("Sends sensor values to an MQTT broker, when you turn it on.")));
      bool phone = s.PhoneNotifications.Length > 0;
      list.Add(new TrustLine(Tr("Phone notifications"), phone, phone ? Tr("On") : Tr("Off"),
        phone ? TrF("Sends alerts you chose to {0}. Messages name the alert and the reading, never " +
          "your user name; the computer's name only if you allowed it.", s.PhoneNotifications) + (s.PhoneLastResult != null ? " " + s.PhoneLastResult : "")
          : Tr("Sends alerts to ntfy, Discord, Home Assistant or a webhook, when you set one up.")));
      list.Add(new TrustLine(Tr("Grid CO₂ intensity"), s.Co2HourlyOn, s.Co2HourlyOn ? Tr("On") : Tr("Off"),
        s.Co2HourlyOn ? TrF("Downloads the hourly carbon intensity of the grid for {0} from Energy-Charts (api.energy-charts.info) " +
          "about once an hour; only the country is sent.", string.IsNullOrEmpty(s.Co2Country) ? Tr("your country") : s.Co2Country)
          : Tr("The CO₂ estimate uses a built-in yearly average, with no network, unless you choose hourly values.")));
      list.Add(new TrustLine("OpenRGB", s.OpenRgbOn, s.OpenRgbOn ? Tr("On, this PC") : Tr("Off"),
        Tr("Talks to the OpenRGB program on this PC (localhost) to set lighting.")));
      list.Add(new TrustLine(Tr("PawnIO module download"), false, Tr("Only when you ask"),
        Tr("Setting up full access downloads PawnIO's signed modules from GitHub (namazso/PawnIO.Modules), only after you agree.")));
      list.Add(new TrustLine(Tr("Nothing else"), false, "",
        Tr("No telemetry, no accounts, no analytics. Report a problem and Export for AI write files; they only leave the PC if you send them.")));
      return list;
    }

    public static string UpdateVerification() {
      return TrF("Updates are signed and checked against the OHM Bench key. They come only from the releases at " +
        "{0}. Before an update is installed, the signature of the release's SHA256SUMS.txt is checked " +
        "and the download's SHA-256 checksum is compared with it; an unsigned or mismatching update is refused, and " +
        "the previous version comes back if the new one does not start.", ReleasesSource);
    }

    public static string CodeSigning((bool Signed, bool Valid, string? Signer) signature) {
      if (signature.Signed && signature.Valid)
        return TrF("This copy is signed by {0}.", signature.Signer ?? Tr("its publisher"));
      if (signature.Signed)
        return TrF("This copy carries a signature by {0} that Windows does not accept.", signature.Signer ?? Tr("an unknown publisher"));
      return Tr("Not code-signed yet: Windows may warn when it starts. Signing is planned (see the roadmap). Until then, " +
        "compare the SHA-256 below with SHA256SUMS.txt on the release page.");
    }

    /// <summary>What a file or folder of the data folder holds, in words.</summary>
    public static string Describe(string name) {
      string n = name.ToLowerInvariant();
      switch (n) {
        case "openhardwaremonitor.config": return Tr("Settings, fan curves, alert rules and lighting profiles");
        case "cooling-history.json": return Tr("Cooling health: what was learned about your temperatures");
        case "energy-history.json": return Tr("Energy use per hour, day and month");
        case "energy-prices.json": return Tr("Downloaded electricity prices");
        case "drive-wear.json": return Tr("Drive wear: daily writes and health counters");
        case "network-usage.json": return Tr("Network data used per day");
        case "throttle-log.json": return Tr("Throttling log");
        case "game-sessions.json": return Tr("Game sessions: frame rate, temperatures, power and cost");
        case "benchmarks.json": return Tr("Benchmark and storage speed results");
        case "stress-history.json": return Tr("Stability test history");
        case "app.log":
        case "app.1.log": return Tr("Application log (start, errors, what changed)");
        case "sensors.history": return Tr("Sensor history of the last 24 hours");
        case "timeline.json": return Tr("Timeline: hardware changes, tests and problems over time");
        case "history": return Tr("Long sensor history: chosen sensors for up to a year");
        case "certificates": return Tr("Stability certificates");
        case "reports": return Tr("PC health reports");
        case "backups": return Tr("Safety copies made before a restore");
        case "crashes": return Tr("Crash reports");
        case "logs": return Tr("Application log and sensor logs (CSV)");
        case "pawniomodules": return Tr("PawnIO modules you downloaded");
        case "restore-pending": return Tr("A restore that runs at the next start");
        case "pc-changes.json": return Tr("BIOS and graphics driver versions seen, to compare before and after an update");
        case "maintenance.json": return Tr("Maintenance log: what you noted and the readings before and after");
        case "energy-co2.json": return Tr("Downloaded carbon intensity of your electricity");
        case "fans-under-control.txt": return Tr("Which fans OHM Bench is controlling, so they can be handed back after a crash");
        case "session-running.txt": return Tr("Marks a running session, to notice a start that did not finish");
        case "session-problems.txt": return Tr("When a session ended badly, to start in safe mode after repeated crashes");
        case "panels": return Tr("Sensor panel layouts and their pictures");
      }
      if (n.EndsWith(".bak", StringComparison.Ordinal))
        return TrF("Previous copy of {0}", Path.GetFileNameWithoutExtension(name));
      if (n.EndsWith(".tmp", StringComparison.Ordinal) || n.EndsWith(".partial", StringComparison.Ordinal))
        return Tr("Unfinished write");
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
