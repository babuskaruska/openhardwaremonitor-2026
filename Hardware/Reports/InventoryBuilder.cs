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
using Microsoft.Win32;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.LowLevel;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>What goes into the inventory beyond the sensor tree.</summary>
  public sealed class InventoryOptions {
    /// <summary>Serial numbers of the system, board and memory modules. Off by default.</summary>
    public bool IncludeSerialNumbers { get; set; }
    /// <summary>SMART health and wear of each drive, from the drive wear forecast.</summary>
    public DriveWearReport? DriveWear { get; set; }
    /// <summary>The PawnIO driver and module state, for the access section.</summary>
    public PawnIoSetupStatus? PawnIo { get; set; }

    // Test seams.
    internal DateTime? NowUtc { get; set; }
    internal string? AppVersion { get; set; }
    internal DiagnosticSystemInfo? System { get; set; }
    internal DiagnosticAccessInfo? Access { get; set; }
    internal PrivacyFilter? Privacy { get; set; }
    internal IReadOnlyList<GraphicsAdapterFacts>? GraphicsAdapters { get; set; }
    internal IReadOnlyList<string>? InstructionSets { get; set; }
    internal IReadOnlyList<CacheFacts>? Caches { get; set; }
    internal (string? Version, string? Date)? Bios { get; set; }
    internal SMBIOS? Smbios { get; set; }
    /// <summary>Serial numbers to use instead of the firmware's, so tests never read this PC's.</summary>
    internal SerialNumbers? Serials { get; set; }
  }

  /// <summary>The machine's serial numbers, read from SMBIOS only when the user asked for them.</summary>
  internal sealed class SerialNumbers {
    public string? System { get; init; }
    public string? Board { get; init; }
    public List<(string Slot, string Serial)> Modules { get; } = new List<(string, string)>();

    public static SerialNumbers From(SMBIOS? smbios) {
      SerialNumbers s = new SerialNumbers {
        System = smbios?.System?.SerialNumber,
        Board = smbios?.Board?.SerialNumber
      };
      foreach (SMBIOS.MemoryDevice m in smbios?.MemoryDevices ?? Array.Empty<SMBIOS.MemoryDevice>())
        if (m.IsInstalled)
          s.Modules.Add((string.IsNullOrWhiteSpace(m.DeviceLocator) ? "Module" : m.DeviceLocator.Trim(), m.SerialNumber ?? ""));
      return s;
    }
  }

  /// <summary>
  /// Builds the hardware inventory from what the application already knows:
  /// the sensor tree, each part's spec sheet (<see cref="IHardwareSpecs"/>,
  /// the same facts the overview's Details show), SMBIOS, the diagnostics
  /// environment and the drive wear forecast. Reads cached values only; call
  /// on the thread that owns the sensor tree (under the hardware lock).
  /// </summary>
  public static class InventoryBuilder {

    public static InventoryReport Build(IComputer computer, InventoryOptions? options = null) {
      if (computer == null)
        throw new ArgumentNullException(nameof(computer));
      options ??= new InventoryOptions();
      CultureInfo c = CultureInfo.InvariantCulture;
      PrivacyFilter privacy = options.Privacy ?? PrivacyFilter.Current;
      InventoryReport report = new InventoryReport {
        CreatedUtc = options.NowUtc ?? DateTime.UtcNow,
        AppVersion = options.AppVersion ?? Stress.StressService.AppVersion(),
        IncludesSerialNumbers = options.IncludeSerialNumbers
      };

      IHardware[] roots;
      try {
        roots = computer.Hardware ?? Array.Empty<IHardware>();
      } catch (Exception) {
        roots = Array.Empty<IHardware>();
      }
      SMBIOS? smbios = options.Smbios ?? (computer as Computer)?.Smbios;
      SerialNumbers? serials = options.IncludeSerialNumbers ? options.Serials ?? SerialNumbers.From(smbios) : null;

      // ---- system -----------------------------------------------------------------------
      DiagnosticSystemInfo system = options.System ?? DiagnosticSystemInfo.Current();
      InventorySection systemSection = new InventorySection("system", "System");
      InventoryDevice os = new InventoryDevice(system.OsProductName.Length > 0 ? system.OsProductName : "Windows", "SYS");
      os.Group("Windows")
        .Add("Windows", system.OsProductName)
        .Add("Version", system.OsDisplayVersion)
        .Add("Build", system.OsBuild)
        .Add("Architecture", system.OsArchitecture)
        .AddText("Running for", () => Uptime(system.Uptime))
        .Add("Logical processors", system.LogicalProcessors.ToString(c));
      os.Group("OHM Bench")
        .Add("Version", report.AppVersion)
        .Add("Runtime", system.DotNetRuntime)
        .Add("Process", system.ProcessArchitecture);
      if (smbios?.System != null)
        os.Group("Computer")
          .Add("Manufacturer", Clean(smbios.System.ManufacturerName))
          .Add("Product", Clean(smbios.System.ProductName))
          .Add("Family", Clean(smbios.System.Family));
      if (serials != null)
        os.Group("Computer").Add("Serial number", Clean(serials.System), true);
      systemSection.Devices.Add(os);
      report.Sections.Add(systemSection);

      // ---- board ------------------------------------------------------------------------
      InventorySection board = new InventorySection("board", "Motherboard and BIOS");
      (string? biosVersion, string? biosDate) = options.Bios ?? ReadBiosFromRegistry();
      foreach (IHardware h in roots) {
        if (h.HardwareType != HardwareType.Mainboard)
          continue;
        InventoryDevice d = new InventoryDevice(h.Name, "MB");
        AddSpecs(d, h);
        InventoryGroup firmware = d.Group("Firmware");
        if (d.Find("BIOS version") == null)
          firmware.Add("BIOS version", biosVersion);
        firmware.Add("BIOS date", biosDate);
        if (serials != null)
          d.Group("Board").Add("Serial number", Clean(serials.Board), true);
        foreach (IHardware sub in h.SubHardware ?? Array.Empty<IHardware>()) {
          string kind = sub.HardwareType == HardwareType.EmbeddedController ? "Embedded controller" : "Sensor chip";
          if (sub.HardwareType == HardwareType.SuperIO && d.Find("Chip 1") != null)
            continue; // the board's spec sheet already lists its chips
          d.Group("Sensor chips").Add(kind, sub.Name);
        }
        AddSensorCounts(d, h);
        board.Devices.Add(d);
      }
      report.Sections.Add(board);

      // ---- processor ----------------------------------------------------------------------
      InventorySection cpu = new InventorySection("cpu", "Processor");
      foreach (IHardware h in roots) {
        if (h.HardwareType != HardwareType.CPU)
          continue;
        InventoryDevice d = new InventoryDevice(h.Name, "CPU");
        AddSpecs(d, h);
        if (smbios?.Processor != null && smbios.Processor.ExternalClock > 0)
          d.Group("Identification").Add("Base clock", smbios.Processor.ExternalClock.ToString(c) + " MHz");
        IReadOnlyList<CacheFacts> caches = options.Caches ?? SystemFacts.Caches();
        foreach (CacheFacts cache in caches)
          d.Group("Caches").AddText("L" + cache.Level.ToString(c) + " " + cache.Type.ToLowerInvariant(), () => SystemFacts.Describe(cache));
        IReadOnlyList<string> sets = options.InstructionSets ?? SystemFacts.InstructionSets();
        if (sets.Count > 0)
          d.Group("Instruction sets").Add("Supported", string.Join(", ", sets));
        AddSensorCounts(d, h);
        cpu.Devices.Add(d);
      }
      report.Sections.Add(cpu);

      // ---- memory -------------------------------------------------------------------------
      InventorySection memory = new InventorySection("memory", "Memory");
      foreach (IHardware h in roots) {
        if (h.HardwareType != HardwareType.RAM)
          continue;
        InventoryDevice d = new InventoryDevice(h.Name, "RAM");
        float? used = FindValue(h, SensorType.Data, "Used Memory");
        float? available = FindValue(h, SensorType.Data, "Available Memory");
        InventoryGroup summary = d.Group("Summary");
        long installedMb = 0;
        int modules = 0;
        int speed = 0;
        string? type = null;
        if (h is RAM.GenericRAM generic) {
          foreach (SMBIOS.MemoryDevice m in generic.Modules) {
            if (!m.IsInstalled)
              continue;
            modules++;
            installedMb += m.SizeMegabytes;
            speed = Math.Max(speed, m.ConfiguredSpeed > 0 ? m.ConfiguredSpeed : m.Speed);
            type ??= m.MemoryType;
          }
        }
        if (installedMb > 0)
          summary.Add("Installed", (installedMb / 1024.0).ToString("0.#", c) + " GB" + (type != null ? " " + type : ""));
        else if (used.HasValue && available.HasValue)
          summary.AddText("Installed", () => TrF("{0} GB usable", (used.Value + available.Value).ToString("0.#", c)));
        if (modules > 0)
          summary.AddText("Modules", () => TrN(modules, "{0} module", "{0} modules"));
        if (speed > 0)
          summary.Add("Speed", speed.ToString(c) + " MT/s");
        if (used.HasValue && available.HasValue)
          summary.Add("Usable by Windows", (used.Value + available.Value).ToString("0.#", c) + " GB");
        AddSpecs(d, h);
        if (serials != null)
          foreach ((string slot, string serial) in serials.Modules)
            d.Group(slot).Add("Serial number", Clean(serial), true);
        memory.Devices.Add(d);
        foreach (IHardware dimm in h.SubHardware ?? Array.Empty<IHardware>()) {
          InventoryDevice m = new InventoryDevice(dimm.Name, "RAM");
          AddSpecs(m, dimm);
          AddTimings(m, dimm);
          memory.Devices.Add(m);
        }
      }
      report.Sections.Add(memory);

      // ---- graphics ------------------------------------------------------------------------
      InventorySection gpu = new InventorySection("gpu", "Graphics");
      IReadOnlyList<GraphicsAdapterFacts> adapters = options.GraphicsAdapters ?? SystemFacts.GraphicsAdapters();
      HashSet<GraphicsAdapterFacts> matched = new HashSet<GraphicsAdapterFacts>();
      foreach (IHardware h in roots) {
        int vendor = VendorOf(h.HardwareType);
        if (vendor < 0)
          continue;
        InventoryDevice d = new InventoryDevice(h.Name, "GPU");
        GraphicsAdapterFacts? facts = MatchAdapter(h.Name, vendor, adapters, matched);
        if (facts != null)
          matched.Add(facts);
        InventoryGroup id = d.Group("Graphics card");
        id.Add("Vendor", vendor == 0x10DE ? "NVIDIA" : vendor == 0x1002 ? "AMD" : "Intel");
        float? total = FindValue(h, SensorType.SmallData, "GPU Memory Total");
        // The card's own figure first: Windows reports a little less than is fitted.
        if (total.HasValue && total.Value > 0)
          id.Add("Video memory", Size((long)(total.Value * 1024 * 1024)));
        else if (facts != null && facts.DedicatedMemoryBytes > 0)
          id.Add("Video memory", Size(facts.DedicatedMemoryBytes));
        if (facts != null)
          AddAdapter(d, facts);
        AddSpecs(d, h);
        AddSensorCounts(d, h);
        gpu.Devices.Add(d);
      }
      foreach (GraphicsAdapterFacts a in adapters) {
        if (matched.Contains(a))
          continue;
        InventoryDevice d = new InventoryDevice(a.Name, "GPU");
        if (a.DedicatedMemoryBytes > 0)
          d.Group("Graphics card").Add("Video memory", Size(a.DedicatedMemoryBytes));
        d.Group("Graphics card").AddText("Type", () => a.Integrated ? Tr("Integrated") : Tr("Separate card"));
        AddAdapter(d, a);
        d.Group("Sensors").AddText("Sensors", () => Tr("None read by OHM Bench"));
        gpu.Devices.Add(d);
      }
      report.Sections.Add(gpu);

      // ---- storage -------------------------------------------------------------------------
      InventorySection storage = new InventorySection("storage", "Storage");
      foreach (IHardware h in roots) {
        if (h.HardwareType != HardwareType.HDD)
          continue;
        InventoryDevice d = new InventoryDevice(h.Name, "SSD");
        InventoryGroup drive = d.Group("Drive");
        if (h is HDD.IDriveCapacity capacity && capacity.CapacityGigabytes is double gb && gb > 0)
          drive.Add("Capacity", gb >= 1000 ? (gb / 1000).ToString("0.##", c) + " TB" : gb.ToString("0", c) + " GB");
        drive.Add("Interface", h is HDD.NVMeDrive ? "NVMe" : "SATA");
        AddSpecs(d, h);
        AddDriveHealth(d, h, options.DriveWear);
        storage.Devices.Add(d);
      }
      report.Sections.Add(storage);

      // ---- network -------------------------------------------------------------------------
      InventorySection network = new InventorySection("network", "Network");
      foreach (IHardware h in roots) {
        if (h.HardwareType != HardwareType.Network)
          continue;
        InventoryDevice d = new InventoryDevice(h.Name, "NET");
        d.Group("Adapter").Add("Name", h.Name).AddText("Addresses", () => Tr("Not included (they identify this PC on a network)"));
        network.Devices.Add(d);
      }
      report.Sections.Add(network);

      // ---- battery -------------------------------------------------------------------------
      InventorySection battery = new InventorySection("battery", "Battery");
      foreach (IHardware h in roots) {
        if (h.HardwareType != HardwareType.Battery)
          continue;
        InventoryDevice d = new InventoryDevice(h.Name, "BAT");
        float? designed = FindValue(h, SensorType.Energy, "Designed Capacity");
        float? full = FindValue(h, SensorType.Energy, "Fully-Charged Capacity");
        float? wear = FindValue(h, SensorType.Level, "Wear Level");
        float? charge = FindValue(h, SensorType.Level, "Charge Level");
        d.Group("Battery")
          .Add("Designed capacity", designed.HasValue ? (designed.Value / 1000).ToString("0.#", c) + " Wh" : null)
          .Add("Full charge capacity", full.HasValue ? (full.Value / 1000).ToString("0.#", c) + " Wh" : null)
          .AddText("Wear", () => wear.HasValue ? TrF("{0} % of the designed capacity lost", wear.Value.ToString("0", c)) : null)
          .Add("Charge now", charge.HasValue ? charge.Value.ToString("0", c) + " %" : null);
        battery.Devices.Add(d);
      }
      report.Sections.Add(battery);

      // ---- USB and other devices ------------------------------------------------------------
      InventorySection devices = new InventorySection("devices", "Coolers, power supplies and controllers");
      static string? Kind(HardwareType type) => type switch {
        HardwareType.Cooler => Tr("Cooler"),
        HardwareType.Psu => Tr("Power supply"),
        HardwareType.TBalancer => Tr("Fan controller"),
        HardwareType.Heatmaster => Tr("Fan controller"),
        _ => null
      };
      foreach (IHardware h in roots) {
        if (Kind(h.HardwareType) == null)
          continue;
        InventoryDevice d = new InventoryDevice(h.Name, "USB");
        d.Group("Device").AddText("Kind", () => Kind(h.HardwareType));
        AddSpecs(d, h);
        AddSensorCounts(d, h);
        devices.Devices.Add(d);
      }
      report.Sections.Add(devices);

      // ---- access -------------------------------------------------------------------------
      DiagnosticAccessInfo access = options.Access ?? DiagnosticAccessInfo.Current();
      InventorySection accessSection = new InventorySection("access", "Sensor access");
      InventoryDevice tier = new InventoryDevice("OHM Bench", "SYS");
      InventoryGroup now = tier.Group("Access");
      now.AddText("Access", () => access.Tier == AccessTier.Deep
        ? Tr("Full (processor, motherboard and memory sensors)") : Tr("Basic (graphics cards, drives, USB devices and Windows counters)"));
      now.Add("Through", access.BackendName);
      now.AddText("Administrator", () => system.IsElevated == true ? Tr("Yes") : system.IsElevated == false ? Tr("No") : null);
      now.Add("Missing", access.UnavailableReason);
      PawnIoSetupStatus? pawn = options.PawnIo;
      if (pawn != null) {
        tier.Group("PawnIO driver")
          .AddText("Installed", () => !pawn.DriverInstalled ? Tr("No")
            : pawn.DriverVersion != null ? TrF("Yes, version {0}", pawn.DriverVersion) : Tr("Yes"))
          .AddText("Modules", () => pawn.RequiredModules.Count == 0 ? null : pawn.ModulesInstalled
            ? TrF("All {0} present", pawn.RequiredModules.Count.ToString(c))
            : TrF("Missing: {0}", string.Join(", ", pawn.MissingModules)));
      }
      accessSection.Devices.Add(tier);
      report.Sections.Add(accessSection);

      Scrub(report, privacy);
      return report;
    }

    // ---- helpers ---------------------------------------------------------------------------

    /// <summary>
    /// The last line of defence: a hardware name the user renamed, or a path
    /// in a spec, can carry their user or computer name. Serial numbers are
    /// kept as they are, since they were asked for.
    /// </summary>
    private static void Scrub(InventoryReport report, PrivacyFilter privacy) {
      for (int s = 0; s < report.Sections.Count; s++) {
        InventorySection section = report.Sections[s];
        for (int i = 0; i < section.Devices.Count; i++) {
          InventoryDevice old = section.Devices[i];
          InventoryDevice clean = new InventoryDevice(privacy.Scrub(old.Name), old.Kind);
          foreach (InventoryGroup g in old.Groups) {
            InventoryGroup group = clean.Group(privacy.Scrub(g.Title));
            foreach (InventoryField f in g.Fields)
              group.Fields.Add(new InventoryField(privacy.Scrub(f.Label), f.IsSerialNumber ? f.Value : privacy.Scrub(f.Value),
                f.IsSerialNumber, f.IsSerialNumber ? f.Text : privacy.Scrub(f.Text)));
          }
          section.Devices[i] = clean;
        }
      }
    }

    private static void AddSpecs(InventoryDevice d, IHardware h) {
      if (h is not IHardwareSpecs source)
        return;
      IReadOnlyList<HardwareSpec> specs;
      try {
        specs = source.GetSpecs();
      } catch (Exception) {
        return;
      }
      foreach (HardwareSpec spec in specs)
        d.Group(spec.Group).Add(spec.Label, spec.Value);
    }

    private static void AddTimings(InventoryDevice d, IHardware dimm) {
      List<string> parts = new List<string>();
      foreach (ISensor s in Sensors(dimm))
        if (s.SensorType == SensorType.Timing && s.Value.HasValue)
          parts.Add(s.Name + " " + s.Value.Value.ToString("0.##", CultureInfo.InvariantCulture) + " ns");
      if (parts.Count > 0)
        d.Group("SPD timings").Add("Timings", string.Join(", ", parts));
    }

    /// <summary>What kinds of readings a part gives, so the inventory shows its sensor coverage at a glance.</summary>
    private static void AddSensorCounts(InventoryDevice d, IHardware h) {
      string? Readings() {
        SortedDictionary<string, int> kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Count(IHardware hardware) {
          foreach (ISensor s in Sensors(hardware))
            if (s.Value.HasValue && !s.IsDefaultHidden) {
              string name = SensorCoverage.KindName(s.SensorType);
              kinds[name] = kinds.TryGetValue(name, out int n) ? n + 1 : 1;
            }
          foreach (IHardware sub in hardware.SubHardware ?? Array.Empty<IHardware>())
            Count(sub);
        }
        Count(h);
        if (kinds.Count == 0)
          return null;
        List<string> parts = new List<string>();
        foreach (var pair in kinds)
          parts.Add(pair.Value.ToString(CultureInfo.InvariantCulture) + " " + pair.Key.ToLowerInvariant());
        return string.Join(", ", parts);
      }
      if (Readings() == null)
        return;
      d.Group("Sensors").AddText("Readings", () => Readings());
    }

    private static void AddDriveHealth(InventoryDevice d, IHardware h, DriveWearReport? wear) {
      CultureInfo c = CultureInfo.InvariantCulture;
      InventoryGroup health = d.Group("Health (SMART)");
      float? life = FindValue(h, SensorType.Level, "Remaining Life") ?? FindValue(h, SensorType.Level, "Available Spare");
      float? temperature = null;
      foreach (ISensor s in Sensors(h))
        if (s.SensorType == SensorType.Temperature && s.Value.HasValue) {
          temperature = s.Value;
          break;
        }
      DriveWear? w = null;
      if (wear != null) {
        string id = h.Identifier?.ToString() ?? "";
        w = wear.Find(id);
        if (w == null)
          foreach (DriveWear candidate in wear.Drives)
            if (candidate.Name == h.Name) {
              w = candidate;
              break;
            }
      }
      if (w != null) {
        health.AddText("Health", () => w.Verdict switch {
          DriveWearVerdict.Good => Tr("Good"),
          DriveWearVerdict.Watch => Tr("Keep an eye on it"),
          DriveWearVerdict.Worse => Tr("Worn or reporting errors"),
          _ => Tr("Still learning the writing pace")
        });
        if (!double.IsNaN(w.LifeRemaining))
          health.AddText("Life remaining", () => TrF("{0} % (the drive's own wear indicator)", w.LifeRemaining.ToString("0", c)));
        if (!double.IsNaN(w.WrittenGigabytes)) {
          // The drive sensors count in GiB: 931 of them are a TB.
          double terabytes = w.WrittenGigabytes / DriveWearEvaluator.GigabytesPerTerabyte;
          health.Add("Written", terabytes >= 1
            ? terabytes.ToString("0.#", c) + " TB" : w.WrittenGigabytes.ToString("0", c) + " GB");
        }
        if (!double.IsNaN(w.PowerOnHours))
          health.AddText("Powered on", () => TrF("{0} hours", w.PowerOnHours.ToString("N0", c)));
        if (!double.IsNaN(w.MediaErrors))
          health.Add("Media errors", w.MediaErrors.ToString("0", c));
        if (!double.IsNaN(w.UnsafeShutdowns))
          health.Add("Unsafe shutdowns", w.UnsafeShutdowns.ToString("N0", c));
        if (!double.IsNaN(w.Spare))
          health.Add("Available spare", w.Spare.ToString("0", c) + " %");
      } else if (life.HasValue) {
        health.Add("Life remaining", life.Value.ToString("0", c) + " %");
      }
      if (temperature.HasValue)
        health.Add("Temperature now", temperature.Value.ToString("0", c) + " °C");
      if (health.Fields.Count == 0)
        health.AddText("Health", () => Tr("The drive does not report SMART health to Windows without administrator rights"));
    }

    private static void AddAdapter(InventoryDevice d, GraphicsAdapterFacts facts) {
      InventoryGroup driver = d.Group("Driver");
      driver.Add("Driver", facts.DriverVersion);
      if (facts.DriverDate.HasValue)
        driver.Add("Driver date", facts.DriverDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
      string? max = GraphicsAdapterFacts.Link(facts.MaxLinkGeneration, facts.MaxLinkWidth);
      string? now = GraphicsAdapterFacts.Link(facts.LinkGeneration, facts.LinkWidth);
      if (max != null || now != null) {
        InventoryGroup link = d.Group("PCI Express");
        link.Add("Link supported", max);
        link.AddText("Link now", () => now == null ? null : now == max ? now
          : TrF("{0} (cards slow the link down when idle to save power)", now));
      }
    }

    private static GraphicsAdapterFacts? MatchAdapter(string name, int vendor, IReadOnlyList<GraphicsAdapterFacts> adapters,
      HashSet<GraphicsAdapterFacts> taken) {
      foreach (GraphicsAdapterFacts a in adapters)
        if (!taken.Contains(a) && a.VendorId == vendor && (Similar(a.Name, name)))
          return a;
      GraphicsAdapterFacts? only = null;
      int count = 0;
      foreach (GraphicsAdapterFacts a in adapters)
        if (!taken.Contains(a) && a.VendorId == vendor) {
          only = a;
          count++;
        }
      return count == 1 ? only : null;
    }

    private static bool Similar(string a, string b) {
      return a.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0 || b.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static int VendorOf(HardwareType type) {
      switch (type) {
        case HardwareType.GpuNvidia: return 0x10DE;
        case HardwareType.GpuAti: return 0x1002;
        case HardwareType.GpuIntel: return 0x8086;
        default: return -1;
      }
    }

    internal static IEnumerable<ISensor> Sensors(IHardware h) {
      ISensor[] sensors;
      try {
        sensors = h.Sensors ?? Array.Empty<ISensor>();
      } catch (Exception) {
        sensors = Array.Empty<ISensor>();
      }
      return sensors;
    }

    private static float? FindValue(IHardware h, SensorType type, string name) {
      foreach (ISensor s in Sensors(h))
        if (s.SensorType == type && s.DefaultName == name && s.Value.HasValue && float.IsFinite(s.Value.Value))
          return s.Value;
      return null;
    }

    private static string Size(long bytes) {
      double gb = bytes / (1024.0 * 1024 * 1024);
      return gb >= 1 ? gb.ToString("0.#", CultureInfo.InvariantCulture) + " GB"
        : (bytes / (1024.0 * 1024)).ToString("0", CultureInfo.InvariantCulture) + " MB";
    }

    private static string Uptime(TimeSpan span) {
      CultureInfo c = CultureInfo.InvariantCulture;
      if (span.TotalDays >= 1)
        return TrF("{0} d {1} h", ((int)span.TotalDays).ToString(c), span.Hours.ToString(c));
      return TrF("{0} h {1} min", span.Hours.ToString(c), span.Minutes.ToString(c));
    }

    /// <summary>Placeholder strings boards ship with instead of a real value.</summary>
    internal static string? Clean(string? value) {
      if (string.IsNullOrWhiteSpace(value))
        return null;
      string v = value.Trim();
      string lower = v.ToLowerInvariant();
      if (lower == "to be filled by o.e.m." || lower == "default string" || lower == "system serial number" ||
        lower == "not specified" || lower == "none" || lower == "0" || lower.StartsWith("0000000", StringComparison.Ordinal))
        return null;
      return v;
    }

    /// <summary>BIOS version and release date as Windows recorded them at start.</summary>
    private static (string? Version, string? Date) ReadBiosFromRegistry() {
      try {
        using (RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS")) {
          if (key == null)
            return (null, null);
          string? version = key.GetValue("BIOSVersion") as string;
          string? date = key.GetValue("BIOSReleaseDate") as string;
          if (date != null && DateTime.TryParseExact(date, "MM/dd/yyyy", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out DateTime parsed))
            date = parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
          return (version, date);
        }
      } catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException ||
        ex is System.IO.IOException) {
        return (null, null);
      }
    }
  }
}
