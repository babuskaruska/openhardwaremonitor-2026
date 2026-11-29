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
using System.Text.Json;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Network;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class NetworkUsageTests {

    private const double GiB = 1024.0 * 1024 * 1024;
    private static readonly DateTime Start = new DateTime(2026, 11, 3, 8, 0, 0, DateTimeKind.Utc);

    /// <summary>One wired adapter with interface counters (GB of 2^30 bytes since boot), a clock and the service.</summary>
    private sealed class Rig : IDisposable {
      public readonly SimComputer Computer = new SimComputer();
      public readonly SimHardware Adapter = new SimHardware("Ethernet", HardwareType.Network, "nic",
        "00000000-0000-0000-0000-000000000001");
      public readonly SimSensor Down, Up;
      public readonly string Directory = Path.Combine(Path.GetTempPath(), "ohm-network-tests", Guid.NewGuid().ToString("N"));
      public readonly FanTestSettings Settings = new FanTestSettings();
      public NetworkUsageService Service;
      public DateTime Now = Start;
      public DateTime Boot = Start.AddHours(-1);
      public double CounterDown, CounterUp;
      public readonly List<DataCapNotification> Notifications = new List<DataCapNotification>();

      public Rig() {
        Down = Adapter.Add("Data Downloaded", SensorType.Data);
        Up = Adapter.Add("Data Uploaded", SensorType.Data);
        Adapter.Add("Download Speed", SensorType.Throughput);
        Computer.Add(Adapter);
        Publish();
        Service = Create();
      }

      public NetworkUsageService Create() {
        NetworkUsageService service = new NetworkUsageService(Computer, Settings, Directory, () => Now, () => Boot,
          TimeZoneInfo.Utc);
        service.CapReached += (s, e) => Notifications.Add(e);
        return service;
      }

      public void Publish() {
        Down.Value = (float)CounterDown;
        Up.Value = (float)CounterUp;
      }

      /// <summary>Runs for a while, moving GB (of 2^30 bytes) per hour, sampled every second.</summary>
      public void Run(TimeSpan duration, double downPerHour, double upPerHour, bool sample = true) {
        int seconds = (int)duration.TotalSeconds;
        for (int i = 0; i < seconds; i++) {
          CounterDown += downPerHour / 3600;
          CounterUp += upPerHour / 3600;
          Publish();
          if (sample)
            Service.Sample();
          Now = Now.AddSeconds(1);
        }
      }

      /// <summary>A reboot: the counters start from zero.</summary>
      public void Reboot(TimeSpan off) {
        Now += off;
        Boot = Now;
        CounterDown = 0;
        CounterUp = 0;
        Publish();
      }

      public NetworkUsageReport Report() {
        return Service.Evaluate();
      }

      public void Dispose() {
        try {
          if (System.IO.Directory.Exists(Directory))
            System.IO.Directory.Delete(Directory, true);
        } catch (IOException) {
        }
      }
    }

    private static double Gb(double bytes) {
      return bytes / GiB;
    }

    [Fact]
    public void TrafficIsAddedUpPerDay() {
      using (Rig rig = new Rig()) {
        rig.Run(TimeSpan.FromHours(2), 3, 0.5);
        NetworkUsageReport r = rig.Report();
        Assert.Equal(6, Gb(r.TodayTotals.Down), 1);
        Assert.Equal(1, Gb(r.TodayTotals.Up), 1);
        // Past midnight: a new day, the month keeps both.
        rig.Now = rig.Now.Date.AddDays(1).AddHours(9);
        rig.Run(TimeSpan.FromHours(1), 2, 0);
        r = rig.Report();
        Assert.Equal(2, Gb(r.TodayTotals.Down), 1);
        Assert.Equal(8, Gb(r.Cycle.Down), 1);
        Assert.Equal(8, Gb(r.Last30Days.Down), 1);
        Assert.Equal(2, r.Daily.Count(p => p.Down > 0));
        Assert.Equal(r.Today, r.Daily[r.Daily.Count - 1].Date);
      }
    }

    [Fact]
    public void AClockSetFarForwardAndCorrectedDoesNotHideTheTraffic() {
      using (Rig rig = new Rig()) {
        rig.Run(TimeSpan.FromHours(1), 1, 0);
        DateTime real = rig.Now;
        rig.Now = real.AddDays(200);   // a wrong clock for a while
        rig.Run(TimeSpan.FromHours(1), 1, 0);
        rig.Now = real.AddHours(1);    // corrected
        rig.Run(TimeSpan.FromHours(1), 2, 0);
        NetworkUsageReport r = rig.Report();
        // Everything lands on today, including what was counted on the wrong date.
        Assert.Equal(4, Gb(r.TodayTotals.Down), 1);
        Assert.Equal(r.Today, r.Daily[r.Daily.Count - 1].Date);
      }
    }

    [Fact]
    public void WindowsBootCounterTellsARestartFromARebootWhateverTheClockDoes() {
      using (Rig rig = new Rig()) {
        long bootId = 715;
        rig.Service.BootId = () => bootId;
        rig.Run(TimeSpan.FromHours(1), 4, 1);
        Assert.True(rig.Service.Save());
        rig.Run(TimeSpan.FromHours(1), 5, 0, sample: false);
        // The clock is stepped by 10 minutes within the same boot: the boot
        // time worked out from it moves, the boot counter does not.
        rig.Boot = rig.Boot.AddMinutes(10);
        rig.Service = rig.Create();
        rig.Service.BootId = () => bootId;
        rig.Service.Load();
        rig.Run(TimeSpan.FromMinutes(10), 0, 0);
        Assert.Equal(9, Gb(rig.Report().TodayTotals.Down), 1);   // not 4 + 9 counted again
        Assert.True(rig.Service.Save());

        // A reboot that the clock cannot see (the boot time comes out the
        // same): the counter went up, so the traffic since the boot counts.
        bootId++;
        rig.CounterDown = 2;
        rig.CounterUp = 0;
        rig.Publish();
        rig.Service = rig.Create();
        rig.Service.BootId = () => bootId;
        rig.Service.Load();
        rig.Run(TimeSpan.FromMinutes(10), 0, 0);
        Assert.Equal(11, Gb(rig.Report().TodayTotals.Down), 1);
      }
    }

    [Fact]
    public void ReadingTheBootCounterDoesNotThrow() {
      // Readable without administrator rights on Windows 10 and 11; null elsewhere.
      long? id = NetworkUsageService.ReadBootId();
      Assert.True(id == null || id >= 0);
    }

    [Fact]
    public void ARestartOfTheAppCountsWhatMovedWhileItWasClosed() {
      using (Rig rig = new Rig()) {
        rig.Run(TimeSpan.FromHours(1), 4, 1);
        Assert.True(rig.Service.Save());
        // Closed for an hour while 5 GB came down; same boot.
        rig.Run(TimeSpan.FromHours(1), 5, 0, sample: false);
        rig.Service = rig.Create();
        rig.Service.Load();
        Assert.Null(rig.Service.LoadProblem);
        rig.Run(TimeSpan.FromMinutes(10), 0, 0);
        Assert.Equal(9, Gb(rig.Report().TodayTotals.Down), 1);
      }
    }

    [Fact]
    public void AfterARebootTheTrafficSinceTheBootIsCounted() {
      using (Rig rig = new Rig()) {
        rig.Run(TimeSpan.FromHours(1), 4, 0);
        rig.Service.Save();
        rig.Reboot(TimeSpan.FromMinutes(30));
        // Before the application starts after the reboot, 2 GB come down.
        rig.Run(TimeSpan.FromMinutes(30), 4, 0, sample: false);
        rig.Service = rig.Create();
        rig.Service.Load();
        rig.Run(TimeSpan.FromMinutes(30), 2, 0);
        Assert.Equal(7, Gb(rig.Report().TodayTotals.Down), 1);
      }
    }

    [Fact]
    public void TheFirstStartDoesNotPutDaysOfTrafficOnToday() {
      using (Rig rig = new Rig()) {
        rig.Boot = rig.Now.AddDays(-3);
        rig.CounterDown = 120;
        rig.Publish();
        rig.Service = rig.Create();
        rig.Run(TimeSpan.FromHours(1), 1, 0);
        Assert.Equal(1, Gb(rig.Report().TodayTotals.Down), 1);
      }
    }

    [Fact]
    public void ARebootTodayCountsFromTheBootOnTheFirstStart() {
      using (Rig rig = new Rig()) {
        rig.Boot = rig.Now.AddHours(-1);
        rig.CounterDown = 3;
        rig.Publish();
        rig.Service = rig.Create();
        rig.Run(TimeSpan.FromHours(1), 1, 0);
        Assert.Equal(4, Gb(rig.Report().TodayTotals.Down), 1);
      }
    }

    [Fact]
    public void AnAdapterResetCountsFromZero() {
      using (Rig rig = new Rig()) {
        rig.Run(TimeSpan.FromHours(1), 4, 0);
        rig.CounterDown = 0;   // the driver restarted after sleep
        rig.Run(TimeSpan.FromHours(1), 2, 0);
        Assert.Equal(6, Gb(rig.Report().TodayTotals.Down), 1);
      }
    }

    [Theory]
    [InlineData("2026-11-20", 1, "2026-11-01")]
    [InlineData("2026-11-20", 15, "2026-11-15")]
    [InlineData("2026-11-10", 15, "2026-10-15")]
    [InlineData("2026-03-01", 28, "2026-02-28")]
    [InlineData("2026-01-05", 10, "2025-12-10")]
    [InlineData("2026-11-20", 31, "2026-10-28")]
    public void BillingCyclesStartOnTheirDay(string today, int day, string start) {
      Assert.Equal(DateTime.Parse(start), NetworkUsageFormat.CycleStart(DateTime.Parse(today), day));
    }

    [Fact]
    public void TheCycleUsesTheBillingDay() {
      using (Rig rig = new Rig()) {
        rig.Service.CycleDay = 4;
        rig.Run(TimeSpan.FromHours(1), 5, 0);   // 3 Nov: the cycle that started on 4 Oct
        rig.Now = new DateTime(2026, 11, 4, 9, 0, 0, DateTimeKind.Utc);
        rig.Run(TimeSpan.FromHours(1), 1, 0);
        NetworkUsageReport r = rig.Report();
        Assert.Equal(new DateTime(2026, 11, 4), r.CycleStart);
        Assert.Equal(new DateTime(2026, 12, 4), r.CycleEnd);
        Assert.Equal(1, Gb(r.Cycle.Down), 1);
        Assert.Equal(6, Gb(r.Last30Days.Down), 1);
        Assert.StartsWith("Since ", r.CycleLabel);
      }
    }

    [Fact]
    public void TheCapNotifiesAt80AndAt100PercentOncePerCycle() {
      using (Rig rig = new Rig()) {
        rig.Service.CapGigabytes = 10;   // decimal GB
        rig.Run(TimeSpan.FromHours(1), 7, 0.2);   // 7.7 GB
        rig.Service.Maintain();
        Assert.Empty(rig.Notifications);
        rig.Run(TimeSpan.FromMinutes(30), 1, 0);   // 8.2 GB counted
        rig.Service.Maintain();
        Assert.Single(rig.Notifications);
        Assert.Equal(80, rig.Notifications[0].Percent);
        Assert.Equal(DataCapState.Near, rig.Notifications[0].Report.CapState);
        rig.Service.Maintain();
        Assert.Single(rig.Notifications);
        rig.Run(TimeSpan.FromHours(1), 2, 0);
        rig.Service.Maintain();
        Assert.Equal(2, rig.Notifications.Count);
        Assert.Equal(100, rig.Notifications[1].Percent);
        // Remembered across a restart.
        rig.Service.Save();
        rig.Service = rig.Create();
        rig.Service.Load();
        rig.Run(TimeSpan.FromMinutes(1), 1, 0);
        rig.Service.Maintain();
        Assert.Equal(2, rig.Notifications.Count);
        // A new month starts over.
        rig.Now = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
        rig.Run(TimeSpan.FromHours(1), 9, 0);
        rig.Service.Maintain();
        Assert.Equal(3, rig.Notifications.Count);
        Assert.Equal(80, rig.Notifications[2].Percent);
      }
    }

    [Fact]
    public void UploadsCanBeLeftOutOfTheCap() {
      using (Rig rig = new Rig()) {
        rig.Service.CapGigabytes = 100;
        rig.Service.CapCountsUpload = false;
        rig.Run(TimeSpan.FromHours(1), 10, 30);
        NetworkUsageReport r = rig.Report();
        Assert.Equal(r.Cycle.Down, r.CycleCounted);
        Assert.InRange(r.CapUsed, 0.10, 0.11);
      }
    }

    [Fact]
    public void ThePaceProjectsTheCycle() {
      using (new CultureScope("en-US"))
      using (Rig rig = new Rig()) {
        rig.Service.CapGigabytes = 500;
        rig.Now = new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc);
        rig.Boot = rig.Now.AddHours(-1);
        for (int d = 0; d < 10; d++) {
          rig.Run(TimeSpan.FromHours(2), 5, 0);   // ~10.7 GB a day
          rig.Now = rig.Now.Date.AddDays(1).AddHours(9);
        }
        rig.Now = rig.Now.AddDays(-1).Date.AddHours(20);
        NetworkUsageReport r = rig.Report();
        Assert.Equal(30 * r.CycleCounted / 10, r.ProjectedCycle, 0);
        string sentence = NetworkUsageFormat.CapSentence(r);
        Assert.Contains("of 500 GB used", sentence);
        Assert.Contains("by 30 Nov at this pace", sentence);
      }
    }

    [Fact]
    public void OffStopsCountingAndOnStartsFresh() {
      using (Rig rig = new Rig()) {
        rig.Run(TimeSpan.FromHours(1), 2, 0);
        rig.Service.Enabled = false;
        rig.Run(TimeSpan.FromHours(1), 6, 0);
        rig.Service.Enabled = true;
        rig.Run(TimeSpan.FromHours(1), 1, 0);
        Assert.Equal(3, Gb(rig.Report().TodayTotals.Down), 1);
      }
    }

    [Fact]
    public void SamplingIsAllocationFree() {
      using (Rig rig = new Rig()) {
        rig.Run(TimeSpan.FromMinutes(1), 1, 1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        rig.Run(TimeSpan.FromMinutes(20), 1, 1);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
      }
    }

    [Fact]
    public void TheReportIsJson() {
      using (Rig rig = new Rig()) {
        rig.Service.CapGigabytes = 50;
        rig.Run(TimeSpan.FromHours(1), 3, 1);
        byte[] json = NetworkUsageFormat.ToUtf8Bytes(rig.Report());
        using (JsonDocument doc = JsonDocument.Parse(json)) {
          JsonElement root = doc.RootElement;
          Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
          Assert.InRange(root.GetProperty("todayTotals").GetProperty("downloadedBytes").GetDouble(), 3.1e9, 3.3e9);
          Assert.Equal(50e9, root.GetProperty("cap").GetProperty("bytes").GetDouble());
          Assert.Equal("under", root.GetProperty("cap").GetProperty("state").GetString());
          Assert.Equal(30, root.GetProperty("daily").GetArrayLength());
          Assert.Equal("Ethernet", root.GetProperty("adapters")[0].GetProperty("name").GetString());
        }
      }
    }

    [Theory]
    [InlineData(412e9, "412 GB")]
    [InlineData(4.24e9, "4.2 GB")]
    [InlineData(1.24e12, "1.24 TB")]
    [InlineData(380e6, "380 MB")]
    public void BytesUseDecimalUnits(double bytes, string text) {
      using (new CultureScope("en-US"))
        Assert.Equal(text, NetworkUsageFormat.Bytes(bytes));
    }
  }
}
