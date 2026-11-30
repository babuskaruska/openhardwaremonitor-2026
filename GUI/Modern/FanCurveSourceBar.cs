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
  /// The temperatures a curve follows, as a row of chips: click one to edit
  /// its curve, × to remove it, "+ Temperature" to add one, "Options" for how
  /// they combine, offsets and ramp rates. Arrow keys move between chips,
  /// Delete removes, Insert adds, Enter or F4 opens the options.
  /// </summary>
  internal sealed class FanCurveSourceBar : ModernControl {

    internal readonly struct Chip {
      public Chip(string name, string? badge, string? reading) {
        Name = name;
        Badge = badge;
        Reading = reading;
      }

      public string Name { get; }
      /// <summary>A short note such as "+5°" or "×2".</summary>
      public string? Badge { get; }
      /// <summary>The live reading, such as "64 °C".</summary>
      public string? Reading { get; }
    }

    private Chip[] chips = Array.Empty<Chip>();
    private int selected;
    private int hover = -1;
    private bool hoverClose;
    private readonly List<(Rectangle Bounds, Rectangle Close)> chipBounds = new List<(Rectangle, Rectangle)>();
    private Rectangle addBounds, optionsBounds;

    public FanCurveSourceBar() {
      AccessibleRole = AccessibleRole.PageTabList;
      AccessibleName = "Temperatures the curve follows";
      Cursor = Cursors.Hand;
    }

    public event EventHandler<int>? SourceSelected;
    public event EventHandler<int>? SourceRemoved;
    public event EventHandler? AddRequested;
    public event EventHandler? OptionsRequested;

    /// <summary>False when the curve already follows the most sources it may.</summary>
    public bool CanAdd { get; set; } = true;

    /// <summary>Where the add and options menus open.</summary>
    public Point AddMenuLocation {
      get { return new Point(addBounds.Left, addBounds.Bottom); }
    }

    public Point OptionsMenuLocation {
      get { return new Point(optionsBounds.Left, optionsBounds.Bottom); }
    }

    protected override float FontPoints {
      get { return 8.5f; }
    }

    public void SetChips(IReadOnlyList<Chip> list, int selectedIndex) {
      chips = new Chip[list.Count];
      for (int i = 0; i < list.Count; i++)
        chips[i] = list[i];
      selected = Math.Clamp(selectedIndex, 0, Math.Max(0, chips.Length - 1));
      AccessibleDescription = chips.Length == 0 ? "" : string.Format(CultureInfo.CurrentCulture,
        "{0} of {1}: {2}", selected + 1, chips.Length, chips[selected].Name);
      Invalidate();
    }

    private void Measure(Graphics g) {
      chipBounds.Clear();
      int h = Height - 1;
      int x = 0;
      int gap = (int)S(6);
      Size optionsText = TextRenderer.MeasureText(g, "Options", SemiboldFont, Size.Empty, TextFlags);
      int optionsWidth = optionsText.Width + (int)S(20) + (int)S(10);
      optionsBounds = new Rectangle(Width - optionsWidth - 1, 0, optionsWidth, h);
      Size addText = TextRenderer.MeasureText(g, "+ Temperature", RegularFont, Size.Empty, TextFlags);
      int addWidth = addText.Width + (int)S(16);
      int available = optionsBounds.Left - gap - (CanAdd ? addWidth + gap : 0);
      int closeWidth = chips.Length > 1 ? (int)S(18) : 0;
      int max = chips.Length == 0 ? 0 : Math.Max((int)S(64), (available - gap * (chips.Length - 1)) / chips.Length);
      for (int i = 0; i < chips.Length; i++) {
        string text = Label(chips[i]);
        int width = TextRenderer.MeasureText(g, text, i == selected ? SemiboldFont : RegularFont,
          Size.Empty, TextFlags).Width + (int)S(20) + closeWidth;
        width = Math.Min(width, max);
        Rectangle bounds = new Rectangle(x, 0, width, h);
        Rectangle close = closeWidth > 0 ? new Rectangle(bounds.Right - closeWidth - (int)S(2), 0, closeWidth, h)
          : Rectangle.Empty;
        chipBounds.Add((bounds, close));
        x = bounds.Right + gap;
      }
      addBounds = CanAdd ? new Rectangle(x, 0, addWidth, h) : Rectangle.Empty;
    }

    private static string Label(Chip chip) {
      string text = chip.Name;
      if (!string.IsNullOrEmpty(chip.Reading))
        text += "  " + chip.Reading;
      if (!string.IsNullOrEmpty(chip.Badge))
        text += "  " + chip.Badge;
      return text;
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      PaintBackground(g);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      Measure(g);
      float radius = S(Theme.RadiusSmall);
      float line = Math.Max(1f, S(1));
      Color dim = Enabled ? Theme.TextSecondary : Theme.TextTertiary;

      for (int i = 0; i < chips.Length; i++) {
        (Rectangle bounds, Rectangle close) = chipBounds[i];
        bool isSelected = i == selected;
        RectangleF r = new RectangleF(bounds.X + 0.5f, bounds.Y + 0.5f, bounds.Width - 1, bounds.Height - 1);
        using (GraphicsPath path = Theme.RoundedRect(r, radius)) {
          Color fill = isSelected ? Theme.SurfaceSunken : i == hover ? Theme.Blend(Behind, Theme.SurfaceSunken, 0.5f) : Behind;
          g.FillPath(PaintCache.Brush(fill), path);
          g.DrawPath(PaintCache.Pen(isSelected ? Theme.Accent : Theme.Border, isSelected ? S(1.5f) : line), path);
        }
        Rectangle text = new Rectangle(bounds.X + (int)S(10), 0,
          bounds.Width - (int)S(20) - close.Width, bounds.Height);
        TextRenderer.DrawText(g, Label(chips[i]), isSelected ? SemiboldFont : RegularFont, text,
          isSelected && Enabled ? Theme.Text : dim,
          TextFlags | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        if (!close.IsEmpty) {
          float cx = close.X + close.Width / 2f, cy = close.Y + close.Height / 2f, k = S(3.5f);
          Color ink = i == hover && hoverClose ? Theme.Text : Theme.TextTertiary;
          using (Pen pen = new Pen(ink, S(1.25f)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) {
            g.DrawLine(pen, cx - k, cy - k, cx + k, cy + k);
            g.DrawLine(pen, cx - k, cy + k, cx + k, cy - k);
          }
        }
      }

      if (!addBounds.IsEmpty) {
        RectangleF r = new RectangleF(addBounds.X + 0.5f, addBounds.Y + 0.5f, addBounds.Width - 1, addBounds.Height - 1);
        using (GraphicsPath path = Theme.RoundedRect(r, radius))
        using (Pen pen = new Pen(hover == -2 ? Theme.BorderStrong : Theme.Border, line) { DashStyle = DashStyle.Dash })
          g.DrawPath(pen, path);
        TextRenderer.DrawText(g, "+ Temperature", RegularFont, addBounds, dim,
          TextFlags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
      }

      {
        RectangleF r = new RectangleF(optionsBounds.X + 0.5f, optionsBounds.Y + 0.5f, optionsBounds.Width - 1,
          optionsBounds.Height - 1);
        using (GraphicsPath path = Theme.RoundedRect(r, S(Theme.RadiusControl))) {
          g.FillPath(PaintCache.Brush(hover == -3 ? Theme.SurfaceSunken : Behind), path);
          g.DrawPath(PaintCache.Pen(hover == -3 ? Theme.BorderStrong : Theme.Border, line), path);
        }
        Rectangle text = new Rectangle(optionsBounds.X + (int)S(10), 0, optionsBounds.Width - (int)S(26), optionsBounds.Height);
        TextRenderer.DrawText(g, "Options", SemiboldFont, text, Enabled ? Theme.Text : Theme.TextTertiary,
          TextFlags | TextFormatFlags.VerticalCenter);
        float chevron = S(7), cx = optionsBounds.Right - S(13), cy = optionsBounds.Height / 2f;
        using (Pen pen = new Pen(dim, S(1.5f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
          g.DrawLines(pen, new[] {
            new PointF(cx - chevron / 2, cy - chevron / 4), new PointF(cx, cy + chevron / 4),
            new PointF(cx + chevron / 2, cy - chevron / 4)
          });
      }

      if (Focused && selected < chipBounds.Count) {
        Rectangle b = chipBounds[selected].Bounds;
        DrawFocusRing(g, new RectangleF(b.X + 0.5f, b.Y + 0.5f, b.Width - 1, b.Height - 1), radius);
      }
    }

    private int HitTest(Point p, out bool onClose) {
      onClose = false;
      for (int i = 0; i < chipBounds.Count; i++) {
        if (chipBounds[i].Bounds.Contains(p)) {
          onClose = chipBounds[i].Close.Contains(p);
          return i;
        }
      }
      if (addBounds.Contains(p))
        return -2;
      if (optionsBounds.Contains(p))
        return -3;
      return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      int hit = HitTest(e.Location, out bool onClose);
      if (hit != hover || onClose != hoverClose) {
        hover = hit;
        hoverClose = onClose;
        Cursor = hit == -1 ? Cursors.Default : Cursors.Hand;
        Invalidate();
      }
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      hover = -1;
      Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (!Enabled || e.Button != MouseButtons.Left)
        return;
      int hit = HitTest(e.Location, out bool onClose);
      if (hit >= 0 && onClose)
        SourceRemoved?.Invoke(this, hit);
      else if (hit >= 0)
        Select(hit);
      else if (hit == -2)
        AddRequested?.Invoke(this, EventArgs.Empty);
      else if (hit == -3)
        OptionsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void Select(int index) {
      if (index < 0 || index >= chips.Length)
        return;
      if (index != selected) {
        selected = index;
        SourceSelected?.Invoke(this, index);
      }
      Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) {
      switch (keyData & Keys.KeyCode) {
        case Keys.Left:
        case Keys.Right:
          return true;
      }
      return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (!Enabled)
        return;
      switch (e.KeyCode) {
        case Keys.Left:
          Select(selected - 1);
          break;
        case Keys.Right:
          Select(selected + 1);
          break;
        case Keys.Delete:
          if (chips.Length > 1)
            SourceRemoved?.Invoke(this, selected);
          break;
        case Keys.Insert:
          if (CanAdd)
            AddRequested?.Invoke(this, EventArgs.Empty);
          break;
        case Keys.Enter:
        case Keys.F4:
          OptionsRequested?.Invoke(this, EventArgs.Empty);
          break;
        default:
          return;
      }
      e.Handled = true;
    }

    protected override void OnGotFocus(EventArgs e) {
      base.OnGotFocus(e);
      Invalidate();
    }

    protected override void OnLostFocus(EventArgs e) {
      base.OnLostFocus(e);
      Invalidate();
    }
  }
}
