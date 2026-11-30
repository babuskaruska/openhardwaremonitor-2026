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
using System.Threading.Tasks;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.LowLevel;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Reports;

namespace OpenHardwareMonitor.GUI {

  /// <summary>
  /// Settings › Trust and privacy: in plain words, what the application can
  /// read, what it changes on the hardware, what it keeps and where,
  /// everything that can use the network with its state now, how updates
  /// are checked, and this copy's signature and SHA-256. Built when the
  /// category is first opened; the file hash and signatures are worked out
  /// once, off the UI thread.
  /// </summary>
  partial class MainForm {

    private string? exeSha256;
    private (bool Signed, bool Valid, string? Signer)? exeSignature;
    private (bool Signed, bool Valid, string? Signer)? pawnSignature;
    private bool trustFactsStarted;
    // One capture per refresh of the page, shared by every row; cleared when the background facts arrive.
    private TrustState? trustState;
    private DateTime trustStateAt;

    private TrustState CaptureTrustState() {
      PawnIoSetupStatus? pawn = null;
      try {
        pawn = PawnIoStatusSource();
      } catch (Exception ex) {
        NonFatalErrors.Report("PawnIO status", ex);
      }
      int controlled = 0;
      try {
        poller.RunLocked(() => computer.Accept(new SensorVisitor(sensor => {
          if (sensor.Control != null && sensor.Control.ControlMode == ControlMode.Software)
            controlled++;
        })));
      } catch (Exception ex) when (!(ex is OutOfMemoryException)) {
        controlled = 0;
      }
      string priceMode = settings.GetValue(Hardware.Energy.EnergyService.PriceModeSetting, "None");
      (string phoneChannels, string? phoneLast) = DescribePhoneForTrust(); // MainForm.PhoneNotifications.cs
      return new TrustState {
        Tier = HardwareAccess.Tier,
        Backend = HardwareAccess.BackendName ?? "",
        Elevated = isElevated,
        PawnIo = pawn,
        DriverSignature = pawnSignature,
        FanControlOn = FanControlEnabled,
        FansControlled = controlled,
        LightingOn = lighting?.ControlEnabled == true,
        UpdateChecksOn = updateChecker.AutomaticChecks,
        AutoInstallOn = AutoInstallEnabled,
        LastUpdateCheck = updateChecker.LastCheck,
        SpotPricesOn = string.Equals(priceMode, "Spot", StringComparison.OrdinalIgnoreCase),
        SpotArea = settings.GetValue(Hardware.Energy.EnergyService.SpotAreaSetting, ""),
        WebServerOn = runWebServer.Value,
        WebServerRemote = server.AllowRemoteConnections,
        WebServerPort = server.ListenerPort,
        PrometheusOn = server.PrometheusEnabled,
        MqttOn = integrations?.MqttEnabled == true,
        OpenRgbOn = lighting?.ControlEnabled == true && lighting.OpenRgbEnabled,
        PhoneNotifications = phoneChannels,
        PhoneLastResult = phoneLast,
        Co2HourlyOn = Co2HourlyActive, // MainForm.Co2.cs
        Co2Country = energy?.Co2.Country
      };
    }

