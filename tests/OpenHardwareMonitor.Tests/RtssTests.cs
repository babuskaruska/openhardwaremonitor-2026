/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.IO.MemoryMappedFiles;
using System.Text;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Integrations;
using OpenHardwareMonitor.Hardware.Integrations.Rtss;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// RTSS is not installed on the test machine, so these tests create a
  /// named shared memory block laid out like RTSSSharedMemoryV2 under a
  /// unique name and point the client at it.
  /// </summary>
  public class RtssOsdTests {

    private sealed class FakeRtss : IDisposable {
      public const int ArrayOffset = 1024;
      public readonly string Name = "OHM-Test-RTSS-" + Guid.NewGuid().ToString("N");
      public readonly int EntrySize;
      public readonly int Entries;
      private readonly MemoryMappedFile file;
      public readonly MemoryMappedViewAccessor View;

      public FakeRtss(int version = 0x0002001A, int entries = 8,
        int entrySize = RtssOsd.ExtendedTextOffset + RtssOsd.ExtendedTextSize + 1024,
        long? capacity = null, int signature = RtssOsd.Signature) {
        EntrySize = entrySize;
        Entries = entries;
        long size = capacity ?? ArrayOffset + (long)entrySize * entries;
        file = MemoryMappedFile.CreateNew(Name, size);
        View = file.CreateViewAccessor();
        View.Write(RtssOsd.SignatureOffset, signature);
        View.Write(RtssOsd.VersionOffset, version);
        View.Write(RtssOsd.OsdEntrySizeOffset, entrySize);
        View.Write(RtssOsd.OsdArrayOffsetOffset, ArrayOffset);
        View.Write(RtssOsd.OsdArraySizeOffset, entries);
      }

      public long Entry(int index) => ArrayOffset + (long)index * EntrySize;

      public string ReadString(long position, int size) {
        byte[] bytes = new byte[size];
        View.ReadArray(position, bytes, 0, size);
        int end = Array.IndexOf(bytes, (byte)0);
        return Encoding.Latin1.GetString(bytes, 0, end < 0 ? size : end);
      }

      public string Owner(int index) => ReadString(Entry(index) + RtssOsd.OwnerOffset, RtssOsd.OwnerSize);
      public string Text(int index) => ReadString(Entry(index) + RtssOsd.ExtendedTextOffset, RtssOsd.ExtendedTextSize);
      public string ShortText(int index) => ReadString(Entry(index) + RtssOsd.TextOffset, RtssOsd.TextSize);

      public void SetOwner(int index, string owner) {
        byte[] bytes = Encoding.ASCII.GetBytes(owner + "\0");
        View.WriteArray(Entry(index) + RtssOsd.OwnerOffset, bytes, 0, bytes.Length);
      }

      public int Frame => View.ReadInt32(RtssOsd.OsdFrameOffset);
      public int Busy {
        get => View.ReadInt32(RtssOsd.BusyOffset);
        set => View.Write(RtssOsd.BusyOffset, value);
      }

      public void Dispose() {
        View.Dispose();
        file.Dispose();
      }
    }

    [Fact]
    public void ReportsNotRunningWithoutSharedMemory() {
      RtssOsd osd = new RtssOsd(mappingName: "OHM-Test-RTSS-absent-" + Guid.NewGuid().ToString("N"));
      Assert.Equal(RtssResult.NotRunning, osd.Update("CPU 50°C"));
      Assert.Equal(RtssResult.NotRunning, osd.Release());
      Assert.False(osd.HoldsSlot);
    }

    [Fact]
    public void ClaimsTheFirstFreeSlotAfterTheReservedOne() {
      using FakeRtss rtss = new FakeRtss();
      RtssOsd osd = new RtssOsd(mappingName: rtss.Name);
      Assert.Equal(RtssResult.Updated, osd.Update("CPU  62°C  35%  88W\nGPU  71°C  98%  210W"));
      Assert.Equal("", rtss.Owner(0));   // left to Afterburner
      Assert.Equal(RtssOsd.DefaultOwner, rtss.Owner(1));
      Assert.Equal("CPU  62°C  35%  88W\nGPU  71°C  98%  210W", rtss.Text(1));
      Assert.Equal(1, rtss.Frame);
      Assert.Equal(0, rtss.Busy);
      Assert.True(osd.HoldsSlot);

      // The same slot is used again, the old text fully replaced.
      Assert.Equal(RtssResult.Updated, osd.Update("CPU 1"));
      Assert.Equal("CPU 1", rtss.Text(1));
      Assert.Equal("", rtss.Owner(2));
      Assert.Equal(2, rtss.Frame);
    }

    [Fact]
    public void SkipsSlotsOfOtherApplications() {
      using FakeRtss rtss = new FakeRtss();
      rtss.SetOwner(1, "HWiNFO");
      rtss.SetOwner(2, "OpenHardwareMonitorX");   // a longer name is not ours
      RtssOsd osd = new RtssOsd(mappingName: rtss.Name);
      Assert.Equal(RtssResult.Updated, osd.Update("hello"));
      Assert.Equal(RtssOsd.DefaultOwner, rtss.Owner(3));
      Assert.Equal("HWiNFO", rtss.Owner(1));
      Assert.Equal("", rtss.Text(1));
    }

    [Fact]
    public void ReportsWhenEverySlotIsTaken() {
      using FakeRtss rtss = new FakeRtss(entries: 3);
      rtss.SetOwner(1, "A");
      rtss.SetOwner(2, "B");
      RtssOsd osd = new RtssOsd(mappingName: rtss.Name);
      Assert.Equal(RtssResult.NoFreeSlot, osd.Update("x"));
      Assert.Equal(0, rtss.Frame);
    }

    [Fact]
    public void WaitsWhileTheRendererHoldsTheLock() {
      using FakeRtss rtss = new FakeRtss();
      RtssOsd osd = new RtssOsd(mappingName: rtss.Name);
      rtss.Busy = 1;
      Assert.Equal(RtssResult.Busy, osd.Update("first"));
      Assert.Equal("", rtss.Text(1));
      Assert.Equal(1, rtss.Busy);   // the renderer's lock is left alone
      rtss.Busy = 0;
      Assert.Equal(RtssResult.Updated, osd.Update("second"));
      Assert.Equal("second", rtss.Text(1));
      Assert.Equal(0, rtss.Busy);
    }

    [Fact]
    public void KeepsOtherBusyBitsIntact() {
      using FakeRtss rtss = new FakeRtss();
      rtss.Busy = 0x10;
      RtssOsd osd = new RtssOsd(mappingName: rtss.Name);
      Assert.Equal(RtssResult.Updated, osd.Update("x"));
      Assert.Equal(0x10, rtss.Busy);
    }

    [Fact]
    public void OldVersionsUseTheShortTextField() {
      using FakeRtss rtss = new FakeRtss(version: 0x00020005, entrySize: 512);
      RtssOsd osd = new RtssOsd(mappingName: rtss.Name);
      Assert.Equal(RtssResult.Updated, osd.Update(new string('a', 300)));
      Assert.Equal(new string('a', 255), rtss.ShortText(1));   // cut to fit with its null
    }

    [Fact]
    public void LongTextIsCutToTheExtendedField() {
      using FakeRtss rtss = new FakeRtss();
      RtssOsd osd = new RtssOsd(mappingName: rtss.Name);
      Assert.Equal(RtssResult.Updated, osd.Update(new string('b', 5000)));
      Assert.Equal(RtssOsd.ExtendedTextSize - 1, rtss.Text(1).Length);
    }

    [Theory]
    [InlineData(0x12345678, 0x0002001A, 8)]                  // wrong signature
    [InlineData(RtssOsd.Signature, 0x00010000, 8)]         // version 1
    [InlineData(RtssOsd.Signature, 0x0002001A, 100000)]    // absurd entry count
    public void RejectsUnknownLayoutsWithoutTouchingThem(int signature, int version, int entries) {
      using FakeRtss rtss = new FakeRtss(version: version, signature: signature, entries: 8);
      rtss.View.Write(RtssOsd.OsdArraySizeOffset, entries);
      RtssOsd osd = new RtssOsd(mappingName: rtss.Name);
      Assert.Equal(RtssResult.Unsupported, osd.Update("x"));
      Assert.Equal("", rtss.Owner(1));
      Assert.Equal(0, rtss.Frame);
    }

    [Fact]
    public void RejectsAnArrayLargerThanTheMapping() {
      // The header claims 8 entries, but only 2 fit in the block.
      int entrySize = RtssOsd.ExtendedTextOffset + RtssOsd.ExtendedTextSize;
      using FakeRtss rtss = new FakeRtss(entries: 8, entrySize: entrySize,
        capacity: FakeRtss.ArrayOffset + entrySize * 2L);
      RtssOsd osd = new RtssOsd(mappingName: rtss.Name);
      // The mapping is rounded up to whole pages, so pick a count that clearly overflows.
      rtss.View.Write(RtssOsd.OsdArraySizeOffset, 200);
      Assert.Equal(RtssResult.Unsupported, osd.Update("x"));
    }

    [Fact]
    public void RejectsEntriesTooSmallForTheirVersion() {
      using FakeRtss rtss = new FakeRtss(version: 0x0002001A, entrySize: 512);
      Assert.Equal(RtssResult.Unsupported, new RtssOsd(mappingName: rtss.Name).Update("x"));
    }

    [Fact]
    public void ReleaseClearsOnlyOurSlot() {
      using FakeRtss rtss = new FakeRtss();
      rtss.SetOwner(1, "HWiNFO");
      RtssOsd osd = new RtssOsd(mappingName: rtss.Name);
      Assert.Equal(RtssResult.Updated, osd.Update("ours"));
      int frame = rtss.Frame;
      Assert.Equal(RtssResult.Released, osd.Release());
      Assert.Equal("", rtss.Owner(2));
      Assert.Equal("", rtss.Text(2));
      Assert.Equal("HWiNFO", rtss.Owner(1));
      Assert.Equal(frame + 1, rtss.Frame);
      Assert.False(osd.HoldsSlot);
      Assert.Equal(RtssResult.NothingToRelease, osd.Release());
    }

    [Fact]
    public void ASecondInstanceFindsTheSameSlot() {
      // After a restart the slot is found by owner name, not remembered.
      using FakeRtss rtss = new FakeRtss();
      Assert.Equal(RtssResult.Updated, new RtssOsd(mappingName: rtss.Name).Update("one"));
      Assert.Equal(RtssResult.Updated, new RtssOsd(mappingName: rtss.Name).Update("two"));
      Assert.Equal("two", rtss.Text(1));
      Assert.Equal("", rtss.Owner(2));
    }

    [Fact]
    public void EncodesForTheAnsiCodePage() {
      Assert.Equal(new byte[] { (byte)'6', (byte)'2', 0xB0, (byte)'C' }, RtssOsd.Encode("62°C"));
      Assert.Equal(new byte[] { (byte)'?', (byte)'a' }, RtssOsd.Encode("✓a"));
      Assert.Equal(new byte[] { (byte)'a', (byte)'b' }, RtssOsd.Encode("a\0b"));
    }

    [Fact]
    public void RejectsBadOwnerNames() {
      Assert.Throws<ArgumentException>(() => new RtssOsd(""));
      Assert.Throws<ArgumentException>(() => new RtssOsd(new string('x', 256)));
    }
  }

  public class RtssOverlayTextTests {

    private static SensorSample S(HardwareType hw, string hwId, SensorType type, float? value,
      string hwName = "Device") {
      return new SensorSample(hwId, hwName, hw, hwId + "/" + type, type.ToString(), type, value);
    }

    [Fact]
    public void OneLinePerDevice() {
      string text = RtssOverlayText.Build(new[] {
        S(HardwareType.CPU, "/cpu/0", SensorType.Temperature, 62.4f),
        S(HardwareType.CPU, "/cpu/0", SensorType.Load, 35.2f),
        S(HardwareType.CPU, "/cpu/0", SensorType.Power, 88.3f),
        S(HardwareType.GpuNvidia, "/gpu/0", SensorType.Temperature, 71f),
        S(HardwareType.GpuNvidia, "/gpu/0", SensorType.Load, 98f),
        S(HardwareType.GpuNvidia, "/gpu/0", SensorType.Power, 210.6f),
      }, false, false);
      Assert.Equal("CPU  62°C  35%  88W\nGPU  71°C  98%  211W", text);
    }

    [Fact]
    public void SingleLineAndFahrenheit() {
      string text = RtssOverlayText.Build(new[] {
        S(HardwareType.CPU, "/cpu/0", SensorType.Temperature, 50f),
        S(HardwareType.GpuAti, "/gpu/0", SensorType.Temperature, 100f),
      }, true, true);
      Assert.Equal("CPU  122°F   GPU  212°F", text);
    }

    [Fact]
    public void NumbersRepeatedLabelsAndShowsMissingValues() {
      string text = RtssOverlayText.Build(new[] {
        S(HardwareType.GpuNvidia, "/gpu/0", SensorType.Load, 10f),
        S(HardwareType.GpuIntel, "/gpu/1", SensorType.Load, null),
      }, false, false);
      Assert.Equal("GPU1  10%\nGPU2  -", text);
    }

    [Fact]
    public void FormatsCompactly() {
      Assert.Equal("4.80GHz", RtssOverlayText.FormatValue(SensorType.Clock, 4800f, false));
      Assert.Equal("800MHz", RtssOverlayText.FormatValue(SensorType.Clock, 800f, false));
      Assert.Equal("1.25V", RtssOverlayText.FormatValue(SensorType.Voltage, 1.25f, false));
      Assert.Equal("1200rpm", RtssOverlayText.FormatValue(SensorType.Fan, 1200f, false));
      Assert.Equal("5.5W", RtssOverlayText.FormatValue(SensorType.Power, 5.5f, false));
      Assert.Equal("-", RtssOverlayText.FormatValue(SensorType.Power, float.NaN, false));
    }

    [Fact]
    public void LabelsStripFormattingTags() {
      Assert.Equal("Fan Hub ab", RtssOverlayText.Label(HardwareType.TBalancer, "<C=FF0000>Fan Hub ab"));
    }
  }
}
