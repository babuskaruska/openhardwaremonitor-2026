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
using OpenHardwareMonitor.Collections;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.FanSafety;
using OpenHardwareMonitor.Hardware.LPC;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  // ---- fakes -------------------------------------------------------------------------

  /// <summary>Hardware that can hand its fans back, recording what it was asked.</summary>
  internal sealed class FakeRestorableHardware : IHardware, IFanRestorable {

    public FakeRestorableHardware(HardwareType type = HardwareType.SuperIO, string chip = "IT8689E") {
      HardwareType = type;
      Chip = chip;
    }

    public string Chip { get; }
    public byte[]? SavedState { get; set; } = new byte[] { 0xD0, 1, 0x41, 2 };
    public List<(string Id, bool HandBack)> Restores { get; } = new List<(string, bool)>();
    public FanRestoreResult Result { get; set; } = FanRestoreResult.Restored;

    public FanRestoreRecord? CaptureRestore(ISensor controlSensor) {
      FanRestoreKind kind = HardwareType == HardwareType.GpuNvidia ? FanRestoreKind.Nvidia : FanRestoreKind.SuperIO;
      return new FanRestoreRecord(controlSensor.Identifier.ToString(), kind,
        kind == FanRestoreKind.SuperIO ? Chip : "", kind == FanRestoreKind.SuperIO ? SavedState : null);
    }

    public FanRestoreResult Restore(ISensor controlSensor, FanRestoreRecord record, bool handBack) {
      Restores.Add((record.SensorIdentifier, handBack));
      return handBack ? Result : FanRestoreResult.StateLoaded;
    }

    public string Name { get; set; } = "Fake";
    public Identifier Identifier { get; } = new Identifier("fake");
    public HardwareType HardwareType { get; }
    public string GetReport() { return ""; }
    public void Update() { }
    public IHardware[] SubHardware { get { return new IHardware[0]; } }
    public IHardware Parent { get { return null!; } }
    public ISensor[] Sensors { get { return new ISensor[0]; } }
#pragma warning disable CS0067
    public event SensorEventHandler? SensorAdded;
    public event SensorEventHandler? SensorRemoved;
#pragma warning restore CS0067
    public void Accept(IVisitor visitor) { }
    public void Traverse(IVisitor visitor) { }
  }

  /// <summary>A sensor with hardware behind it (FanTestSensor has none).</summary>
  internal sealed class SafetySensor : ISensor {

    public SafetySensor(string identifier, SensorType type, IHardware? hardware, IControl? control = null) {
      Identifier = new Identifier(identifier.Trim('/').Split('/'));
      SensorType = type;
      Hardware = hardware!;
      Control = control!;
    }

    public IHardware Hardware { get; }
    public SensorType SensorType { get; }
    public Identifier Identifier { get; }
    public string Name { get; set; } = "Sensor";
    public int Index { get { return 0; } }
    public bool IsDefaultHidden { get { return false; } }
    public IReadOnlyArray<IParameter> Parameters { get { return null!; } }
    public float? Value { get; set; }
    public float? Min { get { return null; } }
    public float? Max { get { return null; } }
    public void ResetMin() { }
    public void ResetMax() { }
    public IEnumerable<SensorValue> Values { get { return new SensorValue[0]; } }
    public IControl Control { get; }
    public void Accept(IVisitor visitor) { visitor.VisitSensor(this); }
    public void Traverse(IVisitor visitor) { }
  }

  internal sealed class FakeSink : IFanHandoverSink {
    public long Heartbeat;
    public int Interval;
    public string List = "";
    public int ListWrites;
    public FanHandoverMainFlags Flags;
    public int HangRestores { get; set; }
    public bool Disposed;

    public void WriteHeartbeat(long heartbeat, long milliseconds, int intervalMilliseconds) {
      Heartbeat = heartbeat;
      Interval = intervalMilliseconds;
    }

    public bool WriteList(string text) {
      List = text;
      ListWrites++;
      return true;
    }

    public void SetMainFlags(FanHandoverMainFlags flags) {
      Flags = flags;
    }

    public void Dispose() {
      Disposed = true;
    }
  }

  internal sealed class FakeWatchdogProcess : IFanWatchdogProcess {
    public bool HasExited { get; set; }
    public void Dispose() { }
  }

  internal sealed class TempFolder : IDisposable {
    public TempFolder() {
      Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ohm-fan-safety-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose() {
      try {
        Directory.Delete(Path, true);
      } catch (IOException) {
      }
    }
  }

  // ---- the restore list ------------------------------------------------------------------

  public class FanRestoreListTests {

    [Fact]
    public void ARecordSurvivesARoundTrip() {
      FanRestoreRecord record = new FanRestoreRecord("/lpc/it8689e/control/1", FanRestoreKind.SuperIO,
        "IT8689E", new byte[] { 0xD0, 0x01, 0x41, 0x02 });
      Assert.Equal("/lpc/it8689e/control/1|SuperIO|IT8689E|d0014102", record.Serialize());
      Assert.True(FanRestoreRecord.TryParse(record.Serialize(), out FanRestoreRecord? back));
      Assert.Equal(record, back);
    }

    [Fact]
    public void AGraphicsCardNeedsNoState() {
      FanRestoreRecord record = new FanRestoreRecord("/nvidiagpu/0/control/0", FanRestoreKind.Nvidia, "", null);
      Assert.True(FanRestoreRecord.TryParse(record.Serialize(), out FanRestoreRecord? back));
      Assert.Empty(back!.State);
      Assert.True(back.NeedsGpu);
      Assert.False(back.NeedsMainboard);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/lpc/it8689e/control/1|SuperIO|IT8689E")]
    [InlineData("/lpc/it8689e/control/1|SuperIO|IT8689E|d0|extra")]
    [InlineData("lpc/it8689e/control/1|SuperIO|IT8689E|d0")]
    [InlineData("/lpc/it 8689e/control/1|SuperIO|IT8689E|d0")]
    [InlineData("/lpc/it8689e/control/1|superio|IT8689E|d0")]
    [InlineData("/lpc/it8689e/control/1|7|IT8689E|d0")]
    [InlineData("/lpc/it8689e/control/1|SuperIO|IT-8689E|d0")]
    [InlineData("/lpc/it8689e/control/1|SuperIO|IT8689E|d")]
    [InlineData("/lpc/it8689e/control/1|SuperIO|IT8689E|zz")]
    [InlineData("/lpc/it8689e/control/1|SuperIO|IT8689E|000102030405060708090a0b0c0d0e0f10")]
    public void UnusualLinesAreRefused(string line) {
      Assert.False(FanRestoreRecord.TryParse(line, out _));
    }

    [Fact]
    public void AListSkipsBadLinesAndDuplicates() {
      string text = "/a/control/0|SuperIO|NCT6798D|5033\r\n" +
        "garbage\n" +
        "/a/control/0|SuperIO|NCT6798D|0000\n" +
        "\n" +
        "/nvidiagpu/0/control/0|Nvidia||\n";
      List<FanRestoreRecord> records = FanRestoreList.Parse(text);
      Assert.Equal(2, records.Count);
      Assert.Equal(new byte[] { 0x50, 0x33 }, records[0].State);
      Assert.Equal(FanRestoreKind.Nvidia, records[1].Kind);
      Assert.True(FanRestoreList.SequenceEqual(records, FanRestoreList.Parse(FanRestoreList.Serialize(records))));
    }

    [Fact]
    public void AListIsCapped() {
      string text = string.Concat(Enumerable.Range(0, 100).Select(i => "/a/control/" + i + "|Nvidia||\n"));
      Assert.Equal(FanRestoreList.MaxRecords, FanRestoreList.Parse(text).Count);
    }
  }

  // ---- the handover file and shared memory ----------------------------------------------------

  public class FanHandoverTests {

    private static FanHandoverState State(bool restored = false) {
      return new FanHandoverState(new string('a', 32), 1234, "id:7", restored, new[] {
        new FanRestoreRecord("/lpc/nct6798d/control/1", FanRestoreKind.SuperIO, "NCT6798D", new byte[] { 0x50, 0x33 }),
        new FanRestoreRecord("/nvidiagpu/0/control/0", FanRestoreKind.Nvidia, "", null)
      });
    }

    [Fact]
    public void TheFileSurvivesARoundTrip() {
      FanHandoverState? back = FanHandoverFile.Parse(FanHandoverFile.Serialize(State()));
      Assert.NotNull(back);
      Assert.Equal(new string('a', 32), back!.Token);
      Assert.Equal(1234, back.ProcessId);
      Assert.Equal("id:7", back.Boot);
      Assert.False(back.Restored);
      Assert.Equal(2, back.Records.Count);
    }

    [Fact]
    public void AnUnknownVersionOrBadTokenIsNotTrusted() {
      Assert.Null(FanHandoverFile.Parse("version=2\nfan=/a/control/0|Nvidia||\n"));
      Assert.Null(FanHandoverFile.Parse("fan=/a/control/0|Nvidia||\n"));
      FanHandoverState? state = FanHandoverFile.Parse("version=1\ntoken=..\\x\nfan=/a/control/0|Nvidia||\n");
      Assert.Equal("", state!.Token);
      Assert.Single(state.Records);
    }

    [Fact]
    public void TheFileIsWrittenMarkedAndDeleted() {
      using TempFolder folder = new TempFolder();
      Assert.Null(FanHandoverFile.TryRead(folder.Path));
      Assert.True(FanHandoverFile.Write(folder.Path, State()));
      Assert.False(FanHandoverFile.TryRead(folder.Path)!.Restored);

      FanHandoverFile.MarkRestored(folder.Path, new string('b', 32)); // another session: ignored
      Assert.False(FanHandoverFile.TryRead(folder.Path)!.Restored);
      FanHandoverFile.MarkRestored(folder.Path, new string('a', 32));
      Assert.True(FanHandoverFile.TryRead(folder.Path)!.Restored);

      FanHandoverFile.Delete(folder.Path);
      Assert.False(File.Exists(FanHandoverFile.PathIn(folder.Path)));
    }

    [Fact]
    public void TokensAreHexadecimalOnly() {
      Assert.True(FanHandoverChannel.IsValidToken(FanHandoverChannel.NewToken()));
      Assert.False(FanHandoverChannel.IsValidToken(null));
      Assert.False(FanHandoverChannel.IsValidToken("abc"));
      Assert.False(FanHandoverChannel.IsValidToken("..\\..\\Global\\something0000"));
      Assert.False(FanHandoverChannel.IsValidToken(new string('A', 32)));
    }

    [Fact]
    public void BothEndsOfTheSharedMemoryAgree() {
      string token = FanHandoverChannel.NewToken();
      using FanHandoverChannel main = FanHandoverChannel.Create(token);
      using FanHandoverChannel? watchdog = FanHandoverChannel.TryOpen(token);
      Assert.NotNull(watchdog);

      FanHandoverSnapshot first = watchdog!.Read();
      Assert.Equal(0, first.Heartbeat);
      Assert.Equal("", first.ListText);

      main.WriteHeartbeat(42, 123456, 1000);
      Assert.True(main.WriteList("/a/control/0|Nvidia||\n"));
      main.SetMainFlags(FanHandoverMainFlags.NothingControlled);
      FanHandoverSnapshot second = watchdog.Read();
      Assert.Equal(42, second.Heartbeat);
      Assert.Equal(123456, second.HeartbeatMilliseconds);
      Assert.Equal(1000, second.IntervalMilliseconds);
      Assert.Equal("/a/control/0|Nvidia||\n", second.ListText);
      Assert.True(second.ListVersion > first.ListVersion);
      Assert.Equal(FanHandoverMainFlags.NothingControlled, second.MainFlags);

      watchdog.SetHangRestores(1);
      watchdog.SetWatchdogProcessId(777);
      Assert.Equal(1, main.HangRestores);
      Assert.Equal(777, main.WatchdogProcessId);

      Assert.False(main.WriteList(new string('x', FanHandoverChannel.MaxListBytes + 1)));
      Assert.Equal("/a/control/0|Nvidia||\n", watchdog.Read().ListText);
    }

    [Fact]
    public void AMissingSharedMemoryIsNull() {
      Assert.Null(FanHandoverChannel.TryOpen(FanHandoverChannel.NewToken()));
      Assert.Null(FanHandoverChannel.TryOpen("not a token"));
    }

    [Fact]
    public void BootIdentitiesCompare() {
      Assert.True(BootIdentity.Same("id:5", "id:5"));
      Assert.False(BootIdentity.Same("id:5", "id:6"));
      Assert.True(BootIdentity.Same("time:2026-11-30T08:00", "time:2026-11-30T08:02"));
      Assert.False(BootIdentity.Same("time:2026-11-30T08:00", "time:2026-11-30T09:00"));
      Assert.False(BootIdentity.Same("", "id:5"));
      Assert.False(string.IsNullOrEmpty(BootIdentity.Current()));
    }
  }

  // ---- the watchdog's decisions ----------------------------------------------------------------

  public class FanWatchdogMonitorTests {

    private const string OneFan = "/lpc/it8689e/control/1|SuperIO|IT8689E|d0014102\n";

    private static FanHandoverSnapshot Snap(long heartbeat, string list = OneFan, int version = 1,
      FanHandoverMainFlags flags = FanHandoverMainFlags.None, int interval = 1000) {
      return new FanHandoverSnapshot(heartbeat, 0, interval, flags, 0, version, list);
    }

    [Fact]
    public void ACleanExitNeverTouchesTheFans() {
      FanWatchdogMonitor monitor = new FanWatchdogMonitor();
      Assert.Equal(FanWatchdogAction.Exit, monitor.Observe(true,
        Snap(5, flags: FanHandoverMainFlags.CleanExit), 0));
    }

    [Fact]
    public void ADeathWithoutACleanExitHandsTheFansBack() {
      FanWatchdogMonitor monitor = new FanWatchdogMonitor();
      Assert.Equal(FanWatchdogAction.Wait, monitor.Observe(false, Snap(1), 0));
      Assert.Equal(FanWatchdogAction.RestoreAndExit, monitor.Observe(true, Snap(1), 1000));
      Assert.Single(monitor.Records);
    }

    [Fact]
    public void ADeathWithNothingListedJustExits() {
      FanWatchdogMonitor monitor = new FanWatchdogMonitor();
      Assert.Equal(FanWatchdogAction.Exit, monitor.Observe(true, Snap(1, "", 3), 0));
    }

    [Fact]
    public void AnEmptyListEndsTheWatchdog() {
      FanWatchdogMonitor monitor = new FanWatchdogMonitor();
      Assert.Equal(FanWatchdogAction.Wait, monitor.Observe(false, Snap(1), 0));
      Assert.Equal(FanWatchdogAction.Exit, monitor.Observe(false,
        Snap(2, "", 2, FanHandoverMainFlags.NothingControlled), 1000));
    }

    [Fact]
    public void AMovingHeartbeatIsLeftAlone() {
      FanWatchdogMonitor monitor = new FanWatchdogMonitor();
      for (int i = 0; i < 600; i++)
        Assert.Equal(FanWatchdogAction.Wait, monitor.Observe(false, Snap(i), i * 1000L));
    }

    [Fact]
    public void AHeartbeatStillForTenSecondsIsAHang() {
      FanWatchdogMonitor monitor = new FanWatchdogMonitor();
      Assert.Equal(FanWatchdogAction.Wait, monitor.Observe(false, Snap(7), 100000));
      Assert.Equal(FanWatchdogAction.Wait, monitor.Observe(false, Snap(7), 109999));
      Assert.Equal(FanWatchdogAction.RestoreForHang, monitor.Observe(false, Snap(7), 110000));
      Assert.Equal(10000, monitor.StalledMilliseconds);
    }

    [Fact]
    public void ASlowUpdateIntervalWaitsLonger() {
      Assert.Equal(10000, FanWatchdogMonitor.HangThreshold(1000));
      Assert.Equal(15000, FanWatchdogMonitor.HangThreshold(5000));
      FanWatchdogMonitor monitor = new FanWatchdogMonitor();
      monitor.Observe(false, Snap(7, interval: 5000), 0);
      Assert.Equal(FanWatchdogAction.Wait, monitor.Observe(false, Snap(7, interval: 5000), 14000));
      Assert.Equal(FanWatchdogAction.RestoreForHang, monitor.Observe(false, Snap(7, interval: 5000), 15000));
    }

    [Fact]
    public void ABusyHardwareLockIsRetriedLater() {
      FanWatchdogMonitor monitor = new FanWatchdogMonitor();
      monitor.Observe(false, Snap(7), 0);
      Assert.Equal(FanWatchdogAction.RestoreForHang, monitor.Observe(false, Snap(7), 10000));
      monitor.HangRestoreFinished(false, 10000);
      Assert.Equal(FanWatchdogAction.Wait, monitor.Observe(false, Snap(7), 14999));
      Assert.Equal(FanWatchdogAction.RestoreForHang, monitor.Observe(false, Snap(7), 15000));
    }

    [Fact]
    public void AfterAHandBackItWaitsForTheHeartbeatToMove() {
      FanWatchdogMonitor monitor = new FanWatchdogMonitor();
      monitor.Observe(false, Snap(7), 0);
      Assert.Equal(FanWatchdogAction.RestoreForHang, monitor.Observe(false, Snap(7), 10000));
      monitor.HangRestoreFinished(true, 10000);
      Assert.True(monitor.RestoredForHang);
      Assert.Equal(FanWatchdogAction.Wait, monitor.Observe(false, Snap(7), 60000));
      // The application recovered, then hung again.
      Assert.Equal(FanWatchdogAction.Wait, monitor.Observe(false, Snap(8), 61000));
      Assert.False(monitor.RestoredForHang);
      Assert.Equal(FanWatchdogAction.RestoreForHang, monitor.Observe(false, Snap(8), 71000));
      // But dying after a hang still hands the fans back.
      monitor.HangRestoreFinished(true, 71000);
      Assert.Equal(FanWatchdogAction.RestoreAndExit, monitor.Observe(true, Snap(8), 72000));
    }

    [Fact]
    public void NoHangWithNothingListed() {
      FanWatchdogMonitor monitor = new FanWatchdogMonitor();
      monitor.Observe(false, Snap(7, "", 0), 0);
      Assert.Equal(FanWatchdogAction.Wait, monitor.Observe(false, Snap(7, "", 0), 60000));
    }

    [Fact]
    public void TheFileListIsUsedUntilTheSharedMemoryHasOne() {
      List<FanRestoreRecord> fromFile = FanRestoreList.Parse(OneFan);
      FanWatchdogMonitor monitor = new FanWatchdogMonitor(fromFile);
      // A fresh shared memory (version 0, empty) keeps the file's list.
      Assert.Equal(FanWatchdogAction.Wait, monitor.Observe(false, Snap(0, "", 0), 0));
      Assert.Single(monitor.Records);
      // Without any shared memory, the death is still handled.
      Assert.Equal(FanWatchdogAction.RestoreAndExit, new FanWatchdogMonitor(fromFile).Observe(true, null, 0));
      // A list the application wrote replaces it.
      monitor.Observe(false, Snap(1, "/nvidiagpu/0/control/0|Nvidia||\n", 1), 1000);
      Assert.Equal(FanRestoreKind.Nvidia, Assert.Single(monitor.Records).Kind);
    }
  }

  // ---- the watchdog loop ----------------------------------------------------------------

  public class FanWatchdogTests {

    private sealed class FakeEnvironment : IFanWatchdogEnvironment {
      public bool Exited;
      public FanHandoverSnapshot? Snapshot;
      public long Now;
      public bool BusBusy;
      public int Locks, Unlocks, Restores, Marks, Hurries;
      public int HangReports;
      public List<string> Logs = new List<string>();

      public bool WaitForExit(int milliseconds) {
        Now += milliseconds;
        return Exited;
      }

      public FanHandoverSnapshot? Read() { return Snapshot; }
      public long NowMilliseconds() { return Now; }

      public IDisposable? TryLockBuses(IReadOnlyList<FanRestoreRecord> records, int milliseconds) {
        if (BusBusy)
          return null;
        Locks++;
        return new Unlock(this);
      }

      private sealed class Unlock : IDisposable {
        private readonly FakeEnvironment owner;
        public Unlock(FakeEnvironment owner) { this.owner = owner; }
        public void Dispose() { owner.Unlocks++; }
      }

      public IReadOnlyList<(FanRestoreRecord Record, FanRestoreResult Result)> Restore(
        IReadOnlyList<FanRestoreRecord> records) {
        Restores++;
        return records.Select(r => (r, FanRestoreResult.Restored)).ToList();
      }

      public void ReportHangRestore(int count) { HangReports = count; }
      public void MarkRestored() { Marks++; }
      public void Log(bool warning, string message) { Logs.Add(message); }
      public void Hurry() { Hurries++; }
    }

    private static FanHandoverSnapshot Snap(long heartbeat, FanHandoverMainFlags flags = FanHandoverMainFlags.None) {
      return new FanHandoverSnapshot(heartbeat, 0, 1000, flags, 0, 1,
        "/lpc/it8689e/control/1|SuperIO|IT8689E|d0014102\n");
    }

    [Fact]
    public void AKilledApplicationsFansAreHandedBackOnce() {
      FakeEnvironment environment = new FakeEnvironment { Snapshot = Snap(1) };
      FanWatchdog watchdog = new FanWatchdog(environment);
      Assert.Equal(FanWatchdogAction.Wait, watchdog.Step(1000));
      environment.Exited = true;
      Assert.Equal(FanWatchdogAction.RestoreAndExit, watchdog.Run());
      Assert.Equal(1, environment.Restores);
      Assert.Equal(1, environment.Marks);
      Assert.Equal(1, environment.Hurries);
      Assert.Equal(environment.Locks, environment.Unlocks);
      Assert.Contains("handed them back", Assert.Single(environment.Logs));
    }

    [Fact]
    public void ACleanExitLeavesEverythingAlone() {
      FakeEnvironment environment = new FakeEnvironment { Snapshot = Snap(1, FanHandoverMainFlags.CleanExit), Exited = true };
      Assert.Equal(FanWatchdogAction.Exit, new FanWatchdog(environment).Run());
      Assert.Equal(0, environment.Restores);
      Assert.Empty(environment.Logs);
    }

    [Fact]
    public void AHangWhileTheApplicationHoldsTheBusIsNotTouched() {
      FakeEnvironment environment = new FakeEnvironment { Snapshot = Snap(1), BusBusy = true };
      FanWatchdog watchdog = new FanWatchdog(environment);
      for (int i = 0; i < 30; i++)
        Assert.NotEqual(FanWatchdogAction.Exit, watchdog.Step(1000));
      Assert.Equal(0, environment.Restores);
      Assert.Single(environment.Logs); // said once, not every attempt
      Assert.Contains("keeps trying", environment.Logs[0]);

      // The lock comes free: the fans are handed back, once.
      environment.BusBusy = false;
      for (int i = 0; i < 10; i++)
        watchdog.Step(1000);
      Assert.Equal(1, environment.Restores);
      Assert.Equal(1, environment.HangReports);
      Assert.Equal(environment.Locks, environment.Unlocks);
      Assert.True(watchdog.Monitor.RestoredForHang);
    }
  }

  // ---- finding and handing back fans --------------------------------------------------------------

  public class FanRestorerTests {

    [Fact]
    public void EachRecordGoesToItsHardware() {
      FakeRestorableHardware board = new FakeRestorableHardware();
      FanTestComputer computer = new FanTestComputer();
      computer.Sensors.Add(new SafetySensor("/lpc/it8689e/control/1", SensorType.Control, board,
        new SimulatedFan("a", 20, 30)));
      computer.Sensors.Add(new SafetySensor("/lpc/it8689e/control/2", SensorType.Control, board,
        new SimulatedFan("b", 20, 30)));
      FanRestoreRecord[] records = {
        new FanRestoreRecord("/lpc/it8689e/control/1", FanRestoreKind.SuperIO, "IT8689E", new byte[] { 1 }),
        new FanRestoreRecord("/lpc/it8689e/control/2", FanRestoreKind.SuperIO, "IT8689E", new byte[] { 1 }),
        new FanRestoreRecord("/lpc/it8689e/control/9", FanRestoreKind.SuperIO, "IT8689E", new byte[] { 1 }),
        new FanRestoreRecord("/usb/kraken/control/0", FanRestoreKind.Unknown, "", null)
      };

      var results = FanRestorer.Restore(computer, records, sensor => sensor.Identifier.ToString().EndsWith("1"));

      Assert.Equal(new[] { FanRestoreResult.Restored, FanRestoreResult.StateLoaded,
        FanRestoreResult.NotFound, FanRestoreResult.Unsupported }, results.Select(r => r.Result));
      Assert.Equal(new[] { ("/lpc/it8689e/control/1", true), ("/lpc/it8689e/control/2", false) }, board.Restores);
      Assert.False(FanRestorer.AllSafe(results));
      Assert.Contains("not found", FanRestorer.Describe(results));
    }
  }

  // ---- Super I/O registers handed from one process to another ---------------------------------------

  public class SuperIoHandoverTests {

    [Fact]
    public void AFreshIt8689eRestoresWhatTheDeadSessionSaved() {
      FakeIT87Controller controller = FakeIT87Controller.FromB760MDump();
      byte[] before = (byte[])controller.Registers.Clone();
      IT87XX session = IT8689ETests.Create(controller);
      Assert.Null(session.GetSavedDefault(1));
      session.SetControl(1, 0x66);   // the session takes fan 2 ...
      byte[]? state = session.GetSavedDefault(1);
      Assert.NotNull(state);         // ... and dies here.

      IT87XX watchdog = IT8689ETests.Create(controller);
      watchdog.SetControl(1, null);  // nothing saved: nothing happens
      Assert.NotEqual(before, controller.Registers);
      Assert.True(watchdog.IsSafeDefault(1, state!));
      Assert.True(watchdog.LoadSavedDefault(1, state!));
      watchdog.SetControl(1, null);
      Assert.Equal(before, controller.Registers);
    }

    [Fact]
    public void AnIt87StateIsOnlyLoadedWhenAutomaticOrFast() {
      IT87XX chip = IT8689ETests.Create(FakeIT87Controller.FromB760MDump());
      Assert.True(chip.IsSafeDefault(1, new byte[] { 0xD0, 1, 0x41, 2 }));   // automatic
      Assert.True(chip.IsSafeDefault(1, new byte[] { 0x50, 1, 0xC0, 2 }));   // manual, 75 %
      Assert.False(chip.IsSafeDefault(1, new byte[] { 0x50, 1, 0x20, 2 }));  // manual, 12 %
      Assert.False(chip.IsSafeDefault(1, new byte[] { 0xD0, 1, 0x41 }));     // wrong length
      Assert.False(chip.LoadSavedDefault(1, new byte[] { 0x50, 1, 0x20, 2 }));
    }

    [Fact]
    public void ForgettingKeepsTheFanAsItIs() {
      FakeIT87Controller controller = FakeIT87Controller.FromB760MDump();
      IT87XX chip = IT8689ETests.Create(controller);
      chip.SetControl(1, 0xFF);
      chip.ForgetSavedDefault(1);
      controller.DataWrites.Clear();
      chip.SetControl(1, null);
      Assert.Empty(controller.DataWrites);
    }

    private static NCT677X Nct6798d(FakeSuperIoChip fake) {
      return new NCT677X(Chip.NCT6798D, 0x2B, 0x0A40, new LPCPort(0x2E, 0x2F, new BusPortAccess(fake)));
    }

    [Fact]
    public void AFreshNct6798dRestoresWhatTheDeadSessionSaved() {
      FakeSuperIoChip fake = FakeSuperIoChip.Nuvoton(0x2E, 0xD4, 0x2B, 0x0A40);
      fake.SetMonitorRegister(0x80FE, 0x5C);
      fake.SetMonitorRegister(0x00FE, 0xA3);
      fake.SetMonitorRegister(0x102, 0x50); // SmartFan mode
      fake.SetMonitorRegister(0x109, 0x33);
      NCT677X session = Nct6798d(fake);
      session.SetControl(0, 0x80);
      byte[] state = session.GetSavedDefault(0)!;
      Assert.Equal(new byte[] { 0x50, 0x33 }, state);

      NCT677X watchdog = Nct6798d(fake);
      Assert.True(watchdog.LoadSavedDefault(0, state));
      watchdog.SetControl(0, null);
      Assert.Equal(0x50, fake.GetMonitorRegister(0x102));
      Assert.Equal(0x33, fake.GetMonitorRegister(0x109));

      // Manual at a low duty is not a state worth restoring.
      Assert.False(watchdog.IsSafeDefault(0, new byte[] { 0x00, 0x40 }));
      Assert.True(watchdog.IsSafeDefault(0, new byte[] { 0x00, 0xFF }));
    }
  }

  // ---- a curve that loses its sensor ----------------------------------------------------------------

  public class FanSourceLossTests {

    private DateTime now = new DateTime(2026, 11, 30, 20, 0, 0, DateTimeKind.Utc);

    private (FanCurveController Controller, SimulatedFan Fan, SafetySensor Temperature,
      List<FanSourceLostEventArgs> Lost, List<FanSourceLostEventArgs> Back) Rig(HardwareType type,
      FanTestComputer? computer = null) {
      SimulatedFan fan = new SimulatedFan("a", 22, 38);
      computer ??= new FanTestComputer();
      SafetySensor temperature = new SafetySensor("/sim/t/0", SensorType.Temperature, null) {
        Value = 50, Name = "Board"
      };
      SafetySensor control = new SafetySensor("/sim/c/a", SensorType.Control, new FakeRestorableHardware(type), fan) {
        Name = "Case fan"
      };
      computer.Sensors.Add(temperature);
      computer.Sensors.Add(control);
      FanCurveController controller = new FanCurveController(computer, new FanTestSettings()) { Clock = () => now };
      controller.SetCurve(control, new FanCurve("/sim/t/0",
        new[] { new FanCurvePoint(30, 25), new FanCurvePoint(80, 60) }, 0));
      List<FanSourceLostEventArgs> lost = new List<FanSourceLostEventArgs>();
      List<FanSourceLostEventArgs> back = new List<FanSourceLostEventArgs>();
      controller.SourceLost += (s, e) => lost.Add(e);
      controller.SourceRecovered += (s, e) => back.Add(e);
      return (controller, fan, temperature, lost, back);
    }

    private void Tick(FanCurveController controller, int seconds) {
      for (int i = 0; i < seconds; i++) {
        controller.Update();
        now = now.AddSeconds(1);
      }
    }

    [Fact]
    public void ACaseFanGoesToFullSpeedAfterFiveSecondsAndBack() {
      var (controller, fan, temperature, lost, back) = Rig(HardwareType.SuperIO);
      Tick(controller, 3);
      float normal = fan.SoftwareValue;
      Assert.True(normal < 60);

      temperature.Value = null;
      Tick(controller, 5);           // missing at 0..4 s
      Assert.Equal(normal, fan.SoftwareValue);
      Tick(controller, 1);           // 5 s
      Assert.Equal(100f, fan.SoftwareValue);
      Assert.Equal(ControlMode.Software, fan.ControlMode);
      FanSourceLostEventArgs notice = Assert.Single(lost);
      Assert.True(notice.FullSpeed);
      Assert.Equal("Board", notice.SourceName);
      Assert.Equal("Case fan", notice.FanName);

      // Something else lowering it is corrected; still told only once.
      fan.SetSoftware(30);
      Tick(controller, 3);
      Assert.Equal(100f, fan.SoftwareValue);
      Assert.Single(lost);

      temperature.Value = 50;
      Tick(controller, 1);
      Assert.True(fan.SoftwareValue < 100, "the curve takes over again");
      Assert.Single(back);
    }

    [Fact]
    public void NotANumberCountsAsMissing() {
      var (controller, fan, temperature, lost, _) = Rig(HardwareType.SuperIO);
      Tick(controller, 2);
      temperature.Value = float.NaN;
      Tick(controller, 6);
      Assert.Equal(100f, fan.SoftwareValue);
      Assert.Single(lost);
    }

    [Fact]
    public void AShortGapDoesNothing() {
      var (controller, fan, temperature, lost, _) = Rig(HardwareType.SuperIO);
      Tick(controller, 2);
      float normal = fan.SoftwareValue;
      temperature.Value = null;
      Tick(controller, 4);
      temperature.Value = 50;
      Tick(controller, 1);
      temperature.Value = null;
      Tick(controller, 4);
      Assert.Equal(normal, fan.SoftwareValue);
      Assert.Empty(lost);
    }

    [Fact]
    public void OneSlowUpdateIsNotALoss() {
      var (controller, fan, temperature, lost, _) = Rig(HardwareType.SuperIO);
      Tick(controller, 2);
      temperature.Value = null;
      controller.Update();           // one update ...
      now = now.AddSeconds(30);      // ... and the next one 30 s later: two updates, so a loss
      controller.Update();
      Assert.Single(lost);
      Assert.Equal(100f, fan.SoftwareValue);
    }

    [Fact]
    public void AGraphicsCardFanGoesBackToTheDriver() {
      var (controller, fan, temperature, lost, back) = Rig(HardwareType.GpuNvidia);
      Tick(controller, 2);
      temperature.Value = null;
      Tick(controller, 6);
      Assert.Equal(ControlMode.Default, fan.ControlMode);
      Assert.False(Assert.Single(lost).FullSpeed);
      temperature.Value = 50;
      Tick(controller, 1);
      Assert.Equal(ControlMode.Software, fan.ControlMode);
      Assert.Single(back);
    }

    [Fact]
    public void ASensorThatDisappearsCountsAsMissing() {
      FanTestComputer computer = new FanTestComputer();
      var (controller, fan, temperature, lost, _) = Rig(HardwareType.SuperIO, computer);
      Tick(controller, 2);
      computer.Sensors.Remove(temperature);
      Tick(controller, 6);
      Assert.Equal(100f, fan.SoftwareValue);
      Assert.Single(lost);
    }

    [Fact]
    public void ReleaseHandsAFanAtFullSpeedBack() {
      var (controller, fan, temperature, _, _) = Rig(HardwareType.SuperIO);
      Tick(controller, 2);
      temperature.Value = null;
      Tick(controller, 6);
      Assert.Equal(100f, fan.SoftwareValue);
      controller.Release();
      Assert.Equal(ControlMode.Default, fan.ControlMode);
    }
  }

  // ---- the application's side ---------------------------------------------------------------------

  public class FanSafetyHostTests {

    private long clock = 1000;
    private readonly FakeSink sink = new FakeSink();
    private readonly List<FakeWatchdogProcess> launched = new List<FakeWatchdogProcess>();

    private (FanSafetyHost Host, SimulatedFan Fan, FakeRestorableHardware Board) Rig(TempFolder folder) {
      FakeRestorableHardware board = new FakeRestorableHardware();
      SimulatedFan fan = new SimulatedFan("a", 20, 30);
      FanTestComputer computer = new FanTestComputer();
      computer.Sensors.Add(new SafetySensor("/lpc/it8689e/control/1", SensorType.Control, board, fan));
      computer.Sensors.Add(new SafetySensor("/lpc/it8689e/temperature/0", SensorType.Temperature, board));
      FanSafetyHost host = new FanSafetyHost(computer, folder.Path, token => {
        FakeWatchdogProcess process = new FakeWatchdogProcess();
        launched.Add(process);
        return process;
      }, token => sink, () => clock, new string('c', 32), 4321, "id:9");
      return (host, fan, board);
    }

    private void Tick(FanSafetyHost host, int seconds = 1) {
      for (int i = 0; i < seconds; i++) {
        host.BeforeFanUpdate();
        host.AfterFanUpdate(1000);
        clock += 1000;
      }
    }

    [Fact]
    public void NothingHappensUntilAFanIsControlled() {
      using TempFolder folder = new TempFolder();
      var (host, _, _) = Rig(folder);
      Tick(host, 30);
      Assert.Empty(host.Published);
      Assert.Equal(0, sink.ListWrites);
      Assert.Equal(0, sink.Heartbeat);
      Assert.Empty(launched);
      Assert.Null(FanHandoverFile.TryRead(folder.Path));
    }

    [Fact]
    public void AControlledFanIsListedWatchedAndWrittenDown() {
      using TempFolder folder = new TempFolder();
      var (host, fan, _) = Rig(folder);
      fan.SetSoftware(40);
      Tick(host);

      FanRestoreRecord record = Assert.Single(host.Published);
      Assert.Equal("/lpc/it8689e/control/1", record.SensorIdentifier);
      Assert.Equal(new byte[] { 0xD0, 1, 0x41, 2 }, record.State);
      Assert.Equal(record, Assert.Single(FanRestoreList.Parse(sink.List)));
      Assert.Equal(1, sink.Heartbeat);
      Assert.Single(launched);
      FanHandoverState? file = FanHandoverFile.TryRead(folder.Path);
      Assert.Equal(new string('c', 32), file!.Token);
      Assert.Equal(4321, file.ProcessId);
      Assert.Equal("id:9", file.Boot);
      Assert.Equal(record, Assert.Single(file.Records));

      // Steady: one list write, a heartbeat every update, one watchdog.
      Tick(host, 20);
      Assert.Equal(1, sink.ListWrites);
      Assert.Equal(21, sink.Heartbeat);
      Assert.Single(launched);
    }

    [Fact]
    public void AWatchdogThatEndsIsStartedAgainButNotForever() {
      using TempFolder folder = new TempFolder();
      var (host, fan, _) = Rig(folder);
      fan.SetSoftware(40);
      Tick(host);
      for (int i = 0; i < 5; i++) {
        launched[launched.Count - 1].HasExited = true;
        Tick(host);
      }
      Assert.Equal(FanSafetyHost.LaunchesPerWindow, launched.Count);
      clock += FanSafetyHost.LaunchWindowMilliseconds;
      Tick(host);
      Assert.Equal(FanSafetyHost.LaunchesPerWindow + 1, launched.Count);
    }

    [Fact]
    public void BackToAutomaticTellsTheWatchdogToGo() {
      using TempFolder folder = new TempFolder();
      var (host, fan, _) = Rig(folder);
      fan.SetSoftware(40);
      Tick(host);
      fan.SetDefault();
      Tick(host);
      Assert.Empty(host.Published);
      Assert.Equal("", sink.List);
      Assert.Equal(FanHandoverMainFlags.NothingControlled, sink.Flags);
      Assert.Null(FanHandoverFile.TryRead(folder.Path));

      // Controlled again: listed again, and a watchdog told to go does not
      // count against the restart limit.
      launched[0].HasExited = true;
      for (int i = 0; i < 4; i++) {
        fan.SetSoftware(50);
        Tick(host);
        launched[launched.Count - 1].HasExited = true;
        fan.SetDefault();
        Tick(host);
      }
      Assert.Equal(5, launched.Count);
    }

    [Fact]
    public void ACleanExitIsFlaggedAndTheFileGoes() {
      using TempFolder folder = new TempFolder();
      var (host, fan, _) = Rig(folder);
      fan.SetSoftware(40);
      Tick(host);
      fan.SetDefault();  // Computer.Close hands it back
      host.EndClean();
      Assert.Equal(FanHandoverMainFlags.CleanExit, sink.Flags);
      Assert.Null(FanHandoverFile.TryRead(folder.Path));
      long beat = sink.Heartbeat;
      Tick(host, 3);
      Assert.Equal(beat, sink.Heartbeat);
    }

    [Fact]
    public void AHandBackByTheWatchdogIsNoticedOnce() {
      using TempFolder folder = new TempFolder();
      var (host, fan, _) = Rig(folder);
      int raised = 0;
      host.WatchdogTookOver += delegate { raised++; };
      fan.SetSoftware(40);
      Tick(host, 3);
      Assert.Equal(0, raised);
      sink.HangRestores = 1;
      Tick(host, 3);
      Assert.Equal(1, raised);
      sink.HangRestores = 2;
      Tick(host);
      Assert.Equal(2, raised);
    }
  }

  // ---- the start after a crash -------------------------------------------------------------------

  public class FanSafetyStartupTests {

    private static readonly FanRestoreRecord Fan = new FanRestoreRecord("/lpc/it8689e/control/1",
      FanRestoreKind.SuperIO, "IT8689E", new byte[] { 0xD0, 1, 0x41, 2 });

    private static FanHandoverState State(bool restored = false, string boot = "id:3") {
      return new FanHandoverState(new string('d', 32), 99, boot, restored, new[] { Fan });
    }

    [Fact]
    public void ACleanLastSessionChangesNothing() {
      Assert.Same(FanStartupDecision.Nothing, FanSafetyStartup.Decide(false, State(), "id:3", false));
      Assert.Same(FanStartupDecision.Nothing, FanSafetyStartup.Decide(true, null, "id:3", false));
    }

    [Fact]
    public void FansLeftInTheSameWindowsStartAreHandedBackAndControlPauses() {
      FanStartupDecision decision = FanSafetyStartup.Decide(true, State(), "id:3", false);
      Assert.True(decision.FansWereControlled);
      Assert.True(decision.Hold);
      Assert.False(decision.Rebooted);
      Assert.Equal(Fan, Assert.Single(decision.ToRestore));
    }

    [Fact]
    public void AfterARestartTheFirmwareAlreadyResetThem() {
      FanStartupDecision decision = FanSafetyStartup.Decide(true, State(boot: "id:2"), "id:3", false);
      Assert.True(decision.Rebooted);
      Assert.Empty(decision.ToRestore);
      Assert.True(decision.Hold); // still nothing re-applied without asking
    }

    [Fact]
    public void FansTheWatchdogHandedBackAreNotTouchedAgain() {
      FanStartupDecision decision = FanSafetyStartup.Decide(true, State(restored: true), "id:3", false);
      Assert.True(decision.RestoredByWatchdog);
      Assert.Empty(decision.ToRestore);
      Assert.True(decision.Hold);
    }

    [Fact]
    public void TheUserCanChooseToApplySavedSettings() {
      FanStartupDecision decision = FanSafetyStartup.Decide(true, State(), "id:3", true);
      Assert.False(decision.Hold);
      Assert.Single(decision.ToRestore);
    }

    [Fact]
    public void RestoringLoadsOnlyTheStateOfAFanAlreadyDrivenAgain() {
      using TempFolder folder = new TempFolder();
      FanHandoverFile.Write(folder.Path, State());
      FakeRestorableHardware board = new FakeRestorableHardware();
      SimulatedFan automatic = new SimulatedFan("a", 20, 30);
      SimulatedFan driven = new SimulatedFan("b", 20, 30);
      driven.SetSoftware(40);
      FanTestComputer computer = new FanTestComputer();
      computer.Sensors.Add(new SafetySensor("/lpc/it8689e/control/1", SensorType.Control, board, automatic));
      computer.Sensors.Add(new SafetySensor("/lpc/it8689e/control/2", SensorType.Control, board, driven));
      FanRestoreRecord second = new FanRestoreRecord("/lpc/it8689e/control/2", FanRestoreKind.SuperIO,
        "IT8689E", new byte[] { 0xD0, 1, 0x41, 2 });
      FanStartupDecision decision = new FanStartupDecision(true, false, false, false, new[] { Fan, second });

      var results = FanSafetyStartup.RestoreAfterOpen(computer, decision, folder.Path);

      Assert.Equal(new[] { ("/lpc/it8689e/control/1", true), ("/lpc/it8689e/control/2", false) }, board.Restores);
      Assert.Equal(new[] { FanRestoreResult.Restored, FanRestoreResult.StateLoaded }, results.Select(r => r.Result));
      Assert.Null(FanHandoverFile.TryRead(folder.Path));
    }
  }

  // ---- the pause, which changes the fan control switch for the whole process ------------------------

  [Collection(SafeModeCollection.Name)]
  public class FanSafetyHoldTests : IDisposable {

    public FanSafetyHoldTests() {
      FanSafetyHold.Clear();
    }

    public void Dispose() {
      FanSafetyHold.Clear();
    }

    private static (Control Control, FanTestSettings Settings, List<ControlMode> Modes) Rig(FanTestSettings? settings = null) {
      settings ??= new FanTestSettings();
      FanTestSensor sensor = new FanTestSensor("/lpc/it8689e/control/1", SensorType.Control);
      Control control = new Control(sensor, settings, 0, 100, verified: true);
      List<ControlMode> modes = new List<ControlMode>();
      control.ControlModeChanged += c => modes.Add(c.ControlMode);
      return (control, settings, modes);
    }

    [Fact]
    public void APauseTurnsFanControlOffWithoutChangingTheSavedChoice() {
      FanTestSettings settings = new FanTestSettings();
      Assert.True(FanControlSettings.IsEnabled(settings));
      FanSafetyHold.Activate(FanSafetyHoldReason.UncleanExit);
      Assert.False(FanControlSettings.IsEnabled(settings));
      Assert.False(settings.Contains(FanControlSettings.EnabledKey));
      Assert.Equal(FanSafetyHoldReason.UncleanExit, FanSafetyHold.Reason);
    }

    [Fact]
    public void ASavedFixedSpeedWaitsDuringAStartPauseAndComesBack() {
      var (first, settings, _) = Rig();
      first.SetSoftware(40);  // an earlier session

      FanSafetyHold.Activate(FanSafetyHoldReason.UncleanExit);
      var (control, _, modes) = Rig(settings);
      Assert.Equal(ControlMode.Undefined, control.ControlMode);
      Assert.True(control.HeldSoftware);
      control.SetSoftware(70);  // refused while paused
      Assert.Equal(ControlMode.Undefined, control.ControlMode);

      FanSafetyHold.Clear();
      control.ResumeHeld();
      Assert.Equal(ControlMode.Software, control.ControlMode);
      Assert.Equal(40f, control.SoftwareValue);
      Assert.False(control.HeldSoftware);
      Assert.Equal(new[] { ControlMode.Software }, modes);
    }

    [Fact]
    public void AHangPauseShowsAutomaticButKeepsTheSavedFixedSpeed() {
      var (control, settings, modes) = Rig();
      control.SetSoftware(40);
      modes.Clear();
      FanTestComputer computer = new FanTestComputer();
      computer.Sensors.Add(new FanTestSensor("/lpc/it8689e/control/1", SensorType.Control, control));
      FanCurveController curves = new FanCurveController(computer, settings);

      FanSafetyHold.PauseAfterWatchdog(computer, curves);
      Assert.Equal(ControlMode.Default, control.ControlMode);
      Assert.Equal(new[] { ControlMode.Default }, modes);
      // Not saved: a later start still has the fixed speed.
      Assert.Equal(((int)ControlMode.Software).ToString(),
        settings.GetValue(new Identifier(control.Identifier, "mode").ToString(), ""));

      FanSafetyHold.Resume(computer);
      Assert.False(FanSafetyHold.IsActive);
      Assert.Equal(ControlMode.Software, control.ControlMode);
      Assert.Equal(40f, control.SoftwareValue);
    }

    [Fact]
    public void ChoosingAutomaticDuringAPauseIsKept() {
      var (control, _, _) = Rig();
      control.SetSoftware(40);
      FanTestComputer computer = new FanTestComputer();
      computer.Sensors.Add(new FanTestSensor("/lpc/it8689e/control/1", SensorType.Control, control));
      FanSafetyHold.Activate(FanSafetyHoldReason.WatchdogTookOver);
      control.HoldForSafety();
      control.SetDefault();
      FanSafetyHold.Resume(computer);
      Assert.Equal(ControlMode.Default, control.ControlMode);
    }

    [Fact]
    public void AStartAfterACrashPausesUnlessTheUserChoseOtherwise() {
      using TempFolder folder = new TempFolder();
      FanHandoverFile.Write(folder.Path, new FanHandoverState(new string('e', 32), 1, BootIdentity.Current(),
        false, new[] { new FanRestoreRecord("/nvidiagpu/0/control/0", FanRestoreKind.Nvidia, "", null) }));
      FanStartupDecision decision = FanSafetyStartup.Check(folder.Path, true, () => false);
      Assert.True(decision.Hold);
      Assert.Single(decision.ToRestore);
      Assert.True(FanSafetyHold.IsActive);
      Assert.NotNull(FanHandoverFile.TryRead(folder.Path)); // kept until handed back

      FanSafetyHold.Clear();
      decision = FanSafetyStartup.Check(folder.Path, true, () => true);
      Assert.False(decision.Hold);
      Assert.False(FanSafetyHold.IsActive);
    }

    [Fact]
    public void ALeftOverFileAfterACleanSessionIsRemoved() {
      using TempFolder folder = new TempFolder();
      FanHandoverFile.Write(folder.Path, new FanHandoverState(new string('e', 32), 1, "id:1", false,
        Array.Empty<FanRestoreRecord>()));
      Assert.Same(FanStartupDecision.Nothing, FanSafetyStartup.Check(folder.Path, false, () => false));
      Assert.Null(FanHandoverFile.TryRead(folder.Path));
      Assert.False(FanSafetyHold.IsActive);
    }
  }

  // ---- the test switches ----------------------------------------------------------------------

  public class FanSafetyDebugTests {

    [Fact]
    public void SwitchesAreOffUnlessGiven() {
      FanSafetyDebugOptions options = FanSafetyDebug.Parse(new[] { "--safe" }, _ => null);
      Assert.False(options.Any);
    }

    [Fact]
    public void TheCommandLineIsRead() {
      FanSafetyDebugOptions options = FanSafetyDebug.Parse(new[] {
        "--debug-freeze-sensor-thread-after", "30", "--debug-freeze-for", "45", "--debug-freeze-hold-bus",
        "--debug-lose-fan-sources-after", "20"
      }, _ => null);
      Assert.Equal(TimeSpan.FromSeconds(30), options.FreezeAfter);
      Assert.Equal(TimeSpan.FromSeconds(45), options.FreezeFor);
      Assert.True(options.FreezeHoldingBus);
      Assert.Equal(TimeSpan.FromSeconds(20), options.LoseSourcesAfter);
      Assert.Equal(TimeSpan.FromSeconds(20), options.LoseSourcesFor);
    }

    [Fact]
    public void EnvironmentVariablesWorkToo() {
      Dictionary<string, string> environment = new Dictionary<string, string> {
        ["OHM_DEBUG_FREEZE_SENSOR_THREAD_AFTER"] = "15",
        ["OHM_DEBUG_FREEZE_HOLD_BUS"] = "1"
      };
      FanSafetyDebugOptions options = FanSafetyDebug.Parse(Array.Empty<string>(),
        name => environment.TryGetValue(name, out string? value) ? value : null);
      Assert.Equal(TimeSpan.FromSeconds(15), options.FreezeAfter);
      Assert.Equal(TimeSpan.FromSeconds(60), options.FreezeFor);
      Assert.True(options.FreezeHoldingBus);
    }

    [Fact]
    public void NonsenseIsIgnored() {
      FanSafetyDebugOptions options = FanSafetyDebug.Parse(new[] {
        "--debug-freeze-sensor-thread-after", "-5", "--debug-lose-fan-sources-after", "soon"
      }, _ => null);
      Assert.False(options.Any);
    }
  }
}

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The real watchdog loop against a real process and real shared memory.
  /// The "application" is ping.exe, and the only fan is of a kind the
  /// watchdog cannot hand back, so no hardware is opened.
  /// </summary>
  public class FanWatchdogProcessTests {

    private const string Cooler = "/usb/kraken/control/0|Unknown||\n";

    private static System.Diagnostics.Process StartApplication() {
      System.Diagnostics.ProcessStartInfo start = new System.Diagnostics.ProcessStartInfo(
        System.IO.Path.Combine(Environment.SystemDirectory, "PING.EXE"), "-n 120 127.0.0.1") {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true
      };
      return System.Diagnostics.Process.Start(start)!;
    }

    private static System.Threading.Thread Watch(int pid, string token, string folder) {
      System.Threading.Thread thread = new System.Threading.Thread(
        () => FanWatchdog.Run(pid, token, folder, false)) { IsBackground = true };
      thread.Start();
      return thread;
    }

    private static (FanHandoverChannel Channel, string Token) Channel(string folder) {
      string token = FanHandoverChannel.NewToken();
      FanHandoverChannel channel = FanHandoverChannel.Create(token);
      channel.WriteList(Cooler);
      channel.WriteHeartbeat(1, FanSafetyClock.NowMilliseconds(), 1000);
      FanHandoverFile.Write(folder, new FanHandoverState(token, 1, "id:1", false, FanRestoreList.Parse(Cooler)));
      return (channel, token);
    }

    [Fact]
    public void AKilledApplicationIsNoticedAndRecorded() {
      using TempFolder folder = new TempFolder();
      var (channel, token) = Channel(folder.Path);
      using (channel)
      using (System.Diagnostics.Process application = StartApplication()) {
        System.Threading.Thread watchdog = Watch(application.Id, token, folder.Path);
        System.Threading.Thread.Sleep(1500);
        Assert.True(watchdog.IsAlive);
        Assert.Equal(Environment.ProcessId, channel.WatchdogProcessId);
        application.Kill();
        Assert.True(watchdog.Join(10000));
        Assert.True(FanHandoverFile.TryRead(folder.Path)!.Restored);
      }
    }

    [Fact]
    public void ACleanExitEndsTheWatchdogQuietly() {
      using TempFolder folder = new TempFolder();
      var (channel, token) = Channel(folder.Path);
      using (channel)
      using (System.Diagnostics.Process application = StartApplication()) {
        System.Threading.Thread watchdog = Watch(application.Id, token, folder.Path);
        System.Threading.Thread.Sleep(500);
        channel.SetMainFlags(FanHandoverMainFlags.CleanExit);
        Assert.True(watchdog.Join(10000));
        Assert.False(FanHandoverFile.TryRead(folder.Path)!.Restored);
        application.Kill();
      }
    }

    [Fact]
    public void AnApplicationThatStopsRespondingIsNoticed() {
      using TempFolder folder = new TempFolder();
      var (channel, token) = Channel(folder.Path);
      using (channel)
      using (System.Diagnostics.Process application = StartApplication()) {
        System.Threading.Thread watchdog = Watch(application.Id, token, folder.Path);
        // The heartbeat never moves.
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        while (channel.HangRestores == 0 && clock.ElapsedMilliseconds < 20000)
          System.Threading.Thread.Sleep(200);
        Assert.Equal(1, channel.HangRestores);
        Assert.InRange(clock.ElapsedMilliseconds, 9000, 20000);
        Assert.True(watchdog.IsAlive);
        channel.SetMainFlags(FanHandoverMainFlags.CleanExit);
        Assert.True(watchdog.Join(10000));
        application.Kill();
      }
    }

    [Fact]
    public void NothingToWatchEndsAtOnce() {
      using TempFolder folder = new TempFolder();
      Assert.Equal(0, FanWatchdog.Run(Environment.ProcessId, FanHandoverChannel.NewToken(), folder.Path, false));
      Assert.Equal(2, FanWatchdog.Main(new[] { FanWatchdog.CommandLineFlag, "x", "y" }));
    }
  }
}
