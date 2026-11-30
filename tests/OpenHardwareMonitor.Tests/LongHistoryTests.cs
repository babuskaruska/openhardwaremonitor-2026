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
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.History;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The long sensor history: the storage format (round trip, torn tails,
  /// CRC, tiers, retention, size limit), the allocation-free sampling path,
  /// statistics at a load band, comparisons, anomalies and upgrade safety.
  /// Temporary folders only.
  /// </summary>
  public sealed class LongHistoryTests : IDisposable {

    private readonly string root;

    public LongHistoryTests() {
      root = Path.Combine(Path.GetTempPath(), "ohm-history-tests-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(root);
    }

    public void Dispose() {
      try {
        Directory.Delete(root, true);
      } catch (IOException) {
      }
    }

    internal sealed class Settings : ISettings {
      private readonly Dictionary<string, string> values = new Dictionary<string, string>();
      public bool Contains(string name) { return values.ContainsKey(name); }
      public void SetValue(string name, string value) { values[name] = value; }
      public string GetValue(string name, string value) {
        return values.TryGetValue(name, out string? found) ? found : value;
      }
      public void Remove(string name) { values.Remove(name); }
    }

    private static readonly DateTime T0 = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);

    private static byte[] Block(Action<LongHistoryFormat.BlockBuilder> build, long baseSecond) {
      LongHistoryFormat.BlockBuilder b = new LongHistoryFormat.BlockBuilder();
      b.Begin(baseSecond);
      build(b);
      b.Finish();
      return b.Buffer.Take(b.Length).ToArray();
    }

    private static byte[] File(HistoryTier tier, params byte[][] blocks) {
      byte[] header = new byte[LongHistoryFormat.FileHeaderSize];
      LongHistoryFormat.WriteFileHeader(header, tier, 0);
      return header.Concat(blocks.SelectMany(b => b)).ToArray();
    }

    private static List<(int Series, HistoryPoint Point)> Decode(byte[] file, HistoryTier tier, out bool damaged) {
      List<(int, HistoryPoint)> list = new List<(int, HistoryPoint)>();
      LongHistoryFormat.ScanBlocks(file, payload =>
        LongHistoryFormat.DecodePayload(payload, tier, null, (s, p) => list.Add((s, p))), out damaged);
      return list;
    }

    // ---- format -----------------------------------------------------------------

    [Fact]
    public void RawBlockRoundTripsAtTheStoredPrecision() {
      long t = LongHistoryFormat.ToUnix(T0);
      byte[] block = Block(b => {
        b.BeginGroup(3, 1);
        b.AddRaw(t, 45.04f);
        b.AddRaw(t + 5, 45.66f);
        b.AddRaw(t + 10, float.NaN);
        b.AddRaw(t + 15, 1e30f);
        b.BeginGroup(7, 0);
        b.AddRaw(t + 2, 1234.4f);
      }, t);
      List<(int Series, HistoryPoint Point)> points = Decode(File(HistoryTier.Raw, block), HistoryTier.Raw, out bool damaged);
      Assert.False(damaged);
      Assert.Equal(4, points.Count);   // the NaN sample is a gap, not a point
      Assert.Equal(3, points[0].Series);
      Assert.Equal(45.0f, points[0].Point.Average, 3);
      Assert.Equal(45.7f, points[1].Point.Average, 3);
      Assert.Equal(T0.AddSeconds(5), points[1].Point.TimeUtc);
      Assert.Equal(1e30f, points[2].Point.Average);
      Assert.Equal(7, points[3].Series);
      Assert.Equal(1234f, points[3].Point.Average);
    }

    [Fact]
    public void SliceBlockRoundTripsMinimumAverageMaximumAndCount() {
      long t = LongHistoryFormat.ToUnix(T0);
      byte[] block = Block(b => {
        b.BeginGroup(1, 1);
        b.AddSlice(t, 40.2f, 42.5f, 47.9f, 60);
        b.AddSlice(t + 60, 41f, 41f, 41f, 12);
      }, t);
      var points = Decode(File(HistoryTier.Minute, block), HistoryTier.Minute, out _);
      Assert.Equal(2, points.Count);
      Assert.Equal(40.2f, points[0].Point.Minimum, 3);
      Assert.Equal(42.5f, points[0].Point.Average, 3);
      Assert.Equal(47.9f, points[0].Point.Maximum, 3);
      Assert.Equal(60, points[0].Point.Count);
      Assert.Equal(T0.AddMinutes(1), points[1].Point.TimeUtc);
    }

    [Fact]
    public void ATornTailIsIgnoredAndCutOffBeforeTheNextAppend() {
      long t = LongHistoryFormat.ToUnix(T0);
      byte[] first = Block(b => { b.BeginGroup(1, 1); b.AddRaw(t, 50f); }, t);
      byte[] second = Block(b => { b.BeginGroup(1, 1); b.AddRaw(t + 5, 51f); }, t);
      byte[] torn = second.Take(second.Length - 3).ToArray();
      byte[] file = File(HistoryTier.Raw, first, torn);
      var points = Decode(file, HistoryTier.Raw, out bool damaged);
      Assert.True(damaged);
      Assert.Single(points);
      Assert.Equal(LongHistoryFormat.FileHeaderSize + first.Length, LongHistoryFormat.ScanBlocks(file, null, out _));

      // The store cuts the tail off before appending, so the new block is reachable.
      LongHistoryStore store = new LongHistoryStore(root);
      string path = store.PathFor(HistoryTier.Raw, T0);
      System.IO.File.WriteAllBytes(path, file);
      byte[] third = Block(b => { b.BeginGroup(1, 1); b.AddRaw(t + 10, 52f); }, t);
      store.Append(HistoryTier.Raw, T0, third, third.Length);
      List<HistoryPoint> read = store.Read(1, HistoryTier.Raw, T0, T0.AddDays(1));
      Assert.Equal(new[] { 50f, 52f }, read.Select(p => p.Average).ToArray());
      Assert.Equal(1, store.DamagedFiles);
    }

    [Fact]
    public void ABlockWithABadCrcIsSkippedAndTheBlocksAfterItStillRead() {
      long t = LongHistoryFormat.ToUnix(T0);
      byte[] a = Block(b => { b.BeginGroup(1, 1); b.AddRaw(t, 50f); }, t);
      byte[] bad = Block(b => { b.BeginGroup(1, 1); b.AddRaw(t + 5, 99f); }, t);
      byte[] c = Block(b => { b.BeginGroup(1, 1); b.AddRaw(t + 10, 52f); }, t);
      bad[bad.Length - 1] ^= 0x55;   // one flipped byte in the payload
      var points = Decode(File(HistoryTier.Raw, a, bad, c), HistoryTier.Raw, out bool damaged);
      Assert.True(damaged);
      Assert.Equal(new[] { 50f, 52f }, points.Select(p => p.Point.Average).ToArray());
    }

    [Fact]
    public void AFileOfAnotherFormatIsSetAsideNotOverwritten() {
      LongHistoryStore store = new LongHistoryStore(root);
      string path = store.PathFor(HistoryTier.Minute, T0);
      System.IO.File.WriteAllText(path, "not a history file");
      long t = LongHistoryFormat.ToUnix(T0);
      byte[] block = Block(b => { b.BeginGroup(1, 1); b.AddSlice(t, 1, 2, 3, 4); }, t);
      store.Append(HistoryTier.Minute, T0, block, block.Length);
      Assert.Single(Directory.GetFiles(root, "*.unknown-*"));
      Assert.Single(store.Read(1, HistoryTier.Minute, T0, T0.AddDays(1)));
    }

    [Fact]
    public void PiecesOfTheSameSliceAreMerged() {
      List<HistoryPoint> points = new List<HistoryPoint> {
        new HistoryPoint(T0, 40, 45, 50, 10),
        new HistoryPoint(T0.AddMinutes(15), 30, 30, 30, 1),
        new HistoryPoint(T0, 35, 55, 60, 30)
      };
      LongHistoryFormat.SortAndMerge(points);
      Assert.Equal(2, points.Count);
      Assert.Equal(35, points[0].Minimum);
      Assert.Equal(60, points[0].Maximum);
      Assert.Equal(52.5f, points[0].Average, 3);
      Assert.Equal(40, points[0].Count);
    }

    [Fact]
    public void Crc32MatchesTheStandardCheckValue() {
      Assert.Equal(0xCBF43926u, LongHistoryFormat.Crc32(System.Text.Encoding.ASCII.GetBytes("123456789")));
    }

    // ---- recording ----------------------------------------------------------------

    private (LongHistoryService Service, FanTestSensor Temperature, FanTestSensor Load, Func<DateTime> Now, Action<TimeSpan> Advance)
      Recorder(int intervalSeconds = 1) {
      FanTestComputer computer = new FanTestComputer();
      FanTestSensor temperature = new FanTestSensor("/cpu/0/temperature/0", SensorType.Temperature) { Name = "CPU Package" };
      FanTestSensor load = new FanTestSensor("/cpu/0/load/0", SensorType.Load) { Name = "CPU Total" };
      computer.Sensors.Add(temperature);
      computer.Sensors.Add(load);
      Settings settings = new Settings();
      settings.SetValue(LongHistoryService.AddedSetting, "/cpu/0/temperature/0|/cpu/0/load/0");
      settings.SetValue(LongHistoryService.IntervalSetting, intervalSeconds.ToString());
      DateTime now = T0;
      LongHistoryService service = new LongHistoryService(computer, settings, root, () => now);
      service.Load(false);
      return (service, temperature, load, () => now, d => now += d);
    }

    [Fact]
    public void RecordingWritesRawMinuteAndQuarterTiers() {
      var r = Recorder();
      // 31 minutes at one reading a second: a sawtooth of 40..49 °C.
      for (int i = 0; i < 31 * 60; i++) {
        r.Temperature.Value = 40 + i % 10;
        r.Load.Value = 50;
        r.Service.Sample(r.Now());
        r.Advance(TimeSpan.FromSeconds(1));
        if (i % 60 == 59)
          r.Service.Flush();
      }
      r.Service.Close();

      HistorySeries raw = r.Service.Query("/cpu/0/temperature/0", T0, T0.AddHours(1), HistoryTier.Raw);
      Assert.Equal(31 * 60, raw.Points.Count);
      HistorySeries minutes = r.Service.Query("/cpu/0/temperature/0", T0, T0.AddHours(1), HistoryTier.Minute);
      Assert.Equal(31, minutes.Points.Count);
      Assert.All(minutes.Points, p => {
        Assert.Equal(40, p.Minimum);
        Assert.Equal(49, p.Maximum);
        Assert.Equal(44.5f, p.Average, 2);
        Assert.Equal(60, p.Count);
      });
      HistorySeries quarters = r.Service.Query("/cpu/0/temperature/0", T0, T0.AddHours(1), HistoryTier.Quarter);
      // Two finished quarters and the piece of the third written on close.
      Assert.Equal(3, quarters.Points.Count);
      Assert.Equal(900, quarters.Points[0].Count);
      Assert.Equal(60, quarters.Points[2].Count);
      Assert.Equal(44.5f, quarters.Points[1].Average, 2);
    }

    [Fact]
    public void ALongerIntervalAveragesTheReadingsBetweenSamples() {
      var r = Recorder(intervalSeconds: 5);
      for (int i = 0; i < 60; i++) {
        r.Temperature.Value = i % 2 == 0 ? 40 : 50;
        r.Load.Value = 10;
        r.Service.Sample(r.Now());
        r.Advance(TimeSpan.FromSeconds(1));
      }
      r.Service.Close();
      HistorySeries raw = r.Service.Query("/cpu/0/temperature/0", T0, T0.AddHours(1), HistoryTier.Raw);
      Assert.InRange(raw.Points.Count, 11, 13);
      Assert.All(raw.Points.Skip(1), p => Assert.InRange(p.Average, 43.9f, 46.1f));
    }

    [Fact]
    public void SamplingAllocatesNothing() {
      var r = Recorder();
      for (int i = 0; i < 200; i++) {
        r.Temperature.Value = 40 + i % 7;
        r.Load.Value = 30;
        r.Service.Sample(r.Now());
        r.Advance(TimeSpan.FromSeconds(1));
      }
      r.Service.Flush();
      long before = GC.GetAllocatedBytesForCurrentThread();
      for (int i = 0; i < 240; i++) {   // across minute boundaries too
        r.Temperature.Value = 40 + i % 7;
        r.Service.Sample(r.Now());
        r.Advance(TimeSpan.FromSeconds(1));
      }
      Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
      r.Service.Close();
    }

    [Fact]
    public void ARenamedSensorKeepsItsSeries() {
      var r = Recorder();
      r.Temperature.Value = 50;
      r.Load.Value = 1;
      r.Service.Sample(r.Now());
      r.Advance(TimeSpan.FromSeconds(2));
      r.Temperature.Name = "Processor";
      r.Service.Sample(r.Now());
      r.Service.Close();
      HistorySeriesInfo? info = r.Service.FindSeries("/cpu/0/temperature/0");
      Assert.NotNull(info);
      Assert.Equal("Processor", info!.Name);
      Assert.Equal(2, r.Service.Series.Count);

      // A new start reads the same series back by identifier.
      LongHistoryService again = new LongHistoryService(new FanTestComputer(), new Settings(), root, () => T0.AddMinutes(5));
      again.Load(false);
      Assert.Equal(info.Id, again.FindSeries("/cpu/0/temperature/0")!.Id);
    }

    [Fact]
    public void QuartersLostInACrashAreRebuiltFromMinutes() {
      var r = Recorder();
      for (int i = 0; i < 20 * 60; i++) {
        r.Temperature.Value = 60;
        r.Load.Value = 80;
        r.Service.Sample(r.Now());
        r.Advance(TimeSpan.FromSeconds(1));
        if (i % 60 == 59)
          r.Service.Flush();
      }
      // No Close: the process died. The first quarter was written, the second not.
      DateTime later = r.Now().AddMinutes(30);
      LongHistoryService restarted = new LongHistoryService(new FanTestComputer(), new Settings(), root, () => later);
      restarted.Load(false);
      HistorySeries quarters = restarted.Query("/cpu/0/temperature/0", T0, T0.AddHours(1), HistoryTier.Quarter);
      Assert.Equal(2, quarters.Points.Count);
      Assert.Equal(900, quarters.Points[0].Count);
      // Minutes 15 to 18 were flushed; minute 19 was still open when the process died.
      Assert.Equal(240, quarters.Points[1].Count);
    }

    // ---- retention and the size limit -------------------------------------------------

    private static IEnumerable<HistoryPoint> Flat(DateTime from, TimeSpan step, int count, float value) {
      for (int i = 0; i < count; i++)
        yield return new HistoryPoint(from + TimeSpan.FromTicks(step.Ticks * i), value, value, value, 1);
    }

    [Fact]
    public void RetentionDeletesWholeExpiredFilesPerTier() {
      DateTime now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
      LongHistoryService service = new LongHistoryService(new FanTestComputer(), new Settings(), root, () => now);
      service.Load(false);
      service.AppendPoints("/a", "A", "", SensorType.Temperature, "cpu", null, null, HistoryTier.Raw,
        Flat(now.AddDays(-3), TimeSpan.FromHours(1), 72, 40));
      service.AppendPoints("/a", "A", "", SensorType.Temperature, "cpu", null, null, HistoryTier.Minute,
        Flat(now.AddDays(-40), TimeSpan.FromHours(6), 160, 40));
      service.AppendPoints("/a", "A", "", SensorType.Temperature, "cpu", null, null, HistoryTier.Quarter,
        Flat(now.AddDays(-400), TimeSpan.FromDays(1), 400, 40));
      service.RetentionDays = 365;
      service.Store.Prune(now, 365, 0);
      List<LongHistoryStore.DataFile> files = service.Store.ListFiles();
      // Raw: only yesterday (ends within the last day) and today.
      Assert.All(files.Where(f => f.Tier == HistoryTier.Raw), f => Assert.True(f.End > now.AddDays(-1)));
      Assert.All(files.Where(f => f.Tier == HistoryTier.Minute), f => Assert.True(f.End > now.AddDays(-30)));
      Assert.All(files.Where(f => f.Tier == HistoryTier.Quarter), f => Assert.True(f.End > now.AddDays(-365)));
      Assert.Contains(files, f => f.Tier == HistoryTier.Quarter && f.Start < now.AddDays(-300));

      // A shorter retention takes the quarter hours with it.
      service.Store.Prune(now, 30, 0);
      Assert.All(service.Store.ListFiles(), f => Assert.True(f.End > now.AddDays(-30)));
    }

    [Fact]
    public void TheSizeLimitDeletesRawThenMinutesThenTheOldestQuarters() {
      DateTime now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
      LongHistoryService service = new LongHistoryService(new FanTestComputer(), new Settings(), root, () => now);
      service.Load(false);
      Random random = new Random(1);
      IEnumerable<HistoryPoint> Noisy(DateTime from, TimeSpan step, int count) {
        for (int i = 0; i < count; i++) {
          float v = 30 + (float)random.NextDouble() * 50;
          yield return new HistoryPoint(from + TimeSpan.FromTicks(step.Ticks * i), v - 3, v, v + 3, 60);
        }
      }
      service.AppendPoints("/a", "A", "", SensorType.Temperature, "cpu", null, null, HistoryTier.Raw,
        Noisy(now.AddHours(-30), TimeSpan.FromSeconds(10), 30 * 360));
      service.AppendPoints("/a", "A", "", SensorType.Temperature, "cpu", null, null, HistoryTier.Minute,
        Noisy(now.AddDays(-10), TimeSpan.FromMinutes(1), 10 * 1440));
      service.AppendPoints("/a", "A", "", SensorType.Temperature, "cpu", null, null, HistoryTier.Quarter,
        Noisy(now.AddDays(-200), TimeSpan.FromMinutes(15), 200 * 96));
      long total = service.Store.TotalBytes();
      List<LongHistoryStore.DataFile> before = service.Store.ListFiles();
      long quarterBytes = before.Where(f => f.Tier == HistoryTier.Quarter).Sum(f => f.Size);
      long newestRaw = before.Where(f => f.Tier == HistoryTier.Raw).OrderBy(f => f.Start).Last().Size;
      long newestMinute = before.Where(f => f.Tier == HistoryTier.Minute).OrderBy(f => f.Start).Last().Size;

      // Room for the quarter hours and one file of each finer tier: raw and minutes go first.
      service.Store.Prune(now, 365, quarterBytes + newestRaw + newestMinute);
      List<LongHistoryStore.DataFile> files = service.Store.ListFiles();
      Assert.Single(files, f => f.Tier == HistoryTier.Raw);
      Assert.Single(files, f => f.Tier == HistoryTier.Minute);
      Assert.Equal(quarterBytes, files.Where(f => f.Tier == HistoryTier.Quarter).Sum(f => f.Size));
      Assert.True(service.Store.TotalBytes() < total);

      // Smaller still: the oldest quarter months go, the newest stays.
      int quarterFiles = files.Count(f => f.Tier == HistoryTier.Quarter);
      service.Store.Prune(now, 365, quarterBytes / 2 + newestRaw + newestMinute);
      files = service.Store.ListFiles();
      Assert.True(files.Count(f => f.Tier == HistoryTier.Quarter) < quarterFiles);
      Assert.True(service.Store.TotalBytes() <= quarterBytes / 2 + newestRaw + newestMinute);
      DateTime newestQuarter = files.Where(f => f.Tier == HistoryTier.Quarter).Max(f => f.Start);
      Assert.Equal(new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), newestQuarter);
    }

    // ---- statistics, comparisons and anomalies -----------------------------------------

    /// <summary>Minute slices of a temperature and its load: a day of 6 h light load per day.</summary>
    private static void Day(List<HistoryPoint> temperature, List<HistoryPoint> load, DateTime day, float light,
      float idle, Random random) {
      for (int m = 0; m < 1440; m++) {
        DateTime t = day.AddMinutes(m);
        bool busy = m >= 600 && m < 960;
        float l = busy ? 20 : 2;
        float v = (busy ? light : idle) + (float)(random.NextDouble() - 0.5);
        temperature.Add(new HistoryPoint(t, v - 1, v, v + 1, 60));
        load.Add(new HistoryPoint(t, l, l, l, 60));
      }
    }

    private LongHistoryService Synthetic(DateTime now, int days, Func<int, float> lightAt, Func<int, float>? idleAt = null) {
      LongHistoryService service = new LongHistoryService(new FanTestComputer(), new Settings(), root, () => now);
      service.Load(false);
      Random random = new Random(7);
      List<HistoryPoint> temperature = new List<HistoryPoint>(), load = new List<HistoryPoint>();
      DateTime start = now.Date.AddDays(-days);
      for (int d = 0; d <= days; d++)
        Day(temperature, load, start.AddDays(d), lightAt(d), idleAt?.Invoke(d) ?? 35, random);
      temperature.RemoveAll(p => p.TimeUtc >= now);
      load.RemoveAll(p => p.TimeUtc >= now);
      service.AppendPoints("/gpu/0/load/0", "GPU Core", "GPU", SensorType.Load, "gpu", null, null, HistoryTier.Minute, load);
      service.AppendPoints("/gpu/0/temperature/0", "GPU Core", "GPU", SensorType.Temperature, "gpu", "/gpu/0/load/0", null,
        HistoryTier.Minute, temperature);
      return service;
    }

    [Fact]
    public void StatisticsAtALoadBandUseSteadyMinutesOnly() {
      DateTime now = new DateTime(2026, 11, 30, 23, 0, 0, DateTimeKind.Utc);
      LongHistoryService service = Synthetic(now, 6, d => 55);
      LoadBandStatistics? light = service.StatisticsAtLoad("/gpu/0/temperature/0", LoadBand.Light, now.AddDays(-5), now);
      Assert.NotNull(light);
      Assert.InRange(light!.Median, 54.5, 55.5);
      Assert.Equal(5, light.Days);
      Assert.InRange(light.Minutes, 5 * 359 - 5, 5 * 359 + 1);   // the first minute after each change is not steady
      Assert.InRange(light.Spread, 0.1, 0.6);
      LoadBandStatistics? idle = service.StatisticsAtLoad("/gpu/0/temperature/0", LoadBand.Idle, now.AddDays(-5), now);
      Assert.InRange(idle!.Median, 34.5, 35.5);
      Assert.Null(service.StatisticsAtLoad("/gpu/0/temperature/0", LoadBand.Heavy, now.AddDays(-5), now));
    }

    [Fact]
    public void ComparingWithAWeekAgoMatchesTheLoad() {
      DateTime now = new DateTime(2026, 11, 30, 23, 0, 0, DateTimeKind.Utc);
      LongHistoryService service = Synthetic(now, 12, d => d >= 10 ? 61 : 55);
      PastComparison week = service.CompareWithPast("/gpu/0/temperature/0", 7);
      Assert.True(week.HasResult);
      BandComparison light = week.Bands.Single(b => b.Band == LoadBand.Light);
      Assert.InRange(light.Change, 5.5, 6.5);
      Assert.NotEqual(HistoryConfidence.NotEnoughData, light.Confidence);
      Assert.InRange(week.Bands.Single(b => b.Band == LoadBand.Idle).Change, -0.5, 0.5);
      Assert.Equal(HistoryConfidence.NotEnoughData, week.Bands.Single(b => b.Band == LoadBand.Heavy).Confidence);

      // Nothing from a year ago: no result, and no made-up number.
      PastComparison year = service.CompareWithPast("/gpu/0/temperature/0", 365);
      Assert.False(year.HasResult);
      Assert.All(year.Bands, b => Assert.True(double.IsNaN(b.Change)));
    }

    [Fact]
    public void AnUnusuallyWarmDayIsAnAnomaly() {
      DateTime now = new DateTime(2026, 11, 30, 23, 0, 0, DateTimeKind.Utc);
      LongHistoryService service = Synthetic(now, 25, d => d == 25 ? 62 : 55);
      IReadOnlyList<TemperatureAnomaly> anomalies = service.FindAnomalies();
      TemperatureAnomaly a = Assert.Single(anomalies);
      Assert.Equal(LoadBand.Light, a.Band);
      Assert.InRange(a.Change, 6.5, 7.5);
      Assert.True(a.Score >= HistoryAnalysis.AnomalyScore);
      Assert.True(a.UsualDays >= 20);
      Assert.Contains("warmer than usual at light load", HistoryText.Anomaly(a, false));
    }

    [Fact]
    public void ASmallDriftOrAThinBaselineIsNoAnomaly() {
      DateTime now = new DateTime(2026, 11, 30, 23, 0, 0, DateTimeKind.Utc);
      Assert.Empty(Synthetic(now, 25, d => d == 25 ? 57.5f : 55).FindAnomalies());
      Dispose();
      Directory.CreateDirectory(root);
      // Three days of baseline is not enough to call anything unusual.
      Assert.Empty(Synthetic(now, 3, d => d == 3 ? 70 : 55).FindAnomalies());
    }

    [Fact]
    public void RobustStatisticsIgnoreOneOddReading() {
      List<double> values = new List<double> { 50, 50.5, 49.5, 50.2, 49.8, 50.1, 95 };
      double median = HistoryAnalysis.Median(values);
      Assert.InRange(median, 50, 50.2);
      List<double> sorted = values.OrderBy(v => v).ToList();
      Assert.InRange(HistoryAnalysis.ScaledMad(sorted, median), 0.1, 0.6);
    }

    // ---- upgrade safety -----------------------------------------------------------------

    [Fact]
    public void AMissingHistoryIsAnEmptyOne() {
      string data = Path.Combine(root, "fresh");
      LongHistoryService service = new LongHistoryService(new FanTestComputer(), new Settings(), data, () => T0);
      service.Load(false);
      Assert.Null(service.LoadProblem);
      Assert.Empty(service.Series);
      Assert.Empty(service.Query("/cpu/0/temperature/0", T0.AddDays(-30), T0).Points);
      Assert.Null(service.Query("/cpu/0/temperature/0", T0.AddDays(-30), T0).Info);
      Assert.Empty(service.FindAnomalies());
      Assert.False(service.CompareWithPast("/x", 7).HasResult);
      Assert.Null(service.StatisticsAtLoad("/x", LoadBand.Idle, T0.AddDays(-1), T0));
      Assert.Equal(0, service.Usage().Bytes);
      service.Close();
      Assert.False(Directory.Exists(Path.Combine(data, "history")) &&
        Directory.GetFiles(Path.Combine(data, "history"), "*.ohh").Length > 0);
    }

    [Fact]
    public void AnEmptyHistoryFolderOrADamagedListStartsOverSafely() {
      string folder = Path.Combine(root, LongHistoryService.FolderName);
      Directory.CreateDirectory(folder);
      LongHistoryService empty = new LongHistoryService(new FanTestComputer(), new Settings(), root, () => T0);
      empty.Load(false);
      Assert.Empty(empty.Series);

      // Data files whose list cannot be read are set aside, not mixed into a new list.
      empty.AppendPoints("/a", "A", "", SensorType.Temperature, "cpu", null, null, HistoryTier.Minute,
        Flat(T0, TimeSpan.FromMinutes(1), 10, 40));
      System.IO.File.WriteAllText(Path.Combine(folder, "series.json"), "{ damaged");
      System.IO.File.WriteAllText(Path.Combine(folder, "series.json.bak"), "{ damaged too");
      LongHistoryService again = new LongHistoryService(new FanTestComputer(), new Settings(), root, () => T0);
      again.Load(false);
      Assert.NotNull(again.LoadProblem);
      Assert.Empty(again.Series);
      Assert.Empty(again.Store.ListFiles());
      Assert.Single(Directory.GetDirectories(folder, "unreadable-*"));
    }

    [Fact]
    public void TheTierFollowsTheRange() {
      Assert.Equal(HistoryTier.Raw, LongHistoryService.ChooseTier(TimeSpan.FromHours(1)));
      Assert.Equal(HistoryTier.Minute, LongHistoryService.ChooseTier(TimeSpan.FromHours(24)));
      Assert.Equal(HistoryTier.Minute, LongHistoryService.ChooseTier(TimeSpan.FromDays(7)));
      Assert.Equal(HistoryTier.Quarter, LongHistoryService.ChooseTier(TimeSpan.FromDays(30)));
      Assert.Equal(HistoryTier.Quarter, LongHistoryService.ChooseTier(TimeSpan.FromDays(365)));
    }

    [Fact]
    public void DownsamplingForAChartKeepsTheBandAndMarksGaps() {
      List<HistoryPoint> points = new List<HistoryPoint>();
      for (int i = 0; i < 100; i++)
        points.Add(new HistoryPoint(T0.AddMinutes(15 * i), 40, 50, 60 + (i == 50 ? 30 : 0), 900));
      points.RemoveRange(60, 10);   // two and a half hours off
      LongHistoryService service = new LongHistoryService(new FanTestComputer(), new Settings(), root, () => T0.AddDays(2));
      service.Load(false);
      service.AppendPoints("/a", "A", "", SensorType.Temperature, "cpu", null, null, HistoryTier.Quarter, points);
      HistorySeries series = service.Query("/a", T0, T0.AddMinutes(1500), HistoryTier.Quarter);
      HistoryBucket[] buckets = new HistoryBucket[50];
      HistoryStatistics statistics = series.Downsample(T0, T0.AddMinutes(1500), buckets, 50);
      Assert.True(statistics.HasData);
      Assert.Equal(90, statistics.Maximum);
      Assert.Equal(40, statistics.Minimum);
      Assert.Equal(50, statistics.Average, 3);
      Assert.False(buckets[35].Continues);   // the first bucket after the gap
      Assert.True(buckets[10].Continues);
    }
  }
}
