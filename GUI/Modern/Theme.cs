/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  public enum Severity {
    Normal,
    Warm,
    Hot
  }

  /// <summary>
  /// Colour, type, shape and spacing tokens of the "Bench" design language
  /// (docs/design-language.md), kept in one place so pages, dialogs, menus
  /// and window chrome agree. Surfaces and controls are neutral; colour is
  /// reserved for state (nominal, warm, hot).
  /// </summary>
  public sealed class Theme {

    public static Theme Light { get; } = new Theme(false);
    public static Theme Dark { get; } = new Theme(true);

    /// <summary>Follows the colour mode the application was started with.</summary>
    public static Theme Current {
      get { return Application.IsDarkModeEnabled ? Dark : Light; }
    }

    // ---- shape and spacing (logical pixels at 96 DPI) ----------------------

    /// <summary>Modules, dialogs and other level-1 surfaces.</summary>
    public const float RadiusModule = 6;
    /// <summary>Buttons, inputs, segmented controls.</summary>
    public const float RadiusControl = 5;
    /// <summary>Meters, chips, badges.</summary>
    public const float RadiusSmall = 2;
    public const float PageMargin = 24;
    public const float Gutter = 12;
    public const float ModulePadding = 16;

    public bool IsDark { get; }

    /// <summary>Window ground, also used for the title bar.</summary>
    public Color Background { get; }
    /// <summary>Modules and dialogs.</summary>
    public Color Surface { get; }
    public Color SurfaceHover { get; }
    /// <summary>Meter tracks, chips and pressed states.</summary>
    public Color SurfaceSunken { get; }
    /// <summary>Hairlines around modules and between rows.</summary>
    public Color Border { get; }
    /// <summary>Hovered frames, scale ticks, focus-adjacent rules.</summary>
    public Color BorderStrong { get; }
    public Color Text { get; }
    public Color TextSecondary { get; }
    public Color TextTertiary { get; }
    /// <summary>
    /// The interactive colour. In this language it is ink, not a hue: a
    /// coloured thing on screen is always a reading, never a control.
    /// </summary>
    public Color Accent { get; }
    /// <summary>Text and glyphs on an <see cref="Accent"/> or state fill.</summary>
    public Color OnAccent { get; }
    /// <summary>Nominal readings: sparklines, meters, ok dots.</summary>
    public Color Signal { get; }
    public Color Good { get; }
    public Color Warm { get; }
    public Color Hot { get; }
    public Color Selection { get; }

    private Theme(bool dark) {
      IsDark = dark;
      if (dark) {
        Background = Color.FromArgb(0x0E, 0x0F, 0x11);
        Surface = Color.FromArgb(0x16, 0x17, 0x1A);
        SurfaceHover = Color.FromArgb(0x1B, 0x1C, 0x20);
        SurfaceSunken = Color.FromArgb(0x21, 0x23, 0x27);
        Border = Color.FromArgb(0x26, 0x28, 0x2D);
        BorderStrong = Color.FromArgb(0x3A, 0x3C, 0x42);
        Text = Color.FromArgb(0xEC, 0xEB, 0xE7);
        TextSecondary = Color.FromArgb(0xA3, 0xA2, 0x9C);
        TextTertiary = Color.FromArgb(0x84, 0x83, 0x7F);
        Accent = Text;
        OnAccent = Background;
        Signal = Color.FromArgb(0x4F, 0xD1, 0xB5);
        Warm = Color.FromArgb(0xF2, 0xB3, 0x3D);
        Hot = Color.FromArgb(0xFF, 0x5A, 0x4E);
        Selection = Color.FromArgb(0x24, 0x26, 0x2B);
      } else {
        Background = Color.FromArgb(0xF2, 0xF1, 0xED);
        Surface = Color.FromArgb(0xFA, 0xFA, 0xF8);
        SurfaceHover = Color.FromArgb(0xF5, 0xF4, 0xF0);
        SurfaceSunken = Color.FromArgb(0xE7, 0xE5, 0xDF);
        Border = Color.FromArgb(0xDE, 0xDB, 0xD3);
        BorderStrong = Color.FromArgb(0xC6, 0xC2, 0xB8);
        Text = Color.FromArgb(0x14, 0x14, 0x14);
        TextSecondary = Color.FromArgb(0x5E, 0x5C, 0x57);
        TextTertiary = Color.FromArgb(0x71, 0x6E, 0x69);
        Accent = Text;
        OnAccent = Color.White;
        Signal = Color.FromArgb(0x0E, 0x81, 0x6B);
        Warm = Color.FromArgb(0xA2, 0x61, 0x00);
        Hot = Color.FromArgb(0xD7, 0x26, 0x1E);
        Selection = Color.FromArgb(0xE9, 0xE7, 0xE1);
      }
      Good = Signal;
    }

    public Color ForSeverity(Severity severity) {
      switch (severity) {
        case Severity.Hot: return Hot;
        case Severity.Warm: return Warm;
        default: return Signal;
      }
    }

    /// <summary>Straight alpha blend of two opaque colours.</summary>
    public static Color Blend(Color background, Color foreground, float amount) {
      amount = Math.Max(0, Math.Min(1, amount));
      return Color.FromArgb(
        (int)Math.Round(background.R + (foreground.R - background.R) * amount),
        (int)Math.Round(background.G + (foreground.G - background.G) * amount),
        (int)Math.Round(background.B + (foreground.B - background.B) * amount));
    }

    // ---- typography ---------------------------------------------------------

    private static string? textFamily;
    private static string? semiboldFamily;
    private static string? displayFamily;
    private static string? headingFamily;
    private static string? figureFamily;
    private static string? figureLightFamily;
    private static string? captionFamily;
    private static string? monoFamily;

    /// <summary>Body text: Segoe UI Variable on Windows 11, Segoe UI before.</summary>
    public static string TextFamily {
      get { return textFamily ??= Pick("Segoe UI Variable Text", "Segoe UI"); }
    }

    public static string SemiboldFamily {
      get {
        return semiboldFamily ??= Pick("Segoe UI Variable Text Semibold",
          "Segoe UI Semibold", "Segoe UI");
      }
    }

    /// <summary>
    /// Large figures: Bahnschrift, the DIN of Windows, in a light weight, like
    /// the numerals of an instrument cluster.
    /// </summary>
    public static string DisplayFamily {
      get {
        return displayFamily ??= Pick("Bahnschrift SemiLight", "Bahnschrift",
          "Segoe UI Variable Display Semibold", "Segoe UI Semibold", "Segoe UI");
      }
    }

    /// <summary>Page and section headings.</summary>
    public static string HeadingFamily {
      get {
        return headingFamily ??= Pick("Segoe UI Variable Display Semib",
          "Segoe UI Variable Display Semibold", "Segoe UI Semibold", "Segoe UI");
      }
    }

    /// <summary>Secondary readings and table values.</summary>
    public static string FigureFamily {
      get { return figureFamily ??= Pick("Bahnschrift", "Segoe UI Semibold", "Segoe UI"); }
    }

    /// <summary>Readings that should stay light at medium sizes.</summary>
    public static string FigureLightFamily {
      get {
        return figureLightFamily ??= Pick("Bahnschrift SemiLight", "Bahnschrift",
          "Segoe UI");
      }
    }

    /// <summary>Uppercase captions above readings, column heads, tab numbers.</summary>
    public static string CaptionFamily {
      get {
        return captionFamily ??= Pick("Bahnschrift SemiBold SemiConden",
          "Bahnschrift SemiBold SemiCondensed", "Bahnschrift SemiBold",
          "Segoe UI Semibold", "Segoe UI");
      }
    }

    /// <summary>Identifiers such as microcode revisions and PCI IDs.</summary>
    public static string MonoFamily {
      get { return monoFamily ??= Pick("Cascadia Mono", "Consolas", "Courier New"); }
    }

    private static string Pick(params string[] candidates) {
      try {
        using (InstalledFontCollection installed = new InstalledFontCollection()) {
          foreach (string candidate in candidates)
            foreach (FontFamily family in installed.Families)
              if (string.Equals(family.Name, candidate,
                StringComparison.OrdinalIgnoreCase))
                return family.Name;
        }
      } catch (Exception) {
        // Font enumeration is best effort.
      }
      return SystemFonts.MessageBoxFont?.FontFamily.Name ?? "Segoe UI";
    }

    /// <summary>
    /// A font sized for a specific DPI. Sizes are given in points at 96 DPI
    /// and created in pixels, so owner-drawn controls stay crisp on every
    /// monitor of a per-monitor-DPI-aware process.
    /// </summary>
    public static Font CreateFont(string family, float points, FontStyle style,
      int dpi) {
      return new Font(family, points * dpi / 72f, style, GraphicsUnit.Pixel);
    }

    /// <summary>Distance from the top of a text cell to the baseline, in pixels.</summary>
    public static float Ascent(Font font) {
      FontFamily family = font.FontFamily;
      return font.Size * family.GetCellAscent(font.Style) /
        family.GetEmHeight(font.Style);
    }

    /// <summary>Uppercase caption type (labels above readings, column heads).</summary>
    public static Font CaptionFont(int dpi, float points = 7.5f) {
      return CreateFont(CaptionFamily, points, FontStyle.Regular, dpi);
    }

    /// <summary>Figures for secondary readings.</summary>
    public static Font FigureFont(int dpi, float points = 13f) {
      return CreateFont(FigureFamily, points, FontStyle.Regular, dpi);
    }

    /// <summary>Captions are set in capitals, like the legends on an instrument.</summary>
    public static string Caption(string text) {
      return text.ToUpper(System.Globalization.CultureInfo.CurrentCulture);
    }

    // ---- shapes -------------------------------------------------------------

    public static GraphicsPath RoundedRect(RectangleF bounds, float radius) {
      GraphicsPath path = new GraphicsPath();
      float diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
      if (diameter <= 0.5f) {
        path.AddRectangle(bounds);
        return path;
      }
      RectangleF arc = new RectangleF(bounds.Location, new SizeF(diameter, diameter));
      path.AddArc(arc, 180, 90);
      arc.X = bounds.Right - diameter;
      path.AddArc(arc, 270, 90);
      arc.Y = bounds.Bottom - diameter;
      path.AddArc(arc, 0, 90);
      arc.X = bounds.Left;
      path.AddArc(arc, 90, 90);
      path.CloseFigure();
      return path;
    }

    // ---- window chrome --------------------------------------------------------

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute,
      ref int value, int size);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_TEXT_COLOR = 36;
    private const int DWMWCP_ROUND = 2;
    private const int DWMWCP_ROUNDSMALL = 3;

    /// <summary>
    /// Colours the title bar like the window ground so the frame and content
    /// read as one surface, and asks for rounded corners. Attributes an older
    /// Windows build does not know are ignored.
    /// </summary>
    public void ApplyWindowChrome(Form form) {
      if (!form.IsHandleCreated)
        return;
      try {
        IntPtr handle = form.Handle;
        int dark = IsDark ? 1 : 0;
        DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, 4);
        int corners = DWMWCP_ROUND;
        DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corners, 4);
        int caption = ColorTranslator.ToWin32(Background);
        DwmSetWindowAttribute(handle, DWMWA_CAPTION_COLOR, ref caption, 4);
        int border = ColorTranslator.ToWin32(Background);
        DwmSetWindowAttribute(handle, DWMWA_BORDER_COLOR, ref border, 4);
        int text = ColorTranslator.ToWin32(Text);
        DwmSetWindowAttribute(handle, DWMWA_TEXT_COLOR, ref text, 4);
      } catch (Exception) {
        // dwmapi missing or refusing: keep the default frame.
      }
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? appName, string? idList);

    /// <summary>
    /// Dark or light scrollbars for a scrollable control (panels with
    /// AutoScroll, lists, text boxes). Applied now if the handle exists and
    /// again whenever it is recreated.
    /// </summary>
    public void ApplyScrollbars(Control control) {
      string name = IsDark ? "DarkMode_Explorer" : "Explorer";
      void Apply(object? sender, EventArgs e) {
        try {
          SetWindowTheme(control.Handle, name, null);
        } catch (Exception) {
          // uxtheme missing: keep the default scrollbars.
        }
      }
      control.HandleCreated -= Apply;
      control.HandleCreated += Apply;
      if (control.IsHandleCreated)
        Apply(control, EventArgs.Empty);
    }

    /// <summary>
    /// Title bar colours for a dialog, applied when its handle is created, and
    /// dark scrollbars for every scrollable control it contains.
    /// </summary>
    public void Attach(Form form) {
      void Apply(object? sender, EventArgs e) {
        ApplyWindowChrome(form);
      }
      form.HandleCreated += Apply;
      if (form.IsHandleCreated)
        ApplyWindowChrome(form);
      form.Load += delegate { ApplyScrollbarsDeep(form); };
    }

    private void ApplyScrollbarsDeep(Control parent) {
      foreach (Control child in parent.Controls) {
        if (child is ScrollableControl { AutoScroll: true } || child is TextBoxBase ||
          child is ListBox || child is ListView || child is TreeView ||
          child is DataGridView || child.GetType().Name == "TreeViewAdv")
          ApplyScrollbars(child);
        ApplyScrollbarsDeep(child);
      }
    }

    /// <summary>Small rounded corners for popup menus on Windows 11.</summary>
    public static void ApplyPopupCorners(Control popup) {
      if (!popup.IsHandleCreated)
        return;
      try {
        int corners = DWMWCP_ROUNDSMALL;
        DwmSetWindowAttribute(popup.Handle, DWMWA_WINDOW_CORNER_PREFERENCE,
          ref corners, 4);
      } catch (Exception) {
        // Cosmetic only.
      }
    }
  }
}
