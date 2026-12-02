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
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.Collections;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Recording;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The fan control master switch, power limit decoding, in-place updates
  /// and recordings.
  /// </summary>
  public class TuningAndRecordingTests {

    // ---- fan control master switch ---------------------------------------------

    private static Control CreateControl(ISettings settings, List<float> applied) {
      Control control = new Control(new FanTestSensor("/test/control/0", SensorType.Control),
        settings, 0, 100, verified: true);
      control.ControlModeChanged += c => {
        if (c.ControlMode == ControlMode.Software)
          applied.Add(c.SoftwareValue);
      };
      control.SoftwareControlValueChanged += c => {
        if (c.ControlMode == ControlMode.Software)
          applied.Add(c.SoftwareValue);
      };
      return control;
    }

    [Fact]
    public void FanControlIsOnByDefault() {
      Assert.True(FanControlSettings.IsEnabled(new FanTestSettings()));
    }

    [Fact]
    public void SwitchedOffControlIgnoresWrites() {
      FanTestSettings settings = new FanTestSettings();
      settings.SetValue(FanControlSettings.EnabledKey, "false");
      List<float> applied = new List<float>();
      Control control = CreateControl(settings, applied);
      control.SetSoftware(40);
      Assert.Empty(applied);
      Assert.NotEqual(ControlMode.Software, control.ControlMode);
    }

    [Fact]
    public void SavedFixedSpeedIsNotReappliedWhileSwitchedOff() {
      FanTestSettings settings = new FanTestSettings();
      Control first = CreateControl(settings, new List<float>());
      first.SetSoftware(35);
      Assert.Equal(ControlMode.Software, first.ControlMode);

      settings.SetValue(FanControlSettings.EnabledKey, "false");
      Control reopened = CreateControl(settings, new List<float>());
      Assert.Equal(ControlMode.Undefined, reopened.ControlMode);

      // Kept for when it is switched back on.
      settings.SetValue(FanControlSettings.EnabledKey, "true");
      Assert.Equal(ControlMode.Software, CreateControl(settings, new List<float>()).ControlMode);
    }

    [Fact]
    public void SwitchingOffHandsCurveDrivenFansBack() {
      FanTestSettings settings = new FanTestSettings();
      List<float> applied = new List<float>();
      Control control = CreateControl(settings, applied);
      FanTestSensor fan = new FanTestSensor("/test/control/0", SensorType.Control, control);
      FanTestSensor temperature = new FanTestSensor("/test/temperature/0", SensorType.Temperature) {
        Value = 60
      };
      FanTestComputer computer = new FanTestComputer();
      computer.Sensors.Add(fan);
      computer.Sensors.Add(temperature);
      FanCurveController curves = new FanCurveController(computer, settings);
      curves.SetCurve(fan, new FanCurve("/test/temperature/0", new[] {
        new FanCurvePoint(30, 20), new FanCurvePoint(80, 100) }));

      curves.Update();
      Assert.Equal(ControlMode.Software, control.ControlMode);

      settings.SetValue(FanControlSettings.EnabledKey, "false");
      int before = applied.Count;
      curves.Update();
      curves.Update();
      Assert.Equal(ControlMode.Default, control.ControlMode);
      Assert.Equal(before, applied.Count);
      // The curve itself is kept.
      Assert.True(curves.HasCurve(fan));
    }

    [Fact]
    public void ComputerSwitchPersists() {
      FanTestSettings settings = new FanTestSettings();
      Computer computer = new Computer(settings);
      computer.FanControlEnabled = false;
      Assert.False(computer.FanControlEnabled);
      Assert.Equal("false", settings.GetValue(FanControlSettings.EnabledKey, ""));
      computer.FanControlEnabled = true;
      Assert.True(FanControlSettings.IsEnabled(settings));
    }

    // ---- processor details ------------------------------------------------------

    [Fact]
    public void DecodesPackagePowerLimitFromRealRegisters() {
      // Read from an i7-14700KF on a Gigabyte B760M board (BIOS F9).
      CpuPowerLimits limits = new CpuPowerLimits();
      CpuPowerLimits.DecodePackageLimit(limits, 0x000A0E03, 0x00DD84B0, 0x00438708);
      Assert.Equal(150f, limits.Pl1Watts);
      Assert.True(limits.Pl1Enabled);
      Assert.Equal(28.0, limits.Pl1TimeWindowSeconds!.Value, 3);
      Assert.Equal(225f, limits.Pl2Watts);
      Assert.True(limits.Pl2Enabled);
      Assert.False(limits.Locked);
      Assert.Contains("PL1 150 W", limits.Describe());
    }

    [Theory]
    [InlineData(new byte[] { 0x2F, 0x01, 0x00, 0x00 }, 0x12Fu)]
    [InlineData(new byte[] { 0, 0, 0, 0, 0x2F, 0x01, 0x00, 0x00 }, 0x12Fu)]
    [InlineData(new byte[] { 0x29, 0x01, 0, 0, 0, 0, 0, 0 }, 0x129u)]
    public void DecodesMicrocodeRevision(byte[] value, uint expected) {
      Assert.Equal(expected, Microcode.Decode(value));
      Assert.Equal("0x12F", Microcode.Format(0x12F));
    }

    [Fact]
    public void EmptyMicrocodeIsUnknown() {
      Assert.Null(Microcode.Decode(new byte[8]));
      Assert.Null(Microcode.Decode(new byte[2]));
    }

    // ---- in-place updates -------------------------------------------------------

    private const string ExeUrl = "https://github.com/babuskaruska/openhardwaremonitor-2026/releases/download/v9.0.0/OpenHardwareMonitor.exe";
    private const string SumsUrl = "https://github.com/babuskaruska/openhardwaremonitor-2026/releases/download/v9.0.0/SHA256SUMS.txt";
    private const string SigUrl = SumsUrl + ".sig";

    private static string ReleaseJson(long size, string exeUrl = ExeUrl) {
      return "{\"tag_name\":\"v9.0.0\",\"assets\":[" +
        "{\"name\":\"OpenHardwareMonitor-win-x64.zip\",\"size\":10,\"browser_download_url\":\"" +
          "https://github.com/babuskaruska/openhardwaremonitor-2026/releases/download/v9.0.0/OpenHardwareMonitor-win-x64.zip\"}," +
        "{\"name\":\"OpenHardwareMonitor.exe\",\"size\":" + size + ",\"browser_download_url\":\"" + exeUrl + "\"}," +
        "{\"name\":\"SHA256SUMS.txt\",\"size\":200,\"browser_download_url\":\"" + SumsUrl + "\"}," +
        "{\"name\":\"SHA256SUMS.txt.sig\",\"size\":100,\"browser_download_url\":\"" + SigUrl + "\"}]}";
    }

    private sealed class FakeHandler : HttpMessageHandler {
      private readonly Dictionary<string, byte[]> responses;
      private readonly int chunkSize;
      public FakeHandler(Dictionary<string, byte[]> responses, int chunkSize = 0) {
        this.responses = responses;
        this.chunkSize = chunkSize;
      }
      public List<string> Requested { get; } = new List<string>();
      protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
        CancellationToken cancellationToken) {
        string url = request.RequestUri!.AbsoluteUri;
        Requested.Add(url);
        Assert.Contains("OpenHardwareMonitor/", request.Headers.UserAgent.ToString());
        HttpResponseMessage response = responses.TryGetValue(url, out byte[]? body)
          ? new HttpResponseMessage(HttpStatusCode.OK) {
              Content = chunkSize > 0
                ? new StreamContent(new TrickleStream(body, chunkSize))
                : new ByteArrayContent(body)
            }
          : new HttpResponseMessage(HttpStatusCode.NotFound);
        response.RequestMessage = request;
        return Task.FromResult(response);
      }
    }

    /// <summary>Returns at most a few kilobytes per read, like a network stream.</summary>
    private sealed class TrickleStream : MemoryStream {
      private readonly int chunk;
      public TrickleStream(byte[] data, int chunk) : base(data, false) {
        this.chunk = chunk;
      }
      public override int Read(byte[] buffer, int offset, int count) {
        return base.Read(buffer, offset, Math.Min(count, chunk));
      }
      public override ValueTask<int> ReadAsync(Memory<byte> buffer,
        CancellationToken cancellationToken = default) {
        return base.ReadAsync(buffer.Slice(0, Math.Min(buffer.Length, chunk)), cancellationToken);
      }
      public override Task<int> ReadAsync(byte[] buffer, int offset, int count,
        CancellationToken cancellationToken) {
        return base.ReadAsync(buffer, offset, Math.Min(count, chunk), cancellationToken);
      }
    }

    private static string Hash(byte[] data) {
      return Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    }

    private static string TempFolder() {
      string folder = Path.Combine(Path.GetTempPath(), "ohm-update-test-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(folder);
      return folder;
    }

    private static ReleaseInfo Release() {
      Assert.True(SemanticVersion.TryParse("v9.0.0", out SemanticVersion? version));
      return new ReleaseInfo("v9.0.0", version!, "v9.0.0",
        "https://github.com/babuskaruska/openhardwaremonitor-2026/releases/tag/v9.0.0");
    }

    /// <summary>
    /// A network stream hands over a few kilobytes per read. Progress must
    /// still be reported at most once per percent: 0.13 reported every read,
    /// thousands of times, and its window froze while it caught up.
    /// </summary>
    [Fact]
    public async Task ReportsProgressAtMostOncePerPercent() {
      byte[] exe = new byte[4 * 1024 * 1024];
      new Random(7).NextBytes(exe);
      FakeHandler handler = new FakeHandler(new Dictionary<string, byte[]> {
        ["https://api.github.com/repos/babuskaruska/openhardwaremonitor-2026/releases/tags/v9.0.0"] =
          Encoding.UTF8.GetBytes(ReleaseJson(exe.Length)),
        [SumsUrl] = Encoding.UTF8.GetBytes(Hash(exe) + "  OpenHardwareMonitor.exe\n"),
        [SigUrl] = TestSigningKey.First.SignText(Encoding.UTF8.GetBytes(Hash(exe) + "  OpenHardwareMonitor.exe\n")),
        [ExeUrl] = exe
      }, chunkSize: 4096);
      string folder = TempFolder();
      try {
        string current = Path.Combine(folder, "OpenHardwareMonitor.exe");
        File.WriteAllText(current, "old executable");
        List<double> progress = new List<double>();
        await new UpdateInstaller("1.0.0", handler, TestSigningKey.Keys).DownloadAsync(Release(), current,
          new SynchronousProgress(progress), CancellationToken.None);
        Assert.InRange(progress.Count, 2, 101);
        Assert.Equal(1.0, progress.Last(), 3);
      } finally {
        Directory.Delete(folder, true);
      }
    }

    [Fact]
    public async Task DownloadsAndVerifiesTheExecutable() {
      byte[] exe = Encoding.ASCII.GetBytes("new executable");
      string sums = "﻿" + new string('a', 64) + "  OpenHardwareMonitor-win-x64.zip\n" +
        Hash(exe) + "  OpenHardwareMonitor.exe\n";
      FakeHandler handler = new FakeHandler(new Dictionary<string, byte[]> {
        ["https://api.github.com/repos/babuskaruska/openhardwaremonitor-2026/releases/tags/v9.0.0"] =
          Encoding.UTF8.GetBytes(ReleaseJson(exe.Length)),
        [SumsUrl] = Encoding.UTF8.GetBytes(sums),
        [SigUrl] = TestSigningKey.First.SignText(Encoding.UTF8.GetBytes(sums)),
        [ExeUrl] = exe
      });
      string folder = TempFolder();
      try {
        string current = Path.Combine(folder, "OpenHardwareMonitor.exe");
        File.WriteAllText(current, "old executable");
        List<double> progress = new List<double>();
        string downloaded = await new UpdateInstaller("1.0.0", handler, TestSigningKey.Keys).DownloadAsync(Release(),
          current, new SynchronousProgress(progress), CancellationToken.None);
        Assert.Equal(exe, File.ReadAllBytes(downloaded));
        Assert.Equal(1.0, progress.Last(), 3);

        UpdateInstaller.Replace(downloaded, current);
        Assert.Equal("new executable", File.ReadAllText(current));
        Assert.Equal("old executable", File.ReadAllText(current + ".old"));
        UpdateInstaller.CleanUp(current);
        Assert.True(File.Exists(current + ".old"), "kept until the new version confirms");
        UpdateInstaller.ConfirmUpdate(current);
        Assert.False(File.Exists(current + ".old"));
      } finally {
        Directory.Delete(folder, true);
      }
    }

    [Fact]
    public async Task RejectsADownloadThatDoesNotMatchItsChecksum() {
      byte[] exe = Encoding.ASCII.GetBytes("tampered");
      FakeHandler handler = new FakeHandler(new Dictionary<string, byte[]> {
        ["https://api.github.com/repos/babuskaruska/openhardwaremonitor-2026/releases/tags/v9.0.0"] =
          Encoding.UTF8.GetBytes(ReleaseJson(exe.Length)),
        [SumsUrl] = Encoding.UTF8.GetBytes(new string('b', 64) + "  OpenHardwareMonitor.exe\n"),
        [SigUrl] = TestSigningKey.First.SignText(Encoding.UTF8.GetBytes(new string('b', 64) + "  OpenHardwareMonitor.exe\n")),
        [ExeUrl] = exe
      });
      string folder = TempFolder();
      try {
        string current = Path.Combine(folder, "OpenHardwareMonitor.exe");
        File.WriteAllText(current, "old");
        UpdateInstallException error = await Assert.ThrowsAsync<UpdateInstallException>(() =>
          new UpdateInstaller("1.0.0", handler, TestSigningKey.Keys).DownloadAsync(Release(), current, null,
            CancellationToken.None));
        Assert.Contains("checksum", error.Message);
        Assert.False(File.Exists(current + ".download"));
        Assert.Equal("old", File.ReadAllText(current));
      } finally {
        Directory.Delete(folder, true);
      }
    }

    [Fact]
    public void IgnoresAssetsFromOtherPlaces() {
      UpdateInstallException error = Assert.Throws<UpdateInstallException>(() =>
        UpdateInstaller.ParseAssets(Encoding.UTF8.GetBytes(ReleaseJson(10,
          "https://evil.example/OpenHardwareMonitor.exe"))));
      Assert.Contains("no OpenHardwareMonitor.exe", error.Message);
      Assert.False(UpdateInstaller.IsTrustedDownload("http://github.com/babuskaruska/openhardwaremonitor-2026/releases/download/v1/x"));
      Assert.False(UpdateInstaller.IsTrustedDownload("https://github.com/someone/else/releases/download/v1/x"));
      Assert.True(UpdateInstaller.IsTrustedDownload(ExeUrl));
    }

    [Fact]
    public void ReadsChecksumLines() {
      string hash = new string('c', 64);
      Assert.Equal(hash, UpdateInstaller.FindChecksum("x  y\r\n" + hash.ToUpperInvariant() +
        " *OpenHardwareMonitor.exe\r\n", "OpenHardwareMonitor.exe"));
      Assert.Null(UpdateInstaller.FindChecksum(hash + "  Other.exe", "OpenHardwareMonitor.exe"));
      Assert.Null(UpdateInstaller.FindChecksum("zz" + hash.Substring(2) + "  OpenHardwareMonitor.exe",
        "OpenHardwareMonitor.exe"));
    }

    private sealed class SynchronousProgress : IProgress<double> {
      private readonly List<double> values;
      public SynchronousProgress(List<double> values) {
        this.values = values;
      }
      public void Report(double value) {
        values.Add(value);
      }
    }

    // ---- recordings ---------------------------------------------------------------

    private sealed class RecHardware : IHardware {
      public RecHardware(string name, HardwareType type) {
        Name = name;
        HardwareType = type;
      }
      public List<ISensor> List { get; } = new List<ISensor>();
      public string Name { get; set; }
      public Identifier Identifier { get { return new Identifier(Name.Replace(' ', '-').ToLowerInvariant()); } }
      public HardwareType HardwareType { get; }
      public string GetReport() { return ""; }
      public void Update() { }
      public IHardware[] SubHardware { get { return new IHardware[0]; } }
      public IHardware Parent { get { return null!; } }
      public ISensor[] Sensors { get { return List.ToArray(); } }
#pragma warning disable CS0067
      public event SensorEventHandler? SensorAdded;
      public event SensorEventHandler? SensorRemoved;
#pragma warning restore CS0067
      public void Accept(IVisitor visitor) { visitor.VisitHardware(this); }
      public void Traverse(IVisitor visitor) {
        foreach (ISensor sensor in List)
          sensor.Accept(visitor);
      }
    }

    private sealed class RecSensor : ISensor {
      public RecSensor(RecHardware hardware, string name, SensorType type, int index) {
        Hardware = hardware;
        Name = name;
        SensorType = type;
        Identifier = new Identifier(hardware.Identifier, type.ToString().ToLowerInvariant(),
          index.ToString());
        hardware.List.Add(this);
      }
      public IHardware Hardware { get; }
      public SensorType SensorType { get; }
      public Identifier Identifier { get; }
      public string Name { get; set; }
      public int Index { get { return 0; } }
      public bool IsDefaultHidden { get { return false; } }
      public IReadOnlyArray<IParameter> Parameters { get { return null!; } }
      public float? Value { get; set; }
      public float? Min { get { return null; } }
      public float? Max { get { return null; } }
      public void ResetMin() { }
      public void ResetMax() { }
      public IEnumerable<SensorValue> Values { get { return new SensorValue[0]; } }
      public IControl Control { get { return null!; } }
      public void Accept(IVisitor visitor) { visitor.VisitSensor(this); }
      public void Traverse(IVisitor visitor) { }
    }

    private sealed class RecComputer : IComputer {
      public List<IHardware> List { get; } = new List<IHardware>();
      public IHardware[] Hardware { get { return List.ToArray(); } }
      public bool MainboardEnabled { get { return true; } }
      public bool CPUEnabled { get { return true; } }
      public bool RAMEnabled { get { return true; } }
      public bool GPUEnabled { get { return true; } }
      public bool FanControllerEnabled { get { return true; } }
      public bool HDDEnabled { get { return true; } }
      public string GetReport() { return ""; }
#pragma warning disable CS0067
      public event HardwareEventHandler? HardwareAdded;
      public event HardwareEventHandler? HardwareRemoved;
#pragma warning restore CS0067
      public void Accept(IVisitor visitor) { visitor.VisitComputer(this); }
      public void Traverse(IVisitor visitor) {
        foreach (IHardware hardware in List)
          hardware.Accept(visitor);
      }
    }

    private sealed class Walker : IVisitor {
      public void VisitComputer(IComputer computer) { computer.Traverse(this); }
      public void VisitHardware(IHardware hardware) { hardware.Traverse(this); }
      public void VisitSensor(ISensor sensor) { }
      public void VisitParameter(IParameter parameter) { }
    }

    [Fact]
    public void RecordsEverySensorAndReportsLoadPhases() {
      RecComputer computer = new RecComputer();
      RecHardware cpu = new RecHardware("Intel Core i7-14700KF", HardwareType.CPU);
      computer.List.Add(cpu);
      RecSensor load = new RecSensor(cpu, "CPU Total", SensorType.Load, 0);
      RecSensor package = new RecSensor(cpu, "CPU Package", SensorType.Temperature, 0);
      RecSensor core = new RecSensor(cpu, "P-Core #1", SensorType.Temperature, 1);
      RecSensor thermal = new RecSensor(cpu, "Thermal Throttling", SensorType.Limit, 0);

      DateTime now = new DateTime(2026, 11, 28, 18, 0, 0, DateTimeKind.Utc);
      SensorRecorder recorder = new SensorRecorder(computer, () => now);
      recorder.Start();
      float[] loads = { 2, 3, 100, 100, 100, 100, 5 };
      float[] temps = { 35, 36, 80, 92, 99, 100, 50 };
      for (int i = 0; i < loads.Length; i++) {
        load.Value = loads[i];
        package.Value = temps[i];
        core.Value = i == 1 ? (float?)null : temps[i] + 1;
        thermal.Value = temps[i] >= 100 ? 1 : 0;
        recorder.Tick();
        now = now.AddSeconds(1);
      }
      SensorRecording recording = recorder.Stop();
      Assert.False(recorder.IsRecording);
      Assert.Equal(7, recording.Times.Count);
      Assert.All(recording.Sensors, s => Assert.Equal(7, s.Values.Count));
      Assert.True(float.IsNaN(recording.Sensors.Single(s => s.Name == "P-Core #1").Values[1]));

      RecordingReport.Analysis analysis = RecordingReport.Analyze(recording);
      RecordedStats packageStats = analysis.Stats[recording.Sensors.Single(s => s.Name == "CPU Package")];
      Assert.Equal(100, packageStats.Max);
      Assert.Equal(5, packageStats.MaxIndex);
      Assert.Equal(4, packageStats.LoadCount);
      Assert.Equal((80 + 92 + 99 + 100) / 4.0, packageStats.LoadAverage, 3);
      RecordedStats limit = analysis.Stats[recording.Sensors.Single(s => s.SensorType == SensorType.Limit)];
      Assert.Equal(5, limit.FirstActive);
      Assert.Equal(1 / 7.0, limit.Average, 3);
      Assert.Equal(101, analysis.HottestCore.Max());

      string markdown = RecordingReport.ToMarkdown(analysis, "9.0.0", "Windows 11", "Deep");
      Assert.Contains("## Key results", markdown);
      Assert.Contains("Thermal Throttling", markdown);
      Assert.Contains("Hottest CPU core", markdown);
      Assert.Contains("Questions for the AI assistant", markdown);
      Assert.Contains("do not suggest raising core voltage", markdown);
      string csv = RecordingReport.ToCsv(recording);
      Assert.Equal(8, csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
      Assert.StartsWith("Time,", csv);
    }

    [Fact]
    public void LateSensorsArePaddedAndTheLimitStopsTheRecording() {
      RecComputer computer = new RecComputer();
      RecHardware gpu = new RecHardware("GPU", HardwareType.GpuNvidia);
      computer.List.Add(gpu);
      RecSensor first = new RecSensor(gpu, "GPU Core", SensorType.Load, 0) { Value = 1 };
      SensorRecorder recorder = new SensorRecorder(computer);
      recorder.Start();
      recorder.Tick();
      RecSensor late = new RecSensor(gpu, "GPU Power", SensorType.Power, 0) { Value = 50 };
      recorder.Tick();
      SensorRecording recording = recorder.Stop();
      RecordedSensor recordedLate = recording.Sensors.Single(s => s.Name == "GPU Power");
      Assert.True(float.IsNaN(recordedLate.Values[0]));
      Assert.Equal(50, recordedLate.Values[1]);
      Assert.NotNull(first);
      Assert.NotNull(late);

      recorder.Start();
      for (int i = 0; i <= SensorRecorder.MaxSamples; i++)
        recorder.Tick();
      Assert.False(recorder.IsRecording);
      Assert.True(recorder.ReachedLimit);
      Assert.True(recorder.Stop().Truncated);
    }
  }
}
