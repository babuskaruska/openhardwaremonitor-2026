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
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Remote;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// A QR code, drawn dark on white with the four-module quiet zone the
  /// standard asks for, whatever the theme: phone cameras read dark on light.
  /// Modules are whole pixels so the code stays sharp.
  /// </summary>
  public sealed class QrView : Control {

    private QrCode? code;

    public QrView() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      AccessibleRole = AccessibleRole.Graphic;
      AccessibleName = Tr("QR code of the pairing link");
    }

    public QrCode? Code {
      get { return code; }
      set {
        code = value;
        Invalidate();
      }
    }

    /// <summary>The colour around the white square.</summary>
    public Color Surround { get; set; } = Color.White;

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      g.Clear(Surround);
      if (code == null)
        return;
      int modules = code.Size + 8;
      int scale = Math.Max(1, Math.Min(Width, Height) / modules);
      int side = scale * modules;
      int left = (Width - side) / 2, top = (Height - side) / 2;
      g.SmoothingMode = SmoothingMode.None;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      g.FillRectangle(Brushes.White, left, top, side, side);
      for (int y = 0; y < code.Size; y++)
        for (int x = 0; x < code.Size; x++)
          if (code[x, y])
            g.FillRectangle(Brushes.Black, left + (x + 4) * scale, top + (y + 4) * scale, scale, scale);
    }
  }

  /// <summary>
  /// Pair a phone or PC: the pairing link as a QR code, and the address and
  /// code to type. Honest about the plain-text network.
  /// </summary>
  internal sealed class PairingDialog : ModernDialog {

    /// <param name="link">The full link with the token, or null when remote access is off.</param>
    /// <param name="allowRemote">Turns remote access on (asks first); returns the new link, or null.</param>
    public PairingDialog(Theme theme, string? address, string? code, string? link, Func<string?>? allowRemote)
      : base(theme, Tr("Pair a phone or PC"), Tr("Scan the code with a phone, or type the address and code on another PC.")) {
      ClientSize = new Size(Px(780), Px(640));
      MinimumSize = new Size(Px(600), Px(500));

      Panel body = new Panel { BackColor = theme.Background };
      QrView qr = new QrView { Surround = theme.Background, TabStop = false };
      SettingsPanel sheet = new SettingsPanel { Theme = theme, ShowHeader = false };
      body.Controls.Add(sheet);
      body.Controls.Add(qr);
      void Arrange() {
        int margin = Px(24);
        int side = Math.Min(Px(260), Math.Max(Px(160), body.ClientSize.Height - 2 * margin));
        qr.Bounds = new Rectangle(margin, margin, side, side);
        int left = qr.Visible ? qr.Right + Px(8) : 0;
        sheet.Bounds = new Rectangle(left, 0, Math.Max(1, body.ClientSize.Width - left), body.ClientSize.Height);
      }
      body.Resize += delegate { Arrange(); };

      string? current = link;
      SettingsSection phone = sheet.AddSection("Phone",
        "Point the camera at the code. The link opens this PC's dashboard; in the browser's menu, Add to Home " +
        "screen keeps it as an app icon.");
      SettingsSection other = sheet.AddSection("Another PC",
        "On the other PC: ⋯ › PCs on your network › Add a PC, then type these or paste the link.");
      other.AddInfo("Address", () => current == null ? "—" : address ?? "—");
      other.AddInfo("Pairing code", () => current == null ? "—" : code ?? "—");
      other.AddButton("Pairing link", "Contains the code. Send it only to your own devices.", "Copy", () => {
        if (current == null)
          return;
        try {
          Clipboard.SetText(current);
        } catch (Exception) {
          // The clipboard can be held by another program; copying is best effort.
        }
      });
      SettingsSection security = sheet.AddSection("Security",
        "There is no HTTPS on the local web server: the code and the readings travel unencrypted on your " +
        "network, where others on it could read them. Pair only on a network you trust (not public Wi-Fi). " +
        "Anyone with the code can read this PC's sensors, never change anything. A new code is made when the " +
        "settings are reset.");

      void Refresh() {
        qr.Code = current != null ? QrCode.Encode(current) : null;
        qr.Visible = current != null;
        Arrange();
        sheet.RefreshValues();
      }

      if (current == null && allowRemote != null) {
        phone.AddButton("Other devices cannot connect yet",
          "Pairing needs the web server running and allowed to accept connections from other devices (with the " +
          "code). Listening on the network needs administrator rights.", "Allow…",
          () => {
            current = allowRemote();
            Refresh();
          }, ButtonKind.Primary);
        phone.ShowLastRowWhen(() => current == null);
      }
      Refresh();
      SetContent(body);
      AddButton("Done", ButtonKind.Primary, Close);
    }
  }

  /// <summary>Add a PC: its address and pairing code, or the pasted pairing link.</summary>
  internal sealed class AddPcDialog : ModernDialog {

    private readonly ModernTextField name;
    private readonly ModernTextField address;
    private readonly ModernTextField code;

    public AddPcDialog(Theme theme, string? prefillAddress = null, string? prefillName = null)
      : base(theme, Tr("Add a PC"), Tr("Another PC running OHM Bench, with the web server and connections from other " +
        "devices on.")) {
      ClientSize = new Size(Px(640), Px(500));
      MinimumSize = new Size(Px(520), Px(440));
      name = new ModernTextField { LogicalWidth = 260, TextAlign = HorizontalAlignment.Left,
        Placeholder = Tr("Its own name"), Text = prefillName ?? "" };
      address = new ModernTextField { LogicalWidth = 260, TextAlign = HorizontalAlignment.Left,
        Placeholder = "192.168.1.20:8085", Text = prefillAddress ?? "" };
      code = new ModernTextField { LogicalWidth = 260, TextAlign = HorizontalAlignment.Left,
        Placeholder = "0123-4567-89ab-…" };

      SettingsPanel sheet = new SettingsPanel { Theme = theme, ShowHeader = false };
      SettingsSection pc = sheet.AddSection("The other PC",
        "Its address and code are under Settings › Integrations › Web server › Pair a phone or PC there. Pasting " +
        "the whole pairing link into Address fills in both.");
      pc.AddEditor("Address", "The IP address or name, and the port.", address);
      pc.AddEditor("Pairing code", "32 letters and digits; the dashes are optional.", code);
      pc.AddEditor("Name here", "Optional. Shown on its module instead of the PC's own name.", name);
      sheet.AddSection("Security", "The code and the readings travel unencrypted on your network (there is no " +
        "HTTPS). The code is stored encrypted for your Windows account on this PC.");
      SetContent(sheet);
      AddButton("Add", ButtonKind.Primary, () => {
        if (!PairingLink.TryParse(address.Text, code.Text, out string host, out int port, out string token,
          out string? error)) {
          ModernMessage.Show(this, Tr("Add a PC"), error ?? Tr("The address or code is not valid."), Tr("Not added"), Severity.Warm);
          return;
        }
        Result = new RemotePeer(RemotePeer.NewId(), RemoteText.Clean(name.Text, RemoteLimits.MachineLength), host,
          port, token);
        DialogResult = DialogResult.OK;
        Close();
      });
      AddButton("Cancel", ButtonKind.Secondary, Close);
    }

    public RemotePeer? Result { get; private set; }

    protected override void OnShown(EventArgs e) {
      base.OnShown(e);
      (address.Text.Length == 0 ? address : code).Focus();
    }
  }

  /// <summary>Renames a PC's module.</summary>
  internal sealed class RenamePcDialog : ModernDialog {

    private readonly ModernTextField name;

    public RenamePcDialog(Theme theme, string current, string machine)
      : base(theme, Tr("Rename"), machine.Length > 0
        ? TrF("The name shown on this PC's module. Empty uses its own name ({0}).", machine)
        : Tr("The name shown on this PC's module. Empty uses its own name.")) {
      ClientSize = new Size(Px(520), Px(260));
      MinimumSize = new Size(Px(420), Px(240));
      name = new ModernTextField { LogicalWidth = 260, TextAlign = HorizontalAlignment.Left, Text = current,
        Placeholder = machine };
      SettingsPanel sheet = new SettingsPanel { Theme = theme, ShowHeader = false };
      sheet.AddSection("Module").AddEditor("Name", null, name);
      SetContent(sheet);
      AddButton("Save", ButtonKind.Primary, () => {
        Result = RemoteText.Clean(name.Text, RemoteLimits.MachineLength);
        DialogResult = DialogResult.OK;
        Close();
      });
      AddButton("Cancel", ButtonKind.Secondary, Close);
    }

    public string Result { get; private set; } = "";
  }
}
