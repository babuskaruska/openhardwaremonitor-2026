/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using OpenHardwareMonitor.Hardware;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>Regression tests for problems found by the 1.0 application audit.</summary>
  public class AuditAppTests {

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NoArguments();

    [Fact]
    public void DelegatesCanBeCreatedFromManyThreadsAtOnce() {
      // Parallel hardware detection runs several static constructors that
      // create P/Invoke delegates at the same time.
      ConcurrentBag<Exception> errors = new ConcurrentBag<Exception>();
      using (Barrier start = new Barrier(8)) {
        Thread[] threads = new Thread[8];
        for (int t = 0; t < threads.Length; t++) {
          int thread = t;
          threads[t] = new Thread(() => {
            start.SignalAndWait();
            for (int i = 0; i < 25; i++) {
              try {
                DllImportAttribute attribute = new DllImportAttribute("ohm-audit-missing.dll") {
                  CallingConvention = CallingConvention.Cdecl,
                  EntryPoint = "Entry" + thread + "_" + i
                };
                PInvokeDelegateFactory.CreateDelegate(attribute, out NoArguments created);
                Assert.NotNull(created);
              } catch (Exception ex) {
                errors.Add(ex);
              }
            }
          });
          threads[t].Start();
        }
        foreach (Thread t in threads)
          t.Join();
      }
      Assert.Empty(errors);
    }

    // ---- DLLs from System32 ---------------------------------------------------

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetModuleFileNameW(IntPtr module, System.Text.StringBuilder name, uint size);

    [Theory]
    [InlineData("wevtapi.dll")]
    [InlineData("d3dcompiler_47.dll")]
    [InlineData("dwmapi")]
    public void WindowsLibrariesResolveToSystem32(string name) {
      string system = Environment.SystemDirectory;
      string? path = SystemLibraries.SystemPath(name);
      Assert.NotNull(path);
      Assert.Equal(system, System.IO.Path.GetDirectoryName(path), ignoreCase: true);

      IntPtr handle = SystemLibraries.Resolve(name, typeof(SystemLibraries).Assembly, null);
      Assert.NotEqual(IntPtr.Zero, handle);
      System.Text.StringBuilder loaded = new System.Text.StringBuilder(1024);
      GetModuleFileNameW(handle, loaded, 1024);
      Assert.Equal(path, loaded.ToString(), ignoreCase: true);
    }

    [Theory]
    [InlineData(@"..\wevtapi.dll")]
    [InlineData(@"C:\Temp\wevtapi.dll")]
    [InlineData("ohm-audit-not-a-system-library.dll")]
    [InlineData("")]
    public void OtherNamesKeepTheNormalLookup(string name) {
      Assert.Null(SystemLibraries.SystemPath(name));
      Assert.Equal(IntPtr.Zero, SystemLibraries.Resolve(name, typeof(SystemLibraries).Assembly, null));
    }

    // ---- renamed sensors --------------------------------------------------------

    private static void RenameAll(SimHardware hardware) {
      foreach (ISensor s in hardware.Sensors)
        ((SimSensor)s).Name = "My " + s.Name.ToLowerInvariant();
    }

    [Fact]
    public void RenamingSensorsDoesNotBlindTheStressSafetyLimits() {
      // The stress test's temperature and power limits chose their sensors by
      // the displayed name; renamed, the package temperature was not watched.
      SimComputer computer = new SimComputer();
      SimHardware cpu = new SimHardware("Example CPU", HardwareType.CPU, "intelcpu", "0");
      cpu.Add("CPU Core #1", SensorType.Temperature).Value = 50;
      cpu.Add("CPU Package", SensorType.Temperature).Value = 91;
      cpu.Add("CPU Package", SensorType.Power).Value = 150;
      cpu.Add("CPU Power Limit PL1", SensorType.Power).Value = 125;
      SimHardware gpu = new SimHardware("Example GeForce", HardwareType.GpuNvidia, "gpu-nvidia", "0");
      gpu.Add("GPU Core", SensorType.Temperature).Value = 66;
      gpu.Add("GPU Hot Spot", SensorType.Temperature).Value = 80;
      gpu.Add("GPU Power", SensorType.Power).Value = 210;
      RenameAll(cpu);
      RenameAll(gpu);
      computer.Add(cpu);
      computer.Add(gpu);

      Hardware.Stress.StressReading r = new Hardware.Stress.StressSensors(computer, "GeForce").Read();
      Assert.Equal(91, r.CpuTemperature);
      Assert.Equal(150, r.CpuPower);
      Assert.Equal(66, r.GpuTemperature);
      Assert.Equal(80, r.GpuHotSpot);
      Assert.Equal(210, r.GpuPower);
    }

    [Fact]
    public void ARecordingKeepsTheHardwaresNameOfARenamedSensor() {
      // The recording report finds CPU Package, GPU Core and the rest by the
      // hardware's name; the user's name is only shown.
      SimComputer computer = new SimComputer();
      SimHardware cpu = new SimHardware("Example CPU", HardwareType.CPU, "intelcpu", "0");
      cpu.Add("CPU Package", SensorType.Temperature).Value = 71;
      RenameAll(cpu);
      computer.Add(cpu);
      DateTime now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
      Hardware.Recording.SensorRecorder recorder = new Hardware.Recording.SensorRecorder(computer, () => now);
      recorder.Start();
      for (int i = 0; i < 3; i++) {
        now = now.AddSeconds(1);
        recorder.Tick();
      }
      Hardware.Recording.RecordedSensor package = Assert.Single(recorder.Stop().Sensors,
        s => s.SensorType == SensorType.Temperature);
      Assert.Equal("CPU Package", package.DefaultName);
      Assert.Equal("My cpu package", package.Name);
    }

    [Fact]
    public void RenamingSensorsKeepsThemInTheDefaultMqttSet() {
      SimHardware gpu = new SimHardware("Example GeForce", HardwareType.GpuNvidia, "gpu-nvidia", "0");
      SimSensor load = gpu.Add("GPU Core", SensorType.Load);
      load.Name = "Graphics busy";
      Assert.True(Hardware.Integrations.IntegrationDefaults.IsMqttDefault(load));
    }

    // ---- drive benchmark folder ---------------------------------------------------

    [Fact]
    public async System.Threading.Tasks.Task TheDriveBenchmarkRefusesAJunctionedFolder() {
      string folder = TempFolder();
      string target = System.IO.Path.Combine(folder, "elsewhere");
      string link = System.IO.Path.Combine(folder, Hardware.Stress.DriveBenchmark.FolderName);
      try {
        System.IO.Directory.CreateDirectory(target);
        string planted = System.IO.Path.Combine(target, Hardware.Stress.DriveBenchmark.FilePrefix + "keep.tmp");
        System.IO.File.WriteAllText(planted, "not ours");
        using (System.Diagnostics.Process mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
          System.IO.Path.Combine(Environment.SystemDirectory, "cmd.exe"),
          "/c mklink /J \"" + link + "\" \"" + target + "\"") {
          UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        })!) {
          mklink.WaitForExit(10000);
        }
        Assert.True(System.IO.Directory.Exists(link), "the junction was not created");

        Assert.True(Hardware.Stress.DriveBenchmark.IsRedirected(link));
        Assert.Equal(0, Hardware.Stress.DriveBenchmark.CleanUp(link));
        Assert.True(System.IO.File.Exists(planted));

        Hardware.Stress.DriveBenchmarkResult result = await new Hardware.Stress.DriveBenchmark()
          .RunAsync(System.IO.Path.GetPathRoot(folder)!, link, 1 << 20, null, CancellationToken.None);
        Assert.NotNull(result.Problem);
        Assert.Single(System.IO.Directory.GetFiles(target));
      } finally {
        try {
          if (System.IO.Directory.Exists(link))
            System.IO.Directory.Delete(link);     // the junction only
          System.IO.Directory.Delete(folder, true);
        } catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException) {
        }
      }
    }

    // ---- exchange prices ------------------------------------------------------

    [Fact]
    public void PriceTimestampsInMillisecondsAreDroppedNotKeptToBreakEveryReport() {
      DateTime now = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
      // A service that switched to milliseconds: year 56000, beyond DateTime.
      string charts = "{\"unix_seconds\":[1795903200000,1795904100000],\"price\":[100.5,101.5],\"unit\":\"EUR / MWh\"}";
      Assert.Equal(0, Hardware.Energy.SpotPriceParser.ParseEnergyCharts(charts, "DE-LU", now).Count);

      string elering = "{\"success\":true,\"data\":{\"ee\":[{\"timestamp\":1795903200,\"price\":116.0}," +
        "{\"timestamp\":9223372036854775807,\"price\":1.0},{\"timestamp\":-62135596800,\"price\":2.0}]}}";
      Hardware.Energy.SpotPriceTable table = Hardware.Energy.SpotPriceParser.ParseElering(elering, "ee", now);
      Assert.Equal(1, table.Count);
      Assert.Equal(new DateTime(2026, 11, 28, 22, 0, 0, DateTimeKind.Utc), table.StartUtc(0));

      string cache = "{\"format\":\"ohm-energy-prices\",\"version\":1,\"area\":\"EE\",\"source\":\"elering\"," +
        "\"points\":[[1795903200,900,116.0],[1795903200000,900,1.0]]}";
      Hardware.Energy.SpotPriceTable? cached = Hardware.Energy.SpotPriceParser.DeserializeCache(
        System.Text.Encoding.UTF8.GetBytes(cache));
      Assert.NotNull(cached);
      Assert.Equal(1, cached!.Count);
      for (int i = 0; i < cached.Count; i++)
        cached.StartUtc(i);
    }

    // ---- settings file ------------------------------------------------------

    private static string TempFolder() {
      string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
        "ohm-audit-" + Guid.NewGuid().ToString("N"));
      System.IO.Directory.CreateDirectory(folder);
      return folder;
    }

    [Theory]
    [InlineData("a\u0001b")]
    [InlineData("nul\0inside")]
    [InlineData("lone \uD800 surrogate")]
    [InlineData("tab\tand\r\nnew line")]
    public void ASettingWithCharactersXmlCannotHoldDoesNotBreakTheFile(string value) {
      // A renamed sensor or a device name read from hardware can hold any
      // character. Two saves with such a value used to leave both the file and
      // its .bak unreadable, and the next start lost every setting.
      string folder = TempFolder();
      try {
        string file = System.IO.Path.Combine(folder, "OpenHardwareMonitor.config");
        PersistentSettings settings = new PersistentSettings();
        settings.SetValue("fan/curve", "30:20;80:100");
        settings.SetValue("odd", value);
        settings.Save(file);
        settings.Save(file);

        PersistentSettings again = new PersistentSettings();
        again.Load(file);
        Assert.Null(again.LoadProblem);
        Assert.Equal("30:20;80:100", again.GetValue("fan/curve", ""));
        string read = again.GetValue("odd", "missing");
        Assert.NotEqual("missing", read);
        if (value.IndexOf('\t') >= 0)
          Assert.Equal(value, read);
      } finally {
        try { System.IO.Directory.Delete(folder, true); } catch (System.IO.IOException) { }
      }
    }
  }
}
