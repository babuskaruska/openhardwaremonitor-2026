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
using System.Linq;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The default screen: one card per kind of hardware showing the few
  /// readings that matter. Every sensor remains one click away in the
  /// detailed list ("More info").
  /// </summary>
  public sealed partial class OverviewPanel : UserControl {

    private const int TrendSamples = 300;
    private const float MoveSeconds = 0.38f;

    private readonly IComputer computer;
    private readonly UnitManager unitManager;
    private readonly OverviewHeader header;
    private readonly BufferedPanel host;
    private readonly List<CardSlot> slots = new List<CardSlot>();
    private readonly Dictionary<string, Queue<float>> history =
      new Dictionary<string, Queue<float>>();
    private readonly Dictionary<SensorCard, CardMove> moves =
      new Dictionary<SensorCard, CardMove>();
    private Theme theme = Theme.Current;
    private bool rebuildPending = true;
    private bool firstUpdate = true;

    private sealed class CardSlot {
      public CardSlot(SensorCard card, Func<CardModel> build, IHardware? target,
        Func<IEnumerable<IHardware>> specSources) {
        Card = card;
        Build = build;
        Target = target;
        SpecSources = specSources;
      }

      public SensorCard Card { get; }
      public Func<CardModel> Build { get; }
      public IHardware? Target { get; }
      /// <summary>The hardware whose facts and sensors fill the spec sheet.</summary>
      public Func<IEnumerable<IHardware>> SpecSources { get; }
      public bool Placed { get; set; }
      /// <summary>Laid before a wide module that came first, to fill the hole it would leave (this pass only).</summary>
      public bool PlacedEarly { get; set; }
      /// <summary>Connections, power and cooling: folded to a strip when the rack is crowded.</summary>
      public bool Secondary { get; set; }
      /// <summary>The module's name in layouts ("gpu", "gpu#2"; OverviewLayout.cs).</summary>
      public string Key { get; set; } = "";
      /// <summary>Left out by the layout; shown dimmed while the layout is edited.</summary>
      public bool Hidden { get; set; }
      /// <summary>Spans two columns where there are two.</summary>
      public bool Wide { get; set; }
      /// <summary>What a click on the module opens, for modules other features add; null opens the sensor list.</summary>
      public Action? Open { get; set; }
    }

    private readonly struct CardMove {
      public CardMove(Rectangle from, Rectangle to, double start) {
        From = from;
        To = to;
        Start = start;
      }

      public Rectangle From { get; }
      public Rectangle To { get; }
      public double Start { get; }
    }

    private sealed class BufferedPanel : Panel {
      public BufferedPanel() {
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer |
          ControlStyles.AllPaintingInWmPaint, true);
        Theme.Current.ApplyScrollbars(this);
      }
    }

    public OverviewPanel(IComputer computer, UnitManager unitManager) {
      this.computer = computer;
      this.unitManager = unitManager;
      SetStyle(ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.AllPaintingInWmPaint, true);

      header = new OverviewHeader { Dock = DockStyle.Top };
      header.DetailsClicked += delegate { DetailsRequested?.Invoke(this, null); };
      header.ExportClicked += delegate { ExportRequested?.Invoke(this, EventArgs.Empty); };
      header.ChipClicked += delegate { AlertsRequested?.Invoke(this, EventArgs.Empty); };
      header.CoolingClicked += delegate { CoolingRequested?.Invoke(this, EventArgs.Empty); };
      header.GameClicked += delegate { GameRequested?.Invoke(this, EventArgs.Empty); };
      header.PowerClicked += delegate { PowerRequested?.Invoke(this, EventArgs.Empty); };
      header.CheckClicked += delegate { CheckRequested?.Invoke(this, EventArgs.Empty); };

      host = new BufferedPanel { Dock = DockStyle.Fill, AutoScroll = true };
      host.Resize += delegate { LayoutCards(false); };

      // Docking resolves from the last-added control, so the header goes
      // last and the notice (OverviewPanel.Notice.cs) sits right under it.
      InitializeNotice();
      InitializeEditing(); // OverviewPanel.Edit.cs
      Controls.Add(host);
      Controls.Add(editBar);
      Controls.Add(notice);
      Controls.Add(header);

      computer.HardwareAdded += OnHardwareChanged;
      computer.HardwareRemoved += OnHardwareChanged;
      ApplyTheme(theme);

      // Hardware is still being detected on the sensor thread when the window
      // opens, so say that rather than showing an empty page.
      header.Title = Environment.MachineName;
      header.Subtitle = SystemSummary();
      header.Chip = Tr("Detecting hardware…");
      header.ChipSeverity = Severity.Normal;
    }

    /// <summary>Raised with the card's hardware, or null for the whole list.</summary>
    public event EventHandler<IHardware?>? DetailsRequested;

    public event EventHandler? ExportRequested;

    /// <summary>Raised when the alert chip in the header is clicked.</summary>
    public event EventHandler? AlertsRequested;

    /// <summary>
    /// Active alerts and their worst severity, read after each update. While
    /// there are any, the header chip shows them instead of the access tier.
    /// </summary>
    public Func<(int Count, Severity Severity)>? AlertStatus { get; set; }

    /// <summary>
    /// A short cooling health status, such as "Cooling: CPU worse", or null
    /// when every part is fine. Read after each update, so it must be cheap.
    /// </summary>
    public Func<(string? Text, Severity Severity)>? CoolingStatus { get; set; }

    /// <summary>Raised when the cooling chip in the header is clicked.</summary>
    public event EventHandler? CoolingRequested;

    /// <summary>
    /// The game being played and its frame rate, such as "Playing · 92 FPS",
    /// or null. Read after each update, so it must be cheap.
    /// </summary>
    public Func<string?>? GameStatus { get; set; }

    /// <summary>Raised when the game chip in the header is clicked (Game lab).</summary>
    public event EventHandler? GameRequested;

    /// <summary>
    /// Network data usage for the network module (a line for this month,
    /// a table while its sheet is open), or null. Read on every update; it
    /// must return a cached report.
    /// </summary>
    public Func<Hardware.Network.NetworkUsageReport?>? NetworkUsage { get; set; }

    /// <summary>Raised with the sensor behind a card's trend when the trend is clicked.</summary>
    public event EventHandler<ISensor>? HistoryRequested;

    public bool ShowExportButton {
      get { return header.ShowExport; }
      set { header.ShowExport = value; }
    }

    public bool ShowDetailsButton {
      get { return header.ShowDetails; }
      set {
        header.ShowDetails = value;
        header.Invalidate();
      }
    }

    public Theme Theme {
      get { return theme; }
      set { ApplyTheme(value); }
    }

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    private void ApplyTheme(Theme value) {
      theme = value;
      BackColor = theme.Background;
      host.BackColor = theme.Background;
      header.Theme = theme;
      notice.Theme = theme;
      editBar.Theme = theme;
      foreach (CardSlot slot in slots)
        slot.Card.Theme = theme;
      Invalidate(true);
    }

    private void OnHardwareChanged(IHardware hardware) {
      rebuildPending = true;
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        computer.HardwareAdded -= OnHardwareChanged;
        computer.HardwareRemoved -= OnHardwareChanged;
      }
      base.Dispose(disposing);
    }

    private static string SystemSummary() {
      return TrF("{0}  ·  {1} logical processors",
        Environment.OSVersion.Version.Build >= 22000 ? "Windows 11" : "Windows", Environment.ProcessorCount);
    }

    private void UpdateHeader() {
      header.Title = Environment.MachineName;
      header.Subtitle = SystemSummary();
      // Cooling that got worse sits beside the access or alert chip: quiet,
      // and one click from the Health page.
      (string? Text, Severity Severity) cooling = CoolingStatus?.Invoke() ?? (null, Severity.Normal);
      header.Cooling = cooling.Text ?? "";
      header.CoolingSeverity = cooling.Severity;
      header.Game = GameStatus?.Invoke() ?? "";
      // The PC's power from the wall: the readout repaints only its own digits.
      UpdatePower(); // OverviewPanel.Power.cs
      // Active alerts take the chip over from the access tier until they clear.
      (int Count, Severity Severity) alerts = AlertStatus?.Invoke() ?? (0, Severity.Normal);
      header.ChipClickable = alerts.Count > 0;
      if (alerts.Count > 0) {
        header.Chip = TrN(alerts.Count, "1 alert", "{0} alerts");
        header.ChipSeverity = alerts.Severity;
        header.NoteChipChanged();
        return;
      }
      bool deep = HardwareAccess.Tier == AccessTier.Deep;
      header.Chip = deep ? Tr("Full sensor access") : Tr("Basic sensor access");
      header.ChipSeverity = deep ? Severity.Normal : Severity.Warm;
      header.NoteChipChanged();
    }

    protected override void OnVisibleChanged(EventArgs e) {
      base.OnVisibleChanged(e);
      if (Visible && firstUpdate) {
        firstUpdate = false;
        header.PlayEntrance();
      }
    }

    /// <summary>
    /// True when updates were skipped because the overview could not be
    /// seen; the owner calls <see cref="UpdateValues"/> with force when it
    /// shows again.
    /// </summary>
    public bool ValuesPending { get; private set; }

    /// <summary>
    /// Refreshes every card. Call after each sensor update. While the
    /// overview cannot be seen (another page, minimised, in the tray) only
    /// the trends are recorded; <paramref name="force"/> refreshes anyway.
    /// </summary>
    public void UpdateValues(bool force = false) {
      RecordHistory();
      if (!force && !Animator.IsOnScreen(this)) {
        ValuesPending = true;
        return;
      }
      ValuesPending = false;
      if (externalModules.Count > 0 && ExternalPresenceChanged()) // OverviewPanel.Edit.cs
        rebuildPending = true;
      bool rebuilt = rebuildPending;
      if (rebuildPending)
        Rebuild();
      else
        ApplyPendingFavorites(); // OverviewPanel.Edit.cs

      // The header repaints only when its text or state changed.
      string title = header.Title, subtitle = header.Subtitle, chip = header.Chip, cooling = header.Cooling, game = header.Game;
      Severity chipSeverity = header.ChipSeverity, coolingSeverity = header.CoolingSeverity;
      bool chipClickable = header.ChipClickable;
      UpdateHeader();
      if (header.Title != title || header.Subtitle != subtitle || header.Chip != chip ||
        header.ChipSeverity != chipSeverity || header.ChipClickable != chipClickable ||
        header.Cooling != cooling || header.CoolingSeverity != coolingSeverity || header.Game != game)
        header.Invalidate();

      // A hidden module costs nothing until it is shown again.
      foreach (CardSlot slot in slots)
        if (Laid(slot))
          Refresh(slot);
      LayoutCards(!rebuilt);

      if (rebuilt)
        for (int i = 0, shown = 0; i < slots.Count; i++)
          if (Laid(slots[i]))
            slots[i].Card.PlayEntrance(0.06f + Motion.Stagger * shown++);
    }

    private void Refresh(CardSlot slot) {
      try {
        CardModel model = slot.Build();
        if (slot.Card.Expanded)
          model.Specs.AddRange(BuildSpecs(slot.SpecSources()));
        slot.Card.Model = model;
      } catch (Exception) {
        // One misbehaving sensor must not blank the whole screen.
      }
    }

    // ---- history --------------------------------------------------------------

    private void RecordHistory() {
      foreach (IHardware hardware in computer.Hardware)
        foreach (ISensor sensor in AllSensors(hardware)) {
          string key = sensor.Identifier.ToString();
          if (!history.TryGetValue(key, out Queue<float>? samples)) {
            samples = new Queue<float>(TrendSamples);
            DateTime since = DateTime.UtcNow.AddSeconds(-TrendSamples);
            foreach (SensorValue value in sensor.Values)
              if (value.Time >= since && !float.IsNaN(value.Value))
                samples.Enqueue(value.Value);
            history[key] = samples;
          }
          samples.Enqueue(sensor.Value ?? float.NaN);
          while (samples.Count > TrendSamples)
            samples.Dequeue();
        }
    }

    private float[]? Trend(ISensor? sensor) {
      if (sensor == null ||
        !history.TryGetValue(sensor.Identifier.ToString(), out Queue<float>? samples) ||
        samples.Count < 2)
        return null;
      float[] values = samples.ToArray();
      if (sensor.SensorType == SensorType.Temperature)
        for (int i = 0; i < values.Length; i++)
          values[i] = ToDisplayTemperature(values[i]);
      return values;
    }

    // ---- layout -----------------------------------------------------------------

    private void Rebuild() {
      rebuildPending = false;
      host.SuspendLayout();
      moves.Clear();
      foreach (CardSlot slot in slots) {
        host.Controls.Remove(slot.Card);
        slot.Card.Dispose();
      }
      slots.Clear();

      // The rack reads like a spec sheet: the parts that do the work first
      // (processor, graphics, memory, board, storage), then connections,
      // power and cooling. Modules after the core five fold to a compact
      // strip once the rack is crowded (OverviewPanel.Layout.cs).
      IHardware[] all = computer.Hardware;
      foreach (IHardware cpu in all.Where(h => h.HardwareType == HardwareType.CPU))
        Add(cpu, () => BuildCpu(cpu), () => new[] { cpu });
      foreach (IHardware gpu in all.Where(h => GpuRank(h.HardwareType) >= 0)
        .OrderBy(h => GpuRank(h.HardwareType)))
        Add(gpu, () => BuildGpu(gpu), () => new[] { gpu });
      AddMemory(all);
      foreach (IHardware board in all.Where(h => h.HardwareType == HardwareType.Mainboard))
        Add(board, () => BuildMainboard(board), () => new[] { board }.Concat(board.SubHardware));
      IHardware? firstDrive = all.FirstOrDefault(h => h.HardwareType == HardwareType.HDD);
      if (firstDrive != null)
        Add(firstDrive, BuildStorage,
          () => computer.Hardware.Where(h => h.HardwareType == HardwareType.HDD));
      IHardware? firstAdapter = all.FirstOrDefault(h => h.HardwareType == HardwareType.Network);
      networkCard = null;
      if (firstAdapter != null) {
        Add(firstAdapter, BuildNetwork,
          () => computer.Hardware.Where(h => h.HardwareType == HardwareType.Network), true);
        networkCard = slots[slots.Count - 1].Card;
      }
      foreach (IHardware battery in all.Where(h => h.HardwareType == HardwareType.Battery))
        Add(battery, () => BuildBattery(battery), () => new[] { battery }, true);
      foreach (IHardware cooler in all.Where(h => h.HardwareType == HardwareType.Cooler))
        Add(cooler, () => BuildCooler(cooler), () => new[] { cooler }, true);
      foreach (IHardware psu in all.Where(h => h.HardwareType == HardwareType.Psu))
        Add(psu, () => BuildPsu(psu), () => new[] { psu }, true);
      // "This PC" (the energy engine's wall power) is the readout in the header, not a module.
      foreach (IHardware other in all.Where(h => h.HardwareType == HardwareType.TBalancer ||
        h.HardwareType == HardwareType.Heatmaster ||
        (h.HardwareType == HardwareType.PowerMonitor && h.Identifier.ToString() != "/pc")))
        Add(other, () => BuildGeneric(other), () => new[] { other }, true);
      // Favourites and modules of other features, then the saved order (OverviewPanel.Edit.cs).
      AddLayoutModules();
      ApplyLayout();
      if (editing)
        foreach (CardSlot slot in slots)
          AttachEditing(slot);

      host.ResumeLayout(false);
    }

    private void Add(IHardware? target, Func<CardModel> build,
      Func<IEnumerable<IHardware>> specSources, bool secondary = false, string? key = null) {
      SensorCard card = new SensorCard { Theme = theme, TabIndex = slots.Count };
      CardSlot slot = new CardSlot(card, build, target, specSources) {
        Secondary = secondary,
        Key = key ?? NextKey(KindFor(target)) // OverviewPanel.Edit.cs
      };
      card.MouseUp += OnCardMouseUp;
      card.ExpandedChanged += delegate {
        Refresh(slot);
        LayoutCards(true);
        if (card.Expanded)
          host.ScrollControlIntoView(card);
      };
      card.MoreInfoClicked += delegate {
        if (slot.Open != null)
          slot.Open();
        else
          DetailsRequested?.Invoke(this, slot.Target);
      };
      card.TrendClicked += delegate {
        ISensor? sensor = card.Model.TrendSensor;
        if (sensor != null)
          HistoryRequested?.Invoke(this, sensor);
      };
      card.MouseWheel += OnCardMouseWheel;
      slots.Add(slot);
      host.Controls.Add(card);
    }

    private void OnCardMouseWheel(object? sender, MouseEventArgs e) {
      int y = -host.AutoScrollPosition.Y - e.Delta;
      host.AutoScrollPosition = new Point(0, Math.Max(0, y));
    }

    /// <summary>
    /// Masonry layout: each card goes into the currently shortest column; a
    /// wide card takes the two neighbouring columns that are free soonest.
    /// When a card changes height during an update, the cards around it glide
    /// to their new places; resizing the window moves them immediately. While
    /// a module is dragged, a placeholder of its size holds the place it
    /// would drop into (OverviewPanel.Edit.cs).
    /// </summary>
    private void LayoutCards(bool animate) {
      if (slots.Count == 0)
        return;
      if (!animate)
        moves.Clear();

      int margin = S(Theme.PageMargin), gap = S(Theme.Gutter);
      int available = Math.Max(S(MinimumModuleWidth), host.ClientSize.Width - 2 * margin);
      NoteWidthClass(ColumnsThatFit(available, gap)); // OverviewPanel.Edit.cs
      int columns = ColumnCount(available, gap); // OverviewPanel.Layout.cs
      lastColumns = columns;
      int width = (available - (columns - 1) * gap) / columns;

      masonry.Reset(columns);
      foreach (CardSlot each in slots)
        each.PlacedEarly = false;
      // Outside editing, a later one-column module may fill the hole a wide
      // module would leave; while the layout is edited, the order is exact.
      bool backfill = !editing && columns >= 2;
      Point scroll = host.AutoScrollPosition;
      CardSlot? dragged = dragging ? dragSlot : null;
      otherTargets.Clear();
      int laid = 0;
      bool placeholderPlaced = false;
      host.SuspendLayout();
      for (int index = 0; index <= slots.Count; index++) {
        // The placeholder of a dragged module takes its turn at the drop index.
        if (dragged != null && !placeholderPlaced && laid == dropIndex) {
          SetPlaceholder(Place(dragged, width, gap, columns, margin, scroll)); // OverviewPanel.Edit.cs
          placeholderPlaced = true;
        }
        if (index == slots.Count)
          break;
        CardSlot slot = slots[index];
        if (!Laid(slot)) {
          slot.Placed = false;
          continue;
        }
        if (slot == dragged || slot.PlacedEarly)
          continue;
        if (backfill && slot.Wide)
          Backfill(index, width, gap, columns, margin, scroll, animate);
        Settle(slot, Place(slot, width, gap, columns, margin, scroll), animate, dragged != null);
        laid++;
      }
      // The page margin under the last module only matters once the rack
      // scrolls; when the modules fit, it must not add a scroll bar of its own.
      int tallest = masonry.Tallest;
      int bottom = S(4) + tallest - gap;
      host.AutoScrollMargin = new Size(0, bottom > host.ClientSize.Height ? margin : 0);
      host.ResumeLayout(true);
    }

    // Reused by every layout pass, so a steady update allocates nothing here.
    private readonly MasonryColumns masonry = new MasonryColumns();
    private int lastColumns = 1;

    /// <summary>Moves a card to its place, gliding when it was on screen at the same width.</summary>
    private void Settle(CardSlot slot, Rectangle target, bool animate, bool collect) {
      SensorCard card = slot.Card;
      if (collect)
        otherTargets.Add(target);
      bool canGlide = animate && slot.Placed && Animator.Enabled &&
        Animator.IsOnScreen(this) && card.Width == target.Width;
      if (canGlide && card.Bounds != target)
        MoveTo(card, target);
      else if (!moves.ContainsKey(card) && card.Bounds != target)
        card.Bounds = target;
      slot.Placed = true;
    }

    /// <summary>
    /// Before the wide module at <paramref name="wideIndex"/>: while it would
    /// leave a hole above itself, the next one-column module in the order
    /// goes first and fills it (MasonryColumns.ShouldFillBeforeWide).
    /// </summary>
    private void Backfill(int wideIndex, int width, int gap, int columns, int margin, Point scroll, bool animate) {
      int minimumHole = S(64);
      for (int j = wideIndex + 1; j < slots.Count; j++) {
        CardSlot next = slots[j];
        if (!Laid(next) || next.PlacedEarly)
          continue;
        if (next.Wide)
          return; // only one-column modules move up, and never past another wide one
        if (!masonry.ShouldFillBeforeWide(next.Card.GetPreferredHeight(width), gap, minimumHole))
          return;
        Settle(next, Place(next, width, gap, columns, margin, scroll), animate, false);
        next.PlacedEarly = true;
      }
    }

    /// <summary>The place of the next module in the masonry, advancing the column heights.</summary>
    private Rectangle Place(CardSlot slot, int width, int gap, int columns, int margin, Point scroll) {
      SensorCard card = slot.Card;
      Padding shadow = card.ShadowPadding;
      bool wide = slot.Wide && columns >= 2;
      int cardWidth = wide ? 2 * width + gap : width;
      int height = card.GetPreferredHeight(cardWidth);
      int column;
      int top = wide ? masonry.PlaceWide(height, gap, out column) : masonry.PlaceNormal(height, gap, out column);
      return new Rectangle(
        margin + column * (width + gap) + scroll.X - shadow.Left,
        S(4) + top + scroll.Y - shadow.Top,
        cardWidth + shadow.Horizontal, height + shadow.Vertical);
    }

    private void MoveTo(SensorCard card, Rectangle target) {
      if (moves.TryGetValue(card, out CardMove existing) && existing.To == target)
        return;
      bool idle = moves.Count == 0;
      moves[card] = new CardMove(card.Bounds, target, Animator.Now);
      if (idle)
        Animator.Run(MoveFrame);
    }

    private bool MoveFrame() {
      if (IsDisposed) {
        moves.Clear();
        return false;
      }
      foreach (KeyValuePair<SensorCard, CardMove> entry in moves.ToList()) {
        CardMove move = entry.Value;
        float t = Easing.OutCubic((float)((Animator.Now - move.Start) / MoveSeconds));
        entry.Key.Bounds = new Rectangle(
          (int)Math.Round(move.From.X + (move.To.X - move.From.X) * t),
          (int)Math.Round(move.From.Y + (move.To.Y - move.From.Y) * t),
          (int)Math.Round(move.From.Width + (move.To.Width - move.From.Width) * t),
          (int)Math.Round(move.From.Height + (move.To.Height - move.From.Height) * t));
        if (t >= 1)
          moves.Remove(entry.Key);
      }
      return moves.Count > 0;
    }

    // ---- sensor helpers -----------------------------------------------------------

    private static IEnumerable<ISensor> AllSensors(IHardware hardware) {
      foreach (ISensor sensor in hardware.Sensors)
        yield return sensor;
      foreach (IHardware sub in hardware.SubHardware)
        foreach (ISensor sensor in AllSensors(sub))
          yield return sensor;
    }

    private static bool HasValue(ISensor? sensor) {
      return sensor != null && sensor.Value.HasValue &&
        !float.IsNaN(sensor.Value.Value);
    }

    private static ISensor? Find(IEnumerable<ISensor> sensors, SensorType type,
      string name) {
      return sensors.FirstOrDefault(s => s.SensorType == type &&
        string.Equals(s.DefaultName, name, StringComparison.OrdinalIgnoreCase));
    }

    private static bool Contains(string text, string fragment) {
      return text.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static float? TjMax(ISensor? sensor) {
      if (sensor == null)
        return null;
      foreach (IParameter parameter in sensor.Parameters)
        if (parameter.Name.StartsWith("TjMax", StringComparison.OrdinalIgnoreCase))
          return parameter.Value;
      return null;
    }

    /// <summary>"NVIDIA NVIDIA GeForce RTX 3070" becomes "NVIDIA GeForce RTX 3070".</summary>
    private static string CleanName(string name) {
      string[] words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
      if (words.Length > 1 &&
        string.Equals(words[0], words[1], StringComparison.OrdinalIgnoreCase))
        return string.Join(" ", words.Skip(1));
      return name;
    }

    // ---- formatting -----------------------------------------------------------------

    private bool Fahrenheit {
      get { return unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit; }
    }

    private string TemperatureUnitText {
      get { return Fahrenheit ? "°F" : "°C"; }
    }

    private float ToDisplayTemperature(float celsius) {
      return Fahrenheit ? celsius * 1.8f + 32 : celsius;
    }

    private string Temperature(float? celsius) {
      return celsius.HasValue
        ? ToDisplayTemperature(celsius.Value).ToString("F0", CultureInfo.CurrentCulture) +
          " " + TemperatureUnitText
        : "–";
    }

    private static string Percent(float? value) {
      return value.HasValue
        ? value.Value.ToString("F0", CultureInfo.CurrentCulture) + " %" : "–";
    }

    private static string Watts(float? value) {
      return value.HasValue
        ? value.Value.ToString(value.Value < 100 ? "F1" : "F0",
          CultureInfo.CurrentCulture) + " W"
        : "–";
    }

    private static string Rpm(float? value) {
      if (!value.HasValue)
        return "–";
      return value.Value < 1 ? "0 RPM"
        : value.Value.ToString("N0", CultureInfo.CurrentCulture) + " RPM";
    }

    private static string Volts(float? value) {
      return value.HasValue
        ? value.Value.ToString(value.Value < 2 ? "F3" : "F2",
          CultureInfo.CurrentCulture) + " V"
        : "–";
    }

    private static string Megabytes(float? megabytes) {
      if (!megabytes.HasValue)
        return "–";
      return megabytes.Value >= 1024
        ? (megabytes.Value / 1024).ToString("F1", CultureInfo.CurrentCulture) + " GB"
        : megabytes.Value.ToString("F0", CultureInfo.CurrentCulture) + " MB";
    }

    /// <summary>"3.1 of 16.0 GB": one unit for both, so the cell fits a narrow module.</summary>
    private static string MegabytesOf(float? used, float total) {
      if (!used.HasValue)
        return "–";
      if (total < 1024)
        return TrF("{0} of {1} MB", used.Value.ToString("F0", CultureInfo.CurrentCulture),
          total.ToString("F0", CultureInfo.CurrentCulture));
      return TrF("{0} of {1} GB", (used.Value / 1024).ToString("F1", CultureInfo.CurrentCulture),
        (total / 1024).ToString("F1", CultureInfo.CurrentCulture));
    }

    private static string Gigabytes(float? gigabytes) {
      return gigabytes.HasValue
        ? gigabytes.Value.ToString("F1", CultureInfo.CurrentCulture) + " GB" : "–";
    }

    private static Severity AtLeast(float? value, float warm, float hot) {
      if (!value.HasValue)
        return Severity.Normal;
      return value.Value >= hot ? Severity.Hot
        : value.Value >= warm ? Severity.Warm : Severity.Normal;
    }

    private static Severity Worst(params Severity[] severities) {
      return severities.Length == 0 ? Severity.Normal : severities.Max();
    }

    private void SetHero(CardModel model, float? celsius, string label,
      Severity severity, ISensor? trend) {
      model.HeroNumber = celsius.HasValue ? ToDisplayTemperature(celsius.Value) : (float?)null;
      model.HeroDecimals = 0;
      model.HeroValue = "–";
      model.HeroUnit = TemperatureUnitText;
      model.HeroLabel = label + SourceSuffix(trend);
      model.HeroSeverity = severity;
      model.Trend = Trend(trend);
      model.TrendSensor = trend;
      model.TrendLabel = Tr("Last 5 minutes");
    }

    /// <summary>"  ·  estimated" or "  ·  calibrated" after a hero's label; empty for a measured reading.</summary>
    private static string SourceSuffix(ISensor? sensor) {
      switch (sensor?.Source) {
        case SensorSource.Estimated: return Tr("  ·  estimated");
        case SensorSource.Calibrated: return Tr("  ·  calibrated");
        default: return "";
      }
    }

    /// <summary>
    /// A metric from a sensor: an estimate reads "≈ 12 W" in a quieter ink,
    /// so it is never mistaken for a measurement.
    /// </summary>
    internal static CardMetric FromSensor(string label, string value, ISensor? sensor,
      Severity severity = Severity.Normal, float? fraction = null) {
      bool estimated = sensor != null && sensor.Source == SensorSource.Estimated && value != "–";
      return new CardMetric(label, estimated ? "≈ " + value : value, severity, fraction) { Quiet = estimated };
    }

    /// <summary>A temperature scale under the hero, given in °C and shown in the display unit.</summary>
    private void SetScale(CardModel model, float min, float max, float warm, float hot) {
      model.ScaleMin = ToDisplayTemperature(min);
      model.ScaleMax = ToDisplayTemperature(max);
      model.ScaleWarm = ToDisplayTemperature(warm);
      model.ScaleHot = ToDisplayTemperature(hot);
      model.ScaleStep = Fahrenheit ? 18 : 10;
    }

    private void SetHeroPercent(CardModel model, float? value, string label,
      Severity severity, ISensor? trend) {
      model.HeroNumber = value;
      model.HeroDecimals = 0;
      model.HeroValue = "–";
      model.HeroUnit = "%";
      model.HeroLabel = label + SourceSuffix(trend);
      model.HeroSeverity = severity;
      model.Trend = Trend(trend);
      model.TrendSensor = trend;
      model.TrendLabel = Tr("Last 5 minutes");
    }

    private static string AccessNote(string what) {
      return HardwareAccess.Tier == AccessTier.Deep
        ? TrF("{0} are not available on this hardware.", what)
        : TrF("{0} need full sensor access. Set it up in Settings › Hardware access.", what);
    }

    // ---- cards -----------------------------------------------------------------------

    private CardModel BuildCpu(IHardware cpu) {
      List<ISensor> sensors = AllSensors(cpu).ToList();
      CardModel model = new CardModel { Badge = "CPU", Title = CleanName(cpu.Name) };

      int cores = sensors.Count(s => s.SensorType == SensorType.Load &&
        !string.Equals(s.DefaultName, "CPU Total", StringComparison.OrdinalIgnoreCase));
      model.Subtitle = cores > 0 ? TrN(cores, "Processor  ·  {0} cores", "Processor  ·  {0} cores") : Tr("Processor");
      if (cpu is IHardwareSpecs facts) {
        try {
          string? architecture = facts.GetSpecs()
            .FirstOrDefault(s => s.Label == "Microarchitecture")?.Value;
          if (architecture != null)
            model.Subtitle += "  ·  " + architecture;
        } catch (Exception) {
          // Cosmetic.
        }
      }

      ISensor? total = Find(sensors, SensorType.Load, "CPU Total");
      List<ISensor> temperatures = sensors
        .Where(s => s.SensorType == SensorType.Temperature && HasValue(s)).ToList();
      ISensor? package = temperatures.FirstOrDefault(s => Contains(s.DefaultName, "Package")) ??
        temperatures.FirstOrDefault(s => Contains(s.DefaultName, "Tctl")) ??
        temperatures.FirstOrDefault(s => Contains(s.DefaultName, "Tdie"));
      ISensor? hottest = temperatures.Where(s => s != package)
        .OrderByDescending(s => s.Value).FirstOrDefault();
      ISensor? power = Find(sensors, SensorType.Power, "CPU Package") ??
        sensors.FirstOrDefault(s => s.SensorType == SensorType.Power && HasValue(s));

      ISensor? hero = package ?? hottest;
      if (hero != null) {
        float tjMax = TjMax(hero) ?? 100;
        Severity Heat(float? value) => AtLeast(value, tjMax - 20, tjMax - 10);

        SetHero(model, hero.Value,
          package != null ? Tr("Package temperature") : TrF("{0} temperature", hero.Name),
          Heat(hero.Value), hero);
        SetScale(model, 20, tjMax, tjMax - 20, tjMax - 10);
        model.Metrics.Add(new CardMetric(Tr("Load"), Percent(total?.Value),
          fraction: total?.Value / 100));
        model.Metrics.Add(FromSensor(Tr("Power"), Watts(power?.Value), power));
        if (hottest != null)
          model.Metrics.Add(new CardMetric(Tr("Hottest core"), Temperature(hottest.Value),
            Heat(hottest.Value)));
        model.Metrics.Add(new CardMetric(Tr("Peak this session"), Temperature(hero.Max),
          Heat(hero.Max)));
      } else {
        SetHeroPercent(model, total?.Value, Tr("Total load"),
          AtLeast(total?.Value, 85, 97), total);
        ISensor? fastest = sensors
          .Where(s => s.SensorType == SensorType.Clock && HasValue(s) &&
            !Contains(s.DefaultName, "Bus"))
          .OrderByDescending(s => s.Value).FirstOrDefault();
        model.Metrics.Add(new CardMetric(Tr("Fastest core"), fastest?.Value != null
          ? (fastest.Value.Value / 1000).ToString("F2", CultureInfo.CurrentCulture) + " GHz"
          : "–"));
        model.Metrics.Add(new CardMetric(Tr("Peak load"), Percent(total?.Max)));
        model.Note = AccessNote(Tr("Temperatures and power"));
      }
      return model;
    }

    private CardModel BuildGpu(IHardware gpu) {
      List<ISensor> sensors = AllSensors(gpu).ToList();
      CardModel model = new CardModel { Badge = "GPU", Title = CleanName(gpu.Name) };

      ISensor? temperature = Find(sensors, SensorType.Temperature, "GPU Core") ??
        sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && HasValue(s));
      ISensor? load = Find(sensors, SensorType.Load, "GPU Core") ??
        sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && HasValue(s));
      ISensor? power = sensors.FirstOrDefault(s => s.SensorType == SensorType.Power && HasValue(s));
      ISensor? fan = sensors.FirstOrDefault(s => s.SensorType == SensorType.Fan && HasValue(s));
      ISensor? memoryUsed = Find(sensors, SensorType.SmallData, "GPU Memory Used");
      ISensor? memoryTotal = Find(sensors, SensorType.SmallData, "GPU Memory Total");
      // GPUs without a vendor memory sensor (Intel) report through D3D:
      // dedicated memory on a card, shared system memory on integrated graphics.
      if (!HasValue(memoryUsed) || !HasValue(memoryTotal)) {
        ISensor? dedicatedTotal = Find(sensors, SensorType.SmallData, "D3D Dedicated Memory Total");
        bool card = HasValue(dedicatedTotal) && dedicatedTotal!.Value >= 1024;
        memoryUsed = Find(sensors, SensorType.SmallData,
          card ? "D3D Dedicated Memory Used" : "D3D Shared Memory Used");
        memoryTotal = card ? dedicatedTotal :
          Find(sensors, SensorType.SmallData, "D3D Shared Memory Total");
      }

      model.Subtitle = HasValue(memoryTotal)
        ? TrF("Graphics  ·  {0}", Megabytes(memoryTotal!.Value)) : Tr("Graphics");

      Severity Heat(float? value) => AtLeast(value, 75, 83);
      if (HasValue(temperature)) {
        SetHero(model, temperature!.Value, Tr("Core temperature"), Heat(temperature.Value),
          temperature);
        // Most GPUs begin to slow down in the low 90s; the zones follow Heat.
        SetScale(model, 20, 95, 75, 83);
      }
      else
        SetHeroPercent(model, load?.Value, Tr("Core load"), Severity.Normal, load);

      model.Metrics.Add(new CardMetric(Tr("Load"), Percent(load?.Value),
        fraction: load?.Value / 100));
      // Integrated graphics have no fan and often no power reading: leave
      // the cell out rather than showing a dash that reads as a fault.
      if (sensors.Exists(s => s.SensorType == SensorType.Power))
        model.Metrics.Add(FromSensor(Tr("Power"), Watts(power?.Value), power));
      if (sensors.Exists(s => s.SensorType == SensorType.Fan))
        model.Metrics.Add(new CardMetric(Tr("Fan"), Rpm(fan?.Value)));
      if (HasValue(memoryUsed) && HasValue(memoryTotal) && memoryTotal!.Value > 0)
        model.Metrics.Add(new CardMetric(Tr("Video memory"),
          MegabytesOf(memoryUsed!.Value, memoryTotal.Value!.Value),
          fraction: memoryUsed.Value / memoryTotal.Value));
      AddEngineRows(model, sensors); // OverviewPanel.Devices.cs
      return model;
    }

    private CardModel BuildMemory(IHardware ram, IReadOnlyList<IHardware> modules) {
      List<ISensor> sensors = AllSensors(ram).ToList();
      CardModel model = new CardModel { Badge = "RAM", Title = ram.Name };

      ISensor? load = Find(sensors, SensorType.Load, "Memory");
      ISensor? used = Find(sensors, SensorType.Data, "Used Memory");
      ISensor? available = Find(sensors, SensorType.Data, "Available Memory");
      ISensor? virtualLoad = Find(sensors, SensorType.Load, "Virtual Memory");

      model.Subtitle = HasValue(used) && HasValue(available)
        ? TrF("Memory  ·  {0} usable", Gigabytes(used!.Value + available!.Value))
        : Tr("Memory");
      if (modules.Count > 0)
        model.Subtitle += "  ·  " + TrN(modules.Count, "1 module", "{0} modules");
      if (load != null || modules.Count == 0) {
        SetHeroPercent(model, load?.Value, Tr("In use"), AtLeast(load?.Value, 80, 90), load);
        model.Metrics.Add(new CardMetric(Tr("Used"), Gigabytes(used?.Value)));
        model.Metrics.Add(new CardMetric(Tr("Available"), Gigabytes(available?.Value)));
        model.Metrics.Add(new CardMetric(Tr("Virtual memory"), Percent(virtualLoad?.Value),
          AtLeast(virtualLoad?.Value, 80, 90), virtualLoad?.Value / 100));
      }
      AddModuleRows(model, modules, load == null); // OverviewPanel.Layout.cs
      return model;
    }

    /// <summary>Nominal value of a supply rail from its name, or null.</summary>
    private static float? NominalVoltage(string name) {
      string n = name.Replace(" ", "").ToUpperInvariant();
      if (n.Contains("VBAT"))
        return 3.0f;
      if (n.Contains("12V"))
        return 12f;
      if (n.Contains("3.3V") || n.Contains("3VSB") || n.Contains("3VCC") || n.Contains("AVCC"))
        return 3.3f;
      if (n.Contains("5V"))
        return 5f;
      return null;
    }

    private CardModel BuildMainboard(IHardware board) {
      List<ISensor> sensors = AllSensors(board).ToList();
      CardModel model = new CardModel { Badge = "MB", Title = board.Name };
      string chips = string.Join(", ", board.SubHardware.Select(h => h.Name));
      model.Subtitle = chips.Length > 0 ? TrF("Motherboard  ·  {0}", chips) : Tr("Motherboard");

      List<ISensor> temperatures = sensors
        .Where(s => s.SensorType == SensorType.Temperature && HasValue(s))
        .OrderByDescending(s => s.Value).ToList();
      List<ISensor> fans = sensors
        .Where(s => s.SensorType == SensorType.Fan && HasValue(s)).ToList();
      // Inputs a board configuration hides are unwired or unscaled: their
      // readings are not rail voltages and must not raise a warning here.
      List<ISensor> voltages = sensors
        .Where(s => s.SensorType == SensorType.Voltage && HasValue(s) &&
          !s.IsDefaultHidden).ToList();

      if (temperatures.Count == 0 && fans.Count == 0 && voltages.Count == 0) {
        model.Note = AccessNote(Tr("Fans, voltages and board temperatures"));
        return model;
      }

      Severity Heat(float? value) => AtLeast(value, 70, 85);
      if (temperatures.Count > 0) {
        ISensor hottest = temperatures[0];
        SetHero(model, hottest.Value, TrF("Hottest  ·  {0}", hottest.Name),
          Heat(hottest.Value), hottest);
        foreach (ISensor temperature in temperatures.Skip(1).Take(3))
          model.Metrics.Add(new CardMetric(temperature.Name,
            Temperature(temperature.Value), Heat(temperature.Value)));
      } else {
        model.HeroNumber = fans.Count;
        model.HeroLabel = Tr("Fans detected");
      }

      foreach (ISensor fan in fans.Take(6))
        model.Rows.Add(new CardMetric(fan.Name, Rpm(fan.Value)));

      foreach (ISensor voltage in voltages) {
        bool core = Contains(voltage.DefaultName, "VCore");
        float? nominal = NominalVoltage(voltage.Name);
        if (!core && !nominal.HasValue)
          continue;
        Severity severity = Severity.Normal;
        if (nominal.HasValue && voltage.Value.HasValue) {
          float deviation = Math.Abs(voltage.Value.Value - nominal.Value) / nominal.Value;
          if (nominal.Value == 3.0f)
            severity = voltage.Value.Value < 2.6f ? Severity.Hot
              : voltage.Value.Value < 2.8f ? Severity.Warm : Severity.Normal;
          else
            severity = deviation > 0.10f ? Severity.Hot
              : deviation > 0.05f ? Severity.Warm : Severity.Normal;
        }
        model.Rows.Add(new CardMetric(voltage.Name, Volts(voltage.Value), severity));
        if (model.Rows.Count >= 12)
          break;
      }
      return model;
    }

    private CardModel BuildStorage() {
      List<IHardware> drives = computer.Hardware
        .Where(h => h.HardwareType == HardwareType.HDD).ToList();
      CardModel model = new CardModel {
        Badge = "SSD",
        Title = Tr("Storage"),
        Subtitle = TrN(drives.Count, "1 drive", "{0} drives")
      };

      Severity Heat(float? value) => AtLeast(value, 60, 70);
      ISensor? hottest = null;
      IHardware? hottestDrive = null;
      // Activity across the drives: the busiest drive's active time, and the total rates.
      float? busiest = null, reading = null, writing = null;

      foreach (IHardware drive in drives) {
        List<ISensor> sensors = AllSensors(drive).ToList();
        ISensor? temperature = sensors.FirstOrDefault(s =>
          s.SensorType == SensorType.Temperature && HasValue(s));
        ISensor? used = Find(sensors, SensorType.Load, "Used Space");
        ISensor? life = Find(sensors, SensorType.Level, "Remaining Life");
        ISensor? spare = Find(sensors, SensorType.Level, "Available Spare");
        ISensor? activity = Find(sensors, SensorType.Load, "Total Activity");
        ISensor? read = Find(sensors, SensorType.Throughput, "Read Rate");
        ISensor? write = Find(sensors, SensorType.Throughput, "Write Rate");
        if (HasValue(activity))
          busiest = Math.Max(busiest ?? 0, activity!.Value!.Value);
        if (HasValue(read))
          reading = (reading ?? 0) + read!.Value!.Value;
        if (HasValue(write))
          writing = (writing ?? 0) + write!.Value!.Value;

        if (temperature != null && (hottest == null || temperature.Value > hottest.Value)) {
          hottest = temperature;
          hottestDrive = drive;
        }

        List<string> parts = new List<string>();
        if (HasValue(temperature))
          parts.Add(Temperature(temperature!.Value));
        if (HasValue(life))
          parts.Add(TrF("{0} life", Percent(life!.Value)));
        if (HasValue(used))
          parts.Add(TrF("{0} full", Percent(used!.Value)));

        Severity lifeSeverity = !HasValue(life) ? Severity.Normal
          : life!.Value <= 10 ? Severity.Hot
          : life.Value <= 25 ? Severity.Warm : Severity.Normal;
        Severity spareSeverity = HasValue(spare) && spare!.Value < 10
          ? Severity.Warm : Severity.Normal;
        // The text speaks for temperature and wear, the meter for the fill
        // level, so a full but cool drive does not read as a warm one.
        Severity severity = Worst(Heat(temperature?.Value), lifeSeverity, spareSeverity);

        model.Rows.Add(new CardMetric(drive.Name,
          parts.Count > 0 ? string.Join("  ·  ", parts) : "–", severity,
          used?.Value / 100, AtLeast(used?.Value, 85, 95)));
      }

      if (busiest.HasValue) {
        string text = Percent(busiest.Value);
        if (reading.HasValue && writing.HasValue)
          text = TrF("{0}  ·  read {1}  ·  write {2}", text, DriveRate(reading.Value), DriveRate(writing.Value));
        model.Rows.Add(new CardMetric(drives.Count == 1 ? Tr("Activity") : Tr("Busiest drive"), text, Severity.Normal,
          busiest.Value / 100));
      }

      if (hottest != null) {
        SetHero(model, hottest.Value, TrF("Hottest  ·  {0}", hottestDrive!.Name),
          Heat(hottest.Value), hottest);
      } else {
        model.HeroNumber = drives.Count;
        model.HeroLabel = Tr("Drives");
      }
      return model;
    }

    /// <summary>A drive's rate, MB/s (2^20 bytes) in: "410 KB/s", "12.5 MB/s", "1.8 GB/s".</summary>
    internal static string DriveRate(float megabytesPerSecond) {
      CultureInfo c = CultureInfo.CurrentCulture;
      float v = Math.Max(0, megabytesPerSecond);
      if (v < 1)
        return (v * 1024).ToString("F0", c) + " KB/s";
      if (v >= 1000)
        return (v / 1024).ToString("F2", c) + " GB/s";
      return v.ToString(v < 100 ? "F1" : "F0", c) + " MB/s";
    }

    private CardModel BuildGeneric(IHardware hardware) {
      List<ISensor> sensors = AllSensors(hardware).ToList();
      bool power = hardware.HardwareType == HardwareType.PowerMonitor;
      CardModel model = new CardModel {
        Badge = power ? "PWR" : "FAN",
        Title = hardware.Name,
        Subtitle = power ? Tr("Power monitor") : Tr("Fan controller")
      };
      ISensor? temperature = sensors.FirstOrDefault(s =>
        s.SensorType == SensorType.Temperature && HasValue(s));
      if (temperature != null)
        SetHero(model, temperature.Value, temperature.Name, Severity.Normal, temperature);
      foreach (ISensor fan in sensors.Where(s => s.SensorType == SensorType.Fan && HasValue(s)).Take(6))
        model.Rows.Add(new CardMetric(fan.Name, Rpm(fan.Value)));
      return model;
    }
  }

  /// <summary>Title, access state and the two actions above the cards.</summary>
  internal sealed partial class OverviewHeader : Control, IUiCacheOwner {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding |
      TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    private static string DetailsText => Tr("More info");
    private static string ExportText => Tr("Export for AI");
    private const float EntranceSeconds = 0.55f;

    private Theme theme = Theme.Current;
    private Rectangle detailsBounds, exportBounds, chipBounds, coolingBounds, gameBounds;
    private readonly AnimatedValue detailsHover, exportHover;
    private int pressed; // 0 none, 1 details, 2 export, 3 chip, 4 cooling, 5 power, 6 check, 7 game
    private double entranceStart = double.NaN;
    private int fontDpi;
    private Font? titleFont, subtitleFont, chipFont, buttonFont;
    private bool showExport;

    public OverviewHeader() {
      SetStyle(ControlStyles.AllPaintingInWmPaint |
        ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
        ControlStyles.ResizeRedraw, true);
      detailsHover = new AnimatedValue(this, Motion.Micro);
      detailsHover.Set(0);
      exportHover = new AnimatedValue(this, Motion.Micro);
      exportHover.Set(0);
      chipPulse = new AnimatedValue(this, 1.8f, Easing.Linear) {
        InvalidateRegion = () => Rectangle.Inflate(chipPulseBounds, 4, 4)
      };
      chipPulse.Set(1);
    }

    // Three soft pulses when an alert appears, then stillness: attention
    // without a permanently moving element.
    private readonly AnimatedValue chipPulse;
    private Rectangle chipPulseBounds;
    private string lastChip = "";

    /// <summary>Call after changing <see cref="Chip"/>; pulses when a new alert appears.</summary>
    public void NoteChipChanged() {
      if (Chip == lastChip)
        return;
      bool alert = ChipClickable && ChipSeverity != Severity.Normal;
      lastChip = Chip;
      if (alert) {
        chipPulse.Set(0, false);
        chipPulse.Set(1);
      }
    }

    public event EventHandler? DetailsClicked;
    public event EventHandler? ExportClicked;
    public event EventHandler? ChipClicked;
    public event EventHandler? CoolingClicked;
    public event EventHandler? GameClicked;

    /// <summary>A third, clickable chip while a game runs ("Playing · 92 FPS"); empty hides it.</summary>
    public string Game { get; set; } = "";

    /// <summary>A second, clickable chip for cooling health ("Cooling: CPU worse"); empty hides it.</summary>
    public string Cooling { get; set; } = "";
    public Severity CoolingSeverity { get; set; }

    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string Chip { get; set; } = "";
    public Severity ChipSeverity { get; set; }

    /// <summary>Whether the chip opens something (the alert list) when clicked.</summary>
    public bool ChipClickable { get; set; }

    public bool ShowDetails { get; set; } = true;

    public bool ShowExport {
      get { return showExport; }
      set {
        showExport = value;
        Invalidate();
      }
    }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        Invalidate();
      }
    }

    public void PlayEntrance() {
      if (!Animator.Enabled)
        return;
      entranceStart = Animator.Now;
      Animator.Run(() => {
        if (IsDisposed)
          return false;
        Invalidate();
        return EntranceProgress < 1;
      });
    }

    private float EntranceProgress {
      get {
        return double.IsNaN(entranceStart) ? 1
          : Easing.OutQuint((float)((Animator.Now - entranceStart) / EntranceSeconds));
      }
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      foreach (Font? font in new[] { titleFont, subtitleFont, chipFont, buttonFont })
        font?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.HeadingFamily, 17f, FontStyle.Regular, DeviceDpi);
      subtitleFont = Theme.CaptionFont(DeviceDpi, 8f);
      chipFont = Theme.CaptionFont(DeviceDpi, 8f);
      buttonFont = Theme.CreateFont(Theme.SemiboldFamily, 9.5f, FontStyle.Regular, DeviceDpi);
      int height = (int)Math.Ceiling(S(22) + titleFont.Height + S(6) +
        Math.Max(subtitleFont.Height, chipFont.Height + S(6)) + S(12));
      if (Height != height)
        Height = height;
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      fontDpi = 0;
      EnsureFonts();
      Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e) {
      base.OnHandleCreated(e);
      EnsureFonts();
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        foreach (Font? font in new[] { titleFont, subtitleFont, chipFont, buttonFont })
          font?.Dispose();
        DisposePowerFonts();
        DisposeCheckFont();
      }
      base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;

      float enter = EntranceProgress;
      float margin = S(Theme.PageMargin);
      float y = S(22) + (1 - enter) * S(10);

      TextRenderer.DrawText(g, Title, titleFont!, new Point((int)margin, (int)y),
        theme.Text, Flags);
      float leftExtent = margin + TextRenderer.MeasureText(Title, titleFont!, Size.Empty, Flags).Width;
      float rowY = y + titleFont!.Height + S(6);

      string subtitle = Theme.Caption(Subtitle);
      Size subtitleSize = TextRenderer.MeasureText(subtitle, subtitleFont!, Size.Empty, Flags);
      float rowHeight = Math.Max(subtitleSize.Height, chipFont!.Height + S(6));
      TextRenderer.DrawText(g, subtitle, subtitleFont!,
        new Point((int)margin, (int)(rowY + (rowHeight - subtitleSize.Height) / 2)),
        theme.TextTertiary, Flags);

      // Buttons, right-aligned and centred on the title block.
      float right = Width - margin;
      float buttonHeight = buttonFont!.Height + S(16);
      float buttonY = S(22) + (titleFont.Height + S(6) + rowHeight - buttonHeight) / 2 +
        (1 - enter) * S(10);

      exportBounds = Rectangle.Empty;
      if (showExport) {
        Size exportText = TextRenderer.MeasureText(ExportText, buttonFont, Size.Empty, Flags);
        RectangleF export = new RectangleF(right - exportText.Width - S(32), buttonY,
          exportText.Width + S(32), buttonHeight);
        float h = exportHover.Value;
        if (pressed == 2)
          export.Inflate(-S(1), -S(1));
        Color fill = ColorMath.Lerp(theme.Accent, Theme.Blend(theme.Accent, theme.Background, 0.16f), h);
        using (GraphicsPath path = Theme.RoundedRect(export, S(Theme.RadiusControl)))
        using (SolidBrush brush = new SolidBrush(fill))
          g.FillPath(brush, path);
        TextRenderer.DrawText(g, ExportText, buttonFont, Rectangle.Round(export),
          theme.OnAccent,
          Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        exportBounds = Rectangle.Round(export);
        right = export.Left - S(10);
      }

      detailsBounds = Rectangle.Empty;
      if (ShowDetails) {
        Size detailsText = TextRenderer.MeasureText(DetailsText, buttonFont, Size.Empty, Flags);
        RectangleF details = new RectangleF(right - detailsText.Width - S(32), buttonY,
          detailsText.Width + S(32), buttonHeight);
        if (pressed == 1)
          details.Inflate(-S(1), -S(1));
        float dh = detailsHover.Value;
        using (GraphicsPath path = Theme.RoundedRect(details, S(Theme.RadiusControl)))
        using (SolidBrush brush = new SolidBrush(
          ColorMath.Lerp(theme.Background, theme.SurfaceSunken, dh)))
        using (Pen pen = new Pen(ColorMath.Lerp(theme.BorderStrong,
          Theme.Blend(theme.BorderStrong, theme.Text, 0.35f), dh), Math.Max(1f, S(1)))) {
          g.FillPath(brush, path);
          g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, DetailsText, buttonFont, Rectangle.Round(details), theme.Text,
          Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        detailsBounds = Rectangle.Round(details);
        right = details.Left - S(10);
      }

      // The chips may not run under the power readout. Cooling may push Check
      // my PC out (it is in the ⋯ menu too); the game chip gives way to both.
      float powerMinimum = PowerMinimumWidth(); // OverviewPanel.Power.cs
      float chipLimit = right - powerMinimum - S(24);
      float chipLimitWithCheck = chipLimit - (showCheck ? CheckWidth(null) + S(26) : 0); // OverviewPanel.Check.cs

      chipBounds = Rectangle.Empty;
      float chipRight = 0;
      if (!string.IsNullOrEmpty(Chip)) {
        // A status lamp: a hairline box in the state colour with a square
        // indicator, like the legend of a front-panel LED.
        string chipText = Theme.Caption(Chip) + (ChipClickable ? "  ›" : "");
        Size chipSize = TextRenderer.MeasureText(chipText, chipFont, Size.Empty, Flags);
        float dot = S(6);
        RectangleF chip = new RectangleF(margin + subtitleSize.Width + S(14), rowY,
          S(8) + dot + S(7) + chipSize.Width + S(9), chipFont.Height + S(8));
        Color tint = ChipSeverity == Severity.Hot ? theme.Hot
          : ChipSeverity == Severity.Warm ? theme.Warm : theme.Signal;
        if (ChipClickable)
          chipBounds = Rectangle.Round(chip);
        chipPulseBounds = Rectangle.Ceiling(chip);
        float pulse = chipPulse.IsAnimating
          ? (float)Math.Max(0, Math.Sin(chipPulse.Value * 3 * Math.PI)) : 0;
        using (GraphicsPath path = Theme.RoundedRect(chip, S(Theme.RadiusSmall))) {
          g.FillPath(PaintCache.Brush(Theme.Blend(theme.Background, tint,
            (theme.IsDark ? 0.10f : 0.07f) + 0.22f * pulse)), path);
          g.DrawPath(PaintCache.Pen(Theme.Blend(theme.Background, tint, 0.55f),
            Math.Max(1f, S(1))), path);
        }
        float dotX = chip.Left + S(8), dotY = chip.Top + (chip.Height - dot) / 2;
        g.FillRectangle(PaintCache.Brush(tint), dotX, dotY, dot, dot);
        TextRenderer.DrawText(g, chipText, chipFont,
          new Point((int)(dotX + dot + S(7)),
            (int)(chip.Top + (chip.Height - chipSize.Height) / 2)),
          Theme.Blend(tint, theme.Text, theme.IsDark ? 0.25f : 0.35f), Flags);
        chipRight = chip.Right;
      }
      leftExtent = Math.Max(leftExtent, Math.Max(chipRight, margin + subtitleSize.Width));

      // The right end of the chip row, where the next chip starts.
      float rowRight = Math.Max(chipRight, margin + subtitleSize.Width);

      coolingBounds = Rectangle.Empty;
      if (!string.IsNullOrEmpty(Cooling)) {
        string text = Theme.Caption(Cooling) + "  ›";
        Size size = TextRenderer.MeasureText(text, chipFont, Size.Empty, Flags);
        float dot = S(6);
        float left = chipRight > 0 ? chipRight + S(8) : margin + subtitleSize.Width + S(14);
        if (left + S(24) + size.Width + dot > chipLimit) {
          // Too long for a narrow window: the short form still says where to look.
          text = Theme.Caption(Tr("Cooling")) + "  ›";
          size = TextRenderer.MeasureText(text, chipFont, Size.Empty, Flags);
        }
        RectangleF chip = new RectangleF(left, rowY, S(8) + dot + S(7) + size.Width + S(9), chipFont.Height + S(8));
        Color tint = CoolingSeverity == Severity.Hot ? theme.Hot : theme.Warm;
        if (chip.Right <= chipLimit) {
          coolingBounds = Rectangle.Round(chip);
          leftExtent = Math.Max(leftExtent, chip.Right);
          rowRight = chip.Right;
          using (GraphicsPath path = Theme.RoundedRect(chip, S(Theme.RadiusSmall))) {
            g.FillPath(PaintCache.Brush(Theme.Blend(theme.Background, tint, theme.IsDark ? 0.10f : 0.07f)), path);
            g.DrawPath(PaintCache.Pen(Theme.Blend(theme.Background, tint, 0.55f), Math.Max(1f, S(1))), path);
          }
          float dotX = chip.Left + S(8), dotY = chip.Top + (chip.Height - dot) / 2;
          g.FillRectangle(PaintCache.Brush(tint), dotX, dotY, dot, dot);
          TextRenderer.DrawText(g, text, chipFont,
            new Point((int)(dotX + dot + S(7)), (int)(chip.Top + (chip.Height - size.Height) / 2)),
            Theme.Blend(tint, theme.Text, theme.IsDark ? 0.25f : 0.35f), Flags);
        }
      }

      gameBounds = Rectangle.Empty;
      if (!string.IsNullOrEmpty(Game)) {
        // A live reading, so the signal lamp; hidden when it would crowd the power readout or Check my PC.
        string text = Theme.Caption(Game) + "  ›";
        Size size = TextRenderer.MeasureText(text, chipFont, Size.Empty, Flags);
        float dot = S(6);
        float left = rowRight + S(8);
        RectangleF chip = new RectangleF(left, rowY, S(8) + dot + S(7) + size.Width + S(9), chipFont.Height + S(8));
        if (chip.Right <= chipLimitWithCheck) {
          gameBounds = Rectangle.Round(chip);
          leftExtent = Math.Max(leftExtent, chip.Right);
          Color tint = theme.Signal;
          using (GraphicsPath path = Theme.RoundedRect(chip, S(Theme.RadiusSmall))) {
            g.FillPath(PaintCache.Brush(Theme.Blend(theme.Background, tint, theme.IsDark ? 0.10f : 0.07f)), path);
            g.DrawPath(PaintCache.Pen(Theme.Blend(theme.Background, tint, 0.55f), Math.Max(1f, S(1))), path);
          }
          float dotX = chip.Left + S(8), dotY = chip.Top + (chip.Height - dot) / 2;
          g.FillRectangle(PaintCache.Brush(tint), dotX, dotY, dot, dot);
          TextRenderer.DrawText(g, text, chipFont,
            new Point((int)(dotX + dot + S(7)), (int)(chip.Top + (chip.Height - size.Height) / 2)),
            Theme.Blend(tint, theme.Text, theme.IsDark ? 0.25f : 0.35f), Flags);
        }
      }

      // The PC's power, right-aligned on the title block (OverviewPanel.Power.cs),
      // with Check my PC to its left (OverviewPanel.Check.cs). The power
      // readout drops its caption before the button shortens.
      float checkWidth = CheckReserve(g);
      float powerLeft = DrawPower(g, right, S(17) + (1 - enter) * S(10), titleFont.Height + S(6) + rowHeight + S(8),
        leftExtent + checkWidth);
      DrawCheck(g, powerLeft, buttonY, buttonHeight, leftExtent);

      if (enter < 1) {
        using (SolidBrush veil = new SolidBrush(
          Color.FromArgb((int)Math.Round((1 - enter) * 255), theme.Background)))
          g.FillRectangle(veil, ClientRectangle);
      }
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      bool overDetails = detailsBounds.Contains(e.Location);
      bool overExport = exportBounds.Contains(e.Location);
      bool overChip = chipBounds.Contains(e.Location) || coolingBounds.Contains(e.Location) ||
        gameBounds.Contains(e.Location);
      bool overPower = powerBounds.Contains(e.Location);
      bool overCheck = checkBounds.Contains(e.Location);
      detailsHover.Set(overDetails ? 1 : 0);
      exportHover.Set(overExport ? 1 : 0);
      SetPowerHover(overPower);
      SetCheckHover(overCheck);
      Cursor = overDetails || overExport || overChip || overPower || overCheck ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      detailsHover.Set(0);
      exportHover.Set(0);
      SetPowerHover(false);
      SetCheckHover(false);
      pressed = 0;
      Cursor = Cursors.Default;
      Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e) {
      base.OnMouseDown(e);
      if (e.Button != MouseButtons.Left)
        return;
      pressed = detailsBounds.Contains(e.Location) ? 1
        : exportBounds.Contains(e.Location) ? 2
        : chipBounds.Contains(e.Location) ? 3
        : coolingBounds.Contains(e.Location) ? 4
        : powerBounds.Contains(e.Location) ? 5
        : checkBounds.Contains(e.Location) ? 6
        : gameBounds.Contains(e.Location) ? 7 : 0;
      Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (e.Button != MouseButtons.Left)
        return;
      int was = pressed;
      pressed = 0;
      Invalidate();
      if (was == 1 && detailsBounds.Contains(e.Location))
        DetailsClicked?.Invoke(this, EventArgs.Empty);
      else if (was == 2 && exportBounds.Contains(e.Location))
        ExportClicked?.Invoke(this, EventArgs.Empty);
      else if (was == 3 && chipBounds.Contains(e.Location))
        ChipClicked?.Invoke(this, EventArgs.Empty);
      else if (was == 4 && coolingBounds.Contains(e.Location))
        CoolingClicked?.Invoke(this, EventArgs.Empty);
      else if (was == 5 && powerBounds.Contains(e.Location))
        PowerClicked?.Invoke(this, EventArgs.Empty);
      else if (was == 6 && checkBounds.Contains(e.Location))
        CheckClicked?.Invoke(this, EventArgs.Empty);
      else if (was == 7 && gameBounds.Contains(e.Location))
        GameClicked?.Invoke(this, EventArgs.Empty);
    }
  }
}
