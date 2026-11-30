/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Widgets {

  /// <summary>How a widget reading is written.</summary>
  public enum WidgetUnit {
    None,
    Temperature,     // °C in, °C or °F out
    Percent,
    ClockGHz,        // MHz in
    Watts,
    Throughput,      // MB/s (2^20) in, B/s to GB/s out
    Gigabytes,       // GB (2^30) in
    Megabytes,       // MB (2^20) in, shown in GB from 1024
    KilowattHours,   // mWh in
    Money,           // in the currency, 2 decimals
    MoneyPerHour,
    Sensor           // a custom sensor: its own type's unit and decimals
  }

  /// <summary>
  /// A reading as text, made again only when what it shows changes. A widget
  /// asks for its text every update; with a steady value it gets the very
  /// same string back, so an idle widget allocates nothing (the same idea as
  /// the overview modules). The number and the unit are separate so the
  /// headline can set the unit smaller.
  /// </summary>
  public sealed class CachedReading {

    public const string Dash = "–";

    private long key = long.MinValue;
    private int variant = int.MinValue;
    private bool fahrenheit;
    private string? prefix;

    public string Number { get; private set; } = Dash;
    public string Unit { get; private set; } = "";

    /// <summary>Changes whenever <see cref="Number"/> or <see cref="Unit"/> does; the renderer keys its measurements on it.</summary>
    public int Version { get; private set; }

    /// <summary>Width of the number as last measured by the renderer, and for which font.</summary>
    public float MeasuredWidth { get; set; }
    public object? MeasuredFont { get; set; }
    public int MeasuredVersion { get; set; } = -1;

    /// <summary>Sets the text for <paramref name="value"/>; true when it changed.</summary>
    public bool Set(float? value, WidgetUnit unit, bool fahrenheit, SensorType sensorType = SensorType.Factor,
      string? currency = null) {
      if (!value.HasValue || float.IsNaN(value.Value) || float.IsInfinity(value.Value)) {
        if (key == long.MinValue && variant == -1)
          return false;
        key = long.MinValue;
        variant = -1;
        Number = Dash;
        Unit = "";
        Version++;
        return true;
      }

      double v = value.Value;
      int decimals;
      string unitText;
      int scale = 0;
      switch (unit) {
        case WidgetUnit.Temperature:
          if (fahrenheit)
            v = v * 1.8 + 32;
          decimals = 0;
          unitText = fahrenheit ? "°F" : "°C";
          break;
        case WidgetUnit.Percent:
          decimals = 0;
          unitText = "%";
          break;
        case WidgetUnit.ClockGHz:
          v /= 1000;
          decimals = 2;
          unitText = "GHz";
          break;
        case WidgetUnit.Watts:
          decimals = Math.Abs(v) < 10 ? 1 : 0;
          unitText = "W";
          break;
        case WidgetUnit.Throughput:
          // MB/s of 2^20 bytes in.
          double bytes = v * 1048576.0;
          if (bytes < 1024) {
            v = bytes;
            scale = 0;
            unitText = "B/s";
          } else if (bytes < 1048576) {
            v = bytes / 1024;
            scale = 1;
            unitText = "KB/s";
          } else if (bytes < 1073741824.0) {
            v = bytes / 1048576;
            scale = 2;
            unitText = "MB/s";
          } else {
            v = bytes / 1073741824.0;
            scale = 3;
            unitText = "GB/s";
          }
          decimals = scale == 0 || v >= 100 ? 0 : 1;
          break;
        case WidgetUnit.Gigabytes:
          decimals = 1;
          unitText = "GB";
          break;
        case WidgetUnit.Megabytes:
          if (v >= 1024) {
            v /= 1024;
            decimals = 1;
            scale = 1;
            unitText = "GB";
          } else {
            decimals = 0;
            unitText = "MB";
          }
          break;
        case WidgetUnit.KilowattHours:
          v /= 1e6;
          decimals = v < 10 ? 2 : 1;
          unitText = "kWh";
          break;
        case WidgetUnit.Money:
          decimals = 2;
          unitText = "";
          break;
        case WidgetUnit.MoneyPerHour:
          decimals = 2;
          unitText = "/h";
          break;
        case WidgetUnit.Sensor:
          if (sensorType == SensorType.Temperature)
            goto case WidgetUnit.Temperature;
          if (sensorType == SensorType.Throughput)
            goto case WidgetUnit.Throughput;
          if (sensorType == SensorType.Energy)
            goto case WidgetUnit.KilowattHours;
          if (sensorType == SensorType.SmallData)
            goto case WidgetUnit.Megabytes;
          decimals = SensorTypeInfo.Decimals(sensorType);
          unitText = SensorTypeInfo.Unit(sensorType);
          scale = 16 + (int)sensorType;
          break;
        default:
          decimals = 1;
          unitText = "";
          break;
      }

      long q = (long)Math.Round(v * Pow10(decimals));
      int newVariant = (int)unit * 4096 + scale * 16 + decimals;
      bool money = unit == WidgetUnit.Money || unit == WidgetUnit.MoneyPerHour;
      if (q == key && newVariant == variant && fahrenheit == this.fahrenheit &&
        (!money || ReferenceEquals(currency, prefix) || currency == prefix))
        return false;
      key = q;
      variant = newVariant;
      this.fahrenheit = fahrenheit;
      prefix = money ? currency : null;
      string number = (q / Pow10(decimals)).ToString(Format(decimals), CultureInfo.CurrentCulture);
      Number = money && !string.IsNullOrEmpty(currency) ? currency + number : number;
      Unit = unitText;
      Version++;
      return true;
    }

    private static double Pow10(int decimals) {
      switch (decimals) {
        case 0: return 1;
        case 1: return 10;
        case 2: return 100;
        default: return Math.Pow(10, decimals);
      }
    }

    private static string Format(int decimals) {
      switch (decimals) {
        case 0: return "F0";
        case 1: return "F1";
        case 2: return "F2";
        case 3: return "F3";
        default: return "F" + decimals.ToString(CultureInfo.InvariantCulture);
      }
    }

    /// <summary>"64 °C", "12.5 MB/s", "€0.04/h": the number and the unit together, for lists.</summary>
    public override string ToString() {
      return Unit.Length == 0 ? Number : Unit[0] == '/' ? Number + Unit : Number + " " + Unit;
    }
  }

  /// <summary>
  /// A "number unit" string for a row, cached like <see cref="CachedReading"/>
  /// but joined once per change, so drawing a row never concatenates.
  /// </summary>
  public sealed class CachedRowText {

    private readonly CachedReading reading = new CachedReading();

    public string Text { get; private set; } = CachedReading.Dash;

    public int Version {
      get { return reading.Version; }
    }

    public bool Set(float? value, WidgetUnit unit, bool fahrenheit, SensorType sensorType = SensorType.Factor,
      string? currency = null) {
      if (!reading.Set(value, unit, fahrenheit, sensorType, currency))
        return false;
      Text = reading.ToString();
      return true;
    }

    /// <summary>Sets a fixed text such as "Active"; true when it changed.</summary>
    public bool SetText(string text) {
      if (ReferenceEquals(text, Text))
        return false;
      Text = text;
      reading.Set(null, WidgetUnit.None, false);
      return true;
    }
  }
}
