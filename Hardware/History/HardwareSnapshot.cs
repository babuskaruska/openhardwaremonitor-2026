/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Text.Json;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Reports;

namespace OpenHardwareMonitor.Hardware.History {

  /// <summary>One part in a snapshot: a processor, graphics card, the memory, a drive or the board.</summary>
  public sealed class SnapshotPart {

    public SnapshotPart(string kind, string name, string? detail, string? version) {
      Kind = kind;
      Name = name;
      Detail = detail;
      Version = version;
    }

    /// <summary>"cpu", "gpu", "memory", "drive" or "board".</summary>
    public string Kind { get; }
    public string Name { get; }

    /// <summary>Size, speed or capacity, such as "32 GB DDR4, 2 modules, 3200 MT/s".</summary>
    public string? Detail { get; }

    /// <summary>Microcode for a processor, driver for a graphics card, BIOS for the board.</summary>
    public string? Version { get; }

    /// <summary>What identifies the part between snapshots: its kind and name (and capacity for a drive).</summary>
    public string Key {
      get { return Kind == "drive" ? Kind + "|" + Name + "|" + (Detail ?? "") : Kind + "|" + Name; }
    }
  }

  /// <summary>
  /// What the PC is made of at one moment, for change detection: BIOS
  /// version and date, processor microcode, graphics drivers, the parts
  /// (processor, graphics cards, memory size and speed, drives), the
  /// Windows build and the PawnIO driver. Taken from the hardware report's
  /// inventory, so never serial numbers, user or computer names.
  /// </summary>
  public sealed class HardwareSnapshot {

    public DateTime TakenUtc { get; set; }
    public string? BiosVersion { get; set; }
    public string? BiosDate { get; set; }
    public string? Windows { get; set; }
    public string? WindowsBuild { get; set; }
    public string? PawnIo { get; set; }
    public string? AppVersion { get; set; }
    public List<SnapshotPart> Parts { get; } = new List<SnapshotPart>();

