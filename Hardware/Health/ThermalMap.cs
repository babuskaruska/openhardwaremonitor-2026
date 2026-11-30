/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Drawing;

namespace OpenHardwareMonitor.Hardware.Health {

  public enum ThermalPartKind {
    Cpu,
    Vrm,
    Chipset,
    Memory,
    M2Drive,
    Gpu,
    SataDrive,
    Psu,
    CaseFan
  }

  /// <summary>How warm a part is against its own limits.</summary>
  public enum HeatState {
    /// <summary>No reading.</summary>
    Unknown,
    Cool,
    /// <summary>Approaching its limit.</summary>
    Warm,
    /// <summary>At or near its limit.</summary>
    Hot
  }

  /// <summary>Where a fan moves air on the map: into the case or out of it.</summary>
  public enum Airflow {
    None,
    Intake,
    Exhaust
  }

  /// <summary>One detected part and the sensors the map reads for it. Sensors may be null (no reading).</summary>
  public sealed class ThermalSource {

    public ThermalSource(string name) {
      Name = name;
    }

    /// <summary>"Processor", the drive's model, "Fan #2".</summary>
    public string Name { get; set; }

    public IHardware? Hardware { get; set; }
    public ISensor? Temperature { get; set; }

    /// <summary>A second temperature that can be worse than the first (GPU hot spot).</summary>
    public ISensor? Secondary { get; set; }
    public ISensor? Load { get; set; }
    public ISensor? Power { get; set; }

    /// <summary>The part's fan, or the case fan itself.</summary>
    public ISensor? Fan { get; set; }

    /// <summary>The cooling health component id, for the link to its module (null when none).</summary>
    public string? ComponentId { get; set; }

    /// <summary>TjMax of a processor, when the hardware reports it.</summary>
    public double? Limit { get; set; }
  }

  /// <summary>
  /// What the map knows about this PC: which parts were detected and how
  /// many. Built from the sensor tree by <see cref="ThermalMapBuilder"/>, or
  /// by hand in tests and renders.
  /// </summary>
  public sealed class ThermalMapInventory {

    /// <summary>Null when no processor was detected (drawn greyed).</summary>
    public ThermalSource? Cpu { get; set; }
    public ThermalSource? Vrm { get; set; }
    public ThermalSource? Chipset { get; set; }

    /// <summary>Installed memory modules, each with its sensor when the module has one.</summary>
    public List<ThermalSource> Memory { get; } = new List<ThermalSource>();

    /// <summary>Memory slots on the board (from the firmware), 0 when unknown.</summary>
    public int MemorySlots { get; set; }
    public List<ThermalSource> M2Drives { get; } = new List<ThermalSource>();
    public List<ThermalSource> SataDrives { get; } = new List<ThermalSource>();

    /// <summary>A discrete graphics card, or null.</summary>
    public ThermalSource? Gpu { get; set; }

    /// <summary>True when the processor's own graphics drive the screen (no card).</summary>
    public bool IntegratedGraphics { get; set; }
    public ThermalSource? Psu { get; set; }

    /// <summary>Case fans on the board's headers, in header order.</summary>
    public List<ThermalSource> CaseFans { get; } = new List<ThermalSource>();
  }

  /// <summary>A part placed on the map, in design units (<see cref="ThermalMapLayout.Width"/> wide).</summary>
  public sealed class ThermalMapPart {

    internal ThermalMapPart(ThermalPartKind kind, string code, ThermalSource? source, RectangleF bounds,
      RectangleF[]? extra = null) {
      Kind = kind;
      Code = code;
      Source = source;
      Bounds = bounds;
      Extra = extra ?? Array.Empty<RectangleF>();
      double? limit = source?.Limit;
      (WarmAt, HotAt) = ThermalHeat.Limits(kind, limit);
    }

    public ThermalPartKind Kind { get; }

    /// <summary>The short label drawn on the part: "CPU", "GPU", "M.2 1", "RAM".</summary>
    public string Code { get; }

    /// <summary>Null for a part that is expected but not detected (drawn greyed).</summary>
    public ThermalSource? Source { get; }

    public RectangleF Bounds { get; }

    /// <summary>More shapes of the same part (the L-shaped power stage).</summary>
    public IReadOnlyList<RectangleF> Extra { get; }

    public double WarmAt { get; }
    public double HotAt { get; }

    /// <summary>For fans: where the air goes.</summary>
    public Airflow Airflow { get; internal set; }

