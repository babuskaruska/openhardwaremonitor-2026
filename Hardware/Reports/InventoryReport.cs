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
using System.Text;
using System.Xml;
using OpenHardwareMonitor.Localization;

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>
  /// One line of the inventory: "BIOS version: F14". Label and value are
  /// English (they are looked up, compared and exported); <see cref="Text"/>
  /// is the value as shown, in the interface language.
  /// </summary>
  public sealed class InventoryField {
    public InventoryField(string label, string value, bool serialNumber = false, string? text = null) {
      Label = label;
      Value = value;
      IsSerialNumber = serialNumber;
      Text = text ?? value;
    }

    public string Label { get; }
    public string Value { get; }
    /// <summary>The value in the interface language; the same as <see cref="Value"/> in English.</summary>
    public string Text { get; }
    /// <summary>True for serial numbers and other identifiers of this one machine (only present when asked for).</summary>
    public bool IsSerialNumber { get; }
  }

  /// <summary>Fields under one small heading, such as "Firmware" or "Limits".</summary>
  public sealed class InventoryGroup {
    public InventoryGroup(string title) {
      Title = title;
    }

    public string Title { get; }
    public List<InventoryField> Fields { get; } = new List<InventoryField>();

    public InventoryGroup Add(string label, string? value, bool serialNumber = false) {
      if (!string.IsNullOrWhiteSpace(value))
        Fields.Add(new InventoryField(label, value!.Trim(), serialNumber));
      return this;
    }

    /// <summary>
    /// Adds a value made with Tr: kept in English as the value, and in the
    /// interface language as the text shown.
    /// </summary>
    public InventoryGroup AddText(string label, Func<string?> text, bool serialNumber = false) {
      string? shown = text();
      string? english = shown;
      if (!Translations.Current.IsSource)
        using (Translations.Scope(Catalog.English))
          english = text();
      if (!string.IsNullOrWhiteSpace(english))
        Fields.Add(new InventoryField(label, english!.Trim(), serialNumber,
          string.IsNullOrWhiteSpace(shown) ? null : shown!.Trim()));
      return this;
    }
  }

  /// <summary>One piece of hardware, such as a processor or a drive.</summary>
  public sealed class InventoryDevice {
    public InventoryDevice(string name, string kind) {
      Name = name;
      Kind = kind;
    }

    public string Name { get; }
    /// <summary>The caption code the interface uses: CPU, GPU, RAM, MB, SSD, NET, BAT, USB, SYS.</summary>
    public string Kind { get; }
    public List<InventoryGroup> Groups { get; } = new List<InventoryGroup>();

    /// <summary>The group with this title, created at the end when missing.</summary>
    public InventoryGroup Group(string title) {
      foreach (InventoryGroup g in Groups)
        if (g.Title == title)
          return g;
      InventoryGroup group = new InventoryGroup(title);
      Groups.Add(group);
      return group;
    }

    /// <summary>The first field with this label in any group, or null.</summary>
    public string? Find(string label) {
      foreach (InventoryGroup g in Groups)
        foreach (InventoryField f in g.Fields)
          if (f.Label == label)
            return f.Value;
      return null;
    }

    /// <summary>Like <see cref="Find"/>, the value as shown (in the interface language).</summary>
    public string? FindText(string label) {
      foreach (InventoryGroup g in Groups)
        foreach (InventoryField f in g.Fields)
          if (f.Label == label)
            return f.Text;
      return null;
    }
  }

  public sealed class InventorySection {
    public InventorySection(string id, string title) {
      Id = id;
      Title = title;
    }

    /// <summary>Stable id: system, board, cpu, memory, gpu, storage, network, battery, devices, access.</summary>
    public string Id { get; }
    public string Title { get; }
    public List<InventoryDevice> Devices { get; } = new List<InventoryDevice>();
  }

  /// <summary>
  /// The hardware inventory: everything detected, in the order of a spec
  /// sheet. Built by <see cref="InventoryBuilder"/>; written as HTML, CSV,
  /// XML or a short text summary. Contains no user name, computer name or
  /// serial number unless <see cref="IncludesSerialNumbers"/> is set.
  /// </summary>
  public sealed class InventoryReport {

    public const string FileStem = "OHM-hardware-report-";

    public DateTime CreatedUtc { get; init; }
    public string AppVersion { get; init; } = "";
    public bool IncludesSerialNumbers { get; init; }
    public List<InventorySection> Sections { get; } = new List<InventorySection>();

    public InventorySection? Find(string id) {
      foreach (InventorySection s in Sections)
        if (s.Id == id)
          return s;
      return null;
    }

    public IEnumerable<InventoryField> AllFields() {
      foreach (InventorySection s in Sections)
        foreach (InventoryDevice d in s.Devices)
          foreach (InventoryGroup g in d.Groups)
            foreach (InventoryField f in g.Fields)
              yield return f;
    }

    public static string FileName(DateTime localTime, string extension) {
      return FileStem + localTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + extension;
    }

    /// <summary>
    /// A section title, group title or field label (English in the data, as
    /// they are looked up and exported) in the interface language.
    /// </summary>
    public static string Text(string english) {
      switch (english) {
        // sections
        case "System": return Tr("System");
        case "Motherboard and BIOS": return Tr("Motherboard and BIOS");
        case "Processor": return Tr("Processor");
        case "Memory": return Tr("Memory");
        case "Graphics": return Tr("Graphics");
        case "Storage": return Tr("Storage");
        case "Network": return Tr("Network");
        case "Battery": return Tr("Battery");
        case "Coolers, power supplies and controllers": return Tr("Coolers, power supplies and controllers");
        case "Sensor access": return Tr("Sensor access");
        // groups
        case "Computer": return Tr("Computer");
        case "Firmware": return Tr("Firmware");
        case "Board": return Tr("Board");
        case "Sensor chips": return Tr("Sensor chips");
        case "Identification": return Tr("Identification");
        case "Caches": return Tr("Caches");
        case "Instruction sets": return Tr("Instruction sets");
        case "Summary": return Tr("Summary");
        case "Graphics card": return Tr("Graphics card");
        case "Sensors": return Tr("Sensors");
        case "Drive": return Tr("Drive");
        case "Adapter": return Tr("Adapter");
        case "Device": return Tr("Device");
        case "Access": return Tr("Access");
        case "PawnIO driver": return Tr("PawnIO driver");
        case "SPD timings": return Tr("SPD timings");
        case "Health (SMART)": return Tr("Health (SMART)");
        case "Driver": return Tr("Driver");
        // labels
        case "Version": return Tr("Version");
        case "Build": return Tr("Build");
        case "Architecture": return Tr("Architecture");
        case "Running for": return Tr("Running for");
        case "Logical processors": return Tr("Logical processors");
        case "Runtime": return Tr("Runtime");
        case "Process": return Tr("Process");
        case "Manufacturer": return Tr("Manufacturer");
        case "Product": return Tr("Product");
        case "Family": return Tr("Family");
        case "Serial number": return Tr("Serial number");
        case "BIOS version": return Tr("BIOS version");
        case "BIOS date": return Tr("BIOS date");
        case "Embedded controller": return Tr("Embedded controller");
        case "Sensor chip": return Tr("Sensor chip");
        case "Base clock": return Tr("Base clock");
        case "Supported": return Tr("Supported");
        case "Installed": return Tr("Installed");
        case "Modules": return Tr("Modules");
        case "Speed": return Tr("Speed");
        case "Usable by Windows": return Tr("Usable by Windows");
        case "Vendor": return Tr("Vendor");
        case "Video memory": return Tr("Video memory");
        case "Type": return Tr("Type");
        case "Capacity": return Tr("Capacity");
        case "Interface": return Tr("Interface");
        case "Name": return Tr("Name");
        case "Addresses": return Tr("Addresses");
        case "Designed capacity": return Tr("Designed capacity");
        case "Full charge capacity": return Tr("Full charge capacity");
        case "Wear": return Tr("Wear");
        case "Charge now": return Tr("Charge now");
        case "Kind": return Tr("Kind");
        case "Through": return Tr("Through");
        case "Administrator": return Tr("Administrator");
        case "Missing": return Tr("Missing");
        case "Timings": return Tr("Timings");
        case "Readings": return Tr("Readings");
        case "Health": return Tr("Health");
        case "Life remaining": return Tr("Life remaining");
        case "Written": return Tr("Written");
        case "Powered on": return Tr("Powered on");
        case "Media errors": return Tr("Media errors");
        case "Unsafe shutdowns": return Tr("Unsafe shutdowns");
        case "Available spare": return Tr("Available spare");
        case "Temperature now": return Tr("Temperature now");
        case "Driver date": return Tr("Driver date");
        case "Link supported": return Tr("Link supported");
        case "Link now": return Tr("Link now");
        case "Module": return Tr("Module");
        // product names, and the groups and labels of a part's spec sheet (from the part's own file)
        default: return Tr(english);
      }
    }

    // ---- text summary ------------------------------------------------------------------

    /// <summary>
    /// A few lines for a forum post or a sales listing: the main parts and
    /// Windows. Always English: code reads it back ("Label: value" lines,
    /// the last one starting "Report:"). <see cref="ToSummary(bool)"/> gives
    /// it in the interface language.
    /// </summary>
    public string ToSummary() => ToSummary(false);

    /// <summary>The summary, in the interface language when <paramref name="translated"/>, else in English.</summary>
    public string ToSummary(bool translated) {
      if (!translated && !Translations.Current.IsSource)
        using (Translations.Scope(Catalog.English))
          return Summary(false);
      return Summary(translated);
    }

    private string Summary(bool translated) {
      StringBuilder sb = new StringBuilder();
      void Line(string label, string? value) {
        if (!string.IsNullOrWhiteSpace(value))
          sb.Append(label).Append(": ").Append(value).Append("\r\n");
      }
      string? Get(InventoryDevice d, string label) => translated ? d.FindText(label) : d.Find(label);
      InventoryDevice? os = Find("system")?.Devices.Count > 0 ? Find("system")!.Devices[0] : null;
      Line("Windows", os == null ? null : Join(Get(os, "Windows"), Get(os, "Version"),
        Get(os, "Build") is string b ? TrF("build {0}", b) : null));
      foreach (InventoryDevice d in Find("cpu")?.Devices ?? new List<InventoryDevice>())
        Line(Tr("Processor"), Join(d.Name, Get(d, "Cores") is string c ? TrF("{0} cores", c) : null,
          Get(d, "Threads") is string t ? TrF("{0} threads", t) : null));
      InventoryDevice? board = Find("board")?.Devices.Count > 0 ? Find("board")!.Devices[0] : null;
      if (board != null) {
        Line(Tr("Motherboard"), board.Name);
        Line("BIOS", Join(Get(board, "BIOS version"), Get(board, "BIOS date")));
      }
      InventorySection? memory = Find("memory");
      if (memory != null && memory.Devices.Count > 0) {
        InventoryDevice m = memory.Devices[0];
        Line(Tr("Memory"), Join(Get(m, "Installed"), Get(m, "Modules"), Get(m, "Speed")));
      }
      foreach (InventoryDevice d in Find("gpu")?.Devices ?? new List<InventoryDevice>())
        Line(Tr("Graphics"), Join(d.Name, Get(d, "Video memory"), Get(d, "Driver") is string v ? TrF("driver {0}", v) : null));
      foreach (InventoryDevice d in Find("storage")?.Devices ?? new List<InventoryDevice>())
        Line(Tr("Drive"), Join(d.Name, Get(d, "Capacity"), Get(d, "Interface"), Get(d, "Health")));
      foreach (InventoryDevice d in Find("battery")?.Devices ?? new List<InventoryDevice>())
        Line(Tr("Battery"), Join(d.Name, Get(d, "Wear")));
      InventoryDevice? access = Find("access")?.Devices.Count > 0 ? Find("access")!.Devices[0] : null;
      Line(Tr("Sensor access"), access == null ? null : Get(access, "Access"));
      sb.Append(TrF("Report: OHM Bench {0}, {1}", AppVersion, CreatedUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))).Append("\r\n");
      return sb.ToString();
    }

    private static string? Join(params string?[] parts) {
      List<string> list = new List<string>();
      foreach (string? p in parts)
        if (!string.IsNullOrWhiteSpace(p))
          list.Add(p!);
      return list.Count == 0 ? null : string.Join(", ", list);
    }

    // ---- CSV ---------------------------------------------------------------------------

    /// <summary>One row per field: Section, Device, Group, Field, Value (RFC 4180, UTF-8).</summary>
    public string ToCsv() {
      StringBuilder sb = new StringBuilder();
      sb.Append("Section,Device,Group,Field,Value\r\n");
      foreach (InventorySection s in Sections)
        foreach (InventoryDevice d in s.Devices)
          foreach (InventoryGroup g in d.Groups)
            foreach (InventoryField f in g.Fields)
              sb.Append(Csv(s.Title)).Append(',').Append(Csv(d.Name)).Append(',').Append(Csv(g.Title)).Append(',')
                .Append(Csv(f.Label)).Append(',').Append(Csv(f.Value)).Append("\r\n");
      return sb.ToString();
    }

    internal static string Csv(string value) {
      // A leading =, +, - or @ would run as a formula in a spreadsheet.
      if (value.Length > 0 && "=+-@".IndexOf(value[0]) >= 0)
        value = "'" + value;
      if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0)
        return value;
      return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    // ---- XML ---------------------------------------------------------------------------

    public string ToXml() {
      StringBuilder sb = new StringBuilder();
      XmlWriterSettings settings = new XmlWriterSettings { Indent = true, OmitXmlDeclaration = false, Encoding = Encoding.UTF8 };
      using (StringWriterUtf8 text = new StringWriterUtf8(sb))
      using (XmlWriter w = XmlWriter.Create(text, settings)) {
        w.WriteStartDocument();
        w.WriteStartElement("hardwareReport");
        w.WriteAttributeString("format", "ohm-hardware-report");
        w.WriteAttributeString("version", "1");
        w.WriteAttributeString("created", CreatedUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        w.WriteAttributeString("appVersion", AppVersion);
        w.WriteAttributeString("serialNumbers", IncludesSerialNumbers ? "included" : "left out");
        foreach (InventorySection s in Sections) {
          w.WriteStartElement("section");
          w.WriteAttributeString("id", s.Id);
          w.WriteAttributeString("title", s.Title);
          foreach (InventoryDevice d in s.Devices) {
            w.WriteStartElement("device");
            w.WriteAttributeString("name", d.Name);
            w.WriteAttributeString("kind", d.Kind);
            foreach (InventoryGroup g in d.Groups) {
              w.WriteStartElement("group");
              w.WriteAttributeString("title", g.Title);
              foreach (InventoryField f in g.Fields) {
                w.WriteStartElement("field");
                w.WriteAttributeString("label", f.Label);
                w.WriteString(XmlSafe(f.Value));
                w.WriteEndElement();
              }
              w.WriteEndElement();
            }
            w.WriteEndElement();
          }
          w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteEndDocument();
      }
      return sb.ToString();
    }

    /// <summary>Drops characters XML 1.0 cannot hold (hardware strings sometimes carry control bytes).</summary>
    private static string XmlSafe(string value) {
      StringBuilder? sb = null;
      for (int i = 0; i < value.Length; i++) {
        char ch = value[i];
        bool ok = ch == '\t' || ch == '\n' || ch == '\r' || (ch >= 0x20 && ch <= 0xD7FF) || (ch >= 0xE000 && ch <= 0xFFFD) ||
          (char.IsSurrogatePair(value, i));
        if (char.IsHighSurrogate(ch) && char.IsSurrogatePair(value, i)) {
          sb?.Append(ch).Append(value[i + 1]);
          i++;
          continue;
        }
        if (!ok) {
          sb ??= new StringBuilder(value, 0, i, value.Length);
          continue;
        }
        sb?.Append(ch);
      }
      return sb?.ToString() ?? value;
    }

    private sealed class StringWriterUtf8 : StringWriter {
      public StringWriterUtf8(StringBuilder sb) : base(sb, CultureInfo.InvariantCulture) { }
      public override Encoding Encoding => new UTF8Encoding(false);
    }

    // ---- HTML --------------------------------------------------------------------------

    /// <summary>A self-contained page in the Bench style that follows the reader's light or dark setting.</summary>
    public string ToHtml() {
      StringBuilder sb = new StringBuilder();
      ReportHtml.Begin(sb, Tr("Hardware report"), Tr("Hardware report"),
        "OHM Bench " + AppVersion + " · " + ReportHtml.Date(CreatedUtc));

      // A table of contents as chips, so a long report is easy to move through.
      sb.Append("<nav class=\"card small\">");
      bool first = true;
      foreach (InventorySection s in Sections) {
        if (s.Devices.Count == 0)
          continue;
        if (!first)
          sb.Append(' ');
        first = false;
        sb.Append("<a class=\"chip\" style=\"text-decoration:none\" href=\"#").Append(ReportHtml.E(s.Id)).Append("\">")
          .Append(ReportHtml.E(Text(s.Title))).Append("</a>");
      }
      sb.Append("</nav>\n");

      foreach (InventorySection s in Sections) {
        if (s.Devices.Count == 0)
          continue;
        sb.Append("<section class=\"card\" id=\"").Append(ReportHtml.E(s.Id)).Append("\"><h2>").Append(ReportHtml.E(Text(s.Title))).Append("</h2>\n");
        foreach (InventoryDevice d in s.Devices) {
          sb.Append("<h3><span class=\"chip\">").Append(ReportHtml.E(d.Kind)).Append("</span> ").Append(ReportHtml.E(d.Name)).Append("</h3>\n");
          sb.Append("<table>");
          foreach (InventoryGroup g in d.Groups) {
            if (g.Fields.Count == 0)
              continue;
            if (d.Groups.Count > 1)
              sb.Append("<tr><th colspan=\"2\">").Append(ReportHtml.E(Text(g.Title))).Append("</th></tr>");
            foreach (InventoryField f in g.Fields) {
              sb.Append("<tr><td class=\"k\">").Append(ReportHtml.E(Text(f.Label))).Append("</td><td>");
              if (f.IsSerialNumber)
                sb.Append("<code>").Append(ReportHtml.E(f.Text)).Append("</code>");
              else
                sb.Append(ReportHtml.E(f.Text));
              sb.Append("</td></tr>");
            }
          }
          sb.Append("</table>\n");
        }
        sb.Append("</section>\n");
      }

      sb.Append("<footer><p>").Append(ReportHtml.T(IncludesSerialNumbers
        ? Tr("Serial numbers are included because they were asked for. Share this file only with people who need them.")
        : Tr("No user name, computer name or serial numbers are in this report.")))
        .Append(' ').Append(ReportHtml.T(Tr("Made on this PC by OHM Bench; nothing was sent anywhere."))).Append("</p></footer>\n");
      ReportHtml.End(sb);
      return sb.ToString();
    }
  }
}