    /// <summary>
    /// The kinds of part that were read for this snapshot. A kind the user
    /// switched off in Settings › Hardware access is not read, and its parts
    /// are not missing.
    /// </summary>
    public HashSet<string> ReadKinds { get; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Builds a snapshot from an inventory and which hardware groups were switched on.</summary>
    public static HardwareSnapshot From(InventoryReport inventory, IComputer? computer) {
      HardwareSnapshot s = new HardwareSnapshot { TakenUtc = inventory.CreatedUtc, AppVersion = inventory.AppVersion };
      InventoryDevice? os = First(inventory, "system");
      if (os != null) {
        string? windows = os.Find("Windows");
        string? version = os.Find("Version");
        s.Windows = windows != null && version != null ? windows + " " + version : windows;
        s.WindowsBuild = os.Find("Build");
      }
      InventoryDevice? board = First(inventory, "board");
      if (board != null) {
        s.BiosVersion = board.Find("BIOS version");
        s.BiosDate = board.Find("BIOS date");
        s.Parts.Add(new SnapshotPart("board", board.Name, null, s.BiosVersion));
      }
      foreach (InventoryDevice d in Devices(inventory, "cpu"))
        s.Parts.Add(new SnapshotPart("cpu", d.Name, d.Find("Cores") is string cores ? cores + " cores" : null,
          d.Find("Microcode")));
      foreach (InventoryDevice d in Devices(inventory, "gpu"))
        s.Parts.Add(new SnapshotPart("gpu", d.Name, d.Find("Video memory"), d.Find("Driver")));
      foreach (InventoryDevice d in Devices(inventory, "memory")) {
        List<string> parts = new List<string>();
        foreach (string? p in new[] { d.Find("Installed"), d.Find("Modules"), d.Find("Speed") })
          if (!string.IsNullOrWhiteSpace(p))
            parts.Add(p!);
        s.Parts.Add(new SnapshotPart("memory", "Memory", parts.Count > 0 ? string.Join(", ", parts) : null, null));
        break;
      }
      foreach (InventoryDevice d in Devices(inventory, "storage"))
        s.Parts.Add(new SnapshotPart("drive", d.Name, d.Find("Capacity"), null));
      InventoryDevice? access = First(inventory, "access");
      string? installed = access?.Find("Installed");
      if (installed != null) {
        int at = installed.IndexOf("version ", StringComparison.Ordinal);
        s.PawnIo = at >= 0 ? installed.Substring(at + 8) : installed.StartsWith("No", StringComparison.Ordinal)
          ? "not installed" : null;   // kept in English; TimelineText translates it for display
      }
      if (computer == null || computer.CPUEnabled)
        s.ReadKinds.Add("cpu");
      if (computer == null || computer.GPUEnabled)
        s.ReadKinds.Add("gpu");
      if (computer == null || computer.RAMEnabled)
        s.ReadKinds.Add("memory");
      if (computer == null || computer.HDDEnabled)
        s.ReadKinds.Add("drive");
      if (computer == null || computer.MainboardEnabled)
        s.ReadKinds.Add("board");
      // A kind that was switched on but came back empty was not really read
      // (a driver still starting): nothing of it counts as missing.
      foreach (string kind in new[] { "cpu", "gpu", "memory", "drive", "board" }) {
        bool any = false;
        foreach (SnapshotPart p in s.Parts)
          any |= p.Kind == kind;
        if (!any)
          s.ReadKinds.Remove(kind);
      }
      return s;
    }

    private static InventoryDevice? First(InventoryReport report, string section) {
      InventorySection? s = report.Find(section);
      return s != null && s.Devices.Count > 0 ? s.Devices[0] : null;
    }

    private static IEnumerable<InventoryDevice> Devices(InventoryReport report, string section) {
      return (IEnumerable<InventoryDevice>?)report.Find(section)?.Devices ?? Array.Empty<InventoryDevice>();
    }

    // ---- JSON -----------------------------------------------------------------------

    internal void Write(Utf8JsonWriter w) {
      w.WriteStartObject();
      w.WriteString("taken", HealthFile.Utc(TakenUtc));
      WriteOptional(w, "bios", BiosVersion);
      WriteOptional(w, "biosDate", BiosDate);
      WriteOptional(w, "windows", Windows);
      WriteOptional(w, "build", WindowsBuild);
      WriteOptional(w, "pawnio", PawnIo);
      WriteOptional(w, "app", AppVersion);
      w.WriteStartArray("read");
      List<string> kinds = new List<string>(ReadKinds);
      kinds.Sort(StringComparer.Ordinal);
      foreach (string k in kinds)
        w.WriteStringValue(k);
      w.WriteEndArray();
      w.WriteStartArray("parts");
      foreach (SnapshotPart p in Parts) {
        w.WriteStartObject();
        w.WriteString("kind", p.Kind);
        w.WriteString("name", p.Name);
        WriteOptional(w, "detail", p.Detail);
        WriteOptional(w, "version", p.Version);
        w.WriteEndObject();
      }
      w.WriteEndArray();
      w.WriteEndObject();
    }

    private static void WriteOptional(Utf8JsonWriter w, string name, string? value) {
      if (value != null)
        w.WriteString(name, value);
    }

    internal static HardwareSnapshot Read(JsonElement e) {
      HardwareSnapshot s = new HardwareSnapshot {
        TakenUtc = HealthFile.ReadUtc(e, "taken") ?? DateTime.MinValue,
        BiosVersion = HealthFile.ReadString(e, "bios"),
        BiosDate = HealthFile.ReadString(e, "biosDate"),
        Windows = HealthFile.ReadString(e, "windows"),
        WindowsBuild = HealthFile.ReadString(e, "build"),
        PawnIo = HealthFile.ReadString(e, "pawnio"),
        AppVersion = HealthFile.ReadString(e, "app")
      };
      if (e.TryGetProperty("read", out JsonElement read) && read.ValueKind == JsonValueKind.Array)
        foreach (JsonElement k in read.EnumerateArray())
          if (k.ValueKind == JsonValueKind.String)
            s.ReadKinds.Add(k.GetString()!);
      if (e.TryGetProperty("parts", out JsonElement parts) && parts.ValueKind == JsonValueKind.Array)
        foreach (JsonElement p in parts.EnumerateArray()) {
          string? kind = HealthFile.ReadString(p, "kind"), name = HealthFile.ReadString(p, "name");
          if (kind != null && name != null)
            s.Parts.Add(new SnapshotPart(kind, name, HealthFile.ReadString(p, "detail"),
              HealthFile.ReadString(p, "version")));
        }
      return s;
    }
  }
}
