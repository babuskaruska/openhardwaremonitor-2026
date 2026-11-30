/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2009-2012 Michael Möller <mmoeller@openhardwaremonitor.org>

*/

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Utilities;

namespace OpenHardwareMonitor.GUI {
  public class SensorNotifyIcon : IDisposable {

    // Shell_NotifyIcon truncates tooltips; keep within the classic limit so
    // the hardware name is shortened rather than the value being cut off.
    private const int MaxTooltipLength = 63;

    private UnitManager unitManager;

    private ISensor sensor;
    private NotifyIcon notifyIcon;
    private ContextMenuStrip contextMenu;
    private Bitmap bitmap;
    private Graphics graphics;
    private Color color;
    private Color darkColor;
    private Brush brush;
    private Brush darkBrush;
    private Pen pen;
    private Font font;
    private Font smallFont;

    public SensorNotifyIcon(SystemTray sensorSystemTray, ISensor sensor,
      bool balloonTip, PersistentSettings settings, UnitManager unitManager)
    {
      this.unitManager = unitManager;
      this.sensor = sensor;
      this.notifyIcon = new NotifyIcon();

      // Until a colour is chosen: one that shows on the taskbar. Black, the
      // default from the days of light taskbars, cannot be read on the dark
      // taskbar Windows 10 and 11 start with.
      Color defaultColor = TaskbarIsDark() ? Color.White : Color.Black;
      if (sensor.SensorType == SensorType.Load ||
          sensor.SensorType == SensorType.Control ||
          sensor.SensorType == SensorType.Level)
      {
        defaultColor = Color.FromArgb(0xff, 0x70, 0x8c, 0xf1);
      }
      Color = settings.GetValue(new Identifier(sensor.Identifier,
        "traycolor").ToString(), defaultColor);

      this.pen = new Pen(Color.FromArgb(96, Color.Black));

      contextMenu = new ContextMenuStrip();
      ToolStripMenuItem hideShowItem = new ToolStripMenuItem(Tr("Show or hide"));
      hideShowItem.Click += delegate(object obj, EventArgs args) {
        sensorSystemTray.SendHideShowCommand();
      };
      contextMenu.Items.Add(hideShowItem);
      // Pinned sensor icons replace the main tray icon, so they need the
      // export too.
      ToolStripMenuItem exportItem = new ToolStripMenuItem(Tr("Export for AI"));
      exportItem.Click += delegate(object obj, EventArgs args) {
        sensorSystemTray.SendExportDiagnosticsCommand();
      };
      contextMenu.Items.Add(exportItem);
      contextMenu.Items.Add(new ToolStripSeparator());
      ToolStripMenuItem removeItem = new ToolStripMenuItem(Tr("Remove from tray"));
      removeItem.Click += delegate(object obj, EventArgs args) {
        sensorSystemTray.Remove(this.sensor);
      };
      contextMenu.Items.Add(removeItem);
      ToolStripMenuItem colorItem = new ToolStripMenuItem(Tr("Change colour…"));
      colorItem.Click += delegate(object obj, EventArgs args) {
        using (ColorDialog dialog = new ColorDialog()) {
          dialog.Color = Color;
          if (dialog.ShowDialog() == DialogResult.OK) {
            Color = dialog.Color;
            settings.SetValue(new Identifier(sensor.Identifier,
              "traycolor").ToString(), Color);
          }
        }
      };
      contextMenu.Items.Add(colorItem);
      contextMenu.Items.Add(new ToolStripSeparator());
      ToolStripMenuItem exitItem = new ToolStripMenuItem(Tr("Exit"));
      exitItem.Click += delegate(object obj, EventArgs args) {
        sensorSystemTray.SendExitCommand();
      };
      contextMenu.Items.Add(exitItem);
      this.notifyIcon.ContextMenuStrip = contextMenu;
      this.notifyIcon.DoubleClick += delegate(object obj, EventArgs args) {
        sensorSystemTray.SendHideShowCommand();
      };

      // Size the icon for the display. This used to be derived from a new
      // Bitmap's HorizontalResolution, which is 96 regardless of the monitor,
      // so the text icons were always drawn at 16x16 and scaled up blurrily
      // on high-DPI displays.
      Size iconSize = SystemInformation.SmallIconSize;
      int width = Math.Max(16, iconSize.Width);
      int height = Math.Max(16, iconSize.Height);

      // adjust the font size to the icon size
      FontFamily family = SystemFonts.MessageBoxFont.FontFamily;
      float baseSize;
      switch (family.Name) {
        case "Segoe UI": baseSize = 12; break;
        case "Tahoma": baseSize = 11; break;
        default: baseSize = 12; break;
      }

      this.font = new Font(family,
        baseSize * width / 16.0f, GraphicsUnit.Pixel);
      this.smallFont = new Font(family,
        0.75f * baseSize * width / 16.0f, GraphicsUnit.Pixel);

      this.bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
      this.graphics = Graphics.FromImage(this.bitmap);
      this.graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
      this.graphics.SmoothingMode = SmoothingMode.HighQuality;
    }