    /// <summary>For fans: the direction of the air as a unit vector in design units.</summary>
    public PointF FlowDirection { get; internal set; }

    /// <summary>True when the part was detected (it may still lack a temperature).</summary>
    public bool Detected {
      get { return Source != null; }
    }

    /// <summary>The name for hover and accessibility.</summary>
    public string Name {
      get {
        if (Source != null)
          return Source.Name;
        switch (Kind) {
          case ThermalPartKind.Cpu: return Tr("Processor (not detected)");
          case ThermalPartKind.Gpu: return Tr("Graphics card slot");
          case ThermalPartKind.Psu: return Tr("Power supply (no sensor)");
          case ThermalPartKind.Vrm: return Tr("Power stage (no sensor)");
          case ThermalPartKind.Chipset: return Tr("Chipset (no sensor)");
          case ThermalPartKind.Memory: return Tr("Memory (not detected)");
          case ThermalPartKind.CaseFan: return Tr("Case fan (no reading)");
          default: return TrF("{0} (no sensor)", Code);
        }
      }
    }

    /// <summary>Everything the part is drawn in, as one rectangle.</summary>
    public RectangleF Outline {
      get {
        RectangleF r = Bounds;
        foreach (RectangleF e in Extra)
          r = RectangleF.Union(r, e);
        return r;
      }
    }

    public bool Contains(float x, float y) {
      if (Bounds.Contains(x, y))
        return true;
      foreach (RectangleF e in Extra)
        if (e.Contains(x, y))
          return true;
      return false;
    }

    /// <summary>The temperature drawn: the worse of the main and secondary reading against their limits. NaN when none.</summary>
    public double ReadTemperature() {
      float? main = Source?.Temperature?.Value;
      return main.HasValue && !float.IsNaN(main.Value) ? main.Value : double.NaN;
    }

    /// <summary>The current state, worst of the main and (for graphics cards) the hot spot reading. No allocations.</summary>
    public ThermalReading Read() {
      if (Kind == ThermalPartKind.CaseFan)
        return default;
      ThermalReading reading = ThermalHeat.Evaluate(ReadTemperature(), WarmAt, HotAt);
      float? second = Source?.Secondary?.Value;
      if (Kind == ThermalPartKind.Gpu && second.HasValue && !float.IsNaN(second.Value)) {
        ThermalReading hotSpot = ThermalHeat.Evaluate(second.Value, ThermalHeat.GpuHotSpotWarm, ThermalHeat.GpuHotSpotHot);
        if (hotSpot.State > reading.State)
          reading = new ThermalReading(hotSpot.State, hotSpot.Fraction, reading.Temperature, true);
      }
      return reading;
    }
  }

  /// <summary>An empty slot drawn as an outline (memory, M.2, the graphics slot).</summary>
  public readonly struct ThermalMapSlot {

    public ThermalMapSlot(ThermalPartKind kind, RectangleF bounds) {
      Kind = kind;
      Bounds = bounds;
    }

    public ThermalPartKind Kind { get; }
    public RectangleF Bounds { get; }
  }

  /// <summary>A state, where it sits within the state (0 to 1), and the temperature it came from.</summary>
  public readonly struct ThermalReading : IEquatable<ThermalReading> {

    public ThermalReading(HeatState state, double fraction, double temperature, bool hotSpot = false) {
      State = state;
      Fraction = fraction;
      Temperature = temperature;
      HotSpot = hotSpot;
    }

    public HeatState State { get; }

    /// <summary>0 at the start of the state's range, 1 at its end.</summary>
    public double Fraction { get; }

    /// <summary>The main temperature, °C (NaN when none).</summary>
    public double Temperature { get; }

    /// <summary>True when the state comes from the hot spot rather than the main reading.</summary>
    public bool HotSpot { get; }

    public bool Equals(ThermalReading other) {
      return State == other.State && Math.Abs(Fraction - other.Fraction) < 0.02 &&
        (double.IsNaN(Temperature) ? double.IsNaN(other.Temperature) : Math.Round(Temperature) == Math.Round(other.Temperature)) &&
        HotSpot == other.HotSpot;
    }

    public override bool Equals(object? obj) {
      return obj is ThermalReading other && Equals(other);
    }

    public override int GetHashCode() {
      return HashCode.Combine(State, Math.Round(Temperature));
    }
  }

  /// <summary>Limits per part and the colour of a reading. Pure.</summary>
  public static class ThermalHeat {

    /// <summary>Below this the colour is the palest cool.</summary>
    public const double CoolFloor = 30;

