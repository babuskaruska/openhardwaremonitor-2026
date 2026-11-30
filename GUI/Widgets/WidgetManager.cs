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
using System.Runtime.InteropServices;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Utilities;

namespace OpenHardwareMonitor.GUI.Widgets {

  /// <summary>
  /// Owns the desktop widgets: their settings, windows and feeds. The main
  /// window calls <see cref="Update"/> after each sensor update; a widget is
  /// redrawn only when one of its readings changed, and nothing at all runs
  /// while the widgets are switched off or covered by a full-screen game.
  /// </summary>
  internal sealed class WidgetManager : IDisposable {

    public static string HotkeyText => Tr("Ctrl+Alt+Shift+W");

    private sealed class Entry {
      public Entry(WidgetConfig config) {
        Config = config;
        Feed = new WidgetFeed(config);
      }

      public readonly WidgetConfig Config;
      public readonly WidgetFeed Feed;
      public readonly WidgetRenderer Renderer = new WidgetRenderer();
      public WidgetWindow? Window;
      public WidgetLayout Layout;
      public Theme Theme = Theme.Dark;
      public Action<Graphics>? Paint;
      public bool Dirty = true;
      public bool Covered;
    }

    private readonly IComputer computer;
    private readonly PersistentSettings settings;
    private readonly UnitManager units;
    private readonly List<Entry> entries = new List<Entry>();
    private bool visible;
    private bool clickThrough;
    private bool snap;
    private bool hideFullScreen;
    private string layoutKey;
    private volatile bool rebind = true;
    // Windows wait for the first sensor update, so they never open on an
    // empty computer saying "No processor found".
    private bool started;
    private HotkeyWindow? hotkey;
    private bool showDesktopHooked;
    private readonly char[] classBuffer = new char[64];
    private const long WS_CAPTION = 0x00C00000;
    private int shellAsk, shellState;
    private readonly List<Rectangle> scratch = new List<Rectangle>();

