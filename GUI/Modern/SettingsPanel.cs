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

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>One entry of the settings rail: a titled group of sections.</summary>
  public sealed class SettingsCategory {

    internal SettingsCategory(string id, string title, string description, SettingsGlyph glyph,
      Action<SettingsPanel>? build, int index) {
      Id = id;
      // The settings API translates its own texts (docs/translation.md).
      Title = Tr(title);
      Description = Tr(description);
      Glyph = glyph;
      Build = build;
      Index = index;
    }

    public string Id { get; }
    public string Title { get; }
    public string Description { get; }
    public SettingsGlyph Glyph { get; }

    /// <summary>More words the category is found by in the search (in English and the language in use).</summary>
    public string? Keywords {
      get { return keywords; }
      set { keywords = SettingsPanel.Bilingual(value); }
    }
    private string? keywords;

    /// <summary>
    /// Resets this category's settings to their defaults; null when the
    /// category has nothing to reset. <see cref="ResetSummary"/> says what.
    /// </summary>
    public Action? Reset { get; set; }

    /// <summary>What Reset changes, in a sentence for the confirmation.</summary>
    public string? ResetSummary {
      get { return resetSummary; }
      set { resetSummary = value == null ? null : Tr(value); }
    }
    private string? resetSummary;

    internal Action<SettingsPanel>? Build { get; }
    internal bool Built { get; set; }
    internal int Index { get; }

    /// <summary>Rows matching the current search, or -1 when not searching.</summary>
    internal int MatchCount { get; set; } = -1;
  }

  /// <summary>
  /// The settings: a rail of categories on the left (with a search box over
  /// it) and the chosen category's sections on the right. Below about 880
  /// pixels the rail folds into a category button beside the search box.
  /// Rows are declared by the application with getters and setters, so the
  /// page always shows and changes the real underlying options.
  ///
  /// Dialogs use the same panel without categories: then it is one
  /// scrolling page of sections, as before.
  /// </summary>
  public sealed class SettingsPanel : UserControl {

    private readonly PageHeader header;
    private readonly Panel scroller;
    private readonly List<SettingsSection> sections = new List<SettingsSection>();
    private readonly List<SettingsCategory> categories = new List<SettingsCategory>();
    private Theme theme = Theme.Current;

    // Created with the first category.
    private SettingsRail? rail;
    private SettingsSearchBox? search;
    private SettingsCategoryPicker? picker;
    private SettingsCategoryHeader? categoryHeader;
    private SettingsNotice? restartNotice;

    private SettingsCategory? building;
    private SettingsCategory? selected;
    private string[] terms = Array.Empty<string>();
    private bool compact;
    private Timer? flashTimer;
    private SettingsSection? flashing;
    private Timer? prepareTimer;
    private int preparedSections;

    public SettingsPanel() {
      SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
      header = new PageHeader {
        Dock = DockStyle.Top,
        Title = Tr("Settings"),
        Subtitle = Tr("Changes apply immediately unless noted.")
      };
      scroller = new BufferedScrollPanel { Dock = DockStyle.Fill, AutoScroll = true, TabIndex = 3 };
      scroller.Resize += delegate { LayoutSections(); };
      Controls.Add(scroller);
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
      if (rail != null) {
        rail.Theme = theme;
        search!.Theme = theme;
        picker!.Theme = theme;
        categoryHeader!.Theme = theme;
        restartNotice!.Theme = theme;
      }
      foreach (SettingsSection section in sections)
        section.Theme = theme;
    }

    private int S(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    /// <summary>Hides the page title, for dialogs that have their own.</summary>
    public bool ShowHeader {
      get { return header.Visible; }
      set { header.Visible = value; }
    }

    private bool HasCategories {
      get { return categories.Count > 0; }
    }

    // ---- categories -----------------------------------------------------------------

    public IReadOnlyList<SettingsCategory> Categories {
      get { return categories; }
    }

    /// <summary>The category on show; null while searching or without categories.</summary>
    public SettingsCategory? SelectedCategory {
      get { return IsSearching ? null : selected; }
    }

    public event EventHandler? SelectedCategoryChanged;

    /// <summary>"Restart now" on the restart notice.</summary>
    public event EventHandler? RestartRequested;

    /// <summary>
    /// Adds a category to the rail. Its sections are built by
    /// <paramref name="build"/> the first time the category is shown or
    /// searched, which keeps the cost of the page off the start of the
    /// application.
    /// </summary>
    public SettingsCategory AddCategory(string id, string title, string description, SettingsGlyph glyph,
      Action<SettingsPanel>? build) {
      if (FindCategory(id) != null)
        throw new ArgumentException("A category with this id exists.", nameof(id));
      if (rail == null)
        CreateChrome();
      SettingsCategory category = new SettingsCategory(id, title, description, glyph, build, categories.Count);
      categories.Add(category);
      rail!.Invalidate();
      if (categories.Count == 1)
        PerformLayout(); // Now with the rail.
      if (selected == null)
        Select(category, false);
      return category;
    }

    public SettingsCategory? FindCategory(string id) {
      foreach (SettingsCategory category in categories)
        if (string.Equals(category.Id, id, StringComparison.OrdinalIgnoreCase))
          return category;
      return null;
    }

    private void CreateChrome() {
      header.Visible = false;
      scroller.Dock = DockStyle.None;
      search = new SettingsSearchBox { Theme = theme, TabIndex = 0 };
      search.SearchChanged += delegate { ApplySearch(); };
      search.NavigateOut += delegate(object? sender, Keys key) {
        if (key == Keys.Down && !compact && !IsSearching)
          rail?.Focus();
        else
          FocusContent();
      };
      picker = new SettingsCategoryPicker(this) { Theme = theme, TabIndex = 1, Visible = false };
      rail = new SettingsRail(this) { Theme = theme, TabIndex = 2 };
      rail.Picked += delegate(object? sender, SettingsCategory category) {
        Select(category, true);
      };
      rail.EnterPressed += delegate { FocusContent(); };
      categoryHeader = new SettingsCategoryHeader { Theme = theme };
      categoryHeader.ResetClicked += delegate { ConfirmReset(); };
      restartNotice = new SettingsNotice { Theme = theme, Visible = false };
      restartNotice.ActionClicked += delegate { RestartRequested?.Invoke(this, EventArgs.Empty); };
      scroller.Controls.Add(categoryHeader);
      scroller.Controls.Add(restartNotice);
      Controls.Add(search);
      Controls.Add(picker);
      Controls.Add(rail);
    }

    /// <summary>Shows a category and its first section.</summary>
    public void Select(SettingsCategory category) {
      Select(category, true);
    }

    private void Select(SettingsCategory category, bool scrollToTop) {
      bool changed = selected != category || IsSearching;
      selected = category;
      if (IsSearching)
        search!.Text = ""; // Raises SearchChanged, which shows the category.
      EnsureBuilt(category);
      if (changed || !scrollToTop) {
        UpdateVisibility();
        if (scrollToTop)
          scroller.AutoScrollPosition = Point.Empty;
        RefreshValues();
        rail?.Invalidate();
        picker?.Invalidate();
        rail?.NotifySelection(category.Index);
        if (changed)
          SelectedCategoryChanged?.Invoke(this, EventArgs.Empty);
      }
    }

    /// <summary>
    /// Opens a category, and with <paramref name="sectionTitle"/> scrolls to
    /// that section and marks it for a moment. False when the category does
    /// not exist (the page is then left as it was).
    /// </summary>
    public bool ShowCategory(string id, string? sectionTitle = null) {
      SettingsCategory? category = FindCategory(id);
      if (category == null)
        return false;
      Select(category, true);
      if (sectionTitle != null) {
        SettingsSection? section = FindSection(category, sectionTitle);
        if (section != null) {
          ScrollTo(section);
          Flash(section);
        }
      }
      return true;
    }

    private SettingsSection? FindSection(SettingsCategory category, string title) {
      // Callers name the section in English; the section holds its translated title.
      string translated = Tr(title);
      foreach (SettingsSection section in sections)
        if (section.Category == category && (string.Equals(section.Title, title, StringComparison.OrdinalIgnoreCase) ||
          string.Equals(section.Title, translated, StringComparison.OrdinalIgnoreCase)))
          return section;
      return null;
    }

    private void EnsureBuilt(SettingsCategory category) {
      if (category.Built)
        return;
      category.Built = true;
      if (category.Build == null)
        return;
      SettingsCategory? previous = building;
      building = category;
      SuspendLayout();
      try {
        category.Build(this);
      } finally {
        building = previous;
        ResumeLayout(false);
      }
    }

    /// <summary>Builds every category; the search needs all rows.</summary>
    public void EnsureAllBuilt() {
      foreach (SettingsCategory category in categories)
        EnsureBuilt(category);
    }

    /// <summary>
    /// Disposes the rows of every built category except the one shown and
    /// those <paramref name="keep"/> names, so they are built again when next
    /// opened. For when the window has been hidden a while; does nothing
    /// during a search. Returns how many categories were released.
    /// </summary>
    internal int ReleaseCategories(Func<SettingsCategory, bool> keep) {
      if (IsSearching)
        return 0;
      int released = 0;
      scroller.SuspendLayout();
      foreach (SettingsCategory category in categories) {
        if (!category.Built || category == selected || keep(category))
          continue;
        for (int i = sections.Count - 1; i >= 0; i--) {
          SettingsSection section = sections[i];
          if (section.Category != category)
            continue;
          sections.RemoveAt(i);
          scroller.Controls.Remove(section);
          section.Dispose();
        }
        category.Built = false;
        released++;
      }
      scroller.ResumeLayout(false);
      if (released > 0)
        LayoutSections();
      preparedSections = 0;
      return released;
    }

    // ---- preparing the search ------------------------------------------------------

    // The search shows rows of every category. Building them all and creating
    // their windows on the first letter froze the page for about three
    // seconds, so while the page is open they are prepared a little at a
    // time: a category, or one section's windows, per tick.

    protected override void OnVisibleChanged(EventArgs e) {
      base.OnVisibleChanged(e);
      if (Visible && HasCategories) {
        if (prepareTimer == null) {
          prepareTimer = new Timer { Interval = 60 };
          prepareTimer.Tick += delegate { PrepareStep(); };
        }
        prepareTimer.Start();
      } else {
        prepareTimer?.Stop();
      }
    }

    private void PrepareStep() {
      if (IsDisposed || !Visible) {
        prepareTimer?.Stop();
        return;
      }
      foreach (SettingsCategory category in categories) {
        if (!category.Built) {
          EnsureBuilt(category);
          return;
        }
      }
      if (preparedSections < sections.Count) {
        SettingsSection section = sections[preparedSections++];
        CreateHandles(section);
        // Measuring creates the fonts and text layouts the search would.
        section.MeasureHeight(Math.Max(S(300), Math.Min(S(820), scroller.ClientSize.Width - S(Theme.PageMargin) * 2)));
        return;
      }
      prepareTimer?.Stop();
    }

    private static void CreateHandles(Control control) {
      if (control.IsDisposed)
        return;
      if (!control.IsHandleCreated)
        _ = control.Handle;
      foreach (Control child in control.Controls)
        CreateHandles(child);
    }

    private void ConfirmReset() {
      SettingsCategory? category = SelectedCategory;
      if (category?.Reset == null)
        return;
      if (!ModernMessage.Confirm(FindForm(), TrF("Reset {0} to defaults?", category.Title),
        (category.ResetSummary ?? Tr("The settings in this category go back to how they were when OHM Bench was new.")) +
        " " + Tr("Settings in other categories and everything learned stay as they are."), Tr("Reset")))
        return;
      category.Reset();
      RefreshValues();
    }

    // ---- restart notice ---------------------------------------------------------------

    /// <summary>Shows a "restart to apply" bar above the sections, or hides it with null.</summary>
    public void SetRestartNotice(string? text) {
      if (restartNotice == null)
        return;
      bool visible = text != null;
      if (visible)
        restartNotice.Text = text;
      if (restartNotice.Visible != visible || visible) {
        restartNotice.Visible = visible;
        LayoutSections();
      }
    }

    // ---- search ---------------------------------------------------------------------

    public bool IsSearching {
      get { return terms.Length > 0; }
    }

    /// <summary>The text in the search box.</summary>
    public string SearchText {
      get { return search?.Text ?? ""; }
      set {
        if (search != null)
          search.Text = value;
      }
    }

    /// <summary>Ctrl+F: puts the cursor in the search box.</summary>
    public void FocusSearch() {
      search?.FocusText();
    }

    private void ApplySearch() {
      string[] newTerms = SettingsSearch.Terms(search?.Text);
      // One letter matches nearly every row, and showing them all builds
      // hundreds of controls at once: the first such search froze the page
      // for seconds. The search starts with the second letter.
      if (string.Concat(newTerms).Length < 2)
        newTerms = Array.Empty<string>();
      bool was = IsSearching;
      terms = newTerms;
      if (IsSearching)
        EnsureAllBuilt();
      UpdateVisibility();
      if (IsSearching || was)
        scroller.AutoScrollPosition = Point.Empty;
      RefreshValues();
      rail?.Invalidate();
      picker?.Invalidate();
    }

    private void UpdateVisibility() {
      if (!HasCategories)
        return;
      scroller.SuspendLayout();
      int total = 0;
      // Rows, sections and category names that hold the words come first; a
      // category's extra keywords ("ntfy" on Alerts) only count when nothing does,
      // or every alert rule would match.
      bool withCategoryWords = false;
      if (IsSearching) {
        foreach (SettingsSection section in sections)
          total += section.ApplySearch(terms, section.Category, false);
        withCategoryWords = total == 0;
        total = 0;
      }
      foreach (SettingsCategory category in categories)
        category.MatchCount = IsSearching ? 0 : -1;
      foreach (SettingsSection section in sections) {
        bool visible;
        if (IsSearching) {
          SettingsCategory? category = section.Category;
          int matches = withCategoryWords ? section.ApplySearch(terms, category, true) : section.ShownRows;
          if (category != null)
            category.MatchCount += matches;
          total += matches;
          visible = matches > 0;
        } else {
          section.ClearSearch();
          visible = section.Category == selected;
        }
        if (section.Visible != visible)
          section.Visible = visible;
      }
      if (IsSearching) {
        string query = (search?.Text ?? "").Trim();
        categoryHeader!.Set(total == 0 ? Tr("No results") : Tr("Search results"),
          total == 0
            ? TrF("Nothing matches “{0}”. Try a shorter word, or one such as fan, tray, price or backup.", query)
            : string.Format(CultureInfo.CurrentCulture, TrNFormat(total,
              "{0} setting matches “{1}”. Each one works right here; its category is named above it.",
              "{0} settings match “{1}”. Each one works right here; its category is named above it."), total, query),
          false);
      } else if (selected != null) {
        categoryHeader!.Set(selected.Title, selected.Description, selected.Reset != null);
      }
      scroller.ResumeLayout(false);
      LayoutSections();
    }

    // ---- sections ---------------------------------------------------------------------

    /// <summary>
    /// Search words in English and, when another language is in use, in that
    /// language too, so "fahrenheit" finds the unit in any language.
    /// </summary>
    internal static string? Bilingual(string? english) {
      if (english == null)
        return null;
      string translated = Tr(english);
      return ReferenceEquals(translated, english) || translated == english ? english : english + " " + translated;
    }

    public SettingsSection AddSection(string title, string? description = null) {
      SettingsSection section = new SettingsSection(Tr(title), description == null ? null : Tr(description)) { Theme = theme };
      section.Category = building ?? (HasCategories ? categories[categories.Count - 1] : null);
      section.HeightChanged += delegate { SectionHeightChanged(); };
      section.EyebrowClicked += delegate {
        if (section.Category != null)
          ShowCategory(section.Category.Id, section.Title);
      };
      if (HasCategories)
        section.Visible = !IsSearching && section.Category == selected;
      sections.Add(section);
      scroller.Controls.Add(section);
      LayoutSections();
      return section;
    }

    /// <summary>Scrolls so that a section's title sits at the top, for links such as "Add price".</summary>
    public void ScrollTo(SettingsSection section) {
      LayoutSections();
      int top = section.Top - scroller.AutoScrollPosition.Y - S(8);
      scroller.AutoScrollPosition = new Point(0, Math.Max(0, top));
    }

    private void Flash(SettingsSection section) {
      if (flashing != null)
        flashing.Highlighted = false;
      flashing = section;
      section.Highlighted = true;
      flashTimer ??= new Timer { Interval = 1600 };
      flashTimer.Stop();
      flashTimer.Tick += OnFlashEnd;
      flashTimer.Start();
    }

    private void OnFlashEnd(object? sender, EventArgs e) {
      flashTimer!.Stop();
      flashTimer.Tick -= OnFlashEnd;
      if (flashing != null)
        flashing.Highlighted = false;
      flashing = null;
    }

    /// <summary>Re-reads the rows on show (all of them on a page without categories).</summary>
    public void RefreshValues() {
      // A section whose height changes asks for the page's layout; once for
      // all of them at the end, not once per section (a search showing forty
      // sections laid the page out forty times, half a second per letter).
      refreshing = true;
      try {
        foreach (SettingsSection section in sections)
          if (!HasCategories || section.Visible)
            section.RefreshValues();
      } finally {
        refreshing = false;
      }
      if (layoutWanted) {
        layoutWanted = false;
        LayoutSections();
      }
    }

    private bool refreshing, layoutWanted;

    private void SectionHeightChanged() {
      if (refreshing)
        layoutWanted = true;
      else
        LayoutSections();
    }

    private void FocusContent() {
      scroller.SelectNextControl(null, true, true, true, true);
    }

    // ---- layout -----------------------------------------------------------------------

    /// <summary>True when the rail is folded into the category button.</summary>
    public bool IsCompact {
      get { return compact; }
    }

    protected override void OnLayout(LayoutEventArgs e) {
      base.OnLayout(e);
      if (!HasCategories || rail == null)
        return;
      int margin = S(Theme.PageMargin);
      bool narrow = Width < S(880);
      if (narrow != compact) {
        compact = narrow;
        rail.Visible = !compact;
        picker!.Visible = compact;
      }
      int fieldHeight = S(34);
      if (!compact) {
        int railWidth = S(216);
        search!.Bounds = new Rectangle(margin, S(20), railWidth, fieldHeight);
        int railTop = search.Bottom + S(12);
        rail.Bounds = new Rectangle(margin, railTop, railWidth, Math.Max(0, Height - railTop - S(12)));
        int left = margin + railWidth + S(20);
        scroller.Bounds = new Rectangle(left, 0, Math.Max(0, Width - left), Height);
      } else {
        int pickerWidth = Math.Min(S(240), Math.Max(S(150), (Width - 2 * margin) / 2));
        picker!.Bounds = new Rectangle(margin, S(14), pickerWidth, fieldHeight);
        int searchLeft = picker.Right + S(8);
        search!.Bounds = new Rectangle(searchLeft, S(14), Math.Max(S(80), Width - margin - searchLeft), fieldHeight);
        int top = picker.Bottom + S(6);
        scroller.Bounds = new Rectangle(0, top, Width, Math.Max(0, Height - top));
      }
      LayoutSections();
    }

    private void LayoutSections() {
      int margin = S(Theme.PageMargin), gap = S(16);
      int x = margin;
      int available = scroller.ClientSize.Width - 2 * margin;
      if (HasCategories && !compact) {
        // The scroller starts right of the rail.
        x = S(4);
        available = scroller.ClientSize.Width - x - margin;
      }
      int width = Math.Min(S(820), Math.Max(S(300), available));
      Point scroll = scroller.AutoScrollPosition;
      int y = S(4);
      scroller.SuspendLayout();
      if (HasCategories && categoryHeader != null) {
        y = compact ? S(10) : S(18);
        int headerHeight = categoryHeader.MeasureHeight(width);
        Rectangle headerBounds = new Rectangle(x + scroll.X, y + scroll.Y, width, headerHeight);
        if (categoryHeader.Bounds != headerBounds)
          categoryHeader.Bounds = headerBounds;
        y += headerHeight + S(16);
        if (restartNotice!.Visible) {
          int noticeHeight = restartNotice.MeasureHeight(width);
          Rectangle noticeBounds = new Rectangle(x + scroll.X, y + scroll.Y, width, noticeHeight);
          if (restartNotice.Bounds != noticeBounds)
            restartNotice.Bounds = noticeBounds;
          y += noticeHeight + gap;
        }
      }
      foreach (SettingsSection section in OrderedSections()) {
        if (HasCategories && !section.Visible)
          continue;
        int height = section.MeasureHeight(width);
        Rectangle bounds = new Rectangle(x + scroll.X, y + scroll.Y, width, height);
        if (section.Bounds != bounds)
          section.Bounds = bounds;
        y += height + gap;
      }
      scroller.AutoScrollMargin = new Size(0, margin);
      scroller.ResumeLayout(true);
    }

    /// <summary>Sections in rail order (they are built in the order categories are first shown).</summary>
    private IEnumerable<SettingsSection> OrderedSections() {
      if (!HasCategories)
        return sections;
      List<SettingsSection> ordered = new List<SettingsSection>(sections);
      // A stable sort: by category, then the order the sections were added.
      Dictionary<SettingsSection, int> order = new Dictionary<SettingsSection, int>();
      for (int i = 0; i < sections.Count; i++)
        order[sections[i]] = i;
      ordered.Sort((a, b) => {
        int ca = a.Category?.Index ?? int.MaxValue, cb = b.Category?.Index ?? int.MaxValue;
        return ca != cb ? ca.CompareTo(cb) : order[a].CompareTo(order[b]);
      });
      return ordered;
    }

    // ---- keys -------------------------------------------------------------------------

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
      // Escape first clears a search, before the window takes it as "back
      // to the overview".
      if (keyData == Keys.Escape && search != null && search.Text.Length > 0 && ContainsFocus) {
        search.Text = "";
        search.FocusText();
        return true;
      }
      return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        flashTimer?.Dispose();
        prepareTimer?.Dispose();
      }
      base.Dispose(disposing);
    }
  }

  /// <summary>A titled card holding setting rows.</summary>
  public sealed class SettingsSection : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private readonly string title;
    private readonly string? description;
    private readonly List<SettingRow> rows = new List<SettingRow>();
    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? titleFont, descriptionFont, eyebrowFont;
    private int lastHeight;
    private string? eyebrow;
    private bool highlighted;

    internal SettingsSection(string title, string? description) {
      TabStop = false;
      this.title = title;
      this.description = description;
      AccessibleName = title;
      AccessibleRole = AccessibleRole.Grouping;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    internal event EventHandler? HeightChanged;

    /// <summary>The category name above the title in search results was clicked.</summary>
    internal event EventHandler? EyebrowClicked;

    public string Title {
      get { return title; }
    }

    /// <summary>The category the section belongs to, or null on a page without categories.</summary>
    public SettingsCategory? Category { get; internal set; }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        foreach (SettingRow row in rows)
          row.Theme = theme;
        Invalidate(true);
      }
    }

    /// <summary>Marks the section for a moment after a link opened it.</summary>
    internal bool Highlighted {
      get { return highlighted; }
      set {
        if (highlighted == value)
          return;
        highlighted = value;
        Invalidate();
      }
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      titleFont?.Dispose();
      descriptionFont?.Dispose();
      eyebrowFont?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 11f, FontStyle.Regular, DeviceDpi);
      descriptionFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, DeviceDpi);
      eyebrowFont = Theme.CaptionFont(DeviceDpi, 7.5f);
    }

    // ---- rows -------------------------------------------------------------------

    public void AddToggle(string title, string? description, Func<bool> get, Action<bool> set,
      Func<bool>? enabled = null) {
      title = Tr(title);
      description = TrOrNull(description);
      ToggleSwitch toggle = new ToggleSwitch { AccessibleName = title };
      SettingRow row = null!;
      row = AddRow(title, description, toggle, () => {
        row.Sync(() => toggle.Checked = get());
        if (enabled != null)
          toggle.Enabled = enabled();
      });
      toggle.CheckedChanged += delegate {
        if (!row.Syncing) {
          set(toggle.Checked);
          row.RefreshValues();
        }
      };
      row.RefreshValues();
    }

    public void AddChoice(string title, string? description, string[] options, Func<int> get,
      Action<int> set) {
      title = Tr(title);
      description = TrOrNull(description);
      options = Array.ConvertAll(options, Tr);
      SegmentedControl choice = new SegmentedControl { Items = options, AccessibleName = title };
      SettingRow row = null!;
      row = AddRow(title, description, choice, () => row.Sync(() => choice.SelectedIndex = get()));
      row.Options = string.Join(" ", options);
      choice.SelectedIndexChanged += delegate {
        if (!row.Syncing && choice.SelectedIndex >= 0) {
          set(choice.SelectedIndex);
          row.RefreshValues();
        }
      };
      row.RefreshValues();
    }

    /// <param name="describe">Re-reads the description on every refresh, for
    /// rows whose explanation follows state; overrides
    /// <paramref name="description"/>.</param>
    public void AddButton(string title, string? description, string buttonText, Action action,
      ButtonKind kind = ButtonKind.Secondary, Func<bool>? visible = null,
      Func<string>? describe = null) {
      title = Tr(title);
      description = TrOrNull(description);
      buttonText = Tr(buttonText);
      ModernButton button = new ModernButton { Text = buttonText, Kind = kind };
      SettingRow row = AddRow(title, describe != null ? describe() : description, button,
        visible == null ? null : () => button.Visible = visible());
      row.DescriptionProvider = describe;
      // A screen reader reads "Reset, Minimum and maximum values" rather than "Reset".
      button.AccessibleName = buttonText + ", " + title;
      button.Click += delegate { action(); };
      row.RefreshValues();
    }

    /// <summary>A row with any shared control as its editor, such as a text field.</summary>
    public void AddEditor(string title, string? description, ModernControl editor) {
      title = Tr(title);
      description = TrOrNull(description);
      if (string.IsNullOrEmpty(editor.AccessibleName))
        editor.AccessibleName = title;
      AddRow(title, description, editor, null);
    }

    public void AddInfo(string title, Func<string> text) {
      title = Tr(title);
      SettingRow row = AddRow(title, text(), null, null);
      row.DescriptionProvider = text;
    }

    /// <summary>
    /// Shows the row added last only while <paramref name="visible"/> returns
    /// true, for actions that apply only sometimes (such as downloading an
    /// available update). Re-evaluated whenever the values are refreshed.
    /// </summary>
    private static string? TrOrNull(string? text) => text == null ? null : Tr(text);

    public void ShowLastRowWhen(Func<bool> visible) {
      LastRow.ShownProvider = visible;
      RefreshValues();
    }

    /// <summary>Re-reads the title of the row added last on every refresh (rows that stand for list items).</summary>
    public void TitleForLastRow(Func<string> title) {
      LastRow.TitleProvider = title;
      LastRow.RefreshValues();
    }

    /// <summary>More words the row added last is found by, such as "fahrenheit" for the unit.</summary>
    public void KeywordsForLastRow(string keywords) {
      LastRow.Keywords = SettingsPanel.Bilingual(keywords);
    }

    /// <summary>
    /// A small badge after the title of the row added last, such as
    /// "Restart to apply"; null hides it. Re-read on every refresh.
    /// </summary>
    public void BadgeForLastRow(Func<string?> badge) {
      LastRow.BadgeProvider = () => {
        string? text = badge();
        return text == null ? null : Tr(text);
      };
      LastRow.RefreshValues();
    }

    private SettingRow LastRow {
      get {
        if (rows.Count == 0)
          throw new InvalidOperationException("Add a row first.");
        return rows[rows.Count - 1];
      }
    }

    private SettingRow AddRow(string title, string? description, ModernControl? editor,
      Action? refresh) {
      SettingRow row = new SettingRow(title, description, editor, refresh) { Theme = theme };
      rows.Add(row);
      Controls.Add(row);
      PerformLayout();
      return row;
    }

    public void RefreshValues() {
      foreach (SettingRow row in rows)
        row.RefreshValues();
      NotifyHeight();
    }

    private void NotifyHeight() {
      int height = MeasureHeight(Width);
      if (height != lastHeight) {
        lastHeight = height;
        HeightChanged?.Invoke(this, EventArgs.Empty);
      }
    }

    // ---- search -----------------------------------------------------------------

    /// <summary>
    /// Shows only the rows that match; all of them when the section itself
    /// matches. Returns how many rows are shown.
    /// </summary>
    internal int ApplySearch(IReadOnlyList<string> terms, SettingsCategory? category, bool withCategoryWords) {
      string categoryWords = category == null ? "" : category.Title + (withCategoryWords ? " " + category.Keywords : "");
      bool sectionHit = SettingsSearch.Matches(
        SettingsSearch.Haystack(title, description, categoryWords), terms);
      int shown = 0;
      SuspendLayout();
      foreach (SettingRow row in rows) {
        bool hit = sectionHit || SettingsSearch.Matches(row.Haystack(title + " " + categoryWords), terms);
        row.Filtered = !hit;
        if (row.IsShown)
          shown++;
      }
      eyebrow = category?.Title;
      Cursor = Cursors.Default;
      ResumeLayout(true);
      Invalidate();
      lastHeight = MeasureHeight(Width);
      shownRows = shown;
      return shown;
    }

    private int shownRows;

    /// <summary>The rows the last <see cref="ApplySearch"/> left shown.</summary>
    internal int ShownRows {
      get { return shownRows; }
    }

    internal void ClearSearch() {
      if (eyebrow == null)
        return;
      eyebrow = null;
      SuspendLayout();
      foreach (SettingRow row in rows)
        row.Filtered = false;
      ResumeLayout(true);
      Invalidate();
      lastHeight = MeasureHeight(Width);
    }

    private RectangleF EyebrowBounds {
      get {
        if (eyebrow == null)
          return RectangleF.Empty;
        EnsureFonts();
        float pad = S(22);
        Size size = TextRenderer.MeasureText(Theme.Caption(eyebrow) + "  ›", eyebrowFont!, Size.Empty,
          Flags | TextFormatFlags.SingleLine);
        return new RectangleF(pad, S(16), size.Width, size.Height);
      }
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      Cursor want = eyebrow != null && EyebrowBounds.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
      if (Cursor != want)
        Cursor = want;
    }

    protected override void OnMouseClick(MouseEventArgs e) {
      base.OnMouseClick(e);
      if (e.Button == MouseButtons.Left && eyebrow != null && EyebrowBounds.Contains(e.Location))
        EyebrowClicked?.Invoke(this, EventArgs.Empty);
    }

    // ---- layout and painting -----------------------------------------------------

    private float TextTop() {
      float pad = S(22);
      return eyebrow != null ? S(16) + eyebrowFont!.Height + S(6) : pad;
    }

    private bool HasRowsShown {
      get {
        foreach (SettingRow row in rows)
          if (row.IsShown)
            return true;
        return false;
      }
    }

    internal int MeasureHeight(int width) {
      EnsureFonts();
      float pad = S(22);
      float y = TextTop() + titleFont!.Height;
      if (!string.IsNullOrEmpty(description))
        y += S(4) + TextRenderer.MeasureText(description, descriptionFont!,
          new Size(Math.Max(50, (int)(width - 2 * pad)), int.MaxValue),
          Flags | TextFormatFlags.WordBreak).Height;
      y += S(10);
      foreach (SettingRow row in rows)
        if (row.IsShown)
          y += row.MeasureHeight((int)(width - 2 * pad));
      if (!HasRowsShown)
        y += S(4);
      return (int)Math.Ceiling(y + pad - S(4));
    }

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      EnsureFonts();
      float pad = S(22);
      float y = TextTop() + titleFont!.Height;
      if (!string.IsNullOrEmpty(description))
        y += S(4) + TextRenderer.MeasureText(description, descriptionFont!,
          new Size(Math.Max(50, (int)(Width - 2 * pad)), int.MaxValue),
          Flags | TextFormatFlags.WordBreak).Height;
      y += S(10);
      int rowWidth = (int)(Width - 2 * pad);
      foreach (SettingRow row in rows) {
        if (!row.IsShown)
          continue;
        int height = row.MeasureHeight(rowWidth);
        row.Bounds = new Rectangle((int)pad, (int)y, rowWidth, height);
        y += height;
      }
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      RectangleF card = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      using (GraphicsPath path = Theme.RoundedRect(card, S(Theme.RadiusModule)))
      using (SolidBrush surface = new SolidBrush(theme.Surface))
      using (Pen border = new Pen(highlighted ? theme.Accent : theme.Border,
        Math.Max(1f, S(highlighted ? 1.5f : 1)))) {
        g.FillPath(surface, path);
        g.DrawPath(border, path);
      }
      float pad = S(22);
      if (eyebrow != null)
        TextRenderer.DrawText(g, Theme.Caption(eyebrow) + "  ›", eyebrowFont!,
          Point.Round(EyebrowBounds.Location), theme.TextTertiary, Flags | TextFormatFlags.SingleLine);
      float top = TextTop();
      TextRenderer.DrawText(g, title, titleFont!, new Point((int)pad, (int)top), theme.Text,
        Flags | TextFormatFlags.SingleLine);
      if (!string.IsNullOrEmpty(description)) {
        int width = (int)(Width - 2 * pad);
        TextRenderer.DrawText(g, description, descriptionFont!,
          new Rectangle((int)pad, (int)(top + titleFont!.Height + S(4)), width, Height),
          theme.TextSecondary, Flags | TextFormatFlags.WordBreak);
      }
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        titleFont?.Dispose();
        descriptionFont?.Dispose();
        eyebrowFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }

  /// <summary>One setting: title and explanation on the left, its control on the right.</summary>
  internal sealed class SettingRow : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private string title;
    private string? description;
    private readonly ModernControl? editor;
    private readonly Action? refresh;
    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? titleFont, descriptionFont, badgeFont;
    private bool shownByState = true;
    private bool filtered;
    private string? badge;

    public SettingRow(string title, string? description, ModernControl? editor, Action? refresh) {
      TabStop = false;
      this.title = title;
      this.description = description;
      this.editor = editor;
      this.refresh = refresh;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      if (editor != null)
        Controls.Add(editor);
      AccessibleName = title;
      AccessibleDescription = description;
    }

    public bool Syncing { get; private set; }

    public Func<string>? DescriptionProvider { get; set; }

    /// <summary>Re-reads the title on every refresh, for rows that stand for an item of a list.</summary>
    public Func<string>? TitleProvider { get; set; }

    /// <summary>The labels of a choice, which the search also looks at.</summary>
    public string? Options { get; set; }

    /// <summary>More words the search finds the row by.</summary>
    public string? Keywords { get; set; }

    public Func<string?>? BadgeProvider { get; set; }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Surface;
        if (editor != null) {
          editor.Theme = theme;
          editor.SurfaceColor = theme.Surface;
        }
        Invalidate(true);
      }
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    public void Sync(Action apply) {
      Syncing = true;
      try {
        apply();
      } finally {
        Syncing = false;
      }
    }

    /// <summary>Decides whether the state shows the row; see SettingsSection.ShowLastRowWhen.</summary>
    public Func<bool>? ShownProvider { get; set; }

    /// <summary>Hidden by the settings search.</summary>
    public bool Filtered {
      get { return filtered; }
      set {
        if (filtered == value)
          return;
        filtered = value;
        UpdateShown();
      }
    }

    /// <summary>Whether the section lays the row out. Unlike Visible, it does not depend on the parent.</summary>
    public bool IsShown {
      get { return shownByState && !filtered; }
    }

    // The row's own visibility. Visible cannot tell: it reads false while
    // the section is hidden (another category, or before a search shows
    // it), so a row hidden then kept showing once its section appeared.
    private bool applied = true;

    private void UpdateShown() {
      bool shown = IsShown;
      if (applied != shown) {
        applied = shown;
        Visible = shown;
        Parent?.PerformLayout();
      }
    }

    internal string Haystack(string context) {
      return SettingsSearch.Haystack(title, description, Options, Keywords, context);
    }

    public void RefreshValues() {
      if (ShownProvider != null) {
        bool shown = ShownProvider();
        if (shown != shownByState) {
          shownByState = shown;
          UpdateShown();
        }
      }
      refresh?.Invoke();
      if (TitleProvider != null) {
        string text = TitleProvider();
        if (text != title) {
          title = text;
          AccessibleName = text;
          Invalidate();
        }
      }
      if (DescriptionProvider != null) {
        string text = DescriptionProvider();
        if (text != description) {
          description = text;
          AccessibleDescription = text;
          Invalidate();
        }
      }
      if (BadgeProvider != null) {
        string? text = BadgeProvider();
        if (text != badge) {
          badge = text;
          Invalidate();
        }
      }
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      titleFont?.Dispose();
      descriptionFont?.Dispose();
      badgeFont?.Dispose();
      fontDpi = DeviceDpi;
      titleFont = Theme.CreateFont(Theme.TextFamily, 10f, FontStyle.Regular, DeviceDpi);
      descriptionFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, DeviceDpi);
      badgeFont = Theme.CaptionFont(DeviceDpi, 7f);
    }

    private int EditorWidth {
      get { return editor == null || !editor.Visible ? 0 : editor.GetPreferredSize(Size.Empty).Width; }
    }

    public int MeasureHeight(int width) {
      EnsureFonts();
      int textWidth = Math.Max(80, width - EditorWidth - (int)S(24));
      int textHeight = titleFont!.Height;
      if (!string.IsNullOrEmpty(description))
        textHeight += (int)S(2) + TextRenderer.MeasureText(description, descriptionFont!,
          new Size(textWidth, int.MaxValue), Flags | TextFormatFlags.WordBreak).Height;
      int editorHeight = editor == null ? 0 : editor.GetPreferredSize(Size.Empty).Height;
      return Math.Max(textHeight, editorHeight) + (int)S(24);
    }

    protected override void OnLayout(LayoutEventArgs levent) {
      base.OnLayout(levent);
      if (editor == null)
        return;
      Size size = editor.GetPreferredSize(Size.Empty);
      editor.Bounds = new Rectangle(Width - size.Width, (Height - size.Height) / 2,
        size.Width, size.Height);
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Surface);
      // Rows are separated by hairlines, like the lines of a spec sheet.
      g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), 0, 0, Width, 0);
      int textWidth = Math.Max(80, Width - EditorWidth - (int)S(24));
      int textHeight = titleFont!.Height;
      Size descriptionSize = Size.Empty;
      if (!string.IsNullOrEmpty(description)) {
        descriptionSize = TextRenderer.MeasureText(description, descriptionFont!,
          new Size(textWidth, int.MaxValue), Flags | TextFormatFlags.WordBreak);
        textHeight += (int)S(2) + descriptionSize.Height;
      }
      int y = (Height - textHeight) / 2;
      int titleWidth = textWidth;
      Size badgeSize = Size.Empty;
      if (!string.IsNullOrEmpty(badge)) {
        badgeSize = TextRenderer.MeasureText(Theme.Caption(badge), badgeFont!, Size.Empty,
          Flags | TextFormatFlags.SingleLine);
        titleWidth = Math.Max((int)S(40), textWidth - badgeSize.Width - (int)S(20));
      }
      TextRenderer.DrawText(g, title, titleFont, new Rectangle(0, y, titleWidth, titleFont.Height),
        theme.Text, Flags | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
      if (!string.IsNullOrEmpty(badge)) {
        // A state, so in the state colour: the setting waits for a restart.
        int titleDrawn = Math.Min(titleWidth, TextRenderer.MeasureText(title, titleFont, Size.Empty,
          Flags | TextFormatFlags.SingleLine).Width);
        RectangleF chip = new RectangleF(titleDrawn + S(10), y + (titleFont.Height - badgeSize.Height - S(4)) / 2f,
          badgeSize.Width + S(10), badgeSize.Height + S(4));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath path = Theme.RoundedRect(chip, S(Theme.RadiusSmall)))
          g.DrawPath(PaintCache.Pen(theme.Warm, Math.Max(1f, S(1))), path);
        TextRenderer.DrawText(g, Theme.Caption(badge), badgeFont,
          new Point((int)(chip.X + S(5)), (int)(chip.Y + S(2))), theme.Warm, Flags | TextFormatFlags.SingleLine);
      }
      if (!string.IsNullOrEmpty(description))
        TextRenderer.DrawText(g, description, descriptionFont!,
          new Rectangle(0, y + titleFont.Height + (int)S(2), textWidth, descriptionSize.Height),
          theme.TextSecondary, Flags | TextFormatFlags.WordBreak);
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        titleFont?.Dispose();
        descriptionFont?.Dispose();
        badgeFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }
}