    public const double GpuHotSpotWarm = 90;
    public const double GpuHotSpotHot = 100;

    /// <summary>
    /// Where a part turns warm and hot, °C. Processors use their TjMax when
    /// known (warm 25 °C below, hot 10 °C below, as the overview's scale);
    /// the rest use common rated limits, a little conservative.
    /// </summary>
    public static (double WarmAt, double HotAt) Limits(ThermalPartKind kind, double? tjMax = null) {
      switch (kind) {
        case ThermalPartKind.Cpu: {
          double tj = tjMax.HasValue && tjMax.Value >= 60 && tjMax.Value <= 130 ? tjMax.Value : 100;
          return (tj - 25, tj - 10);
        }
        case ThermalPartKind.Gpu: return (75, 85);
        case ThermalPartKind.Vrm: return (85, 100);
        case ThermalPartKind.Chipset: return (70, 85);
        case ThermalPartKind.Memory: return (60, 75);
        case ThermalPartKind.M2Drive: return (65, 75);
        case ThermalPartKind.SataDrive: return (50, 60);
        case ThermalPartKind.Psu: return (60, 75);
        default: return (double.MaxValue, double.MaxValue);
      }
    }

    public static ThermalReading Evaluate(double temperature, double warmAt, double hotAt) {
      if (double.IsNaN(temperature) || double.IsInfinity(temperature))
        return new ThermalReading(HeatState.Unknown, 0, double.NaN);
      if (temperature >= hotAt)
        return new ThermalReading(HeatState.Hot, Clamp((temperature - hotAt) / 10), temperature);
      if (temperature >= warmAt)
        return new ThermalReading(HeatState.Warm, Clamp((temperature - warmAt) / Math.Max(1, hotAt - warmAt)), temperature);
      double floor = Math.Min(CoolFloor, warmAt - 1);
      return new ThermalReading(HeatState.Cool, Clamp((temperature - floor) / Math.Max(1, warmAt - floor)), temperature);
    }

    /// <summary>
    /// The fill of a part: the surface tinted with the state colour, more
    /// within the state the closer it is to the next. Unknown is the sunken
    /// grey. Warm and hot also get a pattern on screen, so colour is never
    /// the only cue.
    /// </summary>
    public static Color Fill(ThermalReading reading, Color surface, Color sunken, Color signal, Color warm, Color hot) {
      switch (reading.State) {
        case HeatState.Cool: return Blend(surface, signal, (float)(0.10 + 0.22 * reading.Fraction));
        case HeatState.Warm: return Blend(surface, warm, (float)(0.30 + 0.20 * reading.Fraction));
        case HeatState.Hot: return Blend(surface, hot, (float)(0.45 + 0.25 * reading.Fraction));
        default: return sunken;
      }
    }

    /// <summary>The state colour itself (outlines, lamps), or <paramref name="unknown"/>.</summary>
    public static Color Stroke(HeatState state, Color unknown, Color signal, Color warm, Color hot) {
      switch (state) {
        case HeatState.Cool: return signal;
        case HeatState.Warm: return warm;
        case HeatState.Hot: return hot;
        default: return unknown;
      }
    }

    public static string Word(HeatState state) {
      switch (state) {
        case HeatState.Cool: return Tr("Cool");
        case HeatState.Warm: return Tr("Warm");
        case HeatState.Hot: return Tr("Hot");
        default: return Tr("No reading");
      }
    }

