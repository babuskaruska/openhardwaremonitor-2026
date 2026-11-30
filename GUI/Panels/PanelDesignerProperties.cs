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
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Panels;

namespace OpenHardwareMonitor.GUI.Panels {

  /// <summary>
  /// The property column of the designer: the fields of the selected
  /// element (or of the panel when nothing is selected). A change shows at
  /// once on the canvas; leaving the field records one undo step.
  /// </summary>
  internal sealed class PanelDesignerProperties : Panel {

    private static readonly string[] FontRoles = { "display", "figure", "caption", "text", "mono", "heading" };
    private static readonly string[] Aligns = { "left", "center", "right" };
    private static readonly string[] Units = { "auto", "none", "%", "°C", "W", "MHz", "RPM", "fps" };
    private static readonly string[] Decimals = { "auto", "0", "1", "2", "3" };
    private static readonly (string Name, int W, int H)[] Sizes = {
      ("800 × 480 (5\")", 800, 480), ("1024 × 600 (7\")", 1024, 600), ("1280 × 800 (7–10\")", 1280, 800),
      ("1920 × 480 (bar)", 1920, 480), ("1920 × 1080", 1920, 1080), ("480 × 1920 (portrait bar)", 480, 1920),
      ("320 × 480 (3.5\" portrait)", 320, 480)
    };

    private readonly PanelDesigner designer;
    private readonly List<Control> rows = new List<Control>();
    private ModernTextField? xField, yField, wField, hField;
    private bool suppress;
    private int y;
    private Font? captionFont, titleFont;

    public PanelDesignerProperties(PanelDesigner designer) {
      this.designer = designer;
      AutoScroll = true;
      DoubleBuffered = true;
    }

    private Theme Theme {
      get { return designer.UiTheme; }
    }

    private int Px(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    private int RowWidth {
      get { return ClientSize.Width - Px(32) - SystemInformation.VerticalScrollBarWidth; }
    }

    /// <summary>Builds the fields for the selection (or the panel).</summary>
    public void Rebuild() {
      SuspendLayout();
      int scroll = VerticalScroll.Value;
      // Cleared first: disposing a focused field commits it, which refreshes these.
      xField = yField = wField = hField = null;
      List<Control> old = new List<Control>(rows);
      rows.Clear();
      foreach (Control c in old) {
        Controls.Remove(c);
        c.Dispose();
      }
      AutoScrollPosition = Point.Empty;
      captionFont ??= Theme.CaptionFont(DeviceDpi, 7.5f);
      titleFont ??= Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, DeviceDpi);
      y = Px(16);
      List<PanelElement> selection = designer.Selection;
      if (selection.Count == 0)
        BuildDocument(designer.Document);
      else if (selection.Count == 1)
        BuildElement(selection[0]);
      else
        BuildMany(selection);
      y += Px(24);
      Label spacer = new Label { Location = new Point(0, y), Size = new Size(1, 1) };
      Add(spacer, 1);
      ResumeLayout();
      if (scroll > 0 && selection.Count > 0)
        AutoScrollPosition = new Point(0, Math.Min(scroll, VerticalScroll.Maximum));
    }

    /// <summary>The position fields follow a drag on the canvas.</summary>
    public void RefreshGeometry() {
      List<PanelElement> selection = designer.Selection;
      if (selection.Count != 1 || xField == null)
        return;
      suppress = true;
      PanelElement e = selection[0];
      SetIfChanged(xField, e.X);
      SetIfChanged(yField!, e.Y);
      SetIfChanged(wField!, e.W);
      SetIfChanged(hField!, e.H);
      suppress = false;
    }

    private static void SetIfChanged(ModernTextField field, float value) {
      string text = Format(value);
      if (field.Text != text)
        field.Text = text;
    }

    public void FocusFirst() {
      foreach (Control c in rows) {
        if (c is ModernTextField f) {
          f.Focus();
          return;
        }
      }
    }

