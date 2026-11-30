/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Panels;

namespace OpenHardwareMonitor.GUI.Panels {

  /// <summary>
  /// The sensor panel designer: elements on the left (drag them onto the
  /// canvas or click to add), the canvas with live readings in the middle,
  /// the properties of the selection on the right; undo and redo, copy and
  /// paste, align and arrange, layers, and .ohmpanel import and export.
  /// </summary>
  internal sealed class PanelDesigner : Form {

    private const int UndoLimit = 200;
    private const string ClipboardFormat = "OHMBench.PanelElements";

    private readonly SensorPanelService service;
    private readonly PanelDesignerCanvas canvas;
    private readonly PanelDesignerProperties properties;
    private readonly ListBox layers;
    private readonly Label status;
    private readonly ToolStrip toolbar;
    private readonly ToolStripButton undoButton, redoButton, liveButton, gridButton, snapButton;
    private readonly Stack<string> undo = new Stack<string>();
    private readonly Stack<string> redo = new Stack<string>();
    private readonly Font uiFont, captionFont;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private string current = "";
    private string savedJson = "";
    private string? key;
    private PanelRenderer? renderer;
    private List<ISensor> sensors = new List<ISensor>();
    private bool updatingLayers;

    public PanelDesigner(SensorPanelService service, string startKey) {
      this.service = service;
      UiTheme = service.Theme;
      Text = Tr("Panel designer");
      AutoScaleMode = AutoScaleMode.None;
      uiFont = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, DeviceDpi);
      captionFont = Theme.CaptionFont(DeviceDpi);
      Font = uiFont;
      BackColor = UiTheme.Background;
      ForeColor = UiTheme.Text;
      StartPosition = FormStartPosition.CenterScreen;
      KeyPreview = true;
      Size = new Size(Px(1400), Px(880));
      MinimumSize = new Size(Px(960), Px(600));
      ShowIcon = false;
      UiTheme.Attach(this);

      // Toolbar.
      toolbar = new ToolStrip { Dock = DockStyle.Top, GripStyle = ToolStripGripStyle.Hidden,
        Padding = new Padding(Px(12), Px(6), Px(12), Px(6)), BackColor = UiTheme.Background, Font = uiFont,
        ImageScalingSize = new Size(Px(16), Px(16)), CanOverflow = true };
      ToolStripDropDownButton file = new ToolStripDropDownButton(Tr("Panel"));
      file.DropDownOpening += delegate { FillFileMenu(file); };
      FillFileMenu(file);
      toolbar.Items.Add(file);
      toolbar.Items.Add(Button(Tr("Save"), Tr("Save (Ctrl+S)"), () => Save(false)));
      toolbar.Items.Add(new ToolStripSeparator());
      undoButton = Button(Tr("Undo"), Tr("Undo (Ctrl+Z)"), Undo);
      redoButton = Button(Tr("Redo"), Tr("Redo (Ctrl+Y)"), Redo);
      toolbar.Items.Add(undoButton);
      toolbar.Items.Add(redoButton);
      toolbar.Items.Add(new ToolStripSeparator());
      toolbar.Items.Add(Button(Tr("Copy"), Tr("Copy (Ctrl+C)"), Copy));
      toolbar.Items.Add(Button(Tr("Paste"), Tr("Paste (Ctrl+V)"), Paste));
      toolbar.Items.Add(Button(Tr("Duplicate"), Tr("Duplicate (Ctrl+D)"), Duplicate));
      toolbar.Items.Add(Button(Tr("Delete"), Tr("Delete (Del)"), DeleteSelection));
      toolbar.Items.Add(new ToolStripSeparator());
      ToolStripDropDownButton align = new ToolStripDropDownButton(Tr("Align"));
      align.DropDownItems.Add(Tr("Left edges"), null, delegate { Align(0); });
      align.DropDownItems.Add(Tr("Centres (horizontal)"), null, delegate { Align(1); });
      align.DropDownItems.Add(Tr("Right edges"), null, delegate { Align(2); });
      align.DropDownItems.Add(new ToolStripSeparator());
      align.DropDownItems.Add(Tr("Top edges"), null, delegate { Align(3); });
      align.DropDownItems.Add(Tr("Middles (vertical)"), null, delegate { Align(4); });
      align.DropDownItems.Add(Tr("Bottom edges"), null, delegate { Align(5); });
      align.DropDownItems.Add(new ToolStripSeparator());
      align.DropDownItems.Add(Tr("Distribute across"), null, delegate { Distribute(true); });
      align.DropDownItems.Add(Tr("Distribute down"), null, delegate { Distribute(false); });
      align.DropDownItems.Add(new ToolStripSeparator());
      align.DropDownItems.Add(Tr("Same width"), null, delegate { SameSize(true); });
      align.DropDownItems.Add(Tr("Same height"), null, delegate { SameSize(false); });
      align.DropDownItems.Add(Tr("Centre on the panel"), null, delegate { CentreOnPanel(); });
      toolbar.Items.Add(align);
      ToolStripDropDownButton arrange = new ToolStripDropDownButton(Tr("Arrange"));
      arrange.DropDownItems.Add(new ToolStripMenuItem(Tr("Bring to front"), null, delegate { Arrange(int.MaxValue); }) { ShortcutKeyDisplayString = Tr("Ctrl+Shift+]") });
      arrange.DropDownItems.Add(new ToolStripMenuItem(Tr("Bring forward"), null, delegate { Arrange(1); }) { ShortcutKeyDisplayString = Tr("Ctrl+]") });
      arrange.DropDownItems.Add(new ToolStripMenuItem(Tr("Send backward"), null, delegate { Arrange(-1); }) { ShortcutKeyDisplayString = Tr("Ctrl+[") });
      arrange.DropDownItems.Add(new ToolStripMenuItem(Tr("Send to back"), null, delegate { Arrange(int.MinValue); }) { ShortcutKeyDisplayString = Tr("Ctrl+Shift+[") });
      toolbar.Items.Add(arrange);
      toolbar.Items.Add(new ToolStripSeparator());
      gridButton = Toggle(Tr("Grid"), Tr("Show the snap grid"), true, v => { canvas!.ShowGrid = v; canvas.Invalidate(); });
      snapButton = Toggle(Tr("Snap"), Tr("Snap to the grid while moving and resizing"), true, v => canvas!.Snap = v);
      liveButton = Toggle(Tr("Live values"), Tr("Live sensor readings; off shows sample readings"), true, v => {
        RebuildRenderer();
        UpdateStatus();
      });
      toolbar.Items.Add(gridButton);
      toolbar.Items.Add(snapButton);
      toolbar.Items.Add(liveButton);
      ToolStripButton show = Button(Tr("Show on the panel"), Tr("Save, choose this panel and open it on its screen"), ShowOnPanel);
      show.Alignment = ToolStripItemAlignment.Right;
      toolbar.Items.Add(show);

