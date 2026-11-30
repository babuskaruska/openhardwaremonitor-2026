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
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Panels;
using OpenHardwareMonitor.Utilities;

namespace OpenHardwareMonitor.GUI.Panels {

  /// <summary>
  /// Owns the sensor panel: which panel, on which screen, whether it opens
  /// with the app; the panel window and the designer. Ticks once per sensor
  /// update on the UI thread, while the sensor thread waits, so it reads the
  /// same values as every other view.
  /// </summary>
  internal sealed class SensorPanelService : IDisposable {

    public const string WindowScreen = "window";
    private const string KeyPanel = "sensorPanel.panel";
    private const string KeyScreen = "sensorPanel.screen";
    private const string KeyScreenSize = "sensorPanel.screenSize";
    private const string KeyAutoStart = "sensorPanel.autoStart";
    private const string KeyTopMost = "sensorPanel.topMost";
    private const string DefaultPanel = PanelStore.BuiltInPrefix + "minimal";
    /// <summary>Unbound sensors are looked for again this often (a device that appears late).</summary>
    private const int RebindTicks = 60;

    private readonly IComputer computer;
    private readonly PersistentSettings settings;
    private readonly UnitManager units;
    private readonly Func<Theme> theme;
    private SensorPanelWindow? window;
    private PanelRenderer? renderer;
    private PanelSurface? surface;
    private PanelDesigner? designer;
    private bool rebind = true;
    private int ticksSinceBind;