    public ISensor Sensor {
      get { return sensor; }
    }

    /// <summary>
    /// Whether the taskbar is dark ("Windows mode" in the colour settings).
    /// Dark when Windows does not say: that is its default.
    /// </summary>
    internal static bool TaskbarIsDark() {
      try {
        using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
          @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
          return !(key?.GetValue("SystemUsesLightTheme") is int light && light != 0);
      } catch (Exception ex) when (ex is System.Security.SecurityException ||
        ex is UnauthorizedAccessException || ex is System.IO.IOException) {
        return true;
      }
    }

    public Color Color {
      get { return color; }
      set {
        this.color = value;
        this.lastIconKey = null;
        this.darkColor = Color.FromArgb(255,
          this.color.R / 3,
          this.color.G / 3,
          this.color.B / 3);
        Brush brush = this.brush;
        this.brush = new SolidBrush(this.color);
        if (brush != null)
          brush.Dispose();
        Brush darkBrush = this.darkBrush;
        this.darkBrush = new SolidBrush(this.darkColor);
        if (darkBrush != null)
          darkBrush.Dispose();
      }
    }

    public void Dispose() {
      Icon icon = notifyIcon.Icon;
      notifyIcon.Visible = false;
      notifyIcon.Icon = null;
      if (icon != null)
        icon.Dispose();
      notifyIcon.Dispose();
      contextMenu.Dispose();

      if (brush != null)
        brush.Dispose();
      if (darkBrush != null)
        darkBrush.Dispose();
      pen.Dispose();
      graphics.Dispose();
      bitmap.Dispose();
      font.Dispose();
      smallFont.Dispose();
    }

    private string GetString() {
      if (!sensor.Value.HasValue)
        return "-";

      switch (sensor.SensorType) {
        case SensorType.Voltage:
          return string.Format("{0:F1}", sensor.Value);
        case SensorType.Clock:
          return string.Format("{0:F1}", 1e-3f * sensor.Value);
        case SensorType.Load:
          return string.Format("{0:F0}", sensor.Value);
        case SensorType.Temperature:
          if (unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit)
            return string.Format("{0:F0}",
              UnitManager.CelsiusToFahrenheit(sensor.Value));
          else
            return string.Format("{0:F0}", sensor.Value);
        case SensorType.Fan:
          return string.Format("{0:F1}", 1e-3f * sensor.Value);
        case SensorType.Flow:
          return string.Format("{0:F1}", 1e-3f * sensor.Value);
        case SensorType.Control:
          return string.Format("{0:F0}", sensor.Value);
        case SensorType.Level:
          return string.Format("{0:F0}", sensor.Value);
        case SensorType.Power:
          return string.Format("{0:F0}", sensor.Value);
        case SensorType.Data:
          return string.Format("{0:F0}", sensor.Value);
        case SensorType.Factor:
          return string.Format("{0:F1}", sensor.Value);
      }
      // Every other type (throughput, small data, current, energy, ...) used
      // to show "-" and an empty tooltip value. Two or three characters fit.
      float? reading = sensor.Value;
      if (!reading.HasValue || !float.IsFinite(reading.Value))
        return "-";
      float magnitude = Math.Abs(reading.Value);
      if (magnitude >= 1000)
        return string.Format("{0:F1}", 1e-3f * reading.Value);
      return string.Format(magnitude < 10 ? "{0:F1}" : "{0:F0}", reading.Value);
    }

    private Icon CreateTransparentIcon() {
      string text = GetString();
      int count = 0;
      for (int i = 0; i < text.Length; i++)
        if ((text[i] >= '0' && text[i] <= '9') || text[i] == '-')
          count++;
      bool small = count > 2;

      graphics.Clear(Color.Black);
      TextRenderer.DrawText(graphics, text, small ? smallFont : font,
        new Point(-2, small ? 1 : 0), Color.White, Color.Black);

      BitmapData data = bitmap.LockBits(
        new Rectangle(0, 0, bitmap.Width, bitmap.Height),
        ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);

      IntPtr Scan0 = data.Scan0;

      int numBytes = bitmap.Width * bitmap.Height * 4;
      byte[] bytes = new byte[numBytes];
      Marshal.Copy(Scan0, bytes, 0, numBytes);
      bitmap.UnlockBits(data);

      byte red, green, blue;
      for (int i = 0; i < bytes.Length; i += 4) {
        blue = bytes[i];
        green = bytes[i + 1];
        red = bytes[i + 2];

        bytes[i] = color.B;
        bytes[i + 1] = color.G;
        bytes[i + 2] = color.R;
        bytes[i + 3] = (byte)(0.3 * red + 0.59 * green + 0.11 * blue);
      }

      return IconFactory.Create(bytes, bitmap.Width, bitmap.Height,
        PixelFormat.Format32bppArgb);
    }

