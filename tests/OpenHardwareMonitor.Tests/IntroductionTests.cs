/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System.Collections.Generic;
using OpenHardwareMonitor.Hardware.Maintenance;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class IntroductionTests {

    [Fact]
    public void FirstStartWelcomesAndAnnouncesNothing() {
      FanTestSettings settings = new FanTestSettings();
      Introduction state = Introduction.Evaluate(settings, "0.15.0", false, false);
      Assert.True(state.ShowWelcome);
      Assert.False(state.ShowWhatsNew);
      Assert.Equal("0.15.0", settings.GetValue(Introduction.LastVersionKey, ""));

      state.MarkWelcomeSeen();
      Assert.Equal("1", settings.GetValue(Introduction.WelcomeKey, ""));
      Assert.False(Introduction.Evaluate(settings, "0.15.0", true, false).ShowWelcome);
    }

    [Fact]
    public void TheSettingsVersionGuardDoesNotHideAFirstStartOrAnUpdate() {
      // The order of a real start: the guard runs right after the settings
      // load, the introduction later.
      FanTestSettings settings = new FanTestSettings();
      SettingsVersionGuard.Check(settings, "missing.config", "1.1.0", ".", System.DateTime.Now);
      Introduction first = Introduction.Evaluate(settings, "1.1.0", false, false);
      Assert.True(first.ShowWelcome);
      Assert.False(first.ShowWhatsNew);
      first.MarkWelcomeSeen();

      // The next version, put in place by hand.
      SettingsVersionGuard.Check(settings, "missing.config", "1.2.0", ".", System.DateTime.Now);
      Introduction updated = Introduction.Evaluate(settings, "1.2.0", true, false);
      Assert.False(updated.ShowWelcome);
      Assert.True(updated.ShowWhatsNew);
    }

    [Fact]
    public void SkippedWelcomeIsNotShownAgain() {
      FanTestSettings settings = new FanTestSettings();
      Introduction.Evaluate(settings, "0.15.0", false, false).MarkWelcomeSeen();
      // The window was never moved, so no position was saved.
      Introduction again = Introduction.Evaluate(settings, "0.15.0", false, false);
      Assert.False(again.ShowWelcome);
      Assert.False(again.ShowWhatsNew);
    }

    [Fact]
    public void UpgradeFromAVersionWithoutTheMechanismAnnounces() {
      FanTestSettings settings = new FanTestSettings();
      settings.SetValue("mainForm.Location.X", "100");
      Introduction state = Introduction.Evaluate(settings, "0.15.0-dev+abc", true, false);
      Assert.False(state.ShowWelcome);
      Assert.True(state.ShowWhatsNew);
      Assert.Equal("0.15.0", state.Running.ToString());
      Assert.NotEmpty(state.Highlights);
    }

    [Fact]
    public void AnnouncementStaysUntilAcknowledged() {
      FanTestSettings settings = new FanTestSettings();
      settings.SetValue(Introduction.LastVersionKey, "0.14.0");
      Assert.True(Introduction.Evaluate(settings, "0.15.0", true, false).ShowWhatsNew);
      // Restarted without opening or dismissing it.
      Introduction restarted = Introduction.Evaluate(settings, "0.15.0", true, false);
      Assert.True(restarted.ShowWhatsNew);
      restarted.MarkWhatsNewSeen();
      Assert.False(Introduction.Evaluate(settings, "0.15.0", true, false).ShowWhatsNew);
    }

    [Theory]
    [InlineData("0.15.0", "0.15.0", false)]
    [InlineData("0.15.0", "0.14.2", false)]
    [InlineData("0.15.0", "0.15.1", true)]
    [InlineData("0.9.6", "0.15.0", true)]
    public void OnlyANewerVersionAnnounces(string previous, string running, bool expected) {
      FanTestSettings settings = new FanTestSettings();
      settings.SetValue(Introduction.LastVersionKey, previous);
      Assert.Equal(expected, Introduction.Evaluate(settings, running, true, false).ShowWhatsNew);
    }

    [Fact]
    public void AnInstalledUpdateAnnouncesEvenWithTheSameRecordedVersion() {
      FanTestSettings settings = new FanTestSettings();
      settings.SetValue(Introduction.LastVersionKey, "0.15.0");
      Assert.True(Introduction.Evaluate(settings, "0.15.0", true, true).ShowWhatsNew);
    }

    [Fact]
    public void AnOlderAnnouncementGivesWayToTheNewVersion() {
      FanTestSettings settings = new FanTestSettings();
      settings.SetValue(Introduction.LastVersionKey, "0.14.0");
      Introduction.Evaluate(settings, "0.15.0", true, false);
      // Updated again before acknowledging 0.15.
      Introduction state = Introduction.Evaluate(settings, "0.16.0", true, false);
      Assert.True(state.ShowWhatsNew);
      Assert.Equal("0.16.0", settings.GetValue(Introduction.PendingKey, ""));
    }

    [Fact]
    public void HighlightsAreShortAndPlain() {
      foreach (string version in new[] { "0.14.0", "0.15.0", "0.16.0", "0.17.0", "1.0.0", "1.0.1", "1.1.0", "1.1.3" }) {
        IReadOnlyList<ReleaseHighlight> list = ReleaseHighlights.For(SemanticVersion.Parse(version));
        Assert.InRange(list.Count, 1, 8); // the What is new dialog shows up to eight without scrolling
        foreach (ReleaseHighlight highlight in list) {
          Assert.InRange(highlight.Title.Length, 1, 40);
          Assert.InRange(highlight.Text.Length, 1, 200);
          Assert.EndsWith(".", highlight.Text);
          Assert.DoesNotContain("..", highlight.Text);
        }
      }
      Assert.Empty(ReleaseHighlights.For(SemanticVersion.Parse("0.1.0")));
    }

    [Fact]
    public void Version101HasItsOwnHighlightsWithTheNewName() {
      IReadOnlyList<ReleaseHighlight> patch = ReleaseHighlights.For(SemanticVersion.Parse("1.0.1"));
      Assert.Contains(patch, h => h.Title.Contains("OHM Bench") && h.Text.Contains("Open Hardware Monitor 2026"));
      Assert.Contains(patch, h => h.Text.Contains("signing key"));
      // 1.0.0 keeps the 1.0 list, and a later patch without a list of its own falls back to it.
      IReadOnlyList<ReleaseHighlight> minor = ReleaseHighlights.For(SemanticVersion.Parse("1.0.0"));
      Assert.DoesNotContain(minor, h => h.Title.Contains("OHM Bench"));
      Assert.Same(minor, ReleaseHighlights.For(SemanticVersion.Parse("1.0.2")));
    }

    [Fact]
    public void Version110ListsTheNewAreas() {
      IReadOnlyList<ReleaseHighlight> list = ReleaseHighlights.For(SemanticVersion.Parse("1.1.0"));
      Assert.Equal(8, list.Count);
      Assert.Contains(list, h => h.Title == "Game lab");
      Assert.Same(list, ReleaseHighlights.For(SemanticVersion.Parse("1.1.2")));
      Assert.NotSame(list, ReleaseHighlights.For(SemanticVersion.Parse("1.0.1")));
    }
  }
}