      // Left: the element palette and the layers.
      Panel left = new Panel { Dock = DockStyle.Left, Width = Px(216), BackColor = UiTheme.Surface,
        Padding = new Padding(Px(12)) };
      layers = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = UiTheme.Surface,
        ForeColor = UiTheme.Text, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(28), IntegralHeight = false,
        SelectionMode = SelectionMode.MultiExtended, AccessibleName = Tr("Layers") };
      layers.DrawItem += DrawLayer;
      layers.SelectedIndexChanged += delegate { LayersSelectionChanged(); };
      Label layersCaption = CaptionLabel(Tr("Layers · top first"));
      Panel palette = BuildPalette();
      left.Controls.Add(layers);
      left.Controls.Add(layersCaption);
      left.Controls.Add(palette);
      left.Controls.Add(CaptionLabel(Tr("Elements · drag or click")));
      left.Paint += (s, e) => e.Graphics.DrawLine(PaintCache.Pen(UiTheme.Border, 1), left.Width - 1, 0, left.Width - 1, left.Height);

      properties = new PanelDesignerProperties(this) { Dock = DockStyle.Right, Width = Px(320), BackColor = UiTheme.Surface };
      canvas = new PanelDesignerCanvas(this) { Dock = DockStyle.Fill };
      status = new Label { Dock = DockStyle.Bottom, Height = Px(28), ForeColor = UiTheme.TextTertiary,
        BackColor = UiTheme.Background, Padding = new Padding(Px(16), 0, Px(16), 0), TextAlign = ContentAlignment.MiddleLeft,
        Font = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi) };

      Controls.Add(canvas);
      Controls.Add(properties);
      Controls.Add(left);
      Controls.Add(status);
      Controls.Add(toolbar);

      Document = new PanelDocument();
      LoadPanel(startKey);
    }

    public Theme UiTheme { get; }

    public PanelDocument Document { get; private set; }

    public PanelRenderer? Renderer {
      get { return renderer; }
    }

    public List<PanelElement> Selection { get; } = new List<PanelElement>();

    private int Px(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    private bool Dirty {
      get { return current != savedJson; }
    }

    // ---- UI pieces ----

    private ToolStripButton Button(string text, string tip, Action click) {
      ToolStripButton b = new ToolStripButton(text) { ToolTipText = tip, DisplayStyle = ToolStripItemDisplayStyle.Text };
      b.Click += delegate { click(); };
      return b;
    }

    private ToolStripButton Toggle(string text, string tip, bool on, Action<bool> changed) {
      ToolStripButton b = new ToolStripButton(text) { ToolTipText = tip, CheckOnClick = true, Checked = on,
        DisplayStyle = ToolStripItemDisplayStyle.Text };
      b.CheckedChanged += delegate { changed(b.Checked); };
      return b;
    }

    private Label CaptionLabel(string text) {
      return new Label { Text = Theme.Caption(text), Dock = DockStyle.Top, Height = Px(28), Font = captionFont,
        ForeColor = UiTheme.TextTertiary, TextAlign = ContentAlignment.BottomLeft, BackColor = Color.Transparent,
        Padding = new Padding(0, 0, 0, Px(4)) };
    }

    private static (PanelElementType Type, string Name, string Code)[] PaletteItems => new (PanelElementType, string, string)[] {
      (PanelElementType.Value, Tr("Value"), "123"), (PanelElementType.Text, Tr("Text"), "Aa"),
      (PanelElementType.Bar, Tr("Bar"), "▮▮▯"), (PanelElementType.Gauge, Tr("Gauge"), "◠"),
      (PanelElementType.Graph, Tr("Graph"), "∿"), (PanelElementType.Clock, Tr("Clock"), "12:00"),
      (PanelElementType.Image, Tr("Image"), "PNG"), (PanelElementType.Group, Tr("Group"), "[ ]")
    };

    private Panel BuildPalette() {
      Panel palette = new Panel { Dock = DockStyle.Top, Height = Px(4 * 40 + 8), BackColor = Color.Transparent };
      int w = (Px(216) - Px(24) - Px(8)) / 2;
      (PanelElementType Type, string Name, string Code)[] items = PaletteItems;
      for (int i = 0; i < items.Length; i++) {
        (PanelElementType type, string name, string code) = items[i];
        ModernButton b = new ModernButton { Text = code + "  " + name, Theme = UiTheme, SurfaceColor = UiTheme.Surface,
          Kind = ButtonKind.Secondary, AccessibleName = TrF("Add {0}", name) };
        b.Bounds = new Rectangle((i % 2) * (w + Px(8)), Px(4) + (i / 2) * Px(40), w, Px(32));
        Point down = Point.Empty;
        bool dragged = false;
        b.MouseDown += (s, e) => { down = e.Location; dragged = false; };
        b.MouseMove += (s, e) => {
          if (e.Button != MouseButtons.Left || dragged)
            return;
          if (Math.Abs(e.X - down.X) + Math.Abs(e.Y - down.Y) < SystemInformation.DragSize.Width)
            return;
          dragged = true;
          DataObject data = new DataObject();
          data.SetData(PanelDesignerCanvas.DragFormat, PanelJson.TypeName(type));
          b.DoDragDrop(data, DragDropEffects.Copy);
        };
        b.Click += delegate {
          if (!dragged)
            AddElement(type, null);
        };
        palette.Controls.Add(b);
      }
      return palette;
    }

    private void FillFileMenu(ToolStripDropDownButton file) {
      file.DropDownItems.Clear();
      ToolStripMenuItem blank = new ToolStripMenuItem(Tr("New blank panel"));
      foreach ((string name, int w, int h) in new[] { ("800 × 480", 800, 480), ("1024 × 600", 1024, 600),
        ("1280 × 800", 1280, 800), ("1920 × 480", 1920, 480), ("1920 × 1080", 1920, 1080), ("480 × 1920", 480, 1920) }) {
        int width = w, height = h;
        blank.DropDownItems.Add(name, null, delegate { NewBlank(width, height); });
      }
      file.DropDownItems.Add(blank);
      ToolStripMenuItem open = new ToolStripMenuItem(Tr("Open"));
      bool mine = false;
      foreach (PanelEntry entry in service.Store.List()) {
        if (!entry.ReadyMade && !mine) {
          open.DropDownItems.Add(new ToolStripSeparator());
          mine = true;
        }
        string k = entry.Key;
        open.DropDownItems.Add(new ToolStripMenuItem((entry.ReadyMade ? TrF("{0} (ready-made)", Tr(entry.Name)) : entry.Name) + "   " +
          entry.Width + " × " + entry.Height, null, delegate { if (ConfirmDiscard()) LoadPanel(k); }) { Checked = k == key });
      }
      file.DropDownItems.Add(open);
      file.DropDownItems.Add(new ToolStripSeparator());
      file.DropDownItems.Add(new ToolStripMenuItem(Tr("Save"), null, delegate { Save(false); }) { ShortcutKeyDisplayString = Tr("Ctrl+S") });
      file.DropDownItems.Add(Tr("Save as a new panel"), null, delegate { Save(true); });
      file.DropDownItems.Add(new ToolStripSeparator());
      file.DropDownItems.Add(Tr("Import a .ohmpanel file…"), null, delegate { ImportPackageAsk(); });
      file.DropDownItems.Add(Tr("Export as a .ohmpanel file…"), null, delegate { ExportPackage(); });
      file.DropDownItems.Add(new ToolStripSeparator());
      file.DropDownItems.Add(Tr("Open the panels folder"), null, delegate { OpenFolder(); });
      ToolStripMenuItem delete = new ToolStripMenuItem(Tr("Delete this panel…"), null, delegate { DeletePanel(); }) {
        Enabled = key != null && !key.StartsWith(PanelStore.BuiltInPrefix, StringComparison.Ordinal)
      };
      file.DropDownItems.Add(delete);
    }

    // ---- Document lifecycle ----

    private void LoadPanel(string loadKey) {
      PanelDocument d;
      try {
        d = service.Store.Load(loadKey);
      } catch (Exception ex) when (ex is PanelFormatException || ex is IOException || ex is UnauthorizedAccessException) {
        ModernMessage.Show(this, Tr("Panel designer"), TrF("The panel could not be opened: {0}", ex.Message), Tr("Not opened"), Severity.Warm);
        d = PanelPresets.Create("minimal")!;
        loadKey = PanelStore.BuiltInPrefix + "minimal";
      }
      bool readyMade = loadKey.StartsWith(PanelStore.BuiltInPrefix, StringComparison.Ordinal);
      // A ready-made panel is edited as a copy; Save makes it the user's own file.
      key = readyMade ? null : loadKey;
      if (readyMade)
        d.Name = TrF("{0} (copy)", Tr(d.Name));
      SetDocument(d, true);
      savedJson = readyMade ? "" : current;
      UpdateTitle();
    }

    private void NewBlank(int width, int height) {
      if (!ConfirmDiscard())
        return;
      key = null;
      PanelDocument d = new PanelDocument { Name = Tr("My panel"), Width = width, Height = height };
      SetDocument(d, true);
      savedJson = "";
      UpdateTitle();
    }

    private void SetDocument(PanelDocument d, bool resetHistory) {
      d.EnsureIds();
      Document = d;
      current = PanelJson.WriteString(d);
      if (resetHistory) {
        undo.Clear();
        redo.Clear();
      }
      Selection.Clear();
      RebuildRenderer();
      RefreshLayers();
      properties.Rebuild();
      UpdateButtons();
      UpdateStatus();
      canvas.Invalidate();
    }

    private bool ConfirmDiscard() {
      if (!Dirty)
        return true;
      return ModernMessage.Confirm(this, Tr("Discard changes?"), TrF("\"{0}\" has changes that are not saved.", Document.Name),
        Tr("Discard"), Tr("Keep editing"));
    }

    private bool Save(bool asNew) {
      try {
        string saved = service.Store.Save(Document, asNew ? null : key);
        key = saved;
        current = PanelJson.WriteString(Document);
        savedJson = current;
        UpdateTitle();
        UpdateStatus(TrF("Saved as {0}.", saved));
        service.PanelSaved(saved);
        return true;
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        ModernMessage.Show(this, Tr("Panel designer"), TrF("The panel could not be saved: {0}", ex.Message), Tr("Not saved"), Severity.Hot);
        return false;
      }
    }

    private void ShowOnPanel() {
      if ((Dirty || key == null) && !Save(false))
        return;
      service.PanelKey = key!;
      if (!service.IsOpen)
        service.Open(true);
      UpdateStatus(service.Problem ?? TrF("The panel shows on {0}.", service.DescribeScreen()));
    }

    private void DeletePanel() {
      if (key == null || key.StartsWith(PanelStore.BuiltInPrefix, StringComparison.Ordinal))
        return;
      if (!ModernMessage.Confirm(this, Tr("Delete this panel?"), TrF("\"{0}\" moves to the deleted folder " +
        "inside the panels folder, where you can get it back.", Document.Name), Tr("Delete")))
        return;
      try {
        service.Store.Delete(key);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        ModernMessage.Show(this, Tr("Panel designer"), TrF("The panel could not be deleted: {0}", ex.Message), Tr("Not deleted"), Severity.Warm);
        return;
      }
      savedJson = current;
      LoadPanel(PanelStore.BuiltInPrefix + "minimal");
    }

    private void OpenFolder() {
      try {
        Directory.CreateDirectory(service.Store.Folder);
        Process.Start(new ProcessStartInfo(service.Store.Folder) { UseShellExecute = true })?.Dispose();
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
        ex is System.ComponentModel.Win32Exception) {
        UpdateStatus(Tr("The folder could not be opened."));
      }
    }

    private void ImportPackageAsk() {
      using OpenFileDialog dialog = new OpenFileDialog { Filter = Tr("OHM Bench panel (*.ohmpanel)|*.ohmpanel"),
        Title = Tr("Import a panel") };
      if (dialog.ShowDialog(this) == DialogResult.OK)
        ImportPackage(dialog.FileName);
    }

    public void ImportPackage(string path) {
      if (!ConfirmDiscard())
        return;
      try {
        PanelPackageContent content = PanelPackage.Read(path);
        string imported = service.Store.Import(content);
        LoadPanel(imported);
        UpdateStatus(TrF("Imported \"{0}\". It was checked: only a layout and PNG images.", Document.Name));
      } catch (PanelFormatException ex) {
        ModernMessage.Show(this, Tr("Import a panel"), TrF("This file was not imported. {0}", ex.Message), Tr("Not imported"), Severity.Warm);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        ModernMessage.Show(this, Tr("Import a panel"), TrF("The file could not be read: {0}", ex.Message), Tr("Not imported"), Severity.Warm);
      }
    }

    private void ExportPackage() {
      string name = service.Store.UniqueFileName(Document.Name);
      using SaveFileDialog dialog = new SaveFileDialog { Filter = Tr("OHM Bench panel (*.ohmpanel)|*.ohmpanel"),
        FileName = Path.ChangeExtension(name, PanelPackage.Extension), Title = Tr("Export the panel") };
      if (dialog.ShowDialog(this) != DialogResult.OK)
        return;
      try {
        service.Store.Export(Document, dialog.FileName);
        UpdateStatus(TrF("Exported to {0} (the layout and its images, nothing else).", Path.GetFileName(dialog.FileName)));
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        ModernMessage.Show(this, Tr("Export the panel"), TrF("The file could not be written: {0}", ex.Message), Tr("Not exported"), Severity.Warm);
      }
    }

    // ---- Changes and history ----

    /// <summary>Something changed that the canvas must show now; no undo step yet.</summary>
    public void LiveChange(bool fromCanvas = true) {
      RebuildRenderer();
      canvas.Invalidate();
      if (fromCanvas)
        properties.RefreshGeometry();
    }

    /// <summary>Records one undo step if the document changed since the last one.</summary>
    public void Commit(string what) {
      string json = PanelJson.WriteString(Document);
      if (json == current) {
        canvas.Invalidate();
        return;
      }
      undo.Push(current);
      while (undo.Count > UndoLimit)
        TrimUndo();
      redo.Clear();
      current = json;
      RebuildRenderer();
      RefreshLayers();
      properties.RefreshGeometry();
      UpdateButtons();
      UpdateTitle();
      UpdateStatus();
      canvas.Invalidate();
    }

    private void TrimUndo() {
      string[] items = undo.ToArray();
      undo.Clear();
      for (int i = items.Length - 2; i >= 0; i--)
        undo.Push(items[i]);
    }

    private void Restore(string json) {
      HashSet<string> ids = new HashSet<string>(Selection.Select(e => e.Id));
      PanelDocument d = PanelJson.Read(json, false);
      Document = d;
      current = json;
      Selection.Clear();
      Selection.AddRange(d.Elements.Where(e => ids.Contains(e.Id)));
      RebuildRenderer();
      RefreshLayers();
      properties.Rebuild();
      UpdateButtons();
      UpdateTitle();
      UpdateStatus();
      canvas.Invalidate();
    }

    private void Undo() {
      if (undo.Count == 0)
        return;
      redo.Push(current);
      Restore(undo.Pop());
    }

    private void Redo() {
      if (redo.Count == 0)
        return;
      undo.Push(current);
      Restore(redo.Pop());
    }

    private void UpdateButtons() {
      undoButton.Enabled = undo.Count > 0;
      redoButton.Enabled = redo.Count > 0;
    }

    private void UpdateTitle() {
      Text = Tr("Panel designer") + " · " + Document.Name + (Dirty ? " •" : "");
    }

    private void UpdateStatus(string? message = null) {
      string mode = liveButton.Checked ? Tr("Live readings") : Tr("Sample readings");
      string unbound = renderer != null && liveButton.Checked && renderer.HasUnbound ? " · " + Tr("some sensors are not on this PC") : "";
      status.Text = (message != null ? message + "   " : "") + Document.Width + " × " + Document.Height + " · " +
        TrN(Document.Elements.Count, "{0} element", "{0} elements") + " · " + mode + unbound + " · " + (key ?? Tr("not saved yet"));
    }

    public void CanvasResized() {
      canvas.Invalidate();
    }

    public void RebuildProperties() {
      properties.Rebuild();
    }

    public void FocusFirstProperty() {
      properties.FocusFirst();
    }

    // ---- Rendering ----

    private void RebuildRenderer() {
      renderer?.Dispose();
      renderer = new PanelRenderer(Document, service.Store, service.Interval()) {
        Fahrenheit = service.Units.TemperatureUnit == TemperatureUnit.Fahrenheit
      };
      if (!liveButton.Checked) {
        renderer.FakeValues = e => PanelSampleValues.For(e, clock.Elapsed.TotalSeconds);
        renderer.Sample();
      } else {
        if (sensors.Count == 0)
          sensors = service.SensorsForPicker();
        renderer.Bind(sensors);
        service.RunLocked(() => renderer.Sample());
      }
    }

    /// <summary>Once per sensor update, under the hardware lock.</summary>
    public void Tick() {
      if (renderer == null || IsDisposed)
        return;
      if (liveButton.Checked && sensors.Count == 0) {
        sensors = service.SensorsForPicker();
        renderer.Bind(sensors);
      }
      renderer.Sample();
      canvas.Invalidate();
    }

    // ---- Selection ----

    public void Select(PanelElement? element) {
      Selection.Clear();
      if (element != null)
        Selection.Add(element);
      SelectionChanged();
    }

    public void ToggleSelect(PanelElement element) {
      if (!Selection.Remove(element))
        Selection.Add(element);
      SelectionChanged();
    }

    public void SelectMany(List<PanelElement> elements, bool additive) {
      if (!additive)
        Selection.Clear();
      foreach (PanelElement e in elements)
        if (!Selection.Contains(e))
          Selection.Add(e);
      SelectionChanged();
    }

    private void SelectionChanged() {
      updatingLayers = true;
      layers.BeginUpdate();
      layers.ClearSelected();
      for (int i = 0; i < layers.Items.Count; i++)
        if (layers.Items[i] is PanelElement e && Selection.Contains(e))
          layers.SetSelected(i, true);
      layers.EndUpdate();
      updatingLayers = false;
      properties.Rebuild();
      canvas.Invalidate();
    }

    private void RefreshLayers() {
      updatingLayers = true;
      layers.BeginUpdate();
      layers.Items.Clear();
      for (int i = Document.Elements.Count - 1; i >= 0; i--)
        layers.Items.Add(Document.Elements[i]);
      for (int i = 0; i < layers.Items.Count; i++)
        if (Selection.Contains((PanelElement)layers.Items[i]))
          layers.SetSelected(i, true);
      layers.EndUpdate();
      updatingLayers = false;
    }

    private void LayersSelectionChanged() {
      if (updatingLayers)
        return;
      Selection.Clear();
      foreach (object item in layers.SelectedItems)
        if (item is PanelElement e)
          Selection.Add(e);
      properties.Rebuild();
      canvas.Invalidate();
    }

    private static string LayerName(PanelElement e) {
      string type = PanelJson.TypeName(e.Type);
      string detail = e.UsesSensor ? e.Sensor?.ToString() ?? Tr("no sensor") :
        e.Type == PanelElementType.Image ? e.Image ?? Tr("no image") : e.Text ?? "";
      return detail.Length > 0 ? detail : type;
    }

    private void DrawLayer(object? sender, DrawItemEventArgs e) {
      if (e.Index < 0 || e.Index >= layers.Items.Count)
        return;
      PanelElement element = (PanelElement)layers.Items[e.Index];
      bool selected = (e.State & DrawItemState.Selected) != 0;
      e.Graphics.FillRectangle(PaintCache.Brush(selected ? UiTheme.Selection : UiTheme.Surface), e.Bounds);
      const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
        TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
      Rectangle code = new Rectangle(e.Bounds.X + Px(4), e.Bounds.Y + Px(6), Px(44), e.Bounds.Height - Px(12));
      e.Graphics.DrawRectangle(PaintCache.Pen(UiTheme.BorderStrong, 1), code);
      TextRenderer.DrawText(e.Graphics, PanelJson.TypeName(element.Type).ToUpperInvariant(), captionFont, code,
        UiTheme.TextTertiary, flags | TextFormatFlags.HorizontalCenter);
      Color text = element.Hidden ? UiTheme.TextTertiary : UiTheme.Text;
      TextRenderer.DrawText(e.Graphics, LayerName(element) + (element.Locked ? "  · " + Tr("locked") : "") +
        (element.Hidden ? "  · " + Tr("hidden") : ""), uiFont,
        new Rectangle(code.Right + Px(8), e.Bounds.Y, e.Bounds.Width - code.Width - Px(16), e.Bounds.Height), text, flags);
    }

    // ---- Editing commands ----

    private static PanelElement Template(PanelElementType type) {
      switch (type) {
        case PanelElementType.Text:
          return new PanelElement { Type = type, W = 200, H = 28, Text = Tr("LABEL"), Font = "caption", FontSize = 14, Color = "@caption" };
        case PanelElementType.Value:
          return new PanelElement { Type = type, W = 240, H = 72, Font = "display", FontSize = 56, Decimals = 0 };
        case PanelElementType.Bar:
          return new PanelElement { Type = type, W = 320, H = 24, Color = "@signal", Fill = "@sunken", Segments = 24 };
        case PanelElementType.Gauge:
          return new PanelElement { Type = type, W = 240, H = 240, Font = "display", FontSize = 48, Color = "@signal",
            Fill = "@sunken", Decimals = 0, Text = Tr("CAPTION"), Align = "center" };
        case PanelElementType.Graph:
          return new PanelElement { Type = type, W = 360, H = 120, Font = "caption", FontSize = 12, Color = "@signal",
            Border = "@border", Seconds = 60, Min = 0, Max = 0, Thickness = 1.5f };
        case PanelElementType.Image:
          return new PanelElement { Type = type, W = 128, H = 128 };
        case PanelElementType.Clock:
          return new PanelElement { Type = type, W = 260, H = 72, Text = "HH:mm", Font = "display", FontSize = 56 };
        default:
          return new PanelElement { Type = type, W = 400, H = 240, Text = Tr("GROUP"), Font = "caption", FontSize = 13,
            Color = "@caption", Fill = "@surface", Border = "@border" };
      }
    }

    public void AddElement(PanelElementType type, PointF? at) {
      if (Document.Elements.Count >= PanelDocument.MaxElements) {
        UpdateStatus(TrF("A panel holds at most {0} elements.", PanelDocument.MaxElements));
        return;
      }
      PanelElement e = Template(type);
      PointF p = at ?? new PointF(Document.Width / 2f - e.W / 2, Document.Height / 2f - e.H / 2);
      e.X = Math.Clamp(p.X, 0, Math.Max(0, Document.Width - e.W));
      e.Y = Math.Clamp(p.Y, 0, Math.Max(0, Document.Height - e.H));
      e.Id = Document.NewId();
      // Groups go behind, everything else on top.
      if (type == PanelElementType.Group)
        Document.Elements.Insert(0, e);
      else
        Document.Elements.Add(e);
      Selection.Clear();
      Selection.Add(e);
      Commit("Add " + PanelJson.TypeName(type));
      SelectionChanged();
      if (e.UsesSensor)
        ChooseSensor(e);
      else if (type == PanelElementType.Image)
        ChooseImage(e);
    }

    public void AddImageFile(string path, PointF at) {
      string name;
      try {
        name = service.Store.AddImage(path);
      } catch (Exception ex) when (ex is PanelFormatException || ex is IOException || ex is UnauthorizedAccessException) {
        ModernMessage.Show(this, Tr("Add an image"), TrF("The image was not added: {0}", ex.Message), Tr("Not added"), Severity.Warm);
        return;
      }
      PanelElement e = Template(PanelElementType.Image);
      e.Image = name;
      e.X = at.X;
      e.Y = at.Y;
      e.Id = Document.NewId();
      Document.Elements.Add(e);
      Selection.Clear();
      Selection.Add(e);
      Commit("Add image");
      SelectionChanged();
    }

    private string? PickImage() {
      using OpenFileDialog dialog = new OpenFileDialog { Filter = Tr("PNG image (*.png)|*.png"), Title = Tr("Choose a PNG image") };
      if (dialog.ShowDialog(this) != DialogResult.OK)
        return null;
      try {
        return service.Store.AddImage(dialog.FileName);
      } catch (Exception ex) when (ex is PanelFormatException || ex is IOException || ex is UnauthorizedAccessException) {
        ModernMessage.Show(this, Tr("Choose an image"), TrF("The image was not added: {0}", ex.Message), Tr("Not added"), Severity.Warm);
        return null;
      }
    }

    public void ChooseImage(PanelElement e) {
      string? name = PickImage();
      if (name == null)
        return;
      e.Image = name;
      Commit("Choose image");
      properties.Rebuild();
    }

    public void ChooseBackgroundImage() {
      string? name = PickImage();
      if (name == null)
        return;
      Document.BackgroundImage = name;
      Commit("Background image");
      properties.Rebuild();
    }

    public void ChooseSensor(PanelElement e) {
      List<ISensor> all = service.SensorsForPicker();
      sensors = all;
      int index = Document.Elements.IndexOf(e);
      using SensorPickerDialog dialog = new SensorPickerDialog(UiTheme, all, renderer?.SensorOf(index));
      if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Sensor == null)
        return;
      ISensor s = dialog.Sensor;
      e.Sensor = PanelSensorBinding.RefFor(s);
      // Sensible scales and warnings for the kind of reading.
      if (e.Type != PanelElementType.Value) {
        switch (s.SensorType) {
          case SensorType.Temperature: e.Min = 0; e.Max = 100; break;
          case SensorType.Load:
          case SensorType.Control:
          case SensorType.Level: e.Min = 0; e.Max = 100; break;
          default:
            e.Min = 0;
            e.Max = e.Type == PanelElementType.Graph ? 0 : Math.Max(1, (float)Math.Ceiling((s.Max ?? s.Value ?? 100) * 1.2f));
            break;
        }
      }
      if (e.Thresholds.Count == 0 && s.SensorType == SensorType.Temperature &&
        PanelColor.TryParseThresholds("80 @warm; 90 @hot", out List<PanelThreshold> warnings, out _))
        e.Thresholds = warnings;
      Commit("Choose sensor");
      properties.Rebuild();
      RefreshLayers();
      UpdateStatus();
    }

    private List<PanelElement> Movable() {
      return Selection.Where(e => !e.Locked).ToList();
    }

    private void Align(int how) {
      List<PanelElement> items = Movable();
      if (items.Count == 0)
        return;
      // One element aligns to the panel; several to the first selected.
      RectangleF reference = items.Count == 1 || Selection.Count == 1
        ? new RectangleF(0, 0, Document.Width, Document.Height)
        : new RectangleF(Selection[0].X, Selection[0].Y, Selection[0].W, Selection[0].H);
      foreach (PanelElement e in items) {
        switch (how) {
          case 0: e.X = reference.Left; break;
          case 1: e.X = reference.Left + (reference.Width - e.W) / 2; break;
          case 2: e.X = reference.Right - e.W; break;
          case 3: e.Y = reference.Top; break;
          case 4: e.Y = reference.Top + (reference.Height - e.H) / 2; break;
          case 5: e.Y = reference.Bottom - e.H; break;
        }
      }
      Commit("Align");
      properties.RefreshGeometry();
    }

    private void Distribute(bool across) {
      List<PanelElement> items = Movable();
      if (items.Count < 3) {
        UpdateStatus(Tr("Select three or more elements to distribute them."));
        return;
      }
      items.Sort((a, b) => across ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
      PanelElement first = items[0], last = items[items.Count - 1];
      float total = across ? last.X + last.W - first.X : last.Y + last.H - first.Y;
      float sizes = items.Sum(e => across ? e.W : e.H);
      float gap = (total - sizes) / (items.Count - 1);
      float pos = across ? first.X : first.Y;
      foreach (PanelElement e in items) {
        if (across) e.X = pos; else e.Y = pos;
        pos += (across ? e.W : e.H) + gap;
      }
      Commit("Distribute");
    }

    private void SameSize(bool width) {
      if (Selection.Count < 2)
        return;
      PanelElement first = Selection[0];
      foreach (PanelElement e in Movable()) {
        if (width) e.W = first.W; else e.H = first.H;
      }
      Commit("Same size");
    }

    private void CentreOnPanel() {
      List<PanelElement> items = Movable();
      if (items.Count == 0)
        return;
      float left = items.Min(e => e.X), top = items.Min(e => e.Y);
      float right = items.Max(e => e.X + e.W), bottom = items.Max(e => e.Y + e.H);
      float dx = (Document.Width - (right - left)) / 2 - left, dy = (Document.Height - (bottom - top)) / 2 - top;
      foreach (PanelElement e in items) {
        e.X += dx;
        e.Y += dy;
      }
      Commit("Centre");
    }

    private void Arrange(int step) {
      if (Selection.Count == 0)
        return;
      List<PanelElement> list = Document.Elements;
      List<PanelElement> chosen = list.Where(Selection.Contains).ToList();
      if (step == int.MaxValue || step == int.MinValue) {
        list.RemoveAll(Selection.Contains);
        if (step == int.MaxValue) list.AddRange(chosen); else list.InsertRange(0, chosen);
      } else if (step > 0) {
        for (int i = list.Count - 2; i >= 0; i--)
          if (Selection.Contains(list[i]) && !Selection.Contains(list[i + 1]))
            (list[i], list[i + 1]) = (list[i + 1], list[i]);
      } else {
        for (int i = 1; i < list.Count; i++)
          if (Selection.Contains(list[i]) && !Selection.Contains(list[i - 1]))
            (list[i], list[i - 1]) = (list[i - 1], list[i]);
      }
      Commit("Arrange");
      RefreshLayers();
    }

    private void DeleteSelection() {
      if (Selection.Count == 0)
        return;
      Document.Elements.RemoveAll(Selection.Contains);
      Selection.Clear();
      Commit("Delete");
      SelectionChanged();
    }

    private string SelectionJson() {
      PanelDocument clip = new PanelDocument { Name = "Clipboard", Width = Document.Width, Height = Document.Height };
      foreach (PanelElement e in Document.Elements)
        if (Selection.Contains(e))
          clip.Elements.Add(e.Clone());
      return PanelJson.WriteString(clip);
    }

    private void Copy() {
      if (Selection.Count == 0)
        return;
      try {
        DataObject data = new DataObject();
        string json = SelectionJson();
        data.SetData(ClipboardFormat, json);
        data.SetText(json);
        Clipboard.SetDataObject(data, true);
        UpdateStatus(TrN(Selection.Count, "Copied {0} element.", "Copied {0} elements."));
      } catch (System.Runtime.InteropServices.ExternalException) {
        UpdateStatus(Tr("The clipboard is busy; try again."));
      }
    }

    private void Paste() {
      string? json = null;
      try {
        IDataObject? data = Clipboard.GetDataObject();
        json = data?.GetData(ClipboardFormat) as string ?? (Clipboard.ContainsText() ? Clipboard.GetText() : null);
      } catch (System.Runtime.InteropServices.ExternalException) {
      }
      if (string.IsNullOrWhiteSpace(json))
        return;
      PanelDocument pasted;
      try {
        // The clipboard is outside input: read like an import.
        pasted = PanelJson.Read(json!, true);
      } catch (PanelFormatException) {
        UpdateStatus(Tr("The clipboard holds no panel elements."));
        return;
      }
      AddCopies(pasted.Elements);
    }

    private void Duplicate() {
      if (Selection.Count == 0)
        return;
      AddCopies(Document.Elements.Where(Selection.Contains).Select(e => e.Clone()).ToList());
    }

    private void AddCopies(List<PanelElement> copies) {
      if (copies.Count == 0)
        return;
      if (Document.Elements.Count + copies.Count > PanelDocument.MaxElements) {
        UpdateStatus(TrF("A panel holds at most {0} elements.", PanelDocument.MaxElements));
        return;
      }
      float offset = Math.Max(8, Document.Grid * 2);
      Selection.Clear();
      foreach (PanelElement e in copies) {
        e.X += offset;
        e.Y += offset;
        e.Locked = false;
        e.Id = Document.NewId();
        Document.Elements.Add(e);
        Selection.Add(e);
      }
      Commit("Paste");
      RefreshLayers();
      SelectionChanged();
    }

    private void SelectAll() {
      SelectMany(Document.Elements.Where(e => !e.Hidden).ToList(), false);
    }

    // ---- Keys ----

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
      // Text fields keep their own copy, paste and undo.
      bool typing = ActiveControl is TextBoxBase || ActiveControl is ComboBox ||
        (ActiveControl is ContainerControl cc && (cc.ActiveControl is TextBoxBase || cc.ActiveControl is ComboBox)) ||
        FindFocused() is TextBoxBase || FindFocused() is ComboBox;
      switch (keyData) {
        case Keys.Control | Keys.S: Save(false); return true;
        case Keys.Control | Keys.Shift | Keys.S: Save(true); return true;
      }
      if (!typing) {
        switch (keyData) {
          case Keys.Control | Keys.Z: Undo(); return true;
          case Keys.Control | Keys.Y:
          case Keys.Control | Keys.Shift | Keys.Z: Redo(); return true;
          case Keys.Control | Keys.C: Copy(); return true;
          case Keys.Control | Keys.X: Copy(); DeleteSelection(); return true;
          case Keys.Control | Keys.V: Paste(); return true;
          case Keys.Control | Keys.D: Duplicate(); return true;
          case Keys.Control | Keys.A: SelectAll(); return true;
          case Keys.Delete: DeleteSelection(); return true;
          case Keys.Escape: Select(null); return true;
          case Keys.Control | Keys.OemCloseBrackets: Arrange(1); return true;
          case Keys.Control | Keys.OemOpenBrackets: Arrange(-1); return true;
          case Keys.Control | Keys.Shift | Keys.OemCloseBrackets: Arrange(int.MaxValue); return true;
          case Keys.Control | Keys.Shift | Keys.OemOpenBrackets: Arrange(int.MinValue); return true;
        }
      }
      return base.ProcessCmdKey(ref msg, keyData);
    }

    private Control? FindFocused() {
      Control? c = ActiveControl;
      while (c is ContainerControl container && container.ActiveControl != null)
        c = container.ActiveControl;
      if (c != null && !c.Focused) {
        foreach (Control child in c.Controls)
          if (child.Focused)
            return child;
      }
      return c;
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
      if (e.CloseReason == CloseReason.UserClosing && Dirty && Document.Elements.Count > 0 &&
        !ModernMessage.Confirm(this, Tr("Close the designer?"), TrF("\"{0}\" has changes that are not saved.", Document.Name),
          Tr("Close without saving"), Tr("Keep editing")))
        e.Cancel = true;
      base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        renderer?.Dispose();
        uiFont.Dispose();
        captionFont.Dispose();
      }
      base.Dispose(disposing);
    }
  }
}
