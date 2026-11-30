/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using OpenHardwareMonitor.Collections;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Panels;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// The sensor panel engine: the layout file round trip, strict import of
  /// panels and .ohmpanel packages from elsewhere (malicious zips included),
  /// threshold colours, formatting and rename-safe sensor binding.
  /// </summary>
  public class SensorPanelTests : IDisposable {

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ohm-panels-tests", Guid.NewGuid().ToString("N"));

    public SensorPanelTests() {
      Directory.CreateDirectory(folder);
    }

    public void Dispose() {
      try {
        Directory.Delete(Path.Combine(Path.GetTempPath(), "ohm-panels-tests", Path.GetFileName(folder)), true);
      } catch (IOException) {
      }
    }

    // ---- Fixtures -------------------------------------------------------------------

    /// <summary>A tiny valid PNG (1 × 1, opaque).</summary>
    private static byte[] Png(int width = 1, int height = 1) {
      byte[] png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
      if (width != 1 || height != 1) {
        png[16] = (byte)(width >> 24); png[17] = (byte)(width >> 16); png[18] = (byte)(width >> 8); png[19] = (byte)width;
        png[20] = (byte)(height >> 24); png[21] = (byte)(height >> 16); png[22] = (byte)(height >> 8); png[23] = (byte)height;
      }
      return png;
    }

    private static PanelDocument Everything() {
      PanelDocument d = new PanelDocument { Name = "All elements", Width = 800, Height = 480, Palette = "light",
        Background = "#101418", BackgroundImage = "bg-0a1b2c3d.png", Grid = 4 };
      PanelSensorRef cpu = new PanelSensorRef { Id = "/intelcpu/0/temperature/8", Name = "CPU Package",
        Type = SensorType.Temperature, Hardware = HardwareType.CPU, Alternatives = { "CPU Tctl" } };
      d.Elements.Add(new PanelElement { Type = PanelElementType.Text, X = 1.5f, Y = 2, W = 100, H = 20, Text = "CPU °C ✓",
        Font = "caption", FontSize = 11, Bold = true, Align = "right", Color = "@caption", Fill = "#80FFFFFF", Border = "@border" });
      d.Elements.Add(new PanelElement { Type = PanelElementType.Value, X = 10, Y = 30, Sensor = cpu, Decimals = 1, Unit = "auto",
        Font = "display", FontSize = 64, Color = "@text", Align = "center",
        Thresholds = { new PanelThreshold { At = 70, Color = "@warm" }, new PanelThreshold { At = 85, Color = "#FF0000" } } });
      d.Elements.Add(new PanelElement { Type = PanelElementType.Bar, X = 10, Y = 120, W = 300, H = 20, Sensor = cpu,
        Min = 20, Max = 100, Segments = 0, Vertical = true, Color = "@signal", Fill = "@sunken",
        Thresholds = { new PanelThreshold { At = 10, Color = "@hot", Below = true } } });
      d.Elements.Add(new PanelElement { Type = PanelElementType.Gauge, X = 400, Y = 10, W = 200, H = 200, Sensor = cpu,
        Text = "TEMP", Thickness = 12, Min = 0, Max = 110, Decimals = 0, Unit = "none" });
      d.Elements.Add(new PanelElement { Type = PanelElementType.Graph, X = 10, Y = 200, W = 300, H = 80, Sensor = cpu,
        Seconds = 300, Thickness = 2, Min = 0, Max = 0, Text = "5 MIN" });
      d.Elements.Add(new PanelElement { Type = PanelElementType.Image, X = 600, Y = 300, W = 64, H = 64, Image = "logo-01234567.png" });
      d.Elements.Add(new PanelElement { Type = PanelElementType.Clock, X = 10, Y = 300, W = 300, H = 60, Text = "ddd d MMM 'at' HH:mm:ss" });
      d.Elements.Add(new PanelElement { Type = PanelElementType.Group, X = 0, Y = 0, W = 800, H = 480, Text = "FRAME",
        Hidden = true, Locked = true });
      d.EnsureIds();
      return d;
    }

    private static string Json(string elements, string extra = "") {
      return "{\"format\":\"ohm-bench-panel\",\"version\":1,\"name\":\"T\",\"width\":800,\"height\":480" + extra +
        ",\"elements\":[" + elements + "]}";
    }

    private static byte[] Zip(params (string Name, byte[] Data)[] entries) {
      using MemoryStream m = new MemoryStream();
      using (ZipArchive zip = new ZipArchive(m, ZipArchiveMode.Create, true)) {
        foreach ((string name, byte[] data) in entries) {
          ZipArchiveEntry e = zip.CreateEntry(name, CompressionLevel.Optimal);
          using Stream s = e.Open();
          s.Write(data, 0, data.Length);
        }
      }
      return m.ToArray();
    }

    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

    private static PanelFormatException Rejects(byte[] package) {
      return Assert.Throws<PanelFormatException>(() => PanelPackage.Read(new MemoryStream(package)));
    }

    // ---- Layout round trip ------------------------------------------------------------

    [Fact]
    public void EveryPropertySurvivesARoundTrip() {
      PanelDocument original = Everything();
      byte[] first = PanelJson.Write(original);
      PanelDocument read = PanelJson.Read(first, true);
      Assert.Equal(first, PanelJson.Write(read));

      Assert.Equal("All elements", read.Name);
      Assert.Equal("light", read.Palette);
      Assert.Equal("bg-0a1b2c3d.png", read.BackgroundImage);
      Assert.Equal(8, read.Elements.Count);
      PanelElement value = read.Elements[1];
      Assert.Equal("/intelcpu/0/temperature/8", value.Sensor!.Id);
      Assert.Equal("CPU Package", value.Sensor.Name);
      Assert.Equal(SensorType.Temperature, value.Sensor.Type);
      Assert.Equal(HardwareType.CPU, value.Sensor.Hardware);
      Assert.Equal(new[] { "CPU Tctl" }, value.Sensor.Alternatives);
      Assert.Equal(2, value.Thresholds.Count);
      Assert.True(read.Elements[2].Vertical);
      Assert.True(read.Elements[2].Thresholds[0].Below);
      Assert.Equal("ddd d MMM 'at' HH:mm:ss", read.Elements[6].Text);
      Assert.True(read.Elements[7].Hidden && read.Elements[7].Locked);
      Assert.Equal(1.5f, read.Elements[0].X);
      Assert.Equal("CPU °C ✓", read.Elements[0].Text);
    }

    [Fact]
    public void EveryReadyMadePanelIsValidAndRoundTrips() {
      Assert.True(PanelPresets.All.Length >= 4);
      foreach (PanelPresets.Preset preset in PanelPresets.All) {
        PanelDocument d = PanelPresets.Create(preset.Id)!;
        Assert.Equal(preset.Width, d.Width);
        Assert.Equal(preset.Height, d.Height);
        byte[] json = PanelJson.Write(d);
        PanelDocument read = PanelJson.Read(json, true);
        Assert.Equal(json, PanelJson.Write(read));
        foreach (PanelElement e in d.Elements) {
          Assert.True(e.X >= 0 && e.Y >= 0 && e.X + e.W <= d.Width + 0.5f && e.Y + e.H <= d.Height + 0.5f,
            preset.Id + " " + e.Id + " lies outside the canvas");
          if (e.UsesSensor)
            Assert.NotNull(e.Sensor);
        }
      }
      Assert.Contains(PanelPresets.All, p => p.Width == 1920 && p.Height == 480);
    }

    [Fact]
    public void ACloneIsDeep() {
      PanelDocument d = Everything();
      PanelDocument copy = d.Clone();
      copy.Elements[1].Sensor!.Name = "Changed";
      copy.Elements[1].Thresholds[0].At = 1;
      copy.Elements.RemoveAt(0);
      Assert.Equal("CPU Package", d.Elements[1].Sensor!.Name);
      Assert.Equal(70, d.Elements[1].Thresholds[0].At);
      Assert.Equal(8, d.Elements.Count);
    }

    [Fact]
    public void MissingAndDuplicateIdsAreRenumberedLeniently() {
      PanelDocument d = PanelJson.Read(Json("{\"type\":\"text\",\"id\":\"a\"},{\"type\":\"text\",\"id\":\"a\"},{\"type\":\"text\"}"), false);
      Assert.Equal(3, d.Elements.Select(e => e.Id).Distinct().Count());
    }

    // ---- Strict reading ------------------------------------------------------------

    [Theory]
    [InlineData("{\"type\":\"script\"}")]
    [InlineData("{\"type\":\"html\",\"text\":\"x\"}")]
    [InlineData("{\"type\":\"Value\"}")]
    [InlineData("{\"text\":\"no type\"}")]
    [InlineData("{\"type\":\"text\",\"onClick\":\"run()\"}")]
    [InlineData("{\"type\":\"text\",\"text\":\"<script>alert(1)</script>\"}")]
    [InlineData("{\"type\":\"text\",\"text\":\"javascript:alert(1)\"}")]
    [InlineData("{\"type\":\"text\",\"text\":\"bell\\u0007\"}")]
    [InlineData("{\"type\":\"text\",\"text\":\"rtl\\u202Eoverride\"}")]
    [InlineData("{\"type\":\"text\",\"color\":\"red\"}")]
    [InlineData("{\"type\":\"text\",\"color\":\"expression(alert(1))\"}")]
    [InlineData("{\"type\":\"text\",\"x\":1e30}")]
    [InlineData("{\"type\":\"text\",\"w\":-5}")]
    [InlineData("{\"type\":\"text\",\"align\":\"justify\"}")]
    [InlineData("{\"type\":\"image\",\"image\":\"../../evil.png\"}")]
    [InlineData("{\"type\":\"image\",\"image\":\"C:\\\\Windows\\\\x.png\"}")]
    [InlineData("{\"type\":\"image\",\"image\":\"logo.svg\"}")]
    [InlineData("{\"type\":\"image\",\"image\":\"CON.png\"}")]
    [InlineData("{\"type\":\"clock\",\"text\":\"HH:mm %z\"}")]
    [InlineData("{\"type\":\"value\",\"sensor\":{\"id\":\"cpu temp\"}}")]
    [InlineData("{\"type\":\"value\",\"sensor\":{\"name\":\"x\",\"type\":\"Nonsense\"}}")]
    [InlineData("{\"type\":\"value\",\"sensor\":{\"name\":\"x\",\"type\":\"99\"}}")]
    [InlineData("{\"type\":\"value\",\"sensor\":{\"name\":\"x\",\"exec\":\"cmd\"}}")]
    [InlineData("{\"type\":\"value\",\"thresholds\":[{\"at\":1}]}")]
    [InlineData("{\"type\":\"text\",\"id\":\"a b\"}")]
    [InlineData("{\"type\":\"text\",\"id\":\"a\"},{\"type\":\"text\",\"id\":\"a\"}")]
    [InlineData("\"text\"")]
    public void StrictReadingRejectsAnythingUnexpected(string elements) {
      Assert.Throws<PanelFormatException>(() => PanelJson.Read(Json(elements), true));
    }

    [Theory]
    [InlineData("{\"elements\":[]}")]
    [InlineData("{\"format\":\"other\",\"elements\":[]}")]
    [InlineData("{\"format\":\"ohm-bench-panel\",\"version\":2,\"elements\":[]}")]
    [InlineData("{\"format\":\"ohm-bench-panel\",\"width\":100000,\"elements\":[]}")]
    [InlineData("{\"format\":\"ohm-bench-panel\",\"palette\":\"neon\",\"elements\":[]}")]
    [InlineData("{\"format\":\"ohm-bench-panel\",\"plugins\":[\"x.dll\"],\"elements\":[]}")]
    [InlineData("[]")]
    [InlineData("not json")]
    [InlineData("{\"format\":\"ohm-bench-panel\",\"elements\":[],}")]
    public void StrictReadingRejectsBadDocuments(string json) {
      Assert.Throws<PanelFormatException>(() => PanelJson.Read(json, true));
    }

    [Fact]
    public void StrictReadingLimitsSizeAndElementCount() {
      string many = string.Join(",", Enumerable.Repeat("{\"type\":\"text\"}", PanelDocument.MaxElements + 1));
      Assert.Throws<PanelFormatException>(() => PanelJson.Read(Json(many), false));
      string huge = Json("{\"type\":\"text\",\"text\":\"" + new string('x', PanelJson.MaxJsonBytes) + "\"}");
      Assert.Throws<PanelFormatException>(() => PanelJson.Read(huge, false));
      string deep = new string('[', 100) + new string(']', 100);
      Assert.Throws<PanelFormatException>(() => PanelJson.Read("{\"format\":\"ohm-bench-panel\",\"x\":" + deep + "}", false));
    }

    [Fact]
    public void LenientReadingKeepsWhatItCanOfAHandEditedFile() {
      PanelDocument d = PanelJson.Read(Json(
        "{\"type\":\"text\",\"text\":\"ok\",\"colour\":\"#FFF\"},{\"type\":\"sparkle\"},{\"type\":\"bar\",\"max\":\"x\",\"min\":5}"), false);
      Assert.Equal(2, d.Elements.Count);
      Assert.Equal("ok", d.Elements[0].Text);
      Assert.Equal(100, d.Elements[1].Max);
      Assert.Equal(5, d.Elements[1].Min);
      // A newer file is never half-read, lenient or not.
      Assert.Throws<PanelFormatException>(() => PanelJson.Read("{\"version\":9,\"elements\":[]}", false));
    }

    // ---- Packages --------------------------------------------------------------------

    [Fact]
    public void APackageRoundTripsWithItsImages() {
      PanelStore store = new PanelStore(Path.Combine(folder, "panels"));
      string logo = store.AddImage(Png(), "My Logo!.png");
      Assert.Matches("^MyLogo-[0-9a-f]{8}\\.png$", logo);
      PanelDocument d = new PanelDocument { Name = "Shared" };
      d.Elements.Add(new PanelElement { Type = PanelElementType.Image, Image = logo });
      d.EnsureIds();
      string file = Path.Combine(folder, "shared" + PanelPackage.Extension);
      store.Export(d, file);

      PanelPackageContent content = PanelPackage.Read(file);
      Assert.Single(content.Images);
      PanelStore other = new PanelStore(Path.Combine(folder, "other"));
      string key = other.Import(content);
      PanelDocument imported = other.Load(key);
      Assert.Equal("Shared", imported.Name);
      Assert.Equal(Png(), other.ReadImage(imported.Elements[0].Image!));
      Assert.Contains(other.List(), e => e.Key == key && !e.ReadyMade);
    }

    private static byte[] Layout(string image = "logo.png") {
      return Utf8(Json("{\"type\":\"image\",\"image\":\"" + image + "\"}"));
    }

    [Theory]
    [InlineData("../evil.png")]
    [InlineData("images/../../evil.png")]
    [InlineData("images/../panel.json.png")]
    [InlineData("/images/logo.png")]
    [InlineData("C:/Windows/evil.png")]
    [InlineData("images\\..\\evil.png")]
    [InlineData("images/sub/logo.png")]
    [InlineData("images/logo.png:stream")]
    [InlineData("images/run.ps1")]
    [InlineData("images/logo.svg")]
    [InlineData("panel.js")]
    [InlineData("autorun.inf")]
    [InlineData("images/.hidden.png")]
    [InlineData("images/AUX.png")]
    public void PackagesWithUnexpectedEntriesAreRejected(string entry) {
      PanelFormatException ex = Rejects(Zip((PanelPackage.LayoutEntry, Layout()), ("images/logo.png", Png()), (entry, Png())));
      Assert.Contains("never contains", ex.Message);
    }

    [Fact]
    public void ImportNeverWritesOutsideThePanelsFolder() {
      string root = Path.Combine(folder, "slip");
      PanelStore store = new PanelStore(Path.Combine(root, "data", "panels"));
      foreach (string evil in new[] { "../../evil.png", "..\\..\\evil.png", "/evil.png" }) {
        byte[] package = Zip((PanelPackage.LayoutEntry, Layout()), ("images/logo.png", Png()), ("images/" + evil, Png()));
        Assert.Throws<PanelFormatException>(() => store.Import(PanelPackage.Read(new MemoryStream(package))));
      }
      byte[] good = Zip((PanelPackage.LayoutEntry, Layout()), ("images/logo.png", Png()));
      store.Import(PanelPackage.Read(new MemoryStream(good)));
      string panels = Path.GetFullPath(store.Folder) + Path.DirectorySeparatorChar;
      foreach (string written in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
        Assert.StartsWith(panels, Path.GetFullPath(written));
      Assert.Null(store.ImagePath("../evil.png"));
      Assert.Null(store.ImagePath("sub\\evil.png"));
      Assert.Throws<PanelFormatException>(() => store.Load("..\\OpenHardwareMonitor.config"));
      Assert.Throws<PanelFormatException>(() => store.Load("C:\\Windows\\win.json"));
    }

    [Fact]
    public void ImagesMustBeRealPngsWithinTheLimits() {
      byte[] svg = Utf8("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>");
      Assert.Contains("PNG", Rejects(Zip((PanelPackage.LayoutEntry, Layout()), ("images/logo.png", svg))).Message);
      Assert.Contains("pixels", Rejects(Zip((PanelPackage.LayoutEntry, Layout()), ("images/logo.png", Png(5000, 10)))).Message);
      byte[] damaged = Png();
      damaged[12] = (byte)'X';
      Assert.Contains("damaged", Rejects(Zip((PanelPackage.LayoutEntry, Layout()), ("images/logo.png", damaged))).Message);
      // The layout refers to an image the package does not carry.
      Assert.Contains("not in the file", Rejects(Zip((PanelPackage.LayoutEntry, Layout("other.png")), ("images/logo.png", Png()))).Message);
    }

    [Fact]
    public void ZipBombsAndOversizedEntriesAreRejected() {
      // 9 MB of zeros packs into a few KB: over the image limit and the ratio.
      byte[] zeros = new byte[9 * 1024 * 1024];
      Png().CopyTo(zeros, 0);
      Rejects(Zip((PanelPackage.LayoutEntry, Layout()), ("images/logo.png", zeros)));
      // A layout over the JSON limit, also highly compressible.
      byte[] bigLayout = Utf8(Json("{\"type\":\"text\",\"text\":\"" + new string(' ', 2 * 1024 * 1024) + "\"}"));
      Rejects(Zip((PanelPackage.LayoutEntry, bigLayout)));
      // Too many entries.
      var entries = new List<(string, byte[])> { (PanelPackage.LayoutEntry, Layout()) };
      for (int i = 0; i < PanelPackage.MaxEntries + 1; i++)
        entries.Add(("images/i" + i + ".png", Png()));
      Assert.Contains("entries", Rejects(Zip(entries.ToArray())).Message);
    }

    [Fact]
    public void ALyingSizeHeaderDoesNotGetPastTheLimit() {
      // Rewrites the uncompressed size in both headers to 1 byte: the reader must
      // still stop at the real data, never trusting the header.
      byte[] big = new byte[PanelImage.MaxBytes + 1024];
      new Random(1).NextBytes(big);
      Png().CopyTo(big, 0);
      byte[] zip = Zip((PanelPackage.LayoutEntry, Layout()), ("images/logo.png", big));
      PatchUncompressedSizes(zip, "images/logo.png", 1);
      Assert.Throws<PanelFormatException>(() => PanelPackage.Read(new MemoryStream(zip)));
    }

    private static void PatchUncompressedSizes(byte[] zip, string name, uint size) {
      byte[] nameBytes = Encoding.ASCII.GetBytes(name);
      for (int i = 0; i + 46 < zip.Length; i++) {
        bool local = zip[i] == 0x50 && zip[i + 1] == 0x4B && zip[i + 2] == 3 && zip[i + 3] == 4;
        bool central = zip[i] == 0x50 && zip[i + 1] == 0x4B && zip[i + 2] == 1 && zip[i + 3] == 2;
        if (!local && !central)
          continue;
        int nameOffset = local ? 30 : 46;
        int sizeOffset = local ? 22 : 24;
        int nameLength = zip[i + (local ? 26 : 28)] | (zip[i + (local ? 27 : 29)] << 8);
        if (nameLength != nameBytes.Length || i + nameOffset + nameLength > zip.Length)
          continue;
        if (!zip.AsSpan(i + nameOffset, nameLength).SequenceEqual(nameBytes))
          continue;
        BitConverter.GetBytes(size).CopyTo(zip, i + sizeOffset);
      }
    }

    [Fact]
    public void BrokenPackagesAreReportedNotThrownThrough() {
      Rejects(Utf8("not a zip at all"));
      Rejects(Zip(("images/logo.png", Png())));                     // no layout
      Rejects(Zip((PanelPackage.LayoutEntry, Utf8("{\"elements\":[{\"type\":\"script\"}]}"))));
      Rejects(Zip((PanelPackage.LayoutEntry, Layout()), ("images/logo.png", Png()), ("IMAGES/LOGO.PNG", Png())));
      byte[] truncated = Zip((PanelPackage.LayoutEntry, Layout()), ("images/logo.png", Png()));
      Array.Resize(ref truncated, truncated.Length / 2);
      Rejects(truncated);
    }

    [Fact]
    public void AFolderEntryInThePackageIsAllowed() {
      PanelPackageContent c = PanelPackage.Read(new MemoryStream(
        Zip(("images/", Array.Empty<byte>()), (PanelPackage.LayoutEntry, Layout()), ("images/logo.png", Png()))));
      Assert.Single(c.Images);
    }

    // ---- Thresholds --------------------------------------------------------------------

    [Fact]
    public void ThresholdsPickTheLastMatchingColour() {
      PanelElement e = new PanelElement { Color = "@signal" };
      e.Thresholds.Add(new PanelThreshold { At = 70, Color = "@warm" });
      e.Thresholds.Add(new PanelThreshold { At = 85, Color = "@hot" });
      Assert.Equal("@signal", PanelColor.ForValue(e, 69.9f));
      Assert.Equal("@warm", PanelColor.ForValue(e, 70));
      Assert.Equal("@warm", PanelColor.ForValue(e, 84.9f));
      Assert.Equal("@hot", PanelColor.ForValue(e, 85));
      Assert.Equal("@hot", PanelColor.ForValue(e, 120));
      Assert.Equal("@signal", PanelColor.ForValue(e, null));
      Assert.Equal("@signal", PanelColor.ForValue(e, float.NaN));
      Assert.Equal(1, PanelColor.ThresholdIndex(e.Thresholds, 90));
      Assert.Equal(-1, PanelColor.ThresholdIndex(e.Thresholds, 10));
    }

    [Fact]
    public void BelowThresholdsWarnOfLowReadings() {
      PanelElement battery = new PanelElement { Color = "@signal" };
      battery.Thresholds.Add(new PanelThreshold { At = 30, Color = "@warm", Below = true });
      battery.Thresholds.Add(new PanelThreshold { At = 10, Color = "@hot", Below = true });
      Assert.Equal("@signal", PanelColor.ForValue(battery, 50));
      Assert.Equal("@warm", PanelColor.ForValue(battery, 30));
      Assert.Equal("@hot", PanelColor.ForValue(battery, 5));
    }

    [Fact]
    public void ThresholdColoursResolveToThePalette() {
      Assert.Equal(unchecked((int)0xFFF2B33D), PanelColor.Resolve("@warm", true, 0));
      Assert.Equal(unchecked((int)0xFFA26100), PanelColor.Resolve("@warm", false, 0));
      Assert.Equal(unchecked((int)0xFFFF5A4E), PanelColor.Resolve("@HOT", true, 0));
      Assert.Equal(unchecked((int)0xFF123456), PanelColor.Resolve("#123456", true, 0));
      Assert.Equal(0x40123456, PanelColor.Resolve("#40123456", true, 0));
      Assert.Equal(7, PanelColor.Resolve("@lava", true, 7));
      Assert.Equal(7, PanelColor.Resolve("#12345G", true, 7));
      Assert.Equal("#123456", PanelColor.ToHex(unchecked((int)0xFF123456)));
      Assert.Equal("#40123456", PanelColor.ToHex(0x40123456));
    }

    [Fact]
    public void ThresholdTextRoundTripsAndRejectsNonsense() {
      Assert.True(PanelColor.TryParseThresholds("70 @warm; 85 #FF0000; <10 @hot", out List<PanelThreshold> list, out _));
      Assert.Equal(3, list.Count);
      Assert.True(list[2].Below);
      Assert.Equal("70 @warm; 85 #FF0000; <10 @hot", PanelColor.FormatThresholds(list));
      Assert.True(PanelColor.TryParseThresholds("", out list, out _));
      Assert.Empty(list);
      Assert.False(PanelColor.TryParseThresholds("hot", out _, out string? error));
      Assert.NotNull(error);
      Assert.False(PanelColor.TryParseThresholds("70 lava", out _, out _));
      Assert.False(PanelColor.TryParseThresholds("x @warm", out _, out _));
      Assert.False(PanelColor.TryParseThresholds(string.Join(";", Enumerable.Repeat("1 @hot", 9)), out _, out _));
    }

    // ---- Formatting ------------------------------------------------------------------

    [Fact]
    public void ValuesFormatWithoutSurprises() {
      CultureInfo saved = CultureInfo.CurrentCulture;
      CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
      try {
        Span<char> buffer = stackalloc char[32];
        int n = PanelFormat.FormatValue(buffer, 54.36f, SensorType.Temperature, -1, false, "auto", out string unit);
        Assert.Equal("54.4", buffer.Slice(0, n).ToString());
        Assert.Equal("°C", unit);
        n = PanelFormat.FormatValue(buffer, 50, SensorType.Temperature, 0, true, "auto", out unit);
        Assert.Equal("122", buffer.Slice(0, n).ToString());
        Assert.Equal("°F", unit);
        n = PanelFormat.FormatValue(buffer, -0.2f, SensorType.Power, 0, false, "none", out unit);
        Assert.Equal("0", buffer.Slice(0, n).ToString());
        Assert.Equal("", unit);
        n = PanelFormat.FormatValue(buffer, 0.5f, SensorType.Throughput, 0, false, "auto", out unit);
        Assert.Equal("512", buffer.Slice(0, n).ToString());
        Assert.Equal("KB/s", unit);
        n = PanelFormat.FormatValue(buffer, 3, null, 2, false, "fps", out unit);
        Assert.Equal("3.00", buffer.Slice(0, n).ToString());
        Assert.Equal("fps", unit);
        Assert.Equal(122f, PanelFormat.ScaleValue(50, SensorType.Temperature, true));
      } finally {
        CultureInfo.CurrentCulture = saved;
      }
    }

    [Fact]
    public void ClockFormatsUseTheKnownTokensOnly() {
      CultureInfo saved = CultureInfo.CurrentCulture;
      CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
      try {
        DateTime t = new DateTime(2026, 3, 7, 14, 5, 9);
        Span<char> buffer = stackalloc char[64];
        Assert.Equal("14:05:09", buffer.Slice(0, PanelFormat.FormatClock(buffer, t, "HH:mm:ss")).ToString());
        Assert.Equal("2:05 PM", buffer.Slice(0, PanelFormat.FormatClock(buffer, t, "h:mm tt")).ToString());
        Assert.Equal("Sat 7 Mar 2026", buffer.Slice(0, PanelFormat.FormatClock(buffer, t, "ddd d MMM yyyy")).ToString());
        Assert.Equal("Saturday, at 14h", buffer.Slice(0, PanelFormat.FormatClock(buffer, t, "dddd, 'at' HH'h'")).ToString());
        Assert.Equal("07.03.26", buffer.Slice(0, PanelFormat.FormatClock(buffer, t, "dd.MM.yy")).ToString());
        foreach (string preset in PanelFormat.ClockPresets)
          Assert.True(PanelFormat.IsValidClockFormat(preset), preset);
        Assert.False(PanelFormat.IsValidClockFormat("HH:mm z"));
        Assert.False(PanelFormat.IsValidClockFormat("'open"));
        Assert.False(PanelFormat.IsValidClockFormat(""));
        Assert.True(PanelFormat.ShowsSeconds("HH:mm:ss"));
        Assert.False(PanelFormat.ShowsSeconds("HH:mm"));
      } finally {
        CultureInfo.CurrentCulture = saved;
      }
    }

    // ---- Rename-safe sensor binding ----------------------------------------------------

    private sealed class Hw : IHardware {
      public Hw(string name, HardwareType type, string id) {
        Name = name;
        HardwareType = type;
        Identifier = new Identifier(id, "0");
      }
      public readonly List<ISensor> List = new List<ISensor>();
      public string Name { get; set; }
      public Identifier Identifier { get; }
      public HardwareType HardwareType { get; }
      public string GetReport() => "";
      public void Update() { }
      public IHardware[] SubHardware { get; set; } = Array.Empty<IHardware>();
      public IHardware Parent => null!;
      public ISensor[] Sensors => List.ToArray();
#pragma warning disable CS0067
      public event SensorEventHandler? SensorAdded;
      public event SensorEventHandler? SensorRemoved;
#pragma warning restore CS0067
      public void Accept(IVisitor visitor) { }
      public void Traverse(IVisitor visitor) { }

      public Sn Add(string defaultName, SensorType type, int index) {
        Sn s = new Sn(this, defaultName, type, index);
        List.Add(s);
        return s;
      }
    }

    private sealed class Sn : ISensor {
      private readonly Hw hardware;
      public Sn(Hw hardware, string defaultName, SensorType type, int index) {
        this.hardware = hardware;
        DefaultName = defaultName;
        Name = defaultName;
        SensorType = type;
        Index = index;
      }
      public IHardware Hardware => hardware;
      public SensorType SensorType { get; }
      public Identifier Identifier => new Identifier(hardware.Identifier, SensorType.ToString().ToLowerInvariant(),
        Index.ToString(CultureInfo.InvariantCulture));
      public string Name { get; set; }
      public string DefaultName { get; }
      public int Index { get; }
      public bool IsDefaultHidden => false;
      public IReadOnlyArray<IParameter> Parameters => new ReadOnlyArray<IParameter>(Array.Empty<IParameter>());
      public float? Value { get; set; }
      public float? Min => Value;
      public float? Max => Value;
      public void ResetMin() { }
      public void ResetMax() { }
      public IEnumerable<SensorValue> Values => Array.Empty<SensorValue>();
      public IControl Control => null!;
      public void Accept(IVisitor visitor) { }
      public void Traverse(IVisitor visitor) { }
    }

    [Fact]
    public void ARenamedSensorStaysBoundByItsIdentifier() {
      Hw cpu = new Hw("Intel Core i7", HardwareType.CPU, "intelcpu");
      Sn package = cpu.Add("CPU Package", SensorType.Temperature, 8);
      cpu.Add("CPU Package", SensorType.Power, 0);
      PanelSensorRef reference = PanelSensorBinding.RefFor(package);
      Assert.Equal("/intelcpu/0/temperature/8", reference.Id);

      package.Name = "My hot CPU";
      List<ISensor> all = PanelSensorBinding.AllSensors(new IHardware[] { cpu });
      Assert.Same(package, PanelSensorBinding.Resolve(reference, all));

      // A user sensor renamed to another sensor's default name never steals the binding.
      Sn other = cpu.Add("CPU Core Max", SensorType.Temperature, 9);
      other.Name = "CPU Package";
      Assert.Same(package, PanelSensorBinding.Resolve(reference, PanelSensorBinding.AllSensors(new IHardware[] { cpu })));
    }

    [Fact]
    public void AMissingIdentifierFallsBackToTheDefaultName() {
      // The panel was made on another PC: the identifier differs, the default name does not.
      Hw amd = new Hw("Ryzen", HardwareType.CPU, "amdcpu");
      amd.Add("CPU Package", SensorType.Power, 0);
      Sn temp = amd.Add("CPU Package", SensorType.Temperature, 0);
      temp.Name = "Renamed";
      PanelSensorRef reference = new PanelSensorRef { Id = "/intelcpu/0/temperature/8", Name = "CPU Package",
        Type = SensorType.Temperature, Hardware = HardwareType.CPU };
      Assert.Same(temp, PanelSensorBinding.Resolve(reference, PanelSensorBinding.AllSensors(new IHardware[] { amd })));
    }

    [Fact]
    public void FallbacksRespectTypeAndHardwareKind() {
      Hw drive = new Hw("SSD", HardwareType.HDD, "nvme");
      Sn driveTemp = drive.Add("Temperature", SensorType.Temperature, 0);
      Hw board = new Hw("Board", HardwareType.SuperIO, "lpc");
      Sn boardTemp = board.Add("Temperature", SensorType.Temperature, 0);
      Hw amdGpu = new Hw("Radeon", HardwareType.GpuAti, "atigpu");
      Sn gpuTemp = amdGpu.Add("GPU Core", SensorType.Temperature, 0);
      Sn gpuLoad = amdGpu.Add("GPU Core", SensorType.Load, 0);
      List<ISensor> all = PanelSensorBinding.AllSensors(new IHardware[] { board, drive, amdGpu });

      Assert.Same(driveTemp, PanelSensorBinding.Resolve(new PanelSensorRef { Name = "Temperature",
        Type = SensorType.Temperature, Hardware = HardwareType.HDD }, all));
      Assert.Same(boardTemp, PanelSensorBinding.Resolve(new PanelSensorRef { Name = "Temperature",
        Type = SensorType.Temperature, Hardware = HardwareType.Mainboard }, all));
      // A panel made with an NVIDIA card finds the AMD card's sensor of the same name and type.
      Assert.Same(gpuTemp, PanelSensorBinding.Resolve(new PanelSensorRef { Name = "GPU Core",
        Type = SensorType.Temperature, Hardware = HardwareType.GpuNvidia }, all));
      Assert.Same(gpuLoad, PanelSensorBinding.Resolve(new PanelSensorRef { Name = "GPU Core",
        Type = SensorType.Load, Hardware = HardwareType.GpuNvidia }, all));
      // No match across kinds or types.
      Assert.Null(PanelSensorBinding.Resolve(new PanelSensorRef { Name = "Temperature",
        Type = SensorType.Temperature, Hardware = HardwareType.CPU }, all));
      Assert.Null(PanelSensorBinding.Resolve(new PanelSensorRef { Name = "GPU Core",
        Type = SensorType.Fan, Hardware = HardwareType.GpuNvidia }, all));
      Assert.Null(PanelSensorBinding.Resolve(null, all));
    }

    [Fact]
    public void AlternativesAreTriedInOrder() {
      Hw amd = new Hw("Ryzen", HardwareType.CPU, "amdcpu");
      Sn tctl = amd.Add("CPU Tctl", SensorType.Temperature, 1);
      Sn max = amd.Add("CPU Core Max", SensorType.Temperature, 2);
      PanelSensorRef reference = new PanelSensorRef { Name = "Not here", Type = SensorType.Temperature,
        Hardware = HardwareType.CPU, Alternatives = { "CPU Tctl", "CPU Core Max" } };
      Assert.Same(tctl, PanelSensorBinding.Resolve(reference, PanelSensorBinding.AllSensors(new IHardware[] { amd })));
      amd.List.Remove(tctl);
      Assert.Same(max, PanelSensorBinding.Resolve(reference, PanelSensorBinding.AllSensors(new IHardware[] { amd })));
    }

    [Fact]
    public void ReadyMadePanelsBindOnACommonPc() {
      Hw cpu = new Hw("CPU", HardwareType.CPU, "intelcpu");
      cpu.Add("CPU Package", SensorType.Temperature, 0);
      cpu.Add("CPU Total", SensorType.Load, 0);
      cpu.Add("CPU Package", SensorType.Power, 0);
      cpu.Add("P-Core #1", SensorType.Clock, 1);
      Hw gpu = new Hw("GPU", HardwareType.GpuNvidia, "nvidiagpu");
      gpu.Add("GPU Core", SensorType.Temperature, 0);
      gpu.Add("GPU Core", SensorType.Load, 0);
      gpu.Add("GPU Core", SensorType.Clock, 0);
      gpu.Add("GPU Power", SensorType.Power, 0);
      Hw ram = new Hw("RAM", HardwareType.RAM, "ram");
      ram.Add("Memory", SensorType.Load, 0);
      List<ISensor> all = PanelSensorBinding.AllSensors(new IHardware[] { cpu, gpu, ram });
      foreach (string id in new[] { "minimal", "gaming" }) {
        PanelDocument d = PanelPresets.Create(id)!;
        foreach (PanelElement e in d.Elements.Where(x => x.UsesSensor))
          Assert.True(PanelSensorBinding.Resolve(e.Sensor, all) != null, id + ": " + e.Sensor);
      }
    }

    // ---- Store -----------------------------------------------------------------------

    [Fact]
    public void TheStoreSavesListsAndSetsPanelsAside() {
      PanelStore store = new PanelStore(Path.Combine(folder, "store"));
      PanelDocument d = PanelPresets.Create("wide")!;
      d.Name = "My: wide/panel";
      string key = store.Save(d, null);
      Assert.True(PanelStore.IsSafeFileName(key));
      Assert.DoesNotContain("/", key);
      Assert.Equal("My: wide/panel", store.Load(key).Name);
      string second = store.Save(d, null);
      Assert.NotEqual(key, second);
      List<PanelEntry> entries = store.List();
      Assert.Equal(PanelPresets.All.Length + 2, entries.Count);
      Assert.True(entries.Take(PanelPresets.All.Length).All(e => e.ReadyMade));
      store.Delete(second);
      Assert.False(store.Exists(second));
      Assert.Equal(PanelPresets.All.Length + 1, store.List().Count);
      Assert.True(store.Exists(PanelStore.BuiltInPrefix + "gaming"));
      Assert.Equal("Gaming", store.Load(PanelStore.BuiltInPrefix + "gaming").Name);
      Assert.Throws<PanelFormatException>(() => store.Load(PanelStore.BuiltInPrefix + "nope"));
    }

    [Theory]
    [InlineData("panel.json", true)]
    [InlineData("My panel (2).json", true)]
    [InlineData("..\\x.json", false)]
    [InlineData("a/b.json", false)]
    [InlineData("x.txt", false)]
    [InlineData("NUL.json", false)]
    [InlineData(".json", false)]
    public void PanelFileNamesArePlain(string name, bool safe) {
      Assert.Equal(safe, PanelStore.IsSafeFileName(name));
    }
  }
}
