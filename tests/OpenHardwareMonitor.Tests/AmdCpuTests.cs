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
using OpenHardwareMonitor.Hardware.CPU;
using OpenHardwareMonitor.Hardware.LowLevel;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// AMD processor support that can be checked without an AMD processor:
  /// register decoding, the PawnIO module wrappers against a simulated
  /// module, the Ryzen SMU power table and the module selection.
  /// </summary>
  [Collection(Ring0FacadeCollection.Name)]
  public class AmdCpuTests {

    private const float Precision = 0.001f;

    // ---- Zen: temperatures -------------------------------------------------

    [Fact]
    public void TctlIsElevenBitsOfEighthDegrees() {
      Assert.Equal(50f, ZenDecoding.DecodeTctl(400u << 21), Precision);
      Assert.Equal(63.875f, ZenDecoding.DecodeTctl(511u << 21), Precision);
    }

    [Fact]
    public void TctlRangeSelectOrTjSelectSubtracts49() {
      Assert.Equal(50f, ZenDecoding.DecodeTctl((99u * 8) << 21 | 0x80000), Precision);
      Assert.Equal(50f, ZenDecoding.DecodeTctl((99u * 8) << 21 | 0x30000), Precision);
      // Only one of the two TJ_SEL bits is not the offset encoding.
      Assert.Equal(99f, ZenDecoding.DecodeTctl((99u * 8) << 21 | 0x10000), Precision);
    }

    [Theory]
    [InlineData("AMD Ryzen 7 1800X Eight-Core Processor", 20f)]
    [InlineData("AMD Ryzen 5 1600X Six-Core Processor", 20f)]
    [InlineData("AMD Ryzen 7 2700X Eight-Core Processor", 10f)]
    [InlineData("AMD Ryzen Threadripper 2950X 16-Core Processor", 27f)]
    [InlineData("AMD Ryzen 9 5950X 16-Core Processor", 0f)]
    [InlineData("", 0f)]
    [InlineData(null, 0f)]
    public void TctlOffsetsFollowK10Temp(string? name, float offset) {
      Assert.Equal(offset, ZenDecoding.GetTctlOffset(name));
    }

    [Fact]
    public void CcdTemperatureNeedsTheValidBit() {
      Assert.Equal(60f, ZenDecoding.DecodeCcdTemperature(0x800 | (109u * 8)) ?? 0, Precision);
      Assert.Null(ZenDecoding.DecodeCcdTemperature(109u * 8));
      // 0x7FF would be 206.9 °C: not a temperature.
      Assert.Null(ZenDecoding.DecodeCcdTemperature(0xFFF));
    }

    [Theory]
    [InlineData(0x17u, 0x01u, 0x00059954u, 4)]   // Zen (Summit Ridge)
    [InlineData(0x17u, 0x71u, 0x00059954u, 8)]   // Zen 2 (Matisse)
    [InlineData(0x17u, 0x31u, 0x00059954u, 8)]   // Zen 2 Threadripper
    [InlineData(0x19u, 0x21u, 0x00059954u, 8)]   // Zen 3 (Vermeer)
    [InlineData(0x19u, 0x50u, 0x00059954u, 8)]   // Zen 3 (Cezanne)
    [InlineData(0x19u, 0x44u, 0x00059B00u, 8)]   // Zen 3+ (Rembrandt)
    [InlineData(0x19u, 0x61u, 0x00059B08u, 8)]   // Zen 4 (Raphael)
    [InlineData(0x19u, 0x11u, 0x00059B00u, 12)]  // Zen 4 (Genoa)
    [InlineData(0x1Au, 0x44u, 0x00059B08u, 8)]   // Zen 5 (Granite Ridge)
    [InlineData(0x1Au, 0x08u, 0x000599F0u, 16)]  // Zen 5 Threadripper (Shimada Peak)
    public void CcdLayoutFollowsTheModel(uint family, uint model, uint address, int count) {
      (uint actualAddress, int actualCount) = ZenDecoding.GetCcdLayout(family, model);
      Assert.Equal(address, actualAddress);
      Assert.Equal(count, actualCount);
    }

    [Fact]
    public void UnknownModelsHaveNoCcdTemperatures() {
      Assert.Equal(0, ZenDecoding.GetCcdLayout(0x19, 0x30).Count);
      Assert.Equal(0, ZenDecoding.GetCcdLayout(0x1A, 0x24).Count);
    }

    // ---- Zen: voltages -----------------------------------------------------

    [Fact]
    public void SviLayoutsMatchLibreHardwareMonitor() {
      ZenSviLayout matisse = ZenDecoding.GetSviLayout(0x17, 0x71)!.Value;
      Assert.Equal(0x0005A010u, matisse.CorePlane);
      Assert.Equal(0x0005A00Cu, matisse.SocPlane);
      ZenSviLayout threadripper = ZenDecoding.GetSviLayout(0x17, 0x31)!.Value;
      Assert.Equal(0x0005A014u, threadripper.CorePlane);
      ZenSviLayout zen = ZenDecoding.GetSviLayout(0x17, 0x01)!.Value;
      Assert.Equal(0x0005A00Cu, zen.CorePlane);
      Assert.False(zen.SocAlwaysValid);
      Assert.True(ZenDecoding.GetSviLayout(0x19, 0x21)!.Value.SocAlwaysValid);
    }

    [Fact]
    public void Svi3ProcessorsHaveNoSvi2Layout() {
      Assert.Null(ZenDecoding.GetSviLayout(0x19, 0x61));
      Assert.Null(ZenDecoding.GetSviLayout(0x1A, 0x44));
      Assert.False(ZenDecoding.UsesSvi2Vid(0x19, 0x61));
      Assert.False(ZenDecoding.UsesSvi2Vid(0x19, 0x44));
      Assert.False(ZenDecoding.UsesSvi2Vid(0x1A, 0x44));
      Assert.True(ZenDecoding.UsesSvi2Vid(0x17, 0x71));
      Assert.True(ZenDecoding.UsesSvi2Vid(0x19, 0x21));
    }

    [Fact]
    public void Svi2VoltagesStepDownFrom1550Millivolts() {
      Assert.Equal(1.05f, ZenDecoding.DecodeSvi2Telemetry(80u << 16 | 0x12), Precision);
      Assert.Equal(1.55f, ZenDecoding.DecodeSvi2Vid(0), Precision);
      Assert.Equal(0x48u, ZenDecoding.GetCurrentVid(0x48u << 14 | 0x0888));
    }

    // ---- Zen: clocks and power ---------------------------------------------

    [Fact]
    public void PstateMultiplierUsesFidOverDivisorBeforeZen5() {
      Assert.Equal(34.0, ZenDecoding.GetPstateMultiplier(0x17, 8u << 8 | 136), 6);
      Assert.Equal(0.0, ZenDecoding.GetPstateMultiplier(0x19, 0x88), 6);
    }

    [Fact]
    public void Zen5PstateMultiplierIsFiveMegahertzSteps() {
      Assert.Equal(37.5, ZenDecoding.GetPstateMultiplier(0x1A, 750), 6);
    }

    [Fact]
    public void CoreClockFollowsThePstateAndScalesByAperfOverMperf() {
      double clock = ZenDecoding.GetCoreClock(0x19, 8u << 8 | 144, 100, 0, 0,
        out double multiplier);
      Assert.Equal(36.0, multiplier, 6);
      Assert.Equal(3600.0, clock, 6);

      clock = ZenDecoding.GetCoreClock(0x19, 8u << 8 | 144, 100, 1000, 2000, out _);
      Assert.Equal(1800.0, clock, 6);

      // APERF ahead of MPERF (boost) leaves the P-state clock as it is.
      clock = ZenDecoding.GetCoreClock(0x19, 8u << 8 | 144, 100, 3000, 2000, out _);
      Assert.Equal(3600.0, clock, 6);

      clock = ZenDecoding.GetCoreClock(0x1A, 1000, 100, 0, 0, out multiplier);
      Assert.Equal(5000.0, clock, 6);
      Assert.Equal(50.0, multiplier, 6);
    }

    [Fact]
    public void EffectiveClockIsCyclesPerMicrosecond() {
      Assert.Equal(4200.0, ZenDecoding.GetEffectiveClock(2_100_000_000, 0.5), 3);
      Assert.Equal(0.0, ZenDecoding.GetEffectiveClock(1000, 0), 6);
    }

    [Fact]
    public void EnergyUnitAndCounterWrap() {
      Assert.Equal(1.0 / 65536, ZenDecoding.GetEnergyUnit(16u << 8 | 0x0A0003), 12);
      Assert.Equal(0x20u, ZenDecoding.GetEnergyDelta(0xFFFFFFF0, 0x10));
      Assert.Equal(5u, ZenDecoding.GetEnergyDelta(10, 15));
    }

    [Theory]
    [InlineData(0x17u, 0x01u, "Zen")]
    [InlineData(0x17u, 0x08u, "Zen+")]
    [InlineData(0x17u, 0x18u, "Zen+")]
    [InlineData(0x17u, 0x71u, "Zen 2")]
    [InlineData(0x19u, 0x21u, "Zen 3")]
    [InlineData(0x19u, 0x44u, "Zen 3+")]
    [InlineData(0x19u, 0x61u, "Zen 4")]
    [InlineData(0x19u, 0x11u, "Zen 4")]
    [InlineData(0x19u, 0xA0u, "Zen 4c")]
    [InlineData(0x1Au, 0x44u, "Zen 5")]
    public void MicroarchitectureNames(uint family, uint model, string name) {
      Assert.Equal(name, ZenDecoding.GetMicroarchitecture(family, model));
    }

    [Fact]
    public void LimitsAreReachedAtNinetyEightPercent() {
      Assert.True(ZenDecoding.IsAtLimit(140f, 142f));
      Assert.False(ZenDecoding.IsAtLimit(120f, 142f));
      Assert.False(ZenDecoding.IsAtLimit(null, 142f));
      Assert.False(ZenDecoding.IsAtLimit(140f, 0f));
      Assert.True(ZenDecoding.IsAtLimit(94.5f, 95f, thermal: true));
      Assert.False(ZenDecoding.IsAtLimit(90f, 95f, thermal: true));
    }

    [Fact]
    public void ImplausibleLimitsAreRejected() {
      Assert.True(ZenDecoding.IsPlausibleLimit(SmuRole.PptLimit, 142));
      Assert.False(ZenDecoding.IsPlausibleLimit(SmuRole.PptLimit, 0.5f));
      Assert.False(ZenDecoding.IsPlausibleLimit(SmuRole.ThermalLimit, 300));
      Assert.True(ZenDecoding.IsPlausibleLimit(SmuRole.Tdc, 0.5f));
    }

    [Fact]
    public void PowerTableSlotsIgnoreZeroAndOutOfRange() {
      float[] table = { 0, 1.5f, float.NaN };
      Assert.Null(ZenDecoding.ReadSlot(table, 0));
      Assert.Equal(1.5f, ZenDecoding.ReadSlot(table, 1));
      Assert.Null(ZenDecoding.ReadSlot(table, 2));
      Assert.Null(ZenDecoding.ReadSlot(table, 3));
      Assert.Null(ZenDecoding.ReadSlot(null, 0));
    }

    // ---- families 10h-16h and 0Fh ------------------------------------------

    [Fact]
    public void K10TemperatureDecoding() {
      Assert.Equal(60f, K10Decoding.DecodeTemperature(0x10, 0x04, (60u * 8) << 21), Precision);
      Assert.Equal(60f, K10Decoding.DecodeTemperature(0x15, 0x30,
        ((109u * 8) << 21) | 0x30000), Precision);
      // Bulldozer (15h model 0xh) drops the two lowest bits.
      Assert.Equal(100f, K10Decoding.DecodeTemperature(0x15, 0x02,
        ((149u * 8 + 3) << 21) | 0x30000), Precision);
      // Without TJ_SEL the raw value stands.
      Assert.Equal(109f, K10Decoding.DecodeTemperature(0x16, 0x30, (109u * 8) << 21), Precision);
    }

    [Fact]
    public void K10SmuTemperatureOnlyOnCarrizoAndBristolRidge() {
      Assert.True(K10Decoding.HasSmuTemperature(0x15, 0x60));
      Assert.True(K10Decoding.HasSmuTemperature(0x15, 0x70));
      Assert.False(K10Decoding.HasSmuTemperature(0x15, 0x30));
      Assert.False(K10Decoding.HasSmuTemperature(0x16, 0x60));
    }

    [Fact]
    public void K10CoreMultipliers() {
      Assert.Equal(15.0, K10Decoding.GetCoreMultiplier(0x10, 0x0E, 0), 6);
      Assert.Equal(7.5, K10Decoding.GetCoreMultiplier(0x15, 1u << 6 | 0x0E, 0), 6);
      Assert.Equal(12.0, K10Decoding.GetCoreMultiplier(0x12, 8u << 4 | 2, 0), 6);
      Assert.Equal(14.0, K10Decoding.GetCoreMultiplier(0x14, 1u << 4, 0x0C), 6);
      Assert.Equal(1.0, K10Decoding.GetCoreMultiplier(0x13, 0, 0), 6);
    }

    [Fact]
    public void K10TimeStampCounterMultiplierFromTheModuleMeasurement() {
      // 3000 MHz core at multiplier 15 means a 200 MHz bus; the TSC runs at
      // 3000 MHz, so its multiplier is 15.
      Assert.Equal(15.0, K10Decoding.GetTimeStampCounterMultiplier(300, 15, 3000,
        10_000_000), 6);
      Assert.Equal(0.0, K10Decoding.GetTimeStampCounterMultiplier(0, 15, 3000, 10_000_000), 6);
    }

    [Fact]
    public void K10Voltages() {
      (float core, float northbridge) = K10Decoding.DecodeVoltages(false,
        0x20u << 9 | 0x10u << 25);
      Assert.Equal(1.15f, core, Precision);
      Assert.Equal(1.35f, northbridge, Precision);
      (core, _) = K10Decoding.DecodeVoltages(true, 0x40u << 9);
      Assert.Equal(1.15f, core, Precision);
      Assert.Equal(0f, K10Decoding.Svi2Voltage(0xF8));
      Assert.Equal(0f, K10Decoding.Svi1Voltage(0x7C));
    }

    [Fact]
    public void K8ThermtripAndFidVid() {
      Assert.Equal(-28f, K8Decoding.GetTemperatureOffset(0x6B));
      Assert.Equal(-49f, K8Decoding.GetTemperatureOffset(0x4B));
      Assert.Equal(-49f, K8Decoding.GetTemperatureOffset(0x7C));
      Assert.Equal(31f, K8Decoding.DecodeThermtrip(80u << 16, -49), Precision);
      (double current, double maximum) = K8Decoding.DecodeFidVid(0x0E | 0x10u << 16);
      Assert.Equal(11.0, current, 6);
      Assert.Equal(12.0, maximum, 6);
    }

    // ---- module wrappers ---------------------------------------------------

    [Fact]
    public void Family17ModuleReadsSmnAndMsrs() {
      FakePawnIoModule fake = new FakePawnIoModule()
        .On("ioctl_read_smn", (input, output) => {
          output[0] = input[0] == ZenDecoding.ThmTconCurTmp ? 0x32000000ul : 0;
          return true;
        })
        .On("ioctl_read_msr", (input, output) => {
          if (input[0] != ZenDecoding.MsrPwrUnit)
            return false;
          output[0] = 0x000A1003;
          return true;
        });
      AmdFamily17Module module = new AmdFamily17Module(fake);

      Assert.True(module.TryReadSmn(ZenDecoding.ThmTconCurTmp, out uint tctl));
      Assert.Equal(50f, ZenDecoding.DecodeTctl(tctl), Precision);
      Assert.True(module.TryReadMsr(ZenDecoding.MsrPwrUnit, out ulong unit));
      Assert.Equal(0x000A1003ul, unit);
      // The whitelist refuses everything else.
      Assert.False(module.TryReadMsr(0x10, out ulong refused));
      Assert.Equal(0ul, refused);
    }

    [Fact]
    public void Family10ModuleArguments() {
      FakePawnIoModule fake = new FakePawnIoModule()
        .On("ioctl_read_miscctl", (input, output) => {
          output[0] = input[0] * 0x1000 + input[1];
          return true;
        })
        .On("ioctl_measure_tsc_multiplier", (input, output) => {
          output[0] = 300;
          output[1] = 0x0E;
          return input.Length == 0;
        });
      AmdFamily10Module module = new AmdFamily10Module(fake);

      Assert.True(module.TryReadMiscCtl(1, K10Decoding.ReportedTemperatureControl,
        out uint value));
      Assert.Equal(0x10A4u, value);
      Assert.True(module.TryMeasureTscMultiplier(out ulong counts, out uint cofVid));
      Assert.Equal(300ul, counts);
      Assert.Equal(0x0Eu, cofVid);
      Assert.False(module.TryReadSmu(K10Decoding.SmuReportedTemperatureControl, out _));
      Assert.False(module.TryReadCstateResidency(out _, out _));
    }

    [Fact]
    public void Family0FModuleSelectsProcessorAndCore() {
      FakePawnIoModule fake = new FakePawnIoModule()
        .On("ioctl_get_thermtrip", (input, output) => {
          output[0] = (input[0] * 2 + input[1] + 70) << 16;
          return input[0] < 2 && input[1] < 2;
        });
      AmdFamily0FModule module = new AmdFamily0FModule(fake);

      Assert.True(module.TryGetThermtrip(0, 1, out uint value));
      Assert.Equal(71u, value >> 16);
      Assert.False(module.TryGetThermtrip(0, 2, out _));
    }

    // ---- Ryzen SMU ---------------------------------------------------------

    private static FakePawnIoModule SmuModule(int codeName, uint version, float[] table,
      Action? onUpdate = null) {
      return new FakePawnIoModule()
        .On("ioctl_get_code_name", (input, output) => {
          output[0] = unchecked((ulong)codeName);
          return true;
        })
        .On("ioctl_get_smu_version", (input, output) => {
          output[0] = 0x00544700;     // 84.71.0
          return true;
        })
        .On("ioctl_resolve_pm_table", (input, output) => {
          output[0] = version;
          output[1] = 0xDEAD0000;
          return true;
        })
        .On("ioctl_update_pm_table", (input, output) => {
          onUpdate?.Invoke();
          return true;
        })
        .On("ioctl_read_pm_table", (input, output) => {
          byte[] bytes = new byte[output.Length * 8];
          Buffer.BlockCopy(table, 0, bytes, 0, Math.Min(bytes.Length, table.Length * 4));
          Buffer.BlockCopy(bytes, 0, output, 0, bytes.Length);
          return true;
        });
    }

    private static float[] GraniteRidgeTable() {
      float[] table = new float[0x994 / 4];
      table[0] = 162;      // PPT limit
      table[1] = 160.5f;   // PPT
      table[8] = 120;      // TDC limit
      table[9] = 60;       // TDC
      table[10] = 95;      // thermal limit
      table[11] = 72;      // package
      table[51] = 100;     // EDC
      table[63] = 180;     // EDC limit
      table[71] = 2000;    // FCLK
      table[79] = 3000;    // MCLK
      table[333] = 65;     // core 1 temperature
      table[317] = 1.2f;   // core 1 voltage
      return table;
    }

    [Fact]
    public void GraniteRidgeTableIsResolvedAndDecoded() {
      using RyzenSmu smu = new RyzenSmu(new RyzenSmuModule(
        SmuModule((int)SmuCodeName.GraniteRidge, 0x00621202, GraniteRidgeTable())));

      Assert.Equal(SmuCodeName.GraniteRidge, smu.CodeName);
      Assert.Equal("Granite Ridge", smu.CodeNameText);
      Assert.Equal(0x00621202u, smu.PmTableVersion);
      Assert.Equal(0x994u, smu.PmTableSize);
      Assert.Equal(0x00544700u, smu.SmuVersion);
      Assert.True(smu.CanReadTable);
      Assert.NotEmpty(smu.Sensors);
      Assert.NotNull(smu.PerCoreLayout);

      float[]? table = smu.ReadTable();
      Assert.NotNull(table);
      Assert.Equal(0x994 / 4, table!.Length);
      Assert.Equal(160.5f, table[1]);
      Assert.Equal(3000f, table[79]);
      Assert.Equal(65f, table[smu.PerCoreLayout!.Temperature]);
    }

    [Fact]
    public void TableIsReadAgainWhileTheFirstSlotIsZero() {
      int updates = 0;
      float[] table = GraniteRidgeTable();
      table[0] = 0;
      using RyzenSmu smu = new RyzenSmu(new RyzenSmuModule(
        SmuModule((int)SmuCodeName.GraniteRidge, 0x00621202, table, () => updates++)));
      Assert.NotNull(smu.ReadTable());
      Assert.Equal(2, updates);
    }

    [Fact]
    public void UnknownTableVersionReadsNothing() {
      using RyzenSmu smu = new RyzenSmu(new RyzenSmuModule(
        SmuModule((int)SmuCodeName.GraniteRidge, 0x00620205, GraniteRidgeTable())));
      Assert.False(smu.CanReadTable);
      Assert.Empty(smu.Sensors);
      Assert.Null(smu.ReadTable());
      Assert.Contains("is unknown", smu.GetReport());
    }

    [Fact]
    public void MissingModuleIsReportedNotThrown() {
      using RyzenSmu smu = new RyzenSmu(null);
      Assert.False(smu.CanReadTable);
      Assert.Equal(SmuCodeName.Undefined, smu.CodeName);
      Assert.Contains("not loaded", smu.GetReport());
    }

    [Fact]
    public void DisposingTheSmuClosesTheModule() {
      FakePawnIoModule fake = SmuModule((int)SmuCodeName.Vermeer, 0x00380805, new float[600]);
      RyzenSmu smu = new RyzenSmu(new RyzenSmuModule(fake));
      smu.Dispose();
      Assert.True(fake.Disposed);
    }

    [Fact]
    public void TableDecodingPacksTwoFloatsPerWord() {
      ulong word = (ulong)BitConverter.SingleToUInt32Bits(2.5f) << 32 |
        BitConverter.SingleToUInt32Bits(1.25f);
      float[] table = RyzenSmu.Decode(new[] { word, word }, 12);
      Assert.Equal(new[] { 1.25f, 2.5f, 1.25f }, table);
    }

    [Theory]
    [InlineData((int)SmuCodeName.Matisse, 0x240903u, 0x518u)]
    [InlineData((int)SmuCodeName.Vermeer, 0x380805u, 0x8F0u)]
    [InlineData((int)SmuCodeName.Raphael, 0x540004u, 0x948u)]
    [InlineData((int)SmuCodeName.GraniteRidge, 0x621202u, 0x994u)]
    [InlineData((int)SmuCodeName.RavenRidge, 0x1E0004u, 0x6ACu)]
    [InlineData((int)SmuCodeName.Picasso, 0x1E0004u, 0x6ACu)]
    [InlineData((int)SmuCodeName.Cezanne, 0x400005u, 0x944u)]
    [InlineData((int)SmuCodeName.Renoir, 0x370003u, 0x88Cu)]
    [InlineData((int)SmuCodeName.GraniteRidge, 0x620205u, 0u)]
    [InlineData((int)SmuCodeName.Phoenix, 0x4C0006u, 0u)]
    public void TableSizes(int codeName, uint version, uint size) {
      Assert.Equal(size, RyzenSmu.GetTableSize((SmuCodeName)codeName, version));
    }

    public static IEnumerable<object[]> LayoutsWithTheirCodeName() {
      yield return new object[] { (int)SmuCodeName.RavenRidge, 0x001E0004u };
      yield return new object[] { (int)SmuCodeName.Matisse, 0x00240903u };
      yield return new object[] { (int)SmuCodeName.Vermeer, 0x00380805u };
      yield return new object[] { (int)SmuCodeName.Raphael, 0x00540004u };
      yield return new object[] { (int)SmuCodeName.GraniteRidge, 0x00621202u };
    }

    [Theory]
    [MemberData(nameof(LayoutsWithTheirCodeName))]
    public void EveryLayoutFitsItsTableAndNamesAreUnique(int codeName, uint version) {
      uint size = RyzenSmu.GetTableSize((SmuCodeName)codeName, version);
      Assert.True(size > 0);
      IReadOnlyList<SmuSensorDefinition> layout = RyzenSmu.GetLayout(version);
      Assert.NotEmpty(layout);
      foreach (SmuSensorDefinition d in layout)
        Assert.InRange(d.Index, 0, (int)(size / 4) - 1);
      Assert.Equal(layout.Count, layout.Select(d => (d.Name, d.Type)).Distinct().Count());
      Assert.Equal(layout.Count, layout.Select(d => d.Index).Distinct().Count());

      SmuPerCoreLayout? perCore = RyzenSmu.GetPerCoreLayout(version);
      if (perCore != null)
        Assert.InRange(perCore.Frequency + 15, 0, (int)(size / 4) - 1);
    }

    [Fact]
    public void EveryKnownLayoutIsCoveredByTheSizeTest() {
      Assert.Equal(LayoutsWithTheirCodeName().Select(o => (uint)o[1]).OrderBy(v => v),
        RyzenSmu.KnownLayoutVersions.OrderBy(v => v));
    }

    [Fact]
    public void RolesHaveTheRightSensorTypes() {
      foreach (uint version in RyzenSmu.KnownLayoutVersions) {
        foreach (SmuSensorDefinition d in RyzenSmu.GetLayout(version)) {
          switch (d.Role) {
            case SmuRole.Ppt:
            case SmuRole.PptLimit:
              Assert.Equal(SensorType.Power, d.Type);
              break;
            case SmuRole.Tdc:
            case SmuRole.TdcLimit:
            case SmuRole.Edc:
            case SmuRole.EdcLimit:
              Assert.Equal(SensorType.Current, d.Type);
              break;
            case SmuRole.ThermalLimit:
            case SmuRole.Temperature:
              Assert.Equal(SensorType.Temperature, d.Type);
              break;
          }
        }
      }
    }

    [Theory]
    [InlineData((int)SmuCodeName.GraniteRidge, "Granite Ridge")]
    [InlineData((int)SmuCodeName.RavenRidge2, "Raven Ridge 2")]
    [InlineData((int)SmuCodeName.KrackanPoint2, "Krackan Point 2")]
    [InlineData((int)SmuCodeName.Undefined, null)]
    public void CodeNamesAreReadable(int codeName, string? text) {
      Assert.Equal(text, RyzenSmu.FormatCodeName((SmuCodeName)codeName));
    }

    [Fact]
    public void CodeNameNumbersMatchTheModule() {
      // RyzenSMU.p numbers its code names in this order.
      Assert.Equal(3, (int)SmuCodeName.Matisse);
      Assert.Equal(11, (int)SmuCodeName.Vermeer);
      Assert.Equal(16, (int)SmuCodeName.Raphael);
      Assert.Equal(17, (int)SmuCodeName.GraniteRidge);
      Assert.Equal(38, (int)SmuCodeName.ShimadaPeak);
      Assert.Equal(41, (int)SmuCodeName.StoneyRidge);
    }

    // ---- limits ------------------------------------------------------------

    [Fact]
    public void AmdLimitsDescribeThemselves() {
      CpuPowerLimits limits = new CpuPowerLimits {
        PptWatts = 162, TdcAmps = 120, EdcAmps = 180, TjMax = 95
      };
      Assert.True(limits.IsAmd);
      Assert.Equal("PPT 162 W; TDC 120 A; EDC 180 A; thermal limit 95 °C", limits.Describe());
      Assert.False(new CpuPowerLimits { Pl1Watts = 125 }.IsAmd);
    }

    // ---- module selection --------------------------------------------------

    [Theory]
    [InlineData(false, 0x06u, "IntelMSR")]
    [InlineData(true, 0x0Fu, "AMDFamily0F")]
    [InlineData(true, 0x10u, "AMDFamily10")]
    [InlineData(true, 0x15u, "AMDFamily10")]
    [InlineData(true, 0x16u, "AMDFamily10")]
    [InlineData(true, 0x17u, "AMDFamily17")]
    [InlineData(true, 0x19u, "AMDFamily17")]
    [InlineData(true, 0x1Au, "AMDFamily17")]
    [InlineData(true, 0x1Bu, null)]
    [InlineData(true, 0x0Eu, null)]
    public void CpuModuleFollowsTheFamily(bool amd, uint family, string? module) {
      Assert.Equal(module, PawnIoModuleMap.GetCpuModule(amd, family));
    }

    [Theory]
    [InlineData(0x000B0671u, 0x06u)]    // Raptor Lake
    [InlineData(0x00A60F12u, 0x19u)]    // Raphael
    [InlineData(0x00B40F40u, 0x1Au)]    // Granite Ridge
    [InlineData(0x00870F10u, 0x17u)]    // Matisse
    [InlineData(0x00020F32u, 0x0Fu)]    // Athlon 64 X2
    public void FamilyIncludesTheExtendedFamily(uint eax, uint family) {
      Assert.Equal(family, PawnIoModuleMap.DecodeFamily(eax));
    }

    [Fact]
    public void RequiredModulesPerPlatform() {
      Assert.Equal(new[] { "IntelMSR", "LpcIO", "SmbusI801" },
        PawnIoModuleMap.GetRequiredModules(false, 6));
      Assert.Equal(new[] { "AMDFamily17", "RyzenSMU", "LpcIO", "SmbusPIIX4" },
        PawnIoModuleMap.GetRequiredModules(true, 0x1A));
      Assert.Equal(new[] { "AMDFamily10", "LpcIO" },
        PawnIoModuleMap.GetRequiredModules(true, 0x15));
      Assert.Equal(new[] { "AMDFamily0F", "LpcIO" },
        PawnIoModuleMap.GetRequiredModules(true, 0x0F));
      Assert.Equal(new[] { "SmbusI801", "SmbusNCT6793" },
        PawnIoModuleMap.GetSmbusCandidates(false, 6));
      Assert.Equal(new[] { "SmbusNCT6793" }, PawnIoModuleMap.GetSmbusCandidates(true, 0x10));
    }

    [Fact]
    public void EveryRequiredModuleIsDownloadedBySetup() {
      foreach ((bool amd, uint family) in new[] {
        (false, 6u), (true, 0x0Fu), (true, 0x10u), (true, 0x17u), (true, 0x19u), (true, 0x1Au)
      }) {
        foreach (string module in PawnIoModuleMap.GetRequiredModules(amd, family))
          Assert.Equal(module, PawnIoModuleInstaller.GetModuleName(module + ".bin"));
        foreach (string module in PawnIoModuleMap.GetSmbusCandidates(amd, family))
          Assert.Equal(module, PawnIoModuleInstaller.GetModuleName(module + ".bin"));
      }
    }

    [Fact]
    public void ModuleNamesJoinAsASentence() {
      Assert.Equal("", PawnIoSetupStatus.JoinNames(new string[0]));
      Assert.Equal("A", PawnIoSetupStatus.JoinNames(new[] { "A" }));
      Assert.Equal("A and B", PawnIoSetupStatus.JoinNames(new[] { "A", "B" }));
      Assert.Equal("A, B and C", PawnIoSetupStatus.JoinNames(new[] { "A", "B", "C" }));
    }

    [Fact]
    public void BackendOpensAdditionalModulesAndExposesTheCpuModule() {
      FakePawnIoModule cpu = new FakePawnIoModule();
      FakePawnIoModule smu = new FakePawnIoModule();
      List<string> requested = new List<string>();
      using PawnIoBackend backend = new PawnIoBackend(cpu, null, name => {
        requested.Add(name);
        return name == "RyzenSMU" ? smu : null;
      });

      Assert.Same(cpu, backend.CpuModule);
      Assert.Same(smu, backend.TryOpenAdditionalModule("RyzenSMU", out string? error));
      Assert.Null(error);
      Assert.Null(backend.TryOpenAdditionalModule("SmbusPIIX4", out error));
      Assert.NotNull(error);
      Assert.Equal(new[] { "RyzenSMU", "SmbusPIIX4" }, requested);
    }

    [Fact]
    public void Ring0RoutesModuleRequestsToPawnIo() {
      FakePawnIoModule cpu = new FakePawnIoModule();
      FakePawnIoModule smbus = new FakePawnIoModule();
      PawnIoBackend backend = new PawnIoBackend(cpu, null,
        name => name == "SmbusI801" ? smbus : null);
      ILowLevelBackend previous = Ring0.SetBackendForTesting(backend);
      try {
        Assert.Same(cpu, Ring0.CpuModule);
        Assert.Same(smbus, Ring0.TryOpenModule("SmbusI801", out _));
        Assert.Null(Ring0.TryOpenModule("SmbusPIIX4", out string? error));
        Assert.NotNull(error);
      } finally {
        Ring0.SetBackendForTesting(previous);
      }

      ILowLevelBackend nullBackend = new NullBackend();
      previous = Ring0.SetBackendForTesting(nullBackend);
      try {
        Assert.Null(Ring0.CpuModule);
        Assert.Null(Ring0.TryOpenModule("RyzenSMU", out string? error));
        Assert.Equal("PawnIO is not active.", error);
      } finally {
        Ring0.SetBackendForTesting(previous);
      }
    }
  }
}
