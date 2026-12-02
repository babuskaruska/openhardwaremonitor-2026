/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>
  /// Stability tests, benchmarks and certificates. One run at a time.
  /// Everything may be called from any thread; events are raised on a
  /// worker thread.
  ///
  /// <para>A run has its own coordinating thread that samples the sensors
  /// once a second, applies the safety stops, watches the Windows hardware
  /// error log and ends the run; the load itself runs on pinned worker
  /// threads at below-normal priority, so the desktop and the application
  /// stay responsive. Nothing here writes to hardware.</para>
  /// </summary>
  public sealed class StressService : IDisposable {

    public const string CertificatesFolder = "Certificates";
    public const string HistoryFileName = "benchmarks.json";
    /// <summary>The stability run history file in the data folder.</summary>
    public const string RunHistoryFileName = StressHistoryStore.FileName;

    /// <summary>A passed run at least this long earns a certificate.</summary>
    public static readonly TimeSpan CertificateMinimum = TimeSpan.FromMinutes(30);
    /// <summary>Preparation (references, allocation, shader) longer than this is a failure to run.</summary>
    internal static readonly TimeSpan PreparationLimit = TimeSpan.FromMinutes(2);

    private readonly IComputer? computer;
    private readonly object sync = new object();
    private readonly BenchmarkStore benchmarks;
    private readonly StressHistoryStore history;
    private readonly Lazy<List<GpuAdapterInfo>> adapters = new Lazy<List<GpuAdapterInfo>>(() => {
      List<GpuAdapterInfo> all = D3D11Compute.EnumerateAdapters();
      all.RemoveAll(a => a.IsSoftware);
      return all;
    });
    private List<StressCertificate>? certificates;
    private RunState? current;
    private StressStatus? lastStatus;
    private Thread? coordinator;
    private int benchmarkRunning;

    public StressService(IComputer computer, ISettings settings, string dataDirectory) {
      this.computer = computer;
      DataDirectory = dataDirectory;
      benchmarks = new BenchmarkStore(Path.Combine(dataDirectory, HistoryFileName));
      history = new StressHistoryStore(Path.Combine(dataDirectory, RunHistoryFileName));
    }

    public string DataDirectory { get; }

    /// <summary>Writes the PNG copy of a certificate (the application sets a System.Drawing renderer); null skips the image.</summary>
    public Func<StressCertificate, string, bool>? CertificateImageWriter { get; set; }

    /// <summary>Tests only: the minimum length for a certificate.</summary>
    internal TimeSpan CertificateMinimumForTests { get; set; } = CertificateMinimum;

    /// <summary>Tests only: replaces the Windows event log as the source of hardware error records.</summary>
    internal Func<string, IEnumerable<WheaRecord>>? WheaSourceForTests { get; set; }

    /// <summary>Tests only: the run's sample interval.</summary>
    internal TimeSpan SampleInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Instruction sets the CPU test will use, for example "AVX2 + FMA3" or "AVX-512".</summary>
    public string CpuInstructionSet => CpuKernels.Describe(CpuKernels.WidestPath);

    /// <summary>Graphics adapters a GPU test can use (name, video memory bytes). Software adapters are left out.</summary>
    public IReadOnlyList<(string Name, long VideoMemoryBytes)> GpuAdapters {
      get {
        var list = new List<(string, long)>();
        foreach (GpuAdapterInfo a in adapters.Value)
          list.Add((a.Name, a.DedicatedVideoMemory));
        return list;
      }
    }

    /// <summary>Fixed drives a storage benchmark can use (volume like "C:\", label, free bytes).</summary>
    public IReadOnlyList<(string Volume, string Label, long FreeBytes)> BenchmarkVolumes {
      get {
        var list = new List<(string, string, long)>();
        try {
          foreach (DriveInfo d in DriveInfo.GetDrives()) {
            try {
              if (d.DriveType == DriveType.Fixed && d.IsReady)
                list.Add((d.Name, d.VolumeLabel, d.AvailableFreeSpace));
            } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
            }
          }
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        }
        return list;
      }
    }

    /// <summary>True on Windows, where every test can at least be tried (a test that cannot run ends as CouldNotRun with a reason).</summary>
    public bool IsAvailable => System.OperatingSystem.IsWindows();

    /// <summary>The processor limit used when <see cref="StressOptions.CpuTemperatureLimit"/> is null: TjMax + 1 when the processor reports TjMax (it runs at TjMax by design), else 95 °C.</summary>
    public double DefaultCpuTemperatureLimit {
      get {
        double? tjMax = null;
        try {
          if (computer != null)
            tjMax = new StressSensors(computer, null).CpuTjMax;
        } catch (Exception) {
        }
        return StressSafety.CpuLimitFor(null, tjMax);
      }
    }

    /// <summary>The graphics card limits used when the options leave them null: 90 °C core, 105 °C hot spot.</summary>
    public const double DefaultGpuTemperatureLimit = 90;
    public const double DefaultGpuHotSpotLimit = 105;

    /// <summary>
    /// The physical cores, 0-based, in the operating system's order: P-cores
    /// first on Intel hybrids, numbered per kind like the CPU sensors
    /// ("P-Core #1".., "E-Core #1".., or "CPU Core #n"). Type is "P", "E" or "".
    /// <see cref="StressStatus.CurrentCore"/>, <see cref="StressEvent.Core"/>
    /// and <see cref="StressStatus.CoreResults"/> use the same indices.
    /// </summary>
    public IReadOnlyList<StressCoreResult> Cores {
      get {
        CpuTopology t = CpuTopology.Current;
        var list = new List<StressCoreResult>();
        foreach (PhysicalCore core in t.Cores) {
          int[] logical = new int[core.Threads.Count];
          for (int i = 0; i < logical.Length; i++)
            logical[i] = core.Threads[i].Index;
          list.Add(new StressCoreResult { Core = core.Index, Label = core.Label, Type = core.TypeLetter, LogicalProcessors = logical });
        }
        return list;
      }
    }

    public bool IsRunning {
      get { lock (sync) return current != null; }
    }

    /// <summary>Null when nothing ran since start.</summary>
    public StressStatus? Status {
      get {
        RunState? run;
        lock (sync) {
          run = current;
          if (run == null)
            return lastStatus;
        }
        return run.Snapshot(StressOutcome.Running, null, null);
      }
    }

    /// <summary>Raised when a run ends (any outcome); a passed 30/60-minute run carries its certificate.</summary>
    public event EventHandler<StressCertificate?>? Finished;

    /// <summary>Starts a stability test; throws InvalidOperationException while another runs.</summary>
    public void Start(StressOptions options) {
      if (options == null)
        throw new ArgumentNullException(nameof(options));
      if (options.Duration <= TimeSpan.Zero)
        throw new ArgumentOutOfRangeException(nameof(options), "The duration must be positive.");
      if (Maintenance.SafeMode.IsActive)
        throw new InvalidOperationException(Maintenance.SafeMode.StressBlocked);
      lock (sync) {
        if (current != null)
          throw new InvalidOperationException("A stability test is already running.");
        if (benchmarkRunning != 0)
          throw new InvalidOperationException("A benchmark is running.");
        CpuTopology topology = CpuTopology.Current;
        var state = new RunState(this, options, topology);
        current = state;
        coordinator = new Thread(() => Coordinate(state)) {
          IsBackground = true,
          Priority = ThreadPriority.AboveNormal,
          Name = "Stress coordinator"
        };
        coordinator.Start();
      }
    }

    /// <summary>Stops the running test; the outcome becomes Cancelled.</summary>
    public void Stop() {
      RunState? run;
      lock (sync)
        run = current;
      run?.Run.RequestStop(StressOutcome.Cancelled, Tr("Stopped by you."));
    }

    // ---- the run ----------------------------------------------------------------------

    /// <summary>A growing one-a-second series; views share the array (values are only appended).</summary>
    private sealed class SeriesBuffer {
      private volatile float[] values = new float[600];
      private int count;

      public SeriesBuffer(string id, string label, string unit) {
        Id = id;
        Label = label;
        Unit = unit;
      }

      public string Id { get; }
      public string Label { get; }
      public string Unit { get; }

      public void Add(float v) {
        float[] array = values;
        if (count == array.Length) {
          Array.Resize(ref array, array.Length * 2);
          values = array;
        }
        array[count] = v;
        Volatile.Write(ref count, count + 1);
      }

      // The count first, then the array: the page reads this while the test
      // adds samples. The other way round, a sample added in between that
      // made the array grow left the view with the old, shorter array and
      // the new count, and drawing the chart ran past its end.
      public IReadOnlyList<float> View() {
        int n = Volatile.Read(ref count);
        return new FloatView(values, n);
      }

      public (double Max, double Average) Stats() {
        double max = double.NaN, sum = 0;
        int n = 0;
        for (int i = 0; i < count; i++) {
          float v = values[i];
          if (float.IsNaN(v))
            continue;
          max = double.IsNaN(max) ? v : Math.Max(max, v);
          sum += v;
          n++;
        }
        return (max, n > 0 ? sum / n : double.NaN);
      }
    }

    private sealed class FloatView : IReadOnlyList<float> {
      private readonly float[] array;

      public FloatView(float[] array, int count) {
        this.array = array;
        Count = count;
      }

      public int Count { get; }

      public float this[int index] => (uint)index < (uint)Count ? array[index] : throw new ArgumentOutOfRangeException(nameof(index));

      public IEnumerator<float> GetEnumerator() {
        for (int i = 0; i < Count; i++)
          yield return array[i];
      }

      IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class RunState {
      public RunState(StressService service, StressOptions options, CpuTopology topology) {
        Service = service;
        Options = options;
        Run = new StressRun(options, topology);
        StartedUtc = DateTime.UtcNow;
        Series = new[] {
          new SeriesBuffer("cpu-temp", Tr("Processor temperature"), "°C"),
          new SeriesBuffer("cpu-power", Tr("Processor power"), "W"),
          new SeriesBuffer("cpu-clock", Tr("Processor clock (average)"), "MHz"),
          new SeriesBuffer("gpu-temp", Tr("Graphics card temperature"), "°C"),
          new SeriesBuffer("gpu-hotspot", Tr("Graphics card hot spot"), "°C"),
          new SeriesBuffer("gpu-power", Tr("Graphics card power"), "W"),
          new SeriesBuffer("gpu-clock", Tr("Graphics card clock"), "MHz"),
          new SeriesBuffer("fan", Tr("Fastest fan"), "RPM"),
          new SeriesBuffer("wall-power", Tr("Whole PC power"), "W"),
          new SeriesBuffer("memory-used", Tr("Memory in use"), "GB"),
          new SeriesBuffer("throughput", Tr("Verified work"), "")
        };
      }

      public StressService Service { get; }
      public StressOptions Options { get; }
      public StressRun Run { get; }
      public DateTime StartedUtc { get; }
      public SeriesBuffer[] Series { get; }
      public volatile string? Detail;
      public volatile string ThroughputUnit = "";
      public double CpuThroughput, GpuThroughput;
      /// <summary>Corrected device errors (WHEA) by component, coordinator thread only.</summary>
      public readonly Dictionary<string, int> DeviceWhea = new Dictionary<string, int>();
      /// <summary>Plain notes for the result and the certificate (thermal limit, device errors, sensor access).</summary>
      public readonly List<string> Notes = new List<string>();
      /// <summary>Results lines added by the coordinator (time at the thermal limit, device errors).</summary>
      public readonly List<KeyValuePair<string, string>> ExtraResults = new List<KeyValuePair<string, string>>();
      /// <summary>False when a test that loads the processor could not read its temperature.</summary>
      public bool CpuTemperatureMeasured = true;
      public bool GpuTemperatureMeasured = true;
      /// <summary>The account of the time at the thermal limit, or null.</summary>
      public string? ThermalNote;

      public SeriesBuffer Get(string id) {
        foreach (SeriesBuffer s in Series)
          if (s.Id == id)
            return s;
        throw new KeyNotFoundException(id);
      }

      public StressStatus Snapshot(StressOutcome outcome, string? message, StressCertificate? certificate, DateTime? endedUtc = null) {
        var series = new List<StressSeries>();
        foreach (SeriesBuffer s in Series)
          series.Add(new StressSeries(s.Id, s.Label, s.Id == "throughput" ? ThroughputUnit : s.Unit, s.View()));
        double cpu = Volatile.Read(ref CpuThroughput), gpu = Volatile.Read(ref GpuThroughput);
        return new StressStatus {
          Options = Options,
          Outcome = outcome,
          StartedUtc = StartedUtc,
          Elapsed = Run.Elapsed > Options.Duration && outcome != StressOutcome.Running ? Options.Duration : Run.Elapsed,
          Throughput = cpu + gpu,
          ThroughputUnit = ThroughputUnit,
          CpuThroughput = cpu,
          GpuThroughput = gpu,
          Errors = Run.Errors,
          WheaErrors = Run.WheaErrors,
          CurrentCore = Run.CurrentCore,
          Series = series,
          Events = Run.Events,
          Message = message ?? (outcome == StressOutcome.Running ? Run.RequestedMessage : null),
          Phase = outcome == StressOutcome.Running ? Run.Phase : "done",
          CoreResults = Run.CoreResults(),
          Detail = Detail,
          EndedUtc = endedUtc,
          Certificate = certificate
        };
      }
    }

    private static bool LoadsCpu(StressKind kind) => kind != StressKind.Gpu;
    private static bool LoadsGpu(StressKind kind) => kind == StressKind.Gpu || kind == StressKind.Power;

    private void Coordinate(RunState state) {
      StressRun run = state.Run;
      StressOptions options = state.Options;
      var engines = new List<Thread>();
      var disposables = new List<IDisposable>();
      StressSensors? sensors = null;
      ThrottleTracker? throttle = null;
      StressCertificate? certificate = null;
      StressOutcome outcome = StressOutcome.CouldNotRun;
      string? message = null;
      bool engineStillRunning = false;
      try {
        GpuAdapterInfo? adapter = null;
        if (LoadsGpu(options.Kind)) {
          List<GpuAdapterInfo> list = adapters.Value;
          if (list.Count == 0) {
            run.CouldNotRun(Tr("No graphics card with Direct3D 11 was found."));
          } else if (options.GpuAdapter < 0 || options.GpuAdapter >= list.Count) {
            run.CouldNotRun(Tr("The chosen graphics card is not available."));
          } else {
            adapter = list[options.GpuAdapter];
          }
        }
        sensors = computer != null ? new StressSensors(computer, adapter?.Name) : null;
        double cpuLimit = StressSafety.CpuLimitFor(options.CpuTemperatureLimit, sensors?.CpuTjMax);
        (double gpuLimit, double hotSpotLimit) = StressSafety.GpuLimitsFor(options.GpuTemperatureLimit, options.GpuHotSpotLimit);
        var safety = new StressSafety(cpuLimit, gpuLimit, hotSpotLimit, LoadsCpu(options.Kind), LoadsGpu(options.Kind));
        throttle = new ThrottleTracker(sensors?.CpuTjMax.HasValue == true ? sensors.CpuTjMax - 1 : null);
        DateTime wheaSince = state.StartedUtc.AddSeconds(-2);
        var whea = new WheaWatcher(wheaSince, WheaSourceForTests);
        if (LoadsCpu(options.Kind) && (sensors == null || !sensors.HasCpuTemperature)) {
          state.CpuTemperatureMeasured = false;
          run.Info(CpuNotMeasured + ".");
        }
        if (LoadsGpu(options.Kind) && (sensors == null || !sensors.HasGpuTemperature))
          state.GpuTemperatureMeasured = false;

        if (!run.Token.IsCancellationRequested)
          StartEngines(state, adapter, engines, disposables);

        TimeSpan? lastSample = null;
        TimeSpan nextWhea = TimeSpan.Zero;
        TimeSpan nextResolve = TimeSpan.FromSeconds(30);
        (double Cpu, double Gpu) lastWork = (0, 0);
        bool wheaProblemShown = false;
        while (!run.Token.IsCancellationRequested) {
          run.Token.WaitHandle.WaitOne(SampleInterval);
          if (run.Token.IsCancellationRequested)
            break;
          TimeSpan now = run.Now;
          if (!run.LoadStarted) {
            if (now > PreparationLimit)
              run.CouldNotRun(Tr("The test did not get ready within two minutes."));
            continue;
          }
          double dt = lastSample.HasValue ? (now - lastSample.Value).TotalSeconds : SampleInterval.TotalSeconds;
          lastSample = now;

          var work = run.Work;
          double cpuRate = dt > 0 ? (work.Cpu - lastWork.Cpu) / dt : 0;
          double gpuRate = dt > 0 ? (work.Gpu - lastWork.Gpu) / dt : 0;
          lastWork = work;
          Volatile.Write(ref state.CpuThroughput, cpuRate);
          Volatile.Write(ref state.GpuThroughput, gpuRate);

          if (sensors != null) {
            if (now >= nextResolve) {
              sensors.Resolve();
              nextResolve = now + TimeSpan.FromSeconds(30);
            }
            StressReading r = sensors.Read();
            state.Get("cpu-temp").Add(r.CpuTemperature);
            state.Get("cpu-power").Add(r.CpuPower);
            state.Get("cpu-clock").Add(r.CpuClock);
            state.Get("gpu-temp").Add(r.GpuTemperature);
            state.Get("gpu-hotspot").Add(r.GpuHotSpot);
            state.Get("gpu-power").Add(r.GpuPower);
            state.Get("gpu-clock").Add(r.GpuClock);
            state.Get("fan").Add(r.FanMax);
            state.Get("wall-power").Add(r.WallPower);
            state.Get("memory-used").Add(r.MemoryUsed);
            foreach (var started in throttle.Add(r, dt))
              run.AddEvent("throttle", started.Device == ThrottleDevice.Cpu
                ? TrF("The processor is held back: {0}.", started.Name)
                : TrF("The graphics card is held back: {0}.", started.Name));
            string? stop = safety.Check(new SafetySample {
              CpuTemperature = Nullable(r.CpuTemperature),
              GpuTemperature = LoadsGpu(options.Kind) ? Nullable(r.GpuTemperature) : null,
              GpuHotSpot = LoadsGpu(options.Kind) ? Nullable(r.GpuHotSpot) : null,
              Fans = r.SafetyFans
            }, run.Elapsed);
            if (stop != null) {
              run.AddEvent("safety", stop);
              run.RequestStop(StressOutcome.StoppedForSafety, stop);
            }
          } else {
            foreach (SeriesBuffer s in state.Series)
              if (s.Id != "throughput")
                s.Add(float.NaN);
          }
          state.Get("throughput").Add((float)(cpuRate + gpuRate));

          if (now >= nextWhea) {
            nextWhea = now + TimeSpan.FromSeconds(10);
            PollWhea(whea, state, ref wheaProblemShown);
          }
          if (run.Elapsed >= options.Duration)
            run.RequestStop(StressOutcome.Passed, null);
        }

        run.Phase = "finishing";
        foreach (Thread t in engines)
          t.Join(TimeSpan.FromSeconds(30));
        PollWhea(whea, state, ref wheaProblemShown);
        AddRunNotes(state, whea, wheaSince, sensors, throttle);

        outcome = run.RequestedOutcome ?? StressOutcome.Cancelled;
        message = run.RequestedMessage;
        if (outcome == StressOutcome.Passed && (run.Errors > 0 || run.WheaErrors > 0)) {
          outcome = StressOutcome.Failed;
          message = run.Errors > 0
            ? string.Format(CultureInfo.InvariantCulture, TrNFormat(run.Errors,
              "{0} wrong results: the system is not stable at these settings.",
              "{0} wrong results: the system is not stable at these settings."),
              run.Errors.ToString("#,0", CultureInfo.InvariantCulture))
            : Tr("Windows logged hardware errors during the test: the system is not stable at these settings.");
        } else if (outcome != StressOutcome.CouldNotRun && outcome != StressOutcome.Failed && run.WheaErrors > 0) {
          outcome = StressOutcome.Failed;
          message = Tr("Windows logged hardware errors during the test: the system is not stable at these settings.");
        } else if (outcome == StressOutcome.Passed) {
          message = TrF("Passed: no errors in {0}.", StressText.Duration(options.Duration.TotalSeconds));
          foreach (string note in state.Notes)
            message += " " + note;
        }
        if (outcome == StressOutcome.Passed && QualifiesForCertificate(state))
          certificate = IssueCertificate(state, sensors, throttle);
      } catch (Exception ex) {
        outcome = StressOutcome.CouldNotRun;
        message = TrF("The test stopped because of an internal error: {0}", ex.Message);
        run.RequestStop(StressOutcome.CouldNotRun, message);
        foreach (Thread t in engines)
          t.Join(TimeSpan.FromSeconds(30));
      } finally {
        // An engine thread that did not stop in time may still be using its
        // native memory or Direct3D device: freeing them now would crash the
        // whole application, so they are left to the process instead.
        foreach (Thread t in engines)
          engineStillRunning |= t.IsAlive;
        if (engineStillRunning)
          disposables.Clear();
        foreach (IDisposable d in disposables) {
          try {
            d.Dispose();
          } catch (Exception) {
          }
        }
      }

      DateTime ended = DateTime.UtcNow;
      StressStatus final = state.Snapshot(outcome, message, certificate, ended);
      try {
        history.Add(Record(state, final, sensors, certificate));
      } catch (Exception) {
        // The history is a convenience; the run's result stands without it.
      }
      lock (sync) {
        lastStatus = final;
        current = null;
      }
      if (!engineStillRunning)
        run.Dispose();   // a late engine still reads its token
      try {
        Finished?.Invoke(this, certificate);
      } catch (Exception) {
      }
    }

    private static float? Nullable(float v) => float.IsNaN(v) ? null : v;

    /// <summary>The engine's name in "The … test stopped" (the thread name stays English).</summary>
    private static string EngineName(string name) {
      switch (name) {
        case "processor": return Tr("processor");
        case "core cycling": return Tr("core cycling");
        case "memory": return Tr("memory");
        case "graphics card": return Tr("graphics card");
        default: return name;
      }
    }

    /// <summary>"Processor temperature not measured ...": a Base-tier run has no processor temperature limit.</summary>
    internal static string CpuNotMeasured =>
      Tr("Processor temperature not measured (no full sensor access); no temperature safety limit for the processor");
    internal static string GpuNotMeasured =>
      Tr("Graphics card temperature not measured; no temperature safety limit for the graphics card");

    private static void PollWhea(WheaWatcher whea, RunState state, ref bool problemShown) {
      StressRun run = state.Run;
      foreach (WheaRecord r in whea.Poll()) {
        (WheaClass kind, string component) = WheaWatcher.Classify(r);
        if (kind == WheaClass.DeviceCorrected) {
          state.DeviceWhea.TryGetValue(component, out int n);
          state.DeviceWhea[component] = n + 1;
          if (n == 0)
            run.AddEvent("whea-device", TrF("{0} reported a corrected error (Windows event {1}). A device report, not a " +
              "processor or memory error: it does not fail the test.", component, r.EventId.ToString(CultureInfo.InvariantCulture)));
          continue;
        }
        (string text, int logical) = WheaWatcher.Describe(r, run.Topology);
        run.Whea(text, logical >= 0 ? logical : null);
      }
      if (whea.Problem != null && !problemShown) {
        problemShown = true;
        run.Info(whea.Problem);
      }
    }

    /// <summary>
    /// The notes and results lines the coordinator adds at the end: the time
    /// at the processor's thermal limit, corrected device errors (compared
    /// with the same time before the run) and missing temperatures.
    /// </summary>
    private static void AddRunNotes(RunState state, WheaWatcher whea, DateTime wheaSince, StressSensors? sensors,
      ThrottleTracker? throttle) {
      CultureInfo c = CultureInfo.InvariantCulture;
      double runSeconds = state.Run.Elapsed.TotalSeconds;
      // Only where the limit is known (TjMax) or a thermal flag was seen: else "0 s" would be a guess.
      if (LoadsCpu(state.Options.Kind) && throttle != null && state.CpuTemperatureMeasured &&
        (sensors?.CpuTjMax != null || throttle.CpuThermalSeconds > 0)) {
        state.ExtraResults.Add(new KeyValuePair<string, string>(Tr("Processor time at thermal limit"),
          ThrottleTracker.ThermalShare(throttle.CpuThermalSeconds, runSeconds)));
        state.ThermalNote = ThrottleTracker.ThermalSentence(throttle.CpuThermalSeconds, runSeconds, sensors?.CpuTjMax);
        if (state.ThermalNote != null)
          state.Notes.Add(state.ThermalNote);
      }
      if (state.DeviceWhea.Count > 0) {
        TimeSpan length = DateTime.UtcNow - wheaSince;
        var before = new Dictionary<string, int>();
        foreach (WheaRecord r in whea.ReadBetween(wheaSince - length, wheaSince)) {
          (WheaClass kind, string component) = WheaWatcher.Classify(r);
          if (kind != WheaClass.DeviceCorrected)
            continue;
          before.TryGetValue(component, out int n);
          before[component] = n + 1;
        }
        var parts = new List<string>();
        foreach (KeyValuePair<string, int> d in state.DeviceWhea) {
          before.TryGetValue(d.Key, out int earlier);
          string note = WheaWatcher.DeviceNote(d.Key, d.Value, earlier);
          state.Notes.Add(note);
          if (WheaWatcher.ClearlyMore(d.Value, earlier))
            state.Run.AddEvent("warning", note);
          parts.Add(d.Value.ToString("#,0", c) + " (" + d.Key + ")");
        }
        state.ExtraResults.Add(new KeyValuePair<string, string>(Tr("Corrected device errors (WHEA)"), string.Join(", ", parts)));
      }
      if (!state.CpuTemperatureMeasured) {
        state.Notes.Add(CpuNotMeasured + ".");
        state.ExtraResults.Add(new KeyValuePair<string, string>(Tr("Processor temperature"),
          Tr("Not measured (no full sensor access); no temperature safety limit")));
      }
      if (!state.GpuTemperatureMeasured) {
        state.Notes.Add(GpuNotMeasured + ".");
        state.ExtraResults.Add(new KeyValuePair<string, string>(Tr("Graphics card temperature"), Tr("Not measured; no temperature safety limit")));
      }
    }

    private void StartEngines(RunState state, GpuAdapterInfo? adapter, List<Thread> engines, List<IDisposable> disposables) {
      StressRun run = state.Run;
      StressOptions options = state.Options;
      void Start(string name, Action body, ThreadPriority priority = ThreadPriority.Normal) {
        var t = new Thread(() => {
          try {
            body();
          } catch (Exception ex) {
            run.CouldNotRun(TrF("The {0} test stopped because of an internal error: {1}", EngineName(name), ex.Message));
          }
        }) { IsBackground = true, Priority = priority, Name = "Stress " + name };
        engines.Add(t);
        t.Start();
      }

      switch (options.Kind) {
        case StressKind.Cpu:
        case StressKind.CpuCoreCycle: {
            run.ExpectEngines(1);
            var cpu = new CpuStressEngine(run, options.Intensity);
            state.ThroughputUnit = cpu.Workload.Unit;
            if (options.Kind == StressKind.Cpu) {
              List<LogicalProcessor> processors = CpuStressEngine.ChooseProcessors(run.Topology, options.Threads);
              state.Detail = cpu.Workload.Description + " · " + TrN(processors.Count, "{0} threads", "{0} threads");
              Start("processor", () => cpu.RunAll(processors));
            } else {
              double seconds = CpuStressEngine.SecondsPerCore(options, run.Topology.Cores.Count);
              state.Detail = cpu.Workload.Description + " · " + (options.CoreCycleBothThreads
                ? TrF("{0} per core, both threads", StressText.Duration(seconds))
                : TrF("{0} per core, one thread", StressText.Duration(seconds)));
              Start("core cycling", () => cpu.RunCycle());
            }
            break;
          }
        case StressKind.Memory: {
            run.ExpectEngines(1);
            var memory = new MemoryStressEngine(run);
            disposables.Add(memory);
            state.ThroughputUnit = "GB/s";
            Start("memory", () => {
              memory.Run();
              state.Detail = memory.Detail;
            });
            ThreadPool.QueueUserWorkItem(_ => {
              // The detail is known once the memory is reserved.
              for (int i = 0; i < 600 && !run.Token.IsCancellationRequested && string.IsNullOrEmpty(memory.Detail); i++)
                Thread.Sleep(100);
              state.Detail = memory.Detail;
            });
            break;
          }
        case StressKind.Gpu: {
            run.ExpectEngines(1);
            var gpu = new GpuStressEngine { LoadShare = options.GpuLoadShare ?? 1 };
            disposables.Add(gpu);
            state.ThroughputUnit = "GFLOPS";
            Start("graphics card", () => {
              gpu.Run(run, adapter!.DxgiIndex);
            }, ThreadPriority.AboveNormal);
            ThreadPool.QueueUserWorkItem(_ => {
              for (int i = 0; i < 1200 && !run.Token.IsCancellationRequested && string.IsNullOrEmpty(gpu.Detail); i++)
                Thread.Sleep(100);
              state.Detail = gpu.Detail;
            });
            break;
          }
        default: {
            run.ExpectEngines(2);
            var cpu = new CpuStressEngine(run, StressIntensity.Extreme);
            var gpu = new GpuStressEngine();
            disposables.Add(gpu);
            state.ThroughputUnit = "GFLOPS";
            List<LogicalProcessor> processors = CpuStressEngine.ChooseProcessors(run.Topology, options.Threads);
            state.Detail = cpu.Workload.Description + " · " + TrN(processors.Count, "{0} threads", "{0} threads") +
              " · " + adapter!.Name;
            Start("processor", () => cpu.RunAll(processors));
            Start("graphics card", () => gpu.Run(run, adapter.DxgiIndex), ThreadPriority.AboveNormal);
            break;
          }
      }
    }

    private bool QualifiesForCertificate(RunState state) {
      if (state.Options.Duration < CertificateMinimumForTests || state.Run.Elapsed < CertificateMinimumForTests - TimeSpan.FromSeconds(5))
        return false;
      if (state.Run.Errors > 0 || state.Run.WheaErrors > 0)
        return false;
      if (state.Options.Kind == StressKind.CpuCoreCycle) {
        IReadOnlyList<StressCoreResult> cores = state.Run.CoreResults();
        if (cores.Count == 0)
          return false;
        foreach (StressCoreResult c in cores)
          if (c.State != StressCoreState.Passed)
            return false;
      }
      return true;
    }

    internal static string AppVersion() {
      try {
        return DiagnosticApplicationInfo.Current(null).Version;
      } catch (Exception) {
        return "";
      }
    }

    private StressCertificate? IssueCertificate(RunState state, StressSensors? sensors, ThrottleTracker? throttle) {
      try {
        StressCertificate c = BuildCertificate(state, sensors, throttle, SystemSnapshot.Take(computer), AppVersion(), DateTime.UtcNow);
        c = StressCertificates.Save(c, Path.Combine(DataDirectory, CertificatesFolder), CertificateImageWriter);
        lock (sync) {
          certificates ??= StressCertificates.Load(Path.Combine(DataDirectory, CertificatesFolder));
          certificates.RemoveAll(x => x.Id == c.Id);
          certificates.Insert(0, c);
        }
        return c;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        state.Run.Info(TrF("The certificate could not be saved: {0}", ex.Message));
        return null;
      }
    }

    /// <summary>
    /// The measured results of a run: maxima first, temperatures before
    /// power before clocks, averages last. The certificate card shows only
    /// the first rows, and with both the processor and the graphics card
    /// loaded the graphics card's temperature must be among them.
    /// </summary>
    internal static List<KeyValuePair<string, string>> MeasurementRows(Func<string, (double Max, double Average)> stats,
      bool graphicsCard, string throughputUnit) {
      CultureInfo c = CultureInfo.InvariantCulture;
      var rows = new List<KeyValuePair<string, string>>();
      var averages = new List<KeyValuePair<string, string>>();
      void Stat(string id, string maxName, string? averageName, string unit) {
        (double max, double avg) = stats(id);
        if (double.IsNaN(max))
          return;
        rows.Add(new KeyValuePair<string, string>(maxName, max.ToString("0", c) + " " + unit));
        if (averageName != null)
          averages.Add(new KeyValuePair<string, string>(averageName, avg.ToString("0", c) + " " + unit));
      }
      Stat("cpu-temp", Tr("Processor temperature max"), Tr("Processor temperature average"), "°C");
      if (graphicsCard) {
        Stat("gpu-temp", Tr("Graphics card temperature max"), Tr("Graphics card temperature average"), "°C");
        Stat("gpu-hotspot", Tr("Graphics card hot spot max"), null, "°C");
      }
      Stat("cpu-power", Tr("Processor power max"), Tr("Processor power average"), "W");
      if (graphicsCard)
        Stat("gpu-power", Tr("Graphics card power max"), Tr("Graphics card power average"), "W");
      Stat("wall-power", Tr("Whole PC power max"), Tr("Whole PC power average"), "W");
      Stat("cpu-clock", Tr("Processor clock max"), null, "MHz");
      if (graphicsCard)
        Stat("gpu-clock", Tr("Graphics card clock max"), null, "MHz");
      Stat("fan", Tr("Fastest fan max"), null, "RPM");
      (double _, double work) = stats("throughput");
      if (!double.IsNaN(work) && work > 0)
        rows.Add(new KeyValuePair<string, string>(Tr("Verified work average"), work.ToString("#,0", c) + " " + throughputUnit));
      rows.AddRange(averages);
      return rows;
    }

    /// <summary>
    /// The processor's configured limits for the certificate ("PL1 150 W ·
    /// PL2 225 W · IccMax 307 A", or PPT/TDC/EDC on AMD), or null.
    /// </summary>
    internal static string? LimitsText(CpuPowerLimits? limits) {
      if (limits == null)
        return null;
      CultureInfo c = CultureInfo.InvariantCulture;
      var parts = new List<string>();
      void Part(string name, float? value, string unit, bool enabled = true) {
        if (value.HasValue)
          parts.Add(name + " " + (enabled ? value.Value.ToString("0", c) + " " + unit : Tr("off")));
      }
      if (limits.IsAmd) {
        Part("PPT", limits.PptWatts, "W");
        Part("TDC", limits.TdcAmps, "A");
        Part("EDC", limits.EdcAmps, "A");
      } else {
        Part("PL1", limits.Pl1Watts, "W", limits.Pl1Enabled);
        Part("PL2", limits.Pl2Watts, "W", limits.Pl2Enabled);
        Part("IccMax", limits.CurrentLimitAmps, "A");
      }
      return parts.Count > 0 ? string.Join(" · ", parts) : null;
    }

    /// <summary>
    /// A note on why the processor's power ended where it did, from its
    /// average power and its Intel power limits: at the lowest enabled limit
    /// (at least 90 % of it), or far below every limit (under 80 %) while it
    /// spent under 5 % of the run at its thermal limit, which means
    /// something else held it back. Null otherwise, and when the run was
    /// thermally limited: the thermal note already says that.
    /// </summary>
    internal static string? LimitsNote(CpuPowerLimits? limits, double averageWatts, double thermalSeconds, double runSeconds) {
      if (limits == null || limits.IsAmd || double.IsNaN(averageWatts) || averageWatts <= 0 || runSeconds <= 0)
        return null;
      string? lowestName = null;
      float lowest = float.MaxValue;
      if (limits.Pl1Watts.HasValue && limits.Pl1Enabled && limits.Pl1Watts.Value > 0 && limits.Pl1Watts.Value < lowest) {
        lowest = limits.Pl1Watts.Value;
        lowestName = "PL1";
      }
      if (limits.Pl2Watts.HasValue && limits.Pl2Enabled && limits.Pl2Watts.Value > 0 && limits.Pl2Watts.Value < lowest) {
        lowest = limits.Pl2Watts.Value;
        lowestName = "PL2";
      }
      if (lowestName == null || thermalSeconds >= 0.05 * runSeconds)
        return null;
      CultureInfo c = CultureInfo.InvariantCulture;
      if (averageWatts >= 0.9 * lowest)
        return TrF("The processor ran at its power limit {0} for most of the run.",
          lowestName + " " + lowest.ToString("0", c) + " W");
      if (averageWatts < 0.8 * lowest)
        return TrF("The processor averaged {0}, well below its power limits ({1}) and its thermal limit: " +
          "something else held it back, such as a current limit, a turbo ratio limit or another BIOS setting. " +
          "These are the limits the processor reports; the motherboard can set lower ones that cannot be read here.",
          averageWatts.ToString("0", c) + " W", LimitsText(limits)!);
      return null;
    }

    private static StressCertificate BuildCertificate(RunState state, StressSensors? sensors, ThrottleTracker? throttle,
      SystemSnapshot system, string appVersion, DateTime issuedUtc) {
      CultureInfo c = CultureInfo.InvariantCulture;
      StressOptions o = state.Options;
      StressRun run = state.Run;
      var systemPairs = system.ToPairs();
      // The limits go right after the BIOS that sets them, so the card shows them.
      string? limitsText = LoadsCpu(o.Kind) ? LimitsText(sensors?.CpuLimits) : null;
      if (limitsText != null) {
        int bios = systemPairs.FindIndex(p => p.Key == "BIOS");
        systemPairs.Insert(bios >= 0 ? bios + 1 : systemPairs.Count,
          new KeyValuePair<string, string>(Tr("Processor limits"), limitsText));
      }
      if (!string.IsNullOrEmpty(state.Detail))
        systemPairs.Add(new KeyValuePair<string, string>(Tr("Test load"), state.Detail!));

      var results = new List<KeyValuePair<string, string>>();
      void Add(string key, string value) => results.Add(new KeyValuePair<string, string>(key, value));
      Add(Tr("Wrong results"), "0");
      Add(Tr("Windows hardware errors (WHEA)"), "0");
      foreach (KeyValuePair<string, string> extra in state.ExtraResults)
        Add(extra.Key, extra.Value);
      if (o.Kind == StressKind.CpuCoreCycle) {
        IReadOnlyList<StressCoreResult> cores = run.CoreResults();
        Add(Tr("Cores"), TrF("{0} of {1} passed, {2} each", cores.Count.ToString(c), cores.Count.ToString(c),
          StressText.Duration(CpuStressEngine.SecondsPerCore(o, cores.Count))));
      }
      results.AddRange(MeasurementRows(id => state.Get(id).Stats(), LoadsGpu(o.Kind), state.ThroughputUnit));

      var notes = new List<string>();
      // Why the processor's power ended where it did comes first: the card
      // shows the notes on one line.
      if (LoadsCpu(o.Kind)) {
        string? limitsNote = LimitsNote(sensors?.CpuLimits, state.Get("cpu-power").Stats().Average,
          throttle?.CpuThermalSeconds ?? 0, run.Elapsed.TotalSeconds);
        if (limitsNote != null)
          notes.Add(limitsNote);
      }
      if (throttle != null)
        foreach (var t in throttle.Totals())
          if (t.Seconds >= 5)
            notes.Add(ThrottleTracker.Describe(t.Device, t.Name, t.Seconds, o.Duration.TotalSeconds));
      notes.AddRange(state.Notes);

      var series = new List<StressSeries>();
      int step = 1;
      foreach (SeriesBuffer s in state.Series) {
        IReadOnlyList<float> view = s.View();
        if (view.Count == 0)
          continue;
        bool any = false;
        foreach (float v in view)
          any |= !float.IsNaN(v);
        if (!any)
          continue;
        (List<float> values, int st) = StressCertificates.Downsample(view);
        step = st;
        series.Add(new StressSeries(s.Id, s.Label, s.Id == "throughput" ? state.ThroughputUnit : s.Unit, values));
      }

      DateTime issued = new DateTime(issuedUtc.Ticks - issuedUtc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
      var cert = new StressCertificate {
        Id = StressCertificates.NewId(issued),
        IssuedUtc = issued,
        AppVersion = appVersion,
        Kind = o.Kind,
        Intensity = o.Kind == StressKind.Power ? StressIntensity.Extreme : o.Intensity,
        Duration = TimeSpan.FromSeconds(Math.Round(o.Duration.TotalSeconds)),
        Summary = CertificateSummary(o.Duration, state.CpuTemperatureMeasured, state.GpuTemperatureMeasured, state.ThermalNote),
        System = systemPairs,
        Results = results,
        Notes = notes,
        SeriesStepSeconds = step,
        Series = series,
        Experimental = StressCertificates.MethodIsExperimental
      };
      return WithChecksum(cert);
    }

    /// <summary>
    /// The certificate's summary. "No safety limit reached" only when every
    /// temperature under test was measured; otherwise it says which was not.
    /// </summary>
    internal static string CertificateSummary(TimeSpan duration, bool cpuMeasured, bool gpuMeasured, string? thermal) {
      string time = StressText.Duration(duration.TotalSeconds);
      string text = cpuMeasured && gpuMeasured
        ? TrF("No wrong results in {0} and no Windows hardware errors, and no safety limit reached.", time)
        : TrF("No wrong results in {0} and no Windows hardware errors. {1}.", time, !cpuMeasured ? CpuNotMeasured : GpuNotMeasured);
      if (thermal != null)
        text += " " + thermal;
      return text;
    }

    internal static StressCertificate WithChecksum(StressCertificate c) {
      return new StressCertificate {
        Id = c.Id, IssuedUtc = c.IssuedUtc, AppVersion = c.AppVersion, Kind = c.Kind, Intensity = c.Intensity,
        Duration = c.Duration, Summary = c.Summary, System = c.System, Results = c.Results, Notes = c.Notes,
        SeriesStepSeconds = c.SeriesStepSeconds, Series = c.Series, Experimental = c.Experimental,
        Checksum = StressCertificates.Checksum(c)
      };
    }

    private StressRunRecord Record(RunState state, StressStatus final, StressSensors? sensors, StressCertificate? certificate) {
      SystemSnapshot system = SystemSnapshot.Take(computer);
      var whea = new List<string>();
      string? memoryError = state.Run.FirstMemoryError;
      foreach (StressEvent e in final.Events) {
        if (e.Kind == "whea" && whea.Count < 10)
          whea.Add(e.Message);
      }
      var failed = new List<string>();
      foreach (StressCoreResult c in final.CoreResults)
        if (c.State == StressCoreState.Failed)
          failed.Add(c.Label);
      double? Max(string id) {
        double m = state.Get(id).Stats().Max;
        return double.IsNaN(m) ? null : Math.Round(m, 1);
      }
      return new StressRunRecord {
        StartedUtc = new DateTime(state.StartedUtc.Ticks - state.StartedUtc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc),
        Kind = state.Options.Kind,
        Intensity = state.Options.Kind == StressKind.Power ? StressIntensity.Extreme : state.Options.Intensity,
        PlannedDuration = state.Options.Duration,
        ActualDuration = TimeSpan.FromSeconds(Math.Round(final.Elapsed.TotalSeconds)),
        Outcome = final.Outcome,
        Message = final.Message,
        Errors = final.Errors,
        WheaErrors = final.WheaErrors,
        WheaDetails = whea,
        FailedCores = failed,
        FirstMemoryError = memoryError,
        CpuTemperatureMax = Max("cpu-temp"),
        GpuTemperatureMax = LoadsGpu(state.Options.Kind) ? Max("gpu-temp") : null,
        CpuPowerMax = Max("cpu-power"),
        GpuPowerMax = LoadsGpu(state.Options.Kind) ? Max("gpu-power") : null,
        AppVersion = AppVersion(),
        CpuName = sensors?.CpuName is { Length: > 0 } n ? n : system.Cpu,
        GpuName = LoadsGpu(state.Options.Kind) ? sensors?.GpuName : null,
        BiosVersion = system.Bios,
        MemorySpeed = system.MemorySpeed,
        CertificateId = certificate?.Id
      };
    }

    // ---- benchmarks -------------------------------------------------------------------

    /// <summary>A quick benchmark of about a minute: CPU single/multi, memory bandwidth and latency, and the graphics card's FP32 throughput when there is one.</summary>
    public Task<BenchmarkResult> RunBenchmarkAsync(IProgress<string>? progress, CancellationToken cancellation) {
      if (Maintenance.SafeMode.IsActive)
        return Task.FromException<BenchmarkResult>(new InvalidOperationException(Maintenance.SafeMode.StressBlocked));
      lock (sync) {
        if (current != null)
          return Task.FromException<BenchmarkResult>(new InvalidOperationException("A stability test is running."));
        if (Interlocked.CompareExchange(ref benchmarkRunning, 1, 0) != 0)
          return Task.FromException<BenchmarkResult>(new InvalidOperationException("A benchmark is already running."));
      }
      CancellationToken benchmarkToken = cancellation;
      // Not started with the token: a task cancelled before it runs never
      // runs its finally, which would leave the benchmark marked as running.
      return Task.Factory.StartNew(() => {
        try {
          cancellation.ThrowIfCancellationRequested();
          // The processor phases load every core: the temperature safety
          // stop watches them as it does a stability test.
          using var guard = new BenchmarkSafetyGuard(computer, cancellation, SampleInterval);
          benchmarkToken = guard.Token;
          var runner = new BenchmarkRunner();
          string cpuName = SystemSnapshot.Take(computer).Cpu;
          BenchmarkResult result;
          try {
            result = runner.Run(progress, guard.Token, MeasureGpu, cpuName, AppVersion());
          } catch (OperationCanceledException) when (guard.StopReason != null) {
            throw new InvalidOperationException(guard.StopReason);
          }
          benchmarks.Add(result);
          return result;
        } finally {
          Interlocked.Exchange(ref benchmarkRunning, 0);
        }
      }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

      (double?, string?) MeasureGpu() {
        List<GpuAdapterInfo> list;
        try {
          list = adapters.Value;
        } catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) {
          return (null, null);
        }
        // The card with the most dedicated video memory: a discrete card, not integrated graphics listed first.
        GpuAdapterInfo? chosen = GpuStressEngine.ChooseBenchmarkAdapter(list);
        if (chosen == null)
          return (null, null);
        try {
          using var gpu = new GpuStressEngine();
          gpu.Open(chosen.DxgiIndex);
          return (gpu.MeasureGflops(TimeSpan.FromSeconds(4), benchmarkToken), chosen.Name);
        } catch (Exception ex) when (ex is D3D11Exception || ex is DllNotFoundException || ex is OutOfMemoryException) {
          return (null, chosen.Name);
        }
      }
    }

    /// <summary>A storage benchmark with a temporary test file on <paramref name="volume"/> (deleted afterwards). The size is clamped to 256 MiB – 4 GiB.</summary>
    public Task<DriveBenchmarkResult> RunDriveBenchmarkAsync(string volume, long testFileBytes,
      IProgress<string>? progress, CancellationToken cancellation) {
      if (string.IsNullOrWhiteSpace(volume))
        return Task.FromException<DriveBenchmarkResult>(new ArgumentException("A volume is required.", nameof(volume)));
      if (Maintenance.SafeMode.IsActive)
        return Task.FromException<DriveBenchmarkResult>(new InvalidOperationException(Maintenance.SafeMode.StressBlocked));
      long size = DriveMath.ClampFileSize(testFileBytes);
      return Task.Run(async () => {
        string? model = null;
        try {
          model = DriveBenchmark.DriveModel(volume);
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) {
        }
        DriveBenchmarkResult result = await new DriveBenchmark().RunAsync(volume, DriveBenchmark.FolderFor(volume), size,
          progress, cancellation, model ?? volume).ConfigureAwait(false);
        if (result.Problem == null)
          benchmarks.Add(result);
        return result;
      }, cancellation);
    }

    /// <summary>Past benchmarks, oldest first.</summary>
    public IReadOnlyList<BenchmarkResult> BenchmarkHistory => benchmarks.Benchmarks;
    public IReadOnlyList<DriveBenchmarkResult> DriveBenchmarkHistory => benchmarks.Drives;

    /// <summary>Every finished stability run on this PC, oldest first (at most 1000).</summary>
    public IReadOnlyList<StressRunRecord> RunHistory => history.Runs;

    /// <summary>Certificates issued on this PC, newest first.</summary>
    public IReadOnlyList<StressCertificate> Certificates {
      get {
        lock (sync) {
          certificates ??= StressCertificates.Load(Path.Combine(DataDirectory, CertificatesFolder));
          return certificates.ToArray();
        }
      }
    }

    /// <summary>Checks a certificate file's checksum: true when unchanged. Takes the .json or the .html copy (a .png is checked through the .json next to it).</summary>
    public static bool VerifyCertificate(string path) {
      return StressCertificates.VerifyFile(path);
    }

    /// <summary>The self-contained HTML page for a certificate (the same as the saved .html).</summary>
    public static string CertificateHtml(StressCertificate certificate) => StressCertificates.Html(certificate);

    /// <summary>The title of the English image drawn when the window cannot draw one.</summary>
    public static string CertificateEnglishTitle(StressCertificate certificate) => StressCertificates.EnglishTitle(certificate);

    /// <summary>What "experimental" means for stability tests and their certificates.</summary>
    public static string ExperimentalNote => StressCertificates.ExperimentalNote;

    public void Dispose() {
      Stop();
      Thread? t;
      lock (sync)
        t = coordinator;
      t?.Join(TimeSpan.FromSeconds(15));
    }
  }
}
