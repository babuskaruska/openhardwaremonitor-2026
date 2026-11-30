/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading;
using OpenHardwareMonitor.GUI.Widgets;
using OpenHardwareMonitor.Hardware;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public sealed class WidgetLayoutTests {

    [Fact]
    public void SizesGrowFromCompactToLarge() {
      WidgetLayout compact = WidgetLayout.Compute(WidgetKind.Cpu, WidgetSize.Compact, 96, 4, 0, true);
      WidgetLayout normal = WidgetLayout.Compute(WidgetKind.Cpu, WidgetSize.Normal, 96, 4, 0, true);
      WidgetLayout large = WidgetLayout.Compute(WidgetKind.Cpu, WidgetSize.Large, 96, 4, 0, true);
      Assert.True(compact.Size.Width < normal.Size.Width && normal.Size.Width < large.Size.Width);
      Assert.True(compact.Size.Height < normal.Size.Height && normal.Size.Height < large.Size.Height);
      Assert.Equal(WidgetLayout.LogicalWidth(WidgetSize.Normal), normal.Size.Width);
    }

    [Fact]
    public void ScalesWithDpi() {
      WidgetLayout at100 = WidgetLayout.Compute(WidgetKind.Gpu, WidgetSize.Normal, 96, 4, 0, true);
      WidgetLayout at150 = WidgetLayout.Compute(WidgetKind.Gpu, WidgetSize.Normal, 144, 4, 0, true);
      Assert.Equal((int)Math.Round(at100.Size.Width * 1.5), at150.Size.Width);
      Assert.InRange(at150.Size.Height, at100.Size.Height * 1.5 - 4, at100.Size.Height * 1.5 + 4);
      Assert.Equal(1.5f, at150.Scale);
    }

    [Fact]
    public void HardwareCardsShowAtMostTheirSizesRows() {
      WidgetLayout two = WidgetLayout.Compute(WidgetKind.Cpu, WidgetSize.Compact, 96, 2, 0, false);
      WidgetLayout six = WidgetLayout.Compute(WidgetKind.Cpu, WidgetSize.Compact, 96, 6, 0, false);
      Assert.Equal(two.Size, six.Size);
      Assert.Equal(2, six.Rows);
      WidgetLayout three = WidgetLayout.Compute(WidgetKind.Cpu, WidgetSize.Large, 96, 3, 0, false);
      WidgetLayout four = WidgetLayout.Compute(WidgetKind.Cpu, WidgetSize.Large, 96, 4, 0, false);
      Assert.Equal(three.RowHeight, four.Size.Height - three.Size.Height);
    }

    [Fact]
    public void SensorsWidgetGrowsWithEveryRowAndHeading() {
      WidgetLayout a = WidgetLayout.Compute(WidgetKind.Custom, WidgetSize.Normal, 96, 10, 0, false);
      WidgetLayout b = WidgetLayout.Compute(WidgetKind.Custom, WidgetSize.Normal, 96, 11, 2, false);
      Assert.Equal(a.RowHeight + 2 * a.HeadingHeight, b.Size.Height - a.Size.Height);
      Assert.True(a.Hero.IsEmpty);
      Assert.True(a.Spark.IsEmpty);
      // Empty: room for the hint.
      WidgetLayout empty = WidgetLayout.Compute(WidgetKind.Custom, WidgetSize.Normal, 96, 0, 0, false);
      Assert.True(empty.Size.Height >= empty.RowsTop + 3 * empty.RowHeight);
    }

    [Fact]
    public void EverythingStaysInsideTheCard() {
      foreach (WidgetSize size in Enum.GetValues(typeof(WidgetSize)))
        foreach (int dpi in new[] { 96, 120, 144, 192 }) {
          WidgetLayout layout = WidgetLayout.Compute(WidgetKind.Network, size, dpi, 6, 0, true);
          Rectangle card = new Rectangle(Point.Empty, layout.Size);
          Assert.True(card.Contains(layout.Header));
          Assert.True(card.Contains(layout.Hero));
          Assert.True(card.Contains(layout.Spark));
          Assert.True(layout.RowsTop + layout.Rows * layout.RowHeight <= layout.Size.Height);
          if (size == WidgetSize.Compact)
            Assert.True(layout.Hero.IntersectsWith(layout.Spark)); // the trend shares the headline's line
          else
            Assert.True(layout.Spark.Top >= layout.Hero.Bottom);
        }
    }
  }

  public sealed class WidgetSnapTests {

    private static readonly Rectangle[] Screen = { new Rectangle(0, 0, 1920, 1040) };
    private static readonly Rectangle[] None = Array.Empty<Rectangle>();

    [Fact]
    public void SnapsToTheScreenEdgeWithinTheThreshold() {
      Point p = WidgetSnap.Snap(new Rectangle(14, 300, 200, 100), Screen, None, 12, 8, 8);
      Assert.Equal(new Point(8, 300), p);
      Point right = WidgetSnap.Snap(new Rectangle(1920 - 8 - 200 - 5, 300, 200, 100), Screen, None, 12, 8, 8);
      Assert.Equal(1920 - 8 - 200, right.X);
      Point bottom = WidgetSnap.Snap(new Rectangle(500, 1040 - 8 - 100 + 9, 200, 100), Screen, None, 12, 8, 8);
      Assert.Equal(1040 - 8 - 100, bottom.Y);
    }

    [Fact]
    public void LeavesAFreePlaceAlone() {
      Point p = WidgetSnap.Snap(new Rectangle(300, 300, 200, 100), Screen, None, 12, 8, 8);
      Assert.Equal(new Point(300, 300), p);
    }

    [Fact]
    public void SnapsBesideAnotherWidgetAndLinesUpTheTops() {
      Rectangle other = new Rectangle(600, 200, 220, 150);
      // Just right of the other one, a little lower.
      Point p = WidgetSnap.Snap(new Rectangle(833, 206, 200, 100), Screen, new[] { other }, 12, 8, 8);
      Assert.Equal(new Point(828, 200), p);
      // Just left of it.
      Point left = WidgetSnap.Snap(new Rectangle(600 - 8 - 200 - 6, 260, 200, 100), Screen, new[] { other }, 12, 8, 8);
      Assert.Equal(600 - 8 - 200, left.X);
    }

    [Fact]
    public void StacksUnderAnotherWidgetAndLinesUpTheEdges() {
      Rectangle other = new Rectangle(600, 200, 220, 150);
      Point p = WidgetSnap.Snap(new Rectangle(605, 364, 220, 100), Screen, new[] { other }, 12, 8, 8);
      Assert.Equal(new Point(600, 358), p);
    }

    [Fact]
    public void IgnoresOtherScreens() {
      Rectangle[] two = { new Rectangle(0, 0, 1920, 1040), new Rectangle(1920, 0, 2560, 1400) };
      // Near the right edge of the first screen, far from anything on the second.
      Point p = WidgetSnap.Snap(new Rectangle(2300, 500, 200, 100), two, None, 12, 8, 8);
      Assert.Equal(new Point(2300, 500), p);
    }
  }

  public sealed class WidgetPlacementTests {

    private static readonly Rectangle[] Screens = { new Rectangle(0, 0, 1920, 1040) };

    [Fact]
    public void MonitorKeyIgnoresOrderAndNoticesDpi() {
      var a = new[] { (new Rectangle(0, 0, 1920, 1080), 96), (new Rectangle(1920, 0, 2560, 1440), 120) };
      var b = new[] { a[1], a[0] };
      Assert.Equal(MonitorLayout.Key(a), MonitorLayout.Key(b));
      var c = new[] { (new Rectangle(0, 0, 1920, 1080), 144), a[1] };
      Assert.NotEqual(MonitorLayout.Key(a), MonitorLayout.Key(c));
      Assert.Matches("^m[0-9a-f]{8}$", MonitorLayout.Key(a));
      // Stable from run to run (not string.GetHashCode).
      Assert.Equal(MonitorLayout.Key(new[] { (new Rectangle(0, 0, 1920, 1080), 96) }),
        MonitorLayout.Key(new[] { (new Rectangle(0, 0, 1920, 1080), 96) }));
    }

    [Fact]
    public void UsesThePlaceRememberedForThisSetup() {
      WidgetConfig config = new WidgetConfig();
      config.Positions["m1"] = new Point(100, 100);
      config.Positions["m2"] = new Point(900, 500);
      config.LastPosition = new Point(900, 500);
      Assert.Equal(new Point(100, 100), WidgetPlacement.Resolve(config, "m1", Screens, new Size(200, 100), new Point(5, 5)));
      Assert.Equal(new Point(900, 500), WidgetPlacement.Resolve(config, "m2", Screens, new Size(200, 100), new Point(5, 5)));
    }

    [Fact]
    public void ANewSetupUsesTheLastPlaceWhenItIsOnScreen() {
      WidgetConfig config = new WidgetConfig { LastPosition = new Point(300, 300) };
      Assert.Equal(new Point(300, 300), WidgetPlacement.Resolve(config, "new", Screens, new Size(200, 100), new Point(5, 5)));
      // Last seen on a monitor that is gone: the fallback.
      config.LastPosition = new Point(3000, 300);
      Assert.Equal(new Point(5, 5), WidgetPlacement.Resolve(config, "new", Screens, new Size(200, 100), new Point(5, 5)));
    }

    [Fact]
    public void ARememberedPlaceOffScreenIsPulledBack() {
      WidgetConfig config = new WidgetConfig();
      config.Positions["m1"] = new Point(1850, 1000);
      Point p = WidgetPlacement.Resolve(config, "m1", Screens, new Size(200, 100), Point.Empty);
      Assert.Equal(new Point(1720, 940), p);
      Assert.Equal(new Point(0, 0), WidgetPlacement.KeepOnScreen(new Rectangle(-5000, -5000, 200, 100), Screens));
    }

    [Fact]
    public void NewWidgetsFormAColumnAtTheRight() {
      Rectangle area = new Rectangle(0, 0, 1920, 1040);
      Size size = new Size(220, 300);
      Point first = WidgetPlacement.Default(area, Array.Empty<Rectangle>(), size, 16, 8);
      Assert.Equal(new Point(1920 - 16 - 220, 16), first);
      Point second = WidgetPlacement.Default(area, new[] { new Rectangle(first, size) }, size, 16, 8);
      Assert.Equal(new Point(first.X, first.Y + 300 + 8), second);
      // A full column starts another to its left.
      List<Rectangle> column = new List<Rectangle>();
      for (int y = 16; y + 300 <= 1040 - 16; y += 308)
        column.Add(new Rectangle(first.X, y, 220, 300));
      Point next = WidgetPlacement.Default(area, column, size, 16, 8);
      Assert.Equal(first.X - 220 - 8, next.X);
    }

    [Fact]
    public void FullScreenRuleFindsTheCoveredMonitor() {
      Rectangle monitor = new Rectangle(0, 0, 1920, 1080);
      Assert.Equal(monitor, FullScreenRule.Covered(FullScreenRule.RunningD3DFullScreen, null, monitor, false));
      // "Busy" from an overlay that is not in front: an ordinary window in front hides nothing.
      Assert.Null(FullScreenRule.Covered(FullScreenRule.Busy, new Rectangle(400, 200, 800, 600), monitor, false, true));
      Assert.Equal(monitor, FullScreenRule.Covered(FullScreenRule.Busy, new Rectangle(0, 0, 1920, 1080), monitor, false));
      Assert.Equal(monitor, FullScreenRule.Covered(5, new Rectangle(0, 0, 1920, 1080), monitor, false));
      Assert.Null(FullScreenRule.Covered(5, new Rectangle(0, 0, 1920, 1040), monitor, false));
      // The desktop covers the monitor too, but is no game.
      Assert.Null(FullScreenRule.Covered(5, new Rectangle(0, 0, 1920, 1080), monitor, true));
      // Nor is a maximized window under an auto-hidden taskbar.
      Assert.Null(FullScreenRule.Covered(5, new Rectangle(-8, -8, 1936, 1096), monitor, false, foregroundHasTitleBar: true));
    }
  }

  public sealed class WidgetStoreTests {

    private static PersistentSettings NewSettings() {
      return new PersistentSettings();
    }

    [Fact]
    public void SavesAndLoadsEveryField() {
      PersistentSettings settings = NewSettings();
      WidgetConfig config = new WidgetConfig {
        Id = 7, Kind = WidgetKind.Custom, Size = WidgetSize.Large, Theme = WidgetTheme.Light,
        Layer = WidgetLayer.OnTop, Opacity = 60, Transparent = true, Locked = true, HardwareNames = false,
        LastPosition = new Point(-1200, 40)
      };
      config.Sensors.Add("/intelcpu/0/temperature/0");
      config.Sensors.Add("/nvidiagpu/0/load/0");
      config.Positions["m0000abcd"] = new Point(-1200, 40);
      config.Positions["m12345678"] = new Point(30, 700);
      WidgetStore.Save(settings, config);
      WidgetStore.SaveList(settings, new[] { config });

      WidgetConfig loaded = Assert.Single(WidgetStore.Load(settings, settings.GetNames()));
      Assert.Equal(7, loaded.Id);
      Assert.Equal(WidgetKind.Custom, loaded.Kind);
      Assert.Equal(WidgetSize.Large, loaded.Size);
      Assert.Equal(WidgetTheme.Light, loaded.Theme);
      Assert.Equal(WidgetLayer.OnTop, loaded.Layer);
      Assert.Equal(60, loaded.Opacity);
      Assert.True(loaded.Transparent);
      Assert.True(loaded.Locked);
      Assert.False(loaded.HardwareNames);
      Assert.Equal(config.Sensors, loaded.Sensors);
      Assert.Equal(2, loaded.Positions.Count);
      Assert.Equal(new Point(30, 700), loaded.Positions["m12345678"]);
      Assert.Equal(new Point(-1200, 40), loaded.LastPosition);
    }

    [Fact]
    public void SurvivesTheSettingsFile() {
      string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ohm-widget-test-" + Guid.NewGuid().ToString("N") + ".config");
      try {
        PersistentSettings settings = NewSettings();
        WidgetConfig config = new WidgetConfig { Id = 1, Kind = WidgetKind.Network, Hardware = "/nic/{abc}" };
        WidgetStore.Save(settings, config);
        WidgetStore.SavePosition(settings, config, "m00000001", new Point(10, 20));
        WidgetStore.SaveList(settings, new[] { config });
        settings.Save(file);
        PersistentSettings reread = NewSettings();
        reread.Load(file);
        WidgetConfig loaded = Assert.Single(WidgetStore.Load(reread, reread.GetNames()));
        Assert.Equal("/nic/{abc}", loaded.Hardware);
        Assert.Equal(new Point(10, 20), loaded.Positions["m00000001"]);
      } finally {
        foreach (string f in new[] { file, file + ".bak" })
          if (System.IO.File.Exists(f))
            System.IO.File.Delete(f);
      }
    }

    [Fact]
    public void BadValuesFallBackToDefaults() {
      PersistentSettings settings = NewSettings();
      settings.SetValue(WidgetStore.IdsKey, "1 x 2 2 3 -4");
      settings.SetValue("widgets.1.kind", "Cpu");
      settings.SetValue("widgets.1.size", "Gigantic");
      settings.SetValue("widgets.1.opacity", "5");
      settings.SetValue("widgets.1.pos.m1", "nonsense");
      settings.SetValue("widgets.2.kind", "Toaster");
      settings.SetValue("widgets.3.kind", "Gpu");
      List<WidgetConfig> loaded = WidgetStore.Load(settings, settings.GetNames());
      Assert.Equal(new[] { 1, 3 }, loaded.Select(c => c.Id));
      Assert.Equal(WidgetSize.Normal, loaded[0].Size);
      Assert.Equal(WidgetConfig.MinOpacity, loaded[0].Opacity);
      Assert.Empty(loaded[0].Positions);
    }

    [Fact]
    public void DeleteRemovesEveryKeyAndIdsAreNeverReused() {
      PersistentSettings settings = NewSettings();
      WidgetConfig a = new WidgetConfig { Id = WidgetStore.NextId(settings, Array.Empty<WidgetConfig>()), Kind = WidgetKind.Cpu };
      WidgetConfig b = new WidgetConfig { Id = WidgetStore.NextId(settings, new[] { a }), Kind = WidgetKind.Gpu };
      Assert.NotEqual(a.Id, b.Id);
      WidgetStore.Save(settings, a);
      WidgetStore.SavePosition(settings, a, "m1", new Point(1, 2));
      WidgetStore.Save(settings, b);
      WidgetStore.Delete(settings, a, settings.GetNames());
      Assert.DoesNotContain(settings.GetNames(), n => n.StartsWith("widgets." + a.Id + ".", StringComparison.Ordinal));
      Assert.Contains(settings.GetNames(), n => n.StartsWith("widgets." + b.Id + ".", StringComparison.Ordinal));
      int c = WidgetStore.NextId(settings, new[] { b });
      Assert.True(c > b.Id);
    }

    [Fact]
    public void AtMostTwelveWidgets() {
      PersistentSettings settings = NewSettings();
      List<string> ids = new List<string>();
      for (int i = 1; i <= 20; i++) {
        settings.SetValue("widgets." + i + ".kind", "Memory");
        ids.Add(i.ToString(CultureInfo.InvariantCulture));
      }
      settings.SetValue(WidgetStore.IdsKey, string.Join(" ", ids));
      Assert.Equal(WidgetStore.MaxWidgets, WidgetStore.Load(settings, settings.GetNames()).Count);
    }
  }

  public sealed class WidgetMigrationTests {

    private static PersistentSettings LegacyGadget() {
      // As the desktop gadget of versions before 1.3 left the settings.
      PersistentSettings settings = new PersistentSettings();
      settings.SetValue("gadgetMenuItem", "true");
      settings.SetValue("sensorGadget.Location.X", "1650");
      settings.SetValue("sensorGadget.Location.Y", "-20");
      settings.SetValue("sensorGadget.Opacity", "204");
      settings.SetValue("sensorGadget.AlwaysOnTop", "true");
      settings.SetValue("sensorGadget.LockPositionAndSize", "true");
      settings.SetValue("sensorGadget.FontSize", "9");
      settings.SetValue("sensorGadget.Hardwarenames", "false");
      settings.SetValue("sensorGadget.Width", "160");
      settings.SetValue("/intelcpu/0/temperature/0/gadget", "true");
      settings.SetValue("/nvidiagpu/0/load/0/gadget", "true");
      settings.SetValue("/hdd/0/load/0/gadget", "false");
      settings.SetValue("/intelcpu/0/temperature/0/hidden", "true");
      return settings;
    }

    [Fact]
    public void TheOldGadgetBecomesASensorsWidget() {
      PersistentSettings settings = LegacyGadget();
      WidgetConfig? migrated = WidgetStore.MigrateLegacyGadget(settings, settings.GetNames(), "mfeedf00d");
      Assert.NotNull(migrated);
      Assert.Equal(WidgetKind.Custom, migrated!.Kind);
      Assert.Equal(new[] { "/intelcpu/0/temperature/0", "/nvidiagpu/0/load/0" }, migrated.Sensors);
      Assert.Equal(WidgetLayer.OnTop, migrated.Layer);
      Assert.True(migrated.Locked);
      Assert.False(migrated.HardwareNames);
      Assert.Equal(WidgetSize.Large, migrated.Size);
      Assert.Equal(80, migrated.Opacity);
      Assert.Equal(WidgetTheme.Dark, migrated.Theme);
      Assert.Equal(new Point(1650, -20), migrated.Positions["mfeedf00d"]);

      // It is saved like any widget, and the master switch carries over unchanged.
      WidgetConfig loaded = Assert.Single(WidgetStore.Load(settings, settings.GetNames()));
      Assert.Equal(migrated.Sensors, loaded.Sensors);
      Assert.Equal("true", settings.GetValue(WidgetStore.VisibleKey, ""));
      // The old keys stay, so an older version still finds its gadget after a rollback.
      Assert.Equal("true", settings.GetValue("/intelcpu/0/temperature/0/gadget", ""));
      Assert.Equal("1650", settings.GetValue("sensorGadget.Location.X", ""));
    }

    [Fact]
    public void RunsOnlyOnce() {
      PersistentSettings settings = LegacyGadget();
      Assert.NotNull(WidgetStore.MigrateLegacyGadget(settings, settings.GetNames(), "m1"));
      Assert.Null(WidgetStore.MigrateLegacyGadget(settings, settings.GetNames(), "m1"));
      Assert.Single(WidgetStore.Load(settings, settings.GetNames()));
    }

    [Fact]
    public void NothingToMigrateMakesNoWidget() {
      PersistentSettings settings = new PersistentSettings();
      settings.SetValue("gadgetMenuItem", "false");
      Assert.Null(WidgetStore.MigrateLegacyGadget(settings, settings.GetNames(), "m1"));
      Assert.Empty(WidgetStore.Load(settings, settings.GetNames()));
      Assert.True(settings.Contains(WidgetStore.MigratedKey));
    }

    [Fact]
    public void ExistingWidgetsAreNeverOverwritten() {
      PersistentSettings settings = LegacyGadget();
      settings.SetValue(WidgetStore.IdsKey, "");
      Assert.Null(WidgetStore.MigrateLegacyGadget(settings, settings.GetNames(), "m1"));
    }

    [Fact]
    public void SmallFontsBecomeCompactAndOpacityDefaultsToFull() {
      PersistentSettings settings = new PersistentSettings();
      settings.SetValue("sensorGadget.FontSize", "6.5");
      settings.SetValue("/lpc/it8689e/0/fan/0/gadget", "true");
      WidgetConfig? migrated = WidgetStore.MigrateLegacyGadget(settings, settings.GetNames(), "m1");
      Assert.Equal(WidgetSize.Compact, migrated!.Size);
      Assert.Equal(100, migrated.Opacity);
      Assert.Equal(WidgetLayer.Desktop, migrated.Layer);
      Assert.Empty(migrated.Positions);
    }
  }

  public sealed class WidgetTextTests {

    [Fact]
    public void ASteadyValueReturnsTheSameString() {
      CachedReading reading = new CachedReading();
      Assert.True(reading.Set(64.2f, WidgetUnit.Temperature, false));
      string first = reading.Number;
      Assert.False(reading.Set(64.2f, WidgetUnit.Temperature, false));
      // Below the shown resolution: still the same instance.
      Assert.False(reading.Set(64.4f, WidgetUnit.Temperature, false));
      Assert.Same(first, reading.Number);
      Assert.True(reading.Set(65.1f, WidgetUnit.Temperature, false));
      Assert.NotSame(first, reading.Number);
    }

    [Fact]
    public void NoReadingIsADash() {
      CachedReading reading = new CachedReading();
      Assert.True(reading.Set(null, WidgetUnit.Percent, false));
      Assert.Equal(CachedReading.Dash, reading.Number);
      Assert.Equal("", reading.Unit);
      Assert.False(reading.Set(null, WidgetUnit.Percent, false));
      Assert.True(reading.Set(float.NaN, WidgetUnit.Percent, false) == false);
    }

    [Fact]
    public void FormatsEveryUnit() {
      using (new CultureScope("en-US")) {
        Assert.Equal("64 °C", Text(64.2f, WidgetUnit.Temperature));
        Assert.Equal("148 °F", Text(64.2f, WidgetUnit.Temperature, fahrenheit: true));
        Assert.Equal("37 %", Text(37.4f, WidgetUnit.Percent));
        Assert.Equal("5.43 GHz", Text(5432f, WidgetUnit.ClockGHz));
        Assert.Equal("8.4 W", Text(8.42f, WidgetUnit.Watts));
        Assert.Equal("212 W", Text(212.4f, WidgetUnit.Watts));
        Assert.Equal("512 B/s", Text(512f / 1048576f, WidgetUnit.Throughput));
        Assert.Equal("12.5 KB/s", Text(12.5f / 1024f, WidgetUnit.Throughput));
        Assert.Equal("940 MB/s", Text(940f, WidgetUnit.Throughput));
        Assert.Equal("2.1 GB/s", Text(2150f, WidgetUnit.Throughput));
        Assert.Equal("5.2 GB", Text(5324.8f, WidgetUnit.Megabytes));
        Assert.Equal("640 MB", Text(640f, WidgetUnit.Megabytes));
        Assert.Equal("1.25 kWh", Text(1250000f, WidgetUnit.KilowattHours));
        Assert.StartsWith("1.2", Text(1.2f, WidgetUnit.Sensor, SensorType.Voltage));
        Assert.EndsWith(" V", Text(1.2f, WidgetUnit.Sensor, SensorType.Voltage));
        Assert.Equal("1200 RPM", Text(1200f, WidgetUnit.Sensor, SensorType.Fan));
      }
    }

    [Fact]
    public void MoneyCarriesItsCurrency() {
      using (new CultureScope("en-US")) {
        CachedReading reading = new CachedReading();
        reading.Set(0.0412f, WidgetUnit.MoneyPerHour, false, currency: "€");
        Assert.Equal("€0.04", reading.Number);
        Assert.Equal("€0.04/h", reading.ToString());
        Assert.True(reading.Set(0.0412f, WidgetUnit.MoneyPerHour, false, currency: "$"));
        Assert.Equal("$0.04", reading.Number);
      }
    }

    [Fact]
    public void SwitchingToFahrenheitRewritesTheText() {
      CachedReading reading = new CachedReading();
      reading.Set(50f, WidgetUnit.Temperature, false);
      Assert.True(reading.Set(50f, WidgetUnit.Temperature, true));
      Assert.Equal("°F", reading.Unit);
    }

    [Fact]
    public void RowTextIsJoinedOncePerChange() {
      CachedRowText row = new CachedRowText();
      row.Set(42f, WidgetUnit.Percent, false);
      string text = row.Text;
      Assert.False(row.Set(42.3f, WidgetUnit.Percent, false));
      Assert.Same(text, row.Text);
      Assert.True(row.SetText("Active"));
      Assert.False(row.SetText("Active"));
      Assert.True(row.Set(42f, WidgetUnit.Percent, false));
    }

    private static string Text(float value, WidgetUnit unit, SensorType type = SensorType.Factor, bool fahrenheit = false) {
      CachedReading reading = new CachedReading();
      reading.Set(value, unit, fahrenheit, type);
      return reading.ToString();
    }

    private sealed class CultureScope : IDisposable {
      private readonly CultureInfo previous = CultureInfo.CurrentCulture;
      public CultureScope(string name) {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
      }
      public void Dispose() {
        CultureInfo.CurrentCulture = previous;
      }
    }
  }

  public sealed class WidgetFeedTests {

    private static (SimHardware Cpu, SimSensor Package, SimSensor Load, SimSensor[] Clocks, SimSensor Power) Cpu() {
      SimHardware cpu = new SimHardware("Test CPU", HardwareType.CPU, "intelcpu", "0");
      SimSensor package = cpu.Add("CPU Package", SensorType.Temperature);
      SimSensor core = cpu.Add("CPU Core #1", SensorType.Temperature);
      SimSensor load = cpu.Add("CPU Total", SensorType.Load);
      SimSensor c1 = cpu.Add("CPU Core #1", SensorType.Clock);
      SimSensor c2 = cpu.Add("CPU Core #2", SensorType.Clock);
      SimSensor bus = cpu.Add("Bus Speed", SensorType.Clock);
      SimSensor power = cpu.Add("CPU Package", SensorType.Power);
      package.Value = 64.2f;
      core.Value = 70f;
      load.Value = 12f;
      c1.Value = 4800f;
      c2.Value = 5500f;
      bus.Value = 100f;
      power.Value = 42.4f;
      return (cpu, package, load, new[] { c1, c2 }, power);
    }

    [Fact]
    public void ProcessorCardLeadsWithThePackageTemperature() {
      var cpu = Cpu();
      WidgetFeed feed = new WidgetFeed(new WidgetConfig { Kind = WidgetKind.Cpu, Size = WidgetSize.Large });
      feed.Bind(new IHardware[] { cpu.Cpu });
      Assert.True(feed.Update(false, default));
      Assert.Equal("Package", feed.HeroLabel);
      Assert.Equal("Test CPU", feed.Title);
      Assert.Equal("64 °C", feed.Hero.ToString());
      Dictionary<string, string> rows = feed.Rows.ToDictionary(r => r.Label, r => r.Value.Text);
      Assert.Equal("12 %", rows["Load"]);
      Assert.Equal("5.50 GHz", rows["Clock"]); // the fastest core, not the bus
      Assert.Equal("42 W", rows["Power"]);
      Assert.Equal("70 °C", rows["Hottest core"]);
      Assert.NotNull(feed.Spark);
    }

    [Fact]
    public void DiskCardShowsTheDriveActivitySensors() {
      // The names DriveActivityMeter gives its sensors (Hardware/HDD/DriveActivity.cs).
      SimHardware drive = new SimHardware("Test NVMe 2TB", HardwareType.HDD, "nvme", "0");
      SimSensor temperature = drive.Add("Temperature", SensorType.Temperature);
      SimSensor used = drive.Add("Used Space", SensorType.Load);
      SimSensor activity = drive.Add("Total Activity", SensorType.Load);
      SimSensor read = drive.Add("Read Rate", SensorType.Throughput);
      SimSensor write = drive.Add("Write Rate", SensorType.Throughput);
      temperature.Value = 41f;
      used.Value = 60f;
      activity.Value = 23f;
      read.Value = 512f;
      write.Value = 0.5f;
      WidgetFeed feed = new WidgetFeed(new WidgetConfig { Kind = WidgetKind.Disk, Size = WidgetSize.Large });
      feed.Bind(new IHardware[] { drive });
      feed.Update(false, default);
      Dictionary<string, string> rows = feed.Rows.ToDictionary(r => r.Label, r => r.Value.Text);
      Assert.Equal("23 %", rows["Activity"]);
      Assert.True(rows.ContainsKey("Read"));
      Assert.True(rows.ContainsKey("Write"));
      Assert.NotNull(feed.Spark);
    }

    [Fact]
    public void WithoutATemperatureTheLoadLeads() {
      var cpu = Cpu();
      cpu.Package.Value = null;
      WidgetFeed feed = new WidgetFeed(new WidgetConfig { Kind = WidgetKind.Cpu });
      feed.Bind(new IHardware[] { cpu.Cpu });
      feed.Update(false, default);
      Assert.Equal("Total load", feed.HeroLabel);
      int version = feed.LayoutVersion;
      // Full access arrives: back to the temperature, and the static layer is redrawn.
      cpu.Package.Value = 50f;
      Assert.True(feed.Update(false, default));
      Assert.Equal("Package", feed.HeroLabel);
      Assert.NotEqual(version, feed.LayoutVersion);
    }

    [Fact]
    public void ToneFollowsTheLimits() {
      var cpu = Cpu();
      WidgetFeed feed = new WidgetFeed(new WidgetConfig { Kind = WidgetKind.Cpu });
      feed.Bind(new IHardware[] { cpu.Cpu });
      feed.Update(false, default);
      Assert.Equal(WidgetTone.Normal, feed.HeroTone);
      cpu.Package.Value = 85;
      feed.Update(false, default);
      Assert.Equal(WidgetTone.Warm, feed.HeroTone);
      cpu.Package.Value = 95;
      feed.Update(false, default);
      Assert.Equal(WidgetTone.Hot, feed.HeroTone);
    }

    [Fact]
    public void ASteadyUpdateChangesNothingAndAllocatesNothing() {
      var cpu = Cpu();
      SimHardware gpu = new SimHardware("Test GPU", HardwareType.GpuNvidia, "nvidiagpu", "0");
      gpu.Add("GPU Core", SensorType.Temperature).Value = 55;
      gpu.Add("GPU Hot Spot", SensorType.Temperature).Value = 66;
      gpu.Add("GPU Core", SensorType.Load).Value = 3;
      gpu.Add("GPU Power", SensorType.Power).Value = 21;
      gpu.Add("GPU Memory Used", SensorType.SmallData).Value = 1500;
      gpu.Add("GPU Memory Total", SensorType.SmallData).Value = 8192;
      IHardware[] roots = { cpu.Cpu, gpu };
      List<WidgetFeed> feeds = new List<WidgetFeed>();
      foreach (WidgetKind kind in new[] { WidgetKind.Cpu, WidgetKind.Gpu, WidgetKind.Custom }) {
        WidgetConfig config = new WidgetConfig { Kind = kind, Size = WidgetSize.Large };
        config.Sensors.Add(cpu.Load.Identifier.ToString());
        config.Sensors.Add(cpu.Clocks[1].Identifier.ToString());
        WidgetFeed feed = new WidgetFeed(config);
        feed.Bind(roots);
        feeds.Add(feed);
      }
      // Fill the sparklines.
      for (int i = 0; i < SparkSeries.Capacity + 2; i++)
        foreach (WidgetFeed feed in feeds)
          feed.Update(false, default);

      long before = GC.GetAllocatedBytesForCurrentThread();
      bool changed = false;
      for (int i = 0; i < 200; i++)
        foreach (WidgetFeed feed in feeds)
          changed |= feed.Update(false, default);
      long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
      Assert.False(changed);
      Assert.Equal(0, allocated);

      // A real change is reported, and only the changed text is made again.
      string clock = feeds[0].Rows.First(r => r.Label == "Clock").Value.Text;
      string load = feeds[0].Rows.First(r => r.Label == "Load").Value.Text;
      cpu.Clocks[1].Value = 5600;
      Assert.True(feeds[0].Update(false, default));
      Assert.NotSame(clock, feeds[0].Rows.First(r => r.Label == "Clock").Value.Text);
      Assert.Same(load, feeds[0].Rows.First(r => r.Label == "Load").Value.Text);
    }

    [Fact]
    public void GraphicsCardPrefersTheDiscreteCard() {
      SimHardware igpu = new SimHardware("Integrated", HardwareType.GpuIntel, "gpu-intel", "0");
      igpu.Add("GPU", SensorType.Load).Value = 1;
      SimHardware dgpu = new SimHardware("Discrete", HardwareType.GpuNvidia, "nvidiagpu", "0");
      dgpu.Add("GPU Core", SensorType.Temperature).Value = 40;
      Assert.Same(dgpu, WidgetFeed.DefaultHardware(WidgetKind.Gpu, new IHardware[] { igpu, dgpu }));
      WidgetFeed chosen = new WidgetFeed(new WidgetConfig { Kind = WidgetKind.Gpu, Hardware = "/gpu-intel/0" });
      chosen.Bind(new IHardware[] { igpu, dgpu });
      Assert.Equal("Integrated", chosen.Title);
    }

    [Fact]
    public void VideoMemoryHasAMeter() {
      SimHardware gpu = new SimHardware("GPU", HardwareType.GpuNvidia, "nvidiagpu", "0");
      gpu.Add("GPU Core", SensorType.Temperature).Value = 50;
      gpu.Add("GPU Memory Used", SensorType.SmallData).Value = 2048;
      gpu.Add("GPU Memory Total", SensorType.SmallData).Value = 8192;
      WidgetFeed feed = new WidgetFeed(new WidgetConfig { Kind = WidgetKind.Gpu, Size = WidgetSize.Large });
      feed.Bind(new IHardware[] { gpu });
      feed.Update(false, default);
      WidgetRow vram = feed.Rows.Single(r => r.Label == "Video memory");
      Assert.Equal(0.25f, vram.Fraction!.Value, 3);
      Assert.EndsWith("GB", vram.Value.Text);
    }

    [Fact]
    public void NetworkCardDrawsDownAndUp() {
      SimHardware nic = new SimHardware("Ethernet", HardwareType.Network, "nic", "a");
      nic.Add("Download Speed", SensorType.Throughput).Value = 2.5f;
      nic.Add("Upload Speed", SensorType.Throughput).Value = 0.25f;
      WidgetFeed feed = new WidgetFeed(new WidgetConfig { Kind = WidgetKind.Network });
      feed.Bind(new IHardware[] { nic });
      feed.Update(false, default);
      Assert.Equal("Download", feed.HeroLabel);
      Assert.NotNull(feed.Spark);
      Assert.NotNull(feed.Spark2);
      Assert.Equal("MB/s", feed.Hero.Unit);
    }

    [Fact]
    public void PowerCardShowsCostsOnlyWithAPrice() {
      SimHardware pc = new SimHardware("This PC", HardwareType.PowerMonitor, "pc");
      pc.Add("PC power (wall)", SensorType.Power).Value = 180;
      pc.Add("Today", SensorType.Energy).Value = 1_200_000;
      WidgetFeed feed = new WidgetFeed(new WidgetConfig { Kind = WidgetKind.Power, Size = WidgetSize.Large });
      feed.Bind(new IHardware[] { pc });
      feed.Update(false, default);
      Assert.Equal("180 W", feed.Hero.ToString());
      Assert.False(feed.Rows.Single(r => r.Label == "Cost now").Shown);
      int version = feed.LayoutVersion;
      Assert.True(feed.Update(false, new WidgetEnergy(0.05, 0.62, "€")));
      Assert.True(feed.Rows.Single(r => r.Label == "Cost now").Shown);
      Assert.NotEqual(version, feed.LayoutVersion);
      Assert.Equal(3, feed.VisibleRowCount(out _));
    }

    [Fact]
    public void SensorsWidgetGroupsByDeviceAndSaysWhenEmpty() {
      var cpu = Cpu();
      SimHardware gpu = new SimHardware("Test GPU", HardwareType.GpuNvidia, "nvidiagpu", "0");
      SimSensor gpuLoad = gpu.Add("GPU Core", SensorType.Load);
      gpuLoad.Value = 33;
      WidgetConfig config = new WidgetConfig { Kind = WidgetKind.Custom };
      config.Sensors.Add(gpuLoad.Identifier.ToString());
      config.Sensors.Add(cpu.Package.Identifier.ToString());
      config.Sensors.Add("/unplugged/0/fan/0");
      config.Sensors.Add(cpu.Load.Identifier.ToString());
      WidgetFeed feed = new WidgetFeed(config);
      feed.Bind(new IHardware[] { cpu.Cpu, gpu });
      feed.Update(false, default);
      Assert.Equal(new[] { "Test GPU", "GPU Core", "Test CPU", "CPU Package", "CPU Total" }, feed.Rows.Select(r => r.Label));
      Assert.True(feed.Rows[0].Heading);
      Assert.True(feed.Rows[1].HasMeter);
      Assert.Equal(3, feed.VisibleRowCount(out int headings));
      Assert.Equal(2, headings);

      WidgetFeed empty = new WidgetFeed(new WidgetConfig { Kind = WidgetKind.Custom });
      empty.Bind(new IHardware[] { cpu.Cpu });
      Assert.NotNull(empty.EmptyText);
    }

    [Fact]
    public void MissingHardwareSaysSo() {
      WidgetFeed feed = new WidgetFeed(new WidgetConfig { Kind = WidgetKind.Gpu });
      feed.Bind(Array.Empty<IHardware>());
      Assert.Equal("No graphics card found.", feed.EmptyText);
    }

    [Fact]
    public void SparklineKeepsTheLastMinuteWithAFloor() {
      SparkSeries series = new SparkSeries(20);
      for (int i = 0; i < 100; i++)
        series.Push(i);
      Assert.Equal(SparkSeries.Capacity, series.Count);
      Assert.Equal(40, series[0]);
      Assert.Equal(99, series.Newest);
      SparkSeries flat = new SparkSeries(20);
      flat.Push(50);
      flat.Push(51);
      flat.Range(out float min, out float max);
      Assert.Equal(20, max - min, 3);
    }
  }
}
