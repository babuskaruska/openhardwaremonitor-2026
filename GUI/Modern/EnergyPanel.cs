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
using OpenHardwareMonitor.Hardware.Energy;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The Energy page: what the whole PC draws from the wall, the energy it
  /// used and what running it costs.
  ///
  /// Top to bottom: the header with where the figure comes from; the hero
  /// (live watts, the parts, now / today / this month / all time); notices
  /// (no price yet, processor power estimated); energy use by hour, day or
  /// month; the price for today and tomorrow; what it means in plain words;
  /// and a footer on how the figure is made.
  ///
  /// The page shows what it is given and never polls: the owner calls
  /// <see cref="ShowReport"/> and <see cref="SetLive"/> while the page is on
  /// screen, and nothing at all while it is hidden. Each module repaints
  /// only when its own content changed.
  /// </summary>
  public sealed class EnergyPanel : UserControl {

    private readonly EnergyHeader header;
    private readonly EnergyScroller scroller;
    private readonly HealthMessageCard stateCard;
    private readonly HealthMessageCard priceNotice;
    private readonly HealthMessageCard accessNotice;
    private readonly EnergyHeroCard hero;
    private readonly EnergyUsageCard usage;
    private readonly EnergyPriceCard prices;
    private readonly EnergyInsightsCard insights;
    private readonly EnergyFooter footer;
    private Theme theme = Theme.Current;
    private Action? stateAction;
    private EnergyReport? report;
    private string? slowShape;
    private DateTime slowBoundUtc;

    // Which parts are on; kept here because a child's Visible reads false
    // while the page itself is hidden, and the page lays out before it shows.
    private readonly HashSet<Control> shown = new HashSet<Control>();

    public EnergyPanel() {
      SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
      header = new EnergyHeader { Dock = DockStyle.Top };
      scroller = new EnergyScroller { Dock = DockStyle.Fill, AutoScroll = true };
      scroller.Resize += delegate { LayoutContent(); };

      stateCard = new HealthMessageCard { Visible = false };
      stateCard.ActionClicked += delegate { stateAction?.Invoke(); };
      priceNotice = new HealthMessageCard {
        Visible = false,
        Title = Tr("Add your electricity price to see what it costs"),
        Body = Tr("A fixed price, day and night prices, or the hourly exchange price for your area (Nord Pool). " +
          "Until then, energy is shown in kWh, and everything recorded so far gets its cost once a price is set."),
        ActionText = Tr("Add price")
      };
      priceNotice.ActionClicked += delegate { PriceSettingsRequested?.Invoke(this, EventArgs.Empty); };
      accessNotice = new HealthMessageCard {
        Visible = false,
        Title = Tr("The processor's power is estimated from its load"),
        Body = Tr("Windows only lets OHM Bench read the processor's power sensor through the PawnIO " +
          "driver. Until it is set up, the processor's share is a rule of thumb, so the total can be off by " +
          "tens of watts. Graphics cards report their own power as usual."),
        ActionText = Tr("Set up")
      };
      accessNotice.ActionClicked += delegate { SetUpAccessRequested?.Invoke(this, EventArgs.Empty); };
      hero = new EnergyHeroCard();
      usage = new EnergyUsageCard();
      prices = new EnergyPriceCard();
      insights = new EnergyInsightsCard();
      footer = new EnergyFooter();
      footer.SettingsClicked += delegate { SettingsRequested?.Invoke(this, EventArgs.Empty); };
      footer.CalibrateClicked += delegate { CalibrateRequested?.Invoke(this, EventArgs.Empty); };
      foreach (EnergyModule module in new EnergyModule[] { hero, usage, prices, insights }) {
        module.Visible = false;
        module.HeightChanged += delegate { LayoutContent(); };
      }
      footer.Visible = false;

      foreach (Control c in new Control[] { stateCard, hero, priceNotice, accessNotice, usage, prices, insights, footer })
        scroller.Controls.Add(c);
      Controls.Add(scroller);
      Controls.Add(header);
      ApplyTheme();
    }

    /// <summary>"Add price" on the notice: open Settings › Energy.</summary>
    public event EventHandler? PriceSettingsRequested;

    /// <summary>"Energy settings" in the footer.</summary>
    public event EventHandler? SettingsRequested;

    /// <summary>"Calibrate with a wall meter" in the footer.</summary>
    public event EventHandler? CalibrateRequested;

    /// <summary>"Set up" on the processor power notice (PawnIO).</summary>
    public event EventHandler? SetUpAccessRequested;

    /// <summary>"Turn on" while tracking is off.</summary>
    public event EventHandler? TurnOnRequested;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        ApplyTheme();
      }
    }

    /// <summary>The report on screen, or null.</summary>
    public EnergyReport? Report {
      get { return report; }
    }

    private void ApplyTheme() {
      BackColor = theme.Background;
      scroller.BackColor = theme.Background;
      header.Theme = theme;
      stateCard.Theme = theme;
      priceNotice.Theme = theme;
      accessNotice.Theme = theme;
      hero.Theme = theme;
      usage.Theme = theme;
      prices.Theme = theme;
      insights.Theme = theme;
      footer.Theme = theme;
      theme.ApplyScrollbars(scroller);
      Invalidate(true);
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

    // ---- state ----------------------------------------------------------------------

    /// <summary>While the history is still being read.</summary>
    public void ShowStarting() {
      report = null;
      header.SetLamp(Tr("Starting"), HealthLamp.Neutral);
      header.Note = null;
      SetState(Tr("Reading the energy history"), Tr("This takes a moment."), null, null);
      foreach (Control c in new Control[] { hero, priceNotice, accessNotice, usage, prices, insights, footer })
        Show(c, false);
      LayoutContent();
    }

    /// <summary>Shows a report. Cheap when nothing changed: modules compare their content and repaint only then.</summary>
    public void ShowReport(EnergyReport value, bool enabled) {
      report = value;
      if (!enabled) {
        header.SetLamp(Tr("Off"), HealthLamp.Neutral);
        header.Note = null;
        SetState(Tr("Energy tracking is off"), Tr("Turn it on to see what the PC draws from the wall, how much energy it " +
          "uses and what that costs. What was recorded so far is kept."), Tr("Turn on"),
          () => TurnOnRequested?.Invoke(this, EventArgs.Empty));
        foreach (Control c in new Control[] { hero, priceNotice, accessNotice, usage, prices, insights, footer })
          Show(c, false);
        LayoutContent();
        return;
      }

      bool anything = value.Now != null || (value.AllTime != null && value.AllTime.CoveredHours > 0);
      if (!anything) {
        header.SetLamp(Tr("Waiting"), HealthLamp.Neutral);
        header.Note = null;
        SetState(Tr("No power readings yet"), Tr("The figure from the wall is worked out from the processor's and the " +
          "graphics card's power sensors, plus an estimate for the rest of the PC. They report a few seconds after " +
          "start. If nothing appears, the processor may need full sensor access (Settings › Hardware access)."),
          null, null);
        foreach (Control c in new Control[] { hero, priceNotice, accessNotice, usage, prices, insights })
          Show(c, false);
        Show(footer, true);
        footer.Bind(value);
        LayoutContent();
        return;
      }

      SetState(null, null, null, null);
      PowerSource source = value.Now?.Source ?? PowerSource.Estimated;
      header.SetLamp(EnergyText.Source(source), source == PowerSource.Estimated ? HealthLamp.Neutral : HealthLamp.Good);
      header.Note = value.TrackingSinceUtc is DateTime since
        ? TrF("Counting since {0}, while OHM Bench runs", EnergyText.Date(since.ToLocalTime()))
        : null;

      hero.Bind(value);
      bool showPrices = value.PriceMode == PriceMode.Spot || (value.PriceMode == PriceMode.DayNight && value.Prices.Count > 0);
      // The hero follows every reading; the charts and sentences change with
      // the hour or new prices, so they are rebound every ten seconds, or at
      // once when the shape of the report changed (settings, a new day, prices).
      string shape = value.PriceMode + "|" + value.Prices.Count + "|" + value.Hours.Count + "|" + value.Days.Count + "|" +
        value.CurrencyCode + "|" + value.TypicalIdleWatts + "|" + value.TypicalHeavyWatts + "|" + (value.Today == null) +
        "|" + value.PriceProblem + "|" + value.PricesUpdatedUtc + "|" + shown.Contains(usage);
      DateTime now = DateTime.UtcNow;
      if (shape != slowShape || (now - slowBoundUtc).Duration() >= TimeSpan.FromSeconds(10)) {
        slowShape = shape;
        slowBoundUtc = now;
        usage.Bind(value);
        if (showPrices)
          prices.Bind(value);
        insights.Bind(value);
        footer.Bind(value);
      }

      Show(hero, true);
      Show(priceNotice, value.PriceMode == PriceMode.None);
      Show(accessNotice, value.CpuPowerEstimated);
      Show(usage, true);
      Show(prices, showPrices);
      Show(insights, true);
      Show(footer, true);
      LayoutContent();
    }

    /// <summary>The smoothed live reading and the last five minutes; every sensor update while the page shows.</summary>
    public void SetLive(double watts, float[] trend, int count, int next) {
      if (shown.Contains(hero))
        hero.SetLive(watts, trend, count, next);
    }

    private void SetState(string? title, string? body, string? action, Action? onAction) {
      stateAction = onAction;
      if (title == null) {
        Show(stateCard, false);
        return;
      }
      stateCard.Title = title;
      stateCard.Body = body ?? "";
      stateCard.ActionText = action;
      Show(stateCard, true);
    }

    // ---- layout ---------------------------------------------------------------------

    internal void LayoutContent() {
      if (IsDisposed)
        return;
      int margin = S(Theme.PageMargin), gap = S(Theme.Gutter);
      int width = Math.Max(S(320), scroller.ClientSize.Width - 2 * margin);
      Point scroll = scroller.AutoScrollPosition;
      int y = S(4);
      int tab = 0;
      scroller.SuspendLayout();

      void Place(Control control, int x, int top, int w, int h) {
        Rectangle bounds = new Rectangle(x + scroll.X, top + scroll.Y, w, h);
        if (control.Bounds != bounds)
          control.Bounds = bounds;
        control.TabIndex = tab++;
      }

      int Height(Control c, int w) {
        return c is EnergyModule m ? m.MeasureHeight(w) : c is HealthMessageCard n ? n.MeasureHeight(w) : 0;
      }

      foreach (Control c in new Control[] { stateCard, hero, priceNotice, accessNotice }) {
        if (!shown.Contains(c))
          continue;
        int h = Height(c, width);
        Place(c, margin, y, width, h);
        y += h + gap;
      }

      // Use and price side by side on wide windows; the chart gets the larger share.
      bool both = shown.Contains(usage) && shown.Contains(prices);
      if (both && width >= S(1400)) {
        int left = (int)((width - gap) * 0.58);
        int right = width - gap - left;
        usage.FillHeight = 0;
        prices.FillHeight = 0;
        int natural = Math.Max(usage.MeasureHeight(left), prices.MeasureHeight(right));
        usage.FillHeight = natural;
        prices.FillHeight = natural;
        int hu = usage.MeasureHeight(left), hp = prices.MeasureHeight(right);
        Place(usage, margin, y, left, hu);
        Place(prices, margin + left + gap, y, right, hp);
        y += Math.Max(hu, hp) + gap;
      } else {
        usage.FillHeight = 0;
        prices.FillHeight = 0;
        foreach (Control c in new Control[] { usage, prices }) {
          if (!shown.Contains(c))
            continue;
          int h = Height(c, width);
          Place(c, margin, y, width, h);
          y += h + gap;
        }
      }
      if (shown.Contains(insights)) {
        int h = insights.MeasureHeight(width);
        Place(insights, margin, y, width, h);
        y += h + gap;
      }
      if (shown.Contains(footer)) {
        int h = footer.MeasureHeight(width);
        Place(footer, margin, y + S(4) - gap, width, h);
      }
      scroller.AutoScrollMargin = new Size(0, margin);
      scroller.ResumeLayout(true);
      header.RightInset = Math.Max(0, scroller.Width - scroller.ClientSize.Width);
    }

    /// <summary>Keeps the scroll position when a child takes focus.</summary>
    private sealed class EnergyScroller : Panel {
      public EnergyScroller() {
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
      }

      protected override Point ScrollToControl(Control activeControl) {
        return DisplayRectangle.Location;
      }
    }
  }

  /// <summary>Page title, explanation and where the figure comes from; then since when it counts.</summary>
  internal sealed class EnergyHeader : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
    private static string TitleText => Tr("Energy");
    private static string SubtitleText => Tr("What your PC draws from the wall and what it costs to run.");

    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? titleFont, subtitleFont, lampFont, noteFont;
    private string lamp = "";
    private HealthLamp lampKind;
    private string? note;

    private int rightInset;

    /// <summary>
    /// Room on the right taken by the content's scroll bar, so the lamp lines
    /// up with the modules below it.
    /// </summary>
    public int RightInset {
      get { return rightInset; }
      set {
        if (rightInset == value)
          return;
        rightInset = value;
        Invalidate();
      }
    }

    public EnergyHeader() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
    }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        Invalidate();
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

    public string? Note {
      get { return note; }
      set {
        if (note == value)
          return;
        note = value;
        UpdateHeight();
        Invalidate();
      }
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      foreach (Font? font in new[] { titleFont, subtitleFont, lampFont, noteFont })
        font?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.HeadingFamily, 17f, FontStyle.Regular, DeviceDpi);
      subtitleFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
      lampFont = Theme.CaptionFont(DeviceDpi, 8f);
      noteFont = Theme.CaptionFont(DeviceDpi, 7.5f);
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

    private void UpdateHeight() {
      int height = Render(null);
      if (Height != height)
        Height = height;
    }

    private Size LampSize() {
      Size text = TextRenderer.MeasureText(Theme.Caption(lamp), lampFont!, Size.Empty, Flags | TextFormatFlags.SingleLine);
      return new Size((int)(S(8) + S(6) + S(7) + text.Width + S(9)), (int)(lampFont!.Height + S(8)));
    }

    private int Render(Graphics? g) {
      EnsureFonts();
      int margin = (int)S(Theme.PageMargin);
      int width = Math.Max(100, Width - 2 * margin);
      float y = S(22);
      Size lampSize = lamp.Length > 0 ? LampSize() : Size.Empty;
      if (g != null) {
        TextRenderer.DrawText(g, TitleText, titleFont!, new Point(margin, (int)y), theme.Text,
          Flags | TextFormatFlags.SingleLine);
        if (lamp.Length > 0)
          DrawLamp(g, new Rectangle(Width - margin - rightInset - lampSize.Width,
            (int)(y + (titleFont!.Height - lampSize.Height) / 2), lampSize.Width, lampSize.Height));
      }
      y += titleFont!.Height + S(6);
      Size subtitle = TextRenderer.MeasureText(SubtitleText, subtitleFont!, new Size(width, int.MaxValue),
        Flags | TextFormatFlags.WordBreak);
      if (g != null)
        TextRenderer.DrawText(g, SubtitleText, subtitleFont!, new Rectangle(margin, (int)y, width, subtitle.Height),
          theme.TextSecondary, Flags | TextFormatFlags.WordBreak);
      y += subtitle.Height;
      if (!string.IsNullOrEmpty(note)) {
        y += S(10);
        if (g != null)
          TextRenderer.DrawText(g, Theme.Caption(note!), noteFont!, new Rectangle(margin, (int)y, width, noteFont!.Height),
            theme.TextTertiary, Flags | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        y += noteFont!.Height;
      }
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
        foreach (Font? font in new[] { titleFont, subtitleFont, lampFont, noteFont })
          font?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>How the figure is made, where the data lives, and the way to settings and calibration.</summary>
  internal sealed class EnergyFooter : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private readonly ModernButton settingsButton;
    private readonly ModernButton calibrateButton;
    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? bodyFont;
    private string text = "";
    private Rectangle textBounds;
    private bool showCalibrate = true;

    public EnergyFooter() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      calibrateButton = new ModernButton { Text = Tr("Calibrate with a wall meter…") };
      calibrateButton.Click += delegate { CalibrateClicked?.Invoke(this, EventArgs.Empty); };
      settingsButton = new ModernButton { Text = Tr("Energy settings"), Kind = ButtonKind.Subtle };
      settingsButton.Click += delegate { SettingsClicked?.Invoke(this, EventArgs.Empty); };
      calibrateButton.TabIndex = 0;
      settingsButton.TabIndex = 1;
      Controls.Add(calibrateButton);
      Controls.Add(settingsButton);
    }

    public event EventHandler? SettingsClicked;
    public event EventHandler? CalibrateClicked;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        foreach (ModernButton button in new[] { settingsButton, calibrateButton }) {
          button.Theme = theme;
          button.BackColor = theme.Background;
          button.SurfaceColor = theme.Background;
        }
        Invalidate(true);
      }
    }

    public void Bind(EnergyReport report) {
      PowerSource source = report.Now?.Source ?? PowerSource.Estimated;
      string how = source == PowerSource.MeasuredPsu
        ? Tr("The figure from the wall is what the power supply itself measures at its input.") + " "
        : Tr("The figure from the wall adds the processor's and the graphics card's own power sensors, an estimate for " +
          "the motherboard, memory, drives and fans, and the power supply's losses.") + " " +
          (source == PowerSource.Calibrated
            ? TrF("It is scaled by {0} to match the wall meter reading you entered.",
              report.CalibrationFactor.ToString("0.00", CultureInfo.CurrentCulture)) + " "
            : Tr("A plug-in wall meter brings it close to what the wall really supplies: calibrate once and every figure follows.") + " ");
      string priced = report.PriceMode == PriceMode.None ? ""
        : Tr("Costs use the price of each moment; energy recorded before a price was set is priced when one is.") + " ";
      double covered = report.AllTime?.CoveredHours ?? 0;
      string hours = (covered <= 0 ? Tr("Energy is counted while OHM Bench runs.")
        : covered < 1
          ? (Math.Round(covered * 60) <= 1 ? Tr("Energy is counted while OHM Bench runs (a minute so far).")
            : TrN((long)Math.Round(covered * 60), "Energy is counted while OHM Bench runs ({0} minute so far).",
              "Energy is counted while OHM Bench runs ({0} minutes so far)."))
          : TrF("Energy is counted while OHM Bench runs ({0} hours so far).",
            covered.ToString(covered < 10 ? "0.0" : "N0", CultureInfo.CurrentCulture))) + " ";
      string next = how + hours + priced + Tr("Everything stays on this PC, in energy-history.json in the data folder.");
      showCalibrate = source != PowerSource.MeasuredPsu && report.Now != null;
      calibrateButton.Visible = showCalibrate;
      if (next == text)
        return;
      text = next;
      Invalidate();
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
      int height = TextRenderer.MeasureText(text, bodyFont!, new Size(textWidth, int.MaxValue),
        Flags | TextFormatFlags.WordBreak).Height;
      textBounds = new Rectangle(0, y, textWidth, height);
      y += height + S(14);
      Size calibrate = calibrateButton.GetPreferredSize(Size.Empty);
      Size settings = settingsButton.GetPreferredSize(Size.Empty);
      int x = 0;
      if (showCalibrate) {
        Rectangle c = new Rectangle(0, y, calibrate.Width, calibrate.Height);
        if (calibrateButton.Bounds != c)
          calibrateButton.Bounds = c;
        x = calibrate.Width + S(8);
      }
      Rectangle s = new Rectangle(x, y, settings.Width, settings.Height);
      if (settingsButton.Bounds != s)
        settingsButton.Bounds = s;
      return y + Math.Max(calibrate.Height, settings.Height) + S(4);
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      e.Graphics.Clear(theme.Background);
      TextRenderer.DrawText(e.Graphics, text, bodyFont!, textBounds, theme.TextTertiary, Flags | TextFormatFlags.WordBreak);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        bodyFont?.Dispose();
      base.Dispose(disposing);
    }
  }
}
