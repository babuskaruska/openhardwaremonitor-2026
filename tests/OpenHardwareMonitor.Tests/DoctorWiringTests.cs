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
using OpenHardwareMonitor.Hardware.History;
using OpenHardwareMonitor.Hardware.Reports;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The PC doctor on the long history, fan wear, Check my PC's extra
  /// sources with one item per issue, and the reliability score. Synthetic
  /// data and temporary folders only.
  /// </summary>
  public sealed class DoctorWiringTests : IDisposable {

    private readonly string root;
    private static readonly DateTime Now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    public DoctorWiringTests() {
      root = Path.Combine(Path.GetTempPath(), "ohm-doctor-wiring-tests-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(root);
    }

    public void Dispose() {
      try {
        Directory.Delete(root, true);
      } catch (IOException) {
      }
    }

    // ---- the PC doctor on the long history ------------------------------------------

    private const string CpuTemp = "/intelcpu/0/temperature/0";
    private const string CpuLoad = "/intelcpu/0/load/0";

    private LongHistoryService History(bool enabled = true) {
      LongHistoryTests.Settings settings = new LongHistoryTests.Settings();
      if (!enabled)
        settings.SetValue(LongHistoryService.EnabledSetting, "false");
      LongHistoryService service = new LongHistoryService(new FanTestComputer(), settings, root, () => Now);
      service.Load(false);
      return service;
    }

    private static IEnumerable<HistoryPoint> Points(DateTime from, TimeSpan step, int count, Func<int, float> value) {
      for (int i = 0; i < count; i++) {
        float v = value(i);
        yield return new HistoryPoint(from + TimeSpan.FromTicks(step.Ticks * i), v, v, v, 1);
      }
    }

    /// <summary>The 24-hour history: the last 2 hours at 30 s, CPU at 50 °C and 20 % load.</summary>
    private static MemoryHistorySource Recent() {
      MemoryHistorySource h = new MemoryHistorySource("the 24-hour sensor history", TimeSpan.FromHours(24));
      List<SignalSample> temp = new List<SignalSample>(), load = new List<SignalSample>();
      for (int i = 0; i < 240; i++) {
        DateTime t = Now.AddHours(-2).AddSeconds(30 * i);
        temp.Add(new SignalSample(t, 50));
        load.Add(new SignalSample(t, 20));
      }
      h.Set(new SignalBinding { Signal = DoctorSignal.CpuTemperature, Identifier = CpuTemp, SensorName = "CPU Package", HardwareName = "CPU" }, temp);
      h.Set(new SignalBinding { Signal = DoctorSignal.CpuLoad, Identifier = CpuLoad, SensorName = "CPU Total", HardwareName = "CPU" }, load);
      return h;
    }

    [Fact]
    public void TheLongHistoryReachesBackOverTheDayAndKeepsTheFinerRecentReadings() {
      LongHistoryService history = History();
      // Minute slices 5 days ago, quarter hours 60 days ago.
      history.AppendPoints(CpuTemp, "CPU Package", "CPU", SensorType.Temperature, "cpu", CpuLoad, null, HistoryTier.Minute,
        Points(Now.AddDays(-5), TimeSpan.FromMinutes(1), 120, i => 70));
      history.AppendPoints(CpuTemp, "CPU Package", "CPU", SensorType.Temperature, "cpu", CpuLoad, null, HistoryTier.Quarter,
        Points(Now.AddDays(-60), TimeSpan.FromMinutes(15), 8, i => 60));
      MemoryHistorySource recent = Recent();
      ISensorHistorySource source = LongHistorySensorSource.Wrap(history, recent, Now);
      Assert.IsType<LongHistorySensorSource>(source);
      Assert.Equal(LongHistorySensorSource.HistoryName, source.Name);
      Assert.Equal(TimeSpan.FromDays(365), source.Retention);

      IReadOnlyList<SignalSample> fiveDays = source.Read(DoctorSignal.CpuTemperature, Now.AddDays(-5).AddMinutes(-1), Now.AddDays(-5).AddHours(3));
      Assert.Equal(120, fiveDays.Count);
      Assert.All(fiveDays, s => Assert.Equal(70, s.Value, 3));
      Assert.Equal(TimeSpan.FromMinutes(1), source.SampleSpan(DoctorSignal.CpuTemperature, Now.AddDays(-5)));

      IReadOnlyList<SignalSample> old = source.Read(DoctorSignal.CpuTemperature, Now.AddDays(-61), Now.AddDays(-59));
      Assert.Equal(8, old.Count);
      Assert.Equal(TimeSpan.FromMinutes(15), source.SampleSpan(DoctorSignal.CpuTemperature, Now.AddDays(-60)));

      // The last two hours come from the 24-hour history (30 s buckets), not twice.
      IReadOnlyList<SignalSample> lastHours = source.Read(DoctorSignal.CpuTemperature, Now.AddHours(-3), Now);
      Assert.Equal(240, lastHours.Count);
      Assert.Equal(TimeSpan.FromSeconds(30), source.SampleSpan(DoctorSignal.CpuTemperature, Now.AddMinutes(-10)));

      // In time order across the seam.
      IReadOnlyList<SignalSample> all = source.Read(DoctorSignal.CpuTemperature, Now.AddDays(-90), Now.AddMinutes(1));
      Assert.Equal(8 + 120 + 240, all.Count);
      for (int i = 1; i < all.Count; i++)
        Assert.True(all[i].TimeUtc > all[i - 1].TimeUtc);
    }

    [Fact]
    public void ASensorTheLongHistoryDoesNotRecordAndASwitchedOffHistoryFallBackToTheDay() {
      LongHistoryService history = History();
      MemoryHistorySource recent = Recent();
      LongHistorySensorSource source = (LongHistorySensorSource)LongHistorySensorSource.Wrap(history, recent, Now);
      Assert.False(source.IsRecorded(DoctorSignal.CpuTemperature));
      Assert.Equal(240, source.Read(DoctorSignal.CpuTemperature, Now.AddDays(-30), Now).Count);
      Assert.Empty(source.Read(DoctorSignal.GpuTemperature, Now.AddDays(-30), Now));
      Assert.Null(source.Binding(DoctorSignal.GpuTemperature));

      Assert.Same(recent, LongHistorySensorSource.Wrap(null, recent, Now));
      LongHistoryService off = History(enabled: false);
      Assert.Same(recent, LongHistorySensorSource.Wrap(off, recent, Now));
    }

    [Fact]
    public void ACrashFiveDaysAgoGetsItsReadingsFromTheLongHistory() {
      LongHistoryService history = History();
      DateTime crash = Now.AddDays(-5);
      history.AppendPoints(CpuTemp, "CPU Package", "CPU", SensorType.Temperature, "cpu", CpuLoad, null, HistoryTier.Minute,
        Points(crash.AddMinutes(-30), TimeSpan.FromMinutes(1), 28, i => 92));
      history.AppendPoints(CpuLoad, "CPU Total", "CPU", SensorType.Load, "cpu", null, null, HistoryTier.Minute,
        Points(crash.AddMinutes(-30), TimeSpan.FromMinutes(1), 28, i => 100));
      MemoryHistorySource recent = Recent();
      IncidentContext withDay = CrashAnalyzer.Context(recent, null, crash, CrashThresholds.MaxGapRestart, Now);
      Assert.False(withDay.HasReadings);
      Assert.Contains("older than the 24-hour sensor history", withDay.Missing);

      ISensorHistorySource source = LongHistorySensorSource.Wrap(history, recent, Now);
      IncidentContext withLong = CrashAnalyzer.Context(source, null, crash, CrashThresholds.MaxGapRestart, Now);
      Assert.True(withLong.HasReadings);
      Assert.Contains(withLong.Readings, r => r.Signal == DoctorSignal.CpuTemperature && Math.Abs(r.Max - 92) < 0.5);
    }

    [Fact]
    public void BandMinutesCountWhatEachSampleSummarises() {
      LongHistoryService history = History();
      DateTime from = Now.AddDays(-10);
      history.AppendPoints(CpuTemp, "CPU Package", "CPU", SensorType.Temperature, "cpu", CpuLoad, null, HistoryTier.Minute,
        Points(from, TimeSpan.FromMinutes(1), 90, i => 80));
      history.AppendPoints(CpuLoad, "CPU Total", "CPU", SensorType.Load, "cpu", null, null, HistoryTier.Minute,
        Points(from, TimeSpan.FromMinutes(1), 90, i => 95));
      ISensorHistorySource source = LongHistorySensorSource.Wrap(history, Recent(), Now);
      List<LoadBandStat> stats = BeforeAfterAnalyzer.BandStats(source, from, from.AddHours(2));
      LoadBandStat heavy = stats.Single(s => s.Signal == DoctorSignal.CpuTemperature && s.Band == 3);
      Assert.Equal(90, heavy.Minutes, 3); // 90 minute slices, not 90 × 30 s
      Assert.Equal(80, heavy.Mean, 3);
    }

    [Fact]
    public void BeforeAChangeTheLongHistoryLooksBackTwoWeeksNotTheWholeYear() {
      MemoryHistorySource year = new MemoryHistorySource("long", TimeSpan.FromDays(365));
      MemoryHistorySource day = new MemoryHistorySource("day", TimeSpan.FromHours(24));
      Assert.Equal(Now.AddDays(-14), BeforeAfterAnalyzer.BeforeFrom(year, Now));
      Assert.Equal(Now.AddHours(-24), BeforeAfterAnalyzer.BeforeFrom(day, Now));
    }

    // ---- fan wear ---------------------------------------------------------------------------

    /// <summary>
    /// A fan with 60 days of minute slices: 4 h a day at 60 %, the rest at
    /// 35 %; its speed at 60 % moves from <paramref name="start"/> to
    /// <paramref name="end"/> over the days (with a little daily wobble).
    /// </summary>
    private static FanSeries Fan(double start, double end, int days = 60, bool duty = true, string name = "CPU Fan",
      Func<DateTime, int, (double Rpm, double Duty)?>? overrideAt = null) {
      List<FanPoint> points = new List<FanPoint>();
      DateTime first = Now.AddDays(-days);
      for (int d = 0; d < days; d++) {
        double rpm60 = start + (end - start) * d / Math.Max(1, days - 1);
        double wobble = (d % 3 - 1) * 0.004 * start;
        for (int m = 0; m < 24 * 60; m += 5) {
          DateTime t = first.AddDays(d).AddMinutes(m);
          bool high = m >= 600 && m < 840;
          double rpm = high ? rpm60 + wobble : 700 + wobble / 2;
          double dt = high ? 60 : 35;
          (double Rpm, double Duty)? o = overrideAt?.Invoke(t, m);
          if (o.HasValue) {
            rpm = o.Value.Rpm;
            dt = o.Value.Duty;
          }
          points.Add(duty ? new FanPoint(t, rpm, dt, 5) : new FanPoint(t, rpm, rpm, rpm, double.NaN, double.NaN, double.NaN, 5));
        }
      }
      return new FanSeries { Id = "/lpc/it8689e/fan/0", Name = name, HardwareName = "ITE IT8689E", HasDuty = duty, Points = points };
    }

    [Fact]
    public void AFanTurningSlowerAtTheSameSettingIsFoundWithTheNumbers() {
      FanWearFinding f = FanWearAnalyzer.Analyze(Fan(1120, 980), Now);
      Assert.Equal(FanWearKind.Slower, f.Kind);
      Assert.Equal(60, f.Duty);
      Assert.InRange(f.Change, -0.14, -0.08);
      Assert.StartsWith("CPU Fan: 1,1", f.Sentence);
      Assert.Contains(" RPM at 60 % ", f.Sentence);
      Assert.Contains("RPM now (−", f.Sentence);
      Assert.Contains("Dust on the blades", f.Limits);
      Assert.True(f.Confidence >= HealthConfidence.Low && f.Confidence <= HealthConfidence.Medium);
      HealthItem item = f.ToHealthItem();
      Assert.Equal(HealthVerdict.Watch, item.Verdict);
      Assert.Equal("Fans", item.Area);
      Assert.Equal("CPU Fan wear", item.Name);
      Assert.DoesNotContain("faulty", item.Headline + item.Limits, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AFanTurningFasterAtTheSameSettingIsFoundAndASteadyFanIsFine() {
      FanWearFinding faster = FanWearAnalyzer.Analyze(Fan(1000, 1150), Now);
      Assert.Equal(FanWearKind.Faster, faster.Kind);
      Assert.Contains("(+", faster.Sentence);
      Assert.Contains("bearing", faster.Limits);

      FanWearFinding steady = FanWearAnalyzer.Analyze(Fan(1100, 1090), Now);
      Assert.Equal(FanWearKind.Steady, steady.Kind);
      Assert.Equal(HealthVerdict.Good, steady.ToHealthItem().Verdict);
    }

    [Fact]
    public void ASmallDriftInsideTheDailySpreadIsNoChange() {
      // −6 % over two months is below the 8 % floor.
      Assert.Equal(FanWearKind.Steady, FanWearAnalyzer.Analyze(Fan(1100, 1034), Now).Kind);
      // −9 % with days swinging ±6 % early on stays inside 2.5 × the spread.
      FanSeries noisy = Fan(1100, 1000, overrideAt: (t, m) => m >= 600 && m < 840 && (t - Now.AddDays(-60)).TotalDays < 14
        ? (1100 * (1 + 0.06 * Math.Sin((t - Now.AddDays(-60)).TotalDays * 2.2)), 60) : null);
      Assert.NotEqual(FanWearKind.Slower, FanWearAnalyzer.Analyze(noisy, Now).Kind);
    }

    [Fact]
    public void FanWearWaitsForThreeWeeksAndNeedsTheSetting() {
      FanWearFinding young = FanWearAnalyzer.Analyze(Fan(1120, 900, days: 10), Now);
      Assert.Equal(FanWearKind.NotEnoughData, young.Kind);
      Assert.InRange(young.DaysSoFar, 9.9, 10.01);
      Assert.Contains("three weeks", young.Sentence);

      FanWearFinding blind = FanWearAnalyzer.Analyze(Fan(1120, 900, duty: false), Now);
      Assert.Equal(FanWearKind.NotEnoughData, blind.Kind);
      Assert.Contains("setting is not recorded", blind.Sentence);

      FanWearReport report = FanWearAnalyzer.Analyze(new[] { Fan(1120, 900, days: 10), Fan(1000, 1000, duty: false, name: "Fan #2") }, Now);
      List<HealthItem> items = report.Items();
      HealthItem learning = Assert.Single(items);
      Assert.Equal(HealthVerdict.NotEnoughData, learning.Verdict);
      Assert.Equal("Fan wear", learning.Name);
      Assert.Contains("10 days so far", learning.Headline);
      Assert.Contains(learning.Evidence, e => e.Contains("Fan #2"));
    }

    [Fact]
    public void StopsWhileAskedToTurnAreCountedButNotForAFanThatStopsByDesign() {
      // Three stops on two days in the last week, at 60 %.
      DateTime[] stops = { Now.AddDays(-3).Date.AddHours(10), Now.AddDays(-3).Date.AddHours(11), Now.AddDays(-2).Date.AddHours(10) };
      FanSeries stalling = Fan(1100, 1100, overrideAt: (t, m) => stops.Contains(t) ? (0, 60) : null);
      FanWearFinding f = FanWearAnalyzer.Analyze(stalling, Now);
      Assert.Equal(FanWearKind.Stalls, f.Kind);
      Assert.Equal(3, f.StallEpisodes);
      Assert.Equal(2, f.StallDays);
      Assert.Equal(HealthConfidence.Medium, f.Confidence);
      Assert.Contains("loose fan cable", f.Limits);

      // A graphics card fan that sits at 0 RPM at 35 % half the time (zero-RPM mode): not a stall.
      FanSeries zero = Fan(1100, 1100, overrideAt: (t, m) => m < 600 && t.Day % 2 == 0 ? (0, 35) : null);
      Assert.NotEqual(FanWearKind.Stalls, FanWearAnalyzer.Analyze(zero, Now).Kind);
    }

    [Fact]
    public void FanSettingsArePairedByTheIdentifierConvention() {
      Assert.Equal("/lpc/it8689e/control/2", FanWearHistory.ControlFor("/lpc/it8689e/fan/2"));
      Assert.Equal("/nvidiagpu/0/control/0", FanWearHistory.ControlFor("/nvidiagpu/0/fan/0"));
      Assert.Null(FanWearHistory.ControlFor("/intelcpu/0/temperature/0"));
    }

    [Fact]
    public void FanWearReadsSpeedAndSettingFromTheLongHistory() {
      LongHistoryService history = History();
      const string fan = "/lpc/it8689e/fan/0", control = "/lpc/it8689e/control/0";
      DateTime from = Now.AddDays(-28);
      history.AppendPoints(fan, "CPU Fan", "ITE IT8689E", SensorType.Fan, "fan", null, null, HistoryTier.Minute,
        Points(from, TimeSpan.FromMinutes(1), 28 * 24 * 60, i => (float)(1100 - 140.0 * i / (28 * 24 * 60))));
      history.AppendPoints(control, "CPU Fan", "ITE IT8689E", SensorType.Control, "fan", null, null, HistoryTier.Minute,
        Points(from, TimeSpan.FromMinutes(1), 28 * 24 * 60, i => 60));
      // The recorder writes quarter hours beside the minutes.
      history.AppendPoints(fan, "CPU Fan", "ITE IT8689E", SensorType.Fan, "fan", null, null, HistoryTier.Quarter,
        Points(from, TimeSpan.FromMinutes(15), 28 * 96, i => (float)(1100 - 140.0 * i / (28 * 96))));
      history.AppendPoints(control, "CPU Fan", "ITE IT8689E", SensorType.Control, "fan", null, null, HistoryTier.Quarter,
        Points(from, TimeSpan.FromMinutes(15), 28 * 96, i => 60));
      List<FanSeries> series = FanWearHistory.Read(history, Now);
      FanSeries cpu = Assert.Single(series);
      Assert.True(cpu.HasDuty);
      // Only what is compared: the first two weeks and the last 30 days in quarter hours, the last week in minutes.
      Assert.InRange(cpu.Points.Count, 7 * 24 * 60, 7 * 24 * 60 + 28 * 96);
      Assert.Equal(7 * 24 * 60, cpu.Points.Count(p => p.Minutes == 1));
      FanWearReport report = FanWearHistory.Analyze(history, null, Now);
      Assert.Equal(FanWearKind.Slower, report.Fans[0].Kind);

      FanWearReport off = FanWearHistory.Analyze(History(enabled: false), null, Now);
      Assert.Empty(off.Fans);
      Assert.Contains("switched off", off.Limits[0]);
    }

    // ---- one item per issue ---------------------------------------------------------------------

    private static HealthItem Item(string area, string name, HealthVerdict verdict, HealthConfidence confidence, string headline = "") =>
      new HealthItem { Area = area, Name = name, Verdict = verdict, Confidence = confidence, Headline = headline.Length > 0 ? headline : name + " " + verdict };

    [Fact]
    public void TheSameIssueFromTwoSourcesBecomesOneItemWithTheBestEvidence() {
      List<HealthItem> items = new List<HealthItem> {
        Item("Updates", "BIOS F14 → F15", HealthVerdict.Good, HealthConfidence.Low, "No clear change since the BIOS update."),
        Item("Crashes", "Unexpected restarts", HealthVerdict.NotEnoughData, HealthConfidence.None),
        Item("Windows errors", "Windows hardware errors", HealthVerdict.Good, HealthConfidence.High),
        Item("Drives", "Samsung SSD 990 PRO", HealthVerdict.Good, HealthConfidence.High)
      };
      List<HealthItem> extras = new List<HealthItem> {
        Item("Updates", "After the BIOS update", HealthVerdict.Watch, HealthConfidence.Medium, "The processor runs 4 °C warmer since the BIOS update."),
        Item("Crashes", "Unexpected restarts", HealthVerdict.Watch, HealthConfidence.Medium, "Windows restarted unexpectedly 3 times."),
        Item("Windows errors", "Windows hardware errors", HealthVerdict.Watch, HealthConfidence.Low, "Windows began reporting hardware errors."),
        Item("Drives", "Samsung SSD 990 PRO", HealthVerdict.Good, HealthConfidence.Medium),
        Item("Fans", "CPU Fan wear", HealthVerdict.Watch, HealthConfidence.Low)
      };
      CheckSources.Merge(items, extras);
      Assert.Equal(5, items.Count); // four issues merged, one new
      Assert.Equal(1, items.Count(i => CheckSources.KeyOf(i) == "change:bios"));
      HealthItem bios = items.Single(i => CheckSources.KeyOf(i) == "change:bios");
      Assert.Equal(HealthVerdict.Watch, bios.Verdict); // higher confidence wins
      HealthItem crashes = items.Single(i => CheckSources.KeyOf(i) == "crashes");
      Assert.Equal(HealthVerdict.Watch, crashes.Verdict); // a verdict beats "not enough data"
      HealthItem whea = items.Single(i => CheckSources.KeyOf(i) == "whea");
      Assert.Equal(HealthVerdict.Good, whea.Verdict); // high confidence wins…
      Assert.Contains(whea.Evidence, e => e.Contains("Windows began reporting hardware errors")); // …but the concern stays
      Assert.Equal(HealthConfidence.High, items.Single(i => i.Area == "Drives").Confidence);
      Assert.Contains(items, i => i.Area == "Fans");
    }

    [Fact]
    public void AnUnusualTemperatureJoinsItsPartsCoolingConcernAndStandsAloneOtherwise() {
      List<HealthItem> items = new List<HealthItem> {
        Item("Cooling", "Processor cooling", HealthVerdict.Watch, HealthConfidence.Medium),
        Item("Cooling", "Graphics card cooling", HealthVerdict.Good, HealthConfidence.High)
      };
      CheckSources.Merge(items, new[] {
        Item("Cooling", CheckSources.UnusualPrefix + "The processor", HealthVerdict.Watch, HealthConfidence.Low, "The processor ran 5 °C warmer."),
        Item("Cooling", CheckSources.UnusualPrefix + "The graphics card", HealthVerdict.Watch, HealthConfidence.Low, "The graphics card ran 6 °C warmer.")
      });
      Assert.Equal(3, items.Count);
      Assert.Contains(items[0].Evidence, e => e.Contains("5 °C warmer"));
      Assert.Equal("anomaly:the graphics card", CheckSources.KeyOf(items[2]));
    }

    [Fact]
    public void WithoutTheLongHistoryChangesOverTimeAreNotMeasured() {
      List<HealthItem> none = CheckSources.FromInsights(null, false, Now);
      HealthItem item = Assert.Single(none);
      Assert.Equal(HealthVerdict.NotEnoughData, item.Verdict);
      Assert.Equal(CheckSources.HistoryArea, item.Area);

      HistoryInsights empty = HistoryInsights.Build(null, null, false);
      HealthItem young = Assert.Single(CheckSources.FromInsights(empty, false, Now));
      Assert.Equal(HealthVerdict.NotEnoughData, young.Verdict);
      Assert.Contains("No long sensor history", young.Headline);
    }

    // ---- the reliability score ------------------------------------------------------------------

    private static List<HealthItem> HealthyPc() => new List<HealthItem> {
      Item("Cooling", "Processor cooling", HealthVerdict.Good, HealthConfidence.High),
      Item("Cooling", "Graphics card cooling", HealthVerdict.Good, HealthConfidence.High),
      Item("Drives", "Samsung SSD 990 PRO", HealthVerdict.Good, HealthConfidence.High),
      Item("Stability", "Stability tests", HealthVerdict.Good, HealthConfidence.High),
      Item("Windows errors", "Windows hardware errors", HealthVerdict.Good, HealthConfidence.High),
      Item("Throttling", "Throttling", HealthVerdict.Good, HealthConfidence.Medium),
      Item("Power supply", "Power supply", HealthVerdict.NotEnoughData, HealthConfidence.None, "No power supply telemetry on this PC."),
      Item(CheckSources.HistoryArea, CheckSources.HistoryArea, HealthVerdict.Good, HealthConfidence.Medium)
    };

    [Fact]
    public void TheScoreMaths() {
      Assert.Equal(100, ReliabilityScore.ItemPoints(Item("Drives", "d", HealthVerdict.Good, HealthConfidence.Low)));
      Assert.Equal(80, ReliabilityScore.ItemPoints(Item("Drives", "d", HealthVerdict.Watch, HealthConfidence.Low)));
      Assert.Equal(70, ReliabilityScore.ItemPoints(Item("Drives", "d", HealthVerdict.Watch, HealthConfidence.Medium)));
      Assert.Equal(40, ReliabilityScore.ItemPoints(Item("Drives", "d", HealthVerdict.Problem, HealthConfidence.Medium)));
      Assert.Equal(25, ReliabilityScore.ItemPoints(Item("Drives", "d", HealthVerdict.Problem, HealthConfidence.High)));
      Assert.Equal(-1, ReliabilityScore.ItemPoints(Item("Drives", "d", HealthVerdict.NotEnoughData, HealthConfidence.None)));
      Assert.Equal(100, ReliabilityScore.PartScore(new[] { 100, 100 }));
      Assert.Equal(0.4 * 85 + 0.6 * 70, ReliabilityScore.PartScore(new[] { 100, 70 }), 6);
      Assert.True(double.IsNaN(ReliabilityScore.PartScore(Array.Empty<int>())));

      ReliabilitySection healthy = ReliabilityScore.Compute(HealthyPc(), null, 40);
      Assert.Equal(100, healthy.Score);
      Assert.Equal("In good shape", healthy.Label);
      Assert.Equal(HealthConfidence.High, healthy.Confidence); // 40 days, 90 of 100 weight measured
      Assert.Null(healthy.Parts.Single(p => p.Key == "power").Score);
      Assert.Contains(healthy.NotMeasured, n => n.StartsWith("Power: no power supply telemetry"));
      Assert.Equal("From 40 days of readings of cooling, stability, storage, throttling and changes over time; power not measured.",
        healthy.Summary);

      // A stop error to keep an eye on (medium): stability = 0.4·(100+100+70)/3 + 0.6·70 = 78.
      List<HealthItem> crashes = HealthyPc();
      crashes.Add(Item("Crashes", "Stop errors", HealthVerdict.Watch, HealthConfidence.Medium));
      ReliabilitySection s = ReliabilityScore.Compute(crashes, null, 40);
      ReliabilityPart stability = s.Parts.Single(p => p.Key == "stability");
      Assert.Equal(78, stability.Score);
      Assert.Equal("2 fine, 1 to keep an eye on (Stop errors).", stability.Explanation);
      // Overall: (25·100 + 25·78 + 20·100 + 10·100 + 10·100) / 90 = 93.9 → 94.
      Assert.Equal(94, s.Score);
    }

    [Fact]
    public void CoolingEfficiencyCountsForAQuarterOfCooling() {
      List<CoolingEfficiencyEntry> efficiency = new List<CoolingEfficiencyEntry> {
        new CoolingEfficiencyEntry { Name = "CPU", Kind = "CPU", Score = 60, Rating = "Fair", Confidence = HealthConfidence.Medium },
        new CoolingEfficiencyEntry { Name = "GPU", Kind = "GPU", Score = null, Rating = "Learning", Confidence = HealthConfidence.None }
      };
      ReliabilitySection s = ReliabilityScore.Compute(HealthyPc(), efficiency, 40);
      ReliabilityPart cooling = s.Parts.Single(p => p.Key == "cooling");
      Assert.Equal(90, cooling.Score); // 0.75·100 + 0.25·60
      Assert.Contains("CPU 60 (Fair)", cooling.Explanation);
    }

    [Fact]
    public void ThinDataGivesNoScoreButTheProgress() {
      ReliabilitySection young = ReliabilityScore.Compute(HealthyPc(), null, 3);
      Assert.Null(young.Score);
      Assert.Equal("Not enough data yet", young.Label);
      Assert.Equal(HealthConfidence.None, young.Confidence);
      Assert.Equal(71, young.ProgressPercent); // half of 3/7 days + all the parts
      Assert.Contains("3 of 7 days of readings", young.Summary);

      List<HealthItem> few = new List<HealthItem> {
        Item("Drives", "SSD", HealthVerdict.Good, HealthConfidence.High),
        Item("Throttling", "Throttling", HealthVerdict.Good, HealthConfidence.Medium),
        Item("Cooling", "Cooling health", HealthVerdict.NotEnoughData, HealthConfidence.None, "Cooling health is still learning.")
      };
      ReliabilitySection thin = ReliabilityScore.Compute(few, null, 30);
      Assert.Null(thin.Score);
      Assert.Contains("2 parts of 3 measured", thin.Summary);
      Assert.InRange(thin.ProgressPercent!.Value, 1, 99);
      Assert.Contains(thin.NotMeasured, n => n.StartsWith("Cooling: cooling health is still learning"));
    }

    [Fact]
    public void TheScoreNeverCallsAPartFaulty() {
      foreach (int score in Enumerable.Range(0, 101))
        Assert.DoesNotContain("fault", ReliabilityScore.LabelFor(score), StringComparison.OrdinalIgnoreCase);
      List<HealthItem> bad = HealthyPc();
      bad.Add(Item("Drives", "Old HDD", HealthVerdict.Problem, HealthConfidence.High));
      bad.Add(Item("Crashes", "Stop errors", HealthVerdict.Problem, HealthConfidence.High));
      ReliabilitySection s = ReliabilityScore.Compute(bad, null, 60);
      Assert.True(s.Score < 75);
      Assert.Contains(s.Limits, l => l.Contains("never calls a part faulty"));
      Assert.Contains("1 problem (Old HDD)", s.Parts.Single(p => p.Key == "storage").Explanation);
    }

    // ---- in the report and Check my PC --------------------------------------------------------

    [Fact]
    public void TheReportMergesTheExtrasAndCarriesTheScore() {
      HealthReport report = HealthReportBuilder.Build(new HealthReportInput {
        NowUtc = Now, AppVersion = "1.1.0-test", HistorySinceUtc = Now.AddDays(-12),
        DoctorItems = new List<HealthItem> {
          Item("Crashes", "Unexpected restarts", HealthVerdict.Good, HealthConfidence.Medium)
        },
        ExtraItems = new List<HealthItem> {
          Item("Crashes", "Unexpected restarts", HealthVerdict.Watch, HealthConfidence.Low, "Restarted 3 times."),
          Item("Fans", "CPU Fan wear", HealthVerdict.Watch, HealthConfidence.Medium, "CPU Fan: 1,120 RPM at 60 % in October, 980 RPM now (−12 %).")
        }
      });
      Assert.Single(report.Items, i => CheckSources.KeyOf(i) == "crashes");
      Assert.Contains(report.Items, i => i.Area == "Fans");
      Assert.NotNull(report.Reliability);
      Assert.Equal(12, report.Reliability!.DataDays);
      Assert.Contains("Reliability score", report.ToHtml());
      report.Seal();
      HealthReport again = HealthReport.Parse(report.ToJson());
      Assert.True(again.VerifyChecksum());
      Assert.Equal(report.Reliability.Label, again.Reliability!.Label);

      PcCheckResult check = PcCheck.Run(new PcCheckInput { NowUtc = Now, Report = report });
      Assert.Same(report.Reliability, check.Reliability);
      Assert.Contains(check.Items, i => i.Title == "CPU Fan wear" && i.Group == PcCheckGroup.NeedsAttention && i.Link == PcCheckLink.Health);
    }

    [Fact]
    public void OldReportsWithoutAScoreStillVerify() {
      HealthReport report = HealthReportBuilder.Build(new HealthReportInput { NowUtc = Now, AppVersion = "1.0.0" });
      report.Reliability = null;
      report.Seal();
      string json = System.Text.Encoding.UTF8.GetString(report.ToJson());
      Assert.DoesNotContain("reliability", json);
      Assert.True(HealthReport.Parse(report.ToJson()).VerifyChecksum());
    }

    [Fact]
    public void CheckMyPcSortsCoolingEfficiency() {
      HealthReport report = HealthReportBuilder.Build(new HealthReportInput { NowUtc = Now, AppVersion = "1.1.0-test" });
      report.CoolingEfficiency = new List<CoolingEfficiencyEntry> {
        new CoolingEfficiencyEntry { Name = "Processor", Kind = "CPU", Score = 82, Rating = "Good", Confidence = HealthConfidence.Medium, Headline = "Cooled well for its class." },
        new CoolingEfficiencyEntry { Name = "Graphics card", Kind = "GPU", Score = 38, Rating = "Weak", Confidence = HealthConfidence.High, Headline = "Runs warm for its class." },
        new CoolingEfficiencyEntry { Name = "SSD", Kind = "SSD", Score = null, Rating = "Learning", Confidence = HealthConfidence.None, Headline = "Learning: 20 of 60 minutes." }
      };
      PcCheckResult check = PcCheck.Run(new PcCheckInput { NowUtc = Now, Report = report });
      Assert.Equal(PcCheckGroup.Fine, check.Items.Single(i => i.Title == "Cooling efficiency: Processor").Group);
      PcCheckItem weak = check.Items.Single(i => i.Title == "Cooling efficiency: Graphics card");
      Assert.Equal(PcCheckGroup.NeedsAttention, weak.Group);
      Assert.True(weak.Tentative);
      Assert.Equal(HealthConfidence.Medium, weak.Confidence); // a guide against rough ranges: never high
      Assert.Equal(PcCheckGroup.NotMeasured, check.Items.Single(i => i.Title == "Cooling efficiency: SSD").Group);
    }
  }
}
