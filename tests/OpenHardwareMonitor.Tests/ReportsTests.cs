/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using OpenHardwareMonitor.Collections;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Reports;
using OpenHardwareMonitor.Hardware.Stress;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Hardware report, PC health report (verdict rules, checksum, files),
  /// comparison, diagnostic bundle and the Trust Center words. Built from
  /// stub hardware, never from this PC's firmware.
  /// </summary>
  public class ReportsTests {

    // ---- stubs -------------------------------------------------------------------

    internal sealed class StubSensor : ISensor {
      private readonly StubHardware hardware;
      public StubSensor(StubHardware hardware, string name, SensorType type, int index, float? value) {
        this.hardware = hardware;
        Name = name;
        SensorType = type;
        Index = index;
        Value = value;
      }
      public IHardware Hardware => hardware;
      public SensorType SensorType { get; }
      public Identifier Identifier => new Identifier(hardware.Identifier, SensorType.ToString().ToLowerInvariant(),
        Index.ToString(CultureInfo.InvariantCulture));
      public string Name { get; set; }
      public int Index { get; }
      public bool IsDefaultHidden => false;
      public IReadOnlyArray<IParameter> Parameters => new ReadOnlyArray<IParameter>(Array.Empty<IParameter>());
      public float? Value { get; set; }
      public float? Min => Value;
      public float? Max => Value;
      public void ResetMin() { }
      public void ResetMax() { }
      public List<SensorValue> History { get; } = new List<SensorValue>();
      public IEnumerable<SensorValue> Values => History;
      public IControl Control => null!;
      public void Accept(IVisitor visitor) { }
      public void Traverse(IVisitor visitor) { }
    }

    internal class StubHardware : IHardware {
      private readonly List<ISensor> sensors = new List<ISensor>();
      private readonly List<IHardware> children = new List<IHardware>();
      public StubHardware(string name, HardwareType type, params string[] id) {
        Name = name;
        HardwareType = type;
        Identifier = new Identifier(id);
      }
      public string Name { get; set; }
      public Identifier Identifier { get; }
      public HardwareType HardwareType { get; }
      public string GetReport() => "";
      public void Update() { }
      public IHardware[] SubHardware => children.ToArray();
      public IHardware Parent => null!;
      public ISensor[] Sensors => sensors.ToArray();
      public event SensorEventHandler SensorAdded { add { } remove { } }
      public event SensorEventHandler SensorRemoved { add { } remove { } }
      public void Accept(IVisitor visitor) { }
      public void Traverse(IVisitor visitor) { }
      public StubSensor Add(string name, SensorType type, float? value) {
        StubSensor s = new StubSensor(this, name, type, sensors.Count(x => x.SensorType == type), value);
        sensors.Add(s);
        return s;
      }
      public void AddChild(IHardware child) => children.Add(child);
    }

    internal sealed class StubSpecsHardware : StubHardware, IHardwareSpecs {
      private readonly List<HardwareSpec> specs = new List<HardwareSpec>();
      public StubSpecsHardware(string name, HardwareType type, params string[] id) : base(name, type, id) { }
      public StubSpecsHardware Spec(string group, string label, string value) {
        specs.Add(new HardwareSpec(group, label, value));
        return this;
      }
      public IReadOnlyList<HardwareSpec> GetSpecs() => specs;
    }

    internal sealed class StubComputer : IComputer {
      public List<IHardware> List { get; } = new List<IHardware>();
      public IHardware[] Hardware => List.ToArray();
      public bool MainboardEnabled => true;
      public bool CPUEnabled => true;
      public bool RAMEnabled => true;
      public bool GPUEnabled => true;
      public bool FanControllerEnabled => true;
      public bool HDDEnabled => true;
      public string GetReport() => "";
      public event HardwareEventHandler HardwareAdded { add { } remove { } }
      public event HardwareEventHandler HardwareRemoved { add { } remove { } }
      public void Accept(IVisitor visitor) { }
      public void Traverse(IVisitor visitor) { }
    }

    // ---- fixtures ----------------------------------------------------------------

    private static readonly DateTime Now = new DateTime(2026, 11, 29, 18, 30, 0, DateTimeKind.Utc);

    /// <summary>A user and computer name that must never reach a report.</summary>
    private const string UserName = "Kristjan";
    private const string ComputerName = "KRISTJAN-PC";

    private static readonly PrivacyFilter Privacy = new PrivacyFilter(@"C:\Users\" + UserName, UserName, ComputerName);

    internal static StubComputer TestPc(string gpuName = "NVIDIA GeForce RTX 3070") {
      StubComputer pc = new StubComputer();
      StubSpecsHardware board = new StubSpecsHardware("Gigabyte B760M GAMING PLUS WIFI DDR4", HardwareType.Mainboard, "mainboard");
      board.Spec("Board", "Manufacturer", "Gigabyte").Spec("Board", "Model", "B760M GAMING PLUS WIFI DDR4")
        .Spec("Firmware", "BIOS version", "F14").Spec("Sensor chips", "Chip 1", "ITE IT8689E");
      pc.List.Add(board);
      StubSpecsHardware cpu = new StubSpecsHardware("Intel Core i7-14700KF", HardwareType.CPU, "intelcpu", "0");
      cpu.Spec("Identification", "Vendor", "Intel").Spec("Identification", "Cores", "20 (8 P + 12 E)")
        .Spec("Identification", "Threads", "28").Spec("Limits", "TjMax", "100 °C");
      cpu.Add("CPU Package", SensorType.Temperature, 41);
      cpu.Add("CPU Total", SensorType.Load, 7);
      pc.List.Add(cpu);
      StubHardware ram = new StubHardware("Generic Memory", HardwareType.RAM, "ram");
      ram.Add("Used Memory", SensorType.Data, 12);
      ram.Add("Available Memory", SensorType.Data, 19.8f);
      ram.Add("Memory", SensorType.Load, 38);
      pc.List.Add(ram);
      StubHardware gpu = new StubHardware(gpuName, HardwareType.GpuNvidia, "gpu-nvidia", "0");
      gpu.Add("GPU Core", SensorType.Temperature, 38);
      gpu.Add("GPU Memory Total", SensorType.SmallData, 8192);
      pc.List.Add(gpu);
      StubSpecsHardware drive = new StubSpecsHardware("Samsung SSD 990 PRO 2TB", HardwareType.HDD, "nvme", "0");
      drive.Spec("Drive", "Model", "Samsung SSD 990 PRO 2TB").Spec("Drive", "Firmware", "4B2QJXD7");
      drive.Add("Temperature", SensorType.Temperature, 36);
      drive.Add("Remaining Life", SensorType.Level, 99);
      pc.List.Add(drive);
      // A user who renamed a part after themselves.
      StubHardware net = new StubHardware(UserName + "'s Wi-Fi on " + ComputerName, HardwareType.Network, "nic", "0");
      pc.List.Add(net);
      return pc;
    }

    internal static InventoryOptions Options(bool serials = false) {
      InventoryOptions o = new InventoryOptions {
        IncludeSerialNumbers = serials,
        NowUtc = Now,
        AppVersion = "1.0.0",
        Privacy = Privacy,
        System = new DiagnosticSystemInfo {
          OsProductName = "Windows 11 Pro", OsDisplayVersion = "25H2", OsBuild = "26200.1",
          OsArchitecture = "X64", ProcessArchitecture = "X64", Uptime = TimeSpan.FromHours(30),
          LogicalProcessors = 28, IsElevated = false, DotNetRuntime = ".NET 10.0.0"
        },
        Access = new DiagnosticAccessInfo { Tier = AccessTier.Base, UnavailableReason = "PawnIO is not installed." },
        GraphicsAdapters = new[] {
          new GraphicsAdapterFacts {
            Name = "NVIDIA GeForce RTX 3070", VendorId = 0x10DE, DedicatedMemoryBytes = 8L << 30,
            DriverVersion = "32.0.15.8180", DriverDate = new DateTime(2026, 10, 1), LinkGeneration = 1, LinkWidth = 16,
            MaxLinkGeneration = 4, MaxLinkWidth = 16
          }
        },
        InstructionSets = new[] { "SSE4.2", "AVX2", "FMA3" },
        Caches = new[] { new CacheFacts { Level = 3, Type = "Unified", SizeBytes = 33L << 20, Count = 1 } },
        Bios = ("F14", "2025-06-10")
      };
      if (serials)
        o.Serials = new SerialNumbers { System = "SYS-SERIAL-123", Board = "BOARD-SERIAL-456" };
      return o;
    }

    // ---- inventory ---------------------------------------------------------------

    [Fact]
    public void InventoryListsEveryPartFromItsSpecSheetAndWindows() {
      InventoryReport r = InventoryBuilder.Build(TestPc(), Options());
      Assert.Equal("Windows 11 Pro", r.Find("system")!.Devices[0].Find("Windows"));
      InventoryDevice board = Assert.Single(r.Find("board")!.Devices);
      Assert.Equal("F14", board.Find("BIOS version"));
      Assert.Equal("2025-06-10", board.Find("BIOS date"));
      InventoryDevice cpu = Assert.Single(r.Find("cpu")!.Devices);
      Assert.Equal("20 (8 P + 12 E)", cpu.Find("Cores"));
      Assert.Equal("100 °C", cpu.Find("TjMax"));
      Assert.Equal("SSE4.2, AVX2, FMA3", cpu.Find("Supported"));
      Assert.Equal("33 MB", cpu.Find("L3 unified"));
      InventoryDevice gpu = Assert.Single(r.Find("gpu")!.Devices);
      Assert.Equal("8 GB", gpu.Find("Video memory"));
      Assert.Equal("32.0.15.8180", gpu.Find("Driver"));
      Assert.Equal("PCIe 4.0 x16", gpu.Find("Link supported"));
      Assert.StartsWith("PCIe 1.1 x16 (", gpu.Find("Link now"));
      InventoryDevice drive = Assert.Single(r.Find("storage")!.Devices);
      Assert.Equal("SATA", drive.Find("Interface")); // a stub drive is not an NVMe device
      Assert.Equal("99 %", drive.Find("Life remaining"));
      Assert.StartsWith("Basic", r.Find("access")!.Devices[0].Find("Access"));
    }

    [Fact]
    public void InventoryHasNoPersonalDataOrSerialsByDefault() {
      InventoryReport r = InventoryBuilder.Build(TestPc(), Options());
      Assert.False(r.IncludesSerialNumbers);
      Assert.DoesNotContain(r.AllFields(), f => f.IsSerialNumber);
      foreach (string text in new[] { r.ToHtml(), r.ToCsv(), r.ToXml(), r.ToSummary() }) {
        Assert.DoesNotContain(UserName, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(ComputerName, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SERIAL-", text, StringComparison.Ordinal);
      }
      Assert.Contains(PrivacyFilter.UserNameToken, r.ToCsv());
      Assert.Contains("No user name, computer name or serial numbers", r.ToHtml());
    }

    [Fact]
    public void SerialNumbersOnlyWhenAskedFor() {
      InventoryReport r = InventoryBuilder.Build(TestPc(), Options(serials: true));
      Assert.True(r.IncludesSerialNumbers);
      Assert.Equal(2, r.AllFields().Count(f => f.IsSerialNumber));
      Assert.Contains("BOARD-SERIAL-456", r.ToHtml());
      Assert.Contains("Serial numbers are included", r.ToHtml());
    }

    [Fact]
    public void InventoryExportsAreWellFormed() {
      InventoryReport r = InventoryBuilder.Build(TestPc(), Options());
      XDocument xml = XDocument.Parse(r.ToXml());
      Assert.Equal("hardwareReport", xml.Root!.Name.LocalName);
      Assert.Contains(xml.Descendants("field"), f => (string?)f.Attribute("label") == "BIOS version" && f.Value == "F14");
      string[] lines = r.ToCsv().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
      Assert.Equal("Section,Device,Group,Field,Value", lines[0]);
      Assert.Contains(lines, l => l.StartsWith("Processor,Intel Core i7-14700KF,Limits,TjMax,", StringComparison.Ordinal));
      string html = r.ToHtml();
      Assert.Contains("prefers-color-scheme:dark", html);
      Assert.DoesNotContain("<script", html);
      Assert.DoesNotContain("http://", html.Replace("http://www.w3.org", ""));
      string summary = r.ToSummary();
      Assert.Contains("Processor: Intel Core i7-14700KF", summary);
      Assert.Contains("BIOS: F14, 2025-06-10", summary);
    }

    [Fact]
    public void CsvNeutralisesFormulasAndQuotes() {
      Assert.Equal("'=1+1", InventoryReport.Csv("=1+1"));
      Assert.Equal("\"a,b\"", InventoryReport.Csv("a,b"));
      Assert.Equal("\"say \"\"hi\"\"\"", InventoryReport.Csv("say \"hi\""));
    }

    [Fact]
    public void ExtraAdaptersWithoutSensorsStillAppear() {
      InventoryOptions o = Options();
      o.GraphicsAdapters = new[] {
        o.GraphicsAdapters![0],
        new GraphicsAdapterFacts { Name = "Intel UHD Graphics 770", VendorId = 0x8086, Integrated = true, DedicatedMemoryBytes = 128L << 20 }
      };
      InventoryReport r = InventoryBuilder.Build(TestPc(), o);
      Assert.Equal(2, r.Find("gpu")!.Devices.Count);
      Assert.Equal("Integrated", r.Find("gpu")!.Devices[1].Find("Type"));
    }

    // ---- health report -----------------------------------------------------------

    internal static HealthReport Health(IReadOnlyList<StressRunRecord>? runs = null, IReadOnlyList<BenchmarkResult>? benchmarks = null,
      IReadOnlyList<WindowsErrorRecord>? errors = null, IReadOnlyList<BatteryFacts>? batteries = null, DateTime? now = null,
      StubComputer? pc = null) {
      StubComputer computer = pc ?? TestPc();
      return HealthReportBuilder.Build(new HealthReportInput {
        NowUtc = now ?? Now,
        AppVersion = "1.0.0",
        Id = "HR-2026-TEST-0001",
        Inventory = InventoryBuilder.Build(computer, Options()),
        Coverage = SensorCoverage.Build(computer, null, AccessTier.Base),
        Runs = runs,
        Benchmarks = benchmarks,
        WindowsErrors = errors,
        Batteries = batteries
      });
    }

    private static StressRunRecord Run(DateTime start, StressOutcome outcome, double minutes, int errors = 0, int whea = 0) {
      return new StressRunRecord {
        StartedUtc = start, Kind = StressKind.Cpu, Intensity = StressIntensity.Medium,
        PlannedDuration = TimeSpan.FromMinutes(minutes), ActualDuration = TimeSpan.FromMinutes(minutes),
        Outcome = outcome, Errors = errors, WheaErrors = whea, CpuName = "Intel Core i7-14700KF"
      };
    }

    [Fact]
    public void ReportWithoutDataSaysSoInsteadOfGuessing() {
      HealthReport r = Health();
      Assert.Equal(HealthVerdict.NotEnoughData, r.Overall);
      Assert.All(r.Items, i => Assert.NotEqual(HealthVerdict.Problem, i.Verdict));
      HealthItem stability = r.Items.Single(i => i.Area == "Stability");
      Assert.Equal(HealthConfidence.None, stability.Confidence);
      Assert.Contains("No stability test", stability.Headline);
      Assert.NotEmpty(stability.Limits);
    }

    [Fact]
    public void AFewGoodChecksDoNotMakeAGoodPc() {
      HealthReport one = Health(errors: new List<WindowsErrorRecord>());
      Assert.Equal(HealthVerdict.Good, one.Items.Single(i => i.Area == "Windows errors").Verdict);
      Assert.Equal(HealthVerdict.NotEnoughData, one.Overall);
      Assert.StartsWith("Too little data yet for an overall verdict: 1 check good", one.OverallText);

      BenchmarkResult B(int daysAgo) => new BenchmarkResult {
        TimeUtc = Now.AddDays(-daysAgo), CpuName = "Intel Core i7-14700KF", CpuSingleThreadScore = 1000, CpuMultiThreadScore = 10000
      };
      HealthReport three = Health(runs: new[] { Run(Now.AddDays(-1), StressOutcome.Passed, 60) },
        benchmarks: new[] { B(0), B(3), B(9) }, errors: new List<WindowsErrorRecord>());
      Assert.Equal(3, three.Items.Count(i => i.Verdict == HealthVerdict.Good));
      Assert.Equal(HealthVerdict.Good, three.Overall);
      Assert.Contains("without enough data yet", three.OverallText);
    }

    [Fact]
    public void EveryVerdictCarriesLimitsAndProblemsCarryEvidence() {
      HealthReport r = Health(runs: new[] { Run(Now.AddDays(-1), StressOutcome.Failed, 12, errors: 3) },
        errors: new[] { new WindowsErrorRecord { TimeUtc = Now.AddDays(-2), Kind = WindowsErrorKind.HardwareError, Level = 2, EventId = 18 },
          new WindowsErrorRecord { TimeUtc = Now.AddDays(-3), Kind = WindowsErrorKind.HardwareError, Level = 2, EventId = 18 } });
      foreach (HealthItem item in r.Items.Where(i => i.Verdict != HealthVerdict.NotEnoughData)) {
        Assert.False(string.IsNullOrWhiteSpace(item.Limits), item.Name);
        Assert.NotEqual(HealthConfidence.None, item.Confidence);
      }
      foreach (HealthItem p in r.Problems)
        Assert.NotEmpty(p.Evidence);
      Assert.Equal(HealthVerdict.Problem, r.Overall);
    }

    [Fact]
    public void AFailedTestIsAProblemWithHighConfidence() {
      HealthReport r = Health(runs: new[] { Run(Now.AddDays(-1), StressOutcome.Failed, 5, errors: 1) });
      HealthItem s = r.Items.Single(i => i.Area == "Stability");
      Assert.Equal(HealthVerdict.Problem, s.Verdict);
      Assert.Equal(HealthConfidence.High, s.Confidence);
    }

    [Fact]
    public void ShortPassingTestsGiveOnlyLowConfidence() {
      HealthReport r = Health(runs: new[] { Run(Now.AddDays(-1), StressOutcome.Passed, 3) });
      HealthItem s = r.Items.Single(i => i.Area == "Stability");
      Assert.Equal(HealthVerdict.Good, s.Verdict);
      Assert.Equal(HealthConfidence.Low, s.Confidence);
      r = Health(runs: new[] { Run(Now.AddDays(-1), StressOutcome.Passed, 30), Run(Now.AddDays(-5), StressOutcome.Passed, 30) });
      Assert.Equal(HealthConfidence.High, r.Items.Single(i => i.Area == "Stability").Confidence);
    }

    [Fact]
    public void ALowConfidenceProblemIsShownAsOneToWatch() {
      HealthItem item = new HealthItem { Verdict = HealthVerdict.Problem, Confidence = HealthConfidence.Low };
      HealthReportBuilder.Settle(item);
      Assert.Equal(HealthVerdict.Watch, item.Verdict);
      Assert.Contains(item.Evidence, e => e.Contains("too little data"));
    }

    [Fact]
    public void RestartsAloneAreNeverAProblem() {
      List<WindowsErrorRecord> restarts = Enumerable.Range(1, 6).Select(d => new WindowsErrorRecord {
        TimeUtc = Now.AddDays(-d), Kind = WindowsErrorKind.UnexpectedRestart, EventId = 41, Level = 1 }).ToList();
      HealthItem w = Health(errors: restarts).Items.Single(i => i.Area == "Windows errors");
      Assert.Equal(HealthVerdict.Watch, w.Verdict);
      Assert.Contains("power cut", w.Limits);
      HealthItem clean = Health(errors: new List<WindowsErrorRecord>()).Items.Single(i => i.Area == "Windows errors");
      Assert.Equal(HealthVerdict.Good, clean.Verdict);
    }

    [Fact]
    public void SlowerBenchmarkIsWatchNeverAProblem() {
      BenchmarkResult B(int daysAgo, double multi) => new BenchmarkResult {
        TimeUtc = Now.AddDays(-daysAgo), CpuName = "Intel Core i7-14700KF", CpuSingleThreadScore = 1000, CpuMultiThreadScore = multi,
        MemoryReadGBps = 40, MemoryWriteGBps = 38, MemoryCopyGBps = 35, MemoryLatencyNanoseconds = 80
      };
      HealthReport r = Health(benchmarks: new[] { B(0, 7000), B(5, 10000), B(10, 10100), B(20, 9900) });
      HealthItem p = r.Items.Single(i => i.Area == "Performance");
      Assert.Equal(HealthVerdict.Watch, p.Verdict);
      Assert.Contains(p.Evidence, e => e.StartsWith("Processor, all cores 30 % slower", StringComparison.Ordinal));
      BenchmarkFigure multi = r.Benchmarks.Single(b => b.Name == "Processor, all cores");
      Assert.Equal(10000, multi.Earlier);
      Assert.False(r.Benchmarks.Single(b => b.Name == "Memory latency").HigherIsBetter);
    }

    [Fact]
    public void BatteryWearThresholds() {
      HealthReport r = Health(batteries: new[] {
        new BatteryFacts { Name = "A", WearPercent = 10, DesignedWh = 50, FullChargeWh = 45 },
        new BatteryFacts { Name = "B", WearPercent = 30 },
        new BatteryFacts { Name = "C", WearPercent = 60 },
        new BatteryFacts { Name = "D" }
      });
      Assert.Equal(HealthVerdict.Good, r.Items.Single(i => i.Name == "A").Verdict);
      Assert.Equal(HealthVerdict.Watch, r.Items.Single(i => i.Name == "B").Verdict);
      Assert.Equal(HealthVerdict.Problem, r.Items.Single(i => i.Name == "C").Verdict);
      Assert.Equal(HealthVerdict.NotEnoughData, r.Items.Single(i => i.Name == "D").Verdict);
    }

    [Fact]
    public void CoverageSeparatesMeasuredEstimatedAndUnsupported() {
      StubComputer pc = TestPc();
      StubHardware thisPc = new StubHardware("This PC", HardwareType.PowerMonitor, "pc");
      thisPc.Add("PC power (wall)", SensorType.Power, 95);
      pc.List.Add(thisPc);
      List<CoverageRow> rows = SensorCoverage.Build(pc, null, AccessTier.Base);
      CoverageRow cpu = rows.Single(r => r.Kind == "CPU");
      Assert.Contains("Temperatures", cpu.Measured);
      Assert.Contains("Power", cpu.Unsupported);
      Assert.Contains("PawnIO", cpu.Note);
      CoverageRow whole = rows.Single(r => r.Kind == "PC");
      Assert.Contains("Power", whole.Estimated);
      Assert.Empty(whole.Measured);
      Assert.DoesNotContain(rows, r => r.Kind == "NET");
    }

    [Fact]
    public void SourceAdapterPrefersTheSensorsOwnSource() {
      StubHardware cpu = new StubHardware("CPU", HardwareType.CPU, "cpu", "0");
      StubSensor s = cpu.Add("Package", SensorType.Power, 50);
      try {
        Assert.Equal(ReportSensorSource.Measured, SensorSourceAdapter.Of(s, null));
        SensorSourceAdapter.Resolve = x => ReportSensorSource.Calibrated;
        Assert.Equal(ReportSensorSource.Calibrated, SensorSourceAdapter.Of(s, null));
        SensorSourceAdapter.Resolve = x => null;
        Assert.Equal(ReportSensorSource.Measured, SensorSourceAdapter.Of(s, null));
      } finally {
        SensorSourceAdapter.Resolve = SensorSourceAdapter.FromSensor;
      }
    }

    [Fact]
    public void ChecksumCatchesAnyChangeAndSurvivesARoundTrip() {
      HealthReport r = Health(runs: new[] { Run(Now.AddDays(-1), StressOutcome.Passed, 30) });
      r.Seal();
      Assert.Equal(64, r.Checksum.Length);
      Assert.True(r.VerifyChecksum());
      HealthReport copy = HealthReport.Parse(r.ToJson());
      Assert.True(copy.VerifyChecksum());
      Assert.Equal(r.ToHtml(), copy.ToHtml());
      copy.Items[0].Headline += " (edited)";
      Assert.False(copy.VerifyChecksum());
    }

    [Fact]
    public void SavedFilesVerifyAndEditsAreCaught() {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-report-tests-" + Guid.NewGuid().ToString("N"));
      try {
        HealthReport r = Health();
        (string json, string html, string? png) = r.Save(folder, new DateTime(2026, 11, 29, 20, 30, 0), null);
        Assert.Null(png);
        Assert.True(HealthReport.VerifyFile(json));
        Assert.True(HealthReport.VerifyFile(html));
        Assert.Equal(r.Id, HealthReport.Load(html).Id);
        Assert.Single(HealthReport.List(folder));
        string page = File.ReadAllText(html);
        File.WriteAllText(html, page.Replace("Not enough data", "Good"), new UTF8Encoding(false));
        Assert.False(HealthReport.VerifyFile(html));
        (string json2, _, _) = r.Save(folder, new DateTime(2026, 11, 29, 20, 30, 0), null);
        Assert.NotEqual(json, json2);
      } finally {
        if (Directory.Exists(folder))
          Directory.Delete(folder, true);
      }
    }

    [Fact]
    public void HealthReportHasNoPersonalData() {
      HealthReport r = Health(runs: new[] { Run(Now.AddDays(-1), StressOutcome.Passed, 30) });
      r.Seal();
      foreach (string text in new[] { r.ToHtml(), Encoding.UTF8.GetString(r.ToJson()) }) {
        Assert.DoesNotContain(UserName, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(ComputerName, text, StringComparison.OrdinalIgnoreCase);
      }
      Assert.Contains("prefers-color-scheme:dark", r.ToHtml());
    }

    [Fact]
    public void ParseRejectsOtherFiles() {
      Assert.Throws<FormatException>(() => HealthReport.Parse(Encoding.UTF8.GetBytes("{\"format\":\"something\"}")));
      Assert.Throws<FormatException>(() => HealthReport.Parse(Encoding.UTF8.GetBytes("not json")));
      Assert.Throws<FormatException>(() => HealthReport.Parse(Encoding.UTF8.GetBytes("{\"format\":\"ohm-health-report\",\"version\":99}")));
    }

    // ---- comparison --------------------------------------------------------------

    [Fact]
    public void ComparisonFindsHardwareBiosVerdictAndTemperatureChanges() {
      HealthReport before = Health(runs: new[] { Run(Now.AddDays(-1), StressOutcome.Failed, 5, errors: 2) });
      before.Bios = "F12";
      before.Temperatures.Add(new LoadTemperature { Component = "CPU Package", Band = "Heavy", MeanCelsius = 82, MaxCelsius = 95, Hours = 10 });
      before.Temperatures.Add(new LoadTemperature { Component = "CPU Package", Band = "Idle", MeanCelsius = 35, MaxCelsius = 40, Hours = 100 });
      before.Seal();
      HealthReport after = Health(runs: new[] { Run(Now.AddDays(29), StressOutcome.Passed, 30) }, now: Now.AddDays(30),
        pc: TestPc("NVIDIA GeForce RTX 4070"));
      after.Bios = "F14";
      after.Temperatures.Add(new LoadTemperature { Component = "CPU Package", Band = "Heavy", MeanCelsius = 71, MaxCelsius = 84, Hours = 12 });
      after.Temperatures.Add(new LoadTemperature { Component = "CPU Package", Band = "Idle", MeanCelsius = 34, MaxCelsius = 39, Hours = 90 });
      after.Seal();

      ReportComparison c = ReportComparison.Compare(after, before); // order does not matter
      Assert.Same(before, c.Before);
      Assert.True(c.BeforeChecksumValid && c.AfterChecksumValid);
      Assert.Contains(c.Rows, r => r.Area == "Hardware" && r.Change == ChangeKind.Removed && r.Before == "NVIDIA GeForce RTX 3070");
      Assert.Contains(c.Rows, r => r.Area == "Hardware" && r.Change == ChangeKind.Added && r.After == "NVIDIA GeForce RTX 4070");
      Assert.Contains(c.Rows, r => r.Area == "BIOS" && r.Change == ChangeKind.Changed);
      Assert.Contains(c.Rows, r => r.Area == "Health" && r.Item == "Stability tests" && r.Change == ChangeKind.Better);
      Assert.Contains(c.Rows, r => r.Area == "Temperatures" && r.Item.Contains("heavy") && r.Change == ChangeKind.Better);
      Assert.Contains(c.Rows, r => r.Area == "Temperatures" && r.Item.Contains("idle") && r.Change == ChangeKind.Same);
      Assert.Contains("2 hardware changes", c.Summary);
      string html = c.ToHtml();
      Assert.Contains("Report comparison", html);
      Assert.Contains("−11.0 °C at the same load", html);
    }

    [Fact]
    public void ComparisonFlagsEditedReportsAndDriveWear() {
      HealthReport a = Health();
      a.Drives.Add(new DriveHealthFacts { Name = "990 PRO", LifeRemainingPercent = 99, WrittenTerabytes = 10, MediaErrors = 0 });
      a.Seal();
      HealthReport b = Health(now: Now.AddDays(60));
      b.Drives.Add(new DriveHealthFacts { Name = "990 PRO", LifeRemainingPercent = 92, WrittenTerabytes = 25, MediaErrors = 4 });
      b.Seal();
      b.OverallText = "edited";
      ReportComparison c = ReportComparison.Compare(a, b);
      Assert.False(c.AfterChecksumValid);
      Assert.Contains(c.Rows, r => r.Item == "990 PRO · life left" && r.Change == ChangeKind.Worse);
      Assert.Contains(c.Rows, r => r.Item == "990 PRO · media errors" && r.Change == ChangeKind.Worse);
      Assert.Contains("checksum does not match", c.ToHtml());
    }

    [Fact]
    public void IdenticalReportsShowNothingChanged() {
      HealthReport a = Health();
      HealthReport b = Health(now: Now.AddDays(1));
      ReportComparison c = ReportComparison.Compare(a, b);
      Assert.Empty(c.Changes);
      Assert.Equal("Nothing measurable changed.", c.Summary);
    }

    // ---- bundle ------------------------------------------------------------------

    [Fact]
    public void BundleHoldsExactlyTheChosenFilesAndAReadme() {
      string zip = Path.Combine(Path.GetTempPath(), "ohm-bundle-test-" + Guid.NewGuid().ToString("N") + ".zip");
      try {
        List<BundleFile> written = DiagnosticBundle.Write(zip, new[] {
          new BundleFile("hardware-report.html", "<html></html>"),
          new BundleFile("windows-errors.txt", "None found."),
          new BundleFile("windows-errors.txt", "duplicate"),
          new BundleFile(@"..\..\evil/../tests/benchmarks.json", "{}")
        }, "1.0.0", Now);
        using (ZipArchive archive = ZipFile.OpenRead(zip)) {
          List<string> names = archive.Entries.Select(e => e.FullName).ToList();
          Assert.Equal(new[] { "README.txt", "hardware-report.html", "windows-errors.txt", "windows-errors-2.txt", "evil/tests/benchmarks.json" }, names);
          Assert.DoesNotContain(names, n => n.Contains(".."));
          string readme = new StreamReader(archive.GetEntry("README.txt")!.Open()).ReadToEnd();
          Assert.Contains("hardware-report.html", readme);
          Assert.Contains("Hardware inventory", readme);
          Assert.Contains("Nothing was sent anywhere", readme);
        }
        Assert.Equal(5, written.Count);
        Assert.False(File.Exists(zip + ".partial"));
      } finally {
        File.Delete(zip);
      }
    }

    [Fact]
    public void LogIsScrubbedBeforeItGoesIntoTheBundle() {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-log-test-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(folder);
      try {
        string log = Path.Combine(folder, "app.log");
        File.WriteAllText(log, "Started from C:\\Users\\" + UserName + "\\Desktop\\ohm.exe on " + ComputerName + "\r\nmail me@example.com\r\n");
        File.WriteAllText(Path.Combine(folder, "app.1.log"), "older " + UserName + "\r\n");
        List<BundleFile> files = DiagnosticBundle.ScrubbedLog(log, Privacy);
        Assert.Equal(2, files.Count);
        foreach (BundleFile f in files) {
          string text = Encoding.UTF8.GetString(f.Data);
          Assert.DoesNotContain(UserName, text, StringComparison.OrdinalIgnoreCase);
          Assert.DoesNotContain("example.com", text);
        }
        Assert.Contains("%USERPROFILE%", Encoding.UTF8.GetString(files[0].Data));
      } finally {
        Directory.Delete(folder, true);
      }
    }

    [Fact]
    public void SensorHistoryCsvIsLongFormInUtc() {
      StubHardware cpu = new StubHardware("CPU", HardwareType.CPU, "cpu", "0");
      StubSensor t = cpu.Add("CPU Package", SensorType.Temperature, 50);
      t.History.Add(new SensorValue(48.5f, new DateTime(2026, 11, 29, 10, 0, 0, DateTimeKind.Utc)));
      t.History.Add(new SensorValue(float.NaN, new DateTime(2026, 11, 29, 10, 0, 4, DateTimeKind.Utc)));
      t.History.Add(new SensorValue(51f, new DateTime(2026, 11, 29, 10, 0, 8, DateTimeKind.Utc)));
      string csv = DiagnosticBundle.SensorHistoryCsv(new ISensor[] { t });
      string[] lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
      Assert.Equal(3, lines.Length);
      Assert.Equal("2026-11-29T10:00:00Z,CPU,CPU Package,Temperature,48.5,°C", lines[1]);
    }

    [Fact]
    public void WindowsErrorsReadAllThreeProvidersAndScrub() {
      List<string> queries = new List<string>();
      IEnumerable<WheaRecord> Source(string query, string provider) {
        queries.Add(provider);
        if (provider == WheaWatcher.Provider)
          return new[] {
            new WheaRecord { EventId = 19, Level = 3, TimeUtc = Now.AddDays(-1), Description = "Corrected on " + ComputerName },
            new WheaRecord { EventId = 1, Level = 4, TimeUtc = Now.AddDays(-1) }
          };
        if (provider == WindowsErrorLog.StopErrorProvider)
          return new[] { new WheaRecord { EventId = 1001, Level = 2, TimeUtc = Now.AddDays(-2), Description = "Dump in C:\\Users\\" + UserName } };
        return new[] { new WheaRecord { EventId = 41, Level = 1, TimeUtc = Now.AddDays(-3) } };
      }
      (List<WindowsErrorRecord> records, string? problem) = WindowsErrorLog.Read(Now.AddDays(-30), Privacy, Source);
      Assert.Null(problem);
      Assert.Equal(new[] { WheaWatcher.Provider, WindowsErrorLog.KernelPower, WindowsErrorLog.StopErrorProvider }, queries);
      Assert.Equal(3, records.Count); // the information record is left out
      Assert.Equal(WindowsErrorKind.HardwareError, records[0].Kind);
      Assert.All(records, r => Assert.DoesNotContain(UserName, r.Message, StringComparison.OrdinalIgnoreCase));
      Assert.All(records, r => Assert.DoesNotContain(ComputerName, r.Message, StringComparison.OrdinalIgnoreCase));
      Assert.Contains("EventID=41", WindowsErrorLog.Query(WindowsErrorLog.KernelPower, 41, Now));
      Assert.Contains("None found", WindowsErrorLog.ToText(new List<WindowsErrorRecord>(), Now, null));
    }

    // ---- trust center ------------------------------------------------------------

    [Fact]
    public void TrustCenterListsEveryNetworkUseAndEndsWithNothingElse() {
      List<TrustLine> lines = TrustCenter.Network(new TrustState { UpdateChecksOn = true, WebServerOn = true, WebServerPort = 8085 });
      string[] titles = lines.Select(l => l.Title).ToArray();
      foreach (string expected in new[] { "Update check", "Exchange electricity prices", "Web server", "Prometheus", "MQTT and Home Assistant", "OpenRGB" })
        Assert.Contains(expected, titles);
      Assert.Equal("Nothing else", titles[titles.Length - 1]);
      Assert.True(lines.Single(l => l.Title == "Update check").Active);
      Assert.Contains("Only this PC", lines.Single(l => l.Title == "Web server").Detail);
      Assert.False(lines.Single(l => l.Title == "Prometheus").Active);
    }

    [Fact]
    public void TrustCenterExplainsHardwareWritesAndSigning() {
      List<TrustLine> writes = TrustCenter.HardwareWrites(new TrustState { FanControlOn = true, FansControlled = 2 });
      Assert.Contains("2 fans follow", writes[0].Detail);
      Assert.Contains("only read", writes.Last().Detail);
      Assert.Contains("Not code-signed yet", TrustCenter.CodeSigning((false, false, null)));
      Assert.Contains("SHA256SUMS.txt", TrustCenter.UpdateVerification());
    }

    [Fact]
    public void StoredFilesAreDescribedAndSized() {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-trust-test-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(Path.Combine(folder, "Certificates"));
      try {
        File.WriteAllBytes(Path.Combine(folder, "cooling-history.json"), new byte[300]);
        File.WriteAllBytes(Path.Combine(folder, "Certificates", "OHM-2026-ABCD-1234.json"), new byte[1000]);
        List<StoredFile> files = TrustCenter.StoredFiles(folder);
        Assert.Equal("Certificates\\", files[0].Name);
        Assert.Equal(1000, files[0].Size);
        Assert.Equal("Stability certificates", files[0].What);
        Assert.StartsWith("Cooling health", files[1].What);
        Assert.Empty(TrustCenter.StoredFiles(Path.Combine(folder, "missing")));
      } finally {
        Directory.Delete(folder, true);
      }
    }

    [Fact]
    public void PcieLinkNames() {
      Assert.Equal("PCIe 4.0 x16", GraphicsAdapterFacts.Link(4, 16));
      Assert.Equal("PCIe 1.1 x8", GraphicsAdapterFacts.Link(1, 8));
      Assert.Null(GraphicsAdapterFacts.Link(0, 16));
    }
  }
}
