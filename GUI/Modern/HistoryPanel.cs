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
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.History;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The history page: one sensor over the last 10 minutes to 24 hours from
  /// its own samples, or 7 days to a year from the long history once it holds
  /// that much, optionally against another sensor of the same type; under the
  /// chart the sensor against the same load a week, a month and a year ago.
  /// Its second view is the timeline. Opened from a sensor in the list, an
  /// overview card's trend or the menu; Back or Esc returns to where it was
  /// opened.
  /// </summary>
  public sealed class HistoryPanel : UserControl {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding |
      TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    private static string Hint => Tr("Line: average  ·  Band: lowest to highest  ·  Esc goes back");

    private static readonly TimeSpan[] Ranges = {
      TimeSpan.FromMinutes(10), TimeSpan.FromHours(1), TimeSpan.FromHours(6), TimeSpan.FromHours(24),
      TimeSpan.FromDays(7), TimeSpan.FromDays(30), TimeSpan.FromDays(90), TimeSpan.FromDays(365)
    };

    private static string[]? rangeNames;
    private static string[] RangeNames => rangeNames ??= new[] { Tr("10 min"), Tr("1 h"), Tr("6 h"), Tr("24 h"), Tr("7 d"), Tr("30 d"), Tr("90 d"), Tr("1 y") };

    /// <summary>Ranges 0 to 3 come from the sensor's own samples; 4 and up from the long history.</summary>
    public const int FirstLongRange = 4;

    private readonly IComputer computer;
    private readonly object sync;
    private readonly UnitManager unitManager;
    private readonly SegmentedControl rangeSelector;
    private readonly ModernButton compareButton;
    private readonly ModernButton sensorButton;
    private readonly HistoryChart chart;
    private readonly AnimatedValue backHover;
    private readonly SegmentedControl viewSelector;
    private readonly HistoryComparePanel comparePanel;
    private readonly TimelineView timelineView;
    private int longRanges;
    private int wantedRange = 1;
    private bool showingTimeline;
    private int queryVersion;
    private bool queryRunning, queryPending;
    private DateTime lastQueryUtc, lastCompareUtc;
    private string? comparedSensor;

    private Theme theme = Theme.Current;
    private ISensor? sensor;
    private ISensor? compare;
    private bool available = true;
    private volatile bool hardwareChanged;
    private string backText = Tr("Overview");
    private Rectangle backBounds;
    private bool backPressed;
    private int fontDpi;
    private Font? buttonFont, titleFont, subtitleFont, hintFont;

    /// <param name="sync">The hardware lock, taken to copy history outside
    /// the refresh after a sensor update.</param>
    public HistoryPanel(IComputer computer, object sync, UnitManager unitManager) {
      this.computer = computer;
      this.sync = sync;
      this.unitManager = unitManager;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

      backHover = new AnimatedValue(this, 0.18f);
      backHover.Set(0);

      rangeSelector = new SegmentedControl {
        Items = RangeNames.Take(FirstLongRange).ToArray(),
        SelectedIndex = 1,
        AccessibleName = Tr("Time range")
      };
      viewSelector = new SegmentedControl {
        Items = new[] { Tr("Readings"), Tr("Timeline") },
        SelectedIndex = 0,
        AccessibleName = Tr("View")
      };
      comparePanel = new HistoryComparePanel { Visible = false };
      timelineView = new TimelineView { Visible = false };
      compareButton = new ModernButton { Text = Tr("Compare"), Kind = ButtonKind.Secondary };
      sensorButton = new ModernButton { Text = Tr("Change sensor"), Kind = ButtonKind.Secondary };
      chart = new HistoryChart { Range = Ranges[1] };

      rangeSelector.SelectedIndexChanged += delegate {
        if (rangeSelector.SelectedIndex < 0)
          return;
        wantedRange = rangeSelector.SelectedIndex;
        chart.Range = Ranges[rangeSelector.SelectedIndex];
        CopySamplesLocked();
        RangeIndexChanged?.Invoke(this, EventArgs.Empty);
      };
      viewSelector.SelectedIndexChanged += delegate {
        SetTimelineMode(viewSelector.SelectedIndex == 1);
      };
      comparePanel.RecordToggled += (sender, record) => {
        if (sensor != null && SetRecorded != null) {
          SetRecorded(sensor.Identifier.ToString(), record);
          lastCompareUtc = DateTime.MinValue;
          RequestCompare(true);
        }
      };
      compareButton.Click += delegate { ShowCompareMenu(); };
      sensorButton.Click += delegate { ShowSensorMenu(); };

      Controls.Add(chart);
      Controls.Add(comparePanel);
      Controls.Add(timelineView);
      Controls.Add(viewSelector);
      Controls.Add(rangeSelector);
      Controls.Add(compareButton);
      Controls.Add(sensorButton);

      computer.HardwareAdded += OnHardwareChanged;
      computer.HardwareRemoved += OnHardwareChanged;
      ApplyTheme();
    }

    public event EventHandler? BackClicked;

    /// <summary>Raised when the timeline view shows and wants fresh data (see <see cref="SetTimeline"/>).</summary>
    public event EventHandler? TimelineRequested;

    // ---- the long history, supplied by the window ---------------------------------------

    /// <summary>Reads a sensor's long history over a range; called off the UI thread. Null: no long history.</summary>
    public Func<string, DateTime, DateTime, HistorySeries?>? LongQuery { get; set; }

    /// <summary>A sensor against a week, a month and a year ago; called off the UI thread.</summary>
    public Func<string, IReadOnlyList<PastComparison>>? CompareQuery { get; set; }

    public Func<string, bool>? IsRecorded { get; set; }
    public Action<string, bool>? SetRecorded { get; set; }

    /// <summary>Whether temperatures show in °F.</summary>
    public Func<bool> Fahrenheit { get; set; } = () => false;

    /// <summary>
    /// How many of the long ranges (7 d, 30 d, 90 d, 1 y) to offer: one for
    /// each the long history holds data for. Call on the UI thread.
    /// </summary>
    public int LongRanges {
      get { return longRanges; }
      set {
        int count = Math.Max(0, Math.Min(Ranges.Length - FirstLongRange, value));
        if (count == longRanges)
          return;
        longRanges = count;
        int wanted = wantedRange;
        rangeSelector.Items = RangeNames.Take(FirstLongRange + count).ToArray();
        rangeSelector.SelectedIndex = Math.Min(wanted, FirstLongRange + count - 1);
        wantedRange = wanted;
        PerformLayout();
      }
    }

    /// <summary>The data of the timeline view.</summary>
    public void SetTimeline(IReadOnlyList<TimelineEvent>? events, IReadOnlyList<ProblemFinding>? findings,
      IReadOnlyList<TemperatureAnomaly>? anomalies) {
      timelineView.SetData(events, findings, anomalies, Fahrenheit(), DateTime.UtcNow);
    }

    /// <summary>Whether the timeline view is the one showing.</summary>
    public bool ShowingTimeline {
      get { return showingTimeline; }
    }

    /// <summary>Opens the timeline view (with a filter: 0 all, 2 problems).</summary>
    public void ShowTimeline(int filterIndex = 0) {
      timelineView.FilterIndex = filterIndex;
      viewSelector.SelectedIndex = 1;
      SetTimelineMode(true);
    }

    /// <summary>Back to the readings view.</summary>
    public void ShowReadings() {
      viewSelector.SelectedIndex = 0;
      SetTimelineMode(false);
    }

    private void SetTimelineMode(bool timeline) {
      bool changed = timeline != showingTimeline;
      showingTimeline = timeline;
      chart.Visible = !timeline;
      rangeSelector.Visible = !timeline;
      compareButton.Visible = !timeline;
      sensorButton.Visible = !timeline;
      comparePanel.Visible = !timeline && CompareQuery != null;
      timelineView.Visible = timeline;
      PerformLayout();
      Invalidate();
      if (timeline && changed)
        TimelineRequested?.Invoke(this, EventArgs.Empty);
      if (!timeline)
        RequestCompare(false);
    }

    private bool LongMode {
      get { return rangeSelector.SelectedIndex >= FirstLongRange; }
    }

    /// <summary>
    /// Reads the long range in the background and shows it when it arrives;
    /// a request while one runs is remembered and runs after it.
    /// </summary>
    private void RequestLong() {
      if (LongQuery == null || sensor == null || !LongMode)
        return;
      if (queryRunning) {
        queryPending = true;
        return;
      }
      if (!IsHandleCreated)
        return;
      Func<string, DateTime, DateTime, HistorySeries?> query = LongQuery;
      string id = sensor.Identifier.ToString();
      string? compareId = compare?.Identifier.ToString();
      bool acrossHardware = compare != null && compare.Hardware != sensor.Hardware;
      string name = SeriesName(sensor, acrossHardware);
      string compareName = compare != null ? SeriesName(compare, acrossHardware) : "";
      TimeSpan range = Ranges[rangeSelector.SelectedIndex];
      DateTime now = DateTime.UtcNow;
      DateTime from = now - range - TimeSpan.FromTicks(range.Ticks / 50);
      int version = ++queryVersion;
      queryRunning = true;
      queryPending = false;
      lastQueryUtc = now;
      Task.Run(() => {
        HistorySeries? a = null, b = null;
        try {
          a = query(id, from, now.AddMinutes(1));
          if (compareId != null)
            b = query(compareId, from, now.AddMinutes(1));
        } catch (Exception) {
          // Nothing to show is shown as no readings.
        }
        return (a, b);
      }).ContinueWith(task => {
        // Without a window to show it in (its handle is being recreated),
        // the query still counts as finished: otherwise the flag stayed set
        // and the long range never loaded again until a restart.
        if (IsDisposed || !IsHandleCreated) {
          queryRunning = false;
          queryPending = true;
          return;
        }
        try {
          BeginInvoke((Action)(() => {
            queryRunning = false;
            if (version == queryVersion && LongMode && sensor != null) {
              chart.SetLongSeries(0, task.Result.a, name, sensor.Value ?? float.NaN);
              if (compare != null)
                chart.SetLongSeries(1, task.Result.b, compareName, compare.Value ?? float.NaN);
              else
                chart.CopySamples(1, null, "");
            }
            if (queryPending)
              RequestLong();
          }));
        } catch (InvalidOperationException) {
          // The window closed meanwhile.
          queryRunning = false;
          queryPending = true;
        }
      }, System.Threading.Tasks.TaskScheduler.Default);
    }

    /// <summary>Reads the comparison with the past in the background (at most every ten minutes unless forced).</summary>
    private void RequestCompare(bool force) {
      if (CompareQuery == null || showingTimeline || !IsHandleCreated)
        return;
      string? id = sensor?.Identifier.ToString();
      bool recorded = id != null && IsRecorded != null && IsRecorded(id);
      if (!force && id == comparedSensor && DateTime.UtcNow - lastCompareUtc < TimeSpan.FromMinutes(10))
        return;
      comparedSensor = id;
      lastCompareUtc = DateTime.UtcNow;
      if (id == null) {
        comparePanel.Bind(null, false, false, Fahrenheit());
        LayoutCompare();
        return;
      }
      comparePanel.Bind(null, recorded, true, Fahrenheit());
      LayoutCompare();
      Func<string, IReadOnlyList<PastComparison>> query = CompareQuery;
      Task.Run(() => {
        try {
          return query(id);
        } catch (Exception) {
          return (IReadOnlyList<PastComparison>)Array.Empty<PastComparison>();
        }
      }).ContinueWith(task => {
        if (IsDisposed || !IsHandleCreated)
          return;
        try {
          BeginInvoke((Action)(() => {
            if (comparedSensor != id)
              return;
            comparePanel.Bind(task.Result, IsRecorded != null && IsRecorded(id), true, Fahrenheit());
            LayoutCompare();
          }));
        } catch (InvalidOperationException) {
        }
      }, System.Threading.Tasks.TaskScheduler.Default);
    }

    private void LayoutCompare() {
      PerformLayout();
      comparePanel.Invalidate();
    }
    public event EventHandler? RangeIndexChanged;
    public event EventHandler? SensorChanged;

    /// <summary>Label of the back button: the page the history was opened from.</summary>
    public string BackText {
      get { return backText; }
      set {
        backText = value ?? "";
        Invalidate();
      }
    }

    /// <summary>0: 10 minutes, 1: 1 hour, 2: 6 hours, 3: 24 hours, 4: 7 days, 5: 30 days, 6: 90 days, 7: a year.</summary>
    public int RangeIndex {
      get { return wantedRange; }
      set {
        int keep = Math.Max(0, Math.Min(Ranges.Length - 1, value));
        rangeSelector.SelectedIndex = Math.Min(keep, rangeSelector.Items.Length - 1);
        wantedRange = keep;
      }
    }

    public ISensor? Sensor {
      get { return sensor; }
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
      rangeSelector.Theme = theme;
      viewSelector.Theme = theme;
      comparePanel.Theme = theme;
      timelineView.Theme = theme;
      compareButton.Theme = theme;
      sensorButton.Theme = theme;
      chart.Theme = theme;
      Invalidate(true);
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void OnHardwareChanged(IHardware hardware) {
      // Raised on the sensor thread; sensors are looked up again on the next refresh.
      hardwareChanged = true;
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        computer.HardwareAdded -= OnHardwareChanged;
        computer.HardwareRemoved -= OnHardwareChanged;
        foreach (Font? font in new[] { buttonFont, titleFont, subtitleFont, hintFont })
          font?.Dispose();
      }
      base.Dispose(disposing);
    }

    // ---- data -----------------------------------------------------------------------

    /// <summary>Shows a sensor, or the empty state for null. Takes the hardware lock.</summary>
    public void ShowSensor(ISensor? value) {
      if (compare != null && (value == null || compare == value ||
        compare.SensorType != value.SensorType))
        compare = null;
      sensor = value;
      available = true;
      CopySamplesLocked();
      Invalidate();
      RequestCompare(true);
      SensorChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Copies the latest history into the chart. Call after each sensor update,
    /// in the refresh on the UI thread while the sensor thread waits.
    /// </summary>
    public void UpdateValues() {
      if (hardwareChanged)
        Resolve();
      if (showingTimeline)
        return;
      if (LongMode) {
        // The long range moves slowly: the "Now" reading every update, the rest every five minutes.
        if (sensor != null)
          chart.SetCurrent(0, sensor.Value ?? float.NaN);
        if (compare != null)
          chart.SetCurrent(1, compare.Value ?? float.NaN);
        if (DateTime.UtcNow - lastQueryUtc >= TimeSpan.FromMinutes(5))
          RequestLong();
      } else {
        CopySamples();
      }
      RequestCompare(false);
    }

    private void CopySamplesLocked() {
      lock (sync)
        CopySamples();
    }

    private void CopySamples() {
      if (sensor == null) {
        chart.CopySamples(0, null, "");
        chart.CopySamples(1, null, "");
        return;
      }
      chart.Unit = HistoryUnit.For(sensor.SensorType,
        unitManager.TemperatureUnit == TemperatureUnit.Fahrenheit);
      if (LongMode) {
        if (LongQuery == null) {
          chart.CopySamples(0, null, "");
          chart.CopySamples(1, null, "");
        } else {
          RequestLong();
        }
        return;
      }
      bool acrossHardware = compare != null && compare.Hardware != sensor.Hardware;
      chart.CopySamples(0, sensor, SeriesName(sensor, acrossHardware));
      chart.CopySamples(1, compare, compare != null ? SeriesName(compare, acrossHardware) : "");
    }

    private static string SeriesName(ISensor item, bool withHardware) {
      return withHardware ? item.Name + "  ·  " + item.Hardware.Name : item.Name;
    }

    /// <summary>
    /// Rescanning or switching hardware on and off replaces the sensor objects;
    /// follow the shown sensors to their replacements by identifier.
    /// </summary>
    private void Resolve() {
      hardwareChanged = false;
      string? sensorId = sensor?.Identifier.ToString();
      string? compareId = compare?.Identifier.ToString();
      ISensor? foundSensor = null, foundCompare = null;
      computer.Accept(new SensorVisitor(delegate(ISensor candidate) {
        string id = candidate.Identifier.ToString();
        if (id == sensorId)
          foundSensor = candidate;
        else if (id == compareId)
          foundCompare = candidate;
      }));
      if (foundSensor != null)
        sensor = foundSensor;
      if (foundCompare != null)
        compare = foundCompare;
      bool nowAvailable = sensor == null || foundSensor != null;
      if (nowAvailable != available) {
        available = nowAvailable;
        Invalidate();
      }
    }

    // ---- menus ------------------------------------------------------------------------

    private List<ISensor> AllSensors() {
      List<ISensor> result = new List<ISensor>();
      lock (sync) {
        foreach (IHardware hardware in computer.Hardware)
          Collect(hardware, result);
      }
      return result;
    }

    private static void Collect(IHardware hardware, List<ISensor> result) {
      result.AddRange(hardware.Sensors);
      foreach (IHardware sub in hardware.SubHardware)
        Collect(sub, result);
    }

    private static string TypeName(SensorType type, bool plural) {
      switch (type) {
        case SensorType.Voltage: return plural ? Tr("Voltages") : Tr("Voltage");
        case SensorType.Clock: return plural ? Tr("Clock speeds") : Tr("Clock speed");
        case SensorType.Temperature: return plural ? Tr("Temperatures") : Tr("Temperature");
        case SensorType.Load: return plural ? Tr("Loads") : Tr("Load");
        case SensorType.Fan: return plural ? Tr("Fan speeds") : Tr("Fan speed");
        case SensorType.Flow: return plural ? Tr("Flow rates") : Tr("Flow rate");
        case SensorType.Control: return plural ? Tr("Fan outputs") : Tr("Fan output");
        case SensorType.Level: return plural ? Tr("Levels") : Tr("Level");
        case SensorType.Factor: return plural ? Tr("Factors") : Tr("Factor");
        case SensorType.Power: return Tr("Power");
        case SensorType.Data: return Tr("Data");
        case SensorType.SmallData: return plural ? Tr("Memory") : Tr("Memory");
        case SensorType.Throughput: return Tr("Throughput");
        case SensorType.Limit: return plural ? Tr("Limits") : Tr("Limit");
        default: return SensorTypeInfo.Title(type, plural);
      }
    }

    private void ShowSensorMenu() {
      ContextMenuStrip menu = new ContextMenuStrip();
      foreach (IGrouping<IHardware, ISensor> hardware in AllSensors().GroupBy(s => s.Hardware)) {
        ToolStripMenuItem hardwareItem = new ToolStripMenuItem(hardware.Key.Name) {
          Checked = sensor != null && sensor.Hardware == hardware.Key
        };
        foreach (IGrouping<SensorType, ISensor> type in hardware.GroupBy(s => s.SensorType)
          .OrderBy(g => g.Key)) {
          ToolStripMenuItem typeItem = new ToolStripMenuItem(TypeName(type.Key, true)) {
            Checked = hardwareItem.Checked && sensor!.SensorType == type.Key
          };
          foreach (ISensor item in type.OrderBy(s => s.Index)) {
            ISensor target = item;
            typeItem.DropDownItems.Add(new ToolStripMenuItem(item.Name, null,
              delegate { ShowSensor(target); }) { Checked = item == sensor });
          }
          hardwareItem.DropDownItems.Add(typeItem);
        }
        menu.Items.Add(hardwareItem);
      }
      if (menu.Items.Count == 0)
        menu.Items.Add(new ToolStripMenuItem(Tr("No sensors found")) { Enabled = false });
      ShowMenu(menu, sensorButton);
    }

    private void ShowCompareMenu() {
      ContextMenuStrip menu = new ContextMenuStrip();
      menu.Items.Add(new ToolStripMenuItem(Tr("None"), null, delegate { SetCompare(null); }) {
        Checked = compare == null
      });
      if (sensor != null) {
        SensorType type = sensor.SensorType;
        foreach (IGrouping<IHardware, ISensor> hardware in AllSensors()
          .Where(s => s.SensorType == type && s != sensor).GroupBy(s => s.Hardware)) {
          menu.Items.Add(new ToolStripSeparator());
          menu.Items.Add(new ToolStripMenuItem(hardware.Key.Name) { Enabled = false });
          foreach (ISensor item in hardware.OrderBy(s => s.Index)) {
            ISensor target = item;
            menu.Items.Add(new ToolStripMenuItem(item.Name, null,
              delegate { SetCompare(target); }) { Checked = item == compare });
          }
        }
        if (menu.Items.Count == 1)
          menu.Items.Add(new ToolStripMenuItem(Tr("No other sensors of this type")) { Enabled = false });
      }
      ShowMenu(menu, compareButton);
    }

    private void ShowMenu(ContextMenuStrip menu, Control below) {
      menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
      menu.Show(below, new Point(0, below.Height + (int)S(4)));
    }

    private void SetCompare(ISensor? value) {
      compare = value;
      CopySamplesLocked();
    }

    // ---- layout and painting ----------------------------------------------------------

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && buttonFont != null)
        return;
      foreach (Font? font in new[] { buttonFont, titleFont, subtitleFont, hintFont })
        font?.Dispose();
      fontDpi = DeviceDpi;
      buttonFont = Theme.CreateFont(Theme.SemiboldFamily, 9.5f, FontStyle.Regular, DeviceDpi);
      titleFont = Theme.CreateFont(Theme.HeadingFamily, 17f, FontStyle.Regular, DeviceDpi);
      subtitleFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
      hintFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, DeviceDpi);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      fontDpi = 0;
      PerformLayout();
      Invalidate();
    }

    private float RowTop {
      get { return S(16); }
    }

    private float RowHeight {
      get { return S(34); }
    }

    private float TitleTop {
      get { return RowTop + RowHeight + S(14); }
    }

    /// <summary>The row of the range selector, under the title and subtitle.</summary>
    private int RangeTop {
      get { return (int)Math.Ceiling(TitleTop + titleFont!.Height + S(4) + subtitleFont!.Height + S(14)); }
    }

    protected override void OnLayout(LayoutEventArgs e) {
      base.OnLayout(e);
      EnsureFonts();
      int margin = (int)Math.Round(S(Theme.PageMargin));
      int top = (int)Math.Round(RowTop);
      int right = Width - margin;

      Size size = sensorButton.GetPreferredSize(Size.Empty);
      sensorButton.Bounds = new Rectangle(right - size.Width, top, size.Width, size.Height);
      right = sensorButton.Left - (int)Math.Round(S(8));
      size = compareButton.GetPreferredSize(Size.Empty);
      compareButton.Bounds = new Rectangle(right - size.Width, top, size.Width, size.Height);
      right = compareButton.Left - (int)Math.Round(S(16));
      // The view switch sits right of the back button (whose width is known once painted).
      size = viewSelector.GetPreferredSize(Size.Empty);
      int backRight = backBounds.Width > 0 ? backBounds.Right : margin + (int)S(110);
      viewSelector.Bounds = new Rectangle(backRight + (int)Math.Round(S(16)), top, size.Width, size.Height);

      int rangeTop = RangeTop;
      size = rangeSelector.GetPreferredSize(Size.Empty);
      rangeSelector.Bounds = new Rectangle(margin, rangeTop, size.Width, size.Height);

      int width = Math.Max(1, Width - 2 * margin);
      if (showingTimeline) {
        timelineView.Bounds = new Rectangle(margin, rangeTop, width, Math.Max(1, Height - rangeTop - margin));
        return;
      }
      int chartTop = rangeTop + size.Height + (int)Math.Round(S(12));
      int bottom = Height - margin;
      bool compareShown = CompareQuery != null;
      if (compareShown) {
        int h = comparePanel.MeasureHeight(width);
        // A short window keeps the chart; the comparison gives way.
        if (bottom - chartTop - h - (int)S(12) >= (int)S(220)) {
          comparePanel.Bounds = new Rectangle(margin, bottom - h, width, h);
          bottom -= h + (int)Math.Round(S(12));
        } else {
          compareShown = false;
        }
      }
      comparePanel.Visible = compareShown;
      chart.Bounds = new Rectangle(margin, chartTop, width, Math.Max(1, bottom - chartTop));
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      float margin = S(Theme.PageMargin);

      // Back button: chevron and the page it returns to, as above the sensor list.
      Size labelSize = TextRenderer.MeasureText(backText, buttonFont!, Size.Empty, Flags);
      float chevronWidth = S(8);
      float pillHeight = buttonFont!.Height + S(14);
      RectangleF back = new RectangleF(margin, RowTop + (RowHeight - pillHeight) / 2,
        S(14) + chevronWidth + S(8) + labelSize.Width + S(16), pillHeight);
      if (backPressed)
        back.Inflate(-S(1), -S(1));
      float h = backHover.Value;
      using (GraphicsPath path = Theme.RoundedRect(back, S(Theme.RadiusControl)))
      using (SolidBrush fill = new SolidBrush(ColorMath.Lerp(theme.Surface, theme.SurfaceSunken, h)))
      using (Pen border = new Pen(ColorMath.Lerp(theme.Border,
        Theme.Blend(theme.Border, theme.Text, 0.18f), h), Math.Max(1f, S(1)))) {
        g.FillPath(fill, path);
        g.DrawPath(border, path);
      }
      float cx = back.Left + S(14) + chevronWidth / 2 - S(2) * h;
      float cy = back.Top + back.Height / 2;
      using (Pen pen = new Pen(theme.Text, Math.Max(1.5f, S(1.75f)))) {
        pen.StartCap = LineCap.Round;
        pen.EndCap = LineCap.Round;
        pen.LineJoin = LineJoin.Round;
        g.DrawLines(pen, new[] {
          new PointF(cx + S(2.5f), cy - S(5)), new PointF(cx - S(2.5f), cy),
          new PointF(cx + S(2.5f), cy + S(5))
        });
      }
      TextRenderer.DrawText(g, backText, buttonFont,
        new Point((int)(back.Left + S(14) + chevronWidth + S(8)),
          (int)(back.Top + (back.Height - labelSize.Height) / 2)),
        theme.Text, Flags);
      Rectangle oldBack = backBounds;
      backBounds = Rectangle.Round(back);
      if (oldBack.Right != backBounds.Right && !backPressed && IsHandleCreated)
        BeginInvoke((Action)PerformLayout);

      // Sensor and hardware.
      int width = (int)Math.Max(1, Width - 2 * margin);
      float titleTop = TitleTop;
      TextRenderer.DrawText(g, showingTimeline ? Tr("Timeline") : sensor?.Name ?? Tr("Sensor history"), titleFont!,
        new Rectangle((int)margin, (int)titleTop, width, titleFont!.Height),
        theme.Text, Flags | TextFormatFlags.EndEllipsis);

      string subtitle = showingTimeline
        ? Tr("Hardware changes, tests, care and problems on one line, and what changed since.")
        : sensor == null
        ? (LongQuery != null ? Tr("Choose a sensor to see its readings over the last 24 hours, or longer.")
          : Tr("Choose a sensor to see its readings over the last 24 hours."))
        : sensor.Hardware.Name + "  ·  " + TypeName(sensor.SensorType, false) +
          (available ? "" : "  ·  " + Tr("No longer available"));
      float subtitleTop = titleTop + titleFont.Height + S(4);
      Size subtitleSize = TextRenderer.MeasureText(subtitle, subtitleFont!, Size.Empty, Flags);
      TextRenderer.DrawText(g, subtitle, subtitleFont!,
        new Rectangle((int)margin, (int)subtitleTop, width, subtitleFont!.Height),
        available || showingTimeline ? theme.TextSecondary : theme.Warm, Flags | TextFormatFlags.EndEllipsis);

      if (showingTimeline)
        return;
      string hint = LongMode ? HintLong : Hint;
      Size hintSize = TextRenderer.MeasureText(hint, hintFont!, Size.Empty, Flags);
      float hintX = Width - margin - hintSize.Width;
      Rectangle range = rangeSelector.Bounds;
      if (hintX > range.Right + S(24))
        TextRenderer.DrawText(g, hint, hintFont!,
          new Point((int)hintX, range.Top + (range.Height - hintSize.Height) / 2),
          theme.TextTertiary, Flags);
    }

    private static string HintLong => Tr("Line: average  ·  Band: lowest to highest  ·  From the long history");

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      bool over = backBounds.Contains(e.Location);
      backHover.Set(over ? 1 : 0);
      Cursor = over ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      backHover.Set(0);
      backPressed = false;
      Cursor = Cursors.Default;
      Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e) {
      base.OnMouseDown(e);
      if (e.Button == MouseButtons.Left && backBounds.Contains(e.Location)) {
        backPressed = true;
        Invalidate(backBounds);
      }
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (e.Button != MouseButtons.Left)
        return;
      bool click = backPressed && backBounds.Contains(e.Location);
      backPressed = false;
      Invalidate();
      if (click)
        BackClicked?.Invoke(this, EventArgs.Empty);
    }
  }
}
