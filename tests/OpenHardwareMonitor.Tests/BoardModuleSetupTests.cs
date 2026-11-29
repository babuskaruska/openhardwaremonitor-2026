/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.LowLevel;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>The PawnIO modules used by board features only.</summary>
  public class BoardModuleSetupTests {

    [Fact]
    public void OptionalBoardModulesArePartOfTheModuleRelease() {
      Assert.Equal(new[] { "IsaBridgeEC", "LpcACPIEC", "LpcCrOSEC" },
        PawnIoSetupStatus.OptionalModules);
      foreach (string module in PawnIoSetupStatus.OptionalModules)
        Assert.Contains(module, PawnIoModuleInstaller.KnownModules);
    }

    [Fact]
    public void MissingOptionalModulesAreReportedButDoNotBlockTheSetup() {
      HashSet<string> files = new HashSet<string>(
        StringComparer.OrdinalIgnoreCase) {
        @"C:\m\IntelMSR.bin", @"C:\m\LpcIO.bin", @"C:\m\SmbusI801.bin", @"C:\m\LpcACPIEC.bin"
      };
      PawnIoSetupStatus status = PawnIoSetupStatus.Create(0x020200, false,
        new[] { @"C:\m" }, files.Contains, @"C:\m", true, AccessTier.Deep,
        true);

      Assert.True(status.IsComplete);
      Assert.Equal(new[] { "IsaBridgeEC", "LpcCrOSEC" },
        status.MissingOptionalModules);
    }
  }
}
