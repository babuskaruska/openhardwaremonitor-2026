/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using OpenHardwareMonitor.Hardware.GameLab;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Game lab as an overview module ("gamelab" in the layout): present while
  /// a game runs, with the frame rate as its headline, the lows and the
  /// frame time beside it and the recent frame times as its trend. The
  /// Gaming display profile puts it right after the graphics card; a click
  /// on it opens the Game lab page.
  /// </summary>
  internal static class GameLabOverviewModule {

    /// <summary>How many recent frames the trend shows.</summary>
    private const int TrendFrames = 240;

    public static CardModel Build(GameLabLive live) {
      CardModel model = new CardModel {
        Badge = "FPS",
        Title = live.GameName ?? Tr("Game lab"),
        Subtitle = Tr("Game lab") + "  ·  " + GameLabText.Duration(live.SessionSeconds)
      };
      if (!double.IsNaN(live.Fps)) {
        model.HeroNumber = (float)Math.Round(live.Fps);
        model.HeroUnit = "FPS";
      } else {
        model.HeroValue = "—";
      }
      model.HeroLabel = Tr("Frame rate now");

      model.Metrics.Add(new CardMetric(Tr("1 % low"), GameLabText.Fps(live.Low1Fps)));
      model.Metrics.Add(new CardMetric(Tr("Average"), GameLabText.Fps(live.AverageFps)));
      model.Metrics.Add(new CardMetric(Tr("Frame time"), GameLabText.Ms(live.FrameTimeMs) + " ms"));

      string present = GameLabText.PresentLine(live.PresentMode, live.SyncInterval, live.AllowTearing, live.Source);
      if (present.Length > 0)
        model.Rows.Add(new CardMetric(Tr("Presents"), present));
      if (!double.IsNaN(live.WallWatts))
        model.Rows.Add(new CardMetric(Tr("PC power"), GameLabText.Watts(live.WallWatts)));
      if (!double.IsNaN(live.FpsPerWallWatt))
        model.Rows.Add(new CardMetric(Tr("FPS per watt"), GameLabText.PerWatt(live.FpsPerWallWatt)));
      if (live.Hints.Count > 0)
        model.Note = live.Hints[0].Title;

      float[] frames = live.FrameTimes;
      if (frames.Length > 1) {
        int count = Math.Min(TrendFrames, frames.Length);
        float[] trend = new float[count];
        Array.Copy(frames, frames.Length - count, trend, 0, count);
        model.Trend = trend;
        model.TrendLabel = TrN(count, "Frame times, last {0} frame", "Frame times, last {0} frames");
      }
      return model;
    }
  }
}
