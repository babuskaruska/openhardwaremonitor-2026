/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2009-2012 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using OpenHardwareMonitor.Hardware.LowLevel;

namespace OpenHardwareMonitor.Hardware.RAM {
  internal class RAMGroup : IGroup {

    private readonly Hardware[] hardware;
    private readonly SMBIOS.MemoryDevice[] modules;
    private readonly List<ISmbus> buses = new List<ISmbus>();
    private readonly StringBuilder spdReport = new StringBuilder();

    public RAMGroup(SMBIOS smbios, ISettings settings) {

      // No implementation for RAM on Unix systems
      if (OperatingSystem.IsUnix) {
        hardware = new Hardware[0];
        modules = new SMBIOS.MemoryDevice[0];
        return;
      }

      // The parsed SMBIOS table was always handed in here and then ignored,
      // so every machine showed "Generic Memory". Name the node from the
      // modules actually installed.
      modules = smbios?.MemoryDevices?.Where(m => m.IsInstalled).ToArray()
        ?? new SMBIOS.MemoryDevice[0];

      List<Hardware> list = new List<Hardware> {
        new GenericRAM(BuildName(modules), settings) { Modules = modules }
      };
      AddDimms(list, settings);
      hardware = list.ToArray();
    }

    /// <summary>
    /// Memory modules with their thermal sensors and SPD, through a PawnIO
    /// SMBus module (LibreHardwareMonitor does this with RAMSPDToolkit).
    /// Only with PawnIO active, which means elevated: the SMBus modules are
    /// tried in order until one finds modules, and each refuses to load on
    /// chipsets it does not serve.
    /// </summary>
    private void AddDimms(List<Hardware> list, ISettings settings) {
      if (Ring0.CpuModule == null)
        return;
      (bool amd, uint family) = PawnIoModuleMap.DetectProcessor();
      foreach (string moduleName in PawnIoModuleMap.GetSmbusCandidates(amd, family)) {
        IPawnIoModule module = Ring0.TryOpenModule(moduleName, out string error);
        if (module == null) {
          spdReport.AppendLine(moduleName + ": " + error);
          continue;
        }
        PawnIoSmbus bus = new PawnIoSmbus(module, moduleName,
          moduleName == PawnIoModuleMap.SmbusNct6793);
        List<SpdDevice> devices;
        try {
          devices = SpdDetector.Detect(bus);
        } catch (Exception ex) {
          spdReport.AppendLine(moduleName + ": detection failed, " + ex.Message);
          bus.Dispose();
          continue;
        }
        spdReport.AppendLine(moduleName + " (" + (bus.GetIdentity() ?? "no identity") +
          "): " + devices.Count + " module(s)");
        if (devices.Count == 0) {
          bus.Dispose();
          continue;
        }
        buses.Add(bus);
        foreach (SpdDevice device in devices)
          list.Add(new DimmMemory(device, bus, BuildDimmName(modules, device), settings));
        break;
      }
    }

    /// <summary>
    /// "Corsair CMK32GX4M2E3200C16 (DIMM #1)" when every installed module has
    /// the same part number, which SMBIOS reports, otherwise "DDR4 DIMM #1".
    /// SMBIOS slots cannot be matched to SPD addresses reliably.
    /// </summary>
    internal static string BuildDimmName(SMBIOS.MemoryDevice[] modules, SpdDevice device) {
      string slot = "DIMM #" + (device.Slot + 1).ToString(CultureInfo.InvariantCulture);
      string[] parts = (modules ?? new SMBIOS.MemoryDevice[0])
        .Select(m => ((m.ManufacturerName ?? "").Trim() + " " + (m.PartNumber ?? "").Trim()).Trim())
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
      if (parts.Length == 1 && parts[0].Length > 0)
        return parts[0] + " (" + slot + ")";
      return SpdDecoding.Format(device.MemoryType) + " " + slot;
    }

    /// <summary>
    /// A short description such as "Corsair 32 GB DDR4-3200". Manufacturer,
    /// technology and speed are only included when every module agrees, so a
    /// mixed kit is never described inaccurately.
    /// </summary>
    internal static string BuildName(SMBIOS.MemoryDevice[] modules) {
      if (modules == null || modules.Length == 0)
        return "Generic Memory";

      long totalMegabytes = modules.Sum(m => m.SizeMegabytes);
      string[] types = modules.Select(m => m.MemoryType).Distinct().ToArray();
      int[] speeds = modules
        .Select(m => m.ConfiguredSpeed > 0 ? m.ConfiguredSpeed : m.Speed)
        .Distinct().ToArray();
      string[] manufacturers = modules
        .Select(m => m.ManufacturerName)
        .Where(s => !string.IsNullOrWhiteSpace(s))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

      StringBuilder name = new StringBuilder();
      if (manufacturers.Length == 1)
        name.Append(manufacturers[0]).Append(' ');
      name.Append((totalMegabytes / 1024.0).ToString("0.#",
        CultureInfo.InvariantCulture)).Append(" GB");
      if (types.Length == 1 && types[0].Length > 0) {
        name.Append(' ').Append(types[0]);
        if (speeds.Length == 1 && speeds[0] > 0)
          name.Append('-').Append(speeds[0].ToString(CultureInfo.InvariantCulture));
      }
      return name.ToString();
    }

    public string GetReport() {
      if (modules.Length == 0 && spdReport.Length == 0)
        return null;

      StringBuilder r = new StringBuilder();
      if (spdReport.Length > 0) {
        r.AppendLine("SPD (SMBus)");
        r.AppendLine();
        r.Append(spdReport);
        foreach (Hardware h in hardware)
          if (h is DimmMemory)
            r.Append(h.GetReport());
        r.AppendLine();
      }
      r.AppendLine("Memory Modules");
      r.AppendLine();
      foreach (SMBIOS.MemoryDevice m in modules) {
        r.Append("Slot: ").Append(m.DeviceLocator);
        if (!string.IsNullOrEmpty(m.BankLocator))
          r.Append(" / ").Append(m.BankLocator);
        r.AppendLine();
        r.Append("  Module: ").Append(m.ManufacturerName).Append(' ')
          .AppendLine(m.PartNumber);
        r.Append("  Type: ").Append(m.MemoryType).Append(", ")
          .Append(m.SizeMegabytes).Append(" MB, rank ").Append(m.Rank)
          .AppendLine();
        r.Append("  Speed: rated ").Append(m.Speed)
          .Append(" MT/s, configured ").Append(m.ConfiguredSpeed)
          .AppendLine(" MT/s");
        if (m.ConfiguredVoltage > 0) {
          r.Append("  Voltage: ").Append((m.ConfiguredVoltage / 1000.0)
            .ToString("0.###", CultureInfo.InvariantCulture)).AppendLine(" V");
        }
        r.AppendLine();
      }
      return r.ToString();
    }

    public IHardware[] Hardware {
      get {
        return hardware;
      }
    }

    public void Close() {
      foreach (Hardware ram in hardware)
        ram.Close();
      foreach (ISmbus bus in buses)
        bus.Dispose();
      buses.Clear();
    }
  }
}
