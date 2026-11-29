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
using System.Text;
using HidSharp;

namespace OpenHardwareMonitor.Hardware.Controller {

  /// <summary>
  /// USB coolers and power supplies (HID devices), following
  /// LibreHardwareMonitor's controller and PSU groups. Detection only lists
  /// the HID devices and opens the ones whose vendor and product IDs are
  /// known; every other device (keyboards, mice and so on) is never opened
  /// or sent anything.
  /// </summary>
  internal sealed class ControllerGroup : IGroup {

    private readonly List<Hardware> hardware = new List<Hardware>();
    private readonly StringBuilder report = new StringBuilder();

    /// <summary>The kind of supported device a vendor/product pair is, or null.</summary>
    internal static string? Classify(int vendorId, int productId) {
      if (vendorId == CorsairPsu.VendorId && CorsairPsu.Models.ContainsKey(productId))
        return "corsairpsu";
      if (vendorId == MsiPsu.VendorId && Array.IndexOf(MsiPsu.ProductIds, productId) >= 0)
        return "msipsu";
      if (vendorId == KrakenV3.VendorId && KrakenV3.IsSupported(productId))
        return "krakenv3";
      if (vendorId == KrakenV3.VendorId && productId == KrakenV2.ProductId)
        return "krakenv2";
      if (vendorId == AquaComputer.VendorId && AquaComputer.Models.ContainsKey(productId))
        return "aquacomputer";
      return null;
    }

    public ControllerGroup(ISettings settings) {
      report.AppendLine("USB Coolers and Power Supplies");
      report.AppendLine();

      IEnumerable<HidDevice> devices;
      try {
        devices = DeviceList.Local.GetHidDevices();
      } catch (Exception e) when (e is TypeInitializationException ||
        e is InvalidOperationException || e is System.ComponentModel.Win32Exception ||
        e is DllNotFoundException)
      {
        report.AppendLine(" HID devices cannot be listed: " + e.Message);
        return;
      }

      Dictionary<string, int> counts = new Dictionary<string, int>();
      HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (HidDevice device in devices) {
        int vendorId, productId;
        try {
          vendorId = device.VendorID;
          productId = device.ProductID;
        } catch (Exception e) when (HidHardware.IsDeviceError(e)) {
          continue;
        }
        string? kind = Classify(vendorId, productId);
        if (kind == null)
          continue;
        // A device can expose several HID collections; take the first that works.
        string key = kind + ":" + PhysicalPath(device.DevicePath);
        if (seen.Contains(key))
          continue;
        counts.TryGetValue(kind, out int index);
        Hardware? created = null;
        HidHardware.BeginConstruction();
        try {
          switch (kind) {
            case "corsairpsu": created = new CorsairPsu(device, index, settings); break;
            case "msipsu": created = new MsiPsu(device, index, settings); break;
            case "krakenv3": created = new KrakenV3(device, index, settings); break;
            case "krakenv2": created = new KrakenV2(device, index, settings); break;
            case "aquacomputer":
              created = new AquaComputer(device, AquaComputer.Models[productId], index, settings);
              break;
          }
        } catch (Exception e) when (HidHardware.IsDeviceError(e) ||
          e is ArgumentException || e is IndexOutOfRangeException)
        {
          HidHardware.EndConstruction(false);
          report.AppendFormat(CultureInfo.InvariantCulture, " {0:X4}:{1:X4} failed: {2}{3}",
            vendorId, productId, e.Message, Environment.NewLine);
          continue;
        }
        HidHardware.EndConstruction(true);
        if (created == null)
          continue;
        seen.Add(key);
        counts[kind] = index + 1;
        hardware.Add(created);
        report.AppendFormat(CultureInfo.InvariantCulture, " {0:X4}:{1:X4} {2}{3}",
          vendorId, productId, created.Name, Environment.NewLine);
      }
      if (hardware.Count == 0)
        report.AppendLine(" None found.");
      report.AppendLine();
    }

    /// <summary>A HID device path without its collection part (&amp;col01).</summary>
    internal static string PhysicalPath(string devicePath) {
      if (string.IsNullOrEmpty(devicePath))
        return "";
      return System.Text.RegularExpressions.Regex.Replace(devicePath.ToLowerInvariant(),
        "&col[0-9a-f]{2}", "");
    }

    public IHardware[] Hardware {
      get { return hardware.ToArray(); }
    }

    public string GetReport() {
      return report.ToString();
    }

    public void Close() {
      foreach (Hardware h in hardware)
        h.Close();
    }
  }
}