    private static string Format(float v) {
      return v.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static bool TryNumber(string text, out float value) {
      return float.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        float.IsFinite(value);
    }

    // ---- Row builders ----

    private void Add(Control control, int height) {
      control.Location = new Point(Px(16), y);
      if (control is not Label || control.Width > 1)
        control.Width = RowWidth;
      if (height > 0)
        control.Height = height;
      control.Anchor = AnchorStyles.Left | AnchorStyles.Top;
      Controls.Add(control);
      rows.Add(control);
      y += control.Height;
    }

    private void Title(string text, string? note = null) {
      Label title = new Label { Text = text, Font = titleFont, ForeColor = Theme.Text, AutoSize = false,
        BackColor = Color.Transparent };
      Add(title, Px(24));
      if (note != null) {
        Label n = new Label { Text = note, ForeColor = Theme.TextTertiary, AutoSize = false, BackColor = Color.Transparent };
        n.Font = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
        Size size = TextRenderer.MeasureText(note, n.Font, new Size(RowWidth, int.MaxValue), TextFormatFlags.WordBreak);
        Add(n, size.Height + Px(4));
      }
      y += Px(8);
    }

    private void Caption(string text) {
      Label label = new Label { Text = Theme.Caption(text), Font = captionFont, ForeColor = Theme.TextTertiary,
        AutoSize = false, BackColor = Color.Transparent };
      Add(label, Px(18));
    }

    private void Gap() {
      y += Px(12);
    }

    private ModernTextField TextRow(string caption, string value, Action<string> live, string? placeholder = null) {
      Caption(caption);
      ModernTextField field = new ModernTextField { Theme = Theme, SurfaceColor = Theme.Surface, Text = value,
        TextAlign = HorizontalAlignment.Left, Placeholder = placeholder, AccessibleName = caption };
      field.TextChanged += delegate {
        if (suppress)
          return;
        live(field.Text);
        designer.LiveChange(false);
      };
      field.Leave += delegate { designer.Commit("Edit " + caption.ToLowerInvariant()); };
      Add(field, Px(32));
      Gap();
      return field;
    }

    private ModernTextField NumberRow(string caption, float value, Action<float> set, float min, float max) {
      return TextRow(caption, Format(value), text => {
        if (TryNumber(text, out float v))
          set(Math.Clamp(v, min, max));
      });
    }

    private void FourNumbers(PanelElement e) {
      Caption("Position and size (x, y, width, height)");
      int w = (RowWidth - Px(18)) / 4;
      ModernTextField Make(float value, Action<float> set, string name, int index, float min) {
        ModernTextField f = new ModernTextField { Theme = Theme, SurfaceColor = Theme.Surface, Text = Format(value),
          LogicalWidth = w * 96f / DeviceDpi, AccessibleName = name };
        f.TextChanged += delegate {
          if (suppress || !TryNumber(f.Text, out float v))
            return;
          set(Math.Clamp(v, min, PanelDocument.MaxCanvas));
          designer.LiveChange(false);
        };
        f.Leave += delegate { designer.Commit("Edit " + name); };
        f.Location = new Point(Px(16) + index * (w + Px(6)), y);
        f.Size = new Size(w, Px(32));
        Controls.Add(f);
        rows.Add(f);
        return f;
      }
      xField = Make(e.X, v => e.X = v, "x", 0, -PanelDocument.MaxCanvas);
      yField = Make(e.Y, v => e.Y = v, "y", 1, -PanelDocument.MaxCanvas);
      wField = Make(e.W, v => e.W = v, "width", 2, 1);
      hField = Make(e.H, v => e.H = v, "height", 3, 1);
      y += Px(32);
      Gap();
    }

    private ComboBox ComboRow(string caption, string value, IEnumerable<string> items, Action<string> live,
      bool editable = true) {
      Caption(caption);
      // Themed frame, arrow and list (dark mode included); typing and the list stay native.
      ComboBox combo = new BenchComboBox(Theme) {
        DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList,
        Font = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, DeviceDpi), AccessibleName = caption,
        IntegralHeight = false, MaxDropDownItems = 14
      };
      foreach (string item in items)
        combo.Items.Add(item);
      if (editable) {
        combo.Text = value;
      } else {
        int index = combo.Items.IndexOf(value);
        combo.SelectedIndex = index >= 0 ? index : 0;
      }
      EventHandler apply = delegate {
        if (suppress)
          return;
        live(combo.Text);
        designer.LiveChange(false);
      };
      combo.TextChanged += apply;
      combo.SelectedIndexChanged += delegate {
        apply(combo, EventArgs.Empty);
        if (!editable)
          designer.Commit("Edit " + caption.ToLowerInvariant());
      };
      combo.Leave += delegate { designer.Commit("Edit " + caption.ToLowerInvariant()); };
      Add(combo, 0);
      if (editable) {
        // Not shown as selected text until the user goes there.
        combo.SelectionStart = combo.Text.Length;
        combo.SelectionLength = 0;
        combo.HandleCreated += delegate { combo.SelectionLength = 0; };
        // A drop-down combo selects all its text when resized.
        combo.Resize += delegate {
          if (!combo.Focused)
            combo.SelectionLength = 0;
        };
      }
      Gap();
      return combo;
    }

