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
using OpenHardwareMonitor.Collections;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Health;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  internal sealed class SimSensor : ISensor {

    public SimSensor(SimHardware hardware, string name, SensorType type, int index) {
      Hardware = hardware;
      Name = name;
      DefaultName = name;
      SensorType = type;
      Index = index;
      Identifier = new Identifier(hardware.Identifier, type.ToString().ToLowerInvariant(),
        index.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public IHardware Hardware { get; }
    public SensorType SensorType { get; }
    public Identifier Identifier { get; }
    /// <summary>As the user renamed it; <see cref="DefaultName"/> keeps the hardware's name.</summary>
    public string Name { get; set; }
    public string DefaultName { get; }
    public int Index { get; }
    public bool IsDefaultHidden { get { return false; } }
    public IReadOnlyArray<IParameter> Parameters { get { return null!; } }
    public float? Value { get; set; }
    public float? Min { get { return null; } }
    public float? Max { get { return null; } }
    public void ResetMin() { }
    public void ResetMax() { }
    public IEnumerable<SensorValue> Values { get { return Array.Empty<SensorValue>(); } }
    public IControl Control { get { return null!; } }
    public void Accept(IVisitor visitor) { visitor.VisitSensor(this); }
    public void Traverse(IVisitor visitor) { }
  }

  internal sealed class SimHardware : IHardware {
    private readonly List<ISensor> sensors = new List<ISensor>();
    private ISensor[] array = Array.Empty<ISensor>();
    private readonly List<IHardware> children = new List<IHardware>();

    public SimHardware(string name, HardwareType type, params string[] id) {
      Name = name;
      HardwareType = type;
      Identifier = new Identifier(id);
    }

    public string Name { get; set; }
    public Identifier Identifier { get; }
    public HardwareType HardwareType { get; }
    public string GetReport() { return ""; }
    public void Update() { }
    public IHardware[] SubHardware { get { return children.ToArray(); } }
    public IHardware Parent { get { return null!; } }
    public ISensor[] Sensors { get { return array; } }
#pragma warning disable CS0067
    public event SensorEventHandler? SensorAdded;
    public event SensorEventHandler? SensorRemoved;
#pragma warning restore CS0067

    public SimSensor Add(string name, SensorType type) {
      int index = 0;
      foreach (ISensor s in sensors)
        if (s.SensorType == type)
          index++;
      SimSensor sensor = new SimSensor(this, name, type, index);
      sensors.Add(sensor);
      array = sensors.ToArray();
      return sensor;
    }

    public void Remove(ISensor sensor) {
      sensors.Remove(sensor);
      array = sensors.ToArray();
    }

    public void Accept(IVisitor visitor) { visitor.VisitHardware(this); }

    public void Traverse(IVisitor visitor) {
      foreach (ISensor sensor in array)
        sensor.Accept(visitor);
      foreach (IHardware child in children)
        child.Accept(visitor);
    }
  }

  internal sealed class SimComputer : IComputer {
    private IHardware[] array = Array.Empty<IHardware>();
    private readonly List<IHardware> hardware = new List<IHardware>();

    public IHardware[] Hardware { get { return array; } }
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

    public void Add(IHardware item) {
      if (!hardware.Contains(item))
        hardware.Add(item);
      array = hardware.ToArray();
    }

    public void Remove(IHardware item) {
      hardware.Remove(item);
      array = hardware.ToArray();
    }

    public void Accept(IVisitor visitor) { visitor.VisitComputer(this); }

    public void Traverse(IVisitor visitor) {
      foreach (IHardware item in array)
        item.Accept(visitor);
    }
  }

  /// <summary>What the simulated user does for a while.</summary>
  internal enum Activity { Idle, Light, Gaming, Render }

  /// <summary>
  /// A simulated desktop PC with the owner's layout (i7-14700KF with a tower
  /// cooler, RTX 3070 with zero-RPM fans, NVMe, an ITE board with System 1,
  /// System 2, PCH and VRM sensors), driven by a room temperature with
  /// seasons, daily cycles and weather, a fan curve on each cooler, and a
  /// daily routine of idle, browsing, gaming and rendering. Temperatures
  /// follow first-order lags toward their equilibrium, with sensor jitter.
  /// Degradations are knobs on the cooler: resistance factors, offsets
  /// (contact), fan airflow efficiency and fan speed per duty.
  /// </summary>
  internal sealed class SimPc {

    public readonly SimComputer Computer = new SimComputer();
    public readonly SimHardware Cpu = new SimHardware("Intel Core i7-14700KF", HardwareType.CPU, "intelcpu", "0");
    public readonly SimHardware Gpu = new SimHardware("NVIDIA GeForce RTX 3070", HardwareType.GpuNvidia, "nvidiagpu", "0");
    public readonly SimHardware Board = new SimHardware("ITE IT8689E", HardwareType.SuperIO, "lpc", "it8689e", "0");
    public readonly SimHardware Drive = new SimHardware("Samsung SSD 990 PRO 2TB", HardwareType.HDD, "nvme", "0");

    public SimSensor CpuTemp = null!, CpuLoad = null!, CpuPower = null!;
    public SimSensor GpuTemp = null!, GpuLoad = null!, GpuPower = null!, GpuFan = null!, GpuDuty = null!;
    public SimSensor? System1, System2;
    public SimSensor BoardCpu = null!, Pch = null!, Pcie = null!, Vrm = null!, CpuFan = null!, CpuDuty = null!, SysFan = null!;
    public SimSensor DriveTemp = null!;

    // ---- knobs --------------------------------------------------------------------

    /// <summary>Room temperature: mean and half the seasonal swing (18 to 28 °C by default).</summary>
    public double SeasonMean = 23, SeasonAmplitude = 5;
    public double WeatherSigma = 1.5;
    public double DayCycle = 1.5;

    /// <summary>
    /// Day-to-day error of the room sensor, °C: where it sits on the board,
    /// how the case air mixes that day (doors open, a fan on the desk).
    /// </summary>
    public double AmbientNoise = 0.8;
    private double ambientError;

    /// <summary>Per simulated day index: multiplies the CPU cooler's thermal resistance.</summary>
    public Func<int, double> CpuResistance = _ => 1;

    /// <summary>Per day: °C added between die and cooler (contact, paste).</summary>
    public Func<int, double> CpuContact = _ => 0;

    /// <summary>Per day: how much air the CPU fan moves per RPM (a clogged radiator lowers it).</summary>
    public Func<int, double> CpuAirflow = _ => 1;

    /// <summary>Per day: RPM per % duty (a worn bearing lowers it).</summary>
    public Func<int, double> CpuFanHealth = _ => 1;

    public Func<int, double> GpuResistance = _ => 1;
    public Func<int, double> GpuHotSpotFactor = _ => 1;

    /// <summary>Per day: multiplies CPU power under heavy work (heavier instructions).</summary>
    public Func<int, double> RenderPower = _ => 1;

    /// <summary>Per day: CPU load while gaming.</summary>
    public Func<int, double> GamingCpuLoad = _ => 38;

    /// <summary>Per day: the share of the session spent on each activity (idle, light, gaming, render).</summary>
    public Func<int, double[]> Mix = _ => new[] { 0.35, 0.35, 0.15, 0.15 };

    /// <summary>The CPU fan curve: % duty per °C above 45 °C.</summary>
    public double CpuCurveSlope = 1.6;

    /// <summary>
    /// When set, the CPU fan is driven by a controller that holds this
    /// temperature (as fan software with a target does) instead of the curve.
    /// </summary>
    public double CpuFanTarget = double.NaN;
    private double cpuDutyState = 30;

    // ---- state --------------------------------------------------------------------

    private readonly Random random;
    private double caseAir = double.NaN, cpuT, gpuT, driveT, vrmT, pchT, cpuRpm, gpuRpm;
    private double weather;
    private int weatherDay = int.MinValue;
    public Activity Activity;
    private double activityEnds;

    public SimPc(int seed, bool ambientSensors = true) {
      random = new Random(seed);
      CpuTemp = Cpu.Add("CPU Package", SensorType.Temperature);
      Cpu.Add("CPU Core Max", SensorType.Temperature);
      CpuLoad = Cpu.Add("CPU Total", SensorType.Load);
      CpuPower = Cpu.Add("CPU Package", SensorType.Power);
      GpuTemp = Gpu.Add("GPU Core", SensorType.Temperature);
      GpuLoad = Gpu.Add("GPU Core", SensorType.Load);
      GpuPower = Gpu.Add("GPU Power", SensorType.Power);
      Gpu.Add("GPU Power Limit", SensorType.Power).Value = 220;
      GpuFan = Gpu.Add("GPU", SensorType.Fan);
      GpuDuty = Gpu.Add("GPU Fan", SensorType.Control);
      if (ambientSensors)
        System1 = Board.Add("System 1", SensorType.Temperature);
      Pch = Board.Add("PCH", SensorType.Temperature);
      BoardCpu = Board.Add("CPU", SensorType.Temperature);
      Pcie = Board.Add("PCIEX16", SensorType.Temperature);
      Vrm = Board.Add("VRM MOS", SensorType.Temperature);
      if (ambientSensors)
        System2 = Board.Add("System 2", SensorType.Temperature);
      CpuFan = Board.Add("CPU Fan", SensorType.Fan);
      SysFan = Board.Add("System Fan #1", SensorType.Fan);
      CpuDuty = Board.Add("CPU Fan", SensorType.Control);
      DriveTemp = Drive.Add("Temperature", SensorType.Temperature);
      Computer.Add(Cpu);
      Computer.Add(Gpu);
      Computer.Add(Board);
      Computer.Add(Drive);
    }

    private double Gauss() {
      double u1 = 1 - random.NextDouble(), u2 = random.NextDouble();
      return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    public double Room(DateTime utc, int day) {
      if (day != weatherDay) {
        // Weather: day-to-day persistence.
        weather = weatherDay == int.MinValue ? 0 : 0.7 * weather + WeatherSigma * Math.Sqrt(1 - 0.49) * Gauss();
        weatherDay = day;
        ambientError = AmbientNoise * Gauss();
      }
      double season = -Math.Cos(2 * Math.PI * (utc.DayOfYear - 15) / 365.25);
      double daily = Math.Sin(2 * Math.PI * (utc.TimeOfDay.TotalHours - 9) / 24);
      return SeasonMean + SeasonAmplitude * season + DayCycle * daily + weather;
    }

    private static double Lag(double value, double target, double dt, double tau) {
      if (double.IsNaN(value))
        return target;
      return target + (value - target) * Math.Exp(-dt / tau);
    }

    /// <summary>Starts a session (after the PC was off): temperatures start near the room.</summary>
    public void PowerOn(DateTime utc, int day) {
      double room = Room(utc, day);
      caseAir = room + 1;
      cpuT = gpuT = driveT = vrmT = pchT = room + 2;
      cpuRpm = 540;
      gpuRpm = 0;
      activityEnds = 0;
    }

    /// <summary>Advances the physics by <paramref name="dt"/> seconds and writes the sensors.</summary>
    public void Step(DateTime utc, int day, double dt, double sessionSeconds) {
      if (sessionSeconds >= activityEnds) {
        double[] mix = Mix(day);
        double pick = random.NextDouble(), sum = 0;
        Activity = Activity.Render;
        for (int i = 0; i < mix.Length; i++) {
          sum += mix[i];
          if (pick < sum) {
            Activity = (Activity)i;
            break;
          }
        }
        activityEnds = sessionSeconds + 600 + random.NextDouble() * 4800;
      }

      double cpuLoad, gpuLoad, cpuPowerPerLoad = 1.9;
      switch (Activity) {
        case Activity.Idle:
          // Background work: mostly 1-3 %, sometimes a spike.
          cpuLoad = 1 + random.NextDouble() * 2.5 + (random.NextDouble() < 0.03 ? 25 : 0);
          gpuLoad = random.NextDouble() * 3;
          break;
        case Activity.Light:
          cpuLoad = 10 + random.NextDouble() * 12;
          gpuLoad = 6 + random.NextDouble() * 10;
          break;
        case Activity.Gaming:
          cpuLoad = GamingCpuLoad(day) + random.NextDouble() * 8 - 4;
          gpuLoad = 93 + random.NextDouble() * 6;
          cpuPowerPerLoad = 1.7;
          break;
        default:
          cpuLoad = 100;
          gpuLoad = 2 + random.NextDouble() * 3;
          cpuPowerPerLoad = 1.95 * RenderPower(day);
          break;
      }
      double cpuPower = (9 + cpuLoad * cpuPowerPerLoad) * (1 + 0.03 * Gauss());
      double gpuPower = (16 + gpuLoad * 2.1) * (1 + 0.03 * Gauss());

      double room = Room(utc, day);
      caseAir = Lag(caseAir, room + 2 + 0.012 * cpuPower + 0.018 * gpuPower, dt, 600);

      // CPU cooler: a steady-state resistance that falls with airflow.
      double airflow = Math.Min(1, cpuRpm / 1800 * CpuAirflow(day));
      double resistance = 0.21 * CpuResistance(day) * (1.5 - 0.5 * airflow);
      double cpuTarget = caseAir + 7 + CpuContact(day) + resistance * cpuPower;
      cpuT = Lag(cpuT, cpuTarget, dt, 25);
      double cpuDuty;
      if (double.IsNaN(CpuFanTarget)) {
        cpuDuty = Math.Max(30, Math.Min(100, 30 + (cpuT - 45) * CpuCurveSlope));
      } else {
        cpuDutyState = Math.Max(30, Math.Min(100, cpuDutyState + (cpuT - CpuFanTarget) * 0.4 * dt / 10));
        cpuDuty = cpuDutyState;
      }
      cpuRpm = Lag(cpuRpm, cpuDuty / 100 * 1800 * CpuFanHealth(day), dt, 8);

      // Graphics card: zero-RPM below 55 °C (on at 58, off at 50).
      double gpuDuty = gpuT > 58 || (gpuRpm > 0 && gpuT > 50)
        ? Math.Max(30, Math.Min(100, 30 + (gpuT - 55) * 2.5)) : 0;
      double gpuAir = gpuDuty <= 0 ? 0 : Math.Min(1, gpuDuty / 100 + 0.2);
      double gpuResistance = 0.16 * GpuResistance(day) * (1.6 - 0.6 * gpuAir);
      gpuT = Lag(gpuT, caseAir + 4 + gpuResistance * gpuPower, dt, 90);
      gpuRpm = gpuDuty <= 0 ? 0 : Lag(gpuRpm, gpuDuty * 30, dt, 5);

      driveT = Lag(driveT, caseAir + 7 + 0.016 * gpuPower + 0.008 * cpuPower, dt, 300);
      vrmT = Lag(vrmT, caseAir + 5 + 0.11 * cpuPower, dt, 150);
      pchT = Lag(pchT, caseAir + 11 + 0.02 * gpuPower, dt, 400);

      CpuTemp.Value = (float)(cpuT + 1.2 * Gauss());
      CpuLoad.Value = (float)Math.Min(100, cpuLoad);
      CpuPower.Value = (float)cpuPower;
      GpuTemp.Value = (float)Math.Round(gpuT + 0.3 * Gauss());
      GpuLoad.Value = (float)gpuLoad;
      GpuPower.Value = (float)gpuPower;
      GpuFan.Value = (float)Math.Round(gpuRpm);
      GpuDuty.Value = (float)gpuDuty;
      if (System1 != null)
        System1.Value = (float)Math.Round(caseAir + ambientError, 1);
      if (System2 != null)
        System2.Value = (float)Math.Round(caseAir + ambientError + 2.5, 1);
      Pch.Value = (float)Math.Round(pchT);
      BoardCpu.Value = (float)Math.Round(cpuT - 8);
      Pcie.Value = (float)Math.Round(caseAir + 3 + 0.04 * gpuPower);
      Vrm.Value = (float)Math.Round(vrmT);
      CpuFan.Value = (float)Math.Round(cpuRpm + 8 * Gauss());
      CpuDuty.Value = (float)cpuDuty;
      SysFan.Value = 900;
      DriveTemp.Value = (float)Math.Round(driveT);
      if (GpuHotSpot != null)
        GpuHotSpot.Value = (float)Math.Round(gpuT + (6 + 0.05 * gpuPower) * GpuHotSpotFactor(day) + 0.4 * Gauss());
    }

    public SimSensor? GpuHotSpot;

    public void AddHotSpot() {
      GpuHotSpot = Gpu.Add("GPU Hot Spot", SensorType.Temperature);
    }
  }

  /// <summary>Runs a <see cref="SimPc"/> through days with the engine on an injected clock.</summary>
  internal sealed class CoolingSimulation : IDisposable {

    public const double Step = 10;

    public readonly SimPc Pc;
    public CoolingHealthService Service;
    public readonly string Directory;
    public readonly TimeZoneInfo Zone;
    public DateTime Now;
    public int Day;

    /// <summary>The verdict per component after each simulated day.</summary>
    public readonly List<(int Day, CoolingReport Report)> Reports = new List<(int, CoolingReport)>();

    /// <summary>Per day: the session hours (local), or null to stay off.</summary>
    public Func<int, (double Start, double End)?> Session = _ => (8, 23);

    /// <summary>Called before each day; for knobs that change hardware or the clock.</summary>
    public Action<int>? BeforeDay;

    /// <summary>Called for every step; return false to skip sampling (the app was not running).</summary>
    public Func<DateTime, bool>? Running;

    public CoolingSimulation(SimPc pc, DateTime start, TimeZoneInfo? zone = null, string? directory = null) {
      Pc = pc;
      Zone = zone ?? TimeZoneInfo.Utc;
      Now = start;
      Directory = directory ?? Path.Combine(Path.GetTempPath(), "ohm-cooling-tests", Guid.NewGuid().ToString("N"));
      Service = Create();
    }

    /// <summary>Shifts what the engine's clock says from the simulated time (a wrong clock, a correction).</summary>
    public Func<DateTime, TimeSpan>? ClockOffset;

    private CoolingHealthService Create() {
      return new CoolingHealthService(Pc.Computer, Settings, Directory,
        () => ClockOffset == null ? Now : Now + ClockOffset(Now), Zone);
    }

    public readonly FanTestSettings Settings = new FanTestSettings();

    /// <summary>Saves, then continues with a new service that loads the file, like an application restart.</summary>
    public void Restart() {
      Assert.True(Service.Save());
      Service = Create();
      Service.Load();
      Assert.Null(Service.LoadProblem);
    }

    public DateTime LocalDate(DateTime utc) {
      return TimeZoneInfo.ConvertTimeFromUtc(utc, Zone).Date;
    }

    /// <summary>Simulates <paramref name="days"/> days, evaluating at the end of each.</summary>
    public void Run(int days) {
      for (int i = 0; i < days; i++) {
        BeforeDay?.Invoke(Day);
        DateTime date = LocalDate(Now);
        (double Start, double End)? session = Session(Day);
        if (session.HasValue) {
          DateTime start = TimeZoneInfo.ConvertTimeToUtc(date.AddHours(session.Value.Start), Zone);
          DateTime end = TimeZoneInfo.ConvertTimeToUtc(date.AddHours(session.Value.End), Zone);
          if (start > Now)
            Now = start;
          Pc.PowerOn(Now, Day);
          double elapsed = 0;
          while (Now < end) {
            Pc.Step(Now, Day, Step, elapsed);
            if (Running == null || Running(Now))
              Service.Sample();
            Now = Now.AddSeconds(Step);
            elapsed += Step;
          }
        }
        // To the next local midnight, then evaluate the finished day.
        Now = TimeZoneInfo.ConvertTimeToUtc(date.AddDays(1).AddMinutes(1), Zone);
        Service.Sample();
        Reports.Add((Day, Service.Maintain()));
        Day++;
      }
    }

    public CoolingReport Last {
      get { return Reports[Reports.Count - 1].Report; }
    }

    /// <summary>The first day a component reached at least <paramref name="verdict"/>, or -1.</summary>
    public int FirstDay(string idPrefix, CoolingVerdict verdict) {
      foreach ((int day, CoolingReport report) in Reports)
        foreach (ComponentHealth c in report.Components)
          if (c.Id.StartsWith(idPrefix, StringComparison.Ordinal) && c.Verdict >= verdict && verdict != CoolingVerdict.Learning)
            return day;
      return -1;
    }

    /// <summary>Every (day, component, verdict) at Watch or worse.</summary>
    public List<string> Alarms() {
      List<string> alarms = new List<string>();
      foreach ((int day, CoolingReport report) in Reports)
        foreach (ComponentHealth c in report.Components)
          if (c.Verdict >= CoolingVerdict.Watch)
            alarms.Add("day " + day + ": " + c.Id + " " + c.Verdict + " - " + c.Summary +
              (c.Findings.Count > 0 ? " | " + c.Findings[0].Message : ""));
      return alarms;
    }

    public void Dispose() {
      try {
        if (System.IO.Directory.Exists(Directory))
          System.IO.Directory.Delete(Directory, true);
      } catch (IOException) {
      } catch (UnauthorizedAccessException) {
      }
    }
  }
}