    /// <summary>The executable's hash and both signatures, once, in the background; the page refreshes when done.</summary>
    private void StartTrustFacts() {
      if (trustFactsStarted)
        return;
      trustFactsStarted = true;
      string? exe = Environment.ProcessPath;
      string driver = PawnIoDriverPath();
      Task.Run(() => {
        string? hash = null;
        (bool, bool, string?)? signature = null, pawn = null;
        try {
          if (exe != null && File.Exists(exe)) {
            hash = SystemFacts.Sha256OfFile(exe);
            signature = SystemFacts.Signature(exe);
          }
          if (driver.Length > 0 && File.Exists(driver))
            pawn = SystemFacts.Signature(driver);
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
          hash ??= "";
        }
        return (hash, signature, pawn);
      }).ContinueWith(t => {
        if (t.IsFaulted || IsDisposed)
          return;
        (exeSha256, exeSignature, pawnSignature) = t.Result;
        trustState = null;
        settingsPage?.RefreshValues();
      }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Where Windows loads the PawnIO driver from, from its service entry; empty when not installed.</summary>
    private static string PawnIoDriverPath() {
      try {
        using (Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO")) {
          string? image = key?.GetValue("ImagePath", null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
          if (string.IsNullOrEmpty(image))
            return "";
          string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
          image = image.Replace(@"\SystemRoot\", windows + @"\", StringComparison.OrdinalIgnoreCase)
            .Replace("%SystemRoot%", windows, StringComparison.OrdinalIgnoreCase);
          if (image.StartsWith(@"\??\", StringComparison.Ordinal))
            image = image.Substring(4);
          return image;
        }
      } catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException) {
        return "";
      }
    }

    private static void AddLines(SettingsSection section, Func<TrustState> state, Func<TrustState, List<TrustLine>> lines, int count) {
      for (int i = 0; i < count; i++) {
        int index = i;
        TrustLine Line() {
          List<TrustLine> all = lines(state());
          return all[Math.Min(index, all.Count - 1)];
        }
        TrustLine first = Line();
        section.AddInfo(first.Title, () => {
          TrustLine line = Line();
          return (line.State.Length > 0 ? line.State + ". " : "") + line.Detail;
        });
      }
    }

    private void BuildTrustSettings(SettingsPanel page) {
      StartTrustFacts();
      TrustState State() {
        if (trustState == null || (DateTime.UtcNow - trustStateAt).TotalMilliseconds > 500) {
          trustState = CaptureTrustState();
          trustStateAt = DateTime.UtcNow;
        }
        return trustState;
      }
      TrustState initial = State();

      SettingsSection read = page.AddSection("What it can read",
        "OHM Bench reads sensors. How deep it can read depends on PawnIO and administrator rights.");
      AddLines(read, State, TrustCenter.Access, TrustCenter.Access(initial).Count);
      read.AddButton("Hardware access", "Set up PawnIO or restart as administrator.", "Open",
        () => ShowSettings(SettingsCategories.Access));

      SettingsSection writes = page.AddSection("What it changes on your hardware",
        "Only what you turn on, and never firmware, clocks or voltages.");
      AddLines(writes, State, TrustCenter.HardwareWrites, TrustCenter.HardwareWrites(initial).Count);

      SettingsSection stored = page.AddSection("What it keeps, and where",
        "Everything stays in one folder on this PC. Backups, reports and exports go only where you save them.");
      stored.AddButton("Data folder", MessageSheet.DisplayPath(AppDataPaths.Root), "Open folder", () => OpenFolder(AppDataPaths.Root));
      stored.KeywordsForLastRow("files storage location");
      List<StoredFile> files = TrustCenter.StoredFiles(AppDataPaths.Root);
      DateTime filesAt = DateTime.UtcNow;
      List<StoredFile> Files() {
        if ((DateTime.UtcNow - filesAt).TotalMilliseconds > 500) {
          files = TrustCenter.StoredFiles(AppDataPaths.Root);
          filesAt = DateTime.UtcNow;
        }
        return files;
      }
      foreach (StoredFile file in files) {
        string name = file.Name;
        stored.AddInfo(name, () => {
          StoredFile? now = Files().Find(f => f.Name == name);
          if (now == null)
            return Tr("Removed.");
          string size = now.Size == 0 && name.EndsWith("\\", StringComparison.Ordinal) ? Tr("Empty")
            : now.Count > 1 ? TrF("{0} in {1}", DiagnosticBundle.Size(now.Size), TrN(now.Count, "{0} file", "{0} files"))
            : DiagnosticBundle.Size(now.Size);
          return (now.What.Length > 0 ? now.What + ". " : "") + size + ".";
        });
      }
      if (files.Count == 0)
        stored.AddInfo("Nothing yet", () => Tr("No data has been written."));
      stored.AddInfo("Exports", () => TrF("Export for AI and diagnostics go to {0}; reports you save, where you choose.",
        MessageSheet.DisplayPath(Hardware.Diagnostics.DiagnosticExporter.DefaultDirectory)));

      SettingsSection network = page.AddSection("What uses the network",
        "Every feature that can reach another computer, with its state now. All but the update check are off until you turn them on.");
      AddLines(network, State, TrustCenter.Network, TrustCenter.Network(initial).Count);

      SettingsSection copy = page.AddSection("Updates and this copy");
      copy.AddInfo("Update verification", () => TrustCenter.UpdateVerification() + (updateChecker.LastCheck.HasValue
        ? " " + TrF("Last check {0}.", updateChecker.LastCheck.Value.ToLocalTime().ToString(Tr("d MMM yyyy, HH:mm"), System.Globalization.CultureInfo.InvariantCulture))
        : " " + Tr("Not checked yet.")));
      copy.KeywordsForLastRow("sha256 checksum github release");
      copy.AddInfo("Code signing", () => exeSignature.HasValue ? TrustCenter.CodeSigning(exeSignature.Value)
        : Tr("Checking this copy's signature…"));
      copy.KeywordsForLastRow("signature authenticode signed");
      copy.AddButton("SHA-256 of this program", null, "Copy", () => {
        if (!string.IsNullOrEmpty(exeSha256))
          DiagnosticsExport.TryCopyToClipboard(exeSha256);
      }, describe: () => exeSha256 == null ? Tr("Working it out…") : exeSha256.Length == 0 ? Tr("The program file could not be read.")
        : exeSha256 + "\n" + Tr("Compare it with SHA256SUMS.txt on the release page."));
      copy.KeywordsForLastRow("hash checksum verify exe");
      copy.AddButton("Release page", TrustCenter.ReleasesSource, "Open",
        () => ShellLauncher.OpenUrl(UpdateChecker.ReleasesPageUrl));

      BuildVerifySettings(page); // MainForm.Community.cs
    }
  }
}