    private void ColorRow(string caption, string? value, Action<string?> set, bool optional) {
      List<string> items = new List<string>();
      if (optional)
        items.Add("none");
      foreach (string role in PanelColor.Roles)
        items.Add("@" + role);
      Panel swatch = new Panel { Size = new Size(Px(28), Px(24)), BorderStyle = BorderStyle.None };
      ComboBox combo = ComboRow(caption, value ?? "none", items, text => {
        string t = text.Trim();
        if (optional && (t.Length == 0 || t == "none"))
          set(null);
        else if (PanelColor.IsValid(t))
          set(t);
        swatch.Invalidate();
      });
      // A swatch of the colour as it shows on this panel, and a picker.
      combo.Width = RowWidth - Px(36);
      swatch.Location = new Point(combo.Right + Px(8), combo.Top + (combo.Height - swatch.Height) / 2);
      swatch.Cursor = Cursors.Hand;
      swatch.Paint += (s, e) => {
        string t = combo.Text.Trim();
        e.Graphics.Clear(Theme.Surface);
        Rectangle box = new Rectangle(0, 0, swatch.Width - 1, swatch.Height - 1);
        if (PanelColor.TryResolve(t, designer.Document.IsDark, out int argb)) {
          using SolidBrush b = new SolidBrush(Color.FromArgb(argb));
          e.Graphics.FillRectangle(b, box);
        }
        e.Graphics.DrawRectangle(PaintCache.Pen(Theme.BorderStrong, 1), box);
      };
      swatch.Click += delegate {
        using ColorDialog dialog = new ColorDialog { FullOpen = true, AnyColor = true };
        if (PanelColor.TryResolve(combo.Text.Trim(), designer.Document.IsDark, out int argb))
          dialog.Color = Color.FromArgb(argb);
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK) {
          combo.Text = PanelColor.ToHex(dialog.Color.ToArgb());
          designer.Commit("Edit " + caption.ToLowerInvariant());
        }
      };
      Controls.Add(swatch);
      rows.Add(swatch);
    }

