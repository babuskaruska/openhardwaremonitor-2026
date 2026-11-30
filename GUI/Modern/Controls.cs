/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Shared plumbing for the owner-drawn controls: theme, DPI-exact fonts,
  /// hover and press state with motion, and keyboard focus cues.
  /// </summary>
  public abstract class ModernControl : Control {

    protected const TextFormatFlags TextFlags = TextFormatFlags.NoPadding |
      TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? regularFont, semiboldFont;

    protected ModernControl() {
      SetStyle(ControlStyles.AllPaintingInWmPaint |
        ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
        ControlStyles.ResizeRedraw | ControlStyles.Selectable |
        ControlStyles.SupportsTransparentBackColor, true);
      Hover = new AnimatedValue(this, Motion.Micro);
      Hover.Set(0);
      Press = new AnimatedValue(this, Motion.Micro);
      Press.Set(0);
      TabStop = true;
    }

    protected AnimatedValue Hover { get; }
    protected AnimatedValue Press { get; }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        Invalidate();
      }
    }

    /// <summary>The colour behind the control, usually a card surface.</summary>
    public Color SurfaceColor { get; set; } = Color.Empty;

    protected Color Behind {
      get { return SurfaceColor.IsEmpty ? theme.Background : SurfaceColor; }
    }

    protected float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    protected Font RegularFont {
      get {
        EnsureFonts();
        return regularFont!;
      }
    }

    protected Font SemiboldFont {
      get {
        EnsureFonts();
        return semiboldFont!;
      }
    }

    protected virtual float FontPoints {
      get { return 9.5f; }
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && regularFont != null)
        return;
      regularFont?.Dispose();
      semiboldFont?.Dispose();
      fontDpi = DeviceDpi;
      regularFont = Theme.CreateFont(Theme.TextFamily, FontPoints, FontStyle.Regular, DeviceDpi);
      semiboldFont = Theme.CreateFont(Theme.SemiboldFamily, FontPoints, FontStyle.Regular, DeviceDpi);
      OnFontsChanged();
    }

    protected virtual void OnFontsChanged() {
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      fontDpi = 0;
      Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) {
      base.OnMouseEnter(e);
      if (Enabled)
        Hover.Set(1);
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      Hover.Set(0);
      Press.Set(0);
    }

    protected override void OnMouseDown(MouseEventArgs e) {
      base.OnMouseDown(e);
      if (e.Button == MouseButtons.Left && Enabled) {
        Press.Set(1);
        Focus();
      }
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      Press.Set(0);
    }

    protected override void OnEnabledChanged(EventArgs e) {
      base.OnEnabledChanged(e);
      Cursor = Enabled ? Cursors.Hand : Cursors.Default;
      Invalidate();
    }

    protected override void OnGotFocus(EventArgs e) {
      base.OnGotFocus(e);
      Invalidate();
    }

    protected override void OnLostFocus(EventArgs e) {
      base.OnLostFocus(e);
      Invalidate();
    }

    protected void PaintBackground(Graphics g) {
      g.Clear(Behind);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }

    protected void DrawFocusRing(Graphics g, RectangleF bounds, float radius) {
      if (!Focused || !ShowFocusCues)
        return;
      RectangleF ring = RectangleF.Inflate(bounds, S(2.5f), S(2.5f));
      using (GraphicsPath path = Theme.RoundedRect(ring, radius + S(2.5f)))
      using (Pen pen = new Pen(theme.Accent, Math.Max(1f, S(1.5f))))
        g.DrawPath(pen, path);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        regularFont?.Dispose();
        semiboldFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }

  /// <summary>An on/off switch with a sliding knob.</summary>
  public sealed class ToggleSwitch : ModernControl {

    private readonly AnimatedValue knob;
    private bool isChecked;

    public ToggleSwitch() {
      knob = new AnimatedValue(this, Motion.Short, Easing.Spring);
      knob.Set(0);
      Cursor = Cursors.Hand;
      AccessibleRole = AccessibleRole.CheckButton;
      Size = GetPreferredSize(Size.Empty);
    }

    public event EventHandler? CheckedChanged;

    public bool Checked {
      get { return isChecked; }
      set { SetChecked(value, false); }
    }

    private void SetChecked(bool value, bool byUser) {
      if (isChecked == value)
        return;
      isChecked = value;
      knob.Set(value ? 1 : 0, byUser);
      AccessibleDescription = value ? Tr("On") : Tr("Off");
      Invalidate();
      CheckedChanged?.Invoke(this, EventArgs.Empty);
    }

    public override Size GetPreferredSize(Size proposedSize) {
      return new Size((int)Math.Round(S(40)), (int)Math.Round(S(22)));
    }

    /// <summary>
    /// An ink track when on, a sunken hairline track when off. The knob is a
    /// flat disc that travels on a spring and stretches while pressed, like a
    /// physical slide switch taking up slack.
    /// </summary>
    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      PaintBackground(g);
      float t = knob.Value;
      float tc = Math.Max(0, Math.Min(1, t));
      float h = Hover.Value;

      RectangleF track = new RectangleF(S(1), (Height - S(20)) / 2, S(38), S(20));
      Color off = ColorMath.Lerp(Theme.SurfaceSunken,
        Theme.Blend(Theme.SurfaceSunken, Theme.Text, 0.06f), h);
      Color on = ColorMath.Lerp(Theme.Accent, Theme.Blend(Theme.Accent, Behind, 0.12f), h);
      Color fill = ColorMath.Lerp(off, on, tc);
      if (!Enabled)
        fill = Theme.Blend(fill, Behind, 0.5f);
      using (GraphicsPath path = Theme.RoundedRect(track, track.Height / 2))
      using (SolidBrush brush = new SolidBrush(fill)) {
        g.FillPath(brush, path);
        if (tc < 0.99f)
          using (Pen border = new Pen(ColorMath.WithAlpha(Theme.BorderStrong, 1 - tc), Math.Max(1f, S(1))))
            g.DrawPath(border, path);
      }

      float size = S(14);
      float stretch = S(4) * Press.Value;
      float travel = track.Width - S(6) - size;
      float x = track.Left + S(3) + travel * t - stretch * tc;
      RectangleF knobBounds = new RectangleF(x, track.Top + (track.Height - size) / 2,
        size + stretch, size);
      Color knobColor = ColorMath.Lerp(Theme.TextSecondary, Theme.OnAccent, tc);
      if (!Enabled)
        knobColor = Theme.Blend(knobColor, Behind, 0.4f);
      using (GraphicsPath path = Theme.RoundedRect(knobBounds, size / 2))
      using (SolidBrush brush = new SolidBrush(knobColor))
        g.FillPath(brush, path);

      DrawFocusRing(g, track, track.Height / 2);
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      bool click = e.Button == MouseButtons.Left && Enabled &&
        ClientRectangle.Contains(e.Location);
      base.OnMouseUp(e);
      if (click)
        SetChecked(!isChecked, true);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)) {
        e.Handled = true;
        SetChecked(!isChecked, true);
      }
    }
  }

  /// <summary>A row of mutually exclusive choices with a gliding selection pill.</summary>
  public sealed class SegmentedControl : ModernControl {

    private string[] items = Array.Empty<string>();
    private int selectedIndex = -1;
    private int hoverIndex = -1;
    private readonly AnimatedValue pillLeft;
    private readonly AnimatedValue pillWidth;
    private RectangleF[] segments = Array.Empty<RectangleF>();

    public SegmentedControl() {
      pillLeft = new AnimatedValue(this, Motion.Short, Easing.Spring);
      pillWidth = new AnimatedValue(this, Motion.Short, Easing.Spring);
      Cursor = Cursors.Hand;
      AccessibleRole = AccessibleRole.PageTabList;
    }

    public event EventHandler? SelectedIndexChanged;

    public string[] Items {
      get { return items; }
      set {
        items = value ?? Array.Empty<string>();
        Layout();
        Invalidate();
      }
    }

    public int SelectedIndex {
      get { return selectedIndex; }
      set { Select(value, false); }
    }

    private void Select(int index, bool byUser) {
      if (index < -1 || index >= items.Length || index == selectedIndex)
        return;
      selectedIndex = index;
      MovePill(byUser);
      AccessibleDescription = index >= 0 ? items[index] : "";
      Invalidate();
      SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
    }

    private new void Layout() {
      if (items.Length == 0) {
        segments = Array.Empty<RectangleF>();
        return;
      }
      float padding = S(14);
      float x = S(3);
      segments = new RectangleF[items.Length];
      for (int i = 0; i < items.Length; i++) {
        Size text = TextRenderer.MeasureText(items[i], SemiboldFont, Size.Empty, TextFlags);
        float width = text.Width + 2 * padding;
        segments[i] = new RectangleF(x, S(3), width, Height - S(6));
        x += width;
      }
    }

    private void MovePill(bool animate) {
      if (selectedIndex < 0 || selectedIndex >= segments.Length)
        return;
      pillLeft.Set(segments[selectedIndex].Left, animate);
      pillWidth.Set(segments[selectedIndex].Width, animate);
    }

    protected override void OnFontsChanged() {
      Layout();
      MovePill(false);
    }

    protected override void OnSizeChanged(EventArgs e) {
      base.OnSizeChanged(e);
      Layout();
      MovePill(false);
    }

    public override Size GetPreferredSize(Size proposedSize) {
      Layout();
      float width = segments.Length > 0 ? segments[segments.Length - 1].Right + S(3) : S(40);
      return new Size((int)Math.Ceiling(width), (int)Math.Round(S(34)));
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      PaintBackground(g);
      if (segments.Length != items.Length)
        Layout();

      // A sunken channel with a raised, hairlined slider that springs between
      // positions: the range selector of a bench instrument, not a web pill.
      RectangleF track = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      using (GraphicsPath path = Theme.RoundedRect(track, S(Theme.RadiusControl)))
      using (SolidBrush brush = new SolidBrush(Theme.SurfaceSunken))
        g.FillPath(brush, path);

      if (selectedIndex >= 0 && segments.Length > 0) {
        RectangleF pill = new RectangleF(pillLeft.Value, S(3), pillWidth.Value, Height - S(6));
        using (GraphicsPath path = Theme.RoundedRect(pill, S(Theme.RadiusControl - 1)))
        using (SolidBrush brush = new SolidBrush(Theme.IsDark
          ? Theme.Blend(Theme.Surface, Theme.Text, 0.07f) : Theme.Surface))
        using (Pen pen = new Pen(Theme.BorderStrong, Math.Max(1f, S(1)))) {
          g.FillPath(brush, path);
          g.DrawPath(pen, path);
        }
      }

      for (int i = 0; i < segments.Length; i++) {
        bool selected = i == selectedIndex;
        Color color = selected ? Theme.Text
          : i == hoverIndex ? Theme.Blend(Theme.TextSecondary, Theme.Text, 0.5f)
          : Theme.TextSecondary;
        if (!Enabled)
          color = Theme.Blend(color, Behind, 0.45f);
        TextRenderer.DrawText(g, items[i], selected ? SemiboldFont : RegularFont,
          Rectangle.Round(segments[i]), color,
          TextFlags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
      }

      DrawFocusRing(g, track, S(Theme.RadiusControl));
    }

    private int HitTest(Point location) {
      for (int i = 0; i < segments.Length; i++)
        if (segments[i].Contains(location))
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
          Select(index, true);
      }
    }

    protected override bool IsInputKey(Keys keyData) {
      return keyData == Keys.Left || keyData == Keys.Right || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (!Enabled || items.Length == 0)
        return;
      if (e.KeyCode == Keys.Left) {
        Select(Math.Max(0, selectedIndex - 1), true);
        e.Handled = true;
      } else if (e.KeyCode == Keys.Right) {
        Select(Math.Min(items.Length - 1, selectedIndex + 1), true);
        e.Handled = true;
      }
    }
  }

  /// <summary>
  /// A horizontal slider. <see cref="ValueChanged"/> fires while dragging for
  /// live feedback; <see cref="ValueCommitted"/> fires once when the user lets
  /// go, which is when hardware should be told.
  /// </summary>
  public sealed class ModernSlider : ModernControl {

    private float minimum;
    private float maximum = 100;
    private float value;
    private bool dragging;
    private readonly AnimatedValue grow;

    public ModernSlider() {
      grow = new AnimatedValue(this, 0.14f);
      grow.Set(0);
      Cursor = Cursors.Hand;
      AccessibleRole = AccessibleRole.Slider;
    }

    public event EventHandler? ValueChanged;
    public event EventHandler? ValueCommitted;

    public float Minimum {
      get { return minimum; }
      set {
        minimum = value;
        Value = this.value;
        Invalidate();
      }
    }

    public float Maximum {
      get { return maximum; }
      set {
        maximum = Math.Max(minimum, value);
        Value = this.value;
        Invalidate();
      }
    }

    public float Value {
      get { return value; }
      set { SetValue(value, false); }
    }

    private void SetValue(float newValue, bool byUser) {
      newValue = (float)Math.Round(Math.Max(minimum, Math.Min(maximum, newValue)));
      if (Math.Abs(newValue - value) < 0.001f)
        return;
      value = newValue;
      AccessibleDescription = value.ToString("0", CultureInfo.CurrentCulture) + " %";
      Invalidate();
      if (byUser)
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    public override Size GetPreferredSize(Size proposedSize) {
      return new Size(Math.Max(proposedSize.Width, (int)S(160)), (int)Math.Round(S(28)));
    }

    private RectangleF Track {
      get {
        float inset = S(10);
        return new RectangleF(inset, Height / 2f - S(4), Width - 2 * inset, S(2));
      }
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      PaintBackground(g);
      RectangleF track = Track;
      float fraction = maximum > minimum ? (value - minimum) / (maximum - minimum) : 0;

      // A thin rail with tick marks and a fader cap, as on a mixing desk.
      using (SolidBrush brush = new SolidBrush(Theme.SurfaceSunken))
        g.FillRectangle(brush, track);
      using (Pen tick = new Pen(Theme.BorderStrong, Math.Max(1f, S(1)))) {
        for (int i = 0; i <= 10; i++) {
          float tx = (float)Math.Round(track.X + track.Width * i / 10f) + 0.5f;
          float length = i % 5 == 0 ? S(5) : S(3);
          g.DrawLine(tick, tx, track.Bottom + S(5), tx, track.Bottom + S(5) + length);
        }
      }
      Color accent = Enabled ? Theme.Accent : Theme.Blend(Theme.Accent, Behind, 0.55f);
      using (SolidBrush brush = new SolidBrush(accent))
        g.FillRectangle(brush, new RectangleF(track.X, track.Y, track.Width * fraction, track.Height));

      float h = Math.Max(Hover.Value, grow.Value);
      float capWidth = S(10) + S(2) * h;
      float capHeight = S(20) + S(2) * h;
      float cx = track.X + track.Width * fraction;
      RectangleF cap = new RectangleF(cx - capWidth / 2, track.Y + track.Height / 2 - capHeight / 2,
        capWidth, capHeight);
      using (GraphicsPath path = Theme.RoundedRect(cap, S(Theme.RadiusSmall + 1)))
      using (SolidBrush brush = new SolidBrush(Theme.IsDark
        ? Theme.Blend(Theme.Surface, Theme.Text, 0.12f) : Theme.Surface))
      using (Pen pen = new Pen(accent, Math.Max(1f, S(1.5f)))) {
        g.FillPath(brush, path);
        g.DrawPath(pen, path);
      }
      using (Pen grip = new Pen(accent, Math.Max(1f, S(1))))
        g.DrawLine(grip, cx, cap.Top + S(5), cx, cap.Bottom - S(5));

      DrawFocusRing(g, new RectangleF(track.X - S(6), Height / 2f - S(10), track.Width + S(12), S(20)), S(10));
    }

    private void SetFromPointer(int x) {
      RectangleF track = Track;
      float fraction = track.Width > 0 ? (x - track.X) / track.Width : 0;
      SetValue(minimum + (maximum - minimum) * Math.Max(0, Math.Min(1, fraction)), true);
    }

    protected override void OnMouseDown(MouseEventArgs e) {
      base.OnMouseDown(e);
      if (e.Button != MouseButtons.Left || !Enabled)
        return;
      dragging = true;
      Capture = true;
      grow.Set(1);
      SetFromPointer(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      if (dragging)
        SetFromPointer(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (!dragging)
        return;
      dragging = false;
      Capture = false;
      grow.Set(0);
      ValueCommitted?.Invoke(this, EventArgs.Empty);
    }

    protected override bool IsInputKey(Keys keyData) {
      switch (keyData) {
        case Keys.Left:
        case Keys.Right:
        case Keys.Up:
        case Keys.Down:
          return true;
      }
      return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (!Enabled)
        return;
      float step;
      switch (e.KeyCode) {
        case Keys.Left:
        case Keys.Down: step = -1; break;
        case Keys.Right:
        case Keys.Up: step = 1; break;
        case Keys.PageDown: step = -10; break;
        case Keys.PageUp: step = 10; break;
        case Keys.Home: step = minimum - value; break;
        case Keys.End: step = maximum - value; break;
        default: return;
      }
      e.Handled = true;
      SetValue(value + step, true);
    }

    protected override void OnKeyUp(KeyEventArgs e) {
      base.OnKeyUp(e);
      switch (e.KeyCode) {
        case Keys.Left:
        case Keys.Right:
        case Keys.Up:
        case Keys.Down:
        case Keys.PageUp:
        case Keys.PageDown:
        case Keys.Home:
        case Keys.End:
          ValueCommitted?.Invoke(this, EventArgs.Empty);
          break;
      }
    }
  }

  /// <summary>
  /// A single-line input in a sunken, hairlined well. The text box inside is
  /// borderless and takes the well's colours, so it matches in both modes.
  /// </summary>
  public sealed class ModernTextField : ModernControl {

    private readonly TextBox box;

    public ModernTextField() {
      box = new TextBox {
        BorderStyle = BorderStyle.None,
        TextAlign = HorizontalAlignment.Right
      };
      box.TextChanged += delegate { OnTextChanged(EventArgs.Empty); };
      box.HandleCreated += delegate { ApplyPlaceholder(); };
      box.GotFocus += delegate { Invalidate(); };
      box.LostFocus += delegate { Invalidate(); };
      Controls.Add(box);
      Cursor = Cursors.IBeam;
      TabStop = false;
      ApplyColors();
    }

    /// <summary>Width of the well at 96 DPI.</summary>
    public float LogicalWidth { get; set; } = 120;

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text {
      get { return box.Text; }
      set { box.Text = value ?? ""; }
    }

    public HorizontalAlignment TextAlign {
      get { return box.TextAlign; }
      set { box.TextAlign = value; }
    }

    public bool ReadOnly {
      get { return box.ReadOnly; }
      set { box.ReadOnly = value; }
    }

    private string? placeholder;

    /// <summary>
    /// Grey text shown while the field is empty, for example the default that
    /// an empty field stands for. It is not a value.
    /// </summary>
    public string? Placeholder {
      get { return placeholder; }
      set {
        if (placeholder == value)
          return;
        placeholder = value;
        ApplyPlaceholder();
      }
    }

    /// <summary>Asked on every paint, for a placeholder that follows other settings.</summary>
    public Func<string?>? PlaceholderSource { get; set; }

    private const int EM_SETCUEBANNER = 0x1501;

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

    private void ApplyPlaceholder() {
      if (box.IsHandleCreated)
        SendMessage(box.Handle, EM_SETCUEBANNER, (IntPtr)1, placeholder ?? "");
    }

    private void ApplyColors() {
      box.BackColor = Theme.SurfaceSunken;
      box.ForeColor = Theme.Text;
    }

    protected override void OnFontsChanged() {
      box.Font = Theme.FigureFont(DeviceDpi, 10.5f);
      PerformLayout();
    }

    public override Size GetPreferredSize(Size proposedSize) {
      return new Size((int)Math.Round(S(LogicalWidth)), (int)Math.Round(S(32)));
    }

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      _ = RegularFont; // creates the box font for this DPI
      int pad = (int)Math.Round(S(10));
      int height = box.PreferredHeight;
      box.Bounds = new Rectangle(pad, (Height - height) / 2, Math.Max(10, Width - 2 * pad), height);
    }

    protected override void OnMouseDown(MouseEventArgs e) {
      base.OnMouseDown(e);
      box.Focus();
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      PaintBackground(g);
      ApplyColors();
      if (PlaceholderSource != null)
        Placeholder = PlaceholderSource();
      RectangleF bounds = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      Color border = box.Focused ? Theme.Accent
        : ColorMath.Lerp(Theme.BorderStrong, Theme.Blend(Theme.BorderStrong, Theme.Text, 0.3f), Hover.Value);
      using (GraphicsPath path = Theme.RoundedRect(bounds, S(Theme.RadiusControl))) {
        g.FillPath(PaintCache.Brush(Theme.SurfaceSunken), path);
        g.DrawPath(PaintCache.Pen(border, Math.Max(1f, S(box.Focused ? 1.5f : 1))), path);
      }
    }
  }

  public enum ButtonKind {
    Primary,
    Secondary,
    Subtle
  }

  /// <summary>A rounded push button in three weights.</summary>
  public sealed class ModernButton : ModernControl {

    public ModernButton() {
      Cursor = Cursors.Hand;
      AccessibleRole = AccessibleRole.PushButton;
    }

    public ButtonKind Kind { get; set; } = ButtonKind.Secondary;

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text {
      get { return base.Text; }
      set {
        base.Text = value;
        AccessibleName = value;
        Invalidate();
      }
    }

    public override Size GetPreferredSize(Size proposedSize) {
      Size text = TextRenderer.MeasureText(Text, SemiboldFont, Size.Empty, TextFlags);
      return new Size(text.Width + (int)Math.Round(S(28)), (int)Math.Round(S(32)));
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      PaintBackground(g);
      float h = Hover.Value;
      float p = Press.Value;

      RectangleF bounds = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      bounds.Inflate(-S(1.5f) * p, -S(1.5f) * p);

      Color fill, text, border = Color.Empty;
      switch (Kind) {
        case ButtonKind.Primary:
          fill = ColorMath.Lerp(Theme.Accent, Theme.Blend(Theme.Accent, Behind, 0.16f), h);
          text = Theme.OnAccent;
          break;
        case ButtonKind.Subtle:
          fill = ColorMath.Lerp(Behind, Theme.SurfaceSunken, h);
          text = Theme.Text;
          break;
        default:
          fill = ColorMath.Lerp(Theme.IsDark ? Theme.Blend(Behind, Theme.Text, 0.04f) : Theme.Surface,
            Theme.SurfaceSunken, h);
          text = Theme.Text;
          border = ColorMath.Lerp(Theme.BorderStrong,
            Theme.Blend(Theme.BorderStrong, Theme.Text, 0.35f), h);
          break;
      }
      if (!Enabled) {
        fill = Theme.Blend(fill, Behind, 0.5f);
        text = Theme.Blend(text, Behind, 0.5f);
      }

      using (GraphicsPath path = Theme.RoundedRect(bounds, S(Theme.RadiusControl))) {
        using (SolidBrush brush = new SolidBrush(fill))
          g.FillPath(brush, path);
        if (!border.IsEmpty)
          using (Pen pen = new Pen(border, Math.Max(1f, S(1))))
            g.DrawPath(pen, path);
      }
      TextRenderer.DrawText(g, Text, SemiboldFont, Rectangle.Round(bounds), text,
        TextFlags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
      DrawFocusRing(g, bounds, S(Theme.RadiusControl));
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      bool click = e.Button == MouseButtons.Left && Enabled &&
        ClientRectangle.Contains(e.Location);
      base.OnMouseUp(e);
      if (click)
        OnClick(EventArgs.Empty);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)) {
        e.Handled = true;
        OnClick(EventArgs.Empty);
      }
    }

    protected override void OnClick(EventArgs e) {
      // Control raises Click from mouse handling itself; only raise it from
      // OnMouseUp and the keyboard so a click fires exactly once.
      if (e is MouseEventArgs)
        return;
      base.OnClick(e);
    }
  }
}
