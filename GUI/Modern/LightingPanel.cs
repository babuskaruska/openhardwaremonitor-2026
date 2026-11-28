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
using System.Linq;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Lighting;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The Lighting page.
  ///
  /// Structure, top to bottom: page header; toolbar (master switch "Control
  /// lighting", connection status, Profiles menu); then either the setup card
  /// (no devices found) or two columns: the device list ("All devices" first,
  /// then one card per device with a live LED preview) and the effect editor
  /// for the selected entry. Narrow windows stack the columns.
  ///
  /// Previews are rendered by the same <see cref="EffectRenderer"/> that
  /// drives the hardware, at up to 30 fps, only while the page is on screen
  /// and animations are on. With control off, the previews still play, but
  /// nothing is sent to any device.
  /// </summary>
  public sealed class LightingPanel : UserControl {

    private const string OpenRgbUrl = "https://openrgb.org";
    private const string DynamicLightingSettings = "ms-settings:personalization-lighting";

    private readonly LightingService service;
    private readonly PageHeader header;
    private readonly LightingToolbar toolbar;
    private readonly Panel scroller;
    private readonly LightingSetupCard setup;
    private readonly LightingEditorCard editor;
    private readonly List<LightingDeviceCard> cards = new List<LightingDeviceCard>();
    private readonly Timer animation;
    private Theme theme = Theme.Current;
    private string? selectedId;
    private string signature = "\0";
    private bool refreshQueued;

    public LightingPanel(LightingService service) {
      this.service = service;
      SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

      header = new PageHeader {
        Dock = DockStyle.Top,
        Title = "Lighting",
        Subtitle = "Pick an effect for all devices, or click a device to give it its own. Changes apply instantly."
      };
      toolbar = new LightingToolbar { Dock = DockStyle.Top };
      toolbar.SwitchChanged += (sender, on) => {
        service.ControlEnabled = on;
        RefreshState();
      };
      toolbar.ProfilesClicked += (sender, location) => ShowProfilesMenu(location);

      scroller = new LightingScroller { Dock = DockStyle.Fill, AutoScroll = true };
      scroller.Resize += delegate { LayoutContent(); };

      setup = new LightingSetupCard { Visible = false };
      setup.GetOpenRgbClicked += delegate { ShellLauncher.OpenUrl(OpenRgbUrl); };
      setup.DynamicLightingClicked += delegate { ShellLauncher.OpenWindowsSettings(DynamicLightingSettings); };
      setup.RetryClicked += delegate { service.OpenRgb?.Reconnect(); };

      editor = new LightingEditorCard { Visible = false };
      editor.EffectEdited += OnEffectEdited;
      editor.HeightChanged += delegate { LayoutContent(); };
      editor.FollowAllRequested += delegate {
        LightingDevice? device = SelectedDevice;
        if (device != null)
          service.SetDeviceEffect(device, null);
        BindEditor();
        UpdateCardTexts();
      };
      editor.ApplyToAllRequested += delegate {
        LightingEffect effect = editor.Effect;
        foreach (LightingDevice device in service.Engine.Devices)
          if (service.HasOwnEffect(device))
            service.SetDeviceEffect(device, null);
        service.AllDevicesEffect = effect;
        SelectEntry(null);
      };
      editor.SensorMenuRequested += (sender, location) => ShowSensorMenu(location);

      scroller.Controls.Add(setup);
      scroller.Controls.Add(editor);
      Controls.Add(scroller);
      Controls.Add(toolbar);
      Controls.Add(header);

      animation = new Timer { Interval = 1000 / LightingEngine.FrameRateLimit };
      animation.Tick += delegate { Tick(); };

      service.Changed += OnServiceChanged;
      ApplyTheme();
    }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        ApplyTheme();
      }
    }

    /// <summary>Shows temperatures in °F when true.</summary>
    public Func<bool> Fahrenheit { get; set; } = () => false;

    private void ApplyTheme() {
      BackColor = theme.Background;
      scroller.BackColor = theme.Background;
      header.Theme = theme;
      toolbar.Theme = theme;
      setup.Theme = theme;
      editor.Theme = theme;
      foreach (LightingDeviceCard card in cards)
        card.Theme = theme;
      Invalidate(true);
    }

    private LightingDevice? SelectedDevice {
      get {
        if (selectedId == null)
          return null;
        foreach (LightingDevice device in service.Engine.Devices)
          if (device.Id == selectedId)
            return device;
        return null;
      }
    }

    // ---- state ------------------------------------------------------------------------

    /// <summary>Call after each sensor update, on the UI thread.</summary>
    public void UpdateValues() {
      RefreshState();
      if (!animation.Enabled)
        Tick();
    }

    private void OnServiceChanged(object? sender, EventArgs e) {
      // Raised on backend threads: coalesce into one UI refresh.
      if (refreshQueued || IsDisposed || !IsHandleCreated)
        return;
      refreshQueued = true;
      try {
        BeginInvoke((Action)delegate {
          refreshQueued = false;
          RefreshState();
        });
      } catch (InvalidOperationException) {
        refreshQueued = false;
      }
    }

    /// <summary>Re-reads devices, backend status and the switch.</summary>
    public void RefreshState() {
      if (IsDisposed)
        return;
      IReadOnlyList<LightingDevice> devices = service.Engine.Devices;
      string current = string.Join("|", devices.Select(d => d.Id + "#" + d.LedCount.ToString(CultureInfo.InvariantCulture)));
      if (current != signature) {
        signature = current;
        RebuildCards(devices);
      }

      bool enabled = service.ControlEnabled;
      header.Note = enabled ? null
        : "Lighting control is off: previews only, nothing is sent to your devices.";
      (LightingBackendState state, string status) = DescribeBackends(devices.Count);
      // Without devices the setup card shows the status next to the steps.
      toolbar.Sync(enabled, state, devices.Count > 0 ? status : "", devices.Count > 0);
      if (setup.Status != status) {
        setup.Status = status;
        if (setup.Visible)
          LayoutContent();
      }
      UpdateCardTexts();
      // Effects can change outside the editor (a profile from the tray, the
      // settings page); show what is really in use.
      LightingDevice? selected = SelectedDevice;
      LightingEffect inUse = selected != null ? service.GetEffect(selected) : service.AllDevicesEffect;
      if (editor.Visible && !inUse.Equals(editor.Effect))
        BindEditor();
      UpdateAnimation();
    }

    private (LightingBackendState, string) DescribeBackends(int deviceCount) {
      if (service.OpenRgb != null && !service.OpenRgb.Enabled)
        return (LightingBackendState.Stopped, "OpenRGB is turned off in Settings › Lighting.");
      LightingBackendState best = LightingBackendState.Stopped;
      string? message = null;
      foreach (ILightingBackend backend in service.Engine.Backends) {
        if (backend.State == LightingBackendState.Connected || message == null) {
          best = backend.State;
          message = backend.StatusMessage;
        }
      }
      if (deviceCount > 0 && best != LightingBackendState.Connected)
        best = LightingBackendState.Connected;
      return (best, message ?? "");
    }

    private void RebuildCards(IReadOnlyList<LightingDevice> devices) {
      scroller.SuspendLayout();
      foreach (LightingDeviceCard card in cards) {
        scroller.Controls.Remove(card);
        card.Dispose();
      }
      cards.Clear();
      if (devices.Count > 0) {
        AddCard(null);
        foreach (LightingDevice device in devices)
          AddCard(device);
      }
      if (selectedId != null && !devices.Any(d => d.Id == selectedId))
        selectedId = null;
      foreach (LightingDeviceCard card in cards)
        card.Selected = (card.Device?.Id) == selectedId;
      setup.Visible = devices.Count == 0;
      editor.Visible = devices.Count > 0;
      scroller.ResumeLayout(false);
      BindEditor();
      LayoutContent();
    }

    private void AddCard(LightingDevice? device) {
      LightingDeviceCard card = new LightingDeviceCard(device) { Theme = theme };
      card.Click += delegate { SelectEntry(card.Device?.Id); };
      cards.Add(card);
      scroller.Controls.Add(card);
    }

    private void SelectEntry(string? deviceId) {
      selectedId = deviceId;
      foreach (LightingDeviceCard card in cards)
        card.Selected = (card.Device?.Id) == deviceId;
      BindEditor();
      UpdateCardTexts();
      LayoutContent();
    }

    private void UpdateCardTexts() {
      IReadOnlyList<LightingDevice> devices = service.Engine.Devices;
      foreach (LightingDeviceCard card in cards) {
        if (card.Device == null) {
          int leds = devices.Sum(d => d.LedCount);
          card.SetText(Count(devices.Count, "device", "devices") + "  ·  " + Count(leds, "LED", "LEDs"),
            EffectName(service.AllDevicesEffect.Kind));
        } else {
          LightingDevice d = card.Device;
          string vendor = d.Vendor.Length > 0 ? "  ·  " + d.Vendor : "";
          card.SetText(KindName(d.Kind) + vendor + "  ·  " + Count(d.LedCount, "LED", "LEDs"),
            service.HasOwnEffect(d) ? "Own: " + EffectName(service.GetEffect(d).Kind) : "All devices");
        }
      }
    }

    private void BindEditor() {
      LightingDevice? device = SelectedDevice;
      bool fahrenheit = Fahrenheit();
      editor.FormatTemperature = value => fahrenheit
        ? (value * 1.8f + 32).ToString("0", CultureInfo.CurrentCulture) + " °F"
        : value.ToString("0", CultureInfo.CurrentCulture) + " °C";
      LightingEffect effect = device != null ? service.GetEffect(device) : service.AllDevicesEffect;
      string sensorText = effect.UsesSensor
        ? service.DescribeSensor(effect.SensorId, effect.Kind == LightingEffectKind.Load) : "";
      if (device == null) {
        editor.Bind("All devices", "The effect of every device that has no effect of its own.",
          effect, false, false, sensorText);
      } else {
        bool own = service.HasOwnEffect(device);
        editor.Bind(device.Name, own ? "This device has its own effect."
          : "Follows all devices. Changing the effect here gives it its own.",
          effect, true, own, sensorText);
      }
    }

    private void OnEffectEdited(object? sender, LightingEffect effect) {
      LightingDevice? device = SelectedDevice;
      bool sensorChanged = false;
      if (device == null) {
        sensorChanged = effect.UsesSensor && !service.AllDevicesEffect.UsesSensor;
        service.AllDevicesEffect = effect;
      } else {
        bool hadOwn = service.HasOwnEffect(device);
        sensorChanged = effect.UsesSensor && !service.GetEffect(device).UsesSensor;
        service.SetDeviceEffect(device, effect);
        if (!hadOwn) {
          // The subtitle and the "Follow all devices" button change.
          BindEditor();
        }
      }
      if (sensorChanged)
        BindEditor();
      UpdateCardTexts();
      UpdateAnimation();
      if (!animation.Enabled)
        Tick();
    }

    // ---- menus ------------------------------------------------------------------------

    private void ShowSensorMenu(Point location) {
      LightingEffect effect = editor.Effect;
      bool load = effect.Kind == LightingEffectKind.Load;
      bool fahrenheit = Fahrenheit();
      ContextMenuStrip menu = new ContextMenuStrip();
      ToolStripMenuItem automatic = new ToolStripMenuItem(service.DescribeSensor(null, load)) {
        Checked = effect.SensorId == null
      };
      automatic.Click += delegate { editor.Apply(effect.WithSensor(null)); };
      menu.Items.Add(automatic);
      string? hardware = null;
      foreach (LightingSensorChoice choice in service.GetSensorChoices(load)) {
        if (choice.Hardware != hardware) {
          hardware = choice.Hardware;
          menu.Items.Add(new ToolStripSeparator());
          menu.Items.Add(new ToolStripMenuItem(hardware) { Enabled = false });
        }
        string id = choice.Id;
        ToolStripMenuItem item = new ToolStripMenuItem(choice.Name + "    " +
          LightingService.FormatValue(choice.Value, load, fahrenheit)) {
          Checked = effect.SensorId == id
        };
        item.Click += delegate { editor.Apply(editor.Effect.WithSensor(id)); BindEditor(); };
        menu.Items.Add(item);
      }
      menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
      menu.Show(location);
    }

    private void ShowProfilesMenu(Point location) {
      ContextMenuStrip menu = new ContextMenuStrip();
      IReadOnlyList<LightingProfile> profiles = service.Profiles;
      string? active = service.ActiveProfile;
      foreach (LightingProfile profile in profiles) {
        LightingProfile p = profile;
        ToolStripMenuItem item = new ToolStripMenuItem(p.Name) { Checked = p.Name == active };
        item.Click += delegate {
          service.ApplyProfile(p);
          BindEditor();
          UpdateCardTexts();
          UpdateAnimation();
        };
        menu.Items.Add(item);
      }
      if (profiles.Count == 0)
        menu.Items.Add(new ToolStripMenuItem("No saved profiles yet") { Enabled = false });
      menu.Items.Add(new ToolStripSeparator());
      ToolStripMenuItem save = new ToolStripMenuItem("Save current effects as a profile…") {
        Enabled = profiles.Count < LightingSettings.MaxProfiles || active != null
      };
      save.Click += delegate { SaveProfile(); };
      menu.Items.Add(save);
      if (profiles.Count > 0) {
        ToolStripMenuItem delete = new ToolStripMenuItem("Delete profile");
        foreach (LightingProfile profile in profiles) {
          string name = profile.Name;
          ToolStripMenuItem item = new ToolStripMenuItem(name);
          item.Click += delegate { service.DeleteProfile(name); };
          delete.DropDownItems.Add(item);
        }
        menu.Items.Add(delete);
      }
      menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
      menu.Show(location);
    }

    private void SaveProfile() {
      using (LightingInputDialog dialog = new LightingInputDialog(theme, "Save lighting profile",
        "Saves the effect of all devices and every device's own effect.",
        new[] { ("Name", service.ActiveProfile ?? "My lighting") }, "Save",
        values => values[0].Length == 0 ? "Enter a name." : null)) {
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK)
          service.SaveProfile(dialog.Values[0]);
      }
    }

    // ---- animation and layout -------------------------------------------------------------

    protected override void OnVisibleChanged(EventArgs e) {
      base.OnVisibleChanged(e);
      service.PreviewActive = Visible;
      if (Visible)
        RefreshState();
      UpdateAnimation();
    }

    private void UpdateAnimation() {
      bool run = Visible && Animator.Enabled && Animator.IsOnScreen(this);
      if (animation.Enabled != run)
        animation.Enabled = run;
    }

    private void Tick() {
      if (!Visible || IsDisposed) {
        animation.Enabled = false;
        return;
      }
      if (animation.Enabled && (!Animator.Enabled || !Animator.IsOnScreen(this))) {
        animation.Enabled = false;
        return;
      }
      double time = service.Engine.Time;
      LightingSensorSnapshot sensors = service.Engine.Sensors;
      foreach (LightingDeviceCard card in cards) {
        LightingEffect effect = card.Device != null ? service.GetEffect(card.Device) : service.AllDevicesEffect;
        card.Tick(effect, time, sensors);
      }
      if (editor.Visible)
        editor.Tick(time);
      if (setup.Visible)
        setup.Tick(time);
    }

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    internal void LayoutContent() {
      if (IsDisposed)
        return;
      int margin = S(24), gap = S(16);
      int width = Math.Max(S(320), scroller.ClientSize.Width - 2 * margin);
      Point scroll = scroller.AutoScrollPosition;
      scroller.SuspendLayout();
      if (cards.Count == 0) {
        int w = Math.Min(width, S(860));
        setup.Bounds = new Rectangle(margin + scroll.X, S(4) + scroll.Y, w, setup.MeasureHeight(w));
      } else {
        // Wide: the list on the left, the editor beside it. Narrow: one
        // column with the editor opened right under the selected entry, so
        // a click never sends the user scrolling for it.
        bool twoColumns = width >= S(760);
        int listWidth = twoColumns ? Math.Clamp((int)(width * 0.42), S(300), S(460)) : width;
        int editorWidth = twoColumns ? Math.Min(width - listWidth - gap, S(660)) : width;
        int editorHeight = editor.MeasureHeight(editorWidth);
        int editorX = margin, editorY = S(4);
        int y = S(4);
        foreach (LightingDeviceCard card in cards) {
          int h = card.MeasureHeight();
          Rectangle bounds = new Rectangle(margin + scroll.X, y + scroll.Y, listWidth, h);
          if (card.Bounds != bounds)
            card.Bounds = bounds;
          y += h + S(12);
          if (!twoColumns && card.Selected) {
            editorY = y;
            y += editorHeight + S(12);
          }
        }
        if (twoColumns)
          editorX = margin + listWidth + gap;
        Rectangle editorBounds = new Rectangle(editorX + scroll.X, editorY + scroll.Y, editorWidth, editorHeight);
        if (editor.Bounds != editorBounds)
          editor.Bounds = editorBounds;
      }
      scroller.AutoScrollMargin = new Size(0, margin);
      scroller.ResumeLayout(true);
    }

    // ---- text -------------------------------------------------------------------------

    private static string Count(int n, string one, string many) {
      return n.ToString(CultureInfo.CurrentCulture) + " " + (n == 1 ? one : many);
    }

    internal static string EffectName(LightingEffectKind kind) {
      switch (kind) {
        case LightingEffectKind.Static: return "Static";
        case LightingEffectKind.Breathing: return "Breathing";
        case LightingEffectKind.ColorCycle: return "Colour cycle";
        case LightingEffectKind.RainbowWave: return "Rainbow";
        case LightingEffectKind.Temperature: return "Temperature";
        case LightingEffectKind.Load: return "Load";
        default: return "Off";
      }
    }

    internal static string KindName(LightingDeviceKind kind) {
      switch (kind) {
        case LightingDeviceKind.Motherboard: return "Motherboard";
        case LightingDeviceKind.Memory: return "Memory";
        case LightingDeviceKind.GraphicsCard: return "Graphics card";
        case LightingDeviceKind.Cooler: return "Cooler";
        case LightingDeviceKind.LedStrip: return "LED strip";
        case LightingDeviceKind.Keyboard: return "Keyboard";
        case LightingDeviceKind.Mouse: return "Mouse";
        case LightingDeviceKind.Mousepad: return "Mouse pad";
        case LightingDeviceKind.Headset: return "Headset";
        case LightingDeviceKind.HeadsetStand: return "Headset stand";
        case LightingDeviceKind.Gamepad: return "Gamepad";
        case LightingDeviceKind.Light: return "Light";
        case LightingDeviceKind.Speaker: return "Speaker";
        case LightingDeviceKind.Storage: return "Storage";
        case LightingDeviceKind.Case: return "Case";
        case LightingDeviceKind.Microphone: return "Microphone";
        case LightingDeviceKind.Accessory: return "Accessory";
        case LightingDeviceKind.Keypad: return "Keypad";
        case LightingDeviceKind.Virtual: return "Virtual device";
        default: return "Device";
      }
    }

    /// <summary>
    /// Keeps the scroll position when a child takes focus; the default jumps
    /// to show the focused control, which threw the page around on clicks.
    /// </summary>
    private sealed class LightingScroller : Panel {
      public LightingScroller() {
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
      }

      protected override Point ScrollToControl(Control activeControl) {
        return DisplayRectangle.Location;
      }
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        service.Changed -= OnServiceChanged;
        animation.Dispose();
      }
      base.Dispose(disposing);
    }
  }
}
