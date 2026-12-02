/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using System;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  // Tests that need something this machine may not have. Where it is
  // missing they report as skipped, with the reason, instead of returning
  // early and counting as passed: a test that did not run is no evidence.
  // (xunit 2 decides skipping when it discovers the tests, so the condition
  // is checked here, not inside the test.)

  /// <summary>Real-hardware load checks: only with OHM_STRESS_SMOKE=1.</summary>
  public sealed class SmokeFactAttribute : FactAttribute {
    public const string Variable = "OHM_STRESS_SMOKE";

    public static bool Enabled => Environment.GetEnvironmentVariable(Variable) == "1";

    public SmokeFactAttribute() {
      if (!Enabled)
        Skip = "Real-hardware check: set " + Variable + "=1 to run it.";
    }
  }

  /// <summary>Needs an NVIDIA, AMD or Intel GPU (build agents have none).</summary>
  public sealed class RealGpuFactAttribute : FactAttribute {
    public RealGpuFactAttribute(bool needsEngineNodes = false) {
      Hardware.Gpu.D3DAdapter? adapter = D3DDisplayDeviceTests.FirstRealGpu();
      if (adapter == null)
        Skip = "No NVIDIA, AMD or Intel GPU on this machine.";
      else if (needsEngineNodes && adapter.Nodes.Length == 0)
        Skip = "The GPU reports no engine nodes.";
    }
  }

  /// <summary>Needs at least two logical processors.</summary>
  public sealed class MultiCoreFactAttribute : FactAttribute {
    public MultiCoreFactAttribute() {
      if (Environment.ProcessorCount < 2)
        Skip = "Needs at least two logical processors.";
    }
  }

  /// <summary>Needs to run without administrator rights (GitHub's Windows agents have them).</summary>
  public sealed class NotAdministratorFactAttribute : FactAttribute {
    public NotAdministratorFactAttribute() {
      if (Environment.IsPrivilegedProcess)
        Skip = "Runs as administrator; this checks what happens without those rights.";
    }
  }
}
