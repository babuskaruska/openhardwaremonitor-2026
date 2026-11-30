/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Drawing;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The look of the whole interface on top of light, dark or the Windows
  /// setting. Each one is a set of tokens (colour, spacing, type size), so
  /// pages never know which is active.
  /// </summary>
  public enum ThemeStyle {
    /// <summary>The default: paper or graphite, hairline modules.</summary>
    Bench = 0,
    /// <summary>Fewer borders, more air: faint hairlines, wider gaps.</summary>
    Minimal = 1,
    /// <summary>Denser: smaller type, tighter gaps, firmer rules.</summary>
    Professional = 2,
    /// <summary>True black ground for OLED screens; always dark.</summary>
    UltraDark = 3
  }

  /// <summary>
  /// The hue of nominal readings (sparklines, meters, ok lamps). Controls
  /// stay ink; Warm and Hot keep their meaning in every accent.
  /// </summary>
  public enum AccentColor {
    Teal = 0,
    Blue = 1,
    Violet = 2,
    Amber = 3,
    Rose = 4,
    Green = 5,
    Graphite = 6
  }

  /// <summary>
  /// The colour, spacing and type tokens of one style, accent and colour
  /// mode. Pure data with no WinForms dependency, so the contrast of every
  /// combination is checked by the unit tests (ThemeContrastTests).
  /// </summary>
  public sealed class ThemePalette {

    private static string[]? styleNames;
    private static string[]? accentNames;

    /// <summary>The display names of the styles, in the language of the interface.</summary>
    public static string[] StyleNames => styleNames ??=
      new[] { Tr("Bench"), Tr("Minimal"), Tr("Professional"), Tr("Ultra Dark") };

    /// <summary>The display names of the accents, in the language of the interface.</summary>
    public static string[] AccentNames => accentNames ??=
      new[] { Tr("Teal"), Tr("Blue"), Tr("Violet"), Tr("Amber"), Tr("Rose"), Tr("Green"), Tr("Graphite") };

    public ThemeStyle Style { get; }
    public AccentColor AccentColor { get; }
    public bool IsDark { get; }

    public Color Background { get; private set; }
    public Color Surface { get; private set; }
    public Color SurfaceHover { get; private set; }
    public Color SurfaceSunken { get; private set; }
    public Color Border { get; private set; }
    public Color BorderStrong { get; private set; }
    public Color Text { get; private set; }
    public Color TextSecondary { get; private set; }
    public Color TextTertiary { get; private set; }
    public Color Accent { get; private set; }
    public Color OnAccent { get; private set; }
    public Color Signal { get; private set; }
    public Color Warm { get; private set; }
    public Color Hot { get; private set; }
    public Color Selection { get; private set; }

    /// <summary>Multiplies every font size (Professional sets smaller type).</summary>
    public float TypeScale { get; private set; } = 1f;
    public float PageMargin { get; private set; } = 24;
    public float Gutter { get; private set; } = 12;
    public float ModulePadding { get; private set; } = 16;

    public static ThemePalette Create(bool dark, ThemeStyle style, AccentColor accent) {
      return new ThemePalette(dark, style, accent);
    }

    private ThemePalette(bool dark, ThemeStyle style, AccentColor accent) {
      if (!Enum.IsDefined(typeof(ThemeStyle), style))
        style = ThemeStyle.Bench;
      if (!Enum.IsDefined(typeof(AccentColor), accent))
        accent = AccentColor.Teal;
      Style = style;
      AccentColor = accent;
      // Ultra Dark is a black ground by definition.
      IsDark = dark || style == ThemeStyle.UltraDark;

      if (IsDark)
        Graphite();
      else
        Paper();

      switch (style) {
        case ThemeStyle.Minimal:
          // Modules stand off the ground by tone, so the hairline can fade.
          if (IsDark) {
            Surface = Hex(0x18191C);
            SurfaceHover = Hex(0x1D1E22);
            Border = Hex(0x1F2125);
            Selection = Hex(0x232529);
          } else {
            Background = Hex(0xF4F3F0);
            Surface = Hex(0xFCFCFB);
            SurfaceHover = Hex(0xF7F6F3);
            Border = Hex(0xECEAE5);
          }
          PageMargin = 32;
          Gutter = 16;
          ModulePadding = 20;
          break;
        case ThemeStyle.Professional:
          // Dense data wants firmer rules to keep its rows apart.
          if (IsDark) {
            Border = Hex(0x2C2E33);
            BorderStrong = Hex(0x404248);
          } else {
            Border = Hex(0xD6D3CB);
            BorderStrong = Hex(0xBDB9AF);
          }
          TypeScale = 0.92f;
          PageMargin = 16;
          Gutter = 8;
          ModulePadding = 12;
          break;
        case ThemeStyle.UltraDark:
          Background = Hex(0x000000);
          Surface = Hex(0x0A0A0B);
          SurfaceHover = Hex(0x111113);
          SurfaceSunken = Hex(0x17181A);
          Border = Hex(0x1C1D20);
          BorderStrong = Hex(0x303236);
          // A touch below white: full white smears on OLED when scrolling.
          Text = Hex(0xE6E6E3);
          TextSecondary = Hex(0xA09F9A);
          TextTertiary = Hex(0x85847F);
          Accent = Text;
          OnAccent = Background;
          Selection = Hex(0x16171A);
          break;
      }

      Signal = SignalFor(IsDark, accent);
      // An amber accent would read as "warm"; warm moves to orange then, so
      // nominal, warm and hot stay three different things.
      if (accent == AccentColor.Amber)
        Warm = IsDark ? Hex(0xFF9440) : Hex(0xB04800);
    }

    private void Paper() {
      Background = Hex(0xF2F1ED);
      Surface = Hex(0xFAFAF8);
      SurfaceHover = Hex(0xF5F4F0);
      SurfaceSunken = Hex(0xE7E5DF);
      Border = Hex(0xDEDBD3);
      BorderStrong = Hex(0xC6C2B8);
      Text = Hex(0x141414);
      TextSecondary = Hex(0x5E5C57);
      TextTertiary = Hex(0x6E6B66);
      Accent = Text;
      OnAccent = Color.FromArgb(255, 255, 255);
      Warm = Hex(0xA26100);
      Hot = Hex(0xD7261E);
      Selection = Hex(0xE9E7E1);
    }

    private void Graphite() {
      Background = Hex(0x0E0F11);
      Surface = Hex(0x16171A);
      SurfaceHover = Hex(0x1B1C20);
      SurfaceSunken = Hex(0x212327);
      Border = Hex(0x26282D);
      BorderStrong = Hex(0x3A3C42);
      Text = Hex(0xECEBE7);
      TextSecondary = Hex(0xA3A29C);
      TextTertiary = Hex(0x86857F);
      Accent = Text;
      OnAccent = Background;
      Warm = Hex(0xF2B33D);
      Hot = Hex(0xFF5A4E);
      Selection = Hex(0x24262B);
    }

    /// <summary>The nominal colour of an accent, dark enough on paper and light enough on graphite for 4.5:1.</summary>
    public static Color SignalFor(bool dark, AccentColor accent) {
      switch (accent) {
        case AccentColor.Blue: return dark ? Hex(0x6AA8FF) : Hex(0x1F63C6);
        case AccentColor.Violet: return dark ? Hex(0xA98BFF) : Hex(0x6B47C8);
        case AccentColor.Amber: return dark ? Hex(0xE3CB4A) : Hex(0x7D6A00);
        case AccentColor.Rose: return dark ? Hex(0xFF7AAE) : Hex(0xBE2F6A);
        case AccentColor.Green: return dark ? Hex(0x6FD37A) : Hex(0x2B7A33);
        case AccentColor.Graphite: return dark ? Hex(0xA9ADB5) : Hex(0x575A60);
        default: return dark ? Hex(0x4FD1B5) : Hex(0x0E816B);
      }
    }

    private static Color Hex(int rgb) {
      return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
    }

    // ---- contrast (WCAG 2.x) ----------------------------------------------------

    /// <summary>Relative luminance of an opaque colour.</summary>
    public static double Luminance(Color color) {
      static double Channel(int value) {
        double c = value / 255.0;
        return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
      }
      return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    /// <summary>Contrast ratio between two opaque colours, from 1 to 21.</summary>
    public static double Contrast(Color a, Color b) {
      double la = Luminance(a), lb = Luminance(b);
      if (la < lb)
        (la, lb) = (lb, la);
      return (la + 0.05) / (lb + 0.05);
    }
  }
}
