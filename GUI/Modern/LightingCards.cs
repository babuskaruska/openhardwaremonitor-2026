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
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Lighting;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>The master switch, the connection status and profiles, above the page.</summary>
  internal sealed class LightingToolbar : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine;

    private readonly ToggleSwitch master = new ToggleSwitch { AccessibleName = Tr("Control lighting") };
    private readonly ModernButton profiles = new ModernButton { Text = Tr("Profiles  ▾"), Kind = ButtonKind.Secondary };
    private Theme theme = Theme.Current;
    private bool syncing;
    private string status = "";
    private LightingBackendState state;
    private int fontDpi;
    private Font? labelFont, statusFont;

    public LightingToolbar() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      master.CheckedChanged += delegate {
        if (!syncing)
          SwitchChanged?.Invoke(this, master.Checked);
      };
      profiles.Click += delegate {
        ProfilesClicked?.Invoke(this, profiles.PointToScreen(new Point(0, profiles.Height + 4)));
      };
      Controls.Add(master);
      Controls.Add(profiles);
    }

    public event EventHandler<bool>? SwitchChanged;
    public event EventHandler<Point>? ProfilesClicked;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        foreach (ModernControl child in new ModernControl[] { master, profiles }) {
          child.Theme = value;
          child.SurfaceColor = theme.Background;
        }
        Invalidate(true);
      }
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    public void Sync(bool enabled, LightingBackendState backendState, string statusText, bool showProfiles) {
      syncing = true;
      try {
        master.Checked = enabled;
      } finally {
        syncing = false;
      }
      profiles.Visible = showProfiles;
      if (status != statusText || state != backendState) {
        status = statusText;
        state = backendState;
        Invalidate();
      }
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && labelFont != null)
        return;
      labelFont?.Dispose();
      statusFont?.Dispose();
      fontDpi = DeviceDpi;
      labelFont = Theme.CreateFont(Theme.SemiboldFamily, 10f, FontStyle.Regular, DeviceDpi);
      statusFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
      Height = (int)Math.Round(S(52));
    }

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      EnsureFonts();
      Size toggle = master.GetPreferredSize(Size.Empty);
      master.Bounds = new Rectangle((int)S(24), (Height - toggle.Height) / 2, toggle.Width, toggle.Height);
      Size button = profiles.GetPreferredSize(Size.Empty);
      profiles.Bounds = new Rectangle(Width - (int)S(24) - button.Width, (Height - button.Height) / 2,
        button.Width, button.Height);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      fontDpi = 0;
      PerformLayout();
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      int x = master.Right + (int)S(12);
      string label = Tr("Control lighting");
      Size labelSize = TextRenderer.MeasureText(label, labelFont!, Size.Empty, Flags);
      TextRenderer.DrawText(g, label, labelFont!, new Point(x, (Height - labelFont!.Height) / 2), theme.Text, Flags);
      x += labelSize.Width + (int)S(22);

      if (status.Length == 0)
        return;
      Color dot = state switch {
        LightingBackendState.Connected => theme.Good,
        LightingBackendState.Connecting => theme.Warm,
        LightingBackendState.Unavailable => theme.TextTertiary,
        _ => theme.TextTertiary
      };
      int right = profiles.Visible ? profiles.Left - (int)S(12) : Width - (int)S(24);
      Size text = TextRenderer.MeasureText(status, statusFont!, Size.Empty, Flags);
      RectangleF chip = new RectangleF(x, (Height - statusFont!.Height - S(10)) / 2,
        Math.Min(right - x, S(30) + text.Width), statusFont!.Height + S(10));
      if (chip.Width < S(60))
        return;
      using (GraphicsPath path = Theme.RoundedRect(chip, S(Theme.RadiusSmall)))
      using (SolidBrush brush = new SolidBrush(theme.SurfaceSunken))
        g.FillPath(brush, path);
      float d = S(7);
      using (SolidBrush brush = new SolidBrush(dot))
        g.FillEllipse(brush, chip.X + S(11), chip.Y + (chip.Height - d) / 2, d, d);
      TextRenderer.DrawText(g, status, statusFont!,
        new Rectangle((int)(chip.X + S(24)), (int)(chip.Y + S(5)), (int)(chip.Width - S(30)), statusFont!.Height),
        theme.TextSecondary, Flags | TextFormatFlags.EndEllipsis);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        labelFont?.Dispose();
        statusFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }

  /// <summary>
  /// Shown when no lighting device is found: what to install and where to
  /// click, with buttons that open the pages. Nothing is downloaded or
  /// installed by the application.
  /// </summary>
  internal sealed class LightingSetupCard : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private static string[]? steps;

    private static string[] Steps => steps ??= new[] {
      Tr("Install OpenRGB, the free open-source lighting tool, from openrgb.org and start it once so it finds your devices."),
      Tr("In OpenRGB, open the SDK Server tab and press Start Server. OpenRGB's settings can start the server automatically."),
      Tr("Your devices appear here by themselves. Pick an effect, then turn on Control lighting.")
    };

    private readonly ModernButton getOpenRgb = new ModernButton { Text = Tr("Get OpenRGB"), Kind = ButtonKind.Primary };
    private readonly ModernButton retry = new ModernButton { Text = Tr("Try again now"), Kind = ButtonKind.Secondary };
    private readonly ModernButton dynamicLighting = new ModernButton { Text = Tr("Windows Dynamic Lighting"), Kind = ButtonKind.Subtle };
    private Theme theme = Theme.Current;
    private string status = "";
    private double phase;
    private int fontDpi;
    private Font? titleFont, bodyFont, stepFont, numberFont;

    public LightingSetupCard() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      getOpenRgb.Click += delegate { GetOpenRgbClicked?.Invoke(this, EventArgs.Empty); };
      retry.Click += delegate { RetryClicked?.Invoke(this, EventArgs.Empty); };
      dynamicLighting.Click += delegate { DynamicLightingClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(getOpenRgb);
      Controls.Add(retry);
      Controls.Add(dynamicLighting);
    }

    public event EventHandler? GetOpenRgbClicked;
    public event EventHandler? RetryClicked;
    public event EventHandler? DynamicLightingClicked;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        foreach (ModernControl child in new ModernControl[] { getOpenRgb, retry, dynamicLighting }) {
          child.Theme = value;
          child.SurfaceColor = theme.Surface;
        }
        Invalidate(true);
      }
    }

    public string Status {
      get { return status; }
      set {
        if (status == value)
          return;
        status = value;
        Invalidate();
      }
    }

    /// <summary>Turns the illustration's colour ring.</summary>
    public void Tick(double time) {
      phase = time;
      Invalidate(Rectangle.Ceiling(RingBounds));
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private RectangleF RingBounds {
      get { return new RectangleF(S(30), S(34), S(112), S(112)); }
    }

    private float TextLeft => RingBounds.Right + S(30);

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      foreach (Font? font in new[] { titleFont, bodyFont, stepFont, numberFont })
        font?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.HeadingFamily, 15f, FontStyle.Regular, DeviceDpi);
      bodyFont = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, DeviceDpi);
      stepFont = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, DeviceDpi);
      numberFont = Theme.CaptionFont(DeviceDpi, 8.5f);
    }

    private static string Title => Tr("Bring your RGB lighting here");
    private static string Body => Tr("OHM Bench controls lighting through OpenRGB, which supports " +
      "hundreds of motherboards, memory modules, graphics cards, coolers, fans, keyboards and mice.");

    public int MeasureHeight(int width) {
      return Arrange(width, false);
    }

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      Arrange(Width, true);
    }

    private int Arrange(int width, bool apply) {
      EnsureFonts();
      float left = TextLeft;
      int textWidth = (int)Math.Max(S(160), width - left - S(30));
      float y = S(34) + titleFont!.Height + S(8);
      y += TextRenderer.MeasureText(Body, bodyFont!, new Size(textWidth, int.MaxValue),
        Flags | TextFormatFlags.WordBreak).Height + S(18);
      foreach (string step in Steps)
        y += TextRenderer.MeasureText(step, stepFont!, new Size(textWidth - (int)S(34), int.MaxValue),
          Flags | TextFormatFlags.WordBreak).Height + S(12);
      if (status.Length > 0)
        y += stepFont!.Height + S(14);
      y += S(6);
      float x = left;
      foreach (ModernButton button in new[] { getOpenRgb, retry, dynamicLighting }) {
        Size size = button.GetPreferredSize(Size.Empty);
        if (x + size.Width > width - S(24) && x > left) {
          x = left;
          y += size.Height + S(8);
        }
        if (apply)
          button.Bounds = new Rectangle((int)x, (int)y, size.Width, size.Height);
        x += size.Width + S(10);
      }
      y += getOpenRgb.GetPreferredSize(Size.Empty).Height + S(30);
      return (int)Math.Max(y, RingBounds.Bottom + S(34));
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      RectangleF card = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      using (GraphicsPath path = Theme.RoundedRect(card, S(Theme.RadiusModule)))
      using (SolidBrush surface = new SolidBrush(theme.Surface))
      using (Pen border = new Pen(theme.Border, Math.Max(1f, S(1)))) {
        g.FillPath(surface, path);
        g.DrawPath(border, path);
      }

      DrawRing(g);

      // A frame of the turning ring repaints only the ring; the wrapped
      // text beside it cost most of each frame (about 3 ms, 20 times a
      // second, for as long as the page shows this card).
      float left = TextLeft;
      if (e.ClipRectangle.Right < left - S(2))
        return;
      int textWidth = (int)Math.Max(S(160), Width - left - S(30));
      float y = S(34);
      TextRenderer.DrawText(g, Title, titleFont!, new Point((int)left, (int)y), theme.Text,
        Flags | TextFormatFlags.SingleLine);
      y += titleFont!.Height + S(8);
      Size body = TextRenderer.MeasureText(Body, bodyFont!, new Size(textWidth, int.MaxValue),
        Flags | TextFormatFlags.WordBreak);
      TextRenderer.DrawText(g, Body, bodyFont!, new Rectangle((int)left, (int)y, textWidth, body.Height),
        theme.TextSecondary, Flags | TextFormatFlags.WordBreak);
      y += body.Height + S(18);

      for (int i = 0; i < Steps.Length; i++) {
        // Steps are numbered in hairline boxes, like the numbered tabs.
        float d = S(22);
        RectangleF bubble = new RectangleF(left, y - S(1), d, d);
        using (GraphicsPath box = Theme.RoundedRect(bubble, S(Theme.RadiusSmall)))
          g.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, S(1))), box);
        TextRenderer.DrawText(g, (i + 1).ToString(), numberFont!, Rectangle.Round(bubble), theme.TextSecondary,
          Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        Size step = TextRenderer.MeasureText(Steps[i], stepFont!, new Size(textWidth - (int)S(34), int.MaxValue),
          Flags | TextFormatFlags.WordBreak);
        TextRenderer.DrawText(g, Steps[i], stepFont!,
          new Rectangle((int)(left + S(34)), (int)y, textWidth - (int)S(34), step.Height),
          theme.Text, Flags | TextFormatFlags.WordBreak);
        y += step.Height + S(12);
      }
      if (status.Length > 0) {
        float d = S(7);
        using (SolidBrush brush = new SolidBrush(theme.TextTertiary))
          g.FillEllipse(brush, left + S(8), y + (stepFont!.Height - d) / 2, d, d);
        TextRenderer.DrawText(g, status, stepFont!,
          new Rectangle((int)(left + S(24)), (int)y, textWidth - (int)S(24), stepFont!.Height),
          theme.TextTertiary, Flags | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
      }
    }

    /// <summary>A slowly turning ring of colour with a soft glow: lighting, at a glance.</summary>
    private void DrawRing(Graphics g) {
      RectangleF ring = RingBounds;
      using (GraphicsPath path = Theme.RoundedRect(RectangleF.Inflate(ring, S(10), S(10)), S(Theme.RadiusModule)))
      using (SolidBrush brush = new SolidBrush(LightingStyle.Stage(theme)))
        g.FillPath(brush, path);
      const int segments = 24;
      float sweep = 360f / segments;
      float rotation = (float)(phase * 40 % 360);
      RectangleF glowRect = RectangleF.Inflate(ring, -S(10), -S(10));
      RectangleF bodyRect = RectangleF.Inflate(ring, -S(14), -S(14));
      for (int i = 0; i < segments; i++) {
        float angle = rotation + i * sweep;
        RgbColor c = RgbColor.FromHsv(i * sweep, 1, 1);
        Color color = LightingStyle.ToColor(c);
        g.DrawArc(PaintCache.Pen(Color.FromArgb(55, color), S(16)), glowRect, angle, sweep + 0.5f);
        g.DrawArc(PaintCache.Pen(color, S(7)), bodyRect, angle + 2, sweep - 4);
      }
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        foreach (Font? font in new[] { titleFont, bodyFont, stepFont, numberFont })
          font?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>
  /// One device with a live preview of its LEDs, or (with a null device) the
  /// "All devices" entry. Click to edit its effect.
  /// </summary>
  internal sealed class LightingDeviceCard : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;

    // The "All devices" entry previews on a ring of LEDs.
    private static readonly LightingDevice AllDevicesStrip = new LightingDevice("all", "All devices", "",
      LightingDeviceKind.Virtual, new[] { new LightingZone("All", LightingZoneShape.Linear, 24) });

    private readonly AnimatedValue selection;
    private readonly AnimatedValue hover;
    private readonly EffectState state = new EffectState();
    private RgbColor[] colors;
    private Theme theme = Theme.Current;
    private bool selected;
    private string subtitle = "";
    private string? chip;
    private int fontDpi;
    private Font? titleFont, subtitleFont, chipFont;

    public LightingDeviceCard(LightingDevice? device) {
      Device = device;
      PreviewDevice = device ?? AllDevicesStrip;
      colors = new RgbColor[PreviewDevice.LedCount];
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
      selection = new AnimatedValue(this, 0.24f);
      selection.Set(0);
      hover = new AnimatedValue(this, 0.16f);
      hover.Set(0);
      Cursor = Cursors.Hand;
      TabStop = true;
      AccessibleRole = AccessibleRole.ListItem;
      AccessibleName = device?.Name ?? Tr("All devices");
    }

    /// <summary>Null for the "All devices" entry.</summary>
    public LightingDevice? Device { get; }

    public LightingDevice PreviewDevice { get; }

    public string Key => Device?.Id ?? "";

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        Invalidate();
      }
    }

    public bool Selected {
      get { return selected; }
      set {
        if (selected == value)
          return;
        selected = value;
        selection.Set(value ? 1 : 0);
        Invalidate();
      }
    }

    public void SetText(string subtitleText, string? chipText) {
      if (subtitle == subtitleText && chip == chipText)
        return;
      subtitle = subtitleText;
      chip = chipText;
      Invalidate();
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      foreach (Font? font in new[] { titleFont, subtitleFont, chipFont })
        font?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, DeviceDpi);
      subtitleFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, DeviceDpi);
      chipFont = Theme.CaptionFont(DeviceDpi, 7.5f);
    }

    private float PreviewHeight {
      get {
        int rows = PreviewDevice.GridRows;
        return Math.Clamp(rows * S(16) + S(20), S(40), S(150));
      }
    }

    public int MeasureHeight() {
      EnsureFonts();
      return (int)Math.Ceiling(S(16) + titleFont!.Height + S(2) + subtitleFont!.Height + S(12) + PreviewHeight + S(16));
    }

    private RectangleF PreviewBounds {
      get {
        EnsureFonts();
        float top = S(16) + titleFont!.Height + S(2) + subtitleFont!.Height + S(12);
        return new RectangleF(S(16), top, Width - S(32), PreviewHeight);
      }
    }

    /// <summary>Renders the effect for time <paramref name="time"/>; repaints only on change.</summary>
    public void Tick(LightingEffect effect, double time, LightingSensorSnapshot sensors) {
      Span<RgbColor> next = colors.Length <= 512 ? stackalloc RgbColor[colors.Length] : new RgbColor[colors.Length];
      EffectRenderer.Render(effect, PreviewDevice, time, sensors, state, next);
      if (next.SequenceEqual(colors))
        return;
      next.CopyTo(colors);
      Invalidate(Rectangle.Ceiling(RectangleF.Inflate(PreviewBounds, S(4), S(4))));
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      float sel = selection.Value, h = hover.Value;
      RectangleF card = new RectangleF(S(1), S(1), Width - S(2), Height - S(2));
      Color fill = ColorMath.Lerp(theme.Surface, theme.SurfaceHover, h);
      fill = ColorMath.Lerp(fill, Theme.Blend(theme.Surface, theme.Accent, theme.IsDark ? 0.10f : 0.05f), sel);
      using (GraphicsPath path = Theme.RoundedRect(card, S(Theme.RadiusModule)))
      using (SolidBrush brush = new SolidBrush(fill))
      using (Pen border = new Pen(ColorMath.Lerp(theme.Border, theme.Accent, sel), Math.Max(1f, S(1 + sel)))) {
        g.FillPath(brush, path);
        g.DrawPath(border, path);
      }

      float x = S(16), y = S(16);
      float chipWidth = 0;
      if (chip != null) {
        // Measured without EndEllipsis: with no width to fit, it would cut the text.
        string caption = Theme.Caption(chip);
        Size text = TextRenderer.MeasureText(caption, chipFont!, Size.Empty,
          TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        chipWidth = Math.Min(text.Width + S(18), Width / 2f);
        RectangleF chipBounds = new RectangleF(Width - S(16) - chipWidth, y, chipWidth, chipFont!.Height + S(8));
        bool own = Device != null && chip != Tr("All devices");
        using (GraphicsPath path = Theme.RoundedRect(chipBounds, S(Theme.RadiusSmall)))
        using (SolidBrush brush = new SolidBrush(own
          ? Theme.Blend(theme.Surface, theme.Accent, theme.IsDark ? 0.24f : 0.12f) : theme.SurfaceSunken))
          g.FillPath(brush, path);
        TextRenderer.DrawText(g, caption, chipFont!, Rectangle.Round(chipBounds), own ? theme.Accent : theme.TextSecondary,
          Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
      }
      int textWidth = (int)(Width - 2 * S(16) - chipWidth - S(8));
      TextRenderer.DrawText(g, Device?.Name ?? Tr("All devices"), titleFont!,
        new Rectangle((int)x, (int)y, textWidth, titleFont!.Height), theme.Text, Flags);
      y += titleFont!.Height + S(2);
      TextRenderer.DrawText(g, subtitle, subtitleFont!,
        new Rectangle((int)x, (int)y, textWidth, subtitleFont!.Height), theme.TextSecondary, Flags);

      RectangleF preview = PreviewBounds;
      LedPreview.Draw(g, preview, PreviewDevice, colors, theme, DeviceDpi / 96f);
      if (Focused && ShowFocusCues)
        using (GraphicsPath path = Theme.RoundedRect(RectangleF.Inflate(card, -S(3), -S(3)), S(Theme.RadiusModule - 2)))
        using (Pen pen = new Pen(theme.Accent, S(1.5f)))
          g.DrawPath(pen, path);
    }

    protected override void OnMouseEnter(EventArgs e) {
      base.OnMouseEnter(e);
      hover.Set(1);
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      hover.Set(0);
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location)) {
        Focus();
        OnClick(EventArgs.Empty);
      }
    }

    protected override void OnClick(EventArgs e) {
      if (e is MouseEventArgs)
        return;
      base.OnClick(e);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) {
        e.Handled = true;
        OnClick(EventArgs.Empty);
      }
    }

    protected override void OnGotFocus(EventArgs e) {
      base.OnGotFocus(e);
      Invalidate();
    }

    protected override void OnLostFocus(EventArgs e) {
      base.OnLostFocus(e);
      Invalidate();
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        foreach (Font? font in new[] { titleFont, subtitleFont, chipFont })
          font?.Dispose();
      base.Dispose(disposing);
    }
  }
}
