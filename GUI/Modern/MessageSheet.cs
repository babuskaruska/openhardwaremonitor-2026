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
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The themed replacement for a message box: a title, a sentence, and
  /// optionally a state lamp, a list of facts and the files a task wrote,
  /// each with an Open button. Built fluently, then shown with
  /// <see cref="Ask"/>. Results of Record, Export for AI and saved reports
  /// use it, so the outcome of a task reads like the rest of the interface.
  /// </summary>
  internal sealed class MessageSheet : ModernDialog {

    private readonly Panel body;
    private readonly List<(Control Control, Func<int, int> Measure, int Gap)> blocks =
      new List<(Control, Func<int, int>, int)>();
    private DialogResult result = DialogResult.Cancel;

    public MessageSheet(Theme theme, string title, string? text)
      : base(theme, title, text ?? "") {
      FormBorderStyle = FormBorderStyle.FixedDialog;
      body = new BufferedScrollPanel { AutoScroll = true, BackColor = theme.Background };
      body.Resize += delegate { LayoutBlocks(); };
      SetContent(body);
      ClientSize = new Size(Px(560), Px(240));
    }

    private void Add(Control control, Func<int, int> measure, int gap) {
      blocks.Add((control, measure, gap));
      body.Controls.Add(control);
    }

    /// <summary>A state lamp with a sentence beside it, for the one fact that matters most.</summary>
    public MessageSheet Lamp(string lamp, Severity state, string text, bool signal = true) {
      LampLine line = new LampLine(UiTheme, lamp,
        state == Severity.Normal ? (signal ? UiTheme.Signal : UiTheme.TextTertiary)
          : UiTheme.ForSeverity(state), text);
      Add(line, line.MeasureHeight, 4);
      return this;
    }

    public MessageSheet Paragraph(string text) {
      TextBlock block = new TextBlock(UiTheme, TextBlock.Role.Body, text);
      Add(block, block.MeasureHeight, 12);
      return this;
    }

    /// <summary>Short facts on a framed sheet, separated by hairlines.</summary>
    public MessageSheet Facts(IEnumerable<FactList.Item> items) {
      List<FactList.Item> list = items.ToList();
      if (list.Count == 0)
        return this;
      FactList facts = new FactList(UiTheme, list);
      Add(facts, facts.MeasureHeight, 14);
      return this;
    }

    /// <summary>The files a task wrote, each with Open, and their folder with Show.</summary>
    public MessageSheet Files(string title, params (string Label, string Path)[] files) {
      SettingsSection section = new SettingsSection(title, null) { Theme = UiTheme };
      foreach ((string label, string path) in files) {
        string file = path;
        section.AddButton(label, System.IO.Path.GetFileName(file), "Open", () => {
          if (!ShellLauncher.OpenFile(file))
            ShellLauncher.ShowInExplorer(file);
        });
      }
      if (files.Length > 0) {
        string first = files[0].Path;
        section.AddButton("Folder", DisplayPath(System.IO.Path.GetDirectoryName(first) ?? first),
          "Show", () => ShellLauncher.ShowInExplorer(first));
      }
      Add(section, section.MeasureHeight, 14);
      return this;
    }

    /// <summary>A path with the user's profile folder shortened, as the settings page shows it.</summary>
    internal static string DisplayPath(string path) {
      string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
      return profile.Length > 0
        ? path.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase) : path;
    }

    /// <summary>
    /// A footer button; the first one added sits rightmost. A button with a
    /// result closes the sheet with it; one without runs its action and stays.
    /// </summary>
    public MessageSheet Button(string text, ButtonKind kind, DialogResult closeWith,
      Action? action = null) {
      AddButton(text, kind, () => {
        action?.Invoke();
        if (closeWith != DialogResult.None) {
          result = closeWith;
          Close();
        }
      });
      return this;
    }

    private void LayoutBlocks() {
      int margin = Px(24);
      int width = Math.Max(Px(200), body.ClientSize.Width - 2 * margin);
      Point scroll = body.AutoScrollPosition;
      int y = Px(2);
      for (int i = 0; i < blocks.Count; i++) {
        (Control control, Func<int, int> measure, int gap) = blocks[i];
        if (i > 0)
          y += Px(gap);
        int height = measure(width);
        control.Bounds = new Rectangle(margin + scroll.X, y + scroll.Y, width, height);
        y += height;
      }
      body.AutoScrollMargin = new Size(0, Px(16));
    }

    private int ContentHeight(int width) {
      int y = Px(2);
      for (int i = 0; i < blocks.Count; i++)
        y += (i > 0 ? Px(blocks[i].Gap) : 0) + blocks[i].Measure(width);
      return blocks.Count > 0 ? y + Px(18) : 0;
    }

    /// <summary>Sizes the sheet to its content (up to most of the screen) and shows it.</summary>
    public DialogResult Ask(IWin32Window? owner) {
      if (owner == null) {
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
      }
      FitToContent();
      result = DialogResult.Cancel;
      ShowDialog(owner);
      return result;
    }

    /// <summary>Adds Close when no button was given and sizes the sheet to what it holds.</summary>
    internal void FitToContent() {
      if (!HasButtons)
        Button(Tr("Close"), ButtonKind.Primary, DialogResult.OK);
      Header.Width = ClientSize.Width;
      int content = ContentHeight(ClientSize.Width - 2 * Px(24));
      int limit = (int)(Screen.FromPoint(Cursor.Position).WorkingArea.Height * 0.85);
      ClientSize = new Size(ClientSize.Width,
        Math.Min(limit, Header.Height + content + Px(64)));
    }

    /// <summary>A lamp with a wrapped sentence to its right.</summary>
    private sealed class LampLine : Control {

      private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
        TextFormatFlags.WordBreak;

      private readonly Theme theme;
      private readonly string lamp, text;
      private readonly Color tint;
      private int fontDpi;
      private Font? captionFont, bodyFont;

      public LampLine(Theme theme, string lamp, Color tint, string text) {
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        this.theme = theme;
        this.lamp = lamp;
        this.tint = tint;
        this.text = text;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
          ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        AccessibleRole = AccessibleRole.StaticText;
        AccessibleName = lamp + ". " + text;
      }

      private float S(float logical) {
        return logical * DeviceDpi / 96f;
      }

      private void EnsureFonts() {
        if (captionFont != null && fontDpi == DeviceDpi)
          return;
        captionFont?.Dispose();
        bodyFont?.Dispose();
        fontDpi = DeviceDpi;
        captionFont = Theme.CaptionFont(fontDpi, 7.5f);
        bodyFont = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, fontDpi);
      }

      private float TextLeft {
        get { return Modern.Lamp.Measure(lamp, captionFont!, S(1)).Width + S(12); }
      }

      public int MeasureHeight(int width) {
        EnsureFonts();
        SizeF lampSize = Modern.Lamp.Measure(lamp, captionFont!, S(1));
        int textHeight = TextRenderer.MeasureText(text, bodyFont!,
          new Size(Math.Max(40, (int)(width - TextLeft)), int.MaxValue), Flags).Height;
        return (int)Math.Ceiling(Math.Max(lampSize.Height, textHeight + S(3)));
      }

      protected override void OnPaint(PaintEventArgs e) {
        EnsureFonts();
        Graphics g = e.Graphics;
        g.Clear(theme.Background);
        Modern.Lamp.Draw(g, theme, PointF.Empty, lamp, captionFont!, tint, S(1), theme.Background);
        float left = TextLeft;
        TextRenderer.DrawText(g, text, bodyFont!,
          new Rectangle((int)left, (int)S(3), (int)(Width - left), Height), theme.Text, Flags);
      }

      protected override void Dispose(bool disposing) {
        if (disposing) {
          captionFont?.Dispose();
          bodyFont?.Dispose();
        }
        base.Dispose(disposing);
      }
    }
  }

  /// <summary>Message boxes in the Bench language, for the flows people see often.</summary>
  internal static class ModernMessage {

    /// <summary>Shows a short message; an optional lamp names its state.</summary>
    public static void Show(IWin32Window? owner, string title, string text,
      string? lamp = null, Severity state = Severity.Normal) {
      try {
        using (MessageSheet sheet = new MessageSheet(Theme.Current, title, lamp == null ? text : null)) {
          if (lamp != null)
            sheet.Lamp(lamp, state, text, false);
          sheet.Ask(owner);
        }
      } catch (Exception) {
        // A themed sheet must never cost the message itself.
        MessageBox.Show(owner, text, title, MessageBoxButtons.OK,
          state == Severity.Hot ? MessageBoxIcon.Error
            : state == Severity.Warm ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
      }
    }

    /// <summary>Asks before doing something; true when the user confirmed.</summary>
    public static bool Confirm(IWin32Window? owner, string title, string text, string confirm,
      string? cancel = null) {
      cancel ??= Tr("Cancel");
      using (MessageSheet sheet = new MessageSheet(Theme.Current, title, text)) {
        sheet.Button(confirm, ButtonKind.Primary, DialogResult.OK)
          .Button(cancel, ButtonKind.Secondary, DialogResult.Cancel);
        return sheet.Ask(owner) == DialogResult.OK;
      }
    }
  }
}
