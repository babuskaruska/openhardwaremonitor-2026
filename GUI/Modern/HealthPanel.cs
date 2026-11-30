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
using System.Linq;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The Health page: what cooling health has learned about each component.
  ///
  /// Top to bottom: the header with one summary lamp and where the room
  /// temperature comes from; notices (learning off, nothing learned yet,
  /// processor sensors missing without full access); one module per
  /// component, the most serious first; and a footer that says where the
  /// data lives and offers a new baseline for the whole PC.
  ///
  /// The page shows reports it is given and never polls: the owner calls
  /// <see cref="ShowReport"/> when the report changes or the page opens.
  /// </summary>
  public sealed partial class HealthPanel : UserControl {

    private readonly HealthHeader header;
    private readonly HealthScroller scroller;
    private readonly HealthMessageCard stateCard;
    private readonly HealthMessageCard accessCard;
    private readonly HealthFooter footer;
    private readonly SegmentedControl viewPicker;
    private readonly ThermalMapView map;
    private bool mapView;
    private readonly List<HealthCard> cards = new List<HealthCard>();
    private readonly List<HealthBlock> extras = new List<HealthBlock>();
    private readonly List<HealthBlock> tops = new List<HealthBlock>();
    private readonly Timer highlightTimer;
    private Theme theme = Theme.Current;
    private CoolingReport? report;
    private Action? stateAction;

    // Which optional parts are on. Kept here because a child's Visible reads
    // false while the page itself is hidden, and the page lays out before it shows.
    private readonly HashSet<Control> shown = new HashSet<Control>();

    private void Show(Control control, bool value) {
      if (value)
        shown.Add(control);
      else
        shown.Remove(control);
      control.Visible = value && (!mapView || control == accessCard);
    }

    protected override void OnVisibleChanged(EventArgs e) {
      base.OnVisibleChanged(e);
      if (Visible)
        LayoutContent();
    }

    public HealthPanel() {
      SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
      header = new HealthHeader { Dock = DockStyle.Top, LampLabel = Tr("Long-term cooling") };
      scroller = new HealthScroller { Dock = DockStyle.Fill, AutoScroll = true };
      scroller.Resize += delegate { LayoutContent(); };

      stateCard = new HealthMessageCard { Visible = false };
      stateCard.ActionClicked += delegate { stateAction?.Invoke(); };
      accessCard = new HealthMessageCard {
        Visible = false,
        Title = Tr("Processor temperatures need full sensor access"),
        Body = Tr("Windows only lets OHM Bench read the processor and motherboard temperatures " +
          "through the PawnIO driver. Until it is set up, the processor and the room temperature are not " +
          "learned. Graphics cards and drives are learned as usual."),
        ActionText = Tr("Set up")
      };
      accessCard.ActionClicked += delegate { SetUpAccessRequested?.Invoke(this, EventArgs.Empty); };
      footer = new HealthFooter { Visible = false };
      footer.BaselineClicked += delegate { NewBaselineRequested?.Invoke(this, null); };

      viewPicker = new SegmentedControl { Items = new[] { Tr("Modules"), Tr("Map") }, SelectedIndex = 0, AccessibleName = Tr("View") };
      viewPicker.SelectedIndexChanged += delegate { ShowMap(viewPicker.SelectedIndex == 1); };
      map = new ThermalMapView { Visible = false };
      map.LayoutChanged += delegate { LayoutContent(); };
      scroller.Controls.Add(viewPicker);
      scroller.Controls.Add(map);
      scroller.Controls.Add(stateCard);
      scroller.Controls.Add(accessCard);
      scroller.Controls.Add(footer);
      Controls.Add(scroller);
      Controls.Add(header);

      highlightTimer = new Timer { Interval = 4000 };
      highlightTimer.Tick += delegate {
        highlightTimer.Stop();
        foreach (HealthCard card in cards)
          card.Highlighted = false;
      };
      ApplyTheme();
    }

    /// <summary>"Set up" on the full access notice.</summary>
    public event EventHandler? SetUpAccessRequested;

    /// <summary>A new baseline was asked for: a component's id, or null for all of them.</summary>
    public event EventHandler<string?>? NewBaselineRequested;

    /// <summary>"Turn on" while learning is off.</summary>
    public event EventHandler? TurnOnRequested;

    /// <summary>Whether processor and motherboard sensors can be read (PawnIO).</summary>
    public bool FullAccess { get; set; } = true;

    /// <summary>Shows temperatures in °F when true.</summary>
    public Func<bool> Fahrenheit { get; set; } = () => false;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        ApplyTheme();
      }
    }

    /// <summary>The thermal map; the owner gives it a layout and updates it after each poll while <see cref="MapShown"/>.</summary>
    internal ThermalMapView Map {
      get { return map; }
    }

    /// <summary>Whether the Map view is chosen (it may still be hidden with the page).</summary>
    public bool MapShown {
      get { return mapView; }
    }

    /// <summary>The view changed between Modules and Map.</summary>
    public event EventHandler? MapShownChanged;

    /// <summary>Switches between the modules and the thermal map.</summary>
    public void ShowMap(bool value) {
      if (mapView == value)
        return;
      mapView = value;
      viewPicker.SelectedIndex = value ? 1 : 0;
      scroller.AutoScrollPosition = Point.Empty;
      ApplyView();
      LayoutContent();
      MapShownChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Shows what belongs to the chosen view; the rest stays bound but hidden.</summary>
    private void ApplyView() {
      map.Visible = mapView;
      foreach (HealthCard card in cards)
        card.Visible = !mapView;
      foreach (HealthBlock block in extras)
        block.Visible = !mapView;
      stateCard.Visible = !mapView && shown.Contains(stateCard);
      footer.Visible = !mapView && shown.Contains(footer);
    }

    /// <summary>The report on screen, or null.</summary>
    public CoolingReport? Report {
      get { return report; }
    }

    private void ApplyTheme() {
      BackColor = theme.Background;
      scroller.BackColor = theme.Background;
      header.Theme = theme;
      stateCard.Theme = theme;
      accessCard.Theme = theme;
      footer.Theme = theme;
      viewPicker.Theme = theme;
      viewPicker.SurfaceColor = theme.Background;
      viewPicker.BackColor = theme.Background;
      map.Theme = theme;
      foreach (HealthCard card in cards)
        card.Theme = theme;
      foreach (HealthBlock block in extras)
        block.Theme = theme;
      foreach (HealthBlock block in tops)
        block.Theme = theme;
      theme.ApplyScrollbars(scroller);
      Invalidate(true);
    }

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    // ---- state ----------------------------------------------------------------------

    /// <summary>While the history is still being read.</summary>
    public void ShowStarting() {
      report = null;
      header.SetLamp(Tr("Starting"), HealthLamp.Neutral);
      header.Room = null;
      header.Caveat = null;
      header.Problem = null;
      SetState(Tr("Reading what was learned"), Tr("Cooling health is loading its history. This takes a moment."), null, null);
      Show(accessCard, false);
      Show(footer, false);
      SyncCards(Array.Empty<ComponentHealth>(), null);
      LayoutContent();
    }

    /// <summary>Shows a report. Modules are reused while the components stay the same.</summary>
    public void ShowReport(CoolingReport value) {
      report = value;
      bool fahrenheit = Fahrenheit();
      List<ComponentHealth> present = value.Components.Where(c => c.IsPresent)
        .OrderBy(c => Rank(c.Verdict)).ToList();

      UpdateHeader(value, present);

      if (!value.Enabled) {
        SetState(Tr("Learning is off"), Tr("Turn it on to learn how warm each part runs and to hear when cooling gets " +
          "worse. What was learned so far is kept."), Tr("Turn on"), () => TurnOnRequested?.Invoke(this, EventArgs.Empty));
      } else if (present.Count == 0) {
        SetState(Tr("Nothing learned yet"), Tr("Cooling health starts as soon as the processor, graphics card or drives " +
          "report temperatures. It learns quietly in the background; there is nothing to set up."), null, null);
      } else if (present.All(c => !c.Learning.Ready)) {
        int days = present[0].Learning.RequiredDays;
        SetState(Tr("Learning your normal"), TrN(days, "For the first {0} day, cooling " +
          "health learns how warm each part runs at idle, light, medium and heavy load. A day counts once a load " +
          "level has 20 minutes of steady use (10 minutes for medium and heavy). Later weeks are compared with this " +
          "baseline, and any change shows here.", "For the first {0} days, cooling " +
          "health learns how warm each part runs at idle, light, medium and heavy load. A day counts once a load " +
          "level has 20 minutes of steady use (10 minutes for medium and heavy). Later weeks are compared with this " +
          "baseline, and any change shows here."), null, null);
      } else {
        SetState(null, null, null, null);
      }
      Show(accessCard, !FullAccess && !present.Any(c => c.Kind == CoolingComponentKind.Cpu));

      if (!SyncCards(present, value))
        for (int i = 0; i < cards.Count; i++)
          cards[i].Bind(present[i], value, fahrenheit);

      Show(footer, present.Count > 0 || value.DaysRecorded > 0);
      footer.Bind(value, present.Any(c => c.Learning.Ready));
      LayoutContent();
    }

    private static int Rank(CoolingVerdict verdict) {
      switch (verdict) {
        case CoolingVerdict.Worse: return 0;
        case CoolingVerdict.Watch: return 1;
        default: return 2;
      }
    }

    private void UpdateHeader(CoolingReport value, List<ComponentHealth> present) {
      int worse = present.Count(c => c.Verdict == CoolingVerdict.Worse);
      int watch = present.Count(c => c.Verdict == CoolingVerdict.Watch);
      if (!value.Enabled) {
        header.SetLamp(Tr("Off"), HealthLamp.Neutral);
      } else if (worse > 0) {
        header.SetLamp(TrF("{0} worse", worse.ToString(System.Globalization.CultureInfo.CurrentCulture)) +
          (watch > 0 ? "  ·  " + TrF("{0} to watch", watch.ToString(System.Globalization.CultureInfo.CurrentCulture)) : ""),
          HealthLamp.Hot);
      } else if (watch > 0) {
        header.SetLamp(TrF("{0} to watch", watch.ToString(System.Globalization.CultureInfo.CurrentCulture)), HealthLamp.Warm);
      } else if (present.Any(c => c.Verdict == CoolingVerdict.Good)) {
        header.SetLamp(Tr("All good"), HealthLamp.Good);
      } else if (present.Count > 0) {
        int days = present.Max(c => c.Learning.Ready ? c.Learning.RequiredDays : c.Learning.BaselineDays);
        int required = present[0].Learning.RequiredDays;
        header.SetLamp(Tr("Learning") + "  ·  " + string.Format(System.Globalization.CultureInfo.CurrentCulture,
          TrNFormat(required, "{0} of {1} day", "{0} of {1} days"), days, required), HealthLamp.Neutral);
      } else {
        header.SetLamp(Tr("Learning"), HealthLamp.Neutral);
      }

      header.Room = value.AmbientKnown ? TrF("Room temperature from {0}", value.AmbientSensorName) : null;
      header.Caveat = present.Count > 0 && !value.AmbientKnown
        ? Tr("Room temperature is not measured on this board, so summer and winter can look like a change.")
        : null;
      header.Problem = value.LoadProblem != null
        ? Tr("The learned history could not be read, so learning started over.") : null;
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

    /// <summary>Matches the modules to the components; true when it rebuilt (and bound) them.</summary>
    private bool SyncCards(IReadOnlyList<ComponentHealth> present, CoolingReport? owner) {
      bool same = cards.Count == present.Count;
      for (int i = 0; same && i < present.Count; i++)
        same = cards[i].ComponentId == present[i].Id;
      if (same)
        return false;
      // Keep the modules of components still present, with their state.
      Dictionary<string, HealthCard> old = cards.ToDictionary(c => c.ComponentId);
      cards.Clear();
      scroller.SuspendLayout();
      foreach (ComponentHealth c in present) {
        if (!old.TryGetValue(c.Id, out HealthCard? card)) {
          card = new HealthCard { Theme = theme };
          card.HeightChanged += delegate { LayoutContent(); };
          HealthCard target = card;
          card.BaselineRequested += delegate { NewBaselineRequested?.Invoke(this, target.ComponentId); };
          card.Visible = !mapView;
          scroller.Controls.Add(card);
        } else {
          old.Remove(c.Id);
        }
        card.Bind(c, owner!, Fahrenheit());
        cards.Add(card);
      }
      foreach (HealthCard gone in old.Values) {
        scroller.Controls.Remove(gone);
        gone.Dispose();
      }
      scroller.ResumeLayout(false);
      return true;
    }

    private readonly HealthSectionHeading drivesHeading = new HealthSectionHeading();
    private readonly HealthSectionHeading throttleHeading = new HealthSectionHeading();
    private readonly ThrottleCard throttleCard = new ThrottleCard();
    private readonly List<DriveWearCard> driveCards = new List<DriveWearCard>();

    /// <summary>
    /// Shows the drive wear forecast and the throttling log below the
    /// cooling modules: a heading and a module per drive (present, or seen in
    /// the last 30 days), then a heading and the throttling module. Null or
    /// switched off leaves a part out. Modules are reused and repaint only
    /// when what they show changed.
    /// </summary>
    public void ShowExtras(DriveWearReport? drives, ThrottleReport? throttling, bool fullAccess) {
      drivesHeading.Set(Tr("Drives"), Tr("Learns how much you write to each SSD a day and forecasts how long its rated " +
        "endurance lasts. Warns when media errors appear or spare blocks run low."));
      throttleHeading.Set(Tr("Throttling"), Tr("Notes every time the processor or graphics card is held back: by heat, " +
        "a power or current limit, or the motherboard, with the program that was running."));
      List<HealthBlock> blocks = new List<HealthBlock>();
      List<DriveWear> shownDrives = new List<DriveWear>();
      if (drives != null && drives.Enabled)
        foreach (DriveWear d in drives.Drives)
          if (d.IsPresent || d.LastSeenUtc > drives.GeneratedUtc.AddDays(-30))
            shownDrives.Add(d);
      if (shownDrives.Count > 0) {
        blocks.Add(drivesHeading);
        for (int i = 0; i < shownDrives.Count; i++) {
          if (i >= driveCards.Count)
            driveCards.Add(new DriveWearCard());
          driveCards[i].Bind(shownDrives[i]);
          blocks.Add(driveCards[i]);
        }
      }
      if (throttling != null && throttling.Enabled) {
        blocks.Add(throttleHeading);
        throttleCard.Bind(throttling, fullAccess);
        blocks.Add(throttleCard);
      }
      AppendDoctor(blocks);
      RememberExtras(drives, throttling, fullAccess); // HealthPanel.Unusual.cs
      blocks.AddRange(UnusualBlocks());
      SetExtras(blocks);
      for (int i = driveCards.Count - 1; i >= shownDrives.Count; i--) {
        driveCards[i].Dispose();
        driveCards.RemoveAt(i);
      }
    }

    /// <summary>Scrolls to the drives, or the throttling log when there are none.</summary>
    public void RevealDrives() {
      ShowMap(false);
      Reveal(extras.Contains(drivesHeading) ? drivesHeading : throttleHeading);
    }

    /// <summary>
    /// Blocks above the cooling modules, in order: Check my PC and the
    /// maintenance card (MainForm.Community.cs). The page places them; a
    /// block left out is removed but not disposed.
    /// </summary>
    internal void SetTopBlocks(IReadOnlyList<HealthBlock> blocks) {
      scroller.SuspendLayout();
      foreach (HealthBlock old in tops)
        if (!Contains(blocks, old))
          scroller.Controls.Remove(old);
      tops.Clear();
      foreach (HealthBlock block in blocks) {
        block.Theme = theme;
        if (block.Parent != scroller)
          scroller.Controls.Add(block);
        tops.Add(block);
      }
      scroller.ResumeLayout(false);
      LayoutContent();
    }

    /// <summary>The blocks below the cooling modules, in order; the page places them.</summary>
    private void SetExtras(IReadOnlyList<HealthBlock> blocks) {
      bool same = blocks.Count == extras.Count;
      for (int i = 0; same && i < blocks.Count; i++)
        same = ReferenceEquals(blocks[i], extras[i]);
      if (same) {
        LayoutContent();
        return;
      }
      scroller.SuspendLayout();
      foreach (HealthBlock old in extras)
        if (!Contains(blocks, old))
          scroller.Controls.Remove(old);
      extras.Clear();
      foreach (HealthBlock block in blocks) {
        block.Theme = theme;
        block.Visible = !mapView;
        if (block.Parent != scroller)
          scroller.Controls.Add(block);
        extras.Add(block);
      }
      scroller.ResumeLayout(false);
      LayoutContent();
    }

    private static bool Contains(IReadOnlyList<HealthBlock> blocks, HealthBlock block) {
      foreach (HealthBlock b in blocks)
        if (ReferenceEquals(b, block))
          return true;
      return false;
    }

    private void Reveal(HealthBlock block) {
      if (!extras.Contains(block))
        return;
      Point scroll = scroller.AutoScrollPosition;
      scroller.AutoScrollPosition = new Point(0, Math.Max(0, block.Top - scroll.Y - S(4)));
    }

    /// <summary>Scrolls to a component's module and marks it for a few seconds.</summary>
    public void Reveal(string? componentId) {
      ShowMap(false);
      HealthCard? card = cards.FirstOrDefault(c => c.ComponentId == componentId) ??
        (componentId == null ? null : cards.FirstOrDefault());
      if (card == null)
        return;
      foreach (HealthCard other in cards)
        other.Highlighted = other == card;
      Point scroll = scroller.AutoScrollPosition;
      int top = card.Top - scroll.Y - S(4);
      scroller.AutoScrollPosition = new Point(0, Math.Max(0, top));
      highlightTimer.Stop();
      highlightTimer.Start();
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

      Size picker = viewPicker.GetPreferredSize(Size.Empty);
      Place(viewPicker, margin, y, picker.Width, picker.Height);
      y += picker.Height + gap;

      if (mapView) {
        if (shown.Contains(accessCard)) {
          int h = accessCard.MeasureHeight(width);
          Place(accessCard, margin, y, width, h);
          y += h + gap;
        }
        int mh = map.MeasureHeight(width);
        Place(map, margin, y, width, mh);
        scroller.AutoScrollMargin = new Size(0, margin);
        scroller.ResumeLayout(true);
        header.RightInset = Math.Max(0, scroller.Width - scroller.ClientSize.Width);
        return;
      }

      foreach (HealthMessageCard notice in new[] { stateCard, accessCard }) {
        if (!shown.Contains(notice))
          continue;
        int h = notice.MeasureHeight(width);
        Place(notice, margin, y, width, h);
        y += h + gap;
      }

      foreach (HealthBlock block in tops) {
        int h = block.MeasureHeight(width);
        Place(block, margin, y, width, h);
        y += h + gap;
      }

      // One column, or two on wide windows; each module goes under the
      // previous one in its column, so reading order stays left to right.
      int columns = width >= S(1760) ? 2 : 1;
      int columnWidth = (width - gap * (columns - 1)) / columns;
      int[] bottoms = new int[columns];
      for (int i = 0; i < columns; i++)
        bottoms[i] = y;
      for (int i = 0; i < cards.Count; i++) {
        int column = i % columns;
        HealthCard card = cards[i];
        int h = card.MeasureHeight(columnWidth);
        Place(card, margin + column * (columnWidth + gap), bottoms[column], columnWidth, h);
        bottoms[column] += h + gap;
      }
      y = bottoms.Max();

      // Drive wear and throttling, full width, each heading with its modules.
      foreach (HealthBlock block in extras) {
        int h = block.MeasureHeight(width);
        Place(block, margin, y, width, h);
        y += h + gap;
      }

      if (shown.Contains(footer)) {
        int h = footer.MeasureHeight(width);
        Place(footer, margin, y + S(4), width, h);
        y += h + S(4);
      }
      scroller.AutoScrollMargin = new Size(0, margin);
      scroller.ResumeLayout(true);
      header.RightInset = Math.Max(0, scroller.Width - scroller.ClientSize.Width);
    }

    /// <summary>The height of everything in the scrolling area, for renders.</summary>
    internal int ContentHeight {
      get {
        int bottom = 0;
        foreach (Control control in scroller.Controls)
          if (control == viewPicker || (mapView ? control == map || (control == accessCard && shown.Contains(control))
            : control != map && (shown.Contains(control) || control is HealthCard || control is HealthBlock)))
            bottom = Math.Max(bottom, control.Bottom - scroller.AutoScrollPosition.Y);
        return header.Height + bottom + S(Theme.PageMargin);
      }
    }

    /// <summary>
    /// Keeps the scroll position when a child takes focus; the default jumps
    /// to show the focused control, which threw the page around on clicks.
    /// </summary>
    private sealed class HealthScroller : Panel {
      public HealthScroller() {
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
      }

      protected override Point ScrollToControl(Control activeControl) {
        return DisplayRectangle.Location;
      }
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        highlightTimer.Dispose();
        foreach (HealthBlock block in new HealthBlock[] { drivesHeading, throttleHeading, throttleCard })
          if (block.Parent == null)
            block.Dispose();
      }
      base.Dispose(disposing);
    }
  }

  internal enum HealthLamp {
    Neutral,
    Good,
    Warm,
    Hot
  }

  /// <summary>Page title, explanation and the summary lamp; then where the room temperature comes from.</summary>
  internal sealed class HealthHeader : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
    // The tab is Health, and the page holds cooling, drive wear and throttling.
    private static string TitleText => Tr("Health");
    private static string SubtitleText => Tr(
      "Learns how warm each part runs at each load and tells you when cooling gets worse; drive wear and " +
      "throttling are below.");

    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? titleFont, subtitleFont, lampFont, noteFont;
    private string lamp = "";
    private HealthLamp lampKind;
    private string? room, caveat, problem;
    private string lampLabel = "";

    private int rightInset;

    /// <summary>
    /// What the lamp judges, drawn just left of it ("Long-term cooling"), so
    /// it is not read as the live thermal map's state.
    /// </summary>
    public string LampLabel {
      get { return lampLabel; }
      set {
        if (lampLabel == value)
          return;
        lampLabel = value ?? "";
        Invalidate();
      }
    }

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

    public HealthHeader() {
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
      AccessibleName = TitleText + ": " + (lampLabel.Length > 0 ? lampLabel + ", " : "") + text;
      Invalidate();
    }

    public string? Room {
      get { return room; }
      set { Change(ref room, value); }
    }

    /// <summary>A caveat, such as a missing room sensor.</summary>
    public string? Caveat {
      get { return caveat; }
      set { Change(ref caveat, value); }
    }

    /// <summary>A problem worth a warm note, such as an unreadable history file.</summary>
    public string? Problem {
      get { return problem; }
      set { Change(ref problem, value); }
    }

    private void Change(ref string? field, string? value) {
      if (field == value)
        return;
      field = value;
      UpdateHeight();
      Invalidate();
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

    /// <summary>Measures, and draws when given a Graphics. Returns the height.</summary>
    private int Render(Graphics? g) {
      EnsureFonts();
      int margin = (int)S(Theme.PageMargin);
      int width = Math.Max(100, Width - 2 * margin);
      float y = S(22);
      Size lampSize = lamp.Length > 0 ? LampSize() : Size.Empty;
      if (g != null) {
        TextRenderer.DrawText(g, TitleText, titleFont!, new Point(margin, (int)y), theme.Text,
          Flags | TextFormatFlags.SingleLine);
        if (lamp.Length > 0) {
          Rectangle chip = new Rectangle(Width - margin - rightInset - lampSize.Width,
            (int)(y + (titleFont!.Height - lampSize.Height) / 2), lampSize.Width, lampSize.Height);
          DrawLamp(g, chip);
          if (lampLabel.Length > 0) {
            string label = Theme.Caption(lampLabel);
            Size size = TextRenderer.MeasureText(label, noteFont!, Size.Empty, Flags | TextFormatFlags.SingleLine);
            Size title = TextRenderer.MeasureText(TitleText, titleFont!, Size.Empty, Flags | TextFormatFlags.SingleLine);
            int x = chip.Left - (int)S(10) - size.Width;
            if (x > margin + title.Width + S(16))
              TextRenderer.DrawText(g, label, noteFont!, new Point(x, chip.Top + (chip.Height - size.Height) / 2),
                theme.TextTertiary, Flags | TextFormatFlags.SingleLine);
          }
        }
      }
      y += titleFont!.Height + S(6);
      Size subtitle = TextRenderer.MeasureText(SubtitleText, subtitleFont!, new Size(width, int.MaxValue),
        Flags | TextFormatFlags.WordBreak);
      if (g != null)
        TextRenderer.DrawText(g, SubtitleText, subtitleFont!, new Rectangle(margin, (int)y, width, subtitle.Height),
          theme.TextSecondary, Flags | TextFormatFlags.WordBreak);
      y += subtitle.Height;

      if (!string.IsNullOrEmpty(room)) {
        y += S(10);
        if (g != null)
          TextRenderer.DrawText(g, Theme.Caption(room!), noteFont!, new Point(margin, (int)y), theme.TextTertiary,
            Flags | TextFormatFlags.SingleLine);
        y += noteFont!.Height;
      }
      foreach ((string? text, bool warm) in new[] { (caveat, false), (problem, true) }) {
        if (string.IsNullOrEmpty(text))
          continue;
        y += S(10);
        int textX = margin + (int)S(16);
        Size size = TextRenderer.MeasureText(text, subtitleFont!, new Size(width - (int)S(16), int.MaxValue),
          Flags | TextFormatFlags.WordBreak);
        if (g != null) {
          float dot = S(6);
          g.FillRectangle(PaintCache.Brush(warm ? theme.Warm : theme.TextTertiary), margin,
            y + (subtitleFont!.Height - dot) / 2 + S(1), dot, dot);
          TextRenderer.DrawText(g, text, subtitleFont!, new Rectangle(textX, (int)y, width - (int)S(16), size.Height),
            theme.TextSecondary, Flags | TextFormatFlags.WordBreak);
        }
        y += size.Height;
      }
      return (int)Math.Ceiling(y + S(16));
    }

    private void DrawLamp(Graphics g, Rectangle chip) {
      Color tint = lampKind == HealthLamp.Hot ? theme.Hot
        : lampKind == HealthLamp.Warm ? theme.Warm
        : lampKind == HealthLamp.Good ? theme.Signal : theme.TextTertiary;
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

  /// <summary>A module with a title, a sentence or two and at most one action: notices and empty states.</summary>
  internal sealed class HealthMessageCard : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private readonly ModernButton action;
    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? titleFont, bodyFont;
    private string title = "", body = "";
    private bool hasAction;

    public HealthMessageCard() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      AccessibleRole = AccessibleRole.Grouping;
      action = new ModernButton { Kind = ButtonKind.Primary, Visible = false };
      action.Click += delegate { ActionClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(action);
    }

    public event EventHandler? ActionClicked;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        action.Theme = theme;
        action.SurfaceColor = theme.Surface;
        action.BackColor = theme.Surface;
        Invalidate(true);
      }
    }

    public string Title {
      get { return title; }
      set {
        title = value;
        AccessibleName = value;
        Invalidate();
      }
    }

    public string Body {
      get { return body; }
      set {
        body = value;
        AccessibleDescription = value;
        Invalidate();
      }
    }

    public string? ActionText {
      get { return hasAction ? action.Text : null; }
      set {
        action.Text = value ?? "";
        hasAction = !string.IsNullOrEmpty(value);
        action.Visible = hasAction;
      }
    }

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      titleFont?.Dispose();
      bodyFont?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, DeviceDpi);
      bodyFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
    }

    private Rectangle bodyBounds;

    public int MeasureHeight(int width) {
      EnsureFonts();
      int pad = S(Theme.ModulePadding);
      Size button = hasAction ? action.GetPreferredSize(Size.Empty) : Size.Empty;
      bool side = hasAction && width >= S(620);
      int textWidth = width - 2 * pad - (side ? button.Width + S(24) : 0);
      int bodyHeight = TextRenderer.MeasureText(body, bodyFont!, new Size(Math.Max(1, textWidth), int.MaxValue),
        Flags | TextFormatFlags.WordBreak).Height;
      int y = pad + titleFont!.Height + S(6);
      bodyBounds = new Rectangle(pad, y, textWidth, bodyHeight);
      y += bodyHeight;
      if (hasAction) {
        Rectangle bounds = side
          ? new Rectangle(width - pad - button.Width, pad + (y - pad - button.Height) / 2, button.Width, button.Height)
          : new Rectangle(pad, y + S(14), button.Width, button.Height);
        if (!side)
          y += S(14) + button.Height;
        if (action.Bounds != bounds)
          action.Bounds = bounds;
      }
      return y + pad;
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      RectangleF surface = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      using (GraphicsPath path = Theme.RoundedRect(surface, S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(theme.Surface), path);
        g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), path);
      }
      int pad = S(Theme.ModulePadding);
      TextRenderer.DrawText(g, title, titleFont!, new Rectangle(pad, pad - S(2), bodyBounds.Width, titleFont!.Height),
        theme.Text, Flags | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
      TextRenderer.DrawText(g, body, bodyFont!, bodyBounds, theme.TextSecondary, Flags | TextFormatFlags.WordBreak);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        titleFont?.Dispose();
        bodyFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }

  /// <summary>Where the data lives, parts no longer present, and a new baseline for the whole PC.</summary>
  internal sealed class HealthFooter : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private readonly ModernButton baseline;
    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? bodyFont, captionFont;
    private string text = "";
    private string? gone;
    private Rectangle textBounds, goneBounds;
    private bool showBaseline;

    public HealthFooter() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      baseline = new ModernButton { Text = Tr("Cleaned the whole PC? Set a new baseline for all parts") };
      baseline.Click += delegate { BaselineClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(baseline);
    }

    public event EventHandler? BaselineClicked;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        baseline.Theme = theme;
        baseline.BackColor = theme.Background;
        Invalidate(true);
      }
    }

    public void Bind(CoolingReport report, bool anyPresent) {
      string since = report.FirstDate.HasValue
        ? TrF("Learning since {0}", HealthText.Date(report.FirstDate.Value)) + "  ·  " +
          TrN(report.DaysRecorded, "{0} day recorded.", "{0} days recorded.") + " "
        : "";
      text = since + Tr("Everything learned stays on this PC, in cooling-history.json in the data folder.") + " " +
        (report.AmbientKnown
          ? Tr("Comparisons use steady minutes only, measured above room temperature, so a warm day or a heavy " +
            "game is not mistaken for worse cooling.")
          : Tr("Comparisons use steady minutes only, and each part is compared with the others, so a warm day " +
            "or a heavy game is not mistaken for worse cooling."));
      List<string> names = new List<string>();
      foreach (ComponentHealth c in report.Components)
        if (!c.IsPresent)
          names.Add(TrF("{0} (last seen {1})", c.Name, HealthText.Date(c.LastSeenUtc.ToLocalTime())));
      gone = names.Count > 0 ? TrF("Remembered, not in this PC now: {0}.", string.Join(", ", names)) : null;
      showBaseline = anyPresent && report.Enabled;
      baseline.Visible = showBaseline;
      Invalidate();
    }

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && bodyFont != null)
        return;
      bodyFont?.Dispose();
      captionFont?.Dispose();
      fontDpi = DeviceDpi;
      bodyFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, DeviceDpi);
      captionFont = Theme.CaptionFont(DeviceDpi, 7.5f);
    }

    public int MeasureHeight(int width) {
      EnsureFonts();
      int textWidth = Math.Min(width, S(860));
      int y = S(8);
      int height = TextRenderer.MeasureText(text, bodyFont!, new Size(textWidth, int.MaxValue),
        Flags | TextFormatFlags.WordBreak).Height;
      textBounds = new Rectangle(0, y, textWidth, height);
      y += height;
      if (gone != null) {
        y += S(8);
        int goneHeight = TextRenderer.MeasureText(gone, bodyFont!, new Size(textWidth, int.MaxValue),
          Flags | TextFormatFlags.WordBreak).Height;
        goneBounds = new Rectangle(0, y, textWidth, goneHeight);
        y += goneHeight;
      } else {
        goneBounds = Rectangle.Empty;
      }
      if (showBaseline) {
        Size size = baseline.GetPreferredSize(Size.Empty);
        Rectangle bounds = new Rectangle(0, y + S(14), Math.Min(size.Width, width), size.Height);
        if (baseline.Bounds != bounds)
          baseline.Bounds = bounds;
        y += S(14) + size.Height;
      }
      return y + S(4);
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      e.Graphics.Clear(theme.Background);
      TextRenderer.DrawText(e.Graphics, text, bodyFont!, textBounds, theme.TextTertiary, Flags | TextFormatFlags.WordBreak);
      if (gone != null)
        TextRenderer.DrawText(e.Graphics, gone, bodyFont!, goneBounds, theme.TextTertiary,
          Flags | TextFormatFlags.WordBreak);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        bodyFont?.Dispose();
        captionFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }
}
