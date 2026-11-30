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
using OpenHardwareMonitor.GUI.Modern;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// Every style × accent × colour mode keeps the contrast the design
  /// language promises (docs/design-language.md): WCAG AA (4.5:1) for every
  /// text colour on the grounds it is drawn on, state colours included.
  /// </summary>
  public class ThemeContrastTests {

    private const double TextMinimum = 4.5;

    public static IEnumerable<object[]> Palettes() {
      foreach (ThemeStyle style in Enum.GetValues<ThemeStyle>())
        foreach (AccentColor accent in Enum.GetValues<AccentColor>())
          foreach (bool dark in new[] { false, true })
            yield return new object[] { style, accent, dark };
    }

    private static void AtLeast(double minimum, Color text, Color ground, string what, ThemePalette p) {
      double ratio = ThemePalette.Contrast(text, ground);
      Assert.True(ratio >= minimum, string.Format("{0} in {1}/{2}/{3}: {4:F2}:1 < {5}:1", what, p.Style,
        p.AccentColor, p.IsDark ? "dark" : "light", ratio, minimum));
    }

    [Theory]
    [MemberData(nameof(Palettes))]
    public void TextColoursMeetAaOnEveryGround(ThemeStyle style, AccentColor accent, bool dark) {
      ThemePalette p = ThemePalette.Create(dark, style, accent);
      foreach ((Color color, string name) in new[] { (p.Text, "Text"), (p.TextSecondary, "TextSecondary"),
        (p.TextTertiary, "TextTertiary") }) {
        AtLeast(TextMinimum, color, p.Surface, name + " on Surface", p);
        AtLeast(TextMinimum, color, p.Background, name + " on Background", p);
        AtLeast(TextMinimum, color, p.SurfaceHover, name + " on SurfaceHover", p);
      }
      AtLeast(TextMinimum, p.Text, p.Selection, "Text on Selection", p);
      AtLeast(TextMinimum, p.Text, p.SurfaceSunken, "Text on SurfaceSunken", p);
      AtLeast(TextMinimum, p.OnAccent, p.Accent, "OnAccent on Accent", p);
    }

    [Theory]
    [MemberData(nameof(Palettes))]
    public void StateColoursMeetAaOnModules(ThemeStyle style, AccentColor accent, bool dark) {
      ThemePalette p = ThemePalette.Create(dark, style, accent);
      foreach ((Color color, string name) in new[] { (p.Signal, "Signal"), (p.Warm, "Warm"), (p.Hot, "Hot") }) {
        AtLeast(TextMinimum, color, p.Surface, name + " on Surface", p);
        // Lamps and chips sit on the ground too; as large or graphic marks they need 3:1.
        AtLeast(3.0, color, p.Background, name + " on Background", p);
      }
    }

    [Theory]
    [MemberData(nameof(Palettes))]
    public void NominalWarmAndHotStayDistinct(ThemeStyle style, AccentColor accent, bool dark) {
      ThemePalette p = ThemePalette.Create(dark, style, accent);
      // An accent must never be mistaken for a state: hues at least 20° apart.
      Assert.True(HueDistance(p.Signal, p.Warm) >= 20 || p.Signal.GetSaturation() < 0.2f,
        $"{style}/{accent}: Signal too close to Warm");
      Assert.True(HueDistance(p.Signal, p.Hot) >= 20 || p.Signal.GetSaturation() < 0.2f,
        $"{style}/{accent}: Signal too close to Hot");
      Assert.True(HueDistance(p.Warm, p.Hot) >= 15, $"{style}/{accent}: Warm too close to Hot");
    }

    private static double HueDistance(Color a, Color b) {
      double d = Math.Abs(a.GetHue() - b.GetHue()) % 360;
      return d > 180 ? 360 - d : d;
    }

    [Fact]
    public void UltraDarkIsTrueBlackAndAlwaysDark() {
      ThemePalette p = ThemePalette.Create(false, ThemeStyle.UltraDark, AccentColor.Teal);
      Assert.True(p.IsDark);
      Assert.Equal(Color.FromArgb(0, 0, 0).ToArgb(), p.Background.ToArgb());
    }

    [Fact]
    public void StylesChangeSpacingAndType() {
      ThemePalette bench = ThemePalette.Create(false, ThemeStyle.Bench, AccentColor.Teal);
      ThemePalette minimal = ThemePalette.Create(false, ThemeStyle.Minimal, AccentColor.Teal);
      ThemePalette professional = ThemePalette.Create(false, ThemeStyle.Professional, AccentColor.Teal);
      Assert.Equal(24, bench.PageMargin);
      Assert.Equal(12, bench.Gutter);
      Assert.Equal(1f, bench.TypeScale);
      Assert.True(minimal.Gutter > bench.Gutter && minimal.PageMargin > bench.PageMargin);
      // Fewer borders: the hairline is closer to the module than in Bench.
      Assert.True(ThemePalette.Contrast(minimal.Border, minimal.Surface) <
        ThemePalette.Contrast(bench.Border, bench.Surface));
      Assert.True(professional.TypeScale < 1f && professional.Gutter < bench.Gutter);
    }

    [Fact]
    public void AccentsChangeOnlyTheNominalColour() {
      ThemePalette teal = ThemePalette.Create(true, ThemeStyle.Bench, AccentColor.Teal);
      ThemePalette blue = ThemePalette.Create(true, ThemeStyle.Bench, AccentColor.Blue);
      Assert.NotEqual(teal.Signal, blue.Signal);
      Assert.Equal(teal.Accent, blue.Accent);
      Assert.Equal(teal.Hot, blue.Hot);
      Assert.Equal(teal.Surface, blue.Surface);
      // Amber moves warm to orange so nominal and warm stay apart.
      ThemePalette amber = ThemePalette.Create(true, ThemeStyle.Bench, AccentColor.Amber);
      Assert.NotEqual(teal.Warm, amber.Warm);
    }

    [Fact]
    public void ContrastMatchesKnownValues() {
      Assert.Equal(21.0, ThemePalette.Contrast(Color.Black, Color.White), 2);
      Assert.Equal(1.0, ThemePalette.Contrast(Color.Gray, Color.Gray), 3);
      // #767676 on white is the classic 4.54:1.
      Assert.Equal(4.54, ThemePalette.Contrast(Color.FromArgb(0x76, 0x76, 0x76), Color.White), 2);
    }

    [Fact]
    public void UnknownChoicesFallBackToTheDefault() {
      ThemePalette p = ThemePalette.Create(false, (ThemeStyle)42, (AccentColor)42);
      Assert.Equal(ThemeStyle.Bench, p.Style);
      Assert.Equal(AccentColor.Teal, p.AccentColor);
    }
  }
}
