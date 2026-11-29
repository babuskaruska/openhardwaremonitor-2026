/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using OpenHardwareMonitor.GUI.Modern;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class SettingsSearchTests {

    private static bool Finds(string query, params string[] row) {
      return SettingsSearch.Matches(SettingsSearch.Haystack(row), SettingsSearch.Terms(query));
    }

    [Fact]
    public void MatchesTheStartOfWordsInAnyPart() {
      Assert.True(Finds("start", "Start with Windows", "Open Hardware Monitor starts when you sign in."));
      Assert.True(Finds("wind", "Start with Windows"));
      Assert.True(Finds("START WITH", "Start with Windows"));
      Assert.False(Finds("ndows", "Start with Windows"));
      Assert.True(Finds("mqtt broker", "Broker", null!, "MQTT and Home Assistant", "Integrations"));
      Assert.False(Finds("mqtt lighting", "Broker", "MQTT and Home Assistant"));
    }

    [Fact]
    public void FindsWhatAValueMeans() {
      Assert.True(Finds("fahrenheit", "Temperature unit", "°C °F"));
      Assert.True(Finds("fahr", "Temperature unit"));
      Assert.True(Finds("tray", "Minimize to the notification area"));
      Assert.True(Finds("startup", "Start with Windows"));
      Assert.True(Finds("dark mode", "Theme", "Follow Windows Light Dark"));
      Assert.True(Finds("polling", "Update interval"));
      Assert.True(Finds("rgb", "Control lighting", null!, "Lighting"));
      Assert.True(Finds("grafana", "Prometheus metrics"));
      Assert.True(Finds("backup", "Back up settings and learned data"));
      Assert.False(Finds("fahrenheit", "Start with Windows"));
    }

    [Fact]
    public void IgnoresAccentsCaseAndSymbols() {
      Assert.Equal(" c f ", SettingsSearch.Normalize("°C / °F"));
      Assert.True(Finds("cafe", "Café"));
      Assert.True(Finds("in game", "In-game overlay"));
      Assert.Empty(SettingsSearch.Terms("  ·  "));
      Assert.False(Finds("", "Anything"));
    }
  }
}
