/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Widgets {

  /// <summary>The state colour of a reading (colour means state, never decoration).</summary>
  public enum WidgetTone { Normal, Warm, Hot }

  /// <summary>Energy values that are not sensors: what the energy engine knows about prices.</summary>
  public readonly struct WidgetEnergy {
    public WidgetEnergy(double? costPerHour, double? costToday, string? currency) {
      CostPerHour = costPerHour;
      CostToday = costToday;
      Currency = currency;
    }

    public double? CostPerHour { get; }
    public double? CostToday { get; }
    /// <summary>"€", "$"; null without a price.</summary>
    public string? Currency { get; }
  }

  /// <summary>One line of a card: a caption on the left, a reading on the right, maybe a meter.</summary>
  public sealed class WidgetRow {

    internal enum Source { Sensor, MaxOf, FreePercent, CostPerHour, CostToday, Heading }

    public string Label { get; internal set; } = "";
    public bool Heading { get; internal set; }
    public CachedRowText Value { get; } = new CachedRowText();
    /// <summary>0 to 1 for a meter, null for none.</summary>
    public float? Fraction { get; internal set; }
    public bool HasMeter { get; internal set; }
    public WidgetTone Tone { get; internal set; }
    /// <summary>Hidden while it has no value (prices before one is set).</summary>
    public bool Shown { get; internal set; } = true;

    internal Source From;
    internal ISensor? Sensor;
    internal ISensor[]? Sensors;
    internal WidgetUnit Unit;
    internal float Warm = float.NaN, Hot = float.NaN;
    internal bool Optional;
    internal int FractionKey = -1;
  }

  /// <summary>
  /// The last minute or so of one reading, oldest first, in a fixed ring:
  /// pushing a sample never allocates.
  /// </summary>
  public sealed class SparkSeries {

    public const int Capacity = 60;

    private readonly float[] values = new float[Capacity];
    private int head;

    public SparkSeries(float floor) {
      Floor = floor;
    }

    public int Count { get; private set; }

    /// <summary>The smallest vertical range drawn, so noise does not read as drama.</summary>
    public float Floor { get; }

    /// <summary>The i-th sample, 0 the oldest.</summary>
    public float this[int index] {
      get { return values[(head - Count + index + Capacity * 2) % Capacity]; }
    }

    public float Newest {
      get { return Count == 0 ? float.NaN : this[Count - 1]; }
    }

    /// <summary>Adds a sample; true when it differs from the previous one by a visible amount.</summary>
    public bool Push(float value) {
      float previous = Newest;
      values[head] = value;
      head = (head + 1) % Capacity;
      if (Count < Capacity)
        Count++;
      return float.IsNaN(previous) || Math.Abs(previous - value) > Floor / 200f || Count < Capacity;
    }

    public void Clear() {
      Count = 0;
      head = 0;
    }

    /// <summary>The range to draw: the samples' min and max, widened to at least <see cref="Floor"/>.</summary>
    public void Range(out float min, out float max) {
      min = float.MaxValue;
      max = float.MinValue;
      for (int i = 0; i < Count; i++) {
        float v = this[i];
        if (v < min) min = v;
        if (v > max) max = v;
      }
      if (Count == 0) {
        min = 0;
        max = Floor;
        return;
      }
      if (max - min < Floor) {
        float mid = (max + min) / 2;
        min = Math.Max(0, mid - Floor / 2);
        max = min + Floor;
      }
    }
  }

  /// <summary>
  /// Binds a widget to the sensors it shows and turns their values into
  /// cached text each update. Knows nothing of windows or drawing, so it can
  /// be tested with fake hardware. <see cref="Update"/> reports whether
  /// anything visible changed; the window repaints only then.
  /// </summary>
  public sealed class WidgetFeed {

    private static readonly string[] CpuTemperatures = {
      "CPU Package", "Core (Tctl/Tdie)", "CPU Tctl", "Core (Tctl)", "Tctl", "Tdie", "CPU Core Max", "Core Max" };
    private static readonly string[] CpuPowers = { "CPU Package", "Package", "CPU PPT" };
    private static readonly string[] GpuTemperatures = { "GPU Core", "GPU", "GPU Package", "GPU Temperature", "GPU Edge" };
    private static readonly string[] GpuHotSpots = { "GPU Hot Spot", "GPU Hotspot", "GPU Junction", "Hot Spot" };
    private static readonly string[] GpuLoads = { "GPU Core", "D3D 3D", "GPU" };
    private static readonly string[] GpuPowers = { "GPU Power", "GPU Package", "GPU PPT", "GPU Total", "GPU Board Power" };
    private static readonly string[] DriveTemperatures = {
      "Temperature", "Composite Temperature", "Drive Temperature", "Airflow Temperature" };
    private static readonly string[] DriveActivity = { "Total Activity", "Activity" };

    private readonly List<WidgetRow> rows = new List<WidgetRow>();
    private ISensor? heroSensor, heroFallback;
    private WidgetUnit heroUnit, heroFallbackUnit;
    private string heroLabel = "", heroFallbackLabel = "";
    private float heroWarm = float.NaN, heroHot = float.NaN;
    private bool usingFallback;
    private ISensor? sparkSensor, spark2Sensor;
    private bool fahrenheit;

    public WidgetFeed(WidgetConfig config) {
      Config = config;
      Badge = WidgetConfig.Badge(config.Kind);
      Title = WidgetConfig.KindName(config.Kind);
    }

    public WidgetConfig Config { get; }
    public string Badge { get; private set; }
    public string Title { get; private set; }

    /// <summary>Set when there is nothing to show, with the reason ("No graphics card found.").</summary>
    public string? EmptyText { get; private set; }

    public string HeroLabel { get; private set; } = "";
    public CachedReading Hero { get; } = new CachedReading();
    public WidgetTone HeroTone { get; private set; }
    public bool HasHero { get; private set; }

    public SparkSeries? Spark { get; private set; }
    /// <summary>A second, fainter line (upload on the network card).</summary>
    public SparkSeries? Spark2 { get; private set; }

    public IReadOnlyList<WidgetRow> Rows {
      get { return rows; }
    }

    /// <summary>Changes when anything drawn into the card's static layer changes (labels, which rows, headline caption).</summary>
    public int LayoutVersion { get; private set; }

    /// <summary>The rows shown: every row that is <see cref="WidgetRow.Shown"/>, up to the size's limit (all for Sensors).</summary>
    public int VisibleRowCount(out int headings) {
      headings = 0;
      int count = 0;
      int limit = Config.Kind == WidgetKind.Custom ? int.MaxValue : WidgetLayout.MaxRows(Config.Size);
      foreach (WidgetRow row in rows) {
        if (!row.Shown)
          continue;
        if (row.Heading)
          headings++;
        else if (count < limit)
          count++;
      }
      return count;
    }

    // ---- binding ------------------------------------------------------------------

    private static IEnumerable<ISensor> AllSensors(IHardware hardware) {
      foreach (ISensor sensor in hardware.Sensors)
        yield return sensor;
      foreach (IHardware sub in hardware.SubHardware)
        foreach (ISensor sensor in AllSensors(sub))
          yield return sensor;
    }

    private static void Flatten(IHardware hardware, List<IHardware> all) {
      all.Add(hardware);
      foreach (IHardware sub in hardware.SubHardware)
        Flatten(sub, all);
    }

    private static bool IsGpu(HardwareType type) {
      return type == HardwareType.GpuNvidia || type == HardwareType.GpuAti || type == HardwareType.GpuIntel;
    }

    /// <summary>Whether a top-level device can feed a widget of this kind.</summary>
    public static bool Fits(WidgetKind kind, IHardware hardware) {
      switch (kind) {
        case WidgetKind.Cpu: return hardware.HardwareType == HardwareType.CPU;
        case WidgetKind.Gpu: return IsGpu(hardware.HardwareType);
        case WidgetKind.Memory: return hardware.HardwareType == HardwareType.RAM && hardware.Parent == null &&
          Pick(new List<ISensor>(AllSensors(hardware)), SensorType.Load, "Memory") != null;
        case WidgetKind.Disk: return hardware.HardwareType == HardwareType.HDD;
        case WidgetKind.Network: return hardware.HardwareType == HardwareType.Network;
        case WidgetKind.Power: return hardware.HardwareType == HardwareType.PowerMonitor &&
          hardware.Identifier.ToString() == "/pc";
        default: return false;
      }
    }

    /// <summary>The device a widget of this kind shows by default, or null.</summary>
    public static IHardware? DefaultHardware(WidgetKind kind, IReadOnlyList<IHardware> roots) {
      IHardware? best = null;
      double bestScore = double.MinValue;
      foreach (IHardware hardware in roots) {
        if (!Fits(kind, hardware))
          continue;
        double score = 0;
        if (kind == WidgetKind.Gpu) {
          // A graphics card before integrated graphics.
          score = hardware.HardwareType == HardwareType.GpuIntel ? 0 : 1;
        } else if (kind == WidgetKind.Network) {
          // The adapter that carried the most traffic.
          foreach (ISensor sensor in hardware.Sensors)
            if (sensor.SensorType == SensorType.Data && sensor.Value.HasValue)
              score += sensor.Value.Value;
        }
        if (score > bestScore) {
          bestScore = score;
          best = hardware;
        }
      }
      return best;
    }

    private static ISensor? Pick(List<ISensor> sensors, SensorType type, params string[] names) {
      foreach (string name in names)
        foreach (ISensor sensor in sensors)
          if (sensor.SensorType == type && string.Equals(sensor.DefaultName, name, StringComparison.OrdinalIgnoreCase))
            return sensor;
      return null;
    }

    private static ISensor? First(List<ISensor> sensors, SensorType type) {
      foreach (ISensor sensor in sensors)
        if (sensor.SensorType == type)
          return sensor;
      return null;
    }

    private WidgetRow AddRow(string label, ISensor? sensor, WidgetUnit unit, bool meter = false,
      float warm = float.NaN, float hot = float.NaN) {
      WidgetRow row = new WidgetRow {
        Label = label, Sensor = sensor, Unit = unit, HasMeter = meter, Warm = warm, Hot = hot,
        From = WidgetRow.Source.Sensor
      };
      rows.Add(row);
      return row;
    }

    private void SetHero(string label, ISensor? sensor, WidgetUnit unit, float warm = float.NaN,
      float hot = float.NaN) {
      heroLabel = label;
      heroSensor = sensor;
      heroUnit = unit;
      heroWarm = warm;
      heroHot = hot;
    }

    private void SetHeroFallback(string label, ISensor? sensor, WidgetUnit unit) {
      heroFallbackLabel = label;
      heroFallback = sensor;
      heroFallbackUnit = unit;
    }

    /// <summary>
    /// Finds the sensors for the widget among the top-level devices. Call
    /// again when hardware or sensors come or go.
    /// </summary>
    public void Bind(IReadOnlyList<IHardware> roots) {
      rows.Clear();
      heroSensor = heroFallback = sparkSensor = spark2Sensor = null;
      heroLabel = heroFallbackLabel = "";
      heroWarm = heroHot = float.NaN;
      usingFallback = false;
      Spark = Spark2 = null;
      EmptyText = null;
      HasHero = Config.Kind != WidgetKind.Custom;
      Badge = WidgetConfig.Badge(Config.Kind);
      Title = WidgetConfig.KindName(Config.Kind);

      if (Config.Kind == WidgetKind.Custom) {
        BindCustom(roots);
      } else {
        IHardware? hardware = null;
        if (Config.Hardware != null)
          foreach (IHardware candidate in roots)
            if (candidate.Identifier.ToString() == Config.Hardware && Fits(Config.Kind, candidate))
              hardware = candidate;
        hardware ??= DefaultHardware(Config.Kind, roots);
        if (hardware == null) {
          EmptyText = Missing(Config.Kind);
        } else {
          Title = hardware.Name;
          List<ISensor> sensors = new List<ISensor>(AllSensors(hardware));
          switch (Config.Kind) {
            case WidgetKind.Cpu: BindCpu(sensors); break;
            case WidgetKind.Gpu: BindGpu(sensors); break;
            case WidgetKind.Memory: BindMemory(sensors); break;
            case WidgetKind.Disk: BindDisk(sensors); break;
            case WidgetKind.Network: BindNetwork(sensors); break;
            case WidgetKind.Power: BindPower(sensors); break;
          }
          if (heroSensor == null && heroFallback == null && rows.Count == 0)
            EmptyText = Tr("No readings yet.");
        }
      }
      if (sparkSensor != null) {
        Spark = new SparkSeries(SparkFloor(sparkSensor.SensorType));
        Seed(Spark, sparkSensor);
      }
      if (spark2Sensor != null) {
        Spark2 = new SparkSeries(SparkFloor(spark2Sensor.SensorType));
        Seed(Spark2, spark2Sensor);
      }
      LayoutVersion++;
    }

    private static string Missing(WidgetKind kind) {
      switch (kind) {
        case WidgetKind.Cpu: return Tr("No processor found.");
        case WidgetKind.Gpu: return Tr("No graphics card found.");
        case WidgetKind.Memory: return Tr("No memory readings.");
        case WidgetKind.Disk: return Tr("No drive found.");
        case WidgetKind.Network: return Tr("No network adapter found.");
        case WidgetKind.Power: return Tr("Energy tracking is off. Turn it on in Settings › Energy.");
        default: return Tr("Nothing to show.");
      }
    }

    private static float SparkFloor(SensorType type) {
      switch (type) {
        case SensorType.Temperature: return 8;
        case SensorType.Load: return 20;
        case SensorType.Power: return 20;
        case SensorType.Throughput: return 0.0625f; // 64 KB/s
        default: return 1;
      }
    }

    /// <summary>Fills a new sparkline from the sensor's recent history, so it is not empty for a minute.</summary>
    private static void Seed(SparkSeries series, ISensor sensor) {
      try {
        Queue<float> recent = new Queue<float>(SparkSeries.Capacity);
        foreach (SensorValue value in sensor.Values) {
          if (recent.Count == SparkSeries.Capacity)
            recent.Dequeue();
          recent.Enqueue(value.Value);
        }
        foreach (float value in recent)
          if (!float.IsNaN(value))
            series.Push(value);
      } catch (InvalidOperationException) {
        // The history changed while it was read (sensor thread); start empty.
        series.Clear();
      }
    }

    private void BindCpu(List<ISensor> sensors) {
      ISensor? temperature = Pick(sensors, SensorType.Temperature, CpuTemperatures);
      ISensor? load = Pick(sensors, SensorType.Load, "CPU Total", "Total");
      ISensor? power = Pick(sensors, SensorType.Power, CpuPowers) ?? First(sensors, SensorType.Power);
      List<ISensor> clocks = new List<ISensor>();
      List<ISensor> coreTemperatures = new List<ISensor>();
      foreach (ISensor sensor in sensors) {
        if (sensor.SensorType == SensorType.Clock && sensor.DefaultName.IndexOf("Bus", StringComparison.OrdinalIgnoreCase) < 0 &&
          sensor.DefaultName.IndexOf("Core", StringComparison.OrdinalIgnoreCase) >= 0)
          clocks.Add(sensor);
        if (sensor.SensorType == SensorType.Temperature && sensor != temperature &&
          sensor.DefaultName.IndexOf('#') >= 0)
          coreTemperatures.Add(sensor);
      }
      SetHero(Tr("Package"), temperature, WidgetUnit.Temperature, 80, 90);
      SetHeroFallback(Tr("Total load"), load, WidgetUnit.Percent);
      if (load != null)
        AddRow(Tr("Load"), load, WidgetUnit.Percent, meter: true);
      if (clocks.Count > 0)
        rows.Add(new WidgetRow {
          Label = Tr("Clock"), From = WidgetRow.Source.MaxOf, Sensors = clocks.ToArray(), Unit = WidgetUnit.ClockGHz
        });
      if (power != null)
        AddRow(Tr("Power"), power, WidgetUnit.Watts);
      if (coreTemperatures.Count > 0)
        rows.Add(new WidgetRow {
          Label = Tr("Hottest core"), From = WidgetRow.Source.MaxOf, Sensors = coreTemperatures.ToArray(),
          Unit = WidgetUnit.Temperature, Warm = 80, Hot = 90
        });
      sparkSensor = load;
    }

    private void BindGpu(List<ISensor> sensors) {
      ISensor? temperature = Pick(sensors, SensorType.Temperature, GpuTemperatures) ?? First(sensors, SensorType.Temperature);
      ISensor? hotSpot = Pick(sensors, SensorType.Temperature, GpuHotSpots);
      if (hotSpot == temperature)
        hotSpot = null;
      ISensor? load = Pick(sensors, SensorType.Load, GpuLoads) ?? First(sensors, SensorType.Load);
      ISensor? power = Pick(sensors, SensorType.Power, GpuPowers) ?? First(sensors, SensorType.Power);
      ISensor? memoryUsed = Pick(sensors, SensorType.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used");
      ISensor? memoryTotal = Pick(sensors, SensorType.SmallData, "GPU Memory Total", "D3D Dedicated Memory Total");
      ISensor? fan = First(sensors, SensorType.Fan);
      SetHero(Tr("Core"), temperature, WidgetUnit.Temperature, 75, 83);
      SetHeroFallback(Tr("Core load"), load, WidgetUnit.Percent);
      if (hotSpot != null)
        AddRow(Tr("Hot spot"), hotSpot, WidgetUnit.Temperature, warm: 90, hot: 100);
      if (load != null && temperature != null)
        AddRow(Tr("Load"), load, WidgetUnit.Percent, meter: true);
      if (power != null)
        AddRow(Tr("Power"), power, WidgetUnit.Watts);
      if (memoryUsed != null) {
        WidgetRow vram = AddRow(Tr("Video memory"), memoryUsed, WidgetUnit.Megabytes, meter: memoryTotal != null);
        vram.Sensors = memoryTotal != null ? new[] { memoryTotal } : null;
      }
      if (fan != null)
        AddRow(Tr("Fan"), fan, WidgetUnit.Sensor);
      sparkSensor = load;
    }

    private void BindMemory(List<ISensor> sensors) {
      ISensor? load = Pick(sensors, SensorType.Load, "Memory");
      SetHero(Tr("In use"), load, WidgetUnit.Percent, 80, 90);
      ISensor? used = Pick(sensors, SensorType.Data, "Used Memory");
      ISensor? available = Pick(sensors, SensorType.Data, "Available Memory");
      ISensor? virtualLoad = Pick(sensors, SensorType.Load, "Virtual Memory");
      if (used != null)
        AddRow(Tr("Used"), used, WidgetUnit.Gigabytes);
      if (available != null)
        AddRow(Tr("Available"), available, WidgetUnit.Gigabytes);
      if (virtualLoad != null)
        AddRow(Tr("Virtual memory"), virtualLoad, WidgetUnit.Percent, meter: true, warm: 80, hot: 90);
      foreach (ISensor sensor in sensors)
        if (sensor.SensorType == SensorType.Temperature && rows.Count < 6)
          AddRow(sensor.Name, sensor, WidgetUnit.Temperature);
      sparkSensor = load;
    }

    private void BindDisk(List<ISensor> sensors) {
      ISensor? temperature = Pick(sensors, SensorType.Temperature, DriveTemperatures) ?? First(sensors, SensorType.Temperature);
      ISensor? used = Pick(sensors, SensorType.Load, "Used Space");
      ISensor? activity = Pick(sensors, SensorType.Load, DriveActivity);
      ISensor? read = Pick(sensors, SensorType.Throughput, "Read Rate", "Read Speed");
      ISensor? write = Pick(sensors, SensorType.Throughput, "Write Rate", "Write Speed");
      ISensor? life = Pick(sensors, SensorType.Level, "Remaining Life");
      if (temperature != null)
        SetHero(Tr("Temperature"), temperature, WidgetUnit.Temperature, 60, 70);
      else if (activity != null)
        SetHero(Tr("Activity"), activity, WidgetUnit.Percent);
      if (used != null)
        SetHeroFallback(Tr("Used space"), used, WidgetUnit.Percent);
      if (activity != null && temperature != null)
        AddRow(Tr("Activity"), activity, WidgetUnit.Percent, meter: true);
      if (used != null)
        rows.Add(new WidgetRow {
          Label = Tr("Free space"), From = WidgetRow.Source.FreePercent, Sensor = used, Unit = WidgetUnit.Percent,
          HasMeter = true
        });
      if (read != null)
        AddRow(Tr("Read"), read, WidgetUnit.Throughput);
      if (write != null)
        AddRow(Tr("Write"), write, WidgetUnit.Throughput);
      if (life != null)
        AddRow(Tr("Remaining life"), life, WidgetUnit.Percent);
      // Without an activity reading the trend follows the temperature.
      sparkSensor = activity ?? temperature;
    }

    private void BindNetwork(List<ISensor> sensors) {
      ISensor? down = Pick(sensors, SensorType.Throughput, "Download Speed");
      ISensor? up = Pick(sensors, SensorType.Throughput, "Upload Speed");
      ISensor? downloaded = Pick(sensors, SensorType.Data, "Data Downloaded");
      ISensor? uploaded = Pick(sensors, SensorType.Data, "Data Uploaded");
      ISensor? utilization = Pick(sensors, SensorType.Load, "Network Utilization");
      SetHero(Tr("Download"), down, WidgetUnit.Throughput);
      if (up != null)
        AddRow(Tr("Upload"), up, WidgetUnit.Throughput);
      if (utilization != null)
        AddRow(Tr("Utilization"), utilization, WidgetUnit.Percent, meter: true);
      if (downloaded != null)
        AddRow(Tr("Downloaded"), downloaded, WidgetUnit.Gigabytes);
      if (uploaded != null)
        AddRow(Tr("Uploaded"), uploaded, WidgetUnit.Gigabytes);
      sparkSensor = down;
      spark2Sensor = up;
    }

    private void BindPower(List<ISensor> sensors) {
      ISensor? wall = Pick(sensors, SensorType.Power, "PC power (wall)");
      SetHero(Tr("From the wall"), wall, WidgetUnit.Watts);
      rows.Add(new WidgetRow { Label = Tr("Cost now"), From = WidgetRow.Source.CostPerHour, Unit = WidgetUnit.MoneyPerHour, Optional = true });
      ISensor? today = Pick(sensors, SensorType.Energy, "Today");
      if (today != null)
        AddRow(Tr("Today"), today, WidgetUnit.KilowattHours);
      rows.Add(new WidgetRow { Label = Tr("Cost today"), From = WidgetRow.Source.CostToday, Unit = WidgetUnit.Money, Optional = true });
      ISensor? cpu = Pick(sensors, SensorType.Power, "CPU");
      ISensor? gpu = Pick(sensors, SensorType.Power, "GPU");
      ISensor? rest = Pick(sensors, SensorType.Power, "Rest");
      if (cpu != null)
        AddRow("CPU", cpu, WidgetUnit.Watts);
      if (gpu != null)
        AddRow("GPU", gpu, WidgetUnit.Watts);
      if (rest != null)
        AddRow(Tr("Rest of the PC"), rest, WidgetUnit.Watts);
      sparkSensor = wall;
    }

    private void BindCustom(IReadOnlyList<IHardware> roots) {
      Title = Tr("Sensors");
      Dictionary<string, (ISensor Sensor, IHardware Root)> byId = new Dictionary<string, (ISensor, IHardware)>(StringComparer.Ordinal);
      foreach (IHardware root in roots)
        foreach (ISensor sensor in AllSensors(root))
          byId[sensor.Identifier.ToString()] = (sensor, root);

      // Grouped by device, in the order the devices first appear in the list.
      List<IHardware> order = new List<IHardware>();
      Dictionary<IHardware, List<ISensor>> groups = new Dictionary<IHardware, List<ISensor>>();
      foreach (string id in Config.Sensors) {
        if (!byId.TryGetValue(id, out (ISensor Sensor, IHardware Root) found))
          continue;
        if (!groups.TryGetValue(found.Root, out List<ISensor>? list)) {
          list = new List<ISensor>();
          groups[found.Root] = list;
          order.Add(found.Root);
        }
        list.Add(found.Sensor);
      }
      foreach (IHardware root in order) {
        if (Config.HardwareNames)
          rows.Add(new WidgetRow { Label = root.Name, Heading = true, From = WidgetRow.Source.Heading });
        foreach (ISensor sensor in groups[root]) {
          bool meter = sensor.SensorType == SensorType.Load || sensor.SensorType == SensorType.Control ||
            sensor.SensorType == SensorType.Level;
          AddRow(sensor.Name, sensor, WidgetUnit.Sensor, meter);
        }
      }
      if (rows.Count == 0)
        EmptyText = Config.Sensors.Count == 0
          ? Tr("Right-click a sensor on the Sensors page and choose “Show in widget”.")
          : Tr("The sensors of this widget are not available now.");
    }

    // ---- update -------------------------------------------------------------------

    private static WidgetTone ToneOf(float? value, float warm, float hot) {
      if (!value.HasValue || float.IsNaN(warm))
        return WidgetTone.Normal;
      if (!float.IsNaN(hot) && value.Value >= hot)
        return WidgetTone.Hot;
      return value.Value >= warm ? WidgetTone.Warm : WidgetTone.Normal;
    }

    private static float? MaxOf(ISensor[] sensors) {
      float? max = null;
      foreach (ISensor sensor in sensors) {
        float? v = sensor.Value;
        if (v.HasValue && (!max.HasValue || v.Value > max.Value))
          max = v;
      }
      return max;
    }

    /// <summary>
    /// Reads the sensors (on the UI thread, while the sensor thread waits)
    /// and updates the cached text. True when anything drawn changed.
    /// </summary>
    public bool Update(bool fahrenheit, in WidgetEnergy energy) {
      bool changed = fahrenheit != this.fahrenheit;
      this.fahrenheit = fahrenheit;

      if (HasHero) {
        // A processor without full sensor access has no temperature: lead with its load instead.
        bool fallback = heroFallback != null &&
          (heroSensor == null || !heroSensor.Value.HasValue && heroFallback.Value.HasValue);
        if (fallback != usingFallback || HeroLabel.Length == 0) {
          usingFallback = fallback;
          string label = fallback ? heroFallbackLabel : heroLabel;
          if (!ReferenceEquals(label, HeroLabel)) {
            HeroLabel = label;
            LayoutVersion++;
            changed = true;
          }
        }
        ISensor? source = usingFallback ? heroFallback : heroSensor;
        WidgetUnit unit = usingFallback ? heroFallbackUnit : heroUnit;
        float? value = source?.Value;
        changed |= Hero.Set(value, unit, fahrenheit, source?.SensorType ?? SensorType.Factor);
        WidgetTone tone = usingFallback ? WidgetTone.Normal : ToneOf(value, heroWarm, heroHot);
        if (tone != HeroTone) {
          HeroTone = tone;
          changed = true;
        }
      }

      foreach (WidgetRow row in rows) {
        if (row.Heading)
          continue;
        float? value;
        string? currency = null;
        switch (row.From) {
          case WidgetRow.Source.MaxOf:
            value = MaxOf(row.Sensors!);
            break;
          case WidgetRow.Source.FreePercent:
            float? used = row.Sensor?.Value;
            value = used.HasValue ? 100 - used.Value : (float?)null;
            break;
          case WidgetRow.Source.CostPerHour:
            value = energy.Currency != null && energy.CostPerHour.HasValue ? (float)energy.CostPerHour.Value : (float?)null;
            currency = energy.Currency;
            break;
          case WidgetRow.Source.CostToday:
            value = energy.Currency != null && energy.CostToday.HasValue ? (float)energy.CostToday.Value : (float?)null;
            currency = energy.Currency;
            break;
          default:
            value = row.Sensor?.Value;
            break;
        }

        if (row.Optional) {
          bool shown = value.HasValue;
          if (shown != row.Shown) {
            row.Shown = shown;
            LayoutVersion++;
            changed = true;
          }
        }

        if (row.Sensor != null && row.Sensor.SensorType == SensorType.Limit && row.Unit == WidgetUnit.Sensor) {
          changed |= row.Value.SetText(!value.HasValue ? CachedReading.Dash : value.Value >= 0.5f ? Tr("Active") : Tr("No"));
        } else {
          changed |= row.Value.Set(value, row.Unit, fahrenheit, row.Sensor?.SensorType ?? SensorType.Factor, currency);
        }

        WidgetTone tone = ToneOf(value, row.Warm, row.Hot);
        if (tone != row.Tone) {
          row.Tone = tone;
          changed = true;
        }

        if (row.HasMeter) {
          float? fraction = null;
          if (value.HasValue) {
            if (row.Unit == WidgetUnit.Megabytes) {
              float? total = row.Sensors != null && row.Sensors.Length > 0 ? row.Sensors[0].Value : null;
              fraction = total.HasValue && total.Value > 0 ? value.Value / total.Value : (float?)null;
            } else {
              fraction = value.Value / 100f;
            }
          }
          if (fraction.HasValue)
            fraction = Math.Max(0, Math.Min(1, fraction.Value));
          // Repaint only when a meter would light another segment (of 40).
          int key = fraction.HasValue ? (int)Math.Round(fraction.Value * 40) : -1;
          row.Fraction = fraction;
          if (key != row.FractionKey) {
            row.FractionKey = key;
            changed = true;
          }
        }
      }

      if (Spark != null && sparkSensor != null) {
        float? v = sparkSensor.Value;
        if (v.HasValue)
          changed |= Spark.Push(v.Value);
      }
      if (Spark2 != null && spark2Sensor != null) {
        float? v = spark2Sensor.Value;
        if (v.HasValue)
          changed |= Spark2.Push(v.Value);
      }
      return changed;
    }
  }
}
