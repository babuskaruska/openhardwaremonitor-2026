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
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Health;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class DriveWearTests {

    private static readonly DateTime Start = new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>A simulated PC with one NVMe drive, a clock and the service.</summary>
    private sealed class Rig : IDisposable {
      public readonly SimComputer Computer = new SimComputer();
      public readonly SimHardware Drive = new SimHardware("Example NVMe SSD 1TB", HardwareType.HDD, "nvme", "0");
      public readonly SimSensor Written, Life, Spare, SpareThreshold, MediaErrors, Unsafe, Throttle, Temperature;
      public readonly string Directory = Path.Combine(Path.GetTempPath(), "ohm-drive-tests", Guid.NewGuid().ToString("N"));
      public readonly FanTestSettings Settings = new FanTestSettings();
      public DriveWearService Service;
      public DateTime Now = Start;
      public double GigabytesWritten;
      /// <summary>GB per 1 % of wear; the indicator follows the writes.</summary>
      public double PerPercent = 6000;
      public double? Capacity = 1000;

      public Rig(double written = 35000, bool withLife = true) {
        Written = Drive.Add("Total Bytes Written", SensorType.Data);
        Life = withLife ? Drive.Add("Remaining Life", SensorType.Level) : null!;
        Spare = Drive.Add("Available Spare", SensorType.Level);
        SpareThreshold = Drive.Add("Available Spare Threshold", SensorType.Level);
        MediaErrors = Drive.Add("Media Errors", SensorType.Factor);
        Unsafe = Drive.Add("Unsafe Shutdowns", SensorType.Factor);
        Throttle = Drive.Add("Thermal Throttle Events", SensorType.Factor);
        Temperature = Drive.Add("Temperature", SensorType.Temperature);
        Spare.Value = 100;
        SpareThreshold.Value = 10;
        MediaErrors.Value = 0;
        Unsafe.Value = 12;
        Throttle.Value = 0;
        Temperature.Value = 41;
        GigabytesWritten = written;
        Computer.Add(Drive);
        Service = Create();
      }

      public DriveWearService Create() {
        return new DriveWearService(Computer, Settings, Directory, () => Now, TimeZoneInfo.Utc) {
          TestCapacity = _ => Capacity
        };
      }

      public void Publish() {
        Written.Value = (float)GigabytesWritten;
        if (Life != null)
          Life.Value = (float)Math.Max(0, 100 - Math.Floor(GigabytesWritten / PerPercent));
      }

      /// <summary>Days of use: ten hours a day, sampled every minute, writing evenly.</summary>
      public void Run(int days, double perDay = 40, Action<int>? beforeDay = null) {
        for (int d = 0; d < days; d++) {
          beforeDay?.Invoke(d);
          DateTime day = Now.Date;
          Now = day.AddHours(9);
          for (int m = 0; m < 600; m++) {
            GigabytesWritten += perDay / 600;
            Publish();
            Service.Sample();
            Now = Now.AddMinutes(1);
          }
          Now = day.AddDays(1);
        }
      }

      public void Dispose() {
        try {
          if (System.IO.Directory.Exists(Directory))
            System.IO.Directory.Delete(Directory, true);
        } catch (IOException) {
        }
      }
    }

    [Theory]
    [InlineData(1000, 1000, 600)]
    [InlineData(1024, 1000, 600)]
    [InlineData(960, 1000, 600)]
    [InlineData(500, 512, 300)]
    [InlineData(250, 256, 150)]
    [InlineData(2000, 2000, 1200)]
    [InlineData(4096, 4000, 2400)]
    public void TypicalEnduranceFollowsTheCapacityClass(double capacity, double cls, double terabytes) {
      (double Gigabytes, double Terabytes)? typical = DriveWearEvaluator.TypicalFor(capacity);
      Assert.NotNull(typical);
      Assert.Equal(cls, typical!.Value.Gigabytes);
      Assert.Equal(terabytes, typical.Value.Terabytes);
    }

    [Fact]
    public void TinyOrUnknownCapacitiesHaveNoTypicalEndurance() {
      Assert.Null(DriveWearEvaluator.TypicalFor(32));
      Assert.Null(DriveWearEvaluator.TypicalFor(double.NaN));
    }

    [Fact]
    public void RatesUseTheWindowAndSkipGaps() {
      List<DriveDay> days = new List<DriveDay>();
      DateTime d0 = new DateTime(2026, 1, 1);
      for (int i = 0; i < 100; i++) {
        if (i % 7 == 6)
          continue;   // a day the PC was off
        DriveDay day = DriveDay.Empty(d0.AddDays(i));
        // 20 GB a day for 60 days, then 50 GB a day.
        day.Written = 1000 + (i < 60 ? i * 20 : 60 * 20 + (i - 60) * 50);
        days.Add(day);
      }
      DateTime today = d0.AddDays(99);
      (double rate30, int span30) = DriveWearEvaluator.Rate(days, today, 30);
      Assert.InRange(span30, 30, 31);   // day 69 is missing: from day 68
      Assert.Equal(50, rate30, 6);
      (double rate90, int span90) = DriveWearEvaluator.Rate(days, today, 90);
      Assert.InRange(span90, 89, 91);
      Assert.Equal(33, rate90, 6);   // 51 days at 20 and 39 at 50
    }

    [Fact]
    public void ASingleDayHasNoPaceYet() {
      using (Rig rig = new Rig()) {
        rig.Run(1);
        DriveWear d = rig.Service.Evaluate().Drives.Single();
        Assert.False(d.HasPace);
        Assert.Equal(DriveWearVerdict.Learning, d.Verdict);
        Assert.StartsWith("Learning how much you write", d.Forecast);
        Assert.Contains("written", d.Forecast);
      }
    }

    [Fact]
    public void TwoDaysGiveAnEarlyEstimate() {
      using (Rig rig = new Rig()) {
        rig.Run(3);
        DriveWear d = rig.Service.Evaluate().Drives.Single();
        Assert.True(d.HasPace);
        Assert.True(d.PaceIsEarly);
        Assert.Equal(40, d.Pace, 1);
        Assert.Contains("early estimate", d.Forecast);
        Assert.Equal(DriveWearVerdict.Good, d.Verdict);
      }
    }

    [Fact]
    public void TheWearIndicatorGivesTheEnduranceBeforeAnyStepIsSeen() {
      using (Rig rig = new Rig(written: 32000)) {
        rig.Run(20);
        DriveWear d = rig.Service.Evaluate().Drives.Single();
        Assert.Equal(EnduranceSource.WearIndicator, d.Source);
        Assert.Equal(95, d.LifeRemaining);
        // 32 800 GB at 5 % used, read as 5.5 %.
        Assert.Equal(32800 / 5.5, d.GigabytesPerPercent, 0);
        Assert.Equal(40, d.Pace, 1);
        Assert.InRange(d.YearsLeft, 37, 40);
        Assert.Contains("At your pace of 40 GB a day, this drive's rated endurance lasts about", d.Forecast);
        Assert.Contains("From the drive's own wear indicator: 5 % used", d.Basis);
      }
    }

    [Fact]
    public void TwoStepsOfTheIndicatorMeasureTheDrive() {
      using (Rig rig = new Rig(written: 35000)) {
        // Steps at 36 000 GB (day 25) and 42 000 GB (day 175).
        rig.Run(180);
        DriveWear d = rig.Service.Evaluate().Drives.Single();
        Assert.Equal(EnduranceSource.Measured, d.Source);
        Assert.Equal(6000, d.GigabytesPerPercent, 0);
        Assert.Equal(93, d.LifeRemaining);
        Assert.InRange(d.YearsLeft, 37.5, 39);
        Assert.Contains("about 38 more years", d.Forecast);
        Assert.StartsWith("Measured on this drive", d.Basis);
        Assert.False(d.PaceIsEarly);
        Assert.Equal(90, d.PaceDays);
      }
    }

    [Fact]
    public void AStepWhileTheAppWasClosedIsNotMeasured() {
      using (Rig rig = new Rig(written: 35990)) {
        rig.Run(2);
        rig.Service.Save();
        // Writes while the application was not running cross a step.
        rig.GigabytesWritten += 100;
        rig.Service = rig.Create();
        rig.Service.Load();
        rig.Run(2);
        DriveWear d = rig.Service.Evaluate().Drives.Single();
        Assert.NotEqual(EnduranceSource.Measured, d.Source);
      }
    }

    [Fact]
    public void WithoutAWearIndicatorTheTypicalEnduranceIsUsed() {
      using (Rig rig = new Rig(written: 20000, withLife: false)) {
        rig.Run(40, perDay: 50);
        DriveWear d = rig.Service.Evaluate().Drives.Single();
        Assert.Equal(EnduranceSource.Typical, d.Source);
        Assert.Equal(600, d.TypicalTerabytes);
        double endurance = 600 * DriveWearEvaluator.GigabytesPerTerabyte;
        Assert.Equal(endurance - d.WrittenGigabytes, d.RemainingGigabytes, 3);
        Assert.Contains("typical 600 TB written for 1 TB drives", d.Basis);
        Assert.Contains("does not report its own wear", d.Basis);
      }
    }

    [Fact]
    public void NewMediaErrorsAreWorseAndOldOnesAreWorthWatching() {
      using (Rig rig = new Rig()) {
        rig.Run(10);
        rig.MediaErrors.Value = 3;
        rig.Run(2);
        DriveWear d = rig.Service.Evaluate().Drives.Single();
        Assert.Equal(DriveWearVerdict.Worse, d.Verdict);
        Assert.Contains(d.Findings, f => f.Key == "media-errors-rising" && f.Message.StartsWith("3 new media errors"));
        // A month and more later, with no new ones: watch.
        rig.Run(35);
        d = rig.Service.Evaluate().Drives.Single();
        Assert.Equal(DriveWearVerdict.Watch, d.Verdict);
        Assert.Contains(d.Findings, f => f.Key == "media-errors");
      }
    }

    [Fact]
    public void SpareAtTheLimitIsWorse() {
      using (Rig rig = new Rig()) {
        rig.Spare.Value = 15;
        rig.Run(3);
        Assert.Equal(DriveWearVerdict.Watch, rig.Service.Evaluate().Drives.Single().Verdict);
        rig.Spare.Value = 10;
        rig.Run(1);
        DriveWear d = rig.Service.Evaluate().Drives.Single();
        Assert.Equal(DriveWearVerdict.Worse, d.Verdict);
        Assert.Contains(d.Findings, f => f.Key == "spare-exhausted");
      }
    }

    [Fact]
    public void UnsafeShutdownsAndThrottlingAreNoted() {
      using (Rig rig = new Rig()) {
        rig.Run(3);
        rig.Unsafe.Value = 15;
        rig.Throttle.Value = 4;
        rig.Run(1);
        DriveWear d = rig.Service.Evaluate().Drives.Single();
        Assert.Equal(DriveWearVerdict.Good, d.Verdict);
        Assert.Contains(d.Findings, f => f.Key == "unsafe-shutdowns" && f.Message.StartsWith("3 unsafe shutdowns"));
        Assert.Contains(d.Findings, f => f.Key == "thermal-throttling" && f.Message.Contains("4 times"));
      }
    }

    [Fact]
    public void AHeavyWriterIsWarnedAboutTheEndurance() {
      using (Rig rig = new Rig(written: 500000)) {
        rig.PerPercent = 6000;   // 83 % used
        rig.Run(40, perDay: 600);
        DriveWear d = rig.Service.Evaluate().Drives.Single();
        Assert.Equal(DriveWearVerdict.Watch, d.Verdict);
        Assert.Contains(d.Findings, f => f.Key == "life-low");
        Assert.Contains(d.Findings, f => f.Key == "endurance-soon");
      }
    }

    [Fact]
    public void HardDisksAreNotTracked() {
      using (Rig rig = new Rig()) {
        SimHardware disk = new SimHardware("Example HDD 4TB", HardwareType.HDD, "hdd", "1");
        disk.Add("Temperature", SensorType.Temperature).Value = 35;
        disk.Add("Used Space", SensorType.Load).Value = 50;
        rig.Computer.Add(disk);
        rig.Run(2);
        DriveWearReport report = rig.Service.Evaluate();
        Assert.Single(report.Drives);
        Assert.Equal("/nvme/0", report.Drives[0].Id);
      }
    }

    [Fact]
    public void AClockSetFarForwardAndCorrectedDoesNotStopRecording() {
      using (Rig rig = new Rig()) {
        rig.Run(3);
        DateTime real = rig.Now;
        rig.Now = real.AddDays(300);   // one wrong day
        rig.Run(1);
        rig.Now = real;                 // corrected
        rig.Run(2);
        Assert.Equal(5, rig.Service.Evaluate().Drives.Single().DaysRecorded);
      }
    }

    [Fact]
    public void TheHistorySurvivesARestart() {
      using (Rig rig = new Rig()) {
        rig.Run(5);
        DriveWear before = rig.Service.Evaluate().Drives.Single();
        Assert.True(rig.Service.Save());
        Assert.True(File.Exists(rig.Service.FilePath));
        rig.Service = rig.Create();
        rig.Service.Load();
        Assert.Null(rig.Service.LoadProblem);
        DriveWear after = rig.Service.Evaluate().Drives.Single();
        Assert.Equal(before.DaysRecorded, after.DaysRecorded);
        Assert.Equal(before.Pace, after.Pace, 6);
        Assert.Equal(before.WrittenGigabytes, after.WrittenGigabytes, 2);
        Assert.Equal(1000, after.CapacityGigabytes);
        Assert.False(after.IsPresent);   // not seen yet in this session
        rig.Run(1);
        Assert.True(rig.Service.Evaluate().Drives.Single().IsPresent);
        Assert.Equal(6, rig.Service.Evaluate().Drives.Single().DaysRecorded);
      }
    }

    [Fact]
    public void ADamagedFileIsMovedAsideAndTheBackupRestored() {
      using (Rig rig = new Rig()) {
        rig.Run(3);
        Assert.True(rig.Service.Save());
        rig.Run(1);
        Assert.True(rig.Service.Save());   // the first save is now the .bak
        File.WriteAllText(rig.Service.FilePath, "{ not json");
        rig.Service = rig.Create();
        rig.Service.Load();
        Assert.NotNull(rig.Service.LoadProblem);
        Assert.Contains("previous save was restored", rig.Service.LoadProblem);
        Assert.Equal(3, rig.Service.Evaluate().Drives.Single().DaysRecorded);
        Assert.NotEmpty(System.IO.Directory.GetFiles(rig.Directory, "drive-wear.corrupt-*.json"));
      }
    }

    [Fact]
    public void ADriveInAnotherSlotKeepsItsHistory() {
      using (Rig rig = new Rig()) {
        rig.Run(4);
        rig.Service.Save();
        rig.Computer.Remove(rig.Drive);
        SimHardware moved = new SimHardware(rig.Drive.Name, HardwareType.HDD, "nvme", "1");
        SimSensor written = moved.Add("Total Bytes Written", SensorType.Data);
        written.Value = (float)rig.GigabytesWritten + 40;
        rig.Computer.Add(moved);
        rig.Service = rig.Create();
        rig.Service.Load();
        rig.Now = rig.Now.AddHours(10);
        rig.Service.Sample();
        DriveWear d = rig.Service.Evaluate().Drives.Single();
        Assert.Equal("/nvme/1", d.Id);
        Assert.Equal(5, d.DaysRecorded);
      }
    }

    [Fact]
    public void SamplingIsCheapAndAllocationFree() {
      using (Rig rig = new Rig()) {
        rig.Run(1);
        rig.Now = rig.Now.AddHours(9);
        rig.Service.Sample();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) {
          rig.Now = rig.Now.AddSeconds(31);   // every other call does the work
          rig.GigabytesWritten += 0.01;
          rig.Publish();
          rig.Service.Sample();
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
      }
    }

    [Fact]
    public void TheReportFormatsAsJsonAndMarkdown() {
      using (Rig rig = new Rig()) {
        rig.Run(10);
        DriveWearReport report = rig.Service.Evaluate();
        string json = System.Text.Encoding.UTF8.GetString(DriveWearFormat.ToUtf8Bytes(report));
        using (System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(json)) {
          System.Text.Json.JsonElement drive = doc.RootElement.GetProperty("drives")[0];
          Assert.Equal("good", drive.GetProperty("verdict").GetString());
          Assert.Equal("wearIndicator", drive.GetProperty("enduranceSource").GetString());
          Assert.True(drive.GetProperty("paceGBPerDay").GetDouble() > 39);
        }
        string md = DriveWearFormat.ToMarkdown(report);
        Assert.Contains("## Drive wear", md);
        Assert.Contains("Example NVMe SSD 1TB: Good", md);
      }
    }

    [Theory]
    [InlineData(41.2, "about 41 years")]
    [InlineData(2.46, "about 2.5 years")]
    [InlineData(1.0, "about 1 year")]
    [InlineData(0.66, "about 8 months")]
    [InlineData(0.01, "less than a month")]
    [InlineData(250, "well over 100 years")]
    public void DurationsReadNaturally(double years, string text) {
      using (new CultureScope("en-US"))
        Assert.Equal(text, DriveWearText.Duration(years));
    }
  }

  /// <summary>Sets the current culture for a test.</summary>
  internal sealed class CultureScope : IDisposable {
    private readonly System.Globalization.CultureInfo previous;

    public CultureScope(string name) {
      previous = System.Globalization.CultureInfo.CurrentCulture;
      System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(name);
    }

    public void Dispose() {
      System.Globalization.CultureInfo.CurrentCulture = previous;
    }
  }
}
