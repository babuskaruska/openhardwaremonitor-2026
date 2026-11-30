/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System.Drawing;
using System.Linq;
using OpenHardwareMonitor.Hardware.Health;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class ThermalMapTests {

    private static readonly Color Surface = Color.FromArgb(250, 250, 248);
    private static readonly Color Sunken = Color.FromArgb(231, 229, 223);
    private static readonly Color Signal = Color.FromArgb(14, 129, 107);
    private static readonly Color Warm = Color.FromArgb(162, 97, 0);
    private static readonly Color Hot = Color.FromArgb(215, 38, 30);

    // ---- colour and limits ----------------------------------------------------------------

    [Theory]
    [InlineData(40, HeatState.Cool)]
    [InlineData(74.9, HeatState.Cool)]
    [InlineData(75, HeatState.Warm)]
    [InlineData(89.9, HeatState.Warm)]
    [InlineData(90, HeatState.Hot)]
    [InlineData(110, HeatState.Hot)]
    [InlineData(double.NaN, HeatState.Unknown)]
    public void StateFollowsThePartsOwnLimits(double celsius, HeatState state) {
      (double warm, double hot) = ThermalHeat.Limits(ThermalPartKind.Cpu);
      Assert.Equal((75.0, 90.0), (warm, hot));
      Assert.Equal(state, ThermalHeat.Evaluate(celsius, warm, hot).State);
    }

    [Fact]
    public void ProcessorLimitsUseTjMax() {
      Assert.Equal((70.0, 85.0), ThermalHeat.Limits(ThermalPartKind.Cpu, 95));
      // Nonsense TjMax values fall back to 100 °C.
      Assert.Equal((75.0, 90.0), ThermalHeat.Limits(ThermalPartKind.Cpu, 20));
      // The same temperature is cool for one part and hot for another.
      Assert.Equal(HeatState.Cool, Read(ThermalPartKind.Cpu, 70).State);
      Assert.Equal(HeatState.Hot, Read(ThermalPartKind.M2Drive, 76).State);
      Assert.Equal(HeatState.Hot, Read(ThermalPartKind.SataDrive, 62).State);
      Assert.Equal(HeatState.Warm, Read(ThermalPartKind.Memory, 62).State);
    }

    private static ThermalReading Read(ThermalPartKind kind, double celsius) {
      (double warm, double hot) = ThermalHeat.Limits(kind);
      return ThermalHeat.Evaluate(celsius, warm, hot);
    }

    [Fact]
    public void FillDeepensTowardTheLimit() {
      Color Fill(double c) => ThermalHeat.Fill(Read(ThermalPartKind.Gpu, c), Surface, Sunken, Signal, Warm, Hot);
      // Cool tints toward the signal colour, more as it warms.
      Assert.True(Distance(Fill(60), Signal) < Distance(Fill(35), Signal));
      // Past the warm limit the hue changes to warm, past the hot one to hot.
      Assert.True(Distance(Fill(80), Warm) < Distance(Fill(80), Signal));
      Assert.True(Distance(Fill(95), Hot) < Distance(Fill(95), Warm));
      // No reading: the sunken grey, whatever the limits.
      Assert.Equal(Sunken, ThermalHeat.Fill(ThermalHeat.Evaluate(double.NaN, 75, 85), Surface, Sunken, Signal, Warm, Hot));
      Assert.Equal(Hot, ThermalHeat.Stroke(HeatState.Hot, Sunken, Signal, Warm, Hot));
      Assert.Equal("No reading", ThermalHeat.Word(HeatState.Unknown));
    }

    [Fact]
    public void FractionIsClampedWithinItsState() {
      ThermalReading r = ThermalHeat.Evaluate(20, 75, 85);
      Assert.Equal(HeatState.Cool, r.State);
      Assert.Equal(0, r.Fraction);
      r = ThermalHeat.Evaluate(80, 75, 85);
      Assert.Equal(0.5, r.Fraction, 6);
      r = ThermalHeat.Evaluate(150, 75, 85);
      Assert.Equal(1, r.Fraction);
    }

    [Fact]
    public void ReadingsCompareByDegreeAndState() {
      Assert.Equal(ThermalHeat.Evaluate(60.1, 75, 85), ThermalHeat.Evaluate(60.2, 75, 85));
      Assert.NotEqual(ThermalHeat.Evaluate(60, 75, 85), ThermalHeat.Evaluate(61, 75, 85));
      Assert.Equal(ThermalHeat.Evaluate(double.NaN, 75, 85), ThermalHeat.Evaluate(double.NaN, 75, 85));
    }

    private static double Distance(Color a, Color b) {
      return System.Math.Abs(a.R - b.R) + System.Math.Abs(a.G - b.G) + System.Math.Abs(a.B - b.B);
    }

    // ---- layout ----------------------------------------------------------------------------

    private static ThermalMapInventory Inventory(int dimms, int slots, int m2, int sata, bool gpu, int fans) {
      ThermalMapInventory inventory = new ThermalMapInventory {
        Cpu = new ThermalSource("Processor"), MemorySlots = slots,
        Gpu = gpu ? new ThermalSource("Graphics card") : null, IntegratedGraphics = !gpu
      };
      for (int i = 0; i < dimms; i++) inventory.Memory.Add(new ThermalSource("DIMM " + i));
      for (int i = 0; i < m2; i++) inventory.M2Drives.Add(new ThermalSource("NVMe " + i));
      for (int i = 0; i < sata; i++) inventory.SataDrives.Add(new ThermalSource("SATA " + i));
      for (int i = 0; i < fans; i++) inventory.CaseFans.Add(new ThermalSource("Fan " + i));
      return inventory;
    }

    [Fact]
    public void LayoutCountsTheDetectedParts() {
      ThermalMapLayout layout = ThermalMapLayout.Create(Inventory(dimms: 2, slots: 4, m2: 3, sata: 1, gpu: true, fans: 4));
      Assert.Equal(1, layout.Count(ThermalPartKind.Cpu));
      Assert.Equal(1, layout.Count(ThermalPartKind.Vrm));
      Assert.Equal(1, layout.Count(ThermalPartKind.Chipset));
      Assert.Equal(1, layout.Count(ThermalPartKind.Psu));
      Assert.Equal(2, layout.Count(ThermalPartKind.Memory));
      Assert.Equal(3, layout.Count(ThermalPartKind.M2Drive));
      Assert.Equal(1, layout.Count(ThermalPartKind.SataDrive));
      Assert.Equal(1, layout.Count(ThermalPartKind.Gpu));
      Assert.Equal(4, layout.Count(ThermalPartKind.CaseFan));
      // Two empty memory slots, no empty M.2 slot (at least two are drawn), the graphics slot.
      Assert.Equal(2, layout.Slots.Count(s => s.Kind == ThermalPartKind.Memory));
      Assert.Equal(0, layout.Slots.Count(s => s.Kind == ThermalPartKind.M2Drive));
      Assert.False(layout.IntegratedGraphics);
      // No sensors on the parts: detected, but greyed (no temperature).
      Assert.All(layout.Parts.Where(p => p.Kind != ThermalPartKind.CaseFan && p.Kind != ThermalPartKind.Vrm &&
        p.Kind != ThermalPartKind.Chipset && p.Kind != ThermalPartKind.Psu), p => Assert.True(p.Detected));
      Assert.All(layout.Parts, p => Assert.Equal(HeatState.Unknown, p.Read().State));
    }

    [Fact]
    public void TwoModulesGoInTheSecondAndFourthSlot() {
      ThermalMapLayout layout = ThermalMapLayout.Create(Inventory(2, 4, 1, 0, true, 0));
      float[] modules = layout.Parts.Where(p => p.Kind == ThermalPartKind.Memory).Select(p => p.Bounds.X).ToArray();
      float[] empty = layout.Slots.Where(s => s.Kind == ThermalPartKind.Memory).Select(s => s.Bounds.X).ToArray();
      Assert.True(empty[0] < modules[0] && modules[0] < empty[1] && empty[1] < modules[1]);
    }

    [Fact]
    public void UnknownPartsAreStillDrawnGreyed() {
      ThermalMapInventory inventory = new ThermalMapInventory();
      ThermalMapLayout layout = ThermalMapLayout.Create(inventory);
      // Processor, two memory modules and three fans are placed but not detected.
      Assert.False(layout.Parts.Single(p => p.Kind == ThermalPartKind.Cpu).Detected);
      Assert.Equal(2, layout.Count(ThermalPartKind.Memory));
      Assert.All(layout.Parts.Where(p => p.Kind == ThermalPartKind.Memory), p => Assert.False(p.Detected));
      Assert.Equal(3, layout.Count(ThermalPartKind.CaseFan));
      Assert.Equal(0, layout.Count(ThermalPartKind.Gpu));
      Assert.Equal(2, layout.Slots.Count(s => s.Kind == ThermalPartKind.M2Drive));
      Assert.Contains("not detected", layout.Parts.Single(p => p.Kind == ThermalPartKind.Cpu).Name);
    }

    [Fact]
    public void CountsAreCappedAndEightSlotsFit() {
      ThermalMapLayout layout = ThermalMapLayout.Create(Inventory(8, 8, 6, 7, true, 9));
      Assert.Equal(8, layout.Count(ThermalPartKind.Memory));
      Assert.Equal(ThermalMapLayout.MaxM2Slots, layout.Count(ThermalPartKind.M2Drive));
      Assert.Equal(ThermalMapLayout.MaxSataBays, layout.Count(ThermalPartKind.SataDrive));
      Assert.Equal(ThermalMapLayout.MaxCaseFans, layout.Count(ThermalPartKind.CaseFan));
      // Everything inside the case; board parts on the board; memory modules never overlap.
      foreach (ThermalMapPart p in layout.Parts)
        Assert.True(ThermalMapLayout.Case.Contains(p.Outline), p.Code);
      RectangleF[] memory = layout.Parts.Where(p => p.Kind == ThermalPartKind.Memory).Select(p => p.Bounds).ToArray();
      for (int i = 1; i < memory.Length; i++)
        Assert.False(memory[i].IntersectsWith(memory[i - 1]));
      foreach (ThermalMapPart p in layout.Parts.Where(p => p.Kind == ThermalPartKind.Cpu || p.Kind == ThermalPartKind.Memory ||
        p.Kind == ThermalPartKind.M2Drive || p.Kind == ThermalPartKind.Chipset))
        Assert.True(ThermalMapLayout.Board.Contains(p.Outline), p.Code);
    }

    [Fact]
    public void FansBlowInAtTheFrontAndOutAtTheBackAndTop() {
      ThermalMapLayout layout = ThermalMapLayout.Create(Inventory(2, 4, 1, 0, true, 6));
      ThermalMapPart[] fans = layout.Parts.Where(p => p.Kind == ThermalPartKind.CaseFan).ToArray();
      Assert.Equal(Airflow.Exhaust, fans[0].Airflow); // rear
      Assert.Equal(Airflow.Intake, fans[1].Airflow);  // front
      Assert.Equal(Airflow.Exhaust, fans[3].Airflow); // top
      Assert.Equal(-1, fans[3].FlowDirection.Y);
      Assert.Equal(HeatState.Unknown, fans[0].Read().State);
    }

    [Fact]
    public void HitTestFindsTheTopmostPart() {
      ThermalMapLayout layout = ThermalMapLayout.Create(Inventory(2, 4, 2, 0, true, 3));
      ThermalMapPart cpu = layout.Parts.Single(p => p.Kind == ThermalPartKind.Cpu);
      RectangleF b = cpu.Bounds;
      Assert.Same(cpu, layout.HitTest(b.X + b.Width / 2, b.Y + b.Height / 2));
      ThermalMapPart gpu = layout.Parts.Single(p => p.Kind == ThermalPartKind.Gpu);
      Assert.Same(gpu, layout.HitTest(gpu.Bounds.X + 10, gpu.Bounds.Y + 10));
      ThermalMapPart vrm = layout.Parts.Single(p => p.Kind == ThermalPartKind.Vrm);
      Assert.Same(vrm, layout.HitTest(vrm.Extra[0].X + 5, vrm.Extra[0].Y + 5));
      Assert.Null(layout.HitTest(2, 2));
    }

    [Fact]
    public void NoGraphicsCardShowsTheIntegratedNote() {
      ThermalMapLayout layout = ThermalMapLayout.Create(Inventory(2, 4, 1, 0, false, 0));
      Assert.True(layout.IntegratedGraphics);
      Assert.Equal(0, layout.Count(ThermalPartKind.Gpu));
      Assert.Single(layout.Slots, s => s.Kind == ThermalPartKind.Gpu);
    }
  }
}
