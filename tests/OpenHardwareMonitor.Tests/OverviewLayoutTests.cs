/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using OpenHardwareMonitor.GUI.Modern;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>The customizable overview: layout text, arranging, reordering, persistence and profiles.</summary>
  public class OverviewLayoutTests {

    private static readonly string[] Desktop = { "cpu", "gpu", "memory", "board", "storage", "network", "favorites" };

    private static OverviewLayoutStore Store(Dictionary<string, string> values) {
      return new OverviewLayoutStore(k => values.TryGetValue(k, out string? v) ? v : null, (k, v) => {
        if (v == null)
          values.Remove(k);
        else
          values[k] = v;
      });
    }

    private static string Keys(IEnumerable<LayoutEntry> entries) {
      return string.Join(",", entries.Select(e => (e.Hidden ? "-" : "") + e.Key + (e.Wide ? ":w" : "")));
    }

    // ---- text form ------------------------------------------------------------------

    [Fact]
    public void LayoutRoundTripsThroughText() {
      LayoutSpec spec = LayoutSpec.Parse("v1;fold=never;large=1;gpu:w,cpu,-network,gpu#2")!;
      Assert.Equal(FoldMode.Never, spec.Fold);
      Assert.True(spec.LargeFigures);
      Assert.Equal("gpu:w,cpu,-network,gpu#2", Keys(spec.Entries));
      LayoutSpec again = LayoutSpec.Parse(spec.Serialize())!;
      Assert.Equal(spec.Serialize(), again.Serialize());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("v9;cpu")]
    [InlineData("cpu,gpu")]
    public void UnreadableLayoutIsIgnored(string? text) {
      Assert.Null(LayoutSpec.Parse(text));
    }

    [Fact]
    public void ParseDropsDuplicatesAndBadKeys() {
      LayoutSpec spec = LayoutSpec.Parse("v1;fold=sideways;cpu,cpu,GPU,<x>,memory,,-")!;
      Assert.Equal(FoldMode.Auto, spec.Fold);
      Assert.Equal("cpu,memory", Keys(spec.Entries));
    }

    [Fact]
    public void ModuleKeysNameKindsAndSecondModules() {
      Assert.Equal("gpu", ModuleKeys.For("gpu", 0));
      Assert.Equal("gpu#2", ModuleKeys.For("gpu", 1));
      Assert.Equal("gpu", ModuleKeys.KindOf("gpu#2"));
      Assert.Equal("Graphics 2", ModuleKeys.Title("gpu#2"));
    }

    // ---- arranging ------------------------------------------------------------------

    [Fact]
    public void DefaultLayoutKeepsTheBuildOrderWithFavoritesHidden() {
      List<LayoutEntry> arranged = LayoutSpec.Default().Arrange(Desktop);
      Assert.Equal("cpu,gpu,memory,board,storage,network,-favorites", Keys(arranged));
    }

    [Fact]
    public void ModulesTheLayoutDoesNotNameGoNextToTheirKindOrNeighbour() {
      LayoutSpec spec = LayoutSpec.Parse("v1;gpu,-cpu,storage")!;
      // A second graphics card follows the first; memory comes after the
      // nearest module before it in the default order (gpu#2), shown.
      List<LayoutEntry> arranged = spec.Arrange(new[] { "cpu", "gpu", "gpu#2", "memory", "storage" });
      Assert.Equal("gpu,gpu#2,memory,-cpu,storage", Keys(arranged));
    }

    [Fact]
    public void SecondModuleTakesTheVisibilityOfItsKind() {
      LayoutSpec spec = LayoutSpec.Parse("v1;cpu,-gpu")!;
      Assert.Equal("cpu,-gpu,-gpu#2", Keys(spec.Arrange(new[] { "cpu", "gpu", "gpu#2" })));
    }

    [Fact]
    public void GameLabSlotAppearsWhereTheProfilePutItOnlyWhenPresent() {
      LayoutSpec gaming = DisplayProfiles.Gaming.Layout;
      Assert.Equal("gpu:w,cpu,memory,storage,-board", Keys(gaming.Arrange(new[] { "cpu", "gpu", "memory", "board", "storage" })));
      Assert.Equal("gpu:w,cpu,gamelab:w,memory,storage,-board",
        Keys(gaming.Arrange(new[] { "cpu", "gpu", "gamelab", "memory", "board", "storage" })));
    }

    // ---- reordering -----------------------------------------------------------------

    [Theory]
    [InlineData(0, 3, "b,c,d,a,e")]
    [InlineData(4, 0, "e,a,b,c,d")]
    [InlineData(2, 2, "a,b,c,d,e")]
    [InlineData(1, 99, "a,c,d,e,b")]
    public void MoveReordersOneItem(int from, int to, string expected) {
      List<string> list = new List<string> { "a", "b", "c", "d", "e" };
      LayoutSpec.Move(list, from, to);
      Assert.Equal(expected, string.Join(",", list));
    }

    [Fact]
    public void ReorderedKeepsAbsentModulesAfterTheirNeighbour() {
      // A layout made on a laptop (battery) used on a desktop, then reordered.
      LayoutSpec spec = LayoutSpec.Parse("v1;cpu,battery,gpu,-memory")!;
      LayoutSpec next = spec.Reordered(new[] {
        new LayoutEntry("gpu", wide: true), new LayoutEntry("cpu"), new LayoutEntry("memory", hidden: true) });
      Assert.Equal("gpu:w,cpu,battery,-memory", Keys(next.Entries));
    }

    [Fact]
    public void ReorderedKeepsLeadingAbsentModulesFirst() {
      LayoutSpec spec = LayoutSpec.Parse("v1;battery,cpu,gpu")!;
      Assert.Equal("battery,gpu,cpu",
        Keys(spec.Reordered(new[] { new LayoutEntry("gpu"), new LayoutEntry("cpu") }).Entries));
    }

    [Fact]
    public void DropIndexFollowsThePointer() {
      // Two columns: a (0,0), b (110,0), c (0,110), d (110,110).
      Rectangle[] others = {
        new Rectangle(0, 0, 100, 100), new Rectangle(110, 0, 100, 100),
        new Rectangle(0, 110, 100, 100), new Rectangle(110, 110, 100, 100) };
      Assert.Equal(0, LayoutSpec.DropIndex(others, new Point(50, 20)));   // upper half of a: before a
      Assert.Equal(1, LayoutSpec.DropIndex(others, new Point(50, 80)));   // lower half of a: after a
      Assert.Equal(3, LayoutSpec.DropIndex(others, new Point(160, 130))); // upper half of d
      Assert.Equal(4, LayoutSpec.DropIndex(others, new Point(160, 400))); // below everything: last
      Assert.Equal(0, LayoutSpec.DropIndex(new Rectangle[0], new Point(5, 5)));
    }

    [Theory]
    [InlineData(1, WidthClass.Narrow)]
    [InlineData(2, WidthClass.Medium)]
    [InlineData(3, WidthClass.Wide)]
    [InlineData(4, WidthClass.Wide)]
    public void WidthClassComesFromTheColumnsThatFit(int columns, WidthClass expected) {
      Assert.Equal(expected, LayoutSpec.ClassFor(columns));
    }

    // ---- persistence ----------------------------------------------------------------

    [Fact]
    public void EachWidthKeepsItsOwnLayout() {
      Dictionary<string, string> values = new Dictionary<string, string>();
      OverviewLayoutStore store = Store(values);
      store.Save(WidthClass.Wide, LayoutSpec.Parse("v1;gpu:w,cpu")!);
      store.Save(WidthClass.Narrow, LayoutSpec.Parse("v1;cpu,-gpu")!);
      Assert.Equal("gpu:w,cpu", Keys(store.Resolve(WidthClass.Wide).Entries));
      Assert.Equal("cpu,-gpu", Keys(store.Resolve(WidthClass.Narrow).Entries));
      Assert.Equal(DisplayProfiles.CustomId, store.ProfileId);
    }

    [Fact]
    public void AnUneditedWidthBorrowsTheNearestEditedOne() {
      OverviewLayoutStore store = Store(new Dictionary<string, string>());
      Assert.Equal(LayoutSpec.Default().Serialize(), store.Resolve(WidthClass.Medium).Serialize());
      store.Save(WidthClass.Wide, LayoutSpec.Parse("v1;gpu,cpu")!);
      Assert.Equal("gpu,cpu", Keys(store.Resolve(WidthClass.Medium).Entries));
      Assert.Equal("gpu,cpu", Keys(store.Resolve(WidthClass.Narrow).Entries));
      Assert.False(store.HasOwn(WidthClass.Narrow));
    }

    [Fact]
    public void ResetReturnsOneWidthToTheProfile() {
      OverviewLayoutStore store = Store(new Dictionary<string, string>());
      store.Apply(DisplayProfiles.Everyday);
      store.Save(WidthClass.Wide, LayoutSpec.Parse("v1;storage,cpu")!);
      store.Reset(WidthClass.Wide);
      Assert.Equal(DisplayProfiles.Everyday.Layout.Serialize(), store.Resolve(WidthClass.Wide).Serialize());
    }

    [Fact]
    public void LayoutSurvivesTheSettingsFile() {
      string path = Path.Combine(Path.GetTempPath(), "ohm-layout-" + System.Guid.NewGuid().ToString("N") + ".config");
      try {
        PersistentSettings settings = new PersistentSettings();
        OverviewLayoutStore store = new OverviewLayoutStore(k => settings.Contains(k) ? settings.GetValue(k, "") : null,
          (k, v) => { if (v == null) settings.Remove(k); else settings.SetValue(k, v); });
        store.Save(WidthClass.Medium, LayoutSpec.Parse("v1;fold=always;large=1;memory,-cpu,gpu:w")!);
        store.Favorites = new[] { "/intelcpu/0/temperature/0", "/gpu-nvidia/0/load/0" };
        settings.Save(path);

        PersistentSettings reloaded = new PersistentSettings();
        reloaded.Load(path);
        OverviewLayoutStore again = new OverviewLayoutStore(k => reloaded.Contains(k) ? reloaded.GetValue(k, "") : null,
          (k, v) => { });
        LayoutSpec spec = again.Resolve(WidthClass.Medium);
        Assert.Equal("memory,-cpu,gpu:w", Keys(spec.Entries));
        Assert.Equal(FoldMode.Always, spec.Fold);
        Assert.True(spec.LargeFigures);
        Assert.Equal(new[] { "/intelcpu/0/temperature/0", "/gpu-nvidia/0/load/0" }, again.Favorites);
        Assert.Equal(DisplayProfiles.CustomId, again.ProfileId);
      } finally {
        File.Delete(path);
      }
    }

    [Fact]
    public void FavoritesDropEmptyDuplicateAndSeparatorIds() {
      Dictionary<string, string> values = new Dictionary<string, string>();
      OverviewLayoutStore store = Store(values);
      store.Favorites = new[] { "/a/0", "", "/b|0", "/a/0" };
      Assert.Equal(new[] { "/a/0" }, store.Favorites);
      store.Favorites = new string[0];
      Assert.False(values.ContainsKey(OverviewLayoutStore.FavoritesKey));
    }

    // ---- profiles -------------------------------------------------------------------

    [Fact]
    public void ApplyingAProfileReplacesEveryWidthAndNamesIt() {
      OverviewLayoutStore store = Store(new Dictionary<string, string>());
      store.Save(WidthClass.Wide, LayoutSpec.Parse("v1;storage")!);
      store.Save(WidthClass.Narrow, LayoutSpec.Parse("v1;memory")!);
      store.Apply(DisplayProfiles.SmallScreen);
      Assert.Equal(DisplayProfiles.SmallScreenId, store.ProfileId);
      foreach (WidthClass width in new[] { WidthClass.Narrow, WidthClass.Medium, WidthClass.Wide }) {
        LayoutSpec spec = store.Resolve(width);
        Assert.Equal(FoldMode.Always, spec.Fold);
        Assert.True(spec.LargeFigures);
        Assert.False(store.HasOwn(width));
      }
    }

    [Fact]
    public void ProfilesShowWhatTheyPromise() {
      string[] laptop = { "cpu", "gpu", "gamelab", "memory", "board", "storage", "network", "battery", "cooler", "psu", "device", "favorites" };
      string Shown(DisplayProfile p) => string.Join(",", p.Layout.Arrange(laptop).Where(e => !e.Hidden).Select(e => e.Key));
      Assert.Equal("gpu,cpu,gamelab,memory,storage,network", Shown(DisplayProfiles.Gaming));
      Assert.Equal("cpu,gpu,board,memory,storage,cooler,psu,battery,network,device", Shown(DisplayProfiles.Troubleshooting));
      Assert.Equal("cpu,gpu,memory,storage,battery", Shown(DisplayProfiles.Everyday));
      Assert.Equal("cpu,gpu,memory,storage,battery", Shown(DisplayProfiles.SmallScreen));
      Assert.Equal(FoldMode.Never, DisplayProfiles.Troubleshooting.Layout.Fold);
      Assert.Equal(ThemeStyle.UltraDark, DisplayProfiles.Gaming.Style);
      Assert.Equal(ThemeStyle.Professional, DisplayProfiles.Troubleshooting.Style);
      Assert.Equal(ThemeStyle.Minimal, DisplayProfiles.Everyday.Style);
      Assert.Same(DisplayProfiles.Gaming, DisplayProfiles.Find("gaming"));
      Assert.Null(DisplayProfiles.Find(DisplayProfiles.CustomId));
    }
  }
}
