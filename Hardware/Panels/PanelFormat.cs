/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;

namespace OpenHardwareMonitor.Hardware.Panels {

  /// <summary>
  /// Readings and clocks written into a character buffer, without
  /// allocating: a panel redraws every second for as long as the PC runs.
  /// </summary>
  public static class PanelFormat {

    private static readonly string[] FixedFormats = { "F0", "F1", "F2", "F3" };

    public const string Fahrenheit = "°F";
    private const string KilobytesPerSecond = "KB/s";

    /// <summary>The digits after the point for an element (its own, else the sensor type's usual).</summary>
    public static int DecimalsFor(int decimals, SensorType? type) {
      if (decimals >= 0)
        return Math.Min(decimals, 3);
      if (!type.HasValue)
        return 1;
      return Math.Min(Math.Max(SensorTypeInfo.Decimals(type.Value), 0), 3);
    }

    /// <summary>
    /// Writes <paramref name="value"/> for display and returns the number of
    /// characters written. <paramref name="unit"/> is the unit to show after
    /// it: from the sensor type for "auto" (°F when
    /// <paramref name="fahrenheit"/>, KB/s for slow throughput), nothing for
    /// "none", or the element's own text.
    /// </summary>
    public static int FormatValue(Span<char> destination, float value, SensorType? type, int decimals,
      bool fahrenheit, string unitSetting, out string unit) {
      bool auto = string.Equals(unitSetting, "auto", StringComparison.OrdinalIgnoreCase);
      unit = auto ? (type.HasValue ? SensorTypeInfo.Unit(type.Value) : "")
        : string.Equals(unitSetting, "none", StringComparison.OrdinalIgnoreCase) ? "" : unitSetting;
      if (type == SensorType.Temperature && fahrenheit) {
        value = value * 1.8f + 32;
        if (auto)
          unit = Fahrenheit;
      } else if (type == SensorType.Throughput && auto && Math.Abs(value) < 1) {
        value *= 1024;
        unit = KilobytesPerSecond;
      }
      int digits = DecimalsFor(decimals, type);
      if (float.IsNaN(value) || float.IsInfinity(value)) {
        return Write(destination, "–");
      }
      // No "-0" for a reading that rounds to zero.
      if (Math.Round(value, digits) == 0)
        value = 0;
      if (value.TryFormat(destination, out int written, FixedFormats[digits], CultureInfo.CurrentCulture))
        return written;
      return Write(destination, "#");
    }

    /// <summary>The value as a number on the element's scale (°F applied), for meters and thresholds.</summary>
    public static float ScaleValue(float value, SensorType? type, bool fahrenheit) {
      return type == SensorType.Temperature && fahrenheit ? value * 1.8f + 32 : value;
    }

    private static int Write(Span<char> destination, string text) {
      int n = Math.Min(text.Length, destination.Length);
      text.AsSpan(0, n).CopyTo(destination);
      return n;
    }

    // ---- Clock ------------------------------------------------------------------------

    /// <summary>The clock formats the designer offers (any mix of the tokens works).</summary>
    public static readonly string[] ClockPresets = {
      "HH:mm", "HH:mm:ss", "h:mm tt", "dddd", "ddd d MMM", "d MMMM yyyy", "yyyy-MM-dd", "dd.MM.yyyy"
    };

    public const int MaxClockFormat = 64;

    /// <summary>True when every letter of <paramref name="format"/> is a known token (or quoted).</summary>
    public static bool IsValidClockFormat(string? format) {
      if (string.IsNullOrEmpty(format) || format!.Length > MaxClockFormat)
        return false;
      bool quoted = false;
      foreach (char c in format) {
        if (c == '\'') {
          quoted = !quoted;
          continue;
        }
        if (quoted || !char.IsLetter(c))
          continue;
        if ("HhmsdMyt".IndexOf(c) < 0)
          return false;
      }
      return !quoted;
    }

    /// <summary>True when the format shows seconds (the panel then redraws the clock every tick).</summary>
    public static bool ShowsSeconds(string? format) {
      return format != null && format.IndexOf('s') >= 0;
    }

    /// <summary>
    /// Writes <paramref name="time"/> in <paramref name="format"/>: HH H hh h
    /// mm m ss s tt, dddd ddd dd d, MMMM MMM MM M, yyyy yy, 'quoted text'.
    /// Names come from the current culture. Returns the characters written.
    /// </summary>
    public static int FormatClock(Span<char> destination, DateTime time, string format) {
      DateTimeFormatInfo info = CultureInfo.CurrentCulture.DateTimeFormat;
      int n = 0;
      int i = 0;
      while (i < format.Length && n < destination.Length) {
        char c = format[i];
        if (c == '\'') {
          int end = format.IndexOf('\'', i + 1);
          if (end < 0)
            end = format.Length;
          for (int k = i + 1; k < end && n < destination.Length; k++)
            destination[n++] = format[k];
          i = end + 1;
          continue;
        }
        int run = 1;
        while (i + run < format.Length && format[i + run] == c)
          run++;
        switch (c) {
          case 'H': n += Number(destination.Slice(n), time.Hour, run >= 2 ? 2 : 1); break;
          case 'h': {
            int h = time.Hour % 12;
            n += Number(destination.Slice(n), h == 0 ? 12 : h, run >= 2 ? 2 : 1);
            break;
          }
          case 'm': n += Number(destination.Slice(n), time.Minute, run >= 2 ? 2 : 1); break;
          case 's': n += Number(destination.Slice(n), time.Second, run >= 2 ? 2 : 1); break;
          case 't': {
            string designator = time.Hour < 12 ? info.AMDesignator : info.PMDesignator;
            n += Write(destination.Slice(n), run >= 2 || designator.Length == 0 ? designator : designator.Substring(0, 1));
            break;
          }
          case 'd':
            if (run >= 4)
              n += Write(destination.Slice(n), info.GetDayName(time.DayOfWeek));
            else if (run == 3)
              n += Write(destination.Slice(n), info.GetAbbreviatedDayName(time.DayOfWeek));
            else
              n += Number(destination.Slice(n), time.Day, run);
            break;
          case 'M':
            if (run >= 4)
              n += Write(destination.Slice(n), info.GetMonthName(time.Month));
            else if (run == 3)
              n += Write(destination.Slice(n), info.GetAbbreviatedMonthName(time.Month));
            else
              n += Number(destination.Slice(n), time.Month, run);
            break;
          case 'y':
            n += run >= 3 ? Number(destination.Slice(n), time.Year, 4) : Number(destination.Slice(n), time.Year % 100, 2);
            break;
          default:
            for (int k = 0; k < run && n < destination.Length; k++)
              destination[n++] = c;
            break;
        }
        i += run;
      }
      return n;
    }

    private static int Number(Span<char> destination, int value, int minDigits) {
      if (value.TryFormat(destination, out int written, minDigits >= 4 ? "D4" : minDigits == 2 ? "D2" : "D1",
        CultureInfo.InvariantCulture))
        return written;
      return 0;
    }
  }
}
