/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Linq;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.LPC;
using Xunit;
using Identification = OpenHardwareMonitor.Hardware.Mainboard.Identification;
using Manufacturer = OpenHardwareMonitor.Hardware.Mainboard.Manufacturer;
using Model = OpenHardwareMonitor.Hardware.Mainboard.Model;
using SuperIOHardware = OpenHardwareMonitor.Hardware.Mainboard.SuperIOHardware;

namespace OpenHardwareMonitor.Tests {

  /// <summary>A Super I/O chip with fixed readings.</summary>
  internal sealed class FakeSuperIO : ISuperIO {
    public FakeSuperIO(Chip chip, int voltages, int temperatures, int fans,
      int controls)
    {
      Chip = chip;
      Voltages = new float?[voltages];
      Temperatures = new float?[temperatures];
      Fans = new float?[fans];
      Controls = new float?[controls];
    }

    public Chip Chip { get; }
    public float?[] Voltages { get; }
    public float?[] Temperatures { get; }
    public float?[] Fans { get; }
    public float?[] Controls { get; }
    public List<(int Index, byte? Value)> SetControls { get; } =
      new List<(int Index, byte? Value)>();

    public void SetControl(int index, byte? value) {
      SetControls.Add((index, value));
    }

    public byte? ReadGPIO(int index) { return null; }
    public void WriteGPIO(int index, byte value) { }
    public string GetReport() { return string.Empty; }
    public void Update() { }
  }

  internal sealed class MemorySettings : ISettings {
    private readonly Dictionary<string, string> values =
      new Dictionary<string, string>();

    public bool Contains(string name) { return values.ContainsKey(name); }
    public void SetValue(string name, string value) { values[name] = value; }
    public string GetValue(string name, string value) {
      return values.TryGetValue(name, out string? stored) ? stored : value;
    }
    public void Remove(string name) { values.Remove(name); }
  }

  public class BoardTableTests {

    [Theory]
    [InlineData("ROG CROSSHAIR VIII HERO", (int)Model.ROG_CROSSHAIR_VIII_HERO)]
    [InlineData("rog crosshair viii hero", (int)Model.ROG_CROSSHAIR_VIII_HERO)]
    [InlineData("ROG STRIX B760-I GAMING WIFI ",
      (int)Model.ROG_STRIX_B760_I_GAMING_WIFI)]
    [InlineData("X570 AORUS MASTER", (int)Model.X570_AORUS_MASTER)]
    [InlineData("B650M-HDV/M.2", (int)Model.B650M_HDV_M_2)]
    [InlineData("B650M-HDV/M.2 R2.0", (int)Model.B650M_HDV_M_2)]
    [InlineData("B760M GAMING PLUS WIFI DDR4",
      (int)Model.B760M_GAMING_PLUS_WIFI_DDR4)]
    [InlineData("To be filled by O.E.M.", (int)Model.Unknown)]
    [InlineData("", (int)Model.Unknown)]
    public void BoardNamesMapToModels(string name, int model) {
      Assert.Equal((Model)model, Identification.GetModel(name));
    }

    [Theory]
    [InlineData("ASUSTeK COMPUTER INC.", (int)Manufacturer.ASUS)]
    [InlineData("Micro-Star International Co., Ltd.", (int)Manufacturer.MSI)]
    [InlineData("Gigabyte Technology Co., Ltd.", (int)Manufacturer.Gigabyte)]
    [InlineData("ASRock", (int)Manufacturer.ASRock)]
    [InlineData("EVGA", (int)Manufacturer.EVGA)]
    [InlineData("Framework", (int)Manufacturer.Framework)]
    [InlineData("http://www.abit.com.tw/", (int)Manufacturer.Abit)]
    [InlineData("Gateway", (int)Manufacturer.Gateway)]
    [InlineData("LENOVO", (int)Manufacturer.Lenovo)]
    [InlineData("To be filled by O.E.M.", (int)Manufacturer.Unknown)]
    [InlineData("   ", (int)Manufacturer.Unknown)]
    public void ManufacturerNamesMap(string name, int manufacturer) {
      Assert.Equal((Manufacturer)manufacturer,
        Identification.GetManufacturer(name));
    }

    [Fact]
    public void NullNamesMapToUnknown() {
      Assert.Equal(Model.Unknown, Identification.GetModel(null!));
      Assert.Equal(Manufacturer.Unknown, Identification.GetManufacturer(null!));
    }

    private static string[] Names(IHardware hardware, SensorType type) {
      return hardware.Sensors.Where(s => s.SensorType == type)
        .OrderBy(s => s.Index).Select(s => s.Name).ToArray();
    }

