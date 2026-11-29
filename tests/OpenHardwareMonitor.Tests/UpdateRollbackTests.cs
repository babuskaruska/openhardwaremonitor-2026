/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.IO;
using OpenHardwareMonitor.Hardware.Maintenance;
using Xunit;

namespace OpenHardwareMonitor.Tests {

  public class UpdateRollbackTests : IDisposable {

    private readonly string folder;
    private readonly string current;

    public UpdateRollbackTests() {
      folder = Path.Combine(Path.GetTempPath(), "ohm-rollback-" + Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(folder);
      current = Path.Combine(folder, UpdateInstaller.ExecutableName);
    }

    public void Dispose() {
      try {
        Directory.Delete(folder, true);
      } catch (IOException) {
      }
    }

    private void Install(string oldContent, string newContent) {
      File.WriteAllText(current, oldContent);
      string downloaded = current + ".download";
      File.WriteAllText(downloaded, newContent);
      UpdateInstaller.Replace(downloaded, current);
    }

    [Fact]
    public void WithoutAnUpdateNothingIsPending() {
      File.WriteAllText(current, "version");
      Assert.Equal(PendingUpdateState.None, UpdateInstaller.CheckPendingUpdate(current));
    }

    [Fact]
    public void TheNewVersionKeepsThePreviousOneUntilConfirmed() {
      Install("old", "new");
      Assert.Equal(PendingUpdateState.FirstStart, UpdateInstaller.CheckPendingUpdate(current));
      UpdateInstaller.CleanUp(current);
      Assert.True(File.Exists(current + ".old"), "kept for a roll-back");

      UpdateInstaller.ConfirmUpdate(current);
      Assert.False(File.Exists(current + ".old"));
      Assert.False(File.Exists(current + UpdateInstaller.PendingSuffix));
      Assert.Equal(PendingUpdateState.None, UpdateInstaller.CheckPendingUpdate(current));
      Assert.Equal("new", File.ReadAllText(current));
    }

    [Fact]
    public void AVersionThatNeverConfirmsIsRolledBack() {
      Install("old", "new");
      Assert.Equal(PendingUpdateState.FirstStart, UpdateInstaller.CheckPendingUpdate(current));
      Assert.Equal(PendingUpdateState.Starting, UpdateInstaller.CheckPendingUpdate(current));
      Assert.Equal(PendingUpdateState.Starting, UpdateInstaller.CheckPendingUpdate(current));
      Assert.Equal(PendingUpdateState.RolledBack, UpdateInstaller.CheckPendingUpdate(current));

      Assert.Equal("old", File.ReadAllText(current));
      Assert.Equal("new", File.ReadAllText(current + UpdateInstaller.FailedSuffix));
      Assert.False(File.Exists(current + ".old"));
      Assert.Equal(PendingUpdateState.None, UpdateInstaller.CheckPendingUpdate(current));

      UpdateInstaller.CleanUp(current);
      Assert.False(File.Exists(current + UpdateInstaller.FailedSuffix));
    }

    [Fact]
    public void WithoutThePreviousVersionThereIsNothingToRollBackTo() {
      Install("old", "new");
      File.Delete(current + ".old");
      for (int i = 0; i < UpdateInstaller.MaxUnconfirmedStarts + 2; i++)
        Assert.NotEqual(PendingUpdateState.RolledBack, UpdateInstaller.CheckPendingUpdate(current));
      Assert.Equal("new", File.ReadAllText(current));
    }

    [Fact]
    public void AnUnreadableMarkerNeverStopsAStart() {
      File.WriteAllText(current, "version");
      File.WriteAllText(current + UpdateInstaller.PendingSuffix, "garbage");
      Assert.Equal(PendingUpdateState.FirstStart, UpdateInstaller.CheckPendingUpdate(current));
    }

    [Fact]
    public async System.Threading.Tasks.Task ADownloadHeldBrieflyByAVirusScannerIsStillInstalled() {
      File.WriteAllText(current, "old");
      string downloaded = current + UpdateInstaller.DownloadSuffix;
      File.WriteAllText(downloaded, "new");
      // A scanner opens the new file without sharing deletion, which makes
      // a rename fail with a sharing violation until it lets go.
      FileStream scanner = new FileStream(downloaded, FileMode.Open, FileAccess.Read, FileShare.Read);
      // A dedicated thread, not the thread pool: on a busy build agent a pool
      // thread could start after every retry had already been used up.
      System.Threading.Thread release = new System.Threading.Thread(() => {
        System.Threading.Thread.Sleep(250);
        scanner.Dispose();
      }) { IsBackground = true };
      release.Start();
      UpdateInstaller.Replace(downloaded, current);
      release.Join();
      await System.Threading.Tasks.Task.CompletedTask;
      Assert.Equal("new", File.ReadAllText(current));
      Assert.Equal("old", File.ReadAllText(current + ".old"));
    }

    [Fact]
    public void ADownloadThatStaysLockedLeavesTheRunningVersionInPlace() {
      File.WriteAllText(current, "old");
      string downloaded = current + UpdateInstaller.DownloadSuffix;
      File.WriteAllText(downloaded, "new");
      using (new FileStream(downloaded, FileMode.Open, FileAccess.Read, FileShare.Read))
        Assert.Throws<UpdateInstallException>(() => UpdateInstaller.Replace(downloaded, current));
      Assert.Equal("old", File.ReadAllText(current));
      Assert.False(File.Exists(current + ".old"));
      Assert.False(File.Exists(current + UpdateInstaller.PendingSuffix));
    }

    [Fact]
    public void CleanUpRemovesUnfinishedDownloads() {
      File.WriteAllText(current, "version");
      File.WriteAllText(current + UpdateInstaller.DownloadSuffix, "partial");
      File.WriteAllText(current + UpdateInstaller.StagingDownloadSuffix, "partial");
      UpdateInstaller.CleanUp(current);
      Assert.False(File.Exists(current + UpdateInstaller.DownloadSuffix));
      Assert.False(File.Exists(current + UpdateInstaller.StagingDownloadSuffix));
    }

    [Fact]
    public void ARolledBackVersionIsNotOfferedAgain() {
      TestSettings settings = new TestSettings();
      UpdateInstaller.RememberFailedVersion(settings, "0.14.0+abc123");
      Assert.Equal("0.14.0", settings.GetValue("updates.skippedVersion", ""));
    }

    private sealed class TestSettings : OpenHardwareMonitor.Hardware.ISettings {
      private readonly System.Collections.Generic.Dictionary<string, string> values =
        new System.Collections.Generic.Dictionary<string, string>();
      public bool Contains(string name) => values.ContainsKey(name);
      public void SetValue(string name, string value) => values[name] = value;
      public string GetValue(string name, string value) =>
        values.TryGetValue(name, out string? v) ? v : value;
      public void Remove(string name) => values.Remove(name);
    }
  }
}