    private Icon CreatePercentageIcon() {
      try {
        graphics.Clear(Color.Transparent);
      } catch (ArgumentException) {
        graphics.Clear(Color.Black);
      }
      graphics.FillRectangle(darkBrush, 0.5f, -0.5f, bitmap.Width - 2, bitmap.Height);
      float value = sensor.Value.GetValueOrDefault();
      float y = (bitmap.Height / 100.0f) * (100 - value);
      graphics.FillRectangle(brush, 0.5f, -0.5f + y, bitmap.Width - 2, bitmap.Height - y);
      graphics.DrawRectangle(pen, 1, 0, bitmap.Width - 3, bitmap.Height - 1);

      BitmapData data = bitmap.LockBits(
        new Rectangle(0, 0, bitmap.Width, bitmap.Height),
        ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
      byte[] bytes = new byte[bitmap.Width * bitmap.Height * 4];
      Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
      bitmap.UnlockBits(data);

      return IconFactory.Create(bytes, bitmap.Width, bitmap.Height,
        PixelFormat.Format32bppArgb);
    }

    // What the icon and tooltip last showed. Most updates change neither, and
    // rebuilding an icon means drawing, an icon handle and a shell call.
    private string lastIconKey;
    private string lastText;

    private string GetIconKey() {
      switch (sensor.SensorType) {
        case SensorType.Load:
        case SensorType.Control:
        case SensorType.Level:
          // The bar moves in whole pixels.
          float value = sensor.Value.GetValueOrDefault();
          return "%" + ((int)Math.Round(bitmap.Height * value / 100.0f)).ToString(
            System.Globalization.CultureInfo.InvariantCulture);
        default:
          return GetString();
      }
    }

    public void Update() {
      string iconKey = GetIconKey();
      if (iconKey != lastIconKey || notifyIcon.Icon == null) {
        lastIconKey = iconKey;
        Icon icon = notifyIcon.Icon;

        switch (sensor.SensorType) {
          case SensorType.Load:
          case SensorType.Control:
          case SensorType.Level:
            notifyIcon.Icon = CreatePercentageIcon();
            break;
          default:
            notifyIcon.Icon = CreateTransparentIcon();
            break;
        }

        if (icon != null)
          icon.Dispose();
      }

      string format = "";
      switch (sensor.SensorType) {
        case SensorType.Voltage: format = "\n{0}: {1:F2} V"; break;
        case SensorType.Clock: format = "\n{0}: {1:F0} MHz"; break;
        case SensorType.Load: format = "\n{0}: {1:F1} %"; break;
        case SensorType.Temperature: format = "\n{0}: {1:F1} °C"; break;
        case SensorType.Fan: format = "\n{0}: {1:F0} RPM"; break;
        case SensorType.Flow: format = "\n{0}: {1:F0} L/h"; break;
        case SensorType.Control: format = "\n{0}: {1:F1} %"; break;
        case SensorType.Level: format = "\n{0}: {1:F1} %"; break;
        case SensorType.Power: format = "\n{0}: {1:F0} W"; break;
        case SensorType.Data: format = "\n{0}: {1:F0} GB"; break;
        case SensorType.Factor: format = "\n{0}: {1:F3}"; break;
        default:
          string unit = SensorTypeInfo.Unit(sensor.SensorType);
          format = "\n{0}: {1:F1}" + (unit.Length > 0 ? " " + unit : "");
          break;
      }
      string formattedValue = string.Format(format, sensor.Name, sensor.Value);

      if (sensor.SensorType == SensorType.Temperature &&
        unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit)
      {
        format = "\n{0}: {1:F1} °F";
        formattedValue = string.Format(format, sensor.Name,
          UnitManager.CelsiusToFahrenheit(sensor.Value));
      }

      string hardwareName = sensor.Hardware.Name;
      hardwareName = hardwareName.Substring(0, Math.Max(0,
        Math.Min(MaxTooltipLength - formattedValue.Length, hardwareName.Length)));
      string text = hardwareName + formattedValue;
      if (text.Length > MaxTooltipLength)
        text = text.Substring(0, MaxTooltipLength);

      if (text != lastText) {
        lastText = text;
        notifyIcon.Text = text;
      }
      if (!notifyIcon.Visible)
        notifyIcon.Visible = true;
    }
  }
}