    internal static Color Blend(Color a, Color b, float t) {
      t = Math.Max(0, Math.Min(1, t));
      return Color.FromArgb(
        (int)Math.Round(a.R + (b.R - a.R) * t),
        (int)Math.Round(a.G + (b.G - a.G) * t),
        (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    private static double Clamp(double v) {
      return v < 0 ? 0 : v > 1 ? 1 : v;
    }
  }

  /// <summary>
  /// Places the parts of an <see cref="ThermalMapInventory"/> on a stylized
  /// side view of a tower PC: the board with socket, power stage, memory
  /// slots, M.2 slots, chipset and the graphics slot; the power supply under
  /// its shroud, drive bays at the front, and case fans at the rear, top and
  /// front. Generic and schematic: real boards differ.
  /// </summary>
  public sealed class ThermalMapLayout {

    public const float Width = 1000;
    public const float Height = 620;

    public static readonly RectangleF Case = new RectangleF(8, 8, 984, 604);
    public static readonly RectangleF Board = new RectangleF(110, 64, 520, 456);

    /// <summary>The PSU shroud's top edge.</summary>
    public const float ShroudY = 530;

    public const int MaxMemorySlots = 8;
    public const int MaxM2Slots = 4;
    public const int MaxSataBays = 4;
    public const int MaxCaseFans = 6;

    private ThermalMapLayout(List<ThermalMapPart> parts, List<ThermalMapSlot> slots, bool integratedGraphics) {
      Parts = parts;
      Slots = slots;
      IntegratedGraphics = integratedGraphics;
    }

    /// <summary>Back to front: fans and bays, board parts, then the graphics card on top.</summary>
    public IReadOnlyList<ThermalMapPart> Parts { get; }

    public IReadOnlyList<ThermalMapSlot> Slots { get; }

    public bool IntegratedGraphics { get; }

    /// <summary>The topmost part at a point in design units, or null.</summary>
    public ThermalMapPart? HitTest(float x, float y) {
      for (int i = Parts.Count - 1; i >= 0; i--)
        if (Parts[i].Contains(x, y))
          return Parts[i];
      return null;
    }

    public int Count(ThermalPartKind kind) {
      int n = 0;
      foreach (ThermalMapPart p in Parts)
        if (p.Kind == kind)
          n++;
      return n;
    }

    // Case fan positions in the order headers are usually used: rear, front, top.
    private static readonly (RectangleF Bounds, Airflow Flow, float Dx, float Dy)[] FanPositions = {
      (new RectangleF(20, 96, 22, 112), Airflow.Exhaust, -1, 0),
      (new RectangleF(958, 92, 22, 112), Airflow.Intake, -1, 0),
      (new RectangleF(958, 226, 22, 112), Airflow.Intake, -1, 0),
      (new RectangleF(300, 18, 112, 22), Airflow.Exhaust, 0, -1),
      (new RectangleF(958, 360, 22, 112), Airflow.Intake, -1, 0),
      (new RectangleF(440, 18, 112, 22), Airflow.Exhaust, 0, -1),
    };

    public static ThermalMapLayout Create(ThermalMapInventory inventory) {
      if (inventory == null)
        throw new ArgumentNullException(nameof(inventory));
      List<ThermalMapPart> parts = new List<ThermalMapPart>();
      List<ThermalMapSlot> slots = new List<ThermalMapSlot>();

      // Case fans: the detected ones at the usual positions; without any
      // reading, greyed fans at the rear and front so the airflow reads.
      int fans = Math.Min(MaxCaseFans, inventory.CaseFans.Count);
      for (int i = 0; i < Math.Max(fans, 3); i++) {
        var position = FanPositions[i];
        ThermalSource? source = i < fans ? inventory.CaseFans[i] : null;
        string code = "FAN";
        parts.Add(new ThermalMapPart(ThermalPartKind.CaseFan, code, source, position.Bounds) {
          Airflow = position.Flow,
          FlowDirection = new PointF(position.Dx, position.Dy)
        });
      }

      // Under the shroud: the power supply at the rear, drive bays at the front.
      parts.Add(new ThermalMapPart(ThermalPartKind.Psu, "PSU", inventory.Psu, new RectangleF(70, 544, 230, 58)));
      int sata = Math.Min(MaxSataBays, inventory.SataDrives.Count);
      for (int i = 0; i < sata; i++) {
        float x = 700 + (i % 2) * 124, y = 546 + (i / 2) * 30;
        parts.Add(new ThermalMapPart(ThermalPartKind.SataDrive, "SATA " + (i + 1), inventory.SataDrives[i],
          new RectangleF(x, y, 114, 24)));
      }

      // The board.
      parts.Add(new ThermalMapPart(ThermalPartKind.Vrm, "VRM", inventory.Vrm, new RectangleF(212, 132, 36, 140),
        new[] { new RectangleF(256, 92, 150, 32) }));
      parts.Add(new ThermalMapPart(ThermalPartKind.Cpu, "CPU", inventory.Cpu, new RectangleF(262, 138, 124, 124)));
      parts.Add(new ThermalMapPart(ThermalPartKind.Chipset, "PCH", inventory.Chipset, new RectangleF(470, 410, 78, 64)));

      // Memory: slots right of the socket. Two modules in four slots go in
      // the second and fourth (the usual A2/B2), otherwise from the first.
      int installed = Math.Min(MaxMemorySlots, inventory.Memory.Count);
      int slotCount = inventory.MemorySlots > 0 ? inventory.MemorySlots : 4;
      slotCount = Math.Max(Math.Max(2, installed), Math.Min(MaxMemorySlots, slotCount));
      if (installed == 0) {
        // Nothing detected: two greyed modules, so the map still reads as a PC.
        installed = -2;
      }
      int modules = Math.Abs(installed);
      bool[] used = new bool[slotCount];
      if (modules == 2 && slotCount == 4) {
        used[1] = used[3] = true;
      } else {
        for (int i = 0; i < modules && i < slotCount; i++)
          used[i] = true;
      }
      float slotPitch = slotCount <= 4 ? 24 : 15;
      float slotWidth = slotCount <= 4 ? 13 : 9;
      int module = 0;
      for (int i = 0; i < slotCount; i++) {
        RectangleF r = new RectangleF(432 + i * slotPitch, 104, slotWidth, 236);
        if (!used[i]) {
          slots.Add(new ThermalMapSlot(ThermalPartKind.Memory, r));
          continue;
        }
        ThermalSource? source = installed > 0 ? inventory.Memory[module] : null;
        module++;
        parts.Add(new ThermalMapPart(ThermalPartKind.Memory, "RAM", source, r));
      }

      // M.2: one slot above the graphics slot, the rest below it; empty ones
      // drawn as outlines (two at least, as almost every board has them).
      RectangleF[] m2 = {
        new RectangleF(232, 288, 180, 22),
        new RectangleF(232, 418, 180, 22),
        new RectangleF(232, 452, 180, 22),
        new RectangleF(232, 486, 180, 22)
      };
      int m2Drives = Math.Min(MaxM2Slots, inventory.M2Drives.Count);
      int m2Slots = Math.Max(2, m2Drives);
      for (int i = 0; i < m2Slots; i++) {
        if (i < m2Drives)
          parts.Add(new ThermalMapPart(ThermalPartKind.M2Drive, "M.2 " + (i + 1), inventory.M2Drives[i], m2[i]));
        else
          slots.Add(new ThermalMapSlot(ThermalPartKind.M2Drive, m2[i]));
      }

      // The graphics slot, and the card over it (reaching past the board).
      RectangleF pcie = new RectangleF(150, 352, 330, 12);
      slots.Add(new ThermalMapSlot(ThermalPartKind.Gpu, pcie));
      if (inventory.Gpu != null)
        parts.Add(new ThermalMapPart(ThermalPartKind.Gpu, "GPU", inventory.Gpu, new RectangleF(140, 326, 580, 76)));

      return new ThermalMapLayout(parts, slots, inventory.Gpu == null && inventory.IntegratedGraphics);
    }
  }

  /// <summary>Builds a <see cref="ThermalMapInventory"/> from the live sensor tree. Call on the thread that owns it.</summary>
  public static class ThermalMapBuilder {

    public static ThermalMapInventory FromComputer(IComputer computer) {
      ThermalMapInventory inventory = new ThermalMapInventory();
      if (computer == null)
        return inventory;
      List<ComponentBinding> bindings = new List<ComponentBinding>();
      List<AmbientCandidate> ambient = new List<AmbientCandidate>();
      List<IHardware> all = new List<IHardware>();
      try {
        CoolingDetector.Detect(computer, bindings, ambient);
        foreach (IHardware hardware in computer.Hardware)
          Flatten(hardware, all);
      } catch (Exception ex) when (ex is InvalidOperationException || ex is NullReferenceException) {
        return inventory;
      }

      ComponentBinding? Binding(CoolingComponentKind kind, IHardware? hardware = null, ISensor? sensor = null) {
        foreach (ComponentBinding b in bindings)
          if (b.Kind == kind && (hardware == null || b.Temperature.Hardware == hardware) &&
            (sensor == null || b.Temperature == sensor))
            return b;
        return null;
      }

      ThermalSource From(ComponentBinding b, string name) {
        return new ThermalSource(name) {
          Hardware = b.Temperature.Hardware, Temperature = b.Temperature, Secondary = b.Secondary,
          Load = b.Load, Power = b.Power, Fan = b.Fan, ComponentId = b.Id
        };
      }

      ISensor? cpuFan = null;
      foreach (IHardware hardware in all) {
        switch (hardware.HardwareType) {
          case HardwareType.CPU:
            if (inventory.Cpu != null)
              break;
            ComponentBinding? cpu = Binding(CoolingComponentKind.Cpu, hardware);
            inventory.Cpu = cpu != null ? From(cpu, hardware.Name) : new ThermalSource(hardware.Name) { Hardware = hardware };
            inventory.Cpu.Limit = TjMax(cpu?.Temperature);
            cpuFan = cpu?.Fan;
            break;
          case HardwareType.GpuNvidia:
          case HardwareType.GpuAti:
          case HardwareType.GpuIntel:
            bool discrete = hardware.HardwareType != HardwareType.GpuIntel ||
              hardware.Name.IndexOf("Arc", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!discrete) {
              inventory.IntegratedGraphics = true;
              break;
            }
            if (inventory.Gpu != null)
              break;
            ComponentBinding? gpu = Binding(CoolingComponentKind.Gpu, hardware);
            inventory.Gpu = gpu != null ? From(gpu, hardware.Name) : new ThermalSource(hardware.Name) { Hardware = hardware };
            break;
          case HardwareType.HDD:
            ComponentBinding? drive = Binding(CoolingComponentKind.Drive, hardware);
            ThermalSource source = drive != null ? From(drive, hardware.Name) : new ThermalSource(hardware.Name) { Hardware = hardware };
            if (hardware is HDD.NVMeDrive || hardware.Name.IndexOf("NVMe", StringComparison.OrdinalIgnoreCase) >= 0)
              inventory.M2Drives.Add(source);
            else
              inventory.SataDrives.Add(source);
            break;
          case HardwareType.RAM:
            foreach (ISensor sensor in hardware.Sensors) {
              if (sensor.SensorType != SensorType.Temperature)
                continue;
              ComponentBinding? memory = Binding(CoolingComponentKind.Memory, null, sensor);
              inventory.Memory.Add(memory != null ? From(memory, hardware.Name) :
                new ThermalSource(hardware.Name) { Hardware = hardware, Temperature = sensor });
              break;
            }
            break;
          case HardwareType.Psu:
            if (inventory.Psu != null)
              break;
            ThermalSource psu = new ThermalSource(hardware.Name) { Hardware = hardware };
            foreach (ISensor sensor in hardware.Sensors) {
              if (sensor.SensorType == SensorType.Temperature && psu.Temperature == null)
                psu.Temperature = sensor;
              else if (sensor.SensorType == SensorType.Fan && psu.Fan == null)
                psu.Fan = sensor;
              else if (sensor.SensorType == SensorType.Power && psu.Power == null)
                psu.Power = sensor;
            }
            inventory.Psu = psu;
            break;
        }
      }

      ComponentBinding? vrm = Binding(CoolingComponentKind.Vrm);
      if (vrm != null)
        inventory.Vrm = From(vrm, Tr("Power stage (VRM)"));
      ComponentBinding? chipset = Binding(CoolingComponentKind.Chipset);
      if (chipset != null)
        inventory.Chipset = From(chipset, Tr("Chipset"));

      // Installed modules from the firmware; modules without a sensor are
      // still drawn, greyed.
      if (computer is Computer real && real.Smbios?.MemoryDevices is SMBIOS.MemoryDevice[] devices) {
        int installed = 0;
        foreach (SMBIOS.MemoryDevice d in devices)
          if (d.IsInstalled)
            installed++;
        inventory.MemorySlots = devices.Length;
        while (inventory.Memory.Count < installed)
          inventory.Memory.Add(new ThermalSource(TrF("Memory module {0}", inventory.Memory.Count + 1)));
      }

      // Case fans: the board's fan headers, except the processor's.
      foreach (IHardware hardware in all) {
        if (hardware.HardwareType != HardwareType.SuperIO && hardware.HardwareType != HardwareType.Mainboard &&
          hardware.HardwareType != HardwareType.EmbeddedController)
          continue;
        foreach (ISensor sensor in hardware.Sensors) {
          if (sensor.SensorType != SensorType.Fan || sensor == cpuFan)
            continue;
          string n = sensor.Name.ToLowerInvariant();
          if (n.Contains("cpu") || n.Contains("pump") || n.Contains("aio"))
            continue;
          inventory.CaseFans.Add(new ThermalSource(sensor.Name) { Hardware = hardware, Fan = sensor });
        }
      }
      return inventory;
    }

    private static double? TjMax(ISensor? sensor) {
      if (sensor?.Parameters == null)
        return null;
      foreach (IParameter parameter in sensor.Parameters)
        if (parameter.Name.StartsWith("TjMax", StringComparison.OrdinalIgnoreCase))
          return parameter.Value;
      return null;
    }

    private static void Flatten(IHardware hardware, List<IHardware> all) {
      all.Add(hardware);
      foreach (IHardware sub in hardware.SubHardware)
        Flatten(sub, all);
    }
  }
}