    [Fact]
    public void AsusNuvotonBoardsGetTheirNames() {
      FakeSuperIO chip = new FakeSuperIO(Chip.NCT6798D, 16, 26, 7, 7);
      chip.Voltages[0] = 1.1f;
      SuperIOHardware board = new SuperIOHardware(null!, chip,
        Manufacturer.ASUS, Model.ROG_STRIX_B760_I_GAMING_WIFI,
        new MemorySettings());
      board.Update();

      Assert.Equal(new[] { "Chassis Fan", "CPU Fan", "AIO Pump" },
        Names(board, SensorType.Control));
      ISensor vcore = board.Sensors.Single(s =>
        s.SensorType == SensorType.Voltage && s.Index == 0);
      Assert.Equal("Vcore", vcore.Name);
    }

    [Fact]
    public void ASecondChipOfTheSameTypeGetsItsOwnIdentifier() {
      MemorySettings settings = new MemorySettings();
      SuperIOHardware first = new SuperIOHardware(null!,
        new FakeSuperIO(Chip.IT8689E, 10, 6, 6, 6), Manufacturer.Unknown,
        Model.Unknown, settings);
      SuperIOHardware second = new SuperIOHardware(null!,
        new FakeSuperIO(Chip.IT8689E, 10, 6, 6, 6), Manufacturer.Unknown,
        Model.Unknown, settings, 1);

      Assert.Equal("/lpc/it8689e", first.Identifier.ToString());
      Assert.Equal("/lpc/it8689e/1", second.Identifier.ToString());
    }

    [Fact]
    public void UnknownBoardsGetGenericNames() {
      FakeSuperIO chip = new FakeSuperIO(Chip.NCT6687D, 14, 11, 17, 8);
      SuperIOHardware board = new SuperIOHardware(null!, chip,
        Manufacturer.Unknown, Model.Unknown, new MemorySettings());
      Assert.Equal(new[] { "CPU Fan", "Pump Fan", "System Fan #1",
        "System Fan #2", "System Fan #3", "System Fan #4", "System Fan #5",
        "System Fan #6" }, Names(board, SensorType.Control));

      chip = new FakeSuperIO(Chip.IT8696E, 10, 6, 6, 6);
      board = new SuperIOHardware(null!, chip, Manufacturer.Unknown,
        Model.Unknown, new MemorySettings());
      Assert.Equal(Enumerable.Range(1, 6).Select(i => "Fan Control #" + i),
        Names(board, SensorType.Control));
    }

    /// <summary>
    /// Every board configuration, for every chip, must build without
    /// throwing and without two sensors of one type sharing an index:
    /// sensor identifiers (and with them saved settings) would collide.
    /// </summary>
    [Fact]
    public void EveryBoardConfigurationIsConsistent() {
      List<string> problems = new List<string>();
      // The manufacturers the board tables distinguish, plus one they do not.
      Manufacturer[] manufacturers = {
        Manufacturer.ASRock, Manufacturer.ASUS, Manufacturer.Biostar,
        Manufacturer.ECS, Manufacturer.EVGA, Manufacturer.Gigabyte,
        Manufacturer.MSI, Manufacturer.Shuttle, Manufacturer.Supermicro,
        Manufacturer.DFI, Manufacturer.Unknown
      };
      Model[] models = (Model[])Enum.GetValues(typeof(Model));
      // One chip per branch of GetBoardSpecificConfiguration, plus the two
      // chips the board tables test for by name (IT8689E, F71808E).
      Chip[] chips = {
        Chip.IT8705F, Chip.IT8686E, Chip.IT8689E, Chip.IT879XE, Chip.F71858,
        Chip.F71808E, Chip.F71862, Chip.W83627EHF, Chip.W83627DHG,
        Chip.W83627HF, Chip.NCT5585D, Chip.NCT6771F, Chip.NCT610X,
        Chip.NCT6798D, Chip.NCT6687D, Chip.NCT6687DR
      };

      foreach (Chip chipType in chips) {
        foreach (Manufacturer manufacturer in manufacturers) {
          foreach (Model model in models) {
            FakeSuperIO chip = new FakeSuperIO(chipType, 32, 32, 32, 32);
            SuperIOHardware board;
            try {
              board = new SuperIOHardware(null!, chip, manufacturer, model,
                new MemorySettings());
            } catch (Exception e) {
              problems.Add(chipType + "/" + manufacturer + "/" + model +
                ": " + e.GetType().Name);
              continue;
            }
            var duplicates = board.Sensors
              .GroupBy(s => (s.SensorType, s.Index))
              .Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
            foreach (var duplicate in duplicates)
              problems.Add(chipType + "/" + manufacturer + "/" + model +
                ": duplicate " + duplicate.SensorType + " " + duplicate.Index);
          }
        }
      }

      Assert.True(problems.Count == 0, string.Join(Environment.NewLine,
        problems.Distinct().Take(40)));
    }
  }
}
