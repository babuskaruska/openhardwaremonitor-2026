/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Globalization;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Stress;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>The Test page's words and numbers (GUI/Modern/TestText.cs, linked).</summary>
  public sealed class TestTextTests : IDisposable {

    private const string S = "\u00A0";
    private readonly CultureInfo before = CultureInfo.CurrentCulture;

    public TestTextTests() {
      CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
    }

    public void Dispose() {
      CultureInfo.CurrentCulture = before;
    }

    private static readonly IReadOnlyList<string> HybridCores = new[] {
      "P", "P", "P", "P", "P", "P", "P", "P", "E", "E", "E", "E", "E", "E", "E", "E", "E", "E", "E", "E"
    };

    private static StressStatus Status(StressKind kind, StressOutcome outcome, int seconds, int errors = 0, int whea = 0,
      IReadOnlyList<StressEvent>? events = null, string? message = null, int minutes = 30) {
      return new StressStatus {
        Options = new StressOptions { Kind = kind, Duration = TimeSpan.FromMinutes(minutes) },
        Outcome = outcome,
        Elapsed = TimeSpan.FromSeconds(seconds),
        Errors = errors,
        WheaErrors = whea,
        Events = events ?? Array.Empty<StressEvent>(),
        Message = message
      };
    }

    // ---- time -------------------------------------------------------------------------

    [Theory]
    [InlineData(0, "00:00")]
    [InlineData(5.9, "00:05")]
    [InlineData(754, "12:34")]
    [InlineData(3599, "59:59")]
    [InlineData(3723, "1:02:03")]
    [InlineData(-4, "00:00")]
    public void ClockReadsLikeAStopwatch(double seconds, string expected) {
      Assert.Equal(expected, TestText.Clock(TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData(45, "45" + S + "s")]
    [InlineData(300, "5" + S + "min")]
    [InlineData(3600, "60" + S + "min")]
    [InlineData(5400, "90" + S + "min")]
    [InlineData(7200, "2" + S + "h")]
    [InlineData(9000, "2" + S + "h 30" + S + "min")]
    public void LengthsForCaptions(double seconds, string expected) {
      Assert.Equal(expected, TestText.Length(TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData(1, "1" + S + "second")]
    [InlineData(60, "1" + S + "minute")]
    [InlineData(1800, "30" + S + "minutes")]
    [InlineData(3600, "60" + S + "minutes")]
    [InlineData(7200, "2" + S + "hours")]
    [InlineData(8400, "2" + S + "hours 20" + S + "minutes")]
    public void LengthsForSentences(double seconds, string expected) {
      Assert.Equal(expected, TestText.LengthWords(TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData("45", 45)]
    [InlineData(" 45 ", 45)]
    [InlineData("45 min", 45)]
    [InlineData("45m", 45)]
    [InlineData("90 minutes", 90)]
    [InlineData("1.5 h", 90)]
    [InlineData("1,5h", 90)]
    [InlineData("1 h 30 min", 90)]
    [InlineData("1h30", 90)]
    [InlineData("1:30", 90)]
    [InlineData("2 hours", 120)]
    [InlineData("20m 30s", 20.5)]
    [InlineData("24 h", 1440)]
    [InlineData("1", 1)]
    public void ReadsCustomLengths(string text, double minutes) {
      Assert.True(TestText.TryParseDuration(text, out TimeSpan value), text);
      Assert.Equal(TimeSpan.FromMinutes(minutes), value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("30 s")]
    [InlineData("0")]
    [InlineData("25 h")]
    [InlineData("1:75")]
    [InlineData("10 parsecs")]
    [InlineData("5 5")]
    [InlineData("-5")]
    [InlineData("10 min please")]
    public void RejectsLengthsOutOfRangeOrUnreadable(string? text) {
      Assert.False(TestText.TryParseDuration(text, out _));
    }

    [Theory]
    [InlineData(30, true)]
    [InlineData(60, true)]
    [InlineData(10, false)]
    [InlineData(45, false)]
    [InlineData(90, false)]
    public void ThirtyAndSixtyMinutesEarnACertificate(int minutes, bool earns) {
      Assert.Equal(earns, TestText.EarnsCertificate(TimeSpan.FromMinutes(minutes)));
    }

    // ---- options and state --------------------------------------------------------------

    [Fact]
    public void LongExtremeAndPowerRunsAreConfirmed() {
      Assert.False(TestText.NeedsConfirmation(new StressOptions { Kind = StressKind.Cpu, Duration = TimeSpan.FromMinutes(10) }));
      Assert.True(TestText.NeedsConfirmation(new StressOptions { Kind = StressKind.Cpu, Duration = TimeSpan.FromMinutes(30) }));
      Assert.True(TestText.NeedsConfirmation(new StressOptions {
        Kind = StressKind.Cpu, Duration = TimeSpan.FromMinutes(5), Intensity = StressIntensity.Extreme
      }));
      // Intensity does not apply to memory, so Extreme there is no reason to ask.
      Assert.False(TestText.NeedsConfirmation(new StressOptions {
        Kind = StressKind.Memory, Duration = TimeSpan.FromMinutes(5), Intensity = StressIntensity.Extreme
      }));
      Assert.True(TestText.NeedsConfirmation(new StressOptions { Kind = StressKind.Power, Duration = TimeSpan.FromMinutes(5) }));
    }

    [Fact]
    public void SummaryNamesTheTest() {
      Assert.Equal("Processor  ·  Extreme  ·  30" + S + "min", TestText.Summary(new StressOptions {
        Kind = StressKind.Cpu, Intensity = StressIntensity.Extreme, Duration = TimeSpan.FromMinutes(30)
      }));
      Assert.Equal("Memory  ·  75" + S + "% of free memory  ·  10" + S + "min", TestText.Summary(new StressOptions {
        Kind = StressKind.Memory, MemoryShare = 0.75, Duration = TimeSpan.FromMinutes(10)
      }));
    }

    [Fact]
    public void ChipFollowsTheRun() {
      Assert.Equal(("Ready", TestTone.Neutral), TestText.Chip(null, false));
      Assert.Equal(("Running  12:34", TestTone.Running), TestText.Chip(Status(StressKind.Cpu, StressOutcome.Running, 754), true));
      Assert.Equal(("Passed", TestTone.Good), TestText.Chip(Status(StressKind.Cpu, StressOutcome.Passed, 1800), false));
      Assert.Equal(("Failed", TestTone.Hot), TestText.Chip(Status(StressKind.Cpu, StressOutcome.Failed, 60), false));
      Assert.Equal(("Stopped for safety", TestTone.Warm),
        TestText.Chip(Status(StressKind.Cpu, StressOutcome.StoppedForSafety, 60), false));
      Assert.Equal(("Stopped", TestTone.Neutral), TestText.Chip(Status(StressKind.Cpu, StressOutcome.Cancelled, 60), false));
    }

    [Theory]
    [InlineData(0, "P", "P-core 1")]
    [InlineData(6, "P", "P-core 7")]
    [InlineData(12, "E", "E-core 5")]
    [InlineData(40, "", "Core 41")]
    public void CoreLabels(int core, string _, string expected) {
      Assert.Equal(expected, TestText.CoreLabel(core, HybridCores));
    }

    [Fact]
    public void CoreLabelWithoutHybridInformation() {
      Assert.Equal("Core 3", TestText.CoreLabel(2, null));
      Assert.Equal("Core 3", TestText.CoreLabel(2, new[] { "", "", "" }));
    }

    // ---- results in words ---------------------------------------------------------------

    [Fact]
    public void FailedCoreIsNamedWithWhenAndWhatToDo() {
      StressStatus status = Status(StressKind.CpuCoreCycle, StressOutcome.Failed, 842, errors: 1, events: new[] {
        new StressEvent(TimeSpan.FromSeconds(2), "info", "Started."),
        new StressEvent(TimeSpan.FromMinutes(14), "error", "Wrong result.", 6)
      });
      Assert.Equal("P-core 7 returned a wrong result after 14" + S + "min.",
        TestText.ResultHeadline(status, HybridCores));
      Assert.StartsWith("Only this core gave a wrong result. If it runs with an undervolt or a Curve Optimizer offset", TestText.ResultAdvice(status));
    }

    [Fact]
    public void SeveralErrorsNameTheFirst() {
      StressStatus status = Status(StressKind.Cpu, StressOutcome.Failed, 1200, errors: 3, events: new[] {
        new StressEvent(TimeSpan.FromMinutes(9), "error", "Wrong result.", 12),
        new StressEvent(TimeSpan.FromMinutes(11), "error", "Wrong result.", 3)
      });
      Assert.Equal("3" + S + "wrong results; the first from E-core 5 after 9" + S + "min.",
        TestText.ResultHeadline(status, HybridCores));
    }

    [Fact]
    public void MemoryAndGraphicsFailuresDoNotNameACore() {
      StressStatus memory = Status(StressKind.Memory, StressOutcome.Failed, 300, errors: 1, events: new[] {
        new StressEvent(TimeSpan.FromSeconds(185), "error", "Pattern mismatch.", 4)
      });
      Assert.Equal("The memory returned a wrong value after 3" + S + "min.", TestText.ResultHeadline(memory, HybridCores));
      Assert.Contains("XMP or EXPO", TestText.ResultAdvice(memory));
      StressStatus gpu = Status(StressKind.Gpu, StressOutcome.Failed, 300, errors: 1, events: new[] {
        new StressEvent(TimeSpan.FromSeconds(45), "error", "Mismatch.")
      });
      Assert.Equal("The graphics card returned a wrong result after 45" + S + "s.", TestText.ResultHeadline(gpu));
    }

    [Fact]
    public void HardwareErrorsAloneAreExplained() {
      StressStatus status = Status(StressKind.Cpu, StressOutcome.Failed, 900, whea: 2, events: new[] {
        new StressEvent(TimeSpan.FromMinutes(12), "whea", "Corrected machine check.")
      });
      Assert.Equal("Windows reported 2" + S + "hardware errors (WHEA) after 12" + S + "min.", TestText.ResultHeadline(status));
      Assert.Contains("Windows logs these", TestText.ResultAdvice(status));
    }

    [Fact]
    public void PassedSaysHowLongWithoutAnError() {
      StressStatus status = Status(StressKind.Cpu, StressOutcome.Passed, 1800);
      Assert.Equal("The processor ran 30" + S + "minutes of verified math without a single error.", TestText.ResultHeadline(status));
      Assert.Contains("certificate below", TestText.ResultAdvice(status));
      StressStatus ten = Status(StressKind.Gpu, StressOutcome.Passed, 600, minutes: 10);
      Assert.Contains("30- or 60-minute run earns a certificate", TestText.ResultAdvice(ten));
    }

    [Fact]
    public void SafetyStopUsesTheEnginesSentence() {
      StressStatus status = Status(StressKind.Power, StressOutcome.StoppedForSafety, 1033,
        message: "Stopped: the processor reached 95 °C");
      Assert.Equal("Stopped: the processor reached 95 °C after 17" + S + "min.", TestText.ResultHeadline(status));
      Assert.Contains("cooling could not keep up", TestText.ResultAdvice(status));
      StressStatus silent = Status(StressKind.Power, StressOutcome.StoppedForSafety, 30, events: new[] {
        new StressEvent(TimeSpan.FromSeconds(30), "safety", "A fan stopped.")
      });
      Assert.Equal("A fan stopped after 30" + S + "s.", TestText.ResultHeadline(silent));
    }

    [Fact]
    public void StoppedByHandAndCouldNotRun() {
      Assert.Equal("You stopped the test after 4" + S + "min, with no errors until then.",
        TestText.ResultHeadline(Status(StressKind.Memory, StressOutcome.Cancelled, 263)));
      Assert.Null(TestText.ResultAdvice(Status(StressKind.Memory, StressOutcome.Cancelled, 263)));
      Assert.Equal("No Direct3D 11.", TestText.ResultHeadline(Status(StressKind.Gpu, StressOutcome.CouldNotRun, 0,
        message: "No Direct3D 11")));
      Assert.Equal("The test could not start.", TestText.ResultHeadline(Status(StressKind.Cpu, StressOutcome.CouldNotRun, 0)));
    }

    [Fact]
    public void CoreStatesMarkDoneCurrentAndFailed() {
      HashSet<int> visited = new HashSet<int> { 0, 1, 2, 6 };
      int[] states = TestText.CoreStates(8, 7, visited, new[] {
        new StressEvent(TimeSpan.FromMinutes(10), "error", "Wrong.", 6),
        new StressEvent(TimeSpan.FromMinutes(11), "throttle", "Hot.", 2)
      });
      Assert.Equal(new[] { 1, 1, 1, 0, 0, 0, 3, 2 }, states);
      Assert.Empty(TestText.CoreStates(0, null, visited, Array.Empty<StressEvent>()));
    }

    // ---- series and figures -------------------------------------------------------------

    [Fact]
    public void StatsSkipUnknownValues() {
      SeriesStats stats = TestText.Stats(new[] { float.NaN, 40f, 80f, float.NaN, 60f });
      Assert.Equal(40, stats.Min);
      Assert.Equal(80, stats.Max);
      Assert.Equal(60, stats.Average, 6);
      Assert.Equal(60, stats.Last);
      Assert.Equal(3, stats.Count);
      Assert.Equal(0, TestText.Stats(new[] { float.NaN }).Count);
    }

    [Theory]
    [InlineData("cpu-temp", "°C", "temp")]
    [InlineData("gpu-hotspot", "°C", "temp")]
    [InlineData("wall-power", "W", "power")]
    [InlineData("cpu-clock", "MHz", "clock")]
    [InlineData("gpu-clock", "MHz", "gpu-clock")]
    [InlineData("fan", "RPM", "fan")]
    [InlineData("memory-used", "GB", "GB")]
    [InlineData("throughput", "GFLOPS", "throughput")]
    public void SeriesAreGroupedForCharts(string id, string unit, string group) {
      Assert.Equal(group, TestText.SeriesGroup(new StressSeries(id, "x", unit, Array.Empty<float>())));
    }

    [Theory]
    [InlineData(7012.4, "7,012")]
    [InlineData(89.64, "89.6")]
    [InlineData(1.844, "1.84")]
    [InlineData(0, "–")]
    [InlineData(double.NaN, "–")]
    public void StorageSpeeds(double mbps, string expected) {
      Assert.Equal(expected, TestText.MBps(mbps));
    }

    [Theory]
    [InlineData(442381631488L, "412" + S + "GB")]
    [InlineData(8589934592L, "8" + S + "GB")]
    [InlineData(1351079888211L, "1.2" + S + "TB")]
    [InlineData(268435456L, "256" + S + "MB")]
    public void DriveSizes(long bytes, string expected) {
      Assert.Equal(expected, TestText.Bytes(bytes));
    }

    [Fact]
    public void VolumeLabels() {
      Assert.Equal("C:  Windows  ·  412" + S + "GB free", TestText.VolumeLabel("C:\\", "Windows", 442381631488L));
      Assert.Equal("D:  ·  8" + S + "GB free", TestText.VolumeLabel("D:\\", "", 8589934592L));
    }

    [Theory]
    [InlineData("95", false, 95)]
    [InlineData("95 °C", false, 95)]
    [InlineData("203", true, 95)]
    [InlineData("87,5", false, 87.5)]
    public void ReadsSafetyLimits(string text, bool fahrenheit, double celsius) {
      Assert.True(TestText.TryParseLimit(text, fahrenheit, out double value));
      Assert.Equal(celsius, value, 3);
    }

    [Theory]
    [InlineData("30", false)]
    [InlineData("120", false)]
    [InlineData("hot", false)]
    [InlineData("", false)]
    [InlineData("95", true)]
    public void RejectsUnsafeOrUnreadableLimits(string text, bool fahrenheit) {
      Assert.False(TestText.TryParseLimit(text, fahrenheit, out _));
    }

    [Fact]
    public void TemperaturesFollowTheUnit() {
      Assert.Equal("95" + S + "°C", TestText.Temperature(95, false));
      Assert.Equal("203" + S + "°F", TestText.Temperature(95, true));
    }

    // ---- benchmark history ---------------------------------------------------------------

    private static List<BenchmarkResult> History(params double[] multi) {
      List<BenchmarkResult> list = new List<BenchmarkResult>();
      for (int i = 0; i < multi.Length; i++)
        list.Add(new BenchmarkResult {
          TimeUtc = new DateTime(2026, 3, 3, 12, 0, 0, DateTimeKind.Utc).AddDays(30 * i),
          CpuMultiThreadScore = multi[i],
          CpuSingleThreadScore = 2300,
          MemoryLatencyNanoseconds = 70 + i
        });
      return list;
    }

    [Theory]
    [InlineData(-8.4, "−8" + S + "%")]
    [InlineData(3.2, "+3" + S + "%")]
    [InlineData(0.3, "±0" + S + "%")]
    [InlineData(-0.4, "±0" + S + "%")]
    public void ChangesUseATrueMinus(double percent, string expected) {
      Assert.Equal(expected, TestText.ChangeText(percent));
    }

    [Fact]
    public void ChangeSinceFirstAndPrevious() {
      List<BenchmarkResult> history = History(36000, 36200, 33120);
      ScoreChange change = TestText.Change(history, r => r.CpuMultiThreadScore);
      Assert.Equal(-8, change.SinceFirst!.Value, 6);
      Assert.Equal((33120 - 36200) / 36200.0 * 100, change.SincePrevious!.Value, 6);
      Assert.Equal("−8" + S + "% since 3 Mar", TestText.SinceFirstText(change, new DateTime(2026, 11, 29)));
      Assert.Equal("−9" + S + "% vs the last run", TestText.SincePreviousText(change));
      Assert.Equal(TestTone.Warm, TestText.ChangeTone(change.SinceFirst));
      Assert.Equal("−8" + S + "% since 3 Mar 2026", TestText.SinceFirstText(change, new DateTime(2027, 1, 2)));
    }

    [Fact]
    public void LatencyThatRisesIsWorse() {
      ScoreChange change = TestText.Change(History(1, 1, 1), r => r.MemoryLatencyNanoseconds, higherIsBetter: false);
      Assert.True(change.SinceFirst < 0);
    }

    [Fact]
    public void NothingToCompareWithOneRun() {
      ScoreChange change = TestText.Change(History(36000), r => r.CpuMultiThreadScore);
      Assert.Null(change.SinceFirst);
      Assert.Null(TestText.SinceFirstText(change));
      Assert.Null(TestText.CpuDropNote(History(36000)));
      Assert.Equal(TestTone.Neutral, TestText.ChangeTone(null));
    }

    [Fact]
    public void ProcessorDropPointsToCooling() {
      string? note = TestText.CpuDropNote(History(36000, 36100, 33120), new DateTime(2026, 11, 29));
      Assert.NotNull(note);
      Assert.StartsWith("The processor's all-core score is 8" + S + "% lower than on 3 Mar.", note);
      Assert.Contains("Health page", note);
      Assert.Null(TestText.CpuDropNote(History(36000, 35100)));
    }

    [Fact]
    public void MissingScoresAreSkippedInTheHistory() {
      List<BenchmarkResult> history = History(36000, 36000);
      history.Insert(1, new BenchmarkResult { TimeUtc = history[0].TimeUtc.AddDays(1) });
      float[] values = TestText.History(history, r => r.CpuMultiThreadScore);
      Assert.True(float.IsNaN(values[1]));
      Assert.Equal(0, TestText.Change(history, r => r.CpuMultiThreadScore).SinceFirst!.Value, 6);
    }

    // ---- test history ---------------------------------------------------------------------

    private static TestRunEntry Run(int day, StressKind kind, StressOutcome outcome, string bios, string memory,
      int? core = null, int errors = 0, int whea = 0) {
      return new TestRunEntry {
        StartedUtc = new DateTime(2026, 11, day, 20, 0, 0, DateTimeKind.Utc), Kind = kind, Outcome = outcome,
        Duration = TimeSpan.FromMinutes(30), Bios = bios, MemorySpeed = memory, FailedCore = core, Errors = errors,
        WheaErrors = whea
      };
    }

    [Fact]
    public void HistoryHighlightsWhatChanged() {
      List<TestRunEntry> newestFirst = new List<TestRunEntry> {
        Run(29, StressKind.Cpu, StressOutcome.Passed, "F17", "DDR4-3600"),
        Run(28, StressKind.Memory, StressOutcome.Failed, "F17", "DDR4-3600", errors: 3),
        Run(27, StressKind.Memory, StressOutcome.Passed, "F17", "DDR4-3200"),
        Run(26, StressKind.Cpu, StressOutcome.Passed, "F17", "DDR4-3200"),
        Run(21, StressKind.Cpu, StressOutcome.Failed, "F16", "DDR4-3200", whea: 2),
        Run(18, StressKind.Power, StressOutcome.StoppedForSafety, "F16", "DDR4-3200"),
      };
      var highlights = TestText.HistoryHighlights(newestFirst);
      Assert.Equal(("Passed with the memory at DDR4-3600 (was DDR4-3200)", TestTone.Neutral), highlights[0]);
      Assert.Equal(("Memory failed after the memory speed changed (DDR4-3200 → DDR4-3600)", TestTone.Hot), highlights[1]);
      Assert.Null(highlights[2]);
      Assert.Equal(("First pass since the BIOS changed (F16 → F17)", TestTone.Good), highlights[3]);
      Assert.Null(highlights[4]);
      Assert.Null(highlights[5]);
    }

    [Fact]
    public void HistoryNotesAPassAfterFailures() {
      var highlights = TestText.HistoryHighlights(new[] {
        Run(29, StressKind.CpuCoreCycle, StressOutcome.Passed, "F17", "DDR4-3200"),
        Run(28, StressKind.CpuCoreCycle, StressOutcome.Failed, "F17", "DDR4-3200", core: 6, errors: 1),
        Run(27, StressKind.CpuCoreCycle, StressOutcome.Failed, "F17", "DDR4-3200", core: 6, errors: 1),
        Run(26, StressKind.CpuCoreCycle, StressOutcome.Passed, "F17", "DDR4-3200"),
      });
      Assert.Equal(("Passes again after 2" + S + "failed runs", TestTone.Good), highlights[0]);
      Assert.Equal(TestTone.Warm, highlights[2]!.Value.Tone);
      Assert.Null(highlights[3]);
    }

    [Fact]
    public void FailedWhereNamesTheCoreOrPart() {
      Assert.Equal("P-core 7", TestText.FailedWhere(Run(1, StressKind.CpuCoreCycle, StressOutcome.Failed, "F1", "x", core: 6),
        HybridCores));
      Assert.Equal("Hardware error", TestText.FailedWhere(Run(1, StressKind.Cpu, StressOutcome.Failed, "F1", "x", whea: 1), null));
      Assert.Null(TestText.FailedWhere(Run(1, StressKind.Cpu, StressOutcome.Passed, "F1", "x"), null));
      TestRunEntry memory = Run(1, StressKind.Memory, StressOutcome.Failed, "F1", "x", errors: 1);
      memory.FailedPart = "Memory at 14.2 GB";
      Assert.Equal("Memory at 14.2 GB", TestText.FailedWhere(memory, null));
    }

    [Fact]
    public void HistoryEntryFromTheEnginesRecord() {
      TestRunEntry e = TestRunEntry.From(new StressRunRecord {
        StartedUtc = new DateTime(2026, 11, 29, 20, 0, 0, DateTimeKind.Utc), Kind = StressKind.CpuCoreCycle,
        PlannedDuration = TimeSpan.FromMinutes(30), ActualDuration = TimeSpan.FromMinutes(14), Outcome = StressOutcome.Failed,
        Errors = 1, FailedCores = new[] { "P-Core #7" }, BiosVersion = "F17", MemorySpeed = "DDR4-3600", CertificateId = null
      });
      Assert.Equal("P-Core #7", TestText.FailedWhere(e, null));
      Assert.Equal(TimeSpan.FromMinutes(14), e.Elapsed);
      Assert.Equal("F17", e.Bios);
      TestRunEntry m = TestRunEntry.From(new StressRunRecord { Kind = StressKind.Memory, Outcome = StressOutcome.Failed,
        FirstMemoryError = "at 14.2 GB" });
      Assert.Equal("at 14.2 GB", m.FailedPart);
    }

    // ---- certificates --------------------------------------------------------------------

    [Fact]
    public void CertificateWords() {
      StressCertificate certificate = new StressCertificate {
        Kind = StressKind.Cpu, Intensity = StressIntensity.Extreme, Duration = TimeSpan.FromMinutes(60),
        Checksum = "3b1c9f0a5e7d2b8846c1f0e9a2d3b4c5d6e7f8091a2b3c4d5e6f7a8b9c0d77e9",
        System = new[] { new KeyValuePair<string, string>("Processor", "Intel Core i7-14700KF") }
      };
      Assert.Equal("Processor stability", TestText.CertificateHeading(certificate.Kind));
      Assert.Equal("Processor  ·  60" + S + "min  ·  Extreme", TestText.CertificateTitle(certificate));
      Assert.Equal("Passed 60" + S + "minutes of verified math at Extreme intensity, without a single error.",
        TestText.CertificateSentence(certificate));
      Assert.Equal("3b1c9f0a…77e9", TestText.ShortChecksum(certificate.Checksum));
      Assert.Equal("–", TestText.ShortChecksum(""));
      Assert.Equal("Intel Core i7-14700KF", TestText.SystemValue(certificate, "processor"));
      Assert.Null(TestText.SystemValue(certificate, "BIOS"));
    }
  }
}
