/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) LibreHardwareMonitor and Contributors.
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;

namespace OpenHardwareMonitor.Hardware.Controller {

  /// <summary>Number formats of the USB device protocols, as pure functions.</summary>
  internal static class HidDecode {

    /// <summary>
    /// PMBus LINEAR11: a signed 5-bit exponent over a signed 11-bit mantissa.
    /// </summary>
    public static float Linear11(ushort value) {
      int exponent = (short)value >> 11;
      int mantissa = (short)(value << 5) >> 5;
      return mantissa * MathF.Pow(2, exponent);
    }

    public static ushort UInt16BE(byte[] data, int offset) {
      return (ushort)(data[offset] << 8 | data[offset + 1]);
    }

    public static ushort UInt16LE(byte[] data, int offset) {
      return (ushort)(data[offset] | data[offset + 1] << 8);
    }

    /// <summary>
    /// A big-endian Aqua Computer reading, or null when the sensor is not
    /// connected (the device then reports 0x7FFF).
    /// </summary>
    public static ushort? AquaValue(byte[] data, int offset) {
      if (offset < 0 || offset + 1 >= data.Length)
        return null;
      ushort value = UInt16BE(data, offset);
      return value == 0x7FFF ? null : value;
    }

    /// <summary>A zero-terminated ASCII string.</summary>
    public static string Ascii(byte[] data, int offset, int maxLength) {
      int end = offset;
      int limit = Math.Min(data.Length, offset + maxLength);
      while (end < limit && data[end] != 0)
        end++;
      return System.Text.Encoding.ASCII.GetString(data, offset, end - offset).Trim();
    }
  }
}