    public SensorPanelService(IComputer computer, PersistentSettings settings, UnitManager units, Func<Theme> theme,
      Func<int> interval, Action<Action> runLocked) {
      RunLocked = runLocked;
      this.computer = computer;
      this.settings = settings;
      this.units = units;
      this.theme = theme;
      Interval = interval;
      Store = PanelStore.Default();
      computer.HardwareAdded += delegate { rebind = true; };
      computer.HardwareRemoved += delegate { rebind = true; };
      Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public PanelStore Store { get; }

    /// <summary>Runs an action under the hardware lock (reads of sensor values outside a tick).</summary>
    public Action<Action> RunLocked { get; }

    /// <summary>The sensor update interval in milliseconds (graphs size their history from it).</summary>
    public Func<int> Interval { get; }

    public IComputer Computer {
      get { return computer; }
    }

    public UnitManager Units {
      get { return units; }
    }

    public Theme Theme {
      get { return theme(); }
    }

    /// <summary>Why the panel did not open, for Settings; null when it did or was not asked to.</summary>
    public string? Problem { get; private set; }

    public event EventHandler? StateChanged;

    // ---- Settings ----

    public string PanelKey {
      get { return settings.GetValue(KeyPanel, DefaultPanel); }
      set {
        settings.SetValue(KeyPanel, value);
        if (IsOpen)
          Reopen();
        StateChanged?.Invoke(this, EventArgs.Empty);
      }
    }

    /// <summary>A monitor's device name, or <see cref="WindowScreen"/>.</summary>
    public string ScreenName {
      get { return settings.GetValue(KeyScreen, ""); }
      set {
        settings.SetValue(KeyScreen, value);
        Screen? screen = FindScreen(value, null);
        if (screen != null)
          settings.SetValue(KeyScreenSize, SizeText(screen.Bounds.Size));
        if (IsOpen)
          Reopen();
        StateChanged?.Invoke(this, EventArgs.Empty);
      }
    }

    public bool AutoStart {
      get { return settings.GetValue(KeyAutoStart, false); }
      set { settings.SetValue(KeyAutoStart, value); }
    }

    public bool TopMost {
      get { return settings.GetValue(KeyTopMost, true); }
      set {
        settings.SetValue(KeyTopMost, value);
        if (IsOpen)
          Reopen();
      }
    }

    public bool IsOpen {
      get { return window != null && !window.IsDisposed; }
    }

    private static string SizeText(Size size) {
      return size.Width.ToString(CultureInfo.InvariantCulture) + "x" + size.Height.ToString(CultureInfo.InvariantCulture);
    }

    // ---- Screens ----

    /// <summary>
    /// The monitor called <paramref name="deviceName"/>; when Windows gave
    /// it another name (a USB display reconnected), the secondary monitor of
    /// the size it had.
    /// </summary>
    public Screen? FindScreen(string deviceName, string? sizeText) {
      if (string.IsNullOrEmpty(deviceName) || deviceName == WindowScreen)
        return null;
      Screen[] screens = Screen.AllScreens;
      Screen? byName = null;
      foreach (Screen s in screens)
        if (string.Equals(s.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
          byName = s;
      if (byName != null && (sizeText == null || SizeText(byName.Bounds.Size) == sizeText))
        return byName;
      if (sizeText != null)
        foreach (Screen s in screens)
          if (!s.Primary && SizeText(s.Bounds.Size) == sizeText)
            return s;
      return byName;
    }

    /// <summary>A short description of a monitor for menus: its number, size and place.</summary>
    public static string Describe(Screen screen) {
      string name = screen.DeviceName.TrimStart('\\', '.');
      if (name.StartsWith("DISPLAY", StringComparison.OrdinalIgnoreCase))
        name = TrF("Display {0}", name.Substring(7));
      return name + " · " + screen.Bounds.Width + " × " + screen.Bounds.Height + (screen.Primary ? " · " + Tr("main") : "");
    }

    public string DescribeScreen() {
      string name = ScreenName;
      if (name == WindowScreen)
        return Tr("In a window");
      if (name.Length == 0)
        return Tr("Not chosen");
      Screen? screen = FindScreen(name, settings.GetValue(KeyScreenSize, null!));
      return screen != null ? Describe(screen) : TrF("Not connected ({0})", name.TrimStart('\\', '.'));
    }

    public string DescribePanel() {
      string key = PanelKey;
      foreach (PanelEntry entry in Store.List())
        if (entry.Key == key)
          return (entry.ReadyMade ? Tr(entry.Name) : entry.Name) + " · " + entry.Width + " × " + entry.Height + (entry.ReadyMade ? " · " + Tr("ready-made") : "");
      return TrF("Missing ({0})", key);
    }

    // ---- Opening and closing ----

    /// <summary>At start: opens the panel when it is set to open with the app (not in safe mode).</summary>
    public void StartIfConfigured() {
      if (!AutoStart || SafeMode.IsActive)
        return;
      Open(false);
    }

    /// <summary>
    /// Opens the panel on its screen. Returns false (and sets
    /// <see cref="Problem"/>) when the screen is not connected or the panel
    /// cannot be read. <paramref name="userAsked"/> lets a missing screen
    /// fall back to a window so the user sees something.
    /// </summary>
    public bool Open(bool userAsked) {
      Close();
      Problem = null;
      PanelDocument document;
      try {
        document = Store.Load(PanelKey);
      } catch (Exception ex) when (ex is PanelFormatException || ex is IOException ||
        ex is UnauthorizedAccessException) {
        Problem = TrF("The panel could not be read: {0}", ex.Message);
        ApplicationLog.Warning("Sensor panel: " + Problem);
        StateChanged?.Invoke(this, EventArgs.Empty);
        return false;
      }
      bool windowed = ScreenName == WindowScreen;
      Rectangle bounds;
      Screen? screen = windowed ? null : FindScreen(ScreenName, settings.GetValue(KeyScreenSize, null!));
      if (screen != null) {
        bounds = screen.Bounds;
      } else {
        if (!windowed && !userAsked) {
          Problem = ScreenName.Length == 0 ? Tr("Choose the screen for the panel.") :
            Tr("The panel's screen is not connected.");
          ApplicationLog.Info("Sensor panel not opened: " + Problem);
          StateChanged?.Invoke(this, EventArgs.Empty);
          return false;
        }
        if (!windowed)
          Problem = ScreenName.Length == 0 ? Tr("No screen is chosen, so the panel opened in a window.") :
            Tr("The panel's screen is not connected, so the panel opened in a window.");
        windowed = true;
        Rectangle work = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 800);
        float fit = Math.Min(1f, Math.Min(work.Width * 0.7f / document.Width, work.Height * 0.7f / document.Height));
        Size size = new Size((int)(document.Width * fit), (int)(document.Height * fit));
        bounds = new Rectangle(work.X + (work.Width - size.Width) / 2, work.Y + (work.Height - size.Height) / 2,
          size.Width, size.Height);
      }

      renderer = new PanelRenderer(document, Store, Interval()) { Fahrenheit = units.TemperatureUnit == TemperatureUnit.Fahrenheit };
      surface = new PanelSurface(renderer);
      rebind = true;
      window = new SensorPanelWindow(windowed, bounds, TopMost);
      if (windowed) {
        // The client area keeps the panel's proportions.
        window.ClientSize = bounds.Size;
      }
      window.FormClosed += delegate {
        // A windowed panel the user closed.
        DisposePanel();
        StateChanged?.Invoke(this, EventArgs.Empty);
      };
      window.Surface = surface;
      window.Show();
      StateChanged?.Invoke(this, EventArgs.Empty);
      return true;
    }

    public void Close() {
      SensorPanelWindow? w = window;
      window = null;
      if (w != null && !w.IsDisposed)
        w.CloseForGood();
      DisposePanel();
    }

    private void DisposePanel() {
      window = null;
      surface?.Dispose();
      surface = null;
      renderer?.Dispose();
      renderer = null;
    }

    private void Reopen() {
      Open(true);
    }

    /// <summary>The designer saved the panel that is showing: show the new version.</summary>
    public void PanelSaved(string key) {
      if (IsOpen && key == PanelKey)
        Reopen();
      StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) {
      if (window == null || window.IsDisposed || window.Windowed)
        return;
      if (window.InvokeRequired) {
        window.BeginInvoke((Action)(() => OnDisplaySettingsChanged(sender, e)));
        return;
      }
      Screen? screen = FindScreen(ScreenName, settings.GetValue(KeyScreenSize, null!));
      if (screen == null) {
        // The display went away: close; it opens again with the app or from Settings.
        Close();
        Problem = Tr("The panel's screen was disconnected.");
        StateChanged?.Invoke(this, EventArgs.Empty);
        return;
      }
      window.Place(screen.Bounds);
    }

    // ---- Updates ----

    private List<ISensor> AllSensors() {
      return PanelSensorBinding.AllSensors(computer.Hardware);
    }

    /// <summary>Once per sensor update, on the UI thread, under the hardware lock.</summary>
    public void Tick() {
      if (renderer != null && window != null) {
        ticksSinceBind++;
        if (rebind || (ticksSinceBind >= RebindTicks && renderer.HasUnbound)) {
          renderer.Bind(AllSensors());
          rebind = false;
          ticksSinceBind = 0;
        }
        renderer.Fahrenheit = units.TemperatureUnit == TemperatureUnit.Fahrenheit;
        window.Tick();
      }
      designer?.Tick();
    }

    /// <summary>The sensors a designer offers, by hardware.</summary>
    public List<ISensor> SensorsForPicker() {
      return AllSensors();
    }

    // ---- Designer ----

    public void OpenDesigner(IWin32Window? owner, string? key = null) {
      if (designer != null && !designer.IsDisposed) {
        designer.Activate();
        return;
      }
      designer = new PanelDesigner(this, key ?? PanelKey);
      designer.FormClosed += delegate { designer = null; };
      designer.Show();
    }

    public void Dispose() {
      Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
      designer?.Close();
      Close();
    }
  }
}