    public WidgetManager(IComputer computer, PersistentSettings settings, UnitManager units) {
      this.computer = computer;
      this.settings = settings;
      this.units = units;
      clickThrough = settings.GetValue(WidgetStore.ClickThroughKey, false);
      snap = settings.GetValue(WidgetStore.SnapKey, true);
      hideFullScreen = settings.GetValue(WidgetStore.HideFullScreenKey, true);
      layoutKey = CurrentLayoutKey();

      WidgetStore.MigrateLegacyGadget(settings, settings.GetNames(), layoutKey);
      foreach (WidgetConfig config in WidgetStore.Load(settings, settings.GetNames()))
        entries.Add(new Entry(config));

      computer.HardwareAdded += OnHardwareAdded;
      computer.HardwareRemoved += OnHardwareRemoved;
      Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    /// <summary>Energy prices for the PC power widget; asked only while one is shown.</summary>
    public Func<WidgetEnergy>? Energy { get; set; }

    /// <summary>A widget was double-clicked: bring the main window forward.</summary>
    public event EventHandler? OpenMainWindowRequested;

    /// <summary>"Widget settings…" in a widget's menu (null from the tray).</summary>
    public event Action<WidgetConfig?>? OpenSettingsRequested;

    /// <summary>The list or a setting changed (to refresh the Settings page).</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Asks the owner to switch the widgets on or off through its saved
    /// option (the classic menu shows the same switch); without a handler
    /// the manager switches itself.
    /// </summary>
    public event Action<bool>? VisibleRequested;

    private void RequestVisible(bool value) {
      if (VisibleRequested != null)
        VisibleRequested(value);
      else
        Visible = value;
    }

    /// <summary>Click-through went on from a widget's menu; the caller says how to get back.</summary>
    public event EventHandler? LockedFromWidget;

    public IReadOnlyList<WidgetConfig> Widgets {
      get {
        List<WidgetConfig> list = new List<WidgetConfig>(entries.Count);
        foreach (Entry entry in entries)
          list.Add(entry.Config);
        return list;
      }
    }

    public bool CanAdd {
      get { return entries.Count < WidgetStore.MaxWidgets; }
    }

    // ---- switches -------------------------------------------------------------------

    /// <summary>The master switch ("Show desktop widgets").</summary>
    public bool Visible {
      get { return visible; }
      set {
        if (visible == value)
          return;
        visible = value;
        if (visible) {
          if (started)
            ShowAll();
        } else {
          HideAll();
        }
        UpdateHotkey();
        Changed?.Invoke(this, EventArgs.Empty);
      }
    }

    /// <summary>Click-through: the mouse falls through every widget to what is under it.</summary>
    public bool ClickThrough {
      get { return clickThrough; }
      set {
        if (clickThrough == value)
          return;
        clickThrough = value;
        settings.SetValue(WidgetStore.ClickThroughKey, value);
        foreach (Entry entry in entries)
          if (entry.Window != null)
            entry.Window.ClickThrough = value;
        Changed?.Invoke(this, EventArgs.Empty);
      }
    }

    public bool Snap {
      get { return snap; }
      set {
        snap = value;
        settings.SetValue(WidgetStore.SnapKey, value);
      }
    }

    public bool HideFullScreen {
      get { return hideFullScreen; }
      set {
        hideFullScreen = value;
        settings.SetValue(WidgetStore.HideFullScreenKey, value);
        if (!value)
          foreach (Entry entry in entries)
            Uncover(entry);
      }
    }

    // ---- the list -------------------------------------------------------------------

    /// <summary>Adds a widget and shows it (switching widgets on).</summary>
    public WidgetConfig Add(WidgetKind kind, string? hardware = null) {
      if (!CanAdd)
        throw new InvalidOperationException("At most " + WidgetStore.MaxWidgets + " widgets.");
      WidgetConfig config = new WidgetConfig {
        Id = WidgetStore.NextId(settings, Widgets),
        Kind = kind,
        Hardware = hardware
      };
      Entry entry = new Entry(config);
      entries.Add(entry);
      entry.Feed.Bind(Roots());
      WidgetStore.Save(settings, config);
      WidgetStore.SaveList(settings, Widgets);
      if (!visible) {
        RequestVisible(true); // shows every widget, this one included
      } else {
        ShowEntry(entry);
      }
      PlaceNew(entry);
      Changed?.Invoke(this, EventArgs.Empty);
      return config;
    }

    public void Remove(WidgetConfig config) {
      Entry? entry = Find(config);
      if (entry == null)
        return;
      entries.Remove(entry);
      entry.Window?.Dispose();
      entry.Renderer.Dispose();
      WidgetStore.Delete(settings, config, settings.GetNames());
      WidgetStore.SaveList(settings, Widgets);
      UpdateShowDesktopHook();
      UpdateHotkey();
      Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Saves a changed widget and shows the change at once.</summary>
    public void Apply(WidgetConfig config) {
      Entry? entry = Find(config);
      if (entry == null)
        return;
      WidgetStore.Save(settings, config);
      entry.Feed.Bind(Roots());
      if (entry.Window != null) {
        entry.Window.TopMost = config.Layer == WidgetLayer.OnTop;
        entry.Window.Locked = config.Locked;
        entry.Dirty = true;
        Refresh(entry);
      }
      UpdateShowDesktopHook();
      Changed?.Invoke(this, EventArgs.Empty);
    }

    private Entry? Find(WidgetConfig config) {
      foreach (Entry entry in entries)
        if (entry.Config == config)
          return entry;
      return null;
    }

    public IEnumerable<WidgetConfig> CustomWidgets {
      get {
        foreach (Entry entry in entries)
          if (entry.Config.Kind == WidgetKind.Custom)
            yield return entry.Config;
      }
    }

    public static bool Contains(WidgetConfig config, ISensor sensor) {
      return config.Sensors.Contains(sensor.Identifier.ToString());
    }

    /// <summary>
    /// Adds the sensor to a Sensors widget, or takes it off when it is there
    /// already. With no widget given, a new Sensors widget is made for it.
    /// </summary>
    public void ToggleSensor(WidgetConfig? config, ISensor sensor) {
      string id = sensor.Identifier.ToString();
      if (config == null) {
        if (!CanAdd)
          return;
        config = Add(WidgetKind.Custom);
      }
      if (config.Sensors.Contains(id))
        config.Sensors.Remove(id);
      else if (config.Sensors.Count < WidgetConfig.MaxSensors)
        config.Sensors.Add(id);
      Apply(config);
      if (!visible)
        RequestVisible(true);
    }

    // ---- update ---------------------------------------------------------------------

    /// <summary>
    /// After each sensor update, on the UI thread while the sensor thread
    /// waits. Reads the values, and redraws only the widgets whose text,
    /// meters or trend changed.
    /// </summary>
    public void Update() {
      bool first = !started;
      started = true;
      if (!visible || entries.Count == 0)
        return;
      if (first) {
        rebind = false;
        ShowAll();
      }
      if (rebind) {
        rebind = false;
        IReadOnlyList<IHardware> roots = Roots();
        foreach (Entry entry in entries) {
          entry.Feed.Bind(roots);
          entry.Dirty = true;
        }
      }
      if (hideFullScreen)
        CheckFullScreen();

      bool fahrenheit = units.TemperatureUnit == TemperatureUnit.Fahrenheit;
      WidgetEnergy energy = default;
      bool energyRead = false;
      foreach (Entry entry in entries) {
        if (entry.Window == null || entry.Covered)
          continue;
        if (entry.Config.Kind == WidgetKind.Power && !energyRead) {
          energyRead = true;
          try {
            energy = Energy != null ? Energy() : default;
          } catch (Exception ex) {
            NonFatalErrors.Report("Desktop widgets", ex);
          }
        }
        if (entry.Feed.Update(fahrenheit, energy) || entry.Dirty)
          Refresh(entry);
      }
    }

    private void Refresh(Entry entry) {
      WidgetWindow? window = entry.Window;
      if (window == null)
        return;
      entry.Dirty = false;
      entry.Theme = WidgetRenderer.Resolve(entry.Config.Theme);
      WidgetLayout layout = WidgetRenderer.Measure(entry.Feed, window.Dpi);
      bool resized = layout.Size != window.Size;
      entry.Layout = layout;
      window.Alpha = (byte)Math.Round(entry.Config.Opacity * 255 / 100.0);
      entry.Paint ??= g => entry.Renderer.Render(g, entry.Feed, entry.Layout, entry.Theme, entry.Window!.Dpi);
      window.Present(layout.Size, entry.Paint);
      if (resized && !window.IsMoving) {
        // A taller card must not hang off the bottom of the screen.
        Point kept = WidgetPlacement.KeepOnScreen(window.Bounds, WorkAreas());
        if (kept != window.Location) {
          window.MoveTo(kept);
          window.Present(layout.Size, entry.Paint);
        }
      }
    }

    private IReadOnlyList<IHardware> Roots() {
      return computer.Hardware;
    }

    // ---- windows --------------------------------------------------------------------

    private void ShowAll() {
      foreach (Entry entry in entries) {
        entry.Feed.Bind(Roots());
        ShowEntry(entry);
      }
      UpdateShowDesktopHook();
    }

    private void HideAll() {
      foreach (Entry entry in entries) {
        entry.Window?.Dispose();
        entry.Window = null;
        entry.Paint = null;
        entry.Covered = false;
      }
      UpdateShowDesktopHook();
    }

    private void ShowEntry(Entry entry) {
      if (entry.Window != null)
        return;
      List<Rectangle> areas = WorkAreas();
      Point start = entry.Config.Positions.TryGetValue(layoutKey, out Point remembered) ? remembered
        : entry.Config.LastPosition ?? Point.Empty;
      WidgetWindow window = new WidgetWindow(start, entry.Config.Layer == WidgetLayer.OnTop, clickThrough) {
        Locked = entry.Config.Locked
      };
      entry.Window = window;
      entry.Paint = null;
      WidgetLayout layout = WidgetRenderer.Measure(entry.Feed, window.Dpi);
      Point place = WidgetPlacement.Resolve(entry.Config, layoutKey, areas, layout.Size,
        WidgetPlacement.Default(PrimaryWorkArea(), OtherBounds(entry), layout.Size, Px(16, window.Dpi), Px(8, window.Dpi)));
      window.MoveTo(place);
      window.Moved += delegate { OnMoved(entry); };
      window.DpiChanged += delegate {
        entry.Dirty = true;
        Refresh(entry);
      };
      window.MenuRequested += (sender, at) => ShowMenu(entry, at);
      window.DoubleClicked += delegate { OpenMainWindowRequested?.Invoke(this, EventArgs.Empty); };
      window.Snap = proposed => SnapTo(entry, proposed);
      entry.Feed.Update(units.TemperatureUnit == TemperatureUnit.Fahrenheit,
        entry.Config.Kind == WidgetKind.Power && Energy != null ? SafeEnergy() : default);
      entry.Dirty = true;
      Refresh(entry);
      window.Visible = true;
    }

    private WidgetEnergy SafeEnergy() {
      try {
        return Energy!();
      } catch (Exception ex) {
        NonFatalErrors.Report("Desktop widgets", ex);
        return default;
      }
    }

    /// <summary>A brand-new widget goes into the column at the right of the main screen.</summary>
    private void PlaceNew(Entry entry) {
      WidgetWindow? window = entry.Window;
      if (window == null)
        return;
      Point place = WidgetPlacement.Default(PrimaryWorkArea(), OtherBounds(entry), window.Size,
        Px(16, window.Dpi), Px(8, window.Dpi));
      window.MoveTo(place);
      Refresh(entry);
      WidgetStore.SavePosition(settings, entry.Config, layoutKey, window.Location);
    }

    private List<Rectangle> OtherBounds(Entry except) {
      List<Rectangle> list = new List<Rectangle>();
      foreach (Entry entry in entries)
        if (entry != except && entry.Window != null)
          list.Add(entry.Window.Bounds);
      return list;
    }

    private void OnMoved(Entry entry) {
      if (entry.Window == null)
        return;
      WidgetStore.SavePosition(settings, entry.Config, layoutKey, entry.Window.Location);
    }

    private Point SnapTo(Entry entry, Rectangle proposed) {
      if (!snap || entry.Window == null)
        return proposed.Location;
      int dpi = entry.Window.Dpi;
      scratch.Clear();
      foreach (Entry other in entries)
        if (other != entry && other.Window != null && other.Window.Visible)
          scratch.Add(other.Window.Bounds);
      return WidgetSnap.Snap(proposed, WorkAreas(), scratch, Px(12, dpi), Px(8, dpi), Px(8, dpi));
    }

    private static int Px(float logical, int dpi) {
      return (int)Math.Round(logical * dpi / 96f);
    }

    private static List<Rectangle> WorkAreas() {
      List<Rectangle> areas = new List<Rectangle>();
      foreach (Screen screen in Screen.AllScreens)
        areas.Add(screen.WorkingArea);
      return areas;
    }

    private static Rectangle PrimaryWorkArea() {
      return Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
    }

    private static string CurrentLayoutKey() {
      List<(Rectangle, int)> monitors = new List<(Rectangle, int)>();
      foreach (Screen screen in Screen.AllScreens)
        monitors.Add((screen.Bounds, MonitorDpi(screen.Bounds)));
      return MonitorLayout.Key(monitors);
    }

    private static int MonitorDpi(Rectangle bounds) {
      try {
        IntPtr monitor = NativeMethods.MonitorFromPoint(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2), 2);
        if (NativeMethods.GetDpiForMonitor(monitor, 0, out uint x, out _) == 0)
          return (int)x;
      } catch (DllNotFoundException) {
      } catch (EntryPointNotFoundException) {
      }
      return 96;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) {
      if (UiThread.Redirect(() => OnDisplaySettingsChanged(sender, e)))
        return;
      try {
        layoutKey = CurrentLayoutKey();
        if (!visible)
          return;
        List<Rectangle> areas = WorkAreas();
        foreach (Entry entry in entries) {
          WidgetWindow? window = entry.Window;
          if (window == null)
            continue;
          Point place = WidgetPlacement.Resolve(entry.Config, layoutKey, areas, window.Size, window.Location);
          window.MoveTo(place);
          entry.Dirty = true;
          Refresh(entry);
        }
      } catch (Exception ex) {
        NonFatalErrors.Report("Desktop widgets", ex);
      }
    }

    // ---- hardware -------------------------------------------------------------------

    private void OnHardwareAdded(IHardware hardware) {
      Hook(hardware, true);
      rebind = true;
    }

    private void OnHardwareRemoved(IHardware hardware) {
      Hook(hardware, false);
      rebind = true;
    }

    private void Hook(IHardware hardware, bool add) {
      if (add) {
        hardware.SensorAdded += OnSensorsChanged;
        hardware.SensorRemoved += OnSensorsChanged;
      } else {
        hardware.SensorAdded -= OnSensorsChanged;
        hardware.SensorRemoved -= OnSensorsChanged;
      }
      foreach (IHardware sub in hardware.SubHardware)
        Hook(sub, add);
    }

    private void OnSensorsChanged(ISensor sensor) {
      rebind = true;
    }

    // ---- full screen and show desktop -----------------------------------------------

    private void CheckFullScreen() {
      Rectangle? covered = null;
      try {
        IntPtr foreground = NativeMethods.GetForegroundWindow();
        if (foreground != IntPtr.Zero) {
          Rectangle? bounds = NativeMethods.GetWindowRect(foreground, out NativeMethods.Rect r)
            ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : (Rectangle?)null;
          Rectangle monitor = Rectangle.Empty;
          IntPtr handle = NativeMethods.MonitorFromWindow(foreground, 2);
          NativeMethods.MonitorInfo info = new NativeMethods.MonitorInfo { Size = Marshal.SizeOf<NativeMethods.MonitorInfo>() };
          if (handle != IntPtr.Zero && NativeMethods.GetMonitorInfo(handle, ref info))
            monitor = Rectangle.FromLTRB(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom);
          // Asking the shell takes about 0.1 ms; a covering window answers by itself, otherwise ask every few updates.
          bool byRect = bounds.HasValue && !monitor.IsEmpty && bounds.Value.Contains(monitor);
          if (!byRect && ++shellAsk % 4 == 1) {
            try {
              NativeMethods.SHQueryUserNotificationState(out shellState);
            } catch (EntryPointNotFoundException) {
              shellState = 0;
            }
          }
          int state = byRect ? 0 : shellState;
          bool candidate = state == FullScreenRule.Busy || state == FullScreenRule.RunningD3DFullScreen ||
            state == FullScreenRule.PresentationMode || bounds.HasValue && bounds.Value.Contains(monitor);
          bool shell = candidate && IsShell(foreground);
          // A maximized window under an auto-hidden taskbar covers the monitor too, but keeps its title bar.
          bool framed = candidate && ((long)NativeMethods.GetWindowLongPtr(foreground, -16) & WS_CAPTION) == WS_CAPTION;
          covered = FullScreenRule.Covered(state, bounds, monitor, shell, framed);
        }
      } catch (Exception ex) {
        NonFatalErrors.Report("Desktop widgets", ex);
      }
      foreach (Entry entry in entries) {
        WidgetWindow? window = entry.Window;
        if (window == null)
          continue;
        bool cover = covered.HasValue && covered.Value.IntersectsWith(window.Bounds);
        if (cover && !entry.Covered) {
          entry.Covered = true;
          window.Visible = false;
        } else if (!cover && entry.Covered) {
          Uncover(entry);
        }
      }
    }

    private void Uncover(Entry entry) {
      if (!entry.Covered || entry.Window == null)
        return;
      entry.Covered = false;
      entry.Dirty = true;
      Refresh(entry);
      entry.Window.Visible = true;
    }

    /// <summary>The desktop, the taskbar: windows that cover a monitor without being a full-screen program.</summary>
    private bool IsShell(IntPtr window) {
      int length = NativeMethods.GetClassName(window, classBuffer, classBuffer.Length);
      if (length <= 0)
        return false;
      ReadOnlySpan<char> name = new ReadOnlySpan<char>(classBuffer, 0, length);
      return name.SequenceEqual("Progman") || name.SequenceEqual("WorkerW") ||
        name.SequenceEqual("Shell_TrayWnd") || name.SequenceEqual("Shell_SecondaryTrayWnd");
    }

    private void UpdateShowDesktopHook() {
      bool want = false;
      foreach (Entry entry in entries)
        if (entry.Window != null && entry.Config.Layer == WidgetLayer.Desktop)
          want = true;
      if (want == showDesktopHooked)
        return;
      showDesktopHooked = want;
      if (want) {
        ShowDesktop.Instance.ShowDesktopChanged += OnShowDesktopChanged;
      } else {
        ShowDesktop.Instance.ShowDesktopChanged -= OnShowDesktopChanged;
        foreach (Entry entry in entries)
          if (entry.Window != null)
            entry.Window.Raised = false;
      }
    }

    private void OnShowDesktopChanged(bool showDesktop) {
      if (UiThread.Redirect(() => OnShowDesktopChanged(showDesktop)))
        return;
      foreach (Entry entry in entries)
        if (entry.Window != null)
          entry.Window.Raised = showDesktop && entry.Config.Layer == WidgetLayer.Desktop;
    }

    // ---- hotkey ---------------------------------------------------------------------

    private void UpdateHotkey() {
      bool want = visible && entries.Count > 0;
      if (want && hotkey == null) {
        hotkey = new HotkeyWindow(() => ClickThrough = !ClickThrough);
        if (!hotkey.Registered)
          ApplicationLog.Info("Desktop widgets: Ctrl+Alt+Shift+W is taken by another program; use the tray menu to unlock widgets.");
      } else if (!want && hotkey != null) {
        hotkey.Dispose();
        hotkey = null;
      }
    }

    // ---- menus ----------------------------------------------------------------------

    private void ShowMenu(Entry entry, Point at) {
      WidgetConfig config = entry.Config;
      ContextMenuStrip menu = new ContextMenuStrip();

      ToolStripMenuItem size = new ToolStripMenuItem(Tr("Size"));
      foreach (WidgetSize value in new[] { WidgetSize.Compact, WidgetSize.Normal, WidgetSize.Large }) {
        WidgetSize chosen = value;
        size.DropDownItems.Add(new ToolStripMenuItem(WidgetConfig.SizeName(value), null, delegate {
          config.Size = chosen;
          Apply(config);
        }) { Checked = config.Size == value });
      }
      menu.Items.Add(size);

      ToolStripMenuItem theme = new ToolStripMenuItem(Tr("Theme"));
      foreach (WidgetTheme value in new[] { WidgetTheme.Auto, WidgetTheme.Dark, WidgetTheme.Light }) {
        WidgetTheme chosen = value;
        theme.DropDownItems.Add(new ToolStripMenuItem(value == WidgetTheme.Auto ? Tr("Auto (like OHM Bench)") :
          WidgetConfig.ThemeName(value), null, delegate {
            config.Theme = chosen;
            Apply(config);
          }) { Checked = config.Theme == value });
      }
      theme.DropDownItems.Add(new ToolStripSeparator());
      theme.DropDownItems.Add(new ToolStripMenuItem(Tr("No background"), null, delegate {
        config.Transparent = !config.Transparent;
        Apply(config);
      }) { Checked = config.Transparent });
      menu.Items.Add(theme);

      ToolStripMenuItem opacity = new ToolStripMenuItem(Tr("Opacity"));
      foreach (int value in new[] { 100, 90, 80, 60, 40 }) {
        int chosen = value;
        opacity.DropDownItems.Add(new ToolStripMenuItem(value.ToString(CultureInfo.CurrentCulture) + " %", null, delegate {
          config.Opacity = chosen;
          Apply(config);
        }) { Checked = config.Opacity == value });
      }
      menu.Items.Add(opacity);

      menu.Items.Add(new ToolStripMenuItem(Tr("On top of windows"), null, delegate {
        config.Layer = config.Layer == WidgetLayer.OnTop ? WidgetLayer.Desktop : WidgetLayer.OnTop;
        Apply(config);
      }) { Checked = config.Layer == WidgetLayer.OnTop });
      menu.Items.Add(new ToolStripMenuItem(Tr("Lock position"), null, delegate {
        config.Locked = !config.Locked;
        Apply(config);
      }) { Checked = config.Locked });
      menu.Items.Add(new ToolStripSeparator());
      menu.Items.Add(new ToolStripMenuItem(Tr("Click-through (lock all widgets)"), null, delegate {
        ClickThrough = true;
        LockedFromWidget?.Invoke(this, EventArgs.Empty);
      }) { ShortcutKeyDisplayString = HotkeyText });
      menu.Items.Add(new ToolStripMenuItem(Tr("Widget settings…"), null, delegate { OpenSettingsRequested?.Invoke(config); }));
      menu.Items.Add(new ToolStripMenuItem(Tr("Remove this widget"), null, delegate { Remove(config); }));
      menu.Items.Add(new ToolStripSeparator());
      menu.Items.Add(new ToolStripMenuItem(Tr("Open OHM Bench"), null,
        delegate { OpenMainWindowRequested?.Invoke(this, EventArgs.Empty); }));
      menu.Closed += delegate {
        System.Threading.SynchronizationContext.Current?.Post(_ => menu.Dispose(), null);
      };
      menu.Show(at);
    }

    /// <summary>The "Desktop widgets" submenu of the icon next to the clock.</summary>
    public ToolStripMenuItem CreateTrayMenu() {
      ToolStripMenuItem root = new ToolStripMenuItem(Tr("Desktop widgets"));
      ToolStripMenuItem show = new ToolStripMenuItem(Tr("Show widgets"));
      show.Click += delegate {
        RequestVisible(!Visible);
        if (Visible && entries.Count == 0)
          OpenSettingsRequested?.Invoke(null);
      };
      ToolStripMenuItem unlock = new ToolStripMenuItem(Tr("Unlock widgets")) { ShortcutKeyDisplayString = HotkeyText };
      unlock.Click += delegate { ClickThrough = !ClickThrough; };
      ToolStripMenuItem add = new ToolStripMenuItem(Tr("Add widget"));
      foreach (WidgetKind kind in (WidgetKind[])Enum.GetValues(typeof(WidgetKind))) {
        WidgetKind chosen = kind;
        add.DropDownItems.Add(new ToolStripMenuItem(WidgetConfig.KindName(kind), null, delegate {
          if (CanAdd)
            Add(chosen);
        }));
      }
      ToolStripMenuItem configure = new ToolStripMenuItem(Tr("Widget settings…"));
      configure.Click += delegate { OpenSettingsRequested?.Invoke(null); };
      root.DropDownItems.AddRange(new ToolStripItem[] { show, unlock, new ToolStripSeparator(), add, configure });
      root.DropDownOpening += delegate {
        show.Checked = visible;
        unlock.Text = clickThrough ? Tr("Unlock widgets") : Tr("Lock widgets (click-through)");
        unlock.Checked = clickThrough;
        unlock.Enabled = visible && entries.Count > 0 || clickThrough;
        add.Enabled = CanAdd;
      };
      return root;
    }

    public void Dispose() {
      computer.HardwareAdded -= OnHardwareAdded;
      computer.HardwareRemoved -= OnHardwareRemoved;
      Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
      if (showDesktopHooked) {
        ShowDesktop.Instance.ShowDesktopChanged -= OnShowDesktopChanged;
        showDesktopHooked = false;
      }
      hotkey?.Dispose();
      hotkey = null;
      foreach (Entry entry in entries) {
        entry.Window?.Dispose();
        entry.Window = null;
        entry.Renderer.Dispose();
      }
    }

    /// <summary>A message-only window that receives the global unlock hotkey.</summary>
    private sealed class HotkeyWindow : NativeWindow, IDisposable {
      private const int WM_HOTKEY = 0x0312;
      private const int Id = 0x4F48; // "OH"
      private readonly Action pressed;

      public HotkeyWindow(Action pressed) {
        this.pressed = pressed;
        CreateHandle(new CreateParams { Caption = "OHM Bench widget hotkey", Parent = (IntPtr)(-3) /* HWND_MESSAGE */ });
        // Ctrl+Alt+Shift+W, without auto-repeat.
        Registered = NativeMethods.RegisterHotKey(Handle, Id, 0x0002 | 0x0001 | 0x0004 | 0x4000, (uint)Keys.W);
      }

      public bool Registered { get; }

      protected override void WndProc(ref Message m) {
        if (m.Msg == WM_HOTKEY && (int)m.WParam == Id) {
          pressed();
          return;
        }
        base.WndProc(ref m);
      }

      public void Dispose() {
        if (Handle != IntPtr.Zero) {
          if (Registered)
            NativeMethods.UnregisterHotKey(Handle, Id);
          DestroyHandle();
        }
      }
    }

    private static class NativeMethods {

      [StructLayout(LayoutKind.Sequential)]
      public struct Rect {
        public int Left, Top, Right, Bottom;
      }

      [StructLayout(LayoutKind.Sequential)]
      public struct MonitorInfo {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
      }

      [DllImport("user32.dll")]
      public static extern IntPtr GetForegroundWindow();

      [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
      public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

      [DllImport("user32.dll")]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

      [DllImport("user32.dll")]
      public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

      [DllImport("user32.dll")]
      public static extern IntPtr MonitorFromPoint(Point pt, uint flags);

      [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

      [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
      public static extern int GetClassName(IntPtr hWnd, [Out] char[] className, int maxCount);

      [DllImport("user32.dll")]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint key);

      [DllImport("user32.dll")]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

      [DllImport("shell32.dll")]
      public static extern int SHQueryUserNotificationState(out int state);

      [DllImport("shcore.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
      public static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
    }
  }
}
