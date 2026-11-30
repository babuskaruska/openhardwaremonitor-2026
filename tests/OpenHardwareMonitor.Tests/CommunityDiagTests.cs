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
using System.Linq;
using OpenHardwareMonitor.Collections;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Reports;
using Xunit;
using static OpenHardwareMonitor.Tests.ReportsTests;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The 1.0.1 community and diagnosis features: the hardware verification
  /// report (no serials or names, sampling, the GitHub issue address and its
  /// truncation), Check my PC (groups, confidence, never a fault on little
  /// data) and before and after maintenance (the comparison and its file).
  /// Stub hardware only; no browser is opened.
  /// </summary>
  public class CommunityDiagTests {

    private static readonly DateTime Now = new DateTime(2026, 12, 4, 18, 0, 0, DateTimeKind.Utc);
    private const string UserName = "Kristjan";
    private const string ComputerName = "KRISTJAN-PC";
    private static readonly PrivacyFilter Privacy = new PrivacyFilter(@"C:\Users\" + UserName, UserName, ComputerName);

    /// <summary>A sensor whose name the user changed: the report must use the hardware's own name.</summary>
    private sealed class RenamedSensor : ISensor {
      private readonly IHardware hardware;
      public RenamedSensor(IHardware hardware, string defaultName, string userName, SensorType type, int index, float? value) {
        this.hardware = hardware;
        DefaultName = defaultName;
        Name = userName;
        SensorType = type;
        Index = index;
        Value = value;
      }
      public IHardware Hardware => hardware;
      public SensorType SensorType { get; }
      public Identifier Identifier => new Identifier(hardware.Identifier, SensorType.ToString().ToLowerInvariant(),
        Index.ToString(CultureInfo.InvariantCulture));
      public string Name { get; set; }
      public string DefaultName { get; }
      public int Index { get; }
      public bool IsDefaultHidden => false;
      public IReadOnlyArray<IParameter> Parameters => new ReadOnlyArray<IParameter>(Array.Empty<IParameter>());
      public float? Value { get; set; }
      public float? Min => Value;
      public float? Max => Value;
      public void ResetMin() { }
      public void ResetMax() { }
      public IEnumerable<SensorValue> Values => Array.Empty<SensorValue>();
      public IControl Control => null!;
      public void Accept(IVisitor visitor) { }
      public void Traverse(IVisitor visitor) { }
    }

    private sealed class SensorHardware : StubHardware {
      private readonly List<ISensor> extra = new List<ISensor>();
      public SensorHardware(string name, HardwareType type, params string[] id) : base(name, type, id) { }
      public new ISensor[] Sensors => base.Sensors.Concat(extra).ToArray();
      public void AddSensor(ISensor sensor) => extra.Add(sensor);
    }

    private static VerificationFacts Facts(AccessTier tier = AccessTier.Base) => new VerificationFacts {
      AppVersion = "1.0.1+0123456789abcdef", Tier = tier, Elevated = false, PawnIoInstalled = tier == AccessTier.Deep,
      PawnIoVersion = tier == AccessTier.Deep ? "2.2.0" : null, Windows = "Windows 11 Pro 25H2 (build 26200.1)"
    };

    private static HardwareVerificationReport Verify(StubComputer pc, int rounds = 3, AccessTier tier = AccessTier.Base) {
      SensorSampler sampler = new SensorSampler();
      for (int i = 0; i < rounds; i++)
        sampler.Observe(pc, Now.AddSeconds(i * 30));
      InventoryReport inventory = InventoryBuilder.Build(pc, Options());
      return HardwareVerificationReport.Build(inventory, SensorCoverage.Build(pc, null, tier), sampler, Facts(tier), Privacy, Now);
    }

    // ---- hardware verification: content and privacy ------------------------------------

    [Fact]
    public void VerificationHasNoSerialsNamesOrPersonalSensorNames() {
      StubComputer pc = TestPc();
      StubSpecsHardware drive = new StubSpecsHardware("WD_BLACK SN850X 1TB", HardwareType.HDD, "nvme", "1");
      drive.Spec("Identification", "Serial number", "S6Z1NJ0W123456X").Spec("Identification", "Firmware", "4B2QJXD7");
      drive.Add("Temperature", SensorType.Temperature, 38);
      pc.List.Add(drive);
      // A board renamed by the user with the computer name, and a fan renamed with the user name.
      StubHardware board = (StubHardware)pc.List[0];
      board.Name = ComputerName + " board";
      board.Add("Fan #1", SensorType.Fan, 900);
      StubHardware cpu = (StubHardware)pc.List[1];
      SensorHardware gpu = new SensorHardware("NVIDIA GeForce RTX 3070", HardwareType.GpuNvidia, "gpu-nvidia", "0");
      pc.List.Add(gpu);
      StubHardware net = new StubHardware("Kristjan's Wi-Fi", HardwareType.Network, "nic", "1");
      net.Add("Upload Speed", SensorType.Throughput, 1);
      pc.List.Add(net);

      HardwareVerificationReport report = Verify(pc);
      string text = report.ToText();
      string url = Uri.UnescapeDataString(report.IssueUrl());
      foreach (string s in new[] { text, url }) {
        Assert.DoesNotContain("S6Z1NJ0W123456X", s);
        Assert.DoesNotContain(UserName, s, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(ComputerName, s, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Wi-Fi", s);
      }
      Assert.Matches("%(USERNAME|COMPUTERNAME)%", text);
      Assert.Contains("CPU Package", text);
      Assert.Contains("Samsung SSD 990 PRO 2TB", text);
      Assert.Contains("App version: 1.0.1", text);
      Assert.Contains("PawnIO: not installed", text);
      Assert.Contains("No serial numbers, user name or computer name are in it.", text);
    }

    [Fact]
    public void VerificationUsesTheSensorsOwnNameNotTheUsersRename() {
      StubComputer pc = new StubComputer();
      SensorHardware board = new SensorHardware("B760M", HardwareType.Mainboard, "mainboard");
      board.AddSensor(new RenamedSensor(board, "Fan #2", UserName + "'s pump", SensorType.Fan, 0, 1200));
      pc.List.Add(new SensorHardwareView(board));
      HardwareVerificationReport report = Verify(pc);
      Assert.Contains("Fan #2", report.ToText());
      Assert.DoesNotContain("pump", report.ToText());
    }

    /// <summary>StubHardware.Sensors is not virtual; this view returns the extra sensors too.</summary>
    private sealed class SensorHardwareView : IHardware {
      private readonly SensorHardware inner;
      public SensorHardwareView(SensorHardware inner) => this.inner = inner;
      public string Name { get => inner.Name; set => inner.Name = value; }
      public Identifier Identifier => inner.Identifier;
      public HardwareType HardwareType => inner.HardwareType;
      public string GetReport() => "";
      public void Update() { }
      public IHardware[] SubHardware => Array.Empty<IHardware>();
      public IHardware Parent => null!;
      public ISensor[] Sensors => inner.Sensors;
      public event SensorEventHandler SensorAdded { add { } remove { } }
      public event SensorEventHandler SensorRemoved { add { } remove { } }
      public void Accept(IVisitor visitor) { }
      public void Traverse(IVisitor visitor) { }
    }

    [Fact]
    public void VerificationRefusesAReportWithSerialNumbers() {
      StubComputer pc = TestPc();
      InventoryReport withSerials = InventoryBuilder.Build(pc, Options(serials: true));
      Assert.Throws<ArgumentException>(() => HardwareVerificationReport.Build(withSerials, null, new SensorSampler(), Facts(), Privacy, Now));
    }

    [Fact]
    public void SamplerKeepsLowestAverageHighestAndLeavesNetworkOut() {
      StubComputer pc = new StubComputer();
      StubHardware cpu = new StubHardware("CPU", HardwareType.CPU, "cpu", "0");
      StubSensor t = cpu.Add("CPU Package", SensorType.Temperature, 40);
      StubSensor missing = cpu.Add("Core Max", SensorType.Temperature, null);
      pc.List.Add(cpu);
      StubHardware net = new StubHardware("Ethernet", HardwareType.Network, "nic", "0");
      net.Add("Download Speed", SensorType.Throughput, 5);
      pc.List.Add(net);
      SensorSampler sampler = new SensorSampler();
      foreach (float v in new[] { 40f, 50f, 60f }) {
        t.Value = v;
        sampler.Observe(pc, Now.AddSeconds(v));
      }
      List<SensorSampleRow> rows = sampler.Rows();
      Assert.Equal(2, rows.Count);
      SensorSampleRow row = rows.Single(r => r.Sensor == "CPU Package");
      Assert.Equal(3, row.Readings);
      Assert.Equal(40, row.Min);
      Assert.Equal(50, row.Average, 3);
      Assert.Equal(60, row.Max);
      Assert.Equal(ReportSensorSource.Measured, row.Source);
      Assert.False(rows.Single(r => r.Sensor == "Core Max").HasReading);
      Assert.Equal(3, sampler.Rounds);
      Assert.Equal(TimeSpan.FromSeconds(20), sampler.Span);
      Assert.DoesNotContain(sampler.Parts, p => p.Type == HardwareType.Network);
    }

    [Fact]
    public void VerificationListsWhatIsMissingPerPart() {
      StubComputer pc = new StubComputer();
      StubHardware cpu = new StubHardware("Intel Core i7-14700KF", HardwareType.CPU, "intelcpu", "0");
      cpu.Add("CPU Total", SensorType.Load, 3);
      pc.List.Add(cpu);
      HardwareVerificationReport report = Verify(pc);
      VerificationPart part = Assert.Single(report.Parts);
      Assert.Contains("Temperatures", part.Missing);
      Assert.Contains("Power", part.Missing);
      Assert.Contains("Missing: ", report.ToText());
      Assert.Contains("Needs the PawnIO driver", report.ToText());
    }

    // ---- hardware verification: the issue address --------------------------------------

    [Fact]
    public void IssueUrlUsesTheHardwareReportTemplateAndItsFields() {
      HardwareVerificationReport report = Verify(TestPc());
      string url = report.IssueUrl();
      Assert.StartsWith(CommunityLinks.NewIssueUrl + "?template=hardware-report.yml&", url);
      Assert.True(CommunityLinks.IsTrusted(url));
      Dictionary<string, string> q = Query(url);
      Assert.StartsWith(HardwareVerificationReport.TitlePrefix, q["title"]);
      Assert.Contains("Intel Core i7-14700KF", q["title"]);
      Assert.Equal("1.0.1+0123456", q["version"]);
      Assert.Equal(HardwareVerificationReport.AccessBasic, q["access"]);
      Assert.Contains("Processor: Intel Core i7-14700KF", q["hardware"]);
      Assert.Contains("CPU Package (Temperature):", q["files"]);
      Assert.Contains(HardwareVerificationReport.AttachNote, q["files"]);
      Assert.Equal("Windows 11 Pro 25H2 (build 26200.1)", q["windows"]);
      Assert.Equal(HardwareVerificationReport.AccessFull, Query(Verify(TestPc(), tier: AccessTier.Deep).IssueUrl())["access"]);
    }

    private static Dictionary<string, string> Query(string url) {
      Dictionary<string, string> d = new Dictionary<string, string>();
      foreach (string pair in url.Substring(url.IndexOf('?') + 1).Split('&')) {
        int eq = pair.IndexOf('=');
        d[pair.Substring(0, eq)] = Uri.UnescapeDataString(pair.Substring(eq + 1));
      }
      return d;
    }

    [Fact]
    public void IssueUrlCutsALongSensorListAndAsksForTheFile() {
      StubComputer pc = TestPc();
      StubHardware board = (StubHardware)pc.List[0];
      for (int i = 0; i < 400; i++)
        board.Add("Voltage rail number " + i.ToString(CultureInfo.InvariantCulture) + " with a long name", SensorType.Voltage, 1.2f + i / 1000f);
      HardwareVerificationReport report = Verify(pc);
      string url = report.IssueUrl();
      Assert.True(url.Length <= HardwareVerificationReport.MaxUrlLength, url.Length.ToString(CultureInfo.InvariantCulture));
      string files = Query(url)["files"];
      Assert.Contains("more sensors not shown here", files);
      Assert.Contains(HardwareVerificationReport.AttachNote, files);
      // The full text keeps every sensor.
      Assert.Contains("Voltage rail number 399", report.ToText());
      // A tighter limit still fits.
      Assert.True(report.IssueUrl(3000).Length <= 3000);
    }

    [Fact]
    public void OnlyTheProjectsRepositoriesAreTrusted() {
      Assert.True(CommunityLinks.IsTrusted("https://github.com/babuskaruska/openhardwaremonitor-2026/issues/new?template=x"));
      Assert.True(CommunityLinks.IsTrusted("https://github.com/babuskaruska/ohm-bench/issues/new"));
      Assert.False(CommunityLinks.IsTrusted("https://github.com/babuskaruska/openhardwaremonitor-2026evil/issues/new"));
      Assert.False(CommunityLinks.IsTrusted("https://evil.example/?u=https://github.com/babuskaruska/ohm-bench/"));
      Assert.False(CommunityLinks.IsTrusted("http://github.com/babuskaruska/ohm-bench/issues"));
      Assert.False(CommunityLinks.IsTrusted(null));
    }

    // ---- Check my PC: classification and confidence ------------------------------------

    private static HealthItem Item(string area, string name, HealthVerdict verdict, HealthConfidence confidence, string headline = "Headline.") {
      HealthItem item = new HealthItem { Area = area, Name = name, Verdict = verdict, Confidence = confidence, Headline = headline };
      item.Evidence.Add("Evidence line.");
      return item;
    }

    private static HealthReport Report(params HealthItem[] items) {
      HealthReport r = new HealthReport { CreatedUtc = Now };
      r.Items.AddRange(items);
      return r;
    }

    [Fact]
    public void CheckSortsVerdictsIntoTheThreeGroups() {
      PcCheckResult result = PcCheck.Run(new PcCheckInput {
        NowUtc = Now, Tier = AccessTier.Deep, PawnIoVersion = "2.2.0",
        Report = Report(
          Item("Cooling", "Processor cooling", HealthVerdict.Good, HealthConfidence.High),
          Item("Drives", "Samsung SSD 990 PRO", HealthVerdict.Watch, HealthConfidence.High, "Wear rises faster than before."),
          Item("Throttling", "Throttling", HealthVerdict.NotEnoughData, HealthConfidence.None, "Watched for less than two days."))
      });
      Assert.Equal(PcCheckGroup.Fine, result.Items.Single(i => i.Title == "Processor cooling").Group);
      PcCheckItem drive = result.Items.Single(i => i.Title == "Samsung SSD 990 PRO");
      Assert.Equal(PcCheckGroup.NeedsAttention, drive.Group);
      Assert.False(drive.Tentative);
      Assert.Equal(PcCheckLink.HealthDrives, drive.Link);
      PcCheckItem throttling = result.Items.Single(i => i.Title == "Throttling");
      Assert.Equal(PcCheckGroup.NotMeasured, throttling.Group);
      Assert.Equal(HealthConfidence.None, throttling.Confidence);
      // Attention first, then fine, then not measured.
      Assert.Equal(PcCheckGroup.NeedsAttention, result.Items[0].Group);
      Assert.Equal(PcCheckGroup.NotMeasured, result.Items[result.Items.Count - 1].Group);
      Assert.Equal("1 thing needs attention", result.Headline);
    }

    [Fact]
    public void CheckNeverCallsAPartFaultyOnLittleData() {
      PcCheckResult result = PcCheck.Run(new PcCheckInput {
        NowUtc = Now,
        Report = Report(
          Item("Cooling", "Graphics card cooling", HealthVerdict.Problem, HealthConfidence.Low, "Runs 9 °C warmer at heavy load."),
          Item("Stability", "Stability tests", HealthVerdict.Problem, HealthConfidence.High, "The latest test found errors."))
      });
      PcCheckItem early = result.Items.Single(i => i.Title == "Graphics card cooling");
      Assert.Equal(PcCheckGroup.NeedsAttention, early.Group);
      Assert.True(early.Tentative);
      Assert.False(early.Serious);
      Assert.StartsWith("An early sign, on little data: runs 9 °C warmer", early.Text);
      Assert.Contains("not a fault", early.Text);
      PcCheckItem stability = result.Items.Single(i => i.Title == "Stability tests");
      Assert.True(stability.Serious);
      Assert.Equal(PcCheckLink.Test, stability.Link);
      // The serious one comes first.
      Assert.Same(stability, result.Items[0]);
      foreach (PcCheckItem i in result.Items)
        foreach (string word in new[] { "faulty", "broken", "failing", "defective" })
          Assert.DoesNotContain(word, i.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CheckOnlyEarlySignsGetsAGentleHeadline() {
      PcCheckResult result = PcCheck.Run(new PcCheckInput {
        NowUtc = Now, Report = Report(Item("Cooling", "Processor cooling", HealthVerdict.Watch, HealthConfidence.Low))
      });
      Assert.Equal("1 early sign worth a look", result.Headline);
    }

    [Fact]
    public void CheckOfAFreshPcHasNothingNeedingAttention() {
      StubComputer pc = TestPc();
      HealthReport report = HealthReportBuilder.Build(new HealthReportInput {
        NowUtc = Now, AppVersion = "1.0.1", Inventory = InventoryBuilder.Build(pc, Options()),
        Coverage = SensorCoverage.Build(pc, null, AccessTier.Base), WindowsErrors = new List<WindowsErrorRecord>()
      });
      PcCheckResult result = PcCheck.Run(new PcCheckInput {
        NowUtc = Now, Report = report, Live = PcLiveSnapshot.Capture(pc), WindowsErrors = new List<WindowsErrorRecord>(),
        BootUtc = Now.AddHours(-3), Tier = AccessTier.Base
      });
      Assert.Equal(0, result.Count(PcCheckGroup.NeedsAttention));
      Assert.True(result.Count(PcCheckGroup.NotMeasured) >= 3);
      Assert.Contains(result.Items, i => i.Group == PcCheckGroup.NotMeasured && i.Link == PcCheckLink.Access);
      Assert.All(result.Items.Where(i => i.Group == PcCheckGroup.NotMeasured), i => Assert.Equal(HealthConfidence.None, i.Confidence));
    }

    [Fact]
    public void CheckSaysWhatACoolingVerdictRestsOn() {
      CoolingReport cooling = new CoolingReport {
        Enabled = true,
        Components = new[] { new ComponentHealth { Id = "cpu:1", Kind = CoolingComponentKind.Cpu, Name = "CPU Package", IsPresent = true, DaysRecorded = 14 } }
      };
      PcCheckResult result = PcCheck.Run(new PcCheckInput {
        NowUtc = Now, Cooling = cooling,
        Report = Report(Item("Cooling", HealthReportBuilder.KindName(CoolingComponentKind.Cpu), HealthVerdict.Good, HealthConfidence.Medium))
      });
      PcCheckItem item = result.Items.Single(i => i.Title == HealthReportBuilder.KindName(CoolingComponentKind.Cpu));
      Assert.StartsWith("Based on 14 days of readings.", item.Evidence);
      Assert.Equal(PcCheckLink.Health, item.Link);
      Assert.Equal("cpu:1", item.LinkTarget);
    }

    private static PcLiveSnapshot Live(params LiveTemperature[] temperatures) {
      PcLiveSnapshot live = new PcLiveSnapshot { HasCpu = true, HasCpuTemperature = temperatures.Any(t => t.Kind == "CPU"), HasLimitSensors = true };
      live.Temperatures.AddRange(temperatures);
      return live;
    }

    private static PcCheckItem Temperature(PcCheckResult r, string kind) =>
      r.Items.Single(i => i.Title == (kind == "CPU" ? "Processor temperature now" : kind == "GPU" ? "Graphics card temperature now" : "Drive temperatures now"));

    [Fact]
    public void LiveTemperaturesAreJudgedAgainstTheirLimits() {
      PcCheckResult hot = PcCheck.Run(new PcCheckInput {
        NowUtc = Now, Live = Live(new LiveTemperature { Kind = "CPU", Part = "CPU", Sensor = "CPU Package", Celsius = 99, Limit = 100, LimitFromPart = true, Load = 100 })
      });
      PcCheckItem cpu = Temperature(hot, "CPU");
      Assert.Equal(PcCheckGroup.NeedsAttention, cpu.Group);
      Assert.Equal(HealthConfidence.Medium, cpu.Confidence);
      Assert.Contains("One reading now at 100 % load", cpu.Evidence);

      PcCheckResult cool = PcCheck.Run(new PcCheckInput {
        NowUtc = Now, Live = Live(new LiveTemperature { Kind = "CPU", Part = "CPU", Sensor = "CPU Package", Celsius = 60, Limit = 100, LimitFromPart = true, Load = 50 })
      });
      Assert.Equal(PcCheckGroup.Fine, Temperature(cool, "CPU").Group);
      Assert.Equal(HealthConfidence.High, Temperature(cool, "CPU").Confidence);

      // A typical limit, not the part's own: an early sign at most.
      PcCheckResult gpu = PcCheck.Run(new PcCheckInput {
        NowUtc = Now, Live = Live(new LiveTemperature { Kind = "GPU", Part = "GPU", Sensor = "GPU Core", Celsius = 89, Limit = 90, Load = 99 })
      });
      Assert.True(Temperature(gpu, "GPU").Tentative);
      Assert.Equal(HealthConfidence.Low, Temperature(gpu, "GPU").Confidence);

      // Warm for a light load: an early sign; the same at a heavy load is fine.
      PcCheckResult light = PcCheck.Run(new PcCheckInput {
        NowUtc = Now, Live = Live(new LiveTemperature { Kind = "CPU", Part = "CPU", Sensor = "CPU Package", Celsius = 88, Limit = 100, LimitFromPart = true, Load = 4 })
      });
      Assert.Equal(PcCheckGroup.NeedsAttention, Temperature(light, "CPU").Group);
      Assert.True(Temperature(light, "CPU").Tentative);
      PcCheckResult heavy = PcCheck.Run(new PcCheckInput {
        NowUtc = Now, Live = Live(new LiveTemperature { Kind = "CPU", Part = "CPU", Sensor = "CPU Package", Celsius = 88, Limit = 100, LimitFromPart = true, Load = 90 })
      });
      Assert.Equal(PcCheckGroup.Fine, Temperature(heavy, "CPU").Group);
    }

    [Fact]
    public void ProcessorTemperatureWithoutAccessIsNotMeasured() {
      PcLiveSnapshot live = new PcLiveSnapshot { HasCpu = true, HasLimitSensors = false };
      PcCheckResult result = PcCheck.Run(new PcCheckInput { NowUtc = Now, Live = live, Tier = AccessTier.Base });
      PcCheckItem cpu = Temperature(result, "CPU");
      Assert.Equal(PcCheckGroup.NotMeasured, cpu.Group);
      Assert.Equal(PcCheckLink.Access, cpu.Link);
      Assert.Equal(PcCheckGroup.NotMeasured, result.Items.Single(i => i.Title == "Throttling now").Group);
    }

    [Fact]
    public void ThrottlingNowSeparatesHeatFromPowerLimits() {
      PcLiveSnapshot heat = Live();
      heat.ActiveLimits.Add(new LiveLimit { Part = "CPU", Name = "Thermal Throttling", IsConcern = true });
      Assert.Equal(PcCheckGroup.NeedsAttention, PcCheck.Run(new PcCheckInput { NowUtc = Now, Live = heat })
        .Items.Single(i => i.Title == "Throttling now").Group);
      PcLiveSnapshot power = Live();
      power.ActiveLimits.Add(new LiveLimit { Part = "CPU", Name = "Power Limit (PL1/PL2)", IsConcern = false });
      PcCheckItem item = PcCheck.Run(new PcCheckInput { NowUtc = Now, Live = power }).Items.Single(i => i.Title == "Throttling now");
      Assert.Equal(PcCheckGroup.Fine, item.Group);
      Assert.Contains("by design", item.Text);
    }

    [Fact]
    public void LiveSnapshotReadsTemperaturesTjMaxAndLimitFlags() {
      StubComputer pc = TestPc();
      StubHardware cpu = (StubHardware)pc.List[1];
      cpu.Add("Thermal Throttling", SensorType.Limit, 1);
      cpu.Add("Power Limit (PL1/PL2)", SensorType.Limit, 0);
      PcLiveSnapshot live = PcLiveSnapshot.Capture(pc);
      LiveTemperature t = live.Temperatures.First(x => x.Kind == "CPU");
      Assert.Equal(41, t.Celsius);
      Assert.Equal(100, t.Limit);
      Assert.True(t.LimitFromPart);
      Assert.True(live.HasLimitSensors);
      LiveLimit limit = Assert.Single(live.ActiveLimits);
      Assert.True(limit.IsConcern);
    }

    private static WindowsErrorRecord Whea(DateTime utc, int level) =>
      new WindowsErrorRecord { TimeUtc = utc, Kind = WindowsErrorKind.HardwareError, Level = level, EventId = 19 };

    [Fact]
    public void HardwareErrorsSinceStartUpCountOnlyAfterTheBoot() {
      DateTime boot = Now.AddHours(-5);
      PcCheckItem Run(params WindowsErrorRecord[] records) => PcCheck.Run(new PcCheckInput {
        NowUtc = Now, BootUtc = boot, WindowsErrors = records
      }).Items.Single(i => i.Title == "Hardware errors since start-up");

      Assert.Equal(PcCheckGroup.Fine, Run(Whea(boot.AddDays(-2), 2)).Group);
      PcCheckItem corrected = Run(Whea(boot.AddHours(1), 3));
      Assert.Equal(PcCheckGroup.NeedsAttention, corrected.Group);
      Assert.True(corrected.Tentative);
      Assert.Equal(HealthConfidence.Low, corrected.Confidence);
      PcCheckItem fatal = Run(Whea(boot.AddHours(1), 1), Whea(boot.AddHours(2), 2));
      Assert.True(fatal.Serious);
      Assert.Equal(HealthConfidence.High, fatal.Confidence);
      Assert.Equal(PcCheckGroup.NotMeasured, PcCheck.Run(new PcCheckInput { NowUtc = Now, BootUtc = boot, WindowsErrors = null })
        .Items.Single(i => i.Title == "Hardware errors since start-up").Group);
    }

    [Fact]
    public void SensorAccessIsFineWithPawnIoAndNotMeasuredWithout() {
      Assert.Contains(PcCheck.Run(new PcCheckInput { NowUtc = Now, Tier = AccessTier.Deep, PawnIoVersion = "2.2.0" }).Items,
        i => i.Title == "Sensor access" && i.Group == PcCheckGroup.Fine && i.Evidence.Contains("2.2.0"));
      PcCheckItem none = PcCheck.Run(new PcCheckInput { NowUtc = Now, Tier = AccessTier.Base, PawnIoInstalled = true, PawnIoVersion = "2.2.0" })
        .Items.Single(i => i.Title == "Processor and motherboard sensors");
      Assert.Equal(PcCheckGroup.NotMeasured, none.Group);
      Assert.Contains("does not run as administrator", none.Evidence);
    }

    // ---- before and after maintenance --------------------------------------------------

    private static MaintenanceBand Band(LoadBand band, double? rise, double temperature, double load, int days, double? power = null) =>
      new MaintenanceBand {
        ComponentId = "cpu:1", ComponentName = "Processor", Kind = CoolingComponentKind.Cpu, Band = band,
        Rise = rise, Temperature = temperature, Load = load, Power = power, Days = days, Hours = days * 2
      };

    private static MaintenanceRecord Record(params MaintenanceBand[] before) => new MaintenanceRecord {
      Id = "1", CreatedUtc = Now.AddDays(-5), LocalDate = Now.AddDays(-5).Date, Kind = MaintenanceKind.Clean,
      AmbientKnown = true, AmbientSensor = "System", Before = before.ToList()
    };

    [Fact]
    public void MaintenanceShowsCoolerAtTheSameLoadOnceEnoughDays() {
      MaintenanceRecord record = Record(Band(LoadBand.Idle, 20, 44, 2, 7), Band(LoadBand.Heavy, 45, 69, 90, 4, 150));
      MaintenanceComparison c = MaintenanceComparison.Compare(record, new[] {
        Band(LoadBand.Idle, 14, 37, 3, 3), Band(LoadBand.Heavy, 41, 64, 88, 1, 148)
      });
      Assert.Equal(MaintenanceState.Ready, c.State);
      MaintenanceRow idle = c.Rows.Single(r => r.Band == LoadBand.Idle);
      Assert.True(idle.Ready);
      Assert.True(idle.AboveRoom);
      Assert.Equal(-6, idle.Change, 3);
      Assert.False(c.Rows.Single(r => r.Band == LoadBand.Heavy).Ready);
      Assert.Equal("Processor idles 6 °C cooler above room temperature than before.", c.Headline);
      Assert.Contains("above room temperature", c.Limits);
    }

    [Fact]
    public void MaintenanceLearnsWithProgressUntilEnoughDays() {
      MaintenanceComparison c = MaintenanceComparison.Compare(Record(Band(LoadBand.Idle, 20, 44, 2, 7)),
        new[] { Band(LoadBand.Idle, 12, 36, 2, 2) });
      Assert.Equal(MaintenanceState.Learning, c.State);
      Assert.Equal(2 / 3.0, c.Progress, 3);
      Assert.Equal("2 of 3 days at idle", c.ProgressText);
      Assert.StartsWith("Learning the new normal", c.Headline);
      MaintenanceComparison none = MaintenanceComparison.Compare(Record(Band(LoadBand.Idle, 20, 44, 2, 7)), Array.Empty<MaintenanceBand>());
      Assert.Equal(0, none.Progress);
      Assert.Equal("0 of 3 days", none.ProgressText);
    }

    [Fact]
    public void MaintenanceComparesOnlyTheSameLoad() {
      // Idle at a different load, heavy at a much higher power: neither is compared.
      MaintenanceComparison c = MaintenanceComparison.Compare(
        Record(Band(LoadBand.Idle, 20, 44, 2, 7), Band(LoadBand.Heavy, 45, 69, 90, 4, 100)),
        new[] { Band(LoadBand.Idle, 12, 36, 2 + CoolingThresholds.SimilarLoad + 1, 5), Band(LoadBand.Heavy, 40, 64, 90, 5, 160) });
      Assert.Equal(MaintenanceState.Learning, c.State);
      Assert.All(c.Rows, r => Assert.False(r.SameLoad));
    }

    [Fact]
    public void MaintenanceSmallDifferencesAreNoMeasurableChange() {
      MaintenanceComparison c = MaintenanceComparison.Compare(Record(Band(LoadBand.Idle, 20, 44, 2, 7)),
        new[] { Band(LoadBand.Idle, 18.6, 42, 2, 4) });
      Assert.Equal(MaintenanceState.Ready, c.State);
      Assert.StartsWith("No measurable change yet", c.Headline);
    }

    [Fact]
    public void MaintenanceWithoutRoomTemperatureComparesPlainTemperaturesAndSaysSo() {
      MaintenanceRecord record = Record(Band(LoadBand.Idle, null, 44, 2, 7));
      record.AmbientKnown = false;
      MaintenanceComparison c = MaintenanceComparison.Compare(record, new[] { Band(LoadBand.Idle, null, 39, 2, 3) });
      MaintenanceRow row = Assert.Single(c.Rows);
      Assert.False(row.AboveRoom);
      Assert.Equal(-5, row.Change, 3);
      Assert.Contains("Room temperature is not measured", c.Limits);
      Assert.Equal("Processor idles 5 °C cooler than before.", c.Headline);
    }

    [Fact]
    public void MaintenanceWithNothingBeforeSaysSo() {
      MaintenanceComparison c = MaintenanceComparison.Compare(Record(), new[] { Band(LoadBand.Idle, 14, 37, 3, 3) });
      Assert.Equal(MaintenanceState.NoBefore, c.State);
      Assert.Empty(c.Rows);
    }

    private static ComponentHealth Component(DateTime baselineStart, double recentRise, double baselineRise, int baselineDays) {
      CoolingBandHealth[] bands = new CoolingBandHealth[4];
      for (int i = 0; i < 4; i++)
        bands[i] = new CoolingBandHealth((LoadBand)i);
      bands[0].Recent = new CoolingBandSummary { Days = 6, Hours = 30, MeanTemperature = 24 + recentRise, MeanRise = recentRise, MeanLoad = 2 };
      bands[0].Baseline = new CoolingBandSummary { Days = baselineDays, Hours = 10, MeanTemperature = 24 + baselineRise, MeanRise = baselineRise, MeanLoad = 2 };
      return new ComponentHealth {
        Id = "gpu:1", Kind = CoolingComponentKind.Gpu, Name = "GPU Core", IsPresent = true, Bands = bands,
        Learning = new CoolingLearning { BaselineStart = baselineStart, FromUser = true }
      };
    }

    [Fact]
    public void MaintenanceTakesBeforeFromRecentDaysAndAfterFromTheNewBaseline() {
      DateTime work = new DateTime(2026, 12, 2);
      CoolingReport before = new CoolingReport { Enabled = true, AmbientSensorName = "System", AmbientSensorId = "mb/t/0",
        Components = new[] { Component(work.AddDays(-30), 21, 18, 7) } };
      MaintenanceRecord record = MaintenanceRecord.Capture(MaintenanceKind.Repaste, " new paste ", before, Now, work, "OHM-health-report-1.json");
      Assert.Equal("new paste", record.Note);
      Assert.True(record.AmbientKnown);
      MaintenanceBand b = Assert.Single(record.Before);
      Assert.Equal(21, b.Rise);
      Assert.Equal(6, b.Days);

      // The baseline from the day after the work is the "after"; an older one is not.
      CoolingReport after = new CoolingReport { Enabled = true, Components = new[] { Component(work.AddDays(1), 30, 15, 3) } };
      MaintenanceComparison c = MaintenanceComparison.Compare(record, after);
      Assert.Equal(MaintenanceState.Ready, c.State);
      Assert.Equal(-6, c.Rows[0].Change, 3);
      CoolingReport stale = new CoolingReport { Enabled = true, Components = new[] { Component(work.AddDays(-30), 30, 15, 7) } };
      Assert.Equal(MaintenanceState.Learning, MaintenanceComparison.Compare(record, stale).State);
      Assert.Equal("New thermal paste: new paste", MaintenanceRecord.BaselineNote(MaintenanceKind.Repaste, "new paste"));
    }

    [Fact]
    public void MaintenanceLogRoundTripsAndKeepsTheNewest() {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-community-tests-" + Guid.NewGuid().ToString("N"));
      try {
        string path = Path.Combine(folder, MaintenanceLog.FileName);
        MaintenanceLog log = new MaintenanceLog();
        for (int i = 0; i < MaintenanceLog.MaxRecords + 3; i++) {
          MaintenanceRecord r = Record(Band(LoadBand.Idle, 20 + i, 44, 2, 7));
          r.Id = i.ToString(CultureInfo.InvariantCulture);
          log.Add(r);
        }
        log.Save(path);
        MaintenanceLog loaded = MaintenanceLog.Load(path, out string? problem);
        Assert.Null(problem);
        Assert.Equal(MaintenanceLog.MaxRecords, loaded.Records.Count);
        Assert.Equal((MaintenanceLog.MaxRecords + 2).ToString(CultureInfo.InvariantCulture), loaded.Latest!.Id);
        Assert.Equal(20 + MaintenanceLog.MaxRecords + 2, loaded.Latest.Before[0].Rise);
        Assert.Equal(MaintenanceKind.Clean, loaded.Latest.Kind);

        File.WriteAllText(path, "{ \"format\": \"something-else\" }");
        MaintenanceLog other = MaintenanceLog.Load(path, out problem);
        Assert.NotNull(problem);
        Assert.Empty(other.Records);
        File.WriteAllText(path, "{ not json");
        Assert.Empty(MaintenanceLog.Load(path, out problem).Records);
        Assert.NotNull(problem);
      } finally {
        try {
          Directory.Delete(folder, true);
        } catch (IOException) {
        }
      }
    }
  }
}