    private void ToggleRow(string caption, bool value, Action<bool> set) {
      Panel row = new Panel { BackColor = Color.Transparent };
      Label label = new Label { Text = caption, ForeColor = Theme.TextSecondary, AutoSize = false, BackColor = Color.Transparent,
        Font = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, DeviceDpi), TextAlign = ContentAlignment.MiddleLeft };
      ToggleSwitch toggle = new ToggleSwitch { Theme = Theme, SurfaceColor = Theme.Surface, Checked = value, AccessibleName = caption };
      toggle.CheckedChanged += delegate {
        if (suppress)
          return;
        set(toggle.Checked);
        designer.Commit(caption);
      };
      row.Controls.Add(label);
      row.Controls.Add(toggle);
      Add(row, Px(32));
      toggle.Location = new Point(row.Width - toggle.Width, (row.Height - toggle.Height) / 2);
      toggle.Anchor = AnchorStyles.Top | AnchorStyles.Right;
      label.Bounds = new Rectangle(0, 0, row.Width - toggle.Width - Px(8), row.Height);
      Gap();
    }

    private void SegmentRow(string caption, string[] items, int index, Action<int> set) {
      Caption(caption);
      SegmentedControl segments = new SegmentedControl { Theme = Theme, SurfaceColor = Theme.Surface, Items = items,
        SelectedIndex = Math.Max(0, index), AccessibleName = caption };
      segments.SelectedIndexChanged += delegate {
        if (suppress)
          return;
        set(segments.SelectedIndex);
        designer.Commit(caption);
      };
      Add(segments, segments.GetPreferredSize(Size.Empty).Height);
      Gap();
    }

    private void ButtonRow(string caption, string text, Action click, string? buttonText = null) {
      Caption(caption);
      Panel row = new Panel { BackColor = Color.Transparent };
      Label value = new Label { Text = text, ForeColor = Theme.Text, AutoSize = false, BackColor = Color.Transparent,
        AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
        Font = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, DeviceDpi) };
      ModernButton button = new ModernButton { Text = buttonText ?? "Choose…", Theme = Theme, SurfaceColor = Theme.Surface };
      button.Click += delegate { click(); };
      row.Controls.Add(value);
      row.Controls.Add(button);
      Add(row, Px(34));
      Size bs = button.GetPreferredSize(Size.Empty);
      button.Bounds = new Rectangle(row.Width - bs.Width, (row.Height - bs.Height) / 2, bs.Width, bs.Height);
      value.Bounds = new Rectangle(0, 0, row.Width - bs.Width - Px(8), row.Height);
      Gap();
    }

    // ---- Panel ----

    private void BuildDocument(PanelDocument d) {
      Title("Panel", "Click an element to edit it. Drag elements from the left onto the canvas.");
      TextRow("Name", d.Name, t => { if (t.Trim().Length > 0) d.Name = t.Trim().Substring(0, Math.Min(t.Trim().Length, PanelJson.MaxNameLength)); });
      List<string> sizes = new List<string>();
      int current = -1;
      for (int i = 0; i < Sizes.Length; i++) {
        sizes.Add(Sizes[i].Name);
        if (Sizes[i].W == d.Width && Sizes[i].H == d.Height)
          current = i;
      }
      sizes.Add("Other");
      ComboRow("Screen size", current >= 0 ? Sizes[current].Name : "Other", sizes, text => {
        foreach ((string name, int w, int h) in Sizes)
          if (name == text) {
            d.Width = w;
            d.Height = h;
            designer.CanvasResized();
          }
      }, false);
      NumberRow("Width", d.Width, v => { d.Width = (int)v; designer.CanvasResized(); }, PanelDocument.MinCanvas, PanelDocument.MaxCanvas);
      NumberRow("Height", d.Height, v => { d.Height = (int)v; designer.CanvasResized(); }, PanelDocument.MinCanvas, PanelDocument.MaxCanvas);
      SegmentRow("Palette", new[] { "Graphite (dark)", "Paper (light)" }, d.IsDark ? 0 : 1,
        i => d.Palette = i == 0 ? "dark" : "light");
      ColorRow("Background", d.Background, c => d.Background = c ?? "@background", false);
      ButtonRow("Background image", d.BackgroundImage ?? "None", () => designer.ChooseBackgroundImage());
      if (d.BackgroundImage != null)
        ButtonRow("", "Remove the background image", () => { d.BackgroundImage = null; designer.Commit("Remove background"); designer.RebuildProperties(); }, "Remove");
      NumberRow("Snap grid (px)", d.Grid, v => d.Grid = Math.Max(1, (int)v), 1, 256);
      Gap();
      Caption("Elements");
      Label count = new Label { Text = d.Elements.Count + " of at most " + PanelDocument.MaxElements, ForeColor = Theme.TextSecondary,
        AutoSize = false, BackColor = Color.Transparent };
      Add(count, Px(22));
    }

    // ---- Element ----

    private static string TypeTitle(PanelElementType type) {
      switch (type) {
        case PanelElementType.Text: return "Text label";
        case PanelElementType.Value: return "Value";
        case PanelElementType.Bar: return "Bar";
        case PanelElementType.Gauge: return "Gauge";
        case PanelElementType.Graph: return "Graph";
        case PanelElementType.Image: return "Image";
        case PanelElementType.Clock: return "Clock or date";
        default: return "Group box";
      }
    }

    private void BuildElement(PanelElement e) {
      string? note = null;
      if (e.UsesSensor) {
        int index = designer.Document.Elements.IndexOf(e);
        ISensor? bound = designer.Renderer?.SensorOf(index);
        note = e.Sensor == null ? "No sensor chosen yet." :
          bound == null ? "The sensor \"" + e.Sensor + "\" is not on this PC; the element shows a dash." :
          "Shows " + bound.Hardware?.Name + " › " + bound.Name + ".";
      }
      Title(TypeTitle(e.Type), note);
      FourNumbers(e);
      if (e.UsesSensor)
        ButtonRow("Sensor", e.Sensor?.ToString() ?? "None", () => designer.ChooseSensor(e));

      switch (e.Type) {
        case PanelElementType.Text:
          TextRow("Text", e.Text ?? "", t => e.Text = t);
          TextStyle(e, true);
          ColorRow("Text colour", e.Color, c => e.Color = c ?? "@text", false);
          Frame(e);
          break;
        case PanelElementType.Value:
          ValueFormat(e);
          TextStyle(e, true);
          ColorRow("Colour", e.Color, c => e.Color = c ?? "@text", false);
          Thresholds(e);
          Frame(e);
          break;
        case PanelElementType.Bar:
          Range(e);
          NumberRow("Segments (0 for a solid bar)", e.Segments, v => e.Segments = (int)v, 0, 100);
          ToggleRow("Fill upward", e.Vertical, v => e.Vertical = v);
          ColorRow("Lit colour", e.Color, c => e.Color = c ?? "@signal", false);
          ColorRow("Track", e.Fill, c => e.Fill = c, true);
          ColorRow("Border", e.Border, c => e.Border = c, true);
          Thresholds(e);
          break;
        case PanelElementType.Gauge:
          TextRow("Caption", e.Text ?? "", t => e.Text = t.Length == 0 ? null : t);
          Range(e);
          NumberRow("Arc thickness (0 for automatic)", e.Thickness, v => e.Thickness = v, 0, 400);
          ValueFormat(e);
          TextStyle(e, false);
          ColorRow("Arc colour", e.Color, c => e.Color = c ?? "@signal", false);
          ColorRow("Track", e.Fill, c => e.Fill = c, true);
          Thresholds(e);
          break;
        case PanelElementType.Graph:
          TextRow("Caption", e.Text ?? "", t => e.Text = t.Length == 0 ? null : t);
          NumberRow("History (seconds)", e.Seconds, v => e.Seconds = (int)v, 5, PanelDocument.MaxSeconds);
          Range(e, "Min and max equal: the range follows the readings.");
          NumberRow("Line thickness", e.Thickness, v => e.Thickness = v, 0, 40);
          TextStyle(e, false);
          ColorRow("Line colour", e.Color, c => e.Color = c ?? "@signal", false);
          Thresholds(e);
          Frame(e);
          break;
        case PanelElementType.Image:
          ButtonRow("Image (PNG)", e.Image ?? "None", () => designer.ChooseImage(e));
          break;
        case PanelElementType.Clock:
          ComboRow("Format", e.Text ?? "HH:mm", PanelFormat.ClockPresets, t => {
            if (PanelFormat.IsValidClockFormat(t))
              e.Text = t;
          });
          TextStyle(e, true);
          ColorRow("Colour", e.Color, c => e.Color = c ?? "@text", false);
          Frame(e);
          break;
        case PanelElementType.Group:
          TextRow("Title", e.Text ?? "", t => e.Text = t.Length == 0 ? null : t);
          NumberRow("Title size", e.FontSize, v => e.FontSize = v, 4, 200);
          ColorRow("Title colour", e.Color, c => e.Color = c ?? "@caption", false);
          Frame(e);
          break;
      }
      Gap();
      ToggleRow("Hidden", e.Hidden, v => e.Hidden = v);
      ToggleRow("Locked", e.Locked, v => e.Locked = v);
    }

    private void TextStyle(PanelElement e, bool align) {
      ComboRow("Font", e.Font, FontRoles, t => { if (t.Trim().Length > 0 && t.Length <= 64) e.Font = t.Trim(); });
      NumberRow("Font size (px)", e.FontSize, v => e.FontSize = v, 4, 600);
      ToggleRow("Bold", e.Bold, v => e.Bold = v);
      if (align)
        SegmentRow("Align", new[] { "Left", "Centre", "Right" }, Array.IndexOf(Aligns, e.Align), i => e.Align = Aligns[i]);
    }

    private void ValueFormat(PanelElement e) {
      ComboRow("Decimals", e.Decimals < 0 ? "auto" : e.Decimals.ToString(CultureInfo.InvariantCulture), Decimals,
        t => e.Decimals = t == "auto" ? -1 : int.Parse(t, CultureInfo.InvariantCulture), false);
      ComboRow("Unit", e.Unit, Units, t => { if (t.Length <= 16) e.Unit = t.Length == 0 ? "none" : t; });
    }

    private void Range(PanelElement e, string? note = null) {
      Caption(note == null ? "Scale (in the sensor's unit, °C for temperatures)" : note);
      int w = (RowWidth - Px(8)) / 2;
      ModernTextField Make(float value, Action<float> set, int index, string name) {
        ModernTextField f = new ModernTextField { Theme = Theme, SurfaceColor = Theme.Surface, Text = Format(value),
          LogicalWidth = w * 96f / DeviceDpi, AccessibleName = name };
        f.TextChanged += delegate {
          if (!suppress && TryNumber(f.Text, out float v)) {
            set(Math.Clamp(v, -1e9f, 1e9f));
            designer.LiveChange(false);
          }
        };
        f.Leave += delegate { designer.Commit("Edit " + name); };
        f.Location = new Point(Px(16) + index * (w + Px(8)), y);
        f.Size = new Size(w, Px(32));
        Controls.Add(f);
        rows.Add(f);
        return f;
      }
      Make(e.Min, v => e.Min = v, 0, "minimum");
      Make(e.Max, v => e.Max = v, 1, "maximum");
      y += Px(32);
      Gap();
    }

    private void Thresholds(PanelElement e) {
      TextRow("Colour thresholds (sensor unit)", PanelColor.FormatThresholds(e.Thresholds), t => {
        if (PanelColor.TryParseThresholds(t, out List<PanelThreshold> list, out _))
          e.Thresholds = list;
      }, "70 @warm; 85 @hot");
      Label hint = new Label {
        Text = "A number and a colour each; the last one reached wins. \"<20 @hot\" warns below.",
        ForeColor = Theme.TextTertiary, AutoSize = false, BackColor = Color.Transparent,
        Font = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, DeviceDpi)
      };
      y -= Px(8);
      Size size = TextRenderer.MeasureText(hint.Text, hint.Font, new Size(RowWidth, int.MaxValue), TextFormatFlags.WordBreak);
      Add(hint, size.Height + Px(2));
      Gap();
    }

    private void Frame(PanelElement e) {
      ColorRow("Fill", e.Fill, c => e.Fill = c, true);
      ColorRow("Border", e.Border, c => e.Border = c, true);
    }

    // ---- Several ----

    private void BuildMany(List<PanelElement> selection) {
      Title(selection.Count + " elements", "Align them with the Align menu, move them together on the canvas, " +
        "or set a colour for all of them.");
      ColorRow("Colour of all", selection[0].Color, c => {
        if (c != null)
          foreach (PanelElement e in selection)
            e.Color = c;
      }, false);
      ToggleRow("Hidden", selection.TrueForAll(e => e.Hidden), v => selection.ForEach(e => e.Hidden = v));
      ToggleRow("Locked", selection.TrueForAll(e => e.Locked), v => selection.ForEach(e => e.Locked = v));
    }

    protected override void OnPaintBackground(PaintEventArgs e) {
      e.Graphics.Clear(Theme.Surface);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        captionFont?.Dispose();
        titleFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }
}
