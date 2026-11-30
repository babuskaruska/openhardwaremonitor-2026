/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Threading;
using OpenHardwareMonitor.Hardware.Stress;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class BenchmarkTimingTests {

    /// <summary>
    /// The measuring time was set after the workers were let go, so the
    /// worker that let them go found no time set and left without one pass:
    /// with one thread the result was 0 GB/s, with many it came out low.
    /// </summary>
    [Fact]
    public void EveryMemoryBenchmarkWorkerMeasures() {
      var runner = new BenchmarkRunner {
        Threads = 1, MemoryBytes = 8L << 20, MemoryPhase = TimeSpan.FromMilliseconds(150)
      };
      for (int i = 0; i < 5; i++) {
        (double read, double write, double copy) = runner.MemoryBandwidth(CancellationToken.None);
        Assert.True(read > 0, "read " + read);
        Assert.True(write > 0, "write " + write);
        Assert.True(copy > 0, "copy " + copy);
      }
    }
  }
}
