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

  public enum FanTuningState {
    Idle,
    /// <summary>Queued behind another fan in the running detection.</summary>
    Waiting,
    Active
  }

  /// <summary>What the Fans page needs from the application.</summary>
  public interface IFanControlHost {

    /// <summary>A sentence about missing access, or null when all is well.</summary>
    string? AccessNote { get; }

    /// <summary>The fan control master switch. Off means no fan is ever driven.</summary>
    bool FanControlEnabled { get; set; }

    /// <summary>Fan control on this fan's hardware has not been checked on a real PC.</summary>
    bool IsExperimental(ISensor control);

    /// <summary>The user agreed to drive experimental fans (Settings, Fan control).</summary>
    bool ExperimentalAllowed { get; }

    FanMode GetMode(ISensor control);

    /// <summary>For example "CPU Package · 5 points".</summary>
    string? DescribeCurve(ISensor control);

    void SetAutomatic(ISensor control);

    /// <summary>Applies a fixed duty, raised to the fan's calibrated minimum.</summary>
    void SetFixed(ISensor control, float percent);

    /// <summary>Opens the curve dialog; returns once it closes. The page itself edits curves in place.</summary>
    void EditCurve(ISensor control);

    FanCurve? GetCurve(ISensor control);

    void SetCurve(ISensor control, FanCurve curve);

    /// <summary>A starting curve from calibration, or null without a temperature sensor.</summary>
    FanCurve? CreateDefaultCurve(ISensor control);

    IReadOnlyList<ISensor> GetTemperatureSensors();

    /// <summary>False for graphics card fans, which are only paired.</summary>
    bool CanCalibrate(ISensor control);

    FanPairing? GetPairing(ISensor control);

    FanCalibration? GetCalibration(ISensor control);

    /// <summary>The running or most recent detection, or null.</summary>
    FanTuningProgress? TuningProgress { get; }

    FanTuningState GetTuningState(ISensor control);

    /// <summary>What the most recent detection reported for this fan.</summary>
    FanTuningResult? GetTuningResult(ISensor control);

    /// <summary>False when detection is already running.</summary>
    bool StartTuning(IReadOnlyList<ISensor> controls);

    void CancelTuning();

    FanProfileKind? ActiveProfile { get; }

    void ApplyProfile(FanProfileKind profile);

    void SaveProfile(FanProfileKind profile);

    /// <summary>The fan curve tuner, or null where it is not offered.</summary>
    IFanCurveTunerHost? CurveTuner { get; }
  }

  /// <summary>
  /// One card per controllable fan: live speed, a clear choice between
  /// automatic control, a fixed speed and a temperature curve edited in place,
  /// and detection of the fan's speed sensor and minimum speed. Profiles in
  /// the header switch every fan at once.
  /// </summary>
  public sealed class FansPanel : UserControl {

    private const float MoveSeconds = 0.28f;

    private readonly IComputer computer;
    private readonly IFanControlHost host;
    private readonly PageHeader header;
    private readonly FansToolbar toolbar;
    private readonly Panel scroller;
    private readonly List<FanCard> cards = new List<FanCard>();
    private readonly Dictionary<string, ISensor> sensors =
      new Dictionary<string, ISensor>(StringComparer.Ordinal);
    private readonly Dictionary<FanCard, (Rectangle From, Rectangle To, double Start)> moves =
      new Dictionary<FanCard, (Rectangle, Rectangle, double)>();
    private string signature = "";
    private Theme theme = Theme.Current;

    public FansPanel(IComputer computer, IFanControlHost host) {
      this.computer = computer;
      this.host = host;
      SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

      header = new PageHeader {
        Dock = DockStyle.Top,
        Title = Tr("Fans"),
        Subtitle = Tr("Choose how each fan is driven. Fans always return to automatic control when OHM Bench exits.")
      };
      toolbar = new FansToolbar { Dock = DockStyle.Top, Visible = false };
      toolbar.ProfileSelected += OnProfileSelected;
      toolbar.SaveRequested += OnSaveProfile;
      toolbar.DetectAllClicked += OnDetectAll;
      toolbar.SwitchChanged += OnFanControlSwitched;
      scroller = new BufferedScrollPanel { Dock = DockStyle.Fill, AutoScroll = true };
      scroller.Resize += delegate { LayoutCards(false); };
      Controls.Add(scroller);
      Controls.Add(toolbar);
      Controls.Add(header);
      ApplyTheme();
    }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        ApplyTheme();
      }
    }

    private void ApplyTheme() {
      BackColor = theme.Background;
      scroller.BackColor = theme.Background;
      header.Theme = theme;
      toolbar.Theme = theme;
      foreach (FanCard card in cards)
        card.Theme = theme;
      Invalidate(true);
    }

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    /// <summary>Call after each sensor update, on the UI thread.</summary>
    public void UpdateValues() {
      List<ISensor> controls = new List<ISensor>();
      sensors.Clear();
      computer.Accept(new SensorVisitor(sensor => {
        sensors[sensor.Identifier.ToString()] = sensor;
        if (sensor.SensorType == SensorType.Control && sensor.Control != null)
          controls.Add(sensor);
      }));

      string current = string.Join("|", controls.Select(c => c.Identifier.ToString()));
      if (current != signature) {
        signature = current;
        Rebuild(controls);
      }

      bool enabled = host.FanControlEnabled;
      bool waiting = !host.ExperimentalAllowed && cards.Any(c => host.IsExperimental(c.ControlSensor));
      header.Note = !enabled
        ? Tr("Fan control is off. Every fan follows the motherboard and graphics driver; nothing is changed.")
        : host.AccessNote ?? (waiting
          ? Tr("Fans marked experimental stay automatic until you allow experimental fan control in Settings.")
          : null);
      header.Invalidate();
      FanTuningProgress? progress = host.TuningProgress;
      toolbar.Sync(host.ActiveProfile, progress?.IsRunning == true, cards.Count > 0, enabled);
      foreach (FanCard card in cards)
        card.RefreshValues(progress);
    }

    private ISensor? Resolve(string identifier) {
      return sensors.TryGetValue(identifier, out ISensor? sensor) ? sensor : null;
    }

    private void Rebuild(List<ISensor> controls) {
      scroller.SuspendLayout();
      moves.Clear();
      foreach (FanCard card in cards) {
        scroller.Controls.Remove(card);
        card.Dispose();
      }
      cards.Clear();
      foreach (ISensor control in controls) {
        FanCard card = new FanCard(control, host, Resolve) { Theme = theme };
        card.HeightChanged += delegate { LayoutCards(true); };
        card.DetectRequested += delegate { StartTuning(new[] { card.ControlSensor }); };
        card.TuneRequested += delegate { OpenTuner(card.ControlSensor); };
        cards.Add(card);
        scroller.Controls.Add(card);
      }
      scroller.ResumeLayout(false);
      header.EmptyMessage = cards.Count == 0
        ? Tr("No controllable fans were found. Graphics card fans need administrator rights; motherboard fans also need PawnIO.")
        : null;
      LayoutCards(false);
    }

    // ---- actions --------------------------------------------------------------------

    private bool Ask(string text, string caption, string confirm) {
      return ModernMessage.Confirm(FindForm(), caption, text, confirm);
    }

    private void StartTuning(IReadOnlyList<ISensor> controls) {
      // Detection drives each fan; not those waiting for the user's consent.
      controls = controls.Where(c => host.ExperimentalAllowed || !host.IsExperimental(c)).ToList();
      if (controls.Count == 0 || host.TuningProgress?.IsRunning == true)
        return;
      bool calibrates = controls.Any(host.CanCalibrate);
      bool single = controls.Count == 1;
      string text = calibrates
        ? (single
          ? TrF("The speed of {0} will change for one to two minutes, to find its speed sensor and the " +
            "slowest speed it keeps turning at. A motherboard fan may stop for a few seconds.", controls[0].Name)
          : Tr("The speed of each fan in turn will change for one to two minutes per fan, to find its speed " +
            "sensor and the slowest speed it keeps turning at. A motherboard fan may stop for a few seconds."))
        : (single
          ? TrF("The speed of {0} will change for about 15 seconds, to find its speed sensor.", controls[0].Name)
          : Tr("The speed of each fan in turn will change for about 15 seconds per fan, to find its speed sensor."));
      text += "\n\n" + Tr("Afterwards each fan returns to its previous setting. If a processor or " +
        "graphics temperature passes 80 °C, or anything unexpected happens, the fan goes " +
        "back to automatic control at once. You can cancel at any time.") +
        "\n\n" + Tr("For accurate results, close demanding programs first.");
      if (!Ask(text, Tr("Detect and calibrate fans"), Tr("Start")))
        return;
      if (!host.StartTuning(controls))
        ModernMessage.Show(FindForm(), Tr("Detect and calibrate fans"), Tr("Fan detection is already running."));
      UpdateValues();
    }

    /// <summary>Opens the curve tuner for one fan; it starts nothing until the user presses Start.</summary>
    private void OpenTuner(ISensor control) {
      IFanCurveTunerHost? tuner = host.CurveTuner;
      if (tuner == null)
        return;
      using (FanTunerDialog dialog = new FanTunerDialog(theme, control, tuner))
        dialog.ShowDialog(FindForm());
      UpdateValues();
    }

    private void OnDetectAll(object? sender, EventArgs e) {
      if (host.TuningProgress?.IsRunning == true) {
        host.CancelTuning();
        UpdateValues();
        return;
      }
      StartTuning(cards.Select(c => c.ControlSensor).ToList());
    }

    private void OnProfileSelected(object? sender, FanProfileKind profile) {
      if (host.TuningProgress?.IsRunning == true &&
        !Ask(Tr("Switching profiles stops fan detection. The fan being tested returns to automatic " +
          "control first."), Tr("Fan profile"), Tr("Switch profile"))) {
        UpdateValues();
        return;
      }
      host.ApplyProfile(profile);
      toolbar.Status = null;
      UpdateValues();
    }

    private void OnFanControlSwitched(object? sender, bool enabled) {
      if (!enabled && host.TuningProgress?.IsRunning == true &&
        !Ask(Tr("Turning fan control off stops fan detection. The fan being tested returns to " +
          "automatic control first."), Tr("Fan control"), Tr("Turn off"))) {
        UpdateValues();
        return;
      }
      host.FanControlEnabled = enabled;
      toolbar.Status = null;
      UpdateValues();
    }

    private void OnSaveProfile(object? sender, FanProfileKind profile) {
      host.SaveProfile(profile);
      toolbar.Status = TrF("Saved as {0}.", FanProfileStore.DisplayName(profile));
      UpdateValues();
    }

    // ---- layout ---------------------------------------------------------------------

    /// <summary>
    /// Two columns at most. A card that grows or shrinks - for example when
    /// the curve editor opens - pushes the cards below it smoothly.
    /// </summary>
    private void LayoutCards(bool animate) {
      if (!animate)
        moves.Clear();
      int margin = S(Theme.PageMargin), gap = S(16), minimum = S(380);
      int available = Math.Max(minimum, scroller.ClientSize.Width - 2 * margin);
      int columns = Math.Max(1, Math.Min(2, (available + gap) / (minimum + gap)));
      int width = (available - (columns - 1) * gap) / columns;
      Point scroll = scroller.AutoScrollPosition;
      int[] heights = new int[columns];
      scroller.SuspendLayout();
      for (int i = 0; i < cards.Count; i++) {
        FanCard card = cards[i];
        int column = i % columns;
        int height = card.PreferredHeight;
        Rectangle bounds = new Rectangle(margin + column * (width + gap) + scroll.X,
          S(4) + heights[column] + scroll.Y, width, height);
        bool glide = animate && Animator.Enabled && Animator.IsOnScreen(card) &&
          card.Width == bounds.Width;
        if (glide && card.Bounds != bounds)
          MoveTo(card, bounds);
        else if (!moves.ContainsKey(card) && card.Bounds != bounds)
          card.Bounds = bounds;
        heights[column] += height + gap;
      }
      scroller.AutoScrollMargin = new Size(0, margin);
      scroller.ResumeLayout(true);
    }

    private void MoveTo(FanCard card, Rectangle target) {
      if (moves.TryGetValue(card, out var existing) && existing.To == target)
        return;
      bool idle = moves.Count == 0;
      moves[card] = (card.Bounds, target, Animator.Now);
      if (idle)
        Animator.Run(MoveFrame);
    }

    private bool MoveFrame() {
      if (IsDisposed) {
        moves.Clear();
        return false;
      }
      foreach (KeyValuePair<FanCard, (Rectangle From, Rectangle To, double Start)> entry in moves.ToList()) {
        var move = entry.Value;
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
  }

  /// <summary>Profile choice, saving and detection of every fan, under the page title.</summary>
  internal sealed class FansToolbar : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding |
      TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    private readonly ToggleSwitch enabledSwitch;
    private readonly SegmentedControl profiles;
    private readonly ModernButton save;
    private readonly ModernButton detectAll;
    private Theme theme = Theme.Current;
    private bool syncing;
    private string? status;
    private int profileLabelX;
    private int fontDpi;
    private Font? labelFont;

    public FansToolbar() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      enabledSwitch = new ToggleSwitch { AccessibleName = Tr("Fan control") };
      enabledSwitch.CheckedChanged += delegate {
        if (!syncing)
          SwitchChanged?.Invoke(this, enabledSwitch.Checked);
      };
      profiles = new SegmentedControl {
        Items = FanProfileStore.All.Select(FanProfileStore.DisplayName).ToArray(),
        AccessibleName = Tr("Fan profile")
      };
      save = new ModernButton { Text = Tr("Save current settings as…"), Kind = ButtonKind.Subtle };
      detectAll = new ModernButton { Text = Tr("Detect and calibrate all"), Kind = ButtonKind.Secondary };

      profiles.SelectedIndexChanged += delegate {
        if (!syncing && profiles.SelectedIndex >= 0)
          ProfileSelected?.Invoke(this, FanProfileStore.All[profiles.SelectedIndex]);
      };
      save.Click += delegate { ShowSaveMenu(); };
      detectAll.Click += delegate { DetectAllClicked?.Invoke(this, EventArgs.Empty); };

      Controls.Add(enabledSwitch);
      Controls.Add(profiles);
      Controls.Add(save);
      Controls.Add(detectAll);
    }

    public event EventHandler<FanProfileKind>? ProfileSelected;
    public event EventHandler<FanProfileKind>? SaveRequested;
    public event EventHandler? DetectAllClicked;
    public event EventHandler<bool>? SwitchChanged;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        foreach (ModernControl child in new ModernControl[] { enabledSwitch, profiles, save, detectAll }) {
          child.Theme = value;
          child.SurfaceColor = theme.Background;
        }
        Invalidate(true);
      }
    }

    public string? Status {
      get { return status; }
      set {
        status = value;
        Invalidate();
      }
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    public void Sync(FanProfileKind? active, bool detecting, bool anyFans, bool enabled) {
      syncing = true;
      try {
        enabledSwitch.Checked = enabled;
        profiles.SelectedIndex = active.HasValue && enabled ? (int)active.Value : -1;
        profiles.Enabled = enabled;
        detectAll.Enabled = enabled;
      } finally {
        syncing = false;
      }
      string text = detecting ? Tr("Cancel detection") : Tr("Detect and calibrate all");
      if (detectAll.Text != text) {
        detectAll.Text = text;
        PerformLayout();
      }
      save.Enabled = !detecting && enabled;
      if (Visible != anyFans) {
        Visible = anyFans;
        // The height follows the layout, which does not run while hidden.
        PerformLayout();
      }
    }

    private void ShowSaveMenu() {
      ContextMenuStrip menu = new ContextMenuStrip();
      foreach (FanProfileKind kind in FanProfileStore.All) {
        FanProfileKind profile = kind;
        menu.Items.Add(new ToolStripMenuItem(FanProfileStore.DisplayName(kind), null,
          delegate { SaveRequested?.Invoke(this, profile); }));
      }
      menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
      menu.Show(save, new Point(0, save.Height));
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && labelFont != null)
        return;
      labelFont?.Dispose();
      fontDpi = DeviceDpi;
      labelFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
    }

    private int LabelWidth {
      get {
        EnsureFonts();
        return TextRenderer.MeasureText(Tr("Profile"), labelFont!, Size.Empty, Flags).Width;
      }
    }

    private int SwitchLabelWidth {
      get {
        EnsureFonts();
        return TextRenderer.MeasureText(Tr("Fan control"), labelFont!, Size.Empty, Flags).Width;
      }
    }

    // Items flow left to right and wrap on narrow windows; detection sits at
    // the right end of whichever row it lands on.
    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      int margin = (int)S(Theme.PageMargin), gap = (int)S(10), rowGap = (int)S(10);
      int right = Math.Max(margin + (int)S(200), Width - margin);
      Size profileSize = profiles.GetPreferredSize(Size.Empty);
      Size saveSize = save.GetPreferredSize(Size.Empty);
      Size detectSize = detectAll.GetPreferredSize(Size.Empty);
      int rowHeight = Math.Max(profileSize.Height, saveSize.Height);

      Size switchSize = enabledSwitch.GetPreferredSize(Size.Empty);
      int x = margin + SwitchLabelWidth + gap, y = 0;
      enabledSwitch.Bounds = new Rectangle(new Point(x, y + (rowHeight - switchSize.Height) / 2),
        switchSize);
      x = enabledSwitch.Right + gap * 3;
      if (x + LabelWidth + gap + profileSize.Width > right) {
        x = margin;
        y += rowHeight + rowGap;
      }
      profileLabelX = x;
      x += LabelWidth + gap;
      profiles.Bounds = new Rectangle(new Point(x, y), profileSize);
      x = profiles.Right + gap;
      if (x + saveSize.Width > right) {
        x = margin;
        y += rowHeight + rowGap;
      }
      save.Bounds = new Rectangle(new Point(x, y + (rowHeight - saveSize.Height) / 2), saveSize);
      x = save.Right + gap * 2;
      if (x + detectSize.Width > right) {
        y += rowHeight + rowGap;
      }
      detectAll.Bounds = new Rectangle(new Point(right - detectSize.Width,
        y + (rowHeight - detectSize.Height) / 2), detectSize);

      int height = y + rowHeight + (int)S(16);
      if (Height != height)
        Height = height;
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      int margin = (int)S(Theme.PageMargin);
      TextRenderer.DrawText(g, Tr("Fan control"), labelFont!,
        new Rectangle(margin, enabledSwitch.Top - (int)S(10), SwitchLabelWidth,
          enabledSwitch.Height + (int)S(20)), theme.Text,
        Flags | TextFormatFlags.VerticalCenter);
      TextRenderer.DrawText(g, Tr("Profile"), labelFont!,
        new Rectangle(profileLabelX, profiles.Top, LabelWidth, profiles.Height),
        profiles.Enabled ? theme.TextSecondary : theme.TextTertiary,
        Flags | TextFormatFlags.VerticalCenter);
      if (!string.IsNullOrEmpty(status)) {
        int left = save.Right + (int)S(8);
        int limit = detectAll.Top == save.Top ? detectAll.Left - (int)S(12) : Width - margin;
        if (limit - left > S(60))
          TextRenderer.DrawText(g, status, labelFont!,
            new Rectangle(left, save.Top, limit - left, save.Height), theme.Good,
            Flags | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
      }
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        labelFont?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>A card for one fan output.</summary>
  internal sealed class FanCard : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding |
      TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    private readonly ISensor control;
    private readonly IFanControlHost host;
    private readonly Func<string, ISensor?> resolve;
    private readonly SegmentedControl mode;
    private readonly ModernSlider slider;
    private readonly FanCurveEditor editor;
    private readonly ModernButton detect;
    private readonly ModernButton tune;
    private Theme theme = Theme.Current;
    private bool syncing;
    private int fontDpi;
    private Font? titleFont, subtitleFont, bigFont, labelFont, valueFont, strongFont;
    private FanMode shownMode = FanMode.Automatic;
    private int lastHeight;
    private string? loadedCurve;
    private FanCurve? rememberedCurve;
    private string? notice;
    private FanTuningProgress? progress;
    private FanTuningState tuningState;

    public FanCard(ISensor control, IFanControlHost host, Func<string, ISensor?> resolve) {
      this.control = control;
      this.host = host;
      this.resolve = resolve;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

      mode = new SegmentedControl { Items = new[] { Tr("Automatic"), Tr("Fixed speed"), Tr("Curve") } };
      slider = new ModernSlider { AccessibleName = Tr("Fixed speed") };
      editor = new FanCurveEditor { Visible = false, TemperatureSensors = host.GetTemperatureSensors, ResolveSensor = resolve };
      detect = new ModernButton { Kind = ButtonKind.Subtle };
      tune = new ModernButton { Kind = ButtonKind.Subtle, Text = Tr("Find quietest curve"),
        AccessibleDescription = Tr("Opens the fan curve tuner. Nothing changes until you start it.") };

      IControl hardwareControl = control.Control;
      slider.Minimum = hardwareControl.MinSoftwareValue;
      slider.Maximum = hardwareControl.MaxSoftwareValue;
      slider.Value = hardwareControl.SoftwareValue > 0
        ? hardwareControl.SoftwareValue
        : Math.Max(hardwareControl.MinSoftwareValue, control.Value ?? 50);
      editor.MinimumDuty = hardwareControl.MinSoftwareValue;
      editor.MaximumDuty = hardwareControl.MaxSoftwareValue;

      mode.SelectedIndexChanged += OnModeChanged;
      slider.ValueChanged += delegate { Invalidate(); };
      slider.ValueCommitted += delegate {
        host.SetFixed(control, slider.Value);
        Sync();
      };
      editor.CurveCommitted += delegate {
        FanCurve? curve = editor.BuildCurve();
        if (curve == null)
          return;
        rememberedCurve = curve;
        loadedCurve = curve.Serialize();
        host.SetCurve(control, curve);
      };
      detect.Click += delegate {
        if (tuningState == FanTuningState.Active)
          host.CancelTuning();
        else
          DetectRequested?.Invoke(this, EventArgs.Empty);
      };
      tune.Click += delegate { TuneRequested?.Invoke(this, EventArgs.Empty); };

      Controls.Add(mode);
      Controls.Add(slider);
      Controls.Add(editor);
      Controls.Add(detect);
      Controls.Add(tune);
      AccessibleName = control.Name;
      Sync();
      lastHeight = PreferredHeight;
    }

    public event EventHandler? HeightChanged;

    public event EventHandler? DetectRequested;

    public event EventHandler? TuneRequested;

    public ISensor ControlSensor {
      get { return control; }
    }

    /// <summary>Unverified hardware without the user's consent: the card only shows the fan.</summary>
    private bool WaitsForConsent {
      get { return host.IsExperimental(control) && !host.ExperimentalAllowed; }
    }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        editor.BackColor = theme.Surface;
        editor.Theme = theme;
        foreach (ModernControl child in new ModernControl[] { mode, slider, detect, tune }) {
          child.Theme = theme;
          child.SurfaceColor = theme.Surface;
        }
        Invalidate(true);
      }
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private float Pad {
      get { return S(20); }
    }

    private int RowY {
      get { return (int)Math.Round(Pad + S(62)) + mode.GetPreferredSize(Size.Empty).Height + (int)S(16); }
    }

    private int RowHeight {
      get { return shownMode == FanMode.Curve ? editor.PreferredHeight : (int)S(28); }
    }

    private int InfoY {
      get { return RowY + RowHeight + (int)S(20); }
    }

    private int InfoHeight {
      get { return (int)S(40); }
    }

    public int PreferredHeight {
      get { return InfoY + InfoHeight + (int)Math.Round(Pad); }
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      DisposeFonts();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, DeviceDpi);
      subtitleFont = Theme.CaptionFont(DeviceDpi, 7.5f);
      bigFont = Theme.CreateFont(Theme.DisplayFamily, 20f, FontStyle.Regular, DeviceDpi);
      labelFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, DeviceDpi);
      valueFont = Theme.FigureFont(DeviceDpi, 11f);
      strongFont = Theme.CaptionFont(DeviceDpi, 7.5f);
    }

    private void DisposeFonts() {
      foreach (Font? font in new[] { titleFont, subtitleFont, bigFont, labelFont, valueFont, strongFont })
        font?.Dispose();
    }

    private void OnModeChanged(object? sender, EventArgs e) {
      if (syncing)
        return;
      notice = null;
      switch ((FanMode)mode.SelectedIndex) {
        case FanMode.Automatic:
          host.SetAutomatic(control);
          break;
        case FanMode.Fixed:
          host.SetFixed(control, slider.Value);
          break;
        case FanMode.Curve:
          FanCurve? curve = host.GetCurve(control) ?? rememberedCurve ?? host.CreateDefaultCurve(control);
          if (curve == null)
            notice = Tr("No temperature sensor is available for a curve.");
          else
            host.SetCurve(control, curve);
          break;
      }
      Sync();
    }

    /// <summary>Brings the card in line with what is actually in effect.</summary>
    private void Sync() {
      FanMode current = host.GetMode(control);
      bool detecting = progress?.IsRunning == true;
      tuningState = host.GetTuningState(control);
      IControl hardwareControl = control.Control;
      FanCalibration? calibration = host.GetCalibration(control);
      bool calibrates = host.CanCalibrate(control);

      syncing = true;
      try {
        mode.SelectedIndex = (int)current;
        // Detection reads every fan; changes elsewhere would disturb it.
        bool allowed = host.FanControlEnabled && !WaitsForConsent;
        mode.Enabled = !detecting && allowed;
        slider.Enabled = !detecting && allowed;
        editor.Enabled = !detecting && allowed;
        slider.Visible = current == FanMode.Fixed;
        editor.Visible = current == FanMode.Curve;

        // A fixed speed below what starts the fan would leave it standing.
        float floor = calibration != null
          ? Math.Min(hardwareControl.MaxSoftwareValue,
              Math.Max(hardwareControl.MinSoftwareValue, calibration.StartDuty))
          : hardwareControl.MinSoftwareValue;
        if (!slider.Capture && slider.Minimum != floor)
          slider.Minimum = floor;
        editor.RunningMinimum = calibrates ? calibration?.MinRunningDuty : null;

        if (current == FanMode.Curve) {
          FanCurve? curve = host.GetCurve(control);
          if (curve != null) {
            rememberedCurve = curve;
            string text = curve.Serialize();
            if (text != loadedCurve && !editor.IsEditing) {
              loadedCurve = text;
              ISensor? source = resolve(curve.SourceSensorIdentifier);
              editor.Load(curve, source != null ? FanCurveEditor.SensorName(source) : null);
            }
          }
        }

        string label = tuningState == FanTuningState.Active ? Tr("Cancel")
          : calibrates ? Tr("Detect and calibrate") : Tr("Detect speed sensor");
        if (detect.Text != label) {
          detect.Text = label;
          detect.Kind = tuningState == FanTuningState.Active ? ButtonKind.Secondary : ButtonKind.Subtle;
          PerformLayout();
        }
        detect.Enabled = tuningState == FanTuningState.Active || (!detecting && allowed);
        tune.Visible = host.CurveTuner != null;
        tune.Enabled = !detecting && allowed;
      } finally {
        syncing = false;
      }

      if (current != shownMode) {
        shownMode = current;
        PerformLayout();
      }
      int height = PreferredHeight;
      if (height != lastHeight) {
        lastHeight = height;
        HeightChanged?.Invoke(this, EventArgs.Empty);
      }
      Invalidate();
    }

    public void RefreshValues(FanTuningProgress? latest) {
      progress = latest;
      if (!slider.Capture && !editor.IsEditing)
        Sync();
      else
        Invalidate();

      if (shownMode == FanMode.Curve && rememberedCurve != null) {
        editor.RefreshLive(control.Value);
      }
    }

    private ISensor? GuessSpeedSensor() {
      ISensor? byName = null, byIndex = null;
      foreach (ISensor sensor in control.Hardware.Sensors) {
        if (sensor.SensorType != SensorType.Fan)
          continue;
        if (string.Equals(sensor.Name, control.Name, StringComparison.OrdinalIgnoreCase))
          byName = sensor;
        else if (sensor.Index == control.Index)
          byIndex = sensor;
      }
      return byName ?? byIndex;
    }

    /// <summary>The detected sensor when there is one; otherwise a guess by name, then index.</summary>
    private ISensor? FindSpeedSensor() {
      string? paired = host.GetPairing(control)?.SpeedSensorIdentifier;
      return (paired != null ? resolve(paired) : null) ?? GuessSpeedSensor();
    }

    private string PairingText() {
      FanPairing? pairing = host.GetPairing(control);
      if (pairing == null) {
        ISensor? guess = GuessSpeedSensor();
        return guess != null
          ? TrF("Speed sensor: {0} (guessed, not detected yet)", guess.Name)
          : Tr("Speed sensor: not detected yet");
      }
      if (pairing.SpeedSensorIdentifier == null)
        return Tr("No speed sensor responded to this fan");
      ISensor? sensor = resolve(pairing.SpeedSensorIdentifier);
      string certainty = pairing.Confidence == FanPairingConfidence.High ? Tr("detected")
        : pairing.Confidence == FanPairingConfidence.Medium ? Tr("detected, fairly sure") : Tr("uncertain");
      return TrF("Speed sensor: {0} ({1})", sensor?.Name ?? Tr("not reporting now"), certainty);
    }

    private (string Text, bool Warning) CalibrationText() {
      FanTuningResult? result = host.GetTuningResult(control);
      if (result != null && result.Outcome != FanTuningOutcome.Completed)
        return (result.Message, true);
      if (!host.CanCalibrate(control))
        return (Tr("The graphics driver sets this fan's minimum speed"), false);
      FanCalibration? calibration = host.GetCalibration(control);
      if (calibration == null)
        return (Tr("Minimum speed not calibrated yet"), false);
      if (!calibration.Stops)
        return (TrF(
          "Keeps turning at every speed, down to {0:0} %", calibration.MinRunningDuty), false);
      return (TrF(
        "Keeps turning down to {0:0} %, starts at {1:0} %",
        calibration.MinRunningDuty, calibration.StartDuty), false);
    }

    protected override void OnLayout(LayoutEventArgs e) {
      base.OnLayout(e);
      float pad = Pad;
      Size modeSize = mode.GetPreferredSize(Size.Empty);
      mode.Bounds = new Rectangle((int)pad, (int)Math.Round(pad + S(62)), modeSize.Width, modeSize.Height);
      int rowY = RowY;
      slider.Bounds = new Rectangle((int)(pad - S(10)), rowY,
        (int)(Width - 2 * pad - S(64)), (int)S(28));
      editor.Bounds = new Rectangle((int)pad, rowY, (int)(Width - 2 * pad), editor.PreferredHeight);
      Size detectSize = detect.GetPreferredSize(Size.Empty);
      detect.Bounds = new Rectangle((int)(Width - pad - detectSize.Width),
        InfoY + (InfoHeight - detectSize.Height) / 2, detectSize.Width, detectSize.Height);
      Size tuneSize = tune.GetPreferredSize(Size.Empty);
      tune.Bounds = new Rectangle(detect.Left - (int)S(8) - tuneSize.Width,
        InfoY + (InfoHeight - tuneSize.Height) / 2, tuneSize.Width, tuneSize.Height);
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

      float pad = Pad;
      // The hardware code box of the overview modules.
      float iconSize = S(30);
      RectangleF badge = new RectangleF(pad, pad + S(3), iconSize, S(18));
      using (GraphicsPath path = Theme.RoundedRect(badge, S(Theme.RadiusSmall)))
        g.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, S(1))), path);
      TextRenderer.DrawText(g, Tr("FAN"), strongFont!, Rectangle.Round(badge), theme.TextSecondary,
        Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

      float textX = pad + iconSize + S(10);
      float rightWidth = S(150);
      int textWidth = (int)(Width - textX - pad - rightWidth);
      TextRenderer.DrawText(g, control.Name, titleFont!,
        new Rectangle((int)textX, (int)pad, textWidth, titleFont!.Height),
        theme.Text, Flags | TextFormatFlags.EndEllipsis);
      string hardwareName = host.IsExperimental(control)
        ? control.Hardware.Name + " · " + Tr("Experimental") : control.Hardware.Name;
      TextRenderer.DrawText(g, Theme.Caption(hardwareName), subtitleFont!,
        new Rectangle((int)textX, (int)pad + titleFont.Height, textWidth, subtitleFont!.Height),
        theme.TextTertiary, Flags | TextFormatFlags.EndEllipsis);

      // Live readings, right-aligned.
      ISensor? speed = FindSpeedSensor();
      string rpm = speed?.Value != null
        ? speed.Value.Value.ToString("N0", CultureInfo.CurrentCulture) + " RPM" : "–";
      string output = control.Value.HasValue
        ? TrF("Output {0} %", control.Value.Value.ToString("0", CultureInfo.CurrentCulture))
        : Tr("Output managed by hardware");
      Rectangle right = new Rectangle((int)(Width - pad - rightWidth), (int)(pad - S(4)),
        (int)rightWidth, bigFont!.Height);
      TextRenderer.DrawText(g, rpm, bigFont, right, theme.Text,
        Flags | TextFormatFlags.Right);
      TextRenderer.DrawText(g, output, labelFont!,
        new Rectangle(right.X - (int)S(40), right.Bottom, right.Width + (int)S(40), labelFont!.Height),
        theme.TextSecondary, Flags | TextFormatFlags.Right);

      // The row below the mode selector explains or adjusts the choice.
      int rowY = RowY;
      Rectangle rowText = new Rectangle((int)pad, rowY + (int)S(6), (int)(Width - 2 * pad), labelFont.Height);
      if (notice != null) {
        TextRenderer.DrawText(g, notice, labelFont, rowText, theme.Warm, Flags | TextFormatFlags.EndEllipsis);
      } else if (WaitsForConsent && shownMode != FanMode.Fixed) {
        TextRenderer.DrawText(g, Tr("Not checked on this hardware yet. Allow experimental fan control in Settings to change it."),
          labelFont, rowText, theme.Warm, Flags | TextFormatFlags.EndEllipsis);
      } else if (shownMode == FanMode.Automatic) {
        TextRenderer.DrawText(g, control.Hardware.HardwareType == HardwareType.GpuNvidia ||
          control.Hardware.HardwareType == HardwareType.GpuAti
            ? Tr("The graphics driver controls this fan.")
            : Tr("The motherboard controls this fan using its own settings."),
          labelFont, rowText, theme.TextSecondary, Flags | TextFormatFlags.EndEllipsis);
      } else if (shownMode == FanMode.Fixed) {
        TextRenderer.DrawText(g, slider.Value.ToString("0", CultureInfo.CurrentCulture) + " %",
          valueFont!, new Rectangle((int)(Width - pad - S(56)), rowY + (int)S(5), (int)S(56), valueFont!.Height),
          theme.Text, Flags | TextFormatFlags.Right);
      }

      PaintDetection(g);
    }

    private void PaintDetection(Graphics g) {
      float pad = Pad;
      int infoY = InfoY;
      using (Pen divider = new Pen(theme.Border, Math.Max(1f, S(1))))
        g.DrawLine(divider, pad, infoY - S(10), Width - pad, infoY - S(10));

      int width = Math.Max(0, (tune.Visible ? tune.Left : detect.Left) - (int)pad - (int)S(12));
      Rectangle first = new Rectangle((int)pad, infoY + (int)S(2), width, strongFont!.Height);
      Rectangle second = new Rectangle((int)pad, first.Bottom + (int)S(3), width, labelFont!.Height);

      FanTuningProgress? current = progress;
      if (tuningState == FanTuningState.Active && current != null && current.IsRunning) {
        TextRenderer.DrawText(g, current.Description, strongFont, first, theme.Text,
          Flags | TextFormatFlags.EndEllipsis);
        List<string> details = new List<string>();
        if (current.Duty.HasValue)
          details.Add(TrF("Duty {0} %", current.Duty.Value.ToString("0", CultureInfo.CurrentCulture)));
        if (current.Rpm.HasValue)
          details.Add(current.Rpm.Value.ToString("N0", CultureInfo.CurrentCulture) + " RPM");
        if (current.FanCount > 1)
          details.Add(TrF("Fan {0} of {1}",
            current.FanIndex + 1, current.FanCount));
        TextRenderer.DrawText(g, string.Join("  ·  ", details), labelFont, second,
          theme.TextSecondary, Flags | TextFormatFlags.EndEllipsis);

        RectangleF track = new RectangleF(pad, infoY + InfoHeight - S(2), width, S(3));
        using (GraphicsPath path = Theme.RoundedRect(track, track.Height / 2))
        using (SolidBrush brush = new SolidBrush(theme.SurfaceSunken))
          g.FillPath(brush, path);
        RectangleF filled = new RectangleF(track.X, track.Y,
          Math.Max(track.Height, track.Width * current.Fraction), track.Height);
        using (GraphicsPath path = Theme.RoundedRect(filled, track.Height / 2))
        using (SolidBrush brush = new SolidBrush(theme.Accent))
          g.FillPath(brush, path);
        return;
      }

      if (tuningState == FanTuningState.Waiting) {
        TextRenderer.DrawText(g, Tr("Waiting for its turn"), strongFont, first, theme.Text,
          Flags | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, Tr("Another fan is being detected"), labelFont, second,
          theme.TextSecondary, Flags | TextFormatFlags.EndEllipsis);
        return;
      }

      TextRenderer.DrawText(g, PairingText(), strongFont, first, theme.Text,
        Flags | TextFormatFlags.EndEllipsis);
      (string text, bool warning) = CalibrationText();
      TextRenderer.DrawText(g, text, labelFont, second,
        warning ? Theme.Blend(theme.Warm, theme.Text, theme.IsDark ? 0.2f : 0.25f) : theme.TextSecondary,
        Flags | TextFormatFlags.EndEllipsis);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        DisposeFonts();
      base.Dispose(disposing);
    }
  }

  /// <summary>Title, explanation and an optional note at the top of a page.</summary>
  public sealed class PageHeader : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? titleFont, subtitleFont, noteFont;

    public PageHeader() {
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    private string? title, subtitle, note, emptyMessage;

    public string Title {
      get { return title ?? ""; }
      set { Update(ref title, value); }
    }

    public string Subtitle {
      get { return subtitle ?? ""; }
      set { Update(ref subtitle, value); }
    }

    public string? Note {
      get { return note; }
      set { Update(ref note, value); }
    }

    public string? EmptyMessage {
      get { return emptyMessage; }
      set { Update(ref emptyMessage, value); }
    }

    private void Update(ref string? field, string? value) {
      if (field == value)
        return;
      field = value;
      UpdateHeight();
      Invalidate();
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

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      foreach (Font? font in new[] { titleFont, subtitleFont, noteFont })
        font?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.HeadingFamily, 17f, FontStyle.Regular, DeviceDpi);
      subtitleFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
      noteFont = Theme.CaptionFont(DeviceDpi, 8f);
    }

    // The height follows the text, so it is kept current whenever the text or
    // the width changes rather than being corrected during painting.
    private void UpdateHeight() {
      int height = MeasureHeight();
      if (Height != height)
        Height = height;
    }

    protected override void OnSizeChanged(EventArgs e) {
      base.OnSizeChanged(e);
      UpdateHeight();
    }

    private int MeasureHeight() {
      EnsureFonts();
      int width = Math.Max(100, Width - (int)S(48));
      float y = S(22) + titleFont!.Height + S(6);
      y += TextRenderer.MeasureText(Subtitle, subtitleFont!, new Size(width, int.MaxValue),
        Flags | TextFormatFlags.WordBreak).Height;
      if (!string.IsNullOrEmpty(Note))
        y += S(12) + noteFont!.Height + S(10);
      if (!string.IsNullOrEmpty(EmptyMessage))
        y += S(24) + TextRenderer.MeasureText(EmptyMessage, subtitleFont!,
          new Size(width, int.MaxValue), Flags | TextFormatFlags.WordBreak).Height;
      return (int)Math.Ceiling(y + S(14));
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;

      int margin = (int)S(Theme.PageMargin);
      int width = Math.Max(100, Width - 2 * margin);
      float y = S(22);
      TextRenderer.DrawText(g, Title, titleFont!, new Point(margin, (int)y), theme.Text,
        Flags | TextFormatFlags.SingleLine);
      y += titleFont!.Height + S(6);
      Size subtitle = TextRenderer.MeasureText(Subtitle, subtitleFont!, new Size(width, int.MaxValue),
        Flags | TextFormatFlags.WordBreak);
      TextRenderer.DrawText(g, Subtitle, subtitleFont!, new Rectangle(margin, (int)y, width, subtitle.Height),
        theme.TextSecondary, Flags | TextFormatFlags.WordBreak);
      y += subtitle.Height;

      if (!string.IsNullOrEmpty(Note)) {
        y += S(12);
        // The same status lamp as the overview header: hairline box, square indicator.
        string note = Theme.Caption(Note!);
        Size text = TextRenderer.MeasureText(note, noteFont!, Size.Empty, Flags | TextFormatFlags.SingleLine);
        RectangleF chip = new RectangleF(margin, y, S(23) + text.Width + S(10), noteFont!.Height + S(10));
        chip.Width = Math.Min(chip.Width, width);
        using (GraphicsPath path = Theme.RoundedRect(chip, S(Theme.RadiusSmall))) {
          g.FillPath(PaintCache.Brush(Theme.Blend(theme.Background, theme.Warm, theme.IsDark ? 0.10f : 0.07f)), path);
          g.DrawPath(PaintCache.Pen(Theme.Blend(theme.Background, theme.Warm, 0.55f), Math.Max(1f, S(1))), path);
        }
        float dot = S(6);
        g.FillRectangle(PaintCache.Brush(theme.Warm), chip.Left + S(9), chip.Top + (chip.Height - dot) / 2, dot, dot);
        TextRenderer.DrawText(g, note, noteFont!,
          new Rectangle((int)(chip.Left + S(22)), (int)(chip.Top + S(5)), (int)(chip.Width - S(26)), noteFont!.Height),
          Theme.Blend(theme.Warm, theme.Text, theme.IsDark ? 0.35f : 0.25f),
          Flags | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        y += chip.Height;
      }

      if (!string.IsNullOrEmpty(EmptyMessage)) {
        y += S(24);
        TextRenderer.DrawText(g, EmptyMessage, subtitleFont!,
          new Rectangle(margin, (int)y, width, (int)S(200)), theme.TextSecondary,
          Flags | TextFormatFlags.WordBreak);
      }
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        foreach (Font? font in new[] { titleFont, subtitleFont, noteFont })
          font?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>A double-buffered scrolling panel with scrollbars in the window's colour mode.</summary>
  internal sealed class BufferedScrollPanel : Panel {
    public BufferedScrollPanel() {
      DoubleBuffered = true;
      SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
      Theme.Current.ApplyScrollbars(this);
    }
  }
}
