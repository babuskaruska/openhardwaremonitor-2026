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
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The category list left of the settings. The selected entry sits on a
  /// surface chip with an ink tick, which glides to a new entry like the tab
  /// indicator of the navigation bar. While searching, each entry shows how
  /// many of its settings match, and entries without matches recede.
  /// Up and Down move through the categories, Enter goes into the settings.
  /// </summary>
  internal sealed class SettingsRail : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;

    private readonly SettingsPanel panel;
    private readonly AnimatedValue indicator;
    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? font, selectedFont, countFont;
    private int hover = -1;
    private int scroll;

    public SettingsRail(SettingsPanel panel) {
      this.panel = panel;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
      TabStop = true;
      AccessibleName = "Settings categories";
      AccessibleRole = AccessibleRole.List;
      indicator = new AnimatedValue(this, Motion.Short, Easing.Spring);
    }

    public event EventHandler<SettingsCategory>? Picked;
    public event EventHandler? EnterPressed;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        Invalidate();
      }
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private int ItemHeight {
      get { return (int)Math.Round(S(34)); }
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && font != null)
        return;
      font?.Dispose();
      selectedFont?.Dispose();
      countFont?.Dispose();
      fontDpi = DeviceDpi;
      font = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, DeviceDpi);
      selectedFont = Theme.CreateFont(Theme.SemiboldFamily, 9.5f, FontStyle.Regular, DeviceDpi);
      countFont = Theme.FigureFont(DeviceDpi, 8.5f);
    }

    private int SelectedIndex {
      get { return panel.SelectedCategory?.Index ?? -1; }
    }

    internal void NotifySelection(int index) {
      if (IsHandleCreated)
        AccessibilityNotifyClients(AccessibleEvents.Selection, index);
      EnsureVisible(index);
    }

    private Rectangle ItemBounds(int index) {
      return new Rectangle(0, index * ItemHeight - scroll, Width, ItemHeight);
    }

    private int IndexAt(Point point) {
      if (point.X < 0 || point.X >= Width)
        return -1;
      int index = (point.Y + scroll) / ItemHeight;
      return point.Y + scroll < 0 || index >= panel.Categories.Count ? -1 : index;
    }

    private int MaxScroll {
      get { return Math.Max(0, panel.Categories.Count * ItemHeight - Height); }
    }

    private void EnsureVisible(int index) {
      if (index < 0)
        return;
      int top = index * ItemHeight;
      if (top < scroll)
        scroll = top;
      else if (top + ItemHeight > scroll + Height)
        scroll = top + ItemHeight - Height;
      scroll = Math.Max(0, Math.Min(MaxScroll, scroll));
      Invalidate();
    }

    protected override void OnResize(EventArgs e) {
      base.OnResize(e);
      scroll = Math.Max(0, Math.Min(MaxScroll, scroll));
    }

    protected override void OnMouseWheel(MouseEventArgs e) {
      base.OnMouseWheel(e);
      int next = Math.Max(0, Math.Min(MaxScroll, scroll - Math.Sign(e.Delta) * ItemHeight * 2));
      if (next != scroll) {
        scroll = next;
        Invalidate();
      }
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      int index = IndexAt(e.Location);
      if (index != hover) {
        hover = index;
        Cursor = index >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
      }
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      if (hover >= 0) {
        hover = -1;
        Invalidate();
      }
    }

    protected override void OnMouseDown(MouseEventArgs e) {
      base.OnMouseDown(e);
      if (e.Button != MouseButtons.Left)
        return;
      int index = IndexAt(e.Location);
      if (index >= 0)
        Picked?.Invoke(this, panel.Categories[index]);
    }

    protected override bool IsInputKey(Keys keyData) {
      switch (keyData & Keys.KeyCode) {
        case Keys.Up:
        case Keys.Down:
        case Keys.Home:
        case Keys.End:
        case Keys.PageUp:
        case Keys.PageDown:
          return true;
      }
      return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      int count = panel.Categories.Count;
      if (count == 0)
        return;
      int index = SelectedIndex;
      int next = index;
      switch (e.KeyCode) {
        case Keys.Up: next = index <= 0 ? 0 : index - 1; break;
        case Keys.Down: next = Math.Min(count - 1, index + 1); break;
        case Keys.Home:
        case Keys.PageUp: next = 0; break;
        case Keys.End:
        case Keys.PageDown: next = count - 1; break;
        case Keys.Enter:
        case Keys.Right:
          e.Handled = true;
          EnterPressed?.Invoke(this, EventArgs.Empty);
          return;
        default:
          return;
      }
      e.Handled = true;
      if (next != index && next >= 0)
        Picked?.Invoke(this, panel.Categories[next]);
    }

    protected override void OnGotFocus(EventArgs e) {
      base.OnGotFocus(e);
      Invalidate();
    }

    protected override void OnLostFocus(EventArgs e) {
      base.OnLostFocus(e);
      Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.HighQuality;
      IReadOnlyList<SettingsCategory> categories = panel.Categories;
      int selected = SelectedIndex;
      bool searching = panel.IsSearching;
      float radius = S(Theme.RadiusControl);

      // The chip of the selected entry glides between entries.
      if (selected >= 0) {
        indicator.Set(selected * ItemHeight);
        RectangleF chip = new RectangleF(0.5f, indicator.Value - scroll + S(1) + 0.5f, Width - 1f, ItemHeight - S(2) - 1f);
        using (GraphicsPath path = Theme.RoundedRect(chip, radius)) {
          g.FillPath(PaintCache.Brush(theme.Surface), path);
          g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), path);
        }
        using (GraphicsPath tick = Theme.RoundedRect(new RectangleF(chip.X + S(1), chip.Y + chip.Height / 2 - S(8),
          S(2.5f), S(16)), S(1.25f)))
          g.FillPath(PaintCache.Brush(theme.Accent), tick);
        if (Focused && ShowFocusCues) {
          RectangleF ring = RectangleF.Inflate(chip, S(1.5f), S(1.5f));
          using (GraphicsPath path = Theme.RoundedRect(ring, radius + S(1.5f)))
            g.DrawPath(PaintCache.Pen(theme.Accent, Math.Max(1f, S(1.5f))), path);
        }
      }

      for (int i = 0; i < categories.Count; i++) {
        SettingsCategory category = categories[i];
        Rectangle bounds = ItemBounds(i);
        if (bounds.Bottom < 0 || bounds.Top > Height)
          continue;
        bool isSelected = i == selected;
        bool dim = searching && category.MatchCount == 0;
        if (i == hover && !isSelected) {
          RectangleF chip = new RectangleF(0.5f, bounds.Y + S(1) + 0.5f, Width - 1f, bounds.Height - S(2) - 1f);
          using (GraphicsPath path = Theme.RoundedRect(chip, radius))
            g.FillPath(PaintCache.Brush(Theme.Blend(theme.Background, theme.SurfaceSunken, 0.7f)), path);
        }
        Color ink = isSelected ? theme.Text : dim ? theme.TextTertiary : theme.TextSecondary;
        float glyph = S(16);
        ModernIcons.DrawSettingsGlyph(g, category.Glyph,
          new RectangleF(S(12), bounds.Y + (bounds.Height - glyph) / 2f, glyph, glyph), ink);
        int textLeft = (int)S(40);
        int right = (int)S(10);
        if (searching && category.MatchCount > 0) {
          string count = category.MatchCount.ToString(CultureInfo.CurrentCulture);
          Size size = TextRenderer.MeasureText(count, countFont!, Size.Empty, Flags);
          TextRenderer.DrawText(g, count, countFont!,
            new Point(Width - right - size.Width, bounds.Y + (bounds.Height - size.Height) / 2), theme.TextSecondary, Flags);
          right += size.Width + (int)S(8);
        }
        Font itemFont = isSelected ? selectedFont! : font!;
        TextRenderer.DrawText(g, category.Title, itemFont,
          new Rectangle(textLeft, bounds.Y, Math.Max(10, Width - textLeft - right), bounds.Height), ink,
          Flags | TextFormatFlags.VerticalCenter);
      }

      // A hairline fade at the bottom when the list continues.
      if (scroll < MaxScroll)
        g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), 0, Height - 1, Width, Height - 1);
    }

    protected override AccessibleObject CreateAccessibilityInstance() {
      return new RailAccessible(this);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        font?.Dispose();
        selectedFont?.Dispose();
        countFont?.Dispose();
      }
      base.Dispose(disposing);
    }

    /// <summary>Each category is a list item for screen readers.</summary>
    private sealed class RailAccessible : ControlAccessibleObject {

      private readonly SettingsRail rail;

      public RailAccessible(SettingsRail rail) : base(rail) {
        this.rail = rail;
      }

      public override AccessibleRole Role {
        get { return AccessibleRole.List; }
      }

      public override int GetChildCount() {
        return rail.panel.Categories.Count;
      }

      public override AccessibleObject? GetChild(int index) {
        return index >= 0 && index < rail.panel.Categories.Count ? new ItemAccessible(rail, index) : null;
      }

      public override AccessibleObject? GetSelected() {
        int index = rail.SelectedIndex;
        return index >= 0 ? new ItemAccessible(rail, index) : null;
      }

      public override AccessibleObject? GetFocused() {
        return rail.Focused ? GetSelected() : null;
      }
    }

    private sealed class ItemAccessible : AccessibleObject {

      private readonly SettingsRail rail;
      private readonly int index;

      public ItemAccessible(SettingsRail rail, int index) {
        this.rail = rail;
        this.index = index;
      }

      private SettingsCategory Category {
        get { return rail.panel.Categories[index]; }
      }

      public override string? Name {
        get { return Category.Title; }
      }

      public override string? Description {
        get { return Category.Description; }
      }

      public override AccessibleRole Role {
        get { return AccessibleRole.ListItem; }
      }

      public override AccessibleObject? Parent {
        get { return rail.AccessibilityObject; }
      }

      public override AccessibleStates State {
        get {
          AccessibleStates state = AccessibleStates.Selectable | AccessibleStates.Focusable;
          if (index == rail.SelectedIndex) {
            state |= AccessibleStates.Selected;
            if (rail.Focused)
              state |= AccessibleStates.Focused;
          }
          return state;
        }
      }

      public override Rectangle Bounds {
        get { return rail.RectangleToScreen(rail.ItemBounds(index)); }
      }

      public override string DefaultAction {
        get { return "Open"; }
      }

      public override void DoDefaultAction() {
        rail.Picked?.Invoke(rail, Category);
      }

      public override void Select(AccessibleSelection flags) {
        if ((flags & (AccessibleSelection.TakeSelection | AccessibleSelection.AddSelection)) != 0)
          DoDefaultAction();
        if ((flags & AccessibleSelection.TakeFocus) != 0)
          rail.Focus();
      }
    }
  }

  /// <summary>
  /// The search field over the rail: a sunken well with a magnifier, a
  /// placeholder and a clear button. Down or Enter moves into the results.
  /// </summary>
  internal sealed class SettingsSearchBox : ModernControl {

    private readonly SearchTextBox box;
    private bool clearHover;

    public SettingsSearchBox() {
      // The placeholder is painted by this control: the text box only shows
      // while it has the cursor or text, which also keeps renders honest.
      box = new SearchTextBox {
        BorderStyle = BorderStyle.None,
        AccessibleName = "Search settings",
        TabIndex = 0,
        Visible = false
      };
      box.TextChanged += delegate {
        Invalidate();
        SearchChanged?.Invoke(this, EventArgs.Empty);
      };
      box.GotFocus += delegate { Invalidate(); };
      box.LostFocus += delegate {
        UpdateBoxVisible();
        Invalidate();
      };
      box.KeyDown += delegate(object? sender, KeyEventArgs e) {
        if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Enter) {
          e.Handled = e.SuppressKeyPress = true;
          NavigateOut?.Invoke(this, e.KeyCode);
        }
      };
      Controls.Add(box);
      Cursor = Cursors.IBeam;
      TabStop = true;
      AccessibleRole = AccessibleRole.Grouping;
      AccessibleName = "Search settings";
    }

    public event EventHandler? SearchChanged;

    /// <summary>Down or Enter in the field: the panel moves the focus.</summary>
    public event EventHandler<Keys>? NavigateOut;

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text {
      get { return box.Text; }
      set {
        box.Text = value ?? "";
        UpdateBoxVisible();
      }
    }

    private void UpdateBoxVisible() {
      bool visible = box.Focused || box.Text.Length > 0;
      if (box.Visible != visible)
        box.Visible = visible;
    }

    public void FocusText() {
      box.Visible = true;
      box.Focus();
      box.SelectAll();
    }

    protected override void OnGotFocus(EventArgs e) {
      base.OnGotFocus(e);
      // Tab lands on the control; the cursor belongs in the text box.
      FocusText();
    }

    private Font? hintFont;
    private int hintDpi;

    private Font HintFont {
      get {
        if (hintFont == null || hintDpi != DeviceDpi) {
          hintFont?.Dispose();
          hintDpi = DeviceDpi;
          hintFont = Theme.CaptionFont(DeviceDpi, 7f);
        }
        return hintFont;
      }
    }

    private Font? boxFont;

    protected override void OnFontsChanged() {
      Font? previous = boxFont;
      boxFont = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, DeviceDpi);
      box.Font = boxFont;
      previous?.Dispose();
      PerformLayout();
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        hintFont?.Dispose();
        boxFont?.Dispose();
      }
      base.Dispose(disposing);
    }

    private RectangleF ClearBounds {
      get {
        float size = S(20);
        return new RectangleF(Width - S(7) - size, (Height - size) / 2f, size, size);
      }
    }

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      _ = RegularFont; // creates the box font for this DPI
      int left = (int)Math.Round(S(34));
      int right = (int)Math.Round(S(30));
      int height = box.PreferredHeight;
      box.Bounds = new Rectangle(left, (Height - height) / 2, Math.Max(10, Width - left - right), height);
    }

    protected override void OnMouseDown(MouseEventArgs e) {
      base.OnMouseDown(e);
      if (box.Text.Length > 0 && ClearBounds.Contains(e.Location))
        box.Text = "";
      FocusText();
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      bool over = box.Text.Length > 0 && ClearBounds.Contains(e.Location);
      if (over != clearHover) {
        clearHover = over;
        Cursor = over ? Cursors.Hand : Cursors.IBeam;
        Invalidate();
      }
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      PaintBackground(g);
      box.BackColor = Theme.SurfaceSunken;
      box.ForeColor = Theme.Text;
      RectangleF bounds = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      bool focused = box.Focused;
      Color border = focused ? Theme.Accent
        : ColorMath.Lerp(Theme.BorderStrong, Theme.Blend(Theme.BorderStrong, Theme.Text, 0.3f), Hover.Value);
      using (GraphicsPath path = Theme.RoundedRect(bounds, S(Theme.RadiusControl))) {
        g.FillPath(PaintCache.Brush(Theme.SurfaceSunken), path);
        g.DrawPath(PaintCache.Pen(border, Math.Max(1f, S(focused ? 1.5f : 1))), path);
      }
      float glyph = S(16);
      ModernIcons.DrawSettingsGlyph(g, SettingsGlyph.Search,
        new RectangleF(S(11), (Height - glyph) / 2f, glyph, glyph), Theme.TextTertiary);
      if (!box.Visible) {
        // Placeholder, with the shortcut on the right.
        string hint = "CTRL+F";
        Size hintSize = TextRenderer.MeasureText(hint, HintFont, Size.Empty, TextFlags);
        int hintLeft = Width - (int)S(10) - hintSize.Width;
        bool showHint = hintLeft > S(140);
        TextRenderer.DrawText(g, "Search settings", RegularFont,
          new Rectangle((int)S(34), 0, Math.Max(10, (showHint ? hintLeft : Width) - (int)S(40)), Height),
          Theme.TextTertiary, TextFlags | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        if (showHint)
          TextRenderer.DrawText(g, hint, HintFont, new Point(hintLeft, (Height - hintSize.Height) / 2),
            Theme.TextTertiary, TextFlags);
      }
      if (box.Text.Length > 0) {
        RectangleF clear = ClearBounds;
        if (clearHover)
          g.FillEllipse(PaintCache.Brush(Theme.Blend(Theme.SurfaceSunken, Theme.Text, 0.1f)), clear);
        float c = clear.Width / 2f, r = S(3.5f);
        using (Pen pen = new Pen(Theme.TextSecondary, Math.Max(1f, S(1.35f)))) {
          pen.StartCap = pen.EndCap = LineCap.Round;
          g.DrawLine(pen, clear.X + c - r, clear.Y + c - r, clear.X + c + r, clear.Y + c + r);
          g.DrawLine(pen, clear.X + c + r, clear.Y + c - r, clear.X + c - r, clear.Y + c + r);
        }
      }
    }

    /// <summary>Ctrl+Backspace deletes a word, as in other Windows search boxes.</summary>
    private sealed class SearchTextBox : TextBox {
      protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
        if (keyData == (Keys.Control | Keys.Back)) {
          int caret = SelectionStart;
          string text = Text;
          int start = caret;
          while (start > 0 && char.IsWhiteSpace(text[start - 1]))
            start--;
          while (start > 0 && !char.IsWhiteSpace(text[start - 1]))
            start--;
          Text = text.Substring(0, start) + text.Substring(caret);
          SelectionStart = start;
          return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
      }
    }
  }

  /// <summary>
  /// The rail folded into a button for narrow windows: the category's glyph
  /// and name with a chevron; it opens a menu of the categories.
  /// </summary>
  internal sealed class SettingsCategoryPicker : ModernControl {

    private readonly SettingsPanel panel;

    public SettingsCategoryPicker(SettingsPanel panel) {
      this.panel = panel;
      Cursor = Cursors.Hand;
      AccessibleRole = AccessibleRole.ButtonDropDown;
      AccessibleName = "Settings category";
    }

    private string Caption {
      get { return panel.IsSearching ? "All categories" : panel.SelectedCategory?.Title ?? "Settings"; }
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      PaintBackground(g);
      AccessibleDescription = Caption;
      float h = Hover.Value;
      RectangleF bounds = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      Color fill = ColorMath.Lerp(Theme.Surface, Theme.SurfaceSunken, h);
      Color border = ColorMath.Lerp(Theme.BorderStrong, Theme.Blend(Theme.BorderStrong, Theme.Text, 0.35f), h);
      using (GraphicsPath path = Theme.RoundedRect(bounds, S(Theme.RadiusControl))) {
        g.FillPath(PaintCache.Brush(fill), path);
        g.DrawPath(PaintCache.Pen(border, Math.Max(1f, S(1))), path);
      }
      float glyph = S(16);
      SettingsCategory? category = panel.SelectedCategory;
      ModernIcons.DrawSettingsGlyph(g, panel.IsSearching ? SettingsGlyph.Search : category?.Glyph ?? SettingsGlyph.General,
        new RectangleF(S(11), (Height - glyph) / 2f, glyph, glyph), Theme.Text);
      int left = (int)S(36), right = (int)S(30);
      TextRenderer.DrawText(g, Caption, SemiboldFont, new Rectangle(left, 0, Math.Max(10, Width - left - right), Height),
        Theme.Text, TextFlags | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
      // Chevron.
      float cx = Width - S(16), cy = Height / 2f;
      using (Pen pen = new Pen(Theme.TextSecondary, Math.Max(1f, S(1.35f)))) {
        pen.StartCap = pen.EndCap = LineCap.Round;
        pen.LineJoin = LineJoin.Round;
        g.DrawLines(pen, new[] { new PointF(cx - S(4), cy - S(2)), new PointF(cx, cy + S(2)), new PointF(cx + S(4), cy - S(2)) });
      }
      DrawFocusRing(g, bounds, S(Theme.RadiusControl));
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location))
        ShowMenu();
    }

    protected override bool IsInputKey(Keys keyData) {
      return (keyData & Keys.KeyCode) == Keys.Down || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down ||
        (e.KeyCode == Keys.F4)) {
        e.Handled = true;
        ShowMenu();
      }
    }

    private void ShowMenu() {
      ContextMenuStrip menu = new ContextMenuStrip();
      foreach (SettingsCategory category in panel.Categories) {
        SettingsCategory item = category;
        ToolStripMenuItem entry = new ToolStripMenuItem(category.Title,
          ModernIcons.SettingsGlyphImage(category.Glyph, Theme.Text, DeviceDpi)) {
          Checked = category == panel.SelectedCategory
        };
        entry.Click += delegate { panel.Select(item); };
        menu.Items.Add(entry);
      }
      menu.Closed += delegate {
        BeginInvoke((Action)delegate {
          foreach (ToolStripItem i in menu.Items)
            i.Image?.Dispose();
          menu.Dispose();
        });
      };
      menu.Show(this, new Point(0, Height + (int)S(4)));
    }
  }

  /// <summary>The selected category's title and description, with "Reset to defaults".</summary>
  internal sealed class SettingsCategoryHeader : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private readonly ModernButton reset;
    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? titleFont, descriptionFont;
    private string title = "";
    private string description = "";

    public SettingsCategoryHeader() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      reset = new ModernButton { Text = "Reset to defaults", Kind = ButtonKind.Subtle, Visible = false };
      reset.Click += delegate { ResetClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(reset);
      AccessibleRole = AccessibleRole.Grouping;
    }

    public event EventHandler? ResetClicked;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        reset.Theme = theme;
        reset.SurfaceColor = theme.Background;
        Invalidate();
      }
    }

    public void Set(string title, string description, bool canReset) {
      this.title = title;
      this.description = description;
      AccessibleName = title;
      AccessibleDescription = description;
      reset.Visible = canReset;
      reset.AccessibleName = "Reset " + title + " to defaults";
      PerformLayout();
      Invalidate();
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      titleFont?.Dispose();
      descriptionFont?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.HeadingFamily, 17f, FontStyle.Regular, DeviceDpi);
      descriptionFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
    }

    private int ButtonWidth {
      get { return reset.Visible ? reset.GetPreferredSize(Size.Empty).Width + (int)S(16) : 0; }
    }

    public int MeasureHeight(int width) {
      EnsureFonts();
      int textWidth = Math.Max(100, width - ButtonWidth);
      int height = titleFont!.Height + (int)S(4);
      if (description.Length > 0)
        height += TextRenderer.MeasureText(description, descriptionFont!, new Size(textWidth, int.MaxValue),
          Flags | TextFormatFlags.WordBreak).Height;
      return Math.Max(height, reset.Visible ? reset.GetPreferredSize(Size.Empty).Height : 0);
    }

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      EnsureFonts();
      Size size = reset.GetPreferredSize(Size.Empty);
      // Level with the title.
      reset.Bounds = new Rectangle(Width - size.Width, Math.Max(0, (titleFont!.Height - size.Height) / 2),
        size.Width, size.Height);
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      int textWidth = Math.Max(100, Width - ButtonWidth);
      TextRenderer.DrawText(g, title, titleFont!, new Rectangle(0, 0, textWidth, titleFont!.Height),
        theme.Text, Flags | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
      if (description.Length > 0)
        TextRenderer.DrawText(g, description, descriptionFont!,
          new Rectangle(0, titleFont.Height + (int)S(4), textWidth, Height), theme.TextSecondary,
          Flags | TextFormatFlags.WordBreak);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        titleFont?.Dispose();
        descriptionFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }

  /// <summary>
  /// A bar above the settings for something that waits on the user, such as
  /// a restart: a warm lamp, a sentence and one action.
  /// </summary>
  internal sealed class SettingsNotice : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private readonly ModernButton action;
    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? font;

    public SettingsNotice() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      action = new ModernButton { Text = "Restart now", Kind = ButtonKind.Primary };
      action.Click += delegate { ActionClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(action);
      AccessibleRole = AccessibleRole.Alert;
    }

    public event EventHandler? ActionClicked;

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text {
      get { return base.Text; }
      set {
        base.Text = value;
        AccessibleName = value;
        Invalidate();
      }
    }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        action.Theme = theme;
        action.SurfaceColor = theme.Surface;
        Invalidate();
      }
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && font != null)
        return;
      font?.Dispose();
      fontDpi = DeviceDpi;
      font = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, DeviceDpi);
    }

    private int TextWidth(int width) {
      return Math.Max(80, width - (int)S(16 + 22 + 16 + 16) - action.GetPreferredSize(Size.Empty).Width);
    }

    public int MeasureHeight(int width) {
      EnsureFonts();
      int text = TextRenderer.MeasureText(Text, font!, new Size(TextWidth(width), int.MaxValue),
        Flags | TextFormatFlags.WordBreak).Height;
      return Math.Max(text, action.GetPreferredSize(Size.Empty).Height) + (int)S(20);
    }

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      Size size = action.GetPreferredSize(Size.Empty);
      action.Bounds = new Rectangle(Width - size.Width - (int)S(12), (Height - size.Height) / 2, size.Width, size.Height);
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      RectangleF card = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      using (GraphicsPath path = Theme.RoundedRect(card, S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(theme.Surface), path);
        g.DrawPath(PaintCache.Pen(theme.Warm, Math.Max(1f, S(1))), path);
      }
      float lamp = S(8);
      g.FillEllipse(PaintCache.Brush(theme.Warm), S(18), (Height - lamp) / 2f, lamp, lamp);
      int width = TextWidth(Width);
      Size size = TextRenderer.MeasureText(Text, font!, new Size(width, int.MaxValue), Flags | TextFormatFlags.WordBreak);
      TextRenderer.DrawText(g, Text, font!, new Rectangle((int)S(38), (Height - size.Height) / 2, width, size.Height),
        theme.Text, Flags | TextFormatFlags.WordBreak);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        font?.Dispose();
      base.Dispose(disposing);
    }
  }
}
