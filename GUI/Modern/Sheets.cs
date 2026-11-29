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
  /// The status lamp of the Bench language: a hairline box tinted in a state
  /// colour with a square indicator and a caption, like the legend of an LED
  /// on a front panel. Shared by the overview header, notes and dialogs.
  /// </summary>
  internal static class Lamp {

    public static SizeF Measure(string text, Font font, float scale) {
      Size size = TextRenderer.MeasureText(Theme.Caption(text), font, Size.Empty,
        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
      return new SizeF(8 * scale + 6 * scale + 7 * scale + size.Width + 9 * scale,
        font.Height + 8 * scale);
    }

    public static void Draw(Graphics g, Theme theme, PointF location, string text, Font font,
      Color tint, float scale, Color behind) {
      SizeF size = Measure(text, font, scale);
      RectangleF box = new RectangleF(location, size);
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using (GraphicsPath path = Theme.RoundedRect(box, Theme.RadiusSmall * scale)) {
        g.FillPath(PaintCache.Brush(Theme.Blend(behind, tint, theme.IsDark ? 0.10f : 0.07f)), path);
        g.DrawPath(PaintCache.Pen(Theme.Blend(behind, tint, 0.55f), Math.Max(1f, scale)), path);
      }
      g.SmoothingMode = mode;
      float dot = 6 * scale;
      g.FillRectangle(PaintCache.Brush(tint), box.Left + 8 * scale, box.Top + (box.Height - dot) / 2,
        dot, dot);
      TextRenderer.DrawText(g, Theme.Caption(text), font,
        new Point((int)(box.Left + 8 * scale + dot + 7 * scale), (int)(box.Top + 4 * scale)),
        Theme.Blend(tint, theme.Text, theme.IsDark ? 0.25f : 0.35f),
        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }
  }

  /// <summary>
  /// Wrapped text in one of the type roles, sized to its width: a heading,
  /// a lead paragraph or a caption. Lays out from <see cref="MeasureHeight"/>.
  /// </summary>
  internal sealed class TextBlock : Control {

    public enum Role { Heading, Title, Lead, Body, Caption, Mono }

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.WordBreak;

    private Theme theme;
    private readonly Role role;
    private int fontDpi;
    private Font? font;

    public TextBlock(Theme theme, Role role, string text) {
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      this.theme = theme;
      this.role = role;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      base.Text = text;
      AccessibleRole = AccessibleRole.StaticText;
      AccessibleName = text;
      BackColor = theme.Background;
    }

    /// <summary>The colour behind the text; the window ground unless set.</summary>
    public Color Behind { get; set; } = Color.Empty;

    /// <summary>Overrides the role's colour, for example a state colour.</summary>
    public Color Color { get; set; } = Color.Empty;

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text {
      get { return base.Text; }
      set {
        base.Text = value;
        AccessibleName = value;
        Invalidate();
      }
    }

    private void EnsureFont() {
      if (font != null && fontDpi == DeviceDpi)
        return;
      font?.Dispose();
      fontDpi = DeviceDpi;
      switch (role) {
        case Role.Heading: font = Theme.CreateFont(Theme.HeadingFamily, 17f, FontStyle.Regular, fontDpi); break;
        case Role.Title: font = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, fontDpi); break;
        case Role.Lead: font = Theme.CreateFont(Theme.TextFamily, 10f, FontStyle.Regular, fontDpi); break;
        case Role.Caption: font = Theme.CaptionFont(fontDpi, 7.5f); break;
        case Role.Mono: font = Theme.CreateFont(Theme.MonoFamily, 9f, FontStyle.Regular, fontDpi); break;
        default: font = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, fontDpi); break;
      }
    }

    private string Shown {
      get { return role == Role.Caption ? Theme.Caption(Text) : Text; }
    }

    public int MeasureHeight(int width) {
      EnsureFont();
      if (string.IsNullOrEmpty(Text))
        return 0;
      return TextRenderer.MeasureText(Shown, font!, new Size(Math.Max(20, width), int.MaxValue),
        Flags).Height;
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFont();
      Color ground = Behind.IsEmpty ? theme.Background : Behind;
      e.Graphics.Clear(ground);
      Color color = !Color.IsEmpty ? Color
        : role == Role.Heading || role == Role.Title || role == Role.Mono ? theme.Text
        : role == Role.Caption ? theme.TextTertiary : theme.TextSecondary;
      TextRenderer.DrawText(e.Graphics, Shown, font!, ClientRectangle, color, ground, Flags);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      Invalidate();
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        font?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>
  /// The numbered steps of a short flow, drawn like the page tabs of the
  /// navigation bar: a caption number, the name, and an ink indicator that
  /// springs to the current step. Steps can be clicked.
  /// </summary>
  internal sealed class StepRail : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine;

    private readonly Theme theme;
    private readonly string[] steps;
    private readonly AnimatedValue indicatorLeft, indicatorWidth;
    private RectangleF[] bounds = Array.Empty<RectangleF>();
    private int current, hover = -1, fontDpi;
    private Font? numberFont, textFont, selectedFont;

    public StepRail(Theme theme, string[] steps) {
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      this.theme = theme;
      this.steps = steps;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      indicatorLeft = new AnimatedValue(this, Motion.Short, Easing.Spring);
      indicatorWidth = new AnimatedValue(this, Motion.Short, Easing.Spring);
      BackColor = theme.Background;
      Cursor = Cursors.Hand;
      AccessibleRole = AccessibleRole.PageTabList;
    }

    public event EventHandler<int>? StepClicked;

    public int Current {
      get { return current; }
      set {
        current = value;
        Arrange();
        indicatorLeft.Set(bounds[current].Left);
        indicatorWidth.Set(bounds[current].Width);
        AccessibleDescription = "Step " + (current + 1) + " of " + steps.Length + ": " + steps[current];
        Invalidate();
      }
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void Arrange() {
      if (fontDpi != DeviceDpi || numberFont == null) {
        numberFont?.Dispose();
        textFont?.Dispose();
        selectedFont?.Dispose();
        fontDpi = DeviceDpi;
        numberFont = Theme.CaptionFont(fontDpi, 7.5f);
        textFont = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, fontDpi);
        selectedFont = Theme.CreateFont(Theme.SemiboldFamily, 9.5f, FontStyle.Regular, fontDpi);
      }
      bounds = new RectangleF[steps.Length];
      float x = S(32);
      for (int i = 0; i < steps.Length; i++) {
        float width = TextRenderer.MeasureText(Number(i), numberFont!, Size.Empty, Flags).Width + S(6) +
          TextRenderer.MeasureText(steps[i], selectedFont!, Size.Empty, Flags).Width;
        bounds[i] = new RectangleF(x, 0, width, Height);
        x += width + S(22);
      }
    }

    private static string Number(int i) {
      return (i + 1).ToString(CultureInfo.InvariantCulture);
    }

    protected override void OnSizeChanged(EventArgs e) {
      base.OnSizeChanged(e);
      if (steps.Length > 0) {
        Arrange();
        indicatorLeft.Set(bounds[current].Left, false);
        indicatorWidth.Set(bounds[current].Width, false);
      }
    }

    protected override void OnPaint(PaintEventArgs e) {
      Arrange();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), 0, Height - 0.5f, Width, Height - 0.5f);
      for (int i = 0; i < steps.Length; i++) {
        bool selected = i == current;
        Font font = selected ? selectedFont! : textFont!;
        float top = (Height - font.Height) / 2;
        float baseline = top + Theme.Ascent(font);
        Size number = TextRenderer.MeasureText(Number(i), numberFont!, Size.Empty, Flags);
        TextRenderer.DrawText(g, Number(i), numberFont!,
          new Point((int)bounds[i].X, (int)Math.Round(baseline - Theme.Ascent(numberFont!))),
          selected ? theme.TextSecondary : theme.TextTertiary, Flags);
        Color color = selected || i == hover ? theme.Text
          : i < current ? theme.TextSecondary : theme.TextTertiary;
        TextRenderer.DrawText(g, steps[i], font,
          new Point((int)(bounds[i].X + number.Width + S(6)), (int)top), color, Flags);
      }
      g.FillRectangle(PaintCache.Brush(theme.Accent), indicatorLeft.Value, Height - S(2),
        Math.Max(S(8), indicatorWidth.Value), S(2));
    }

    private int HitTest(Point p) {
      for (int i = 0; i < bounds.Length; i++)
        if (RectangleF.Inflate(bounds[i], S(8), 0).Contains(p))
          return i;
      return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      int index = HitTest(e.Location);
      if (index != hover) {
        hover = index;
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
      int index = HitTest(e.Location);
      if (e.Button == MouseButtons.Left && index >= 0)
        StepClicked?.Invoke(this, index);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        numberFont?.Dispose();
        textFont?.Dispose();
        selectedFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }

  /// <summary>
  /// A list of short facts on a module surface: a caption or title per item
  /// and a sentence under it, separated by hairlines like a spec sheet.
  /// Optionally a state dot leads each item.
  /// </summary>
  internal sealed class FactList : Control {

    public sealed class Item {
      public Item(string title, string text, Color? dot = null, string? aside = null) {
        Title = title;
        Text = text;
        Dot = dot;
        Aside = aside;
      }

      public string Title { get; }
      public string Text { get; }
      public Color? Dot { get; }
      /// <summary>Right-aligned caption on the title line, for example a time.</summary>
      public string? Aside { get; }
    }

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private readonly Theme theme;
    private readonly List<Item> items;
    private int fontDpi;
    private Font? titleFont, bodyFont, asideFont;

    public FactList(Theme theme, IEnumerable<Item> items) {
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      this.theme = theme;
      this.items = new List<Item>(items);
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      BackColor = theme.Background;
      AccessibleRole = AccessibleRole.List;
    }

    /// <summary>Draw the list on a module surface with a hairline frame.</summary>
    public bool Framed { get; set; } = true;

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFonts() {
      if (titleFont != null && fontDpi == DeviceDpi)
        return;
      titleFont?.Dispose();
      bodyFont?.Dispose();
      asideFont?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 10f, FontStyle.Regular, fontDpi);
      bodyFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, fontDpi);
      asideFont = Theme.CaptionFont(fontDpi, 7.5f);
    }

    private float Pad {
      get { return Framed ? S(Theme.ModulePadding) : 0; }
    }

    private float TextLeft(Item item) {
      return Pad + (item.Dot.HasValue ? S(18) : 0);
    }

    private int Body(Item item, float width) {
      return string.IsNullOrEmpty(item.Text) ? 0 : TextRenderer.MeasureText(item.Text, bodyFont!,
        new Size(Math.Max(20, (int)width), int.MaxValue), Flags | TextFormatFlags.WordBreak).Height;
    }

    /// <summary>Height of the title line; an item without a title is a sentence alone.</summary>
    private float TitleHeight(Item item) {
      return string.IsNullOrEmpty(item.Title) ? 0 : titleFont!.Height;
    }

    public int MeasureHeight(int width) {
      EnsureFonts();
      float y = Pad - S(12);
      foreach (Item item in items) {
        y += S(12) + TitleHeight(item);
        int body = Body(item, width - TextLeft(item) - Pad);
        if (body > 0)
          y += (TitleHeight(item) > 0 ? S(3) : 0) + body;
        y += S(12);
      }
      return (int)Math.Ceiling(y + Pad - S(12) + (Framed ? 0 : S(2)));
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      Color ground = theme.Background;
      if (Framed) {
        ground = theme.Surface;
        using (GraphicsPath path = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f),
          S(Theme.RadiusModule))) {
          g.FillPath(PaintCache.Brush(theme.Surface), path);
          g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), path);
        }
      }
      float pad = Pad;
      float y = pad - S(12);
      Rectangle clip = e.ClipRectangle;
      for (int i = 0; i < items.Count; i++) {
        Item item = items[i];
        // A long list in a scrolling sheet paints only the items in view.
        if (y > clip.Bottom)
          break;
        float itemHeight = S(12) + TitleHeight(item) + S(12);
        int itemBody = Body(item, Width - TextLeft(item) - pad);
        if (itemBody > 0)
          itemHeight += (TitleHeight(item) > 0 ? S(3) : 0) + itemBody;
        if (y + itemHeight < clip.Top) {
          y += itemHeight;
          continue;
        }
        if (i > 0) {
          float ry = (float)Math.Round(y) + 0.5f;
          g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), pad, ry, Width - pad, ry);
        }
        y += S(12);
        float left = TextLeft(item);
        float right = Width - pad;
        float lineHeight = TitleHeight(item) > 0 ? titleFont!.Height : bodyFont!.Height;
        if (item.Dot.HasValue) {
          float dot = S(8);
          g.FillEllipse(PaintCache.Brush(item.Dot.Value), pad, y + (lineHeight - dot) / 2, dot, dot);
        }
        if (!string.IsNullOrEmpty(item.Aside)) {
          string aside = Theme.Caption(item.Aside!);
          Size size = TextRenderer.MeasureText(aside, asideFont!, Size.Empty, Flags | TextFormatFlags.SingleLine);
          TextRenderer.DrawText(g, aside, asideFont!,
            new Point((int)(right - size.Width), (int)(y + (titleFont!.Height - size.Height) / 2)),
            theme.TextTertiary, ground, Flags | TextFormatFlags.SingleLine);
          right -= size.Width + S(12);
        }
        if (TitleHeight(item) > 0) {
          TextRenderer.DrawText(g, item.Title, titleFont!,
            new Rectangle((int)left, (int)y, (int)Math.Max(10, right - left), titleFont!.Height),
            theme.Text, ground, Flags | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
          y += titleFont!.Height;
        }
        int body = Body(item, Width - left - pad);
        if (body > 0) {
          if (TitleHeight(item) > 0)
            y += S(3);
          TextRenderer.DrawText(g, item.Text, bodyFont!,
            new Rectangle((int)left, (int)y, (int)(Width - left - pad), body),
            theme.TextSecondary, ground, Flags | TextFormatFlags.WordBreak);
          y += body;
        }
        y += S(12);
      }
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        titleFont?.Dispose();
        bodyFont?.Dispose();
        asideFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }
}
