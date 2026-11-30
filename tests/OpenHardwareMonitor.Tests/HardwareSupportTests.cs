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
using System.Text.RegularExpressions;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Reports;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>"What is supported on this PC": matching parts against the support list of docs/HARDWARE.md.</summary>
  public class HardwareSupportTests {

    private static SupportInput Part(HardwareType type, string name, string id = "", params SupportInput[] subs) {
      return new SupportInput { Type = type, Name = name, Identifier = id, Subs = subs };
    }

    [Theory]
    [InlineData(HardwareType.CPU, "Intel Core i7-14700KF", true)]
    [InlineData(HardwareType.CPU, "Intel(R) Core(TM) i7-14700KF", true)]
    [InlineData(HardwareType.CPU, "Intel Core i7-14700K", false)]
    [InlineData(HardwareType.CPU, "Intel Core i9-14700KF", false)]
    [InlineData(HardwareType.GpuNvidia, "NVIDIA GeForce RTX 3070", true)]
    [InlineData(HardwareType.GpuNvidia, "NVIDIA GeForce RTX 3070 Ti", false)]
    [InlineData(HardwareType.GpuNvidia, "NVIDIA GeForce RTX 3070 SUPER", false)]
    [InlineData(HardwareType.GpuNvidia, "NVIDIA GeForce RTX 30700", false)]
    [InlineData(HardwareType.GpuNvidia, "NVIDIA GeForce RTX 3070 Laptop GPU", false)]
    [InlineData(HardwareType.HDD, "Samsung SSD 990 PRO 2TB", true)]
    [InlineData(HardwareType.HDD, "Samsung SSD 990 PRO with Heatsink 4TB", true)]
    [InlineData(HardwareType.HDD, "Samsung SSD 990 EVO Plus 2TB", false)]
    [InlineData(HardwareType.HDD, "Samsung SSD 9100 PRO 2TB", false)]
    [InlineData(HardwareType.Mainboard, "Gigabyte B760M GAMING PLUS WIFI DDR4", true)]
    [InlineData(HardwareType.Mainboard, "Gigabyte B760M GAMING PLUS WIFI", false)]
    [InlineData(HardwareType.SuperIO, "ITE IT8689E", true)]
    [InlineData(HardwareType.SuperIO, "ITE IT8688E", false)]
    public void VerifiedModelsMatchWholeWordsOnly(HardwareType type, string name, bool verified) {
      Assert.Equal(verified, HardwareSupportList.VerifiedModel(type, name) != null);
    }

    [Fact]
    public void AVerifiedModelOnlyCountsForItsOwnKindOfPart() {
      // A board named after the chip is not the chip.
      Assert.Null(HardwareSupportList.VerifiedModel(HardwareType.Mainboard, "ITE IT8689E"));
      Assert.Null(HardwareSupportList.VerifiedModel(HardwareType.GpuAti, "RTX 3070"));
    }

    [Theory]
    [InlineData("ITE IT8686E", "IT8686E")]
    [InlineData("Nuvoton NCT6687D-R", "NCT6687DR")]
    [InlineData("Nuvoton NCT6687D", "NCT6687D")]
    [InlineData("Nuvoton NCT6796D-S", "NCT6796DS")]
    [InlineData("Nuvoton NCT6102D/NCT6104D/NCT6106D", "NCT6102D")]
    [InlineData("ITE IT8791E/IT8792E/IT8795E", "IT8791E")]
    [InlineData("Fintek F71869A/F71811", "F71811")]
    [InlineData("Winbond W83627DHG-P", "W83627DHG-P")]
    [InlineData("Winbond W83627DHG", "W83627DHG")]
    [InlineData("Asus ATK0110", "ATK0110")]
    public void SensorChipsAreRecognisedByTheirModel(string name, string chip) {
      Assert.Equal(HardwareSupportList.Normalize(chip), HardwareSupportList.Normalize(HardwareSupportList.RecognisedChip(name)!));
    }

    [Theory]
    [InlineData("Unknown")]
    [InlineData("ITE IT9999E")]
    [InlineData("Nuvoton NCT6687")]
    public void UnknownChipsAreNotRecognised(string name) {
      Assert.Null(HardwareSupportList.RecognisedChip(name));
    }

    [Fact]
    public void EachPartGetsItsLevelReadsAndAccess() {
      List<SupportInput> parts = new List<SupportInput> {
        Part(HardwareType.CPU, "Intel Core i7-14700KF", "/intelcpu/0"),
        Part(HardwareType.CPU, "AMD Ryzen 7 7800X3D", "/amdcpu/0"),
        Part(HardwareType.GpuNvidia, "NVIDIA GeForce RTX 4070", "/gpu-nvidia/0"),
        Part(HardwareType.GpuAti, "AMD Radeon RX 7800 XT", "/gpu-ati/0"),
        Part(HardwareType.Mainboard, "ASUS PRIME B650-PLUS", "/mainboard", Part(HardwareType.SuperIO, "Nuvoton NCT6799D", "/lpc/nct6799d")),
        Part(HardwareType.Mainboard, "Gigabyte B760M GAMING PLUS WIFI DDR4", "/mainboard", Part(HardwareType.SuperIO, "ITE IT8689E", "/lpc/it8689e")),
        Part(HardwareType.Mainboard, "Some Board", "/mainboard"),
        Part(HardwareType.HDD, "Samsung SSD 990 PRO 2TB", "/nvme/0"),
        Part(HardwareType.HDD, "WDC WD40EFRX", "/hdd/1"),
        Part(HardwareType.Psu, "Corsair RM850i", "/psu/corsair/0"),
        Part(HardwareType.RAM, "Corsair CMK32GX4M2E3200C16 (DIMM #1)", "/ram/dimm/0"),
      };
      List<CoverageRow> coverage = new List<CoverageRow> {
        new CoverageRow { Part = "Intel Core i7-14700KF", Kind = "CPU", Measured = new[] { "Clocks", "Loads" },
          Unsupported = new[] { "Temperatures", "Power" } },
        new CoverageRow { Part = "Samsung SSD 990 PRO 2TB", Kind = "SSD", Measured = new[] { "Levels", "Temperatures" },
          Calibrated = new[] { "Throughput" } },
        new CoverageRow { Part = "Corsair CMK32GX4M2E3200C16 (DIMM #1)", Kind = "RAM", Measured = new[] { "Temperatures", "Timings" },
          Unsupported = new[] { "Loads" } }
      };
      List<PartSupport> s = HardwareSupport.Build(parts, coverage, AccessTier.Base);
      Assert.Equal(parts.Count, s.Count);

      Assert.Equal(SupportLevel.Verified, s[0].Level);
      Assert.Equal("CPU", s[0].Kind);
      Assert.Equal(new[] { "Clocks", "Loads" }, s[0].Reads);
      Assert.Equal(new[] { "Temperatures", "Power" }, s[0].Missing);
      Assert.True(s[0].NeedsDeepAccess);
      Assert.Contains("PawnIO and administrator rights", s[0].Access);

      Assert.Equal(SupportLevel.Recognised, s[1].Level);
      Assert.Contains("AMD", s[1].Basis);
      Assert.Equal(SupportLevel.Recognised, s[2].Level);
      Assert.Contains("NVAPI", s[2].Basis);
      Assert.False(s[2].NeedsDeepAccess);
      Assert.Contains("ADL", s[3].Basis);

      // Boards: through their chip; the verified chip on an unverified board stays "recognised".
      Assert.Equal(SupportLevel.Recognised, s[4].Level);
      Assert.Equal(SupportLevel.Recognised, Assert.Single(s[4].Chips).Level);
      Assert.Equal(SupportLevel.Verified, s[5].Level);
      Assert.Equal(SupportLevel.Verified, Assert.Single(s[5].Chips).Level);
      Assert.Equal(SupportLevel.Unlisted, s[6].Level);
      Assert.Contains("No sensor chip", s[6].Basis);

      Assert.Equal(SupportLevel.Verified, s[7].Level);
      Assert.Equal(new[] { "Levels", "Temperatures", "Throughput" }, s[7].Reads);
      Assert.Contains("no driver or administrator", s[7].Access);
      Assert.Contains("SMART", s[8].Basis);
      Assert.Equal(SupportLevel.Recognised, s[9].Level);
      // A memory module: no "load" missing, and nothing flagged when its temperatures are read.
      Assert.Empty(s[10].Missing);
      Assert.False(s[10].NeedsDeepAccess);
      // A board without PawnIO shows what it needs, but is only flagged when readings are missing.
      Assert.False(s[4].NeedsDeepAccess);

      // With PawnIO on, nothing is flagged as needing it.
      List<PartSupport> deep = HardwareSupport.Build(parts, coverage, AccessTier.Deep);
      Assert.All(deep, p => Assert.False(p.NeedsDeepAccess));
      Assert.Contains("which is on", deep[0].Access);
    }

    [Fact]
    public void ABoardWithAVerifiedChipButAnotherNameIsOnlyRecognised() {
      List<PartSupport> s = HardwareSupport.Build(new[] {
        Part(HardwareType.Mainboard, "Gigabyte Z790 AORUS ELITE AX", "/mainboard", Part(HardwareType.SuperIO, "ITE IT8689E", "/lpc/it8689e"))
      }, Array.Empty<CoverageRow>(), AccessTier.Base);
      Assert.Equal(SupportLevel.Recognised, s[0].Level);
      Assert.Contains("chip is verified", s[0].Basis);
    }

    private static string RepoFile(string relative) {
      DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
      while (dir != null && !File.Exists(Path.Combine(dir.FullName, "OpenHardwareMonitor.slnx")))
        dir = dir.Parent;
      Assert.NotNull(dir);
      return File.ReadAllText(Path.Combine(dir!.FullName, relative));
    }

    [Fact]
    public void TheEmbeddedListFollowsDocsHardware() {
      string doc = RepoFile(Path.Combine("docs", "HARDWARE.md"));
      // Every chip the document names is in the embedded list ("x" for a digit).
      int start = doc.IndexOf("### Motherboard sensor chips", StringComparison.Ordinal);
      int end = doc.IndexOf("### Embedded controllers", StringComparison.Ordinal);
      Assert.True(start > 0 && end > start);
      string chipsSection = doc.Substring(start, end - start);
      MatchCollection chips = Regex.Matches(chipsSection, @"\b(IT8\w+|NCT\w+|F718\w+|W83\w+(?:-[A-Z])?|ATK0110)\b");
      Assert.True(chips.Count > 60);
      foreach (Match m in chips) {
        string model = m.Value;
        // "IT879xE" and "NCT610x" stand for a digit; the list writes them out.
        Regex pattern = new Regex("^" + HardwareSupportList.Normalize(model).Replace("X", "[0-9]") + (model.EndsWith("x") ? "" : "$"));
        bool listed = HardwareSupportList.Chips.Any(c => pattern.IsMatch(HardwareSupportList.Normalize(c)));
        Assert.True(listed, model + " is in docs/HARDWARE.md but not in HardwareSupportList.Chips");
      }
      // Every verified model is named in the verified table.
      string verified = doc.Substring(0, doc.IndexOf("## Recognised", StringComparison.Ordinal));
      foreach ((HardwareType _, string model) in HardwareSupportList.Verified)
        Assert.Contains(model, verified);
    }
  }
}
