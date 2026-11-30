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
using OpenHardwareMonitor.Hardware.GameLab;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Game lab: the frame rate of the game being played and a record of
  /// every session. A page in the main window reached from the overview
  /// (its "Playing" chip), the ⋯ menu and Settings › Game lab, rather than a
  /// ninth tab: it drills in like the sensor history, and Back or Esc
  /// returns to where it was opened.
  ///
  /// Top to bottom: the header with a lamp (live, waiting, needs
  /// administrator, off); a state card when there is something to do or
  /// nothing yet; the live module while a game runs; the games table; the
  /// chosen game in depth; and a footer on how it is measured.
  ///
  /// The page shows what it is given: the owner calls <see cref="ShowLive"/>
  /// after each sensor update while the page is on screen, and
  /// <see cref="ShowSessions"/> when the list changed. Nothing runs while
  /// it is hidden.
  /// </summary>
  public sealed class GameLabPanel : UserControl {

    private readonly GameLabHeader header;
    private readonly GameLabScroller scroller;
    private readonly HealthMessageCard stateCard;
    private readonly GameLiveCard liveCard;
    private readonly GamesTableCard games;
    private readonly GameDetailCard detail;
    private readonly GameLabFooter footer;
    private readonly HashSet<Control> shown = new HashSet<Control>();
    private Theme theme = Theme.Current;
    private Action? stateAction;
    private GameLabLive live = new GameLabLive();
    private List<GameSummary> summaries = new List<GameSummary>();
    private string? selectedExe;

    public GameLabPanel() {
      SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
      header = new GameLabHeader { Dock = DockStyle.Top };
      header.BackClicked += delegate { BackClicked?.Invoke(this, EventArgs.Empty); };
      scroller = new GameLabScroller { Dock = DockStyle.Fill, AutoScroll = true };
      scroller.Resize += delegate { LayoutContent(); };
      stateCard = new HealthMessageCard { Visible = false };
      stateCard.ActionClicked += delegate { stateAction?.Invoke(); };
      liveCard = new GameLiveCard { Visible = false };
      games = new GamesTableCard { Visible = false };
      games.GameSelected += (sender, exe) => Select(exe);
      detail = new GameDetailCard { Visible = false };
      footer = new GameLabFooter { Visible = false };
      footer.SettingsClicked += delegate { SettingsRequested?.Invoke(this, EventArgs.Empty); };
      foreach (EnergyModule module in new EnergyModule[] { liveCard, games, detail })
        module.HeightChanged += delegate { LayoutContent(); };
      foreach (Control c in new Control[] { stateCard, liveCard, games, detail, footer })
        scroller.Controls.Add(c);
      Controls.Add(scroller);
      Controls.Add(header);
      ApplyTheme();
      ShowLive(live);
    }

    /// <summary>Back, or Esc.</summary>
    public event EventHandler? BackClicked;

    /// <summary>"Game lab settings" in the footer or a state card.</summary>
    public event EventHandler? SettingsRequested;

    /// <summary>"Turn on" while Game lab is off.</summary>
    public event EventHandler? TurnOnRequested;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        ApplyTheme();
      }
    }

    /// <summary>Label of the back button: the page Game lab was opened from.</summary>
    public string BackText {
      get { return header.BackText; }
      set { header.BackText = value; }
    }

    private void ApplyTheme() {
      BackColor = theme.Background;
      scroller.BackColor = theme.Background;
      header.Theme = theme;
      stateCard.Theme = theme;
      liveCard.Theme = theme;
      games.Theme = theme;
      detail.Theme = theme;
      footer.Theme = theme;
      theme.ApplyScrollbars(scroller);
      Invalidate(true);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
      if (keyData == Keys.Escape) {
        BackClicked?.Invoke(this, EventArgs.Empty);
        return true;
      }
      return base.ProcessCmdKey(ref msg, keyData);
    }

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    private void Show(Control control, bool value) {
      if (value)
        shown.Add(control);
      else
        shown.Remove(control);
      if (control.Visible != value)
        control.Visible = value;
    }

    protected override void OnVisibleChanged(EventArgs e) {
      base.OnVisibleChanged(e);
      if (Visible)
        LayoutContent();
    }

    // ---- data ---------------------------------------------------------------------------

    /// <summary>The live state; cheap when nothing changed.</summary>
    public void ShowLive(GameLabLive value) {
      live = value;
      (string text, int kind) = GameLabText.Lamp(value);
      header.SetLamp(text, kind == 1 ? HealthLamp.Good : kind == 2 ? HealthLamp.Warm : HealthLamp.Neutral);
      UpdateState();
      if (value.Playing)
        liveCard.Bind(value);
      Show(liveCard, value.Playing);
      LayoutContent();
    }

    /// <summary>The recorded sessions, oldest first.</summary>
    public void ShowSessions(IReadOnlyList<GameSessionRecord> sessions) {
      summaries = GameLabText.Summaries(sessions);
      bool any = summaries.Count > 0;
      if (any && (selectedExe == null || !summaries.Exists(s => string.Equals(s.Exe, selectedExe, StringComparison.OrdinalIgnoreCase))))
        selectedExe = summaries[0].Exe;
      games.Bind(summaries);
      games.Selected = selectedExe;
      detail.Bind(summaries.Find(s => string.Equals(s.Exe, selectedExe, StringComparison.OrdinalIgnoreCase)), DateTime.UtcNow);
      Show(games, any);
      Show(detail, any);
      Show(footer, true);
      UpdateState();
      LayoutContent();
    }

    private void Select(string exe) {
      selectedExe = exe;
      detail.Bind(summaries.Find(s => string.Equals(s.Exe, exe, StringComparison.OrdinalIgnoreCase)), DateTime.UtcNow);
    }

    private void UpdateState() {
      bool sessions = summaries.Count > 0;
      if (live.Mode == CaptureMode.Off) {
        SetState(Tr("Game lab is off"), Tr("Turn it on to see the frame rate of the game you play and keep a record of each " +
          "session: frame rate, lows, temperatures, power and cost. Sessions recorded earlier stay below."), Tr("Turn on"),
          () => TurnOnRequested?.Invoke(this, EventArgs.Empty));
      } else if (live.Capture == CaptureState.NeedsAdministrator) {
        SetState(Tr("Frame rate capture needs administrator rights"),
          Tr("Windows lets a program read its graphics events (the method PresentMon uses, nothing is injected into games) " +
          "only with administrator rights or as a member of the Performance Log Users group. Start OHM Bench as " +
          "administrator, then start the game.") + (live.Checking != null ? " " + TrF("In front now: {0}.", live.Checking) : ""),
          null, null);
      } else if (live.Capture == CaptureState.Unavailable) {
        SetState(Tr("Frame rate capture is not available"), live.CaptureProblem ?? Tr("Windows did not start the event session."),
          null, null);
      } else if (!live.Playing && !sessions) {
        SetState(Tr("No game yet"), Tr("Start a game in full screen or borderless. Game lab notices it after a few seconds, " +
          "shows its frame rate here and keeps a record of each session. A windowed game counts once you add it to " +
          "your list of games."), Tr("Game lab settings"), () => SettingsRequested?.Invoke(this, EventArgs.Empty));
      } else {
        SetState(null, null, null, null);
      }
      Show(footer, true);
    }

    private void SetState(string? title, string? body, string? action, Action? onAction) {
      stateAction = onAction;
      if (title == null) {
        Show(stateCard, false);
        return;
      }
      if (stateCard.Title != title || stateCard.Body != body) {
        stateCard.Title = title;
        stateCard.Body = body ?? "";
      }
      stateCard.ActionText = action;
      Show(stateCard, true);
    }

    // ---- layout -------------------------------------------------------------------------

    internal void LayoutContent() {
      if (IsDisposed)
        return;
      int margin = S(Theme.PageMargin), gap = S(Theme.Gutter);
      int width = Math.Max(S(320), scroller.ClientSize.Width - 2 * margin);
      Point scroll = scroller.AutoScrollPosition;
      int y = S(4);
      int tab = 0;
      scroller.SuspendLayout();
      foreach (Control c in new Control[] { stateCard, liveCard, games, detail, footer }) {
        if (!shown.Contains(c))
          continue;
        int h = c is EnergyModule m ? m.MeasureHeight(width)
          : c is HealthMessageCard n ? n.MeasureHeight(width)
          : c is GameLabFooter f ? f.MeasureHeight(width) : 0;
        Rectangle bounds = new Rectangle(margin + scroll.X, y + scroll.Y + (c == footer ? S(4) - gap : 0), width, h);
        if (c.Bounds != bounds)
          c.Bounds = bounds;
        c.TabIndex = tab++;
        y += h + gap;
      }
      scroller.AutoScrollMargin = new Size(0, margin);
      scroller.ResumeLayout(true);
      header.RightInset = Math.Max(0, scroller.Width - scroller.ClientSize.Width);
    }

    /// <summary>Keeps the scroll position when a child takes focus.</summary>
    private sealed class GameLabScroller : Panel {
      public GameLabScroller() {
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
      }

      protected override Point ScrollToControl(Control activeControl) {
        return DisplayRectangle.Location;
      }
    }
  }

  /// <summary>Back to where it was opened, the page title and summary, and the capture lamp.</summary>
  internal sealed class GameLabHeader : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
    private static string TitleText => Tr("Game lab");
    private static string SubtitleText => Tr("Frame rate, lows and what held them back, for every game you play. " +
      "Measured from Windows' own graphics events; nothing is injected into games.");

    private readonly ModernButton back;
    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? titleFont, subtitleFont, lampFont;
    private string lamp = "";
    private HealthLamp lampKind;
    private string backText = Tr("Overview");
    private int rightInset;

    public GameLabHeader() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      // Outlined, like Back on the sensor history and PCs pages; a real button, so Tab reaches it.
      back = new ModernButton { Kind = ButtonKind.Secondary, Text = "‹  " + backText, AccessibleName = Tr("Back") };
      back.Click += delegate { BackClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(back);
    }

    public event EventHandler? BackClicked;

    public string BackText {
      get { return backText; }
      set {
        backText = string.IsNullOrEmpty(value) ? Tr("Back") : value;
        back.Text = "‹  " + backText;
        UpdateHeight();
      }
    }

    public int RightInset {
      get { return rightInset; }
      set {
        if (rightInset == value)
          return;
        rightInset = value;
        Invalidate();
      }
    }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        back.Theme = theme;
        back.BackColor = theme.Background;
        back.SurfaceColor = theme.Background;
        Invalidate(true);
      }
    }

    public void SetLamp(string text, HealthLamp kind) {
      if (lamp == text && lampKind == kind)
        return;
      lamp = text;
      lampKind = kind;
      AccessibleName = TitleText + ": " + text;
      Invalidate();
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      foreach (Font? font in new[] { titleFont, subtitleFont, lampFont })
        font?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.HeadingFamily, 17f, FontStyle.Regular, DeviceDpi);
      subtitleFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
      lampFont = Theme.CaptionFont(DeviceDpi, 8f);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      fontDpi = 0;
      UpdateHeight();
    }

    protected override void OnSizeChanged(EventArgs e) {
      base.OnSizeChanged(e);
      UpdateHeight();
    }

    protected override void OnHandleCreated(EventArgs e) {
      base.OnHandleCreated(e);
      UpdateHeight();
    }

    private void UpdateHeight() {
      int height = Render(null);
      if (Height != height)
        Height = height;
    }

    private int Render(Graphics? g) {
      EnsureFonts();
      int margin = (int)S(Theme.PageMargin);
      int width = Math.Max(100, Width - 2 * margin);
      Size button = back.GetPreferredSize(Size.Empty);
      // The same row as the other drill-in pages: 16 px from the top, 34 px tall, the title 14 px below.
      Rectangle backBounds = new Rectangle(margin, (int)(S(16) + (S(34) - button.Height) / 2), button.Width, button.Height);
      if (g == null && back.Bounds != backBounds)
        back.Bounds = backBounds;
      float y = S(16) + S(34) + S(14);
      if (g != null) {
        TextRenderer.DrawText(g, TitleText, titleFont!, new Point(margin, (int)y), theme.Text, Flags | TextFormatFlags.SingleLine);
        if (lamp.Length > 0) {
          Size text = TextRenderer.MeasureText(Theme.Caption(lamp), lampFont!, Size.Empty, Flags | TextFormatFlags.SingleLine);
          Size chip = new Size((int)(S(8) + S(6) + S(7) + text.Width + S(9)), (int)(lampFont!.Height + S(8)));
          DrawLamp(g, new Rectangle(Width - margin - rightInset - chip.Width,
            (int)(y + (titleFont!.Height - chip.Height) / 2), chip.Width, chip.Height));
        }
      }
      y += titleFont!.Height + S(6);
      Size subtitle = TextRenderer.MeasureText(SubtitleText, subtitleFont!, new Size(width, int.MaxValue),
        Flags | TextFormatFlags.WordBreak);
      if (g != null)
        TextRenderer.DrawText(g, SubtitleText, subtitleFont!, new Rectangle(margin, (int)y, width, subtitle.Height),
          theme.TextSecondary, Flags | TextFormatFlags.WordBreak);
      y += subtitle.Height;
      return (int)Math.Ceiling(y + S(16));
    }

    private void DrawLamp(Graphics g, Rectangle chip) {
      Color tint = lampKind == HealthLamp.Good ? theme.Signal
        : lampKind == HealthLamp.Warm ? theme.Warm
        : lampKind == HealthLamp.Hot ? theme.Hot : theme.TextTertiary;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using (GraphicsPath path = Theme.RoundedRect(chip, S(Theme.RadiusSmall))) {
        g.FillPath(PaintCache.Brush(Theme.Blend(theme.Background, tint, theme.IsDark ? 0.10f : 0.07f)), path);
        g.DrawPath(PaintCache.Pen(Theme.Blend(theme.Background, tint, 0.55f), Math.Max(1f, S(1))), path);
      }
      float dot = S(6);
      g.FillRectangle(PaintCache.Brush(tint), chip.Left + S(8), chip.Top + (chip.Height - dot) / 2, dot, dot);
      string text = Theme.Caption(lamp);
      Size size = TextRenderer.MeasureText(text, lampFont!, Size.Empty, Flags | TextFormatFlags.SingleLine);
      TextRenderer.DrawText(g, text, lampFont!, new Point((int)(chip.Left + S(8) + dot + S(7)),
        chip.Top + (chip.Height - size.Height) / 2),
        lampKind == HealthLamp.Neutral ? theme.TextSecondary
          : Theme.Blend(tint, theme.Text, theme.IsDark ? 0.25f : 0.35f), Flags | TextFormatFlags.SingleLine);
    }

    protected override void OnPaint(PaintEventArgs e) {
      e.Graphics.Clear(theme.Background);
      Render(e.Graphics);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        foreach (Font? font in new[] { titleFont, subtitleFont, lampFont })
          font?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>How the figures are made and where they are kept, and the way to the settings.</summary>
  internal sealed class GameLabFooter : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;
    private static string Text1 => Tr(
      "Frame times are the time between two presents of the game's swap chain, from Windows' DXGI, Direct3D 9 and " +
      "graphics kernel events (the PresentMon method). Average FPS is frames over time. The 1 % and 0.1 % lows are " +
      "1000 divided by the 99th and 99.9th percentile frame time (PresentMon's percentile, CapFrameX's P1 and P0.1). " +
      "Stability is the 1 % low as a share of the average. Per game, the 1 % low is the average of its sessions' lows, " +
      "weighted by playing time. Energy and cost come from the Energy page's figure, so they are as exact as it is. " +
      "Sessions shorter than a minute are not kept. Everything stays on this PC, in game-sessions.json in the data folder.");

    private readonly ModernButton settingsButton;
    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? bodyFont;
    private Rectangle textBounds;

    public GameLabFooter() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      settingsButton = new ModernButton { Text = Tr("Game lab settings"), Kind = ButtonKind.Subtle };
      settingsButton.Click += delegate { SettingsClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(settingsButton);
    }

    public event EventHandler? SettingsClicked;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        settingsButton.Theme = theme;
        settingsButton.BackColor = theme.Background;
        settingsButton.SurfaceColor = theme.Background;
        Invalidate(true);
      }
    }

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && bodyFont != null)
        return;
      bodyFont?.Dispose();
      fontDpi = DeviceDpi;
      bodyFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, DeviceDpi);
    }

    public int MeasureHeight(int width) {
      EnsureFonts();
      int textWidth = Math.Min(width, S(860));
      int y = S(8);
      int height = TextRenderer.MeasureText(Text1, bodyFont!, new Size(textWidth, int.MaxValue), Flags).Height;
      textBounds = new Rectangle(0, y, textWidth, height);
      y += height + S(14);
      Size settings = settingsButton.GetPreferredSize(Size.Empty);
      Rectangle s = new Rectangle(-S(10), y, settings.Width, settings.Height);
      if (settingsButton.Bounds != s)
        settingsButton.Bounds = s;
      return y + settings.Height + S(4);
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      e.Graphics.Clear(theme.Background);
      TextRenderer.DrawText(e.Graphics, Text1, bodyFont!, textBounds, theme.TextTertiary, Flags);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        bodyFont?.Dispose();
      base.Dispose(disposing);
    }
  }
}
