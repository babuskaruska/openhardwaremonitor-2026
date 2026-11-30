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
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// A row of choices drawn by the subclass, chosen by click or the arrow
  /// keys, for the Appearance pickers (accent swatches, style and profile
  /// thumbnails).
  /// </summary>
  public abstract class ChoiceStrip : ModernControl {

    private int selectedIndex = -1;
    private int hoverIndex = -1;

    public event EventHandler? SelectedIndexChanged;

    protected abstract int Count { get; }
    protected abstract Size ItemSize { get; }
    protected virtual float ItemGap {
      get { return S(8); }
    }

    public int SelectedIndex {
      get { return selectedIndex; }
      set {
        if (value == selectedIndex)
          return;
        selectedIndex = value;
        AccessibleDescription = value >= 0 && value < Count ? ItemName(value) : null;
        Invalidate();
      }
    }

    protected int HoverIndex {
      get { return hoverIndex; }
    }

    protected abstract string ItemName(int index);
    protected abstract void DrawItem(Graphics g, int index, Rectangle bounds, bool selected, bool hover);

    protected Rectangle ItemBounds(int index) {
      Size size = ItemSize;
      return new Rectangle((int)Math.Round(S(3) + index * (size.Width + ItemGap)), (int)Math.Round(S(3)),
        size.Width, size.Height);
    }

    public override Size GetPreferredSize(Size proposedSize) {
      Size size = ItemSize;
      return new Size((int)Math.Ceiling(S(6) + Count * size.Width + Math.Max(0, Count - 1) * ItemGap),
        (int)Math.Ceiling(S(6) + size.Height));
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      PaintBackground(g);
      for (int i = 0; i < Count; i++)
        DrawItem(g, i, ItemBounds(i), i == selectedIndex, i == hoverIndex);
      if (selectedIndex >= 0 && selectedIndex < Count)
        DrawFocusRing(g, ItemBounds(selectedIndex), S(Theme.RadiusControl));
    }

    private int HitTest(Point location) {
      for (int i = 0; i < Count; i++)
        if (ItemBounds(i).Contains(location))
          return i;
      return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      int index = HitTest(e.Location);
      if (index != hoverIndex) {
        hoverIndex = index;
        Invalidate();
      }
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      hoverIndex = -1;
      Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (e.Button == MouseButtons.Left && Enabled) {
        int index = HitTest(e.Location);
        if (index >= 0)
          Choose(index);
      }
    }

    private void Choose(int index) {
      if (index == selectedIndex)
        return;
      SelectedIndex = index;
      SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override bool IsInputKey(Keys keyData) {
      return keyData == Keys.Left || keyData == Keys.Right || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (e.KeyCode == Keys.Left && selectedIndex > 0) {
        Choose(selectedIndex - 1);
        e.Handled = true;
      } else if (e.KeyCode == Keys.Right && selectedIndex < Count - 1) {
        Choose(selectedIndex + 1);
        e.Handled = true;
      }
    }
  }

  /// <summary>The accent swatches, each in the nominal colour it gives in the current colour mode.</summary>
  public sealed class AccentPicker : ChoiceStrip {

    public AccentPicker() {
      AccessibleRole = AccessibleRole.List;
      AccessibleName = Tr("Accent");
    }

    protected override int Count {
      get { return ThemePalette.AccentNames.Length; }
    }

    protected override Size ItemSize {
      get { return new Size((int)Math.Round(S(28)), (int)Math.Round(S(28))); }
    }

    protected override float ItemGap {
      get { return S(6); }
    }

    protected override string ItemName(int index) {
      return ThemePalette.AccentNames[index];
    }

    protected override void DrawItem(Graphics g, int index, Rectangle bounds, bool selected, bool hover) {
      Color swatch = ThemePalette.SignalFor(Theme.IsDark, (AccentColor)index);
      RectangleF r = RectangleF.Inflate(bounds, -S(4), -S(4));
      if (selected || hover) {
        RectangleF ring = RectangleF.Inflate(bounds, -S(1), -S(1));
        g.DrawEllipse(PaintCache.Pen(selected ? Theme.Text : Theme.BorderStrong, Math.Max(1f, S(1.5f))), ring);
      }
      g.FillEllipse(PaintCache.Brush(swatch), r);
    }
  }

  /// <summary>
  /// Small renders of the overview, one per choice: a style in the current
  /// accent, or a profile in its own style and accent with its module
  /// arrangement. Each preview is drawn from the theme tokens only, so it
  /// shows exactly the colours the choice gives.
  /// </summary>
  public sealed class PreviewPicker : ChoiceStrip {

    public sealed class Item {
      public Item(string name, Func<Theme> theme, LayoutSpec layout) {
        Name = name;
        Theme = theme;
        Layout = layout;
      }

      public string Name { get; }
      public Func<Theme> Theme { get; }
      public LayoutSpec Layout { get; }
    }

    private readonly List<Item> items = new List<Item>();
    private readonly List<Bitmap?> previews = new List<Bitmap?>();
    private int previewDpi;
    private Font? nameFont;

    public PreviewPicker() {
      AccessibleRole = AccessibleRole.List;
    }

    public void SetItems(IEnumerable<Item> choices) {
      items.Clear();
      items.AddRange(choices);
      DiscardPreviews();
      Invalidate();
    }

    /// <summary>Renders the previews again, after the accent or colour mode they show changed.</summary>
    public void RefreshPreviews() {
      DiscardPreviews();
      Invalidate();
    }

    protected override int Count {
      get { return items.Count; }
    }

    private Size PreviewSize {
      get { return new Size((int)Math.Round(S(88)), (int)Math.Round(S(56))); }
    }

    protected override Size ItemSize {
      get {
        Size preview = PreviewSize;
        return new Size(preview.Width, preview.Height + (int)Math.Round(S(20)));
      }
    }

    protected override string ItemName(int index) {
      return items[index].Name;
    }

    private void DiscardPreviews() {
      foreach (Bitmap? bitmap in previews)
        bitmap?.Dispose();
      previews.Clear();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      DiscardPreviews();
      nameFont?.Dispose();
      nameFont = null;
    }

    protected override void DrawItem(Graphics g, int index, Rectangle bounds, bool selected, bool hover) {
      if (previewDpi != DeviceDpi) {
        DiscardPreviews();
        previewDpi = DeviceDpi;
      }
      while (previews.Count < items.Count)
        previews.Add(null);
      Size size = PreviewSize;
      Bitmap preview = previews[index] ??= Render(items[index], size, DeviceDpi);
      Rectangle frame = new Rectangle(bounds.X, bounds.Y, size.Width, size.Height);
      g.DrawImage(preview, frame);
      using (GraphicsPath path = Theme.RoundedRect(new RectangleF(frame.X + 0.5f, frame.Y + 0.5f,
        frame.Width - 1, frame.Height - 1), S(Theme.RadiusControl)))
        g.DrawPath(PaintCache.Pen(selected ? Theme.Text : hover ? Theme.BorderStrong : Theme.Border,
          Math.Max(1f, S(selected ? 2f : 1f))), path);
      nameFont ??= Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, DeviceDpi);
      TextRenderer.DrawText(g, items[index].Name, selected ? SemiboldFont : nameFont,
        new Rectangle(bounds.X - (int)S(4), frame.Bottom + (int)S(3), bounds.Width + (int)S(8), (int)S(16)),
        selected ? Theme.Text : Theme.TextSecondary,
        TextFlags | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
    }

    /// <summary>A miniature overview: header, then modules in the layout's order, width and folding.</summary>
    internal static Bitmap Render(Item item, Size size, int dpi) {
      Theme t = item.Theme();
      Bitmap bitmap = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height));
      float k = dpi / 96f;
      ThemePalette p = ThemePalette.Create(t.IsDark, t.Style, t.AccentColor);
      float gap = Math.Max(1.5f, p.Gutter / 12f * 3f * k);
      float margin = Math.Max(2f, p.PageMargin / 24f * 5f * k);
      bool borders = t.Style != ThemeStyle.Minimal;
      using (Graphics g = Graphics.FromImage(bitmap)) {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(t.Background);
        // The header: a title bar and a caption.
        g.FillRectangle(PaintCache.Brush(t.Text), margin, 5 * k, 26 * k, 3 * k);
        g.FillRectangle(PaintCache.Brush(t.TextTertiary), margin, 10 * k, 16 * k, 1.5f * k);
        g.FillRectangle(PaintCache.Brush(t.Signal), size.Width - margin - 10 * k, 5 * k, 10 * k, 4 * k);

        const int columns = 3;
        float top = 15 * k;
        float width = (size.Width - 2 * margin - (columns - 1) * gap) / columns;
        float[] heights = new float[columns];
        int shown = 0;
        foreach (LayoutEntry entry in item.Layout.Entries) {
          if (entry.Hidden || entry.Key == ModuleKeys.GameLab && item.Layout.Find(ModuleKeys.Gpu) == null)
            continue;
          if (shown++ >= 7)
            break;
          bool folded = item.Layout.Fold == FoldMode.Always ||
            (item.Layout.Fold == FoldMode.Auto && shown > 5);
          float h = (folded ? 9 : t.Style == ThemeStyle.Professional ? 15 : 18) * k;
          bool wide = entry.Wide;
          int column = 0;
          float y;
          if (wide) {
            column = heights[0] <= heights[1] ? 0 : 1;
            y = Math.Max(heights[column], heights[column + 1]);
            heights[column] = heights[column + 1] = y + h + gap;
          } else {
            for (int i = 1; i < columns; i++)
              if (heights[i] < heights[column])
                column = i;
            y = heights[column];
            heights[column] += h + gap;
          }
          RectangleF r = new RectangleF(margin + column * (width + gap), top + y,
            wide ? 2 * width + gap : width, h);
          using (GraphicsPath path = Theme.RoundedRect(r, 1.5f * k)) {
            g.FillPath(PaintCache.Brush(t.Surface), path);
            if (borders)
              g.DrawPath(PaintCache.Pen(t.Border, Math.Max(1f, k * 0.75f)), path);
          }
          float figure = (item.Layout.LargeFigures ? 4f : 3f) * k;
          g.FillRectangle(PaintCache.Brush(t.Text), r.X + 2 * k, folded ? r.Y + (r.Height - figure) / 2 : r.Y + 2 * k,
            Math.Min(r.Width / 2.5f, 10 * k), figure);
          // A sparkline in the nominal colour.
          // A folded strip has its trend beside the figure, an open module below it.
          float lineLeft = folded ? r.X + r.Width / 2 : r.X + 2 * k;
          float baseY = folded ? r.Y + r.Height / 2 + 1.2f * k : r.Bottom - 2.5f * k;
          float amplitude = folded ? 2f * k : 2.5f * k;
          PointF[] line = new PointF[6];
          for (int i = 0; i < line.Length; i++)
            line[i] = new PointF(lineLeft + i * (r.Right - 2 * k - lineLeft) / (line.Length - 1),
              baseY - amplitude * (float)(0.5 + 0.5 * Math.Sin(i * 1.3 + shown)));
          g.DrawLines(PaintCache.Pen(t.Signal, Math.Max(1f, k)), line);
        }
      }
      return bitmap;
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        DiscardPreviews();
        nameFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }
}
