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
  /// The bar at the top of the window: the instrument mark, numbered page
  /// tabs (the number is the Ctrl shortcut) with an ink indicator that springs
  /// between them, Record, Export for AI and an overflow menu. Any number of
  /// tabs fits; a fifth page only needs another name in <see cref="Tabs"/>.
  /// </summary>
  public sealed class NavigationBar : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding |
      TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    private const string AppName = "Open Hardware Monitor";
    private const string ExportText = "Export for AI";
    private const int ExportTarget = 100, MoreTarget = 101, RecordTarget = 102;

    private string[] tabs = Array.Empty<string>();
    private string[] tabNumbers = Array.Empty<string>();
    private RectangleF[] tabBounds = Array.Empty<RectangleF>();
    private int selectedIndex;
    private int hoverTab = -1;
    private int pressedTarget = -1;
    private readonly AnimatedValue indicatorLeft;
    private readonly AnimatedValue indicatorWidth;
    private readonly AnimatedValue exportHover;
    private readonly AnimatedValue moreHover;
    private readonly AnimatedValue recordHover;
    private Rectangle exportBounds, moreBounds, recordBounds;
    private RectangleF recordDot;
    private string? recordingTime;
    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? appFont, tabFont, tabSelectedFont, numberFont, buttonFont, timeFont;
    private bool layoutValid;
    // A narrow window drops the name beside the mark and tightens the
    // tabs, so the tabs never slide under the buttons on the right.
    private bool showName = true;

    // The recording dot breathes at 1 Hz. A slow timer repainting only the
    // dot costs far less than running the shared frame clock for minutes.
    private readonly Timer pulseTimer = new Timer { Interval = 50 };

    public NavigationBar() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      indicatorLeft = new AnimatedValue(this, Motion.Short, Easing.Spring);
      indicatorWidth = new AnimatedValue(this, Motion.Short, Easing.Spring);
      exportHover = new AnimatedValue(this, Motion.Micro);
      exportHover.Set(0);
      moreHover = new AnimatedValue(this, Motion.Micro);
      moreHover.Set(0);
      recordHover = new AnimatedValue(this, Motion.Micro);
      recordHover.Set(0);
      AccessibleRole = AccessibleRole.PageTabList;
      pulseTimer.Tick += delegate {
        if (recordingTime == null || !Animator.Enabled || !Animator.IsOnScreen(this)) {
          pulseTimer.Enabled = false;
          return;
        }
        Invalidate(Rectangle.Ceiling(RectangleF.Inflate(recordDot, S(2), S(2))));
      };
    }

    public event EventHandler? SelectedIndexChanged;
    public event EventHandler? ExportClicked;
    public event EventHandler? RecordClicked;

    /// <summary>The elapsed time while recording, for example "02:15"; null when not recording.</summary>
    public string? RecordingTime {
      get { return recordingTime; }
      set {
        if (recordingTime == value)
          return;
        recordingTime = value;
        pulseTimer.Enabled = value != null && Animator.Enabled;
        Invalidate();
      }
    }

    /// <summary>Raised with the screen point where a menu should open.</summary>
    public event EventHandler<Point>? MoreClicked;

    public string[] Tabs {
      get { return tabs; }
      set {
        tabs = value ?? Array.Empty<string>();
        tabNumbers = new string[tabs.Length];
        for (int i = 0; i < tabs.Length; i++)
          tabNumbers[i] = (i + 1).ToString(CultureInfo.InvariantCulture);
        layoutValid = false;
        Invalidate();
      }
    }

    public int SelectedIndex {
      get { return selectedIndex; }
      set { Select(value, false); }
    }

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

    private void Select(int index, bool byUser) {
      if (index < 0 || index >= tabs.Length || index == selectedIndex && layoutValid)
        return;
      selectedIndex = index;
      EnsureLayout();
      indicatorLeft.Set(tabBounds[index].Left, byUser);
      indicatorWidth.Set(tabBounds[index].Width, byUser);
      Invalidate();
      if (byUser)
        SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && appFont != null)
        return;
      foreach (Font? font in new[] { appFont, tabFont, tabSelectedFont, numberFont, buttonFont, timeFont })
        font?.Dispose();
      fontDpi = DeviceDpi;
      appFont = Theme.CreateFont(Theme.SemiboldFamily, 10f, FontStyle.Regular, DeviceDpi);
      tabFont = Theme.CreateFont(Theme.TextFamily, 10f, FontStyle.Regular, DeviceDpi);
      tabSelectedFont = Theme.CreateFont(Theme.SemiboldFamily, 10f, FontStyle.Regular, DeviceDpi);
      numberFont = Theme.CaptionFont(DeviceDpi, 7.5f);
      buttonFont = Theme.CreateFont(Theme.SemiboldFamily, 9.5f, FontStyle.Regular, DeviceDpi);
      timeFont = Theme.FigureFont(DeviceDpi, 10.5f);
      int height = (int)Math.Round(S(52));
      if (Height != height)
        Height = height;
      layoutValid = false;
    }

    private void EnsureLayout() {
      EnsureFonts();
      if (layoutValid)
        return;
      float[] widths = new float[tabs.Length];
      float tabsWidth = 0;
      for (int i = 0; i < tabs.Length; i++) {
        widths[i] = TextRenderer.MeasureText(tabNumbers[i], numberFont!, Size.Empty, Flags).Width +
          S(6) + TextRenderer.MeasureText(tabs[i], tabSelectedFont!, Size.Empty, Flags).Width;
        tabsWidth += widths[i];
      }
      float mark = S(Theme.PageMargin) + S(22);
      float withName = mark + S(10) +
        TextRenderer.MeasureText(AppName, appFont!, Size.Empty, Flags).Width + S(28);
      float available = Width - RightClusterWidth() - S(16);
      float gap = S(24);
      float spread = tabsWidth + Math.Max(0, tabs.Length - 1) * gap;
      showName = withName + spread <= available;
      float x = showName ? withName : mark + S(20);
      if (x + spread > available)
        gap = S(14);
      tabBounds = new RectangleF[tabs.Length];
      for (int i = 0; i < tabs.Length; i++) {
        tabBounds[i] = new RectangleF(x, 0, widths[i], Height);
        x += widths[i] + gap;
      }
      layoutValid = true;
      if (selectedIndex >= 0 && selectedIndex < tabs.Length) {
        indicatorLeft.Set(tabBounds[selectedIndex].Left, false);
        indicatorWidth.Set(tabBounds[selectedIndex].Width, false);
      }
    }

    /// <summary>
    /// Room the buttons on the right take, measured for the widest state
    /// (recording, with an hour on the clock) so the tabs do not move when
    /// a recording starts.
    /// </summary>
    private float RightClusterWidth() {
      float more = S(30);
      float export = TextRenderer.MeasureText(ExportText, buttonFont!, Size.Empty, Flags).Width + S(28);
      float record = S(8) + S(8) + TextRenderer.MeasureText("Stop", buttonFont!, Size.Empty, Flags).Width +
        S(10) + TextRenderer.MeasureText("0:00:00", timeFont!, Size.Empty, Flags).Width + S(28);
      return S(Theme.PageMargin) + more + S(8) + export + S(8) + record;
    }

    protected override void OnSizeChanged(EventArgs e) {
      base.OnSizeChanged(e);
      layoutValid = false;
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      fontDpi = 0;
      Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e) {
      base.OnHandleCreated(e);
      EnsureLayout();
    }

    protected override void OnVisibleChanged(EventArgs e) {
      base.OnVisibleChanged(e);
      pulseTimer.Enabled = Visible && recordingTime != null && Animator.Enabled;
    }

    /// <summary>
    /// The mark: three level bars of a meter, the tallest in the signal
    /// colour. Drawn, not an image, so it is sharp at every DPI.
    /// </summary>
    private void DrawMark(Graphics g, RectangleF box) {
      using (GraphicsPath path = Theme.RoundedRect(box, S(Theme.RadiusControl)))
      using (SolidBrush brush = new SolidBrush(theme.Accent))
        g.FillPath(brush, path);
      float barWidth = S(3);
      float gap = S(2.5f);
      float left = box.X + (box.Width - 3 * barWidth - 2 * gap) / 2;
      float bottom = box.Bottom - S(5);
      float[] heights = { 0.40f, 0.62f, 0.86f };
      for (int i = 0; i < 3; i++) {
        float h = (box.Height - S(10)) * heights[i];
        RectangleF bar = new RectangleF(left + i * (barWidth + gap), bottom - h, barWidth, h);
        using (SolidBrush brush = new SolidBrush(i == 2 ? theme.Signal : theme.OnAccent))
          g.FillRectangle(brush, bar);
      }
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureLayout();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;

      // Bottom rule, the edge of the rack.
      using (Pen rule = new Pen(theme.Border, Math.Max(1f, S(1))))
        g.DrawLine(rule, 0, Height - 0.5f, Width, Height - 0.5f);

      float markSize = S(22);
      RectangleF mark = new RectangleF(S(Theme.PageMargin), (Height - markSize) / 2, markSize, markSize);
      DrawMark(g, mark);
      if (showName)
        TextRenderer.DrawText(g, AppName, appFont!,
          new Point((int)(mark.Right + S(10)), (int)((Height - appFont!.Height) / 2)), theme.Text, Flags);

      // Tabs: shortcut number in caption type, then the name.
      for (int i = 0; i < tabs.Length; i++) {
        bool selected = i == selectedIndex;
        bool hot = i == hoverTab;
        RectangleF bounds = tabBounds[i];
        Size numberSize = TextRenderer.MeasureText(tabNumbers[i], numberFont!, Size.Empty, Flags);
        Font font = selected ? tabSelectedFont! : tabFont!;
        float textTop = (Height - font.Height) / 2;
        float baseline = textTop + Theme.Ascent(font);
        TextRenderer.DrawText(g, tabNumbers[i], numberFont!,
          new Point((int)bounds.X, (int)Math.Round(baseline - Theme.Ascent(numberFont!))),
          selected ? theme.TextSecondary : theme.TextTertiary, Flags);
        Color color = selected || hot ? theme.Text : theme.TextSecondary;
        TextRenderer.DrawText(g, tabs[i], font,
          new Point((int)(bounds.X + numberSize.Width + S(6)), (int)textTop), color, Flags);
      }
      if (tabs.Length > 0) {
        RectangleF indicator = new RectangleF(indicatorLeft.Value, Height - S(2),
          Math.Max(S(8), indicatorWidth.Value), S(2));
        using (SolidBrush brush = new SolidBrush(theme.Accent))
          g.FillRectangle(brush, indicator);
      }

      // Right side: overflow, export, record.
      float right = Width - S(Theme.PageMargin);
      float buttonHeight = S(30);
      float top = (Height - buttonHeight) / 2;
      float radius = S(Theme.RadiusControl);

      RectangleF more = new RectangleF(right - buttonHeight, top, buttonHeight, buttonHeight);
      if (pressedTarget == MoreTarget)
        more.Inflate(-S(1), -S(1));
      float mh = moreHover.Value;
      if (mh > 0.01f) {
        using (GraphicsPath path = Theme.RoundedRect(more, radius))
        using (SolidBrush brush = new SolidBrush(ColorMath.WithAlpha(theme.SurfaceSunken, mh)))
          g.FillPath(brush, path);
      }
      using (SolidBrush dots = new SolidBrush(ColorMath.Lerp(theme.TextSecondary, theme.Text, mh))) {
        float r = S(1.6f);
        for (int i = -1; i <= 1; i++)
          g.FillEllipse(dots, more.X + more.Width / 2 - r, more.Y + more.Height / 2 + i * S(5) - r, 2 * r, 2 * r);
      }
      moreBounds = Rectangle.Round(more);

      Size exportText = TextRenderer.MeasureText(ExportText, buttonFont!, Size.Empty, Flags);
      RectangleF export = new RectangleF(more.Left - S(8) - exportText.Width - S(28), top,
        exportText.Width + S(28), buttonHeight);
      if (pressedTarget == ExportTarget)
        export.Inflate(-S(1), -S(1));
      float eh = exportHover.Value;
      using (GraphicsPath path = Theme.RoundedRect(export, radius))
      using (SolidBrush brush = new SolidBrush(ColorMath.Lerp(theme.Accent,
        Theme.Blend(theme.Accent, theme.Background, 0.16f), eh)))
        g.FillPath(brush, path);
      TextRenderer.DrawText(g, ExportText, buttonFont!, Rectangle.Round(export), theme.OnAccent,
        Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
      exportBounds = Rectangle.Round(export);

      // Record: an outlined button with a red dot; while recording the dot
      // becomes a stop square that breathes and the elapsed time runs in
      // figure type.
      bool recording = recordingTime != null;
      bool saving = recording && recordingTime!.EndsWith("…", StringComparison.Ordinal);
      string label = !recording ? "Record" : saving ? recordingTime! : "Stop";
      Size labelSize = TextRenderer.MeasureText(label, buttonFont!, Size.Empty, Flags);
      Size timeSize = recording && !saving
        ? TextRenderer.MeasureText(recordingTime!, timeFont!, Size.Empty, Flags) : Size.Empty;
      float dotSize = S(8);
      float contentWidth = dotSize + S(8) + labelSize.Width + (timeSize.Width > 0 ? S(10) + timeSize.Width : 0);
      RectangleF record = new RectangleF(export.Left - S(8) - contentWidth - S(28), top,
        contentWidth + S(28), buttonHeight);
      if (pressedTarget == RecordTarget)
        record.Inflate(-S(1), -S(1));
      float rh = recordHover.Value;
      Color fill = recording
        ? Theme.Blend(theme.Background, theme.Hot, (theme.IsDark ? 0.14f : 0.08f) + 0.06f * rh)
        : ColorMath.Lerp(theme.Background, theme.SurfaceSunken, rh);
      Color border = recording ? Theme.Blend(theme.Background, theme.Hot, 0.55f)
        : ColorMath.Lerp(theme.BorderStrong, Theme.Blend(theme.BorderStrong, theme.Text, 0.35f), rh);
      using (GraphicsPath path = Theme.RoundedRect(record, radius))
      using (SolidBrush brush = new SolidBrush(fill))
      using (Pen pen = new Pen(border, Math.Max(1f, S(1)))) {
        g.FillPath(brush, path);
        g.DrawPath(pen, path);
      }
      recordDot = new RectangleF(record.Left + S(14), record.Top + (record.Height - dotSize) / 2,
        dotSize, dotSize);
      float pulse = recording && !saving && Animator.Enabled
        ? 0.55f + 0.45f * (float)(0.5 + 0.5 * Math.Cos(Animator.Now * 2 * Math.PI)) : 1f;
      using (SolidBrush brush = new SolidBrush(ColorMath.WithAlpha(theme.Hot, pulse))) {
        if (recording)
          g.FillRectangle(brush, RectangleF.Inflate(recordDot, -S(0.5f), -S(0.5f)));
        else
          g.FillEllipse(brush, recordDot);
      }
      float textX = recordDot.Right + S(8);
      TextRenderer.DrawText(g, label, buttonFont!,
        new Rectangle((int)textX, (int)record.Top, labelSize.Width + (int)S(2), (int)record.Height),
        theme.Text, Flags | TextFormatFlags.VerticalCenter);
      if (timeSize.Width > 0)
        TextRenderer.DrawText(g, recordingTime!, timeFont!,
          new Rectangle((int)(textX + labelSize.Width + S(10)), (int)record.Top, timeSize.Width + (int)S(2),
            (int)record.Height), theme.Hot, Flags | TextFormatFlags.VerticalCenter);
      recordBounds = Rectangle.Round(record);
    }

    private int HitTab(Point location) {
      for (int i = 0; i < tabBounds.Length; i++)
        if (RectangleF.Inflate(tabBounds[i], S(10), 0).Contains(location))
          return i;
      return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      int tab = HitTab(e.Location);
      bool overExport = exportBounds.Contains(e.Location);
      bool overMore = moreBounds.Contains(e.Location);
      bool overRecord = recordBounds.Contains(e.Location);
      exportHover.Set(overExport ? 1 : 0);
      moreHover.Set(overMore ? 1 : 0);
      recordHover.Set(overRecord ? 1 : 0);
      Cursor = tab >= 0 || overExport || overMore || overRecord ? Cursors.Hand : Cursors.Default;
      if (tab != hoverTab) {
        hoverTab = tab;
        Invalidate();
      }
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      hoverTab = -1;
      pressedTarget = -1;
      exportHover.Set(0);
      moreHover.Set(0);
      recordHover.Set(0);
      Cursor = Cursors.Default;
      Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e) {
      base.OnMouseDown(e);
      if (e.Button != MouseButtons.Left)
        return;
      pressedTarget = exportBounds.Contains(e.Location) ? ExportTarget
        : moreBounds.Contains(e.Location) ? MoreTarget
        : recordBounds.Contains(e.Location) ? RecordTarget : HitTab(e.Location);
      Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (e.Button != MouseButtons.Left)
        return;
      int was = pressedTarget;
      pressedTarget = -1;
      Invalidate();
      if (was == ExportTarget && exportBounds.Contains(e.Location))
        ExportClicked?.Invoke(this, EventArgs.Empty);
      else if (was == RecordTarget && recordBounds.Contains(e.Location))
        RecordClicked?.Invoke(this, EventArgs.Empty);
      else if (was == MoreTarget && moreBounds.Contains(e.Location))
        MoreClicked?.Invoke(this, PointToScreen(new Point(moreBounds.Right, moreBounds.Bottom + (int)S(4))));
      else if (was >= 0 && was < tabs.Length && HitTab(e.Location) == was)
        Select(was, true);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        pulseTimer.Dispose();
        foreach (Font? font in new[] { appFont, tabFont, tabSelectedFont, numberFont, buttonFont, timeFont })
          font?.Dispose();
      }
      base.Dispose(disposing);
    }
  }
}
