/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.IO;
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
    private readonly string folder;
    private readonly string notify;
    private readonly string other;

    public AlertProgramApprovalTests() {
      AlertProgramApproval.LookupOverride = store.Contains;
      AlertProgramApproval.StoreOverride = fingerprint => store.Add(fingerprint) || true;
      AlertProgramApproval.ElevatedOverride = true;
      folder = Path.Combine(Path.GetTempPath(), "ohm-alert-program-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(folder);
      notify = Path.Combine(folder, "notify.exe");
      other = Path.Combine(folder, "other.exe");
      File.WriteAllText(notify, "the notify tool, version 1");
      File.WriteAllText(other, "another tool");
    }

    public void Dispose() {
      AlertProgramApproval.LookupOverride = null;
      AlertProgramApproval.StoreOverride = null;
      AlertProgramApproval.ElevatedOverride = null;
      try {
        Directory.Delete(folder, true);
      } catch (IOException) {
      }
    }

    [Fact]
    public void AnElevatedApplicationStartsOnlyWhatWasApproved() {
      Assert.False(AlertProgramApproval.MayRun(notify, "--hot"));

      Assert.True(AlertProgramApproval.Approve(notify, "--hot"));

      Assert.True(AlertProgramApproval.MayRun(notify, "--hot"));
    }

    [Fact]
    public void AnotherPathOrOtherArgumentsAreAnotherCommand() {
      AlertProgramApproval.Approve(notify, "--hot");

      Assert.False(AlertProgramApproval.MayRun(other, "--hot"));
      Assert.False(AlertProgramApproval.MayRun(notify, "--hot & calc"));
      Assert.False(AlertProgramApproval.MayRun(notify, null));
    }

    [Fact]
    public void AProgramFileThatChangedIsNoLongerApproved() {
      AlertProgramApproval.Approve(notify, "--hot");

      // Same path and arguments, other content: replaced by another program.
      File.WriteAllText(notify, "something else under the same name");

      Assert.False(AlertProgramApproval.MayRun(notify, "--hot"));
      using (IDisposable? hold = AlertProgramApproval.OpenForRun(notify, "--hot"))
        Assert.Null(hold);
    }

    [Theory]
    [InlineData("notify.exe")]
    [InlineData("powershell")]
    [InlineData(@"C:\does not exist\notify.exe")]
    public void AsAdministratorOnlyAnExistingFileWithItsFullPathCanBeApproved(string path) {
      // A bare name is looked up in PATH, which can include folders of the user.
      Assert.False(AlertProgramApproval.CanApprove(path));
      Assert.False(AlertProgramApproval.Approve(path, null));
      Assert.False(AlertProgramApproval.MayRun(path, null));
      Assert.True(AlertProgramApproval.CanApprove(notify));
    }

    [Fact]
    public void TheProgramCannotBeReplacedWhileItIsStarted() {
      AlertProgramApproval.Approve(notify, "--hot");

      using (IDisposable? hold = AlertProgramApproval.OpenForRun(notify, "--hot")) {
        Assert.NotNull(hold);
        Assert.ThrowsAny<IOException>(() => File.WriteAllText(notify, "swapped in between"));
        Assert.ThrowsAny<IOException>(() => File.Move(notify, notify + ".moved"));
        // Starting it still works: it is open for reading only.
        Assert.Equal("the notify tool, version 1", File.ReadAllText(notify));
      }
      File.WriteAllText(notify, "free again");
    }

    [Fact]
    public void WithoutAdministratorRightsNothingIsAsked() {
      AlertProgramApproval.ElevatedOverride = false;

      Assert.True(AlertProgramApproval.MayRun(@"C:\Tools\notify.exe", null));
      Assert.True(AlertProgramApproval.MayRun("notepad", null));
      using (IDisposable? hold = AlertProgramApproval.OpenForRun("notepad", null))
        Assert.NotNull(hold);
    }

    [Fact]
    public void TheFingerprintCoversPathArgumentsAndContent() {
      string content = new string('a', 64);
      Assert.Equal(AlertProgramApproval.Fingerprint(" a.exe ", " x ", content),
        AlertProgramApproval.Fingerprint("a.exe", "x", content));
      Assert.NotEqual(AlertProgramApproval.Fingerprint("a.exe", "x y", content),
        AlertProgramApproval.Fingerprint("a.exe x", "y", content));
      Assert.NotEqual(AlertProgramApproval.Fingerprint("a.exe", "x", content),
        AlertProgramApproval.Fingerprint("a.exe", "x", new string('b', 64)));
      Assert.Equal(64, AlertProgramApproval.Fingerprint("a.exe", null, content).Length);
    }
  }

}
