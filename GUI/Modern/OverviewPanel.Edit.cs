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
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The customizable rack: module order, visibility and width from a
  /// layout (OverviewLayout.cs) remembered per window width, the Edit layout
  /// mode with drag and drop, the favourite sensors module and modules other
  /// features add (Game lab). Nothing here runs per update except a cheap
  /// presence check of added modules; editing costs only while it happens.
  /// </summary>
  partial class OverviewPanel {

    private const int MaximumFavorites = 8;

    private OverviewLayoutStore layoutStore = MemoryStore();
    private LayoutSpec currentSpec = LayoutSpec.Default();
    private WidthClass layoutWidth = WidthClass.Wide;
    private bool layoutWidthKnown;
    private bool editing;
    private OverviewEditBar editBar = null!;
    private readonly List<string> presentKeys = new List<string>();
    private readonly List<ISensor> favoriteSensors = new List<ISensor>();
    private readonly List<ExternalModule> externalModules = new List<ExternalModule>();

    // Dragging: the module in hand, where it was grabbed and where it would land.
    private CardSlot? dragSlot;
    private Point dragStart, dragGrab;
    private bool dragging;
    private int dropIndex = -1;
    private Rectangle placeholderTarget, placeholderFrom, placeholderShown;
    private double placeholderStart = double.NaN;
    private readonly List<Rectangle> otherTargets = new List<Rectangle>();
    // A press on a module's button acts on release over the same button.
    private CardSlot? pressedSlot;
    private int pressedButton; // 1 visibility, 2 width, 3 choose readings

    private sealed class ExternalModule {
      public ExternalModule(string key, Func<bool> available, Func<CardModel> build, Action? open) {
        Key = key;
        Available = available;
        Build = build;
        Open = open;
      }

      public string Key { get; }
      public Func<bool> Available { get; }
      public Func<CardModel> Build { get; }
      public Action? Open { get; }
      public bool Present { get; set; }
    }

    private static OverviewLayoutStore MemoryStore() {
      Dictionary<string, string> values = new Dictionary<string, string>();
      return new OverviewLayoutStore(key => values.TryGetValue(key, out string? v) ? v : null,
        (key, value) => {
          if (value == null)
            values.Remove(key);
          else
            values[key] = value;
        });
    }

    private void InitializeEditing() {
      editBar = new OverviewEditBar { Dock = DockStyle.Top };
      editBar.DoneClicked += delegate { EndEditLayout(); };
      editBar.ResetClicked += delegate { ResetLayout(); };
      editBar.ProfileClicked += delegate(object? sender, Point at) { ShowProfileMenu(at); };
      editBar.RestartClicked += delegate { RestartRequested?.Invoke(this, EventArgs.Empty); };
      host.MouseDown += OnHostMouseDown;
      host.MouseMove += OnHostMouseMove;
      host.MouseUp += OnHostMouseUp;
      host.MouseCaptureChanged += delegate { if (!host.Capture) CancelDrag(); };
      host.Paint += OnHostPaint;
    }

    // ---- public surface -------------------------------------------------------------

    /// <summary>Where the layout is kept; MainForm passes the settings file.</summary>
    public OverviewLayoutStore LayoutStore {
      get { return layoutStore; }
      set {
        layoutStore = value;
        // Applied at the next update, under the hardware lock like every rebuild.
        rebuildPending = true;
      }
    }

    /// <summary>The profile was applied; the owner stores its theme part for the next start.</summary>
    public event EventHandler<DisplayProfile>? ProfileApplied;

    /// <summary>The edit strip's restart button was clicked.</summary>
    public event EventHandler? RestartRequested;

    /// <summary>True while a chosen theme waits for a restart; shows the restart button while editing.</summary>
    public Func<bool>? RestartPending { get; set; }

    public bool EditingLayout {
      get { return editing; }
    }

    /// <summary>
    /// Adds a module another feature provides, such as Game lab. It appears
    /// while <paramref name="available"/> is true (checked after each update,
    /// so it must be cheap) and takes its place from the layout by
    /// <paramref name="key"/> (<see cref="ModuleKeys"/>).
    /// </summary>
    public void AddModule(string key, Func<bool> available, Func<CardModel> build, Action? open = null) {
      if (!ModuleKeys.IsValid(key) || key == ModuleKeys.Favorites ||
        Array.IndexOf(ModuleKeys.DefaultOrder, key) >= 0 && key != ModuleKeys.GameLab)
        throw new ArgumentException("A module key of its own, such as \"gamelab\".", nameof(key));
      externalModules.RemoveAll(m => m.Key == key);
      externalModules.Add(new ExternalModule(key, available, build, open));
      rebuildPending = true;
    }

    public void BeginEditLayout() {
      if (editing)
        return;
      editing = true;
      editBar.Theme = theme;
      editBar.UpdateHeight();
      editBar.Visible = true;
      UpdateEditBar();
      foreach (CardSlot slot in slots)
        AttachEditing(slot);
      UpdateCardVisibility();
      foreach (CardSlot slot in slots)
        if (slot.Hidden)
          Refresh(slot);
      LayoutCards(true);
      host.Focus();
    }

    public void EndEditLayout() {
      if (!editing)
        return;
      CancelDrag();
      editing = false;
      editBar.Visible = false;
      DisposeEditFonts();
      foreach (CardSlot slot in slots) {
        slot.Card.Overlay = null;
        slot.Card.Enabled = true;
        slot.Card.Invalidate();
      }
      UpdateCardVisibility();
      LayoutCards(true);
    }

    /// <summary>Applies a profile's layout to every window width, animated, and reports its theme.</summary>
    public void ApplyProfile(DisplayProfile profile) {
      layoutStore.Apply(profile);
      ApplyLayout();
      LayoutCards(true);
      UpdateEditBar();
      ProfileApplied?.Invoke(this, profile);
      UpdateEditBar();
    }

    /// <summary>
    /// Re-reads the favourite sensors from the store, after the chooser or
    /// another page changed them. Sensors are looked up at the next update,
    /// while the sensor thread waits.
    /// </summary>
    public void ReloadFavorites() {
      favoritesPending = true;
    }

    private bool favoritesPending;

    /// <summary>Called from UpdateValues: applies a changed choice of favourites.</summary>
    private void ApplyPendingFavorites() {
      if (!favoritesPending)
        return;
      favoritesPending = false;
      RefreshFavorites();
    }

    // ---- keys and layout ---------------------------------------------------------------

    private static string KindFor(IHardware? hardware) {
      if (hardware == null)
        return ModuleKeys.Device;
      switch (hardware.HardwareType) {
        case HardwareType.CPU: return ModuleKeys.Cpu;
        case HardwareType.GpuNvidia:
        case HardwareType.GpuAti:
        case HardwareType.GpuIntel: return ModuleKeys.Gpu;
        case HardwareType.RAM: return ModuleKeys.Memory;
        case HardwareType.Mainboard: return ModuleKeys.Board;
        case HardwareType.HDD: return ModuleKeys.Storage;
        case HardwareType.Network: return ModuleKeys.Network;
        case HardwareType.Battery: return ModuleKeys.Battery;
        case HardwareType.Cooler: return ModuleKeys.Cooler;
        case HardwareType.Psu: return ModuleKeys.Psu;
        default: return ModuleKeys.Device;
      }
    }

    /// <summary>The next free key of a kind: "gpu", then "gpu#2".</summary>
    private string NextKey(string kind) {
      int count = 0;
      foreach (CardSlot slot in slots)
        if (ModuleKeys.KindOf(slot.Key) == kind)
          count++;
      return ModuleKeys.For(kind, count);
    }

    private static int DefaultRank(string key) {
      int rank = Array.IndexOf(ModuleKeys.DefaultOrder, ModuleKeys.KindOf(key));
      return rank < 0 ? ModuleKeys.DefaultOrder.Length : rank;
    }

    /// <summary>After the hardware modules: the favourites module and modules other features add.</summary>
    private void AddLayoutModules() {
      // The modules are new; a drag in progress has nothing left to hold.
      dragSlot = null;
      pressedSlot = null;
      dragging = false;
      dropIndex = -1;
      placeholderShown = Rectangle.Empty;
      favoritesPending = false;
      RefreshFavorites();
      Add(null, BuildFavorites, () => favoriteSensors.Select(s => s.Hardware).Distinct(), false,
        ModuleKeys.Favorites);
      foreach (ExternalModule module in externalModules) {
        bool present;
        try {
          present = module.Available();
        } catch (Exception) {
          present = false;
        }
        module.Present = present;
        if (!present)
          continue;
        Add(null, module.Build, Array.Empty<IHardware>, false, module.Key);
        slots[slots.Count - 1].Open = module.Open;
      }
    }

    /// <summary>True when a module another feature adds came or went; the rack is rebuilt then.</summary>
    private bool ExternalPresenceChanged() {
      foreach (ExternalModule module in externalModules) {
        bool present;
        try {
          present = module.Available();
        } catch (Exception) {
          present = false;
        }
        if (present != module.Present)
          return true;
      }
      return false;
    }

    /// <summary>
    /// Orders the modules by the layout of the current window width and sets
    /// their visibility, width, figures and folding. Runs after a rebuild, a
    /// change of width class and an edit, never per update.
    /// </summary>
    private void ApplyLayout() {
      currentSpec = layoutStore.Resolve(layoutWidth);
      if (slots.Count == 0)
        return;
      List<CardSlot> byDefault = slots.Select((slot, index) => (slot, index))
        .OrderBy(p => DefaultRank(p.slot.Key)).ThenBy(p => p.index).Select(p => p.slot).ToList();
      presentKeys.Clear();
      foreach (CardSlot slot in byDefault)
        presentKeys.Add(slot.Key);
      List<LayoutEntry> arranged = currentSpec.Arrange(presentKeys);
      Dictionary<string, CardSlot> byKey = slots.ToDictionary(s => s.Key, StringComparer.Ordinal);
      slots.Clear();
      foreach (LayoutEntry entry in arranged) {
        CardSlot slot = byKey[entry.Key];
        slot.Hidden = entry.Hidden;
        slot.Wide = entry.Wide;
        slot.Card.TabIndex = slots.Count;
        slot.Card.LargeFigures = currentSpec.LargeFigures;
        slots.Add(slot);
      }
      UpdateCardVisibility();
      ApplyCompactPolicy();
    }

    private void UpdateCardVisibility() {
      foreach (CardSlot slot in slots) {
        bool shown = !slot.Hidden || editing;
        if (slot.Card.Visible != shown)
          slot.Card.Visible = shown;
      }
    }

    /// <summary>Shown in the rack now: visible modules, and while editing the hidden ones too.</summary>
    private bool Laid(CardSlot slot) {
      return !slot.Hidden || editing;
    }

    private int LaidCount {
      get {
        int count = 0;
        foreach (CardSlot slot in slots)
          if (Laid(slot))
            count++;
        return count;
      }
    }

    /// <summary>Notes the window width class; a new class brings its own layout.</summary>
    private void NoteWidthClass(int columnsThatFit) {
      WidthClass width = LayoutSpec.ClassFor(columnsThatFit);
      if (layoutWidthKnown && width == layoutWidth)
        return;
      layoutWidthKnown = true;
      layoutWidth = width;
      ApplyLayout();
      UpdateEditBar();
    }

    /// <summary>Keeps the current order, visibility and widths as this width's layout.</summary>
    private void SaveLayout() {
      List<LayoutEntry> order = new List<LayoutEntry>(slots.Count);
      foreach (CardSlot slot in slots)
        order.Add(new LayoutEntry(slot.Key, slot.Hidden, slot.Wide));
      currentSpec = currentSpec.Reordered(order);
      layoutStore.Save(layoutWidth, currentSpec);
      UpdateEditBar();
    }

    private void ResetLayout() {
      layoutStore.Reset(layoutWidth);
      ApplyLayout();
      if (editing)
        foreach (CardSlot slot in slots)
          slot.Card.Invalidate();
      LayoutCards(true);
      UpdateEditBar();
    }

    private static string LayoutMessage(WidthClass width) {
      switch (width) {
        case WidthClass.Narrow: return Tr("Layout for narrow windows. Drag a module to move it; its buttons hide it or make it wide.");
        case WidthClass.Medium: return Tr("Layout for medium windows. Drag a module to move it; its buttons hide it or make it wide.");
        default: return Tr("Layout for wide windows. Drag a module to move it; its buttons hide it or make it wide.");
      }
    }

    private void UpdateEditBar() {
      if (!editing)
        return;
      DisplayProfile? profile = DisplayProfiles.Find(layoutStore.ProfileId);
      editBar.ProfileText = (profile?.Name ?? Tr("Custom")) + "  ▾";
      editBar.Message = LayoutMessage(layoutWidth);
      editBar.RestartPending = RestartPending?.Invoke() ?? false;
    }

    private void ShowProfileMenu(Point screen) {
      ContextMenuStrip menu = new ContextMenuStrip();
      string current = layoutStore.ProfileId;
      foreach (DisplayProfile profile in DisplayProfiles.All) {
        DisplayProfile chosen = profile;
        ToolStripMenuItem item = new ToolStripMenuItem(profile.Name, null, delegate { ApplyProfile(chosen); }) {
          Checked = profile.Id == current,
          ToolTipText = profile.Description
        };
        menu.Items.Add(item);
      }
      menu.Items.Add(new ToolStripSeparator());
      menu.Items.Add(new ToolStripMenuItem(Tr("Choose favorite sensors…"), null,
        delegate { ShowFavoritesMenu(screen); }));
      menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
      menu.Show(screen);
    }

    // ---- editing a module ---------------------------------------------------------------

    private void AttachEditing(CardSlot slot) {
      CardSlot target = slot;
      slot.Card.Overlay = g => DrawEditOverlay(g, target);
      // Disabled modules pass the pointer to the rack, which drives the drag.
      slot.Card.Enabled = false;
      slot.Card.Invalidate();
    }

    private Rectangle VisibilityButton(SensorCard card) {
      int size = S(28), pad = S(8);
      return new Rectangle(card.Width - pad - size, pad, size, size);
    }

    private Rectangle WidthButton(SensorCard card) {
      Rectangle visibility = VisibilityButton(card);
      return new Rectangle(visibility.Left - S(6) - visibility.Width, visibility.Top,
        visibility.Width, visibility.Height);
    }

    private static string ChooseText => Tr("Choose readings…");

    /// <summary>On the favourites module, left of the other buttons.</summary>
    private Rectangle ChooseButton(SensorCard card) {
      EnsureEditFonts();
      Rectangle left = CanWiden ? WidthButton(card) : VisibilityButton(card);
      int width = TextRenderer.MeasureText(ChooseText, editButtonFont!, Size.Empty, TextFormatFlags.NoPadding).Width + S(20);
      return new Rectangle(left.Left - S(6) - width, left.Top, width, left.Height);
    }

    private Font? editCaptionFont, editButtonFont;
    private int editFontDpi;

    private void EnsureEditFonts() {
      if (editCaptionFont != null && editFontDpi == DeviceDpi)
        return;
      DisposeEditFonts();
      editFontDpi = DeviceDpi;
      editCaptionFont = Theme.CaptionFont(DeviceDpi, 8f);
      editButtonFont = Theme.CreateFont(Theme.SemiboldFamily, 9f, FontStyle.Regular, DeviceDpi);
    }

    private void DisposeEditFonts() {
      editCaptionFont?.Dispose();
      editButtonFont?.Dispose();
      editCaptionFont = editButtonFont = null;
    }

    /// <summary>Wide needs two columns; with one, the width button is not offered.</summary>
    private bool CanWiden {
      get { return lastColumns >= 2; }
    }

    private int ButtonAt(CardSlot slot, Point local) {
      if (VisibilityButton(slot.Card).Contains(local))
        return 1;
      if (CanWiden && WidthButton(slot.Card).Contains(local))
        return 2;
      if (slot.Key == ModuleKeys.Favorites && !slot.Hidden && ChooseButton(slot.Card).Contains(local))
        return 3;
      return 0;
    }

    private void DrawEditOverlay(Graphics g, CardSlot slot) {
      EnsureEditFonts();
      SensorCard card = slot.Card;
      SmoothingMode smoothing = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      float line = Math.Max(1f, S(1));
      bool lifted = dragging && slot == dragSlot;
      if (slot.Hidden)
        g.FillRectangle(PaintCache.Brush(Color.FromArgb(170, theme.Background)), card.ClientRectangle);
      // A firmer frame and a grip say the module can be picked up; the one in
      // hand is framed in ink.
      RectangleF frame = new RectangleF(0.5f, 0.5f, card.Width - 1f, card.Height - 1f);
      using (GraphicsPath path = Theme.RoundedRect(frame, S(Theme.RadiusModule))) {
        if (lifted) {
          g.DrawPath(PaintCache.Pen(theme.Text, Math.Max(1f, S(1.5f))), path);
        } else {
          using (Pen dashed = new Pen(theme.BorderStrong, Math.Max(1f, S(1.25f))) { DashPattern = new[] { 4f, 3f } })
            g.DrawPath(dashed, path);
        }
      }

      // The buttons sit on a strip of the module's surface over its Details toggle.
      Rectangle visibility = VisibilityButton(card);
      int left = CanWiden ? WidthButton(card).Left : visibility.Left;
      bool choose = slot.Key == ModuleKeys.Favorites && !slot.Hidden;
      if (choose)
        left = ChooseButton(card).Left;
      string? hiddenText = slot.Hidden ? Theme.Caption(Tr("Hidden")) : null;
      Size hiddenSize = hiddenText == null ? Size.Empty
        : TextRenderer.MeasureText(hiddenText, editCaptionFont!, Size.Empty, TextFormatFlags.NoPadding);
      if (hiddenText != null)
        left -= hiddenSize.Width + S(12) + S(8);
      g.FillRectangle(PaintCache.Brush(slot.Hidden ? Theme.Blend(theme.Surface, theme.Background, 0.66f) : theme.Surface),
        left - S(6), S(3), visibility.Right + S(4) - (left - S(6)), visibility.Height + S(10));
      // The grip, centred, unless the buttons reach the middle of a narrow module.
      float gx = card.Width / 2f - S(9), gy = S(6);
      if (gx + S(20) < left - S(6))
        for (int row = 0; row < 2; row++)
          for (int column = 0; column < 4; column++)
            g.FillEllipse(PaintCache.Brush(theme.TextTertiary), gx + column * S(5), gy + row * S(4), S(2), S(2));
      if (hiddenText != null) {
        Rectangle chip = new Rectangle(left, visibility.Top + (visibility.Height - hiddenSize.Height - S(6)) / 2,
          hiddenSize.Width + S(12), hiddenSize.Height + S(6));
        using (GraphicsPath path = Theme.RoundedRect(chip, S(Theme.RadiusSmall))) {
          g.FillPath(PaintCache.Brush(theme.Surface), path);
          g.DrawPath(PaintCache.Pen(theme.BorderStrong, line), path);
        }
        TextRenderer.DrawText(g, hiddenText, editCaptionFont!, new Point(chip.X + S(6), chip.Y + S(3)),
          theme.TextSecondary, TextFormatFlags.NoPadding);
      }

      DrawIconButton(g, visibility, false, pressedSlot == slot && pressedButton == 1,
        (gr, r, ink) => DrawEye(gr, r, ink, slot.Hidden));
      if (CanWiden)
        DrawIconButton(g, WidthButton(card), slot.Wide, pressedSlot == slot && pressedButton == 2, DrawWidth);
      if (choose) {
        Rectangle button = ChooseButton(card);
        if (pressedSlot == slot && pressedButton == 3)
          button.Inflate(-S(1), -S(1));
        using (GraphicsPath path = Theme.RoundedRect(button, S(Theme.RadiusControl)))
          g.FillPath(PaintCache.Brush(theme.Accent), path);
        TextRenderer.DrawText(g, ChooseText, editButtonFont!, button, theme.OnAccent,
          TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
          TextFormatFlags.SingleLine);
      }
      g.SmoothingMode = smoothing;
    }

    private void DrawIconButton(Graphics g, Rectangle bounds, bool on, bool pressed,
      Action<Graphics, Rectangle, Color> icon) {
      Rectangle r = pressed ? Rectangle.Inflate(bounds, -S(1), -S(1)) : bounds;
      using (GraphicsPath path = Theme.RoundedRect(r, S(Theme.RadiusControl))) {
        g.FillPath(PaintCache.Brush(on ? theme.Accent : theme.Surface), path);
        g.DrawPath(PaintCache.Pen(on ? theme.Accent : theme.BorderStrong, Math.Max(1f, S(1))), path);
      }
      icon(g, r, on ? theme.OnAccent : theme.Text);
    }

    private void DrawEye(Graphics g, Rectangle r, Color ink, bool hidden) {
      Pen pen = PaintCache.Pen(ink, Math.Max(1f, S(1.5f)));
      float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
      float w = S(13), h = S(8);
      using (GraphicsPath eye = new GraphicsPath()) {
        eye.AddBezier(cx - w / 2, cy, cx - w / 4, cy - h / 1.2f, cx + w / 4, cy - h / 1.2f, cx + w / 2, cy);
        eye.AddBezier(cx + w / 2, cy, cx + w / 4, cy + h / 1.2f, cx - w / 4, cy + h / 1.2f, cx - w / 2, cy);
        g.DrawPath(pen, eye);
      }
      float dot = S(4);
      g.FillEllipse(PaintCache.Brush(ink), cx - dot / 2, cy - dot / 2, dot, dot);
      if (hidden)
        g.DrawLine(pen, cx - w / 2, cy + h / 1.4f, cx + w / 2, cy - h / 1.4f);
    }

    /// <summary>A double arrow: the module spans two columns.</summary>
    private void DrawWidth(Graphics g, Rectangle r, Color ink) {
      Pen pen = PaintCache.Pen(ink, Math.Max(1f, S(1.5f)));
      float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
      float w = S(14), arrow = S(3);
      g.DrawLine(pen, cx - w / 2, cy, cx + w / 2, cy);
      g.DrawLine(pen, cx - w / 2, cy, cx - w / 2 + arrow, cy - arrow);
      g.DrawLine(pen, cx - w / 2, cy, cx - w / 2 + arrow, cy + arrow);
      g.DrawLine(pen, cx + w / 2, cy, cx + w / 2 - arrow, cy - arrow);
      g.DrawLine(pen, cx + w / 2, cy, cx + w / 2 - arrow, cy + arrow);
    }

    private void ToggleHidden(CardSlot slot) {
      slot.Hidden = !slot.Hidden;
      if (!slot.Hidden)
        Refresh(slot);
      SaveLayout();
      UpdateCardVisibility();
      ApplyCompactPolicy();
      slot.Card.Invalidate();
      LayoutCards(true);
    }

    private void ToggleWide(CardSlot slot) {
      slot.Wide = !slot.Wide;
      SaveLayout();
      slot.Card.Invalidate();
      LayoutCards(true);
    }

    private void MoveSlot(CardSlot slot, int to) {
      int from = slots.IndexOf(slot);
      if (from < 0)
        return;
      LayoutSpec.Move(slots, from, to);
      for (int i = 0; i < slots.Count; i++)
        slots[i].Card.TabIndex = i;
      SaveLayout();
      LayoutCards(true);
    }

    private CardSlot? SlotAt(Point hostPoint) {
      // Topmost first: a dragged module is in front of the others.
      foreach (Control control in host.Controls)
        if (control is SensorCard card && card.Visible && card.Bounds.Contains(hostPoint))
          foreach (CardSlot slot in slots)
            if (slot.Card == card)
              return slot;
      return null;
    }

    // ---- pointer -----------------------------------------------------------------

    private void OnHostMouseDown(object? sender, MouseEventArgs e) {
      if (!editing)
        return;
      CardSlot? slot = SlotAt(e.Location);
      if (slot == null)
        return;
      Point local = new Point(e.X - slot.Card.Left, e.Y - slot.Card.Top);
      if (e.Button == MouseButtons.Right) {
        ShowModuleMenu(slot, host.PointToScreen(e.Location));
        return;
      }
      if (e.Button != MouseButtons.Left)
        return;
      int button = ButtonAt(slot, local);
      if (button != 0) {
        pressedSlot = slot;
        pressedButton = button;
        slot.Card.Invalidate();
        return;
      }
      dragSlot = slot;
      dragStart = e.Location;
      dragGrab = local;
      dragging = false;
      host.Capture = true;
    }

    private void OnHostMouseMove(object? sender, MouseEventArgs e) {
      if (!editing)
        return;
      if (dragSlot == null) {
        CardSlot? over = SlotAt(e.Location);
        bool overButton = over != null &&
          ButtonAt(over, new Point(e.X - over.Card.Left, e.Y - over.Card.Top)) != 0;
        host.Cursor = overButton ? Cursors.Hand : over != null ? Cursors.SizeAll : Cursors.Default;
        return;
      }
      if (!dragging) {
        Size threshold = SystemInformation.DragSize;
        if (Math.Abs(e.X - dragStart.X) < threshold.Width && Math.Abs(e.Y - dragStart.Y) < threshold.Height)
          return;
        dragging = true;
        dropIndex = slots.IndexOf(dragSlot);
        moves.Remove(dragSlot.Card);
        dragSlot.Card.BringToFront();
        dragSlot.Card.Invalidate();
        placeholderShown = dragSlot.Card.Bounds;
        placeholderTarget = placeholderShown;
        placeholderStart = double.NaN;
      }
      // Near the top or bottom edge the rack scrolls along.
      int edge = S(40);
      if (e.Y < edge || e.Y > host.ClientSize.Height - edge) {
        int step = e.Y < edge ? -S(24) : S(24);
        int y = -host.AutoScrollPosition.Y + step;
        host.AutoScrollPosition = new Point(0, Math.Max(0, y));
      }
      SensorCard card = dragSlot.Card;
      card.Location = new Point(e.X - dragGrab.X, e.Y - dragGrab.Y);
      int index = SensorDropIndex(e.Location);
      if (index != dropIndex) {
        dropIndex = index;
        LayoutCards(true);
      }
    }

    /// <summary>Where the dragged module would land among the others, by the layout's rule.</summary>
    private int SensorDropIndex(Point pointer) {
      return LayoutSpec.DropIndex(otherTargets, pointer);
    }

    private void OnHostMouseUp(object? sender, MouseEventArgs e) {
      if (!editing || e.Button != MouseButtons.Left)
        return;
      if (pressedSlot != null) {
        CardSlot slot = pressedSlot;
        int button = pressedButton;
        pressedSlot = null;
        pressedButton = 0;
        slot.Card.Invalidate();
        Point local = new Point(e.X - slot.Card.Left, e.Y - slot.Card.Top);
        if (ButtonAt(slot, local) == button) {
          if (button == 1)
            ToggleHidden(slot);
          else if (button == 2)
            ToggleWide(slot);
          else if (button == 3)
            ShowFavoritesMenu(host.PointToScreen(e.Location));
        }
        return;
      }
      if (dragSlot == null)
        return;
      CardSlot dropped = dragSlot;
      bool moved = dragging;
      dropped.Card.Invalidate();
      int to = dropIndex;
      dragSlot = null;
      dragging = false;
      dropIndex = -1;
      host.Capture = false;
      placeholderShown = Rectangle.Empty;
      host.Invalidate();
      if (moved && to >= 0) {
        // The drop index counts the others; the list still holds the dragged one.
        int from = slots.IndexOf(dropped);
        slots.RemoveAt(from);
        slots.Insert(Math.Min(to, slots.Count), dropped);
        for (int i = 0; i < slots.Count; i++)
          slots[i].Card.TabIndex = i;
        SaveLayout();
      }
      LayoutCards(true);
    }

    private void CancelDrag() {
      if (dragSlot == null && pressedSlot == null)
        return;
      bool wasDragging = dragging;
      dragSlot = null;
      dragging = false;
      dropIndex = -1;
      pressedSlot = null;
      pressedButton = 0;
      placeholderShown = Rectangle.Empty;
      host.Invalidate();
      if (wasDragging)
        LayoutCards(true);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
      if (editing && keyData == Keys.Escape) {
        if (dragSlot != null)
          CancelDrag();
        else
          EndEditLayout();
        return true;
      }
      return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---- the drop placeholder ------------------------------------------------------

    /// <summary>The layout found the gap for the dragged module; the outline glides there.</summary>
    private void SetPlaceholder(Rectangle target) {
      if (target == placeholderTarget && !placeholderShown.IsEmpty)
        return;
      placeholderFrom = placeholderShown.IsEmpty ? target : placeholderShown;
      placeholderTarget = target;
      if (!Animator.Enabled || placeholderFrom == target) {
        Rectangle old = placeholderShown;
        placeholderShown = target;
        InvalidatePlaceholder(old, target);
        return;
      }
      bool idle = double.IsNaN(placeholderStart);
      placeholderStart = Animator.Now;
      if (idle)
        Animator.Run(PlaceholderFrame);
    }

    private bool PlaceholderFrame() {
      if (IsDisposed || dragSlot == null || !dragging) {
        placeholderStart = double.NaN;
        return false;
      }
      float t = Easing.OutCubic((float)((Animator.Now - placeholderStart) / MoveSeconds));
      Rectangle old = placeholderShown;
      placeholderShown = new Rectangle(
        (int)Math.Round(placeholderFrom.X + (placeholderTarget.X - placeholderFrom.X) * t),
        (int)Math.Round(placeholderFrom.Y + (placeholderTarget.Y - placeholderFrom.Y) * t),
        (int)Math.Round(placeholderFrom.Width + (placeholderTarget.Width - placeholderFrom.Width) * t),
        (int)Math.Round(placeholderFrom.Height + (placeholderTarget.Height - placeholderFrom.Height) * t));
      InvalidatePlaceholder(old, placeholderShown);
      if (t >= 1) {
        placeholderStart = double.NaN;
        return false;
      }
      return true;
    }

    private void InvalidatePlaceholder(Rectangle a, Rectangle b) {
      Rectangle area = a.IsEmpty ? b : b.IsEmpty ? a : Rectangle.Union(a, b);
      host.Invalidate(Rectangle.Inflate(area, S(3), S(3)));
    }

    private void OnHostPaint(object? sender, PaintEventArgs e) {
      if (!dragging || placeholderShown.IsEmpty)
        return;
      Graphics g = e.Graphics;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      RectangleF r = new RectangleF(placeholderShown.X + 0.5f, placeholderShown.Y + 0.5f,
        placeholderShown.Width - 1f, placeholderShown.Height - 1f);
      using (GraphicsPath path = Theme.RoundedRect(r, S(Theme.RadiusModule)))
      using (Pen dashed = new Pen(theme.BorderStrong, Math.Max(1f, S(1.5f))) { DashPattern = new[] { 4f, 3f } }) {
        g.FillPath(PaintCache.Brush(Theme.Blend(theme.Background, theme.SurfaceSunken, 0.6f)), path);
        g.DrawPath(dashed, path);
      }
    }

    // ---- module menu ----------------------------------------------------------------

    /// <summary>Right-click on a module: the same choices as its buttons, and moving it by steps for keyboard users.</summary>
    private void ShowModuleMenu(CardSlot slot, Point screen) {
      ContextMenuStrip menu = new ContextMenuStrip();
      int index = slots.IndexOf(slot);
      if (!editing)
        menu.Items.Add(new ToolStripMenuItem(Tr("Edit layout"), null, delegate { BeginEditLayout(); }));
      menu.Items.Add(new ToolStripMenuItem(slot.Hidden ? Tr("Show module") : Tr("Hide module"), null,
        delegate { ToggleHidden(slot); }));
      if (CanWiden)
        menu.Items.Add(new ToolStripMenuItem(Tr("Wide"), null, delegate { ToggleWide(slot); }) { Checked = slot.Wide });
      if (editing) {
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(Tr("Move to the start"), null, delegate { MoveSlot(slot, 0); }) { Enabled = index > 0 });
        menu.Items.Add(new ToolStripMenuItem(Tr("Move earlier"), null, delegate { MoveSlot(slot, index - 1); }) { Enabled = index > 0 });
        menu.Items.Add(new ToolStripMenuItem(Tr("Move later"), null, delegate { MoveSlot(slot, index + 1); }) { Enabled = index < slots.Count - 1 });
        menu.Items.Add(new ToolStripMenuItem(Tr("Move to the end"), null, delegate { MoveSlot(slot, slots.Count - 1); }) { Enabled = index < slots.Count - 1 });
      }
      if (slot.Key == ModuleKeys.Favorites) {
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(ChooseText, null, delegate { ShowFavoritesMenu(screen); }));
      }
      menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
      menu.Show(screen);
    }

    /// <summary>Outside edit mode, a right-click on a module offers Edit layout and its own choices.</summary>
    private void OnCardMouseUp(object? sender, MouseEventArgs e) {
      if (editing || e.Button != MouseButtons.Right || sender is not SensorCard card)
        return;
      foreach (CardSlot slot in slots)
        if (slot.Card == card) {
          ShowModuleMenu(slot, card.PointToScreen(e.Location));
          return;
        }
    }

    // ---- favourite sensors -----------------------------------------------------------

    private void RefreshFavorites() {
      favoriteSensors.Clear();
      IReadOnlyList<string> wanted = layoutStore.Favorites;
      if (wanted.Count == 0)
        return;
      Dictionary<string, ISensor> byId = new Dictionary<string, ISensor>(StringComparer.Ordinal);
      foreach (IHardware hardware in computer.Hardware)
        foreach (ISensor sensor in AllSensors(hardware))
          byId[sensor.Identifier.ToString()] = sensor;
      foreach (string id in wanted)
        if (byId.TryGetValue(id, out ISensor? sensor))
          favoriteSensors.Add(sensor);
    }

    private string Reading(ISensor sensor) {
      if (!HasValue(sensor))
        return "–";
      if (sensor.SensorType == SensorType.Temperature)
        return Temperature(sensor.Value);
      if (sensor.SensorType == SensorType.TimeSpan)
        return SensorTypeInfo.FormatDuration(sensor.Value!.Value);
      string unit = SensorTypeInfo.Unit(sensor.SensorType);
      return sensor.Value!.Value.ToString("F" + SensorTypeInfo.Decimals(sensor.SensorType).ToString(CultureInfo.InvariantCulture),
        CultureInfo.CurrentCulture) + (unit.Length > 0 ? " " + unit : "");
    }

    /// <summary>
    /// The sensor's name, with its hardware only when another favourite has
    /// the same name ("Temperature · DIMM #1"), so rows stay short.
    /// </summary>
    private string FavoriteLabel(ISensor sensor) {
      foreach (ISensor other in favoriteSensors)
        if (other != sensor && other.Name == sensor.Name)
          return sensor.Name + "  ·  " + ModuleLabel(CleanName(sensor.Hardware.Name));
      return sensor.Name;
    }

    private CardModel BuildFavorites() {
      CardModel model = new CardModel {
        Badge = "FAV",
        Title = Tr("Favorite sensors"),
        Subtitle = favoriteSensors.Count == 0 ? Tr("No readings chosen")
          : TrN(favoriteSensors.Count, "1 reading", "{0} readings")
      };
      if (favoriteSensors.Count == 0) {
        model.Note = Tr("Choose Edit layout, then Choose readings on this module, to pin the readings you watch.");
        return model;
      }
      ISensor first = favoriteSensors[0];
      if (HasValue(first) && first.SensorType != SensorType.TimeSpan) {
        float value = first.Value!.Value;
        bool temperature = first.SensorType == SensorType.Temperature;
        model.HeroNumber = temperature ? ToDisplayTemperature(value) : value;
        model.HeroDecimals = temperature ? 0 : Math.Min(2, SensorTypeInfo.Decimals(first.SensorType));
        model.HeroValue = "–";
        model.HeroUnit = temperature ? TemperatureUnitText : SensorTypeInfo.Unit(first.SensorType);
        model.HeroLabel = first.Name + "  ·  " + ModuleLabel(CleanName(first.Hardware.Name)) + SourceSuffix(first);
        model.HeroSeverity = Severity.Normal;
        model.Trend = Trend(first);
        model.TrendSensor = first;
        model.TrendLabel = Tr("Last 5 minutes");
      } else {
        model.Rows.Add(new CardMetric(FavoriteLabel(first), Reading(first)));
      }
      for (int i = 1; i < favoriteSensors.Count; i++)
        model.Rows.Add(new CardMetric(FavoriteLabel(favoriteSensors[i]), Reading(favoriteSensors[i])));
      return model;
    }

    /// <summary>
    /// A menu of every reading, by hardware, with the favourites ticked. It
    /// stays open while readings are ticked, so several can be chosen at once.
    /// </summary>
    private void ShowFavoritesMenu(Point screen) {
      List<string> chosen = layoutStore.Favorites.ToList();
      ContextMenuStrip menu = new ContextMenuStrip();
      foreach (IHardware hardware in computer.Hardware) {
        ToolStripMenuItem group = new ToolStripMenuItem(CleanName(hardware.Name));
        foreach (ISensor sensor in AllSensors(hardware)) {
          if (!HasValue(sensor) || sensor.IsDefaultHidden)
            continue;
          string id = sensor.Identifier.ToString();
          ToolStripMenuItem item = new ToolStripMenuItem(sensor.Name + "   " + Reading(sensor)) {
            Checked = chosen.Contains(id)
          };
          item.Click += delegate {
            if (chosen.Remove(id)) {
              item.Checked = false;
            } else if (chosen.Count < MaximumFavorites) {
              chosen.Add(id);
              item.Checked = true;
            }
            layoutStore.Favorites = chosen;
            ReloadFavorites();
          };
          group.DropDownItems.Add(item);
        }
        if (group.DropDownItems.Count == 0) {
          group.Dispose();
          continue;
        }
        group.DropDown.Closing += (s, e) => {
          if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked)
            e.Cancel = true;
        };
        menu.Items.Add(group);
      }
      if (menu.Items.Count == 0)
        menu.Items.Add(new ToolStripMenuItem(Tr("No readings yet")) { Enabled = false });
      menu.Items.Add(new ToolStripSeparator());
      menu.Items.Add(new ToolStripMenuItem(Tr("Clear favorites"), null, delegate {
        chosen.Clear();
        layoutStore.Favorites = chosen;
        ReloadFavorites();
      }) { Enabled = chosen.Count > 0 });
      menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
      menu.Show(screen);
    }
  }
}
