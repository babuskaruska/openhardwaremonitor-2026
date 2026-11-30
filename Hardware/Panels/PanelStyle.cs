/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;

namespace OpenHardwareMonitor.Hardware.Panels {

  /// <summary>
  /// Panel colours: "#RRGGBB", "#AARRGGBB", or a Bench colour role
  /// ("@text", "@signal", "@warm", "@hot"…) that follows the panel's palette,
  /// so a ready-made panel looks right on a dark or a light panel.
  /// </summary>
  public static class PanelColor {

    /// <summary>The roles, in the order the designer offers them.</summary>
    public static readonly string[] Roles = {
      "background", "surface", "sunken", "border", "strong", "text", "secondary", "caption", "signal", "warm", "hot"
    };

    // Values from docs/design-language.md (Paper / Graphite).
    private static readonly uint[] Light = {
      0xFFF2F1ED, 0xFFFAFAF8, 0xFFE7E5DF, 0xFFDEDBD3, 0xFFC6C2B8, 0xFF141414, 0xFF5E5C57, 0xFF716E69,
      0xFF0E816B, 0xFFA26100, 0xFFD7261E
    };
    private static readonly uint[] Dark = {
      0xFF0E0F11, 0xFF16171A, 0xFF212327, 0xFF26282D, 0xFF3A3C42, 0xFFECEBE7, 0xFFA3A29C, 0xFF84837F,
      0xFF4FD1B5, 0xFFF2B33D, 0xFFFF5A4E
    };

    /// <summary>True when <paramref name="spec"/> is a colour this class understands.</summary>
    public static bool IsValid(string? spec) {
      return TryResolve(spec, true, out _);
    }

    /// <summary>The ARGB value of <paramref name="spec"/>, or <paramref name="fallback"/>.</summary>
    public static int Resolve(string? spec, bool dark, int fallback) {
      return TryResolve(spec, dark, out int argb) ? argb : fallback;
    }

    public static bool TryResolve(string? spec, bool dark, out int argb) {
      argb = 0;
      if (string.IsNullOrWhiteSpace(spec))
        return false;
      string s = spec!.Trim();
      if (s[0] == '@') {
        int index = Array.IndexOf(Roles, s.Substring(1).ToLowerInvariant());
        if (index < 0)
          return false;
        argb = unchecked((int)(dark ? Dark : Light)[index]);
        return true;
      }
      if (s[0] != '#' || (s.Length != 7 && s.Length != 9))
        return false;
      if (!uint.TryParse(s.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint value))
        return false;
      argb = unchecked((int)(s.Length == 7 ? 0xFF000000u | value : value));
      return true;
    }

    /// <summary>"#RRGGBB" (or "#AARRGGBB" when not opaque) for an ARGB value.</summary>
    public static string ToHex(int color) {
      uint argb = unchecked((uint)color);
      return (argb >> 24) == 0xFF
        ? "#" + (argb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture)
        : "#" + argb.ToString("X8", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The colour of a reading: the element colour, changed by the last
    /// threshold that matches (see <see cref="PanelThreshold"/>). A missing
    /// reading keeps the element colour.
    /// </summary>
    public static string ForValue(PanelElement element, float? value) {
      string color = element.Color;
      if (!value.HasValue || float.IsNaN(value.Value))
        return color;
      float v = value.Value;
      List<PanelThreshold> thresholds = element.Thresholds;
      for (int i = 0; i < thresholds.Count; i++) {
        PanelThreshold t = thresholds[i];
        if (t.Below ? v <= t.At : v >= t.At)
          color = t.Color;
      }
      return color;
    }

    /// <summary>
    /// The index of the threshold that sets the colour, or -1 for the
    /// element colour. The renderer keeps the resolved colour per index, so
    /// nothing is parsed on a tick.
    /// </summary>
    public static int ThresholdIndex(List<PanelThreshold> thresholds, float? value) {
      if (!value.HasValue || float.IsNaN(value.Value))
        return -1;
      float v = value.Value;
      int match = -1;
      for (int i = 0; i < thresholds.Count; i++) {
        PanelThreshold t = thresholds[i];
        if (t.Below ? v <= t.At : v >= t.At)
          match = i;
      }
      return match;
    }

    /// <summary>
    /// Thresholds as the designer writes them: "70 @warm; 85 @hot", with
    /// "&lt;" before a number for a threshold below ("&lt;20 @hot").
    /// </summary>
    public static string FormatThresholds(List<PanelThreshold> thresholds) {
      List<string> parts = new List<string>();
      foreach (PanelThreshold t in thresholds)
        parts.Add((t.Below ? "<" : "") + t.At.ToString("0.###", CultureInfo.InvariantCulture) + " " + t.Color);
      return string.Join("; ", parts);
    }

    /// <summary>Parses <see cref="FormatThresholds"/>; false (and a reason) for anything else.</summary>
    public static bool TryParseThresholds(string? text, out List<PanelThreshold> thresholds, out string? error) {
      thresholds = new List<PanelThreshold>();
      error = null;
      if (string.IsNullOrWhiteSpace(text))
        return true;
      foreach (string raw in text!.Split(';')) {
        string part = raw.Trim();
        if (part.Length == 0)
          continue;
        string[] bits = part.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (bits.Length != 2) {
          error = "Write each threshold as a number and a colour, for example 70 @warm.";
          return false;
        }
        bool below = bits[0].StartsWith("<", StringComparison.Ordinal);
        string number = below ? bits[0].Substring(1) : bits[0].TrimStart('>');
        if (!float.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out float at) ||
          !float.IsFinite(at)) {
          error = "\"" + bits[0] + "\" is not a number.";
          return false;
        }
        if (!IsValid(bits[1])) {
          error = "\"" + bits[1] + "\" is not a colour (#RRGGBB or a role such as @warm).";
          return false;
        }
        thresholds.Add(new PanelThreshold { At = at, Color = bits[1], Below = below });
      }
      if (thresholds.Count > PanelDocument.MaxThresholds) {
        error = "At most " + PanelDocument.MaxThresholds + " thresholds.";
        return false;
      }
      return true;
    }
  }
}
