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
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>The sheets of Settings › Data and backup › Back up and Restore.</summary>
  internal static class BackupSheets {

    /// <summary>What a file of the data folder holds, in words.</summary>
    public static string Describe(string name) {
      switch (name.ToLowerInvariant()) {
        case "openhardwaremonitor.config": return "Settings";
        case "cooling-history.json": return "Cooling health";
        case "energy-history.json": return "Energy history";
        case "energy-prices.json": return "Electricity prices";
        case "drive-wear.json": return "Drive wear";
        case "network-usage.json": return "Network data usage";
        case "throttle-log.json": return "Throttling log";
        case "game-sessions.json": return "Game sessions";
        case "benchmarks.json": return "Benchmark results";
        case "stress-history.json": return "Stability test history";
        case "timeline.json": return "Timeline";
        case "pc-changes.json": return "BIOS and driver versions";
        case "maintenance.json": return "Maintenance log";
        case "energy-co2.json": return "Carbon intensity";
      }
      if (DataBackup.IsHistory(name))
        return "Sensor history";
      if (name.StartsWith(DataBackup.PanelsFolder + "/", StringComparison.OrdinalIgnoreCase))
        return "Sensor panels";
      return name.StartsWith(DataBackup.CertificatesFolder + "/", StringComparison.OrdinalIgnoreCase)
        ? "Test certificates" : name;
    }

    private static string Detail(string what) {
      switch (what) {
        case "Settings": return Tr("Every setting, with fan curves and profiles, alert rules and lighting profiles.");
        case "Cooling health": return Tr("What was learned about your temperatures, and the baseline.");
        case "Energy history": return Tr("Hours, days and months of energy use.");
        case "Electricity prices": return Tr("Downloaded exchange prices.");
        case "Drive wear": return Tr("Daily writes and health counters of each SSD.");
        case "Network data usage": return Tr("Downloads and uploads per day.");
        case "Throttling log": return Tr("When the processor or graphics card was held back.");
        case "Game sessions": return Tr("Frame rate, temperatures, power and cost of each game session.");
        case "Benchmark results": return Tr("Your quick benchmark scores.");
        case "Stability test history": return Tr("Every stability test run, with its result and any hardware errors.");
        case "Test certificates": return Tr("Certificates of passed stability tests.");
        case "Timeline": return Tr("Hardware changes, tests and problems over time.");
        case "BIOS and driver versions": return Tr("Versions seen, to compare before and after an update.");
        case "Maintenance log": return Tr("What you noted, with the readings before and after.");
        case "Carbon intensity": return Tr("Downloaded carbon intensity of your electricity.");
        case "Sensor history": return Tr("Up to a year of chosen sensors.");
        case "Sensor panels": return Tr("The panels you designed, with their images.");
      }
      return "";
    }

    /// <summary>One fact per kind of file, certificates counted together.</summary>
    public static List<FactList.Item> Facts(IEnumerable<string> names, IReadOnlyDictionary<string, long>? sizes = null) {
      Dictionary<string, (int Count, long Size)> kinds = new Dictionary<string, (int, long)>();
      List<string> order = new List<string>();
      foreach (string name in names) {
        string what = Describe(name);
        if (!kinds.TryGetValue(what, out (int Count, long Size) entry)) {
          entry = (0, 0);
          order.Add(what);
        }
        long size = sizes != null && sizes.TryGetValue(name, out long s) ? s : 0;
        kinds[what] = (entry.Count + 1, entry.Size + size);
      }
      // Settings first, certificates last; the rest as listed.
      order.Sort((a, b) => Rank(a).CompareTo(Rank(b)));
      List<FactList.Item> items = new List<FactList.Item>();
      foreach (string what in order) {
        (int count, long size) = kinds[what];
        string text = Detail(what);
        if (count > 1)
          text = TrN(count, "{0} file.", "{0} files.") + " " + text;
        items.Add(new FactList.Item(Tr(what), text.Trim(), null, sizes != null ? FormatSize(size) : null));
      }
      return items;
    }

    private static int Rank(string what) {
      int index = Array.IndexOf(new[] { "Settings", "Cooling health", "Energy history", "Electricity prices",
        "Drive wear", "Throttling log", "Network data usage", "Benchmark results", "Test certificates" }, what);
      return index < 0 ? 50 : index;
    }

    public static string FormatSize(long bytes) {
      if (bytes < 1024)
        return bytes.ToString(CultureInfo.CurrentCulture) + " B";
      if (bytes < 1024 * 1024)
        return (bytes / 1024.0).ToString("0", CultureInfo.CurrentCulture) + " KB";
      return (bytes / (1024.0 * 1024)).ToString("0.0", CultureInfo.CurrentCulture) + " MB";
    }

    private static string PasswordNote => Tr("The settings include the secrets you saved: the MQTT password, the phone " +
      "notification addresses and tokens, and the codes of the PCs you paired with. They are encrypted and only " +
      "work for this Windows account on this PC; elsewhere you enter them again. This PC's own pairing code is stored " +
      "unencrypted.");

    /// <summary>Before saving a backup: what goes in it.</summary>
    public static MessageSheet BackupSheet(Theme theme, IReadOnlyList<string> names) {
      MessageSheet sheet = new MessageSheet(theme, Tr("Back up settings and learned data"),
        Tr("A .zip file you can keep, or take to a new Windows installation and restore there. Logs, crash " +
        "reports and PawnIO modules are left out."));
      sheet.Facts(Facts(names));
      sheet.Paragraph(PasswordNote + " " + Tr("Anyone with the file can read your settings, so keep it like any personal file."));
      return sheet;
    }

    /// <summary>
    /// Before saving a backup, with the choice to take the long sensor history
    /// too (<paramref name="historyBytes"/> on disk; 0 offers no choice).
    /// </summary>
    public static bool ConfirmBackup(IWin32Window owner, Theme theme, IReadOnlyList<string> names, long historyBytes,
      out bool includeHistory) {
      includeHistory = false;
      using (MessageSheet sheet = BackupSheet(theme, names)) {
        if (historyBytes > 0)
          sheet.Paragraph(TrF("The sensor history ({0}) is left out to keep the file small. " +
            "Take it too to keep the comparisons with the past on a new installation.", FormatSize(historyBytes)));
        sheet.Button(Tr("Choose where to save…"), ButtonKind.Primary, DialogResult.OK);
        if (historyBytes > 0)
          sheet.Button(Tr("With the sensor history…"), ButtonKind.Secondary, DialogResult.Yes);
        sheet.Button(Tr("Cancel"), ButtonKind.Secondary, DialogResult.Cancel);
        DialogResult answer = sheet.Ask(owner);
        includeHistory = answer == DialogResult.Yes;
        return answer == DialogResult.OK || answer == DialogResult.Yes;
      }
    }

    public static bool ConfirmBackup(IWin32Window owner, Theme theme, IReadOnlyList<string> names) {
      using (MessageSheet sheet = BackupSheet(theme, names)) {
        sheet.Button(Tr("Choose where to save…"), ButtonKind.Primary, DialogResult.OK)
          .Button(Tr("Cancel"), ButtonKind.Secondary, DialogResult.Cancel);
        return sheet.Ask(owner) == DialogResult.OK;
      }
    }

    /// <summary>Before restoring: what the backup holds, what it replaces, and that a copy is kept.</summary>
    public static MessageSheet RestoreSheet(Theme theme, DataBackupManifest manifest, IReadOnlyList<string> replaced,
      string runningVersion) {
      string intro;
      bool hasVersion = manifest.AppVersion.Length > 0;
      if (manifest.Created == DateTimeOffset.MinValue) {
        intro = hasVersion
          ? TrF("A backup, made with version {0}. OHM Bench restarts to put it in place.", manifest.AppVersion)
          : Tr("A backup. OHM Bench restarts to put it in place.");
      } else {
        string day = manifest.Created.ToLocalTime().ToString("d", CultureInfo.CurrentCulture);
        string time = manifest.Created.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
        intro = hasVersion
          ? TrF("A backup from {0} at {1}, made with version {2}. OHM Bench restarts to put it in place.",
            day, time, manifest.AppVersion)
          : TrF("A backup from {0} at {1}. OHM Bench restarts to put it in place.", day, time);
      }
      MessageSheet sheet = new MessageSheet(theme, Tr("Restore this backup?"), intro);
      Dictionary<string, long> sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
      List<string> names = new List<string>();
      foreach (DataBackupFile file in manifest.Files) {
        sizes[file.Name] = file.Size;
        names.Add(file.Name);
      }
      sheet.Facts(Facts(names, sizes));
      int count = replaced.Count;
      sheet.Lamp(count == 0 ? Tr("Nothing replaced") : Tr("Replaced"), count == 0 ? Severity.Normal : Severity.Warm,
        count == 0
          ? Tr("None of these exist here yet, so nothing is replaced.")
          : TrN(count, "{0} file here is replaced. They are kept first, in Backups in the data folder, so you can go " +
            "back. Everything not in the backup stays as it is.",
            "{0} files here are replaced. They are kept first, in Backups in the data folder, so you can go back. " +
            "Everything not in the backup stays as it is."), false);
      if (IsNewer(manifest.AppVersion, runningVersion))
        sheet.Lamp(Tr("Newer"), Severity.Warm, TrF("The backup comes from a newer version ({0}). Data this " +
          "version cannot read is kept aside rather than lost; updating first is better.", manifest.AppVersion), false);
      sheet.Paragraph(PasswordNote);
      return sheet;
    }

    public static bool ConfirmRestore(IWin32Window owner, Theme theme, DataBackupManifest manifest,
      IReadOnlyList<string> replaced, string runningVersion) {
      using (MessageSheet sheet = RestoreSheet(theme, manifest, replaced, runningVersion)) {
        sheet.Button(Tr("Restore and restart"), ButtonKind.Primary, DialogResult.OK)
          .Button(Tr("Cancel"), ButtonKind.Secondary, DialogResult.Cancel);
        return sheet.Ask(owner) == DialogResult.OK;
      }
    }

    private static bool IsNewer(string backup, string running) {
      return SemanticVersion.TryParse(backup, out SemanticVersion? b) &&
        SemanticVersion.TryParse(running, out SemanticVersion? r) && b!.CompareTo(r!) > 0;
    }
  }
}
