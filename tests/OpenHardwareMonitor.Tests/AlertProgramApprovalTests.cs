/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using OpenHardwareMonitor.Hardware.Alerts;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  /// <summary>
  /// An alert's program runs with the application's rights, and its path
  /// comes from a settings file anyone can write: as administrator only a
  /// command confirmed on this PC may start.
  /// </summary>
  public class AlertProgramApprovalTests : IDisposable {

    private readonly HashSet<string> store = new HashSet<string>();

    public AlertProgramApprovalTests() {
      AlertProgramApproval.LookupOverride = store.Contains;
      AlertProgramApproval.StoreOverride = fingerprint => store.Add(fingerprint) || true;
      AlertProgramApproval.ElevatedOverride = true;
    }

    public void Dispose() {
      AlertProgramApproval.LookupOverride = null;
      AlertProgramApproval.StoreOverride = null;
      AlertProgramApproval.ElevatedOverride = null;
    }

    [Fact]
    public void AnElevatedApplicationStartsOnlyWhatWasApproved() {
      Assert.False(AlertProgramApproval.MayRun(@"C:\Tools\notify.exe", "--hot"));

      Assert.True(AlertProgramApproval.Approve(@"C:\Tools\notify.exe", "--hot"));

      Assert.True(AlertProgramApproval.MayRun(@"C:\Tools\notify.exe", "--hot"));
    }

    [Fact]
    public void AnotherPathOrOtherArgumentsAreAnotherCommand() {
      AlertProgramApproval.Approve(@"C:\Tools\notify.exe", "--hot");

      Assert.False(AlertProgramApproval.MayRun(@"C:\Tools\other.exe", "--hot"));
      Assert.False(AlertProgramApproval.MayRun(@"C:\Tools\notify.exe", "--hot & calc"));
      Assert.False(AlertProgramApproval.MayRun(@"C:\Tools\notify.exe", null));
    }

    [Fact]
    public void WithoutAdministratorRightsNothingIsAsked() {
      AlertProgramApproval.ElevatedOverride = false;

      Assert.True(AlertProgramApproval.MayRun(@"C:\Tools\notify.exe", null));
    }

    [Fact]
    public void TheFingerprintIgnoresOuterSpacesOnly() {
      Assert.Equal(AlertProgramApproval.Fingerprint(" a.exe ", " x "), AlertProgramApproval.Fingerprint("a.exe", "x"));
      Assert.NotEqual(AlertProgramApproval.Fingerprint("a.exe", "x y"), AlertProgramApproval.Fingerprint("a.exe x", "y"));
      Assert.Equal(64, AlertProgramApproval.Fingerprint("a.exe", null).Length);
    }
  }
}
