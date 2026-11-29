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
using System.Linq;
using System.Text;
using System.Text.Json;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Hardware.Maintenance;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Nothing that identifies one machine or its owner may reach a file the
  /// user can share: Export for AI, Report a problem, the technical report,
  /// SensorDump --report and the diagnostic bundle. The SMBIOS table here is
  /// made up; no test reads this PC's firmware.
  /// </summary>
  public class PrivacyExportTests {

    private const string SystemSerial = "SYSSN-7Q2K9X4";
    private const string BoardSerial = "BRDSN-M81Z3V0";
    private const string BoardAsset = "ASSET-TAG-0042";
    private const string ChassisSerial = "CHSN-P4L7W2";
    private const string CpuSerial = "CPUSN-H6T1R8";
    private const string MemorySerial = "MEMSN-0A1B2C3D";
    private const string OemSecret = "OEM-SECRET-9911";
    private static readonly byte[] Uuid = {
      0x4C, 0x4C, 0x45, 0x44, 0x00, 0x4D, 0x31, 0x10,
      0x80, 0x33, 0xB4, 0xC0, 0x4F, 0x51, 0x34, 0x32 };
    private const string UuidText = "4C4C4544-004D-3110-8033-B4C04F513432";

    private static readonly string[] Identifiers = {
      SystemSerial, BoardSerial, BoardAsset, ChassisSerial, CpuSerial, MemorySerial, OemSecret
    };

    // ---- a fake SMBIOS table ------------------------------------------------

    private static void Structure(List<byte> table, byte type, byte[] formatted, params string[] strings) {
      formatted[0] = type;
      formatted[1] = (byte)formatted.Length;
      table.AddRange(formatted);
      if (strings.Length == 0) {
        table.Add(0);
        table.Add(0);
        return;
      }
      foreach (string s in strings) {
        table.AddRange(Encoding.ASCII.GetBytes(s));
        table.Add(0);
      }
      table.Add(0);
    }

    internal static byte[] FakeTable() {
      List<byte> t = new List<byte>();

      byte[] bios = new byte[0x18];
      bios[0x04] = 1; bios[0x05] = 2;
      Structure(t, 0, bios, "American Megatrends International, LLC.", "F15");

      byte[] system = new byte[0x1B];
      system[0x04] = 1; system[0x05] = 2; system[0x06] = 3; system[0x07] = 4;
      Uuid.CopyTo(system, 0x08);
      system[0x19] = 5; system[0x1A] = 6;
      Structure(t, 1, system, "Gigabyte Technology Co., Ltd.", "B760M GAMING PLUS WIFI DDR4",
        "Default string", SystemSerial, "SKU-B760M", "B760 MB");

      byte[] board = new byte[0x0F];
      board[0x04] = 1; board[0x05] = 2; board[0x06] = 3; board[0x07] = 4; board[0x08] = 5;
      Structure(t, 2, board, "Gigabyte Technology Co., Ltd.", "B760M GAMING PLUS WIFI DDR4",
        "x.x", BoardSerial, BoardAsset);

      byte[] chassis = new byte[0x15];
      chassis[0x04] = 1; chassis[0x07] = 2; chassis[0x08] = 3;
      Structure(t, 3, chassis, "Gigabyte", ChassisSerial, "Default string");

      byte[] cpu = new byte[0x30];
      cpu[0x07] = 1; cpu[0x10] = 2; cpu[0x20] = 3; cpu[0x21] = 4; cpu[0x22] = 5;
      cpu[0x23] = 20; cpu[0x24] = 20; cpu[0x25] = 28;
      cpu[0x12] = 100;
      Structure(t, 4, cpu, "Intel(R) Corporation", "Intel(R) Core(TM) i7-14700KF",
        CpuSerial, "To Be Filled By O.E.M.", "CPU-PART-1");

      byte[] oem = new byte[0x05];
      oem[0x04] = 1;
      Structure(t, 11, oem, OemSecret);

      byte[] memory = new byte[0x28];
      memory[0x0C] = 0x00; memory[0x0D] = 0x40;   // 16384 MB
      memory[0x10] = 1; memory[0x11] = 2; memory[0x12] = 0x1A;
      memory[0x15] = 0x80; memory[0x16] = 0x0C;   // 3200
      memory[0x17] = 3; memory[0x18] = 4; memory[0x19] = 5; memory[0x1A] = 6;
      Structure(t, 17, memory, "DIMM 1", "P0 CHANNEL A", "Corsair", MemorySerial,
        "DIMM1_AssetTag", "CMK32GX4M2E3200C16");

      Structure(t, 127, new byte[4]);
      return t.ToArray();
    }

    private static byte[] TableInReport(string report) {
      int start = report.IndexOf("SMBIOS Table", StringComparison.Ordinal);
      Assert.True(start >= 0, "the report has no raw table");
      StringBuilder base64 = new StringBuilder();
      foreach (string line in report.Substring(start).Split('\n').Skip(1)) {
        string l = line.Trim();
        if (l.StartsWith("`", StringComparison.Ordinal))
          break;                        // the Markdown code fence
        if (l.Length == 0) {
          if (base64.Length > 0)
            break;
          continue;
        }
        base64.Append(l);
      }
      return Convert.FromBase64String(base64.ToString());
    }

    private static bool Contains(byte[] haystack, byte[] needle) {
      for (int i = 0; i + needle.Length <= haystack.Length; i++) {
        int j = 0;
        while (j < needle.Length && haystack[i + j] == needle[j])
          j++;
        if (j == needle.Length)
          return true;
      }
      return false;
    }

    private static void AssertNoIdentifiers(byte[] table) {
      foreach (string id in Identifiers)
        Assert.False(Contains(table, Encoding.ASCII.GetBytes(id)), id + " is in the table");
      Assert.False(Contains(table, Uuid), "the UUID is in the table");
    }

    private static void AssertNoIdentifiers(string text) {
      foreach (string id in Identifiers)
        Assert.DoesNotContain(id, text, StringComparison.OrdinalIgnoreCase);
      Assert.DoesNotContain(UuidText, text, StringComparison.OrdinalIgnoreCase);
      Assert.DoesNotContain(UuidText.Replace("-", ""), text, StringComparison.OrdinalIgnoreCase);
      Assert.DoesNotContain(Convert.ToBase64String(Uuid), text, StringComparison.Ordinal);
    }

    // ---- SMBIOS report ----------------------------------------------------

    [Fact]
    public void TheFakeTableReallyHoldsTheIdentifiers() {
      byte[] raw = FakeTable();
      SMBIOS smbios = new SMBIOS(raw, new Version(3, 5));
      Assert.Equal(SystemSerial, smbios.System.SerialNumber);
      Assert.Equal(BoardSerial, smbios.Board.SerialNumber);
      Assert.Equal(MemorySerial, smbios.MemoryDevices[0].SerialNumber);
      foreach (string id in Identifiers)
        Assert.True(Contains(raw, Encoding.ASCII.GetBytes(id)), id);
      Assert.True(Contains(raw, Uuid));
    }

    [Fact]
    public void TheReportBlanksSerialNumbersAssetTagsAndTheUuid() {
      string report = new SMBIOS(FakeTable(), new Version(3, 5)).GetReport();
      AssertNoIdentifiers(report);
      AssertNoIdentifiers(TableInReport(report));
      Assert.Contains("blanked", report);
    }

    [Fact]
    public void TheBlankedTableStillDecodes() {
      byte[] masked = TableInReport(new SMBIOS(FakeTable(), new Version(3, 5)).GetReport());
      Assert.Equal(FakeTable().Length, masked.Length);
      SMBIOS again = new SMBIOS(masked, new Version(3, 5));
      Assert.Equal("B760M GAMING PLUS WIFI DDR4", again.Board.ProductName);
      Assert.Equal("Gigabyte Technology Co., Ltd.", again.Board.ManufacturerName);
      Assert.Equal("F15", again.BIOS.Version);
      Assert.Equal("Intel(R) Core(TM) i7-14700KF", again.Processor.Version);
      Assert.Equal("CMK32GX4M2E3200C16", again.MemoryDevices[0].PartNumber);
      Assert.Equal(16384, again.MemoryDevices[0].SizeMegabytes);
      Assert.Equal(new string('*', BoardSerial.Length), again.Board.SerialNumber);
      Assert.Equal(new string('*', MemorySerial.Length), again.MemoryDevices[0].SerialNumber);
    }

    [Fact]
    public void SerialNumbersOnlyWithAnExplicitRequest() {
      SMBIOS smbios = new SMBIOS(FakeTable(), new Version(3, 5));
      byte[] full = TableInReport(smbios.GetReport(true));
      Assert.True(Contains(full, Encoding.ASCII.GetBytes(BoardSerial)));
      Assert.True(Contains(full, Uuid));

      using (SMBIOS.IncludeIdentifiersInReports())
        Assert.True(Contains(TableInReport(smbios.GetReport()), Encoding.ASCII.GetBytes(SystemSerial)));
      // The scope ends with the using block.
      AssertNoIdentifiers(TableInReport(smbios.GetReport()));
    }

    [Fact]
    public void MaskingSurvivesATruncatedTable() {
      byte[] raw = FakeTable();
      for (int cut = 1; cut < raw.Length; cut += 7) {
        byte[] part = raw.Take(cut).ToArray();
        byte[] masked = SMBIOS.MaskIdentifiers(part);
        Assert.Equal(part.Length, masked.Length);
      }
      Assert.Null(SMBIOS.MaskIdentifiers(null!));
    }

    // ---- exports ----------------------------------------------------------

    private static readonly PrivacyFilter Jane =
      new PrivacyFilter(@"C:\Users\Jane Doe", "jdoe", "DESKTOP-JD42");

    private static string PrivateReport() {
      return "Open Hardware Monitor Report\n" +
        @"PawnIO modules: C:\Users\Jane Doe\AppData\Local\OpenHardwareMonitor\PawnIOModules" + "\n" +
        @"Settings: D:\Users\jdoe\OHM\OpenHardwareMonitor.config" + "\n" +
        "Host: DESKTOP-JD42, account jdoe, mail jane.doe@example.com\n" +
        "Adapter 00-1A-2B-3C-4D-5E, broker 192.168.1.20:1883, v6 2a02:810d:4b3f:1200:9c1e:2f4a:1b2c:3d4e\n" +
        "Product ID 00330-80000-00000-AA466\n" +
        new SMBIOS(FakeTable(), new Version(3, 5)).GetReport();
    }

    private static readonly string[] PersonalBits = {
      "Jane Doe", "jdoe", "DESKTOP-JD42", "jane.doe@example.com", "00-1A-2B-3C-4D-5E",
      "192.168.1.20", "2a02:810d", "00330-80000-00000-AA466"
    };

    private static DiagnosticSnapshot Capture(PrivacyFilter? privacy) {
      Stub computer = new Stub { Report = PrivateReport() };
      computer.List.Add(new StubHardware(@"NAS of jdoe (\\DESKTOP-JD42\share, C:\Users\Jane Doe\x)"));
      return DiagnosticSnapshot.Capture(computer, new DiagnosticCaptureOptions {
        Privacy = privacy,
        Now = new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero),
        ApplicationInfo = new DiagnosticApplicationInfo { Name = "Test", Version = "1.0.0" },
        SystemInfo = new DiagnosticSystemInfo { OsProductName = "Windows 11 Pro" },
        AccessInfo = new DiagnosticAccessInfo { Tier = AccessTier.Base }
      });
    }

    [Fact]
    public void ExportForAiMarkdownHasNoSerialsNamesOrAddresses() {
      string markdown = DiagnosticMarkdownWriter.ToMarkdown(Capture(Jane));
      AssertNoIdentifiers(markdown);
      AssertNoIdentifiers(TableInReport(markdown));
      foreach (string bit in PersonalBits)
        Assert.DoesNotContain(bit, markdown, StringComparison.OrdinalIgnoreCase);
      Assert.Contains(PrivacyFilter.ProfileToken, markdown);
      Assert.Contains("B760M", markdown);
    }

    [Fact]
    public void ExportForAiJsonHasNoSerialsNamesOrAddressesAndStaysValid() {
      byte[] bytes = DiagnosticJsonWriter.ToUtf8Bytes(Capture(Jane));
      string json = Encoding.UTF8.GetString(bytes);
      using (JsonDocument document = JsonDocument.Parse(bytes)) {
        string report = document.RootElement.GetProperty("report").GetString()!;
        AssertNoIdentifiers(report);
        AssertNoIdentifiers(TableInReport(report));
        foreach (string bit in PersonalBits)
          Assert.DoesNotContain(bit, report, StringComparison.OrdinalIgnoreCase);
        string name = document.RootElement.GetProperty("hardware")[0].GetProperty("name").GetString()!;
        Assert.DoesNotContain("Jane", name);
        Assert.DoesNotContain("jdoe", name);
        Assert.DoesNotContain("DESKTOP-JD42", name);
      }
      foreach (string bit in PersonalBits)
        Assert.DoesNotContain(bit, json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WrittenFilesAreScrubbed() {
      string dir = Path.Combine(Path.GetTempPath(), "ohm-privacy-" + Guid.NewGuid().ToString("N"));
      try {
        DiagnosticExportResult result = DiagnosticExporter.WriteFiles(Capture(Jane), dir);
        foreach (string path in new[] { result.MarkdownPath, result.JsonPath }) {
          string text = File.ReadAllText(path);
          AssertNoIdentifiers(text);
          foreach (string bit in PersonalBits)
            Assert.DoesNotContain(bit, text, StringComparison.OrdinalIgnoreCase);
        }
      } finally {
        try { Directory.Delete(dir, true); } catch (IOException) { }
      }
    }

    [Fact]
    public void ACaptureWithoutAFilterUsesTheCurrentAccount() {
      Assert.Same(PrivacyFilter.Current, Capture(null).Privacy);
    }

    [Fact]
    public void SerialsStayOutEvenWithoutAPrivacyFilter() {
      // The raw table is blanked at the source, not by the text filter.
      string markdown = DiagnosticMarkdownWriter.ToMarkdown(Capture(PrivacyFilter.None));
      AssertNoIdentifiers(markdown);
      AssertNoIdentifiers(TableInReport(markdown));
    }

    // ---- the filter itself -------------------------------------------------

    [Theory]
    [InlineData("Intel")]
    [InlineData("AMD")]
    [InlineData("Admin")]
    [InlineData("Core")]
    [InlineData("Fan")]
    public void AnAccountNamedLikeAHardwareWordLeavesHardwareNamesAlone(string user) {
      PrivacyFilter filter = new PrivacyFilter(@"C:\Users\" + user, user, "DESKTOP-X1");
      Assert.Equal("Intel Core i7-14700KF, AMD Radeon, Fan #1",
        filter.Scrub("Intel Core i7-14700KF, AMD Radeon, Fan #1"));
      // The profile path is still replaced.
      Assert.Equal(PrivacyFilter.ProfileToken + @"\Documents",
        filter.Scrub(@"C:\Users\" + user + @"\Documents"));
    }

    [Fact]
    public void AnOrdinaryAccountNameIsStillReplaced() {
      PrivacyFilter filter = new PrivacyFilter(@"C:\Users\Jane", "Jane", "DESKTOP-X1");
      Assert.Equal("by " + PrivacyFilter.UserNameToken + " on " + PrivacyFilter.ComputerNameToken,
        filter.Scrub("by Jane on DESKTOP-X1"));
    }

    [Theory]
    [InlineData("MAC 00:1A:2B:3C:4D:5E.", "MAC %MAC%.")]
    [InlineData("MAC 00-1a-2b-3c-4d-5e", "MAC %MAC%")]
    [InlineData("from 192.168.1.20", "from %IP%")]
    [InlineData("to 10.0.0.5:1883 failed", "to %IP%:1883 failed")]
    [InlineData("(203.0.113.7:443)", "(%IP%:443)")]
    [InlineData("v6 fe80::1c2b:3a4d:5e6f:7a8b%12 up", "v6 %IP% up")]
    [InlineData("2001:db8:85a3:0:0:8a2e:370:7334", "%IP%")]
    [InlineData("ID 00330-80000-00000-AA466", "ID %PRODUCTID%")]
    public void AddressesAndProductIdsAreMasked(string input, string expected) {
      Assert.Equal(expected, Jane.Scrub(input));
    }

    [Theory]
    [InlineData("Version 1.0.0.0")]
    [InlineData("PawnIO 2.2.0.0")]
    [InlineData("Windows 10.0.26300.1234")]
    [InlineData("listening on 127.0.0.1:8085")]
    [InlineData("bound to 0.0.0.0")]
    [InlineData("at 12:30:45 and ::1")]
    [InlineData("SHA-256 9F86D081884C7D659A2FEAA0C55AD015A3BF4F1B2B0B822CD15D6C15B0F00A08")]
    [InlineData("{0D2E9C6B-3F4A-4E1B-9C1D-2B3A4C5D6E7F}")]
    public void VersionsTimesLoopbackAndHashesStay(string text) {
      Assert.Equal(text, Jane.Scrub(text));
    }

    [Fact]
    public void ScrubJsonHandlesEscapedPaths() {
      string json = "{\"path\":\"C:\\\\Users\\\\Jane Doe\\\\AppData\",\"n\":1.50,\"list\":[\"jdoe\",true,null]}";
      string clean = Encoding.UTF8.GetString(Jane.ScrubJson(Encoding.UTF8.GetBytes(json), false));
      Assert.Equal("{\"path\":\"%USERPROFILE%\\\\AppData\",\"n\":1.50,\"list\":[\"%USERNAME%\",true,null]}", clean);
    }

    [Fact]
    public void ScrubLinesKeepsLineBreaks() {
      Assert.Equal("a %USERNAME%\r\nb\n%COMPUTERNAME%", Jane.ScrubLines("a jdoe\r\nb\nDESKTOP-JD42"));
    }

    // ---- stubs ------------------------------------------------------------

    private sealed class StubHardware : IHardware {
      public StubHardware(string name) { Name = name; }
      public string Name { get; set; }
      public Identifier Identifier { get; } = new Identifier("stub", "0");
      public HardwareType HardwareType { get { return HardwareType.Mainboard; } }
      public string GetReport() { return ""; }
      public void Update() { }
      public IHardware[] SubHardware { get { return Array.Empty<IHardware>(); } }
      public IHardware Parent { get { return null!; } }
      public ISensor[] Sensors { get { return Array.Empty<ISensor>(); } }
      public event SensorEventHandler SensorAdded { add { } remove { } }
      public event SensorEventHandler SensorRemoved { add { } remove { } }
      public void Accept(IVisitor visitor) { }
      public void Traverse(IVisitor visitor) { }
    }

    private sealed class Stub : IComputer {
      public List<IHardware> List { get; } = new List<IHardware>();
      public IHardware[] Hardware { get { return List.ToArray(); } }
      public bool MainboardEnabled { get { return true; } }
      public bool CPUEnabled { get { return true; } }
      public bool RAMEnabled { get { return true; } }
      public bool GPUEnabled { get { return true; } }
      public bool FanControllerEnabled { get { return true; } }
      public bool HDDEnabled { get { return true; } }
      public string Report { get; set; } = "";
      public string GetReport() { return Report; }
      public event HardwareEventHandler HardwareAdded { add { } remove { } }
      public event HardwareEventHandler HardwareRemoved { add { } remove { } }
      public void Accept(IVisitor visitor) { }
      public void Traverse(IVisitor visitor) { }
    }
  }
}
