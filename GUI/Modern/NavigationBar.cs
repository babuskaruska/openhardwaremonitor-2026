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

    private const string AppName = "OHM Bench";
    private static string FullExportText => Tr("Export for AI");
    // A longer language at a narrow width: the shorter word for the same button.
    private string ExportText => compactExport ? TrC("short", "Export for AI") : FullExportText;
    private bool compactExport;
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
    private Font? appFont, tabFont, tabSelectedFont, numberFont, buttonFont, timeFont, versionFont;
    // Slightly smaller tab type, the last resort for long languages in a narrow window.
    private Font? smallTabFont, smallTabSelectedFont;
    private bool smallTabs;
    private bool layoutValid;
    // A narrow window first drops the name beside the mark, keeping the
    // version, then the version too, and tightens the tabs, so the tabs
    // never slide under the buttons on the right.
    private bool showName = true;
    private bool showVersion = true;
    private bool showNumbers = true;
    // Before the version goes, the Record button drops its word and keeps
    // the dot (and the elapsed time while recording).
    private bool compactRecord;
    private RectangleF versionPill;
    private string version = ShortVersion(Application.ProductVersion);

    // The recording dot breathes at 1 Hz. A slow timer repainting only the
    // dot costs far less than running the shared frame clock for minutes.
    private readonly Timer pulseTimer = new Timer { Interval = 50 };

    // Names the buttons that show no word: the menu, and Record when compact.
    private readonly ToolTip tip = new ToolTip { InitialDelay = 500, ShowAlways = false };
    private string? tipText;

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

    private int markedTab = -1;
    private Severity markSeverity;

    /// <summary>
    /// A small square lamp after one tab's name, for work that goes on while
    /// another page is open (a stability test running, or its result); -1
    /// for none. It sits in the gap after the name, so no tab moves.
    /// </summary>
    public void SetTabMark(int index, Severity severity) {
      if (markedTab == index && markSeverity == severity)
        return;
      markedTab = index;
      markSeverity = severity;
      Invalidate();
    }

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

    /// <summary>The version shown after the name, for example "0.16.0".</summary>
    public string Version {
      get { return version; }
      set {
        version = ShortVersion(value);
        layoutValid = false;
        Invalidate();
      }
    }

    /// <summary>"0.16.0+abc123" becomes "0.16.0": the build hash is for the About box.</summary>
    internal static string ShortVersion(string? value) {
      if (string.IsNullOrWhiteSpace(value))
        return "";
      string text = value!.Trim();
      int plus = text.IndexOf('+');
      return plus >= 0 ? text.Substring(0, plus) : text;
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
      foreach (Font? font in new[] { appFont, tabFont, tabSelectedFont, numberFont, buttonFont, timeFont, versionFont, smallTabFont, smallTabSelectedFont })
        font?.Dispose();
      fontDpi = DeviceDpi;
      appFont = Theme.CreateFont(Theme.SemiboldFamily, 10f, FontStyle.Regular, DeviceDpi);
      tabFont = Theme.CreateFont(Theme.TextFamily, 10f, FontStyle.Regular, DeviceDpi);
      tabSelectedFont = Theme.CreateFont(Theme.SemiboldFamily, 10f, FontStyle.Regular, DeviceDpi);
      smallTabFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
      smallTabSelectedFont = Theme.CreateFont(Theme.SemiboldFamily, 9f, FontStyle.Regular, DeviceDpi);
      numberFont = Theme.CaptionFont(DeviceDpi, 7.5f);
      buttonFont = Theme.CreateFont(Theme.SemiboldFamily, 9.5f, FontStyle.Regular, DeviceDpi);
      timeFont = Theme.FigureFont(DeviceDpi, 10.5f);
      versionFont = Theme.FigureFont(DeviceDpi, 8f);
      int height = (int)Math.Round(S(52));
      if (Height != height)
        Height = height;
      layoutValid = false;
    }

    private void EnsureLayout() {
      EnsureFonts();
      if (layoutValid)
        return;
      smallTabs = false;
    measure:
      float[] widths = new float[tabs.Length];
      float[] bare = new float[tabs.Length];
      float tabsWidth = 0, bareWidth = 0;
      for (int i = 0; i < tabs.Length; i++) {
        bare[i] = TextRenderer.MeasureText(tabs[i], smallTabs ? smallTabSelectedFont! : tabSelectedFont!, Size.Empty, Flags).Width;
        widths[i] = TextRenderer.MeasureText(tabNumbers[i], numberFont!, Size.Empty, Flags).Width + S(6) + bare[i];
        tabsWidth += widths[i];
        bareWidth += bare[i];
      }
      float mark = S(Theme.PageMargin) + S(22);
      float pill = version.Length == 0 ? 0
        : TextRenderer.MeasureText(version, versionFont!, Size.Empty, Flags).Width + S(12);
      float nameWidth = TextRenderer.MeasureText(AppName, appFont!, Size.Empty, Flags).Width;
      float withName = mark + S(10) + nameWidth + (pill > 0 ? S(8) + pill : 0) + S(28);
      float withVersion = pill > 0 ? mark + S(10) + pill + S(22) : mark + S(20);
      float alone = mark + S(20);
      int gaps = Math.Max(0, tabs.Length - 1);

      // From the roomiest layout down: the name and version stay as long as
      // possible (people asked to see them), the Ctrl numbers go before the
      // version, the version last.
      (float Start, bool Name, bool Version, bool Numbers, float Gap)[] layouts = {
        (withName, true, true, true, S(24)),
        (withName, true, true, true, S(14)),
        (withName, true, true, false, S(14)),
        (withVersion, false, true, true, S(14)),
        (withVersion, false, true, false, S(14)),
        (alone, false, false, false, S(12)),
        (alone, false, false, false, S(8)),
        // Longer languages (German, Polish) at the narrowest windows.
        (alone, false, false, false, S(4)),
      };
      // Index of the roomiest layout that fits, or layouts.Length when none does.
      int Choose(float available) {
        for (int i = 0; i < layouts.Length; i++) {
          float spread = (layouts[i].Numbers ? tabsWidth : bareWidth) + gaps * layouts[i].Gap;
          if (layouts[i].Start + spread <= available)
            return i;
        }
        return layouts.Length;
      }
      compactExport = false;
      int full = Choose(Width - RightClusterWidth(false) - S(28));
      int compact = Choose(Width - RightClusterWidth(true) - S(28));
      if (compact == layouts.Length) {
        // Nothing fits even with the short Record button (a long language
        // at a narrow width): the export button takes its short word too.
        compactExport = true;
        full = Choose(Width - RightClusterWidth(false) - S(28));
        compact = Choose(Width - RightClusterWidth(true) - S(28));
        if (compact == layouts.Length && !smallTabs) {
          // Still too wide: the tab names a point smaller.
          smallTabs = true;
          goto measure;
        }
      }
      // The word on the Record button goes before the version does, and
      // before the tabs would run under the buttons.
      compactRecord = full == layouts.Length ||
        (compact < full && (layouts[compact].Version && !layouts[full].Version ||
          layouts[compact].Name && !layouts[full].Name));
      var chosen = layouts[Math.Min(layouts.Length - 1, compactRecord ? compact : full)];
      showName = chosen.Name;
      showVersion = chosen.Version && pill > 0;
      showNumbers = chosen.Numbers;
      float x = chosen.Start;
      float gap = chosen.Gap;
      if (!showNumbers)
        widths = bare;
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
    private float RightClusterWidth(bool compact) {
      float more = S(30);
      float export = TextRenderer.MeasureText(ExportText, buttonFont!, Size.Empty, Flags).Width + S(28);
      float time = TextRenderer.MeasureText("00:00:00", timeFont!, Size.Empty, Flags).Width;
      // The gap before the button, the dot, the space after the dot, the time and the padding.
      float record = compact ? S(8) + S(8) + S(8) + time + S(28)
        : S(8) + S(8) + S(8) + TextRenderer.MeasureText(Tr("Stop"), buttonFont!, Size.Empty, Flags).Width + S(10) + time + S(28);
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

    /// <summary>The application's mark (<see cref="Mark"/>), drawn so it is sharp at every DPI.</summary>
    private static void DrawMark(Graphics g, RectangleF box) {
      Mark.Draw(g, box);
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
      float nameTop = (Height - appFont!.Height) / 2;
      float versionLeft = mark.Right + S(10);
      if (showName) {
        TextRenderer.DrawText(g, AppName, appFont!, new Point((int)versionLeft, (int)nameTop), theme.Text, Flags);
        versionLeft += TextRenderer.MeasureText(AppName, appFont!, Size.Empty, Flags).Width + S(8);
      }
      versionPill = RectangleF.Empty;
      if (showVersion) {
        // A quiet pill in figure type, centred on the name's line.
        Size text = TextRenderer.MeasureText(version, versionFont!, Size.Empty, Flags);
        float pillHeight = text.Height + S(4);
        versionPill = new RectangleF(versionLeft, (Height - pillHeight) / 2, text.Width + S(12), pillHeight);
        using (GraphicsPath path = Theme.RoundedRect(versionPill, pillHeight / 2))
        using (SolidBrush pillFill = new SolidBrush(theme.SurfaceSunken))
        using (Pen pen = new Pen(theme.Border, Math.Max(1f, S(1)))) {
          g.FillPath(pillFill, path);
          g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, version, versionFont!, Rectangle.Round(versionPill), theme.TextSecondary,
          Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
      }

      // Tabs: shortcut number in caption type, then the name.
      for (int i = 0; i < tabs.Length; i++) {
        bool selected = i == selectedIndex;
        bool hot = i == hoverTab;
        RectangleF bounds = tabBounds[i];
        Font font = smallTabs ? (selected ? smallTabSelectedFont! : smallTabFont!) : selected ? tabSelectedFont! : tabFont!;
        float textTop = (Height - font.Height) / 2;
        float baseline = textTop + Theme.Ascent(font);
        float nameX = bounds.X;
        if (showNumbers) {
          Size numberSize = TextRenderer.MeasureText(tabNumbers[i], numberFont!, Size.Empty, Flags);
          TextRenderer.DrawText(g, tabNumbers[i], numberFont!,
            new Point((int)bounds.X, (int)Math.Round(baseline - Theme.Ascent(numberFont!))),
            selected ? theme.TextSecondary : theme.TextTertiary, Flags);
          nameX += numberSize.Width + S(6);
        }
        Color color = selected || hot ? theme.Text : theme.TextSecondary;
        TextRenderer.DrawText(g, tabs[i], font, new Point((int)nameX, (int)textTop), color, Flags);
        if (i == markedTab) {
          float nameWidth = TextRenderer.MeasureText(tabs[i], font, Size.Empty, Flags).Width;
          // Small enough to leave air before the next tab at the tightest gap (8 px).
          float lamp = S(4.5f);
          using (SolidBrush brush = new SolidBrush(theme.ForSeverity(markSeverity)))
            g.FillRectangle(brush, nameX + nameWidth + S(1), textTop + S(2), lamp, lamp);
        }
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
      string label = !recording ? Tr("Record") : saving ? recordingTime! : Tr("Stop");
      if (compactRecord && !saving)
        label = "";
      Size labelSize = label.Length == 0 ? Size.Empty : TextRenderer.MeasureText(label, buttonFont!, Size.Empty, Flags);
      Size timeSize = recording && !saving
        ? TextRenderer.MeasureText(recordingTime!, timeFont!, Size.Empty, Flags) : Size.Empty;
      float dotSize = S(8);
      float contentWidth = label.Length == 0 && timeSize.Width == 0 ? dotSize
        : dotSize + S(8) + labelSize.Width + (timeSize.Width > 0 ? (labelSize.Width > 0 ? S(10) : 0) + timeSize.Width : 0);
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
      if (labelSize.Width > 0)
        TextRenderer.DrawText(g, label, buttonFont!,
          new Rectangle((int)textX, (int)record.Top, labelSize.Width + (int)S(2), (int)record.Height),
          theme.Text, Flags | TextFormatFlags.VerticalCenter);
      if (timeSize.Width > 0)
        TextRenderer.DrawText(g, recordingTime!, timeFont!,
          new Rectangle((int)(textX + labelSize.Width + (labelSize.Width > 0 ? S(10) : 0)), (int)record.Top, timeSize.Width + (int)S(2),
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
      string? want = overMore ? Tr("More (F10)")
        : overRecord && compactRecord ? (recordingTime != null ? Tr("Stop recording (Ctrl+Shift+R)") : Tr("Record (Ctrl+Shift+R)"))
        : overExport && compactExport ? FullExportText
        : null;
      if (want != tipText) {
        tipText = want;
        tip.SetToolTip(this, want);
      }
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
      tipText = null;
      tip.SetToolTip(this, null);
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

    protected override AccessibleObject CreateAccessibilityInstance() {
      return new BarAccessible(this);
    }

    /// <summary>
    /// Screen readers see the tabs as page tabs (with their Ctrl shortcut)
    /// and the three buttons on the right, although all are drawn.
    /// </summary>
    private sealed class BarAccessible : ControlAccessibleObject {

      private readonly NavigationBar bar;

      public BarAccessible(NavigationBar bar) : base(bar) {
        this.bar = bar;
      }

      public override AccessibleRole Role {
        get { return AccessibleRole.PageTabList; }
      }

      public override string? Name {
        get { return Tr("Pages"); }
      }

      public override int GetChildCount() {
        return bar.tabs.Length + 3;
      }

      public override AccessibleObject? GetChild(int index) {
        return index >= 0 && index < GetChildCount() ? new PartAccessible(bar, index) : null;
      }

      public override AccessibleObject? GetSelected() {
        return bar.selectedIndex >= 0 && bar.selectedIndex < bar.tabs.Length
          ? new PartAccessible(bar, bar.selectedIndex) : null;
      }
    }

    /// <summary>A tab (0 to n-1), then Record, Export for AI and More.</summary>
    private sealed class PartAccessible : AccessibleObject {

      private readonly NavigationBar bar;
      private readonly int index;

      public PartAccessible(NavigationBar bar, int index) {
        this.bar = bar;
        this.index = index;
      }

      private int Button {
        get { return index - bar.tabs.Length; }
      }

      public override string? Name {
        get {
          if (index < bar.tabs.Length)
            return bar.tabs[index];
          switch (Button) {
            case 0: return bar.recordingTime != null ? Tr("Stop recording") : Tr("Record");
            case 1: return FullExportText;
            default: return Tr("More");
          }
        }
      }

      public override string? KeyboardShortcut {
        get {
          if (index < bar.tabs.Length)
            return index < 9 ? TrF("Ctrl+{0}", (index + 1).ToString(CultureInfo.InvariantCulture)) : null;
          switch (Button) {
            case 0: return Tr("Ctrl+Shift+R");
            case 1: return Tr("Ctrl+E");
            default: return "F10";
          }
        }
      }

      public override string? Value {
        get { return Button == 0 ? bar.recordingTime : null; }
      }

      public override AccessibleRole Role {
        get { return index < bar.tabs.Length ? AccessibleRole.PageTab : AccessibleRole.PushButton; }
      }

      public override AccessibleObject? Parent {
        get { return bar.AccessibilityObject; }
      }

      public override AccessibleStates State {
        get {
          if (index >= bar.tabs.Length)
            return AccessibleStates.None;
          AccessibleStates state = AccessibleStates.Selectable;
          if (index == bar.selectedIndex)
            state |= AccessibleStates.Selected;
          return state;
        }
      }

      public override Rectangle Bounds {
        get {
          bar.EnsureLayout();
          Rectangle local = index < bar.tabs.Length ? Rectangle.Round(bar.tabBounds[index])
            : Button == 0 ? bar.recordBounds : Button == 1 ? bar.exportBounds : bar.moreBounds;
          return bar.RectangleToScreen(local);
        }
      }

      public override string DefaultAction {
        get { return index < bar.tabs.Length ? Tr("Open") : Tr("Press"); }
      }

      public override void DoDefaultAction() {
        if (index < bar.tabs.Length)
          bar.Select(index, true);
        else if (Button == 0)
          bar.RecordClicked?.Invoke(bar, EventArgs.Empty);
        else if (Button == 1)
          bar.ExportClicked?.Invoke(bar, EventArgs.Empty);
        else
          bar.ShowMore();
      }

      public override void Select(AccessibleSelection flags) {
        if (index < bar.tabs.Length && (flags & (AccessibleSelection.TakeSelection | AccessibleSelection.AddSelection)) != 0)
          DoDefaultAction();
      }
    }

    /// <summary>Opens the ⋯ menu under its button, as a click does; F10 calls it.</summary>
    public void ShowMore() {
      EnsureLayout();
      MoreClicked?.Invoke(this, PointToScreen(new Point(moreBounds.Right, moreBounds.Bottom + (int)S(4))));
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        pulseTimer.Dispose();
        tip.Dispose();
        foreach (Font? font in new[] { appFont, tabFont, tabSelectedFont, numberFont, buttonFont, timeFont, versionFont, smallTabFont, smallTabSelectedFont })
          font?.Dispose();
      }
      base.Dispose(disposing);
    }
  }
}
