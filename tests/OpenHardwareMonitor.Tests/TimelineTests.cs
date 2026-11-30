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
using OpenHardwareMonitor.Hardware.History;
using OpenHardwareMonitor.Hardware.Reports;
using OpenHardwareMonitor.Hardware.Stress;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The timeline: change detection between hardware snapshots, imported
  /// events, the file, and the rules of the problem timeline with their
  /// evidence and thresholds. Temporary folders only.
  /// </summary>
  public sealed class TimelineTests : IDisposable {

    private readonly string root;
    private static readonly DateTime Now = new DateTime(2026, 11, 30, 23, 0, 0, DateTimeKind.Utc);

    public TimelineTests() {
      root = Path.Combine(Path.GetTempPath(), "ohm-timeline-tests-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(root);
    }

    public void Dispose() {
      try {
        Directory.Delete(root, true);
      } catch (IOException) {
      }
    }

    private static HardwareSnapshot Snapshot(DateTime when, string bios = "F14", string driver = "566.14",
      string microcode = "0x129", string build = "26100.2605", string memory = "32 GB DDR4, 2 modules, 3200 MT/s",
      params string[] drives) {
      HardwareSnapshot s = new HardwareSnapshot {
        TakenUtc = when, BiosVersion = bios, BiosDate = "2026-01-10", WindowsBuild = build, PawnIo = "2.2.0"
      };
      s.Parts.Add(new SnapshotPart("board", "B760M GAMING", null, bios));
      s.Parts.Add(new SnapshotPart("cpu", "Intel Core i7-14700KF", "20 cores", microcode));
      s.Parts.Add(new SnapshotPart("gpu", "NVIDIA GeForce RTX 3070", "8 GB", driver));
      s.Parts.Add(new SnapshotPart("memory", "Memory", memory, null));
      foreach (string d in drives.Length > 0 ? drives : new[] { "Samsung SSD 990 PRO 2TB" })
        s.Parts.Add(new SnapshotPart("drive", d, "2 TB", null));
      foreach (string k in new[] { "board", "cpu", "gpu", "memory", "drive" })
        s.ReadKinds.Add(k);
      return s;
    }

    // ---- change detection ---------------------------------------------------------

    [Fact]
    public void TheFirstSnapshotStartsTheTimelineWithoutCallingEverythingNew() {
      TimelineService timeline = new TimelineService(root, () => Now);
      IReadOnlyList<TimelineEvent> found = timeline.RecordSnapshot(Snapshot(Now.AddDays(-10)));
      TimelineEvent started = Assert.Single(found);
      Assert.Equal(TimelineEventKind.Started, started.Kind);
      Assert.Empty(timeline.RecordSnapshot(Snapshot(Now.AddDays(-9))));
    }

    [Fact]
    public void BiosDriverMicrocodeMemoryAndWindowsChangesAreDetected() {
      TimelineService timeline = new TimelineService(root, () => Now);
      timeline.RecordSnapshot(Snapshot(Now.AddDays(-10)));
      IReadOnlyList<TimelineEvent> found = timeline.RecordSnapshot(Snapshot(Now.AddDays(-9), bios: "F15",
        driver: "572.16", microcode: "0x12B", build: "26100.3194", memory: "64 GB DDR4, 4 modules, 3200 MT/s"));
      Assert.Contains(found, e => e.Kind == TimelineEventKind.BiosUpdated && e.Detail!.StartsWith("F14 → F15"));
      TimelineEvent driver = Assert.Single(found, e => e.Kind == TimelineEventKind.DriverUpdated);
      Assert.Equal("566.14", driver.Before);
      Assert.Equal("572.16", driver.After);
      Assert.Equal("NVIDIA GeForce RTX 3070", driver.Component);
      Assert.Contains(found, e => e.Kind == TimelineEventKind.MicrocodeChanged && e.Detail == "0x129 → 0x12B");
      Assert.Contains(found, e => e.Kind == TimelineEventKind.MemoryChanged);
      Assert.Contains(found, e => e.Kind == TimelineEventKind.WindowsUpdated);
      Assert.Equal(5, found.Count);
    }

    [Fact]
    public void ANewDriveShowsAtOnceAndAMissingOneOnlyAfterThreeDays() {
      TimelineService timeline = new TimelineService(root, () => Now);
      timeline.RecordSnapshot(Snapshot(Now.AddDays(-10), drives: new[] { "Samsung SSD 990 PRO 2TB", "USB stick" }));
      IReadOnlyList<TimelineEvent> added = timeline.RecordSnapshot(Snapshot(Now.AddDays(-9),
        drives: new[] { "Samsung SSD 990 PRO 2TB", "USB stick", "WD Blue SN580" }));
      TimelineEvent drive = Assert.Single(added);
      Assert.Equal(TimelineEventKind.PartAdded, drive.Kind);
      Assert.Equal("New drive: WD Blue SN580", drive.Title);

      // The USB stick is out for a day: nothing yet.
      Assert.Empty(timeline.RecordSnapshot(Snapshot(Now.AddDays(-8), drives: new[] { "Samsung SSD 990 PRO 2TB", "WD Blue SN580" })));
      // Three days later it is called removed, once, dated when it was last seen.
      IReadOnlyList<TimelineEvent> removed = timeline.RecordSnapshot(Snapshot(Now.AddDays(-5),
        drives: new[] { "Samsung SSD 990 PRO 2TB", "WD Blue SN580" }));
      TimelineEvent gone = Assert.Single(removed);
      Assert.Equal(TimelineEventKind.PartRemoved, gone.Kind);
      Assert.Equal(Now.AddDays(-9), gone.TimeUtc);
      Assert.Empty(timeline.RecordSnapshot(Snapshot(Now.AddDays(-4), drives: new[] { "Samsung SSD 990 PRO 2TB", "WD Blue SN580" })));
      // Back again.
      IReadOnlyList<TimelineEvent> back = timeline.RecordSnapshot(Snapshot(Now.AddDays(-3),
        drives: new[] { "Samsung SSD 990 PRO 2TB", "WD Blue SN580", "USB stick" }));
      Assert.Contains("found again", Assert.Single(back).Title);
    }

    [Fact]
    public void PartsOfAKindThatWasNotReadAreNotMissing() {
      TimelineService timeline = new TimelineService(root, () => Now);
      timeline.RecordSnapshot(Snapshot(Now.AddDays(-10)));
      HardwareSnapshot off = Snapshot(Now.AddDays(-2));
      off.Parts.RemoveAll(p => p.Kind == "gpu");
      off.ReadKinds.Remove("gpu");   // graphics cards switched off in Settings
      Assert.Empty(timeline.RecordSnapshot(off));
    }

    [Fact]
    public void ASnapshotFromAnInventoryReadsFirmwareDriversAndParts() {
      InventoryReport report = new InventoryReport { CreatedUtc = Now, AppVersion = "1.0.1" };
      InventorySection system = new InventorySection("system", "System");
      InventoryDevice os = new InventoryDevice("Windows 11 Pro", "SYS");
      os.Group("Windows").Add("Windows", "Windows 11 Pro").Add("Version", "24H2").Add("Build", "26100.2605");
      system.Devices.Add(os);
      InventorySection board = new InventorySection("board", "Board");
      InventoryDevice mb = new InventoryDevice("B760M", "MB");
      mb.Group("Firmware").Add("BIOS version", "F14").Add("BIOS date", "2026-01-10");
      board.Devices.Add(mb);
      InventorySection cpu = new InventorySection("cpu", "Processor");
      InventoryDevice c = new InventoryDevice("Intel Core i7-14700KF", "CPU");
      c.Group("Identification").Add("Microcode", "0x129").Add("Cores", "20 (8 P + 12 E)");
      cpu.Devices.Add(c);
      InventorySection gpu = new InventorySection("gpu", "Graphics");
      InventoryDevice g = new InventoryDevice("NVIDIA GeForce RTX 3070", "GPU");
      g.Group("Driver").Add("Driver", "32.0.15.6614");
      gpu.Devices.Add(g);
      InventorySection access = new InventorySection("access", "Access");
      InventoryDevice a = new InventoryDevice("OHM Bench", "SYS");
      a.Group("PawnIO driver").Add("Installed", "Yes, version 2.2.0");
      access.Devices.Add(a);
      report.Sections.AddRange(new[] { system, board, cpu, gpu, access });

      HardwareSnapshot s = HardwareSnapshot.From(report, null);
      Assert.Equal("F14", s.BiosVersion);
      Assert.Equal("26100.2605", s.WindowsBuild);
      Assert.Equal("Windows 11 Pro 24H2", s.Windows);
      Assert.Equal("2.2.0", s.PawnIo);
      Assert.Equal("0x129", s.Parts.Single(p => p.Kind == "cpu").Version);
      Assert.Equal("32.0.15.6614", s.Parts.Single(p => p.Kind == "gpu").Version);
      // Drives and memory were not in the report: not read, so never missing.
      Assert.DoesNotContain("drive", s.ReadKinds);
      Assert.Contains("gpu", s.ReadKinds);
    }

    // ---- imports and the file -------------------------------------------------------

    [Fact]
    public void CorrectedHardwareErrorsAreCountedPerDayAndNeverTwice() {
      TimelineService timeline = new TimelineService(root, () => Now);
      DateTime day = new DateTime(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc);
      List<WindowsErrorRecord> records = new List<WindowsErrorRecord> {
        new WindowsErrorRecord { TimeUtc = day, Kind = WindowsErrorKind.HardwareError, EventId = 19, Level = 3 },
        new WindowsErrorRecord { TimeUtc = day.AddHours(1), Kind = WindowsErrorKind.HardwareError, EventId = 19, Level = 3 },
        new WindowsErrorRecord { TimeUtc = day.AddHours(2), Kind = WindowsErrorKind.UnexpectedRestart, EventId = 41, Level = 1 }
      };
      timeline.ImportWindowsErrors(records, day.AddHours(3));
      timeline.ImportWindowsErrors(records, day.AddHours(3));   // the same records again
      TimelineEvent corrected = Assert.Single(timeline.Events, e => e.Kind == TimelineEventKind.HardwareError);
      Assert.Equal(2, corrected.Value("count"));
      Assert.Equal("2 corrected hardware errors reported by Windows", corrected.Title);
      Assert.Single(timeline.Events, e => e.Kind == TimelineEventKind.UnexpectedRestart);
    }

    [Fact]
    public void TestResultsImportOnceWithTheirScores() {
      TimelineService timeline = new TimelineService(root, () => Now);
      BenchmarkResult bench = new BenchmarkResult {
        TimeUtc = Now.AddDays(-3), CpuSingleThreadScore = 2100, CpuMultiThreadScore = 21000, CpuName = "Intel Core i7-14700KF"
      };
      StressRunRecord run = new StressRunRecord {
        StartedUtc = Now.AddDays(-2), Kind = StressKind.Cpu, Outcome = StressOutcome.Failed, Errors = 3,
        ActualDuration = TimeSpan.FromMinutes(12), Message = "Core 3 gave a wrong result", CpuName = "Intel Core i7-14700KF"
      };
      StressRunRecord cancelled = new StressRunRecord { StartedUtc = Now.AddDays(-1), Outcome = StressOutcome.Cancelled };
      Assert.Equal(1, timeline.ImportBenchmarks(new[] { bench }));
      Assert.Equal(0, timeline.ImportBenchmarks(new[] { bench }));
      Assert.Equal(1, timeline.ImportStressRuns(new[] { run, cancelled }));
      TimelineEvent failed = timeline.Events.Single(e => e.Kind == TimelineEventKind.StressFailed);
      Assert.Equal("Stability test failed: processor", failed.Title);
      Assert.Equal(3, failed.Value("errors"));
      Assert.Equal(21000, timeline.Events.Single(e => e.Kind == TimelineEventKind.Benchmark).Value("cpuMulti"));
    }

    [Fact]
    public void TheTimelineFileRoundTripsAndAddedEventsCanBeRemoved() {
      TimelineService timeline = new TimelineService(root, () => Now);
      timeline.RecordSnapshot(Snapshot(Now.AddDays(-10)));
      timeline.RecordSnapshot(Snapshot(Now.AddDays(-9), bios: "F15"));
      TimelineEvent marker = timeline.AddEvent(TimelineEventKind.Maintenance, "Cleaned the dust filters", part: "system",
        source: "maintenance", key: "maint:1");
      Assert.Equal("maint:1", timeline.AddEvent(TimelineEventKind.Maintenance, "again", key: "maint:1").Key);
      Assert.True(timeline.Save());

      TimelineService again = new TimelineService(root, () => Now);
      again.Load();
      Assert.Null(again.LoadProblem);
      Assert.Equal(timeline.Events.Count, again.Events.Count);
      Assert.Equal("F15", again.LastSnapshot!.BiosVersion);
      Assert.Contains(again.Events, e => e.Kind == TimelineEventKind.BiosUpdated);
      Assert.True(again.RemoveEvent(marker.Key));
      Assert.False(again.RemoveEvent(again.Events.First(e => e.Kind == TimelineEventKind.BiosUpdated).Key));
    }

    [Fact]
    public void AMissingOrDamagedTimelineStartsEmpty() {
      TimelineService missing = new TimelineService(Path.Combine(root, "none"), () => Now);
      missing.Load();
      Assert.Empty(missing.Events);
      Assert.Null(missing.LoadProblem);
      Assert.True(missing.SnapshotDue());

      File.WriteAllText(Path.Combine(root, TimelineService.FileName), "{\"format\":\"ohm-timeline\",\"version\":1,\"events\":[{");
      TimelineService damaged = new TimelineService(root, () => Now);
      damaged.Load();
      Assert.NotNull(damaged.LoadProblem);
      Assert.Empty(damaged.Events);
      Assert.Empty(damaged.FindProblems(null, false));
    }

    // ---- rules ----------------------------------------------------------------------

    private LongHistoryService GpuHistory(Func<DateTime, float> lightAt, int days = 30) {
      LongHistoryService service = new LongHistoryService(new FanTestComputer(), new LongHistoryTests.Settings(), root,
        () => Now);
      service.Load(false);
      Random random = new Random(3);
      List<HistoryPoint> temperature = new List<HistoryPoint>(), load = new List<HistoryPoint>();
      for (DateTime t = Now.Date.AddDays(-days); t < Now; t = t.AddMinutes(1)) {
        int minute = (int)(t - t.Date).TotalMinutes;
        bool busy = minute >= 600 && minute < 960;
        float l = busy ? 20 : 2;
        float v = (busy ? lightAt(t) : 35) + (float)(random.NextDouble() - 0.5);
        temperature.Add(new HistoryPoint(t, v - 1, v, v + 1, 60));
        load.Add(new HistoryPoint(t, l, l, l, 60));
      }
      service.AppendPoints("/gpu/0/load/0", "GPU Core", "NVIDIA GeForce RTX 3070", SensorType.Load, "gpu", null, null,
        HistoryTier.Minute, load);
      service.AppendPoints("/gpu/0/temperature/0", "GPU Core", "NVIDIA GeForce RTX 3070", SensorType.Temperature, "gpu",
        "/gpu/0/load/0", null, HistoryTier.Minute, temperature);
      return service;
    }

    private static TimelineEvent Driver(DateTime when) {
      return new TimelineEvent {
        Key = "driver:test", TimeUtc = when, Kind = TimelineEventKind.DriverUpdated, Title = "Graphics driver updated",
        Detail = "566.14 → 572.16", Part = "gpu", Component = "NVIDIA GeForce RTX 3070"
      };
    }

    [Fact]
    public void WarmerAtTheSameLoadSinceADriverUpdateIsFoundWithEvidence() {
      DateTime update = Now.AddDays(-7);
      LongHistoryService history = GpuHistory(t => t >= update ? 61 : 55);
      List<ProblemFinding> findings = ProblemFinder.Find(new[] { Driver(update) }, history, null, Now, false);
      ProblemFinding f = Assert.Single(findings);
      Assert.Equal(ProblemKind.TemperatureAfterChange, f.Kind);
      Assert.StartsWith("The graphics card runs 6 °C warmer at the same load since the driver update on ", f.Sentence);
      Assert.True(f.IsConcern);
      Assert.InRange(f.Change, 5.5, 6.5);
      Assert.Equal("driver:test", f.CauseKey);
      Assert.True(f.Confidence >= HistoryConfidence.Medium);
      Assert.Contains(f.Evidence, e => e.StartsWith("Light: 55 °C before (14 days"));
      Assert.Contains(f.Evidence, e => e.Contains("566.14 → 572.16"));
      Assert.NotEmpty(f.Limits);

      // In Fahrenheit the difference is converted, not the reading.
      Assert.Contains("11 °F warmer", ProblemFinder.Find(new[] { Driver(update) }, history, null, Now, true)[0].Sentence);
    }

    [Fact]
    public void ASmallChangeOrTooFewDaysAfterIsNoFinding() {
      DateTime update = Now.AddDays(-7);
      LongHistoryService small = GpuHistory(t => t >= update ? 57 : 55);
      Assert.Empty(ProblemFinder.Find(new[] { Driver(update) }, small, null, Now, false));

      Dispose();
      Directory.CreateDirectory(root);
      DateTime recent = Now.AddDays(-1);
      LongHistoryService early = GpuHistory(t => t >= recent ? 65 : 55);
      Assert.Empty(ProblemFinder.Find(new[] { Driver(recent) }, early, null, Now, false));
    }

    [Fact]
    public void RisingDriveMediaErrorsAreFoundAndOneBumpIsNot() {
      DateTime d = Now.Date;
      DriveErrorSeries rising = new DriveErrorSeries("Samsung SSD 990 PRO 2TB", new List<(DateTime, double)> {
        (d.AddDays(-20), 0), (d.AddDays(-19), 0), (d.AddDays(-18), 2), (d.AddDays(-10), 5), (d.AddDays(-2), 14)
      });
      DriveErrorSeries bump = new DriveErrorSeries("Other", new List<(DateTime, double)> {
        (d.AddDays(-20), 0), (d.AddDays(-19), 1), (d.AddDays(-2), 1)
      });
      List<ProblemFinding> findings = ProblemFinder.Find(Array.Empty<TimelineEvent>(), null, new[] { rising, bump }, Now, false);
      ProblemFinding f = Assert.Single(findings);
      Assert.Equal(ProblemKind.DriveErrorsRising, f.Kind);
      Assert.Contains("media errors started rising on " + d.AddDays(-18).ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture), f.Sentence);
      Assert.Equal(HistoryConfidence.High, f.Confidence);
      Assert.Equal(14, f.Change);
    }

    [Fact]
    public void ALowerBenchmarkScoreSinceABiosUpdateIsFound() {
      List<TimelineEvent> events = new List<TimelineEvent>();
      DateTime bios = Now.AddDays(-20);
      double[] scores = { 20050, 19980, 20100, 18420, 18390, 18500 };
      for (int i = 0; i < scores.Length; i++) {
        TimelineEvent e = new TimelineEvent {
          Key = "bench:" + i, Kind = TimelineEventKind.Benchmark, Component = "Intel Core i7-14700KF",
          TimeUtc = i < 3 ? bios.AddDays(-30 + i * 5) : bios.AddDays(2 + i)
        };
        e.Values["cpuMulti"] = scores[i];
        e.Values["cpuSingle"] = 2100;
        events.Add(e);
      }
      events.Add(new TimelineEvent { Key = "bios:1", Kind = TimelineEventKind.BiosUpdated, TimeUtc = bios, Detail = "F14 → F15" });
      ProblemFinding f = Assert.Single(ProblemFinder.Find(events, null, null, Now, false));
      Assert.StartsWith("Processor all-core score 8 % lower since the BIOS update on ", f.Sentence);
      Assert.Equal(HistoryConfidence.High, f.Confidence);
      Assert.Equal("bios:1", f.CauseKey);
    }

    private LongHistoryService Custom(Func<DateTime, double> loadAt, Func<DateTime, double, double> temperatureAt,
      bool hotSpot = false) {
      LongHistoryService service = new LongHistoryService(new FanTestComputer(), new LongHistoryTests.Settings(), root,
        () => Now);
      service.Load(false);
      Random random = new Random(5);
      List<HistoryPoint> temperature = new List<HistoryPoint>(), hot = new List<HistoryPoint>(), load = new List<HistoryPoint>();
      for (DateTime t = Now.Date.AddDays(-30); t < Now; t = t.AddMinutes(1)) {
        float l = (float)loadAt(t);
        float v = (float)(temperatureAt(t, l) + random.NextDouble() - 0.5);
        temperature.Add(new HistoryPoint(t, v - 1, v, v + 1, 60));
        hot.Add(new HistoryPoint(t, v + 10, v + 11, v + 12, 60));
        load.Add(new HistoryPoint(t, l, l, l, 60));
      }
      service.AppendPoints("/gpu/0/load/0", "GPU Core", "GPU", SensorType.Load, "gpu", null, null, HistoryTier.Minute, load);
      service.AppendPoints("/gpu/0/temperature/0", "GPU Core", "GPU", SensorType.Temperature, "gpu", "/gpu/0/load/0", null,
        HistoryTier.Minute, temperature);
      if (hotSpot)
        service.AppendPoints("/gpu/0/temperature/1", "GPU Hot Spot", "GPU", SensorType.Temperature, "gpu", "/gpu/0/load/0",
          null, HistoryTier.Minute, hot);
      return service;
    }

    [Fact]
    public void AnotherMixOfLoadsInsideABandIsNotAChange() {
      DateTime update = Now.AddDays(-7);
      // Light load (5 to 30 %) was mostly 8 % before and mostly 26 % after: the median
      // rises by 13 °C, but every reading sits on the same line of temperature against load.
      LongHistoryService history = Custom(
        t => (t - t.Date).TotalMinutes is >= 600 and < 960 ? (t >= update ? 26 : 8) + (t.Minute % 4) : 2,
        (t, l) => 30 + 0.7 * l);
      Assert.Empty(ProblemFinder.Find(new[] { Driver(update) }, history, null, Now, false));
    }

    [Fact]
    public void AHotSpotThatMovesWithTheCoreIsOneFinding() {
      DateTime update = Now.AddDays(-7);
      LongHistoryService history = Custom(
        t => (t - t.Date).TotalMinutes is >= 600 and < 960 ? 20 + (t.Minute % 6) : 2,
        (t, l) => 30 + 0.7 * l + (t >= update ? 6 : 0), hotSpot: true);
      ProblemFinding f = Assert.Single(ProblemFinder.Find(new[] { Driver(update) }, history, null, Now, false));
      Assert.StartsWith("The graphics card runs 6 °C warmer", f.Sentence);
      Assert.Contains(f.Evidence, e => e.StartsWith("Also: The graphics card hot spot runs 6 °C warmer"));
      Assert.Contains(f.Evidence, e => e.Contains("+6 °C at the same load"));
    }

    [Fact]
    public void ABiosUpdateAndItsMicrocodeAreOneChange() {
      DateTime bios = Now.AddDays(-20);
      List<TimelineEvent> events = new List<TimelineEvent> {
        new TimelineEvent { Key = "bios", Kind = TimelineEventKind.BiosUpdated, TimeUtc = bios, Detail = "F14 → F15" },
        new TimelineEvent { Key = "mc", Kind = TimelineEventKind.MicrocodeChanged, TimeUtc = bios.AddMinutes(1), Detail = "0x123 → 0x129" }
      };
      double[] scores = { 20050, 19980, 20100, 18420, 18390, 18500 };
      for (int i = 0; i < scores.Length; i++) {
        TimelineEvent e = new TimelineEvent {
          Key = "bench:" + i, Kind = TimelineEventKind.Benchmark, Component = "CPU",
          TimeUtc = i < 3 ? bios.AddDays(-30 + i * 5) : bios.AddDays(2 + i)
        };
        e.Values["cpuMulti"] = scores[i];
        e.Values["cpuSingle"] = 2100;
        events.Add(e);
      }
      ProblemFinding f = Assert.Single(ProblemFinder.Find(events, null, null, Now, false));
      Assert.Contains("since the BIOS update on", f.Sentence);
      Assert.Contains(f.Evidence, e => e == "Together with the microcode change (0x123 → 0x129).");
      Assert.DoesNotContain(f.Evidence, e => e.Length == 0);
    }

    [Fact]
    public void AnAnomalyIsJudgedAtTheSameLoad() {
      // The last day ran heavier inside the light band, and warmer only by what that load explains.
      DateTime recent = Now.AddDays(-1);
      Func<DateTime, double> load = t => (t - t.Date).TotalMinutes is >= 600 and < 960 ? (t >= recent ? 27 : 9) + (t.Minute % 3) : 2;
      LongHistoryService same = Custom(load, (t, l) => 30 + 0.7 * l);
      Assert.Empty(same.FindAnomalies());
      Dispose();
      Directory.CreateDirectory(root);
      LongHistoryService warmer = Custom(load, (t, l) => 30 + 0.7 * l + (t >= recent ? 6 : 0));
      TemperatureAnomaly a = Assert.Single(warmer.FindAnomalies());
      Assert.InRange(a.Change, 5.5, 6.5);
      Assert.InRange(a.Usual, 49, 51.5);   // what the usual line says at the recent load of about 28 %
    }

    [Fact]
    public void HardwareErrorsThatStartAfterQuietWeeksAreFound() {
      List<TimelineEvent> events = new List<TimelineEvent> {
        new TimelineEvent { Key = "start", Kind = TimelineEventKind.Started, TimeUtc = Now.AddDays(-100) },
        new TimelineEvent { Key = "bios", Kind = TimelineEventKind.BiosUpdated, TimeUtc = Now.AddDays(-12) }
      };
      foreach (int day in new[] { 10, 6, 2 }) {
        TimelineEvent e = new TimelineEvent { Key = "whea" + day, Kind = TimelineEventKind.HardwareError, TimeUtc = Now.AddDays(-day) };
        e.Values["count"] = 2;
        events.Add(e);
      }
      ProblemFinding f = Assert.Single(ProblemFinder.Find(events, null, null, Now, false));
      Assert.Equal(ProblemKind.HardwareErrorsStarted, f.Kind);
      Assert.Contains("6 since, on 3 days", f.Sentence);
      Assert.Contains("2 days after the BIOS update", f.Sentence);

      // A young timeline cannot say they "started".
      events[0].TimeUtc = Now.AddDays(-20);
      Assert.Empty(ProblemFinder.Find(events, null, null, Now, false));
    }
  }
}
