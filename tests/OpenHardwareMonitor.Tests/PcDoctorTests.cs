/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Doctor;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Reports;
using OpenHardwareMonitor.Hardware.Stress;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The PC doctor: event parsing from captured event XML, the stop code
  /// table, the crash correlation and its evidence thresholds, power supply
  /// math and anomaly rules, and the BIOS and driver before/after statistics.
  /// No real log, sensor or file of this PC is read.
  /// </summary>
  public class PcDoctorTests {

    private static readonly DateTime Now = new DateTime(2026, 11, 29, 18, 0, 0, DateTimeKind.Utc);
    private const string UserName = "Kristjan";
    private const string ComputerName = "KRISTJAN-PC";
    private static readonly PrivacyFilter Privacy = new PrivacyFilter(@"C:\Users\" + UserName, UserName, ComputerName);

    // ---- captured event XML (shortened, anonymised) ------------------------------

    private static string EventXml(string provider, int id, int level, DateTime utc, long record, string data) =>
      "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='" + provider +
      "' Guid='{00000000-0000-0000-0000-000000000000}'/><EventID>" + id + "</EventID><Version>8</Version><Level>" + level +
      "</Level><Task>63</Task><TimeCreated SystemTime='" + utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'") +
      "'/><EventRecordID>" + record + "</EventRecordID><Channel>System</Channel><Computer>" + ComputerName +
      "</Computer></System><EventData>" + data + "</EventData></Event>";

    private static string KernelPower41(DateTime utc, long bugcheck, long powerButton = 0, bool longPress = false) =>
      EventXml("Microsoft-Windows-Kernel-Power", 41, 1, utc, 9001,
        "<Data Name='BugcheckCode'>" + bugcheck + "</Data><Data Name='BugcheckParameter1'>0x0</Data>" +
        "<Data Name='SleepInProgress'>0</Data><Data Name='PowerButtonTimestamp'>" + powerButton + "</Data>" +
        "<Data Name='BootAppStatus'>0</Data><Data Name='Checkpoint'>0</Data><Data Name='ConnectedStandbyInProgress'>false</Data>" +
        "<Data Name='SystemSleepTransitionsToOn'>0</Data><Data Name='CsEntryScenarioInstanceId'>0</Data>" +
        "<Data Name='BugcheckInfoFromEFI'>false</Data><Data Name='CheckpointStatus'>0</Data>" +
        "<Data Name='LongPowerButtonPressDetected'>" + (longPress ? "true" : "false") + "</Data>");

    private static string BugCheck1001(DateTime utc, string param1) =>
      EventXml("Microsoft-Windows-WER-SystemErrorReporting", 1001, 2, utc, 9002,
        "<Data Name='param1'>" + param1 + "</Data><Data Name='param2'>C:\\Windows\\MEMORY.DMP</Data><Data Name='param3'>112925-12000-01</Data>");

    private static WheaRecord Record(string xml, string? description = null) {
      WheaRecord r = WheaWatcher.ParseXml(xml, description)!;
      r.Xml = xml;
      return r;
    }

    [Fact]
    public void ParsesKernelPower41WithAndWithoutStopCodeAndPowerButton() {
      CrashEvent plain = CrashEventParser.Parse(Record(KernelPower41(Now, 0)), CrashEventKind.UnexpectedRestart,
        WindowsCrashEventSource.KernelPower);
      Assert.Null(plain.StopCode);
      Assert.False(plain.PowerButton);
      Assert.Equal(41, plain.EventId);
      Assert.Equal(Now, plain.TimeUtc);
      Assert.Equal("Kernel-Power 41", plain.SourceText);
      Assert.True(plain.IsRestart);

      CrashEvent whea = CrashEventParser.Parse(Record(KernelPower41(Now, 292)), CrashEventKind.UnexpectedRestart,
        WindowsCrashEventSource.KernelPower);
      Assert.Equal(0x124, whea.StopCode);

      CrashEvent button = CrashEventParser.Parse(Record(KernelPower41(Now, 0, 132_456_789)), CrashEventKind.UnexpectedRestart,
        WindowsCrashEventSource.KernelPower);
      Assert.True(button.PowerButton);
      CrashEvent held = CrashEventParser.Parse(Record(KernelPower41(Now, 0, 0, true)), CrashEventKind.UnexpectedRestart,
        WindowsCrashEventSource.KernelPower);
      Assert.True(held.PowerButton);
    }

    [Fact]
    public void ParsesStopCodeFromBugCheckDataOrMessage() {
      CrashEvent e = CrashEventParser.Parse(Record(BugCheck1001(Now, "0x0000009f (0x0000000000000003, 0xffffc00000000000, 0x0, 0x0)")),
        CrashEventKind.StopError, WindowsCrashEventSource.StopErrorProvider);
      Assert.Equal(0x9F, e.StopCode);
      Assert.Equal("Stop error (blue screen)", e.KindText);

      // Older records carry unnamed data; the message is the last resort.
      string unnamed = EventXml("BugCheck", 1001, 2, Now, 1, "<Data>0x00000116 (0xffff, 0x0)</Data>");
      Assert.Equal(0x116, CrashEventParser.Parse(Record(unnamed), CrashEventKind.StopError, "BugCheck").StopCode);
      string none = EventXml("BugCheck", 1001, 2, Now, 2, "");
      CrashEvent fromText = CrashEventParser.Parse(Record(none, "The computer has rebooted from a bugcheck.  The bugcheck was: 0x00000133 (0x1, 0x1e00)."),
        CrashEventKind.StopError, "BugCheck");
      Assert.Equal(0x133, fromText.StopCode);
      Assert.Null(CrashEventParser.ParseStopCode("no number"));
      Assert.Null(CrashEventParser.ParseStopCode("0x0"));
    }

    [Fact]
    public void ParsesDisplayDiskFileSystemAndHardwareErrorDevices() {
      CrashEvent tdr = CrashEventParser.Parse(Record(EventXml("Display", 4101, 3, Now, 3, "<Data>nvlddmkm</Data><Data></Data>"),
        "Display driver nvlddmkm stopped responding and has successfully recovered."), CrashEventKind.DisplayDriverReset, "Display");
      Assert.Equal("nvlddmkm", tdr.Device);
      CrashEvent tdrData = CrashEventParser.Parse(Record(EventXml("Display", 4101, 3, Now, 4, "<Data>amdkmdag</Data>")),
        CrashEventKind.DisplayDriverReset, "Display");
      Assert.Equal("amdkmdag", tdrData.Device);

      CrashEvent disk = CrashEventParser.Parse(Record(EventXml("disk", 7, 2, Now, 5, "<Data>\\Device\\Harddisk1\\DR1</Data>"),
        "The device, \\Device\\Harddisk1\\DR1, has a bad block."), CrashEventKind.DiskError, "disk");
      Assert.Equal("Harddisk1", disk.Device);
      CrashEvent retried = CrashEventParser.Parse(Record(EventXml("disk", 153, 3, Now, 6, "<Data>\\Device\\00000035</Data>"),
        "The IO operation at logical block address 0x1234 for Disk 2 (PDO name: \\Device\\00000035) was retried."),
        CrashEventKind.DiskError, "disk");
      Assert.Equal("Harddisk2", retried.Device);

      CrashEvent ntfs = CrashEventParser.Parse(Record(EventXml("Microsoft-Windows-Ntfs", 55, 2, Now, 7,
        "<Data Name='DriveName'>C:</Data><Data Name='DeviceName'>\\Device\\HarddiskVolume3</Data>")),
        CrashEventKind.FileSystemError, "Microsoft-Windows-Ntfs");
      Assert.Equal("C:", ntfs.Device);

      CrashEvent whea = CrashEventParser.Parse(Record(EventXml(WheaWatcher.Provider, 19, 3, Now, 8, "<Data Name='ApicId'>4</Data>"),
        "A corrected hardware error has occurred.\r\n\r\nReported by component: Processor Core\r\nError Source: Corrected Machine Check"),
        CrashEventKind.HardwareError, WheaWatcher.Provider);
      Assert.True(whea.Corrected);
      Assert.Equal("Processor Core", whea.Device);
    }

    [Fact]
    public void EventSourceQueriesFiltersOurCrashesScrubsAndReadsCrashReports() {
      List<(string Query, string Provider, string Channel)> queries = new List<(string, string, string)>();
      IEnumerable<WheaRecord> Reader(string query, string provider, string channel) {
        queries.Add((query, provider, channel));
        switch (provider) {
          case WindowsCrashEventSource.KernelPower:
            return new[] { Record(KernelPower41(Now.AddDays(-2), 0)) };
          case WindowsCrashEventSource.StopErrorProvider:
            return new[] { Record(BugCheck1001(Now.AddDays(-3), "0x00000124 (0x0)"),
              "The bugcheck was: 0x00000124. A dump was saved in: C:\\Users\\" + UserName + "\\dump.dmp") };
          case "Application Error":
            return new[] {
              Record(EventXml("Application Error", 1000, 2, Now.AddDays(-1), 20, "<Data>OpenHardwareMonitor.exe</Data><Data>1.2.0</Data>")),
              Record(EventXml("Application Error", 1000, 2, Now.AddDays(-1), 21, "<Data>game.exe</Data><Data>1.0</Data>"))
            };
          case "disk":
            // An information record must not pass the level filter.
            return new[] { Record(EventXml("disk", 7, 4, Now.AddDays(-1), 30, "<Data>\\Device\\Harddisk0\\DR0</Data>")) };
          default:
            return Array.Empty<WheaRecord>();
        }
      }
      string folder = Path.Combine(Path.GetTempPath(), "ohm-pc-doctor-tests", Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(folder);
      try {
        DateTime local = Now.AddDays(-1).AddSeconds(40).ToLocalTime();
        File.WriteAllText(Path.Combine(folder, CrashReport.FilePrefix + local.ToString("yyyyMMdd-HHmmss") + ".txt"), "report");
        File.WriteAllText(Path.Combine(folder, CrashReport.FilePrefix + Now.AddDays(-60).ToLocalTime().ToString("yyyyMMdd-HHmmss") + ".txt"), "old");
        WindowsCrashEventSource source = new WindowsCrashEventSource(Reader, folder, Privacy);
        (List<CrashEvent> events, string? problem) = source.Read(Now.AddDays(-30));
        Assert.Null(problem);
        Assert.Contains(queries, q => q.Channel == "Application" && q.Provider == ".NET Runtime");
        Assert.Contains(queries, q => q.Query.Contains("(EventID=7 or EventID=11 or EventID=51 or EventID=153)") && q.Query.Contains("Level<=3"));
        Assert.Equal(3, events.Count); // restart, stop error, one app crash (the report a minute later is the same crash)
        Assert.Equal(CrashEventKind.AppCrash, events[0].Kind);
        Assert.Equal("Application Error", events[0].Provider);
        Assert.DoesNotContain(events, e => e.Kind == CrashEventKind.DiskError);
        Assert.All(events, e => Assert.DoesNotContain(UserName, e.Message, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0x124, events.Single(e => e.Kind == CrashEventKind.StopError).StopCode);
        Assert.Contains("TimeCreated[@SystemTime>='", WindowsCrashEventSource.XPath(WindowsCrashEventSource.Queries[0], Now));
      } finally {
        Directory.Delete(folder, true);
      }
    }

    [Fact]
    public void ALogThatCannotBeOpenedIsReportedOnce() {
      IEnumerable<WheaRecord> Reader(string q, string p, string c) => throw new System.ComponentModel.Win32Exception(5);
      (List<CrashEvent> events, string? problem) = new WindowsCrashEventSource(Reader, null, Privacy).Read(Now.AddDays(-30));
      Assert.Empty(events);
      Assert.Contains("could not be read", problem);
      CrashAnalysis a = CrashAnalyzer.Analyze(new CrashAnalysisInput { NowUtc = Now, Events = events, Problem = problem });
      Assert.Equal(HealthVerdict.NotEnoughData, a.Verdict);
    }

    // ---- stop codes ----------------------------------------------------------------

    [Fact]
    public void StopCodeTableNamesCommonCodes() {
      Assert.Equal("WHEA_UNCORRECTABLE_ERROR", StopCodes.Describe(0x124).Name);
      Assert.Equal("Hardware", StopCodes.Describe(0x124).Category);
      Assert.Equal("CLOCK_WATCHDOG_TIMEOUT", StopCodes.Describe(0x101).Name);
      Assert.Equal("VIDEO_TDR_FAILURE", StopCodes.Describe(0x116).Name);
      Assert.Equal("MEMORY_MANAGEMENT", StopCodes.Describe(0x1A).Name);
      Assert.Equal("DPC_WATCHDOG_VIOLATION", StopCodes.Describe(0x133).Name);
      // The 0x10000000 flag Windows sets on some codes is ignored.
      Assert.Equal("SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", StopCodes.Describe(0x1000007E).Name);
      Assert.Equal("0x0000009F DRIVER_POWER_STATE_FAILURE", StopCodes.Describe(0x9F).Title);
      StopCodeInfo unknown = StopCodes.Describe(0xDEAD);
      Assert.Equal("", unknown.Name);
      Assert.Equal("0x0000DEAD", unknown.Title);
      Assert.NotEmpty(unknown.Hint);
      List<StopCodeInfo> all = StopCodes.All.ToList();
      Assert.True(all.Count >= 30);
      Assert.Equal(all.Count, all.Select(i => i.Name).Distinct().Count());
      Assert.All(all, i => {
        Assert.Matches("^[A-Z0-9_]+$", i.Name);
        Assert.Contains(i.Category, new[] { "Hardware", "Memory", "Storage", "Graphics", "Power", "Driver", "System" });
        Assert.EndsWith(".", i.Hint);
      });
    }

    // ---- correlation ---------------------------------------------------------------

    /// <summary>A history with a busy, hot or idle stretch before each given moment, recorded until a minute before it.</summary>
    private static MemoryHistorySource History(params (DateTime Time, double GpuLoad, double GpuWatts, double CpuLoad, double Psu, double GpuTemp)[] moments) {
      MemoryHistorySource h = new MemoryHistorySource("the 24-hour sensor history", TimeSpan.FromDays(400));
      Dictionary<DoctorSignal, List<SignalSample>> s = new Dictionary<DoctorSignal, List<SignalSample>>();
      foreach (DoctorSignal sig in new[] { DoctorSignal.GpuLoad, DoctorSignal.GpuPower, DoctorSignal.CpuLoad, DoctorSignal.PsuOutputPower,
        DoctorSignal.GpuTemperature, DoctorSignal.CpuTemperature })
        s[sig] = new List<SignalSample>();
      foreach (var m in moments) {
        for (int i = 20; i >= 2; i--) {
          DateTime t = m.Time.AddMinutes(-i * 0.5);
          s[DoctorSignal.GpuLoad].Add(new SignalSample(t, m.GpuLoad));
          s[DoctorSignal.GpuPower].Add(new SignalSample(t, m.GpuWatts, m.GpuWatts + 5));
          s[DoctorSignal.CpuLoad].Add(new SignalSample(t, m.CpuLoad));
          s[DoctorSignal.PsuOutputPower].Add(new SignalSample(t, m.Psu, m.Psu + 8));
          s[DoctorSignal.GpuTemperature].Add(new SignalSample(t, m.GpuTemp));
          s[DoctorSignal.CpuTemperature].Add(new SignalSample(t, 65));
        }
      }
      foreach (var pair in s)
        h.Set(pair.Key, pair.Key.ToString(), "Stub hardware", pair.Value);
      return h;
    }

    private static CrashEvent Restart(DateTime t, long? stop = null, bool button = false) => new CrashEvent {
      TimeUtc = t, Kind = CrashEventKind.UnexpectedRestart, Provider = WindowsCrashEventSource.KernelPower, EventId = 41, Level = 1,
      StopCode = stop, PowerButton = button
    };

    [Fact]
    public void ThreeRestartsUnderHeavyGpuLoadAtHighPowerGiveAMediumConfidencePattern() {
      DateTime[] times = { Now.AddDays(-20), Now.AddDays(-11), Now.AddDays(-2) };
      MemoryHistorySource h = History(times.Select(t => (t, 98.0, 280.0, 40.0, 330.0, 78.0)).ToArray());
      CrashAnalysis a = CrashAnalyzer.Analyze(new CrashAnalysisInput {
        NowUtc = Now, Events = times.Select(t => Restart(t)).ToList(), History = h
      });
      Assert.Equal(3, a.Restarts);
      HealthItem item = a.Findings[0];
      Assert.Equal("Unexpected restarts", item.Name);
      Assert.Equal(HealthVerdict.Watch, item.Verdict);
      Assert.Equal(HealthConfidence.Medium, item.Confidence);
      Assert.Equal("3 unexpected restarts this month, each under heavy GPU load at 300+ W: a power supply or GPU stability issue is possible (medium confidence).",
        item.Headline);
      Assert.Contains(item.Evidence, e => e.StartsWith("3 of the 3 restarts"));
      Assert.Contains("correlation, not proof", item.Limits);
      Assert.All(a.Incidents, i => Assert.True(i.Context.HasReadings));
      Assert.Contains("GPU 98 %, 285 W, 78 °C", a.Incidents[0].Context.Summary);
    }

    [Fact]
    public void HotUsesEachChipsLimitAndTheFixedValuesOnlyWhenNothingIsKnown() {
      SignalBinding cpuWithTjMax = new SignalBinding {
        Signal = DoctorSignal.CpuTemperature, HardwareType = HardwareType.CPU, TemperatureLimit = 100
      };
      SignalBinding cpuWithout = new SignalBinding { Signal = DoctorSignal.CpuTemperature, HardwareType = HardwareType.CPU };
      SignalBinding gpu = new SignalBinding { Signal = DoctorSignal.GpuTemperature, HardwareType = HardwareType.GpuNvidia };
      SignalBinding unknown = new SignalBinding { Signal = DoctorSignal.GpuTemperature };
      Assert.Equal(100, CrashThresholds.CpuHotLimit(cpuWithTjMax));
      Assert.Equal(95, CrashThresholds.CpuHotLimit(cpuWithout));
      Assert.Equal(90, CrashThresholds.CpuHotLimit(null));
      Assert.Equal(StressService.DefaultGpuTemperatureLimit, CrashThresholds.GpuHotLimit(gpu));
      Assert.Equal(85, CrashThresholds.GpuHotLimit(unknown));
      Assert.Equal(85, CrashThresholds.GpuHotLimit(null));

      // Three restarts at moderate load with the graphics card at 88 °C: hot only when nothing is known about it.
      DateTime[] times = { Now.AddDays(-9), Now.AddDays(-6), Now.AddDays(-3) };
      MemoryHistorySource stub = History(times.Select(t => (t, 50.0, 120.0, 50.0, 200.0, 88.0)).ToArray());
      CrashAnalysis fallback = CrashAnalyzer.Analyze(new CrashAnalysisInput {
        NowUtc = Now, Events = times.Select(t => Restart(t)).ToList(), History = stub
      });
      Assert.Contains("temperature limit", fallback.Findings[0].Headline);

      MemoryHistorySource known = History(times.Select(t => (t, 50.0, 120.0, 50.0, 200.0, 88.0)).ToArray());
      known.Set(new SignalBinding {
        Signal = DoctorSignal.GpuTemperature, SensorName = "GPU Core", HardwareName = "Example GPU",
        HardwareType = HardwareType.GpuNvidia, TemperatureLimit = StressService.DefaultGpuTemperatureLimit,
        Identifier = "/gpu-nvidia/0/temperature/0"
      }, stub.Read(DoctorSignal.GpuTemperature, DateTime.MinValue, DateTime.MaxValue));
      CrashAnalysis byLimit = CrashAnalyzer.Analyze(new CrashAnalysisInput {
        NowUtc = Now, Events = times.Select(t => Restart(t)).ToList(), History = known
      });
      Assert.DoesNotContain("temperature limit", byLimit.Findings[0].Headline);
    }

    [Fact]
    public void PatternConfidenceFollowsTheEvidenceThresholds() {
      Assert.Equal(HealthConfidence.None, CrashAnalyzer.PatternConfidence(1, 1));
      Assert.Equal(HealthConfidence.Low, CrashAnalyzer.PatternConfidence(2, 2));
      Assert.Equal(HealthConfidence.Low, CrashAnalyzer.PatternConfidence(2, 3));
      Assert.Equal(HealthConfidence.Low, CrashAnalyzer.PatternConfidence(3, 4 + 1));
      Assert.Equal(HealthConfidence.Medium, CrashAnalyzer.PatternConfidence(3, 4));
      Assert.Equal(HealthConfidence.Medium, CrashAnalyzer.PatternConfidence(30, 30)); // never high from correlation alone
    }

    [Fact]
    public void APatternNeedsTwoIncidentsWithReadingsAndTwoThirdsOfThem() {
      DateTime a = Now.AddDays(-5), b = Now.AddDays(-3), c = Now.AddDays(-1);
      // One incident with readings: no pattern.
      MemoryHistorySource one = History((a, 99, 300, 30, 340, 70));
      CrashAnalysis single = CrashAnalyzer.Analyze(new CrashAnalysisInput { NowUtc = Now, Events = new[] { Restart(a), Restart(b) }, History = one });
      Assert.DoesNotContain("possible", single.Findings[0].Headline);
      Assert.Contains("too few to see a pattern", single.Findings[0].Headline);
      Assert.Equal(HealthConfidence.Medium, single.Findings[0].Confidence); // two restarts are a fact

      // Two of three match (two thirds): a low-confidence pattern.
      MemoryHistorySource two = History((a, 99, 300, 30, 340, 70), (b, 97, 290, 35, 320, 72), (c, 5, 20, 3, 90, 40));
      CrashAnalysis partial = CrashAnalyzer.Analyze(new CrashAnalysisInput {
        NowUtc = Now, Events = new[] { Restart(a), Restart(b), Restart(c) }, History = two
      });
      Assert.Contains("2 of them under heavy GPU load", partial.Findings[0].Headline);
      Assert.Equal(HealthConfidence.Low, partial.Findings[0].Confidence);

      // One of three: nothing in common.
      MemoryHistorySource mixed = History((a, 99, 300, 30, 340, 70), (b, 50, 100, 90, 150, 60), (c, 30, 50, 50, 120, 50));
      CrashAnalysis none = CrashAnalyzer.Analyze(new CrashAnalysisInput {
        NowUtc = Now, Events = new[] { Restart(a), Restart(b), Restart(c) }, History = mixed
      });
      Assert.Contains("no load, power or temperature pattern", none.Findings[0].Headline);
    }

    [Fact]
    public void IdleRestartsPointAwayFromThePowerSupply() {
      DateTime[] times = { Now.AddDays(-9), Now.AddDays(-6), Now.AddDays(-1) };
      CrashAnalysis a = CrashAnalyzer.Analyze(new CrashAnalysisInput {
        NowUtc = Now, Events = times.Select(t => Restart(t)).ToList(),
        History = History(times.Select(t => (t, 2.0, 15.0, 4.0, 85.0, 38.0)).ToArray())
      });
      Assert.Contains("each at idle or light load", a.Findings[0].Headline);
      Assert.Contains("more likely than the power supply", a.Findings[0].Headline);
    }

    [Fact]
    public void ReadingsTooFarBeforeARestartAreNotUsed() {
      DateTime t = Now.AddDays(-1);
      // The history stops 45 minutes before the restart: the app was closed, or the PC was off.
      MemoryHistorySource h = History((t.AddMinutes(-45), 99, 300, 30, 340, 70));
      IncidentContext c = CrashAnalyzer.Context(h, null, t, CrashThresholds.MaxGapRestart, Now);
      Assert.False(c.HasReadings);
      Assert.Contains("not recording", c.Missing);
      // Within the gap allowed for a restart (ten-minute autosave plus boot), they are used.
      MemoryHistorySource near = History((t.AddMinutes(-12), 99, 300, 30, 340, 70));
      Assert.True(CrashAnalyzer.Context(near, null, t, CrashThresholds.MaxGapRestart, Now).HasReadings);
      // A display reset is logged as it happens: the same gap is too far.
      Assert.False(CrashAnalyzer.Context(near, null, t, CrashThresholds.MaxGapLive, Now).HasReadings);
      // Older than the history reaches.
      MemoryHistorySource day = new MemoryHistorySource("the 24-hour sensor history", TimeSpan.FromHours(24));
      day.Set(DoctorSignal.CpuLoad, "CPU Total", "CPU", new[] { new SignalSample(Now.AddHours(-1), 10) });
      Assert.Contains("older than", CrashAnalyzer.Context(day, null, Now.AddDays(-3), 20, Now).Missing);
    }

    [Fact]
    public void RestartAndStopErrorOfOneCrashAreMergedAndPowerButtonRestartsAreLeftOutOfPatterns() {
      DateTime t = Now.AddDays(-4);
      CrashEvent kp = Restart(t);
      CrashEvent stop = new CrashEvent { TimeUtc = t.AddMinutes(1), Kind = CrashEventKind.StopError, Provider = "BugCheck", EventId = 1001, Level = 2, StopCode = 0x124 };
      CrashEvent whea = new CrashEvent { TimeUtc = t.AddMinutes(1), Kind = CrashEventKind.HardwareError, Provider = WheaWatcher.Provider, EventId = 18, Level = 2, Device = "Processor Core" };
      DateTime p1 = Now.AddDays(-3), p2 = Now.AddDays(-2);
      CrashAnalysis a = CrashAnalyzer.Analyze(new CrashAnalysisInput {
        NowUtc = Now, Events = new[] { kp, stop, whea, Restart(p1, null, true), Restart(p2, null, true) },
        History = History((t, 99, 300, 30, 340, 70), (p1, 99, 300, 30, 340, 70), (p2, 99, 300, 30, 340, 70))
      });
      Assert.Equal(3, a.Restarts);
      CrashIncident crash = a.Incidents.Single(i => i.Kind == CrashEventKind.StopError);
      Assert.Equal(3, crash.Events.Count);
      Assert.Equal("Blue screen 0x00000124 WHEA_UNCORRECTABLE_ERROR", crash.Title);
      Assert.Equal(2, a.Incidents.Count(i => i.PowerButton));
      Assert.Equal("Switched off with the power button", a.Incidents.First(i => i.PowerButton).Title);
      // Only one restart with readings is left once the power button ones are excluded: no pattern.
      Assert.DoesNotContain("possible", a.Findings[0].Headline);
      Assert.Contains(a.Findings[0].Evidence, e => e.StartsWith("Twice the power button"));
      HealthItem stops = a.Findings.Single(f => f.Name == "Stop errors");
      Assert.StartsWith("Blue screen 0x00000124 WHEA_UNCORRECTABLE_ERROR once this month", stops.Headline);
      Assert.Equal(HealthConfidence.Low, stops.Confidence);
      HealthItem errors = a.Findings.Single(f => f.Name == "Hardware errors (WHEA)");
      Assert.Equal(HealthVerdict.Problem, errors.Verdict);
    }

    [Fact]
    public void ManyRestartsAreAProblemAndNoneIsGood() {
      List<CrashEvent> five = Enumerable.Range(1, 5).Select(i => Restart(Now.AddDays(-i * 5))).ToList();
      CrashAnalysis many = CrashAnalyzer.Analyze(new CrashAnalysisInput { NowUtc = Now, Events = five });
      Assert.Equal(HealthVerdict.Problem, many.Findings[0].Verdict);
      Assert.Equal(HealthConfidence.High, many.Findings[0].Confidence);
      Assert.Contains("5 unexpected restarts this month", many.Findings[0].Headline);
      Assert.Equal(HealthVerdict.Problem, many.Verdict);

      CrashAnalysis quiet = CrashAnalyzer.Analyze(new CrashAnalysisInput { NowUtc = Now, Events = Array.Empty<CrashEvent>() });
      Assert.Equal(HealthVerdict.Good, quiet.Verdict);
      Assert.Equal("No unexpected restarts or blue screens this month.", quiet.Headline);

      // Events older than the period are left out.
      CrashAnalysis old = CrashAnalyzer.Analyze(new CrashAnalysisInput { NowUtc = Now, Events = new[] { Restart(Now.AddDays(-45)) } });
      Assert.Equal(0, old.Restarts);
    }

    [Fact]
    public void DisplayResetsDiskErrorsAndAppCrashesBecomeTheirOwnFindings() {
      List<CrashEvent> events = new List<CrashEvent>();
      for (int i = 0; i < 4; i++)
        events.Add(new CrashEvent { TimeUtc = Now.AddDays(-i - 1), Kind = CrashEventKind.DisplayDriverReset, Provider = "Display", EventId = 4101, Level = 3, Device = "nvlddmkm" });
      for (int i = 0; i < 12; i++)
        events.Add(new CrashEvent { TimeUtc = Now.AddDays(-2).AddMinutes(i), Kind = CrashEventKind.DiskError, Provider = "disk", EventId = 7, Level = 2, Device = "Harddisk1" });
      events.Add(new CrashEvent { TimeUtc = Now.AddDays(-1), Kind = CrashEventKind.AppCrash, Provider = "Application Error", EventId = 1000, Level = 2 });
      CrashAnalysis a = CrashAnalyzer.Analyze(new CrashAnalysisInput { NowUtc = Now, Events = events });
      HealthItem tdr = a.Findings.Single(f => f.Name == "Display driver resets");
      Assert.Equal(HealthVerdict.Watch, tdr.Verdict);
      Assert.Contains("(nvlddmkm)", tdr.Headline);
      HealthItem disk = a.Findings.Single(f => f.Name == "Disk errors (Harddisk1)");
      Assert.Equal(HealthVerdict.Watch, disk.Verdict);
      Assert.Contains("12 disk errors on Harddisk1", disk.Headline);
      // A storm of the same error within an hour is one row in the list.
      CrashIncident storm = a.Incidents.Single(i => i.Kind == CrashEventKind.DiskError);
      Assert.Equal(12, storm.Count);
      Assert.Equal("12 × disk error on Harddisk1", storm.Title);
      Assert.Equal("OHM Bench", a.Findings.Single(f => f.Name == "OHM Bench crashes").Area);
      Assert.Equal(12, a.DiskErrors);
      Assert.Equal(4, a.DisplayResets);
    }

    [Fact]
    public void TheThrottlingLogSaysWhatRanInFront() {
      DateTime t = Now.AddDays(-1);
      ThrottleEvent e = new ThrottleEvent(new ThrottleEpisode {
        StartUtc = t.AddMinutes(-4), Seconds = 120, Device = ThrottleDevice.Gpu, HardwareName = "GPU", Reason = ThrottleReason.Power, App = "game.exe"
      });
      IncidentContext c = CrashAnalyzer.Context(History((t, 99, 300, 30, 340, 70)), new[] { e }, t, CrashThresholds.MaxGapRestart, Now);
      Assert.Equal("game.exe", c.App);
      Assert.Equal("the graphics card was power-limited", c.Throttling);
      Assert.True(c.HeavyGpu && c.HighPower && !c.Idle);
      Assert.Equal("power supply output", c.PowerBasis);
      // An episode an hour before is not "in front".
      ThrottleEvent early = new ThrottleEvent(new ThrottleEpisode { StartUtc = t.AddHours(-1), Seconds = 10, App = "other.exe" });
      Assert.Null(CrashAnalyzer.Context(null, new[] { early }, t, CrashThresholds.MaxGapRestart, Now).App);
    }

    [Fact]
    public void WithoutPowerSupplyTelemetryComponentPowerIsUsed() {
      DateTime t = Now.AddDays(-1);
      MemoryHistorySource h = new MemoryHistorySource("h", TimeSpan.FromDays(10));
      h.Set(DoctorSignal.GpuPower, "GPU Power", "GPU", Enumerable.Range(1, 10).Select(i => new SignalSample(t.AddMinutes(-i * 0.5), 200)));
      h.Set(DoctorSignal.CpuPower, "CPU Package", "CPU", Enumerable.Range(1, 10).Select(i => new SignalSample(t.AddMinutes(-i * 0.5), 90)));
      IncidentContext c = CrashAnalyzer.Context(h, null, t, CrashThresholds.MaxGapLive, Now);
      Assert.Equal(290, c.Power);
      Assert.Equal("processor and graphics card together", c.PowerBasis);
      Assert.True(c.HighPower);
    }

    // ---- history adapter -----------------------------------------------------------

    [Fact]
    public void SensorTreeAdapterFindsSignalsAndReducesToBuckets() {
      ReportsTests.StubComputer pc = new ReportsTests.StubComputer();
      ReportsTests.StubHardware psu = new ReportsTests.StubHardware("Corsair HX1000i", HardwareType.Psu, "psu", "0");
      psu.Add("+12V", SensorType.Voltage, 12.1f);
      psu.Add("Output", SensorType.Power, 400);
      ReportsTests.StubHardware sio = new ReportsTests.StubHardware("Nuvoton NCT6798D", HardwareType.SuperIO, "lpc", "nct6798d");
      sio.Add("+12V", SensorType.Voltage, 12.2f);
      sio.Add("+5V", SensorType.Voltage, 5.0f);
      ReportsTests.StubHardware cpu = new ReportsTests.StubHardware("Test CPU", HardwareType.CPU, "intelcpu", "0");
      ReportsTests.StubSensor load = cpu.Add("CPU Total", SensorType.Load, 50);
      DateTime start = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
      for (int i = 0; i < 20; i++)
        load.History.Add(new SensorValue(10 * (i % 4), start.AddSeconds(i * 5)));
      pc.List.AddRange(new IHardware[] { cpu, sio, psu });
      var found = DoctorSignals.Find(pc);
      SignalBinding rail12 = found.Single(f => f.Binding.Signal == DoctorSignal.Rail12V).Binding;
      Assert.Equal(HardwareType.Psu, rail12.HardwareType);
      Assert.False(rail12.Approximate);
      SignalBinding rail5 = found.Single(f => f.Binding.Signal == DoctorSignal.Rail5V).Binding;
      Assert.True(rail5.Approximate);
      Assert.Equal("+5V on Nuvoton NCT6798D", rail5.Source);

      SensorTreeHistorySource source = SensorTreeHistorySource.Capture(pc);
      IReadOnlyList<SignalSample> samples = source.Read(DoctorSignal.CpuLoad, start.AddHours(-1), start.AddHours(1));
      Assert.Equal(4, samples.Count); // 100 s of 5 s readings in 30 s buckets
      Assert.Equal(70 / 6.0, samples[0].Value, 6); // 0, 10, 20, 30, 0, 10
      Assert.Equal(30, samples[0].Max, 6);
      Assert.Equal("the 24-hour sensor history", source.Name);
    }

    // ---- power supply --------------------------------------------------------------

    [Fact]
    public void PowerSupplyMath() {
      Assert.Equal(92, PsuMath.Efficiency(500, 460)!.Value, 6);
      Assert.Null(PsuMath.Efficiency(20, 18)); // too little input to trust
      Assert.Null(PsuMath.Efficiency(400, 420)); // output above input is a reading problem
      Assert.Null(PsuMath.Efficiency(400, 150)); // under 50 % too
      Assert.Null(PsuMath.Efficiency(null, 100));
      Assert.Equal(41.2, PsuMath.LoadPercent(412, 1000)!.Value, 6);
      Assert.Null(PsuMath.LoadPercent(412, null));
      Assert.Equal(2, PsuMath.Deviation(12.24, 12), 6);
      Assert.Equal(-5, PsuMath.Deviation(3.135, 3.3), 6);
      Assert.Equal(4, PsuMath.LoadBand(412, 1000));
      Assert.Equal(8, PsuMath.LoadBand(412, null));
      Assert.Equal("40–50 % load", PsuMath.BandText(4, true));
    }

    [Fact]
    public void ReadsCorsairAndMsiTelemetry() {
      ReportsTests.StubHardware corsair = new ReportsTests.StubHardware("Corsair HX1000i", HardwareType.Psu, "psu", "corsair", "0");
      corsair.Add("VRM", SensorType.Temperature, 41);
      corsair.Add("Case", SensorType.Temperature, 36);
      corsair.Add("PSU Fan", SensorType.Fan, 0);
      corsair.Add("Input", SensorType.Voltage, 230);
      corsair.Add("+12V", SensorType.Voltage, 12.08f);
      corsair.Add("+5V", SensorType.Voltage, 5.02f);
      corsair.Add("+3.3V", SensorType.Voltage, 3.31f);
      corsair.Add("+12V", SensorType.Current, 30);
      corsair.Add("+12V", SensorType.Power, 362);
      corsair.Add("Input", SensorType.Power, 450);
      corsair.Add("Output", SensorType.Power, 414);
      PsuTelemetry t = PsuTelemetry.Read(corsair);
      Assert.Equal(1000, t.RatedWatts);
      Assert.Equal(92, t.Efficiency!.Value, 6);
      Assert.False(t.EfficiencyReported);
      Assert.Equal(41.4, t.LoadPercent!.Value, 3);
      Assert.Equal(41, t.Temperature);
      Assert.Equal("VRM", t.TemperatureName);
      Assert.Equal(3, t.Rails.Count);
      Assert.Equal(362, t.Rails[0].Watts);

      ReportsTests.StubHardware msi = new ReportsTests.StubHardware("MSI MEG Ai1300P", HardwareType.Psu, "psu", "msi", "0");
      msi.Add("Case", SensorType.Temperature, 38);
      msi.Add("+12V", SensorType.Voltage, 12.0f);
      msi.Add("Efficiency", SensorType.Level, 90);
      msi.Add("Output", SensorType.Power, 500);
      PsuTelemetry m = PsuTelemetry.Read(msi);
      Assert.Equal(1300, m.RatedWatts);
      Assert.Equal(90, m.Efficiency);
      Assert.True(m.EfficiencyReported);
    }

    private static MemoryHistorySource PsuHistory(Func<int, double> efficiency, Func<int, double> temperature, int days = 6) {
      MemoryHistorySource h = new MemoryHistorySource("long history", TimeSpan.FromDays(30));
      List<SignalSample> output = new List<SignalSample>(), input = new List<SignalSample>(), temp = new List<SignalSample>();
      DateTime start = Now.AddDays(-days);
      for (int i = 0; i < days * 48; i++) {
        DateTime t = start.AddMinutes(30 * i);
        double o = i % 2 == 0 ? 450 : 150; // 45 % and 15 % of 1000 W
        double e = efficiency(i) / 100;
        output.Add(new SignalSample(t, o));
        input.Add(new SignalSample(t, o / e));
        temp.Add(new SignalSample(t, temperature(i) + (o > 300 ? 8 : 0)));
      }
      h.Set(DoctorSignal.PsuOutputPower, "Output", "Corsair HX1000i", output);
      h.Set(DoctorSignal.PsuInputPower, "Input", "Corsair HX1000i", input);
      h.Set(DoctorSignal.PsuTemperature, "VRM", "Corsair HX1000i", temp);
      return h;
    }

    private static PsuTelemetry Hx1000i => new PsuTelemetry {
      Name = "Corsair HX1000i", RatedWatts = 1000, InputWatts = 489, OutputWatts = 450, Efficiency = 92, LoadPercent = 45, Temperature = 40,
      Rails = new List<PsuRail> { new PsuRail { Name = "+12V", Nominal = 12, Volts = 12.05, Source = "Corsair HX1000i" } }
    };

    [Fact]
    public void EfficiencyDropAtTheSameLoadIsAnAnomaly() {
      int n = 6 * 48;
      MemoryHistorySource h = PsuHistory(i => i < n / 2 ? 92 : 88, i => 35);
      PsuAnalysis a = PsuAnalyzer.Analyze(new PsuAnalysisInput { NowUtc = Now, Telemetry = Hx1000i, History = h });
      PsuAnomaly drop = a.Anomalies.Single(x => x.Kind == "Efficiency");
      Assert.Equal(-4, drop.Change, 1);
      Assert.Equal(HealthConfidence.Medium, drop.Confidence); // both load bands agree
      Assert.Equal(HealthVerdict.Watch, a.Finding.Verdict);
      Assert.Contains("dropped 4.0 points", a.Finding.Headline);

      PsuAnalysis steady = PsuAnalyzer.Analyze(new PsuAnalysisInput { NowUtc = Now, Telemetry = Hx1000i, History = PsuHistory(i => 92, i => 35) });
      Assert.Empty(steady.Anomalies);
      Assert.Equal(HealthVerdict.Good, steady.Finding.Verdict);
      Assert.Equal(HealthConfidence.Medium, steady.Finding.Confidence);
      Assert.Equal("Efficiency and temperature at the same load have not changed over the last 6 days.", steady.Finding.Headline);
      Assert.Equal("Corsair HX1000i: 450 W out of 1000 W (45 %), 92 % efficient, 40 °C.", steady.Finding.Evidence[0]);

      // One day is too short to call a change over time.
      PsuAnalysis shortHistory = PsuAnalyzer.Analyze(new PsuAnalysisInput {
        NowUtc = Now, Telemetry = Hx1000i, History = PsuHistory(i => i < 24 ? 92 : 85, i => 35, 1)
      });
      Assert.Empty(shortHistory.Anomalies);
      Assert.Equal(HealthConfidence.Low, shortHistory.Finding.Confidence);
    }

    [Fact]
    public void TemperatureRiseAtTheSameLoadIsAnAnomaly() {
      int n = 6 * 48;
      PsuAnalysis a = PsuAnalyzer.Analyze(new PsuAnalysisInput {
        NowUtc = Now, Telemetry = Hx1000i, History = PsuHistory(i => 92, i => i < n / 2 ? 35 : 42)
      });
      PsuAnomaly rise = a.Anomalies.Single(x => x.Kind == "Temperature");
      Assert.Equal(7, rise.Change, 1);
      Assert.Equal(HealthConfidence.Low, rise.Confidence);
      Assert.Contains("°C warmer", a.Finding.Headline);
    }

    [Fact]
    public void RailsAloneNeverGiveAFaultVerdict() {
      List<PsuRail> good = new List<PsuRail> {
        new PsuRail { Name = "+12V", Nominal = 12, Volts = 12.1, Source = "Nuvoton NCT6798D (Super I/O)", Approximate = true },
        new PsuRail { Name = "+5V", Nominal = 5, Volts = 5.04, Source = "Nuvoton NCT6798D (Super I/O)", Approximate = true }
      };
      PsuAnalysis a = PsuAnalyzer.Analyze(new PsuAnalysisInput { NowUtc = Now, BoardRails = good });
      Assert.Equal(HealthVerdict.NotEnoughData, a.Finding.Verdict);
      Assert.Contains("(approximate), within the ATX ±5 % range", a.Finding.Headline);
      Assert.Contains("no verdict on the power supply", a.Finding.Limits);

      List<PsuRail> low = new List<PsuRail> { new PsuRail { Name = "+12V", Nominal = 12, Volts = 11.1, Source = "ITE IT8689E (Super I/O)", Approximate = true } };
      PsuAnalysis b = PsuAnalyzer.Analyze(new PsuAnalysisInput { NowUtc = Now, BoardRails = low });
      Assert.Equal(HealthVerdict.Watch, b.Finding.Verdict);
      Assert.Equal(HealthConfidence.Low, b.Finding.Confidence);
      Assert.Contains("before suspecting the power supply", b.Finding.Headline);
      Assert.False(low[0].WithinTolerance);
      Assert.Equal(-7.5, low[0].DeviationPercent, 6);

      PsuAnalysis none = PsuAnalyzer.Analyze(new PsuAnalysisInput { NowUtc = Now });
      Assert.Equal(HealthVerdict.NotEnoughData, none.Finding.Verdict);
    }

    [Fact]
    public void RailDriftAndDroopAreMeasuredOnlyWithEnoughHistory() {
      List<SignalSample> rail = new List<SignalSample>(), load = new List<SignalSample>();
      DateTime start = Now.AddDays(-6);
      for (int i = 0; i < 6 * 48; i++) {
        DateTime t = start.AddMinutes(30 * i);
        bool heavy = i % 3 == 0;
        rail.Add(new SignalSample(t, 12.20 - 0.24 * i / (6.0 * 48) - (heavy ? 0.5 : 0)));
        load.Add(new SignalSample(t, heavy ? 250 : 40));
      }
      double drift = PsuAnalyzer.RailDrift(rail, 12);
      Assert.InRange(drift, -2.2, -1.4);
      double droop = PsuAnalyzer.RailDroop(rail, load, 12);
      Assert.InRange(droop, 3.5, 4.5);
      Assert.True(double.IsNaN(PsuAnalyzer.RailDrift(rail.Take(30).ToList(), 12)));

      MemoryHistorySource h = new MemoryHistorySource("long history", TimeSpan.FromDays(30));
      h.Set(DoctorSignal.Rail12V, "+12V", "Nuvoton NCT6798D", rail, approximate: true);
      h.Set(DoctorSignal.CpuPower, "CPU Package", "CPU", load);
      PsuAnalysis a = PsuAnalyzer.Analyze(new PsuAnalysisInput {
        NowUtc = Now, History = h,
        BoardRails = new[] { new PsuRail { Name = "+12V", Nominal = 12, Volts = 11.96, Source = "Nuvoton NCT6798D (Super I/O)", Approximate = true } }
      });
      Assert.Contains(a.Anomalies, x => x.Kind == "Rail drift");
      Assert.Contains(a.Anomalies, x => x.Kind == "Rail droop");
      Assert.Equal(HealthVerdict.Watch, a.Finding.Verdict);
      Assert.Equal(HealthConfidence.Low, a.Finding.Confidence); // never more from rails alone
      Assert.Contains("approximate", a.Finding.Headline);
    }

    // ---- BIOS and driver before/after ----------------------------------------------

    private static readonly DateTime Update = new DateTime(2026, 3, 3, 9, 0, 0, DateTimeKind.Utc);

    /// <summary>A history around a change: CPU at 20 % or 90 % load, <paramref name="warmer"/> °C warmer after it.</summary>
    private static MemoryHistorySource UpdateHistory(double warmer) {
      MemoryHistorySource h = new MemoryHistorySource("long history", TimeSpan.FromDays(400));
      List<SignalSample> load = new List<SignalSample>(), temp = new List<SignalSample>(), power = new List<SignalSample>();
      for (int i = -6 * 60 * 2; i < 6 * 60 * 2; i++) {
        DateTime t = Update.AddSeconds(30 * i);
        bool heavy = (i / 40) % 2 == 0;
        double l = heavy ? 90 : 20;
        double after = t >= Update ? warmer : 0;
        load.Add(new SignalSample(t, l));
        temp.Add(new SignalSample(t, (heavy ? 78 : 45) + after));
        power.Add(new SignalSample(t, heavy ? 180 : 40));
      }
      h.Set(DoctorSignal.CpuLoad, "CPU Total", "CPU", load);
      h.Set(DoctorSignal.CpuTemperature, "CPU Package", "CPU", temp);
      h.Set(DoctorSignal.CpuPower, "CPU Package", "CPU", power);
      return h;
    }

    private static BenchmarkResult Bench(DateTime t, double multi, double single = 1000) => new BenchmarkResult {
      TimeUtc = t, CpuName = "Test CPU", CpuMultiThreadScore = multi, CpuSingleThreadScore = single, MemoryReadGBps = 60,
      MemoryLatencyNanoseconds = 70, Threads = 16
    };

    [Fact]
    public void BeforeAfterComparesTheSameLoadAndScores() {
      MemoryHistorySource h = UpdateHistory(4);
      VersionChange change = new VersionChange {
        Kind = VersionKind.Bios, Component = "Motherboard", From = "F14", To = "F15", DetectedUtc = Update, Source = "seen at start",
        Before = BeforeAfterAnalyzer.BandStats(h, Update.AddDays(-1), Update)
      };
      BenchmarkResult[] benchmarks = {
        Bench(Update.AddDays(-9), 10000), Bench(Update.AddDays(-5), 10050), Bench(Update.AddDays(-2), 9980),
        Bench(Update.AddDays(1), 10220, 1005), Bench(Update.AddDays(2), 10230, 998), Bench(Update.AddDays(3), 10210, 1001)
      };
      BeforeAfterResult r = BeforeAfterAnalyzer.Compare(new BeforeAfterInput {
        NowUtc = Update.AddHours(6), Change = change, History = h, Benchmarks = benchmarks
      });
      Assert.Equal("Since the BIOS update on 3 Mar: CPU 4 °C warmer at the same load, all-core score +2 %.", r.Headline);
      BeforeAfterMetric temp = r.Metrics.Single(m => m.Name == "CPU temperature at the same load");
      Assert.Equal(4, temp.Delta, 6);
      Assert.True(temp.Significant && temp.Worse);
      Assert.Equal(HealthConfidence.Medium, temp.Confidence); // two bands, hours on both sides
      BeforeAfterMetric power = r.Metrics.Single(m => m.Name == "CPU power at the same load");
      Assert.False(power.Significant);
      BeforeAfterMetric single = r.Metrics.Single(m => m.Name == "Single-thread score");
      Assert.False(single.Significant);
      BeforeAfterMetric multi = r.Metrics.Single(m => m.Name == "All-core score");
      Assert.Equal(2.2, multi.DeltaPercent, 6);
      Assert.Equal(HealthConfidence.Medium, multi.Confidence);
      Assert.Equal(HealthVerdict.Watch, r.Item.Verdict); // 4 °C warmer at the same load
      Assert.Equal(HealthConfidence.Medium, r.Item.Confidence);
      Assert.Contains(r.Item.Evidence, e => e.StartsWith("CPU temperature at the same load: 61.5 → 65.5 °C (+4.0 °C)"));
      Assert.Contains(r.Item.Evidence, e => e.Contains("within the noise"));
      Assert.Equal("BIOS F14 → F15", r.Item.Name);
    }

    [Fact]
    public void SmallChangesAreWithinTheNoiseAndMissingDataIsSaid() {
      MemoryHistorySource h = UpdateHistory(1);
      VersionChange change = new VersionChange {
        Kind = VersionKind.Bios, From = "1.2", To = "1.3", DetectedUtc = Update, Before = BeforeAfterAnalyzer.BandStats(h, Update.AddDays(-1), Update)
      };
      BeforeAfterResult r = BeforeAfterAnalyzer.Compare(new BeforeAfterInput { NowUtc = Update.AddHours(6), Change = change, History = h });
      Assert.Equal("Since the BIOS update on 3 Mar: no clear change in temperature, power or scores.", r.Headline);
      Assert.Equal(HealthVerdict.Good, r.Item.Verdict);

      BeforeAfterResult empty = BeforeAfterAnalyzer.Compare(new BeforeAfterInput {
        NowUtc = Update.AddHours(6), Change = new VersionChange { Kind = VersionKind.GpuDriver, From = "32.0.15.6094", To = "32.0.15.6614", DetectedUtc = Update }
      });
      Assert.Equal(HealthVerdict.NotEnoughData, empty.Item.Verdict);
      Assert.Contains("graphics driver update on 3 Mar: not enough readings", empty.Headline);
    }

    [Fact]
    public void BandComparisonIsWeightedAndNeedsMinutesOnBothSides() {
      LoadBandStat[] before = {
        new LoadBandStat { Signal = DoctorSignal.CpuTemperature, Band = 0, Mean = 40, Minutes = 100 },
        new LoadBandStat { Signal = DoctorSignal.CpuTemperature, Band = 3, Mean = 80, Minutes = 20 },
        new LoadBandStat { Signal = DoctorSignal.CpuTemperature, Band = 2, Mean = 60, Minutes = 5 }
      };
      LoadBandStat[] after = {
        new LoadBandStat { Signal = DoctorSignal.CpuTemperature, Band = 0, Mean = 41, Minutes = 60 },
        new LoadBandStat { Signal = DoctorSignal.CpuTemperature, Band = 3, Mean = 86, Minutes = 30 },
        new LoadBandStat { Signal = DoctorSignal.CpuTemperature, Band = 2, Mean = 70, Minutes = 300 }
      };
      var c = BeforeAfterAnalyzer.CompareBands(before, after, DoctorSignal.CpuTemperature);
      Assert.Equal(2, c.Bands); // the medium band has only 5 minutes before
      Assert.Equal((1 * 60 + 6 * 20) / 80.0, c.Delta, 6);
      Assert.True(double.IsNaN(BeforeAfterAnalyzer.CompareBands(before, after, DoctorSignal.GpuTemperature).Delta));
      Assert.Equal(3, BeforeAfterAnalyzer.Band(85));
      Assert.Equal(0, BeforeAfterAnalyzer.Band(5));
    }

    [Fact]
    public void ScoreNoiseAndMedian() {
      Assert.Equal(2, BeforeAfterAnalyzer.Median(new[] { 3.0, 1.0, 2.0 }));
      Assert.Equal(2.5, BeforeAfterAnalyzer.Median(new[] { 1.0, 2.0, 3.0, 4.0 }));
      Assert.True(double.IsNaN(BeforeAfterAnalyzer.Median(Array.Empty<double>())));
      Assert.Equal(BeforeAfterThresholds.Score, BeforeAfterAnalyzer.ScoreNoise(new[] { 100.0 }, new[] { 103.0 }));
      // Runs spread over 10 % make a 5 % noise floor.
      Assert.Equal(5, BeforeAfterAnalyzer.ScoreNoise(new[] { 95.0, 100.0, 105.0 }, new[] { 103.0 }), 6);
    }

    [Fact]
    public void StabilityTestPeaksCompareTheSameTest() {
      StressRunRecord Run(DateTime t, double peak) => new StressRunRecord {
        StartedUtc = t, Kind = StressKind.Cpu, Intensity = StressIntensity.Medium, ActualDuration = TimeSpan.FromMinutes(10),
        CpuTemperatureMax = peak, CpuName = "Test CPU", BiosVersion = t < Update ? "F14" : "F15"
      };
      StressRunRecord[] runs = { Run(Update.AddDays(-5), 84), Run(Update.AddDays(-2), 85), Run(Update.AddDays(2), 89), Run(Update.AddDays(4), 90) };
      BeforeAfterResult r = BeforeAfterAnalyzer.Compare(new BeforeAfterInput {
        NowUtc = Update.AddDays(5), Change = new VersionChange { Kind = VersionKind.Bios, From = "F14", To = "F15", DetectedUtc = Update }, Runs = runs
      });
      BeforeAfterMetric peak = r.Metrics.Single();
      Assert.Equal(5, peak.Delta, 6);
      Assert.Equal("Since the BIOS update on 3 Mar: stability test peak 5 °C warmer.", r.Headline);
    }

    // ---- change store --------------------------------------------------------------

    [Fact]
    public void VersionStoreFindsChangesKeepsTheReadingsBeforeAndSurvivesARestart() {
      string dir = Path.Combine(Path.GetTempPath(), "ohm-pc-doctor-tests", Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);
      try {
        VersionChangeStore store = new VersionChangeStore(dir);
        VersionSnapshot first = new VersionSnapshot { BiosVersion = "F14", GpuDrivers = { ("Test GPU", "32.0.15.6094") } };
        Assert.Empty(store.Observe(first, Update.AddDays(-2)));
        Assert.Empty(store.Observe(first, Update.AddDays(-1)));
        MemoryHistorySource h = UpdateHistory(0);
        VersionSnapshot second = new VersionSnapshot { BiosVersion = "F15", GpuDrivers = { ("Test GPU", "32.0.15.6614"), ("Second GPU", "1.0") } };
        List<VersionChange> found = store.Observe(second, Update.AddMinutes(10), h, Update);
        Assert.Equal(2, found.Count);
        VersionChange bios = found.Single(c => c.Kind == VersionKind.Bios);
        Assert.Equal("F14", bios.From);
        Assert.Equal("F15", bios.To);
        Assert.Equal(Update.AddDays(-1), bios.LastSeenOldUtc);
        Assert.NotEmpty(bios.Before);
        Assert.All(bios.Before, s => Assert.True(s.Minutes > 0));
        Assert.Equal("Test GPU", found.Single(c => c.Kind == VersionKind.GpuDriver).Component);

        VersionChangeStore reloaded = new VersionChangeStore(dir);
        Assert.Null(reloaded.LoadProblem);
        Assert.Equal(2, reloaded.Changes.Count);
        Assert.Equal(bios.Before.Count, reloaded.Changes.Single(c => c.Kind == VersionKind.Bios).Before.Count);
        Assert.Empty(reloaded.Observe(second, Update.AddDays(1)));
        Assert.DoesNotContain(UserName, File.ReadAllText(reloaded.FilePath));

        // The stability test history shows an older BIOS change.
        StressRunRecord Run(DateTime t, string bios) => new StressRunRecord { StartedUtc = t, CpuName = "Test CPU", BiosVersion = bios };
        int added = reloaded.Backfill(new[] { Run(Update.AddDays(-90), "F12"), Run(Update.AddDays(-60), "F13"), Run(Update.AddDays(-50), "F13") });
        Assert.Equal(1, added);
        Assert.Equal(0, reloaded.Backfill(new[] { Run(Update.AddDays(-90), "F12"), Run(Update.AddDays(-60), "F13") }));
        VersionChange old = reloaded.Changes[0];
        Assert.Equal("from the stability test history", old.Source);
        Assert.Equal(Update.AddDays(-60), old.DetectedUtc);
        Assert.Equal(Update.AddDays(-90), old.LastSeenOldUtc);
      } finally {
        Directory.Delete(dir, true);
      }
    }

    [Fact]
    public void ADamagedStoreIsMovedAsideNotOverwritten() {
      string dir = Path.Combine(Path.GetTempPath(), "ohm-pc-doctor-tests", Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);
      try {
        File.WriteAllText(Path.Combine(dir, VersionChangeStore.FileName), "{ not json");
        VersionChangeStore store = new VersionChangeStore(dir);
        Assert.NotNull(store.LoadProblem);
        Assert.Empty(store.Changes);
      } finally {
        Directory.Delete(dir, true);
      }
    }

    // ---- the whole doctor and the health report ------------------------------------

    private sealed class FakeEvents : ICrashEventSource {
      public int Reads;
      public List<CrashEvent> Events = new List<CrashEvent>();
      public (List<CrashEvent> Events, string? Problem) Read(DateTime sinceUtc) {
        Reads++;
        return (new List<CrashEvent>(Events), null);
      }
    }

    [Fact]
    public void DoctorServiceCachesTheLogsAndFeedsTheHealthReport() {
      string dir = Path.Combine(Path.GetTempPath(), "ohm-pc-doctor-tests", Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(dir);
      try {
        DateTime now = Now;
        FakeEvents events = new FakeEvents();
        DateTime[] times = { Now.AddDays(-20), Now.AddDays(-11), Now.AddDays(-2) };
        events.Events.AddRange(times.Select(t => Restart(t)));
        events.Events.Add(new CrashEvent { TimeUtc = Now.AddDays(-3), Kind = CrashEventKind.HardwareError, Level = 3, Corrected = true, Provider = WheaWatcher.Provider });
        DoctorService service = new DoctorService(dir, events, () => now);
        DoctorSnapshot snapshot = new DoctorSnapshot {
          History = History(times.Select(t => (t, 98.0, 280.0, 40.0, 330.0, 78.0)).ToArray()), Psu = Hx1000i
        };
        int changed = 0;
        service.Changed += delegate { changed++; };
        DoctorReport report = service.Analyze(snapshot, null, null, null);
        service.Analyze(snapshot, null, null, null);
        Assert.Equal(1, events.Reads);
        Assert.Equal(2, changed);
        now = now.AddMinutes(11);
        service.Analyze(snapshot, null, null, null);
        Assert.Equal(2, events.Reads);
        Assert.Same(service.LatestReport, service.LatestReport);

        List<HealthItem> items = report.ReportItems;
        Assert.Contains(items, i => i.Name == "Unexpected restarts");
        Assert.Contains(items, i => i.Area == PsuAnalyzer.Area);
        Assert.DoesNotContain(items, i => i.Name == "Hardware errors (WHEA)");
        Assert.True(report.Items.Count > items.Count);

        HealthReport health = HealthReportBuilder.Build(new HealthReportInput { NowUtc = Now, DoctorItems = items, Id = "HR-TEST" });
        Assert.Contains(health.Items, i => i.Area == "Crashes" && i.Confidence == HealthConfidence.Medium);
        Assert.Contains(health.Items, i => i.Area == "Power supply");
        Assert.Contains("Power supply", health.ToHtml());
      } finally {
        Directory.Delete(dir, true);
      }
    }
  }
}
